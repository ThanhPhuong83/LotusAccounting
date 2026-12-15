import { useMemo, useState } from 'react';
import { DataGrid, gridParams, type Column, type GridPageResult } from '../../components/DataGrid';
import { get } from '../../lib/api';
import { fmtDate } from '../../lib/format';
import { openVoucher } from '../cash/CashScreens';
import { ReportFrame, presetRange, useRemoteGrid, type Range } from './ReportFrame';

type Row = {
  key: string; posting_date: string; voucher_date: string; voucher_type: string; voucher_no: string; voucher_id: number;
  description: string | null; debit_account: string; credit_account: string; amount: number; partner_code: string | null;
};

export function JournalScreen() {
  const [params, setParams] = useState<Range>(presetRange('month'));
  // Phân trang phía máy chủ (một năm có thể vài trăm nghìn dòng).
  const { remote, run, ranAt, ran } = useRemoteGrid(params, (p, g) =>
    get<GridPageResult<Row>>('/reports/general-journal', { from: p.from, to: p.to, ...gridParams(g) }));

  const columns = useMemo<Column<Row>[]>(
    () => [
      { key: 'posting_date', title: 'Ngày ghi sổ', type: 'date', width: 96 },
      { key: 'voucher_no', title: 'Số chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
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
    <ReportFrame screenKey="gl/general-journal" params={params} setParams={setParams} onRun={run} loading={false} ranAt={ranAt}>
      <div className="report-head">
        <h2>SỔ NHẬT KÝ CHUNG</h2>
        <div className="muted">Từ ngày {fmtDate(ran.from)} đến ngày {fmtDate(ran.to)}</div>
      </div>
      <DataGrid
        rows={[]}
        remote={remote}
        columns={columns}
        rowKey={(r) => r.key}
        onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
        storageKey="journal"
        exportName={`So nhat ky chung ${ran.from}_${ran.to}`}
        defaultPageSize={100}
      />
    </ReportFrame>
  );
}
