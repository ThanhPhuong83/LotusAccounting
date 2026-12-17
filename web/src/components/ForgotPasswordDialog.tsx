import { useEffect, useRef, useState } from 'react';
import { KeyRound, Mail, Phone, X } from 'lucide-react';
import type { SupportInfo } from '../lib/support';

export function ForgotPasswordDialog({ username, support, onClose }: {
  username: string;
  support: SupportInfo | null;
  onClose: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [account, setAccount] = useState(username);
  const email = support?.support_email;

  useEffect(() => { dialog.current?.showModal(); }, []);

  function contactSupport(e: React.FormEvent<HTMLFormElement>) {
    e.preventDefault();
    if (!email || !account.trim()) return;
    const recipient = encodeURIComponent(email).replace('%40', '@');
    const subject = encodeURIComponent('Yêu cầu đặt lại mật khẩu ERP');
    const body = encodeURIComponent(`Chào bộ phận hỗ trợ,\r\n\r\nVui lòng hỗ trợ đặt lại mật khẩu ERP cho tài khoản ${account.trim()}.\r\n\r\nCảm ơn.`);
    window.location.href = `mailto:${recipient}?subject=${subject}&body=${body}`;
  }

  return (
    <dialog ref={dialog} className="dlg login-recovery" aria-labelledby="login-recovery-title" onClose={onClose}>
      <header className="dlg-head">
        <h2 className="dlg-title" id="login-recovery-title"><KeyRound size={18} aria-hidden="true" /> Quên mật khẩu</h2>
        <button type="button" className="icon-btn" aria-label="Đóng" onClick={() => dialog.current?.close()}><X size={18} /></button>
      </header>
      <form onSubmit={contactSupport}>
        <div className="dlg-body login-recovery-body">
          <p>Liên hệ quản trị viên của đơn vị để được đặt lại mật khẩu ERP.</p>
          {email && (
            <label className="fld">
              <span>Tên đăng nhập hoặc email</span>
              <input className="inp" autoFocus autoComplete="username" required maxLength={254}
                value={account} onChange={(e) => setAccount(e.target.value)} />
            </label>
          )}
          {support?.hotline && (
            <a className="login-recovery-contact" href={`tel:${support.hotline_dial ?? support.hotline}`}>
              <Phone size={15} /> Hotline {support.hotline}
            </a>
          )}
        </div>
        {email && (
          <footer className="dlg-foot">
            <button className="btn btn-primary" disabled={!account.trim()}><Mail size={16} /> Soạn email hỗ trợ</button>
          </footer>
        )}
      </form>
    </dialog>
  );
}
