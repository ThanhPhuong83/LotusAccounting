import { Fragment, useEffect, useState } from 'react';
import { Plus, RotateCcw, Save, Send, Trash2 } from 'lucide-react';
import { toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

/**
 * Webhook + nhật ký tích hợp (208): khai webhook theo đơn vị (sự kiện từ nhật ký thay đổi, khoá ký trong biến môi trường máy chủ), gửi thử,
 * lần gửi (thử lại tự động theo nấc, gửi lại tay), nhật ký gọi API bằng khoá.
 */
type Ev = { code: string; label: string; group: string };
type Hook = { id: number; name: string; url: string; events: string[]; secret_env: string | null; is_active: boolean; created_at: string; pending: number; failed: number;
  last_sent_at: string | null; secret_found: boolean };
type Delivery = { id: number; webhook_id: number; webhook_name: string; event: string; change_id: number | null; payload: string; status: 'pending' | 'sent' | 'failed';
  attempts: number; next_attempt_at: string; last_status_code: number | null; last_error: string | null; response: string | null; duration_ms: number | null;
  created_at: string; sent_at: string | null };
type ApiLog = { id: number; key_name: string; key_prefix: string | null; method: string; path: string; status_code: number; duration_ms: number; ip: string | null; at: string };
type Edit = { id?: number; name: string; url: string; events: string[]; secret_env: string; is_active: boolean };
const STATUS: Record<string, string> = { pending: 'Đang chờ', sent: 'Đã gửi', failed: 'Lỗi' };

export function IntegrationScreen() {
  const [tab, setTab] = useState<'hooks' | 'deliveries' | 'api'>('hooks');
  const [events, setEvents] = useState<Ev[]>([]);
  const [hooks, setHooks] = useState<Hook[]>([]);
  const [dels, setDels] = useState<Delivery[]>([]);
  const [apiLog, setApiLog] = useState<ApiLog[]>([]);
  const [edit, setEdit] = useState<Edit | null>(null);
  const [open, setOpen] = useState<number | null>(null);
  const [status, setStatus] = useState('');
  const load = () => {
    get<Hook[]>('/integrations/webhooks').then(setHooks, (e) => toast(errorText(e), 'error'));
    get<Delivery[]>(`/integrations/deliveries${status ? `?status=${status}` : ''}`).then(setDels, () => undefined);
    get<ApiLog[]>('/integrations/api-log').then(setApiLog, () => undefined);
  };
  useEffect(() => { get<Ev[]>('/integrations/events').then(setEvents, () => undefined); }, []);
  useEffect(load, [status]);
  const label = (c: string) => events.find((e) => e.code === c)?.label ?? (c === 'ping' ? 'Gửi thử' : c);

  const save = async () => {
    if (!edit) return;
    const body = { name: edit.name, url: edit.url, events: edit.events, secret_env: edit.secret_env || null, is_active: edit.is_active };
    try {
      if (edit.id) await put(`/integrations/webhooks/${edit.id}`, body); else await post('/integrations/webhooks', body);
      toast('Đã lưu webhook.'); setEdit(null); load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const ping = async (h: Hook) => {
    try {
      const r = await post<{ status: string; status_code: number | null; error: string | null; duration_ms: number }>(`/integrations/webhooks/${h.id}/ping`, {});
      toast(r.status === 'sent' ? `Gửi thử thành công (mã ${r.status_code}, ${r.duration_ms} ms).` : `Gửi thử lỗi: ${r.error}`, r.status === 'sent' ? 'ok' : 'error');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const remove = async (h: Hook) => {
    if (!window.confirm(`Xoá webhook "${h.name}" và các lần gửi của nó?`)) return;
    try { await del(`/integrations/webhooks/${h.id}`); load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const retry = async (d: Delivery) => {
    try {
      const r = await post<{ status: string; error: string | null }>(`/integrations/deliveries/${d.id}/retry`, {});
      toast(r.status === 'sent' ? 'Đã gửi lại thành công.' : `Gửi lại lỗi: ${r.error}`, r.status === 'sent' ? 'ok' : 'error');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const groups = [...new Set(events.map((e) => e.group))];

  return (
    <div className="page-pad">
      <h2 style={{ marginTop: 0 }}>Tích hợp: webhook &amp; nhật ký API</h2>
      <div className="tabs" style={{ display: 'flex', gap: 6, marginBottom: 10 }}>
        {([['hooks', `Webhook (${hooks.length})`], ['deliveries', 'Lần gửi'], ['api', 'Nhật ký gọi API']] as const).map(([k, t]) => (
          <button key={k} className={`btn${tab === k ? ' btn-primary' : ''}`} onClick={() => setTab(k)} data-testid={`int-tab-${k}`}>{t}</button>
        ))}
      </div>

      {tab === 'hooks' && <>
        <div className="muted small" style={{ marginBottom: 8 }}>
          Phần mềm gửi HTTP POST JSON tới địa chỉ nhận khi có sự kiện (lấy từ nhật ký thay đổi — mọi đường sửa đều có). Tiêu đề: X-Erp-Event, X-Erp-Delivery, X-Erp-Timestamp;
          có khoá ký thì thêm X-Erp-Signature = sha256=HMAC-SHA256(khoá, "timestamp.thân"). Bên nhận trả 2xx là thành công; lỗi thì thử lại sau 1 phút, 5 phút, 30 phút, 2 giờ, 6 giờ.
        </div>
        <button className="btn" onClick={() => setEdit({ name: '', url: '', events: [], secret_env: '', is_active: true })} data-testid="int-add"><Plus size={14} /> Thêm webhook</button>
        <table className="grid-table" style={{ marginTop: 8 }} data-testid="int-hooks">
          <thead><tr><th>Tên</th><th>Địa chỉ nhận</th><th>Sự kiện</th><th>Khoá ký</th><th>Bật</th><th>Đang chờ</th><th>Lỗi</th><th>Gửi được lần cuối</th><th style={{ width: 220 }} /></tr></thead>
          <tbody>
            {hooks.length === 0 && <tr><td colSpan={9} className="muted c">Chưa khai webhook.</td></tr>}
            {hooks.map((h) => (
              <tr key={h.id}>
                <td>{h.name}</td><td className="small">{h.url}</td><td className="small">{h.events.map(label).join(', ')}</td>
                <td className="small">{h.secret_env ? <span className={h.secret_found ? undefined : 'text-err'}>{h.secret_env}{h.secret_found ? '' : ' (chưa có trên máy chủ)'}</span> : '—'}</td>
                <td className="c">{h.is_active ? '✓' : ''}</td><td className="r">{h.pending}</td><td className={`r${h.failed ? ' text-err' : ''}`}>{h.failed}</td>
                <td>{h.last_sent_at ? fmtDateTime(h.last_sent_at) : ''}</td>
                <td style={{ whiteSpace: 'nowrap' }}>
                  <button className="btn btn-sm" onClick={() => setEdit({ id: h.id, name: h.name, url: h.url, events: h.events, secret_env: h.secret_env ?? '', is_active: h.is_active })}>Sửa</button>{' '}
                  <button className="btn btn-sm" onClick={() => void ping(h)} disabled={!h.is_active} data-testid="int-ping"><Send size={12} /> Gửi thử</button>{' '}
                  <button className="btn btn-sm" onClick={() => void remove(h)} title="Xoá"><Trash2 size={12} /></button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {edit && (
          <div className="card" style={{ marginTop: 12, padding: 12, maxWidth: 900 }} data-testid="int-edit">
            <div style={{ display: 'grid', gridTemplateColumns: '200px 1fr', gap: '8px 12px', alignItems: 'start' }}>
              <label>Tên</label><input className="inp" aria-label="Tên webhook" value={edit.name} onChange={(e) => setEdit({ ...edit, name: e.target.value })} />
              <label>Địa chỉ nhận</label><input className="inp" aria-label="Địa chỉ nhận" placeholder="https://…" value={edit.url} onChange={(e) => setEdit({ ...edit, url: e.target.value })} />
              <label>Sự kiện</label>
              <div>{groups.map((g) => (
                <div key={g} style={{ marginBottom: 4 }}><b className="small">{g}: </b>
                  {events.filter((e) => e.group === g).map((e) => (
                    <label key={e.code} style={{ marginRight: 12 }}><input type="checkbox" checked={edit.events.includes(e.code)}
                      onChange={() => setEdit({ ...edit, events: edit.events.includes(e.code) ? edit.events.filter((x) => x !== e.code) : [...edit.events, e.code] })} /> {e.label}</label>
                  ))}
                </div>))}
              </div>
              <label>Biến môi trường chứa khoá ký</label>
              <div><input className="inp" aria-label="Biến khoá ký" placeholder="vd WEBHOOK_SECRET (để trống = không ký)" value={edit.secret_env} onChange={(e) => setEdit({ ...edit, secret_env: e.target.value })} />
                <div className="muted small">Khoá không lưu trong CSDL — đặt trong biến môi trường của máy chủ ứng dụng.</div></div>
              <label>Bật</label><label><input type="checkbox" checked={edit.is_active} onChange={(e) => setEdit({ ...edit, is_active: e.target.checked })} /> Bật (tắt thì bỏ các lần đang chờ)</label>
            </div>
            <div style={{ marginTop: 10, display: 'flex', gap: 8 }}>
              <button className="btn btn-primary" onClick={() => void save()} data-testid="int-save"><Save size={14} /> Lưu</button>
              <button className="btn" onClick={() => setEdit(null)}>Huỷ</button>
            </div>
          </div>
        )}
      </>}

      {tab === 'deliveries' && <>
        <select className="inp" aria-label="Trạng thái" value={status} onChange={(e) => setStatus(e.target.value)} style={{ marginBottom: 8 }}>
          <option value="">Mọi trạng thái</option><option value="pending">Đang chờ</option><option value="sent">Đã gửi</option><option value="failed">Lỗi</option>
        </select>
        <table className="grid-table" data-testid="int-deliveries">
          <thead><tr><th>#</th><th>Lúc lập</th><th>Webhook</th><th>Sự kiện</th><th>Trạng thái</th><th>Số lần</th><th>Mã trả về</th><th>Lỗi</th><th>Gửi lúc / lần sau</th><th /></tr></thead>
          <tbody>
            {dels.length === 0 && <tr><td colSpan={10} className="muted c">Chưa có lần gửi.</td></tr>}
            {dels.map((d) => (<Fragment key={d.id}>
              <tr onClick={() => setOpen(open === d.id ? null : d.id)} style={{ cursor: 'pointer' }}>
                <td>{d.id}</td><td style={{ whiteSpace: 'nowrap' }}>{fmtDateTime(d.created_at)}</td><td>{d.webhook_name}</td><td>{label(d.event)}</td>
                <td className={d.status === 'failed' ? 'text-err' : d.status === 'pending' ? 'muted' : undefined}>{STATUS[d.status]}</td><td className="r">{d.attempts}</td>
                <td className="r">{d.last_status_code ?? ''}</td><td className="small">{d.last_error}</td>
                <td style={{ whiteSpace: 'nowrap' }}>{d.sent_at ? fmtDateTime(d.sent_at) : d.status === 'pending' ? `chờ ${fmtDateTime(d.next_attempt_at)}` : ''}</td>
                <td>{d.status !== 'sent' && <button className="btn btn-sm" onClick={(e) => { e.stopPropagation(); void retry(d); }} data-testid="int-retry"><RotateCcw size={12} /> Gửi lại</button>}</td>
              </tr>
              {open === d.id && <tr><td colSpan={10}><pre className="small" style={{ whiteSpace: 'pre-wrap', margin: 0 }}>{JSON.stringify(JSON.parse(d.payload), null, 2)}</pre></td></tr>}
            </Fragment>))}
          </tbody>
        </table>
      </>}

      {tab === 'api' && <>
        <div className="muted small" style={{ marginBottom: 8 }}>Lần gọi API bằng khoá tích hợp (Hệ thống › Khoá API) vào đơn vị này: đường dẫn, mã trả về, thời gian xử lý, IP — không ghi nội dung gửi.</div>
        <table className="grid-table" data-testid="int-api">
          <thead><tr><th>Lúc</th><th>Khoá</th><th>Phương thức</th><th>Đường dẫn</th><th>Mã trả về</th><th>Thời gian (ms)</th><th>IP</th></tr></thead>
          <tbody>
            {apiLog.length === 0 && <tr><td colSpan={7} className="muted c">Chưa có lần gọi.</td></tr>}
            {apiLog.map((l) => (
              <tr key={l.id}>
                <td style={{ whiteSpace: 'nowrap' }}>{fmtDateTime(l.at)}</td><td>{l.key_name}{l.key_prefix ? ` (${l.key_prefix}…)` : ''}</td><td>{l.method}</td><td className="small">{l.path}</td>
                <td className={l.status_code >= 400 ? 'text-err' : undefined}>{l.status_code}</td><td className="r">{l.duration_ms}</td><td>{l.ip}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </>}
    </div>
  );
}
