import { useCallback, useEffect, useMemo, useState } from 'react';
import { CheckCircle2, ExternalLink, FilePlus2, Info, Pencil, Plus, RefreshCw, Trash2, Undo2, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { navigate } from '../../components/Shell';

type Form = {
  code: string; form: string; title: string; action: boolean; result: boolean; effective: boolean; lines: boolean;
  accept_label: string | null; reject_label: string | null; default_due_days: number | null;
};
type Line = {
  line_no: number; template_code: string; serial: string; invoice_no: number; invoice_date: string | null; apply_type: string | null; reason: string | null;
  einvoice_id: number | null; einvoice_status: string | null; einvoice_kind: string | null; voucher_no: string | null; customer: string | null;
};
type Notice = {
  id: number | string; source: 'notice' | 'registration' | 'error_notice' | 'summary'; screen?: string; form: string; form_code: string; form_title: string;
  notice_no: string | null; notice_date: string; received_date: string; authority?: string | null; content: string | null; result: string | null;
  result_label: string | null; due_date?: string | null; overdue: boolean; effective_from?: string | null; effective_to?: string | null; scope?: string | null;
  status: 'open' | 'done' | 'replied'; reply_date?: string | null; reply_note?: string | null; reply_error_notice_id?: number | null; reply_status?: string | null;
  reply_notice_date?: string | null; note?: string | null; lines: Line[]; unmatched: number;
};
type LineEdit = { template_code: string; serial: string; invoice_no: string; invoice_date: string | null; apply_type: string; reason: string };

const STATUS: Record<Notice['status'], { label: string; cls: string }> = {
  open: { label: 'Chưa xử lý', cls: 'badge-warn' }, replied: { label: 'Đã gửi 04/SS', cls: 'badge-ok' }, done: { label: 'Đã xử lý / ghi nhận', cls: 'badge-info' },
};
const SOURCE: Record<string, string> = { registration: 'Tờ khai 01/ĐKTĐ', error_notice: 'Thông báo 04/SS', summary: 'Bảng tổng hợp 01/TH' };
const EINV_STATUS: Record<string, string> = { issued: 'Đã phát hành', sent: 'Đã gửi', accepted: 'Có mã CQT', replaced: 'Đã bị thay thế', cancelled: 'Đã huỷ', draft: 'Nháp', error: 'Lỗi' };
const dt = (s: string | null | undefined) => (s ? `${s.slice(11, 16)} ${fmtDate(s)}` : '');

/**
 * Sổ thông báo của cơ quan thuế về hoá đơn điện tử (mẫu Phụ lục IV Thông tư 91/2026/TT-BTC): ghi thông báo nhận được, hạn xử lý, trạng thái;
 * 01/TB-RSĐT (hạn 02 ngày) lập 04/SS giải trình; 01/TB-NSD đang hiệu lực chặn phát hành hoá đơn. Gộp kết quả đã ghi ở tờ khai 01/ĐKTĐ, 04/SS, bảng tổng hợp.
 */
export function EInvoiceTaxNoticeScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [openOnly, setOpenOnly] = useState(false);
  const [rows, setRows] = useState<Notice[]>([]);
  const [forms, setForms] = useState<Form[]>([]);
  const [sel, setSel] = useState<Notice | null>(null);
  const [loading, setLoading] = useState(false);
  const [editing, setEditing] = useState<Notice | 'new' | null>(null);
  const [doing, setDoing] = useState(false);
  const canEdit = can('einvoice.issue');

  const load = useCallback(async (selectId?: number | string) => {
    setLoading(true);
    try {
      const list = await get<Notice[]>('/einvoice/tax-notices', { year, openOnly });
      setRows(list);
      setSel((s) => list.find((r) => r.id === (selectId ?? s?.id)) ?? list[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [year, openOnly]);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => { get<Form[]>('/einvoice/tax-notices/forms').then(setForms, (e) => toast(errorText(e), 'error')); }, []);

  const own = sel?.source === 'notice' ? sel : null;
  async function act(fn: () => Promise<unknown>, ok: string, selectId?: number | string) {
    try {
      await fn();
      toast(ok);
      await load(selectId);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: Notice) {
    if (!(await confirmDialog(`Xoá thông báo ${r.form_code} số ${r.notice_no}?`, { danger: true, okText: 'Xoá' }))) return;
    await act(() => del(`/einvoice/tax-notices/${r.id}`), 'Đã xoá.');
  }
  async function reopen(r: Notice) {
    if (!(await confirmDialog('Đưa thông báo về "chưa xử lý"?', { okText: 'Mở lại' }))) return;
    await act(() => post(`/einvoice/tax-notices/${r.id}/reopen`), 'Đã mở lại.', r.id);
  }
  async function reply(r: Notice) {
    try {
      const x = await post<{ id: number; existing: boolean; skipped?: number }>(`/einvoice/tax-notices/${r.id}/reply-notice`, {});
      toast(x.existing ? 'Thông báo đã có 04/SS giải trình — mở màn 04/SS để xem.'
        : `Đã lập 04/SS giải trình (nháp)${x.skipped ? `, bỏ ${x.skipped} hoá đơn không có trong phần mềm` : ''} — nhập nội dung giải trình ở màn Thông báo hoá đơn đã lập sai rồi gửi.`);
      await load(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Notice>[]>(() => [
    { key: 'form_code', title: 'Mẫu', width: 120 },
    { key: 'notice_no', title: 'Số thông báo', width: 130 },
    { key: 'notice_date', title: 'Ngày TB', type: 'date', width: 92 },
    { key: 'received_date', title: 'Ngày nhận', type: 'date', width: 92 },
    { key: 'form_title', title: 'Về việc', width: 300, value: (r) => r.content ? `${r.form_title} — ${r.content}` : r.form_title },
    { key: 'result_label', title: 'Kết quả', width: 140, cellClass: (r) => (r.result === 'rejected' ? 'text-err' : r.result === 'accepted' ? 'text-ok' : undefined) },
    { key: 'due_date', title: 'Hạn xử lý', type: 'date', width: 92, cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'effective_from', title: 'Hiệu lực', width: 200, value: (r) => r.effective_from ? `từ ${dt(r.effective_from)}${r.effective_to ? ` đến ${dt(r.effective_to)}` : ''}` : '' },
    { key: 'status', title: 'Trạng thái', width: 140, value: (r) => STATUS[r.status].label, render: (r) => <span className={'badge ' + STATUS[r.status].cls}>{STATUS[r.status].label}</span> },
    { key: 'reply_note', title: 'Xử lý', width: 260, value: (r) => r.source !== 'notice' ? `Ghi ở ${SOURCE[r.source]}`
      : r.reply_error_notice_id ? `04/SS giải trình ngày ${fmtDate(r.reply_notice_date ?? '')} (${r.reply_status === 'draft' ? 'nháp — chưa gửi' : r.reply_status === 'sent' ? 'đã gửi' : r.reply_status === 'accepted' ? 'CQT tiếp nhận' : r.reply_status === 'rejected' ? 'không tiếp nhận' : ''})`
      : r.reply_note ? `${fmtDate(r.reply_date ?? '')}: ${r.reply_note}` : r.overdue ? 'Quá hạn xử lý' : '',
      cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
  ], []);
  const lineCols = useMemo<Column<Line>[]>(() => [
    { key: 'line_no', title: 'STT', width: 50, align: 'right' },
    { key: 'serial', title: 'Ký hiệu', width: 100, value: (l) => l.template_code + l.serial },
    { key: 'invoice_no', title: 'Số HĐ', width: 90, align: 'right', value: (l) => String(l.invoice_no).padStart(8, '0') },
    { key: 'invoice_date', title: 'Ngày lập', type: 'date', width: 92 },
    { key: 'apply_type', title: 'Loại áp dụng', width: 140 },
    { key: 'reason', title: 'Lý do', width: 300 },
    { key: 'voucher_no', title: 'Trong phần mềm', width: 260, value: (l) => l.einvoice_id ? `${l.voucher_no ?? ''} · ${l.customer ?? ''} · ${EINV_STATUS[l.einvoice_status ?? ''] ?? l.einvoice_status}` : 'Không tìm thấy hoá đơn',
      cellClass: (l) => (l.einvoice_id ? undefined : 'text-err') },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="taxnotice-new"><Plus size={15} /> Ghi thông báo</button>
        <button className="btn" disabled={!canEdit || !own} onClick={() => own && setEditing(own)}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !own} onClick={() => own && remove(own)}><Trash2 size={15} /> Xoá</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || own?.form !== 'rsdt' || own.status === 'done'} onClick={() => own && reply(own)} data-testid="taxnotice-reply"
          title="01/TB-RSĐT: người bán rà soát, điều chỉnh / thay thế (khoản 3 Điều 10 TT 91/2026) và thông báo cơ quan thuế bằng 04/SS-HĐĐT cột (8) giải trình trong 02 ngày">
          <FilePlus2 size={15} /> Lập 04/SS giải trình</button>
        <button className="btn" disabled={!canEdit || own?.status !== 'open'} onClick={() => setDoing(true)} data-testid="taxnotice-done"><CheckCircle2 size={15} /> Đã xử lý</button>
        <button className="btn" disabled={!canEdit || own?.status !== 'done'} onClick={() => own && reopen(own)}><Undo2 size={15} /> Mở lại</button>
        <button className="btn" disabled={!sel || (sel.source === 'notice' && !sel.reply_error_notice_id)}
          onClick={() => sel && navigate(sel.source === 'notice' ? 'sales/einvoice-error-notices' : sel.screen!)}><ExternalLink size={15} /> Mở chứng từ</button>
        <span className="toolbar-sep" />
        <label className="tb-field">Năm <input className="inp" type="number" style={{ width: 80 }} value={year} onChange={(e) => setYear(Number(e.target.value) || year)} /></label>
        <label className="tb-field"><input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} data-testid="taxnotice-open" /> Chỉ chưa xử lý</label>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => String(r.id)} selectedKey={sel ? String(sel.id) : undefined} onSelect={setSel} loading={loading}
          onOpen={(r) => canEdit && r.source === 'notice' && setEditing(r)}
          storageKey="einvoice-tax-notices" exportName="So thong bao co quan thue" emptyText="Chưa có thông báo của cơ quan thuế trong năm" />
      </div>
      <div className="split-bottom">
        {sel && sel.source === 'notice' && sel.unmatched > 0 && (
          <div className="check-strip warn" style={{ margin: 8 }}><Info size={14} /> {sel.unmatched} hoá đơn trên thông báo không có trong phần mềm (theo ký hiệu mẫu, ký hiệu, số) — kiểm tra lại số liệu nhập.</div>
        )}
        <DataGrid rows={sel?.lines ?? []} columns={lineCols} rowKey={(l) => l.line_no} storageKey="einvoice-tax-notice-lines" exportName="Thong bao CQT - hoa don"
          emptyText={sel ? (sel.lines.length ? '' : 'Thông báo không nêu danh sách hoá đơn') : 'Chọn một thông báo'} />
      </div>
      {editing && <EditDialog n={editing === 'new' ? null : editing} forms={forms} onClose={() => setEditing(null)} onSaved={(id) => { setEditing(null); void load(id); }} />}
      {doing && own && <DoneDialog n={own} onClose={() => setDoing(false)} onSaved={() => { setDoing(false); void load(own.id); }} />}
    </div>
  );
}

const blankLine = (): LineEdit => ({ template_code: '1', serial: '', invoice_no: '', invoice_date: null, apply_type: '', reason: '' });

function EditDialog({ n, forms, onClose, onSaved }: { n: Notice | null; forms: Form[]; onClose: () => void; onSaved: (id: number) => void }) {
  const [form, setForm] = useState(n?.form ?? 'rsdt');
  const [no, setNo] = useState(n?.notice_no ?? '');
  const [date, setDate] = useState<string | null>(n?.notice_date.slice(0, 10) ?? isoToday());
  const [received, setReceived] = useState<string | null>(n?.received_date.slice(0, 10) ?? isoToday());
  const [authority, setAuthority] = useState(n?.authority ?? '');
  const [content, setContent] = useState(n?.content ?? '');
  const [result, setResult] = useState<string | null>(n?.result ?? null);
  const [due, setDue] = useState<string | null>(n?.due_date?.slice(0, 10) ?? null);
  const [from, setFrom] = useState(n?.effective_from?.slice(0, 16) ?? '');
  const [to, setTo] = useState(n?.effective_to?.slice(0, 16) ?? '');
  const [scope, setScope] = useState(n?.scope ?? 'all');
  const [note, setNote] = useState(n?.note ?? '');
  const [lines, setLines] = useState<LineEdit[]>(n?.lines.map((l) => ({ template_code: l.template_code, serial: l.serial, invoice_no: String(l.invoice_no),
    invoice_date: l.invoice_date?.slice(0, 10) ?? null, apply_type: l.apply_type ?? '', reason: l.reason ?? '' })) ?? [blankLine()]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const f = forms.find((x) => x.code === form);
  const setLine = (i: number, patch: Partial<LineEdit>) => setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...patch } : l)));
  async function save() {
    if (!f) return;
    setBusy(true);
    setErr('');
    const body = {
      form, notice_no: no, notice_date: date, received_date: received, authority: authority || null, content: content || null,
      result: f.result ? result : null, due_date: due, effective_from: f.effective && from ? from : null,
      effective_to: f.effective && (form === 'nsd' || form === 'sdps') && to ? to : null, scope: form === 'nsd' ? scope : null, note: note || null,
      lines: f.lines ? lines.filter((l) => l.serial.trim() || l.invoice_no.trim()).map((l) => ({ template_code: l.template_code, serial: l.serial,
        invoice_no: Number(l.invoice_no) || null, invoice_date: l.invoice_date, apply_type: l.apply_type || null, reason: l.reason || null })) : [],
    };
    try {
      const r = n ? await put<{ id: number }>(`/einvoice/tax-notices/${n.id}`, body) : await post<{ id: number }>('/einvoice/tax-notices', body);
      toast('Đã lưu thông báo.');
      onSaved(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={n ? `Thông báo ${n.form_code} số ${n.notice_no}` : 'Ghi thông báo của cơ quan thuế'} onClose={onClose} width={980}
      footer={<>{err ? <div className="form-error grow" style={{ whiteSpace: 'pre-line' }}>{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save} data-testid="taxnotice-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Mẫu thông báo</span>
          <select className="inp" value={form} onChange={(e) => { setForm(e.target.value); setResult(null); }} data-testid="taxnotice-form">
            {forms.map((x) => <option key={x.code} value={x.code}>{x.form} — {x.title}</option>)}</select></label>
        <label className="fld"><span>Số thông báo<i className="req"> *</i></span><input className="inp" maxLength={60} value={no} onChange={(e) => setNo(e.target.value)} data-testid="taxnotice-no" /></label>
        <label className="fld"><span>Ngày thông báo</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Ngày nhận</span><DateInput value={received} onChange={setReceived} /></label>
        <label className="fld"><span>Cơ quan thuế</span><input className="inp" maxLength={200} value={authority} onChange={(e) => setAuthority(e.target.value)} /></label>
        {f?.result && (
          <label className="fld"><span>Kết quả<i className="req"> *</i></span>
            <select className="inp" value={result ?? ''} onChange={(e) => setResult(e.target.value || null)} data-testid="taxnotice-result">
              <option value="">— Chọn —</option><option value="accepted">{f.accept_label}</option><option value="rejected">{f.reject_label}</option></select></label>
        )}
        {(f?.action || form === 'other') && (
          <label className="fld"><span>Hạn xử lý{form === 'bstt' && <i className="req"> *</i>}</span><DateInput value={due} onChange={setDue} /></label>
        )}
        {f?.effective && <>
          <label className="fld"><span>Hiệu lực từ<i className="req"> *</i></span>
            <input className="inp" type="datetime-local" value={from} onChange={(e) => setFrom(e.target.value)} data-testid="taxnotice-from" /></label>
          {(form === 'nsd' || form === 'sdps') && (
            <label className="fld"><span>Đến (tạm ngừng)</span><input className="inp" type="datetime-local" value={to} onChange={(e) => setTo(e.target.value)} /></label>
          )}
        </>}
        {form === 'nsd' && (
          <label className="fld"><span>Phạm vi ngừng</span>
            <select className="inp" value={scope} onChange={(e) => setScope(e.target.value)}>
              <option value="all">Hoá đơn điện tử</option><option value="cash_register">Hoá đơn điện tử khởi tạo từ máy tính tiền</option></select></label>
        )}
        <label className="fld span3"><span>Nội dung / lý do</span><input className="inp" maxLength={2000} value={content} onChange={(e) => setContent(e.target.value)} /></label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <p className="muted small" style={{ marginTop: 6 }} data-testid="taxnotice-hint">
        {form === 'rsdt' && <>Hạn xử lý mặc định: {f?.default_due_days} ngày kể từ ngày nhận (mẫu 01/TB-RSĐT). Rà soát hoá đơn, điều chỉnh / thay thế nếu sai (khoản 3 Điều 10 TT 91/2026) và
          thông báo cơ quan thuế bằng 04/SS-HĐĐT cột (8) giải trình — bấm "Lập 04/SS giải trình" sau khi lưu.</>}
        {form === 'bstt' && <>Nhập hạn gửi văn bản giải trình, bổ sung thông tin ghi trên thông báo ("trước ngày …").</>}
        {form === 'nsd' && <>Từ thời điểm ngừng / tạm ngừng có hiệu lực, hoá đơn lập ra là hoá đơn không hợp pháp — phần mềm chặn phát hành trong thời gian này cho tới khi ghi thông báo 01/TB-SD.</>}
        {form === 'ktt' && <>Chuyển sang hoá đơn điện tử có mã của cơ quan thuế từ ngày hiệu lực: thay đổi thông tin trên tờ khai 01/ĐKTĐ-HĐĐT, khai ký hiệu có chữ C.</>}
        {f?.result && <>Kết quả không tiếp nhận / không chấp nhận / không hợp lệ: thông báo ở trạng thái chưa xử lý cho tới khi bấm "Đã xử lý".</>}
      </p>
      {f?.lines && <>
        <div className="panel-title" style={{ marginTop: 8 }}>Hoá đơn nêu trên thông báo</div>
        <table className="mini-table" data-testid="taxnotice-lines">
          <thead><tr><th>Mẫu số</th><th>Ký hiệu</th><th>Số hoá đơn</th><th>Ngày lập</th><th>Loại áp dụng</th><th>Lý do</th><th /></tr></thead>
          <tbody>
            {lines.map((l, i) => (
              <tr key={i}>
                <td><input className="inp" style={{ width: 50 }} maxLength={1} value={l.template_code} onChange={(e) => setLine(i, { template_code: e.target.value })} /></td>
                <td><input className="inp" style={{ width: 100 }} maxLength={8} value={l.serial} onChange={(e) => setLine(i, { serial: e.target.value.toUpperCase() })} /></td>
                <td><input className="inp" style={{ width: 100 }} value={l.invoice_no} onChange={(e) => setLine(i, { invoice_no: e.target.value.replace(/\D/g, '') })} /></td>
                <td><DateInput value={l.invoice_date} onChange={(v) => setLine(i, { invoice_date: v })} /></td>
                <td><input className="inp" maxLength={100} value={l.apply_type} onChange={(e) => setLine(i, { apply_type: e.target.value })} /></td>
                <td><input className="inp" maxLength={1000} value={l.reason} onChange={(e) => setLine(i, { reason: e.target.value })} /></td>
                <td><button className="icon-btn" title="Bỏ dòng" onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><X size={14} /></button></td>
              </tr>
            ))}
          </tbody>
        </table>
        <button className="btn" style={{ marginTop: 6 }} onClick={() => setLines((ls) => [...ls, blankLine()])}><Plus size={14} /> Thêm hoá đơn</button>
      </>}
    </Dialog>
  );
}

function DoneDialog({ n, onClose, onSaved }: { n: Notice; onClose: () => void; onSaved: () => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  async function save() {
    setBusy(true);
    setErr('');
    try {
      await post(`/einvoice/tax-notices/${n.id}/done`, { reply_date: date, reply_note: text });
      toast('Đã ghi nhận xử lý.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Xử lý thông báo ${n.form_code} số ${n.notice_no}`} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save} data-testid="taxnotice-done-save">Ghi nhận</button></>}>
      <div className="form-grid two">
        <label className="fld"><span>Ngày xử lý</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Đã xử lý thế nào<i className="req"> *</i></span>
          <input className="inp" maxLength={1000} value={text} onChange={(e) => setText(e.target.value)} data-testid="taxnotice-done-note"
            placeholder="VD: Đã gửi văn bản giải trình số …; đã lập hoá đơn thay thế …; đã chuyển sang hoá đơn có mã" /></label>
      </div>
    </Dialog>
  );
}
