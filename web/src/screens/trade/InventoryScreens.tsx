import { useEffect, useMemo, useState } from 'react';
import { SerialPickDialog } from './SerialPickDialog';
import { Calculator, Plus, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { invalidate, useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoMonthEnd, isoMonthStart } from '../../lib/format';
import { can, currentCompany } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';
import { TRADE_TYPES, openTradeVoucher, type TradeType } from './tradeTypes';

const qty = (v: unknown) => {
  const n = Number(v ?? 0);
  return fmtMoney(n, Number.isInteger(n) ? 0 : 3);
};

function useWarehouseOpts() {
  const warehouses = useCatalog('warehouses');
  return useMemo<ComboOption[]>(() => warehouses.map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
}

// ================================================================ Nhập – xuất – tồn

type SummaryRow = {
  item_id: number; item_code: string; item_name: string; unit: string; group_name: string | null; min_stock: number;
  open_qty: number; open_value: number; in_qty: number; in_value: number; out_qty: number; out_value: number; close_qty: number; close_value: number;
};
type SummaryParams = Range & { warehouseId: string | null; groupId: string | null; hideZero: boolean };

export function StockSummaryScreen() {
  const [params, setParams] = useState<SummaryParams>({ ...presetRange('year'), warehouseId: null, groupId: null, hideZero: true });
  const whOpts = useWarehouseOpts();
  const groups = useCatalog('item-groups');
  const groupOpts = useMemo<ComboOption[]>(() => groups.map((g) => ({ value: String(g.id), code: g.code, label: g.name })), [groups]);
  const { data, loading, ranAt, run } = useReport(() =>
    get<SummaryRow[]>('/inventory/stock-summary', { from: params.from, to: params.to, warehouseId: params.warehouseId, groupId: params.groupId }),
  );
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const rows = useMemo(
    () => (data ?? []).filter((r) => !params.hideZero || [r.open_qty, r.in_qty, r.out_qty, r.close_qty, r.close_value].some((v) => Number(v) !== 0)),
    [data, params.hideZero],
  );
  const columns = useMemo<Column<SummaryRow>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 96, render: (r) => <span className="link">{r.item_code}</span> },
    { key: 'item_name', title: 'Tên hàng', width: 240 },
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'group_name', title: 'Nhóm', width: 130 },
    { key: 'open_qty', title: 'Tồn đầu SL', type: 'number', decimals: 3, width: 92, total: true },
    { key: 'open_value', title: 'Tồn đầu giá trị', type: 'money', width: 124, total: true },
    { key: 'in_qty', title: 'Nhập SL', type: 'number', decimals: 3, width: 86, total: true },
    { key: 'in_value', title: 'Nhập giá trị', type: 'money', width: 120, total: true },
    { key: 'out_qty', title: 'Xuất SL', type: 'number', decimals: 3, width: 86, total: true },
    { key: 'out_value', title: 'Xuất giá trị', type: 'money', width: 120, total: true },
    {
      key: 'close_qty', title: 'Tồn cuối SL', type: 'number', decimals: 3, width: 96, total: true,
      cellClass: (r) => (Number(r.close_qty) < Number(r.min_stock) && Number(r.min_stock) > 0 ? 'text-err' : undefined),
    },
    { key: 'close_value', title: 'Tồn cuối giá trị', type: 'money', width: 126, total: true },
  ], []);

  return (
    <ReportFrame
      screenKey="inventory/stock-summary"
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={
        <>
          <label className="tb-field">Kho <span className="w-160"><Combo value={params.warehouseId} options={whOpts} onChange={(v) => setParams({ ...params, warehouseId: v })} allowClear placeholder="Tất cả kho" /></span></label>
          <label className="tb-field">Nhóm <span className="w-160"><Combo value={params.groupId} options={groupOpts} onChange={(v) => setParams({ ...params, groupId: v })} allowClear placeholder="Tất cả" /></span></label>
          <label className="tb-field"><input type="checkbox" checked={params.hideZero} onChange={(e) => setParams({ ...params, hideZero: e.target.checked })} /> Ẩn hàng không phát sinh</label>
        </>
      }
    >
      <div className="report-head">
        <h2>TỔNG HỢP NHẬP – XUẤT – TỒN</h2>
        <div className="muted">
          Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)}
          {params.warehouseId && ` · kho ${whOpts.find((o) => o.value === params.warehouseId)?.code}`} · chỉ gồm chứng từ đã ghi sổ · số tồn dưới mức tối thiểu tô đỏ
        </div>
      </div>
      <DataGrid
        rows={rows}
        columns={columns}
        rowKey={(r) => r.item_id}
        totalsOnTop
        loading={loading}
        onOpen={(r) => drillTo('inventory/item-ledger', { itemId: r.item_id, from: params.from, to: params.to, warehouseId: params.warehouseId })}
        storageKey="stock-summary"
        exportName={`Nhap xuat ton ${params.from}_${params.to}`}
      />
    </ReportFrame>
  );
}

// ================================================================ Tổng hợp chi tiết theo TK kho (S11-DN)

type AccItem = {
  item_id: number; code: string; name: string; unit: string; open_qty: number; open_value: number; in_qty: number; in_value: number;
  out_qty: number; out_value: number; close_qty: number; close_value: number;
};
type AccGroup = {
  account: string; name: string | null; items: AccItem[]; open_value: number; in_value: number; out_value: number; close_value: number;
  gl_open: number; gl_debit: number; gl_credit: number; gl_close: number; diff_open: number; diff_close: number;
};
type AccRow = Partial<AccItem> & { key: string; account: string; head?: boolean; open_value: number; in_value: number; out_value: number; close_value: number };

/**
 * Bảng tổng hợp chi tiết vật liệu, dụng cụ, sản phẩm, hàng hoá (S11-DN): tồn đầu / nhập / xuất / tồn cuối theo từng TK kho và mặt hàng,
 * đối chiếu tổng mỗi TK với sổ cái — lệch tô đỏ (thường do bút toán tay vào TK kho, hoặc mặt hàng khai sai TK kho).
 */
export function StockByAccountScreen() {
  const [params, setParams] = useState<Range & { account: string }>({ ...presetRange('month'), account: '' });
  const { data, loading, ranAt, run } = useReport(() =>
    get<{ accounts: AccGroup[] }>('/inventory/stock-by-account', { from: params.from, to: params.to, account: params.account || null }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const groups = data?.accounts ?? [];
  const rows = useMemo<AccRow[]>(() => groups.flatMap((g) => [
    { key: `a:${g.account}`, account: g.account, head: true, name: `TK ${g.account}${g.name ? ` – ${g.name}` : ''}`,
      open_value: g.open_value, in_value: g.in_value, out_value: g.out_value, close_value: g.close_value },
    ...g.items.map((i) => ({ ...i, key: `i:${g.account}:${i.item_id}`, account: g.account })),
  ]), [groups]);
  const bold = (r: AccRow) => (r.head ? 'b' : undefined);
  const columns = useMemo<Column<AccRow>[]>(() => [
    { key: 'code', title: 'Mã hàng', width: 96, render: (r) => (r.head ? '' : <span className="link">{r.code}</span>) },
    { key: 'name', title: 'Tên, quy cách vật tư, hàng hoá', width: 250, cellClass: bold },
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'open_qty', title: 'Tồn đầu SL', type: 'number', decimals: 3, width: 90 },
    { key: 'open_value', title: 'Tồn đầu kỳ', type: 'money', width: 124, cellClass: bold },
    { key: 'in_qty', title: 'Nhập SL', type: 'number', decimals: 3, width: 84 },
    { key: 'in_value', title: 'Nhập trong kỳ', type: 'money', width: 124, cellClass: bold },
    { key: 'out_qty', title: 'Xuất SL', type: 'number', decimals: 3, width: 84 },
    { key: 'out_value', title: 'Xuất trong kỳ', type: 'money', width: 124, cellClass: bold },
    { key: 'close_qty', title: 'Tồn cuối SL', type: 'number', decimals: 3, width: 92 },
    { key: 'close_value', title: 'Tồn cuối kỳ', type: 'money', width: 124, cellClass: bold },
  ], []);
  const off = groups.filter((g) => g.diff_open !== 0 || g.diff_close !== 0);
  const sum = (k: 'open_value' | 'in_value' | 'out_value' | 'close_value') => groups.reduce((s, g) => s + g[k], 0);
  return (
    <ReportFrame screenKey="inventory/stock-by-account" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<label className="tb-field">TK kho <input className="inp w-80" value={params.account} placeholder="Tất cả"
        onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>}>
      <div className="report-head">
        <h2>BẢNG TỔNG HỢP CHI TIẾT VẬT LIỆU, DỤNG CỤ, SẢN PHẨM, HÀNG HOÁ</h2>
        <div className="muted">Mẫu S11-DN · từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · theo TK kho của mặt hàng · bấm đúp mặt hàng để xem thẻ kho</div>
      </div>
      {groups.length > 0 && (
        <div className={`check-strip ${off.length ? 'err' : 'ok'} stock-recon`}>
          <b>{off.length ? `Lệch sổ cái ở ${off.length} TK:` : 'Khớp sổ cái:'}</b>
          {groups.map((g) => (
            <span key={g.account} className={g.diff_open || g.diff_close ? 'text-err' : 'text-ok'}
              title={`Sổ cái: đầu kỳ ${fmtMoney(g.gl_open)}, Nợ ${fmtMoney(g.gl_debit)}, Có ${fmtMoney(g.gl_credit)}, cuối kỳ ${fmtMoney(g.gl_close)}`}>
              TK {g.account}: chi tiết {fmtMoney(g.close_value)} / sổ cái {fmtMoney(g.gl_close)}
              {(g.diff_open !== 0 || g.diff_close !== 0) && <> — lệch đầu kỳ {fmtMoney(g.diff_open)}, cuối kỳ <b>{fmtMoney(g.diff_close)}</b></>}
            </span>
          ))}
        </div>
      )}
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key} loading={loading} totalsOnTop
        externalTotals={{ open_value: sum('open_value'), in_value: sum('in_value'), out_value: sum('out_value'), close_value: sum('close_value') }}
        rowClass={(r) => (r.head ? 'row-group' : undefined)}
        onOpen={(r) => !r.head && r.item_id && drillTo('inventory/item-ledger', { itemId: r.item_id, from: params.from, to: params.to, warehouseId: null })}
        storageKey="stock-by-account" exportName={`Tong hop chi tiet vat tu ${params.from}_${params.to}`} emptyText="Không có vật tư, hàng hoá phát sinh" />
    </ReportFrame>
  );
}

// ================================================================ Thẻ kho

type LedgerRow = {
  voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string | null; warehouse_code: string; partner_name: string | null;
  description: string | null; qty_in: number; value_in: number; qty_out: number; value_out: number; balance_qty: number; balance_value: number;
};
type LedgerData = { item: { code: string; name: string; unit: string }; opening_qty: number; opening_value: number; rows: LedgerRow[] };
type LedgerParams = Range & { itemId: string | null; warehouseId: string | null };

export function ItemLedgerScreen() {
  const [params, setParams] = useState<LedgerParams>(() => {
    const d = takeDrill<{ itemId: number; from: string; to: string; warehouseId: string | null }>('inventory/item-ledger');
    return d ? { from: d.from, to: d.to, itemId: String(d.itemId), warehouseId: d.warehouseId } : { ...presetRange('year'), itemId: null, warehouseId: null };
  });
  const items = useCatalog('items');
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const whOpts = useWarehouseOpts();
  const { data, loading, ranAt, run } = useReport(() =>
    params.itemId ? get<LedgerData>('/inventory/item-ledger', { itemId: params.itemId, from: params.from, to: params.to, warehouseId: params.warehouseId }) : Promise.resolve(null),
  );
  useEffect(() => {
    if (params.itemId) run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const rows = useMemo<(LedgerRow & { key: string })[]>(() => {
    if (!data) return [];
    const open = {
      key: 'open', voucher_id: 0, voucher_type: '', voucher_no: '', posting_date: null, warehouse_code: '', partner_name: null, description: 'Tồn đầu kỳ',
      qty_in: 0, value_in: 0, qty_out: 0, value_out: 0, balance_qty: data.opening_qty, balance_value: data.opening_value,
    };
    return [open, ...data.rows.map((r, i) => ({ ...r, key: String(i) }))];
  }, [data]);

  const columns = useMemo<Column<LedgerRow & { key: string }>[]>(() => [
    { key: 'posting_date', title: 'Ngày', type: 'date', width: 92 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 116, render: (r) => (r.voucher_id ? <span className="link">{r.voucher_no}</span> : '') },
    { key: 'warehouse_code', title: 'Kho', width: 64 },
    { key: 'partner_name', title: 'Đối tượng', width: 200 },
    { key: 'description', title: 'Diễn giải', width: 220, cellClass: (r) => (r.voucher_id ? undefined : 'b') },
    {
      key: 'unit_price', title: 'Đơn giá', type: 'money', width: 104,
      value: (r) => { const q = Number(r.qty_in) || Number(r.qty_out); return q ? Math.round((Number(r.value_in) || Number(r.value_out)) / q) : null; },
    },
    { key: 'qty_in', title: 'Nhập SL', type: 'number', decimals: 3, width: 84, total: true },
    { key: 'value_in', title: 'Nhập giá trị', type: 'money', width: 118, total: true },
    { key: 'qty_out', title: 'Xuất SL', type: 'number', decimals: 3, width: 84, total: true },
    { key: 'value_out', title: 'Xuất giá trị', type: 'money', width: 118, total: true },
    { key: 'balance_qty', title: 'Tồn SL', type: 'number', decimals: 3, width: 88 },
    { key: 'balance_value', title: 'Tồn giá trị', type: 'money', width: 124 },
  ], []);

  const last = rows[rows.length - 1];
  return (
    <ReportFrame
      screenKey="inventory/item-ledger"
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={
        <>
          <label className="tb-field">Mặt hàng <span className="w-220"><Combo value={params.itemId} options={itemOpts} onChange={(v) => setParams({ ...params, itemId: v })} showValue dropdownWidth={420} placeholder="Chọn hàng…" /></span></label>
          <label className="tb-field">Kho <span className="w-160"><Combo value={params.warehouseId} options={whOpts} onChange={(v) => setParams({ ...params, warehouseId: v })} allowClear placeholder="Tất cả kho" /></span></label>
        </>
      }
    >
      <div className="report-head">
        <h2>THẺ KHO (SỔ CHI TIẾT VẬT TƯ, HÀNG HOÁ)</h2>
        <div className="muted">
          {data ? `${data.item.code} – ${data.item.name} (${data.item.unit}) · ` : 'Chọn mặt hàng rồi bấm Xem · '}
          Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)}
          {last && data && ` · tồn cuối ${qty(last.balance_qty)} ${data.item.unit}, giá trị ${fmtMoney(last.balance_value)}`}
        </div>
      </div>
      <DataGrid
        rows={rows}
        columns={columns}
        rowKey={(r) => r.key}
        externalTotals={{ qty_in: data?.rows.reduce((s, r) => s + Number(r.qty_in), 0) ?? 0, value_in: data?.rows.reduce((s, r) => s + Number(r.value_in), 0) ?? 0, qty_out: data?.rows.reduce((s, r) => s + Number(r.qty_out), 0) ?? 0, value_out: data?.rows.reduce((s, r) => s + Number(r.value_out), 0) ?? 0 }}
        totalsOnTop
        loading={loading}
        onOpen={(r) => r.voucher_id && openTradeVoucher(r.voucher_type, r.voucher_id)}
        storageKey="item-ledger"
        exportName={`The kho ${data?.item.code ?? ''}`}
        emptyText="Chọn mặt hàng rồi bấm Xem"
      />
    </ReportFrame>
  );
}

// ================================================================ Bảng kê hàng bán / mua

type RegLine = {
  voucher_id: number; voucher_type: TradeType; voucher_no: string; voucher_date: string; invoice_series: string | null; invoice_no: string | null;
  partner_id: number | null; partner_code: string | null; partner_name: string | null; partner_tax_code: string | null; line_no: number;
  item_id: number; item_code: string; item_name: string; unit: string; group_name: string | null; warehouse_code: string | null;
  quantity: number; unit_price: number; amount: number; discount_amount: number; net_amount: number; vat_rate: number | null; vat_amount: number;
  total_amount: number; cost_amount: number; gross_profit: number | null;
  /** Chứng từ ngoại tệ: đơn giá, tiền sau chiết khấu theo nguyên tệ (các cột khác là VND). */
  currency: string; exchange_rate: number; unit_price_fc: number | null; net_fc: number | null;
  /** Hàng nhập khẩu: thuế GTGT nộp hải quan (không nằm trong Tổng thanh toán cho người bán). */
  import_vat: number;
  salesperson_id: number | null; salesperson_code: string | null; salesperson_name: string | null;
  order_id: number | null; order_no: string | null; order_date: string | null;
};
type RegMode = 'detail' | 'item' | 'partner' | 'group' | 'salesperson' | 'month' | 'order';
type RegParams = Range & { mode: RegMode; includeReturns: boolean };
type AggRow = RegLine & { key: string };

/** mode: cách xem mở sẵn (báo cáo lãi lỗ theo đơn hàng = 'order'). */
export function TradeRegisterScreen({ side, mode = 'detail', screen }: { side: 'sale' | 'purchase'; mode?: RegMode; screen?: string }) {
  const sale = side === 'sale';
  const screenKey = screen ?? (sale ? 'sales/register' : 'purchase/register');
  // Mở từ biểu đồ (thẻ doanh số / lãi gộp): lấy đúng kỳ đang xem ở biểu đồ.
  const [params, setParams] = useState<RegParams>(() => {
    const d = takeDrill<{ from?: string; to?: string }>(screenKey);
    const base = presetRange(mode === 'order' ? 'year' : 'month');
    return { ...base, ...(d?.from && d?.to ? { from: d.from, to: d.to } : {}), mode, includeReturns: true };
  });
  const types = sale ? (params.includeReturns ? 'HD,TL' : 'HD') : params.includeReturns ? 'MH,TM' : 'MH';
  const { data, loading, ranAt, run } = useReport(() => get<RegLine[]>('/trade-vouchers/lines', { type: types, from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Hàng trả lại mang dấu âm để cộng ra doanh số/mua thuần.
  const signed = useMemo<AggRow[]>(() => (data ?? []).map((r) => {
    const k = r.voucher_type === 'TL' || r.voucher_type === 'TM' ? -1 : 1;
    const n = (v: number | null) => (v === null ? null : Number(v) * k);
    return {
      ...r, key: `${r.voucher_id}-${r.line_no}`, quantity: n(r.quantity)!, amount: n(r.amount)!, discount_amount: n(r.discount_amount)!,
      net_amount: n(r.net_amount)!, vat_amount: n(r.vat_amount)!, import_vat: n(r.import_vat ?? 0)!, total_amount: n(r.total_amount)!, cost_amount: n(r.cost_amount)!, gross_profit: n(r.gross_profit), net_fc: n(r.net_fc),
    };
  }), [data]);

  const rows = useMemo<AggRow[]>(() => {
    if (params.mode === 'detail') return signed;
    const map = new Map<string, AggRow>();
    for (const r of signed) {
      const k = params.mode === 'item' ? `i${r.item_id}` : params.mode === 'partner' ? `p${r.partner_id ?? 0}`
        : params.mode === 'group' ? `g${r.group_name ?? ''}` : params.mode === 'salesperson' ? `s${r.salesperson_id ?? 0}`
        : params.mode === 'order' ? `o${r.order_id ?? 0}` : `m${r.voucher_date.slice(0, 7)}`;
      const a = map.get(k);
      if (!a) {
        map.set(k, { ...r, key: k });
        continue;
      }
      a.quantity += r.quantity; a.amount += r.amount; a.discount_amount += r.discount_amount; a.net_amount += r.net_amount;
      a.vat_amount += r.vat_amount; a.import_vat += r.import_vat; a.total_amount += r.total_amount; a.cost_amount += r.cost_amount;
      a.gross_profit = (a.gross_profit ?? 0) + (r.gross_profit ?? 0);
    }
    const out = [...map.values()];
    return params.mode === 'month' ? out.sort((x, y) => x.key.localeCompare(y.key)) : out.sort((x, y) => y.net_amount - x.net_amount);
  }, [signed, params.mode]);

  const hasFc = signed.some((r) => r.currency !== 'VND');
  const columns = useMemo<Column<AggRow>[]>(() => {
    const cols: Column<AggRow>[] = [];
    if (params.mode === 'detail') {
      cols.push(
        { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 },
        { key: 'voucher_no', title: 'Số CT', width: 112, render: (r) => <span className="link">{r.voucher_no}</span> },
        { key: 'invoice_no', title: 'Số HĐ', width: 84 },
      );
    }
    if (params.mode === 'group') cols.push({ key: 'group_name', title: 'Nhóm hàng', width: 240, value: (r) => r.group_name ?? '(Chưa phân nhóm)' });
    if (params.mode === 'salesperson') {
      cols.push(
        { key: 'salesperson_code', title: 'Mã NV', width: 90 },
        { key: 'salesperson_name', title: 'NV bán hàng', width: 220, value: (r) => r.salesperson_name ?? '(Chưa gán nhân viên)' },
      );
    }
    if (params.mode === 'month') cols.push({ key: 'month', title: 'Tháng', width: 90, value: (r) => `${r.voucher_date.slice(5, 7)}/${r.voucher_date.slice(0, 4)}` });
    if (params.mode === 'order') {
      cols.push(
        { key: 'order_no', title: 'Đơn đặt hàng', width: 130, value: (r) => r.order_no ?? '(Bán không theo đơn)' },
        { key: 'order_date', title: 'Ngày đơn', type: 'date', width: 90 },
        { key: 'partner_name', title: 'Khách hàng', width: 220 },
      );
    }
    if (params.mode === 'detail' && sale) cols.push({ key: 'salesperson_name', title: 'NV bán hàng', width: 150 });
    if (params.mode === 'detail' || params.mode === 'partner') {
      cols.push(
        { key: 'partner_code', title: sale ? 'Mã khách' : 'Mã NCC', width: 90 },
        { key: 'partner_name', title: sale ? 'Khách hàng' : 'Nhà cung cấp', width: 220 },
      );
      if (params.mode === 'partner') cols.push({ key: 'partner_tax_code', title: 'Mã số thuế', width: 110 });
    }
    if (params.mode === 'detail' || params.mode === 'item') {
      cols.push(
        { key: 'item_code', title: 'Mã hàng', width: 90 },
        { key: 'item_name', title: 'Tên hàng', width: 220 },
        { key: 'unit', title: 'ĐVT', width: 56 },
        { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 88, total: true },
      );
      if (params.mode === 'detail' && hasFc) {
        cols.push(
          { key: 'currency', title: 'Loại tiền', width: 70, value: (r) => (r.currency === 'VND' ? '' : r.currency) },
          { key: 'exchange_rate', title: 'Tỷ giá', type: 'money', decimals: 2, width: 90, value: (r) => (r.currency === 'VND' ? null : Number(r.exchange_rate)) },
          { key: 'unit_price_fc', title: 'Đơn giá ngoại tệ', type: 'money', decimals: 2, width: 110 },
          { key: 'net_fc', title: 'Thành tiền ngoại tệ', type: 'money', decimals: 2, width: 124 },
        );
      }
      if (params.mode === 'detail') cols.push({ key: 'unit_price', title: 'Đơn giá', type: 'money', decimals: 2, width: 108 });
    }
    cols.push(
      { key: 'amount', title: 'Tiền hàng', type: 'money', width: 120, total: true },
      { key: 'discount_amount', title: 'Chiết khấu', type: 'money', width: 104, total: true },
      { key: 'net_amount', title: sale ? 'Doanh số' : 'Giá trị mua', type: 'money', width: 124, total: true },
      { key: 'vat_amount', title: 'Thuế GTGT', type: 'money', width: 110, total: true },
      ...(sale ? [] : [{ key: 'import_vat', title: 'Thuế GTGT hàng NK', type: 'money', width: 120, total: true }] as Column<AggRow>[]),
      { key: 'total_amount', title: 'Tổng thanh toán', type: 'money', width: 128, total: true },
    );
    if (sale) {
      cols.push(
        { key: 'cost_amount', title: 'Giá vốn', type: 'money', width: 120, total: true },
        { key: 'gross_profit', title: 'Lãi gộp', type: 'money', width: 120, total: true },
        {
          key: 'margin', title: '% lãi', width: 64, align: 'right',
          value: (r) => (r.net_amount ? Math.round(((r.gross_profit ?? 0) / r.net_amount) * 1000) / 10 : 0),
          render: (r) => (r.net_amount ? `${fmtMoney(((r.gross_profit ?? 0) / r.net_amount) * 100, 1)}%` : ''),
        },
      );
    }
    return cols;
  }, [params.mode, sale, hasFc]);

  return (
    <ReportFrame
      screenKey={screenKey}
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={
        <>
          <select className="inp tb-select" value={params.mode} onChange={(e) => setParams({ ...params, mode: e.target.value as RegParams['mode'] })} aria-label="Cách xem">
            <option value="detail">Chi tiết từng dòng</option>
            <option value="item">Tổng hợp theo mặt hàng</option>
            <option value="partner">{sale ? 'Tổng hợp theo khách hàng' : 'Tổng hợp theo nhà cung cấp'}</option>
            <option value="group">Tổng hợp theo nhóm hàng</option>
            {sale && <option value="salesperson">Doanh số theo nhân viên bán hàng</option>}
            {sale && <option value="order">Lãi lỗ theo đơn đặt hàng</option>}
            <option value="month">Tổng hợp theo tháng</option>
          </select>
          <label className="tb-field"><input type="checkbox" checked={params.includeReturns} onChange={(e) => setParams({ ...params, includeReturns: e.target.checked })} /> Trừ hàng trả lại</label>
        </>
      }
    >
      <div className="report-head">
        <h2>{sale ? 'SỔ CHI TIẾT BÁN HÀNG' : 'BẢNG KÊ HÀNG HOÁ MUA VÀO'}</h2>
        <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · chứng từ đã ghi sổ{params.includeReturns ? ' · hàng trả lại ghi âm' : ''}</div>
      </div>
      <DataGrid
        rows={rows}
        columns={columns}
        rowKey={(r) => r.key}
        totalsOnTop
        loading={loading}
        onOpen={(r) => params.mode === 'detail' && openTradeVoucher(r.voucher_type, r.voucher_id)}
        storageKey={screenKey + '.' + params.mode}
        exportName={`${sale ? 'So chi tiet ban hang' : 'Bang ke mua vao'} ${params.from}_${params.to}`}
      />
    </ReportFrame>
  );
}

// ================================================================ Tồn kho đầu kỳ

type OpeningRow = {
  id: number; item_id: number; item_code: string; item_name: string; unit: string; warehouse_id: number; warehouse_code: string;
  warehouse_name: string; lot_no: string | null; lot_date: string | null; quantity: number; value: number; unit_cost: number; account: string;
  expiry_date: string | null; track_expiry: boolean;
  /** Mặt hàng theo dõi serial; số serial đã khai (144). */
  track_serial?: boolean; serial_count?: number;
};
type OpeningCheck = { account: string; account_name: string | null; stock_value: number; gl_value: number };

export function OpeningStockScreen() {
  const [data, setData] = useState<{ rows: OpeningRow[]; check: OpeningCheck[] } | null>(null);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<OpeningRow | null>(null);
  const [editing, setEditing] = useState<OpeningRow | 'new' | null>(null);
  const [serialsOf, setSerialsOf] = useState<{ row: OpeningRow; serials: string[] } | null>(null);
  const canEdit = can('cat.edit');
  const company = currentCompany();

  /** Serial của tồn đầu kỳ (mặt hàng theo dõi serial). */
  async function openSerials(r: OpeningRow) {
    try {
      setSerialsOf({ row: r, serials: await get<string[]>(`/item-openings/${r.id}/serials`) });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function saveSerials(r: OpeningRow, serials: string[]) {
    try {
      await put(`/item-openings/${r.id}/serials`, { serials });
      toast(`Đã lưu ${serials.length} serial.`);
      setSerialsOf(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const load = async () => {
    setLoading(true);
    try {
      setData(await get('/item-openings'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
  }, []);

  async function remove(r: OpeningRow) {
    if (!(await confirmDialog(<>Xoá tồn đầu kỳ <b>{r.item_code}</b> tại kho {r.warehouse_code}{r.lot_no ? <>, lô <b>{r.lot_no}</b></> : null}?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/item-openings/${r.id}`);
      toast('Đã xoá.');
      setSel(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<OpeningRow>[]>(() => [
    { key: 'warehouse_code', title: 'Kho', width: 80 },
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 280 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'lot_no', title: 'Số lô', width: 100 },
    { key: 'lot_date', title: 'Ngày nhập lô', type: 'date', width: 100 },
    { key: 'expiry_date', title: 'Hạn dùng', type: 'date', width: 95 },
    { key: 'account', title: 'TK kho', width: 70, align: 'center' },
    { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 100, total: true },
    { key: 'unit_cost', title: 'Đơn giá', type: 'money', decimals: 2, width: 120 },
    { key: 'value', title: 'Giá trị', type: 'money', width: 140, total: true },
    {
      key: 'serial_count', title: 'Serial', width: 90, align: 'center',
      value: (r) => (r.track_serial ? `${r.serial_count ?? 0}/${Number(r.quantity)}` : ''),
      render: (r) => (r.track_serial ? <span className={(r.serial_count ?? 0) === Number(r.quantity) ? '' : 'text-err'}>{r.serial_count ?? 0}/{Number(r.quantity)}</span> : ''),
    },
  ], []);
  const mismatch = (data?.check ?? []).filter((c) => Number(c.stock_value) !== Number(c.gl_value));

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')}><Plus size={15} /> Thêm</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditing(sel)}>Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="btn" disabled={!sel || !canEdit || !sel.track_serial} onClick={() => sel && openSerials(sel)}
          title="Mặt hàng theo dõi serial: khai số serial của hàng tồn đầu kỳ">Serial</button>
        <span className="toolbar-sep" />
        <span className="muted small">Tồn kho tại ngày bắt đầu sử dụng {fmtDate(company?.start_date)}.</span>
      </div>
      {data && data.check.length > 0 && (
        <div className={'check-strip' + (mismatch.length ? ' warn' : ' ok')}>
          <b>{mismatch.length ? 'Chưa khớp với số dư đầu kỳ trên sổ:' : 'Đã khớp số dư đầu kỳ trên sổ:'}</b>
          {data.check.map((c) => (
            <span key={c.account}>
              TK {c.account}: kho {fmtMoney(c.stock_value)} / sổ {fmtMoney(c.gl_value)}
              {Number(c.stock_value) !== Number(c.gl_value) && <> (lệch <b>{fmtMoney(Number(c.stock_value) - Number(c.gl_value))}</b>)</>}
            </span>
          ))}
        </div>
      )}
      <div className="split-fill">
        <DataGrid
          rows={data?.rows ?? []}
          columns={columns}
          rowKey={(r) => r.id}
          selectedKey={sel?.id}
          onSelect={setSel}
          onOpen={(r) => canEdit && setEditing(r)}
          loading={loading}
          storageKey="item-openings"
          exportName="Ton kho dau ky"
          emptyText="Chưa nhập tồn kho đầu kỳ"
        />
      </div>
      {serialsOf && (
        <SerialPickDialog itemId={serialsOf.row.item_id} itemLabel={`${serialsOf.row.item_code} – ${serialsOf.row.item_name} (tồn đầu kỳ, kho ${serialsOf.row.warehouse_code})`}
          mode="in" warehouseId={serialsOf.row.warehouse_id} date={null} voucherId={null} partnerId={null} quantity={Number(serialsOf.row.quantity)}
          value={serialsOf.serials} onClose={() => setSerialsOf(null)} onOk={(s) => saveSerials(serialsOf.row, s)} />
      )}
      {editing && <OpeningForm row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); load(); }} />}
    </div>
  );
}

function OpeningForm({ row, onClose, onSaved }: { row: OpeningRow | null; onClose: () => void; onSaved: () => void }) {
  const items = useCatalog('items');
  const whOpts = useWarehouseOpts();
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const [v, setV] = useState({
    item_id: row?.item_id ?? null as number | null, warehouse_id: row?.warehouse_id ?? (whOpts[0] ? Number(whOpts[0].value) : null) as number | null,
    quantity: row ? Number(row.quantity) : null as number | null, value: row ? Number(row.value) : null as number | null,
    lot_no: row?.lot_no ?? '', lot_date: row?.lot_date ? String(row.lot_date).slice(0, 10) : null as string | null,
    expiry_date: row?.expiry_date ? String(row.expiry_date).slice(0, 10) : null as string | null,
  });
  const tracks = !!items.find((i) => i.id === v.item_id)?.track_expiry;
  const lotItem = !!items.find((i) => i.id === v.item_id)?.track_lot;
  const [err, setErr] = useState('');
  async function save() {
    if (!v.item_id || !v.warehouse_id) return setErr('Chưa chọn mặt hàng và kho.');
    try {
      const lotNo = v.lot_no.trim();
      await post('/item-openings', {
        item_id: v.item_id, warehouse_id: v.warehouse_id, quantity: v.quantity ?? 0, value: v.value ?? 0,
        lot_no: lotNo || null, lot_date: lotNo ? v.lot_date : null, expiry_date: v.expiry_date, create_only: !row,
      });
      toast('Đã lưu.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  const price = v.quantity ? (v.value ?? 0) / v.quantity : 0;
  return (
    <Dialog
      title={row ? 'Sửa tồn kho đầu kỳ' : 'Thêm tồn kho đầu kỳ'}
      onClose={onClose}
      width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}
    >
      <div className="form-grid">
        <label className="fld span2"><span>Mặt hàng</span><Combo value={v.item_id ? String(v.item_id) : null} options={itemOpts} disabled={!!row} onChange={(x) => setV({ ...v, item_id: x ? Number(x) : null })} dropdownWidth={420} autoFocus={!row} /></label>
        <label className="fld"><span>Kho</span><Combo value={v.warehouse_id ? String(v.warehouse_id) : null} options={whOpts} disabled={!!row} onChange={(x) => setV({ ...v, warehouse_id: x ? Number(x) : null })} /></label>
        <label className="fld"><span>Số lô</span><input className="inp" value={v.lot_no} maxLength={60} disabled={!!row} placeholder={lotItem ? 'trống = tự sinh số lô' : 'trống = không theo lô'} onChange={(e) => setV({ ...v, lot_no: e.target.value })} /></label>
        <label className="fld"><span>Ngày nhập lô</span><DateInput value={v.lot_date} disabled={!v.lot_no.trim()} onChange={(x) => setV({ ...v, lot_date: x })} /></label>
        <label className="fld"><span>Hạn dùng{tracks ? ' (bắt buộc)' : ''}</span><DateInput value={v.expiry_date} onChange={(x) => setV({ ...v, expiry_date: x })} /></label>
        <label className="fld"><span>Số lượng</span><MoneyInput value={v.quantity} decimals={3} onChange={(x) => setV({ ...v, quantity: x })} /></label>
        <label className="fld"><span>Giá trị (VND)</span><MoneyInput value={v.value} onChange={(x) => setV({ ...v, value: x })} /></label>
        <div className="fld"><span>Đơn giá bình quân</span><div className="inp inp-static num">{fmtMoney(price, 2)}</div></div>
      </div>
    </Dialog>
  );
}

// ================================================================ Tính giá xuất kho

export function RecalcCostScreen() {
  const [from, setFrom] = useState<string | null>(isoMonthStart());
  const [to, setTo] = useState<string | null>(isoMonthEnd());
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<{ months: number; vouchers: number; items: number; changed_from: string | null; at: string } | null>(null);
  const canRun = can('voucher.post');

  async function runIt() {
    if (!from || !to) return;
    if (!(await confirmDialog(<>Tính lại giá xuất kho bình quân từ tháng <b>{from.slice(5, 7)}/{from.slice(0, 4)}</b> đến <b>{to.slice(5, 7)}/{to.slice(0, 4)}</b>? Giá vốn và bút toán của các chứng từ xuất đã ghi sổ sẽ được cập nhật.</>, { okText: 'Tính giá' }))) return;
    setBusy(true);
    try {
      const r = await post<{ months: number; vouchers: number; items: number; changed_from: string | null }>('/inventory/recalc-cost', { from, to });
      setResult({ ...r, at: new Date().toISOString() });
      invalidate();
      if (r.changed_from) toast(`Đã tính giá, nhưng có chứng từ kho thay đổi trong lúc tính (từ ${fmtDate(r.changed_from)}) — cần tính lại.`, 'error');
      else if (r.months === 0) toast('Không có tháng nào được tính: khoảng tháng chọn nằm trước ngày bắt đầu dùng phần mềm.', 'error');
      else toast('Đã tính giá xuất kho.');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="page-pad">
      <div className="card narrow-card">
        <div className="card-title"><Calculator size={17} /> Tính giá xuất kho bình quân cuối tháng</div>
        <p className="muted">
          Khi ghi sổ, phần mềm tạm tính giá xuất theo bình quân tức thời đến ngày chứng từ. Cuối tháng chạy chức năng này để
          tính lại theo <b>bình quân gia quyền cả tháng</b> cho từng mặt hàng:
        </p>
        <p className="formula">Đơn giá = (Giá trị tồn đầu tháng + Giá trị nhập mua, nhập khác − trả lại hàng mua) ÷ (Số lượng tương ứng)</p>
        <p className="muted">
          Áp dụng cho {[TRADE_TYPES.HD, TRADE_TYPES.XK, TRADE_TYPES.CK, TRADE_TYPES.TL].map((t) => t.title.toLowerCase()).join(', ')} đã ghi sổ; các tháng được tính lần lượt.
          Tháng đã khoá sổ không tính lại được.
        </p>
        <div className="row-inline">
          <label className="tb-field">Từ tháng <DateInput value={from} onChange={(v) => setFrom(v && isoMonthStart(v))} /></label>
          <label className="tb-field">đến tháng <DateInput value={to} onChange={(v) => setTo(v && isoMonthEnd(v))} /></label>
          <button className="btn btn-primary" disabled={busy || !canRun} onClick={runIt}><Calculator size={15} /> {busy ? 'Đang tính…' : 'Tính giá'}</button>
        </div>
        {!canRun && <div className="form-error">Cần quyền ghi sổ chứng từ để tính giá.</div>}
        {result && result.months === 0 && <div className="check-strip warn">Không có tháng nào được tính — khoảng tháng chọn nằm trước ngày bắt đầu dùng phần mềm của đơn vị.</div>}
        {result && result.months > 0 && (
          <div className="check-strip ok">
            Đã tính {result.months} tháng · cập nhật {result.vouchers} chứng từ · {result.items} mặt hàng — lúc {new Date(result.at).toLocaleTimeString('vi-VN')}.
            <button className="link-btn" onClick={() => drillTo('inventory/stock-summary', {})}>Xem nhập xuất tồn</button>
          </div>
        )}
        {result?.changed_from && (
          <div className="check-strip warn">
            Trong lúc đang tính có chứng từ kho được lưu / sửa / xoá từ ngày <b>{fmtDate(result.changed_from)}</b> — giá xuất có thể chưa gồm chúng.
            Bấm <b>Tính giá</b> lại (từ tháng đó) khi không còn ai đang nhập kho.
          </div>
        )}
      </div>
    </div>
  );
}


// ================================================================ Tồn kho theo lô, hạn dùng

type ExpiryRow = {
  item_id: number; item_code: string; item_name: string; unit: string; warehouse_code: string; lot: string; received_date: string;
  expiry_date: string | null; days_left: number | null; quantity: number; value: number; status: 'expired' | 'soon' | 'ok' | 'none';
};
const EXPIRY_STATUS: Record<ExpiryRow['status'], string> = { expired: 'Đã hết hạn', soon: 'Sắp hết hạn', ok: 'Còn hạn', none: 'Chưa ghi hạn' };

/** Lô còn tồn của mặt hàng theo dõi hạn dùng, xếp theo hạn sớm nhất — đã hết hạn / sắp hết hạn (số ngày báo trước của đơn vị) / còn hạn. */
export function LotExpiryScreen() {
  const whOpts = useWarehouseOpts();
  const [wh, setWh] = useState<string | null>(null);
  const [days, setDays] = useState<number | null>(null);
  const [data, setData] = useState<{ today: string; warn_days: number; rows: ExpiryRow[] } | null>(null);
  const [only, setOnly] = useState(false);
  useEffect(() => {
    get<{ today: string; warn_days: number; rows: ExpiryRow[] }>('/inventory/lot-expiry', { warehouseId: wh ? Number(wh) : undefined, days: days ?? undefined })
      .then((r) => { setData(r); if (days === null) setDays(r.warn_days); }, (e) => toast(errorText(e), 'error'));
  }, [wh, days]);
  const rows = (data?.rows ?? []).filter((r) => !only || r.status === 'expired' || r.status === 'soon');
  const columns = useMemo<Column<ExpiryRow>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 240 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'warehouse_code', title: 'Kho', width: 80 },
    { key: 'lot', title: 'Số lô', width: 140 },
    { key: 'received_date', title: 'Ngày nhập', type: 'date', width: 95 },
    { key: 'expiry_date', title: 'Hạn dùng', type: 'date', width: 95 },
    { key: 'days_left', title: 'Còn (ngày)', type: 'number', decimals: 0, width: 90 },
    { key: 'status', title: 'Tình trạng', width: 110, value: (r) => EXPIRY_STATUS[r.status] },
    { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 100, total: true },
    { key: 'value', title: 'Giá trị', type: 'money', width: 130, total: true },
  ], []);
  const expired = (data?.rows ?? []).filter((r) => r.status === 'expired');
  const soon = (data?.rows ?? []).filter((r) => r.status === 'soon');
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Kho <span style={{ width: 200 }}><Combo value={wh} options={whOpts} allowClear placeholder="Tất cả kho" onChange={setWh} /></span></label>
        <label className="tb-field">Báo trước <span style={{ width: 70 }}><MoneyInput value={days} decimals={0} onChange={(v) => setDays(v === null ? null : Math.max(1, Math.round(v)))} /></span> ngày</label>
        <label className="fld-check"><input type="checkbox" checked={only} onChange={(e) => setOnly(e.target.checked)} /> Chỉ lô hết hạn / sắp hết hạn</label>
      </div>
      <div className="muted small pad">
        {data ? <>Ngày {fmtDate(data.today)}: <b className={expired.length ? 'text-err' : ''}>{expired.length} lô đã hết hạn</b> ({fmtMoney(expired.reduce((s, r) => s + Number(r.value), 0))} đ),{' '}
          <b>{soon.length} lô sắp hết hạn</b> trong {data.warn_days} ngày. Tồn theo lô gồm cả chứng từ xuất chưa ghi sổ (đang giữ chỗ); mặt hàng không tính giá đích danh: lô còn tồn suy theo nhập trước xuất trước (cột kho "Mọi kho", không lọc theo kho). Lô hết hạn: xuất huỷ bằng phiếu xuất
          kho hoặc trả lại nhà cung cấp — hoá đơn bán không xuất được lô đã hết hạn.</> : 'Đang tải…'}
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => `${r.item_id}-${r.lot}-${r.warehouse_code}`} loading={!data} storageKey="lot-expiry"
          rowClass={(r) => (r.status === 'expired' ? 'row-overdue' : r.status === 'soon' ? 'row-warn' : undefined)}
          exportName="Ton kho theo lo han dung" emptyText="Không có lô hàng theo dõi hạn dùng còn tồn" />
      </div>
    </div>
  );
}
