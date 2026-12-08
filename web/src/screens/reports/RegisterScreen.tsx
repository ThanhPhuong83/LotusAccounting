import { useEffect, useMemo, useState } from 'react';
import { Printer } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, type ComboOption } from '../../components/inputs';
import { useCatalog } from '../../lib/catalog';
import { takeDrill } from '../../lib/drill';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { fmtDate } from '../../lib/format';
import { printVoucher } from '../printVoucher';
import { openTradeVoucher, TRADE_TYPES } from '../trade/tradeTypes';
import { SYSTEM_VOUCHER_TYPES, VOUCHER_TYPES } from '../voucherTypes';
import { ReportFrame, presetRange, useReport, type Range } from './ReportFrame';

type Row = {
  voucher_date: string; posting_date: string; voucher_type: string; voucher_no: string; voucher_id: number;
  partner_code: string | null; partner_name: string | null; description: string | null; account: string; contra_account: string;
  debit: number; credit: number; currency: string; job_code: string | null;
};
type Params = Range & { account: string; contra: string; type: string; partner_id: number | null; job_id: number | null };

/** Bảng kê chứng từ: mọi dòng sổ cái trong kỳ, lọc thêm theo TK / TK đối ứng / loại chứng từ. */
export function RegisterScreen() {
  const [params, setParams] = useState<Params>(() => ({
    ...presetRange('year'), account: '', contra: '', type: '', partner_id: null, job_id: null, ...(takeDrill<Partial<Params>>('gl/register') ?? {}),
  }));
  const partners = useCatalog('partners');
  const jobs = useCatalog('jobs');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const { data, loading, ranAt, run } = useReport(() =>
    get<Row[]>('/reports/voucher-register', {
      from: params.from, to: params.to, account: params.account, contra: params.contra, type: params.type,
      partnerId: params.partner_id ?? undefined, jobId: params.job_id ?? undefined,
    }),
  );
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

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
      loading={loading}
      ranAt={ranAt}
      extra={
        <>
          <label className="tb-field">TK <input className="inp w-80" value={params.account} placeholder="vd 131" onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>
          <label className="tb-field">TK đ.ứng <input className="inp w-80" value={params.contra} onChange={(e) => setParams({ ...params, contra: e.target.value.trim() })} /></label>
          <label className="tb-field">Đối tượng <span style={{ width: 150 }}><Combo value={params.partner_id ? String(params.partner_id) : null} options={partnerOpts} allowClear dropdownWidth={380} onChange={(v) => setParams({ ...params, partner_id: v ? Number(v) : null })} /></span></label>
          <label className="tb-field">Vụ việc <span style={{ width: 130 }}><Combo value={params.job_id ? String(params.job_id) : null} options={jobOpts} allowClear dropdownWidth={340} onChange={(v) => setParams({ ...params, job_id: v ? Number(v) : null })} /></span></label>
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
        <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · chỉ gồm chứng từ đã ghi sổ</div>
      </div>
      <DataGrid
        rows={data ?? []}
        columns={columns}
        rowKey={(r) => `${r.voucher_id}-${r.account}-${r.contra_account}-${r.debit}-${r.credit}-${r.description}`}
        totalsOnTop
        loading={loading}
        onOpen={print}
        rowMenu={(r) => [{ label: `In chứng từ ${r.voucher_no}`, icon: <Printer size={14} />, onClick: () => print(r) }]}
        storageKey="register"
        exportName={`Bang ke chung tu ${params.from}_${params.to}`}
      />
    </ReportFrame>
  );
}
