import { useEffect, useState } from 'react';
import { Pencil, PlugZap, Plus, RefreshCw, Save, Trash2, TriangleAlert, UserX } from 'lucide-react';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

type Ldap = {
  enabled: boolean; host: string | null; port: number; use_ssl: boolean; bind_dn: string | null; has_bind_password: boolean; base_dn: string | null;
  user_filter: string | null; username_attr: string | null; email_attr: string | null; match_by: string; allow_local_fallback: boolean;
  start_tls: boolean; ca_cert_pem: string | null; group_attr: string | null; sync_role: boolean;
  updated_at: string | null; last_sync_at: string | null; ca_subjects: string[]; group_roles: GroupRole[];
  defaults: { user_filter: string; username_attr: string; email_attr: string; group_attr: string }; match_modes: { code: string; label: string }[];
};
type GroupRole = { id: number; group_dn: string; role_id: number; role: string; priority: number; note: string | null };
type Form = Omit<Ldap, 'has_bind_password' | 'updated_at' | 'last_sync_at' | 'defaults' | 'match_modes' | 'ca_subjects' | 'group_roles'> & { bind_password: string; clear_bind_password: boolean };
type TestResult = { ok: boolean; message: string; user?: { dn: string; username: string | null; email: string | null; name: string | null; disabled: boolean; erp_user: string | null } };
type SyncRow = { dn: string; username: string | null; email: string | null; name: string | null; disabled: boolean; erp_user: string | null; erp_active: boolean | null; to_lock: boolean; role_to: string | null };
type Sync = { total: number; linked: number; unlinked: number; to_lock: number; locked: number; to_role: number; roled: number; truncated: boolean; rows: SyncRow[] };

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
      start_tls: x.start_tls, ca_cert_pem: x.ca_cert_pem, group_attr: x.group_attr, sync_role: x.sync_role,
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
    if (apply && !(await confirmDialog(<>Áp dụng đồng bộ: khoá <b>{sync?.to_lock}</b> tài khoản ERP của người đã bị vô hiệu trên thư mục công ty (các phiên đang mở của họ sẽ kết thúc)
      {sync?.to_role ? <>, đổi vai trò <b>{sync.to_role}</b> người theo nhóm thư mục</> : null}?</>, { danger: true, okText: 'Áp dụng' }))) return;
    try {
      const r = await post<Sync>(`/admin/login-security/ldap/sync${apply ? '?apply=true' : ''}`);
      setSync(r);
      if (apply) { toast(`Đã khoá ${r.locked} tài khoản${r.roled ? `, đổi vai trò ${r.roled} người` : ''}.`); load(); }
    } catch (e) { toast(errorText(e), 'error'); }
  }

  const mode = f.use_ssl ? 'ssl' : f.start_tls ? 'starttls' : 'none';
  const setMode = (m: string) => set({
    use_ssl: m === 'ssl', start_tls: m === 'starttls',
    port: m === 'ssl' && f.port === 389 ? 636 : m !== 'ssl' && f.port === 636 ? 389 : f.port,
  });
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
          <label className="fld"><span>Mã hoá kết nối</span>
            <select className="inp" data-testid="ldap-security" value={mode} onChange={(e) => setMode(e.target.value)}>
              <option value="none">Không mã hoá</option>
              <option value="ssl">LDAPS (SSL, cổng 636)</option>
              <option value="starttls">StartTLS (nâng cấp trên cổng 389)</option>
            </select></label>
          {txt('base_dn', 'Base DN', 'Nơi tìm người dùng', 'dc=congty,dc=local')}
          {txt('bind_dn', 'Tài khoản dịch vụ (Bind DN)', 'Để trống = bind ẩn danh', 'cn=svc-erp,ou=service,dc=congty,dc=local')}
          <label className="fld"><span>Mật khẩu tài khoản dịch vụ</span>
            <input className="inp" type="password" autoComplete="new-password" data-testid="ldap-bind_password" value={f.bind_password} disabled={f.clear_bind_password}
              placeholder={d.has_bind_password ? '•••••• (để trống = giữ mật khẩu đã lưu)' : ''} onChange={(e) => set({ bind_password: e.target.value })} />
            {d.has_bind_password && <label className="fld-check small"><input type="checkbox" checked={f.clear_bind_password} onChange={(e) => set({ clear_bind_password: e.target.checked })} /> Xoá mật khẩu đã lưu</label>}
          </label>
        </div>
        {mode === 'none' && f.enabled && (
          <div className="einv-bar warn" style={{ marginTop: 8 }} data-testid="ldap-plain-warn"><TriangleAlert size={15} /> Không mã hoá: mật khẩu người dùng gửi tới máy chủ thư mục dạng chữ thường trên mạng — chỉ nên dùng trong mạng nội bộ tin cậy.</div>
        )}
        {mode !== 'none' && (
          <label className="fld" style={{ marginTop: 8 }}><span>Chứng chỉ CA nội bộ (PEM, không bắt buộc)</span>
            <textarea className="inp" rows={4} data-testid="ldap-ca" value={f.ca_cert_pem ?? ''} placeholder="-----BEGIN CERTIFICATE-----"
              style={{ fontFamily: 'monospace', fontSize: 12 }} onChange={(e) => set({ ca_cert_pem: e.target.value })} />
            <span className="muted small">
              Máy chủ thư mục dùng chứng chỉ do CA nội bộ công ty cấp (không nằm trong kho tin cậy của máy chủ ERP) thì dán chứng chỉ CA vào đây.
              Tên máy chủ phải khớp chứng chỉ; chứng chỉ không hợp lệ thì không kết nối.
            </span>
            {d.ca_subjects.length > 0 && <span className="small" data-testid="ldap-ca-subjects">Đã lưu: {d.ca_subjects.join('; ')}</span>}
          </label>
        )}
      </div>
      <div className="card">
        <div className="card-title">Tìm và khớp người dùng</div>
        <div className="form-grid">
          {txt('user_filter', 'Bộ lọc tìm người dùng', 'Phải có {0} ở chỗ tên đăng nhập', d.defaults.user_filter)}
          {txt('username_attr', 'Thuộc tính tên đăng nhập', undefined, d.defaults.username_attr)}
          {txt('email_attr', 'Thuộc tính email', undefined, d.defaults.email_attr)}
          {txt('group_attr', 'Thuộc tính nhóm', 'Dùng khi gán vai trò theo nhóm', d.defaults.group_attr)}
          <label className="fld"><span>Khớp tài khoản ERP theo</span>
            <select className="inp" data-testid="ldap-match_by" value={f.match_by} onChange={(e) => set({ match_by: e.target.value })}>
              {d.match_modes.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}
            </select></label>
        </div>
        <label className="fld-check" style={{ display: 'flex', marginTop: 8 }}><input type="checkbox" data-testid="ldap-fallback" checked={f.allow_local_fallback} onChange={(e) => set({ allow_local_fallback: e.target.checked })} />
          Máy chủ thư mục không trả lời thì cho đăng nhập bằng mật khẩu ERP</label>
        <div className="muted small">Không chọn: máy chủ thư mục sập thì chỉ tài khoản quản trị đăng nhập được (bằng mật khẩu ERP) để xử lý.</div>
      </div>
      <div className="card">
        <div className="card-title">Vai trò theo nhóm thư mục</div>
        <label className="fld-check" style={{ display: 'flex' }}><input type="checkbox" data-testid="ldap-sync_role" checked={f.sync_role} onChange={(e) => set({ sync_role: e.target.checked })} />
          Gán vai trò ERP theo nhóm trên thư mục (khi đăng nhập và khi đồng bộ)</label>
        <div className="muted small" style={{ marginBottom: 8 }}>
          Người thuộc nhiều nhóm có ánh xạ → lấy ánh xạ có thứ tự nhỏ nhất. Không thuộc nhóm nào có ánh xạ → giữ vai trò hiện có. Mọi lần đổi vai trò đều ghi nhật ký.
        </div>
        <GroupRoles rows={d.group_roles} onChanged={load} />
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
          <button className="btn" data-testid="ldap-sync-apply" disabled={!sync || (sync.to_lock === 0 && !sync.to_role)} onClick={() => runSync(true)}><UserX size={14} /> Áp dụng (khoá tài khoản vô hiệu{f.sync_role ? ', đổi vai trò' : ''})</button>
        </div>
        {sync && (
          <>
            <div style={{ margin: '8px 0' }} data-testid="ldap-sync-summary">
              {sync.total} người trên thư mục{sync.truncated ? ' (đã đạt giới hạn 5.000)' : ''} · khớp tài khoản ERP {sync.linked} · chưa có tài khoản {sync.unlinked} · cần khoá {sync.to_lock}{sync.locked ? ` · đã khoá ${sync.locked}` : ''}
              {sync.to_role ? ` · cần đổi vai trò ${sync.to_role}` : ''}{sync.roled ? ` · đã đổi vai trò ${sync.roled}` : ''}
            </div>
            <div style={{ maxHeight: 360, overflow: 'auto' }}>
              <table className="mini-table">
                <thead><tr><th>Tên trên thư mục</th><th>Tên đăng nhập</th><th>Email</th><th>Trên thư mục</th><th>Tài khoản ERP</th><th>Vai trò theo nhóm</th></tr></thead>
                <tbody>
                  {sync.rows.map((r) => (
                    <tr key={r.dn} title={r.dn}>
                      <td>{r.name ?? r.dn}</td><td>{r.username}</td><td>{r.email}</td>
                      <td>{r.disabled ? <span className="badge badge-err">Vô hiệu</span> : <span className="badge badge-ok">Hoạt động</span>}</td>
                      <td>{r.erp_user ? <>{r.erp_user} {r.erp_active === false ? <span className="badge badge-err">Đã khoá</span> : r.to_lock ? <span className="badge badge-warn">Cần khoá</span> : null}</> : <span className="muted">chưa có</span>}</td>
                      <td data-testid="ldap-role-to">{r.role_to ?? ''}</td>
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

type RoleOpt = { id: number; code: string; name: string };
type GrForm = { id: number | null; group_dn: string; role_id: number; priority: number; note: string };

/** Bảng ánh xạ nhóm thư mục → vai trò ERP (215). Lưu ngay, không cần bấm Lưu cấu hình. */
function GroupRoles({ rows, onChanged }: { rows: GroupRole[]; onChanged: () => void }) {
  const [roles, setRoles] = useState<RoleOpt[]>([]);
  const [ed, setEd] = useState<GrForm | null>(null);
  useEffect(() => { get<RoleOpt[]>('/roles').then(setRoles).catch((e) => toast(errorText(e), 'error')); }, []);

  async function save() {
    if (!ed) return;
    try {
      const body = { group_dn: ed.group_dn, role_id: ed.role_id, priority: ed.priority, note: ed.note || null };
      if (ed.id) await put(`/admin/login-security/ldap/group-roles/${ed.id}`, body);
      else await post('/admin/login-security/ldap/group-roles', body);
      toast('Đã lưu ánh xạ nhóm.');
      setEd(null);
      onChanged();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function remove(r: GroupRole) {
    if (!(await confirmDialog(<>Xoá ánh xạ nhóm <b>{r.group_dn}</b> → {r.role}? Vai trò hiện có của người dùng không đổi.</>, { danger: true, okText: 'Xoá' }))) return;
    try { await del(`/admin/login-security/ldap/group-roles/${r.id}`); toast('Đã xoá ánh xạ.'); onChanged(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <div data-testid="ldap-group-roles">
      <table className="mini-table">
        <thead><tr><th>Nhóm trên thư mục (DN)</th><th>Vai trò ERP</th><th>Thứ tự</th><th>Ghi chú</th><th /></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id} data-testid="lgr-row">
              <td style={{ wordBreak: 'break-all' }}>{r.group_dn}</td><td>{r.role}</td><td>{r.priority}</td><td>{r.note}</td>
              <td style={{ whiteSpace: 'nowrap' }}>
                <button className="btn btn-sm" title="Sửa" data-testid="lgr-edit" onClick={() => setEd({ id: r.id, group_dn: r.group_dn, role_id: r.role_id, priority: r.priority, note: r.note ?? '' })}><Pencil size={13} /></button>{' '}
                <button className="btn btn-sm" title="Xoá" data-testid="lgr-del" onClick={() => remove(r)}><Trash2 size={13} /></button>
              </td>
            </tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={5} className="muted">Chưa có ánh xạ.</td></tr>}
        </tbody>
      </table>
      {ed ? (
        <div className="form-grid" style={{ marginTop: 8 }} data-testid="lgr-form">
          <label className="fld"><span>DN nhóm</span>
            <input className="inp" data-testid="lgr-dn" value={ed.group_dn} placeholder="CN=Ke toan,OU=Groups,DC=congty,DC=local" onChange={(e) => setEd({ ...ed, group_dn: e.target.value })} /></label>
          <label className="fld"><span>Vai trò ERP</span>
            <select className="inp" data-testid="lgr-role" value={ed.role_id || ''} onChange={(e) => setEd({ ...ed, role_id: Number(e.target.value) })}>
              <option value="">— chọn —</option>
              {roles.map((r) => <option key={r.id} value={r.id}>{r.code} - {r.name}</option>)}
            </select></label>
          <label className="fld"><span>Thứ tự (nhỏ = ưu tiên)</span>
            <input className="inp" type="number" data-testid="lgr-priority" value={ed.priority} onChange={(e) => setEd({ ...ed, priority: Number(e.target.value) })} /></label>
          <label className="fld"><span>Ghi chú</span>
            <input className="inp" data-testid="lgr-note" value={ed.note} onChange={(e) => setEd({ ...ed, note: e.target.value })} /></label>
          <div style={{ display: 'flex', gap: 8, alignItems: 'end' }}>
            <button className="btn btn-primary" data-testid="lgr-save" disabled={!ed.role_id} onClick={save}><Save size={14} /> Lưu ánh xạ</button>
            <button className="btn" onClick={() => setEd(null)}>Huỷ</button>
          </div>
        </div>
      ) : (
        <button className="btn" style={{ marginTop: 8 }} data-testid="lgr-add" onClick={() => setEd({ id: null, group_dn: '', role_id: 0, priority: 100, note: '' })}><Plus size={14} /> Thêm ánh xạ</button>
      )}
    </div>
  );
}
