import { useEffect, useState } from 'react';
import { AlertCircle, Banknote, Landmark, Table2, TrendingDown, TrendingUp, BarChart3 } from 'lucide-react';
import { get, errorText } from '../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../lib/format';
import { can, currentCompany, getSession } from '../lib/session';
import { drillTo } from '../lib/drill';
import { voucherDef, type VoucherType } from './voucherTypes';
import { TodoPanel } from './TodoPanel';

type Dash = {
  balances: { cash: number; bank: number; receivable: number; payable: number };
  months: { month: string; revenue: number; expense: number; cash_in: number; cash_out: number }[];
  recent: { id: number; voucher_type: VoucherType; voucher_no: string; voucher_date: string; partner_name: string; description: string | null; total_amount_vnd: number; status: string }[];
  drafts: number;
};

// Bảng màu 2 chuỗi đã qua kiểm tra mù màu: doanh thu xanh lá, chi phí xanh dương (biến CSS — nền tối dùng sắc sáng hơn).
const SERIES = [
  { key: 'revenue' as const, name: 'Doanh thu', color: 'var(--series-1)' },
  { key: 'expense' as const, name: 'Chi phí', color: 'var(--series-2)' },
];

export function Overview() {
  const [d, setD] = useState<Dash | null>(null);
  const [err, setErr] = useState('');
  const company = currentCompany();
  const user = getSession()?.user;

  useEffect(() => {
    get<Dash>('/reports/dashboard', { date: isoToday() }).then(setD, (e) => setErr(errorText(e)));
  }, []);

  const hour = new Date().getHours();
  const greet = hour < 11 ? 'Chào buổi sáng' : hour < 14 ? 'Chào buổi trưa' : hour < 18 ? 'Chào buổi chiều' : 'Chào buổi tối';
  const year = new Date().getFullYear();
  const range = { from: `${year}-01-01`, to: `${year}-12-31` };

  return (
    <div className="page-pad overview">
      <div className="ov-head">
        <div>
          <h2>{greet}, {user?.full_name}</h2>
          <div className="muted">{company?.code} – {company?.name} · số liệu đến hôm nay {fmtDate(isoToday())}</div>
        </div>
        {d && d.drafts > 0 && (
          <div className="notice"><AlertCircle size={16} /> Có <b>{d.drafts}</b> chứng từ nháp chưa ghi sổ — chưa vào sổ sách, báo cáo.</div>
        )}
      </div>
      {err && <div className="form-error">{err}</div>}

      {can('voucher.view') && <TodoPanel compact />}

      <div className="kpis">
        <Kpi icon={<Banknote size={18} />} label="Tiền mặt (111)" value={d?.balances.cash} onClick={() => drillTo('cash/cash-book', { account: '111', ...range })} />
        <Kpi icon={<Landmark size={18} />} label="Tiền gửi ngân hàng (112)" value={d?.balances.bank} onClick={() => drillTo('cash/bank-book', { account: '112', ...range })} />
        <Kpi icon={<TrendingUp size={18} />} label="Phải thu khách hàng (131)" value={d?.balances.receivable} onClick={() => (window.location.hash = '#/ar/balances')} />
        <Kpi icon={<TrendingDown size={18} />} label="Phải trả người bán (331)" value={d?.balances.payable} onClick={() => (window.location.hash = '#/ap/balances')} />
      </div>

      <div className="ov-grid">
        <div className="card">
          <RevenueChart months={d?.months ?? []} />
        </div>
        <div className="card">
          <div className="card-title">Chứng từ mới lập</div>
          {d?.recent.length === 0 && <div className="empty">Chưa có chứng từ</div>}
          <ul className="recent">
            {d?.recent.map((v) => (
              <li key={v.id}>
                <span className="tag">{v.voucher_type}</span>
                <div className="recent-main">
                  <div>
                    <b>{v.voucher_no}</b> <span className="muted">· {fmtDate(v.voucher_date)}</span>
                    {v.status === 'draft' && <span className="badge badge-warn">Nháp</span>}
                  </div>
                  <small className="muted">{v.partner_name || voucherDef(v.voucher_type).title} {v.description ? `— ${v.description}` : ''}</small>
                </div>
                <span className="num">{fmtMoney(v.total_amount_vnd)}</span>
              </li>
            ))}
          </ul>
        </div>
      </div>
    </div>
  );
}

function Kpi({ icon, label, value, onClick }: { icon: React.ReactNode; label: string; value: number | undefined; onClick: () => void }) {
  return (
    <button className="kpi" onClick={onClick} title="Xem sổ chi tiết">
      <div className="kpi-label">{icon} {label}</div>
      <div className="kpi-value">{value === undefined ? '…' : fmtMoney(value)}</div>
      <div className="kpi-unit">VND</div>
    </button>
  );
}

function monthLabel(m: string) {
  const [y, mm] = m.split('-');
  return `T${Number(mm)}/${y.slice(2)}`;
}

/** Cột nhóm 6 tháng gần nhất: doanh thu (511/515/711) và chi phí (632/635/641/642/811/821). */
function RevenueChart({ months }: { months: Dash['months'] }) {
  const [hover, setHover] = useState<{ i: number; s: number; x: number; y: number } | null>(null);
  const [table, setTable] = useState(false);

  // Luôn đủ 6 tháng kể cả tháng không phát sinh.
  const now = new Date();
  const slots = Array.from({ length: 6 }, (_, k) => {
    const d = new Date(now.getFullYear(), now.getMonth() - 5 + k, 1);
    const key = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`;
    const m = months.find((x) => x.month === key);
    return { month: key, revenue: Number(m?.revenue ?? 0), expense: Number(m?.expense ?? 0) };
  });
  const max = Math.max(1, ...slots.flatMap((s) => [s.revenue, s.expense]));
  const nice = niceMax(max);
  const W = 560, H = 220, L = 64, B = 26, T = 10;
  const plotH = H - B - T;
  const groupW = (W - L) / slots.length;
  const barW = Math.min(22, groupW / 3.2);

  return (
    <>
      <div className="card-title">
        Doanh thu và chi phí 6 tháng gần nhất
        <span className="legend">
          {SERIES.map((s) => (
            <span key={s.key}><i style={{ background: s.color }} />{s.name}</span>
          ))}
          <button className="icon-btn" onClick={() => setTable(!table)} title={table ? 'Xem biểu đồ' : 'Xem dạng bảng'}>
            {table ? <BarChart3 size={15} /> : <Table2 size={15} />}
          </button>
        </span>
      </div>
      {slots.every((s) => s.revenue === 0 && s.expense === 0) ? (
        <div className="chart-empty">
          Chưa có doanh thu, chi phí ghi sổ trong 6 tháng gần nhất.
          <br />
          Biểu đồ lấy TK 511/515/711 (doanh thu) và 632/635/641/642/811/821 (chi phí).
        </div>
      ) : table ? (
        <table className="mini-table">
          <thead><tr><th>Tháng</th>{SERIES.map((s) => <th key={s.key} className="num">{s.name}</th>)}</tr></thead>
          <tbody>{slots.map((s) => <tr key={s.month}><td>{monthLabel(s.month)}</td><td className="num">{fmtMoney(s.revenue)}</td><td className="num">{fmtMoney(s.expense)}</td></tr>)}</tbody>
        </table>
      ) : (
        <div className="chart-wrap">
          <svg viewBox={`0 0 ${W} ${H}`} className="chart" role="img" aria-label="Biểu đồ doanh thu và chi phí theo tháng">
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
              const cx = L + groupW * i + groupW / 2;
              return (
                <g key={s.month}>
                  {SERIES.map((ser, k) => {
                    const v = s[ser.key];
                    const h = Math.max(v > 0 ? 2 : 0, (v / nice) * plotH);
                    const x = cx - barW - 1 + k * (barW + 2);
                    const y = T + plotH - h;
                    return (
                      <g key={ser.key}>
                        <path d={roundTop(x, y, barW, h, Math.min(4, h))} style={{ fill: ser.color }} opacity={hover && (hover.i !== i || hover.s !== k) ? 0.45 : 1} />
                        <rect
                          x={x - 2} y={T} width={barW + 4} height={plotH} fill="transparent"
                          onMouseEnter={() => setHover({ i, s: k, x: x + barW / 2, y })}
                          onMouseLeave={() => setHover(null)}
                        />
                      </g>
                    );
                  })}
                  <text x={cx} y={H - 8} textAnchor="middle" className="axis-text">{monthLabel(s.month)}</text>
                </g>
              );
            })}
          </svg>
          {hover && (
            <div className="chart-tip" style={{ left: `${(hover.x / W) * 100}%`, top: `${(hover.y / H) * 100}%` }}>
              <b>{monthLabel(slots[hover.i].month)}</b>
              <div><i style={{ background: SERIES[hover.s].color }} />{SERIES[hover.s].name}: {fmtMoney(slots[hover.i][SERIES[hover.s].key])}</div>
            </div>
          )}
        </div>
      )}
    </>
  );
}

function roundTop(x: number, y: number, w: number, h: number, r: number) {
  if (h <= 0) return '';
  return `M${x},${y + h} V${y + r} Q${x},${y} ${x + r},${y} H${x + w - r} Q${x + w},${y} ${x + w},${y + r} V${y + h} Z`;
}

function niceMax(v: number) {
  const p = Math.pow(10, Math.floor(Math.log10(v)));
  for (const m of [1, 2, 2.5, 5, 10]) if (m * p >= v) return m * p;
  return 10 * p;
}

function shortMoney(v: number) {
  if (v === 0) return '0';
  if (v >= 1e9) return fmtMoney(v / 1e9, 1) + ' tỷ';
  if (v >= 1e6) return fmtMoney(v / 1e6, 1) + ' tr';
  if (v >= 1e3) return fmtMoney(v / 1e3, 0) + ' N';
  return fmtMoney(v);
}
