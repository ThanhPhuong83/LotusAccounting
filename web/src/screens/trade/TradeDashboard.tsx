import { useEffect, useState } from 'react';
import { AlarmClock, BarChart3, FileClock, Package, RefreshCw, ShoppingCart, Table2, TrendingUp, Truck, Wallet } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday, isoYearStart } from '../../lib/format';

type Dash = {
  from: string; to: string;
  kpi: { net: number; cost: number; invoices: number; partners: number };
  balance: number; overdue: number; pending_invoices: number; pending_net: number;
  months: { month: string; net: number; cost: number }[];
  partners: { partner_id: number | null; code: string | null; name: string; net: number; cost: number; invoices: number }[];
  partners_other: number; partners_count: number;
  items: { item_id: number; code: string; name: string; unit: string | null; qty: number; net: number; cost: number }[];
  items_other: number; items_count: number;
  aging: { label: string; amount: number }[];
};


export const PurchaseDashboard = () => <TradeDashboard side="purchase" />;
export const SalesDashboard = () => <TradeDashboard side="sale" />;

/** Tỷ suất lãi gộp (%) trên doanh thu. */
const margin = (net: number, cost: number) => (net ? `${(((net - cost) / net) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%` : '—');

/**
 * Biểu đồ mua hàng / bán hàng: giá trị 12 tháng, đối tượng / mặt hàng nhiều nhất trong kỳ, công nợ theo tuổi nợ cuối kỳ.
 * Mua: tiền hàng chưa thuế hoá đơn mua đã ghi sổ trừ trả lại. Bán: doanh thu thuần (trừ trả lại, giảm giá), giá vốn, lãi gộp.
 */
function TradeDashboard({ side }: { side: 'sale' | 'purchase' }) {
  const sale = side === 'sale';
  // Một chuỗi (doanh thu / giá trị mua) — màu chuỗi của hệ thống, có bản sáng / tối riêng.
  const color = sale ? 'var(--series-1)' : 'var(--series-2)';
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [d, setD] = useState<Dash | null>(null);
  const load = () => {
    if (!from || !to) return;
    get<Dash>(sale ? '/reports/sales-dashboard' : '/reports/purchase-dashboard', { from, to }).then(setD, (e) => toast(errorText(e), 'error'));
  };
  useEffect(load, [from, to]);
  const n = (v: unknown) => Number(v ?? 0);
  const what = sale ? 'Doanh thu' : 'Giá trị mua';
  const who = sale ? 'khách hàng' : 'nhà cung cấp';

  return (
    <div className="page-pad overview">
      <div className="toolbar" style={{ padding: 0, marginBottom: 8 }}>
        <span className="muted small">Kỳ</span><DateInput value={from} onChange={setFrom} /><span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
        <button className="btn" onClick={load} title="Tải lại"><RefreshCw size={14} /></button>
        <span className="muted small">{sale
          ? 'Doanh thu thuần: tiền hàng chưa thuế của hoá đơn bán đã ghi sổ, trừ hàng bán bị trả lại và giảm giá hàng bán; lãi gộp = doanh thu thuần − giá vốn. Công nợ phải thu (131) tính tại ngày cuối kỳ.'
          : 'Giá trị mua: tiền hàng chưa thuế của hoá đơn mua đã ghi sổ, trừ trả lại hàng mua và giảm giá hàng mua. Công nợ phải trả (331) tính tại ngày cuối kỳ.'}</span>
      </div>
      <div className="kpis">
        <Kpi icon={<ShoppingCart size={18} />} label={`${sale ? 'Doanh thu thuần' : 'Giá trị mua'} trong kỳ`} value={d ? n(d.kpi.net) : undefined} unit="VND"
          sub={d ? `${d.kpi.invoices} hoá đơn · ${d.kpi.partners} ${who}` : ''} onClick={() => drillTo(sale ? 'sales/register' : 'purchase/register', { from, to })} />
        {sale && <Kpi icon={<TrendingUp size={18} />} label="Lãi gộp" value={d ? n(d.kpi.net) - n(d.kpi.cost) : undefined} unit="VND"
          sub={d ? `tỷ suất ${margin(n(d.kpi.net), n(d.kpi.cost))} · giá vốn ${fmtMoney(n(d.kpi.cost))}` : ''} onClick={() => drillTo('sales/register', { from, to })} />}
        <Kpi icon={<Wallet size={18} />} label={sale ? 'Phải thu khách hàng (131)' : 'Phải trả người bán (331)'} value={d ? n(d.balance) : undefined}
          unit={`VND tại ${to ? fmtDate(to) : ''}`} onClick={() => (window.location.hash = sale ? '#/ar/balances' : '#/ap/balances')} />
        <Kpi icon={<AlarmClock size={18} />} label={sale ? 'Phải thu quá hạn' : 'Phải trả quá hạn'} value={d ? n(d.overdue) : undefined} unit="VND"
          onClick={() => (window.location.hash = sale ? '#/ar/aging' : '#/ap/aging')} />
        {!sale && <Kpi icon={<FileClock size={18} />} label="Hàng về chưa có hoá đơn" value={d ? n(d.pending_net) : undefined}
          unit={d ? `VND · ${d.pending_invoices} hoá đơn mua chờ` : 'VND'} onClick={() => (window.location.hash = '#/purchase/invoice-receipts')} />}
      </div>
      <div className="ov-grid" style={{ marginTop: 10 }}>
        <div className="card">
          <MonthChart months={d?.months ?? []} to={to ?? isoToday()} label={what} gross={sale} color={color} />
        </div>
        <div className="card">
          <HBars title={`Công nợ ${sale ? 'phải thu' : 'phải trả'} theo tuổi nợ`} icon={<AlarmClock size={15} />}
            rows={(d?.aging ?? []).map((a) => ({ key: a.label, label: a.label, value: n(a.amount) }))}
            color={color} empty={`Không còn công nợ ${sale ? 'phải thu' : 'phải trả'} tại cuối kỳ.`} />
        </div>
        <div className="card">
          <HBars title={sale ? 'Khách hàng mua nhiều nhất' : 'Nhà cung cấp mua nhiều nhất'} icon={<Truck size={15} />}
            rows={(d?.partners ?? []).map((s) => ({ key: String(s.partner_id), label: s.name,
              sub: `${s.code ?? ''} · ${s.invoices} HĐ${sale ? ` · lãi ${margin(n(s.net), n(s.cost))}` : ''}`, value: n(s.net) }))}
            other={d && d.partners_count > 10 ? { label: `${d.partners_count - 10} ${who} khác`, value: n(d.partners_other) } : undefined}
            color={color} empty={`Chưa có hoá đơn ${sale ? 'bán' : 'mua'} ghi sổ trong kỳ.`} />
        </div>
        <div className="card">
          <HBars title={sale ? 'Mặt hàng bán nhiều nhất' : 'Mặt hàng mua nhiều nhất'} icon={<Package size={15} />}
            rows={(d?.items ?? []).map((i) => ({ key: String(i.item_id), label: i.name,
              sub: `${i.code} · ${fmtMoney(n(i.qty), 2).replace(/,00$/, '')} ${i.unit ?? ''}${sale ? ` · lãi ${margin(n(i.net), n(i.cost))}` : ''}`, value: n(i.net) }))}
            other={d && d.items_count > 10 ? { label: `${d.items_count - 10} mặt hàng khác`, value: n(d.items_other) } : undefined}
            color={color} empty={`Chưa có hoá đơn ${sale ? 'bán' : 'mua'} ghi sổ trong kỳ.`} />
        </div>
      </div>
    </div>
  );
}

export function Kpi({ icon, label, value, unit, sub, onClick }: { icon: React.ReactNode; label: string; value: number | undefined; unit: string; sub?: string; onClick: () => void }) {
  return (
    <button className="kpi" onClick={onClick} title="Xem chi tiết">
      <div className="kpi-label">{icon} {label}</div>
      <div className="kpi-value">{value === undefined ? '…' : fmtMoney(value)}</div>
      <div className="kpi-unit">{unit}{sub ? ` · ${sub}` : ''}</div>
    </button>
  );
}

export function TableToggle({ table, setTable }: { table: boolean; setTable: (v: boolean) => void }) {
  return (
    <button className="icon-btn" onClick={() => setTable(!table)} title={table ? 'Xem biểu đồ' : 'Xem dạng bảng'}>
      {table ? <BarChart3 size={15} /> : <Table2 size={15} />}
    </button>
  );
}

export function monthLabel(m: string) {
  const [y, mm] = m.split('-');
  return `T${Number(mm)}/${y.slice(2)}`;
}

/** Cột giá trị mua 12 tháng đến hết tháng của ngày cuối kỳ (đủ tháng kể cả tháng không phát sinh). Một chuỗi → không chú giải. */
function MonthChart({ months, to, label, gross, color }: { months: Dash['months']; to: string; label: string; gross: boolean; color: string }) {
  const [hover, setHover] = useState<number | null>(null);
  const [table, setTable] = useState(false);
  const end = new Date(Number(to.slice(0, 4)), Number(to.slice(5, 7)) - 1, 1);
  const slots = Array.from({ length: 12 }, (_, k) => {
    const dt = new Date(end.getFullYear(), end.getMonth() - 11 + k, 1);
    const key = `${dt.getFullYear()}-${String(dt.getMonth() + 1).padStart(2, '0')}`;
    const m = months.find((x) => x.month === key);
    return { month: key, net: Number(m?.net ?? 0), cost: Number(m?.cost ?? 0) };
  });
  const max = Math.max(1, ...slots.map((s) => Math.abs(s.net)));
  const nice = niceMax(max);
  const W = 600, H = 230, L = 60, B = 26, T = 12;
  const plotH = H - B - T;
  const slot = (W - L) / slots.length;
  const barW = Math.min(26, slot * 0.6);
  return (
    <>
      <div className="card-title">
        <span><ShoppingCart size={15} style={{ verticalAlign: -2 }} /> {label} 12 tháng đến {monthLabel(slots[11].month)}</span>
        <TableToggle table={table} setTable={setTable} />
      </div>
      {slots.every((s) => s.net === 0) ? (
        <div className="chart-empty">Chưa có số liệu ghi sổ trong 12 tháng này.</div>
      ) : table ? (
        <table className="mini-table">
          <thead><tr><th>Tháng</th><th className="num">{label} (VND)</th>{gross && <><th className="num">Lãi gộp</th><th className="num">Tỷ suất</th></>}</tr></thead>
          <tbody>{slots.map((s) => <tr key={s.month}><td>{monthLabel(s.month)}</td><td className="num">{fmtMoney(s.net)}</td>
            {gross && <><td className="num">{fmtMoney(s.net - s.cost)}</td><td className="num">{margin(s.net, s.cost)}</td></>}</tr>)}</tbody>
        </table>
      ) : (
        <div className="chart-wrap">
          <svg viewBox={`0 0 ${W} ${H}`} className="chart" role="img" aria-label={`Biểu đồ ${label.toLowerCase()} theo tháng`}>
            {[0, 0.25, 0.5, 0.75, 1].map((f) => {
              const y = T + plotH * (1 - f);
              return (
                <g key={f}>
                  <line x1={L} x2={W} y1={y} y2={y} className="grid-line" />
                  <text x={L - 8} y={y + 4} textAnchor="end" className="axis-text">{shortMoney(nice * f)}</text>
                </g>
              );
            })}
            {slots.map((s, i) => {
              const v = Math.max(0, s.net);
              const h = Math.max(v > 0 ? 2 : 0, (v / nice) * plotH);
              const x = L + slot * i + (slot - barW) / 2;
              const y = T + plotH - h;
              return (
                <g key={s.month}>
                  <path d={roundTop(x, y, barW, h, Math.min(4, h))} style={{ fill: color }} opacity={hover !== null && hover !== i ? 0.45 : 1} />
                  <rect x={L + slot * i} y={T} width={slot} height={plotH} fill="transparent" onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)} />
                  <text x={x + barW / 2} y={H - 8} textAnchor="middle" className="axis-text">{monthLabel(s.month)}</text>
                </g>
              );
            })}
          </svg>
          {hover !== null && (
            <div className="chart-tip" style={{ left: `${((L + slot * hover + slot / 2) / W) * 100}%`, top: `${((T + plotH - (Math.max(0, slots[hover].net) / nice) * plotH) / H) * 100}%` }}>
              <b>{monthLabel(slots[hover].month)}</b>
              <div><i style={{ background: color }} />{label}: {fmtMoney(slots[hover].net)}</div>
              {gross && <div>Lãi gộp: {fmtMoney(slots[hover].net - slots[hover].cost)} ({margin(slots[hover].net, slots[hover].cost)})</div>}
            </div>
          )}
        </div>
      )}
    </>
  );
}

type HRow = { key: string; label: string; sub?: string; value: number };

/** Thanh ngang xếp theo giá trị, nhãn tên bên trái, số tiền ở cuối thanh (danh sách ngắn — ghi số từng thanh). */
export function HBars({ title, icon, rows, other, empty, color }: { title: string; icon: React.ReactNode; rows: HRow[]; other?: { label: string; value: number }; empty: string; color: string }) {
  const [table, setTable] = useState(false);
  const [hover, setHover] = useState<string | null>(null);
  const max = Math.max(1, ...rows.map((r) => r.value));
  const total = rows.reduce((a, r) => a + r.value, 0) + (other?.value ?? 0);
  return (
    <>
      <div className="card-title"><span>{icon} {title}</span><TableToggle table={table} setTable={setTable} /></div>
      {rows.every((r) => r.value === 0) ? (
        <div className="chart-empty" style={{ height: 120 }}>{empty}</div>
      ) : table ? (
        <table className="mini-table">
          <thead><tr><th /><th className="num">VND</th><th className="num">Tỷ trọng</th></tr></thead>
          <tbody>
            {rows.map((r) => <tr key={r.key}><td>{r.label}{r.sub && <div className="small muted">{r.sub}</div>}</td><td className="num">{fmtMoney(r.value)}</td><td className="num">{pct(r.value, total)}</td></tr>)}
            {other && <tr><td className="muted">{other.label}</td><td className="num">{fmtMoney(other.value)}</td><td className="num">{pct(other.value, total)}</td></tr>}
          </tbody>
        </table>
      ) : (
        <div className="hbars">
          {rows.map((r) => (
            <div key={r.key} className="hbar-row" onMouseEnter={() => setHover(r.key)} onMouseLeave={() => setHover(null)}
              title={`${r.label}${r.sub ? ` (${r.sub})` : ''}: ${fmtMoney(r.value)} — ${pct(r.value, total)}`}>
              <div className="hbar-label">{r.label}{r.sub && <small className="muted"> · {r.sub}</small>}</div>
              <div className="hbar-track">
                <div className="hbar-fill" style={{ width: `calc((100% - 70px) * ${Math.max(0, r.value / max)})`, minWidth: r.value > 0 ? 2 : 0, background: color, opacity: hover && hover !== r.key ? 0.45 : 1 }} />
                <span className="hbar-value">{shortMoney(r.value)}</span>
              </div>
            </div>
          ))}
          {other && <div className="muted small" style={{ marginTop: 4 }}>{other.label}: {fmtMoney(other.value)} ({pct(other.value, total)})</div>}
        </div>
      )}
    </>
  );
}

const pct = (v: number, t: number) => (t ? `${((v / t) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%` : '');

export function roundTop(x: number, y: number, w: number, h: number, r: number) {
  if (h <= 0) return '';
  return `M${x},${y + h} V${y + r} Q${x},${y} ${x + r},${y} H${x + w - r} Q${x + w},${y} ${x + w},${y + r} V${y + h} Z`;
}

export function niceMax(v: number) {
  const p = Math.pow(10, Math.floor(Math.log10(v)));
  for (const m of [1, 2, 2.5, 5, 10]) if (m * p >= v) return m * p;
  return 10 * p;
}

export function shortMoney(v: number) {
  const a = Math.abs(v);
  if (a === 0) return '0';
  if (a >= 1e9) return fmtMoney(v / 1e9, 1) + ' tỷ';
  if (a >= 1e6) return fmtMoney(v / 1e6, 1) + ' tr';
  if (a >= 1e3) return fmtMoney(v / 1e3, 0) + ' N';
  return fmtMoney(v);
}
