import { Fragment, useEffect, useRef, useState, type ReactNode } from 'react';
import { CalendarClock, ChevronDown, ChevronRight, Database, MessageSquarePlus, SendHorizontal, Sparkles, Square, Trash2, TriangleAlert } from 'lucide-react';
import { confirmDialog, toast } from '../../components/ui';
import { ApiError, del, errorText, get, postStream } from '../../lib/api';
import { fmtDateTime, fmtMoney } from '../../lib/format';
import { ActionCard, type AgentAction } from './AiAgentScreens';
import { SchedulesDialog } from './AiScheduleScreens';
import { Dialog } from '../../components/ui';

type Status = {
  enabled: boolean; configured: boolean; model: string; provider: string; provider_label: string;
  quota: { limit: number; used: number; user_enabled: boolean };
  tools?: { allowed: number; total: number }; privacy?: boolean;
  assistant?: { name: string; greeting: string; suggestions: string[] }; knowledge?: { documents: number };
  agent?: { enabled: boolean; voucher_types: string[]; actions?: { code: string; label: string }[]; schedules?: boolean; pending?: number };
};
type Conversation = { id: number; title: string; created_at: string; updated_at: string };
type Trace = { name: string; input: Record<string, unknown>; is_error: boolean; summary: string; action_id?: number | null };
/** pending: chưa có chữ; running: công cụ đang tra (theo tên); streaming: chữ đang chảy về. */
type Msg = { role: 'user' | 'assistant'; text: string; tools: Trace[]; pending?: boolean; running?: string[]; streaming?: boolean; stopped?: boolean };
type ChatReply = { conversation_id: number; answer: string; tools: Trace[]; stopped?: boolean; usage: { input_tokens: number; output_tokens: number } };
const STOP_NOTE = '(Đã dừng.)';

export const TOOL_LABEL: Record<string, string> = {
  find_accounts: 'Tìm tài khoản',
  account_summary: 'Số dư, phát sinh tài khoản',
  monthly_movement: 'Phát sinh theo tháng',
  income_statement: 'Kết quả kinh doanh',
  partner_balances: 'Công nợ đối tượng',
  sales_breakdown: 'Phân tích doanh số',
  stock_on_hand: 'Tồn kho',
  find_vouchers: 'Tìm chứng từ',
  project_profit: 'Lãi lỗ dự án',
  knowledge_search: 'Tra kho kiến thức',
  propose_voucher: 'Đề xuất chứng từ',
  propose_voucher_update: 'Đề xuất sửa chứng từ',
  get_voucher: 'Đọc chứng từ',
  propose_trade_invoice: 'Đề xuất hoá đơn',
  propose_trade_update: 'Đề xuất sửa hoá đơn',
  propose_order: 'Đề xuất đơn hàng',
  propose_order_update: 'Đề xuất sửa đơn hàng',
  propose_partner: 'Đề xuất thêm đối tượng',
  propose_item: 'Đề xuất thêm mặt hàng',
  propose_crm_activity: 'Đề xuất việc chăm sóc',
  propose_crm_case: 'Đề xuất phiếu yêu cầu',
  propose_crm_opportunity_stage: 'Đề xuất chuyển giai đoạn cơ hội',
  propose_crm_case_update: 'Đề xuất cập nhật phiếu yêu cầu',
  propose_crm_lead: 'Đề xuất khách tiềm năng',
  propose_crm_lead_convert: 'Đề xuất chuyển khách tiềm năng',
  crm_pipeline: 'Cơ hội bán hàng',
  crm_forecast: 'Dự báo doanh số',
  crm_targets: 'Chỉ tiêu doanh số',
  crm_customer_overview: 'Hồ sơ khách hàng',
  crm_service_queue: 'Phiếu yêu cầu đang mở',
};


export function AssistantScreen() {
  const [status, setStatus] = useState<Status | null>(null);
  const [convs, setConvs] = useState<Conversation[]>([]);
  const [cur, setCur] = useState<number | null>(null);
  const [msgs, setMsgs] = useState<Msg[]>([]);
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [actions, setActions] = useState<Record<number, AgentAction>>({});
  const [schedOpen, setSchedOpen] = useState(false);
  const [pendingOpen, setPendingOpen] = useState(false);
  const endRef = useRef<HTMLDivElement>(null);
  const abortRef = useRef<AbortController | null>(null);
  const ready = !!status?.enabled && !!status?.configured;

  const loadConvs = () => get<Conversation[]>('/assistant/conversations').then(setConvs, (e) => toast(errorText(e), 'error'));
  const loadStatus = () => get<Status>('/assistant/status').then(setStatus, (e) => toast(errorText(e), 'error'));
  // Đề xuất lập chứng từ của hội thoại (218) — thẻ Duyệt / Từ chối.
  const loadActions = (conv: number) => get<AgentAction[]>(`/assistant/actions?conversation_id=${conv}`)
    .then((xs) => setActions((m) => ({ ...m, ...Object.fromEntries(xs.map((x) => [x.id, x])) })), () => undefined);
  useEffect(() => {
    loadStatus();
    loadConvs();
    // Bấm nhắc đề xuất ở khung ứng dụng (223) → mở danh sách đề xuất chờ duyệt.
    const openPending = () => { if (sessionStorage.getItem('erp.ai.openPending')) { sessionStorage.removeItem('erp.ai.openPending'); setPendingOpen(true); } };
    openPending();
    window.addEventListener('erp.ai.openPending', openPending);
    return () => window.removeEventListener('erp.ai.openPending', openPending);
  }, []);
  useEffect(() => {
    endRef.current?.scrollIntoView({ block: 'end' });
  }, [msgs]);

  async function open(id: number) {
    if (busy) return;
    setCur(id);
    try {
      const rows = await get<{ role: 'user' | 'assistant'; text: string; tools: Trace[] | string | null }[]>(`/assistant/conversations/${id}`);
      const ms = rows.map((r) => ({ role: r.role, text: r.text, tools: parseTools(r.tools) }));
      setMsgs(ms);
      if (ms.some((m) => m.tools.some((t) => t.action_id))) loadActions(id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  function newChat() {
    if (busy) return;
    setCur(null);
    setMsgs([]);
  }

  async function remove(c: Conversation) {
    if (!(await confirmDialog(<>Xoá hội thoại <b>{c.title}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/assistant/conversations/${c.id}`);
      if (cur === c.id) newChat();
      loadConvs();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function send(q = text) {
    const message = q.trim();
    if (!message || busy || !ready) return;
    setText('');
    setBusy(true);
    setMsgs((m) => [...m, { role: 'user', text: message, tools: [] }, { role: 'assistant', text: '', tools: [], pending: true, running: [] }]);
    // Sửa tin trả lời đang soạn (luôn là tin cuối).
    const patch = (f: (a: Msg) => Msg) => setMsgs((m) => (m.length ? [...m.slice(0, -1), f(m[m.length - 1])] : m));
    const ctl = new AbortController();
    abortRef.current = ctl;
    let convId: number | null = null;
    try {
      await postStream('/assistant/chat/stream', { conversation_id: cur, message }, (ev, d) => {
        const x = d as Record<string, unknown>;
        switch (ev) {
          case 'start':
            convId = Number(x.conversation_id);
            break;
          case 'delta':
            patch((a) => ({ ...a, text: a.text + String(x.text ?? ''), pending: false, streaming: true }));
            break;
          case 'reset':   // chữ mở đầu trước khi tra cứu — không phải câu trả lời
            patch((a) => ({ ...a, text: '', pending: true, streaming: false }));
            break;
          case 'tool':
            patch((a) => ({ ...a, running: [...(a.running ?? []), String(x.name)] }));
            break;
          case 'tool_done': {
            const t = x as unknown as Trace;
            patch((a) => {
              const running = [...(a.running ?? [])];
              const i = running.indexOf(t.name);
              if (i >= 0) running.splice(i, 1);
              return { ...a, running, tools: [...a.tools, t] };
            });
            break;
          }
          case 'done': {
            const r = x as unknown as ChatReply;
            patch(() => ({ role: 'assistant', text: r.answer, tools: r.tools, stopped: !!r.stopped }));
            if (r.tools.some((t) => t.action_id)) {
              loadActions(r.conversation_id);
              window.dispatchEvent(new Event('erp:ai-actions-changed'));   // khung ứng dụng cập nhật nhắc đề xuất chờ duyệt
            }
            break;
          }
          case 'error':
            throw new ApiError(String(x.message ?? 'Lỗi khi trả lời.'), 500);
        }
      }, ctl.signal);
    } catch (e) {
      if (e instanceof DOMException && e.name === 'AbortError') {
        // Người dùng bấm Dừng: máy chủ lưu phần đã viết kèm "(Đã dừng.)" — hiện giống vậy. Chưa kịp bắt đầu thì như chưa gửi.
        if (convId === null) {
          setMsgs((m) => m.slice(0, -2));
          setText(message);
        } else patch((a) => ({ role: 'assistant', tools: a.tools, stopped: true, text: a.text.trim() ? `${a.text.trim()}\n\n${STOP_NOTE}` : STOP_NOTE }));
        setTimeout(loadStatus, 1000);   // máy chủ ghi nhật ký / token sau khi thấy yêu cầu bị huỷ
      } else {
        // Bỏ câu hỏi chưa được trả lời để người dùng gửi lại; máy chủ không lưu lượt lỗi.
        setMsgs((m) => m.slice(0, -2));
        setText(message);
        toast(errorText(e), 'error');
      }
    } finally {
      abortRef.current = null;
      setBusy(false);
      loadStatus();
      if (cur === null && convId !== null) {
        setCur(convId);
        loadConvs();
      }
    }
  }

  const stop = () => abortRef.current?.abort();

  return (
    <div className="ai-layout">
      <aside className="ai-side">
        <button className="btn btn-primary ai-new" onClick={newChat} disabled={busy}><MessageSquarePlus size={15} /> Hội thoại mới</button>
        {status?.agent?.schedules && (
          <button className="btn ai-new" onClick={() => setSchedOpen(true)} disabled={busy} data-testid="ai-sched-open"><CalendarClock size={15} /> Lịch hỏi định kỳ</button>
        )}
        {!!status?.agent?.pending && (
          <button className="btn ai-new ai-pending" onClick={() => setPendingOpen(true)} data-testid="ai-pending">
            <TriangleAlert size={15} /> {status.agent.pending} đề xuất chờ bạn duyệt</button>
        )}
        {pendingOpen && <PendingDialog onClose={() => { setPendingOpen(false); loadStatus(); }} onOpenConversation={(id) => { setPendingOpen(false); loadStatus(); open(id); }} />}
        {schedOpen && <SchedulesDialog onClose={() => { setSchedOpen(false); loadConvs(); }} onOpenConversation={(id) => { loadConvs(); open(id); }} />}
        <div className="ai-convs">
          {convs.map((c) => (
            <div key={c.id} className={'ai-conv' + (c.id === cur ? ' on' : '')} onClick={() => open(c.id)} title={c.title}>
              <div className="ai-conv-title">{c.title}</div>
              <div className="muted small">{fmtDateTime(c.updated_at)}</div>
              <button className="icon-btn ai-conv-del" aria-label="Xoá hội thoại" onClick={(e) => { e.stopPropagation(); remove(c); }}><Trash2 size={14} /></button>
            </div>
          ))}
          {convs.length === 0 && <div className="muted small pad">Chưa có hội thoại.</div>}
        </div>
      </aside>
      <section className="ai-main">
        {status && !ready && (
          <div className="einv-bar warn">
            <TriangleAlert size={15} />
            {!status.quota.user_enabled ? 'Tài khoản của bạn đang bị tạm ngừng dùng AI — liên hệ quản trị.'
              : !status.enabled ? 'Chức năng AI đang tắt (Trợ lý AI › Quản trị AI, hoặc cấu hình máy chủ Assistant:Enabled).'
              : 'Chưa cấu hình nhà cung cấp AI cho đơn vị. Quản trị vào Trợ lý AI › Quản trị AI để chọn nhà cung cấp và nhập khoá.'}
          </div>
        )}
        <div className="ai-thread">
          {msgs.length === 0 ? (
            <div className="ai-empty">
              <Sparkles size={28} />
              <h3 data-testid="ai-name">{status?.assistant?.name ?? 'Trợ lý AI'}</h3>
              <p className="muted" style={{ whiteSpace: 'pre-wrap' }} data-testid="ai-greeting">{status?.assistant?.greeting ?? ''}</p>
              <div className="ai-suggest" data-testid="ai-suggest">
                {(status?.assistant?.suggestions ?? []).map((s) => <button key={s} className="ai-chip" disabled={!ready || busy} onClick={() => send(s)}>{s}</button>)}
              </div>
            </div>
          ) : msgs.map((m, i) => (
            <div key={i} className={'ai-msg ' + m.role}>
              {m.role === 'assistant' && m.tools.length > 0 && <ToolTrace tools={m.tools} />}
              {m.role === 'assistant' && m.tools.filter((t) => t.action_id && actions[t.action_id]).map((t) => (
                <ActionCard key={t.action_id!} a={actions[t.action_id!]} onChange={(x) => setActions((s) => ({ ...s, [x.id]: x }))} />
              ))}
              {m.role === 'assistant' && !!m.running?.length && (
                <div className="ai-running" data-testid="ai-running"><Database size={13} /> Đang tra: {m.running.map((n) => TOOL_LABEL[n] ?? n).join(', ')}…</div>
              )}
              {m.pending ? <div className="ai-typing"><span /><span /><span /> <span className="muted small">{m.running?.length || m.tools.length ? 'Đang tra số liệu…' : 'Đang soạn trả lời…'}</span></div>
                : m.role === 'assistant' ? <div className={'ai-md' + (m.streaming ? ' streaming' : '') + (m.stopped ? ' stopped' : '')} data-testid={m.streaming ? 'ai-streaming' : undefined}>{renderMarkdown(m.text)}</div>
                : <div className="ai-bubble">{m.text}</div>}
            </div>
          ))}
          <div ref={endRef} />
        </div>
        <div className="ai-input">
          <textarea className="inp" rows={2} maxLength={2000} value={text} disabled={!ready} placeholder={ready ? 'Nhập câu hỏi… (Enter để gửi, Shift+Enter xuống dòng)' : 'Trợ lý chưa sẵn sàng'}
            onChange={(e) => setText(e.target.value)} onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); send(); } }} />
          {busy ? <button className="btn" onClick={stop} aria-label="Dừng" title="Dừng trả lời (phần đã viết được giữ lại)" data-testid="ai-stop"><Square size={14} fill="currentColor" /></button>
            : <button className="btn btn-primary" disabled={!ready || !text.trim()} onClick={() => send()} aria-label="Gửi"><SendHorizontal size={16} /></button>}
        </div>
        <div className="ai-note muted small">
          Câu hỏi và số liệu trợ lý tra được sẽ gửi tới {status ? `${status.provider_label} · mô hình ${status.model}` : 'nhà cung cấp AI'} để soạn câu trả lời{status?.privacy ? ' (thông tin nhận diện như MST, điện thoại, email, tên đối tượng được che trước khi gửi)' : ''}. Kiểm tra lại số liệu quan trọng trên sổ sách trước khi dùng.
          {status && <span data-testid="ai-quota"> · Tháng này đã dùng {fmtMoney(status.quota.used)} token{status.quota.limit > 0 ? ` / hạn mức ${fmtMoney(status.quota.limit)}` : ''}.</span>}
          {!!status?.knowledge?.documents && <span data-testid="ai-knowledge"> · Kho kiến thức: {status.knowledge.documents} tài liệu.</span>}
          {status?.agent?.enabled && <span data-testid="ai-agent-on"> · Trợ lý được đề xuất {agentScope(status.agent)} — chỉ thực hiện khi bạn bấm Duyệt.</span>}
          {status?.tools && status.tools.allowed < status.tools.total && <span data-testid="ai-tools-limited"> · Theo quyền của bạn, trợ lý dùng được {status.tools.allowed}/{status.tools.total} công cụ tra cứu.</span>}
        </div>
      </section>
    </div>
  );
}

/** Đề xuất của trợ lý đang chờ bạn duyệt (222) — mọi hội thoại, kể cả lịch hỏi chạy khi bạn vắng mặt. */
function PendingDialog({ onClose, onOpenConversation }: { onClose: () => void; onOpenConversation: (id: number) => void }) {
  const [rows, setRows] = useState<AgentAction[] | null>(null);
  useEffect(() => { get<AgentAction[]>('/assistant/actions?status=pending').then(setRows, (e) => toast(errorText(e), 'error')); }, []);
  return (
    <Dialog title="Đề xuất của trợ lý chờ bạn duyệt" onClose={onClose} width={860}>
      <div data-testid="ai-pending-list">
        {rows === null ? <div className="muted">Đang tải…</div> : rows.length === 0 ? <div className="muted">Không còn đề xuất nào chờ duyệt.</div> : rows.map((a) => (
          <div key={a.id}>
            <ActionCard a={a} onChange={(x) => setRows((rs) => (rs ?? []).map((r) => (r.id === x.id ? x : r)))} />
            {a.conversation_id && <button className="link-btn small" onClick={() => onOpenConversation(a.conversation_id!)}>Mở hội thoại của đề xuất này</button>}
          </div>
        ))}
      </div>
    </Dialog>
  );
}

function parseTools(t: Trace[] | string | null): Trace[] {
  if (!t) return [];
  if (typeof t !== 'string') return t;
  try {
    const v = JSON.parse(t);
    return Array.isArray(v) ? v : [];
  } catch {
    return [];
  }
}

function ToolTrace({ tools }: { tools: Trace[] }) {
  const [open, setOpen] = useState(false);
  const errs = tools.filter((t) => t.is_error).length;
  return (
    <div className="ai-trace">
      <button className="ai-trace-head" onClick={() => setOpen(!open)}>
        {open ? <ChevronDown size={13} /> : <ChevronRight size={13} />}<Database size={13} /> Đã tra {tools.length} lần{errs > 0 ? ` (${errs} lỗi)` : ''}
      </button>
      {open && (
        <ul>
          {tools.map((t, i) => (
            <li key={i} className={t.is_error ? 'text-err' : undefined}>
              <b>{TOOL_LABEL[t.name] ?? t.name}</b>{' '}
              <span className="muted">{Object.entries(t.input ?? {}).map(([k, v]) => `${k}=${typeof v === 'object' ? JSON.stringify(v) : String(v)}`).join(', ')}</span>
              {' — '}{t.summary}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

// ---------------------------------------------------------------- Markdown tối giản (dựng phần tử React, không chèn HTML)

function inline(s: string, key: string): ReactNode[] {
  const out: ReactNode[] = [];
  const re = /(\*\*[^*]+\*\*|`[^`]+`)/g;
  let last = 0;
  let m: RegExpExecArray | null;
  let n = 0;
  while ((m = re.exec(s))) {
    if (m.index > last) out.push(s.slice(last, m.index));
    const tok = m[0];
    out.push(tok.startsWith('**') ? <b key={`${key}-${n++}`}>{tok.slice(2, -2)}</b> : <code key={`${key}-${n++}`}>{tok.slice(1, -1)}</code>);
    last = m.index + tok.length;
  }
  if (last < s.length) out.push(s.slice(last));
  return out;
}

const isRow = (l: string) => /^\s*\|.*\|\s*$/.test(l);
const cells = (l: string) => l.trim().replace(/^\||\|$/g, '').split('|').map((c) => c.trim());
const isNum = (c: string) => /^[-+(]?[\d.,]+%?\)?$/.test(c.replace(/\s|đ$/g, ''));

export function renderMarkdown(src: string): ReactNode[] {
  const lines = (src ?? '').replace(/\r/g, '').split('\n');
  const out: ReactNode[] = [];
  let i = 0;
  let k = 0;
  while (i < lines.length) {
    const l = lines[i];
    if (!l.trim()) { i++; continue; }
    if (isRow(l) && i + 1 < lines.length && /^\s*\|?\s*:?-{2,}/.test(lines[i + 1])) {
      const head = cells(l);
      i += 2;
      const body: string[][] = [];
      while (i < lines.length && isRow(lines[i])) body.push(cells(lines[i++]));
      out.push(
        <div key={k++} className="ai-table-wrap">
          <table className="ai-table">
            <thead><tr>{head.map((c, j) => <th key={j}>{inline(c, `h${j}`)}</th>)}</tr></thead>
            <tbody>{body.map((r, ri) => <tr key={ri}>{r.map((c, j) => <td key={j} className={isNum(c) ? 'num' : undefined}>{inline(c, `c${ri}-${j}`)}</td>)}</tr>)}</tbody>
          </table>
        </div>,
      );
      continue;
    }
    const h = /^(#{1,4})\s+(.*)$/.exec(l);
    if (h) {
      out.push(<div key={k++} className="ai-h">{inline(h[2], `t${k}`)}</div>);
      i++;
      continue;
    }
    if (/^\s*([-*•]|\d+[.)])\s+/.test(l)) {
      const ordered = /^\s*\d/.test(l);
      const items: string[] = [];
      while (i < lines.length && /^\s*([-*•]|\d+[.)])\s+/.test(lines[i])) items.push(lines[i++].replace(/^\s*([-*•]|\d+[.)])\s+/, ''));
      const List = ordered ? 'ol' : 'ul';
      out.push(<List key={k++}>{items.map((it, j) => <li key={j}>{inline(it, `l${k}-${j}`)}</li>)}</List>);
      continue;
    }
    // Dòng đầu luôn thuộc đoạn (kể cả dòng "|…|" không có dòng kẻ bảng) để vòng lặp luôn tiến.
    const para: string[] = [lines[i++]];
    while (i < lines.length && lines[i].trim() && !isRow(lines[i]) && !/^(#{1,4})\s|^\s*([-*•]|\d+[.)])\s+/.test(lines[i])) para.push(lines[i++]);
    out.push(<p key={k++}>{para.map((p, j) => <Fragment key={j}>{j > 0 && <br />}{inline(p, `p${k}-${j}`)}</Fragment>)}</p>);
  }
  return out;
}

/** Phạm vi đề xuất của trợ lý ghi ở chân màn hình: chứng từ nháp (loại được bật), danh mục, thao tác CRM. */
function agentScope(a: { voucher_types: string[]; actions?: { code: string }[] }) {
  const codes = (a.actions ?? []).map((x) => x.code);
  const parts: string[] = [];
  if (a.voucher_types.length) parts.push(`lập chứng từ nháp (${a.voucher_types.join(', ')})`);
  if (codes.some((c) => !c.startsWith('crm_') && c.endsWith('_create'))) parts.push('thêm danh mục');
  if (codes.some((c) => c.startsWith('crm_'))) parts.push('thao tác CRM (việc chăm sóc, phiếu yêu cầu, cơ hội, khách tiềm năng, chuyển thành khách hàng)');
  return parts.length ? parts.join(', ') : 'thao tác';
}
