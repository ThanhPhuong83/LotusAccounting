import { useEffect, useMemo, useState } from 'react';
import { Ban, ClipboardList, Factory, FileText, FileUp, PackageCheck, PackagePlus, Pencil, Plus, Printer, RefreshCw, RotateCcw, Scale, Trash2, Truck } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post, put, upload } from '../../lib/api';
import { invalidate, useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import '../../styles/plan.css';

// ================================================================ Nhận gia công cho khách (271)

type Status = 'open' | 'done' | 'cancelled';
type Row = { id: number; order_no: string; order_date: string; due_date: string | null; material_date: string | null; partner_code: string; partner_name: string; contract_no: string | null; currency: string; description: string | null;
  status: Status; items: string; completed_rate: number; to_deliver: number; to_invoice: number; amount: number; overdue: boolean };
type Norm = { line_id: number; item_id: number; item_code: string; item_name: string; unit: string; per_unit: number; loss_rate: number; supplied: boolean };
type Line = { id: number; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; price: number; vat_rate: number | null; note: string | null; in_production: number; completed: number; delivered: number;
  waiting: number; invoiced: number; to_invoice: number; materials: Norm[] };
type Material = { item_id: number; item_code: string; item_name: string; unit: string; need: number; received: number; used: number; lost: number; returned: number; carried: number; kept: number; remaining: number; norm: number; allowed: number;
  over: number; saved: number };
type Kind = 'receive' | 'use' | 'restore' | 'return' | 'loss' | 'carry_out' | 'carry_in' | 'keep' | 'scrap' | 'deliver';
type Doc = { id: number; doc_no: string; kind: Kind; doc_date: string; production_order_code: string | null; other_order_no: string | null; voucher_id: number | null; voucher_no: string | null; partner_doc: string | null; person: string | null;
  reason: string | null; note: string | null; created_by_name: string | null; items: string };
type Settled = { item_id: number; code: string; unit: string; over: number; amount: number; reason: string | null };
type Detail = { id: number; order_no: string; order_date: string; due_date: string | null; material_date: string | null; partner_id: number; partner_code: string; partner_name: string; contract_no: string | null; currency: string;
  warehouse_id: number | null; fee_item_id: number; job_code: string; scrap_rule: 'return' | 'keep'; description: string | null; status: Status; customs_type: string | null; lines: Line[]; materials: Material[];
  stock: { item_id: number; lot_no: string; quantity: number; spec: string | null }[]; docs: Doc[];
  production_orders: { id: number; code: string; order_date: string; due_date: string | null; status: Status; products: string; completed: number | null }[];
  to_use: { production_order_id: number; item_id: number; need: number; used: number }[];
  invoices: { id: number; voucher_no: string; voucher_date: string; status: string; invoice_no: string | null; total_amount: number; currency: string; quantity: number; voucher_quantity: number }[];
  settlement: { date: string; voucher_id: number | null; voucher_no: string | null; note: string | null; detail: Settled[] } | null };
type Tab = 'lines' | 'materials' | 'docs' | 'orders' | 'invoices' | 'settle';

const KIND: Record<Kind, string> = { receive: 'Khách giao vật tư', use: 'Đưa vào sản xuất', restore: 'Nhập lại từ xưởng', return: 'Trả vật tư cho khách', loss: 'Vật tư hỏng, mất', carry_out: 'Chuyển sang đơn khác', carry_in: 'Nhận từ đơn khác',
  keep: 'Phần được giữ', scrap: 'Trả phế liệu', deliver: 'Giao thành phẩm' };
const OTHER: Kind[] = ['restore', 'return', 'loss', 'carry_out', 'keep', 'scrap'];
const STATUS: Record<Status, [string, string]> = { open: ['Đang làm', 'badge-warn'], done: ['Đã quyết toán', 'badge-ok'], cancelled: ['Đã huỷ', ''] };
const q = (v: number | null | undefined) => (Number(v) ? fmtMoney(Number(v), 3) : '');
const day = (s: string | null | undefined) => s?.slice(0, 10) ?? null;

export function TollOrderScreen() {
  const [drill] = useState(() => takeDrill<{ open?: number }>('costing/toll-orders'));
  const [on, setOn] = useState<boolean | null>(null);
  const [view, setView] = useState<'orders' | 'stock'>('orders');
  useEffect(() => { get<{ enabled: boolean }>('/toll-orders/settings').then((r) => setOn(r.enabled), () => setOn(false)); }, []);
  if (on === null) return <Empty text="Đang tải…" />;
  if (!on) return <Empty text="Đơn vị chưa bật nhận gia công. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  const tabs = (
    <div className="seg" data-testid="tl-view">
      <button className={view === 'orders' ? 'on' : ''} onClick={() => setView('orders')}>Đơn gia công</button>
      <button className={view === 'stock' ? 'on' : ''} onClick={() => setView('stock')}>Hàng của khách đang giữ</button>
    </div>
  );
  return view === 'orders' ? <Orders tabs={tabs} open={drill?.open ?? null} /> : <Held tabs={tabs} />;
}

function Orders({ tabs, open: openId }: { tabs: React.ReactNode; open: number | null }) {
  const [status, setStatus] = useState<'open' | ''>(openId ? '' : 'open');
  const [rows, setRows] = useState<Row[]>([]);
  const [sel, setSel] = useState<number | null>(openId);
  const [d, setD] = useState<Detail | null>(null);
  const [tab, setTab] = useState<Tab>('lines');
  const [editing, setEditing] = useState<Detail | 'new' | null>(null);
  const [doc, setDoc] = useState<Kind | null>(null);
  const [dlg, setDlg] = useState<'produce' | 'invoice' | 'settle' | null>(null);
  const canEdit = can('voucher.edit');

  const load = () => get<Row[]>('/toll-orders', { status: status || undefined }).then(setRows, (e) => toast(errorText(e), 'error'));
  const loadDetail = (id: number) => get<Detail>(`/toll-orders/${id}`).then(setD, () => setD(null));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [status]);
  useEffect(() => { if (sel) void loadDetail(sel); else setD(null); }, [sel]);
  const refresh = async () => { await load(); if (sel) await loadDetail(sel); };
  const done = () => { setDoc(null); setDlg(null); void refresh(); };

  const cols = useMemo<Column<Row>[]>(() => [
    { key: 'order_no', title: 'Số đơn', width: 110 }, { key: 'order_date', title: 'Ngày đơn', type: 'date', width: 90 },
    { key: 'partner_name', title: 'Khách hàng', width: 210, value: (r) => `${r.partner_code} · ${r.partner_name}` }, { key: 'contract_no', title: 'Hợp đồng', width: 110 }, { key: 'items', title: 'Sản phẩm', width: 220 },
    { key: 'due_date', title: 'Ngày giao', type: 'date', width: 90, cellClass: (r) => (r.overdue ? 'text-err' : undefined) }, { key: 'completed_rate', title: '% hoàn thành', type: 'number', decimals: 1, width: 100 },
    { key: 'to_deliver', title: 'Xong chưa giao', type: 'number', decimals: 3, width: 110 }, { key: 'to_invoice', title: 'Giao chưa lập HĐ', type: 'number', decimals: 3, width: 120 },
    { key: 'amount', title: 'Tiền công', type: 'number', width: 120 }, { key: 'currency', title: 'Tiền', width: 55 },
    { key: 'status', title: 'Tình trạng', width: 130, render: (r) => <span className={`badge ${r.overdue ? 'badge-err' : STATUS[r.status][1]}`}>{STATUS[r.status][0]}{r.overdue ? ', quá hạn' : ''}</span> },
  ], []);

  const open = d?.status === 'open';
  const act = async (fn: () => Promise<unknown>, ok: string) => { try { await fn(); toast(ok); await refresh(); } catch (e) { toast(errorText(e), 'error'); } };
  async function remove() {
    if (!d || !(await confirmDialog(`Xoá đơn ${d.order_no}?`, { danger: true }))) return;
    await act(async () => { await del(`/toll-orders/${d.id}`); setSel(null); invalidate('jobs'); }, 'Đã xoá.');
  }
  async function reopen() {
    const pay = d!.settlement?.voucher_no;
    if (!(await confirmDialog(`Mở lại đơn ${d!.order_no}?${pay ? ` Phiếu bồi thường ${pay} bị xoá theo.` : ''}`))) return;
    await act(() => del(`/toll-orders/${d!.id}/settle`), 'Đã mở lại đơn.');
  }
  async function undo(x: Doc) {
    if (!(await confirmDialog(`Xoá phiếu ${x.doc_no} (${KIND[x.kind].toLowerCase()} ${x.items})?${x.voucher_no ? ` Phiếu nhập kho ${x.voucher_no} bị xoá theo.` : ''}`, { danger: true }))) return;
    await act(() => del(`/toll-orders/docs/${x.id}`), 'Đã xoá.');
  }
  const print = (path: string, name: string) => void openPdf(path, name).catch((e) => toast(errorText(e), 'error'));
  async function importOpening(f: File) {
    try {
      const r = await upload<{ applied: boolean; created: number; errors: number; rows: { row: number; action: string; message: string | null }[] }>('/toll-orders/opening/import', f);
      if (r.applied) toast(`Đã ghi số dư ${r.created} dòng vật tư của khách (mỗi đơn một phiếu nhận "Số dư đầu kỳ").`);
      else toast(`Có ${r.errors} dòng lỗi, chưa ghi gì: ` + r.rows.filter((x) => x.action === 'error').slice(0, 3).map((x) => `dòng ${x.row}: ${x.message}`).join('; '), 'error');
      void refresh();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  const TABS: [Tab, string][] = [['lines', 'Sản phẩm'], ['materials', 'Vật tư của khách'], ['docs', `Phiếu${d?.docs.length ? ` (${d.docs.length})` : ''}`], ['orders', 'Lệnh sản xuất'], ['invoices', 'Hoá đơn tiền công'], ['settle', 'Quyết toán']];

  return (
    <div className="split">
      <div className="toolbar">
        {tabs}
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="tl-new"><Plus size={14} /> Thêm đơn</button>
        <button className="btn" disabled={!canEdit || !open} onClick={() => d && setEditing(d)} data-testid="tl-edit"><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !d || d.docs.length + d.production_orders.length + d.invoices.length > 0} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <button className="btn" disabled={!canEdit || !open || d!.docs.length + d!.invoices.length > 0 || d!.production_orders.some((o) => o.status !== 'cancelled')} onClick={() => void act(() => post(`/toll-orders/${d!.id}/cancel`, {}), 'Đã huỷ đơn.')}><Ban size={14} /> Huỷ đơn</button>
        <label className={'btn' + (canEdit ? '' : ' disabled')} title="Số dư vật tư của khách khi bắt đầu dùng phần mềm: cột Số đơn, Mã vật tư, Số lượng, Số lô, Quy cách" data-testid="tl-opening">
          <FileUp size={14} /> Nhập số dư từ Excel
          <input type="file" accept=".xlsx" hidden disabled={!canEdit} onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void importOpening(f); }} /></label>
        <span className="grow" />
        <div className="seg"><button className={status === 'open' ? 'on' : ''} onClick={() => setStatus('open')}>Đang làm</button><button className={status === '' ? 'on' : ''} onClick={() => setStatus('')}>Tất cả</button></div>
        <button className="icon-btn" onClick={() => void refresh()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top"><DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel} onSelect={(r) => setSel(r?.id ?? null)} storageKey="costing/toll-orders" exportName="Don nhan gia cong" emptyText="Chưa có đơn nhận gia công" /></div>
      <div className="split-bottom tl-detail">
        {!d ? <Empty text="Chọn một đơn để xem vật tư của khách, phiếu, hoá đơn." /> : <>
          <div className="row-inline" style={{ marginBottom: 8 }} data-testid="tl-actions">
            <button className="btn btn-sm" disabled={!canEdit || !open || d.materials.length === 0} onClick={() => setDoc('receive')} data-testid="tl-receive"><PackagePlus size={13} /> Nhận vật tư</button>
            <button className="btn btn-sm" disabled={!canEdit || !open || d.lines.every((l) => Number(l.in_production) >= Number(l.quantity))} onClick={() => setDlg('produce')} data-testid="tl-produce"><Factory size={13} /> Lập lệnh sản xuất</button>
            <button className="btn btn-sm" disabled={!canEdit || !open || d.to_use.length === 0} onClick={() => setDoc('use')} data-testid="tl-use"><ClipboardList size={13} /> Đưa vào sản xuất</button>
            <button className="btn btn-sm" disabled={!canEdit || !open || d.lines.every((l) => Number(l.waiting) <= 0)} onClick={() => setDoc('deliver')} data-testid="tl-deliver"><Truck size={13} /> Giao thành phẩm</button>
            <select className="inp tb-select" aria-label="Phiếu khác" disabled={!canEdit || !open} value="" onChange={(e) => e.target.value && setDoc(e.target.value as Kind)} data-testid="tl-other">
              <option value="">Phiếu khác…</option>{OTHER.map((k) => <option key={k} value={k}>{KIND[k]}</option>)}
            </select>
            <button className="btn btn-sm" disabled={!canEdit || d.lines.every((l) => Number(l.to_invoice) <= 0)} onClick={() => setDlg('invoice')} data-testid="tl-invoice"><FileText size={13} /> Lập hoá đơn tiền công</button>
            {open ? <button className="btn btn-sm" disabled={!canEdit} onClick={() => setDlg('settle')} data-testid="tl-settle"><Scale size={13} /> Quyết toán</button>
              : <button className="btn btn-sm" disabled={!canEdit} onClick={() => void reopen()} data-testid="tl-reopen"><RotateCcw size={13} /> Mở lại</button>}
            <button className="btn btn-sm" onClick={() => print(`/toll-orders/${d.id}/statement.pdf`, `QuyetToanGiaCong-${d.order_no}.pdf`)}><Printer size={13} /> {d.settlement ? 'In biên bản quyết toán' : 'In đối chiếu'}</button>
          </div>
          <div className="seg" style={{ marginBottom: 8 }} data-testid="tl-tabs">{TABS.map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{t}</button>)}</div>
          {tab === 'lines' && <table className="mini-table" data-testid="tl-lines">
            <thead><tr><th>Sản phẩm</th><th>ĐVT</th><th className="num">Số lượng</th><th className="num">Đơn giá công</th><th className="num">VAT %</th><th className="num">Đã lập lệnh</th><th className="num">Hoàn thành</th><th className="num">Đã giao</th>
              <th className="num">Xong chưa giao</th><th className="num">Đã lập hoá đơn</th><th>Vật tư cho một sản phẩm</th><th>Ghi chú</th></tr></thead>
            <tbody>{d.lines.map((l) => <tr key={l.id}><td><b>{l.item_code}</b> {l.item_name}</td><td>{l.unit}</td><td className="num">{q(l.quantity)}</td><td className="num">{fmtMoney(l.price, d.currency === 'VND' ? 0 : 4)}</td><td className="num">{l.vat_rate ?? ''}</td>
              <td className="num">{q(l.in_production)}</td><td className="num">{q(l.completed)}</td><td className="num">{q(l.delivered)}</td><td className="num">{q(l.waiting)}</td><td className="num">{q(l.invoiced)}</td>
              <td>{l.materials.map((m) => <div key={`${m.item_id}-${m.supplied}`}>{m.item_code} {fmtMoney(m.per_unit, 4)} {m.unit}{Number(m.loss_rate) ? ` + ${fmtMoney(m.loss_rate, 2)}%` : ''} <span className="muted">{m.supplied ? 'khách giao' : 'của đơn vị'}</span></div>)}</td><td>{l.note}</td></tr>)}</tbody>
          </table>}
          {tab === 'materials' && <>
            <table className="mini-table" data-testid="tl-materials">
              <thead><tr><th>Vật tư</th><th>ĐVT</th><th className="num">Cần cho cả đơn</th><th className="num">Đã nhận</th><th className="num">Đã dùng</th><th className="num">Hỏng, mất</th><th className="num">Trả khách</th><th className="num">Chuyển đơn khác</th><th className="num">Được giữ</th>
                <th className="num">Còn lại</th><th className="num" title="Định mức gồm hao hụt cho phép × số sản phẩm đã hoàn thành">Được dùng</th><th className="num">Vượt mức</th></tr></thead>
              <tbody>{d.materials.map((m) => <tr key={m.item_id}><td><b>{m.item_code}</b> {m.item_name}</td><td>{m.unit}</td><td className="num">{q(m.need)}</td><td className={'num' + (Number(m.received) < Number(m.need) ? ' text-err' : '')}>{q(m.received)}</td>
                <td className="num">{q(m.used)}</td><td className="num">{q(m.lost)}</td><td className="num">{q(m.returned)}</td><td className="num">{q(m.carried)}</td><td className="num">{q(m.kept)}</td><td className="num"><b>{q(m.remaining)}</b></td>
                <td className="num">{q(m.allowed)}</td><td className={'num' + (Number(m.over) > 0 ? ' text-err' : '')}>{q(m.over)}</td></tr>)}
                {d.materials.length === 0 && <tr><td colSpan={12} className="muted">Đơn này khách không giao vật tư.</td></tr>}</tbody>
            </table>
            {d.stock.length > 0 && <div className="muted small" style={{ marginTop: 6 }}>Đang để ở đơn vị: {d.stock.map((s) => `${d.materials.find((m) => m.item_id === s.item_id)?.item_code ?? ''}${s.lot_no ? ` lô ${s.lot_no}` : ''} ${q(s.quantity)}${s.spec ? ` (${s.spec})` : ''}`).join('; ')}.</div>}
            <div className="muted small">Vượt mức chỉ chính xác khi lệnh sản xuất đã xong: vật tư đã đưa vào xưởng mà sản phẩm chưa hoàn thành cũng tính là đã dùng.</div>
          </>}
          {tab === 'docs' && <table className="mini-table" data-testid="tl-docs">
            <thead><tr><th>Số phiếu</th><th>Ngày</th><th>Việc</th><th>Hàng</th><th>Lệnh, đơn liên quan</th><th>Phiếu của khách</th><th>Người giao nhận</th><th>Lý do, ghi chú</th><th>Người ghi</th><th style={{ width: 70 }} /></tr></thead>
            <tbody>{d.docs.map((x) => <tr key={x.id}><td className="nowrap">{x.doc_no}</td><td>{fmtDate(x.doc_date)}</td><td>{KIND[x.kind]}</td><td>{x.items}</td>
              <td>{x.production_order_code ?? x.other_order_no}{x.voucher_id && <button className="link-btn" onClick={() => openVoucher('NK', x.voucher_id)}>{x.voucher_no}</button>}</td><td>{x.partner_doc}</td><td>{x.person}</td>
              <td>{[x.reason, x.note].filter(Boolean).join('. ')}</td><td>{x.created_by_name}</td>
              <td className="nowrap"><button className="icon-btn" title="In phiếu" aria-label="In phiếu" onClick={() => print(`/toll-orders/docs/${x.id}/print.pdf`, `${x.doc_no}.pdf`)}><Printer size={13} /></button>
                {canEdit && open && x.kind !== 'carry_in' && <button className="icon-btn" title="Xoá phiếu" aria-label="Xoá phiếu" onClick={() => void undo(x)}><Trash2 size={13} /></button>}</td></tr>)}
              {d.docs.length === 0 && <tr><td colSpan={10} className="muted">Chưa có phiếu. Bấm Nhận vật tư khi khách giao.</td></tr>}</tbody>
          </table>}
          {tab === 'orders' && <table className="mini-table" data-testid="tl-orders">
            <thead><tr><th>Số lệnh</th><th>Ngày lệnh</th><th>Hạn</th><th>Sản phẩm</th><th className="num">Hoàn thành</th><th>Tình trạng</th></tr></thead>
            <tbody>{d.production_orders.map((o) => <tr key={o.id}><td><button className="link-btn" onClick={() => drillTo('costing/production-orders', { open: o.id })}>{o.code}</button></td><td>{fmtDate(o.order_date)}</td><td>{o.due_date ? fmtDate(o.due_date) : ''}</td>
              <td>{o.products}</td><td className="num">{q(o.completed)}</td><td>{{ open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Đã huỷ' }[o.status]}</td></tr>)}
              {d.production_orders.length === 0 && <tr><td colSpan={6} className="muted">Chưa có lệnh. Bấm Lập lệnh sản xuất.</td></tr>}</tbody>
          </table>}
          {tab === 'invoices' && <table className="mini-table" data-testid="tl-invoices">
            <thead><tr><th>Số chứng từ</th><th>Ngày</th><th>Số hoá đơn</th><th className="num">Số lượng</th><th className="num">Tổng tiền</th><th>Tình trạng</th></tr></thead>
            <tbody>{d.invoices.map((v) => <tr key={v.id}><td><button className="link-btn" onClick={() => openVoucher('HD', v.id)}>{v.voucher_no}</button></td><td>{fmtDate(v.voucher_date)}</td><td>{v.invoice_no}</td>
              <td className="num">{q(v.quantity)}{Number(v.quantity) !== Number(v.voucher_quantity) && <span className="text-err" title="Số lượng trên hoá đơn đã bị sửa khác lúc lập từ đơn. Xoá hoá đơn rồi lập lại từ đơn."> (hoá đơn {q(v.voucher_quantity)})</span>}</td>
              <td className="num">{fmtMoney(v.total_amount, v.currency === 'VND' ? 0 : 2)} {v.currency !== 'VND' && v.currency}</td><td>{v.status === 'posted' ? <span className="badge badge-ok">Đã ghi sổ</span> : <span className="badge badge-warn">Chưa ghi sổ</span>}</td></tr>)}
              {d.invoices.length === 0 && <tr><td colSpan={6} className="muted">Chưa lập hoá đơn. Giao hàng xong thì bấm Lập hoá đơn tiền công.</td></tr>}</tbody>
          </table>}
          {tab === 'settle' && (d.settlement ? <div data-testid="tl-settled">
            <p>Quyết toán ngày {fmtDate(d.settlement.date)}.{d.settlement.voucher_id && <> Phiếu bồi thường <button className="link-btn" onClick={() => openVoucher('PK', d.settlement!.voucher_id)}>{d.settlement.voucher_no}</button>.</>} {d.settlement.note}</p>
            {d.settlement.detail.filter((x) => Number(x.over) > 0).map((x) => <p key={x.item_id}><b>{x.code}</b> vượt {q(x.over)} {x.unit}: {x.reason}{Number(x.amount) > 0 ? `, bồi thường ${fmtMoney(x.amount)} đ` : ', không bồi thường'}.</p>)}
            {d.settlement.detail.every((x) => !Number(x.over)) && <p className="muted">Không có vật tư dùng quá mức.</p>}
          </div> : <p className="muted">Chưa quyết toán. Cần: mọi lệnh sản xuất đã hoàn thành, đã giao hết sản phẩm làm xong, vật tư của khách còn lại bằng 0.</p>)}
        </>}
      </div>
      {editing && <EditDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={(id) => { setEditing(null); invalidate('jobs'); void load(); if (sel === id) void loadDetail(id); else setSel(id); }} />}
      {doc && d && <DocDialog key={doc} kind={doc} d={d} onClose={() => setDoc(null)} onDone={() => { setTab('docs'); done(); }} />}
      {dlg && dlg !== 'settle' && d && <QtyDialog mode={dlg} d={d} onClose={() => setDlg(null)} onDone={() => { setTab(dlg === 'produce' ? 'orders' : 'invoices'); done(); }} />}
      {dlg === 'settle' && d && <SettleDialog d={d} onClose={() => setDlg(null)} onDone={() => { setTab('settle'); done(); }} />}
    </div>
  );
}

// ---------------------------------------------------------------- hàng của khách đang để ở đơn vị

type HeldRow = { key: string; order_id: number; order_no: string; partner_code: string; partner_name: string; warehouse_code: string | null; kind: 'material' | 'product'; item_code: string; item_name: string; unit: string; lot_no: string | null;
  spec: string | null; quantity: number };

function Held({ tabs }: { tabs: React.ReactNode }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<HeldRow[]>([]);
  useEffect(() => { if (date) get<HeldRow[]>('/toll-orders/stock', { date }).then(setRows, (e) => toast(errorText(e), 'error')); }, [date]);
  const cols = useMemo<Column<HeldRow>[]>(() => [
    { key: 'partner_code', title: 'Mã khách', width: 90 }, { key: 'partner_name', title: 'Khách hàng', width: 220 }, { key: 'order_no', title: 'Đơn', width: 110 },
    { key: 'kind', title: 'Loại', width: 110, value: (r) => (r.kind === 'material' ? 'Vật tư' : 'Thành phẩm') }, { key: 'item_code', title: 'Mã hàng', width: 110 }, { key: 'item_name', title: 'Tên hàng', width: 220 },
    { key: 'spec', title: 'Quy cách, phẩm chất', width: 200 }, { key: 'lot_no', title: 'Số lô', width: 100 }, { key: 'unit', title: 'ĐVT', width: 60 }, { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 110 },
    { key: 'warehouse_code', title: 'Nơi để', width: 90 },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">{tabs}<span className="toolbar-sep" /><label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <span className="muted small">Không nằm trong tồn kho của đơn vị. Dùng đối chiếu với khách và thuyết minh báo cáo tài chính.</span></div>
      <div className="split-fill"><DataGrid rows={rows} columns={cols} rowKey={(r) => r.key} storageKey="costing/toll-stock" exportName="Hang cua khach dang giu" emptyText="Không giữ hàng của khách tại ngày này" /></div>
    </div>
  );
}

// ---------------------------------------------------------------- thêm, sửa đơn

type EditMat = { item_id: number | null; per_unit: number | null; loss_rate: number | null; supplied: boolean };
type EditLine = { item_id: number | null; quantity: number | null; price: number | null; vat_rate: string; note: string; materials: EditMat[] };
const blank = (): EditLine => ({ item_id: null, quantity: null, price: null, vat_rate: '8', note: '', materials: [] });

function EditDialog({ row, onClose, onDone }: { row: Detail | null; onClose: () => void; onDone: (id: number) => void }) {
  const items = useCatalog('items');
  const partners = useCatalog('partners');
  const warehouses = useCatalog('warehouses');
  const currencies = useCatalog('currencies');
  const [f, setF] = useState({ order_no: row?.order_no ?? '', order_date: (day(row?.order_date) ?? isoToday()) as string | null, due_date: day(row?.due_date), material_date: day(row?.material_date), partner_id: row?.partner_id ?? null,
    contract_no: row?.contract_no ?? '', currency: row?.currency ?? 'VND', warehouse_id: row?.warehouse_id ?? null, fee_item_id: row?.fee_item_id ?? null, scrap_rule: row?.scrap_rule ?? 'return', description: row?.description ?? '', customs_type: row?.customs_type ?? '' });
  const [lines, setLines] = useState<EditLine[]>(row?.lines.map((l) => ({ item_id: l.item_id, quantity: Number(l.quantity), price: Number(l.price), vat_rate: l.vat_rate == null ? '' : String(Number(l.vat_rate)), note: l.note ?? '',
    materials: l.materials.map((m) => ({ item_id: m.item_id, per_unit: Number(m.per_unit), loss_rate: Number(m.loss_rate), supplied: m.supplied })) })) ?? [blank()]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const opt = (xs: typeof items): ComboOption[] => xs.map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit }));
  const act = useMemo(() => items.filter((i) => i.is_active), [items]);
  const prodOpts = useMemo(() => opt(act.filter((i) => i.item_type === 'finished' || i.item_type === 'goods')), [act]);
  const matOpts = useMemo(() => opt(act.filter((i) => i.item_type !== 'service')), [act]);
  const feeOpts = useMemo(() => opt(act.filter((i) => i.item_type === 'service')), [act]);
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active && p.is_customer).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active && !w.is_transit).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const setLine = (k: number, p: Partial<EditLine>) => setLines((ls) => ls.map((l, n) => (n === k ? { ...l, ...p } : l)));
  const setMat = (k: number, j: number, p: Partial<EditMat>) => setLines((ls) => ls.map((l, n) => (n === k ? { ...l, materials: l.materials.map((m, x) => (x === j ? { ...m, ...p } : m)) } : l)));
  async function pick(k: number, v: string | null) {
    setLine(k, { item_id: v ? Number(v) : null });
    if (v && lines[k].materials.length === 0) await fromBom(k, Number(v), true);
  }
  async function fromBom(k: number, id: number, quiet = false) {
    try {
      const r = await get<EditMat[]>(`/toll-orders/bom/${id}`);
      if (r.length) setLine(k, { materials: r.map((m) => ({ ...m, per_unit: Number(m.per_unit), loss_rate: Number(m.loss_rate) })) });
      else if (!quiet) toast('Mặt hàng chưa có định mức sản xuất.', 'error');
    } catch (e) { if (!quiet) toast(errorText(e), 'error'); }
  }
  async function save() {
    const ok = lines.filter((l) => l.item_id || l.quantity);
    if (!f.partner_id) return setErr('Chọn khách hàng.');
    if (!f.fee_item_id) return setErr('Chọn mặt hàng dịch vụ ghi trên hoá đơn tiền công.');
    if (ok.length === 0 || ok.some((l) => !l.item_id || !l.quantity)) return setErr('Nhập sản phẩm và số lượng.');
    if (ok.some((l) => l.materials.some((m) => (m.item_id && !m.per_unit) || (!m.item_id && m.per_unit)))) return setErr('Nhập đủ vật tư và định mức cho một sản phẩm.');
    const body = { ...f, order_no: f.order_no || null, contract_no: f.contract_no || null, description: f.description || null, customs_type: f.customs_type || null,
      lines: ok.map((l) => ({ item_id: l.item_id, quantity: l.quantity, price: l.price ?? 0, vat_rate: l.vat_rate === '' ? null : Number(l.vat_rate), note: l.note || null,
        materials: l.materials.filter((m) => m.item_id).map((m) => ({ item_id: m.item_id, per_unit: m.per_unit, loss_rate: m.loss_rate ?? 0, supplied: m.supplied })) })) };
    setBusy(true); setErr('');
    try { const r = row ? await put<{ id: number }>(`/toll-orders/${row.id}`, body) : await post<{ id: number }>('/toll-orders', body); toast('Đã lưu đơn nhận gia công.'); onDone(r.id); } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={row ? `Đơn nhận gia công ${row.order_no}` : 'Thêm đơn nhận gia công'} onClose={onClose} width="min(1080px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="tl-err">{err}</div> : <span className="muted small grow">Phần mềm lập một vụ việc cho đơn để tập hợp chi phí. Đổi định mức không ảnh hưởng lệnh sản xuất đã lập.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="tl-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Khách hàng<i className="req">*</i></span><Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} disabled={!!row?.docs.length} dropdownWidth={420} placeholder="Chọn khách hàng" onChange={(v) => setF({ ...f, partner_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Số hợp đồng</span><input className="inp" value={f.contract_no} maxLength={60} onChange={(e) => setF({ ...f, contract_no: e.target.value })} /></label>
        <label className="fld"><span>Số đơn</span><input className="inp" value={f.order_no} maxLength={30} disabled={!!row} placeholder="Tự đánh số" onChange={(e) => setF({ ...f, order_no: e.target.value })} /></label>
        <label className="fld"><span>Ngày đơn<i className="req">*</i></span><DateInput value={f.order_date} onChange={(v) => setF({ ...f, order_date: v })} /></label>
        <label className="fld"><span>Ngày giao</span><DateInput value={f.due_date} onChange={(v) => setF({ ...f, due_date: v })} /></label>
        <label className="fld"><span>Khách hẹn giao vật tư</span><DateInput value={f.material_date} onChange={(v) => setF({ ...f, material_date: v })} /></label>
        <label className="fld"><span>Nơi để hàng của khách</span><Combo value={f.warehouse_id ? String(f.warehouse_id) : null} options={whOpts} dropdownWidth={320} allowClear onChange={(v) => setF({ ...f, warehouse_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Loại tiền</span><select className="inp" value={f.currency} disabled={!!row?.invoices.length} onChange={(e) => setF({ ...f, currency: e.target.value })}>{['VND', ...currencies.filter((c) => c.kind === 'currency' && c.code.trim() !== 'VND').map((c) => c.code.trim())].map((c) => <option key={c}>{c}</option>)}</select></label>
        <label className="fld span2"><span>Dịch vụ ghi trên hoá đơn<i className="req">*</i></span><Combo value={f.fee_item_id ? String(f.fee_item_id) : null} options={feeOpts} dropdownWidth={380} placeholder="Mặt hàng loại Dịch vụ" onChange={(v) => setF({ ...f, fee_item_id: v ? Number(v) : null })} /></label>
        {(moduleOn('customs') || !!f.customs_type) && <label className="fld" title="Hợp đồng gia công với thương nhân nước ngoài: sổ hàng của đơn vào báo cáo quyết toán hải quan loại hình gia công">
          <span>Mã loại hình</span><select className="inp" value={f.customs_type} onChange={(e) => setF({ ...f, customs_type: e.target.value })} data-testid="tl-customs">
            <option value="">Không quyết toán hải quan</option><option value="E21">E21 — gia công cho thương nhân nước ngoài</option><option value="E23">E23 — nhận nguyên liệu từ hợp đồng khác</option></select></label>}
        <label className="fld"><span>Phế liệu</span><select className="inp" value={f.scrap_rule} onChange={(e) => setF({ ...f, scrap_rule: e.target.value as 'return' | 'keep' })}><option value="return">Trả lại khách</option><option value="keep">Đơn vị được giữ</option></select></label>
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={f.description} maxLength={500} onChange={(e) => setF({ ...f, description: e.target.value })} /></label>
      </div>
      {lines.map((l, k) => (
        <div className="card" key={k} style={{ marginTop: 10 }} data-testid={`tl-line-${k}`}>
          <table className="lines-table tl-table">
            <thead><tr><th>Sản phẩm gia công</th><th style={{ width: 120 }}>Số lượng</th><th style={{ width: 130 }}>Đơn giá công</th><th style={{ width: 110 }}>VAT</th><th style={{ width: 200 }}>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
            <tbody><tr><td><Combo value={l.item_id ? String(l.item_id) : null} options={prodOpts} dropdownWidth={420} placeholder="Chọn sản phẩm" onChange={(v) => void pick(k, v)} /></td>
              <td><MoneyInput value={l.quantity} decimals={3} onChange={(v) => setLine(k, { quantity: v })} /></td><td><MoneyInput value={l.price} decimals={f.currency === 'VND' ? 2 : 4} onChange={(v) => setLine(k, { price: v })} /></td>
              <td><select className="inp" aria-label="Thuế suất" value={l.vat_rate} onChange={(e) => setLine(k, { vat_rate: e.target.value })}>{[['', 'Không chịu'], ['0', '0%'], ['5', '5%'], ['8', '8%'], ['10', '10%']].map(([v, t]) => <option key={v} value={v}>{t}</option>)}</select></td>
              <td><input className="inp" value={l.note} maxLength={300} onChange={(e) => setLine(k, { note: e.target.value })} /></td>
              <td>{lines.length > 1 && <button className="icon-btn" title="Bỏ sản phẩm" aria-label="Bỏ sản phẩm" onClick={() => setLines((ls) => ls.filter((_, n) => n !== k))}><Trash2 size={13} /></button>}</td></tr></tbody>
          </table>
          <table className="lines-table tl-table" style={{ marginTop: 6 }}>
            <thead><tr><th>Vật tư</th><th style={{ width: 130 }}>Cho 1 sản phẩm</th><th style={{ width: 130 }}>Hao hụt cho phép %</th><th style={{ width: 150 }}>Ai cung cấp</th><th className="num" style={{ width: 130 }}>Cần cho cả đơn</th><th style={{ width: 36 }} /></tr></thead>
            <tbody>{l.materials.map((m, j) => <tr key={j}><td><Combo value={m.item_id ? String(m.item_id) : null} options={matOpts} dropdownWidth={420} onChange={(v) => setMat(k, j, { item_id: v ? Number(v) : null })} /></td>
              <td><MoneyInput value={m.per_unit} decimals={6} onChange={(v) => setMat(k, j, { per_unit: v })} /></td><td><MoneyInput value={m.loss_rate} decimals={2} onChange={(v) => setMat(k, j, { loss_rate: v })} /></td>
              <td><select className="inp" aria-label="Ai cung cấp" value={m.supplied ? '1' : ''} onChange={(e) => setMat(k, j, { supplied: !!e.target.value })}><option value="1">Khách giao</option><option value="">Của đơn vị</option></select></td>
              <td className="num">{q((m.per_unit ?? 0) * (1 + (m.loss_rate ?? 0) / 100) * (l.quantity ?? 0))}</td>
              <td><button className="icon-btn" title="Bỏ vật tư" aria-label="Bỏ vật tư" onClick={() => setLine(k, { materials: l.materials.filter((_, x) => x !== j) })}><Trash2 size={13} /></button></td></tr>)}
              {l.materials.length === 0 && <tr><td colSpan={6} className="muted">Chưa khai vật tư. Không khai vật tư khách giao thì không quyết toán được định mức.</td></tr>}</tbody>
          </table>
          <div className="row-inline" style={{ marginTop: 6 }}>
            <button className="btn btn-sm" onClick={() => setLine(k, { materials: [...l.materials, { item_id: null, per_unit: null, loss_rate: 0, supplied: true }] })}><Plus size={13} /> Thêm vật tư</button>
            <button className="btn btn-sm" disabled={!l.item_id} onClick={() => void fromBom(k, l.item_id!)}><ClipboardList size={13} /> Lấy từ định mức sản xuất</button>
          </div>
        </div>))}
      <button className="btn btn-sm" style={{ marginTop: 8 }} onClick={() => setLines((ls) => [...ls, blank()])}><Plus size={13} /> Thêm sản phẩm</button>
    </Dialog>
  );
}

// ---------------------------------------------------------------- phiếu hàng của khách

type DocLine = { item_id: number | null; code: string; unit: string; lot: string; spec: string; quantity: number | null; price: number | null; hint: string };

function DocDialog({ kind, d, onClose, onDone }: { kind: Kind; d: Detail; onClose: () => void; onDone: () => void }) {
  const accounts = useCatalog('accounts');
  const items = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const orders = d.production_orders.filter((o) => o.status === 'open');
  const [po, setPo] = useState<number | null>(orders[0]?.id ?? null);
  const byOrder = kind === 'use' || kind === 'restore';
  const build = (order: number | null): DocLine[] => {
    const line = (m: { item_id: number; item_code: string; unit: string }, quantity: number | null, hint: string, lot = '', spec = ''): DocLine => ({ item_id: m.item_id, code: m.item_code, unit: m.unit, lot, spec, quantity, price: null, hint });
    const mat = (id: number) => d.materials.find((m) => m.item_id === id)!;
    if (kind === 'deliver') return d.lines.filter((l) => Number(l.waiting) > 0).map((l) => line(l, Number(l.waiting), `làm xong chưa giao ${q(l.waiting)}`));
    if (kind === 'receive') return d.materials.map((m) => line(m, Math.max(0, Number(m.need) - Number(m.received)) || null, `cần ${q(m.need)}, đã nhận ${q(m.received) || 0}`));
    if (kind === 'scrap') return [{ item_id: null, code: '', unit: '', lot: '', spec: '', quantity: null, price: null, hint: '' }];
    if (kind === 'restore') return d.to_use.filter((u) => u.production_order_id === order && Number(u.used) > 0).flatMap((u) => {
      const lots = d.stock.filter((s) => s.item_id === u.item_id && s.lot_no);
      return lots.length ? lots.map((s) => line(mat(u.item_id), null, `lệnh đã nhận ${q(u.used)}`, s.lot_no)) : [line(mat(u.item_id), null, `lệnh đã nhận ${q(u.used)}`)];
    });
    const left = new Map(d.to_use.filter((u) => u.production_order_id === order).map((u) => [u.item_id, Math.max(0, Number(u.need) - Number(u.used))]));
    return d.stock.filter((s) => kind !== 'use' || left.has(s.item_id)).map((s) => {
      let n: number | null = kind === 'return' ? Number(s.quantity) : null;
      if (kind === 'use') { n = Math.min(Number(s.quantity), left.get(s.item_id)!); left.set(s.item_id, left.get(s.item_id)! - n); }
      return line(mat(s.item_id), n || null, `đang có ${q(s.quantity)}`, s.lot_no, s.spec ?? '');
    });
  };
  const [lines, setLines] = useState<DocLine[]>(() => build(po));
  const [f, setF] = useState({ date: isoToday() as string | null, partner_doc: '', person: '', reason: '', note: '', other: null as number | null, warehouse: d.warehouse_id, account: '711' as string | null });
  const [others, setOthers] = useState<Row[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => { if (kind === 'carry_out') get<Row[]>('/toll-orders', { status: 'open' }).then((r) => setOthers(r.filter((x) => x.id !== d.id && x.partner_code === d.partner_code)), () => undefined); }, [kind, d]);
  const accOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_active && a.is_detail).map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active && !w.is_transit).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const set = (k: number, p: Partial<DocLine>) => setLines((ls) => ls.map((l, n) => (n === k ? { ...l, ...p } : l)));
  const canLot = kind === 'receive' || kind === 'restore';
  async function save() {
    setBusy(true); setErr('');
    try {
      const r = await post<{ doc_no: string }>(`/toll-orders/${d.id}/docs`, {
        kind, date: f.date, production_order_id: byOrder ? po : null, other_order_id: kind === 'carry_out' ? f.other : null, partner_doc: f.partner_doc || null, person: f.person || null, reason: f.reason || null, note: f.note || null,
        warehouse_id: kind === 'keep' ? f.warehouse : null, account: kind === 'keep' ? f.account : null,
        lines: lines.filter((l) => l.item_id && l.quantity).map((l) => ({ item_id: l.item_id, quantity: l.quantity, lot_no: l.lot || null, spec: l.spec || null, unit_value: l.price })),
      });
      toast(`Đã ghi phiếu ${r.doc_no}.`); onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const foot = kind === 'keep' ? 'Nhập kho của đơn vị theo đơn giá dưới đây và ghi sổ ngay.' : kind === 'carry_out' ? 'Đơn nhận tự có phiếu nhận.' : 'Chỉ ghi số lượng hàng của khách, không phát sinh bút toán.';
  return (
    <Dialog title={`${KIND[kind]} — đơn ${d.order_no}`} onClose={onClose} width="min(900px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="tld-err">{err}</div> : <span className="muted small grow">{foot}</span>}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="tld-save"><PackageCheck size={14} /> Ghi</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày<i className="req">*</i></span><DateInput value={f.date} onChange={(v) => setF({ ...f, date: v })} /></label>
        {byOrder && <label className="fld"><span>Lệnh sản xuất<i className="req">*</i></span><select className="inp" value={po ?? ''} onChange={(e) => { const v = Number(e.target.value); setPo(v); setLines(build(v)); }}>{orders.map((o) => <option key={o.id} value={o.id}>{o.code} · {o.products}</option>)}</select></label>}
        {kind === 'carry_out' && <label className="fld span2"><span>Sang đơn<i className="req">*</i></span><select className="inp" value={f.other ?? ''} onChange={(e) => setF({ ...f, other: e.target.value ? Number(e.target.value) : null })} data-testid="tld-other"><option value="">Chọn đơn cùng khách</option>{others.map((o) => <option key={o.id} value={o.id}>{o.order_no} · {o.items}</option>)}</select></label>}
        {(kind === 'receive' || kind === 'deliver' || kind === 'return' || kind === 'scrap') && <label className="fld"><span>Người giao nhận</span><input className="inp" value={f.person} maxLength={150} onChange={(e) => setF({ ...f, person: e.target.value })} /></label>}
        {kind === 'receive' && <label className="fld"><span>Số phiếu của khách</span><input className="inp" value={f.partner_doc} maxLength={100} onChange={(e) => setF({ ...f, partner_doc: e.target.value })} /></label>}
        {kind === 'keep' && <label className="fld"><span>Nhập vào kho</span><Combo value={f.warehouse ? String(f.warehouse) : null} options={whOpts} dropdownWidth={320} onChange={(v) => setF({ ...f, warehouse: v ? Number(v) : null })} /></label>}
        {kind === 'keep' && <label className="fld"><span>Ghi Có tài khoản<i className="req">*</i></span><Combo value={f.account} options={accOpts} dropdownWidth={380} onChange={(v) => setF({ ...f, account: v })} /></label>}
        {kind === 'loss' ? <label className="fld span3"><span>Lý do<i className="req">*</i></span><input className="inp" value={f.reason} maxLength={500} onChange={(e) => setF({ ...f, reason: e.target.value })} data-testid="tld-reason" /></label>
          : <label className="fld span2"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>}
      </div>
      <table className="lines-table tl-table" style={{ marginTop: 10 }} data-testid="tld-lines">
        <thead><tr><th>Mặt hàng</th>{kind !== 'scrap' && kind !== 'deliver' && <th style={{ width: 120 }}>Số lô</th>}{kind === 'receive' && <th style={{ width: 200 }}>Quy cách, phẩm chất</th>}<th style={{ width: 140 }}>Số lượng</th>{(kind === 'keep' || kind === 'receive') && <th style={{ width: 130 }}>{kind === 'keep' ? 'Đơn giá nhập' : 'Đơn giá tham khảo'}</th>}<th style={{ width: 36 }} /></tr></thead>
        <tbody>{lines.map((l, k) => <tr key={k}>
          <td>{kind === 'scrap' ? <Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} dropdownWidth={420} placeholder="Chọn phế liệu" onChange={(v) => set(k, { item_id: v ? Number(v) : null })} /> : <><b>{l.code}</b> <span className="muted small">{l.unit}, {l.hint}</span></>}</td>
          {kind !== 'scrap' && kind !== 'deliver' && <td>{canLot ? <input className="inp" value={l.lot} maxLength={60} placeholder="Không theo lô" onChange={(e) => set(k, { lot: e.target.value })} /> : l.lot}</td>}
          {kind === 'receive' && <td><input className="inp" value={l.spec} maxLength={200} onChange={(e) => set(k, { spec: e.target.value })} /></td>}
          <td><MoneyInput value={l.quantity} decimals={3} onChange={(v) => set(k, { quantity: v })} /></td>
          {(kind === 'keep' || kind === 'receive') && <td><MoneyInput value={l.price} decimals={2} onChange={(v) => set(k, { price: v })} /></td>}
          <td>{(kind === 'receive' || kind === 'scrap') && <button className="icon-btn" title="Thêm dòng" aria-label="Thêm dòng" onClick={() => setLines((ls) => [...ls.slice(0, k + 1), { ...l, lot: '', quantity: null }, ...ls.slice(k + 1)])}><Plus size={13} /></button>}</td></tr>)}
          {lines.length === 0 && <tr><td colSpan={6} className="muted">{kind === 'use' || kind === 'restore' ? 'Không có vật tư của khách cho lệnh này.' : 'Không còn vật tư của khách.'}</td></tr>}</tbody>
      </table>
    </Dialog>
  );
}

// ---------------------------------------------------------------- lập lệnh sản xuất, hoá đơn tiền công

function QtyDialog({ mode, d, onClose, onDone }: { mode: 'produce' | 'invoice'; d: Detail; onClose: () => void; onDone: () => void }) {
  const max = (l: Line) => (mode === 'produce' ? Number(l.quantity) - Number(l.in_production) : Number(l.to_invoice));
  const rows = d.lines.filter((l) => max(l) > 0);
  const [qty, setQty] = useState<(number | null)[]>(() => rows.map(max));
  const [date, setDate] = useState<string | null>(isoToday());
  const [due, setDue] = useState<string | null>(day(d.due_date));
  const [rate, setRate] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const inv = mode === 'invoice';
  async function save() {
    setBusy(true); setErr('');
    const lines = rows.map((l, n) => ({ item_id: l.item_id, quantity: qty[n] ?? 0 }));
    try {
      if (inv) { const r = await post<{ voucher_no: string }>(`/toll-orders/${d.id}/invoices`, { date, exchange_rate: rate, lines }); toast(`Đã lập hoá đơn ${r.voucher_no}, chưa ghi sổ.`); }
      else { const r = await post<{ code: string }>(`/toll-orders/${d.id}/production-orders`, { order_date: date, due_date: due, warehouse_id: null, lines }); toast(`Đã lập lệnh sản xuất ${r.code}.`); }
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={inv ? `Hoá đơn tiền công — đơn ${d.order_no}` : `Lập lệnh sản xuất — đơn ${d.order_no}`} onClose={onClose} width="min(720px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="tlq-err">{err}</div> : <span className="muted small grow">{inv ? 'Hoá đơn ở trạng thái chưa ghi sổ. Kiểm tra rồi ghi sổ, phát hành ở màn Hoá đơn bán hàng.' : 'Sản phẩm làm xong là hàng của khách, không nhập kho của đơn vị.'}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="tlq-save">{inv ? 'Lập hoá đơn' : 'Lập lệnh'}</button></>}>
      <div className="form-grid">
        <label className="fld"><span>{inv ? 'Ngày hoá đơn' : 'Ngày lệnh'}<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        {!inv && <label className="fld"><span>Hạn hoàn thành</span><DateInput value={due} onChange={setDue} /></label>}
        {inv && d.currency !== 'VND' && <label className="fld"><span>Tỷ giá {d.currency}<i className="req">*</i></span><MoneyInput value={rate} decimals={2} onChange={setRate} /></label>}
      </div>
      <table className="lines-table tl-table" style={{ marginTop: 10 }}>
        <thead><tr><th>Sản phẩm</th><th className="num" style={{ width: 150 }}>{inv ? 'Giao chưa lập HĐ' : 'Chưa lập lệnh'}</th><th style={{ width: 140 }}>Số lượng</th>{inv && <><th className="num" style={{ width: 120 }}>Đơn giá công</th><th className="num" style={{ width: 130 }}>Tiền công</th></>}</tr></thead>
        <tbody>{rows.map((l, n) => <tr key={l.id}><td><b>{l.item_code}</b> {l.item_name}</td><td className="num">{q(max(l))} {l.unit}</td><td><MoneyInput value={qty[n]} decimals={3} onChange={(v) => setQty((x) => x.map((y, k) => (k === n ? v : y)))} /></td>
          {inv && <><td className="num">{fmtMoney(l.price, d.currency === 'VND' ? 0 : 4)}</td><td className="num">{fmtMoney((qty[n] ?? 0) * Number(l.price), d.currency === 'VND' ? 0 : 2)}</td></>}</tr>)}</tbody>
      </table>
    </Dialog>
  );
}

// ---------------------------------------------------------------- quyết toán vật tư

function SettleDialog({ d, onClose, onDone }: { d: Detail; onClose: () => void; onDone: () => void }) {
  const accounts = useCatalog('accounts');
  const over = d.materials.filter((m) => Number(m.over) > 0);
  const [date, setDate] = useState<string | null>(isoToday());
  const [x, setX] = useState<{ how: '' | 'accept' | 'pay'; amount: number | null; reason: string }[]>(() => over.map(() => ({ how: '', amount: null, reason: '' })));
  const [debit, setDebit] = useState<string | null>(null);
  const [credit, setCredit] = useState<string | null>(null);
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const accOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_active && a.is_detail).map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const pay = x.some((r) => r.how === 'pay');
  const set = (k: number, p: Partial<(typeof x)[number]>) => { setErr(''); setX((v) => v.map((r, n) => (n === k ? { ...r, ...p } : r))); };
  const todo = [
    ...d.production_orders.filter((o) => o.status === 'open').map((o) => `lệnh sản xuất ${o.code} chưa xong`), ...d.lines.filter((l) => Number(l.waiting) > 0).map((l) => `${l.item_code} còn ${q(l.waiting)} chưa giao`),
    ...d.materials.filter((m) => Number(m.remaining) !== 0).map((m) => `${m.item_code} còn ${q(m.remaining)} ${m.unit} chưa trả khách`),
  ];
  async function save() {
    const k = x.findIndex((r) => !r.how || !r.reason.trim() || (r.how === 'pay' && !r.amount));
    if (k >= 0) return setErr(`${over[k].item_code}: chọn cách xử lý, ghi nội dung đã thống nhất${x[k].how === 'pay' ? ' và tiền bồi thường' : ''}.`);
    setBusy(true); setErr('');
    try {
      await post(`/toll-orders/${d.id}/settle`, { date, note: note || null, debit_account: pay ? debit : null, credit_account: pay ? credit : null, over: over.map((m, n) => ({ item_id: m.item_id, amount: x[n].how === 'pay' ? x[n].amount : 0, reason: x[n].reason })) });
      toast('Đã quyết toán vật tư của đơn.'); onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`Quyết toán vật tư — đơn ${d.order_no}`} onClose={onClose} width="min(1000px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="tls-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || todo.length > 0} onClick={() => void save()} data-testid="tls-save"><Scale size={14} /> Quyết toán</button></>}>
      {todo.length > 0 && <div className="check-strip warn" data-testid="tls-todo">Chưa quyết toán được: {todo.join('; ')}.</div>}
      <div className="form-grid">
        <label className="fld"><span>Ngày<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <table className="lines-table tl-table" style={{ marginTop: 10 }} data-testid="tls-lines">
        <thead><tr><th>Vật tư</th><th className="num">Được dùng</th><th className="num">Đã dùng, hỏng mất</th><th className="num">Vượt mức</th><th className="num">Tiết kiệm</th></tr></thead>
        <tbody>{d.materials.map((m) => <tr key={m.item_id}><td><b>{m.item_code}</b> {m.item_name} <span className="muted">{m.unit}</span></td><td className="num">{q(m.allowed)}</td><td className="num">{q(Number(m.used) + Number(m.lost))}</td><td className={'num' + (Number(m.over) > 0 ? ' text-err' : '')}>{q(m.over)}</td><td className="num">{q(m.saved)}</td></tr>)}</tbody>
      </table>
      {over.length > 0 && <table className="lines-table tl-table" style={{ marginTop: 10 }} data-testid="tls-over">
        <thead><tr><th>Phần vượt mức</th><th style={{ width: 180 }}>Cách xử lý</th><th style={{ width: 140 }}>Tiền bồi thường</th><th>Nội dung đã thống nhất với khách</th></tr></thead>
        <tbody>{over.map((m, k) => <tr key={m.item_id}><td><b>{m.item_code}</b> {q(m.over)} {m.unit}</td>
          <td><select className="inp" aria-label="Cách xử lý" value={x[k].how} onChange={(e) => set(k, { how: e.target.value as 'accept' | 'pay' })}><option value="">Chọn…</option><option value="accept">Khách chấp nhận</option><option value="pay">Bồi thường khách</option></select></td>
          <td>{x[k].how === 'pay' && <MoneyInput value={x[k].amount} onChange={(v) => set(k, { amount: v })} />}</td><td><input className="inp" aria-label="Nội dung thống nhất" value={x[k].reason} maxLength={300} onChange={(e) => set(k, { reason: e.target.value })} /></td></tr>)}</tbody>
      </table>}
      {pay && <div className="form-grid" style={{ marginTop: 10 }}>
        <label className="fld"><span>Ghi Nợ<i className="req">*</i></span><Combo value={debit} options={accOpts} dropdownWidth={380} placeholder="Ví dụ 632" onChange={setDebit} /></label>
        <label className="fld"><span>Ghi Có<i className="req">*</i></span><Combo value={credit} options={accOpts} dropdownWidth={380} placeholder="Ví dụ 3388" onChange={setCredit} /></label>
      </div>}
    </Dialog>
  );
}
