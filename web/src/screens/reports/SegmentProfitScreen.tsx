import { useCallback, useEffect, useMemo, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtMoney, isoMonthStart, isoToday } from '../../lib/format';

type Col = { id: number; code: string; name: string };
type Line = { key: string; name: string; is_total: boolean; values: Record<string, number>; unassigned: number; total: number };
type Report = { columns: Col[]; lines: Line[]; common_pool: number; common_groups: string[]; basis: string; notes: string[] };

const BASES: { value: string; label: string }[] = [
  { value: 'revenue', label: 'Theo doanh thu thuần' }, { value: 'gross', label: 'Theo lợi nhuận gộp' }, { value: 'cogs', label: 'Theo giá vốn' },
  { value: 'equal', label: 'Chia đều các mã' }, { value: 'none', label: 'Không phân bổ' },
];
const COMMON: { group: string; label: string }[] = [
  { group: '641', label: '641 bán hàng' }, { group: '642', label: '642 quản lý' }, { group: '635', label: '635 tài chính' }, { group: '811', label: '811 khác' },
];

/**
 * Lãi lỗ theo bộ phận / kênh / khu vực — theo mã thống kê gắn trên chứng từ (doanh thu, giá vốn, chi phí); chi phí chung chưa gắn mã phân bổ cho các mã theo
 * tiêu thức chọn. Báo cáo quản trị: không ghi sổ; cột Tổng cộng bằng báo cáo kết quả kinh doanh (không kể kết chuyển cuối kỳ).
 */
export function SegmentProfitScreen() {
  const [from, setFrom] = useState<string | null>(isoMonthStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [level, setLevel] = useState('leaf');
  const [basis, setBasis] = useState('revenue');
  const [common, setCommon] = useState<string[]>(['641', '642']);
  const [data, setData] = useState<Report | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    if (!from || !to) return;
    setLoading(true);
    try {
      setData(await get<Report>('/reports/segment-profit', { from, to, level, basis, common: common.join(',') || 'none' }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [from, to, level, basis, common]);
  useEffect(() => {
    load();
  }, [load]);

  const columns = useMemo<Column<Line>[]>(() => [
    { key: 'name', title: 'Chỉ tiêu', width: 320, render: (l) => (l.is_total ? <b>{l.name}</b> : l.name) },
    ...(data?.columns ?? []).map((c): Column<Line> => ({
      key: `c${c.id}`, title: c.code, width: 130, type: 'money', value: (l) => Number(l.values[String(c.id)] ?? 0),
      render: (l) => { const v = Number(l.values[String(c.id)] ?? 0); return <span className={v < 0 ? 'text-err' : ''} title={c.name}>{l.is_total ? <b>{fmtMoney(v)}</b> : fmtMoney(v)}</span>; },
    })),
    {
      key: 'unassigned', title: 'Chưa gắn mã', width: 130, type: 'money', value: (l) => Number(l.unassigned),
      render: (l) => <span className="muted">{fmtMoney(Number(l.unassigned))}</span>,
    },
    { key: 'total', title: 'Tổng cộng', width: 140, type: 'money', value: (l) => Number(l.total), render: (l) => <b>{fmtMoney(Number(l.total))}</b> },
  ], [data]);

  const toggle = (g: string) => setCommon((c) => (c.includes(g) ? c.filter((x) => x !== g) : [...c, g]));
  return (
    <div className="split">
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" value={level} onChange={(e) => setLevel(e.target.value)} aria-label="Cấp mã thống kê">
          <option value="leaf">Từng mã thống kê</option>
          <option value="top">Gộp theo mã cấp 1</option>
        </select>
        <select className="inp tb-select" value={basis} onChange={(e) => setBasis(e.target.value)} aria-label="Tiêu thức phân bổ chi phí chung">
          {BASES.map((b) => <option key={b.value} value={b.value}>{b.label}</option>)}
        </select>
        <span className="tb-field" title="Phần chưa gắn mã thống kê của các TK này là chi phí chung, được phân bổ cho các mã">
          Chi phí chung:
          {COMMON.map((c) => (
            <label key={c.group} className="fld-check" style={{ marginLeft: 8 }}>
              <input type="checkbox" checked={common.includes(c.group)} onChange={() => toggle(c.group)} /> {c.label}
            </label>
          ))}
        </span>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      {data && (
        <div className="muted small" style={{ margin: '0 0 6px' }}>
          Chi phí chung chưa gắn mã: <b>{fmtMoney(Number(data.common_pool))}</b>
          {data.basis !== 'none' ? ` — phân bổ ${BASES.find((b) => b.value === data.basis)?.label.toLowerCase()}` : ' — không phân bổ'}.
          {' '}Gắn mã thống kê (bộ phận, kênh bán, khu vực) trên dòng hoá đơn, phiếu chi, phiếu kế toán để tách số liệu;{' '}
          <a className="link" onClick={() => drillTo('gl/stat-codes', {})}>danh mục mã thống kê</a>.
          {data.notes.map((n) => <span key={n} className="text-err"> {n}</span>)}
        </div>
      )}
      <div className="split-top">
        <DataGrid rows={data?.lines ?? []} columns={columns} rowKey={(l) => l.key} loading={loading} rowClass={(l) => (l.is_total ? 'row-level1' : undefined)}
          storageKey="segment-profit" exportName="Lai lo theo bo phan kenh khu vuc"
          emptyText="Không có doanh thu, chi phí trong kỳ" />
      </div>
    </div>
  );
}
