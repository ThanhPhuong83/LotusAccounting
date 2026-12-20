import { useCallback, useEffect, useMemo, useState } from 'react';
import { Eye, FilePlus2, Mail, Plus, Printer, RotateCcw, Trash2, X } from 'lucide-react';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, openPdf, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, isoToday } from '../../lib/format';
import { MailTemplateDialog } from '../reports/MailTemplateDialog';

type State = 'quoted' | 'declined' | 'overdue' | 'waiting';
type Asked = {
  partner_id: number; partner_code: string; partner_name: string; emailed_to: string | null; reply_by: string; payment_terms: string | null; sent_at: string;
  sent_by_name: string | null; declined_at: string | null; decline_note: string | null; state: State; quotes: string | null;
};
type Data = { problem: string | null; delivery_date: string | null; rows: Asked[]; suggested: { partner_id: number; partner_code: string; partner_name: string; email: string | null }[] };
type Partner = { id: number; code: string; name: string; email?: string | null; is_supplier: boolean; is_active: boolean };
type To = { id: number; email: string };

const STATE: Record<State, [string, string]> = {
  quoted: ['Đã báo giá', 'badge-ok'], declined: ['Từ chối', 'badge-muted'], overdue: ['Quá hạn trả lời', 'badge-err'], waiting: ['Chưa trả lời', 'badge-warn'],
};

/**
 * Hỏi giá nhà cung cấp theo đề nghị mua (260): gửi một lần cho nhiều nơi, mỗi nơi một thư riêng kèm PDF (không có giá dự kiến); theo dõi ai đã trả lời,
 * mở báo giá điền sẵn khi nhận được giá. onQuote: lập báo giá NCC cho nhà cung cấp đó.
 */
export function QuoteRequestDialog({ requestId, requestNo, canEdit, onClose, onChanged, onQuote }: {
  requestId: number; requestNo: string; canEdit: boolean; onClose: () => void; onChanged: () => void; onQuote: (partnerId: number) => void;
}) {
  const base = `/purchase-requests/${requestId}/quote-requests`;
  const [d, setD] = useState<Data | null>(null);
  const [partners, setPartners] = useState<Partner[]>([]);
  const [to, setTo] = useState<To[]>([]);
  const [replyBy, setReplyBy] = useState<string | null>(null);
  const [terms, setTerms] = useState('');
  const [message, setMessage] = useState('');
  const [pv, setPv] = useState<{ name: string; subject: string; html: string } | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [tpl, setTpl] = useState(false);

  const load = useCallback(() => get<Data>(base).then(setD, (e) => setErr(errorText(e))), [base]);
  useEffect(() => { void load(); get<Partner[]>('/partners').then(setPartners, () => undefined); }, [load]);
  const nameOf = (id: number) => partners.find((p) => p.id === id)?.name ?? d?.rows.find((r) => r.partner_id === id)?.partner_name ?? '';
  const options = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_supplier && p.is_active && !to.some((x) => x.id === p.id)).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners, to]);
  const add = (id: number, email?: string | null) => setTo((l) => (l.some((x) => x.id === id) ? l : [...l, { id, email: email ?? partners.find((p) => p.id === id)?.email ?? '' }]));
  const pdf = (id: number, by: string | null, t: string | null) => (by
    ? openPdf(`${base}/${id}/pdf?${new URLSearchParams({ replyBy: by.slice(0, 10), ...(t ? { paymentTerms: t } : {}) })}`, `Yeu_cau_bao_gia_${requestNo}.pdf`).catch((e) => toast(errorText(e), 'error'))
    : setErr('Nhập hạn trả lời trước khi xem bản PDF.'));
  const body = (list: To[]) => ({ reply_by: replyBy, payment_terms: terms.trim() || null, message: message.trim() || null, suppliers: list.map((x) => ({ partner_id: x.id, email: x.email.trim() || null })) });

  async function preview(x: To) {
    setErr('');
    try {
      setPv({ name: nameOf(x.id), ...(await post<{ subject: string; html: string }>(`${base}/preview`, body([x]))) });
    } catch (e) { setErr(errorText(e)); }
  }
  async function send() {
    setErr('');
    if (to.length === 0) return setErr('Chọn nhà cung cấp.');
    if (!replyBy) return setErr('Nhập hạn trả lời báo giá.');
    const mails = to.filter((x) => x.email.trim());
    const hand = to.filter((x) => !x.email.trim());
    if (!(await confirmDialog(<>
      {mails.length > 0 && <>Gửi thư yêu cầu báo giá tới <b>{mails.length}</b> nhà cung cấp, trả lời trước {fmtDate(replyBy)}? </>}
      {hand.length > 0 && <><b>{hand.map((x) => nameOf(x.id)).join(', ')}</b> không có email: phần mềm chỉ ghi nhận đã hỏi giá, bạn tự đưa bản in hoặc gửi kênh khác.</>}
    </>, { title: 'Gửi yêu cầu báo giá', okText: mails.length ? 'Gửi' : 'Ghi nhận' }))) return;
    setBusy(true);
    try {
      const r = await post<{ partner_id: number; partner_name: string; ok: boolean; error: string | null }[]>(base, body(to));
      const bad = r.filter((x) => !x.ok);
      setTo((l) => l.filter((x) => bad.some((b) => b.partner_id === x.id)));
      setPv(null);
      if (bad.length) setErr(`Chưa gửi được ${bad.length} nơi: ${bad.map((x) => `${x.partner_name} (${x.error})`).join('; ')}`);
      if (r.length > bad.length) { toast(`Đã gửi yêu cầu báo giá cho ${r.length - bad.length} nhà cung cấp.`); onChanged(); }
      await load();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  async function decline(r: Asked) {
    if (!r.declined_at && !(await confirmDialog(<>Ghi nhận <b>{r.partner_name}</b> từ chối báo giá? Việc cần làm sẽ không nhắc nhà cung cấp này nữa.</>, { okText: 'Ghi từ chối' }))) return;
    try {
      await put(`${base}/${r.partner_id}`, { declined: !r.declined_at, note: null });
      await load();
    } catch (e) { setErr(errorText(e)); }
  }

  if (tpl) return <MailTemplateDialog kind="quote-request" onClose={() => setTpl(false)} />;
  const rows = d?.rows ?? [];
  const suggested = (d?.suggested ?? []).filter((s) => !to.some((x) => x.id === s.partner_id));
  const canSend = canEdit && !!d && !d.problem;
  return (
    <Dialog title={`Hỏi giá nhà cung cấp — đề nghị ${requestNo}`} onClose={onClose} width="min(1080px, calc(96vw / var(--z, 1)))"
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Mỗi nhà cung cấp nhận một thư riêng kèm PDF, không thấy giá dự kiến và tên nơi khác.</span>}
        <button className="btn" onClick={() => setTpl(true)}>Mẫu thư…</button>
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !canSend || to.length === 0} onClick={send}><Mail size={15} /> {busy ? 'Đang gửi…' : 'Gửi yêu cầu'}</button>
      </>}>
      {d?.problem && <div className="notice" style={{ marginBottom: 8 }}>{d.problem}</div>}
      {rows.length > 0 && (
        <table className="plain-table" data-testid="asked" style={{ marginBottom: 12 }}>
          <thead><tr><th>Nhà cung cấp</th><th>Gửi lúc</th><th>Tới</th><th>Trả lời trước</th><th>Tình trạng</th><th style={{ width: 250 }} /></tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.partner_id}>
                <td>{r.partner_code} – {r.partner_name}</td>
                <td title={r.sent_by_name ?? ''}>{fmtDateTime(r.sent_at)}</td>
                <td>{r.emailed_to ?? <span className="muted">Bản in / kênh khác</span>}</td>
                <td>{fmtDate(r.reply_by)}</td>
                <td><span className={'badge ' + STATE[r.state][1]}>{STATE[r.state][0]}</span>{r.quotes && <span className="muted small"> {r.quotes}</span>}</td>
                <td>
                  {canEdit && <button className="btn btn-sm" onClick={() => onQuote(r.partner_id)} title="Mở báo giá nhà cung cấp điền sẵn mặt hàng, chỉ cần nhập giá"><FilePlus2 size={13} /> Nhập giá</button>}{' '}
                  {canEdit && r.state !== 'quoted' && <button className="btn btn-sm" onClick={() => decline(r)}>{r.declined_at ? <><RotateCcw size={13} /> Bỏ từ chối</> : <><X size={13} /> Từ chối</>}</button>}{' '}
                  {canSend && <button className="icon-btn" title="Gửi lại (hạn trả lời, điều khoản mới)" onClick={() => { add(r.partner_id, r.emailed_to); setTerms((v) => v || (r.payment_terms ?? '')); }}><Mail size={15} /></button>}
                  {canSend && <button className="icon-btn" title="Xem, in bản PDF" onClick={() => pdf(r.partner_id, r.reply_by, r.payment_terms)}><Printer size={15} /></button>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canSend && (
        <>
          <div className="form-grid">
            <label className="fld"><span>Thêm nhà cung cấp</span><Combo value={null} options={options} dropdownWidth={380} placeholder="Chọn nhà cung cấp" onChange={(v) => v && add(Number(v))} /></label>
            <label className="fld"><span>Hạn trả lời *</span><DateInput value={replyBy} onChange={setReplyBy} /></label>
            <label className="fld"><span>Điều khoản thanh toán</span><input className="inp" maxLength={500} value={terms} onChange={(e) => setTerms(e.target.value)} placeholder="vd chuyển khoản sau 30 ngày" /></label>
          </div>
          {suggested.length > 0 && (
            <div className="muted small" style={{ margin: '8px 0' }}>Từng bán các mặt hàng này:{' '}
              {suggested.map((s) => <button key={s.partner_id} type="button" className="btn btn-sm" style={{ marginRight: 4 }} onClick={() => add(s.partner_id, s.email)}><Plus size={12} /> {s.partner_name}</button>)}
            </div>
          )}
          {to.length > 0 && (
            <table className="plain-table" data-testid="to" style={{ marginTop: 8 }}>
              <thead><tr><th>Nhà cung cấp</th><th style={{ width: 320 }}>Email nhận (để trống nếu tự đưa bản in)</th><th style={{ width: 210 }} /></tr></thead>
              <tbody>
                {to.map((x) => (
                  <tr key={x.id}>
                    <td>{nameOf(x.id)}</td>
                    <td><input className="inp" type="email" maxLength={200} value={x.email} aria-label={`Email ${nameOf(x.id)}`} onChange={(e) => setTo((l) => l.map((y) => (y.id === x.id ? { ...y, email: e.target.value } : y)))} /></td>
                    <td>
                      <button className="btn btn-sm" onClick={() => preview(x)}><Eye size={13} /> Xem thư</button>{' '}
                      <button className="btn btn-sm" onClick={() => pdf(x.id, replyBy, terms.trim() || null)}><Printer size={13} /> PDF</button>{' '}
                      <button className="icon-btn" title="Bỏ" onClick={() => setTo((l) => l.filter((y) => y.id !== x.id))}><Trash2 size={15} /></button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <label className="fld" style={{ marginTop: 8 }}><span>Lời nhắn thêm (hiện ở đầu thư, mọi nơi nhận giống nhau)</span>
            <textarea className="inp" rows={2} maxLength={2000} value={message} onChange={(e) => setMessage(e.target.value)} /></label>
          {replyBy && replyBy < isoToday()! && <div className="text-err small">Hạn trả lời không trước hôm nay.</div>}
          {pv && (
            <>
              <div className="muted small" style={{ margin: '8px 0' }}>Thư gửi {pv.name}. Tiêu đề: <b>{pv.subject}</b></div>
              <iframe title="Nội dung thư" className="mail-preview" sandbox="" srcDoc={pv.html} style={{ width: '100%', minHeight: 280 }} />
            </>
          )}
        </>
      )}
    </Dialog>
  );
}
