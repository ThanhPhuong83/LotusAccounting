import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, FileSpreadsheet, Info, Pencil, Plus, RefreshCw, RotateCcw, Send, Trash2, Undo2, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { StepDialog } from './EInvoiceRegistrationScreen';

type Row = {
  line_no: number; status: number; status_label: string; template_code: string; serial: string; invoice_no: number; issue_date: string;
  buyer_name: string | null; buyer_tax_code: string | null; buyer_address: string | null; customer_code: string | null; item_name: string; unit: string | null;
  quantity: number | null; net: number; vat_rate: string | null; vat: number; total: number; exchange_rate: number | null; related: string; note: string | null;
};
type Summary = {
  id: number; period_type: 'T' | 'Q'; period_year: number; period_no: number; period: string; first_time: boolean; supplement_no: number | null; seq_no: number;
  currency: string; goods_type: number; summary_date: string; place: string | null; list_no: string | null; list_date: string | null;
  status: 'draft' | 'sent' | 'accepted' | 'rejected'; sent_date: string | null; transaction_no: string | null; result_date: string | null; result_no: string | null;
  reject_reason: string | null; note: string | null; due_date: string; overdue: boolean; invoices: number; lines: number; net: number; vat: number; total: number;
  errors: string[]; rows: Row[];
};
type Defaults = { period_type: 'T' | 'Q'; period_year: number; period_no: number; place: string | null; series: string[]; registered: boolean; has_registration: boolean };
type Pending = {
  id: number; template_code: string; serial: string; invoice_no: number; issue_date: string; kind: string; status: string; voucher_no: string; total: number;
  currency: string; list_no: string | null; related: string | null;
};

const STATUS: Record<Summary['status'], { label: string; cls: string }> = {
  draft: { label: 'Nháp', cls: 'badge-info' }, sent: { label: 'Đã gửi CQT', cls: 'badge-warn' },
  accepted: { label: 'CQT đã tiếp nhận', cls: 'badge-ok' }, rejected: { label: 'Không tiếp nhận', cls: 'badge-err' },
};
const KIND: Record<string, string> = { original: 'Gốc', replace: 'Thay thế', adjust: 'Điều chỉnh' };
const fileOf = (s: Summary, ext: string) => `01_TH_HDDT_${s.period_type}${String(s.period_no).padStart(2, '0')}${s.period_year}_${s.seq_no}.${ext}`;

/**
 * Bảng tổng hợp dữ liệu hoá đơn điện tử gửi cơ quan thuế (Mẫu 01/TH-HĐĐT, TT 91/2026/TT-BTC): hoá đơn không mã của ký hiệu "chuyển theo bảng tổng hợp",
 * theo tháng / quý của kỳ khai GTGT, hạn gửi cùng hạn tờ khai GTGT; bảng lần đầu / bổ sung; hoá đơn theo bảng kê 01/BK-ĐCTT đi bảng riêng.
 */
export function EInvoiceSummaryScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [rows, setRows] = useState<Summary[]>([]);
  const [sel, setSel] = useState<Summary | null>(null);
  const [loading, setLoading] = useState(false);
  const [defs, setDefs] = useState<Defaults | null>(null);
  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState<Summary | null>(null);
  const [step, setStep] = useState<'submit' | 'accept' | 'reject' | null>(null);
  const canEdit = can('einvoice.issue');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const list = await get<Summary[]>('/einvoice/summaries', { year });
      setRows(list);
      setSel((s) => list.find((r) => r.id === (selectId ?? s?.id)) ?? list[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [year]);
  useEffect(() => {
    void load();
  }, [load]);
  useEffect(() => {
    get<Defaults>('/einvoice/summaries/defaults').then(setDefs, (e) => toast(errorText(e), 'error'));
  }, []);

  async function act(fn: () => Promise<unknown>, ok: string, selectId?: number) {
    try {
      await fn();
      toast(ok);
      await load(selectId);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: Summary) {
    if (!(await confirmDialog('Xoá bảng tổng hợp nháp này?', { danger: true, okText: 'Xoá' }))) return;
    await act(() => del(`/einvoice/summaries/${r.id}`), 'Đã xoá.');
  }
  async function rebuild(r: Summary) {
    if (!(await confirmDialog('Lập lại dòng của bảng theo hoá đơn hiện có trong kỳ?', { okText: 'Lập lại' }))) return;
    await act(() => post(`/einvoice/summaries/${r.id}/rebuild`), 'Đã lập lại bảng tổng hợp.', r.id);
  }
  async function reopen(r: Summary) {
    if (!(await confirmDialog(r.status === 'sent' ? 'Đưa bảng tổng hợp về nháp?' : 'Bỏ kết quả của cơ quan thuế, đưa bảng về "Đã gửi"?', { okText: 'Mở lại' }))) return;
    await act(() => post(`/einvoice/summaries/${r.id}/reopen`), 'Đã mở lại.', r.id);
  }

  const columns = useMemo<Column<Summary>[]>(() => [
    { key: 'period', title: 'Kỳ dữ liệu', width: 110 },
    { key: 'seq_no', title: 'Số', width: 50, align: 'right' },
    { key: 'first_time', title: 'Lần', width: 110, value: (r) => (r.first_time ? 'Lần đầu' : `Bổ sung lần ${r.supplement_no}`) },
    { key: 'currency', title: 'Tiền', width: 56 },
    { key: 'list_no', title: 'Theo bảng kê', width: 110 },
    { key: 'status', title: 'Trạng thái', width: 130, value: (r) => STATUS[r.status].label, render: (r) => <span className={'badge ' + STATUS[r.status].cls}>{STATUS[r.status].label}</span> },
    { key: 'invoices', title: 'Số HĐ', type: 'number', width: 70 },
    { key: 'net', title: 'Chưa thuế', type: 'money', width: 120 },
    { key: 'vat', title: 'Thuế GTGT', type: 'money', width: 110 },
    { key: 'total', title: 'Thanh toán', type: 'money', width: 120 },
    { key: 'summary_date', title: 'Ngày lập', type: 'date', width: 92 },
    { key: 'due_date', title: 'Hạn gửi', type: 'date', width: 92, cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'sent_date', title: 'Ngày gửi', type: 'date', width: 92 },
    { key: 'transaction_no', title: 'Mã giao dịch', width: 120 },
    { key: 'result_no', title: 'Số TB kết quả', width: 120 },
    { key: 'note', title: 'Ghi chú', width: 240, value: (r) => r.reject_reason ?? (r.errors.length ? `Thiếu: ${r.errors.length} mục` : r.overdue ? 'Quá hạn gửi' : r.note ?? ''),
      cellClass: (r) => (r.reject_reason || r.errors.length || r.overdue ? 'text-err' : undefined) },
  ], []);
  const rowCols = useMemo<Column<Row>[]>(() => [
    { key: 'line_no', title: 'STT', width: 50, align: 'right' },
    { key: 'serial', title: 'Ký hiệu', width: 90, value: (l) => l.template_code + l.serial },
    { key: 'invoice_no', title: 'Số HĐ', width: 80, align: 'right', value: (l) => String(l.invoice_no).padStart(8, '0') },
    { key: 'issue_date', title: 'Ngày HĐ', type: 'date', width: 90 },
    { key: 'buyer_name', title: 'Người mua', width: 200 },
    { key: 'buyer_tax_code', title: 'MST / mã KH', width: 110, value: (l) => l.buyer_tax_code ?? l.customer_code ?? '' },
    { key: 'item_name', title: 'Mặt hàng', width: 200 },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 80 },
    { key: 'net', title: 'Chưa thuế', type: 'money', width: 110 },
    { key: 'vat_rate', title: 'Thuế suất', width: 70 },
    { key: 'vat', title: 'Thuế GTGT', type: 'money', width: 100 },
    { key: 'total', title: 'Thanh toán', type: 'money', width: 110 },
    { key: 'status_label', title: 'Trạng thái', width: 90 },
    { key: 'related', title: 'Hoá đơn liên quan', width: 240 },
  ], []);

  return (
    <div className="split">
      {defs && (defs.series.length === 0 || !defs.registered) && (
        <div className="check-strip warn" style={{ margin: 8 }} data-testid="summary-setup"><AlertTriangle size={14} />
          {defs.series.length === 0 && <span style={{ flexBasis: '100%' }}>• Chưa có ký hiệu nào "Chuyển dữ liệu theo Bảng tổng hợp" — đánh dấu ở Hoá đơn › Mẫu số, ký hiệu hoá đơn (chỉ ký hiệu không mã, chữ K).</span>}
          {!defs.registered && <span style={{ flexBasis: '100%' }}>• {defs.has_registration ? 'Tờ khai 01/ĐKTĐ-HĐĐT đã được chấp nhận chưa chọn' : 'Chưa có tờ khai 01/ĐKTĐ-HĐĐT được chấp nhận với'} phương thức chuyển dữ liệu theo Bảng tổng hợp (01/TH-HĐĐT).</span>}
        </div>
      )}
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setCreating(true)} data-testid="summary-new"><Plus size={15} /> Lập bảng tổng hợp</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && setEditing(sel)}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && rebuild(sel)}><RotateCcw size={15} /> Lập lại</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="btn" disabled={!sel} data-testid="summary-xlsx"
          onClick={() => sel && download(`/einvoice/summaries/${sel.id}/xlsx`, fileOf(sel, 'xlsx')).catch((e) => toast(errorText(e), 'error'))}>
          <FileSpreadsheet size={15} /> Tải mẫu (Excel)
        </button>
        <button className="btn" disabled={!sel} title="XML định dạng 2.1.1 (Quyết định 1233/QĐ-CT của Cục Thuế) để ký, gửi qua tổ chức cung cấp dịch vụ hoá đơn"
          onClick={() => sel && download(`/einvoice/summaries/${sel.id}/xml`, fileOf(sel, 'xml')).catch((e) => toast(errorText(e), 'error'))}>
          <Download size={15} /> Tải XML
        </button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => setStep('submit')}><Send size={15} /> Ghi nhận đã gửi</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'sent'} onClick={() => setStep('accept')}><CheckCircle2 size={15} /> CQT tiếp nhận</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'sent'} onClick={() => setStep('reject')}><XCircle size={15} /> Không tiếp nhận</button>
        <button className="btn" disabled={!canEdit || !sel || sel.status === 'draft'} onClick={() => sel && reopen(sel)}><Undo2 size={15} /> Mở lại</button>
        <span className="toolbar-sep" />
        <label className="tb-field">Năm <input className="inp" type="number" style={{ width: 80 }} value={year} onChange={(e) => setYear(Number(e.target.value) || year)} /></label>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
          onOpen={(r) => canEdit && r.status === 'draft' && setEditing(r)}
          storageKey="einvoice-summaries" exportName="Bang tong hop 01-TH-HDDT" emptyText="Chưa có bảng tổng hợp dữ liệu hoá đơn trong năm" />
      </div>
      <div className="split-bottom">
        {sel && sel.errors.length > 0 && (
          <div className="check-strip warn" style={{ margin: 8 }} data-testid="summary-errors"><AlertTriangle size={14} /> Cần bổ sung trước khi gửi:
            {sel.errors.map((e, i) => <span key={i} style={{ flexBasis: '100%' }}>• {e}</span>)}
          </div>
        )}
        <DataGrid rows={sel?.rows ?? []} columns={rowCols} rowKey={(l) => l.line_no} storageKey="einvoice-summary-rows"
          exportName="Bang tong hop - dong" emptyText={sel ? 'Bảng chưa có dòng' : 'Chọn một bảng tổng hợp'} />
      </div>
      {creating && defs && <CreateDialog defs={defs} onClose={() => setCreating(false)} onSaved={(id, y) => { setCreating(false); if (y !== year) setYear(y); void load(id); }} />}
      {editing && <EditDialog s={editing} onClose={() => setEditing(null)} onSaved={(id) => { setEditing(null); void load(id); }} />}
      {step && sel && (
        <StepDialog url={`/einvoice/summaries/${sel.id}`} step={step} what="bảng tổng hợp" acceptLabel="Số thông báo kết quả kiểm tra dữ liệu (01/TB-KTDL)"
          onClose={() => setStep(null)} onDone={() => { setStep(null); void load(sel.id); }} />
      )}
    </div>
  );
}

function CreateDialog({ defs, onClose, onSaved }: { defs: Defaults; onClose: () => void; onSaved: (id: number, year: number) => void }) {
  const [type, setType] = useState<'T' | 'Q'>(defs.period_type);
  const [y, setY] = useState(defs.period_year);
  const [no, setNo] = useState(defs.period_no);
  const [currency, setCurrency] = useState('VND');
  const [goods, setGoods] = useState(9);
  const [date, setDate] = useState<string | null>(isoToday());
  const [place, setPlace] = useState(defs.place ?? '');
  const [note, setNote] = useState('');
  const [listInvoice, setListInvoice] = useState<number | null>(null);
  const [pending, setPending] = useState<Pending[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => {
    setListInvoice(null);
    get<Pending[]>('/einvoice/summaries/pending', { periodType: type, periodYear: y, periodNo: no }).then(setPending, (e) => setErr(errorText(e)));
  }, [type, y, no]);
  const regular = pending.filter((p) => !p.list_no && p.currency === currency);
  const listed = pending.filter((p) => p.list_no);
  const currencies = [...new Set(pending.map((p) => p.currency))];
  async function save() {
    setBusy(true);
    setErr('');
    try {
      const r = await post<{ id: number }>('/einvoice/summaries', {
        period_type: type, period_year: y, period_no: no, currency, goods_type: goods, summary_date: date, place: place || null, note: note || null,
        einvoice_id: listInvoice,
      });
      toast('Đã lập bảng tổng hợp.');
      onSaved(r.id, y);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Lập bảng tổng hợp dữ liệu hoá đơn điện tử (01/TH-HĐĐT)" onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save} data-testid="summary-save">Lập bảng</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Loại kỳ</span>
          <select className="inp" value={type} onChange={(e) => { const t = e.target.value as 'T' | 'Q'; setType(t); setNo(1); }} data-testid="summary-type">
            <option value="T">Tháng</option><option value="Q">Quý</option></select></label>
        <label className="fld"><span>{type === 'T' ? 'Tháng' : 'Quý'}</span>
          <select className="inp" value={no} onChange={(e) => setNo(Number(e.target.value))} data-testid="summary-no">
            {Array.from({ length: type === 'T' ? 12 : 4 }, (_, i) => <option key={i + 1} value={i + 1}>{i + 1}</option>)}</select></label>
        <label className="fld"><span>Năm</span><input className="inp" type="number" value={y} onChange={(e) => setY(Number(e.target.value) || y)} /></label>
        <label className="fld"><span>Đồng tiền</span>
          <select className="inp" value={currency} onChange={(e) => setCurrency(e.target.value)}>
            {[...new Set(['VND', ...currencies])].map((c) => <option key={c}>{c}</option>)}</select></label>
        <label className="fld"><span>Loại hàng hoá, dịch vụ</span>
          <select className="inp" value={goods} onChange={(e) => setGoods(Number(e.target.value))}>
            <option value={9}>9 — Khác</option><option value={2}>2 — Vận tải hàng không</option></select></label>
        <label className="fld"><span>Ngày lập</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Địa danh<i className="req"> *</i></span><input className="inp" maxLength={50} value={place} onChange={(e) => setPlace(e.target.value)} data-testid="summary-place" /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      {type !== defs.period_type && (
        <p className="einv-warn"><AlertTriangle size={14} /> Kỳ khai thuế GTGT của đơn vị theo {defs.period_type === 'Q' ? 'quý' : 'tháng'} — bảng tổng hợp lập theo kỳ khai GTGT.</p>
      )}
      <div className="check-strip" style={{ marginTop: 8 }}>
        <span style={{ flexBasis: '100%' }}><Info size={14} style={{ verticalAlign: -2, marginRight: 4 }} />Hoá đơn đã cấp số của ký hiệu chuyển theo bảng tổng hợp ({defs.series.join(', ') || 'chưa có'}),
          lập trong kỳ, chưa có trên bảng tổng hợp nào. Mỗi dòng hàng của hoá đơn một dòng; hoá đơn thay thế / điều chỉnh ghi hoá đơn liên quan. Kỳ đã có bảng thì bảng mới là bảng bổ sung.</span>
        <span style={{ flexBasis: '100%' }}>Hoá đơn thay thế / điều chỉnh theo bảng kê 01/BK-ĐCTT: mỗi hoá đơn một bảng riêng — chọn ở danh sách dưới.</span>
      </div>
      <div className="panel-title" style={{ marginTop: 10 }}>Hoá đơn chưa tổng hợp ({currency}): {regular.length}{listed.length ? ` · theo bảng kê: ${listed.length}` : ''}</div>
      <div style={{ maxHeight: 260, overflow: 'auto' }}>
        <table className="mini-table" data-testid="summary-pending">
          <thead><tr><th style={{ width: 30 }} /><th>Ký hiệu / số</th><th>Ngày HĐ</th><th>Chứng từ</th><th>Loại</th><th>Hoá đơn liên quan</th><th>Tiền</th><th className="num">Tổng thanh toán</th></tr></thead>
          <tbody>
            {listed.map((p) => (
              <tr key={p.id}>
                <td><input type="radio" name="list-inv" checked={listInvoice === p.id} onChange={() => { setListInvoice(p.id); setCurrency(p.currency); }} /></td>
                <td className="mono">{p.template_code}{p.serial} / {p.invoice_no}</td><td>{fmtDate(p.issue_date)}</td><td>{p.voucher_no}</td>
                <td>{KIND[p.kind] ?? p.kind}</td><td>Bảng kê {p.list_no}</td><td>{p.currency}</td><td className="num">{fmtMoney(p.total)}</td>
              </tr>
            ))}
            {listed.length > 0 && (
              <tr><td><input type="radio" name="list-inv" checked={listInvoice === null} onChange={() => setListInvoice(null)} /></td>
                <td colSpan={7} className="muted">Bảng chung cho các hoá đơn dưới đây</td></tr>
            )}
            {regular.map((p) => (
              <tr key={p.id} className={listInvoice ? 'muted' : undefined}>
                <td /><td className="mono">{p.template_code}{p.serial} / {p.invoice_no}</td><td>{fmtDate(p.issue_date)}</td><td>{p.voucher_no}</td>
                <td>{KIND[p.kind] ?? p.kind}</td><td>{p.related ?? ''}</td><td>{p.currency}</td><td className="num">{fmtMoney(p.total)}</td>
              </tr>
            ))}
            {pending.length === 0 && <tr><td colSpan={8} className="muted">Không có hoá đơn chưa tổng hợp trong kỳ.</td></tr>}
          </tbody>
        </table>
      </div>
    </Dialog>
  );
}

function EditDialog({ s, onClose, onSaved }: { s: Summary; onClose: () => void; onSaved: (id: number) => void }) {
  const [goods, setGoods] = useState(s.goods_type);
  const [date, setDate] = useState<string | null>(s.summary_date.slice(0, 10));
  const [place, setPlace] = useState(s.place ?? '');
  const [note, setNote] = useState(s.note ?? '');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  async function save() {
    setBusy(true);
    setErr('');
    try {
      await put(`/einvoice/summaries/${s.id}`, { goods_type: goods, summary_date: date, place: place || null, note: note || null });
      toast('Đã lưu.');
      onSaved(s.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Bảng tổng hợp ${s.period} — số ${s.seq_no}`} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button></>}>
      <div className="form-grid two">
        <label className="fld"><span>Loại hàng hoá, dịch vụ</span>
          <select className="inp" value={goods} onChange={(e) => setGoods(Number(e.target.value))}>
            <option value={9}>9 — Khác</option><option value={2}>2 — Vận tải hàng không</option></select></label>
        <label className="fld"><span>Ngày lập</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Địa danh<i className="req"> *</i></span><input className="inp" maxLength={50} value={place} onChange={(e) => setPlace(e.target.value)} /></label>
        <label className="fld"><span>Ghi chú</span><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <p className="muted small" style={{ marginTop: 6 }}>Dòng hoá đơn lấy từ dữ liệu hoá đơn đã lập — có hoá đơn mới trong kỳ thì bấm "Lập lại".</p>
    </Dialog>
  );
}
