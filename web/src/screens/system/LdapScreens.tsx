import { useEffect, useState } from 'react';
import { PlugZap, RefreshCw, Save, TriangleAlert, UserX } from 'lucide-react';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

type Ldap = {
  enabled: boolean; host: string | null; port: number; use_ssl: boolean; bind_dn: string | null; has_bind_password: boolean; base_dn: string | null;
  user_filter: string | null; username_attr: string | null; email_attr: string | null; match_by: string; allow_local_fallback: boolean;
  updated_at: string | null; last_sync_at: string | null;
  defaults: { user_filter: string; username_attr: string; email_attr: string }; match_modes: { code: string; label: string }[];
};
type Form = Omit<Ldap, 'has_bind_password' | 'updated_at' | 'last_sync_at' | 'defaults' | 'match_modes'> & { bind_password: string; clear_bind_password: boolean };
type TestResult = { ok: boolean; message: string; user?: { dn: string; username: string | null; email: string | null; name: string | null; disabled: boolean; erp_user: string | null } };
type SyncRow = { dn: string; username: string | null; email: string | null; name: string | null; disabled: boolean; erp_user: string | null; erp_active: boolean | null; to_lock: boolean };
type Sync = { total: number; linked: number; unlinked: number; to_lock: number; locked: number; truncated: boolean; rows: SyncRow[] };

/** Đăng nhập LDAP / Active Directory (189): cấu hình, kiểm tra kết nối / tìm thử, đồng bộ (khoá tài khoản vô hiệu trên AD). */
export function LdapPanel() {
  const [d, setD] = useState<Ldap | null>(null);
  const [f, setF] = useState<Form | null>(null);
  const [busy, setBusy] = useState(false);
  const [testUser, setTestUser] = useState('');
  const [test, setTest] = useState<TestResult | null>(null);
  const [sync, setSync] = useState<Sync | null>(null);

  const load = () => get<Ldap>('/admin/login-security/ldap').then((x) => {
    setD(x);
    setF({
      enabled: x.enabled, host: x.host, port: x.port, use_ssl: x.use_ssl, bind_dn: x.bind_dn, bind_password: '', clear_bind_password: false, base_dn: x.base_dn,
      user_filter: x.user_filter, username_attr: x.username_attr, email_attr: x.email_attr, match_by: x.match_by, allow_local_fallback: x.allow_local_fallback,
    });
  }).catch((e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);
  if (!d || !f) return null;
  const set = (x: Partial<Form>) => setF({ ...f, ...x });

  async function save() {
    setBusy(true);
    try {
      await put('/admin/login-security/ldap', f);
      toast(f!.enabled ? 'Đã lưu và bật đăng nhập LDAP.' : 'Đã lưu cấu hình LDAP (đang tắt).');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function runTest() {
    setTest(null);
    try { setTest(await post<TestResult>('/admin/login-security/ldap/test', { username: testUser || null })); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function runSync(apply: boolean) {
    if (apply && !(await confirmDialog(<>Khoá <b>{sync?.to_lock}</b> tài khoản ERP của người đã bị vô hiệu trên thư mục công ty? Các phiên đang mở của họ sẽ kết thúc.</>, { danger: true, okText: 'Khoá' }))) return;
    try {
      const r = await post<Sync>(`/admin/login-security/ldap/sync${apply ? '?apply=true' : ''}`);
      setSync(r);
      if (apply) { toast(`Đã khoá ${r.locked} tài khoản.`); load(); }
    } catch (e) { toast(errorText(e), 'error'); }
  }

  const txt = (k: keyof Form, label: string, help?: string, ph?: string) => (
    <label className="fld"><span>{label}</span>
      <input className="inp" data-testid={`ldap-${k}`} value={(f[k] as string | null) ?? ''} placeholder={ph} onChange={(e) => set({ [k]: e.target.value } as Partial<Form>)} />
      {help && <span className="muted small">{help}</span>}</label>
  );
  return (
    <div className="page-pad" style={{ maxWidth: 1100, display: 'flex', flexDirection: 'column', gap: 10 }} data-testid="ldap-form">
      <div className="card">
        <label className="fld-check" style={{ display: 'flex' }}><input type="checkbox" data-testid="ldap-enabled" checked={f.enabled} onChange={(e) => set({ enabled: e.target.checked })} />
          Cho đăng nhập bằng tài khoản công ty (LDAP / Active Directory)</label>
        <div className="muted small" style={{ marginTop: 6 }}>
          Người có trên thư mục đăng nhập bằng mật khẩu công ty (mật khẩu ERP của họ không dùng được); người không có trên thư mục (quản trị, tài khoản riêng) dùng mật khẩu ERP.
          Chỉ khớp tài khoản ERP đã tạo sẵn — không tự tạo tài khoản. Xác thực 2 lớp, giới hạn IP, khoá do đăng nhập sai vẫn theo chính sách ERP.
        </div>
      </div>
      <div className="card">
        <div className="card-title">Máy chủ</div>
        <div className="form-grid">
          {txt('host', 'Máy chủ', 'Tên hoặc địa chỉ, không ghi ldap://', 'dc1.congty.local')}
          <label className="fld"><span>Cổng</span><input className="inp" type="number" data-testid="ldap-port" value={f.port} onChange={(e) => set({ port: Number(e.target.value) })} />
            <span className="muted small">389 (LDAP) hoặc 636 (LDAPS)</span></label>
          <label className="fld-check" style={{ display: 'flex', alignSelf: 'center' }}><input type="checkbox" data-testid="ldap-ssl" checked={f.use_ssl}
            onChange={(e) => set({ use_ssl: e.target.checked, port: e.target.checked && f.port === 389 ? 636 : !e.target.checked && f.port === 636 ? 389 : f.port })} /> Dùng SSL (LDAPS)</label>
          {txt('base_dn', 'Base DN', 'Nơi tìm người dùng', 'dc=congty,dc=local')}
          {txt('bind_dn', 'Tài khoản dịch vụ (Bind DN)', 'Để trống = bind ẩn danh', 'cn=svc-erp,ou=service,dc=congty,dc=local')}
          <label className="fld"><span>Mật khẩu tài khoản dịch vụ</span>
            <input className="inp" type="password" autoComplete="new-password" data-testid="ldap-bind_password" value={f.bind_password} disabled={f.clear_bind_password}
              placeholder={d.has_bind_password ? '•••••• (để trống = giữ mật khẩu đã lưu)' : ''} onChange={(e) => set({ bind_password: e.target.value })} />
            {d.has_bind_password && <label className="fld-check small"><input type="checkbox" checked={f.clear_bind_password} onChange={(e) => set({ clear_bind_password: e.target.checked })} /> Xoá mật khẩu đã lưu</label>}
          </label>
        </div>
        {!f.use_ssl && f.enabled && (
          <div className="einv-bar warn" style={{ marginTop: 8 }} data-testid="ldap-plain-warn"><TriangleAlert size={15} /> Không dùng SSL: mật khẩu người dùng gửi tới máy chủ thư mục dạng chữ thường trên mạng — chỉ nên dùng trong mạng nội bộ tin cậy.</div>
        )}
      </div>
      <div className="card">
        <div className="card-title">Tìm và khớp người dùng</div>
        <div className="form-grid">
          {txt('user_filter', 'Bộ lọc tìm người dùng', 'Phải có {0} ở chỗ tên đăng nhập', d.defaults.user_filter)}
          {txt('username_attr', 'Thuộc tính tên đăng nhập', undefined, d.defaults.username_attr)}
          {txt('email_attr', 'Thuộc tính email', undefined, d.defaults.email_attr)}
          <label className="fld"><span>Khớp tài khoản ERP theo</span>
            <select className="inp" data-testid="ldap-match_by" value={f.match_by} onChange={(e) => set({ match_by: e.target.value })}>
              {d.match_modes.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}
            </select></label>
        </div>
        <label className="fld-check" style={{ display: 'flex', marginTop: 8 }}><input type="checkbox" data-testid="ldap-fallback" checked={f.allow_local_fallback} onChange={(e) => set({ allow_local_fallback: e.target.checked })} />
          Máy chủ thư mục không trả lời thì cho đăng nhập bằng mật khẩu ERP</label>
        <div className="muted small">Không chọn: máy chủ thư mục sập thì chỉ tài khoản quản trị đăng nhập được (bằng mật khẩu ERP) để xử lý.</div>
      </div>
      <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
        <button className="btn btn-primary" disabled={busy} data-testid="ldap-save" onClick={save}><Save size={14} /> Lưu</button>
        {d.updated_at && <span className="muted small">Sửa lần cuối {fmtDateTime(d.updated_at)}</span>}
      </div>

      <div className="card">
        <div className="card-title">Kiểm tra (theo cấu hình đã lưu)</div>
        <div style={{ display: 'flex', gap: 8 }}>
          <input className="inp" style={{ width: 260 }} data-testid="ldap-test-user" value={testUser} onChange={(e) => setTestUser(e.target.value)} placeholder="Tên đăng nhập để tìm thử (không bắt buộc)" />
          <button className="btn" data-testid="ldap-test" onClick={runTest}><PlugZap size={14} /> Kiểm tra</button>
        </div>
        {test && (
          <div data-testid="ldap-test-result" className={test.ok ? undefined : 'text-err'} style={{ marginTop: 8 }}>
            {test.message}
            {test.user && <div className="muted small">DN: {test.user.dn} · email: {test.user.email ?? '—'}</div>}
          </div>
        )}
      </div>

      <div className="card">
        <div className="card-title">Đồng bộ với thư mục {d.last_sync_at && <span className="muted small">— lần cuối {fmtDateTime(d.last_sync_at)}</span>}</div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn" data-testid="ldap-sync" onClick={() => runSync(false)}><RefreshCw size={14} /> Xem danh sách</button>
          <button className="btn" data-testid="ldap-sync-apply" disabled={!sync || sync.to_lock === 0} onClick={() => runSync(true)}><UserX size={14} /> Khoá tài khoản bị vô hiệu trên thư mục</button>
        </div>
        {sync && (
          <>
            <div style={{ margin: '8px 0' }} data-testid="ldap-sync-summary">
              {sync.total} người trên thư mục{sync.truncated ? ' (đã đạt giới hạn 5.000)' : ''} · khớp tài khoản ERP {sync.linked} · chưa có tài khoản {sync.unlinked} · cần khoá {sync.to_lock}{sync.locked ? ` · đã khoá ${sync.locked}` : ''}
            </div>
            <div style={{ maxHeight: 360, overflow: 'auto' }}>
              <table className="mini-table">
                <thead><tr><th>Tên trên thư mục</th><th>Tên đăng nhập</th><th>Email</th><th>Trên thư mục</th><th>Tài khoản ERP</th></tr></thead>
                <tbody>
                  {sync.rows.map((r) => (
                    <tr key={r.dn} title={r.dn}>
                      <td>{r.name ?? r.dn}</td><td>{r.username}</td><td>{r.email}</td>
                      <td>{r.disabled ? <span className="badge badge-err">Vô hiệu</span> : <span className="badge badge-ok">Hoạt động</span>}</td>
                      <td>{r.erp_user ? <>{r.erp_user} {r.erp_active === false ? <span className="badge badge-err">Đã khoá</span> : r.to_lock ? <span className="badge badge-warn">Cần khoá</span> : null}</> : <span className="muted">chưa có</span>}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}
      </div>
    </div>
  );
}
