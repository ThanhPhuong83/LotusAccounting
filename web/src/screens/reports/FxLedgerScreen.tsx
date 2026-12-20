import { useEffect, useMemo, useState } from 'react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, type ComboOption } from '../../components/inputs';
import { get } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney } from '../../lib/format';
import { openVoucher } from '../cash/CashScreens';
import { ReportFrame, presetRange, useReport, type Range } from './ReportFrame';

type PartnerSum = {
  partner_id: number | null; partner_code: string | null; partner_name: string; open_fc: number; open_vnd: number; debit_fc: number; debit: number;
  credit_fc: number; credit: number; close_fc: number; close_vnd: number;
};
type Row = {
  id: number; posting_date: string; voucher_no: string; voucher_date: string; voucher_id: number; voucher_type: string; description: string | null;
  account: string; contra_account: string | null; partner_code: string | null; partner_name: string | null; rate: number | null;
  debit_fc: number; debit: number; credit_fc: number; credit: number; balance_fc: number; balance_vnd: number;
};
type Data = {
  account: string; account_name: string; currency: string; opening: { fc: number; vnd: number };
  totals: { debit_fc: number; debit: number; credit_fc: number; credit: number }; closing: { fc: number; vnd: number };
  partners: PartnerSum[]; rows: Row[];
};
type Params = Range & { account: string; currency: string | null };

/**
 * Sổ theo nguyên tệ: S32-DN (thanh toán với người mua / người bán bằng ngoại tệ — 131 / 331), S33-DN (theo dõi thanh toán bằng ngoại tệ — TK bất kỳ),
 * tiền mặt / tiền gửi ngoại tệ (1112 / 1122). Bảng trên: tổng hợp theo đối tượng; chọn đối tượng xem chi tiết (tỷ giá, nguyên tệ, quy đổi, số dư luỹ kế).
 */
export function FxLedgerScreen({ screenKey, defaultAccount, title, form }: { screenKey: string; defaultAccount: string; title: string; form: string }) {
  const accounts = useCatalog('accounts');
  const currencies = useCatalog('currencies');
  const [params, setParams] = useState<Params>({ ...presetRange('year'), account: defaultAccount, currency: null });
  const [used, setUsed] = useState<string[]>([]);
  const [partner, setPartner] = useState<PartnerSum | null>(null);
  const { data, loading, ranAt, run } = useReport(() => get<Data>('/reports/fx-ledger', {
    account: params.account, currency: params.currency ?? '', from: params.from, to: params.to, partnerId: partner?.partner_id ?? undefined,
  }));
  // Loại tiền có trên TK: chọn sẵn loại đầu tiên.
  useEffect(() => {
    get<string[]>('/reports/fx-ledger/currencies', { account: params.account }).then((c) => {
      setUsed(c);
      setParams((p) => (p.currency && (c.length === 0 || c.includes(p.currency)) ? p : { ...p, currency: c[0] ?? p.currency }));
    }, () => undefined);
  }, [params.account]);
  useEffect(() => {
    if (params.currency) void run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [params.currency, partner]);
  const accOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_active && /^(11|12|13|14|22|24|33|34|35)/.test(a.code))
    .map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const curOpts = useMemo<ComboOption[]>(() => currencies.filter((c) => c.code.trim() !== 'VND')
    .map((c) => ({ value: c.code.trim(), code: c.code.trim(), label: c.name + (used.includes(c.code.trim()) ? '' : ' (chưa có phát sinh)') })), [currencies, used]);
  const cur = data?.currency ?? params.currency ?? '';
  const curLabel = cur || 'ngoại tệ';   // chưa chọn loại tiền: tiêu đề cột không để "()" trống
  const fcDec = 2;

  const sumCols = useMemo<Column<PartnerSum>[]>(() => [
    { key: 'partner_code', title: 'Mã đối tượng', width: 100 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 220 },
    { key: 'open_fc', title: `Đầu kỳ (${curLabel})`, type: 'money', decimals: fcDec, width: 120, total: true },
    { key: 'open_vnd', title: 'Đầu kỳ (VNĐ)', type: 'money', width: 128, total: true },
    { key: 'debit_fc', title: `PS Nợ (${curLabel})`, type: 'money', decimals: fcDec, width: 120, total: true },
    { key: 'debit', title: 'PS Nợ (VNĐ)', type: 'money', width: 128, total: true },
    { key: 'credit_fc', title: `PS Có (${curLabel})`, type: 'money', decimals: fcDec, width: 120, total: true },
    { key: 'credit', title: 'PS Có (VNĐ)', type: 'money', width: 128, total: true },
    { key: 'close_fc', title: `Cuối kỳ (${curLabel})`, type: 'money', decimals: fcDec, width: 120, total: true },
    { key: 'close_vnd', title: 'Cuối kỳ (VNĐ)', type: 'money', width: 128, total: true },
  ], [cur]);
  const rowCols = useMemo<Column<Row>[]>(() => [
    { key: 'posting_date', title: 'Ngày ghi sổ', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 112, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'voucher_date', title: 'Ngày CT', type: 'date', width: 88 },
    { key: 'description', title: 'Diễn giải', width: 220 },
    ...(partner ? [] : [{ key: 'partner_name', title: 'Đối tượng', width: 160 } as Column<Row>]),
    { key: 'contra_account', title: 'TK đối ứng', width: 80, align: 'center' },
    { key: 'rate', title: 'Tỷ giá', type: 'money', decimals: 2, width: 96 },
    { key: 'debit_fc', title: `Nợ (${curLabel})`, type: 'money', decimals: fcDec, width: 110, total: true },
    { key: 'debit', title: 'Nợ (VNĐ)', type: 'money', width: 124, total: true },
    { key: 'credit_fc', title: `Có (${curLabel})`, type: 'money', decimals: fcDec, width: 110, total: true },
    { key: 'credit', title: 'Có (VNĐ)', type: 'money', width: 124, total: true },
    { key: 'balance_fc', title: `Số dư (${curLabel})`, type: 'money', decimals: fcDec, width: 116 },
    { key: 'balance_vnd', title: 'Số dư (VNĐ)', type: 'money', width: 128 },
  ], [cur, partner]);

  return (
    <ReportFrame screenKey={screenKey} params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <label className="tb-field">Tài khoản <span style={{ width: 170, display: 'inline-block' }}>
          <Combo value={params.account} options={accOpts} showValue dropdownWidth={360}
            onChange={(v) => { if (v) { setPartner(null); setParams({ ...params, account: v }); } }} /></span></label>
        <label className="tb-field">Loại tiền <span style={{ width: 120, display: 'inline-block' }}>
          <Combo value={params.currency} options={curOpts} showValue dropdownWidth={300} onChange={(v) => setParams({ ...params, currency: v })} /></span></label>
      </>}>
      <div className="report-head">
        <h2>{title}</h2>
        <div className="muted">
          Mẫu {form} · TK {data?.account ?? params.account} {data?.account_name ? `- ${data.account_name}` : ''} · loại tiền {cur || '—'} · từ {fmtDate(params.from)} đến {fmtDate(params.to)}
          {partner && <> · đối tượng <b>{partner.partner_name}</b> <button className="btn btn-sm" onClick={() => setPartner(null)}>Tất cả đối tượng</button></>}
        </div>
        {data && (
          <div className="muted small">
            Đầu kỳ {fmtMoney(data.opening.fc, fcDec)} {cur} / {fmtMoney(data.opening.vnd)} VNĐ · cuối kỳ <b>{fmtMoney(data.closing.fc, fcDec)} {cur}</b> / <b>{fmtMoney(data.closing.vnd)} VNĐ</b>
            {' '}· dòng không có tỷ giá là chênh lệch tỷ giá / đánh giá lại (chỉ VNĐ)
          </div>
        )}
        {!params.currency && <div className="check-strip"><span>Tài khoản chưa có phát sinh ngoại tệ — chọn loại tiền để xem.</span></div>}
      </div>
      <div className="split-top" style={{ flex: 2 }}>
        <DataGrid rows={data?.partners ?? []} columns={sumCols} rowKey={(r) => String(r.partner_id ?? 0)} loading={loading} totalsOnTop
          selectedKey={partner ? String(partner.partner_id ?? 0) : null} onSelect={(r) => setPartner(r ?? null)}
          storageKey={`${screenKey}/partners`} exportName={`So ngoai te ${params.account} ${cur} theo doi tuong`} emptyText="Không có số liệu ngoại tệ" />
      </div>
      <div className="split-bottom" style={{ flex: 3 }}>
        <DataGrid rows={data?.rows ?? []} columns={rowCols} rowKey={(r) => r.id} loading={loading} onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
          storageKey={`${screenKey}/rows`} exportName={`So ngoai te ${params.account} ${cur} ${params.from}_${params.to}`} emptyText="Không có phát sinh trong kỳ" />
      </div>
    </ReportFrame>
  );
}
