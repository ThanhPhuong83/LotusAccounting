import { useEffect, useMemo, useState } from 'react';
import { ArrowDown, ArrowUp, Pencil, Plus, RefreshCw, Save, Trash2, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { TileMap, type MapLine, type MapPoint } from '../../components/TileMap';
import { del, errorText, post, put } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, getSession, moduleOn } from '../../lib/session';
import { useLoad } from '../inventory/WmsScreens';

// ================================================================ Bán hàng hiện trường đợt 2 (311): giám sát (bản đồ, ghé cùng), chỉ số và chỉ tiêu, khảo sát điểm bán

type Opt = { id: number; code: string; name: string; is_active?: boolean };
const opt = (rows: Opt[] | null | undefined) => (rows ?? []).filter((r) => r.is_active !== false).map((r) => ({ value: String(r.id), code: r.code, label: r.name }));
const off = () => <Empty text="Đơn vị chưa bật Bán hàng hiện trường. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
const hm = (iso: string | null | undefined) => (iso ? fmtDateTime(iso).slice(-5) : '');
const pct = (v: number | null | undefined) => (v == null ? '' : `${Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%`);
const monthStart = () => { const d = isoToday(); return `${d.slice(0, 8)}01`; };

// ---------------------------------------------------------------- Giám sát: bản đồ trong ngày, ghé cùng chấm điểm

type MVisit = { id: number; checkin_at: string; checkout_at: string | null; checkin_lat: number | null; checkin_lng: number | null; distance_m: number | null; in_route: boolean;
  off_site: boolean; result: string | null; reason: string | null; order_no: string | null; amount: number | null };
type MPoint = { user_id: number; partner_id: number; code: string; name: string; address: string | null; lat: number | null; lng: number | null; planned: boolean;
  route_code: string | null; seq: number; status: 'visited' | 'not_visited' | 'off_route'; off_site: boolean; visits: MVisit[] };
type MUser = { user_id: number; user_name: string; planned: number; visited: number; off_route: number; off_site: number; orders: number; amount: number;
  first_in: string | null; last_out: string | null; now_at: string | null };
type Monitor = { date: string; users: MUser[]; points: MPoint[]; tiles: string | null; attribution: string | null };

const COLORS = { visited: '#2da44e', not_visited: '#8c959f', off_route: '#0969da', off_site: '#cf222e', checkin: '#8250df' };
const STATUS: Record<string, string> = { visited: 'Đã ghé', not_visited: 'Chưa ghé', off_route: 'Ngoài tuyến' };

export function DmsMonitorScreen() {
  const [tab, setTab] = useState<'map' | 'coach'>('map');
  if (!moduleOn('dms')) return off();
  return (
    <div className="split">
      <div className="toolbar"><div className="seg">
        <button className={tab === 'map' ? 'on' : ''} onClick={() => setTab('map')} data-testid="dms-tab-map">Bản đồ trong ngày</button>
        <button className={tab === 'coach' ? 'on' : ''} onClick={() => setTab('coach')} data-testid="dms-tab-coach">Ghé cùng, chấm điểm</button>
      </div></div>
      {tab === 'map' ? <MapTab /> : <CoachTab />}
    </div>
  );
}

function MapTab() {
  const [date, setDate] = useState(isoToday());
  const [m, load] = useLoad<Monitor>('/dms/monitor', { date });
  const [user, setUser] = useState<number | null>(null);
  const [pick, setPick] = useState<string | null>(null);
  useEffect(() => { setPick(null); }, [date, user]);
  const pts = useMemo(() => (m?.points ?? []).filter((p) => !user || p.user_id === user), [m, user]);
  const { mapPoints, mapLines } = useMemo(() => {
    const mp: MapPoint[] = []; const ml: MapLine[] = [];
    for (const p of pts) {
      if (p.lat == null || p.lng == null) continue;
      const color = p.status === 'visited' && p.off_site ? COLORS.off_site : COLORS[p.status];
      mp.push({ id: `${p.user_id}-${p.partner_id}`, lat: Number(p.lat), lng: Number(p.lng), color, label: p.planned ? String(p.seq) : '+',
        title: `${p.code} · ${p.name} — ${STATUS[p.status]}${p.off_site ? ' (xa điểm bán)' : ''}`, testid: `dms-pin-${p.code}` });
      for (const v of p.visits)
        if (v.off_site && v.checkin_lat != null && v.checkin_lng != null) {
          mp.push({ id: `c${v.id}`, lat: Number(v.checkin_lat), lng: Number(v.checkin_lng), color: COLORS.checkin, small: true, title: `Vị trí vào điểm ${p.name}: cách ${fmtMoney(v.distance_m)} m` });
          ml.push({ id: `d${v.id}`, points: [[Number(v.checkin_lat), Number(v.checkin_lng)], [Number(p.lat), Number(p.lng)]], color: COLORS.off_site, dashed: true });
        }
    }
    // Đường đi theo giờ vào điểm của nhân viên đang chọn.
    if (user) {
      const seq = pts.flatMap((p) => p.visits.map((v) => ({ at: v.checkin_at, lat: v.checkin_lat ?? p.lat, lng: v.checkin_lng ?? p.lng }))).filter((x) => x.lat != null && x.lng != null)
        .sort((a, b) => a.at.localeCompare(b.at));
      if (seq.length > 1) ml.push({ id: 'path', points: seq.map((x) => [Number(x.lat), Number(x.lng)] as [number, number]), color: '#1f6feb' });
    }
    return { mapPoints: mp, mapLines: ml };
  }, [pts, user]);
  const noCoord = pts.filter((p) => p.lat == null || p.lng == null);
  const sel = pts.find((p) => `${p.user_id}-${p.partner_id}` === pick) ?? null;
  const cols = useMemo<Column<MUser>[]>(() => [
    { key: 'user_name', title: 'Nhân viên', width: 150 }, { key: 'planned', title: 'Phải ghé', type: 'number', width: 70 }, { key: 'visited', title: 'Đã ghé', type: 'number', width: 64 },
    { key: 'off_route', title: 'Ngoài tuyến', type: 'number', width: 78 }, { key: 'off_site', title: 'Xa điểm', type: 'number', width: 64, cellClass: (r) => (r.off_site ? 'text-warn' : undefined) },
    { key: 'orders', title: 'Đơn', type: 'number', width: 50 }, { key: 'amount', title: 'Doanh số', type: 'money', width: 110 },
    { key: 'first_in', title: 'Vào đầu', width: 64, value: (r) => hm(r.first_in) }, { key: 'last_out', title: 'Ra cuối', width: 64, value: (r) => hm(r.last_out) },
    { key: 'now_at', title: 'Đang ở điểm', width: 160 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Ngày <DateInput value={date} onChange={(v) => v && setDate(v)} id="dms-m-date" /></label>
        <label className="tb-field">Nhân viên <div style={{ width: 190 }}><Combo value={user ? String(user) : null} allowClear id="dms-m-user"
          options={(m?.users ?? []).map((u) => ({ value: String(u.user_id), label: u.user_name }))} onChange={(v) => setUser(v ? Number(v) : null)} /></div></label>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Cập nhật</button>
        <span className="grow" />
        <div className="tm-legend"><span><i style={{ background: COLORS.visited }} />Đã ghé</span><span><i style={{ background: COLORS.not_visited }} />Chưa ghé</span>
          <span><i style={{ background: COLORS.off_route }} />Ngoài tuyến</span><span><i style={{ background: COLORS.off_site }} />Xa điểm bán</span><span><i style={{ background: COLORS.checkin }} />Vị trí vào điểm (khi xa)</span></div>
      </div>
      <div className="pad" style={{ display: 'grid', gridTemplateColumns: 'minmax(420px, 1fr) minmax(360px, 1.3fr)', gap: 12, alignItems: 'start' }}>
        <div>
          <DataGrid rows={m?.users ?? []} columns={cols} rowKey={(r) => r.user_id} loading={!m} selectedKey={user} onSelect={(r) => setUser(r ? r.user_id : null)}
            storageKey="sales/dms-monitor/users" exportName="Giam sat trong ngay" emptyText="Không có nhân viên có lịch / lần ghé trong ngày" />
          {sel && (
            <div className="card pad" data-testid="dms-m-point">
              <b>{sel.code} · {sel.name}</b> <span className="muted small">{sel.address}</span>
              <div className="small">{STATUS[sel.status]}{sel.planned ? ` · tuyến ${sel.route_code}, thứ tự ${sel.seq}` : ''}</div>
              {sel.visits.map((v) => (
                <div key={v.id} className="small">Vào {hm(v.checkin_at)}{v.checkout_at ? ` – ra ${hm(v.checkout_at)}` : ' (đang ở điểm)'}
                  {v.off_site ? <b className="text-warn"> · cách {fmtMoney(v.distance_m)} m</b> : ''}{v.order_no ? ` · đơn ${v.order_no} ${fmtMoney(v.amount)}` : v.reason ? ` · ${v.reason}` : ''}</div>))}
            </div>
          )}
          {noCoord.length > 0 && <div className="muted small pad-v" data-testid="dms-m-nocoord">Chưa có toạ độ (không hiện trên bản đồ): {noCoord.map((p) => `${p.code} (${STATUS[p.status]})`).join(', ')}</div>}
        </div>
        <TileMap points={mapPoints} lines={mapLines} tiles={m?.tiles ?? null} attribution={m?.attribution} height={520} selected={pick} onPick={(id) => id.includes('-') && setPick(id)} />
      </div>
    </>
  );
}

type Coaching = { id: number; coach_date: string; supervisor_id: number; supervisor_name: string; user_id: number; user_name: string; route_id: number | null; route_code: string | null;
  outlets: number; total_score: number; max_total: number; percent: number | null; note: string | null; updated_at: string };
type Criterion = { id: number; code: string; name: string; max_score: number; is_active: boolean };
type Staff = { route_id: number; route_code: string; route_name: string; user_id: number; user_name: string };

function CoachTab() {
  const [from, setFrom] = useState(monthStart());
  const [to, setTo] = useState(isoToday());
  const [rows, load] = useLoad<Coaching[]>('/dms/coachings', { from, to });
  const [sel, setSel] = useState<Coaching | null>(null);
  const [editing, setEditing] = useState<Coaching | 'new' | null>(null);
  const me = getSession()?.user.id;
  const mine = (r: Coaching | null) => !!r && (r.supervisor_id === me || can('dms.manage'));
  const cols = useMemo<Column<Coaching>[]>(() => [
    { key: 'coach_date', title: 'Ngày', type: 'date', width: 90 }, { key: 'supervisor_name', title: 'Giám sát', width: 150 }, { key: 'user_name', title: 'Nhân viên được chấm', width: 160 },
    { key: 'route_code', title: 'Tuyến', width: 70 }, { key: 'outlets', title: 'Số điểm ghé cùng', type: 'number', width: 100 },
    { key: 'total_score', title: 'Điểm', width: 80, value: (r) => `${r.total_score}/${r.max_total}` }, { key: 'percent', title: 'Đạt', width: 64, value: (r) => pct(r.percent) },
    { key: 'note', title: 'Nhận xét', width: 300 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá phiếu ghé cùng ngày ${fmtDate(sel.coach_date)} của ${sel.user_name}?`, { danger: true }))) return;
    try { await del(`/dms/coachings/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="dms-c-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="dms-c-to" /></label></span>
        <button className="btn btn-primary" onClick={() => setEditing('new')} data-testid="dms-coach-new"><Plus size={14} /> Phiếu ghé cùng</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEditing(sel)} data-testid="dms-coach-edit"><Pencil size={14} /> {mine(sel) ? 'Sửa' : 'Xem'}</button>
        <button className="btn" disabled={!mine(sel)} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <div className="muted small pad">Giám sát đi cùng nhân viên trên tuyến, chấm theo các tiêu chí khai ở Thiết lập › Tiêu chí ghé cùng (mỗi tiêu chí có điểm tối đa). Người phụ trách khu vực chấm nhân viên có tuyến thuộc khu vực mình; chỉ người chấm (hoặc người thiết lập) sửa / xoá phiếu.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => setEditing(r)}
        storageKey="sales/dms-monitor/coach" exportName="Ghe cung cham diem" emptyText="Chưa có phiếu ghé cùng" />
      {editing && <CoachDialog row={editing === 'new' ? null : editing} readOnly={editing !== 'new' && !mine(editing)} onClose={() => setEditing(null)}
        onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function CoachDialog({ row, readOnly, onClose, onDone }: { row: Coaching | null; readOnly: boolean; onClose: () => void; onDone: () => void }) {
  const [crit] = useLoad<Criterion[]>('/dms/coach-criteria');
  const [staff] = useLoad<Staff[]>('/dms/coach-staff');
  const [old] = useLoad<{ criterion_id: number; score: number; note: string | null }[]>(row ? `/dms/coachings/${row.id}` : null);
  const [f, setF] = useState({ coach_date: row?.coach_date?.slice(0, 10) ?? isoToday(), user_id: row?.user_id ?? null as number | null, route_id: row?.route_id ?? null as number | null,
    outlets: row?.outlets ?? 0, note: row?.note ?? '' });
  const [scores, setScores] = useState<Record<number, { score: string; note: string }>>({});
  const [err, setErr] = useState('');
  useEffect(() => { if (old) setScores(Object.fromEntries(old.map((s) => [s.criterion_id, { score: String(s.score), note: s.note ?? '' }]))); }, [old]);
  const users = useMemo(() => { const m = new Map<number, string>(); (staff ?? []).forEach((s) => m.set(s.user_id, s.user_name)); return [...m].map(([id, name]) => ({ value: String(id), label: name })); }, [staff]);
  const routes = (staff ?? []).filter((s) => s.user_id === f.user_id).map((s) => ({ value: String(s.route_id), code: s.route_code, label: s.route_name }));
  const shown = (crit ?? []).filter((c) => c.is_active || scores[c.id]);
  const total = shown.reduce((s, c) => s + (scores[c.id]?.score !== undefined && scores[c.id].score !== '' ? Number(scores[c.id].score) : 0), 0);
  const max = shown.filter((c) => scores[c.id]?.score !== undefined && scores[c.id].score !== '').reduce((s, c) => s + c.max_score, 0);
  async function save() {
    const body = { ...f, note: f.note.trim() || null, scores: shown.filter((c) => scores[c.id]?.score !== undefined && scores[c.id].score !== '')
      .map((c) => ({ criterion_id: c.id, score: Number(scores[c.id].score), note: scores[c.id].note.trim() || null })) };
    try { if (row) await put(`/dms/coachings/${row.id}`, body); else await post('/dms/coachings', body); toast('Đã lưu phiếu ghé cùng.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Ghé cùng ${row.user_name} — ${fmtDate(row.coach_date)}` : 'Phiếu ghé cùng'} onClose={onClose} width={820}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-coach-err">{err}</div> : <span className="grow"><b>Tổng {total}/{max}</b>{max ? ` (${pct(Math.round(total * 1000 / max) / 10)})` : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>{!readOnly && <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-coach-save">Lưu</button>}</>}>
      <fieldset disabled={readOnly} style={{ border: 0, padding: 0, margin: 0 }}>
        <div className="form-grid">
          <label className="fld"><span>Ngày</span><DateInput value={f.coach_date} onChange={(v) => v && setF({ ...f, coach_date: v })} id="dms-coach-date" /></label>
          <label className="fld"><span>Nhân viên<i className="req">*</i></span><Combo value={f.user_id ? String(f.user_id) : null} options={users} onChange={(v) => setF({ ...f, user_id: v ? Number(v) : null, route_id: null })} id="dms-coach-user" /></label>
          <label className="fld"><span>Tuyến</span><Combo value={f.route_id ? String(f.route_id) : null} options={routes} allowClear onChange={(v) => setF({ ...f, route_id: v ? Number(v) : null })} id="dms-coach-route" /></label>
          <label className="fld"><span>Số điểm ghé cùng</span><input className="inp" inputMode="numeric" value={f.outlets} onChange={(e) => setF({ ...f, outlets: Number(e.target.value.replace(/\D/g, '')) })} data-testid="dms-coach-outlets" /></label>
        </div>
        <table className="tbl" data-testid="dms-coach-scores">
          <thead><tr><th>Tiêu chí</th><th style={{ width: 90 }}>Tối đa</th><th style={{ width: 90 }}>Điểm</th><th>Ghi chú</th></tr></thead>
          <tbody>{shown.map((c) => (
            <tr key={c.id}><td>{c.code} · {c.name}</td><td className="num">{c.max_score}</td>
              <td><input className="inp" inputMode="numeric" value={scores[c.id]?.score ?? ''} onChange={(e) => setScores({ ...scores, [c.id]: { score: e.target.value.replace(/\D/g, ''), note: scores[c.id]?.note ?? '' } })} data-testid={`dms-coach-s-${c.code}`} /></td>
              <td><input className="inp" maxLength={300} value={scores[c.id]?.note ?? ''} onChange={(e) => setScores({ ...scores, [c.id]: { score: scores[c.id]?.score ?? '', note: e.target.value } })} /></td></tr>))}</tbody>
        </table>
        {shown.length === 0 && <div className="muted small pad">Chưa có tiêu chí — khai ở Thiết lập bán hàng hiện trường › Tiêu chí ghé cùng.</div>}
        <label className="fld"><span>Nhận xét, việc cần cải thiện</span><textarea className="inp" rows={3} maxLength={1000} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} data-testid="dms-coach-note" /></label>
      </fieldset>
      <p className="muted small">Bỏ trống điểm tiêu chí nào thì tiêu chí đó không tính vào tổng. Không chấm cho chính mình.</p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- Chỉ số, chỉ tiêu tháng, độ phủ hàng trọng điểm

type Kpi = { key: string; label: string; planned: number; planned_visited: number; visit_rate: number | null; visits: number; in_route: number; off_route: number; orders: number;
  success_rate: number | null; amount: number; items_per_order: number | null; outlets: number; buyers: number; coverage: number | null; new_buyers: number; work_days: number;
  first_in: string | null; last_out: string | null; minutes: number; avg_minutes: number | null };
type Target = { user_id: number; user_name: string; routes: string; outlets_total: number; outlets_target: number | null; outlets_actual: number; outlets_percent: number | null;
  focus_target: number | null; focus_actual: number; focus_percent: number | null; order_value: number; revenue_target: number | null; revenue_actual: number | null;
  revenue_percent: number | null; salespeople: number };

export function DmsKpiScreen() {
  const [tab, setTab] = useState<'kpi' | 'targets' | 'focus'>('kpi');
  if (!moduleOn('dms')) return off();
  return (
    <div className="split">
      <div className="toolbar"><div className="seg">
        <button className={tab === 'kpi' ? 'on' : ''} onClick={() => setTab('kpi')} data-testid="dms-tab-kpi">Chỉ số</button>
        <button className={tab === 'targets' ? 'on' : ''} onClick={() => setTab('targets')} data-testid="dms-tab-targets">Chỉ tiêu tháng</button>
        <button className={tab === 'focus' ? 'on' : ''} onClick={() => setTab('focus')} data-testid="dms-tab-focus">Độ phủ hàng trọng điểm</button>
      </div></div>
      {tab === 'kpi' ? <KpiTab /> : tab === 'targets' ? <TargetsTab /> : <FocusTab />}
    </div>
  );
}

const BY: [string, string][] = [['user', 'Nhân viên'], ['route', 'Tuyến'], ['area', 'Khu vực'], ['day', 'Ngày']];

function KpiTab() {
  const [from, setFrom] = useState(monthStart());
  const [to, setTo] = useState(isoToday());
  const [by, setBy] = useState('user');
  const [k, load] = useLoad<{ rows: Kpi[]; total: Kpi }>('/dms/kpi', { from, to, by });
  const cols = useMemo<Column<Kpi>[]>(() => [
    { key: 'label', title: BY.find((b) => b[0] === by)?.[1] ?? '', width: 180, value: (r) => (by === 'day' ? fmtDate(r.label) : r.label) },
    { key: 'planned', title: 'Phải ghé', type: 'number', width: 70 }, { key: 'planned_visited', title: 'Đã ghé đúng lịch', type: 'number', width: 92 },
    { key: 'visit_rate', title: '% ghé', width: 64, value: (r) => pct(r.visit_rate) }, { key: 'visits', title: 'Lần ghé', type: 'number', width: 64 },
    { key: 'off_route', title: 'Ngoài tuyến', type: 'number', width: 76 }, { key: 'orders', title: 'Đơn thành công', type: 'number', width: 88 },
    { key: 'success_rate', title: '% có đơn', width: 70, value: (r) => pct(r.success_rate) }, { key: 'amount', title: 'Doanh số đơn', type: 'money', width: 120 },
    { key: 'items_per_order', title: 'Mặt hàng / đơn', type: 'number', width: 84 }, { key: 'outlets', title: 'Điểm bán', type: 'number', width: 70 },
    { key: 'buyers', title: 'Điểm có mua', type: 'number', width: 78 }, { key: 'coverage', title: 'Độ phủ', width: 64, value: (r) => pct(r.coverage) },
    { key: 'new_buyers', title: 'Điểm mua mới', type: 'number', width: 84 }, { key: 'work_days', title: 'Ngày công', type: 'number', width: 70 },
    { key: 'first_in', title: 'Vào điểm đầu (TB)', width: 96 }, { key: 'last_out', title: 'Ra điểm cuối (TB)', width: 96 },
    { key: 'avg_minutes', title: 'Phút / điểm', type: 'number', width: 72 },
  ], [by]);
  const t = k?.total;
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="dms-k-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="dms-k-to" /></label></span>
        <div className="seg">{BY.map(([v, l]) => <button key={v} className={by === v ? 'on' : ''} onClick={() => setBy(v)} data-testid={`dms-k-by-${v}`}>Theo {l.toLowerCase()}</button>)}</div>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      {t && <div className="pad small" data-testid="dms-k-total"><b>Cả kỳ:</b> ghé {t.planned_visited}/{t.planned} điểm phải ghé ({pct(t.visit_rate)}), {t.visits} lần ghé ({t.off_route} ngoài tuyến), {t.orders} đơn ({pct(t.success_rate)}),
        doanh số {fmtMoney(t.amount)} đ, độ phủ {t.buyers}/{t.outlets} điểm ({pct(t.coverage)}), {t.new_buyers} điểm mua mới.</div>}
      <DataGrid rows={k?.rows ?? []} columns={cols} rowKey={(r) => r.key} loading={!k} storageKey={`sales/dms-kpi/${by}`} exportName="Chi so ban hang hien truong" emptyText="Không có dữ liệu" />
      <div className="muted small pad">Điểm phải ghé theo lịch hiện tại của tuyến và người giữ tuyến từng ngày (lịch sử giao tuyến). Đã ghé đúng lịch = chính nhân viên đó ghé điểm đó trong ngày. Đơn thành công = lần ghé có đơn chưa huỷ. Độ phủ = điểm bán có đơn bán (kể cả đơn lập ở văn phòng) trong kỳ / điểm đang bán của nhóm; điểm mua mới = đơn đầu tiên của điểm nằm trong kỳ. Giờ vào điểm đầu / ra điểm cuối là trung bình các ngày làm, chỉ để điều hành — không thay chấm công.</div>
    </>
  );
}

function TargetsTab() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [month, setMonth] = useState(now.getMonth() + 1);
  const [d, load] = useLoad<{ rows: Target[]; focus_items: number; can_manage: boolean }>('/dms/targets', { year: String(year), month: String(month) });
  const [edit, setEdit] = useState<Record<number, { o: string; f: string }>>({});
  useEffect(() => { if (d) setEdit(Object.fromEntries(d.rows.map((r) => [r.user_id, { o: r.outlets_target?.toString() ?? '', f: r.focus_target?.toString() ?? '' }]))); }, [d]);
  const ro = !d?.can_manage;
  async function save() {
    const rows = Object.entries(edit).map(([u, v]) => ({ user_id: Number(u), outlets: v.o ? Number(v.o) : null, focus_outlets: v.f ? Number(v.f) : null }));
    try { await put('/dms/targets', { year, month, rows }); toast('Đã lưu chỉ tiêu.'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const inp = (r: Target, k: 'o' | 'f') => <input className="inp" style={{ width: 80 }} inputMode="numeric" disabled={ro} value={edit[r.user_id]?.[k] ?? ''}
    onChange={(e) => setEdit({ ...edit, [r.user_id]: { ...(edit[r.user_id] ?? { o: '', f: '' }), [k]: e.target.value.replace(/\D/g, '') } })} data-testid={`dms-t-${k}-${r.user_id}`} />;
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Tháng <select className="inp" value={month} onChange={(e) => setMonth(Number(e.target.value))}>{Array.from({ length: 12 }, (_, i) => <option key={i} value={i + 1}>{i + 1}</option>)}</select></label>
        <label className="tb-field">Năm <input className="inp" style={{ width: 80 }} inputMode="numeric" value={year} onChange={(e) => setYear(Number(e.target.value.replace(/\D/g, '')) || now.getFullYear())} /></label>
        {!ro && <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-t-save"><Save size={14} /> Lưu chỉ tiêu</button>}
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
        <span className="grow" />
        <button className="btn" onClick={() => drillTo('crm/targets', {})}>Chỉ tiêu doanh số…</button>
      </div>
      <div className="pad" style={{ overflow: 'auto' }}>
        <table className="tbl" data-testid="dms-targets">
          <thead><tr><th>Nhân viên</th><th>Tuyến</th><th className="num">Điểm bán</th><th>CT điểm có mua</th><th className="num">Thực hiện</th><th className="num">%</th>
            <th>CT điểm mua hàng trọng điểm</th><th className="num">Thực hiện</th><th className="num">%</th><th className="num">Giá trị đơn</th>
            <th className="num">CT doanh số</th><th className="num">Doanh thu</th><th className="num">%</th></tr></thead>
          <tbody>{(d?.rows ?? []).map((r) => (
            <tr key={r.user_id}><td>{r.user_name}</td><td>{r.routes}</td><td className="num">{r.outlets_total}</td><td>{inp(r, 'o')}</td><td className="num">{r.outlets_actual}</td><td className="num">{pct(r.outlets_percent)}</td>
              <td>{inp(r, 'f')}</td><td className="num">{r.focus_actual}</td><td className="num">{pct(r.focus_percent)}</td><td className="num">{fmtMoney(r.order_value)}</td>
              <td className="num">{r.revenue_target == null ? <span className="muted">{r.salespeople ? 'chưa giao' : 'tuyến chưa có NV bán hàng'}</span> : fmtMoney(r.revenue_target)}</td>
              <td className="num">{r.revenue_actual == null ? '' : fmtMoney(r.revenue_actual)}</td><td className="num">{pct(r.revenue_percent)}</td></tr>))}</tbody>
        </table>
        {d && d.rows.length === 0 && <div className="muted small pad">Chưa có nhân viên giữ tuyến.</div>}
      </div>
      <div className="muted small pad">Điểm có mua / điểm mua hàng trọng điểm: điểm bán thuộc các tuyến nhân viên đang giữ có đơn bán chưa huỷ trong tháng ({d?.focus_items ?? 0} mặt hàng trọng điểm, khai ở Thiết lập › Hàng trọng điểm). Doanh số theo chỉ tiêu đang có ở màn Chỉ tiêu doanh số: chỉ tiêu tháng của nhân viên bán hàng ghi trên tuyến, thực hiện = doanh thu thuần hoá đơn đã ghi sổ của nhân viên bán hàng đó. Để trống chỉ tiêu = không giao.</div>
    </>
  );
}

function FocusTab() {
  const [from, setFrom] = useState(monthStart());
  const [to, setTo] = useState(isoToday());
  const [areaId, setAreaId] = useState<number | null>(null);
  const [areas] = useLoad<Opt[]>('/dms/areas');
  const [d, load] = useLoad<{ total: number; rows: { id: number; code: string; name: string; unit: string; outlets: number; quantity: number }[] }>('/dms/focus-coverage',
    { from, to, ...(areaId ? { areaId: String(areaId) } : {}) });
  type R = { id: number; code: string; name: string; unit: string; outlets: number; quantity: number };
  const cols = useMemo<Column<R>[]>(() => [
    { key: 'code', title: 'Mã hàng', width: 100 }, { key: 'name', title: 'Mặt hàng trọng điểm', width: 260 }, { key: 'outlets', title: 'Điểm có mua', type: 'number', width: 90 },
    { key: 'cov', title: 'Độ phủ', width: 80, value: (r) => (d?.total ? pct(Math.round(r.outlets * 1000 / d.total) / 10) : '') },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 100 }, { key: 'unit', title: 'ĐVT', width: 60 },
  ], [d]);
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="dms-f-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="dms-f-to" /></label></span>
        <label className="tb-field">Khu vực <div style={{ width: 180 }}><Combo value={areaId ? String(areaId) : null} options={opt(areas)} allowClear onChange={(v) => setAreaId(v ? Number(v) : null)} id="dms-f-area" /></div></label>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      {d && <div className="pad small" data-testid="dms-f-total">Tổng {d.total} điểm bán đang bán trong phạm vi.</div>}
      <DataGrid rows={d?.rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!d} storageKey="sales/dms-kpi/focus" exportName="Do phu hang trong diem"
        emptyText="Chưa khai mặt hàng trọng điểm (Thiết lập › Hàng trọng điểm)" />
    </>
  );
}

// ---------------------------------------------------------------- Khảo sát điểm bán

type Survey = { id: number; code: string; name: string; valid_from: string; valid_to: string; outlet_type_id: number | null; outlet_type: string | null; area_id: number | null;
  area_name: string | null; once: boolean; is_active: boolean; note: string | null; questions: number; responses: number };
type Question = { id?: number | null; text: string; kind: string; options: string | null; required: boolean; answered?: boolean; key: string };
const KINDS: [string, string][] = [['choice', 'Chọn một'], ['multi', 'Chọn nhiều'], ['number', 'Số'], ['price', 'Giá (đồng)'], ['text', 'Chữ'], ['photo', 'Ảnh']];

export function DmsSurveysScreen() {
  const [tab, setTab] = useState<'forms' | 'results'>('forms');
  if (!moduleOn('dms')) return off();
  return (
    <div className="split">
      <div className="toolbar"><div className="seg">
        <button className={tab === 'forms' ? 'on' : ''} onClick={() => setTab('forms')} data-testid="dms-tab-forms">Mẫu khảo sát</button>
        <button className={tab === 'results' ? 'on' : ''} onClick={() => setTab('results')} data-testid="dms-tab-results">Kết quả</button>
      </div></div>
      {tab === 'forms' ? <FormsTab /> : <ResultsTab />}
    </div>
  );
}

function FormsTab() {
  const [rows, load] = useLoad<Survey[]>('/dms/surveys');
  const [sel, setSel] = useState<Survey | null>(null);
  const [editing, setEditing] = useState<Survey | 'new' | null>(null);
  const canEdit = can('dms.manage');
  const cols = useMemo<Column<Survey>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Khảo sát', width: 240 }, { key: 'valid_from', title: 'Từ ngày', type: 'date', width: 90 },
    { key: 'valid_to', title: 'Đến ngày', type: 'date', width: 90 }, { key: 'outlet_type', title: 'Loại điểm bán', width: 120 }, { key: 'area_name', title: 'Khu vực', width: 120 },
    { key: 'once', title: 'Mỗi điểm một lần', type: 'bool', width: 100 }, { key: 'questions', title: 'Câu hỏi', type: 'number', width: 64 },
    { key: 'responses', title: 'Lần trả lời', type: 'number', width: 80 }, { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 76 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá khảo sát ${sel.code}?`, { danger: true }))) return;
    try { await del(`/dms/surveys/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="dms-survey-new"><Plus size={14} /> Thêm khảo sát</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEditing(sel)} data-testid="dms-survey-edit"><Pencil size={14} /> {canEdit ? 'Sửa' : 'Xem'}</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <div className="muted small pad">Khảo sát hiện trên điện thoại khi nhân viên ở điểm bán thuộc loại điểm bán / khu vực (và khu vực con) đã chọn, trong thời gian khảo sát. Dùng để hỏi về điểm bán, trưng bày, giá và khuyến mại của hàng đối thủ (câu hỏi loại Giá, Chữ, Ảnh).</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => setEditing(r)}
        storageKey="sales/dms-surveys/forms" exportName="Mau khao sat" emptyText="Chưa có khảo sát" />
      {editing && <SurveyDialog row={editing === 'new' ? null : editing} readOnly={!canEdit} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

let qk = 0;
function SurveyDialog({ row, readOnly, onClose, onDone }: { row: Survey | null; readOnly: boolean; onClose: () => void; onDone: () => void }) {
  const [types] = useLoad<Opt[]>('/dms/outlet-types');
  const [areas] = useLoad<Opt[]>('/dms/areas');
  const [qs0] = useLoad<(Question & { id: number })[]>(row ? `/dms/surveys/${row.id}` : null);
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', valid_from: row?.valid_from?.slice(0, 10) ?? isoToday(), valid_to: row?.valid_to?.slice(0, 10) ?? isoToday(),
    outlet_type_id: row?.outlet_type_id ?? null as number | null, area_id: row?.area_id ?? null as number | null, once: row?.once ?? true, is_active: row?.is_active ?? true, note: row?.note ?? '' });
  const [qs, setQs] = useState<Question[]>(row ? [] : [{ text: '', kind: 'choice', options: '', required: true, key: `n${qk++}` }]);
  const [err, setErr] = useState('');
  useEffect(() => { if (qs0) setQs(qs0.map((q) => ({ ...q, key: `q${q.id}` }))); }, [qs0]);
  const set = (i: number, p: Partial<Question>) => setQs(qs.map((q, k) => (k === i ? { ...q, ...p } : q)));
  const move = (i: number, d: number) => { const j = i + d; if (j < 0 || j >= qs.length) return; const a = [...qs]; [a[i], a[j]] = [a[j], a[i]]; setQs(a); };
  async function save() {
    const body = { ...f, note: f.note.trim() || null, questions: qs.map((q) => ({ id: q.id ?? null, text: q.text, kind: q.kind, options: q.kind === 'choice' || q.kind === 'multi' ? q.options : null, required: q.required })) };
    try { if (row) await put(`/dms/surveys/${row.id}`, body); else await post('/dms/surveys', body); toast('Đã lưu khảo sát.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Khảo sát ${row.code}` : 'Thêm khảo sát'} onClose={onClose} width={980}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-survey-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {!readOnly && <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-survey-save">Lưu</button>}</>}>
      <fieldset disabled={readOnly} style={{ border: 0, padding: 0, margin: 0 }}>
        <div className="form-grid">
          <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="dms-survey-code" /></label>
          <label className="fld span2"><span>Tên khảo sát<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="dms-survey-name" /></label>
          <label className="fld"><span>Từ ngày</span><DateInput value={f.valid_from} onChange={(v) => v && setF({ ...f, valid_from: v })} id="dms-survey-from" /></label>
          <label className="fld"><span>Đến ngày</span><DateInput value={f.valid_to} onChange={(v) => v && setF({ ...f, valid_to: v })} id="dms-survey-to" /></label>
          <label className="fld"><span>Loại điểm bán</span><Combo value={f.outlet_type_id ? String(f.outlet_type_id) : null} options={opt(types)} allowClear onChange={(v) => setF({ ...f, outlet_type_id: v ? Number(v) : null })} id="dms-survey-type" /></label>
          <label className="fld"><span>Khu vực (và khu vực con)</span><Combo value={f.area_id ? String(f.area_id) : null} options={opt(areas)} allowClear onChange={(v) => setF({ ...f, area_id: v ? Number(v) : null })} id="dms-survey-area" /></label>
          <label className="fld-check"><input type="checkbox" checked={f.once} onChange={(e) => setF({ ...f, once: e.target.checked })} data-testid="dms-survey-once" /> Mỗi điểm bán trả lời một lần</label>
          <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
          <label className="fld span3"><span>Ghi chú cho nhân viên</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
        </div>
        <div className="toolbar" style={{ marginTop: 8 }}><b>Câu hỏi</b>
          <button type="button" className="btn" onClick={() => setQs([...qs, { text: '', kind: 'number', options: '', required: false, key: `n${qk++}` }])} data-testid="dms-q-add"><Plus size={14} /> Thêm câu hỏi</button></div>
        <div style={{ maxHeight: 360, overflow: 'auto' }}>
          <table className="tbl" data-testid="dms-questions">
            <thead><tr><th style={{ width: 30 }}>#</th><th>Câu hỏi</th><th style={{ width: 120 }}>Loại</th><th style={{ width: 220 }}>Lựa chọn (mỗi dòng một)</th><th style={{ width: 70 }}>Bắt buộc</th><th style={{ width: 96 }} /></tr></thead>
            <tbody>{qs.map((q, i) => (
              <tr key={q.key}>
                <td>{i + 1}</td>
                <td style={{ minWidth: 300 }}><input className="inp" style={{ width: '100%' }} value={q.text} maxLength={300} onChange={(e) => set(i, { text: e.target.value })} data-testid={`dms-q-text-${i}`} /></td>
                <td><select className="inp" value={q.kind} disabled={q.answered} onChange={(e) => set(i, { kind: e.target.value })} data-testid={`dms-q-kind-${i}`}>{KINDS.map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></td>
                <td>{q.kind === 'choice' || q.kind === 'multi' ? <textarea className="inp" rows={3} value={q.options ?? ''} onChange={(e) => set(i, { options: e.target.value })} data-testid={`dms-q-opts-${i}`} /> : <span className="muted small">—</span>}</td>
                <td><input type="checkbox" checked={q.required} onChange={(e) => set(i, { required: e.target.checked })} /></td>
                <td><button type="button" className="btn btn-sm" onClick={() => move(i, -1)}><ArrowUp size={12} /></button><button type="button" className="btn btn-sm" onClick={() => move(i, 1)}><ArrowDown size={12} /></button>
                  <button type="button" className="btn btn-sm" disabled={q.answered} title={q.answered ? 'Đã có trả lời — không xoá' : 'Bỏ câu hỏi'} onClick={() => setQs(qs.filter((_, k) => k !== i))}><X size={12} /></button></td>
              </tr>))}</tbody>
          </table>
        </div>
      </fieldset>
      <p className="muted small">Câu đã có trả lời không xoá, không đổi loại được (sửa nội dung thì được). Loại Giá nhập số đồng, dùng cho giá bán của hàng đối thủ; Ảnh dùng ảnh nhân viên chụp ngay khi trả lời (lưu cùng ảnh lần ghé).</p>
    </Dialog>
  );
}

function ResultsTab() {
  const [surveys] = useLoad<Survey[]>('/dms/surveys');
  const [sid, setSid] = useState<number | null>(null);
  const [from, setFrom] = useState(() => { const d = new Date(); d.setDate(d.getDate() - 90); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState(isoToday());
  useEffect(() => { if (!sid && surveys?.length) setSid(surveys[0].id); }, [surveys]); // eslint-disable-line react-hooks/exhaustive-deps
  type Res = { questions: { id: number; seq: number; text: string; kind: string }[]; rows: Record<string, unknown>[];
    summary: { question_id: number; text: string; kind: string; answered: number; detail: { option: string; count: number }[] | { avg: number; min: number; max: number } | null }[] };
  const [d, load] = useLoad<Res>(sid ? '/dms/survey-results' : null, { surveyId: String(sid ?? 0), from, to });
  const cols = useMemo<Column<Record<string, unknown>>[]>(() => [
    { key: 'visit_date', title: 'Ngày', type: 'date', width: 90 }, { key: 'user_name', title: 'Nhân viên', width: 140 }, { key: 'partner_code', title: 'Mã KH', width: 80 },
    { key: 'partner_name', title: 'Điểm bán', width: 180 }, { key: 'area_name', title: 'Khu vực', width: 110 },
    ...(d?.questions ?? []).map((q) => ({ key: `q${q.id}`, title: `${q.seq}. ${q.text}`, width: 160, ...(q.kind === 'number' || q.kind === 'price' ? { type: 'number' as const } : {}) })),
  ], [d]);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Khảo sát <div style={{ width: 260 }}><Combo value={sid ? String(sid) : null} options={opt(surveys)} onChange={(v) => setSid(v ? Number(v) : null)} id="dms-r-survey" /></div></label>
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="dms-r-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="dms-r-to" /></label></span>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      {d && d.summary.length > 0 && (
        <div className="pad small" data-testid="dms-r-summary" style={{ display: 'flex', flexWrap: 'wrap', gap: 16 }}>
          {d.summary.map((s) => (
            <div key={s.question_id} className="card pad" style={{ minWidth: 200 }}><b>{s.text}</b> <span className="muted">({s.answered} trả lời)</span>
              {Array.isArray(s.detail) ? s.detail.map((o) => <div key={o.option}>{o.option}: <b>{o.count}</b></div>)
                : s.detail ? <div>TB {fmtMoney(s.detail.avg, 2)} · thấp {fmtMoney(s.detail.min, 2)} · cao {fmtMoney(s.detail.max, 2)}</div> : null}
            </div>))}
        </div>
      )}
      <DataGrid rows={d?.rows ?? []} columns={cols} rowKey={(r) => Number(r.id)} loading={!!sid && !d} storageKey={`sales/dms-surveys/results/${sid ?? 0}`} exportName="Ket qua khao sat" emptyText="Chưa có trả lời" />
    </>
  );
}
