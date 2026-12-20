import { useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import type { DefectReason } from './QualityParts';

// ================================================================ Tỷ lệ hỏng, làm lại (272)

const BY = [['operation', 'Công đoạn'], ['center', 'Trung tâm'], ['asset', 'Máy'], ['reason', 'Lý do'], ['item', 'Sản phẩm'], ['worker', 'Tổ, người làm'], ['order', 'Lệnh sản xuất'], ['month', 'Tháng']] as const;
type Row = { key: string; code: string; name: string; done: number; scrap: number; rework: number; scrap_rate: number | null; rework_rate: number | null };
type ReworkRow = { order_id: number; order_code: string; is_rework: boolean; source_code: string | null; items: string; good: number; scrap: number; machine_hours: number; labor_hours: number; hour_cost: number; material_cost: number; total: number };

export function DefectScreen() {
  const [tab, setTab] = useState<'report' | 'rework' | 'reasons'>('report');
  const tabs = <div className="seg" data-testid="dr-tabs">{([['report', 'Tỷ lệ hỏng'], ['rework', 'Chi phí làm lại'], ['reasons', 'Lý do hỏng']] as const).map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{t}</button>)}</div>;
  const [from, setFrom] = useState<string | null>(`${isoToday().slice(0, 7)}-01`);
  const [to, setTo] = useState<string | null>(isoToday());
  const range = <><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></>;
  if (tab === 'reasons') return <Reasons tabs={tabs} />;
  return tab === 'report' ? <Report tabs={tabs} range={range} from={from} to={to} /> : <Rework tabs={tabs} range={range} from={from} to={to} />;
}

type Part = { tabs: React.ReactNode; range: React.ReactNode; from: string | null; to: string | null };
const pct = (v: number | null) => (v == null ? '' : `${fmtMoney(Number(v), 2)}%`);

function Report({ tabs, range, from, to }: Part) {
  const items = useCatalog('items');
  const [by, setBy] = useState<(typeof BY)[number][0]>('operation');
  const [item, setItem] = useState<number | null>(null);
  const [data, setData] = useState<{ total: Row; rows: Row[] } | null>(null);
  useEffect(() => { if (from && to) get<{ total: Row; rows: Row[] }>('/production-ops/defects/report', { from, to, by, itemId: item ?? undefined }).then(setData, (e) => toast(errorText(e), 'error')); }, [from, to, by, item]);
  const opts = useMemo<ComboOption[]>(() => items.filter((i) => i.item_type === 'finished' || i.item_type === 'goods').map((i) => ({ value: String(i.id), code: i.code, label: i.name })), [items]);
  const max = Math.max(1, ...(data?.rows.map((r) => Number(r.scrap) + Number(r.rework)) ?? []));
  const cols = useMemo<Column<Row>[]>(() => [
    ...(['center', 'asset', 'reason', 'item'].includes(by) ? [{ key: 'code', title: 'Mã', width: 100 } as Column<Row>] : []), { key: 'name', title: BY.find(([k]) => k === by)![1], width: 240 },
    ...(by === 'reason' ? [] : [{ key: 'done', title: 'Đã làm', type: 'number', decimals: 3, width: 110, total: true } as Column<Row>]),
    { key: 'scrap', title: 'Hỏng', type: 'number', decimals: 3, width: 100, total: true }, { key: 'scrap_rate', title: 'Tỷ lệ hỏng', width: 100, align: 'right', value: (r) => pct(r.scrap_rate) },
    { key: 'rework', title: 'Phải làm lại', type: 'number', decimals: 3, width: 110, total: true }, { key: 'rework_rate', title: 'Tỷ lệ làm lại', width: 110, align: 'right', value: (r) => pct(r.rework_rate) },
    { key: 'bar', title: 'Hỏng, làm lại', width: 260, render: (r) => <span className="df-bar" title={`Hỏng ${fmtMoney(Number(r.scrap), 3)}, làm lại ${fmtMoney(Number(r.rework), 3)}`}><i className="df-scrap" style={{ width: `${(Number(r.scrap) * 100) / max}%` }} /><i className="df-rework" style={{ width: `${(Number(r.rework) * 100) / max}%` }} /></span> },
  ], [by, max]);
  return (
    <div className="split">
      <div className="toolbar">{tabs}<span className="toolbar-sep" />{range}<label className="tb-field">Gộp theo <select className="inp tb-select" value={by} onChange={(e) => setBy(e.target.value as typeof by)} data-testid="dr-by">{BY.map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></label>
        <label className="tb-field" style={{ minWidth: 240 }}>Sản phẩm <Combo value={item ? String(item) : null} options={opts} allowClear placeholder="Tất cả" dropdownWidth={360} onChange={(v) => setItem(v ? Number(v) : null)} /></label></div>
      {data && <div className="check-strip" data-testid="dr-total">Đã làm {fmtMoney(Number(data.total.done), 3)} · hỏng {fmtMoney(Number(data.total.scrap), 3)} ({pct(data.total.scrap_rate) || '0%'}) · phải làm lại {fmtMoney(Number(data.total.rework), 3)} ({pct(data.total.rework_rate) || '0%'}).
        <span className="muted small"> Tính theo lượt làm ở từng công đoạn: một sản phẩm qua ba công đoạn là ba lượt.</span></div>}
      <div className="split-fill"><DataGrid rows={data?.rows ?? []} columns={cols} rowKey={(r) => r.key} storageKey={`costing/defects/${by}`} exportName="Ty le hong" emptyText="Không có báo cáo công đoạn trong khoảng ngày này" /></div>
    </div>
  );
}

function Rework({ tabs, range, from, to }: Part) {
  const [rows, setRows] = useState<ReworkRow[]>([]);
  useEffect(() => { if (from && to) get<ReworkRow[]>('/production-ops/defects/rework', { from, to }).then(setRows, (e) => toast(errorText(e), 'error')); }, [from, to]);
  const cols = useMemo<Column<ReworkRow>[]>(() => [
    { key: 'order_code', title: 'Lệnh', width: 120, render: (r) => <button className="link-btn" onClick={() => drillTo('costing/production-orders', { open: r.order_id })}>{r.order_code}</button> },
    { key: 'is_rework', title: 'Làm lại ở', width: 170, value: (r) => (r.is_rework ? `Lệnh làm lại${r.source_code ? ` của ${r.source_code}` : ''}` : 'Ngay trong lệnh') }, { key: 'items', title: 'Sản phẩm', width: 160 },
    { key: 'good', title: 'Làm lại đạt', type: 'number', decimals: 3, width: 100, total: true }, { key: 'scrap', title: 'Vẫn hỏng', type: 'number', decimals: 3, width: 90, total: true }, { key: 'machine_hours', title: 'Giờ máy', type: 'number', decimals: 2, width: 86, total: true },
    { key: 'labor_hours', title: 'Giờ công', type: 'number', decimals: 2, width: 86, total: true }, { key: 'hour_cost', title: 'Tiền giờ (ước tính)', type: 'number', width: 130, total: true }, { key: 'material_cost', title: 'Vật tư thêm', type: 'number', width: 120, total: true },
    { key: 'total', title: 'Tổng', type: 'number', width: 130, total: true },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">{tabs}<span className="toolbar-sep" />{range}<span className="muted small">Tiền giờ = giờ làm lại × đơn giá giờ khai ở trung tâm công việc. Chỉ để quản trị, không phải bút toán.</span></div>
      <div className="split-fill"><DataGrid rows={rows} columns={cols} rowKey={(r) => r.order_id} storageKey="costing/defects/rework" exportName="Chi phi lam lai" emptyText="Không có làm lại trong khoảng ngày này" /></div>
    </div>
  );
}

function Reasons({ tabs }: { tabs: React.ReactNode }) {
  const [data, setData] = useState<{ required: boolean; reasons: DefectReason[] }>({ required: false, reasons: [] });
  const [sel, setSel] = useState<DefectReason | null>(null);
  const [editing, setEditing] = useState<DefectReason | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const load = () => get<typeof data>('/production-ops/defects/reasons').then((r) => { setData(r); setSel(null); }, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  const cols = useMemo<Column<DefectReason>[]>(() => [{ key: 'code', title: 'Mã', width: 110 }, { key: 'name', title: 'Tên lý do', width: 280 }, { key: 'repairable', title: 'Sửa được', type: 'bool', width: 90 }, { key: 'note', title: 'Ghi chú', width: 300 }, { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 90 }], []);
  async function remove() { if (sel && await confirmDialog(`Xoá lý do ${sel.name}?`, { danger: true })) try { await del(`/production-ops/defects/reasons/${sel.id}`); await load(); } catch (e) { toast(errorText(e), 'error'); } }
  async function require(v: boolean) { try { await put('/production-ops/defects/settings', { reason_required: v }); await load(); } catch (e) { toast(errorText(e), 'error'); } }
  return (
    <div className="split">
      <div className="toolbar">{tabs}<span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="dr-new"><Plus size={14} /> Thêm lý do</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => setEditing(sel)}><Pencil size={14} /> Sửa</button><button className="btn" disabled={!canEdit || !sel || sel.used} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <label className="fld-check"><input type="checkbox" checked={data.required} disabled={!can('sys.admin')} onChange={(e) => void require(e.target.checked)} data-testid="dr-required" /> Bắt buộc ghi đủ lý do khi báo hỏng, làm lại</label>
        <button className="icon-btn" onClick={() => void load()} title="Làm tươi"><RefreshCw size={16} /></button></div>
      <div className="split-fill"><DataGrid rows={data.reasons} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)} storageKey="costing/defects/reasons" exportName="Ly do hong" emptyText="Chưa có lý do hỏng" /></div>
      {editing && <ReasonDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); void load(); }} />}
    </div>
  );
}

function ReasonDialog({ row, onClose, onDone }: { row: DefectReason | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', repairable: row?.repairable ?? false, note: row?.note ?? '', is_active: row?.is_active ?? true });
  const [err, setErr] = useState('');
  async function save() { try { if (row) await put(`/production-ops/defects/reasons/${row.id}`, f); else await post('/production-ops/defects/reasons', f); toast('Đã lưu lý do.'); onDone(); } catch (e) { setErr(errorText(e)); } }
  return (
    <Dialog title={row ? `Lý do ${row.code}` : 'Thêm lý do hỏng'} onClose={onClose} width="min(620px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="dd-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="dd-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="dd-code" /></label>
        <label className="fld span2"><span>Tên<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="dd-name" /></label>
        <label className="fld-check"><input type="checkbox" checked={f.repairable} onChange={(e) => setF({ ...f, repairable: e.target.checked })} data-testid="dd-repairable" /> Sửa được (cho ghi vào phần Cần làm lại)</label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}
