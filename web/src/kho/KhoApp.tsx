import { useCallback, useEffect, useRef, useState } from 'react';
import '../styles/xuong.css';
import '../styles/kho.css';
import { KhoError, call, enqueue, flush, getToken, loadCache, queueSize, saveCache, setToken, uuid } from './khoApi';

// ================================================================ Máy cầm tay của kho (307): điện thoại / máy quét Android, chữ to, ô quét luôn sẵn sàng

type Me = { id: number; code: string; name: string; company_name: string; warehouse: { id: number; code: string; name: string }; receiving_bin: string | null; login_mode: 'pin' | 'badge';
  worker: { id: number; code: string; name: string } | null; open_receipts: number; open_tasks: number; open_picks: number; open_repl: number; open_counts: number };
type Order = { id: number; order_no: string; delivery_date: string | null; partner_name: string; remaining: number; lines: number; blocked: string | null };
type OpenReceipt = { id: number; receipt_no: string; order_no: string; partner_name: string; started_at: string; worker_name: string | null; lines: number };
type RItem = { item_id: number; item_code: string; item_name: string; unit: string; track_lot: boolean; track_expiry: boolean; track_serial: boolean; ordered: number; received: number; here: number };
type RLine = { id: number; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; uom: string | null; uom_qty: number | null; lot_no: string | null; expiry_date: string | null; serials: string[] | null; worker_name: string | null };
type Receipt = { id: number; receipt_no: string; order_no: string; partner_name: string; status: string; items: RItem[]; lines: RLine[] };
type Scan = { kind: 'item'; item_id: number; item_code: string; item_name: string; unit: string; uom: string | null; factor: number; lot_no: string | null; expiry_date: string | null; serial: string | null; count: number | null }
  | { kind: 'bin'; bin_id: number; bin_code: string; zone_kind: string | null };
type Task = { id: number; status: 'open' | 'waiting_qc'; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; from_bin_code: string | null; receipt_no: string | null; order_no: string | null;
  partner_name: string | null; assigned_worker_name: string | null; lots: string | null; suggested_bin_id: number | null; suggested_bin_code: string | null };
type PickRow = { id: number; pick_no: string; kind: 'sale' | 'transfer' | 'production'; status: 'open' | 'picked' | 'shipped' | 'cancelled'; due_date: string | null; partner_name: string | null;
  order_no: string | null; transfer_no: string | null; to_warehouse_code: string | null; production_order_code: string | null; station_code: string | null; wave_id: number | null; wave_no: string | null;
  open_tasks: number; planned: number; picked: number; short_qty: number; packages: number; staging_bin_code: string; voucher_no: string | null; post_error: string | null };
type Wave = { id: number; wave_no: string; note: string | null; picks: number; open_tasks: number };
type RouteTask = { id: number; pick_id: number; pick_no: string; destination: string; item_id: number; item_code: string; item_name: string; unit: string; track_lot: boolean; track_serial: boolean;
  quantity: number; from_bin_code: string | null; suggested_lot: string | null; suggested_expiry: string | null; required_lot: string | null; staging_bin_code: string };
type PLine = { id: number; item_code: string; item_name: string; unit: string; quantity: number; picked: number; short_qty: number; open_qty: number; lot_no: string | null; track_lot: boolean };
type PackLine = { id: number; item_code: string; item_name: string; unit: string; lot_no: string | null; quantity: number };
type PickDetail = { pick: PickRow; lines: PLine[]; packages: { id: number; package_no: number; lines: PackLine[] }[] };
type Repl = { id: number; reason: 'min' | 'short'; item_id: number; item_code: string; item_name: string; unit: string; track_lot: boolean; quantity: number; from_bin_code: string; to_bin_code: string;
  assigned_worker_name: string | null };
type CountRow = { id: number; stocktake_no: string; stocktake_date: string; description: string | null; cycle: boolean; bins: number; bins_done: number; lines: number; counted: number };
type CountBin = { bin_id: number; bin_code: string; zone_kind: string | null; expected: boolean; done_at: string | null; done_by: string | null; scans: number };
type CountScan = { id: number; item_code: string; item_name: string; unit: string; lot_no: string | null; serial_no: string | null; quantity: number; worker_name: string | null };
type View = { kind: 'home' } | { kind: 'orders' } | { kind: 'receipt'; id: number } | { kind: 'tasks' } | { kind: 'task'; task: Task } | { kind: 'lookup' }
  | { kind: 'picks' } | { kind: 'route'; waveId?: number; pickId?: number; title: string } | { kind: 'pick'; id: number }
  | { kind: 'repl' } | { kind: 'counts' } | { kind: 'count'; id: number; no: string } | { kind: 'countBin'; id: number; no: string; bin: CountBin };

const n = (v: number | null | undefined) => Number(v ?? 0).toLocaleString('vi-VN', { maximumFractionDigits: 3 });
const dmy = (iso: string | null) => (iso ? iso.slice(0, 10).split('-').reverse().join('/') : '');
const dest = (p: PickRow) => p.partner_name && p.kind === 'sale' ? p.partner_name
  : p.kind === 'transfer' ? `Điều chuyển ${p.transfer_no} → kho ${p.to_warehouse_code}` : `Lệnh ${p.production_order_code}${p.station_code ? ` · trạm ${p.station_code}` : ''}`;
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
              <button className="xg-btn xg-big xg-primary" onClick={() => setView({ kind: 'picks' })} data-testid="kh-go-pick">Soạn hàng{me.open_picks ? ` (${me.open_picks} phiếu)` : ''}</button>
              <button className="xg-btn xg-big xg-go" onClick={() => setView({ kind: 'repl' })} data-testid="kh-go-repl">Bổ sung ô soạn{me.open_repl ? ` (${me.open_repl} việc)` : ''}</button>
              <button className="xg-btn xg-big" onClick={() => setView({ kind: 'counts' })} data-testid="kh-go-count">Kiểm kê{me.open_counts ? ` (${me.open_counts} biên bản)` : ''}</button>
              <button className="xg-btn xg-big" onClick={() => setView({ kind: 'lookup' })} data-testid="kh-go-lookup">Tra mã</button>
              <div className="xg-muted">{me.company_name} · {me.warehouse.name}{me.receiving_bin ? ` · vị trí nhận hàng ${me.receiving_bin}` : ''}</div>
            </div>
          ) : view.kind === 'orders' ? <Orders onBack={back} onOpen={(id) => setView({ kind: 'receipt', id })} say={say} />
          : view.kind === 'receipt' ? <ReceiptView id={view.id} tick={tick} pending={pending} onBack={() => setView({ kind: 'orders' })} act={act} say={say} onDone={() => { back(); void refresh(); }} />
          : view.kind === 'tasks' ? <Tasks tick={tick} onBack={back} onOpen={(task) => setView({ kind: 'task', task })} say={say} />
          : view.kind === 'task' ? <TaskView task={view.task} onBack={() => setView({ kind: 'tasks' })} act={act} />
          : view.kind === 'picks' ? <Picks tick={tick} onBack={back} onRoute={(v) => setView({ kind: 'route', ...v })} onOpen={(id) => setView({ kind: 'pick', id })} say={say} />
          : view.kind === 'route' ? <RouteView key={`${view.waveId}-${view.pickId}`} waveId={view.waveId} pickId={view.pickId} title={view.title} tick={tick} onBack={() => setView({ kind: 'picks' })}
              onOpen={(id) => setView({ kind: 'pick', id })} act={act} say={say} />
          : view.kind === 'pick' ? <PickView id={view.id} tick={tick} pending={pending} onBack={() => setView({ kind: 'picks' })}
              onRoute={(id, title) => setView({ kind: 'route', pickId: id, title })} say={say} />
          : view.kind === 'repl' ? <ReplView tick={tick} onBack={back} act={act} say={say} />
          : view.kind === 'counts' ? <Counts tick={tick} onBack={back} onOpen={(id, no) => setView({ kind: 'count', id, no })} say={say} />
          : view.kind === 'count' ? <CountView id={view.id} no={view.no} tick={tick} onBack={() => setView({ kind: 'counts' })} onBin={(bin) => setView({ kind: 'countBin', id: view.id, no: view.no, bin })} say={say} />
          : view.kind === 'countBin' ? <CountBinView id={view.id} bin={view.bin} onBack={() => setView({ kind: 'count', id: view.id, no: view.no })} say={say} />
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

// ---------------------------------------------------------------- Soạn hàng (308)

function Picks({ tick, onBack, onRoute, onOpen, say }: { tick: number; onBack: () => void; onRoute: (v: { waveId?: number; pickId?: number; title: string }) => void; onOpen: (id: number) => void;
  say: (t: string, bad?: boolean) => void }) {
  const [data, setData] = useState<{ waves: Wave[]; picks: PickRow[] } | null>(() => loadCache('picks'));
  useEffect(() => { call<{ waves: Wave[]; picks: PickRow[] }>('/picks').then((x) => { setData(x); saveCache('picks', x); }, (e) => say((e as Error).message, true)); }, [tick, say]);
  const alone = data?.picks.filter((p) => !p.wave_id || !data.waves.some((w) => w.id === p.wave_id)) ?? [];
  return (
    <div className="kh-col">
      <Top title="Soạn hàng" onBack={onBack} />
      {data && data.waves.length === 0 && data.picks.length === 0 && <p className="xg-muted">Không có phiếu soạn. Văn phòng lập phiếu ở màn Soạn hàng, giao hàng.</p>}
      {data?.waves.map((w) => (
        <button key={w.id} className="xg-job" onClick={() => onRoute({ waveId: w.id, title: `Đợt ${w.wave_no}` })} data-testid={`kh-wave-${w.wave_no}`}>
          <div className="xg-job-top"><b>Đợt {w.wave_no}</b><span className="xg-tag">{w.picks} phiếu</span>{w.open_tasks > 0 && <span className="xg-tag">{w.open_tasks} việc</span>}</div>
          {w.note && <div className="xg-muted">{w.note}</div>}
        </button>
      ))}
      {data?.picks.filter((p) => p.wave_id && data.waves.some((w) => w.id === p.wave_id)).map((p) => (
        <button key={p.id} className="xg-job kh-sub" onClick={() => onOpen(p.id)} data-testid={`kh-pick-${p.pick_no}`}>
          <div className="xg-job-top"><b>{p.pick_no}</b> · đợt {p.wave_no}<span className={'xg-tag' + (p.status === 'picked' ? ' xg-ok' : '')}>{p.status === 'picked' ? 'Soạn xong' : `${p.open_tasks} việc`}</span></div>
          <div className="xg-muted">{dest(p)}</div>
        </button>
      ))}
      {alone.map((p) => (
        <button key={p.id} className="xg-job" onClick={() => (p.status === 'open' ? onRoute({ pickId: p.id, title: p.pick_no }) : onOpen(p.id))} data-testid={`kh-pick-${p.pick_no}`}>
          <div className="xg-job-top"><b>{p.pick_no}</b>{p.due_date && <span className="xg-tag">giao {dmy(p.due_date)}</span>}
            <span className={'xg-tag' + (p.status === 'picked' ? ' xg-ok' : '')}>{p.status === 'picked' ? 'Soạn xong — đóng gói, giao' : `${p.open_tasks} việc`}</span></div>
          <div>{dest(p)}</div>
          <div className="xg-muted">{p.order_no ? `Đơn ${p.order_no} · ` : ''}đã lấy {n(p.picked)}/{n(p.planned)} → {p.staging_bin_code}</div>
        </button>
      ))}
    </div>
  );
}

const binOf = (code: string) => code.replace(/^LOC:/i, '').trim().toUpperCase();

/** Đi lấy theo thứ tự: quét vị trí → quét hàng → (lô, serial) số lượng → Lấy. Báo thiếu khi ô không đủ hàng. */
function RouteView({ waveId, pickId, title, tick, onBack, onOpen, act, say }: { waveId?: number; pickId?: number; title: string; tick: number; onBack: () => void; onOpen: (id: number) => void;
  act: (p: string, b: unknown, l: string) => void; say: (t: string, bad?: boolean) => void }) {
  const key = `route.${waveId ?? ''}.${pickId ?? ''}`;
  const [rows, setRows] = useState<RouteTask[] | null>(() => loadCache<RouteTask[]>(key));
  const [later, setLater] = useState<number[]>([]);
  const [done, setDone] = useState<number[]>([]);
  const [bin, setBin] = useState<string | null | undefined>(undefined);   // undefined: chưa quét; null: hàng chưa xếp vị trí
  const [item, setItem] = useState(false);
  const [qty, setQty] = useState('');
  const [lot, setLot] = useState('');
  const [serials, setSerials] = useState<string[]>([]);
  useEffect(() => {
    call<RouteTask[]>(`/pick-route?${waveId ? `waveId=${waveId}` : `pickId=${pickId}`}`).then((x) => { setRows(x); saveCache(key, x); setDone([]); }, (e) => say((e as Error).message, true));
  }, [tick, waveId, pickId, key, say]);
  const list = (rows ?? []).filter((t) => !done.includes(t.id));
  const ordered = [...list.filter((t) => !later.includes(t.id)), ...later.map((id) => list.find((t) => t.id === id)).filter((t): t is RouteTask => !!t)];
  const t = ordered[0];
  const reset = () => { setBin(undefined); setItem(false); setQty(''); setLot(''); setSerials([]); };
  useEffect(reset, [t?.id]);

  if (!rows) return <Top title="Đang tải…" onBack={onBack} />;
  if (!t) {
    const picks = [...new Map((rows ?? []).map((r) => [r.pick_id, r.pick_no])).entries()];
    return (
      <div className="kh-col">
        <Top title={title} onBack={onBack} />
        <div className="xg-panel kh-col" data-testid="kh-route-done"><h3>Đã lấy hết việc</h3><div>Mở phiếu để đóng gói và xác nhận giao.</div>
          {pickId && <button className="xg-btn xg-go xg-big" onClick={() => onOpen(pickId)}>Mở phiếu</button>}
          {!pickId && picks.map(([id, no]) => <button key={id} className="xg-btn" onClick={() => onOpen(id)}>{no}</button>)}
          {!pickId && picks.length === 0 && <button className="xg-btn" onClick={onBack}>Về danh sách phiếu</button>}
        </div>
      </div>
    );
  }
  async function scanItem(code: string) {
    if (item && t.track_serial) {
      if (serials.some((s) => s.toUpperCase() === code.toUpperCase())) return say(`Serial ${code} đã quét.`, true);
      setSerials([...serials, code]); return;
    }
    try {
      const s = await call<Scan>('/scan', { code });
      if (s.kind !== 'item') return say(`Đây là mã vị trí ${s.bin_code} — quét mã hàng.`, true);
      if (s.item_id !== t.item_id) return say(`Sai hàng: quét ${s.item_code}, việc này lấy ${t.item_code}.`, true);
      setItem(true);
      setQty(String(s.count != null ? s.count * s.factor : t.quantity));
      setLot(s.lot_no ?? t.required_lot ?? t.suggested_lot ?? '');
      if (s.serial) setSerials([s.serial]);
    } catch (e) { say((e as Error).message, true); }
  }
  function take() {
    const q = t.track_serial ? serials.length : Number(qty.replace(',', '.'));
    if (!(q > 0) || q > Number(t.quantity)) return say(`Số lượng từ 0 đến ${n(t.quantity)}.`, true);
    if (t.track_lot && !lot.trim()) return say('Nhập số lô đang lấy.', true);
    act(`/pick-tasks/${t.id}/confirm`, { client_id: uuid(), bin: bin ?? null, code: t.item_code, lot_no: t.track_lot ? lot.trim() : null, quantity: q, serials: serials.length ? serials : null },
      `Lấy ${t.item_code} ở ${bin ?? 'chưa xếp'}`);
    say(`Lấy ${n(q)} ${t.unit} ${t.item_code} → ${t.staging_bin_code}`);
    if (q >= Number(t.quantity)) setDone([...done, t.id]); else { setRows((rows ?? []).map((r) => (r.id === t.id ? { ...r, quantity: Number(t.quantity) - q } : r))); reset(); }
  }
  function short() {
    const note = window.prompt(`Báo thiếu ${t.item_code} ở ${t.from_bin_code ?? 'kho'} (${n(t.quantity)} ${t.unit})? Lấy được một phần thì lấy phần đó trước.\nGhi chú (không bắt buộc):`, '');
    if (note === null) return;
    act(`/pick-tasks/${t.id}/short`, { client_id: uuid(), note: note || null }, `Báo thiếu ${t.item_code}`);
    setDone([...done, t.id]);
  }
  const off = bin && t.from_bin_code && binOf(bin) !== t.from_bin_code.toUpperCase();
  return (
    <div className="kh-col">
      <Top title={title} onBack={onBack}><div className="xg-muted">Còn {ordered.length} việc</div></Top>
      <div className="xg-panel kh-col" data-testid="kh-pick-task">
        <div className="xg-muted">{t.pick_no} · {t.destination}</div>
        <div className="kh-target" data-testid="kh-pick-bin">{t.from_bin_code ?? 'Chưa rõ vị trí'}</div>
        <h3>{t.item_code} {t.item_name}</h3>
        <div className="kh-big-qty">{n(t.quantity)} {t.unit}</div>
        {(t.required_lot || t.suggested_lot) && <div>{t.required_lot ? <b>Khách yêu cầu lô {t.required_lot}</b> : <>Lô gợi ý <b>{t.suggested_lot}</b>{t.suggested_expiry ? ` · HSD ${dmy(t.suggested_expiry)}` : ''}</>}</div>}
        {bin === undefined ? (
          <>
            <ScanBox placeholder={`Quét vị trí ${t.from_bin_code ?? 'đang lấy'}`} onCode={(c) => setBin(binOf(c))} testid="kh-pick-scanbin" />
            {!t.from_bin_code && <button className="xg-btn" onClick={() => setBin(null)}>Hàng chưa xếp vị trí</button>}
          </>
        ) : !item ? (
          <>
            <div>Vị trí <b>{bin ?? 'chưa xếp'}</b>{off && <span className="xg-tag xg-warn">khác gợi ý</span>} <button className="xg-btn xg-sm" onClick={() => setBin(undefined)}>Đổi</button></div>
            <ScanBox placeholder={`Quét mã hàng ${t.item_code}`} onCode={(c) => void scanItem(c)} testid="kh-pick-scanitem" />
          </>
        ) : (
          <>
            <div>Vị trí <b>{bin ?? 'chưa xếp'}</b> · hàng đúng ✓</div>
            {t.track_serial ? (
              <>
                <ScanBox placeholder="Quét serial từng cái" onCode={(c) => void scanItem(c)} testid="kh-pick-serial" />
                <div className="kh-serials">{serials.map((s) => <button key={s} className="xg-chip xg-chip-light" onClick={() => setSerials(serials.filter((x) => x !== s))}>{s} ✕</button>)}</div>
                <div>Đã quét {serials.length}/{n(t.quantity)} serial</div>
              </>
            ) : <label className="kh-fld">Số lấy ({t.unit}, tối đa {n(t.quantity)})<input className="xg-input" inputMode="decimal" value={qty} autoFocus onChange={(e) => setQty(e.target.value)}
                onKeyDown={(e) => e.key === 'Enter' && take()} data-testid="kh-pick-qty" /></label>}
            {t.track_lot && <label className="kh-fld">Số lô đang lấy<input className="xg-input" value={lot} onChange={(e) => setLot(e.target.value)} data-testid="kh-pick-lot" /></label>}
            <button className="xg-btn xg-go xg-big" onClick={take} data-testid="kh-pick-take">Lấy → {t.staging_bin_code}</button>
          </>
        )}
        <div className="xg-row">
          <button className="xg-btn" onClick={short} data-testid="kh-pick-short">Báo thiếu</button>
          {ordered.length > 1 && <button className="xg-btn" onClick={() => { setLater([...later.filter((x) => x !== t.id), t.id]); }}>Để sau</button>}
        </div>
      </div>
      <div className="kh-col">{ordered.slice(1, 6).map((x) => <div key={x.id} className="kh-line"><b>{x.from_bin_code ?? '—'}</b> · {x.item_code} {n(x.quantity)} {x.unit}<span className="xg-muted"> · {x.pick_no}</span></div>)}</div>
    </div>
  );
}

/** Phiếu soạn: đã lấy theo dòng, đóng thùng, xác nhận giao. */
function PickView({ id, tick, pending, onBack, onRoute, say }: { id: number; tick: number; pending: number; onBack: () => void; onRoute: (id: number, title: string) => void;
  say: (t: string, bad?: boolean) => void }) {
  const [d, setD] = useState<PickDetail | null>(null);
  const [box, setBox] = useState<number | null>(null);
  const [draft, setDraft] = useState<{ code: string; name: string; unit: string; qty: string; lot: string; track: boolean } | null>(null);
  const [busy, setBusy] = useState(false);
  const load = useCallback(() => call<PickDetail>(`/picks/${id}`).then((x) => { setD(x); if (box && !x.packages.some((k) => k.id === box)) setBox(null); }, (e) => say((e as Error).message, true)), [id, box, say]);
  useEffect(() => { void load(); }, [load, tick]);
  if (!d) return <Top title="Đang tải…" onBack={onBack} />;
  const p = d.pick;
  const editable = p.status === 'open' || p.status === 'picked';
  async function newBox() {
    try { const r = await call<{ id: number }>(`/picks/${id}/packages`, { client_id: uuid() }); setBox(r.id); await load(); } catch (e) { say((e as Error).message, true); }
  }
  async function scan(code: string) {
    try {
      const s = await call<Scan>('/scan', { code });
      if (s.kind !== 'item') return say('Quét mã hàng để cho vào thùng.', true);
      const line = d!.lines.find((l) => l.item_code === s.item_code);
      if (!line) return say(`${s.item_code} không có trên phiếu soạn này.`, true);
      setDraft({ code: s.item_code, name: s.item_name, unit: s.unit, qty: String(s.count != null ? s.count * s.factor : 1), lot: s.lot_no ?? '', track: line.track_lot });
    } catch (e) { say((e as Error).message, true); }
  }
  async function pack() {
    if (!draft || !box) return;
    const q = Number(draft.qty.replace(',', '.'));
    if (!(q > 0)) return say('Nhập số lượng lớn hơn 0.', true);
    try { await call(`/packages/${box}/lines`, { client_id: uuid(), code: draft.code, lot_no: draft.lot.trim() || null, quantity: q }); setDraft(null); say(`+ ${n(q)} ${draft.unit} ${draft.code}`); await load(); }
    catch (e) { say((e as Error).message, true); }
  }
  async function ship() {
    if (pending > 0) return say('Còn thao tác chờ gửi. Đợi có mạng rồi bấm lại.', true);
    const short = d!.lines.filter((l) => l.short_qty > 0);
    if (!window.confirm(`Xác nhận giao phiếu ${p.pick_no}?${short.length ? `\nGiao thiếu ${short.length} mặt hàng — phần thiếu còn trên ${p.kind === 'sale' ? 'đơn' : 'lệnh'}.` : ''}\nHệ thống lập chứng từ xuất theo số đã lấy.`)) return;
    setBusy(true);
    try {
      const r = await call<{ voucher_no: string; posted: boolean; post_error: string | null }>(`/picks/${id}/ship`, { client_id: uuid() });
      say(r.posted ? `Đã giao, chứng từ ${r.voucher_no} đã ghi sổ.` : `Đã giao, chứng từ ${r.voucher_no}: ${r.post_error ?? 'nháp'}.`, !r.posted && !(r.post_error ?? '').includes('nháp'));
      onBack();
    } catch (e) { say((e as Error).message, true); } finally { setBusy(false); }
  }
  return (
    <div className="kh-col">
      <Top title={p.pick_no} onBack={onBack}><div className="xg-muted">{dest(p)}{p.order_no ? ` · đơn ${p.order_no}` : ''} · chờ giao {p.staging_bin_code}</div></Top>
      {p.status === 'open' && <button className="xg-btn xg-primary xg-big" onClick={() => onRoute(id, p.pick_no)} data-testid="kh-pick-continue">Soạn tiếp ({p.open_tasks} việc)</button>}
      <div className="kh-items" data-testid="kh-pick-lines">{d.lines.map((l) => (
        <div key={l.id} className={'kh-item' + (l.picked >= l.quantity ? ' kh-done' : l.picked > 0 ? ' kh-part' : '')}>
          <div><b>{l.item_code}</b> {l.item_name}{l.lot_no ? ` · lô ${l.lot_no}` : ''}</div>
          <div className="xg-muted">Cần {n(l.quantity)} · đã lấy <b>{n(l.picked)}</b>{l.short_qty > 0 ? ` · thiếu ${n(l.short_qty)}` : ''}{l.open_qty > 0 ? ` · còn ${n(l.open_qty)}` : ''} {l.unit}</div>
        </div>))}
      </div>
      <div className="xg-panel kh-col" data-testid="kh-boxes">
        <div className="xg-row"><b className="grow">Thùng ({d.packages.length})</b>{editable && <button className="xg-btn xg-sm" onClick={() => void newBox()} data-testid="kh-box-new">Thùng mới</button>}</div>
        {d.packages.map((k) => (
          <div key={k.id} className={'kh-line' + (k.id === box ? ' kh-part' : '')}>
            <button className="xg-btn xg-sm" onClick={() => setBox(k.id)} disabled={!editable}>Thùng {k.package_no}</button>
            <div className="grow">{k.lines.map((l) => `${l.item_code} ${n(l.quantity)}${l.lot_no ? ` (${l.lot_no})` : ''}`).join(', ') || <span className="xg-muted">trống</span>}</div>
            {editable && <button className="xg-btn xg-sm" onClick={() => void call(`/packages/${k.id}/remove`, {}).then(load, (e) => say((e as Error).message, true))}>Bỏ</button>}
          </div>))}
        {box && editable && (draft ? (
          <div className="kh-col" data-testid="kh-pack-draft">
            <div><b>{draft.code}</b> {draft.name}</div>
            <label className="kh-fld">Số lượng ({draft.unit})<input className="xg-input" inputMode="decimal" value={draft.qty} onChange={(e) => setDraft({ ...draft, qty: e.target.value })} data-testid="kh-pack-qty" /></label>
            {draft.track && <label className="kh-fld">Số lô<input className="xg-input" value={draft.lot} onChange={(e) => setDraft({ ...draft, lot: e.target.value })} data-testid="kh-pack-lot" /></label>}
            <div className="xg-row"><button className="xg-btn" onClick={() => setDraft(null)}>Bỏ</button><button className="xg-btn xg-primary grow" onClick={() => void pack()} data-testid="kh-pack-ok">Cho vào thùng {d.packages.find((k) => k.id === box)?.package_no}</button></div>
          </div>
        ) : <ScanBox placeholder={`Quét hàng cho vào thùng ${d.packages.find((k) => k.id === box)?.package_no}`} onCode={(c) => void scan(c)} testid="kh-pack-scan" />)}
      </div>
      {editable && <button className="xg-btn xg-go xg-big" disabled={busy || p.status !== 'picked'} onClick={() => void ship()} data-testid="kh-ship">
        {p.status === 'picked' ? 'Xác nhận giao' : 'Lấy hết hoặc báo thiếu rồi mới giao'}</button>}
      {p.status === 'shipped' && <div className="xg-panel">Đã giao — chứng từ {p.voucher_no ?? '(đã xoá)'}{p.post_error ? `: ${p.post_error}` : ''}</div>}
    </div>
  );
}

// ---------------------------------------------------------------- Bổ sung ô soạn (309)

/** Chuyển hàng từ khu cất trữ lên ô cố định: quét ô lấy → quét hàng → số lượng (lô) → quét ô đích → Chuyển. */
function ReplView({ tick, onBack, act, say }: { tick: number; onBack: () => void; act: (p: string, b: unknown, l: string) => void; say: (t: string, bad?: boolean) => void }) {
  const [rows, setRows] = useState<Repl[] | null>(() => loadCache<Repl[]>('repl'));
  const [done, setDone] = useState<number[]>([]);
  const [later, setLater] = useState<number[]>([]);
  const [from, setFrom] = useState<string | null>(null);
  const [item, setItem] = useState(false);
  const [qty, setQty] = useState('');
  const [lot, setLot] = useState('');
  useEffect(() => { call<Repl[]>('/replenishments').then((x) => { setRows(x); saveCache('repl', x); setDone([]); }, (e) => say((e as Error).message, true)); }, [tick, say]);
  const list = (rows ?? []).filter((r) => !done.includes(r.id));
  const ordered = [...list.filter((r) => !later.includes(r.id)), ...later.map((id) => list.find((r) => r.id === id)).filter((r): r is Repl => !!r)];
  const t = ordered[0];
  const reset = () => { setFrom(null); setItem(false); setQty(''); setLot(''); };
  useEffect(reset, [t?.id]);
  if (!rows) return <Top title="Đang tải…" onBack={onBack} />;
  if (!t) return <div className="kh-col"><Top title="Bổ sung ô soạn" onBack={onBack} /><p className="xg-muted" data-testid="kh-repl-none">Không có việc bổ sung. Ô cố định dưới mức tối thiểu thì phần mềm tự lập việc.</p></div>;
  async function scanItem(code: string) {
    try {
      const s = await call<Scan>('/scan', { code });
      if (s.kind !== 'item') return say(`Đây là mã vị trí ${s.bin_code} — quét mã hàng.`, true);
      if (s.item_id !== t.item_id) return say(`Sai hàng: quét ${s.item_code}, việc này chuyển ${t.item_code}.`, true);
      setItem(true); setQty(String(s.count != null ? s.count * s.factor : t.quantity)); setLot(s.lot_no ?? '');
    } catch (e) { say((e as Error).message, true); }
  }
  function put(code: string) {
    const to = binOf(code);
    if (to !== t.to_bin_code.toUpperCase()) return say(`Sai ô đích: việc này bổ sung vào ô ${t.to_bin_code}.`, true);
    const q = Number(qty.replace(',', '.'));
    if (!(q > 0) || q > Number(t.quantity)) return say(`Số lượng từ 0 đến ${n(t.quantity)}.`, true);
    if (t.track_lot && !lot.trim()) return say('Nhập số lô đang chuyển.', true);
    act(`/repl-tasks/${t.id}/confirm`, { client_id: uuid(), from_bin: from, code: t.item_code, lot_no: t.track_lot ? lot.trim() : null, quantity: q, to_bin: to }, `Bổ sung ${t.item_code} vào ${to}`);
    say(`Chuyển ${n(q)} ${t.unit} ${t.item_code} ${from} → ${to}`);
    if (q >= Number(t.quantity)) setDone([...done, t.id]); else { setRows(rows!.map((r) => (r.id === t.id ? { ...r, quantity: Number(t.quantity) - q } : r))); reset(); }
  }
  function short() {
    const note = window.prompt(`Báo thiếu ${t.item_code} ở ${t.from_bin_code}? Chuyển được một phần thì chuyển phần đó trước.\nGhi chú (không bắt buộc):`, '');
    if (note === null) return;
    act(`/repl-tasks/${t.id}/short`, { client_id: uuid(), note: note || null }, `Báo thiếu bổ sung ${t.item_code}`);
    setDone([...done, t.id]);
  }
  const off = from && binOf(from) !== t.from_bin_code.toUpperCase();
  return (
    <div className="kh-col">
      <Top title="Bổ sung ô soạn" onBack={onBack}><div className="xg-muted">Còn {ordered.length} việc</div></Top>
      <div className="xg-panel kh-col" data-testid="kh-repl-task">
        <div className="xg-muted">{t.reason === 'short' ? <b>Gấp — soạn hàng báo thiếu ở ô {t.to_bin_code}</b> : `Ô ${t.to_bin_code} dưới mức tối thiểu`}{t.assigned_worker_name ? ` · giao ${t.assigned_worker_name}` : ''}</div>
        <div className="kh-target" data-testid="kh-repl-from">{t.from_bin_code}</div>
        <h3>{t.item_code} {t.item_name}</h3>
        <div className="kh-big-qty">{n(t.quantity)} {t.unit} → {t.to_bin_code}</div>
        {!from ? <ScanBox placeholder={`Quét ô lấy ${t.from_bin_code}`} onCode={(c) => setFrom(binOf(c))} testid="kh-repl-scanfrom" />
          : !item ? (
            <>
              <div>Lấy ở <b>{from}</b>{off && <span className="xg-tag xg-warn">khác gợi ý</span>} <button className="xg-btn xg-sm" onClick={() => setFrom(null)}>Đổi</button></div>
              <ScanBox placeholder={`Quét mã hàng ${t.item_code}`} onCode={(c) => void scanItem(c)} testid="kh-repl-scanitem" />
            </>
          ) : (
            <>
              <div>Lấy ở <b>{from}</b> · hàng đúng ✓</div>
              <label className="kh-fld">Số chuyển ({t.unit}, tối đa {n(t.quantity)})<input className="xg-input" inputMode="decimal" value={qty} onChange={(e) => setQty(e.target.value)} data-testid="kh-repl-qty" /></label>
              {t.track_lot && <label className="kh-fld">Số lô đang chuyển<input className="xg-input" value={lot} onChange={(e) => setLot(e.target.value)} data-testid="kh-repl-lot" /></label>}
              <ScanBox placeholder={`Quét ô đích ${t.to_bin_code} để chuyển`} onCode={put} testid="kh-repl-scanto" keep={false} />
            </>
          )}
        <div className="xg-row">
          <button className="xg-btn" onClick={short} data-testid="kh-repl-short">Báo thiếu</button>
          {ordered.length > 1 && <button className="xg-btn" onClick={() => setLater([...later.filter((x) => x !== t.id), t.id])}>Để sau</button>}
        </div>
      </div>
      <div className="kh-col">{ordered.slice(1, 6).map((x) => <div key={x.id} className="kh-line"><b>{x.from_bin_code}</b> · {x.item_code} {n(x.quantity)} {x.unit} → {x.to_bin_code}</div>)}</div>
    </div>
  );
}

// ---------------------------------------------------------------- Kiểm kê trên máy (309): đếm mù theo vị trí

function Counts({ tick, onBack, onOpen, say }: { tick: number; onBack: () => void; onOpen: (id: number, no: string) => void; say: (t: string, bad?: boolean) => void }) {
  const [rows, setRows] = useState<CountRow[] | null>(() => loadCache<CountRow[]>('counts'));
  useEffect(() => { call<CountRow[]>('/counts').then((x) => { setRows(x); saveCache('counts', x); }, (e) => say((e as Error).message, true)); }, [tick, say]);
  return (
    <div className="kh-col">
      <Top title="Kiểm kê" onBack={onBack} />
      {rows?.length === 0 && <p className="xg-muted">Không có biên bản kiểm kê theo vị trí đang kiểm. Văn phòng lập biên bản (kiểm kê theo vị trí hoặc đếm luân phiên theo vị trí).</p>}
      {rows?.map((r) => (
        <button key={r.id} className="xg-job" onClick={() => onOpen(r.id, r.stocktake_no)} data-testid={`kh-count-${r.stocktake_no}`}>
          <div className="xg-job-top"><b>{r.stocktake_no}</b> · {dmy(r.stocktake_date)}<span className="xg-tag">{r.cycle ? 'Đếm luân phiên' : 'Kiểm kê'}</span></div>
          {r.description && <div>{r.description}</div>}
          <div className="xg-muted">Đã đếm xong {r.bins_done} ô</div>
        </button>
      ))}
    </div>
  );
}

function CountView({ id, no, tick, onBack, onBin, say }: { id: number; no: string; tick: number; onBack: () => void; onBin: (b: CountBin) => void; say: (t: string, bad?: boolean) => void }) {
  const [bins, setBins] = useState<CountBin[] | null>(null);
  useEffect(() => { call<{ bins: CountBin[] }>(`/counts/${id}`).then((x) => setBins(x.bins), (e) => say((e as Error).message, true)); }, [id, tick, say]);
  if (!bins) return <Top title="Đang tải…" onBack={onBack} />;
  const left = bins.filter((b) => !b.done_at).length;
  function open(code: string) {
    const c = binOf(code);
    const b = bins!.find((x) => x.bin_code.toUpperCase() === c);
    if (b) return onBin(b);
    void call<Scan>('/scan', { code: `LOC:${c}` }).then((s) => (s.kind === 'bin' ? onBin({ bin_id: s.bin_id, bin_code: s.bin_code, zone_kind: s.zone_kind, expected: false, done_at: null, done_by: null, scans: 0 })
      : say('Quét mã vị trí.', true)), (e) => say((e as Error).message, true));
  }
  return (
    <div className="kh-col">
      <Top title={`Kiểm kê ${no}`} onBack={onBack}><div className="xg-muted">Còn {left}/{bins.length} ô chưa đếm xong · đếm mù, không hiện số sổ sách</div></Top>
      <ScanBox placeholder="Quét vị trí để đếm" onCode={open} testid="kh-count-scanbin" />
      <div className="kh-col" data-testid="kh-count-bins">{bins.map((b) => (
        <button key={b.bin_id} className={'kh-line' + (b.done_at ? ' kh-done' : b.scans ? ' kh-part' : '')} onClick={() => onBin(b)} data-testid={`kh-count-bin-${b.bin_code}`}>
          <b>{b.bin_code}</b><span className="grow">{b.zone_kind ? ZONE[b.zone_kind] : ''}</span>{b.done_at ? `✓ ${b.done_by ?? ''}` : b.scans ? `${b.scans} lần quét` : ''}
        </button>))}
      </div>
    </div>
  );
}

function CountBinView({ id, bin, onBack, say }: { id: number; bin: CountBin; onBack: () => void; say: (t: string, bad?: boolean) => void }) {
  const [data, setData] = useState<{ done_at: string | null; scans: CountScan[] } | null>(null);
  const [draft, setDraft] = useState<{ code: string; name: string; unit: string; qty: string; lot: string; serial: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const load = useCallback(() => call<{ done_at: string | null; scans: CountScan[] }>(`/counts/${id}/bins/${bin.bin_id}`).then(setData, (e) => say((e as Error).message, true)), [id, bin.bin_id, say]);
  useEffect(() => { void load(); }, [load]);
  if (!data) return <Top title="Đang tải…" onBack={onBack} />;
  const closed = !!data.done_at;
  async function scan(code: string) {
    try {
      const s = await call<Scan>('/scan', { code });
      if (s.kind !== 'item') return say(`Đây là mã vị trí ${s.bin_code} — đang đếm ô ${bin.bin_code}, quét mã hàng.`, true);
      setDraft({ code, name: `${s.item_code} ${s.item_name}`, unit: s.uom ?? s.unit, qty: String(s.count ?? 1), lot: s.lot_no ?? '', serial: s.serial ?? '' });
    } catch (e) { say((e as Error).message, true); }
  }
  async function save() {
    if (!draft) return;
    const q = Number(draft.qty.replace(',', '.'));
    if (!(q > 0)) return say('Nhập số đếm lớn hơn 0.', true);
    setBusy(true);
    try {
      const r = await call<{ item_code: string; total: number }>(`/counts/${id}/scan`, { client_id: uuid(), bin: bin.bin_code, code: draft.code, lot_no: draft.lot.trim() || null,
        serial: draft.serial.trim() || null, quantity: q });
      say(`${r.item_code}: đã đếm ${n(r.total)} ở ${bin.bin_code}`); setDraft(null); await load();
    } catch (e) { say((e as Error).message, true); } finally { setBusy(false); }
  }
  async function finish() {
    if (!window.confirm(data!.scans.length ? `Xong ô ${bin.bin_code}? Mặt hàng sổ sách có ở ô mà chưa quét sẽ ghi 0.` : `Ô ${bin.bin_code} trống? Mặt hàng sổ sách có ở ô sẽ ghi 0.`)) return;
    try { await call(`/counts/${id}/bin-done`, { bin: bin.bin_code }); say(`Đã đếm xong ô ${bin.bin_code}.`); onBack(); } catch (e) { say((e as Error).message, true); }
  }
  return (
    <div className="kh-col">
      <Top title={`Đếm ô ${bin.bin_code}`} onBack={onBack}>{closed && <div className="xg-tag xg-ok">Đã đếm xong</div>}</Top>
      {!closed && (draft ? (
        <div className="xg-panel kh-col" data-testid="kh-count-draft">
          <h3>{draft.name}</h3>
          <label className="kh-fld">Số đếm ({draft.unit})<input className="xg-input kh-big-qty" inputMode="decimal" value={draft.qty} autoFocus onChange={(e) => setDraft({ ...draft, qty: e.target.value })}
            onKeyDown={(e) => e.key === 'Enter' && void save()} data-testid="kh-count-qty" /></label>
          <label className="kh-fld">Số lô (hàng theo dõi lô)<input className="xg-input" value={draft.lot} onChange={(e) => setDraft({ ...draft, lot: e.target.value })} data-testid="kh-count-lot" /></label>
          <label className="kh-fld">Serial (hàng theo dõi serial, mỗi lần một cái)<input className="xg-input" value={draft.serial} onChange={(e) => setDraft({ ...draft, serial: e.target.value })} data-testid="kh-count-serial" /></label>
          <div className="xg-row"><button className="xg-btn" onClick={() => setDraft(null)}>Bỏ</button><button className="xg-btn xg-primary grow" disabled={busy} onClick={() => void save()} data-testid="kh-count-ok">Ghi số đếm</button></div>
        </div>
      ) : <ScanBox placeholder="Quét hàng trong ô" onCode={(c) => void scan(c)} testid="kh-count-scan" />)}
      <div className="kh-col" data-testid="kh-count-scans">{data.scans.map((x) => (
        <div key={x.id} className="kh-line"><div className="grow"><b>{x.item_code}</b> {n(x.quantity)} {x.unit}{x.lot_no ? ` · lô ${x.lot_no}` : ''}{x.serial_no ? ` · ${x.serial_no}` : ''}</div>
          {!closed && <button className="xg-btn xg-sm" onClick={() => void call(`/counts/${id}/scans/${x.id}/remove`, {}).then(load, (e) => say((e as Error).message, true))}>✕</button>}
        </div>))}
        {data.scans.length === 0 && <p className="xg-muted">Chưa quét hàng nào ở ô này.</p>}
      </div>
      {!closed && <button className="xg-btn xg-go xg-big" onClick={() => void finish()} data-testid="kh-count-done">{data.scans.length ? 'Xong ô' : 'Ô trống — xong ô'}</button>}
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
