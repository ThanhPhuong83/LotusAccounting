import { useEffect, useState } from 'react';
import { CircleHelp, MessageSquareWarning, RotateCcw, Save, Trash2 } from 'lucide-react';
import { Dialog, confirmDialog, toast } from './ui';
import { del, errorText, keyPath, get, post, put } from '../lib/api';
import { fmtDateTime } from '../lib/format';
import { getSession } from '../lib/session';
import { builtinGuide } from '../guides';

/**
 * Hướng dẫn theo màn hình + góp ý / báo lỗi (210) — hai nút ở đầu mỗi màn. Hướng dẫn chuẩn đóng gói cùng phần mềm (web/src/guides, 240);
 * quản trị hệ thống có thể soạn bản riêng dùng chung mọi đơn vị (thay bản chuẩn; xoá bản riêng thì quay lại bản chuẩn). Phiếu góp ý ghi kèm màn đang dùng.
 */
type Guide = { screen_key: string; body: string; updated_at: string; updated_by: string | null } | null;
type TitleOf = (screenKey: string) => string | undefined;

let guideKeys: Set<string> | null = null;
let guideKeysLoading: Promise<void> | null = null;
const loadGuideKeys = () => (guideKeysLoading ??= get<string[]>('/screen-guides').then((k) => { guideKeys = new Set(k); }, () => { guideKeys = new Set(); }));

/** Chữ trong một dòng: "[[mã màn]]" / "[[mã màn|chữ]]" thành liên kết mở màn (màn không tồn tại → chữ thường). */
function Inline({ text, titleOf }: { text: string; titleOf?: TitleOf }) {
  const parts = text.split(/(\[\[[a-z0-9/-]+(?:\|[^\]]+)?\]\])/g);
  return <>{parts.map((x, i) => {
    const m = /^\[\[([a-z0-9/-]+)(?:\|([^\]]+))?\]\]$/.exec(x);
    if (!m) return <span key={i}>{x}</span>;
    const title = titleOf?.(m[1]);
    const label = m[2] ?? title ?? m[1];
    return title ? <a key={i} href={'#/' + m[1]} data-testid="guide-link">{label}</a> : <b key={i}>{label}</b>;
  })}</>;
}

/**
 * Hiển thị chữ thuần (không dựng HTML từ nội dung): "# " tiêu đề, "- " gạch đầu dòng, "1. " bước đánh số, "! " ô lưu ý, dòng trống tách đoạn,
 * "[[mã màn]]" liên kết.
 */
export function GuideText({ body, titleOf }: { body: string; titleOf?: TitleOf }) {
  const blocks: { kind: 'h' | 'p' | 'ul' | 'ol' | 'note'; lines: string[] }[] = [];
  for (const raw of body.split(/\r?\n/)) {
    const line = raw.trimEnd();
    if (!line.trim()) { blocks.push({ kind: 'p', lines: [] }); continue; }
    if (line.startsWith('# ')) { blocks.push({ kind: 'h', lines: [line.slice(2)] }); continue; }
    const last = blocks[blocks.length - 1];
    const item = (kind: 'ul' | 'ol' | 'note', text: string) => {
      if (last?.kind === kind) last.lines.push(text); else blocks.push({ kind, lines: [text] });
    };
    if (line.startsWith('- ')) { item('ul', line.slice(2)); continue; }
    const ol = /^\d+\.\s+(.*)$/.exec(line);
    if (ol) { item('ol', ol[1]); continue; }
    if (line.startsWith('! ')) { item('note', line.slice(2)); continue; }
    if (last?.kind === 'p' && last.lines.length) last.lines.push(line); else blocks.push({ kind: 'p', lines: [line] });
  }
  const T = (l: string) => <Inline text={l} titleOf={titleOf} />;
  return (
    <div className="guide-text" data-testid="guide-text">
      {blocks.filter((b) => b.lines.length).map((b, i) =>
        b.kind === 'h' ? <h4 key={i}>{T(b.lines[0])}</h4>
          : b.kind === 'ul' ? <ul key={i}>{b.lines.map((l, j) => <li key={j}>{T(l)}</li>)}</ul>
            : b.kind === 'ol' ? <ol key={i}>{b.lines.map((l, j) => <li key={j}>{T(l)}</li>)}</ol>
              : b.kind === 'note' ? <div key={i} className="guide-note">{b.lines.map((l, j) => <div key={j}>{T(l)}</div>)}</div>
                : <p key={i}>{b.lines.map((l, j) => <span key={j}>{j > 0 && <br />}{T(l)}</span>)}</p>)}
    </div>
  );
}

function GuideDialog({ screenKey, title, titleOf, onClose }: { screenKey: string; title: string; titleOf?: TitleOf; onClose: () => void }) {
  const [g, setG] = useState<Guide | undefined>(undefined);
  const [std, setStd] = useState<string | undefined | null>(null);
  const [edit, setEdit] = useState<string | null>(null);
  const admin = !!getSession()?.user.is_admin;
  const load = () => get<Guide>(`/screen-guides/${keyPath(screenKey)}`).then(setG, (e) => { toast(errorText(e), 'error'); setG(null); });
  useEffect(() => { void load(); void builtinGuide(screenKey).then(setStd, () => setStd(undefined)); }, [screenKey]);
  const save = async () => {
    try {
      await put(`/screen-guides/${keyPath(screenKey)}`, { body: edit });
      guideKeys?.add(screenKey); toast('Đã lưu hướng dẫn riêng.'); setEdit(null); void load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const remove = async () => {
    if (!(await confirmDialog(std ? 'Bỏ hướng dẫn riêng, dùng lại hướng dẫn chuẩn của phần mềm?' : 'Xoá hướng dẫn của màn này?'))) return;
    try { await del(`/screen-guides/${keyPath(screenKey)}`); guideKeys?.delete(screenKey); setEdit(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const loading = g === undefined || std === null;
  const body = g?.body ?? std ?? null;
  return (
    <Dialog title={`Hướng dẫn: ${title}`} onClose={onClose} width={780} footer={admin ? (edit === null
      ? <>
        {g && std && <button className="btn" onClick={() => void remove()} data-testid="guide-restore"><RotateCcw size={14} /> Dùng lại hướng dẫn chuẩn</button>}
        <span style={{ flex: 1 }} />
        <button className="btn" onClick={() => setEdit(g?.body ?? std ?? '')} data-testid="guide-edit">{g ? 'Sửa hướng dẫn riêng' : std ? 'Soạn bản riêng' : 'Soạn hướng dẫn'}</button>
      </>
      : <>
        {g && <button className="btn" onClick={() => void remove()}><Trash2 size={14} /> {std ? 'Bỏ bản riêng' : 'Xoá'}</button>}
        <span style={{ flex: 1 }} />
        <button className="btn" onClick={() => setEdit(null)}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="guide-save"><Save size={14} /> Lưu</button>
      </>) : undefined}>
      {edit !== null ? <>
        <textarea className="inp" aria-label="Nội dung hướng dẫn" rows={18} style={{ width: '100%', fontFamily: 'inherit' }} value={edit} onChange={(e) => setEdit(e.target.value)} />
        <div className="muted small">
          Chữ thuần: "# " tiêu đề, "- " gạch đầu dòng, "1. " bước, "! " lưu ý, [[mã màn]] liên kết sang màn khác; dòng trống tách đoạn. Bản riêng dùng chung mọi đơn vị
          {std ? ', thay hướng dẫn chuẩn của phần mềm (bỏ bản riêng thì dùng lại bản chuẩn).' : '.'}
        </div>
      </> : loading ? <div className="muted">Đang tải…</div>
        : body ? <>
          <GuideText body={body} titleOf={titleOf} />
          <div className="muted small" style={{ marginTop: 10 }}>
            {g ? <>Hướng dẫn riêng của đơn vị — cập nhật {fmtDateTime(g.updated_at)}{g.updated_by ? ` — ${g.updated_by}` : ''}.</> : 'Hướng dẫn chuẩn của phần mềm.'}
            {' '}Còn vướng mắc: bấm nút Góp ý / báo lỗi cạnh nút này.
          </div>
        </> : <div className="muted">Màn này chưa có hướng dẫn.{admin ? ' Bấm "Soạn hướng dẫn" để viết.' : ' Có thể gửi câu hỏi qua nút Góp ý / báo lỗi.'}</div>}
    </Dialog>
  );
}

export function NewIssueDialog({ screenKey, title, errorRef, onClose }: { screenKey: string; title: string; errorRef?: string; onClose: () => void }) {
  const [kind, setKind] = useState(errorRef ? 'bug' : 'question');
  const [subject, setSubject] = useState('');
  const [body, setBody] = useState('');
  const [ref, setRef] = useState(errorRef ?? '');
  const [busy, setBusy] = useState(false);
  const send = async () => {
    setBusy(true);
    try {
      const r = await post<{ id: number }>('/issues', {
        kind, title: subject, body, screen_key: screenKey, screen_title: title, error_ref: ref || null,
        client_info: `${navigator.userAgent.slice(0, 200)} · ${window.innerWidth}×${window.innerHeight}`,
      });
      toast(`Đã gửi phiếu #${r.id}. Theo dõi ở Hệ thống › Góp ý / báo lỗi.`);
      onClose();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  };
  return (
    <Dialog title="Góp ý / báo lỗi" onClose={onClose} width={640} footer={<>
      <span style={{ flex: 1 }} />
      <button className="btn" onClick={onClose}>Huỷ</button>
      <button className="btn btn-primary" disabled={busy} onClick={() => void send()} data-testid="issue-send">Gửi</button>
    </>}>
      <div style={{ display: 'grid', gridTemplateColumns: '120px 1fr', gap: '8px 10px', alignItems: 'start' }}>
        <label>Màn hình</label><div className="muted">{title}</div>
        <label>Loại</label>
        <select className="inp" aria-label="Loại phiếu" value={kind} onChange={(e) => setKind(e.target.value)}>
          <option value="bug">Báo lỗi</option><option value="question">Hỏi cách dùng</option><option value="request">Đề xuất</option>
        </select>
        <label>Tiêu đề</label><input className="inp" aria-label="Tiêu đề phiếu" maxLength={200} value={subject} onChange={(e) => setSubject(e.target.value)} />
        <label>Nội dung</label>
        <textarea className="inp" aria-label="Nội dung phiếu" rows={7} value={body} onChange={(e) => setBody(e.target.value)}
          placeholder={kind === 'bug' ? 'Đang làm gì, bấm gì, thấy gì, mong muốn gì…' : ''} />
        <label>Mã lỗi</label><input className="inp" aria-label="Mã lỗi" maxLength={40} value={ref} onChange={(e) => setRef(e.target.value)} placeholder="nếu thông báo lỗi có mã" />
      </div>
    </Dialog>
  );
}

export function ScreenHelp({ screenKey, title, titleOf }: { screenKey: string; title: string; titleOf?: TitleOf }) {
  const [open, setOpen] = useState<'guide' | 'issue' | null>(null);
  const [, setV] = useState(0);
  const [std, setStd] = useState(false);
  useEffect(() => {
    void loadGuideKeys().then(() => setV((v) => v + 1));
    void builtinGuide(screenKey).then((x) => setStd(!!x), () => setStd(false));
  }, [screenKey]);
  const has = std || guideKeys?.has(screenKey);
  return (
    <>
      <button className={'icon-btn' + (has ? ' is-on' : '')} onClick={() => setOpen('guide')} title={has ? 'Hướng dẫn màn này' : 'Hướng dẫn (chưa có)'} data-testid="screen-guide">
        <CircleHelp size={15} />
      </button>
      <button className="icon-btn" onClick={() => setOpen('issue')} title="Góp ý / báo lỗi về màn này" data-testid="screen-issue">
        <MessageSquareWarning size={15} />
      </button>
      {open === 'guide' && <GuideDialog screenKey={screenKey} title={title} titleOf={titleOf} onClose={() => setOpen(null)} />}
      {open === 'issue' && <NewIssueDialog screenKey={screenKey} title={title} onClose={() => setOpen(null)} />}
    </>
  );
}
