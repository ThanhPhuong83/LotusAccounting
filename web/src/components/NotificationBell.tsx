import { useCallback, useEffect, useRef, useState } from 'react';
import { AlertOctagon, AlertTriangle, Bell, CheckCheck, Info, RefreshCw } from 'lucide-react';
import { BACKGROUND, errorText, get, post } from '../lib/api';
import { fmtDateTime } from '../lib/format';
import { openApprovalDoc } from '../screens/system/ApprovalScreens';

/**
 * Chuông thông báo (242): việc của chính người dùng và việc cần làm của đơn vị. Số trên chuông = số thông báo chưa đọc; hết chưa đọc mà còn việc tồn → chấm nhỏ.
 * Tự hỏi máy chủ mỗi phút khi trang đang hiện (không tính là thao tác — vẫn tự kết thúc phiên theo chính sách), và khi quay lại trang, mở chuông, chuyển màn.
 */
type Doc = { doc_kind: string; doc_type: string; voucher_id: number | null; order_id: number | null };
type Item = { key: string; scope: 'me' | 'company'; severity: 'high' | 'warn' | 'info'; title: string; detail: string | null; count: number; at: string | null; route: string; doc: Doc | null; unread: boolean };

const EVERY = 60_000;
const ICON = { high: <AlertOctagon size={16} />, warn: <AlertTriangle size={16} />, info: <Info size={16} /> };

export function NotificationBell({ companyId, route, canOpen, onNavigate }: { companyId: number | null; route: string; canOpen: (key: string) => boolean; onNavigate: (key: string) => void }) {
  const [items, setItems] = useState<Item[] | null>(null);
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const box = useRef<HTMLDivElement>(null);
  const seq = useRef(0);
  const last = useRef(0);

  const load = useCallback(async (opts: { background?: boolean; refresh?: boolean } = {}) => {
    if (!companyId) return;
    const my = ++seq.current;
    last.current = Date.now();
    if (!opts.background) setBusy(true);
    try {
      const r = await get<{ items: Item[] }>('/notifications', { refresh: opts.refresh || undefined }, opts.background ? BACKGROUND : undefined);
      if (my === seq.current) { setItems(r.items); setErr(''); }
    } catch (e) {
      if (my === seq.current && !opts.background) setErr(errorText(e));
    } finally {
      if (my === seq.current) setBusy(false);
    }
  }, [companyId]);

  useEffect(() => {
    setItems(null); setErr(''); setOpen(false);
    void load({ background: true });
    const tick = () => { if (document.visibilityState === 'visible') void load({ background: true }); };
    const back = () => { if (document.visibilityState === 'visible' && Date.now() - last.current > 15_000) void load({ background: true }); };
    const t = window.setInterval(tick, EVERY);
    document.addEventListener('visibilitychange', back);
    return () => { seq.current++; window.clearInterval(t); document.removeEventListener('visibilitychange', back); };
  }, [load]);
  // Chuyển màn (thường là vừa xử lý xong một việc): cập nhật lại, không dồn dập.
  useEffect(() => { if (last.current && Date.now() - last.current > 10_000) void load({ background: true }); }, [route]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (!open) return;
    const away = (e: MouseEvent) => { if (!box.current?.contains(e.target as Node)) setOpen(false); };
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false); };
    window.addEventListener('mousedown', away); window.addEventListener('keydown', esc);
    return () => { window.removeEventListener('mousedown', away); window.removeEventListener('keydown', esc); };
  }, [open]);

  // Chỉ hiện việc mà người dùng mở được màn xử lý.
  const list = (items ?? []).filter((i) => canOpen(i.route));
  const unread = list.filter((i) => i.unread);

  function markRead(rows: Item[]) {
    if (!rows.length) return;
    const keys = new Set(rows.map((r) => r.key));
    seq.current++;   // lượt tải đang chạy đọc trước khi đánh dấu — bỏ, không để hiện lại chưa đọc
    setBusy(false);
    setItems((l) => l?.map((i) => (keys.has(i.key) ? { ...i, unread: false } : i)) ?? l);
    post('/notifications/read', { items: rows.map((r) => ({ key: r.key, count: r.count })) }).catch(() => void load({ background: true }));
  }
  function pick(i: Item) {
    if (i.unread) markRead([i]);
    setOpen(false);
    if (i.doc && (i.doc.voucher_id || i.doc.order_id || i.doc.doc_kind === 'cash_request')) openApprovalDoc(i.doc);
    else onNavigate(i.route);
  }

  if (!companyId) return null;
  const label = unread.length ? `Thông báo — ${unread.length} chưa đọc` : 'Thông báo';
  const group = (title: string, rows: Item[]) => rows.length > 0 && (
    <section key={title}>
      <div className="top-menu-sec">{title}</div>
      {[...rows].sort((a, b) => Number(b.unread) - Number(a.unread)).map((i) => (
        <button key={i.key} type="button" className={`notif-item notif-${i.severity}` + (i.unread ? ' is-unread' : '')} data-testid="notif-item" data-key={i.key} onClick={() => pick(i)}>
          <span className="notif-ico">{ICON[i.severity]}</span>
          <span className="notif-text">
            <b>{i.title}</b>
            {i.detail && <span>{i.detail}</span>}
            {i.at && <small>{fmtDateTime(i.at)}</small>}
          </span>
          {i.unread && <span className="notif-dot" aria-label="chưa đọc" />}
        </button>
      ))}
    </section>
  );
  return (
    <div className="top-menu-wrap" ref={box}>
      <button className="top-chip notif-btn" data-testid="notif-bell" title={label} aria-label={label} aria-expanded={open}
        onClick={() => { setOpen(!open); if (!open) void load(); }}>
        <Bell size={16} />
        {unread.length > 0 ? <em className="notif-badge" data-testid="notif-badge">{unread.length > 99 ? '99+' : unread.length}</em> : list.length > 0 && <em className="notif-badge is-dot" />}
      </button>
      {open && (
        <div className="top-menu top-menu-right notif-panel" data-testid="notif-panel" role="dialog" aria-label="Thông báo">
          <div className="top-menu-head">
            <Bell size={15} /> <span className="grow">Thông báo</span>
            <button type="button" className="notif-act" disabled={!unread.length} onClick={() => markRead(unread)} title="Đánh dấu tất cả đã đọc" aria-label="Đánh dấu tất cả đã đọc"><CheckCheck size={16} /></button>
            <button type="button" className="notif-act" disabled={busy} onClick={() => void load({ refresh: true })} title="Tải lại" aria-label="Tải lại thông báo"><RefreshCw size={15} className={busy ? 'spin' : ''} /></button>
          </div>
          <div className="notif-list">
            {err && <div className="form-error">{err}</div>}
            {items === null && !err && <div className="notif-empty">Đang tải…</div>}
            {items !== null && list.length === 0 && <div className="notif-empty">Không có thông báo nào.</div>}
            {group('Của bạn', list.filter((i) => i.scope === 'me'))}
            {group('Việc của đơn vị', list.filter((i) => i.scope === 'company'))}
          </div>
        </div>
      )}
    </div>
  );
}
