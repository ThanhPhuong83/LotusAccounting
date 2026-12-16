import { useEffect, useRef, useState, type CSSProperties } from 'react';
import { Maximize2, MessageCircleQuestion, Minimize2, X } from 'lucide-react';
import { can, moduleOn } from '../../lib/session';
import { errorText, get, keyPath, post } from '../../lib/api';
import { allBuiltinGuides } from '../../guides';
import { GuideText } from '../ScreenHelp';
import { renderMarkdown, TOOL_LABEL } from '../../screens/assistant/AssistantScreen';
import { HelpIndex, NOT_FOUND, chunkGuide, chunkTitle, replyOpener, type HelpChunk } from '../../lib/helpSearch';
import { clearRecentError, explainError, getRecentError, onHelpChatAsk, onRecentError, type HelpChatAsk, type RecentError } from '../../lib/helpChatBus';
import { useFloatingChat } from './useFloatingChat';
import { useChatResize } from './useChatResize';

/**
 * Hộp chat hướng dẫn (241) — nút nổi góc phải dưới trên mọi màn, kéo để di chuyển, kéo góc để đổi cỡ.
 * - Kho hướng dẫn: tìm ngay trong hướng dẫn màn hình (nút "?"), không gửi gì đi, không cần quyền AI.
 * - Hỏi AI: AI trả lời theo các đoạn hướng dẫn tìm được; "Tra dữ liệu thật" cho AI tra số liệu chỉ đọc theo quyền.
 *   Không lưu hội thoại; mỗi lượt vẫn ghi nhật ký và tính hạn mức AI.
 * - Lỗi vừa gặp (5 phút): chấm đỏ trên nút, thẻ lỗi có nút Giải thích.
 */

export type HelpScreen = { key: string; title: string; keywords?: string };
type Mode = 'kb' | 'ai';
type Trace = { name: string; is_error: boolean };
type Msg = { from: 'user' | 'kb' | 'ai' | 'note'; text: string; chunk?: HelpChunk; sources?: HelpChunk[]; tools?: Trace[]; usedData?: boolean };
type Status = { enabled: boolean; configured: boolean; quota: { limit: number; used: number }; tools: { allowed: number } };
type HelpReply = { answer: string; tools: Trace[]; used_data: boolean };

const MODE_KEY = 'erp.helpChat.mode';
const DATA_KEY = 'erp.helpChat.data';
const read = (k: string) => { try { return localStorage.getItem(k); } catch { return null; } };
const store = (k: string, v: string) => { try { localStorage.setItem(k, v); } catch { /* chỉ mất phần ghi nhớ lựa chọn */ } };

const DEFAULT_SUGGESTIONS = [
  'Cách lập phiếu chi',
  'Nhập số dư đầu kỳ',
  'Tính giá xuất kho',
  'Phát hành hoá đơn điện tử',
  'Khoá sổ kỳ kế toán',
  'Lập tờ khai thuế GTGT',
  'Thêm người dùng, phân quyền',
  'Sao lưu dữ liệu',
];

const GREETING: Msg = {
  from: 'note',
  text: 'Chào bạn! Mình là trợ lý hướng dẫn của Scarlet Sails ERP. Bạn cứ hỏi tự nhiên như hỏi đồng nghiệp, ví dụ: **lập phiếu chi thế nào**, hay **vì sao không ghi sổ được chứng từ**.',
};

let cache: { screens: HelpScreen[]; index: Promise<HelpIndex> } | null = null;
/** Dựng kho tìm kiếm một lần: hướng dẫn chuẩn + bản riêng của quản trị (bản riêng thay bản chuẩn), chỉ các màn người dùng mở được. */
function loadIndex(screens: HelpScreen[]) {
  if (cache?.screens === screens) return cache.index;
  const index = (async () => {
    const guides = await allBuiltinGuides();
    try {
      const keys = await get<string[]>('/screen-guides');
      const mine = new Set(screens.map((s) => s.key));
      await Promise.all(keys.filter((k) => mine.has(k)).map(async (k) => {
        const g = await get<{ body: string } | null>(`/screen-guides/${keyPath(k)}`).catch(() => null);
        if (g?.body) guides[k] = g.body;
      }));
    } catch { /* không tải được bản riêng: dùng bản chuẩn */ }
    return new HelpIndex(screens.flatMap((s) => (guides[s.key] ? chunkGuide(s.key, s.title, guides[s.key], s.keywords) : [])));
  })();
  cache = { screens, index };
  index.catch(() => { if (cache?.index === index) cache = null; });
  return index;
}

export default function HelpChatBox({ screens, route, onNavigate }: { screens: HelpScreen[]; route: string; onNavigate: (key: string) => void }) {
  const [open, setOpen] = useState(false);
  const { root, dragging, style, move, consumeDragClick } = useFloatingChat(open);
  const { panel, size, resizing, maximized, toggleMaximize, reset, grip } = useChatResize();
  const [question, setQuestion] = useState('');
  const [sending, setSending] = useState(false);
  const [suggestions, setSuggestions] = useState(DEFAULT_SUGGESTIONS);
  const [messages, setMessages] = useState<Msg[]>([GREETING]);
  const [mode, setMode] = useState<Mode>(() => (read(MODE_KEY) === 'ai' ? 'ai' : 'kb'));
  // null = đang kiểm tra; chuỗi = lý do không dùng được AI; '' = dùng được.
  const [aiBlocked, setAiBlocked] = useState<string | null>(null);
  const [dataAllowed, setDataAllowed] = useState(false);
  const [useData, setUseData] = useState(() => read(DATA_KEY) !== '0');
  const [recentError, setRecentError] = useState<RecentError | null>(getRecentError);
  const [pendingAsk, setPendingAsk] = useState<HelpChatAsk | null>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const titleOf = (k: string) => screens.find((s) => s.key === k)?.title;

  useEffect(() => onRecentError(setRecentError), []);
  useEffect(() => onHelpChatAsk((a) => { setOpen(true); setPendingAsk(a); }), []);
  useEffect(() => { listRef.current?.scrollTo({ top: listRef.current.scrollHeight }); }, [messages, sending, open]);

  // Kiểm quyền AI khi mở hộp lần đầu (không gọi khi người dùng chưa từng mở).
  useEffect(() => {
    if (!open || aiBlocked !== null) return;
    if (!moduleOn('ai')) { setAiBlocked('Phân hệ Trợ lý AI đang tắt ở đơn vị này.'); return; }
    if (!can('ai.use')) { setAiBlocked('Tài khoản chưa được cấp quyền dùng Trợ lý AI (ai.use).'); return; }
    get<Status>('/assistant/status').then((s) => {
      setDataAllowed(s.tools.allowed > 0);
      if (!s.enabled) setAiBlocked('Trợ lý AI đang tắt cho tài khoản này.');
      // Hạn mức 0 = không giới hạn.
      else if (s.quota.limit > 0 && s.quota.used >= s.quota.limit) setAiBlocked('Đã dùng hết hạn mức AI tháng này.');
      else if (!s.configured) setAiBlocked('Chưa cấu hình nhà cung cấp AI (Trợ lý AI › Quản trị AI).');
      else setAiBlocked('');
    }, (e) => setAiBlocked(errorText(e)));
  }, [open, aiBlocked]);

  const aiReady = aiBlocked === '';
  const active: Mode = mode === 'ai' && aiReady ? 'ai' : 'kb';
  const dataActive = active === 'ai' && dataAllowed && useData;
  const add = (m: Msg) => setMessages((cur) => [...cur, m]);

  function switchMode(next: Mode) {
    if (next === active || sending || (next === 'ai' && !aiReady)) return;
    setMode(next);
    store(MODE_KEY, next);
    add({ from: 'note', text: next === 'ai'
      ? 'Đã chuyển sang **Hỏi AI** — mình đọc hướng dẫn rồi trả lời bằng lời của mình, kèm nguồn để bạn đối chiếu.'
      : 'Đã chuyển về **Kho hướng dẫn** — mình trả lời bằng đúng đoạn hướng dẫn có sẵn.' });
  }

  /** Vài lượt gần nhất để hỏi tiếp kiểu "còn bước 3 thì sao". */
  const history = () => messages.filter((m) => m.from !== 'note' && m.text.trim()).slice(-6)
    .map((m) => ({ role: m.from === 'user' ? 'user' : 'assistant', content: m.text.slice(0, 1500) }));

  async function search(q: string) {
    try { return (await loadIndex(screens)).search(q, route); } catch { return null; }
  }

  async function askGuide(q: string, note?: string) {
    const r = await search(q);
    if (!r) { add({ from: 'note', text: (note ? note + '\n\n' : '') + 'Không tải được kho hướng dẫn. Bạn thử lại hoặc bấm nút "?" trên đầu màn hình.' }); return; }
    const best = r.hits[0];
    if (!best) { add({ from: 'note', text: (note ? note + '\n\n' : '') + NOT_FOUND }); return; }
    add({ from: 'kb', text: (note ? note + '\n\n' : '') + replyOpener(best.chunk) + '\n\n' + best.chunk.text, chunk: best.chunk });
    if (r.suggestions.length) setSuggestions(r.suggestions);
  }

  async function askAi(text: string, q?: string) {
    const r = await search(q ?? text);
    // Không khớp hướng dẫn nào và không tra dữ liệu: AI không có gì để dựa — trả lời từ kho (hỏi lại cho rõ).
    if (r && !r.hits.length && !dataActive) { add({ from: 'note', text: NOT_FOUND }); return; }
    const sources = r?.hits.map((h) => h.chunk) ?? [];
    try {
      const res = await post<HelpReply>('/assistant/help', {
        message: text, route: titleOf(route) ?? route, with_data: dataActive, history: history(),
        sources: sources.map((c) => ({ key: c.key, title: chunkTitle(c), text: c.text })),
      });
      add({ from: 'ai', text: res.answer, sources, tools: res.tools, usedData: res.used_data });
    } catch (e) {
      await askGuide(q ?? text, `AI chưa trả lời được (${errorText(e)}). Trả lời tạm từ kho hướng dẫn:`);
    }
  }

  async function ask(raw: string, q?: string) {
    const text = raw.trim();
    if (!text || sending) return;
    add({ from: 'user', text });
    setQuestion('');
    setSending(true);
    try {
      if (active === 'ai') await askAi(text, q); else await askGuide(q ?? text);
    } finally {
      setSending(false);
    }
  }

  // Câu hỏi từ ngoài (nút Giải thích): chờ biết quyền AI để chọn đúng chế độ, và không đang gửi câu khác.
  useEffect(() => {
    if (!pendingAsk || aiBlocked === null || sending) return;
    const next = pendingAsk;
    setPendingAsk(null);
    if (next.error) clearRecentError();
    void ask(next.question, next.query);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pendingAsk, aiBlocked, sending]);

  const OpenScreen = ({ k }: { k: string }) => (titleOf(k) && k !== route
    ? <button type="button" className="hc-link" data-testid="help-chat-open" onClick={() => onNavigate(k)}>Mở màn hình: {titleOf(k)}</button>
    : null);

  if (!open) {
    return (
      <div ref={root} className={'help-chat' + (dragging ? ' is-dragging' : '')} style={style}>
        <button type="button" className="hc-launcher" data-testid="help-chat-launcher" aria-label="Hỏi hướng dẫn" title="Hỏi hướng dẫn · kéo để di chuyển (Alt + phím mũi tên)"
          {...move} onClick={() => { if (!consumeDragClick()) setOpen(true); }}>
          <MessageCircleQuestion size={24} />
          {recentError && <span className="hc-badge" data-testid="help-chat-badge" aria-label="Có lỗi vừa gặp — mở để xem giải thích" />}
        </button>
      </div>
    );
  }

  return (
    <div ref={root} className={'help-chat' + (dragging ? ' is-dragging' : '') + (resizing ? ' is-resizing' : '')} style={style}>
      <section ref={panel} className={'hc-panel' + (size ? ' is-sized' : '')} data-testid="help-chat" aria-label="Trợ lý hướng dẫn"
        style={size ? ({ '--hc-w': `${size.w}px`, '--hc-h': `${size.h}px` } as CSSProperties) : undefined}
        onKeyDown={(e) => { if (e.key === 'Escape') setOpen(false); }}>
        <button type="button" className="hc-resize" aria-label="Đổi kích thước hộp chat" title="Kéo để phóng to / thu nhỏ · phím mũi tên · bấm đúp để về cỡ mặc định"
          {...grip} onDoubleClick={reset} />
        <header className="hc-head">
          <div className="hc-head-main">
            <button type="button" className="hc-drag" aria-label="Di chuyển hộp chat" title="Kéo để di chuyển · Alt + phím mũi tên" {...move}>
              <MessageCircleQuestion size={20} />
              <span><b>Trợ lý hướng dẫn</b><small>Hỏi nhanh cách dùng phần mềm</small></span>
            </button>
            <div className="hc-mode" role="radiogroup" aria-label="Cách trả lời">
              <button type="button" role="radio" aria-checked={active === 'kb'} className={active === 'kb' ? 'active' : ''} disabled={sending}
                data-testid="help-chat-mode-kb" onClick={() => switchMode('kb')}>Kho hướng dẫn</button>
              <button type="button" role="radio" aria-checked={active === 'ai'} className={active === 'ai' ? 'active' : ''} disabled={sending || !aiReady}
                data-testid="help-chat-mode-ai" title={aiBlocked === null ? 'Đang kiểm tra quyền AI…' : aiBlocked || 'AI trả lời dựa trên hướng dẫn màn hình'}
                onClick={() => switchMode('ai')}>Hỏi AI</button>
            </div>
            {active === 'ai' && dataAllowed && (
              <label className="hc-data" title="AI được tra số liệu của đơn vị theo đúng quyền của bạn, chỉ đọc. Tắt nếu chỉ hỏi cách dùng.">
                <input type="checkbox" checked={useData} disabled={sending} data-testid="help-chat-data"
                  onChange={(e) => { setUseData(e.target.checked); store(DATA_KEY, e.target.checked ? '1' : '0'); }} />
                Tra dữ liệu thật
              </label>
            )}
          </div>
          <div className="hc-actions">
            <button type="button" className="icon-btn" aria-label={maximized ? 'Thu nhỏ' : 'Phóng to'} title={maximized ? 'Thu nhỏ' : 'Phóng to'} onClick={toggleMaximize}>
              {maximized ? <Minimize2 size={15} /> : <Maximize2 size={15} />}
            </button>
            <button type="button" className="icon-btn" aria-label="Đóng" title="Đóng (Esc)" data-testid="help-chat-close" onClick={() => setOpen(false)}><X size={16} /></button>
          </div>
        </header>

        {recentError && (
          <div className="hc-error" role="status" data-testid="help-chat-error">
            <span title={recentError.message}><b>Lỗi vừa gặp:</b> {recentError.message}</span>
            <button type="button" className="btn btn-sm" disabled={sending} data-testid="help-chat-explain" onClick={() => explainError(titleOf(recentError.route))}>Giải thích</button>
            <button type="button" className="icon-btn" aria-label="Bỏ qua lỗi này" title="Bỏ qua" onClick={clearRecentError}><X size={14} /></button>
          </div>
        )}

        <div className="hc-suggest">
          {suggestions.map((s) => <button key={s} type="button" disabled={sending} onClick={() => void ask(s)}>{s}</button>)}
        </div>

        <div className="hc-list" ref={listRef} data-testid="help-chat-messages">
          {messages.map((m, i) => (
            <div key={i} className={'hc-msg hc-' + m.from} data-testid={'help-chat-msg-' + m.from}>
              {m.from === 'ai' && <div className="hc-src">{m.usedData ? 'AI trả lời · có tra dữ liệu' : 'AI trả lời'}</div>}
              {m.from === 'user' ? <div className="hc-text">{m.text}</div>
                : m.from === 'kb' && m.chunk ? (
                  <>
                    {m.text.startsWith('AI chưa trả lời được') && <div className="hc-note-line">{m.text.split('\n\n')[0]}</div>}
                    <div className="ai-md">{renderMarkdown(replyOpener(m.chunk))}</div>
                    <GuideText body={m.chunk.body} titleOf={titleOf} />
                    <OpenScreen k={m.chunk.key} />
                  </>
                ) : <div className="ai-md">{renderMarkdown(m.text)}</div>}
              {m.from === 'ai' && m.sources?.map((c, j) => (
                <details key={c.id} className="hc-cite">
                  <summary>[{j + 1}] {chunkTitle(c)}</summary>
                  <GuideText body={c.body} titleOf={titleOf} />
                  <OpenScreen k={c.key} />
                </details>
              ))}
              {!!m.tools?.length && (
                <div className="hc-tools">Đã tra: {[...new Set(m.tools.map((t) => TOOL_LABEL[t.name] ?? t.name))].join(', ')}</div>
              )}
            </div>
          ))}
          {sending && (
            <div className="hc-msg hc-kb hc-pending">
              {active === 'ai' ? (dataActive ? 'AI đang tra số liệu và soạn câu trả lời…' : 'AI đang soạn câu trả lời…') : '…'}
            </div>
          )}
        </div>

        <form className="hc-input" onSubmit={(e) => { e.preventDefault(); void ask(question); }}>
          <input placeholder={active === 'ai' ? 'Hỏi AI, ví dụ: hoá đơn đã ghi sổ muốn sửa thì làm sao' : 'Nhập câu hỏi, ví dụ: cách lập phiếu chi'}
            maxLength={2000} aria-label="Câu hỏi hướng dẫn" data-testid="help-chat-input" value={question} onChange={(e) => setQuestion(e.target.value)} autoFocus />
          <button type="submit" className="btn btn-primary" data-testid="help-chat-send" disabled={sending || !question.trim()}>{sending ? '…' : 'Gửi'}</button>
        </form>
      </section>
    </div>
  );
}
