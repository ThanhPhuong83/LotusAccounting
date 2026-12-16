import { useEffect, useMemo, useState } from 'react';
import { BookCheck, Boxes, ListRestart, Pencil, Play, Plus, RefreshCw, Trash2, Undo2, Unplug } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useBinStock } from '../../lib/binStock';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openTradeVoucher } from '../trade/tradeTypes';
import { printVoucher } from '../printVoucher';
import { SerialPickDialog } from '../trade/SerialPickDialog';

// ================================================================ Lắp ráp, tháo dỡ hàng hoá

type Kind = 'assemble' | 'disassemble';
type OrderRow = {
  id: number; kind: Kind; order_no: string; order_date: string; status: 'draft' | 'done'; quantity: number; description: string | null;
  product_code: string; product_name: string; unit: string; warehouse_code: string; bin_code: string | null; lines: number;
  out_voucher_id: number | null; out_voucher_no: string | null; in_voucher_id: number | null; in_voucher_no: string | null; value: number; done_date: string | null;
  extra_cost: number; cost_voucher_id: number | null; cost_voucher_no: string | null; unposted: boolean;
};
/** Chi phí thêm của lệnh (nhân công, thuê gia công, dịch vụ…): Nợ 154 / Có TK đối ứng khi thực hiện, cộng vào giá trị nhập kho. */
type CostLine = { description: string; account: string | null; partner_id: number | null; amount: number | null };
type DetailLine = {
  id: number; line_no: number; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; warehouse_id: number; warehouse_code: string;
  unit_cost: number | null; cost_amount: number | null; source_line_id: number | null; source_opening_id: number | null; lot: string | null;
  bin_id: number | null; bin_code: string | null; serials: string[]; track_serial: boolean;
  /** Tháo dỡ: số lô / hạn dùng của linh kiện nhập lại (159). */
  lot_no?: string | null; expiry_date?: string | null;
};
/** Lô còn hàng của mặt hàng đích danh (API /inventory/lots — theo từng kho). */
type Lot = {
  source_line_id: number | null; source_opening_id: number | null; voucher_no: string; voucher_date: string; remaining: number; warehouse_id: number;
  warehouse_remaining: number; lot_no?: string | null; expiry_date?: string | null;
};
const lotKey = (x: { source_line_id: number | null; source_opening_id: number | null }) =>
  x.source_line_id ? `L${x.source_line_id}` : x.source_opening_id ? `O${x.source_opening_id}` : '';
const fromLotKey = (k: string) => ({ source_line_id: k.startsWith('L') ? Number(k.slice(1)) : null, source_opening_id: k.startsWith('O') ? Number(k.slice(1)) : null });
type Detail = {
  id: number; kind: Kind; order_no: string; order_date: string; product_id: number; quantity: number; warehouse_id: number; description: string | null; status: string;
  lines: DetailLine[]; costs: { description: string | null; account: string; partner_id: number | null; amount: number }[]; cost_voucher_id: number | null; cost_voucher_no: string | null;
  source_line_id: number | null; source_opening_id: number | null; lot: string | null; bin_id: number | null; bin_code: string | null;
  serials: string[]; track_serial: boolean;
  /** Lắp ráp: số lô / hạn dùng của hàng lắp ráp xong (159). */
  lot_no?: string | null; expiry_date?: string | null;
};
type EditLine = {
  item_id: number | null; quantity: number | null; warehouse_id: number | null; source_line_id: number | null; source_opening_id: number | null; bin_id: number | null;
  serials: string[]; lot_no?: string; expiry_date?: string | null;
};
type Edit = {
  id: number | null; kind: Kind; order_date: string; product_id: number | null; quantity: number | null; warehouse_id: number | null; description: string; lines: EditLine[];
  costs: CostLine[]; source_line_id: number | null; source_opening_id: number | null; bin_id: number | null; serials: string[];
  lot_no: string; expiry_date: string | null;
};
const blankCost = (): CostLine => ({ description: '', account: '3341', partner_id: null, amount: null });

const KIND: Record<Kind, string> = { assemble: 'Lắp ráp', disassemble: 'Tháo dỡ' };

export function AssemblyScreen() {
  const items = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  // TK đối ứng chi phí thêm: TK chi tiết, trừ hàng tồn kho / dở dang 15x.
  const costAccOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_detail && a.is_active && !a.code.startsWith('15'))
    .map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const itemOpts = useMemo<ComboOption[]>(
    () => items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active !== false).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const [rows, setRows] = useState<OrderRow[]>([]);
  const [sel, setSel] = useState<number | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [edit, setEdit] = useState<Edit | null>(null);
  const [exec, setExec] = useState<{ id: number; date: string; post: boolean } | null>(null);
  const [busy, setBusy] = useState(false);
  // Lô còn hàng theo mặt hàng đích danh (nạp khi hộp thoại có hàng đích danh).
  const [lots, setLots] = useState<Record<number, Lot[]>>({});
  // Xuất phải chọn lô: tính giá đích danh hoặc theo dõi lô (159).
  const isSpecific = (id: number | null) => !!id && (items.find((x) => x.id === id)?.cost_method === 'specific' || !!items.find((x) => x.id === id)?.track_lot);
  // Nhập ghi số lô (trống = tự sinh với theo dõi lô) / hạn dùng.
  const lotIn = (id: number | null) => !!id && (!!items.find((x) => x.id === id)?.track_lot || !!items.find((x) => x.id === id)?.track_expiry);
  const expIn = (id: number | null) => !!id && !!items.find((x) => x.id === id)?.track_expiry;
  const lineLots = !!edit && edit.kind === 'disassemble' && edit.lines.some((l) => lotIn(l.item_id));
  const isSerial = (id: number | null) => !!id && !!items.find((x) => x.id === id)?.track_serial;
  // Hộp chọn serial: 'product' = hàng chính, số = dòng linh kiện.
  const [serialOf, setSerialOf] = useState<'product' | number | null>(null);
  useEffect(() => {
    if (!edit) return;
    const need = [...new Set([...(edit.kind === 'assemble' ? edit.lines.map((l) => l.item_id) : [edit.product_id])].filter((x): x is number => isSpecific(x)))];
    for (const id of need)
      get<Lot[]>('/inventory/lots', { itemId: id, date: edit.order_date }).then((r) => setLots((m) => ({ ...m, [id]: r })), () => undefined);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [edit?.kind, edit?.order_date, edit?.product_id, edit?.lines.map((l) => l.item_id).join(',')]);
  const lotOptions = (itemId: number | null, wh: number | null) => (itemId ? lots[itemId] ?? [] : []).filter((x) => x.warehouse_id === wh)
    .map((x) => ({ key: lotKey(x), label: `${x.lot_no ? `${x.lot_no} · ` : ''}${x.voucher_no} · ${fmtDate(x.voucher_date)}${x.expiry_date ? ` · HSD ${fmtDate(x.expiry_date)}` : ''} · còn ${fmtMoney(Math.min(x.remaining, x.warehouse_remaining), 3)}` }));
  const canEdit = can('voucher.edit');
  const canPost = can('voucher.post');
  // Vị trí trong kho (150): hàng chính + từng linh kiện; gợi ý vị trí đang chứa mặt hàng nhiều nhất.
  const bs = useBinStock(edit?.order_date ?? null);
  const binPh = (wh: number | null) => (bs.required(wh) ? 'Vị trí (bắt buộc)…' : 'Vị trí…');
  const lineBins = !!edit && edit.lines.some((l) => bs.whHasBins(l.warehouse_id));
  const lineSerials = !!edit && edit.lines.some((l) => isSerial(l.item_id));

  async function load(select?: number) {
    try {
      const r = await get<OrderRow[]>('/assembly-orders');
      setRows(r);
      const id = select ?? sel;
      if (id && r.some((x) => x.id === id)) pick(id); else { setSel(null); setDetail(null); }
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  useEffect(() => { load(); }, []); // eslint-disable-line react-hooks/exhaustive-deps

  function pick(id: number | null) {
    setSel(id);
    if (!id) { setDetail(null); return; }
    get<Detail>(`/assembly-orders/${id}`).then(setDetail, (e) => toast(errorText(e), 'error'));
  }
  const cur = rows.find((r) => r.id === sel) ?? null;

  function startNew(kind: Kind) {
    setEdit({ id: null, kind, order_date: isoToday(), product_id: null, quantity: 1, warehouse_id: whOpts[0] ? Number(whOpts[0].value) : null, description: '', lines: [], costs: [],
      source_line_id: null, source_opening_id: null, bin_id: null, serials: [], lot_no: '', expiry_date: null });
  }
  function startEdit() {
    if (!detail) return;
    setEdit({
      id: detail.id, kind: detail.kind, order_date: detail.order_date.slice(0, 10), product_id: detail.product_id, quantity: detail.quantity,
      warehouse_id: detail.warehouse_id, description: detail.description ?? '',
      lines: detail.lines.map((l) => ({ item_id: l.item_id, quantity: l.quantity, warehouse_id: l.warehouse_id, source_line_id: l.source_line_id, source_opening_id: l.source_opening_id,
        bin_id: l.bin_id, serials: l.serials ?? [], lot_no: l.lot_no ?? '', expiry_date: l.expiry_date ? l.expiry_date.slice(0, 10) : null })),
      source_line_id: detail.source_line_id, source_opening_id: detail.source_opening_id, bin_id: detail.bin_id, serials: detail.serials ?? [],
      lot_no: detail.lot_no ?? '', expiry_date: detail.expiry_date ? detail.expiry_date.slice(0, 10) : null,
      costs: detail.costs.map((c) => ({ description: c.description ?? '', account: c.account, partner_id: c.partner_id, amount: c.amount })),
    });
  }
  async function fillBom(e: Edit) {
    if (!e.product_id) { toast('Chọn hàng trước.', 'error'); return; }
    try {
      const b = await get<{ item_id: number; quantity: number }[]>(`/assembly-orders/bom/${e.product_id}?quantity=${e.quantity ?? 1}&date=${e.order_date}`);
      if (!b.length) { toast('Mặt hàng chưa có định mức — khai báo ở Giá thành › Định mức nguyên vật liệu, hoặc nhập dòng linh kiện.', 'error'); return; }
      setEdit({ ...e, lines: b.map((x) => ({ item_id: x.item_id, quantity: x.quantity, warehouse_id: e.warehouse_id, source_line_id: null, source_opening_id: null,
        bin_id: bs.suggest(x.item_id, e.warehouse_id, e.kind === 'disassemble'), serials: [] })) });
    } catch (err) {
      toast(errorText(err), 'error');
    }
  }
  async function save() {
    if (!edit) return;
    setBusy(true);
    try {
      const body = {
        kind: edit.kind, order_date: edit.order_date, product_id: edit.product_id, quantity: edit.quantity ?? 0, warehouse_id: edit.warehouse_id,
        description: edit.description || null, bin_id: bs.whHasBins(edit.warehouse_id) ? edit.bin_id : null,
        lines: edit.lines.filter((l) => l.item_id).map((l) => ({ item_id: l.item_id, quantity: l.quantity ?? 0, warehouse_id: l.warehouse_id,
          bin_id: bs.whHasBins(l.warehouse_id) ? l.bin_id : null,
          source_line_id: edit.kind === 'assemble' ? l.source_line_id : null, source_opening_id: edit.kind === 'assemble' ? l.source_opening_id : null,
          serials: isSerial(l.item_id) ? l.serials : [],
          lot_no: edit.kind === 'disassemble' && lotIn(l.item_id) ? (l.lot_no ?? '').trim() || null : null,
          expiry_date: edit.kind === 'disassemble' && expIn(l.item_id) ? l.expiry_date ?? null : null })),
        serials: isSerial(edit.product_id) ? edit.serials : [],
        lot_no: edit.kind === 'assemble' && lotIn(edit.product_id) ? edit.lot_no.trim() || null : null,
        expiry_date: edit.kind === 'assemble' && expIn(edit.product_id) ? edit.expiry_date : null,
        source_line_id: edit.kind === 'disassemble' ? edit.source_line_id : null, source_opening_id: edit.kind === 'disassemble' ? edit.source_opening_id : null,
        costs: edit.costs.filter((c) => c.amount || c.description.trim()).map((c) => ({ ...c, description: c.description.trim() || null, amount: c.amount ?? 0 })),
      };
      const r = edit.id ? await put<{ id: number }>(`/assembly-orders/${edit.id}`, body) : await post<{ id: number; order_no: string }>('/assembly-orders', body);
      setEdit(null);
      toast(edit.id ? 'Đã lưu lệnh.' : `Đã lập lệnh ${(r as { order_no?: string }).order_no ?? ''}.`);
      await load(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function execute() {
    if (!exec) return;
    setBusy(true);
    try {
      const r = await post<{ out_voucher_no: string; in_voucher_no: string; cost_voucher_no: string | null; value: number; extra_cost: number; total: number; warning: string | null }>(
        `/assembly-orders/${exec.id}/execute`, { date: exec.date, post: exec.post && canPost });
      setExec(null);
      toast(r.cost_voucher_no
        ? `Đã lập ${r.out_voucher_no} + ${r.cost_voucher_no} + ${r.in_voucher_no}: linh kiện ${fmtMoney(r.value)} + chi phí ${fmtMoney(r.extra_cost)} = ${fmtMoney(r.total)}.`
        : `Đã lập ${r.out_voucher_no} + ${r.in_voucher_no}, giá trị ${fmtMoney(r.value)}.`);
      if (r.warning) toast(r.warning, 'error');
      await load(exec.id);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  /** Ghi sổ cả bộ phiếu nháp của lệnh (xuất, chi phí thêm, nhập) theo đúng thứ tự trong một lần. */
  async function postDocs() {
    if (!cur?.out_voucher_id) return;
    setBusy(true);
    try {
      await post(`/trade-vouchers/${cur.out_voucher_id}/post`);
      toast(`Đã ghi sổ phiếu của lệnh ${cur.order_no}.`);
      await load(cur.id);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function undo() {
    if (!cur || !(await confirmDialog(`Huỷ thực hiện lệnh ${cur.order_no}? Phiếu ${[cur.out_voucher_no, cur.cost_voucher_no, cur.in_voucher_no].filter(Boolean).join(', ')} sẽ bị xoá.`,
      { danger: true, okText: 'Huỷ thực hiện' }))) return;
    try {
      await post(`/assembly-orders/${cur.id}/undo`, {});
      toast('Đã huỷ thực hiện.');
      await load(cur.id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove() {
    if (!cur || !(await confirmDialog(`Xoá lệnh ${cur.order_no}?${cur.status === 'done' ? ' Hai phiếu kho đã lập cũng bị xoá.' : ''}`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/assembly-orders/${cur.id}`);
      toast('Đã xoá lệnh.');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<OrderRow>[]>(() => [
    { key: 'order_no', title: 'Số lệnh', width: 110 },
    { key: 'order_date', title: 'Ngày', width: 95, value: (r) => fmtDate(r.order_date) },
    { key: 'kind', title: 'Loại', width: 80, value: (r) => KIND[r.kind] },
    { key: 'product_code', title: 'Mã hàng', width: 110 },
    { key: 'product_name', title: 'Tên hàng', width: 220 },
    { key: 'quantity', title: 'Số lượng', width: 90, align: 'right', value: (r) => r.quantity, render: (r) => fmtMoney(r.quantity, 3) },
    { key: 'warehouse_code', title: 'Kho', width: 70 },
    { key: 'bin_code', title: 'Vị trí', width: 70 },
    { key: 'lines', title: 'Linh kiện', width: 75, align: 'right' },
    { key: 'value', title: 'Giá trị linh kiện', width: 120, align: 'right', value: (r) => r.value, render: (r) => (r.status === 'done' ? fmtMoney(r.value) : ''), total: true },
    { key: 'extra_cost', title: 'Chi phí thêm', width: 110, align: 'right', value: (r) => r.extra_cost, render: (r) => (r.extra_cost ? fmtMoney(r.extra_cost) : ''), total: true },
    {
      key: 'status', title: 'Trạng thái', width: 105, value: (r) => (r.status !== 'done' ? 'Chưa thực hiện' : r.unposted ? 'Chờ ghi sổ' : 'Đã thực hiện'),
      render: (r) => <span className={'badge ' + (r.status !== 'done' ? '' : r.unposted ? 'badge-warn' : 'badge-ok')}>{r.status !== 'done' ? 'Chưa thực hiện' : r.unposted ? 'Chờ ghi sổ' : 'Đã thực hiện'}</span>,
    },
    {
      key: 'vouchers', title: 'Phiếu xuất / chi phí / nhập', width: 260, value: (r) => [r.out_voucher_no, r.cost_voucher_no, r.in_voucher_no].filter(Boolean).join(' / '),
      render: (r) => (r.status === 'done' ? (
        <span>
          <button type="button" className="link-btn" onClick={(e) => { e.stopPropagation(); openTradeVoucher('XK', r.out_voucher_id!); }}>{r.out_voucher_no}</button>{' / '}
          {r.cost_voucher_no && <><button type="button" className="link-btn" onClick={(e) => { e.stopPropagation(); printVoucher(r.cost_voucher_id!); }}>{r.cost_voucher_no}</button>{' / '}</>}
          <button type="button" className="link-btn" onClick={(e) => { e.stopPropagation(); openTradeVoucher('NK', r.in_voucher_id!); }}>{r.in_voucher_no}</button>
        </span>
      ) : ''),
    },
    { key: 'description', title: 'Diễn giải', width: 220 },
  ], []);

  const prodName = (id: number | null) => items.find((i) => i.id === id);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => startNew('assemble')}><Boxes size={14} /> Lệnh lắp ráp</button>
        <button className="btn" disabled={!canEdit} onClick={() => startNew('disassemble')}><Unplug size={14} /> Lệnh tháo dỡ</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || !cur || cur.status === 'done' || !detail} onClick={startEdit}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !cur || cur.status === 'done'} onClick={() => cur && setExec({ id: cur.id, date: cur.order_date.slice(0, 10), post: true })}>
          <Play size={14} /> Thực hiện</button>
        <button className="btn" disabled={busy || !canPost || !cur?.unposted} onClick={postDocs} title="Ghi sổ phiếu xuất, chi phí thêm, phiếu nhập đang nháp của lệnh"><BookCheck size={14} /> Ghi sổ</button>
        <button className="btn" disabled={!canEdit || !cur || cur.status !== 'done'} onClick={undo}><Undo2 size={14} /> Huỷ thực hiện</button>
        <button className="btn" disabled={!canEdit || !cur} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <button className="btn" onClick={() => load()}><RefreshCw size={14} /> Tải lại</button>
      </div>
      <div className="split-fill" style={{ gap: 8 }}>
        <div style={{ flex: 3, minHeight: 0, display: 'flex', flexDirection: 'column' }}>
          <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel ?? undefined} onSelect={(r) => pick(r.id)} onOpen={() => canEdit && cur?.status !== 'done' && startEdit()}
            storageKey="assembly-orders" exportName="Lenh lap rap thao do"
            emptyText="Chưa có lệnh. Lắp ráp: xuất linh kiện, nhập hàng lắp ráp đúng bằng giá trị linh kiện. Tháo dỡ: xuất hàng, nhập lại linh kiện." />
        </div>
        {detail && (
          <div className="card" style={{ flex: 2, minHeight: 0, overflow: 'auto', padding: 10 }}>
            <div className="card-title">
              {KIND[detail.kind]} {detail.order_no}: {fmtMoney(detail.quantity, 3)} {prodName(detail.product_id)?.unit} {prodName(detail.product_id)?.code} — {prodName(detail.product_id)?.name}
              {detail.lot && <span className="muted small"> · lô {detail.lot}</span>}
              {detail.lot_no && <span className="muted small" data-testid="assembly-lot"> · lô nhập {detail.lot_no}{detail.expiry_date ? ` (HSD ${fmtDate(detail.expiry_date)})` : ''}</span>}
              {detail.bin_code && <span className="muted small"> · vị trí {detail.bin_code}</span>}
              {detail.serials?.length > 0 && <span className="muted small"> · serial {detail.serials.join(', ')}</span>}
            </div>
            <div className="muted small" style={{ marginBottom: 6 }}>
              {detail.kind === 'assemble'
                ? 'Linh kiện xuất ra (Nợ 154 / Có TK kho), chi phí thêm Nợ 154, hàng lắp ráp nhập vào (Nợ TK kho / Có 154) bằng giá trị linh kiện + chi phí thêm.'
                : 'Hàng tháo dỡ xuất ra (Nợ 154), chi phí thêm Nợ 154, linh kiện nhập lại (Có 154) chia giá trị theo giá mua × số lượng.'}
              {' '}Sau khi Tính giá xuất kho cuối tháng, giá trị phiếu nhập tự cập nhật theo giá xuất.
            </div>
            <table className="plain-table">
              <thead><tr><th>#</th><th>Mã linh kiện</th><th>Tên</th><th>ĐVT</th><th className="r">Số lượng</th><th>Kho</th>
                {detail.lines.some((l) => l.bin_code) && <th>Vị trí</th>}{detail.lines.some((l) => l.lot) && <th>Lô</th>}
                {detail.lines.some((l) => l.serials?.length) && <th>Serial</th>}<th className="r">Đơn giá</th><th className="r">Giá trị</th></tr></thead>
              <tbody>
                {detail.lines.map((l) => (
                  <tr key={l.id}>
                    <td>{l.line_no}</td><td>{l.item_code}</td><td>{l.item_name}</td><td>{l.unit}</td><td className="r">{fmtMoney(l.quantity, 3)}</td><td>{l.warehouse_code}</td>
                    {detail.lines.some((x) => x.bin_code) && <td>{l.bin_code ?? ''}</td>}
                    {detail.lines.some((x) => x.lot) && <td>{l.lot ?? ''}</td>}
                    {detail.lines.some((x) => x.serials?.length) && <td className="small">{(l.serials ?? []).join(', ')}</td>}
                    <td className="r">{l.unit_cost != null ? fmtMoney(l.unit_cost) : ''}</td><td className="r">{l.cost_amount != null ? fmtMoney(l.cost_amount) : ''}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {detail.costs.length > 0 && (<>
              <div className="section-title" style={{ marginTop: 10 }}>Chi phí thêm{detail.cost_voucher_no ? ` — phiếu ${detail.cost_voucher_no}` : ''}</div>
              <table className="plain-table">
                <thead><tr><th>Diễn giải</th><th>TK Có</th><th>Đối tượng</th><th className="r">Số tiền</th></tr></thead>
                <tbody>
                  {detail.costs.map((c, k) => (
                    <tr key={k}><td>{c.description ?? ''}</td><td>{c.account}</td><td>{partners.find((p) => p.id === c.partner_id)?.name ?? ''}</td>
                      <td className="r">{fmtMoney(c.amount)}</td></tr>
                  ))}
                  <tr className="b"><td colSpan={3}>Cộng</td><td className="r">{fmtMoney(detail.costs.reduce((s, c) => s + c.amount, 0))}</td></tr>
                </tbody>
              </table>
            </>)}
          </div>
        )}
      </div>

      {edit && (
        <Dialog title={`${edit.id ? 'Sửa' : 'Lập'} lệnh ${KIND[edit.kind].toLowerCase()}`} onClose={() => setEdit(null)} width={lineBins ? 980 : 860}
          footer={<>
            <button className="btn" onClick={() => setEdit(null)}>Đóng</button>
            <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu lệnh</button>
          </>}>
          <div className="form-grid" style={{ display: 'grid', gridTemplateColumns: '140px minmax(0, 1fr) 140px minmax(0, 1fr)', gap: '8px 12px', alignItems: 'center' }}>
            <label>Ngày</label><DateInput value={edit.order_date} onChange={(v) => setEdit({ ...edit, order_date: v ?? isoToday() })} />
            <label>Kho {edit.kind === 'assemble' ? 'nhập hàng' : 'xuất hàng'}</label>
            <Combo value={edit.warehouse_id ? String(edit.warehouse_id) : null} options={whOpts}
              onChange={(v) => setEdit({ ...edit, warehouse_id: v ? Number(v) : null, bin_id: bs.suggest(edit.product_id, v ? Number(v) : null, edit.kind === 'assemble') })} />
            <label>Hàng {edit.kind === 'assemble' ? 'lắp ráp' : 'tháo dỡ'}</label>
            <Combo value={edit.product_id ? String(edit.product_id) : null} options={itemOpts} dropdownWidth={420}
              onChange={(v) => setEdit({ ...edit, product_id: v ? Number(v) : null, bin_id: bs.suggest(v ? Number(v) : null, edit.warehouse_id, edit.kind === 'assemble') })} />
            <label>Số lượng</label><MoneyInput value={edit.quantity} decimals={3} onChange={(v) => setEdit({ ...edit, quantity: v })} />
            {bs.whHasBins(edit.warehouse_id) && (<>
              <label title={edit.kind === 'assemble' ? 'Vị trí (ngăn / kệ) để hàng lắp ráp xong' : 'Vị trí (ngăn / kệ) lấy hàng đem tháo'}>
                Vị trí {edit.kind === 'assemble' ? 'để hàng' : 'lấy hàng'}</label>
              <div style={{ gridColumn: 'span 3', maxWidth: 320 }}>
                <Combo value={edit.bin_id ? String(edit.bin_id) : null} options={bs.options(edit.warehouse_id, edit.product_id, edit.bin_id)} showValue allowClear dropdownWidth={300}
                  placeholder={binPh(edit.warehouse_id)} onChange={(v) => setEdit({ ...edit, bin_id: v ? Number(v) : null })} />
              </div>
            </>)}
            {edit.kind === 'disassemble' && isSpecific(edit.product_id) && (<>
              <label title="Hàng tính giá đích danh: lô của hàng đem tháo (ở kho xuất hàng)">Lô hàng tháo</label>
              <select className="inp" style={{ gridColumn: 'span 3' }} value={lotKey(edit)} onChange={(e) => setEdit({ ...edit, ...fromLotKey(e.target.value) })}>
                <option value="">Tự chọn khi thực hiện (lô nhập trước)</option>
                {lotOptions(edit.product_id, edit.warehouse_id).map((o) => <option key={o.key} value={o.key}>{o.label}</option>)}
              </select>
            </>)}
            {edit.kind === 'assemble' && lotIn(edit.product_id) && (<>
              <label title="Số lô của hàng lắp ráp xong — mặt hàng theo dõi lô để trống thì tự sinh theo mẫu ở Tuỳ chọn đơn vị khi thực hiện">Số lô hàng lắp ráp</label>
              <input className="inp" data-testid="assembly-lot-no" value={edit.lot_no} maxLength={60} placeholder="trống = tự sinh khi thực hiện"
                onChange={(e) => setEdit({ ...edit, lot_no: e.target.value })} />
              <label>Hạn dùng{expIn(edit.product_id) ? ' (bắt buộc)' : ''}</label>
              {expIn(edit.product_id) ? <DateInput value={edit.expiry_date} onChange={(v) => setEdit({ ...edit, expiry_date: v })} /> : <span className="muted small">—</span>}
            </>)}
            {isSerial(edit.product_id) && (<>
              <label title={edit.kind === 'assemble' ? 'Serial của hàng lắp ráp xong (nhập mới)' : 'Serial của hàng đem tháo (đang ở kho xuất hàng)'}>Serial hàng</label>
              <div style={{ gridColumn: 'span 3' }}>
                <button type="button" data-testid="product-serials"
                  className={'link-btn small ' + (edit.serials.length === Number(edit.quantity ?? 0) ? 'link' : 'text-err')} onClick={() => setSerialOf('product')}>
                  Serial {edit.serials.length}/{fmtMoney(edit.quantity ?? 0, 0)}</button>
                {edit.serials.length > 0 && <span className="muted small"> {edit.serials.join(', ')}</span>}
              </div>
            </>)}
            <label>Diễn giải</label>
            <input className="inp" style={{ gridColumn: 'span 3' }} value={edit.description} onChange={(e) => setEdit({ ...edit, description: e.target.value })} />
          </div>
          <div className="row-inline" style={{ margin: '10px 0 6px', gap: 8 }}>
            <b>Linh kiện</b>
            <button className="btn btn-sm" onClick={() => fillBom(edit)}><ListRestart size={13} /> Lấy theo định mức</button>
            <button className="btn btn-sm" onClick={() => setEdit({ ...edit, lines: [...edit.lines, { item_id: null, quantity: null, warehouse_id: edit.warehouse_id, source_line_id: null, source_opening_id: null, bin_id: null, serials: [] }] })}>
              <Plus size={13} /> Thêm dòng</button>
            <span className="muted small">Để trống thì lấy theo định mức khi lưu.{edit.kind === 'assemble' && ' Hàng đích danh lấy từ nhiều lô: thêm dòng cùng linh kiện, mỗi dòng một lô.'}</span>
          </div>
          <table className="plain-table">
            <thead><tr><th style={{ width: 30 }}>#</th><th>Linh kiện</th><th style={{ width: 110 }} className="r">Số lượng</th><th style={{ width: lineBins ? 140 : 170 }}>Kho {edit.kind === 'assemble' ? 'xuất' : 'nhập'}</th>
              {lineBins && <th style={{ width: 140 }} title={edit.kind === 'assemble' ? 'Vị trí lấy linh kiện' : 'Vị trí để linh kiện tháo ra'}>Vị trí {edit.kind === 'assemble' ? 'lấy' : 'để'}</th>}
              {edit.kind === 'assemble' && <th style={{ width: lineBins ? 190 : 230 }} title="Hàng tính giá đích danh: chọn lô xuất; để trống thì khi thực hiện tự chọn lô nhập trước">Lô xuất</th>}
              {lineLots && <th style={{ width: 200 }} title="Linh kiện theo dõi lô / hạn dùng: số lô nhập lại (trống = tự sinh), hạn dùng">Lô nhập</th>}
              {lineSerials && <th style={{ width: 80 }} title={edit.kind === 'assemble' ? 'Serial linh kiện lấy ra' : 'Serial linh kiện thu hồi'}>Serial</th>}
              <th style={{ width: 36 }} /></tr></thead>
            <tbody>
              {edit.lines.map((l, i) => {
                const set = (p: Partial<EditLine>) => setEdit({ ...edit, lines: edit.lines.map((x, k) => (k === i ? { ...x, ...p } : x)) });
                return (
                  <tr key={i}>
                    <td>{i + 1}</td>
                    <td><Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts.filter((o) => o.value !== String(edit.product_id))} dropdownWidth={420}
                      onChange={(v) => set({ item_id: v ? Number(v) : null, source_line_id: null, source_opening_id: null, bin_id: bs.suggest(v ? Number(v) : null, l.warehouse_id, edit.kind === 'disassemble') })} /></td>
                    <td><MoneyInput value={l.quantity} decimals={3} onChange={(v) => set({ quantity: v })} /></td>
                    <td><Combo value={l.warehouse_id ? String(l.warehouse_id) : null} options={whOpts}
                      onChange={(v) => set({ warehouse_id: v ? Number(v) : null, source_line_id: null, source_opening_id: null, bin_id: bs.suggest(l.item_id, v ? Number(v) : null, edit.kind === 'disassemble') })} /></td>
                    {lineBins && <td>{bs.whHasBins(l.warehouse_id)
                      ? <Combo value={l.bin_id ? String(l.bin_id) : null} options={bs.options(l.warehouse_id, l.item_id, l.bin_id)} showValue allowClear dropdownWidth={300}
                          placeholder={binPh(l.warehouse_id)} onChange={(v) => set({ bin_id: v ? Number(v) : null })} />
                      : <span className="muted small">—</span>}</td>}
                    {edit.kind === 'assemble' && <td>{isSpecific(l.item_id)
                      ? <select className="inp" value={lotKey(l)} onChange={(e) => set(fromLotKey(e.target.value))}>
                          <option value="">Tự chọn (lô nhập trước)</option>
                          {lotOptions(l.item_id, l.warehouse_id).map((o) => <option key={o.key} value={o.key}>{o.label}</option>)}
                        </select>
                      : <span className="muted small">—</span>}</td>}
                    {lineLots && <td>{lotIn(l.item_id)
                      ? <div style={{ display: 'flex', gap: 4 }}>
                          <input className="inp" style={{ width: 96 }} value={l.lot_no ?? ''} maxLength={60} placeholder="tự sinh" aria-label={`Số lô dòng ${i + 1}`}
                            onChange={(e) => set({ lot_no: e.target.value })} />
                          {expIn(l.item_id) && <span style={{ width: 120 }}><DateInput value={l.expiry_date ?? null} onChange={(v) => set({ expiry_date: v })} /></span>}
                        </div>
                      : <span className="muted small">—</span>}</td>}
                    {lineSerials && <td>{isSerial(l.item_id)
                      ? <button type="button" className={'link-btn small ' + (l.serials.length === Number(l.quantity ?? 0) ? 'link' : 'text-err')} onClick={() => setSerialOf(i)}>
                          {l.serials.length}/{fmtMoney(l.quantity ?? 0, 0)}</button>
                      : <span className="muted small">—</span>}</td>}
                    <td><button className="icon-btn" title="Bỏ dòng" onClick={() => setEdit({ ...edit, lines: edit.lines.filter((_, k) => k !== i) })}><Trash2 size={13} /></button></td>
                  </tr>
                );
              })}
              {edit.lines.length === 0 && <tr><td colSpan={7} className="muted c">Chưa có dòng — bấm "Lấy theo định mức" hoặc "Thêm dòng".</td></tr>}
            </tbody>
          </table>
          <div className="row-inline" style={{ margin: '12px 0 6px', gap: 8 }}>
            <b>Chi phí thêm</b>
            <button className="btn btn-sm" onClick={() => setEdit({ ...edit, costs: [...edit.costs, blankCost()] })}><Plus size={13} /> Thêm chi phí</button>
            <span className="muted small">Nhân công (3341), thuê gia công (331), chi tiền (111 / 112)… — ghi Nợ 154 khi thực hiện, cộng vào giá trị nhập kho.</span>
          </div>
          {edit.costs.length > 0 && (
            <table className="plain-table">
              <thead><tr><th>Diễn giải</th><th style={{ width: 130 }}>TK Có</th><th style={{ width: 210 }}>Đối tượng</th><th className="r" style={{ width: 140 }}>Số tiền</th><th style={{ width: 36 }} /></tr></thead>
              <tbody>
                {edit.costs.map((c, i) => {
                  const set = (p: Partial<CostLine>) => setEdit({ ...edit, costs: edit.costs.map((x, k) => (k === i ? { ...x, ...p } : x)) });
                  return (
                    <tr key={i}>
                      <td><input className="inp" value={c.description} placeholder="VD: Công lắp ráp" onChange={(e) => set({ description: e.target.value })} /></td>
                      <td><Combo value={c.account} options={costAccOpts} showValue dropdownWidth={360} onChange={(v) => set({ account: v })} /></td>
                      <td><Combo value={c.partner_id ? String(c.partner_id) : null} options={partnerOpts} showValue allowClear dropdownWidth={360} onChange={(v) => set({ partner_id: v ? Number(v) : null })} /></td>
                      <td><MoneyInput value={c.amount} onChange={(v) => set({ amount: v })} /></td>
                      <td><button className="icon-btn" title="Bỏ dòng" onClick={() => setEdit({ ...edit, costs: edit.costs.filter((_, k) => k !== i) })}><Trash2 size={13} /></button></td>
                    </tr>
                  );
                })}
                <tr className="b"><td colSpan={3}>Cộng chi phí thêm</td><td className="r">{fmtMoney(edit.costs.reduce((s, c) => s + (c.amount ?? 0), 0))}</td><td /></tr>
              </tbody>
            </table>
          )}
        </Dialog>
      )}

      {edit && serialOf !== null && (() => {
        const prod = serialOf === 'product';
        const line = prod ? null : edit.lines[serialOf];
        const itemId = prod ? edit.product_id : line?.item_id ?? null;
        if (!itemId) return null;
        const it = items.find((x) => x.id === itemId);
        // Lắp ráp: hàng chính nhập mới, linh kiện lấy ra; tháo dỡ: ngược lại.
        const mode = (prod ? edit.kind === 'assemble' : edit.kind === 'disassemble') ? 'in' : 'out';
        return (
          <SerialPickDialog itemId={itemId} itemLabel={`${it?.code ?? ''} – ${it?.name ?? ''}`} mode={mode}
            warehouseId={prod ? edit.warehouse_id : line!.warehouse_id} date={edit.order_date} voucherId={null} partnerId={null}
            quantity={Number(prod ? edit.quantity ?? 0 : line!.quantity ?? 0)} value={prod ? edit.serials : line!.serials}
            onClose={() => setSerialOf(null)}
            onOk={(s) => {
              setEdit(prod ? { ...edit, serials: s } : { ...edit, lines: edit.lines.map((x, k) => (k === serialOf ? { ...x, serials: s } : x)) });
              setSerialOf(null);
            }} />
        );
      })()}

      {exec && (
        <Dialog title="Thực hiện lệnh" onClose={() => setExec(null)} width={460}
          footer={<>
            <button className="btn" onClick={() => setExec(null)}>Đóng</button>
            <button className="btn btn-primary" disabled={busy} onClick={execute}><Play size={14} /> Thực hiện</button>
          </>}>
          <div className="muted small" style={{ marginBottom: 8 }}>Lập phiếu xuất kho{(cur?.extra_cost ?? 0) > 0 ? `, phiếu kế toán chi phí thêm ${fmtMoney(cur!.extra_cost)}` : ''} và phiếu nhập
            kho qua TK 154 vào ngày:</div>
          <div style={{ display: 'grid', gridTemplateColumns: '120px minmax(0, 1fr)', gap: 8, alignItems: 'center' }}>
            <label>Ngày hạch toán</label><DateInput value={exec.date} onChange={(v) => setExec({ ...exec, date: v ?? exec.date })} />
            <span />
            <label className="tb-field"><input type="checkbox" checked={exec.post && canPost} disabled={!canPost} onChange={(e) => setExec({ ...exec, post: e.target.checked })} /> Ghi sổ luôn (bỏ chọn khi phiếu phải duyệt)</label>
          </div>
        </Dialog>
      )}
    </div>
  );
}
