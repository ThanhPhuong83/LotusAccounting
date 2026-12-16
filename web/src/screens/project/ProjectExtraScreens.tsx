import { useCallback, useEffect, useMemo, useState } from 'react';
import { ArrowRightLeft, ClipboardList, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can, screenHidden } from '../../lib/session';
import { PROJECT_STATUS } from './ProjectScreens';

const STATUS = PROJECT_STATUS;

// ================================================================ Tình hình thực hiện dự án

type Progress = {
  id: number; code: string; name: string; status: string; partner_name: string | null; end_date: string | null; days_left: number | null;
  contract_value: number; estimate: number; revenue: number; billed_rate: number | null; spent: number; cost_rate: number | null;
  wip: number; pl_cost: number; profit: number; expected_profit: number | null; expected_margin: number | null; warnings: string;
};

export function ProjectProgressScreen() {
  const [asOf, setAsOf] = useState<string | null>(isoToday());
  const [status, setStatus] = useState('active');
  const [rows, setRows] = useState<Progress[]>([]);
  const [sel, setSel] = useState<Progress | null>(null);
  const [loading, setLoading] = useState(false);
  const [transfer, setTransfer] = useState<Progress | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const data = await get<Progress[]>('/reports/project-progress', { asOf, status: status || null });
      setRows(data);
      setSel((s) => data.find((r) => r.id === s?.id) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [asOf, status]);
  useEffect(() => {
    load();
  }, [load]);

  const pct = (v: number | null) => (v === null ? '' : `${fmtMoney(v, 1)}%`);
  const columns = useMemo<Column<Progress>[]>(() => [
    { key: 'code', title: 'Mã', width: 80 },
    { key: 'name', title: 'Dự án', width: 200 },
    { key: 'partner_name', title: 'Chủ đầu tư / khách hàng', width: 170 },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => STATUS[r.status] ?? r.status },
    { key: 'end_date', title: 'Kết thúc', type: 'date', width: 90 },
    { key: 'days_left', title: 'Còn (ngày)', type: 'number', width: 84, cellClass: (r) => (r.days_left !== null && r.days_left < 0 ? 'text-err' : undefined) },
    { key: 'contract_value', title: 'Giá trị HĐ', type: 'money', width: 124, total: true },
    { key: 'revenue', title: 'Doanh thu luỹ kế', type: 'money', width: 124, total: true },
    { key: 'billed_rate', title: '% xuất HĐ', width: 80, align: 'right', value: (r) => r.billed_rate ?? 0, render: (r) => pct(r.billed_rate) },
    { key: 'estimate', title: 'Dự toán chi phí', type: 'money', width: 124, total: true },
    { key: 'spent', title: 'Chi phí theo dự toán', type: 'money', width: 130, total: true },
    {
      key: 'cost_rate', title: '% dự toán', width: 84, align: 'right', value: (r) => r.cost_rate ?? 0, render: (r) => pct(r.cost_rate),
      cellClass: (r) => ((r.cost_rate ?? 0) > 100 ? 'text-err' : undefined),
    },
    { key: 'wip', title: 'Dở dang (154, 62x)', type: 'money', width: 124, total: true },
    { key: 'pl_cost', title: 'Giá vốn, chi phí', type: 'money', width: 120, total: true },
    { key: 'profit', title: 'Lãi luỹ kế', type: 'money', width: 120, total: true, cellClass: (r) => (r.profit < 0 ? 'text-err' : undefined) },
    { key: 'expected_profit', title: 'Lãi dự kiến', type: 'money', width: 120, total: true },
    { key: 'expected_margin', title: '% lãi dự kiến', width: 90, align: 'right', value: (r) => r.expected_margin ?? 0, render: (r) => pct(r.expected_margin) },
    { key: 'warnings', title: 'Cảnh báo', width: 260, cellClass: (r) => (r.warnings ? 'text-err' : undefined) },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Đến ngày <DateInput value={asOf} onChange={setAsOf} /></label>
        <select className="inp tb-select" aria-label="Trạng thái" value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">Mọi trạng thái</option>
          {Object.entries(STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </select>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        {!screenHidden('project/estimates') && <button className="btn" disabled={!sel} onClick={() => sel && drillTo('project/estimates', { jobId: sel.id })}><ClipboardList size={15} /> Dự toán chi phí</button>}
        <button className="btn btn-primary" disabled={!sel || !can('voucher.post')} onClick={() => sel && setTransfer(sel)}><ArrowRightLeft size={15} /> Kết chuyển giá vốn</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} totalsOnTop loading={loading}
          rowClass={(r) => (r.warnings ? 'row-overdue' : undefined)}
          storageKey="project-progress" exportName={`Tinh hinh thuc hien du an ${asOf}`} emptyText="Không có dự án" />
      </div>
      {transfer && <TransferDialog job={transfer} onClose={() => setTransfer(null)} onDone={() => { setTransfer(null); load(); }} />}
    </div>
  );
}

type Plan = { code: string; contract_value: number; estimate: number; revenue: number; wip154: number; recognized: number; method: string; target: number; suggested: number };

function TransferDialog({ job, onClose, onDone }: { job: Progress; onClose: () => void; onDone: () => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [method, setMethod] = useState<'all' | 'revenue'>(job.contract_value > 0 && job.estimate > 0 ? 'revenue' : 'all');
  const [plan, setPlan] = useState<Plan | null>(null);
  const [amount, setAmount] = useState<number | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!date) return;
    setErr('');
    get<Plan>(`/projects/${job.id}/cost-transfer`, { date, method }).then((p) => { setPlan(p); setAmount(p.suggested || null); }, (e) => { setPlan(null); setErr(errorText(e)); });
  }, [job.id, date, method]);
  async function go() {
    setBusy(true);
    setErr('');
    try {
      const r = await post<{ voucher_no: string; amount: number }>(`/projects/${job.id}/cost-transfer`, { date, method, amount });
      toast(`Đã lập ${r.voucher_no} — ${fmtMoney(r.amount)}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Kết chuyển giá vốn — ${job.code} · ${job.name}`} onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Lập phiếu kế toán Nợ 632 / Có 154 gắn dự án, ghi sổ ngay.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy || !amount} onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Cách tính</span>
          <select className="inp" value={method} onChange={(e) => setMethod(e.target.value as 'all' | 'revenue')}>
            <option value="revenue">Theo tỷ lệ doanh thu (dự toán × doanh thu / giá trị HĐ)</option>
            <option value="all">Toàn bộ chi phí dở dang</option>
          </select>
        </label>
      </div>
      {plan && (
        <table className="plain-table">
          <tbody>
            <tr><td>Giá trị hợp đồng</td><td className="num">{fmtMoney(plan.contract_value)}</td><td>Dự toán chi phí</td><td className="num">{fmtMoney(plan.estimate)}</td></tr>
            <tr><td>Doanh thu luỹ kế</td><td className="num">{fmtMoney(plan.revenue)}</td><td>Dở dang TK 154</td><td className="num">{fmtMoney(plan.wip154)}</td></tr>
            <tr><td>Giá vốn đã kết chuyển</td><td className="num">{fmtMoney(plan.recognized)}</td><td>Giá vốn luỹ kế cần có</td><td className="num">{fmtMoney(plan.target)}</td></tr>
            <tr><td colSpan={3}><b>Kết chuyển lần này</b> <span className="muted small">(đề xuất {fmtMoney(plan.suggested)}, tối đa {fmtMoney(plan.wip154)})</span></td>
              <td><MoneyInput value={amount} onChange={setAmount} /></td></tr>
          </tbody>
        </table>
      )}
    </Dialog>
  );
}

// ================================================================ Dự toán chi phí dự án

type EstLine = { account: string; name: string | null; amount: number; note: string | null; actual: number; remaining: number; rate: number | null };
type EstData = { lines: EstLine[]; other: { account: string; name: string | null; actual: number }[] };
type Edit = { account: string | null; amount: number | null; note: string };

export function ProjectEstimateScreen() {
  const jobs = useCatalog('jobs');
  const accounts = useCatalog('accounts');
  const [drill] = useState(() => takeDrill<{ jobId?: number }>('project/estimates'));
  const [jobId, setJobId] = useState<number | null>(drill?.jobId ?? null);
  const [data, setData] = useState<EstData | null>(null);
  const [lines, setLines] = useState<Edit[]>([]);
  const [busy, setBusy] = useState(false);
  const canEdit = can('budget.edit');
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const accOpts = useMemo<ComboOption[]>(
    () => accounts.filter((a) => a.is_active && /^(154|62|63|64|811)/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    [accounts],
  );
  const job = jobs.find((j) => j.id === jobId);

  const load = useCallback(async (id = jobId) => {
    if (!id) return;
    try {
      const r = await get<EstData>(`/projects/${id}/estimates`);
      setData(r);
      setLines(r.lines.length ? r.lines.map((l) => ({ account: l.account, amount: Number(l.amount), note: l.note ?? '' })) : [{ account: null, amount: null, note: '' }]);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }, [jobId]);
  useEffect(() => {
    load();
  }, [load]);

  async function save() {
    if (!jobId) return;
    const clean = lines.filter((l) => l.account || l.amount);
    if (clean.some((l) => !l.account)) return toast('Có dòng chưa chọn TK.', 'error');
    setBusy(true);
    try {
      const r = await put<{ total: number }>(`/projects/${jobId}/estimates`, { lines: clean.map((l) => ({ account: l.account, amount: l.amount ?? 0, note: l.note.trim() || null })) });
      toast(`Đã lưu dự toán ${fmtMoney(r.total)}.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const actual = (acc: string | null) => data?.lines.find((l) => l.account === acc);
  const total = lines.reduce((s, l) => s + (l.amount ?? 0), 0);
  const spent = data?.lines.reduce((s, l) => s + Number(l.actual), 0) ?? 0;
  const contract = Number(job?.contract_value ?? 0);
  const setLine = (i: number, patch: Partial<Edit>) => setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...patch } : l)));

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Dự án <span style={{ width: 300 }}><Combo value={jobId ? String(jobId) : null} options={jobOpts} dropdownWidth={420} onChange={(v) => setJobId(v ? Number(v) : null)} /></span></label>
        <button className="btn btn-primary" disabled={!jobId || busy || !canEdit} onClick={save}><Save size={14} /> Lưu dự toán</button>
        <span className="toolbar-sep" />
        {job && <span className="muted small">
          Giá trị HĐ {fmtMoney(contract)} · dự toán {fmtMoney(total)} · lãi dự kiến {contract ? `${fmtMoney(contract - total)} (${fmtMoney(((contract - total) / contract) * 100, 1)}%)` : '—'}
          {job.end_date ? ` · kết thúc ${fmtDate(job.end_date)}` : ''}
        </span>}
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        {!jobId && <div className="muted pad">Chọn dự án để lập dự toán chi phí.</div>}
        {jobId && (
          <div className="from-inv-wrap">
            <table className="plain-table">
              <thead><tr>
                <th style={{ width: 32 }}>#</th><th style={{ width: 300 }}>Tài khoản chi phí</th><th className="num" style={{ width: 150 }}>Dự toán</th>
                <th className="num">Thực hiện luỹ kế</th><th className="num">Còn lại</th><th className="num">% thực hiện</th><th>Ghi chú</th><th style={{ width: 36 }} />
              </tr></thead>
              <tbody>
                {lines.map((l, i) => {
                  const a = actual(l.account);
                  return (
                    <tr key={i} className={a && (a.rate ?? 0) > 100 ? 'row-overdue' : ''}>
                      <td className="muted center">{i + 1}</td>
                      <td><Combo value={l.account} options={accOpts} showValue dropdownWidth={420} disabled={!canEdit} onChange={(v) => setLine(i, { account: v })} /></td>
                      <td><MoneyInput value={l.amount} disabled={!canEdit} onChange={(v) => setLine(i, { amount: v })} /></td>
                      <td className="num">{a ? fmtMoney(a.actual) : ''}</td>
                      <td className="num">{a ? fmtMoney(a.remaining) : ''}</td>
                      <td className="num">{a?.rate !== null && a?.rate !== undefined ? `${fmtMoney(a.rate, 1)}%` : ''}</td>
                      <td><input className="inp" value={l.note} disabled={!canEdit} onChange={(e) => setLine(i, { note: e.target.value })} /></td>
                      <td><button className="icon-btn" title="Xoá dòng" disabled={!canEdit} onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><Trash2 size={15} /></button></td>
                    </tr>
                  );
                })}
              </tbody>
              <tfoot>
                <tr>
                  <td colSpan={2}><button className="btn btn-sm" disabled={!canEdit} onClick={() => setLines((ls) => [...ls, { account: null, amount: null, note: '' }])}><Plus size={14} /> Thêm dòng</button></td>
                  <td className="num"><b>{fmtMoney(total)}</b></td><td className="num"><b>{fmtMoney(spent)}</b></td><td className="num"><b>{fmtMoney(total - spent)}</b></td>
                  <td className="num"><b>{total ? `${fmtMoney((spent / total) * 100, 1)}%` : ''}</b></td><td colSpan={2} />
                </tr>
              </tfoot>
            </table>
            {(data?.other.length ?? 0) > 0 && (
              <div className="form-error small pad">Chi phí phát sinh ở TK chưa có dự toán: {data!.other.map((o) => `${o.account} ${fmtMoney(o.actual)}`).join(' · ')}</div>
            )}
            <div className="muted small pad">
              Dự toán cho cả đời dự án, mỗi TK một dòng (TK tổng hợp như 627 gồm mọi TK con; không dự toán cùng lúc TK cha và TK con).
              Thực hiện luỹ kế tính theo vụ việc, không gồm bút toán kết chuyển (KC, giá thành) và phần chuyển dở dang 154 sang giá vốn.
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
