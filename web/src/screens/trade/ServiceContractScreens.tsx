import { useCallback, useEffect, useMemo, useState } from 'react';
import { CalendarPlus, Pencil, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { CLAIM_KIND, CLAIM_STATUS, type ClaimPrefill } from './SerialScreens';

type Contract = {
  id: number; code: string; name: string; partner_id: number; partner_code: string; partner_name: string; start_date: string; end_date: string;
  interval_months: number; fee: number; note: string | null; is_active: boolean; serial_count: number; ticket_count: number; in_force: boolean;
  revenue_account: string | null; invoice_voucher_id: number | null; invoice_voucher_type: string | null; invoice_no: string | null;
  deferred_id: number | null; deferred_code: string | null; fee_months: number | null; fee_allocated: number; fee_remaining: number | null;
};
type FeeSource = { voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; amount: number; description: string | null };

/** Số tháng phân bổ phí: từ ngày bắt đầu đến hết ngày hết hạn, lẻ ngày làm tròn lên (như máy chủ). */
function feeMonths(start: string, end: string): number {
  const s = new Date(start + 'T00:00:00');
  const stop = new Date(end + 'T00:00:00');
  stop.setDate(stop.getDate() + 1);
  const add = (n: number) => {
    const d = new Date(s.getFullYear(), s.getMonth() + n, 1);
    d.setDate(Math.min(s.getDate(), new Date(d.getFullYear(), d.getMonth() + 1, 0).getDate()));
    return d;
  };
  let n = (stop.getFullYear() - s.getFullYear()) * 12 + stop.getMonth() - s.getMonth();
  if (add(n) > stop) n--;
  if (add(n) < stop) n++;
  return Math.max(1, n);
}
type Visit = {
  contract_id: number; contract_code: string; contract_name: string; partner_id: number; partner_name: string; planned_date: string;
  ticket_id: number | null; ticket_no: string | null; ticket_status: keyof typeof CLAIM_STATUS | null; state: 'done' | 'closed' | 'open' | 'overdue' | 'soon' | 'planned';
};
type Detail = {
  serials: { id: number; serial_no: string; item_code: string; item_name: string }[];
  tickets: { id: number; claim_no: string; received_date: string; kind: keyof typeof CLAIM_KIND; status: keyof typeof CLAIM_STATUS; planned_date: string | null; issue: string }[];
  visits: Visit[];
};

const STATE: Record<Visit['state'], string> = { done: 'Đã làm', closed: 'Đã đóng', open: 'Đang làm', overdue: 'Quá hạn', soon: 'Sắp đến hạn', planned: 'Kế hoạch' };
const STATE_CLASS: Record<Visit['state'], string> = { done: 'badge-ok', closed: '', open: 'badge', overdue: 'badge-err', soon: 'badge-warn', planned: '' };

/** Lập phiếu bảo trì cho một kỳ của hợp đồng. */
const makeVisitTicket = (v: Visit) => drillTo('sales/warranty', {
  prefill: { kind: 'maintenance', contract_id: v.contract_id, planned_date: v.planned_date.slice(0, 10), partner_id: v.partner_id,
    issue: `Bảo trì định kỳ theo hợp đồng ${v.contract_code}` } satisfies ClaimPrefill,
});

function visitColumns(withContract: boolean): Column<Visit>[] {
  return [
    { key: 'planned_date', title: 'Kỳ bảo trì', type: 'date', width: 100 },
    ...(withContract ? [
      { key: 'contract_code', title: 'Hợp đồng', width: 110 } as Column<Visit>,
      { key: 'partner_name', title: 'Khách hàng', width: 200 } as Column<Visit>,
      { key: 'contract_name', title: 'Nội dung', width: 220 } as Column<Visit>,
    ] : []),
    {
      key: 'state', title: 'Tình trạng', width: 110, align: 'center', value: (v) => STATE[v.state],
      render: (v) => <span className={'badge ' + STATE_CLASS[v.state]}>{STATE[v.state]}</span>,
    },
    { key: 'ticket_no', title: 'Phiếu bảo trì', width: 120 },
    { key: 'ticket_status', title: 'Xử lý', width: 120, value: (v) => (v.ticket_status ? CLAIM_STATUS[v.ticket_status] : '') },
  ];
}

/** Hợp đồng dịch vụ / bảo trì: khách hàng, thời hạn, phí, chu kỳ bảo trì, thiết bị (serial); các kỳ bảo trì và phiếu dịch vụ theo hợp đồng. */
export function ServiceContractScreen() {
  const [rows, setRows] = useState<Contract[]>([]);
  const [sel, setSel] = useState<Contract | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [loading, setLoading] = useState(false);
  const [editor, setEditor] = useState<{ row: Contract | null } | null>(null);
  const canEdit = can('voucher.edit');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<Contract[]>('/service-contracts');
      setRows(data);
      setSel((s) => data.find((r) => r.id === (selectId ?? s?.id)) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, []);
  useEffect(() => {
    load();
  }, [load]);
  useEffect(() => {
    if (!sel) return setDetail(null);
    let alive = true;
    get<Detail>(`/service-contracts/${sel.id}`).then((d) => alive && setDetail(d), (e) => toast(errorText(e), 'error'));
    return () => {
      alive = false;
    };
  }, [sel]);

  async function remove(r: Contract) {
    if (!(await confirmDialog(<>Xoá hợp đồng dịch vụ <b>{r.code}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/service-contracts/${r.id}`);
      toast('Đã xoá.');
      setSel(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Contract>[]>(() => [
    { key: 'code', title: 'Số hợp đồng', width: 110, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Nội dung', width: 240 },
    { key: 'partner_name', title: 'Khách hàng', width: 200 },
    { key: 'start_date', title: 'Từ ngày', type: 'date', width: 92 },
    { key: 'end_date', title: 'Đến ngày', type: 'date', width: 92 },
    { key: 'interval_months', title: 'Chu kỳ bảo trì', width: 110, value: (r) => (r.interval_months ? `${r.interval_months} tháng` : 'Không định kỳ') },
    { key: 'fee', title: 'Phí hợp đồng', type: 'money', width: 120, total: true },
    { key: 'revenue_account', title: 'Phân bổ vào TK', width: 100, align: 'center', value: (r) => r.revenue_account ?? '' },
    {
      key: 'invoice_no', title: 'Chứng từ thu phí', width: 120,
      render: (r) => (r.invoice_no ? r.invoice_no : r.revenue_account ? <span className="badge badge-warn">Chưa gắn</span> : ''),
    },
    { key: 'fee_allocated', title: 'Đã phân bổ', type: 'money', width: 120, total: true },
    { key: 'fee_remaining', title: 'Còn lại (3387)', type: 'money', width: 120, total: true },
    { key: 'serial_count', title: 'Thiết bị', type: 'number', decimals: 0, width: 80 },
    { key: 'ticket_count', title: 'Phiếu dịch vụ', type: 'number', decimals: 0, width: 100 },
    {
      key: 'in_force', title: 'Hiệu lực', width: 100, align: 'center', value: (r) => (r.in_force ? 'Đang hiệu lực' : r.is_active ? 'Ngoài thời hạn' : 'Ngừng'),
      render: (r) => <span className={'badge ' + (r.in_force ? 'badge-ok' : 'badge-warn')}>{r.in_force ? 'Đang hiệu lực' : r.is_active ? 'Ngoài thời hạn' : 'Ngừng'}</span>,
    },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditor({ row: null })}><Plus size={15} /> Mới</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditor({ row: sel })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <a className="link small" onClick={() => drillTo('sales/maintenance-schedule', {})}>Lịch bảo trì</a>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={(r) => canEdit && setEditor({ row: r })}
          rowClass={(r) => (r.is_active ? undefined : 'row-inactive')} loading={loading} storageKey="service-contracts" exportName="Hop dong dich vu"
          emptyText="Chưa có hợp đồng dịch vụ" />
      </div>
      <div className="split-bottom">
        <div className="panel-title">
          {sel ? <>Hợp đồng {sel.code} — thiết bị: {detail?.serials.length ? detail.serials.map((s) => `${s.serial_no} (${s.item_code})`).join(', ') : 'mọi thiết bị của khách'}
            {detail && detail.tickets.length > 0 ? ` · ${detail.tickets.length} phiếu dịch vụ` : ''}</> : 'Chọn một hợp đồng'}
        </div>
        <DataGrid rows={detail?.visits ?? []} columns={visitColumns(false)} rowKey={(v) => v.planned_date} storageKey="service-contracts.visits"
          rowMenu={(v) => [{ label: 'Lập phiếu bảo trì', icon: <CalendarPlus size={14} />, onClick: () => makeVisitTicket(v), disabled: !canEdit || !!v.ticket_id }]}
          exportName={`Lich bao tri ${sel?.code ?? ''}`} emptyText="Hợp đồng không bảo trì định kỳ" />
      </div>
      {editor && <ContractEditor row={editor.row} onClose={() => setEditor(null)} onSaved={(id) => load(id)} />}
    </div>
  );
}

function ContractEditor({ row, onClose, onSaved }: { row: Contract | null; onClose: () => void; onSaved: (id: number) => void }) {
  const today = isoToday() as string;
  const [f, setF] = useState({
    code: row?.code ?? '', name: row?.name ?? '', partner_id: row?.partner_id ?? null as number | null,
    start_date: (row?.start_date?.slice(0, 10) ?? today) as string | null,
    end_date: (row?.end_date?.slice(0, 10) ?? `${Number(today.slice(0, 4)) + 1}${today.slice(4)}`) as string | null,
    interval_months: (row?.interval_months ?? 3) as number | null, fee: (row ? Number(row.fee) : null) as number | null, note: row?.note ?? '',
    is_active: row?.is_active ?? true, serials: '',
    defer: !!row?.revenue_account, revenue_account: row?.revenue_account ?? '5113', invoice_voucher_id: (row?.invoice_voucher_id ?? null) as number | null,
  });
  const [sources, setSources] = useState<FeeSource[]>([]);
  const accounts = useCatalog('accounts');
  const revenueOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_detail && a.is_active && (a.code.startsWith('5') || a.code.startsWith('711')))
    .map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  useEffect(() => {
    if (!f.defer || !f.partner_id) return setSources([]);
    let alive = true;
    get<FeeSource[]>('/service-contracts/invoice-sources', { partnerId: f.partner_id, contractId: row?.id })
      .then((d) => alive && setSources(d), (e) => setErr(errorText(e)));
    return () => {
      alive = false;
    };
  }, [f.defer, f.partner_id, row?.id]);
  const sourceOpts = useMemo<ComboOption[]>(() => sources.map((x) => ({
    value: String(x.voucher_id), code: x.voucher_no,
    label: `${x.voucher_no} · ${x.posting_date.slice(0, 10).split('-').reverse().join('/')} · ${fmtMoney(x.amount)}${x.description ? ' · ' + x.description : ''}`,
  })), [sources]);
  const months = f.defer && f.start_date && f.end_date && f.end_date >= f.start_date ? feeMonths(f.start_date, f.end_date) : null;
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const partners = useCatalog('partners');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active && p.is_customer).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  useEffect(() => {
    if (!row) return;
    get<Detail>(`/service-contracts/${row.id}`).then((d) => setF((x) => ({ ...x, serials: d.serials.map((s) => s.serial_no).join('\n') })), (e) => setErr(errorText(e)));
  }, [row]);

  async function save() {
    setErr('');
    if (!f.partner_id) return setErr('Chưa chọn khách hàng.');
    if (!f.start_date || !f.end_date) return setErr('Chưa nhập thời hạn hợp đồng.');
    const body = {
      code: f.code, name: f.name, partner_id: f.partner_id, start_date: f.start_date, end_date: f.end_date, interval_months: f.interval_months ?? 0,
      fee: f.fee ?? 0, note: f.note || null, is_active: f.is_active, serials: f.serials.split(/[\r\n,;\t]+/).map((s) => s.trim()).filter(Boolean),
      revenue_account: f.defer ? f.revenue_account || null : null, invoice_voucher_id: f.defer ? f.invoice_voucher_id : null,
    };
    if (f.defer && !f.revenue_account) return setErr('Chưa chọn TK doanh thu để phân bổ phí.');
    setBusy(true);
    try {
      const r = row ? await put<{ id: number }>(`/service-contracts/${row.id}`, body) : await post<{ id: number }>('/service-contracts', body);
      toast('Đã lưu hợp đồng dịch vụ.');
      onSaved(r.id);
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title={`${row ? 'Sửa' : 'Thêm'} hợp đồng dịch vụ, bảo trì`} onClose={onClose} width={760}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}><Save size={15} /> Lưu</button></>}>
      <div className="form-grid" data-testid="contract-form">
        <label className="fld"><span>Số hợp đồng<i className="req">*</i></span><input className="inp" value={f.code} autoFocus onChange={(e) => setF({ ...f, code: e.target.value })} /></label>
        <label className="fld span2"><span>Nội dung<i className="req">*</i></span><input className="inp" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></label>
        <label className="fld span2"><span>Khách hàng<i className="req">*</i></span>
          <Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} dropdownWidth={420} onChange={(v) => setF({ ...f, partner_id: v ? Number(v) : null })} />
        </label>
        <label className="fld"><span>Phí hợp đồng</span><MoneyInput value={f.fee} decimals={0} onChange={(v) => setF({ ...f, fee: v })} /></label>
        <label className="fld"><span>Từ ngày<i className="req">*</i></span><DateInput value={f.start_date} onChange={(v) => setF({ ...f, start_date: v })} /></label>
        <label className="fld"><span>Đến ngày<i className="req">*</i></span><DateInput value={f.end_date} onChange={(v) => setF({ ...f, end_date: v })} /></label>
        <label className="fld" title="0 = không bảo trì định kỳ (chỉ sửa chữa khi có yêu cầu)"><span>Chu kỳ bảo trì (tháng)</span>
          <MoneyInput value={f.interval_months} decimals={0} onChange={(v) => setF({ ...f, interval_months: v })} /></label>
        <label className="fld span3"><span>Thiết bị theo hợp đồng — mỗi dòng một serial (trống = không giới hạn thiết bị)</span>
          <textarea className="inp" rows={4} style={{ fontFamily: 'monospace' }} value={f.serials} onChange={(e) => setF({ ...f, serials: e.target.value })} /></label>
        <label className="fld fld-check span3"><input type="checkbox" checked={f.defer} onChange={(e) => setF({ ...f, defer: e.target.checked })} />
          Phân bổ phí vào doanh thu theo thời hạn hợp đồng (qua TK 3387 doanh thu chưa thực hiện)</label>
        {f.defer && <>
          <label className="fld"><span>TK doanh thu<i className="req">*</i></span>
            <Combo value={f.revenue_account || null} options={revenueOpts} showValue dropdownWidth={360} onChange={(v) => setF({ ...f, revenue_account: v ?? '' })} /></label>
          <label className="fld span2" title="Hoá đơn / phiếu thu phí hợp đồng của khách đã ghi sổ, ghi Có TK 3387 (vd hoá đơn bán mặt hàng dịch vụ có TK doanh thu 3387)">
            <span>Chứng từ thu phí (ghi Có 3387)</span>
            <Combo value={f.invoice_voucher_id ? String(f.invoice_voucher_id) : null} options={sourceOpts} dropdownWidth={480}
              placeholder={f.partner_id ? (sources.length ? 'Chọn chứng từ' : 'Khách chưa có chứng từ ghi Có 3387') : 'Chọn khách hàng trước'}
              onChange={(v) => setF({ ...f, invoice_voucher_id: v ? Number(v) : null })} /></label>
          <div className="span3 muted small" data-testid="fee-plan">
            {months && f.fee
              ? <>Phân bổ {fmtMoney(f.fee)} trong {months} tháng (≈ {fmtMoney(Math.round(f.fee / months))} / tháng) từ tháng {f.start_date!.slice(5, 7)}/{f.start_date!.slice(0, 4)}
                {' '}— Nợ 3387 / Có {f.revenue_account || '…'} ở Thực hiện cuối kỳ (bước phân bổ doanh thu chưa thực hiện).</>
              : 'Nhập phí và thời hạn hợp đồng.'}
          </div>
        </>}
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
        <label className="fld fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang hiệu lực</label>
      </div>
    </Dialog>
  );
}

/** Lịch bảo trì: các kỳ bảo trì theo hợp đồng trong khoảng ngày (quá hạn, sắp đến hạn, đã lập phiếu); lập phiếu bảo trì cho kỳ. */
export function MaintenanceScheduleScreen() {
  const [from, setFrom] = useState<string | null>(`${(isoToday() as string).slice(0, 4)}-01-01`);
  const [to, setTo] = useState<string | null>(`${(isoToday() as string).slice(0, 4)}-12-31`);
  const [rows, setRows] = useState<Visit[]>([]);
  const [loading, setLoading] = useState(false);
  const canEdit = can('voucher.edit');
  const load = useCallback(async () => {
    setLoading(true);
    try {
      setRows(await get<Visit[]>('/service-contracts/schedule', { from, to }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [from, to]);
  useEffect(() => {
    load();
  }, [load]);
  const pending = rows.filter((v) => v.state === 'overdue' || v.state === 'soon').length;
  return (
    <div className="split">
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <span className="muted small">{pending ? `${pending} kỳ quá hạn / sắp đến hạn chưa lập phiếu.` : 'Không có kỳ quá hạn.'} Bấm chuột phải vào kỳ để lập phiếu bảo trì.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={visitColumns(true)} rowKey={(v) => `${v.contract_id}-${v.planned_date}`} loading={loading}
          rowClass={(v) => (v.state === 'overdue' ? 'row-overdue' : undefined)}
          onOpen={(v) => canEdit && !v.ticket_id && makeVisitTicket(v)}
          rowMenu={(v) => [{ label: 'Lập phiếu bảo trì', icon: <CalendarPlus size={14} />, onClick: () => makeVisitTicket(v), disabled: !canEdit || !!v.ticket_id }]}
          storageKey="maintenance-schedule" exportName="Lich bao tri" emptyText="Không có kỳ bảo trì trong khoảng ngày" />
      </div>
    </div>
  );
}

