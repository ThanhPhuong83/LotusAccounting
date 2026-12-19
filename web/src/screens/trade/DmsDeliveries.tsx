import { useMemo, useState } from 'react';
import { PackageCheck, RefreshCw, Truck, Undo2 } from 'lucide-react';
import { AttachmentPanel } from '../../components/Attachments';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, post } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import { useLoad } from '../inventory/WmsScreens';
import { drillTo } from '../../lib/drill';

// ================================================================ Giao hàng điểm bán (318): phân người giao, xem xác nhận trên điện thoại, nhập lại kho phần khách không nhận

type Cand = { voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; partner_code: string; partner_name: string; address: string | null; area_name: string | null;
  order_no: string | null; delivery_date: string | null; total_amount: number; description: string | null; lines: string | null };
type Dlv = { id: number; status: 'assigned' | 'confirmed'; voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; posting_date: string; voucher_status: string; partner_code: string;
  partner_name: string; address: string | null; area_name: string | null; user_id: number; user_name: string; plan_date: string; note: string | null; assigned_at: string; confirmed_at: string | null;
  receiver: string | null; confirm_note: string | null; diff: string | null; return_voucher_id: number | null; return_voucher_no: string | null; return_request_id: number | null;
  return_request_status: string | null; return_request_voucher_no: string | null; invoiced: boolean; photos: number };
type Line = { line_no: number; code: string; name: string; unit: string; shipped: number; received: number | null; missing_base: number | null; base_unit: string; reason: string | null; note: string | null;
  lot_no: string | null; track_serial: boolean; warehouse_code: string | null; serials: string | null };
type Person = { id: number; username: string; full_name: string | null };

const VIEWS = [['new', 'Chờ phân người giao'], ['assigned', 'Đang giao'], ['diff', 'Giao thiếu'], ['confirmed', 'Đã xác nhận']] as const;
type ViewKey = (typeof VIEWS)[number][0];
const docType = (t: string) => (t === 'XK' ? 'Phiếu giao' : 'Hoá đơn');
const addDays = (d: string, n: number) => { const x = new Date(`${d}T00:00:00Z`); x.setUTCDate(x.getUTCDate() + n); return x.toISOString().slice(0, 10); };
const opts = (rows: Person[] | null) => (rows ?? []).map((u) => ({ value: String(u.id), code: u.username, label: u.full_name ?? '' }));

/** Phần khách không nhận đã được xử lý tới đâu. */
function diffState(r: Dlv) {
  if (!r.diff) return r.status === 'confirmed' ? 'Đủ hàng' : '';
  if (r.voucher_type === 'XK') return r.return_voucher_no ? `Đã nhập lại ${r.return_voucher_no}` : 'Chưa nhập lại kho';
  if (r.return_request_status === 'rejected') return 'Từ chối nhận lại';
  return r.return_request_voucher_no ? `Phiếu trả lại ${r.return_request_voucher_no}` : 'Chờ lập phiếu trả lại';
}

export function DmsDeliveriesScreen() {
  const [view, setView] = useState<ViewKey>('new');
  const [from, setFrom] = useState(() => addDays(isoToday(), -30));
  const [to, setTo] = useState(isoToday());
  const [person, setPerson] = useState<number | null>(null);
  const [people] = useLoad<Person[]>(moduleOn('dms') ? '/dms/deliveries/people' : null);
  if (!moduleOn('dms')) return <Empty text="Đơn vị chưa bật Bán hàng hiện trường. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  const dated = view === 'new' || view === 'confirmed';
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="dlv-tabs">{VIEWS.map(([k, t]) => <button key={k} className={view === k ? 'on' : ''} onClick={() => setView(k)} data-testid={`dlv-tab-${k}`}>{t}</button>)}</div>
        {dated && <><DateInput value={from} onChange={(v) => v && setFrom(v)} /><span>–</span><DateInput value={to} onChange={(v) => v && setTo(v)} /></>}
        {view !== 'new' && <Combo value={person ? String(person) : null} options={opts(people)} allowClear placeholder="Người giao" onChange={(v) => setPerson(v ? Number(v) : null)} id="dlv-person" />}
      </div>
      {view === 'new' ? <NewTab key={`${from}-${to}`} from={from} to={to} people={people} /> : <ListTab key={view} view={view} from={from} to={to} person={person} />}
    </div>
  );
}

function NewTab({ from, to, people }: { from: string; to: string; people: Person[] | null }) {
  const [rows, load] = useLoad<Cand[]>('/dms/deliveries', { view: 'new', from, to });
  const [picks, setPicks] = useState<number[]>([]);
  const [open, setOpen] = useState(false);
  const toggle = (id: number) => setPicks((p) => (p.includes(id) ? p.filter((x) => x !== id) : [...p, id]));
  const cols = useMemo<Column<Cand>[]>(() => [
    { key: 'pick', title: '', width: 36, align: 'center', value: () => '', render: (r) => <input type="checkbox" aria-label={`Chọn ${r.voucher_no}`} checked={picks.includes(r.voucher_id)} onClick={(e) => e.stopPropagation()}
      onChange={() => toggle(r.voucher_id)} data-testid={`dlv-pick-${r.voucher_no}`} /> },
    { key: 'voucher_type', title: 'Loại', width: 90, value: (r) => docType(r.voucher_type) }, { key: 'voucher_no', title: 'Số', width: 110 }, { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'partner_name', title: 'Điểm bán', width: 200 }, { key: 'address', title: 'Địa chỉ', width: 220 }, { key: 'area_name', title: 'Khu vực', width: 110 }, { key: 'order_no', title: 'Đơn', width: 100 },
    { key: 'delivery_date', title: 'Hẹn giao', type: 'date', width: 90 }, { key: 'lines', title: 'Hàng', width: 280 },
  ], [picks]);
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={picks.length === 0} onClick={() => setOpen(true)} data-testid="dlv-assign"><Truck size={14} /> Giao cho…{picks.length > 0 ? ` (${picks.length})` : ''}</button>
        <button className="btn" disabled={!rows?.length} onClick={() => setPicks(picks.length === rows?.length ? [] : (rows ?? []).map((r) => r.voucher_id))} data-testid="dlv-all">{picks.length > 0 && picks.length === rows?.length ? 'Bỏ chọn' : 'Chọn hết'}</button>
        <button className="btn" onClick={() => void load()} aria-label="Tải lại"><RefreshCw size={14} /></button>
      </div>
      <div className="muted small pad">Phiếu giao hàng chưa lập hoá đơn và hoá đơn bán kiêm xuất kho của điểm bán, đã ghi sổ. Chứng từ không qua người giao (khách tự lấy) thì để nguyên, lập hoá đơn như thường.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.voucher_id} loading={!rows} onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)} storageKey="sales/dms-deliveries/new" exportName="Cho phan nguoi giao"
        emptyText="Không có chứng từ chờ phân người giao" />
      {open && <AssignDialog ids={picks} people={people} onClose={() => setOpen(false)} onDone={() => { setOpen(false); setPicks([]); void load(); }} />}
    </>
  );
}

function AssignDialog({ ids, people, onClose, onDone }: { ids: number[]; people: Person[] | null; onClose: () => void; onDone: () => void }) {
  const [user, setUser] = useState<number | null>(null);
  const [date, setDate] = useState(isoToday());
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function save() {
    if (busy) return;
    if (!user) { setErr('Chọn người giao.'); return; }
    setBusy(true);
    try { await post('/dms/deliveries/assign', { voucher_ids: ids, user_id: user, plan_date: date, note: note.trim() || null }); toast(`Đã giao ${ids.length} chứng từ.`); onDone(); }
    catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`Giao ${ids.length} chứng từ cho người giao`} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow" data-testid="dlv-assign-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="dlv-assign-save">Giao</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Người giao</span><Combo value={user ? String(user) : null} options={opts(people)} onChange={(v) => setUser(v ? Number(v) : null)} id="dlv-user" /></label>
        <label className="fld"><span>Ngày giao</span><DateInput value={date} onChange={(v) => v && setDate(v)} /></label>
        <label className="fld span3"><span>Ghi chú cho người giao</span><input className="inp" value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} data-testid="dlv-note" /></label>
      </div>
      <p className="muted small">Danh sách gồm tài khoản có quyền Giao hàng trên điện thoại (dms.deliver). Người giao mở /#/ban trên điện thoại, mục Giao hàng.</p>
    </Dialog>
  );
}

function ListTab({ view, from, to, person }: { view: ViewKey; from: string; to: string; person: number | null }) {
  const [rows, load] = useLoad<Dlv[]>('/dms/deliveries', { view, from, to, ...(person ? { userId: String(person) } : {}) });
  const [sel, setSel] = useState<Dlv | null>(null);
  const [open, setOpen] = useState<Dlv | null>(null);
  const cols = useMemo<Column<Dlv>[]>(() => [
    { key: 'plan_date', title: 'Ngày giao', type: 'date', width: 90 }, { key: 'voucher_type', title: 'Loại', width: 84, value: (r) => docType(r.voucher_type) }, { key: 'voucher_no', title: 'Số', width: 110 },
    { key: 'partner_name', title: 'Điểm bán', width: 200 }, { key: 'area_name', title: 'Khu vực', width: 110 }, { key: 'user_name', title: 'Người giao', width: 140 },
    ...(view === 'assigned' ? [
      { key: 'address', title: 'Địa chỉ', width: 220 }, { key: 'note', title: 'Ghi chú', width: 180 },
      { key: 'voucher_status', title: 'Chứng từ', width: 110, value: (r) => (r.voucher_status === 'posted' ? 'Đã ghi sổ' : 'Bỏ ghi sổ'), cellClass: (r) => (r.voucher_status === 'posted' ? undefined : 'text-warn') },
    ] as Column<Dlv>[] : [
      { key: 'confirmed_at', title: 'Xác nhận lúc', width: 130, value: (r) => (r.confirmed_at ? fmtDateTime(r.confirmed_at) : '') }, { key: 'receiver', title: 'Người nhận', width: 130 },
      { key: 'diff', title: 'Giao thiếu (nhận / giao)', width: 260, cellClass: (r) => (r.diff ? 'text-warn' : undefined) },
      { key: 'state', title: 'Phần thiếu', width: 170, value: diffState }, { key: 'invoiced', title: 'Đã lập HĐ', type: 'bool', width: 80, value: (r) => r.voucher_type === 'HD' || r.invoiced },
    ] as Column<Dlv>[]),
    { key: 'photos', title: 'Ảnh', type: 'number', width: 56 },
  ], [view]);
  async function unassign() {
    if (!sel || !(await confirmDialog(`Bỏ giao ${sel.voucher_no} của ${sel.user_name}? Chứng từ trở lại danh sách chờ phân người giao.`, { danger: true }))) return;
    try { await del(`/dms/deliveries/${sel.id}`); toast('Đã bỏ giao.'); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="dlv-open">{view === 'diff' ? 'Xem, xử lý' : 'Chi tiết'}</button>
        {view === 'assigned' && <button className="btn" disabled={!sel} onClick={() => void unassign()} data-testid="dlv-unassign"><Undo2 size={14} /> Bỏ giao</button>}
        <button className="btn" disabled={!sel} onClick={() => sel && openVoucher(sel.voucher_type, sel.voucher_id)}>Mở chứng từ</button>
        <button className="btn" onClick={() => void load()} aria-label="Tải lại"><RefreshCw size={14} /></button>
      </div>
      {view === 'diff' && <div className="muted small pad">Khách nhận thiếu. Phiếu giao hàng: nhập lại kho phần thiếu, hoá đơn lập theo số khách nhận. Hoá đơn bán: lập phiếu hàng bán bị trả lại từ đề nghị trả hàng.</div>}
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey={`sales/dms-deliveries/${view}`} exportName="Giao hang diem ban" emptyText={view === 'diff' ? 'Không có lần giao thiếu chờ xử lý' : 'Không có lần giao'} />
      {open && <DeliveryDialog row={open} onClose={() => setOpen(null)} onDone={() => { setOpen(null); setSel(null); void load(); }} />}
    </>
  );
}

function DeliveryDialog({ row, onClose, onDone }: { row: Dlv; onClose: () => void; onDone: () => void }) {
  const [d] = useLoad<{ lines: Line[] }>(`/dms/deliveries/${row.id}`);
  const [date, setDate] = useState(isoToday());
  const [serials, setSerials] = useState<Record<number, string[]>>({});
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const done = row.status === 'confirmed';
  const canPost = can('voucher.edit') && can('voucher.post');
  const toReturn = done && row.voucher_type === 'XK' && !!row.diff && !row.return_voucher_id;
  async function run(fn: () => Promise<unknown>, ok: (r: unknown) => string) {
    if (busy) return;
    setBusy(true); setErr('');
    try { const r = await fn(); toast(ok(r)); onDone(); } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const back = () => run(() => post(`/dms/deliveries/${row.id}/return`, { date, lines: Object.entries(serials).map(([k, v]) => ({ line_no: Number(k), serials: v })) }),
    (r) => `Đã nhập lại kho, phiếu ${(r as { voucher_no: string }).voucher_no}.`);
  async function undoBack() {
    if (await confirmDialog(`Huỷ nhập lại, xoá phiếu ${row.return_voucher_no}?`, { danger: true })) await run(() => del(`/dms/deliveries/${row.id}/return`), () => 'Đã huỷ nhập lại.');
  }
  async function unconfirm() {
    if (await confirmDialog('Huỷ xác nhận? Lần giao trở lại Đang giao để người giao xác nhận lại.', { danger: true })) await run(() => post(`/dms/deliveries/${row.id}/unconfirm`, {}), () => 'Đã huỷ xác nhận.');
  }
  const pickSerial = (l: Line, s: string) => { setErr(''); setSerials((m) => { const cur = m[l.line_no] ?? []; return { ...m, [l.line_no]: cur.includes(s) ? cur.filter((x) => x !== s) : [...cur, s] }; }); };
  return (
    <Dialog title={`${docType(row.voucher_type)} ${row.voucher_no} — ${row.partner_name}`} onClose={onClose} width={940}
      footer={<>{err ? <div className="form-error grow" data-testid="dlv-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {done && !row.return_voucher_id && !row.invoiced && can('dms.manage') && <button className="btn btn-danger" disabled={busy} onClick={() => void unconfirm()} data-testid="dlv-unconfirm">Huỷ xác nhận</button>}
        {row.return_voucher_id && canPost && <button className="btn btn-danger" disabled={busy} onClick={() => void undoBack()} data-testid="dlv-return-undo">Huỷ nhập lại</button>}
        {toReturn && <button className="btn btn-primary" disabled={busy || !canPost || !d} onClick={() => void back()} title={canPost ? undefined : 'Cần quyền lập và ghi sổ chứng từ'} data-testid="dlv-return"><PackageCheck size={14} /> Nhập lại kho phần thiếu</button>}</>}>
      <div className="small">Người giao <b>{row.user_name}</b>, ngày giao {fmtDate(row.plan_date)}{row.note ? ` — ${row.note}` : ''}
        {done && <> · khách nhận lúc {fmtDateTime(row.confirmed_at)}, người nhận <b>{row.receiver}</b>{row.confirm_note ? ` — ${row.confirm_note}` : ''}</>}</div>
      <table className="tbl small" data-testid="dlv-lines">
        <thead><tr><th>Mặt hàng</th><th>ĐVT</th><th className="num">Giao</th><th className="num">Nhận</th><th>Lý do thiếu</th><th>Lô</th><th>Kho</th></tr></thead>
        <tbody>{(d?.lines ?? []).map((l) => { const short = Number(l.missing_base ?? 0) > 0; return (
          <tr key={l.line_no}><td>{l.code} · {l.name}{l.track_serial && !(toReturn && short) && l.serials ? <div className="muted">{l.serials}</div> : null}
            {toReturn && short && l.track_serial && (
              <div data-testid={`dlv-serials-${l.code}`}>Serial mang về ({(serials[l.line_no] ?? []).length}/{fmtMoney(l.missing_base, 3)}):{' '}
                {(l.serials ?? '').split(', ').filter(Boolean).map((s) => <label key={s} style={{ marginRight: 10, whiteSpace: 'nowrap' }}><input type="checkbox" checked={(serials[l.line_no] ?? []).includes(s)} onChange={() => pickSerial(l, s)} /> {s}</label>)}</div>)}</td>
            <td>{l.unit}</td><td className="num">{fmtMoney(l.shipped, 3)}</td><td className={short ? 'num text-warn' : 'num'}>{l.received == null ? '' : fmtMoney(l.received, 3)}</td>
            <td>{[l.reason, l.note].filter(Boolean).join(' — ')}</td><td>{l.lot_no}</td><td>{l.warehouse_code}</td></tr>); })}</tbody>
      </table>
      {toReturn && <div className="toolbar" style={{ marginTop: 8 }}>
        <label className="fld"><span>Ngày nhập lại</span><DateInput value={date} onChange={(v) => v && setDate(v)} /></label>
        <span className="muted small">Lập và ghi sổ phiếu nhập kho (Nợ TK hàng tồn kho / Có 157) theo giá vốn phiếu giao, về đúng kho, lô. Hàng mất, vỡ không về kho: vẫn nhập lại, rồi lập phiếu xuất kho ghi nhận thiệt hại.</span>
      </div>}
      {done && row.diff && <div className="pad-v small">Phần thiếu: {diffState(row)}
        {row.return_voucher_id && <> · <a href="#" onClick={(e) => { e.preventDefault(); openVoucher('NK', row.return_voucher_id); }}>Mở phiếu nhập</a></>}
        {row.voucher_type === 'HD' && <> · <a href="#" onClick={(e) => { e.preventDefault(); drillTo('sales/dms-visits', { tab: 'returns' }); }}>Mở đề nghị trả hàng</a></>}</div>}
      <AttachmentPanel voucherId={row.id} owner="dms_delivery" />
    </Dialog>
  );
}
