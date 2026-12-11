import { useEffect, useMemo, useState } from 'react';
import { Banknote, ClipboardList, FilePlus2, Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { TRADE_TYPES, openTradeVoucher } from './tradeTypes';
import { voucherDef } from '../voucherTypes';

export type ContractKind = 'sale' | 'purchase';
type Status = 'active' | 'done' | 'cancelled';
const STATUS: Record<Status, string> = { active: 'Đang thực hiện', done: 'Đã thanh lý', cancelled: 'Huỷ' };
const ALERT: Record<string, string> = { over: 'Vượt giá trị', expired: 'Quá hạn', expiring: 'Sắp hết hạn' };

type ContractRow = {
  id: number; kind: ContractKind; code: string; name: string; partner_id: number; partner_code: string; partner_name: string;
  sign_date: string; start_date: string | null; end_date: string | null; value: number; prior_invoiced: number; prior_paid: number;
  status: Status; job_id: number | null; job_code: string | null; payment_terms: string | null; note: string | null;
  ordered: number; invoiced: number; paid: number; outstanding: number; remaining_value: number; percent: number | null; advance: number;
  revenue: number | null; cogs: number | null; gross_profit: number | null; other_costs: number | null; profit: number | null;
  days_left: number | null; alert: string | null; voucher_count: number; order_count: number;
};
type DocRow = {
  key: string; kind: 'order' | 'voucher'; id: number; type: string; no: string; date: string; invoice_no: string | null; status: string;
  description: string | null; amount: number; paid: number | null; remaining: number | null; advance_left: number | null;
};
type Detail = {
  contract: ContractRow;
  orders: { id: number; kind: string; order_no: string; order_date: string; status: string; description: string | null; amount: number }[];
  vouchers: { id: number; voucher_type: string; voucher_no: string; voucher_date: string; invoice_no: string | null; status: string; description: string | null;
    amount: number; paid: number | null; remaining: number | null; is_payment: boolean; advance_left: number | null }[];
};
export type ContractOption = { id: number; kind: ContractKind; code: string; name: string; partner_id: number; status: Status; value: number; end_date: string | null };

const ORDER_SCREEN: Record<string, string> = { SO: 'sales/orders', PO: 'purchase/orders' };
/** Phiếu thu / chi, báo có / báo nợ gắn hợp đồng. */
const CASH_SCREEN: Record<string, string> = { PT: 'cash/receipts', PC: 'cash/payments', BC: 'cash/bank-credit', BN: 'cash/bank-debit' };
const ORDER_STATUS: Record<string, string> = { open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };

/** Ô chọn hợp đồng trên chứng từ / đơn hàng: hợp đồng cùng loại, cùng đối tượng, đang thực hiện (giữ hợp đồng đã chọn dù đã thanh lý). */
export function ContractCombo({ kind, partnerId, value, onChange, disabled }: {
  /** Trống: hợp đồng bán và mua (phiếu thu / chi). */
  kind?: ContractKind; partnerId: number | null; value: number | null; onChange: (v: number | null) => void; disabled?: boolean;
}) {
  const [all, setAll] = useState<ContractOption[]>([]);
  useEffect(() => {
    if (!can('voucher.view')) return;
    get<ContractOption[]>('/contracts/options', { kind }).then(setAll, () => undefined);
  }, [kind]);
  const opts = useMemo<ComboOption[]>(() => all
    .filter((c) => c.partner_id === partnerId && (c.status === 'active' || c.id === value))
    .map((c) => ({ value: String(c.id), code: c.code,
      label: (kind ? '' : c.kind === 'sale' ? 'Bán: ' : 'Mua: ') + c.name + (c.status !== 'active' ? ` (${STATUS[c.status].toLowerCase()})` : '') })), [all, partnerId, value, kind]);
  // Đổi đối tượng → bỏ hợp đồng không còn khớp.
  useEffect(() => {
    if (value && all.length > 0 && !all.some((c) => c.id === value && c.partner_id === partnerId)) onChange(null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [partnerId, all]);
  return (
    <Combo value={value ? String(value) : null} options={opts} allowClear dropdownWidth={420} disabled={disabled}
      placeholder={!partnerId ? 'Chọn đối tượng trước' : opts.length === 0 ? 'Không có hợp đồng' : 'Không theo hợp đồng'}
      onChange={(v) => onChange(v ? Number(v) : null)} />
  );
}

/**
 * Hợp đồng bán / mua: giá trị hợp đồng (gồm thuế GTGT), thời hạn; tình hình thực hiện lấy từ đơn hàng và chứng từ gắn hợp đồng —
 * đã đặt hàng, đã xuất / nhận hoá đơn, đã thu / trả (theo đối trừ công nợ), còn phải thu / trả, giá trị còn lại; cảnh báo hết hạn, vượt giá trị.
 */
export function ContractScreen({ kind }: { kind: ContractKind }) {
  const sale = kind === 'sale';
  const [status, setStatus] = useState<Status | ''>('active');
  const [asOf, setAsOf] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<ContractRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<ContractRow | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [editing, setEditing] = useState<ContractRow | 'new' | null>(null);
  const canEdit = can('voucher.edit');

  async function load() {
    setLoading(true);
    try {
      const r = await get<ContractRow[]>('/contracts', { kind, status: status || undefined, asOf: asOf ?? undefined });
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [kind, status, asOf]);
  useEffect(() => {
    if (!sel) return setDetail(null);
    get<Detail>(`/contracts/${sel.id}`, { asOf: asOf ?? undefined }).then(setDetail, () => setDetail(null));
  }, [sel, asOf]);

  const cols = useMemo<Column<ContractRow>[]>(() => [
    { key: 'code', title: 'Số hợp đồng', width: 120 },
    { key: 'sign_date', title: 'Ngày ký', type: 'date', width: 88 },
    { key: 'partner_name', title: sale ? 'Khách hàng' : 'Nhà cung cấp', width: 200 },
    { key: 'name', title: 'Nội dung', width: 220 },
    { key: 'value', title: 'Giá trị HĐ', type: 'money', width: 120, total: true },
    { key: 'ordered', title: 'Đã đặt hàng', type: 'money', width: 116, total: true },
    { key: 'invoiced', title: sale ? 'Đã xuất HĐ' : 'Đã nhận HĐ', type: 'money', width: 116, total: true },
    { key: 'paid', title: sale ? 'Đã thu' : 'Đã trả', type: 'money', width: 116, total: true },
    { key: 'outstanding', title: sale ? 'HĐ còn phải thu' : 'HĐ còn phải trả', type: 'money', width: 120, total: true },
    { key: 'advance', title: sale ? 'Ứng trước chưa trừ' : 'Trả trước chưa trừ', type: 'money', width: 120, total: true },
    { key: 'remaining_value', title: 'Còn lại chưa thực hiện', type: 'money', width: 130, total: true },
    ...(sale ? [
      { key: 'revenue', title: 'Doanh thu', type: 'money', width: 120, total: true },
      { key: 'cogs', title: 'Giá vốn', type: 'money', width: 116, total: true },
      { key: 'gross_profit', title: 'Lãi gộp', type: 'money', width: 116, total: true },
      { key: 'other_costs', title: 'CP khác (vụ việc)', type: 'money', width: 120, total: true },
      { key: 'profit', title: 'Lãi (lỗ)', type: 'money', width: 120, total: true, cellClass: (r: ContractRow) => ((r.profit ?? 0) < 0 ? 'text-err' : undefined) },
    ] as Column<ContractRow>[] : []),
    { key: 'percent', title: '% thực hiện', width: 80, align: 'right', value: (r) => (r.percent == null ? '' : `${r.percent.toLocaleString('vi-VN')}%`) },
    { key: 'end_date', title: 'Hết hạn', type: 'date', width: 88 },
    { key: 'days_left', title: 'Còn (ngày)', width: 74, align: 'right', value: (r) => (r.status === 'active' && r.days_left != null ? String(r.days_left) : '') },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => STATUS[r.status] },
    { key: 'alert', title: 'Cảnh báo', width: 100, value: (r) => (r.alert ? ALERT[r.alert] : ''),
      render: (r) => (r.alert ? <span className={r.alert === 'expiring' ? 'text-warn' : 'text-err'}>{ALERT[r.alert]}</span> : null) },
    { key: 'job_code', title: 'Dự án', width: 90 },
  ], [sale]);

  const docs = useMemo<DocRow[]>(() => {
    if (!detail) return [];
    return [
      ...detail.orders.map((o) => ({ key: `o${o.id}`, kind: 'order' as const, id: o.id, type: o.kind === 'SO' ? 'Đơn đặt hàng' : 'Đơn mua hàng', no: o.order_no,
        date: o.order_date, invoice_no: null, status: ORDER_STATUS[o.status] ?? o.status, description: o.description, amount: o.amount, paid: null, remaining: null,
        advance_left: null })),
      ...detail.vouchers.map((v) => ({ key: `v${v.id}`, kind: 'voucher' as const, id: v.id,
        type: (TRADE_TYPES as Record<string, { title: string }>)[v.voucher_type]?.title ?? voucherDef(v.voucher_type).title, no: v.voucher_no,
        date: v.voucher_date, invoice_no: v.invoice_no, status: v.status === 'posted' ? 'Đã ghi sổ' : 'Chưa ghi sổ', description: v.description, amount: v.amount,
        paid: v.paid, remaining: v.remaining, advance_left: v.advance_left })),
    ];
  }, [detail]);
  const docCols = useMemo<Column<DocRow>[]>(() => [
    { key: 'type', title: 'Loại', width: 130 },
    { key: 'no', title: 'Số', width: 110, render: (r) => <span className="link">{r.no}</span> },
    { key: 'date', title: 'Ngày', type: 'date', width: 88 },
    { key: 'invoice_no', title: 'Số hoá đơn', width: 96 },
    { key: 'description', title: 'Diễn giải', width: 260 },
    { key: 'amount', title: 'Số tiền (gồm thuế)', type: 'money', width: 128 },
    { key: 'paid', title: sale ? 'Đã thu' : 'Đã trả', type: 'money', width: 116, total: true },
    { key: 'remaining', title: 'Còn nợ', type: 'money', width: 116, total: true },
    { key: 'advance_left', title: sale ? 'Ứng trước chưa trừ' : 'Trả trước chưa trừ', type: 'money', width: 124, total: true },
    { key: 'status', title: 'Trạng thái', width: 110 },
  ], [sale]);

  function openDoc(r: DocRow) {
    if (r.kind === 'order') {
      const k = detail?.orders.find((o) => o.id === r.id)?.kind;
      if (k && ORDER_SCREEN[k]) drillTo(ORDER_SCREEN[k], { open: r.id });
      return;
    }
    const t = detail?.vouchers.find((v) => v.id === r.id)?.voucher_type;
    if (!t) return;
    if (CASH_SCREEN[t]) drillTo(CASH_SCREEN[t], { open: r.id });
    else openTradeVoucher(t, r.id);
  }

  /** Thu / trả tiền theo hợp đồng: phiếu thu (bán) / phiếu chi (mua) điền sẵn đối tượng, hợp đồng, TK công nợ và số còn phải thu / trả. */
  function makePayment() {
    if (!sel) return;
    const left = Math.max(0, sel.outstanding - sel.advance);
    const prefill = {
      header: {
        partner_id: sel.partner_id, partner_name: sel.partner_name, partner_address: null, contact_person: null,
        description: `${sale ? 'Thu tiền' : 'Trả tiền'} theo hợp đồng ${sel.code}`, currency: 'VND', exchange_rate: 1, bank_account_id: null,
        header_account: '1111', attachments_count: 0, due_date: null, contract_id: sel.id,
      },
      lines: [{
        debit_account: sale ? null : '331', credit_account: sale ? '131' : null, amount: left || null,
        description: `${sale ? 'Thu tiền' : 'Trả tiền'} theo hợp đồng ${sel.code}`, partner_id: null, job_id: sel.job_id,
      }],
    };
    drillTo(sale ? 'cash/receipts' : 'cash/payments', { prefill });
  }

  async function remove() {
    if (!sel) return;
    if (!(await confirmDialog(`Xoá hợp đồng ${sel.code} - ${sel.name}?`))) return;
    try {
      await del(`/contracts/${sel.id}`);
      toast('Đã xoá hợp đồng.');
      setSel(null);
      void load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Lập đơn / hoá đơn mới điền sẵn đối tượng và hợp đồng. */
  function makeOrder() {
    if (!sel) return;
    drillTo(sale ? 'sales/orders' : 'purchase/orders', {
      prefill: { partner_id: sel.partner_id, description: `Theo hợp đồng ${sel.code}`, contract_id: sel.id },
    });
  }
  function makeInvoice() {
    if (!sel) return;
    const type = sale ? 'HD' : 'MH';
    drillTo(TRADE_TYPES[type].screen, {
      prefill: { head: { partner_id: sel.partner_id, partner_name: sel.partner_name, description: `${sale ? 'Bán hàng' : 'Mua hàng'} theo hợp đồng ${sel.code}`,
        contract_id: sel.id }, lines: [{}] },
    });
  }

  const alerts = rows.filter((r) => r.alert);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg">
          {(['active', 'done', 'cancelled', ''] as const).map((s) => (
            <button key={s || 'all'} className={status === s ? 'on' : ''} onClick={() => setStatus(s)}>{s ? STATUS[s] : 'Tất cả'}</button>
          ))}
        </div>
        <label className="tb-field">Đến ngày <DateInput value={asOf} onChange={setAsOf} /></label>
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')}><Plus size={14} /> Thêm hợp đồng</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <button className="btn" disabled={!can('voucher.edit') || sel?.status !== 'active'} onClick={makeOrder}>
          <ClipboardList size={14} /> {sale ? 'Lập đơn đặt hàng' : 'Lập đơn mua hàng'}
        </button>
        <button className="btn" disabled={!can('voucher.edit') || sel?.status !== 'active'} onClick={makeInvoice}>
          <FilePlus2 size={14} /> {sale ? 'Lập hoá đơn bán' : 'Lập chứng từ mua'}
        </button>
        <button className="btn" disabled={!can('voucher.edit') || sel?.status !== 'active'} onClick={makePayment}>
          <Banknote size={14} /> {sale ? 'Thu tiền' : 'Trả tiền'}
        </button>
        <button className="btn" onClick={() => void load()} title="Tải lại"><RefreshCw size={14} /></button>
      </div>
      {alerts.length > 0 && (
        <div className="check-strip">
          {alerts.filter((r) => r.alert === 'expired').length > 0 && <span className="text-err">{alerts.filter((r) => r.alert === 'expired').length} hợp đồng quá hạn</span>}
          {alerts.filter((r) => r.alert === 'expiring').length > 0 && <span className="text-warn">{alerts.filter((r) => r.alert === 'expiring').length} hợp đồng sắp hết hạn (≤ 30 ngày)</span>}
          {alerts.filter((r) => r.alert === 'over').length > 0 && <span className="text-err">{alerts.filter((r) => r.alert === 'over').length} hợp đồng đã xuất / nhận hoá đơn vượt giá trị</span>}
        </div>
      )}
      <div className="split-top">
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
          onOpen={(r) => canEdit && setEditing(r)} totalsOnTop storageKey={`contracts/${kind}`}
          exportName={sale ? 'Hop dong ban' : 'Hop dong mua'} emptyText={sale ? 'Chưa có hợp đồng bán' : 'Chưa có hợp đồng mua'} />
      </div>
      <div className="split-bottom">
        <div className="panel-tabs">
          <span className="on">{sel ? `Chứng từ của hợp đồng ${sel.code}` : 'Chọn một hợp đồng để xem đơn hàng, chứng từ'}</span>
          {sel && (sel.prior_invoiced > 0 || sel.prior_paid > 0) && (
            <span className="muted small">Trước khi dùng phần mềm: {sale ? 'đã xuất HĐ' : 'đã nhận HĐ'} {fmtMoney(sel.prior_invoiced)}, {sale ? 'đã thu' : 'đã trả'} {fmtMoney(sel.prior_paid)}</span>
          )}
          {sel?.payment_terms && <span className="muted small">Thanh toán: {sel.payment_terms}</span>}
          {sale && sel && sel.revenue != null && (
            <span className="small">Doanh thu {fmtMoney(sel.revenue)} · giá vốn {fmtMoney(sel.cogs)} · lãi gộp {fmtMoney(sel.gross_profit)}
              {(sel.other_costs ?? 0) !== 0 && <> · CP khác {fmtMoney(sel.other_costs)}</>} · <b className={(sel.profit ?? 0) < 0 ? 'text-err' : undefined}>lãi (lỗ) {fmtMoney(sel.profit)}</b></span>
          )}
        </div>
        <DataGrid rows={docs} columns={docCols} rowKey={(r) => r.key} onOpen={openDoc} storageKey={`contracts/${kind}/docs`}
          emptyText={sel ? 'Chưa có đơn hàng, chứng từ gắn hợp đồng này' : ''} />
      </div>
      {editing && (
        <ContractDialog kind={kind} row={editing === 'new' ? null : editing} onClose={() => setEditing(null)}
          onDone={() => { setEditing(null); void load(); }} />
      )}
    </div>
  );
}

function ContractDialog({ kind, row, onClose, onDone }: { kind: ContractKind; row: ContractRow | null; onClose: () => void; onDone: () => void }) {
  const sale = kind === 'sale';
  const partners = useCatalog('partners');
  const jobs = useCatalog('jobs');
  const [f, setF] = useState({
    code: row?.code ?? '', name: row?.name ?? '', partner_id: row?.partner_id ?? null as number | null, sign_date: (row?.sign_date ?? isoToday()) as string | null,
    start_date: row?.start_date ?? null as string | null, end_date: row?.end_date ?? null as string | null, value: (row?.value ?? null) as number | null,
    prior_invoiced: (row?.prior_invoiced || null) as number | null, prior_paid: (row?.prior_paid || null) as number | null,
    status: row?.status ?? 'active' as Status, job_id: row?.job_id ?? null as number | null, payment_terms: row?.payment_terms ?? '', note: row?.note ?? '',
  });
  const [showPrior, setShowPrior] = useState(!!(row && (row.prior_invoiced || row.prior_paid)));
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const partnerOpts = useMemo<ComboOption[]>(() => partners
    .filter((p) => (p.is_active && (sale ? p.is_customer : p.is_supplier)) || p.id === f.partner_id)
    .map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners, sale, f.partner_id]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active || j.id === f.job_id)
    .map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs, f.job_id]);
  const linked = !!row && row.voucher_count + row.order_count > 0;

  async function save() {
    if (!f.partner_id) return setErr(sale ? 'Chọn khách hàng.' : 'Chọn nhà cung cấp.');
    if (!f.name.trim()) return setErr('Nhập nội dung hợp đồng.');
    if (!f.sign_date) return setErr('Nhập ngày ký.');
    setBusy(true);
    setErr('');
    try {
      const body = { kind, code: f.code.trim() || null, name: f.name.trim(), partner_id: f.partner_id, sign_date: f.sign_date, start_date: f.start_date,
        end_date: f.end_date, value: f.value ?? 0, prior_invoiced: f.prior_invoiced ?? 0, prior_paid: f.prior_paid ?? 0, status: f.status, job_id: f.job_id,
        payment_terms: f.payment_terms || null, note: f.note || null };
      const r = row ? await put<{ code: string }>(`/contracts/${row.id}`, body) : await post<{ code: string }>('/contracts', body);
      toast(row ? 'Đã lưu hợp đồng.' : `Đã thêm hợp đồng ${r.code}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={row ? `Hợp đồng ${row.code}` : sale ? 'Thêm hợp đồng bán' : 'Thêm hợp đồng mua'} onClose={onClose} width={760}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">{linked ? 'Hợp đồng đã có chứng từ gắn: không đổi được đối tượng.' : ''}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button>
      </>}>
      <div className="form-grid">
        <label className="fld"><span>Số hợp đồng</span>
          <input className="inp" value={f.code} placeholder="Để trống: tự cấp" onChange={(e) => setF((x) => ({ ...x, code: e.target.value }))} /></label>
        <label className="fld"><span>Ngày ký<i className="req">*</i></span><DateInput value={f.sign_date} onChange={(v) => setF((x) => ({ ...x, sign_date: v }))} /></label>
        <label className="fld"><span>Trạng thái</span>
          <select className="inp" value={f.status} onChange={(e) => setF((x) => ({ ...x, status: e.target.value as Status }))}>
            {(Object.keys(STATUS) as Status[]).map((s) => <option key={s} value={s}>{STATUS[s]}</option>)}
          </select></label>
        <label className="fld span3"><span>{sale ? 'Khách hàng' : 'Nhà cung cấp'}<i className="req">*</i></span>
          <Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} disabled={linked} dropdownWidth={460} autoFocus={!row}
            onChange={(v) => setF((x) => ({ ...x, partner_id: v ? Number(v) : null }))} placeholder="Gõ mã hoặc tên…" /></label>
        <label className="fld span3"><span>Nội dung hợp đồng<i className="req">*</i></span>
          <input className="inp" value={f.name} maxLength={300} onChange={(e) => setF((x) => ({ ...x, name: e.target.value }))} /></label>
        <label className="fld"><span>Giá trị hợp đồng (VND, gồm thuế GTGT)</span><MoneyInput value={f.value} onChange={(v) => setF((x) => ({ ...x, value: v }))} /></label>
        <label className="fld"><span>Ngày hiệu lực</span><DateInput value={f.start_date} onChange={(v) => setF((x) => ({ ...x, start_date: v }))} /></label>
        <label className="fld"><span>Ngày hết hạn</span><DateInput value={f.end_date} onChange={(v) => setF((x) => ({ ...x, end_date: v }))} /></label>
        <label className="fld span2"><span>Điều khoản thanh toán</span>
          <input className="inp" value={f.payment_terms} maxLength={500} placeholder="vd. Tạm ứng 30%, thanh toán phần còn lại trong 30 ngày sau nghiệm thu"
            onChange={(e) => setF((x) => ({ ...x, payment_terms: e.target.value }))} /></label>
        <label className="fld"><span>Dự án, vụ việc</span>
          <Combo value={f.job_id ? String(f.job_id) : null} options={jobOpts} allowClear dropdownWidth={360} onChange={(v) => setF((x) => ({ ...x, job_id: v ? Number(v) : null }))} /></label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={1000} onChange={(e) => setF((x) => ({ ...x, note: e.target.value }))} /></label>
      </div>
      <label className="fld-check" style={{ margin: '10px 0 4px' }}>
        <input type="checkbox" checked={showPrior} onChange={(e) => setShowPrior(e.target.checked)} /> Hợp đồng đã thực hiện một phần trước khi dùng phần mềm
      </label>
      {showPrior && (
        <div className="form-grid">
          <label className="fld"><span>{sale ? 'Đã xuất hoá đơn' : 'Đã nhận hoá đơn'}</span><MoneyInput value={f.prior_invoiced} onChange={(v) => setF((x) => ({ ...x, prior_invoiced: v }))} /></label>
          <label className="fld"><span>{sale ? 'Đã thu' : 'Đã trả'}</span><MoneyInput value={f.prior_paid} onChange={(v) => setF((x) => ({ ...x, prior_paid: v }))} /></label>
          <span className="muted small span1" style={{ alignSelf: 'end' }}>Số tiền gồm thuế, tính đến ngày bắt đầu dùng phần mềm.</span>
        </div>
      )}
    </Dialog>
  );
}
