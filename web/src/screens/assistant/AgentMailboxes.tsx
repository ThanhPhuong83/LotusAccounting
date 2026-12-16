import { useEffect, useState } from 'react';
import { PlugZap, Plus, Trash2 } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, isoToday } from '../../lib/format';

type Box = { id: number; name: string; auth: 'password' | 'microsoft'; host: string; port: number; use_tls: boolean; username: string; has_secret: boolean; tenant_id: string | null; client_id: string | null;
  folder: string; after_read: 'keep' | 'seen' | 'move'; move_to: string | null; since: string; is_active: boolean; last_read_at: string | null; last_error: string | null };
type Form = Omit<Box, 'id' | 'has_secret' | 'last_read_at' | 'last_error'> & { id: number | null; secret: string; has_secret: boolean };

const PRESET: Record<string, Partial<Form>> = {
  gmail: { auth: 'password', host: 'imap.gmail.com', port: 993, use_tls: true },
  microsoft: { auth: 'microsoft', host: 'outlook.office365.com', port: 993, use_tls: true },
  other: { auth: 'password', host: '', port: 993, use_tls: true },
};
const kindOf = (f: { auth: string; host: string }) => (f.auth === 'microsoft' ? 'microsoft' : f.host === 'imap.gmail.com' ? 'gmail' : 'other');
const blank = (): Form => ({ id: null, name: 'Hộp thư hoá đơn', auth: 'password', host: '', port: 993, use_tls: true, username: '', secret: '', has_secret: false, tenant_id: null, client_id: null, folder: 'INBOX',
  after_read: 'keep', move_to: null, since: `${isoToday().slice(0, 8)}01`, is_active: true });

/** Hộp thư nhận hoá đơn của agent Lấy hoá đơn. Mật khẩu chỉ gửi đi, không bao giờ đọc lại được. */
export function AgentMailboxes() {
  const [list, setList] = useState<Box[]>([]);
  const [f, setF] = useState<Form | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const load = () => get<Box[]>('/agents/mailboxes').then(setList, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  const set = (p: Partial<Form>) => setF((x) => (x ? { ...x, ...p } : x));

  async function test(id: number) {
    setBusy(true);
    setErr('');
    try {
      const r = await post<{ messages: number }>(`/agents/mailboxes/${id}/test`, {});
      toast(`Kết nối được. Có ${r.messages} thư từ ngày bắt đầu đọc.`);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function save() {
    if (!f) return;
    setBusy(true);
    setErr('');
    try {
      const { id, has_secret: _has, ...body } = f;
      const r = id ? await put<{ id: number }>(`/agents/mailboxes/${id}`, body) : await post<{ id: number }>('/agents/mailboxes', body);
      await load();
      setF(null);
      await test(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function remove(b: Box) {
    if (!(await confirmDialog(`Xoá hộp thư ${b.username}? Hoá đơn đã lấy vẫn giữ; sổ thư đã đọc của hộp này bị xoá.`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/agents/mailboxes/${b.id}`);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <section data-testid="mailboxes">
      <div className="card-title">Hộp thư nhận hoá đơn {!f && <button className="btn btn-sm" onClick={() => { setErr(''); setF(blank()); }}><Plus size={13} /> Thêm hộp thư</button>}</div>
      {!f && (list.length === 0 ? <p className="muted">Chưa có hộp thư. Nên lập một hộp thư riêng để nhận hoá đơn, không dùng thư cá nhân.</p> : (
        <table className="mini-table">
          <thead><tr><th>Tên</th><th>Địa chỉ</th><th>Thư mục</th><th>Đọc gần nhất</th><th style={{ width: 210 }} /></tr></thead>
          <tbody>{list.map((b) => (
            <tr key={b.id}>
              <td>{b.name}{!b.is_active && <span className="badge"> Đang tắt</span>}</td><td>{b.username}<div className="muted small">{b.host}</div></td><td>{b.folder}</td>
              <td>{b.last_error ? <span className="text-err">{b.last_error}</span> : b.last_read_at ? fmtDateTime(b.last_read_at) : <span className="muted">chưa đọc</span>}</td>
              <td><button className="btn btn-sm" disabled={busy} onClick={() => void test(b.id)}><PlugZap size={13} /> Thử kết nối</button>{' '}
                <button className="btn btn-sm" onClick={() => { setErr(''); setF({ ...b, since: b.since.slice(0, 10), secret: '' }); }}>Sửa</button>{' '}
                <button className="icon-btn" title="Xoá hộp thư" onClick={() => void remove(b)}><Trash2 size={14} /></button></td>
            </tr>))}</tbody>
        </table>))}
      {f && (
        <div className="card">
          <div className="form-grid">
            <label className="fld"><span>Loại hộp thư</span><select className="inp" value={kindOf(f)} data-testid="mailbox-kind" onChange={(e) => set(PRESET[e.target.value])}>
              <option value="other">Máy chủ thư riêng (IMAP)</option><option value="gmail">Gmail / Google Workspace</option><option value="microsoft">Microsoft 365</option></select></label>
            <label className="fld"><span>Tên hộp thư</span><input className="inp" value={f.name} onChange={(e) => set({ name: e.target.value })} /></label>
            <label className="fld"><span>Địa chỉ thư</span><input className="inp" value={f.username} autoComplete="off" placeholder="hoadon@donvi.vn" onChange={(e) => set({ username: e.target.value })} /></label>
            <label className="fld"><span>Máy chủ IMAP</span><input className="inp" value={f.host} onChange={(e) => set({ host: e.target.value })} /></label>
            <label className="fld"><span>Cổng</span><input className="inp" type="number" value={f.port} onChange={(e) => set({ port: Number(e.target.value) })} /></label>
            <label className="fld"><span>{f.auth === 'microsoft' ? 'Khoá bí mật của ứng dụng' : 'Mật khẩu ứng dụng'}</span>
              <input className="inp" type="password" autoComplete="new-password" value={f.secret} placeholder={f.has_secret ? 'Đã lưu — để trống nếu không đổi' : ''} onChange={(e) => set({ secret: e.target.value })} /></label>
            {f.auth === 'microsoft' && <>
              <label className="fld"><span>Mã thư mục (tenant)</span><input className="inp" value={f.tenant_id ?? ''} onChange={(e) => set({ tenant_id: e.target.value })} /></label>
              <label className="fld"><span>Mã ứng dụng (client)</span><input className="inp" value={f.client_id ?? ''} onChange={(e) => set({ client_id: e.target.value })} /></label><span /></>}
            <label className="fld"><span>Thư mục đọc</span><input className="inp" value={f.folder} onChange={(e) => set({ folder: e.target.value })} /></label>
            <label className="fld"><span>Đọc thư từ ngày</span><DateInput value={f.since} onChange={(v) => v && set({ since: v })} /></label>
            <label className="fld"><span>Sau khi lấy được hoá đơn</span><select className="inp" value={f.after_read} onChange={(e) => set({ after_read: e.target.value as Form['after_read'] })}>
              <option value="keep">Giữ nguyên thư</option><option value="seen">Đánh dấu đã đọc</option><option value="move">Chuyển sang thư mục khác</option></select></label>
            {f.after_read === 'move' && <label className="fld"><span>Chuyển đến thư mục</span><input className="inp" value={f.move_to ?? ''} onChange={(e) => set({ move_to: e.target.value })} /></label>}
            <label className="fld fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => set({ is_active: e.target.checked })} /> Đang dùng</label>
          </div>
          <p className="muted small">{kindOf(f) === 'gmail' ? 'Gmail: bật xác minh 2 bước, tạo mật khẩu ứng dụng rồi nhập vào đây; không dùng mật khẩu đăng nhập.'
            : f.auth === 'microsoft' ? 'Microsoft 365: quản trị tạo ứng dụng trong Entra, cấp quyền IMAP.AccessAsApp, đăng ký dịch vụ chính trong Exchange và cho ứng dụng vào đúng hộp thư này.'
              : 'Nên tạo mật khẩu ứng dụng riêng nếu máy chủ thư hỗ trợ. Mật khẩu được mã hoá khi lưu và không hiện lại.'}</p>
          <div className="agent-acts"><button className="btn" disabled={busy} onClick={() => setF(null)}>Huỷ</button>
            <button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="mailbox-save">{busy ? 'Đang thử…' : 'Lưu và thử kết nối'}</button></div>
        </div>)}
      {err && <div className="form-error" data-testid="mailbox-err">{err}</div>}
    </section>
  );
}
