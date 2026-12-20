import { useEffect, useState } from 'react';
import { Mail } from 'lucide-react';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';
import { MailTemplateDialog } from '../reports/MailTemplateDialog';

type Draft = { to: string | null; subject: string; html: string; emailed_at: string | null; emailed_to: string | null; attachment: string };

/** Gửi đơn mua cho nhà cung cấp, báo giá / đơn đặt hàng cho khách: xem trước thư, kèm PDF của đơn. */
export function OrderMailDialog({ id, no, onClose, onSent }: { id: number; no: string; onClose: () => void; onSent: () => void }) {
  const [d, setD] = useState<Draft | null>(null);
  const [to, setTo] = useState('');
  const [message, setMessage] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [tpl, setTpl] = useState(false);
  useEffect(() => {
    if (tpl) return;
    get<Draft>(`/orders/${id}/email`).then((x) => { setD(x); setTo((v) => v || (x.to ?? '')); }, (e) => setErr(errorText(e)));
  }, [id, tpl]);
  async function send() {
    if (!to.trim()) return setErr('Nhập địa chỉ email nhận.');
    setBusy(true);
    setErr('');
    try {
      const r = await post<{ to: string }>(`/orders/${id}/email`, { to: to.trim(), message: message.trim() || null });
      toast(`Đã gửi ${no} tới ${r.to}.`);
      onSent();
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  if (tpl) return <MailTemplateDialog kind="order" onClose={() => setTpl(false)} />;
  return (
    <Dialog title={`Gửi thư ${no}`} onClose={onClose} width="min(860px, calc(96vw / var(--z, 1)))"
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{d?.emailed_at ? `Đã gửi lần gần nhất ${fmtDateTime(d.emailed_at)} tới ${d.emailed_to}.` : ''}</span>}
        <button className="btn" onClick={() => setTpl(true)}>Mẫu thư…</button>
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !d} onClick={send}><Mail size={15} /> {d?.emailed_at ? 'Gửi lại' : 'Gửi'}</button>
      </>}>
      <label className="fld"><span>Gửi tới *</span><input className="inp" type="email" value={to} maxLength={200} onChange={(e) => setTo(e.target.value)} placeholder="email người nhận" /></label>
      <label className="fld" style={{ marginTop: 8 }}><span>Lời nhắn thêm (hiện ở đầu thư)</span>
        <textarea className="inp" rows={2} maxLength={2000} value={message} onChange={(e) => setMessage(e.target.value)} /></label>
      {d && (
        <>
          <div className="muted small" style={{ margin: '8px 0' }}>Tiêu đề: <b>{d.subject}</b> · đính kèm {d.attachment}</div>
          <iframe title="Nội dung thư" className="mail-preview" sandbox="" srcDoc={d.html} style={{ width: '100%', minHeight: 300 }} />
        </>
      )}
    </Dialog>
  );
}
