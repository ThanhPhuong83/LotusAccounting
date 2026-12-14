import { useEffect, useState } from 'react';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime } from '../../lib/format';

/** Báo cáo hẹn giờ gửi email (202): lịch của báo cáo đang mở — thêm từ điều kiện đang xem, gửi ngay, tạm dừng / bật, lịch sử, xoá. */
type Opt = { code: string; label: string };
export type Schedule = {
  id: number; owner: string; mine: boolean; report_code: string; name: string; request: Record<string, unknown>; period: string; period_label: string;
  format: 'xlsx' | 'pdf'; frequency: 'daily' | 'weekly' | 'monthly'; weekday: number | null; month_day: number | null; hour: number; recipients: string[];
  active: boolean; next_run_at: string | null; last_run_at: string | null; last_status: string | null; last_error: string | null;
};
type List = { items: Schedule[]; periods: Opt[]; frequencies: Opt[] };
type Run = { id: number; at: string; manual: boolean; status: 'sent' | 'failed' | 'paused'; period_from: string | null; period_to: string | null;
  rows: number | null; sent_to: number; error: string | null };

const WEEKDAYS = ['Thứ Hai', 'Thứ Ba', 'Thứ Tư', 'Thứ Năm', 'Thứ Sáu', 'Thứ Bảy', 'Chủ nhật'];
const STATUS: Record<string, string> = { sent: 'Đã gửi', failed: 'Lỗi', paused: 'Tạm dừng (người lập mất quyền)' };

export function when(s: Pick<Schedule, 'frequency' | 'weekday' | 'month_day' | 'hour'>) {
  const h = `${String(s.hour).padStart(2, '0')}:00`;
  return s.frequency === 'daily' ? `Hằng ngày ${h}` : s.frequency === 'weekly' ? `${WEEKDAYS[(s.weekday ?? 1) - 1]} hằng tuần ${h}` : `Ngày ${s.month_day} hằng tháng ${h}`;
}

type Form = { id: number | null; name: string; frequency: string; weekday: number; month_day: number; hour: number; period: string; format: 'xlsx' | 'pdf';
  recipients: string; active: boolean; request: Record<string, unknown> };

export function ReportScheduleDialog({ code, title, current, onClose }: {
  code: string; title: string;
  /** Điều kiện của lần Xem gần nhất (null = chưa Xem — chỉ xem / sửa lịch đã có). */
  current: Record<string, unknown> | null;
  onClose: () => void;
}) {
  const [list, setList] = useState<List | null>(null);
  const [form, setForm] = useState<Form | null>(null);
  const [runs, setRuns] = useState<{ s: Schedule; items: Run[] } | null>(null);
  const [busy, setBusy] = useState(false);
  const load = () => get<List>('/report-schedules', { code }).then(setList, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []); // eslint-disable-line react-hooks/exhaustive-deps

  const fresh = (): Form => ({ id: null, name: title, frequency: 'monthly', weekday: 1, month_day: 1, hour: 7, period: 'prev_month', format: 'xlsx',
    recipients: '', active: true, request: current ?? {} });
  const edit = (s: Schedule): Form => ({ id: s.id, name: s.name, frequency: s.frequency, weekday: s.weekday ?? 1, month_day: s.month_day ?? 1, hour: s.hour,
    period: s.period, format: s.format, recipients: s.recipients.join(', '), active: s.active, request: s.request });
  const body = (f: Form) => ({
    report_code: code, name: f.name, request: f.request, period: f.period, format: f.format, frequency: f.frequency,
    weekday: f.frequency === 'weekly' ? f.weekday : null, month_day: f.frequency === 'monthly' ? f.month_day : null, hour: f.hour,
    recipients: f.recipients.split(/[\s,;]+/).map((x) => x.trim()).filter(Boolean), active: f.active,
  });
  async function save() {
    if (!form) return;
    setBusy(true);
    try {
      const r = await (form.id ? put<{ next_run_at: string | null }>(`/report-schedules/${form.id}`, body(form)) : post<{ next_run_at: string | null }>('/report-schedules', body(form)));
      toast(r.next_run_at ? `Đã lưu lịch — lần gửi kế tiếp ${fmtDateTime(r.next_run_at)}.` : 'Đã lưu lịch (đang tạm dừng).');
      setForm(null);
      await load();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  async function toggle(s: Schedule) {
    try { await put(`/report-schedules/${s.id}`, body({ ...edit(s), active: !s.active })); await load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function runNow(s: Schedule) {
    setBusy(true);
    try {
      const r = await post<{ status: string; rows: number; sent_to: number; error: string | null; from: string; to: string }>(`/report-schedules/${s.id}/run`, {});
      if (r.status === 'sent') toast(`Đã gửi ${r.sent_to} người nhận (${r.rows.toLocaleString('vi-VN')} dòng, ${fmtDate(r.from)} – ${fmtDate(r.to)})${r.error ? ` — lỗi: ${r.error}` : ''}.`);
      else toast(`${STATUS[r.status] ?? r.status}: ${r.error ?? ''}`, 'error');
      await load();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  async function remove(s: Schedule) {
    if (!(await confirmDialog(<>Xoá lịch gửi <b>{s.name}</b>?</>, { okText: 'Xoá', danger: true }))) return;
    try { await del(`/report-schedules/${s.id}`); await load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function history(s: Schedule) {
    try { setRuns({ s, items: await get<Run[]>(`/report-schedules/${s.id}/runs`) }); } catch (e) { toast(errorText(e), 'error'); }
  }

  const set = (p: Partial<Form>) => setForm({ ...form!, ...p });
  return (
    <Dialog title={`Hẹn giờ gửi email: ${title}`} onClose={onClose} width={900}
      footer={<>
        {!form && <button className="btn" disabled={!current} onClick={() => setForm(fresh())} data-testid="rsch-add"
          title={current ? 'Lịch gửi dùng điều kiện, cột, cộng nhóm của lần Xem gần nhất; từ ngày / đến ngày theo kỳ chọn dưới đây' : 'Bấm Xem báo cáo trước'}>
          Thêm lịch từ điều kiện đang xem</button>}
        <span className="grow" />
        <button className="btn btn-primary" onClick={onClose}>Đóng</button>
      </>}>
      <div data-testid="rsch-dialog">
        {form && list && (
          <div className="card" style={{ marginBottom: 12 }} data-testid="rsch-form">
            <div className="el-form" style={{ display: 'grid', gridTemplateColumns: 'repeat(3, minmax(0, 1fr))', gap: 10 }}>
              <label>Tên lịch (tiêu đề thư)<input className="inp" value={form.name} maxLength={150} onChange={(e) => set({ name: e.target.value })} data-testid="rsch-name" /></label>
              <label>Kỳ báo cáo lúc gửi
                <select className="inp" value={form.period} onChange={(e) => set({ period: e.target.value })} data-testid="rsch-period">
                  {list.periods.map((p) => <option key={p.code} value={p.code}>{p.label}</option>)}
                </select></label>
              <label>Tệp đính kèm
                <select className="inp" value={form.format} onChange={(e) => set({ format: e.target.value as 'xlsx' | 'pdf' })} data-testid="rsch-format">
                  <option value="xlsx">Excel</option><option value="pdf">PDF</option>
                </select></label>
              <label>Tần suất
                <select className="inp" value={form.frequency} onChange={(e) => set({ frequency: e.target.value })} data-testid="rsch-frequency">
                  {list.frequencies.map((p) => <option key={p.code} value={p.code}>{p.label}</option>)}
                </select></label>
              {form.frequency === 'weekly' && <label>Ngày trong tuần
                <select className="inp" value={form.weekday} onChange={(e) => set({ weekday: Number(e.target.value) })} data-testid="rsch-weekday">
                  {WEEKDAYS.map((w, i) => <option key={w} value={i + 1}>{w}</option>)}
                </select></label>}
              {form.frequency === 'monthly' && <label>Ngày trong tháng (1–28)
                <input className="inp" type="number" min={1} max={28} value={form.month_day} onChange={(e) => set({ month_day: Number(e.target.value) })} data-testid="rsch-monthday" /></label>}
              <label>Giờ gửi (giờ Việt Nam)
                <select className="inp" value={form.hour} onChange={(e) => set({ hour: Number(e.target.value) })} data-testid="rsch-hour">
                  {Array.from({ length: 24 }, (_, h) => <option key={h} value={h}>{String(h).padStart(2, '0')}:00</option>)}
                </select></label>
              <label style={{ gridColumn: '1 / -1' }}>Gửi tới (email, cách nhau dấu phẩy — tối đa 20)
                <input className="inp" value={form.recipients} onChange={(e) => set({ recipients: e.target.value })} placeholder="ketoantruong@congty.vn, giamdoc@congty.vn" data-testid="rsch-to" /></label>
            </div>
            <label className="small"><input type="checkbox" checked={form.active} onChange={(e) => set({ active: e.target.checked })} /> Đang bật</label>
            <div className="muted small">
              Gửi bằng quyền của bạn: nếu sau này bạn không còn được xem / xuất báo cáo này (hoặc tài khoản bị khoá), lịch tự tạm dừng. Thư gửi qua cấu hình thư điện tử
              của đơn vị. {form.id ? 'Điều kiện báo cáo giữ như lúc lập lịch.' : 'Điều kiện, cột, cộng nhóm, bộ lọc lấy theo lần Xem gần nhất.'}
            </div>
            <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
              <span className="grow" />
              <button className="btn" onClick={() => setForm(null)}>Huỷ</button>
              <button className="btn btn-primary" onClick={save} disabled={busy} data-testid="rsch-save">Lưu lịch</button>
            </div>
          </div>
        )}
        {!list ? <div className="muted">Đang tải…</div> : list.items.length === 0 ? (
          <div className="muted pad">Chưa có lịch gửi nào cho báo cáo này. Bấm Xem báo cáo với điều kiện muốn gửi, rồi "Thêm lịch từ điều kiện đang xem".</div>
        ) : (
          <table className="fs-table" aria-label="Lịch gửi" data-testid="rsch-table">
            <thead><tr><th>Tên lịch</th><th>Thời điểm gửi</th><th>Kỳ</th><th>Gửi tới</th><th>Lần gửi kế tiếp</th><th>Lần gần nhất</th><th /></tr></thead>
            <tbody>
              {list.items.map((s) => (
                <tr key={s.id} data-testid="rsch-row">
                  <td><b>{s.name}</b> <span className="muted small">({s.format === 'pdf' ? 'PDF' : 'Excel'}{s.mine ? '' : ` · ${s.owner}`})</span></td>
                  <td>{when(s)}</td>
                  <td>{s.period_label}</td>
                  <td className="small">{s.recipients.join(', ')}</td>
                  <td>{s.active ? fmtDateTime(s.next_run_at) : <span className="badge badge-warn">Tạm dừng</span>}</td>
                  <td className={s.last_status && s.last_status !== 'sent' ? 'text-err small' : 'small'}>
                    {s.last_run_at ? `${fmtDateTime(s.last_run_at)} · ${STATUS[s.last_status ?? ''] ?? s.last_status}` : ''}{s.last_error ? `: ${s.last_error}` : ''}</td>
                  <td style={{ whiteSpace: 'nowrap' }}>
                    <button className="btn btn-sm" disabled={busy} onClick={() => runNow(s)} data-testid="rsch-run">Gửi ngay</button>{' '}
                    <button className="btn btn-sm" onClick={() => setForm(edit(s))}>Sửa</button>{' '}
                    <button className="btn btn-sm" onClick={() => toggle(s)}>{s.active ? 'Tạm dừng' : 'Bật'}</button>{' '}
                    <button className="btn btn-sm" onClick={() => history(s)}>Lịch sử</button>{' '}
                    <button className="btn btn-sm" onClick={() => remove(s)}>Xoá</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {runs && (
          <div className="card" style={{ marginTop: 12 }} data-testid="rsch-runs">
            <div className="small b">Lịch sử gửi: {runs.s.name}</div>
            {runs.items.length === 0 ? <div className="muted small">Chưa gửi lần nào.</div> : (
              <table className="mini-table">
                <thead><tr><th>Lúc</th><th>Kiểu</th><th>Kỳ</th><th>Kết quả</th><th className="num">Số dòng</th><th className="num">Người nhận</th><th>Lỗi</th></tr></thead>
                <tbody>
                  {runs.items.map((r) => (
                    <tr key={r.id}>
                      <td>{fmtDateTime(r.at)}</td><td>{r.manual ? 'Gửi ngay' : 'Theo lịch'}</td>
                      <td>{r.period_from ? `${fmtDate(r.period_from)} – ${fmtDate(r.period_to)}` : ''}</td>
                      <td className={r.status === 'sent' ? undefined : 'text-err'}>{STATUS[r.status]}</td>
                      <td className="num">{r.rows?.toLocaleString('vi-VN') ?? ''}</td><td className="num">{r.sent_to}</td>
                      <td className="small">{r.error}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        )}
      </div>
    </Dialog>
  );
}
