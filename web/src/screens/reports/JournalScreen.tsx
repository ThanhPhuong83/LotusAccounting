import { useEffect, useMemo, useState } from 'react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { get } from '../../lib/api';
import { fmtDate } from '../../lib/format';
import { ReportFrame, presetRange, useReport, type Range } from './ReportFrame';

type Row = {
  posting_date: string; voucher_date: string; voucher_type: string; voucher_no: string; voucher_id: number;
  description: string | null; debit_account: string; credit_account: string; amount: number; partner_code: string | null;
};

export function JournalScreen() {
  const [params, setParams] = useState<Range>(presetRange('month'));
  const { data, loading, ranAt, run } = useReport(() => get<Row[]>('/reports/general-journal', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const columns = useMemo<Column<Row>[]>(
    () => [
      { key: 'posting_date', title: 'Ngày ghi sổ', type: 'date', width: 96 },
      { key: 'voucher_no', title: 'Số chứng từ', width: 120 },
      { key: 'voucher_date', title: 'Ngày CT', type: 'date', width: 92 },
      { key: 'description', title: 'Diễn giải', width: 340 },
      { key: 'debit_account', title: 'TK Nợ', width: 80, align: 'center' },
      { key: 'credit_account', title: 'TK Có', width: 80, align: 'center' },
      { key: 'amount', title: 'Số tiền', type: 'money', width: 150, total: true },
      { key: 'partner_code', title: 'Mã đối tượng', width: 110 },
    ],
    [],
  );

  return (
    <ReportFrame screenKey="gl/general-journal" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>SỔ NHẬT KÝ CHUNG</h2>
        <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)}</div>
      </div>
      <DataGrid
        rows={data ?? []}
        columns={columns}
        rowKey={(r) => `${r.voucher_id}-${r.debit_account}-${r.credit_account}-${r.amount}-${r.description}`}
        loading={loading}
        storageKey="journal"
        exportName={`So nhat ky chung ${params.from}_${params.to}`}
        defaultPageSize={100}
      />
    </ReportFrame>
  );
}
