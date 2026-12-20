import { useEffect, useMemo, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { isoMonthStart, isoToday } from '../../lib/format';

type Row = {
  id: number; code: string; name: string; kind: string; valid_from: string; valid_to: string; invoices: number; goods: number; discount: number;
  gift_qty: number; gift_cost: number;
};
const KIND: Record<string, string> = { percent: 'Chiết khấu %', amount: 'Giảm tiền', gift: 'Tặng hàng' };

/** Doanh số theo chương trình khuyến mại: số hoá đơn bán (đã ghi sổ) có dòng khuyến mại, tiền hàng, chiết khấu đã giảm, hàng tặng (số lượng, giá vốn). */
export function PromotionSalesScreen() {
  const [from, setFrom] = useState(isoMonthStart());
  const [to, setTo] = useState(isoToday());
  const [rows, setRows] = useState<Row[] | null>(null);
  async function load() {
    setRows(null);
    try { setRows(await get<Row[]>('/reports/promotion-sales', { from, to })); } catch (e) { toast(errorText(e), 'error'); setRows([]); }
  }
  useEffect(() => { void load(); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'code', title: 'Mã', width: 100 },
    { key: 'name', title: 'Chương trình', width: 260 },
    { key: 'kind', title: 'Ưu đãi', width: 110, value: (r) => KIND[r.kind] ?? r.kind },
    { key: 'valid_from', title: 'Từ ngày', type: 'date', width: 95 },
    { key: 'valid_to', title: 'Đến ngày', type: 'date', width: 95 },
    { key: 'invoices', title: 'Số hoá đơn', type: 'number', decimals: 0, width: 90, total: true },
    { key: 'goods', title: 'Tiền hàng được KM', type: 'money', width: 140, total: true },
    { key: 'discount', title: 'Chiết khấu đã giảm', type: 'money', width: 140, total: true },
    { key: 'gift_qty', title: 'SL hàng tặng', type: 'number', decimals: 3, width: 100, total: true },
    { key: 'gift_cost', title: 'Giá vốn hàng tặng', type: 'money', width: 140, total: true },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => setFrom(v ?? isoMonthStart())} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={(v) => setTo(v ?? isoToday())} /></label></span>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Xem</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows ?? []} columns={columns} rowKey={(r) => r.id} loading={rows === null} storageKey="promotion-sales"
          exportName={`Doanh so khuyen mai ${from} ${to}`} emptyText="Không có chương trình khuyến mại trong khoảng ngày" />
      </div>
    </div>
  );
}
