import { useCallback, useMemo, useState } from 'react';
import { Printer } from 'lucide-react';
import { DataGrid, gridParams, type Column, type GridQuery } from '../../components/DataGrid';
import { Combo } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { printVoucher } from '../printVoucher';
import { openTradeVoucher } from '../trade/tradeTypes';
import { ReportFrame, presetRange, type Range } from './ReportFrame';

type Row = {
  key: string; posting_date: string | null; voucher_date: string | null; voucher_type: string; voucher_no: string; voucher_id: number;
  description: string | null; account: string; contra_account: string; debit: number; credit: number;
  partner_code: string | null; partner_name: string | null; job_code: string | null; balance: number; opening?: boolean;
};
type Head = { account: string; account_name: string | null; opening: number; total_debit: number; total_credit: number; closing: number };
/** Một trang sổ (phân trang phía máy chủ — sổ TK 131 cả năm có thể vài trăm nghìn dòng): dòng đầu kỳ do máy chủ thêm. */
type Page = Head & { rows: Row[]; total: number; totals: Record<string, number> };
type Params = Range & { account: string | null; partner_id: number | null };

/**
 * Sổ chi tiết theo tài khoản (gồm TK con theo tiền tố). Dùng cho: sổ chi tiết TK, sổ quỹ tiền mặt (111),
 * sổ tiền gửi (112), sổ chi tiết công nợ (131/331 + đối tượng).
 */
/** lockAccountPrefix: các đầu TK được chọn, cách nhau dấu phẩy (vd "131,136,138"). partnerRole: đối tượng có vai trò đó xếp trước — vẫn chọn được
 *  đối tượng khác (vd nhà cung cấp có dư 131 mà không đánh dấu là khách hàng). */
export function LedgerScreen(props: { screenKey: string; defaultAccount: string; lockAccountPrefix?: string; cashBook?: boolean; partnerRole?: 'customer' | 'supplier' }) {
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const [params, setParams] = useState<Params>(() => ({
    ...presetRange('year'), account: props.defaultAccount, partner_id: null,
    ...(takeDrill<Partial<Params>>(props.screenKey) ?? {}),
  }));
  // Lưới lấy từng trang ở máy chủ; "Xem" = tải lại từ trang đầu với tham số đang chọn.
  const [query, setQuery] = useState<{ v: number; account: string | null; from: string | null; to: string | null; partner_id: number | null }>(
    () => ({ v: params.account ? 1 : 0, account: params.account, from: params.from, to: params.to, partner_id: params.partner_id }));
  const [data, setData] = useState<Head | null>(null);
  const [ranAt, setRanAt] = useState<Date | null>(null);
  const run = () => setQuery((q) => ({ v: q.v + 1, account: params.account, from: params.from, to: params.to, partner_id: params.partner_id }));
  const load = useCallback(async (g: GridQuery) => {
    const r = await get<Page>('/reports/account-ledger', { account: query.account, from: query.from, to: query.to, partnerId: query.partner_id, ...gridParams(g) });
    setData(r);
    setRanAt(new Date());
    return { rows: r.rows, total: r.total, totals: r.totals };
  }, [query]);
  const remote = useMemo(() => ({ load, version: query.account ? query.v : 0 }), [load, query]);

  const accountOpts = useMemo(
    () => accounts.filter((a) => !props.lockAccountPrefix || props.lockAccountPrefix.split(',').some((x) => a.code.startsWith(x))).map((a) => ({ value: a.code, label: a.name })),
    [accounts, props.lockAccountPrefix],
  );
  const partnerOpts = useMemo(
    () => {
      const role = (p: (typeof partners)[number]) => (props.partnerRole && p[`is_${props.partnerRole}`] ? 0 : 1);
      return [...partners].sort((a, b) => role(a) - role(b)).map((p) => ({ value: String(p.id), code: p.code, label: p.name }));
    },
    [partners, props.partnerRole],
  );

  const columns = useMemo<Column<Row>[]>(() => {
    const c: Column<Row>[] = [
      { key: 'posting_date', title: 'Ngày ghi sổ', type: 'date', width: 96 },
      { key: 'voucher_no', title: 'Số chứng từ', width: 118, render: (r) => <span className="link">{r.voucher_no}</span> },
      { key: 'voucher_date', title: 'Ngày CT', type: 'date', width: 92 },
      { key: 'description', title: 'Diễn giải', width: 300, cellClass: (r) => (r.opening ? 'b' : undefined) },
      { key: 'account', title: 'TK', width: 70, align: 'center' },
      { key: 'contra_account', title: 'TK đối ứng', width: 90, align: 'center' },
      { key: 'debit', title: props.cashBook ? 'Thu (Nợ)' : 'Phát sinh Nợ', type: 'money', width: 130, total: true },
      { key: 'credit', title: props.cashBook ? 'Chi (Có)' : 'Phát sinh Có', type: 'money', width: 130, total: true },
    ];
    if (props.cashBook) c.push({ key: 'balance', title: 'Tồn', type: 'money', width: 140, cellClass: () => 'b' });
    else {
      c.push({ key: 'bal_d', title: 'Dư Nợ', type: 'money', width: 130, value: (r) => (r.balance > 0 ? r.balance : null) });
      c.push({ key: 'bal_c', title: 'Dư Có', type: 'money', width: 130, value: (r) => (r.balance < 0 ? -r.balance : null) });
    }
    c.push({ key: 'partner_code', title: 'Mã đối tượng', width: 110 });
    c.push({ key: 'partner_name', title: 'Tên đối tượng', width: 220 });
    c.push({ key: 'job_code', title: 'Vụ việc', width: 90 });
    return c;
  }, [props.cashBook]);

  const title = props.cashBook
    ? props.defaultAccount.startsWith('111') ? 'SỔ QUỸ TIỀN MẶT' : 'SỔ TIỀN GỬI NGÂN HÀNG'
    : props.partnerRole ? 'SỔ CHI TIẾT CÔNG NỢ' : 'SỔ CHI TIẾT TÀI KHOẢN';
  const partner = partners.find((p) => p.id === params.partner_id);

  async function print(r: Row) {
    if (!r.voucher_id) return;
    try {
      if (openTradeVoucher(r.voucher_type, r.voucher_id)) return;
      printVoucher(r.voucher_id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <ReportFrame
      screenKey={props.screenKey}
      params={params}
      setParams={setParams}
      onRun={run}
      loading={false}
      ranAt={ranAt}
      extra={
        <>
          <label className="tb-field">
            Tài khoản
            <Combo value={params.account} options={accountOpts} onChange={(v) => setParams({ ...params, account: v })} showValue dropdownWidth={420} className="w-110" />
          </label>
          <label className="tb-field">
            Đối tượng
            <Combo value={params.partner_id ? String(params.partner_id) : null} options={partnerOpts} onChange={(v) => setParams({ ...params, partner_id: v ? Number(v) : null })} allowClear placeholder="Tất cả" dropdownWidth={420} className="w-200" />
          </label>
        </>
      }
    >
      <div className="report-head">
        <h2>{title}</h2>
        <div className="muted">
          Tài khoản {data?.account ?? params.account} {data?.account_name ? `– ${data.account_name}` : ''}
          {partner && ` · Đối tượng: ${partner.code} – ${partner.name}`} · Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)}
        </div>
        {data && (
          <div className="report-kpis">
            <span>Đầu kỳ: <b>{fmtMoney(data.opening)}</b></span>
            <span>{props.cashBook ? 'Tổng thu' : 'PS Nợ'}: <b>{fmtMoney(data.total_debit)}</b></span>
            <span>{props.cashBook ? 'Tổng chi' : 'PS Có'}: <b>{fmtMoney(data.total_credit)}</b></span>
            <span>Cuối kỳ: <b>{fmtMoney(data.closing)}</b> {data.closing < 0 && !props.cashBook && '(dư Có)'}</span>
          </div>
        )}
      </div>
      <DataGrid
        rows={[]}
        remote={remote}
        columns={columns}
        rowKey={(r) => r.key}
        rowClass={(r) => (r.opening ? 'row-level1' : undefined)}
        onOpen={print}
        rowMenu={(r) => (r.voucher_id ? [{ label: `In chứng từ ${r.voucher_no}`, icon: <Printer size={14} />, onClick: () => print(r) }] : [])}
        storageKey={'ledger.' + props.screenKey}
        exportName={`${title} ${params.account} ${params.from}_${params.to}`}
        defaultPageSize={100}
        emptyText={params.account ? 'Bấm Xem để lấy số liệu' : 'Chọn tài khoản'}
      />
    </ReportFrame>
  );
}
