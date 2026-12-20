import { useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, promptText, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import { useLoad } from '../inventory/WmsScreens';

// ================================================================ Nhà phân phối (314): khai nhà phân phối, quyết toán hỗ trợ (văn phòng); cổng nhà phân phối (người của nhà phân phối / văn phòng)

type Opt = { id: number; code: string; name: string; is_active?: boolean };
type DUser = { id: number; username: string; full_name: string | null };
type Dist = { id: number; partner_id: number; code: string; name: string; safety_days: number; sales_days: number; note: string | null; is_active: boolean; open_orders: number; used: boolean;
  areas: Opt[]; users: { id: number; username: string; full_name: string | null }[] };
type NSettle = { id: number; distributor_id: number; distributor_code: string; distributor_name: string; period_from: string; period_to: string; status: 'draft' | 'done';
  discount_amount: number; gift_amount: number; display_amount: number; total_amount: number; account: string | null; invoice_id: number | null; invoice_no: string | null;
  voucher_id: number | null; voucher_no: string | null; note: string | null; created_by_name: string | null; created_at: string; done_at: string | null };
type NSLine = { id: number; kind: 'discount' | 'gift' | 'display'; amount: number; quantity: number | null; unit_price: number | null; item_code: string | null; item_name: string | null;
  promotion: string | null; note: string | null; order_no: string | null; delivered_date: string | null; partner_name: string | null };
type Inv = { id: number; voucher_no: string; voucher_date: string; room: number };

const off = () => <Empty text="Đơn vị chưa bật Bán hàng hiện trường. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
const monthStart = () => `${isoToday().slice(0, 8)}01`;
const num = (v: number | null | undefined) => (v == null ? '' : Number(v).toLocaleString('vi-VN'));
const toNum = (s: string | undefined) => Number((s ?? '').replace(',', '.')) || 0;
const SKIND: Record<string, string> = { discount: 'Giảm giá trên đơn', gift: 'Hàng tặng trên đơn', display: 'Thưởng trưng bày' };

// ---------------------------------------------------------------- màn văn phòng: nhà phân phối + quyết toán hỗ trợ

export function DmsDistributorScreen() {
  const [tab, setTab] = useState<'list' | 'settle'>('list');
  if (!moduleOn('dms')) return off();
  return (
    <div className="screen">
      <div className="card pad-v">
        <div className="seg">
          <button className={tab === 'list' ? 'on' : ''} onClick={() => setTab('list')} data-testid="npp-tab-list">Nhà phân phối</button>
          <button className={tab === 'settle' ? 'on' : ''} onClick={() => setTab('settle')} data-testid="npp-tab-settle">Quyết toán hỗ trợ</button>
        </div>
      </div>
      {tab === 'list' ? <DistTab /> : <NppSettleTab />}
    </div>
  );
}

function DistTab() {
  const [rows, load] = useLoad<Dist[]>('/dms/distributors');
  const [sel, setSel] = useState<Dist | null>(null);
  const [editing, setEditing] = useState<Dist | 'new' | null>(null);
  const canEdit = can('dms.manage');
  const cols = useMemo<Column<Dist>[]>(() => [
    { key: 'code', title: 'Mã khách hàng', width: 110 }, { key: 'name', title: 'Nhà phân phối', width: 220 },
    { key: 'areas', title: 'Khu vực phụ trách', width: 220, value: (r) => r.areas.map((a) => a.name).join(', ') },
    { key: 'users', title: 'Người của nhà phân phối', width: 200, value: (r) => r.users.map((u) => u.full_name || u.username).join(', ') },
    { key: 'safety_days', title: 'Ngày tồn an toàn', type: 'number', width: 96 }, { key: 'sales_days', title: 'Ngày tính bán BQ', type: 'number', width: 96 },
    { key: 'open_orders', title: 'Đơn chờ giao', type: 'number', width: 90 }, { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 76 }, { key: 'note', title: 'Ghi chú', width: 180 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá nhà phân phối ${sel.name}?`, { danger: true }))) return;
    try { await del(`/dms/distributors/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        {canEdit && <button className="btn btn-primary" onClick={() => setEditing('new')} data-testid="npp-new"><Plus size={14} /> Thêm nhà phân phối</button>}
        {canEdit && <button className="btn" disabled={!sel} onClick={() => sel && setEditing(sel)} data-testid="npp-edit"><Pencil size={14} /> Sửa</button>}
        {canEdit && <button className="btn" disabled={!sel || sel.used} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>}
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
        <span className="grow" />
        <button className="btn" disabled={!sel} onClick={() => sel && drillTo('sales/dms-npp', { distributor: sel.id })} data-testid="npp-open-portal">Mở cổng nhà phân phối</button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="sales/dms-distributors/list" exportName="Nha phan phoi" emptyText="Chưa khai nhà phân phối nào" />
      <p className="muted small pad">Điểm bán thuộc khu vực của nhà phân phối: đơn đặt trên điện thoại chuyển cho nhà phân phối giao (không lập đơn bán của đơn vị). Tồn, bán ra của nhà phân phối
        chỉ là số lượng để điều hành, không vào sổ sách của đơn vị.</p>
      {editing && <DistDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); void load(); }} />}
    </>
  );
}

function DistDialog({ row, onClose, onDone }: { row: Dist | null; onClose: () => void; onDone: () => void }) {
  const partners = useCatalog('partners');
  const [areas] = useLoad<Opt[]>('/dms/areas');
  const [users] = useLoad<DUser[]>('/dms/users');
  const [f, setF] = useState({ partner_id: row?.partner_id ?? null as number | null, safety_days: String(row?.safety_days ?? 7), sales_days: String(row?.sales_days ?? 30),
    note: row?.note ?? '', is_active: row?.is_active ?? true, area_ids: row?.areas.map((a) => a.id) ?? [] as number[], user_ids: row?.users.map((u) => u.id) ?? [] as number[] });
  const [addArea, setAddArea] = useState<string | null>(null);
  const [addUser, setAddUser] = useState<string | null>(null);
  const [err, setErr] = useState('');
  const custOpts = useMemo(() => partners.filter((p) => p.is_customer && (p.is_active || p.id === row?.partner_id)).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners, row]);
  const areaName = (id: number) => (areas ?? []).find((a) => a.id === id)?.name ?? `#${id}`;
  const userName = (id: number) => { const u = (users ?? []).find((x) => x.id === id) ?? row?.users.find((x) => x.id === id); return u ? `${u.username}${u.full_name ? ` · ${u.full_name}` : ''}` : `#${id}`; };
  async function save() {
    const body = { partner_id: f.partner_id ?? 0, safety_days: Number(f.safety_days) || 0, sales_days: Number(f.sales_days) || 0, note: f.note.trim() || null, is_active: f.is_active,
      area_ids: f.area_ids, user_ids: f.user_ids };
    try { if (row) await put(`/dms/distributors/${row.id}`, body); else await post('/dms/distributors', body); toast('Đã lưu nhà phân phối.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Sửa — ${row.name}` : 'Thêm nhà phân phối'} onClose={onClose} width={700}
      footer={<>{err ? <div className="form-error grow" data-testid="npp-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="npp-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Khách hàng là nhà phân phối<i className="req">*</i> (không đồng thời là điểm bán)</span>
          <Combo value={f.partner_id ? String(f.partner_id) : null} options={custOpts} disabled={row?.used} onChange={(v) => setF({ ...f, partner_id: v ? Number(v) : null })} id="npp-partner" /></label>
        <label className="fld"><span>Số ngày tồn an toàn (0–90)</span><input className="inp num" inputMode="numeric" value={f.safety_days} onChange={(e) => setF({ ...f, safety_days: e.target.value })} data-testid="npp-safety" /></label>
        <label className="fld"><span>Số ngày tính bán bình quân (7–180)</span><input className="inp num" inputMode="numeric" value={f.sales_days} onChange={(e) => setF({ ...f, sales_days: e.target.value })} data-testid="npp-sales-days" /></label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
        <div className="fld span3"><span>Khu vực phụ trách (mỗi khu vực một nhà phân phối; điểm bán trong khu vực — gồm khu vực con — đặt hàng qua nhà phân phối)</span>
          <div className="toolbar">
            <div style={{ width: 300 }}><Combo value={addArea} options={(areas ?? []).filter((a) => a.is_active !== false && !f.area_ids.includes(a.id)).map((a) => ({ value: String(a.id), code: a.code, label: a.name }))}
              onChange={setAddArea} id="npp-area" /></div>
            <button className="btn" disabled={!addArea} onClick={() => { if (addArea) { setF({ ...f, area_ids: [...f.area_ids, Number(addArea)] }); setAddArea(null); } }} data-testid="npp-area-add"><Plus size={14} /> Thêm</button>
          </div>
          <div style={{ marginTop: 4 }}>{f.area_ids.map((id) => <span key={id} className="chip-sm">{areaName(id)} <button className="icon-btn" onClick={() => setF({ ...f, area_ids: f.area_ids.filter((x) => x !== id) })} aria-label="Bỏ">×</button></span>)}</div>
        </div>
        <div className="fld span3"><span>Người của nhà phân phối (tài khoản có quyền dms.npp — chỉ thấy dữ liệu nhà phân phối này ở màn Cổng nhà phân phối)</span>
          <div className="toolbar">
            <div style={{ width: 300 }}><Combo value={addUser} options={(users ?? []).filter((u) => !f.user_ids.includes(u.id)).map((u) => ({ value: String(u.id), code: u.username, label: u.full_name ?? '' }))}
              onChange={setAddUser} id="npp-user" /></div>
            <button className="btn" disabled={!addUser} onClick={() => { if (addUser) { setF({ ...f, user_ids: [...f.user_ids, Number(addUser)] }); setAddUser(null); } }} data-testid="npp-user-add"><Plus size={14} /> Thêm</button>
          </div>
          <div style={{ marginTop: 4 }}>{f.user_ids.map((id) => <span key={id} className="chip-sm">{userName(id)} <button className="icon-btn" onClick={() => setF({ ...f, user_ids: f.user_ids.filter((x) => x !== id) })} aria-label="Bỏ">×</button></span>)}</div>
        </div>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
      <p className="muted small">Gợi ý đặt hàng cho nhà phân phối = bán bình quân ngày (theo số ngày tính bán) × số ngày tồn an toàn − tồn − hàng đang về (hoá đơn chưa xác nhận nhận, đơn bán chưa xuất).</p>
    </Dialog>
  );
}

function NppSettleTab() {
  const [from, setFrom] = useState<string>(`${new Date().getFullYear()}-01-01`);
  const [to, setTo] = useState<string>(isoToday());
  const [dists] = useLoad<Dist[]>('/dms/distributors');
  const [distId, setDistId] = useState<string | null>(null);
  const [rows, load] = useLoad<NSettle[]>('/dms/npp-settlements', { from, to, ...(distId ? { distributorId: distId } : {}) });
  const [sel, setSel] = useState<NSettle | null>(null);
  const [open, setOpen] = useState<NSettle | null>(null);
  const [creating, setCreating] = useState(false);
  const distOpts = (dists ?? []).map((d) => ({ value: String(d.id), code: d.code, label: d.name }));
  const cols = useMemo<Column<NSettle>[]>(() => [
    { key: 'distributor_name', title: 'Nhà phân phối', width: 200 }, { key: 'period_from', title: 'Từ ngày', type: 'date', width: 90 }, { key: 'period_to', title: 'Đến ngày', type: 'date', width: 90 },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => (r.status === 'done' ? 'Đã quyết toán' : 'Nháp') },
    { key: 'discount_amount', title: 'Giảm giá', type: 'money', width: 100 }, { key: 'gift_amount', title: 'Hàng tặng', type: 'money', width: 100 },
    { key: 'display_amount', title: 'Trưng bày', type: 'money', width: 100 }, { key: 'total_amount', title: 'Tổng hỗ trợ', type: 'money', width: 110 },
    { key: 'voucher_no', title: 'Chứng từ giảm giá', width: 120 }, { key: 'invoice_no', title: 'Trừ trên hoá đơn', width: 120 }, { key: 'account', title: 'TK Nợ', width: 70 },
    { key: 'note', title: 'Ghi chú', width: 160 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="npp-st-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="npp-st-to" /></label></span>
        <label className="tb-field">Nhà phân phối <div style={{ width: 240 }}><Combo value={distId} options={distOpts} allowClear onChange={setDistId} id="npp-st-dist" /></div></label>
        {can('dms.manage') && <button className="btn btn-primary" onClick={() => setCreating(true)} data-testid="npp-st-new"><Plus size={14} /> Lập bảng đối chiếu</button>}
        <button className="btn" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="npp-st-open">Mở</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey="sales/dms-distributors/settle" exportName="Quyet toan ho tro NPP" emptyText="Chưa có bảng đối chiếu nào" />
      <p className="muted small pad">Bảng đối chiếu gom các khoản nhà phân phối đã chi hộ cho điểm bán trong kỳ: khuyến mại trên đơn đã giao (giảm tiền theo số giao, hàng tặng theo giá bán của đơn vị
        cho nhà phân phối) và thưởng trưng bày điểm bán nhận qua nhà phân phối. Quyết toán: chứng từ giảm giá trừ trên hoá đơn bán kế tiếp của đơn vị cho nhà phân phối.</p>
      {creating && <NewSettleDialog dists={dists ?? []} onClose={() => setCreating(false)} onDone={() => { setCreating(false); void load(); }} />}
      {open && <SettleDetailDialog row={open} dist={(dists ?? []).find((d) => d.id === open.distributor_id) ?? null} onClose={() => setOpen(null)}
        onDone={() => { setOpen(null); setSel(null); void load(); }} />}
    </>
  );
}

function NewSettleDialog({ dists, onClose, onDone }: { dists: Dist[]; onClose: () => void; onDone: () => void }) {
  const now = new Date();
  const pad = (n: number) => String(n).padStart(2, '0');
  const prevFirst = new Date(now.getFullYear(), now.getMonth() - 1, 1);
  const prevLast = new Date(now.getFullYear(), now.getMonth(), 0);
  const [f, setF] = useState({ distributor_id: null as number | null, period_from: `${prevFirst.getFullYear()}-${pad(prevFirst.getMonth() + 1)}-01`,
    period_to: `${prevLast.getFullYear()}-${pad(prevLast.getMonth() + 1)}-${pad(prevLast.getDate())}`, note: '' });
  const [err, setErr] = useState('');
  async function save() {
    try {
      const r = await post<{ id: number; total: number }>('/dms/npp-settlements', { ...f, distributor_id: f.distributor_id ?? 0, note: f.note.trim() || null });
      toast(`Đã lập bảng đối chiếu ${fmtMoney(r.total)} đ.`); onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Lập bảng đối chiếu hỗ trợ nhà phân phối" onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow" data-testid="npp-st-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="npp-st-save">Lập</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Nhà phân phối<i className="req">*</i></span>
          <Combo value={f.distributor_id ? String(f.distributor_id) : null} options={dists.filter((d) => d.is_active).map((d) => ({ value: String(d.id), code: d.code, label: d.name }))}
            onChange={(v) => setF({ ...f, distributor_id: v ? Number(v) : null })} id="npp-st-new-dist" /></label>
        <label className="fld"><span>Từ ngày</span><DateInput value={f.period_from} onChange={(v) => v && setF({ ...f, period_from: v })} id="npp-st-new-from" /></label>
        <label className="fld"><span>Đến ngày (trước hôm nay)</span><DateInput value={f.period_to} onChange={(v) => v && setF({ ...f, period_to: v })} id="npp-st-new-to" /></label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}

function SettleDetailDialog({ row, dist, onClose, onDone }: { row: NSettle; dist: Dist | null; onClose: () => void; onDone: () => void }) {
  const [lines] = useLoad<NSLine[]>(`/dms/npp-settlements/${row.id}`);
  const accounts = useCatalog('accounts');
  const [invs, setInvs] = useState<Inv[] | null>(null);
  const [inv, setInv] = useState<number | null>(null);
  const [account, setAccount] = useState<string | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const draft = row.status === 'draft';
  const canSettle = can('dms.manage') && can('voucher.post');
  useEffect(() => {
    if (!draft || !dist || !canSettle) return;
    const d = new Date(row.period_from);
    get<Inv[]>('/dms/display-rewards/invoices', { partnerId: String(dist.partner_id), year: String(d.getFullYear()), month: String(d.getMonth() + 1) })
      .then((list) => { const ok = list.filter((x) => x.voucher_date.slice(0, 10) >= row.period_from.slice(0, 10)); setInvs(ok); if (ok.length) setInv(ok[ok.length - 1].id); },
        (e) => setErr(errorText(e)));
  }, [draft, dist, canSettle, row.period_from]);
  const accOpts = accounts.filter((a) => a.is_detail && a.is_active).map((a) => ({ value: a.code, code: a.code, label: a.name }));
  async function settle() {
    if (busy) return;
    setBusy(true); setErr('');
    try { const r = await post<{ doc: string }>(`/dms/npp-settlements/${row.id}/settle`, { invoice_id: inv ?? 0, account }); toast(`Đã quyết toán: ${r.doc}.`); onDone(); }
    catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  async function undo() {
    if (!(await confirmDialog('Huỷ quyết toán? Chứng từ giảm giá trừ trên hoá đơn sẽ bị xoá, bảng đối chiếu về nháp.', { danger: true }))) return;
    try { await post(`/dms/npp-settlements/${row.id}/undo`, {}); toast('Đã huỷ quyết toán.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  async function remove() {
    if (!(await confirmDialog('Xoá bảng đối chiếu? Các khoản sẽ được đối chiếu lại ở kỳ sau.', { danger: true }))) return;
    try { await del(`/dms/npp-settlements/${row.id}`); toast('Đã xoá.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Đối chiếu hỗ trợ ${row.distributor_name} — ${fmtDate(row.period_from)} – ${fmtDate(row.period_to)}`} onClose={onClose} width={920}
      footer={<>{err ? <div className="form-error grow" data-testid="npp-sd-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {draft && can('dms.manage') && <button className="btn" onClick={() => void remove()} data-testid="npp-sd-delete"><Trash2 size={14} /> Xoá</button>}
        {draft ? <button className="btn btn-primary" disabled={!canSettle || busy || !inv || !account} onClick={() => void settle()} data-testid="npp-sd-settle">Quyết toán (trừ trên hoá đơn)</button>
          : <button className="btn" disabled={!canSettle} onClick={() => void undo()} data-testid="npp-sd-undo">Huỷ quyết toán</button>}</>}>
      <div className="small" style={{ marginBottom: 8 }}>
        Giảm giá <b>{fmtMoney(row.discount_amount)}</b> · hàng tặng <b>{fmtMoney(row.gift_amount)}</b> · trưng bày <b>{fmtMoney(row.display_amount)}</b> · tổng <b>{fmtMoney(row.total_amount)}</b>
        {row.created_by_name ? ` · lập bởi ${row.created_by_name} ${fmtDateTime(row.created_at)}` : ''}{row.note ? ` · ${row.note}` : ''}
        {!draft && <> · quyết toán {fmtDateTime(row.done_at)}: {row.voucher_id ? <a href="#" onClick={(e) => { e.preventDefault(); openVoucher('TL', row.voucher_id); }}>{row.voucher_no}</a> : 'chứng từ đã bị xoá'}
          {row.invoice_no ? ` trừ trên hoá đơn ${row.invoice_no}` : ''}, Nợ TK {row.account}</>}
      </div>
      <table className="tbl" data-testid="npp-sd-lines"><thead><tr><th>Loại</th><th>Đơn / chương trình</th><th>Điểm bán</th><th>Ngày giao</th><th>Mặt hàng</th><th className="num">SL</th>
        <th className="num">Đơn giá</th><th className="num">Số tiền</th><th>Khuyến mại</th></tr></thead><tbody>
        {(lines ?? []).map((l) => <tr key={l.id}><td>{SKIND[l.kind]}</td><td>{l.order_no ?? l.note}</td><td>{l.partner_name}</td><td>{l.delivered_date ? fmtDate(l.delivered_date) : ''}</td>
          <td>{l.item_code ? `${l.item_code} · ${l.item_name}` : ''}</td><td className="num">{num(l.quantity)}</td><td className="num">{l.unit_price == null ? '' : fmtMoney(l.unit_price)}</td>
          <td className="num">{fmtMoney(l.amount)}</td><td>{l.promotion}</td></tr>)}
      </tbody></table>
      {draft && canSettle && <div className="form-grid" style={{ marginTop: 8 }}>
        <label className="fld span2"><span>Hoá đơn bán cho nhà phân phối được trừ (từ ngày đầu kỳ, chưa lập hoá đơn điện tử)</span>
          <select className="inp" value={inv ?? ''} onChange={(e) => setInv(Number(e.target.value) || null)} data-testid="npp-sd-inv">
            <option value="">{invs == null ? 'Đang tải…' : invs.length ? '— chọn hoá đơn —' : 'Chưa có hoá đơn trừ được'}</option>
            {(invs ?? []).map((x) => <option key={x.id} value={x.id}>{x.voucher_no} · {fmtDate(x.voucher_date)} · còn {fmtMoney(x.room)}</option>)}</select></label>
        <label className="fld"><span>TK ghi Nợ khoản hỗ trợ</span><Combo value={account} options={accOpts} onChange={setAccount} id="npp-sd-account" /></label>
      </div>}
      {draft && <p className="muted small">Quyết toán lập chứng từ giảm giá hàng bán (ghi sổ, ngày = ngày hoá đơn) gắn vào hoá đơn đã chọn — dòng giảm trừ lên hoá đơn điện tử của hoá đơn đó.
        Trả bằng tiền hoặc nhà phân phối xuất hoá đơn dịch vụ: hỏi kế toán, lập chứng từ ở màn tiền / mua hàng rồi xoá bảng đối chiếu này.</p>}
    </Dialog>
  );
}

// ---------------------------------------------------------------- cổng nhà phân phối

type Me = { own: boolean; distributors: { id: number; code: string; name: string }[]; can_act: boolean };
type NOrder = { id: number; order_no: string; order_date: string; delivery_date: string | null; status: 'new' | 'confirmed' | 'delivered' | 'cancelled'; partner_code: string; partner_name: string;
  address: string | null; phone: string | null; area_name: string | null; user_name: string | null; goods_amount: number; discount_amount: number; vat_amount: number; total_amount: number;
  delivered_total: number | null; delivered_date: string | null; npp_invoice_no: string | null; note: string | null; cancel_reason: string | null; lines: number; settled: boolean };
type NOLine = { id: number; line_no: number; code: string; name: string; unit: string; quantity: number; uom: string | null; uom_quantity: number | null; unit_price: number; amount: number;
  discount: number; vat_rate: number | null; vat: number; gift: boolean; promotion: string | null; delivered_qty: number | null };
type Receipt = { voucher_id: number; voucher_type: 'HD' | 'TL'; voucher_no: string; voucher_date: string; total_amount: number; receipt_id: number | null; received_date: string | null;
  confirmed_by_name: string | null; goods: string | null };
type NStock = { item_id: number; code: string; name: string; unit: string; quantity: number; received: number | null; sold: number | null; count_diff: number | null; last_move: string };
type NCount = { id: number; count_date: string; note: string | null; created_by_name: string | null; created_at: string; lines: number; diffs: string | null };
type Sug = { item_id: number; code: string; name: string; unit: string; stock: number; sold: number; on_way: number; per_day: number; days_left: number | null; suggest: number };
type Suggest = { safety_days: number; sales_days: number; rows: Sug[] };

const OSTATUS: Record<string, string> = { new: 'Chờ xác nhận', confirmed: 'Đã xác nhận', delivered: 'Đã giao', cancelled: 'Đã huỷ' };

export function DmsNppPortalScreen() {
  const [me] = useLoad<Me>('/dms/npp/me');
  const [distId, setDistId] = useState<number | null>(() => takeDrill<{ distributor?: number }>('sales/dms-npp')?.distributor ?? null);
  const [tab, setTab] = useState<'orders' | 'receipts' | 'stock' | 'suggest'>('orders');
  useEffect(() => { if (me && distId == null && me.distributors.length) setDistId(me.distributors[0].id); }, [me]); // eslint-disable-line react-hooks/exhaustive-deps
  if (!moduleOn('dms')) return off();
  if (!me) return <div className="screen"><Empty text="Đang tải…" /></div>;
  const q: Record<string, string> | null = me.own ? {} : distId ? { distributorId: String(distId) } : null;
  return (
    <div className="screen">
      <div className="card pad-v toolbar">
        {me.own ? <b data-testid="npp-portal-name">{me.distributors[0]?.code} · {me.distributors[0]?.name}</b>
          : <label className="tb-field">Nhà phân phối <div style={{ width: 280 }}><Combo value={distId ? String(distId) : null}
            options={me.distributors.map((d) => ({ value: String(d.id), code: d.code, label: d.name }))} onChange={(v) => setDistId(v ? Number(v) : null)} id="npp-portal-dist" /></div></label>}
        {!me.can_act && <span className="muted small">Chỉ xem — thao tác thay nhà phân phối cần quyền thiết lập bán hàng hiện trường.</span>}
        <span className="grow" />
        <div className="seg">
          <button className={tab === 'orders' ? 'on' : ''} onClick={() => setTab('orders')} data-testid="npp-p-orders">Đơn của điểm bán</button>
          <button className={tab === 'receipts' ? 'on' : ''} onClick={() => setTab('receipts')} data-testid="npp-p-receipts">Nhận hàng</button>
          <button className={tab === 'stock' ? 'on' : ''} onClick={() => setTab('stock')} data-testid="npp-p-stock">Tồn, kiểm kê</button>
          <button className={tab === 'suggest' ? 'on' : ''} onClick={() => setTab('suggest')} data-testid="npp-p-suggest">Gợi ý đặt hàng</button>
        </div>
      </div>
      {!q ? <Empty text="Chọn nhà phân phối." />
        : tab === 'orders' ? <OrdersTab key={distId ?? 0} q={q} act={me.can_act} />
        : tab === 'receipts' ? <ReceiptsTab key={distId ?? 0} q={q} act={me.can_act} />
        : tab === 'stock' ? <StockTab key={distId ?? 0} q={q} act={me.can_act} />
        : <SuggestTab key={distId ?? 0} q={q} act={me.can_act} />}
    </div>
  );
}

type TabProps = { q: Record<string, string>; act: boolean };
const qs = (q: Record<string, string>) => (q.distributorId ? `?distributorId=${q.distributorId}` : '');

function OrdersTab({ q, act }: TabProps) {
  const [status, setStatus] = useState('new');
  const [from, setFrom] = useState<string>(monthStart());
  const [to, setTo] = useState<string>(isoToday());
  const [rows, load] = useLoad<NOrder[]>('/dms/npp/orders', { ...q, from, to, ...(status ? { status } : {}) });
  const [sel, setSel] = useState<NOrder | null>(null);
  const [open, setOpen] = useState<NOrder | null>(null);
  const cols = useMemo<Column<NOrder>[]>(() => [
    { key: 'order_date', title: 'Ngày đặt', type: 'date', width: 90 }, { key: 'order_no', title: 'Số đơn', width: 120 }, { key: 'status', title: 'Trạng thái', width: 110, value: (r) => OSTATUS[r.status] },
    { key: 'partner_name', title: 'Điểm bán', width: 200 }, { key: 'address', title: 'Địa chỉ', width: 200 }, { key: 'phone', title: 'Điện thoại', width: 100 },
    { key: 'area_name', title: 'Khu vực', width: 120 }, { key: 'user_name', title: 'Nhân viên đặt', width: 130 }, { key: 'delivery_date', title: 'Ngày giao hẹn', type: 'date', width: 96 },
    { key: 'total_amount', title: 'Tiền đặt', type: 'money', width: 110 }, { key: 'delivered_total', title: 'Tiền giao', type: 'money', width: 110 },
    { key: 'delivered_date', title: 'Ngày giao', type: 'date', width: 90 }, { key: 'npp_invoice_no', title: 'Số HĐ NPP', width: 100 },
    { key: 'note', title: 'Ghi chú / lý do huỷ', width: 200, value: (r) => r.cancel_reason ?? r.note ?? '' },
  ], []);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Trạng thái <select className="inp" value={status} onChange={(e) => setStatus(e.target.value)} data-testid="npp-o-status">
          <option value="">Tất cả</option>{Object.entries(OSTATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="npp-o-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="npp-o-to" /></label></span>
        <button className="btn btn-primary" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="npp-o-open">Mở đơn</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey="sales/dms-npp/orders" exportName="Don cua diem ban" emptyText="Không có đơn" />
      {open && <NOrderDialog row={open} act={act} onClose={() => setOpen(null)} onDone={() => { setOpen(null); setSel(null); void load(); }} />}
    </>
  );
}

function NOrderDialog({ row, act, onClose, onDone }: { row: NOrder; act: boolean; onClose: () => void; onDone: () => void }) {
  const [lines] = useLoad<NOLine[]>(`/dms/npp/orders/${row.id}`);
  const [dq, setDq] = useState<Record<number, string>>({});
  const [date, setDate] = useState<string>(isoToday());
  const [invNo, setInvNo] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const pending = row.status === 'new' || row.status === 'confirmed';
  useEffect(() => { if (lines && pending) setDq(Object.fromEntries(lines.map((l) => [l.id, String(l.quantity)]))); }, [lines, pending]);
  async function run(f: () => Promise<unknown>, msg: string) {
    if (busy) return;
    setBusy(true); setErr('');
    try { await f(); toast(msg); onDone(); } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const deliver = () => run(() => post(`/dms/npp/orders/${row.id}/deliver`, { date, invoice_no: invNo.trim() || null,
    lines: (lines ?? []).map((l) => ({ line_id: l.id, delivered_qty: toNum(dq[l.id]) })) }), `Đã giao đơn ${row.order_no}.`);
  async function cancel() {
    const reason = await promptText(`Lý do huỷ / từ chối đơn ${row.order_no}`, { title: 'Huỷ đơn', okText: 'Huỷ đơn', minLength: 1, maxLength: 500, danger: true });
    if (reason) await run(() => post(`/dms/npp/orders/${row.id}/cancel`, { reason }), 'Đã huỷ đơn.');
  }
  async function undeliver() {
    if (await confirmDialog(`Huỷ giao đơn ${row.order_no}? Tồn được cộng lại, đơn về Đã xác nhận.`, { danger: true })) await run(() => post(`/dms/npp/orders/${row.id}/undeliver`, {}), 'Đã huỷ giao.');
  }
  return (
    <Dialog title={`Đơn ${row.order_no} — ${row.partner_name} — ${OSTATUS[row.status]}`} onClose={onClose} width={960}
      footer={<>{err ? <div className="form-error grow" data-testid="npp-od-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {act && pending && <button className="btn" disabled={busy} onClick={() => void cancel()} data-testid="npp-od-cancel">Huỷ / từ chối</button>}
        {act && row.status === 'new' && <button className="btn" disabled={busy} onClick={() => void run(() => post(`/dms/npp/orders/${row.id}/confirm`, {}), 'Đã xác nhận đơn.')} data-testid="npp-od-confirm">Xác nhận</button>}
        {act && pending && <button className="btn btn-primary" disabled={busy || !lines} onClick={() => void deliver()} data-testid="npp-od-deliver">Đã giao</button>}
        {act && row.status === 'delivered' && <button className="btn" disabled={busy || row.settled} title={row.settled ? 'Khuyến mại của đơn đã vào bảng đối chiếu hỗ trợ' : ''} onClick={() => void undeliver()} data-testid="npp-od-undeliver">Huỷ giao</button>}</>}>
      <div className="small" style={{ marginBottom: 8 }}>
        {row.partner_code} · {row.address ?? ''}{row.phone ? ` · ${row.phone}` : ''} · đặt {fmtDate(row.order_date)} bởi {row.user_name ?? ''}{row.delivery_date ? ` · hẹn giao ${fmtDate(row.delivery_date)}` : ''}
        {row.note ? ` · ${row.note}` : ''}{row.cancel_reason ? ` · lý do huỷ: ${row.cancel_reason}` : ''}
        {row.status === 'delivered' && <> · giao {fmtDate(row.delivered_date)} <b>{fmtMoney(row.delivered_total)}</b>{row.npp_invoice_no ? `, hoá đơn ${row.npp_invoice_no}` : ''}</>}
      </div>
      <table className="tbl" data-testid="npp-od-lines"><thead><tr><th>Mã</th><th>Tên</th><th>ĐVT</th><th className="num">SL đặt</th><th className="num">Đơn giá</th><th className="num">Tiền</th>
        <th className="num">Giảm</th><th className="num">Thuế</th><th>Khuyến mại</th><th className="num" style={{ width: 110 }}>SL giao</th></tr></thead><tbody>
        {(lines ?? []).map((l) => <tr key={l.id}><td>{l.code}</td><td>{l.name}{l.gift ? ' (tặng)' : ''}</td><td>{l.uom ?? l.unit}</td><td className="num">{num(l.uom_quantity ?? l.quantity)}</td>
          <td className="num">{fmtMoney(l.unit_price)}</td><td className="num">{fmtMoney(l.amount)}</td><td className="num">{fmtMoney(l.discount)}</td><td className="num">{fmtMoney(l.vat)}</td>
          <td>{l.promotion}</td>
          <td className="num">{act && pending ? <input className="inp num" inputMode="decimal" value={dq[l.id] ?? ''} onChange={(e) => setDq({ ...dq, [l.id]: e.target.value })} data-testid={`npp-od-dq-${l.code}`} />
            : num(l.delivered_qty)}</td></tr>)}
      </tbody></table>
      <div className="small" style={{ marginTop: 6 }}>Hàng {fmtMoney(row.goods_amount)} · giảm {fmtMoney(row.discount_amount)} · thuế {fmtMoney(row.vat_amount)} · tổng <b>{fmtMoney(row.total_amount)}</b></div>
      {act && pending && <div className="form-grid" style={{ marginTop: 8 }}>
        <label className="fld"><span>Ngày giao</span><DateInput value={date} onChange={(v) => v && setDate(v)} id="npp-od-date" /></label>
        <label className="fld span2"><span>Số hoá đơn của nhà phân phối (nếu có)</span><input className="inp" value={invNo} maxLength={50} onChange={(e) => setInvNo(e.target.value)} data-testid="npp-od-inv" /></label>
      </div>}
      {act && pending && <p className="muted small">SL giao mặc định bằng số đặt (sửa nếu giao thiếu; giao thêm thì điểm bán đặt đơn mới). Đã giao: trừ tồn nhà phân phối. Hoá đơn cho điểm bán do nhà phân phối
        tự xuất trên hệ thống của mình — ghi số hoá đơn để đối chiếu.</p>}
    </Dialog>
  );
}

function ReceiptsTab({ q, act }: TabProps) {
  const [rows, load] = useLoad<Receipt[]>('/dms/npp/receipts', q);
  const [sel, setSel] = useState<Receipt | null>(null);
  const [date, setDate] = useState<string>(isoToday());
  const cols = useMemo<Column<Receipt>[]>(() => [
    { key: 'voucher_date', title: 'Ngày chứng từ', type: 'date', width: 96 }, { key: 'voucher_no', title: 'Số chứng từ', width: 120 },
    { key: 'voucher_type', title: 'Loại', width: 140, value: (r) => (r.voucher_type === 'HD' ? 'Hoá đơn mua của đơn vị' : 'Trả hàng cho đơn vị') },
    { key: 'goods', title: 'Hàng', width: 320 }, { key: 'total_amount', title: 'Tiền', type: 'money', width: 110 },
    { key: 'received_date', title: 'Ngày nhận', type: 'date', width: 90 }, { key: 'confirmed_by_name', title: 'Người xác nhận', width: 140 },
  ], []);
  async function receive() {
    if (!sel) return;
    try { await post('/dms/npp/receipts', { voucher_id: sel.voucher_id, received_date: date }); toast(`Đã xác nhận ${sel.voucher_no} — tồn đã cập nhật.`); setSel(null); void load(); }
    catch (e) { toast(errorText(e), 'error'); }
  }
  async function unreceive() {
    if (!sel?.receipt_id || !(await confirmDialog(`Bỏ xác nhận ${sel.voucher_no}? Tồn sẽ trừ lại.`, { danger: true }))) return;
    try { await del(`/dms/npp/receipts/${sel.receipt_id}`); toast('Đã bỏ xác nhận.'); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        {act && <label className="tb-field">Ngày nhận <DateInput value={date} onChange={(v) => v && setDate(v)} id="npp-r-date" /></label>}
        {act && <button className="btn btn-primary" disabled={!sel || sel.receipt_id != null} onClick={() => void receive()} data-testid="npp-r-receive">Xác nhận nhận hàng</button>}
        {act && <button className="btn" disabled={!sel?.receipt_id} onClick={() => void unreceive()} data-testid="npp-r-undo">Bỏ xác nhận</button>}
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.voucher_id} loading={!rows} selectedKey={sel?.voucher_id ?? null} onSelect={(r) => setSel(r ?? null)}
        storageKey="sales/dms-npp/receipts" exportName="Nhan hang NPP" emptyText="Không có hoá đơn chờ nhận" />
      <p className="muted small pad">Hoá đơn bán / phiếu trả hàng của đơn vị cho nhà phân phối đã ghi sổ. Xác nhận khi hàng về kho nhà phân phối: cộng (trả hàng: trừ) tồn nhà phân phối. Hoá đơn chưa xác nhận
        được tính là hàng đang về khi gợi ý đặt hàng.</p>
    </>
  );
}

function StockTab({ q, act }: TabProps) {
  const [date, setDate] = useState<string>(isoToday());
  const [rows, load] = useLoad<NStock[]>('/dms/npp/stock', { ...q, date });
  const [counts, loadCounts] = useLoad<NCount[]>('/dms/npp/counts', q);
  const [counting, setCounting] = useState(false);
  const cols = useMemo<Column<NStock>[]>(() => [
    { key: 'code', title: 'Mã', width: 100 }, { key: 'name', title: 'Tên hàng', width: 240 }, { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'quantity', title: 'Tồn', type: 'number', width: 90 }, { key: 'received', title: 'Đã nhận', type: 'number', width: 90 }, { key: 'sold', title: 'Đã giao điểm bán', type: 'number', width: 110 },
    { key: 'count_diff', title: 'Lệch kiểm kê', type: 'number', width: 96 }, { key: 'last_move', title: 'Phát sinh cuối', type: 'date', width: 100 },
  ], []);
  async function removeCount(c: NCount) {
    if (!(await confirmDialog(`Xoá lần kiểm kê ngày ${fmtDate(c.count_date)}?`, { danger: true }))) return;
    try { await del(`/dms/npp/counts/${c.id}`); toast('Đã xoá.'); void load(); void loadCounts(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Tồn đến ngày <DateInput value={date} onChange={(v) => v && setDate(v)} id="npp-s-date" /></label>
        {act && <button className="btn btn-primary" onClick={() => setCounting(true)} data-testid="npp-s-count">Kiểm kê</button>}
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => { void load(); void loadCounts(); }}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.item_id} loading={!rows} storageKey="sales/dms-npp/stock" exportName="Ton NPP" emptyText="Chưa có tồn" />
      <div className="card pad" data-testid="npp-counts">
        <h3>Các lần kiểm kê</h3>
        {(counts ?? []).length === 0 ? <div className="muted small">Chưa kiểm kê.</div> : (
          <table className="tbl"><thead><tr><th>Ngày</th><th>Người lập</th><th className="num">Mặt hàng</th><th>Chênh lệch</th><th>Ghi chú</th><th /></tr></thead><tbody>
            {(counts ?? []).map((c, k) => <tr key={c.id}><td>{fmtDate(c.count_date)}</td><td>{c.created_by_name}</td><td className="num">{c.lines}</td><td>{c.diffs ?? 'Khớp'}</td><td>{c.note}</td>
              <td>{act && k === 0 && <button className="btn btn-sm" onClick={() => void removeCount(c)} data-testid="npp-count-del">Xoá</button>}</td></tr>)}
          </tbody></table>)}
      </div>
      {counting && <CountDialog q={q} stock={rows ?? []} onClose={() => setCounting(false)} onDone={() => { setCounting(false); void load(); void loadCounts(); }} />}
    </>
  );
}

function CountDialog({ q, stock, onClose, onDone }: { q: Record<string, string>; stock: NStock[]; onClose: () => void; onDone: () => void }) {
  // Người của nhà phân phối không đọc danh mục hàng của đơn vị — chọn mặt hàng từ tồn và gợi ý đặt hàng (hàng đang về).
  const [sug] = useLoad<Suggest>('/dms/npp/suggest', q);
  const items = useMemo(() => {
    const m = new Map<number, { item_id: number; code: string; name: string; unit: string }>();
    for (const s of stock) m.set(s.item_id, s);
    for (const s of sug?.rows ?? []) if (!m.has(s.item_id)) m.set(s.item_id, s);
    return [...m.values()].sort((a, b) => a.code.localeCompare(b.code));
  }, [stock, sug]);
  const [qty, setQty] = useState<Record<number, string>>({});
  const [date, setDate] = useState<string>(isoToday());
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  async function save() {
    const lines = items.filter((i) => (qty[i.item_id] ?? '').trim() !== '').map((i) => ({ item_id: i.item_id, quantity: toNum(qty[i.item_id]) }));
    try {
      const r = await post<{ id: number; diff: number }>(`/dms/npp/counts${qs(q)}`, { date, note: note.trim() || null, lines });
      toast(r.diff ? `Đã ghi kiểm kê — ${r.diff} mặt hàng lệch, tồn đã điều chỉnh.` : 'Đã ghi kiểm kê — khớp sổ.'); onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  const sys = (id: number) => stock.find((s) => s.item_id === id)?.quantity ?? 0;
  return (
    <Dialog title="Kiểm kê tồn nhà phân phối" onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow" data-testid="npp-c-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="npp-c-save">Ghi kiểm kê</button></>}>
      <div className="toolbar">
        <label className="tb-field">Ngày kiểm <DateInput value={date} onChange={(v) => v && setDate(v)} id="npp-c-date" /></label>
        <input className="inp grow" value={note} maxLength={500} placeholder="Ghi chú" onChange={(e) => setNote(e.target.value)} />
      </div>
      <table className="tbl"><thead><tr><th>Mã</th><th>Tên</th><th>ĐVT</th><th className="num">Tồn sổ (ngày đang xem)</th><th className="num" style={{ width: 120 }}>Số đếm</th></tr></thead><tbody>
        {items.map((i) => <tr key={i.item_id}><td>{i.code}</td><td>{i.name}</td><td>{i.unit}</td><td className="num">{num(sys(i.item_id))}</td>
          <td><input className="inp num" inputMode="decimal" value={qty[i.item_id] ?? ''} onChange={(e) => setQty({ ...qty, [i.item_id]: e.target.value })} data-testid={`npp-c-qty-${i.code}`} /></td></tr>)}
      </tbody></table>
      <p className="muted small">Chỉ nhập mặt hàng đã đếm (để trống = không kiểm). Chênh lệch giữa số đếm và tồn sổ tới ngày kiểm được ghi vào tồn nhà phân phối; sửa sai thì xoá lần kiểm kê sau cùng.</p>
    </Dialog>
  );
}

function SuggestTab({ q, act }: TabProps) {
  const [data, load] = useLoad<Suggest>('/dms/npp/suggest', q);
  const [qty, setQty] = useState<Record<number, string>>({});
  const [delivery, setDelivery] = useState<string>(() => { const d = new Date(); d.setDate(d.getDate() + 1); return d.toISOString().slice(0, 10); });
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => { if (data) setQty(Object.fromEntries(data.rows.map((r) => [r.item_id, r.suggest ? String(r.suggest) : '']))); }, [data]);
  async function order() {
    if (busy) return;
    setBusy(true);
    try {
      const lines = (data?.rows ?? []).map((r) => ({ item_id: r.item_id, quantity: toNum(qty[r.item_id]) })).filter((l) => l.quantity > 0);
      const r = await post<{ order_no: string; total: number }>(`/dms/npp/purchase-order${qs(q)}`, { lines, delivery_date: delivery, note: note.trim() || null });
      toast(`Đã gửi đơn đặt hàng ${r.order_no} (${fmtMoney(r.total)} đ) — đơn vị kiểm tra rồi giao.`); void load();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  return (
    <>
      <div className="toolbar">
        {data && <span className="small">Bán bình quân {data.sales_days} ngày gần nhất × tồn an toàn {data.safety_days} ngày − tồn − hàng đang về</span>}
        <span className="grow" />
        {act && <><label className="tb-field">Ngày giao mong muốn <DateInput value={delivery} onChange={(v) => v && setDelivery(v)} id="npp-g-delivery" /></label>
          <input className="inp" style={{ width: 220 }} value={note} maxLength={300} placeholder="Ghi chú" onChange={(e) => setNote(e.target.value)} />
          <button className="btn btn-primary" disabled={busy || !data} onClick={() => void order()} data-testid="npp-g-order">Đặt hàng đơn vị</button></>}
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <div className="pad">
        <table className="tbl" data-testid="npp-suggest"><thead><tr><th>Mã</th><th>Tên</th><th>ĐVT</th><th className="num">Tồn</th><th className="num">Đã bán</th><th className="num">Bán / ngày</th>
          <th className="num">Đủ bán (ngày)</th><th className="num">Đang về</th><th className="num">Gợi ý</th><th className="num" style={{ width: 110 }}>Đặt</th></tr></thead><tbody>
          {(data?.rows ?? []).map((r) => <tr key={r.item_id}><td>{r.code}</td><td>{r.name}</td><td>{r.unit}</td><td className="num">{num(r.stock)}</td><td className="num">{num(r.sold)}</td>
            <td className="num">{num(r.per_day)}</td><td className={`num ${r.days_left != null && r.days_left < (data?.safety_days ?? 0) ? 'neg' : ''}`}>{num(r.days_left)}</td>
            <td className="num">{num(r.on_way)}</td><td className="num">{num(r.suggest)}</td>
            <td>{act ? <input className="inp num" inputMode="decimal" value={qty[r.item_id] ?? ''} onChange={(e) => setQty({ ...qty, [r.item_id]: e.target.value })} data-testid={`npp-g-qty-${r.code}`} /> : null}</td></tr>)}
        </tbody></table>
        {data && data.rows.length === 0 && <div className="muted small pad">Chưa có tồn / hàng đang về để gợi ý.</div>}
        <p className="muted small">Đặt hàng: lập đơn đặt hàng bán nháp của đơn vị cho nhà phân phối (giá theo bảng giá của nhà phân phối, khuyến mại nếu có); đơn vị kiểm tra rồi chuyển thực hiện, giao và lập hoá đơn.</p>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- báo cáo bán vào / bán ra nhà phân phối

type RDist = { distributor_id: number; code: string; name: string; sell_in: number; sell_out: number; orders: number; outlets: number; open_orders: number; cancelled: number;
  items_in_stock: number; received_docs: number; unreceived_docs: number };
type RItem = { item_id: number; code: string; name: string; unit: string; sell_in_qty: number; sell_in: number; opening: number; received: number; returned: number; sold: number;
  gift: number; sell_out: number; count_diff: number; closing: number; per_day: number; days_cover: number | null };
type ROutlet = { distributor_id: number; distributor_name: string; partner_id: number; code: string; name: string; area_name: string | null; orders: number; sell_out: number;
  items: number; last_delivered: string };

export function DmsNppReportScreen() {
  const [from, setFrom] = useState<string>(monthStart());
  const [to, setTo] = useState<string>(isoToday());
  const [by, setBy] = useState<'distributor' | 'item' | 'outlet'>('distributor');
  const [distId, setDistId] = useState<string | null>(null);
  const [dists] = useLoad<Dist[]>('/dms/distributors');
  const [rows, load] = useLoad<unknown[]>(moduleOn('dms') ? '/dms/npp-report' : null, { from, to, by, ...(distId ? { distributorId: distId } : {}) });
  const distCols = useMemo<Column<RDist>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Nhà phân phối', width: 220 },
    { key: 'sell_in', title: 'Bán vào (chưa thuế)', type: 'money', width: 130, total: true }, { key: 'sell_out', title: 'Bán ra (chưa thuế)', type: 'money', width: 130, total: true },
    { key: 'ratio', title: 'Bán ra / bán vào %', type: 'number', width: 110, decimals: 1, value: (r) => (Number(r.sell_in) > 0 ? (Number(r.sell_out) * 100) / Number(r.sell_in) : null) },
    { key: 'orders', title: 'Đơn đã giao', type: 'number', width: 90, total: true }, { key: 'outlets', title: 'Điểm mua', type: 'number', width: 80, total: true },
    { key: 'open_orders', title: 'Đơn chờ giao (hiện tại)', type: 'number', width: 110, total: true }, { key: 'cancelled', title: 'Đơn huỷ', type: 'number', width: 80, total: true },
    { key: 'received_docs', title: 'Chứng từ đã nhận', type: 'number', width: 100 }, { key: 'unreceived_docs', title: 'Hoá đơn chưa xác nhận nhận', type: 'number', width: 120 },
    { key: 'items_in_stock', title: 'Mặt hàng còn tồn', type: 'number', width: 100 },
  ], []);
  const itemCols = useMemo<Column<RItem>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Tên hàng', width: 200 }, { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'sell_in_qty', title: 'SL bán vào', type: 'number', width: 90, total: true }, { key: 'sell_in', title: 'Bán vào (chưa thuế)', type: 'money', width: 120, total: true },
    { key: 'opening', title: 'Tồn đầu', type: 'number', width: 80, total: true }, { key: 'received', title: 'Nhận', type: 'number', width: 80, total: true },
    { key: 'returned', title: 'Trả đơn vị', type: 'number', width: 80, total: true }, { key: 'sold', title: 'SL bán ra', type: 'number', width: 90, total: true },
    { key: 'gift', title: 'SL tặng', type: 'number', width: 80, total: true }, { key: 'sell_out', title: 'Bán ra (chưa thuế)', type: 'money', width: 120, total: true },
    { key: 'count_diff', title: 'Lệch kiểm kê', type: 'number', width: 90, total: true }, { key: 'closing', title: 'Tồn cuối', type: 'number', width: 80, total: true },
    { key: 'per_day', title: 'Bán ra / ngày', type: 'number', width: 90, decimals: 3 }, { key: 'days_cover', title: 'Đủ bán (ngày)', type: 'number', width: 90, decimals: 1 },
  ], []);
  const outletCols = useMemo<Column<ROutlet>[]>(() => [
    { key: 'distributor_name', title: 'Nhà phân phối', width: 180 }, { key: 'code', title: 'Mã điểm bán', width: 100 }, { key: 'name', title: 'Điểm bán', width: 200 },
    { key: 'area_name', title: 'Khu vực', width: 120 }, { key: 'orders', title: 'Đơn đã giao', type: 'number', width: 90, total: true },
    { key: 'sell_out', title: 'Bán ra (chưa thuế)', type: 'money', width: 130, total: true }, { key: 'items', title: 'Số mặt hàng', type: 'number', width: 90 },
    { key: 'last_delivered', title: 'Giao gần nhất', type: 'date', width: 100 },
  ], []);
  if (!moduleOn('dms')) return off();
  const grid = (key: string) => ({ loading: !rows, storageKey: `sales/dms-npp-report/${key}`, exportName: 'Ban vao ban ra nha phan phoi', emptyText: 'Không có dữ liệu' });
  return (
    <div className="screen">
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={(v) => v && setFrom(v)} id="npp-rp-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={(v) => v && setTo(v)} id="npp-rp-to" /></label></span>
        <label className="tb-field">Xem theo <select className="inp" value={by} onChange={(e) => setBy(e.target.value as typeof by)} data-testid="npp-rp-by">
          <option value="distributor">Nhà phân phối</option><option value="item">Mặt hàng</option><option value="outlet">Điểm bán</option></select></label>
        <label className="tb-field">Nhà phân phối <div style={{ width: 240 }}><Combo value={distId} allowClear options={(dists ?? []).map((d) => ({ value: String(d.id), code: d.code, label: d.name }))}
          onChange={setDistId} id="npp-rp-dist" /></div></label>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      {by === 'distributor' ? <DataGrid key="d" rows={(rows ?? []) as RDist[]} columns={distCols} rowKey={(r) => r.distributor_id} {...grid('distributor')}
          onOpen={(r) => { setDistId(String(r.distributor_id)); setBy('item'); }} />
        : by === 'item' ? <DataGrid key="i" rows={(rows ?? []) as RItem[]} columns={itemCols} rowKey={(r) => r.item_id} {...grid('item')} />
        : <DataGrid key="o" rows={(rows ?? []) as ROutlet[]} columns={outletCols} rowKey={(r) => `${r.distributor_id}-${r.partner_id}`} {...grid('outlet')} />}
      <p className="muted small pad">Bán vào: hoá đơn bán của đơn vị cho nhà phân phối trừ phiếu trả lại / giảm giá, đã ghi sổ, ngày chứng từ trong kỳ. Bán ra: đơn của điểm bán nhà phân phối đã giao
        trong kỳ, theo số thực giao, sau giảm giá. Tồn: theo xác nhận nhận hàng, giao và kiểm kê của nhà phân phối — số lượng để điều hành, không phải sổ sách của đơn vị.
        Nhấp đúp một nhà phân phối để xem theo mặt hàng.</p>
    </div>
  );
}
