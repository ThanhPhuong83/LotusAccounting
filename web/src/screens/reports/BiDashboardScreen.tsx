import { useEffect, useState } from 'react';
import { ArrowDown, ArrowLeft, ArrowUp, BarChart3, Lock, Pencil, Plus, RefreshCw, Table2, Trash2 } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { niceMax, shortMoney } from '../trade/TradeDashboard';
import type { EngineDef } from './ReportEngineScreen';

/**
 * Dashboard BI (204): mỗi ô lấy số liệu từ một báo cáo phân tích / báo cáo tự thiết kế với kỳ tương đối — chỉ số (so sánh kỳ), biểu đồ cột (N nhóm lớn nhất),
 * biểu đồ đường theo tháng, bảng. Ô thuộc báo cáo người xem không được xem hiện "không có quyền", các ô khác vẫn hiện.
 */
type ValType = 'money' | 'qty' | 'price' | 'percent' | 'text' | 'date';
type Kind = 'kpi' | 'bar' | 'line' | 'table';
type Widget = { title: string | null; report: string; kind: Kind; measure: string; group: string | null; period: string; compare: string | null; top: number | null;
  filters: Record<string, string | null> | null; draft: boolean; width: number };
type Item = { id: number; name: string; description: string | null; role_ids: number[] | null; active: boolean; created_by_name: string | null; updated_at: string; widgets: number };
type Point = { label: string | null; value: number | null; other: boolean };
type WData = { index: number; title: string; kind: Kind; width: number; denied?: boolean; error?: string; report?: string; report_title?: string;
  measure?: { code: string; label: string; type: ValType }; group?: string | null; period?: string; from?: string; to?: string; value?: number | null;
  compare?: { label: string; from: string; to: string; value: number | null; diff: number | null; pct: number | null } | null; points?: Point[] | null; truncated?: boolean };
type Data = { id: number; name: string; description: string | null; as_of: string; widgets: WData[] };
type Meta = { reports: EngineDef[]; roles: { id: number; name: string }[]; periods: { code: string; label: string }[]; max_widgets: number; max_top: number };
type Form = { id: number | null; name: string; description: string; role_ids: number[]; active: boolean; widgets: Widget[] };

const KINDS: { code: Kind; label: string }[] = [{ code: 'kpi', label: 'Chỉ số' }, { code: 'bar', label: 'Biểu đồ cột' }, { code: 'line', label: 'Biểu đồ đường (theo tháng)' }, { code: 'table', label: 'Bảng' }];

function fmtV(v: number | null | undefined, t: ValType | undefined, short = false) {
  if (v == null) return '—';
  if (t === 'percent') return `${fmtMoney(v, 2)}%`;
  if (t === 'price') return fmtMoney(v, 2);
  if (t === 'qty') return fmtMoney(v, Number.isInteger(v) ? 0 : 3);
  return short ? shortMoney(v) : fmtMoney(v);
}

export function BiDashboardScreen() {
  const [list, setList] = useState<{ items: Item[]; can_design: boolean } | null>(null);
  const [openId, setOpenId] = useState<number | null>(null);
  const [form, setForm] = useState<Form | null>(null);
  const load = () => get<{ items: Item[]; can_design: boolean }>('/bi-dashboards').then(setList, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);

  const edit = async (id: number) => {
    try {
      const d = await get<{ id: number; name: string; description: string | null; widgets: Widget[]; role_ids: number[] | null; active: boolean }>(`/bi-dashboards/${id}`);
      setForm({ id: d.id, name: d.name, description: d.description ?? '', role_ids: d.role_ids ?? [], active: d.active, widgets: d.widgets });
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const remove = async (x: Item) => {
    if (!await confirmDialog(<>Xoá dashboard <b>{x.name}</b>?</>, { danger: true, okText: 'Xoá' })) return;
    try { await del(`/bi-dashboards/${x.id}`); toast('Đã xoá.'); setOpenId(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const dialog = form && <DesignDialog form={form} onClose={() => setForm(null)} onSaved={(id) => { setForm(null); void load(); setOpenId(id); }} />;

  if (openId != null) {
    const item = list?.items.find((x) => x.id === openId);
    return <>
      <DashboardView id={openId} onBack={() => setOpenId(null)} onEdit={list?.can_design ? () => void edit(openId) : undefined}
        onDelete={list?.can_design && item ? () => void remove(item) : undefined} />
      {dialog}
    </>;
  }
  return (
    <div className="page-pad">
      <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 8 }}>
        <h2 style={{ margin: 0 }}>Dashboard BI</h2>
        <span className="muted small">Các ô chỉ số, biểu đồ lấy từ báo cáo phân tích / báo cáo tự thiết kế — mỗi ô theo quyền xem của báo cáo đó.</span>
        {list?.can_design && <button className="btn btn-primary" style={{ marginLeft: 'auto' }} data-testid="bi-new"
          onClick={() => setForm({ id: null, name: '', description: '', role_ids: [], active: true, widgets: [] })}><Plus size={14} /> Dashboard mới</button>}
      </div>
      <table className="grid-table" data-testid="bi-list">
        <thead><tr><th>Tên dashboard</th><th>Mô tả</th><th className="r">Số ô</th><th>Người lập</th><th>Cập nhật</th><th /></tr></thead>
        <tbody>
          {list && list.items.length === 0 && <tr><td colSpan={6} className="muted c">Chưa có dashboard{list.can_design ? ' — bấm "Dashboard mới".' : '.'}</td></tr>}
          {list?.items.map((x) => (
            <tr key={x.id} className={x.active ? undefined : 'muted'}>
              <td><button className="link-btn" onClick={() => setOpenId(x.id)}>{x.name}</button>{!x.active && <span className="badge" style={{ marginLeft: 6 }}>Tắt</span>}
                {x.role_ids && <span className="muted small"> · giới hạn vai trò</span>}</td>
              <td className="small">{x.description}</td>
              <td className="r">{x.widgets}</td>
              <td>{x.created_by_name}</td>
              <td>{fmtDateTime(x.updated_at)}</td>
              <td style={{ whiteSpace: 'nowrap' }}>{list.can_design && <>
                <button className="icon-btn" title="Sửa" aria-label={`Sửa ${x.name}`} onClick={() => void edit(x.id)}><Pencil size={14} /></button>
                <button className="icon-btn" title="Xoá" aria-label={`Xoá ${x.name}`} onClick={() => void remove(x)}><Trash2 size={14} /></button>
              </>}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {dialog}
    </div>
  );
}

function DashboardView({ id, onBack, onEdit, onDelete }: { id: number; onBack: () => void; onEdit?: () => void; onDelete?: () => void }) {
  const [asOf, setAsOf] = useState('');
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const load = () => {
    setLoading(true);
    get<Data>(`/bi-dashboards/${id}/data`, asOf ? { as_of: asOf } : undefined).then(setData, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  };
  useEffect(load, [id, asOf]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <div className="page-pad">
      <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', marginBottom: 10 }}>
        <button className="btn" onClick={onBack} data-testid="bi-back"><ArrowLeft size={14} /> Danh sách</button>
        <h2 style={{ margin: 0 }}>{data?.name}</h2>
        {data?.description && <span className="muted small">{data.description}</span>}
        <span style={{ marginLeft: 'auto' }} className="muted small">Số liệu đến ngày</span>
        <span style={{ width: 130 }}><DateInput value={asOf || data?.as_of?.slice(0, 10) || ''} onChange={(v) => setAsOf(v ?? '')} /></span>
        <button className="btn" disabled={loading} onClick={load} title="Tải lại số liệu"><RefreshCw size={14} /> {loading ? 'Đang tải…' : 'Làm mới'}</button>
        {onEdit && <button className="btn" onClick={onEdit}><Pencil size={14} /> Sửa</button>}
        {onDelete && <button className="btn" onClick={onDelete}><Trash2 size={14} /> Xoá</button>}
      </div>
      <div className="bi-grid" data-testid="bi-grid" style={{ display: 'grid', gridTemplateColumns: 'repeat(3, minmax(0, 1fr))', gap: 12 }}>
        {data?.widgets.map((w) => <WidgetCard key={w.index} w={w} />)}
      </div>
    </div>
  );
}

function WidgetCard({ w }: { w: WData }) {
  const [table, setTable] = useState(w.kind === 'table');
  const sub = w.period ? `${w.period} (${fmtDate(w.from)} – ${fmtDate(w.to)})${w.group ? ` · theo ${w.group.toLowerCase()}` : ''}` : '';
  return (
    <div className="card bi-card" data-testid="bi-card" style={{ gridColumn: `span ${w.width}` }}>
      <div className="card-title">
        <span>{w.title}{sub && <div className="muted small" style={{ fontWeight: 400 }}>{sub}</div>}</span>
        {(w.kind === 'bar' || w.kind === 'line') && !w.error && (
          <button className="icon-btn" onClick={() => setTable(!table)} title={table ? 'Xem biểu đồ' : 'Xem dạng bảng'} aria-label={table ? 'Xem biểu đồ' : 'Xem dạng bảng'}>
            {table ? <BarChart3 size={15} /> : <Table2 size={15} />}</button>
        )}
      </div>
      {w.error ? (
        <div className="muted" style={{ padding: '12px 0' }}>{w.denied && <Lock size={14} style={{ verticalAlign: -2, marginRight: 4 }} />}
          {w.denied ? 'Không có quyền xem số liệu ô này' : 'Không tải được ô này'}: {w.error}</div>
      ) : w.kind === 'kpi' ? <Kpi w={w} /> : table || !w.points?.length ? <PointsTable w={w} /> : w.kind === 'bar' ? <Bars w={w} /> : <Line w={w} />}
      {w.truncated && <div className="muted small">Số liệu quá nhiều dòng — chưa đủ, thu hẹp điều kiện.</div>}
    </div>
  );
}

function Kpi({ w }: { w: WData }) {
  const c = w.compare;
  const t = w.measure?.type;
  return (
    <div data-testid="bi-kpi">
      <div style={{ fontSize: 28, fontWeight: 600, lineHeight: 1.2 }}>{fmtV(w.value, t)}</div>
      <div className="muted small">{w.measure?.label} · {w.report_title}</div>
      {c && <div className="small" style={{ marginTop: 6 }}>
        {c.label} ({fmtDate(c.from)} – {fmtDate(c.to)}): <b>{fmtV(c.value, t)}</b>
        {c.diff != null && <> · {c.diff > 0 ? '▲ tăng' : c.diff < 0 ? '▼ giảm' : 'không đổi'} {fmtV(Math.abs(c.diff), t)}{c.pct != null && ` (${fmtMoney(Math.abs(c.pct), 1)}%)`}</>}
      </div>}
    </div>
  );
}

function PointsTable({ w }: { w: WData }) {
  if (!w.points?.length) return <div className="chart-empty">Không có số liệu trong kỳ.</div>;
  return (
    <table className="mini-table">
      <thead><tr><th>{w.group}</th><th className="num">{w.measure?.label}</th></tr></thead>
      <tbody>{w.points.map((p, i) => <tr key={i} className={p.other ? 'muted' : undefined}><td>{p.label}</td><td className="num">{fmtV(p.value, w.measure?.type)}</td></tr>)}</tbody>
    </table>
  );
}

/** Cột ngang: một chỉ tiêu, xếp giảm dần (máy chủ đã sắp + gom phần còn lại vào "Khác"); giá trị ghi cuối thanh, rê chuột hiện đầy đủ. */
function Bars({ w }: { w: WData }) {
  const pts = w.points!;
  const [hover, setHover] = useState<number | null>(null);
  const t = w.measure?.type;
  const max = Math.max(...pts.map((p) => Math.abs(p.value ?? 0)), 0) || 1;
  const rowH = 24, labelW = 150, W = 300 + 260 * w.width, valW = 70, H = pts.length * rowH + 4;
  const plotW = W - labelW - valW;
  return (
    <div className="chart-wrap">
      <svg viewBox={`0 0 ${W} ${H}`} className="chart" role="img" aria-label={`Biểu đồ cột ${w.measure?.label ?? ''} theo ${w.group ?? ''}`}>
        {pts.map((p, i) => {
          const v = p.value ?? 0;
          const len = Math.max(v !== 0 ? 2 : 0, (Math.abs(v) / max) * plotW);
          const y = i * rowH + 4;
          const label = (p.label ?? '').length > 24 ? (p.label ?? '').slice(0, 23) + '…' : p.label ?? '';
          return (
            <g key={i} onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)}>
              <rect x={0} y={y - 2} width={W} height={rowH} fill="transparent" />
              <text x={labelW - 8} y={y + 13} textAnchor="end" className="axis-text" style={{ fontSize: 11 }}>{label}</text>
              <rect x={labelW} y={y + 2} width={len} height={rowH - 10} rx={3}
                style={{ fill: p.other ? 'var(--muted)' : v < 0 ? 'var(--series-2)' : 'var(--series-1)' }} opacity={hover != null && hover !== i ? 0.45 : 1} />
              <text x={labelW + len + 6} y={y + 13} className="axis-text" style={{ fontSize: 11 }}>{fmtV(v, t, true)}</text>
            </g>
          );
        })}
      </svg>
      {hover != null && (
        <div className="chart-tip" style={{ left: `${((labelW + 40) / W) * 100}%`, top: `${((hover * rowH + 4) / H) * 100}%` }}>
          <b>{pts[hover].label}</b><div>{w.measure?.label}: {fmtV(pts[hover].value, t)}</div>
        </div>
      )}
    </div>
  );
}

/** Đường theo tháng: một chỉ tiêu, trục 0 khi có giá trị âm; rê chuột theo tháng. */
function Line({ w }: { w: WData }) {
  const pts = w.points!.filter((p) => !p.other);
  const [hover, setHover] = useState<number | null>(null);
  const t = w.measure?.type;
  const vals = pts.map((p) => p.value ?? 0);
  const hi = niceMax(Math.max(...vals.map(Math.abs), 1));
  const lo = Math.min(...vals) < 0 ? -niceMax(Math.max(...vals.filter((v) => v < 0).map(Math.abs))) : 0;
  const W = 300 + 260 * w.width, H = 220, L = 64, B = 26, T = 10, R = 28;
  const plotH = H - B - T, plotW = W - L - R;
  const x = (i: number) => L + (pts.length === 1 ? plotW / 2 : (plotW * i) / (pts.length - 1));
  const y = (v: number) => T + plotH * (1 - (v - lo) / (hi - lo || 1));
  const short = (s: string | null) => (s ?? '').replace(/^Tháng (\d\d)\/\d\d(\d\d)$/, 'T$1/$2');
  const step = Math.ceil(pts.length / 12);
  return (
    <div className="chart-wrap">
      <svg viewBox={`0 0 ${W} ${H}`} className="chart" role="img" aria-label={`Biểu đồ đường ${w.measure?.label ?? ''} theo tháng`}
        onMouseLeave={() => setHover(null)}>
        {[0, 0.25, 0.5, 0.75, 1].map((f) => {
          const v = lo + (hi - lo) * f;
          return <g key={f}><line x1={L} x2={W - R} y1={y(v)} y2={y(v)} className="grid-line" />
            <text x={L - 8} y={y(v) + 4} textAnchor="end" className="axis-text">{t === 'percent' ? `${fmtMoney(v, 0)}%` : shortMoney(v)}</text></g>;
        })}
        {hover != null && <line x1={x(hover)} x2={x(hover)} y1={T} y2={T + plotH} className="grid-line" style={{ strokeDasharray: '3 3' }} />}
        <polyline fill="none" style={{ stroke: 'var(--series-1)' }} strokeWidth={2} strokeLinejoin="round" points={pts.map((p, i) => `${x(i)},${y(p.value ?? 0)}`).join(' ')} />
        {pts.map((p, i) => <g key={i}>
          <circle cx={x(i)} cy={y(p.value ?? 0)} r={hover === i ? 5 : 4} style={{ fill: 'var(--series-1)', stroke: 'var(--panel)' }} strokeWidth={2} />
          {i % step === 0 && <text x={x(i)} y={H - 8} textAnchor="middle" className="axis-text">{short(p.label)}</text>}
          <rect x={x(i) - plotW / Math.max(pts.length, 1) / 2} y={T} width={plotW / Math.max(pts.length, 1)} height={plotH} fill="transparent" onMouseEnter={() => setHover(i)} />
        </g>)}
      </svg>
      {hover != null && (
        <div className="chart-tip" style={{ left: `${(x(hover) / W) * 100}%`, top: `${(y(pts[hover].value ?? 0) / H) * 100}%` }}>
          <b>{pts[hover].label}</b><div>{w.measure?.label}: {fmtV(pts[hover].value, t)}</div>
        </div>
      )}
    </div>
  );
}

function DesignDialog({ form: initial, onClose, onSaved }: { form: Form; onClose: () => void; onSaved: (id: number) => void }) {
  const [f, setF] = useState(initial);
  const [meta, setMeta] = useState<Meta | null>(null);
  const [saving, setSaving] = useState(false);
  useEffect(() => { get<Meta>('/bi-dashboards/reports').then(setMeta, (e) => toast(errorText(e), 'error')); }, []);
  const setW = (i: number, p: Partial<Widget>) => setF({ ...f, widgets: f.widgets.map((w, k) => (k === i ? { ...w, ...p } : w)) });
  const move = (i: number, d: number) => { const a = [...f.widgets]; [a[i], a[i + d]] = [a[i + d], a[i]]; setF({ ...f, widgets: a }); };
  const add = () => {
    const r = meta?.reports[0];
    if (!r) return;
    setF({ ...f, widgets: [...f.widgets, { title: null, report: r.code, kind: 'kpi', measure: r.measures[0]?.code ?? '', group: null, period: 'this_month', compare: 'prev',
      top: null, filters: null, draft: false, width: 1 }] });
  };
  const save = async () => {
    setSaving(true);
    try {
      const body = { name: f.name, description: f.description || null, role_ids: f.role_ids.length ? f.role_ids : null, active: f.active,
        widgets: f.widgets.map((w) => ({ ...w, title: w.title?.trim() || null, group: w.kind === 'kpi' ? null : w.group, compare: w.kind === 'kpi' ? w.compare : null })) };
      const r = f.id ? await put<{ id: number }>(`/bi-dashboards/${f.id}`, body) : await post<{ id: number }>('/bi-dashboards', body);
      toast('Đã lưu dashboard.');
      onSaved(r.id);
    } catch (e) { toast(errorText(e), 'error'); } finally { setSaving(false); }
  };
  return (
    <Dialog title={f.id ? 'Sửa dashboard' : 'Dashboard mới'} onClose={onClose} width={1100}
      footer={<>
        <label style={{ marginRight: 'auto' }}><input type="checkbox" checked={f.active} onChange={(e) => setF({ ...f, active: e.target.checked })} /> Đang dùng</label>
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={saving || !meta} onClick={() => void save()} data-testid="bi-save">{saving ? 'Đang lưu…' : 'Lưu'}</button>
      </>}>
      <div style={{ display: 'grid', gridTemplateColumns: '120px 1fr', gap: '6px 10px', alignItems: 'center' }}>
        <label htmlFor="bi-name">Tên dashboard</label>
        <input id="bi-name" className="inp" maxLength={150} value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="bi-name" />
        <label htmlFor="bi-desc">Mô tả</label>
        <input id="bi-desc" className="inp" maxLength={500} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} />
      </div>
      <h4 style={{ margin: '12px 0 4px' }}>Các ô <span className="muted small">(tối đa {meta?.max_widgets ?? 12}; xếp theo thứ tự trên lưới 3 cột)</span></h4>
      <table className="grid-table" data-testid="bi-widgets">
        <thead><tr><th>Báo cáo</th><th>Dạng</th><th>Chỉ tiêu</th><th>Cộng nhóm</th><th>Kỳ</th><th>So sánh / số nhóm</th><th>Rộng</th><th>Tiêu đề (tuỳ chọn)</th><th /></tr></thead>
        <tbody>
          {f.widgets.map((w, i) => {
            const r = meta?.reports.find((x) => x.code === w.report);
            const dims = (r?.dims ?? []).filter((d) => w.kind !== 'line' || d.time);
            return (
              <tr key={i} data-testid="bi-widget-row">
                <td><select className="inp" aria-label={`Báo cáo ô ${i + 1}`} value={w.report} onChange={(e) => {
                  const nr = meta?.reports.find((x) => x.code === e.target.value);
                  setW(i, { report: e.target.value, measure: nr?.measures[0]?.code ?? '', group: null, filters: null, draft: false });
                }}>
                  {!r && <option value={w.report}>{w.report}</option>}
                  {meta?.reports.map((x) => <option key={x.code} value={x.code}>{x.title}</option>)}
                </select></td>
                <td><select className="inp" aria-label={`Dạng ô ${i + 1}`} value={w.kind} onChange={(e) => {
                  const k = e.target.value as Kind;
                  setW(i, { kind: k, group: k === 'kpi' ? null : k === 'line' ? r?.dims.find((d) => d.time)?.code ?? null : w.group ?? r?.dims[0]?.code ?? null,
                    compare: k === 'kpi' ? w.compare : null, top: k === 'bar' || k === 'table' ? w.top ?? 10 : null, period: k === 'line' && w.period === 'this_month' ? 'last_12_months' : w.period,
                    width: k === 'kpi' ? w.width : Math.max(w.width, 1) });
                }}>{KINDS.map((k) => <option key={k.code} value={k.code}>{k.label}</option>)}</select></td>
                <td><select className="inp" aria-label={`Chỉ tiêu ô ${i + 1}`} value={w.measure} onChange={(e) => setW(i, { measure: e.target.value })}>
                  {r?.measures.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}</select></td>
                <td>{w.kind !== 'kpi' && <select className="inp" aria-label={`Cộng nhóm ô ${i + 1}`} value={w.group ?? ''} onChange={(e) => setW(i, { group: e.target.value || null })}>
                  <option value="">(Chọn)</option>
                  {dims.map((d) => <option key={d.code} value={d.code}>{d.label}</option>)}</select>}</td>
                <td><select className="inp" aria-label={`Kỳ ô ${i + 1}`} value={w.period} onChange={(e) => setW(i, { period: e.target.value })}>
                  {meta?.periods.map((p) => <option key={p.code} value={p.code}>{p.label}</option>)}</select></td>
                <td>{w.kind === 'kpi' ? (
                  <select className="inp" aria-label={`So sánh ô ${i + 1}`} value={w.compare ?? ''} onChange={(e) => setW(i, { compare: e.target.value || null })}>
                    <option value="">(Không)</option><option value="prev">Kỳ trước</option><option value="year">Cùng kỳ năm trước</option></select>
                ) : w.kind !== 'line' && <input className="inp" style={{ width: 60 }} inputMode="numeric" aria-label={`Số nhóm ô ${i + 1}`} value={w.top ?? ''}
                  onChange={(e) => setW(i, { top: Number(e.target.value.replace(/\D/g, '')) || null })} />}</td>
                <td><select className="inp" aria-label={`Rộng ô ${i + 1}`} value={w.width} onChange={(e) => setW(i, { width: Number(e.target.value) })}>
                  {[1, 2, 3].map((n) => <option key={n} value={n}>{n}/3</option>)}</select></td>
                <td><input className="inp" style={{ width: '100%' }} maxLength={100} aria-label={`Tiêu đề ô ${i + 1}`} value={w.title ?? ''} onChange={(e) => setW(i, { title: e.target.value })} /></td>
                <td style={{ whiteSpace: 'nowrap' }}>
                  <button className="icon-btn" disabled={i === 0} aria-label={`Đưa ô ${i + 1} lên`} onClick={() => move(i, -1)}><ArrowUp size={13} /></button>
                  <button className="icon-btn" disabled={i === f.widgets.length - 1} aria-label={`Đưa ô ${i + 1} xuống`} onClick={() => move(i, 1)}><ArrowDown size={13} /></button>
                  <button className="icon-btn" aria-label={`Bỏ ô ${i + 1}`} onClick={() => setF({ ...f, widgets: f.widgets.filter((_, k) => k !== i) })}><Trash2 size={13} /></button>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {meta && f.widgets.length < meta.max_widgets && <button className="btn btn-sm" style={{ marginTop: 4 }} onClick={add} data-testid="bi-add"><Plus size={13} /> Thêm ô</button>}
      <h4 style={{ margin: '12px 0 4px' }}>Vai trò được xem <span className="muted small">(không chọn = mọi người có quyền xem báo cáo; số liệu từng ô vẫn theo quyền báo cáo của ô)</span></h4>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10 }}>
        {meta?.roles.map((r) => <label key={r.id}><input type="checkbox" checked={f.role_ids.includes(r.id)}
          onChange={(e) => setF({ ...f, role_ids: e.target.checked ? [...f.role_ids, r.id] : f.role_ids.filter((x) => x !== r.id) })} /> {r.name}</label>)}
      </div>
    </Dialog>
  );
}
