import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, FileText } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { printVoucher } from '../printVoucher';
import { openTradeVoucher } from '../trade/tradeTypes';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

// ================================================================ Phụ lục giảm thuế GTGT (hàng hoá, dịch vụ 10% áp dụng 8%)

type ItemRow = {
  stt: number; key: string; code: string | null; name: string; unit: string | null; net: number; rate_standard: number; rate_reduced: number;
  vat: number; reduced: number; invoices: number;
};
type InvRow = {
  voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; invoice_no: string | null; invoice_date: string | null;
  partner_name: string | null; tax_code: string | null; net: number; vat: number; reduced: number; manual: boolean;
};
type Data = { rows: ItemRow[]; invoices: InvRow[]; total_net: number; total_vat: number; total_reduced: number; warnings: string[]; note: string };

function openVoucher(type: string, id: number) {
  try {
    if (!openTradeVoucher(type, id)) printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

export function VatReductionScreen() {
  const [params, setParams] = useState<Range>(() => takeDrill<Range>('tax/vat-reduction') ?? presetRange('month'));
  const [view, setView] = useState<'items' | 'invoices'>('items');
  const { data, loading, ranAt, run } = useReport(() => get<Data>('/tax/vat-reduction', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const itemCols = useMemo<Column<ItemRow>[]>(() => [
    { key: 'stt', title: 'STT', width: 90, value: (r) => String(r.stt) },
    { key: 'code', title: 'Mã hàng', width: 90 },
    { key: 'name', title: 'Tên hàng hoá, dịch vụ', width: 216 },
    { key: 'unit', title: 'ĐVT', width: 70 },
    { key: 'net', title: 'Giá trị chưa thuế GTGT', type: 'money', width: 160, total: true },
    { key: 'rate_standard', title: 'Thuế suất quy định', width: 120, value: (r) => `${r.rate_standard}%` },
    { key: 'rate_reduced', title: 'Thuế suất sau giảm', width: 120, value: (r) => `${r.rate_reduced}%` },
    { key: 'reduced', title: 'Thuế GTGT được giảm', type: 'money', width: 150, total: true },
    { key: 'vat', title: 'Thuế 8% đã ghi', type: 'money', width: 130, total: true },
    { key: 'invoices', title: 'Số CT', width: 70, value: (r) => String(r.invoices) },
  ], []);
  const invCols = useMemo<Column<InvRow>[]>(() => [
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số CT', width: 112, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'invoice_no', title: 'Số HĐ', width: 90 },
    { key: 'invoice_date', title: 'Ngày HĐ', type: 'date', width: 90 },
    { key: 'partner_name', title: 'Người mua', width: 190 },
    { key: 'tax_code', title: 'MST', width: 110 },
    { key: 'net', title: 'Giá trị chưa thuế (8%)', type: 'money', width: 150, total: true },
    { key: 'vat', title: 'Thuế GTGT 8%', type: 'money', width: 130, total: true },
    { key: 'reduced', title: 'Thuế được giảm', type: 'money', width: 130, total: true },
    { key: 'manual', title: 'Nguồn', width: 140, value: (r) => (r.voucher_type === 'TL' ? 'Hàng trả lại' : r.manual ? 'Dòng thuế ghi tay' : 'Hoá đơn bán') },
  ], []);
  const name = `Phu luc giam thue GTGT ${params.from}_${params.to}`;

  return (
    <ReportFrame screenKey="tax/vat-reduction" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={
        <div className="seg">
          <button className={view === 'items' ? 'on' : ''} onClick={() => setView('items')}>Theo mặt hàng</button>
          <button className={view === 'invoices' ? 'on' : ''} onClick={() => setView('invoices')}>Theo chứng từ</button>
        </div>
      }
      actions={<button className="btn" onClick={() => drillTo('tax/vat-return', { from: params.from, to: params.to })}><FileText size={14} /> Tờ khai 01/GTGT</button>}>
      <div className="report-head">
        <h2>PHỤ LỤC GIẢM THUẾ GIÁ TRỊ GIA TĂNG (bản nháp)</h2>
        <div className="muted">
          Kỳ từ {fmtDate(params.from)} đến {fmtDate(params.to)} · hàng hoá, dịch vụ thuế suất 10% áp dụng 8% · giá trị chưa thuế {fmtMoney(data?.total_net ?? 0)} ·
          thuế được giảm <b>{fmtMoney(data?.total_reduced ?? 0)}</b>
        </div>
      </div>
      {data?.warnings.map((w) => <div key={w} className="check-strip warn"><AlertTriangle size={14} /> {w}</div>)}
      {view === 'items' ? (
        <DataGrid rows={data?.rows ?? []} columns={itemCols} rowKey={(r) => r.key} totalsOnTop loading={loading}
          storageKey="tax/vat-reduction" exportName={name} emptyText="Không có hàng hoá, dịch vụ bán thuế suất 8% trong kỳ" />
      ) : (
        <DataGrid rows={data?.invoices ?? []} columns={invCols} rowKey={(r) => r.voucher_id} totalsOnTop loading={loading}
          onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
          storageKey="tax/vat-reduction-invoices" exportName={name + ' - chung tu'} emptyText="Không có chứng từ thuế suất 8% trong kỳ" />
      )}
      {data && <div className="muted small fs-note">{data.note} Thuế được giảm = giá trị chưa thuế × 2% (20% của mức thuế suất 10%); hàng bán bị trả lại trừ vào kỳ lập phụ lục.
        Hàng hoá, dịch vụ không thuộc diện giảm (viễn thông, tài chính, ngân hàng, bảo hiểm, bất động sản, kim loại, khai khoáng, hàng chịu thuế tiêu thụ
        đặc biệt, công nghệ thông tin…) vẫn phải xuất hoá đơn 10%.</div>}
    </ReportFrame>
  );
}
