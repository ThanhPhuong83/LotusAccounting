import { useState } from 'react';
import { ArrowLeft, LogIn, ShieldCheck } from 'lucide-react';
import { ApiError, LOGOUT_REASON_KEY, errorText, post } from '../lib/api';
import { setSession, type Company, type User } from '../lib/session';
import { AppCredit, SupportLinks } from '../components/AppFooter';
import { useSupport } from '../lib/support';

type LoginResult = { token: string; expires: string; user: User; companies: Company[]; device_token?: string | null; recovery_codes?: string[] | null };
/** Mật khẩu đúng nhưng phải qua lớp 2 (182). */
type MfaChallenge = {
  challenge: string; methods: string[]; can_enroll: boolean; must_enroll: boolean; email_masked: string | null; trusted_days: number;
};
type Enroll = { secret: string; otpauth_uri: string; qr: string };

const METHOD_LABEL: Record<string, string> = { totp: 'Ứng dụng xác thực', email: 'Mã qua email', recovery: 'Mã khôi phục', enroll: 'Cài ứng dụng xác thực' };
/** Mã thiết bị tin cậy theo tài khoản (máy chủ chỉ giữ băm). */
const deviceKey = (u: string) => `erp.mfaDevice.${u.trim().toLowerCase()}`;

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
  const [mfa, setMfa] = useState<MfaChallenge | null>(null);
  const [method, setMethod] = useState('');
  const [code, setCode] = useState('');
  const [trust, setTrust] = useState(false);
  const [info, setInfo] = useState('');
  const [enroll, setEnroll] = useState<Enroll | null>(null);
  const [done, setDone] = useState<LoginResult | null>(null);   // vừa cài ứng dụng: hiện mã khôi phục trước khi vào

  function enter(r: LoginResult) {
    if (r.device_token) localStorage.setItem(deviceKey(username), r.device_token);
    const lastCompany = Number(localStorage.getItem('erp.lastCompany'));
    const companyId = r.companies.find((c) => c.id === lastCompany)?.id ?? r.companies[0]?.id ?? null;
    const { token, expires, user, companies } = r;
    setSession({ token, expires, user, companies, companyId });
  }

  function back(msg = '') {
    setMfa(null);
    setEnroll(null);
    setCode('');
    setInfo('');
    setErr(msg);
  }

  async function run(fn: () => Promise<void>) {
    setBusy(true);
    setErr('');
    try {
      await fn();
    } catch (ex) {
      // 410: thử thách hết hạn / sai quá số lần → quay lại bước mật khẩu.
      if (ex instanceof ApiError && (ex.status === 410 || ex.status === 423)) back(ex.message);
      else setErr(errorText(ex));
    } finally {
      setBusy(false);
    }
  }

  function submit(e: React.FormEvent) {
    e.preventDefault();
    void run(async () => {
      const r = await post<LoginResult | { mfa: MfaChallenge }>('/auth/login', {
        username, password, device_token: localStorage.getItem(deviceKey(username)),
      });
      if ('mfa' in r) {
        setMfa(r.mfa);
        setCode('');
        setInfo('');
        setTrust(false);
        const m = r.mfa.methods.includes('totp') ? 'totp' : r.mfa.methods.includes('email') ? 'email' : 'enroll';
        await choose(m, r.mfa);
      } else enter(r);
    });
  }

  async function choose(m: string, c: MfaChallenge | null = mfa) {
    setMethod(m);
    setCode('');
    setInfo('');
    if (m === 'enroll' && c && !enroll) setEnroll(await post<Enroll>('/auth/mfa/enroll', { challenge: c.challenge }));
  }

  function sendEmail() {
    void run(async () => {
      const r = await post<{ message: string }>('/auth/mfa/send-email', { challenge: mfa!.challenge });
      setInfo(r.message);
    });
  }

  function verify(e: React.FormEvent) {
    e.preventDefault();
    void run(async () => {
      const r = await post<LoginResult>('/auth/mfa/verify', { challenge: mfa!.challenge, method, code, trust_device: trust });
      if (r.recovery_codes?.length) setDone(r);
      else enter(r);
    });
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
      {done ? (
        <div className="login-card" data-testid="mfa-recovery">
          <h2><ShieldCheck size={20} /> Đã bật xác thực 2 lớp</h2>
          <div className="check-strip warn">
            Lưu 10 mã khôi phục dưới đây ở nơi an toàn (in ra hoặc lưu trình quản lý mật khẩu). Mỗi mã dùng một lần khi mất điện thoại. Mã chỉ hiện lần này.
          </div>
          <div className="mfa-codes">{done.recovery_codes!.map((c) => <code key={c}>{c}</code>)}</div>
          <button type="button" className="btn btn-primary btn-block" onClick={() => enter(done)} data-testid="mfa-recovery-ok">
            Tôi đã lưu mã — vào phần mềm
          </button>
        </div>
      ) : mfa ? (
        <form className="login-card" onSubmit={verify} data-testid="mfa-step">
          <h2><ShieldCheck size={20} /> Xác thực 2 lớp</h2>
          {mfa.must_enroll && method === 'enroll' && (
            <div className="check-strip warn">Tài khoản phải bật xác thực 2 lớp. Cài ứng dụng xác thực trên điện thoại rồi quét mã QR.</div>
          )}
          {(mfa.methods.length + (mfa.can_enroll ? 1 : 0)) > 1 && (
            <div className="panel-tabs mfa-methods">
              {[...mfa.methods, ...(mfa.can_enroll ? ['enroll'] : [])].map((m) => (
                <button type="button" key={m} className={'tab' + (method === m ? ' on' : '')} onClick={() => void run(() => choose(m))} data-testid={`mfa-m-${m}`}>
                  {METHOD_LABEL[m]}
                </button>
              ))}
            </div>
          )}
          {method === 'totp' && <p className="muted">Nhập mã 6 số đang hiện trong ứng dụng xác thực (Google Authenticator, Microsoft Authenticator…).</p>}
          {method === 'recovery' && <p className="muted">Nhập một trong các mã khôi phục đã lưu khi bật xác thực 2 lớp (dạng xxxxx-xxxxx). Mỗi mã dùng một lần.</p>}
          {method === 'email' && (
            <div className="mfa-email">
              <p className="muted">Gửi mã 6 số tới email {mfa.email_masked}.</p>
              <button type="button" className="btn" onClick={sendEmail} disabled={busy} data-testid="mfa-send-email">Gửi mã</button>
              {info && <div className="check-strip ok" data-testid="mfa-info">{info}</div>}
            </div>
          )}
          {method === 'enroll' && enroll && (
            <div className="mfa-enroll" data-testid="mfa-enroll">
              <img src={enroll.qr} alt="Mã QR cài ứng dụng xác thực" width={180} height={180} />
              <p className="muted">Không quét được: nhập khoá <code>{enroll.secret}</code> (loại theo thời gian). Sau đó nhập mã 6 số ứng dụng hiện.</p>
            </div>
          )}
          <label className="fld">
            <span>{method === 'recovery' ? 'Mã khôi phục' : 'Mã xác minh'}</span>
            <input className="inp" autoFocus autoComplete="one-time-code" inputMode={method === 'recovery' ? 'text' : 'numeric'}
              value={code} onChange={(e) => setCode(e.target.value)} data-testid="mfa-code" />
          </label>
          {mfa.trusted_days > 0 && (
            <label className="fld-check">
              <input type="checkbox" checked={trust} onChange={(e) => setTrust(e.target.checked)} data-testid="mfa-trust" />
              <span>Tin cậy thiết bị này {mfa.trusted_days} ngày (không hỏi mã lại trên trình duyệt này)</span>
            </label>
          )}
          {err && <div className="form-error">{err}</div>}
          <button className="btn btn-primary btn-block" disabled={busy || code.trim().length < 6} data-testid="mfa-verify">
            {busy ? 'Đang kiểm tra…' : 'Xác minh'}
          </button>
          <button type="button" className="btn btn-block" onClick={() => back()}><ArrowLeft size={16} /> Quay lại</button>
        </form>
      ) : (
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
      )}
    </div>
  );
}
