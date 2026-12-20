import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, ClipboardPaste, HandCoins, ListOrdered, Plus, RefreshCw, Trash2, Wand2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { useCashOptions } from './CashScreens';
import { REPAYMENT_METHODS } from './loanTypes';

// ================================================================ Lịch trả nợ khế ước vay + trả nợ gốc, lãi

type Plan = {
  seq: number; due_date: string; opening: number; principal: number; interest: number; payment: number; closing: number; principal_left: number;
  /** Tiền lãi theo lịch chưa trả của kỳ (tiền lãi đã trả trừ dần từ kỳ sớm nhất). */
  interest_left: number;
  status: 'paid' | 'overdue' | 'partial' | 'upcoming';
};
type Data = {
  loan: {
    id: number; code: string; contract_no: string | null; lender_name: string | null; account: string; currency: string; amount: number; interest_rate: number;
    start_date: string | null; end_date: string | null; repayment_method: string; term_months: number | null; payment_day: number | null; accrue_interest: boolean;
    /** Số lẻ của loại tiền khế ước; lãi suất quá hạn (%/năm, mặc định 150% lãi trong hạn). */
    decimals: number; overdue_rate: number; overdue_rate_set: boolean;
    /** Lãi chậm trả trên tiền lãi đến hạn chưa trả (%/năm, ≤ 10); null = không tính. */
    late_interest_rate: number | null;
  };
  /** Số theo loại tiền khế ước (lãi đã ghi chi phí: VND). */
  as_of: string; outstanding: number; drawn: number; repaid: number; interest_expense: number; accrued_interest: number; month_interest: number;
  month_penalty: number; month_late: number;
  /** Lãi tháng đang xem đã ghi chi phí 635 (trích lãi đã chạy / trả lãi thẳng vào chi phí). */
  month_booked: number; overdue_interest: number; overdue_interest_since: string | null; overdue_interest_days: number;
  /** Tiền lãi theo lịch đến hạn tới hết ngày xem còn chưa trả. */
  interest_due: number; overdue_now: number; overdue_since: string | null; overdue_days: number; rate: number | null; outstanding_vnd: number | null;
  /** Khế ước ngoại tệ: dư nợ gốc ghi sổ VND (gồm đánh giá lại cuối kỳ đã ghi) và chênh lệch chưa đánh giá so với tỷ giá ngày xem. */
  book_vnd: number | null; unrealized_fx: number | null;
  overdue_principal: number; next: { seq: number; due_date: string; principal: number; interest: number } | null;
  plan_total: { principal: number; interest: number }; rows: Plan[]; warnings: string[];
};

const STATUS: Record<Plan['status'], string> = { paid: 'Đã trả', overdue: 'Quá hạn', partial: 'Trả một phần', upcoming: 'Chưa đến hạn' };

/** lend: khế ước cho vay (121) — lịch thu nợ, thu gốc / lãi (Có 128x, 1388, 515). */
export function LoanScheduleScreen({ lend = false }: { lend?: boolean }) {
  const [loans, setLoans] = useState<ComboOption[]>([]);
  const [loanId, setLoanId] = useState<number | null>(() => takeDrill<{ loan_id: number }>(lend ? 'cash/lending-schedule' : 'cash/loan-schedule')?.loan_id ?? null);
  const [asOf, setAsOf] = useState<string | null>(isoToday());
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [repay, setRepay] = useState(false);
  const [bank, setBank] = useState(false);

  useEffect(() => {
    get<{ id: number; code: string; contract_no: string | null; lender_name: string | null; is_active: boolean }[]>(lend ? '/lendings' : '/loans').then((l) => {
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

  const dec = data?.loan.decimals ?? 0;
  const fx = !!data && data.loan.currency !== 'VND';
  /** Số theo loại tiền khế ước (ngoại tệ: kèm mã tiền). */
  const fm = (v: number) => (fx ? `${fmtMoney(v, dec)} ${data!.loan.currency}` : fmtMoney(v));
  const cols = useMemo<Column<Plan>[]>(() => [
    { key: 'seq', title: 'Kỳ', width: 84, value: (r) => String(r.seq) },
    { key: 'due_date', title: lend ? 'Ngày thu' : 'Ngày trả', type: 'date', width: 100 },
    { key: 'opening', title: 'Dư nợ đầu kỳ', type: 'money', decimals: dec, width: 140 },
    { key: 'principal', title: lend ? 'Gốc phải thu' : 'Gốc phải trả', type: 'money', decimals: dec, width: 130, total: true },
    { key: 'interest', title: 'Lãi dự kiến', type: 'money', decimals: dec, width: 120, total: true },
    { key: 'payment', title: lend ? 'Tổng phải thu' : 'Tổng phải trả', type: 'money', decimals: dec, width: 130, total: true },
    { key: 'closing', title: 'Dư nợ cuối kỳ', type: 'money', decimals: dec, width: 140 },
    { key: 'status', title: 'Tình trạng', width: 120, value: (r) => STATUS[r.status], cellClass: (r) => (r.status === 'overdue' ? 'text-err' : undefined) },
    { key: 'principal_left', title: lend ? 'Gốc còn phải thu' : 'Gốc còn phải trả', type: 'money', decimals: dec, width: 130, total: true },
    { key: 'interest_left', title: lend ? 'Lãi còn phải thu' : 'Lãi còn phải trả', type: 'money', decimals: dec, width: 130, total: true },
  ], [dec, lend]);
  /** v là chuỗi: hiện nguyên (số VND của khế ước ngoại tệ). */
  const kpi = (label: string, v: number | string, hint?: string, err?: boolean) => (
    <div className="kpi" style={{ cursor: 'default' }}>
      <div className="kpi-label muted small">{label}</div>
      <b className={err ? 'text-err' : undefined} style={{ fontSize: 18 }}>{typeof v === 'string' ? v : fm(v)}</b>
      {hint && <div className="muted small">{hint}</div>}
    </div>
  );
  const l = data?.loan;

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Khế ước <span style={{ width: 300 }}><Combo value={loanId ? String(loanId) : null} options={loans} showValue dropdownWidth={420}
          onChange={(v) => setLoanId(v ? Number(v) : null)} placeholder={lend ? 'Chọn khế ước cho vay' : 'Chọn khế ước vay'} /></span></label>
        <label className="tb-field">Đến ngày <span style={{ width: 130 }}><DateInput value={asOf} onChange={setAsOf} /></span></label>
        <button className="btn" disabled={!loanId || loading} onClick={() => load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!data || !can('cat.edit')} onClick={() => setBank(true)} title="Nhập / dán lịch trả nợ ngân hàng gửi (thay cho lịch tính theo công thức)">
          <ListOrdered size={14} /> Lịch theo ngân hàng</button>
        <button className="btn btn-primary" disabled={!data || !can('voucher.post')} onClick={() => setRepay(true)}>
          <HandCoins size={14} /> {lend ? 'Thu nợ cho vay' : 'Trả nợ vay'}</button>
      </div>
      <div className="split-fill page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 8, overflow: 'auto' }}>
        {!loans.length && <div className="muted pad">{lend ? 'Chưa có khế ước cho vay — khai ở Tiền › Danh mục › Khế ước cho vay.' : 'Chưa có khế ước vay — khai ở Tiền › Danh mục › Khế ước vay.'}</div>}
        {l && data && (
          <>
            <div className="report-head" style={{ flexShrink: 0 }}>
              <h2>{lend ? 'LỊCH THU NỢ KHẾ ƯỚC CHO VAY' : 'LỊCH TRẢ NỢ KHẾ ƯỚC'} {l.code}</h2>
              <div className="muted">
                {l.lender_name ?? ''}{l.contract_no ? ` · HĐ ${l.contract_no}` : ''} · vay {fmtMoney(l.amount, dec)} {l.currency} · lãi {fmtMoney(l.interest_rate, 2)}%/năm
                (quá hạn {fmtMoney(l.overdue_rate, 2)}%{l.overdue_rate_set ? '' : ' = 150%'}
                {l.late_interest_rate ? `; chậm trả lãi ${fmtMoney(l.late_interest_rate, 2)}%` : ''}) ·
                {l.start_date ? ` từ ${fmtDate(l.start_date)}` : ''}{l.term_months ? ` · ${l.term_months} tháng` : ''} · {REPAYMENT_METHODS[l.repayment_method]}
                {l.accrue_interest ? ' · trích lãi cuối tháng' : ''}
              </div>
            </div>
            <div className="kpis" style={{ flexShrink: 0, gridTemplateColumns: 'repeat(auto-fit, minmax(180px, 1fr))' }}>
              {kpi('Dư nợ gốc', data.outstanding, `đến ${fmtDate(data.as_of)} · TK ${l.account}`
                + (fx ? (data.rate ? ` · ≈ ${fmtMoney(data.outstanding_vnd)} VND (tỷ giá ${fmtMoney(data.rate, 2)})` : ' · chưa có tỷ giá') : ''))}
              {fx && kpi('Dư nợ ghi sổ', `${fmtMoney(data.book_vnd ?? 0)} VND`,
                data.unrealized_fx == null ? 'chưa có tỷ giá ngày xem'
                  : data.unrealized_fx === 0 ? 'khớp tỷ giá ngày xem'
                    : `chưa đánh giá ${fmtMoney(data.unrealized_fx)} VND (${data.unrealized_fx > 0 ? 'lỗ' : 'lãi'} tỷ giá ngày xem)`)}
              {kpi('Gốc quá hạn', data.overdue_principal,
                data.overdue_since ? `từ ${fmtDate(data.overdue_since)} (${data.overdue_days} ngày) · lãi quá hạn tháng này ${fm(data.month_penalty)}` : undefined,
                data.overdue_principal > 0)}
              {(data.overdue_interest > 0 || !!l.late_interest_rate) && kpi('Tiền lãi quá hạn', data.overdue_interest,
                data.overdue_interest_since
                  ? `từ ${fmtDate(data.overdue_interest_since)} (${data.overdue_interest_days} ngày) · `
                    + (l.late_interest_rate ? `lãi chậm trả tháng này ${fm(data.month_late)}` : 'khế ước chưa khai lãi chậm trả')
                  : `lãi chậm trả ${fmtMoney(l.late_interest_rate ?? 0, 2)}%/năm`,
                data.overdue_interest > 0)}
              {kpi(lend ? 'Kỳ thu tới' : 'Kỳ trả tới', data.next ? data.next.principal + data.next.interest : 0,
                data.next ? `kỳ ${data.next.seq} · ${fmtDate(data.next.due_date)} · gốc ${fmtMoney(data.next.principal)} + lãi ${fmtMoney(data.next.interest)}` : 'không còn kỳ nào')}
              {kpi(lend ? 'Lãi dự thu chưa thu (1388)' : 'Lãi đã trích chưa trả (335)', data.accrued_interest, `lãi tạm tính tháng này ${fm(data.month_interest + data.month_penalty + data.month_late)}`
                + (data.month_penalty + data.month_late > 0
                  ? ` (gồm ${[data.month_penalty > 0 ? `lãi quá hạn ${fm(data.month_penalty)}` : '', data.month_late > 0 ? `chậm trả lãi ${fm(data.month_late)}` : '']
                    .filter(Boolean).join(', ')})` : '')
                + (data.month_booked > 0 ? ` · đã ghi chi phí tháng này ${fm(data.month_booked)}` : ''))}
            </div>
            {data.warnings.map((w) => <div key={w} className="check-strip warn" style={{ flexShrink: 0 }}><AlertTriangle size={14} /> {w}</div>)}
            <div style={{ flex: 1, minHeight: 280, display: 'flex', flexDirection: 'column' }}>
              <DataGrid rows={data.rows} columns={cols} rowKey={(r) => r.seq} totalsOnTop loading={loading}
                rowClass={(r) => (r.status === 'overdue' ? 'row-overdue' : r.status === 'paid' ? 'muted' : undefined)}
                storageKey="cash/loan-schedule" exportName={`Lich ${lend ? 'thu' : 'tra'} no ${l.code}`} emptyText={`Chưa lập được lịch ${lend ? 'thu' : 'trả'} nợ — xem thông báo phía trên`} />
            </div>
            <div className="muted small fs-note">
              Lãi dự kiến tính trên dư nợ theo lịch (trả góp đều: lãi suất / 12; cách khác: số ngày thực tế / 365). Lãi trích cuối tháng (chứng từ LV ở Thực hiện cuối kỳ)
              tính trên dư nợ gốc thực tế từng ngày, cộng lãi quá hạn = gốc quá hạn từng ngày × (lãi suất quá hạn − lãi suất trong hạn) / 365, cộng lãi chậm trả
              trên tiền lãi = tiền lãi theo lịch đến hạn chưa {lend ? 'thu' : 'trả'} từng ngày × lãi suất chậm trả (khai ở khế ước, tối đa 10%/năm) / 365; tiền lãi đã {lend ? 'thu' : 'trả'} là các khoản
              {lend ? 'thu lãi ghi đúng khế ước (Có 1388 / 515)' : 'trả lãi ghi đúng khế ước (Nợ 335 / 635)'}. {lend ? 'Đã cho vay' : 'Đã vay'} {fm(data.drawn)},
              {lend ? 'đã thu gốc' : 'đã trả gốc'} {fm(data.repaid)}, {lend ? 'lãi đã ghi doanh thu' : 'lãi đã ghi chi phí'} {fmtMoney(data.interest_expense)} VND.{fx ? ' Khế ước ngoại tệ: số theo nguyên tệ; chênh lệch tỷ giá ghi ở bước Đánh giá tỷ giá cuối kỳ, đánh giá riêng từng khế ước (bút toán mang mã khế ước).' : ''}
            </div>
          </>
        )}
      </div>
      {repay && data && <RepayDialog data={data} lend={lend} onClose={() => setRepay(false)} onDone={() => { setRepay(false); load(); }} />}
      {bank && data && <BankScheduleDialog loanId={data.loan.id} onClose={() => setBank(false)} onSaved={() => { setBank(false); load(); }} />}
    </div>
  );
}

function RepayDialog({ data, lend, onClose, onDone }: { data: Data; lend: boolean; onClose: () => void; onDone: () => void }) {
  const { cashOpts, bankOpts } = useCashOptions();
  const banks = useCatalog('bank-accounts');
  const cur = data.loan.currency;
  const fx = cur !== 'VND';
  const dec = data.loan.decimals;
  const fm = (v: number) => (fx ? `${fmtMoney(v, dec)} ${cur}` : fmtMoney(v));
  const suggestPrincipal = Math.min(data.outstanding, data.overdue_principal + (data.next?.principal ?? 0)) || null;
  const [principal, setPrincipal] = useState<number | null>(suggestPrincipal);
  // Lãi gợi ý: lãi đã trích + lãi tạm tính tháng này chưa ghi chi phí, không ít hơn tiền lãi theo lịch đã đến hạn chưa trả.
  const [interest, setInterest] = useState<number | null>(
    Math.max(data.accrued_interest + Math.max(0, data.month_interest + data.month_penalty + data.month_late - data.month_booked), data.interest_due) || null);
  // Khế ước ngoại tệ: trả bằng tiền ngoại tệ (1112 / 1122) theo tỷ giá chứng từ.
  const [cash, setCash] = useState<string | null>(fx ? '1122' : '1121');
  const [rate, setRate] = useState<number | null>(fx ? data.rate : null);
  const cashChoices = fx ? cashOpts.filter((o) => /^(1112|1122)/.test(String(o.value))) : cashOpts;
  const bankChoices = (gl: string | null) => bankOpts(gl).filter((o) => !fx || banks.find((b) => String(b.id) === o.value)?.currency?.trim() === cur);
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
        date, principal, interest, cash_account: cash, bank_account_id: isBank ? bankId : null, description: desc.trim() || null, rate: fx ? rate : null,
      });
      toast(`Đã lập ${r.voucher_no} — ${fm((principal ?? 0) + (interest ?? 0))}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`${lend ? 'Thu nợ cho vay' : 'Trả nợ vay'} — khế ước ${data.loan.code}`} onClose={onClose} width={660}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Tổng {fm((principal ?? 0) + (interest ?? 0))}
        {fx && rate ? ` ≈ ${fmtMoney(Math.round(((principal ?? 0) + (interest ?? 0)) * rate))} VND` : ''} · {lend ? (isBank ? 'giấy báo có' : 'phiếu thu') : (isBank ? 'giấy báo nợ' : 'phiếu chi')} ghi sổ ngay</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>{lend ? `Thu gốc (Có ${data.loan.account})` : `Trả gốc (Nợ ${data.loan.account})`}{fx ? ` — ${cur}` : ''}</span><MoneyInput value={principal} decimals={dec} onChange={setPrincipal} /></label>
        <label className="fld"><span>{lend ? 'Thu lãi' : 'Trả lãi'}{fx ? ` — ${cur}` : ''}</span><MoneyInput value={interest} decimals={dec} onChange={setInterest} /></label>
        <label className="fld"><span>{lend ? 'Ngày thu' : 'Ngày trả'}</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>TK tiền</span><Combo value={cash} options={cashChoices} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></label>
        {isBank ? <label className="fld"><span>Tài khoản ngân hàng</span><Combo value={bankId ? String(bankId) : null} options={bankChoices(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></label>
          : <span />}
        {fx ? <label className="fld" title="Tỷ giá của chứng từ trả nợ; trống = tỷ giá trong danh mục tại ngày trả"><span>Tỷ giá</span>
          <MoneyInput value={rate} decimals={2} onChange={setRate} /></label> : <span />}
        <label className="fld span3"><span>Diễn giải</span><input className="inp" value={desc} placeholder={lend ? `Thu nợ khế ước cho vay ${data.loan.code}` : `Trả nợ vay khế ước ${data.loan.code}`} onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      <p className="muted small">
        {lend
          ? <>Dư nợ gốc {fm(data.outstanding)}. Lãi thu: {fm(fromAccrued)} trừ vào lãi dự thu đã trích (Có 1388){(interest ?? 0) - fromAccrued > 0 ? `, ${fm((interest ?? 0) - fromAccrued)} ghi thẳng doanh thu tài chính (Có 515)` : ''}.</>
          : <>Dư nợ gốc {fm(data.outstanding)}. Lãi trả: {fm(fromAccrued)} trừ vào lãi đã trích (Nợ 335){(interest ?? 0) - fromAccrued > 0 ? `, ${fm((interest ?? 0) - fromAccrued)} ghi thẳng chi phí (Nợ 635)` : ''}.</>}
        Gợi ý lãi = lãi đã trích chưa {lend ? 'thu' : 'trả'} + lãi tạm tính từ đầu tháng đến ngày đang xem chưa ghi {lend ? 'doanh thu' : 'chi phí'} (gồm lãi quá hạn, lãi chậm trả trên tiền lãi), không ít
        hơn tiền lãi theo lịch đã đến hạn chưa trả — sửa theo giấy báo của ngân hàng.
        {fx ? ' Khế ước ngoại tệ: chứng từ lập bằng ' + cur + ', chênh lệch tỷ giá ghi ở bước Đánh giá tỷ giá cuối kỳ.' : ''}
      </p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- Lịch trả nợ theo ngân hàng

type BankRow = { due_date: string | null; principal: number | null; interest: number | null; note: string };
type BankData = {
  loan: { id: number; code: string; amount: number; repayment_method: string; start_date: string | null; term_months: number | null };
  rows: { due_date: string; principal: number; interest: number; note: string | null }[];
  formula: string; generated: { due_date: string; principal: number; interest: number; note: string | null }[];
};
const toRow = (r: { due_date: string; principal: number; interest: number; note: string | null }): BankRow =>
  ({ due_date: r.due_date.slice(0, 10), principal: Number(r.principal), interest: Number(r.interest), note: r.note ?? '' });

/** Đọc ngày dd/mm/yyyy, d/m/yy, yyyy-mm-dd → yyyy-mm-dd. */
function parseDay(s: string): string | null {
  const t = s.trim();
  let m = /^(\d{4})-(\d{1,2})-(\d{1,2})/.exec(t);
  if (m) return `${m[1]}-${m[2].padStart(2, '0')}-${m[3].padStart(2, '0')}`;
  m = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{2,4})$/.exec(t);
  if (!m) return null;
  const y = m[3].length === 2 ? `20${m[3]}` : m[3];
  const d = new Date(Number(y), Number(m[2]) - 1, Number(m[1]));
  return d.getMonth() === Number(m[2]) - 1 ? `${y}-${m[2].padStart(2, '0')}-${m[1].padStart(2, '0')}` : null;
}
const parseVnd = (s: string | undefined) => { const n = Number((s ?? '').replace(/[^0-9-]/g, '')); return Number.isFinite(n) ? n : 0; };

/** Dán từ Excel / email ngân hàng: mỗi dòng [STT] ngày, gốc, lãi[, ghi chú] cách nhau bằng Tab hoặc ";" — dòng không có ngày (tiêu đề, tổng) bỏ qua. */
export function parseBankPaste(text: string): BankRow[] {
  const out: BankRow[] = [];
  for (const line of text.split(/\r?\n/)) {
    const cells = line.split(/\t|;/);
    const k = cells.findIndex((c) => parseDay(c) !== null);
    if (k < 0) continue;
    out.push({ due_date: parseDay(cells[k]), principal: parseVnd(cells[k + 1]), interest: parseVnd(cells[k + 2]), note: (cells[k + 3] ?? '').trim() });
  }
  return out;
}

function BankScheduleDialog({ loanId, onClose, onSaved }: { loanId: number; onClose: () => void; onSaved: () => void }) {
  const [d, setD] = useState<BankData | null>(null);
  const [rows, setRows] = useState<BankRow[]>([]);
  const [paste, setPaste] = useState<string | null>(null);
  const [formula, setFormula] = useState('equal_principal');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<BankData>(`/loans/${loanId}/schedule-rows`).then((x) => { setD(x); setRows(x.rows.map(toRow)); setFormula(x.formula); }, (e) => setErr(errorText(e)));
  }, [loanId]);
  const set = (i: number, patch: Partial<BankRow>) => setRows(rows.map((r, k) => (k === i ? { ...r, ...patch } : r)));
  const totalP = rows.reduce((s, r) => s + (r.principal ?? 0), 0);
  const totalI = rows.reduce((s, r) => s + (r.interest ?? 0), 0);
  async function fillFormula() {
    try {
      const x = await get<BankData>(`/loans/${loanId}/schedule-rows`, { formula });
      if (!x.generated.length) return setErr('Khế ước chưa đủ số tiền vay, ngày vay, số tháng để tính theo công thức.');
      setRows(x.generated.map(toRow));
      setErr('');
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function save(clear = false) {
    if (clear && !(await confirmDialog(<>Bỏ lịch theo ngân hàng của khế ước <b>{d?.loan.code}</b>? Khế ước trở về "Chưa khai" cách trả nợ.</>, { okText: 'Bỏ lịch', danger: true }))) return;
    if (!clear && rows.some((r) => !r.due_date)) return setErr('Có kỳ chưa nhập ngày trả.');
    setBusy(true);
    setErr('');
    try {
      await put(`/loans/${loanId}/schedule-rows`, {
        rows: clear ? [] : rows.map((r) => ({ due_date: r.due_date, principal: r.principal ?? 0, interest: r.interest ?? 0, note: r.note.trim() || null })),
      });
      toast(clear ? 'Đã bỏ lịch theo ngân hàng.' : `Đã lưu lịch ${rows.length} kỳ.`);
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Lịch trả nợ theo ngân hàng — khế ước ${d?.loan.code ?? ''}`} onClose={onClose} width="min(900px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow">{err}</div> : (
        <span className={'grow small ' + (d && totalP !== Number(d.loan.amount) ? 'text-err' : 'muted')}>
          {rows.length} kỳ · tổng gốc {fmtMoney(totalP)}{d ? ` / số vay ${fmtMoney(Number(d.loan.amount))}` : ''} · tổng lãi {fmtMoney(totalI)}</span>)}
        {d?.loan.repayment_method === 'custom' && <button className="btn" disabled={busy} onClick={() => save(true)}>Bỏ lịch ngân hàng</button>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || !rows.length} onClick={() => save()}>Lưu lịch</button></>}>
      <div className="toolbar" style={{ padding: 0, marginBottom: 8, border: 0 }}>
        <button className="btn btn-sm" onClick={() => setPaste(paste === null ? '' : null)}><ClipboardPaste size={13} /> Dán từ Excel</button>
        <span className="tb-field">Điền theo công thức <select className="inp tb-select" value={formula} onChange={(e) => setFormula(e.target.value)}>
          {(['equal_principal', 'annuity', 'bullet'] as const).map((m) => <option key={m} value={m}>{REPAYMENT_METHODS[m]}</option>)}
        </select></span>
        <button className="btn btn-sm" onClick={fillFormula}><Wand2 size={13} /> Điền</button>
        <span className="toolbar-sep" />
        <button className="btn btn-sm" onClick={() => setRows([...rows, { due_date: null, principal: null, interest: null, note: '' }])}><Plus size={13} /> Thêm kỳ</button>
      </div>
      {paste !== null && (
        <div style={{ marginBottom: 8 }}>
          <textarea className="inp" rows={6} style={{ width: '100%', fontFamily: 'monospace' }} value={paste} onChange={(e) => setPaste(e.target.value)}
            placeholder={'Chép các cột từ bảng lịch trả nợ của ngân hàng rồi dán vào đây:\n[STT]  Ngày trả  Gốc  Lãi  [Ghi chú]\n1	25/02/2026	30.000.000	1.000.000'} />
          <button className="btn btn-sm btn-primary" onClick={() => {
            const parsed = parseBankPaste(paste);
            if (!parsed.length) return setErr('Không đọc được dòng nào có ngày trả (dd/mm/yyyy).');
            setRows(parsed); setPaste(null); setErr('');
          }}>Nhận {paste ? parseBankPaste(paste).length : 0} dòng</button>
        </div>
      )}
      <div style={{ maxHeight: 'calc(55vh / var(--z, 1))', overflow: 'auto' }}>
        <table className="plain-table">
          <thead><tr><th style={{ width: 40 }}>Kỳ</th><th style={{ width: 150 }}>Ngày trả</th><th className="num" style={{ width: 160 }}>Gốc</th>
            <th className="num" style={{ width: 150 }}>Lãi</th><th className="num" style={{ width: 140 }}>Tổng</th><th>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={i}>
                <td>{i + 1}</td>
                <td><DateInput value={r.due_date} onChange={(v) => set(i, { due_date: v })} /></td>
                <td><MoneyInput value={r.principal} onChange={(v) => set(i, { principal: v })} /></td>
                <td><MoneyInput value={r.interest} onChange={(v) => set(i, { interest: v })} /></td>
                <td className="num">{fmtMoney((r.principal ?? 0) + (r.interest ?? 0))}</td>
                <td><input className="inp" value={r.note} onChange={(e) => set(i, { note: e.target.value })} /></td>
                <td><button className="icon-btn" title="Xoá kỳ" onClick={() => setRows(rows.filter((_, k) => k !== i))}><Trash2 size={14} /></button></td>
              </tr>
            ))}
            {!rows.length && <tr><td colSpan={7} className="muted">Chưa có kỳ nào — dán từ Excel, điền theo công thức hoặc thêm từng kỳ.</td></tr>}
          </tbody>
        </table>
      </div>
      <p className="muted small">Lưu lịch thì cách trả nợ của khế ước chuyển sang "Theo lịch ngân hàng": lịch trả nợ, cảnh báo quá hạn và dự báo dòng tiền dùng đúng các kỳ này.</p>
    </Dialog>
  );
}
