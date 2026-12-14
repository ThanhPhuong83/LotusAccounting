import { useEffect, useMemo, useState } from 'react';
import { Download, FileText } from 'lucide-react';
import { Combo, type ComboOption } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, exportPdf, exportXlsx, get, EXPORT_MAX_ROWS, type XlsxColumn } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney } from '../../lib/format';
import { exportBlocked, reportTitle } from '../../lib/reportCenter';
import { ReportFrame, presetRange, useReport, type Range } from './ReportFrame';

type ValType = 'text' | 'date' | 'money' | 'qty' | 'percent' | 'price';
type Field = { code: string; label: string; type: ValType };
type FilterDef = { code: string; label: string; kind: 'partner' | 'item' | 'warehouse' | 'job' | 'account' | 'select'; default: string | null; required: boolean;
  options: { value: string; label: string }[] | null };
export type EngineDef = {
  code: string; title: string; description: string; note: string; draft_option: boolean; default_group1: string | null; default_group2: string | null;
  dims: { code: string; label: string; time: boolean }[]; measures: Field[]; detail: Field[]; filters: FilterDef[];
};
type Row = { kind: 'group' | 'row' | 'detail' | 'other' | 'total'; level: number; label: string | null; cells: Record<string, unknown> };
type Result = { code: string; title: string; from: string; to: string; group1: string | null; group2: string | null; detail: boolean; truncated: boolean;
  max_rows: number; sort: string | null; desc: boolean; top: number | null; rows: Row[];
  compare: { mode: string; label: string; from: string; to: string; measure: string; columns: Field[] } | null };
type Params = Range & { group1: string; group2: string; detail: boolean; total: boolean; draft: boolean; filters: Record<string, string>;
  sort?: string; desc?: boolean; top?: string; compare?: string; cmpMeasure?: string };

let defsCache: Promise<{ def: EngineDef; can_export: boolean }[]> | null = null;
const loadDefs = () => (defsCache ??= get<{ def: EngineDef; can_export: boolean }[]>('/report-engine/defs').catch((e) => { defsCache = null; throw e; }));

function fmt(v: unknown, t: ValType): string {
  if (v == null || v === '') return '';
  switch (t) {
    case 'date': return fmtDate(v);
    case 'money': return Number(v) === 0 ? '' : Number(v) < 0 ? `(${fmtMoney(-Number(v))})` : fmtMoney(v);
    case 'qty': return Number(v) === 0 ? '' : fmtMoney(v, Number.isInteger(Number(v)) ? 0 : 3);
    case 'price': return fmtMoney(v, 2);
    case 'percent': return `${fmtMoney(v, 2)}%`;
    default: return String(v);
  }
}
const isNum = (t: ValType) => t !== 'text' && t !== 'date';
const xlsxType = (t: ValType) => (t === 'money' ? 'money' : t === 'date' ? 'date' : t === 'text' ? undefined : 'number');

/** Báo cáo phân tích chạy bằng động cơ chung (196): cộng nhóm 2 cấp theo chiều chọn, dòng chi tiết, TỔNG CỘNG; điều kiện lọc theo khai báo máy chủ. */
export function ReportEngineScreen({ code }: { code: string }) {
  const [def, setDef] = useState<EngineDef | null>(null);
  const [missing, setMissing] = useState(false);
  const [params, setParams] = useState<Params>({ ...presetRange('year'), group1: '', group2: '', detail: false, total: true, draft: false, filters: {} });
  const partners = useCatalog('partners');
  const items = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const jobs = useCatalog('jobs');

  useEffect(() => {
    loadDefs().then((list) => {
      const d = list.find((x) => x.def.code === code)?.def;
      if (!d) { setMissing(true); return; }
      setDef(d);
      setParams((p) => ({
        ...p, group1: p.group1 || d.default_group1 || '', group2: p.group2 || d.default_group2 || '',
        filters: Object.keys(p.filters).length ? p.filters : Object.fromEntries(d.filters.filter((f) => f.default).map((f) => [f.code, f.default!])),
      }));
    }, (e) => toast(errorText(e), 'error'));
  }, [code]);

  // So sánh kỳ chỉ khi có cộng nhóm (không theo thời gian) và không hiện dòng chi tiết.
  const timeDim = (c: string) => !!def?.dims.find((d) => d.code === c)?.time;
  const canCompare = !!params.group1 && !timeDim(params.group1) && !(params.group2 && timeDim(params.group2));
  const compare = canCompare && params.compare ? params.compare : '';
  const cmpMeasure = compare ? params.cmpMeasure || def?.measures[0]?.code || '' : '';
  const cmpPercent = def?.measures.find((m) => m.code === cmpMeasure)?.type === 'percent';
  const sort = params.sort && (compare || !params.sort.startsWith('cmp')) && !(cmpPercent && params.sort === 'cmp_pct') ? params.sort : '';
  const { data, loading, ranAt, run } = useReport(() => get<Result>(`/report-engine/${code}/run`, {
    from: params.from, to: params.to, group1: params.group1 || null, group2: params.group1 ? params.group2 || null : null, detail: compare ? false : params.detail,
    compare: compare || null, cmp_measure: cmpMeasure || null,
    total: params.total, draft: def?.draft_option ? params.draft : null, sort: sort || null, desc: sort ? params.desc !== false : null,
    top: params.group1 && sort && params.top ? params.top : null,
    ...Object.fromEntries(Object.entries(params.filters).filter(([, v]) => v).map(([k, v]) => [`f_${k}`, v])),
  }));

  const opts = useMemo(() => {
    const m = (list: { id: number; code: string; name: string }[]): ComboOption[] => list.map((x) => ({ value: String(x.id), label: x.name, code: x.code }));
    return { partner: m(partners), item: m(items), warehouse: m(warehouses), job: m(jobs) } as Record<string, ComboOption[]>;
  }, [partners, items, warehouses, jobs]);

  const title = reportTitle(code, def?.title ?? '');
  const setFilter = (k: string, v: string | null) => setParams({ ...params, filters: { ...params.filters, [k]: v ?? '' } });
  // Cột của bảng: [nhóm / diễn giải] + cột chi tiết (khi có dòng chi tiết) + chỉ tiêu.
  // So sánh kỳ: ba cột so sánh đặt ngay sau chỉ tiêu được so sánh.
  const measures = def && data?.compare ? def.measures.flatMap((m) => (m.code === data.compare!.measure ? [m, ...data.compare!.columns] : [m])) : def?.measures ?? [];
  const shown = data && def ? { label: !!data.group1, detail: data.detail ? def.detail : [], measures } : null;
  const labelTitle = data ? [data.group1, data.group2].filter(Boolean).join(' / ') : '';
  const subtitle = data ? `Từ ngày ${fmtDate(data.from)} đến ngày ${fmtDate(data.to)}${labelTitle ? ` · Cộng nhóm theo ${labelTitle.toLowerCase()}` : ''}`
    + `${data.compare ? ` · So sánh với ${data.compare.label.toLowerCase()} (${fmtDate(data.compare.from)} – ${fmtDate(data.compare.to)})` : ''}`
    + `${data.sort ? ` · Sắp theo ${data.sort.toLowerCase()} ${data.desc ? 'giảm' : 'tăng'} dần` : ''}${data.top ? ` · ${data.top} nhóm đầu` : ''}`
    + `${def?.draft_option ? (params.draft ? ' · gồm chứng từ chưa ghi sổ' : ' · chỉ chứng từ đã ghi sổ') : ''}` : '';

  function table(): { cols: XlsxColumn[]; rows: unknown[][] } {
    const cols: XlsxColumn[] = [];
    if (shown!.label) cols.push({ title: labelTitle, width: 300 });
    shown!.detail.forEach((c) => cols.push({ title: c.label, type: xlsxType(c.type), width: c.type === 'text' ? 160 : 100 }));
    shown!.measures.forEach((m) => cols.push({ title: m.label, type: xlsxType(m.type), width: 130 }));
    const rows = data!.rows.map((r) => [
      ...(shown!.label ? [(r.kind === 'group' && r.level === 2 ? '   ' : r.kind === 'detail' ? '      ' : '') + (r.label ?? '')] : []),
      ...shown!.detail.map((c) => (r.kind === 'detail' ? r.cells[c.code] ?? null : r.kind === 'total' && !shown!.label && c === shown!.detail[0] ? r.label : null)),
      ...shown!.measures.map((m) => r.cells[m.code] ?? null),
    ]);
    return { cols, rows };
  }
  async function doExport(kind: 'xlsx' | 'pdf') {
    if (!data) return;
    const t = table();
    if (t.rows.length > EXPORT_MAX_ROWS[kind]) { toast(`Quá ${EXPORT_MAX_ROWS[kind]} dòng — thu hẹp điều kiện hoặc bỏ dòng chi tiết.`, 'error'); return; }
    try {
      await (kind === 'xlsx' ? exportXlsx : exportPdf)(`${title} ${data.from}_${data.to}`, title.toUpperCase(), t.cols, t.rows, null, subtitle);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  if (missing) return <div className="page-pad muted">Không có quyền xem báo cáo này hoặc báo cáo đã bị tắt.</div>;
  const blocked = exportBlocked(code);
  return (
    <ReportFrame screenKey={code} params={params} setParams={setParams} onRun={run} loading={loading || !def} ranAt={ranAt}
      extra={def && <>
        <label className="tb-field">Cộng nhóm
          <select className="inp tb-select" aria-label="Cộng nhóm cấp 1" value={params.group1}
            onChange={(e) => setParams({ ...params, group1: e.target.value, group2: params.group2 === e.target.value ? '' : params.group2 })}>
            <option value="">(Không — liệt kê từng dòng)</option>
            {def.dims.map((d) => <option key={d.code} value={d.code}>{d.label}</option>)}
          </select>
        </label>
        {params.group1 && (
          <label className="tb-field">Cấp 2
            <select className="inp tb-select" aria-label="Cộng nhóm cấp 2" value={params.group2} onChange={(e) => setParams({ ...params, group2: e.target.value })}>
              <option value="">(Không)</option>
              {def.dims.filter((d) => d.code !== params.group1).map((d) => <option key={d.code} value={d.code}>{d.label}</option>)}
            </select>
          </label>
        )}
        {canCompare && (
          <label className="tb-field" title="Thêm cột số liệu kỳ so sánh, chênh lệch và % tăng / giảm của một chỉ tiêu">So sánh
            <select className="inp tb-select" aria-label="Kỳ so sánh" value={params.compare ?? ''} onChange={(e) => setParams({ ...params, compare: e.target.value })}>
              <option value="">(Không)</option>
              <option value="prev">Kỳ trước</option>
              <option value="year">Cùng kỳ năm trước</option>
            </select>
          </label>
        )}
        {compare && (
          <label className="tb-field">Chỉ tiêu
            <select className="inp tb-select" aria-label="Chỉ tiêu so sánh" value={cmpMeasure} onChange={(e) => setParams({ ...params, cmpMeasure: e.target.value })}>
              {def.measures.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}
            </select>
          </label>
        )}
        {params.group1 && !compare && <label className="tb-field"><input type="checkbox" checked={params.detail} onChange={(e) => setParams({ ...params, detail: e.target.checked })} /> Hiện dòng chi tiết</label>}
        <label className="tb-field">Sắp theo
          <select className="inp tb-select" aria-label="Sắp theo chỉ tiêu" value={sort}
            onChange={(e) => setParams({ ...params, sort: e.target.value, top: e.target.value ? params.top : '' })}>
            <option value="">{params.group1 ? '(Mã nhóm)' : '(Ngày, số chứng từ)'}</option>
            {def.measures.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}
            {compare && <>
              <option value="cmp">{def.measures.find((m) => m.code === cmpMeasure)?.label} {compare === 'year' ? 'cùng kỳ năm trước' : 'kỳ trước'}</option>
              <option value="cmp_diff">Chênh lệch so với {compare === 'year' ? 'cùng kỳ năm trước' : 'kỳ trước'}</option>
              {!cmpPercent && <option value="cmp_pct">% tăng / giảm</option>}
            </>}
          </select>
        </label>
        {sort && (
          <select className="inp tb-select" aria-label="Chiều sắp xếp" value={params.desc === false ? 'asc' : 'desc'}
            onChange={(e) => setParams({ ...params, desc: e.target.value !== 'asc' })}>
            <option value="desc">Giảm dần</option>
            <option value="asc">Tăng dần</option>
          </select>
        )}
        {params.group1 && sort && (
          <label className="tb-field" title="Chỉ hiện N nhóm cấp 1 đầu theo chỉ tiêu sắp xếp; các nhóm sau gộp một dòng, TỔNG CỘNG vẫn gồm tất cả">Hiện
            <input className="inp" style={{ width: 56 }} aria-label="Số nhóm đầu" inputMode="numeric" placeholder="tất cả" value={params.top ?? ''}
              onChange={(e) => setParams({ ...params, top: e.target.value.replace(/\D/g, '').slice(0, 4) })} /> nhóm đầu
          </label>
        )}
        <label className="tb-field"><input type="checkbox" checked={params.total} onChange={(e) => setParams({ ...params, total: e.target.checked })} /> Dòng TỔNG CỘNG</label>
        {def.draft_option && <label className="tb-field" title="Mặc định chỉ lấy chứng từ đã ghi sổ">
          <input type="checkbox" checked={params.draft} onChange={(e) => setParams({ ...params, draft: e.target.checked })} /> Gồm chứng từ chưa ghi sổ</label>}
        {def.filters.map((f) => (
          <label key={f.code} className="tb-field">{f.label}
            {f.kind === 'select' ? (
              <select className="inp tb-select" aria-label={f.label} value={params.filters[f.code] ?? ''} onChange={(e) => setFilter(f.code, e.target.value)}>
                {!f.required && <option value="">(Tất cả)</option>}
                {f.options!.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
              </select>
            ) : f.kind === 'account' ? (
              <input className="inp" style={{ width: 80 }} aria-label={f.label} inputMode="numeric" value={params.filters[f.code] ?? ''}
                onChange={(e) => setFilter(f.code, e.target.value.replace(/\D/g, ''))} />
            ) : (
              <span style={{ width: 150 }}><Combo value={params.filters[f.code] || null} options={opts[f.kind]} allowClear showValue dropdownWidth={380}
                onChange={(v) => setFilter(f.code, v)} /></span>
            )}
          </label>
        ))}
      </>}
      actions={!blocked && <>
        <button className="btn" disabled={!data} onClick={() => doExport('xlsx')}><Download size={14} /> Excel</button>
        <button className="btn" disabled={!data} onClick={() => doExport('pdf')}><FileText size={14} /> PDF</button>
      </>}>
      <div className="page-pad fs-page">
        <div className="report-head">
          <h2>{title.toUpperCase()}</h2>
          <div className="muted">{data ? subtitle : def?.description}</div>
        </div>
        {data?.truncated && <div className="check-strip warn">Kết quả quá {data.max_rows.toLocaleString('vi-VN')} dòng — chỉ hiện {data.max_rows.toLocaleString('vi-VN')} dòng đầu, tổng cộng chưa đủ. Thu hẹp điều kiện, hoặc cộng nhóm và bỏ dòng chi tiết.</div>}
        {data && shown && (
          <div style={{ overflowX: 'auto', flexShrink: 0 }}>
            <table className="fs-table eng-table">
              <thead><tr>
                {shown.label && <th>{labelTitle}</th>}
                {shown.detail.map((c) => <th key={c.code} className={isNum(c.type) ? 'r' : undefined}>{c.label}</th>)}
                {shown.measures.map((m) => <th key={m.code} className="r">{m.label}</th>)}
              </tr></thead>
              <tbody>
                {data.rows.length === 0 && <tr><td colSpan={99} className="muted c">Không có số liệu trong kỳ đã chọn.</td></tr>}
                {data.rows.map((r, i) => (
                  <tr key={i} className={`eng-${r.kind}${r.kind === 'group' ? ` eng-l${r.level}` : ''}`}>
                    {shown.label && <td className="eng-label">{r.label}</td>}
                    {shown.detail.map((c, k) => (
                      <td key={c.code} className={isNum(c.type) ? 'r' : undefined}>
                        {r.kind === 'detail' ? fmt(r.cells[c.code], c.type) : r.kind === 'total' && !shown.label && k === 0 ? r.label : ''}
                      </td>
                    ))}
                    {shown.measures.map((m) => <td key={m.code} className="r">{fmt(r.cells[m.code], m.type)}</td>)}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {def?.note && <div className="fs-note muted small">Ghi chú: {def.note}</div>}
      </div>
    </ReportFrame>
  );
}
