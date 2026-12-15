import { useEffect, useMemo, useState } from 'react';
import { ArrowLeftRight, CheckCircle2, Plus, RefreshCw, RotateCcw, Save, Search, ShieldAlert, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';

// ================================================================ Truy xuất lô, thu hồi sản phẩm (159)

const qty = (v: number | null | undefined) => (v == null ? '' : fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : 3));
const ORIGIN: Record<string, string> = {
  purchase: 'Mua hàng', receipt: 'Nhập từ nhà cung cấp', production: 'Thành phẩm sản xuất', assembly: 'Lắp ráp / tháo dỡ', subcontract: 'Gia công ngoài', return: 'Khách trả lại',
  opening: 'Tồn đầu kỳ', other: 'Nhập khác',
};
const RELATION: Record<string, string> = { root: 'Lô truy xuất', derived: 'Thành phẩm dùng lô', returned: 'Hàng khách trả lại', source: 'Lô nguồn' };
const USE_KIND: Record<string, string> = {
  sale: 'Bán hàng', delivery: 'Giao hàng', production: 'Xuất cho lệnh sản xuất', assembly: 'Xuất lắp ráp / tháo dỡ', subcontract: 'Xuất gia công ngoài', job: 'Xuất vào chi phí sản xuất',
  return_supplier: 'Trả lại nhà cung cấp', transfer: 'Chuyển kho', other: 'Xuất khác',
};
const LINK_KIND: Record<string, string> = { production: 'Lệnh sản xuất', assembly: 'Lắp ráp / tháo dỡ', subcontract: 'Gia công ngoài', job: 'Chi phí sản xuất tháng', return: 'Khách trả lại' };
const CUSTOMER_STATUS: Record<string, string> = { pending: 'Chưa liên hệ', notified: 'Đã thông báo', returned: 'Đã thu hồi', closed: 'Không thu hồi được' };
const statusBadge = (s: string) => (s === 'returned' ? 'badge-ok' : s === 'closed' ? '' : s === 'notified' ? 'badge-warn' : 'badge-err');

type LotOption = { item_id: number; item_code: string; item_name: string; unit: string; lot: string; lot_no: string | null; first_date: string; expiry_date: string | null;
  received: number; stock: number; blocked: boolean };

/** Chọn mặt hàng + lô (danh sách lô đã nhập của mặt hàng, mới nhất trước). */
function LotPicker({ itemId, lot, onChange }: { itemId: number | null; lot: string | null; onChange: (itemId: number | null, lot: string | null) => void }) {
  const items = useCatalog('items');
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.item_type !== 'service' && (i.track_lot || i.cost_method === 'specific' || i.id === itemId))
    .map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.track_lot ? 'theo dõi lô' : i.cost_method === 'specific' ? 'đích danh' : undefined })), [items, itemId]);
  const [lots, setLots] = useState<LotOption[]>([]);
  useEffect(() => {
    if (!itemId) { setLots([]); return; }
    get<LotOption[]>('/lots/search', { itemId }).then(setLots, (e) => toast(errorText(e), 'error'));
  }, [itemId]);
  const lotOpts = useMemo<ComboOption[]>(() => lots.map((l) => ({
    value: l.lot, code: l.lot,
    label: `nhập ${fmtDate(l.first_date)}${l.expiry_date ? ` · HSD ${fmtDate(l.expiry_date)}` : ''} · tồn ${qty(l.stock)}${l.blocked ? ' · đang thu hồi' : ''}`,
  })), [lots]);
  return (
    <>
      <span style={{ width: 260 }}><Combo value={itemId ? String(itemId) : null} options={itemOpts} placeholder="Mặt hàng…" dropdownWidth={420} id="lot-item"
        onChange={(v) => onChange(v ? Number(v) : null, null)} /></span>
      <span style={{ width: 220 }}><Combo value={lot} options={lotOpts} placeholder="Số lô…" dropdownWidth={460} showValue id="lot-no"
        onChange={(v) => onChange(itemId, v)} /></span>
    </>
  );
}

// ---------------------------------------------------------------- truy xuất lô

type TraceLot = {
  lot_key: string; relation: string; depth: number; item_id: number; item_code: string; item_name: string; unit: string; lot: string; lot_no: string | null;
  origins: string[]; origin_refs: string[]; first_date: string; expiry_date: string | null; received: number; stock: number; receipts: number; recall_nos: string[];
};
type TraceNode = {
  key: string; lot_key: string; relation: string; item_code: string; lot: string; origin: string; origin_ref: string | null; voucher_id: number | null;
  voucher_type: string | null; voucher_no: string | null; date: string; expiry_date: string | null; quantity: number; warehouse_code: string | null;
  partner_code: string | null; partner_name: string | null; stock: number; stock_by_warehouse: { warehouse_code: string; quantity: number }[];
};
type TraceUse = {
  line_id: number; lot_key: string | null; item_code: string | null; item_name: string | null; lot: string | null; kind: string; voucher_id: number; voucher_type: string;
  voucher_no: string; date: string; quantity: number; partner_code: string | null; partner_name: string | null; ref: string | null; returned: number;
};
type TraceCustomer = {
  partner_id: number | null; partner_code: string | null; partner_name: string | null; voucher_id: number; voucher_type: string; voucher_no: string; date: string;
  item_code: string | null; item_name: string | null; lot: string | null; quantity: number; returned: number;
};
type Trace = {
  direction: 'forward' | 'backward'; item_id: number; item_code: string; item_name: string; lot: string; truncated: boolean; lots: TraceLot[]; nodes: TraceNode[];
  uses: TraceUse[]; links: { parent_lot: string | null; child_lot: string | null; kind: string; via: string | null }[]; customers: TraceCustomer[];
  suppliers: { item_code: string; item_name: string; lot: string; origin: string; voucher_id: number | null; voucher_type: string | null; voucher_no: string | null;
    date: string; quantity: number; partner_code: string | null; partner_name: string | null; expiry_date: string | null }[];
  unlinked: { item_code: string; item_name: string; unit: string; quantity: number; voucher_nos: string }[];
  summary: { lots: number; derived: number; customers: number; sold: number; returned: number; stock: number };
};

export function LotTraceScreen() {
  const drill = useState(() => takeDrill<{ itemId: number; lot: string; direction?: 'forward' | 'backward' }>('inventory/lot-trace'))[0];
  const [itemId, setItemId] = useState<number | null>(drill?.itemId ?? null);
  const [lot, setLot] = useState<string | null>(drill?.lot ?? null);
  const [direction, setDirection] = useState<'forward' | 'backward'>(drill?.direction ?? 'forward');
  const [data, setData] = useState<Trace | null>(null);
  const [loading, setLoading] = useState(false);
  const [tab, setTab] = useState<'lots' | 'customers' | 'uses' | 'sources' | 'links'>('lots');
  const [recall, setRecall] = useState(false);

  function run(dir = direction, it = itemId, l = lot) {
    if (!it || !l) return toast('Chọn mặt hàng và số lô.', 'error');
    setLoading(true);
    get<Trace>('/lots/trace', { itemId: it, lot: l, direction: dir })
      .then((r) => { setData(r); setTab(dir === 'forward' ? 'lots' : 'sources'); }, (e) => { setData(null); toast(errorText(e), 'error'); })
      .finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { if (drill) run(drill.direction ?? 'forward', drill.itemId, drill.lot); }, []);

  const lotCols = useMemo<Column<TraceLot>[]>(() => [
    { key: 'relation', title: 'Quan hệ', width: 140, value: (r) => RELATION[r.relation] ?? r.relation,
      render: (r) => <span className={'badge ' + (r.relation === 'root' ? 'badge-err' : r.relation === 'source' ? 'badge-ok' : 'badge-warn')}>{RELATION[r.relation] ?? r.relation}</span> },
    { key: 'depth', title: 'Bậc', type: 'number', width: 50 },
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 180 },
    { key: 'lot', title: 'Số lô', width: 120, render: (r) => <span className="link">{r.lot}</span> },
    { key: 'origins', title: 'Nguồn gốc', width: 150, value: (r) => r.origins.map((o) => ORIGIN[o] ?? o).join(', ') },
    { key: 'origin_refs', title: 'Lệnh / tham chiếu', width: 140, value: (r) => r.origin_refs.join(', ') },
    { key: 'first_date', title: 'Ngày nhập', type: 'date', width: 90 },
    { key: 'expiry_date', title: 'Hạn dùng', type: 'date', width: 90 },
    { key: 'received', title: 'SL nhập', type: 'number', decimals: 3, width: 90 },
    { key: 'stock', title: 'Tồn hiện tại', type: 'number', decimals: 3, width: 90, total: true },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'recall_nos', title: 'Đang thu hồi', width: 120, value: (r) => r.recall_nos.join(', '), cellClass: (r) => (r.recall_nos.length ? 'text-err' : undefined) },
  ], []);
  const custCols = useMemo<Column<TraceCustomer>[]>(() => [
    { key: 'partner_code', title: 'Mã khách', width: 90 },
    { key: 'partner_name', title: 'Khách hàng', width: 200 },
    { key: 'voucher_no', title: 'Chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 170 },
    { key: 'lot', title: 'Số lô', width: 110 },
    { key: 'quantity', title: 'SL đã nhận', type: 'number', decimals: 3, width: 90, total: true },
    { key: 'returned', title: 'Đã trả lại', type: 'number', decimals: 3, width: 90, total: true },
    { key: 'open', title: 'Còn ở khách', type: 'number', decimals: 3, width: 90, total: true, value: (r) => r.quantity - r.returned },
  ], []);
  const useCols = useMemo<Column<TraceUse>[]>(() => [
    { key: 'date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'kind', title: 'Loại xuất', width: 160, value: (r) => USE_KIND[r.kind] ?? r.kind },
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'lot', title: 'Lô xuất', width: 110 },
    { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 90 },
    { key: 'partner_code', title: 'Đối tượng', width: 90 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 180 },
    { key: 'ref', title: 'Lệnh / vụ việc', width: 120 },
    { key: 'returned', title: 'Khách trả lại', type: 'number', decimals: 3, width: 90 },
  ], []);
  const supCols = useMemo<Column<Trace['suppliers'][number]>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 180 },
    { key: 'lot', title: 'Số lô', width: 110 },
    { key: 'origin', title: 'Nguồn gốc', width: 150, value: (r) => ORIGIN[r.origin] ?? r.origin },
    { key: 'voucher_no', title: 'Chứng từ nhập', width: 120, render: (r) => (r.voucher_no ? <span className="link">{r.voucher_no}</span> : '') },
    { key: 'date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'quantity', title: 'SL nhập', type: 'number', decimals: 3, width: 90 },
    { key: 'expiry_date', title: 'Hạn dùng', type: 'date', width: 90 },
    { key: 'partner_code', title: 'Nhà cung cấp', width: 100 },
    { key: 'partner_name', title: 'Tên nhà cung cấp', width: 200 },
  ], []);
  const linkCols = useMemo<Column<Trace['links'][number]>[]>(() => [
    { key: 'parent_lot', title: 'Lô vào', width: 200, value: (r) => lotLabel(r.parent_lot) },
    { key: 'kind', title: 'Qua', width: 170, value: (r) => LINK_KIND[r.kind] ?? r.kind },
    { key: 'via', title: 'Lệnh / chứng từ', width: 160 },
    { key: 'child_lot', title: 'Lô ra', width: 200, value: (r) => lotLabel(r.child_lot) },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [data]);
  function lotLabel(k: string | null) {
    const l = data?.lots.find((x) => x.lot_key === k);
    return l ? `${l.item_code} · ${l.lot}` : k ?? '';
  }

  const s = data?.summary;
  return (
    <div className="split">
      <div className="toolbar">
        <LotPicker itemId={itemId} lot={lot} onChange={(i, l) => { setItemId(i); setLot(l); }} />
        <div className="seg" data-testid="trace-direction">
          {([['forward', 'Truy xuôi (đi đâu)'], ['backward', 'Truy ngược (từ đâu)']] as const).map(([k, t]) => (
            <button key={k} className={direction === k ? 'on' : ''} onClick={() => { setDirection(k); if (data) run(k); }}>{t}</button>
          ))}
        </div>
        <button className="btn btn-primary" onClick={() => run()} disabled={loading} data-testid="trace-run"><Search size={14} /> Truy xuất</button>
        <span className="grow" />
        {data?.direction === 'forward' && can('recall.edit') && (
          <button className="btn" onClick={() => setRecall(true)} data-testid="trace-recall"><ShieldAlert size={14} /> Lập hồ sơ thu hồi</button>
        )}
      </div>
      <div className="muted small pad">
        Truy xuôi: lô đã đi đâu — các lần xuất, thành phẩm làm từ lô (lệnh sản xuất theo lần báo hoàn thành, lắp ráp, chi phí sản xuất tháng), khách hàng đã nhận
        hàng và số đã trả lại. Truy ngược: lô làm từ những lô nào, nhà cung cấp nào. Chỉ xét chứng từ đã ghi sổ; lô là mặt hàng + số lô (lô không có số lô: theo
        chứng từ nhập). Thành phẩm tính giá thành không theo lần báo hoàn thành được nối với mọi NVL xuất vào chi phí sản xuất cùng tháng (cùng vụ việc).
      </div>
      {data && s && (
        <div className="check-strip" data-testid="trace-summary" style={{ margin: '0 8px 6px' }}>
          <span>
            {data.item_code} · lô <b>{data.lot}</b>: {s.lots} lô liên quan{data.direction === 'forward' ? <>, {s.derived} lô thành phẩm dùng lô, {s.customers} khách hàng
              đã nhận {qty(s.sold)} (đã trả lại {qty(s.returned)})</> : null}, tồn hiện tại {qty(s.stock)}.
            {data.truncated && <span className="text-err"> Quá nhiều bậc / lô — kết quả chưa đầy đủ.</span>}
          </span>
        </div>
      )}
      {data && (
        <div className="toolbar">
          <div className="seg" data-testid="trace-tabs">
            {(data.direction === 'forward'
              ? [['lots', `Lô liên quan (${data.lots.length})`], ['customers', `Khách hàng (${data.customers.length})`], ['uses', `Các lần xuất (${data.uses.length})`], ['links', `Mối nối (${data.links.length})`]] as const
              : [['sources', `Nhà cung cấp (${data.suppliers.length})`], ['lots', `Lô liên quan (${data.lots.length})`], ['links', `Mối nối (${data.links.length})`]] as const
            ).map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{t}</button>)}
          </div>
        </div>
      )}
      {data && tab === 'lots' && <DataGrid rows={data.lots} columns={lotCols} rowKey={(r) => r.lot_key} storageKey="lot-trace-lots" exportName="Truy xuat lo - lo lien quan"
        onOpen={(r) => { setItemId(r.item_id); setLot(r.lot); run(direction, r.item_id, r.lot); }} />}
      {data && tab === 'customers' && <DataGrid rows={data.customers} columns={custCols} rowKey={(r) => `${r.voucher_id}-${r.date}-${r.item_code}-${r.lot}-${r.quantity}`}
        storageKey="lot-trace-customers" exportName="Truy xuat lo - khach hang" onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)} emptyText="Lô chưa bán / giao cho khách" />}
      {data && tab === 'uses' && <DataGrid rows={data.uses} columns={useCols} rowKey={(r) => r.line_id} storageKey="lot-trace-uses" exportName="Truy xuat lo - lan xuat"
        onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)} emptyText="Lô chưa xuất" />}
      {data && tab === 'links' && <DataGrid rows={data.links} columns={linkCols} rowKey={(r) => `${r.parent_lot}>${r.child_lot}:${r.kind}`} storageKey="lot-trace-links"
        exportName="Truy xuat lo - moi noi" emptyText="Không có mối nối" />}
      {data && tab === 'sources' && (
        <>
          <DataGrid rows={data.suppliers} columns={supCols} rowKey={(r) => `${r.voucher_id}-${r.item_code}-${r.lot}-${r.date}`} storageKey="lot-trace-suppliers"
            exportName="Truy xuat lo - nha cung cap" onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)} emptyText="Không có lô nguồn từ nhà cung cấp" />
          {data.unlinked.length > 0 && (
            <div className="card" style={{ margin: 8, padding: 8 }} data-testid="trace-unlinked">
              <div className="card-title">NVL / linh kiện không theo dõi lô (không truy tiếp được)</div>
              <table className="plain-table">
                <thead><tr><th>Mã</th><th>Tên</th><th>ĐVT</th><th className="r">Số lượng xuất</th><th>Phiếu xuất</th></tr></thead>
                <tbody>{data.unlinked.map((u) => <tr key={u.item_code}><td>{u.item_code}</td><td>{u.item_name}</td><td>{u.unit}</td><td className="r">{qty(u.quantity)}</td><td>{u.voucher_nos}</td></tr>)}</tbody>
              </table>
            </div>
          )}
        </>
      )}
      {!data && <div className="muted pad c">Chọn mặt hàng, số lô rồi bấm Truy xuất.</div>}
      {recall && data && <RecallCreateDialog itemId={data.item_id} lot={data.lot} onClose={() => setRecall(false)}
        onDone={(id) => { setRecall(false); drillTo('inventory/recalls', { id }); }} />}
    </div>
  );
}

// ---------------------------------------------------------------- hồ sơ thu hồi

type RecallRow = {
  id: number; recall_no: string; recall_date: string; item_id: number; item_code: string; item_name: string; lot_no: string; reason: string; block_lots: boolean;
  status: 'open' | 'closed'; closed_date: string | null; lots: number; customers: number; pending: number; notified: number; returned: number; unrecoverable: number;
  sold: number; returned_qty: number; stock_left: number; progress: number;
};

function RecallCreateDialog({ itemId, lot, onClose, onDone }: { itemId: number | null; lot: string | null; onClose: () => void; onDone: (id: number) => void }) {
  const [v, setV] = useState({ item_id: itemId, lot, recall_date: isoToday() as string | null, reason: '', description: '', block_lots: true });
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  async function save() {
    if (!v.item_id || !v.lot) return setErr('Chọn mặt hàng và lô cần thu hồi.');
    if (!v.reason.trim()) return setErr('Ghi lý do thu hồi.');
    setBusy(true);
    try {
      const r = await post<{ id: number; recall_no: string; lots: number; customers: number }>('/lots/recalls', { ...v, reason: v.reason.trim(), description: v.description.trim() || null });
      toast(`Đã lập hồ sơ ${r.recall_no}: ${r.lots} lô, ${r.customers} lần bán cần thu hồi.`);
      onDone(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Lập hồ sơ thu hồi sản phẩm" onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Hồ sơ chụp kết quả truy xuôi của lô: các lô liên quan và các lần bán / giao hàng.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save} data-testid="recall-save">Lập hồ sơ</button></>}>
      <div className="toolbar" style={{ padding: 0, marginBottom: 8 }}>
        <LotPicker itemId={v.item_id} lot={v.lot} onChange={(i, l) => setV({ ...v, item_id: i, lot: l })} />
      </div>
      <div className="form-grid">
        <label className="fld"><span>Ngày lập hồ sơ<i className="req">*</i></span><DateInput value={v.recall_date} onChange={(x) => setV({ ...v, recall_date: x })} /></label>
        <label className="fld span2"><span>Lý do thu hồi<i className="req">*</i></span>
          <input className="inp" value={v.reason} maxLength={500} onChange={(e) => setV({ ...v, reason: e.target.value })} data-testid="recall-reason" /></label>
        <label className="fld span3"><span>Mô tả</span><textarea className="inp" rows={3} value={v.description} onChange={(e) => setV({ ...v, description: e.target.value })} /></label>
        <label className="fld fld-check span3"><input type="checkbox" checked={v.block_lots} onChange={(e) => setV({ ...v, block_lots: e.target.checked })} />
          Chặn lô: từ ngày lập hồ sơ không bán, giao hàng, đưa vào sản xuất các lô trong phạm vi (trả lại NCC, chuyển kho cách ly, xuất huỷ vẫn được)</label>
      </div>
    </Dialog>
  );
}

export function RecallScreen() {
  const drill = useState(() => takeDrill<{ id: number }>('inventory/recalls'))[0];
  const [status, setStatus] = useState<'open' | 'closed' | 'all'>('open');
  const [rows, setRows] = useState<RecallRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [open, setOpen] = useState<number | null>(drill?.id ?? null);
  const [creating, setCreating] = useState(false);
  function load() {
    setLoading(true);
    get<RecallRow[]>('/lots/recalls', { status }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [status]);
  const columns = useMemo<Column<RecallRow>[]>(() => [
    { key: 'status', title: 'Tình trạng', width: 100, align: 'center', value: (r) => (r.status === 'open' ? 'Đang mở' : 'Đã đóng'),
      render: (r) => <span className={'badge ' + (r.status === 'open' ? 'badge-err' : 'badge-ok')}>{r.status === 'open' ? 'Đang mở' : 'Đã đóng'}</span> },
    { key: 'recall_no', title: 'Số hồ sơ', width: 110, render: (r) => <span className="link">{r.recall_no}</span> },
    { key: 'recall_date', title: 'Ngày lập', type: 'date', width: 90 },
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 170 },
    { key: 'lot_no', title: 'Lô', width: 110 },
    { key: 'reason', title: 'Lý do', width: 200 },
    { key: 'block_lots', title: 'Chặn lô', width: 70, align: 'center', value: (r) => (r.block_lots ? 'Có' : 'Không') },
    { key: 'lots', title: 'Số lô', type: 'number', width: 60 },
    { key: 'customers', title: 'Lần bán', type: 'number', width: 70 },
    { key: 'pending', title: 'Chưa liên hệ', type: 'number', width: 80, cellClass: (r) => (r.pending > 0 ? 'text-err' : undefined) },
    { key: 'notified', title: 'Đã thông báo', type: 'number', width: 80 },
    { key: 'returned', title: 'Đã thu hồi', type: 'number', width: 76 },
    { key: 'unrecoverable', title: 'Không thu hồi được', type: 'number', width: 90 },
    { key: 'progress', title: 'Tiến độ %', type: 'number', decimals: 1, width: 76 },
    { key: 'sold', title: 'SL đã bán', type: 'number', decimals: 3, width: 84 },
    { key: 'returned_qty', title: 'SL đã trả lại', type: 'number', decimals: 3, width: 90 },
    { key: 'stock_left', title: 'Tồn lô trong kho', type: 'number', decimals: 3, width: 96 },
    { key: 'closed_date', title: 'Ngày đóng', type: 'date', width: 90 },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="recall-status">
          {([['open', 'Đang mở'], ['closed', 'Đã đóng'], ['all', 'Tất cả']] as const).map(([k, t]) => (
            <button key={k} className={status === k ? 'on' : ''} onClick={() => setStatus(k)}>{t}</button>
          ))}
        </div>
        <span className="grow" />
        {can('recall.edit') && <button className="btn btn-primary" onClick={() => setCreating(true)} data-testid="recall-new"><Plus size={14} /> Lập hồ sơ</button>}
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Hồ sơ thu hồi lập từ kết quả truy xuôi của lô: các lô liên quan (lô gốc, thành phẩm dùng lô, hàng khách trả lại) và các lần bán / giao hàng. Lô trong phạm vi
        bị chặn bán, giao hàng, đưa vào sản xuất từ ngày lập hồ sơ (nếu chọn chặn); chứng từ nhập của lô và chứng từ bán đã chụp bị khoá sửa đến khi đóng hồ sơ.
        Số khách đã trả lại lấy từ phiếu hàng bán trả lại chỉ ra lần bán. Bấm đúp để cập nhật tiến độ từng khách.
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r.id)} storageKey="lot-recalls"
        exportName="Ho so thu hoi san pham" emptyText="Không có hồ sơ thu hồi" />
      {open != null && <RecallDialog id={open} onClose={() => setOpen(null)} onChanged={load} />}
      {creating && <RecallCreateDialog itemId={null} lot={null} onClose={() => setCreating(false)} onDone={(id) => { setCreating(false); load(); setOpen(id); }} />}
    </div>
  );
}

type RecallDetail = {
  recall: { id: number; recall_no: string; recall_date: string; item_id: number; item_code: string; item_name: string; unit: string; lot_no: string; reason: string;
    description: string | null; block_lots: boolean; status: 'open' | 'closed'; closed_date: string | null; close_note: string | null; closed_by_name: string | null;
    created_by_name: string | null };
  lots: { id: number; item_id: number; item_code: string; item_name: string; unit: string; lot: string; lot_no: string | null; relation: string; depth: number;
    included: boolean; received: number; first_date: string | null; expiry_date: string | null; receipts: string | null; stock: number }[];
  customers: { id: number; partner_id: number | null; partner_code: string | null; partner_name: string | null; partner_phone: string | null; voucher_id: number | null;
    voucher_type: string | null; voucher_no: string | null; item_code: string; item_name: string; lot_no: string | null; sale_date: string; quantity: number;
    status: string; notified_date: string | null; contact: string | null; note: string | null; returned: number; return_nos: string | null;
    updated_by_name: string | null; updated_at: string | null }[];
};
type CustomerRow = RecallDetail['customers'][number];

function RecallDialog({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const [d, setD] = useState<RecallDetail | null>(null);
  const [tab, setTab] = useState<'customers' | 'lots'>('customers');
  const [head, setHead] = useState<{ reason: string; description: string; block_lots: boolean } | null>(null);
  const [cust, setCust] = useState<CustomerRow | null>(null);
  const [closing, setClosing] = useState(false);
  const canEdit = can('recall.edit');
  const canApprove = can('recall.approve');
  function load() {
    get<RecallDetail>(`/lots/recalls/${id}`).then((r) => {
      setD(r);
      setHead({ reason: r.recall.reason, description: r.recall.description ?? '', block_lots: r.recall.block_lots });
    }, (e) => toast(errorText(e), 'error'));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [id]);
  const isOpen = d?.recall.status === 'open';
  async function act(fn: () => Promise<unknown>, msg: string) {
    try {
      await fn();
      toast(msg);
      load();
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const custCols = useMemo<Column<CustomerRow>[]>(() => [
    { key: 'status', title: 'Tình trạng', width: 130, value: (r) => CUSTOMER_STATUS[r.status] ?? r.status,
      render: (r) => <span className={'badge ' + statusBadge(r.status)}>{CUSTOMER_STATUS[r.status] ?? r.status}</span> },
    { key: 'partner_code', title: 'Mã khách', width: 90 },
    { key: 'partner_name', title: 'Khách hàng', width: 190 },
    { key: 'partner_phone', title: 'Điện thoại', width: 100 },
    { key: 'voucher_no', title: 'Chứng từ bán', width: 120 },
    { key: 'sale_date', title: 'Ngày bán', type: 'date', width: 90 },
    { key: 'item_code', title: 'Mã hàng', width: 80 },
    { key: 'lot_no', title: 'Lô', width: 100 },
    { key: 'quantity', title: 'SL đã nhận', type: 'number', decimals: 3, width: 84, total: true },
    { key: 'returned', title: 'Đã trả lại', type: 'number', decimals: 3, width: 84, total: true },
    { key: 'return_nos', title: 'Phiếu trả lại', width: 130 },
    { key: 'notified_date', title: 'Ngày thông báo', type: 'date', width: 96 },
    { key: 'contact', title: 'Người liên hệ', width: 130 },
    { key: 'note', title: 'Ghi chú', width: 180 },
    { key: 'updated_by_name', title: 'Người cập nhật', width: 120 },
  ], []);
  const lotCols = useMemo<Column<RecallDetail['lots'][number]>[]>(() => [
    { key: 'included', title: 'Trong phạm vi', width: 96, align: 'center', value: (r) => (r.included ? 'Có' : 'Không'),
      render: (r) => <input type="checkbox" checked={r.included} disabled={!isOpen || !canEdit || r.relation === 'root'} aria-label={`Phạm vi lô ${r.lot}`}
        onChange={(e) => void act(() => put(`/lots/recalls/${id}/lots/${r.id}`, { included: e.target.checked }), e.target.checked ? 'Đã thêm lô vào phạm vi.' : 'Đã bỏ lô khỏi phạm vi.')} /> },
    { key: 'relation', title: 'Quan hệ', width: 140, value: (r) => RELATION[r.relation] ?? r.relation },
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 180 },
    { key: 'lot', title: 'Số lô', width: 110 },
    { key: 'receipts', title: 'Chứng từ nhập', width: 180 },
    { key: 'first_date', title: 'Ngày nhập', type: 'date', width: 90 },
    { key: 'expiry_date', title: 'Hạn dùng', type: 'date', width: 90 },
    { key: 'received', title: 'SL nhập', type: 'number', decimals: 3, width: 84 },
    { key: 'stock', title: 'Tồn trong kho', type: 'number', decimals: 3, width: 90, total: true },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [isOpen, canEdit, id]);
  if (!d || !head) return null;
  const r = d.recall;
  const done = d.customers.filter((c) => c.status === 'returned' || c.status === 'closed').length;
  const stock = d.lots.filter((l) => l.included).reduce((a, l) => a + Number(l.stock), 0);
  return (
    <Dialog title={`Hồ sơ thu hồi ${r.recall_no} — ${r.item_code} lô ${r.lot_no}`} onClose={onClose} width={1180}
      footer={<>
        <span className="muted small grow">
          Lập {fmtDate(r.recall_date)}{r.created_by_name ? ` · ${r.created_by_name}` : ''}{r.status === 'closed' ? ` · đóng ${fmtDate(r.closed_date)}${r.closed_by_name ? ` (${r.closed_by_name})` : ''}: ${r.close_note ?? ''}` : ''}
        </span>
        {isOpen && canApprove && d.customers.every((c) => c.status === 'pending') && (
          <button className="btn" onClick={async () => { if (await confirmDialog(`Xoá hồ sơ ${r.recall_no}? Lô được bỏ chặn.`)) { try { await del(`/lots/recalls/${id}`); toast('Đã xoá hồ sơ.'); onChanged(); onClose(); } catch (e) { toast(errorText(e), 'error'); } } }}>
            <Trash2 size={14} /> Xoá</button>
        )}
        {!isOpen && canApprove && <button className="btn" onClick={() => void act(() => post(`/lots/recalls/${id}/reopen`), 'Đã mở lại hồ sơ.')}><RotateCcw size={14} /> Mở lại</button>}
        {isOpen && canEdit && <button className="btn" onClick={() => void act(async () => {
          const x = await post<{ lots: number; customers: number }>(`/lots/recalls/${id}/refresh`);
          toast(`Thêm ${x.lots} lô, ${x.customers} lần bán.`);
        }, 'Đã cập nhật theo truy xuất.')} title="Truy xuôi lại lô: thêm lô, lần bán mới phát sinh (giữ lô đã bỏ khỏi phạm vi)" data-testid="recall-refresh"><RefreshCw size={14} /> Cập nhật theo truy xuất</button>}
        {isOpen && canApprove && <button className="btn btn-primary" onClick={() => setClosing(true)} data-testid="recall-close"><CheckCircle2 size={14} /> Đóng hồ sơ</button>}
        <button className="btn" onClick={() => drillTo('inventory/lot-trace', { itemId: r.item_id, lot: r.lot_no })}><ArrowLeftRight size={14} /> Truy xuất lô</button>
        <button className="btn" onClick={onClose}>Đóng</button>
      </>}>
      <div className="form-grid">
        <label className="fld span2"><span>Lý do thu hồi</span><input className="inp" value={head.reason} disabled={!isOpen || !canEdit} maxLength={500}
          onChange={(e) => setHead({ ...head, reason: e.target.value })} /></label>
        <label className="fld fld-check"><input type="checkbox" checked={head.block_lots} disabled={!isOpen || !canEdit} data-testid="recall-block"
          onChange={(e) => setHead({ ...head, block_lots: e.target.checked })} /> Chặn lô (không bán / giao / đưa vào sản xuất)</label>
        <label className="fld span2"><span>Mô tả</span><input className="inp" value={head.description} disabled={!isOpen || !canEdit}
          onChange={(e) => setHead({ ...head, description: e.target.value })} /></label>
        <div className="fld">{isOpen && canEdit && <button className="btn btn-sm" style={{ marginTop: 18 }}
          onClick={() => void act(() => put(`/lots/recalls/${id}`, { reason: head.reason, description: head.description || null, block_lots: head.block_lots }), 'Đã lưu.')}>
          <Save size={13} /> Lưu thông tin</button>}</div>
      </div>
      <div className="check-strip" data-testid="recall-progress" style={{ margin: '8px 0' }}>
        Tiến độ: {done}/{d.customers.length} lần bán đã xử lý ({d.customers.length ? fmtMoney((100 * done) / d.customers.length, 1) : '100'}%) ·
        chưa liên hệ {d.customers.filter((c) => c.status === 'pending').length} · đã thông báo {d.customers.filter((c) => c.status === 'notified').length} ·
        đã trả lại {qty(d.customers.reduce((a, c) => a + Number(c.returned), 0))}/{qty(d.customers.reduce((a, c) => a + Number(c.quantity), 0))} · tồn lô trong kho {qty(stock)}
        {r.block_lots && isOpen ? ' · đang chặn lô' : ''}
      </div>
      <div className="seg" style={{ marginBottom: 6 }}>
        <button className={tab === 'customers' ? 'on' : ''} onClick={() => setTab('customers')}>Khách hàng ({d.customers.length})</button>
        <button className={tab === 'lots' ? 'on' : ''} onClick={() => setTab('lots')}>Lô trong hồ sơ ({d.lots.length})</button>
      </div>
      <div style={{ height: 380, display: 'flex', flexDirection: 'column' }}>
        {tab === 'customers' && <DataGrid rows={d.customers} columns={custCols} rowKey={(c) => c.id} storageKey="lot-recall-customers" exportName={`Thu hoi ${r.recall_no} - khach hang`}
          onOpen={(c) => (isOpen && canEdit ? setCust(c) : c.voucher_id && openVoucher(c.voucher_type, c.voucher_id))} emptyText="Lô chưa bán / giao cho khách" />}
        {tab === 'lots' && <DataGrid rows={d.lots} columns={lotCols} rowKey={(l) => l.id} storageKey="lot-recall-lots" exportName={`Thu hoi ${r.recall_no} - lo`} />}
      </div>
      {cust && <CustomerDialog recallId={id} row={cust} recallDate={r.recall_date} onClose={() => setCust(null)} onSaved={() => { setCust(null); load(); onChanged(); }} />}
      {closing && <CloseDialog recallId={id} recallDate={r.recall_date} stock={stock} onClose={() => setClosing(false)} onDone={() => { setClosing(false); load(); onChanged(); }} />}
    </Dialog>
  );
}

function CustomerDialog({ recallId, row, recallDate, onClose, onSaved }: { recallId: number; row: CustomerRow; recallDate: string; onClose: () => void; onSaved: () => void }) {
  const [v, setV] = useState({ status: row.status, notified_date: row.notified_date ? row.notified_date.slice(0, 10) : null as string | null, contact: row.contact ?? '', note: row.note ?? '' });
  const [err, setErr] = useState('');
  async function save() {
    try {
      await put(`/lots/recalls/${recallId}/customers/${row.id}`, { ...v, contact: v.contact.trim() || null, note: v.note.trim() || null });
      toast('Đã cập nhật.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`${row.partner_code ?? 'Khách lẻ'} — ${row.voucher_no ?? ''} · ${row.item_code} lô ${row.lot_no ?? ''}`} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Đã nhận {qty(row.quantity)}, đã trả lại {qty(row.returned)} {row.return_nos ? `(${row.return_nos})` : ''} — lập phiếu hàng bán trả lại từ chứng từ bán để ghi số trả lại.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save} data-testid="customer-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Tình trạng</span>
          <select className="inp" value={v.status} onChange={(e) => setV({ ...v, status: e.target.value })} data-testid="customer-status">
            {Object.entries(CUSTOMER_STATUS).map(([k, t]) => <option key={k} value={k}>{t}</option>)}
          </select></label>
        <label className="fld"><span>Ngày thông báo{v.status === 'notified' || v.status === 'returned' ? <i className="req">*</i> : null}</span>
          <DateInput value={v.notified_date} onChange={(x) => setV({ ...v, notified_date: x })} /></label>
        <span className="muted small">Không trước ngày lập hồ sơ {fmtDate(recallDate)}.</span>
        <label className="fld span3"><span>Người liên hệ / cách liên hệ</span><input className="inp" value={v.contact} maxLength={200} onChange={(e) => setV({ ...v, contact: e.target.value })} /></label>
        <label className="fld span3"><span>Ghi chú{v.status === 'closed' ? <i className="req">*</i> : null}</span>
          <input className="inp" value={v.note} maxLength={500} placeholder={v.status === 'closed' ? 'Lý do không thu hồi được (khách đã dùng hết, không liên hệ được…)' : ''}
            onChange={(e) => setV({ ...v, note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}

function CloseDialog({ recallId, recallDate, stock, onClose, onDone }: { recallId: number; recallDate: string; stock: number; onClose: () => void; onDone: () => void }) {
  const [v, setV] = useState({ closed_date: isoToday() as string | null, note: '', release: false });
  const [err, setErr] = useState('');
  async function save() {
    try {
      await post(`/lots/recalls/${recallId}/close`, { ...v, note: v.note.trim() || null });
      toast('Đã đóng hồ sơ.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title="Đóng hồ sơ thu hồi" onClose={onClose} width={600}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save} data-testid="close-save">Đóng hồ sơ</button></>}>
      <div className="muted small" style={{ marginBottom: 8 }}>
        Đóng được khi mọi lần bán đã thu hồi hoặc không thu hồi được. Lô còn tồn trong kho ({qty(stock)}) phải trả nhà cung cấp / xuất huỷ trước, hoặc chọn giải phóng
        lô (đánh giá lại là dùng được). Đóng hồ sơ thì bỏ chặn lô. Ngày đóng không trước ngày lập {fmtDate(recallDate)}.
      </div>
      <div className="form-grid">
        <label className="fld"><span>Ngày đóng</span><DateInput value={v.closed_date} onChange={(x) => setV({ ...v, closed_date: x })} /></label>
        <label className="fld span2"><span>Kết quả thu hồi<i className="req">*</i></span><input className="inp" value={v.note} maxLength={500} onChange={(e) => setV({ ...v, note: e.target.value })} data-testid="close-note" /></label>
        {stock > 0 && <label className="fld fld-check span3"><input type="checkbox" checked={v.release} onChange={(e) => setV({ ...v, release: e.target.checked })} data-testid="close-release" />
          Giải phóng lô còn tồn {qty(stock)} (đánh giá lại là dùng được)</label>}
      </div>
    </Dialog>
  );
}
