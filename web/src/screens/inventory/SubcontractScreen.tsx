import { useEffect, useMemo, useState } from 'react';
import { BookCheck, CheckCircle2, PackageCheck, PackageMinus, PackagePlus, Plus, RefreshCw, RotateCcw, Save, Settings, Trash2, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { takeDrill } from '../../lib/drill';
import { can } from '../../lib/session';
import { useBinStock } from '../../lib/binStock';
import { openVoucher } from '../cash/CashScreens';
import { SerialPickDialog } from '../trade/SerialPickDialog';
import { LotButton, LotPickDialog, splitByLots, type LotPick } from './LotPickDialog';

// ================================================================ Gia công ngoài (161)

const STATUS: Record<string, [string, string]> = { open: ['Đang gia công', 'badge-warn'], closed: ['Đã quyết toán', 'badge-ok'], cancelled: ['Đã huỷ', ''] };
const TREAT: Record<string, string> = { return: 'Nhận lại kho', claim: 'Bắt bồi thường', cost: 'Tính vào giá thành' };
const qty = (v: number | null | undefined) => (v == null ? '' : fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : 3));
const r3 = (v: number) => Math.round(v * 1000) / 1000;

type Norm = { material_id: number; item_code?: string; item_name?: string; unit?: string; per_unit: number };
type OrderLine = {
  id: number; line_no: number; item_id: number; item_code: string; item_name: string; unit: string; track_serial: boolean; quantity: number; fee_price: number;
  note: string | null; received: number; remaining: number; materials: Norm[];
};
type Balance = {
  material_id: number; item_code: string; item_name: string; unit: string; specific: boolean; track_serial: boolean; sent: number; returned: number; consumed: number;
  settled: number; remaining: number; to_send: number;
};
type Transfer = { id: number; direction: 'out' | 'back'; transfer_date: string; note: string | null; voucher_id: number | null; voucher_no: string | null; status: string; summary: string; value: number };
type Receipt = {
  id: number; receipt_no: number; receipt_date: string; note: string | null; warehouse_code: string; out_voucher_id: number | null; out_voucher_no: string | null;
  in_voucher_id: number | null; in_voucher_no: string | null; status: string; fee_voucher_id: number | null; fee_voucher_no: string | null; invoice_received: boolean;
  fee_invoice_no: string | null; cost_voucher_id: number | null; cost_voucher_no: string | null; quantity: number; material_value: number; fee: number; extra: number; value: number;
};
type Settlement = {
  settle_date: string; note: string | null; return_warehouse_code: string | null; claim_account: string | null; return_voucher_id: number | null; return_voucher_no: string | null;
  claim_voucher_id: number | null; claim_voucher_no: string | null; out_voucher_id: number | null; out_voucher_no: string | null; cost_voucher_id: number | null;
  cost_voucher_no: string | null; claim_value: number; cost_value: number; unposted: boolean;
};
type OrderDetail = {
  id: number; order_no: string; order_date: string; due_date: string | null; partner_id: number; warehouse_id: number; finished_warehouse_id: number; fee_item_id: number | null;
  wip_account: string; job_id: number | null; description: string | null; status: string; partner_code: string; partner_name: string; warehouse_code: string;
  warehouse_name: string; finished_warehouse_code: string; fee_item_code: string | null; job_code: string | null; cancel_reason: string | null;
  lines: OrderLine[]; balances: Balance[]; transfers: Transfer[]; receipts: Receipt[]; settlement: Settlement | null;
  settlement_lines: { material_id: number; item_code: string; item_name: string; unit: string; treatment: string; quantity: number }[];
};
type OrderRow = {
  id: number; order_no: string; order_date: string; due_date: string | null; status: string; description: string | null; partner_code: string; partner_name: string;
  warehouse_code: string; finished_warehouse_code: string; lines: number; ordered: number; received: number; receipts: number; transfers: number; fee: number;
  settle_date: string | null; overdue: boolean;
};

/** Nút chọn serial của một dòng: đỏ khi chưa đủ serial bằng số lượng. */
function SerialButton({ serials, quantity, onClick, testId }: { serials: string[]; quantity: number | null; onClick: () => void; testId?: string }) {
  return <button type="button" className={'link-btn small ' + (serials.length === Number(quantity ?? 0) ? 'link' : 'text-err')} title={serials.join(', ') || 'Chọn serial'}
    onClick={onClick} data-testid={testId}>Serial {serials.length}/{qty(quantity ?? 0)}</button>;
}

/** Mặt hàng xuất theo lô (giá đích danh hoặc theo dõi lô). */
const byLot = (i?: { cost_method?: string | null; track_lot?: boolean | null }) => i?.cost_method === 'specific' || !!i?.track_lot;

function useOpts() {
  const items = useCatalog('items');
  const partners = useCatalog('partners');
  const warehouses = useCatalog('warehouses');
  const accounts = useCatalog('accounts');
  const jobs = useCatalog('jobs');
  return useMemo(() => ({
    items,
    stockItems: items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })) as ComboOption[],
    services: items.filter((i) => i.is_active && i.item_type === 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name })) as ComboOption[],
    suppliers: partners.filter((p) => p.is_active && p.is_supplier).map((p) => ({ value: String(p.id), code: p.code, label: p.name })) as ComboOption[],
    partners: partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })) as ComboOption[],
    warehouses,
    ownWh: warehouses.filter((w) => w.is_active && !w.is_subcontract).map((w) => ({ value: String(w.id), code: w.code, label: w.name })) as ComboOption[],
    subWh: (partner: number | null) => warehouses.filter((w) => w.is_active && w.is_subcontract && (!partner || w.partner_id === partner))
      .map((w) => ({ value: String(w.id), code: w.code, label: w.name })) as ComboOption[],
    accounts: accounts.filter((a) => a.is_active).map((a) => ({ value: a.code, label: a.name, disabled: !a.is_detail, sub: a.is_detail ? undefined : 'TK tổng hợp' })) as ComboOption[],
    jobs: jobs.map((j) => ({ value: String(j.id), code: j.code, label: j.name })) as ComboOption[],
  }), [items, partners, warehouses, accounts, jobs]);
}

// ---------------------------------------------------------------- màn chính

export function SubcontractScreen() {
  const [tab, setTab] = useState<'orders' | 'balances'>('orders');
  const [settings, setSettings] = useState(false);
  const [open, setOpen] = useState<number | 'new' | null>(() => takeDrill<{ open?: number }>('inventory/subcontract')?.open ?? null);
  const [reload, setReload] = useState(0);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="sc-tabs">
          {([['orders', 'Lệnh gia công'], ['balances', 'NVL tại bên gia công']] as const).map(([k, t]) => (
            <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{t}</button>
          ))}
        </div>
        <span className="grow" />
        {can('sys.admin') && <button className="btn" onClick={() => setSettings(true)} data-testid="sc-settings"><Settings size={14} /> Tuỳ chọn TK</button>}
      </div>
      {tab === 'orders' && <OrdersTab key={reload} onOpen={setOpen} />}
      {tab === 'balances' && <BalancesTab />}
      {settings && <SettingsDialog onClose={() => setSettings(false)} />}
      {open != null && <OrderDialog id={open === 'new' ? null : open} onClose={() => setOpen(null)}
        onChanged={(id) => { setReload((x) => x + 1); if (id) setOpen(id); }} />}
    </div>
  );
}

function SettingsDialog({ onClose }: { onClose: () => void }) {
  const o = useOpts();
  const [v, setV] = useState<{ wip_account: string | null; claim_account: string | null }>({ wip_account: null, claim_account: null });
  const [err, setErr] = useState('');
  useEffect(() => { get<typeof v>('/subcontract/settings').then(setV, (e) => setErr(errorText(e))); }, []);
  async function save() {
    try { await put('/subcontract/settings', v); toast('Đã lưu tuỳ chọn gia công ngoài.'); onClose(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Tuỳ chọn gia công ngoài" onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">TK tập hợp áp dụng cho lệnh lập từ nay; lệnh đã lập giữ TK lúc lập.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>TK tập hợp chi phí gia công (NVL tiêu hao, phí gia công, chi phí khác → thành phẩm)</span>
          <Combo value={v.wip_account} options={o.accounts} showValue dropdownWidth={420} onChange={(x) => setV({ ...v, wip_account: x })} /></label>
        <label className="fld span3"><span>TK phải thu bồi thường NVL thiếu / hỏng (quyết toán)</span>
          <Combo value={v.claim_account} options={o.accounts} showValue dropdownWidth={420} onChange={(x) => setV({ ...v, claim_account: x })} /></label>
      </div>
      <div className="muted small" style={{ marginTop: 8 }}>
        Kho tại bên gia công khai ở danh mục Kho (đánh dấu "Kho tại bên gia công", chọn bên gia công). TK kho của kho này: để trống giữ TK kho của NVL (152…),
        hoặc chọn TK riêng (vd 154) theo quy định của đơn vị.
      </div>
    </Dialog>
  );
}

function OrdersTab({ onOpen }: { onOpen: (id: number | 'new') => void }) {
  const [status, setStatus] = useState<'open' | 'closed' | 'cancelled' | 'all'>('open');
  const [rows, setRows] = useState<OrderRow[]>([]);
  const [loading, setLoading] = useState(false);
  function load() {
    setLoading(true);
    get<OrderRow[]>('/subcontract/orders', { status: status === 'all' ? undefined : status }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [status]);
  const columns = useMemo<Column<OrderRow>[]>(() => [
    { key: 'order_no', title: 'Số lệnh', width: 110 },
    { key: 'order_date', title: 'Ngày lệnh', type: 'date', width: 88 },
    { key: 'due_date', title: 'Phải trả', type: 'date', width: 88, cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'partner_name', title: 'Bên gia công', width: 200 },
    { key: 'warehouse_code', title: 'Kho tại bên GC', width: 100 },
    { key: 'description', title: 'Diễn giải', width: 220 },
    { key: 'ordered', title: 'SL đặt', type: 'number', decimals: 3, width: 80, total: true },
    { key: 'received', title: 'Đã nhận', type: 'number', decimals: 3, width: 80, total: true },
    { key: 'fee', title: 'Phí gia công', type: 'money', width: 108, total: true },
    { key: 'receipts', title: 'Lần nhận', type: 'number', width: 64 },
    { key: 'status', title: 'Trạng thái', width: 110, render: (r) => <span className={`badge ${STATUS[r.status]?.[1] ?? ''}`}>{STATUS[r.status]?.[0] ?? r.status}</span> },
    { key: 'settle_date', title: 'Quyết toán', type: 'date', width: 88 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <div className="seg" data-testid="sc-status">
          {([['open', 'Đang gia công'], ['closed', 'Đã quyết toán'], ['cancelled', 'Đã huỷ'], ['all', 'Tất cả']] as const).map(([k, t]) => (
            <button key={k} className={status === k ? 'on' : ''} onClick={() => setStatus(k)}>{t}</button>
          ))}
        </div>
        <span className="grow" />
        {can('subcontract.edit') && <button className="btn btn-primary" onClick={() => onOpen('new')} data-testid="sc-new"><Plus size={14} /> Lập lệnh</button>}
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Giao NVL bằng phiếu chuyển kho sang kho tại bên gia công; mỗi lần nhận thành phẩm lập phiếu xuất NVL tiêu hao (Nợ TK tập hợp), hoá đơn phí gia công chưa nhận
        hoá đơn (thuế ghi khi nhận hoá đơn ở Nhận hoá đơn), phiếu kế toán chi phí khác và phiếu nhập thành phẩm = NVL + phí + chi phí. Quyết toán xử lý NVL còn ở bên gia công.
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => onOpen(r.id)} storageKey="subcontract-orders"
        exportName="Lenh gia cong" emptyText="Không có lệnh gia công" />
    </>
  );
}

// ---------------------------------------------------------------- lệnh

type LineForm = { id: number | null; item_id: number | null; quantity: number | null; fee_price: number | null; note: string; materials: Norm[] };
type OrderForm = {
  order_date: string | null; due_date: string | null; partner_id: number | null; warehouse_id: number | null; finished_warehouse_id: number | null;
  fee_item_id: number | null; wip_account: string | null; job_id: number | null; description: string; lines: LineForm[];
};

function OrderDialog({ id, onClose, onChanged }: { id: number | null; onClose: () => void; onChanged: (id?: number) => void }) {
  const o = useOpts();
  const [d, setD] = useState<OrderDetail | null>(null);
  const [f, setF] = useState<OrderForm>({ order_date: isoToday(), due_date: null, partner_id: null, warehouse_id: null, finished_warehouse_id: null, fee_item_id: null,
    wip_account: null, job_id: null, description: '', lines: [] });
  const [tab, setTab] = useState<'lines' | 'balances' | 'transfers' | 'receipts' | 'settlement'>('lines');
  const [err, setErr] = useState('');
  const [normFor, setNormFor] = useState<number | null>(null);
  const [transfer, setTransfer] = useState<'out' | 'back' | null>(null);
  const [receipt, setReceipt] = useState<number | 'new' | null>(null);
  const [settling, setSettling] = useState(false);
  function load(x?: number) {
    const oid = x ?? id;
    if (oid == null) return;
    get<OrderDetail>(`/subcontract/orders/${oid}`).then((r) => {
      setD(r);
      setF({ order_date: r.order_date.slice(0, 10), due_date: r.due_date?.slice(0, 10) ?? null, partner_id: r.partner_id, warehouse_id: r.warehouse_id,
        finished_warehouse_id: r.finished_warehouse_id, fee_item_id: r.fee_item_id, wip_account: r.wip_account, job_id: r.job_id, description: r.description ?? '',
        lines: r.lines.map((l) => ({ id: l.id, item_id: l.item_id, quantity: l.quantity, fee_price: l.fee_price, note: l.note ?? '', materials: l.materials })) });
    }, (e) => setErr(errorText(e)));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => load(), [id]);
  useEffect(() => {
    if (id == null && !f.wip_account) get<{ wip_account: string }>('/subcontract/settings').then((s) => setF((x) => ({ ...x, wip_account: x.wip_account ?? s.wip_account })), () => undefined);
  }, [id, f.wip_account]);
  const isOpen = !d || d.status === 'open';
  const editable = isOpen && can('subcontract.edit');
  const used = !!d && (d.transfers.length > 0 || d.receipts.length > 0);
  const itemOf = (iid: number | null) => o.items.find((i) => i.id === iid);
  async function pickItem(k: number, iid: number | null) {
    const lines = f.lines.map((l, j) => (j === k ? { ...l, item_id: iid, materials: [] } : l));
    setF({ ...f, lines });
    if (iid) {
      try {
        const bom = await get<Norm[]>(`/subcontract/bom/${iid}`, { date: f.order_date });
        setF((x) => ({ ...x, lines: x.lines.map((l, j) => (j === k ? { ...l, materials: bom } : l)) }));
      } catch (e) { setErr(errorText(e)); }
    }
  }
  function body() {
    return { ...f, partner_id: f.partner_id ?? 0, warehouse_id: f.warehouse_id ?? 0, finished_warehouse_id: f.finished_warehouse_id ?? 0, description: f.description.trim() || null,
      lines: f.lines.map((l) => ({ id: l.id, item_id: l.item_id ?? 0, quantity: l.quantity ?? 0, fee_price: l.fee_price ?? 0, note: l.note.trim() || null,
        materials: l.materials.map((m) => ({ material_id: m.material_id, per_unit: m.per_unit })) })) };
  }
  async function save() {
    try {
      if (id == null && !d) {
        const r = await post<{ id: number; order_no: string }>('/subcontract/orders', body());
        toast(`Đã lập lệnh ${r.order_no}.`);
        onChanged(r.id);
      } else {
        await put(`/subcontract/orders/${d!.id}`, body());
        toast('Đã lưu lệnh.'); setErr(''); load(d!.id); onChanged();
      }
    } catch (e) { setErr(errorText(e)); }
  }
  async function act(fn: () => Promise<unknown>, msg: string) {
    try { await fn(); toast(msg); setErr(''); load(d?.id); onChanged(); } catch (e) { setErr(errorText(e)); }
  }
  /** Ghi sổ cả bộ phiếu nháp của một lần giao / nhận / quyết toán (máy chủ ghi đúng thứ tự trong một giao dịch). */
  const postBtn = (vid: number | null) => (vid && can('voucher.post')
    ? <button className="link-btn" data-testid={`sc-post-${vid}`} onClick={() => void act(() => post(`/trade-vouchers/${vid}/post`), 'Đã ghi sổ.')}><BookCheck size={13} /> Ghi sổ</button> : null);
  const vno = (type: string, vid: number | null, no: string | null) => (vid && no ? <span className="link" onClick={() => openVoucher(type, vid)}>{no}</span> : '');
  return (
    <Dialog title={d ? `Lệnh gia công ${d.order_no} — ${d.partner_name}` : 'Lập lệnh gia công'} onClose={onClose} width={1200}
      footer={<>
        {err ? <div className="form-error grow" data-testid="sc-err">{err}</div>
          : <span className="muted small grow">{d ? `${STATUS[d.status][0]}${d.status === 'cancelled' ? `: ${d.cancel_reason ?? ''}` : ''}` : 'Lệnh mới — định mức NVL lấy theo định mức mặt hàng, sửa được'}</span>}
        {d && d.status === 'open' && can('subcontract.edit') && <>
          <button className="btn" onClick={() => setTransfer('out')} data-testid="sc-dispatch"><PackageMinus size={14} /> Giao NVL</button>
          <button className="btn" onClick={() => setTransfer('back')}><RotateCcw size={14} /> Nhận lại NVL</button>
          <button className="btn" onClick={() => setReceipt('new')} data-testid="sc-receive"><PackagePlus size={14} /> Nhận thành phẩm</button>
        </>}
        {d && d.status === 'open' && can('subcontract.approve') && <button className="btn" onClick={() => setSettling(true)} data-testid="sc-settle"><CheckCircle2 size={14} /> Quyết toán</button>}
        {d && d.status === 'closed' && can('subcontract.approve') && (
          <button className="btn" onClick={async () => { if (await confirmDialog(`Huỷ quyết toán lệnh ${d.order_no}? Chứng từ quyết toán sẽ bị xoá, lệnh mở lại.`)) await act(() => del(`/subcontract/orders/${d.id}/settle`), 'Đã huỷ quyết toán.'); }} data-testid="sc-unsettle">
            <RotateCcw size={14} /> Huỷ quyết toán</button>)}
        {d && d.status === 'open' && can('subcontract.edit') && d.receipts.length === 0 && (
          <button className="btn" onClick={async () => { const reason = window.prompt('Lý do huỷ lệnh'); if (reason) await act(() => post(`/subcontract/orders/${d.id}/cancel`, { reason }), 'Đã huỷ lệnh.'); }}>
            <XCircle size={14} /> Huỷ lệnh</button>)}
        {d && d.status === 'open' && can('subcontract.edit') && !used && (
          <button className="btn" onClick={async () => { if (await confirmDialog(`Xoá lệnh ${d.order_no}?`)) { try { await del(`/subcontract/orders/${d.id}`); toast('Đã xoá lệnh.'); onChanged(); onClose(); } catch (e) { setErr(errorText(e)); } } }}>
            <Trash2 size={14} /> Xoá</button>)}
        {d && d.status === 'cancelled' && can('subcontract.edit') && <button className="btn" onClick={() => void act(() => post(`/subcontract/orders/${d.id}/reopen`, {}), 'Đã mở lại lệnh.')}><RotateCcw size={14} /> Mở lại</button>}
        {editable && <button className="btn btn-primary" onClick={save} data-testid="sc-save"><Save size={14} /> {d ? 'Lưu' : 'Lập lệnh'}</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
      </>}>
      <div className="form-grid">
        <label className="fld span2"><span>Bên gia công<i className="req">*</i></span>
          <Combo value={f.partner_id ? String(f.partner_id) : null} options={o.suppliers} disabled={!editable || used} dropdownWidth={420}
            onChange={(x) => { const p = x ? Number(x) : null; const subs = o.subWh(p); setF({ ...f, partner_id: p, warehouse_id: subs.length === 1 ? Number(subs[0].value) : null }); }} /></label>
        <label className="fld"><span>Kho tại bên gia công<i className="req">*</i></span>
          <Combo value={f.warehouse_id ? String(f.warehouse_id) : null} options={o.subWh(f.partner_id)} disabled={!editable || used} dropdownWidth={360}
            placeholder={f.partner_id && o.subWh(f.partner_id).length === 0 ? 'Chưa có kho — khai ở danh mục Kho' : undefined}
            onChange={(x) => setF({ ...f, warehouse_id: x ? Number(x) : null })} /></label>
        <label className="fld"><span>Kho nhận thành phẩm<i className="req">*</i></span>
          <Combo value={f.finished_warehouse_id ? String(f.finished_warehouse_id) : null} options={o.ownWh} disabled={!editable} dropdownWidth={360}
            onChange={(x) => setF({ ...f, finished_warehouse_id: x ? Number(x) : null })} /></label>
        <label className="fld"><span>Ngày lệnh</span><DateInput value={f.order_date} disabled={!editable} onChange={(x) => setF({ ...f, order_date: x })} /></label>
        <label className="fld"><span>Ngày phải trả hàng</span><DateInput value={f.due_date} disabled={!editable} onChange={(x) => setF({ ...f, due_date: x })} /></label>
        <label className="fld span2"><span>Dịch vụ phí gia công</span>
          <Combo value={f.fee_item_id ? String(f.fee_item_id) : null} options={o.services} allowClear disabled={!editable} dropdownWidth={360}
            onChange={(x) => setF({ ...f, fee_item_id: x ? Number(x) : null })} /></label>
        <label className="fld"><span>TK tập hợp</span>
          <Combo value={f.wip_account} options={o.accounts} showValue disabled={!editable || used} dropdownWidth={420} onChange={(x) => setF({ ...f, wip_account: x })} /></label>
        <label className="fld"><span>Vụ việc</span>
          <Combo value={f.job_id ? String(f.job_id) : null} options={o.jobs} allowClear disabled={!editable} dropdownWidth={360} onChange={(x) => setF({ ...f, job_id: x ? Number(x) : null })} /></label>
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={f.description} disabled={!editable} maxLength={1000}
          onChange={(e) => setF({ ...f, description: e.target.value })} data-testid="sc-desc" /></label>
      </div>
      <div className="seg" style={{ margin: '8px 0 6px' }} data-testid="sc-dtabs">
        <button className={tab === 'lines' ? 'on' : ''} onClick={() => setTab('lines')}>Thành phẩm ({f.lines.length})</button>
        {d && <button className={tab === 'balances' ? 'on' : ''} onClick={() => setTab('balances')}>NVL của lệnh ({d.balances.length})</button>}
        {d && <button className={tab === 'transfers' ? 'on' : ''} onClick={() => setTab('transfers')}>Giao / nhận lại NVL ({d.transfers.length})</button>}
        {d && <button className={tab === 'receipts' ? 'on' : ''} onClick={() => setTab('receipts')}>Lần nhận thành phẩm ({d.receipts.length})</button>}
        {d?.settlement && <button className={tab === 'settlement' ? 'on' : ''} onClick={() => setTab('settlement')}>Quyết toán</button>}
      </div>
      <div style={{ height: 300, overflow: 'auto' }}>
        {tab === 'lines' && <>
          <table className="lines-table" data-testid="sc-lines">
            <thead><tr><th style={{ width: 30 }}>#</th><th style={{ width: 260 }}>Thành phẩm</th><th style={{ width: 100 }}>SL đặt</th><th style={{ width: 120 }}>Đơn giá phí</th>
              <th>Định mức NVL / 1 thành phẩm</th>{d && <th style={{ width: 90 }}>Đã nhận</th>}<th style={{ width: 160 }}>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
            <tbody>
              {f.lines.map((l, k) => {
                const dl = d?.lines.find((x) => x.id === l.id);
                return (
                  <tr key={k}>
                    <td className="num">{k + 1}</td>
                    <td><Combo value={l.item_id ? String(l.item_id) : null} options={o.stockItems} disabled={!editable || (dl?.received ?? 0) > 0} dropdownWidth={420}
                      onChange={(x) => void pickItem(k, x ? Number(x) : null)} /></td>
                    <td><MoneyInput value={l.quantity} decimals={3} disabled={!editable} onChange={(x) => setF({ ...f, lines: f.lines.map((y, j) => (j === k ? { ...y, quantity: x } : y)) })} /></td>
                    <td><MoneyInput value={l.fee_price} decimals={2} disabled={!editable} onChange={(x) => setF({ ...f, lines: f.lines.map((y, j) => (j === k ? { ...y, fee_price: x } : y)) })} /></td>
                    <td><span className={editable ? 'link' : ''} onClick={() => editable && setNormFor(k)} data-testid={`sc-norm-${k}`}>
                      {l.materials.length === 0 ? (editable ? 'Không có NVL — bấm để khai' : 'Không có NVL')
                        : l.materials.map((m) => `${m.item_code ?? itemOf(m.material_id)?.code ?? m.material_id} ${qty(m.per_unit)}`).join(' · ')}</span></td>
                    {d && <td className="num">{qty(dl?.received)}</td>}
                    <td><input className="inp" value={l.note} disabled={!editable} onChange={(e) => setF({ ...f, lines: f.lines.map((y, j) => (j === k ? { ...y, note: e.target.value } : y)) })} /></td>
                    <td>{editable && !(dl && dl.received > 0) && <button className="icon-btn" title="Xoá dòng" onClick={() => setF({ ...f, lines: f.lines.filter((_, j) => j !== k) })}><Trash2 size={14} /></button>}</td>
                  </tr>
                );
              })}
              {f.lines.length === 0 && <tr><td colSpan={8} className="muted small">Chưa có thành phẩm.</td></tr>}
            </tbody>
          </table>
          {editable && <div style={{ marginTop: 6 }}>
            <button className="btn" onClick={() => setF({ ...f, lines: [...f.lines, { id: null, item_id: null, quantity: null, fee_price: 0, note: '', materials: [] }] })} data-testid="sc-add-line">
              <Plus size={14} /> Thêm thành phẩm</button></div>}
        </>}
        {tab === 'balances' && d && (
          <table className="lines-table" data-testid="sc-balances">
            <thead><tr><th>NVL</th><th style={{ width: 60 }}>ĐVT</th><th style={{ width: 90 }}>Đã giao</th><th style={{ width: 90 }}>Nhận lại</th><th style={{ width: 90 }}>Tiêu hao</th>
              <th style={{ width: 90 }}>Quyết toán</th><th style={{ width: 100 }}>Còn ở bên GC</th><th style={{ width: 100 }}>Còn phải giao</th></tr></thead>
            <tbody>{d.balances.map((b) => (
              <tr key={b.material_id}><td>{b.item_code} — {b.item_name}</td><td>{b.unit}</td><td className="num">{qty(b.sent)}</td><td className="num">{qty(b.returned)}</td>
                <td className="num">{qty(b.consumed)}</td><td className="num">{qty(b.settled)}</td><td className="num"><b>{qty(b.remaining)}</b></td><td className="num">{qty(b.to_send)}</td></tr>))}
              {d.balances.length === 0 && <tr><td colSpan={8} className="muted small">Lệnh không có NVL.</td></tr>}
            </tbody>
          </table>)}
        {tab === 'transfers' && d && (
          <table className="lines-table" data-testid="sc-transfers">
            <thead><tr><th style={{ width: 88 }}>Ngày</th><th style={{ width: 120 }}>Loại</th><th style={{ width: 110 }}>Phiếu chuyển kho</th><th>NVL</th><th style={{ width: 110 }}>Giá trị</th><th style={{ width: 36 }} /></tr></thead>
            <tbody>{d.transfers.map((t) => (
              <tr key={t.id}><td>{fmtDate(t.transfer_date)}</td><td>{t.direction === 'out' ? 'Giao NVL' : 'Nhận lại NVL'}</td><td>{vno('CK', t.voucher_id, t.voucher_no)}{t.status === 'draft' ? <> (nháp) {postBtn(t.voucher_id)}</> : ''}</td>
                <td>{t.summary}</td><td className="num">{fmtMoney(t.value)}</td>
                <td>{isOpen && can('subcontract.edit') && <button className="icon-btn" title="Xoá lần giao / nhận" onClick={async () => {
                  if (await confirmDialog(`Xoá ${t.direction === 'out' ? 'lần giao' : 'lần nhận lại'} ${t.voucher_no ?? ''}? Phiếu chuyển kho sẽ bị xoá.`)) await act(() => del(`/subcontract/transfers/${t.id}`), 'Đã xoá.');
                }}><Trash2 size={14} /></button>}</td></tr>))}
              {d.transfers.length === 0 && <tr><td colSpan={6} className="muted small">Chưa giao NVL.</td></tr>}
            </tbody>
          </table>)}
        {tab === 'receipts' && d && (
          <table className="lines-table" data-testid="sc-receipts">
            <thead><tr><th style={{ width: 40 }}>Lần</th><th style={{ width: 88 }}>Ngày</th><th style={{ width: 80 }}>SL</th><th style={{ width: 104 }}>Phiếu nhập</th><th style={{ width: 104 }}>Xuất NVL</th>
              <th style={{ width: 150 }}>Hoá đơn phí</th><th style={{ width: 100 }}>Chi phí khác</th><th style={{ width: 104 }}>NVL</th><th style={{ width: 100 }}>Phí</th><th style={{ width: 90 }}>Chi phí</th>
              <th style={{ width: 110 }}>Giá trị nhập</th><th style={{ width: 36 }} /></tr></thead>
            <tbody>{d.receipts.map((r) => (
              <tr key={r.id}><td className="num"><span className="link" onClick={() => setReceipt(r.id)}>{r.receipt_no}</span></td><td>{fmtDate(r.receipt_date)}</td><td className="num">{qty(r.quantity)}</td>
                <td>{vno('NK', r.in_voucher_id, r.in_voucher_no)}{r.status === 'draft' ? <> (nháp) {postBtn(r.in_voucher_id)}</> : ''}</td><td>{vno('XK', r.out_voucher_id, r.out_voucher_no)}</td>
                <td>{vno('MH', r.fee_voucher_id, r.fee_voucher_no)}{r.fee_voucher_id ? (r.invoice_received ? ` · HĐ ${r.fee_invoice_no}` : ' · chờ hoá đơn') : ''}</td>
                <td>{vno('PK', r.cost_voucher_id, r.cost_voucher_no)}</td>
                <td className="num">{fmtMoney(r.material_value)}</td><td className="num">{fmtMoney(r.fee)}</td><td className="num">{fmtMoney(r.extra)}</td><td className="num"><b>{fmtMoney(r.value)}</b></td>
                <td>{isOpen && can('subcontract.edit') && <button className="icon-btn" title="Xoá lần nhận" onClick={async () => {
                  if (await confirmDialog(`Xoá lần nhận ${r.receipt_no}? Phiếu nhập, phiếu xuất NVL, hoá đơn phí, phiếu chi phí của lần nhận sẽ bị xoá.`)) await act(() => del(`/subcontract/receipts/${r.id}`), 'Đã xoá lần nhận.');
                }}><Trash2 size={14} /></button>}</td></tr>))}
              {d.receipts.length === 0 && <tr><td colSpan={12} className="muted small">Chưa nhận thành phẩm.</td></tr>}
            </tbody>
          </table>)}
        {tab === 'settlement' && d?.settlement && (
          <div data-testid="sc-settlement">
            <div className="check-strip" style={{ marginBottom: 8 }}>
              Quyết toán ngày {fmtDate(d.settlement.settle_date)}{d.settlement.note ? ` — ${d.settlement.note}` : ''}
              {d.settlement.return_voucher_id ? <> · nhận lại về {d.settlement.return_warehouse_code}: {vno('CK', d.settlement.return_voucher_id, d.settlement.return_voucher_no)}</> : ''}
              {d.settlement.claim_voucher_id ? <> · bồi thường Nợ {d.settlement.claim_account} {fmtMoney(d.settlement.claim_value)}: {vno('XK', d.settlement.claim_voucher_id, d.settlement.claim_voucher_no)}</> : ''}
              {d.settlement.out_voucher_id ? <> · tính vào giá thành {fmtMoney(d.settlement.cost_value)}: {vno('XK', d.settlement.out_voucher_id, d.settlement.out_voucher_no)}
                {d.settlement.cost_voucher_id ? <> + {vno('CP', d.settlement.cost_voucher_id, d.settlement.cost_voucher_no)}</> : ''}</> : ''}
              {d.settlement.unposted && <> · phiếu nháp, chưa ghi sổ {postBtn(d.settlement.return_voucher_id ?? d.settlement.claim_voucher_id ?? d.settlement.out_voucher_id)}</>}
            </div>
            <table className="lines-table">
              <thead><tr><th>NVL</th><th style={{ width: 60 }}>ĐVT</th><th style={{ width: 160 }}>Xử lý</th><th style={{ width: 100 }}>Số lượng</th></tr></thead>
              <tbody>{d.settlement_lines.map((l, k) => <tr key={k}><td>{l.item_code} — {l.item_name}</td><td>{l.unit}</td><td>{TREAT[l.treatment]}</td><td className="num">{qty(l.quantity)}</td></tr>)}
                {d.settlement_lines.length === 0 && <tr><td colSpan={4} className="muted small">Không còn NVL ở bên gia công khi quyết toán.</td></tr>}</tbody>
            </table>
          </div>)}
      </div>
      {normFor != null && f.lines[normFor] && <NormDialog line={f.lines[normFor]} onClose={() => setNormFor(null)}
        onSave={(m) => { setF({ ...f, lines: f.lines.map((y, j) => (j === normFor ? { ...y, materials: m } : y)) }); setNormFor(null); }} />}
      {transfer && d && <TransferDialog order={d} direction={transfer} onClose={() => setTransfer(null)} onDone={() => { setTransfer(null); setTab('transfers'); load(d.id); onChanged(); }} />}
      {receipt != null && d && <ReceiptDialog order={d} id={receipt === 'new' ? null : receipt} onClose={() => setReceipt(null)}
        onDone={() => { setReceipt(null); setTab('receipts'); load(d.id); onChanged(); }} />}
      {settling && d && <SettleDialog order={d} onClose={() => setSettling(false)} onDone={() => { setSettling(false); setTab('settlement'); load(d.id); onChanged(); }} />}
    </Dialog>
  );
}

function NormDialog({ line, onClose, onSave }: { line: LineForm; onClose: () => void; onSave: (m: Norm[]) => void }) {
  const o = useOpts();
  const [rows, setRows] = useState<Norm[]>(line.materials.length ? line.materials : [{ material_id: 0, per_unit: 0 }]);
  return (
    <Dialog title="Định mức NVL cho một thành phẩm (đã gồm hao hụt)" onClose={onClose} width={640}
      footer={<><span className="muted small grow">Định mức chỉ dùng làm số đề xuất khi giao NVL / nhận thành phẩm — tiêu hao thực tế sửa ở lần nhận.</span>
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => onSave(rows.filter((r) => r.material_id && r.per_unit).map((r) => ({ ...r, item_code: o.items.find((i) => i.id === r.material_id)?.code })))} data-testid="sc-norm-ok">Đồng ý</button></>}>
      <table className="lines-table">
        <thead><tr><th>NVL</th><th style={{ width: 140 }}>Định mức</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>{rows.map((r, k) => (
          <tr key={k}>
            <td><Combo value={r.material_id ? String(r.material_id) : null} options={o.stockItems.filter((x) => Number(x.value) !== line.item_id)} dropdownWidth={420}
              onChange={(x) => setRows(rows.map((y, j) => (j === k ? { ...y, material_id: x ? Number(x) : 0 } : y)))} /></td>
            <td><MoneyInput value={r.per_unit} decimals={6} onChange={(x) => setRows(rows.map((y, j) => (j === k ? { ...y, per_unit: x ?? 0 } : y)))} /></td>
            <td><button className="icon-btn" onClick={() => setRows(rows.filter((_, j) => j !== k))}><Trash2 size={14} /></button></td>
          </tr>))}</tbody>
      </table>
      <button className="btn" style={{ marginTop: 6 }} onClick={() => setRows([...rows, { material_id: 0, per_unit: 0 }])}><Plus size={14} /> Thêm NVL</button>
    </Dialog>
  );
}

// ---------------------------------------------------------------- giao / nhận lại NVL

function TransferDialog({ order, direction, onClose, onDone }: { order: OrderDetail; direction: 'out' | 'back'; onClose: () => void; onDone: () => void }) {
  const o = useOpts();
  const [date, setDate] = useState<string | null>(isoToday());
  const [wh, setWh] = useState<number | null>(order.finished_warehouse_id);
  const [postIt, setPostIt] = useState(can('voucher.post'));
  const [note, setNote] = useState('');
  const [rows, setRows] = useState<{ item_id: number | null; quantity: number | null; serials: string[]; bin_id: number | null; lots: LotPick[] }[]>(() => {
    const init = order.balances.filter((b) => (direction === 'out' ? b.to_send : b.remaining) > 0)
      .map((b) => ({ item_id: b.material_id as number | null, quantity: (direction === 'out' ? b.to_send : b.remaining) as number | null, serials: [] as string[], bin_id: null as number | null, lots: [] as LotPick[] }));
    return init.length ? init : [{ item_id: null, quantity: null, serials: [], bin_id: null, lots: [] }];
  });
  const [serialOf, setSerialOf] = useState<number | null>(null);
  const bs = useBinStock(date);
  const hasBins = bs.whHasBins(wh);
  const isSerial = (id: number | null) => !!id && !!o.items.find((i) => i.id === id)?.track_serial;
  const anySerial = rows.some((r) => isSerial(r.item_id));
  const itemOf = (id: number | null) => o.items.find((i) => i.id === id);
  const [lotOf, setLotOf] = useState<number | null>(null);
  const anyLot = rows.some((r) => byLot(itemOf(r.item_id)));
  const set = (k: number, p: Partial<(typeof rows)[number]>) => setRows(rows.map((y, j) => (j === k ? { ...y, ...p } : y)));
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function save() {
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string }>(`/subcontract/orders/${order.id}/transfers`, { direction, date, warehouse_id: wh ?? 0, note: note.trim() || null, post: postIt,
        lines: rows.filter((x) => x.item_id && x.quantity).flatMap((x) => splitByLots(itemOf(x.item_id)?.code ?? '', x.quantity!, isSerial(x.item_id) ? x.serials : [], x.lots)
          .map((p) => ({ item_id: x.item_id, ...p, ...(direction === 'out' ? { bin_id: hasBins ? x.bin_id : null } : { to_bin_id: hasBins ? x.bin_id : null }) }))) });
      toast(`Đã lập phiếu chuyển kho ${r.voucher_no}.`);
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const bal = (m: number | null) => order.balances.find((b) => b.material_id === m);
  return (
    <Dialog title={direction === 'out' ? `Giao NVL cho ${order.partner_name} — lệnh ${order.order_no}` : `Nhận lại NVL từ ${order.partner_name} — lệnh ${order.order_no}`} onClose={onClose} width={820}
      footer={<>{err ? <div className="form-error grow" data-testid="sc-tr-err">{err}</div> : <span className="muted small grow">Lập phiếu chuyển kho {direction === 'out' ? `sang kho ${order.warehouse_code}` : `từ kho ${order.warehouse_code}`}; hàng theo lô không chọn lô thì tự lấy lô nhập trước.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save} data-testid="sc-tr-save">Lập phiếu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>{direction === 'out' ? 'Kho xuất NVL' : 'Kho nhận lại NVL'}</span>
          <Combo value={wh ? String(wh) : null} options={o.ownWh} dropdownWidth={360} onChange={(x) => {
            setWh(x ? Number(x) : null);
            // Đổi kho: vị trí (và serial, lô khi giao đi) thuộc kho cũ không còn đúng.
            setRows(rows.map((y) => ({ ...y, bin_id: null, serials: direction === 'out' ? [] : y.serials, lots: direction === 'out' ? [] : y.lots })));
          }} /></label>
        <label className="fld"><span>Ghi sổ</span><input type="checkbox" checked={postIt} disabled={!can('voucher.post')} onChange={(e) => setPostIt(e.target.checked)} /></label>
        <label className="fld span4"><span>Diễn giải</span><input className="inp" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <table className="lines-table" style={{ marginTop: 8 }} data-testid="sc-tr-lines">
        <thead><tr><th>NVL</th><th style={{ width: 120 }}>{direction === 'out' ? 'Còn phải giao' : 'Còn ở bên GC'}</th><th style={{ width: 130 }}>Số lượng</th>
          {anyLot && <th style={{ width: 130 }}>Lô</th>}{anySerial && <th style={{ width: 100 }}>Serial</th>}{hasBins && <th style={{ width: 170 }}>{direction === 'out' ? 'Lấy ở vị trí' : 'Để vào vị trí'}</th>}<th style={{ width: 36 }} /></tr></thead>
        <tbody>{rows.map((r, k) => (
          <tr key={k}>
            <td><Combo value={r.item_id ? String(r.item_id) : null} options={o.stockItems} dropdownWidth={420} onChange={(x) => set(k, { item_id: x ? Number(x) : null, serials: [], bin_id: null, lots: [] })} /></td>
            <td className="num">{qty(direction === 'out' ? bal(r.item_id)?.to_send : bal(r.item_id)?.remaining)}</td>
            <td><MoneyInput value={r.quantity} decimals={3} onChange={(x) => set(k, { quantity: x })} /></td>
            {anyLot && <td>{byLot(itemOf(r.item_id)) ? <LotButton lots={r.lots} quantity={r.quantity} onClick={() => setLotOf(k)} testId={`sc-tr-lot-${k}`} /> : <span className="muted small">—</span>}</td>}
            {anySerial && <td>{isSerial(r.item_id) ? <SerialButton serials={r.serials} quantity={r.quantity} onClick={() => setSerialOf(k)} testId={`sc-tr-serial-${k}`} /> : <span className="muted small">—</span>}</td>}
            {hasBins && <td><Combo value={r.bin_id ? String(r.bin_id) : null} options={bs.options(wh, r.item_id, r.bin_id)} showValue allowClear dropdownWidth={300}
              placeholder="Vị trí…" onChange={(x) => set(k, { bin_id: x ? Number(x) : null })} /></td>}
            <td><button className="icon-btn" onClick={() => setRows(rows.filter((_, j) => j !== k))}><Trash2 size={14} /></button></td>
          </tr>))}</tbody>
      </table>
      <button className="btn" style={{ marginTop: 6 }} onClick={() => setRows([...rows, { item_id: null, quantity: null, serials: [], bin_id: null, lots: [] }])}><Plus size={14} /> Thêm NVL</button>
      {lotOf != null && rows[lotOf]?.item_id && (
        <LotPickDialog itemId={rows[lotOf].item_id!} itemLabel={itemOf(rows[lotOf].item_id)?.code ?? ''} warehouseId={direction === 'out' ? wh : order.warehouse_id} date={date}
          voucherId={null} quantity={Number(rows[lotOf].quantity ?? 0)} value={rows[lotOf].lots} onClose={() => setLotOf(null)}
          onOk={(l) => { set(lotOf, { lots: l }); setLotOf(null); }} />)}
      {serialOf != null && rows[serialOf]?.item_id && (
        <SerialPickDialog itemId={rows[serialOf].item_id!} itemLabel={o.items.find((i) => i.id === rows[serialOf].item_id)?.code ?? ''} mode="out"
          warehouseId={direction === 'out' ? wh : order.warehouse_id} date={date} voucherId={null} partnerId={null} quantity={Number(rows[serialOf].quantity ?? 0)}
          value={rows[serialOf].serials} onClose={() => setSerialOf(null)} onOk={(s) => { set(serialOf, { serials: s }); setSerialOf(null); }} />)}
    </Dialog>
  );
}

// ---------------------------------------------------------------- lần nhận thành phẩm

type Use = { material_id: number; quantity: number | null; serials: string[]; lots: LotPick[] };
type RLine = { order_line_id: number; quantity: number | null; fee_amount: number | null; fee_edited: boolean; lot_no: string; expiry_date: string | null; bin_id: number | null; serials: string; materials: Use[]; mat_edited: boolean };
type CostForm = { description: string; account: string | null; partner_id: number | null; amount: number | null };
type ReceiptDetail = {
  id: number; receipt_no: number; receipt_date: string; warehouse_id: number; note: string | null; post: boolean;
  lines: { id: number; line_no: number; order_line_id: number; quantity: number; fee_amount: number; lot_no: string | null; expiry_date: string | null; bin_id: number | null; serials: string[]; unit_cost: number | null; value: number | null }[];
  materials: { receipt_line_id: number; material_id: number; quantity: number; serials: string[]; lot: string | null; source_line_id: number | null; source_opening_id: number | null;
    cost_amount: number | null }[];
  costs: { description: string | null; account: string; partner_id: number | null; amount: number }[];
};

function ReceiptDialog({ order, id, onClose, onDone }: { order: OrderDetail; id: number | null; onClose: () => void; onDone: () => void }) {
  const o = useOpts();
  const lineOf = (lid: number) => order.lines.find((l) => l.id === lid)!;
  const normUses = (lid: number, q: number | null): Use[] => lineOf(lid).materials.map((m) => ({ material_id: m.material_id, quantity: r3(m.per_unit * (q ?? 0)), serials: [], lots: [] }));
  const [date, setDate] = useState<string | null>(isoToday());
  const [wh, setWh] = useState<number | null>(order.finished_warehouse_id);
  const [note, setNote] = useState('');
  const [postIt, setPostIt] = useState(can('voucher.post'));
  const [lines, setLines] = useState<RLine[]>(() => order.lines.filter((l) => l.remaining > 0).map((l) => ({
    order_line_id: l.id, quantity: l.remaining, fee_amount: Math.round(l.remaining * l.fee_price), fee_edited: false, lot_no: '', expiry_date: null, bin_id: null, serials: '',
    materials: normUses(l.id, l.remaining), mat_edited: false })));
  const [costs, setCosts] = useState<CostForm[]>([]);
  const [detail, setDetail] = useState<ReceiptDetail | null>(null);
  const [serialOf, setSerialOf] = useState<{ line: number; mat: number } | null>(null);
  const [lotOf, setLotOf] = useState<{ line: number; mat: number } | null>(null);
  const bs = useBinStock(date);
  const hasBins = bs.whHasBins(wh);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (id == null) return;
    get<ReceiptDetail>(`/subcontract/receipts/${id}`).then((r) => {
      setDetail(r);
      setDate(r.receipt_date.slice(0, 10)); setWh(r.warehouse_id); setNote(r.note ?? ''); setPostIt(r.post);
      setLines(r.lines.map((l) => {
        const uses = new Map<number, { q: number; s: string[]; l: LotPick[] }>();
        r.materials.filter((m) => m.receipt_line_id === l.id).forEach((m) => {
          const u = uses.get(m.material_id) ?? { q: 0, s: [], l: [] };
          uses.set(m.material_id, { q: r3(u.q + m.quantity), s: [...u.s, ...(m.serials ?? [])],
            l: m.source_line_id || m.source_opening_id ? [...u.l, { source_line_id: m.source_line_id, source_opening_id: m.source_opening_id, quantity: m.quantity }] : u.l });
        });
        return { order_line_id: l.order_line_id, quantity: l.quantity, fee_amount: l.fee_amount, fee_edited: true, lot_no: l.lot_no ?? '',
          expiry_date: l.expiry_date?.slice(0, 10) ?? null, bin_id: l.bin_id, serials: (l.serials ?? []).join('\n'),
          materials: [...uses].map(([m, u]) => ({ material_id: m, quantity: u.q, serials: u.s, lots: u.l })), mat_edited: true };
      }));
      setCosts(r.costs.map((c) => ({ description: c.description ?? '', account: c.account, partner_id: c.partner_id, amount: c.amount })));
    }, (e) => setErr(errorText(e)));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id]);
  const editable = order.status === 'open' && can('subcontract.edit');
  function setQty(k: number, q: number | null) {
    setLines(lines.map((l, j) => {
      if (j !== k) return l;
      const ol = lineOf(l.order_line_id);
      return { ...l, quantity: q, fee_amount: l.fee_edited ? l.fee_amount : Math.round((q ?? 0) * ol.fee_price), materials: l.mat_edited ? l.materials
        : normUses(l.order_line_id, q).map((u) => { const old = l.materials.find((m) => m.material_id === u.material_id); return { ...u, serials: old?.serials ?? [], lots: old?.lots ?? [] }; }) };
    }));
  }
  async function save() {
    setBusy(true);
    try {
      const b = { date, warehouse_id: wh, note: note.trim() || null, post: postIt,
        lines: lines.filter((l) => l.quantity).map((l) => ({ order_line_id: l.order_line_id, quantity: l.quantity, fee_amount: l.fee_amount ?? 0, lot_no: l.lot_no.trim() || null,
          expiry_date: l.expiry_date, serials: l.serials.split(/\r?\n/).map((s) => s.trim()).filter(Boolean), bin_id: hasBins ? l.bin_id : null,
          materials: l.materials.filter((m) => m.quantity).flatMap((m) => splitByLots(itemCode(m.material_id), m.quantity!, m.serials, m.lots).map((p) => ({ material_id: m.material_id, ...p }))) })),
        costs: costs.map((c) => ({ ...c, amount: c.amount ?? 0, description: c.description.trim() || null })) };
      const r = id == null ? await post<{ receipt_no: number; in_voucher_no: string; warning: string | null }>(`/subcontract/orders/${order.id}/receipts`, b)
        : await put<{ receipt_no: number; in_voucher_no: string; warning: string | null }>(`/subcontract/receipts/${id}`, b);
      toast(`Đã ${id == null ? 'ghi' : 'sửa'} lần nhận ${r.receipt_no} — phiếu nhập ${r.in_voucher_no}.${r.warning ? ' ' + r.warning : ''}`);
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const itemCode = (iid: number) => o.items.find((i) => i.id === iid)?.code ?? String(iid);
  const totalFee = lines.reduce((a, l) => a + (l.fee_amount ?? 0), 0);
  const totalCost = costs.reduce((a, c) => a + (c.amount ?? 0), 0);
  return (
    <Dialog title={`${id == null ? 'Nhận thành phẩm' : `Lần nhận ${detail?.receipt_no ?? ''}`} — lệnh ${order.order_no} (${order.partner_name})`} onClose={onClose} width={1180}
      footer={<>{err ? <div className="form-error grow" data-testid="sc-rc-err">{err}</div>
        : <span className="muted small grow">Phí gia công {fmtMoney(totalFee)} (hoá đơn mua chưa nhận hoá đơn) · chi phí khác {fmtMoney(totalCost)} · NVL tiêu hao xuất từ kho {order.warehouse_code}.</span>}
        <button className="btn" onClick={onClose}>{editable ? 'Huỷ' : 'Đóng'}</button>
        {editable && <button className="btn btn-primary" disabled={busy} onClick={save} data-testid="sc-rc-save"><PackageCheck size={14} /> {id == null ? 'Ghi nhận' : 'Lưu (lập lại chứng từ)'}</button>}</>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày nhận</span><DateInput value={date} disabled={!editable} onChange={setDate} /></label>
        <label className="fld span2"><span>Kho nhận thành phẩm</span>
          <Combo value={wh ? String(wh) : null} options={o.ownWh} disabled={!editable} dropdownWidth={360} onChange={(x) => { setWh(x ? Number(x) : null); setLines(lines.map((y) => ({ ...y, bin_id: null }))); }} /></label>
        <label className="fld"><span>Ghi sổ</span><input type="checkbox" checked={postIt} disabled={!editable || !can('voucher.post')} onChange={(e) => setPostIt(e.target.checked)} /></label>
        <label className="fld span4"><span>Ghi chú (biên bản giao nhận, báo cáo quyết toán của bên gia công…)</span>
          <input className="inp" value={note} disabled={!editable} maxLength={500} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <div style={{ maxHeight: 360, overflow: 'auto', marginTop: 8 }}>
        <table className="lines-table" data-testid="sc-rc-lines">
          <thead><tr><th style={{ width: 210 }}>Thành phẩm</th><th style={{ width: 80 }}>Còn phải nhận</th><th style={{ width: 110 }}>SL nhận</th><th style={{ width: 120 }}>Phí gia công</th>
            <th style={{ width: 130 }}>Số lô, hạn dùng</th>{hasBins && <th style={{ width: 150 }}>Để vào vị trí</th>}<th>NVL tiêu hao (định mức × SL, sửa theo báo cáo của bên gia công)</th></tr></thead>
          <tbody>{lines.map((l, k) => {
            const ol = lineOf(l.order_line_id);
            const it = o.items.find((i) => i.id === ol.item_id);
            return (
              <tr key={l.order_line_id}>
                <td>{ol.item_code} — {ol.item_name}{ol.track_serial && <textarea className="inp" rows={2} placeholder="Serial, mỗi dòng một số" value={l.serials} disabled={!editable}
                  onChange={(e) => setLines(lines.map((y, j) => (j === k ? { ...y, serials: e.target.value } : y)))} />}</td>
                <td className="num">{qty(ol.remaining + (detail?.lines.filter((x) => x.order_line_id === ol.id).reduce((a, x) => a + x.quantity, 0) ?? 0))}</td>
                <td><MoneyInput value={l.quantity} decimals={3} disabled={!editable} onChange={(x) => setQty(k, x)} /></td>
                <td><MoneyInput value={l.fee_amount} disabled={!editable} onChange={(x) => setLines(lines.map((y, j) => (j === k ? { ...y, fee_amount: x, fee_edited: true } : y)))} /></td>
                <td>{it?.track_lot ? <input className="inp" value={l.lot_no} placeholder="Trống = tự sinh" disabled={!editable}
                  onChange={(e) => setLines(lines.map((y, j) => (j === k ? { ...y, lot_no: e.target.value } : y)))} /> : !it?.track_expiry && <span className="muted small">—</span>}
                  {it?.track_expiry && <span title="Hạn dùng" data-testid={`sc-rc-expiry-${k}`}><DateInput value={l.expiry_date} disabled={!editable}
                    onChange={(x) => setLines(lines.map((y, j) => (j === k ? { ...y, expiry_date: x } : y)))} /></span>}</td>
                {hasBins && <td><Combo value={l.bin_id ? String(l.bin_id) : null} options={bs.options(wh, ol.item_id, l.bin_id)} showValue allowClear disabled={!editable} dropdownWidth={300}
                  placeholder="Vị trí…" onChange={(x) => setLines(lines.map((y, j) => (j === k ? { ...y, bin_id: x ? Number(x) : null } : y)))} /></td>}
                <td>
                  {l.materials.map((m, n) => (
                    <span key={n} style={{ display: 'inline-flex', alignItems: 'center', gap: 4, marginRight: 10 }}>
                      {itemCode(m.material_id)}
                      <span style={{ width: 90 }}><MoneyInput value={m.quantity} decimals={3} disabled={!editable}
                        onChange={(x) => setLines(lines.map((y, j) => (j === k ? { ...y, mat_edited: true, materials: y.materials.map((z, i) => (i === n ? { ...z, quantity: x } : z)) } : y)))} /></span>
                      {byLot(o.items.find((i) => i.id === m.material_id)) && (editable
                        ? <LotButton lots={m.lots} quantity={m.quantity} onClick={() => setLotOf({ line: k, mat: n })} testId={`sc-rc-lot-${k}-${n}`} />
                        : <span className="muted small">{detail?.materials.filter((x) => x.receipt_line_id === detail.lines[k]?.id && x.material_id === m.material_id).map((x) => x.lot).filter(Boolean).join(', ')}</span>)}
                      {o.items.find((i) => i.id === m.material_id)?.track_serial && (editable
                        ? <SerialButton serials={m.serials} quantity={m.quantity} onClick={() => setSerialOf({ line: k, mat: n })} testId={`sc-rc-serial-${k}-${n}`} />
                        : <span className="muted small">{m.serials.join(', ')}</span>)}
                    </span>))}
                  {l.materials.length === 0 && <span className="muted small">Không tiêu hao NVL</span>}
                </td>
              </tr>);
          })}
          {lines.length === 0 && <tr><td colSpan={7} className="muted small">Đã nhận đủ thành phẩm của lệnh.</td></tr>}</tbody>
        </table>
        <div className="muted small" style={{ margin: '8px 0 4px' }}>Chi phí khác của lần nhận (vận chuyển, bốc xếp…): ghi Nợ TK tập hợp / Có TK đối ứng, cộng vào giá trị thành phẩm.</div>
        <table className="lines-table" data-testid="sc-rc-costs">
          <thead><tr><th>Diễn giải</th><th style={{ width: 110 }}>TK Có</th><th style={{ width: 200 }}>Đối tượng</th><th style={{ width: 130 }}>Số tiền</th><th style={{ width: 36 }} /></tr></thead>
          <tbody>{costs.map((c, k) => (
            <tr key={k}>
              <td><input className="inp" value={c.description} disabled={!editable} onChange={(e) => setCosts(costs.map((y, j) => (j === k ? { ...y, description: e.target.value } : y)))} /></td>
              <td><Combo value={c.account} options={o.accounts} showValue disabled={!editable} dropdownWidth={420} onChange={(x) => setCosts(costs.map((y, j) => (j === k ? { ...y, account: x } : y)))} /></td>
              <td><Combo value={c.partner_id ? String(c.partner_id) : null} options={o.partners} allowClear disabled={!editable} dropdownWidth={360}
                onChange={(x) => setCosts(costs.map((y, j) => (j === k ? { ...y, partner_id: x ? Number(x) : null } : y)))} /></td>
              <td><MoneyInput value={c.amount} disabled={!editable} onChange={(x) => setCosts(costs.map((y, j) => (j === k ? { ...y, amount: x } : y)))} /></td>
              <td>{editable && <button className="icon-btn" onClick={() => setCosts(costs.filter((_, j) => j !== k))}><Trash2 size={14} /></button>}</td>
            </tr>))}</tbody>
        </table>
        {editable && <button className="btn" style={{ marginTop: 6 }} onClick={() => setCosts([...costs, { description: '', account: null, partner_id: null, amount: null }])} data-testid="sc-rc-add-cost">
          <Plus size={14} /> Thêm chi phí</button>}
        {detail && (
          <div className="check-strip" style={{ marginTop: 8 }}>
            Giá trị nhập: {detail.lines.map((l) => `${lineOf(l.order_line_id).item_code} ${qty(l.quantity)} × ${fmtMoney(l.unit_cost ?? 0, 2)} = ${fmtMoney(l.value ?? 0)}`).join(' · ')}
          </div>)}
      </div>
      {lotOf && lines[lotOf.line]?.materials[lotOf.mat] && (() => {
        const m = lines[lotOf.line].materials[lotOf.mat];
        return <LotPickDialog itemId={m.material_id} itemLabel={itemCode(m.material_id)} warehouseId={order.warehouse_id} date={date}
          voucherId={order.receipts.find((r) => r.id === id)?.out_voucher_id ?? null} quantity={Number(m.quantity ?? 0)} value={m.lots}
          onClose={() => setLotOf(null)} onOk={(s) => {
            setLines(lines.map((y, j) => (j === lotOf.line ? { ...y, materials: y.materials.map((z, i) => (i === lotOf.mat ? { ...z, lots: s } : z)) } : y)));
            setLotOf(null);
          }} />;
      })()}
      {serialOf && lines[serialOf.line]?.materials[serialOf.mat] && (() => {
        const m = lines[serialOf.line].materials[serialOf.mat];
        return <SerialPickDialog itemId={m.material_id} itemLabel={itemCode(m.material_id)} mode="out" warehouseId={order.warehouse_id} date={date}
          voucherId={order.receipts.find((r) => r.id === id)?.out_voucher_id ?? null} partnerId={null} quantity={Number(m.quantity ?? 0)} value={m.serials}
          onClose={() => setSerialOf(null)} onOk={(s) => {
            setLines(lines.map((y, j) => (j === serialOf.line ? { ...y, materials: y.materials.map((z, i) => (i === serialOf.mat ? { ...z, serials: s } : z)) } : y)));
            setSerialOf(null);
          }} />;
      })()}
    </Dialog>
  );
}

// ---------------------------------------------------------------- quyết toán

function SettleDialog({ order, onClose, onDone }: { order: OrderDetail; onClose: () => void; onDone: () => void }) {
  const o = useOpts();
  const left = order.balances.filter((b) => b.remaining !== 0);
  const [date, setDate] = useState<string | null>(isoToday());
  const [wh, setWh] = useState<number | null>(order.finished_warehouse_id);
  const [note, setNote] = useState('');
  const [postIt, setPostIt] = useState(can('voucher.post'));
  const [plan, setPlan] = useState<Record<number, { return: number | null; claim: number | null; cost: number | null }>>(
    () => Object.fromEntries(left.map((b) => [b.material_id, { return: b.remaining, claim: null, cost: null }])));
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  type Treat = 'return' | 'claim' | 'cost';
  const [serials, setSerials] = useState<Record<string, string[]>>({});
  const [binOf, setBinOf] = useState<Record<number, number | null>>({});
  const [serialOf, setSerialOf] = useState<{ m: number; t: Treat } | null>(null);
  const [lots, setLots] = useState<Record<string, LotPick[]>>({});
  const [lotOf, setLotOf] = useState<{ m: number; t: Treat } | null>(null);
  const bs = useBinStock(date);
  const hasBins = bs.whHasBins(wh);
  const notFull = order.lines.some((l) => l.remaining > 0);
  async function save() {
    setBusy(true);
    try {
      const lines = left.flatMap((b) => (['return', 'claim', 'cost'] as const).filter((t) => plan[b.material_id]?.[t])
        .map((t) => ({ material_id: b.material_id, treatment: t, quantity: plan[b.material_id][t], serials: b.track_serial ? serials[`${b.material_id}:${t}`] ?? [] : [],
          lots: b.specific && lots[`${b.material_id}:${t}`]?.length ? splitByLots(`${b.item_code} — ${TREAT[t]}`, plan[b.material_id][t]!, [], lots[`${b.material_id}:${t}`])
            .map((p) => ({ quantity: p.quantity, source_line_id: p.source_line_id, source_opening_id: p.source_opening_id })) : null,
          to_bin_id: t === 'return' && hasBins ? binOf[b.material_id] ?? null : null })));
      await post(`/subcontract/orders/${order.id}/settle`, { date, note: note.trim() || null, return_warehouse_id: wh, post: postIt, lines });
      toast(`Đã quyết toán lệnh ${order.order_no}.`);
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`Quyết toán lệnh gia công ${order.order_no} — ${order.partner_name}`} onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow" data-testid="sc-st-err">{err}</div>
        : <span className="muted small grow">{notFull ? 'Lệnh chưa nhận đủ thành phẩm — quyết toán sẽ đóng lệnh với số đã nhận.' : 'Xử lý hết NVL còn ở bên gia công; quyết toán xong lệnh đóng.'}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save} data-testid="sc-st-save"><CheckCircle2 size={14} /> Quyết toán</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày quyết toán</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Kho nhận lại NVL</span>
          <Combo value={wh ? String(wh) : null} options={o.ownWh} dropdownWidth={360} onChange={(x) => { setWh(x ? Number(x) : null); setBinOf({}); }} /></label>
        <label className="fld" title="Bỏ chọn khi phiếu phải duyệt: lập nháp, gửi duyệt rồi ghi sổ"><span>Ghi sổ</span><input type="checkbox" checked={postIt} disabled={!can('voucher.post')} onChange={(e) => setPostIt(e.target.checked)} data-testid="sc-st-post" /></label>
        <label className="fld span4"><span>Ghi chú (biên bản quyết toán NVL)</span><input className="inp" value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <table className="lines-table" style={{ marginTop: 8 }} data-testid="sc-st-lines">
        <thead><tr><th>NVL</th><th style={{ width: 110 }}>Còn ở bên GC</th><th style={{ width: 130 }}>Nhận lại kho</th><th style={{ width: 130 }}>Bắt bồi thường</th><th style={{ width: 130 }}>Tính vào giá thành</th></tr></thead>
        <tbody>{left.map((b) => (
          <tr key={b.material_id}>
            <td>{b.item_code} — {b.item_name} ({b.unit})</td><td className="num"><b>{qty(b.remaining)}</b></td>
            {(['return', 'claim', 'cost'] as const).map((t) => (
              <td key={t}><MoneyInput value={plan[b.material_id]?.[t]} decimals={3}
                onChange={(x) => setPlan({ ...plan, [b.material_id]: { ...plan[b.material_id], [t]: x } })} />
                {b.specific && !!plan[b.material_id]?.[t] && <LotButton lots={lots[`${b.material_id}:${t}`] ?? []} quantity={plan[b.material_id][t]}
                  onClick={() => setLotOf({ m: b.material_id, t })} testId={`sc-st-lot-${b.material_id}-${t}`} />}
                {b.track_serial && !!plan[b.material_id]?.[t] && <SerialButton serials={serials[`${b.material_id}:${t}`] ?? []} quantity={plan[b.material_id][t]}
                  onClick={() => setSerialOf({ m: b.material_id, t })} testId={`sc-st-serial-${b.material_id}-${t}`} />}
                {t === 'return' && hasBins && !!plan[b.material_id]?.return && <Combo value={binOf[b.material_id] ? String(binOf[b.material_id]) : null}
                  options={bs.options(wh, b.material_id, binOf[b.material_id])} showValue allowClear dropdownWidth={300} placeholder="Vị trí…"
                  onChange={(x) => setBinOf({ ...binOf, [b.material_id]: x ? Number(x) : null })} />}
              </td>))}
          </tr>))}
          {left.length === 0 && <tr><td colSpan={5} className="muted small">Không còn NVL ở bên gia công — quyết toán chỉ đóng lệnh.</td></tr>}</tbody>
      </table>
      <div className="muted small" style={{ marginTop: 8 }}>
        Nhận lại kho: phiếu chuyển kho về kho đã chọn. Bắt bồi thường: phiếu xuất ghi Nợ TK phải thu bồi thường (tuỳ chọn) của bên gia công. Tính vào giá thành: phiếu xuất
        Nợ TK tập hợp + chứng từ chi phí mua cộng vào giá trị các phiếu nhập thành phẩm của lệnh (phần đã bán vào giá vốn).
      </div>
      {lotOf && (
        <LotPickDialog itemId={lotOf.m} itemLabel={`${left.find((b) => b.material_id === lotOf.m)?.item_code ?? ''} — ${TREAT[lotOf.t]}`} warehouseId={order.warehouse_id} date={date}
          voucherId={null} quantity={Number(plan[lotOf.m]?.[lotOf.t] ?? 0)} value={lots[`${lotOf.m}:${lotOf.t}`] ?? []} onClose={() => setLotOf(null)}
          onOk={(l) => { setLots({ ...lots, [`${lotOf.m}:${lotOf.t}`]: l }); setLotOf(null); }} />)}
      {serialOf && (
        <SerialPickDialog itemId={serialOf.m} itemLabel={`${left.find((b) => b.material_id === serialOf.m)?.item_code ?? ''} — ${TREAT[serialOf.t]}`} mode="out"
          warehouseId={order.warehouse_id} date={date} voucherId={null} partnerId={null} quantity={Number(plan[serialOf.m]?.[serialOf.t] ?? 0)}
          value={serials[`${serialOf.m}:${serialOf.t}`] ?? []} onClose={() => setSerialOf(null)}
          onOk={(s) => { setSerials({ ...serials, [`${serialOf.m}:${serialOf.t}`]: s }); setSerialOf(null); }} />)}
    </Dialog>
  );
}

// ---------------------------------------------------------------- NVL tại bên gia công

type BalanceReport = {
  date: string;
  orders: { order_id: number; order_no: string; partner_code: string; partner_name: string; item_code: string; item_name: string; unit: string; sent: number; returned: number;
    consumed: number; settled: number; remaining: number }[];
  warehouses: { warehouse_code: string; warehouse_name: string; partner_code: string | null; item_code: string; item_name: string; unit: string; book_quantity: number;
    book_value: number; order_quantity: number; difference: number }[];
};

function BalancesTab() {
  const o = useOpts();
  const [date, setDate] = useState<string | null>(isoToday());
  const [partner, setPartner] = useState<number | null>(null);
  const [data, setData] = useState<BalanceReport | null>(null);
  const [loading, setLoading] = useState(false);
  function load() {
    setLoading(true);
    get<BalanceReport>('/subcontract/balances', { date, partnerId: partner ?? undefined }).then(setData, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [date, partner]);
  type O = BalanceReport['orders'][number];
  type W = BalanceReport['warehouses'][number];
  const oc = useMemo<Column<O>[]>(() => [
    { key: 'partner_name', title: 'Bên gia công', width: 180 }, { key: 'order_no', title: 'Lệnh', width: 110 },
    { key: 'item_code', title: 'Mã NVL', width: 90 }, { key: 'item_name', title: 'Tên NVL', width: 200 }, { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'sent', title: 'Đã giao', type: 'number', decimals: 3, width: 90 }, { key: 'returned', title: 'Nhận lại', type: 'number', decimals: 3, width: 90 },
    { key: 'consumed', title: 'Tiêu hao', type: 'number', decimals: 3, width: 90 }, { key: 'settled', title: 'Quyết toán', type: 'number', decimals: 3, width: 90 },
    { key: 'remaining', title: 'Còn ở bên GC', type: 'number', decimals: 3, width: 100 },
  ], []);
  const wc = useMemo<Column<W>[]>(() => [
    { key: 'warehouse_code', title: 'Kho', width: 90 }, { key: 'partner_code', title: 'Bên GC', width: 90 }, { key: 'item_code', title: 'Mã NVL', width: 90 },
    { key: 'item_name', title: 'Tên NVL', width: 200 }, { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'book_quantity', title: 'Tồn sổ kho', type: 'number', decimals: 3, width: 100 }, { key: 'book_value', title: 'Giá trị', type: 'money', width: 110, total: true },
    { key: 'order_quantity', title: 'Theo các lệnh', type: 'number', decimals: 3, width: 100 },
    { key: 'difference', title: 'Chênh lệch', type: 'number', decimals: 3, width: 90, cellClass: (r) => (r.difference !== 0 ? 'text-err' : undefined) },
  ], []);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <label className="tb-field" style={{ minWidth: 280 }}>Bên gia công <Combo value={partner ? String(partner) : null} options={o.suppliers} allowClear dropdownWidth={360}
          onChange={(x) => setPartner(x ? Number(x) : null)} /></label>
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">NVL còn ở bên gia công theo từng lệnh (đã giao − nhận lại − tiêu hao − quyết toán) và đối chiếu với tồn sổ sách của kho tại bên gia công — chênh lệch là hàng ở kho không qua lệnh hoặc chưa xử lý.</div>
      <div style={{ flex: 1, minHeight: 0, display: 'grid', gridTemplateRows: '1fr 1fr', gap: 8 }}>
        <DataGrid rows={data?.orders ?? []} columns={oc} rowKey={(r) => `${r.order_id}-${r.item_code}`} loading={loading} storageKey="subcontract-balances"
          exportName="NVL tai ben gia cong" emptyText="Không còn NVL ở bên gia công" />
        <DataGrid rows={data?.warehouses ?? []} columns={wc} rowKey={(r) => `${r.warehouse_code}-${r.item_code}`} loading={loading} storageKey="subcontract-recon"
          exportName="Doi chieu kho tai ben gia cong" emptyText="Kho tại bên gia công không có tồn" />
      </div>
    </>
  );
}
