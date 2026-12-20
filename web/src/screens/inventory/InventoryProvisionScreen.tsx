import { useEffect, useMemo, useState } from 'react';
import { Play, RefreshCw, ShieldPlus, Undo2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, del } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';

// ================================================================ Dự phòng giảm giá hàng tồn kho (TT 48/2019 Điều 4)

type Line = {
  item_id: number; code: string; name: string; unit: string; item_type: string; inventory_account: string | null; quantity: number; cost: number;
  unit_cost: number; nrv_price: number | null; basis: string | null; nrv_date: string | null; last_sale_price: number | null; last_sale_date: string | null;
};
type Plan = { date: string; account: string; existing: number; cost_dirty_from: string | null; lines: Line[] };
type Run = {
  id: number; provision_date: string; account: string; expense_account: string; required: number; existing: number; difference: number;
  voucher_id: number | null; voucher_no: string | null; note: string | null; items: number;
};
type RunLine = { item_id: number; code: string; name: string; unit: string; quantity: number; cost: number; unit_cost: number; nrv_price: number; provision: number; basis: string | null };
type Edit = { nrv: number | null; basis: string };

/** Mức dự phòng một mặt hàng, như máy chủ: giá gốc tồn − số lượng × giá trị thuần, làm tròn đồng, không âm. */
const lineProvision = (l: Line, nrv: number | null) => (nrv == null ? 0 : Math.max(0, Math.round(l.cost - l.quantity * nrv)));

export function InventoryProvisionScreen() {
  const [view, setView] = useState<'plan' | 'runs'>('plan');
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="invprov-view">
          <button className={view === 'plan' ? 'on' : ''} onClick={() => setView('plan')}>Lập dự phòng</button>
          <button className={view === 'runs' ? 'on' : ''} onClick={() => setView('runs')}>Các lần đã lập</button>
        </div>
      </div>
      {view === 'plan' ? <PlanView onDone={() => setView('runs')} /> : <RunsView />}
    </div>
  );
}

function PlanView({ onDone }: { onDone: () => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [plan, setPlan] = useState<Plan | null>(null);
  const [edits, setEdits] = useState<Record<number, Edit>>({});
  const [note, setNote] = useState('');
  const [onlyBelow, setOnlyBelow] = useState(false);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  async function load() {
    if (!date) return;
    setLoading(true);
    try {
      const p = await get<Plan>('/inventory-provisions/plan', { date });
      setPlan(p);
      setEdits(Object.fromEntries(p.lines.map((l) => [l.item_id, { nrv: l.nrv_price, basis: l.basis ?? '' }])));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const lines = plan?.lines ?? [];
  const required = lines.reduce((s, l) => s + lineProvision(l, edits[l.item_id]?.nrv ?? null), 0);
  const existing = plan?.existing ?? 0;
  const diff = required - existing;
  const rows = onlyBelow ? lines.filter((l) => lineProvision(l, edits[l.item_id]?.nrv ?? null) > 0) : lines;
  function setEdit(id: number, patch: Partial<Edit>) {
    setEdits((e) => ({ ...e, [id]: { ...(e[id] ?? { nrv: null, basis: '' }), ...patch } }));
  }
  const columns = useMemo<Column<Line>[]>(() => [
    { key: 'code', title: 'Mã hàng', width: 110 },
    { key: 'name', title: 'Tên hàng', width: 220 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'quantity', title: 'Số lượng tồn', type: 'number', width: 105 },
    { key: 'cost', title: 'Giá gốc tồn', type: 'money', width: 135, total: true },
    { key: 'unit_cost', title: 'Đơn giá gốc', type: 'money', width: 115 },
    { key: 'last_sale_price', title: 'Giá bán gần nhất', type: 'money', width: 125 },
    { key: 'nrv', title: 'Giá trị thuần / đơn vị', width: 160, value: (l) => edits[l.item_id]?.nrv ?? '',
      render: (l) => <MoneyInput value={edits[l.item_id]?.nrv ?? null} decimals={2} placeholder="Không trích" onChange={(v) => setEdit(l.item_id, { nrv: v })} /> },
    { key: 'provision', title: 'Mức dự phòng', type: 'money', width: 135, total: true, value: (l) => lineProvision(l, edits[l.item_id]?.nrv ?? null) },
    { key: 'basis', title: 'Căn cứ ước tính', width: 240, value: (l) => edits[l.item_id]?.basis ?? '',
      render: (l) => <input className="inp" value={edits[l.item_id]?.basis ?? ''} placeholder="Báo giá, giá bán sau ngày lập…" onChange={(e) => setEdit(l.item_id, { basis: e.target.value })} /> },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [edits]);
  async function make() {
    if (!plan) return;
    const at = plan.date.slice(0, 10);
    const up = diff > 0;
    const msg = diff === 0
      ? <>Mức cần có bằng số dư TK {plan.account} — chỉ lưu bảng tổng hợp ngày {fmtDate(at)}, không lập phiếu.</>
      : <>{up ? 'Trích lập thêm' : 'Hoàn nhập'} dự phòng <b>{fmtMoney(Math.abs(diff))}</b> ngày {fmtDate(at)}?<br />{up ? `Nợ 632 / Có ${plan.account}` : `Nợ ${plan.account} / Có 632`}</>;
    if (!(await confirmDialog(msg, { okText: diff === 0 ? 'Lưu' : up ? 'Trích lập' : 'Hoàn nhập' }))) return;
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string | null }>('/inventory-provisions', {
        date: at, note: note.trim() || null,
        lines: lines.filter((l) => edits[l.item_id]?.nrv != null).map((l) => ({ item_id: l.item_id, nrv_price: edits[l.item_id].nrv, basis: edits[l.item_id].basis.trim() || null })),
      });
      toast(r.voucher_no ? `Đã lập ${r.voucher_no}.` : 'Đã lưu bảng tổng hợp.');
      setNote('');
      onDone();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Ngày lập <DateInput value={date} onChange={setDate} /></label>
        <button className="btn" onClick={load} disabled={loading}><Play size={14} /> Tính</button>
        <label className="tb-field"><input type="checkbox" checked={onlyBelow} onChange={(e) => setOnlyBelow(e.target.checked)} /> Chỉ mặt hàng có dự phòng</label>
        <label className="tb-field grow">Ghi chú <input className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></label>
        <button className="btn btn-primary" disabled={!plan || busy || !can('voucher.post')} onClick={make}><ShieldPlus size={14} />
          {diff < 0 ? ' Hoàn nhập dự phòng' : diff > 0 ? ' Lập bút toán trích lập' : ' Lưu bảng tổng hợp'}</button>
      </div>
      <div className="split-fill">
        {plan?.cost_dirty_from && (
          <div className="check-strip warn"><span>Giá xuất kho chưa tính lại từ {fmtDate(plan.cost_dirty_from)}: giá gốc tồn kho có thể chưa đúng — chạy Tính giá xuất kho trước khi lập.</span></div>
        )}
        {plan && (
          <div className={'check-strip ' + (diff === 0 ? 'ok' : 'warn')}>
            <span>Dự phòng cần có <b>{fmtMoney(required)}</b></span>
            <span>Số dư TK {plan.account} <b>{fmtMoney(existing)}</b></span>
            <span>{diff > 0 ? 'Cần trích thêm' : diff < 0 ? 'Cần hoàn nhập' : 'Không chênh lệch'} <b>{fmtMoney(Math.abs(diff))}</b></span>
            <span className="muted">Mức trích = số lượng tồn × (đơn giá gốc − giá trị thuần có thể thực hiện được); để trống giá trị thuần = không trích mặt hàng đó.</span>
          </div>
        )}
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.item_id} totalsOnTop loading={loading} storageKey="inv-provision"
          exportName={`Du phong giam gia HTK ${date}`} emptyText="Không có hàng tồn kho tại ngày này" />
      </div>
    </>
  );
}

function RunsView() {
  const [runs, setRuns] = useState<Run[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Run | null>(null);
  const [detail, setDetail] = useState<{ run: Run; lines: RunLine[] } | null>(null);
  async function load() {
    setLoading(true);
    try {
      setRuns(await get<Run[]>('/inventory-provisions'));
      setSel(null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
  }, []);
  async function show(r: Run) {
    try {
      setDetail({ run: r, lines: await get<RunLine[]>(`/inventory-provisions/${r.id}`) });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function undo(r: Run) {
    if (!(await confirmDialog(<>Huỷ lần lập dự phòng ngày <b>{fmtDate(r.provision_date)}</b>{r.voucher_no ? <> và xoá phiếu <b>{r.voucher_no}</b></> : ''}?</>,
      { okText: 'Huỷ lần lập', danger: true }))) return;
    try {
      await del(`/inventory-provisions/${r.id}`);
      toast('Đã huỷ.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const columns = useMemo<Column<Run>[]>(() => [
    { key: 'provision_date', title: 'Ngày lập', type: 'date', width: 100 },
    { key: 'items', title: 'Số mặt hàng', type: 'number', width: 95 },
    { key: 'required', title: 'Dự phòng cần có', type: 'money', width: 140 },
    { key: 'existing', title: 'Số dư trước khi lập', type: 'money', width: 145 },
    { key: 'difference', title: 'Trích thêm (+) / hoàn nhập (−)', type: 'money', width: 190 },
    { key: 'voucher_no', title: 'Phiếu', width: 110, render: (r) => (r.voucher_id ? <a className="link" onClick={(e) => { e.stopPropagation(); openVoucher('PK', r.voucher_id); }}>{r.voucher_no}</a> : '') },
    { key: 'note', title: 'Ghi chú', width: 260 },
  ], []);
  const lineCols = useMemo<Column<RunLine>[]>(() => [
    { key: 'code', title: 'Mã hàng', width: 110 },
    { key: 'name', title: 'Tên hàng', width: 220 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 95 },
    { key: 'cost', title: 'Giá gốc tồn', type: 'money', width: 130, total: true },
    { key: 'unit_cost', title: 'Đơn giá gốc', type: 'money', width: 110 },
    { key: 'nrv_price', title: 'Giá trị thuần / đơn vị', type: 'money', width: 150 },
    { key: 'provision', title: 'Mức dự phòng', type: 'money', width: 130, total: true },
    { key: 'basis', title: 'Căn cứ ước tính', width: 240 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <button className="btn" disabled={!sel} onClick={() => sel && show(sel)}>Xem bảng tổng hợp</button>
        <button className="btn" disabled={!sel || sel.id !== runs[0]?.id || !can('voucher.post')} onClick={() => sel && undo(sel)}><Undo2 size={14} /> Huỷ lần lập sau cùng</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={runs} columns={columns} rowKey={(r) => r.id} loading={loading} storageKey="inv-provision-runs" selectedKey={sel?.id ?? null}
          onSelect={setSel} emptyText="Chưa lập dự phòng giảm giá hàng tồn kho" />
      </div>
      {detail && (
        <Dialog title={`Bảng tổng hợp dự phòng giảm giá hàng tồn kho ngày ${fmtDate(detail.run.provision_date)}`} onClose={() => setDetail(null)} width="min(1200px, calc(96vw / var(--z, 1)))"
          footer={<button className="btn" onClick={() => setDetail(null)}>Đóng</button>}>
          <div style={{ height: 'calc(60vh / var(--z, 1))' }}>
            <DataGrid rows={detail.lines} columns={lineCols} rowKey={(r) => r.item_id} totalsOnTop storageKey="inv-provision-lines"
              exportName={`Bang tong hop du phong HTK ${detail.run.provision_date.slice(0, 10)}`} emptyText="Không có mặt hàng" />
          </div>
        </Dialog>
      )}
    </>
  );
}
