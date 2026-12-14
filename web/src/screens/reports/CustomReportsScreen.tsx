import { useEffect, useMemo, useState } from 'react';
import { ArrowDown, ArrowLeft, ArrowUp, Copy, Pencil, Plus, Trash2 } from 'lucide-react';
import { Combo, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDateTime } from '../../lib/format';
import { ReportEngineScreen, type CustomOpen, type EngineDef } from './ReportEngineScreen';

/**
 * Báo cáo tự thiết kế (203): dựng trên báo cáo phân tích có sẵn (nguồn số liệu), không SQL tự do — chọn cộng nhóm, lọc cố định, sắp xếp / N nhóm đầu,
 * so sánh kỳ, cột hiện + thứ tự, cột tự tính bằng công thức trên chỉ tiêu của nguồn. Quyền xem / xuất số liệu theo báo cáo nguồn.
 */
type Item = { id: number; code: string; name: string; description: string | null; source_code: string; source_title: string | null; role_ids: number[] | null;
  active: boolean; created_by_name: string | null; updated_at: string; can_export: boolean };
type Formula = { code?: string | null; label: string; type: 'money' | 'qty' | 'price' | 'percent'; expr: string };
type Layout = { group1: string | null; group2: string | null; detail: boolean; total: boolean; draft: boolean; sort: string | null; desc: boolean; top: number | null;
  compare: string | null; cmp_measure: string | null; filters: Record<string, string | null> | null; columns: string[] | null; formulas: Formula[] | null };
type Source = { def: EngineDef; formula_codes: string[] };
type Sources = { sources: Source[]; roles: { id: number; name: string }[]; max_formulas: number };
type Opened = { item: Item; def: EngineDef; definition: Layout; args: Record<string, string | null>; can_export: boolean };
type Form = { id: number | null; source_code: string; name: string; description: string; role_ids: number[]; active: boolean; def: Layout };

const EMPTY: Layout = { group1: null, group2: null, detail: false, total: true, draft: false, sort: null, desc: true, top: null, compare: null, cmp_measure: null,
  filters: null, columns: null, formulas: [] };
const TYPES: { code: Formula['type']; label: string }[] = [
  { code: 'money', label: 'Tiền' }, { code: 'qty', label: 'Số lượng' }, { code: 'price', label: 'Đơn giá' }, { code: 'percent', label: 'Tỷ lệ %' }];

export function CustomReportsScreen() {
  const [list, setList] = useState<{ items: Item[]; can_design: boolean } | null>(null);
  const [opened, setOpened] = useState<Opened | null>(null);
  const [form, setForm] = useState<Form | null>(null);
  const load = () => get<{ items: Item[]; can_design: boolean }>('/custom-reports').then(setList, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);

  const open = (id: number) => get<Opened>(`/custom-reports/${id}`).then(setOpened, (e) => toast(errorText(e), 'error'));
  const edit = async (id: number, copy = false) => {
    try {
      const o = await get<Opened>(`/custom-reports/${id}`);
      setForm({ id: copy ? null : id, source_code: o.item.source_code, name: copy ? `${o.item.name} (bản sao)` : o.item.name, description: o.item.description ?? '',
        role_ids: o.item.role_ids ?? [], active: o.item.active, def: { ...EMPTY, ...o.definition } });
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const remove = async (x: Item) => {
    if (!await confirmDialog(<>Xoá báo cáo tự thiết kế <b>{x.name}</b>? Lựa chọn cột riêng của người dùng cho báo cáo này cũng bị xoá.</>, { danger: true, okText: 'Xoá' })) return;
    try { await del(`/custom-reports/${x.id}`); toast('Đã xoá.'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  };

  if (opened) {
    const custom: CustomOpen = {
      def: opened.def, can_export: opened.can_export, args: opened.args,
      toolbar: <>
        <button className="btn" onClick={() => setOpened(null)} data-testid="cr-back" title="Danh sách báo cáo tự thiết kế"><ArrowLeft size={14} /> Danh sách</button>
        {list?.can_design && <button className="btn" onClick={() => { const id = opened.item.id; setOpened(null); void edit(id); }}><Pencil size={14} /> Sửa thiết kế</button>}
        {!opened.item.active && <span className="badge">Đang tắt</span>}
      </>,
    };
    return <ReportEngineScreen key={opened.item.code} code={opened.item.code} custom={custom} />;
  }

  return (
    <div className="page-pad">
      <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 8 }}>
        <h2 style={{ margin: 0 }}>Báo cáo tự thiết kế</h2>
        <span className="muted small">Dựng trên các báo cáo phân tích có sẵn — quyền xem / xuất số liệu theo báo cáo nguồn.</span>
        {list?.can_design && <button className="btn btn-primary" style={{ marginLeft: 'auto' }} data-testid="cr-new"
          onClick={() => setForm({ id: null, source_code: '', name: '', description: '', role_ids: [], active: true, def: { ...EMPTY } })}><Plus size={14} /> Thiết kế mới</button>}
      </div>
      <table className="grid-table" data-testid="cr-list">
        <thead><tr><th>Tên báo cáo</th><th>Nguồn số liệu</th><th>Mô tả</th><th>Người lập</th><th>Cập nhật</th><th /></tr></thead>
        <tbody>
          {list && list.items.length === 0 && <tr><td colSpan={6} className="muted c">Chưa có báo cáo tự thiết kế{list.can_design ? ' — bấm "Thiết kế mới".' : '.'}</td></tr>}
          {list?.items.map((x) => (
            <tr key={x.id} className={x.active ? undefined : 'muted'}>
              <td><button className="link-btn" onClick={() => void open(x.id)}>{x.name}</button>{!x.active && <span className="badge" style={{ marginLeft: 6 }}>Tắt</span>}
                {x.role_ids && <span className="muted small"> · giới hạn vai trò</span>}</td>
              <td>{x.source_title ?? x.source_code}</td>
              <td className="small">{x.description}</td>
              <td>{x.created_by_name}</td>
              <td>{fmtDateTime(x.updated_at)}</td>
              <td style={{ whiteSpace: 'nowrap' }}>
                {list.can_design && <>
                  <button className="icon-btn" title="Sửa thiết kế" aria-label={`Sửa ${x.name}`} onClick={() => void edit(x.id)}><Pencil size={14} /></button>
                  <button className="icon-btn" title="Nhân bản" aria-label={`Nhân bản ${x.name}`} onClick={() => void edit(x.id, true)}><Copy size={14} /></button>
                  <button className="icon-btn" title="Xoá" aria-label={`Xoá ${x.name}`} onClick={() => void remove(x)}><Trash2 size={14} /></button>
                </>}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {form && <DesignDialog form={form} onClose={() => setForm(null)} onSaved={(id) => { setForm(null); void load(); void open(id); }} />}
    </div>
  );
}

function DesignDialog({ form: initial, onClose, onSaved }: { form: Form; onClose: () => void; onSaved: (id: number) => void }) {
  const [f, setF] = useState(initial);
  const [src, setSrc] = useState<Sources | null>(null);
  const [saving, setSaving] = useState(false);
  const partners = useCatalog('partners');
  const items = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const jobs = useCatalog('jobs');
  useEffect(() => { get<Sources>('/custom-reports/sources').then(setSrc, (e) => toast(errorText(e), 'error')); }, []);
  const opts = useMemo(() => {
    const m = (list: { id: number; code: string; name: string }[]): ComboOption[] => list.map((x) => ({ value: String(x.id), label: x.name, code: x.code }));
    return { partner: m(partners), item: m(items), warehouse: m(warehouses), job: m(jobs) } as Record<string, ComboOption[]>;
  }, [partners, items, warehouses, jobs]);

  const source = src?.sources.find((s) => s.def.code === f.source_code) ?? null;
  const d = f.def;
  const set = (p: Partial<Layout>) => setF({ ...f, def: { ...f.def, ...p } });
  const formulas = d.formulas ?? [];
  // Mã cột tự tính theo thứ tự (máy chủ đặt lại x1… khi lưu) — để chọn sắp xếp / cột hiện ngay trong lúc thiết kế.
  const fCols = formulas.map((x, i) => ({ code: `x${i + 1}`, label: x.label || `Cột tự tính ${i + 1}` }));
  const measures = source ? [...source.def.measures.map((m) => ({ code: m.code, label: m.label })), ...fCols] : [];
  const allCols = source ? [{ code: 'label', label: 'Nhóm / diễn giải' }, ...source.def.detail.map((c) => ({ code: c.code, label: c.label })), ...measures] : [];
  const shown = d.columns ?? [];
  const toggleCol = (c: string) => set({ columns: shown.includes(c) ? shown.filter((x) => x !== c) : [...shown, c] });
  const moveCol = (i: number, dir: number) => { const a = [...shown]; [a[i], a[i + dir]] = [a[i + dir], a[i]]; set({ columns: a }); };
  const setFormula = (i: number, p: Partial<Formula>) => set({ formulas: formulas.map((x, k) => (k === i ? { ...x, ...p } : x)) });
  const removeFormula = (i: number) => {
    // Bỏ cột tự tính: đánh lại mã x… của các cột sau trong sắp xếp / cột hiện.
    const re = (c: string | null) => { const m = c?.match(/^x(\d+)$/); if (!m) return c; const n = Number(m[1]) - 1; return n === i ? null : n > i ? `x${n}` : c; };
    set({ formulas: formulas.filter((_, k) => k !== i), sort: re(d.sort), columns: shown.map(re).filter((c): c is string => !!c) });
  };

  const save = async () => {
    setSaving(true);
    try {
      const body = { source_code: f.source_code, name: f.name, description: f.description || null, role_ids: f.role_ids.length ? f.role_ids : null, active: f.active,
        definition: { ...d, group2: d.group1 ? d.group2 : null, top: d.group1 && d.sort ? d.top : null, cmp_measure: d.compare ? d.cmp_measure : null,
          columns: shown.length ? shown : null } };
      const r = f.id ? await put<{ id: number }>(`/custom-reports/${f.id}`, body) : await post<{ id: number }>('/custom-reports', body);
      toast('Đã lưu báo cáo tự thiết kế.');
      onSaved(r.id);
    } catch (e) { toast(errorText(e), 'error'); } finally { setSaving(false); }
  };

  return (
    <Dialog title={f.id ? 'Sửa báo cáo tự thiết kế' : 'Thiết kế báo cáo'} onClose={onClose} width={900}
      footer={<>
        <label style={{ marginRight: 'auto' }}><input type="checkbox" checked={f.active} onChange={(e) => setF({ ...f, active: e.target.checked })} /> Đang dùng</label>
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={saving || !source} onClick={() => void save()} data-testid="cr-save">{saving ? 'Đang lưu…' : 'Lưu'}</button>
      </>}>
      <div className="form-grid" style={{ display: 'grid', gridTemplateColumns: '160px 1fr', gap: '6px 10px', alignItems: 'center' }}>
        <label htmlFor="cr-source">Nguồn số liệu</label>
        <select id="cr-source" className="inp" value={f.source_code} data-testid="cr-source"
          onChange={(e) => {
            const s = src?.sources.find((x) => x.def.code === e.target.value);
            setF({ ...f, source_code: e.target.value, def: { ...EMPTY, group1: s?.def.default_group1 ?? null, group2: s?.def.default_group2 ?? null } });
          }}>
          <option value="">(Chọn báo cáo phân tích làm nguồn)</option>
          {src?.sources.map((s) => <option key={s.def.code} value={s.def.code}>{s.def.title}</option>)}
        </select>
        <label htmlFor="cr-name">Tên báo cáo</label>
        <input id="cr-name" className="inp" maxLength={150} value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="cr-name" />
        <label htmlFor="cr-desc">Mô tả</label>
        <input id="cr-desc" className="inp" maxLength={500} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} />
      </div>
      {source && <>
        <h4 style={{ margin: '12px 0 4px' }}>Cách trình bày</h4>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'center' }}>
          <label>Cộng nhóm <select className="inp tb-select" aria-label="Cộng nhóm cấp 1" value={d.group1 ?? ''}
            onChange={(e) => set({ group1: e.target.value || null, group2: d.group2 === e.target.value ? null : d.group2 })}>
            <option value="">(Không — liệt kê từng dòng)</option>
            {source.def.dims.map((x) => <option key={x.code} value={x.code}>{x.label}</option>)}
          </select></label>
          {d.group1 && <label>Cấp 2 <select className="inp tb-select" aria-label="Cộng nhóm cấp 2" value={d.group2 ?? ''} onChange={(e) => set({ group2: e.target.value || null })}>
            <option value="">(Không)</option>
            {source.def.dims.filter((x) => x.code !== d.group1).map((x) => <option key={x.code} value={x.code}>{x.label}</option>)}
          </select></label>}
          {d.group1 && !d.compare && <label><input type="checkbox" checked={d.detail} onChange={(e) => set({ detail: e.target.checked })} /> Hiện dòng chi tiết</label>}
          <label><input type="checkbox" checked={d.total} onChange={(e) => set({ total: e.target.checked })} /> Dòng tổng cộng</label>
          {source.def.draft_option && <label><input type="checkbox" checked={d.draft} onChange={(e) => set({ draft: e.target.checked })} /> Gồm chứng từ chưa ghi sổ</label>}
          <label>Sắp xếp theo <select className="inp tb-select" aria-label="Sắp xếp theo" value={d.sort ?? ''} onChange={(e) => set({ sort: e.target.value || null })}>
            <option value="">(Mặc định)</option>
            {measures.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}
          </select></label>
          {d.sort && <label><input type="checkbox" checked={d.desc} onChange={(e) => set({ desc: e.target.checked })} /> Giảm dần</label>}
          {d.group1 && d.sort && <label>Chỉ lấy <input className="inp" style={{ width: 60 }} inputMode="numeric" aria-label="Số nhóm đầu" value={d.top ?? ''}
            onChange={(e) => set({ top: e.target.value ? Number(e.target.value.replace(/\D/g, '')) || null : null })} /> nhóm đầu</label>}
          {d.group1 && <label>So sánh <select className="inp tb-select" aria-label="Kỳ so sánh" value={d.compare ?? ''}
            onChange={(e) => set({ compare: e.target.value || null, detail: e.target.value ? false : d.detail })}>
            <option value="">(Không)</option><option value="prev">Kỳ trước</option><option value="year">Cùng kỳ năm trước</option>
          </select></label>}
          {d.compare && <label>Chỉ tiêu so sánh <select className="inp tb-select" aria-label="Chỉ tiêu so sánh" value={d.cmp_measure ?? ''}
            onChange={(e) => set({ cmp_measure: e.target.value || null })}>
            {measures.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}
          </select></label>}
        </div>
        {source.def.filters.length > 0 && <>
          <h4 style={{ margin: '12px 0 4px' }}>Điều kiện lọc cố định <span className="muted small">(người xem vẫn đổi được khi chạy)</span></h4>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'center' }}>
            {source.def.filters.map((x) => {
              const v = d.filters?.[x.code] ?? '';
              const setV = (nv: string | null) => set({ filters: { ...(d.filters ?? {}), [x.code]: nv || null } });
              return <label key={x.code}>{x.label}{' '}
                {x.kind === 'select' ? (
                  <select className="inp tb-select" aria-label={x.label} value={v} onChange={(e) => setV(e.target.value)}>
                    <option value="">{x.required ? '(Mặc định)' : '(Tất cả)'}</option>
                    {x.options?.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
                  </select>
                ) : x.kind === 'account' ? (
                  <input className="inp" style={{ width: 80 }} aria-label={x.label} inputMode="numeric" value={v} onChange={(e) => setV(e.target.value.replace(/\D/g, ''))} />
                ) : (
                  <span style={{ display: 'inline-block', width: 170 }}><Combo value={v || null} options={opts[x.kind]} allowClear showValue dropdownWidth={380} onChange={setV} /></span>
                )}
              </label>;
            })}
          </div>
        </>}
        <h4 style={{ margin: '12px 0 4px' }}>Cột tự tính <span className="muted small">(tối đa {src!.max_formulas}; công thức dùng mã chỉ tiêu: {source.formula_codes.join(', ')}; + − * / và ngoặc; chia cho 0 → trống; tỷ lệ % nhân 100)</span></h4>
        <table className="grid-table" data-testid="cr-formulas">
          <thead><tr><th style={{ width: 40 }}>Mã</th><th>Tên cột</th><th style={{ width: 120 }}>Kiểu</th><th>Công thức</th><th style={{ width: 30 }} /></tr></thead>
          <tbody>
            {formulas.map((x, i) => (
              <tr key={i}>
                <td className="muted">x{i + 1}</td>
                <td><input className="inp" style={{ width: '100%' }} maxLength={100} aria-label={`Tên cột tự tính ${i + 1}`} value={x.label} onChange={(e) => setFormula(i, { label: e.target.value })} /></td>
                <td><select className="inp" aria-label={`Kiểu cột tự tính ${i + 1}`} value={x.type} onChange={(e) => setFormula(i, { type: e.target.value as Formula['type'] })}>
                  {TYPES.map((t) => <option key={t.code} value={t.code}>{t.label}</option>)}</select></td>
                <td><input className="inp" style={{ width: '100%', fontFamily: 'monospace' }} maxLength={300} aria-label={`Công thức ${i + 1}`} value={x.expr}
                  placeholder="vd: profit / revenue * 100" onChange={(e) => setFormula(i, { expr: e.target.value })} /></td>
                <td><button className="icon-btn" title="Bỏ cột" aria-label={`Bỏ cột tự tính ${i + 1}`} onClick={() => removeFormula(i)}><Trash2 size={14} /></button></td>
              </tr>
            ))}
          </tbody>
        </table>
        {formulas.length < src!.max_formulas && <button className="btn btn-sm" style={{ marginTop: 4 }} data-testid="cr-add-formula"
          onClick={() => set({ formulas: [...formulas, { label: '', type: 'money', expr: '' }] })}><Plus size={13} /> Thêm cột tự tính</button>}
        <h4 style={{ margin: '12px 0 4px' }}>Cột hiện <span className="muted small">(không chọn = mọi cột; người xem vẫn chỉnh cột riêng)</span></h4>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12 }}>
          <div>{allCols.map((c) => <label key={c.code} style={{ display: 'block' }}><input type="checkbox" checked={shown.includes(c.code)} onChange={() => toggleCol(c.code)} /> {c.label}</label>)}</div>
          <div>{shown.map((c, i) => (
            <div key={c} style={{ display: 'flex', alignItems: 'center', gap: 4 }}>
              <span style={{ flex: 1 }}>{i + 1}. {allCols.find((x) => x.code === c)?.label ?? c}</span>
              <button className="icon-btn" disabled={i === 0} aria-label="Đưa lên" onClick={() => moveCol(i, -1)}><ArrowUp size={13} /></button>
              <button className="icon-btn" disabled={i === shown.length - 1} aria-label="Đưa xuống" onClick={() => moveCol(i, 1)}><ArrowDown size={13} /></button>
            </div>
          ))}</div>
        </div>
        <h4 style={{ margin: '12px 0 4px' }}>Vai trò được xem <span className="muted small">(không chọn = mọi người xem được báo cáo nguồn)</span></h4>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10 }}>
          {src!.roles.map((r) => <label key={r.id}><input type="checkbox" checked={f.role_ids.includes(r.id)}
            onChange={(e) => setF({ ...f, role_ids: e.target.checked ? [...f.role_ids, r.id] : f.role_ids.filter((x) => x !== r.id) })} /> {r.name}</label>)}
        </div>
      </>}
    </Dialog>
  );
}
