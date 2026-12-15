import { useEffect, useMemo, useRef, useState } from 'react';
import { Copy, Download, FileSpreadsheet, KeyRound, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, upload } from '../../lib/api';
import { fmtDateTime, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

export type PayLine = {
  department: string; headcount: number; gross: number; emp_si: number; emp_hi: number; emp_ui: number; pit: number; other_deduct: number; emp_union: number;
  co_si: number; co_hi: number; co_ui: number; co_union: number; net: number | null;
};
type Batch = {
  id: number; year: number; month: number; source: string; voucher_id: number | null; voucher_no: string | null; total_gross: number; total_net: number;
  departments: number; headcount: number | null; employees: number; created_at: string; created_by_name: string | null;
};
/** Chi tiết lương một nhân viên (gửi kèm bảng bộ phận; máy chủ cộng theo bộ phận để hạch toán). */
export type PayEmployee = Record<string, unknown> & { employee_code: string; employee_name: string; department: string; gross: number; pit: number; net: number | null };

const SOURCE: Record<string, string> = { excel: 'Tệp Excel', api: 'HRM gửi sang', manual: 'Nhập trên màn hình' };
const NUM_COLS: { key: keyof PayLine; title: string }[] = [
  { key: 'headcount', title: 'Số NV' },
  { key: 'gross', title: 'Tổng thu nhập' },
  { key: 'emp_si', title: 'BHXH NLĐ' },
  { key: 'emp_hi', title: 'BHYT NLĐ' },
  { key: 'emp_ui', title: 'BHTN NLĐ' },
  { key: 'pit', title: 'Thuế TNCN' },
  { key: 'other_deduct', title: 'Khấu trừ khác' },
  { key: 'emp_union', title: 'Đoàn phí NLĐ' },
  { key: 'co_si', title: 'BHXH DN' },
  { key: 'co_hi', title: 'BHYT DN' },
  { key: 'co_ui', title: 'BHTN DN' },
  { key: 'co_union', title: 'KPCĐ DN' },
];
const blank = (): PayLine => ({ department: '', headcount: 0, gross: 0, emp_si: 0, emp_hi: 0, emp_ui: 0, pit: 0, other_deduct: 0, emp_union: 0, co_si: 0, co_hi: 0, co_ui: 0, co_union: 0, net: null });
export const netOf = (l: PayLine) => l.gross - l.emp_si - l.emp_hi - l.emp_ui - l.pit - l.other_deduct - Number(l.emp_union ?? 0);

// ================================================================ Bảng lương đã hạch toán

export function PayrollBatchScreen() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [rows, setRows] = useState<Batch[]>([]);
  const [loading, setLoading] = useState(false);
  const [editor, setEditor] = useState<{ month: number; lines: PayLine[]; employees?: PayEmployee[]; source: 'excel' | 'manual' | 'view' } | null>(null);
  const [sel, setSel] = useState<Batch | null>(null);
  const fileRef = useRef<HTMLInputElement>(null);
  const canPost = can('voucher.post');

  const load = async () => {
    setLoading(true);
    setSel(null);
    try {
      setRows(await get<Batch[]>('/payroll/batches', { year }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [year]);

  const nextMonth = () => {
    const used = new Set(rows.map((r) => r.month));
    const cur = year === now.getFullYear() ? now.getMonth() + 1 : 12;
    for (let m = cur; m >= 1; m--) if (!used.has(m)) return m;
    return cur;
  };

  async function onFile(f: File | undefined) {
    if (!f) return;
    try {
      // Tệp theo bộ phận → mảng dòng; tệp theo nhân viên (có cột Mã nhân viên) → { lines, employees }.
      const r = await upload<PayLine[] | { lines: PayLine[]; employees: PayEmployee[] }>('/payroll/parse', f);
      const lines = Array.isArray(r) ? r : r.lines;
      if (!lines.length) toast('Tệp không có dòng bộ phận nào.', 'error');
      else setEditor({ month: nextMonth(), lines, employees: Array.isArray(r) ? undefined : r.employees, source: 'excel' });
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      if (fileRef.current) fileRef.current.value = '';
    }
  }

  async function open(b: Batch) {
    try {
      const lines = await get<PayLine[]>(`/payroll/batches/${b.year}/${b.month}`);
      const emps = b.employees ? (await get<{ rows: PayEmployee[] }>('/payroll/employees', { year: b.year, month: b.month })).rows : undefined;
      setEditor({ month: b.month, lines: lines.map((l) => ({ ...blank(), ...l })), employees: emps, source: 'view' });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function remove(b: Batch) {
    if (!(await confirmDialog(<>Xoá bảng lương tháng <b>{b.month}/{b.year}</b> và chứng từ hạch toán <b>{b.voucher_no}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/payroll/batches/${b.year}/${b.month}`);
      toast('Đã xoá.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Batch>[]>(() => [
    { key: 'month', title: 'Tháng', width: 80, align: 'center', value: (r) => `${String(r.month).padStart(2, '0')}/${r.year}` },
    { key: 'voucher_no', title: 'Chứng từ', width: 110, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'departments', title: 'Bộ phận', width: 80, align: 'right' },
    { key: 'headcount', title: 'Số NV', width: 80, align: 'right', total: true },
    { key: 'employees', title: 'Chi tiết NV', width: 90, align: 'right', value: (r) => (r.employees ? r.employees : '') },
    { key: 'total_gross', title: 'Tổng thu nhập', type: 'money', width: 140, total: true },
    { key: 'total_net', title: 'Thực lĩnh', type: 'money', width: 140, total: true },
    { key: 'source', title: 'Nguồn', width: 140, value: (r) => SOURCE[r.source] ?? r.source },
    { key: 'created_by_name', title: 'Người lập', width: 140 },
    { key: 'created_at', title: 'Lúc', width: 130, value: (r) => fmtDateTime(r.created_at) },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm
          <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))}>
            {Array.from({ length: 6 }, (_, i) => now.getFullYear() + 1 - i).map((y) => <option key={y} value={y}>{y}</option>)}
          </select>
        </label>
        <button className="btn btn-primary" disabled={!canPost} onClick={() => fileRef.current?.click()}><FileSpreadsheet size={15} /> Nhập từ Excel</button>
        <input ref={fileRef} type="file" accept=".xlsx" hidden onChange={(e) => onFile(e.target.files?.[0])} />
        <button className="btn" disabled={!canPost} onClick={() => setEditor({ month: nextMonth(), lines: [blank()], source: 'manual' })}><Plus size={14} /> Nhập tay</button>
        <button className="btn" onClick={() => download('/payroll/template', 'Mau_bang_tong_hop_luong.xlsx').catch((e) => toast(errorText(e), 'error'))}><Download size={14} /> Mẫu theo bộ phận</button>
        <button className="btn" title="Bảng lương từng nhân viên (MST, loại HĐ, thu nhập chịu thuế, thuế TNCN…) — tự cộng theo bộ phận để hạch toán"
          onClick={() => download('/payroll/template-employees', 'Mau_bang_luong_nhan_vien.xlsx').catch((e) => toast(errorText(e), 'error'))}><Download size={14} /> Mẫu theo nhân viên</button>
        <button className="btn" disabled={!sel || !canPost} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Xoá</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="toolbar-sep" />
        <span className="muted small">Bảng tổng hợp theo bộ phận từ HRM → tự lập chứng từ LG (chi phí lương, các khoản trích, thuế TNCN, phải trả NLĐ).</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={open}
          selectedKey={sel?.id ?? null} onSelect={setSel}
          rowMenu={(r) => [
            { label: 'Xem bảng lương', icon: <FileSpreadsheet size={14} />, onClick: () => open(r) },
            { label: 'Xoá bảng lương và chứng từ', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canPost, danger: true },
          ]}
          storageKey="payroll-batches" exportName={`Hach toan luong ${year}`} emptyText="Chưa hạch toán lương tháng nào trong năm" />
      </div>
      {editor && <PayrollEditor year={year} {...editor} onClose={() => setEditor(null)} onSaved={() => { setEditor(null); load(); }} />}
    </div>
  );
}

function PayrollEditor({ year, month: m0, lines: l0, employees, source, onClose, onSaved }: {
  year: number; month: number; lines: PayLine[]; employees?: PayEmployee[]; source: 'excel' | 'manual' | 'view'; onClose: () => void; onSaved: () => void;
}) {
  // Có chi tiết nhân viên: bảng bộ phận là số cộng từ chi tiết — không sửa tay.
  const locked = !!employees?.length;
  const [month, setMonth] = useState(m0);
  const [lines, setLines] = useState<PayLine[]>(l0);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const canPost = can('voucher.post');

  const setLine = (i: number, patch: Partial<PayLine>) => setLines(lines.map((l, j) => (j === i ? { ...l, ...patch, net: null } : l)));
  const total = (k: keyof PayLine) => lines.reduce((a, l) => a + Number(l[k] ?? 0), 0);
  const totalNet = lines.reduce((a, l) => a + netOf(l), 0);
  const mismatch = lines.filter((l) => l.net !== null && Math.abs(l.net - netOf(l)) > 1);

  async function save() {
    setErr('');
    const body = { year, month, lines: lines.filter((l) => l.department.trim()), employees: employees ?? null };
    if (!body.lines.length) return setErr('Chưa có dòng bộ phận nào.');
    setBusy(true);
    try {
      const r = await post<{ voucher_no?: string }>('/payroll/batches', body);
      toast(`Đã hạch toán lương tháng ${month}/${year}${r?.voucher_no ? ` — chứng từ ${r.voucher_no}` : ''}.`);
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  const title = source === 'view' ? `Bảng lương tháng ${month}/${year}` : source === 'excel' ? 'Xem lại bảng lương nhập từ Excel' : 'Nhập bảng tổng hợp lương';
  return (
    <Dialog title={title} onClose={onClose} width={1320}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Lưu lại tháng đã có sẽ thay chứng từ cũ (kỳ phải đang mở).</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !canPost} onClick={save}><Save size={14} /> {source === 'view' ? 'Hạch toán lại' : 'Hạch toán'}</button>
      </>}>
      <div className="toolbar toolbar-flat">
        <label className="tb-field">Tháng
          <select className="inp tb-select" value={month} disabled={source === 'view'} onChange={(e) => setMonth(Number(e.target.value))}>
            {Array.from({ length: 12 }, (_, i) => i + 1).map((x) => <option key={x} value={x}>{x}/{year}</option>)}
          </select>
        </label>
        {!locked && <button className="btn btn-sm" onClick={() => setLines([...lines, blank()])}><Plus size={13} /> Thêm bộ phận</button>}
        {locked && <span className="muted small">Kèm chi tiết <b>{employees!.length}</b> nhân viên — bảng dưới cộng theo bộ phận từ chi tiết (sửa ở tệp nguồn);
          xem từng người ở <b>Bảng thanh toán tiền lương</b>.</span>}
        {mismatch.length > 0 && <span className="text-err small">Thực lĩnh trong tệp lệch với tính lại ở: {mismatch.map((l) => l.department).join(', ')} — máy chủ sẽ từ chối.</span>}
      </div>
      <div className="pay-wrap">
        <table className="pay-table">
          <thead>
            <tr>
              <th className="pay-dep">Bộ phận</th>
              {NUM_COLS.map((c) => <th key={c.key}>{c.title}</th>)}
              <th>Thực lĩnh</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => (
              <tr key={i}>
                <td className="pay-dep">{locked ? l.department : <input className="inp" value={l.department} onChange={(e) => setLine(i, { department: e.target.value })} />}</td>
                {NUM_COLS.map((c) => (
                  <td key={c.key} className={locked ? 'num' : undefined}>{locked ? fmtMoney(Number(l[c.key] ?? 0))
                    : <MoneyInput value={Number(l[c.key] ?? 0)} onChange={(v) => setLine(i, { [c.key]: v ?? 0 } as Partial<PayLine>)} />}</td>
                ))}
                <td className={'num pay-net' + (netOf(l) < 0 ? ' text-err' : '')}>{fmtMoney(netOf(l))}</td>
                <td>{!locked && <button className="icon-btn" title="Bỏ dòng" onClick={() => setLines(lines.filter((_, j) => j !== i))}><Trash2 size={12} /></button>}</td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <td className="pay-dep">Tổng cộng ({lines.length} bộ phận)</td>
              {NUM_COLS.map((c) => <td key={c.key} className="num">{fmtMoney(total(c.key))}</td>)}
              <td className="num pay-net">{fmtMoney(totalNet)}</td>
              <td />
            </tr>
          </tfoot>
        </table>
      </div>
      <div className="muted small pay-note">
        Chi phí lương ghi Nợ theo tài khoản của bộ phận (màn <b>Bộ phận → TK chi phí</b>); trích BHXH/BHYT/BHTN/KPCĐ phần DN tính vào chi phí;
        phần NLĐ, thuế TNCN, khấu trừ khác và đoàn phí NLĐ (Có 3388) trừ vào 3341. Chi phí DN đóng: <b>{fmtMoney(total('co_si') + total('co_hi') + total('co_ui') + total('co_union'))}</b> đ.
      </div>
    </Dialog>
  );
}

// ================================================================ Khoá API tích hợp

type ApiKey = { id: number; name: string; prefix: string; scopes: string[]; is_active: boolean; created_at: string; last_used: string | null; created_by_name: string | null };

export function ApiKeyScreen() {
  const [rows, setRows] = useState<ApiKey[]>([]);
  const [loading, setLoading] = useState(false);
  const [created, setCreated] = useState<string | null>(null);
  const [sel, setSel] = useState<ApiKey | null>(null);

  const load = async () => {
    setLoading(true);
    try {
      setRows(await get<ApiKey[]>('/system/api-keys'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
  }, []);

  async function create() {
    const name = window.prompt('Tên khoá (VD: HRM Scarlet Sails):', 'HRM');
    if (!name?.trim()) return;
    try {
      const r = await post<{ id: number; key: string }>('/system/api-keys', { name: name.trim() });
      setCreated(r.key);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function revoke(k: ApiKey) {
    if (!(await confirmDialog(<>Thu hồi khoá <b>{k.name}</b>? Hệ thống đang dùng khoá này sẽ không gửi được nữa.</>, { danger: true, okText: 'Thu hồi' }))) return;
    try {
      await del(`/system/api-keys/${k.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<ApiKey>[]>(() => [
    { key: 'name', title: 'Tên', width: 200 },
    { key: 'prefix', title: 'Khoá (đầu)', width: 140, value: (r) => r.prefix + '…' },
    { key: 'scopes', title: 'Phạm vi', width: 110, value: (r) => (r.scopes ?? []).join(', ') },
    { key: 'is_active', title: 'Hiệu lực', type: 'bool', width: 76 },
    { key: 'last_used', title: 'Dùng lần cuối', width: 140, value: (r) => (r.last_used ? fmtDateTime(r.last_used) : 'Chưa dùng') },
    { key: 'created_by_name', title: 'Người tạo', width: 140 },
    { key: 'created_at', title: 'Ngày tạo', width: 140, value: (r) => fmtDateTime(r.created_at) },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" onClick={create}><KeyRound size={15} /> Tạo khoá</button>
        <button className="btn" disabled={!sel?.is_active} onClick={() => sel && revoke(sel)}><Trash2 size={14} /> Thu hồi</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="toolbar-sep" />
        <span className="muted small">HRM gửi bảng lương: <code>POST /api/integrations/payroll</code>, header <code>X-Api-Key</code>.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading}
          selectedKey={sel?.id ?? null} onSelect={setSel}
          rowMenu={(r) => [{ label: 'Thu hồi khoá', icon: <Trash2 size={14} />, onClick: () => revoke(r), disabled: !r.is_active, danger: true }]}
          storageKey="api-keys" exportName="Khoa API" emptyText="Chưa có khoá" />
      </div>
      {created && (
        <Dialog title="Khoá API mới" onClose={() => setCreated(null)} width={620}
          footer={<button className="btn btn-primary" onClick={() => setCreated(null)}>Đã lưu khoá</button>}>
          <p>Chép khoá này vào cấu hình HRM ngay — <b>màn hình chỉ hiện một lần</b>, máy chủ chỉ lưu bản băm.</p>
          <div className="key-box">
            <code>{created}</code>
            <button className="btn btn-sm" onClick={() => navigator.clipboard.writeText(created).then(() => toast('Đã chép.'))}><Copy size={13} /> Chép</button>
          </div>
        </Dialog>
      )}
    </div>
  );
}

// ================================================================ Chi phí nhân sự khác từ HRM

type HrCostBatch = {
  id: number; year: number; month: number; category: string; source: string; voucher_id: number | null; voucher_no: string | null;
  total: number; lines: number; created_at: string;
};
type HrCostLine = { id: number; supplier: string; tax_code: string | null; department: string | null; partner_code: string | null; quantity: number | null; amount: number; description: string | null };
const HR_COST: Record<string, string> = { canteen: 'Suất ăn ca', outsourcing: 'Lao động thuê ngoài', transport: 'Xe đưa đón' };

/** Bảng chi phí nhà ăn / thuê ngoài / xe đưa đón HRM gửi theo tháng — mỗi tháng × loại một chứng từ NS. */
export function HrCostBatchScreen() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [rows, setRows] = useState<HrCostBatch[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<HrCostBatch | null>(null);
  const [view, setView] = useState<{ batch: HrCostBatch; lines: HrCostLine[] } | null>(null);
  const canPost = can('voucher.post');

  const load = async () => {
    setLoading(true);
    setSel(null);
    try {
      setRows(await get<HrCostBatch[]>('/hr-costs/batches', { year }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [year]);

  async function open(b: HrCostBatch) {
    try {
      setView({ batch: b, lines: await get<HrCostLine[]>(`/hr-costs/batches/${b.id}`) });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function remove(b: HrCostBatch) {
    if (!(await confirmDialog(<>Xoá chi phí <b>{HR_COST[b.category]}</b> tháng {b.month}/{b.year} và chứng từ <b>{b.voucher_no}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/hr-costs/batches/${b.id}`);
      toast('Đã xoá.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<HrCostBatch>[]>(() => [
    { key: 'month', title: 'Tháng', width: 80, align: 'center', value: (r) => `${String(r.month).padStart(2, '0')}/${r.year}` },
    { key: 'category', title: 'Loại chi phí', width: 170, value: (r) => HR_COST[r.category] ?? r.category },
    { key: 'voucher_no', title: 'Chứng từ', width: 110, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'lines', title: 'Nhà cung cấp', width: 100, align: 'right' },
    { key: 'total', title: 'Số tiền', type: 'money', width: 150, total: true },
    { key: 'source', title: 'Nguồn', width: 130, value: (r) => SOURCE[r.source] ?? r.source },
    { key: 'created_at', title: 'Lúc nhận', width: 130, value: (r) => fmtDateTime(r.created_at) },
  ], []);
  const lineCols = useMemo<Column<HrCostLine>[]>(() => [
    { key: 'supplier', title: 'Nhà cung cấp (HRM)', width: 240 },
    { key: 'tax_code', title: 'Mã số thuế', width: 110 },
    { key: 'department', title: 'Bộ phận', width: 110 },
    { key: 'partner_code', title: 'Đối tượng ERP', width: 110 },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 90 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 130, total: true },
    { key: 'description', title: 'Diễn giải', width: 220 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm
          <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))}>
            {Array.from({ length: 6 }, (_, i) => now.getFullYear() + 1 - i).map((y) => <option key={y} value={y}>{y}</option>)}
          </select>
        </label>
        <button className="btn" disabled={!sel || !canPost} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Xoá</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="toolbar-sep" />
        <span className="muted small">HRM gửi chi phí nhà ăn, lao động thuê ngoài, xe đưa đón theo tháng → chứng từ NS: Nợ TK chi phí / Có 331 từng nhà cung cấp. Khai báo TK ở danh mục Chi phí nhân sự từ HRM → TK.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={open}
          selectedKey={sel?.id ?? null} onSelect={setSel}
          rowMenu={(r) => [
            { label: 'Xem chi tiết', icon: <FileSpreadsheet size={14} />, onClick: () => open(r) },
            { label: 'Xoá bảng và chứng từ', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canPost, danger: true },
          ]}
          storageKey="hr-cost-batches" exportName={`Chi phi nhan su HRM ${year}`} emptyText="Chưa nhận chi phí nào từ HRM trong năm" />
      </div>
      {view && (
        <Dialog title={<>{HR_COST[view.batch.category]} tháng {String(view.batch.month).padStart(2, '0')}/{view.batch.year} · {view.batch.voucher_no}</>} onClose={() => setView(null)} width={940}>
          <div style={{ height: 380 }}>
            <DataGrid rows={view.lines} columns={lineCols} rowKey={(r) => r.id} storageKey="hr-cost-lines"
              exportName={`Chi phi ${view.batch.category} ${view.batch.month}-${view.batch.year}`} />
          </div>
        </Dialog>
      )}
    </div>
  );
}
