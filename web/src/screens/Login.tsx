import { useState } from 'react';
import { LogIn } from 'lucide-react';
import { LOGOUT_REASON_KEY, errorText, post } from '../lib/api';
import { setSession, type Company, type User } from '../lib/session';
import { AppCredit, SupportLinks } from '../components/AppFooter';
import { useSupport } from '../lib/support';

type LoginResult = { token: string; expires: string; user: User; companies: Company[] };

export function Login() {
  const support = useSupport();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [err, setErr] = useState('');
  // Lý do phiên trước kết thúc (bị thu hồi, đăng nhập nơi khác, không thao tác…) — hiện một lần.
  const [notice] = useState(() => {
    const m = sessionStorage.getItem(LOGOUT_REASON_KEY);
    sessionStorage.removeItem(LOGOUT_REASON_KEY);
    return m;
  });
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setErr('');
    try {
      const r = await post<LoginResult>('/auth/login', { username, password });
      const lastCompany = Number(localStorage.getItem('erp.lastCompany'));
      const companyId = r.companies.find((c) => c.id === lastCompany)?.id ?? r.companies[0]?.id ?? null;
      setSession({ ...r, companyId });
    } catch (ex) {
      setErr(errorText(ex));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login">
      <div className="login-side">
        <div className="brand brand-lg">
          <span className="brand-mark">S</span>
          <span className="brand-text">Scarlet Sails <b>ERP</b></span>
        </div>
        <h1>Kế toán – tài chính doanh nghiệp</h1>
        <p>Chứng từ thu chi, ngân hàng, công nợ, sổ sách và báo cáo tài chính trên một hệ thống, nhiều đơn vị.</p>
        <div className="login-foot"><SupportLinks info={support} className="login-foot-item" showNote /><AppCredit /></div>
      </div>
      <form className="login-card" onSubmit={submit}>
        <h2>Đăng nhập</h2>
        {notice && <div className="check-strip warn" data-testid="login-notice">{notice}</div>}
        <label className="fld">
          <span>Tên đăng nhập</span>
          <input className="inp" autoFocus autoComplete="username" value={username} onChange={(e) => setUsername(e.target.value)} />
        </label>
        <label className="fld">
          <span>Mật khẩu</span>
          <input className="inp" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} />
        </label>
        {err && <div className="form-error">{err}</div>}
        <button className="btn btn-primary btn-block" disabled={busy || !username || !password}>
          <LogIn size={16} /> {busy ? 'Đang đăng nhập…' : 'Đăng nhập'}
        </button>
      </form>
    </div>
  );
}
