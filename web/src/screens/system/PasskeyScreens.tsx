import { useCallback, useEffect, useState } from 'react';
import { Fingerprint, Pencil, Plus, Save, Trash2, TriangleAlert } from 'lucide-react';
import { Dialog, confirmDialog, promptText, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';
import { createPasskey, passkeyError, passkeySupported, type CreateOptions } from '../../lib/webauthn';

type Pk = { id: number; name: string; created_at: string; last_used_at: string | null; last_ip: string | null; transports: string[]; backup_eligible: boolean; backed_up: boolean };
type Mine = { enabled: boolean; counts_as_mfa: boolean; fresh_minutes: number; max: number; fresh: boolean; passkeys: Pk[] };

const kindOf = (p: { transports: string[]; backup_eligible: boolean }) =>
  p.backup_eligible ? 'Đồng bộ (tài khoản Google / Apple / trình quản lý mật khẩu)'
    : p.transports.some((t) => t === 'usb' || t === 'nfc' || t === 'ble') ? 'Khoá bảo mật rời' : 'Gắn với thiết bị này';

/** Passkey của chính mình (216): thêm (phiên mới đăng nhập), đổi tên, xoá. */
export function MyPasskeysDialog({ onClose }: { onClose: () => void }) {
  const [s, setS] = useState<Mine | null>(null);
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const load = useCallback(() => { get<Mine>('/auth/me/passkeys').then(setS).catch((e) => toast(errorText(e), 'error')); }, []);
  useEffect(load, [load]);

  async function add() {
    setBusy(true);
    try {
      const o = await post<{ public_key: CreateOptions }>('/auth/me/passkeys/options');
      let cred;
      try { cred = await createPasskey(o.public_key); } catch (e) { throw new Error(passkeyError(e)); }
      await post('/auth/me/passkeys', { name: name.trim(), ...cred });
      toast('Đã thêm passkey. Lần sau bấm "Đăng nhập bằng passkey" trên trang đăng nhập.');
      setName('');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function rename(p: Pk) {
    const n = await promptText(<>Tên mới cho passkey <b>{p.name}</b></>, { title: 'Đổi tên passkey', label: 'Tên mới', minLength: 1, maxLength: 100 });
    if (n === null || n.trim() === p.name) return;
    try { await put(`/auth/me/passkeys/${p.id}`, { name: n }); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function remove(p: Pk) {
    if (!(await confirmDialog(<>Xoá passkey <b>{p.name}</b>? Thiết bị đó không đăng nhập được bằng passkey nữa (vẫn đăng nhập bằng mật khẩu). Nên xoá cả passkey trong thiết bị / trình quản lý mật khẩu.</>, { danger: true, okText: 'Xoá' }))) return;
    try { await del(`/auth/me/passkeys/${p.id}`); toast('Đã xoá passkey.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  if (!s) return null;
  const supported = passkeySupported();
  return (
    <Dialog title="Passkey" onClose={onClose} width={760} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div className="page-pad" data-testid="my-passkeys" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
        <div className="check-strip"><span>
          Passkey cho phép đăng nhập không cần mật khẩu: khoá bí mật nằm trên thiết bị của bạn, mỗi lần đăng nhập xác nhận bằng vân tay / khuôn mặt / PIN thiết bị.
          Không lộ được qua trang giả mạo. {s.counts_as_mfa ? 'Đăng nhập bằng passkey không hỏi thêm mã xác thực 2 lớp.' : 'Đăng nhập bằng passkey vẫn hỏi mã xác thực 2 lớp nếu tài khoản phải xác thực 2 lớp.'}
        </span></div>
        {!s.enabled && <div className="check-strip warn" data-testid="pk-disabled">Quản trị chưa bật đăng nhập bằng passkey.</div>}
        {s.enabled && !supported && <div className="check-strip warn">Trình duyệt này không hỗ trợ passkey.</div>}
        {s.enabled && supported && (s.fresh ? (
          <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
            <input className="inp" style={{ width: 280 }} placeholder="Tên passkey (vd Laptop văn phòng)" maxLength={100} value={name}
              onChange={(e) => setName(e.target.value)} data-testid="pk-name" />
            <button className="btn btn-primary" disabled={busy || !name.trim() || s.passkeys.length >= s.max} onClick={add} data-testid="pk-add">
              <Plus size={14} /> Thêm passkey
            </button>
            <span className="muted small">{s.passkeys.length}/{s.max}</span>
          </div>
        ) : (
          <div className="check-strip warn" data-testid="pk-not-fresh">
            Để thêm passkey, hãy đăng xuất rồi đăng nhập lại — chỉ thêm được trong {s.fresh_minutes} phút sau khi đăng nhập (bảo vệ khi lộ phiên đăng nhập).
          </div>
        ))}
        <table className="mini-table" data-testid="pk-list">
          <thead><tr><th>Tên</th><th>Loại</th><th>Thêm lúc</th><th>Dùng lần cuối</th><th /></tr></thead>
          <tbody>
            {s.passkeys.map((p) => (
              <tr key={p.id} data-testid="pk-row">
                <td><Fingerprint size={13} /> {p.name}</td><td>{kindOf(p)}</td><td>{fmtDateTime(p.created_at)}</td>
                <td>{p.last_used_at ? `${fmtDateTime(p.last_used_at)} · ${p.last_ip ?? ''}` : <span className="muted">chưa dùng</span>}</td>
                <td style={{ whiteSpace: 'nowrap' }}>
                  <button className="btn btn-sm" title="Đổi tên" onClick={() => rename(p)}><Pencil size={13} /></button>{' '}
                  <button className="btn btn-sm" title="Xoá" data-testid="pk-del" onClick={() => remove(p)}><Trash2 size={13} /></button>
                </td>
              </tr>
            ))}
            {s.passkeys.length === 0 && <tr><td colSpan={5} className="muted">Chưa có passkey.</td></tr>}
          </tbody>
        </table>
      </div>
    </Dialog>
  );
}

type Settings = { Enabled: boolean; RpId: string | null; RpName: string | null; Origins: string[]; CountsAsMfa: boolean; FreshMinutes: number; UpdatedAt: string | null };
type AdminPk = Pk & { user_id: number; username: string; full_name: string | null };
type Admin = { settings: Settings; passkeys: AdminPk[] };
/** Gợi ý theo trang đang mở (quản trị thường cấu hình ngay trên trang ERP thật). */
const here = () => ({ rp_id: window.location.hostname, origin: window.location.origin });

/** Quản trị passkey (216): bật / tắt, tên miền (RP ID), trang được phép, tính là 2 lớp, thu hồi passkey của người dùng. */
export function PasskeyAdminPanel() {
  const [d, setD] = useState<Admin | null>(null);
  const [f, setF] = useState<{ enabled: boolean; rp_id: string; rp_name: string; origins: string; counts_as_mfa: boolean; fresh_minutes: number } | null>(null);
  const [busy, setBusy] = useState(false);
  const load = useCallback(() => get<Admin>('/admin/login-security/passkeys').then((x) => {
    setD(x);
    const st = x.settings;
    setF({
      enabled: st.Enabled, rp_id: st.RpId ?? here().rp_id, rp_name: st.RpName ?? '',
      origins: (st.Origins.length ? st.Origins : [here().origin]).join('\n'), counts_as_mfa: st.CountsAsMfa, fresh_minutes: st.FreshMinutes,
    });
  }).catch((e) => toast(errorText(e), 'error')), []);
  useEffect(() => { load(); }, [load]);
  if (!d || !f) return null;

  async function save() {
    setBusy(true);
    try {
      const r = await put<{ rp_changed_warning: string | null }>('/admin/login-security/passkeys/settings', {
        enabled: f!.enabled, rp_id: f!.rp_id, rp_name: f!.rp_name, origins: f!.origins.split(/\s+/).filter(Boolean),
        counts_as_mfa: f!.counts_as_mfa, fresh_minutes: f!.fresh_minutes,
      });
      toast(r.rp_changed_warning ?? 'Đã lưu cấu hình passkey.', r.rp_changed_warning ? 'warn' : 'ok');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function revoke(p: AdminPk) {
    if (!(await confirmDialog(<>Thu hồi passkey <b>{p.name}</b> của <b>{p.username}</b>? Thiết bị đó không đăng nhập được bằng passkey nữa.</>, { danger: true, okText: 'Thu hồi' }))) return;
    try { await del(`/admin/login-security/passkeys/${p.id}`); toast('Đã thu hồi passkey.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const set = (x: Partial<typeof f>) => setF({ ...f, ...x });
  const host = here().rp_id;
  const rpMismatch = !!f.rp_id && host !== f.rp_id && !host.endsWith('.' + f.rp_id);
  return (
    <div className="page-pad" style={{ maxWidth: 1100, display: 'flex', flexDirection: 'column', gap: 10 }} data-testid="pk-admin">
      <div className="card">
        <label className="fld-check" style={{ display: 'flex' }}><input type="checkbox" checked={f.enabled} onChange={(e) => set({ enabled: e.target.checked })} data-testid="pka-enabled" />
          Cho đăng nhập bằng passkey (vân tay / khuôn mặt / PIN thiết bị, không cần mật khẩu)</label>
        <div className="muted small" style={{ marginTop: 6 }}>
          Người dùng tự thêm passkey ở menu tài khoản › Passkey. Khoá do đăng nhập sai, giới hạn IP, SSO bắt buộc, phải đổi mật khẩu vẫn áp dụng.
          Passkey luôn đòi xác minh người dùng trên thiết bị.
        </div>
      </div>
      <div className="card">
        <div className="card-title">Tên miền</div>
        <div className="form-grid">
          <label className="fld"><span>RP ID (tên miền gắn passkey)</span>
            <input className="inp" value={f.rp_id} placeholder="erp.congty.vn" onChange={(e) => set({ rp_id: e.target.value })} data-testid="pka-rp" />
            <span className="muted small">Tên miền của trang ERP (hoặc tên miền cha). Đổi sau này thì passkey đã thêm không dùng được nữa.</span></label>
          <label className="fld"><span>Tên hiển thị trên thiết bị</span>
            <input className="inp" value={f.rp_name} placeholder="Scarlet Sails ERP" onChange={(e) => set({ rp_name: e.target.value })} data-testid="pka-name" /></label>
          <label className="fld"><span>Địa chỉ trang web được phép (mỗi dòng một địa chỉ)</span>
            <textarea className="inp" rows={3} value={f.origins} placeholder="https://erp.congty.vn" onChange={(e) => set({ origins: e.target.value })} data-testid="pka-origins" />
            <span className="muted small">Dạng https://ten-mien[:cong], đúng như thanh địa chỉ trình duyệt (http chỉ dùng cho localhost khi thử).</span></label>
        </div>
        {rpMismatch && <div className="einv-bar warn" style={{ marginTop: 8 }}><TriangleAlert size={15} /> Trang đang mở ({host}) không thuộc RP ID {f.rp_id} — không thêm / đăng nhập passkey được từ trang này.</div>}
      </div>
      <div className="card">
        <div className="card-title">Bảo mật</div>
        <label className="fld-check" style={{ display: 'flex' }}><input type="checkbox" checked={f.counts_as_mfa} onChange={(e) => set({ counts_as_mfa: e.target.checked })} data-testid="pka-mfa" />
          Passkey tính là đã qua xác thực 2 lớp (không hỏi thêm mã)</label>
        <div className="muted small">Passkey gồm thiết bị bạn có + vân tay / khuôn mặt / PIN của thiết bị (hai yếu tố, chống trang giả mạo). Bỏ chọn: tài khoản phải xác thực 2 lớp vẫn nhập mã sau passkey.</div>
        <label className="fld" style={{ maxWidth: 360, marginTop: 8 }}><span>Chỉ thêm passkey trong (phút) sau khi đăng nhập</span>
          <input className="inp" type="number" min={1} max={1440} value={f.fresh_minutes} onChange={(e) => set({ fresh_minutes: Number(e.target.value) })} data-testid="pka-fresh" /></label>
      </div>
      <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
        <button className="btn btn-primary" disabled={busy} onClick={save} data-testid="pka-save"><Save size={14} /> Lưu</button>
        {d.settings.UpdatedAt && <span className="muted small">Sửa lần cuối {fmtDateTime(d.settings.UpdatedAt)}</span>}
      </div>
      <div className="card">
        <div className="card-title">Passkey của người dùng ({d.passkeys.length})</div>
        <table className="mini-table" data-testid="pka-list">
          <thead><tr><th>Tài khoản</th><th>Tên passkey</th><th>Loại</th><th>Thêm lúc</th><th>Dùng lần cuối</th><th /></tr></thead>
          <tbody>
            {d.passkeys.map((p) => (
              <tr key={p.id} data-testid="pka-row">
                <td>{p.username}{p.full_name ? ` — ${p.full_name}` : ''}</td><td>{p.name}</td><td>{kindOf(p)}</td><td>{fmtDateTime(p.created_at)}</td>
                <td>{p.last_used_at ? `${fmtDateTime(p.last_used_at)} · ${p.last_ip ?? ''}` : <span className="muted">chưa dùng</span>}</td>
                <td><button className="btn btn-sm" onClick={() => revoke(p)} data-testid="pka-revoke"><Trash2 size={13} /> Thu hồi</button></td>
              </tr>
            ))}
            {d.passkeys.length === 0 && <tr><td colSpan={6} className="muted">Chưa có passkey nào.</td></tr>}
          </tbody>
        </table>
      </div>
    </div>
  );
}
