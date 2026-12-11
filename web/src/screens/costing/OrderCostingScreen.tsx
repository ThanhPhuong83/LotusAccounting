import { useCallback, useEffect, useMemo, useState } from 'react';
import { ExternalLink, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtMoney, isoToday } from '../../lib/format';
import type { OrderCostRow } from '../trade/OrderJobDialog';

const STATUS: Record<string, string> = { draft: 'Nháp', open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };

/**
 * Tổng hợp chi phí, giá thành, lãi gộp theo đơn hàng (luỹ kế đến ngày): đơn đặt hàng bán đã gắn vụ việc (đối tượng tập hợp chi phí) —
 * chi phí đã tập hợp (dở dang + giá thành đã nhập kho / kết chuyển), doanh thu, giá vốn, lãi gộp; so với giá trị đơn.
 */
export function OrderCostingScreen() {
  const [asOf, setAsOf] = useState<string | null>(isoToday());
  const [status, setStatus] = useState('open');
  const [rows, setRows] = useState<OrderCostRow[]>([]);
  const [sel, setSel] = useState<OrderCostRow | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const data = await get<OrderCostRow[]>('/reports/order-costing', { asOf, status: status || null });
      setRows(data);
      setSel((s) => data.find((r) => r.id === s?.id) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [asOf, status]);
  useEffect(() => {
    load();
  }, [load]);

  const open = (r: OrderCostRow) => drillTo('sales/orders', { open: r.id });
  const columns = useMemo<Column<OrderCostRow>[]>(() => [
    { key: 'order_date', title: 'Ngày đặt', type: 'date', width: 90 },
    { key: 'order_no', title: 'Số đơn', width: 110, render: (r) => <span className="link">{r.order_no}</span> },
    { key: 'partner_name', title: 'Khách hàng', width: 200 },
    { key: 'job_code', title: 'Đối tượng THCP', width: 110 },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => STATUS[r.status] ?? r.status },
    { key: 'delivery_date', title: 'Ngày giao', type: 'date', width: 90 },
    { key: 'value', title: 'Giá trị đơn', type: 'money', width: 124, total: true },
    { key: 'delivered_rate', title: '% đã giao', width: 80, align: 'right', render: (r) => `${fmtMoney(r.delivered_rate, 1)}%` },
    { key: 'incurred', title: 'Chi phí đã tập hợp', type: 'money', width: 130, total: true },
    { key: 'wip', title: 'Dở dang', type: 'money', width: 120, total: true },
    { key: 'output', title: 'Giá thành đã ra', type: 'money', width: 124, total: true },
    { key: 'revenue', title: 'Doanh thu', type: 'money', width: 124, total: true },
    { key: 'cogs', title: 'Giá vốn', type: 'money', width: 120, total: true },
    { key: 'gross', title: 'Lãi gộp', type: 'money', width: 120, total: true, cellClass: (r) => (r.gross < 0 ? 'text-err' : undefined) },
    { key: 'margin', title: '% lãi gộp', width: 80, align: 'right', value: (r) => r.margin ?? 0, render: (r) => (r.margin == null ? '' : `${fmtMoney(r.margin, 1)}%`) },
    {
      key: 'expected', title: 'Giá trị đơn − chi phí', type: 'money', width: 136, total: true,
      cellClass: (r) => (r.expected < 0 ? 'text-err' : undefined),
    },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Đến ngày <DateInput value={asOf} onChange={setAsOf} /></label>
        <select className="inp tb-select" aria-label="Trạng thái đơn" value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">Mọi trạng thái</option>
          {Object.entries(STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </select>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!sel} onClick={() => sel && open(sel)}><ExternalLink size={15} /> Mở đơn hàng</button>
        <span className="muted small">Chỉ đơn đã gắn đối tượng tập hợp chi phí (Đơn đặt hàng › Đối tượng THCP). Chi phí chung được tính khi đã phân bổ ở bước tính giá thành.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={open} totalsOnTop loading={loading}
          rowClass={(r) => (r.expected < 0 ? 'row-overdue' : undefined)}
          storageKey="order-costing" exportName={`Gia thanh theo don hang ${asOf}`} emptyText="Chưa có đơn đặt hàng nào là đối tượng tập hợp chi phí" />
      </div>
    </div>
  );
}
