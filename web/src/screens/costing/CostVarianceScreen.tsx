import { useCallback, useEffect, useMemo, useState } from 'react';
import { ListChecks, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { fmtMoney } from '../../lib/format';

type Row = {
  month: number; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; amount: number; unit_cost: number;
  norm_unit: number | null; norm_material: number | null; norm_labor: number | null; norm_machine: number | null; norm_overhead: number | null;
  norm_from: string | null; norm_amount: number; variance: number; rate: number | null;
};

/**
 * So sánh giá thành thực tế với giá thành định mức / kế hoạch (134): các tháng đã tính giá thành của năm, từng sản phẩm — SL, giá thành thực tế, định mức
 * (theo danh mục còn hiệu lực cuối tháng), chênh lệch (vượt định mức tô đỏ).
 */
export function CostVarianceScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [month, setMonth] = useState<number | ''>('');
  const [rows, setRows] = useState<Row[]>([]);
  const [loading, setLoading] = useState(false);
  const load = useCallback(async () => {
    setLoading(true);
    try {
      setRows(await get<Row[]>('/reports/cost-variance', { year, month: month || null }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [year, month]);
  useEffect(() => {
    void load();
  }, [load]);
  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'month', title: 'Tháng', width: 64, align: 'center' },
    { key: 'item_code', title: 'Mã SP', width: 96 },
    { key: 'item_name', title: 'Sản phẩm', width: 220 },
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'quantity', title: 'SL hoàn thành', type: 'number', decimals: 3, width: 104, total: true },
    { key: 'amount', title: 'Giá thành thực tế', type: 'money', width: 130, total: true },
    { key: 'unit_cost', title: 'Đơn giá thực tế', type: 'money', decimals: 2, width: 120 },
    { key: 'norm_unit', title: 'Đơn giá định mức', type: 'money', decimals: 2, width: 124 },
    { key: 'norm_amount', title: 'Giá thành định mức', type: 'money', width: 130, total: true },
    { key: 'variance', title: 'Chênh lệch (TT − ĐM)', type: 'money', width: 140, total: true, cellClass: (r) => (r.variance > 0 ? 'text-err' : undefined) },
    { key: 'rate', title: '% chênh lệch', width: 96, align: 'right', value: (r) => r.rate ?? 0, render: (r) => (r.rate == null ? 'Chưa có ĐM' : `${fmtMoney(r.rate, 1)}%`),
      cellClass: (r) => ((r.rate ?? 0) > 0 ? 'text-err' : undefined) },
    { key: 'norm_material', title: 'ĐM NVL / SP', type: 'money', decimals: 2, width: 110 },
    { key: 'norm_labor', title: 'ĐM nhân công / SP', type: 'money', decimals: 2, width: 120 },
    { key: 'norm_machine', title: 'ĐM máy / SP', type: 'money', decimals: 2, width: 100 },
    { key: 'norm_overhead', title: 'ĐM SXC / SP', type: 'money', decimals: 2, width: 110 },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm <input className="inp" type="number" style={{ width: 80 }} value={year} onChange={(e) => setYear(Number(e.target.value))} /></label>
        <select className="inp tb-select" aria-label="Tháng" value={month} onChange={(e) => setMonth(e.target.value ? Number(e.target.value) : '')}>
          <option value="">Cả năm</option>
          {Array.from({ length: 12 }, (_, i) => <option key={i + 1} value={i + 1}>Tháng {i + 1}</option>)}
        </select>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <button className="btn" onClick={() => (window.location.hash = '#/costing/standard-costs')}><ListChecks size={15} /> Danh mục giá thành định mức</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => `${r.month}-${r.item_id}`} loading={loading} totalsOnTop
          rowClass={(r) => (r.variance > 0 && r.norm_unit ? 'row-overdue' : undefined)}
          storageKey="cost-variance" exportName={`So sanh gia thanh thuc te dinh muc ${year}`} emptyText="Chưa có tháng nào đã tính giá thành trong năm" />
      </div>
    </div>
  );
}
