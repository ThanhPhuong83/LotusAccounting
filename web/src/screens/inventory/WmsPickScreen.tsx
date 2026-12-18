import { useMemo, useState } from 'react';
import { FileText, Layers, PackagePlus, Printer, RefreshCw, RotateCcw, Truck, Undo2, UserCheck, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { errorText, openPdf, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { openTradeVoucher } from '../trade/tradeTypes';
import { WhPicker, useLoad, type Worker } from './WmsScreens';

// ================================================================ Soạn hàng, giao hàng của kho theo việc (308): nguồn cần soạn, phiếu soạn, đợt soạn

type Source = { id: number; no: string; date?: string; due_date: string | null; partner_name: string | null; remaining: number; lines: number; blocked?: string | null };
type Andon = { id: number; called_at: string; accepted_at: string | null; note: string | null; station_code: string; station_name: string; worker_name: string | null; production_order_id: number | null;
  production_order_code: string | null; pick_no: string | null };
type Sources = { warehouse: { id: number; code: string; wms: boolean; shipping_bin_id: number | null; ship_doc: string }; sales: Source[]; transfers: Source[]; production: Source[]; andon: Andon[] };
type SrcLine = { key: number; order_line_id: number | null; item_id: number; item_code: string; item_name: string; unit: string; ordered: number; done: number; reserved: number; remaining: number };
type Pick = { id: number; pick_no: string; kind: Kind; status: string; due_date: string | null; created_at: string; shipped_at: string | null; note: string | null; wave_id: number | null; wave_no: string | null;
  warehouse_code: string; order_no: string | null; partner_name: string | null; transfer_no: string | null; to_warehouse_code: string | null; production_order_code: string | null; station_code: string | null;
  assigned_worker_id: number | null; assigned_worker_name: string | null; staging_bin_code: string; voucher_id: number | null; voucher_no: string | null; voucher_type: string | null; voucher_status: string | null;
  post_error: string | null; lines: number; planned: number; picked: number; short_qty: number; open_tasks: number; packages: number };
type Wave = { id: number; wave_no: string; status: string; note: string | null; created_at: string; warehouse_code: string; assigned_worker_name: string | null; picks: number; pick_nos: string | null; open_tasks: number };
type Kind = 'sale' | 'transfer' | 'production';
type Detail = { pick: Pick;
  lines: { id: number; line_no: number; item_code: string; item_name: string; unit: string; quantity: number; lot_no: string | null; short_qty: number; picked: number; open_qty: number }[];
  tasks: { id: number; status: string; item_code: string; unit: string; quantity: number; from_bin_code: string | null; suggested_lot: string | null; bin_code: string | null; lot_no: string | null;
    expiry_date: string | null; serials: string[] | null; worker_name: string | null; done_at: string | null; move_no: string | null; note: string | null }[];
  packages: { id: number; package_no: number; lines: { id: number; item_code: string; item_name: string; unit: string; lot_no: string | null; quantity: number }[] }[] };

const KIND: Record<Kind, string> = { sale: 'Đơn bán', transfer: 'Điều chuyển', production: 'Cấp vật tư SX' };
const PSTATUS: Record<string, string> = { open: 'Đang soạn', picked: 'Soạn xong', shipped: 'Đã giao', cancelled: 'Đã huỷ' };
const TSTATUS: Record<string, string> = { open: 'Chờ lấy', done: 'Đã lấy', short: 'Báo thiếu', cancelled: 'Đã bỏ' };
const qty = (v: number | null | undefined) => (v == null ? '' : fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : 3));
const dest = (p: Pick) => (p.kind === 'sale' ? p.partner_name ?? '' : p.kind === 'transfer' ? `Kho ${p.to_warehouse_code}` : `Lệnh ${p.production_order_code}${p.station_code ? ` · trạm ${p.station_code}` : ''}`);
const srcNo = (p: Pick) => p.order_no ?? p.transfer_no ?? p.production_order_code ?? '';

const TABS = [['sources', 'Cần soạn'], ['picks', 'Phiếu soạn'], ['waves', 'Đợt soạn']] as const;
type Tab = (typeof TABS)[number][0];

export function WmsPickScreen() {
  const [tab, setTab] = useState<Tab>('sources');
  const [wh, setWh] = useState<number | null>(null);
  if (!moduleOn('wms')) return <Empty text="Đơn vị chưa bật Quản lý kho theo việc. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="wmsp-tabs">{TABS.map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)} data-testid={`wmsp-tab-${k}`}>{t}</button>)}</div>
        <WhPicker value={wh} onChange={setWh} onlyWms />
      </div>
      {!wh ? <Empty text="Chưa có kho bật quản lý theo việc (Thiết lập kho theo việc › Kho)." />
        : tab === 'sources' ? <SourcesTab wh={wh} onCreated={() => setTab('picks')} />
        : tab === 'picks' ? <PicksTab wh={wh} />
        : <WavesTab wh={wh} />}
    </div>
  );
}

// ---------------------------------------------------------------- Cần soạn

function SourcesTab({ wh, onCreated }: { wh: number; onCreated: () => void }) {
  const [data, load] = useLoad<Sources>('/wms/pick-sources', { warehouseId: String(wh) });
  const [kind, setKind] = useState<Kind | 'andon'>('sale');
  const [sel, setSel] = useState<Source | null>(null);
  const [selA, setSelA] = useState<Andon | null>(null);
  const [creating, setCreating] = useState<{ kind: Kind; source: Source; andon?: Andon } | null>(null);
  const canEdit = can('voucher.edit');
  const rows = data ? (kind === 'sale' ? data.sales : kind === 'transfer' ? data.transfers : kind === 'production' ? data.production : []) : [];
  const cols = useMemo<Column<Source>[]>(() => [
    { key: 'no', title: kind === 'sale' ? 'Đơn bán' : kind === 'transfer' ? 'Lệnh điều chuyển' : 'Lệnh sản xuất', width: 130 },
    { key: 'due_date', title: kind === 'sale' ? 'Ngày giao' : kind === 'transfer' ? 'Ngày xuất' : 'Hạn hoàn thành', width: 100, value: (r) => (r.due_date ? fmtDate(r.due_date) : '') },
    { key: 'partner_name', title: kind === 'sale' ? 'Khách hàng' : kind === 'transfer' ? 'Nơi nhận' : 'Diễn giải', width: 260 },
    { key: 'lines', title: 'Số mặt hàng', width: 90, type: 'number' }, { key: 'remaining', title: 'Còn phải soạn', width: 110, type: 'number', decimals: 3 },
    { key: 'blocked', title: 'Duyệt', width: 160, value: (r) => (r.blocked ? `Chưa duyệt (${r.blocked})` : '') },
  ], [kind]);
  const acols = useMemo<Column<Andon>[]>(() => [
    { key: 'called_at', title: 'Gọi lúc', width: 130, value: (r) => fmtDateTime(r.called_at) }, { key: 'station_code', title: 'Trạm', width: 80 }, { key: 'station_name', title: 'Tên trạm', width: 160 },
    { key: 'worker_name', title: 'Người gọi', width: 140 }, { key: 'note', title: 'Ghi chú', width: 200 }, { key: 'production_order_code', title: 'Lệnh đang chạy', width: 120 },
    { key: 'accepted_at', title: 'Đã nhận', width: 70, value: (r) => (r.accepted_at ? '✓' : '') }, { key: 'pick_no', title: 'Phiếu soạn', width: 110 },
  ], []);
  const n = data ? { sale: data.sales.length, transfer: data.transfers.length, production: data.production.length, andon: data.andon.length } : null;
  return (
    <>
      <div className="toolbar">
        <div className="seg">{([['sale', 'Đơn bán'], ['transfer', 'Điều chuyển'], ['production', 'Lệnh sản xuất'], ['andon', 'Trạm gọi vật tư']] as const).map(([k, t]) => (
          <button key={k} className={kind === k ? 'on' : ''} onClick={() => { setKind(k); setSel(null); setSelA(null); }} data-testid={`wmsp-src-${k}`}>{t}{n ? ` (${n[k]})` : ''}</button>))}</div>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        {kind === 'andon'
          ? <button className="btn btn-primary" disabled={!canEdit || !selA?.production_order_id || !!selA?.pick_no} data-testid="wmsp-src-andon-create"
              onClick={() => selA?.production_order_id && setCreating({ kind: 'production', andon: selA, source: { id: selA.production_order_id, no: selA.production_order_code ?? '', due_date: null, partner_name: null, remaining: 0, lines: 0 } })}>
              <PackagePlus size={14} /> Lập phiếu cấp vật tư</button>
          : <button className="btn btn-primary" disabled={!canEdit || !sel || !!sel.blocked} onClick={() => sel && setCreating({ kind, source: sel })} data-testid="wmsp-src-create"><PackagePlus size={14} /> Lập phiếu soạn</button>}
      </div>
      {data && !data.warehouse.shipping_bin_id && <div className="form-error pad">Kho chưa chọn vị trí chờ giao — khai ở Thiết lập kho theo việc › Kho trước khi lập phiếu soạn.</div>}
      <div className="muted small pad">
        {kind === 'sale' ? 'Đơn bán đang thực hiện còn hàng phải giao từ kho này (trừ phần đã nằm trên phiếu soạn chưa giao), xếp theo ngày giao. Đơn cần duyệt mà chưa duyệt thì chưa soạn được.'
          : kind === 'transfer' ? 'Lệnh điều chuyển giữa nhà máy xuất từ kho này còn hàng phải xuất.'
          : kind === 'production' ? 'Lệnh sản xuất lấy vật tư ở kho này còn vật tư phải xuất theo định mức.'
          : 'Lời gọi vật tư chưa xong của trạm xưởng. Lập phiếu cấp vật tư cho lệnh đang chạy ở trạm: lời gọi được nhận ngay, giao xong thì lời gọi xong.'}
      </div>
      {kind === 'andon'
        ? <DataGrid rows={data?.andon ?? []} columns={acols} rowKey={(r) => r.id} loading={!data} selectedKey={selA?.id ?? null} onSelect={(r) => setSelA(r ?? null)}
            storageKey="inventory/wms-pick/andon" exportName="Tram goi vat tu" emptyText="Không có lời gọi vật tư" />
        : <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} loading={!data} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && !r.blocked && setCreating({ kind: kind as Kind, source: r })}
            rowClass={(r) => (r.blocked ? 'row-warn' : undefined)} storageKey={`inventory/wms-pick/src-${kind}`} exportName="Can soan" emptyText="Không có gì cần soạn" />}
      {creating && <CreateDialog wh={wh} kind={creating.kind} source={creating.source} andon={creating.andon} onClose={() => setCreating(null)}
        onDone={() => { setCreating(null); setSel(null); setSelA(null); void load(); onCreated(); }} />}
    </>
  );
}

function CreateDialog({ wh, kind, source, andon, onClose, onDone }: { wh: number; kind: Kind; source: Source; andon?: Andon; onClose: () => void; onDone: () => void }) {
  const [lines] = useLoad<SrcLine[]>('/wms/pick-sources/lines', { warehouseId: String(wh), kind, sourceId: String(source.id) });
  const [q, setQ] = useState<Record<number, string>>({});
  const [lots, setLots] = useState<Record<number, string>>({});
  const [due, setDue] = useState<string | null>(source.due_date?.slice(0, 10) ?? null);
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const val = (l: SrcLine) => q[l.key] ?? String(l.remaining);
  async function save() {
    const body = (lines ?? []).map((l) => ({ order_line_id: l.order_line_id, item_id: l.item_id, quantity: Number(val(l).replace(',', '.')) || 0, lot_no: lots[l.key]?.trim() || null })).filter((l) => l.quantity > 0);
    if (!body.length) return setErr('Nhập số cần soạn của ít nhất một dòng.');
    setBusy(true);
    try {
      const r = await post<{ pick_no: string }>('/wms/picks', { warehouse_id: wh, kind, source_id: source.id, andon_id: andon?.id ?? null, due_date: due, note: note.trim() || null, lines: body });
      toast(`Đã lập phiếu soạn ${r.pick_no}. Máy cầm tay của kho thấy ngay.`); onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`Lập phiếu soạn — ${KIND[kind].toLowerCase()} ${source.no}${andon ? ` (trạm ${andon.station_code} gọi)` : ''}`} onClose={onClose} width={860}
      footer={<>{err ? <div className="form-error grow" data-testid="wmsp-create-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || !lines} onClick={() => void save()} data-testid="wmsp-create-save">Lập phiếu soạn</button></>}>
      <table className="tbl" data-testid="wmsp-create-lines"><thead><tr><th>Mặt hàng</th><th>ĐVT</th><th className="num">{kind === 'production' ? 'Định mức' : 'Đặt'}</th><th className="num">Đã giao</th>
        <th className="num">Đang soạn</th><th className="num">Còn</th><th className="num">Soạn lần này</th>{kind === 'sale' && <th>Lô khách yêu cầu</th>}</tr></thead>
        <tbody>{lines?.map((l) => <tr key={l.key}><td>{l.item_code} {l.item_name}</td><td>{l.unit}</td><td className="num">{qty(l.ordered)}</td><td className="num">{qty(l.done)}</td><td className="num">{qty(l.reserved)}</td>
          <td className="num">{qty(l.remaining)}</td>
          <td><input className="inp num" style={{ width: 100 }} inputMode="decimal" value={val(l)} disabled={l.remaining <= 0} onChange={(e) => setQ({ ...q, [l.key]: e.target.value })} data-testid={`wmsp-q-${l.item_code}`} /></td>
          {kind === 'sale' && <td><input className="inp" style={{ width: 120 }} value={lots[l.key] ?? ''} maxLength={60} disabled={l.remaining <= 0} onChange={(e) => setLots({ ...lots, [l.key]: e.target.value })} /></td>}
        </tr>)}</tbody></table>
      <div className="form-grid" style={{ marginTop: 8 }}>
        <label className="fld"><span>Ngày cần giao</span><DateInput value={due} onChange={setDue} /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <p className="muted small">Hệ thống lập việc soạn: lấy ở khu soạn lẻ trước khu cất trữ, ô một mình đủ số trước, theo thứ tự đi; mặt hàng theo dõi lô gợi ý lô hạn dùng sớm trước, nhập trước (đơn bán bỏ lô hết hạn; lô đang thu hồi không bán, không cấp sản xuất). Ghi lô khách yêu cầu thì chỉ soạn lô đó. Phần không tìm được vị trí thành việc "chưa rõ vị trí" — nhân viên quét vị trí thực lấy hoặc báo thiếu.</p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- Phiếu soạn

function PicksTab({ wh }: { wh: number }) {
  const [status, setStatus] = useState('');
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 30); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, load] = useLoad<Pick[]>('/wms/picks', { warehouseId: String(wh), status, from: from ?? '', to: to ?? '' });
  const [workers] = useLoad<Worker[]>('/wms/workers');
  const [sel, setSel] = useState<Pick | null>(null);
  const [detail, setDetail] = useState<number | null>(null);
  const [assign, setAssign] = useState(false);
  const canEdit = can('voucher.edit');
  const cols = useMemo<Column<Pick>[]>(() => [
    { key: 'pick_no', title: 'Phiếu soạn', width: 110 }, { key: 'kind', title: 'Loại', width: 100, value: (r) => KIND[r.kind] }, { key: 'status', title: 'Trạng thái', width: 90, value: (r) => PSTATUS[r.status] },
    { key: 'due_date', title: 'Ngày giao', width: 90, value: (r) => (r.due_date ? fmtDate(r.due_date) : '') }, { key: 'source', title: 'Đơn / lệnh', width: 110, value: srcNo },
    { key: 'dest', title: 'Giao cho', width: 200, value: dest }, { key: 'wave_no', title: 'Đợt', width: 100 }, { key: 'assigned_worker_name', title: 'Người soạn', width: 130 },
    { key: 'planned', title: 'Cần soạn', width: 80, type: 'number', decimals: 3 }, { key: 'picked', title: 'Đã lấy', width: 80, type: 'number', decimals: 3 },
    { key: 'short_qty', title: 'Giao thiếu', width: 80, type: 'number', decimals: 3, cellClass: (r) => (r.short_qty > 0 ? 'cell-warn' : undefined) },
    { key: 'open_tasks', title: 'Việc còn', width: 70, type: 'number' }, { key: 'packages', title: 'Thùng', width: 60, type: 'number' }, { key: 'staging_bin_code', title: 'Chờ giao ở', width: 90 },
    { key: 'voucher_no', title: 'Chứng từ', width: 110 }, { key: 'voucher_status', title: 'Ghi sổ', width: 70, value: (r) => (r.voucher_id ? (r.voucher_status === 'posted' ? '✓' : 'nháp') : r.status === 'shipped' ? 'đã xoá' : '') },
    { key: 'post_error', title: 'Ghi chú chứng từ', width: 260 },
  ], []);
  const act = async (path: string, msg: string, confirm?: string) => {
    if (!sel || (confirm && !(await confirmDialog(confirm, { danger: true })))) return;
    try { const r = await post<{ voucher_no?: string; posted?: boolean; post_error?: string | null }>(path); toast(r?.voucher_no ? `${msg} ${r.voucher_no}${r.posted ? ' đã ghi sổ.' : ` — ${r.post_error ?? 'nháp'}`}` : msg); setSel(null); void load(); }
    catch (e) { toast(errorText(e), 'error'); }
  };
  return (
    <>
      <div className="toolbar">
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} data-testid="wmsp-status"><option value="">Tất cả</option>{Object.entries(PSTATUS).map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select>
        <label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!sel} onClick={() => sel && setDetail(sel.id)} data-testid="wmsp-detail">Chi tiết</button>
        <button className="btn" disabled={!canEdit || !sel || !['open', 'picked'].includes(sel.status)} onClick={() => setAssign(true)}><UserCheck size={14} /> Giao người</button>
        <button className="btn btn-primary" disabled={!canEdit || sel?.status !== 'picked'} data-testid="wmsp-ship"
          onClick={() => void act(`/wms/picks/${sel?.id}/ship`, 'Đã giao, chứng từ', `Xác nhận giao phiếu ${sel?.pick_no}? Hệ thống lập chứng từ xuất theo số đã lấy${sel && sel.short_qty > 0 ? `; phần thiếu ${qty(sel.short_qty)} còn trên ${sel.kind === 'sale' ? 'đơn' : 'lệnh'}` : ''}.`)}>
          <Truck size={14} /> Xác nhận giao</button>
        <button className="btn" disabled={!sel?.voucher_id || !sel.voucher_type} onClick={() => sel?.voucher_id && sel.voucher_type && openTradeVoucher(sel.voucher_type, sel.voucher_id)} data-testid="wmsp-voucher"><FileText size={14} /> Mở chứng từ</button>
        <button className="btn" disabled={!sel} onClick={() => sel && void openPdf(`/wms/picks/${sel.id}/packing.pdf`, `DongGoi-${sel.pick_no}.pdf`).catch((e) => toast(errorText(e), 'error'))} data-testid="wmsp-packing"><Printer size={14} /> Phiếu đóng gói</button>
        <button className="btn" disabled={!sel?.packages} onClick={() => sel && void openPdf(`/wms/picks/${sel.id}/box-labels.pdf`, `NhanThung-${sel.pick_no}.pdf`).catch((e) => toast(errorText(e), 'error'))}><Printer size={14} /> Nhãn thùng</button>
        <button className="btn" disabled={!canEdit || !sel || !['open', 'picked'].includes(sel.status)} onClick={() => void act(`/wms/picks/${sel?.id}/cancel`, 'Đã huỷ phiếu soạn.', `Huỷ phiếu soạn ${sel?.pick_no}?`)}><X size={14} /> Huỷ phiếu</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'shipped' || !!sel?.voucher_id} onClick={() => void act(`/wms/picks/${sel?.id}/reopen`, 'Đã mở lại phiếu soạn.')}><RotateCcw size={14} /> Mở lại</button>
      </div>
      <div className="muted small pad">Nhân viên kho soạn trên máy cầm tay (đi theo thứ tự vị trí, quét vị trí, hàng, lô, serial), đóng thùng rồi xác nhận giao; văn phòng cũng xác nhận giao được ở đây. Giao thì lập chứng từ theo số thực lấy, lấy hàng từ vị trí chờ giao: đơn bán — hoá đơn bán nháp hoặc phiếu giao hàng (theo thiết lập kho); lệnh sản xuất — phiếu xuất kho Nợ 621; điều chuyển — phiếu chuyển sang kho hàng đi đường. Dòng vàng: có giao thiếu.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => setDetail(r.id)}
        rowClass={(r) => (r.short_qty > 0 || (r.post_error && r.voucher_status !== 'posted' && r.status === 'shipped' && r.kind !== 'sale') ? 'row-warn' : undefined)}
        storageKey="inventory/wms-pick/picks" exportName="Phieu soan" emptyText="Chưa có phiếu soạn" />
      {detail && <PickDialog id={detail} onClose={() => setDetail(null)} onChanged={() => void load()} />}
      {assign && sel && (
        <Dialog title={`Giao phiếu soạn ${sel.pick_no}`} onClose={() => setAssign(false)} width={420} footer={<button className="btn" onClick={() => setAssign(false)}>Đóng</button>}>
          <div className="form-grid"><label className="fld span3"><span>Nhân viên (để trống = máy nào trong kho cũng thấy)</span>
            <Combo value={sel.assigned_worker_id ? String(sel.assigned_worker_id) : null} allowClear options={(workers ?? []).filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name }))}
              onChange={(v) => void put(`/wms/picks/${sel.id}/assign`, { worker_id: v ? Number(v) : null }).then(() => { setAssign(false); void load(); }, (e) => toast(errorText(e), 'error'))} id="wmsp-worker" /></label></div>
        </Dialog>
      )}
    </>
  );
}

function PickDialog({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const [d, load] = useLoad<Detail>(`/wms/picks/${id}`);
  const editable = d && ['open', 'picked'].includes(d.pick.status) && can('voucher.edit');
  async function undo(t: Detail['tasks'][number]) {
    const text = t.status === 'done' ? `Huỷ việc đã lấy ${t.item_code} ${qty(t.quantity)} ở ${t.bin_code ?? 'chưa xếp'}? Phiếu điều chuyển vị trí ${t.move_no ?? ''} bị xoá, hàng về chỗ cũ, việc mở lại.`
      : `Bỏ lần báo thiếu ${t.item_code}? Việc lập lại sau lần báo này bị bỏ, việc mở lại.`;
    if (!(await confirmDialog(text, { danger: true }))) return;
    try { await post(`/wms/pick-tasks/${t.id}/undo`); toast('Đã mở lại việc.'); void load(); onChanged(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <Dialog title={d ? `Phiếu soạn ${d.pick.pick_no} · ${KIND[d.pick.kind].toLowerCase()} ${srcNo(d.pick)} · ${PSTATUS[d.pick.status]}` : 'Phiếu soạn'} onClose={onClose} width={1000} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      {d && <>
        <div className="muted small">Giao cho {dest(d.pick)} · chờ giao ở {d.pick.staging_bin_code}{d.pick.voucher_no ? ` · chứng từ ${d.pick.voucher_no}` : ''}{d.pick.post_error ? ` — ${d.pick.post_error}` : ''}</div>
        <h4>Dòng cần soạn</h4>
        <table className="tbl" data-testid="wmsp-d-lines"><thead><tr><th>#</th><th>Mặt hàng</th><th>Lô yêu cầu</th><th className="num">Cần soạn</th><th className="num">Đã lấy</th><th className="num">Chờ lấy</th><th className="num">Giao thiếu</th></tr></thead>
          <tbody>{d.lines.map((l) => <tr key={l.id}><td>{l.line_no}</td><td>{l.item_code} {l.item_name}</td><td>{l.lot_no}</td><td className="num">{qty(l.quantity)} {l.unit}</td><td className="num">{qty(l.picked)}</td>
            <td className="num">{qty(l.open_qty)}</td><td className="num">{l.short_qty > 0 ? qty(l.short_qty) : ''}</td></tr>)}</tbody></table>
        <h4>Việc soạn</h4>
        <table className="tbl" data-testid="wmsp-d-tasks"><thead><tr><th>Trạng thái</th><th>Mặt hàng</th><th className="num">Số lượng</th><th>Lấy ở (gợi ý)</th><th>Lô gợi ý</th><th>Thực lấy ở</th><th>Lô</th><th>Serial</th><th>Người lấy</th><th>Lúc</th><th>Phiếu điều chuyển</th><th /></tr></thead>
          <tbody>{d.tasks.map((t) => <tr key={t.id}><td>{TSTATUS[t.status]}{t.note ? ` · ${t.note}` : ''}</td><td>{t.item_code}</td><td className="num">{qty(t.quantity)} {t.unit}</td><td>{t.from_bin_code ?? 'chưa rõ'}</td><td>{t.suggested_lot}</td>
            <td>{t.bin_code}</td><td>{t.lot_no}</td><td>{t.serials?.join(', ')}</td><td>{t.worker_name}</td><td>{t.done_at ? fmtDateTime(t.done_at) : ''}</td><td>{t.move_no}</td>
            <td>{editable && (t.status === 'done' || t.status === 'short') && <button className="btn btn-sm" onClick={() => void undo(t)} data-testid={`wmsp-undo-${t.id}`}><Undo2 size={12} /> Huỷ</button>}</td></tr>)}</tbody></table>
        {d.packages.length > 0 && <><h4>Thùng</h4>
          <table className="tbl"><thead><tr><th>Thùng</th><th>Hàng trong thùng</th></tr></thead>
            <tbody>{d.packages.map((k) => <tr key={k.id}><td>{k.package_no}/{d.packages.length}</td><td>{k.lines.map((l) => `${l.item_code} ${qty(l.quantity)} ${l.unit}${l.lot_no ? ` (lô ${l.lot_no})` : ''}`).join('; ')}</td></tr>)}</tbody></table></>}
      </>}
    </Dialog>
  );
}

// ---------------------------------------------------------------- Đợt soạn

function WavesTab({ wh }: { wh: number }) {
  const [rows, load] = useLoad<Wave[]>('/wms/waves', { warehouseId: String(wh) });
  const [sel, setSel] = useState<Wave | null>(null);
  const [creating, setCreating] = useState(false);
  const canEdit = can('voucher.edit');
  const cols = useMemo<Column<Wave>[]>(() => [
    { key: 'wave_no', title: 'Đợt soạn', width: 110 }, { key: 'status', title: 'Trạng thái', width: 90, value: (r) => ({ open: 'Đang soạn', done: 'Xong', cancelled: 'Đã bỏ' } as Record<string, string>)[r.status] },
    { key: 'created_at', title: 'Lập lúc', width: 130, value: (r) => fmtDateTime(r.created_at) }, { key: 'note', title: 'Ghi chú', width: 200 }, { key: 'assigned_worker_name', title: 'Người soạn', width: 140 },
    { key: 'picks', title: 'Số phiếu', width: 70, type: 'number' }, { key: 'pick_nos', title: 'Phiếu soạn', width: 300 }, { key: 'open_tasks', title: 'Việc còn', width: 70, type: 'number' },
  ], []);
  async function cancel() {
    if (!sel || !(await confirmDialog(`Bỏ đợt ${sel.wave_no}? Các phiếu soạn chưa giao trở lại riêng lẻ, việc đã lấy giữ nguyên.`, { danger: true }))) return;
    try { await post(`/wms/waves/${sel.id}/cancel`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setCreating(true)} data-testid="wmsp-wave-new"><Layers size={14} /> Gom đợt soạn</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'open'} onClick={() => void cancel()}><X size={14} /> Bỏ đợt</button>
      </div>
      <div className="muted small pad">Gom nhiều phiếu soạn vào một lượt đi: máy cầm tay hiện việc của cả đợt theo thứ tự đi trong kho, mỗi việc ghi phiếu / khách của nó, hàng mỗi phiếu về vị trí chờ giao riêng theo phiếu. Đợt xong khi mọi phiếu đã giao hoặc huỷ.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
        storageKey="inventory/wms-pick/waves" exportName="Dot soan" emptyText="Chưa có đợt soạn" />
      {creating && <WaveDialog wh={wh} onClose={() => setCreating(false)} onDone={() => { setCreating(false); void load(); }} />}
    </>
  );
}

function WaveDialog({ wh, onClose, onDone }: { wh: number; onClose: () => void; onDone: () => void }) {
  const [picks] = useLoad<Pick[]>('/wms/picks', { warehouseId: String(wh), status: 'open' });
  const [workers] = useLoad<Worker[]>('/wms/workers');
  const [ids, setIds] = useState<number[]>([]);
  const [note, setNote] = useState('');
  const [worker, setWorker] = useState<number | null>(null);
  const [err, setErr] = useState('');
  const free = (picks ?? []).filter((p) => !p.wave_id);
  async function save() {
    try { const r = await post<{ wave_no: string }>('/wms/waves', { warehouse_id: wh, pick_ids: ids, note: note.trim() || null, worker_id: worker }); toast(`Đã gom đợt ${r.wave_no}.`); onDone(); }
    catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Gom đợt soạn" onClose={onClose} width={820}
      footer={<>{err ? <div className="form-error grow" data-testid="wmsp-wave-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={!ids.length} onClick={() => void save()} data-testid="wmsp-wave-save">Gom {ids.length} phiếu</button></>}>
      <table className="tbl" data-testid="wmsp-wave-picks"><thead><tr><th /><th>Phiếu soạn</th><th>Loại</th><th>Ngày giao</th><th>Giao cho</th><th className="num">Việc</th></tr></thead>
        <tbody>{free.map((p) => <tr key={p.id}><td><input type="checkbox" checked={ids.includes(p.id)} onChange={(e) => setIds(e.target.checked ? [...ids, p.id] : ids.filter((x) => x !== p.id))} data-testid={`wmsp-wave-${p.pick_no}`} /></td>
          <td>{p.pick_no}</td><td>{KIND[p.kind]}</td><td>{p.due_date ? fmtDate(p.due_date) : ''}</td><td>{dest(p)}</td><td className="num">{p.open_tasks}</td></tr>)}
          {picks && free.length === 0 && <tr><td colSpan={6} className="muted">Không có phiếu đang soạn nào ngoài đợt.</td></tr>}</tbody></table>
      <div className="form-grid" style={{ marginTop: 8 }}>
        <label className="fld"><span>Người soạn</span><Combo value={worker ? String(worker) : null} allowClear options={(workers ?? []).filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name }))}
          onChange={(v) => setWorker(v ? Number(v) : null)} id="wmsp-wave-worker" /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
    </Dialog>
  );
}

