import { useEffect, useState } from 'react';
import { Bot, Bug, Eraser, Mail, RefreshCw, Save, Search, Trash2 } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { ApiError, errorText, get, post, put, del } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';
import { can } from '../../lib/session';
import { renderMarkdown } from '../assistant/AssistantScreen';

type Group = {
  id: number; kind: string; kind_label: string; exception_type: string; message: string; location: string | null; path: string | null;
  sql_state: string | null; first_at: string; last_at: string; count: number; status: string; status_label: string; reopened_at: string | null; has_ai: boolean;
};
type Stats = { new: number; reviewed: number; fixed: number; ignored: number; last_24h: number };
type ListData = { groups: Group[]; truncated: boolean; stats: Stats };
type EventRow = {
  id: number; ref: string; at: string; method: string | null; path: string | null; status_code: number | null; source: string | null; context: string | null;
  ip: string | null; user_agent: string | null; company: string | null; user: string | null;
};
type Detail = Group & {
  resolution: string | null; status_at: string | null; status_by: string | null; notified_at: string | null; ai_analysis: string | null; ai_model: string | null;
  ai_at: string | null; ai_by: string | null; diagnosis: { cause: string; fix: string }; latest_detail: string | null; events_total: number; events: EventRow[];
};
type Settings = {
  retention_days: number; notify_enabled: boolean; notify_emails: string; notify_company_id: number | null; notify_interval_minutes: number;
  last_notify_at: string | null; last_notify_error: string | null; events_total: number; oldest: string | null; recipients: string[]; recipients_default: boolean;
  mail_company_id: number | null; companies: { id: number; label: string; mail_ready: boolean }[];
};

const STATUSES: [string, string][] = [['new', 'Mới'], ['reviewed', 'Đã xem'], ['fixed', 'Đã sửa'], ['ignored', 'Bỏ qua']];
const KINDS: [string, string][] = [['api', 'API'], ['job', 'Tiến trình nền'], ['web', 'Trình duyệt']];

/** Nhật ký lỗi hệ thống (192): lỗi API / tiến trình nền / trình duyệt gom theo nhóm, phân tích nhanh + AI, email báo quản trị. */
export function ErrorLogScreen() {
  const [kind, setKind] = useState('');
  const [status, setStatus] = useState('open');
  const [from, setFrom] = useState<string | null>(null);
  const [to, setTo] = useState<string | null>(null);
  const [q, setQ] = useState('');
  const [data, setData] = useState<ListData | null>(null);
  const [loading, setLoading] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  const [showSettings, setShowSettings] = useState(false);

  async function load() {
    setLoading(true);
    try {
      setData(await get<ListData>('/admin/error-log/groups', { kind: kind || null, status: status || null, from, to, q: q.trim() || null }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [kind, status]);

  async function test(k: 'api' | 'job') {
    try {
      if (k === 'job') await post('/admin/error-log/test?kind=job');
      else await post('/admin/error-log/test').catch((e) => { if (!(e instanceof ApiError && e.status === 500)) throw e; });
    } catch (e) {
      toast(errorText(e), 'error');
      return;
    }
    toast(k === 'api' ? 'Đã tạo lỗi thử của API.' : 'Đã tạo lỗi thử của tiến trình nền.');
    setTimeout(load, 800);
  }

  const st = data?.stats;
  return (
    <div className="split">
      <div className="toolbar from-inv-bar" style={{ flexWrap: 'wrap' }}>
        <select aria-label="Trạng thái" className="inp" style={{ width: 150 }} value={status} onChange={(e) => setStatus(e.target.value)} data-testid="el-status">
          <option value="open">Chưa xử lý xong</option>
          <option value="">Mọi trạng thái</option>
          {STATUSES.map(([k, l]) => <option key={k} value={k}>{l}</option>)}
        </select>
        <select aria-label="Loại lỗi" className="inp" style={{ width: 150 }} value={kind} onChange={(e) => setKind(e.target.value)} data-testid="el-kind">
          <option value="">Mọi loại lỗi</option>
          {KINDS.map(([k, l]) => <option key={k} value={k}>{l}</option>)}
        </select>
        <label className="tb-field">Lần cuối từ <DateInput value={from} onChange={setFrom} /></label>
        <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label>
        <input className="inp" style={{ width: 230 }} placeholder="Tìm nội dung / vị trí / mã lỗi" value={q} onChange={(e) => setQ(e.target.value)}
          onKeyDown={(e) => e.key === 'Enter' && load()} data-testid="el-q" />
        <button className="btn btn-primary" onClick={load} disabled={loading} data-testid="el-search"><Search size={15} /> Xem</button>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="grow" />
        <button className="btn" onClick={() => setShowSettings((v) => !v)} data-testid="el-settings-toggle"><Mail size={15} /> Cấu hình</button>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 10, maxWidth: 1300 }} tabIndex={0} role="region" aria-label="Chi tiết lỗi">
          {st && (
            <div className="el-stats" data-testid="el-stats">
              <span className="el-stat el-new">Mới <b>{st.new}</b></span>
              <span className="el-stat">Đã xem <b>{st.reviewed}</b></span>
              <span className="el-stat el-fixed">Đã sửa <b>{st.fixed}</b></span>
              <span className="el-stat el-ignored">Bỏ qua <b>{st.ignored}</b></span>
              <span className="muted small">{st.last_24h.toLocaleString('vi-VN')} lần lỗi trong 24 giờ qua</span>
            </div>
          )}
          {showSettings && <SettingsCard onTest={test} />}
          {data && data.groups.length === 0 && <Empty text="Không có lỗi theo điều kiện lọc." />}
          {data && data.groups.length > 0 && (
            <table className="mini-table el-table" data-testid="el-table">
              <thead>
                <tr><th style={{ width: 130 }}>Lần cuối</th><th style={{ width: 110 }}>Loại</th><th>Lỗi</th><th style={{ width: 260 }}>Vị trí / đường dẫn</th>
                  <th style={{ width: 70 }} className="num">Số lần</th><th style={{ width: 90 }}>Trạng thái</th></tr>
              </thead>
              <tbody>
                {data.groups.map((g) => (
                  <tr key={g.id} className="clickable" onClick={() => setOpenId(g.id)} data-testid="el-row">
                    <td>{fmtDateTime(g.last_at)}</td>
                    <td>{g.kind_label}</td>
                    <td><b>{g.exception_type}</b>{g.sql_state ? <span className="muted"> [{g.sql_state}]</span> : null}: {g.message}
                      {g.reopened_at && <span className="badge badge-warn" title={'Mở lại ' + fmtDateTime(g.reopened_at)}>lặp lại sau khi sửa</span>}
                      {g.has_ai && <span className="badge" title="Đã phân tích bằng AI"><Bot size={11} /> AI</span>}</td>
                    <td className="small el-loc">{g.location ?? ''}{g.location && g.path ? <br /> : null}<span className="muted">{g.path ?? ''}</span></td>
                    <td className="num">{g.count.toLocaleString('vi-VN')}</td>
                    <td><span className={'el-badge el-' + g.status}>{g.status_label}</span></td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {data?.truncated && <div className="muted small">Chỉ hiện 500 nhóm lỗi gần nhất — thu hẹp bộ lọc.</div>}
        </div>
      </div>
      {openId !== null && <GroupDialog id={openId} onClose={() => setOpenId(null)} onChanged={load} />}
    </div>
  );
}

function GroupDialog({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const [d, setD] = useState<Detail | null>(null);
  const [status, setStatus] = useState('');
  const [resolution, setResolution] = useState('');
  const [busy, setBusy] = useState(false);
  const [eventDetail, setEventDetail] = useState<{ ref: string; detail: string | null; context: string | null } | null>(null);

  const load = () => get<Detail>(`/admin/error-log/groups/${id}`).then((x) => { setD(x); setStatus(x.status); setResolution(x.resolution ?? ''); })
    .catch((e) => { toast(errorText(e), 'error'); onClose(); });
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id]);

  async function saveStatus() {
    try {
      await put(`/admin/error-log/groups/${id}/status`, { status, resolution: resolution.trim() || null });
      toast('Đã lưu trạng thái.');
      load();
      onChanged();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function analyze() {
    setBusy(true);
    try {
      await post(`/admin/error-log/groups/${id}/analyze`);
      load();
      onChanged();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  async function remove() {
    if (!(await confirmDialog('Xoá nhóm lỗi này cùng mọi lần lỗi đã ghi? Không khôi phục được.', { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/admin/error-log/groups/${id}`);
      toast('Đã xoá nhóm lỗi.');
      onChanged();
      onClose();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function showEvent(ev: EventRow) {
    try {
      const x = await get<{ ref: string; detail: string | null; context: string | null }>(`/admin/error-log/events/${ev.id}`);
      setEventDetail(x);
    } catch (e) { toast(errorText(e), 'error'); }
  }

  return (
    <Dialog title={d ? <>Nhóm lỗi #{d.id} — {d.kind_label}</> : 'Nhóm lỗi'} onClose={onClose} width={1040}
      footer={d && <>
        <button className="btn btn-danger" onClick={remove} data-testid="el-delete"><Trash2 size={14} /> Xoá nhóm</button>
        <span className="grow" />
        <button className="btn" onClick={onClose}>Đóng</button>
      </>}>
      {!d ? <div className="muted">Đang tải…</div> : (
        <div className="el-detail" data-testid="el-detail">
          <div className="el-head">
            <div><b>{d.exception_type}</b>{d.sql_state && <span className="muted"> — mã PostgreSQL {d.sql_state}</span>}</div>
            <div className="el-msg">{d.message}</div>
            <div className="small muted">
              {d.location && <>Vị trí: <code>{d.location}</code> · </>}{d.path && <>Đường dẫn: <code>{d.path}</code> · </>}
              {d.count.toLocaleString('vi-VN')} lần, đầu {fmtDateTime(d.first_at)}, cuối {fmtDateTime(d.last_at)}
              {d.reopened_at && <> · mở lại {fmtDateTime(d.reopened_at)}</>}{d.notified_at && <> · đã báo email {fmtDateTime(d.notified_at)}</>}
            </div>
          </div>

          <div className="card el-dx" data-testid="el-diagnosis">
            <div className="el-sec">Phân tích nhanh</div>
            <div><b>Nguyên nhân:</b> {d.diagnosis.cause}</div>
            <div><b>Cách xử lý:</b> {d.diagnosis.fix}</div>
          </div>

          <div className="card" data-testid="el-ai">
            <div className="el-sec" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              Phân tích bằng AI
              <span className="grow" />
              {can('ai.admin')
                ? <button className="btn btn-sm" onClick={analyze} disabled={busy} data-testid="el-analyze"><Bot size={13} /> {busy ? 'Đang phân tích…' : d.ai_analysis ? 'Phân tích lại' : 'Phân tích bằng AI'}</button>
                : <span className="muted small">Cần quyền quản trị AI</span>}
            </div>
            {d.ai_analysis
              ? <><div className="ai-md">{renderMarkdown(d.ai_analysis)}</div>
                <div className="muted small">{d.ai_model} · {d.ai_at && fmtDateTime(d.ai_at)}{d.ai_by && ` · ${d.ai_by}`}</div></>
              : <div className="muted small">Gửi thông tin lỗi (đã che dữ liệu nhạy cảm theo chính sách AI) tới nhà cung cấp AI để có gợi ý nguyên nhân và cách khắc phục.</div>}
          </div>

          <div className="card el-status">
            <div className="el-sec">Xử lý</div>
            <div style={{ display: 'flex', gap: 8, alignItems: 'flex-start' }}>
              <select className="inp" style={{ width: 130 }} value={status} onChange={(e) => setStatus(e.target.value)} data-testid="el-set-status">
                {STATUSES.map(([k, l]) => <option key={k} value={k}>{l}</option>)}
              </select>
              <textarea className="inp grow" rows={2} placeholder="Ghi chú xử lý (nguyên nhân, đã sửa ở bản nào…)" value={resolution}
                onChange={(e) => setResolution(e.target.value)} maxLength={4000} data-testid="el-resolution" />
              <button className="btn btn-primary" onClick={saveStatus} data-testid="el-save-status"><Save size={14} /> Lưu</button>
            </div>
            {d.status_at && <div className="muted small">Cập nhật {fmtDateTime(d.status_at)}{d.status_by && ` bởi ${d.status_by}`}.
              {d.status === 'fixed' && ' Lỗi xuất hiện lại sẽ tự mở lại (Mới) và báo email.'}</div>}
          </div>

          <div className="el-sec">Các lần lỗi ({d.events_total.toLocaleString('vi-VN')}{d.events_total > d.events.length ? `, hiện ${d.events.length} lần gần nhất` : ''})</div>
          <table className="mini-table small el-table" data-testid="el-events">
            <thead><tr><th style={{ width: 125 }}>Thời điểm</th><th style={{ width: 105 }}>Mã lỗi</th><th>Người dùng</th><th>Đơn vị</th><th>Yêu cầu / nguồn</th><th style={{ width: 110 }}>IP</th></tr></thead>
            <tbody>
              {d.events.map((e) => (
                <tr key={e.id} className="clickable" onClick={() => showEvent(e)} title="Xem chi tiết lần lỗi">
                  <td>{fmtDateTime(e.at)}</td><td><code>{e.ref}</code></td><td>{e.user ?? ''}</td><td>{e.company ?? ''}</td>
                  <td>{e.method ? `${e.method} ` : ''}{e.path ?? e.source ?? ''}{e.status_code ? ` → ${e.status_code}` : ''}{e.context ? <div className="muted">{e.context}</div> : null}</td>
                  <td>{e.ip ?? ''}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {eventDetail
            ? <div><div className="el-sec">Chi tiết lần {eventDetail.ref} <button className="btn btn-sm" onClick={() => setEventDetail(null)}>Đóng</button></div>
              <pre className="el-pre" data-testid="el-event-detail">{eventDetail.detail ?? eventDetail.context ?? '(không có)'}</pre></div>
            : d.latest_detail && <details><summary className="el-sec">Chi tiết lần gần nhất (ngoại lệ + stack)</summary><pre className="el-pre">{d.latest_detail}</pre></details>}
        </div>
      )}
    </Dialog>
  );
}

function SettingsCard({ onTest }: { onTest: (k: 'api' | 'job') => void }) {
  const [s, setS] = useState<Settings | null>(null);
  const [f, setF] = useState({ retention_days: 180, notify_enabled: true, notify_emails: '', notify_company_id: '' as string, notify_interval_minutes: 15 });

  const load = () => get<Settings>('/admin/error-log/settings').then((x) => {
    setS(x);
    setF({ retention_days: x.retention_days, notify_enabled: x.notify_enabled, notify_emails: x.notify_emails, notify_company_id: x.notify_company_id ? String(x.notify_company_id) : '', notify_interval_minutes: x.notify_interval_minutes });
  }).catch((e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);

  async function save() {
    try {
      await put('/admin/error-log/settings', { ...f, notify_company_id: f.notify_company_id ? Number(f.notify_company_id) : null });
      toast('Đã lưu cấu hình nhật ký lỗi.');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function testMail() {
    try {
      const r = await post<{ recipients: string[] }>('/admin/error-log/settings/test-mail');
      toast(`Đã gửi thư thử tới ${r.recipients.join(', ')}.`);
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function purge() {
    if (!(await confirmDialog(<>Xoá ngay các lần lỗi cũ hơn <b>{s?.retention_days} ngày</b>? Không khôi phục được.</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      const r = await post<{ deleted: number }>('/admin/error-log/purge');
      toast(`Đã xoá ${r.deleted} dòng quá hạn.`);
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }

  if (!s) return <div className="card muted">Đang tải cấu hình…</div>;
  const mailCompany = s.companies.find((c) => c.id === s.mail_company_id);
  return (
    <div className="card el-settings" data-testid="el-settings">
      <div className="el-sec">Cấu hình</div>
      <div className="el-form">
        <label>Giữ nhật ký <span><input className="inp" type="number" min={0} max={3650} style={{ width: 80 }} value={f.retention_days}
          onChange={(e) => setF({ ...f, retention_days: Number(e.target.value) })} data-testid="el-days" /> ngày <span className="muted small">(0 = giữ mãi)</span></span></label>
        <label className="el-chk"><input type="checkbox" checked={f.notify_enabled} onChange={(e) => setF({ ...f, notify_enabled: e.target.checked })} data-testid="el-notify" />
          Gửi email khi có lỗi mới (hoặc lỗi đã sửa xuất hiện lại)</label>
        <label>Email nhận <textarea className="inp" rows={2} value={f.notify_emails} onChange={(e) => setF({ ...f, notify_emails: e.target.value })}
          placeholder={'Để trống = gửi người dùng quản trị: ' + (s.recipients_default ? s.recipients.join(', ') || '(chưa ai có email)' : '…')} data-testid="el-emails" /></label>
        <label>Gửi qua cấu hình thư của <select className="inp" value={f.notify_company_id} onChange={(e) => setF({ ...f, notify_company_id: e.target.value })} data-testid="el-mail-company">
          <option value="">Tự chọn — đơn vị đầu tiên đã bật gửi thư</option>
          {s.companies.map((c) => <option key={c.id} value={c.id}>{c.label}{c.mail_ready ? '' : ' (chưa bật gửi thư)'}</option>)}
        </select></label>
        <label>Gửi cách nhau tối thiểu <span><input className="inp" type="number" min={1} max={1440} style={{ width: 80 }} value={f.notify_interval_minutes}
          onChange={(e) => setF({ ...f, notify_interval_minutes: Number(e.target.value) })} /> phút <span className="muted small">(lỗi mới trong khoảng này gộp vào một thư)</span></span></label>
      </div>
      <div className="muted small">
        Đang gửi tới: {s.recipients.length ? s.recipients.join(', ') : <b className="el-err">chưa có người nhận</b>}
        {' · '}thư gửi qua: {mailCompany ? mailCompany.label : <b className="el-err">chưa có đơn vị bật gửi thư</b>}
        {s.last_notify_at && <> · lần gửi cuối {fmtDateTime(s.last_notify_at)}</>}
        {s.last_notify_error && <> · <span className="el-err" data-testid="el-notify-error">lỗi: {s.last_notify_error}</span></>}
        <br />Đang lưu {s.events_total.toLocaleString('vi-VN')} lần lỗi{s.oldest ? `, cũ nhất ${fmtDateTime(s.oldest)}` : ''}.
      </div>
      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
        <button className="btn btn-primary btn-sm" onClick={save} data-testid="el-save-settings"><Save size={13} /> Lưu cấu hình</button>
        <button className="btn btn-sm" onClick={testMail}><Mail size={13} /> Gửi thử</button>
        <button className="btn btn-sm" onClick={purge} disabled={s.retention_days === 0}><Eraser size={13} /> Xoá quá hạn</button>
        <span className="grow" />
        <button className="btn btn-sm" onClick={() => onTest('api')} title="Tạo một lỗi thử để kiểm tra ghi nhật ký / email" data-testid="el-test-api"><Bug size={13} /> Tạo lỗi thử</button>
        <button className="btn btn-sm" onClick={() => onTest('job')} title="Lỗi thử của tiến trình nền"><Bug size={13} /> Lỗi thử tiến trình nền</button>
      </div>
    </div>
  );
}
