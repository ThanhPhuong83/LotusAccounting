import { useEffect, useState } from 'react';
import { BookOpen, History, Mail, Play, RefreshCw, Save, ShieldCheck, SlidersHorizontal } from 'lucide-react';
import { Dialog, Empty, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

type Check = { key: string; area: string; level: 'ok' | 'warn' | 'crit'; title: string; message: string };
type Run = {
  id: number; kind: string; started_at: string; finished_at: string; status: string; host: string | null; db_name: string | null; file_path: string | null;
  size_bytes: number | null; tables_count: number | null; rows_total: number | null; files_count: number | null; files_bytes: number | null; files_bad: number | null;
  tables_mismatch: number | null; duration_ms: number | null; backup_run_id: number | null; backup_age_hours: number | null; offsite_status: string | null;
  offsite_note: string | null; disk_free_pct: number | null; message: string | null;
};
type Job = {
  key: string; label: string; description: string; interval_seconds: number; interval_label: string; enabled: boolean; disabled_reason: string | null;
  running: boolean; overdue: boolean; stuck: boolean; last_started_at: string | null; last_finished_at: string | null; last_status: string | null;
  last_items: number | null; last_message: string | null; last_error: string | null; last_ok_at: string | null; last_error_at: string | null;
  consecutive_errors: number; runs_total: number;
  default_interval_seconds: number; default_interval_label: string; custom_interval_seconds: number | null; paused: boolean;
  control_note: string | null; control_at: string | null; control_by: string | null;
};
type Disk = { label: string; path: string; total_bytes: number; free_bytes: number; free_pct: number };
type Status = {
  level: 'ok' | 'warn' | 'crit'; checks: Check[]; backups: Run[]; drills: Run[]; jobs: Job[]; disks: Disk[]; db_size: number; errors_24h: number;
  app_started_at: string; last_check_at: string | null; last_notify_at: string | null; last_notify_error: string | null;
};
type JobRun = {
  id: number; started_at: string; finished_at: string; duration_ms: number; status: string; items: number; message: string | null; error: string | null;
  trigger: string; username: string | null;
};
type Settings = {
  backup_max_age_hours: number; drill_max_age_days: number; offsite_required: boolean; error_spike_24h: number; disk_min_free_pct: number;
  job_error_streak: number; job_runs_keep_days: number; notify_enabled: boolean; notify_emails: string; notify_company_id: number | null; renotify_hours: number;
  updated_at: string | null; recipients: string[]; recipients_default: boolean; mail_company_id: number | null;
  companies: { id: number; label: string; mail_ready: boolean }[];
};

const LEVEL_LABEL = { ok: 'Ổn', warn: 'Cần xem', crit: 'Nghiêm trọng' } as const;

export function size(b: number | null | undefined) {
  if (b == null) return '';
  const u = ['B', 'KB', 'MB', 'GB', 'TB'];
  let v = b, i = 0;
  while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
  return i === 0 ? `${b} B` : `${v.toLocaleString('vi-VN', { maximumFractionDigits: 1 })} ${u[i]}`;
}
const dur = (ms: number | null | undefined) => ms == null ? '' : ms < 1000 ? `${ms} ms` : ms < 60000 ? `${(ms / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} giây` : `${Math.round(ms / 60000)} phút`;
const num = (n: number | null | undefined) => n == null ? '' : n.toLocaleString('vi-VN');

/** Vận hành hệ thống (193): sao lưu / khôi phục thử (script máy chủ ghi), tác vụ nền (chạy ngay, lịch sử), lỗi, ổ đĩa, cảnh báo email. */
export function OpsScreen() {
  const [s, setS] = useState<Status | null>(null);
  const [loading, setLoading] = useState(false);
  const [showSettings, setShowSettings] = useState(false);
  const [showGuide, setShowGuide] = useState(false);
  const [history, setHistory] = useState<Job | null>(null);
  const [control, setControl] = useState<Job | null>(null);

  async function load() {
    setLoading(true);
    try { setS(await get<Status>('/admin/ops/status')); }
    catch (e) { toast(errorText(e), 'error'); }
    finally { setLoading(false); }
  }
  useEffect(() => { load(); }, []);

  async function checkNow() {
    setLoading(true);
    try { await post('/admin/ops/check-now'); toast('Đã kiểm tra và cập nhật cảnh báo.'); await load(); }
    catch (e) { toast(errorText(e), 'error'); setLoading(false); }
  }
  async function runJob(j: Job) {
    try {
      await post(`/admin/ops/jobs/${j.key}/run`);
      toast(`Đã chạy "${j.label}" ở nền — kết quả hiện sau ít giây.`);
      setTimeout(load, 2500);
    } catch (e) { toast(errorText(e), 'error'); }
  }

  const bad = s?.checks.filter((c) => c.level !== 'ok') ?? [];
  return (
    <div className="split">
      <div className="toolbar from-inv-bar" style={{ flexWrap: 'wrap' }}>
        <button className="btn btn-primary" onClick={checkNow} disabled={loading} data-testid="ops-check-now"><ShieldCheck size={15} /> Kiểm tra ngay</button>
        <button className="icon-btn" onClick={load} title="Làm tươi" disabled={loading}><RefreshCw size={16} /></button>
        {s && <span className="muted small">Lần kiểm tra tự động cuối: {s.last_check_at ? fmtDateTime(s.last_check_at) : 'chưa có'} · máy chủ chạy từ {fmtDateTime(s.app_started_at)}</span>}
        <span className="grow" />
        <button className="btn" onClick={() => setShowGuide((v) => !v)} data-testid="ops-guide-toggle"><BookOpen size={15} /> Hướng dẫn cài đặt</button>
        <button className="btn" onClick={() => setShowSettings((v) => !v)} data-testid="ops-settings-toggle"><Mail size={15} /> Ngưỡng &amp; email</button>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 12, maxWidth: 1300 }}>
          {!s ? <div className="muted">Đang tải…</div> : <>
            <div className={'ops-banner ops-' + s.level} data-testid="ops-banner">
              <b>{s.level === 'ok' ? 'Hệ thống vận hành ổn.' : `${bad.length} mục cần xử lý (${bad.filter((c) => c.level === 'crit').length} nghiêm trọng).`}</b>
              {s.last_notify_error && <span className="el-err" data-testid="ops-notify-error"> Gửi email cảnh báo lỗi: {s.last_notify_error}</span>}
            </div>
            <div className="ops-checks" data-testid="ops-checks">
              {s.checks.map((c) => (
                <div key={c.key} className={'ops-check ops-' + c.level} data-testid="ops-check" data-key={c.key} data-level={c.level}>
                  <div className="ops-check-head"><span className={'ops-dot ops-' + c.level} />{c.title}<span className="grow" /><span className="small">{LEVEL_LABEL[c.level]}</span></div>
                  <div className="small">{c.message}</div>
                </div>
              ))}
            </div>

            {showSettings && <SettingsCard onSaved={load} />}
            {showGuide && <GuideCard />}

            <div className="card">
              <div className="el-sec">Tác vụ nền</div>
              <table className="mini-table el-table" data-testid="ops-jobs">
                <thead><tr><th>Tác vụ</th><th style={{ width: 110 }}>Chu kỳ</th><th style={{ width: 110 }}>Trạng thái</th><th style={{ width: 140 }}>Lần chạy cuối</th>
                  <th>Kết quả</th><th style={{ width: 210 }} /></tr></thead>
                <tbody>
                  {s.jobs.map((j) => (
                    <tr key={j.key} data-testid="ops-job" data-key={j.key}>
                      <td><b>{j.label}</b><div className="muted small">{j.description}</div></td>
                      <td className="small">{j.interval_label}
                        {j.custom_interval_seconds != null && <div className="muted" data-testid="ops-custom-interval">riêng · máy chủ {j.default_interval_label}</div>}</td>
                      <td><JobBadge j={j} /></td>
                      <td className="small">{j.last_finished_at ? fmtDateTime(j.last_finished_at) : j.enabled ? <span className="muted">chưa chạy</span> : ''}
                        {j.runs_total > 0 && <div className="muted">đã chạy {num(j.runs_total)} lần</div>}</td>
                      <td className="small">
                        {j.last_status === 'error'
                          ? <span className="el-err">{j.last_error}{j.consecutive_errors > 1 ? ` (${j.consecutive_errors} lần liên tiếp)` : ''}</span>
                          : j.last_message ?? (j.last_status === 'ok' ? <span className="muted">không có việc</span> : '')}
                        {!j.enabled && <span className="muted">Tắt trong cấu hình máy chủ: {j.disabled_reason}</span>}
                        {j.enabled && j.paused && <div className="muted" data-testid="ops-paused-note">Tạm dừng: {j.control_note}{j.control_by ? ` (${j.control_by}${j.control_at ? ', ' + fmtDateTime(j.control_at) : ''})` : ''}</div>}
                      </td>
                      <td style={{ whiteSpace: 'nowrap' }}>
                        <button className="btn btn-sm" onClick={() => runJob(j)} disabled={!j.enabled || j.running} data-testid="ops-run"><Play size={13} /> Chạy ngay</button>{' '}
                        <button className="btn btn-sm" onClick={() => setHistory(j)} data-testid="ops-history"><History size={13} /> Lịch sử</button>{' '}
                        <button className="btn btn-sm" onClick={() => setControl(j)} disabled={!j.enabled} data-testid="ops-control"
                          title={j.enabled ? 'Tạm dừng / đổi chu kỳ' : 'Tắt trong cấu hình máy chủ'}><SlidersHorizontal size={13} /></button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <div className="card">
              <div className="el-sec">Sao lưu CSDL <span className="muted small">(deploy/backup-db.sh ghi sau mỗi lần chạy)</span></div>
              {s.backups.length === 0 ? <Empty text="Chưa ghi nhận bản sao lưu nào — xem Hướng dẫn cài đặt." /> : (
                <table className="mini-table el-table" data-testid="ops-backups">
                  <thead><tr><th style={{ width: 140 }}>Lúc</th><th style={{ width: 90 }}>Kết quả</th><th className="num" style={{ width: 90 }}>Dung lượng</th>
                    <th className="num" style={{ width: 130 }}>Bảng / dòng</th><th className="num" style={{ width: 120 }}>Tệp đính kèm</th><th style={{ width: 110 }}>Chép ra ngoài</th>
                    <th className="num" style={{ width: 80 }}>Ổ trống</th><th className="num" style={{ width: 80 }}>Thời gian</th><th>Tệp / thông báo</th></tr></thead>
                  <tbody>
                    {s.backups.map((r) => (
                      <tr key={r.id} data-testid="ops-backup">
                        <td className="small">{fmtDateTime(r.finished_at)}{r.host && <div className="muted">{r.host}</div>}</td>
                        <td><RunBadge status={r.status} /></td>
                        <td className="num small">{size(r.size_bytes)}</td>
                        <td className="num small">{r.tables_count != null ? `${num(r.tables_count)} / ${num(r.rows_total)}` : ''}</td>
                        <td className="num small">{r.files_count != null ? `${num(r.files_count)} · ${size(r.files_bytes)}` : ''}</td>
                        <td className="small">{r.offsite_status === 'ok' ? <span className="ops-ok-t">Đã chép</span> : r.offsite_status === 'error'
                          ? <span className="el-err" title={r.offsite_note ?? ''}>Lỗi</span> : <span className="muted">Chưa chép</span>}</td>
                        <td className="num small">{r.disk_free_pct != null ? `${r.disk_free_pct}%` : ''}</td>
                        <td className="num small">{dur(r.duration_ms)}</td>
                        <td className="small el-loc">{r.status === 'error' ? <span className="el-err">{r.message}</span> : <span className="muted">{r.file_path}</span>}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>

            <div className="card">
              <div className="el-sec">Khôi phục thử <span className="muted small">(deploy/restore-drill.sh: khôi phục vào CSDL tạm, so số dòng + mã băm tệp, rồi xoá)</span></div>
              {s.drills.length === 0 ? <Empty text="Chưa khôi phục thử lần nào." /> : (
                <table className="mini-table el-table" data-testid="ops-drills">
                  <thead><tr><th style={{ width: 140 }}>Lúc</th><th style={{ width: 90 }}>Kết quả</th><th className="num" style={{ width: 130 }}>Bảng / dòng</th>
                    <th className="num" style={{ width: 100 }}>Bảng lệch</th><th className="num" style={{ width: 130 }}>Tệp kiểm / sai</th><th className="num" style={{ width: 110 }}>Tuổi bản sao lưu</th>
                    <th className="num" style={{ width: 80 }}>Thời gian</th><th>Bản sao lưu / thông báo</th></tr></thead>
                  <tbody>
                    {s.drills.map((r) => (
                      <tr key={r.id} data-testid="ops-drill">
                        <td className="small">{fmtDateTime(r.finished_at)}{r.host && <div className="muted">{r.host}</div>}</td>
                        <td><RunBadge status={r.status} /></td>
                        <td className="num small">{r.tables_count != null ? `${num(r.tables_count)} / ${num(r.rows_total)}` : ''}</td>
                        <td className={'num small' + (r.tables_mismatch ? ' el-err' : '')}>{r.tables_mismatch ?? '—'}</td>
                        <td className={'num small' + (r.files_bad ? ' el-err' : '')}>{r.files_count != null ? `${num(r.files_count)} / ${num(r.files_bad)}` : '—'}</td>
                        <td className="num small">{r.backup_age_hours != null ? `${r.backup_age_hours} giờ` : ''}</td>
                        <td className="num small">{dur(r.duration_ms)}</td>
                        <td className="small el-loc"><span className="muted">{r.file_path}</span>{r.message && <div className={r.status === 'error' ? 'el-err' : ''}>{r.message}</div>}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>

            <div className="card">
              <div className="el-sec">Ổ đĩa máy chủ ứng dụng · CSDL {size(s.db_size)}</div>
              <table className="mini-table el-table" data-testid="ops-disks">
                <thead><tr><th>Dùng cho</th><th>Thư mục</th><th className="num" style={{ width: 110 }}>Còn trống</th><th className="num" style={{ width: 110 }}>Tổng</th><th style={{ width: 200 }} /></tr></thead>
                <tbody>
                  {s.disks.map((d) => (
                    <tr key={d.label}>
                      <td>{d.label}</td><td className="small muted el-loc">{d.path}</td>
                      <td className="num small">{size(d.free_bytes)}</td><td className="num small">{size(d.total_bytes)}</td>
                      <td><div className="ops-bar"><div style={{ width: `${100 - d.free_pct}%` }} className={d.free_pct < 10 ? 'ops-bar-crit' : ''} /></div>
                        <span className="small muted">{d.free_pct}% trống</span></td>
                    </tr>
                  ))}
                </tbody>
              </table>
              <div className="muted small">Ổ của máy chủ CSDL (nếu khác máy) không đo được từ đây — script sao lưu ghi % trống của ổ chứa bản sao lưu.</div>
            </div>
          </>}
        </div>
      </div>
      {history && <JobHistoryDialog job={history} onClose={() => setHistory(null)} />}
      {control && <JobControlDialog job={control} onClose={() => setControl(null)} onSaved={load} />}
    </div>
  );
}

function JobBadge({ j }: { j: Job }) {
  if (!j.enabled) return <span className="el-badge">Tắt</span>;
  if (j.paused && !j.running) return <span className="el-badge el-reviewed" data-testid="ops-paused">Tạm dừng</span>;
  if (j.running) return <span className="el-badge el-reviewed">{j.stuck ? 'Chạy quá lâu' : 'Đang chạy'}</span>;
  if (j.last_status === 'error') return <span className="el-badge el-new">Lỗi</span>;
  if (j.overdue) return <span className="el-badge el-reviewed">Quá hạn</span>;
  if (j.last_status === 'ok') return <span className="el-badge el-fixed">Ổn</span>;
  return <span className="el-badge">Chờ chạy</span>;
}

const UNITS = [['1', 'giây'], ['60', 'phút'], ['3600', 'giờ'], ['86400', 'ngày']] as const;

function splitInterval(sec: number): [number, number] {
  for (const u of [86400, 3600, 60]) if (sec >= u && sec % u === 0) return [sec / u, u];
  return [sec, 1];
}

/** Tạm dừng chạy theo lịch / chu kỳ riêng (213). Chạy tay vẫn được khi tạm dừng. */
function JobControlDialog({ job, onClose, onSaved }: { job: Job; onClose: () => void; onSaved: () => void }) {
  const [paused, setPaused] = useState(job.paused);
  const [custom, setCustom] = useState(job.custom_interval_seconds != null);
  const [n, u] = splitInterval(job.custom_interval_seconds ?? job.default_interval_seconds);
  const [num_, setNum] = useState(n);
  const [unit, setUnit] = useState(u);
  const [note, setNote] = useState(job.control_note ?? '');
  const [busy, setBusy] = useState(false);
  async function save(reset = false) {
    setBusy(true);
    try {
      await put(`/admin/ops/jobs/${job.key}/control`, reset ? { paused: false, interval_seconds: null, note: null }
        : { paused, interval_seconds: custom ? Math.round(num_ * unit) : null, note: note.trim() || null });
      toast(reset ? `"${job.label}" trở về theo cấu hình máy chủ.` : `Đã lưu điều khiển "${job.label}".`);
      onSaved(); onClose();
    } catch (e) { toast(errorText(e), 'error'); }
    finally { setBusy(false); }
  }
  return (
    <Dialog title={`Điều khiển tác vụ — ${job.label}`} onClose={onClose} width={560}
      footer={<>
        <button className="btn" onClick={() => save(true)} disabled={busy} data-testid="ojc-reset">Theo cấu hình máy chủ</button>
        <span className="grow" />
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => save()} disabled={busy} data-testid="ojc-save"><Save size={14} /> Lưu</button>
      </>}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }} data-testid="ojc-form">
        <label className="fld-check"><input type="checkbox" checked={paused} onChange={(e) => setPaused(e.target.checked)} data-testid="ojc-paused" />
          Tạm dừng chạy theo lịch (vẫn chạy tay được; bỏ tạm dừng thì chạy ngay)</label>
        <label className="fld-check"><input type="checkbox" checked={custom} onChange={(e) => setCustom(e.target.checked)} data-testid="ojc-custom" />
          Đặt chu kỳ riêng (cấu hình máy chủ: {job.default_interval_label})</label>
        {custom && (
          <div style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
            <input className="inp" type="number" min={1} style={{ width: 110 }} value={num_} onChange={(e) => setNum(Number(e.target.value))} aria-label="Chu kỳ" data-testid="ojc-num" />
            <select className="inp" style={{ width: 100 }} value={unit} onChange={(e) => setUnit(Number(e.target.value))} aria-label="Đơn vị chu kỳ" data-testid="ojc-unit">
              {UNITS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
            </select>
            <span className="muted small">5 giây – 7 ngày; áp dụng ngay cho lượt đang chờ.</span>
          </div>
        )}
        <label className="fld"><span>Lý do / ghi chú {paused && <b className="el-err">*</b>}</span>
          <input className="inp" maxLength={300} value={note} onChange={(e) => setNote(e.target.value)} data-testid="ojc-note"
            placeholder={paused ? 'Bắt buộc khi tạm dừng — ví dụ: bảo trì máy chủ thư' : ''} /></label>
        <div className="muted small">Thay đổi ghi nhật ký kiểm toán và nhật ký thay đổi. Tác vụ tắt trong cấu hình máy chủ không bật được ở đây.</div>
      </div>
    </Dialog>
  );
}

function RunBadge({ status }: { status: string }) {
  return status === 'ok' ? <span className="el-badge el-fixed">Thành công</span> : <span className="el-badge el-new">Lỗi</span>;
}

function JobHistoryDialog({ job, onClose }: { job: Job; onClose: () => void }) {
  const [rows, setRows] = useState<JobRun[] | null>(null);
  useEffect(() => {
    get<JobRun[]>(`/admin/ops/jobs/${job.key}/runs`).then(setRows).catch((e) => toast(errorText(e), 'error'));
  }, [job.key]);
  return (
    <Dialog title={`Lịch sử chạy — ${job.label}`} onClose={onClose} width={900}
      footer={<><span className="grow" /><button className="btn" onClick={onClose}>Đóng</button></>}>
      <div className="muted small" style={{ marginBottom: 6 }}>
        {job.interval_seconds < 300 ? 'Tác vụ chạy dày: chỉ ghi lần có việc, lần lỗi và lần chạy tay.' : 'Ghi mọi lần chạy.'} Giữ theo cấu hình (mặc định 90 ngày).
      </div>
      {!rows ? <div className="muted">Đang tải…</div> : rows.length === 0 ? <Empty text="Chưa có lần chạy nào được ghi." /> : (
        <table className="mini-table el-table" data-testid="ops-runs">
          <thead><tr><th style={{ width: 140 }}>Bắt đầu</th><th style={{ width: 80 }}>Kết quả</th><th className="num" style={{ width: 70 }}>Số việc</th>
            <th className="num" style={{ width: 80 }}>Thời gian</th><th style={{ width: 110 }}>Chạy bởi</th><th>Nội dung</th></tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id} data-testid="ops-run-row">
                <td className="small">{fmtDateTime(r.started_at)}</td>
                <td><RunBadge status={r.status} /></td>
                <td className="num small">{num(r.items)}</td>
                <td className="num small">{dur(r.duration_ms)}</td>
                <td className="small">{r.trigger === 'manual' ? `Chạy tay${r.username ? ' · ' + r.username : ''}` : 'Theo lịch'}</td>
                <td className="small">{r.error ? <span className="el-err">{r.error}</span> : r.message ?? <span className="muted">không có việc</span>}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Dialog>
  );
}

function SettingsCard({ onSaved }: { onSaved: () => void }) {
  const [s, setS] = useState<Settings | null>(null);
  const [f, setF] = useState({
    backup_max_age_hours: 26, drill_max_age_days: 90, offsite_required: true, error_spike_24h: 20, disk_min_free_pct: 10, job_error_streak: 3,
    job_runs_keep_days: 90, notify_enabled: true, notify_emails: '', notify_company_id: '' as string, renotify_hours: 24,
  });
  const load = () => get<Settings>('/admin/ops/settings').then((x) => {
    setS(x);
    setF({
      backup_max_age_hours: x.backup_max_age_hours, drill_max_age_days: x.drill_max_age_days, offsite_required: x.offsite_required, error_spike_24h: x.error_spike_24h,
      disk_min_free_pct: x.disk_min_free_pct, job_error_streak: x.job_error_streak, job_runs_keep_days: x.job_runs_keep_days, notify_enabled: x.notify_enabled,
      notify_emails: x.notify_emails, notify_company_id: x.notify_company_id ? String(x.notify_company_id) : '', renotify_hours: x.renotify_hours,
    });
  }).catch((e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);

  async function save() {
    try {
      await put('/admin/ops/settings', { ...f, notify_company_id: f.notify_company_id ? Number(f.notify_company_id) : null });
      toast('Đã lưu cấu hình vận hành.');
      load();
      onSaved();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function testMail() {
    try {
      const r = await post<{ recipients: string[] }>('/admin/ops/settings/test-mail');
      toast(`Đã gửi thư thử tới ${r.recipients.join(', ')}.`);
    } catch (e) { toast(errorText(e), 'error'); }
  }
  const n = (k: keyof typeof f, min: number, max: number, unit: string, hint?: string, testid?: string) => (
    <span><input className="inp" type="number" min={min} max={max} style={{ width: 90 }} value={f[k] as number} data-testid={testid}
      onChange={(e) => setF({ ...f, [k]: Number(e.target.value) })} /> {unit}{hint && <span className="muted small"> ({hint})</span>}</span>
  );

  if (!s) return <div className="card muted">Đang tải cấu hình…</div>;
  const mailCompany = s.companies.find((c) => c.id === s.mail_company_id);
  return (
    <div className="card el-settings" data-testid="ops-settings">
      <div className="el-sec">Ngưỡng cảnh báo &amp; email</div>
      <div className="el-form">
        <label>Bản sao lưu cũ nhất cho phép {n('backup_max_age_hours', 1, 720, 'giờ', 'sao lưu hằng đêm: 26 giờ', 'ops-backup-hours')}</label>
        <label className="el-chk"><input type="checkbox" checked={f.offsite_required} onChange={(e) => setF({ ...f, offsite_required: e.target.checked })} />
          Cảnh báo khi bản sao lưu chưa được chép ra ngoài máy chủ</label>
        <label>Khôi phục thử lại sau tối đa {n('drill_max_age_days', 1, 3650, 'ngày')}</label>
        <label>Lỗi hệ thống trong 24 giờ từ {n('error_spike_24h', 1, 1000000, 'lần')}</label>
        <label>Ổ đĩa còn trống dưới {n('disk_min_free_pct', 1, 90, '%')}</label>
        <label>Tác vụ nền lỗi liên tiếp {n('job_error_streak', 1, 100, 'lần', 'từ mức này coi là nghiêm trọng')}</label>
        <label>Giữ lịch sử tác vụ nền {n('job_runs_keep_days', 1, 3650, 'ngày')}</label>
        <label className="el-chk"><input type="checkbox" checked={f.notify_enabled} onChange={(e) => setF({ ...f, notify_enabled: e.target.checked })} data-testid="ops-notify" />
          Gửi email khi có cảnh báo mới / nặng hơn, và khi đã ổn trở lại</label>
        <label>Nhắc lại cảnh báo chưa xử lý sau {n('renotify_hours', 1, 720, 'giờ')}</label>
        <label>Email nhận <textarea className="inp" rows={2} value={f.notify_emails} onChange={(e) => setF({ ...f, notify_emails: e.target.value })} data-testid="ops-emails"
          placeholder={'Để trống = như Nhật ký lỗi hệ thống: ' + (s.recipients_default ? s.recipients.join(', ') || '(chưa ai có email)' : '…')} /></label>
        <label>Gửi qua cấu hình thư của <select className="inp" value={f.notify_company_id} onChange={(e) => setF({ ...f, notify_company_id: e.target.value })}>
          <option value="">Như Nhật ký lỗi hệ thống / đơn vị đầu tiên đã bật gửi thư</option>
          {s.companies.map((c) => <option key={c.id} value={c.id}>{c.label}{c.mail_ready ? '' : ' (chưa bật gửi thư)'}</option>)}
        </select></label>
      </div>
      <div className="muted small">
        Đang gửi tới: {s.recipients.length ? s.recipients.join(', ') : <b className="el-err">chưa có người nhận</b>}
        {' · '}thư gửi qua: {mailCompany ? mailCompany.label : <b className="el-err">chưa có đơn vị bật gửi thư</b>}
        {s.updated_at && <> · sửa lần cuối {fmtDateTime(s.updated_at)}</>}
      </div>
      <div style={{ display: 'flex', gap: 8 }}>
        <button className="btn btn-primary btn-sm" onClick={save} data-testid="ops-save-settings"><Save size={13} /> Lưu cấu hình</button>
        <button className="btn btn-sm" onClick={testMail}><Mail size={13} /> Gửi thử</button>
      </div>
    </div>
  );
}

function GuideCard() {
  return (
    <div className="card ops-guide" data-testid="ops-guide">
      <div className="el-sec">Cài đặt trên máy chủ (quản trị hệ thống làm một lần)</div>
      <ol className="small">
        <li><b>Sao lưu hằng đêm</b> — <code>deploy/install.sh</code> đã cài lịch 01:30. Muốn tự đặt:
          <pre className="el-pre">30 1 * * * root ENV_FILE=/etc/scarletsails-erp/erp.env /usr/local/bin/scarletsails-erp-backup &gt;&gt; /var/log/scarletsails-erp-backup.log 2&gt;&amp;1</pre></li>
        <li><b>Chép ra ngoài máy chủ</b> — thêm <code>OFFSITE_CMD</code> vào dòng lịch trên, vd chép lên kho đối tượng / máy khác:
          <pre className="el-pre">OFFSITE_CMD='rclone copy "$BACKUP_DIR" remote:erp-backup --max-age 1d'</pre>
          Bản nén khoá mã hoá (<code>*_dpkeys_*.tar.gz</code>) nên chép tới nơi chỉ quản trị đọc được.</li>
        <li><b>Khôi phục thử hằng tháng</b> (ngoài giờ; người dùng CSDL cần quyền tạo CSDL: <code>ALTER USER erp CREATEDB;</code>):
          <pre className="el-pre">0 3 1 * * root ENV_FILE=/etc/scarletsails-erp/erp.env /usr/local/bin/scarletsails-erp-restore-drill &gt;&gt; /var/log/scarletsails-erp-backup.log 2&gt;&amp;1</pre></li>
        <li>Mỗi lần chạy, script ghi kết quả vào phần mềm — màn này cảnh báo khi quá hạn hoặc lỗi. Chi tiết: <code>deploy/README.md</code>.</li>
      </ol>
      <div className="muted small">Tác vụ nền bật / tắt / đổi chu kỳ bằng cấu hình máy chủ (biến môi trường trong erp.env, vd <code>EInvoiceSync__IntervalSeconds</code>) rồi khởi động lại dịch vụ.</div>
    </div>
  );
}
