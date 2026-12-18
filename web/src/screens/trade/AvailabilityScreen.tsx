import { useEffect, useMemo, useState } from 'react';
import { ArrowRightLeft, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { can } from '../../lib/session';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney } from '../../lib/format';

type SoRow = {
  line_id: number; order_id: number; order_no: string; order_date: string; delivery_date: string | null; due_date: string;
  partner_id: number; partner_code: string; partner_name: string; item_id: number; item_code: string; item_name: string; unit: string;
  quantity: number; remaining: number; on_time: number; short: number; full_date: string | null; state: 'ok' | 'late' | 'none' | 'transfer';
  /** Kho xuất ghi trên dòng đơn; số thiếu ở kho đó khi cả đơn vị vẫn đủ. */
  warehouse_id: number | null; warehouse_code: string | null; warehouse_short: number; warehouse_full_date: string | null;
  days_late: number | null; overdue: boolean;
};
type Point = {
  date: string; kind: string; source: string; in: number; out: number; balance: number; available: number;
  line_id: number | null; order_id: number | null; short: number | null; full_date: string | null;
};
type ItemTimeline = { warehouse_code: string | null; item_id: number; item_code: string; item_name: string; unit: string; today: string; on_hand: number; available_now: number; ending: number; points: Point[] };

const qty = (v: number) => fmtMoney(v, 3);

export function AtpState({ r }: { r: Pick<SoRow, 'state' | 'days_late'> }) {
  if (r.state === 'ok') return <span className="badge badge-ok">Đủ hàng</span>;
  if (r.state === 'late') return <span className="badge badge-warn" title="Hàng về sau ngày giao">Trễ {r.days_late} ngày</span>;
  if (r.state === 'transfer') return <span className="badge badge-warn" title="Cả đơn vị đủ hàng nhưng kho xuất ghi trên đơn không đủ giao đúng hạn">Cần chuyển kho</span>;
  return <span className="badge badge-err" title="Hàng hiện có và sắp về (đơn mua, lệnh sản xuất) không đủ — cần đặt mua / sản xuất thêm">Chưa có nguồn</span>;
}

const KIND: Record<string, string> = { SO: 'Đơn bán', PO: 'Đơn mua', MO: 'Lệnh sản xuất', WIP: 'Đã hoàn thành', BY: 'Phụ phẩm', TR: 'Điều chuyển', SC: 'Lệnh gia công', MAT: 'NVL sản xuất / gia công', IN: 'Nhập kho', OUT: 'Xuất kho' };

/** Khả năng đáp ứng đơn bán (156): các dòng đơn bán đang mở giao đúng hạn được bao nhiêu (đến hạn trước giao trước), ngày đủ hàng. */
export function AvailabilityScreen() {
  const partners = useCatalog('partners');
  const items = useCatalog('items');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_customer).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const [to, setTo] = useState<string | null>(null);
  const [partnerId, setPartnerId] = useState<number | null>(null);
  const [itemId, setItemId] = useState<number | null>(null);
  const [onlyShort, setOnlyShort] = useState(true);
  const [rows, setRows] = useState<SoRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [open, setOpen] = useState<{ item: number; wh: number | null } | null>(null);
  const [src, setSrc] = useState<number | null>(null);

  function load() {
    setLoading(true);
    get<{ rows: SoRow[] }>('/atp/sales-orders', { to: to ?? undefined, partnerId: partnerId ?? undefined, itemId: itemId ?? undefined, onlyShort: onlyShort || undefined })
      .then((r) => setRows(r.rows), (e) => toast(errorText(e), 'error'))
      .finally(() => setLoading(false));
  }
  useEffect(load, [to, partnerId, itemId, onlyShort]);

  const columns = useMemo<Column<SoRow>[]>(() => [
    { key: 'state', title: 'Đáp ứng', width: 128, align: 'center', value: (r) => r.state, render: (r) => <AtpState r={r} /> },
    { key: 'due_date', title: 'Hạn giao', type: 'date', width: 92, cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'order_no', title: 'Đơn bán', width: 110 },
    { key: 'order_date', title: 'Ngày đặt', type: 'date', width: 90 },
    { key: 'partner_code', title: 'Mã KH', width: 80 },
    { key: 'partner_name', title: 'Khách hàng', width: 170 },
    { key: 'item_code', title: 'Mã hàng', width: 90, render: (r) => <span className="link">{r.item_code}</span> },
    { key: 'item_name', title: 'Tên hàng', width: 170 },
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'warehouse_code', title: 'Kho xuất', width: 80 },
    { key: 'remaining', title: 'Còn phải giao', type: 'number', decimals: 3, width: 96 },
    { key: 'on_time', title: 'Giao đúng hạn được', type: 'number', decimals: 3, width: 110 },
    { key: 'short', title: 'Thiếu', type: 'number', decimals: 3, width: 80, cellClass: (r) => (r.short > 0 ? 'text-err' : undefined) },
    { key: 'warehouse_short', title: 'Thiếu ở kho xuất', type: 'number', decimals: 3, width: 106, cellClass: (r) => (r.warehouse_short > 0 ? 'text-err' : undefined) },
    { key: 'full_date', title: 'Ngày đủ hàng', type: 'date', width: 100, render: (r) => (r.full_date ? fmtDate(r.full_date) : <span className="muted">—</span>) },
    { key: 'sources', title: 'Nguồn khác', width: 96, align: 'center', value: () => '',
      render: (r) => (r.warehouse_id && r.state !== 'ok' ? <button type="button" className="btn btn-sm" data-testid={`atp-src-${r.line_id}`} title="Kho, nhà máy khác có hàng" onClick={(e) => { e.stopPropagation(); setSrc(r.line_id); }}><ArrowRightLeft size={12} /> Xem</button> : null) },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Hạn giao đến <DateInput value={to} onChange={setTo} /></label>
        <label className="tb-field">Khách hàng <Combo value={partnerId ? String(partnerId) : null} options={partnerOpts} allowClear dropdownWidth={380}
          onChange={(v) => setPartnerId(v ? Number(v) : null)} /></label>
        <label className="tb-field">Mặt hàng <Combo value={itemId ? String(itemId) : null} options={itemOpts} allowClear dropdownWidth={380}
          onChange={(v) => setItemId(v ? Number(v) : null)} /></label>
        <label className="tb-field"><input type="checkbox" checked={onlyShort} onChange={(e) => setOnlyShort(e.target.checked)} /> Chỉ dòng không đủ hàng</label>
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Tồn kho đến hôm nay cộng hàng sắp về (đơn mua, lệnh sản xuất đang thực hiện, chứng từ kho ngày sau), chia cho các dòng đơn bán đang mở theo hạn giao
        (cùng ngày: đơn đặt trước giao trước; NVL lệnh sản xuất được ưu tiên). Dòng có ghi kho xuất được xét thêm riêng kho đó. Bấm đúp một dòng để xem diễn biến tồn của mặt hàng.
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.line_id} loading={loading} onOpen={(r) => setOpen({ item: r.item_id, wh: r.state === 'transfer' ? r.warehouse_id : null })}
        rowClass={(r) => (r.state === 'none' ? 'row-overdue' : undefined)} storageKey="sales/availability" exportName="Kha nang dap ung don ban"
        emptyText={onlyShort ? 'Mọi dòng đơn bán đang mở đều đủ hàng giao đúng hạn' : 'Không có dòng đơn bán đang mở'} />
      {open && <AtpItemDialog itemId={open.item} warehouseId={open.wh} onClose={() => setOpen(null)} />}
      {src != null && <AtpSourcesDialog lineId={src} onClose={() => setSrc(null)} onDone={() => { setSrc(null); load(); }} />}
    </div>
  );
}

/** Diễn biến tồn dự kiến và số hứa giao được của một mặt hàng, cả đơn vị hoặc riêng một kho. */
export function AtpItemDialog({ itemId, warehouseId = null, onClose }: { itemId: number; warehouseId?: number | null; onClose: () => void }) {
  const [d, setD] = useState<ItemTimeline | null>(null);
  useEffect(() => {
    get<ItemTimeline>(`/atp/items/${itemId}`, { warehouseId: warehouseId ?? undefined }).then(setD, (e) => toast(errorText(e), 'error'));
  }, [itemId, warehouseId]);
  return (
    <Dialog title={d ? `Khả năng đáp ứng — ${d.item_code} ${d.item_name}${d.warehouse_code ? `, kho ${d.warehouse_code}` : ''}` : 'Khả năng đáp ứng'} onClose={onClose} width={1000}
      footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      {!d ? <div className="muted pad">Đang tải…</div> : (
        <>
          <div className="muted small" style={{ marginBottom: 6 }} data-testid="atp-summary">
            Tồn hôm nay <b>{qty(d.on_hand)}</b> {d.unit} · hứa giao thêm được ngay <b>{qty(d.available_now)}</b> · tồn dự kiến sau mọi đơn <b>{qty(d.ending)}</b>.
            {' '}"Hứa giao được" = số còn nhận thêm đơn giao vào ngày đó mà không lấy hàng của các đơn đã có.{d.warehouse_code && ' Chỉ gồm đơn mua, đơn bán, lệnh sản xuất có ghi kho này.'}
          </div>
          <div style={{ maxHeight: 460, overflow: 'auto' }}>
            <table className="plain-table" data-testid="atp-timeline">
              <thead><tr><th>Ngày</th><th>Loại</th><th>Chứng từ</th><th className="r">Nhập</th><th className="r">Xuất</th><th className="r">Tồn dự kiến</th><th className="r">Hứa giao được</th><th>Đơn bán</th></tr></thead>
              <tbody>
                <tr className="b"><td>{fmtDate(d.today)}</td><td colSpan={4}>Tồn hiện có</td><td className="r">{qty(d.on_hand)}</td><td className="r">{qty(d.available_now)}</td><td /></tr>
                {d.points.map((p, k) => (
                  <tr key={k} className={p.short ? 'row-overdue' : ''}>
                    <td>{fmtDate(p.date)}</td><td>{KIND[p.kind] ?? p.kind}</td><td>{p.source}</td>
                    <td className="r">{p.in ? qty(p.in) : ''}</td><td className="r">{p.out ? qty(p.out) : ''}</td>
                    <td className={'r' + (p.balance < 0 ? ' text-err' : '')}>{qty(p.balance)}</td><td className="r">{qty(p.available)}</td>
                    <td className="small">{p.line_id == null ? '' : p.short ? <span className="text-err">thiếu {qty(p.short)}{p.full_date ? ` · đủ ${fmtDate(p.full_date)}` : ' · chưa có nguồn'}</span>
                      : <span className="muted">đủ</span>}</td>
                  </tr>
                ))}
                {d.points.length === 0 && <tr><td colSpan={8} className="muted center pad">Không có đơn bán / đơn mua / lệnh sản xuất đang mở của mặt hàng.</td></tr>}
              </tbody>
            </table>
          </div>
        </>
      )}
    </Dialog>
  );
}

type Source = { warehouse_id: number; warehouse_code: string; warehouse_name: string; plant_id: number | null; plant_code: string | null; same_plant: boolean; transfer_days: number | null;
  ship_date: string; arrive_date: string; available: number; full_on_time: boolean; earliest_ship: string | null; earliest_arrive: string | null; suggest: number };
type Sources = { line_id: number; order_no: string; item_code: string; item_name: string; unit: string; due_date: string; warehouse_code: string; remaining: number; short: number; plants: boolean; sources: Source[] };

/**
 * Nguồn hàng khác cho dòng đơn bán thiếu ở kho xuất (288): kho cùng nhà máy (chuyển kho) hoặc kho nhà máy khác (lệnh điều chuyển, tính số ngày vận chuyển);
 * xếp đủ đúng hạn trước. Lập lệnh điều chuyển ngay từ dòng gợi ý, hoặc xuất thẳng từ kho khác: đổi kho xuất / chia dòng đơn bán theo kho (phần chuyển thành dòng mới).
 */
export function AtpSourcesDialog({ lineId, onClose, onDone }: { lineId: number; onClose: () => void; onDone: () => void }) {
  const [d, setD] = useState<Sources | null>(null);
  const [qtyOf, setQtyOf] = useState<Record<number, number | null>>({});
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<Sources>(`/atp/lines/${lineId}/sources`).then((r) => {
      setD(r);
      setQtyOf(Object.fromEntries(r.sources.map((s) => [s.warehouse_id, Math.min(Number(r.short) > 0 ? Number(r.short) : Number(r.remaining), Number(s.available))])));
    }, (e) => setErr(errorText(e)));
  }, [lineId]);
  async function transfer(s: Source) {
    setBusy(true); setErr('');
    try {
      const r = await post<{ id: number; transfer_no: string }>(`/atp/lines/${lineId}/transfer`, { from_warehouse_id: s.warehouse_id, quantity: qtyOf[s.warehouse_id] ?? 0 });
      toast(`Đã lập lệnh điều chuyển ${r.transfer_no}`);
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  /** Đổi kho xuất / chia dòng: các phần chuyển sang xuất thẳng ở kho khác, phần còn lại giữ kho cũ. */
  async function split(parts: { s: Source; q: number }[]) {
    if (!d || parts.length === 0) return;
    const total = parts.reduce((a, p) => a + p.q, 0);
    const whole = total >= Number(d.remaining) && parts.length === 1;
    const ok = await confirmDialog(<div data-testid="split-confirm">
      {whole
        ? <>Đổi kho xuất của dòng {d.item_code} trên đơn {d.order_no} từ <b>{d.warehouse_code}</b> sang <b>{parts[0].s.warehouse_code}</b>?</>
        : <>Chia dòng {d.item_code} trên đơn {d.order_no}: {parts.map((p) => <span key={p.s.warehouse_id}><b>{qty(p.q)}</b> {d.unit} xuất ở <b>{p.s.warehouse_code}</b>; </span>)}
            phần còn lại giữ kho <b>{d.warehouse_code}</b>. Mỗi phần thành một dòng mới cùng đơn giá, chiết khấu, thuế suất.</>}
    </div>, { title: whole ? 'Đổi kho xuất' : 'Chia dòng theo kho', okText: whole ? 'Đổi kho' : 'Chia dòng' });
    if (!ok) return;
    setBusy(true); setErr('');
    try {
      const r = await post<{ lines: { line_no: number; warehouse_code: string | null; quantity: number; added: boolean }[] }>(`/atp/lines/${lineId}/split`,
        { parts: parts.map((p) => ({ warehouse_id: p.s.warehouse_id, quantity: p.q })) });
      toast(whole ? `Đã đổi kho xuất sang ${parts[0].s.warehouse_code}` : `Đã chia dòng: ${r.lines.map((l) => `dòng ${l.line_no} ${l.warehouse_code ?? ''} ${qty(l.quantity)}`).join(', ')}`);
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const suggested = d ? d.sources.filter((s) => Number(s.suggest) > 0) : [];
  return (
    <Dialog title={d ? `Nguồn hàng khác — ${d.order_no} · ${d.item_code} ${d.item_name}` : 'Nguồn hàng khác'} onClose={onClose} width={1000}
      footer={<>{err ? <div className="form-error grow" data-testid="src-err">{err}</div> : <span className="muted small grow">Xuất từ kho khác: dòng đơn đổi kho xuất / tách thành dòng mới ở kho đó. Lệnh điều chuyển lập ở đây xuất hiện ở màn Điều chuyển giữa nhà máy.</span>}
        <button className="btn" onClick={onClose}>Đóng</button></>}>
      {d && <div className="small" style={{ marginBottom: 8 }} data-testid="src-head">
        Kho xuất <b>{d.warehouse_code}</b> · hạn giao {fmtDate(d.due_date)} · còn phải giao {qty(d.remaining)} {d.unit} · thiếu ở kho xuất <b className="text-err">{qty(d.short)}</b>
      </div>}
      {d && suggested.length > 0 && can('voucher.edit') && <div className="small" style={{ marginBottom: 8, display: 'flex', gap: 8, alignItems: 'center' }} data-testid="src-suggest">
        <span>Gợi ý xuất thẳng phần thiếu: {suggested.map((s) => `${s.warehouse_code} ${qty(s.suggest)}`).join(' · ')}</span>
        <button className="btn btn-sm btn-primary" disabled={busy} data-testid="src-split-suggest" onClick={() => void split(suggested.map((s) => ({ s, q: Number(s.suggest) })))}>Chia theo gợi ý</button>
      </div>}
      {d && d.sources.length === 0 && <div className="chart-empty">Không kho nào khác dư hàng. Đặt mua hoặc sản xuất thêm.</div>}
      {d && d.sources.length > 0 && <table className="mini-table" data-testid="src-table">
        <thead><tr><th>Kho</th><th>Nhà máy</th><th className="num">Ngày vận chuyển</th><th>Phải gửi</th><th>Về kho xuất</th><th className="num">Dư ra được</th><th>Đủ hàng sớm nhất</th><th>Đánh giá</th><th style={{ width: 330 }} /></tr></thead>
        <tbody>{d.sources.map((s) => (
          <tr key={s.warehouse_id}>
            <td><b>{s.warehouse_code}</b> {s.warehouse_name}</td>
            <td>{s.plant_code ?? ''}{s.same_plant ? <span className="muted small"> (cùng nhà máy)</span> : null}</td>
            <td className="num">{s.transfer_days ?? <span className="text-err" title="Chưa khai ở mặt hàng theo nhà máy (Nhà máy, thẻ Mặt hàng)">chưa khai</span>}</td>
            <td>{fmtDate(s.ship_date)}</td><td>{fmtDate(s.arrive_date)}</td>
            <td className="num">{qty(s.available)}</td>
            <td>{s.earliest_ship ? `gửi ${fmtDate(s.earliest_ship)}, về ${fmtDate(s.earliest_arrive)}` : <span className="muted">không đủ</span>}</td>
            <td>{s.full_on_time ? <span className="badge badge-ok">Đủ đúng hạn</span> : Number(s.available) > 0 && s.arrive_date <= d.due_date ? <span className="badge badge-warn">Đủ một phần</span> : <span className="badge badge-warn">Trễ hạn</span>}</td>
            <td>{can('voucher.edit') && <span style={{ display: 'inline-flex', gap: 4, alignItems: 'center' }}>
                  <span style={{ width: 80 }}><MoneyInputLite value={qtyOf[s.warehouse_id] ?? null} onChange={(v) => setQtyOf({ ...qtyOf, [s.warehouse_id]: v })} /></span>
                  <button className="btn btn-sm" disabled={busy || !(qtyOf[s.warehouse_id] ?? 0)} data-testid={`src-ship-${s.warehouse_code}`}
                    title="Đổi kho xuất của dòng đơn sang kho này (cả dòng) hoặc tách số này thành dòng mới xuất ở kho này"
                    onClick={() => void split([{ s, q: qtyOf[s.warehouse_id] ?? 0 }])}>Xuất từ kho này</button>
                  {s.same_plant
                    ? <span className="muted small" title={`Hoặc lập phiếu chuyển kho từ ${s.warehouse_code} về kho xuất`}>hoặc chuyển kho</span>
                    : <button className="btn btn-sm" disabled={busy || !(qtyOf[s.warehouse_id] ?? 0)} data-testid={`src-transfer-${s.warehouse_code}`} onClick={() => void transfer(s)}>Lập lệnh điều chuyển</button>}
                </span>}</td>
          </tr>))}</tbody>
      </table>}
      {d && !d.plants && <div className="small muted" style={{ marginTop: 6 }}>Đơn vị chưa bật nhiều nhà máy: các kho đều tính như cùng nhà máy.</div>}
      <div style={{ marginTop: 6 }}><button className="link-btn small" onClick={() => drillTo('inventory/plant-transfers', {})}>Mở màn Điều chuyển giữa nhà máy</button></div>
    </Dialog>
  );
}

function MoneyInputLite({ value, onChange }: { value: number | null; onChange: (v: number | null) => void }) {
  return <input className="inp r" inputMode="decimal" value={value == null ? '' : String(value).replace('.', ',')} onChange={(e) => { const t = e.target.value.replace(/\./g, '').replace(',', '.'); onChange(t === '' ? null : Number(t)); }} />;
}

