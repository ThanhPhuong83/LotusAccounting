import { useEffect, useMemo, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Empty, toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { fmtMoney, isoMonthStart, isoToday } from '../../lib/format';
import { ANDON_KIND, useShopfloorOn } from './ShopfloorScreen';
import '../../styles/plan.css';

// ================================================================ Hiệu suất thiết bị tổng thể OEE (274), theo ISO 22400-2

type Row = { key: string; name: string; planned_minutes: number | null; run_minutes: number; std_minutes: number; total: number; good: number; unplanned_minutes: number;
  availability: number | null; performance: number | null; quality: number | null; oee: number | null };
type Data = { total: Row; rows: Row[]; downtime: { name: string; minutes: number; times: number }[]; andon: { kind: string; calls: number; avg_wait_minutes: number; open_calls: number }[]; no_shift_centers: string[] };
const BY = [['station', 'Trạm'], ['center', 'Trung tâm'], ['day', 'Ngày'], ['shift', 'Ca']] as const;
const pct = (v: number | null) => (v == null ? '' : `${fmtMoney(v, 1)}%`);

export function OeeScreen() {
  const on = useShopfloorOn();
  const [from, setFrom] = useState<string | null>(isoMonthStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [by, setBy] = useState<(typeof BY)[number][0]>('station');
  const [d, setD] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const load = () => {
    if (!from || !to) return;
    setLoading(true);
    get<Data>('/shopfloor/oee', { from, to, by }).then(setD, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  };
  useEffect(() => { if (on) load(); }, [on, from, to, by]); // eslint-disable-line react-hooks/exhaustive-deps
  const cols = useMemo<Column<Row>[]>(() => [
    { key: 'name', title: BY.find((x) => x[0] === by)?.[1] ?? '', width: 170 },
    { key: 'planned_minutes', title: 'Có kế hoạch (phút)', width: 110, type: 'number' }, { key: 'run_minutes', title: 'Chạy (phút)', width: 90, type: 'number' },
    { key: 'unplanned_minutes', title: 'Dừng ngoài kế hoạch', width: 110, type: 'number' }, { key: 'std_minutes', title: 'Chuẩn theo số làm (phút)', width: 130, type: 'number' },
    { key: 'total', title: 'Số làm', width: 90, type: 'number', decimals: 3 }, { key: 'good', title: 'Đạt', width: 90, type: 'number', decimals: 3 },
    { key: 'availability', title: 'Khả dụng', width: 80, align: 'right', value: (r) => r.availability, render: (r) => pct(r.availability) },
    { key: 'performance', title: 'Hiệu suất', width: 80, align: 'right', value: (r) => r.performance, render: (r) => pct(r.performance) },
    { key: 'quality', title: 'Chất lượng', width: 80, align: 'right', value: (r) => r.quality, render: (r) => pct(r.quality) },
    { key: 'oee', title: 'OEE', width: 80, align: 'right', value: (r) => r.oee, render: (r) => <b>{pct(r.oee)}</b> },
  ], [by]);
  if (on === null) return <Empty text="Đang tải…" />;
  if (!on) return <Empty text="Đơn vị chưa bật điều hành xưởng. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  const t = d?.total;
  const sumDown = d?.downtime.reduce((a, x) => a + x.minutes, 0) ?? 0;
  let acc = 0;
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label>
        <label className="tb-field">Gộp theo <select className="inp tb-select" value={by} onChange={(e) => setBy(e.target.value as typeof by)} data-testid="oee-by">{BY.map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <button className="btn" onClick={load} title="Tải lại"><RefreshCw size={14} /></button>
      </div>
      {t && (
        <div className="kpis pad" data-testid="oee-kpis">
          {([['OEE', t.oee], ['Khả dụng', t.availability], ['Hiệu suất', t.performance], ['Chất lượng', t.quality]] as const).map(([k, v]) => (
            <div key={k} className="kpi" style={{ cursor: 'default' }}><div className="kpi-label">{k}</div><div className="kpi-value">{v == null ? '—' : fmtMoney(v, 1)}</div><div className="kpi-unit">{v == null ? 'chưa có ca' : '%'}</div></div>))}
        </div>)}
      {d && d.no_shift_centers.length > 0 && <div className="muted small pad" data-testid="oee-noshift">Trung tâm {d.no_shift_centers.join(', ')} chưa gắn ca làm việc nên không có thời gian có kế hoạch: chỉ nêu hiệu suất và chất lượng. Khả dụng, OEE ở dòng gộp nhiều trạm chỉ tính phần có ca. Khai ca ở Điều hành xưởng, thẻ Ca làm việc.</div>}
      <div className="split-top">
        <DataGrid rows={d?.rows ?? []} columns={cols} rowKey={(r) => r.key} loading={loading} storageKey={`costing/oee/${by}`} exportName="OEE" emptyText="Chưa có số liệu từ trạm trong kỳ" />
      </div>
      {d && (
        <div className="split-bottom pad" style={{ display: 'flex', gap: 24, flexWrap: 'wrap', alignItems: 'flex-start' }}>
          <div style={{ minWidth: 380 }}>
            <div className="card-title">Dừng máy ngoài kế hoạch theo lý do</div>
            <table className="mini-table" data-testid="oee-pareto"><thead><tr><th>Lý do</th><th className="num">Lần</th><th className="num">Phút</th><th className="num">% cộng dồn</th></tr></thead>
              <tbody>{d.downtime.map((x) => { acc += x.minutes; return <tr key={x.name}><td>{x.name}</td><td className="num">{x.times}</td><td className="num">{fmtMoney(x.minutes)}</td><td className="num">{sumDown ? fmtMoney((acc / sumDown) * 100, 1) : ''}</td></tr>; })}</tbody></table>
            {d.downtime.length === 0 && <div className="muted small">Không có.</div>}
          </div>
          <div style={{ minWidth: 340 }}>
            <div className="card-title">Gọi hỗ trợ</div>
            <table className="mini-table" data-testid="oee-andon"><thead><tr><th>Loại</th><th className="num">Lần gọi</th><th className="num">Chờ nhận TB (phút)</th><th className="num">Chưa xong</th></tr></thead>
              <tbody>{d.andon.map((x) => <tr key={x.kind}><td>{ANDON_KIND[x.kind] ?? x.kind}</td><td className="num">{x.calls}</td><td className="num">{fmtMoney(x.avg_wait_minutes, 1)}</td><td className="num">{x.open_calls}</td></tr>)}</tbody></table>
            {d.andon.length === 0 && <div className="muted small">Không có.</div>}
          </div>
          <div className="muted small" style={{ maxWidth: 420 }}>
            OEE = Khả dụng × Hiệu suất × Chất lượng. Khả dụng = thời gian chạy / thời gian có kế hoạch; Hiệu suất = thời gian chuẩn theo số làm / thời gian chạy; Chất lượng = số đạt / số làm. Dòng tổng cộng dồn các thời gian rồi mới chia, không lấy trung bình các tỷ lệ. Ca không ai đăng nhập, không chạy, không dừng ở trạm thì không tính là thời gian có kế hoạch.
          </div>
        </div>)}
    </div>
  );
}
