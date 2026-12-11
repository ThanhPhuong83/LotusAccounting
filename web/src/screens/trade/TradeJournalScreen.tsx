import { useEffect, useMemo, useState } from 'react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { get } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { openVoucher } from '../cash/CashScreens';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

type Row = {
  posting_date: string; voucher_date: string; voucher_id: number; voucher_type: string; voucher_no: string; invoice_no: string | null;
  description: string | null; partner_code: string | null; partner_name: string | null; contra_account: string; amount: number;
  goods: number; material: number; finished: number; service: number; other_account: string | null; other_amount: number;
};
type Result = { account: string; rows: Row[]; by_contra: { account: string; amount: number }[]; total: number };

/**
 * Sổ nhật ký mua hàng (S03a3-DN) / bán hàng (S03a4-DN): nghiệp vụ mua chịu (Có 331) / bán chịu (Nợ 131) lấy từ sổ cái, chia cột theo TK đối ứng
 * như mẫu sổ; mua / bán trả tiền ngay nằm ở sổ nhật ký chi / thu tiền.
 */
export function TradeJournalScreen({ kind }: { kind: 'sale' | 'purchase' }) {
  const sale = kind === 'sale';
  const [params, setParams] = useState<Range & { account: string }>({ ...presetRange('month'), account: sale ? '131' : '331' });
  const { data, loading, ranAt, run } = useReport(() => get<Result>('/reports/trade-journal', { ...params, kind }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const rows = useMemo(() => (data?.rows ?? []).map((r) => ({ ...r, key: `${r.voucher_id}-${r.contra_account}` })), [data]);
  const columns = useMemo<Column<Row & { key: string }>[]>(() => {
    const head: Column<Row & { key: string }>[] = [
      { key: 'posting_date', title: 'Ngày ghi sổ', type: 'date', width: 92 },
      { key: 'voucher_no', title: 'Số chứng từ', width: 116, render: (r) => <span className="link">{r.voucher_no}</span> },
      { key: 'voucher_date', title: 'Ngày chứng từ', type: 'date', width: 96 },
      { key: 'invoice_no', title: 'Số hoá đơn', width: 90 },
      { key: 'description', title: 'Diễn giải', width: 230 },
      { key: 'partner_name', title: sale ? 'Người mua' : 'Người bán', width: 180 },
    ];
    const other: Column<Row & { key: string }>[] = [
      { key: 'other_account', title: 'TK khác — số hiệu', width: 90, align: 'center' },
      { key: 'other_amount', title: 'TK khác — số tiền', type: 'money', width: 124, total: true },
    ];
    const debt: Column<Row & { key: string }> = {
      key: 'amount', title: sale ? 'Phải thu người mua (ghi Nợ)' : 'Phải trả người bán (ghi Có)', type: 'money', width: 140, total: true,
    };
    return sale
      ? [...head, debt,
        { key: 'goods', title: 'Doanh thu hàng hoá', type: 'money', width: 128, total: true },
        { key: 'finished', title: 'Doanh thu thành phẩm', type: 'money', width: 128, total: true },
        { key: 'service', title: 'Doanh thu dịch vụ', type: 'money', width: 128, total: true }, ...other]
      : [...head,
        { key: 'goods', title: 'Hàng hoá (Nợ 156)', type: 'money', width: 128, total: true },
        { key: 'material', title: 'Nguyên liệu, vật liệu (Nợ 152)', type: 'money', width: 136, total: true }, ...other, debt];
  }, [sale]);
  return (
    <ReportFrame screenKey={`${kind}/journal`} params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<label className="tb-field">TK {sale ? 'phải thu' : 'phải trả'} <input className="inp w-80" value={params.account}
        onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>}>
      <div className="report-head">
        <h2>{sale ? 'SỔ NHẬT KÝ BÁN HÀNG' : 'SỔ NHẬT KÝ MUA HÀNG'}</h2>
        <div className="muted">
          Mẫu {sale ? 'S03a4-DN' : 'S03a3-DN'} · TK {data?.account ?? params.account} · từ {fmtDate(params.from)} đến {fmtDate(params.to)} ·
          {sale ? ' bán chịu (Nợ 131); bán thu tiền ngay xem Sổ nhật ký thu tiền' : ' mua chịu (Có 331); mua trả tiền ngay xem Sổ nhật ký chi tiền'} ·
          Tổng <b>{fmtMoney(data?.total ?? 0)}</b>
        </div>
      </div>
      {data && data.by_contra.length > 0 && (
        <div className="check-strip ok journal-contra">
          <b>{sale ? 'Ghi Có' : 'Ghi Nợ'} theo TK:</b>
          {data.by_contra.map((c) => <span key={c.account}>{c.account}: <b>{fmtMoney(c.amount)}</b></span>)}
        </div>
      )}
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key} totalsOnTop loading={loading} onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
        storageKey={`${kind}-journal`} exportName={`So nhat ky ${sale ? 'ban' : 'mua'} hang ${params.from}_${params.to}`}
        emptyText={sale ? 'Không có nghiệp vụ bán chịu' : 'Không có nghiệp vụ mua chịu'} />
    </ReportFrame>
  );
}
