import { useEffect, useMemo, useState } from 'react';
import { ClipboardList, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

function useItemGroupOpts() {
  const groups = useCatalog('item-groups');
  return useMemo(() => groups.filter((g) => g.is_active), [groups]);
}

// ================================================================ Gợi ý đặt hàng theo tồn kho

type ReRow = {
  item_id: number; item_code: string; item_name: string; unit: string; group_name: string | null; min_stock: number; max_stock: number;
  on_hand: number; on_order: number; reserved: number; available: number; suggest_qty: number; pending: number;
  supplier_id: number | null; supplier_code: string | null; supplier_name: string | null; unit_price: number | null; last_price: number | null; last_date: string | null;
  /** Lần mua gần nhất theo từng nhà cung cấp (khoá: id NCC; máy chủ có thể trả chuỗi JSON). */
  supplier_prices: Record<string, { price: number; date: string }> | string | null; purchase_price: number | null;
};
type Pick = { on: boolean; qty: number | null; price: number | null; supplier: number | null };

/** Lần mua gần nhất của mặt hàng từ một nhà cung cấp (gợi ý đặt hàng). */
function lastOf(r: { supplier_prices: Record<string, { price: number; date: string }> | string | null }, supplierId: number) {
  const m = typeof r.supplier_prices === 'string' ? JSON.parse(r.supplier_prices) as Record<string, { price: number; date: string }> : r.supplier_prices;
  return m?.[String(supplierId)] ?? null;
}

export function ReorderScreen() {
  const partners = useCatalog('partners');
  const groups = useItemGroupOpts();
  const supplierOpts = useMemo<ComboOption[]>(
    () => partners.filter((p) => p.is_active && p.is_supplier).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    [partners],
  );
  const [groupId, setGroupId] = useState<number | null>(null);
  const [rows, setRows] = useState<ReRow[]>([]);
  const [pick, setPick] = useState<Record<number, Pick>>({});
  const [loading, setLoading] = useState(false);
  const [date, setDate] = useState<string | null>(isoToday());
  const [delivery, setDelivery] = useState<string | null>(null);
  const [desc, setDesc] = useState('');
  const [busy, setBusy] = useState(false);
  const whs = useCatalog('warehouses').filter((w) => w.is_active && !w.is_subcontract);
  const [wh, setWh] = useState<number | null>(null);

  async function load() {
    setLoading(true);
    try {
      const r = await get<ReRow[]>('/purchase/reorder', { groupId });
      setRows(r);
      setPick(Object.fromEntries(r.map((x) => [x.item_id, { on: false, qty: Number(x.suggest_qty), price: x.unit_price === null ? null : Number(x.unit_price), supplier: x.supplier_id }])));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [groupId]);

  const set = (id: number, patch: Partial<Pick>) => setPick((p) => ({ ...p, [id]: { ...p[id], ...patch } }));
  const chosen = rows.filter((r) => pick[r.item_id]?.on && (pick[r.item_id]?.qty ?? 0) > 0);
  const total = chosen.reduce((s, r) => s + (pick[r.item_id].qty ?? 0) * (pick[r.item_id].price ?? 0), 0);
  const nSup = new Set(chosen.map((r) => pick[r.item_id].supplier)).size;
  const allOn = rows.length > 0 && rows.every((r) => pick[r.item_id]?.on);

  async function create() {
    if (!date || chosen.length === 0) return;
    const noSup = chosen.filter((r) => !pick[r.item_id].supplier).map((r) => r.item_code);
    if (noSup.length) return toast(`Chưa chọn nhà cung cấp cho: ${noSup.join(', ')}.`, 'error');
    if (!(await confirmDialog(<>Lập <b>{nSup}</b> đơn mua hàng cho {chosen.length} mặt hàng, giá trị khoảng <b>{fmtMoney(total)}</b> (chưa thuế)?</>, { title: 'Lập đơn mua hàng', okText: 'Lập đơn' }))) return;
    setBusy(true);
    try {
      const r = await post<{ order_no: string; supplier_code: string }[]>('/purchase/reorder/orders', {
        order_date: date, delivery_date: delivery, description: desc.trim() || null, warehouse_id: wh,
        items: chosen.map((x) => ({ item_id: x.item_id, supplier_id: pick[x.item_id].supplier, quantity: pick[x.item_id].qty, unit_price: pick[x.item_id].price })),
      });
      toast(`Đã lập ${r.length} đơn mua: ${r.map((o) => `${o.order_no} (${o.supplier_code})`).join(', ')}.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <select className="inp tb-select" aria-label="Nhóm hàng" value={groupId ?? ''} onChange={(e) => setGroupId(e.target.value ? Number(e.target.value) : null)}>
          <option value="">Mọi nhóm hàng</option>
          {groups.map((g) => <option key={g.id} value={g.id}>{g.code} – {g.name}</option>)}
        </select>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="toolbar-sep" />
        <label className="tb-field">Ngày đặt <DateInput value={date} onChange={setDate} /></label>
        <label className="tb-field">Ngày giao <DateInput value={delivery} onChange={setDelivery} /></label>
        {whs.length > 1 && <label className="tb-field">Kho nhận <select className="inp tb-select" value={wh ?? ''} onChange={(e) => setWh(e.target.value ? Number(e.target.value) : null)}>
          <option value="">Chưa chọn</option>{whs.map((w) => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}</select></label>}
        <label className="tb-field">Diễn giải <input className="inp" style={{ width: 200 }} value={desc} onChange={(e) => setDesc(e.target.value)} placeholder="Đặt hàng bổ sung tồn kho" /></label>
        <button className="btn btn-primary" disabled={busy || chosen.length === 0 || !can('voucher.edit')} onClick={create}>
          <ClipboardList size={14} /> Lập {nSup > 0 ? `${nSup} đơn mua · ${fmtMoney(total)}` : 'đơn mua'}
        </button>
        <button className="btn" onClick={() => drillTo('purchase/orders', {})}>Xem đơn mua hàng</button>
      </div>
      <div className="split-fill">
        <div className="from-inv-wrap">
          <div className="muted small pad">
            {loading ? 'Đang tải…' : `${rows.length} mặt hàng dưới tồn tối thiểu. Khả dụng = tồn kho + đang đặt mua (đơn mua còn lại) − đã nhận đặt bán (đơn bán còn lại); gợi ý đặt bù lên tồn tối đa.`}
          </div>
          <table className="plain-table">
            <thead><tr>
              <th style={{ width: 34 }}><input type="checkbox" aria-label="Chọn tất cả" checked={allOn} onChange={(e) => setPick((p) => Object.fromEntries(Object.entries(p).map(([k, v]) => [k, { ...v, on: e.target.checked }])))} /></th>
              <th>Mã hàng</th><th>Tên hàng</th><th>ĐVT</th><th className="num">Tồn kho</th><th className="num">Đang đặt mua</th><th className="num">Đã nhận đặt bán</th>
              <th className="num">Khả dụng</th><th className="num">Tối thiểu</th><th className="num">Tối đa</th>
              <th style={{ width: 230 }}>Nhà cung cấp</th><th className="num" style={{ width: 110 }}>SL đặt</th><th className="num" style={{ width: 130 }}>Đơn giá</th><th className="num">Thành tiền</th>
            </tr></thead>
            <tbody>
              {rows.map((r) => {
                const p = pick[r.item_id] ?? { on: false, qty: null, price: null, supplier: null };
                return (
                  <tr key={r.item_id} className={Number(r.available) < 0 ? 'row-overdue' : ''}>
                    <td><input type="checkbox" aria-label={`Chọn ${r.item_code}`} checked={p.on} onChange={(e) => set(r.item_id, { on: e.target.checked })} /></td>
                    <td>{r.item_code}</td><td>{r.item_name}{r.group_name ? <span className="muted small"> · {r.group_name}</span> : null}</td><td>{r.unit}</td>
                    <td className="num">{fmtMoney(r.on_hand, 0)}</td><td className="num">{fmtMoney(r.on_order, 0)}</td><td className="num">{fmtMoney(r.reserved, 0)}</td>
                    <td className="num"><b>{fmtMoney(r.available, 0)}</b>{Number(r.pending) > 0 && <div className="acc-hint text-warn" title="Đơn mua nháp, đề nghị mua chưa đặt: chưa tính vào khả dụng, xem trước khi đặt thêm">chờ {fmtMoney(r.pending, 0)}</div>}</td><td className="num">{fmtMoney(r.min_stock, 0)}</td><td className="num">{fmtMoney(r.max_stock, 0)}</td>
                    <td><Combo value={p.supplier ? String(p.supplier) : null} options={supplierOpts} dropdownWidth={380} onChange={(v) => {
                      // Đổi nhà cung cấp: giá theo lần mua gần nhất từ NCC đó, chưa mua lần nào thì giá mua trong danh mục.
                      const lp = v ? lastOf(r, Number(v)) : null;
                      set(r.item_id, { supplier: v ? Number(v) : null, on: true, price: lp ? Number(lp.price) : r.purchase_price ? Number(r.purchase_price) : p.price });
                    }} /></td>
                    <td><MoneyInput value={p.qty} decimals={3} onChange={(v) => set(r.item_id, { qty: v, on: (v ?? 0) > 0 })} /></td>
                    <td>
                      <MoneyInput value={p.price} decimals={2} onChange={(v) => set(r.item_id, { price: v })} />
                      {(() => { const lp = p.supplier ? lastOf(r, p.supplier) : null; return lp && <div className="acc-hint" title="Theo ngày hạch toán">Lần trước {fmtMoney(Number(lp.price))} · {fmtDate(lp.date)}</div>; })()}
                    </td>
                    <td className="num">{fmtMoney((p.qty ?? 0) * (p.price ?? 0))}</td>
                  </tr>
                );
              })}
              {!loading && rows.length === 0 && <tr><td colSpan={14} className="muted center pad">Không có mặt hàng nào dưới tồn tối thiểu (khai báo tồn tối thiểu ở danh mục mặt hàng).</td></tr>}
            </tbody>
            <tfoot><tr><td colSpan={13}><b>Tổng đã chọn ({chosen.length} mặt hàng, {nSup} nhà cung cấp)</b></td><td className="num"><b>{fmtMoney(total)}</b></td></tr></tfoot>
          </table>
          <div className="muted small pad">Mỗi nhà cung cấp một đơn mua hàng (trạng thái Đang thực hiện, thuế suất theo mặt hàng). Giá mặc định là giá mua gần nhất sau chiết khấu, không có thì giá mua trong danh mục.</div>
        </div>
      </div>
    </div>
  );
}

// ================================================================ Phân tích giá mua

type PriceRow = {
  item_id: number; partner_id: number | null; item_code: string; item_name: string; unit: string; group_name: string | null;
  supplier_code: string | null; supplier_name: string | null; purchases: number; quantity: number; value: number;
  avg_price: number; min_price: number; max_price: number; last_price: number | null; last_date: string; best_avg: number; suppliers: number;
};
type PriceParams = Range & { groupId: number | null; multiOnly: boolean };

export function PurchasePriceScreen() {
  const groups = useItemGroupOpts();
  const [params, setParams] = useState<PriceParams>({ ...presetRange('year'), groupId: null, multiOnly: false });
  const { data, loading, ranAt, run } = useReport(() => get<PriceRow[]>('/reports/purchase-prices', { from: params.from, to: params.to, groupId: params.groupId }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const rows = useMemo(() => (data ?? []).filter((r) => !params.multiOnly || Number(r.suppliers) > 1), [data, params.multiOnly]);
  const best = (r: PriceRow) => Number(r.suppliers) > 1 && Number(r.avg_price) === Number(r.best_avg);
  const columns = useMemo<Column<PriceRow>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 180 },
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'supplier_code', title: 'Mã NCC', width: 86 },
    { key: 'supplier_name', title: 'Nhà cung cấp', width: 170 },
    { key: 'purchases', title: 'Số lần mua', type: 'number', width: 86 },
    { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 96 },
    { key: 'value', title: 'Giá trị mua', type: 'money', width: 124, total: true },
    { key: 'avg_price', title: 'Giá bình quân', type: 'money', decimals: 2, width: 116 },
    {
      key: 'vs_best', title: 'So với NCC rẻ nhất', width: 130, align: 'right',
      value: (r) => (Number(r.suppliers) > 1 ? Math.round((Number(r.avg_price) / Number(r.best_avg) - 1) * 1000) / 10 : 0),
      render: (r) => (Number(r.suppliers) < 2 ? <span className="muted">1 NCC</span>
        : best(r) ? <span className="badge badge-ok">Rẻ nhất</span>
          : <span className="text-err">+{fmtMoney((Number(r.avg_price) / Number(r.best_avg) - 1) * 100, 1)}%</span>),
    },
    { key: 'min_price', title: 'Thấp nhất', type: 'money', decimals: 2, width: 106 },
    { key: 'max_price', title: 'Cao nhất', type: 'money', decimals: 2, width: 106 },
    { key: 'last_price', title: 'Giá gần nhất', type: 'money', decimals: 2, width: 110 },
    { key: 'last_date', title: 'Ngày mua gần nhất', type: 'date', width: 110 },
  ], []);
  return (
    <ReportFrame
      screenKey="purchase/prices"
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={
        <>
          <select className="inp tb-select" aria-label="Nhóm hàng" value={params.groupId ?? ''} onChange={(e) => setParams({ ...params, groupId: e.target.value ? Number(e.target.value) : null })}>
            <option value="">Mọi nhóm hàng</option>
            {groups.map((g) => <option key={g.id} value={g.id}>{g.code} – {g.name}</option>)}
          </select>
          <label className="tb-field"><input type="checkbox" checked={params.multiOnly} onChange={(e) => setParams({ ...params, multiOnly: e.target.checked })} /> Chỉ hàng mua từ nhiều NCC</label>
        </>
      }
    >
      <div className="report-head">
        <h2>PHÂN TÍCH GIÁ MUA THEO NHÀ CUNG CẤP</h2>
        <div className="muted">Hoá đơn mua đã ghi sổ từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · giá VND sau chiết khấu, trước thuế</div>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => `${r.item_id}-${r.partner_id ?? 0}`} totalsOnTop loading={loading}
        storageKey="purchase/prices" exportName={`Phan tich gia mua ${params.from}_${params.to}`} emptyText="Không có hoá đơn mua trong khoảng đã chọn" />
    </ReportFrame>
  );
}
