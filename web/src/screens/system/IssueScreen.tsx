import { useEffect, useMemo, useState } from 'react';
import { Send } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';
import { navigate } from '../../components/Shell';

/** Góp ý / báo lỗi (210): người dùng xem phiếu của mình; quản trị xem cả đơn vị, phân công, đổi trạng thái / mức ưu tiên, trao đổi. */
type Meta = { kinds: Record<string, string>; statuses: Record<string, string>; priorities: Record<string, string>; manage: boolean };
type Row = { id: number; kind: string; title: string; screen_key: string | null; screen_title: string | null; status: string; priority: string; error_ref: string | null;
  created_at: string; updated_at: string; resolved_at: string | null; created_by_name: string | null; mine: boolean; assigned_to_name: string | null; comments: number };
type Detail = {
  issue: Row & { body: string; client_info: string | null; assigned_to: number | null };
  comments: { id: number; body: string; at: string; user_name: string | null; mine: boolean }[];
  can_manage: boolean; assignees: { id: number; full_name: string }[];
};

export function IssueScreen() {
  const [meta, setMeta] = useState<Meta | null>(null);
  const [scope, setScope] = useState<'mine' | 'all'>('mine');
  const [rows, setRows] = useState<Row[]>([]);
  const [sel, setSel] = useState<Row | null>(null);
  const [d, setD] = useState<Detail | null>(null);
  const [reply, setReply] = useState('');
  useEffect(() => { get<Meta>('/issues/meta').then((m) => { setMeta(m); if (m.manage) setScope('all'); }, (e) => toast(errorText(e), 'error')); }, []);
  const load = () => get<Row[]>(`/issues?scope=${scope}`).then(setRows, (e) => toast(errorText(e), 'error'));
  useEffect(() => { if (meta) void load(); }, [scope, meta]);
  const open = (id: number) => get<Detail>(`/issues/${id}`).then(setD, (e) => toast(errorText(e), 'error'));
  useEffect(() => { if (sel) void open(sel.id); else setD(null); }, [sel?.id]);
  const update = async (p: { status?: string; priority?: string; assigned_to?: number | null }) => {
    if (!d) return;
    try {
      await put(`/issues/${d.issue.id}`, { status: p.status ?? d.issue.status, priority: p.priority ?? d.issue.priority,
        assigned_to: p.assigned_to !== undefined ? p.assigned_to : d.issue.assigned_to });
      void open(d.issue.id); void load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const send = async () => {
    if (!d) return;
    try { await post(`/issues/${d.issue.id}/comments`, { body: reply }); setReply(''); void open(d.issue.id); void load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const cols = useMemo<Column<Row>[]>(() => [
    { key: 'id', title: '#', width: 60, type: 'number' },
    { key: 'kind', title: 'Loại', width: 110, value: (r) => meta?.kinds[r.kind] ?? r.kind },
    { key: 'title', title: 'Tiêu đề', width: 300 },
    { key: 'screen_title', title: 'Màn hình', width: 170 },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => meta?.statuses[r.status] ?? r.status, cellClass: (r) => (r.status === 'open' ? 'cell-warn' : undefined) },
    { key: 'priority', title: 'Ưu tiên', width: 100, value: (r) => meta?.priorities[r.priority] ?? r.priority },
    { key: 'created_by_name', title: 'Người gửi', width: 150 },
    { key: 'assigned_to_name', title: 'Người xử lý', width: 150 },
    { key: 'comments', title: 'Trao đổi', width: 80, type: 'number' },
    { key: 'created_at', title: 'Gửi lúc', width: 140, value: (r) => fmtDateTime(r.created_at) },
    { key: 'updated_at', title: 'Cập nhật', width: 140, value: (r) => fmtDateTime(r.updated_at) },
  ], [meta]);
  if (!meta) return <div className="page-pad muted">Đang tải…</div>;
  const i = d?.issue;
  const ownerActions = i && i.mine && !d.can_manage;
  return (
    <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 10, height: '100%' }}>
      <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
        {meta.manage && <>
          <button className={`btn${scope === 'all' ? ' btn-primary' : ''}`} onClick={() => setScope('all')} data-testid="issue-all">Cả đơn vị</button>
          <button className={`btn${scope === 'mine' ? ' btn-primary' : ''}`} onClick={() => setScope('mine')}>Tôi gửi</button>
        </>}
        <span className="muted small">Gửi phiếu mới bằng nút góp ý ở đầu màn hình đang gặp vướng mắc (ghi kèm tên màn).</span>
      </div>
      <div style={{ flex: '1 1 50%', minHeight: 220 }}>
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} storageKey="issues" exportName="Gop y bao loi"
          emptyText="Chưa có phiếu góp ý / báo lỗi" />
      </div>
      {i && d && (
        <div className="card" style={{ padding: 12, flex: '1 1 50%', overflow: 'auto' }} data-testid="issue-detail">
          <div style={{ display: 'flex', gap: 12, alignItems: 'baseline', flexWrap: 'wrap' }}>
            <b>#{i.id} {i.title}</b>
            <span className="muted">{meta.kinds[i.kind]} · {i.created_by_name} · {fmtDateTime(i.created_at)}</span>
            {i.screen_key && <a href="#" onClick={(e) => { e.preventDefault(); navigate(i.screen_key!); }}>{i.screen_title ?? i.screen_key}</a>}
            {i.error_ref && <span className="muted">mã lỗi {i.error_ref}</span>}
          </div>
          <div style={{ whiteSpace: 'pre-wrap', margin: '8px 0' }}>{i.body}</div>
          {i.client_info && <div className="muted small">{i.client_info}</div>}
          <div style={{ display: 'flex', gap: 10, alignItems: 'center', margin: '10px 0', flexWrap: 'wrap' }}>
            {d.can_manage ? <>
              <label>Trạng thái <select className="inp" aria-label="Trạng thái phiếu" value={i.status} onChange={(e) => void update({ status: e.target.value })}>
                {Object.entries(meta.statuses).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
              <label>Ưu tiên <select className="inp" aria-label="Ưu tiên" value={i.priority} onChange={(e) => void update({ priority: e.target.value })}>
                {Object.entries(meta.priorities).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
              <label>Người xử lý <select className="inp" aria-label="Người xử lý" value={i.assigned_to ?? ''} onChange={(e) => void update({ assigned_to: e.target.value ? Number(e.target.value) : null })}>
                <option value="">—</option>{d.assignees.map((u) => <option key={u.id} value={u.id}>{u.full_name}</option>)}</select></label>
            </> : <span>Trạng thái: <b>{meta.statuses[i.status]}</b>{i.assigned_to_name ? ` · người xử lý ${i.assigned_to_name}` : ''}</span>}
            {ownerActions && i.status !== 'closed' && <button className="btn btn-sm" onClick={() => void update({ status: 'closed' })} data-testid="issue-close">Đóng phiếu</button>}
            {ownerActions && (i.status === 'resolved' || i.status === 'closed') && <button className="btn btn-sm" onClick={() => void update({ status: 'open' })}>Mở lại</button>}
          </div>
          <div data-testid="issue-comments">
            {d.comments.length === 0 && <div className="muted small">Chưa có trao đổi.</div>}
            {d.comments.map((c) => (
              <div key={c.id} style={{ borderLeft: `3px solid ${c.mine ? 'var(--series-1, #888)' : 'var(--border, #ccc)'}`, padding: '4px 8px', margin: '6px 0' }}>
                <div className="muted small">{c.user_name} · {fmtDateTime(c.at)}</div>
                <div style={{ whiteSpace: 'pre-wrap' }}>{c.body}</div>
              </div>
            ))}
          </div>
          {(i.status !== 'closed' || d.can_manage) && (
            <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
              <textarea className="inp" aria-label="Trả lời" rows={2} style={{ flex: 1 }} value={reply} onChange={(e) => setReply(e.target.value)} placeholder="Trao đổi…" />
              <button className="btn" disabled={!reply.trim()} onClick={() => void send()} data-testid="issue-reply"><Send size={14} /> Gửi</button>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
