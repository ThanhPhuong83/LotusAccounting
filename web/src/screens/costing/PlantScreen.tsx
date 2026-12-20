import { useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { invalidate, useCatalog } from '../../lib/catalog';
import { plantsChanged, usePlants, type Plant, type PlantInfo } from '../../lib/plants';
import { can } from '../../lib/session';
import '../../styles/plan.css';

// ================================================================ Nhà máy, nơi làm của mặt hàng (270)

type Source = 'auto' | 'make' | 'buy' | 'transfer';
type ItemPlant = { item_id: number; item_code: string; item_name: string; unit: string; plant_id: number; plant_code: string; source: Source; source_plant_id: number | null; source_plant_code: string | null;
  transfer_days: number; bom_id: number | null; bom_code: string | null };
type Center = { id: number; code: string; name: string };

const SOURCE: Record<Source, string> = { auto: 'Tự động', make: 'Sản xuất', buy: 'Mua', transfer: 'Điều chuyển' };

export function PlantScreen() {
  const info = usePlants();
  const [tab, setTab] = useState<'plants' | 'items'>('plants');
  if (!info.enabled) return <Empty text="Đơn vị chưa bật nhiều nhà máy. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="pl-tabs">
          <button className={tab === 'plants' ? 'on' : ''} onClick={() => setTab('plants')}>Nhà máy</button>
          <button className={tab === 'items' ? 'on' : ''} onClick={() => setTab('items')}>Nơi làm của mặt hàng</button>
        </div>
      </div>
      {tab === 'plants' ? <PlantsTab info={info} /> : <ItemsTab plants={info.plants} />}
    </div>
  );
}

function PlantsTab({ info }: { info: PlantInfo }) {
  const [sel, setSel] = useState<Plant | null>(null);
  const [editing, setEditing] = useState<Plant | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const cols = useMemo<Column<Plant>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Tên nhà máy', width: 220 },
    { key: 'is_default', title: 'Mặc định', width: 76, value: (r) => (r.is_default ? '✓' : '') },
    { key: 'warehouses', title: 'Kho', width: 240, value: (r) => r.warehouses.map((w) => w.code).join(', ') },
    { key: 'work_centers', title: 'Trung tâm công việc', width: 240, value: (r) => r.work_centers.map((w) => w.code).join(', ') },
    { key: 'job_code', title: 'Vụ việc tập hợp chi phí', width: 160 }, { key: 'address', title: 'Địa chỉ', width: 220 },
    { key: 'is_active', title: 'Đang dùng', width: 80, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá nhà máy ${sel.code}?`, { danger: true }))) return;
    try { await del(`/plants/${sel.id}`); toast('Đã xoá.'); setSel(null); plantsChanged(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function costing(separate: boolean) {
    try { await put('/plants/settings', { enabled: true, costing: separate }); toast('Đã lưu cách tính giá thành.'); plantsChanged(); invalidate('jobs'); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="pl-new"><Plus size={14} /> Thêm nhà máy</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel || sel.is_default} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <label className="tb-field">Giá thành
          <select className="inp tb-select" value={info.costing ? '1' : '0'} disabled={!can('sys.admin')} onChange={(e) => void costing(e.target.value === '1')} data-testid="pl-costing">
            <option value="1">Riêng từng nhà máy</option><option value="0">Tính chung</option>
          </select></label>
      </div>
      <div className="muted small pad">Mỗi kho, mỗi trung tâm công việc thuộc một nhà máy. Kho, trung tâm thêm mới vào nhà máy mặc định cho đến khi được chọn ở nhà máy khác.</div>
      <DataGrid rows={info.plants} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="costing/plants/list" exportName="Nha may" emptyText="Chưa có nhà máy" />
      {editing && <PlantDialog row={editing === 'new' ? null : editing} costing={info.costing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); plantsChanged(); invalidate('warehouses'); invalidate('jobs'); }} />}
    </>
  );
}

function PlantDialog({ row, costing, onClose, onDone }: { row: Plant | null; costing: boolean; onClose: () => void; onDone: () => void }) {
  const warehouses = useCatalog('warehouses');
  const jobs = useCatalog('jobs');
  const { plants } = usePlants();
  const [centers, setCenters] = useState<Center[]>([]);
  useEffect(() => { get<Center[]>('/work-centers').then(setCenters, () => undefined); }, []);
  const [f, setF] = useState({
    code: row?.code ?? '', name: row?.name ?? '', address: row?.address ?? '', note: row?.note ?? '', is_default: row?.is_default ?? false, is_active: row?.is_active ?? true, job_id: row?.job_id ?? null as number | null,
    material: row?.material_warehouse_id ?? null as number | null, finished: row?.finished_warehouse_id ?? null as number | null,
  });
  const [wh, setWh] = useState<number[]>(row?.warehouses.map((w) => w.id) ?? []);
  const [wc, setWc] = useState<number[]>(row?.work_centers.map((w) => w.id) ?? []);
  const [err, setErr] = useState('');
  const owner = (kind: 'warehouses' | 'work_centers', id: number) => plants.find((p) => p.id !== row?.id && p[kind].some((x) => x.id === id))?.code;
  const own = warehouses.filter((w) => wh.includes(w.id)).map<ComboOption>((w) => ({ value: String(w.id), code: w.code, label: w.name }));
  const jobOpts = jobs.filter((j) => j.is_active || j.id === f.job_id).map<ComboOption>((j) => ({ value: String(j.id), code: j.code, label: j.name }));
  const flip = (list: number[], id: number) => (list.includes(id) ? list.filter((x) => x !== id) : [...list, id]);
  async function save() {
    const body = {
      code: f.code, name: f.name, address: f.address || null, note: f.note || null, is_default: f.is_default, is_active: f.is_active, job_id: f.job_id,
      material_warehouse_id: f.material && wh.includes(f.material) ? f.material : null, finished_warehouse_id: f.finished && wh.includes(f.finished) ? f.finished : null, warehouse_ids: wh, work_center_ids: wc,
    };
    try { if (row) await put(`/plants/${row.id}`, body); else await post('/plants', body); toast('Đã lưu nhà máy.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  const picks = (title: string, kind: 'warehouses' | 'work_centers', all: { id: number; code: string; name: string }[], on: number[], set: (v: number[]) => void) => (
    <fieldset className="pl-picks">
      <legend>{title}</legend>
      {all.map((x) => {
        const other = owner(kind, x.id);
        return <label key={x.id} className="chk"><input type="checkbox" checked={on.includes(x.id)} onChange={() => set(flip(on, x.id))} /> <b>{x.code}</b> {x.name}{other && <span className="muted small"> đang ở {other}</span>}</label>;
      })}
      {all.length === 0 && <span className="muted small">Chưa khai.</span>}
    </fieldset>);
  return (
    <Dialog title={row ? `Nhà máy ${row.code}` : 'Thêm nhà máy'} onClose={onClose} width="min(860px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="pl-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="pl-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={20} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="pl-code" /></label>
        <label className="fld span2"><span>Tên nhà máy<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="pl-name" /></label>
        <label className="fld span3"><span>Địa chỉ</span><input className="inp" value={f.address} maxLength={500} onChange={(e) => setF({ ...f, address: e.target.value })} /></label>
      </div>
      <div className="pl-two">
        {picks('Kho thuộc nhà máy', 'warehouses', warehouses.filter((w) => (w.is_active || wh.includes(w.id)) && !w.is_transit), wh, setWh)}
        {picks('Trung tâm công việc', 'work_centers', centers, wc, setWc)}
      </div>
      <div className="form-grid">
        <label className="fld"><span>Kho vật tư mặc định</span><Combo value={f.material && wh.includes(f.material) ? String(f.material) : null} options={own} allowClear onChange={(v) => setF({ ...f, material: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Kho thành phẩm mặc định</span><Combo value={f.finished && wh.includes(f.finished) ? String(f.finished) : null} options={own} allowClear onChange={(v) => setF({ ...f, finished: v ? Number(v) : null })} /></label>
        {costing && <label className="fld"><span>Vụ việc tập hợp chi phí</span><Combo value={f.job_id ? String(f.job_id) : null} options={jobOpts} placeholder="Để trống: tự lập theo mã nhà máy" dropdownWidth={340} onChange={(v) => setF({ ...f, job_id: v ? Number(v) : null })} /></label>}
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
        <label className="chk"><input type="checkbox" checked={f.is_default} disabled={row?.is_default} onChange={(e) => setF({ ...f, is_default: e.target.checked })} /> Nhà máy mặc định</label>
        <label className="chk"><input type="checkbox" checked={f.is_active} disabled={row?.is_default} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- mặt hàng làm ở đâu, lấy từ đâu

function ItemsTab({ plants }: { plants: Plant[] }) {
  const items = useCatalog('items');
  const [rows, setRows] = useState<ItemPlant[]>([]);
  const [tick, setTick] = useState(0);
  const [pick, setPick] = useState<number | null>(null);
  const [open, setOpen] = useState<number | null>(null);
  const canEdit = can('cat.edit');
  useEffect(() => { get<ItemPlant[]>('/plants/items').then(setRows, (e) => toast(errorText(e), 'error')); }, [tick]);
  const opts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const cols = useMemo<Column<ItemPlant>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 110 }, { key: 'item_name', title: 'Tên hàng', width: 240 }, { key: 'plant_code', title: 'Nhà máy', width: 90 },
    { key: 'source', title: 'Lấy hàng bằng', width: 200, value: (r) => SOURCE[r.source] + (r.source === 'transfer' ? ` từ ${r.source_plant_code}` : '') },
    { key: 'transfer_days', title: 'Ngày vận chuyển', type: 'number', width: 110, value: (r) => (r.source === 'transfer' ? r.transfer_days : null) }, { key: 'bom_code', title: 'Bộ định mức riêng', width: 140 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field" style={{ minWidth: 340 }}>Mặt hàng <Combo value={pick ? String(pick) : null} options={opts} allowClear dropdownWidth={420} placeholder="Chọn mặt hàng để khai…" onChange={(v) => setPick(v ? Number(v) : null)} /></label>
        <button className="btn btn-primary" disabled={!pick} onClick={() => setOpen(pick)} data-testid="pl-item"><Pencil size={14} /> Khai nơi làm</button>
      </div>
      <div className="muted small pad">Không khai thì mỗi nhà máy tự lo: có định mức thì sản xuất, không có thì mua. Khai khi một nhà máy lấy hàng của nhà máy khác, hoặc chỉ một nơi được làm.</div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => `${r.item_id}-${r.plant_id}`} onOpen={(r) => setOpen(r.item_id)} storageKey="costing/plants/items" exportName="Noi lam cua mat hang" emptyText="Chưa khai mặt hàng nào" />
      {open && <ItemDialog key={open} itemId={open} item={items.find((i) => i.id === open)} rows={rows.filter((r) => r.item_id === open)} plants={plants.filter((p) => p.is_active)} canEdit={canEdit} onClose={() => setOpen(null)}
        onDone={() => { setOpen(null); setPick(null); setTick((x) => x + 1); }} />}
    </>
  );
}

function ItemDialog({ itemId, item, rows, plants, canEdit, onClose, onDone }: { itemId: number; item?: { code: string; name: string }; rows: ItemPlant[]; plants: Plant[]; canEdit: boolean; onClose: () => void; onDone: () => void }) {
  const [list, setList] = useState(() => plants.map((p) => {
    const r = rows.find((x) => x.plant_id === p.id);
    return { plant_id: p.id, code: p.code, source: (r?.source ?? 'auto') as Source, source_plant_id: r?.source_plant_id ?? null, transfer_days: r?.transfer_days ?? 1 as number | null, bom_id: r?.bom_id ?? null };
  }));
  const [boms, setBoms] = useState<{ id: number; code: string; name: string; kind: string; is_active: boolean }[]>([]);
  const [err, setErr] = useState('');
  useEffect(() => { get<{ sets: typeof boms }>(`/boms/${itemId}/sets`).then((r) => setBoms(r.sets.filter((b) => b.kind === 'production' && b.is_active)), () => undefined); }, [itemId]);
  const set = (k: number, p: Partial<(typeof list)[number]>) => setList((ls) => ls.map((l, n) => (n === k ? { ...l, ...p } : l)));
  async function save() {
    try {
      await put(`/plants/items/${itemId}`, { plants: list.map((l) => ({ plant_id: l.plant_id, source: l.source, source_plant_id: l.source === 'transfer' ? l.source_plant_id : null, transfer_days: l.transfer_days ?? 0, bom_id: l.bom_id })) });
      toast('Đã lưu nơi làm.'); onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Nơi làm — ${item ? `${item.code} ${item.name}` : itemId}`} onClose={onClose} width="min(820px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="pli-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>{canEdit ? 'Huỷ' : 'Đóng'}</button>
        {canEdit && <button className="btn btn-primary" onClick={() => void save()} data-testid="pli-save">Lưu</button>}</>}>
      <table className="lines-table">
        <thead><tr><th style={{ width: 90 }}>Nhà máy</th><th style={{ width: 150 }}>Lấy hàng bằng</th><th>Từ nhà máy</th><th style={{ width: 130 }}>Ngày vận chuyển</th>{boms.length > 1 && <th style={{ width: 200 }}>Bộ định mức riêng</th>}</tr></thead>
        <tbody>
          {list.map((l, k) => (
            <tr key={l.plant_id} data-testid={`pli-${l.code}`}>
              <td><b>{l.code}</b></td>
              <td><select className="inp" value={l.source} disabled={!canEdit} onChange={(e) => set(k, { source: e.target.value as Source })}>{(Object.keys(SOURCE) as Source[]).map((s) => <option key={s} value={s}>{SOURCE[s]}</option>)}</select></td>
              <td>{l.source === 'transfer' && <select className="inp" aria-label="Từ nhà máy" value={l.source_plant_id ?? ''} disabled={!canEdit} onChange={(e) => set(k, { source_plant_id: e.target.value ? Number(e.target.value) : null })}>
                <option value="">Chọn nhà máy cấp hàng</option>{plants.filter((p) => p.id !== l.plant_id).map((p) => <option key={p.id} value={p.id}>{p.code} – {p.name}</option>)}</select>}</td>
              <td>{l.source === 'transfer' && <MoneyInput value={l.transfer_days} decimals={0} disabled={!canEdit} onChange={(v) => set(k, { transfer_days: v })} />}</td>
              {boms.length > 1 && <td>{l.source !== 'buy' && l.source !== 'transfer' && <select className="inp" value={l.bom_id ?? ''} disabled={!canEdit} onChange={(e) => set(k, { bom_id: e.target.value ? Number(e.target.value) : null })}>
                <option value="">Bộ mặc định</option>{boms.map((b) => <option key={b.id} value={b.id}>{b.code} – {b.name}</option>)}</select>}</td>}
            </tr>))}
        </tbody>
      </table>
    </Dialog>
  );
}
