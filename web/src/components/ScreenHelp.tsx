import { useEffect, useState } from 'react';
import { CircleHelp, MessageSquareWarning, Save, Trash2 } from 'lucide-react';
import { Dialog, confirmDialog, toast } from './ui';
import { del, errorText, keyPath, get, post, put } from '../lib/api';
import { fmtDateTime } from '../lib/format';
import { getSession } from '../lib/session';

/**
 * Hướng dẫn theo màn hình + góp ý / báo lỗi (210) — hai nút ở đầu mỗi màn. Hướng dẫn dùng chung mọi đơn vị (quản trị hệ thống soạn, chữ thuần:
 * "# " tiêu đề, "- " gạch đầu dòng); phiếu góp ý ghi kèm màn đang dùng.
 */
type Guide = { screen_key: string; body: string; updated_at: string; updated_by: string | null } | null;

let guideKeys: Set<string> | null = null;
let guideKeysLoading: Promise<void> | null = null;
const loadGuideKeys = () => (guideKeysLoading ??= get<string[]>('/screen-guides').then((k) => { guideKeys = new Set(k); }, () => { guideKeys = new Set(); }));

/** Hiển thị chữ thuần thành đoạn / tiêu đề / gạch đầu dòng (không dựng HTML từ nội dung). */
export function GuideText({ body }: { body: string }) {
  const blocks: { kind: 'h' | 'p' | 'ul'; lines: string[] }[] = [];
  for (const raw of body.split(/\r?\n/)) {
    const line = raw.trimEnd();
    if (!line.trim()) { blocks.push({ kind: 'p', lines: [] }); continue; }
    if (line.startsWith('# ')) { blocks.push({ kind: 'h', lines: [line.slice(2)] }); continue; }
    const last = blocks[blocks.length - 1];
    if (line.startsWith('- ')) {
      if (last?.kind === 'ul') last.lines.push(line.slice(2)); else blocks.push({ kind: 'ul', lines: [line.slice(2)] });
      continue;
    }
    if (last?.kind === 'p' && last.lines.length) last.lines.push(line); else blocks.push({ kind: 'p', lines: [line] });
  }
  return (
    <div className="guide-text" data-testid="guide-text">
      {blocks.filter((b) => b.lines.length).map((b, i) =>
        b.kind === 'h' ? <h4 key={i} style={{ margin: '10px 0 4px' }}>{b.lines[0]}</h4>
          : b.kind === 'ul' ? <ul key={i} style={{ margin: '4px 0', paddingLeft: 20 }}>{b.lines.map((l, j) => <li key={j}>{l}</li>)}</ul>
            : <p key={i} style={{ margin: '4px 0' }}>{b.lines.map((l, j) => <span key={j}>{j > 0 && <br />}{l}</span>)}</p>)}
    </div>
  );
}

function GuideDialog({ screenKey, title, onClose }: { screenKey: string; title: string; onClose: () => void }) {
  const [g, setG] = useState<Guide | undefined>(undefined);
  const [edit, setEdit] = useState<string | null>(null);
  const admin = !!getSession()?.user.is_admin;
  const load = () => get<Guide>(`/screen-guides/${keyPath(screenKey)}`).then(setG, (e) => { toast(errorText(e), 'error'); setG(null); });
  useEffect(() => { void load(); }, [screenKey]);
  const save = async () => {
    try {
      await put(`/screen-guides/${keyPath(screenKey)}`, { body: edit });
      guideKeys?.add(screenKey); toast('Đã lưu hướng dẫn.'); setEdit(null); void load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const remove = async () => {
    if (!(await confirmDialog('Xoá hướng dẫn của màn này?'))) return;
    try { await del(`/screen-guides/${keyPath(screenKey)}`); guideKeys?.delete(screenKey); setEdit(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  return (
    <Dialog title={`Hướng dẫn: ${title}`} onClose={onClose} width={720} footer={admin ? (edit === null
      ? <button className="btn" onClick={() => setEdit(g?.body ?? '')} data-testid="guide-edit">Soạn hướng dẫn</button>
      : <>
        {g && <button className="btn" onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>}
        <span style={{ flex: 1 }} />
        <button className="btn" onClick={() => setEdit(null)}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="guide-save"><Save size={14} /> Lưu</button>
      </>) : undefined}>
      {edit !== null ? <>
        <textarea className="inp" aria-label="Nội dung hướng dẫn" rows={16} style={{ width: '100%', fontFamily: 'inherit' }} value={edit} onChange={(e) => setEdit(e.target.value)} />
        <div className="muted small">Chữ thuần: dòng bắt đầu "# " là tiêu đề, "- " là gạch đầu dòng; dòng trống tách đoạn. Dùng chung mọi đơn vị.</div>
      </> : g === undefined ? <div className="muted">Đang tải…</div>
        : g ? <>
          <GuideText body={g.body} />
          <div className="muted small" style={{ marginTop: 10 }}>Cập nhật {fmtDateTime(g.updated_at)}{g.updated_by ? ` — ${g.updated_by}` : ''}.</div>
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

export function ScreenHelp({ screenKey, title }: { screenKey: string; title: string }) {
  const [open, setOpen] = useState<'guide' | 'issue' | null>(null);
  const [, setV] = useState(0);
  useEffect(() => { void loadGuideKeys().then(() => setV((v) => v + 1)); }, []);
  const has = guideKeys?.has(screenKey);
  return (
    <>
      <button className={'icon-btn' + (has ? ' is-on' : '')} onClick={() => setOpen('guide')} title={has ? 'Hướng dẫn màn này' : 'Hướng dẫn (chưa có)'} data-testid="screen-guide">
        <CircleHelp size={15} />
      </button>
      <button className="icon-btn" onClick={() => setOpen('issue')} title="Góp ý / báo lỗi về màn này" data-testid="screen-issue">
        <MessageSquareWarning size={15} />
      </button>
      {open === 'guide' && <GuideDialog screenKey={screenKey} title={title} onClose={() => setOpen(null)} />}
      {open === 'issue' && <NewIssueDialog screenKey={screenKey} title={title} onClose={() => setOpen(null)} />}
    </>
  );
}
