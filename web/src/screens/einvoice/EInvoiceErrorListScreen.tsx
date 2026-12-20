import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, FilePlus2, FileSpreadsheet, Info, Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtMoney, isoMonthStart, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { EINV_STATUS, ReasonSelect } from './EInvoiceScreens';

type Kind = 'adjust' | 'replace';
type Item = {
  einvoice_id: number; template_code: string; serial: string; invoice_no: number; issue_date: string; status: string; kind: string; voucher_no: string;
  total: number; adjust_voucher_id: number | null; adjust_voucher_no: string | null; adjust_voucher_type: string | null;
};
type List = {
  id: number; kind: Kind; list_no: string; list_date: string; partner_id: number; partner_name: string | null; partner_tax: string | null;
  reason_code: number; reason_label: string | null; reason: string; note: string | null; invoices: string; items: Item[];
  processing_id: number | null; processing_status: string | null; processing_serial: string | null; processing_no: number | null; processing_date: string | null;
};
type Line = { code: string | null; name: string; unit: string | null; quantity: number; unit_price: number; net: number; vat_label: string; vat: number; total: number } | null;
type RowView = {
  no: number; before_serial: string; before_no: number | null; before: Line; after_serial: string; after_no: number | null; after: Line; note: string;
  diff_net: number; diff_vat: number; diff_total: number;
};
type Detail = { list: List; problems: string[]; rows: RowView[]; total_diff_net: number; total_diff_vat: number; total_diff: number };
type CandInvoice = { id: number; template_code: string; serial: string; invoice_no: number; issue_date: string; kind: string; total: number; voucher_no: string; other_list: string | null; pending: boolean };
type CandVoucher = { id: number; voucher_type: string; voucher_no: string; voucher_date: string; total: number; description: string | null; source_vouchers: string | null };
type Partner = { id: number; code: string; name: string; is_active: boolean; is_customer?: boolean };
type Form = { kind: Kind; list_no: string; list_date: string; partner_id: number | null; month: string; reason_code: number; reason: string; note: string | null;
  items: { einvoice_id: number; adjust_voucher_id: number | null }[] };

const KIND: Record<Kind, string> = { replace: 'Thay thế', adjust: 'Điều chỉnh' };

/**
 * Bảng kê các hoá đơn điện tử đã lập sai — Mẫu số 01/BK-ĐCTT (khoản 1 Điều 10 Thông tư 91/2026/TT-BTC): nhiều hoá đơn của cùng người mua,
 * cùng tháng, cùng sai thông tin → một hoá đơn thay thế / điều chỉnh. Số liệu trước / sau / chênh lệch lấy từ chứng từ; lập bản nháp hoá đơn xử lý,
 * phát hành ở màn Hoá đơn điện tử; tải mẫu Excel 28 cột để hai bên ký.
 */
export function EInvoiceErrorListScreen() {
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<List[]>([]);
  const [sel, setSel] = useState<List | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [loading, setLoading] = useState(false);
  const [editing, setEditing] = useState<{ id: number | null; form: Form } | null>(null);
  const canEdit = can('einvoice.issue');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const list = await get<List[]>('/einvoice/error-lists', { from, to });
      setRows(list);
      setSel((s) => list.find((r) => r.id === (selectId ?? s?.id)) ?? list[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [from, to]);
  useEffect(() => {
    void load();
  }, [load]);
  useEffect(() => {
    setDetail(null);
    if (sel) get<Detail>(`/einvoice/error-lists/${sel.id}`).then(setDetail, (e) => toast(errorText(e), 'error'));
  }, [sel]);

  const locked = (r: List | null) => !r || r.processing_id !== null;
  const issued = (r: List | null) => !!r?.processing_status && !['draft', 'error'].includes(r.processing_status);
  async function remove(r: List) {
    if (!(await confirmDialog(`Xoá bảng kê ${r.list_no}?`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/einvoice/error-lists/${r.id}`);
      toast('Đã xoá.');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function prepare(r: List) {
    try {
      await post(`/einvoice/error-lists/${r.id}/prepare`, { series_id: null });
      toast(`Đã lập bản nháp hoá đơn ${KIND[r.kind].toLowerCase()} theo bảng kê ${r.list_no} — kiểm tra, phát hành ở màn Hoá đơn điện tử.`);
      await load(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const formOf = (r: List): Form => ({
    kind: r.kind, list_no: r.list_no, list_date: r.list_date.slice(0, 10), partner_id: r.partner_id, month: isoMonthStart(r.items[0]?.issue_date.slice(0, 10) ?? r.list_date.slice(0, 10)),
    reason_code: r.reason_code, reason: r.reason, note: r.note, items: r.items.map((i) => ({ einvoice_id: i.einvoice_id, adjust_voucher_id: i.adjust_voucher_id })),
  });

  const columns = useMemo<Column<List>[]>(() => [
    { key: 'list_date', title: 'Ngày', type: 'date', width: 92 },
    { key: 'list_no', title: 'Số bảng kê', width: 110 },
    { key: 'kind', title: 'Hình thức', width: 90, value: (r) => KIND[r.kind] },
    { key: 'partner_name', title: 'Người mua', width: 220 },
    { key: 'invoices', title: 'Hoá đơn lập sai (ký hiệu/số)', width: 240 },
    { key: 'reason', title: 'Lý do', width: 220 },
    { key: 'processing', title: 'Hoá đơn xử lý', width: 200,
      value: (r) => (r.processing_id ? `${EINV_STATUS[r.processing_status ?? '']?.label ?? r.processing_status}${r.processing_no ? ` · ${r.processing_serial} số ${r.processing_no}` : ''}` : 'Chưa lập'),
      cellClass: (r) => (issued(r) ? 'text-ok' : undefined) },
  ], []);
  const n = (v: number | undefined | null) => (v == null ? '' : fmtMoney(v, 2).replace(/,00$/, ''));
  const rowCols = useMemo<Column<RowView>[]>(() => [
    { key: 'no', title: 'STT', width: 46, align: 'right' },
    { key: 'before_inv', title: 'HĐ trước (ký hiệu/số)', width: 130, value: (r) => `${r.before_serial} / ${r.before_no ?? ''}` },
    { key: 'b_name', title: 'Tên HHDV trước', width: 170, value: (r) => r.before?.name ?? '' },
    { key: 'b_qty', title: 'SL', width: 60, align: 'right', value: (r) => n(r.before?.quantity) },
    { key: 'b_price', title: 'Đơn giá', width: 100, align: 'right', value: (r) => n(r.before?.unit_price) },
    { key: 'b_net', title: 'Thành tiền', width: 110, align: 'right', value: (r) => n(r.before?.net) },
    { key: 'b_rate', title: 'TS', width: 50, value: (r) => r.before?.vat_label ?? '' },
    { key: 'b_vat', title: 'Thuế GTGT', width: 100, align: 'right', value: (r) => n(r.before?.vat) },
    { key: 'note', title: 'Ghi chú', width: 260 },
    { key: 'a_name', title: 'Tên HHDV sau', width: 170, value: (r) => r.after?.name ?? '' },
    { key: 'a_qty', title: 'SL sau', width: 60, align: 'right', value: (r) => n(r.after?.quantity) },
    { key: 'a_price', title: 'Đơn giá sau', width: 100, align: 'right', value: (r) => n(r.after?.unit_price) },
    { key: 'a_net', title: 'Thành tiền sau', width: 110, align: 'right', value: (r) => n(r.after?.net) },
    { key: 'a_rate', title: 'TS sau', width: 56, value: (r) => r.after?.vat_label ?? '' },
    { key: 'diff_net', title: 'Chênh lệch trước thuế', type: 'money', width: 120 },
    { key: 'diff_vat', title: 'Chênh lệch thuế', type: 'money', width: 110 },
    { key: 'diff_total', title: 'Chênh lệch thanh toán', type: 'money', width: 120 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} data-testid="list-new"
          onClick={() => setEditing({ id: null, form: { kind: 'replace', list_no: '', list_date: isoToday(), partner_id: null, month: isoMonthStart(), reason_code: 13, reason: '', note: null, items: [] } })}>
          <Plus size={15} /> Lập bảng kê</button>
        <button className="btn" disabled={!canEdit || locked(sel)} onClick={() => sel && setEditing({ id: sel.id, form: formOf(sel) })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!canEdit || locked(sel)} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || !sel || issued(sel)} data-testid="list-prepare" onClick={() => sel && prepare(sel)}
          title="Lập (hoặc lập lại theo chứng từ đã sửa) bản nháp hoá đơn thay thế / điều chỉnh cho các hoá đơn trên bảng kê">
          <FilePlus2 size={15} /> {sel?.processing_id && !issued(sel) ? 'Lập lại hoá đơn xử lý' : 'Lập hoá đơn xử lý'}</button>
        <button className="btn" disabled={!sel} data-testid="list-xlsx"
          onClick={() => sel && download(`/einvoice/error-lists/${sel.id}/xlsx`, `01_BK_DCTT_${sel.list_no}.xlsx`).catch((e) => toast(errorText(e), 'error'))}>
          <FileSpreadsheet size={15} /> Tải mẫu 01/BK-ĐCTT (Excel)</button>
        <span className="toolbar-sep" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
          onOpen={(r) => canEdit && !locked(r) && setEditing({ id: r.id, form: formOf(r) })}
          storageKey="einvoice-error-lists" exportName="Bang ke 01-BK-DCTT" emptyText="Chưa có bảng kê hoá đơn đã lập sai trong khoảng ngày" />
      </div>
      <div className="split-bottom">
        {sel && (
          <div className="muted small" style={{ margin: '6px 8px 0' }} data-testid="list-summary">
            {KIND[sel.kind]} cho {sel.items.length} hoá đơn · lý do mã {sel.reason_code}{sel.reason_label ? ` — ${sel.reason_label}` : ''}
            {detail && <> · chênh lệch: trước thuế {fmtMoney(detail.total_diff_net)}, thuế {fmtMoney(detail.total_diff_vat)}, thanh toán <b>{fmtMoney(detail.total_diff)}</b></>}
          </div>
        )}
        {detail && detail.problems.length > 0 && (
          <div className="check-strip warn" style={{ margin: 8 }} data-testid="list-problems"><AlertTriangle size={14} /> Chưa dựng được số liệu:
            {detail.problems.map((e, i) => <span key={i} style={{ flexBasis: '100%' }}>• {e}</span>)}
          </div>
        )}
        <DataGrid rows={detail?.rows ?? []} columns={rowCols} rowKey={(r) => r.no} storageKey="einvoice-error-list-rows"
          exportName="Bang ke 01-BK-DCTT - dong" emptyText={sel ? 'Đang tải…' : 'Chọn một bảng kê'} />
      </div>
      {editing && <ListDialog id={editing.id} initial={editing.form} onClose={() => setEditing(null)}
        onSaved={(id) => { setEditing(null); void load(id); }} />}
    </div>
  );
}

function ListDialog({ id, initial, onClose, onSaved }: { id: number | null; initial: Form; onClose: () => void; onSaved: (id: number) => void }) {
  const [f, setF] = useState<Form>(initial);
  const [partners, setPartners] = useState<Partner[]>([]);
  const [invoices, setInvoices] = useState<CandInvoice[]>([]);
  const [vouchers, setVouchers] = useState<CandVoucher[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const set = (p: Partial<Form>) => setF((x) => ({ ...x, ...p }));

  useEffect(() => {
    get<Partner[]>('/partners').then(setPartners, () => setPartners([]));
  }, []);
  useEffect(() => {
    if (!f.partner_id || !f.month) return;
    get<{ invoices: CandInvoice[]; vouchers: CandVoucher[] }>('/einvoice/error-lists/candidates', { partnerId: f.partner_id, month: f.month, listId: id ?? undefined })
      .then((r) => { setInvoices(r.invoices); setVouchers(r.vouchers); }, (e) => setErr(errorText(e)));
  }, [f.partner_id, f.month, id]);
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);

  const chosen = new Map(f.items.map((i) => [i.einvoice_id, i]));
  const toggle = (c: CandInvoice) => set({ items: chosen.has(c.id) ? f.items.filter((i) => i.einvoice_id !== c.id) : [...f.items, { einvoice_id: c.id, adjust_voucher_id: null }] });
  const setVoucher = (eid: number, v: number | null) => set({ items: f.items.map((i) => (i.einvoice_id === eid ? { ...i, adjust_voucher_id: v } : i)) });
  const voucherOpts = useMemo<ComboOption[]>(() => vouchers.map((v) => ({
    value: String(v.id), code: v.voucher_no, label: `${v.voucher_no} (${v.voucher_type === 'TL' ? 'giảm' : 'tăng'}) · ${fmtDate(v.voucher_date)} · ${fmtMoney(v.total)}`, sub: v.description ?? undefined,
  })), [vouchers]);

  async function save() {
    setBusy(true);
    setErr('');
    try {
      const body = { ...f, items: f.items.map((i) => ({ einvoice_id: i.einvoice_id, adjust_voucher_id: f.kind === 'adjust' ? i.adjust_voucher_id : null })) };
      const r = id ? await put<{ id: number }>(`/einvoice/error-lists/${id}`, body) : await post<{ id: number }>('/einvoice/error-lists', body);
      toast('Đã lưu bảng kê.');
      onSaved(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`${id ? 'Sửa' : 'Lập'} bảng kê các hoá đơn điện tử đã lập sai (01/BK-ĐCTT)`} onClose={onClose} width={1040}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save} data-testid="list-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Hình thức</span>
          <select className="inp" value={f.kind} data-testid="list-kind"
            onChange={(e) => { const k = e.target.value as Kind; set({ kind: k, reason_code: 13 }); }}>
            <option value="replace">Thay thế</option><option value="adjust">Điều chỉnh</option>
          </select></label>
        <label className="fld"><span>Số bảng kê</span><input className="inp" value={f.list_no} maxLength={50} onChange={(e) => set({ list_no: e.target.value })} data-testid="list-no" /></label>
        <label className="fld"><span>Ngày bảng kê</span><DateInput value={f.list_date} onChange={(v) => set({ list_date: v ?? isoToday() })} /></label>
        <label className="fld"><span>Người mua</span>
          <Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} dropdownWidth={360}
            onChange={(v) => set({ partner_id: v ? Number(v) : null, items: [] })} /></label>
        <label className="fld"><span>Tháng lập hoá đơn</span>
          <input className="inp" type="month" value={f.month.slice(0, 7)} onChange={(e) => e.target.value && set({ month: `${e.target.value}-01`, items: [] })} /></label>
        <ReasonSelect kind={f.kind} value={f.reason_code} onChange={(v) => set({ reason_code: v })} />
      </div>
      <label className="fld" style={{ marginTop: 6 }}><span>Lý do điều chỉnh/thay thế (nội dung cùng sai)</span>
        <input className="inp" value={f.reason} maxLength={500} placeholder="VD: Cùng sai thuế suất 10% → 8%" onChange={(e) => set({ reason: e.target.value })} data-testid="list-reason" /></label>
      <div className="check-strip" style={{ marginTop: 8 }} data-testid="list-guide">
        <span style={{ flexBasis: '100%' }}><Info size={14} style={{ verticalAlign: -2, marginRight: 4 }} />Khoản 1 Điều 10 Thông tư 91/2026/TT-BTC:</span>
        <span style={{ flexBasis: '100%' }}>• Chỉ dùng cho nhiều hoá đơn của cùng một người mua, lập trong cùng tháng và cùng sai thông tin (người mua, tên hàng, đơn giá, số lượng, thuế suất).</span>
        <span style={{ flexBasis: '100%' }}>• Trước khi xử lý: người mua là tổ chức, hộ / cá nhân kinh doanh — lập văn bản thoả thuận ghi rõ nội dung sai; người mua là cá nhân — thông báo cho người mua (hoặc trên website).</span>
        <span style={{ flexBasis: '100%' }}>• {f.kind === 'replace'
          ? 'Thay thế: sửa các chứng từ bán hàng sau khi lập hoá đơn xử lý (chứng từ được mở để sửa), "Thông tin sau" lấy từ chứng từ đã sửa.'
          : 'Điều chỉnh: mỗi hoá đơn chọn một chứng từ chênh lệch — HD bổ sung (tăng) hoặc TL trả lại / giảm giá (giảm), cùng chiều cho cả bảng kê.'}</span>
      </div>
      <div className="panel-title" style={{ marginTop: 10 }}>Hoá đơn còn hiệu lực của người mua trong tháng ({f.items.length} đã chọn)</div>
      <div style={{ maxHeight: 300, overflow: 'auto' }}>
        <table className="mini-table" data-testid="list-candidates">
          <thead><tr><th style={{ width: 30 }} /><th>Ký hiệu / số</th><th>Ngày HĐ</th><th>Chứng từ</th><th className="num">Tổng thanh toán</th><th>Ghi chú</th>
            {f.kind === 'adjust' && <th style={{ width: 320 }}>Chứng từ điều chỉnh</th>}</tr></thead>
          <tbody>
            {invoices.map((c) => {
              const blocked = c.other_list ? `Đang ở bảng kê ${c.other_list}` : c.pending ? 'Đang có bản nháp thay thế / điều chỉnh' : c.kind === 'replace' && f.kind === 'adjust' ? 'Hoá đơn thay thế — chỉ thay thế tiếp' : '';
              return (
                <tr key={c.id}>
                  <td><input type="checkbox" checked={chosen.has(c.id)} disabled={!!blocked && !chosen.has(c.id)} onChange={() => toggle(c)} /></td>
                  <td className="mono">{c.template_code}{c.serial} / {c.invoice_no}</td><td>{fmtDate(c.issue_date)}</td><td>{c.voucher_no}</td>
                  <td className="num">{fmtMoney(c.total)}</td><td className={blocked ? 'text-err' : 'muted'}>{blocked || (c.kind === 'replace' ? 'Hoá đơn thay thế' : '')}</td>
                  {f.kind === 'adjust' && <td>{chosen.has(c.id) && (
                    <Combo value={chosen.get(c.id)?.adjust_voucher_id ? String(chosen.get(c.id)!.adjust_voucher_id) : null} allowClear dropdownWidth={420}
                      options={voucherOpts.filter((o) => !f.items.some((i) => i.einvoice_id !== c.id && String(i.adjust_voucher_id) === o.value))}
                      onChange={(v) => setVoucher(c.id, v ? Number(v) : null)} placeholder="Chọn HD bổ sung / TL" />
                  )}</td>}
                </tr>
              );
            })}
            {invoices.length === 0 && <tr><td colSpan={7} className="muted">{f.partner_id ? 'Không có hoá đơn còn hiệu lực của người mua trong tháng.' : 'Chọn người mua và tháng.'}</td></tr>}
          </tbody>
        </table>
      </div>
      <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú</span><input className="inp" value={f.note ?? ''} maxLength={500} onChange={(e) => set({ note: e.target.value || null })} /></label>
    </Dialog>
  );
}
