import { pageZoom } from '../../lib/theme';
import { useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, ChevronLeft, ChevronRight, Clock, Pin, RefreshCw } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Bảng giờ, ca (289): trung tâm × giờ trong ca, các đoạn giờ của công đoạn

type Window = { code: string; start: string; end: string; breaks: { start: string; end: string }[]; overtime?: boolean; lanes?: number | null };
type Slot = { operation_id: number; start: string; end: string; shift_code: string; lanes: number; work_center_id: number; seq: number; operation_name: string; order_id: number; order_code: string;
  priority: number; item_code: string; spill: boolean; running?: boolean; planned_start: string | null; planned_end: string | null; pin_at?: string | null; pin_overlap?: boolean;
  /** Chuẩn bị theo thứ tự (301): nhóm của công đoạn, nhóm việc liền trước trên máy, giờ chuẩn bị đã dùng khi xếp / của quy trình. */
  setup_group?: string | null; setup_from?: string | null; setup_hours?: number | null; routing_setup_hours?: number };
const sh = (v: number) => Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 3 });
/** Dòng chuẩn bị của công đoạn có nhóm chuẩn bị. */
const setupText = (s: Slot) => !s.setup_group ? '' : s.setup_hours == null ? `Nhóm chuẩn bị ${s.setup_group}`
  : `Chuẩn bị ${sh(s.setup_hours)} giờ (${s.setup_from ? (s.setup_from === s.setup_group ? `cùng nhóm ${s.setup_group} với việc trước` : `đổi ${s.setup_from} → ${s.setup_group}`) : `nhóm ${s.setup_group}, chưa biết máy đang ở nhóm nào`}; quy trình ${sh(s.routing_setup_hours ?? 0)} giờ)`;
type Center = { id: number; code: string; name: string; units: number; setup_sequence?: boolean; windows: Window[] };
type PinResult = { start: string | null; end: string | null; notes: string[]; chain?: { operation_id: number; seq: number; name: string; start: string | null; end: string | null }[] };
type Overrun = { order_code: string; seq: number; operation_name: string; center_code: string; started_at: string | null };
type Data = { from: string; to: string; now: string; plan_at: string | null; replan?: 'auto' | 'manual'; pending?: { count: number; first: string | null }; overrun?: Overrun[]; centers: Center[]; slots: Slot[]; no_shift_centers: number };

/** Cách thả (299): chèn — ghim giữ chỗ, việc khác dời ra sau; chỉ giờ trống — vào khoảng trống đầu tiên đủ cho cả công đoạn, việc khác giữ nguyên; cho chồng — đúng giờ thả, chạy chồng. */
type DropMode = 'insert' | 'gap' | 'overlap';
const MODES: { v: DropMode; label: string; hint: string }[] = [
  { v: 'insert', label: 'Chèn', hint: 'Đúng giờ thả (giờ đã có việc đang chạy / ghim khác thì lấy giờ trống kế tiếp), các việc khác của máy dời ra sau' },
  { v: 'gap', label: 'Chỉ giờ trống', hint: 'Vào khoảng trống đầu tiên từ giờ thả đủ cho cả công đoạn, các việc khác giữ nguyên' },
  { v: 'overlap', label: 'Cho chồng', hint: 'Đúng giờ thả dù máy đã có việc — chạy chồng, các việc khác không dời' },
];
const MODE_KEY = 'erp.shiftDropMode';
const savedMode = (): DropMode => { const v = localStorage.getItem(MODE_KEY); return v === 'gap' || v === 'overlap' ? v : 'insert'; };
/** Kéo cả các công đoạn sau của chuỗi (300): công đoạn sau ghim nối tiếp lúc công đoạn trước xong. */
const CHAIN_KEY = 'erp.shiftDropChain';
const t = (s: string) => new Date(s).getTime();
const hm = (s: string) => new Date(s).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' });
const SNAP = 15 * 60000;
/** Giờ Việt Nam dạng 2026-12-19T14:15:00 (máy chủ hiểu là giờ Việt Nam). */
const local = (ms: number) => { const d = new Date(ms); const p = (n: number) => String(n).padStart(2, '0'); return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}:00`; };
const dm = (ms: number) => { const d = new Date(ms); return `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}`; };
const addDays = (s: string, n: number) => { const d = new Date(`${s.slice(0, 10)}T00:00:00`); d.setDate(d.getDate() + n); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };

/** Xếp các đoạn vào làn (máy) sao cho không chồng nhau; số làn tối thiểu là số máy của trung tâm. */
function lanes(slots: Slot[], units: number) {
  const ends: number[] = Array.from({ length: Math.max(1, units) }, () => -Infinity);
  return slots.slice().sort((a, b) => t(a.start) - t(b.start)).map((s) => {
    const need = Math.max(1, s.lanes);
    let k = ends.findIndex((_, i) => ends.slice(i, i + need).length === need && ends.slice(i, i + need).every((x) => x <= t(s.start) + 1000));
    if (k < 0) { k = ends.length; for (let i = 0; i < need; i++) ends.push(-Infinity); }
    for (let i = k; i < k + need; i++) ends[i] = t(s.end);
    return { s, lane: k, span: need };
  });
}

export function ShiftBoard({ plant }: { plant: number | null }) {
  const [from, setFrom] = useState(isoToday());
  const [days, setDays] = useState(1);
  const [d, setD] = useState<Data | null>(null);
  const [busy, setBusy] = useState(false);
  const [open, setOpen] = useState<Slot | null>(null);
  const [mode, setModeState] = useState<DropMode>(savedMode);
  const setMode = (m: DropMode) => { setModeState(m); localStorage.setItem(MODE_KEY, m); };
  const [chain, setChainState] = useState(() => localStorage.getItem(CHAIN_KEY) === '1');
  const setChain = (v: boolean) => { setChainState(v); localStorage.setItem(CHAIN_KEY, v ? '1' : '0'); };
  // Kéo thả (293): đoạn đang kéo, vị trí bắt đầu, độ dời, trung tâm dưới con trỏ, giờ bắt đầu mới của công đoạn.
  const [drag, setDrag] = useState<{ s: Slot; x0: number; y0: number; dx: number; dy: number; w: number; center: number; at: number; moved: boolean; cx: number; cy: number } | null>(null);
  const dragRef = useRef(drag);
  dragRef.current = drag;
  const canEdit = can('voucher.edit');
  const load = () => get<Data>('/production-ops/board/shifts', { from, days, plantId: plant ?? undefined }).then(setD, (e) => toast(errorText(e), 'error'));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [from, days, plant]);
  async function rebuild() {
    setBusy(true);
    try { const r = await post<{ placed: number; spilled: number }>('/production-ops/schedule/shifts', {}); toast(`Đã xếp giờ, ca: ${r.placed} công đoạn${r.spilled ? `, ${r.spilled} không vừa ca` : ''}`); await load(); }
    catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  const range = useMemo(() => {
    const ws = d?.centers.flatMap((c) => c.windows) ?? [];
    if (ws.length === 0) return null;
    const a = Math.min(...ws.map((w) => t(w.start))), b = Math.max(...ws.map((w) => t(w.end)));
    return { a, b, len: Math.max(1, b - a) };
  }, [d]);
  const pct = (x: number) => (range ? ((x - range.a) / range.len) * 100 : 0);
  const ticks = useMemo(() => {
    if (!range) return [];
    const r: number[] = []; const step = (range.len > 2 * 86400000 ? 6 : range.len > 86400000 ? 3 : 1) * 3600000;
    for (let x = Math.ceil(range.a / step) * step; x <= range.b; x += step) r.push(x);
    return r;
  }, [range]);
  const spilled = (d?.slots ?? []).filter((s) => s.spill);
  const centerOf = (id: number) => d?.centers.find((c) => c.id === id);
  async function pin(s: Slot, at: number, center: number, how: DropMode = mode, all: boolean = chain) {
    setBusy(true);
    try {
      const r = await put<PinResult>(`/production-ops/${s.operation_id}/pin`, { start: local(at), work_center_id: center !== s.work_center_id ? center : null, mode: how, chain: all });
      const head = `Đã ghim${how === 'overlap' ? ' cho chồng' : how === 'gap' ? ' vào giờ trống' : ''} ${s.order_code} CĐ ${s.seq}${center !== s.work_center_id ? ` sang ${centerOf(center)?.code ?? ''}` : ''}: ${r.start ? `${hm(r.start)} ${dm(t(r.start))}` : ''} – ${r.end ? `${hm(r.end)} ${dm(t(r.end))}` : ''}.`;
      const tail = r.chain?.length ? ` Cả chuỗi: ${r.chain.map((c) => `CĐ ${c.seq} ${c.start ? hm(c.start) : ''}–${c.end ? `${hm(c.end)} ${dm(t(c.end))}` : ''}`).join(', ')}.` : '';
      toast(`${head}${tail}${r.notes.length ? ` ${r.notes.join(' ')}` : ''}`, r.notes.length ? 'warn' : undefined);
      setOpen(null);
      await load();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  async function unpin(s: Slot, all: boolean) {
    setBusy(true);
    try {
      const r = await del<{ cleared: number }>(`/production-ops/${s.operation_id}/pin${all ? '?chain=true' : ''}`);
      toast(`Đã bỏ ghim ${s.order_code} CĐ ${s.seq}${all && r && r.cleared > 1 ? ` và ${r.cleared - 1} công đoạn sau` : ''}, giờ xếp tự động lại.`); setOpen(null); await load();
    }
    catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  const draggable = (s: Slot) => canEdit && !s.running && !busy;
  function onDown(e: React.PointerEvent<HTMLDivElement>, s: Slot) {
    if (e.button !== 0 || !draggable(s)) return;
    const track = e.currentTarget.parentElement!.getBoundingClientRect();
    e.currentTarget.setPointerCapture(e.pointerId);
    setDrag({ s, x0: e.clientX, y0: e.clientY, dx: 0, dy: 0, w: track.width, center: s.work_center_id, at: t(s.planned_start ?? s.start), moved: false, cx: e.clientX, cy: e.clientY });
  }
  function onMove(e: React.PointerEvent<HTMLDivElement>) {
    const g = dragRef.current;
    if (!g || !range) return;
    const dx = e.clientX - g.x0, dy = e.clientY - g.y0;
    const moved = g.moved || Math.abs(dx) > 4 || Math.abs(dy) > 4;
    const base = t(g.s.planned_start ?? g.s.start);
    const at = Math.round((base + (dx / g.w) * range.len) / SNAP) * SNAP;
    // Thanh đang kéo nằm ngay dưới con trỏ: bỏ qua nó để biết hàng trung tâm bên dưới.
    const self = e.currentTarget;
    const row = document.elementsFromPoint(e.clientX, e.clientY).find((el) => !self.contains(el))?.closest('[data-center]') as HTMLElement | null;
    setDrag({ ...g, dx, dy, moved, at, center: row ? Number(row.dataset.center) : g.center, cx: e.clientX, cy: e.clientY });
  }
  function onUp(e: React.PointerEvent<HTMLDivElement>) {
    const g = dragRef.current;
    setDrag(null);
    if (!g) return;
    e.currentTarget.releasePointerCapture?.(e.pointerId);
    if (!g.moved) { setOpen(g.s); return; }
    if (g.at === t(g.s.planned_start ?? g.s.start) && g.center === g.s.work_center_id) return;
    void pin(g.s, g.at, g.center);
  }
  return (
    <div data-testid="shift-board">
      <div className="toolbar">
        <button className="icon-btn" title="Lùi" aria-label="Lùi" onClick={() => setFrom(addDays(from, -days))}><ChevronLeft size={16} /></button>
        <label className="tb-field">Ngày <DateInput value={from} onChange={(v) => v && setFrom(v)} /></label>
        <button className="icon-btn" title="Tới" aria-label="Tới" onClick={() => setFrom(addDays(from, days))}><ChevronRight size={16} /></button>
        <div className="seg">{[1, 3, 7].map((n) => <button key={n} className={days === n ? 'on' : ''} onClick={() => setDays(n)}>{n} ngày</button>)}</div>
        <span className="muted small" data-testid="sf-plan-at">{d?.plan_at ? `Xếp giờ, ca lúc ${fmtDateTime(d.plan_at)} (tự xếp lại khi lưu lịch, dời công đoạn${d.replan === 'manual' ? '' : ', khi xưởng báo tiến độ'}).` : 'Chưa xếp giờ, ca.'}</span>
        <span className="grow" />
        {canEdit && <div className="seg" data-testid="shb-mode" title="Cách đặt công đoạn khi kéo thả">
          <span className="muted small" style={{ alignSelf: 'center', padding: '0 6px' }}>Khi thả</span>
          {MODES.map((m) => <button key={m.v} className={mode === m.v ? 'on' : ''} title={m.hint} onClick={() => setMode(m.v)} data-testid={`shb-mode-${m.v}`}>{m.label}</button>)}</div>}
        {canEdit && <label className="fld-check small" title="Thả một công đoạn thì các công đoạn sau của lệnh ghim nối tiếp lúc công đoạn trước xong (cùng cách thả)">
          <input type="checkbox" checked={chain} onChange={(e) => setChain(e.target.checked)} data-testid="shb-chain" /> Kéo cả công đoạn sau</label>}
        {canEdit && <button className="btn btn-primary" disabled={busy} onClick={() => void rebuild()} data-testid="sf-rebuild"><Clock size={14} /> Xếp giờ, ca</button>}
        <button className="icon-btn" onClick={() => void load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      {d && d.no_shift_centers > 0 && <div className="sb-legend"><span className="text-warn"><AlertTriangle size={12} /> {d.no_shift_centers} trung tâm có lịch nhưng chưa gán ca (Điều hành xưởng, thẻ Ca làm việc) — công đoạn ở đó chỉ có lịch ngày.</span></div>}
      {d?.pending && d.pending.count > 0 && <div className="sb-legend" data-testid="sf-pending"><span className="text-warn"><AlertTriangle size={12} /> {d.pending.count} thay đổi từ xưởng (trạm, báo cáo công đoạn) từ {d.pending.first ? fmtDateTime(d.pending.first) : ''} chưa xếp lại{d.replan === 'manual' ? ' — bấm Xếp giờ, ca.' : ' — phần mềm sẽ tự xếp lại trong ít phút.'}</span></div>}
      {d?.overrun && d.overrun.length > 0 && <div className="sb-legend" data-testid="sf-overrun"><span className="text-warn"><AlertTriangle size={12} /> Đang chạy quá giờ dự kiến (trạm chưa báo xong): {d.overrun.map((o) => `${o.order_code} CĐ ${o.seq} ${o.operation_name} (${o.center_code})`).join(', ')}</span></div>}
      {spilled.length > 0 && <div className="sb-legend" data-testid="sf-spill"><span className="text-warn"><AlertTriangle size={12} /> Không vừa ca của ngày đã định (dồn sang ngày sau): {[...new Set(spilled.map((s) => `${s.order_code} CĐ ${s.seq}`))].join(', ')}</span></div>}
      {!d ? null : d.centers.length === 0 ? <div className="chart-empty">Chưa trung tâm nào được gán ca. Khai ca ở Điều hành xưởng, thẻ Ca làm việc, chọn trung tâm áp dụng.</div> : !range ? <div className="chart-empty">Các trung tâm không làm việc trong {days === 1 ? 'ngày này' : 'những ngày này'}.</div> : (
        <div className="shb">
          <div className="shb-row shb-head"><div className="shb-name" /><div className="shb-track">
            {ticks.map((x) => <span key={x} className="shb-tick" style={{ left: `${pct(x)}%` }}>{days > 1 ? `${new Date(x).toLocaleDateString('vi-VN', { day: '2-digit', month: '2-digit' })} ` : ''}{new Date(x).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' })}</span>)}
          </div></div>
          {d.centers.map((c) => {
            const placed = lanes(d.slots.filter((s) => s.work_center_id === c.id), c.units);
            const rows = Math.max(c.units, ...placed.map((p) => p.lane + p.span));
            return (
              <div key={c.id} className={'shb-row' + (drag?.moved && drag.center === c.id ? ' shb-drop' : '')} data-testid={`shb-${c.code}`} data-center={c.id}>
                <div className="shb-name"><b>{c.code}</b><div className="muted small">{c.name} · {c.units} máy</div>{c.setup_sequence && <span className="tag shb-seq" data-testid={`shb-seq-${c.code}`} title="Tự gom việc cùng nhóm chuẩn bị trong ngày (thẻ Chuẩn bị theo thứ tự)">gom nhóm</span>}</div>
                <div className="shb-track" style={{ height: rows * 30 + 6 }}>
                  {c.windows.map((w, i) => <div key={i} className={'shb-win' + (w.overtime ? ' shb-ot' : '')} data-testid={w.overtime ? `shb-ot-${c.code}` : undefined} style={{ left: `${pct(t(w.start))}%`, width: `${pct(t(w.end)) - pct(t(w.start))}%`, ...(w.lanes && w.lanes < rows ? { bottom: 'auto', height: w.lanes * 30 + 3 } : {}) }} title={`${w.overtime ? 'Làm thêm giờ' : `Ca ${w.code}`}: ${hm(w.start)}–${hm(w.end)}${w.lanes ? ` · ${w.lanes} / ${c.units} máy` : ''}`}><span>{w.code}{w.lanes ? ` (${w.lanes} máy)` : ''}</span>
                    {w.breaks.map((b, j) => <div key={j} className="shb-break" style={{ left: `${((t(b.start) - t(w.start)) / (t(w.end) - t(w.start))) * 100}%`, width: `${((t(b.end) - t(b.start)) / (t(w.end) - t(w.start))) * 100}%` }} title={`Nghỉ ${hm(b.start)}–${hm(b.end)}`} />)}</div>)}
                  {placed.map(({ s, lane, span }) => {
                    const dragging = drag?.moved && drag.s.operation_id === s.operation_id;
                    return (
                    <div key={`${s.operation_id}-${s.start}`} className={'shb-bar' + (s.spill ? ' shb-spill' : '') + (s.priority <= 2 ? ' shb-hot' : '') + (s.running ? ' shb-run' : '') + (s.pin_at ? ' shb-pin' : '') + (s.pin_at && s.pin_overlap ? ' shb-overlap' : '')
                      + (draggable(s) ? ' shb-drag' : '') + (dragging ? ' shb-dragging' : '')} data-testid={`shb-bar-${s.order_code}-${s.seq}`}
                      tabIndex={0} role="button" onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); setOpen(s); } }}
                      onPointerDown={(e) => onDown(e, s)} onPointerMove={onMove} onPointerUp={onUp} onPointerCancel={() => setDrag(null)}
                      style={{ left: `${pct(t(s.start))}%`, width: `${Math.max(0.3, pct(t(s.end)) - pct(t(s.start)))}%`, top: lane * 30 + 3, height: span * 30 - 4,
                        transform: dragging && drag ? `translate(${drag.dx / pageZoom()}px, ${drag.dy / pageZoom()}px)` : undefined }}
                      title={`${s.order_code} · ${s.item_code} · CĐ ${s.seq} ${s.operation_name}\n${s.shift_code === 'Làm thêm' ? 'Làm thêm giờ' : `Ca ${s.shift_code}`}: ${hm(s.start)}–${hm(s.end)}${s.lanes > 1 ? ` · ${s.lanes} máy` : ''}\nCả công đoạn: ${s.planned_start ? fmtDateTime(s.planned_start) : ''} – ${s.planned_end ? fmtDateTime(s.planned_end) : ''}${setupText(s) ? `\n${setupText(s)}` : ''}${s.spill ? '\nKhông vừa ca của ngày đã định' : ''}${s.pin_at ? `\nĐã ghim giờ bắt đầu ${fmtDateTime(s.pin_at)}${s.pin_overlap ? ' (cho chồng)' : ''}` : ''}${s.running ? '\nĐang chạy ở trạm (không kéo được)' : canEdit ? '\nKéo để dời giờ / sang trung tâm làm thay, bấm để ghim giờ' : ''}`}>
                      {s.running && <span className="shb-run-dot" aria-label="Đang chạy" />}{s.pin_at && <Pin size={10} className="shb-pin-ico" aria-label="Đã ghim" />}<b>{s.item_code}</b> {s.order_code} · {s.seq}{s.setup_group && <span className="shb-sg" data-testid={`shb-sg-${s.order_code}-${s.seq}`}> · {s.setup_group}</span>}
                    </div>); })}
                  {t(d.now) >= range.a && t(d.now) <= range.b && <div className="shb-now" style={{ left: `${pct(t(d.now))}%` }} />}
                </div>
              </div>);
          })}
        </div>
      )}
      {drag?.moved && <div className="shb-ghost" style={{ left: drag.cx + 14, top: drag.cy + 14 }} data-testid="shb-ghost">
        {drag.s.order_code} CĐ {drag.s.seq} → {centerOf(drag.center)?.code ?? ''} {new Date(drag.at).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' })} {dm(drag.at)} · {MODES.find((m) => m.v === mode)?.label}{chain ? ' · cả công đoạn sau' : ''}
      </div>}
      {open && <PinDialog s={open} centers={d?.centers ?? []} canEdit={canEdit} busy={busy} mode={open.pin_at && open.pin_overlap ? 'overlap' : mode} chain={chain} onClose={() => setOpen(null)}
        onPin={(at, c, m, all) => void pin(open, at, c, m, all)} onUnpin={(all) => void unpin(open, all)} />}
    </div>
  );
}

/** Ghim giờ bắt đầu bằng bàn phím (thay cho kéo thả) / bỏ ghim. */
function PinDialog({ s, centers, canEdit, busy, mode, chain, onClose, onPin, onUnpin }: { s: Slot; centers: Center[]; canEdit: boolean; busy: boolean; mode: DropMode; chain: boolean;
  onClose: () => void; onPin: (at: number, center: number, mode: DropMode, chain: boolean) => void; onUnpin: (chain: boolean) => void }) {
  const [how, setHow] = useState<DropMode>(mode);
  const [all, setAll] = useState(chain);
  const st = local(t(s.pin_at ?? s.planned_start ?? s.start));
  const [day, setDay] = useState<string | null>(st.slice(0, 10));
  const [time, setTime] = useState(st.slice(11, 16));
  const [center, setCenter] = useState(s.work_center_id);
  const at = day && /^\d{2}:\d{2}$/.test(time) ? new Date(`${day}T${time}:00`).getTime() : NaN;
  return (
    <Dialog title={`${s.order_code} · ${s.item_code} · CĐ ${s.seq} ${s.operation_name}`} onClose={onClose} width={520}
      footer={<>{canEdit && (s.pin_at || all) && !s.running && <button className="btn" disabled={busy} onClick={() => onUnpin(all)} data-testid="pin-clear">{all ? 'Bỏ ghim cả chuỗi' : 'Bỏ ghim'}</button>}<span className="grow" />
        <button className="btn" onClick={onClose}>Đóng</button>
        {canEdit && !s.running && <button className="btn btn-primary" disabled={busy || Number.isNaN(at)} onClick={() => onPin(at, center, how, all)} data-testid="pin-save"><Pin size={14} /> Ghim giờ</button>}</>}>
      <p className="small" style={{ marginTop: 0 }}>Đang xếp: {s.planned_start ? fmtDateTime(s.planned_start) : '—'} – {s.planned_end ? fmtDateTime(s.planned_end) : '—'}
        {s.pin_at && <> · <b>đã ghim {fmtDateTime(s.pin_at)}{s.pin_overlap ? ' (cho chồng)' : ''}</b></>}{s.running && <> · <b>đang chạy ở trạm</b></>}</p>
      {setupText(s) && <p className="small muted" style={{ marginTop: 0 }} data-testid="pin-setup">{setupText(s)}</p>}
      {canEdit && !s.running && <div className="form-grid">
        <label className="fld"><span>Ngày bắt đầu</span><DateInput value={day} onChange={setDay} /></label>
        <label className="fld"><span>Giờ bắt đầu</span><input className="inp" type="time" step={900} value={time} onChange={(e) => setTime(e.target.value)} data-testid="pin-time" /></label>
        <label className="fld"><span>Trung tâm</span><select className="inp" value={center} onChange={(e) => setCenter(Number(e.target.value))} data-testid="pin-center">
          {centers.map((c) => <option key={c.id} value={c.id}>{c.code} — {c.name}</option>)}</select></label>
        <label className="fld"><span>Cách đặt</span><select className="inp" value={how} onChange={(e) => setHow(e.target.value as DropMode)} data-testid="pin-mode">
          {MODES.map((m) => <option key={m.v} value={m.v} title={m.hint}>{m.label}</option>)}</select></label>
        <label className="fld-check" style={{ alignSelf: 'end' }}><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} data-testid="pin-chain" /> Cả các công đoạn sau của lệnh</label>
      </div>}
      <p className="muted small">Ghim: công đoạn chạy liền từ giờ này theo ca. {MODES.find((m) => m.v === how)?.label}: {MODES.find((m) => m.v === how)?.hint}.{all ? ' Các công đoạn sau của lệnh ghim nối tiếp lúc công đoạn trước xong, cùng cách đặt; bỏ ghim thì bỏ cả các công đoạn sau.' : ''} Xếp giờ, ca lại vẫn giữ ghim. Sang trung tâm khác phải là trung tâm làm thay đã khai. Dời ngày ở bảng lịch, lập lại lịch hay sửa công đoạn của lệnh thì bỏ ghim.</p>
    </Dialog>
  );
}
