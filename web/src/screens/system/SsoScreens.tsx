import { useEffect, useState } from 'react';
import { Copy, Link2Off, Pencil, PlugZap, Plus, Save, Trash2, TriangleAlert, X } from 'lucide-react';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

type Provider = {
  id: number; kind: string; name: string; tenant: string | null; authority: string | null; client_id: string; has_secret: boolean; scopes: string | null;
  allowed_domains: string | null; match_by: string; enabled: boolean; sort_order: number; updated_at: string | null; last_login_at: string | null; links: number;
  end_session: boolean;
};
type Opt = { code: string; label: string };
type Data = {
  providers: Provider[]; redirect_uri: string; post_logout_uri: string; public_base_configured: boolean; kinds: Opt[]; match_modes: Opt[]; default_scopes: string;
  options: { sso_only: boolean; sso_only_admins: boolean };
};
type Form = {
  id: number | null; kind: string; name: string; tenant: string; authority: string; client_id: string; client_secret: string; has_secret: boolean;
  scopes: string; allowed_domains: string; match_by: string; enabled: boolean; sort_order: number; end_session: boolean;
};
type Link = { provider_id: number; provider: string; user_id: number; username: string; full_name: string; email: string | null; linked_at: string; last_login_at: string | null };

const KIND_SHORT: Record<string, string> = { microsoft: 'Microsoft 365', google: 'Google', oidc: 'OpenID Connect' };
const blank = (): Form => ({
  id: null, kind: 'microsoft', name: '', tenant: '', authority: '', client_id: '', client_secret: '', has_secret: false, scopes: '', allowed_domains: '',
  match_by: 'email', enabled: true, sort_order: 0, end_session: false,
});

/** Đăng nhập một lần SSO OpenID Connect (190): nhà cung cấp (Microsoft Entra ID, Google Workspace, OIDC khác), Redirect URI, liên kết tài khoản. */
export function SsoPanel() {
  const [d, setD] = useState<Data | null>(null);
  const [links, setLinks] = useState<Link[]>([]);
  const [f, setF] = useState<Form | null>(null);
  const [busy, setBusy] = useState(false);
  const [test, setTest] = useState<Record<number, { ok: boolean; message: string }>>({});

  const load = () => Promise.all([get<Data>('/admin/login-security/sso'), get<Link[]>('/admin/login-security/sso/links')])
    .then(([x, l]) => { setD(x); setLinks(l); })
    .catch((e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);
  if (!d) return null;
  const set = (x: Partial<Form>) => setF({ ...f!, ...x });

  function edit(p: Provider) {
    setF({
      id: p.id, kind: p.kind, name: p.name, tenant: p.tenant ?? '', authority: p.authority ?? '', client_id: p.client_id, client_secret: '', has_secret: p.has_secret,
      scopes: p.scopes ?? '', allowed_domains: (p.allowed_domains ?? '').split(',').join(', '), match_by: p.match_by, enabled: p.enabled, sort_order: p.sort_order,
      end_session: p.end_session,
    });
  }
  async function save() {
    setBusy(true);
    try {
      const body = { ...f!, id: undefined, has_secret: undefined };
      if (f!.id) await put(`/admin/login-security/sso/${f!.id}`, body);
      else await post('/admin/login-security/sso', body);
      toast('Đã lưu nhà cung cấp đăng nhập.');
      setF(null);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function remove(p: Provider) {
    if (!(await confirmDialog(<>Xoá nhà cung cấp <b>{p.name}</b>? Nút đăng nhập biến mất và {p.links} liên kết tài khoản bị xoá.</>, { danger: true, okText: 'Xoá' }))) return;
    try { await del(`/admin/login-security/sso/${p.id}`); toast('Đã xoá.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function runTest(p: Provider) {
    try {
      const r = await post<{ ok: boolean; message: string }>(`/admin/login-security/sso/${p.id}/test`);
      setTest({ ...test, [p.id]: r });
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function saveOptions(o: Data['options']) {
    try {
      const r = await put<{ affected: number }>('/admin/login-security/sso/options', o);
      toast(o.sso_only ? `Đã bắt buộc đăng nhập SSO — áp dụng cho ${r.affected} tài khoản đã gắn.` : 'Đã bỏ bắt buộc đăng nhập SSO.');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function unlink(l: Link) {
    if (!(await confirmDialog(<>Gỡ gắn tài khoản <b>{l.username}</b> với {l.provider} ({l.email})? Lần đăng nhập SSO sau sẽ khớp lại theo cấu hình.</>, { okText: 'Gỡ gắn' }))) return;
    try { await del(`/admin/login-security/sso/links/${l.provider_id}/${l.user_id}`); toast('Đã gỡ gắn.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }

  const txt = (k: keyof Form, label: string, help?: string, ph?: string) => (
    <label className="fld"><span>{label}</span>
      <input className="inp" data-testid={`sso-f-${k}`} value={(f![k] as string) ?? ''} placeholder={ph} onChange={(e) => set({ [k]: e.target.value } as Partial<Form>)} />
      {help && <span className="muted small">{help}</span>}</label>
  );
  return (
    <div className="page-pad" style={{ maxWidth: 1100, display: 'flex', flexDirection: 'column', gap: 10 }} data-testid="sso-panel">
      <div className="card">
        <div className="muted small">
          Người dùng bấm "Đăng nhập bằng …" ở trang đăng nhập và đăng nhập trên trang của nhà cung cấp (Microsoft 365, Google Workspace, Keycloak…).
          Chỉ khớp tài khoản phần mềm đã tạo sẵn — không tự tạo tài khoản. Xác thực 2 lớp do nhà cung cấp đảm nhận (không hỏi lớp 2 của phần mềm);
          giới hạn IP, tài khoản ngừng / đang khoá vẫn theo phần mềm. Lần đăng nhập đầu gắn tài khoản nhà cung cấp với tài khoản phần mềm; sau đó nhận theo
          liên kết này (đổi email không ảnh hưởng, email bị cấp lại cho người khác cũng không vào được).
        </div>
        <div style={{ marginTop: 8, display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
          <span>Redirect URI (khai báo ở nhà cung cấp):</span>
          <code data-testid="sso-redirect">{d.redirect_uri}</code>
          <button className="btn btn-sm" onClick={() => navigator.clipboard?.writeText(d.redirect_uri).then(() => toast('Đã chép.'))}><Copy size={13} /> Chép</button>
        </div>
        <div style={{ marginTop: 6, display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
          <span>Post logout redirect URI (nếu bật đăng xuất cả nhà cung cấp):</span>
          <code data-testid="sso-post-logout">{d.post_logout_uri}</code>
          <button className="btn btn-sm" onClick={() => navigator.clipboard?.writeText(d.post_logout_uri).then(() => toast('Đã chép.'))}><Copy size={13} /> Chép</button>
        </div>
        {!d.public_base_configured && (
          <div className="einv-bar warn" style={{ marginTop: 8 }} data-testid="sso-base-warn">
            <TriangleAlert size={15} /> Địa chỉ trên lấy theo trình duyệt đang mở. Khi chạy thật, đặt biến môi trường <code>App__PublicBaseUrl</code> (vd https://erp.congty.vn) để địa chỉ cố định.
          </div>
        )}
      </div>

      <div className="card" data-testid="sso-options">
        <div className="card-title">Bắt buộc đăng nhập SSO</div>
        <label className="fld-check" style={{ display: 'flex' }}><input type="checkbox" data-testid="sso-only" checked={d.options.sso_only}
          onChange={(e) => saveOptions({ sso_only: e.target.checked, sso_only_admins: e.target.checked && d.options.sso_only_admins })} />
          Tài khoản đã gắn SSO (nhà cung cấp đang bật) không đăng nhập bằng mật khẩu phần mềm / LDAP</label>
        {d.options.sso_only && (
          <label className="fld-check" style={{ display: 'flex', marginLeft: 22 }}><input type="checkbox" data-testid="sso-only-admins" checked={d.options.sso_only_admins}
            onChange={(e) => saveOptions({ sso_only: true, sso_only_admins: e.target.checked })} />
            Áp dụng cả cho quản trị hệ thống (bỏ chọn để giữ lối vào bằng mật khẩu khi nhà cung cấp gặp sự cố)</label>
        )}
        <div className="muted small" style={{ marginTop: 4 }}>
          Tài khoản chưa từng đăng nhập SSO (chưa gắn) vẫn dùng mật khẩu. Tắt nhà cung cấp hoặc gỡ gắn → tài khoản đó dùng lại mật khẩu.
        </div>
      </div>

      <div className="card">
        <div className="card-title" style={{ display: 'flex', alignItems: 'center' }}>
          Nhà cung cấp đăng nhập
          {!f && <button className="btn btn-sm" style={{ marginLeft: 'auto' }} data-testid="sso-add" onClick={() => setF(blank())}><Plus size={13} /> Thêm</button>}
        </div>
        {d.providers.length === 0 && !f && <div className="muted">Chưa có nhà cung cấp nào.</div>}
        {d.providers.length > 0 && (
          <table className="mini-table">
            <thead><tr><th>Nút đăng nhập</th><th>Loại</th><th>Trạng thái</th><th>Tài khoản đã gắn</th><th>Đăng nhập gần nhất</th><th /></tr></thead>
            <tbody>
              {d.providers.map((p) => (
                <tr key={p.id} data-testid={`sso-row-${p.id}`}>
                  <td>{p.name}{test[p.id] && <div className={'small ' + (test[p.id].ok ? 'muted' : 'text-err')} data-testid={`sso-test-${p.id}`}>{test[p.id].message}</div>}</td>
                  <td>{KIND_SHORT[p.kind]}{p.kind === 'microsoft' && <div className="muted small">{p.tenant}</div>}</td>
                  <td>{p.enabled ? <span className="badge badge-ok">Đang bật</span> : <span className="badge">Tắt</span>}</td>
                  <td>{p.links}</td>
                  <td>{p.last_login_at ? fmtDateTime(p.last_login_at) : '—'}</td>
                  <td style={{ whiteSpace: 'nowrap', textAlign: 'right' }}>
                    <button className="btn btn-sm" title="Kiểm tra cấu hình OpenID" data-testid={`sso-test-btn-${p.id}`} onClick={() => runTest(p)}><PlugZap size={13} /></button>{' '}
                    <button className="btn btn-sm" title="Sửa" data-testid={`sso-edit-${p.id}`} onClick={() => edit(p)}><Pencil size={13} /></button>{' '}
                    <button className="btn btn-sm" title="Xoá" onClick={() => remove(p)}><Trash2 size={13} /></button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {f && (
          <div className="card" style={{ marginTop: 10 }} data-testid="sso-form">
            <div className="card-title">{f.id ? 'Sửa nhà cung cấp' : 'Thêm nhà cung cấp'}</div>
            <div className="form-grid">
              <label className="fld"><span>Loại</span>
                <select className="inp" data-testid="sso-f-kind" value={f.kind} onChange={(e) => set({ kind: e.target.value })}>
                  {d.kinds.map((k) => <option key={k.code} value={k.code}>{k.label}</option>)}
                </select></label>
              {txt('name', 'Chữ trên nút', 'Hiện "Đăng nhập bằng …"', KIND_SHORT[f.kind] === 'OpenID Connect' ? 'SSO' : KIND_SHORT[f.kind])}
              {f.kind === 'microsoft' && txt('tenant', 'Tenant ID', 'Directory (tenant) ID hoặc tên miền tenant — không dùng common / organizations', 'xxxxxxxx-xxxx-…')}
              {f.kind === 'oidc' && txt('authority', 'Authority (Issuer)', 'Địa chỉ có /.well-known/openid-configuration', 'https://id.congty.vn/realms/congty')}
              {txt('client_id', 'Client ID', f.kind === 'microsoft' ? 'Application (client) ID' : undefined)}
              <label className="fld"><span>Client secret</span>
                <input className="inp" type="password" autoComplete="new-password" data-testid="sso-f-client_secret" value={f.client_secret}
                  placeholder={f.has_secret ? '•••••• (để trống = giữ secret đã lưu)' : ''} onChange={(e) => set({ client_secret: e.target.value })} /></label>
              {txt('allowed_domains', 'Tên miền email được phép', f.kind === 'google' ? 'Bắt buộc với Google (vd congty.vn)' : 'Cách nhau dấu phẩy; để trống = mọi tên miền', 'congty.vn')}
              <label className="fld"><span>Khớp tài khoản phần mềm theo</span>
                <select className="inp" data-testid="sso-f-match_by" value={f.match_by} onChange={(e) => set({ match_by: e.target.value })}>
                  {d.match_modes.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}
                </select></label>
              {txt('scopes', 'Scope', undefined, d.default_scopes)}
              <label className="fld"><span>Thứ tự nút</span>
                <input className="inp" type="number" value={f.sort_order} onChange={(e) => set({ sort_order: Number(e.target.value) })} /></label>
            </div>
            <label className="fld-check" style={{ display: 'flex', marginTop: 8 }}><input type="checkbox" data-testid="sso-f-enabled" checked={f.enabled} onChange={(e) => set({ enabled: e.target.checked })} />
              Hiện nút trên trang đăng nhập</label>
            <label className="fld-check" style={{ display: 'flex', marginTop: 4 }}><input type="checkbox" data-testid="sso-f-end_session" checked={f.end_session}
              onChange={(e) => set({ end_session: e.target.checked })} />
              Đăng xuất phần mềm thì đăng xuất cả tài khoản trên nhà cung cấp (nhà cung cấp phải hỗ trợ — Microsoft có, Google không; khai báo Post logout redirect URI)</label>
            <div style={{ display: 'flex', gap: 8, marginTop: 10 }}>
              <button className="btn btn-primary" disabled={busy} data-testid="sso-save" onClick={save}><Save size={14} /> Lưu</button>
              <button className="btn" onClick={() => setF(null)}><X size={14} /> Huỷ</button>
            </div>
          </div>
        )}
      </div>

      <div className="card">
        <div className="card-title">Tài khoản đã gắn ({links.length})</div>
        {links.length === 0 ? <div className="muted">Chưa có ai đăng nhập bằng SSO.</div> : (
          <div style={{ maxHeight: 360, overflow: 'auto' }}>
            <table className="mini-table" data-testid="sso-links">
              <thead><tr><th>Nhà cung cấp</th><th>Tài khoản phần mềm</th><th>Email trên nhà cung cấp</th><th>Gắn lúc</th><th>Đăng nhập gần nhất</th><th /></tr></thead>
              <tbody>
                {links.map((l) => (
                  <tr key={`${l.provider_id}-${l.user_id}`}>
                    <td>{l.provider}</td><td>{l.username} — {l.full_name}</td><td>{l.email}</td><td>{fmtDateTime(l.linked_at)}</td>
                    <td>{l.last_login_at ? fmtDateTime(l.last_login_at) : '—'}</td>
                    <td><button className="btn btn-sm" title="Gỡ gắn" data-testid={`sso-unlink-${l.user_id}`} onClick={() => unlink(l)}><Link2Off size={13} /></button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}
