import { useEffect, useMemo, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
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
