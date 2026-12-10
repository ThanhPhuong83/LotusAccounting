import { useEffect, useMemo, useState } from 'react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { fmtDate } from '../../lib/format';
import { ReportFrame, presetRange, type Range } from './ReportFrame';

type Row = { id: number; code: string; name: string; level: number; has_children: boolean; total: number; own: number; by_month: Record<string, number> };
type Data = { months: string[]; rows: Row[]; unassigned: number; unassigned_by_month: Record<string, number>; total: number };
type Params = Range & { accounts: string };
type GridRow = { key: string; code: string; name: string; level: number; bold: boolean; total: number } & Record<string, unknown>;

/** Quản trị phí: chi phí theo khoản mục phí × tháng (phát sinh Nợ − Có của TK chi phí), khoản mục cha cộng dồn khoản mục con, dòng chưa gắn khoản mục. */
export function ExpenseItemReportScreen() {
  const [params, setParams] = useState<Params>({ ...presetRange('year'), accounts: '6,8' });
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [ranAt, setRanAt] = useState<Date | null>(null);
  async function run() {
    setLoading(true);
    try {
      setData(await get<Data>('/reports/expense-items', { from: params.from, to: params.to, accounts: params.accounts }));
      setRanAt(new Date());
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => { void run(); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  const rows = useMemo<GridRow[]>(() => {
    if (!data) return [];
    const r: GridRow[] = data.rows.map((x) => ({ key: String(x.id), code: x.code, name: x.name, level: x.level, bold: x.has_children, total: x.total, ...x.by_month }));
    if (data.unassigned) r.push({ key: 'none', code: '—', name: 'Chưa gắn khoản mục phí', level: 1, bold: false, total: data.unassigned, ...data.unassigned_by_month });
    return r;
  }, [data]);
  const columns = useMemo<Column<GridRow>[]>(() => [
    { key: 'code', title: 'Mã', width: 120, render: (r) => <span style={{ paddingLeft: (r.level - 1) * 12 }} className={r.bold ? 'b' : undefined}>{r.code}</span> },
    { key: 'name', title: 'Khoản mục phí', width: 260, cellClass: (r) => (r.bold ? 'b' : undefined) },
    ...(data?.months ?? []).map((m): Column<GridRow> => ({ key: m, title: `T${m.slice(5)}/${m.slice(0, 4)}`, type: 'money', width: 120 })),
    { key: 'total', title: 'Cộng', type: 'money', width: 140, cellClass: () => 'b' },
  ], [data]);
  return (
    <ReportFrame screenKey="gl/expense-report" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<label className="tb-field">TK chi phí <input className="inp" style={{ width: 90 }} value={params.accounts} title="Các tiền tố TK, cách nhau dấu phẩy" onChange={(e) => setParams({ ...params, accounts: e.target.value })} /></label>}>
      <div className="report-head">
        <h2>CHI PHÍ THEO KHOẢN MỤC PHÍ</h2>
        <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · TK {params.accounts} · tổng {data ? data.total.toLocaleString('vi-VN') : ''}</div>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key} loading={loading} storageKey="expense-report" defaultPageSize={500}
        exportName={`Chi phi theo khoan muc ${params.from}_${params.to}`} emptyText="Không có chi phí trong kỳ" />
    </ReportFrame>
  );
}
