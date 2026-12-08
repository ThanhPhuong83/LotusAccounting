import { useEffect, useMemo, useState } from 'react';
import { BookOpenText, Printer } from 'lucide-react';
import { printDebtConfirmation } from './DebtSettlementScreens';
import { GroupFilter } from '../ar/ReceivableScreens';
import { DataGrid, type Column } from '../../components/DataGrid';
import { get } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate } from '../../lib/format';
import { ReportFrame, presetRange, useReport, type Range } from './ReportFrame';

type Row = {
  partner_id: number | null; partner_code: string | null; partner_name: string; tax_code: string | null;
  opening_debit: number; opening_credit: number; period_debit: number; period_credit: number; closing_debit: number; closing_credit: number;
};
type Params = Range & { account: string; groupId: number | null };

/** Tổng hợp công nợ theo đối tượng: 131 phải thu, 331 phải trả (đổi được sang 141, 1388, 3388…). */
export function PartnerBalanceScreen({ screenKey, account }: { screenKey: string; account: string }) {
  const [params, setParams] = useState<Params>({ ...presetRange('year'), account, groupId: null });
  const { data, loading, ranAt, run } = useReport(() => get<Row[]>('/reports/partner-balances', { account: params.account, from: params.from, to: params.to, groupId: params.groupId ?? undefined }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const columns = useMemo<Column<Row>[]>(
    () => [
      { key: 'partner_code', title: 'Mã đối tượng', width: 110, render: (r) => <span className="link">{r.partner_code}</span> },
      { key: 'partner_name', title: 'Tên đối tượng', width: 280 },
      { key: 'tax_code', title: 'Mã số thuế', width: 110 },
      { key: 'group_name', title: 'Nhóm', width: 130 },
      { key: 'opening_debit', title: 'Dư Nợ đầu kỳ', type: 'money', width: 130, total: true },
      { key: 'opening_credit', title: 'Dư Có đầu kỳ', type: 'money', width: 130, total: true },
      { key: 'period_debit', title: 'Phát sinh Nợ', type: 'money', width: 130, total: true },
      { key: 'period_credit', title: 'Phát sinh Có', type: 'money', width: 130, total: true },
      { key: 'closing_debit', title: 'Dư Nợ cuối kỳ', type: 'money', width: 130, total: true },
      { key: 'closing_credit', title: 'Dư Có cuối kỳ', type: 'money', width: 130, total: true },
    ],
    [],
  );

  const ledgerKey = account.startsWith('33') ? 'ap/ledger' : 'ar/ledger';
  const open = (r: Row) => r.partner_id && drillTo(ledgerKey, { account: params.account, partner_id: r.partner_id, from: params.from, to: params.to });

  return (
    <ReportFrame
      screenKey={screenKey}
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={<>
        <label className="tb-field">
          Tài khoản <input className="inp w-80" value={params.account} onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} />
        </label>
        <GroupFilter value={params.groupId} onChange={(v) => setParams({ ...params, groupId: v })} />
      </>}
    >
      <div className="report-head">
        <h2>TỔNG HỢP CÔNG NỢ {account.startsWith('33') ? 'PHẢI TRẢ' : 'PHẢI THU'}</h2>
        <div className="muted">Tài khoản {params.account} · Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · Bấm đúp một dòng để xem sổ chi tiết</div>
      </div>
      <DataGrid
        rows={data ?? []}
        columns={columns}
        rowKey={(r) => r.partner_id ?? 0}
        totalsOnTop
        loading={loading}
        onOpen={open}
        rowMenu={(r) => [
          { label: 'Xem sổ chi tiết công nợ', icon: <BookOpenText size={14} />, onClick: () => open(r), disabled: !r.partner_id },
          {
            label: 'In biên bản đối chiếu công nợ', icon: <Printer size={14} />, disabled: !r.partner_id || !params.from || !params.to,
            onClick: () => r.partner_id && params.from && params.to && printDebtConfirmation(params.account, r.partner_id, params.from, params.to),
          },
        ]}
        storageKey={'partner-bal.' + screenKey}
        exportName={`Tong hop cong no ${params.account} ${params.from}_${params.to}`}
      />
    </ReportFrame>
  );
}
