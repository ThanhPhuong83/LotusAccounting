import { useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Trash2, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import { useLoad } from '../inventory/WmsScreens';

// ================================================================ Xe bán hàng (313): xe = kho riêng giao cho nhân viên; xuất lên xe, bán tại điểm bán trên điện thoại, quyết toán cuối ngày

type Opt = { id: number; code: string; name: string; is_active?: boolean };
type DUser = { id: number; username: string; full_name: string | null };
type Series = { id: number; template_code: string; serial: string; name: string | null; is_active: boolean };
type Van = { id: number; code: string; name: string; plate_no: string | null; warehouse_id: number; warehouse_code: string; warehouse_name: string; home_warehouse_id: number;
  home_code: string; home_name: string; user_id: number | null; user_name: string | null; einvoice_series_id: number | null; einvoice_serial: string | null; note: string | null;
  is_active: boolean; stock_qty: number; used: boolean };
type StockRow = { item_id: number; code: string; name: string; unit: string; quantity: number };
type Move = { id: number; voucher_type: string; voucher_no: string; voucher_date: string; status: string; total_amount: number; partner_name: string | null; kind: 'load' | 'return' | 'sale';
  quantity: number; einvoice_status: string | null; einvoice_no: string | null; einvoice_error: string | null };
type Settle = { id: number; van_id: number; van_code: string; van_name: string; settle_date: string; user_name: string | null; status: 'submitted' | 'done'; cash_counted: number;
  note: string | null; submitted_at: string; done_at: string | null; done_by_name: string | null; return_voucher_id: number | null; return_voucher_no: string | null;
  stocktake_id: number | null; stocktake_no: string | null; stocktake_status: string | null; sales: number; collected: number; diff_lines: number };
type SLine = { item_id: number; code: string; name: string; unit: string; system_qty: number; counted_qty: number; return_qty: number; current_qty: number };
type SDetail = { lines: SLine[]; sales: { id: number; voucher_no: string; partner_name: string; total_amount: number; einvoice_status: string | null; einvoice_no: string | null; einvoice_error: string | null }[];
  collections: { id: number; partner_name: string; amount: number; voucher_no: string | null; status: string | null }[] };

const opt = (rows: Opt[] | null | undefined) => (rows ?? []).filter((r) => r.is_active !== false).map((r) => ({ value: String(r.id), code: r.code, label: r.name }));
const off = () => <Empty text="Đơn vị chưa bật Bán hàng hiện trường. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
const KIND: Record<string, string> = { load: 'Xuất lên xe', return: 'Trả về kho', sale: 'Bán trên xe' };
const STATUS: Record<string, string> = { submitted: 'Chờ xác nhận', done: 'Đã xác nhận' };
const EINV: Record<string, string> = { draft: 'Chưa phát hành', issued: 'Đã phát hành', error: 'Lỗi', cancelled: 'Đã huỷ', replaced: 'Bị thay thế', adjusted: 'Bị điều chỉnh' };
const monthStart = () => `${isoToday().slice(0, 8)}01`;

export function DmsVanScreen() {
  const [tab, setTab] = useState<'vans' | 'load' | 'moves' | 'settle'>('vans');
  if (!moduleOn('dms')) return off();
  return (
    <div className="screen">
      <div className="card pad-v">
        <div className="seg">
          <button className={tab === 'vans' ? 'on' : ''} onClick={() => setTab('vans')} data-testid="van-tab-vans">Xe</button>
          <button className={tab === 'load' ? 'on' : ''} onClick={() => setTab('load')} data-testid="van-tab-load">Xuất lên xe</button>
          <button className={tab === 'moves' ? 'on' : ''} onClick={() => setTab('moves')} data-testid="van-tab-moves">Chứng từ, tồn trên xe</button>
          <button className={tab === 'settle' ? 'on' : ''} onClick={() => setTab('settle')} data-testid="van-tab-settle">Quyết toán cuối ngày</button>
        </div>
      </div>
      {tab === 'vans' ? <VansTab /> : tab === 'load' ? <LoadTab /> : tab === 'moves' ? <MovesTab /> : <SettleTab />}
    </div>
  );
}

function VanPicker({ value, onChange, id }: { value: number | null; onChange: (v: number | null) => void; id: string }) {
  const [vans] = useLoad<Van[]>('/dms/vans');
  const opts = useMemo(() => (vans ?? []).filter((v) => v.is_active).map((v) => ({ value: String(v.id), code: v.code, label: `${v.name}${v.user_name ? ` — ${v.user_name}` : ''}` })), [vans]);
  useEffect(() => { if (value == null && opts.length) onChange(Number(opts[0].value)); }, [opts]); // eslint-disable-line react-hooks/exhaustive-deps
  return <label className="tb-field">Xe <div style={{ width: 260 }}><Combo value={value ? String(value) : null} options={opts} onChange={(v) => onChange(v ? Number(v) : null)} id={id} /></div></label>;
}

// ---------------------------------------------------------------- xe

function VansTab() {
  const [rows, load] = useLoad<Van[]>('/dms/vans');
  const [sel, setSel] = useState<Van | null>(null);
  const [editing, setEditing] = useState<Van | 'new' | null>(null);
  const canEdit = can('dms.manage');
  const cols = useMemo<Column<Van>[]>(() => [
    { key: 'code', title: 'Mã xe', width: 90 }, { key: 'name', title: 'Tên xe', width: 180 }, { key: 'plate_no', title: 'Biển số', width: 100 },
    { key: 'warehouse_code', title: 'Kho xe', width: 160, value: (r) => `${r.warehouse_code} · ${r.warehouse_name}` },
    { key: 'home_code', title: 'Kho nguồn', width: 160, value: (r) => `${r.home_code} · ${r.home_name}` }, { key: 'user_name', title: 'Nhân viên giữ xe', width: 150 },
    { key: 'einvoice_serial', title: 'Ký hiệu HĐĐT', width: 100 }, { key: 'stock_qty', title: 'SL hàng trên xe', type: 'number', width: 100 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 76 }, { key: 'note', title: 'Ghi chú', width: 160 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá xe ${sel.code}?`, { danger: true }))) return;
    try { await del(`/dms/vans/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        {canEdit && <button className="btn btn-primary" onClick={() => setEditing('new')} data-testid="van-new"><Plus size={14} /> Thêm xe</button>}
        {canEdit && <button className="btn" disabled={!sel} onClick={() => sel && setEditing(sel)} data-testid="van-edit"><Pencil size={14} /> Sửa</button>}
        {canEdit && <button className="btn" disabled={!sel || sel.used} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>}
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="sales/dms-vans/vans" exportName="Xe ban hang" emptyText="Chưa có xe bán hàng" />
      {editing && <VanDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); void load(); }} />}
    </>
  );
}

function VanDialog({ row, onClose, onDone }: { row: Van | null; onClose: () => void; onDone: () => void }) {
  const warehouses = useCatalog('warehouses');
  const [users] = useLoad<DUser[]>('/dms/users');
  const [series] = useLoad<Series[]>('/einvoice/series');
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', plate_no: row?.plate_no ?? '', warehouse_id: row?.warehouse_id ?? null as number | null,
    home_warehouse_id: row?.home_warehouse_id ?? null as number | null, user_id: row?.user_id ?? null as number | null, einvoice_series_id: row?.einvoice_series_id ?? null as number | null,
    note: row?.note ?? '', is_active: row?.is_active ?? true });
  const [err, setErr] = useState('');
  const whOpts = opt(warehouses);
  async function save() {
    const body = { ...f, plate_no: f.plate_no.trim() || null, note: f.note.trim() || null };
    try { if (row) await put(`/dms/vans/${row.id}`, body); else await post('/dms/vans', body); toast('Đã lưu xe.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Xe ${row.code}` : 'Thêm xe bán hàng'} onClose={onClose} width={660}
      footer={<>{err ? <div className="form-error grow" data-testid="van-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="van-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã xe<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="van-code" /></label>
        <label className="fld"><span>Tên xe<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="van-name" /></label>
        <label className="fld"><span>Biển số</span><input className="inp" value={f.plate_no} maxLength={20} onChange={(e) => setF({ ...f, plate_no: e.target.value })} /></label>
        <label className="fld span3"><span>Kho xe<i className="req">*</i> (kho riêng của xe — không quản lý vị trí, không dùng cho xe khác)</span>
          <Combo value={f.warehouse_id ? String(f.warehouse_id) : null} options={whOpts} disabled={row?.used} onChange={(v) => setF({ ...f, warehouse_id: v ? Number(v) : null })} id="van-wh" /></label>
        <label className="fld span3"><span>Kho nguồn<i className="req">*</i> (xuất lên xe từ kho này, cuối ngày hàng còn lại trả về kho này)</span>
          <Combo value={f.home_warehouse_id ? String(f.home_warehouse_id) : null} options={whOpts} onChange={(v) => setF({ ...f, home_warehouse_id: v ? Number(v) : null })} id="van-home" /></label>
        <label className="fld span2"><span>Nhân viên giữ xe (bán trên điện thoại)</span><Combo value={f.user_id ? String(f.user_id) : null} allowClear
          options={(users ?? []).map((u) => ({ value: String(u.id), code: u.username, label: u.full_name ?? '' }))} onChange={(v) => setF({ ...f, user_id: v ? Number(v) : null })} id="van-user" /></label>
        <label className="fld"><span>Ký hiệu hoá đơn điện tử</span><Combo value={f.einvoice_series_id ? String(f.einvoice_series_id) : null} allowClear
          options={(series ?? []).filter((s) => s.is_active).map((s) => ({ value: String(s.id), code: `${s.template_code}${s.serial}`, label: s.name || `Mẫu ${s.template_code} ký hiệu ${s.serial}` }))}
          onChange={(v) => setF({ ...f, einvoice_series_id: v ? Number(v) : null })} id="van-series" /></label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
        <label className="fld-check span3"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
      <p className="muted small">Có ký hiệu hoá đơn điện tử: bán trên xe xong thì phát hành ngay (lỗi thì văn phòng phát hành lại ở màn hoá đơn điện tử). Để trống: văn phòng phát hành.</p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- xuất lên xe

type LLine = { key: number; item_id: number | null; quantity: string };

function LoadTab() {
  const items = useCatalog('items');
  const [vanId, setVanId] = useState<number | null>(null);
  const [date, setDate] = useState<string>(isoToday());
  const [lines, setLines] = useState<LLine[]>([{ key: 1, item_id: null, quantity: '' }]);
  const [note, setNote] = useState('');
  const [stock, loadStock] = useLoad<StockRow[]>(vanId ? `/dms/vans/${vanId}/stock` : null, { date });
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const itemOpts = useMemo(() => items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name })), [items]);
  const set = (k: number, p: Partial<LLine>) => setLines(lines.map((l) => (l.key === k ? { ...l, ...p } : l)));
  async function save() {
    if (!vanId || busy) return;
    setBusy(true); setErr('');
    try {
      const body = { date, note: note.trim() || null, lines: lines.filter((l) => l.item_id).map((l) => ({ item_id: l.item_id, quantity: Number(l.quantity.replace(',', '.')) || 0 })) };
      const r = await post<{ voucher_id: number; voucher_no: string }>(`/dms/vans/${vanId}/load`, body);
      toast(`Đã lập phiếu chuyển kho ${r.voucher_no}, ghi sổ.`);
      setLines([{ key: Date.now(), item_id: null, quantity: '' }]); setNote(''); void loadStock();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <>
      <div className="toolbar">
        <VanPicker value={vanId} onChange={setVanId} id="van-load-van" />
        <label className="tb-field">Ngày <DateInput value={date} onChange={(v) => v && setDate(v)} id="van-load-date" /></label>
      </div>
      <div className="split" style={{ display: 'flex', gap: 16, alignItems: 'flex-start' }}>
        <div className="card pad" style={{ flex: 3 }} data-testid="van-load-lines">
          <h3>Hàng xuất lên xe</h3>
          <table className="tbl"><thead><tr><th>Mặt hàng</th><th style={{ width: 120 }}>Số lượng</th><th style={{ width: 40 }} /></tr></thead><tbody>
            {lines.map((l, k) => (
              <tr key={l.key}>
                <td><Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} onChange={(v) => set(l.key, { item_id: v ? Number(v) : null })} id={`van-load-item-${k}`} /></td>
                <td><input className="inp num" inputMode="decimal" value={l.quantity} onChange={(e) => set(l.key, { quantity: e.target.value })} data-testid={`van-load-qty-${k}`} /></td>
                <td><button className="btn btn-sm" onClick={() => setLines(lines.length > 1 ? lines.filter((x) => x.key !== l.key) : lines)} aria-label="Bỏ dòng"><X size={14} /></button></td>
              </tr>))}
          </tbody></table>
          <div className="toolbar">
            <button className="btn" onClick={() => setLines([...lines, { key: Date.now(), item_id: null, quantity: '' }])} data-testid="van-load-add"><Plus size={14} /> Thêm dòng</button>
            <input className="inp grow" value={note} maxLength={300} placeholder="Ghi chú" onChange={(e) => setNote(e.target.value)} />
            <button className="btn btn-primary" disabled={!vanId || busy || !can('voucher.post')} onClick={() => void save()} data-testid="van-load-save">Xuất lên xe (ghi sổ)</button>
          </div>
          {err && <div className="form-error" data-testid="van-load-err">{err}</div>}
          <p className="muted small">Lập phiếu chuyển kho từ kho nguồn sang kho xe và ghi sổ ngay. Hàng theo lô xuất theo hạn dùng gần nhất trước, không lấy lô đã hết hạn. Hàng theo serial không bán trên xe.</p>
        </div>
        <div className="card pad" style={{ flex: 2 }} data-testid="van-load-stock">
          <h3>Tồn trên xe ngày {fmtDate(date)}</h3>
          {(stock ?? []).length === 0 ? <div className="muted">Xe không còn hàng.</div> : (
            <table className="tbl"><thead><tr><th>Mã</th><th>Tên</th><th>ĐVT</th><th className="num">Tồn</th></tr></thead><tbody>
              {(stock ?? []).map((s) => <tr key={s.item_id}><td>{s.code}</td><td>{s.name}</td><td>{s.unit}</td><td className="num">{Number(s.quantity).toLocaleString('vi-VN')}</td></tr>)}
            </tbody></table>)}
        </div>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- chứng từ, tồn xe

function MovesTab() {
  const [vanId, setVanId] = useState<number | null>(null);
  const [from, setFrom] = useState<string>(monthStart());
  const [to, setTo] = useState<string>(isoToday());
  const [rows, load] = useLoad<Move[]>(vanId ? `/dms/vans/${vanId}/moves` : null, { from, to });
  const [stock] = useLoad<StockRow[]>(vanId ? `/dms/vans/${vanId}/stock` : null, { date: to });
  const cols = useMemo<Column<Move>[]>(() => [
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 }, { key: 'voucher_no', title: 'Số chứng từ', width: 120 }, { key: 'kind', title: 'Loại', width: 110, value: (r) => KIND[r.kind] },
    { key: 'partner_name', title: 'Điểm bán', width: 200 }, { key: 'quantity', title: 'Số lượng', type: 'number', width: 90 }, { key: 'total_amount', title: 'Tiền', type: 'money', width: 110 },
    { key: 'einvoice_status', title: 'Hoá đơn điện tử', width: 130, value: (r) => (r.kind !== 'sale' ? '' : r.einvoice_no ? `Số ${r.einvoice_no}` : r.einvoice_status ? EINV[r.einvoice_status] ?? r.einvoice_status : 'Chưa lập') },
    { key: 'einvoice_error', title: 'Lỗi phát hành', width: 220 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <VanPicker value={vanId} onChange={setVanId} id="van-moves-van" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="van-moves-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="van-moves-to" /></label></span>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={vanId != null && !rows} onOpen={(r) => openVoucher(r.voucher_type, r.id)}
        storageKey="sales/dms-vans/moves" exportName="Chung tu xe" emptyText="Không có chứng từ trong khoảng ngày" />
      <div className="card pad" data-testid="van-moves-stock">
        <h3>Tồn trên xe cuối ngày {fmtDate(to)}</h3>
        {(stock ?? []).length === 0 ? <div className="muted">Xe không còn hàng.</div>
          : <div className="small">{(stock ?? []).map((s) => `${s.code} ${Number(s.quantity).toLocaleString('vi-VN')} ${s.unit}`).join(' · ')}</div>}
      </div>
    </>
  );
}

// ---------------------------------------------------------------- quyết toán cuối ngày

function SettleTab() {
  const [from, setFrom] = useState<string>(monthStart());
  const [to, setTo] = useState<string>(isoToday());
  const [status, setStatus] = useState('submitted');
  const [rows, load] = useLoad<Settle[]>('/dms/van-settlements', { from, to, ...(status ? { status } : {}) });
  const [sel, setSel] = useState<Settle | null>(null);
  const [open, setOpen] = useState<Settle | null>(null);
  const cols = useMemo<Column<Settle>[]>(() => [
    { key: 'settle_date', title: 'Ngày', type: 'date', width: 90 }, { key: 'van_code', title: 'Xe', width: 80 }, { key: 'user_name', title: 'Nhân viên', width: 150 },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => STATUS[r.status] }, { key: 'sales', title: 'Bán trên xe', type: 'money', width: 110 },
    { key: 'collected', title: 'Tiền đã thu', type: 'money', width: 110 }, { key: 'cash_counted', title: 'Tiền mặt khai', type: 'money', width: 110 },
    { key: 'diff_lines', title: 'Mặt hàng lệch', type: 'number', width: 96 }, { key: 'return_voucher_no', title: 'Phiếu trả về kho', width: 120 },
    { key: 'stocktake_no', title: 'Biên bản kiểm kê', width: 120 }, { key: 'done_by_name', title: 'Người xác nhận', width: 130 }, { key: 'note', title: 'Ghi chú', width: 160 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="van-st-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="van-st-to" /></label></span>
        <label className="tb-field">Trạng thái <select className="inp" value={status} onChange={(e) => setStatus(e.target.value)} data-testid="van-st-status">
          <option value="">Tất cả</option><option value="submitted">Chờ xác nhận</option><option value="done">Đã xác nhận</option></select></label>
        <button className="btn btn-primary" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="van-st-open">Mở quyết toán</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey="sales/dms-vans/settle" exportName="Quyet toan xe" emptyText="Chưa có quyết toán nào" />
      {open && <SettleDialog row={open} onClose={() => setOpen(null)} onDone={() => { setOpen(null); setSel(null); void load(); }} />}
    </>
  );
}

function SettleDialog({ row, onClose, onDone }: { row: Settle; onClose: () => void; onDone: () => void }) {
  const [d] = useLoad<SDetail>(`/dms/van-settlements/${row.id}`);
  const [ret, setRet] = useState<Record<number, string>>({});
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const done = row.status === 'done';
  // Mặc định trả về kho toàn bộ số đếm (không quá tồn sổ hiện tại).
  useEffect(() => { if (d && !done) setRet(Object.fromEntries(d.lines.map((l) => [l.item_id, String(Math.max(0, Math.min(Number(l.counted_qty), Number(l.current_qty))))]))); }, [d, done]);
  const canPost = can('voucher.post');
  async function confirm() {
    if (busy) return;
    setBusy(true); setErr('');
    try {
      const returns = (d?.lines ?? []).map((l) => ({ item_id: l.item_id, quantity: Number((ret[l.item_id] ?? '0').replace(',', '.')) || 0 })).filter((x) => x.quantity > 0);
      const r = await post<{ return_voucher_id: number | null; stocktake_id: number | null }>(`/dms/van-settlements/${row.id}/confirm`, { returns, note: note.trim() || null });
      toast(r.stocktake_id ? 'Đã xác nhận — có chênh lệch, đã lập biên bản kiểm kê nháp ở màn Kiểm kê kho.' : 'Đã xác nhận quyết toán.');
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  async function undo() {
    if (!(await confirmDialog(`Huỷ xác nhận quyết toán xe ${row.van_code} ngày ${fmtDate(row.settle_date)}? Phiếu trả về kho và biên bản kiểm kê nháp sẽ bị xoá.`, { danger: true }))) return;
    try { await post(`/dms/van-settlements/${row.id}/undo`, {}); toast('Đã huỷ xác nhận.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  const sum = (d?.sales ?? []).reduce((s, x) => s + Number(x.total_amount), 0);
  const coll = (d?.collections ?? []).reduce((s, x) => s + Number(x.amount), 0);
  return (
    <Dialog title={`Quyết toán xe ${row.van_code} — ${fmtDate(row.settle_date)} — ${row.user_name ?? ''}`} onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow" data-testid="van-st-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {done ? <button className="btn" disabled={!canPost} onClick={() => void undo()} data-testid="van-st-undo">Huỷ xác nhận</button>
          : <button className="btn btn-primary" disabled={!canPost || busy || !d} onClick={() => void confirm()} data-testid="van-st-confirm">Xác nhận quyết toán</button>}</>}>
      <div className="small" style={{ marginBottom: 8 }}>
        Nộp lúc {fmtDateTime(row.submitted_at)} · tiền mặt nhân viên khai <b>{fmtMoney(row.cash_counted)}</b> · tiền đã thu trong ngày <b>{fmtMoney(coll)}</b> · bán trên xe <b>{fmtMoney(sum)}</b>
        {row.note ? ` · ${row.note}` : ''}
        {done && <> · xác nhận {fmtDateTime(row.done_at)} bởi {row.done_by_name}
          {row.return_voucher_id && <> · phiếu trả về kho <a href="#" onClick={(e) => { e.preventDefault(); openVoucher('CK', row.return_voucher_id); }}>{row.return_voucher_no}</a></>}
          {row.stocktake_no && <> · biên bản kiểm kê <a href="#/inventory/stocktakes">{row.stocktake_no}</a> ({row.stocktake_status === 'draft' ? 'nháp' : row.stocktake_status})</>}</>}
      </div>
      <table className="tbl" data-testid="van-st-lines"><thead><tr><th>Mã</th><th>Tên</th><th>ĐVT</th><th className="num">Sổ lúc nộp</th><th className="num">Đếm</th><th className="num">Lệch</th>
        <th className="num">{done ? 'Tồn lúc nộp' : 'Tồn sổ hiện tại'}</th><th className="num" style={{ width: 120 }}>Trả về kho</th></tr></thead><tbody>
        {(d?.lines ?? []).map((l) => { const diff = Number(l.counted_qty) - Number(l.system_qty); return (
          <tr key={l.item_id}><td>{l.code}</td><td>{l.name}</td><td>{l.unit}</td><td className="num">{Number(l.system_qty).toLocaleString('vi-VN')}</td>
            <td className="num">{Number(l.counted_qty).toLocaleString('vi-VN')}</td><td className={`num ${diff ? 'neg' : ''}`}>{diff ? diff.toLocaleString('vi-VN') : ''}</td>
            <td className="num">{Number(l.current_qty).toLocaleString('vi-VN')}</td>
            <td className="num">{done ? Number(l.return_qty).toLocaleString('vi-VN')
              : <input className="inp num" inputMode="decimal" value={ret[l.item_id] ?? ''} onChange={(e) => setRet({ ...ret, [l.item_id]: e.target.value })} data-testid={`van-st-ret-${l.code}`} />}</td></tr>); })}
      </tbody></table>
      {!done && <>
        <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú xác nhận</span><input className="inp" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} /></label>
        <p className="muted small">Xác nhận: lập phiếu chuyển kho từ kho xe về kho nguồn theo số trả về (ghi sổ). Số đếm khác sổ: lập biên bản kiểm kê nháp cho kho xe (số thực tế = đếm − trả về) để kế toán xử lý thừa / thiếu.
          Hàng để lại trên xe cho ngày sau thì giảm số trả về. Tiền mặt: thủ quỹ ghi sổ các phiếu thu nháp ở màn Ghé thăm › Tiền thu chờ nộp.</p>
      </>}
      <div style={{ display: 'flex', gap: 16, marginTop: 8 }}>
        <div style={{ flex: 1 }}><h3>Hoá đơn bán trên xe</h3>
          <table className="tbl"><tbody>{(d?.sales ?? []).map((s) => <tr key={s.id}><td><a href="#" onClick={(e) => { e.preventDefault(); openVoucher('HD', s.id); }}>{s.voucher_no}</a></td><td>{s.partner_name}</td>
            <td className="num">{fmtMoney(s.total_amount)}</td><td className="small">{s.einvoice_no ? `HĐĐT ${s.einvoice_no}` : s.einvoice_error ? <span className="neg">{s.einvoice_error}</span> : s.einvoice_status ? EINV[s.einvoice_status] ?? s.einvoice_status : 'Chưa lập HĐĐT'}</td></tr>)}</tbody></table>
          {(d?.sales ?? []).length === 0 && <div className="muted small">Không bán trên xe trong ngày.</div>}</div>
        <div style={{ flex: 1 }}><h3>Tiền thu trong ngày</h3>
          <table className="tbl"><tbody>{(d?.collections ?? []).map((c) => <tr key={c.id}><td>{c.voucher_no}</td><td>{c.partner_name}</td><td className="num">{fmtMoney(c.amount)}</td>
            <td className="small">{c.status === 'posted' ? 'Đã ghi sổ' : 'Chờ nộp'}</td></tr>)}</tbody></table>
          {(d?.collections ?? []).length === 0 && <div className="muted small">Không thu tiền trong ngày.</div>}</div>
      </div>
    </Dialog>
  );
}
