import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, ClipboardList, Play, RefreshCw, Save, Tag, Undo2 } from 'lucide-react';
import { DataGrid, type Column, type MenuItem } from '../../components/DataGrid';
import { DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, promptText, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { StocktakeEditor } from './StockScreens';

// ================================================================ Kiểm kê kho luân phiên (169)
// Phân loại ABC (Pareto theo giá trị / số lần xuất), lịch đếm theo số lần đếm / năm của nhóm, biên bản đếm luân phiên (đếm mù), dung sai, độ chính xác tồn kho.
// Kiểm kê luân phiên bổ sung, không thay thế kiểm kê cuối kỳ kế toán năm (Luật Kế toán 2015, Điều 40).

type Policy = {
  basis: 'value' | 'hits'; months: number; a_pct: number; b_pct: number; counts_a: number; counts_b: number; counts_c: number; tol_a: number; tol_b: number;
  tol_c: number; tol_value: number; start_date: string | null; blind: boolean;
};
type PolicyResp = { configured: boolean; policy: Policy; bases: { code: string; name: string }[] };
type SchedRow = {
  warehouse_id: number; warehouse_code: string; item_id: number; item_code: string; item_name: string; unit: string | null; abc_class: string; manual: boolean;
  quantity: number; value: number; last_count: string | null; open_count: string | null; open_count_id: number | null; next_due: string; interval_days: number;
  state: 'overdue' | 'due' | 'upcoming'; days_late: number;
};
type ClassSum = { abc_class: string; items: number; counts_per_year: number; interval_days: number; overdue: number; due: number; per_day: number };
type Sched = { configured: boolean; as_of: string; rows: SchedRow[]; load: { date: string; items: number; a: number; b: number; c: number }[]; by_class: ClassSum[]; total: number };
type AbcItem = {
  item_id: number; item_code: string; item_name: string; unit: string | null; group_name: string | null; abc_class: string; computed_class: string | null;
  metric: number; share: number | null; cum_share: number | null; rank: number | null; manual: boolean; reason: string | null; updated_at: string | null;
  updated_by_name: string | null;
};
type AbcRun = { id: number; as_of: string; basis: string; months: number; a_pct: number; b_pct: number; items: number; a_count: number; b_count: number; c_count: number; total: number; created_at: string; created_by_name: string | null };
type Acc = {
  by_class: { abc_class: string; counts: number; within: number; accuracy: number | null; abs_diff_value: number; net_diff_value: number; value_accuracy: number | null;
    tolerance: number; items: number; required: number; compliance: number | null }[];
  detail: { stocktake_id: number; stocktake_no: string; date: string; cycle: boolean; item_code: string; item_name: string; abc_class: string; system_qty: number;
    actual_qty: number; diff_qty: number; diff_value: number; within: boolean }[];
};

const today = () => isoToday();
const pct = (v: number | null | undefined) => (v == null ? '' : `${Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 2 })}%`);
const stateName = { overdue: 'Quá hạn', due: 'Đến hạn', upcoming: 'Sắp tới' } as const;

export function CycleCountScreen() {
  const [tab, setTab] = useState<'schedule' | 'abc' | 'accuracy' | 'policy'>('schedule');
  const [pol, setPol] = useState<PolicyResp | null>(null);
  const loadPolicy = useCallback(() => { get<PolicyResp>('/cycle-count/policy').then(setPol, (e) => toast(errorText(e), 'error')); }, []);
  useEffect(() => loadPolicy(), [loadPolicy]);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="cc-tabs">
          <button className={tab === 'schedule' ? 'on' : ''} onClick={() => setTab('schedule')}>Lịch đếm</button>
          <button className={tab === 'abc' ? 'on' : ''} onClick={() => setTab('abc')}>Phân loại ABC</button>
          <button className={tab === 'accuracy' ? 'on' : ''} onClick={() => setTab('accuracy')}>Độ chính xác</button>
          <button className={tab === 'policy' ? 'on' : ''} onClick={() => setTab('policy')}>Chính sách</button>
        </div>
        <span className="grow" />
        <span className="muted small">Kiểm kê luân phiên không thay thế kiểm kê cuối kỳ kế toán năm (Luật Kế toán 2015, Điều 40).</span>
      </div>
      {pol && !pol.configured && <div className="check-strip warn" data-testid="cc-unconfigured"><AlertTriangle size={14} /> Đơn vị chưa khai chính sách kiểm kê luân phiên — lịch đang tính theo
        tham số mặc định; lưu chính sách ở thẻ Chính sách trước khi phân loại / lập biên bản.</div>}
      {pol && (tab === 'schedule' ? <ScheduleTab /> : tab === 'abc' ? <AbcTab policy={pol} /> : tab === 'accuracy' ? <AccuracyTab /> : <PolicyTab value={pol} onSaved={loadPolicy} />)}
    </div>
  );
}

// ---------------------------------------------------------------- lịch đếm
function ScheduleTab() {
  const warehouses = useCatalog('warehouses');
  const [wh, setWh] = useState<number | null>(null);
  const [asOf, setAsOf] = useState<string | null>(today());
  const [days, setDays] = useState(14);
  const [data, setData] = useState<Sched | null>(null);
  const [loading, setLoading] = useState(false);
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [open, setOpen] = useState<number | null>(null);
  const [create, setCreate] = useState<number[] | 'due' | null>(null);
  useEffect(() => { if (wh == null && warehouses.length) setWh(warehouses.find((w) => w.is_active)?.id ?? warehouses[0].id); }, [warehouses, wh]);
  const load = useCallback(() => {
    if (wh == null) return;
    setLoading(true);
    get<Sched>('/cycle-count/schedule', { warehouseId: wh, asOf: asOf ?? undefined, days }).then((d) => { setData(d); setPicked(new Set()); },
      (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [wh, asOf, days]);
  useEffect(() => load(), [load]);
  const toggle = (id: number) => setPicked((s) => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const editable = can('voucher.edit');
  const cols: Column<SchedRow>[] = [
    { key: 'pick', title: '', width: 34, value: () => '', render: (r) => <input type="checkbox" aria-label={`Chọn ${r.item_code ?? ''}`} disabled={!!r.open_count} checked={picked.has(r.item_id)} onChange={() => toggle(r.item_id)} onClick={(e) => e.stopPropagation()} /> },
    { key: 'abc_class', title: 'Nhóm', width: 60, render: (r) => <span className={'badge ' + (r.abc_class === 'A' ? 'badge-err' : r.abc_class === 'B' ? 'badge-warn' : '')} title={r.manual ? 'Gán tay' : ''}>{r.abc_class}{r.manual ? '*' : ''}</span> },
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 220 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'quantity', title: 'Tồn sổ sách', type: 'number', width: 100, decimals: 3 },
    { key: 'value', title: 'Giá trị tồn', type: 'money', width: 120, total: true },
    { key: 'last_count', title: 'Đếm gần nhất', type: 'date', width: 100 },
    { key: 'interval_days', title: 'Chu kỳ (ngày)', type: 'number', width: 90 },
    { key: 'next_due', title: 'Hạn đếm', type: 'date', width: 95 },
    { key: 'state', title: 'Tình trạng', width: 130, render: (r) => <span className={'badge ' + (r.state === 'overdue' ? 'badge-err' : r.state === 'due' ? 'badge-warn' : 'badge-ok')}>{stateName[r.state]}{r.days_late ? ` ${r.days_late} ngày` : ''}</span>, value: (r) => stateName[r.state] },
    { key: 'open_count', title: 'Biên bản đang mở', width: 120 },
  ];
  const menu = (r: SchedRow): MenuItem[] => [
    { label: `Mở biên bản ${r.open_count ?? ''}`, icon: <ClipboardList size={14} />, disabled: !r.open_count_id, onClick: () => setOpen(r.open_count_id) },
  ];
  const dueCount = data?.rows.filter((r) => r.state !== 'upcoming' && !r.open_count).length ?? 0;
  return (
    <>
      <div className="toolbar">
        <select className="inp tb-select" value={wh ?? ''} onChange={(e) => setWh(Number(e.target.value))} aria-label="Kho" data-testid="cc-wh">
          {warehouses.filter((w) => w.is_active).map((w) => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}
        </select>
        <span className="muted">Đến ngày</span><DateInput value={asOf} onChange={setAsOf} />
        <span className="muted">xem trước</span>
        <select aria-label="Chu kỳ đếm" className="inp tb-select" value={days} onChange={(e) => setDays(Number(e.target.value))}>
          {[7, 14, 30, 60, 90].map((d) => <option key={d} value={d}>{d} ngày</option>)}
        </select>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Nạp</button>
        <span className="grow" />
        {editable && <button className="btn" disabled={picked.size === 0} onClick={() => setCreate([...picked])} data-testid="cc-create-picked"><ClipboardList size={14} /> Lập biên bản ({picked.size} chọn)</button>}
        {editable && <button className="btn btn-primary" disabled={dueCount === 0} onClick={() => setCreate('due')} data-testid="cc-create-due"><ClipboardList size={14} /> Lập biên bản hàng đến hạn ({dueCount})</button>}
      </div>
      {data && (
        <div className="cc-row" style={{ gap: 8 }} data-testid="cc-classes">
          {data.by_class.map((c) => (
            <div key={c.abc_class} className="card" style={{ padding: '6px 10px', minWidth: 210 }}>
              <b>Nhóm {c.abc_class}</b> · {c.items} mặt hàng · {c.counts_per_year} lần / năm ({c.interval_days} ngày)<br />
              <span className={c.overdue ? 'text-err' : 'muted'}>Quá hạn {c.overdue}</span> · đến hạn {c.due} · bình quân {c.per_day.toLocaleString('vi-VN')} lượt / ngày làm việc
            </div>
          ))}
          {data.load.length > 0 && <div className="card" style={{ padding: '6px 10px', flex: 1 }}>
            <b>Khối lượng đếm {days} ngày tới:</b>{' '}
            {data.load.map((l) => <span key={l.date} className="tag" style={{ marginRight: 4 }} title={`A ${l.a} · B ${l.b} · C ${l.c}`}>{fmtDate(l.date)}: {l.items}</span>)}
          </div>}
        </div>
      )}
      <div className="split-fill">
        <DataGrid rows={data?.rows ?? []} columns={cols} rowKey={(r) => r.item_id} rowMenu={menu} loading={loading} onOpen={(r) => (r.open_count_id ? setOpen(r.open_count_id) : toggle(r.item_id))}
          rowClass={(r) => (r.state === 'overdue' ? 'row-overdue' : undefined)} storageKey="inventory/cycle-count/schedule" exportName="Lich kiem ke luan phien"
          emptyText="Không có mặt hàng đến hạn trong khoảng xem" />
      </div>
      <p className="muted small">Mặt hàng có tồn sổ sách hoặc có nhập / xuất trong số tháng xét phân loại. Chưa đếm lần nào: hạn rải đều từ ngày bắt đầu lịch theo giá trị tồn (lớn trước);
        đã đếm (kể cả kiểm kê toàn kho): lần đếm gần nhất + chu kỳ của nhóm; trùng ngày nghỉ thì dời sang ngày làm việc kế tiếp.</p>
      {create && wh != null && <CreateDialog warehouseId={wh} items={create} date={asOf ?? today()} onClose={() => setCreate(null)}
        onDone={(id) => { setCreate(null); load(); setOpen(id); }} />}
      {open != null && <StocktakeEditor id={open} onClose={() => { setOpen(null); load(); }} onChanged={() => undefined} />}
    </>
  );
}

function CreateDialog({ warehouseId, items, date, onClose, onDone }: { warehouseId: number; items: number[] | 'due'; date: string; onClose: () => void; onDone: (id: number) => void }) {
  const [f, setF] = useState({ date: date as string | null, blind: 'policy', by_bin: false, description: '', members: '' });
  const [err, setErr] = useState('');
  async function ok() {
    try {
      const r = await post<{ id: number; stocktake_no: string; items: number }>('/cycle-count/counts', {
        warehouse_id: warehouseId, date: f.date, item_ids: items === 'due' ? null : items, by_bin: f.by_bin, blind: f.blind === 'policy' ? null : f.blind === 'yes',
        description: f.description || null, members: f.members || null,
      });
      toast(`Đã lập biên bản ${r.stocktake_no} (${r.items} mặt hàng).`);
      onDone(r.id);
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={items === 'due' ? 'Lập biên bản đếm các mặt hàng đến hạn' : `Lập biên bản đếm ${items.length} mặt hàng đã chọn`} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void ok()} data-testid="cc-create-ok"><Save size={14} /> Lập biên bản</button></>}>
      <div className="cc-row">
        <label className="fld"><span>Ngày đếm</span><DateInput value={f.date} onChange={(v) => setF({ ...f, date: v })} /></label>
        <label className="fld"><span>Đếm mù</span><select value={f.blind} onChange={(e) => setF({ ...f, blind: e.target.value })}>
          <option value="policy">Theo chính sách</option><option value="yes">Có — ẩn số sổ sách</option><option value="no">Không</option></select></label>
        <label className="fld fld-check" style={{ alignSelf: 'center' }}><input type="checkbox" checked={f.by_bin} onChange={(e) => setF({ ...f, by_bin: e.target.checked })} /> Đếm theo vị trí</label>
      </div>
      <label className="fld"><span>Diễn giải</span><input value={f.description} placeholder="Tự đặt nếu để trống" onChange={(e) => setF({ ...f, description: e.target.value })} /></label>
      <label className="fld"><span>Thành phần kiểm kê</span><input value={f.members} onChange={(e) => setF({ ...f, members: e.target.value })} /></label>
      <p className="muted small">Biên bản dùng chung màn Kiểm kê kho: nhập số thực tế, xử lý chênh lệch lập phiếu nhập thừa (Có 3381) / xuất thiếu (Nợ 1381). Dòng vượt dung sai của nhóm
        phải ghi nguyên nhân / kết quả đếm lại.</p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- phân loại ABC
function AbcTab({ policy }: { policy: PolicyResp }) {
  const [data, setData] = useState<{ run: AbcRun | null; items: AbcItem[] } | null>(null);
  const [asOf, setAsOf] = useState<string | null>(today());
  const [loading, setLoading] = useState(false);
  const canPost = can('voucher.post');
  const load = useCallback(() => {
    setLoading(true);
    get<{ run: AbcRun | null; items: AbcItem[] }>('/cycle-count/abc').then(setData, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, []);
  useEffect(() => load(), [load]);
  async function run() {
    try {
      const r = await post<{ items: number; a: number; b: number; c: number; manual_kept: number }>('/cycle-count/abc/run', { as_of: asOf });
      toast(`Đã phân loại ${r.items} mặt hàng: A ${r.a}, B ${r.b}, C ${r.c}${r.manual_kept ? ` — giữ ${r.manual_kept} nhóm gán tay khác kết quả` : ''}.`);
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function assign(it: AbcItem, cls: string) {
    const reason = await promptText(<>Gán {it.item_code} vào nhóm {cls}. Lần phân loại sau giữ nguyên nhóm gán tay.</>, { title: 'Gán nhóm tay', label: 'Lý do', minLength: 10 });
    if (!reason) return;
    try { await put(`/cycle-count/abc/${it.item_id}`, { abc_class: cls, reason }); toast('Đã gán nhóm.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const basis = policy.bases.find((b) => b.code === (data?.run?.basis ?? policy.policy.basis))?.name ?? '';
  const cols: Column<AbcItem>[] = [
    { key: 'rank', title: 'Hạng', type: 'number', width: 60 },
    { key: 'abc_class', title: 'Nhóm', width: 70, render: (r) => <span className={'badge ' + (r.abc_class === 'A' ? 'badge-err' : r.abc_class === 'B' ? 'badge-warn' : '')}>{r.abc_class}</span> },
    { key: 'computed_class', title: 'Tính được', width: 80 },
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 220 },
    { key: 'group_name', title: 'Nhóm hàng', width: 130 },
    { key: 'metric', title: data?.run?.basis === 'hits' ? 'Số lần xuất' : 'Giá trị xuất', type: 'money', width: 130, total: true },
    { key: 'share', title: 'Tỷ trọng', width: 85, value: (r) => pct(r.share) },
    { key: 'cum_share', title: 'Luỹ kế', width: 85, value: (r) => pct(r.cum_share) },
    { key: 'manual', title: 'Gán tay', width: 260, value: (r) => (r.manual ? `${r.reason ?? ''} (${r.updated_by_name ?? ''} ${r.updated_at ? fmtDateTime(r.updated_at) : ''})` : '') },
  ];
  const menu = (r: AbcItem): MenuItem[] => !canPost ? [] : [
    ...['A', 'B', 'C'].map((c) => ({ label: `Gán nhóm ${c}…`, icon: <Tag size={14} />, disabled: r.abc_class === c && r.manual, onClick: () => void assign(r, c) })),
    'sep' as const,
    { label: 'Bỏ gán tay (theo lần phân loại)', icon: <Undo2 size={14} />, disabled: !r.manual,
      onClick: () => void del(`/cycle-count/abc/${r.item_id}`).then(() => { toast('Đã bỏ gán tay.'); load(); }, (e) => toast(errorText(e), 'error')) },
  ];
  const run0 = data?.run;
  return (
    <>
      <div className="toolbar">
        {canPost && <><span className="muted">Phân loại đến ngày</span><DateInput value={asOf} onChange={setAsOf} />
          <button className="btn btn-primary" onClick={() => void run()} disabled={!policy.configured} data-testid="cc-abc-run"><Play size={14} /> Phân loại lại</button></>}
        <button className="btn" onClick={load}><RefreshCw size={14} /> Nạp</button>
        <span className="grow" />
        {run0 && <span className="muted small" data-testid="cc-abc-run-info">Lần gần nhất: đến {fmtDate(run0.as_of)} · {basis} {run0.months} tháng · A ≤ {run0.a_pct}% · B ≤ {run0.b_pct}% luỹ kế ·
          A {run0.a_count} / B {run0.b_count} / C {run0.c_count} · {run0.created_by_name} {fmtDateTime(run0.created_at)}</span>}
      </div>
      <div className="split-fill">
        <DataGrid rows={data?.items ?? []} columns={cols} rowKey={(r) => r.item_id} rowMenu={menu} loading={loading} storageKey="inventory/cycle-count/abc"
          exportName="Phan loai ABC" emptyText="Chưa phân loại — khai chính sách rồi bấm Phân loại lại" />
      </div>
      <p className="muted small">Xếp giảm dần theo chỉ tiêu (không tính điều chuyển kho, phiếu xuất xử lý thiếu khi kiểm kê); mặt hàng thuộc A khi tỷ trọng luỹ kế các mặt hàng đứng trước nó
        chưa tới ngưỡng A, B khi chưa tới ngưỡng B, còn lại C; không xuất trong kỳ → C. Chuột phải để gán nhóm tay (ghi lý do, nhật ký).</p>
    </>
  );
}

// ---------------------------------------------------------------- độ chính xác
function AccuracyTab() {
  const warehouses = useCatalog('warehouses');
  const [wh, setWh] = useState<number | null>(null);
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setMonth(d.getMonth() - 3); d.setDate(d.getDate() + 1); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; });
  const [to, setTo] = useState<string | null>(today());
  const [data, setData] = useState<Acc | null>(null);
  const load = useCallback(() => {
    get<Acc>('/cycle-count/accuracy', { from: from ?? undefined, to: to ?? undefined, warehouseId: wh ?? undefined }).then(setData, (e) => toast(errorText(e), 'error'));
  }, [from, to, wh]);
  useEffect(() => load(), [load]);
  type D = Acc['detail'][number];
  const cols: Column<D>[] = [
    { key: 'date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'stocktake_no', title: 'Biên bản', width: 110 },
    { key: 'cycle', title: 'Loại', width: 90, value: (d) => (d.cycle ? 'Luân phiên' : 'Toàn kho') },
    { key: 'abc_class', title: 'Nhóm', width: 60 },
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 200 },
    { key: 'system_qty', title: 'Sổ sách', type: 'number', decimals: 3, width: 90 },
    { key: 'actual_qty', title: 'Thực tế', type: 'number', decimals: 3, width: 90 },
    { key: 'diff_qty', title: 'Chênh lệch', type: 'number', decimals: 3, width: 90 },
    { key: 'diff_value', title: 'Giá trị lệch', type: 'money', width: 110, total: true },
    { key: 'within', title: 'Trong dung sai', width: 110, render: (d) => <span className={'badge ' + (d.within ? 'badge-ok' : 'badge-err')}>{d.within ? 'Đúng' : 'Vượt'}</span>, value: (d) => (d.within ? 'Đúng' : 'Vượt') },
  ];
  return (
    <>
      <div className="toolbar">
        <select className="inp tb-select" value={wh ?? ''} onChange={(e) => setWh(e.target.value ? Number(e.target.value) : null)} aria-label="Kho">
          <option value="">Mọi kho</option>
          {warehouses.map((w) => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}
        </select>
        <span className="muted">Từ</span><DateInput value={from} onChange={setFrom} />
        <span className="muted">đến</span><DateInput value={to} onChange={setTo} />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Nạp</button>
      </div>
      {data && (
        <table className="plain-table" style={{ margin: '6px 0' }} data-testid="cc-accuracy">
          <thead><tr><th>Nhóm</th><th className="r">Mặt hàng</th><th className="r">Dung sai</th><th className="r">Lượt đếm</th><th className="r">Đúng</th><th className="r">Độ chính xác (lượt)</th>
            <th className="r">Giá trị lệch tuyệt đối</th><th className="r">Độ chính xác (giá trị)</th><th className="r">Lượt cần đếm</th><th className="r">Tuân thủ lịch</th></tr></thead>
          <tbody>{data.by_class.map((c) => <tr key={c.abc_class}><td className="b">{c.abc_class}</td><td className="r">{c.items}</td><td className="r">{pct(c.tolerance)}</td><td className="r">{c.counts}</td>
            <td className="r">{c.within}</td><td className="r b">{pct(c.accuracy)}</td><td className="r">{fmtMoney(c.abs_diff_value)}</td><td className="r">{pct(c.value_accuracy)}</td>
            <td className="r">{c.required.toLocaleString('vi-VN')}</td><td className="r">{pct(c.compliance)}</td></tr>)}</tbody>
        </table>
      )}
      <div className="split-fill">
        <DataGrid rows={data?.detail ?? []} columns={cols} rowKey={(d) => `${d.stocktake_id}:${d.item_code}`} storageKey="inventory/cycle-count/accuracy"
          exportName="Do chinh xac ton kho" emptyText="Chưa có biên bản kiểm kê đã xử lý trong khoảng ngày" />
      </div>
      <p className="muted small">Mỗi lượt = một mặt hàng trong một biên bản đã xử lý (cộng các vị trí). Đúng khi chênh lệch không vượt dung sai của nhóm (và giá trị chênh lệch tối đa nếu có).
        Độ chính xác giá trị = 1 − giá trị lệch tuyệt đối / giá trị sổ sách đã đếm. Lượt cần đếm = số mặt hàng của nhóm × số lần đếm / năm × số ngày / 365.</p>
    </>
  );
}

// ---------------------------------------------------------------- chính sách
function PolicyTab({ value, onSaved }: { value: PolicyResp; onSaved: () => void }) {
  const [f, setF] = useState<Policy>({ ...value.policy, start_date: value.policy.start_date?.slice(0, 10) ?? null });
  const [err, setErr] = useState('');
  const canPost = can('voucher.post');
  const set = (p: Partial<Policy>) => setF((x) => ({ ...x, ...p }));
  async function save() {
    setErr('');
    try { await put('/cycle-count/policy', f); toast('Đã lưu chính sách kiểm kê luân phiên.'); onSaved(); } catch (e) { setErr(errorText(e)); }
  }
  const num = (k: keyof Policy, label: string, dec = 0) => <label className="fld"><span>{label}</span>
    <MoneyInput value={f[k] as number} decimals={dec} disabled={!canPost} onChange={(v) => set({ [k]: v ?? 0 } as Partial<Policy>)} /></label>;
  const interval = useMemo(() => [f.counts_a, f.counts_b, f.counts_c].map((c) => (c > 0 ? Math.ceil(365 / c) : 0)), [f.counts_a, f.counts_b, f.counts_c]);
  return (
    <div className="card" style={{ maxWidth: 900 }} data-testid="cc-policy">
      <div className="card-title">Phân loại ABC</div>
      <div className="cc-row">
        <label className="fld" style={{ minWidth: 280 }}><span>Tiêu chí</span><select value={f.basis} disabled={!canPost} onChange={(e) => set({ basis: e.target.value as Policy['basis'] })}>
          {value.bases.map((b) => <option key={b.code} value={b.code}>{b.name}</option>)}</select></label>
        {num('months', 'Số tháng xét')}{num('a_pct', 'Ngưỡng luỹ kế A (%)', 2)}{num('b_pct', 'Ngưỡng luỹ kế B (%)', 2)}
      </div>
      <div className="card-title">Tần suất đếm (lần / năm)</div>
      <div className="cc-row">
        {num('counts_a', `Nhóm A (${interval[0]} ngày)`)}{num('counts_b', `Nhóm B (${interval[1]} ngày)`)}{num('counts_c', `Nhóm C (${interval[2]} ngày)`)}
        <label className="fld"><span>Ngày bắt đầu lịch</span><DateInput value={f.start_date} disabled={!canPost} onChange={(v) => set({ start_date: v })} /></label>
      </div>
      <div className="card-title">Dung sai chênh lệch số lượng (%)</div>
      <div className="cc-row">
        {num('tol_a', 'Nhóm A', 2)}{num('tol_b', 'Nhóm B', 2)}{num('tol_c', 'Nhóm C', 2)}{num('tol_value', 'Giá trị chênh lệch tối đa (0 = không xét)')}
        <label className="fld fld-check" style={{ alignSelf: 'center' }}><input type="checkbox" checked={f.blind} disabled={!canPost} onChange={(e) => set({ blind: e.target.checked })} /> Đếm mù mặc định</label>
      </div>
      {err && <div className="form-error">{err}</div>}
      {canPost && <button className="btn btn-primary" onClick={() => void save()} data-testid="cc-policy-save"><Save size={14} /> Lưu chính sách</button>}
      <p className="muted small">Mặc định theo thông lệ quản trị kho: A đếm hằng tháng, B hằng quý, C hằng năm; dung sai A chặt hơn C. Các mức là tham số của đơn vị — kế toán trưởng / thủ kho
        trưởng quyết định. Dòng vượt dung sai phải ghi nguyên nhân / kết quả đếm lại trước khi xử lý chênh lệch.</p>
    </div>
  );
}
