import { useCallback, useEffect, useRef, useState } from 'react';
import '../styles/xuong.css';
import '../styles/kho.css';
import { KhoError, call, enqueue, flush, getToken, loadCache, queueSize, saveCache, setToken, uuid } from './khoApi';

// ================================================================ Máy cầm tay của kho (307): điện thoại / máy quét Android, chữ to, ô quét luôn sẵn sàng

type Me = { id: number; code: string; name: string; company_name: string; warehouse: { id: number; code: string; name: string }; receiving_bin: string | null; login_mode: 'pin' | 'badge';
  worker: { id: number; code: string; name: string } | null; open_receipts: number; open_tasks: number };
type Order = { id: number; order_no: string; delivery_date: string | null; partner_name: string; remaining: number; lines: number; blocked: string | null };
type OpenReceipt = { id: number; receipt_no: string; order_no: string; partner_name: string; started_at: string; worker_name: string | null; lines: number };
type RItem = { item_id: number; item_code: string; item_name: string; unit: string; track_lot: boolean; track_expiry: boolean; track_serial: boolean; ordered: number; received: number; here: number };
type RLine = { id: number; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; uom: string | null; uom_qty: number | null; lot_no: string | null; expiry_date: string | null; serials: string[] | null; worker_name: string | null };
type Receipt = { id: number; receipt_no: string; order_no: string; partner_name: string; status: string; items: RItem[]; lines: RLine[] };
type Scan = { kind: 'item'; item_id: number; item_code: string; item_name: string; unit: string; uom: string | null; factor: number; lot_no: string | null; expiry_date: string | null; serial: string | null; count: number | null }
  | { kind: 'bin'; bin_id: number; bin_code: string; zone_kind: string | null };
type Task = { id: number; status: 'open' | 'waiting_qc'; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; from_bin_code: string | null; receipt_no: string | null; order_no: string | null;
  partner_name: string | null; assigned_worker_name: string | null; lots: string | null; suggested_bin_id: number | null; suggested_bin_code: string | null };
type View = { kind: 'home' } | { kind: 'orders' } | { kind: 'receipt'; id: number } | { kind: 'tasks' } | { kind: 'task'; task: Task } | { kind: 'lookup' };

const n = (v: number | null | undefined) => Number(v ?? 0).toLocaleString('vi-VN', { maximumFractionDigits: 3 });
const dmy = (iso: string | null) => (iso ? iso.slice(0, 10).split('-').reverse().join('/') : '');
const ZONE: Record<string, string> = { receiving: 'Nhận hàng', storage: 'Cất trữ', picking: 'Soạn lẻ', qc: 'Chờ kiểm', shipping: 'Giao hàng', damaged: 'Hàng hỏng' };

export function KhoApp() {
  const [token, setTok] = useState(() => {
    const m = /[?&]t=([^&]+)/.exec(window.location.hash);
    if (m) { setToken(decodeURIComponent(m[1])); window.history.replaceState(null, '', '/#/kho'); }
    return getToken();
  });
  if (!token) return <Setup onDone={(t) => { setToken(t); setTok(t); }} />;
  return <Device onReset={() => { setToken(null); setTok(null); }} />;
}

function Setup({ onDone }: { onDone: (t: string) => void }) {
  const [t, setT] = useState('');
  const [err, setErr] = useState('');
  async function go() {
    setToken(t);
    try { await call('/me'); onDone(t); } catch (e) { setToken(null); setErr((e as Error).message); }
  }
  return (
    <div className="xg kh xg-setup">
      <h1>Gắn máy kho</h1>
      <p>Nhập mã máy do quản trị cấp ở Thiết lập kho theo việc, thẻ Máy cầm tay. Mỗi máy gắn một lần.</p>
      <input className="xg-input" value={t} onChange={(e) => setT(e.target.value)} placeholder="Mã máy" data-testid="kh-token" autoFocus />
      {err && <div className="xg-err">{err}</div>}
      <button className="xg-btn xg-primary" disabled={!t.trim()} onClick={() => void go()} data-testid="kh-token-save">Gắn máy</button>
    </div>
  );
}

function Device({ onReset }: { onReset: () => void }) {
  const [me, setMe] = useState<Me | null>(() => loadCache<Me>('me'));
  const [online, setOnline] = useState(true);
  const [pending, setPending] = useState(queueSize());
  const [msg, setMsg] = useState<{ text: string; bad?: boolean } | null>(null);
  const [view, setView] = useState<View>({ kind: 'home' });
  const [tick, setTick] = useState(0);
  const busy = useRef(false);
  const timer = useRef<number>(0);
  const say = useCallback((text: string, bad = false) => {
    setMsg({ text, bad }); window.clearTimeout(timer.current); timer.current = window.setTimeout(() => setMsg(null), bad ? 8000 : 2500);
    if (bad) navigator.vibrate?.(300);
  }, []);
  const refresh = useCallback(async () => {
    if (busy.current) return;
    busy.current = true;
    try {
      const errs = await flush();
      errs.forEach((e) => say(e, true));
      setPending(queueSize());
      if (queueSize() > 0) { setOnline(false); return; }
      const m = await call<Me>('/me');
      setMe(m); saveCache('me', m);
      setOnline(true);
      setTick((x) => x + 1);
    } catch (e) {
      const err = e as KhoError;
      if (err.status === 401 || err.status === 403) { say(err.message, true); if (err.status === 401) onReset(); }
      setOnline(false);
    } finally { busy.current = false; }
  }, [onReset, say]);
  useEffect(() => { void refresh(); const a = window.setInterval(() => void refresh(), 20000); return () => clearInterval(a); }, [refresh]);

  /** Thao tác ghi qua hàng đợi: mất mạng vẫn ghi được, có mạng gửi bù. */
  const act = useCallback((path: string, body: unknown, label: string) => {
    enqueue(path, body, label);
    setPending(queueSize());
    void refresh();
  }, [refresh]);

  if (!me) return <div className="xg kh xg-setup"><h1>Đang kết nối…</h1>{!online && <p>Chưa kết nối được máy chủ. Kiểm tra mạng.</p>}<button className="xg-btn" onClick={onReset}>Gắn lại mã máy</button></div>;
  const back = () => setView({ kind: 'home' });
  return (
    <div className="xg kh">
      <header className="xg-head kh-head">
        <div><b>Kho {me.warehouse.code}</b> <span className="xg-muted">{me.name}</span></div>
        {me.worker && <button className="xg-chip" onClick={() => void call('/logout', {}).then(() => { back(); void refresh(); }, (e) => say((e as Error).message, true))} data-testid="kh-logout">{me.worker.name} ✕</button>}
        <span className={online ? 'xg-on' : 'xg-off'} data-testid="kh-online">{online ? 'Đã kết nối' : 'Mất mạng'}{pending > 0 ? ` · chờ gửi ${pending}` : ''}</span>
      </header>
      {msg && <div className={msg.bad ? 'xg-toast xg-bad' : 'xg-toast'} data-testid="kh-msg">{msg.text}</div>}
      <main className="xg-main kh-main">
        {!me.worker ? <Login me={me} onDone={() => void refresh()} say={say} />
          : view.kind === 'home' ? (
            <div className="kh-home">
              <button className="xg-btn xg-big xg-primary" onClick={() => setView({ kind: 'orders' })} data-testid="kh-go-receive">Nhận hàng{me.open_receipts ? ` (${me.open_receipts} phiếu đang mở)` : ''}</button>
              <button className="xg-btn xg-big xg-go" onClick={() => setView({ kind: 'tasks' })} data-testid="kh-go-putaway">Cất hàng{me.open_tasks ? ` (${me.open_tasks} việc)` : ''}</button>
              <button className="xg-btn xg-big" onClick={() => setView({ kind: 'lookup' })} data-testid="kh-go-lookup">Tra mã</button>
              <div className="xg-muted">{me.company_name} · {me.warehouse.name}{me.receiving_bin ? ` · vị trí nhận hàng ${me.receiving_bin}` : ''}</div>
            </div>
          ) : view.kind === 'orders' ? <Orders onBack={back} onOpen={(id) => setView({ kind: 'receipt', id })} say={say} />
          : view.kind === 'receipt' ? <ReceiptView id={view.id} tick={tick} pending={pending} onBack={() => setView({ kind: 'orders' })} act={act} say={say} onDone={() => { back(); void refresh(); }} />
          : view.kind === 'tasks' ? <Tasks tick={tick} onBack={back} onOpen={(task) => setView({ kind: 'task', task })} say={say} />
          : view.kind === 'task' ? <TaskView task={view.task} onBack={() => setView({ kind: 'tasks' })} act={act} />
          : <Lookup onBack={back} say={say} />}
      </main>
    </div>
  );
}

function Login({ me, onDone, say }: { me: Me; onDone: () => void; say: (t: string, bad?: boolean) => void }) {
  const [code, setCode] = useState('');
  const [pin, setPin] = useState('');
  const badge = me.login_mode === 'badge';
  async function go() {
    try { const r = await call<{ name: string }>('/login', badge ? { badge: code } : { code, pin }); say(`Chào ${r.name}.`); onDone(); }
    catch (e) { setPin(''); say((e as Error).message, true); }
  }
  return (
    <div className="xg-panel kh-col">
      <h2>Đăng nhập nhân viên kho</h2>
      <input className="xg-input" value={code} autoFocus placeholder={badge ? 'Quét thẻ nhân viên' : 'Mã nhân viên'} onChange={(e) => setCode(e.target.value)}
        onKeyDown={(e) => e.key === 'Enter' && badge && code && void go()} data-testid="kh-login-code" />
      {!badge && <input className="xg-input" type="password" inputMode="numeric" autoComplete="off" value={pin} placeholder="PIN" maxLength={6}
        onChange={(e) => setPin(e.target.value.replace(/\D/g, ''))} onKeyDown={(e) => e.key === 'Enter' && code && pin && void go()} data-testid="kh-login-pin" />}
      <button className="xg-btn xg-primary xg-big" disabled={!code || (!badge && !pin)} onClick={() => void go()} data-testid="kh-login-ok">Đăng nhập</button>
    </div>
  );
}

function Top({ title, onBack, children }: { title: string; onBack: () => void; children?: React.ReactNode }) {
  return <div className="kh-top"><button className="xg-btn xg-sm" onClick={onBack} data-testid="kh-back">‹ Quay lại</button><h2>{title}</h2>{children}</div>;
}

/** Ô quét: máy quét gõ mã rồi Enter; điện thoại bấm camera. Luôn giữ con trỏ để quét liên tục. */
function ScanBox({ placeholder, onCode, testid, keep = true }: { placeholder: string; onCode: (c: string) => void; testid: string; keep?: boolean }) {
  const [code, setCode] = useState('');
  const [cam, setCam] = useState(false);
  const ref = useRef<HTMLInputElement>(null);
  const video = useRef<HTMLVideoElement>(null);
  const submit = useCallback((c: string) => { const v = c.trim(); if (!v) return; setCode(''); setCam(false); onCode(v); if (keep) window.setTimeout(() => ref.current?.focus(), 50); }, [onCode, keep]);
  useEffect(() => {
    if (!cam) return;
    type Det = { detect: (v: HTMLVideoElement) => Promise<{ rawValue: string }[]> };
    const D = (window as unknown as { BarcodeDetector?: { new (o: object): Det; getSupportedFormats?: () => Promise<string[]> } }).BarcodeDetector;
    if (!D) return;
    let stream: MediaStream | null = null; let stop = false;
    void (async () => {
      const want = ['qr_code', 'code_128', 'ean_13', 'ean_8', 'upc_a', 'data_matrix'];
      const have = D.getSupportedFormats ? await D.getSupportedFormats().catch(() => want) : want;
      const det = new D({ formats: want.filter((f) => have.includes(f)) });
      try { stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } }); } catch { setCam(false); return; }
      if (video.current) { video.current.srcObject = stream; await video.current.play().catch(() => undefined); }
      while (!stop) { const r = video.current ? await det.detect(video.current).catch(() => []) : []; if (r[0]) { submit(r[0].rawValue); return; } await new Promise((x) => setTimeout(x, 250)); }
    })();
    return () => { stop = true; stream?.getTracks().forEach((t) => t.stop()); };
  }, [cam, submit]);
  return (
    <div className="kh-scan">
      <div className="xg-row">
        <input ref={ref} className="xg-input" value={code} autoFocus placeholder={placeholder} onChange={(e) => setCode(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && submit(code)} data-testid={testid} />
        {'BarcodeDetector' in window && <button className="xg-btn xg-sm" onClick={() => setCam(!cam)} title="Quét bằng camera">📷</button>}
        <button className="xg-btn xg-sm" disabled={!code.trim()} onClick={() => submit(code)} data-testid={`${testid}-ok`}>OK</button>
      </div>
      {cam && <video ref={video} className="xg-video" muted playsInline />}
    </div>
  );
}

// ---------------------------------------------------------------- Nhận hàng

function Orders({ onBack, onOpen, say }: { onBack: () => void; onOpen: (id: number) => void; say: (t: string, bad?: boolean) => void }) {
  const [q, setQ] = useState('');
  const [orders, setOrders] = useState<Order[] | null>(null);
  const [open, setOpen] = useState<OpenReceipt[]>([]);
  const load = useCallback(() => {
    call<Order[]>(`/orders${q.trim() ? `?q=${encodeURIComponent(q.trim())}` : ''}`).then(setOrders, (e) => say((e as Error).message, true));
    call<OpenReceipt[]>('/receipts').then(setOpen, () => undefined);
  }, [q, say]);
  useEffect(() => { load(); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  async function start(o: Order) {
    if (o.blocked) return say(`Đơn ${o.order_no} chưa được duyệt (${o.blocked}). Báo văn phòng.`, true);
    try { const r = await call<{ id: number }>('/receipts', { client_id: uuid(), order_id: o.id }); onOpen(r.id); } catch (e) { say((e as Error).message, true); }
  }
  return (
    <div className="kh-col">
      <Top title="Nhận hàng theo đơn mua" onBack={onBack} />
      {open.length > 0 && <div className="kh-col" data-testid="kh-open-receipts">
        <div className="xg-muted">Phiếu đang nhận dở</div>
        {open.map((r) => <button key={r.id} className="xg-job" onClick={() => onOpen(r.id)}><b>{r.receipt_no}</b> · đơn {r.order_no}<div className="xg-muted">{r.partner_name} · {r.lines} dòng{r.worker_name ? ` · ${r.worker_name}` : ''}</div></button>)}
      </div>}
      <div className="xg-row">
        <input className="xg-input" value={q} placeholder="Số đơn, nhà cung cấp" onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && load()} data-testid="kh-order-q" />
        <button className="xg-btn xg-sm" onClick={load}>Tìm</button>
      </div>
      {orders?.length === 0 && <p className="xg-muted">Không có đơn mua còn hàng phải nhận ở kho này.</p>}
      {orders?.map((o) => (
        <button key={o.id} className={'xg-job' + (o.blocked ? ' kh-blocked' : '')} onClick={() => void start(o)} data-testid={`kh-order-${o.order_no}`}>
          <div className="xg-job-top"><b>{o.order_no}</b>{o.delivery_date && <span className="xg-tag">giao {dmy(o.delivery_date)}</span>}{o.blocked && <span className="xg-tag xg-warn">Chưa duyệt</span>}</div>
          <div>{o.partner_name}</div>
          <div className="xg-muted">{o.lines} mặt hàng còn phải nhận · {n(o.remaining)}</div>
        </button>
      ))}
    </div>
  );
}

type Draft = { raw: string; scan: Extract<Scan, { kind: 'item' }>; item: RItem | undefined; qty: string; lot: string; expiry: string; serials: string[] };

function ReceiptView({ id, tick, pending, onBack, act, say, onDone }: { id: number; tick: number; pending: number; onBack: () => void; act: (p: string, b: unknown, l: string) => void; say: (t: string, bad?: boolean) => void; onDone: () => void }) {
  const [r, setR] = useState<Receipt | null>(() => loadCache<Receipt>(`receipt.${id}`));
  const [draft, setDraft] = useState<Draft | null>(null);
  const [busy, setBusy] = useState(false);
  const load = useCallback(() => call<Receipt>(`/receipts/${id}`).then((x) => { setR(x); saveCache(`receipt.${id}`, x); }, (e) => say((e as Error).message, true)), [id, say]);
  useEffect(() => { void load(); }, [load, tick]);
  const qtyRef = useRef<HTMLInputElement>(null);

  async function scanned(code: string) {
    // Đang nhập serial của mặt hàng theo dõi serial: mã quét tiếp là serial.
    if (draft?.item?.track_serial) {
      if (draft.serials.some((s) => s.toUpperCase() === code.toUpperCase())) return say(`Serial ${code} đã quét.`, true);
      setDraft({ ...draft, serials: [...draft.serials, code] }); return;
    }
    try {
      const s = await call<Scan>('/scan', { code });
      if (s.kind !== 'item') return say(`Đây là mã vị trí ${s.bin_code} — quét mã hàng.`, true);
      const item = r?.items.find((x) => x.item_id === s.item_id);
      if (!item) return say(`${s.item_code} ${s.item_name} không có trên đơn này.`, true);
      const d: Draft = { raw: code, scan: s, item, qty: String(s.count ?? 1), lot: s.lot_no ?? '', expiry: s.expiry_date?.slice(0, 10) ?? '', serials: s.serial ? [s.serial] : [] };
      // Hàng không theo dõi lô / hạn / serial, mã không kèm số lượng: quét là ghi 1 (quét nhiều lần cộng dồn).
      if (!item.track_lot && !item.track_expiry && !item.track_serial && s.count == null && !s.uom) { save(d); return; }
      setDraft(d); window.setTimeout(() => qtyRef.current?.select(), 50);
    } catch (e) { say((e as Error).message, true); }
  }

  function save(d: Draft) {
    const serial = !!d.item?.track_serial;
    const qty = serial ? d.serials.length : Number(d.qty.replace(',', '.'));
    if (!(qty > 0)) return say(serial ? 'Quét serial từng cái.' : 'Nhập số lượng lớn hơn 0.', true);
    if (d.item?.track_expiry && !d.expiry) return say('Nhập hạn dùng.', true);
    if (d.item?.track_lot && !d.lot.trim()) return say('Nhập số lô.', true);
    // Gửi đúng mã đã quét để máy chủ quy đổi đơn vị (mã vạch thùng); hàng theo serial ghi theo đơn vị cơ bản.
    act(`/receipts/${id}/lines`, { client_id: uuid(), code: serial ? d.scan.item_code : d.raw, quantity: qty, lot_no: d.lot.trim() || null, expiry_date: d.expiry || null,
      serials: d.serials.length ? d.serials : null }, `Nhận ${d.scan.item_code}`);
    say(`+ ${n(qty)} ${serial ? d.scan.unit : d.scan.uom ?? d.scan.unit} ${d.scan.item_code}`);
    setDraft(null);
  }

  async function finish() {
    if (!r || pending > 0) return say('Còn thao tác chờ gửi. Đợi có mạng rồi bấm lại.', true);
    const short = r.items.filter((x) => x.received + x.here < x.ordered);
    if (!window.confirm(`Xong phiếu ${r.receipt_no}?${short.length ? `\nCòn thiếu ${short.length} mặt hàng so với đơn (nhận tiếp ở phiếu sau).` : ''}\nHệ thống lập hoá đơn mua hàng (nhập kho) theo số đã quét.`)) return;
    setBusy(true);
    try {
      const x = await call<{ voucher_no: string; posted: boolean; post_error: string | null }>(`/receipts/${id}/finish`, { client_id: uuid() });
      if (x.posted) say(`Đã nhập kho, chứng từ ${x.voucher_no}. Hàng chờ cất ở vị trí nhận.`);
      else say(`Đã lập chứng từ nháp ${x.voucher_no}: ${x.post_error ?? 'chờ văn phòng ghi sổ'}.`, true);
      onDone();
    } catch (e) { say((e as Error).message, true); } finally { setBusy(false); }
  }
  async function cancel() {
    if (!window.confirm('Huỷ phiếu nhận này? Các dòng đã quét bị bỏ.')) return;
    try { await call(`/receipts/${id}/cancel`, {}); onBack(); } catch (e) { say((e as Error).message, true); }
  }

  if (!r) return <Top title="Đang tải…" onBack={onBack} />;
  return (
    <div className="kh-col">
      <Top title={`${r.receipt_no} · đơn ${r.order_no}`} onBack={onBack}><div className="xg-muted">{r.partner_name}</div></Top>
      {draft ? (
        <div className="xg-panel kh-col" data-testid="kh-draft">
          <h3>{draft.scan.item_code} {draft.scan.item_name}</h3>
          {draft.item?.track_serial ? (
            <>
              <ScanBox placeholder="Quét serial từng cái" onCode={(c) => void scanned(c)} testid="kh-serial" />
              <div className="kh-serials" data-testid="kh-serials">{draft.serials.map((s) => <button key={s} className="xg-chip xg-chip-light" onClick={() => setDraft({ ...draft, serials: draft.serials.filter((x) => x !== s) })}>{s} ✕</button>)}</div>
              <div>Đã quét {draft.serials.length} serial</div>
            </>
          ) : (
            <label className="kh-fld">Số lượng ({draft.scan.uom ? `${draft.scan.uom} = ${n(draft.scan.factor)} ${draft.scan.unit}` : draft.scan.unit})
              <input ref={qtyRef} className="xg-input" inputMode="decimal" value={draft.qty} onChange={(e) => setDraft({ ...draft, qty: e.target.value })} onKeyDown={(e) => e.key === 'Enter' && save(draft)} data-testid="kh-qty" /></label>
          )}
          {(draft.item?.track_lot || draft.item?.track_expiry) && <label className="kh-fld">Số lô<input className="xg-input" value={draft.lot} onChange={(e) => setDraft({ ...draft, lot: e.target.value })} data-testid="kh-lot" /></label>}
          {draft.item?.track_expiry && <label className="kh-fld">Hạn dùng<input className="xg-input" type="date" value={draft.expiry} onChange={(e) => setDraft({ ...draft, expiry: e.target.value })} data-testid="kh-expiry" /></label>}
          <div className="xg-row"><button className="xg-btn" onClick={() => setDraft(null)}>Bỏ</button><button className="xg-btn xg-primary grow" onClick={() => save(draft)} data-testid="kh-save">Ghi</button></div>
        </div>
      ) : <ScanBox placeholder="Quét mã hàng / nhãn nhà cung cấp" onCode={(c) => void scanned(c)} testid="kh-scan" />}
      <div className="kh-items" data-testid="kh-items">{r.items.map((x) => {
        const left = x.ordered - x.received - x.here;
        return (
          <div key={x.item_id} className={'kh-item' + (left <= 0 ? ' kh-done' : x.here > 0 ? ' kh-part' : '')}>
            <div><b>{x.item_code}</b> {x.item_name}</div>
            <div className="xg-muted">Đặt {n(x.ordered)} · đã nhận {n(x.received)} · phiếu này <b>{n(x.here)}</b> · còn {n(Math.max(0, left))} {x.unit}
              {x.track_lot ? ' · lô' : ''}{x.track_expiry ? ' · hạn dùng' : ''}{x.track_serial ? ' · serial' : ''}</div>
          </div>);
      })}</div>
      {r.lines.length > 0 && <div className="kh-col" data-testid="kh-lines">
        <div className="xg-muted">Đã quét</div>
        {r.lines.map((l) => (
          <div key={l.id} className="kh-line">
            <div className="grow">{l.item_code} · <b>{n(l.uom ? l.uom_qty : l.quantity)} {l.uom ?? l.unit}</b>{l.lot_no ? ` · lô ${l.lot_no}` : ''}{l.expiry_date ? ` · HSD ${dmy(l.expiry_date)}` : ''}{l.serials?.length ? ` · ${l.serials.join(', ')}` : ''}</div>
            <button className="xg-btn xg-sm" onClick={() => void call<Receipt>(`/receipts/${id}/remove`, { line_id: l.id }).then(setR, (e) => say((e as Error).message, true))}>Xoá</button>
          </div>))}
      </div>}
      <div className="xg-row">
        <button className="xg-btn" onClick={() => void cancel()} data-testid="kh-cancel">Huỷ phiếu</button>
        <button className="xg-btn xg-go xg-big grow" disabled={busy || r.lines.length === 0} onClick={() => void finish()} data-testid="kh-finish">Xong, nhập kho</button>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- Cất hàng

function Tasks({ tick, onBack, onOpen, say }: { tick: number; onBack: () => void; onOpen: (t: Task) => void; say: (t: string, bad?: boolean) => void }) {
  const [rows, setRows] = useState<Task[] | null>(() => loadCache<Task[]>('tasks'));
  useEffect(() => { call<Task[]>('/tasks').then((x) => { setRows(x); saveCache('tasks', x); }, (e) => say((e as Error).message, true)); }, [tick, say]);
  return (
    <div className="kh-col">
      <Top title="Cất hàng" onBack={onBack} />
      {rows?.length === 0 && <p className="xg-muted">Không có việc cất hàng.</p>}
      {rows?.map((t) => (
        <button key={t.id} className={'xg-job' + (t.status === 'waiting_qc' ? ' kh-blocked' : '')} disabled={t.status !== 'open'} onClick={() => onOpen(t)} data-testid={`kh-task-${t.item_code}`}>
          <div className="xg-job-top"><b>{t.item_code}</b> · {n(t.quantity)} {t.unit}{t.status === 'waiting_qc' && <span className="xg-tag xg-warn">Chờ kiểm</span>}{t.assigned_worker_name && <span className="xg-tag">{t.assigned_worker_name}</span>}</div>
          <div>{t.item_name}</div>
          <div className="xg-muted">Từ {t.from_bin_code ?? 'chưa xếp'} → <b>{t.suggested_bin_code ?? 'chưa có gợi ý'}</b>{t.lots ? ` · lô ${t.lots}` : ''}{t.receipt_no ? ` · ${t.receipt_no}` : ''}</div>
        </button>
      ))}
    </div>
  );
}

function TaskView({ task, onBack, act }: { task: Task; onBack: () => void; act: (p: string, b: unknown, l: string) => void }) {
  const [qty, setQty] = useState(String(task.quantity));
  const [bin, setBin] = useState<string | null>(null);
  const confirm = (code: string) => {
    const q = Number(qty.replace(',', '.'));
    if (!(q > 0) || q > Number(task.quantity)) { window.alert(`Số lượng từ 0 đến ${n(task.quantity)}.`); return; }
    setBin(code);
    act(`/tasks/${task.id}/done`, { client_id: uuid(), bin: code, quantity: q, suggested_bin_id: task.suggested_bin_id }, `Cất ${task.item_code} vào ${code}`);
    onBack();
  };
  return (
    <div className="kh-col">
      <Top title={`Cất ${task.item_code}`} onBack={onBack} />
      <div className="xg-panel kh-col">
        <h3>{task.item_name}</h3>
        <div>Lấy ở <b>{task.from_bin_code ?? 'chưa xếp'}</b>{task.lots ? ` · lô ${task.lots}` : ''}</div>
        <div className="kh-target" data-testid="kh-suggest">{task.suggested_bin_code ?? '—'}</div>
        <div className="xg-muted">{task.suggested_bin_code ? 'Vị trí gợi ý. Cất chỗ khác thì quét mã vị trí đó.' : 'Không còn vị trí phù hợp theo quy tắc — quét vị trí đang cất.'}</div>
        <label className="kh-fld">Số lượng cất ({task.unit}, tối đa {n(task.quantity)})<input className="xg-input" inputMode="decimal" value={qty} onChange={(e) => setQty(e.target.value)} data-testid="kh-put-qty" /></label>
        {!bin && <ScanBox placeholder="Quét mã vị trí đã cất" onCode={confirm} testid="kh-bin" keep={false} />}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- Tra mã

function Lookup({ onBack, say }: { onBack: () => void; say: (t: string, bad?: boolean) => void }) {
  const [s, setS] = useState<Scan | null>(null);
  return (
    <div className="kh-col">
      <Top title="Tra mã" onBack={onBack} />
      <ScanBox placeholder="Quét mã hàng, lô, vị trí" onCode={(c) => void call<Scan>('/scan', { code: c }).then(setS, (e) => { setS(null); say((e as Error).message, true); })} testid="kh-lookup" />
      {s && <div className="xg-panel kh-col" data-testid="kh-lookup-result">
        {s.kind === 'bin' ? <><h3>Vị trí {s.bin_code}</h3><div>{s.zone_kind ? `Khu ${ZONE[s.zone_kind]}` : 'Chưa gắn khu'}</div></>
          : <><h3>{s.item_code} {s.item_name}</h3><div>Đơn vị {s.uom ? `${s.uom} = ${n(s.factor)} ${s.unit}` : s.unit}</div>
            {s.lot_no && <div>Lô {s.lot_no}</div>}{s.expiry_date && <div>Hạn dùng {dmy(s.expiry_date)}</div>}{s.serial && <div>Serial {s.serial}</div>}{s.count != null && <div>Số lượng trong mã {n(s.count)}</div>}</>}
      </div>}
    </div>
  );
}
