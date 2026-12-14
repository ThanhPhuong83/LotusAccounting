import { useCallback, useEffect, useState } from 'react';
import { CalendarClock, MessageSquare, Pause, Pencil, Play, Plus, Save, Trash2 } from 'lucide-react';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

/** Lịch hỏi trợ lý AI (220): chạy theo lịch bằng quyền của người lập; đề xuất (nếu có) chờ chính người đó duyệt. */
type Sched = {
  id: number; owner: string; name: string; prompt: string; frequency: 'daily' | 'weekly' | 'monthly'; weekday: number | null; month_day: number | null; hour: number;
  active: boolean; schedule: string; next_run_at: string | null; last_run_at: string | null; last_status: string | null; last_status_label: string | null;
  last_error: string | null; last_conversation_id: number | null; last_actions: number | null; mine: boolean;
  notify: 'none' | 'actions' | 'always'; notify_label: string; last_mail: string | null;
};
type List = { allowed: boolean; max_per_user: number; max_prompt: number; rows: Sched[]; notify_options?: { code: string; label: string }[] };
type Form = { id?: number; name: string; prompt: string; frequency: Sched['frequency']; weekday: number; month_day: number; hour: number; active: boolean; notify: Sched['notify'] };

const DAYS = ['', 'Thứ Hai', 'Thứ Ba', 'Thứ Tư', 'Thứ Năm', 'Thứ Sáu', 'Thứ Bảy', 'Chủ nhật'];
const EMPTY: Form = { name: '', prompt: '', frequency: 'daily', weekday: 1, month_day: 1, hour: 8, active: true, notify: 'actions' };

export function SchedulesDialog({ onClose, onOpenConversation }: { onClose: () => void; onOpenConversation: (id: number) => void }) {
  const [data, setData] = useState<List | null>(null);
  const [form, setForm] = useState<Form | null>(null);
  const [busy, setBusy] = useState(false);
  const load = useCallback(() => get<List>('/assistant/schedules').then(setData, (e) => toast(errorText(e), 'error')), []);
  useEffect(() => { load(); }, [load]);

  const body = (f: Form) => ({
    name: f.name, prompt: f.prompt, frequency: f.frequency, hour: f.hour, active: f.active, notify: f.notify,
    weekday: f.frequency === 'weekly' ? f.weekday : null, month_day: f.frequency === 'monthly' ? f.month_day : null,
  });
  async function save() {
    if (!form) return;
    setBusy(true);
    try {
      if (form.id) await put(`/assistant/schedules/${form.id}`, body(form));
      else await post('/assistant/schedules', body(form));
      toast('Đã lưu lịch.');
      setForm(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function toggle(s: Sched) {
    try {
      await put(`/assistant/schedules/${s.id}`, body({ ...toForm(s), active: !s.active }));
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(s: Sched) {
    if (!(await confirmDialog(<>Xoá lịch <b>{s.name}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/assistant/schedules/${s.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function runNow(s: Sched) {
    setBusy(true);
    try {
      const r = await post<{ status: string; conversation_id: number | null; actions: number; error: string | null }>(`/assistant/schedules/${s.id}/run`, {});
      if (r.status === 'ok') toast(`Đã chạy${r.actions ? ` — ${r.actions} đề xuất chờ bạn duyệt` : ''}.`);
      else toast(r.error ?? 'Không chạy được.', 'error');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const toForm = (s: Sched): Form => ({ id: s.id, name: s.name, prompt: s.prompt, frequency: s.frequency, weekday: s.weekday ?? 1, month_day: s.month_day ?? 1,
    hour: s.hour, active: s.active, notify: s.notify });

  return (
    <Dialog title={<><CalendarClock size={16} /> Lịch hỏi trợ lý</>} onClose={onClose} width={900}>
      <div data-testid="ai-sched">
        <div className="muted small" style={{ marginBottom: 8 }}>
          Trợ lý tự chạy câu hỏi theo lịch (giờ Việt Nam) bằng quyền hiện tại của bạn; mỗi lần là một hội thoại mới tên "[Lịch] …". Nếu trợ lý đề xuất lập chứng từ,
          đề xuất chờ bạn duyệt như khi hỏi trực tiếp — lịch không tự duyệt. Bạn mất quyền dùng trợ lý / bị khoá thì lịch tự tạm dừng.
        </div>
        {data && !data.allowed && <div className="einv-bar warn" data-testid="ai-sched-off">Quản trị chưa bật lịch hỏi trợ lý cho đơn vị này.</div>}
        {form ? (
          <div className="form-grid" data-testid="ai-sched-form">
            <label className="fld"><span>Tên lịch</span><input className="inp" maxLength={150} value={form.name} data-testid="ai-sched-name"
              onChange={(e) => setForm({ ...form, name: e.target.value })} /></label>
            <div className="fld" style={{ display: 'flex', gap: 8, alignItems: 'end' }}>
              <label className="fld" style={{ flex: 1 }}><span>Tần suất</span>
                <select className="inp" value={form.frequency} data-testid="ai-sched-freq" onChange={(e) => setForm({ ...form, frequency: e.target.value as Form['frequency'] })}>
                  <option value="daily">Hằng ngày</option><option value="weekly">Hằng tuần</option><option value="monthly">Hằng tháng</option>
                </select></label>
              {form.frequency === 'weekly' && (
                <label className="fld" style={{ flex: 1 }}><span>Ngày</span>
                  <select className="inp" value={form.weekday} data-testid="ai-sched-weekday" onChange={(e) => setForm({ ...form, weekday: Number(e.target.value) })}>
                    {DAYS.slice(1).map((d, i) => <option key={d} value={i + 1}>{d}</option>)}
                  </select></label>
              )}
              {form.frequency === 'monthly' && (
                <label className="fld" style={{ flex: 1 }}><span>Ngày trong tháng</span>
                  <input className="inp num" type="number" min={1} max={28} value={form.month_day} data-testid="ai-sched-monthday"
                    onChange={(e) => setForm({ ...form, month_day: Number(e.target.value) })} /></label>
              )}
              <label className="fld" style={{ width: 90 }}><span>Giờ</span>
                <input className="inp num" type="number" min={0} max={23} value={form.hour} data-testid="ai-sched-hour"
                  onChange={(e) => setForm({ ...form, hour: Number(e.target.value) })} /></label>
            </div>
            <label className="fld" style={{ gridColumn: '1 / -1' }}><span>Câu hỏi cho trợ lý (tối đa {data?.max_prompt ?? 2000} ký tự)</span>
              <textarea className="inp" rows={4} maxLength={data?.max_prompt ?? 2000} value={form.prompt} data-testid="ai-sched-prompt"
                placeholder="VD: Liệt kê khách hàng có nợ quá hạn trên 30 ngày, tổng số tiền từng khách." onChange={(e) => setForm({ ...form, prompt: e.target.value })} /></label>
            <label className="fld"><span>Gửi email kết quả cho bạn</span>
              <select className="inp" value={form.notify} data-testid="ai-sched-notify" onChange={(e) => setForm({ ...form, notify: e.target.value as Form['notify'] })}>
                {(data?.notify_options ?? [{ code: 'none', label: 'Không gửi email' }, { code: 'actions', label: 'Gửi email khi có đề xuất chờ duyệt' }, { code: 'always', label: 'Gửi email mỗi lần chạy' }])
                  .map((o) => <option key={o.code} value={o.code}>{o.label}</option>)}
              </select>
              <span className="muted small">Thư gửi tới email tài khoản của bạn, qua thư của đơn vị; nội dung gồm câu trả lời của trợ lý (số liệu thật).</span></label>
            <label className="fld-check"><input type="checkbox" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} /> Đang chạy</label>
            <div style={{ display: 'flex', gap: 8, justifyContent: 'end' }}>
              <button className="btn" onClick={() => setForm(null)}>Huỷ</button>
              <button className="btn btn-primary" disabled={busy} onClick={save} data-testid="ai-sched-save"><Save size={14} /> Lưu</button>
            </div>
          </div>
        ) : (
          <>
            <table className="mini-table">
              <thead><tr><th>Lịch</th><th>Câu hỏi</th><th>Chạy</th><th>Lần trước</th><th>Lần tới</th><th /></tr></thead>
              <tbody>
                {(data?.rows ?? []).map((s) => (
                  <tr key={s.id} data-testid={`ai-sched-row-${s.id}`}>
                    <td><b>{s.name}</b>{!s.mine && <div className="muted small">{s.owner}</div>}{!s.active && <div><span className="badge">Tạm dừng</span></div>}</td>
                    <td className="small" style={{ maxWidth: 260 }}>{s.prompt.length > 120 ? s.prompt.slice(0, 120) + '…' : s.prompt}</td>
                    <td className="small">{s.schedule}<div className="muted">{s.notify_label}</div></td>
                    <td className="small" data-testid={`ai-sched-last-${s.id}`}>
                      {s.last_run_at ? fmtDateTime(s.last_run_at) : '—'}{s.last_status_label ? <> · {s.last_status_label}</> : null}
                      {s.last_actions ? <> · <b>{s.last_actions} đề xuất</b></> : null}
                      {s.last_error && <div className="text-err">{s.last_error}</div>}
                      {s.last_mail && <div className={s.last_mail.startsWith('Đã gửi') ? 'muted' : 'text-err'} data-testid={`ai-sched-mail-${s.id}`}>{s.last_mail}</div>}
                      {s.last_conversation_id && s.mine && (
                        <div><button className="link-btn" data-testid={`ai-sched-open-${s.id}`} onClick={() => { onOpenConversation(s.last_conversation_id!); onClose(); }}>
                          <MessageSquare size={12} /> Xem kết quả</button></div>
                      )}
                    </td>
                    <td className="small">{s.active && s.next_run_at ? fmtDateTime(s.next_run_at) : '—'}</td>
                    <td style={{ whiteSpace: 'nowrap' }}>
                      {s.mine && <button className="icon-btn" title="Chạy thử ngay" disabled={busy || !data?.allowed} onClick={() => runNow(s)} data-testid={`ai-sched-run-${s.id}`}><Play size={14} /></button>}
                      <button className="icon-btn" title={s.active ? 'Tạm dừng' : 'Chạy lại'} onClick={() => toggle(s)} data-testid={`ai-sched-toggle-${s.id}`}>
                        {s.active ? <Pause size={14} /> : <Play size={14} />}</button>
                      {s.mine && <button className="icon-btn" title="Sửa" onClick={() => setForm(toForm(s))} data-testid={`ai-sched-edit-${s.id}`}><Pencil size={14} /></button>}
                      <button className="icon-btn" title="Xoá" onClick={() => remove(s)} data-testid={`ai-sched-del-${s.id}`}><Trash2 size={14} /></button>
                    </td>
                  </tr>
                ))}
                {data && data.rows.length === 0 && <tr><td colSpan={6} className="muted">Chưa có lịch.</td></tr>}
              </tbody>
            </table>
            <button className="btn btn-sm" style={{ marginTop: 8 }} disabled={!data?.allowed || (data?.rows.filter((r) => r.mine).length ?? 0) >= (data?.max_per_user ?? 10)}
              onClick={() => setForm({ ...EMPTY })} data-testid="ai-sched-add"><Plus size={13} /> Thêm lịch</button>
          </>
        )}
      </div>
    </Dialog>
  );
}
