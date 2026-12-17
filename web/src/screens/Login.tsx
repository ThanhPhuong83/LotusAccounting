import { useEffect, useState } from 'react';
import { ArrowLeft, Building2, Eye, EyeOff, Fingerprint, KeyRound, LockKeyhole, LogIn, ShieldCheck, UserRound } from 'lucide-react';
import { ApiError, LOGOUT_REASON_KEY, errorText, get, post } from '../lib/api';
import { setSession, type Company, type User } from '../lib/session';
import { AppCredit, SupportLinks } from '../components/AppFooter';
import { ForgotPasswordDialog } from '../components/ForgotPasswordDialog';
import { LoginFactory } from '../components/LoginFactory';
import { useSupport } from '../lib/support';
import type { PasswordPolicy } from '../lib/password';
import { NewPasswordFields } from '../components/NewPasswordFields';
import { getPasskey, passkeyError, passkeySupported, type GetOptions } from '../lib/webauthn';
import brandLogo from '../assets/canh-buom-do-mark.png';
import '@fontsource/be-vietnam-pro/latin-800.css';
import '@fontsource/be-vietnam-pro/vietnamese-800.css';
import '../styles/login.css';

type LoginResult = { token: string; expires: string; user: User; companies: Company[]; device_token?: string | null; recovery_codes?: string[] | null };
/** Mật khẩu đúng nhưng phải qua lớp 2 (182). */
type MfaChallenge = {
  challenge: string; methods: string[]; can_enroll: boolean; must_enroll: boolean; email_masked: string | null; trusted_days: number;
};
type Enroll = { secret: string; otpauth_uri: string; qr: string };
/** Đã xác thực đủ nhưng phải đặt mật khẩu mới trước khi vào (184 — quản trị đặt / yêu cầu đổi). */
type PwChange = { challenge: string; reason: string; rules: string; policy: PasswordPolicy; recovery_codes?: string[] | null };
type Step = LoginResult | { mfa: MfaChallenge } | { password_change: PwChange };

const METHOD_LABEL: Record<string, string> = { totp: 'Ứng dụng xác thực', email: 'Mã qua email', recovery: 'Mã khôi phục', enroll: 'Cài ứng dụng xác thực' };
/** Mã thiết bị tin cậy theo tài khoản (máy chủ chỉ giữ băm). */
const deviceKey = (u: string) => `erp.mfaDevice.${u.trim().toLowerCase()}`;
type SsoButton = { id: number; kind: string; name: string };

/** Mã dùng một lần khi quay về từ nhà cung cấp SSO (190): #/sso?ticket=… — đọc rồi xoá khỏi địa chỉ trang. */
function takeSsoTicket() {
  const m = /^#\/sso\?(?:.*&)?ticket=([^&]+)/.exec(window.location.hash);
  if (!window.location.hash.startsWith('#/sso')) return null;
  window.history.replaceState(null, '', window.location.pathname + window.location.search);
  return m ? decodeURIComponent(m[1]) : '';
}

export function Login() {
  const support = useSupport();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [forgotPassword, setForgotPassword] = useState(false);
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
  const [pwc, setPwc] = useState<PwChange | null>(null);
  const [newPw, setNewPw] = useState('');
  const [newPw2, setNewPw2] = useState('');
  const [sso, setSso] = useState<SsoButton[]>([]);
  const [ssoBusy, setSsoBusy] = useState(false);
  const [passkey, setPasskey] = useState(false);

  useEffect(() => {
    get<SsoButton[]>('/auth/sso/providers').then(setSso).catch(() => setSso([]));
    if (passkeySupported()) get<{ enabled: boolean }>('/auth/passkey/config').then((c) => setPasskey(c.enabled)).catch(() => setPasskey(false));
    const ticket = takeSsoTicket();
    if (ticket === null) return;
    if (!ticket) return setErr('Đăng nhập SSO không thành công. Hãy thử lại.');
    setSsoBusy(true);
    post<LoginResult>('/auth/sso/complete', { ticket })
      .then(enter)
      .catch((ex) => setErr(errorText(ex)))
      .finally(() => setSsoBusy(false));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  function enter(r: LoginResult) {
    sessionStorage.removeItem('erp.pwBannerHidden');   // nhắc mật khẩu hiện lại sau mỗi lần đăng nhập
    if (r.device_token) localStorage.setItem(deviceKey(r.user?.username ?? username), r.device_token);
    const lastCompany = Number(localStorage.getItem('erp.lastCompany'));
    const companyId = r.companies.find((c) => c.id === lastCompany)?.id ?? r.companies[0]?.id ?? null;
    const { token, expires, user, companies } = r;
    setSession({ token, expires, user, companies, companyId });
  }

  function back(msg = '') {
    setMfa(null);
    setPwc(null);
    setNewPw('');
    setNewPw2('');
    setEnroll(null);
    setCode('');
    setInfo('');
    setErr(msg);
    setShowPassword(false);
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

  /** Bước sau khi đã xác thực bước 1 (mật khẩu / LDAP / passkey): đổi mật khẩu, lớp 2 hoặc vào. */
  async function next(r: Step) {
    if ('password_change' in r) startPwChange(r.password_change);
      else if ('mfa' in r) {
        setMfa(r.mfa);
        setCode('');
        setInfo('');
        setTrust(false);
        const m = r.mfa.methods.includes('totp') ? 'totp' : r.mfa.methods.includes('email') ? 'email' : 'enroll';
        await choose(m, r.mfa);
      } else enter(r);
  }

  function submit(e: React.FormEvent) {
    e.preventDefault();
    setShowPassword(false);
    void run(async () => {
      await next(await post<Step>('/auth/login', {
        username, password, device_token: localStorage.getItem(deviceKey(username)),
      }));
    });
  }

  /** Đăng nhập bằng passkey (216): không cần tên / mật khẩu — trình duyệt hỏi chọn passkey + vân tay / khuôn mặt / PIN. */
  function loginPasskey() {
    void run(async () => {
      const o = await post<{ public_key: GetOptions }>('/auth/passkey/options');
      let cred;
      try { cred = await getPasskey(o.public_key); } catch (ex) { throw new Error(passkeyError(ex)); }
      await next(await post<Step>('/auth/passkey/login', cred));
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
      const r = await post<Step>('/auth/mfa/verify', { challenge: mfa!.challenge, method, code, trust_device: trust });
      if ('password_change' in r) startPwChange(r.password_change);
      else if ('token' in r && r.recovery_codes?.length) setDone(r);
      else if ('token' in r) enter(r);
    });
  }

  function startPwChange(c: PwChange) {
    setMfa(null);
    setEnroll(null);
    setPwc(c);
    setNewPw('');
    setNewPw2('');
    setErr('');
  }

  function completePwChange(e?: React.FormEvent) {
    e?.preventDefault();
    if (newPw !== newPw2) return setErr('Mật khẩu nhập lại không khớp.');
    void run(async () => {
      const r = await post<LoginResult>('/auth/password-change/complete', { challenge: pwc!.challenge, new_password: newPw });
      // Vừa cài ứng dụng xác thực ở bước trước: hiện mã khôi phục trước khi vào.
      if (pwc!.recovery_codes?.length) setDone({ ...r, recovery_codes: pwc!.recovery_codes });
      else enter(r);
    });
  }

  return (
    <div className="login">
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
      ) : pwc ? (
        <form className="login-card" onSubmit={completePwChange} data-testid="pw-change-step">
          <h2><KeyRound size={20} /> Đặt mật khẩu mới</h2>
          <div className="check-strip warn">Tài khoản phải đổi mật khẩu trước khi vào phần mềm (mật khẩu do quản trị đặt hoặc quản trị yêu cầu đổi).</div>
          <NewPasswordFields policy={pwc.policy} rules={pwc.rules} value={newPw} again={newPw2} onChange={setNewPw} onAgain={setNewPw2} autoFocus />
          {err && <div className="form-error">{err}</div>}
          <button className="btn btn-primary btn-block" disabled={busy || !newPw || !newPw2} data-testid="pw-change-save">
            {busy ? 'Đang lưu…' : 'Đổi mật khẩu và vào phần mềm'}
          </button>
          <button type="button" className="btn btn-block" onClick={() => back()}><ArrowLeft size={16} /> Quay lại</button>
        </form>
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
      <form className="login-card login-account-card" onSubmit={submit} aria-labelledby="login-heading">
        <div className="login-card-heading">
          <span className="login-card-icon"><LogIn size={24} aria-hidden="true" /></span>
          <h2 id="login-heading">Đăng nhập</h2>
          <p>Sử dụng tài khoản Scarlet Sails ERP để tiếp tục.</p>
        </div>
        {notice && <div className="check-strip warn" data-testid="login-notice">{notice}</div>}
        <div className="fld login-account-field">
          <label htmlFor="login-username">Tên đăng nhập</label>
          <div className="login-input">
            <UserRound className="login-input-icon" size={17} aria-hidden="true" />
            <input className="inp" id="login-username" name="username" autoFocus autoComplete="username" autoCapitalize="none" spellCheck={false}
              value={username} onChange={(e) => setUsername(e.target.value)} />
          </div>
        </div>
        <div className="fld login-account-field">
          <label htmlFor="login-password">Mật khẩu</label>
          <div className="login-input">
            <LockKeyhole className="login-input-icon" size={17} aria-hidden="true" />
            <input className="inp" id="login-password" name="password" type={showPassword ? 'text' : 'password'}
              autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} />
            <button type="button" className="login-password-visibility" aria-controls="login-password"
              aria-label={showPassword ? 'Ẩn mật khẩu' : 'Hiện mật khẩu'} onClick={() => setShowPassword((visible) => !visible)}>
              {showPassword ? <EyeOff size={17} aria-hidden="true" /> : <Eye size={17} aria-hidden="true" />}
            </button>
          </div>
        </div>
        <button type="button" className="login-forgot" aria-haspopup="dialog" onClick={() => setForgotPassword(true)}>Quên mật khẩu?</button>
        {err && <div className="form-error" role="alert">{err}</div>}
        <button className="btn btn-primary btn-block" disabled={busy || ssoBusy || !username || !password}>
          <LogIn size={16} /> {busy ? 'Đang đăng nhập…' : 'Đăng nhập'}
        </button>
        {ssoBusy && <div className="check-strip ok" data-testid="sso-busy">Đang hoàn tất đăng nhập một lần (SSO)…</div>}
        {(sso.length > 0 || passkey) && (
          <div className="login-sso" data-testid="sso-buttons">
            <div className="login-sep"><span>hoặc</span></div>
            {passkey && (
              <button type="button" className="btn btn-block" disabled={busy || ssoBusy} onClick={loginPasskey} data-testid="login-passkey">
                <Fingerprint size={16} /> Đăng nhập bằng passkey
              </button>
            )}
            {sso.map((p) => (
              <a key={p.id} className="btn btn-block" href={`/api/auth/sso/${p.id}/start`} data-testid={`sso-${p.id}`}>
                <Building2 size={16} /> Đăng nhập bằng {p.name}
              </a>
            ))}
          </div>
        )}
      </form>
      )}
      <header className="brand login-brand">
        <img className="login-brand-logo" src={brandLogo} alt="" width={52} height={52} />
        <span className="brand-text">Scarlet Sails <b>ERP</b></span>
      </header>
      <LoginFactory />
      <footer className="login-foot"><AppCredit /><SupportLinks info={support} className="login-foot-item" showNote /></footer>
      {forgotPassword && <ForgotPasswordDialog username={username} support={support} onClose={() => setForgotPassword(false)} />}
    </div>
  );
}
