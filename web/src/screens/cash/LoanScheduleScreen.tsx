import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, HandCoins, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { useCashOptions } from './CashScreens';
import { REPAYMENT_METHODS } from './loanTypes';

// ================================================================ Lịch trả nợ khế ước vay + trả nợ gốc, lãi

type Plan = {
  seq: number; due_date: string; opening: number; principal: number; interest: number; payment: number; closing: number; principal_left: number;
  status: 'paid' | 'overdue' | 'partial' | 'upcoming';
};
type Data = {
  loan: {
    id: number; code: string; contract_no: string | null; lender_name: string | null; account: string; currency: string; amount: number; interest_rate: number;
    start_date: string | null; end_date: string | null; repayment_method: string; term_months: number | null; payment_day: number | null; accrue_interest: boolean;
  };
  as_of: string; outstanding: number; drawn: number; repaid: number; interest_expense: number; accrued_interest: number; month_interest: number;
  overdue_principal: number; next: { seq: number; due_date: string; principal: number; interest: number } | null;
  plan_total: { principal: number; interest: number }; rows: Plan[]; warnings: string[];
};

const STATUS: Record<Plan['status'], string> = { paid: 'Đã trả', overdue: 'Quá hạn', partial: 'Trả một phần', upcoming: 'Chưa đến hạn' };

export function LoanScheduleScreen() {
  const [loans, setLoans] = useState<ComboOption[]>([]);
  const [loanId, setLoanId] = useState<number | null>(() => takeDrill<{ loan_id: number }>('cash/loan-schedule')?.loan_id ?? null);
  const [asOf, setAsOf] = useState<string | null>(isoToday());
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [repay, setRepay] = useState(false);

  useEffect(() => {
    get<{ id: number; code: string; contract_no: string | null; lender_name: string | null; is_active: boolean }[]>('/loans').then((l) => {
      setLoans(l.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: [x.contract_no, x.lender_name].filter(Boolean).join(' · ') || x.code })));
      setLoanId((cur) => cur ?? (l.find((x) => x.is_active)?.id ?? null));
    }, (e) => toast(errorText(e), 'error'));
  }, []);
  async function load(id = loanId, d = asOf) {
    if (!id) return;
    setLoading(true);
    try {
      setData(await get<Data>(`/loans/${id}/schedule`, { asOf: d }));
    } catch (e) {
      setData(null);
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loanId]);

  const cols = useMemo<Column<Plan>[]>(() => [
    { key: 'seq', title: 'Kỳ', width: 84, value: (r) => String(r.seq) },
    { key: 'due_date', title: 'Ngày trả', type: 'date', width: 100 },
    { key: 'opening', title: 'Dư nợ đầu kỳ', type: 'money', width: 140 },
    { key: 'principal', title: 'Gốc phải trả', type: 'money', width: 130, total: true },
    { key: 'interest', title: 'Lãi dự kiến', type: 'money', width: 120, total: true },
    { key: 'payment', title: 'Tổng phải trả', type: 'money', width: 130, total: true },
    { key: 'closing', title: 'Dư nợ cuối kỳ', type: 'money', width: 140 },
    { key: 'status', title: 'Tình trạng', width: 120, value: (r) => STATUS[r.status], cellClass: (r) => (r.status === 'overdue' ? 'text-err' : undefined) },
    { key: 'principal_left', title: 'Gốc còn phải trả', type: 'money', width: 130, total: true },
  ], []);
  const kpi = (label: string, v: number, hint?: string, err?: boolean) => (
    <div className="kpi" style={{ cursor: 'default' }}>
      <div className="kpi-label muted small">{label}</div>
      <b className={err ? 'text-err' : undefined} style={{ fontSize: 18 }}>{fmtMoney(v)}</b>
      {hint && <div className="muted small">{hint}</div>}
    </div>
  );
  const l = data?.loan;

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Khế ước <span style={{ width: 300 }}><Combo value={loanId ? String(loanId) : null} options={loans} showValue dropdownWidth={420}
          onChange={(v) => setLoanId(v ? Number(v) : null)} placeholder="Chọn khế ước vay" /></span></label>
        <label className="tb-field">Đến ngày <span style={{ width: 130 }}><DateInput value={asOf} onChange={setAsOf} /></span></label>
        <button className="btn" disabled={!loanId || loading} onClick={() => load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={!data || !can('voucher.post') || data.loan.currency !== 'VND'} onClick={() => setRepay(true)}>
          <HandCoins size={14} /> Trả nợ vay</button>
      </div>
      <div className="split-fill page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 8, overflow: 'auto' }}>
        {!loans.length && <div className="muted pad">Chưa có khế ước vay — khai ở Tiền › Danh mục › Khế ước vay.</div>}
        {l && data && (
          <>
            <div className="report-head" style={{ flexShrink: 0 }}>
              <h2>LỊCH TRẢ NỢ KHẾ ƯỚC {l.code}</h2>
              <div className="muted">
                {l.lender_name ?? ''}{l.contract_no ? ` · HĐ ${l.contract_no}` : ''} · vay {fmtMoney(l.amount)} {l.currency} · lãi {fmtMoney(l.interest_rate, 2)}%/năm ·
                {l.start_date ? ` từ ${fmtDate(l.start_date)}` : ''}{l.term_months ? ` · ${l.term_months} tháng` : ''} · {REPAYMENT_METHODS[l.repayment_method]}
                {l.accrue_interest ? ' · trích lãi cuối tháng' : ''}
              </div>
            </div>
            <div className="kpis" style={{ flexShrink: 0 }}>
              {kpi('Dư nợ gốc', data.outstanding, `đến ${fmtDate(data.as_of)} · TK ${l.account}`)}
              {kpi('Gốc quá hạn', data.overdue_principal, undefined, data.overdue_principal > 0)}
              {kpi('Kỳ trả tới', data.next ? data.next.principal + data.next.interest : 0,
                data.next ? `kỳ ${data.next.seq} · ${fmtDate(data.next.due_date)} · gốc ${fmtMoney(data.next.principal)} + lãi ${fmtMoney(data.next.interest)}` : 'không còn kỳ nào')}
              {kpi('Lãi đã trích chưa trả (335)', data.accrued_interest, `lãi tạm tính tháng này ${fmtMoney(data.month_interest)}`)}
            </div>
            {data.warnings.map((w) => <div key={w} className="check-strip warn" style={{ flexShrink: 0 }}><AlertTriangle size={14} /> {w}</div>)}
            <div style={{ flex: 1, minHeight: 280, display: 'flex', flexDirection: 'column' }}>
              <DataGrid rows={data.rows} columns={cols} rowKey={(r) => r.seq} totalsOnTop loading={loading}
                rowClass={(r) => (r.status === 'overdue' ? 'row-overdue' : r.status === 'paid' ? 'muted' : undefined)}
                storageKey="cash/loan-schedule" exportName={`Lich tra no ${l.code}`} emptyText="Chưa lập được lịch trả nợ — xem thông báo phía trên" />
            </div>
            <div className="muted small fs-note">
              Lãi dự kiến tính trên dư nợ theo lịch (trả góp đều: lãi suất / 12; cách khác: số ngày thực tế / 365). Lãi trích cuối tháng (chứng từ LV ở Thực hiện cuối kỳ)
              tính trên dư nợ gốc thực tế từng ngày. Đã vay {fmtMoney(data.drawn)}, đã trả gốc {fmtMoney(data.repaid)}, lãi đã ghi chi phí {fmtMoney(data.interest_expense)}.
            </div>
          </>
        )}
      </div>
      {repay && data && <RepayDialog data={data} onClose={() => setRepay(false)} onDone={() => { setRepay(false); load(); }} />}
    </div>
  );
}

function RepayDialog({ data, onClose, onDone }: { data: Data; onClose: () => void; onDone: () => void }) {
  const { cashOpts, bankOpts } = useCashOptions();
  const suggestPrincipal = Math.min(data.outstanding, data.overdue_principal + (data.next?.principal ?? 0)) || null;
  const [principal, setPrincipal] = useState<number | null>(suggestPrincipal);
  const [interest, setInterest] = useState<number | null>(data.accrued_interest + data.month_interest || null);
  const [cash, setCash] = useState<string | null>('1121');
  const [bankId, setBankId] = useState<number | null>(null);
  // Số gợi ý tính đến ngày đang xem → ngày trả mặc định cũng là ngày đó.
  const [date, setDate] = useState<string | null>(data.as_of.slice(0, 10));
  const [desc, setDesc] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const isBank = !!cash?.startsWith('112');
  const fromAccrued = Math.min(interest ?? 0, Math.max(0, data.accrued_interest));
  async function go() {
    setErr('');
    if (!(principal ?? 0) && !(interest ?? 0)) return setErr('Nhập số gốc hoặc số lãi trả.');
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string }>(`/loans/${data.loan.id}/repay`, {
        date, principal, interest, cash_account: cash, bank_account_id: isBank ? bankId : null, description: desc.trim() || null,
      });
      toast(`Đã lập ${r.voucher_no} — ${fmtMoney((principal ?? 0) + (interest ?? 0))}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Trả nợ vay — khế ước ${data.loan.code}`} onClose={onClose} width={660}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Tổng {fmtMoney((principal ?? 0) + (interest ?? 0))} · {isBank ? 'giấy báo nợ' : 'phiếu chi'} ghi sổ ngay</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Trả gốc (Nợ {data.loan.account})</span><MoneyInput value={principal} onChange={setPrincipal} /></label>
        <label className="fld"><span>Trả lãi</span><MoneyInput value={interest} onChange={setInterest} /></label>
        <label className="fld"><span>Ngày trả</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>TK tiền</span><Combo value={cash} options={cashOpts} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></label>
        {isBank ? <label className="fld span2"><span>Tài khoản ngân hàng</span><Combo value={bankId ? String(bankId) : null} options={bankOpts(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></label>
          : <span className="span2" />}
        <label className="fld span3"><span>Diễn giải</span><input className="inp" value={desc} placeholder={`Trả nợ vay khế ước ${data.loan.code}`} onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      <p className="muted small">
        Dư nợ gốc {fmtMoney(data.outstanding)}. Lãi trả: {fmtMoney(fromAccrued)} trừ vào lãi đã trích (Nợ 335){(interest ?? 0) - fromAccrued > 0 ? `, ${fmtMoney((interest ?? 0) - fromAccrued)} ghi thẳng chi phí (Nợ 635)` : ''}.
        Gợi ý lãi = lãi đã trích chưa trả + lãi tạm tính từ đầu tháng đến ngày đang xem — sửa theo giấy báo của ngân hàng.
      </p>
    </Dialog>
  );
}
