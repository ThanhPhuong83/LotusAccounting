import { useCallback, useEffect, useMemo, useState } from 'react';
import { Ban, CheckCircle2, ClipboardList, History, ListPlus, Paperclip, Pencil, Play, Plus, RefreshCw, RotateCcw, Settings, Sparkles, ThumbsDown,
  ThumbsUp, Trash2, Undo2, ExternalLink } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { AttachmentsDialog } from '../../components/Attachments';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Danh mục việc khoá sổ cuối kỳ (163)

type Status = 'todo' | 'in_progress' | 'review' | 'done' | 'na';
type Sev = 'high' | 'warn' | 'info' | 'ok';
export type CloseTask = {
  id: number; sort_order: number; group_name: string; title: string; description: string | null; owner_user_id: number | null; owner_name: string | null;
  approver_user_id: number | null; approver_name: string | null; due_date: string; required: boolean; link_type: 'job' | 'check' | null; link_key: string | null;
  link_title: string | null; link_severity: Sev | null; route: string | null; status: Status; status_label: string; auto: boolean; started_at: string | null;
  completed_at: string | null; completed_by_name: string | null; approved_at: string | null; approved_by_name: string | null; na_reason: string | null;
  note: string | null; template_id: number | null; files: number; depends_on: number[]; depends_on_titles: string[]; blocked: boolean; overdue: boolean;
  mine: boolean; to_approve: boolean;
};
type Period = {
  year: number; month: number; locked: boolean; can_manage: boolean; user_id: number; applicable_templates: number;
  checklist: { id: number; generated_at: string; generated_by_name: string | null } | null;
  summary: { total: number; finished: number; overdue: number; review: number; required_open: number; unassigned: number; mine: number };
  tasks: CloseTask[];
  groups: { group_name: string; total: number; finished: number; overdue: number; review: number }[];
  people: { user_id: number | null; name: string; total: number; finished: number; overdue: number; to_approve: number }[];
};
type Template = {
  id: number; sort_order: number; group_name: string; title: string; description: string | null; owner_user_id: number | null; owner_name: string | null;
  approver_user_id: number | null; approver_name: string | null; frequency: 'monthly' | 'quarterly' | 'yearly'; due_mode: 'workday' | 'calendar';
  due_offset: number; due_day: number | null; due_months: number; required: boolean; link_type: 'job' | 'check' | null; link_key: string | null;
  route: string | null; is_active: boolean; depends_on: number[]; due_text: string; link_title: string | null;
};
type UserLite = { id: number; username: string; full_name: string };
type Links = { jobs: { key: string; title: string }[]; checks: { key: string; title: string }[] };

const STATUS_BADGE: Record<Status, string> = { todo: '', in_progress: 'badge-warn', review: 'badge-info', done: 'badge-ok', na: '' };
const SEV_TEXT: Record<Sev, [string, string]> = { high: ['Chưa đạt', 'text-err'], warn: ['Cần xem', 'text-warn'], info: ['Lưu ý', 'muted'], ok: ['Đạt', 'text-ok'] };
const FREQ: Record<Template['frequency'], string> = { monthly: 'Hằng tháng', quarterly: 'Cuối quý', yearly: 'Cuối năm' };
const WEEK = ['T2', 'T3', 'T4', 'T5', 'T6', 'T7', 'CN'];

function useUsers() {
  const [users, setUsers] = useState<UserLite[]>([]);
  useEffect(() => { get<UserLite[]>('/close/users').then(setUsers, () => undefined); }, []);
  return users;
}
function useLinks() {
  const [links, setLinks] = useState<Links>({ jobs: [], checks: [] });
  useEffect(() => { get<Links>('/close/links').then(setLinks, () => undefined); }, []);
  return links;
}
const userOpts = (users: UserLite[]): ComboOption[] => users.map((u) => ({ value: String(u.id), code: u.username, label: u.full_name }));

function prevMonth() {
  const d = new Date();
  d.setDate(1);
  d.setMonth(d.getMonth() - 1);
  return { year: d.getFullYear(), month: d.getMonth() + 1 };
}

export function CloseChecklistScreen() {
  const [tab, setTab] = useState<'period' | 'templates'>('period');
  const [settings, setSettings] = useState(false);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="cl-tabs">
          <button className={tab === 'period' ? 'on' : ''} onClick={() => setTab('period')}>Danh mục của kỳ</button>
          <button className={tab === 'templates' ? 'on' : ''} onClick={() => setTab('templates')}>Mẫu việc</button>
        </div>
        <span className="grow" />
        {can('close.manage') && <button className="btn" onClick={() => setSettings(true)} data-testid="cl-settings"><Settings size={14} /> Tuỳ chọn</button>}
      </div>
      {tab === 'period' ? <PeriodTab /> : <TemplatesTab />}
      {settings && <SettingsDialog onClose={() => setSettings(false)} />}
    </div>
  );
}

// ---------------------------------------------------------------- danh mục của kỳ

function PeriodTab() {
  const [ym, setYm] = useState(prevMonth);
  const [data, setData] = useState<Period | null>(null);
  const [loading, setLoading] = useState(false);
  const [filter, setFilter] = useState<'all' | 'mine' | 'open' | 'overdue' | 'approve'>('all');
  const [sel, setSel] = useState<CloseTask | null>(null);
  const [acting, setActing] = useState<{ task: CloseTask; action: string } | null>(null);
  const [editing, setEditing] = useState<CloseTask | 'new' | null>(null);
  const [files, setFiles] = useState<CloseTask | null>(null);
  const [events, setEvents] = useState<CloseTask | null>(null);

  const load = useCallback((sync = false) => {
    setLoading(true);
    const req = sync ? post<Period>(`/close/${ym.year}/${ym.month}/sync`) : get<Period>(`/close/${ym.year}/${ym.month}`);
    req.then((r) => { setData(r); setSel((s) => (s ? r.tasks.find((t) => t.id === s.id) ?? null : null)); }, (e) => toast(errorText(e), 'error'))
      .finally(() => setLoading(false));
  }, [ym]);
  useEffect(() => load(), [load]);

  const rows = useMemo(() => (data?.tasks ?? []).filter((t) => {
    const open = t.status !== 'done' && t.status !== 'na';
    switch (filter) {
      case 'mine': return t.mine || t.to_approve;
      case 'open': return open;
      case 'overdue': return t.overdue;
      case 'approve': return t.to_approve;
      default: return true;
    }
  }), [data, filter]);

  const cols = useMemo<Column<CloseTask>[]>(() => [
    { key: 'group_name', title: 'Nhóm', width: 130 },
    { key: 'title', title: 'Việc', width: 280, render: (r) => <span title={r.description ?? undefined}>{r.required ? '' : '(không bắt buộc) '}{r.title}</span> },
    { key: 'owner_name', title: 'Người phụ trách', width: 140, value: (r) => r.owner_name ?? '(Chưa phân công)' },
    { key: 'approver_name', title: 'Người duyệt', width: 130 },
    { key: 'due_date', title: 'Hạn', type: 'date', width: 88, cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'status_label', title: 'Trạng thái', width: 170,
      render: (r) => <span className={'badge ' + STATUS_BADGE[r.status]}>{r.status_label}{r.auto ? ' · tự động' : ''}{r.overdue ? ' · quá hạn' : ''}</span> },
    { key: 'link_title', title: 'Gắn kèm', width: 220,
      render: (r) => r.link_title ? <span>{r.link_title}{r.link_severity && <b className={SEV_TEXT[r.link_severity][1]}> — {SEV_TEXT[r.link_severity][0]}</b>}</span> : '' },
    { key: 'depends_on_titles', title: 'Làm sau', width: 200, value: (r) => r.depends_on_titles.join(', '),
      cellClass: (r) => (r.blocked && r.status !== 'done' && r.status !== 'na' ? 'muted' : undefined) },
    { key: 'completed_by_name', title: 'Người hoàn thành', width: 130, value: (r) => (r.completed_at ? `${r.completed_by_name ?? ''} ${fmtDate(r.completed_at)}` : '') },
    { key: 'approved_by_name', title: 'Người đã duyệt', width: 130, value: (r) => (r.approved_at ? `${r.approved_by_name ?? ''} ${fmtDate(r.approved_at)}` : '') },
    { key: 'files', title: 'Tệp', type: 'number', width: 50 },
    { key: 'note', title: 'Ghi chú / lý do', width: 220, value: (r) => r.na_reason ?? r.note ?? '' },
  ], []);

  const t = sel;
  const locked = !!data?.locked;
  const manage = !!data?.can_manage;
  const uid = data?.user_id;
  const doer = !!t && (t.owner_user_id === uid || manage);
  const isApprover = !!t && t.approver_user_id === uid;
  const act = (action: string) => t && setActing({ task: t, action });

  async function generate() {
    try {
      const r = await post<{ added: number }>(`/close/${ym.year}/${ym.month}/generate`);
      toast(r.added > 0 ? `Đã thêm ${r.added} việc từ mẫu.` : 'Danh mục đã có đủ việc của mẫu.');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function removeChecklist() {
    if (!(await confirmDialog(`Xoá danh mục khoá sổ tháng ${ym.month}/${ym.year} (cả nhật ký, tệp đính kèm của các việc)?`, { danger: true }))) return;
    try { await del(`/close/${ym.year}/${ym.month}`); toast('Đã xoá danh mục.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function removeTask() {
    if (!t || !(await confirmDialog(`Xoá việc "${t.title}" khỏi danh mục kỳ này?`, { danger: true }))) return;
    try { await del(`/close/tasks/${t.id}`); toast('Đã xoá việc.'); setSel(null); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function quick(action: string) {
    if (!t) return;
    try { await post(`/close/tasks/${t.id}/action`, { action, note: null }); load(); } catch (e) { toast(errorText(e), 'error'); }
  }

  const s = data?.summary;
  const pct = s && s.total > 0 ? Math.round((s.finished * 100) / s.total) : 0;
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Kỳ
          <input className="inp" type="month" value={`${ym.year}-${String(ym.month).padStart(2, '0')}`} data-testid="cl-month"
            onChange={(e) => { const [y, m] = e.target.value.split('-').map(Number); if (y && m) { setYm({ year: y, month: m }); setSel(null); } }} />
        </label>
        <div className="seg" data-testid="cl-filter">
          {([['all', 'Tất cả'], ['mine', 'Việc của tôi'], ['open', 'Chưa xong'], ['overdue', 'Quá hạn'], ['approve', 'Chờ tôi duyệt']] as const).map(([k, l]) => (
            <button key={k} className={filter === k ? 'on' : ''} onClick={() => setFilter(k)}>{l}</button>))}
        </div>
        <span className="grow" />
        {manage && <button className="btn btn-primary" onClick={() => void generate()} data-testid="cl-generate">
          <ListPlus size={14} /> {data?.checklist ? 'Thêm việc mới của mẫu' : 'Sinh danh mục từ mẫu'}</button>}
        {manage && data?.checklist && <button className="btn" onClick={() => setEditing('new')} data-testid="cl-add"><Plus size={14} /> Thêm việc</button>}
        <button className="btn" onClick={() => load(true)} disabled={!data?.checklist || locked} title="Cập nhật việc gắn nghiệp vụ / mục kiểm tra theo số liệu hiện tại"
          data-testid="cl-sync"><RefreshCw size={14} /> Cập nhật từ hệ thống</button>
        {manage && data?.checklist && <button className="icon-btn" onClick={() => void removeChecklist()} title="Xoá danh mục của kỳ"><Trash2 size={16} /></button>}
      </div>
      <div className="pad small" data-testid="cl-summary">
        {!data ? (loading ? 'Đang tải…' : '') : !data.checklist ? (
          <span className="muted">Tháng {ym.month}/{ym.year} chưa có danh mục khoá sổ. {data.applicable_templates > 0
            ? `${data.applicable_templates} mẫu việc áp dụng cho tháng này${manage ? ' — bấm Sinh danh mục từ mẫu.' : '.'}`
            : 'Chưa có mẫu việc áp dụng — khai ở tab Mẫu việc.'}</span>
        ) : (
          <span>
            <b>{s!.finished}/{s!.total} việc xong ({pct}%)</b>
            {' · '}<span className={s!.overdue > 0 ? 'text-err' : ''}>{s!.overdue} quá hạn</span>
            {' · '}{s!.review} chờ duyệt · {s!.required_open} việc bắt buộc còn mở{s!.unassigned > 0 ? ` · ${s!.unassigned} chưa phân công` : ''}
            {' · '}việc của tôi: {s!.mine}
            {locked ? <b> · Tháng đã khoá sổ — chỉ xem</b> : s!.required_open === 0 ? <b className="text-ok"> · Sẵn sàng khoá sổ</b> : ''}
            <span className="muted"> · Sinh ngày {fmtDateTime(data.checklist.generated_at)}{data.checklist.generated_by_name ? ` bởi ${data.checklist.generated_by_name}` : ''}</span>
          </span>
        )}
      </div>
      <div className="toolbar" style={{ paddingTop: 0 }}>
        <button className="btn btn-sm" disabled={locked || !t || !doer || t.status !== 'todo'} onClick={() => void quick('start')} data-testid="cl-start"><Play size={13} /> Bắt đầu</button>
        <button className="btn btn-sm" disabled={locked || !t || !doer || (t.status !== 'todo' && t.status !== 'in_progress')} onClick={() => act('complete')} data-testid="cl-complete">
          <CheckCircle2 size={13} /> {t?.approver_user_id ? 'Hoàn thành, gửi duyệt' : 'Hoàn thành'}</button>
        <button className="btn btn-sm" disabled={locked || !t || !isApprover || t.status !== 'review'} onClick={() => act('approve')} data-testid="cl-approve"><ThumbsUp size={13} /> Duyệt</button>
        <button className="btn btn-sm" disabled={locked || !t || !isApprover || t.status !== 'review'} onClick={() => act('reject')} data-testid="cl-reject"><ThumbsDown size={13} /> Trả lại</button>
        <button className="btn btn-sm" disabled={locked || !t || !(doer || isApprover) || (t.status !== 'done' && t.status !== 'review')} onClick={() => act('reopen')} data-testid="cl-reopen">
          <RotateCcw size={13} /> Mở lại</button>
        {manage && <button className="btn btn-sm" disabled={!t || (t.status !== 'todo' && t.status !== 'in_progress')} onClick={() => act('na')} data-testid="cl-na"><Ban size={13} /> Không áp dụng</button>}
        {manage && t?.status === 'na' && <button className="btn btn-sm" onClick={() => void quick('restore')}><Undo2 size={13} /> Bỏ không áp dụng</button>}
        {manage && <button className="btn btn-sm" disabled={!t} onClick={() => t && setEditing(t)} data-testid="cl-edit"><Pencil size={13} /> Sửa</button>}
        {manage && <button className="btn btn-sm" disabled={!t} onClick={() => void removeTask()}><Trash2 size={13} /> Xoá</button>}
        <span className="grow" />
        <button className="btn btn-sm" disabled={!t?.route} onClick={() => t?.route && (window.location.hash = '#/' + t.route)} title="Mở màn xử lý việc này"><ExternalLink size={13} /> Màn xử lý</button>
        <button className="btn btn-sm" disabled={!t} onClick={() => t && setFiles(t)} data-testid="cl-files"><Paperclip size={13} /> Tệp ({t?.files ?? 0})</button>
        <button className="btn btn-sm" disabled={!t} onClick={() => t && setEvents(t)} data-testid="cl-events"><History size={13} /> Nhật ký</button>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
          rowClass={(r) => (r.status === 'done' || r.status === 'na' ? 'muted' : undefined)}
          onOpen={(r) => manage && setEditing(r)} storageKey="gl/close-checklist" exportName="Danh muc khoa so"
          emptyText={data?.checklist ? 'Không có việc theo bộ lọc' : 'Chưa có danh mục của kỳ'} />
      </div>
      {data?.checklist && (
        <div className="split-bottom" style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) minmax(0, 1fr)', gap: 12, padding: 8, alignItems: 'start',
          alignContent: 'start', overflow: 'auto' }}>
          <table className="lines-table" data-testid="cl-groups">
            <thead><tr><th>Nhóm</th><th>Xong / tổng</th><th>Quá hạn</th><th>Chờ duyệt</th></tr></thead>
            <tbody>{data.groups.map((g) => (
              <tr key={g.group_name}><td>{g.group_name}</td><td className="num">{g.finished}/{g.total}</td>
                <td className={'num' + (g.overdue > 0 ? ' text-err' : '')}>{g.overdue || ''}</td><td className="num">{g.review || ''}</td></tr>))}</tbody>
          </table>
          <table className="lines-table" data-testid="cl-people">
            <thead><tr><th>Người phụ trách</th><th>Xong / tổng</th><th>Quá hạn</th><th>Chờ người này duyệt</th></tr></thead>
            <tbody>{data.people.map((p) => (
              <tr key={p.user_id ?? 0}><td>{p.name}</td><td className="num">{p.finished}/{p.total}</td>
                <td className={'num' + (p.overdue > 0 ? ' text-err' : '')}>{p.overdue || ''}</td><td className="num">{p.to_approve || ''}</td></tr>))}</tbody>
          </table>
        </div>
      )}
      {acting && <ActionDialog task={acting.task} action={acting.action} onClose={() => setActing(null)} onDone={() => { setActing(null); load(); }} />}
      {editing && data?.checklist && <TaskDialog row={editing === 'new' ? null : editing} year={ym.year} month={ym.month} tasks={data.tasks}
        onClose={() => setEditing(null)} onDone={() => { setEditing(null); load(); }} />}
      {files && <AttachmentsDialog voucherId={files.id} owner="close_task" title={files.title} onClose={() => setFiles(null)} onChanged={() => load()} />}
      {events && <EventsDialog task={events} onClose={() => setEvents(null)} />}
    </>
  );
}

const ACTION_TEXT: Record<string, { title: string; label: string; need: boolean; ok: string }> = {
  complete: { title: 'Hoàn thành việc', label: 'Ghi chú / giải trình (bắt buộc khi mục gắn kèm chưa đạt)', need: false, ok: 'Hoàn thành' },
  approve: { title: 'Duyệt việc', label: 'Ý kiến (nếu có)', need: false, ok: 'Duyệt' },
  reject: { title: 'Trả lại việc', label: 'Lý do trả lại', need: true, ok: 'Trả lại' },
  reopen: { title: 'Mở lại việc', label: 'Lý do mở lại (các việc làm sau đã hoàn thành cũng mở lại theo)', need: true, ok: 'Mở lại' },
  na: { title: 'Không áp dụng', label: 'Lý do không áp dụng kỳ này', need: true, ok: 'Đánh dấu không áp dụng' },
};

function ActionDialog({ task, action, onClose, onDone }: { task: CloseTask; action: string; onClose: () => void; onDone: () => void }) {
  const a = ACTION_TEXT[action];
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function save() {
    setBusy(true);
    try {
      const r = await post<{ status: Status }>(`/close/tasks/${task.id}/action`, { action, note: note.trim() || null });
      toast(r.status === 'review' ? 'Đã hoàn thành — chờ người duyệt.' : 'Đã cập nhật việc.');
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`${a.title}: ${task.title}`} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow" data-testid="cl-act-err">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || (a.need && !note.trim())} onClick={() => void save()} data-testid="cl-act-save">{a.ok}</button></>}>
      {task.description && <div className="muted small" style={{ marginBottom: 6 }}>{task.description}</div>}
      {task.link_title && <div className="small" style={{ marginBottom: 6 }}>{task.link_title}
        {task.link_severity && <b className={SEV_TEXT[task.link_severity][1]}> — {SEV_TEXT[task.link_severity][0]}</b>}</div>}
      <label className="fld"><span>{a.label}{a.need && <i className="req">*</i>}</span>
        <textarea className="inp" rows={3} maxLength={2000} value={note} onChange={(e) => setNote(e.target.value)} data-testid="cl-act-note" /></label>
    </Dialog>
  );
}

function EventsDialog({ task, onClose }: { task: CloseTask; onClose: () => void }) {
  type Ev = { id: number; at: string; user_name: string; action: string; from_status: string | null; to_status: string | null; note: string | null };
  const [rows, setRows] = useState<Ev[]>([]);
  useEffect(() => { get<Ev[]>(`/close/tasks/${task.id}/events`).then(setRows, (e) => toast(errorText(e), 'error')); }, [task]);
  return (
    <Dialog title={<><History size={17} /> Nhật ký: {task.title}</>} onClose={onClose} width={760} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <table className="lines-table" data-testid="cl-events-table">
        <thead><tr><th style={{ width: 130 }}>Lúc</th><th style={{ width: 140 }}>Người</th><th style={{ width: 200 }}>Trạng thái</th><th>Ghi chú</th></tr></thead>
        <tbody>{rows.map((r) => (
          <tr key={r.id}><td>{fmtDateTime(r.at)}</td><td>{r.user_name}</td>
            <td>{r.from_status || r.to_status ? `${r.from_status ?? ''} → ${r.to_status ?? ''}` : r.action}</td><td>{r.note}</td></tr>))}</tbody>
      </table>
    </Dialog>
  );
}

function LinkFields({ linkType, linkKey, onChange }: { linkType: string | null; linkKey: string | null; onChange: (t: string | null, k: string | null) => void }) {
  const links = useLinks();
  const opts = useMemo<ComboOption[]>(() => [
    ...links.jobs.map((j) => ({ value: 'job:' + j.key, code: 'Nghiệp vụ', label: j.title })),
    ...links.checks.map((c) => ({ value: 'check:' + c.key, code: 'Kiểm tra', label: c.title })),
  ], [links]);
  return (
    <label className="fld span2"><span>Gắn nghiệp vụ cuối kỳ / mục kiểm tra trước khoá (tự hoàn thành khi đạt)</span>
      <Combo value={linkType && linkKey ? `${linkType}:${linkKey}` : null} options={opts} allowClear dropdownWidth={460} placeholder="Không gắn — đánh dấu tay"
        onChange={(v) => { if (!v) onChange(null, null); else { const [t, k] = v.split(':'); onChange(t, k); } }} />
    </label>
  );
}

function DepsPicker({ options, value, onChange }: { options: { id: number; title: string; group: string }[]; value: number[]; onChange: (v: number[]) => void }) {
  return (
    <div className="fld span3"><span>Làm sau các việc (việc phụ thuộc phải xong trước)</span>
      <div data-testid="cl-deps" style={{ maxHeight: 150, overflow: 'auto', border: '1px solid var(--border, #ddd)', padding: 4, columns: 2 }}>
        {options.map((o) => (
          <label key={o.id} className="chk" style={{ display: 'block' }}>
            <input type="checkbox" checked={value.includes(o.id)} onChange={(e) => onChange(e.target.checked ? [...value, o.id] : value.filter((x) => x !== o.id))} />
            {' '}<span className="muted">{o.group} ·</span> {o.title}
          </label>))}
        {options.length === 0 && <span className="muted small">Không có việc khác.</span>}
      </div>
    </div>
  );
}

function TaskDialog({ row, year, month, tasks, onClose, onDone }: {
  row: CloseTask | null; year: number; month: number; tasks: CloseTask[]; onClose: () => void; onDone: () => void;
}) {
  const users = useUsers();
  const uo = useMemo(() => userOpts(users), [users]);
  const [f, setF] = useState({
    sort_order: row?.sort_order ?? (Math.max(0, ...tasks.map((t) => t.sort_order)) + 10) as number | null, group_name: row?.group_name ?? '', title: row?.title ?? '',
    description: row?.description ?? '', owner_user_id: row?.owner_user_id ?? null, approver_user_id: row?.approver_user_id ?? null,
    due_date: (row?.due_date ?? '').slice(0, 10) || null as string | null, required: row?.required ?? true, link_type: row?.link_type ?? null as string | null,
    link_key: row?.link_key ?? null as string | null, route: row?.route ?? '', depends_on: row?.depends_on ?? [] as number[], note: row?.note ?? '',
  });
  const [err, setErr] = useState('');
  async function save() {
    if (!f.due_date) { setErr('Chọn hạn.'); return; }
    const body = { ...f, sort_order: f.sort_order ?? 0, description: f.description || null, route: f.route || null, note: f.note || null };
    try {
      if (row) await put(`/close/tasks/${row.id}`, body); else await post(`/close/${year}/${month}/tasks`, body);
      toast('Đã lưu việc.');
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Sửa việc: ${row.title}` : `Thêm việc cho kỳ ${month}/${year}`} onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow" data-testid="cl-task-err">{err}</div> : <span className="muted small grow">Sửa ở đây chỉ áp dụng cho kỳ này; mẫu việc giữ nguyên.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="cl-task-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Nhóm<i className="req">*</i></span><input className="inp" value={f.group_name} maxLength={100} onChange={(e) => setF({ ...f, group_name: e.target.value })} data-testid="cl-task-group" /></label>
        <label className="fld span2"><span>Việc<i className="req">*</i></span><input className="inp" value={f.title} maxLength={200} onChange={(e) => setF({ ...f, title: e.target.value })} data-testid="cl-task-title" /></label>
        <label className="fld"><span>Người phụ trách</span><Combo value={f.owner_user_id ? String(f.owner_user_id) : null} options={uo} allowClear onChange={(v) => setF({ ...f, owner_user_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Người duyệt</span><Combo value={f.approver_user_id ? String(f.approver_user_id) : null} options={uo} allowClear onChange={(v) => setF({ ...f, approver_user_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Hạn<i className="req">*</i></span><DateInput value={f.due_date} onChange={(v) => setF({ ...f, due_date: v })} /></label>
        <label className="fld"><span>Thứ tự</span><MoneyInput value={f.sort_order} decimals={0} onChange={(v) => setF({ ...f, sort_order: v })} /></label>
        <label className="fld"><span>Màn hình xử lý</span><input className="inp" value={f.route} maxLength={100} placeholder="vd gl/period-end" onChange={(e) => setF({ ...f, route: e.target.value })} /></label>
        <label className="chk"><input type="checkbox" checked={f.required} onChange={(e) => setF({ ...f, required: e.target.checked })} /> Bắt buộc trước khi khoá sổ</label>
        <LinkFields linkType={f.link_type} linkKey={f.link_key} onChange={(t, k) => setF({ ...f, link_type: t, link_key: k })} />
        <label className="fld span3"><span>Hướng dẫn</span><textarea className="inp" rows={2} maxLength={4000} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={2000} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
        <DepsPicker options={tasks.filter((t) => t.id !== row?.id).map((t) => ({ id: t.id, title: t.title, group: t.group_name }))} value={f.depends_on}
          onChange={(v) => setF({ ...f, depends_on: v })} />
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- mẫu việc

function TemplatesTab() {
  const [rows, setRows] = useState<Template[]>([]);
  const [reload, setReload] = useState(0);
  const [sel, setSel] = useState<Template | null>(null);
  const [editing, setEditing] = useState<Template | 'new' | null>(null);
  const manage = can('close.manage');
  useEffect(() => { get<Template[]>('/close/templates').then(setRows, (e) => toast(errorText(e), 'error')); }, [reload]);
  const byId = useMemo(() => new Map(rows.map((r) => [r.id, r])), [rows]);
  const cols = useMemo<Column<Template>[]>(() => [
    { key: 'sort_order', title: 'TT', type: 'number', width: 50 }, { key: 'group_name', title: 'Nhóm', width: 130 }, { key: 'title', title: 'Việc', width: 280 },
    { key: 'frequency', title: 'Tần suất', width: 90, value: (r) => FREQ[r.frequency] }, { key: 'due_text', title: 'Hạn', width: 200 },
    { key: 'owner_name', title: 'Người phụ trách', width: 140, value: (r) => r.owner_name ?? '(Chưa phân công)' }, { key: 'approver_name', title: 'Người duyệt', width: 130 },
    { key: 'link_title', title: 'Gắn kèm', width: 220 },
    { key: 'depends_on', title: 'Làm sau', width: 200, value: (r) => r.depends_on.map((d) => byId.get(d)?.title ?? d).join(', ') },
    { key: 'required', title: 'Bắt buộc', width: 70, value: (r) => (r.required ? '✓' : '') },
    { key: 'is_active', title: 'Đang dùng', width: 74, value: (r) => (r.is_active ? '✓' : '') },
  ], [byId]);
  async function suggested() {
    try {
      const r = await post<{ added: number }>('/close/templates/suggested');
      toast(r.added > 0 ? `Đã nạp ${r.added} việc gợi ý — phân công người phụ trách / người duyệt và chỉnh hạn cho phù hợp đơn vị.` : 'Đã có đủ các việc gợi ý.');
      setReload((x) => x + 1);
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá mẫu việc "${sel.title}"? Danh mục các kỳ đã sinh giữ nguyên.`, { danger: true }))) return;
    try { await del(`/close/templates/${sel.id}`); toast('Đã xoá.'); setSel(null); setReload((x) => x + 1); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!manage} onClick={() => setEditing('new')} data-testid="tpl-new"><Plus size={14} /> Thêm mẫu việc</button>
        <button className="btn" disabled={!manage || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!manage || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <button className="btn" disabled={!manage} onClick={() => void suggested()} data-testid="tpl-suggested"><Sparkles size={14} /> Nạp việc gợi ý</button>
        <span className="grow" />
        <button className="icon-btn" onClick={() => setReload((x) => x + 1)} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad"><ClipboardList size={13} /> Mẫu việc khoá sổ của đơn vị: mỗi kỳ sinh danh mục từ các mẫu đang dùng áp dụng cho tháng đó (hằng tháng / cuối quý / cuối năm).
        Hạn tính theo ngày làm việc (Tuỳ chọn) trừ ngày nghỉ lễ của đơn vị.</div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
        onOpen={(r) => manage && setEditing(r)} storageKey="gl/close-checklist/templates" exportName="Mau viec khoa so" emptyText="Chưa có mẫu việc — bấm Nạp việc gợi ý hoặc Thêm mẫu việc" />
      {editing && <TemplateDialog row={editing === 'new' ? null : editing} all={rows} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setReload((x) => x + 1); }} />}
    </>
  );
}

function TemplateDialog({ row, all, onClose, onDone }: { row: Template | null; all: Template[]; onClose: () => void; onDone: () => void }) {
  const users = useUsers();
  const uo = useMemo(() => userOpts(users), [users]);
  const [f, setF] = useState({
    sort_order: row?.sort_order ?? (Math.max(0, ...all.map((t) => t.sort_order)) + 10) as number | null, group_name: row?.group_name ?? '', title: row?.title ?? '',
    description: row?.description ?? '', owner_user_id: row?.owner_user_id ?? null, approver_user_id: row?.approver_user_id ?? null,
    frequency: row?.frequency ?? 'monthly' as Template['frequency'], due_mode: row?.due_mode ?? 'workday' as Template['due_mode'],
    due_offset: row?.due_offset ?? 3 as number | null, due_day: row?.due_day ?? 20 as number | null, due_months: row?.due_months ?? 1 as number | null,
    required: row?.required ?? true, link_type: row?.link_type ?? null as string | null, link_key: row?.link_key ?? null as string | null, route: row?.route ?? '',
    is_active: row?.is_active ?? true, depends_on: row?.depends_on ?? [] as number[],
  });
  const [err, setErr] = useState('');
  async function save() {
    const body = { ...f, sort_order: f.sort_order ?? 0, due_offset: f.due_offset ?? 0, due_months: f.due_months ?? 0, description: f.description || null, route: f.route || null };
    try {
      if (row) await put(`/close/templates/${row.id}`, body); else await post('/close/templates', body);
      toast('Đã lưu mẫu việc.');
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Mẫu việc: ${row.title}` : 'Thêm mẫu việc khoá sổ'} onClose={onClose} width={920}
      footer={<>{err ? <div className="form-error grow" data-testid="tpl-err">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="tpl-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Nhóm<i className="req">*</i></span><input className="inp" value={f.group_name} maxLength={100} onChange={(e) => setF({ ...f, group_name: e.target.value })} data-testid="tpl-group" /></label>
        <label className="fld span2"><span>Việc<i className="req">*</i></span><input className="inp" value={f.title} maxLength={200} onChange={(e) => setF({ ...f, title: e.target.value })} data-testid="tpl-title" /></label>
        <label className="fld"><span>Người phụ trách</span><Combo value={f.owner_user_id ? String(f.owner_user_id) : null} options={uo} allowClear onChange={(v) => setF({ ...f, owner_user_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Người duyệt (khác người phụ trách)</span><Combo value={f.approver_user_id ? String(f.approver_user_id) : null} options={uo} allowClear onChange={(v) => setF({ ...f, approver_user_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Tần suất</span>
          <select className="inp" value={f.frequency} onChange={(e) => setF({ ...f, frequency: e.target.value as Template['frequency'] })} data-testid="tpl-freq">
            {Object.entries(FREQ).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</select></label>
        <label className="fld"><span>Cách tính hạn</span>
          <select className="inp" value={f.due_mode} onChange={(e) => setF({ ...f, due_mode: e.target.value as Template['due_mode'] })} data-testid="tpl-mode">
            <option value="workday">Ngày làm việc so với cuối tháng</option><option value="calendar">Ngày cố định của tháng sau kỳ</option></select></label>
        {f.due_mode === 'workday' ? (
          <label className="fld"><span>Số ngày làm việc (0 = ngày làm việc cuối tháng, âm = trước)</span>
            <MoneyInput value={f.due_offset} decimals={0} onChange={(v) => setF({ ...f, due_offset: v })} /></label>
        ) : (<>
          <label className="fld"><span>Ngày (1–31; trùng ngày nghỉ lùi sang ngày làm việc kế tiếp)</span><MoneyInput value={f.due_day} decimals={0} onChange={(v) => setF({ ...f, due_day: v })} /></label>
          <label className="fld"><span>Của tháng thứ … sau kỳ (0 = trong tháng)</span><MoneyInput value={f.due_months} decimals={0} onChange={(v) => setF({ ...f, due_months: v })} /></label>
        </>)}
        <label className="fld"><span>Thứ tự</span><MoneyInput value={f.sort_order} decimals={0} onChange={(v) => setF({ ...f, sort_order: v })} /></label>
        <label className="fld"><span>Màn hình xử lý</span><input className="inp" value={f.route} maxLength={100} placeholder="vd gl/period-end" onChange={(e) => setF({ ...f, route: e.target.value })} /></label>
        <label className="chk"><input type="checkbox" checked={f.required} onChange={(e) => setF({ ...f, required: e.target.checked })} /> Bắt buộc trước khi khoá sổ</label>
        <label className="chk"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
        <LinkFields linkType={f.link_type} linkKey={f.link_key} onChange={(t, k) => setF({ ...f, link_type: t, link_key: k })} />
        <label className="fld span3"><span>Hướng dẫn</span><textarea className="inp" rows={2} maxLength={4000} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></label>
        <DepsPicker options={all.filter((t) => t.id !== row?.id).map((t) => ({ id: t.id, title: t.title, group: t.group_name }))} value={f.depends_on}
          onChange={(v) => setF({ ...f, depends_on: v })} />
      </div>
    </Dialog>
  );
}

function SettingsDialog({ onClose }: { onClose: () => void }) {
  const [f, setF] = useState<{ work_days: string; remind_days: number | null; require_checklist: boolean } | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => { get<{ work_days: string; remind_days: number; require_checklist: boolean }>('/close/settings').then(setF, (e) => setErr(errorText(e))); }, []);
  async function save() {
    if (!f) return;
    try { await put('/close/settings', { ...f, remind_days: f.remind_days ?? 0 }); toast('Đã lưu tuỳ chọn.'); onClose(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Tuỳ chọn danh mục khoá sổ" onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={!f} onClick={() => void save()} data-testid="cl-set-save">Lưu</button></>}>
      {f && <div className="form-grid">
        <div className="fld span3"><span>Ngày làm việc trong tuần (tính hạn; ngày nghỉ lễ khai ở Tuỳ chọn đơn vị)</span>
          <div data-testid="cl-workdays">{WEEK.map((d, i) => (
            <label key={d} className="chk" style={{ marginRight: 8 }}><input type="checkbox" checked={f.work_days[i] === '1'}
              onChange={(e) => setF({ ...f, work_days: f.work_days.slice(0, i) + (e.target.checked ? '1' : '0') + f.work_days.slice(i + 1) })} /> {d}</label>))}</div></div>
        <label className="fld"><span>Báo việc sắp đến hạn trước (ngày)</span><MoneyInput value={f.remind_days} decimals={0} onChange={(v) => setF({ ...f, remind_days: v })} /></label>
        <label className="chk span2"><input type="checkbox" checked={f.require_checklist} onChange={(e) => setF({ ...f, require_checklist: e.target.checked })} data-testid="cl-require" />
          {' '}Khoá sổ phải có danh mục của kỳ (khi có mẫu việc áp dụng cho tháng đó)</label>
      </div>}
    </Dialog>
  );
}
