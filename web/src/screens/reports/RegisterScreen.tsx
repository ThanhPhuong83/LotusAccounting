import { useEffect, useMemo, useState } from 'react';
import { Printer } from 'lucide-react';
import { DataGrid, gridParams, type Column, type GridPageResult } from '../../components/DataGrid';
import { Combo, type ComboOption } from '../../components/inputs';
import { useCatalog } from '../../lib/catalog';
import { takeDrill } from '../../lib/drill';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { fmtDate } from '../../lib/format';
import { printVoucher } from '../printVoucher';
import { openTradeVoucher, TRADE_TYPES } from '../trade/tradeTypes';
import { SYSTEM_VOUCHER_TYPES, VOUCHER_TYPES } from '../voucherTypes';
import { ReportFrame, presetRange, useRemoteGrid, type Range } from './ReportFrame';

type Row = {
  key: string; voucher_date: string; posting_date: string; voucher_type: string; voucher_no: string; voucher_id: number;
  partner_code: string | null; partner_name: string | null; description: string | null; account: string; contra_account: string;
  debit: number; credit: number; currency: string; job_code: string | null;
};
type Params = Range & { account: string; contra: string; type: string; partner_id: number | null; job_id: number | null;
  /** Mã thống kê: "g<id>" gồm cả mã con, "<id>" đúng mã đó, "0" không ghi mã. */
  stat: string | null;
  /** Khế ước (chỉ khi mở từ báo cáo tiền vay / tổng hợp khế ước); 0 = chưa ghi khế ước. */
  loan_id: number | null; loan_label?: string };

/** Bảng kê chứng từ: mọi dòng sổ cái trong kỳ, lọc thêm theo TK / TK đối ứng / loại chứng từ. */
export function RegisterScreen() {
  const [params, setParams] = useState<Params>(() => ({
    ...presetRange('year'), account: '', contra: '', type: '', partner_id: null, job_id: null, stat: null, loan_id: null, ...(takeDrill<Partial<Params>>('gl/register') ?? {}),
  }));
  const partners = useCatalog('partners');
  const jobs = useCatalog('jobs');
  const [stats, setStats] = useState<{ id: number; code: string; name: string; parent_id: number | null }[]>([]);
  useEffect(() => { get<typeof stats>('/stat-codes').then(setStats, () => undefined); }, []);
  const partnerOpts = useMemo<ComboOption[]>(() => [{ value: '0', label: '(không đối tượng)' }, ...partners.map((p) => ({ value: String(p.id), code: p.code, label: p.name }))], [partners]);
  const jobOpts = useMemo<ComboOption[]>(() => [{ value: '0', label: '(không vụ việc)' }, ...jobs.map((j) => ({ value: String(j.id), code: j.code, label: j.name }))], [jobs]);
  const statOpts = useMemo<ComboOption[]>(() => [{ value: '0', label: '(không mã thống kê)' }, ...stats.flatMap((s) => (stats.some((k) => k.parent_id === s.id)
    ? [{ value: `g${s.id}`, code: s.code, label: `${s.name} — gồm mã con` }, { value: String(s.id), code: s.code, label: `${s.name} — chỉ mã này` }]
    : [{ value: String(s.id), code: s.code, label: s.name }]))], [stats]);
  // Phân trang phía máy chủ (bảng kê cả năm có thể vài trăm nghìn dòng).
  const { remote, run, ranAt, ran } = useRemoteGrid(params, (p, g) =>
    get<GridPageResult<Row>>('/reports/voucher-register', {
      from: p.from, to: p.to, account: p.account, contra: p.contra, type: p.type,
      partnerId: p.partner_id ?? undefined, jobId: p.job_id ?? undefined, stat: p.stat ?? undefined, loanId: p.loan_id ?? undefined, ...gridParams(g),
    }));

  const columns = useMemo<Column<Row>[]>(
    () => [
      { key: 'voucher_date', title: 'Ngày CT', type: 'date', width: 92 },
      { key: 'voucher_type', title: 'Mã CT', width: 64, align: 'center', render: (r) => <span className="link">{r.voucher_type}</span> },
      { key: 'voucher_no', title: 'Số CT', width: 118 },
      { key: 'partner_code', title: 'Mã khách', width: 100 },
      { key: 'partner_name', title: 'Tên khách', width: 220 },
      { key: 'description', title: 'Diễn giải', width: 260 },
      { key: 'account', title: 'Tài khoản', width: 84, align: 'center' },
      { key: 'contra_account', title: 'TK đối ứng', width: 90, align: 'center' },
      { key: 'debit', title: 'Phát sinh Nợ', type: 'money', width: 130, total: true },
      { key: 'credit', title: 'Phát sinh Có', type: 'money', width: 130, total: true },
      { key: 'job_code', title: 'Vụ việc', width: 90 },
      { key: 'posting_date', title: 'Ngày ghi sổ', type: 'date', width: 96 },
    ],
    [],
  );

  async function print(r: Row) {
    try {
      if (openTradeVoucher(r.voucher_type, r.voucher_id)) return;
      printVoucher(r.voucher_id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <ReportFrame
      screenKey="gl/register"
      params={params}
      setParams={setParams}
      onRun={run}
      loading={false}
      ranAt={ranAt}
      extra={
        <>
          <label className="tb-field">TK <input className="inp w-80" value={params.account} placeholder="vd 131" onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>
          <label className="tb-field">TK đ.ứng <input className="inp w-80" value={params.contra} onChange={(e) => setParams({ ...params, contra: e.target.value.trim() })} /></label>
          <label className="tb-field">Đối tượng <span style={{ width: 150 }}><Combo value={params.partner_id == null ? null : String(params.partner_id)} options={partnerOpts} allowClear dropdownWidth={380} onChange={(v) => setParams({ ...params, partner_id: v === null ? null : Number(v) })} /></span></label>
          <label className="tb-field">Vụ việc <span style={{ width: 130 }}><Combo value={params.job_id == null ? null : String(params.job_id)} options={jobOpts} allowClear dropdownWidth={340} onChange={(v) => setParams({ ...params, job_id: v === null ? null : Number(v) })} /></span></label>
          {(stats.length > 0 || params.stat != null) && <label className="tb-field">Mã thống kê <span style={{ width: 140 }}><Combo value={params.stat} options={statOpts} allowClear dropdownWidth={340} onChange={(v) => setParams({ ...params, stat: v })} /></span></label>}
          {params.loan_id != null && <span className="tb-field">Khế ước <b>{params.loan_label ?? params.loan_id}</b>
            <button className="link-btn" onClick={() => setParams({ ...params, loan_id: null, loan_label: undefined })}>bỏ lọc</button></span>}
          <select className="inp tb-select" value={params.type} onChange={(e) => setParams({ ...params, type: e.target.value })} aria-label="Loại chứng từ">
            <option value="">Mọi loại chứng từ</option>
            {Object.values(VOUCHER_TYPES).map((t) => <option key={t.code} value={t.code}>{t.code} – {t.title}</option>)}
            {Object.values(TRADE_TYPES).map((t) => <option key={t.code} value={t.code}>{t.code} – {t.title}</option>)}
            {Object.values(SYSTEM_VOUCHER_TYPES).map((t) => <option key={t.code} value={t.code}>{t.code} – {t.title}</option>)}
          </select>
        </>
      }
    >
      <div className="report-head">
        <h2>BẢNG KÊ CHỨNG TỪ</h2>
        <div className="muted">Từ ngày {fmtDate(ran.from)} đến ngày {fmtDate(ran.to)} · chỉ gồm chứng từ đã ghi sổ</div>
      </div>
      <DataGrid
        rows={[]}
        remote={remote}
        columns={columns}
        rowKey={(r) => r.key}
        totalsOnTop
        onOpen={print}
        rowMenu={(r) => [{ label: `In chứng từ ${r.voucher_no}`, icon: <Printer size={14} />, onClick: () => print(r) }]}
        storageKey="register"
        exportName={`Bang ke chung tu ${ran.from}_${ran.to}`}
      />
    </ReportFrame>
  );
}
