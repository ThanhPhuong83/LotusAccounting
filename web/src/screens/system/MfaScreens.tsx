import { useCallback, useEffect, useMemo, useState } from 'react';
import { KeyRound, RefreshCw, RotateCcw, Save, ShieldCheck, ShieldOff, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';
import { deviceOf } from './LoginSessionsScreen';

type MfaPolicy = {
  mode: 'off' | 'optional' | 'roles' | 'all'; role_ids: number[]; admins: boolean; allow_totp: boolean; allow_email: boolean;
  trusted_days: number; mail_company_id: number | null;
};
type MfaUser = {
  id: number; username: string; full_name: string; is_active: boolean; is_admin: boolean; role_name: string | null; has_email: boolean;
  enrolled: boolean; enrolled_at: string | null; recovery_left: number; mandatory: boolean; required: boolean; no_method: boolean; devices: number;
};
type Device = { id: number; user_id?: number; username?: string; full_name?: string; created_at: string; expires_at: string; last_used_at: string | null; ip: string | null; user_agent: string | null };
type Enroll = { secret: string; otpauth_uri: string; qr: string };
type MyMfa = {
  mode: string; mode_label: string; allow_totp: boolean; allow_email: boolean; trusted_days: number; enrolled: boolean; enrolled_at: string | null;
  recovery_left: number; mandatory: boolean; required: boolean; email_masked: string | null; can_disable: boolean; devices: Device[];
};

const MODES: [MfaPolicy['mode'], string, string][] = [
  ['off', 'Tắt', 'Không hỏi mã lớp 2 với bất kỳ tài khoản nào (kể cả tài khoản đã tự cài).'],
  ['optional', 'Người dùng tự bật', 'Ai đã cài ứng dụng xác thực thì phải nhập mã; người khác đăng nhập bằng mật khẩu.'],
  ['roles', 'Bắt buộc theo vai trò', 'Tài khoản quản trị (nếu chọn) và các vai trò được chọn phải qua lớp 2.'],
  ['all', 'Bắt buộc tất cả tài khoản', 'Mọi tài khoản phải qua lớp 2.'],
];

function deviceCols(withUser: boolean): Column<Device>[] {
  return [
    ...(withUser ? [{ key: 'username', title: 'Tên đăng nhập', width: 130 }, { key: 'full_name', title: 'Họ tên', width: 170 }] as Column<Device>[] : []),
    { key: 'device', title: 'Thiết bị', width: 150, value: (r) => deviceOf(r.user_agent), render: (r) => <span title={r.user_agent ?? ''}>{deviceOf(r.user_agent)}</span> },
    { key: 'ip', title: 'Địa chỉ IP', width: 130 },
    { key: 'created_at', title: 'Tin cậy từ', width: 140, value: (r) => fmtDateTime(r.created_at) },
    { key: 'last_used_at', title: 'Dùng gần nhất', width: 140, value: (r) => fmtDateTime(r.last_used_at) },
    { key: 'expires_at', title: 'Hết hạn', width: 140, value: (r) => fmtDateTime(r.expires_at) },
  ];
}

/** Quản trị xác thực 2 lớp (182): tình trạng từng tài khoản, đặt lại 2 lớp (mất điện thoại), thiết bị tin cậy, chính sách. */
export function MfaAdminPanel() {
  const [view, setView] = useState<'users' | 'devices' | 'policy'>('users');
  const [users, setUsers] = useState<MfaUser[]>([]);
  const [devices, setDevices] = useState<Device[]>([]);
  const [sel, setSel] = useState<MfaUser | null>(null);
  const [selDev, setSelDev] = useState<Device | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    if (view === 'policy') return;
    setLoading(true);
    try {
      if (view === 'users') setUsers(await get<MfaUser[]>('/admin/login-security/mfa/users'));
      else setDevices(await get<Device[]>('/admin/login-security/mfa/devices'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [view]);
  useEffect(() => {
    setSel(null);
    setSelDev(null);
    void load();
  }, [load]);

  async function reset(u: MfaUser) {
    if (!(await confirmDialog(`Đặt lại xác thực 2 lớp của ${u.username}? Ứng dụng xác thực, mã khôi phục và thiết bị tin cậy bị xoá; nếu bắt buộc, lần đăng nhập sau người dùng cài lại.`,
      { danger: true, okText: 'Đặt lại' }))) return;
    try {
      await post(`/admin/login-security/mfa/users/${u.id}/reset`);
      toast('Đã đặt lại xác thực 2 lớp.');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function revokeDevice(d: Device) {
    if (!(await confirmDialog(`Bỏ tin cậy thiết bị ${deviceOf(d.user_agent)} của ${d.username}? Lần đăng nhập sau trên thiết bị này phải nhập mã.`, { okText: 'Bỏ tin cậy' }))) return;
    try {
      await post(`/admin/login-security/mfa/devices/${d.id}/revoke`);
      toast('Đã bỏ tin cậy thiết bị.');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const userCols = useMemo<Column<MfaUser>[]>(() => [
    { key: 'username', title: 'Tên đăng nhập', width: 130 },
    { key: 'full_name', title: 'Họ tên', width: 170 },
    { key: 'role_name', title: 'Vai trò', width: 130, value: (r) => (r.is_admin ? 'Quản trị' + (r.role_name ? ` · ${r.role_name}` : '') : r.role_name ?? '') },
    { key: 'enrolled', title: 'Ứng dụng xác thực', width: 140, value: (r) => (r.enrolled ? 'Đã cài' : 'Chưa cài'),
      render: (r) => (r.enrolled ? <span className="badge badge-ok">Đã cài</span> : <span className="muted">Chưa cài</span>) },
    { key: 'enrolled_at', title: 'Cài lúc', width: 140, value: (r) => fmtDateTime(r.enrolled_at) },
    { key: 'recovery_left', title: 'Mã khôi phục còn', width: 120, align: 'right', value: (r) => (r.enrolled ? r.recovery_left : '') },
    { key: 'required', title: 'Khi đăng nhập', width: 170,
      value: (r) => (r.no_method ? 'Không có cách xác minh' : r.required ? (r.mandatory ? 'Bắt buộc 2 lớp' : 'Tự bật 2 lớp') : 'Chỉ mật khẩu'),
      render: (r) => (r.no_method ? <span className="badge badge-err">Không có cách xác minh</span>
        : r.required ? <span className="badge badge-info">{r.mandatory ? 'Bắt buộc 2 lớp' : 'Tự bật 2 lớp'}</span>
        : r.mandatory ? <span className="badge badge-info">Bắt buộc — cài khi đăng nhập</span> : <span className="muted">Chỉ mật khẩu</span>) },
    { key: 'has_email', title: 'Có email', width: 80, value: (r) => (r.has_email ? 'Có' : '') },
    { key: 'devices', title: 'Thiết bị tin cậy', width: 110, align: 'right' },
    { key: 'is_active', title: 'Hoạt động', width: 90, value: (r) => (r.is_active ? '' : 'Ngừng') },
  ], []);
  const devCols = useMemo(() => deviceCols(true), []);

  return (
    <div className="split">
      <div className="toolbar">
        <div className="panel-tabs">
          {([['users', 'Tài khoản'], ['devices', 'Thiết bị tin cậy'], ['policy', 'Chính sách 2 lớp']] as const).map(([k, l]) => (
            <button key={k} className={'tab' + (view === k ? ' on' : '')} data-testid={`mfa-view-${k}`} onClick={() => setView(k)}>{l}</button>
          ))}
        </div>
        {view === 'users' && <button className="btn" data-testid="mfa-reset" disabled={!sel || (!sel.enrolled && !sel.devices)} onClick={() => sel && reset(sel)}>
          <RotateCcw size={15} /> Đặt lại 2 lớp</button>}
        {view === 'devices' && <button className="btn" disabled={!selDev} onClick={() => selDev && revokeDevice(selDev)}><Trash2 size={15} /> Bỏ tin cậy</button>}
        {view !== 'policy' && <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>}
        {view === 'users' && <span className="muted small">{users.filter((u) => u.enrolled).length} / {users.length} tài khoản đã cài ứng dụng xác thực.</span>}
      </div>
      <div className="grow" style={{ minHeight: 0, display: 'flex', flexDirection: 'column' }}>
        {view === 'users' && <DataGrid rows={users} columns={userCols} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
          storageKey="mfa-users" exportName="Xac thuc 2 lop" emptyText="Chưa có tài khoản" />}
        {view === 'devices' && <DataGrid rows={devices} columns={devCols} rowKey={(r) => r.id} selectedKey={selDev?.id} onSelect={setSelDev} loading={loading}
          storageKey="mfa-devices" exportName="Thiet bi tin cay" emptyText="Không có thiết bị tin cậy nào còn hạn" />}
        {view === 'policy' && <MfaPolicyForm />}
      </div>
    </div>
  );
}

function MfaPolicyForm() {
  const [p, setP] = useState<MfaPolicy | null>(null);
  const [roles, setRoles] = useState<{ id: number; code: string; name: string }[]>([]);
  const [companies, setCompanies] = useState<{ id: number; code: string; name: string }[]>([]);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<MfaPolicy>('/admin/login-security/mfa-policy').then(setP).catch((e) => toast(errorText(e), 'error'));
    get<{ id: number; code: string; name: string }[]>('/roles').then(setRoles).catch(() => undefined);
    get<{ id: number; code: string; name: string }[]>('/companies').then(setCompanies).catch(() => undefined);
  }, []);
  if (!p) return null;
  const set = (x: Partial<MfaPolicy>) => setP({ ...p, ...x });
  async function save() {
    setBusy(true);
    try {
      const r = await put<{ stuck: string[] }>('/admin/login-security/mfa-policy', p);
      toast(r.stuck.length
        ? `Đã lưu. Lưu ý: ${r.stuck.length} tài khoản bắt buộc 2 lớp nhưng không có cách xác minh (chưa có email): ${r.stuck.slice(0, 10).join(', ')}${r.stuck.length > 10 ? '…' : ''}`
        : 'Đã lưu chính sách xác thực 2 lớp.', r.stuck.length ? 'error' : undefined);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="page-pad" style={{ maxWidth: 900 }} data-testid="mfa-policy-form">
      <div className="fld"><span>Chế độ</span>
        {MODES.map(([k, l, help]) => (
          <label key={k} className="fld-check"><input type="radio" name="mfa-mode" data-testid={`mfa-mode-${k}`} checked={p.mode === k} onChange={() => set({ mode: k })} />
            <span><b>{l}</b> — <span className="muted">{help}</span></span></label>
        ))}
      </div>
      {p.mode === 'roles' && (
        <div className="fld" style={{ marginTop: 8 }}><span>Bắt buộc với</span>
          <label className="fld-check"><input type="checkbox" checked={p.admins} onChange={(e) => set({ admins: e.target.checked })} /> Tài khoản quản trị</label>
          {roles.map((r) => (
            <label key={r.id} className="fld-check"><input type="checkbox" data-testid={`mfa-role-${r.code}`} checked={p.role_ids.includes(r.id)}
              onChange={(e) => set({ role_ids: e.target.checked ? [...p.role_ids, r.id] : p.role_ids.filter((x) => x !== r.id) })} /> {r.code} — {r.name}</label>
          ))}
        </div>
      )}
      <div className="fld" style={{ marginTop: 8 }}><span>Cách xác minh</span>
        <label className="fld-check"><input type="checkbox" data-testid="mfa-allow-totp" checked={p.allow_totp} onChange={(e) => set({ allow_totp: e.target.checked })} />
          Ứng dụng xác thực trên điện thoại (Google Authenticator, Microsoft Authenticator… — mã 6 số đổi mỗi 30 giây, kèm 10 mã khôi phục)</label>
        <label className="fld-check"><input type="checkbox" data-testid="mfa-allow-email" checked={p.allow_email} onChange={(e) => set({ allow_email: e.target.checked })} />
          Mã 6 số gửi qua email của tài khoản (hiệu lực 5 phút)</label>
      </div>
      <div className="form-grid" style={{ marginTop: 8 }}>
        {p.allow_email && (
          <label className="fld"><span>Gửi mã email bằng cấu hình thư của đơn vị</span>
            <select className="inp" data-testid="mfa-mail-company" value={p.mail_company_id ?? ''} onChange={(e) => set({ mail_company_id: e.target.value ? Number(e.target.value) : null })}>
              <option value="">— Chọn đơn vị —</option>
              {companies.map((c) => <option key={c.id} value={c.id}>{c.code} — {c.name}</option>)}
            </select>
            <span className="muted small">Cấu hình ở Hệ thống › Cấu hình thư điện tử của đơn vị đó.</span></label>
        )}
        <label className="fld"><span>Ghi nhớ thiết bị tin cậy (ngày)</span>
          <input className="inp" type="number" data-testid="mfa-trusted-days" value={p.trusted_days} onChange={(e) => set({ trusted_days: Number(e.target.value) })} />
          <span className="muted small">0 = luôn hỏi mã; tối đa 365. Đặt 0 sẽ bỏ tin cậy mọi thiết bị.</span></label>
      </div>
      <div className="muted small" style={{ marginTop: 8 }}>
        Mã nhập sai cộng vào số lần đăng nhập sai liên tiếp (khoá tài khoản theo chính sách phiên). Quản trị đặt lại mật khẩu → bỏ tin cậy mọi thiết bị của tài khoản.
        Tài khoản bắt buộc mà chưa cài sẽ được hướng dẫn quét mã QR ngay ở bước đăng nhập (khi cho dùng ứng dụng xác thực).
      </div>
      <button className="btn btn-primary" style={{ marginTop: 10, alignSelf: 'flex-start' }} disabled={busy} data-testid="mfa-policy-save" onClick={save}><Save size={14} /> Lưu</button>
    </div>
  );
}

/** Xác thực 2 lớp của chính mình: cài / tắt ứng dụng xác thực, tạo lại mã khôi phục, thiết bị tin cậy. */
export function MyMfaDialog({ onClose }: { onClose: () => void }) {
  const [s, setS] = useState<MyMfa | null>(null);
  const [enroll, setEnroll] = useState<Enroll | null>(null);
  const [code, setCode] = useState('');
  const [codes, setCodes] = useState<string[] | null>(null);
  const [password, setPassword] = useState('');
  const [mode, setMode] = useState<'' | 'regen' | 'disable'>('');
  const [busy, setBusy] = useState(false);
  const load = useCallback(() => {
    get<MyMfa>('/auth/me/mfa').then(setS).catch((e) => toast(errorText(e), 'error'));
  }, []);
  useEffect(load, [load]);

  async function run(fn: () => Promise<void>) {
    setBusy(true);
    try {
      await fn();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const start = () => run(async () => { setCodes(null); setCode(''); setEnroll(await post<Enroll>('/auth/me/mfa/setup')); });
  const confirm = () => run(async () => {
    const r = await post<{ recovery_codes: string[] }>('/auth/me/mfa/confirm', { code });
    setEnroll(null); setCode(''); setCodes(r.recovery_codes); toast('Đã bật xác thực 2 lớp.'); load();
  });
  const regen = () => run(async () => {
    const r = await post<{ recovery_codes: string[] }>('/auth/me/mfa/recovery-codes', { code });
    setMode(''); setCode(''); setCodes(r.recovery_codes); load();
  });
  const disable = () => run(async () => {
    await post('/auth/me/mfa/disable', { password });
    setMode(''); setPassword(''); toast('Đã tắt ứng dụng xác thực.'); load();
  });
  async function revoke(d: Device | null) {
    if (!(await confirmDialog(d ? `Bỏ tin cậy ${deviceOf(d.user_agent)} (${d.ip ?? ''})?` : 'Bỏ tin cậy mọi thiết bị? Lần đăng nhập sau phải nhập mã.', { okText: 'Bỏ tin cậy' }))) return;
    await run(async () => {
      await post(d ? `/auth/me/mfa/devices/${d.id}/revoke` : '/auth/me/mfa/devices/revoke-all');
      load();
    });
  }
  const devCols = useMemo(() => deviceCols(false), []);
  if (!s) return null;
  return (
    <Dialog title="Xác thực 2 lớp" onClose={onClose} width={760} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div className="page-pad" data-testid="my-mfa" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
        <div className={'check-strip ' + (s.enrolled ? 'ok' : s.mandatory ? 'warn' : '')}><span>
          Chính sách: <b>{s.mode_label}</b>.{' '}
          {s.enrolled ? <>Bạn đã cài ứng dụng xác thực lúc {fmtDateTime(s.enrolled_at)} — còn {s.recovery_left} mã khôi phục.</>
            : s.mode === 'off' ? 'Quản trị chưa bật xác thực 2 lớp.'
            : s.mandatory ? 'Tài khoản của bạn bắt buộc xác thực 2 lớp.' : 'Bạn có thể tự bật để bảo vệ tài khoản.'}
          {s.allow_email && s.email_masked && s.mode !== 'off' && <> Mã qua email: {s.email_masked}.</>}
        </span></div>
        {codes && (
          <div data-testid="my-mfa-codes">
            <div className="check-strip warn">Lưu 10 mã khôi phục ở nơi an toàn — mỗi mã dùng một lần khi mất điện thoại. Mã chỉ hiện lần này; các mã cũ không còn dùng được.</div>
            <div className="mfa-codes" style={{ marginTop: 6 }}>{codes.map((c) => <code key={c}>{c}</code>)}</div>
          </div>
        )}
        {!s.enrolled && s.mode !== 'off' && s.allow_totp && !enroll && (
          <div><button className="btn btn-primary" data-testid="my-mfa-start" disabled={busy} onClick={start}><ShieldCheck size={15} /> Cài ứng dụng xác thực</button></div>
        )}
        {enroll && (
          <div className="mfa-enroll" data-testid="my-mfa-enroll" style={{ alignItems: 'flex-start', textAlign: 'left' }}>
            <div className="muted">1. Cài ứng dụng xác thực trên điện thoại. 2. Quét mã QR (hoặc nhập khoá <code>{enroll.secret}</code>, loại theo thời gian). 3. Nhập mã 6 số ứng dụng hiện.</div>
            <img src={enroll.qr} alt="Mã QR" width={180} height={180} />
            <div style={{ display: 'flex', gap: 8 }}>
              <input className="inp" placeholder="Mã 6 số" inputMode="numeric" autoComplete="one-time-code" data-testid="my-mfa-code" value={code} onChange={(e) => setCode(e.target.value)} />
              <button className="btn btn-primary" disabled={busy || code.trim().length < 6} data-testid="my-mfa-confirm" onClick={confirm}>Xác nhận</button>
            </div>
          </div>
        )}
        {s.enrolled && (
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
            <button className="btn" data-testid="my-mfa-regen" onClick={() => { setMode('regen'); setCode(''); }}><KeyRound size={14} /> Tạo lại mã khôi phục</button>
            {s.can_disable && <button className="btn" data-testid="my-mfa-disable" onClick={() => { setMode('disable'); setPassword(''); }}><ShieldOff size={14} /> Tắt ứng dụng xác thực</button>}
            {mode === 'regen' && <>
              <input className="inp" style={{ width: 140 }} placeholder="Mã từ ứng dụng" inputMode="numeric" value={code} onChange={(e) => setCode(e.target.value)} data-testid="my-mfa-regen-code" />
              <button className="btn btn-primary" disabled={busy || code.trim().length < 6} onClick={regen} data-testid="my-mfa-regen-ok">Tạo mã mới</button>
            </>}
            {mode === 'disable' && <>
              <input className="inp" style={{ width: 180 }} type="password" placeholder="Mật khẩu hiện tại" value={password} onChange={(e) => setPassword(e.target.value)} />
              <button className="btn btn-danger" disabled={busy || !password} onClick={disable}>Tắt</button>
            </>}
          </div>
        )}
        {s.trusted_days > 0 && s.mode !== 'off' && (
          <>
            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <b className="grow">Thiết bị tin cậy (không hỏi mã {s.trusted_days} ngày)</b>
              <button className="btn btn-sm" disabled={!s.devices.length} onClick={() => revoke(null)}><Trash2 size={13} /> Bỏ tin cậy tất cả</button>
            </div>
            <div style={{ height: 180, display: 'flex', flexDirection: 'column' }}>
              <DataGrid rows={s.devices} columns={[...devCols, { key: 'act', title: '', width: 100, render: (d) => <button className="btn btn-sm" onClick={() => revoke(d)}>Bỏ tin cậy</button> }]}
                rowKey={(r) => r.id} storageKey="my-mfa-devices" emptyText="Không có thiết bị tin cậy" />
            </div>
          </>
        )}
      </div>
    </Dialog>
  );
}
