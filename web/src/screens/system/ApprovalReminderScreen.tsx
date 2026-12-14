import { useEffect, useState } from 'react';
import { Play, Save } from 'lucide-react';
import { toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, fmtMoney } from '../../lib/format';

/**
 * Nhắc duyệt quá hạn (207): lần gửi duyệt chờ một cấp quá số giờ đơn vị đặt → thư nhắc người duyệt cấp đó, nhắc lại, tối đa số lần;
 * báo lên người được chọn sau số lần nhắc. Chỉ trong khung giờ gửi; chạy ngay bỏ qua khung giờ.
 */
type S = { enabled: boolean; overdue_hours: number; repeat_hours: number; max_reminders: number; escalate: boolean; escalate_after: number; escalate_user_ids: number[];
  send_from_hour: number; send_to_hour: number; weekdays_only: boolean };
type U = { id: number; full_name: string; username: string; has_email: boolean };
type Resp = { settings: S; mail_ready: boolean; users: U[]; pending: number; overdue: number };
type Log = { id: number; request_id: number; doc_no: string | null; doc_type: string; amount: number; level: number; levels: number; kind: 'remind' | 'escalate';
  recipients: string | null; status: 'sent' | 'failed' | 'skipped'; error: string | null; trigger: 'auto' | 'manual'; at: string };
const STATUS: Record<string, string> = { sent: 'Đã gửi', failed: 'Lỗi', skipped: 'Bỏ qua' };

export function ApprovalReminderScreen() {
  const [r, setR] = useState<Resp | null>(null);
  const [s, setS] = useState<S | null>(null);
  const [log, setLog] = useState<Log[]>([]);
  const load = () => {
    get<Resp>('/approval-reminders/settings').then((x) => { setR(x); setS(x.settings); }, (e) => toast(errorText(e), 'error'));
    get<Log[]>('/approval-reminders/log').then(setLog, () => undefined);
  };
  useEffect(load, []);
  if (!s || !r) return <div className="page-pad muted">Đang tải…</div>;
  const set = (p: Partial<S>) => setS({ ...s, ...p });
  const num = (v: string) => Number(v) || 0;
  const save = async () => {
    try { await put('/approval-reminders/settings', s); toast('Đã lưu cấu hình nhắc duyệt.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const run = async () => {
    try {
      const x = await post<{ sent: number; failed: number; skipped: number; escalated: number }>('/approval-reminders/run', {});
      toast(`Nhắc ${x.sent}, báo lên ${x.escalated}, lỗi ${x.failed}, bỏ qua ${x.skipped}.`, x.failed > 0 ? 'warn' : 'ok');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const toggleUser = (id: number) => set({ escalate_user_ids: s.escalate_user_ids.includes(id) ? s.escalate_user_ids.filter((x) => x !== id) : [...s.escalate_user_ids, id] });
  const row = (label: string, el: React.ReactNode, hint?: string) => <><label>{label}</label><div>{el}{hint && <div className="muted small">{hint}</div>}</div></>;
  const n = (aria: string, v: number, f: (x: number) => void, w = 60) =>
    <input className="inp" style={{ width: w }} aria-label={aria} value={v} onChange={(e) => f(num(e.target.value))} />;
  return (
    <div className="page-pad" style={{ maxWidth: 1100 }}>
      <h2 style={{ marginTop: 0 }}>Nhắc duyệt quá hạn</h2>
      {!r.mail_ready && <div className="check-strip warn">Chưa bật gửi thư của đơn vị (Hệ thống › Cấu hình gửi thư) — chưa gửi được thư nhắc.</div>}
      <div className="muted" style={{ marginBottom: 8 }} data-testid="ar-summary">
        Đang chờ duyệt: <b>{r.pending}</b> lần gửi, trong đó quá {s.overdue_hours} giờ: <b>{r.overdue}</b>.
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: '220px 1fr', gap: '8px 12px', alignItems: 'start' }}>
        {row('Bật nhắc duyệt', <label><input type="checkbox" checked={s.enabled} onChange={(e) => set({ enabled: e.target.checked })} data-testid="ar-enabled" /> Bật</label>)}
        {row('Quá hạn sau', <span>{n('Quá hạn sau giờ', s.overdue_hours, (x) => set({ overdue_hours: x }))} giờ chờ ở một cấp</span>,
          'Tính từ lúc tới cấp đang chờ (gửi duyệt hoặc cấp trước duyệt xong), theo giờ thực. Thời hạn duyệt do đơn vị tự quy định.')}
        {row('Nhắc lại', <span>sau {n('Nhắc lại sau giờ', s.repeat_hours, (x) => set({ repeat_hours: x }))} giờ, tối đa
          {' '}{n('Số lần nhắc tối đa', s.max_reminders, (x) => set({ max_reminders: x }), 50)} lần mỗi cấp</span>)}
        {row('Báo lên', <div>
          <label><input type="checkbox" checked={s.escalate} onChange={(e) => set({ escalate: e.target.checked })} data-testid="ar-escalate" /> Sau
            {' '}{n('Báo lên sau số lần nhắc', s.escalate_after, (x) => set({ escalate_after: x }), 50)} lần nhắc mà chưa xử lý, gửi thư cho:</label>
          {s.escalate && <div style={{ display: 'flex', flexWrap: 'wrap', gap: '4px 14px', marginTop: 6, maxHeight: 160, overflow: 'auto' }} data-testid="ar-users">
            {r.users.map((u) => (
              <label key={u.id} className={u.has_email ? undefined : 'muted'} title={u.has_email ? undefined : 'Người dùng chưa có email'}>
                <input type="checkbox" checked={s.escalate_user_ids.includes(u.id)} onChange={() => toggleUser(u.id)} /> {u.full_name} ({u.username}){u.has_email ? '' : ' — chưa có email'}
              </label>
            ))}
          </div>}
        </div>, 'Báo một lần mỗi cấp.')}
        {row('Khung giờ gửi', <span>từ {n('Từ giờ', s.send_from_hour, (x) => set({ send_from_hour: x }), 50)} giờ đến {n('Đến giờ', s.send_to_hour, (x) => set({ send_to_hour: x }), 50)} giờ
          {' '}<label style={{ marginLeft: 12 }}><input type="checkbox" checked={s.weekdays_only} onChange={(e) => set({ weekdays_only: e.target.checked })} /> không gửi thứ Bảy, Chủ nhật</label></span>,
          'Giờ Việt Nam. Ngoài khung giờ thư nhắc chờ lượt sau (tác vụ nền chạy mỗi 15 phút).')}
      </div>
      <div style={{ marginTop: 12, display: 'flex', gap: 8 }}>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="ar-save"><Save size={14} /> Lưu</button>
        <button className="btn" onClick={() => void run()} data-testid="ar-run" title="Nhắc ngay các lần quá hạn của đơn vị này, bỏ qua khung giờ"><Play size={14} /> Chạy ngay</button>
      </div>

      <h3>Nhật ký nhắc (500 gần nhất)</h3>
      <table className="grid-table" data-testid="ar-log">
        <thead><tr><th>Lúc</th><th>Loại</th><th>Chứng từ</th><th>Số tiền</th><th>Cấp</th><th>Gửi tới</th><th>Trạng thái</th><th>Lỗi / ghi chú</th><th>Cách chạy</th></tr></thead>
        <tbody>
          {log.length === 0 && <tr><td colSpan={9} className="muted c">Chưa nhắc lần nào.</td></tr>}
          {log.map((l) => (
            <tr key={l.id}>
              <td style={{ whiteSpace: 'nowrap' }}>{fmtDateTime(l.at)}</td><td>{l.kind === 'remind' ? 'Nhắc người duyệt' : 'Báo lên'}</td>
              <td>{l.doc_no ?? `#${l.request_id}`}</td><td className="r">{fmtMoney(l.amount)}</td><td>{l.level}/{l.levels}</td>
              <td className="small">{l.recipients}</td>
              <td className={l.status === 'failed' ? 'text-err' : l.status === 'skipped' ? 'muted' : undefined}>{STATUS[l.status]}</td>
              <td className="small">{l.error}</td><td>{l.trigger === 'manual' ? 'Chạy ngay' : 'Tự động'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
