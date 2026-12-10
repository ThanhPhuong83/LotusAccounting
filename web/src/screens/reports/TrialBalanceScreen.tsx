import { useEffect, useMemo, useState } from 'react';
import { BookOpenText, Columns2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { get } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate } from '../../lib/format';
import { ReportFrame, presetRange, useReport, type Range } from './ReportFrame';

type TbRow = {
  code: string; name: string; level: number; is_detail: boolean;
  opening_debit: number; opening_credit: number; period_debit: number; period_credit: number; closing_debit: number; closing_credit: number;
};
type Params = Range & { level: number; show_zero: boolean };
const KEYS = ['opening_debit', 'opening_credit', 'period_debit', 'period_credit', 'closing_debit', 'closing_credit'] as const;

export function TrialBalanceScreen() {
  const [params, setParams] = useState<Params>({ ...presetRange('year'), level: 99, show_zero: false });
  const { data, loading, ranAt, run } = useReport(() =>
    get<{ rows: TbRow[]; total: TbRow }>('/reports/trial-balance', { from: params.from, to: params.to, level: params.level, showZero: params.show_zero }),
  );
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const columns = useMemo<Column<TbRow>[]>(
    () => [
      { key: 'code', title: 'Tài khoản', width: 110, render: (r) => <span style={{ paddingLeft: (r.level - 1) * 12 }} className={r.is_detail ? 'link' : 'b'}>{r.code}</span> },
      { key: 'name', title: 'Tên tài khoản', width: 300, cellClass: (r) => (r.is_detail ? undefined : 'b') },
      { key: 'opening_debit', title: 'Dư Nợ đầu kỳ', type: 'money', width: 140, total: true },
      { key: 'opening_credit', title: 'Dư Có đầu kỳ', type: 'money', width: 140, total: true },
      { key: 'period_debit', title: 'Phát sinh Nợ', type: 'money', width: 140, total: true },
      { key: 'period_credit', title: 'Phát sinh Có', type: 'money', width: 140, total: true },
      { key: 'closing_debit', title: 'Dư Nợ cuối kỳ', type: 'money', width: 140, total: true },
      { key: 'closing_credit', title: 'Dư Có cuối kỳ', type: 'money', width: 140, total: true },
    ],
    [],
  );

  const totals = useMemo(() => (data ? Object.fromEntries(KEYS.map((k) => [k, data.total[k]])) : undefined), [data]);
  const balanced = data && KEYS.every((_, i) => i % 2 === 1 || Math.abs(data.total[KEYS[i]] - data.total[KEYS[i + 1]]) < 0.5);
  const openLedger = (r: TbRow) => drillTo('gl/account-ledger', { account: r.code, from: params.from, to: params.to });

  return (
    <ReportFrame
      screenKey="gl/trial-balance"
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={
        <>
          <label className="tb-field">
            Cấp TK
            <select className="inp tb-select" value={params.level} onChange={(e) => setParams({ ...params, level: Number(e.target.value) })}>
              <option value={99}>Tất cả</option>
              <option value={1}>Cấp 1</option>
              <option value={2}>Đến cấp 2</option>
              <option value={3}>Đến cấp 3</option>
            </select>
          </label>
          <label className="tb-field fld-check">
            <input type="checkbox" checked={params.show_zero} onChange={(e) => setParams({ ...params, show_zero: e.target.checked })} /> Hiện TK không số liệu
          </label>
        </>
      }
    >
      <div className="report-head">
        <h2>BẢNG CÂN ĐỐI PHÁT SINH CÁC TÀI KHOẢN</h2>
        <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)}</div>
        {data && (
          <span className={'badge ' + (balanced ? 'badge-ok' : 'badge-err')}>
            {balanced ? 'Cân đối: tổng Nợ = tổng Có ở cả ba cặp cột' : 'Chưa cân đối — kiểm tra số dư đầu kỳ'}
          </span>
        )}
      </div>
      <DataGrid
        rows={data?.rows ?? []}
        columns={columns}
        rowKey={(r) => r.code}
        externalTotals={totals}
        totalsOnTop
        loading={loading}
        onOpen={openLedger}
        rowMenu={(r) => [{ label: `Xem sổ chi tiết TK ${r.code}`, icon: <BookOpenText size={14} />, onClick: () => openLedger(r) },
          { label: `Xem sổ chữ T của TK ${r.code}`, icon: <Columns2 size={14} />, onClick: () => drillTo('gl/t-account', { account: r.code, from: params.from, to: params.to }) }]}
        rowClass={(r) => (r.level === 1 ? 'row-level1' : undefined)}
        storageKey="trial-balance"
        exportName={`Bang can doi phat sinh ${params.from}_${params.to}`}
        defaultPageSize={500}
        emptyText="Không có số liệu trong kỳ"
      />
    </ReportFrame>
  );
}
