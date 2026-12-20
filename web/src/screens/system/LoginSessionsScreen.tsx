import { useCallback, useEffect, useMemo, useState } from 'react';
import { LockOpen, LogOut, RefreshCw, Save } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, isoToday } from '../../lib/format';
import { PasswordAdminPanel } from './PasswordPolicyScreens';
import { MfaAdminPanel } from './MfaScreens';
import { IpAccessPanel } from './IpAccessScreens';
import { LdapPanel } from './LdapScreens';
import { SsoPanel } from './SsoScreens';
import { PasskeyAdminPanel } from './PasskeyScreens';
import { ScrapeGuardPanel } from './ScrapeGuardScreens';

type Sess = {
  id: number; user_id: number; username: string; full_name: string | null; method: string; login_at: string; last_seen_at: string; expires_at: string;
  ended_at: string | null; active: boolean; online: boolean; end_reason: string | null; end_label: string | null; revoked_by_name: string | null;
  ip: string | null; user_agent: string | null; current: boolean;
};
type Failure = { id: number; at: string; username: string; user_id: number | null; full_name: string | null; reason: string; reason_label: string; ip: string | null; user_agent: string | null };
type Locked = { id: number; username: string; full_name: string; failed_count: number; locked_at: string; locked_until: string | null };
type Policy = {
  single_session: boolean; session_hours: number; idle_minutes: number; max_failed: number; lock_minutes: number; history_days: number;
  new_device_alert: boolean; device_alert_company_id: number | null;
};
type Tab = 'active' | 'history' | 'failures' | 'locked' | 'mfa' | 'password' | 'ip' | 'ldap' | 'sso' | 'passkey' | 'scrape' | 'policy';

const METHODS: Record<string, string> = {
  password: 'Mật khẩu', 'mfa-totp': 'Mật khẩu + ứng dụng xác thực', 'mfa-email': 'Mật khẩu + mã email', 'mfa-recovery': 'Mật khẩu + mã khôi phục',
  'mfa-enroll': 'Mật khẩu + cài ứng dụng xác thực', 'trusted-device': 'Mật khẩu + thiết bị tin cậy',
  ldap: 'Tài khoản công ty (LDAP)', 'ldap-mfa-totp': 'LDAP + ứng dụng xác thực', 'ldap-mfa-email': 'LDAP + mã email', 'ldap-mfa-recovery': 'LDAP + mã khôi phục',
  'ldap-mfa-enroll': 'LDAP + cài ứng dụng xác thực', 'ldap-trusted-device': 'LDAP + thiết bị tin cậy', sso: 'Đăng nhập một lần (SSO)',
  passkey: 'Passkey', 'passkey-mfa-totp': 'Passkey + ứng dụng xác thực', 'passkey-mfa-email': 'Passkey + mã email', 'passkey-mfa-recovery': 'Passkey + mã khôi phục',
  'passkey-mfa-enroll': 'Passkey + cài ứng dụng xác thực', 'passkey-trusted-device': 'Passkey + thiết bị tin cậy',
};

/** Tên trình duyệt / hệ điều hành rút gọn từ User-Agent (chỉ để hiển thị; bản đầy đủ ở chú thích). */
export function deviceOf(ua: string | null) {
  if (!ua) return '';
  const browser = /Edg\//.test(ua) ? 'Edge' : /OPR\//.test(ua) ? 'Opera' : /Chrome\//.test(ua) ? 'Chrome' : /Firefox\//.test(ua) ? 'Firefox'
    : /Safari\//.test(ua) ? 'Safari' : /python|curl|node|okhttp/i.test(ua) ? 'Ứng dụng / script' : 'Khác';
  const os = /Windows/.test(ua) ? 'Windows' : /Android/.test(ua) ? 'Android' : /iPhone|iPad/.test(ua) ? 'iOS' : /Mac OS X/.test(ua) ? 'macOS'
    : /Linux/.test(ua) ? 'Linux' : '';
  return os ? `${browser} · ${os}` : browser;
}

function sessionColumns(withUser: boolean): Column<Sess>[] {
  return [
    ...(withUser ? [
      { key: 'username', title: 'Tên đăng nhập', width: 130 },
      { key: 'full_name', title: 'Họ tên', width: 170 },
    ] as Column<Sess>[] : []),
    { key: 'state', title: 'Trạng thái', width: 150,
      value: (r) => (r.active ? (r.online ? 'Đang online' : 'Còn hiệu lực') : r.end_label ?? ''),
      render: (r) => (r.active
        ? <span className={'badge ' + (r.online ? 'badge-ok' : 'badge-info')}>{r.online ? 'Đang online' : 'Còn hiệu lực'}{r.current ? ' (phiên này)' : ''}</span>
        : <span className="muted">{r.end_label}</span>) },
    { key: 'login_at', title: 'Đăng nhập lúc', width: 140, value: (r) => fmtDateTime(r.login_at) },
    { key: 'last_seen_at', title: 'Thao tác gần nhất', width: 140, value: (r) => fmtDateTime(r.last_seen_at) },
    { key: 'ended_at', title: 'Kết thúc lúc', width: 140, value: (r) => fmtDateTime(r.ended_at) },
    { key: 'expires_at', title: 'Hết hạn lúc', width: 140, value: (r) => fmtDateTime(r.expires_at) },
    { key: 'method', title: 'Cách đăng nhập', width: 190, value: (r) => METHODS[r.method] ?? r.method },
    { key: 'ip', title: 'Địa chỉ IP', width: 130 },
    { key: 'device', title: 'Thiết bị', width: 150, value: (r) => deviceOf(r.user_agent), render: (r) => <span title={r.user_agent ?? ''}>{deviceOf(r.user_agent)}</span> },
    { key: 'revoked_by_name', title: 'Người kết thúc', width: 120 },
  ];
}

/**
 * Phiên đăng nhập (181): phiên đang hoạt động (thu hồi một phiên / mọi phiên của tài khoản), lịch sử đăng nhập, đăng nhập sai, tài khoản bị khoá do
 * đăng nhập sai (mở khoá), xác thực 2 lớp (182), chính sách phiên.
 */
export function LoginSessionsScreen() {
  const [tab, setTab] = useState<Tab>('active');
  const [from, setFrom] = useState<string | null>(isoToday().slice(0, 8) + '01');
  const [to, setTo] = useState<string | null>(isoToday());
  const [sessions, setSessions] = useState<Sess[]>([]);
  const [failures, setFailures] = useState<Failure[]>([]);
  const [locked, setLocked] = useState<Locked[]>([]);
  const [sel, setSel] = useState<Sess | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    if (tab === 'policy' || tab === 'mfa' || tab === 'password' || tab === 'ip' || tab === 'ldap' || tab === 'sso' || tab === 'passkey' || tab === 'scrape') return;
    setLoading(true);
    try {
      if (tab === 'active') setSessions(await get<Sess[]>('/admin/login-security/sessions'));
      else if (tab === 'history') setSessions(await get<Sess[]>('/admin/login-security/history', { from, to }));
      else if (tab === 'failures') setFailures(await get<Failure[]>('/admin/login-security/failures', { from, to }));
      else setLocked(await get<Locked[]>('/admin/login-security/locked'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [tab, from, to]);
  useEffect(() => {
    setSel(null);
    void load();
  }, [load]);

  async function revoke(r: Sess) {
    if (!(await confirmDialog(`Kết thúc phiên đăng nhập của ${r.username} (${deviceOf(r.user_agent)}, ${r.ip ?? ''})? Người dùng phải đăng nhập lại.`, { danger: true, okText: 'Kết thúc phiên' }))) return;
    try {
      await post(`/admin/login-security/sessions/${r.id}/revoke`);
      toast('Đã kết thúc phiên.');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function revokeUser(r: Sess) {
    if (!(await confirmDialog(`Kết thúc mọi phiên đăng nhập của ${r.username}?`, { danger: true, okText: 'Kết thúc mọi phiên' }))) return;
    try {
      const x = await post<{ revoked: number }>(`/admin/login-security/users/${r.user_id}/revoke`);
      toast(`Đã kết thúc ${x.revoked} phiên.`);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function unlock(r: Locked) {
    if (!(await confirmDialog(`Mở khoá đăng nhập cho ${r.username}?`, { okText: 'Mở khoá' }))) return;
    try {
      await post(`/admin/login-security/users/${r.id}/unlock`);
      toast('Đã mở khoá.');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const sessCols = useMemo(() => sessionColumns(true), []);
  const failCols = useMemo<Column<Failure>[]>(() => [
    { key: 'at', title: 'Thời điểm', width: 140, value: (r) => fmtDateTime(r.at) },
    { key: 'username', title: 'Tên đăng nhập nhập vào', width: 160 },
    { key: 'full_name', title: 'Họ tên', width: 170 },
    { key: 'reason_label', title: 'Lý do', width: 260, cellClass: (r) => (r.reason === 'locked' ? 'text-err' : undefined) },
    { key: 'ip', title: 'Địa chỉ IP', width: 130 },
    { key: 'device', title: 'Thiết bị', width: 150, value: (r) => deviceOf(r.user_agent), render: (r) => <span title={r.user_agent ?? ''}>{deviceOf(r.user_agent)}</span> },
  ], []);
  const lockCols = useMemo<Column<Locked>[]>(() => [
    { key: 'username', title: 'Tên đăng nhập', width: 140 },
    { key: 'full_name', title: 'Họ tên', width: 200 },
    { key: 'failed_count', title: 'Số lần sai liên tiếp', width: 130, align: 'right' },
    { key: 'locked_at', title: 'Khoá lúc', width: 140, value: (r) => fmtDateTime(r.locked_at) },
    { key: 'locked_until', title: 'Tự mở khoá lúc', width: 160, value: (r) => (r.locked_until ? fmtDateTime(r.locked_until) : 'Chờ quản trị mở khoá') },
    { key: 'act', title: '', width: 110, render: (r) => <button className="btn btn-sm" onClick={() => unlock(r)}><LockOpen size={13} /> Mở khoá</button> },
  ], []); // eslint-disable-line react-hooks/exhaustive-deps

  const dated = tab === 'history' || tab === 'failures';
  return (
    <div className="split">
      <div className="panel-title panel-tabs">
        {([['active', 'Đang hoạt động'], ['history', 'Lịch sử đăng nhập'], ['failures', 'Đăng nhập sai'], ['locked', 'Tài khoản bị khoá'], ['mfa', 'Xác thực 2 lớp'], ['password', 'Mật khẩu'], ['ip', 'Giới hạn IP'], ['ldap', 'LDAP / AD'], ['sso', 'SSO'], ['passkey', 'Passkey'], ['scrape', 'Chống quét dữ liệu'], ['policy', 'Chính sách phiên']] as [Tab, string][]).map(([k, label]) => (
          <button key={k} data-testid={`ls-tab-${k}`} className={'tab' + (tab === k ? ' on' : '')} onClick={() => setTab(k)}>{label}</button>
        ))}
      </div>
      {tab !== 'policy' && tab !== 'mfa' && tab !== 'password' && tab !== 'ip' && tab !== 'ldap' && tab !== 'sso' && tab !== 'passkey' && tab !== 'scrape' && (
        <div className="toolbar">
          {dated && <>
            <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
              <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
          </>}
          {(tab === 'active' || tab === 'history') && <>
            <button className="btn" data-testid="ls-revoke" disabled={!sel?.active} onClick={() => sel && revoke(sel)}><LogOut size={15} /> Kết thúc phiên</button>
            <button className="btn" disabled={!sel} onClick={() => sel && revokeUser(sel)}><LogOut size={15} /> Kết thúc mọi phiên của tài khoản</button>
          </>}
          <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
          {tab === 'active' && <span className="muted small">{sessions.filter((s) => s.online).length} đang online / {sessions.length} phiên còn hiệu lực — online = có thao tác trong 3 phút.</span>}
        </div>
      )}
      <div className="grow" style={{ minHeight: 0, display: 'flex', flexDirection: 'column' }}>
        {(tab === 'active' || tab === 'history') && (
          <DataGrid rows={sessions} columns={sessCols} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
            storageKey={`login-sessions-${tab}`} exportName={tab === 'active' ? 'Phien dang nhap' : `Lich su dang nhap ${from ?? ''} ${to ?? ''}`}
            emptyText={tab === 'active' ? 'Không có phiên đăng nhập nào còn hiệu lực' : 'Không có lần đăng nhập nào trong khoảng ngày'} />
        )}
        {tab === 'failures' && (
          <DataGrid rows={failures} columns={failCols} rowKey={(r) => r.id} loading={loading} storageKey="login-failures"
            exportName={`Dang nhap sai ${from ?? ''} ${to ?? ''}`} emptyText="Không có lần đăng nhập sai trong khoảng ngày" />
        )}
        {tab === 'locked' && (
          <DataGrid rows={locked} columns={lockCols} rowKey={(r) => r.id} loading={loading} storageKey="login-locked"
            exportName="Tai khoan bi khoa" emptyText="Không có tài khoản nào đang bị khoá do đăng nhập sai" />
        )}
        {tab === 'policy' && <PolicyForm />}
        {tab === 'mfa' && <MfaAdminPanel />}
        {tab === 'password' && <PasswordAdminPanel />}
        {tab === 'ip' && <IpAccessPanel />}
        {tab === 'ldap' && <LdapPanel />}
        {tab === 'sso' && <SsoPanel />}
        {tab === 'passkey' && <PasskeyAdminPanel />}
        {tab === 'scrape' && <ScrapeGuardPanel />}
      </div>
    </div>
  );
}

function PolicyForm() {
  const [p, setP] = useState<Policy | null>(null);
  const [busy, setBusy] = useState(false);
  const [companies, setCompanies] = useState<{ id: number; code: string; name: string }[]>([]);
  useEffect(() => {
    get<Policy>('/admin/login-security/policy').then(setP).catch((e) => toast(errorText(e), 'error'));
    get<{ id: number; code: string; name: string }[]>('/companies').then(setCompanies).catch(() => undefined);
  }, []);
  if (!p) return null;
  const set = (x: Partial<Policy>) => setP({ ...p, ...x });
  const num = (k: keyof Policy, label: string, help: string) => (
    <label className="fld"><span>{label}</span>
      <input className="inp" type="number" data-testid={`lp-${k}`} value={Number(p[k])} onChange={(e) => set({ [k]: Number(e.target.value) } as Partial<Policy>)} />
      <span className="muted small">{help}</span></label>
  );
  async function save() {
    setBusy(true);
    try {
      await put('/admin/login-security/policy', p);
      toast('Đã lưu chính sách đăng nhập.');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="page-pad" style={{ maxWidth: 900 }} data-testid="lp-form">
      <label className="fld-check"><input type="checkbox" data-testid="lp-single" checked={p.single_session} onChange={(e) => set({ single_session: e.target.checked })} />
        Mỗi tài khoản chỉ một phiên — đăng nhập ở nơi mới thì phiên cũ kết thúc</label>
      <div className="form-grid" style={{ marginTop: 10 }}>
        {num('session_hours', 'Thời hạn tối đa một phiên (giờ)', '1–720. Hết thời hạn phải đăng nhập lại.')}
        {num('idle_minutes', 'Tự kết thúc khi không thao tác (phút)', '0 = không giới hạn; tối thiểu 5 phút.')}
        {num('max_failed', 'Khoá tài khoản sau số lần sai liên tiếp', '3–20.')}
        {num('lock_minutes', 'Thời gian khoá (phút)', '0 = khoá đến khi quản trị mở khoá; tối đa 10080 (7 ngày).')}
        {num('history_days', 'Giữ lịch sử phiên / đăng nhập sai (ngày)', '30–3650.')}
      </div>
      <label className="fld-check" style={{ marginTop: 12 }}><input type="checkbox" data-testid="lp-device-alert" checked={p.new_device_alert}
        onChange={(e) => set({ new_device_alert: e.target.checked })} />
        Gửi email cho người dùng khi tài khoản đăng nhập từ thiết bị / trình duyệt mới</label>
      {p.new_device_alert && (
        <label className="fld" style={{ maxWidth: 420, marginTop: 6 }}><span>Gửi bằng cấu hình thư của đơn vị</span>
          <select className="inp" data-testid="lp-device-company" value={p.device_alert_company_id ?? ''}
            onChange={(e) => set({ device_alert_company_id: e.target.value ? Number(e.target.value) : null })}>
            <option value="">— Chọn đơn vị —</option>
            {companies.map((c) => <option key={c.id} value={c.id}>{c.code} — {c.name}</option>)}
          </select>
          <span className="muted small">Thư gửi tới email của tài khoản; tài khoản chưa có email thì không gửi. Lần đầu tài khoản đăng nhập chỉ ghi nhận thiết bị, không báo.
            Thiết bị không dùng quá thời gian giữ lịch sử sẽ được coi là mới.</span></label>
      )}
      <div className="muted small" style={{ marginTop: 8 }}>
        Khoá tài khoản, quản trị đặt lại mật khẩu → kết thúc mọi phiên của tài khoản (đặt lại mật khẩu đồng thời mở khoá đăng nhập sai). Người dùng tự đổi mật khẩu → kết thúc các phiên khác.
        Thay đổi chính sách áp dụng cho phiên đăng nhập sau; thời gian không thao tác áp dụng ngay.
      </div>
      <button className="btn btn-primary" style={{ marginTop: 10 }} disabled={busy} data-testid="lp-save" onClick={save}><Save size={14} /> Lưu</button>
    </div>
  );
}

/** Phiên đăng nhập của chính mình (30 ngày) — kết thúc các phiên khác. */
export function MySessionsDialog({ onClose }: { onClose: () => void }) {
  const [rows, setRows] = useState<Sess[]>([]);
  const load = useCallback(() => {
    get<Sess[]>('/auth/me/sessions').then(setRows).catch((e) => toast(errorText(e), 'error'));
  }, []);
  useEffect(load, [load]);
  const cols = useMemo(() => sessionColumns(false).filter((c) => c.key !== 'revoked_by_name' && c.key !== 'expires_at'), []);
  async function revokeOthers() {
    if (!(await confirmDialog('Kết thúc mọi phiên đăng nhập khác của bạn (giữ phiên này)?', { okText: 'Kết thúc' }))) return;
    try {
      const x = await post<{ revoked: number }>('/auth/me/sessions/revoke-others');
      toast(`Đã kết thúc ${x.revoked} phiên.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <Dialog title="Phiên đăng nhập của tôi (30 ngày)" onClose={onClose} width={1000}
      footer={<><span className="muted small grow">Thấy phiên lạ (IP / thiết bị không phải của bạn): kết thúc phiên khác và đổi mật khẩu.</span>
        <button className="btn" data-testid="my-sessions-revoke" disabled={!rows.some((r) => r.active && !r.current)} onClick={revokeOthers}><LogOut size={14} /> Kết thúc các phiên khác</button>
        <button className="btn" onClick={onClose}>Đóng</button></>}>
      <div style={{ height: 380, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} storageKey="my-sessions" emptyText="Chưa có phiên đăng nhập" />
      </div>
    </Dialog>
  );
}
