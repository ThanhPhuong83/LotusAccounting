import { useEffect, useState } from 'react';
import { AlertTriangle, ArrowDownToLine, ArrowUpFromLine, Boxes, Hourglass, Package, RefreshCw, Warehouse } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { moduleOn } from '../../lib/session';
import { fmtDate, fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { HBars, Kpi, TableToggle, monthLabel, niceMax, roundTop, shortMoney } from './TradeDashboard';

type Dash = {
  from: string; to: string; stock_value: number; items_in_stock: number; below_min: number; value_in: number; value_out: number;
  months: { month: string; value_in: number; value_out: number }[];
  warehouses: { warehouse_id: number; code: string; name: string; value: number }[];
  items: { item_id: number; code: string; name: string; unit: string | null; qty: number; value: number }[];
  items_other: number; items_count: number;
  slow: { item_id: number; code: string; name: string; value: number; idle_days: number }[];
  slow_count: number; slow_value: number;
};

/** Hai chuỗi: nhập kho, xuất kho — màu chuỗi của hệ thống (cặp đã dùng ở Tổng quan, có bản sáng / tối riêng). */
const SERIES = [
  { key: 'value_in' as const, name: 'Nhập kho', color: 'var(--series-1)' },
  { key: 'value_out' as const, name: 'Xuất kho', color: 'var(--series-2)' },
];

/**
 * Biểu đồ kho: giá trị tồn cuối kỳ, nhập / xuất trong kỳ (không tính chuyển kho), nhập — xuất 12 tháng, tồn theo kho, mặt hàng tồn lớn nhất, hàng chậm luân chuyển
 * (≥ 90 ngày không xuất), số mặt hàng dưới tồn tối thiểu.
 */
export function InventoryDashboard() {
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [d, setD] = useState<Dash | null>(null);
  const load = () => {
    if (!from || !to) return;
    get<Dash>('/reports/inventory-dashboard', { from, to }).then(setD, (e) => toast(errorText(e), 'error'));
  };
  useEffect(load, [from, to]);
  const n = (v: unknown) => Number(v ?? 0);
  const color = 'var(--series-1)';

  return (
    <div className="page-pad overview">
      <div className="toolbar" style={{ padding: 0, marginBottom: 8 }}>
        <span className="muted small">Kỳ</span><DateInput value={from} onChange={setFrom} /><span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
        <button className="btn" onClick={load} title="Tải lại"><RefreshCw size={14} /></button>
        <span className="muted small">Giá trị tồn tại ngày cuối kỳ (theo giá xuất kho đã tính); nhập / xuất không tính chuyển kho giữa các kho.</span>
      </div>
      <div className="kpis">
        <Kpi icon={<Boxes size={18} />} label="Giá trị tồn kho" value={d ? n(d.stock_value) : undefined} unit={`VND tại ${to ? fmtDate(to) : ''}`}
          sub={d ? `${d.items_in_stock} mặt hàng còn tồn` : ''} onClick={() => drillTo('inventory/stock-summary', { from, to })} />
        <Kpi icon={<ArrowDownToLine size={18} />} label="Nhập kho trong kỳ" value={d ? n(d.value_in) : undefined} unit="VND" onClick={() => drillTo('inventory/stock-summary', { from, to })} />
        <Kpi icon={<ArrowUpFromLine size={18} />} label="Xuất kho trong kỳ" value={d ? n(d.value_out) : undefined} unit="VND" onClick={() => drillTo('inventory/stock-summary', { from, to })} />
        <Kpi icon={<Hourglass size={18} />} label="Hàng chậm luân chuyển" value={d ? n(d.slow_value) : undefined}
          unit={d ? `VND · ${d.slow_count} mặt hàng ≥ 90 ngày không xuất` : 'VND'} onClick={() => (window.location.hash = '#/inventory/slow-moving')} />
        <Kpi icon={<AlertTriangle size={18} />} label="Dưới tồn tối thiểu" value={d ? n(d.below_min) : undefined} unit={moduleOn('orders') ? 'mặt hàng — lập đơn mua theo gợi ý' : 'mặt hàng'}
          onClick={() => (window.location.hash = moduleOn('orders') ? '#/purchase/reorder' : '#/inventory/stock-summary')} />
      </div>
      <div className="ov-grid" style={{ marginTop: 10 }}>
        <div className="card"><FlowChart months={d?.months ?? []} to={to ?? isoToday()} /></div>
        <div className="card">
          <HBars title="Giá trị tồn theo kho" icon={<Warehouse size={15} />} color={color}
            rows={(d?.warehouses ?? []).map((w) => ({ key: String(w.warehouse_id), label: w.name, sub: w.code, value: n(w.value) }))} empty="Không còn hàng tồn tại cuối kỳ." />
        </div>
        <div className="card">
          <HBars title="Mặt hàng tồn giá trị lớn nhất" icon={<Package size={15} />} color={color}
            rows={(d?.items ?? []).map((i) => ({ key: String(i.item_id), label: i.name, sub: `${i.code} · ${fmtMoney(n(i.qty), 3).replace(/,000$/, '')} ${i.unit ?? ''}`, value: n(i.value) }))}
            other={d && d.items_count > 10 ? { label: `${d.items_count - 10} mặt hàng khác`, value: n(d.items_other) } : undefined} empty="Không còn hàng tồn tại cuối kỳ." />
        </div>
        <div className="card">
          <HBars title="Hàng chậm luân chuyển (≥ 90 ngày không xuất)" icon={<Hourglass size={15} />} color={color}
            rows={(d?.slow ?? []).map((i) => ({ key: String(i.item_id), label: i.name, sub: `${i.code} · ${i.idle_days} ngày`, value: n(i.value) }))}
            other={d && d.slow_count > 10 ? { label: `${d.slow_count - 10} mặt hàng khác`, value: n(d.slow_value) - (d.slow ?? []).reduce((a, x) => a + n(x.value), 0) } : undefined}
            empty="Không có hàng tồn quá 90 ngày không xuất." />
        </div>
      </div>
    </div>
  );
}

/** Cột nhóm nhập / xuất 12 tháng đến tháng cuối kỳ (đủ tháng kể cả không phát sinh); chú giải + tooltip + dạng bảng. */
function FlowChart({ months, to }: { months: Dash['months']; to: string }) {
  const [hover, setHover] = useState<{ i: number; s: number } | null>(null);
  const [table, setTable] = useState(false);
  const end = new Date(Number(to.slice(0, 4)), Number(to.slice(5, 7)) - 1, 1);
  const slots = Array.from({ length: 12 }, (_, k) => {
    const dt = new Date(end.getFullYear(), end.getMonth() - 11 + k, 1);
    const key = `${dt.getFullYear()}-${String(dt.getMonth() + 1).padStart(2, '0')}`;
    const m = months.find((x) => x.month === key);
    return { month: key, value_in: Number(m?.value_in ?? 0), value_out: Number(m?.value_out ?? 0) };
  });
  const nice = niceMax(Math.max(1, ...slots.flatMap((s) => [s.value_in, s.value_out])));
  const W = 600, H = 230, L = 60, B = 26, T = 12;
  const plotH = H - B - T;
  const slot = (W - L) / slots.length;
  const barW = Math.min(14, slot / 3.2);
  const yOf = (v: number) => T + plotH - (Math.max(0, v) / nice) * plotH;
  return (
    <>
      <div className="card-title">
        <span>Nhập — xuất kho 12 tháng đến {monthLabel(slots[11].month)}</span>
        <span className="legend">
          {SERIES.map((s) => <span key={s.key}><i style={{ background: s.color }} />{s.name}</span>)}
          <TableToggle table={table} setTable={setTable} />
        </span>
      </div>
      {slots.every((s) => s.value_in === 0 && s.value_out === 0) ? (
        <div className="chart-empty">Chưa có nhập, xuất kho trong 12 tháng này.</div>
      ) : table ? (
        <table className="mini-table">
          <thead><tr><th>Tháng</th>{SERIES.map((s) => <th key={s.key} className="num">{s.name}</th>)}</tr></thead>
          <tbody>{slots.map((s) => <tr key={s.month}><td>{monthLabel(s.month)}</td><td className="num">{fmtMoney(s.value_in)}</td><td className="num">{fmtMoney(s.value_out)}</td></tr>)}</tbody>
        </table>
      ) : (
        <div className="chart-wrap">
          <svg viewBox={`0 0 ${W} ${H}`} className="chart" role="img" aria-label="Biểu đồ nhập, xuất kho theo tháng">
            {[0, 0.25, 0.5, 0.75, 1].map((f) => {
              const y = T + plotH * (1 - f);
              return <g key={f}><line x1={L} x2={W} y1={y} y2={y} className="grid-line" /><text x={L - 8} y={y + 4} textAnchor="end" className="axis-text">{shortMoney(nice * f)}</text></g>;
            })}
            {slots.map((s, i) => {
              const cx = L + slot * i + slot / 2;
              return (
                <g key={s.month}>
                  {SERIES.map((ser, k) => {
                    const v = s[ser.key];
                    const h = Math.max(v > 0 ? 2 : 0, (Math.max(0, v) / nice) * plotH);
                    const x = cx - barW - 1 + k * (barW + 2);
                    return (
                      <g key={ser.key}>
                        <path d={roundTop(x, T + plotH - h, barW, h, Math.min(4, h))} style={{ fill: ser.color }} opacity={hover && (hover.i !== i || hover.s !== k) ? 0.45 : 1} />
                        <rect x={x - 1} y={T} width={barW + 2} height={plotH} fill="transparent" onMouseEnter={() => setHover({ i, s: k })} onMouseLeave={() => setHover(null)} />
                      </g>
                    );
                  })}
                  <text x={cx} y={H - 8} textAnchor="middle" className="axis-text">{monthLabel(s.month)}</text>
                </g>
              );
            })}
          </svg>
          {hover && (
            <div className="chart-tip" style={{ left: `${((L + slot * hover.i + slot / 2) / W) * 100}%`, top: `${(yOf(slots[hover.i][SERIES[hover.s].key]) / H) * 100}%` }}>
              <b>{monthLabel(slots[hover.i].month)}</b>
              {SERIES.map((s) => <div key={s.key}><i style={{ background: s.color }} />{s.name}: {fmtMoney(slots[hover.i][s.key])}</div>)}
            </div>
          )}
        </div>
      )}
    </>
  );
}
