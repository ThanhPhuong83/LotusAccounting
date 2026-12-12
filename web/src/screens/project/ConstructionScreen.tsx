import { useCallback, useEffect, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, Eye, FileText, Pencil, Plus, RefreshCw, Save, Trash2, XCircle } from 'lucide-react';
import { DataGrid, type Column, type MenuItem } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';

// ================================================================ Hợp đồng xây dựng theo Chuẩn mực kế toán số 15 (168)
// Thiết lập trên hợp đồng bán + vụ việc; dự toán theo lần điều chỉnh; khoản thay đổi / thưởng / thanh toán khác chờ chấp thuận; kỳ ghi nhận doanh thu, giá vốn
// theo phần công việc hoàn thành (phiếu kế toán phần chênh lệch luỹ kế); phải thu / phải trả theo tiến độ kế hoạch (dư Nợ / Có TK 337).

type Opt = { code: string; name: string };
type Meta = { billing_methods: Opt[]; progress_methods: Opt[]; variation_kinds: Opt[] };
type Row = {
  id: number; contract_code: string; contract_name: string; partner_code: string; partner_name: string; job_code: string; billing_method: 'plan' | 'volume';
  progress_method: string; status: string; total_revenue: number; total_cost: number; expected_profit: number; cost_incurred: number; percent: number | null;
  last_period: string | null; cum_revenue: number; cum_cost: number; billed: number; progress_receivable: number; progress_payable: number; wip: number;
  stale: boolean; voucher_missing: boolean; pending_variations: number;
};
type Contract = {
  id: number; contract_id: number; contract_code: string; contract_name: string; partner_name: string; contract_value: number; job_id: number; job_code: string;
  job_name: string; billing_method: 'plan' | 'volume'; progress_method: 'cost' | 'survey' | 'physical'; revenue_account: string; billing_account: string;
  wip_account: string; cost_account: string; direct_accounts: string; physical_unit: string | null; physical_total: number | null; prior_cost: number;
  prior_revenue: number; prior_cost_recognized: number; prior_billed: number; status: string; note: string | null;
};
type Estimate = { id: number; effective_date: string; base_revenue: number; total_cost: number; reason: string | null; created_by_name: string | null };
type Variation = {
  id: number; kind: string; description: string; amount: number; cost_change: number; status: 'pending' | 'approved' | 'rejected'; decided_date: string | null;
  decision_note: string | null; decided_by_name: string | null; created_by_name: string | null;
};
type Period = {
  id: number; period_end: string; method: string; reliable: boolean; total_revenue: number; total_cost: number; cost_incurred: number; excluded_cost: number;
  excluded_note: string | null; percent: number | null; billed: number; cum_revenue: number; cum_cost: number; revenue_this: number; cost_this: number;
  voucher_id: number | null; voucher_no: string | null; evidence: string | null; created_by_name: string | null;
};
type Detail = { contract: Contract; estimates: Estimate[]; variations: Variation[]; periods: Period[] };
type Preview = {
  period_end: string; prev_end: string | null; total_revenue: number; total_cost: number; expected_profit: number; cost_incurred: number; unallocated: number;
  excluded_cost: number; percent: number | null; billed: number; invoiced_revenue: number; prev_revenue: number; prev_cost: number; cum_revenue: number;
  cum_cost: number; revenue_this: number; cost_this: number; progress_receivable: number; progress_payable: number; wip_after: number;
  entries: { debit: string; credit: string; amount: number; description: string }[]; warnings: string[];
};

const monthEnd = (d = new Date()) => new Date(d.getFullYear(), d.getMonth() + 1, 0, 12).toISOString().slice(0, 10);
const pct = (v: number | null | undefined) => (v == null ? '' : `${Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 2 })}%`);
const statusName: Record<string, string> = { pending: 'Chờ chấp thuận', approved: 'Đã chấp thuận', rejected: 'Không chấp thuận' };

export function ConstructionScreen() {
  const [meta, setMeta] = useState<Meta | null>(null);
  const [asOf, setAsOf] = useState<string | null>(monthEnd());
  const [rows, setRows] = useState<Row[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Row | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [edit, setEdit] = useState<Contract | 'new' | null>(null);
  const editable = can('voucher.edit');

  useEffect(() => { get<Meta>('/construction/meta').then(setMeta, (e) => toast(errorText(e), 'error')); }, []);
  const load = useCallback(() => {
    setLoading(true);
    get<Row[]>('/construction', { asOf: asOf ?? undefined }).then((r) => { setRows(r); setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null)); },
      (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [asOf]);
  useEffect(() => load(), [load]);
  const loadDetail = useCallback(() => {
    if (!sel) { setDetail(null); return; }
    get<Detail>(`/construction/${sel.id}`).then(setDetail, (e) => toast(errorText(e), 'error'));
  }, [sel?.id]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => loadDetail(), [loadDetail]);
  const reload = () => { load(); loadDetail(); };

  const menu = (r: Row): MenuItem[] => !editable ? [] : [
    { label: 'Sửa thiết lập…', icon: <Pencil size={14} />, onClick: () => void get<Detail>(`/construction/${r.id}`).then((d) => setEdit(d.contract), (e) => toast(errorText(e), 'error')) },
    { label: 'Xoá thiết lập', icon: <Trash2 size={14} />, danger: true, onClick: () => void (async () => {
      if (!(await confirmDialog(`Xoá thiết lập hợp đồng xây dựng ${r.contract_code}? (chỉ khi chưa có kỳ ghi nhận)`, { danger: true }))) return;
      try { await del(`/construction/${r.id}`); toast('Đã xoá.'); setSel(null); load(); } catch (e) { toast(errorText(e), 'error'); }
    })() },
  ];
  const flag = (r: Row) => {
    const w: string[] = [];
    if (r.stale) w.push('Chi phí kỳ đã ghi nhận đã đổi');
    if (r.voucher_missing) w.push('Phiếu ghi nhận bị xoá');
    if (r.pending_variations) w.push(`${r.pending_variations} khoản chờ chấp thuận`);
    if (r.expected_profit < 0) w.push('Lỗ dự kiến');
    return w.length ? <span className="badge badge-warn" title={w.join('; ')}>{w.join('; ')}</span> : null;
  };
  const cols: Column<Row>[] = [
    { key: 'contract_code', title: 'Hợp đồng', width: 110 },
    { key: 'partner_name', title: 'Khách hàng', width: 170 },
    { key: 'job_code', title: 'Vụ việc', width: 80 },
    { key: 'billing_method', title: 'Thanh toán', width: 120, value: (r) => (r.billing_method === 'plan' ? 'Tiến độ kế hoạch' : 'Khối lượng thực hiện') },
    { key: 'total_revenue', title: 'Tổng doanh thu', type: 'money', width: 125, total: true },
    { key: 'total_cost', title: 'Tổng chi phí dự toán', type: 'money', width: 125, total: true },
    { key: 'expected_profit', title: 'Lãi (lỗ) dự kiến', type: 'money', width: 120, total: true },
    { key: 'cost_incurred', title: 'Chi phí đã phát sinh', type: 'money', width: 125, total: true },
    { key: 'percent', title: 'Hoàn thành', width: 85, value: (r) => pct(r.percent) },
    { key: 'last_period', title: 'Ghi nhận đến', type: 'date', width: 95 },
    { key: 'cum_revenue', title: 'Doanh thu luỹ kế', type: 'money', width: 125, total: true },
    { key: 'cum_cost', title: 'Giá vốn luỹ kế', type: 'money', width: 125, total: true },
    { key: 'billed', title: 'Hoá đơn theo tiến độ', type: 'money', width: 125, total: true },
    { key: 'progress_receivable', title: 'Phải thu theo tiến độ', type: 'money', width: 125, total: true },
    { key: 'progress_payable', title: 'Phải trả theo tiến độ', type: 'money', width: 125, total: true },
    { key: 'wip', title: 'Chi phí dở dang', type: 'money', width: 120, total: true },
    { key: 'stale', title: 'Lưu ý', width: 220, render: flag, value: () => '' },
  ];

  return (
    <div className="split">
      <div className="toolbar">
        <span className="muted">Số liệu đến ngày</span><DateInput value={asOf} onChange={setAsOf} />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Nạp</button>
        <button className="btn" onClick={() => void download(`/construction/export?asOf=${asOf ?? ''}`, `Hop dong xay dung ${asOf ?? ''}.xlsx`)}><Download size={14} /> Excel</button>
        <span className="grow" />
        {editable && <button className="btn btn-primary" onClick={() => setEdit('new')} data-testid="cc-new"><Plus size={14} /> Thiết lập hợp đồng</button>}
      </div>
      <div className="split-fill" style={{ minHeight: 180 }}>
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} rowMenu={menu} loading={loading}
          storageKey="project/construction" exportName="Hop dong xay dung" emptyText="Chưa thiết lập hợp đồng xây dựng — chọn Thiết lập hợp đồng" />
      </div>
      {detail && meta && <DetailPanel d={detail} meta={meta} onChanged={reload} />}
      {!detail && <p className="muted small">Chọn một hợp đồng để xem dự toán, khoản thay đổi và các kỳ ghi nhận. Phải thu / phải trả theo tiến độ kế hoạch là dư Nợ / Có TK 337
        của từng hợp đồng (đoạn 37–41); B01 trình bày vào phải thu khác / phải trả khác ngắn hạn.</p>}
      {edit && meta && <SetupDialog meta={meta} value={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onDone={() => { setEdit(null); reload(); }} />}
    </div>
  );
}

// ---------------------------------------------------------------- chi tiết
function DetailPanel({ d, meta, onChanged }: { d: Detail; meta: Meta; onChanged: () => void }) {
  const [tab, setTab] = useState<'periods' | 'estimates' | 'variations'>('periods');
  const [dlg, setDlg] = useState<'period' | 'estimate' | 'variation' | Variation | null>(null);
  const c = d.contract;
  const editable = can('voucher.edit');
  const canPost = can('voucher.post');
  async function run(f: () => Promise<unknown>, ok: string) {
    try { await f(); toast(ok); onChanged(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const kindName = (k: string) => meta.variation_kinds.find((x) => x.code === k)?.name ?? k;
  const last = d.periods[d.periods.length - 1];
  const pCols: Column<Period>[] = [
    { key: 'period_end', title: 'Đến ngày', type: 'date', width: 95 },
    { key: 'reliable', title: 'Ước tính', width: 110, value: (p) => (p.reliable ? 'Đáng tin cậy' : 'Không tin cậy') },
    { key: 'total_revenue', title: 'Tổng doanh thu', type: 'money', width: 120 },
    { key: 'total_cost', title: 'Tổng chi phí', type: 'money', width: 120 },
    { key: 'cost_incurred', title: 'CP đã phát sinh', type: 'money', width: 120 },
    { key: 'excluded_cost', title: 'CP loại trừ', type: 'money', width: 105 },
    { key: 'percent', title: '%', width: 70, value: (p) => pct(p.percent) },
    { key: 'cum_revenue', title: 'DT luỹ kế', type: 'money', width: 120 },
    { key: 'cum_cost', title: 'GV luỹ kế', type: 'money', width: 120 },
    { key: 'revenue_this', title: 'DT kỳ này', type: 'money', width: 115, total: true },
    { key: 'cost_this', title: 'GV kỳ này', type: 'money', width: 115, total: true },
    { key: 'billed', title: 'Hoá đơn luỹ kế', type: 'money', width: 120 },
    { key: 'voucher_no', title: 'Phiếu', width: 100 },
    { key: 'evidence', title: 'Căn cứ / ghi chú', width: 240, value: (p) => [p.evidence, p.excluded_note].filter(Boolean).join(' · ') },
    { key: 'created_by_name', title: 'Người lập', width: 120 },
  ];
  const pMenu = (p: Period): MenuItem[] => [
    { label: 'Mở phiếu ghi nhận', icon: <FileText size={14} />, disabled: !p.voucher_id, onClick: () => openVoucher('PK', p.voucher_id!) },
    ...(canPost ? ['sep' as const, { label: 'Xoá kỳ ghi nhận (kỳ cuối)', icon: <Trash2 size={14} />, danger: true, disabled: p.id !== last?.id,
      onClick: () => void (async () => { if (await confirmDialog(`Xoá kỳ ghi nhận đến ${fmtDate(p.period_end)} và phiếu ${p.voucher_no ?? ''}?`, { danger: true }))
        await run(() => del(`/construction/${c.id}/periods/${p.id}`), 'Đã xoá kỳ ghi nhận.'); })() }] : []),
  ];
  const eCols: Column<Estimate>[] = [
    { key: 'effective_date', title: 'Hiệu lực từ', type: 'date', width: 100 },
    { key: 'base_revenue', title: 'Doanh thu hợp đồng', type: 'money', width: 140 },
    { key: 'total_cost', title: 'Tổng chi phí dự toán', type: 'money', width: 140 },
    { key: 'reason', title: 'Căn cứ', width: 360 },
    { key: 'created_by_name', title: 'Người lập', width: 130 },
  ];
  const eMenu = (e: Estimate): MenuItem[] => !editable ? [] : [{ label: 'Xoá lần dự toán', icon: <Trash2 size={14} />, danger: true,
    onClick: () => void (async () => { if (await confirmDialog('Xoá lần dự toán này?', { danger: true })) await run(() => del(`/construction/${c.id}/estimates/${e.id}`), 'Đã xoá.'); })() }];
  const vCols: Column<Variation>[] = [
    { key: 'kind', title: 'Loại', width: 200, value: (v) => kindName(v.kind) },
    { key: 'description', title: 'Nội dung', width: 260 },
    { key: 'amount', title: 'Doanh thu tăng (giảm)', type: 'money', width: 140 },
    { key: 'cost_change', title: 'Chi phí tăng (giảm)', type: 'money', width: 130 },
    { key: 'status', title: 'Trạng thái', width: 120, render: (v) => <span className={'badge ' + (v.status === 'approved' ? 'badge-ok' : v.status === 'pending' ? 'badge-warn' : '')}>{statusName[v.status]}</span> },
    { key: 'decided_date', title: 'Ngày quyết định', type: 'date', width: 105 },
    { key: 'decision_note', title: 'Căn cứ chấp thuận', width: 220 },
    { key: 'decided_by_name', title: 'Người duyệt', width: 120 },
    { key: 'created_by_name', title: 'Người lập', width: 120 },
  ];
  const vMenu = (v: Variation): MenuItem[] => [
    ...(canPost ? [{ label: 'Chấp thuận / không chấp thuận…', icon: <CheckCircle2 size={14} />, disabled: v.status !== 'pending', onClick: () => setDlg(v) }] : []),
    ...(editable ? [{ label: 'Xoá khoản chờ', icon: <Trash2 size={14} />, danger: true, disabled: v.status !== 'pending',
      onClick: () => void (async () => { if (await confirmDialog('Xoá khoản thay đổi đang chờ?', { danger: true })) await run(() => del(`/construction/variations/${v.id}`), 'Đã xoá.'); })() }] : []),
  ];
  return (
    <div className="card" style={{ marginTop: 8, display: 'flex', flexDirection: 'column', minHeight: 300 }} data-testid="cc-detail">
      <div className="toolbar">
        <b>{c.contract_code} — {c.contract_name}</b>
        <span className="muted small">{c.partner_name} · vụ việc {c.job_code} · {c.billing_method === 'plan' ? 'tiến độ kế hoạch' : 'khối lượng thực hiện'} ·
          {' '}{meta.progress_methods.find((x) => x.code === c.progress_method)?.name.toLowerCase()} · TK {c.billing_account} / {c.revenue_account} / {c.cost_account} / {c.wip_account}</span>
        <span className="grow" />
        <div className="seg">
          <button className={tab === 'periods' ? 'on' : ''} onClick={() => setTab('periods')}>Kỳ ghi nhận ({d.periods.length})</button>
          <button className={tab === 'estimates' ? 'on' : ''} onClick={() => setTab('estimates')}>Dự toán ({d.estimates.length})</button>
          <button className={tab === 'variations' ? 'on' : ''} onClick={() => setTab('variations')}>Khoản thay đổi ({d.variations.length})</button>
        </div>
        {tab === 'periods' && canPost && c.status === 'active' && <button className="btn btn-primary" onClick={() => setDlg('period')} data-testid="cc-period"><Plus size={14} /> Ghi nhận kỳ</button>}
        {tab === 'estimates' && editable && <button className="btn" onClick={() => setDlg('estimate')} data-testid="cc-estimate"><Plus size={14} /> Lần dự toán</button>}
        {tab === 'variations' && editable && <button className="btn" onClick={() => setDlg('variation')} data-testid="cc-variation"><Plus size={14} /> Khoản thay đổi</button>}
      </div>
      <div style={{ flex: 1, minHeight: 220 }}>
        {tab === 'periods' && <DataGrid rows={d.periods} columns={pCols} rowKey={(p) => p.id} rowMenu={pMenu} onOpen={(p) => (p.voucher_id ? openVoucher('PK', p.voucher_id) : undefined)}
          storageKey="project/construction/periods" exportName="Ky ghi nhan hop dong xay dung" emptyText="Chưa ghi nhận kỳ nào" />}
        {tab === 'estimates' && <DataGrid rows={d.estimates} columns={eCols} rowKey={(e) => e.id} rowMenu={eMenu} storageKey="project/construction/estimates" emptyText="Chưa có dự toán" />}
        {tab === 'variations' && <DataGrid rows={d.variations} columns={vCols} rowKey={(v) => v.id} rowMenu={vMenu} storageKey="project/construction/variations" emptyText="Không có khoản thay đổi" />}
      </div>
      <p className="muted small">Dự toán điều chỉnh có hiệu lực sau kỳ ghi nhận cuối (thay đổi ước tính, không sửa kỳ trước — đoạn 36). Khoản thay đổi, thưởng, bồi thường chỉ tính vào
        doanh thu hợp đồng khi được chấp thuận (đoạn 13–15); người lập không tự chấp thuận.</p>
      {dlg === 'period' && <PeriodDialog c={c} last={last} onClose={() => setDlg(null)} onDone={() => { setDlg(null); onChanged(); }} />}
      {dlg === 'estimate' && <EstimateDialog c={c} onClose={() => setDlg(null)} onDone={() => { setDlg(null); onChanged(); }} />}
      {dlg === 'variation' && <VariationDialog c={c} meta={meta} onClose={() => setDlg(null)} onDone={() => { setDlg(null); onChanged(); }} />}
      {dlg && typeof dlg === 'object' && <DecideDialog v={dlg} kind={kindName(dlg.kind)} onClose={() => setDlg(null)} onDone={() => { setDlg(null); onChanged(); }} />}
    </div>
  );
}

function Footer({ err, onClose, onOk, okText, testId, extra }: { err: string; onClose: () => void; onOk: () => void; okText: string; testId: string; extra?: React.ReactNode }) {
  return <>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}{extra}
    <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={onOk} data-testid={testId}><Save size={14} /> {okText}</button></>;
}

// ---------------------------------------------------------------- thiết lập
function SetupDialog({ meta, value, onClose, onDone }: { meta: Meta; value: Contract | null; onClose: () => void; onDone: () => void }) {
  type Opts = { contracts: { id: number; code: string; name: string; value: number; job_id: number | null; partner_name: string }[]; jobs: { id: number; code: string; name: string }[] };
  const [opts, setOpts] = useState<Opts>({ contracts: [], jobs: [] });
  const [f, setF] = useState(() => ({
    contract_id: value?.contract_id ?? null as number | null, job_id: value?.job_id ?? null as number | null, billing_method: value?.billing_method ?? 'plan',
    progress_method: value?.progress_method ?? 'cost', revenue_account: value?.revenue_account ?? '5112', billing_account: value?.billing_account ?? '337',
    wip_account: value?.wip_account ?? '154', cost_account: value?.cost_account ?? '632', direct_accounts: value?.direct_accounts ?? '621,622,623,627',
    physical_unit: value?.physical_unit ?? '', physical_total: value?.physical_total ?? null as number | null, prior_cost: value?.prior_cost ?? 0,
    prior_revenue: value?.prior_revenue ?? 0, prior_cost_recognized: value?.prior_cost_recognized ?? 0, prior_billed: value?.prior_billed ?? 0,
    status: value?.status ?? 'active', note: value?.note ?? '',
  }));
  const [err, setErr] = useState('');
  useEffect(() => { get<Opts>('/construction/options').then(setOpts, (e) => setErr(errorText(e))); }, []);
  const set = (p: Partial<typeof f>) => setF((x) => ({ ...x, ...p }));
  const contractOpts = [...(value ? [{ value: String(value.contract_id), label: `${value.contract_code} – ${value.contract_name}` }] : []),
    ...opts.contracts.map((k) => ({ value: String(k.id), label: `${k.code} – ${k.name} (${k.partner_name}, ${fmtMoney(k.value)})` }))];
  const jobOpts = [...(value ? [{ value: String(value.job_id), label: `${value.job_code} – ${value.job_name}` }] : []),
    ...opts.jobs.map((j) => ({ value: String(j.id), label: `${j.code} – ${j.name}` }))];
  async function ok() {
    const body = { ...f, physical_unit: f.physical_unit || null, note: f.note || null, physical_total: f.physical_total };
    try {
      if (value) await put(`/construction/${value.id}`, body); else await post('/construction', body);
      toast('Đã lưu thiết lập hợp đồng xây dựng.');
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  const txt = (k: keyof typeof f, label: string, w = 1) => <label className="fld" style={{ flex: w }}><span>{label}</span>
    <input value={String(f[k] ?? '')} onChange={(e) => set({ [k]: e.target.value } as Partial<typeof f>)} /></label>;
  const money = (k: keyof typeof f, label: string) => <label className="fld" style={{ flex: 1 }}><span>{label}</span>
    <MoneyInput value={f[k] as number | null} onChange={(v) => set({ [k]: v ?? 0 } as Partial<typeof f>)} /></label>;
  return (
    <Dialog title={value ? `Sửa thiết lập ${value.contract_code}` : 'Thiết lập hợp đồng xây dựng'} onClose={onClose} width={820}
      footer={<Footer err={err} onClose={onClose} onOk={() => void ok()} okText="Lưu" testId="cc-setup-ok" />}>
      <div className="cc-row">
        <label className="fld" style={{ flex: 2 }}><span>Hợp đồng bán</span>
          <Combo value={f.contract_id == null ? null : String(f.contract_id)} options={contractOpts} dropdownWidth={520}
            onChange={(v) => { const k = opts.contracts.find((x) => String(x.id) === v); set({ contract_id: v ? Number(v) : null, ...(k?.job_id && !f.job_id ? { job_id: k.job_id } : {}) }); }} /></label>
        <label className="fld" style={{ flex: 1 }}><span>Vụ việc (công trình)</span>
          <Combo value={f.job_id == null ? null : String(f.job_id)} options={jobOpts} onChange={(v) => set({ job_id: v ? Number(v) : null })} dropdownWidth={380} /></label>
      </div>
      <div className="cc-row">
        <label className="fld" style={{ flex: 1 }}><span>Cách thanh toán theo hợp đồng</span>
          <select value={f.billing_method} onChange={(e) => set({ billing_method: e.target.value as 'plan' | 'volume' })} data-testid="cc-billing">
            {meta.billing_methods.map((m) => <option key={m.code} value={m.code}>{m.name}</option>)}</select></label>
      </div>
      {f.billing_method === 'plan' && <div className="cc-row">
        <label className="fld" style={{ flex: 2 }}><span>Phương pháp xác định phần công việc hoàn thành (đoạn 30)</span>
          <select value={f.progress_method} onChange={(e) => set({ progress_method: e.target.value as Contract['progress_method'] })}>
            {meta.progress_methods.map((m) => <option key={m.code} value={m.code}>{m.name}</option>)}</select></label>
        {f.progress_method === 'physical' && <>{txt('physical_unit', 'Đơn vị khối lượng')}{money('physical_total', 'Tổng khối lượng')}</>}
      </div>}
      <div className="cc-row">
        {txt('revenue_account', 'TK doanh thu')}{txt('billing_account', 'TK thanh toán theo tiến độ')}{txt('wip_account', 'TK chi phí dở dang')}{txt('cost_account', 'TK giá vốn')}
        {txt('direct_accounts', 'TK chi phí trực tiếp (kết chuyển vào dở dang)', 2)}
      </div>
      <div className="muted small">Số liệu trước khi dùng phần mềm (luỹ kế đến ngày bắt đầu sổ):</div>
      <div className="cc-row">
        {money('prior_cost', 'Chi phí đã phát sinh')}{money('prior_cost_recognized', 'Giá vốn đã ghi nhận')}{money('prior_revenue', 'Doanh thu đã ghi nhận')}{money('prior_billed', 'Hoá đơn theo tiến độ')}
      </div>
      <div className="cc-row">
        <label className="fld" style={{ flex: 1 }}><span>Trạng thái</span>
          <select value={f.status} onChange={(e) => set({ status: e.target.value })}><option value="active">Đang thực hiện</option><option value="done">Đã hoàn thành</option></select></label>
        {txt('note', 'Ghi chú', 3)}
      </div>
      <p className="muted small">Hoá đơn theo tiến độ kế hoạch: Nợ 131 / Có 337 (+ 3331) ghi vụ việc của hợp đồng hoặc gắn hợp đồng. Chi phí 621 / 622 / 623 / 627 ghi vụ việc và kết chuyển
        vào 154 trước khi ghi nhận. Sau khi có kỳ ghi nhận chỉ sửa được trạng thái, TK chi phí trực tiếp, đơn vị khối lượng, ghi chú.</p>
    </Dialog>
  );
}

function EstimateDialog({ c, onClose, onDone }: { c: Contract; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ effective_date: (new Date().toISOString().slice(0, 8) + '01') as string | null,
    base_revenue: c.contract_value as number | null, total_cost: null as number | null, reason: '' });
  const [err, setErr] = useState('');
  async function ok() {
    try { await post(`/construction/${c.id}/estimates`, f); toast('Đã thêm lần dự toán.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Dự toán hợp đồng ${c.contract_code}`} onClose={onClose} width={640}
      footer={<Footer err={err} onClose={onClose} onOk={() => void ok()} okText="Lưu" testId="cc-estimate-ok" />}>
      <div className="cc-row">
        <label className="fld"><span>Hiệu lực từ ngày</span><DateInput value={f.effective_date} onChange={(v) => setF({ ...f, effective_date: v })} /></label>
        <label className="fld" style={{ flex: 1 }}><span>Doanh thu hợp đồng ban đầu</span><MoneyInput value={f.base_revenue} onChange={(v) => setF({ ...f, base_revenue: v })} /></label>
        <label className="fld" style={{ flex: 1 }}><span>Tổng chi phí dự toán</span><MoneyInput value={f.total_cost} onChange={(v) => setF({ ...f, total_cost: v })} /></label>
      </div>
      <label className="fld"><span>Căn cứ (dự toán được duyệt, điều chỉnh giá…) — ít nhất 10 ký tự</span><input value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} /></label>
      <p className="muted small">Khoản thay đổi / thưởng / bồi thường đã chấp thuận được cộng thêm; không nhập lại vào doanh thu ở đây.</p>
    </Dialog>
  );
}

function VariationDialog({ c, meta, onClose, onDone }: { c: Contract; meta: Meta; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ kind: 'variation', description: '', amount: null as number | null, cost_change: 0 as number | null });
  const [err, setErr] = useState('');
  async function ok() {
    try { await post(`/construction/${c.id}/variations`, { ...f, amount: f.amount ?? 0, cost_change: f.cost_change ?? 0 }); toast('Đã thêm khoản chờ chấp thuận.'); onDone(); }
    catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Khoản thay đổi hợp đồng ${c.contract_code}`} onClose={onClose} width={640}
      footer={<Footer err={err} onClose={onClose} onOk={() => void ok()} okText="Lưu" testId="cc-variation-ok" />}>
      <label className="fld"><span>Loại</span><select value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}>
        {meta.variation_kinds.map((k) => <option key={k.code} value={k.code}>{k.name}</option>)}</select></label>
      <label className="fld"><span>Nội dung</span><input value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></label>
      <div className="cc-row">
        <label className="fld" style={{ flex: 1 }}><span>Doanh thu tăng (giảm)</span><MoneyInput value={f.amount} onChange={(v) => setF({ ...f, amount: v })} /></label>
        <label className="fld" style={{ flex: 1 }}><span>Chi phí dự toán tăng (giảm)</span><MoneyInput value={f.cost_change} onChange={(v) => setF({ ...f, cost_change: v })} /></label>
      </div>
    </Dialog>
  );
}

function DecideDialog({ v, kind, onClose, onDone }: { v: Variation; kind: string; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ status: 'approved', date: new Date().toISOString().slice(0, 10) as string | null, note: '' });
  const [err, setErr] = useState('');
  async function ok() {
    try { await post(`/construction/variations/${v.id}/decide`, f); toast('Đã ghi quyết định.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`${kind}: ${v.description}`} onClose={onClose} width={600}
      footer={<Footer err={err} onClose={onClose} onOk={() => void ok()} okText="Ghi" testId="cc-decide-ok" />}>
      <p>Doanh thu {fmtMoney(v.amount)} · chi phí {fmtMoney(v.cost_change)} · người lập {v.created_by_name}</p>
      <div className="cc-row">
        <label className="fld"><span>Quyết định</span><select value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}>
          <option value="approved">Chấp thuận</option><option value="rejected">Không chấp thuận</option></select></label>
        <label className="fld"><span>Ngày</span><DateInput value={f.date} onChange={(d) => setF({ ...f, date: d })} /></label>
      </div>
      <label className="fld"><span>Căn cứ (văn bản của khách hàng…) — ít nhất 10 ký tự</span><input value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
    </Dialog>
  );
}

// ---------------------------------------------------------------- ghi nhận kỳ
function PeriodDialog({ c, last, onClose, onDone }: { c: Contract; last: Period | undefined; onClose: () => void; onDone: () => void }) {
  const lastEnd = last ? new Date(last.period_end) : null;
  const [f, setF] = useState({
    period_end: lastEnd ? monthEnd(new Date(lastEnd.getFullYear(), lastEnd.getMonth() + 1, 1)) : monthEnd(new Date(new Date().getFullYear(), new Date().getMonth() - 1, 1)) as string | null,
    reliable: true, excluded_cost: last?.excluded_cost ?? 0 as number | null, excluded_note: last?.excluded_note ?? '', survey_percent: null as number | null,
    physical_done: null as number | null, evidence: '', recoverable_cost: null as number | null,
  });
  const [pv, setPv] = useState<Preview | null>(null);
  const [err, setErr] = useState('');
  const body = () => ({ ...f, excluded_cost: f.excluded_cost ?? 0, excluded_note: f.excluded_note || null, evidence: f.evidence || null });
  async function preview() {
    try { setErr(''); setPv(await post<Preview>(`/construction/${c.id}/preview`, body())); } catch (e) { setPv(null); setErr(errorText(e)); }
  }
  async function ok() {
    try {
      const r = await post<{ voucher_no: string | null; warnings: string[] }>(`/construction/${c.id}/periods`, body());
      toast(r.voucher_no ? `Đã ghi nhận, lập phiếu ${r.voucher_no}.` : 'Đã ghi nhận kỳ (không phát sinh chênh lệch).');
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  const volume = c.billing_method === 'volume';
  const line = (label: string, v: number | null | undefined, b = false) => <tr><td>{label}</td><td className={'r' + (b ? ' b' : '')}>{fmtMoney(v ?? 0)}</td></tr>;
  return (
    <Dialog title={`Ghi nhận doanh thu, chi phí theo phần hoàn thành — ${c.contract_code}`} onClose={onClose} width={900}
      footer={<Footer err={err} onClose={onClose} onOk={() => void ok()} okText="Ghi nhận, lập phiếu" testId="cc-period-ok"
        extra={<button className="btn" onClick={() => void preview()} data-testid="cc-preview"><Eye size={14} /> Xem trước</button>} />}>
      <div className="cc-row">
        <label className="fld"><span>Đến ngày (cuối kỳ)</span><DateInput value={f.period_end} onChange={(v) => { setF({ ...f, period_end: v }); setPv(null); }} /></label>
        <label className="fld"><span>Kết quả hợp đồng</span><select value={f.reliable ? '1' : '0'} onChange={(e) => { setF({ ...f, reliable: e.target.value === '1' }); setPv(null); }} data-testid="cc-reliable">
          <option value="1">Ước tính được đáng tin cậy (đoạn 22–24)</option><option value="0">Không ước tính được đáng tin cậy (đoạn 32)</option></select></label>
        {!volume && f.reliable && c.progress_method === 'survey' && <label className="fld"><span>Tỷ lệ hoàn thành theo đánh giá (%)</span>
          <MoneyInput value={f.survey_percent} decimals={2} onChange={(v) => setF({ ...f, survey_percent: v })} /></label>}
        {!volume && f.reliable && c.progress_method === 'physical' && <label className="fld"><span>Khối lượng đã hoàn thành ({c.physical_unit ?? ''} / {fmtMoney(c.physical_total ?? 0)})</span>
          <MoneyInput value={f.physical_done} decimals={2} onChange={(v) => setF({ ...f, physical_done: v })} /></label>}
        {!f.reliable && <label className="fld"><span>Chi phí có khả năng thu hồi</span><MoneyInput value={f.recoverable_cost} onChange={(v) => setF({ ...f, recoverable_cost: v })} placeholder="= chi phí đã phát sinh" /></label>}
      </div>
      {!volume && f.reliable && c.progress_method === 'cost' && <div className="cc-row">
        <label className="fld" style={{ flex: 1 }}><span>Chi phí loại trừ (vật liệu chưa lắp đặt, tạm ứng nhà thầu phụ — đoạn 31)</span>
          <MoneyInput value={f.excluded_cost} onChange={(v) => setF({ ...f, excluded_cost: v })} /></label>
        <label className="fld" style={{ flex: 2 }}><span>Nội dung chi phí loại trừ</span><input value={f.excluded_note} onChange={(e) => setF({ ...f, excluded_note: e.target.value })} /></label>
      </div>}
      <label className="fld"><span>{f.reliable ? 'Căn cứ (biên bản đánh giá, người đánh giá…)' : 'Lý do không ước tính được đáng tin cậy'}</span>
        <input value={f.evidence} onChange={(e) => setF({ ...f, evidence: e.target.value })} data-testid="cc-evidence" /></label>
      {pv && (
        <div style={{ display: 'flex', gap: 10, marginTop: 8 }} data-testid="cc-preview-box">
          <div className="card" style={{ flex: 1 }}>
            <div className="card-title">Tính toán đến {fmtDate(pv.period_end)} {pv.prev_end ? `(kỳ trước ${fmtDate(pv.prev_end)})` : ''}</div>
            <table className="plain-table"><tbody>
              {line('Tổng doanh thu hợp đồng', pv.total_revenue)}{line('Tổng chi phí dự toán', pv.total_cost)}{line('Lãi (lỗ) dự kiến', pv.expected_profit)}
              {line('Chi phí đã phát sinh', pv.cost_incurred)}{pv.excluded_cost ? line('Chi phí loại trừ', pv.excluded_cost) : null}
              <tr><td>Tỷ lệ hoàn thành</td><td className="r b">{pct(pv.percent)}</td></tr>
              {line('Doanh thu luỹ kế', pv.cum_revenue, true)}{line('Giá vốn luỹ kế', pv.cum_cost, true)}
              {line('Doanh thu kỳ này', pv.revenue_this, true)}{line('Giá vốn kỳ này', pv.cost_this, true)}
              {line('Hoá đơn theo tiến độ luỹ kế', pv.billed)}{line('Phải thu theo tiến độ kế hoạch', pv.progress_receivable)}{line('Phải trả theo tiến độ kế hoạch', pv.progress_payable)}
              {line('Chi phí dở dang sau ghi nhận', pv.wip_after)}
            </tbody></table>
          </div>
          <div className="card" style={{ flex: 1 }}>
            <div className="card-title">Phiếu kế toán sẽ lập</div>
            <table className="plain-table"><thead><tr><th>Nợ</th><th>Có</th><th className="r">Số tiền</th><th>Diễn giải</th></tr></thead>
              <tbody>{pv.entries.length ? pv.entries.map((e, i) => <tr key={i}><td>{e.debit}</td><td>{e.credit}</td><td className="r">{fmtMoney(e.amount)}</td><td>{e.description}</td></tr>)
                : <tr><td colSpan={4} className="muted">Không phát sinh chênh lệch</td></tr>}</tbody></table>
            {pv.warnings.map((w, i) => <div key={i} className="check-strip warn" style={{ marginTop: 6 }}><AlertTriangle size={14} /> {w}</div>)}
            {pv.warnings.length === 0 && <div className="check-strip ok" style={{ marginTop: 6 }}><CheckCircle2 size={14} /> Không có cảnh báo</div>}
          </div>
        </div>
      )}
      {!pv && <p className="muted small"><XCircle size={12} /> Bấm Xem trước để kiểm tra số liệu trước khi ghi nhận. Doanh thu, giá vốn kỳ này = luỹ kế đến cuối kỳ trừ luỹ kế kỳ trước.</p>}
    </Dialog>
  );
}
