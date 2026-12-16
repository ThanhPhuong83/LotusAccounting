import { useEffect, useMemo, useState } from 'react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { get } from '../../lib/api';
import { fmtDate } from '../../lib/format';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

type ProgRow = {
  order_id: number; order_no: string; order_date: string; delivery_date: string | null; status: string; currency: string;
  partner_id: number; partner_code: string; partner_name: string; salesperson_name: string | null; line_no: number;
  item_code: string; item_name: string; unit: string; warehouse_code?: string | null; quantity: number; invoiced_qty: number; remaining_qty: number;
  ordered_value: number; invoiced_value: number; remaining_value: number; days_late: number; vouchers: string | null;
  /** Hoá đơn nháp theo dòng đơn: chưa tính là đã lập hoá đơn, hiện riêng để ghi sổ. */
  draft_qty: number; draft_vouchers: string | null;
};
type Params = Range & { status: string; onlyOpen: boolean; byOrder: boolean };
type Agg = ProgRow & { key: string; lines: number };

const STATUS: Record<string, string> = { draft: 'Nháp', open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };

/** Tình hình thực hiện đơn đặt hàng (bán) / đơn mua hàng: số đặt — đã lập hoá đơn — còn lại, trễ hạn giao. */
export function OrderProgressScreen({ kind }: { kind: 'SO' | 'PO' }) {
  const sale = kind === 'SO';
  const screenKey = sale ? 'sales/order-progress' : 'purchase/order-progress';
  const [params, setParams] = useState<Params>({ ...presetRange('year'), status: 'open', onlyOpen: false, byOrder: false });
  const { data, loading, ranAt, run } = useReport(() =>
    get<ProgRow[]>('/reports/order-progress', { kind, from: params.from, to: params.to, status: params.status || null, onlyOpen: params.onlyOpen }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const rows = useMemo<Agg[]>(() => {
    const list = (data ?? []).map((r) => ({ ...r, key: `${r.order_id}-${r.line_no}`, lines: 1 }));
    if (!params.byOrder) return list;
    const m = new Map<number, Agg>();
    for (const r of list) {
      const a = m.get(r.order_id);
      if (!a) {
        m.set(r.order_id, { ...r, key: String(r.order_id) });
        continue;
      }
      a.lines += 1;
      a.ordered_value += Number(r.ordered_value); a.invoiced_value += Number(r.invoiced_value); a.remaining_value += Number(r.remaining_value);
      a.days_late = Math.max(a.days_late, r.days_late);
      a.vouchers = [...new Set([a.vouchers, r.vouchers].filter(Boolean).join(', ').split(', '))].join(', ') || null;
      a.draft_vouchers = [...new Set([a.draft_vouchers, r.draft_vouchers].filter(Boolean).join(', ').split(', '))].join(', ') || null;
    }
    return [...m.values()];
  }, [data, params.byOrder]);

  const late = rows.filter((r) => r.days_late > 0);
  const columns = useMemo<Column<Agg>[]>(() => {
    const cols: Column<Agg>[] = [
      { key: 'order_date', title: 'Ngày đặt', type: 'date', width: 90 },
      { key: 'order_no', title: 'Số đơn', width: 110 },
      { key: 'partner_code', title: sale ? 'Mã khách' : 'Mã NCC', width: 90 },
      { key: 'partner_name', title: sale ? 'Khách hàng' : 'Nhà cung cấp', width: 210 },
    ];
    if (sale) cols.push({ key: 'salesperson_name', title: 'NV bán hàng', width: 140 });
    cols.push({ key: 'delivery_date', title: 'Ngày giao', type: 'date', width: 90 });
    if (params.byOrder) cols.push({ key: 'lines', title: 'Số dòng', type: 'number', width: 70 });
    else {
      cols.push(
        { key: 'item_code', title: 'Mã hàng', width: 90 },
        { key: 'item_name', title: 'Tên hàng', width: 200 },
        { key: 'unit', title: 'ĐVT', width: 56 },
        ...(sale ? [] : [{ key: 'warehouse_code', title: 'Kho nhận', width: 84 } as Column<Agg>]),
        { key: 'quantity', title: 'SL đặt', type: 'number', decimals: 3, width: 86, total: true },
        { key: 'invoiced_qty', title: sale ? 'SL đã xuất HĐ' : 'SL đã nhận HĐ', type: 'number', decimals: 3, width: 100, total: true },
        { key: 'remaining_qty', title: 'SL còn lại', type: 'number', decimals: 3, width: 90, total: true },
        { key: 'draft_qty', title: 'SL trên HĐ nháp', type: 'number', decimals: 3, width: 100, total: true },
      );
    }
    cols.push(
      { key: 'ordered_value', title: 'Giá trị đặt', type: 'money', width: 124, total: true },
      { key: 'invoiced_value', title: 'Đã lập HĐ', type: 'money', width: 124, total: true },
      { key: 'remaining_value', title: 'Còn lại', type: 'money', width: 124, total: true },
      {
        key: 'days_late', title: 'Trễ giao', width: 80, align: 'right', value: (r) => r.days_late,
        render: (r) => (r.days_late > 0 ? <span className="text-err">{r.days_late} ngày</span> : ''),
      },
      { key: 'vouchers', title: 'Hoá đơn', width: 150 },
      { key: 'draft_vouchers', title: 'HĐ nháp (chưa tính)', width: 140 },
      { key: 'status', title: 'Trạng thái', width: 110, value: (r) => STATUS[r.status] ?? r.status },
    );
    return cols;
  }, [sale, params.byOrder]);

  return (
    <ReportFrame
      screenKey={screenKey}
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={
        <>
          <select className="inp tb-select" value={params.status} onChange={(e) => setParams({ ...params, status: e.target.value })} aria-label="Trạng thái đơn">
            <option value="">Mọi trạng thái</option>
            {Object.entries(STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select>
          <label className="tb-field"><input type="checkbox" checked={params.onlyOpen} onChange={(e) => setParams({ ...params, onlyOpen: e.target.checked })} /> Chỉ dòng còn lại</label>
          <label className="tb-field"><input type="checkbox" checked={params.byOrder} onChange={(e) => setParams({ ...params, byOrder: e.target.checked })} /> Gộp theo đơn</label>
        </>
      }
    >
      <div className="report-head">
        <h2>{sale ? 'TÌNH HÌNH THỰC HIỆN ĐƠN ĐẶT HÀNG' : 'TÌNH HÌNH THỰC HIỆN ĐƠN MUA HÀNG'}</h2>
        <div className="muted">
          Đơn đặt từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · giá trị VND trước thuế · chỉ tính hoá đơn đã ghi sổ
          {late.length > 0 && <> · <span className="text-err">{late.length} {params.byOrder ? 'đơn' : 'dòng'} trễ hạn giao</span></>}
        </div>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key} totalsOnTop loading={loading}
        rowClass={(r) => (r.days_late > 0 ? 'row-overdue' : undefined)}
        storageKey={`${screenKey}.${params.byOrder ? 'order' : 'line'}`} exportName={`Tinh hinh thuc hien don ${params.from}_${params.to}`}
        emptyText="Không có đơn hàng trong khoảng đã chọn" />
    </ReportFrame>
  );
}
