import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, Pencil, Plus, RefreshCw, Send, Trash2, Undo2, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { StepDialog } from './EInvoiceRegistrationScreen';
import { EINV_STATUS } from './EInvoiceScreens';

type Nature = 'cancel' | 'adjust' | 'replace' | 'explain';
type Line = {
  einvoice_id: number; nature: Nature; reason: string; template_code: string; serial: string; invoice_no: number; issue_date: string;
  einvoice_status: string; voucher_no: string; customer: string | null; total: number;
};
type Notice = {
  id: number; kind: 1 | 2; notice_date: string; place: string | null; tax_notice_no: string | null; tax_notice_date: string | null;
  status: 'draft' | 'sent' | 'accepted' | 'rejected'; sent_date: string | null; transaction_no: string | null; result_date: string | null;
  result_no: string | null; reject_reason: string | null; note: string | null; invoices: string; lines: Line[]; errors: string[];
};
type Candidate = {
  id: number; template_code: string; serial: string; invoice_no: number; issue_date: string; status: string; voucher_no: string;
  customer: string | null; total: number; notices: string | null;
};
type Form = { kind: 1 | 2; notice_date: string; place: string | null; tax_notice_no: string | null; tax_notice_date: string | null; note: string | null; lines: Line[] };
/** Lập thông báo từ màn Hoá đơn điện tử: hoá đơn đã chọn. */
export type ErrorNoticePrefill = { einvoice_ids: number[] };

export const NATURES: Record<Nature, string> = { cancel: 'Huỷ', adjust: 'Điều chỉnh', replace: 'Thay thế', explain: 'Giải trình' };
const STATUS: Record<Notice['status'], { label: string; cls: string }> = {
  draft: { label: 'Nháp', cls: 'badge-info' }, sent: { label: 'Đã gửi CQT', cls: 'badge-warn' },
  accepted: { label: 'CQT đã tiếp nhận', cls: 'badge-ok' }, rejected: { label: 'Không tiếp nhận', cls: 'badge-err' },
};
const SCREEN = 'sales/einvoice-error-notices';

/**
 * Thông báo hoá đơn điện tử có sai sót (mẫu 04/SS-HĐĐT): chọn hoá đơn đã cấp số, tính chất (huỷ / điều chỉnh / thay thế / giải trình) và lý do;
 * tải XML để ký, nộp; ghi nhận đã gửi và kết quả tiếp nhận của cơ quan thuế.
 */
export function EInvoiceErrorNoticeScreen() {
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<Notice[]>([]);
  const [sel, setSel] = useState<Notice | null>(null);
  const [loading, setLoading] = useState(false);
  const [drill] = useState(() => takeDrill<{ prefill?: ErrorNoticePrefill }>(SCREEN));
  const [editing, setEditing] = useState<{ id: number | null; form: Form; pick?: number[] } | null>(
    drill?.prefill ? { id: null, form: emptyForm(), pick: drill.prefill.einvoice_ids } : null);
  const [step, setStep] = useState<'submit' | 'accept' | 'reject' | null>(null);
  const canEdit = can('einvoice.issue');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const list = await get<Notice[]>('/einvoice/error-notices', { from, to });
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

  async function act(fn: () => Promise<unknown>, ok: string) {
    try {
      await fn();
      toast(ok);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: Notice) {
    if (!(await confirmDialog('Xoá thông báo nháp này?', { danger: true, okText: 'Xoá' }))) return;
    await act(() => del(`/einvoice/error-notices/${r.id}`), 'Đã xoá.');
  }
  async function reopen(r: Notice) {
    if (!(await confirmDialog(r.status === 'sent' ? 'Đưa thông báo về nháp?' : 'Bỏ kết quả của cơ quan thuế, đưa thông báo về "Đã gửi"?', { okText: 'Mở lại' }))) return;
    await act(() => post(`/einvoice/error-notices/${r.id}/reopen`), 'Đã mở lại.');
  }
  const formOf = (r: Notice): Form => ({
    kind: r.kind, notice_date: r.notice_date.slice(0, 10), place: r.place, tax_notice_no: r.tax_notice_no, tax_notice_date: r.tax_notice_date?.slice(0, 10) ?? null,
    note: r.note, lines: r.lines,
  });

  const columns = useMemo<Column<Notice>[]>(() => [
    { key: 'notice_date', title: 'Ngày lập', type: 'date', width: 92 },
    { key: 'kind', title: 'Loại', width: 190, value: (r) => (r.kind === 1 ? 'Người bán tự phát hiện' : `Theo TB của CQT ${r.tax_notice_no ?? ''}`) },
    { key: 'status', title: 'Trạng thái', width: 130, value: (r) => STATUS[r.status].label, render: (r) => <span className={'badge ' + STATUS[r.status].cls}>{STATUS[r.status].label}</span> },
    { key: 'invoices', title: 'Hoá đơn (ký hiệu/số)', width: 260 },
    { key: 'natures', title: 'Tính chất', width: 160, value: (r) => [...new Set(r.lines.map((l) => NATURES[l.nature]))].join(', ') },
    { key: 'sent_date', title: 'Ngày gửi', type: 'date', width: 92 },
    { key: 'transaction_no', title: 'Mã giao dịch', width: 130 },
    { key: 'result_date', title: 'Ngày kết quả', type: 'date', width: 96 },
    { key: 'result_no', title: 'Số TB tiếp nhận', width: 130 },
    { key: 'note', title: 'Ghi chú', width: 240, value: (r) => r.reject_reason ?? (r.errors.length ? `Thiếu: ${r.errors.length} mục` : r.note ?? ''),
      cellClass: (r) => (r.reject_reason || r.errors.length ? 'text-err' : undefined) },
  ], []);
  const lineCols = useMemo<Column<Line>[]>(() => [
    { key: 'serial', title: 'Ký hiệu', width: 90, value: (l) => l.template_code + l.serial },
    { key: 'invoice_no', title: 'Số HĐ', width: 70, align: 'right' },
    { key: 'issue_date', title: 'Ngày HĐ', type: 'date', width: 90 },
    { key: 'customer', title: 'Khách hàng', width: 220 },
    { key: 'total', title: 'Tổng thanh toán', type: 'money', width: 120 },
    { key: 'einvoice_status', title: 'Trạng thái HĐ', width: 120, value: (l) => EINV_STATUS[l.einvoice_status]?.label ?? l.einvoice_status },
    { key: 'nature', title: 'Tính chất', width: 100, value: (l) => NATURES[l.nature] },
    { key: 'reason', title: 'Lý do', width: 320 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing({ id: null, form: emptyForm() })}><Plus size={15} /> Lập thông báo</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && setEditing({ id: sel.id, form: formOf(sel) })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="btn" disabled={!sel} onClick={() => sel && download(`/einvoice/error-notices/${sel.id}/xml`, `04_SS_HDDT_${sel.id}.xml`).catch((e) => toast(errorText(e), 'error'))}>
          <Download size={15} /> Tải XML
        </button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => setStep('submit')}><Send size={15} /> Ghi nhận đã gửi</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'sent'} onClick={() => setStep('accept')}><CheckCircle2 size={15} /> CQT tiếp nhận</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'sent'} onClick={() => setStep('reject')}><XCircle size={15} /> Không tiếp nhận</button>
        <button className="btn" disabled={!canEdit || !sel || sel.status === 'draft'} onClick={() => sel && reopen(sel)}><Undo2 size={15} /> Mở lại</button>
        <span className="toolbar-sep" />
        <label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
        <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
          onOpen={(r) => canEdit && r.status === 'draft' && setEditing({ id: r.id, form: formOf(r) })}
          storageKey="einvoice-error-notices" exportName="Thong bao 04-SS-HDDT" emptyText="Chưa có thông báo hoá đơn có sai sót trong khoảng ngày" />
      </div>
      <div className="split-bottom">
        {sel && sel.errors.length > 0 && (
          <div className="check-strip warn" style={{ margin: 8 }} data-testid="notice-errors"><AlertTriangle size={14} /> Cần bổ sung trước khi gửi:
            {sel.errors.map((e, i) => <span key={i} style={{ flexBasis: '100%' }}>• {e}</span>)}
          </div>
        )}
        <DataGrid rows={sel?.lines ?? []} columns={lineCols} rowKey={(l) => l.einvoice_id} storageKey="einvoice-error-notice-lines"
          exportName="Thong bao 04-SS - hoa don" emptyText={sel ? 'Thông báo chưa có hoá đơn' : 'Chọn một thông báo'} />
      </div>
      {editing && <NoticeDialog id={editing.id} initial={editing.form} pick={editing.pick} onClose={() => setEditing(null)}
        onSaved={(id) => { setEditing(null); void load(id); }} />}
      {step && sel && (
        <StepDialog url={`/einvoice/error-notices/${sel.id}`} step={step} what="thông báo sai sót" acceptLabel="Số thông báo tiếp nhận (01/TB-SSĐT)"
          onClose={() => setStep(null)} onDone={() => { setStep(null); void load(sel.id); }} />
      )}
    </div>
  );
}

function emptyForm(): Form {
  return { kind: 1, notice_date: isoToday(), place: null, tax_notice_no: null, tax_notice_date: null, note: null, lines: [] };
}

function NoticeDialog({ id, initial, pick, onClose, onSaved }: { id: number | null; initial: Form; pick?: number[]; onClose: () => void; onSaved: (id: number) => void }) {
  const [f, setF] = useState<Form>(initial);
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [cands, setCands] = useState<Candidate[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const set = (p: Partial<Form>) => setF((x) => ({ ...x, ...p }));
  const toLine = (c: Candidate): Line => ({
    einvoice_id: c.id, nature: 'explain', reason: '', template_code: c.template_code, serial: c.serial, invoice_no: c.invoice_no, issue_date: c.issue_date,
    einvoice_status: c.status, voucher_no: c.voucher_no, customer: c.customer, total: c.total,
  });

  useEffect(() => {
    if (!from || !to) return;
    get<Candidate[]>('/einvoice/error-notices/candidates', { from, to }).then((list) => {
      setCands(list);
      // Lập từ màn Hoá đơn điện tử: đưa sẵn các hoá đơn đã chọn (huỷ nếu hoá đơn đã huỷ, còn lại giải trình).
      if (pick?.length) setF((x) => (x.lines.length ? x : { ...x, lines: list.filter((c) => pick.includes(c.id)).map((c) => ({ ...toLine(c), nature: c.status === 'cancelled' ? 'cancel' : 'explain' })) }));
    }, (e) => setErr(errorText(e)));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [from, to]);

  const chosen = new Set(f.lines.map((l) => l.einvoice_id));
  const toggle = (c: Candidate) => set({ lines: chosen.has(c.id) ? f.lines.filter((l) => l.einvoice_id !== c.id) : [...f.lines, toLine(c)] });
  const setLine = (i: number, p: Partial<Line>) => set({ lines: f.lines.map((l, k) => (k === i ? { ...l, ...p } : l)) });

  async function save() {
    setBusy(true);
    setErr('');
    try {
      const body = { ...f, lines: f.lines.map((l) => ({ einvoice_id: l.einvoice_id, nature: l.nature, reason: l.reason })) };
      const r = id ? await put<{ id: number }>(`/einvoice/error-notices/${id}`, body) : await post<{ id: number }>('/einvoice/error-notices', body);
      toast('Đã lưu thông báo.');
      onSaved(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`${id ? 'Sửa' : 'Lập'} thông báo hoá đơn điện tử có sai sót (04/SS-HĐĐT)`} onClose={onClose} width={1000}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Hoá đơn có sai sót: lập hoá đơn điều chỉnh / thay thế ở màn Hoá đơn điện tử và thông báo tại đây khi quy định yêu cầu.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Loại thông báo</span>
          <select className="inp" value={f.kind} onChange={(e) => set({ kind: Number(e.target.value) as 1 | 2 })}>
            <option value={1}>1 — Người bán tự phát hiện sai sót</option><option value={2}>2 — Theo thông báo rà soát của cơ quan thuế</option>
          </select></label>
        <label className="fld"><span>Ngày lập</span><DateInput value={f.notice_date} onChange={(v) => set({ notice_date: v ?? isoToday() })} /></label>
        <label className="fld"><span>Địa danh</span><input className="inp" value={f.place ?? ''} onChange={(e) => set({ place: e.target.value || null })} /></label>
        {f.kind === 2 && <>
          <label className="fld"><span>Số thông báo của CQT</span><input className="inp" value={f.tax_notice_no ?? ''} onChange={(e) => set({ tax_notice_no: e.target.value || null })} /></label>
          <label className="fld"><span>Ngày thông báo của CQT</span><DateInput value={f.tax_notice_date} onChange={(v) => set({ tax_notice_date: v })} /></label>
        </>}
      </div>
      <div className="panel-title" style={{ marginTop: 10 }}>Hoá đơn trên thông báo ({f.lines.length})</div>
      <table className="mini-table">
        <thead><tr><th>Ký hiệu / số</th><th>Ngày HĐ</th><th>Khách hàng</th><th className="num">Tổng thanh toán</th><th style={{ width: 130 }}>Tính chất</th><th>Lý do</th><th style={{ width: 30 }} /></tr></thead>
        <tbody>
          {f.lines.map((l, i) => (
            <tr key={l.einvoice_id}>
              <td className="mono">{l.template_code}{l.serial} / {l.invoice_no}</td><td>{fmtDate(l.issue_date)}</td><td>{l.customer}</td><td className="num">{fmtMoney(l.total)}</td>
              <td><select className="inp" value={l.nature} onChange={(e) => setLine(i, { nature: e.target.value as Nature })}>
                {Object.entries(NATURES).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></td>
              <td><input className="inp" value={l.reason} maxLength={500} placeholder="VD: Sai địa chỉ người mua" onChange={(e) => setLine(i, { reason: e.target.value })} /></td>
              <td><button className="icon-btn" onClick={() => set({ lines: f.lines.filter((_, k) => k !== i) })}><Trash2 size={13} /></button></td>
            </tr>
          ))}
          {f.lines.length === 0 && <tr><td colSpan={7} className="muted">Tích chọn hoá đơn ở bảng dưới.</td></tr>}
        </tbody>
      </table>
      <div className="panel-title" style={{ marginTop: 10, display: 'flex', gap: 10, alignItems: 'center' }}>
        Hoá đơn đã cấp số <label className="tb-field">từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label>
      </div>
      <div style={{ maxHeight: 240, overflow: 'auto' }}>
        <table className="mini-table" data-testid="notice-candidates">
          <thead><tr><th style={{ width: 30 }} /><th>Ký hiệu / số</th><th>Ngày HĐ</th><th>Chứng từ</th><th>Khách hàng</th><th className="num">Tổng thanh toán</th><th>Trạng thái</th><th>Đã có thông báo</th></tr></thead>
          <tbody>
            {cands.map((c) => (
              <tr key={c.id}>
                <td><input type="checkbox" checked={chosen.has(c.id)} onChange={() => toggle(c)} /></td>
                <td className="mono">{c.template_code}{c.serial} / {c.invoice_no}</td><td>{fmtDate(c.issue_date)}</td><td>{c.voucher_no}</td><td>{c.customer}</td>
                <td className="num">{fmtMoney(c.total)}</td><td>{EINV_STATUS[c.status]?.label ?? c.status}</td><td>{c.notices ? `#${c.notices}` : ''}</td>
              </tr>
            ))}
            {cands.length === 0 && <tr><td colSpan={8} className="muted">Không có hoá đơn đã cấp số trong khoảng ngày.</td></tr>}
          </tbody>
        </table>
      </div>
      <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú</span><input className="inp" value={f.note ?? ''} onChange={(e) => set({ note: e.target.value || null })} /></label>
    </Dialog>
  );
}
