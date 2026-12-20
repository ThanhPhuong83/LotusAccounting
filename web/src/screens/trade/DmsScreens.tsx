import { useEffect, useMemo, useState } from 'react';
import { Check, MapPin, Pencil, Plus, RefreshCw, Save, Trash2, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { AttachmentPanel, AttachmentsDialog, FileCountCell } from '../../components/Attachments';
import { del, errorText, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { CatalogScreen, type CatalogSpec } from '../CatalogScreen';
import { openVoucher } from '../cash/CashScreens';
import { useLoad } from '../inventory/WmsScreens';
import { OutletParDialog, ParLevelsTab } from './DmsParLevels';
import { PriceRequestsTab } from './DmsPriceRequests';

// ================================================================ Bán hàng hiện trường (310): thiết lập, điểm bán và duyệt đề xuất, lần ghé và tiền thu chờ nộp

type Settings = { checkin_radius_m: number; radius_block: boolean; photo_required: boolean; work_from: string; work_to: string; cash_account: string; warehouse_id: number | null;
  delivery_days: number; retention_days: number | null; price_request: boolean; price_tolerance: number; delivery_photo: boolean; can_manage: boolean };
type Area = { id: number; code: string; name: string; parent_id: number | null; parent_code: string | null; supervisor_user_id: number | null; supervisor_name: string | null;
  stat_code_id: number | null; stat_code: string | null; is_active: boolean; outlets: number; routes: number };
type DUser = { id: number; username: string; full_name: string | null };
type Route = { id: number; code: string; name: string; area_id: number | null; area_name: string | null; user_id: number | null; user_name: string | null; salesperson_id: number | null;
  salesperson_code: string | null; salesperson_name: string | null; warehouse_id: number | null; warehouse_code: string | null; is_active: boolean; outlets: number; weekdays: string | null };
type RouteOutlet = { partner_id: number; weekday: number; freq: string; seq: number; code?: string; name?: string };
type Outlet = { id: number; code: string; name: string; address: string | null; phone: string | null; contact_person: string | null; tax_code: string | null; outlet_type_id: number | null;
  outlet_type: string | null; channel_id: number | null; channel_code: string | null; area_id: number | null; area_name: string | null; lat: number | null; lng: number | null;
  opening_hours: string | null; status: string; schedule: string | null; last_visit: string | null; visits_30d: number; orders_30d: number; photos: number };
type Req = { id: number; kind: 'new' | 'coords'; status: string; created_at: string; user_name: string; partner_id: number | null; partner_code: string | null; name: string; owner_name: string | null;
  phone: string | null; address: string | null; tax_code: string | null; outlet_type_id: number | null; outlet_type: string | null; area_id: number | null; area_name: string | null;
  route_id: number | null; route_code: string | null; weekday: number | null; lat: number | null; lng: number | null; old_lat: number | null; old_lng: number | null; note: string | null;
  decision_note: string | null; decided_at: string | null; decided_by_name: string | null; photos: number; dups: string | null };
type Visit = { id: number; visit_date: string; user_id: number; user_name: string; route_code: string | null; partner_id: number; partner_code: string; partner_name: string; area_name: string | null;
  checkin_at: string; checkout_at: string | null; minutes: number | null; in_route: boolean; off_hours: boolean; off_site: boolean; distance_m: number | null; first_location: boolean;
  checkin_lat: number | null; checkin_lng: number | null; result: string | null; reason: string | null; note: string | null; order_id: number | null; order_no: string | null;
  order_source: 'SO' | 'NPP' | null; distributor_id: number | null; distributor_name: string | null;
  total_amount: number | null; order_status: string | null; order_hold: string | null; photos: number; stock_lines: number; collected: number; surveys: number; returns: number };
type Collection = { id: number; created_at: string; visit_date: string; user_id: number; user_name: string; partner_code: string; partner_name: string; amount: number; note: string | null;
  voucher_id: number | null; voucher_no: string | null; voucher_status: string | null; posting_date: string | null };
type StatCode = { id: number; code: string; name: string; is_active: boolean };
type Opt = { id: number; code: string; name: string; is_active?: boolean };

export const WEEKDAYS = ['', 'Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7', 'Chủ nhật'];
export const FREQS: [string, string][] = [['w', 'Hằng tuần'], ['odd', 'Tuần lẻ'], ['even', 'Tuần chẵn'], ['m1', 'Tuần 1 của tháng'], ['m2', 'Tuần 2 của tháng'], ['m3', 'Tuần 3 của tháng'], ['m4', 'Tuần 4 của tháng']];
const REQ_STATUS: Record<string, string> = { pending: 'Chờ duyệt', approved: 'Đã duyệt', rejected: 'Từ chối' };
const ORDER_STATUS: Record<string, string> = { draft: 'Nháp', open: 'Đang mở', done: 'Hoàn thành', cancelled: 'Đã huỷ' };
const RET_STATUS: Record<string, string> = { pending: 'Chờ xử lý', done: 'Đã lập phiếu', rejected: 'Từ chối' };
const mapUrl = (lat: number | null, lng: number | null) => (lat != null && lng != null ? `https://www.google.com/maps/search/?api=1&query=${lat},${lng}` : null);
const off = () => <Empty text="Đơn vị chưa bật Bán hàng hiện trường. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
const opt = (rows: Opt[] | null | undefined) => (rows ?? []).filter((r) => r.is_active !== false).map((r) => ({ value: String(r.id), code: r.code, label: r.name }));
const userOpts = (rows: DUser[] | null) => (rows ?? []).map((u) => ({ value: String(u.id), code: u.username, label: u.full_name ?? '' }));
const n2 = (v: string) => (v.trim() === '' ? null : Number(v.replace(',', '.')));

// ---------------------------------------------------------------- Thiết lập

const outletTypeCatalog: CatalogSpec = {
  key: 'dms-outlet-types', title: 'Loại điểm bán', endpoint: '/dms/outlet-types', editPerm: 'dms.manage', defaults: { is_active: true },
  columns: [{ key: 'code', title: 'Mã', width: 100 }, { key: 'name', title: 'Loại điểm bán', width: 260 }, { key: 'outlets', title: 'Số điểm bán', type: 'number', width: 100 }, { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 }],
  fields: [{ key: 'code', label: 'Mã', required: true }, { key: 'name', label: 'Loại điểm bán', required: true, span: 2 }, { key: 'is_active', label: 'Đang dùng', type: 'bool' }],
};
const REASON_KINDS: Record<string, string> = { no_order: 'Không đặt hàng khi ghé', delivery: 'Giao thiếu, khách không nhận' };
const reasonCatalog: CatalogSpec = {
  key: 'dms-reasons', title: 'Lý do', endpoint: '/dms/reasons', editPerm: 'dms.manage', defaults: { is_active: true, kind: 'no_order' },
  columns: [{ key: 'code', title: 'Mã', width: 100 }, { key: 'name', title: 'Lý do', width: 320 }, { key: 'kind', title: 'Dùng cho', width: 160, value: (r) => REASON_KINDS[String(r.kind)] ?? '' }, { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 }],
  fields: [{ key: 'code', label: 'Mã', required: true }, { key: 'name', label: 'Lý do', required: true, span: 2 },
    { key: 'kind', label: 'Dùng cho', type: 'select', required: true, options: async () => Object.entries(REASON_KINDS).map(([value, label]) => ({ value, label })) }, { key: 'is_active', label: 'Đang dùng', type: 'bool' }],
};

const criteriaCatalog: CatalogSpec = {
  key: 'dms-coach-criteria', title: 'Tiêu chí ghé cùng', endpoint: '/dms/coach-criteria', editPerm: 'dms.manage', defaults: { is_active: true, max_score: 10 },
  columns: [{ key: 'code', title: 'Mã', width: 100 }, { key: 'name', title: 'Tiêu chí', width: 320 }, { key: 'max_score', title: 'Điểm tối đa', type: 'number', width: 90 }, { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 }],
  fields: [{ key: 'code', label: 'Mã', required: true }, { key: 'name', label: 'Tiêu chí', required: true, span: 2 }, { key: 'max_score', label: 'Điểm tối đa (1–100)', type: 'int', required: true }, { key: 'is_active', label: 'Đang dùng', type: 'bool' }],
};

const SETUP_TABS = [['opts', 'Tuỳ chọn'], ['areas', 'Khu vực'], ['routes', 'Tuyến, lịch ghé'], ['types', 'Loại điểm bán'], ['reasons', 'Lý do'],
  ['coach', 'Tiêu chí ghé cùng'], ['focus', 'Hàng trọng điểm'], ['par', 'Tồn chuẩn']] as const;

export function DmsSetupScreen() {
  const [tab, setTab] = useState<(typeof SETUP_TABS)[number][0]>('opts');
  if (!moduleOn('dms')) return off();
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="dms-tabs">{SETUP_TABS.map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)} data-testid={`dms-tab-${k}`}>{t}</button>)}</div>
        <span className="grow" />
        <a className="btn" href="/#/ban" target="_blank" rel="noreferrer" title="Ứng dụng của nhân viên bán hàng: mở trên điện thoại, đăng nhập bằng tài khoản của nhân viên">Mở ứng dụng điện thoại</a>
      </div>
      {tab === 'opts' && <OptionsTab />}
      {tab === 'areas' && <AreasTab />}
      {tab === 'routes' && <RoutesTab />}
      {tab === 'types' && <CatalogScreen spec={outletTypeCatalog} />}
      {tab === 'reasons' && <CatalogScreen spec={reasonCatalog} />}
      {tab === 'coach' && <CatalogScreen spec={criteriaCatalog} />}
      {tab === 'focus' && <FocusItemsTab />}
      {tab === 'par' && <ParLevelsTab />}
    </div>
  );
}

function OptionsTab() {
  const [s, load] = useLoad<Settings>('/dms/settings');
  const [f, setF] = useState<Settings | null>(null);
  const accounts = useCatalog('accounts');
  const warehouses = useCatalog('warehouses');
  const [tolerance, setTolerance] = useState('0');
  useEffect(() => { setF(s); if (s) setTolerance(String(Number(s.price_tolerance)).replace('.', ',')); }, [s]);
  if (!f) return <div className="pad muted">Đang tải…</div>;
  const ro = !f.can_manage;
  const cashOpts = accounts.filter((a) => a.code.startsWith('111') && a.is_active).map((a) => ({ value: a.code, code: a.code, label: a.name }));
  const whOpts = warehouses.filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name }));
  async function save() {
    const tol = Number(String(tolerance).trim().replace(',', '.') || 0);
    if (!Number.isFinite(tol) || tol < 0 || tol > 100) { toast('Ngưỡng lệch giá từ 0 đến 100%.', 'error'); return; }
    try { await put('/dms/settings', { ...f, price_tolerance: tol }); toast('Đã lưu tuỳ chọn.'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <div className="pad" style={{ maxWidth: 860 }}>
      <h4>Vào điểm, vị trí</h4>
      <div className="form-grid">
        <label className="fld"><span>Khoảng cách cho phép (m)</span><input className="inp" inputMode="numeric" disabled={ro} value={f.checkin_radius_m} onChange={(e) => setF({ ...f, checkin_radius_m: Number(e.target.value.replace(/\D/g, '')) })} data-testid="dms-radius" /></label>
        <label className="fld-check span2"><input type="checkbox" disabled={ro} checked={f.radius_block} onChange={(e) => setF({ ...f, radius_block: e.target.checked })} data-testid="dms-block" /> Xa hơn thì không cho vào điểm (bỏ chọn: vẫn vào, ghi "xa điểm bán")</label>
        <label className="fld"><span>Giờ làm từ</span><input className="inp" type="time" disabled={ro} value={f.work_from} onChange={(e) => setF({ ...f, work_from: e.target.value })} data-testid="dms-from" /></label>
        <label className="fld"><span>Giờ làm đến</span><input className="inp" type="time" disabled={ro} value={f.work_to} onChange={(e) => setF({ ...f, work_to: e.target.value })} data-testid="dms-to" /></label>
        <label className="fld"><span>Giữ vị trí, ảnh lần ghé (ngày)</span><input className="inp" inputMode="numeric" disabled={ro} value={f.retention_days ?? ''} placeholder="trống = giữ mãi"
          onChange={(e) => setF({ ...f, retention_days: e.target.value === '' ? null : Number(e.target.value.replace(/\D/g, '')) })} data-testid="dms-retention" /></label>
        <label className="fld-check span3"><input type="checkbox" disabled={ro} checked={f.photo_required} onChange={(e) => setF({ ...f, photo_required: e.target.checked })} data-testid="dms-photo" /> Bắt buộc chụp ít nhất một ảnh mỗi lần ghé (trước khi ra điểm)</label>
      </div>
      <p className="muted small">Vị trí chỉ lấy khi nhân viên bấm vào điểm / ra điểm / cập nhật vị trí, và chỉ trong giờ làm — ngoài giờ làm điện thoại không gửi vị trí, máy chủ cũng bỏ nếu có. Quá số ngày giữ thì tác vụ nền xoá toạ độ và ảnh của lần ghé (toạ độ của chính điểm bán giữ lại). Báo cho nhân viên biết việc lấy vị trí khi giao tài khoản.</p>
      <h4>Đơn hàng, thu tiền</h4>
      <div className="form-grid">
        <label className="fld"><span>Kho xuất mặc định</span><Combo value={f.warehouse_id ? String(f.warehouse_id) : null} options={whOpts} allowClear disabled={ro} onChange={(v) => setF({ ...f, warehouse_id: v ? Number(v) : null })} id="dms-wh" /></label>
        <label className="fld"><span>Ngày giao sau ngày đặt</span><input className="inp" inputMode="numeric" disabled={ro} value={f.delivery_days} onChange={(e) => setF({ ...f, delivery_days: Number(e.target.value.replace(/\D/g, '')) })} /></label>
        <label className="fld"><span>TK tiền mặt của phiếu thu</span><Combo value={f.cash_account} options={cashOpts} disabled={ro} onChange={(v) => v && setF({ ...f, cash_account: v })} id="dms-cash" /></label>
        <label className="fld-check span2"><input type="checkbox" disabled={ro} checked={f.price_request} onChange={(e) => setF({ ...f, price_request: e.target.checked })} data-testid="dms-price-request" /> Cho nhân viên đề nghị giá khác giá quy định (kèm lý do)</label>
        <label className="fld"><span>Lệch giá không phải duyệt (%)</span><input className="inp" inputMode="decimal" disabled={ro || !f.price_request} value={tolerance} onChange={(e) => setTolerance(e.target.value)} data-testid="dms-tolerance" /></label>
      </div>
      <p className="muted small">Đơn đặt tại điểm bán: giá theo bảng giá của khách (không có thì giá chung, giá bán của mặt hàng), khuyến mại đang chạy tự áp. Giá đề nghị lệch quá ngưỡng (0% = mọi mức lệch) thì đơn để nháp chờ người phụ trách khu vực duyệt ở màn Ghé thăm, thẻ Giá đề nghị. Đơn qua kiểm tra hạn mức nợ và quy trình duyệt như đơn lập ở văn phòng: bị chặn thì lưu nháp kèm lý do. Kho của tuyến thay kho mặc định. Tiền thu lập phiếu thu nháp (Nợ TK tiền mặt / Có 131), thủ quỹ ghi sổ khi nhận tiền ở màn Ghé thăm, đơn hiện trường.</p>
      <h4>Giao hàng</h4>
      <div className="form-grid">
        <label className="fld-check span3"><input type="checkbox" disabled={ro} checked={f.delivery_photo} onChange={(e) => setF({ ...f, delivery_photo: e.target.checked })} data-testid="dms-delivery-photo" /> Bắt buộc chụp ít nhất một ảnh khi xác nhận giao hàng (biên nhận có chữ ký, hàng hỏng)</label>
      </div>
      <p className="muted small">Phân người giao, xem xác nhận ở màn Giao hàng điểm bán. Khách nhận thiếu thì người giao phải chọn lý do — khai ở thẻ Lý do, dùng cho Giao thiếu.</p>
      {!ro && <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-opts-save"><Save size={14} /> Lưu tuỳ chọn</button>}
    </div>
  );
}

function FocusItemsTab() {
  const [rows, load] = useLoad<{ id: number; code: string; name: string; unit: string }[]>('/dms/focus-items');
  const items = useCatalog('items');
  const [ids, setIds] = useState<number[]>([]);
  const [pick, setPick] = useState<string | null>(null);
  useEffect(() => { if (rows) setIds(rows.map((r) => r.id)); }, [rows]);
  const canEdit = can('dms.manage');
  const byId = useMemo(() => new Map(items.map((i) => [i.id, i])), [items]);
  async function save() {
    try { await put('/dms/focus-items', { item_ids: ids }); toast('Đã lưu hàng trọng điểm.'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <div className="pad" style={{ maxWidth: 760 }}>
      <p className="muted small">Mặt hàng trọng điểm (hàng mới, hàng chiến lược) dùng cho chỉ tiêu "điểm mua hàng trọng điểm" và báo cáo độ phủ từng mặt hàng ở màn Chỉ số bán hàng hiện trường.</p>
      {canEdit && <div className="toolbar">
        <div style={{ width: 360 }}><Combo value={pick} id="dms-focus-pick" options={items.filter((i) => i.is_active && !ids.includes(i.id)).map((i) => ({ value: String(i.id), code: i.code, label: i.name }))}
          onChange={(v) => { if (v) setIds([...ids, Number(v)]); setPick(null); }} /></div>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-focus-save"><Save size={14} /> Lưu</button>
      </div>}
      <table className="tbl" data-testid="dms-focus-list">
        <thead><tr><th>Mã hàng</th><th>Mặt hàng</th><th>ĐVT</th><th /></tr></thead>
        <tbody>{ids.map((id) => { const it = byId.get(id) ?? rows?.find((r) => r.id === id); return (
          <tr key={id}><td>{it?.code}</td><td>{it?.name}</td><td>{it?.unit}</td>
            <td>{canEdit && <button className="btn btn-sm" onClick={() => setIds(ids.filter((x) => x !== id))}><X size={12} /></button>}</td></tr>); })}</tbody>
      </table>
      {ids.length === 0 && <div className="muted small pad">Chưa có mặt hàng trọng điểm.</div>}
    </div>
  );
}

function AreasTab() {
  const [rows, load] = useLoad<Area[]>('/dms/areas');
  const [sel, setSel] = useState<Area | null>(null);
  const [editing, setEditing] = useState<Area | 'new' | null>(null);
  const canEdit = can('dms.manage');
  const cols = useMemo<Column<Area>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Khu vực', width: 220 }, { key: 'parent_code', title: 'Thuộc khu vực', width: 110 },
    { key: 'supervisor_name', title: 'Người phụ trách', width: 180 }, { key: 'stat_code', title: 'Mã thống kê', width: 110 },
    { key: 'outlets', title: 'Điểm bán', type: 'number', width: 80 }, { key: 'routes', title: 'Tuyến', type: 'number', width: 70 }, { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 80 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá khu vực ${sel.code}?`, { danger: true }))) return;
    try { await del(`/dms/areas/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="dms-area-new"><Plus size={14} /> Thêm</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
      </div>
      <div className="muted small pad">Khu vực theo cây (miền › tỉnh › quận…). Người phụ trách khu vực xem lần ghé, duyệt điểm bán mới / đổi vị trí của khu vực mình và các khu vực con (cần quyền xem bán hàng hiện trường). Mã thống kê của khu vực ghi lên dòng đơn đặt tại điểm bán (điểm bán không gắn kênh).</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="sales/dms-setup/areas" exportName="Khu vuc ban hang" emptyText="Chưa có khu vực" />
      {editing && <AreaDialog row={editing === 'new' ? null : editing} areas={rows ?? []} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function AreaDialog({ row, areas, onClose, onDone }: { row: Area | null; areas: Area[]; onClose: () => void; onDone: () => void }) {
  const [users] = useLoad<DUser[]>('/dms/users');
  const [codes] = useLoad<StatCode[]>('/stat-codes');
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', parent_id: row?.parent_id ?? null as number | null, supervisor_user_id: row?.supervisor_user_id ?? null as number | null,
    stat_code_id: row?.stat_code_id ?? null as number | null, is_active: row?.is_active ?? true });
  const [err, setErr] = useState('');
  async function save() {
    try { if (row) await put(`/dms/areas/${row.id}`, f); else await post('/dms/areas', f); toast('Đã lưu khu vực.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Khu vực ${row.code}` : 'Thêm khu vực'} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-area-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="dms-area-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="dms-area-code" /></label>
        <label className="fld span2"><span>Tên khu vực<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="dms-area-name" /></label>
        <label className="fld"><span>Thuộc khu vực</span><Combo value={f.parent_id ? String(f.parent_id) : null} options={areas.filter((a) => a.id !== row?.id).map((a) => ({ value: String(a.id), code: a.code, label: a.name }))} allowClear onChange={(v) => setF({ ...f, parent_id: v ? Number(v) : null })} id="dms-area-parent" /></label>
        <label className="fld span2"><span>Người phụ trách</span><Combo value={f.supervisor_user_id ? String(f.supervisor_user_id) : null} options={userOpts(users)} allowClear onChange={(v) => setF({ ...f, supervisor_user_id: v ? Number(v) : null })} id="dms-area-sup" /></label>
        <label className="fld"><span>Mã thống kê</span><Combo value={f.stat_code_id ? String(f.stat_code_id) : null} options={opt(codes)} allowClear onChange={(v) => setF({ ...f, stat_code_id: v ? Number(v) : null })} id="dms-area-stat" /></label>
        <label className="fld-check span2"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
    </Dialog>
  );
}

function RoutesTab() {
  const [rows, load] = useLoad<Route[]>('/dms/routes');
  const [sel, setSel] = useState<Route | null>(null);
  const [editing, setEditing] = useState<Route | 'new' | null>(null);
  const canEdit = can('dms.manage');
  const cols = useMemo<Column<Route>[]>(() => [
    { key: 'code', title: 'Mã tuyến', width: 90 }, { key: 'name', title: 'Tên tuyến', width: 200 }, { key: 'area_name', title: 'Khu vực', width: 140 },
    { key: 'user_name', title: 'Nhân viên (tài khoản)', width: 170 }, { key: 'salesperson_name', title: 'NV bán hàng trên đơn', width: 170 }, { key: 'warehouse_code', title: 'Kho', width: 70 },
    { key: 'outlets', title: 'Điểm bán', type: 'number', width: 80 },
    { key: 'weekdays', title: 'Ngày ghé', width: 200, value: (r) => (r.weekdays ?? '').split(',').filter(Boolean).map((d) => WEEKDAYS[Number(d)]).join(', ') },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 80 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá tuyến ${sel.code}?`, { danger: true }))) return;
    try { await del(`/dms/routes/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="dms-route-new"><Plus size={14} /> Thêm tuyến</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEditing(sel)} data-testid="dms-route-edit"><Pencil size={14} /> {canEdit ? 'Sửa' : 'Xem'}</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
      </div>
      <div className="muted small pad">Mỗi tuyến giao cho một tài khoản nhân viên (đăng nhập ứng dụng điện thoại /ban); lịch ghé từng điểm theo thứ trong tuần, tần suất và thứ tự đi. Đổi nhân viên thì lần ghé, đơn cũ giữ nguyên người làm, lịch sử đổi người lưu ở tuyến.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => setEditing(r)}
        storageKey="sales/dms-setup/routes" exportName="Tuyen ban hang" emptyText="Chưa có tuyến" />
      {editing && <RouteDialog row={editing === 'new' ? null : editing} readOnly={!canEdit} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function RouteDialog({ row, readOnly, onClose, onDone }: { row: Route | null; readOnly: boolean; onClose: () => void; onDone: () => void }) {
  const [areas] = useLoad<Area[]>('/dms/areas');
  const [users] = useLoad<DUser[]>('/dms/users');
  const [outlets] = useLoad<Outlet[]>('/dms/outlets');
  const [detail] = useLoad<{ outlets: RouteOutlet[]; history: { changed_at: string; user_name: string | null; salesperson_name: string | null; changed_by: string | null }[] }>(row ? `/dms/routes/${row.id}` : null);
  const partners = useCatalog('partners');
  const warehouses = useCatalog('warehouses');
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', area_id: row?.area_id ?? null as number | null, user_id: row?.user_id ?? null as number | null,
    salesperson_id: row?.salesperson_id ?? null as number | null, warehouse_id: row?.warehouse_id ?? null as number | null, is_active: row?.is_active ?? true });
  const [lines, setLines] = useState<RouteOutlet[]>([]);
  const [day, setDay] = useState(0);
  const [err, setErr] = useState('');
  useEffect(() => { if (detail) setLines(detail.outlets); }, [detail]);
  const outletOpts = useMemo(() => (outlets ?? []).filter((o) => o.status === 'active').map((o) => ({ value: String(o.id), code: o.code, label: `${o.name}${o.address ? ` · ${o.address}` : ''}` })), [outlets]);
  const name = (id: number) => outlets?.find((o) => o.id === id);
  const shown = lines.map((l, i) => ({ ...l, i })).filter((l) => !day || l.weekday === day).sort((a, b) => a.weekday - b.weekday || a.seq - b.seq);
  const set = (i: number, p: Partial<RouteOutlet>) => setLines(lines.map((l, k) => (k === i ? { ...l, ...p } : l)));
  const add = () => { const wd = day || 1; setLines([...lines, { partner_id: 0, weekday: wd, freq: 'w', seq: Math.max(0, ...lines.filter((l) => l.weekday === wd).map((l) => l.seq)) + 1 }]); };
  async function save() {
    const body = { ...f, outlets: lines.filter((l) => l.partner_id > 0).map(({ partner_id, weekday, freq, seq }) => ({ partner_id, weekday, freq, seq })) };
    try { if (row) await put(`/dms/routes/${row.id}`, body); else await post('/dms/routes', body); toast('Đã lưu tuyến.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Tuyến ${row.code}` : 'Thêm tuyến'} onClose={onClose} width={980}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-route-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {!readOnly && <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-route-save">Lưu</button>}</>}>
      <fieldset disabled={readOnly} style={{ border: 0, padding: 0, margin: 0 }}>
        <div className="form-grid">
          <label className="fld"><span>Mã tuyến<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="dms-route-code" /></label>
          <label className="fld span2"><span>Tên tuyến<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="dms-route-name" /></label>
          <label className="fld"><span>Khu vực</span><Combo value={f.area_id ? String(f.area_id) : null} options={opt(areas)} allowClear onChange={(v) => setF({ ...f, area_id: v ? Number(v) : null })} id="dms-route-area" /></label>
          <label className="fld"><span>Nhân viên (tài khoản)</span><Combo value={f.user_id ? String(f.user_id) : null} options={userOpts(users)} allowClear onChange={(v) => setF({ ...f, user_id: v ? Number(v) : null })} id="dms-route-user" /></label>
          <label className="fld"><span>NV bán hàng ghi trên đơn</span><Combo value={f.salesperson_id ? String(f.salesperson_id) : null} allowClear
            options={partners.filter((p) => p.is_employee && p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name }))} onChange={(v) => setF({ ...f, salesperson_id: v ? Number(v) : null })} id="dms-route-sp" /></label>
          <label className="fld"><span>Kho xuất</span><Combo value={f.warehouse_id ? String(f.warehouse_id) : null} options={warehouses.filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name }))} allowClear onChange={(v) => setF({ ...f, warehouse_id: v ? Number(v) : null })} id="dms-route-wh" /></label>
          <label className="fld-check span2"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
        </div>
        <div className="toolbar" style={{ marginTop: 8 }}>
          <b>Lịch ghé</b>
          <div className="seg">{WEEKDAYS.map((w, i) => <button key={i} type="button" className={day === i ? 'on' : ''} onClick={() => setDay(i)}>{i === 0 ? 'Tất cả' : w} {i > 0 ? `(${lines.filter((l) => l.weekday === i).length})` : ''}</button>)}</div>
          <button type="button" className="btn" onClick={add} data-testid="dms-route-add"><Plus size={14} /> Thêm điểm</button>
        </div>
        <div style={{ maxHeight: 340, overflow: 'auto' }}>
          <table className="tbl" data-testid="dms-route-lines">
            <thead><tr><th style={{ width: 340 }}>Điểm bán</th><th>Thứ</th><th>Tần suất</th><th style={{ width: 70 }}>Thứ tự</th><th>Vị trí</th><th /></tr></thead>
            <tbody>{shown.map((l) => (
              <tr key={l.i}>
                <td><Combo value={l.partner_id ? String(l.partner_id) : null} options={outletOpts} onChange={(v) => set(l.i, { partner_id: v ? Number(v) : 0 })} id={`dms-rl-p-${l.i}`} /></td>
                <td><select className="inp" value={l.weekday} onChange={(e) => set(l.i, { weekday: Number(e.target.value) })}>{WEEKDAYS.map((w, i) => i > 0 && <option key={i} value={i}>{w}</option>)}</select></td>
                <td><select className="inp" value={l.freq} onChange={(e) => set(l.i, { freq: e.target.value })}>{FREQS.map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></td>
                <td><input className="inp" inputMode="numeric" value={l.seq} onChange={(e) => set(l.i, { seq: Number(e.target.value.replace(/\D/g, '')) })} /></td>
                <td className="small">{name(l.partner_id)?.lat != null ? '✓' : <span className="muted">chưa có</span>}</td>
                <td><button type="button" className="btn btn-sm" onClick={() => setLines(lines.filter((_, k) => k !== l.i))}><X size={12} /></button></td>
              </tr>))}</tbody>
          </table>
          {shown.length === 0 && <div className="muted small pad">Chưa có điểm nào{day ? ` ngày ${WEEKDAYS[day]}` : ''}. Điểm bán thêm ở màn Điểm bán (từ khách hàng) hoặc duyệt đề xuất của nhân viên.</div>}
        </div>
      </fieldset>
      <p className="muted small">Tuần lẻ / chẵn theo số tuần trong năm (tuần bắt đầu thứ Hai); tuần n của tháng = lần thứ n của thứ đó trong tháng (lần thứ 5 không ghé theo lịch tháng). Một điểm có thể ghé nhiều thứ trong tuần.</p>
      {detail && detail.history.length > 0 && <div className="small"><b>Lịch sử giao tuyến:</b> {detail.history.map((h, i) => <div key={i}>{fmtDateTime(h.changed_at)} — {h.user_name ?? '(không ai)'}{h.salesperson_name ? ` / ${h.salesperson_name}` : ''} (bởi {h.changed_by})</div>)}</div>}
    </Dialog>
  );
}

// ---------------------------------------------------------------- Điểm bán, duyệt đề xuất

export function DmsOutletsScreen() {
  const [tab, setTab] = useState<'outlets' | 'requests'>('outlets');
  if (!moduleOn('dms')) return off();
  return (
    <div className="split">
      <div className="toolbar"><div className="seg">
        <button className={tab === 'outlets' ? 'on' : ''} onClick={() => setTab('outlets')} data-testid="dms-tab-outlets">Điểm bán</button>
        <button className={tab === 'requests' ? 'on' : ''} onClick={() => setTab('requests')} data-testid="dms-tab-requests">Đề xuất chờ duyệt</button>
      </div></div>
      {tab === 'outlets' ? <OutletsTab /> : <RequestsTab />}
    </div>
  );
}

function OutletsTab() {
  const [areas] = useLoad<Area[]>('/dms/areas');
  const [routes] = useLoad<Route[]>('/dms/routes');
  const [areaId, setAreaId] = useState<number | null>(null);
  const [routeId, setRouteId] = useState<number | null>(null);
  const [status, setStatus] = useState('active');
  const [rows, load] = useLoad<Outlet[]>('/dms/outlets', { ...(areaId ? { areaId: String(areaId) } : {}), ...(routeId ? { routeId: String(routeId) } : {}), ...(status ? { status } : {}) });
  const [sel, setSel] = useState<Outlet | null>(null);
  const [editing, setEditing] = useState<Outlet | 'new' | null>(null);
  const [parOf, setParOf] = useState<Outlet | null>(null);
  const [photosOf, setPhotosOf] = useState<Outlet | null>(null);
  const canEdit = can('dms.manage');
  const cols = useMemo<Column<Outlet>[]>(() => [
    { key: 'code', title: 'Mã KH', width: 90 }, { key: 'name', title: 'Điểm bán', width: 220 }, { key: 'address', title: 'Địa chỉ', width: 240 }, { key: 'phone', title: 'Điện thoại', width: 110 },
    { key: 'outlet_type', title: 'Loại', width: 110 }, { key: 'channel_code', title: 'Kênh', width: 80 }, { key: 'area_name', title: 'Khu vực', width: 130 },
    { key: 'schedule', title: 'Tuyến, ngày ghé', width: 170, value: (r) => (r.schedule ?? '').replace(/ T(\d|CN)/g, (_, d) => ` ${d === 'CN' ? 'CN' : `T${d}`}`) },
    { key: 'lat', title: 'Vị trí', width: 70, value: (r) => (r.lat != null ? '✓' : ''), render: (r) => { const u = mapUrl(r.lat, r.lng); return u ? <a href={u} target="_blank" rel="noreferrer"><MapPin size={14} /></a> : <span className="muted">—</span>; } },
    { key: 'photos', title: 'Ảnh mặt tiền', type: 'number', width: 90, render: (r) => <FileCountCell count={r.photos} onOpen={() => setPhotosOf(r)} /> },
    { key: 'last_visit', title: 'Ghé gần nhất', type: 'date', width: 100 }, { key: 'visits_30d', title: 'Lần ghé 30 ngày', type: 'number', width: 100 },
    { key: 'orders_30d', title: 'Đơn 30 ngày', type: 'money', width: 120 }, { key: 'status', title: 'Tình trạng', width: 90, value: (r) => (r.status === 'active' ? 'Đang bán' : 'Ngừng') },
  ], []);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Khu vực <div style={{ width: 180 }}><Combo value={areaId ? String(areaId) : null} options={opt(areas)} allowClear onChange={(v) => setAreaId(v ? Number(v) : null)} id="dms-o-area" /></div></label>
        <label className="tb-field">Tuyến <div style={{ width: 160 }}><Combo value={routeId ? String(routeId) : null} options={opt(routes)} allowClear onChange={(v) => setRouteId(v ? Number(v) : null)} id="dms-o-route" /></div></label>
        <select aria-label="Tình trạng điểm bán" className="inp" value={status} onChange={(e) => setStatus(e.target.value)} style={{ width: 120 }}><option value="active">Đang bán</option><option value="inactive">Ngừng</option><option value="">Tất cả</option></select>
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="dms-outlet-new"><Plus size={14} /> Thêm từ khách hàng</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)} data-testid="dms-outlet-edit"><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setParOf(sel)} data-testid="dms-outlet-par">Tồn chuẩn riêng</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="sales/dms-outlets/list" exportName="Diem ban" emptyText="Chưa có điểm bán" />
      {editing && <OutletDialog row={editing === 'new' ? null : editing} areas={areas ?? []} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
      {parOf && <OutletParDialog outlet={parOf} onClose={() => setParOf(null)} />}
      {photosOf && <AttachmentsDialog voucherId={photosOf.id} owner="dms_outlet" title={`${photosOf.code} · ${photosOf.name}`} onClose={() => setPhotosOf(null)} onChanged={() => void load()} />}
    </>
  );
}

function OutletDialog({ row, areas, onClose, onDone }: { row: Outlet | null; areas: Area[]; onClose: () => void; onDone: () => void }) {
  const [q, setQ] = useState('');
  const [customers] = useLoad<{ id: number; code: string; name: string; address: string | null }[]>(row ? null : '/dms/customers', q ? { q } : undefined);
  const [types] = useLoad<Opt[]>('/dms/outlet-types');
  const [codes] = useLoad<StatCode[]>('/stat-codes');
  const [pid, setPid] = useState<number | null>(row?.id ?? null);
  const [f, setF] = useState({ outlet_type_id: row?.outlet_type_id ?? null as number | null, channel_id: row?.channel_id ?? null as number | null, area_id: row?.area_id ?? null as number | null,
    lat: row?.lat == null ? '' : String(row.lat), lng: row?.lng == null ? '' : String(row.lng), opening_hours: row?.opening_hours ?? '', status: row?.status ?? 'active' });
  const [err, setErr] = useState('');
  const custOpts: ComboOption[] = (customers ?? []).map((c) => ({ value: String(c.id), code: c.code, label: `${c.name}${c.address ? ` · ${c.address}` : ''}` }));
  async function save() {
    if (!pid) { setErr('Chọn khách hàng.'); return; }
    try { await put(`/dms/outlets/${pid}`, { ...f, lat: n2(f.lat), lng: n2(f.lng), opening_hours: f.opening_hours.trim() || null }); toast('Đã lưu điểm bán.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Điểm bán ${row.code} · ${row.name}` : 'Thêm điểm bán từ khách hàng'} onClose={onClose} width={700}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-outlet-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="dms-outlet-save">Lưu</button></>}>
      <div className="form-grid">
        {!row && <>
          <label className="fld"><span>Tìm khách hàng</span><input className="inp" value={q} onChange={(e) => setQ(e.target.value)} placeholder="mã / tên" data-testid="dms-outlet-q" /></label>
          <label className="fld span2"><span>Khách hàng<i className="req">*</i></span><Combo value={pid ? String(pid) : null} options={custOpts} onChange={(v) => setPid(v ? Number(v) : null)} id="dms-outlet-cust" /></label>
        </>}
        <label className="fld"><span>Loại điểm bán</span><Combo value={f.outlet_type_id ? String(f.outlet_type_id) : null} options={opt(types)} allowClear onChange={(v) => setF({ ...f, outlet_type_id: v ? Number(v) : null })} id="dms-outlet-type" /></label>
        <label className="fld"><span>Kênh (mã thống kê)</span><Combo value={f.channel_id ? String(f.channel_id) : null} options={opt(codes)} allowClear onChange={(v) => setF({ ...f, channel_id: v ? Number(v) : null })} id="dms-outlet-channel" /></label>
        <label className="fld"><span>Khu vực</span><Combo value={f.area_id ? String(f.area_id) : null} options={opt(areas)} allowClear onChange={(v) => setF({ ...f, area_id: v ? Number(v) : null })} id="dms-outlet-area" /></label>
        <label className="fld"><span>Vĩ độ</span><input className="inp" value={f.lat} onChange={(e) => setF({ ...f, lat: e.target.value })} placeholder="21.028511" data-testid="dms-outlet-lat" /></label>
        <label className="fld"><span>Kinh độ</span><input className="inp" value={f.lng} onChange={(e) => setF({ ...f, lng: e.target.value })} placeholder="105.854167" data-testid="dms-outlet-lng" /></label>
        <label className="fld"><span>Tình trạng</span><select className="inp" value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}><option value="active">Đang bán</option><option value="inactive">Ngừng</option></select></label>
        <label className="fld span3"><span>Giờ mở cửa</span><input className="inp" value={f.opening_hours} maxLength={100} onChange={(e) => setF({ ...f, opening_hours: e.target.value })} placeholder="vd 6h–21h, nghỉ trưa 12h–13h30" /></label>
      </div>
      <p className="muted small">Toạ độ để trống thì lần ghé đầu tiên lấy vị trí của nhân viên làm toạ độ điểm bán. Sau đó nhân viên đề nghị cập nhật vị trí, người phụ trách khu vực duyệt. Kênh ghi lên dòng đơn đặt tại điểm (mã thống kê) để xem doanh số theo kênh.</p>
      {row && <><h4>Ảnh mặt tiền</h4><AttachmentPanel voucherId={row.id} owner="dms_outlet" title={false} /></>}
    </Dialog>
  );
}

function RequestsTab() {
  const [status, setStatus] = useState('pending');
  const [rows, load] = useLoad<Req[]>('/dms/requests', status ? { status } : undefined);
  const [sel, setSel] = useState<Req | null>(null);
  const [open, setOpen] = useState<Req | null>(null);
  const cols = useMemo<Column<Req>[]>(() => [
    { key: 'created_at', title: 'Gửi lúc', width: 130, value: (r) => fmtDateTime(r.created_at) }, { key: 'kind', title: 'Loại', width: 110, value: (r) => (r.kind === 'new' ? 'Điểm bán mới' : 'Đổi vị trí') },
    { key: 'name', title: 'Điểm bán', width: 200 }, { key: 'address', title: 'Địa chỉ', width: 200 }, { key: 'phone', title: 'Điện thoại', width: 110 },
    { key: 'area_name', title: 'Khu vực', width: 120 }, { key: 'route_code', title: 'Tuyến', width: 80 }, { key: 'user_name', title: 'Nhân viên', width: 150 },
    { key: 'photos', title: 'Ảnh', type: 'number', width: 50 }, { key: 'dups', title: 'Có thể trùng', width: 160, render: (r) => (r.dups ? <span className="text-warn">{r.dups}</span> : null) },
    { key: 'status', title: 'Tình trạng', width: 90, value: (r) => REQ_STATUS[r.status] ?? r.status }, { key: 'decision_note', title: 'Ghi chú duyệt', width: 180 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <select className="inp" value={status} onChange={(e) => setStatus(e.target.value)} style={{ width: 140 }} data-testid="dms-req-status"><option value="pending">Chờ duyệt</option><option value="approved">Đã duyệt</option><option value="rejected">Từ chối</option><option value="">Tất cả</option></select>
        <button className="btn btn-primary" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="dms-req-open"><Check size={14} /> Xem, duyệt</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <div className="muted small pad">Nhân viên đề xuất điểm bán mới / đổi vị trí điểm bán trên điện thoại. Người phụ trách khu vực (hoặc người thiết lập) duyệt: điểm mới thành khách hàng, điểm bán và thêm vào tuyến; đổi vị trí thì cập nhật toạ độ. Cột "Có thể trùng": khách hàng cùng số điện thoại / mã số thuế, hoặc điểm bán trong vòng 30 m.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey="sales/dms-outlets/requests" exportName="De xuat diem ban" emptyText="Không có đề xuất" />
      {open && <RequestDialog row={open} onClose={() => setOpen(null)} onDone={() => { setOpen(null); setSel(null); void load(); }} />}
    </>
  );
}

function RequestDialog({ row, onClose, onDone }: { row: Req; onClose: () => void; onDone: () => void }) {
  const [areas] = useLoad<Area[]>('/dms/areas');
  const [types] = useLoad<Opt[]>('/dms/outlet-types');
  const [routes] = useLoad<Route[]>('/dms/routes');
  const pending = row.status === 'pending';
  const [f, setF] = useState({ code: '', name: row.name, address: row.address ?? '', phone: row.phone ?? '', tax_code: row.tax_code ?? '', owner_name: row.owner_name ?? '',
    outlet_type_id: row.outlet_type_id, area_id: row.area_id, route_id: row.route_id, weekday: row.weekday, freq: 'w', note: '' });
  const [err, setErr] = useState('');
  async function approve() {
    try { await post(`/dms/requests/${row.id}/approve`, f); toast(row.kind === 'new' ? 'Đã duyệt — đã thêm khách hàng, điểm bán.' : 'Đã cập nhật vị trí điểm bán.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  async function reject() {
    try { await post(`/dms/requests/${row.id}/reject`, { note: f.note }); toast('Đã từ chối.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  const t = (k: keyof typeof f, label: string, span = '', max = 250) => (
    <label className={`fld ${span}`}><span>{label}</span><input className="inp" disabled={!pending} value={String(f[k] ?? '')} maxLength={max} onChange={(e) => setF({ ...f, [k]: e.target.value })} data-testid={`dms-req-${k}`} /></label>);
  const newUrl = mapUrl(row.lat, row.lng);
  const oldUrl = mapUrl(row.old_lat, row.old_lng);
  return (
    <Dialog title={`${row.kind === 'new' ? 'Điểm bán mới' : 'Đổi vị trí'} — ${row.name}`} onClose={onClose} width={820}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-req-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {pending && <><button className="btn btn-danger" onClick={() => void reject()} data-testid="dms-req-reject">Từ chối</button><button className="btn btn-primary" onClick={() => void approve()} data-testid="dms-req-approve">Duyệt</button></>}</>}>
      <div className="small">Gửi bởi <b>{row.user_name}</b> lúc {fmtDateTime(row.created_at)}{row.note ? ` — ${row.note}` : ''}{!pending && ` · ${REQ_STATUS[row.status]} bởi ${row.decided_by_name ?? ''} ${row.decided_at ? fmtDateTime(row.decided_at) : ''}${row.decision_note ? `: ${row.decision_note}` : ''}`}</div>
      {row.dups && <div className="notice warn" data-testid="dms-req-dups">Có thể trùng với: {row.dups} — kiểm tra trước khi duyệt.</div>}
      {row.kind === 'coords' ? (
        <p>Vị trí đang có: {oldUrl ? <a href={oldUrl} target="_blank" rel="noreferrer">{row.old_lat}, {row.old_lng}</a> : 'chưa có'} → vị trí đề nghị: {newUrl ? <a href={newUrl} target="_blank" rel="noreferrer">{row.lat}, {row.lng}</a> : ''}</p>
      ) : (
        <div className="form-grid">
          {pending && t('code', 'Mã khách hàng *', '', 30)}
          {t('name', 'Tên điểm bán', 'span2')}
          {t('owner_name', 'Chủ điểm bán', '', 150)}{t('phone', 'Điện thoại', '', 50)}{t('tax_code', 'Mã số thuế', '', 20)}
          {t('address', 'Địa chỉ', 'span3', 500)}
          <label className="fld"><span>Loại điểm bán</span><Combo value={f.outlet_type_id ? String(f.outlet_type_id) : null} options={opt(types)} allowClear disabled={!pending} onChange={(v) => setF({ ...f, outlet_type_id: v ? Number(v) : null })} id="dms-req-type" /></label>
          <label className="fld"><span>Khu vực</span><Combo value={f.area_id ? String(f.area_id) : null} options={opt(areas)} allowClear disabled={!pending} onChange={(v) => setF({ ...f, area_id: v ? Number(v) : null })} id="dms-req-area" /></label>
          <label className="fld"><span>Vị trí</span>{newUrl ? <a href={newUrl} target="_blank" rel="noreferrer">{row.lat}, {row.lng}</a> : <span className="muted">không có</span>}</label>
          <label className="fld"><span>Tuyến</span><Combo value={f.route_id ? String(f.route_id) : null} options={opt(routes)} allowClear disabled={!pending} onChange={(v) => setF({ ...f, route_id: v ? Number(v) : null })} id="dms-req-route" /></label>
          <label className="fld"><span>Ghé thứ</span><select className="inp" disabled={!pending} value={f.weekday ?? ''} onChange={(e) => setF({ ...f, weekday: e.target.value ? Number(e.target.value) : null })}><option value="">(không thêm vào tuyến)</option>{WEEKDAYS.map((w, i) => i > 0 && <option key={i} value={i}>{w}</option>)}</select></label>
          <label className="fld"><span>Tần suất</span><select className="inp" disabled={!pending} value={f.freq} onChange={(e) => setF({ ...f, freq: e.target.value })}>{FREQS.map(([k, x]) => <option key={k} value={k}>{x}</option>)}</select></label>
        </div>
      )}
      {pending && <label className="fld"><span>Ghi chú duyệt / lý do từ chối</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} data-testid="dms-req-note" /></label>}
      {row.kind === 'new' && row.status === 'approved' && row.partner_id
        ? <><div className="muted small">Ảnh gửi kèm đề xuất đã thành ảnh mặt tiền của điểm bán.</div><AttachmentPanel voucherId={row.partner_id} owner="dms_outlet" /></>
        : <AttachmentPanel voucherId={row.id} owner="dms_request" />}
    </Dialog>
  );
}

// ---------------------------------------------------------------- Ghé thăm, đơn hiện trường, tiền thu chờ nộp

export function DmsVisitsScreen() {
  const [tab, setTab] = useState<'visits' | 'prices' | 'cash' | 'returns'>(() => takeDrill<{ tab?: 'returns' }>('sales/dms-visits')?.tab ?? 'visits');
  if (!moduleOn('dms')) return off();
  return (
    <div className="split">
      <div className="toolbar"><div className="seg">
        <button className={tab === 'visits' ? 'on' : ''} onClick={() => setTab('visits')} data-testid="dms-tab-visits">Lần ghé</button>
        <button className={tab === 'prices' ? 'on' : ''} onClick={() => setTab('prices')} data-testid="dms-tab-prices">Giá đề nghị</button>
        <button className={tab === 'cash' ? 'on' : ''} onClick={() => setTab('cash')} data-testid="dms-tab-cash">Tiền thu chờ nộp</button>
        <button className={tab === 'returns' ? 'on' : ''} onClick={() => setTab('returns')} data-testid="dms-tab-returns">Đề nghị trả hàng</button>
      </div></div>
      {tab === 'visits' ? <VisitsTab /> : tab === 'prices' ? <PriceRequestsTab /> : tab === 'cash' ? <CashTab /> : <ReturnsTab />}
    </div>
  );
}

function VisitsTab() {
  const [from, setFrom] = useState(isoToday());
  const [to, setTo] = useState(isoToday());
  const [userId, setUserId] = useState<number | null>(null);
  const [routeId, setRouteId] = useState<number | null>(null);
  const [users] = useLoad<DUser[]>('/dms/users');
  const [routes] = useLoad<Route[]>('/dms/routes');
  const [rows, load] = useLoad<Visit[]>('/dms/visits', { from, to, ...(userId ? { userId: String(userId) } : {}), ...(routeId ? { routeId: String(routeId) } : {}) });
  const [sel, setSel] = useState<Visit | null>(null);
  const [open, setOpen] = useState<Visit | null>(null);
  const cols = useMemo<Column<Visit>[]>(() => [
    { key: 'visit_date', title: 'Ngày', type: 'date', width: 90 }, { key: 'user_name', title: 'Nhân viên', width: 140 }, { key: 'route_code', title: 'Tuyến', width: 70 },
    { key: 'partner_name', title: 'Điểm bán', width: 200 }, { key: 'area_name', title: 'Khu vực', width: 110 },
    { key: 'checkin_at', title: 'Vào', width: 60, value: (r) => fmtDateTime(r.checkin_at).slice(-5) }, { key: 'checkout_at', title: 'Ra', width: 60, value: (r) => (r.checkout_at ? fmtDateTime(r.checkout_at).slice(-5) : '') },
    { key: 'minutes', title: 'Phút', type: 'number', width: 55 },
    { key: 'flags', title: 'Ghi chú vị trí', width: 170, value: (r) => [r.in_route ? '' : 'ngoài lịch', r.off_site ? `xa ${fmtMoney(r.distance_m)} m` : '', r.first_location ? 'ghi vị trí lần đầu' : '',
      r.off_hours ? 'ngoài giờ làm' : '', r.checkin_lat == null && !r.off_hours ? 'không có vị trí' : ''].filter(Boolean).join(', '),
      cellClass: (r) => (r.off_site ? 'text-warn' : undefined) },
    { key: 'result', title: 'Kết quả', width: 160, value: (r) => (r.order_no ? `Đơn ${r.order_no}` : r.reason ?? (r.checkout_at ? '' : 'Đang ở điểm')) },
    { key: 'total_amount', title: 'Giá trị đơn', type: 'money', width: 110, total: true }, { key: 'order_status', title: 'Đơn', width: 80, value: (r) => (r.order_status ? ORDER_STATUS[r.order_status] ?? r.order_status : '') },
    { key: 'order_hold', title: 'Đơn chờ xử lý', width: 200 }, { key: 'collected', title: 'Thu tiền', type: 'money', width: 100, total: true },
    { key: 'photos', title: 'Ảnh', type: 'number', width: 50 }, { key: 'stock_lines', title: 'Hàng trên kệ', type: 'number', width: 80 },
    { key: 'surveys', title: 'Khảo sát', type: 'number', width: 64 }, { key: 'returns', title: 'Đề nghị trả', type: 'number', width: 76 },
  ], []);
  const sum = rows ? { visits: rows.length, orders: rows.filter((r) => r.order_id).length, amount: rows.reduce((s, r) => s + Number(r.total_amount ?? 0), 0), people: new Set(rows.map((r) => r.user_id)).size } : null;
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="dms-v-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="dms-v-to" /></label></span>
        <label className="tb-field">Nhân viên <div style={{ width: 170 }}><Combo value={userId ? String(userId) : null} options={userOpts(users)} allowClear onChange={(v) => setUserId(v ? Number(v) : null)} id="dms-v-user" /></div></label>
        <label className="tb-field">Tuyến <div style={{ width: 140 }}><Combo value={routeId ? String(routeId) : null} options={opt(routes)} allowClear onChange={(v) => setRouteId(v ? Number(v) : null)} id="dms-v-route" /></div></label>
        <button className="btn" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="dms-visit-open">Chi tiết</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      {sum && <div className="muted small pad" data-testid="dms-visit-sum">{sum.visits} lần ghé của {sum.people} nhân viên · {sum.orders} đơn · {fmtMoney(sum.amount)} đ</div>}
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey="sales/dms-visits/list" exportName="Lan ghe diem ban" emptyText="Không có lần ghé" />
      {open && <VisitDialog row={open} onClose={() => setOpen(null)} />}
    </>
  );
}

function VisitDialog({ row, onClose }: { row: Visit; onClose: () => void }) {
  const [d] = useLoad<{ stock: { code: string; name: string; unit: string; quantity: number; par_qty: number | null }[];
    order_lines: { code: string; name: string; unit: string; quantity: number; unit_price: number; amount: number; discount_amount: number; vat_amount: number; promotion: string | null }[];
    collections: { id: number; amount: number; note: string | null; voucher_id: number | null; voucher_no: string | null; status: string | null }[];
    surveys: { code: string; name: string; seq: number; text: string; kind: string; value_text: string | null; value_num: number | null; attachment_id: number | null }[];
    returns: { id: number; status: string; note: string | null; voucher_no: string | null; code: string; name: string; unit: string; quantity: number; lot_no: string | null; reason: string | null }[] }>(`/dms/visits/${row.id}`);
  const u = mapUrl(row.checkin_lat, row.checkin_lng);
  return (
    <Dialog title={`${row.partner_name} — ${fmtDate(row.visit_date)} · ${row.user_name}`} onClose={onClose} width={860} footer={<><span className="grow" /><button className="btn" onClick={onClose}>Đóng</button></>}>
      <div className="small">
        Vào {fmtDateTime(row.checkin_at)}{row.checkout_at ? ` · ra ${fmtDateTime(row.checkout_at)}` : ' · đang ở điểm'}{row.route_code ? ` · tuyến ${row.route_code}` : ''}{row.in_route ? '' : ' · ngoài lịch'}
        {u && <> · vị trí vào điểm <a href={u} target="_blank" rel="noreferrer">xem bản đồ</a></>}{row.off_site ? <b className="text-warn"> · cách điểm bán {fmtMoney(row.distance_m)} m</b> : ''}
        {row.reason ? ` · không đặt hàng: ${row.reason}` : ''}{row.note ? ` · ${row.note}` : ''}
      </div>
      {row.order_id && <div className="pad-v">Đơn <a href="#" onClick={(e) => { e.preventDefault(); if (row.order_source === 'NPP') drillTo('sales/dms-npp', { distributor: row.distributor_id }); else drillTo('sales/orders', { open: row.order_id }); }}
        data-testid="dms-visit-order">{row.order_no}</a> · {fmtMoney(row.total_amount)} · {ORDER_STATUS[row.order_status ?? ''] ?? ''}{row.order_source === 'NPP' ? ` · gửi nhà phân phối ${row.distributor_name ?? ''} giao` : ''}
        {row.order_hold && <div className="text-warn small">{row.order_hold}</div>}</div>}
      {d && d.order_lines.length > 0 && <table className="tbl small"><thead><tr><th>Mặt hàng</th><th>ĐVT</th><th className="num">SL</th><th className="num">Đơn giá</th><th className="num">Thành tiền</th><th className="num">Giảm</th><th>Khuyến mại</th></tr></thead>
        <tbody>{d.order_lines.map((l, i) => <tr key={i}><td>{l.code} · {l.name}</td><td>{l.unit}</td><td className="num">{fmtMoney(l.quantity, 3)}</td><td className="num">{fmtMoney(l.unit_price)}</td><td className="num">{fmtMoney(l.amount)}</td><td className="num">{fmtMoney(l.discount_amount)}</td><td>{l.promotion}</td></tr>)}</tbody></table>}
      {d && d.stock.length > 0 && <><h4>Hàng trên kệ</h4><table className="tbl small" data-testid="dms-visit-stock"><thead><tr><th>Mặt hàng</th><th>ĐVT</th><th className="num">Trên kệ</th><th className="num">Tồn chuẩn</th><th className="num">Thiếu</th></tr></thead>
        <tbody>{d.stock.map((s, i) => <tr key={i}><td>{s.code} · {s.name}</td><td>{s.unit}</td><td className="num">{fmtMoney(s.quantity, 3)}</td><td className="num">{s.par_qty == null ? '' : fmtMoney(s.par_qty, 3)}</td>
          <td className="num">{s.par_qty != null && s.par_qty > s.quantity ? fmtMoney(s.par_qty - s.quantity, 3) : ''}</td></tr>)}</tbody></table></>}
      {d && d.surveys.length > 0 && <><h4>Khảo sát</h4><table className="tbl small" data-testid="dms-visit-surveys"><tbody>{d.surveys.map((a, i) => (
        <tr key={i}><td>{a.code}</td><td>{a.seq}. {a.text}</td><td>{a.value_num != null ? fmtMoney(a.value_num, 3) : a.attachment_id ? 'ảnh (xem ảnh lần ghé bên dưới)' : a.value_text}</td></tr>))}</tbody></table></>}
      {d && d.returns.length > 0 && <><h4>Đề nghị trả hàng</h4><table className="tbl small" data-testid="dms-visit-returns"><tbody>{d.returns.map((r, i) => (
        <tr key={i}><td>{r.code} · {r.name}</td><td className="num">{fmtMoney(r.quantity, 3)} {r.unit}</td><td>{r.lot_no ? `lô ${r.lot_no}` : ''}</td><td>{r.reason}</td>
          <td>{RET_STATUS[r.status] ?? r.status}{r.voucher_no ? ` · ${r.voucher_no}` : ''}</td></tr>))}</tbody></table></>}
      {d && d.collections.length > 0 && <><h4>Tiền thu</h4>{d.collections.map((c) => <div key={c.id} className="small">{fmtMoney(c.amount)} — phiếu thu <a href="#" onClick={(e) => { e.preventDefault(); openVoucher('PT', c.voucher_id); }}>{c.voucher_no}</a> ({c.status === 'posted' ? 'đã ghi sổ' : 'chờ nộp'})</div>)}</>}
      <AttachmentPanel voucherId={row.id} owner="dms_visit" />
    </Dialog>
  );
}

function CashTab() {
  const [all, setAll] = useState(false);
  const [rows, load] = useLoad<Collection[]>('/dms/collections', all ? { all: 'true' } : undefined);
  const [sel, setSel] = useState<Collection | null>(null);
  const cols = useMemo<Column<Collection>[]>(() => [
    { key: 'created_at', title: 'Thu lúc', width: 130, value: (r) => fmtDateTime(r.created_at) }, { key: 'user_name', title: 'Nhân viên', width: 160 },
    { key: 'partner_name', title: 'Khách hàng', width: 220 }, { key: 'amount', title: 'Số tiền', type: 'money', width: 120, total: true },
    { key: 'voucher_no', title: 'Phiếu thu', width: 110 }, { key: 'voucher_status', title: 'Tình trạng', width: 100, value: (r) => (r.voucher_status === 'posted' ? 'Đã ghi sổ' : r.voucher_status === 'draft' ? 'Chờ nộp' : 'Đã xoá phiếu') },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ], []);
  const byUser = useMemo(() => { const m = new Map<string, number>(); (rows ?? []).filter((r) => r.voucher_status === 'draft').forEach((r) => m.set(r.user_name, (m.get(r.user_name) ?? 0) + Number(r.amount))); return [...m]; }, [rows]);
  async function confirm() {
    if (!sel || !(await confirmDialog(`Đã nhận ${fmtMoney(sel.amount)} đ của ${sel.user_name}? Ghi sổ phiếu thu ${sel.voucher_no}.`))) return;
    try { await post(`/dms/collections/${sel.id}/confirm`); toast('Đã ghi sổ phiếu thu.'); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <label className="fld-check"><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} /> Cả khoản đã ghi sổ (30 ngày)</label>
        <button className="btn btn-primary" disabled={!can('voucher.post') || !sel || sel.voucher_status !== 'draft'} onClick={() => void confirm()} data-testid="dms-cash-confirm"><Check size={14} /> Đã nhận tiền — ghi sổ phiếu thu</button>
        <button className="btn" disabled={!sel?.voucher_id} onClick={() => sel && openVoucher('PT', sel.voucher_id)}>Mở phiếu thu</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <div className="muted small pad" data-testid="dms-cash-holding">{byUser.length ? <>Đang giữ: {byUser.map(([u, v]) => `${u} ${fmtMoney(v)} đ`).join(' · ')}</> : 'Không còn tiền thu chờ nộp.'} Tiền nhân viên thu tại điểm bán lập phiếu thu nháp; thủ quỹ nhận tiền thì ghi sổ (theo kỳ khoá sổ, quy trình duyệt phiếu thu như ở màn chứng từ).</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
        storageKey="sales/dms-visits/cash" exportName="Tien thu tai diem ban" emptyText="Không có khoản thu" />
    </>
  );
}

// ---------------------------------------------------------------- Đề nghị trả hàng tại điểm bán (311)

type Ret = { id: number; created_at: string; visit_date: string; visit_id: number | null; delivery_id: number | null; delivery_voucher_no: string | null; user_name: string; partner_id: number; partner_code: string; partner_name: string; area_name: string | null;
  note: string | null; status: string; voucher_id: number | null; voucher_no: string | null; voucher_status: string | null; decision_note: string | null; decided_at: string | null;
  decided_by_name: string | null; lines: string | null; photos: number };

function ReturnsTab() {
  const [status, setStatus] = useState('pending');
  const [rows, load] = useLoad<Ret[]>('/dms/returns', status ? { status } : undefined);
  const [sel, setSel] = useState<Ret | null>(null);
  const [open, setOpen] = useState<Ret | null>(null);
  const cols = useMemo<Column<Ret>[]>(() => [
    { key: 'created_at', title: 'Ghi lúc', width: 130, value: (r) => fmtDateTime(r.created_at) }, { key: 'user_name', title: 'Nhân viên', width: 140 },
    { key: 'partner_name', title: 'Điểm bán', width: 200 }, { key: 'area_name', title: 'Khu vực', width: 110 }, { key: 'lines', title: 'Hàng trả', width: 300 },
    { key: 'source', title: 'Nguồn', width: 150, value: (r) => (r.delivery_id ? `Giao thiếu HĐ ${r.delivery_voucher_no ?? ''}` : 'Lần ghé') },
    { key: 'note', title: 'Ghi chú', width: 160 }, { key: 'photos', title: 'Ảnh', type: 'number', width: 76 },
    { key: 'status', title: 'Tình trạng', width: 110, value: (r) => (r.status === 'done' && !r.voucher_id ? 'Phiếu đã bị xoá' : RET_STATUS[r.status] ?? r.status), cellClass: (r) => (r.status === 'done' && !r.voucher_id ? 'text-warn' : undefined) },
    { key: 'voucher_no', title: 'Phiếu trả lại', width: 100 }, { key: 'decision_note', title: 'Ghi chú xử lý', width: 160 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <select className="inp" value={status} onChange={(e) => setStatus(e.target.value)} style={{ width: 140 }} data-testid="dms-ret-status"><option value="pending">Chờ xử lý</option><option value="done">Đã lập phiếu</option><option value="rejected">Từ chối</option><option value="">Tất cả</option></select>
        <button className="btn btn-primary" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="dms-ret-open">Xem, xử lý</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <div className="muted small pad">Nhân viên ghi đề nghị trả hàng tại điểm bán (mặt hàng, số lượng, lô, lý do, ảnh). Văn phòng kiểm tra rồi lập phiếu hàng bán bị trả lại ở màn hiện có (chọn hoá đơn gốc, kho nhập) và gắn phiếu vào đề nghị; không nhận thì từ chối kèm lý do — nhân viên thấy kết quả trên điện thoại.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey="sales/dms-visits/returns" exportName="De nghi tra hang" emptyText="Không có đề nghị trả hàng" />
      {open && <ReturnDialog row={open} onClose={() => setOpen(null)} onDone={() => { setOpen(null); setSel(null); void load(); }} />}
    </>
  );
}

function ReturnDialog({ row, onClose, onDone }: { row: Ret; onClose: () => void; onDone: () => void }) {
  const [d] = useLoad<{ lines: { line_no: number; item_id: number; code: string; name: string; unit: string; quantity: number; lot_no: string | null; reason: string | null; last_price: number | null }[];
    vouchers: { id: number; voucher_no: string; voucher_date: string; status: string; description: string | null }[] }>(`/dms/returns/${row.id}`);
  const open = row.status === 'pending' || (row.status === 'done' && !row.voucher_id);
  const [vid, setVid] = useState<number | null>(null);
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  function makeVoucher() {
    if (!d) return;
    const desc = row.delivery_id ? `Hàng khách không nhận khi giao hoá đơn ${row.delivery_voucher_no ?? ''} — đề nghị #${row.id}` : `Hàng trả lại tại điểm bán — đề nghị #${row.id} của ${row.user_name} ngày ${fmtDate(row.visit_date)}`;
    drillTo('sales/returns', { prefill: { head: { partner_id: row.partner_id, partner_name: row.partner_name, description: desc },
      lines: d.lines.map((l) => ({ item_id: l.item_id, quantity: Number(l.quantity), unit_price: l.last_price == null ? null : Number(l.last_price),
        description: [l.lot_no ? `lô ${l.lot_no}` : '', l.reason ?? ''].filter(Boolean).join(' — ') || null })) } });
  }
  async function link() {
    if (!vid) { setErr('Chọn phiếu hàng bán bị trả lại đã lập.'); return; }
    try { await post(`/dms/returns/${row.id}/link`, { voucher_id: vid, note: note.trim() || null }); toast('Đã gắn phiếu trả lại.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  async function reject() {
    try { await post(`/dms/returns/${row.id}/reject`, { note }); toast('Đã từ chối.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Đề nghị trả hàng — ${row.partner_name}`} onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-ret-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {row.status === 'pending' && <button className="btn btn-danger" onClick={() => void reject()} data-testid="dms-ret-reject">Từ chối</button>}
        {open && <button className="btn btn-primary" onClick={() => void link()} data-testid="dms-ret-link">Gắn phiếu đã lập</button>}</>}>
      <div className="small">Ghi bởi <b>{row.user_name}</b> lúc {fmtDateTime(row.created_at)}{row.note ? ` — ${row.note}` : ''}
        {row.status !== 'pending' && ` · ${RET_STATUS[row.status]}${row.decided_by_name ? ` bởi ${row.decided_by_name}` : ''}${row.voucher_no ? ` · phiếu ${row.voucher_no}` : ''}${row.decision_note ? `: ${row.decision_note}` : ''}`}</div>
      <table className="tbl small" data-testid="dms-ret-lines">
        <thead><tr><th>Mặt hàng</th><th className="num">Số lượng</th><th>ĐVT</th><th>Lô</th><th>Lý do</th><th className="num">Giá bán gần nhất</th></tr></thead>
        <tbody>{(d?.lines ?? []).map((l) => <tr key={l.line_no}><td>{l.code} · {l.name}</td><td className="num">{fmtMoney(l.quantity, 3)}</td><td>{l.unit}</td><td>{l.lot_no}</td><td>{l.reason}</td>
          <td className="num">{l.last_price == null ? '' : fmtMoney(l.last_price)}</td></tr>)}</tbody>
      </table>
      {open && <>
        <div className="toolbar" style={{ marginTop: 8 }}>
          <button className="btn" disabled={!can('voucher.edit') || !d} onClick={makeVoucher} data-testid="dms-ret-make">Lập phiếu hàng bán bị trả lại…</button>
          <span className="muted small">Mở màn Hàng bán bị trả lại với khách hàng và dòng hàng điền sẵn — chọn hoá đơn gốc, kho nhập, kiểm giá rồi lưu; sau đó quay lại gắn phiếu.</span>
        </div>
        <div className="form-grid">
          <label className="fld span2"><span>Phiếu trả lại đã lập</span><Combo value={vid ? String(vid) : null} id="dms-ret-voucher"
            options={(d?.vouchers ?? []).map((v) => ({ value: String(v.id), code: v.voucher_no, label: `${fmtDate(v.voucher_date)} ${v.status === 'posted' ? '' : '(nháp) '}${v.description ?? ''}` }))} onChange={(v) => setVid(v ? Number(v) : null)} /></label>
          <label className="fld"><span>Ghi chú / lý do từ chối</span><input className="inp" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} data-testid="dms-ret-note" /></label>
        </div>
      </>}
      {row.delivery_id ? <AttachmentPanel voucherId={row.delivery_id} owner="dms_delivery" /> : <AttachmentPanel voucherId={row.visit_id} owner="dms_visit" />}
    </Dialog>
  );
}
