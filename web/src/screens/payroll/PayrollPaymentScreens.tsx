import { useCallback, useEffect, useMemo, useState } from 'react';
import { Landmark, RefreshCw, Wallet } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { useCashOptions } from '../cash/CashScreens';

type Kind = 'salary' | 'si' | 'hi' | 'ui' | 'union' | 'pit';
type Item = { kind: Kind; name: string; account: string; due: number; paid: number; left: number };
type MonthRow = { year: number; month: number; items: Item[] };
type Status = { year: number; rows: MonthRow[]; gl_balances: Partial<Record<Kind, number>> };
type PayRow = { id: number; year: number; month: number; kind: Kind; amount: number; voucher_id: number; voucher_no: string; voucher_type: string; voucher_date: string; description: string | null; status: string };
type Flat = { month: number; [k: string]: number };

const NAMES: Record<Kind, string> = { salary: 'Tiền lương', si: 'BHXH', hi: 'BHYT', ui: 'BHTN', union: 'KPCĐ', pit: 'Thuế TNCN' };
const STATUTORY: Kind[] = ['si', 'hi', 'ui', 'union', 'pit'];

function YearSelect({ value, onChange }: { value: number; onChange: (y: number) => void }) {
  return (
    <label className="tb-field">Năm <select className="inp tb-select" value={value} onChange={(e) => onChange(Number(e.target.value))}>
      {Array.from({ length: 5 }, (_, k) => new Date().getFullYear() - k).map((y) => <option key={y} value={y}>{y}</option>)}
    </select></label>
  );
}

// ================================================================ Trả lương, nộp bảo hiểm, KPCĐ, thuế TNCN

export function PayrollPaymentScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [status, setStatus] = useState<Status | null>(null);
  const [pays, setPays] = useState<PayRow[]>([]);
  const [sel, setSel] = useState<Flat | null>(null);
  const [loading, setLoading] = useState(false);
  const [dialog, setDialog] = useState<'salary' | 'statutory' | null>(null);

  const load = useCallback(async (y = year) => {
    setLoading(true);
    try {
      const [s, p] = await Promise.all([get<Status>('/payroll/payments/status', { year: y }), get<PayRow[]>('/payroll/payments', { year: y })]);
      setStatus(s);
      setPays(p);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [year]);
  useEffect(() => {
    load();
  }, [load]);

  const rows = useMemo<Flat[]>(() => (status?.rows ?? []).map((r) => {
    const f: Flat = { month: r.month };
    for (const it of r.items) {
      f[`${it.kind}_due`] = Number(it.due);
      f[`${it.kind}_paid`] = Number(it.paid);
      f[`${it.kind}_left`] = Number(it.left);
    }
    f.ins_due = f.si_due + f.hi_due + f.ui_due;
    f.ins_left = f.si_left + f.hi_left + f.ui_left;
    f.total_left = (['salary', ...STATUTORY] as Kind[]).reduce((s, k) => s + f[`${k}_left`], 0);
    return f;
  }), [status]);
  useEffect(() => {
    setSel((s) => rows.find((r) => r.month === s?.month) ?? rows[rows.length - 1] ?? null);
  }, [rows]);

  const left = (k: string) => (r: Flat) => (r[k] > 0 ? 'text-err' : undefined);
  const columns = useMemo<Column<Flat>[]>(() => [
    { key: 'month', title: 'Kỳ lương', width: 90, value: (r) => `${String(r.month).padStart(2, '0')}/${year}` },
    { key: 'salary_due', title: 'Thực lĩnh', type: 'money', width: 130, total: true },
    { key: 'salary_paid', title: 'Đã trả lương', type: 'money', width: 130, total: true },
    { key: 'salary_left', title: 'Lương còn phải trả', type: 'money', width: 140, total: true, cellClass: left('salary_left') },
    { key: 'ins_due', title: 'BHXH, BHYT, BHTN', type: 'money', width: 140, total: true },
    { key: 'ins_left', title: 'Bảo hiểm còn phải nộp', type: 'money', width: 150, total: true, cellClass: left('ins_left') },
    { key: 'union_left', title: 'KPCĐ còn phải nộp', type: 'money', width: 130, total: true, cellClass: left('union_left') },
    { key: 'pit_left', title: 'TNCN còn phải nộp', type: 'money', width: 130, total: true, cellClass: left('pit_left') },
    { key: 'total_left', title: 'Tổng còn phải trả', type: 'money', width: 140, total: true },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [year]);
  const payCols = useMemo<Column<PayRow>[]>(() => [
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'month', title: 'Kỳ lương', width: 80, value: (r) => `${String(r.month).padStart(2, '0')}/${r.year}` },
    { key: 'kind', title: 'Khoản', width: 120, value: (r) => NAMES[r.kind] },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 130, total: true },
    { key: 'description', title: 'Diễn giải', width: 280 },
    { key: 'status', title: 'Trạng thái', width: 100, value: (r) => (r.status === 'posted' ? 'Đã ghi sổ' : 'Chưa ghi sổ') },
  ], []);

  const gl = status?.gl_balances ?? {};
  const sumLeft = (k: Kind) => rows.reduce((s, r) => s + r[`${k}_left`], 0);
  const glDiff = (['salary', ...STATUTORY] as Kind[]).filter((k) => Math.round((gl[k] ?? 0) - sumLeft(k)) !== 0);

  return (
    <div className="split">
      <div className="toolbar">
        <YearSelect value={year} onChange={setYear} />
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={!sel || !can('voucher.post') || (sel?.salary_left ?? 0) <= 0} onClick={() => setDialog('salary')}><Wallet size={15} /> Trả lương</button>
        <button className="btn" disabled={!sel || !can('voucher.post') || STATUTORY.every((k) => (sel?.[`${k}_left`] ?? 0) <= 0)} onClick={() => setDialog('statutory')}>
          <Landmark size={15} /> Nộp bảo hiểm, KPCĐ, thuế TNCN
        </button>
        <span className="toolbar-sep" />
        <span className={'small ' + (glDiff.length ? 'text-err' : 'muted')}>
          {glDiff.length
            ? `Số dư sổ cái cuối năm khác số còn phải trả theo kỳ: ${glDiff.map((k) => `${NAMES[k]} ${fmtMoney(gl[k] ?? 0)} / ${fmtMoney(sumLeft(k))}`).join(' · ')} (có phát sinh ngoài màn này)`
            : 'Số còn phải trả theo kỳ khớp số dư sổ cái 3341, 3383, 3384, 3386, 3382, 3335 cuối năm.'}
        </span>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.month} selectedKey={sel?.month} onSelect={setSel} totalsOnTop loading={loading}
          storageKey="payroll-payments" exportName={`Thanh toan luong ${year}`} emptyText="Năm này chưa hạch toán lương tháng nào" />
      </div>
      <div className="split-bottom">
        <div className="panel-title">Chứng từ trả lương, nộp bảo hiểm, thuế</div>
        <DataGrid rows={pays} columns={payCols} rowKey={(r) => r.id} onOpen={(r) => printVoucher(r.voucher_id)} storageKey="payroll-payment-vouchers"
          exportName={`Chung tu tra luong ${year}`} emptyText="Chưa có" />
      </div>
      {dialog && sel && <PayDialog year={year} row={sel} mode={dialog} onClose={() => setDialog(null)} onDone={() => { setDialog(null); load(); }} />}
    </div>
  );
}

function PayDialog({ year, row, mode, onClose, onDone }: { year: number; row: Flat; mode: 'salary' | 'statutory'; onClose: () => void; onDone: () => void }) {
  const { cashOpts, bankOpts } = useCashOptions();
  const kinds: Kind[] = mode === 'salary' ? ['salary'] : STATUTORY;
  const [amounts, setAmounts] = useState<Record<string, number | null>>(() => Object.fromEntries(kinds.map((k) => [k, Math.max(row[`${k}_left`], 0) || null])));
  const [cash, setCash] = useState<string | null>('1121');
  const [bankId, setBankId] = useState<number | null>(null);
  const [date, setDate] = useState<string | null>(isoToday());
  const [desc, setDesc] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const isBank = !!cash?.startsWith('112');
  const total = kinds.reduce((s, k) => s + (amounts[k] ?? 0), 0);
  const period = `${String(row.month).padStart(2, '0')}/${year}`;
  async function go() {
    setErr('');
    const items = kinds.filter((k) => (amounts[k] ?? 0) > 0).map((k) => ({ kind: k, amount: amounts[k] }));
    if (!items.length) return setErr('Chưa nhập số tiền.');
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string }>('/payroll/payments', {
        year, month: row.month, cash_account: cash, bank_account_id: isBank ? bankId : null, date, description: desc.trim() || null, items,
      });
      toast(`Đã lập ${r.voucher_no} — ${fmtMoney(total)}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={mode === 'salary' ? `Trả lương tháng ${period}` : `Nộp bảo hiểm, KPCĐ, thuế TNCN tháng ${period}`} onClose={onClose} width={680}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Tổng {fmtMoney(total)} · {isBank ? 'giấy báo nợ' : 'phiếu chi'} ghi sổ ngay</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>TK tiền</span><Combo value={cash} options={cashOpts} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></label>
        {isBank ? <label className="fld span2"><span>Tài khoản ngân hàng</span><Combo value={bankId ? String(bankId) : null} options={bankOpts(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></label>
          : <span className="span2" />}
        <label className="fld"><span>Ngày</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={desc} placeholder={mode === 'salary' ? `Trả lương tháng ${period}` : `Nộp BH, KPCĐ, TNCN tháng ${period}`} onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      <table className="plain-table">
        <thead><tr><th>Khoản</th><th>TK</th><th className="num">Phải trả</th><th className="num">Đã trả</th><th className="num">Còn lại</th><th className="num" style={{ width: 160 }}>Trả lần này</th></tr></thead>
        <tbody>
          {kinds.map((k) => (
            <tr key={k}>
              <td>{NAMES[k]}</td><td>{({ salary: '3341', si: '3383', hi: '3384', ui: '3386', union: '3382', pit: '3335' } as const)[k]}</td>
              <td className="num">{fmtMoney(row[`${k}_due`])}</td><td className="num">{fmtMoney(row[`${k}_paid`])}</td><td className="num"><b>{fmtMoney(row[`${k}_left`])}</b></td>
              <td><MoneyInput value={amounts[k]} disabled={row[`${k}_left`] <= 0} onChange={(v) => setAmounts({ ...amounts, [k]: v })} /></td>
            </tr>
          ))}
        </tbody>
      </table>
    </Dialog>
  );
}

// ================================================================ Tổng hợp tiền lương theo bộ phận

type SumRow = {
  month: number; department: string; headcount: number; gross: number; emp_insurance: number; pit: number; other_deduct: number;
  co_insurance: number; co_union: number; total_cost: number; net: number;
};
type Metric = 'total_cost' | 'gross' | 'co_insurance' | 'net' | 'pit' | 'headcount' | 'per_head';
const METRICS: Record<Metric, string> = {
  total_cost: 'Tổng chi phí (lương + DN đóng)', gross: 'Tổng thu nhập', co_insurance: 'Bảo hiểm DN đóng', net: 'Thực lĩnh', pit: 'Thuế TNCN', headcount: 'Số người', per_head: 'Thu nhập bình quân / người',
};
type Pivot = { department: string; total: number; [m: string]: unknown };

export function PayrollSummaryScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [metric, setMetric] = useState<Metric>('total_cost');
  const [data, setData] = useState<SumRow[]>([]);
  const [loading, setLoading] = useState(false);
  useEffect(() => {
    setLoading(true);
    get<SumRow[]>('/reports/payroll-summary', { year }).then(setData, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [year]);
  const months = useMemo(() => [...new Set(data.map((r) => r.month))].sort((a, b) => a - b), [data]);
  const val = (r: SumRow) => (metric === 'per_head' ? (r.headcount ? Number(r.gross) / r.headcount : 0) : Number(r[metric]));
  const rows = useMemo<Pivot[]>(() => {
    const m = new Map<string, Pivot & { _g: number; _n: number }>();
    for (const r of data) {
      const p = m.get(r.department) ?? { department: r.department, total: 0, _g: 0, _n: 0 };
      p[`m${r.month}`] = Math.round(val(r));
      p._g += Number(r.gross);
      p._n += r.headcount;
      m.set(r.department, p);
    }
    for (const p of m.values()) {
      const vals = months.map((mo) => Number(p[`m${mo}`] ?? 0));
      p.total = metric === 'headcount' || metric === 'per_head'
        ? Math.round(vals.reduce((s, v) => s + v, 0) / Math.max(vals.filter((v) => v).length, 1))
        : vals.reduce((s, v) => s + v, 0);
    }
    return [...m.values()].sort((a, b) => a.department.localeCompare(b.department));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [data, metric, months]);
  const avg = metric === 'headcount' || metric === 'per_head';
  const columns = useMemo<Column<Pivot>[]>(() => [
    { key: 'department', title: 'Bộ phận', width: 200 },
    ...months.map((m) => ({ key: `m${m}`, title: `T${m}`, type: metric === 'headcount' ? 'number' : 'money', width: 116, total: !avg }) as Column<Pivot>),
    { key: 'total', title: avg ? 'Bình quân' : 'Cả năm', type: metric === 'headcount' ? 'number' : 'money', width: 140, total: !avg },
  ], [months, metric, avg]);
  return (
    <div className="split">
      <div className="toolbar">
        <YearSelect value={year} onChange={setYear} />
        <select className="inp tb-select" aria-label="Chỉ tiêu" value={metric} onChange={(e) => setMetric(e.target.value as Metric)}>
          {(Object.keys(METRICS) as Metric[]).map((k) => <option key={k} value={k}>{METRICS[k]}</option>)}
        </select>
        <span className="toolbar-sep" />
        <span className="muted small">Từ các bảng lương đã hạch toán (nhập tay, Excel hoặc nhận từ HRM).</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.department} totalsOnTop loading={loading} storageKey="payroll-summary"
          exportName={`Tong hop tien luong ${year}`} emptyText="Năm này chưa hạch toán lương" />
      </div>
    </div>
  );
}
