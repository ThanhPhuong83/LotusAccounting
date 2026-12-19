import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { KeyRound, Pencil, Plus, Printer, RefreshCw, Save, Trash2, Undo2, UserCheck, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { openTradeVoucher } from '../trade/tradeTypes';

// ================================================================ Quản lý kho theo việc (307): thiết lập (kho, khu, vị trí, ô cố định, máy cầm tay, nhân viên, nhãn) và việc kho

export type Wh = { id: number; code: string; name: string; wms: boolean; receiving_bin_id: number | null; receiving_bin_code: string | null; putaway_rules: string; bins: number; zones: number; open_receipts: number; open_tasks: number;
  shipping_bin_id: number | null; shipping_bin_code: string | null; line_bin_id: number | null; line_bin_code: string | null; ship_doc: 'invoice' | 'delivery'; open_picks: number };
type Zone = { id: number; code: string; name: string; kind: string; bins: number };
type Bin = { id: number; code: string; name: string | null; is_active: boolean; zone_id: number | null; walk_seq: number | null; capacity: number | null; stock: number; items: number };
type FixedBin = { id: number; item_id: number; item_code: string; item_name: string; unit: string; bin_id: number; bin_code: string; min_qty: number | null; max_qty: number | null };
type Device = { id: number; code: string; name: string; warehouse_id: number; warehouse_code: string; token_hint: string; is_active: boolean; last_seen: string | null; worker_name: string | null };
export type Worker = { id: number; code: string; name: string; team: string | null; is_active: boolean; is_leader: boolean; badge_no: string | null; has_pin: boolean; locked: boolean; device_code: string | null };
type Receipt = { id: number; receipt_no: string; status: string; started_at: string; done_at: string | null; warehouse_code: string; order_id: number; order_no: string; partner_name: string; worker_name: string | null;
  device_code: string | null; voucher_id: number | null; voucher_no: string | null; voucher_status: string | null; post_error: string | null; lines: number; putaway_open: number; waiting_qc: number };
type Task = { id: number; status: string; item_code: string; item_name: string; unit: string; quantity: number; from_bin_code: string | null; suggested_bin_code: string | null; bin_code?: string | null;
  receipt_no: string | null; order_no: string | null; partner_name?: string | null; assigned_worker_id?: number | null; assigned_worker_name?: string | null; worker_name?: string | null; done_at?: string | null;
  move_no?: string | null; lots?: string | null; note?: string | null; created_at?: string };

export const ZONE_KINDS: [string, string][] = [['receiving', 'Nhận hàng'], ['storage', 'Cất trữ'], ['picking', 'Soạn lẻ'], ['qc', 'Chờ kiểm'], ['shipping', 'Giao hàng'], ['damaged', 'Hàng hỏng']];
const ZK = Object.fromEntries(ZONE_KINDS);
const RULES: [string, string][] = [['fixed', 'Ô cố định của mặt hàng'], ['same', 'Ô đang có cùng mặt hàng, còn chỗ'], ['empty', 'Ô trống']];
const RK = Object.fromEntries(RULES);
const qty = (v: number | null | undefined) => (v == null ? '' : fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : 3));
const RSTATUS: Record<string, string> = { open: 'Đang nhận', done: 'Xong', cancelled: 'Đã huỷ' };
const TSTATUS: Record<string, string> = { open: 'Chờ cất', waiting_qc: 'Chờ kiểm', done: 'Đã cất', cancelled: 'Đã bỏ' };

export function useLoad<T>(path: string | null, query?: Record<string, string>) {
  const [rows, setRows] = useState<T | null>(null);
  const key = JSON.stringify(query ?? {});
  const seq = useRef(0);
  // Đổi bộ lọc liên tiếp: chỉ nhận kết quả của lần gọi mới nhất (kết quả cũ về trễ thì bỏ).
  const load = useCallback(() => {
    const n = ++seq.current;
    if (path) return get<T>(path, query).then((r) => { if (n === seq.current) setRows(r); }, (e) => { if (n === seq.current) toast(errorText(e), 'error'); });
    setRows(null); return Promise.resolve();
  }, [path, key]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [load]);
  return [rows, load] as const;
}

export function WhPicker({ value, onChange, onlyWms }: { value: number | null; onChange: (v: number | null) => void; onlyWms?: boolean }) {
  const [rows] = useLoad<Wh[]>('/wms/warehouses');
  const opts = useMemo<ComboOption[]>(() => (rows ?? []).filter((w) => !onlyWms || w.wms).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [rows, onlyWms]);
  useEffect(() => { if (value == null && opts.length) onChange(Number(opts[0].value)); }, [opts]); // eslint-disable-line react-hooks/exhaustive-deps
  return <label className="tb-field">Kho <div style={{ width: 240 }}><Combo value={value ? String(value) : null} options={opts} onChange={(v) => onChange(v ? Number(v) : null)} id="wms-wh" /></div></label>;
}

// ---------------------------------------------------------------- Thiết lập

const SETUP_TABS = [['wh', 'Kho'], ['zones', 'Khu & vị trí'], ['fixed', 'Ô cố định'], ['devices', 'Máy cầm tay'], ['workers', 'Nhân viên kho'], ['labels', 'In nhãn']] as const;
type SetupTab = (typeof SETUP_TABS)[number][0];

export function WmsSetupScreen() {
  const [tab, setTab] = useState<SetupTab>('wh');
  if (!moduleOn('wms')) return <Empty text="Đơn vị chưa bật Quản lý kho theo việc. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="wms-tabs">{SETUP_TABS.map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)} data-testid={`wms-tab-${k}`}>{t}</button>)}</div>
        <span className="grow" />
        <a className="btn" href="/#/kho" target="_blank" rel="noreferrer" title="Màn hình máy cầm tay: mở trên điện thoại / máy quét rồi gắn mã máy">Mở màn hình máy cầm tay</a>
      </div>
      {tab === 'wh' && <WarehousesTab />}
      {tab === 'zones' && <ZonesTab />}
      {tab === 'fixed' && <FixedTab />}
      {tab === 'devices' && <DevicesTab />}
      {tab === 'workers' && <WorkersTab />}
      {tab === 'labels' && <LabelsTab />}
    </div>
  );
}

function WarehousesTab() {
  const [rows, load] = useLoad<Wh[]>('/wms/warehouses');
  const [sel, setSel] = useState<Wh | null>(null);
  const [editing, setEditing] = useState<Wh | null>(null);
  const cols = useMemo<Column<Wh>[]>(() => [
    { key: 'code', title: 'Mã kho', width: 90 }, { key: 'name', title: 'Tên kho', width: 220 }, { key: 'wms', title: 'Quản lý theo việc', width: 120, value: (r) => (r.wms ? '✓' : '') },
    { key: 'receiving_bin_code', title: 'Vị trí nhận hàng', width: 120 }, { key: 'shipping_bin_code', title: 'Vị trí chờ giao', width: 110 },
    { key: 'line_bin_code', title: 'Cấp ra chuyền', width: 100 }, { key: 'ship_doc', title: 'Giao đơn bán lập', width: 130, value: (r) => (r.wms ? (r.ship_doc === 'delivery' ? 'Phiếu giao hàng' : 'Hoá đơn bán') : '') },
    { key: 'putaway_rules', title: 'Thứ tự gợi ý cất', width: 300, value: (r) => r.putaway_rules.split(',').map((x) => RK[x]).join(' → ') },
    { key: 'bins', title: 'Số vị trí', width: 80, type: 'number' }, { key: 'zones', title: 'Số khu', width: 70, type: 'number' },
    { key: 'open_receipts', title: 'Phiếu nhận đang mở', width: 120, type: 'number' }, { key: 'open_tasks', title: 'Việc chưa xong', width: 100, type: 'number' },
    { key: 'open_picks', title: 'Phiếu soạn chưa giao', width: 120, type: 'number' },
  ], []);
  return (
    <>
      <div className="toolbar"><button className="btn btn-primary" disabled={!can('cat.edit') || !sel} onClick={() => sel && setEditing(sel)} data-testid="wms-wh-edit"><Pencil size={14} /> Thiết lập kho</button></div>
      <div className="muted small pad">Bật cho từng kho. Kho bật quản lý theo việc: nhận hàng bằng máy cầm tay theo đơn mua, hàng để ở vị trí nhận rồi sinh việc cất có gợi ý vị trí. Các kho khác vẫn nhập, xuất như cũ.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => can('cat.edit') && setEditing(r)}
        storageKey="inventory/wms-setup/wh" exportName="Kho theo viec" emptyText="Chưa có kho" />
      {editing && <WhDialog row={editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function WhDialog({ row, onClose, onDone }: { row: Wh; onClose: () => void; onDone: () => void }) {
  const [bins] = useLoad<Bin[]>('/wms/bins', { warehouseId: String(row.id) });
  const [zones] = useLoad<Zone[]>('/wms/zones', { warehouseId: String(row.id) });
  const [f, setF] = useState({ wms: row.wms, receiving_bin_id: row.receiving_bin_id, rules: row.putaway_rules.split(','), shipping_bin_id: row.shipping_bin_id, line_bin_id: row.line_bin_id,
    ship_doc: row.ship_doc });
  const [err, setErr] = useState('');
  const zoneKind = (b: Bin) => zones?.find((z) => z.id === b.zone_id)?.kind ?? null;
  const binOpts = (bins ?? []).filter((b) => b.is_active && (zoneKind(b) == null || zoneKind(b) === 'receiving')).map((b) => ({ value: String(b.id), code: b.code, label: b.name ?? '' }));
  const shipOpts = (bins ?? []).filter((b) => b.is_active && (zoneKind(b) == null || zoneKind(b) === 'shipping')).map((b) => ({ value: String(b.id), code: b.code, label: b.name ?? '' }));
  const move = (i: number, d: number) => { const r = [...f.rules]; [r[i], r[i + d]] = [r[i + d], r[i]]; setF({ ...f, rules: r }); };
  async function save() {
    try {
      await put(`/wms/warehouses/${row.id}`, { wms: f.wms, receiving_bin_id: f.receiving_bin_id, putaway_rules: f.rules.join(','), shipping_bin_id: f.shipping_bin_id, line_bin_id: f.line_bin_id, ship_doc: f.ship_doc });
      toast('Đã lưu.'); onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Kho ${row.code} — quản lý theo việc`} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow" data-testid="wms-wh-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="wms-wh-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld-check span3"><input type="checkbox" checked={f.wms} onChange={(e) => setF({ ...f, wms: e.target.checked })} data-testid="wms-wh-on" /> Quản lý kho theo việc (máy cầm tay)</label>
        <label className="fld span3"><span>Vị trí nhận hàng<i className="req">*</i></span><Combo value={f.receiving_bin_id ? String(f.receiving_bin_id) : null} options={binOpts} allowClear onChange={(v) => setF({ ...f, receiving_bin_id: v ? Number(v) : null })} id="wms-wh-recv" /></label>
      </div>
      <p className="muted small">Hàng nhận bằng máy cầm tay ghi nhập kho vào vị trí này, chờ cất. Chọn vị trí ở khu Nhận hàng (hoặc chưa gắn khu). Chưa có vị trí thì khai ở Danh mục › Vị trí trong kho.</p>
      <div className="fld"><span>Thứ tự quy tắc gợi ý vị trí cất</span>
        {f.rules.map((r, i) => <div key={r} className="row" style={{ display: 'flex', gap: 6, alignItems: 'center', margin: '3px 0' }}>
          <b style={{ width: 18 }}>{i + 1}.</b><span style={{ flex: 1 }}>{RK[r]}</span>
          <button className="btn btn-sm" disabled={i === 0} onClick={() => move(i, -1)}>↑</button><button className="btn btn-sm" disabled={i === f.rules.length - 1} onClick={() => move(i, 1)}>↓</button></div>)}
      </div>
      <p className="muted small">Gợi ý chỉ chọn vị trí ở khu Cất trữ, Soạn lẻ hoặc chưa gắn khu, còn đủ sức chứa (vị trí không khai sức chứa coi như không giới hạn). Người cất được cất chỗ khác bằng cách quét mã vị trí đó.</p>
      <h4>Soạn hàng, giao hàng</h4>
      <div className="form-grid">
        <label className="fld"><span>Vị trí chờ giao</span><Combo value={f.shipping_bin_id ? String(f.shipping_bin_id) : null} options={shipOpts} allowClear onChange={(v) => setF({ ...f, shipping_bin_id: v ? Number(v) : null })} id="wms-wh-ship" /></label>
        <label className="fld"><span>Vị trí cấp ra chuyền</span><Combo value={f.line_bin_id ? String(f.line_bin_id) : null} options={shipOpts} allowClear onChange={(v) => setF({ ...f, line_bin_id: v ? Number(v) : null })} id="wms-wh-line" /></label>
        <label className="fld"><span>Giao đơn bán thì lập</span><select className="inp" value={f.ship_doc} onChange={(e) => setF({ ...f, ship_doc: e.target.value as 'invoice' | 'delivery' })} data-testid="wms-wh-shipdoc">
          <option value="invoice">Hoá đơn bán (nháp)</option><option value="delivery">Phiếu giao hàng</option></select></label>
      </div>
      <p className="muted small">Hàng soạn xong chuyển về vị trí chờ giao (vật tư cho lệnh sản xuất về vị trí cấp ra chuyền, trống thì về vị trí chờ giao); chọn vị trí ở khu Giao hàng (hoặc chưa gắn khu). Xác nhận giao đơn bán: <b>Hoá đơn bán</b> — lập hoá đơn nháp theo số thực soạn, văn phòng kiểm tra, ghi sổ và phát hành hoá đơn điện tử như hiện nay; <b>Phiếu giao hàng</b> — lập phiếu xuất giao hàng (Nợ 157) ghi sổ ngay, hoá đơn lập sau từ phiếu giao.</p>
    </Dialog>
  );
}

function ZonesTab() {
  const [wh, setWh] = useState<number | null>(null);
  const q = wh ? { warehouseId: String(wh) } : undefined;
  const [zones, loadZones] = useLoad<Zone[]>(wh ? '/wms/zones' : null, q);
  const [bins, loadBins] = useLoad<Bin[]>(wh ? '/wms/bins' : null, q);
  const [edit, setEdit] = useState<Record<number, { zone_id: number | null; walk_seq: number | null }>>({});
  const [selZ, setSelZ] = useState<Zone | null>(null);
  const [editingZ, setEditingZ] = useState<Zone | 'new' | null>(null);
  const [selB, setSelB] = useState<Bin | null>(null);
  const canEdit = can('cat.edit');
  useEffect(() => setEdit({}), [bins]);
  const cur = (b: Bin) => edit[b.id] ?? { zone_id: b.zone_id, walk_seq: b.walk_seq };
  const set = (b: Bin, p: Partial<{ zone_id: number | null; walk_seq: number | null }>) => setEdit((e) => ({ ...e, [b.id]: { ...cur(b), ...p } }));
  const zcols = useMemo<Column<Zone>[]>(() => [{ key: 'code', title: 'Mã khu', width: 80 }, { key: 'name', title: 'Tên khu', width: 160 }, { key: 'kind', title: 'Loại', width: 100, value: (r) => ZK[r.kind] }, { key: 'bins', title: 'Vị trí', width: 60, type: 'number' }], []);
  const bcols: Column<Bin>[] = [
    { key: 'code', title: 'Vị trí', width: 100 }, { key: 'name', title: 'Tên', width: 140 },
    { key: 'zone_id', title: 'Khu', width: 170, value: (r) => zones?.find((z) => z.id === cur(r).zone_id)?.code ?? '', render: (r) => (
      <select className="inp" value={cur(r).zone_id ?? ''} disabled={!canEdit} onChange={(e) => set(r, { zone_id: e.target.value ? Number(e.target.value) : null })} data-testid={`wms-bin-zone-${r.code}`}>
        <option value="">(chưa gắn)</option>{zones?.map((z) => <option key={z.id} value={z.id}>{z.code} · {ZK[z.kind]}</option>)}</select>) },
    { key: 'walk_seq', title: 'Thứ tự đi', width: 90, value: (r) => cur(r).walk_seq, render: (r) => (
      <input className="inp" inputMode="numeric" style={{ width: 70 }} value={cur(r).walk_seq ?? ''} disabled={!canEdit} onChange={(e) => set(r, { walk_seq: e.target.value === '' ? null : Number(e.target.value.replace(/\D/g, '')) })} data-testid={`wms-bin-seq-${r.code}`} />) },
    { key: 'capacity', title: 'Sức chứa', width: 90, type: 'number', value: (r) => r.capacity }, { key: 'stock', title: 'Đang chứa', width: 90, type: 'number' }, { key: 'items', title: 'Số mặt hàng', width: 80, type: 'number' },
    { key: 'is_active', title: 'Đang dùng', width: 70, value: (r) => (r.is_active ? '✓' : '') },
  ];
  const dirty = Object.keys(edit).length > 0;
  async function saveBins() {
    try { await put('/wms/bins', { warehouse_id: wh, bins: Object.entries(edit).map(([id, v]) => ({ id: Number(id), ...v })) }); toast('Đã lưu khu, thứ tự đi.'); void loadBins(); void loadZones(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function removeZone() {
    if (!selZ || !(await confirmDialog(`Xoá khu ${selZ.code}? Các vị trí của khu thành chưa gắn khu.`, { danger: true }))) return;
    try { await del(`/wms/zones/${selZ.id}`); setSelZ(null); void loadZones(); void loadBins(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const print = (all: boolean) => openPdf(`/wms/labels.pdf?kind=bin&warehouseId=${wh}${!all && selB ? `&ids=${selB.id}` : ''}`, 'NhanViTri.pdf').catch((e) => toast(errorText(e), 'error'));
  return (
    <>
      <div className="toolbar"><WhPicker value={wh} onChange={setWh} /></div>
      <div className="wms-2col" style={{ display: 'grid', gridTemplateColumns: 'minmax(320px, 1fr) 2.2fr', gap: 8, minHeight: 0, flex: 1 }}>
        <div className="split">
          <div className="toolbar">
            <button className="btn btn-primary" disabled={!canEdit || !wh} onClick={() => setEditingZ('new')} data-testid="wms-zone-new"><Plus size={14} /> Thêm khu</button>
            <button className="btn" disabled={!canEdit || !selZ} onClick={() => selZ && setEditingZ(selZ)}><Pencil size={14} /> Sửa</button>
            <button className="btn" disabled={!canEdit || !selZ} onClick={() => void removeZone()}><Trash2 size={14} /> Xoá</button>
          </div>
          <DataGrid rows={zones ?? []} columns={zcols} rowKey={(r) => r.id} loading={!!wh && !zones} selectedKey={selZ?.id ?? null} onSelect={(r) => setSelZ(r ?? null)} onOpen={(r) => canEdit && setEditingZ(r)}
            storageKey="inventory/wms-setup/zones" exportName="Khu kho" emptyText="Chưa có khu" />
        </div>
        <div className="split">
          <div className="toolbar">
            <button className="btn btn-primary" disabled={!dirty} onClick={() => void saveBins()} data-testid="wms-bins-save"><Save size={14} /> Lưu khu, thứ tự đi</button>
            <button className="btn" disabled={!dirty} onClick={() => setEdit({})}><X size={14} /> Bỏ thay đổi</button>
            <span className="toolbar-sep" />
            <button className="btn" disabled={!wh || !selB} onClick={() => void print(false)}><Printer size={14} /> In nhãn đang chọn</button>
            <button className="btn" disabled={!wh || !bins?.length} onClick={() => void print(true)} data-testid="wms-bin-labels"><Printer size={14} /> In nhãn tất cả</button>
          </div>
          <DataGrid rows={bins ?? []} columns={bcols} rowKey={(r) => r.id} loading={!!wh && !bins} selectedKey={selB?.id ?? null} onSelect={(r) => setSelB(r ?? null)}
            storageKey="inventory/wms-setup/bins" exportName="Vi tri kho" emptyText="Kho chưa khai vị trí (Danh mục › Vị trí trong kho)" />
        </div>
      </div>
      {editingZ && wh && <ZoneDialog wh={wh} row={editingZ === 'new' ? null : editingZ} onClose={() => setEditingZ(null)} onDone={() => { setEditingZ(null); setSelZ(null); void loadZones(); }} />}
    </>
  );
}

function ZoneDialog({ wh, row, onClose, onDone }: { wh: number; row: Zone | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', kind: row?.kind ?? 'storage' });
  const [err, setErr] = useState('');
  async function save() {
    const body = { ...f, warehouse_id: wh };
    try { if (row) await put(`/wms/zones/${row.id}`, body); else await post('/wms/zones', body); toast('Đã lưu khu.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Khu ${row.code}` : 'Thêm khu'} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow" data-testid="wms-zone-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="wms-zone-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã khu<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="wms-zone-code" /></label>
        <label className="fld span2"><span>Tên khu<i className="req">*</i></span><input className="inp" value={f.name} maxLength={150} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="wms-zone-name" /></label>
        <label className="fld"><span>Loại khu</span><select className="inp" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })} data-testid="wms-zone-kind">{ZONE_KINDS.map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></label>
      </div>
    </Dialog>
  );
}

function FixedTab() {
  const [wh, setWh] = useState<number | null>(null);
  const [rows, load] = useLoad<FixedBin[]>(wh ? '/wms/fixed-bins' : null, wh ? { warehouseId: String(wh) } : undefined);
  const [sel, setSel] = useState<FixedBin | null>(null);
  const [editing, setEditing] = useState<FixedBin | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const cols = useMemo<Column<FixedBin>[]>(() => [
    { key: 'bin_code', title: 'Vị trí', width: 100 }, { key: 'item_code', title: 'Mã hàng', width: 110 }, { key: 'item_name', title: 'Tên hàng', width: 240 }, { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'min_qty', title: 'Tối thiểu', width: 90, type: 'number', decimals: 3 }, { key: 'max_qty', title: 'Tối đa', width: 90, type: 'number', decimals: 3 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Bỏ ô cố định ${sel.bin_code} của ${sel.item_code}?`, { danger: true }))) return;
    try { await del(`/wms/fixed-bins/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <WhPicker value={wh} onChange={setWh} />
        <button className="btn btn-primary" disabled={!canEdit || !wh} onClick={() => setEditing('new')} data-testid="wms-fixed-new"><Plus size={14} /> Thêm</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
      </div>
      <div className="muted small pad">Ô cố định: mỗi mặt hàng một vị trí quen thuộc ở khu Cất trữ / Soạn lẻ, gợi ý cất ưu tiên ô này (theo thứ tự quy tắc của kho). Khai cả tối thiểu và tối đa thì phần mềm tự lập việc bổ sung ô từ khu cất trữ (Nhận hàng, việc kho › Bổ sung ô soạn); bỏ trống thì không bổ sung tự động.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!!wh && !rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="inventory/wms-setup/fixed" exportName="O co dinh" emptyText="Chưa khai ô cố định" />
      {editing && wh && <FixedDialog wh={wh} row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function FixedDialog({ wh, row, onClose, onDone }: { wh: number; row: FixedBin | null; onClose: () => void; onDone: () => void }) {
  const items = useCatalog('items');
  const [bins] = useLoad<Bin[]>('/wms/bins', { warehouseId: String(wh) });
  const [f, setF] = useState({ item_id: row?.item_id ?? null as number | null, bin_id: row?.bin_id ?? null as number | null, min_qty: row?.min_qty == null ? '' : String(row.min_qty), max_qty: row?.max_qty == null ? '' : String(row.max_qty) });
  const [err, setErr] = useState('');
  const itemOpts = useMemo(() => items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: `${i.name} · ${i.unit}` })), [items]);
  const num = (s: string) => (s.trim() === '' ? null : Number(s.replace(',', '.')));
  async function save() {
    try { await put('/wms/fixed-bins', { warehouse_id: wh, item_id: f.item_id, bin_id: f.bin_id, min_qty: num(f.min_qty), max_qty: num(f.max_qty) }); toast('Đã lưu.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Ô cố định ${row.item_code}` : 'Thêm ô cố định'} onClose={onClose} width={600}
      footer={<>{err ? <div className="form-error grow" data-testid="wms-fixed-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="wms-fixed-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Mặt hàng<i className="req">*</i></span><Combo value={f.item_id ? String(f.item_id) : null} options={itemOpts} onChange={(v) => setF({ ...f, item_id: v ? Number(v) : null })} id="wms-fixed-item" /></label>
        <label className="fld"><span>Vị trí<i className="req">*</i></span><Combo value={f.bin_id ? String(f.bin_id) : null} options={(bins ?? []).filter((b) => b.is_active).map((b) => ({ value: String(b.id), code: b.code, label: b.name ?? '' }))}
          onChange={(v) => setF({ ...f, bin_id: v ? Number(v) : null })} id="wms-fixed-bin" /></label>
        <label className="fld"><span>Tối thiểu</span><input className="inp num" inputMode="decimal" value={f.min_qty} onChange={(e) => setF({ ...f, min_qty: e.target.value })} /></label>
        <label className="fld"><span>Tối đa</span><input className="inp num" inputMode="decimal" value={f.max_qty} onChange={(e) => setF({ ...f, max_qty: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}

function TokenDialog({ device, token, onClose }: { device: string; token: string; onClose: () => void }) {
  const link = `${window.location.origin}/#/kho?t=${encodeURIComponent(token)}`;
  return (
    <Dialog title={`Mã máy ${device}`} onClose={onClose} width={560} footer={<button className="btn btn-primary" onClick={onClose}>Đã ghi lại</button>}>
      <p>Mã chỉ hiện <b>một lần</b>. Trên điện thoại / máy quét của kho, mở đường dẫn dưới đây (hoặc mở <code>/#/kho</code> rồi nhập mã). Mất mã thì bấm Cấp lại mã, mã cũ hết hiệu lực.</p>
      <div className="form-grid">
        <label className="fld span3"><span>Mã máy</span><input className="inp" readOnly value={token} onFocus={(e) => e.target.select()} data-testid="wms-token" /></label>
        <label className="fld span3"><span>Đường dẫn gắn máy</span><input className="inp" readOnly value={link} onFocus={(e) => e.target.select()} /></label>
      </div>
      <button className="btn btn-sm" onClick={() => void navigator.clipboard?.writeText(link).then(() => toast('Đã chép.'))}>Chép đường dẫn</button>
    </Dialog>
  );
}

function DevicesTab() {
  const [rows, load] = useLoad<Device[]>('/wms/devices');
  const [sel, setSel] = useState<Device | null>(null);
  const [editing, setEditing] = useState<Device | 'new' | null>(null);
  const [token, setToken] = useState<{ device: string; token: string } | null>(null);
  const admin = can('sys.admin');
  const cols = useMemo<Column<Device>[]>(() => [
    { key: 'code', title: 'Mã máy', width: 90 }, { key: 'name', title: 'Tên máy', width: 200 }, { key: 'warehouse_code', title: 'Kho', width: 80 }, { key: 'worker_name', title: 'Đang đăng nhập', width: 160 },
    { key: 'token_hint', title: 'Mã bắt đầu bằng', width: 120 }, { key: 'last_seen', title: 'Liên lạc lần cuối', width: 140, value: (r) => (r.last_seen ? fmtDateTime(r.last_seen) : '') },
    { key: 'is_active', title: 'Đang dùng', width: 80, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá máy ${sel.code}?`, { danger: true }))) return;
    try { await del(`/wms/devices/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function reissue() {
    if (!sel || !(await confirmDialog(`Cấp mã mới cho máy ${sel.code}? Máy đang gắn mã cũ phải gắn lại.`))) return;
    try { const r = await post<{ token: string }>(`/wms/devices/${sel.id}/token`); setToken({ device: sel.code, token: r.token }); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!admin} onClick={() => setEditing('new')} data-testid="wms-dev-new"><Plus size={14} /> Thêm máy</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => void reissue()}><KeyRound size={14} /> Cấp lại mã</button>
      </div>
      <div className="muted small pad">Mỗi điện thoại / máy quét Android là một máy, gắn với một kho. Máy dùng trình duyệt mở /#/kho; máy có đầu quét gõ mã như bàn phím, điện thoại quét bằng camera. Chỉ quản trị khai máy và cấp mã.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => admin && setEditing(r)}
        storageKey="inventory/wms-setup/devices" exportName="May cam tay" emptyText="Chưa có máy" />
      {editing && <DeviceDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)}
        onDone={(t, code) => { setEditing(null); setSel(null); void load(); if (t) setToken({ device: code, token: t }); }} />}
      {token && <TokenDialog device={token.device} token={token.token} onClose={() => setToken(null)} />}
    </>
  );
}

function DeviceDialog({ row, onClose, onDone }: { row: Device | null; onClose: () => void; onDone: (token: string | null, code: string) => void }) {
  const [whs] = useLoad<Wh[]>('/wms/warehouses');
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', warehouse_id: row?.warehouse_id ?? null as number | null, is_active: row?.is_active ?? true });
  const [err, setErr] = useState('');
  async function save() {
    try {
      const r = row ? await put<{ token: string | null }>(`/wms/devices/${row.id}`, f) : await post<{ token: string | null }>('/wms/devices', f);
      toast('Đã lưu máy.'); onDone(r?.token ?? null, f.code);
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Máy ${row.code}` : 'Thêm máy cầm tay'} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow" data-testid="wms-dev-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="wms-dev-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã máy<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="wms-dev-code" /></label>
        <label className="fld span2"><span>Tên máy<i className="req">*</i></span><input className="inp" value={f.name} maxLength={150} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="wms-dev-name" /></label>
        <label className="fld span2"><span>Kho<i className="req">*</i></span><Combo value={f.warehouse_id ? String(f.warehouse_id) : null} options={(whs ?? []).map((w) => ({ value: String(w.id), code: w.code, label: w.name + (w.wms ? '' : ' (chưa bật theo việc)') }))}
          onChange={(v) => setF({ ...f, warehouse_id: v ? Number(v) : null })} id="wms-dev-wh" /></label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
      {!row && <p className="muted small">Lưu xong hệ thống cấp mã máy, chỉ hiện một lần.</p>}
    </Dialog>
  );
}

function WorkersTab() {
  const [rows, load] = useLoad<Worker[]>('/wms/workers');
  const [sel, setSel] = useState<Worker | null>(null);
  const [editing, setEditing] = useState<Worker | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const cols = useMemo<Column<Worker>[]>(() => [
    { key: 'code', title: 'Mã nhân viên', width: 110 }, { key: 'name', title: 'Họ tên', width: 200 }, { key: 'team', title: 'Tổ', width: 120 }, { key: 'badge_no', title: 'Mã thẻ', width: 110 },
    { key: 'has_pin', title: 'Đã có PIN', width: 80, value: (r) => (r.has_pin ? '✓' : '') }, { key: 'locked', title: 'Đang khoá', width: 80, value: (r) => (r.locked ? 'khoá' : '') },
    { key: 'device_code', title: 'Đang ở máy', width: 100 }, { key: 'is_active', title: 'Đang làm', width: 80, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="wms-wk-new"><Plus size={14} /> Thêm nhân viên</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa, đặt lại PIN</button>
      </div>
      <div className="muted small pad">Danh sách dùng chung với công nhân ở Điều hành xưởng (một người một mã). Nhân viên kho đăng nhập máy cầm tay bằng mã nhân viên và PIN 4–6 số (hoặc quét thẻ nếu đơn vị chọn đăng nhập bằng thẻ). Sai PIN 5 lần thì khoá 5 phút.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="inventory/wms-setup/workers" exportName="Nhan vien kho" emptyText="Chưa có nhân viên" />
      {editing && <WorkerDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function WorkerDialog({ row, onClose, onDone }: { row: Worker | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', team: row?.team ?? 'Kho', pin: '', is_active: row?.is_active ?? true, badge_no: row?.badge_no ?? '', is_leader: row?.is_leader ?? false });
  const [err, setErr] = useState('');
  async function save() {
    const body = { ...f, team: f.team || null, pin: f.pin || null, badge_no: f.badge_no.trim() || null };
    try { if (row) await put(`/wms/workers/${row.id}`, body); else await post('/wms/workers', body); toast('Đã lưu nhân viên.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Nhân viên ${row.code}` : 'Thêm nhân viên kho'} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow" data-testid="wms-wk-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="wms-wk-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã nhân viên<i className="req">*</i></span><input className="inp" value={f.code} maxLength={50} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="wms-wk-code" /></label>
        <label className="fld span2"><span>Họ tên<i className="req">*</i></span><input className="inp" value={f.name} maxLength={150} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="wms-wk-name" /></label>
        <label className="fld"><span>Tổ</span><input className="inp" value={f.team} maxLength={100} onChange={(e) => setF({ ...f, team: e.target.value })} /></label>
        <label className="fld"><span>{row?.has_pin ? 'PIN mới (để trống giữ PIN cũ)' : 'PIN 4–6 số'}</span><input className="inp" type="password" inputMode="numeric" autoComplete="new-password" value={f.pin} maxLength={6}
          onChange={(e) => setF({ ...f, pin: e.target.value.replace(/\D/g, '') })} data-testid="wms-wk-pin" /></label>
        <label className="fld"><span>Mã thẻ</span><input className="inp" value={f.badge_no} maxLength={64} onChange={(e) => setF({ ...f, badge_no: e.target.value })} /></label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang làm</label>
      </div>
    </Dialog>
  );
}

function LabelsTab() {
  const items = useCatalog('items');
  const [picked, setPicked] = useState<number[]>([]);
  const [format, setFormat] = useState<'a4' | 'roll'>('a4');
  const itemOpts = useMemo(() => items.filter((i) => i.is_active && i.item_type !== 'service' && !picked.includes(i.id)).map((i) => ({ value: String(i.id), code: i.code, label: `${i.name}${i.barcode ? ` · ${i.barcode}` : ''}` })), [items, picked]);
  const print = () => openPdf(`/wms/labels.pdf?kind=item&ids=${picked.join(',')}&format=${format}`, 'NhanHang.pdf').catch((e) => toast(errorText(e), 'error'));
  return (
    <div className="pad" style={{ maxWidth: 760 }}>
      <p className="muted small">Nhãn mặt hàng: mã QR chứa mã vạch của mặt hàng (nếu đã khai) hoặc ITEM:mã hàng. Nhãn vị trí in ở thẻ Khu &amp; vị trí; nhãn lô in theo phiếu nhận ở màn Nhận hàng, việc kho (có mã GTIN thì in mã vạch GS1-128 gồm mã sản phẩm, hạn dùng, số lô).</p>
      <div className="form-grid">
        <label className="fld span2"><span>Thêm mặt hàng</span><Combo value={null} options={itemOpts} onChange={(v) => v && setPicked([...picked, Number(v)])} id="wms-label-item" /></label>
        <label className="fld"><span>Khổ</span><select className="inp" value={format} onChange={(e) => setFormat(e.target.value as 'a4' | 'roll')} data-testid="wms-label-format"><option value="a4">A4, 2 cột</option><option value="roll">Cuộn 100×50 mm</option></select></label>
      </div>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, margin: '8px 0' }}>{picked.map((id) => { const i = items.find((x) => x.id === id); return <button key={id} className="btn btn-sm" onClick={() => setPicked(picked.filter((x) => x !== id))}>{i?.code} ✕</button>; })}</div>
      <button className="btn btn-primary" disabled={!picked.length} onClick={() => void print()} data-testid="wms-label-print"><Printer size={14} /> In nhãn mặt hàng</button>
    </div>
  );
}

// ---------------------------------------------------------------- Việc kho

const WORK_TABS = [['receipts', 'Phiếu nhận hàng'], ['tasks', 'Việc cất hàng'], ['history', 'Đã cất / đã bỏ'], ['repl', 'Bổ sung ô soạn'], ['counts', 'Đếm trên máy']] as const;
type WorkTab = (typeof WORK_TABS)[number][0];

export function WmsWorkScreen() {
  const [tab, setTab] = useState<WorkTab>('receipts');
  if (!moduleOn('wms')) return <Empty text="Đơn vị chưa bật Quản lý kho theo việc. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  return (
    <div className="split">
      <div className="toolbar"><div className="seg" data-testid="wmsw-tabs">{WORK_TABS.map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)} data-testid={`wmsw-tab-${k}`}>{t}</button>)}</div></div>
      {tab === 'receipts' && <ReceiptsTab />}
      {tab === 'tasks' && <TasksTab />}
      {tab === 'history' && <HistoryTab />}
      {tab === 'repl' && <ReplTab />}
      {tab === 'counts' && <CountsTab />}
    </div>
  );
}

function ReceiptsTab() {
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 30); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, load] = useLoad<Receipt[]>('/wms/receipts', { from: from ?? '', to: to ?? '' });
  const [sel, setSel] = useState<Receipt | null>(null);
  const [detail, setDetail] = useState<Receipt | null>(null);
  const cols = useMemo<Column<Receipt>[]>(() => [
    { key: 'receipt_no', title: 'Số phiếu nhận', width: 110 }, { key: 'status', title: 'Trạng thái', width: 90, value: (r) => RSTATUS[r.status] }, { key: 'started_at', title: 'Bắt đầu', width: 130, value: (r) => fmtDateTime(r.started_at) },
    { key: 'warehouse_code', title: 'Kho', width: 70 }, { key: 'order_no', title: 'Đơn mua', width: 110 }, { key: 'partner_name', title: 'Nhà cung cấp', width: 200 }, { key: 'worker_name', title: 'Người nhận', width: 140 },
    { key: 'lines', title: 'Dòng quét', width: 70, type: 'number' }, { key: 'voucher_no', title: 'Chứng từ', width: 110 },
    { key: 'voucher_status', title: 'Ghi sổ', width: 80, value: (r) => (r.voucher_id ? (r.voucher_status === 'posted' ? '✓' : 'nháp') : '') },
    { key: 'post_error', title: 'Lý do chưa ghi sổ', width: 260 }, { key: 'putaway_open', title: 'Chờ cất', width: 80, type: 'number', decimals: 3 }, { key: 'waiting_qc', title: 'Chờ kiểm', width: 80, type: 'number', decimals: 3 },
  ], []);
  async function cancel() {
    if (!sel || !(await confirmDialog(`Huỷ phiếu nhận đang mở ${sel.receipt_no}? Các dòng đã quét bị bỏ.`, { danger: true }))) return;
    try { await post(`/wms/receipts/${sel.id}/cancel`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!sel} onClick={() => sel && setDetail(sel)} data-testid="wmsw-r-detail">Chi tiết</button>
        <button className="btn" disabled={!sel?.voucher_id} onClick={() => sel?.voucher_id && openTradeVoucher('MH', sel.voucher_id)} data-testid="wmsw-r-voucher">Mở chứng từ</button>
        <button className="btn" disabled={!sel?.lines} onClick={() => sel && void openPdf(`/wms/labels.pdf?kind=lot&receiptId=${sel.id}`, 'NhanLo.pdf').catch((e) => toast(errorText(e), 'error'))} data-testid="wmsw-r-labels"><Printer size={14} /> In nhãn lô</button>
        <button className="btn" disabled={!can('voucher.edit') || sel?.status !== 'open'} onClick={() => void cancel()}><X size={14} /> Huỷ phiếu đang mở</button>
      </div>
      <div className="muted small pad">Phiếu nhận lập trên máy cầm tay theo đơn mua. Bấm Xong trên máy thì hệ thống lập hoá đơn mua hàng (nhận hàng trước, hoá đơn về sau) ghi vào vị trí nhận hàng và ghi sổ ngay; đơn ngoại tệ, chứng từ cần duyệt hoặc lỗi khi ghi sổ thì để nháp — mở chứng từ, sửa rồi ghi sổ. Ghi sổ xong mới sinh việc cất.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => setDetail(r)}
        rowClass={(r) => (r.post_error ? 'row-warn' : undefined)} storageKey="inventory/wms-work/receipts" exportName="Phieu nhan hang" emptyText="Chưa có phiếu nhận" />
      {detail && <ReceiptDialog row={detail} onClose={() => setDetail(null)} />}
    </>
  );
}

function ReceiptDialog({ row, onClose }: { row: Receipt; onClose: () => void }) {
  const [d] = useLoad<{ lines: { id: number; item_code: string; item_name: string; unit: string; quantity: number; uom: string | null; uom_qty: number | null; lot_no: string | null; expiry_date: string | null; serials: string[] | null; scanned_at: string; worker_name: string | null }[];
    tasks: Task[] }>(`/wms/receipts/${row.id}`);
  return (
    <Dialog title={`Phiếu nhận ${row.receipt_no} · đơn ${row.order_no}`} onClose={onClose} width={900} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <h4>Dòng đã quét</h4>
      <table className="tbl" data-testid="wmsw-r-lines"><thead><tr><th>Mặt hàng</th><th className="num">Số lượng</th><th>Lô</th><th>Hạn dùng</th><th>Serial</th><th>Người quét</th><th>Lúc</th></tr></thead>
        <tbody>{d?.lines.map((l) => <tr key={l.id}><td>{l.item_code} {l.item_name}</td><td className="num">{qty(l.quantity)} {l.unit}{l.uom ? ` (${qty(l.uom_qty)} ${l.uom})` : ''}</td><td>{l.lot_no}</td>
          <td>{l.expiry_date?.slice(0, 10).split('-').reverse().join('/')}</td><td>{l.serials?.join(', ')}</td><td>{l.worker_name}</td><td>{fmtDateTime(l.scanned_at)}</td></tr>)}</tbody></table>
      <h4>Việc cất</h4>
      <table className="tbl"><thead><tr><th>Mặt hàng</th><th className="num">Số lượng</th><th>Trạng thái</th><th>Từ</th><th>Gợi ý</th><th>Đã cất vào</th><th>Người cất</th><th>Phiếu điều chuyển</th></tr></thead>
        <tbody>{d?.tasks.map((t) => <tr key={t.id}><td>{t.item_code}</td><td className="num">{qty(t.quantity)}</td><td>{TSTATUS[t.status]}{t.note ? ` · ${t.note}` : ''}</td><td>{t.from_bin_code}</td><td>{t.suggested_bin_code}</td><td>{t.bin_code}</td><td>{t.worker_name}</td><td>{t.move_no}</td></tr>)}</tbody></table>
    </Dialog>
  );
}

function TasksTab() {
  const [wh, setWh] = useState<number | null>(null);
  const [rows, load] = useLoad<Task[]>(wh ? '/wms/tasks' : null, wh ? { warehouseId: String(wh) } : undefined);
  const [workers] = useLoad<Worker[]>('/wms/workers');
  const [sel, setSel] = useState<Task | null>(null);
  const [assign, setAssign] = useState(false);
  const canEdit = can('voucher.edit');
  const cols = useMemo<Column<Task>[]>(() => [
    { key: 'status', title: 'Trạng thái', width: 90, value: (r) => TSTATUS[r.status] }, { key: 'item_code', title: 'Mã hàng', width: 100 }, { key: 'item_name', title: 'Tên hàng', width: 200 },
    { key: 'quantity', title: 'Số lượng', width: 90, type: 'number', decimals: 3 }, { key: 'unit', title: 'ĐVT', width: 60 }, { key: 'lots', title: 'Lô', width: 100 },
    { key: 'from_bin_code', title: 'Từ vị trí', width: 90 }, { key: 'suggested_bin_code', title: 'Gợi ý cất vào', width: 110 }, { key: 'assigned_worker_name', title: 'Giao cho', width: 140 },
    { key: 'receipt_no', title: 'Phiếu nhận', width: 100 }, { key: 'order_no', title: 'Đơn mua', width: 100 }, { key: 'partner_name', title: 'Nhà cung cấp', width: 180 },
  ], []);
  async function skip() {
    if (!sel) return;
    const note = window.prompt(`Bỏ việc cất ${sel.item_code} (hàng để lại ${sel.from_bin_code ?? 'vị trí nhận'}). Lý do:`);
    if (!note?.trim()) return;
    try { await post(`/wms/tasks/${sel.id}/skip`, { note }); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <WhPicker value={wh} onChange={setWh} onlyWms />
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || !sel} onClick={() => setAssign(true)} data-testid="wmsw-t-assign"><UserCheck size={14} /> Giao người</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'open'} onClick={() => void skip()} data-testid="wmsw-t-skip"><X size={14} /> Bỏ việc</button>
      </div>
      <div className="muted small pad">Việc cất sinh từ hàng đã nhập kho vào vị trí nhận hàng. Hàng phải kiểm chất lượng thì chờ kiểm xong, chỉ số đạt mới thành việc cất. Gợi ý tính theo thứ tự quy tắc của kho, lần lượt từng việc. Việc chưa giao ai thì máy nào trong kho cũng thấy.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!!wh && !rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
        storageKey="inventory/wms-work/tasks" exportName="Viec cat hang" emptyText="Không có việc cất" />
      {assign && sel && (
        <Dialog title={`Giao việc cất ${sel.item_code}`} onClose={() => setAssign(false)} width={420} footer={<button className="btn" onClick={() => setAssign(false)}>Đóng</button>}>
          <div className="form-grid"><label className="fld span3"><span>Nhân viên (để trống = ai cũng làm được)</span>
            <Combo value={sel.assigned_worker_id ? String(sel.assigned_worker_id) : null} allowClear options={(workers ?? []).filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name }))}
              onChange={(v) => void put(`/wms/tasks/${sel.id}/assign`, { worker_id: v ? Number(v) : null }).then(() => { setAssign(false); void load(); }, (e) => toast(errorText(e), 'error'))} id="wmsw-t-worker" /></label></div>
        </Dialog>
      )}
    </>
  );
}

function HistoryTab() {
  const [wh, setWh] = useState<number | null>(null);
  const [status, setStatus] = useState<'done' | 'cancelled'>('done');
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 7); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, load] = useLoad<Task[]>(wh ? '/wms/tasks' : null, wh ? { warehouseId: String(wh), status, from: from ?? '', to: to ?? '' } : undefined);
  const [sel, setSel] = useState<Task | null>(null);
  const cols = useMemo<Column<Task>[]>(() => [
    { key: 'done_at', title: 'Lúc', width: 130, value: (r) => (r.done_at ? fmtDateTime(r.done_at) : '') }, { key: 'item_code', title: 'Mã hàng', width: 100 }, { key: 'item_name', title: 'Tên hàng', width: 200 },
    { key: 'quantity', title: 'Số lượng', width: 90, type: 'number', decimals: 3 }, { key: 'from_bin_code', title: 'Từ', width: 80 }, { key: 'suggested_bin_code', title: 'Gợi ý', width: 80 },
    { key: 'bin_code', title: 'Đã cất vào', width: 90, cellClass: (r) => (r.bin_code && r.suggested_bin_code && r.bin_code !== r.suggested_bin_code ? 'cell-warn' : undefined) },
    { key: 'worker_name', title: 'Người cất', width: 140 }, { key: 'move_no', title: 'Phiếu điều chuyển', width: 120 }, { key: 'receipt_no', title: 'Phiếu nhận', width: 100 }, { key: 'note', title: 'Lý do bỏ', width: 200 },
  ], []);
  async function undo() {
    if (!sel || !(await confirmDialog(status === 'done' ? `Huỷ cất ${sel.item_code} vào ${sel.bin_code}? Phiếu điều chuyển vị trí ${sel.move_no ?? ''} bị xoá, việc mở lại.` : `Mở lại việc cất ${sel.item_code}?`, { danger: true }))) return;
    try { await post(`/wms/tasks/${sel.id}/undo`); setSel(null); void load(); toast('Đã mở lại việc.'); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <WhPicker value={wh} onChange={setWh} onlyWms />
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value as 'done' | 'cancelled')}><option value="done">Đã cất</option><option value="cancelled">Đã bỏ</option></select>
        <label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!can('voucher.edit') || !sel} onClick={() => void undo()} data-testid="wmsw-h-undo"><Undo2 size={14} /> {status === 'done' ? 'Huỷ cất' : 'Mở lại'}</button>
      </div>
      <div className="muted small pad">Mỗi lần xác nhận cất trên máy lập một phiếu điều chuyển vị trí (chỉ đổi vị trí, không hạch toán). Phiếu này không sửa, xoá ở màn Điều chuyển vị trí; cất nhầm thì Huỷ cất ở đây rồi cất lại. Ô đỏ: cất khác vị trí gợi ý.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!!wh && !rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
        storageKey="inventory/wms-work/history" exportName="Lich su cat hang" emptyText="Không có" />
    </>
  );
}

// ---------------------------------------------------------------- Bổ sung ô soạn (309)

type Repl = { id: number; status: string; reason: 'min' | 'short'; item_code: string; item_name: string; unit: string; quantity: number; from_bin_code: string; to_bin_code: string; bin_code: string | null;
  lot_no: string | null; assigned_worker_id: number | null; assigned_worker_name: string | null; worker_name: string | null; created_at: string; done_at: string | null; note: string | null; move_no: string | null };
type FixedStatus = { id: number; item_code: string; item_name: string; unit: string; bin_code: string; min_qty: number | null; max_qty: number | null; stock: number; picking: number; incoming: number;
  projected: number; storage: number; below_min: boolean };
const PSTAT: Record<string, string> = { open: 'Chờ chuyển', done: 'Đã chuyển', short: 'Báo thiếu', cancelled: 'Đã bỏ' };

function ReplTab() {
  const [wh, setWh] = useState<number | null>(null);
  const [view, setView] = useState<'tasks' | 'fixed'>('tasks');
  const [status, setStatus] = useState('open');
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 7); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, load] = useLoad<Repl[]>(wh && view === 'tasks' ? '/wms/replenishments' : null, wh ? { warehouseId: String(wh), status, from: from ?? '', to: to ?? '' } : undefined);
  const [fixed, loadFixed] = useLoad<FixedStatus[]>(wh && view === 'fixed' ? '/wms/fixed-status' : null, wh ? { warehouseId: String(wh) } : undefined);
  const [workers] = useLoad<Worker[]>('/wms/workers');
  const [sel, setSel] = useState<Repl | null>(null);
  const [assign, setAssign] = useState(false);
  const canEdit = can('voucher.edit');
  const cols = useMemo<Column<Repl>[]>(() => [
    { key: 'status', title: 'Trạng thái', width: 90, value: (r) => PSTAT[r.status] }, { key: 'reason', title: 'Lý do', width: 120, value: (r) => (r.reason === 'short' ? 'Soạn báo thiếu' : 'Dưới tối thiểu') },
    { key: 'item_code', title: 'Mã hàng', width: 100 }, { key: 'item_name', title: 'Tên hàng', width: 200 }, { key: 'quantity', title: 'Số lượng', width: 90, type: 'number', decimals: 3 }, { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'from_bin_code', title: 'Lấy ở', width: 80 }, { key: 'bin_code', title: 'Thực lấy', width: 80, cellClass: (r) => (r.bin_code && r.bin_code !== r.from_bin_code ? 'cell-warn' : undefined) },
    { key: 'to_bin_code', title: 'Bổ sung vào', width: 90 }, { key: 'lot_no', title: 'Lô', width: 90 }, { key: 'assigned_worker_name', title: 'Giao cho', width: 130 }, { key: 'worker_name', title: 'Người chuyển', width: 130 },
    { key: 'created_at', title: 'Lập lúc', width: 130, value: (r) => fmtDateTime(r.created_at) }, { key: 'done_at', title: 'Xong lúc', width: 130, value: (r) => (r.done_at ? fmtDateTime(r.done_at) : '') },
    { key: 'move_no', title: 'Phiếu điều chuyển', width: 120 }, { key: 'note', title: 'Ghi chú', width: 200 },
  ], []);
  const fcols = useMemo<Column<FixedStatus>[]>(() => [
    { key: 'bin_code', title: 'Ô cố định', width: 90 }, { key: 'item_code', title: 'Mã hàng', width: 100 }, { key: 'item_name', title: 'Tên hàng', width: 200 }, { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'min_qty', title: 'Tối thiểu', width: 90, type: 'number', decimals: 3 }, { key: 'max_qty', title: 'Tối đa', width: 90, type: 'number', decimals: 3 },
    { key: 'stock', title: 'Tồn ở ô', width: 90, type: 'number', decimals: 3 }, { key: 'picking', title: 'Chờ soạn', width: 90, type: 'number', decimals: 3 },
    { key: 'incoming', title: 'Đang bổ sung', width: 100, type: 'number', decimals: 3 }, { key: 'projected', title: 'Tồn dự kiến', width: 100, type: 'number', decimals: 3, cellClass: (r) => (r.below_min ? 'cell-warn' : undefined) },
    { key: 'storage', title: 'Khu cất trữ còn', width: 110, type: 'number', decimals: 3 },
  ], []);
  const refresh = () => (view === 'tasks' ? load() : loadFixed());
  async function run() {
    if (!wh) return;
    try { const r = await post<{ created: number; missing: string[] }>('/wms/replenishments/run', { warehouse_id: wh });
      toast(`Đã lập ${r.created} việc bổ sung.${r.missing.length ? ` Khu cất trữ hết hàng: ${r.missing.join(', ')}.` : ''}`, r.missing.length ? 'error' : undefined); void refresh(); }
    catch (e) { toast(errorText(e), 'error'); }
  }
  async function cancel() {
    if (!sel) return;
    const note = window.prompt(`Bỏ việc bổ sung ${sel.item_code} ${sel.from_bin_code} → ${sel.to_bin_code}. Lý do:`);
    if (note === null) return;
    try { await post(`/wms/replenishments/${sel.id}/cancel`, { note }); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function undo() {
    if (!sel || !(await confirmDialog(`Huỷ đã chuyển ${sel.item_code} vào ${sel.to_bin_code}? Phiếu điều chuyển vị trí ${sel.move_no ?? ''} bị xoá, hàng về ô ${sel.bin_code}, việc mở lại.`, { danger: true }))) return;
    try { await post(`/wms/replenishments/${sel.id}/undo`); setSel(null); void load(); toast('Đã mở lại việc bổ sung.'); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <WhPicker value={wh} onChange={setWh} onlyWms />
        <div className="seg">{([['tasks', 'Việc bổ sung'], ['fixed', 'Tình trạng ô cố định']] as const).map(([k, t]) => <button key={k} className={view === k ? 'on' : ''} onClick={() => { setView(k); setSel(null); }} data-testid={`wmsw-repl-${k}`}>{t}</button>)}</div>
        {view === 'tasks' && <select className="inp tb-select" value={status} onChange={(e) => { setStatus(e.target.value); setSel(null); }} data-testid="wmsw-repl-status">{Object.entries(PSTAT).map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select>}
        {view === 'tasks' && status !== 'open' && <><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label></>}
        <button className="btn" onClick={() => void refresh()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={!canEdit || !wh} onClick={() => void run()} data-testid="wmsw-repl-run"><RefreshCw size={14} /> Tính bổ sung</button>
        {view === 'tasks' && <>
          <button className="btn" disabled={!canEdit || sel?.status !== 'open'} onClick={() => setAssign(true)}><UserCheck size={14} /> Giao người</button>
          <button className="btn" disabled={!canEdit || sel?.status !== 'open'} onClick={() => void cancel()}><X size={14} /> Bỏ việc</button>
          <button className="btn" disabled={!canEdit || sel?.status !== 'done'} onClick={() => void undo()} data-testid="wmsw-repl-undo"><Undo2 size={14} /> Huỷ đã chuyển</button>
        </>}
      </div>
      <div className="muted small pad">Ô cố định có khai tối thiểu, tối đa (Thiết lập kho theo việc › Ô cố định): tồn dự kiến (tồn ở ô − chờ soạn + đang bổ sung) dưới tối thiểu thì phần mềm tự lập việc chuyển từ khu cất trữ lên tới tối đa — sau mỗi lần lấy ở ô, khi máy hoặc văn phòng xem danh sách. Soạn hàng báo thiếu ở ô cố định thì lập việc bổ sung ngay (gấp). Mỗi lần chuyển lập một phiếu điều chuyển vị trí (không hạch toán); chuyển nhầm thì Huỷ đã chuyển.</div>
      {view === 'tasks'
        ? <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!!wh && !rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
            rowClass={(r) => (r.reason === 'short' && r.status === 'open' ? 'row-warn' : undefined)} storageKey="inventory/wms-work/repl" exportName="Bo sung o soan" emptyText="Không có việc bổ sung" />
        : <DataGrid rows={fixed ?? []} columns={fcols} rowKey={(r) => r.id} loading={!!wh && !fixed} rowClass={(r) => (r.below_min ? 'row-warn' : undefined)}
            storageKey="inventory/wms-work/fixed" exportName="Tinh trang o co dinh" emptyText="Kho chưa khai ô cố định" />}
      {assign && sel && (
        <Dialog title={`Giao việc bổ sung ${sel.item_code}`} onClose={() => setAssign(false)} width={420} footer={<button className="btn" onClick={() => setAssign(false)}>Đóng</button>}>
          <div className="form-grid"><label className="fld span3"><span>Nhân viên (để trống = ai cũng làm được)</span>
            <Combo value={sel.assigned_worker_id ? String(sel.assigned_worker_id) : null} allowClear options={(workers ?? []).filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name }))}
              onChange={(v) => void put(`/wms/replenishments/${sel.id}/assign`, { worker_id: v ? Number(v) : null }).then(() => { setAssign(false); void load(); }, (e) => toast(errorText(e), 'error'))} id="wmsw-repl-worker" /></label></div>
        </Dialog>
      )}
    </>
  );
}

// ---------------------------------------------------------------- Đếm trên máy cầm tay (309)

type CountRow = { id: number; stocktake_no: string; stocktake_date: string; description: string | null; cycle: boolean; blind: boolean; status: string; bins: number; bins_done: number; lines: number; counted: number;
  unbinned_open: number; scans: number; last_scan: string | null };
type CountBinRow = { bin_id: number; bin_code: string; zone_kind: string | null; expected: boolean; done_at: string | null; done_by: string | null; scans: number };
type CountScanRow = { id: number; bin_code: string; item_code: string; item_name: string; unit: string; lot_no: string | null; serial_no: string | null; quantity: number; worker_name: string | null; device_code: string | null; scanned_at: string };

function CountsTab() {
  const [wh, setWh] = useState<number | null>(null);
  const [all, setAll] = useState(false);
  const [rows, load] = useLoad<CountRow[]>(wh ? '/wms/counts' : null, wh ? { warehouseId: String(wh), all: String(all) } : undefined);
  const [sel, setSel] = useState<CountRow | null>(null);
  const [detail, setDetail] = useState<CountRow | null>(null);
  const cols = useMemo<Column<CountRow>[]>(() => [
    { key: 'stocktake_no', title: 'Biên bản', width: 110 }, { key: 'stocktake_date', title: 'Ngày', width: 90, value: (r) => r.stocktake_date.slice(0, 10).split('-').reverse().join('/') },
    { key: 'cycle', title: 'Loại', width: 110, value: (r) => (r.cycle ? 'Đếm luân phiên' : 'Kiểm kê') }, { key: 'status', title: 'Trạng thái', width: 100, value: (r) => (r.status === 'draft' ? 'Đang kiểm' : 'Đã xử lý') },
    { key: 'description', title: 'Diễn giải', width: 220 }, { key: 'bins', title: 'Ô có hàng sổ sách', width: 110, type: 'number' }, { key: 'bins_done', title: 'Ô đã đếm xong', width: 100, type: 'number' },
    { key: 'counted', title: 'Dòng có số đếm', width: 110, type: 'number' }, { key: 'lines', title: 'Tổng dòng', width: 80, type: 'number' },
    { key: 'unbinned_open', title: 'Chưa xếp vị trí chưa đếm', width: 140, type: 'number', cellClass: (r) => (r.unbinned_open > 0 ? 'cell-warn' : undefined) },
    { key: 'scans', title: 'Lần quét', width: 80, type: 'number' }, { key: 'last_scan', title: 'Quét gần nhất', width: 130, value: (r) => (r.last_scan ? fmtDateTime(r.last_scan) : '') },
  ], []);
  return (
    <>
      <div className="toolbar">
        <WhPicker value={wh} onChange={setWh} onlyWms />
        <label className="tb-field"><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} /> Cả biên bản đã xử lý (90 ngày)</label>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!sel} onClick={() => sel && setDetail(sel)} data-testid="wmsw-count-detail">Chi tiết</button>
        <button className="btn" onClick={() => { window.location.hash = '#/inventory/stocktakes'; }}>Màn Kiểm kê kho</button>
      </div>
      <div className="muted small pad">Biên bản kiểm kê theo vị trí và đếm luân phiên theo vị trí đang kiểm của kho hiện trên máy cầm tay. Nhân viên quét vị trí, quét hàng (lô, serial), nhập số đếm; máy không hiện số sổ sách. Số thực tế của dòng = tổng các lần quét; Xong ô thì mặt hàng sổ sách có ở ô mà không quét thấy ghi 0. Xử lý chênh lệch ở màn Kiểm kê kho như hiện nay; dòng hàng chưa xếp vị trí nhập ở đó.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!!wh && !rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => setDetail(r)}
        storageKey="inventory/wms-work/counts" exportName="Dem tren may" emptyText="Không có biên bản kiểm kê theo vị trí" />
      {detail && <CountDialog row={detail} onClose={() => { setDetail(null); void load(); }} />}
    </>
  );
}

function CountDialog({ row, onClose }: { row: CountRow; onClose: () => void }) {
  const [d, load] = useLoad<{ bins: CountBinRow[]; scans: CountScanRow[] }>(`/wms/counts/${row.id}`);
  const [bin, setBin] = useState<number | null>(null);
  const editable = row.status === 'draft' && can('voucher.edit');
  async function recount(b: CountBinRow) {
    if (!(await confirmDialog(`Cho đếm lại ô ${b.bin_code}? Bỏ ${b.scans} lần quét và trạng thái đã đếm xong; dòng của ô để trống số thực tế.`, { danger: true }))) return;
    try { await post(`/wms/counts/${row.id}/bins/${b.bin_id}/recount`); toast(`Ô ${b.bin_code} đếm lại được trên máy.`); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const scans = (d?.scans ?? []).filter((x) => !bin || d?.bins.find((b) => b.bin_id === bin)?.bin_code === x.bin_code);
  return (
    <Dialog title={`Đếm trên máy — ${row.stocktake_no}`} onClose={onClose} width={1000} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <h4>Vị trí</h4>
      <table className="tbl" data-testid="wmsw-count-bins"><thead><tr><th>Vị trí</th><th>Khu</th><th>Có hàng sổ sách</th><th className="num">Lần quét</th><th>Đếm xong</th><th>Người đếm</th><th /></tr></thead>
        <tbody>{d?.bins.map((b) => <tr key={b.bin_id} style={{ cursor: 'pointer', background: bin === b.bin_id ? 'var(--primary-soft, #eef4ff)' : undefined }} onClick={() => setBin(bin === b.bin_id ? null : b.bin_id)}>
          <td>{b.bin_code}</td><td>{b.zone_kind ? ZK[b.zone_kind] : ''}</td><td>{b.expected ? '✓' : ''}</td><td className="num">{b.scans || ''}</td><td>{b.done_at ? fmtDateTime(b.done_at) : ''}</td><td>{b.done_by}</td>
          <td>{editable && (b.done_at || b.scans > 0) && <button className="btn btn-sm" onClick={(e) => { e.stopPropagation(); void recount(b); }} data-testid={`wmsw-recount-${b.bin_code}`}><Undo2 size={12} /> Đếm lại</button>}</td></tr>)}</tbody></table>
      <h4>Lần quét{bin ? ` ở ${d?.bins.find((b) => b.bin_id === bin)?.bin_code}` : ''}</h4>
      <table className="tbl" data-testid="wmsw-count-scans"><thead><tr><th>Lúc</th><th>Vị trí</th><th>Mặt hàng</th><th className="num">Số lượng</th><th>Lô</th><th>Serial</th><th>Người đếm</th><th>Máy</th></tr></thead>
        <tbody>{scans.map((x) => <tr key={x.id}><td>{fmtDateTime(x.scanned_at)}</td><td>{x.bin_code}</td><td>{x.item_code} {x.item_name}</td><td className="num">{qty(x.quantity)} {x.unit}</td><td>{x.lot_no}</td><td>{x.serial_no}</td>
          <td>{x.worker_name}</td><td>{x.device_code}</td></tr>)}</tbody></table>
    </Dialog>
  );
}
