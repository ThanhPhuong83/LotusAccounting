import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Printer, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { errorText, get, openPdf } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { ExportOnly } from '../../components/ExportOnly';

const RESIDENCY: Record<string, string> = { contract: 'Có HĐLĐ ≥ 3 tháng', casual: 'Không HĐLĐ / < 3 tháng', nonresident: 'Không cư trú' };
const years = () => Array.from({ length: 6 }, (_, i) => new Date().getFullYear() + 1 - i);

function YearSelect({ value, onChange }: { value: number; onChange: (y: number) => void }) {
  return (
    <label className="tb-field">Năm
      <select className="inp tb-select" value={value} onChange={(e) => onChange(Number(e.target.value))}>
        {years().map((y) => <option key={y} value={y}>{y}</option>)}
      </select>
    </label>
  );
}

function useLoad<T>(fn: () => Promise<T>, deps: unknown[]) {
  const [data, setData] = useState<T | null>(null);
  const [loading, setLoading] = useState(false);
  const run = async () => {
    setLoading(true);
    try {
      setData(await fn());
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
  return { data, loading, run };
}

function MissingNote({ months }: { months: number[] }) {
  if (!months.length) return null;
  return (
    <div className="einv-bar warn"><AlertTriangle size={15} /> Tháng {months.join(', ')} chỉ có bảng lương theo bộ phận (không có chi tiết nhân viên) — không có trong
      báo cáo này. Nhập lại bảng lương các tháng đó bằng tệp mẫu theo nhân viên (hoặc HRM gửi kèm chi tiết).</div>
  );
}

// ================================================================ Bảng thanh toán tiền lương (một tháng)

type EmpLine = {
  employee_code: string; employee_name: string; tax_code: string | null; department: string; residency: string; work_days: number | null; base_salary: number;
  gross: number; taxable: number; emp_si: number; emp_hi: number; emp_ui: number; emp_union: number; dependents: number; family_deduction: number;
  assessable: number; pit: number; other_deduct: number; net: number; co_si: number; co_hi: number; co_ui: number; co_union: number;
};

/** Bảng thanh toán tiền lương của một tháng theo từng nhân viên (từ chi tiết gửi kèm bảng lương). */
export function PayslipSheetScreen() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [month, setMonth] = useState(now.getMonth() + 1);
  const { data, loading, run } = useLoad(() => get<{ without_detail: boolean; rows: EmpLine[] }>('/payroll/employees', { year, month }), [year, month]);
  const columns = useMemo<Column<EmpLine>[]>(() => [
    { key: 'department', title: 'Bộ phận', width: 130 },
    { key: 'employee_code', title: 'Mã NV', width: 80 },
    { key: 'employee_name', title: 'Họ và tên', width: 170 },
    { key: 'residency', title: 'Loại HĐ', width: 130, value: (r) => RESIDENCY[r.residency] ?? r.residency },
    { key: 'work_days', title: 'Ngày công', type: 'number', decimals: 1, width: 72 },
    { key: 'base_salary', title: 'Lương cơ bản', type: 'money', width: 110, total: true },
    { key: 'gross', title: 'Tổng thu nhập', type: 'money', width: 120, total: true },
    { key: 'emp_si', title: 'BHXH', type: 'money', width: 95, total: true },
    { key: 'emp_hi', title: 'BHYT', type: 'money', width: 90, total: true },
    { key: 'emp_ui', title: 'BHTN', type: 'money', width: 90, total: true },
    { key: 'emp_union', title: 'Đoàn phí', type: 'money', width: 85, total: true },
    { key: 'taxable', title: 'TN chịu thuế', type: 'money', width: 115, total: true },
    { key: 'family_deduction', title: 'Giảm trừ gia cảnh', type: 'money', width: 115, total: true },
    { key: 'assessable', title: 'TN tính thuế', type: 'money', width: 110, total: true },
    { key: 'pit', title: 'Thuế TNCN', type: 'money', width: 100, total: true },
    { key: 'other_deduct', title: 'Khấu trừ khác', type: 'money', width: 105, total: true },
    { key: 'net', title: 'Thực lĩnh', type: 'money', width: 120, total: true },
    { key: 'sign', title: 'Ký nhận', width: 90, value: () => '' },
  ], []);
  return (
    <div className="split">
      <div className="toolbar report-params">
        <YearSelect value={year} onChange={setYear} />
        <label className="tb-field">Tháng
          <select className="inp tb-select" value={month} onChange={(e) => setMonth(Number(e.target.value))}>
            {Array.from({ length: 12 }, (_, i) => i + 1).map((m) => <option key={m} value={m}>{m}</option>)}
          </select>
        </label>
        <button className="btn btn-primary" onClick={run} disabled={loading}><RefreshCw size={14} /> Xem</button>
      </div>
      <div className="report-head">
        <h2>BẢNG THANH TOÁN TIỀN LƯƠNG</h2>
        <div className="muted">Tháng {month}/{year} · theo bảng lương chi tiết nhân viên đã hạch toán</div>
      </div>
      {data?.without_detail && <MissingNote months={[month]} />}
      <div className="split-fill">
        <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.employee_code} loading={loading} totalsOnTop
          storageKey="payroll/payslips" exportName={`Bang thanh toan tien luong ${month}-${year}`} emptyText="Tháng này chưa có bảng lương chi tiết nhân viên" />
      </div>
    </div>
  );
}

// ================================================================ Tổng hợp lương nhân viên (cả năm)

type SumRow = {
  employee_code: string; employee_name: string; department: string; tax_code: string | null; residency: string; months_paid: number;
  gross: number; taxable: number; insurance: number; emp_union: number; pit: number; other_deduct: number; net: number; employer: number; m: number[];
};

export function EmployeeSummaryScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const { data, loading, run } = useLoad(() => get<{ months_without_detail: number[]; rows: SumRow[] }>('/payroll/employee-summary', { year }), [year]);
  const columns = useMemo<Column<SumRow>[]>(() => [
    { key: 'employee_code', title: 'Mã NV', width: 80 },
    { key: 'employee_name', title: 'Họ và tên', width: 170 },
    { key: 'department', title: 'Bộ phận', width: 120 },
    { key: 'months_paid', title: 'Số tháng', type: 'number', width: 70 },
    ...Array.from({ length: 12 }, (_, i) => ({ key: `m${i + 1}`, title: `T${i + 1}`, type: 'money', width: 100, total: true, value: (r: SumRow) => r.m[i] || 0 }) as Column<SumRow>),
    { key: 'gross', title: 'Tổng thu nhập', type: 'money', width: 125, total: true },
    { key: 'insurance', title: 'BH NLĐ', type: 'money', width: 105, total: true },
    { key: 'pit', title: 'Thuế TNCN', type: 'money', width: 105, total: true },
    { key: 'other_deduct', title: 'Khấu trừ khác', type: 'money', width: 105, total: true },
    { key: 'net', title: 'Thực lĩnh', type: 'money', width: 125, total: true },
    { key: 'employer', title: 'DN đóng (BH, KPCĐ)', type: 'money', width: 125, total: true },
  ], []);
  return (
    <div className="split">
      <div className="toolbar report-params">
        <YearSelect value={year} onChange={setYear} />
        <button className="btn btn-primary" onClick={run} disabled={loading}><RefreshCw size={14} /> Xem</button>
      </div>
      <div className="report-head">
        <h2>TỔNG HỢP LƯƠNG NHÂN VIÊN</h2>
        <div className="muted">Năm {year} · tổng thu nhập từng tháng, bảo hiểm, thuế TNCN, thực lĩnh theo nhân viên</div>
      </div>
      <MissingNote months={data?.months_without_detail ?? []} />
      <div className="split-fill">
        <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.employee_code} loading={loading} totalsOnTop
          storageKey="payroll/employee-summary" exportName={`Tong hop luong nhan vien ${year}`} emptyText="Năm này chưa có bảng lương chi tiết nhân viên" />
      </div>
    </div>
  );
}

// ================================================================ Khấu trừ thuế TNCN

type PitRow = {
  employee_code: string; employee_name: string; tax_code: string | null; id_card_no: string | null; department: string; residency: string;
  residency_label: string; months: number; from_month: number; to_month: number; gross: number; taxable: number; insurance: number; dependents: number;
  family_deduction: number; assessable: number; pit: number;
};
type Declaration = {
  employees: number; contract_employees: number; withheld: number; withheld_resident: number; withheld_nonresident: number;
  taxable: number; taxable_contract: number; taxable_casual: number; taxable_nonresident: number;
  taxable_withheld: number; taxable_withheld_resident: number; taxable_withheld_nonresident: number; pit: number; pit_resident: number; pit_nonresident: number;
};
type Period = { key: string; label: string; from: number; to: number };
const PERIODS: Period[] = [
  ...Array.from({ length: 12 }, (_, i) => ({ key: `m${i + 1}`, label: `Tháng ${i + 1}`, from: i + 1, to: i + 1 })),
  ...[1, 2, 3, 4].map((q) => ({ key: `q${q}`, label: `Quý ${q}`, from: q * 3 - 2, to: q * 3 })),
  { key: 'y', label: 'Cả năm (quyết toán)', from: 1, to: 12 },
];

/** Khấu trừ thuế TNCN theo kỳ: số liệu để lập tờ khai khấu trừ (tiền lương, tiền công), danh sách theo nhân viên, in chứng từ khấu trừ. */
export function PitWithholdingScreen() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [period, setPeriod] = useState(`q${Math.floor(now.getMonth() / 3) + 1}`);
  const [sel, setSel] = useState<PitRow | null>(null);
  const p = PERIODS.find((x) => x.key === period)!;
  const { data, loading, run } = useLoad(() => get<{ months_without_detail: number[]; declaration: Declaration; rows: PitRow[] }>('/payroll/pit',
    { year, from: p.from, to: p.to }), [year, period]);
  const d = data?.declaration;
  const columns = useMemo<Column<PitRow>[]>(() => [
    { key: 'employee_code', title: 'Mã NV', width: 80 },
    { key: 'employee_name', title: 'Họ và tên', width: 170 },
    { key: 'tax_code', title: 'MST', width: 105 },
    { key: 'id_card_no', title: 'Số CCCD', width: 115 },
    { key: 'residency_label', title: 'Loại', width: 190 },
    { key: 'months', title: 'Số tháng', type: 'number', width: 70 },
    { key: 'taxable', title: 'TN chịu thuế', type: 'money', width: 120, total: true },
    { key: 'insurance', title: 'BH bắt buộc', type: 'money', width: 110, total: true },
    { key: 'family_deduction', title: 'Giảm trừ gia cảnh', type: 'money', width: 120, total: true },
    { key: 'assessable', title: 'TN tính thuế', type: 'money', width: 115, total: true },
    { key: 'pit', title: 'Thuế đã khấu trừ', type: 'money', width: 120, total: true },
  ], []);
  const rows: [string, number | undefined, boolean?][] = d ? [
    ['Tổng số người lao động', d.employees], ['   trong đó: cá nhân cư trú có HĐLĐ từ 3 tháng', d.contract_employees],
    ['Tổng số cá nhân đã khấu trừ thuế', d.withheld], ['   cá nhân cư trú', d.withheld_resident], ['   cá nhân không cư trú', d.withheld_nonresident],
    ['Tổng thu nhập chịu thuế trả cho cá nhân', d.taxable, true], ['   cư trú có HĐLĐ', d.taxable_contract, true], ['   cư trú không HĐLĐ / dưới 3 tháng', d.taxable_casual, true],
    ['   không cư trú', d.taxable_nonresident, true],
    ['Thu nhập chịu thuế trả cho cá nhân thuộc diện khấu trừ', d.taxable_withheld, true], ['   cư trú', d.taxable_withheld_resident, true],
    ['   không cư trú', d.taxable_withheld_nonresident, true],
    ['Tổng số thuế TNCN đã khấu trừ', d.pit, true], ['   cư trú', d.pit_resident, true], ['   không cư trú', d.pit_nonresident, true],
  ] : [];
  return (
    <div className="split">
      <div className="toolbar report-params">
        <YearSelect value={year} onChange={setYear} />
        <label className="tb-field">Kỳ
          <select className="inp tb-select" value={period} onChange={(e) => setPeriod(e.target.value)}>
            {PERIODS.map((x) => <option key={x.key} value={x.key}>{x.label}</option>)}
          </select>
        </label>
        <button className="btn btn-primary" onClick={run} disabled={loading}><RefreshCw size={14} /> Xem</button>
        <ExportOnly><button className="btn" disabled={!sel} title="Bản in chứng từ khấu trừ thuế TNCN của nhân viên đang chọn cho kỳ này"
          onClick={() => sel && openPdf(`/payroll/pit-certificate?year=${year}&from=${p.from}&to=${p.to}&code=${encodeURIComponent(sel.employee_code)}`,
            `Chung_tu_khau_tru_TNCN_${sel.employee_code}_${year}.pdf`)}>
          <Printer size={14} /> In chứng từ khấu trừ
        </button></ExportOnly>
      </div>
      <div className="report-head">
        <h2>KHẤU TRỪ THUẾ THU NHẬP CÁ NHÂN</h2>
        <div className="muted">{p.label} năm {year} · tiền lương, tiền công · số liệu để lập tờ khai khấu trừ thuế TNCN và quyết toán (đối chiếu mẫu tờ khai trước khi nộp)</div>
      </div>
      <MissingNote months={data?.months_without_detail ?? []} />
      <div className="split-top" style={{ flex: 2 }}>
        <table className="plain-table" style={{ maxWidth: 640 }}>
          <tbody>
            {rows.map(([label, v, money]) => (
              <tr key={label} className={label.startsWith(' ') ? undefined : 'b'}>
                <td style={{ whiteSpace: 'pre' }}>{label}</td><td className="r">{money ? fmtMoney(v ?? 0) : v ?? 0}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="split-bottom" style={{ flex: 3 }}>
        <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.employee_code} loading={loading} totalsOnTop
          selectedKey={sel?.employee_code ?? null} onSelect={setSel}
          storageKey="payroll/pit" exportName={`Khau tru thue TNCN ${p.label} ${year}`} emptyText="Kỳ này chưa có bảng lương chi tiết nhân viên" />
      </div>
    </div>
  );
}
