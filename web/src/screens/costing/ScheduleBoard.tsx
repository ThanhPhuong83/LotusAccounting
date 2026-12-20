import { Fragment, useEffect, useMemo, useState } from 'react';
import { CalendarRange, ChevronLeft, ChevronRight, Hand, PackageX, RefreshCw } from 'lucide-react';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { PlantFilter } from '../../lib/plants';
import { PeggingDialog, openMrpDoc } from './MrpAdvice';
import '../../styles/plan.css';
import { ShiftBoard } from './ShiftBoard';

// ================================================================ Xếp lịch theo giờ máy còn trống, bảng lịch trung tâm × ngày (269)

export const PRIORITY: Record<number, string> = { 1: 'Gấp', 2: 'Cao', 3: 'Thường', 4: 'Thấp' };
export const SCHEDULE_ORDERS: ComboOption[] = [
  { value: 'priority,due,order', label: 'Ưu tiên, ngày phải xong, ngày lệnh' }, { value: 'priority,order,due', label: 'Ưu tiên, ngày lệnh, ngày phải xong' },
  { value: 'due,priority,order', label: 'Ngày phải xong, ưu tiên, ngày lệnh' }, { value: 'due,order,priority', label: 'Ngày phải xong, ngày lệnh, ưu tiên' },
  { value: 'order,priority,due', label: 'Ngày lệnh, ưu tiên, ngày phải xong' }, { value: 'order,due,priority', label: 'Ngày lệnh, ngày phải xong, ưu tiên' },
];
const WEEK = ['CN', 'T2', 'T3', 'T4', 'T5', 'T6', 'T7'];
const h = (v: number) => fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : 2);
const iso = (s: string) => s.slice(0, 10);
const dm = (s: string | null) => (s ? fmtDate(s).slice(0, 5) : '');
const span = (a: string | null, b: string | null) => (!a || !b ? '' : iso(a) === iso(b) ? dm(a) : `${dm(a)} – ${dm(b)}`);
const addDays = (s: string, n: number) => {
  const d = new Date(`${iso(s)}T00:00:00`); d.setDate(d.getDate() + n);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};

type Gap = { item_code: string; item_name: string; unit: string; quantity: number; kind: string; doc: number | null; source: string; arrive_date: string | null; overdue: boolean };
type OrderGaps = { order_id: number; items: Gap[] };
type BoardOp = {
  id: number; order_id: number; order_code: string; priority: number; due_date: string | null; item_code: string; item_name: string; seq: number; name: string; work_center_id: number;
  start_date: string | null; end_date: string | null; hours: number; manual: boolean; late: boolean; running: boolean; overdue: boolean; planned: boolean;
  days: { date: string; hours: number }[]; alternatives: { work_center_id: number; code: string; name: string; hours: number }[];
  setup_hours?: number | null; routing_setup_hours?: number;
};
/** Giờ chuẩn bị theo bảng giờ, ca (ma trận chuẩn bị) đã tính vào giờ còn lại; rỗng khi dùng giờ của quy trình. */
const setupNote = (op: BoardOp) => (op.setup_hours == null ? '' : `chuẩn bị ${h(op.setup_hours)} giờ theo bảng giờ, ca (quy trình ${h(op.routing_setup_hours ?? 0)} giờ)`);
type Board = {
  from: string; to: string; today: string; operations: BoardOp[];
  centers: { id: number; code: string; name: string; days: { date: string; capacity: number; load: number; over: boolean; overtime?: number }[] }[];
};

function gapText(g: Gap) {
  // Vật tư khách giao của đơn nhận gia công (271).
  if (g.kind === 'TOLL') return `${g.item_code} thiếu ${fmtMoney(g.quantity, 3)} ${g.unit}: ${g.source}, ${g.arrive_date ? `hẹn ${dm(g.arrive_date)}${g.overdue ? ', đã quá hẹn' : ''}` : 'chưa hẹn ngày'}`;
  const when = g.arrive_date ? (g.kind === 'PLAN' ? (g.overdue ? `đặt hôm nay thì ${dm(g.arrive_date)} mới về` : `cần có ngày ${dm(g.arrive_date)}`) : `về ${dm(g.arrive_date)}`)
    : g.overdue && g.doc ? 'đã quá ngày về mà chưa nhập kho' : 'chưa biết ngày về';
  return `${g.item_code} thiếu ${fmtMoney(g.quantity, 3)} ${g.unit}: ${g.source}, ${when}`;
}

function GapList({ items }: { items: Gap[] }) {
  return (
    <ul className="sb-gaps">
      {items.map((g, i) => <li key={i}>{gapText(g)}{g.doc && <> · <button className="link-btn" onClick={() => openMrpDoc(g.kind, g.doc!)}>Mở</button></>}</li>)}
    </ul>
  );
}

/** Bảng lịch: kéo công đoạn sang ngày hoặc trung tâm khác; bấm vào công đoạn để xem, đổi ngày bằng ô nhập. */
export function BoardTab() {
  const [from, setFrom] = useState<string>(isoToday());
  const [days, setDays] = useState(14);
  const [data, setData] = useState<Board | null>(null);
  const [gaps, setGaps] = useState<Map<number, Gap[]>>(new Map());
  const [drag, setDrag] = useState<BoardOp | null>(null);
  const [over, setOver] = useState('');
  const [open, setOpen] = useState<BoardOp | null>(null);
  const [plan, setPlan] = useState(false);
  const [plant, setPlant] = useState<number | null>(null);
  const [view, setView] = useState<'day' | 'shift'>('day');
  const canEdit = can('voucher.edit');

  function load() {
    get<Board>('/production-ops/board', { from, days, plantId: plant ?? undefined }).then(setData, (e) => toast(errorText(e), 'error'));
    get<OrderGaps[]>('/production-ops/board/materials').then((r) => setGaps(new Map(r.map((x) => [x.order_id, x.items]))), (e) => toast(errorText(e), 'error'));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [from, days, plant]);

  const { cells, first, none } = useMemo(() => {
    const c = new Map<string, { op: BoardOp; hours: number }[]>();
    const f = new Map<number, BoardOp>();
    for (const op of data?.operations ?? []) {
      for (const d of op.days) {
        const k = `${op.work_center_id}|${iso(d.date)}`;
        c.set(k, [...(c.get(k) ?? []), { op, hours: d.hours }]);
      }
      const best = f.get(op.order_id);
      if (op.start_date && (!best || op.start_date < best.start_date!)) f.set(op.order_id, op);
    }
    return { cells: c, first: f, none: (data?.operations ?? []).filter((o) => !o.start_date) };
  }, [data]);
  const short = (op: BoardOp) => (first.get(op.order_id)?.id === op.id ? gaps.get(op.order_id) : undefined);
  const fits = (op: BoardOp, wc: number) => op.work_center_id === wc || (!op.running && op.alternatives.some((a) => a.work_center_id === wc));

  async function move(op: BoardOp, date: string, wc: number) {
    try {
      const r = await put<{ start_date: string; end_date: string; notes: string[] }>(`/production-ops/${op.id}/move`, { date, work_center_id: wc });
      toast(`${op.order_code} ${op.name}: ${span(r.start_date, r.end_date)}.${r.notes.length ? ' ' + r.notes.join(' ') : ''}`, r.notes.length ? 'warn' : undefined);
      setOpen(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  function drop(wc: { id: number; code: string }, date: string, capacity: number) {
    const op = drag;
    setDrag(null); setOver('');
    if (!op) return;
    if (!fits(op, wc.id)) return toast(op.running ? `${op.name} đang làm nên chỉ dời ngày, không đổi trung tâm.` : `${wc.code} chưa khai làm thay cho công đoạn ${op.name}. Khai ở thẻ Quy trình công nghệ.`, 'error');
    if (capacity <= 0) return toast(`${wc.code} không làm việc ngày ${dm(date)}.`, 'error');
    if (op.work_center_id === wc.id && op.start_date && iso(op.start_date) === date) return;
    void move(op, date, wc.id);
  }

  const viewSwitch = <div className="seg" data-testid="sb-view"><button className={view === 'day' ? 'on' : ''} onClick={() => setView('day')}>Theo ngày</button><button className={view === 'shift' ? 'on' : ''} onClick={() => setView('shift')}>Theo giờ, ca</button></div>;
  if (view === 'shift') return <><div className="toolbar">{viewSwitch}<PlantFilter value={plant} onChange={setPlant} /></div><ShiftBoard plant={plant} /></>;
  return (
    <>
      <div className="toolbar">
        {viewSwitch}
        <button className="icon-btn" title="Lùi" aria-label="Lùi" disabled={!data || from <= iso(data.today)} onClick={() => setFrom((f) => { const n = addDays(f, -days); return n < isoToday() ? isoToday() : n; })}><ChevronLeft size={16} /></button>
        <label className="tb-field">Từ ngày <DateInput value={from} onChange={(v) => setFrom(v && v > isoToday() ? v : isoToday())} /></label>
        <button className="icon-btn" title="Tới" aria-label="Tới" onClick={() => setFrom((f) => addDays(f, days))}><ChevronRight size={16} /></button>
        <div className="seg">{[7, 14, 28].map((n) => <button key={n} className={days === n ? 'on' : ''} onClick={() => setDays(n)}>{n} ngày</button>)}</div>
        <PlantFilter value={plant} onChange={setPlant} />
        <span className="grow" />
        <button className="btn btn-primary" onClick={() => setPlan(true)} data-testid="sb-plan"><CalendarRange size={14} /> Xếp lịch</button>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="sb-legend">
        <span>{canEdit ? 'Kéo công đoạn sang ngày khác hoặc trung tâm làm thay. Thả vào ngày nào thì bắt đầu ngày đó.' : 'Bấm công đoạn để xem chi tiết.'}</span>
        <span><i className="sb-key sb-late" /> Lệnh trễ hạn</span><span><i className="sb-key sb-run" /> Đang làm</span><span><Hand size={12} /> Dời tay</span><span><PackageX size={12} className="text-warn" /> Vật tư chưa về</span>
      </div>
      <div className="pp-wrap">
        <table className="pp-table sb-table" data-testid="sb-table">
          <thead><tr><th className="pp-fix">Trung tâm</th>{data?.centers[0]?.days.map((d) => (
            <th key={d.date} className={iso(d.date) === iso(data.today) ? 'sb-today' : ''}>{WEEK[new Date(d.date).getDay()]} {dm(d.date)}</th>))}</tr></thead>
          <tbody>
            {data?.centers.map((c) => (
              <tr key={c.id} className={drag ? (fits(drag, c.id) ? 'sb-ok' : 'sb-no') : ''}>
                <td className="pp-fix"><b>{c.code}</b><div className="muted small">{c.name}</div></td>
                {c.days.map((d) => {
                  const k = `${c.id}|${iso(d.date)}`;
                  return (
                    <td key={k} data-testid={`sb-${c.code}-${iso(d.date)}`} className={`${d.over ? 'sb-over' : ''} ${d.capacity <= 0 ? 'sb-off' : ''} ${over === k ? 'sb-drop' : ''}`}
                      onDragOver={(e) => { if (drag) { e.preventDefault(); setOver(k); } }} onDrop={(e) => { e.preventDefault(); drop(c, iso(d.date), d.capacity); }}>
                      <div className="sb-load" title={d.capacity > 0 ? `Đã xếp ${h(d.load)} trên ${h(d.capacity)} giờ${d.overtime ? ` (gồm ${h(d.overtime)} giờ làm thêm)` : ''}` : 'Không làm việc'}>
                        {d.capacity > 0 || d.load > 0 ? <>{h(d.load)}/{h(d.capacity)} giờ{d.over && ' · quá tải'}</> : 'Nghỉ'}
                        {!!d.overtime && <span className="sb-ot" data-testid={`sb-ot-${c.code}-${iso(d.date)}`}> +{h(d.overtime)} làm thêm</span>}
                      </div>
                      {(cells.get(k) ?? []).map(({ op, hours }) => (
                        <button key={op.id} type="button" className={`sb-op ${op.late || op.overdue ? 'sb-late' : ''} ${op.running ? 'sb-run' : ''}`} draggable={canEdit} data-testid={`sb-op-${op.order_code}-${op.seq}`}
                          title={`${op.order_code} · ${op.item_code} ${op.item_name}\n${op.seq} ${op.name}: ${span(op.start_date, op.end_date)}, ${h(op.hours)} giờ${setupNote(op) ? `, ${setupNote(op)}` : ''}${op.due_date ? `\nPhải xong ${dm(op.due_date)}` : ''}`}
                          onDragStart={(e) => { e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', String(op.id)); setDrag(op); }} onDragEnd={() => { setDrag(null); setOver(''); }} onClick={() => setOpen(op)}>
                          <span className="sb-op-top"><b>{op.item_code}</b> {op.name}{op.manual && <Hand size={11} />}{short(op) && <PackageX size={12} className="text-warn" />}</span>
                          <span className="sb-op-sub">{op.order_code} · {h(hours)} giờ{op.priority < 3 ? ` · ${PRIORITY[op.priority].toLowerCase()}` : ''}</span>
                        </button>))}
                    </td>);
                })}
              </tr>))}
            {data && data.centers.length === 0 && <tr><td className="muted" colSpan={99}>Chưa có trung tâm công việc. Khai ở thẻ Trung tâm công việc, rồi khai quy trình cho thành phẩm.</td></tr>}
          </tbody>
        </table>
        {none.length > 0 && <div className="sb-none"><b>Chưa có ngày:</b> {none.map((o) => <button key={o.id} className="link-btn" onClick={() => setOpen(o)}>{o.order_code} {o.name}</button>)}</div>}
      </div>
      {open && data && <MoveDialog op={open} center={data.centers.find((c) => c.id === open.work_center_id)} gaps={short(open)} canEdit={canEdit} onClose={() => setOpen(null)} onMove={move} onReload={() => { setOpen(null); load(); }} />}
      {plan && <ScheduleDialog plant={plant} onClose={() => setPlan(false)} onSaved={() => { setPlan(false); load(); }} />}
    </>
  );
}

function MoveDialog({ op, center, gaps, canEdit, onClose, onMove, onReload }: {
  op: BoardOp; center?: { id: number; code: string; name: string }; gaps?: Gap[]; canEdit: boolean; onClose: () => void; onMove: (op: BoardOp, date: string, wc: number) => Promise<void>; onReload: () => void;
}) {
  const [date, setDate] = useState<string | null>(op.start_date && iso(op.start_date) > isoToday() ? iso(op.start_date) : isoToday());
  const [wc, setWc] = useState(op.work_center_id);
  const [peg, setPeg] = useState(false);
  const opts = [{ value: String(op.work_center_id), code: center?.code ?? '', label: `${center?.name ?? ''}, ${h(op.hours)} giờ` },
    ...(op.running ? [] : op.alternatives.map((a) => ({ value: String(a.work_center_id), code: a.code, label: `${a.name}, ${h(a.hours)} giờ` })))];
  async function auto() {
    try { await put(`/production-ops/${op.id}/dates`, { start_date: null, end_date: null }); toast('Đã trả công đoạn về lịch tự động.'); onReload(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <Dialog title={`${op.seq} ${op.name} — lệnh ${op.order_code}`} onClose={onClose} width={620}
      footer={<><button className="btn" onClick={() => openMrpDoc('MO', op.order_id)}>Mở lệnh</button><button className="btn" onClick={() => setPeg(true)}>Phục vụ ai</button><span className="grow" />
        {canEdit && op.manual && <button className="btn" onClick={() => void auto()}>Lịch tự động</button>}<button className="btn" onClick={onClose}>Đóng</button>
        {canEdit && <button className="btn btn-primary" disabled={!date} onClick={() => void onMove(op, date!, wc)} data-testid="sb-move">Dời công đoạn</button>}</>}>
      <p style={{ marginTop: 0 }}>{op.item_code} {op.item_name}. Đang xếp {span(op.start_date, op.end_date) || 'chưa có ngày'} tại {center?.code}, còn {h(op.hours)} giờ{setupNote(op) && <span data-testid="sb-setup"> ({setupNote(op)})</span>}{op.due_date ? `. Lệnh phải xong ${fmtDate(op.due_date)}` : ''}{op.late ? ', lịch đang trễ' : ''}.</p>
      {gaps && <div className="check-strip" data-testid="sb-gaps"><b>Vật tư chưa về khi lệnh bắt đầu</b><GapList items={gaps} /></div>}
      {canEdit && <div className="form-grid" style={{ marginTop: 10 }}>
        <label className="fld"><span>Bắt đầu ngày</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Trung tâm</span><Combo value={String(wc)} options={opts} disabled={opts.length === 1} onChange={(v) => v && setWc(Number(v))} /></label>
      </div>}
      {canEdit && <p className="muted small">Ngày kết thúc tính theo giờ làm của trung tâm. Công đoạn đã dời tay đứng yên khi xếp lịch.{op.running ? ' Công đoạn đang làm nên không đổi trung tâm.' : op.alternatives.length === 0 ? ' Công đoạn này chưa khai trung tâm làm thay.' : ''}</p>}
      {peg && <PeggingDialog kind="MO" doc={op.order_id} title={`Lệnh sản xuất ${op.order_code}`} onClose={() => setPeg(false)} />}
    </Dialog>
  );
}

// ---------------------------------------------------------------- xếp lịch: xem trước rồi lưu

type PlanOp = { id: number; seq: number; name: string; work_center_code: string; old_center_code: string | null; old_start: string | null; old_end: string | null; start_date: string; end_date: string;
  hours: number; wait_days: number; fixed: boolean; running: boolean; manual: boolean };
type PlanLine = {
  order_id: number; line_id: number; order_code: string; item_code: string; item_name: string; priority: number; due_date: string | null; keep: boolean; failed: boolean; overlap: boolean;
  old_start: string | null; old_end: string | null; start_date: string | null; end_date: string | null; late_days: number; old_late_days: number; changed: boolean; operations: PlanOp[];
};
type Offer = { operation_id: number; order_code: string; item_code: string; seq: number; name: string; from_code: string; work_center_id: number; to_code: string; hours: number; alt_hours: number;
  end_date: string; alt_end_date: string; late_days: number; alt_late_days: number };
type Preview = {
  token: string; order: string; horizon_to: string; lines: PlanLine[]; offers: Offer[]; materials: OrderGaps[];
  centers: { code: string; name: string; capacity: number; load: number; full_days: number; wait_days: number; late_orders: number }[];
};

export function ScheduleDialog({ plant, onClose, onSaved }: { plant: number | null; onClose: () => void; onSaved: () => void }) {
  const [early, setEarly] = useState(false);
  const [keep, setKeep] = useState<number[]>([]);
  const [chosen, setChosen] = useState<Offer[]>([]);
  const [p, setP] = useState<Preview | null>(null);
  const [busy, setBusy] = useState(true);
  const [err, setErr] = useState('');
  const [tick, setTick] = useState(0);
  const [more, setMore] = useState<number | null>(null);
  const [peg, setPeg] = useState<PlanLine | null>(null);
  const body = { early, keep, switches: chosen.map((c) => ({ operation_id: c.operation_id, work_center_id: c.work_center_id })), plant_id: plant };
  useEffect(() => {
    let live = true;
    setBusy(true);
    post<Preview>('/production-ops/schedule/preview', body).then((r) => { if (live) setP(r); }, (e) => { if (live) setErr(errorText(e)); }).finally(() => { if (live) setBusy(false); });
    return () => { live = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [early, keep, chosen, tick]);

  async function save() {
    setBusy(true); setErr('');
    try {
      const r = await post<{ orders: number; operations: number }>('/production-ops/schedule/save', { ...body, token: p!.token });
      toast(`Đã xếp ${r.operations} công đoạn của ${r.orders} lệnh.`);
      onSaved();
    } catch (e) {
      setErr(errorText(e)); setTick((x) => x + 1);
    }
  }
  function toggle(l: PlanLine) {
    setErr('');
    setKeep((k) => (k.includes(l.order_id) ? k.filter((x) => x !== l.order_id) : [...k, l.order_id]));
    setChosen((c) => c.filter((x) => x.order_code !== l.order_code));
  }
  const gaps = new Map(p?.materials.map((m) => [m.order_id, m.items]));
  const changed = p?.lines.filter((l) => l.changed) ?? [];
  const late = p?.lines.filter((l) => l.late_days > 0) ?? [];
  const busyCenters = p?.centers.filter((c) => c.wait_days > 0) ?? [];
  const notes = (l: PlanLine) => [l.failed && 'Không xếp được trong ba năm: kiểm giờ làm của trung tâm', l.overlap && 'Chồng công đoạn đã dời tay', l.operations.some((o) => o.running) && 'Có công đoạn đang làm',
    l.operations.some((o) => o.manual && o.fixed && !o.running) && 'Có công đoạn dời tay'].filter(Boolean).join('. ');
  return (
    <Dialog title="Xếp lịch theo giờ máy còn trống" onClose={onClose} width="min(1240px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="sp-err">{err}</div> : <span className="muted small grow">Chưa lưu gì. Bấm Lưu lịch thì các công đoạn đổi ngày như bảng trên.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        {can('voucher.edit') && <button className="btn btn-primary" disabled={busy || !p || (changed.length === 0 && chosen.length === 0)} onClick={() => void save()} data-testid="sp-save">Lưu lịch</button>}</>}>
      <div className="sp-head">
        <div className="seg" data-testid="sp-mode"><button className={early ? '' : 'on'} onClick={() => setEarly(false)}>Sát ngày phải xong</button><button className={early ? 'on' : ''} onClick={() => setEarly(true)}>Sớm nhất có thể</button></div>
        <span className="muted small">Thứ tự: {SCHEDULE_ORDERS.find((o) => o.value === p?.order)?.label.toLowerCase()}</span>
        <span className="grow" />
        {p && <span data-testid="sp-sum">{changed.length} lệnh đổi lịch, <b className={late.length ? 'text-err' : ''}>{late.length} lệnh trễ</b>{gaps.size > 0 && `, ${gaps.size} lệnh vật tư chưa về`}</span>}
      </div>
      <div className="sp-scroll" aria-busy={busy}>
        <table className="mini-table" data-testid="sp-lines">
          <thead><tr><th style={{ width: 44 }}>Xếp</th><th>Lệnh</th><th>Thành phẩm</th><th>Ưu tiên</th><th>Phải xong</th><th>Lịch cũ</th><th>Lịch mới</th><th>Trễ</th><th>Ghi chú</th></tr></thead>
          <tbody>
            {p?.lines.map((l) => (
              <Fragment key={l.line_id}>
                <tr data-testid={`sp-${l.item_code}`}>
                  <td><input type="checkbox" checked={!keep.includes(l.order_id)} onChange={() => toggle(l)} aria-label={`Xếp lệnh ${l.order_code}`} title="Bỏ chọn để giữ nguyên lịch của lệnh" /></td>
                  <td><button className="link-btn" onClick={() => setMore(more === l.line_id ? null : l.line_id)} title="Xem từng công đoạn">{l.order_code}</button></td>
                  <td>{l.item_code} {l.item_name}</td><td>{PRIORITY[l.priority]}</td><td>{dm(l.due_date)}</td>
                  <td className="muted">{span(l.old_start, l.old_end)}{l.old_late_days > 0 && `, trễ ${l.old_late_days} ngày`}</td>
                  <td>{l.changed ? <b>{span(l.start_date, l.end_date)}</b> : <span className="muted">{l.keep ? 'Giữ nguyên' : 'Không đổi'}</span>}</td>
                  <td>{l.late_days > 0 && <><span className="text-err">{l.late_days} ngày</span> · <button className="link-btn" onClick={() => setPeg(l)}>Phục vụ ai</button></>}</td>
                  <td className="small">{notes(l)}{gaps.has(l.order_id) && <button className="link-btn text-warn" onClick={() => setMore(more === l.line_id ? null : l.line_id)}><PackageX size={12} /> {gaps.get(l.order_id)!.length} vật tư chưa về</button>}</td>
                </tr>
                {more === l.line_id && <tr><td /><td colSpan={8} className="sp-more">
                  {l.operations.map((o) => <div key={o.id}>{o.seq} {o.name}, {o.work_center_code}{o.old_center_code && ` (trước ở ${o.old_center_code})`}, {h(o.hours)} giờ: {span(o.old_start, o.old_end)} → <b>{span(o.start_date, o.end_date)}</b>
                    {o.fixed ? (o.running ? ' · đang làm, giữ nguyên' : o.manual ? ' · đã dời tay, giữ nguyên' : ' · giữ nguyên') : o.wait_days > 0 ? ` · chờ máy ${o.wait_days} ngày` : ''}</div>)}
                  {gaps.has(l.order_id) && <GapList items={gaps.get(l.order_id)!} />}
                </td></tr>}
              </Fragment>))}
            {p && p.lines.length === 0 && <tr><td colSpan={9} className="muted">Không có công đoạn chưa xong. Lệnh lập cho thành phẩm đã khai quy trình mới có công đoạn để xếp.</td></tr>}
            {!p && <tr><td colSpan={9} className="muted">{busy ? 'Đang xếp…' : ''}</td></tr>}
          </tbody>
        </table>
        {(chosen.length > 0 || (p?.offers.length ?? 0) > 0) && <div data-testid="sp-offers">
          <h4>Trung tâm làm thay</h4>
          <p className="muted small">Lệnh trễ vì trung tâm chính hết giờ. Chọn chuyển thì bảng trên xếp lại theo lựa chọn đó.</p>
          {chosen.map((o) => <label key={o.operation_id} className="chk sp-offer"><input type="checkbox" checked onChange={() => setChosen((c) => c.filter((x) => x !== o))} />
            {o.order_code} {o.item_code}, {o.name}: đã chuyển từ {o.from_code} sang {o.to_code}</label>)}
          {p?.offers.filter((o) => !chosen.some((c) => c.operation_id === o.operation_id)).map((o) => <label key={o.operation_id} className="chk sp-offer" data-testid={`sp-offer-${o.item_code}`}><input type="checkbox" checked={false} onChange={() => setChosen((c) => [...c, o])} />
            {o.order_code} {o.item_code}, {o.name}: chuyển từ {o.from_code} ({h(o.hours)} giờ) sang {o.to_code} ({h(o.alt_hours)} giờ) thì xong {dm(o.alt_end_date)} thay vì {dm(o.end_date)}, {o.alt_late_days > 0 ? `còn trễ ${o.alt_late_days} ngày` : 'kịp hạn'}</label>)}
        </div>}
        {busyCenters.length > 0 && <div data-testid="sp-centers">
          <h4>Trung tâm thiếu giờ</h4>
          <table className="mini-table"><thead><tr><th>Trung tâm</th><th className="num">Lệnh trễ vì chờ</th><th className="num">Tổng ngày chờ</th><th className="num">Ngày kín giờ</th><th className="num">Giờ đã xếp / giờ có đến {dm(p!.horizon_to)}</th></tr></thead>
            <tbody>{busyCenters.map((c) => <tr key={c.code}><td><b>{c.code}</b> {c.name}</td><td className={'num' + (c.late_orders ? ' text-err' : '')}>{c.late_orders}</td><td className="num">{c.wait_days}</td><td className="num">{c.full_days}</td>
              <td className="num">{h(c.load)} / {h(c.capacity)}</td></tr>)}</tbody></table>
        </div>}
      </div>
      {peg && <PeggingDialog kind="MO" doc={peg.order_id} title={`Lệnh sản xuất ${peg.order_code}`} onClose={() => setPeg(null)} />}
    </Dialog>
  );
}
