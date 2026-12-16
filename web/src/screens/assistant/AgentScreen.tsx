import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Bot, CheckCircle2, ExternalLink, Octagon, Play, RefreshCw, Settings2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { confirmDialog, Dialog, Spinner, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { openDoc } from './agentLinks';
import { AgentMailboxes } from './AgentMailboxes';
import { AgentQualityDialog, qualityText, type AgentQuality } from './AgentQuality';
import { AgentConfigFields, AgentItemBody, APPROVE } from './AgentParts';

// ================================================================ Agent tự động (252)
// Mỗi agent làm một việc theo lịch bằng quyền của một người cụ thể; việc agent không tự làm được hoặc phải có người duyệt nằm ở thẻ Việc chờ.

export type AgentView = {
  code: string; name: string; description: string; modes: { code: string; name: string }[]; configured: boolean; enabled: boolean; mode: string; run_as: number | null; run_as_name: string | null;
  interval_minutes: number; config: Record<string, unknown>; next_run_at: string | null; last_run_at: string | null; last_status: string | null; last_message: string | null; running: boolean; open: number;
  can_decide: boolean;
};
type List = { can_config: boolean; can_pick_user: boolean; user_id: number; agents: AgentView[] };
export type AgentItem = {
  id: number; agent: string; kind: string; level: 'info' | 'warn' | 'high'; title: string; detail: string | null; amount: number | null; route: string | null; payload: Record<string, unknown>;
  status: string; result: string | null; voucher_id: number | null; voucher_no: string | null; voucher_type: string | null; created_at: string; updated_at: string; decided_by: string | null; decided_at: string | null;
};
type Run = { id: number; agent: string; trigger: string; user_name: string | null; run_as_name: string | null; started_at: string; finished_at: string | null; status: string; found: number; done: number; waiting: number; errors: number; message: string | null };
type Mail = { id: number; mailbox: string; sender: string | null; subject: string | null; received_at: string | null; status: string; added: number; detail: string | null; links: string[] };
type Tab = 'agents' | 'items' | 'runs' | 'mails';

const RUN: Record<string, string> = { running: 'Đang chạy', ok: 'Xong', error: 'Lỗi', stopped: 'Đã dừng' };
const MAIL: Record<string, string> = { invoice: 'Có hoá đơn mới', duplicate: 'Hoá đơn đã có', link: 'Chỉ có đường dẫn', pdf_only: 'Chỉ có PDF', other: 'Không có hoá đơn', error: 'Lỗi' };
const EVERY = [5, 15, 30, 60, 180, 720, 1440, 10080];
const everyText = (m: number) => (m % 1440 === 0 ? (m === 1440 ? 'Mỗi ngày' : `Mỗi ${m / 1440} ngày`) : m % 60 === 0 ? `Mỗi ${m / 60} giờ` : `Mỗi ${m} phút`);

export function AgentScreen() {
  const [data, setData] = useState<List | null>(null);
  const [tab, setTab] = useState<Tab>('agents');
  const [edit, setEdit] = useState<AgentView | null>(null);
  const [quality, setQuality] = useState<Record<string, AgentQuality>>({});
  const [detail, setDetail] = useState<AgentView | null>(null);
  const [busy, setBusy] = useState('');

  async function load(quiet = false) {
    try {
      setData(await get<List>('/agents'));
    } catch (e) {
      if (!quiet) toast(errorText(e), 'error');
    }
  }
  const running = !!data?.agents.some((a) => a.running);
  useEffect(() => { void load(); }, []);
  // Tỷ lệ giữ nguyên: tính từ nhật ký thay đổi nên chỉ tải khi mở màn và khi agent chạy xong, không theo nhịp tự làm mới.
  useEffect(() => {
    if (!running) get<{ agents: AgentQuality[] }>('/agents/quality').then((r) => setQuality(Object.fromEntries(r.agents.map((q) => [q.agent, q]))), () => undefined);
  }, [running]);
  useEffect(() => {
    const t = window.setInterval(() => { if (document.visibilityState === 'visible') void load(true); }, running ? 2000 : 30_000);
    return () => window.clearInterval(t);
  }, [running]);

  async function act(key: string, f: () => Promise<unknown>, done: string) {
    setBusy(key);
    try {
      await f();
      toast(done);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy('');
    }
  }
  const save = (a: AgentView, enabled: boolean) => put(`/agents/settings/${a.code}`, { enabled, mode: a.mode, run_as: a.run_as, interval_minutes: a.interval_minutes, config: a.config });
  async function stopAll() {
    if (await confirmDialog('Dừng mọi agent của đơn vị? Lượt đang chạy bị huỷ, lịch tắt đến khi bật lại.', { danger: true, okText: 'Dừng tất cả' })) await act('stop', () => post('/agents/stop', {}), 'Đã dừng mọi agent.');
  }

  if (!data) return <div className="pad"><Spinner /></div>;
  const open = data.agents.reduce((n, a) => n + a.open, 0);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="agent-tabs">
          <button className={tab === 'agents' ? 'on' : ''} onClick={() => setTab('agents')}>Agent</button>
          <button className={tab === 'items' ? 'on' : ''} onClick={() => setTab('items')}>Việc chờ{open > 0 ? ` (${open})` : ''}</button>
          <button className={tab === 'runs' ? 'on' : ''} onClick={() => setTab('runs')}>Nhật ký chạy</button>
          <button className={tab === 'mails' ? 'on' : ''} onClick={() => setTab('mails')}>Thư đã đọc</button>
        </div>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Tải lại</button>
        <span className="toolbar-sep" />
        {data.can_config && <button className="btn" disabled={!!busy || !data.agents.some((a) => a.enabled || a.running)} onClick={() => void stopAll()} data-testid="agent-stop-all"><Octagon size={14} /> Dừng tất cả</button>}
      </div>
      {tab === 'agents' && (
        <div className="split-fill page-pad agent-grid" data-testid="agent-list">
          {data.agents.map((a) => (
            <section key={a.code} className="card agent-card" data-testid={`agent-${a.code}`}>
              <div className="card-title"><span className="agent-name"><Bot size={15} /> {a.name}</span>
                <span className={'badge ' + (a.running ? 'badge-warn' : a.enabled ? 'badge-ok' : '')}>{a.running ? 'Đang chạy' : a.enabled ? 'Đang bật' : a.configured ? 'Đang tắt' : 'Chưa cấu hình'}</span></div>
              <p>{a.description}</p>
              {a.configured && <div className="muted small">{a.modes.length > 1 && <>{a.modes.find((m) => m.code === a.mode)?.name} · </>}{everyText(a.interval_minutes)} · Quyền của {a.run_as_name ?? 'chưa chọn'}</div>}
              {a.last_run_at && (
                <div className={'agent-last ' + (a.last_status === 'ok' ? '' : 'text-err')}>
                  {a.last_status === 'ok' ? <CheckCircle2 size={13} /> : <AlertTriangle size={13} />}
                  <span>{fmtDateTime(a.last_run_at)}: {a.last_message}</span></div>)}
              {quality[a.code] && <button type="button" className="link-btn small" data-testid={`quality-${a.code}`} onClick={() => setDetail(a)}>{qualityText(quality[a.code])}</button>}
              <div className="agent-acts">
                {a.open > 0 && <button className="btn btn-sm" onClick={() => setTab('items')}>{a.open} việc chờ</button>}
                {data.can_config && <>
                  <button className="btn btn-sm" disabled={!!busy || a.running || !a.configured} onClick={() => act(a.code, () => post(`/agents/settings/${a.code}/run`, {}), `${a.name}: đang chạy.`)}><Play size={13} /> Chạy ngay</button>
                  {a.configured && <button className="btn btn-sm" disabled={!!busy} onClick={() => act(a.code, () => save(a, !a.enabled), a.enabled ? 'Đã tắt.' : 'Đã bật.')}>{a.enabled ? 'Tắt' : 'Bật'}</button>}
                  <button className="btn btn-sm" onClick={() => setEdit(a)}><Settings2 size={13} /> Cấu hình</button></>}
              </div>
            </section>))}
        </div>)}
      {tab === 'items' && <Items agents={data.agents} onChanged={() => void load(true)} />}
      {tab === 'runs' && <Runs agents={data.agents} />}
      {tab === 'mails' && <Mails />}
      {detail && <AgentQualityDialog name={detail.name} q={quality[detail.code]} onClose={() => setDetail(null)} />}
      {edit && <ConfigDialog a={edit} list={data} quality={quality[edit.code]} onClose={() => setEdit(null)} onDone={() => { setEdit(null); void load(); }} />}
    </div>
  );
}

function ConfigDialog({ a, list, quality, onClose, onDone }: { a: AgentView; list: List; quality?: AgentQuality; onClose: () => void; onDone: () => void }) {
  const [users, setUsers] = useState<{ id: number; username: string; full_name: string }[]>([]);
  const [f, setF] = useState({ enabled: a.configured ? a.enabled : true, mode: a.mode, run_as: a.run_as ?? list.user_id, interval_minutes: a.interval_minutes, config: a.config });
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => { get<typeof users>('/agents/users').then(setUsers, (e) => setErr(errorText(e))); }, []);
  async function save() {
    setBusy(true);
    setErr('');
    try {
      await put(`/agents/settings/${a.code}`, f);
      toast(`Đã lưu ${a.name}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Cấu hình agent ${a.name}`} onClose={onClose} width={a.code === 'invoice-fetch' ? 900 : 720}
      footer={<>{err ? <div className="form-error grow" data-testid="agent-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="agent-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld fld-check span3"><input type="checkbox" checked={f.enabled} onChange={(e) => setF({ ...f, enabled: e.target.checked })} /> Bật agent, chạy theo lịch</label>
        <label className="fld"><span>Người chịu quyền</span>
          <select className="inp" value={f.run_as} disabled={!list.can_pick_user && users.length <= 1} onChange={(e) => setF({ ...f, run_as: Number(e.target.value) })}>
            {!users.some((u) => u.id === f.run_as) && <option value={f.run_as}>{a.run_as_name ?? '…'}</option>}
            {users.map((u) => <option key={u.id} value={u.id}>{u.full_name} ({u.username})</option>)}
          </select></label>
        <label className="fld"><span>Chu kỳ chạy</span>
          <select className="inp" value={f.interval_minutes} onChange={(e) => setF({ ...f, interval_minutes: Number(e.target.value) })}>
            {(EVERY.includes(f.interval_minutes) ? EVERY : [f.interval_minutes, ...EVERY]).map((m) => <option key={m} value={m}>{everyText(m)}</option>)}
          </select></label>
        {a.modes.length > 1 && <label className="fld"><span>Mức tự động</span>
          <select className="inp" value={f.mode} data-testid="agent-mode" onChange={(e) => setF({ ...f, mode: e.target.value })}>{a.modes.map((m) => <option key={m.code} value={m.code}>{m.name}</option>)}</select></label>}
        <AgentConfigFields code={a.code} mode={f.mode} config={f.config} onChange={(config) => setF({ ...f, config })} />
      </div>
      {f.mode === 'auto' && a.mode !== 'auto' && <p className="muted small" data-testid="auto-hint">Trước khi bật tự ghi sổ: {quality ? qualityText(quality) : 'chưa có chứng từ nào agent lập để biết phải sửa nhiều hay ít'}.</p>}
      <p className="muted small">Agent chỉ làm được việc người chịu quyền được làm; chứng từ và nhật ký ghi tên người này. Người này mất quyền hoặc bị khoá tài khoản thì agent tự tắt.</p>
      {a.code === 'invoice-fetch' && <AgentMailboxes />}
    </Dialog>
  );
}

function Items({ agents, onChanged }: { agents: AgentView[]; onChanged: () => void }) {
  const [status, setStatus] = useState<'open' | 'done' | 'dismissed'>('open');
  const [agent, setAgent] = useState('');
  const [rows, setRows] = useState<AgentItem[] | null>(null);
  const [sel, setSel] = useState<Set<number>>(new Set());
  const [busy, setBusy] = useState(0);
  const [errs, setErrs] = useState<Record<number, string>>({});
  async function load() {
    try {
      setRows(await get<AgentItem[]>('/agents/items', { status, agent: agent || undefined }));
      setSel(new Set());
    } catch (e) {
      toast(errorText(e), 'error');
      setRows([]);
    }
  }
  useEffect(() => {
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [status, agent]);
  const name = (c: string) => agents.find((a) => a.code === c)?.name ?? c;
  async function approve(i: AgentItem, input: unknown) {
    setBusy(i.id);
    setErrs((e) => ({ ...e, [i.id]: '' }));
    try {
      const r = await post<{ result: string }>(`/agents/items/${i.id}/approve`, { input: input ?? null });
      toast(r.result);
      await load();
      onChanged();
    } catch (e) {
      setErrs((x) => ({ ...x, [i.id]: errorText(e) }));
    } finally {
      setBusy(0);
    }
  }
  async function dismiss(ids: number[]) {
    try {
      const r = await post<{ dismissed: number }>('/agents/items/dismiss', { ids, note: null });
      toast(`Đã bỏ qua ${r.dismissed} việc.`);
      await load();
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <div className="split-fill page-pad agent-items">
      <div className="agent-filter">
        <select className="inp" aria-label="Agent" value={agent} onChange={(e) => setAgent(e.target.value)}><option value="">Mọi agent</option>{agents.map((a) => <option key={a.code} value={a.code}>{a.name}</option>)}</select>
        <select className="inp" aria-label="Tình trạng" value={status} onChange={(e) => setStatus(e.target.value as typeof status)}><option value="open">Đang chờ</option><option value="done">Đã xong</option><option value="dismissed">Đã bỏ qua</option></select>
        {status === 'open' && sel.size > 0 && <button className="btn" onClick={() => void dismiss([...sel])}>Bỏ qua {sel.size} việc</button>}
      </div>
      {!rows && <Spinner />}
      {rows?.length === 0 && <p className="muted">{status === 'open' ? 'Không có việc nào đang chờ.' : 'Chưa có việc nào.'}</p>}
      <div data-testid="agent-items">{rows?.map((i) => (
        <article key={i.id} className={`agent-item ${i.level}`}>
          {status === 'open' && <input type="checkbox" aria-label={`Chọn ${i.title}`} checked={sel.has(i.id)} onChange={() => setSel((s) => { const n = new Set(s); if (!n.delete(i.id)) n.add(i.id); return n; })} />}
          <div className="grow">
            <div className="agent-item-head"><b>{i.title}</b>{i.amount !== null && <span className="num">{fmtMoney(i.amount)}</span>}</div>
            {i.detail && <div>{i.detail}</div>}
            <AgentItemBody item={i} busy={busy === i.id} onApprove={(input) => void approve(i, input)} />
            {errs[i.id] && <div className="text-err"><AlertTriangle size={13} /> {errs[i.id]}</div>}
            <div className="muted small">{name(i.agent)} · {fmtDateTime(i.updated_at)}{i.decided_at && ` · ${i.status === 'done' ? 'xong' : 'bỏ qua'}${i.decided_by ? ` bởi ${i.decided_by}` : ''} ${fmtDateTime(i.decided_at)}`}{i.result && ` · ${i.result}`}
              {i.voucher_no && <> · <button type="button" className="link-btn" onClick={() => openDoc(i.voucher_type, i.voucher_id)}>{i.voucher_no}</button></>}</div>
          </div>
          {status === 'open' && (
            <div className="agent-item-acts">
              {APPROVE[i.kind] && <button className="btn btn-sm btn-primary" disabled={busy === i.id || !can('voucher.post')} title={can('voucher.post') ? '' : 'Cần quyền ghi sổ chứng từ'} onClick={() => void approve(i, null)}>{APPROVE[i.kind]}</button>}
              {i.route && <button className="btn btn-sm" onClick={() => { window.location.hash = `#/${i.route}`; }}><ExternalLink size={13} /> Mở màn</button>}
              <button className="btn btn-sm" onClick={() => void dismiss([i.id])}>Bỏ qua</button>
            </div>)}
        </article>))}</div>
    </div>
  );
}

function Runs({ agents }: { agents: AgentView[] }) {
  const [rows, setRows] = useState<Run[]>([]);
  const [loading, setLoading] = useState(true);
  useEffect(() => { get<Run[]>('/agents/runs').then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false)); }, []);
  const cols = useMemo<Column<Run>[]>(() => [
    { key: 'started_at', title: 'Bắt đầu', width: 140, value: (r) => fmtDateTime(r.started_at) },
    { key: 'agent', title: 'Agent', width: 180, value: (r) => agents.find((a) => a.code === r.agent)?.name ?? r.agent },
    { key: 'status', title: 'Kết quả', width: 100, value: (r) => RUN[r.status] ?? r.status, cellClass: (r) => (r.status === 'error' || r.status === 'stopped' ? 'text-err' : undefined) },
    { key: 'found', title: 'Đã xem', width: 80, align: 'right' },
    { key: 'done', title: 'Tự làm', width: 80, align: 'right' },
    { key: 'waiting', title: 'Chờ người', width: 90, align: 'right' },
    { key: 'errors', title: 'Lỗi', width: 60, align: 'right' },
    { key: 'message', title: 'Nội dung', width: 520 },
    { key: 'trigger', title: 'Chạy bởi', width: 170, value: (r) => (r.trigger === 'schedule' ? 'Theo lịch' : r.user_name ?? 'Chạy tay') },
    { key: 'run_as_name', title: 'Người chịu quyền', width: 170 },
  ], [agents]);
  return <div className="split-fill"><DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} loading={loading} storageKey="ai/agents/runs" exportName="Nhat ky agent" emptyText="Chưa có lượt chạy nào" /></div>;
}

function Mails() {
  const [rows, setRows] = useState<Mail[]>([]);
  const [loading, setLoading] = useState(true);
  useEffect(() => { get<Mail[]>('/agents/mails').then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false)); }, []);
  const cols = useMemo<Column<Mail>[]>(() => [
    { key: 'received_at', title: 'Nhận lúc', width: 140, value: (r) => fmtDateTime(r.received_at) },
    { key: 'sender', title: 'Người gửi', width: 220 },
    { key: 'subject', title: 'Tiêu đề', width: 340 },
    { key: 'status', title: 'Kết quả', width: 140, value: (r) => MAIL[r.status] ?? r.status, cellClass: (r) => (r.status === 'error' ? 'text-err' : ['link', 'pdf_only'].includes(r.status) ? 'text-warn' : undefined) },
    { key: 'added', title: 'Hoá đơn mới', width: 100, align: 'right', value: (r) => r.added || null },
    { key: 'detail', title: 'Ghi chú', width: 420 },
    { key: 'mailbox', title: 'Hộp thư', width: 150 },
  ], []);
  return <div className="split-fill"><DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} loading={loading} storageKey="ai/agents/mails" exportName="Thu da doc" emptyText="Chưa đọc thư nào" /></div>;
}
