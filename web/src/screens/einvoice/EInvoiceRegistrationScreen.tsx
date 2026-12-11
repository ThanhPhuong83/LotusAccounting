import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, FilePlus2, Pencil, Plus, RefreshCw, Send, Trash2, Undo2, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

type Cert = { issuer: string; serial: string; from: string | null; to: string | null; action: 'add' | 'extend' | 'stop' };
type Reg = {
  id: number; kind: 'new' | 'change'; reg_date: string; status: 'draft' | 'sent' | 'accepted' | 'rejected';
  with_code: boolean; without_code: boolean; cash_register: boolean; send_method: string | null; data_mode: string | null; invoice_types: string[];
  contact_name: string | null; contact_address: string | null; contact_email: string | null; contact_phone: string | null; place: string | null; signer: string | null;
  certificates: Cert[]; sent_date: string | null; transaction_no: string | null; accepted_date: string | null; notice_no: string | null;
  reject_reason: string | null; note: string | null; errors: string[];
};
type Form = Omit<Reg, 'id' | 'status' | 'sent_date' | 'transaction_no' | 'accepted_date' | 'notice_no' | 'reject_reason' | 'errors'>;
type Status = { accepted: { id: number; accepted_date: string; notice_no: string | null } | null; pending: number; warnings: string[] };

const STATUS: Record<Reg['status'], { label: string; cls: string }> = {
  draft: { label: 'Nháp', cls: 'badge-info' }, sent: { label: 'Đã gửi CQT', cls: 'badge-warn' },
  accepted: { label: 'Được chấp nhận', cls: 'badge-ok' }, rejected: { label: 'Không chấp nhận', cls: 'badge-err' },
};
const TYPES: [string, string][] = [
  ['vat', 'Hoá đơn giá trị gia tăng'], ['sales', 'Hoá đơn bán hàng'], ['public_asset', 'Hoá đơn bán tài sản công'],
  ['reserve', 'Hoá đơn bán hàng dự trữ quốc gia'], ['other', 'Các loại hoá đơn khác'], ['voucher', 'Chứng từ được quản lý như hoá đơn'],
];
const ACTIONS: Record<Cert['action'], string> = { add: 'Thêm mới', extend: 'Gia hạn', stop: 'Ngừng sử dụng' };

/**
 * Tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử (mẫu 01/ĐKTĐ-HĐĐT): lập (điền sẵn), tải XML để ký / nộp qua cổng của cơ quan thuế hoặc
 * nhà cung cấp, ghi nhận đã gửi và kết quả; cảnh báo ký hiệu đang dùng chưa khớp hình thức / loại hoá đơn đã đăng ký.
 */
export function EInvoiceRegistrationScreen() {
  const [rows, setRows] = useState<Reg[]>([]);
  const [sel, setSel] = useState<Reg | null>(null);
  const [status, setStatus] = useState<Status | null>(null);
  const [loading, setLoading] = useState(false);
  const [editing, setEditing] = useState<{ id: number | null; form: Form } | null>(null);
  const [step, setStep] = useState<'submit' | 'accept' | 'reject' | null>(null);
  const canEdit = can('sys.admin');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const [list, st] = await Promise.all([get<Reg[]>('/einvoice/registrations'), get<Status>('/einvoice/registrations/status')]);
      setRows(list);
      setStatus(st);
      setSel((s) => list.find((r) => r.id === (selectId ?? s?.id)) ?? list[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, []);
  useEffect(() => {
    void load();
  }, [load]);

  async function create() {
    try {
      const d = await get<Form>('/einvoice/registrations/defaults');
      setEditing({ id: null, form: { ...d, reg_date: isoToday(), note: null } });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function act(fn: () => Promise<unknown>, ok: string) {
    try {
      await fn();
      toast(ok);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: Reg) {
    if (!(await confirmDialog('Xoá tờ khai nháp này?', { danger: true, okText: 'Xoá' }))) return;
    await act(() => del(`/einvoice/registrations/${r.id}`), 'Đã xoá.');
  }
  async function reopen(r: Reg) {
    if (!(await confirmDialog(r.status === 'sent' ? 'Đưa tờ khai về nháp (bỏ ngày gửi, mã giao dịch)?' : 'Bỏ kết quả của cơ quan thuế, đưa tờ khai về "Đã gửi"?', { okText: 'Mở lại' }))) return;
    await act(() => post(`/einvoice/registrations/${r.id}/reopen`), 'Đã mở lại.');
  }

  const columns = useMemo<Column<Reg>[]>(() => [
    { key: 'reg_date', title: 'Ngày lập', type: 'date', width: 92 },
    { key: 'kind', title: 'Loại tờ khai', width: 150, value: (r) => (r.kind === 'new' ? 'Đăng ký mới' : 'Thay đổi thông tin') },
    { key: 'status', title: 'Trạng thái', width: 130, value: (r) => STATUS[r.status].label, render: (r) => <span className={'badge ' + STATUS[r.status].cls}>{STATUS[r.status].label}</span> },
    { key: 'forms', title: 'Hình thức hoá đơn', width: 220, value: (r) => [r.with_code && 'Có mã', r.without_code && 'Không mã', r.cash_register && 'Máy tính tiền'].filter(Boolean).join(', ') },
    { key: 'invoice_types', title: 'Loại hoá đơn', width: 220, value: (r) => r.invoice_types.map((t) => TYPES.find((x) => x[0] === t)?.[1] ?? t).join(', ') },
    { key: 'certs', title: 'Chứng thư số', width: 90, align: 'right', value: (r) => r.certificates.length },
    { key: 'sent_date', title: 'Ngày gửi', type: 'date', width: 92 },
    { key: 'transaction_no', title: 'Mã giao dịch', width: 140 },
    { key: 'accepted_date', title: 'Ngày chấp nhận', type: 'date', width: 104 },
    { key: 'notice_no', title: 'Số thông báo', width: 130 },
    { key: 'note', title: 'Ghi chú', width: 260, value: (r) => r.reject_reason ?? (r.errors.length ? `Thiếu: ${r.errors.length} mục` : r.note ?? ''),
      cellClass: (r) => (r.reject_reason || r.errors.length ? 'text-err' : undefined) },
  ], []);

  const formOf = (r: Reg): Form => ({
    kind: r.kind, reg_date: r.reg_date.slice(0, 10), with_code: r.with_code, without_code: r.without_code, cash_register: r.cash_register,
    send_method: r.send_method, data_mode: r.data_mode, invoice_types: r.invoice_types, contact_name: r.contact_name, contact_address: r.contact_address,
    contact_email: r.contact_email, contact_phone: r.contact_phone, place: r.place, signer: r.signer, note: r.note,
    certificates: r.certificates.map((c) => ({ ...c, from: c.from?.slice(0, 10) ?? null, to: c.to?.slice(0, 10) ?? null })),
  });

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={create}><Plus size={15} /> Lập tờ khai</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && setEditing({ id: sel.id, form: formOf(sel) })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="btn" disabled={!sel} onClick={() => sel && download(`/einvoice/registrations/${sel.id}/xml`, `01_DKTD_HDDT_${sel.id}.xml`).catch((e) => toast(errorText(e), 'error'))}>
          <Download size={15} /> Tải XML
        </button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => setStep('submit')}><Send size={15} /> Ghi nhận đã gửi</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'sent'} onClick={() => setStep('accept')}><CheckCircle2 size={15} /> CQT chấp nhận</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'sent'} onClick={() => setStep('reject')}><XCircle size={15} /> Không chấp nhận</button>
        <button className="btn" disabled={!canEdit || !sel || sel.status === 'draft'} onClick={() => sel && reopen(sel)}><Undo2 size={15} /> Mở lại</button>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      {status && (
        <div className={'check-strip ' + (status.accepted && status.warnings.length === 0 ? 'ok' : 'warn')} style={{ margin: '8px 12px 0' }} data-testid="reg-status">
          {status.accepted
            ? <><CheckCircle2 size={14} /> Đã được chấp nhận sử dụng hoá đơn điện tử ngày {fmtDate(status.accepted.accepted_date)}{status.accepted.notice_no ? ` (thông báo ${status.accepted.notice_no})` : ''}.</>
            : <><AlertTriangle size={14} /> Chưa có tờ khai được cơ quan thuế chấp nhận{status.pending ? ` — ${status.pending} tờ khai đang chờ kết quả` : ''}.</>}
          {status.warnings.map((w, i) => <span key={i} style={{ flexBasis: '100%' }}>• {w}</span>)}
        </div>
      )}
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
          onOpen={(r) => canEdit && r.status === 'draft' && setEditing({ id: r.id, form: formOf(r) })}
          storageKey="einvoice-registrations" exportName="To khai 01-DKTD-HDDT" emptyText="Chưa lập tờ khai đăng ký sử dụng hoá đơn điện tử" />
      </div>
      <div className="split-bottom page-pad">
        {sel && sel.errors.length > 0 && (
          <div className="check-strip warn" data-testid="reg-errors"><AlertTriangle size={14} /> Cần bổ sung trước khi gửi:
            {sel.errors.map((e, i) => <span key={i} style={{ flexBasis: '100%' }}>• {e}</span>)}
          </div>
        )}
        {sel && sel.errors.length === 0 && sel.status === 'draft' && (
          <div className="check-strip ok"><CheckCircle2 size={14} /> Tờ khai đủ thông tin — tải XML, ký số và nộp qua cổng của cơ quan thuế hoặc nhà cung cấp, rồi bấm "Ghi nhận đã gửi".</div>
        )}
        {sel && (
          <table className="mini-table" style={{ marginTop: 8 }}>
            <thead><tr><th>#</th><th>Tổ chức cung cấp chứng thư số</th><th>Số sê-ri</th><th>Từ ngày</th><th>Đến ngày</th><th>Hình thức</th></tr></thead>
            <tbody>
              {sel.certificates.map((c, i) => (
                <tr key={i}><td>{i + 1}</td><td>{c.issuer}</td><td className="mono">{c.serial}</td><td>{fmtDate(c.from)}</td><td>{fmtDate(c.to)}</td><td>{ACTIONS[c.action]}</td></tr>
              ))}
              {sel.certificates.length === 0 && <tr><td colSpan={6} className="muted">Chưa khai chứng thư số.</td></tr>}
            </tbody>
          </table>
        )}
      </div>
      {editing && <RegDialog id={editing.id} initial={editing.form} onClose={() => setEditing(null)} onSaved={(id) => { setEditing(null); void load(id); }} />}
      {step && sel && (
        <StepDialog url={`/einvoice/registrations/${sel.id}`} step={step} what="tờ khai" acceptLabel="Số thông báo chấp nhận (01/TB-ĐKĐT)"
          onClose={() => setStep(null)} onDone={() => { setStep(null); void load(sel.id); }} />
      )}
    </div>
  );
}

function RegDialog({ id, initial, onClose, onSaved }: { id: number | null; initial: Form; onClose: () => void; onSaved: (id: number) => void }) {
  const [f, setF] = useState<Form>(initial);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const set = (p: Partial<Form>) => setF((x) => ({ ...x, ...p }));
  const setCert = (i: number, p: Partial<Cert>) => set({ certificates: f.certificates.map((c, k) => (k === i ? { ...c, ...p } : c)) });
  const toggleType = (t: string) => set({ invoice_types: f.invoice_types.includes(t) ? f.invoice_types.filter((x) => x !== t) : [...f.invoice_types, t] });

  async function save() {
    setBusy(true);
    setErr('');
    try {
      const body = { ...f, certificates: f.certificates.filter((c) => c.issuer || c.serial) };
      const r = id ? await put<{ id: number }>(`/einvoice/registrations/${id}`, body) : await post<{ id: number }>('/einvoice/registrations', body);
      toast('Đã lưu tờ khai.');
      onSaved(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  const txt = (k: keyof Form, label: string, span = '') => (
    <label className={'fld ' + span}><span>{label}</span>
      <input className="inp" value={(f[k] as string | null) ?? ''} onChange={(e) => set({ [k]: e.target.value || null } as Partial<Form>)} /></label>
  );
  return (
    <Dialog title={`${id ? 'Sửa' : 'Lập'} tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử (01/ĐKTĐ-HĐĐT)`} onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Lưu nháp được khi chưa đủ thông tin; kiểm tra đầy đủ khi ghi nhận đã gửi.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}><FilePlus2 size={14} /> Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Loại tờ khai</span>
          <select className="inp" value={f.kind} onChange={(e) => set({ kind: e.target.value as Form['kind'] })}>
            <option value="new">Đăng ký mới</option><option value="change">Thay đổi thông tin</option>
          </select></label>
        <label className="fld"><span>Ngày lập</span><DateInput value={f.reg_date} onChange={(v) => set({ reg_date: v ?? isoToday() })} /></label>
        {txt('place', 'Địa danh (nơi lập)')}
        {txt('contact_name', 'Người liên hệ')}
        {txt('contact_phone', 'Điện thoại liên hệ')}
        {txt('contact_email', 'Thư điện tử')}
        {txt('contact_address', 'Địa chỉ liên hệ', 'span2')}
        {txt('signer', 'Người ký (đại diện theo pháp luật)')}
      </div>
      <div className="form-grid" style={{ marginTop: 8 }}>
        <div className="fld"><span>Hình thức hoá đơn</span>
          <label className="fld-check"><input type="checkbox" checked={f.with_code} onChange={(e) => set({ with_code: e.target.checked })} /> Có mã của cơ quan thuế</label>
          <label className="fld-check"><input type="checkbox" checked={f.without_code} onChange={(e) => set({ without_code: e.target.checked })} /> Không có mã của cơ quan thuế</label>
          <label className="fld-check"><input type="checkbox" checked={f.cash_register} onChange={(e) => set({ cash_register: e.target.checked })} /> Có mã khởi tạo từ máy tính tiền</label>
        </div>
        <div className="fld"><span>Hoá đơn không mã — gửi dữ liệu</span>
          <select className="inp" disabled={!f.without_code} value={f.send_method ?? ''} onChange={(e) => set({ send_method: e.target.value || null })}>
            <option value="">—</option><option value="direct">Chuyển trực tiếp đến cơ quan thuế</option><option value="provider">Qua tổ chức cung cấp dịch vụ HĐĐT</option>
          </select>
          <select className="inp" style={{ marginTop: 6 }} disabled={!f.without_code} value={f.data_mode ?? ''} onChange={(e) => set({ data_mode: e.target.value || null })}>
            <option value="">—</option><option value="full">Chuyển đầy đủ nội dung từng hoá đơn</option><option value="summary">Chuyển theo bảng tổng hợp</option>
          </select>
        </div>
        <div className="fld"><span>Loại hoá đơn sử dụng</span>
          {TYPES.map(([k, label]) => (
            <label key={k} className="fld-check"><input type="checkbox" checked={f.invoice_types.includes(k)} onChange={() => toggleType(k)} /> {label}</label>
          ))}
        </div>
      </div>
      <table className="mini-table" style={{ marginTop: 10 }}>
        <thead><tr><th style={{ width: 30 }}>#</th><th>Tổ chức cung cấp chứng thư số</th><th style={{ width: 200 }}>Số sê-ri chứng thư</th><th style={{ width: 130 }}>Từ ngày</th>
          <th style={{ width: 130 }}>Đến ngày</th><th style={{ width: 130 }}>Hình thức</th><th style={{ width: 30 }} /></tr></thead>
        <tbody>
          {f.certificates.map((c, i) => (
            <tr key={i}>
              <td>{i + 1}</td>
              <td><input className="inp" value={c.issuer} onChange={(e) => setCert(i, { issuer: e.target.value })} /></td>
              <td><input className="inp mono" value={c.serial} onChange={(e) => setCert(i, { serial: e.target.value })} /></td>
              <td><DateInput value={c.from} onChange={(v) => setCert(i, { from: v })} /></td>
              <td><DateInput value={c.to} onChange={(v) => setCert(i, { to: v })} /></td>
              <td><select className="inp" value={c.action} onChange={(e) => setCert(i, { action: e.target.value as Cert['action'] })}>
                {Object.entries(ACTIONS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></td>
              <td><button className="icon-btn" onClick={() => set({ certificates: f.certificates.filter((_, k) => k !== i) })}><Trash2 size={13} /></button></td>
            </tr>
          ))}
        </tbody>
      </table>
      <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => set({ certificates: [...f.certificates, { issuer: '', serial: '', from: isoToday(), to: null, action: 'add' }] })}>
        <Plus size={13} /> Thêm chứng thư số
      </button>
      <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú</span>
        <input className="inp" value={f.note ?? ''} onChange={(e) => set({ note: e.target.value || null })} /></label>
    </Dialog>
  );
}

/** Ghi nhận đã gửi / kết quả của cơ quan thuế cho tờ khai, thông báo gửi cơ quan thuế (POST {url}/submit | accept | reject). */
export function StepDialog({ url, step, what, acceptLabel, onClose, onDone }: {
  url: string; step: 'submit' | 'accept' | 'reject'; what: string; acceptLabel: string; onClose: () => void; onDone: () => void;
}) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [ref, setRef] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const title = step === 'submit' ? `Ghi nhận đã gửi ${what}` : step === 'accept' ? `Cơ quan thuế chấp nhận / tiếp nhận ${what}` : `Cơ quan thuế không chấp nhận ${what}`;
  async function submit() {
    setBusy(true);
    setErr('');
    try {
      await post(`${url}/${step}`, step === 'reject' ? { date, reason: ref } : { date, reference: ref || null });
      toast('Đã ghi nhận.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={title} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={submit}>Ghi nhận</button></>}>
      <div className="form-grid two">
        {step !== 'reject' && <label className="fld"><span>{step === 'submit' ? 'Ngày gửi' : 'Ngày chấp nhận'}</span><DateInput value={date} onChange={setDate} /></label>}
        <label className={'fld' + (step === 'reject' ? ' span2' : '')}>
          <span>{step === 'submit' ? 'Mã giao dịch điện tử' : step === 'accept' ? acceptLabel : 'Lý do không chấp nhận'}</span>
          <input className="inp" value={ref} onChange={(e) => setRef(e.target.value)} /></label>
      </div>
    </Dialog>
  );
}
