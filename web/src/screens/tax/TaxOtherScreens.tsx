import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { get } from '../../lib/api';
import { takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { openTradeVoucher } from '../trade/tradeTypes';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

// ================================================================ Thuế tiêu thụ đặc biệt (01/TTĐB nháp) + thuế xuất khẩu theo hoá đơn

type ExciseItem = { item_code: string; item_name: string; unit: string; rate: number | null; quantity: number; sales: number; taxable: number; excise: number };
type ExciseInvoice = {
  voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; invoice_series: string | null; invoice_no: string | null;
  partner_name: string | null; item_code: string; item_name: string; unit: string; rate: number | null; quantity: number; sales: number; taxable: number;
  excise: number; export_rate: number | null; export: number;
};
type ExciseData = {
  items: ExciseItem[]; invoices: ExciseInvoice[]; total_sales: number; total_taxable: number; total_excise: number; total_export: number;
  import_excise: number; warnings: string[]; note: string;
};

const pct = (v: number | null) => (v === null || v === undefined ? '' : `${Number(v)}%`);

export function ExciseScreen() {
  const [params, setParams] = useState<Range>(() => takeDrill<Range>('tax/excise') ?? presetRange('month'));
  const { data, loading, ranAt, run } = useReport(() => get<ExciseData>('/tax/excise', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const itemCols = useMemo<Column<ExciseItem>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng hoá, dịch vụ chịu thuế TTĐB', width: 280 },
    { key: 'unit', title: 'ĐVT', width: 70 },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 100, total: true },
    { key: 'sales', title: 'Doanh số bán (chưa GTGT)', type: 'money', width: 180, total: true },
    { key: 'taxable', title: 'Giá tính thuế TTĐB', type: 'money', width: 150, total: true },
    { key: 'rate', title: 'Thuế suất', width: 80, align: 'center', value: (r) => pct(r.rate) },
    { key: 'excise', title: 'Thuế TTĐB phải nộp', type: 'money', width: 150, total: true },
  ], []);
  const invCols = useMemo<Column<ExciseInvoice>[]>(() => [
    { key: 'posting_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'invoice_no', title: 'Số hoá đơn', width: 100, value: (r) => [r.invoice_series, r.invoice_no].filter(Boolean).join('-') },
    { key: 'partner_name', title: 'Khách hàng', width: 200 },
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 90, total: true },
    { key: 'sales', title: 'Doanh số (chưa GTGT)', type: 'money', width: 140, total: true },
    { key: 'rate', title: 'TS TTĐB', width: 70, align: 'center', value: (r) => pct(r.rate) },
    { key: 'excise', title: 'Thuế TTĐB', type: 'money', width: 120, total: true },
    { key: 'export_rate', title: 'TS XK', width: 64, align: 'center', value: (r) => pct(r.export_rate) },
    { key: 'export', title: 'Thuế xuất khẩu', type: 'money', width: 120, total: true },
  ], []);
  return (
    <ReportFrame screenKey="tax/excise" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>THUẾ TIÊU THỤ ĐẶC BIỆT (mẫu 01/TTĐB — bản nháp) · THUẾ XUẤT KHẨU</h2>
        <div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · hoá đơn bán đã ghi sổ, hàng bán bị trả lại ghi âm</div>
      </div>
      {data?.warnings.map((w) => <div key={w} className="check-strip err"><AlertTriangle size={14} /> {w}</div>)}
      {data && (
        <div className="kpis" style={{ flexShrink: 0 }}>
          <div className="kpi"><div className="kpi-label muted small">Thuế TTĐB phải nộp</div><b style={{ fontSize: 18 }}>{fmtMoney(data.total_excise)}</b>
            <div className="muted small">giá tính thuế {fmtMoney(data.total_taxable)}</div></div>
          <div className="kpi"><div className="kpi-label muted small">Thuế xuất khẩu</div><b style={{ fontSize: 18 }}>{fmtMoney(data.total_export)}</b>
            <div className="muted small">khai trên tờ khai hải quan</div></div>
          <div className="kpi"><div className="kpi-label muted small">TTĐB khâu nhập khẩu trong kỳ</div><b style={{ fontSize: 18 }}>{fmtMoney(data.import_excise)}</b>
            <div className="muted small">tham khảo khi khấu trừ</div></div>
        </div>
      )}
      <div style={{ height: 240, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={data?.items ?? []} columns={itemCols} rowKey={(r) => `${r.item_code}-${r.rate}`} totalsOnTop loading={loading} storageKey="tax/excise.items"
          exportName={`To khai TTDB ${params.from}_${params.to}`} emptyText="Không có hàng hoá, dịch vụ chịu thuế TTĐB trong kỳ" />
      </div>
      <div className="panel-title">Bảng kê hoá đơn</div>
      <DataGrid rows={data?.invoices ?? []} columns={invCols} rowKey={(r) => `${r.voucher_id}-${r.item_code}-${r.rate}-${r.quantity}`} totalsOnTop
        onOpen={(r) => openTradeVoucher(r.voucher_type, r.voucher_id)} storageKey="tax/excise.invoices"
        exportName={`Bang ke TTDB xuat khau ${params.from}_${params.to}`} emptyText="Không có hoá đơn chịu thuế TTĐB / xuất khẩu" />
      {data && <div className="muted small fs-note">{data.note}</div>}
    </ReportFrame>
  );
}
