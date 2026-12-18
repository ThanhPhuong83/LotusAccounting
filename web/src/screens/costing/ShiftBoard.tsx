import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, ChevronLeft, ChevronRight, Clock, RefreshCw } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtDateTime, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Bảng giờ, ca (289): trung tâm × giờ trong ca, các đoạn giờ của công đoạn

type Window = { code: string; start: string; end: string; breaks: { start: string; end: string }[]; overtime?: boolean };
type Slot = { operation_id: number; start: string; end: string; shift_code: string; lanes: number; work_center_id: number; seq: number; operation_name: string; order_id: number; order_code: string;
  priority: number; item_code: string; spill: boolean; running?: boolean; planned_start: string | null; planned_end: string | null };
type Overrun = { order_code: string; seq: number; operation_name: string; center_code: string; started_at: string | null };
type Data = { from: string; to: string; now: string; plan_at: string | null; replan?: 'auto' | 'manual'; pending?: { count: number; first: string | null }; overrun?: Overrun[]; centers: { id: number; code: string; name: string; units: number; windows: Window[] }[]; slots: Slot[]; no_shift_centers: number };

const t = (s: string) => new Date(s).getTime();
const hm = (s: string) => new Date(s).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' });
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
  return (
    <div data-testid="shift-board">
      <div className="toolbar">
        <button className="icon-btn" title="Lùi" aria-label="Lùi" onClick={() => setFrom(addDays(from, -days))}><ChevronLeft size={16} /></button>
        <label className="tb-field">Ngày <DateInput value={from} onChange={(v) => v && setFrom(v)} /></label>
        <button className="icon-btn" title="Tới" aria-label="Tới" onClick={() => setFrom(addDays(from, days))}><ChevronRight size={16} /></button>
        <div className="seg">{[1, 3, 7].map((n) => <button key={n} className={days === n ? 'on' : ''} onClick={() => setDays(n)}>{n} ngày</button>)}</div>
        <span className="muted small" data-testid="sf-plan-at">{d?.plan_at ? `Xếp giờ, ca lúc ${fmtDateTime(d.plan_at)} (tự xếp lại khi lưu lịch, dời công đoạn${d.replan === 'manual' ? '' : ', khi xưởng báo tiến độ'}).` : 'Chưa xếp giờ, ca.'}</span>
        <span className="grow" />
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
              <div key={c.id} className="shb-row" data-testid={`shb-${c.code}`}>
                <div className="shb-name"><b>{c.code}</b><div className="muted small">{c.name} · {c.units} máy</div></div>
                <div className="shb-track" style={{ height: rows * 30 + 6 }}>
                  {c.windows.map((w, i) => <div key={i} className={'shb-win' + (w.overtime ? ' shb-ot' : '')} data-testid={w.overtime ? `shb-ot-${c.code}` : undefined} style={{ left: `${pct(t(w.start))}%`, width: `${pct(t(w.end)) - pct(t(w.start))}%` }} title={`${w.overtime ? 'Làm thêm giờ' : `Ca ${w.code}`}: ${hm(w.start)}–${hm(w.end)}`}><span>{w.code}</span>
                    {w.breaks.map((b, j) => <div key={j} className="shb-break" style={{ left: `${((t(b.start) - t(w.start)) / (t(w.end) - t(w.start))) * 100}%`, width: `${((t(b.end) - t(b.start)) / (t(w.end) - t(w.start))) * 100}%` }} title={`Nghỉ ${hm(b.start)}–${hm(b.end)}`} />)}</div>)}
                  {placed.map(({ s, lane, span }) => (
                    <div key={`${s.operation_id}-${s.start}`} className={'shb-bar' + (s.spill ? ' shb-spill' : '') + (s.priority <= 2 ? ' shb-hot' : '') + (s.running ? ' shb-run' : '')} data-testid={`shb-bar-${s.order_code}-${s.seq}`}
                      style={{ left: `${pct(t(s.start))}%`, width: `${Math.max(0.3, pct(t(s.end)) - pct(t(s.start)))}%`, top: lane * 30 + 3, height: span * 30 - 4 }}
                      title={`${s.order_code} · ${s.item_code} · CĐ ${s.seq} ${s.operation_name}\n${s.shift_code === 'Làm thêm' ? 'Làm thêm giờ' : `Ca ${s.shift_code}`}: ${hm(s.start)}–${hm(s.end)}${s.lanes > 1 ? ` · ${s.lanes} máy` : ''}\nCả công đoạn: ${s.planned_start ? fmtDateTime(s.planned_start) : ''} – ${s.planned_end ? fmtDateTime(s.planned_end) : ''}${s.spill ? '\nKhông vừa ca của ngày đã định' : ''}${s.running ? '\nĐang chạy ở trạm' : ''}`}>
                      {s.running && <span className="shb-run-dot" aria-label="Đang chạy" />}<b>{s.item_code}</b> {s.order_code} · {s.seq}
                    </div>))}
                  {t(d.now) >= range.a && t(d.now) <= range.b && <div className="shb-now" style={{ left: `${pct(t(d.now))}%` }} />}
                </div>
              </div>);
          })}
        </div>
      )}
    </div>
  );
}
