import { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import '../styles/xuong.css';
import '../styles/kho.css';
import '../styles/ban.css';
import { getSession, subscribeSession, can, currentCompany } from '../lib/session';
import { Login } from '../screens/Login';
import { ToastHost } from '../components/ui';
import { getBlob } from '../lib/api';
import { call, compress, directions, enqueue, flush, inWorkHours, loadCache, position, queueSize, saveCache, send, uuid } from './banApi';
import { dmy, hm, money, num, qty, vnd, type Say } from './banFormat';
import { DeliverView, DriverPhone } from './DeliverView';

// ================================================================ Bán hàng hiện trường trên điện thoại (310, /#/ban): tài khoản người dùng có quyền dms.field

type Opt = { id: number; code: string; name: string };
type Me = { user: { id: number; name: string }; company: string; today: string;
  settings: { checkin_radius_m: number; radius_block: boolean; photo_required: boolean; work_from: string; work_to: string; delivery_days: number; price_request?: boolean; price_tolerance?: number };
  price_news?: { id: number; name: string; status: string; decision_note: string | null; order_no: string }[];
  routes: { id: number; code: string; name: string; area_name: string | null; outlets: number }[]; reasons: Opt[]; outlet_types: Opt[];
  open_visit: { client_id: string; partner_id: number; partner_name: string; checkin_at: string; order_id: number | null } | null; cash_holding: number; pending_requests: number };
type Outlet = { id: number; code: string; name: string; address: string | null; phone: string | null; contact_person?: string | null; lat: number | null; lng: number | null; outlet_type?: string | null; schedule?: string | null };
type VisitRow = { client_id: string; checkin_at: string; checkout_at: string | null; result: string | null; in_route: boolean; off_site: boolean; order_no: string | null; total_amount: number | null;
  order_status: string | null; order_hold: string | null };
type Today = { date: string; rows: { planned: boolean; route_code: string; seq: number; outlet: Outlet | null; visits: VisitRow[] }[]; planned: number; visited: number; orders: number; amount: number };
type Detail = { outlet: Outlet & { tax_code: string | null; opening_hours: string | null; area_name: string | null };
  debt: { balance: number; overdue: number; max_days_overdue: number; limit: number | null };
  orders: { order_no: string; order_date: string; delivery_date: string | null; total_amount: number; status: string }[];
  usual: { item_id: number; code: string; name: string; unit: string; quantity: number; orders: number }[];
  last_visits: { visit_date: string; result: string | null; reason: string | null; user_name: string }[];
  photos?: { id: number; uploaded_at: string }[]; par?: Par[]; can_ask_price?: boolean };
/** Tồn chuẩn của điểm bán (316): gợi ý số đặt = tồn chuẩn − số đếm trên kệ. */
type Par = { item_id: number; code: string; name: string; unit: string; qty: number };
type Shelf = { item_id: number; quantity: string };
type CatItem = { id: number; code: string; name: string; unit: string; barcode: string | null; vat_rate: number; price: number; units: { unit: string; factor: number }[] };
/** price / reason: giá đề nghị (317) — đơn giá cuối trước thuế theo đơn vị của dòng; undefined = theo giá quy định. */
type Line = { item_id: number; quantity: number; uom: string | null; price?: string; reason?: string };
type QLine = { item_id: number; code: string; name: string; unit: string; quantity: number; unit_price: number; amount: number; discount: number; vat: number; gift: boolean; price_list: string | null; ask?: { list_price: number; price: number } | null };
type Quote = { lines: QLine[]; applied: { code: string; name: string }[]; stopped?: { code: string; name: string }[]; goods: number; discount: number; vat: number; total: number };
type Visit = { cid: string; partner_id: number; name: string; at: string;
  order: { cid: string; no?: string | null; total?: number; hold?: string | null; queued?: boolean; invoice?: string | null; einvoice?: string | null; einvoice_error?: string | null } | null;
  photos: number; stock: number; collected: number; coords?: boolean; front?: boolean; surveys?: number[]; returns?: number; displays?: number[] };
type SQuestion = { id: number; text: string; kind: 'choice' | 'multi' | 'number' | 'price' | 'text' | 'photo'; options: string[]; required: boolean };
type Survey = { id: number; code: string; name: string; once: boolean; note: string | null; outlets: number[]; questions: SQuestion[] };
type RLine = { item_id: number; quantity: number; lot_no: string; reason: string };
type Disp = { reg_id: number; partner_id: number; program: string; level: string; facings: number; position: string | null; month_checks: number; last_result: string | null;
  items: { id: number; code: string; name: string }[] };
type View = { kind: 'today' } | { kind: 'outlets' } | { kind: 'outlet'; o: Outlet } | { kind: 'visit' } | { kind: 'new' } | { kind: 'history' } | { kind: 'van' } | { kind: 'deliver' };
type VanStock = { item_id: number; code: string; name: string; unit: string; quantity: number };
type VanInfo = { van: { id: number; code: string; name: string; plate_no: string | null; einvoice: boolean } | null; stock?: VanStock[]; sales?: number; collected?: number;
  settlement?: { id: number; status: 'submitted' | 'done'; cash_counted: number; note: string | null } | null; counted?: { item_id: number; counted_qty: number }[] };
type Sale = { order_id: number; order_no: string; invoice_id: number; invoice_no: string; total: number; einvoice_status: string | null; einvoice_no: string | null; lookup_code: string | null; einvoice_error: string | null };

const isoDay = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const normCatalog = (c: CatItem[] | null) => (c ?? []).map((x) => ({ ...x, units: Array.isArray(x.units) ? x.units : [] }));
const ORDER_STATUS: Record<string, string> = { draft: 'Nháp', open: 'Đã đặt', done: 'Đã giao', cancelled: 'Đã huỷ' };
const WEEKDAYS = ['', 'Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7', 'Chủ nhật'];

export function BanApp() {
  const session = useSyncExternalStore(subscribeSession, getSession);
  return (
    <>
      {!session ? <Login />
        : !session.companyId ? <div className="xg bn xg-setup"><h1>Chưa có đơn vị</h1><p>Tài khoản chưa được gán đơn vị nào. Liên hệ quản trị.</p></div>
        : !can('dms.field') && can('dms.deliver') ? <DriverPhone key={`${session.user.id}-${session.companyId}`} userName={session.user.full_name || session.user.username} company={currentCompany()?.name ?? ''} />
        : !can('dms.field') ? <div className="xg bn xg-setup"><h1>Chưa có quyền</h1><p>Tài khoản chưa có quyền Bán hàng hiện trường trên điện thoại (dms.field) hoặc Giao hàng trên điện thoại (dms.deliver). Liên hệ quản trị.</p>
            <a className="xg-btn" href="/#/">Về trang làm việc</a></div>
        : <Phone key={`${session.user.id}-${session.companyId}`} />}
      <ToastHost />
    </>
  );
}

function Phone() {
  const [me, setMe] = useState<Me | null>(() => loadCache<Me>('me'));
  const [online, setOnline] = useState(true);
  const [pending, setPending] = useState(queueSize());
  const [msg, setMsg] = useState<{ text: string; bad?: boolean } | null>(null);
  const [view, setView] = useState<View>({ kind: 'today' });
  const [tick, setTick] = useState(0);
  const [visit, setVisitState] = useState<Visit | null>(() => loadCache<Visit>('visit'));
  const [catalog, setCatalog] = useState<CatItem[]>(() => normCatalog(loadCache<CatItem[]>('catalog')));
  const [surveys, setSurveysState] = useState<Survey[]>(() => loadCache<Survey[]>('surveys') ?? []);
  const setSurveys = useCallback((v: Survey[]) => { setSurveysState(v); saveCache('surveys', v); }, []);
  const [displays, setDisplays] = useState<Disp[]>(() => loadCache<Disp[]>('displays') ?? []);
  const [van, setVan] = useState<VanInfo | null>(() => loadCache<VanInfo>('van'));
  const [seen, setSeen] = useState<number[]>(() => loadCache<number[]>('price.seen') ?? []);
  const busy = useRef(false);
  const timer = useRef<number>(0);
  const setVisit = useCallback((v: Visit | null) => { setVisitState(v); saveCache('visit', v); }, []);
  const say = useCallback<Say>((text, bad = false) => {
    setMsg({ text, bad }); window.clearTimeout(timer.current); timer.current = window.setTimeout(() => setMsg(null), bad ? 9000 : 3000);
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
      const m = await call<Me>('/me', undefined, true);
      setMe(m); saveCache('me', m); setOnline(true); setTick((x) => x + 1);
      // Lần ghé đang mở theo máy chủ (mở ở máy khác / cài lại trình duyệt) — đồng bộ với điện thoại.
      setVisitState((v) => {
        const ov = m.open_visit;
        const next: Visit | null = !ov ? null : v && v.cid === ov.client_id ? v
          : { cid: ov.client_id, partner_id: ov.partner_id, name: ov.partner_name, at: ov.checkin_at, order: ov.order_id ? { cid: '', no: null } : null, photos: 0, stock: 0, collected: 0 };
        saveCache('visit', next);
        return next;
      });
    } catch (e) {
      const st = (e as { status?: number }).status;
      if (st === 403) say((e as Error).message, true);
      setOnline(false);
    } finally { busy.current = false; }
  }, [say]);
  useEffect(() => { void refresh(); const a = window.setInterval(() => void refresh(), 30000); return () => clearInterval(a); }, [refresh]);
  useEffect(() => { call<CatItem[]>('/catalog').then((c) => { setCatalog(normCatalog(c)); saveCache('catalog', c); }, () => undefined); }, []);
  // Khảo sát đang chạy: tải lại khi có mạng (mỗi lần làm mới), giữ bản lưu khi mất mạng.
  useEffect(() => { if (online) call<Survey[]>('/surveys', undefined, true).then(setSurveys, () => undefined); }, [tick, online, setSurveys]);
  // Đăng ký trưng bày của các điểm trong tuyến (312).
  useEffect(() => { if (online) call<Disp[]>('/displays', undefined, true).then((d) => { setDisplays(d); saveCache('displays', d); }, () => undefined); }, [tick, online]);
  // Xe bán hàng đang giữ (313): hàng trên xe, bán / thu hôm nay, quyết toán.
  useEffect(() => { if (online) call<VanInfo>('/van', undefined, true).then((d) => { setVan(d); saveCache('van', d); }, () => undefined); }, [tick, online]);
  const afterSend = useCallback(() => { setPending(queueSize()); void refresh(); }, [refresh]);

  async function checkin(o: Outlet) {
    if (!me) return;
    if (visit) { say(`Bạn đang ở điểm ${visit.name} — ra điểm trước.`, true); setView({ kind: 'visit' }); return; }
    const work = inWorkHours(me.settings.work_from, me.settings.work_to);
    say(work ? 'Đang lấy vị trí…' : 'Ngoài giờ làm — không lấy vị trí.');
    const pos = work ? await position() : null;
    const cid = uuid();
    try {
      const r = await send<{ distance_m: number | null; off_site: boolean; first_location: boolean; in_route: boolean }>('/checkin',
        { client_id: cid, partner_id: o.id, lat: pos?.lat ?? null, lng: pos?.lng ?? null, accuracy: pos?.accuracy ?? null, at: new Date().toISOString() }, `Vào điểm ${o.name}`);
      setVisit({ cid, partner_id: o.id, name: o.name, at: new Date().toISOString(), order: null, photos: 0, stock: 0, collected: 0 });
      setView({ kind: 'visit' });
      if (r.queued) say('Mất mạng — đã ghi vào điểm, sẽ gửi khi có mạng.');
      else if (r.data.off_site) say(`Bạn đang cách điểm bán khoảng ${money(r.data.distance_m)} m (cho phép ${money(me.settings.checkin_radius_m)} m) — đã ghi lại.`, true);
      else say(r.data.first_location ? 'Đã vào điểm, ghi vị trí điểm bán lần đầu.' : `Đã vào điểm${r.data.in_route ? '' : ' (ngoài lịch hôm nay)'}.`);
      if (!pos && work) say('Không lấy được vị trí (điện thoại từ chối hoặc không có tín hiệu) — đã vào điểm không có vị trí.', true);
      afterSend();
    } catch (e) { say((e as Error).message, true); }
  }

  if (!me) return <div className="xg bn xg-setup"><h1>Đang kết nối…</h1>{!online && <p>Chưa kết nối được máy chủ. Kiểm tra mạng.</p>}</div>;
  const news = (me.price_news ?? []).filter((n) => !seen.includes(n.id));
  const ctx = { me, say, catalog, visit, setVisit, afterSend, tick, online, surveys, setSurveys, displays, van: van?.van ? van : null };
  return (
    <div className="xg kh bn">
      <header className="xg-head kh-head">
        <div><b>{me.user.name}</b> <span className="xg-muted">{me.company}</span></div>
        <span className={online ? 'xg-on' : 'xg-off'} data-testid="bn-online">{online ? 'Đã kết nối' : 'Mất mạng'}{pending > 0 ? ` · chờ gửi ${pending}` : ''}</span>
      </header>
      {msg && <div className={msg.bad ? 'xg-toast xg-bad' : 'xg-toast'} data-testid="bn-msg">{msg.text}</div>}
      {visit && view.kind !== 'visit' && <button className="bn-banner" onClick={() => setView({ kind: 'visit' })} data-testid="bn-open-visit">Đang ở điểm <b>{visit.name}</b> từ {hm(visit.at)} — mở ›</button>}
      {news.length > 0 && view.kind !== 'visit' && (
        <div className="bn-news" data-testid="bn-price-news">
          {news.map((n) => <div key={n.id} className={n.status === 'rejected' ? 'bn-bad' : ''}>{n.status === 'rejected' ? `Giá đề nghị bị từ chối, đơn ${n.order_no} của ${n.name} đã huỷ` : `Giá đề nghị đã duyệt: đơn ${n.order_no} của ${n.name}`}{n.decision_note ? ` — ${n.decision_note}` : ''}</div>)}
          <button className="xg-btn xg-sm" onClick={() => { const ids = [...seen, ...news.map((n) => n.id)].slice(-200); setSeen(ids); saveCache('price.seen', ids); }} data-testid="bn-price-seen">Đã xem</button>
        </div>)}
      <main className="xg-main kh-main bn-main">
        {view.kind === 'today' ? <TodayView {...ctx} onOpen={(o) => setView({ kind: 'outlet', o })} />
          : view.kind === 'outlets' ? <OutletsView {...ctx} onOpen={(o) => setView({ kind: 'outlet', o })} />
          : view.kind === 'outlet' ? <OutletView {...ctx} o={view.o} onCheckin={() => void checkin(view.o)} onBack={() => setView({ kind: 'today' })} />
          : view.kind === 'visit' ? (visit ? <VisitView {...ctx} visit={visit} onDone={() => setView({ kind: 'today' })} /> : <div className="xg-muted">Chưa vào điểm nào.</div>)
          : view.kind === 'new' ? <NewOutletView {...ctx} onDone={() => setView({ kind: 'history' })} />
          : view.kind === 'van' ? <VanView key={`${van?.settlement?.id ?? 0}-${van?.settlement?.status ?? ''}`} {...ctx} />
          : view.kind === 'deliver' ? <DeliverView say={say} tick={tick} afterSend={afterSend} />
          : <HistoryView {...ctx} />}
      </main>
      <nav className="bn-nav">
        {([['today', 'Hôm nay'], ['outlets', 'Điểm bán'], ['new', 'Điểm mới'], ['history', 'Lịch sử'], ...(van?.van ? [['van', 'Xe']] as const : []), ...(can('dms.deliver') ? [['deliver', 'Giao hàng']] as const : [])] as const).map(([k, t]) => (
          <button key={k} className={view.kind === k ? 'on' : ''} onClick={() => setView({ kind: k })} data-testid={`bn-nav-${k}`}>{t}</button>))}
      </nav>
    </div>
  );
}

type Ctx = { me: Me; say: Say; catalog: CatItem[]; visit: Visit | null; setVisit: (v: Visit | null) => void; afterSend: () => void; tick: number; online: boolean;
  surveys: Survey[]; setSurveys: (v: Survey[]) => void; displays: Disp[]; van: VanInfo | null };

function useData<T>(path: string, cacheKey: string, tick: number) {
  const [data, setData] = useState<T | null>(() => loadCache<T>(cacheKey));
  const [err, setErr] = useState('');
  useEffect(() => {
    let live = true;
    call<T>(path).then((d) => { if (live) { setData(d); saveCache(cacheKey, d); setErr(''); } }, (e) => live && setErr((e as Error).message));
    return () => { live = false; };
  }, [path, cacheKey, tick]);
  return [data, err] as const;
}

function MapLink({ o }: { o: Pick<Outlet, 'lat' | 'lng' | 'address'> }) {
  const url = directions(o.lat, o.lng, o.address);
  return url ? <a className="xg-btn xg-sm" href={url} target="_blank" rel="noreferrer" data-testid="bn-map">Chỉ đường</a> : null;
}

// ---------------------------------------------------------------- Hôm nay

function TodayView({ tick, visit, onOpen }: Ctx & { onOpen: (o: Outlet) => void }) {
  const [t, err] = useData<Today>('/today', 'today', tick);
  if (!t) return <div className="xg-muted">{err || 'Đang tải…'}</div>;
  return (
    <div className="kh-col">
      <div className="bn-stats" data-testid="bn-today-stats">
        <div><b>{t.visited}/{t.planned}</b><span>điểm đã ghé</span></div><div><b>{t.orders}</b><span>đơn</span></div><div><b>{money(t.amount)}</b><span>doanh số</span></div>
      </div>
      {t.rows.length === 0 && <div className="xg-muted">Hôm nay không có điểm phải ghé theo lịch. Ghé điểm khác ở mục Điểm bán.</div>}
      <div className="kh-items" data-testid="bn-today">
        {t.rows.map((r) => r.outlet && (
          <div key={r.outlet.id} className={`kh-item ${r.visits.length ? 'kh-done' : ''} ${visit?.partner_id === r.outlet.id ? 'kh-part' : ''}`} data-testid={`bn-row-${r.outlet.code}`}>
            <div className="xg-row" onClick={() => r.outlet && onOpen(r.outlet)}>
              <b className="bn-seq">{r.planned ? r.seq : '·'}</b>
              <div className="grow"><b>{r.outlet.name}</b><div className="xg-muted bn-small">{r.outlet.address ?? ''}{r.planned ? '' : ' · ngoài lịch'}</div></div>
              <span className="bn-small">{r.visits.length === 0 ? 'Chưa ghé' : r.visits.some((v) => v.order_no) ? `Đơn ${money(r.visits.reduce((s, v) => s + Number(v.total_amount ?? 0), 0))}` : 'Không đặt'}</span>
            </div>
            <div className="xg-row bn-actions"><MapLink o={r.outlet} /><button className="xg-btn xg-sm" onClick={() => r.outlet && onOpen(r.outlet)} data-testid={`bn-open-${r.outlet.code}`}>Xem / vào điểm</button></div>
          </div>))}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- Điểm bán của các tuyến

function OutletsView({ tick, onOpen }: Ctx & { onOpen: (o: Outlet) => void }) {
  const [rows, err] = useData<Outlet[]>('/outlets', 'outlets', tick);
  const [q, setQ] = useState('');
  const list = useMemo(() => { const s = q.trim().toLowerCase(); return (rows ?? []).filter((o) => !s || `${o.code} ${o.name} ${o.address ?? ''} ${o.phone ?? ''}`.toLowerCase().includes(s)).slice(0, 200); }, [rows, q]);
  return (
    <div className="kh-col">
      <input className="xg-input" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Tìm điểm bán (tên, địa chỉ, điện thoại)" data-testid="bn-outlet-q" />
      {!rows && <div className="xg-muted">{err || 'Đang tải…'}</div>}
      <div className="kh-items">
        {list.map((o) => (
          <button key={o.id} className="kh-item bn-left" onClick={() => onOpen(o)} data-testid={`bn-outlet-${o.code}`}>
            <b>{o.name}</b><div className="xg-muted bn-small">{o.address ?? ''}{o.schedule ? ` · ${o.schedule.split(', ').map((x) => { const [r, d] = x.split(' '); return `${r} ${WEEKDAYS[Number(d)] ?? ''}`; }).join(', ')}` : ''}</div>
          </button>))}
      </div>
    </div>
  );
}

/** Ảnh mặt tiền (315): chỉ tải khi có mạng; bấm để xem to. */
function FrontPhoto({ partnerId, p }: { partnerId: number; p: { id: number; uploaded_at: string } }) {
  const [url, setUrl] = useState<string | null>(null);
  const [big, setBig] = useState(false);
  useEffect(() => {
    let live = true, made: string | null = null;
    getBlob(`/dms/field/outlets/${partnerId}/photos/${p.id}`).then((b) => { if (live) { made = URL.createObjectURL(b); setUrl(made); } }, () => { /* mất mạng: không hiện ảnh */ });
    return () => { live = false; if (made) URL.revokeObjectURL(made); };
  }, [partnerId, p.id]);
  if (!url) return null;
  return (
    <>
      <button className="bn-thumb" onClick={() => setBig(true)} aria-label={`Xem ảnh mặt tiền ngày ${dmy(p.uploaded_at)}`} data-testid="bn-front"><img src={url} alt="" /></button>
      {big && <button className="bn-photo-big" onClick={() => setBig(false)} aria-label="Đóng ảnh" data-testid="bn-front-big"><img src={url} alt={`Ảnh mặt tiền ngày ${dmy(p.uploaded_at)}`} /><span>Chụp ngày {dmy(p.uploaded_at)} — bấm để đóng</span></button>}
    </>
  );
}

function OutletView({ o, tick, visit, onCheckin, onBack }: Ctx & { o: Outlet; onCheckin: () => void; onBack: () => void }) {
  const [d, err] = useData<Detail>(`/outlets/${o.id}`, `outlet.${o.id}`, tick);
  const here = visit?.partner_id === o.id;
  return (
    <div className="kh-col">
      <div className="kh-top"><button className="xg-btn xg-sm" onClick={onBack}>‹ Quay lại</button><h2>{o.name}</h2></div>
      <div className="xg-muted">{o.address}{o.phone ? ` · ${o.phone}` : ''}</div>
      <div className="xg-row bn-actions">
        <button className="xg-btn xg-big xg-primary grow" disabled={!!visit && !here} onClick={onCheckin} data-testid="bn-checkin">{here ? 'Đang ở điểm này' : 'Vào điểm'}</button>
        <MapLink o={o} />{o.phone && <a className="xg-btn xg-sm" href={`tel:${o.phone.replace(/\s/g, '')}`}>Gọi</a>}
      </div>
      {!d ? <div className="xg-muted">{err || 'Đang tải…'}</div> : (
        <>
          {(d.photos ?? []).length > 0 && <div className="bn-thumbs">{(d.photos ?? []).map((p) => <FrontPhoto key={p.id} partnerId={o.id} p={p} />)}</div>}
          <div className="kh-item" data-testid="bn-debt">
            <b>Công nợ: {money(d.debt.balance)}</b>
            {d.debt.overdue > 0 && <div className="bn-bad">Quá hạn {money(d.debt.overdue)} ({d.debt.max_days_overdue} ngày)</div>}
            {d.debt.limit != null && <div className="xg-muted bn-small">Hạn mức {money(d.debt.limit)}</div>}
          </div>
          {d.usual.length > 0 && <div className="kh-item"><b>Hay mua (90 ngày)</b>{d.usual.map((u) => <div key={u.item_id} className="bn-small">{u.name} — {num(u.quantity)} {u.unit} / {u.orders} đơn</div>)}</div>}
          {d.orders.length > 0 && <div className="kh-item"><b>Đơn gần đây</b>{d.orders.map((x) => <div key={x.order_no} className="bn-small">{dmy(x.order_date)} · {x.order_no} · {money(x.total_amount)} · {ORDER_STATUS[x.status] ?? x.status}</div>)}</div>}
          {d.last_visits.length > 0 && <div className="kh-item"><b>Lần ghé trước</b>{d.last_visits.map((v, i) => <div key={i} className="bn-small">{dmy(v.visit_date)} · {v.user_name} · {v.result === 'order' ? 'Đặt hàng' : v.reason ?? 'Đang ở điểm'}</div>)}</div>}
          {d.outlet.opening_hours && <div className="xg-muted bn-small">Giờ mở cửa: {d.outlet.opening_hours}</div>}
        </>
      )}
    </div>
  );
}

// ---------------------------------------------------------------- Lần ghé

function ItemPicker({ catalog, onPick, testid }: { catalog: CatItem[]; onPick: (i: CatItem) => void; testid: string }) {
  const [q, setQ] = useState('');
  const s = q.trim().toLowerCase();
  const hits = s ? catalog.filter((i) => i.code.toLowerCase().includes(s) || i.name.toLowerCase().includes(s) || i.barcode === q.trim()).slice(0, 8) : [];
  return (
    <div className="bn-picker">
      <input className="xg-input" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Thêm hàng: gõ mã, tên hoặc mã vạch" data-testid={testid} />
      {hits.map((i) => <button key={i.id} className="kh-line bn-left" onClick={() => { onPick(i); setQ(''); }} data-testid={`${testid}-${i.code}`}><span className="grow">{i.code} · {i.name}</span><span>{money(i.price)}</span></button>)}
    </div>
  );
}

/** Ô số lượng: giữ nguyên chữ đang gõ (gõ "1," không mất dấu phẩy thành 15), rời ô thì hiện số đã nhận. */
function QtyInput({ value, onChange, testid, label }: { value: number; onChange: (v: number) => void; testid: string; label: string }) {
  const [text, setText] = useState<string | null>(null);
  return <input className="xg-input bn-qty" inputMode="decimal" aria-label={label} value={text ?? (value ? String(value).replace('.', ',') : '')} data-testid={testid}
    onChange={(e) => { const s = e.target.value.replace(/[^\d.,]/g, ''); setText(s); onChange(qty(s) || 0); }} onBlur={() => setText(null)} />;
}

function LinesEditor({ catalog, lines, setLines, testid, ask = false }: { catalog: CatItem[]; lines: Line[]; setLines: (l: Line[]) => void; testid: string; ask?: boolean }) {
  const byId = useMemo(() => new Map(catalog.map((i) => [i.id, i])), [catalog]);
  const set = (k: number, p: Partial<Line>) => setLines(lines.map((l, i) => (i === k ? { ...l, ...p } : l)));
  return (
    <div className="kh-col">
      {lines.map((l, k) => { const it = byId.get(l.item_id); return (
        <div key={l.item_id}><div className="kh-line" data-testid={`${testid}-line-${it?.code}`}>
          <span className="grow bn-small">{it ? `${it.code} · ${it.name}` : l.item_id}</span>
          <QtyInput value={l.quantity} onChange={(v) => set(k, { quantity: v })} label={`Số lượng ${it?.code ?? ''}`} testid={`${testid}-qty-${it?.code}`} />
          {it && it.units.length > 0 ? (
            <select className="xg-input bn-uom" value={l.uom ?? ''} onChange={(e) => set(k, { uom: e.target.value || null, price: l.price === undefined ? undefined : '' })}>
              <option value="">{it.unit}</option>{it.units.map((u) => <option key={u.unit} value={u.unit}>{u.unit}</option>)}</select>
          ) : <span className="bn-small">{it?.unit}</span>}
          <button className="xg-btn xg-sm" onClick={() => setLines(lines.filter((_, i) => i !== k))} aria-label="Bỏ dòng">✕</button>
        </div>
        {ask && (l.price === undefined
          ? <button className="bn-link" onClick={() => set(k, { price: '', reason: '' })} data-testid={`${testid}-ask-${it?.code}`}>Đề nghị giá khác</button>
          : <div className="bn-ask">
              <input className="xg-input" inputMode="decimal" value={l.price} onChange={(e) => set(k, { price: e.target.value.replace(/[^\d.,]/g, '') })} placeholder={`Giá / ${l.uom ?? it?.unit ?? ''}, chưa thuế`} aria-label="Giá đề nghị" data-testid={`${testid}-price-${it?.code}`} />
              <input className="xg-input" value={l.reason ?? ''} maxLength={300} onChange={(e) => set(k, { reason: e.target.value })} placeholder="Lý do (bắt buộc)" aria-label="Lý do đề nghị giá" data-testid={`${testid}-reason-${it?.code}`} />
              <button className="xg-btn xg-sm" onClick={() => set(k, { price: undefined, reason: undefined })}>Bỏ giá đề nghị</button>
            </div>)}
        </div>); })}
      <ItemPicker catalog={catalog} testid={`${testid}-pick`} onPick={(i) => !lines.some((l) => l.item_id === i.id) && setLines([...lines, { item_id: i.id, quantity: 1, uom: null }])} />
    </div>
  );
}

/** Giá đề nghị trong đơn tính: so với giá quy định, có phải chờ duyệt không (cùng công thức với máy chủ). */
function AskNote({ quote, tolerance }: { quote: Quote; tolerance: number }) {
  const asks = quote.lines.filter((l) => l.ask);
  if (asks.length === 0) return null;
  const wait = asks.some((l) => Number(l.ask!.list_price) <= 0 || Math.abs(l.ask!.price - l.ask!.list_price) * 100 > tolerance * l.ask!.list_price);
  return (
    <div className="bn-small" data-testid="bn-quote-ask">
      {asks.map((l) => <div key={l.item_id}>{l.name}: đề nghị {money(l.ask!.price)}, giá quy định {Number(l.ask!.list_price) > 0 ? money(l.ask!.list_price) : 'chưa có'}</div>)}
      <b className={wait ? 'bn-bad' : ''}>{wait ? 'Đơn sẽ chờ duyệt giá.' : 'Trong ngưỡng cho phép, không phải chờ duyệt.'}</b>
    </div>
  );
}

function VisitView({ me, say, catalog, visit, setVisit, afterSend, online, surveys, setSurveys, displays, van, onDone }: Ctx & { visit: Visit; onDone: () => void }) {
  const [panel, setPanel] = useState<'order' | 'sale' | 'stock' | 'collect' | 'survey' | 'return' | 'display' | null>(van && (!visit.order || visit.order.invoice) ? 'sale' : 'order');
  const myDisplays = displays.filter((d) => d.partner_id === visit.partner_id);
  const displaysLeft = myDisplays.filter((d) => !(visit.displays ?? []).includes(d.reg_id));
  const mySurveys = surveys.filter((x) => x.outlets.includes(visit.partner_id) && !(visit.surveys ?? []).includes(x.id));
  const [lines, setLines] = useState<Line[]>(() => loadCache<Line[]>(`draft.${visit.cid}`) ?? []);
  const [stock, setStock] = useState<Shelf[] | null>(() => loadCache<Shelf[]>(`shelf.${visit.cid}`));
  const [detail] = useData<Detail>(`/outlets/${visit.partner_id}`, `outlet.${visit.partner_id}`, 0);
  const par = useMemo(() => detail?.par ?? [], [detail]);
  // Hàng trên kệ: liệt kê sẵn mặt hàng có tồn chuẩn; ô để trống = chưa đếm (không gửi, không gợi ý).
  const shelf = useMemo(() => [...(stock ?? []), ...par.filter((p) => !(stock ?? []).some((s) => s.item_id === p.item_id)).map((p) => ({ item_id: p.item_id, quantity: '' }))], [stock, par]);
  const setShelf = (l: Shelf[]) => { setStock(l); saveCache(`shelf.${visit.cid}`, l); };
  const [quote, setQuote] = useState<Quote | null>(null);
  const [delivery, setDelivery] = useState(() => { const d = new Date(); d.setDate(d.getDate() + me.settings.delivery_days); return isoDay(d); });
  const [note, setNote] = useState('');
  const [amount, setAmount] = useState('');
  const [reason, setReason] = useState<number | null>(null);
  const [outNote, setOutNote] = useState('');
  const [working, setWorking] = useState(false);
  const file = useRef<HTMLInputElement>(null);
  const front = useRef<HTMLInputElement>(null);
  const base = `/visits/${visit.cid}`;
  const work = inWorkHours(me.settings.work_from, me.settings.work_to);
  useEffect(() => { saveCache(`draft.${visit.cid}`, lines); setQuote(null); }, [lines, visit.cid]);
  const byId = useMemo(() => new Map(catalog.map((i) => [i.id, i])), [catalog]);
  const estimate = lines.reduce((s, l) => { const it = byId.get(l.item_id); const f = it?.units.find((u) => u.unit === l.uom)?.factor ?? 1; return s + (it ? it.price * f * l.quantity * (1 + it.vat_rate / 100) : 0); }, 0);
  const canAsk = !!me.settings.price_request && !!detail?.can_ask_price;
  const valid = lines.filter((l) => l.quantity > 0);
  /** Dòng gửi máy chủ; giá đề nghị chưa nhập đủ giá, lý do thì báo. */
  const body = () => valid.map((l) => {
    const line = { item_id: l.item_id, quantity: l.quantity, uom: l.uom };
    if (!canAsk || l.price === undefined) return line;
    const name = byId.get(l.item_id)?.name ?? '';
    const price = vnd(l.price);
    if (!(price > 0)) throw new Error(`${name}: nhập giá đề nghị hoặc bấm Bỏ giá đề nghị.`);
    if (!(l.reason ?? '').trim()) throw new Error(`${name}: nhập lý do đề nghị giá.`);
    return { ...line, price, reason: (l.reason ?? '').trim() };
  });

  async function run(fn: () => Promise<void>) { if (working) return; setWorking(true); try { await fn(); } catch (e) { say((e as Error).message, true); } finally { setWorking(false); } }
  const photo = (f: File | undefined) => f && run(async () => {
    const data = await compress(f);
    const r = await send(`${base}/photos`, { client_id: uuid(), file_name: `anh-${Date.now()}.jpg`, data }, `Ảnh ${visit.name}`);
    setVisit({ ...visit, photos: visit.photos + 1 }); afterSend();
    say(r.queued ? 'Đã lưu ảnh, sẽ gửi khi có mạng.' : 'Đã gửi ảnh.');
  });
  const frontPhoto = (f: File | undefined) => f && run(async () => {
    const data = await compress(f);
    const r = await send(`${base}/outlet-photo`, { client_id: uuid(), file_name: `mat-tien-${Date.now()}.jpg`, data }, `Ảnh mặt tiền ${visit.name}`);
    setVisit({ ...visit, front: true }); afterSend();
    say(r.queued ? 'Đã lưu ảnh mặt tiền, sẽ gửi khi có mạng.' : 'Đã gửi ảnh mặt tiền.');
  });
  const doQuote = () => run(async () => { setQuote(await call<Quote>('/quote', { partner_id: visit.partner_id, lines: body() })); });
  const doOrder = () => run(async () => {
    if (valid.length === 0) throw new Error('Chưa có mặt hàng nào.');
    const cid = visit.order?.cid || uuid();
    const r = await send<{ order_no: string; total: number; status: string; hold: string | null; distributor?: string | null }>(`${base}/order`,
      { client_id: cid, lines: body(), delivery_date: delivery || null, note: note.trim() || null }, `Đơn ${visit.name}`);
    if (r.queued) { setVisit({ ...visit, order: { cid, queued: true } }); say('Mất mạng — đơn sẽ gửi khi có mạng (giá chốt theo máy chủ).'); }
    else { setVisit({ ...visit, order: { cid, no: r.data.order_no, total: r.data.total, hold: r.data.hold } }); say(r.data.hold ? `Đơn ${r.data.order_no} chờ xử lý: ${r.data.hold}` : r.data.distributor ? `Đã đặt đơn ${r.data.order_no} — gửi nhà phân phối ${r.data.distributor} giao.` : `Đã đặt đơn ${r.data.order_no}.`, !!r.data.hold); }
    saveCache(`draft.${visit.cid}`, null); afterSend();
  });
  // Bán trên xe (313): cần có mạng — máy chủ lập đơn + hoá đơn bán, xuất kho xe, phát hành hoá đơn điện tử nếu xe có ký hiệu.
  const doSale = () => run(async () => {
    if (valid.length === 0) throw new Error('Chưa có mặt hàng nào.');
    if (!window.confirm(`Bán và lập hoá đơn cho ${visit.name}?`)) return;
    const cid = visit.order?.cid || uuid();
    const r = await call<Sale>(`${base}/sale`, { client_id: cid, lines: body(), note: note.trim() || null });
    setVisit({ ...visit, order: { cid, no: r.order_no, total: Number(r.total), invoice: r.invoice_no, einvoice: r.einvoice_no, einvoice_error: r.einvoice_error } });
    saveCache(`draft.${visit.cid}`, null); afterSend();
    setAmount(String(Math.round(Number(r.total))));
    say(`Đã bán, hoá đơn ${r.invoice_no}${r.einvoice_no ? ` · HĐĐT số ${r.einvoice_no}` : ''} — thu tiền nếu khách trả ngay.`, !!r.einvoice_error);
    setPanel('collect');
  });
  const vanQty = useMemo(() => new Map((van?.stock ?? []).map((x) => [x.item_id, Number(x.quantity)])), [van]);
  const suggest = (l: Shelf) => { const p = par.find((x) => x.item_id === l.item_id); return p && l.quantity.trim() ? Math.max(0, Math.round((Number(p.qty) - qty(l.quantity)) * 1000) / 1000) : 0; };
  const suggested = shelf.filter((l) => suggest(l) > 0);
  const doStock = (toOrder: boolean) => run(async () => {
    const counted = shelf.filter((l) => l.quantity.trim());
    if (counted.length === 0) throw new Error('Nhập số đếm trên kệ (hết hàng thì nhập 0).');
    if (counted.some((l) => !(qty(l.quantity) >= 0))) throw new Error('Số đếm trên kệ không hợp lệ.');
    const r = await send(`${base}/stock`, { lines: counted.map((l) => ({ item_id: l.item_id, quantity: qty(l.quantity) })) }, `Hàng trên kệ ${visit.name}`);
    setVisit({ ...visit, stock: counted.length }); afterSend();
    if (!toOrder) { say(r.queued ? 'Đã ghi, sẽ gửi khi có mạng.' : 'Đã lưu hàng trên kệ.'); setPanel(null); return; }
    // Chỉ thêm mặt hàng chưa có trong đơn: số nhân viên đã nhập giữ nguyên.
    const add = suggested.filter((l) => !valid.some((x) => x.item_id === l.item_id));
    setLines([...valid, ...add.map((l) => ({ item_id: l.item_id, quantity: suggest(l), uom: null }))]);
    const kept = suggested.length - add.length;
    say(`Đã lưu hàng trên kệ, thêm ${add.length} mặt hàng gợi ý vào đơn${kept ? `; ${kept} mặt hàng đã có trong đơn giữ nguyên số` : ''}.`);
    setPanel(van ? 'sale' : 'order');
  });
  const doCollect = () => run(async () => {
    const v = Number(amount.replace(/\D/g, ''));
    if (!v) throw new Error('Nhập số tiền thu.');
    if (!window.confirm(`Thu ${money(v)} đồng của ${visit.name}?`)) return;
    const r = await send(`${base}/collect`, { client_id: uuid(), amount: v, note: null }, `Thu tiền ${visit.name}`);
    setVisit({ ...visit, collected: visit.collected + v }); setAmount(''); afterSend(); say(r.queued ? 'Đã ghi khoản thu, sẽ gửi khi có mạng.' : `Đã thu ${money(v)} — phiếu thu chờ nộp thủ quỹ.`); setPanel(null);
  });
  const doCoords = () => run(async () => {
    const pos = await position();
    if (!pos) throw new Error('Không lấy được vị trí.');
    await send(`${base}/coords`, { client_id: uuid(), lat: pos.lat, lng: pos.lng, note: null }, `Vị trí ${visit.name}`);
    setVisit({ ...visit, coords: true }); afterSend(); say('Đã gửi đề nghị cập nhật vị trí điểm bán — chờ người phụ trách duyệt.');
  });
  const doOut = () => run(async () => {
    if (!visit.order && !reason) throw new Error('Không đặt hàng — chọn lý do.');
    if (me.settings.photo_required && visit.photos === 0) throw new Error('Đơn vị yêu cầu chụp ít nhất một ảnh trước khi ra điểm.');
    const pos = work ? await position() : null;
    const r = await send(`${base}/checkout`, { lat: pos?.lat ?? null, lng: pos?.lng ?? null, at: new Date().toISOString(), reason_id: visit.order ? null : reason, note: outNote.trim() || null }, `Ra điểm ${visit.name}`);
    saveCache(`shelf.${visit.cid}`, null); setVisit(null); afterSend(); say(r.queued ? 'Đã ra điểm, sẽ gửi khi có mạng.' : 'Đã ra điểm.'); onDone();
  });

  return (
    <div className="kh-col" data-testid="bn-visit">
      <div className="kh-top"><h2>{visit.name}</h2><div className="xg-muted bn-small">Vào điểm lúc {hm(visit.at)}{visit.photos ? ` · ${visit.photos} ảnh` : ''}{visit.collected ? ` · đã thu ${money(visit.collected)}` : ''}</div></div>
      <input ref={file} type="file" accept="image/*" capture="environment" hidden onChange={(e) => { void photo(e.target.files?.[0]); e.target.value = ''; }} data-testid="bn-photo-file" />
      <input ref={front} type="file" accept="image/*" capture="environment" hidden onChange={(e) => { void frontPhoto(e.target.files?.[0]); e.target.value = ''; }} data-testid="bn-front-file" />
      <div className="bn-grid">
        <button className="xg-btn" onClick={() => file.current?.click()} data-testid="bn-photo">Chụp ảnh{visit.photos ? ` (${visit.photos})` : ''}</button>
        {van && (!visit.order || visit.order.invoice) && <button className={`xg-btn ${panel === 'sale' ? 'xg-primary' : ''}`} onClick={() => setPanel('sale')} data-testid="bn-p-sale">{visit.order?.invoice ? 'Đã bán' : 'Bán trên xe'}</button>}
        {!visit.order?.invoice && <button className={`xg-btn ${panel === 'order' ? 'xg-primary' : ''}`} onClick={() => setPanel('order')} data-testid="bn-p-order">{visit.order ? 'Đơn đã đặt' : 'Đặt hàng'}</button>}
        <button className={`xg-btn ${panel === 'stock' ? 'xg-primary' : ''}`} onClick={() => setPanel('stock')} data-testid="bn-p-stock">Hàng trên kệ{visit.stock ? ` (${visit.stock})` : ''}</button>
        <button className={`xg-btn ${panel === 'collect' ? 'xg-primary' : ''}`} onClick={() => setPanel('collect')} data-testid="bn-p-collect">Thu tiền</button>
        <button className={`xg-btn ${panel === 'survey' ? 'xg-primary' : ''}`} onClick={() => setPanel('survey')} data-testid="bn-p-survey">Khảo sát{mySurveys.length ? ` (${mySurveys.length})` : ''}</button>
        <button className={`xg-btn ${panel === 'return' ? 'xg-primary' : ''}`} onClick={() => setPanel('return')} data-testid="bn-p-return">Trả hàng{visit.returns ? ` (${visit.returns})` : ''}</button>
        {myDisplays.length > 0 && <button className={`xg-btn ${panel === 'display' ? 'xg-primary' : ''}`} onClick={() => setPanel('display')} data-testid="bn-p-display">Trưng bày{displaysLeft.length ? ` (${displaysLeft.length})` : ' ✓'}</button>}
      </div>

      {panel === 'order' && (visit.order ? (
        <div className="kh-item kh-done" data-testid="bn-order-done">
          {visit.order.queued ? <b>Đơn chờ gửi (mất mạng)</b> : <b>Đơn {visit.order.no ?? ''}{visit.order.total != null ? ` · ${money(visit.order.total)}` : ''}</b>}
          {visit.order.hold && <div className="bn-bad bn-small">{visit.order.hold}</div>}
          <div className="xg-muted bn-small">Mỗi lần ghé một đơn — sửa đơn ở văn phòng.</div>
        </div>
      ) : (
        <div className="kh-col">
          <LinesEditor catalog={catalog} lines={lines} setLines={setLines} testid="bn-order" ask={canAsk} />
          {quote ? (
            <div className="kh-item" data-testid="bn-quote">
              {quote.lines.map((l, i) => <div key={i} className="kh-line bn-small"><span className="grow">{l.gift ? '🎁 ' : ''}{l.name}</span><span>{num(l.quantity)} {l.unit} × {money(l.unit_price)}</span><b>{money(l.amount - l.discount)}</b></div>)}
              <AskNote quote={quote} tolerance={Number(me.settings.price_tolerance ?? 0)} />
              {quote.applied.length > 0 && <div className="bn-small">Khuyến mại: {quote.applied.map((a) => a.name || a.code).join('; ')}</div>}
              {(quote.stopped ?? []).length > 0 && <div className="bn-small bn-bad" data-testid="bn-quote-stopped">Hết ngân sách, không áp: {(quote.stopped ?? []).map((a) => a.name || a.code).join('; ')}</div>}
              <div className="bn-small">Tiền hàng {money(quote.goods)}{quote.discount ? ` · giảm ${money(quote.discount)}` : ''} · thuế {money(quote.vat)}</div>
              <b className="bn-total" data-testid="bn-quote-total">Cộng {money(quote.total)}</b>
            </div>
          ) : valid.length > 0 && <div className="xg-muted bn-small">Tạm tính {money(estimate)} (giá chung) — bấm Tính đơn để có giá theo khách, khuyến mại.</div>}
          <label className="kh-fld">Ngày giao<input className="xg-input" type="date" value={delivery} onChange={(e) => setDelivery(e.target.value)} data-testid="bn-delivery" /></label>
          <input className="xg-input" value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} placeholder="Ghi chú đơn (không bắt buộc)" />
          <div className="xg-row">
            <button className="xg-btn grow" disabled={!online || valid.length === 0 || working} onClick={() => void doQuote()} data-testid="bn-quote-btn">Tính đơn</button>
            <button className="xg-btn xg-primary grow" disabled={valid.length === 0 || working} onClick={() => void doOrder()} data-testid="bn-order-send">Đặt hàng</button>
          </div>
        </div>
      ))}

      {panel === 'sale' && (visit.order ? (
        <div className="kh-item kh-done" data-testid="bn-sale-done">
          {visit.order.invoice ? <b>Hoá đơn {visit.order.invoice} · {money(visit.order.total)}</b> : <b>Lần ghé đã có đơn {visit.order.no ?? ''}</b>}
          {visit.order.einvoice && <div className="bn-small" data-testid="bn-sale-einvoice">Hoá đơn điện tử số {visit.order.einvoice}</div>}
          {visit.order.einvoice_error && <div className="bn-bad bn-small" data-testid="bn-sale-einvoice-error">Chưa phát hành hoá đơn điện tử: {visit.order.einvoice_error} — văn phòng phát hành lại.</div>}
          {visit.order.invoice && !visit.order.einvoice && !visit.order.einvoice_error && <div className="xg-muted bn-small">Xe chưa gắn ký hiệu hoá đơn điện tử — văn phòng phát hành.</div>}
        </div>
      ) : (
        <div className="kh-col" data-testid="bn-sale">
          <div className="xg-muted bn-small">Bán hàng có sẵn trên xe {van?.van?.code}: lập hoá đơn bán ngay, xuất kho xe. Giá, khuyến mại như đặt hàng. Cần có mạng.</div>
          <LinesEditor catalog={catalog} lines={lines} setLines={setLines} testid="bn-sale" ask={canAsk} />
          {valid.length > 0 && <div className="bn-small" data-testid="bn-sale-stock">Trên xe: {valid.map((l) => { const it = byId.get(l.item_id); return `${it?.code ?? l.item_id} ${num(vanQty.get(l.item_id) ?? 0)} ${it?.unit ?? ''}`; }).join(' · ')}</div>}
          {quote ? (
            <div className="kh-item" data-testid="bn-sale-quote">
              {quote.lines.map((l, i) => <div key={i} className="kh-line bn-small"><span className="grow">{l.gift ? '🎁 ' : ''}{l.name}</span><span>{num(l.quantity)} {l.unit} × {money(l.unit_price)}</span><b>{money(l.amount - l.discount)}</b></div>)}
              {quote.applied.length > 0 && <div className="bn-small">Khuyến mại: {quote.applied.map((a) => a.name || a.code).join('; ')}</div>}
              <b className="bn-total">Cộng {money(quote.total)}</b>
            </div>
          ) : valid.length > 0 && <div className="xg-muted bn-small">Tạm tính {money(estimate)} (giá chung).</div>}
          <input className="xg-input" value={note} maxLength={250} onChange={(e) => setNote(e.target.value)} placeholder="Ghi chú (không bắt buộc)" />
          <div className="xg-row">
            <button className="xg-btn grow" disabled={!online || valid.length === 0 || working} onClick={() => void doQuote()} data-testid="bn-sale-quote-btn">Tính tiền</button>
            <button className="xg-btn xg-primary grow" disabled={!online || valid.length === 0 || working} onClick={() => void doSale()} data-testid="bn-sale-send">Bán, lập hoá đơn</button>
          </div>
          {!online && <div className="bn-bad bn-small">Mất mạng — không bán trên xe được; có thể Đặt hàng (gửi khi có mạng).</div>}
        </div>
      ))}

      {panel === 'stock' && (
        <div className="kh-col">
          <div className="xg-muted bn-small">Số lượng còn trên kệ của điểm bán (theo đơn vị tính chính). Hết hàng nhập 0, để trống là chưa đếm.</div>
          {shelf.map((l) => { const it = byId.get(l.item_id) ?? par.find((p) => p.item_id === l.item_id); const p = par.find((x) => x.item_id === l.item_id); const s = suggest(l); return (
            <div key={l.item_id} className="kh-line" data-testid={`bn-stock-line-${it?.code}`}>
              <span className="grow bn-small">{it ? `${it.code} · ${it.name}` : l.item_id}{p && <span className="xg-muted"><br />Tồn chuẩn {num(p.qty)}{s > 0 ? <b> → gợi ý đặt {num(s)}</b> : ''}</span>}</span>
              <input className="xg-input bn-qty" inputMode="decimal" value={l.quantity} aria-label={`Số trên kệ ${it?.code ?? ''}`} onChange={(e) => setShelf(shelf.map((x) => (x.item_id === l.item_id ? { ...x, quantity: e.target.value.replace(/[^\d.,]/g, '') } : x)))} data-testid={`bn-stock-qty-${it?.code}`} />
              <span className="bn-small">{it?.unit}</span>
            </div>); })}
          <ItemPicker catalog={catalog} testid="bn-stock-pick" onPick={(i) => !shelf.some((l) => l.item_id === i.id) && setShelf([...shelf, { item_id: i.id, quantity: '' }])} />
          <div className="xg-row">
            <button className="xg-btn grow" disabled={working} onClick={() => void doStock(false)} data-testid="bn-stock-save">Lưu hàng trên kệ</button>
            {!visit.order && suggested.length > 0 && <button className="xg-btn xg-primary grow" disabled={working} onClick={() => void doStock(true)} data-testid="bn-stock-order">Lưu, thêm {suggested.length} mặt hàng gợi ý vào đơn</button>}
          </div>
        </div>
      )}

      {panel === 'collect' && (
        <div className="kh-col">
          <div className="xg-muted bn-small">Tiền khách trả nợ — lập phiếu thu nháp, thủ quỹ ghi sổ khi bạn nộp tiền.</div>
          <input className="xg-input" inputMode="numeric" value={amount ? money(Number(amount.replace(/\D/g, ''))) : ''} onChange={(e) => setAmount(e.target.value.replace(/\D/g, ''))} placeholder="Số tiền" data-testid="bn-amount" />
          <button className="xg-btn xg-primary" disabled={working || !amount} onClick={() => void doCollect()} data-testid="bn-collect">Thu tiền</button>
        </div>
      )}

      {panel === 'survey' && (mySurveys.length === 0
        ? <div className="xg-muted bn-small" data-testid="bn-survey-none">{(visit.surveys ?? []).length ? 'Đã trả lời các khảo sát của điểm này.' : 'Không có khảo sát nào cho điểm bán này.'}</div>
        : <SurveyPanel key={mySurveys[0].id} list={mySurveys} visit={visit} say={say} afterSend={afterSend} working={working}
            onPhoto={(n) => setVisit({ ...visit, photos: visit.photos + n })}
            onDone={(x) => { setVisit({ ...visit, surveys: [...(visit.surveys ?? []), x.id] }); if (x.once) setSurveys(surveys.map((y) => (y.id === x.id ? { ...y, outlets: y.outlets.filter((p) => p !== visit.partner_id) } : y))); }} />)}

      {panel === 'return' && <ReturnPanel catalog={catalog} visit={visit} say={say} afterSend={afterSend} onPhoto={() => file.current?.click()}
        onDone={() => { setVisit({ ...visit, returns: (visit.returns ?? 0) + 1 }); setPanel(null); }} />}
      {panel === 'display' && (displaysLeft.length === 0
        ? <div className="xg-muted bn-small" data-testid="bn-display-none">Đã ghi trưng bày các chương trình của điểm này trong lần ghé.</div>
        : <DisplayPanel key={displaysLeft.map((d) => d.reg_id).join(',')} list={displaysLeft} visit={visit} say={say} afterSend={afterSend} onPhoto={() => file.current?.click()}
            onDone={(regId) => setVisit({ ...visit, displays: [...(visit.displays ?? []), regId] })} />)}

      <div className="kh-item" data-testid="bn-out">
        <b>Ra điểm</b>
        {!visit.order && <select className="xg-input" value={reason ?? ''} onChange={(e) => setReason(e.target.value ? Number(e.target.value) : null)} data-testid="bn-reason">
          <option value="">— Lý do không đặt hàng —</option>{me.reasons.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}</select>}
        <input className="xg-input" value={outNote} maxLength={500} onChange={(e) => setOutNote(e.target.value)} placeholder="Ghi chú lần ghé" />
        <button className="xg-btn xg-go xg-big" disabled={working} onClick={() => void doOut()} data-testid="bn-checkout">Ra điểm</button>
        <button className="xg-btn xg-sm" disabled={working} onClick={() => front.current?.click()} data-testid="bn-front-btn">{visit.front ? 'Đã chụp ảnh mặt tiền ✓ (chụp thêm)' : 'Chụp ảnh mặt tiền điểm bán'}</button>
        {work && !visit.coords && <button className="xg-btn xg-sm" disabled={working || !online} onClick={() => void doCoords()} data-testid="bn-coords">Vị trí điểm bán sai? Đề nghị cập nhật theo vị trí hiện tại</button>}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- Khảo sát, trả hàng tại điểm bán (311)

type Ans = { text?: string; number?: string; choices?: string[]; photo?: string };

function SurveyPanel({ list, visit, say, afterSend, working, onPhoto, onDone }: { list: Survey[]; visit: Visit; say: Say; afterSend: () => void; working: boolean;
  onPhoto: (n: number) => void; onDone: (s: Survey) => void }) {
  const [sid, setSid] = useState(list[0].id);
  const sv = list.find((x) => x.id === sid) ?? list[0];
  const [ans, setAns] = useState<Record<number, Ans>>({});
  const [busy, setBusy] = useState(false);
  const cam = useRef<HTMLInputElement>(null);
  const [shotFor, setShotFor] = useState<number | null>(null);
  const set = (q: number, p: Ans) => setAns({ ...ans, [q]: { ...ans[q], ...p } });
  async function shot(f: File | undefined) {
    if (!f || shotFor == null) return;
    try {
      const data = await compress(f);
      const pc = uuid();
      const r = await send(`/visits/${visit.cid}/photos`, { client_id: pc, file_name: `khao-sat-${Date.now()}.jpg`, data }, `Ảnh khảo sát ${visit.name}`);
      set(shotFor, { photo: pc }); onPhoto(1); afterSend();
      say(r.queued ? 'Đã lưu ảnh, sẽ gửi khi có mạng.' : 'Đã gửi ảnh.');
    } catch (e) { say((e as Error).message, true); }
  }
  async function submit() {
    if (busy || working) return;
    setBusy(true);
    try {
      for (const q of sv.questions) {
        const a = ans[q.id] ?? {};
        const empty = q.kind === 'photo' ? !a.photo : q.kind === 'choice' || q.kind === 'multi' ? !(a.choices ?? []).length : q.kind === 'text' ? !(a.text ?? '').trim() : !(a.number ?? '').trim();
        if (q.required && empty) throw new Error(`Chưa trả lời: ${q.text}`);
      }
      for (const q of sv.questions) {
        const s = ans[q.id]?.number ?? '';
        if ((q.kind === 'number' || q.kind === 'price') && s.trim() && !Number.isFinite(qty(s))) throw new Error(`Số không hợp lệ: ${q.text}`);
      }
      const answers = sv.questions.map((q) => { const a = ans[q.id] ?? {}; return { question_id: q.id, text: q.kind === 'text' ? (a.text ?? '').trim() || null : null,
        number: q.kind === 'number' || q.kind === 'price' ? (a.number?.trim() ? qty(a.number) : null) : null, choices: a.choices ?? null, photo_client_id: a.photo ?? null }; });
      const r = await send(`/visits/${visit.cid}/survey`, { client_id: uuid(), survey_id: sv.id, answers }, `Khảo sát ${sv.code} ${visit.name}`);
      afterSend(); say(r.queued ? 'Đã ghi khảo sát, sẽ gửi khi có mạng.' : 'Đã gửi khảo sát.'); onDone(sv); setAns({});
    } catch (e) { say((e as Error).message, true); } finally { setBusy(false); }
  }
  return (
    <div className="kh-col" data-testid="bn-survey">
      {list.length > 1 && <select className="xg-input" value={sv.id} onChange={(e) => { setSid(Number(e.target.value)); setAns({}); }} data-testid="bn-survey-pick">
        {list.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select>}
      <b>{sv.name}</b>{sv.note && <div className="xg-muted bn-small">{sv.note}</div>}
      <input ref={cam} type="file" accept="image/*" capture="environment" hidden onChange={(e) => { void shot(e.target.files?.[0]); e.target.value = ''; }} />
      {sv.questions.map((q, i) => { const a = ans[q.id] ?? {}; return (
        <div key={q.id} className="kh-item" data-testid={`bn-q-${i}`}>
          <div className="bn-small"><b>{i + 1}. {q.text}</b>{q.required ? ' *' : ''}</div>
          {q.kind === 'choice' && q.options.map((o) => <label key={o} className="bn-opt"><input type="radio" name={`q${q.id}`} checked={(a.choices ?? [])[0] === o} onChange={() => set(q.id, { choices: [o] })} /> {o}</label>)}
          {q.kind === 'multi' && q.options.map((o) => <label key={o} className="bn-opt"><input type="checkbox" checked={(a.choices ?? []).includes(o)}
            onChange={(e) => set(q.id, { choices: e.target.checked ? [...(a.choices ?? []), o] : (a.choices ?? []).filter((x) => x !== o) })} /> {o}</label>)}
          {(q.kind === 'number' || q.kind === 'price') && <input className="xg-input" inputMode="decimal" value={a.number ?? ''} placeholder={q.kind === 'price' ? 'Giá (đồng)' : 'Số'}
            onChange={(e) => set(q.id, { number: q.kind === 'price' ? e.target.value.replace(/\D/g, '') : e.target.value })} data-testid={`bn-q-num-${i}`} />}
          {q.kind === 'text' && <input className="xg-input" maxLength={1000} value={a.text ?? ''} onChange={(e) => set(q.id, { text: e.target.value })} data-testid={`bn-q-text-${i}`} />}
          {q.kind === 'photo' && <button className="xg-btn xg-sm" onClick={() => { setShotFor(q.id); cam.current?.click(); }}>{a.photo ? 'Đã chụp ✓ (chụp lại)' : 'Chụp ảnh'}</button>}
        </div>); })}
      <button className="xg-btn xg-primary" disabled={busy || working} onClick={() => void submit()} data-testid="bn-survey-send">Gửi khảo sát</button>
    </div>
  );
}

function DisplayPanel({ list, visit, say, afterSend, onPhoto, onDone }: { list: Disp[]; visit: Visit; say: Say; afterSend: () => void; onPhoto: () => void; onDone: (regId: number) => void }) {
  const [rid, setRid] = useState(list[0].reg_id);
  const d = list.find((x) => x.reg_id === rid) ?? list[0];
  const [facings, setFacings] = useState('');
  const [missing, setMissing] = useState<number[]>([]);
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  async function submit() {
    if (busy) return;
    setBusy(true);
    try {
      if (!visit.photos) throw new Error('Chụp ảnh trưng bày trước (nút Chụp ảnh).');
      if (facings.trim() === '') throw new Error('Nhập số mặt kệ đang trưng bày.');
      const r = await send(`/visits/${visit.cid}/display`, { client_id: uuid(), reg_id: d.reg_id, facings: Number(facings), missing, note: note.trim() || null }, `Trưng bày ${visit.name}`);
      afterSend(); say(r.queued ? 'Đã ghi trưng bày, sẽ gửi khi có mạng.' : 'Đã ghi trưng bày — giám sát chấm đạt / không đạt.'); onDone(d.reg_id);
      setFacings(''); setMissing([]); setNote('');
    } catch (e) { say((e as Error).message, true); } finally { setBusy(false); }
  }
  return (
    <div className="kh-col" data-testid="bn-display">
      {list.length > 1 && <select className="xg-input" value={d.reg_id} onChange={(e) => { setRid(Number(e.target.value)); setMissing([]); }} data-testid="bn-display-pick">
        {list.map((x) => <option key={x.reg_id} value={x.reg_id}>{x.program} · {x.level}</option>)}</select>}
      <div className="kh-item bn-small"><b>{d.program}</b> — {d.level}<br />Yêu cầu: {d.facings} mặt kệ{d.position ? `, ${d.position}` : ''}
        <div className="xg-muted">Tháng này đã ghi {d.month_checks} lần{d.last_result === 'fail' ? ' · lần trước không đạt' : d.last_result === 'pass' ? ' · lần trước đạt' : ''}</div></div>
      <label className="bn-small">Số mặt kệ đang trưng bày<input className="xg-input" inputMode="numeric" value={facings} onChange={(e) => setFacings(e.target.value.replace(/\D/g, ''))} data-testid="bn-display-facings" /></label>
      {d.items.length > 0 && <div className="kh-item"><div className="bn-small"><b>Hàng bắt buộc có trên kệ</b></div>
        {d.items.map((it) => <label key={it.id} className="bn-opt"><input type="checkbox" checked={!missing.includes(it.id)} data-testid={`bn-display-item-${it.code}`}
          onChange={(e) => setMissing(e.target.checked ? missing.filter((x) => x !== it.id) : [...missing, it.id])} /> {it.code} · {it.name}</label>)}</div>}
      <input className="xg-input" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} placeholder="Ghi chú (không bắt buộc)" />
      <div className="xg-row"><button className="xg-btn grow" onClick={onPhoto}>Chụp ảnh trưng bày{visit.photos ? ` (${visit.photos} ảnh)` : ''}</button>
        <button className="xg-btn xg-primary grow" disabled={busy} onClick={() => void submit()} data-testid="bn-display-send">Ghi trưng bày</button></div>
    </div>
  );
}

function ReturnPanel({ catalog, visit, say, afterSend, onPhoto, onDone }: { catalog: CatItem[]; visit: Visit; say: Say; afterSend: () => void; onPhoto: () => void; onDone: () => void }) {
  const [lines, setLines] = useState<RLine[]>([]);
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const byId = useMemo(() => new Map(catalog.map((i) => [i.id, i])), [catalog]);
  const set = (k: number, p: Partial<RLine>) => setLines(lines.map((l, i) => (i === k ? { ...l, ...p } : l)));
  async function submit() {
    if (busy) return;
    setBusy(true);
    try {
      const valid = lines.filter((l) => l.quantity > 0);
      if (valid.length === 0) throw new Error('Chưa có mặt hàng trả.');
      const r = await send(`/visits/${visit.cid}/return`, { client_id: uuid(), note: note.trim() || null,
        lines: valid.map((l) => ({ item_id: l.item_id, quantity: l.quantity, lot_no: l.lot_no.trim() || null, reason: l.reason.trim() || null })) }, `Trả hàng ${visit.name}`);
      afterSend(); say(r.queued ? 'Đã ghi đề nghị trả hàng, sẽ gửi khi có mạng.' : 'Đã gửi đề nghị trả hàng — văn phòng lập phiếu trả lại.'); setLines([]); setNote(''); onDone();
    } catch (e) { say((e as Error).message, true); } finally { setBusy(false); }
  }
  return (
    <div className="kh-col" data-testid="bn-return">
      <div className="xg-muted bn-small">Hàng khách trả (hỏng, hết hạn, sai hàng…). Văn phòng kiểm tra rồi lập phiếu hàng bán bị trả lại. Chụp ảnh hàng trả bằng nút Chụp ảnh.</div>
      {lines.map((l, k) => { const it = byId.get(l.item_id); return (
        <div key={l.item_id} className="kh-item" data-testid={`bn-ret-line-${it?.code}`}>
          <div className="xg-row"><span className="grow bn-small">{it ? `${it.code} · ${it.name}` : l.item_id}</span>
            <QtyInput value={l.quantity} onChange={(v) => set(k, { quantity: v })} label={`Số trả ${it?.code ?? ''}`} testid={`bn-ret-qty-${it?.code}`} />
            <span className="bn-small">{it?.unit}</span><button className="xg-btn xg-sm" onClick={() => setLines(lines.filter((_, i) => i !== k))} aria-label="Bỏ dòng">✕</button></div>
          <div className="xg-row"><input className="xg-input" maxLength={50} value={l.lot_no} placeholder="Lô (nếu có)" onChange={(e) => set(k, { lot_no: e.target.value })} data-testid={`bn-ret-lot-${it?.code}`} />
            <input className="xg-input" maxLength={200} value={l.reason} placeholder="Lý do" onChange={(e) => set(k, { reason: e.target.value })} data-testid={`bn-ret-reason-${it?.code}`} /></div>
        </div>); })}
      <ItemPicker catalog={catalog} testid="bn-ret-pick" onPick={(i) => !lines.some((l) => l.item_id === i.id) && setLines([...lines, { item_id: i.id, quantity: 1, lot_no: '', reason: '' }])} />
      <input className="xg-input" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} placeholder="Ghi chú (không bắt buộc)" />
      <div className="xg-row"><button className="xg-btn grow" onClick={onPhoto}>Chụp ảnh hàng trả{visit.photos ? ` (${visit.photos} ảnh)` : ''}</button>
        <button className="xg-btn xg-primary grow" disabled={busy || lines.length === 0} onClick={() => void submit()} data-testid="bn-ret-send">Gửi đề nghị trả</button></div>
    </div>
  );
}

// ---------------------------------------------------------------- Đề xuất điểm bán mới

function NewOutletView({ me, say, afterSend, onDone }: Ctx & { onDone: () => void }) {
  const [f, setF] = useState({ name: '', owner_name: '', phone: '', address: '', tax_code: '', outlet_type_id: null as number | null, route_id: me.routes[0]?.id ?? null as number | null,
    weekday: ((new Date().getDay() + 6) % 7) + 1 as number | null, note: '' });
  const [pos, setPos] = useState<{ lat: number; lng: number } | null>(null);
  const [img, setImg] = useState<string | null>(null);
  const [working, setWorking] = useState(false);
  const file = useRef<HTMLInputElement>(null);
  const work = inWorkHours(me.settings.work_from, me.settings.work_to);
  const t = (s: string) => s.trim() || null;
  async function submit() {
    if (working) return;
    setWorking(true);
    try {
      if (!f.name.trim()) throw new Error('Nhập tên điểm bán.');
      if (!f.route_id) throw new Error('Chọn tuyến.');
      const cid = uuid();
      const r = await send('/requests', { client_id: cid, name: f.name.trim(), owner_name: t(f.owner_name), phone: t(f.phone), address: t(f.address), tax_code: t(f.tax_code), outlet_type_id: f.outlet_type_id,
        route_id: f.route_id, weekday: f.weekday, lat: pos?.lat ?? null, lng: pos?.lng ?? null, note: t(f.note) }, `Điểm mới ${f.name}`);
      if (img) { try { await send(`/requests/${cid}/photos`, { client_id: uuid(), file_name: 'mat-tien.jpg', data: img }, `Ảnh điểm mới ${f.name}`); } catch { enqueue(`/requests/${cid}/photos`, { client_id: uuid(), file_name: 'mat-tien.jpg', data: img }, `Ảnh điểm mới ${f.name}`); } }
      afterSend(); say(r.queued ? 'Đã ghi đề xuất, sẽ gửi khi có mạng.' : 'Đã gửi đề xuất điểm bán mới — chờ người phụ trách khu vực duyệt.'); onDone();
    } catch (e) { say((e as Error).message, true); } finally { setWorking(false); }
  }
  if (me.routes.length === 0) return <div className="xg-muted">Bạn chưa được giao tuyến nào — không đề xuất điểm bán mới được.</div>;
  return (
    <div className="kh-col" data-testid="bn-new">
      <h2>Đề xuất điểm bán mới</h2>
      <input className="xg-input" value={f.name} maxLength={250} onChange={(e) => setF({ ...f, name: e.target.value })} placeholder="Tên điểm bán *" data-testid="bn-new-name" />
      <input className="xg-input" value={f.owner_name} maxLength={150} onChange={(e) => setF({ ...f, owner_name: e.target.value })} placeholder="Chủ điểm bán" />
      <input className="xg-input" inputMode="tel" value={f.phone} maxLength={50} onChange={(e) => setF({ ...f, phone: e.target.value })} placeholder="Điện thoại" data-testid="bn-new-phone" />
      <input className="xg-input" value={f.address} maxLength={500} onChange={(e) => setF({ ...f, address: e.target.value })} placeholder="Địa chỉ" />
      <input className="xg-input" value={f.tax_code} maxLength={20} onChange={(e) => setF({ ...f, tax_code: e.target.value })} placeholder="Mã số thuế (nếu có)" />
      <select className="xg-input" value={f.outlet_type_id ?? ''} onChange={(e) => setF({ ...f, outlet_type_id: e.target.value ? Number(e.target.value) : null })}>
        <option value="">— Loại điểm bán —</option>{me.outlet_types.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}</select>
      <div className="xg-row">
        <select className="xg-input" value={f.route_id ?? ''} onChange={(e) => setF({ ...f, route_id: Number(e.target.value) })} data-testid="bn-new-route">{me.routes.map((r) => <option key={r.id} value={r.id}>{r.code} · {r.name}</option>)}</select>
        <select className="xg-input" value={f.weekday ?? ''} onChange={(e) => setF({ ...f, weekday: e.target.value ? Number(e.target.value) : null })}>{WEEKDAYS.map((w, i) => i > 0 && <option key={i} value={i}>{w}</option>)}</select>
      </div>
      {work ? <button className="xg-btn" onClick={() => void position().then((p) => (p ? setPos(p) : say('Không lấy được vị trí.', true)))} data-testid="bn-new-pos">{pos ? `Vị trí: ${pos.lat}, ${pos.lng} ✓` : 'Lấy vị trí ở đây (đang đứng tại điểm bán)'}</button>
        : <div className="xg-muted bn-small">Ngoài giờ làm — không lấy vị trí.</div>}
      <input ref={file} type="file" accept="image/*" capture="environment" hidden onChange={(e) => { const x = e.target.files?.[0]; if (x) void compress(x).then(setImg, (er) => say((er as Error).message, true)); e.target.value = ''; }} />
      <button className="xg-btn" onClick={() => file.current?.click()}>{img ? 'Đã chụp ảnh mặt tiền ✓ (chụp lại)' : 'Chụp ảnh mặt tiền'}</button>
      <input className="xg-input" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} placeholder="Ghi chú" />
      <button className="xg-btn xg-primary xg-big" disabled={working} onClick={() => void submit()} data-testid="bn-new-send">Gửi đề xuất</button>
    </div>
  );
}

// ---------------------------------------------------------------- Lịch sử trong ngày, tiền đang giữ, đề xuất

type History = { visits: (VisitRow & { code: string; name: string; reason: string | null; distance_m: number | null; photos: number; collected: number; surveys: number })[];
  holding: { id: number; name: string; amount: number; voucher_no: string; voucher_date: string }[]; requests: { id: number; kind: string; name: string; status: string; decision_note: string | null }[];
  returns?: { id: number; name: string; status: string; decision_note: string | null; voucher_no: string | null; lines: string | null }[];
  prices?: { id: number; name: string; status: string; decision_note: string | null; order_no: string; lines: string | null }[] };
const PRICE: Record<string, string> = { pending: 'Chờ duyệt', auto: 'Trong ngưỡng', approved: 'Đã duyệt', rejected: 'Từ chối', cancelled: 'Đơn đã huỷ' };
const RET: Record<string, string> = { pending: 'Chờ xử lý', done: 'Đã lập phiếu', rejected: 'Từ chối' };
const REQ: Record<string, string> = { pending: 'Chờ duyệt', approved: 'Đã duyệt', rejected: 'Từ chối' };

function HistoryView({ tick, me }: Ctx) {
  const [h, err] = useData<History>('/history', 'history', tick);
  if (!h) return <div className="xg-muted">{err || 'Đang tải…'}</div>;
  const hold = h.holding.reduce((s, x) => s + Number(x.amount), 0);
  return (
    <div className="kh-col" data-testid="bn-history">
      <div className="kh-item"><b data-testid="bn-holding">Tiền đang giữ: {money(hold || me.cash_holding)}</b>
        {h.holding.map((x) => <div key={x.id} className="bn-small">{x.voucher_no} · {x.name} · {money(x.amount)}</div>)}
        <div className="xg-muted bn-small">Nộp cho thủ quỹ — thủ quỹ ghi sổ phiếu thu thì hết số đang giữ.</div></div>
      <h3>Lần ghé hôm nay</h3>
      {h.visits.length === 0 && <div className="xg-muted">Chưa ghé điểm nào.</div>}
      {h.visits.map((v) => (
        <div key={v.client_id} className="kh-item">
          <b>{v.name}</b> <span className="bn-small">{hm(v.checkin_at)}–{hm(v.checkout_at)}{v.in_route ? '' : ' · ngoài lịch'}{v.off_site ? ` · cách ${money(v.distance_m)} m` : ''}</span>
          <div className="bn-small">{v.order_no ? `Đơn ${v.order_no} · ${money(v.total_amount)} · ${ORDER_STATUS[v.order_status ?? ''] ?? ''}` : v.reason ?? (v.checkout_at ? '' : 'Đang ở điểm')}
            {Number(v.collected) > 0 ? ` · thu ${money(v.collected)}` : ''}{v.photos ? ` · ${v.photos} ảnh` : ''}{v.surveys ? ` · ${v.surveys} khảo sát` : ''}</div>
          {v.order_hold && <div className="bn-bad bn-small">{v.order_hold}</div>}
        </div>))}
      {(h.prices ?? []).length > 0 && <h3>Giá đề nghị</h3>}
      {(h.prices ?? []).map((r) => <div key={r.id} className="kh-line bn-small" data-testid={`bn-price-${r.order_no}`}><span className="grow">{r.order_no} · {r.name}: {r.lines}</span><b>{PRICE[r.status] ?? r.status}</b>{r.decision_note ? ` — ${r.decision_note}` : ''}</div>)}
      {(h.returns ?? []).length > 0 && <h3>Đề nghị trả hàng</h3>}
      {(h.returns ?? []).map((r) => <div key={r.id} className="kh-line bn-small" data-testid={`bn-ret-${r.id}`}><span className="grow">{r.name}: {r.lines}</span><b>{RET[r.status] ?? r.status}</b>{r.voucher_no ? ` ${r.voucher_no}` : ''}{r.decision_note ? ` — ${r.decision_note}` : ''}</div>)}
      {h.requests.length > 0 && <h3>Đề xuất của bạn</h3>}
      {h.requests.map((r) => <div key={r.id} className="kh-line bn-small"><span className="grow">{r.kind === 'coords' ? 'Vị trí: ' : 'Điểm mới: '}{r.name}</span><b>{REQ[r.status] ?? r.status}</b>{r.decision_note ? ` — ${r.decision_note}` : ''}</div>)}
    </div>
  );
}

// ---------------------------------------------------------------- Xe bán hàng: hàng trên xe, quyết toán cuối ngày (313)

function VanView({ van, visit, say, afterSend, online }: Ctx) {
  const done = van?.settlement?.status === 'done';
  const [counts, setCounts] = useState<Record<number, string>>(() => Object.fromEntries((van?.counted ?? []).map((c) => [c.item_id, String(Number(c.counted_qty))])));
  const [cash, setCash] = useState(() => (van?.settlement ? String(Math.round(Number(van.settlement.cash_counted))) : ''));
  const [note, setNote] = useState(van?.settlement?.note ?? '');
  const [working, setWorking] = useState(false);
  if (!van?.van) return <div className="xg-muted">Bạn không giữ xe bán hàng nào.</div>;
  const stock = van.stock ?? [];
  // Hàng đã đếm lần nộp trước mà nay không còn trên xe vẫn hiện để sửa.
  const rows = [...stock, ...(van.counted ?? []).filter((c) => !stock.some((x) => x.item_id === c.item_id)).map((c) => ({ item_id: c.item_id, code: `#${c.item_id}`, name: '', unit: '', quantity: 0 }))];
  async function submit() {
    if (working) return;
    setWorking(true);
    try {
      const missing = rows.filter((x) => (counts[x.item_id] ?? '').trim() === '');
      if (missing.length) throw new Error(`Chưa đếm: ${missing.map((x) => x.code).join(', ')} (hết hàng thì ghi 0).`);
      const wrong = rows.filter((x) => !(qty(counts[x.item_id]) >= 0));
      if (wrong.length) throw new Error(`Số đếm không hợp lệ: ${wrong.map((x) => x.code).join(', ')}.`);
      const v = Number(cash.replace(/\D/g, '') || 0);
      if (!window.confirm(`Nộp quyết toán xe ${van!.van!.code}: tiền mặt ${money(v)} đồng?`)) return;
      const r = await call<{ id: number; diff: number }>('/van/settle', { cash: v, note: note.trim() || null,
        lines: rows.map((x) => ({ item_id: x.item_id, quantity: qty(counts[x.item_id]) })) });
      afterSend();
      say(r.diff ? `Đã nộp quyết toán — ${r.diff} mặt hàng lệch số trên sổ, văn phòng kiểm tra.` : 'Đã nộp quyết toán, số đếm khớp sổ.', r.diff > 0);
    } catch (e) { say((e as Error).message, true); } finally { setWorking(false); }
  }
  return (
    <div className="kh-col" data-testid="bn-van">
      <div className="kh-top"><h2>Xe {van.van.code} · {van.van.name}</h2><div className="xg-muted bn-small">{van.van.plate_no ?? ''}{van.van.einvoice ? ' · phát hành hoá đơn điện tử khi bán' : ''}</div></div>
      <div className="kh-item"><b data-testid="bn-van-sales">Bán hôm nay {money(van.sales)}</b> <span className="bn-small">· tiền đã thu {money(van.collected)}</span></div>
      {van.settlement && <div className={`kh-item ${done ? 'kh-done' : ''}`} data-testid="bn-van-status">{done ? 'Văn phòng đã xác nhận quyết toán hôm nay — không bán trên xe tiếp được.' : `Đã nộp quyết toán (tiền mặt ${money(van.settlement.cash_counted)}) — chờ văn phòng xác nhận, nộp lại được.`}</div>}
      <h3>Hàng trên xe — đếm khi quyết toán</h3>
      {rows.length === 0 && <div className="xg-muted">Trên xe không còn hàng.</div>}
      {rows.map((x) => (
        <div key={x.item_id} className="kh-line" data-testid={`bn-van-line-${x.code}`}>
          <span className="grow bn-small">{x.code} · {x.name}</span><span className="bn-small">sổ {num(x.quantity)} {x.unit}</span>
          <input className="xg-input bn-qty" inputMode="decimal" disabled={done} value={counts[x.item_id] ?? ''} placeholder="đếm" onChange={(e) => setCounts({ ...counts, [x.item_id]: e.target.value })} data-testid={`bn-van-count-${x.code}`} />
        </div>))}
      {!done && <>
        <input className="xg-input" inputMode="numeric" value={cash ? money(Number(cash.replace(/\D/g, ''))) : ''} onChange={(e) => setCash(e.target.value.replace(/\D/g, ''))} placeholder="Tiền mặt đang giữ" data-testid="bn-van-cash" />
        <input className="xg-input" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} placeholder="Ghi chú (hàng hỏng, thiếu…)" />
        {visit && <div className="bn-bad bn-small">Bạn đang ở điểm {visit.name} — ra điểm trước khi quyết toán.</div>}
        <button className="xg-btn xg-primary xg-big" disabled={working || !online || !!visit} onClick={() => void submit()} data-testid="bn-van-settle">Nộp quyết toán cuối ngày</button>
        <div className="xg-muted bn-small">Văn phòng xác nhận: hàng mang về kho được nhập lại kho chính, lệch số thì lập biên bản kiểm kê để xử lý.</div>
      </>}
    </div>
  );
}
