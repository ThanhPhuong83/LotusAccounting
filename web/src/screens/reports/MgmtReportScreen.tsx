import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, ArrowDown, ArrowUp, CheckCircle2, Copy, FilePlus2, HelpCircle, LayoutTemplate, ListFilter, Pencil, Plus, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from './ReportFrame';

// ================================================================ Báo cáo quản trị tự thiết kế (mẫu chỉ tiêu + công thức)

type Fmt = 'money' | 'percent' | 'number';
type Def = { id: number; code: string; name: string; description: string | null; row_count: number };
type RowDef = { code: string; name: string; formula: string; level: number; bold: boolean; format: Fmt };
type Sample = { key: string; code: string; name: string; description: string; rows: RowDef[] };
type RunCol = { key: string; label: string; from: string; to: string };
type RunRow = { line_no: number; code: string | null; name: string; level: number; bold: boolean; format: Fmt; has_formula: boolean; values: Record<string, number | null> };
type RunData = { report: { id: number; code: string; name: string; description: string | null }; mode: string; columns: RunCol[]; rows: RunRow[]; warnings: string[]; note: string };
type Params = Range & { report: number | null; mode: string; scale: number; jobs: number[] };

const MODES: [string, string][] = [['single', 'Một kỳ'], ['compare', 'So sánh kỳ trước'], ['months', 'Từng tháng'], ['quarters', 'Từng quý'], ['jobs', 'Theo vụ việc']];
const SCALES: [number, string][] = [[1, 'Đồng'], [1000, 'Nghìn đồng'], [1_000_000, 'Triệu đồng']];
const FORMATS: [Fmt, string][] = [['money', 'Tiền'], ['percent', '%'], ['number', 'Số']];

const emptyRow = (): RowDef => ({ code: '', name: '', formula: '', level: 0, bold: false, format: 'money' });

export function MgmtReportScreen() {
  const [defs, setDefs] = useState<Def[]>([]);
  const [params, setParams] = useState<Params>(() => ({ ...presetRange('year'), report: null, mode: 'single', scale: 1, jobs: [] }));
  const [design, setDesign] = useState<{ id: number | null; copyOf?: number } | null>(null);
  const [samples, setSamples] = useState(false);
  const [pickJobs, setPickJobs] = useState(false);
  const canEdit = can('cat.edit');
  const { data, loading, ranAt, run } = useReport(() => {
    if (!params.report) return Promise.reject(new Error('Chọn báo cáo quản trị (hoặc tạo từ mẫu có sẵn).'));
    return get<RunData>(`/mgmt-reports/${params.report}/run`, {
      from: params.from, to: params.to, mode: params.mode, jobs: params.mode === 'jobs' && params.jobs.length ? params.jobs.join(',') : undefined,
    });
  });

  async function loadDefs(select?: number) {
    try {
      const d = await get<Def[]>('/mgmt-reports');
      setDefs(d);
      setParams((p) => ({ ...p, report: select ?? (p.report && d.some((x) => x.id === p.report) ? p.report : d[0]?.id ?? null) }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  useEffect(() => {
    loadDefs();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  // Chọn báo cáo / cách xem khác thì chạy lại luôn.
  useEffect(() => {
    if (params.report) run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [params.report, params.mode]);

  const defOpts = useMemo<ComboOption[]>(() => defs.map((d) => ({ value: String(d.id), code: d.code, label: d.name })), [defs]);
  const current = defs.find((d) => d.id === params.report) ?? null;

  async function remove() {
    if (!current || !(await confirmDialog(`Xoá báo cáo quản trị ${current.code} — ${current.name}?`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/mgmt-reports/${current.id}`);
      toast('Đã xoá báo cáo.');
      setParams((p) => ({ ...p, report: null }));
      loadDefs();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const show = (r: RunRow, key: string, v: number | null | undefined) => {
    if (v === null || v === undefined) return '';
    if (key === 'pct') return `${fmtMoney(v, 2)}%`;
    if (r.format === 'percent') return `${fmtMoney(v, 2)}%`;
    if (r.format === 'number') return fmtMoney(v, 2);
    return fmtMoney(v / params.scale, params.scale > 1 ? 1 : 0);
  };
  const cols = useMemo<Column<RunRow>[]>(() => {
    const base: Column<RunRow>[] = [
      { key: 'code', title: 'Mã', width: 76 },
      {
        key: 'name', title: 'Chỉ tiêu', width: 380,
        render: (r) => <span style={{ paddingLeft: r.level * 16, fontWeight: r.bold ? 700 : undefined }}>{r.name}</span>,
      },
    ];
    for (const c of data?.columns ?? [])
      base.push({
        key: c.key, title: c.label, width: c.key === 'pct' ? 110 : data?.mode === 'jobs' || data?.mode === 'months' ? 140 : 170, align: 'right',
        value: (r) => {
          const v = r.values[c.key];
          return v === null || v === undefined ? null : r.format === 'money' && c.key !== 'pct' ? v / params.scale : v;
        },
        render: (r) => <span style={{ fontWeight: r.bold ? 700 : undefined }} className={(r.values[c.key] ?? 0) < 0 ? 'text-err' : undefined}>{show(r, c.key, r.values[c.key])}</span>,
      });
    return base;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [data, params.scale]);

  return (
    <ReportFrame screenKey="gl/mgmt-reports" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <span style={{ width: 250 }}><Combo value={params.report ? String(params.report) : null} options={defOpts} showValue dropdownWidth={440}
          placeholder="Chọn báo cáo quản trị" onChange={(v) => setParams({ ...params, report: v ? Number(v) : null })} /></span>
        <select className="inp tb-select" aria-label="Cách xem" value={params.mode} onChange={(e) => setParams({ ...params, mode: e.target.value })}>
          {MODES.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
        </select>
        {params.mode === 'jobs' && (
          <button className="btn" onClick={() => setPickJobs(true)} title="Để trống = mọi vụ việc có phát sinh trong kỳ">
            <ListFilter size={14} /> {params.jobs.length ? `${params.jobs.length} vụ việc` : 'Mọi vụ việc'}</button>
        )}
        <select className="inp tb-select" aria-label="Đơn vị tính" value={params.scale} onChange={(e) => setParams({ ...params, scale: Number(e.target.value) })}>
          {SCALES.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
        </select>
      </>}
      actions={<>
        <button className="btn" disabled={!current || !canEdit} onClick={() => setDesign({ id: current!.id })} title="Sửa dòng chỉ tiêu, công thức"><Pencil size={14} /> Thiết kế</button>
        <button className="btn" disabled={!canEdit} onClick={() => setDesign({ id: null })}><Plus size={14} /> Báo cáo mới</button>
        <button className="btn" disabled={!current || !canEdit} onClick={() => setDesign({ id: null, copyOf: current!.id })}><Copy size={14} /> Sao chép</button>
        <button className="btn" disabled={!canEdit} onClick={() => setSamples(true)}><LayoutTemplate size={14} /> Từ mẫu có sẵn</button>
        <button className="btn" disabled={!current || !canEdit} onClick={remove} title="Xoá báo cáo"><Trash2 size={14} /></button>
      </>}
    >
      <div className="page-pad fs-page" style={{ display: 'flex', flexDirection: 'column', gap: 8, height: '100%' }}>
        {defs.length === 0 && (
          <div className="card pad" style={{ maxWidth: 760 }}>
            <b>Chưa có báo cáo quản trị nào.</b>
            <p className="muted">Báo cáo quản trị do đơn vị tự khai: mỗi dòng là một chỉ tiêu với công thức lấy số từ sổ cái (phát sinh, số dư theo tài khoản, lọc vụ việc,
              đối tượng) hoặc từ hoá đơn bán (doanh số, giá vốn theo hàng hoá). Bắt đầu nhanh từ mẫu có sẵn rồi sửa theo nhu cầu.</p>
            <button className="btn btn-primary" disabled={!canEdit} onClick={() => setSamples(true)}><LayoutTemplate size={14} /> Chọn mẫu có sẵn</button>
          </div>
        )}
        {data && (
          <div className="report-head" style={{ flexShrink: 0 }}>
            <h2>{data.report.name.toUpperCase()}</h2>
            <div className="muted">
              {data.report.code} · từ {fmtDate(params.from)} đến {fmtDate(params.to)} · {MODES.find(([v]) => v === data.mode)?.[1]} · đơn vị tính: {SCALES.find(([v]) => v === params.scale)?.[1].toLowerCase()}
              {data.report.description ? ` · ${data.report.description}` : ''}
            </div>
          </div>
        )}
        {data?.warnings.map((w) => <div key={w} className="check-strip warn" style={{ flexShrink: 0 }}><AlertTriangle size={14} /> {w}</div>)}
        {data && (
          <div style={{ flex: 1, minHeight: 300, display: 'flex', flexDirection: 'column' }}>
            <DataGrid rows={data.rows} columns={cols} rowKey={(r) => r.line_no} loading={loading} storageKey={`gl/mgmt-reports.${data.report.code}.${data.mode}`}
              exportName={`${data.report.name} ${params.from}_${params.to}`} emptyText="Báo cáo chưa có dòng nào" />
          </div>
        )}
        {data && <div className="muted small fs-note">{data.note}</div>}
      </div>
      {design && <DesignDialog id={design.id} copyOf={design.copyOf} onClose={() => setDesign(null)}
        onSaved={(id) => {
          // Sửa đúng báo cáo đang xem → chạy lại; báo cáo mới được chọn thì tự chạy (theo dõi params.report).
          const same = id === params.report;
          setDesign(null);
          loadDefs(id).then(() => { if (same) run(); });
        }} />}
      {samples && <SampleDialog onClose={() => setSamples(false)} onCreated={(id) => { setSamples(false); loadDefs(id); }} />}
      {pickJobs && <JobPicker selected={params.jobs} onClose={() => setPickJobs(false)} onPick={(jobs) => { setPickJobs(false); setParams({ ...params, jobs }); }} />}
    </ReportFrame>
  );
}

// ---------------------------------------------------------------- Thiết kế mẫu

const HELP: [string, string][] = [
  ['PS(642)', 'Phát sinh Nợ − Có trong kỳ (đã bỏ bút toán kết chuyển). TK là tiền tố: 642 gồm 6421…6428.'],
  ['PSN(111,112@131)', 'Phát sinh Nợ; sau @ là TK đối ứng (ví dụ: tiền thu từ khách hàng).'],
  ['PSC(511)', 'Phát sinh Có trong kỳ. Doanh thu thuần thường viết: -PS(511) - PS(521).'],
  ['DK(111,112) / CK(341)', 'Số dư Nợ ròng đầu kỳ / cuối kỳ (dư Có ra số âm: -CK(341)).'],
  ['CKN(131) / CKC(331)', 'Dư Nợ / dư Có chi tiết theo đối tượng cuối kỳ (DKN, DKC cho đầu kỳ).'],
  ['DSB() / GVB() / SLB()', 'Từ hoá đơn bán (trừ hàng trả lại): doanh số chưa thuế, giá vốn, số lượng.'],
  ['…; vv=CT01', 'Lọc vụ việc (nhiều mã cách dấu phẩy). Cùng cách: dt= đối tượng, nhom= nhóm đối tượng; hoá đơn bán thêm hang=, nhomhang=.'],
  ['[DT] - [GV]', 'Tham chiếu dòng khác theo mã; dùng được + − × ÷ và ngoặc. Chia cho 0 = 0.'],
];

function DesignDialog({ id, copyOf, onClose, onSaved }: { id: number | null; copyOf?: number; onClose: () => void; onSaved: (id: number) => void }) {
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [desc, setDesc] = useState('');
  const [rows, setRows] = useState<RowDef[]>([emptyRow()]);
  const [errors, setErrors] = useState<string[] | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [help, setHelp] = useState(id === null && !copyOf);

  useEffect(() => {
    const src = id ?? copyOf;
    if (!src) return;
    get<{ code: string; name: string; description: string | null; rows: (Omit<RowDef, 'code' | 'formula'> & { code: string | null; formula: string | null })[] }>(`/mgmt-reports/${src}`)
      .then((d) => {
        setCode(copyOf ? `${d.code}-2`.slice(0, 30) : d.code);
        setName(copyOf ? `${d.name} (bản sao)` : d.name);
        setDesc(d.description ?? '');
        setRows(d.rows.map((r) => ({ ...r, code: r.code ?? '', formula: r.formula ?? '' })));
      }, (e) => setErr(errorText(e)));
  }, [id, copyOf]);

  const set = (i: number, patch: Partial<RowDef>) => { setRows((rs) => rs.map((r, k) => (k === i ? { ...r, ...patch } : r))); setErrors(null); };
  const move = (i: number, d: number) => setRows((rs) => {
    const j = i + d;
    if (j < 0 || j >= rs.length) return rs;
    const c = [...rs];
    [c[i], c[j]] = [c[j], c[i]];
    return c;
  });
  const body = () => ({ code: code.trim(), name: name.trim(), description: desc.trim() || null, rows: rows.filter((r) => r.name.trim() || r.formula.trim() || r.code.trim()) });

  async function check() {
    try {
      const r = await post<{ errors: string[] }>('/mgmt-reports/check', { rows: body().rows });
      setErrors(r.errors);
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function save() {
    setErr('');
    setBusy(true);
    try {
      const r = id === null ? await post<{ id: number }>('/mgmt-reports', body()) : await put<{ id: number }>(`/mgmt-reports/${id}`, body());
      toast('Đã lưu báo cáo quản trị.');
      onSaved(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title={id === null ? 'Báo cáo quản trị mới' : `Thiết kế báo cáo ${code}`} onClose={onClose} width={1240}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{rows.length} dòng · mã dòng dùng để tham chiếu trong công thức, vd [DT]</span>}
        <button className="btn" onClick={() => setHelp(!help)}><HelpCircle size={14} /> Hướng dẫn công thức</button>
        <button className="btn" onClick={check}><CheckCircle2 size={14} /> Kiểm tra công thức</button>
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã báo cáo</span><input className="inp" value={code} placeholder="VD: KQKD-QT" onChange={(e) => setCode(e.target.value)} /></label>
        <label className="fld span2"><span>Tên báo cáo</span><input className="inp" value={name} onChange={(e) => setName(e.target.value)} /></label>
        <label className="fld span3"><span>Mô tả</span><input className="inp" value={desc} onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      {help && (
        <div className="card" style={{ padding: '8px 12px', margin: '8px 0' }}>
          <table className="plain-table" style={{ width: '100%' }}>
            <tbody>{HELP.map(([f, t]) => <tr key={f}><td style={{ width: 220 }}><code>{f}</code></td><td className="muted small">{t}</td></tr>)}</tbody>
          </table>
        </div>
      )}
      {errors && (errors.length === 0
        ? <div className="check-strip ok" style={{ margin: '8px 0' }}><CheckCircle2 size={14} /> Công thức hợp lệ.</div>
        : <div className="check-strip err" style={{ margin: '8px 0', display: 'block' }}>{errors.map((e) => <div key={e}><AlertTriangle size={13} /> {e}</div>)}</div>)}
      <div style={{ maxHeight: 'calc(52vh / var(--z, 1))', overflow: 'auto', marginTop: 8 }}>
        <table className="lines-table">
          <thead>
            <tr>
              <th style={{ width: 34 }}>#</th>
              <th style={{ width: 96 }}>Mã</th>
              <th style={{ minWidth: 300 }}>Chỉ tiêu</th>
              <th style={{ width: 380 }}>Công thức (trống = dòng tiêu đề)</th>
              <th style={{ width: 64 }}>Cấp</th>
              <th style={{ width: 52 }}>Đậm</th>
              <th style={{ width: 84 }}>Kiểu</th>
              <th style={{ width: 120 }} />
            </tr>
          </thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={i}>
                <td className="muted center">{i + 1}</td>
                <td><input className="inp" value={r.code} placeholder="DT" onChange={(e) => set(i, { code: e.target.value })} /></td>
                <td><input className="inp" value={r.name} style={{ fontWeight: r.bold ? 700 : undefined, paddingLeft: 8 + r.level * 14 }} onChange={(e) => set(i, { name: e.target.value })} /></td>
                <td><input className="inp" value={r.formula} placeholder="-PS(511) - PS(521)" style={{ fontFamily: 'var(--font-mono, monospace)' }} onChange={(e) => set(i, { formula: e.target.value })} /></td>
                <td><select className="inp" value={r.level} onChange={(e) => set(i, { level: Number(e.target.value) })}>{[0, 1, 2, 3, 4].map((v) => <option key={v} value={v}>{v}</option>)}</select></td>
                <td className="center"><input type="checkbox" checked={r.bold} onChange={(e) => set(i, { bold: e.target.checked })} /></td>
                <td><select className="inp" value={r.format} onChange={(e) => set(i, { format: e.target.value as Fmt })}>{FORMATS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></td>
                <td>
                  <button className="icon-btn" title="Lên" onClick={() => move(i, -1)}><ArrowUp size={14} /></button>
                  <button className="icon-btn" title="Xuống" onClick={() => move(i, 1)}><ArrowDown size={14} /></button>
                  <button className="icon-btn" title="Chèn dòng dưới" onClick={() => setRows((rs) => [...rs.slice(0, i + 1), emptyRow(), ...rs.slice(i + 1)])}><Plus size={14} /></button>
                  <button className="icon-btn" title="Xoá dòng" onClick={() => setRows((rs) => rs.filter((_, k) => k !== i))}><Trash2 size={14} /></button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <button className="btn btn-sm" style={{ marginTop: 8 }} onClick={() => setRows((rs) => [...rs, emptyRow()])}><Plus size={14} /> Thêm dòng</button>
    </Dialog>
  );
}

// ---------------------------------------------------------------- Mẫu có sẵn, chọn vụ việc

function SampleDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (id: number) => void }) {
  const [list, setList] = useState<Sample[]>([]);
  const [busy, setBusy] = useState(false);
  useEffect(() => { get<Sample[]>('/mgmt-reports/samples').then(setList, (e) => toast(errorText(e), 'error')); }, []);
  async function create(key: string) {
    setBusy(true);
    try {
      const r = await post<{ id: number; code: string }>('/mgmt-reports/from-sample', { key });
      toast(`Đã tạo báo cáo ${r.code} — sửa ở nút Thiết kế nếu cần.`);
      onCreated(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Tạo báo cáo quản trị từ mẫu có sẵn" onClose={onClose} width={760} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      {list.map((s) => (
        <div key={s.key} className="card" style={{ padding: '10px 12px', marginBottom: 8, display: 'flex', gap: 12, alignItems: 'center' }}>
          <div className="grow">
            <b>{s.name}</b> <span className="muted small">({s.code} · {s.rows.length} dòng)</span>
            <div className="muted small">{s.description}</div>
          </div>
          <button className="btn btn-primary" disabled={busy} onClick={() => create(s.key)}><FilePlus2 size={14} /> Tạo</button>
        </div>
      ))}
    </Dialog>
  );
}

function JobPicker({ selected, onClose, onPick }: { selected: number[]; onClose: () => void; onPick: (ids: number[]) => void }) {
  const jobs = useCatalog('jobs');
  const [ids, setIds] = useState<number[]>(selected);
  const active = jobs.filter((j) => j.is_active || selected.includes(j.id));
  return (
    <Dialog title="Chọn vụ việc làm cột báo cáo" onClose={onClose} width={560}
      footer={<><span className="grow muted small">Không chọn = mọi vụ việc có phát sinh trong kỳ (tối đa 40 cột)</span>
        <button className="btn" onClick={() => setIds([])}>Bỏ chọn</button>
        <button className="btn btn-primary" onClick={() => onPick(ids)}>Dùng {ids.length ? `${ids.length} vụ việc` : 'mọi vụ việc'}</button></>}>
      <div style={{ maxHeight: 'calc(50vh / var(--z, 1))', overflow: 'auto' }}>
        {active.map((j) => (
          <label key={j.id} className="fld fld-check" style={{ padding: '3px 0' }}>
            <input type="checkbox" checked={ids.includes(j.id)} onChange={(e) => setIds((s) => (e.target.checked ? [...s, j.id] : s.filter((x) => x !== j.id)))} />
            <b>{j.code}</b> {j.name}
          </label>
        ))}
        {active.length === 0 && <div className="muted">Chưa có vụ việc nào — khai ở Tổng hợp › Dự án, vụ việc, hợp đồng.</div>}
      </div>
    </Dialog>
  );
}
