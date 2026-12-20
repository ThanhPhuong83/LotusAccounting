import { useEffect, useMemo, useState } from 'react';
import { ArrowRightLeft, Ban, CheckCircle2, CornerUpLeft, PackageCheck, PackageX, Pencil, Plus, RefreshCw, RotateCcw, Trash2, Truck } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { openTradeVoucher } from '../trade/tradeTypes';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { usePlants } from '../../lib/plants';
import { can } from '../../lib/session';
import '../../styles/plan.css';
import { EINV_STATUS } from '../einvoice/EInvoiceScreens';

// ================================================================ Điều chuyển giữa nhà máy (270)

type Stage = 'new' | 'transit' | 'partial' | 'received' | 'done' | 'cancelled';
type Row = { id: number; transfer_no: string; order_date: string; ship_date: string; due_date: string; status: 'open' | 'done' | 'cancelled'; stage: Stage; overdue: boolean; note: string | null; from_plant: string; to_plant: string;
  from_warehouse: string; to_warehouse: string; items: string };
type Line = { item_id: number; item_code: string; item_name: string; unit: string; track_serial: boolean; note: string | null; quantity: number; shipped: number; received: number; returned: number; lost: number; in_transit: number; to_ship: number };
type Kind = 'ship' | 'receive' | 'return' | 'loss';
type Move = { id: number; kind: Kind; move_date: string; reason: string | null; voucher_id: number; voucher_no: string; voucher_type: string; voucher_status: string; created_by_name: string | null; items: string;
  einvoice_id: number | null; einvoice_status: string; einvoice_label: string | null };
type Detail = { id: number; transfer_no: string; order_date: string; ship_date: string; due_date: string; from_warehouse_id: number; to_warehouse_id: number; status: Row['status']; note: string | null; lines: Line[]; moves: Move[] };

const STAGE: Record<Stage, [string, string]> = { new: ['Chưa xuất', ''], transit: ['Đang đi đường', 'badge-warn'], partial: ['Nhận một phần', 'badge-warn'], received: ['Đã nhận đủ', 'badge-ok'], done: ['Kết thúc', 'badge-ok'], cancelled: ['Đã huỷ', ''] };
const KIND: Record<Kind, string> = { ship: 'Xuất đi', receive: 'Nhận', return: 'Trả lại nơi xuất', loss: 'Hao hụt' };
const q = (v: number) => (Number(v) ? fmtMoney(Number(v), 3) : '');

export function PlantTransferScreen() {
  const { enabled } = usePlants();
  const [drill] = useState(() => takeDrill<{ open?: number }>('inventory/plant-transfers'));
  const [status, setStatus] = useState<'open' | ''>(drill?.open ? '' : 'open');
  const [rows, setRows] = useState<Row[]>([]);
  const [sel, setSel] = useState<number | null>(drill?.open ?? null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [editing, setEditing] = useState<Detail | 'new' | null>(null);
  const [moving, setMoving] = useState<Kind | null>(null);
  const canEdit = can('voucher.edit');

  const load = () => get<Row[]>('/plant-transfers', { status: status || undefined }).then(setRows, (e) => toast(errorText(e), 'error'));
  const loadDetail = (id: number) => get<Detail>(`/plant-transfers/${id}`).then(setDetail, () => setDetail(null));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { if (enabled) void load(); }, [status, enabled]);
  useEffect(() => { if (sel) void loadDetail(sel); else setDetail(null); }, [sel]);
  const refresh = async () => { await load(); if (sel) await loadDetail(sel); };

  const cols = useMemo<Column<Row>[]>(() => [
    { key: 'transfer_no', title: 'Số lệnh', width: 110 }, { key: 'order_date', title: 'Ngày lệnh', type: 'date', width: 90 },
    { key: 'from_plant', title: 'Từ', width: 130, value: (r) => `${r.from_plant} · ${r.from_warehouse}` }, { key: 'to_plant', title: 'Đến', width: 130, value: (r) => `${r.to_plant} · ${r.to_warehouse}` },
    { key: 'items', title: 'Hàng', width: 280 }, { key: 'ship_date', title: 'Ngày xuất', type: 'date', width: 90 },
    { key: 'due_date', title: 'Phải đến', type: 'date', width: 90, cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'stage', title: 'Tình trạng', width: 130, render: (r) => <span className={`badge ${r.overdue ? 'badge-err' : STAGE[r.stage][1]}`}>{STAGE[r.stage][0]}{r.overdue ? ', quá hạn' : ''}</span> }, { key: 'note', title: 'Ghi chú', width: 200 },
  ], []);

  if (!enabled) return <Empty text="Đơn vị chưa bật nhiều nhà máy. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  const open = detail?.status === 'open';
  const some = (k: 'to_ship' | 'in_transit') => !!detail?.lines.some((l) => Number(l[k]) > 0);
  async function act(fn: () => Promise<unknown>, ok: string) { try { await fn(); toast(ok); await refresh(); } catch (e) { toast(errorText(e), 'error'); } }
  async function setState(next: 'open' | 'done' | 'cancelled') {
    const left = detail!.lines.filter((l) => Number(l.to_ship) > 0);
    const ask = next === 'cancelled' ? `Huỷ lệnh ${detail!.transfer_no}?` : next === 'done' && left.length ? `Còn ${left.map((l) => `${l.item_code} ${q(l.to_ship)}`).join(', ')} chưa xuất. Kết thúc và bỏ phần này?` : null;
    if (ask && !(await confirmDialog(ask))) return;
    await act(() => post(`/plant-transfers/${detail!.id}/status`, { status: next }), next === 'done' ? 'Đã kết thúc lệnh.' : next === 'open' ? 'Đã mở lại lệnh.' : 'Đã huỷ lệnh.');
  }
  async function remove() {
    if (!detail || !(await confirmDialog(`Xoá lệnh điều chuyển ${detail.transfer_no}?`, { danger: true }))) return;
    await act(async () => { await del(`/plant-transfers/${detail.id}`); setSel(null); }, 'Đã xoá.');
  }
  async function undo(m: Move) {
    if (!(await confirmDialog(`Xoá lần ${KIND[m.kind].toLowerCase()} ngày ${fmtDate(m.move_date)} (${m.items})? Phiếu ${m.voucher_no} bị xoá theo.`, { danger: true }))) return;
    await act(() => del(`/plant-transfers/moves/${m.id}`), 'Đã xoá.');
  }
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="pt-new"><Plus size={14} /> Thêm lệnh</button>
        <button className="btn" disabled={!canEdit || !open} onClick={() => detail && setEditing(detail)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !detail || detail.moves.length > 0} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || !open || !some('to_ship')} onClick={() => setMoving('ship')} data-testid="pt-ship"><Truck size={14} /> Xuất đi</button>
        <button className="btn" disabled={!canEdit || !open || !some('in_transit')} onClick={() => setMoving('receive')} data-testid="pt-receive"><PackageCheck size={14} /> Nhận hàng</button>
        <button className="btn" disabled={!canEdit || !open || !some('in_transit')} onClick={() => setMoving('return')}><CornerUpLeft size={14} /> Trả lại</button>
        <button className="btn" disabled={!canEdit || !open || !some('in_transit')} onClick={() => setMoving('loss')} data-testid="pt-loss"><PackageX size={14} /> Ghi hao hụt</button>
        <span className="toolbar-sep" />
        {detail && detail.status !== 'open' ? <button className="btn" disabled={!canEdit} onClick={() => void setState('open')}><RotateCcw size={14} /> Mở lại</button>
          : <><button className="btn" disabled={!canEdit || !open || some('in_transit')} onClick={() => void setState('done')} data-testid="pt-done"><CheckCircle2 size={14} /> Kết thúc</button>
            <button className="btn" disabled={!canEdit || !open || (detail?.moves.length ?? 0) > 0} onClick={() => void setState('cancelled')}><Ban size={14} /> Huỷ lệnh</button></>}
        <span className="grow" />
        <div className="seg"><button className={status === 'open' ? 'on' : ''} onClick={() => setStatus('open')}>Chưa xong</button><button className={status === '' ? 'on' : ''} onClick={() => setStatus('')}>Tất cả</button></div>
        <button className="icon-btn" onClick={() => void refresh()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top"><DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel} onSelect={(r) => setSel(r?.id ?? null)} storageKey="inventory/plant-transfers" exportName="Lenh dieu chuyen" emptyText="Không có lệnh điều chuyển" /></div>
      <div className="split-bottom pt-detail">
        {detail ? <>
          <table className="mini-table" data-testid="pt-lines">
            <thead><tr><th>Mặt hàng</th><th>ĐVT</th><th className="num">SL lệnh</th><th className="num">Còn phải xuất</th><th className="num">Đang đi đường</th><th className="num">Đã nhận</th><th className="num">Trả lại</th><th className="num">Hao hụt</th><th>Ghi chú</th></tr></thead>
            <tbody>{detail.lines.map((l) => (
              <tr key={l.item_id}><td><b>{l.item_code}</b> {l.item_name}</td><td>{l.unit}</td><td className="num">{q(l.quantity)}</td><td className="num">{q(l.to_ship)}</td><td className="num">{q(l.in_transit)}</td>
                <td className="num">{q(l.received)}</td><td className="num">{q(l.returned)}</td><td className={'num' + (Number(l.lost) > 0 ? ' text-err' : '')}>{q(l.lost)}</td><td>{l.note}</td></tr>))}</tbody>
          </table>
          <table className="mini-table" data-testid="pt-moves" style={{ margin: '8px 0' }}>
            <thead><tr><th>Ngày</th><th>Việc</th><th>Hàng</th><th>Phiếu kho</th><th title="Phiếu xuất kho kiêm vận chuyển nội bộ đi kèm hàng (lần xuất, trả lại)">Phiếu xuất kho 03/XKNB</th><th>Lý do</th><th>Người ghi</th><th style={{ width: 40 }} /></tr></thead>
            <tbody>{detail.moves.map((m) => (
              <tr key={m.id}><td>{fmtDate(m.move_date)}</td><td>{KIND[m.kind]}</td><td>{m.items}</td>
                <td><button className="link-btn" onClick={() => openTradeVoucher(m.voucher_type, m.voucher_id)}>{m.voucher_no}</button>{m.voucher_status !== 'posted' && <span className="badge badge-warn"> Chưa ghi sổ</span>}</td>
                <td data-testid={`pt-pxk-${m.id}`}>{m.kind === 'ship' || m.kind === 'return'
                  ? m.einvoice_label ? <span>{m.einvoice_label} <span className={'badge ' + (EINV_STATUS[m.einvoice_status]?.cls ?? '')}>{EINV_STATUS[m.einvoice_status]?.label ?? m.einvoice_status}</span></span>
                    : <button className="btn btn-sm" disabled={m.voucher_status !== 'posted'} title={m.voucher_status !== 'posted' ? 'Ghi sổ phiếu chuyển kho trước' : 'Lập phiếu xuất kho điện tử cho lần này'}
                        onClick={() => drillTo('invoice/stock-transfers', { voucherId: m.voucher_id, date: m.move_date.slice(0, 10) })}>{m.einvoice_status === 'draft' ? 'Sửa phiếu nháp' : 'Lập phiếu'}</button>
                  : <span className="muted">—</span>}</td>
                <td>{m.reason}</td><td>{m.created_by_name}</td><td>{canEdit && open && <button className="icon-btn" title="Xoá lần này" aria-label="Xoá lần này" onClick={() => void undo(m)}><Trash2 size={13} /></button>}</td></tr>))}
              {detail.moves.length === 0 && <tr><td colSpan={8} className="muted">Chưa xuất hàng. Bấm Xuất đi khi hàng rời kho.</td></tr>}</tbody>
          </table>
        </> : <Empty text="Chọn một lệnh để xem hàng và các lần xuất, nhận." />}
      </div>
      {editing && <EditDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={(id) => { setEditing(null); void load(); if (sel === id) void loadDetail(id); else setSel(id); }} />}
      {moving && detail && <MoveDialog kind={moving} d={detail} onClose={() => setMoving(null)} onDone={() => { setMoving(null); void refresh(); }} />}
    </div>
  );
}

function EditDialog({ row, onClose, onDone }: { row: Detail | null; onClose: () => void; onDone: (id: number) => void }) {
  const items = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const day = (s?: string) => s?.slice(0, 10) ?? isoToday();
  const [f, setF] = useState({ order_date: day(row?.order_date) as string | null, ship_date: day(row?.ship_date) as string | null, due_date: day(row?.due_date) as string | null, from: row?.from_warehouse_id ?? null as number | null,
    to: row?.to_warehouse_id ?? null as number | null, note: row?.note ?? '' });
  const [lines, setLines] = useState<{ item_id: number | null; quantity: number | null; note: string }[]>(row?.lines.map((l) => ({ item_id: l.item_id, quantity: Number(l.quantity), note: l.note ?? '' })) ?? [{ item_id: null, quantity: null, note: '' }]);
  const [err, setErr] = useState('');
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active && !w.is_subcontract).map((w) => ({ value: String(w.id), code: w.code, label: w.name, sub: w.plant_code ?? '' })), [warehouses]);
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const set = (k: number, p: Partial<(typeof lines)[number]>) => setLines((ls) => ls.map((l, n) => (n === k ? { ...l, ...p } : l)));
  const locked = !!row?.moves.length;
  async function save() {
    const ok = lines.filter((l) => l.item_id || l.quantity);
    if (!f.from || !f.to) return setErr('Chọn kho xuất và kho nhận.');
    if (ok.length === 0 || ok.some((l) => !l.item_id || !l.quantity)) return setErr('Nhập mặt hàng và số lượng.');
    const body = { transfer_no: null, order_date: f.order_date, ship_date: f.ship_date, due_date: f.due_date, from_warehouse_id: f.from, to_warehouse_id: f.to, note: f.note || null, lines: ok.map((l) => ({ ...l, note: l.note || null })) };
    try { const r = row ? await put<{ id: number }>(`/plant-transfers/${row.id}`, body) : await post<{ id: number }>('/plant-transfers', body); toast('Đã lưu lệnh điều chuyển.'); onDone(r.id); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Lệnh điều chuyển ${row.transfer_no}` : 'Thêm lệnh điều chuyển'} onClose={onClose} width="min(820px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="pt-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="pt-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày lệnh<i className="req">*</i></span><DateInput value={f.order_date} onChange={(v) => setF({ ...f, order_date: v })} /></label>
        <label className="fld"><span>Ngày xuất<i className="req">*</i></span><DateInput value={f.ship_date} onChange={(v) => setF({ ...f, ship_date: v })} /></label>
        <label className="fld"><span>Phải đến ngày<i className="req">*</i></span><DateInput value={f.due_date} onChange={(v) => setF({ ...f, due_date: v })} /></label>
        <label className="fld"><span>Kho xuất<i className="req">*</i></span><Combo value={f.from ? String(f.from) : null} options={whOpts} disabled={locked} dropdownWidth={320} onChange={(v) => setF({ ...f, from: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Kho nhận<i className="req">*</i></span><Combo value={f.to ? String(f.to) : null} options={whOpts} disabled={locked} dropdownWidth={320} onChange={(v) => setF({ ...f, to: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
      <table className="lines-table tl-table" style={{ marginTop: 10 }}>
        <thead><tr><th>Mặt hàng</th><th style={{ width: 140 }}>Số lượng</th><th style={{ width: 220 }}>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>{lines.map((l, k) => (
          <tr key={k}><td><Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} dropdownWidth={420} onChange={(v) => set(k, { item_id: v ? Number(v) : null })} /></td>
            <td><MoneyInput value={l.quantity} decimals={3} onChange={(v) => set(k, { quantity: v })} /></td><td><input className="inp" value={l.note} maxLength={300} onChange={(e) => set(k, { note: e.target.value })} /></td>
            <td><button className="icon-btn" title="Bỏ dòng" aria-label="Bỏ dòng" onClick={() => setLines((ls) => ls.filter((_, n) => n !== k))}><Trash2 size={13} /></button></td></tr>))}</tbody>
      </table>
      <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => setLines((ls) => [...ls, { item_id: null, quantity: null, note: '' }])}><Plus size={13} /> Thêm dòng</button>
    </Dialog>
  );
}

function MoveDialog({ kind, d, onClose, onDone }: { kind: Kind; d: Detail; onClose: () => void; onDone: () => void }) {
  const accounts = useCatalog('accounts');
  const max = (l: Line) => Number(kind === 'ship' ? l.to_ship : l.in_transit);
  const rows = d.lines.filter((l) => max(l) > 0);
  const [date, setDate] = useState<string | null>(isoToday());
  const [qty, setQty] = useState<(number | null)[]>(() => rows.map((l) => (kind === 'ship' || kind === 'receive' ? max(l) : null)));
  const [serials, setSerials] = useState<string[]>(() => rows.map(() => ''));
  const [reason, setReason] = useState('');
  const [account, setAccount] = useState<string | null>('632');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const accOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_active && a.is_detail).map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const title = { ship: 'Xuất hàng đi', receive: 'Nhận hàng', return: 'Trả lại nơi xuất', loss: 'Ghi hao hụt' }[kind];
  async function save() {
    setBusy(true); setErr('');
    try {
      const r = await post<{ voucher_no: string }>(`/plant-transfers/${d.id}/moves`, {
        kind, date, reason: reason || null, account: kind === 'loss' ? account : null,
        lines: rows.map((l, n) => ({ item_id: l.item_id, quantity: qty[n] ?? 0, serials: l.track_serial ? serials[n].split(/\r?\n/).map((s) => s.trim()).filter(Boolean) : null })),
      });
      toast(`${title}: đã ghi phiếu ${r.voucher_no}.`); onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`${title} — ${d.transfer_no}`} onClose={onClose} width="min(720px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="ptm-err">{err}</div> : <span className="muted small grow">{kind === 'loss' ? 'Lập phiếu xuất kho ghi giá trị hao hụt vào tài khoản đã chọn.' : 'Lập phiếu chuyển kho và ghi sổ ngay. Không phát sinh doanh thu.'}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="ptm-save"><ArrowRightLeft size={14} /> Ghi</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        {kind === 'loss' && <label className="fld span2"><span>Ghi Nợ tài khoản<i className="req">*</i></span><Combo value={account} options={accOpts} dropdownWidth={380} onChange={setAccount} /></label>}
        {(kind === 'loss' || kind === 'return') && <label className="fld span3"><span>Lý do<i className="req">*</i></span><input className="inp" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} data-testid="ptm-reason" /></label>}
      </div>
      <table className="lines-table tl-table" style={{ marginTop: 10 }}>
        <thead><tr><th>Mặt hàng</th><th className="num" style={{ width: 140 }}>{kind === 'ship' ? 'Còn phải xuất' : 'Đang đi đường'}</th><th style={{ width: 150 }}>Số lượng</th></tr></thead>
        <tbody>{rows.map((l, n) => (
          <tr key={l.item_id}><td>{l.item_code} {l.item_name}{l.track_serial && <textarea className="inp" rows={2} placeholder={kind === 'ship' ? 'Serial xuất đi, mỗi dòng một số' : 'Để trống khi nhận hết số đang đi đường'} value={serials[n]} onChange={(e) => setSerials((s) => s.map((x, k) => (k === n ? e.target.value : x)))} />}</td>
            <td className="num">{q(max(l))} {l.unit}</td><td><MoneyInput value={qty[n]} decimals={3} onChange={(v) => setQty((x) => x.map((y, k) => (k === n ? v : y)))} /></td></tr>))}</tbody>
      </table>
    </Dialog>
  );
}
