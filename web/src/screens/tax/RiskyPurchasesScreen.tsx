import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { get } from '../../lib/api';
import { openVoucher } from '../cash/CashScreens';
import { fmtDate, fmtMoney } from '../../lib/format';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

type Row = {
  voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; invoice_series: string | null; invoice_no: string | null;
  invoice_date: string | null; partner_name: string | null; tax_code: string | null; net: number; vat: number; risk_kind: string; risk_label: string;
  effective_date: string | null; source: string | null; after_notice: boolean;
};
type Data = { rows: Row[]; risky_count: number; vat_after_notice: number; net_after_notice: number };

/** Hoá đơn mua vào (bảng kê thuế GTGT đầu vào) của các NCC trong danh sách rủi ro về thuế. */
export function RiskyPurchasesScreen() {
  const [params, setParams] = useState<Range>(() => presetRange('year'));
  const { data, loading, ranAt, run } = useReport(() => get<Data>('/reports/risky-purchases', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'invoice_date', title: 'Ngày HĐ', type: 'date', width: 90, value: (r) => r.invoice_date ?? r.voucher_date },
    { key: 'invoice_no', title: 'Ký hiệu - số HĐ', width: 140, value: (r) => `${r.invoice_series ? r.invoice_series + '-' : ''}${r.invoice_no ?? ''}` },
    { key: 'partner_name', title: 'Người bán', width: 230 },
    { key: 'tax_code', title: 'MST', width: 115 },
    { key: 'net', title: 'Giá trị chưa thuế', type: 'money', width: 130, total: true },
    { key: 'vat', title: 'Thuế GTGT', type: 'money', width: 115, total: true },
    { key: 'risk_label', title: 'Loại rủi ro', width: 190 },
    { key: 'effective_date', title: 'Ngày thông báo', type: 'date', width: 105 },
    { key: 'after_notice', title: 'Sau ngày TB', width: 90, align: 'center', value: (r) => (r.after_notice ? 'Có' : 'Trước'),
      cellClass: (r) => (r.after_notice ? 'text-err' : undefined) },
    { key: 'voucher_no', title: 'Chứng từ', width: 115, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'source', title: 'Nguồn thông báo', width: 180 },
  ], []);
  return (
    <ReportFrame screenKey="tax/risky-purchases" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      actions={<button className="btn" onClick={() => (window.location.hash = '#/tax/risky-suppliers')}>Danh sách NCC có rủi ro</button>}>
      <div className="report-head">
        <h2>HOÁ ĐƠN MUA VÀO CỦA NHÀ CUNG CẤP CÓ RỦI RO VỀ THUẾ</h2>
        <div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · theo bảng kê thuế GTGT đầu vào · {data?.risky_count ?? 0} MST đang trong danh sách</div>
      </div>
      {data && data.rows.some((r) => r.after_notice) && (
        <div className="check-strip err"><AlertTriangle size={14} /> Hoá đơn lập từ ngày thông báo: giá trị {fmtMoney(data.net_after_notice)}, thuế GTGT
          {' '}{fmtMoney(data.vat_after_notice)} — kiểm tra hồ sơ (hợp đồng, thanh toán qua ngân hàng, giao nhận) trước khi kê khai khấu trừ.</div>
      )}
      <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => `${r.voucher_id}:${r.invoice_no}:${r.vat}`} loading={loading} totalsOnTop
        onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
        storageKey="tax/risky-purchases" exportName={`Hoa don mua NCC rui ro ${params.from}_${params.to}`}
        emptyText={data?.risky_count === 0 ? 'Danh sách NCC có rủi ro đang trống' : 'Không có hoá đơn mua vào của NCC có rủi ro trong kỳ'} />
    </ReportFrame>
  );
}
