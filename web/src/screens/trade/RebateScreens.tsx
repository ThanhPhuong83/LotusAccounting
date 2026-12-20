import { useEffect, useMemo, useState } from 'react';
import { CheckCircle2, Copy, FileSpreadsheet, Lock, Pencil, Plus, RefreshCw, RotateCcw, Trash2, Undo2, Unlock } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, download, errorText, exportXlsx, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Chiết khấu thương mại theo doanh số (157)

type Side = 'sale' | 'purchase';
type Status = 'draft' | 'active' | 'closed';
type ListRow = {
  id: number; code: string; name: string; side: Side; partner_id: number; partner_code: string; partner_name: string; valid_from: string; valid_to: string;
  settle_period: string; basis: string; tier_method: string; value_type: string; status: Status; tiers: number; settled: number; settled_amount: number;
};
type Agreement = {
  id: number; code: string; name: string; side: Side; partner_id: number; partner_code: string; partner_name: string; contract_id: number | null;
  contract_code: string | null; valid_from: string; valid_to: string; settle_period: string; basis: 'amount' | 'quantity'; deduct_returns: boolean;
  tier_method: 'all' | 'step'; value_type: 'percent' | 'per_unit' | 'lump'; status: Status; note: string | null; created_by: string | null; created_at: string;
  approved_by: string | null; approved_at: string | null;
};
type Tier = { threshold: number; value: number };
type Scope = { item_id: number | null; item_group_id: number | null; code?: string; name?: string };
type Period = {
  from: string; to: string; state: 'settled' | 'due' | 'current' | 'future'; accrued: number;
  settlement: { id: number; method: string; settle_date: string; rebate: number; vat: number; accrual_reversed: number; vouchers: string | null; invoice_no: string | null } | null;
};
type Detail = { agreement: Agreement; tiers: Tier[]; scope: Scope[]; periods: Period[] };
type PreviewLine = {
  line_id: number; voucher_no: string; voucher_date: string; invoice_series: string | null; invoice_no: string | null; invoice_date: string | null; currency: string;
  item_code: string; item_name: string; vat_rate: number | null; quantity: number; net: number; returned_qty: number; returned_amount: number; remaining: number;
  rebate: number; vat: number;
};
type Preview = {
  period_from: string; period_to: string; gross: number; gross_qty: number; deduct: number; deduct_qty: number; basis_amount: number; basis_qty: number;
  tier_threshold: number | null; next_threshold: number | null; to_next: number | null; rebate: number; vat: number; accrued: number; last_invoice_date: string | null;
  warnings: string[]; error: string | null; lines: PreviewLine[]; candidates: { id: number; voucher_no: string; voucher_date: string; net: number }[];
};
type ProgressRow = {
  id: number; code: string; name: string; side: Side; partner_code: string; partner_name: string; basis: string; period_from: string; period_to: string;
  basis_amount: number; basis_qty: number; tier_threshold: number | null; next_threshold: number | null; to_next: number | null; rebate: number; accrued: number;
  elapsed: number; days: number;
};
type SettlementRow = {
  id: number; agreement_id: number; code: string; name: string; side: Side; partner_code: string; partner_name: string; period_from: string; period_to: string;
  method: string; settle_date: string; basis_amount: number; basis_qty: number; rebate_amount: number; vat_amount: number; accrual_reversed: number; vouchers: string | null;
};
type BangKe = {
  head: {
    id: number; agreement_id: number; code: string; name: string; side: Side; partner_code: string; partner_name: string; partner_tax_code: string | null;
    period_from: string; period_to: string; method: string; settle_date: string; basis_amount: number; basis_qty: number; tier_threshold: number | null;
    rebate_amount: number; vat_amount: number; accrual_reversed: number; note: string | null; invoice_voucher_no: string | null; reversal_voucher_no: string | null;
    created_by: string | null; created_at: string;
  };
  lines: { voucher_no: string; voucher_date: string; invoice_series: string | null; invoice_no: string | null; invoice_date: string | null; item_code: string; item_name: string;
    basis_amount: number; basis_qty: number; rebate_amount: number; vat_rate: number | null; vat_amount: number }[];
  vouchers: { id: number; voucher_type: string; voucher_no: string; voucher_date: string; invoice_series: string | null; invoice_no: string | null; invoice_date: string | null }[];
  current_basis_amount: number; current_basis_qty: number;
};

export const SETTLE: Record<string, string> = { month: 'Tháng', quarter: 'Quý', half: 'Nửa năm', year: 'Năm', whole: 'Cả thời hạn' };
const BASIS: Record<string, string> = { amount: 'Doanh số', quantity: 'Số lượng' };
const TIER_METHOD: Record<string, string> = { all: 'Đạt bậc áp cho toàn bộ', step: 'Luỹ tiến từng phần' };
const VALUE_TYPE: Record<string, string> = { percent: '% doanh số', per_unit: 'Tiền / đơn vị', lump: 'Tiền cố định' };
const METHOD: Record<string, string> = { adjust: 'Hoá đơn điều chỉnh kèm bảng kê', next_invoice: 'Trừ trên hoá đơn kỳ sau', none: 'Chốt kỳ không có chiết khấu' };
const qty = (v: number) => fmtMoney(v, 3);
const rate = (v: number | null) => (v == null ? 'KCT' : `${fmtMoney(v, 2)}%`);

export function RebateStatus({ s }: { s: Status }) {
  if (s === 'active') return <span className="badge badge-ok">Đang hiệu lực</span>;
  if (s === 'closed') return <span className="badge">Đã đóng</span>;
  return <span className="badge badge-warn">Nháp</span>;
}

function PeriodState({ p }: { p: Period }) {
  if (p.state === 'settled') return <span className="badge badge-ok">Đã quyết toán</span>;
  if (p.state === 'due') return <span className="badge badge-err">Đến hạn quyết toán</span>;
  if (p.state === 'current') return <span className="badge badge-info">Đang chạy</span>;
  return <span className="muted">Chưa đến</span>;
}

const tierText = (a: Pick<Agreement, 'basis' | 'value_type'>, t: Tier) =>
  `từ ${a.basis === 'amount' ? fmtMoney(t.threshold) + ' đ' : qty(t.threshold)}: ${a.value_type === 'percent' ? fmtMoney(t.value, 4) + '%' : fmtMoney(t.value, 4) + (a.value_type === 'per_unit' ? ' đ/đv' : ' đ')}`;

/** Chiết khấu thương mại theo doanh số: thoả thuận, tiến độ kỳ đang chạy, sổ quyết toán. */
export function RebateScreen({ side }: { side: Side }) {
  const [tab, setTab] = useState<'list' | 'progress' | 'settlements'>('list');
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="rebate-tabs">
          {([['list', 'Thoả thuận'], ['progress', 'Tiến độ kỳ đang chạy'], ['settlements', 'Sổ quyết toán']] as const).map(([k, t]) => (
            <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{t}</button>
          ))}
        </div>
      </div>
      {tab === 'list' && <AgreementList side={side} />}
      {tab === 'progress' && <ProgressView side={side} />}
      {tab === 'settlements' && <SettlementList side={side} />}
    </div>
  );
}

function AgreementList({ side }: { side: Side }) {
  const [status, setStatus] = useState<Status | ''>('');
  const [q, setQ] = useState('');
  const [rows, setRows] = useState<ListRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [open, setOpen] = useState<number | null>(null);
  const [edit, setEdit] = useState<{ id: number | null } | null>(null);
  function load() {
    setLoading(true);
    get<ListRow[]>('/rebates', { side, status: status || undefined, q: q.trim() || undefined })
      .then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [side, status]);
  const columns = useMemo<Column<ListRow>[]>(() => [
    { key: 'status', title: 'Trạng thái', width: 116, align: 'center', render: (r) => <RebateStatus s={r.status} /> },
    { key: 'code', title: 'Số thoả thuận', width: 120, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Tên', width: 200 },
    { key: 'partner_code', title: side === 'sale' ? 'Mã KH' : 'Mã NCC', width: 86 },
    { key: 'partner_name', title: side === 'sale' ? 'Khách hàng' : 'Nhà cung cấp', width: 170 },
    { key: 'valid_from', title: 'Hiệu lực từ', type: 'date', width: 92 },
    { key: 'valid_to', title: 'Đến', type: 'date', width: 92 },
    { key: 'settle_period', title: 'Kỳ quyết toán', width: 96, value: (r) => SETTLE[r.settle_period] },
    { key: 'basis', title: 'Căn cứ', width: 84, value: (r) => BASIS[r.basis] },
    { key: 'value_type', title: 'Mức', width: 120, value: (r) => `${VALUE_TYPE[r.value_type]}${r.tier_method === 'step' ? ' (luỹ tiến)' : ''}` },
    { key: 'tiers', title: 'Số bậc', type: 'number', width: 64 },
    { key: 'settled', title: 'Kỳ đã QT', type: 'number', width: 74 },
    { key: 'settled_amount', title: 'Đã chiết khấu', type: 'money', width: 120, total: true },
  ], [side]);
  return (
    <>
      <div className="toolbar">
        <div className="seg">
          {([['', 'Tất cả'], ['draft', 'Nháp'], ['active', 'Đang hiệu lực'], ['closed', 'Đã đóng']] as const).map(([k, t]) => (
            <button key={k || 'all'} className={status === k ? 'on' : ''} onClick={() => setStatus(k)}>{t}</button>
          ))}
        </div>
        <input className="inp" placeholder="Tìm số, tên, đối tượng…" value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && load()} style={{ width: 220 }} />
        <span className="grow" />
        {can('rebate.edit') && <button className="btn btn-primary" data-testid="rebate-add" onClick={() => setEdit({ id: null })}><Plus size={14} /> Thêm thoả thuận</button>}
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Thoả thuận chiết khấu theo doanh số / số lượng với {side === 'sale' ? 'khách hàng' : 'nhà cung cấp'}: bậc thang, kỳ quyết toán, phạm vi hàng. Duyệt rồi mới
        quyết toán được; quyết toán lập {side === 'sale' ? 'chứng từ giảm giá hàng bán (Nợ TK chiết khấu thương mại ở Tuỳ chọn đơn vị)' : 'chứng từ giảm giá hàng mua (giảm giá trị kho / giá vốn)'}
        {' '}kèm bảng kê từng hoá đơn được điều chỉnh. Bấm đúp một dòng để xem các kỳ và quyết toán.
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r.id)} storageKey={`rebates-${side}`}
        exportName={side === 'sale' ? 'Thoa thuan chiet khau khach hang' : 'Thoa thuan chiet khau nha cung cap'} emptyText="Chưa có thoả thuận chiết khấu" />
      {open != null && <RebateDetailDialog id={open} onClose={() => setOpen(null)} onChanged={load} onEdit={(id) => { setOpen(null); setEdit({ id }); }} />}
      {edit && <RebateEditor side={side} id={edit.id} onClose={() => setEdit(null)} onSaved={(id) => { setEdit(null); load(); setOpen(id); }} />}
    </>
  );
}

// ---------------------------------------------------------------- soạn thoả thuận

type Form = {
  code: string; name: string; partner_id: number | null; contract_id: number | null; valid_from: string | null; valid_to: string | null; settle_period: string;
  basis: 'amount' | 'quantity'; deduct_returns: boolean; tier_method: 'all' | 'step'; value_type: 'percent' | 'per_unit' | 'lump'; note: string;
  tiers: { threshold: number | null; value: number | null }[]; scope: { kind: 'item' | 'group'; id: number | null }[];
};

function RebateEditor({ side, id, onClose, onSaved }: { side: Side; id: number | null; onClose: () => void; onSaved: (id: number) => void }) {
  const partners = useCatalog('partners');
  const items = useCatalog('items');
  const groups = useCatalog('item-groups');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active && (side === 'sale' ? p.is_customer : p.is_supplier))
    .map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners, side]);
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && (side === 'sale' || i.item_type !== 'service'))
    .map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items, side]);
  const groupOpts = useMemo<ComboOption[]>(() => groups.filter((g) => g.is_active).map((g) => ({ value: String(g.id), code: g.code, label: g.name })), [groups]);
  const year = new Date().getFullYear();
  const [f, setF] = useState<Form>({
    code: '', name: '', partner_id: null, contract_id: null, valid_from: `${year}-01-01`, valid_to: `${year}-12-31`, settle_period: 'quarter', basis: 'amount',
    deduct_returns: true, tier_method: 'all', value_type: 'percent', note: '', tiers: [{ threshold: null, value: null }], scope: [],
  });
  const [contracts, setContracts] = useState<ComboOption[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const set = (p: Partial<Form>) => setF((x) => ({ ...x, ...p }));
  useEffect(() => {
    if (id == null) return;
    get<Detail>(`/rebates/${id}`).then((d) => setF({
      code: d.agreement.code, name: d.agreement.name, partner_id: d.agreement.partner_id, contract_id: d.agreement.contract_id,
      valid_from: d.agreement.valid_from.slice(0, 10), valid_to: d.agreement.valid_to.slice(0, 10), settle_period: d.agreement.settle_period, basis: d.agreement.basis,
      deduct_returns: d.agreement.deduct_returns, tier_method: d.agreement.tier_method, value_type: d.agreement.value_type, note: d.agreement.note ?? '',
      tiers: d.tiers.map((t) => ({ threshold: t.threshold, value: t.value })),
      scope: d.scope.map((s) => (s.item_id != null ? { kind: 'item' as const, id: s.item_id } : { kind: 'group' as const, id: s.item_group_id })),
    }), (e) => toast(errorText(e), 'error'));
  }, [id]);
  useEffect(() => {
    if (!f.partner_id) { setContracts([]); return; }
    get<{ id: number; code: string; name: string }[]>('/contracts', { kind: side, partnerId: f.partner_id })
      .then((r) => setContracts(r.map((c) => ({ value: String(c.id), code: c.code, label: c.name }))), () => setContracts([]));
  }, [f.partner_id, side]);

  async function save() {
    setBusy(true);
    setErr(null);
    const body = {
      code: f.code, name: f.name, side, partner_id: f.partner_id ?? 0, contract_id: f.contract_id, valid_from: f.valid_from, valid_to: f.valid_to,
      settle_period: f.settle_period, basis: f.basis, deduct_returns: f.deduct_returns, tier_method: f.tier_method, value_type: f.value_type, note: f.note || null,
      tiers: f.tiers.filter((t) => t.threshold != null || t.value != null).map((t) => ({ threshold: t.threshold ?? 0, value: t.value ?? 0 })),
      scope: f.scope.filter((s) => s.id).map((s) => (s.kind === 'item' ? { item_id: s.id, item_group_id: null } : { item_id: null, item_group_id: s.id })),
    };
    try {
      const r = id == null ? await post<{ id: number }>('/rebates', body) : await put<{ id: number }>(`/rebates/${id}`, body);
      toast('Đã lưu thoả thuận (nháp) — duyệt để áp dụng.');
      onSaved(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  const unitLabel = f.value_type === 'percent' ? 'Tỷ lệ (%)' : f.value_type === 'per_unit' ? 'Tiền / đơn vị (đ)' : 'Tiền cố định (đ)';
  return (
    <Dialog title={id == null ? 'Thêm thoả thuận chiết khấu theo doanh số' : 'Sửa thoả thuận chiết khấu (nháp)'} onClose={onClose} width={900}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" data-testid="rebate-save" disabled={busy} onClick={save}>Lưu</button></>}>
      {err && <div className="form-error" style={{ marginBottom: 8 }}>{err}</div>}
      <div className="form-grid">
        <label className="fld"><span>Số thoả thuận<i className="req">*</i></span><input className="inp" data-testid="rebate-code" value={f.code} maxLength={30} onChange={(e) => set({ code: e.target.value })} /></label>
        <label className="fld span2"><span>Tên<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => set({ name: e.target.value })} /></label>
        <label className="fld"><span>{side === 'sale' ? 'Khách hàng' : 'Nhà cung cấp'}<i className="req">*</i></span>
          <Combo id="rebate-partner" value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} dropdownWidth={380}
            onChange={(v) => set({ partner_id: v ? Number(v) : null, contract_id: null })} /></label>
        <label className="fld"><span>Hợp đồng {side === 'sale' ? 'bán' : 'mua'}</span>
          <Combo value={f.contract_id ? String(f.contract_id) : null} options={contracts} allowClear dropdownWidth={380} onChange={(v) => set({ contract_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Kỳ quyết toán</span>
          <select className="inp" value={f.settle_period} onChange={(e) => set({ settle_period: e.target.value })}>
            {Object.entries(SETTLE).map(([k, t]) => <option key={k} value={k}>{t}</option>)}
          </select></label>
        <label className="fld"><span>Hiệu lực từ<i className="req">*</i></span><DateInput value={f.valid_from} onChange={(v) => set({ valid_from: v })} /></label>
        <label className="fld"><span>Đến<i className="req">*</i></span><DateInput value={f.valid_to} onChange={(v) => set({ valid_to: v })} /></label>
        <label className="fld"><span>Căn cứ chọn bậc</span>
          <select className="inp" value={f.basis} onChange={(e) => set({ basis: e.target.value as Form['basis'] })}>
            <option value="amount">Doanh số (giá trị chưa thuế, VND)</option><option value="quantity">Số lượng (đơn vị cơ bản)</option>
          </select></label>
        <label className="fld"><span>Cách áp bậc</span>
          <select className="inp" value={f.tier_method} onChange={(e) => set({ tier_method: e.target.value as Form['tier_method'] })}>
            {Object.entries(TIER_METHOD).map(([k, t]) => <option key={k} value={k}>{t}</option>)}
          </select></label>
        <label className="fld"><span>Mức chiết khấu</span>
          <select className="inp" value={f.value_type} onChange={(e) => set({ value_type: e.target.value as Form['value_type'] })}>
            {Object.entries(VALUE_TYPE).map(([k, t]) => <option key={k} value={k}>{t}</option>)}
          </select></label>
        <label className="fld fld-check">
          <input type="checkbox" checked={f.deduct_returns} onChange={(e) => set({ deduct_returns: e.target.checked })} />
          Trừ hàng trả lại, giảm giá trong kỳ
        </label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={1000} onChange={(e) => set({ note: e.target.value })} /></label>
      </div>
      <div className="row2" style={{ marginTop: 12, alignItems: 'start' }}>
        <div>
          <div className="panel-title">Bậc chiết khấu</div>
          <table className="plain-table" data-testid="rebate-tiers">
            <thead><tr><th className="r">Ngưỡng ({f.basis === 'amount' ? 'doanh số từ, đ' : 'số lượng từ'})</th><th className="r">{unitLabel}</th><th /></tr></thead>
            <tbody>
              {f.tiers.map((t, k) => (
                <tr key={k}>
                  <td><MoneyInput value={t.threshold} decimals={f.basis === 'amount' ? 0 : 3} onChange={(v) => set({ tiers: f.tiers.map((x, j) => (j === k ? { ...x, threshold: v } : x)) })} /></td>
                  <td><MoneyInput value={t.value} decimals={4} onChange={(v) => set({ tiers: f.tiers.map((x, j) => (j === k ? { ...x, value: v } : x)) })} /></td>
                  <td><button className="icon-btn" title="Bỏ bậc" onClick={() => set({ tiers: f.tiers.filter((_, j) => j !== k) })}><Trash2 size={14} /></button></td>
                </tr>
              ))}
            </tbody>
          </table>
          <button className="btn btn-sm" style={{ marginTop: 4 }} onClick={() => set({ tiers: [...f.tiers, { threshold: null, value: null }] })}><Plus size={13} /> Thêm bậc</button>
          <div className="muted small" style={{ marginTop: 6 }}>
            {f.tier_method === 'all'
              ? 'Căn cứ cả kỳ đạt ngưỡng nào thì áp mức của bậc đó cho toàn bộ căn cứ.'
              : 'Luỹ tiến: phần căn cứ nằm trong khoảng của bậc nào áp mức của bậc đó; phần dưới ngưỡng bậc đầu không có chiết khấu.'}
          </div>
        </div>
        <div>
          <div className="panel-title">Phạm vi hàng (trống = mọi {side === 'sale' ? 'hàng hoá, dịch vụ' : 'hàng tồn kho'})</div>
          <table className="plain-table">
            <thead><tr><th style={{ width: 110 }}>Loại</th><th>Mặt hàng / nhóm hàng</th><th /></tr></thead>
            <tbody>
              {f.scope.map((s, k) => (
                <tr key={k}>
                  <td><select className="inp" value={s.kind}
                    onChange={(e) => set({ scope: f.scope.map((x, j) => (j === k ? { kind: e.target.value as 'item' | 'group', id: null } : x)) })}>
                    <option value="item">Mặt hàng</option><option value="group">Nhóm hàng</option></select></td>
                  <td><Combo value={s.id ? String(s.id) : null} options={s.kind === 'item' ? itemOpts : groupOpts} dropdownWidth={360}
                    onChange={(v) => set({ scope: f.scope.map((x, j) => (j === k ? { ...x, id: v ? Number(v) : null } : x)) })} /></td>
                  <td><button className="icon-btn" title="Bỏ dòng" onClick={() => set({ scope: f.scope.filter((_, j) => j !== k) })}><Trash2 size={14} /></button></td>
                </tr>
              ))}
              {f.scope.length === 0 && <tr><td colSpan={3} className="muted center pad">Mọi {side === 'sale' ? 'hàng hoá, dịch vụ' : 'hàng tồn kho (dịch vụ không tính)'}</td></tr>}
            </tbody>
          </table>
          <button className="btn btn-sm" style={{ marginTop: 4 }} onClick={() => set({ scope: [...f.scope, { kind: 'item', id: null }] })}><Plus size={13} /> Thêm dòng</button>
        </div>
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- chi tiết thoả thuận

function RebateDetailDialog({ id, onClose, onChanged, onEdit }: { id: number; onClose: () => void; onChanged: () => void; onEdit: (id: number) => void }) {
  const [d, setD] = useState<Detail | null>(null);
  const [settle, setSettle] = useState<string | null>(null);
  const [bk, setBk] = useState<number | null>(null);
  const [copy, setCopy] = useState(false);
  const load = () => get<Detail>(`/rebates/${id}`).then(setD, (e) => toast(errorText(e), 'error'));
  useEffect(() => {
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id]);
  const canEdit = can('rebate.edit');
  const canApprove = can('rebate.approve');

  async function action(a: 'approve' | 'unapprove' | 'close' | 'reopen') {
    const text = { approve: 'Duyệt thoả thuận — từ đây quyết toán, trích trước được; muốn sửa điều khoản phải bỏ duyệt (khi chưa quyết toán / trích trước)?',
      unapprove: 'Bỏ duyệt, đưa thoả thuận về nháp để sửa?', close: 'Đóng thoả thuận (vẫn quyết toán các kỳ còn lại được, không hiện ở tiến độ)?', reopen: 'Mở lại thoả thuận?' }[a];
    if (!(await confirmDialog(text, { okText: { approve: 'Duyệt', unapprove: 'Bỏ duyệt', close: 'Đóng', reopen: 'Mở lại' }[a] }))) return;
    try {
      await post(`/rebates/${id}/${a}`, {});
      toast('Đã cập nhật trạng thái.');
      void load();
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove() {
    if (!(await confirmDialog('Xoá thoả thuận nháp này?', { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/rebates/${id}`);
      onChanged();
      onClose();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function unsettle(sid: number) {
    if (!(await confirmDialog('Huỷ quyết toán kỳ này? Chứng từ giảm giá và chứng từ hoàn nhập trích trước do quyết toán lập sẽ bị xoá.', { danger: true, okText: 'Huỷ quyết toán' }))) return;
    try {
      await del(`/rebates/settlements/${sid}`);
      toast('Đã huỷ quyết toán.');
      void load();
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const a = d?.agreement;
  return (
    <Dialog title={a ? `Thoả thuận chiết khấu ${a.code} — ${a.partner_code} ${a.partner_name}` : 'Thoả thuận chiết khấu'} onClose={onClose} width={1000}
      footer={a && (
        <>
          {a.status === 'draft' && canEdit && <button className="btn" onClick={() => onEdit(id)}><Pencil size={14} /> Sửa</button>}
          {a.status === 'draft' && canEdit && <button className="btn" onClick={remove}><Trash2 size={14} /> Xoá</button>}
          {canEdit && <button className="btn" onClick={() => setCopy(true)}><Copy size={14} /> Nhân bản cho đối tượng khác</button>}
          <span className="grow" />
          {a.status === 'draft' && canApprove && <button className="btn btn-primary" data-testid="rebate-approve" onClick={() => action('approve')}><CheckCircle2 size={14} /> Duyệt</button>}
          {a.status === 'active' && canApprove && <button className="btn" onClick={() => action('unapprove')}><Undo2 size={14} /> Bỏ duyệt</button>}
          {a.status === 'active' && canApprove && <button className="btn" onClick={() => action('close')}><Lock size={14} /> Đóng</button>}
          {a.status === 'closed' && canApprove && <button className="btn" onClick={() => action('reopen')}><Unlock size={14} /> Mở lại</button>}
          <button className="btn" onClick={onClose}>Đóng cửa sổ</button>
        </>
      )}>
      {!d || !a ? <div className="muted pad">Đang tải…</div> : (
        <>
          <div className="form-grid" style={{ marginBottom: 10 }} data-testid="rebate-head">
            <div className="fld"><span>Trạng thái</span><div><RebateStatus s={a.status} /></div></div>
            <div className="fld"><span>Tên</span><div>{a.name}</div></div>
            <div className="fld"><span>Hiệu lực</span><div>{fmtDate(a.valid_from)} – {fmtDate(a.valid_to)} · quyết toán theo {SETTLE[a.settle_period].toLowerCase()}</div></div>
            <div className="fld"><span>Căn cứ</span><div>{BASIS[a.basis]}{a.deduct_returns ? ', trừ trả lại / giảm giá trong kỳ' : ''}</div></div>
            <div className="fld"><span>Bậc ({TIER_METHOD[a.tier_method].toLowerCase()}, {VALUE_TYPE[a.value_type]})</span><div>{d.tiers.map((t) => tierText(a, t)).join('; ')}</div></div>
            <div className="fld"><span>Phạm vi hàng</span><div>{d.scope.length === 0 ? <span className="muted">Mọi hàng</span> : d.scope.map((s) => `${s.code} ${s.name}`).join(', ')}</div></div>
            <div className="fld"><span>Hợp đồng</span><div>{a.contract_code ?? <span className="muted">—</span>}</div></div>
            <div className="fld"><span>Lập</span><div className="small">{a.created_by ?? ''} {fmtDate(a.created_at)}</div></div>
            <div className="fld"><span>Duyệt</span><div className="small">{a.approved_by ? `${a.approved_by} ${fmtDate(a.approved_at)}` : <span className="muted">Chưa duyệt</span>}</div></div>
          </div>
          {a.note && <div className="muted small" style={{ marginBottom: 8 }}>{a.note}</div>}
          <div className="panel-title">Kỳ quyết toán</div>
          <table className="plain-table" data-testid="rebate-periods">
            <thead><tr><th>Kỳ</th><th>Tình trạng</th><th className="r">Đã trích trước</th><th>Cách quyết toán</th><th>Ngày</th><th className="r">Chiết khấu</th><th className="r">Thuế GTGT</th><th>Chứng từ</th><th /></tr></thead>
            <tbody>
              {d.periods.map((p) => (
                <tr key={p.from}>
                  <td>{fmtDate(p.from)} – {fmtDate(p.to)}</td>
                  <td><PeriodState p={p} /></td>
                  <td className="r">{p.accrued ? fmtMoney(p.accrued) : ''}</td>
                  <td>{p.settlement ? METHOD[p.settlement.method] : ''}</td>
                  <td>{p.settlement ? fmtDate(p.settlement.settle_date) : ''}</td>
                  <td className="r">{p.settlement ? fmtMoney(p.settlement.rebate) : ''}</td>
                  <td className="r">{p.settlement ? fmtMoney(p.settlement.vat) : ''}</td>
                  <td className="small">{p.settlement?.vouchers ?? ''}{p.settlement?.invoice_no ? ` (trừ trên ${p.settlement.invoice_no})` : ''}</td>
                  <td style={{ whiteSpace: 'nowrap' }}>
                    {p.settlement
                      ? <>
                          <button className="btn btn-sm" onClick={() => setBk(p.settlement!.id)}>Bảng kê</button>
                          {canApprove && <button className="btn btn-sm" title="Huỷ quyết toán" onClick={() => unsettle(p.settlement!.id)}><RotateCcw size={13} /></button>}
                        </>
                      : p.state !== 'future' && <button className="btn btn-sm" data-testid={`rebate-open-${p.from.slice(0, 10)}`} onClick={() => setSettle(p.from.slice(0, 10))}>
                          {a.status === 'draft' ? 'Xem căn cứ' : 'Xem / quyết toán'}</button>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
      {settle && a && <SettleDialog a={a} periodFrom={settle} onClose={() => setSettle(null)} onDone={() => { setSettle(null); void load(); onChanged(); }} />}
      {bk != null && <BangKeDialog sid={bk} onClose={() => setBk(null)} />}
      {copy && a && <CopyDialog a={a} onClose={() => setCopy(false)} onDone={() => { setCopy(false); onChanged(); }} />}
    </Dialog>
  );
}

function CopyDialog({ a, onClose, onDone }: { a: Agreement; onClose: () => void; onDone: () => void }) {
  const partners = useCatalog('partners');
  const opts = useMemo(() => partners.filter((p) => p.is_active && p.id !== a.partner_id && (a.side === 'sale' ? p.is_customer : p.is_supplier)), [partners, a]);
  const [sel, setSel] = useState<number[]>([]);
  const [q, setQ] = useState('');
  async function run() {
    try {
      const r = await post<{ ids: number[] }>(`/rebates/${a.id}/copy`, { partner_ids: sel });
      toast(`Đã tạo ${r.ids.length} thoả thuận nháp (số ${a.code}-<mã đối tượng>).`);
      onDone();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const shown = opts.filter((p) => !q.trim() || `${p.code} ${p.name}`.toLowerCase().includes(q.trim().toLowerCase()));
  return (
    <Dialog title={`Nhân bản ${a.code} cho đối tượng khác`} onClose={onClose} width={520}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={sel.length === 0} onClick={run}>Tạo {sel.length} bản nháp</button></>}>
      <div className="muted small" style={{ marginBottom: 6 }}>Cùng điều khoản, bậc, phạm vi hàng; không kèm hợp đồng. Bản nháp cần duyệt riêng.</div>
      <input className="inp" placeholder="Tìm…" value={q} onChange={(e) => setQ(e.target.value)} style={{ marginBottom: 6, width: '100%' }} />
      <div className="checks" style={{ gridTemplateColumns: '1fr', maxHeight: 320 }}>
        {shown.map((p) => (
          <label key={p.id} className="fld-check fld">
            <input type="checkbox" checked={sel.includes(p.id)} onChange={(e) => setSel(e.target.checked ? [...sel, p.id] : sel.filter((x) => x !== p.id))} /> {p.code} — {p.name}
          </label>
        ))}
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- quyết toán

function SettleDialog({ a, periodFrom, onClose, onDone }: { a: Agreement; periodFrom: string; onClose: () => void; onDone: () => void }) {
  const [p, setP] = useState<Preview | null>(null);
  const [method, setMethod] = useState<'adjust' | 'next_invoice' | 'none'>('adjust');
  const [date, setDate] = useState<string | null>(null);
  const [invoiceId, setInvoiceId] = useState<number | null>(null);
  const [inv, setInv] = useState<{ series: string; no: string; date: string | null }>({ series: '', no: '', date: null });
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  useEffect(() => {
    get<Preview>(`/rebates/${a.id}/preview`, { periodFrom }).then((r) => {
      setP(r);
      setMethod(r.rebate > 0 ? 'adjust' : 'none');
      const to = r.period_to.slice(0, 10);
      const today = isoToday();
      setDate(today > to ? today : to);
    }, (e) => toast(errorText(e), 'error'));
  }, [a.id, periodFrom]);
  const canSettle = can('rebate.approve') && a.status !== 'draft';
  const sale = a.side === 'sale';

  async function run() {
    setBusy(true);
    setErr(null);
    try {
      const r = await post<{ rebate: number; vouchers: number[] }>(`/rebates/${a.id}/settle`, {
        period_from: periodFrom, method, settle_date: method === 'next_invoice' && sale ? null : date, invoice_voucher_id: method === 'next_invoice' && sale ? invoiceId : null,
        invoice_series: sale ? null : inv.series || null, invoice_no: sale ? null : inv.no || null, invoice_date: sale ? null : inv.date, note: note || null,
      });
      toast(r.rebate > 0 ? `Đã quyết toán ${fmtMoney(r.rebate)} đ — ${r.vouchers.length} chứng từ giảm giá.` : 'Đã chốt kỳ không có chiết khấu.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  function exportLines() {
    if (!p) return;
    void exportXlsx(`Bang ke chiet khau ${a.code} ${periodFrom} (du kien)`, 'BẢNG KÊ HOÁ ĐƠN ĐƯỢC CHIẾT KHẤU THƯƠNG MẠI (DỰ KIẾN)', BK_COLS,
      p.lines.map((l) => [l.invoice_series ?? '', l.invoice_no ?? l.voucher_no, l.invoice_date ?? l.voucher_date, l.voucher_no, l.item_code, l.item_name,
        l.net - l.returned_amount, l.quantity - l.returned_qty, l.vat_rate == null ? 'KCT' : `${l.vat_rate}%`, l.rebate, l.vat]),
      ['Cộng', '', '', '', '', '', null, null, '', p.lines.reduce((s, l) => s + l.rebate, 0), p.lines.reduce((s, l) => s + l.vat, 0)],
      `${a.code} — ${a.partner_code} ${a.partner_name} · kỳ ${fmtDate(p.period_from)} – ${fmtDate(p.period_to)}`);
  }

  const candOpts = useMemo<ComboOption[]>(() => (p?.candidates ?? []).map((c) => ({ value: String(c.id), code: c.voucher_no, label: `${fmtDate(c.voucher_date)} · ${fmtMoney(c.net)} đ` })), [p]);
  return (
    <Dialog title={`Quyết toán ${a.code} kỳ ${fmtDate(periodFrom)}${p ? ' – ' + fmtDate(p.period_to) : ''}`} onClose={onClose} width={1100}
      footer={<>
        <button className="btn" disabled={!p} onClick={exportLines}><FileSpreadsheet size={14} /> Excel bảng kê</button>
        <span className="grow" />
        <button className="btn" onClick={onClose}>Đóng</button>
        {canSettle && <button className="btn btn-primary" data-testid="rebate-settle" disabled={busy || !p || !!p.error && method !== 'none'} onClick={run}>
          {method === 'none' ? 'Chốt kỳ' : 'Quyết toán'}</button>}
      </>}>
      {!p ? <div className="muted pad">Đang tính…</div> : (
        <>
          <div className="check-strip ok" data-testid="rebate-result" style={{ marginBottom: 8 }}>
            <span>{a.basis === 'amount' ? 'Doanh số' : 'Số lượng'} hoá đơn: <b>{a.basis === 'amount' ? fmtMoney(p.gross) : qty(p.gross_qty)}</b></span>
            {a.deduct_returns && <span>trừ trả lại / giảm giá: <b>{a.basis === 'amount' ? fmtMoney(p.deduct) : qty(p.deduct_qty)}</b></span>}
            <span>căn cứ: <b>{a.basis === 'amount' ? fmtMoney(p.basis_amount) : qty(p.basis_qty)}</b></span>
            <span>bậc đạt: <b>{p.tier_threshold == null ? 'chưa đạt' : a.basis === 'amount' ? fmtMoney(p.tier_threshold) : qty(p.tier_threshold)}</b></span>
            <span>chiết khấu: <b>{fmtMoney(p.rebate)}</b> + thuế GTGT <b>{fmtMoney(p.vat)}</b></span>
            {p.accrued !== 0 && <span>đã trích trước: <b>{fmtMoney(p.accrued)}</b> (hoàn nhập khi quyết toán)</span>}
            {p.next_threshold != null && <span className="muted">còn {a.basis === 'amount' ? fmtMoney(p.to_next) : qty(p.to_next ?? 0)} đến bậc sau</span>}
          </div>
          {p.warnings.map((w) => <div key={w} className="check-strip warn" style={{ marginBottom: 6 }}>{w}</div>)}
          {p.error && <div className="form-error" style={{ marginBottom: 6 }}>{p.error}</div>}
          <div style={{ maxHeight: 300, overflow: 'auto' }}>
            <table className="plain-table" data-testid="rebate-lines">
              <thead><tr><th>Hoá đơn</th><th>Ngày</th><th>Chứng từ</th><th>Mặt hàng</th><th className="r">Thuế suất</th><th className="r">SL</th><th className="r">Giá trị</th>
                {a.deduct_returns && <th className="r">Trả lại / giảm trong kỳ</th>}<th className="r">Chiết khấu</th><th className="r">Thuế GTGT</th></tr></thead>
              <tbody>
                {p.lines.map((l) => (
                  <tr key={l.line_id} className={l.currency !== 'VND' ? 'row-overdue' : ''}>
                    <td>{[l.invoice_series, l.invoice_no].filter(Boolean).join(' ') || <span className="muted">—</span>}</td><td>{fmtDate(l.invoice_date ?? l.voucher_date)}</td>
                    <td>{l.voucher_no}</td><td>{l.item_code} {l.item_name}</td><td className="r">{rate(l.vat_rate)}</td><td className="r">{qty(l.quantity)}</td>
                    <td className="r">{fmtMoney(l.net)}{l.currency !== 'VND' ? ` (${l.currency})` : ''}</td>
                    {a.deduct_returns && <td className="r">{l.returned_amount ? fmtMoney(l.returned_amount) : ''}</td>}
                    <td className="r"><b>{l.rebate ? fmtMoney(l.rebate) : ''}</b></td><td className="r">{l.vat ? fmtMoney(l.vat) : ''}</td>
                  </tr>
                ))}
                {p.lines.length === 0 && <tr><td colSpan={10} className="muted center pad">Không có hoá đơn trong kỳ</td></tr>}
              </tbody>
            </table>
          </div>
          {canSettle && (
            <div className="form-grid" style={{ marginTop: 10 }}>
              <label className="fld span2"><span>Cách quyết toán</span>
                <select className="inp" data-testid="rebate-method" value={method} onChange={(e) => setMethod(e.target.value as typeof method)}>
                  {p.rebate > 0 && <option value="adjust">{sale ? METHOD.adjust : 'Hoá đơn điều chỉnh giảm của nhà cung cấp kèm bảng kê'}</option>}
                  {p.rebate > 0 && <option value="next_invoice">{sale ? 'Trừ trên hoá đơn bán của lần mua cuối cùng / kỳ sau' : 'Nhà cung cấp trừ trên hoá đơn kỳ sau'}</option>}
                  {p.rebate === 0 && <option value="none">{METHOD.none}</option>}
                </select></label>
              {method === 'next_invoice' && sale
                ? <label className="fld"><span>Hoá đơn bán được trừ<i className="req">*</i></span>
                    <Combo id="rebate-invoice" value={invoiceId ? String(invoiceId) : null} options={candOpts} dropdownWidth={380} onChange={(v) => setInvoiceId(v ? Number(v) : null)} /></label>
                : <label className="fld"><span>Ngày quyết toán (ngày chứng từ)<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>}
              {!sale && method !== 'none' && (
                <>
                  <label className="fld"><span>Ký hiệu hoá đơn NCC</span><input className="inp" value={inv.series} maxLength={20} onChange={(e) => setInv({ ...inv, series: e.target.value })} /></label>
                  <label className="fld"><span>Số hoá đơn NCC<i className="req">*</i></span><input className="inp" value={inv.no} maxLength={30} onChange={(e) => setInv({ ...inv, no: e.target.value })} /></label>
                  <label className="fld"><span>Ngày hoá đơn NCC<i className="req">*</i></span><DateInput value={inv.date} onChange={(v) => setInv({ ...inv, date: v })} /></label>
                </>
              )}
              <label className="fld span3"><span>Ghi chú</span><input className="inp" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} /></label>
              <div className="muted small span3">
                {method === 'none' ? 'Kỳ không đạt bậc: lưu căn cứ để đối chiếu, không lập chứng từ; hoàn nhập phần đã trích trước (nếu có).'
                  : sale && method === 'next_invoice' ? 'Chứng từ giảm giá lập ngày hoá đơn được chọn, gắn vào hoá đơn đó; hoá đơn điện tử lập sau sẽ có dòng chiết khấu thương mại (không vượt giá trị hàng cùng thuế suất). Hoá đơn chưa lập hoá đơn điện tử mới chọn được.'
                    : sale ? 'Lập chứng từ giảm giá hàng bán (mỗi mặt hàng × thuế suất một dòng) ghi Nợ TK chiết khấu thương mại ở Tuỳ chọn đơn vị; lập hoá đơn điện tử điều chỉnh giảm từ chứng từ đó và gửi kèm bảng kê.'
                      : 'Lập chứng từ giảm giá hàng mua (mỗi thuế suất một chứng từ) chia đúng theo bảng kê từng dòng hoá đơn mua — giảm giá trị kho phần còn tồn, giá vốn phần đã bán, thuế GTGT đầu vào.'}
              </div>
            </div>
          )}
          {err && <div className="form-error" style={{ marginTop: 8 }} data-testid="rebate-error">{err}</div>}
        </>
      )}
    </Dialog>
  );
}

const BK_COLS = [
  { title: 'Ký hiệu HĐ', width: 12 }, { title: 'Số hoá đơn', width: 14 }, { title: 'Ngày hoá đơn', type: 'date', width: 13 }, { title: 'Chứng từ', width: 14 },
  { title: 'Mã hàng', width: 12 }, { title: 'Tên hàng', width: 30 }, { title: 'Giá trị căn cứ', type: 'money', width: 16 }, { title: 'Số lượng căn cứ', type: 'number', width: 12 },
  { title: 'Thuế suất', width: 9 }, { title: 'Tiền chiết khấu điều chỉnh', type: 'money', width: 18 }, { title: 'Tiền thuế điều chỉnh', type: 'money', width: 16 },
];

/** Bảng kê các hoá đơn được điều chỉnh của một lần quyết toán (lưu tại đơn vị, gửi kèm hoá đơn điều chỉnh). */
export function BangKeDialog({ sid, onClose }: { sid: number; onClose: () => void }) {
  const [d, setD] = useState<BangKe | null>(null);
  useEffect(() => {
    get<BangKe>(`/rebates/settlements/${sid}`).then(setD, (e) => toast(errorText(e), 'error'));
  }, [sid]);
  const h = d?.head;
  function exportX() {
    if (!d || !h) return;
    void exportXlsx(`Bang ke chiet khau ${h.code} ${h.period_from.slice(0, 10)}`, 'BẢNG KÊ HOÁ ĐƠN ĐIỀU CHỈNH CHIẾT KHẤU THƯƠNG MẠI', BK_COLS,
      d.lines.map((l) => [l.invoice_series ?? '', l.invoice_no ?? l.voucher_no, l.invoice_date ?? l.voucher_date, l.voucher_no, l.item_code, l.item_name, l.basis_amount,
        l.basis_qty, l.vat_rate == null ? 'KCT' : `${l.vat_rate}%`, l.rebate_amount, l.vat_amount]),
      ['Cộng', '', '', '', '', '', null, null, '', h.rebate_amount, h.vat_amount],
      `${h.side === 'sale' ? 'Khách hàng' : 'Nhà cung cấp'}: ${h.partner_code} ${h.partner_name}${h.partner_tax_code ? ' · MST ' + h.partner_tax_code : ''} · thoả thuận ${h.code} · kỳ ${fmtDate(h.period_from)} – ${fmtDate(h.period_to)} · chứng từ ${d.vouchers.map((v) => v.voucher_no).join(', ')}`);
  }
  const drift = d && h ? d.current_basis_amount - h.basis_amount : 0;
  return (
    <Dialog title={h ? `Bảng kê chiết khấu ${h.code} kỳ ${fmtDate(h.period_from)} – ${fmtDate(h.period_to)}` : 'Bảng kê chiết khấu'} onClose={onClose} width={1050}
      footer={<><button className="btn" disabled={!d || d.lines.length === 0} onClick={exportX}><FileSpreadsheet size={14} /> Excel bảng kê</button>
        {h?.side === 'sale' && h.method === 'adjust' && d && d.lines.length > 0 && (
          <button className="btn" data-testid="bangke-official" title="Điểm b khoản 5 Điều 10 Thông tư 91/2026/TT-BTC: bảng kê các số hoá đơn cần điều chỉnh, số tiền, tiền thuế điều chỉnh — lưu tại đơn vị"
            onClick={() => download(`/rebates/settlements/${sid}/list.xlsx`, `Bang_ke_CKTM_${h.code}.xlsx`).catch((e) => toast(errorText(e), 'error'))}>
            <FileSpreadsheet size={14} /> Bảng kê kèm hoá đơn điều chỉnh</button>
        )}<span className="grow" />
        <button className="btn" onClick={onClose}>Đóng</button></>}>
      {!d || !h ? <div className="muted pad">Đang tải…</div> : (
        <>
          <div className="muted small" style={{ marginBottom: 6 }} data-testid="bangke-head">
            {h.partner_code} {h.partner_name} · {METHOD[h.method]} ngày {fmtDate(h.settle_date)} · căn cứ {fmtMoney(h.basis_amount)} / SL {qty(h.basis_qty)} ·
            chiết khấu <b>{fmtMoney(h.rebate_amount)}</b>, thuế <b>{fmtMoney(h.vat_amount)}</b>
            {h.invoice_voucher_no && <> · trừ trên hoá đơn {h.invoice_voucher_no}</>}
            {h.accrual_reversed !== 0 && <> · hoàn nhập trích trước {fmtMoney(h.accrual_reversed)} ({h.reversal_voucher_no})</>}
            {' '}· chứng từ {d.vouchers.map((v) => v.voucher_no).join(', ') || '—'} · {h.created_by ?? ''} {fmtDate(h.created_at)}
          </div>
          {drift !== 0 && (
            <div className="check-strip warn" style={{ marginBottom: 6 }} data-testid="bangke-drift">
              Căn cứ tính lại hiện nay {fmtMoney(d.current_basis_amount)} lệch {fmtMoney(drift)} so với lúc quyết toán (chứng từ phát sinh / sửa sau quyết toán trong kỳ) —
              huỷ quyết toán và quyết toán lại nếu cần.
            </div>
          )}
          <div style={{ maxHeight: 420, overflow: 'auto' }}>
            <table className="plain-table" data-testid="bangke-lines">
              <thead><tr><th>Ký hiệu</th><th>Số hoá đơn</th><th>Ngày</th><th>Chứng từ</th><th>Mặt hàng</th><th className="r">Giá trị căn cứ</th><th className="r">SL</th>
                <th className="r">Thuế suất</th><th className="r">Chiết khấu điều chỉnh</th><th className="r">Thuế điều chỉnh</th></tr></thead>
              <tbody>
                {d.lines.map((l, k) => (
                  <tr key={k}>
                    <td>{l.invoice_series ?? ''}</td><td>{l.invoice_no ?? <span className="muted">—</span>}</td><td>{fmtDate(l.invoice_date ?? l.voucher_date)}</td><td>{l.voucher_no}</td>
                    <td>{l.item_code} {l.item_name}</td><td className="r">{fmtMoney(l.basis_amount)}</td><td className="r">{qty(l.basis_qty)}</td><td className="r">{rate(l.vat_rate)}</td>
                    <td className="r">{fmtMoney(l.rebate_amount)}</td><td className="r">{fmtMoney(l.vat_amount)}</td>
                  </tr>
                ))}
                {d.lines.length > 0 && <tr className="b"><td colSpan={8}>Cộng</td><td className="r">{fmtMoney(h.rebate_amount)}</td><td className="r">{fmtMoney(h.vat_amount)}</td></tr>}
                {d.lines.length === 0 && <tr><td colSpan={10} className="muted center pad">Kỳ chốt không có chiết khấu</td></tr>}
              </tbody>
            </table>
          </div>
        </>
      )}
    </Dialog>
  );
}

// ---------------------------------------------------------------- tiến độ, sổ quyết toán

function ProgressView({ side }: { side: Side }) {
  const [asOf, setAsOf] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<ProgressRow[]>([]);
  const [loading, setLoading] = useState(false);
  function load() {
    setLoading(true);
    get<ProgressRow[]>('/rebates/progress', { side, asOf: asOf ?? undefined }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [side, asOf]);
  const columns = useMemo<Column<ProgressRow>[]>(() => [
    { key: 'code', title: 'Thoả thuận', width: 110 },
    { key: 'partner_code', title: side === 'sale' ? 'Mã KH' : 'Mã NCC', width: 86 },
    { key: 'partner_name', title: side === 'sale' ? 'Khách hàng' : 'Nhà cung cấp', width: 170 },
    { key: 'period_from', title: 'Kỳ', width: 170, value: (r) => `${fmtDate(r.period_from)} – ${fmtDate(r.period_to)}` },
    { key: 'elapsed', title: 'Đã qua', width: 80, align: 'right', value: (r) => `${Math.round((r.elapsed / r.days) * 100)}%` },
    { key: 'basis_amount', title: 'Căn cứ đến ngày', width: 130, align: 'right', value: (r) => (r.basis === 'amount' ? fmtMoney(r.basis_amount) : qty(r.basis_qty)) },
    { key: 'tier_threshold', title: 'Bậc đạt', width: 110, align: 'right', value: (r) => (r.tier_threshold == null ? 'chưa đạt' : r.basis === 'amount' ? fmtMoney(r.tier_threshold) : qty(r.tier_threshold)) },
    { key: 'to_next', title: 'Còn thiếu đến bậc sau', width: 140, align: 'right', value: (r) => (r.to_next == null ? '—' : r.basis === 'amount' ? fmtMoney(r.to_next) : qty(r.to_next)) },
    { key: 'rebate', title: 'Chiết khấu ước tính', type: 'money', width: 130, total: true },
    { key: 'accrued', title: 'Đã trích trước', type: 'money', width: 120, total: true },
  ], [side]);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Đến ngày <DateInput value={asOf} onChange={setAsOf} /></label>
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">Kỳ quyết toán chứa ngày xem của các thoả thuận đang hiệu lực: căn cứ từ đầu kỳ đến ngày xem, bậc đang đạt và số chiết khấu nếu quyết toán theo số liệu hiện có.</div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} storageKey={`rebate-progress-${side}`} exportName="Tien do chiet khau doanh so"
        emptyText="Không có thoả thuận đang hiệu lực vào ngày này" />
    </>
  );
}

function SettlementList({ side }: { side: Side }) {
  const year = new Date().getFullYear();
  const [from, setFrom] = useState<string | null>(`${year}-01-01`);
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<SettlementRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [bk, setBk] = useState<number | null>(null);
  function load() {
    setLoading(true);
    get<SettlementRow[]>('/rebates/settlements', { side, from: from ?? undefined, to: to ?? undefined }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [side, from, to]);
  const columns = useMemo<Column<SettlementRow>[]>(() => [
    { key: 'settle_date', title: 'Ngày', type: 'date', width: 92 },
    { key: 'code', title: 'Thoả thuận', width: 110, render: (r) => <span className="link">{r.code}</span> },
    { key: 'partner_code', title: side === 'sale' ? 'Mã KH' : 'Mã NCC', width: 86 },
    { key: 'partner_name', title: side === 'sale' ? 'Khách hàng' : 'Nhà cung cấp', width: 170 },
    { key: 'period_from', title: 'Kỳ', width: 170, value: (r) => `${fmtDate(r.period_from)} – ${fmtDate(r.period_to)}` },
    { key: 'method', title: 'Cách', width: 180, value: (r) => METHOD[r.method] },
    { key: 'basis_amount', title: 'Căn cứ doanh số', type: 'money', width: 124 },
    { key: 'rebate_amount', title: 'Chiết khấu', type: 'money', width: 116, total: true },
    { key: 'vat_amount', title: 'Thuế GTGT', type: 'money', width: 100, total: true },
    { key: 'accrual_reversed', title: 'Hoàn nhập trích trước', type: 'money', width: 130, total: true },
    { key: 'vouchers', title: 'Chứng từ', width: 160 },
  ], [side]);
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label></span>
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setBk(r.id)} storageKey={`rebate-settlements-${side}`}
        exportName="So quyet toan chiet khau doanh so" emptyText="Chưa có lần quyết toán trong khoảng ngày" />
      {bk != null && <BangKeDialog sid={bk} onClose={() => setBk(null)} />}
    </>
  );
}
