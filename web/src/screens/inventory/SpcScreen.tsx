import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, FileWarning, Lock, RefreshCw, Trash2 } from 'lucide-react';
import { Combo, DateInput } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { TableToggle } from '../trade/TradeDashboard';
import { StationSampleDialog } from './StationSamples';

// ================================================================ Biểu đồ kiểm soát (283)
// Nhóm con = một lần kiểm theo kế hoạch + chỉ tiêu. n = 1: I-MR; 2–10: X̄-R; 11–25: X̄-s. Tỷ lệ đơn vị không phù hợp của lô kiểm theo AQL: biểu đồ p.
// Số khuyết tật trong mẫu (294): biểu đồ c (cỡ mẫu không đổi), u (số khuyết tật trên một đơn vị kiểm).
// Tỷ lệ hỏng công đoạn (295): biểu đồ p theo trung tâm công việc, mỗi ngày báo cáo công đoạn một nhóm con (lần làm đầu: hỏng + cần làm lại / đã làm).

type Plan = { id: number; code: string; name: string; item_id: number | null; usage: string; is_active: boolean };
type Options = {
  criteria: { name: string; unit: string | null; min_value: number | null; max_value: number | null; subgroup_size: number; chart: string; chart_name: string }[];
  items: { id: number; code: string; name: string }[];
  p_available: boolean;
  c_available?: boolean;
  defect_unit?: string | null;
  tests: { test: number; name: string }[];
};
type Doc = 'inspection' | 'check' | 'sample' | 'day';
type Center = { id: number; code: string; name: string; is_active: boolean };
type WcOptions = { items: { id: number; code: string; name: string }[]; assets: { id: number; code: string; name: string }[] };
type Point = {
  key: string; doc: Doc; doc_id: number; no: string; date: string; item_code: string; partner_code: string | null; source: string; order_code: string | null;
  work_center_code: string | null; values: number[]; x: number; disp: number | null; sample: number | null; defectives: number | null;
  nonconformities?: number | null; units?: number | null; defect_detail?: string | null; scrap?: number | null; rework?: number | null;
  cl: number | null; ucl: number | null; lcl: number | null; dcl: number | null; ducl: number | null; dlcl: number | null;
  limit_id: number | null; excluded_in: number | null; tests: number[]; disp_out: boolean;
  signal?: { id: number; status: 'open' | 'closed'; cause_group: string | null; cause_group_name: string | null; cause: string | null; action: string | null; ncr_no: string | null };
};
type Signal = {
  id: number; plan_id: number | null; work_center_id: number | null; report_id: number | null; plan_code: string; plan_name: string; criterion: string; item_id: number | null;
  item_code: string | null; item_name: string | null; doc: Doc; doc_id: number; doc_no: string;
  subgroup_date: string; value: number; tests: number[]; test_names: string[]; disp_out: boolean; status: 'open' | 'closed'; cause_group: string | null; cause_group_name: string | null;
  cause: string | null; action: string | null; ncr_id: number | null; ncr_no: string | null; closed_at: string | null; closed_by_name: string | null; chart: string | null;
};
type SignalList = { rows: Signal[]; cause_groups: { code: string; name: string }[] };
type LimitSet = {
  id: number; effective_from: string; center: number; ucl: number | null; lcl: number | null; disp_center: number | null; disp_ucl: number | null; disp_lcl: number | null;
  sigma: number | null; data_from: string; data_to: string; subgroups: number; excluded: { key: string; no: string }[]; tests: number[]; note: string; created_by_name: string | null; created_at: string;
};
type Result = {
  chart: 'i_mr' | 'xbar_r' | 'xbar_s' | 'p' | 'c' | 'u'; chart_name: string; subgroup_size: number | null; criterion: string; unit: string | null; min_value: number | null; max_value: number | null;
  tests: number[]; skipped: number; varying_units?: boolean; work_center_id?: number | null;
  trial: { center: number; ucl: number | null; lcl: number | null; disp_center: number | null; disp_ucl: number | null; disp_lcl: number | null; sigma: number | null; subgroups: number } | null;
  limits: LimitSet[]; points: Point[];
  capability: { mean: number; sigma_within: number; sigma_overall: number; cp: number | null; cpk: number | null; pp: number | null; ppk: number | null; values: number; out_of_spec: number } | null;
  test_names: { test: number; name: string }[];
};

const SOURCES: Record<string, string> = { MH: 'Hoá đơn mua', NK: 'Nhập kho từ NCC', SX: 'Thành phẩm sản xuất', TL: 'Hàng bán trả lại', op: 'Kiểm công đoạn', delivery: 'Kiểm trước khi giao', station: 'Đo tại trạm' };
const LOC: Record<Result['chart'], string> = { i_mr: 'Giá trị đơn lẻ (I)', xbar_r: 'Trung bình nhóm con (X̄)', xbar_s: 'Trung bình nhóm con (X̄)', p: 'Tỷ lệ không phù hợp (p)',
  c: 'Số khuyết tật của mẫu (c)', u: 'Số khuyết tật trên một đơn vị (u)' };
const DISP: Record<string, string> = { i_mr: 'Độ rộng di động (MR)', xbar_r: 'Độ rộng nhóm con (R)', xbar_s: 'Độ lệch chuẩn nhóm con (s)' };
// Biểu đồ thuộc tính (chỉ tiêu trống): khoá trong ô chọn chỉ tiêu.
const ATTR_KEY = { p: '__p__', c: '__c__', u: '__u__' } as const;
const P_KEY = ATTR_KEY.p;
const ATTR_LABEL: Record<string, string> = { p: 'Tỷ lệ không phù hợp (p)', c: 'Số khuyết tật (c)', u: 'Số khuyết tật / đơn vị (u)' };
const chartOfKey = (k: string | null) => (k === ATTR_KEY.p ? 'p' : k === ATTR_KEY.c ? 'c' : k === ATTR_KEY.u ? 'u' : null);
const isAttr = (chart: string | null | undefined) => chart === 'p' || chart === 'c' || chart === 'u';

const num = (v: number | null | undefined, d = 4) => (v == null ? '' : Number(v).toLocaleString('vi-VN', { maximumFractionDigits: d }));
const pct = (v: number | null | undefined) => (v == null ? '' : (Number(v) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 2 }) + '%');
const idx2 = (v: number | null | undefined) => (v == null ? '—' : Number(v).toLocaleString('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 }));

export function SpcScreen() {
  // Nguồn: kế hoạch kiểm (phiếu kiểm) hoặc tỷ lệ hỏng từ báo cáo công đoạn của trung tâm (295).
  const [mode, setMode] = useState<'plan' | 'wc'>('plan');
  const [centers, setCenters] = useState<Center[]>([]);
  const [wcId, setWcId] = useState<number | null>(null);
  const [wcOpt, setWcOpt] = useState<WcOptions | null>(null);
  const [assetId, setAssetId] = useState<number | null>(null);
  const [plans, setPlans] = useState<Plan[]>([]);
  const [planId, setPlanId] = useState<number | null>(null);
  const [opt, setOpt] = useState<Options | null>(null);
  const [crit, setCrit] = useState<string | null>(null);
  const [itemId, setItemId] = useState<number | null>(null);
  const [from, setFrom] = useState<string | null>(null);
  const [to, setTo] = useState<string | null>(null);
  const [source, setSource] = useState('');
  const [tests, setTests] = useState<number[] | null>(null);
  const [r, setR] = useState<Result | null>(null);
  const [table, setTable] = useState(false);
  const [freeze, setFreeze] = useState(false);
  const [sigStatus, setSigStatus] = useState<'open' | 'closed' | ''>('open');
  const [sigs, setSigs] = useState<SignalList | null>(null);
  const [sigOpen, setSigOpen] = useState<number | null>(null);
  const [sampleOpen, setSampleOpen] = useState<number | null>(null);
  useEffect(() => { showSample = setSampleOpen; return () => { showSample = null; }; }, []);
  const canApprove = can('qc.approve');
  const loadSigs = () => get<SignalList>('/qc/spc/signals', { status: sigStatus || undefined, planId: mode === 'plan' ? planId ?? undefined : undefined, workCenterId: mode === 'wc' ? wcId ?? undefined : undefined })
    .then(setSigs, (e) => toast(errorText(e), 'error'));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void loadSigs(); }, [sigStatus, planId, wcId, mode]);

  useEffect(() => { get<Plan[]>('/qc/plans').then(setPlans, (e) => toast(errorText(e), 'error')); }, []);
  useEffect(() => { get<Center[]>('/work-centers').then(setCenters, (e) => toast(errorText(e), 'error')); }, []);
  useEffect(() => {
    setWcOpt(null); setAssetId(null);
    if (wcId == null) return;
    get<WcOptions>('/qc/spc/wc-options', { workCenterId: wcId }).then(setWcOpt, (e) => toast(errorText(e), 'error'));
  }, [wcId]);
  useEffect(() => {
    setOpt(null); setR(null); setItemId(null); setTests(null);
    if (planId == null) return;
    get<Options>('/qc/spc/options', { planId }).then((o) => {
      setOpt(o);
      setCrit((cur) => cur ?? o.criteria[0]?.name ?? (o.p_available ? P_KEY : o.c_available ? ATTR_KEY.u : null));
    }, (e) => toast(errorText(e), 'error'));
  }, [planId]);
  const plan = plans.find((p) => p.id === planId);
  function load() {
    if (mode === 'wc') {
      if (wcId == null) { setR(null); return; }
      get<Result>('/qc/spc', { byWorkCenter: true, workCenterId: wcId, itemId: itemId ?? undefined, assetId: assetId ?? undefined, from: from ?? undefined, to: to ?? undefined,
        tests: tests ? tests.join(',') : undefined }).then((x) => { setR(x); if (!tests) setTests(x.tests); }, (e) => toast(errorText(e), 'error'));
      return;
    }
    if (planId == null || crit == null) { setR(null); return; }
    const attrChart = chartOfKey(crit);
    get<Result>('/qc/spc', { planId, criterion: attrChart ? '' : crit, chart: attrChart ?? undefined, itemId: itemId ?? undefined, from: from ?? undefined, to: to ?? undefined, source: source || undefined,
      tests: tests ? tests.join(',') : undefined }).then((x) => { setR(x); if (!tests) setTests(x.tests); }, (e) => toast(errorText(e), 'error'));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [mode, wcId, assetId, planId, crit, itemId, from, to, source, tests?.join(',')]);

  const planOpts = useMemo(() => plans.map((p) => ({ value: String(p.id), label: `${p.code} — ${p.name}`, code: p.code })), [plans]);
  const wcOpts = useMemo(() => centers.map((c) => ({ value: String(c.id), label: c.name, code: c.code })), [centers]);
  const center = centers.find((c) => c.id === wcId);
  const switchMode = (m: 'plan' | 'wc') => { setMode(m); setItemId(null); setTests(null); setR(null); };
  const flagged = r ? r.points.filter((p) => p.tests.length > 0 || p.disp_out) : [];
  const testName = (t: number) => r?.test_names.find((x) => x.test === t)?.name ?? String(t);
  const isP = r?.chart === 'p';
  const attr = isAttr(r?.chart);
  const fmtV = (v: number | null | undefined) => (isP ? pct(v) : r?.chart === 'c' ? num(v, 2) : num(v));

  return (
    <div className="page-pad overview" data-testid="spc">
      <div className="toolbar" style={{ padding: 0, marginBottom: 8, flexWrap: 'wrap', gap: 6 }}>
        <span className="seg" data-testid="spc-mode">
          {([['plan', 'Theo kế hoạch kiểm'], ['wc', 'Tỷ lệ hỏng công đoạn']] as const).map(([k, t]) => <button key={k} className={mode === k ? 'on' : ''} onClick={() => switchMode(k)}>{t}</button>)}
        </span>
        {mode === 'wc' ? <>
          <span className="muted small">Trung tâm</span>
          <div style={{ width: 240 }}><Combo id="spc-wc" value={wcId ? String(wcId) : null} options={wcOpts} dropdownWidth={340} onChange={(v) => { setItemId(null); setTests(null); setWcId(v ? Number(v) : null); }} placeholder="Chọn trung tâm công việc" /></div>
          <select className="inp" style={{ width: 200 }} value={itemId ?? ''} data-testid="spc-wc-item" disabled={!wcOpt} onChange={(e) => { setTests(null); setItemId(e.target.value ? Number(e.target.value) : null); }}>
            <option value="">Mọi sản phẩm</option>
            {wcOpt?.items.map((i) => <option key={i.id} value={i.id}>{i.code} — {i.name}</option>)}
          </select>
          {wcOpt && wcOpt.assets.length > 0 && (
            <select className="inp" style={{ width: 170 }} value={assetId ?? ''} data-testid="spc-wc-asset" onChange={(e) => setAssetId(e.target.value ? Number(e.target.value) : null)}>
              <option value="">Mọi máy</option>
              {wcOpt.assets.map((a) => <option key={a.id} value={a.id}>{a.code} — {a.name}</option>)}
            </select>
          )}
          <span className="muted small">Từ</span><DateInput value={from} onChange={setFrom} /><span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
          <button className="btn" onClick={load} title="Tải lại"><RefreshCw size={14} /></button>
        </> : <>
        <span className="muted small">Kế hoạch kiểm</span>
        <div style={{ width: 280 }}><Combo id="spc-plan" value={planId ? String(planId) : null} options={planOpts} dropdownWidth={380} onChange={(v) => { setCrit(null); setPlanId(v ? Number(v) : null); }} placeholder="Chọn kế hoạch kiểm" /></div>
        <span className="muted small">Chỉ tiêu</span>
        <select aria-label="Chỉ tiêu" className="inp" style={{ width: 260 }} value={crit ?? ''} data-testid="spc-crit" disabled={!opt} onChange={(e) => { setCrit(e.target.value || null); setTests(null); }}>
          {opt && opt.criteria.length === 0 && !opt.p_available && !opt.c_available && <option value="">Kế hoạch không có chỉ tiêu định lượng</option>}
          {opt?.criteria.map((c) => <option key={c.name} value={c.name}>{c.name}{c.unit ? ` (${c.unit})` : ''} — n = {c.subgroup_size}</option>)}
          {opt?.p_available && <option value={P_KEY}>Tỷ lệ đơn vị không phù hợp của lô (p)</option>}
          {opt?.c_available && <option value={ATTR_KEY.c}>Số khuyết tật của mẫu (c) — cỡ mẫu không đổi</option>}
          {opt?.c_available && <option value={ATTR_KEY.u}>Số khuyết tật trên một {opt.defect_unit || 'đơn vị'} (u)</option>}
        </select>
        {plan && plan.item_id == null && opt && (
          <select className="inp" style={{ width: 200 }} value={itemId ?? ''} data-testid="spc-item" onChange={(e) => setItemId(e.target.value ? Number(e.target.value) : null)}>
            <option value="">Mọi mặt hàng của kế hoạch</option>
            {opt.items.map((i) => <option key={i.id} value={i.id}>{i.code} — {i.name}</option>)}
          </select>
        )}
        <span className="muted small">Từ</span><DateInput value={from} onChange={setFrom} /><span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
        <select aria-label="Nguồn số liệu" className="inp" style={{ width: 170 }} value={source} onChange={(e) => setSource(e.target.value)} data-testid="spc-source">
          <option value="">Mọi nguồn kiểm</option>{Object.entries(SOURCES).map(([k, t]) => <option key={k} value={k}>{t}</option>)}
        </select>
        <button className="btn" onClick={load} title="Tải lại"><RefreshCw size={14} /></button>
        </>}
      </div>
      {r && (
        <div className="toolbar" style={{ padding: 0, marginBottom: 8, gap: 10 }} data-testid="spc-tests">
          <span className="muted small">Phép kiểm nguyên nhân đặc biệt</span>
          {r.test_names.map((t) => (
            <label key={t.test} className="small" title={t.name} style={{ display: 'inline-flex', alignItems: 'center', gap: 3, cursor: 'pointer' }}>
              <input type="checkbox" checked={(tests ?? r.tests).includes(t.test)} data-testid={`spc-test-${t.test}`}
                onChange={(e) => { const cur = tests ?? r.tests; setTests(e.target.checked ? [...cur, t.test].sort() : cur.filter((x) => x !== t.test)); }} />{t.test}
            </label>
          ))}
          <span className="muted small">— rê chuột lên số để xem nội dung phép kiểm; biểu đồ độ phân tán chỉ xét điểm ngoài giới hạn.</span>
        </div>
      )}
      {mode === 'plan' && !planId && <div className="chart-empty card">Chọn kế hoạch kiểm có chỉ tiêu định lượng (hoặc kiểm theo AQL, ghi số khuyết tật) để xem biểu đồ kiểm soát.</div>}
      {mode === 'wc' && !wcId && <div className="chart-empty card">Chọn trung tâm công việc để xem tỷ lệ hỏng theo ngày từ báo cáo công đoạn: mỗi ngày một điểm, tỷ lệ = (hỏng + cần làm lại) / đã làm của lần làm đầu.</div>}
      {r && (
        <>
          <div className="kpis" data-testid="spc-kpis">
            <Stat label="Biểu đồ" value={r.chart_name} sub={r.subgroup_size ? `cỡ nhóm con n = ${r.subgroup_size}` : r.chart === 'c' ? 'giới hạn c̄ ± 3√c̄' : r.work_center_id ? 'giới hạn theo số đã làm từng ngày' : 'giới hạn theo cỡ mẫu từng lô'} />
            <Stat label="Số nhóm con" value={String(r.points.length)} sub={r.skipped ? `${r.skipped} nhóm con khác cỡ n không vẽ` : r.limits.length ? `${r.limits.length} bộ giới hạn đã chốt` : 'chưa chốt giới hạn — đang dùng giới hạn thử'} />
            <Stat label="Điểm có dấu hiệu" value={String(flagged.length)} warn={flagged.length > 0}
              sub={flagged.length ? 'xem danh sách dưới biểu đồ' : 'không có điểm nào vi phạm các phép kiểm đã chọn'} />
            {r.capability && <Stat label="Cp · Cpk (σ trong nhóm)" value={`${idx2(r.capability.cp)} · ${idx2(r.capability.cpk)}`} sub={`σ = ${num(r.capability.sigma_within, 6)}; trung bình ${num(r.capability.mean)}`} />}
            {r.capability && <Stat label="Pp · Ppk (σ tổng)" value={`${idx2(r.capability.pp)} · ${idx2(r.capability.ppk)}`}
              sub={`σ = ${num(r.capability.sigma_overall, 6)}; ${r.capability.out_of_spec}/${r.capability.values} giá trị ngoài yêu cầu`} />}
          </div>
          {r.varying_units && <div className="small" style={{ margin: '4px 0 0', color: 'var(--warn)' }} data-testid="spc-varying">
            <AlertTriangle size={12} /> Số đơn vị kiểm của các lô khác nhau — biểu đồ c chỉ đúng khi cỡ mẫu không đổi; nên dùng biểu đồ u.</div>}
          {r.capability && <div className="muted small" style={{ margin: '4px 0 0' }}>
            Yêu cầu: {r.min_value != null ? `từ ${num(r.min_value)}` : ''}{r.min_value != null && r.max_value != null ? ' ' : ''}{r.max_value != null ? `đến ${num(r.max_value)}` : ''}{r.unit ? ` ${r.unit}` : ''}.
            Chỉ số năng lực tính trên dữ liệu đang xem, chỉ có ý nghĩa khi quá trình ổn định (không có điểm có dấu hiệu).</div>}
          <div className="card" style={{ marginTop: 10 }}>
            <div className="card-title">
              <span>{r.work_center_id ? `Tỷ lệ hỏng + cần làm lại theo ngày — ${center?.name ?? ''}` : LOC[r.chart]}{r.unit && !isP ? ` (${r.chart === 'u' ? 'trên một ' : ''}${r.unit})` : ''}</span>
              <span className="legend"><TableToggle table={table} setTable={setTable} /></span>
            </div>
            {r.points.length === 0 ? <div className="chart-empty">Không có nhóm con nào theo điều kiện lọc.</div>
              : table ? <PointTable r={r} fmtV={fmtV} testName={testName} />
              : <ControlChart r={r} which="loc" fmtV={fmtV} testName={testName} />}
          </div>
          {!attr && r.points.length > 0 && !table && (
            <div className="card" style={{ marginTop: 10 }}>
              <div className="card-title"><span>{DISP[r.chart]}{r.unit ? ` (${r.unit})` : ''}</span></div>
              <ControlChart r={r} which="disp" fmtV={fmtV} testName={testName} />
            </div>
          )}
          <div style={{ display: 'grid', gap: 10, marginTop: 10 }}>
            <div className="card" data-testid="spc-signals">
              <div className="card-title"><span><AlertTriangle size={15} /> Điểm có dấu hiệu nguyên nhân đặc biệt</span></div>
              {flagged.length === 0 ? <div className="chart-empty">Không có.</div> : (
                <table className="mini-table">
                  <thead><tr><th>Ngày</th><th>{r.work_center_id ? 'Lệnh sản xuất' : 'Phiếu kiểm'}</th><th className="num">Giá trị</th><th>Dấu hiệu</th><th>Xử lý</th></tr></thead>
                  <tbody>{flagged.map((p) => (
                    <tr key={p.key}>
                      <td>{fmtDate(p.date)}</td>
                      <td>{p.doc === 'day' ? <span className="small">{p.order_code}</span> : <button type="button" className="link-btn" onClick={() => openDoc(p)}>{p.no}</button>}</td>
                      <td className="num">{fmtV(p.x)}</td>
                      <td className="small">{[...p.tests.map((t) => `Phép ${t}: ${testName(t)}`), ...(p.disp_out ? [`${DISP[r.chart] ?? ''} ngoài giới hạn`] : [])].join('; ')}</td>
                      <td className="small">{p.signal
                        ? <button type="button" className="link-btn" onClick={() => setSigOpen(p.signal!.id)} data-testid={`spc-sig-${p.no}`}>
                            {p.signal.status === 'closed' ? `Đã xử lý: ${p.signal.cause_group_name ?? ''}` : 'Chưa xử lý — ghi nguyên nhân'}</button>
                        : <span className="muted" title={r.work_center_id ? 'Chỉ ghi nhận khi lưu báo cáo công đoạn lúc đã có giới hạn chốt' : 'Chỉ ghi nhận khi lưu kết quả lúc đã có giới hạn chốt'}>{p.limit_id ? 'chưa ghi nhận' : 'giới hạn thử'}</span>}</td>
                    </tr>
                  ))}</tbody>
                </table>
              )}
            </div>
            <div className="card" data-testid="spc-limits">
              <div className="card-title">
                <span><Lock size={15} /> Giới hạn kiểm soát đã chốt</span>
                {canApprove && <button className="btn btn-sm" data-testid="spc-freeze" disabled={r.points.length < 2} onClick={() => setFreeze(true)}>Chốt giới hạn</button>}
              </div>
              {r.limits.length === 0 ? <div className="chart-empty">Chưa chốt — biểu đồ dùng giới hạn thử tính từ chính dữ liệu đang xem{r.trial ? ` (${r.trial.subgroups} nhóm con)` : ''}.</div> : (
                <table className="mini-table">
                  <thead><tr><th>Hiệu lực từ</th><th>Dữ liệu</th><th className="num">CL</th><th className="num">LCL – UCL</th><th>Căn cứ</th><th /></tr></thead>
                  <tbody>{r.limits.map((l) => (
                    <tr key={l.id}>
                      <td>{fmtDate(l.effective_from)}</td>
                      <td className="small">{fmtDate(l.data_from)} – {fmtDate(l.data_to)}<br />{l.subgroups} nhóm con{l.excluded.length ? `, loại ${l.excluded.map((e) => e.no).join(', ')}` : ''}</td>
                      <td className="num">{fmtV(l.center)}</td>
                      <td className="num">{r.chart === 'c' ? `${fmtV(Math.max(0, l.center - 3 * Math.sqrt(l.center)))} – ${fmtV(l.center + 3 * Math.sqrt(l.center))}` : attr ? 'theo cỡ mẫu' : `${fmtV(l.lcl)} – ${fmtV(l.ucl)}`}</td>
                      <td className="small">{l.note}<br /><span className="muted">{l.created_by_name ?? ''} · phép kiểm {l.tests.join(', ')}</span></td>
                      <td>{canApprove && <button className="btn btn-sm" title="Xoá bộ giới hạn" onClick={async () => {
                        if (!(await confirmDialog(`Xoá bộ giới hạn hiệu lực từ ${fmtDate(l.effective_from)}?`, { okText: 'Xoá', danger: true }))) return;
                        try { await del(`/qc/spc/limits/${l.id}`); load(); } catch (e) { toast(errorText(e), 'error'); }
                      }}><Trash2 size={13} /></button>}</td>
                    </tr>
                  ))}</tbody>
                </table>
              )}
            </div>
          </div>
        </>
      )}
      <SignalCard list={sigs} status={sigStatus} setStatus={setSigStatus} scope={mode === 'wc' ? (center ? `của trung tâm ${center.code}` : 'của mọi trung tâm') : plan ? `của kế hoạch ${plan.code}` : 'của mọi kế hoạch'}
        onOpen={setSigOpen}
        onPick={(x) => {
          if (x.work_center_id != null) { setMode('wc'); setTests(null); setWcId(x.work_center_id); setItemId(x.item_id); return; }
          setMode('plan'); if (x.plan_id !== planId) setPlanId(x.plan_id); setCrit(x.criterion === '' ? ATTR_KEY[(x.chart as 'p' | 'c' | 'u') ?? 'p'] ?? P_KEY : x.criterion); setTests(null);
        }} />
      {sigOpen != null && sigs && <SignalDialog id={sigOpen} groups={sigs.cause_groups} row={sigs.rows.find((x) => x.id === sigOpen)}
        onClose={() => setSigOpen(null)} onDone={() => { setSigOpen(null); void loadSigs(); load(); }} />}
      {sampleOpen != null && <StationSampleDialog id={sampleOpen} onClose={() => setSampleOpen(null)} />}
      {freeze && r && (mode === 'wc' ? wcId : planId) && <FreezeDialog r={r} planId={mode === 'wc' ? null : planId} workCenterId={mode === 'wc' ? wcId : null} itemId={itemId} tests={tests ?? r.tests} fmtV={fmtV} testName={testName}
        onClose={() => setFreeze(false)} onDone={() => { setFreeze(false); load(); }} />}
    </div>
  );
}

/** Mở phiếu của nhóm con: phiếu kiểm ở màn tương ứng; phiếu đo tại trạm (285) mở hộp xem ngay trên màn này. */
let showSample: ((id: number) => void) | null = null;
function openDoc(p: { doc: Doc; doc_id: number }) {
  if (p.doc === 'day') return;
  if (p.doc === 'sample') { showSample?.(p.doc_id); return; }
  drillTo(p.doc === 'inspection' ? 'inventory/quality' : 'inventory/quality-checks', { open: p.doc_id });
}

function Stat({ label, value, sub, warn }: { label: string; value: string; sub: string; warn?: boolean }) {
  return (
    <div className="kpi" style={{ cursor: 'default' }}>
      <div className="kpi-label">{warn && <AlertTriangle size={14} style={{ color: 'var(--err)' }} />} {label}</div>
      <div className="kpi-value" style={{ fontSize: value.length > 14 ? 15 : undefined }}>{value}</div>
      <div className="kpi-unit">{sub}</div>
    </div>
  );
}

/** Một biểu đồ kiểm soát: đường dữ liệu, đường tâm và giới hạn (bậc thang khi giới hạn đổi theo điểm), điểm có dấu hiệu ghi số phép kiểm. */
function ControlChart({ r, which, fmtV, testName }: { r: Result; which: 'loc' | 'disp'; fmtV: (v: number | null | undefined) => string; testName: (t: number) => string }) {
  const [hover, setHover] = useState<number | null>(null);
  const loc = which === 'loc';
  const pts = r.points.map((p) => ({
    p, y: loc ? p.x : p.disp,
    cl: loc ? p.cl : p.dcl, ucl: loc ? p.ucl : p.ducl, lcl: loc ? p.lcl : p.dlcl,
    flag: loc ? p.tests : p.disp_out ? [1] : [],
  }));
  const vals = pts.flatMap((q) => [q.y, q.cl, q.ucl, q.lcl]).filter((v): v is number => v != null).map(Number);
  let lo = Math.min(...vals), hi = Math.max(...vals);
  if (lo === hi) { lo -= Math.abs(lo) * 0.01 || 1; hi += Math.abs(hi) * 0.01 || 1; }
  const pad = (hi - lo) * 0.06; lo -= pad; hi += pad;
  if (isAttr(r.chart) || !loc) lo = Math.max(lo, 0);
  // Vạch trục theo bước tròn 1 / 2 / 2,5 / 5 × 10^k.
  const raw = (hi - lo) / 4, mag = Math.pow(10, Math.floor(Math.log10(raw)));
  const tickStep = ([1, 2, 2.5, 5, 10].find((m) => m * mag >= raw) ?? 10) * mag;
  lo = Math.floor(lo / tickStep + 1e-9) * tickStep; hi = Math.ceil(hi / tickStep - 1e-9) * tickStep;
  const W = 820, H = 250, L = 64, R = 96, T = 16, B = 30;
  const plotW = W - L - R, plotH = H - T - B;
  const n = pts.length;
  const xOf = (i: number) => L + (n === 1 ? plotW / 2 : (plotW * i) / (n - 1));
  const yOf = (v: number) => T + plotH - ((v - lo) / (hi - lo)) * plotH;
  const step = Math.max(1, Math.ceil(n / 12));
  const ticks = Array.from({ length: Math.round((hi - lo) / tickStep) + 1 }, (_, k) => lo + tickStep * k);
  // Giới hạn theo điểm: vẽ bậc thang qua nửa khoảng giữa hai điểm.
  const half = n > 1 ? plotW / (n - 1) / 2 : plotW / 2;
  const stepPath = (get: (q: (typeof pts)[number]) => number | null) => {
    let d = '';
    pts.forEach((q, i) => {
      const v = get(q);
      if (v == null) return;
      const x0 = Math.max(L, xOf(i) - half), x1 = Math.min(L + plotW, xOf(i) + half), y = yOf(Number(v));
      const prev = i > 0 ? get(pts[i - 1]) : null;
      d += prev == null ? `M${x0},${y}L${x1},${y}` : `L${x0},${y}L${x1},${y}`;
    });
    return d;
  };
  const last = [...pts].reverse().find((q) => q.cl != null);
  const refs: { name: string; get: (q: (typeof pts)[number]) => number | null; v: number | null | undefined }[] = [
    { name: 'UCL', get: (q) => q.ucl, v: last?.ucl },
    { name: 'CL', get: (q) => q.cl, v: last?.cl },
    { name: 'LCL', get: (q) => q.lcl, v: last?.lcl },
  ];
  const line = pts.map((q, i) => (q.y == null ? null : `${xOf(i)},${yOf(Number(q.y))}`));
  const segs: string[] = [];
  let cur: string[] = [];
  line.forEach((s) => { if (s == null) { if (cur.length) segs.push(cur.join(' ')); cur = []; } else cur.push(s); });
  if (cur.length) segs.push(cur.join(' '));
  const changes = pts.map((q, i) => (i > 0 && q.p.limit_id !== pts[i - 1].p.limit_id && q.p.limit_id != null ? i : -1)).filter((i) => i > 0);
  const h = hover != null ? pts[hover] : null;
  return (
    <div className="chart-wrap" data-testid={`spc-chart-${which}`}>
      <svg viewBox={`0 0 ${W} ${H}`} className="chart" role="img" aria-label={loc ? LOC[r.chart] : DISP[r.chart]}>
        {ticks.map((t, k) => <g key={k}><line x1={L} x2={L + plotW} y1={yOf(t)} y2={yOf(t)} className="grid-line" />
          <text x={L - 8} y={yOf(t) + 4} textAnchor="end" className="axis-text">{fmtV(t)}</text></g>)}
        {changes.map((i) => <g key={`c${i}`}>
          <line x1={xOf(i) - half} x2={xOf(i) - half} y1={T} y2={T + plotH} stroke="var(--border-strong)" strokeWidth={1} />
          {xOf(i) - half + 90 > L + plotW
            ? <text x={xOf(i) - half - 4} y={T + 12} textAnchor="end" className="axis-text">giới hạn chốt</text>
            : <text x={xOf(i) - half + 4} y={T + 12} className="axis-text">giới hạn chốt</text>}</g>)}
        {refs.map((rf) => <path key={rf.name} d={stepPath(rf.get)} fill="none" stroke="var(--muted)" strokeWidth={1.5} strokeDasharray={rf.name === 'CL' ? undefined : '6 4'} />)}
        {refs.map((rf) => rf.v == null ? null : (
          <text key={`t${rf.name}`} x={L + plotW + 6} y={yOf(Number(rf.v)) + 4} className="axis-text" style={{ fill: 'var(--muted-strong)' }}>{rf.name} {fmtV(rf.v)}</text>
        ))}
        {segs.map((s, k) => <polyline key={k} points={s} fill="none" stroke="var(--series-1)" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" />)}
        {pts.map((q, i) => q.y == null ? null : (
          <g key={q.p.key}>
            <circle cx={xOf(i)} cy={yOf(Number(q.y))} r={q.flag.length ? 5.5 : 4} stroke="var(--panel)" strokeWidth={2}
              fill={q.p.excluded_in && loc ? 'var(--panel)' : q.flag.length ? 'var(--err)' : 'var(--series-1)'} />
            {q.p.excluded_in && loc && <circle cx={xOf(i)} cy={yOf(Number(q.y))} r={3.5} fill="none" stroke={q.flag.length ? 'var(--err)' : 'var(--series-1)'} strokeWidth={1.5} />}
            {q.flag.length > 0 && <text x={xOf(i)} y={yOf(Number(q.y)) - 9} textAnchor="middle" className="axis-text" style={{ fill: 'var(--text)', fontWeight: 600 }}>{q.flag.join(',')}</text>}
          </g>
        ))}
        {pts.map((q, i) => (i % step === 0 || i === n - 1) && <text key={`x${i}`} x={xOf(i)} y={H - 10} textAnchor="middle" className="axis-text">{fmtDate(q.p.date).slice(0, 5)}</text>)}
        {pts.map((q, i) => <rect key={`h${i}`} x={xOf(i) - half} y={T} width={half * 2} height={plotH} fill="transparent"
          onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)} onClick={() => openDoc(q.p)} style={{ cursor: q.p.doc === 'day' ? 'default' : 'pointer' }} />)}
        {h && h.y != null && <line x1={xOf(hover!)} x2={xOf(hover!)} y1={T} y2={T + plotH} stroke="var(--border-strong)" strokeWidth={1} pointerEvents="none" />}
      </svg>
      {h && (
        <div className="chart-tip" style={{ left: `${(xOf(hover!) / W) * 100}%`, top: `${(((h.y == null ? T : yOf(Number(h.y))) / H) * 100)}%` }}>
          {h.p.doc === 'day'
            ? <div><b>{fmtDate(h.p.date)}</b> · {h.p.work_center_code} · {h.p.item_code}{h.p.order_code ? ` · lệnh ${h.p.order_code}` : ''}</div>
            : <div><b>{h.p.no}</b> · {fmtDate(h.p.date)} · {h.p.item_code}{h.p.partner_code ? ` · ${h.p.partner_code}` : ''}{h.p.work_center_code ? ` · ${h.p.work_center_code}` : ''}</div>}
          <div>{loc ? (h.p.doc === 'day' ? 'Tỷ lệ hỏng + cần làm lại' : LOC[r.chart]) : DISP[r.chart]}: <b>{h.y == null ? '—' : fmtV(h.y)}</b>
            {r.chart === 'p' && loc ? (h.p.doc === 'day' ? ` (hỏng ${num(h.p.scrap, 3)} + làm lại ${num(h.p.rework, 3)} / đã làm ${num(h.p.sample, 3)})` : ` (${h.p.defectives}/${num(h.p.sample, 3)})`) : ''}
            {(r.chart === 'c' || r.chart === 'u') && loc ? ` (${h.p.nonconformities} khuyết tật / ${num(h.p.units, 3)} ${r.unit || 'đơn vị'} kiểm)` : ''}</div>
          {h.p.defect_detail && loc && <div className="muted">{h.p.doc === 'day' ? 'Theo lý do' : 'Theo loại'}: {h.p.defect_detail}</div>}
          {loc && !isAttr(r.chart) && h.p.values.length > 1 && <div className="muted">Giá trị: {h.p.values.map((v) => num(v)).join('; ')}</div>}
          {h.cl != null && <div className="muted">CL {fmtV(h.cl)} · LCL {fmtV(h.lcl)} · UCL {fmtV(h.ucl)}{h.p.limit_id ? ' (đã chốt)' : ' (thử)'}</div>}
          {h.p.excluded_in && loc && <div className="muted">Đã loại khỏi tính giới hạn</div>}
          {h.p.signal && loc && <div className="muted">{h.p.signal.status === 'closed' ? `Đã xử lý — ${h.p.signal.cause_group_name}: ${h.p.signal.cause}` : 'Điểm bất thường chưa xử lý'}{h.p.signal.ncr_no ? ` · ${h.p.signal.ncr_no}` : ''}</div>}
          {h.flag.map((t) => <div key={t} style={{ color: 'var(--err)' }}>{loc ? `Phép ${t}: ${testName(t)}` : 'Ngoài giới hạn'}</div>)}
        </div>
      )}
    </div>
  );
}

function PointTable({ r, fmtV, testName }: { r: Result; fmtV: (v: number | null | undefined) => string; testName: (t: number) => string }) {
  const isP = r.chart === 'p';
  const cu = r.chart === 'c' || r.chart === 'u';
  const attr = isP || cu;
  const day = r.work_center_id != null;
  if (day) return (
    <div style={{ maxHeight: 420, overflow: 'auto' }}>
      <table className="mini-table" data-testid="spc-table">
        <thead><tr><th>Ngày</th><th>Lệnh sản xuất</th><th>Sản phẩm</th><th className="num">Đã làm</th><th className="num">Hỏng</th><th className="num">Cần làm lại</th><th>Theo lý do</th>
          <th className="num">p</th><th className="num">LCL</th><th className="num">CL</th><th className="num">UCL</th><th>Dấu hiệu</th></tr></thead>
        <tbody>{r.points.map((p) => (
          <tr key={p.key}>
            <td>{fmtDate(p.date)}</td><td className="small">{p.order_code}</td><td className="small">{p.item_code}</td>
            <td className="num">{num(p.sample, 3)}</td><td className="num">{num(p.scrap, 3)}</td><td className="num">{num(p.rework, 3)}</td><td className="small">{p.defect_detail ?? ''}</td>
            <td className="num">{fmtV(p.x)}</td><td className="num">{fmtV(p.lcl)}</td><td className="num">{fmtV(p.cl)}</td><td className="num">{fmtV(p.ucl)}</td>
            <td className="small">{[...p.tests.map((t) => `${t}: ${testName(t)}`), ...(p.excluded_in ? ['đã loại khỏi tính giới hạn'] : [])].join('; ')}</td>
          </tr>
        ))}</tbody>
      </table>
    </div>
  );
  return (
    <div style={{ maxHeight: 420, overflow: 'auto' }}>
      <table className="mini-table" data-testid="spc-table">
        <thead><tr><th>Ngày</th><th>Phiếu kiểm</th><th>Mặt hàng</th><th>Đối tượng</th>
          {isP ? <><th className="num">Cỡ mẫu</th><th className="num">Không phù hợp</th></> : cu ? <><th className="num">Đơn vị kiểm</th><th className="num">Khuyết tật</th><th>Theo loại</th></> : <th>Giá trị đo</th>}
          <th className="num">{attr ? r.chart : r.chart === 'i_mr' ? 'I' : 'X̄'}</th>{!attr && <th className="num">{r.chart === 'i_mr' ? 'MR' : r.chart === 'xbar_r' ? 'R' : 's'}</th>}
          <th className="num">LCL</th><th className="num">CL</th><th className="num">UCL</th><th>Dấu hiệu</th></tr></thead>
        <tbody>{r.points.map((p) => (
          <tr key={p.key}>
            <td>{fmtDate(p.date)}</td><td><button type="button" className="link-btn" onClick={() => openDoc(p)}>{p.no}</button></td><td>{p.item_code}</td><td>{p.partner_code ?? p.work_center_code ?? ''}</td>
            {isP ? <><td className="num">{num(p.sample, 3)}</td><td className="num">{p.defectives}</td></>
              : cu ? <><td className="num">{num(p.units, 3)}</td><td className="num">{p.nonconformities}</td><td className="small">{p.defect_detail ?? ''}</td></>
              : <td className="small">{p.values.map((v) => num(v)).join('; ')}</td>}
            <td className="num">{fmtV(p.x)}</td>{!attr && <td className="num">{p.disp == null ? '' : fmtV(p.disp)}</td>}
            <td className="num">{fmtV(p.lcl)}</td><td className="num">{fmtV(p.cl)}</td><td className="num">{fmtV(p.ucl)}</td>
            <td className="small">{[...p.tests.map((t) => `${t}: ${testName(t)}`), ...(p.disp_out ? ['độ phân tán ngoài giới hạn'] : []), ...(p.excluded_in ? ['đã loại khỏi tính giới hạn'] : [])].join('; ')}</td>
          </tr>
        ))}</tbody>
      </table>
    </div>
  );
}

/** Chốt giới hạn: khoảng dữ liệu, các nhóm con loại ra (mặc định chọn sẵn các điểm có dấu hiệu — chỉ loại khi đã rõ nguyên nhân), ngày hiệu lực, căn cứ. */
function FreezeDialog({ r, planId, workCenterId, itemId, tests, fmtV, testName, onClose, onDone }: { r: Result; planId: number | null; workCenterId: number | null; itemId: number | null; tests: number[];
  fmtV: (v: number | null | undefined) => string; testName: (t: number) => string; onClose: () => void; onDone: () => void }) {
  const first = r.points[0]?.date.slice(0, 10) ?? isoToday(), lastD = r.points[r.points.length - 1]?.date.slice(0, 10) ?? isoToday();
  const [f, setF] = useState({ data_from: first as string | null, data_to: lastD as string | null, effective_from: isoToday() as string | null, note: '' });
  const [ex, setEx] = useState<string[]>([]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const inRange = r.points.filter((p) => (!f.data_from || p.date.slice(0, 10) >= f.data_from) && (!f.data_to || p.date.slice(0, 10) <= f.data_to));
  const used = inRange.filter((p) => !ex.includes(p.key)).length;
  async function save() {
    setBusy(true); setErr('');
    try {
      await post('/qc/spc/limits', { plan_id: planId, work_center_id: workCenterId, criterion: r.criterion, chart: isAttr(r.chart) ? r.chart : null, item_id: itemId, effective_from: f.effective_from, data_from: f.data_from, data_to: f.data_to,
        excluded: ex.filter((k) => inRange.some((p) => p.key === k)), tests, note: f.note });
      toast('Đã chốt giới hạn kiểm soát');
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`Chốt giới hạn — ${r.chart_name}${r.criterion ? `, ${r.criterion}` : ''}`} onClose={onClose} width={760}
      footer={<><span className="grow" /><button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || used < 2} onClick={save} data-testid="spc-freeze-save"><Lock size={14} /> Chốt</button></>}>
      {err && <div className="form-error" style={{ marginBottom: 8 }}>{err}</div>}
      <div className="form-grid">
        <label className="fld"><span>Dữ liệu từ ngày</span><DateInput value={f.data_from} onChange={(v) => setF({ ...f, data_from: v })} /></label>
        <label className="fld"><span>đến ngày</span><DateInput value={f.data_to} onChange={(v) => setF({ ...f, data_to: v })} /></label>
        <label className="fld"><span>Áp cho nhóm con từ ngày<i className="req">*</i></span><DateInput value={f.effective_from} onChange={(v) => setF({ ...f, effective_from: v })} /></label>
        <label className="fld span3"><span>Căn cứ<i className="req">*</i></span><input className="inp" value={f.note} maxLength={500} data-testid="spc-freeze-note"
          placeholder={workCenterId ? 'VD: ổn định 25 ngày; loại ngày … do đổi que hàn, đã khắc phục' : 'VD: quá trình ổn định 25 lô; loại lô … do đổi khuôn, đã khắc phục'} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
      <div className="small" style={{ margin: '8px 0' }}>
        Tính từ <b>{used}</b> nhóm con (trong khoảng có {inRange.length}, loại {inRange.length - used}). Phép kiểm áp dụng: {tests.join(', ')}.
        {used < 20 && <span style={{ color: 'var(--warn)' }}> <AlertTriangle size={12} /> Ít hơn 20 nhóm con — giới hạn có thể chưa đại diện cho quá trình; thường dùng 20–25 nhóm con.</span>}
        {workCenterId && <span className="muted"> Áp cho {itemId ? 'sản phẩm đang chọn ở trung tâm này' : 'cả trung tâm (mọi sản phẩm)'}.</span>}
      </div>
      <div className="small muted" style={{ marginBottom: 4 }}>Tích các nhóm con cần loại khỏi tính giới hạn — chỉ loại khi đã tìm ra và khắc phục nguyên nhân đặc biệt.</div>
      <div style={{ maxHeight: 260, overflow: 'auto' }}>
        <table className="mini-table" data-testid="spc-freeze-points">
          <thead><tr><th>Loại</th><th>Ngày</th><th>{workCenterId ? 'Lệnh sản xuất' : 'Phiếu'}</th><th className="num">Giá trị</th><th>Dấu hiệu</th></tr></thead>
          <tbody>{inRange.map((p) => (
            <tr key={p.key}>
              <td><input type="checkbox" checked={ex.includes(p.key)} data-testid={`spc-ex-${p.no}`} onChange={(e) => setEx(e.target.checked ? [...ex, p.key] : ex.filter((k) => k !== p.key))} /></td>
              <td>{fmtDate(p.date)}</td><td className={workCenterId ? 'small' : undefined}>{workCenterId ? p.order_code : p.no}</td><td className="num">{fmtV(p.x)}</td>
              <td className="small">{[...p.tests.map((t) => `${t}: ${testName(t)}`), ...(p.disp_out ? ['độ phân tán ngoài giới hạn'] : [])].join('; ')}</td>
            </tr>
          ))}</tbody>
        </table>
      </div>
    </Dialog>
  );
}

/** Điểm bất thường ghi nhận lúc lưu kết quả (284): chưa xử lý / đã xử lý; thống kê nhóm nguyên nhân của các điểm đã xử lý. */
function SignalCard({ list, status, setStatus, scope, onOpen, onPick }: { list: SignalList | null; status: string; setStatus: (s: 'open' | 'closed' | '') => void;
  scope: string; onOpen: (id: number) => void; onPick: (x: Signal) => void }) {
  const rows = list?.rows ?? [];
  const groups = Object.entries(rows.filter((x) => x.status === 'closed').reduce<Record<string, number>>((a, x) => { const k = x.cause_group_name ?? ''; a[k] = (a[k] ?? 0) + 1; return a; }, {}))
    .sort((a, b) => b[1] - a[1]);
  return (
    <div className="card" style={{ marginTop: 10 }} data-testid="spc-signal-list">
      <div className="card-title">
        <span><AlertTriangle size={15} /> Điểm bất thường {scope}</span>
        <span className="seg">
          {([['open', 'Chưa xử lý'], ['closed', 'Đã xử lý'], ['', 'Tất cả']] as const).map(([k, t]) => <button key={k} className={status === k ? 'on' : ''} onClick={() => setStatus(k)}>{t}</button>)}
        </span>
      </div>
      {groups.length > 0 && <div className="small muted" style={{ marginBottom: 6 }}>Nhóm nguyên nhân: {groups.map(([g, n]) => `${g} ${n}`).join(' · ')}</div>}
      {rows.length === 0 ? <div className="chart-empty">Không có. Điểm bất thường được ghi nhận khi lưu kết quả kiểm (hoặc báo cáo công đoạn) vi phạm giới hạn kiểm soát đã chốt.</div> : (
        <div style={{ maxHeight: 320, overflow: 'auto' }}>
          <table className="mini-table">
            <thead><tr><th>Ngày</th><th>Kế hoạch / trung tâm</th><th>Chỉ tiêu</th><th>Mặt hàng</th><th>Phiếu kiểm</th><th>Dấu hiệu</th><th>Nguyên nhân</th><th>Tình trạng</th></tr></thead>
            <tbody>{rows.map((x) => (
              <tr key={x.id}>
                <td>{fmtDate(x.subgroup_date)}</td>
                <td><button type="button" className="link-btn" title="Xem biểu đồ" onClick={() => onPick(x)}>{x.plan_code}</button></td>
                <td>{x.work_center_id != null ? 'Tỷ lệ hỏng công đoạn' : x.criterion || ATTR_LABEL[x.chart ?? 'p']}</td>
                <td>{x.item_code ?? (x.work_center_id != null ? 'mọi sản phẩm' : '')}</td>
                <td>{x.doc === 'day' ? <span className="muted small">báo cáo trong ngày</span> : <button type="button" className="link-btn" onClick={() => openDoc(x)}>{x.doc_no}</button>}</td>
                <td className="small">{[...x.tests.map((t) => `Phép ${t}`), ...(x.disp_out ? ['độ phân tán'] : [])].join(', ')}</td>
                <td className="small">{x.cause_group_name ? `${x.cause_group_name}: ${x.cause ?? ''}` : x.cause ?? ''}{x.ncr_no ? ` · ${x.ncr_no}` : ''}</td>
                <td><button type="button" className="link-btn" onClick={() => onOpen(x.id)} data-testid={`spc-sig-row-${x.doc_no}`}>
                  {x.status === 'closed' ? <span className="badge badge-ok"><CheckCircle2 size={11} /> Đã xử lý</span> : <span className="badge badge-err"><AlertTriangle size={11} /> Chưa xử lý</span>}</button></td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
    </div>
  );
}

/** Ghi nguyên nhân, hành động khắc phục của một điểm bất thường; gắn phiếu không phù hợp lập từ chính phiếu kiểm đó; đóng / mở lại. */
function SignalDialog({ id, groups, row, onClose, onDone }: { id: number; groups: { code: string; name: string }[]; row: Signal | undefined; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ cause_group: row?.cause_group ?? '', cause: row?.cause ?? '', action: row?.action ?? '', ncr_id: row?.ncr_id ?? null as number | null });
  const [ncrs, setNcrs] = useState<{ id: number; ncr_no: string; title: string; status: string }[]>([]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const canEdit = can('qc.edit');
  useEffect(() => { get<typeof ncrs>(`/qc/spc/signals/${id}/ncrs`).then(setNcrs, () => setNcrs([])); }, [id]);
  async function save(close: boolean) {
    setBusy(true); setErr('');
    try {
      await put(`/qc/spc/signals/${id}`, { cause_group: f.cause_group || null, cause: f.cause || null, action: f.action || null, ncr_id: f.ncr_id, close });
      toast(close ? 'Đã đóng điểm bất thường' : 'Đã lưu');
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const closed = row?.status === 'closed';
  return (
    <Dialog title={`Điểm bất thường — ${row ? (row.doc === 'day' ? `tỷ lệ hỏng ngày ${row.doc_no}, trung tâm ${row.plan_code}` : `${row.doc_no}, ${row.criterion || (ATTR_LABEL[row.chart ?? 'p'] ?? '').toLowerCase()}`) : ''}`} onClose={onClose} width={640}
      footer={<>
        {canEdit && row && (row.doc !== 'day' || row.report_id != null) && <button className="btn" onClick={() => drillTo('inventory/ncr', { prefill: row.doc === 'day' ? { reportId: row.report_id! }
          : row.doc === 'inspection' ? { inspectionId: row.doc_id } : row.doc === 'check' ? { checkId: row.doc_id } : { sampleId: row.doc_id } })}>
          <FileWarning size={14} /> Lập phiếu không phù hợp</button>}
        <span className="grow" />
        <button className="btn" onClick={onClose}>Huỷ</button>
        {canEdit && <button className="btn" disabled={busy} onClick={() => save(false)} data-testid="spc-sig-save">{closed ? 'Mở lại' : 'Lưu'}</button>}
        {canEdit && <button className="btn btn-primary" disabled={busy} onClick={() => save(true)} data-testid="spc-sig-close"><CheckCircle2 size={14} /> Đóng điểm</button>}
      </>}>
      {err && <div className="form-error" style={{ marginBottom: 8 }}>{err}</div>}
      {row && <div className="small" style={{ marginBottom: 8 }}>
        {fmtDate(row.subgroup_date)} · {row.plan_code} · {row.item_code ?? 'mọi sản phẩm'} — {row.test_names.join('; ')}{row.disp_out ? (row.test_names.length ? '; ' : '') + 'độ phân tán ngoài giới hạn' : ''}
        {closed && <div className="muted">Đóng bởi {row.closed_by_name ?? ''} lúc {fmtDate(row.closed_at)}</div>}
      </div>}
      <div className="form-grid">
        <label className="fld span3"><span>Nhóm nguyên nhân<i className="req">*</i></span>
          <select className="inp" value={f.cause_group} disabled={!canEdit} data-testid="spc-sig-group" onChange={(e) => setF({ ...f, cause_group: e.target.value })}>
            <option value="">— chọn —</option>{groups.map((g) => <option key={g.code} value={g.code}>{g.name}</option>)}
          </select></label>
        <label className="fld span3"><span>Nguyên nhân<i className="req">*</i></span>
          <textarea className="inp" rows={2} maxLength={1000} value={f.cause} disabled={!canEdit} data-testid="spc-sig-cause" onChange={(e) => setF({ ...f, cause: e.target.value })} /></label>
        <label className="fld span3"><span>Hành động khắc phục<i className="req">*</i></span>
          <textarea className="inp" rows={2} maxLength={1000} value={f.action} disabled={!canEdit} data-testid="spc-sig-action" onChange={(e) => setF({ ...f, action: e.target.value })} /></label>
        <label className="fld span3"><span>Phiếu không phù hợp</span>
          <select className="inp" value={f.ncr_id ?? ''} disabled={!canEdit} data-testid="spc-sig-ncr" onChange={(e) => setF({ ...f, ncr_id: e.target.value ? Number(e.target.value) : null })}>
            <option value="">{ncrs.length ? '— không gắn —' : row?.doc === 'day' ? 'Chưa có phiếu lập từ công đoạn ở trung tâm này trong ngày' : 'Chưa có phiếu lập từ phiếu kiểm này'}</option>
            {ncrs.map((n) => <option key={n.id} value={n.id}>{n.ncr_no} — {n.title}</option>)}
          </select></label>
      </div>
    </Dialog>
  );
}
