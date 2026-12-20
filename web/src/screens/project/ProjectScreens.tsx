import { useEffect, useMemo, useState } from 'react';
import { Copy, FileSpreadsheet, History, Pencil, Plus, Save, ShieldAlert, Trash2, Wand2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, exportXlsx, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { drillTo } from '../../lib/drill';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';
import { openTradeVoucher } from '../trade/tradeTypes';

/** Trạng thái dự án — cùng tên với danh mục Dự án, vụ việc (catalogs JOB_STATUS). */
export const PROJECT_STATUS: Record<string, string> = { planned: 'Kế hoạch', active: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };
const STATUS_CLASS: Record<string, string> = { planned: 'badge-warn', active: 'badge', done: 'badge-ok', cancelled: 'badge-err' };

function Rate({ value, invert }: { value: number | null; invert?: boolean }) {
  if (value === null || value === undefined) return <span className="muted">—</span>;
  const bad = invert ? value < 100 : value > 100;
  return (
    <span className="rate-cell">
      <span className="rate-bar"><span className={bad ? 'over' : ''} style={{ width: `${Math.min(100, Math.max(0, value))}%` }} /></span>
      <span className={bad ? 'text-err' : ''}>{value.toLocaleString('vi-VN')}%</span>
    </span>
  );
}

async function openVoucher(id: number, type: string) {
  try {
    if (openTradeVoucher(type, id)) return;
    printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

// ================================================================ Tổng hợp dự án

type ProjectRow = {
  id: number; code: string; name: string; status: string; manager: string | null; partner_name: string | null; contract_value: number;
  start_date: string | null; end_date: string | null; revenue: number; cost: number; profit: number; margin: number | null; production: number; wip: number; budget_actual: number;
  budget_revenue: number; budget_cost: number; cost_rate: number | null; billed_rate: number | null;
};
type ProjectDetail = {
  project: { code: string; name: string; partner_name: string | null; manager: string | null; contract_value: number; status: string };
  lines: { account: string; name: string | null; income: boolean; actual: number; budget: number }[];
  entries: { posting_date: string; voucher_id: number; voucher_type: string; voucher_no: string; account: string; contra_account: string; debit: number; credit: number; description: string | null }[];
};

export function ProjectSummaryScreen() {
  const [params, setParams] = useState<Range & { status: string }>({ ...presetRange('year'), status: '' });
  const [detail, setDetail] = useState<ProjectDetail | null>(null);
  const { data, loading, ranAt, run } = useReport(() =>
    get<ProjectRow[]>('/projects/summary', { from: params.from, to: params.to, status: params.status || null }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const open = async (r: ProjectRow) => {
    try {
      setDetail(await get<ProjectDetail>(`/projects/${r.id}`, { from: params.from, to: params.to }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  };

  const columns = useMemo<Column<ProjectRow>[]>(() => [
    { key: 'code', title: 'Mã dự án', width: 100, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Tên dự án', width: 240 },
    { key: 'partner_name', title: 'Khách hàng', width: 200 },
    { key: 'status', title: 'Trạng thái', width: 112, value: (r) => PROJECT_STATUS[r.status], render: (r) => <span className={'badge ' + STATUS_CLASS[r.status]}>{PROJECT_STATUS[r.status]}</span> },
    { key: 'contract_value', title: 'Giá trị HĐ', type: 'money', width: 124, total: true },
    { key: 'revenue', title: 'Doanh thu', type: 'money', width: 124, total: true },
    { key: 'billed_rate', title: '% đã ghi nhận', width: 130, value: (r) => r.billed_rate, render: (r) => <Rate value={r.billed_rate} invert={false} /> },
    { key: 'cost', title: 'Giá vốn, chi phí', type: 'money', width: 130, total: true },
    { key: 'production', title: 'Chi phí sản xuất (62x)', type: 'money', width: 150, total: true },
    { key: 'budget_cost', title: 'Ngân sách chi phí', type: 'money', width: 130, total: true },
    { key: 'budget_actual', title: 'Thực hiện (TK có NS)', type: 'money', width: 140, total: true },
    { key: 'cost_rate', title: '% thực hiện / NS', width: 130, value: (r) => r.cost_rate, render: (r) => <Rate value={r.cost_rate} /> },
    { key: 'wip', title: 'Chi phí dở dang', type: 'money', width: 130, total: true },
    { key: 'profit', title: 'Lãi (lỗ)', type: 'money', width: 124, total: true, cellClass: (r) => (r.profit < 0 ? 'text-err' : undefined) },
    { key: 'margin', title: 'Biên lãi', width: 80, align: 'right', value: (r) => (r.margin === null ? '' : `${r.margin}%`) },
    { key: 'manager', title: 'Phụ trách', width: 130 },
  ], []);

  return (
    <ReportFrame
      screenKey="project/summary"
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={
        <select className="inp tb-select" value={params.status} onChange={(e) => setParams({ ...params, status: e.target.value })} aria-label="Trạng thái">
          <option value="">Mọi trạng thái</option>
          {Object.entries(PROJECT_STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </select>
      }
    >
      <div className="split">
        <div className="report-head">
          <h2>TỔNG HỢP LÃI LỖ THEO DỰ ÁN</h2>
          <div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · Lãi lỗ = doanh thu (511, 515, 711) − giá vốn, chi phí (632, 635, 641, 642, 811) gắn dự án</div>
          <div className="muted small">Chi phí sản xuất 62x thành giá vốn qua tính giá thành nên không cộng vào lãi lỗ · % thực hiện ngân sách so trên đúng các TK có lập ngân sách · Chi phí dở dang = số dư 154 + 62x chưa kết chuyển đến cuối kỳ</div>
        </div>
        <div className="split-fill">
          <DataGrid rows={data ?? []} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={open}
            storageKey="project-summary" exportName={`Lai lo du an ${params.from}_${params.to}`} emptyText="Chưa có dự án — khai báo ở Danh sách dự án" />
        </div>
      </div>
      {detail && (
        <Dialog title={`${detail.project.code} — ${detail.project.name}`} onClose={() => setDetail(null)} width={980}
          footer={<><span className="grow" /><button className="btn" onClick={() => setDetail(null)}>Đóng</button></>}>
          <div className="muted small">
            Khách hàng: <b>{detail.project.partner_name ?? '—'}</b> · Phụ trách: {detail.project.manager ?? '—'} · Giá trị hợp đồng: <b>{fmtMoney(detail.project.contract_value)}</b>
          </div>
          <table className="plain-table">
            <thead><tr><th>Tài khoản</th><th className="r">Ngân sách</th><th className="r">Thực hiện</th><th className="r">Chênh lệch</th><th>Tỷ lệ</th></tr></thead>
            <tbody>
              {detail.lines.map((l) => {
                const rate = l.budget ? Math.round((l.actual * 1000) / l.budget) / 10 : null;
                return (
                  <tr key={l.account}>
                    <td>{l.account} – {l.name}{l.income && <span className="badge badge-ok pj-tag">thu</span>}</td>
                    <td className="r">{fmtMoney(l.budget)}</td><td className="r">{fmtMoney(l.actual)}</td>
                    <td className="r">{fmtMoney(l.actual - l.budget)}</td>
                    <td><Rate value={rate} invert={l.income} /></td>
                  </tr>
                );
              })}
              {detail.lines.length === 0 && <tr><td colSpan={5} className="muted c">Chưa có phát sinh, ngân sách.</td></tr>}
            </tbody>
          </table>
          <div className="pj-entries">
            <table className="plain-table">
              <thead><tr><th>Ngày</th><th>Số CT</th><th>Diễn giải</th><th>TK</th><th>TK đ.ứng</th><th className="r">Nợ</th><th className="r">Có</th></tr></thead>
              <tbody>
                {detail.entries.map((e, i) => (
                  <tr key={i}>
                    <td>{fmtDate(e.posting_date)}</td>
                    <td><button className="link-btn pj-link" onClick={() => openVoucher(e.voucher_id, e.voucher_type)}>{e.voucher_no}</button></td>
                    <td>{e.description}</td><td>{e.account}</td><td>{e.contra_account}</td>
                    <td className="r">{e.debit ? fmtMoney(e.debit) : ''}</td><td className="r">{e.credit ? fmtMoney(e.credit) : ''}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Dialog>
      )}
    </ReportFrame>
  );
}

// ================================================================ Ngân sách

type BudgetHead = { id: number; year: number; name: string; is_active: boolean; note: string | null; line_count: number; total_cost: number; total_income: number };
type BLine = { account: string | null; job_id: number | null; expense_item_id: number | null; stat_code_id?: number | null; label: string; months: (number | null)[] };
const MONTHS = Array.from({ length: 12 }, (_, i) => i);
const emptyLine = (): BLine => ({ account: null, job_id: null, expense_item_id: null, stat_code_id: null, label: '', months: MONTHS.map(() => 0) });

export function BudgetScreen() {
  const [rows, setRows] = useState<BudgetHead[]>([]);
  const [sel, setSel] = useState<BudgetHead | null>(null);
  const [editing, setEditing] = useState<number | 'new' | null>(null);
  const [loading, setLoading] = useState(false);
  const [dlg, setDlg] = useState<'control' | 'overrides' | null>(null);
  const canEdit = can('budget.edit');

  const load = async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<BudgetHead[]>('/budgets');
      setRows(data);
      setSel((s) => data.find((r) => r.id === (selectId ?? s?.id)) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
  }, []);

  async function remove(r: BudgetHead) {
    if (!(await confirmDialog(<>Xoá ngân sách <b>{r.name}</b> năm {r.year}?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/budgets/${r.id}`);
      toast('Đã xoá.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<BudgetHead>[]>(() => [
    { key: 'year', title: 'Năm', width: 70, align: 'center' },
    { key: 'name', title: 'Tên bản ngân sách', width: 260 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 86 },
    { key: 'line_count', title: 'Số dòng', type: 'number', decimals: 0, width: 80 },
    { key: 'total_income', title: 'Tổng thu', type: 'money', width: 140 },
    { key: 'total_cost', title: 'Tổng chi', type: 'money', width: 140 },
    { key: 'note', title: 'Ghi chú', width: 260 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')}><Plus size={15} /> Thêm</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditing(sel.id)}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <span className="toolbar-sep" />
        <button className="btn" onClick={() => setDlg('control')} data-testid="budget-control"><ShieldAlert size={15} /> Kiểm soát khi phát sinh</button>
        {can('report.view') && <button className="btn" onClick={() => setDlg('overrides')}><History size={15} /> Nhật ký vượt ngân sách</button>}
        <span className="toolbar-sep" />
        <span className="muted small">Mỗi năm một bản "đang dùng" để so sánh thực hiện và kiểm soát chi. TK cấp trên (vd 642) gom mọi TK con; gắn vụ việc / khoản mục phí / bộ phận để lập ngân sách chi tiết.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
          onOpen={(r) => canEdit && setEditing(r.id)} storageKey="budgets" exportName="Ngan sach" emptyText="Chưa có ngân sách" />
      </div>
      {editing !== null && <BudgetEditor id={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={(id) => load(id)} />}
      {dlg === 'control' && <BudgetControlDialog canEdit={canEdit} onClose={() => setDlg(null)} />}
      {dlg === 'overrides' && <BudgetOverridesDialog onClose={() => setDlg(null)} />}
    </div>
  );
}

type ControlSettings = { mode: 'off' | 'warn' | 'block'; period: 'month' | 'ytd' | 'year'; warn_percent: number | null };

/** Tuỳ chọn kiểm soát ngân sách khi phát sinh (165): mức xử lý, kỳ kiểm tra, ngưỡng cảnh báo sớm. */
function BudgetControlDialog({ canEdit, onClose }: { canEdit: boolean; onClose: () => void }) {
  const [f, setF] = useState<ControlSettings | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<ControlSettings>('/budget-control/settings').then((r) => setF({ mode: r.mode, period: r.period, warn_percent: r.warn_percent === null ? null : Number(r.warn_percent) }),
      (e) => setErr(errorText(e)));
  }, []);
  async function save() {
    if (!f) return;
    try {
      await put('/budget-control/settings', f);
      toast('Đã lưu tuỳ chọn kiểm soát ngân sách.');
      onClose();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title="Kiểm soát ngân sách khi phát sinh" onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {canEdit && <button className="btn btn-primary" disabled={!f} onClick={save} data-testid="budget-control-save"><Save size={14} /> Lưu</button>}</>}>
      {f && (
        <div className="form-grid">
          <label className="fld span2"><span>Khi vượt ngân sách</span>
            <select className="inp" value={f.mode} disabled={!canEdit} onChange={(e) => setF({ ...f, mode: e.target.value as ControlSettings['mode'] })} data-testid="budget-mode">
              <option value="off">Tắt — không kiểm tra</option>
              <option value="warn">Cảnh báo — vẫn lưu được (ghi nhật ký)</option>
              <option value="block">Chặn — chỉ người có quyền "vượt ngân sách" lưu được, phải ghi lý do</option>
            </select>
          </label>
          <label className="fld"><span>Kỳ kiểm tra</span>
            <select className="inp" value={f.period} disabled={!canEdit} onChange={(e) => setF({ ...f, period: e.target.value as ControlSettings['period'] })}>
              <option value="month">Tháng phát sinh</option>
              <option value="ytd">Luỹ kế từ đầu năm đến tháng phát sinh</option>
              <option value="year">Cả năm</option>
            </select>
          </label>
          <label className="fld"><span>Cảnh báo sớm khi đã dùng (%)</span>
            <MoneyInput value={f.warn_percent} decimals={2} disabled={!canEdit} onChange={(v) => setF({ ...f, warn_percent: v })} />
          </label>
        </div>
      )}
      <p className="muted small">
        Kiểm tra trên bản ngân sách đang dùng của năm, các dòng chi phí (không gồm TK doanh thu, thu nhập loại 5, 7). Một khoản được so với mọi dòng ngân sách khớp:
        TK (gồm TK con), vụ việc, khoản mục phí, bộ phận (gồm mã con); chiều để trống ở dòng ngân sách là mọi giá trị.
        Còn lại = ngân sách kỳ − thực hiện (sổ cái) − cam kết còn mở. Cam kết: đề nghị mua đang thực hiện (phần chưa đặt mua), đơn mua đang thực hiện
        (phần chưa lập hoá đơn mua đã ghi sổ), đề nghị chi đã gửi / đã duyệt (hoặc đã lập phiếu chưa ghi sổ). Nháp, đã huỷ, bị từ chối không tính.
        Số tiền chưa thuế GTGT, quy VND theo tỷ giá chứng từ; đề nghị chi theo số tiền đề nghị. TK của dòng hàng theo quy tắc hoá đơn mua: hàng có kho →
        TK kho, dịch vụ → TK chi phí của mặt hàng.
        Chặn khi dòng vượt và chứng từ làm tăng số đã dùng (sửa giảm vẫn lưu được).
      </p>
    </Dialog>
  );
}

type OverrideRow = { id: number; doc_kind: 'PR' | 'PO' | 'CR'; doc_no: string; reason: string; details: string; created_at: string; username: string | null; full_name: string | null };
const DOC_KIND: Record<OverrideRow['doc_kind'], string> = { PR: 'Đề nghị mua hàng', PO: 'Đơn mua hàng', CR: 'Đề nghị chi' };

function BudgetOverridesDialog({ onClose }: { onClose: () => void }) {
  const [rows, setRows] = useState<OverrideRow[]>([]);
  const [loading, setLoading] = useState(true);
  useEffect(() => {
    get<OverrideRow[]>('/budget-control/overrides').then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, []);
  const columns = useMemo<Column<OverrideRow>[]>(() => [
    { key: 'created_at', title: 'Thời điểm', width: 140, value: (r) => fmtDateTime(r.created_at) },
    { key: 'doc_kind', title: 'Loại chứng từ', width: 130, value: (r) => DOC_KIND[r.doc_kind] },
    { key: 'doc_no', title: 'Số', width: 110 },
    { key: 'full_name', title: 'Người vượt', width: 150, value: (r) => r.full_name ?? r.username },
    { key: 'reason', title: 'Lý do', width: 260 },
    { key: 'details', title: 'Dòng ngân sách vượt', width: 520 },
  ], []);
  return (
    <Dialog title="Nhật ký vượt ngân sách" onClose={onClose} width="min(1300px, calc(96vw / var(--z, 1)))" footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div style={{ height: 'calc(60vh / var(--z, 1))' }}>
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} storageKey="budget-overrides" exportName="Nhat ky vuot ngan sach"
          emptyText="Chưa có lần vượt ngân sách nào" />
      </div>
    </Dialog>
  );
}

function BudgetEditor({ id, onClose, onSaved }: { id: number | null; onClose: () => void; onSaved: (id: number) => void }) {
  const accounts = useCatalog('accounts');
  const jobs = useCatalog('jobs');
  const [head, setHead] = useState({ year: new Date().getFullYear(), name: 'Kế hoạch năm', is_active: true, note: '' });
  const [lines, setLines] = useState<BLine[]>([emptyLine()]);
  const [growth, setGrowth] = useState<number | null>(10);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const accOpts = useMemo<ComboOption[]>(
    () => accounts.filter((a) => a.is_active && /^[5-8]/.test(a.code) && !a.code.startsWith('911')).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    [accounts]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const [items, setItems] = useState<ComboOption[]>([]);
  const [stats, setStats] = useState<ComboOption[]>([]);
  useEffect(() => {
    get<{ id: number; code: string; name: string }[]>('/expense-items').then((r) => setItems(r.map((e) => ({ value: String(e.id), code: e.code, label: e.name }))), () => setItems([]));
    get<{ id: number; code: string; name: string }[]>('/stat-codes').then((r) => setStats(r.map((e) => ({ value: String(e.id), code: e.code, label: e.name }))), () => setStats([]));
  }, []);
  const showStat = stats.length > 0 || lines.some((l) => !!l.stat_code_id);

  useEffect(() => {
    if (id === null) return;
    get<{ header: BudgetHead; lines: { account: string; job_id: number | null; expense_item_id: number | null; stat_code_id: number | null; label: string | null; months: number[] }[] }>(`/budgets/${id}`).then((d) => {
      setHead({ year: d.header.year, name: d.header.name, is_active: d.header.is_active, note: d.header.note ?? '' });
      setLines(d.lines.map((l) => ({ account: l.account, job_id: l.job_id, expense_item_id: l.expense_item_id ?? null, stat_code_id: l.stat_code_id ?? null, label: l.label ?? '', months: l.months.map(Number) })));
    }, (e) => setErr(errorText(e)));
  }, [id]);

  const setLine = (i: number, patch: Partial<BLine>) => setLines(lines.map((l, k) => (k === i ? { ...l, ...patch } : l)));
  const setMonth = (i: number, m: number, v: number | null) => setLine(i, { months: lines[i].months.map((x, k) => (k === m ? v : x)) });
  const spread = (i: number) => {
    const total = lines[i].months.reduce<number>((s, v) => s + (v ?? 0), 0);
    const each = Math.floor(total / 12 / 1000) * 1000;
    setLine(i, { months: MONTHS.map((m) => (m === 11 ? total - each * 11 : each)) });
  };
  const copyJan = (i: number) => setLine(i, { months: MONTHS.map(() => lines[i].months[0] ?? 0) });

  async function suggest() {
    try {
      const s = await get<BLine[]>('/budgets/suggest', { year: head.year, growth: growth ?? 0 });
      if (s.length === 0) return toast(`Năm ${head.year - 1} chưa có số liệu doanh thu, chi phí.`, 'error');
      if (lines.some((l) => l.account) && !(await confirmDialog(`Thay các dòng hiện có bằng ${s.length} dòng lấy từ thực hiện năm ${head.year - 1}?`, { okText: 'Thay' }))) return;
      setLines(s.map((l) => ({ ...l, label: l.label ?? '' })));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function save() {
    setErr('');
    const clean = lines.filter((l) => l.account || l.months.some((m) => m));
    if (clean.some((l) => !l.account)) return setErr('Có dòng chưa chọn tài khoản.');
    const body = { ...head, note: head.note || null, lines: clean.map((l) => ({ account: l.account, job_id: l.job_id, expense_item_id: l.expense_item_id, stat_code_id: l.stat_code_id ?? null, label: l.label || null, months: l.months.map((m) => m ?? 0) })) };
    setBusy(true);
    try {
      const r = id === null ? await post<{ id: number }>('/budgets', body) : await put<{ id: number }>(`/budgets/${id}`, body);
      toast('Đã lưu ngân sách.');
      onSaved(r.id);
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  const colTotal = (m: number) => lines.reduce((s, l) => s + (l.months[m] ?? 0) * (l.account && /^[57]/.test(l.account) ? 0 : 1), 0);
  return (
    <Dialog title={id === null ? 'Lập ngân sách' : 'Sửa ngân sách'} onClose={onClose} width="calc(96vw / var(--z, 1))"
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}><Save size={14} /> Lưu</button>
      </>}>
      <div className="row-inline budget-head">
        <label className="tb-field">Năm <input className="inp w-80" type="number" value={head.year} onChange={(e) => setHead({ ...head, year: Number(e.target.value) || head.year })} /></label>
        <label className="tb-field">Tên <input className="inp w-220" value={head.name} onChange={(e) => setHead({ ...head, name: e.target.value })} /></label>
        <label className="tb-field fld-check"><input type="checkbox" checked={head.is_active} onChange={(e) => setHead({ ...head, is_active: e.target.checked })} /> Đang dùng để so sánh</label>
        <span className="toolbar-sep" />
        <label className="tb-field">Tăng trưởng % <MoneyInput value={growth} decimals={1} onChange={setGrowth} className="w-80" /></label>
        <button className="btn" onClick={suggest} title="Lấy số thực hiện năm trước × (1 + tăng trưởng)"><Wand2 size={14} /> Lấy từ năm {head.year - 1}</button>
      </div>
      <div className="budget-grid">
        <table className="plain-table">
          <thead>
            <tr>
              <th className="bg-acc">Tài khoản</th><th className="bg-job">Vụ việc</th>{items.length > 0 && <th className="bg-job">Khoản mục phí</th>}{showStat && <th className="bg-job">Bộ phận</th>}<th className="bg-label">Diễn giải</th>
              {MONTHS.map((m) => <th key={m} className="r">T{m + 1}</th>)}<th className="r">Cả năm</th><th />
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => (
              <tr key={i}>
                <td className="bg-acc"><Combo value={l.account} options={accOpts} onChange={(v) => setLine(i, { account: v })} showValue placeholder="TK" dropdownWidth={360} /></td>
                <td className="bg-job"><Combo value={l.job_id ? String(l.job_id) : null} options={jobOpts} onChange={(v) => setLine(i, { job_id: v ? Number(v) : null })} showValue allowClear placeholder="—" dropdownWidth={320} /></td>
                {items.length > 0 && <td className="bg-job"><Combo value={l.expense_item_id ? String(l.expense_item_id) : null} options={items} onChange={(v) => setLine(i, { expense_item_id: v ? Number(v) : null })} showValue allowClear placeholder="—" dropdownWidth={320} /></td>}
                {showStat && <td className="bg-job"><Combo value={l.stat_code_id ? String(l.stat_code_id) : null} options={stats} onChange={(v) => setLine(i, { stat_code_id: v ? Number(v) : null })} showValue allowClear placeholder="—" dropdownWidth={320} /></td>}
                <td className="bg-label"><input className="inp" value={l.label} onChange={(e) => setLine(i, { label: e.target.value })} /></td>
                {MONTHS.map((m) => <td key={m} className="bg-m"><MoneyInput value={l.months[m]} onChange={(v) => setMonth(i, m, v)} /></td>)}
                <td className="r b">{fmtMoney(l.months.reduce<number>((s, v) => s + (v ?? 0), 0))}</td>
                <td className="nowrap">
                  <button className="icon-btn" title="Chép T1 cho cả năm" onClick={() => copyJan(i)}><Copy size={13} /></button>
                  <button className="icon-btn" title="Chia đều tổng năm cho 12 tháng" onClick={() => spread(i)}>÷</button>
                  <button className="icon-btn" title="Xoá dòng" onClick={() => setLines(lines.length > 1 ? lines.filter((_, k) => k !== i) : [emptyLine()])}><Trash2 size={13} /></button>
                </td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr><td colSpan={3 + (items.length > 0 ? 1 : 0) + (showStat ? 1 : 0)} className="b">Tổng chi (không gồm TK loại 5, 7)</td>{MONTHS.map((m) => <td key={m} className="r b">{fmtMoney(colTotal(m))}</td>)}<td className="r b">{fmtMoney(MONTHS.reduce((s, m) => s + colTotal(m), 0))}</td><td /></tr>
          </tfoot>
        </table>
      </div>
      <button className="btn btn-sm" onClick={() => setLines([...lines, emptyLine()])}><Plus size={13} /> Thêm dòng</button>
    </Dialog>
  );
}

// ================================================================ So sánh ngân sách – thực hiện

type CompareRow = {
  id: number; stat_code?: string | null; committed: number; available: number | null;
  account: string; account_name: string | null; label: string | null; job_code: string | null; expense_item_code?: string | null; income: boolean;
  budget: number; actual: number; diff: number; rate: number | null; favorable: boolean; budget_months: number[]; actual_months: number[];
};

export function BudgetCompareScreen() {
  const [budgets, setBudgets] = useState<BudgetHead[]>([]);
  const [budgetId, setBudgetId] = useState<number | null>(null);
  const [m1, setM1] = useState(1);
  const [m2, setM2] = useState(new Date().getMonth() + 1);
  const [data, setData] = useState<{ year: number; rows: CompareRow[] } | null>(null);
  const [loading, setLoading] = useState(false);
  const [drill, setDrill] = useState<CompareRow | null>(null);

  useEffect(() => {
    get<BudgetHead[]>('/budgets').then((b) => {
      setBudgets(b);
      setBudgetId((b.find((x) => x.is_active && x.year === new Date().getFullYear()) ?? b.find((x) => x.is_active) ?? b[0])?.id ?? null);
    }, (e) => toast(errorText(e), 'error'));
  }, []);
  useEffect(() => {
    if (!budgetId) return;
    setLoading(true);
    get<{ year: number; rows: CompareRow[] }>(`/budgets/${budgetId}/compare`, { fromMonth: m1, toMonth: Math.max(m1, m2) })
      .then(setData, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [budgetId, m1, m2]);

  const columns = useMemo<Column<CompareRow>[]>(() => [
    { key: 'account', title: 'TK', width: 70 },
    { key: 'label', title: 'Chỉ tiêu', width: 240, render: (r) => <>{r.label}{r.income && <span className="badge badge-ok pj-tag">thu</span>}</> },
    { key: 'job_code', title: 'Vụ việc', width: 90 },
    { key: 'expense_item_code', title: 'Khoản mục phí', width: 110 },
    { key: 'stat_code', title: 'Bộ phận', width: 90 },
    { key: 'budget', title: 'Ngân sách', type: 'money', width: 140 },
    { key: 'actual', title: 'Thực hiện', type: 'money', width: 140 },
    { key: 'committed', title: 'Cam kết còn mở', type: 'money', width: 130, render: (r) => (r.committed ? <span className="link">{fmtMoney(r.committed)}</span> : '') },
    { key: 'available', title: 'Còn được chi', type: 'money', width: 140, cellClass: (r) => (r.available !== null && r.available < 0 ? 'text-err' : '') },
    { key: 'diff', title: 'Chênh lệch', type: 'money', width: 140, cellClass: (r) => (r.favorable ? 'text-ok' : 'text-err') },
    { key: 'rate', title: 'Tỷ lệ thực hiện', width: 170, value: (r) => r.rate, render: (r) => <Rate value={r.rate} invert={r.income} /> },
    { key: 'favorable', title: 'Đánh giá', width: 110, value: (r) => (r.favorable ? 'Đạt' : r.income ? 'Chưa đạt' : 'Vượt chi'),
      render: (r) => <span className={'badge ' + (r.favorable ? 'badge-ok' : 'badge-err')}>{r.favorable ? 'Đạt' : r.income ? 'Chưa đạt' : 'Vượt chi'}</span> },
  ], []);

  function exportMonthly() {
    if (!data) return;
    exportXlsx(`Ngan sach thuc hien ${data.year}`, `Ngân sách – thực hiện năm ${data.year}`,
      [{ title: 'TK', width: 70 }, { title: 'Chỉ tiêu', width: 220 }, { title: 'Vụ việc', width: 80 }, { title: 'Khoản mục phí', width: 100 }, { title: 'Bộ phận', width: 80 },
        ...MONTHS.flatMap((m) => [{ title: `T${m + 1} NS`, type: 'money', width: 100 }, { title: `T${m + 1} TH`, type: 'money', width: 100 }])],
      data.rows.map((r) => [r.account, r.label, r.job_code, r.expense_item_code ?? null, r.stat_code ?? null, ...MONTHS.flatMap((m) => [r.budget_months[m], r.actual_months[m]])]),
    ).catch((e) => toast(errorText(e), 'error'));
  }

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Ngân sách
          <select className="inp tb-select" value={budgetId ?? ''} onChange={(e) => setBudgetId(Number(e.target.value) || null)}>
            {budgets.map((b) => <option key={b.id} value={b.id}>{b.year} – {b.name}{b.is_active ? ' (đang dùng)' : ''}</option>)}
          </select>
        </label>
        <label className="tb-field">Từ tháng <select className="inp tb-select" value={m1} onChange={(e) => setM1(Number(e.target.value))}>{MONTHS.map((m) => <option key={m} value={m + 1}>{m + 1}</option>)}</select></label>
        <label className="tb-field">đến <select className="inp tb-select" value={m2} onChange={(e) => setM2(Number(e.target.value))}>{MONTHS.map((m) => <option key={m} value={m + 1}>{m + 1}</option>)}</select></label>
        <button className="btn" disabled={!data} onClick={exportMonthly}><FileSpreadsheet size={14} /> Excel theo tháng</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => r.committed && setDrill(r)}
          storageKey="budget-compare" exportName={`So sanh ngan sach ${data?.year ?? ''} T${m1}-T${m2}`}
          emptyText={budgets.length ? 'Ngân sách chưa có dòng' : 'Chưa có ngân sách — lập ở màn Ngân sách'} />
      </div>
      {drill && <CommitmentsDialog row={drill} fromMonth={m1} toMonth={Math.max(m1, m2)} onClose={() => setDrill(null)} />}
    </div>
  );
}

type CommitRow = { doc_kind: 'PR' | 'PO' | 'CR'; doc_id: number; doc_no: string; month: number; account: string | null; job_code: string | null;
  expense_item_code: string | null; stat_code: string | null; amount: number };

/** Cam kết chi còn mở của một dòng ngân sách (165): đề nghị mua, đơn mua, đề nghị chi — bấm đúp mở chứng từ. */
function CommitmentsDialog({ row, fromMonth, toMonth, onClose }: { row: CompareRow; fromMonth: number; toMonth: number; onClose: () => void }) {
  const [rows, setRows] = useState<CommitRow[]>([]);
  const [loading, setLoading] = useState(true);
  useEffect(() => {
    get<CommitRow[]>('/budget-control/commitments', { budgetLineId: row.id, fromMonth, toMonth }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [row.id, fromMonth, toMonth]);
  const columns = useMemo<Column<CommitRow>[]>(() => [
    { key: 'doc_kind', title: 'Loại', width: 140, value: (r) => DOC_KIND[r.doc_kind] },
    { key: 'doc_no', title: 'Số chứng từ', width: 120 },
    { key: 'month', title: 'Tháng', width: 64, align: 'center' },
    { key: 'account', title: 'TK', width: 70 },
    { key: 'job_code', title: 'Vụ việc', width: 90 },
    { key: 'expense_item_code', title: 'Khoản mục', width: 100 },
    { key: 'stat_code', title: 'Bộ phận', width: 90 },
    { key: 'amount', title: 'Cam kết còn mở', type: 'money', width: 140, total: true },
  ], []);
  const open = (r: CommitRow) => drillTo(r.doc_kind === 'PR' ? 'purchase/requests' : r.doc_kind === 'PO' ? 'purchase/orders' : 'cash/requests', { open: r.doc_id });
  return (
    <Dialog title={`Cam kết còn mở — TK ${row.account}${row.label ? ` ${row.label}` : ''} (T${fromMonth}–${toMonth})`} onClose={onClose} width="min(980px, calc(96vw / var(--z, 1)))"
      footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div style={{ height: 'calc(50vh / var(--z, 1))' }}>
        <DataGrid rows={rows} columns={columns} rowKey={(r) => `${r.doc_kind}-${r.doc_id}-${r.month}-${r.account}-${r.job_code}-${r.expense_item_code}-${r.stat_code}`}
          loading={loading} onOpen={open} storageKey="budget-commitments" exportName="Cam ket ngan sach" emptyText="Không có cam kết còn mở" />
      </div>
    </Dialog>
  );
}
