import { useEffect, useMemo, useState } from 'react';
import { BadgePercent, BookCheck, FileInput, Plus, Printer, Save, Trash2, Truck } from 'lucide-react';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { AttachmentPanel, finishPending } from '../../components/Attachments';
import { ApprovalPanel, type SavedWithApproval } from '../../components/ApprovalPanel';
import { errorText, get, post, put } from '../../lib/api';
import { binFull, binRoomLabel, useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { amountInWords } from '../../lib/amountInWords';
import { printTrade } from './printTrade';
import { applyPromotions as applyPromotionsTo, saveWithPromoOverride } from './promotions';
import { useExpenseItems } from './BudgetNotice';
import { TRADE_TYPES, calcImport, calcLine, calcMaterialTax, calcSaleTax, importOverrides, materialTaxOverrides, saleTaxOverrides, type TradeCost, type TradeDetail, type TradeLine, type TradeType } from './tradeTypes';
import { SourcePicker, sourceQty, type SourceRow } from './SourcePicker';
import { CreditNotice, saveWithCreditOverride } from './CreditNotice';
import { RiskNotice } from './RiskNotice';
import { openFxBookRecalc, recalcFrom } from '../system/FxBookRecalcDialog';
import { ContractCombo, type ContractKind } from './ContractScreen';
import { ProductionOrderCombo } from '../costing/ProductionOrderScreen';
import { MaintenanceOrderCombo } from '../assets/MaintenanceScreen';
import { SerialPickDialog } from './SerialPickDialog';
import { DeliveryPickDialog } from './DeliveryPickDialog';
import { lineFromDelivery } from './deliveries';

/** Chứng từ gắn được hợp đồng (109): bán, trả lại hàng bán → hợp đồng bán; mua, trả lại hàng mua, chi phí mua → hợp đồng mua. */
const CONTRACT_KIND: Partial<Record<TradeType, ContractKind>> = { HD: 'sale', TL: 'sale', MH: 'purchase', TM: 'purchase', CP: 'purchase' };

type Lot = {
  source_line_id: number | null; source_opening_id: number | null; voucher_type: string; voucher_no: string; voucher_date: string;
  warehouse_id: number; warehouse_code: string | null; quantity: number; value: number; remaining: number;
  /** Còn ở kho này (lô đích danh đi theo chuyển kho). */
  warehouse_remaining: number;
  lot_no: string | null; expiry_date: string | null;
};
type PriceHit = { item_id: number; quantity: number; price: number; discount_rate: number; price_list_code: string } | null;

type Head = {
  voucher_no: string;
  voucher_date: string | null;
  posting_date: string | null;
  partner_id: number | null;
  partner_name: string;
  partner_address: string;
  contact_person: string;
  description: string;
  header_account: string | null;
  invoice_series: string;
  invoice_no: string;
  invoice_date: string | null;
  due_date: string | null;
  order_id: number | null;
  order_no: string | null;
  salesperson_id: number | null;
  contract_id: number | null;
  production_order_id: number | null;
  maintenance_order_id?: number | null;
  /** Phiếu dịch vụ (146): phiếu xuất linh kiện / hoá đơn tính phí theo phiếu. */
  service_ticket_id?: number | null; service_ticket_no?: string | null;
  /** Hàng bán bị trả lại: chỉ giảm giá, không trả hàng (114). */
  price_only: boolean;
  attachments_count: number | null;
  currency: string;
  exchange_rate: number | null;
  cost_method: 'value' | 'quantity';
  /** Hoá đơn mua hàng nhập khẩu: tờ khai hải quan; tỷ giá tính thuế trống = tỷ giá chứng từ. */
  is_import: boolean;
  /** Hoá đơn mua: hàng về trước, chưa nhận hoá đơn (117) — không số hoá đơn, không thuế; thuế ghi ở Nhận hoá đơn. */
  invoice_later: boolean;
  /** Phiếu xuất kho là phiếu giao hàng cho khách (141): Nợ 157, chờ xuất hoá đơn. */
  delivery: boolean;
  /** Phiếu nhập kho thu hồi phụ phẩm, phế liệu (266). */
  recovery: boolean;
  /** Trả lại hàng mua, nhà cung cấp giao bù (304): số trả lại trừ vào đã nhận của đơn mua, đơn mở lại phần còn phải nhận. */
  redeliver: boolean;
  /** Đã nhận hoá đơn: "ký hiệu-số ngày …" (chỉ đọc). */
  receipt_label: string | null;
  customs_no: string;
  customs_date: string | null;
  customs_rate: number | null;
  /** Mã loại hình trên tờ khai hải quan (290), vd E31, E62. */
  customs_type: string;
};

/** Dữ liệu điền sẵn khi lập từ đơn hàng. */
export type TradePrefill = { head: Partial<Head>; lines: Partial<TradeLine>[] };

const emptyLine = (wh: number | null): TradeLine => ({
  item_id: null, warehouse_id: wh, to_warehouse_id: null, description: null, quantity: null, unit_price: null,
  discount_rate: null, discount_amount: null, vat_rate: null, account: null, job_id: null, order_line_id: null,
});

const emptyCost = (): TradeCost => ({ description: null, account: null, partner_id: null, amount: null });

const COST_METHOD_OPTS: ComboOption[] = [
  { value: 'value', label: 'Theo giá trị hàng' }, { value: 'quantity', label: 'Theo số lượng' },
];

const lotKey = (l: Pick<TradeLine, 'source_line_id' | 'source_opening_id'>) =>
  l.source_line_id ? `L${l.source_line_id}` : l.source_opening_id ? `O${l.source_opening_id}` : null;

const VAT_OPTS: ComboOption[] = [
  { value: '10', label: '10%' }, { value: '8', label: '8%' }, { value: '5', label: '5%' }, { value: '0', label: '0%' },
];

export function TradeEditor(props: {
  type: TradeType;
  id: number | null;
  copyFrom?: TradeDetail;
  prefill?: TradePrefill;
  onClose: () => void;
  onSaved: (id: number) => void;
}) {
  const def = TRADE_TYPES[props.type];
  const contractKind = CONTRACT_KIND[props.type];
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const staffOpts = useMemo<ComboOption[]>(
    () => partners.filter((p) => p.is_active && p.is_employee).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    [partners],
  );
  const jobs = useCatalog('jobs');
  const items = useCatalog('items');
  const itemUnits = useCatalog('item-units');
  const warehouses = useCatalog('warehouses');
  const bins = useCatalog('warehouse-bins');
  const currencies = useCatalog('currencies');

  const [head, setHead] = useState<Head>({
    voucher_no: '', voucher_date: isoToday(), posting_date: isoToday(), partner_id: null, partner_name: '', partner_address: '',
    contact_person: '', description: '', header_account: def.headerDefault ?? null, invoice_series: '', invoice_no: '',
    invoice_date: def.hasVat ? isoToday() : null, due_date: null, order_id: null, order_no: null, salesperson_id: null, contract_id: null, production_order_id: null, price_only: false, attachments_count: 0,
    currency: 'VND', exchange_rate: 1, cost_method: 'value', is_import: false, invoice_later: false, delivery: false, recovery: false, redeliver: false, receipt_label: null, customs_no: '', customs_date: null, customs_rate: null, customs_type: '',
  });
  const [costs, setCosts] = useState<TradeCost[]>([]);
  const [picker, setPicker] = useState(false);
  const [lots, setLots] = useState<Map<number, Lot[]>>(new Map());
  const [loaded, setLoaded] = useState(props.id === null);
  /** Tệp chọn khi chứng từ chưa lưu: tải lên ngay sau khi lưu. */
  const [newFiles, setNewFiles] = useState<File[]>([]);
  const [rateTouched, setRateTouched] = useState(false);
  const [defaultWh, setDefaultWh] = useState<number | null>(null);
  const [lines, setLines] = useState<TradeLine[]>(def.costVoucher ? [] : [emptyLine(null)]);
  const [status, setStatus] = useState<'draft' | 'posted' | null>(null);
  const [nextNo, setNextNo] = useState('');
  const [onHand, setOnHand] = useState<Map<string, number>>(new Map());
  const [binStock, setBinStock] = useState<Map<string, number>>(new Map());
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [saleTaxOpen, setSaleTaxOpen] = useState(false);
  const [matTaxOpen, setMatTaxOpen] = useState(false);
  // Tuỳ chọn đơn vị "tỷ giá ghi sổ": trả ngay bằng tiền ngoại tệ / giảm công nợ khi trả lại hàng quy đổi theo tỷ giá ghi sổ (máy chủ, khi lưu).
  const [bookRate, setBookRate] = useState(false);
  useEffect(() => { get<{ fx_rate_mode?: string }>('/system/settings').then((s) => setBookRate(s.fx_rate_mode === 'book'), () => undefined); }, []);
  const [recalcAfter, setRecalcAfter] = useState(props.id !== null);
  const [origPosting, setOrigPosting] = useState<string | null>(null);

  // Kho mặc định = kho đang dùng đầu tiên.
  useEffect(() => {
    if (defaultWh === null && warehouses.length) {
      const first = warehouses.find((w) => w.is_active)?.id ?? null;
      setDefaultWh(first);
      setLines((ls) => ls.map((l) => (l.item_id === null && l.warehouse_id === null ? { ...l, warehouse_id: first } : l)));
    }
  }, [warehouses, defaultWh]);

  // Nạp chứng từ (sửa), bản gốc (sao chép) hoặc dữ liệu điền sẵn (từ đơn hàng).
  useEffect(() => {
    const apply = (d: TradeDetail, isCopy: boolean) => {
      const h = d.header;
      setHead({
        voucher_no: isCopy ? '' : h.voucher_no,
        voucher_date: isCopy ? isoToday() : h.voucher_date,
        posting_date: isCopy ? isoToday() : h.posting_date,
        partner_id: h.partner_id, partner_name: h.partner_name ?? '', partner_address: h.partner_address ?? '',
        contact_person: h.contact_person ?? '', description: h.description ?? '', header_account: h.header_account,
        invoice_series: h.invoice_series ?? '', invoice_no: isCopy ? '' : h.invoice_no ?? '',
        invoice_date: isCopy ? (def.hasVat ? isoToday() : null) : h.invoice_date, due_date: isCopy ? null : h.due_date,
        order_id: isCopy ? null : h.order_id, order_no: isCopy ? null : h.order_no ?? null, salesperson_id: h.salesperson_id ?? null, contract_id: h.contract_id ?? null, production_order_id: h.production_order_id ?? null, maintenance_order_id: isCopy ? null : h.maintenance_order_id ?? null, service_ticket_id: isCopy ? null : h.service_ticket_id ?? null, service_ticket_no: isCopy ? null : h.service_ticket_no ?? null, price_only: !!h.price_only, attachments_count: h.attachments_count,
        currency: h.currency ?? 'VND', exchange_rate: Number(h.exchange_rate) || 1, cost_method: h.cost_method === 'quantity' ? 'quantity' : 'value',
        is_import: !!h.is_import, customs_no: isCopy ? '' : h.customs_no ?? '', customs_date: isCopy ? null : h.customs_date ?? null, customs_type: h.customs_type ?? '',
        invoice_later: !!h.invoice_later,
        delivery: !!h.is_delivery, recovery: !!h.recovery, redeliver: !!h.redeliver,
        receipt_label: !isCopy && h.invoice_receipt_id ? `${h.invoice_series ? h.invoice_series + '-' : ''}${h.invoice_no} ngày ${fmtDate(h.invoice_date)}` : null,
        // Tỷ giá tính thuế bằng tỷ giá chứng từ → để trống (đi theo tỷ giá chứng từ khi sửa).
        customs_rate: h.customs_rate === null || h.customs_rate === undefined || Number(h.customs_rate) === Number(h.exchange_rate) ? null : Number(h.customs_rate),
      });
      const customsRate = Number(h.customs_rate ?? h.exchange_rate) || 1;
      setRateTouched(!isCopy);
      setOrigPosting(isCopy ? null : h.posting_date?.slice(0, 10) ?? null);
      setCosts((d.costs ?? []).map((c) => ({
        // Chi phí mua ngoại tệ: ô số tiền là nguyên tệ.
        description: c.description, account: c.account, partner_id: c.partner_id, amount: Number(c.amount_fc ?? c.amount),
        vat_rate: c.vat_rate === null || c.vat_rate === undefined ? null : Number(c.vat_rate), in_currency: c.amount_fc !== null && c.amount_fc !== undefined,
      })));
      setLoaded(true);
      setLines(d.lines.map((l) => ({
        ...l, id: undefined, order_line_id: isCopy ? null : l.order_line_id,
        // Đơn vị quy đổi: ô số lượng / đơn giá theo đơn vị đã nhập.
        ...(l.uom ? { quantity: Number(l.uom_qty), unit_price: Number(l.uom_price), uom_factor: Number(l.uom_factor) } : {}),
        source_line_id: isCopy && !def.costVoucher ? null : l.source_line_id ?? null,
        source_opening_id: isCopy ? null : l.source_opening_id ?? null,
        delivery_line_id: isCopy ? null : l.delivery_line_id ?? null, delivery_voucher_no: isCopy ? null : l.delivery_voucher_no ?? null,
        serials: isCopy ? [] : l.serials ?? [],
        source_voucher_no: isCopy && !def.costVoucher ? null : l.source_voucher_no ?? l.source_opening_label ?? null,
        extra_cost: isCopy ? 0 : l.extra_cost,
        expensed_cost: isCopy ? 0 : l.expensed_cost,
        discount_rate: Number(l.discount_rate) || null, discount_amount: Number(l.discount_rate) ? null : Number(l.discount_amount) || null,
        vat_rate: l.vat_rate === null ? null : Number(l.vat_rate),
        ...(h.is_import ? importOverrides(l, Number(l.amount ?? 0) - Number(l.discount_amount ?? 0), customsRate) : {}),
        ...(def.code === 'HD' || def.code === 'TL'
          ? saleTaxOverrides(l, Number(l.net_vnd ?? 0), items.find((x) => x.id === l.item_id)?.excise_rate) : {}),
        ...(def.code === 'MH' && !h.is_import ? materialTaxOverrides(l, Number(l.net_vnd ?? 0)) : {}),
      })));
      setStatus(isCopy ? null : h.status);
    };
    if (props.copyFrom) apply(props.copyFrom, true);
    else if (props.id !== null) get<TradeDetail>(`/trade-vouchers/${props.id}`).then((d) => apply(d, false), (e) => setErr(errorText(e)));
    else if (props.prefill) {
      setHead((h) => ({ ...h, ...props.prefill!.head }));
      setLines(props.prefill.lines.map((l) => ({ ...emptyLine(null), ...l })));
    }
  }, [props.id, props.copyFrom, props.prefill, def.hasVat]);

  useEffect(() => {
    if (props.id !== null || !head.voucher_date) return;
    get<{ voucher_no: string }>('/trade-vouchers/next-number', { type: props.type, date: head.voucher_date }).then((r) => setNextNo(r.voucher_no), () => undefined);
  }, [props.id, props.type, head.voucher_date]);

  // Tỷ giá theo ngày khi đổi loại tiền / ngày (không ghi đè tỷ giá đã sửa tay hoặc đã lưu).
  useEffect(() => {
    if (!loaded) return;
    if (head.currency === 'VND') {
      if (head.exchange_rate !== 1) setHead((h) => ({ ...h, exchange_rate: 1 }));
      return;
    }
    if (rateTouched || !head.voucher_date) return;
    get<{ rate: number | null }>('/exchange-rates/at', { currency: head.currency, date: head.voucher_date }).then(
      (r) => r.rate && setHead((h) => ({ ...h, exchange_rate: r.rate })),
      () => undefined,
    );
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [head.currency, head.voucher_date, loaded]);

  // Tồn kho theo ngày hạch toán (gợi ý khi xuất).
  useEffect(() => {
    if (!head.posting_date) return;
    get<{ item_id: number; warehouse_id: number; quantity: number }[]>('/inventory/on-hand', { date: head.posting_date }).then(
      (rows) => setOnHand(new Map(rows.map((r) => [`${r.item_id}:${r.warehouse_id}`, Number(r.quantity)]))),
      () => undefined,
    );
  }, [head.posting_date]);

  // Tồn theo vị trí (148) — chỉ khi đơn vị đã khai báo vị trí.
  const hasBins = bins.length > 0;
  useEffect(() => {
    if (!head.posting_date || !hasBins) return;
    get<{ bin_id: number; item_id: number; quantity: number }[]>('/warehouse-bins/on-hand', { date: head.posting_date }).then(
      (rows) => setBinStock(new Map(rows.map((r) => [`${r.item_id}:${r.bin_id}`, Number(r.quantity)]))),
      () => undefined,
    );
  }, [head.posting_date, hasBins]);

  /* ----- danh sách chọn ----- */
  const partnerOpts = useMemo<ComboOption[]>(
    () => partners
      .filter((p) => p.is_active && (def.side === 'sale' || (def.code === 'XK' && head.delivery) ? p.is_customer : def.side === 'purchase' ? p.is_supplier : true))
      .map((p) => ({ value: String(p.id), code: p.code, label: p.name, sub: p.tax_code ? `MST ${p.tax_code}` : undefined })),
    [partners, def.side],
  );
  const itemOpts = useMemo<ComboOption[]>(
    () => items
      .filter((i) => i.is_active && (def.allowService || i.item_type !== 'service'))
      .map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit + (i.item_type === 'service' ? ' · dịch vụ' : '') })),
    [items, def.allowService],
  );
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  /** Vị trí của kho, kèm tồn của mặt hàng tại ngày hạch toán (vị trí còn hàng lên trước). */
  const binOpts = (whId: number | null, itemId: number | null, current?: number | null): ComboOption[] => bins
    .filter((b) => b.warehouse_id === whId && (b.is_active || b.id === current))
    .map((b) => ({ b, q: itemId ? binStock.get(`${itemId}:${b.id}`) ?? 0 : 0 }))
    .sort((x, y) => (y.q > 0 ? 1 : 0) - (x.q > 0 ? 1 : 0) || x.b.code.localeCompare(y.b.code))
    .map(({ b, q }) => ({ value: String(b.id), code: b.code, label: `${b.name ?? b.code} · tồn ${fmtMoney(q, Number.isInteger(q) ? 0 : 3)}${binRoomLabel(b)}` }));
  const whOf = (id: number | null) => warehouses.find((w) => w.id === id);
  /**
   * Gợi ý vị trí khi chọn hàng / đổi kho (149): xuất, chuyển đi — vị trí còn nhiều hàng nhất; nhập, chuyển đến — vị trí đang chứa mặt hàng (nhiều nhất).
   * Không có vị trí nào còn hàng → để trống (người dùng chọn). Nhập vào (151): bỏ qua vị trí đã đầy sức chứa.
   */
  const suggestBin = (itemId: number | null, whId: number | null, toSide = false): number | null => {
    if (!hasBins || !itemId || !whId || def.move === 'none' || isCostVoucher) return null;
    if (itemOf(itemId)?.item_type === 'service') return null;
    const inbound = toSide || def.move === 'in';
    const best = bins.filter((b) => b.warehouse_id === whId && b.is_active && !(inbound && binFull(b)))
      .map((b) => ({ id: b.id, q: binStock.get(`${itemId}:${b.id}`) ?? 0 }))
      .filter((x) => x.q > 0).sort((x, y) => y.q - x.q)[0];
    return best?.id ?? null;
  };
  // Phiếu giao hàng ghi Nợ 157 (hàng gửi đi bán) — thêm 157 vào danh sách TK Nợ của phiếu xuất.
  const headerPrefixes = useMemo(() => [...(def.headerPrefixes ?? []), ...(def.code === 'XK' && head.delivery ? ['157'] : [])], [def.headerPrefixes, def.code, head.delivery]);
  const headerAccOpts = useMemo<ComboOption[]>(
    () => accounts
      .filter((a) => a.is_detail && a.is_active && headerPrefixes.some((p) => a.code.startsWith(p)))
      .map((a) => ({ value: a.code, label: a.name })),
    [accounts, headerPrefixes],
  );
  const lineAccOpts = useMemo<ComboOption[]>(() => {
    const prefixes = def.side === 'sale' ? ['511', '711'] : ['15', '24', '62', '63', '64', '81'];
    return accounts.filter((a) => a.is_detail && a.is_active && prefixes.some((p) => a.code.startsWith(p))).map((a) => ({ value: a.code, label: a.name }));
  }, [accounts, def.side]);
  const currencyOpts = useMemo<ComboOption[]>(() => currencies.filter((c) => c.kind !== 'gold').map((c) => ({ value: c.code, label: c.name })), [currencies]);
  const costAccOpts = useMemo<ComboOption[]>(
    () => accounts
      .filter((a) => a.is_detail && a.is_active && ['331', '111', '112', '141', '3333', '3381', '3388'].some((p) => a.code.startsWith(p)))
      .map((a) => ({ value: a.code, label: a.name })),
    [accounts],
  );
  const supplierOpts = useMemo<ComboOption[]>(
    () => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    [partners],
  );
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const [statCodes, setStatCodes] = useState<{ id: number; code: string; name: string; is_active: boolean }[]>([]);
  useEffect(() => {
    get<typeof statCodes>('/stat-codes').then(setStatCodes, () => setStatCodes([]));
  }, []);
  const statOpts = useMemo<ComboOption[]>(() => statCodes.filter((e) => e.is_active).map((e) => ({ value: String(e.id), code: e.code, label: e.name })), [statCodes]);
  const showStat = statOpts.length > 0 || lines.some((l) => !!l.stat_code_id);
  // Khoản mục phí của dòng (165) — ghi xuống sổ cái, khớp ngân sách theo khoản mục; hoá đơn mua theo đơn mua nhận theo dòng đơn.
  const expenseItems = useExpenseItems();
  const expenseOpts = useMemo<ComboOption[]>(() => expenseItems.filter((e) => e.is_active).map((e) => ({ value: String(e.id), code: e.code, label: e.name })), [expenseItems]);
  const showExpense = expenseOpts.length > 0 || lines.some((l) => !!l.expense_item_id);
  const itemOf = (id: number | null) => items.find((i) => i.id === id);
  /** Đơn vị quy đổi của mặt hàng (140); đơn vị mặc định theo chiều bán / mua. */
  const unitsOf = (id: number | null) => itemUnits.filter((u) => u.item_id === id);
  const defaultUnit = (id: number | null) => unitsOf(id).find((u) => (def.side === 'sale' ? u.is_sale_default : def.side === 'purchase' ? u.is_purchase_default : false)) ?? null;
  const baseQty = (l: TradeLine) => (l.quantity ?? 0) * (l.uom ? Number(l.uom_factor) || 1 : 1);
  /** Dòng ghi serial: mặt hàng theo dõi serial, dòng có nhập / xuất / chuyển kho (không phải hoá đơn lập từ phiếu giao, giảm giá). */
  const serialLine = (l: TradeLine) => !!itemOf(l.item_id)?.track_serial && def.move !== 'none' && !def.costVoucher && !(def.code === 'TL' && head.price_only) && !l.delivery_line_id;
  const isCostVoucher = !!def.costVoucher;
  // Bảng giá: hoá đơn bán / mua (trả lại lấy giá hoá đơn gốc).
  const priceSide = def.code === 'HD' ? 'sale' : def.code === 'MH' ? 'purchase' : null;
  // Hàng đích danh: xuất, trả lại hàng mua, chuyển kho đều chỉ ra lô.
  // Chứng từ nhập tạo lô mới (mua, nhập khác, hàng bán trả lại): số lô + hạn dùng cho mặt hàng theo dõi hạn dùng (TL trống = theo lô đã bán).
  const receivesLot = def.code === 'MH' || def.code === 'NK' || def.code === 'TL';
  const takesExpiry = def.code === 'MH' || def.code === 'NK';
  const needsLot = (it?: { cost_method?: string; track_lot?: boolean }) => (def.move === 'out' || def.move === 'transfer') && (it?.cost_method === 'specific' || !!it?.track_lot);
  /** Dòng nhập ghi số lô: theo dõi hạn dùng hoặc theo dõi lô (159 — trống thì tự sinh khi lưu). */
  const lotInput = (it?: { track_expiry?: boolean; track_lot?: boolean }) => receivesLot && (!!it?.track_expiry || !!it?.track_lot);
  const accName = (code: string | null) => accounts.find((a) => a.code === code)?.name ?? '';

  const isForeign = !!def.allowFx && head.currency !== 'VND';
  const decimals = isForeign ? currencies.find((c) => c.code === head.currency)?.decimals ?? 2 : 0;
  const rate = isForeign ? head.exchange_rate ?? 0 : 1;
  const hasCosts = def.code === 'MH' || isCostVoucher;
  // Hàng nhập khẩu: thuế GTGT nộp hải quan (bảng thuế khâu nhập khẩu), hoá đơn người bán không có thuế.
  const isImport = def.code === 'MH' && head.is_import;
  // Tờ khai xuất khẩu / tái nhập / tái xuất trên hoá đơn bán, hàng bán bị trả lại, trả lại hàng mua, phiếu xuất (290 — báo cáo quyết toán hải quan).
  const customsDoc = moduleOn('customs') && ['HD', 'TL', 'TM', 'XK'].includes(def.code) && !head.price_only;
  const customsTypes = useCustomsTypes(isImport || customsDoc ? def.code : null);
  const priceOnly = def.code === 'TL' && head.price_only;
  /** Dòng ghi được vị trí trong kho (148): hàng tồn kho có nhập / xuất / chuyển kho thật. */
  const binLine = (l: TradeLine) => hasBins && def.move !== 'none' && !isCostVoucher && !priceOnly && !l.delivery_line_id && !!l.item_id
    && itemOf(l.item_id)?.item_type !== 'service';
  const purchaseAllowance = def.code === 'CP' && head.price_only;
  // Hàng về chưa có hoá đơn: không thuế GTGT trên hoá đơn mua (ghi khi nhận hoá đơn).
  const invoiceLater = def.code === 'MH' && !head.is_import && head.invoice_later;
  const isDelivery = def.code === 'XK' && head.delivery;
  const canRecover = props.type === 'NK' && !!head.header_account?.startsWith('154') && (moduleOn('production') || head.recovery);
  const [deliveryPick, setDeliveryPick] = useState(false);
  const [serialOf, setSerialOf] = useState<number | null>(null);
  const calc = lines.map((l) => {
    const c = calcLine(l, def, decimals);
    return isImport || invoiceLater ? { ...c, vat: 0, total: c.net } : c;
  });
  const customsRate = head.customs_rate ?? rate;
  const imports = lines.map((l, i) => (isImport && l.item_id ? calcImport(l, calc[i].net, customsRate) : null));
  const importTotals = imports.reduce((s, x) => (x ? { customs: s.customs + x.customs, imp: s.imp + x.imp, exc: s.exc + x.exc, env: s.env + x.env, vat: s.vat + x.vat } : s),
    { customs: 0, imp: 0, exc: 0, env: 0, vat: 0 });
  // Hoá đơn bán / hàng bán bị trả lại: TTĐB đầu ra (theo mặt hàng) + thuế xuất khẩu, ghi giảm doanh thu.
  const hasSaleTax = def.code === 'HD' || def.code === 'TL';
  const saleTaxes = lines.map((l, i) => (hasSaleTax && l.item_id ? calcSaleTax(l, Math.round(calc[i].net * rate), itemOf(l.item_id)?.excise_rate) : null));
  const saleTaxTotals = saleTaxes.reduce((s, x) => (x ? { excise: s.excise + x.excise, exp: s.exp + x.exp } : s), { excise: 0, exp: 0 });
  const showSaleTax = hasSaleTax && (saleTaxOpen || saleTaxes.some((x) => x && ((x.er ?? 0) > 0 || (x.xr ?? 0) > 0 || x.excise > 0 || x.exp > 0)));
  // Hoá đơn mua trong nước: TTĐB đã trả của nguyên liệu mua của cơ sở sản xuất (gồm trong giá) — để khấu trừ trên 01/TTĐB.
  const hasMatTax = def.code === 'MH' && !isImport;
  const matTaxes = lines.map((l, i) => (hasMatTax && l.item_id ? calcMaterialTax(l, Math.round(calc[i].net * rate)) : null));
  const matTaxTotal = matTaxes.reduce((s, x) => s + (x?.excise ?? 0), 0);
  const showMatTax = hasMatTax && (matTaxOpen || matTaxes.some((x) => x && ((x.er ?? 0) > 0 || x.excise > 0)));
  const setImport = (i: number, patch: Partial<TradeLine>) => setLines((ls) => ls.map((x, k) => (k === i ? { ...x, ...patch } : x)));
  const totals = calc.reduce((s, c) => ({ amount: s.amount + c.amount, discount: s.discount + c.discount, vat: s.vat + c.vat, total: s.total + c.total }), { amount: 0, discount: 0, vat: 0, total: 0 });
  const totalQty = lines.reduce((s, l) => s + (l.quantity ?? 0), 0);
  // Có dòng theo đơn vị quy đổi: cộng số lượng các đơn vị khác nhau không có nghĩa — không hiện tổng.
  const mixedUnits = lines.some((l) => l.item_id && l.uom);
  // Quy đổi VND từng dòng như máy chủ (thành tiền sau CK, thuế làm tròn riêng).
  const vnd = calc.reduce((s, c) => ({ net: s.net + Math.round(c.net * rate), vat: s.vat + Math.round(c.vat * rate) }), { net: 0, vat: 0 });
  // Chứng từ chi phí mua ngoại tệ: chi phí, thuế theo nguyên tệ (làm tròn theo số lẻ của loại tiền), quy đổi VND như máy chủ.
  const costFx = isCostVoucher && isForeign;
  /** Dòng chi phí hoá đơn mua ngoại tệ chọn theo loại tiền hoá đơn. */
  const lineFx = (c: TradeCost) => costFx || (!isCostVoucher && isForeign && !!c.in_currency);
  // Hoá đơn mua: tổng chi phí VND (dòng ngoại tệ quy đổi theo tỷ giá chứng từ); chứng từ chi phí: theo loại tiền chứng từ.
  const totalCosts = costs.reduce((s, c) => s + (isCostVoucher || !lineFx(c) ? c.amount ?? 0 : Math.round((c.amount ?? 0) * rate)), 0);
  const roundTo = (v: number, d: number) => Math.round(v * 10 ** d) / 10 ** d;
  const costVat = (c: TradeCost) => (c.vat_rate ? roundTo(((c.amount ?? 0) * c.vat_rate) / 100, costFx ? decimals : 0) : 0);
  const costVnd = costs.reduce((s, c) => s + Math.round((c.amount ?? 0) * rate) + Math.round(costVat(c) * rate), 0);
  const fc = (v: number) => fmtMoney(v, costFx ? decimals : 0);
  const totalCostVat = costs.reduce((s, c) => s + costVat(c), 0);
  const fm = (v: number) => fmtMoney(v, decimals);

  /** Hỏi bảng giá cho các dòng (chỉ dòng chưa sửa tay đơn giá); không có bảng giá phù hợp thì giữ giá đang có. */
  async function applyPrices(target: TradeLine[], only?: number[], h = head) {
    if (!priceSide) return;
    const idx = target.map((_, i) => i).filter((i) => target[i].item_id && target[i].auto_price !== false && !target[i].source_line_id
      && (!only || only.includes(i)));
    if (idx.length === 0) return;
    try {
      const hits = await post<PriceHit[]>('/prices/lookup', {
        side: priceSide, partner_id: h.partner_id, date: h.voucher_date, currency: def.allowFx ? h.currency : 'VND',
        lines: idx.map((i) => ({ item_id: target[i].item_id, quantity: baseQty({ ...target[i], quantity: target[i].quantity || 1 }) })),
      });
      setLines((ls) => ls.map((l, k) => {
        const j = idx.indexOf(k);
        if (j < 0 || l.item_id !== target[k].item_id) return l;
        const hit = hits[j];
        if (!hit) return l.auto_price ? { ...l, price_list_code: null } : l;
        // Bảng giá theo đơn vị cơ bản → nhân hệ số của đơn vị đang chọn.
        const f = l.uom ? Number(l.uom_factor) || 1 : 1;
        return {
          ...l, unit_price: Math.round(hit.price * f * 100) / 100, auto_price: true, price_list_code: hit.price_list_code,
          discount_rate: hit.discount_rate > 0 ? hit.discount_rate : l.price_list_code ? null : l.discount_rate,
          discount_amount: hit.discount_rate > 0 ? null : l.discount_amount,
        };
      }));
    } catch {
      /* bảng giá chỉ là gợi ý */
    }
  }

  // Lô còn hàng của mặt hàng tính giá đích danh (tải khi cần).
  function ensureLots(itemId: number | null) {
    if (!itemId || lots.has(itemId)) return;
    setLots((m) => new Map(m).set(itemId, []));
    get<Lot[]>('/inventory/lots', { itemId, date: head.posting_date ?? head.voucher_date, voucherId: props.id }).then(
      (rows) => setLots((m) => new Map(m).set(itemId, rows)),
      () => undefined,
    );
  }
  useEffect(() => {
    lines.forEach((l) => { if (needsLot(itemOf(l.item_id))) ensureLots(l.item_id); });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [lines, items]);
  // Lô đang ở kho của dòng (kho xuất / kho chuyển đi).
  // Lô đã chọn nhưng nay không còn trong gợi ý (đã xuất hết, chứng từ đã ghi sổ) vẫn hiện số chứng từ lô.
  const lotOpts = (itemId: number | null, wh: number | null, cur?: TradeLine): ComboOption[] => {
    const seen = new Set<string>();
    const opts: ComboOption[] = (lots.get(itemId ?? 0) ?? []).filter((t) => !wh || t.warehouse_id === wh).flatMap((t): ComboOption[] => {
      const value = t.source_line_id ? `L${t.source_line_id}` : `O${t.source_opening_id}`;
      if (seen.has(value)) return [];
      seen.add(value);
      const expired = !!t.expiry_date && t.expiry_date.slice(0, 10) < (head.posting_date ?? head.voucher_date ?? '');
      return [{
        value,
        code: t.lot_no && t.voucher_type !== 'DK' ? `${t.lot_no} (${t.voucher_no})` : t.voucher_no,
        label: `${t.expiry_date ? `HSD ${fmtDate(t.expiry_date)}${expired ? ' — HẾT HẠN' : ''} · ` : ''}${t.warehouse_code ?? ''} · còn ${fmtMoney(t.warehouse_remaining, 3)} · đơn giá ${fmtMoney(t.quantity ? t.value / t.quantity : 0)}`,
        sub: t.voucher_type === 'DK' ? `nhập ${fmtDate(t.voucher_date)}` : undefined,
      }];
    });
    const key = cur ? lotKey(cur) : null;
    if (cur && key && !seen.has(key))
      opts.unshift({ value: key, code: cur.source_voucher_no ?? (cur.source_opening_id ? 'Tồn đầu kỳ' : key), label: 'lô đã chọn' });
    return opts;
  };

  /** Thêm dòng lấy từ chứng từ nguồn (trả lại theo hoá đơn gốc / chi phí mua về sau). */
  function pickSources(rows: SourceRow[]) {
    setPicker(false);
    if (rows.length === 0) return;
    const first = rows[0];
    const added: TradeLine[] = rows.map((r) => ({
      ...emptyLine(r.warehouse_id),
      item_id: r.item_id, warehouse_id: r.warehouse_id, quantity: isCostVoucher ? Number(r.quantity) : sourceQty(r),
      unit_price: isCostVoucher ? null : Number(r.unit_price),
      discount_rate: !isCostVoucher && Number(r.discount_rate) > 0 ? Number(r.discount_rate) : null,
      discount_amount: !isCostVoucher && !(Number(r.discount_rate) > 0) && Number(r.discount_amount) > 0
        ? Math.round((Number(r.discount_amount) * sourceQty(r)) / Number(r.quantity) * 100) / 100 : null,
      vat_rate: isCostVoucher || r.vat_rate === null ? null : Number(r.vat_rate),
      account: isCostVoucher ? r.account : null, job_id: r.job_id,
      source_line_id: r.source_line_id, source_voucher_no: r.voucher_no, source_voucher_type: r.voucher_type, auto_price: false,
    }));
    setLines((ls) => [...ls.filter((l) => l.item_id || l.quantity), ...added]);
    // Trả lại theo hoá đơn ngoại tệ: lấy loại tiền, tỷ giá của hoá đơn gốc khi chứng từ chưa có dòng.
    if (!isCostVoucher && def.allowFx && first.currency !== head.currency && !lines.some((l) => l.item_id)) {
      setRateTouched(true);
      setHead((h) => ({ ...h, currency: first.currency, exchange_rate: Number(first.exchange_rate) }));
    }
  }

  /**
   * Hoá đơn bán VND: áp chương trình khuyến mại — bỏ ưu đãi đã áp trước (dòng tặng, chiết khấu của chương trình), máy chủ tính lại chiết khấu từng dòng
   * và thêm dòng hàng tặng giá 0 (thuế suất theo mặt hàng, tiền thuế 0).
   */
  async function applyPromotions() {
    try {
      const r = await applyPromotionsTo(lines, head.partner_id, head.voucher_date, (item_id, quantity, promotion_id, code) => ({
        ...emptyLine(defaultWh), item_id, quantity, unit_price: 0, auto_price: false, vat_rate: itemOf(item_id)?.vat_rate ?? null,
        description: `Hàng tặng — ${code}`, promotion_id, promotion_code: code,
      }), head.currency, rate, { voucher_id: props.id, order_line_ids: lines.flatMap((l) => (l.order_line_id ? [l.order_line_id] : [])) });
      setLines(r.lines);
      toast(r.message);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  function setLine(i: number, patch: Partial<TradeLine>) {
    setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...patch } : l)));
  }

  function pickItem(i: number, v: string | null) {
    const it = items.find((x) => String(x.id) === v);
    const price = it ? (def.side === 'sale' ? it.sale_price : it.purchase_price) : null;
    const du = it && !isCostVoucher ? defaultUnit(it.id) : null;
    const patch: Partial<TradeLine> = {
      item_id: it?.id ?? null,
      uom: du?.unit ?? null, uom_factor: du ? Number(du.factor) : null,
      unit_price: def.hasPrice ? (Number(price) ? Math.round(Number(price) * (du ? Number(du.factor) : 1) * 100) / 100 : null) : null,
      vat_rate: def.hasVat && it ? it.vat_rate : null,
      excise_rate: null, excise_tax: null, export_rate: null, export_tax: null,
      account: null,
      warehouse_id: it?.item_type === 'service' ? null : lines[i].warehouse_id ?? defaultWh,
      bin_id: suggestBin(it?.id ?? null, it?.item_type === 'service' ? null : lines[i].warehouse_id ?? defaultWh),
      to_bin_id: def.move === 'transfer' ? suggestBin(it?.id ?? null, lines[i].to_warehouse_id, true) : null,
      source_line_id: null, source_opening_id: null, source_voucher_no: null,
      auto_price: undefined, price_list_code: null, discount_rate: null, discount_amount: null,
    };
    setLine(i, patch);
    applyPrices(lines.map((l, k) => (k === i ? { ...l, ...patch } : l)), [i]);
  }

  /** Đổi đơn vị của dòng: đơn giá quy theo hệ số (giữ nguyên số lượng đã gõ); giá theo bảng giá thì hỏi lại. */
  function setUom(i: number, unit: string | null) {
    const l = lines[i];
    const u = unit ? unitsOf(l.item_id).find((x) => x.unit === unit) : null;
    const oldF = l.uom ? Number(l.uom_factor) || 1 : 1;
    const newF = u ? Number(u.factor) : 1;
    const next = lines.map((x, k) => (k === i ? {
      ...x, uom: u?.unit ?? null, uom_factor: u ? newF : null,
      unit_price: x.unit_price === null ? null : Math.round((x.unit_price / oldF) * newF * 100) / 100,
    } : x));
    setLines(next);
    if (next[i].auto_price) applyPrices(next, [i]);
  }

  /** Dòng xuất / chuyển đi lấy ở vị trí không đủ hàng (đơn vị cơ bản, không lô / serial / tiền chiết khấu cố định) — chia được theo vị trí. */
  function canSplitBins(l: TradeLine, wh: number | null): boolean {
    if (!wh || !l.bin_id || !l.item_id || l.uom || !(def.move === 'out' || def.move === 'transfer') || status === 'posted') return false;
    if (needsLot(itemOf(l.item_id)) || serialLine(l) || (l.discount_amount && !l.discount_rate)) return false;
    return (binStock.get(`${l.item_id}:${l.bin_id}`) ?? 0) < baseQty(l);
  }

  /** Nhập vào vị trí có sức chứa (151) mà số lượng dòng vượt chỗ còn trống hiện tại → số còn trống; ngược lại null. Chứng từ đã ghi sổ: bỏ qua (đã tính trong tồn). */
  function overCapacity(binId: number | null | undefined, l: TradeLine): number | null {
    if (!binId || status === 'posted') return null;
    const b = bins.find((x) => x.id === binId);
    if (!b || b.capacity == null || b.free == null) return null;
    return baseQty(l) > Number(b.free) ? Math.max(0, Number(b.free)) : null;
  }

  /** Tách dòng theo vị trí: vị trí đang chọn trước, rồi vị trí còn nhiều hàng nhất; các vị trí không đủ thì báo, không đổi gì. */
  function splitBins(i: number, wh: number) {
    const l = lines[i];
    const stockOf = (b: number) => binStock.get(`${l.item_id}:${b}`) ?? 0;
    const order = bins.filter((b) => b.warehouse_id === wh && b.is_active && stockOf(b.id) > 0)
      .sort((x, y) => (x.id === l.bin_id ? -1 : y.id === l.bin_id ? 1 : stockOf(y.id) - stockOf(x.id)));
    let rem = l.quantity ?? 0;
    const parts: { bin: number; q: number }[] = [];
    for (const b of order) {
      if (rem <= 0) break;
      const q = Math.min(rem, stockOf(b.id));
      parts.push({ bin: b.id, q: Math.round(q * 1000) / 1000 });
      rem = Math.round((rem - q) * 1000) / 1000;
    }
    if (rem > 0) {
      toast(`Các vị trí của kho chỉ còn ${fmtMoney((l.quantity ?? 0) - rem, 3)} — không đủ ${fmtMoney(l.quantity ?? 0, 3)}.`, 'error');
      return;
    }
    const added = parts.map((p) => ({ ...l, id: undefined, quantity: p.q, bin_id: p.bin, serials: [] }));
    setLines((ls) => [...ls.slice(0, i), ...added, ...ls.slice(i + 1)]);
  }

  function setQty(i: number, v: number | null) {
    const next = lines.map((l, k) => (k === i ? { ...l, quantity: v } : l));
    setLines(next);
    if (next[i].auto_price) applyPrices(next, [i]);
  }

  function pickPartner(id: string | null) {
    const p = partners.find((x) => String(x.id) === id);
    const nh = { ...head, partner_id: p?.id ?? null, partner_name: p?.name ?? '', partner_address: p?.address ?? '', contact_person: head.contact_person || p?.contact_person || '' };
    setHead(nh);
    applyPrices(lines, undefined, nh);
  }

  async function save(postIt: boolean, thenPrint = false) {
    setErr('');
    const clean = lines.filter((l) => l.item_id || l.quantity);
    if (!head.voucher_date) return setErr('Chưa nhập ngày chứng từ.');
    if (clean.length === 0) return setErr('Chưa nhập dòng hàng.');
    const missing = clean.findIndex((l) => !l.item_id);
    if (missing >= 0) return setErr(`Dòng ${missing + 1}: chưa chọn mặt hàng.`);
    const noLot = clean.findIndex((l) => needsLot(itemOf(l.item_id)) && !lotKey(l));
    if (noLot >= 0) return setErr(`Dòng ${noLot + 1}: mặt hàng ${itemOf(clean[noLot].item_id)?.track_lot ? 'theo dõi lô' : 'tính giá đích danh'} — hãy chọn lô xuất.`);
    const noExp = takesExpiry ? clean.findIndex((l) => itemOf(l.item_id)?.track_expiry && !l.expiry_date) : -1;
    if (noExp >= 0) return setErr(`Dòng ${noExp + 1}: mặt hàng theo dõi hạn dùng — nhập hạn dùng của lô.`);
    const badSerial = postIt ? clean.findIndex((l) => serialLine(l) && (l.serials ?? []).length !== baseQty(l)) : -1;
    if (badSerial >= 0) return setErr(`Dòng ${badSerial + 1}: mặt hàng theo dõi serial — cần ghi đủ ${baseQty(clean[badSerial])} serial (bấm Serial dưới mặt hàng).`);
    if (isForeign && !(rate > 0)) return setErr('Chưa nhập tỷ giá.');
    const cleanCosts = hasCosts ? costs.filter((c) => c.account || c.amount || c.description) : [];
    const badCost = cleanCosts.findIndex((c) => (!isCostVoucher && !c.account) || !(Number(c.amount) > 0));
    if (badCost >= 0) return setErr(`Chi phí mua dòng ${badCost + 1}: cần ${isCostVoucher ? '' : 'TK Có và '}số tiền.`);
    if (isCostVoucher && cleanCosts.length === 0) return setErr('Chưa nhập chi phí mua.');
    const body = {
      voucher_type: props.type,
      voucher_no: head.voucher_no.trim() || null,
      voucher_date: head.voucher_date,
      posting_date: head.posting_date || head.voucher_date,
      partner_id: head.partner_id,
      partner_name: head.partner_name || null,
      partner_address: head.partner_address || null,
      contact_person: head.contact_person || null,
      description: head.description || null,
      header_account: head.header_account,
      invoice_series: invoiceLater ? null : head.invoice_series || null,
      invoice_no: invoiceLater ? null : head.invoice_no || null,
      invoice_date: invoiceLater ? null : head.invoice_date,
      invoice_later: invoiceLater,
      delivery: isDelivery, recovery: canRecover && head.recovery, redeliver: def.code === 'TM' && head.redeliver,
      due_date: head.due_date,
      order_id: head.order_id,
      salesperson_id: def.side === 'sale' ? head.salesperson_id : null,
      contract_id: contractKind ? head.contract_id : null,
      production_order_id: (props.type === 'XK' && !isDelivery) || props.type === 'NK' ? head.production_order_id : null,
      maintenance_order_id: (props.type === 'XK' && !isDelivery) || props.type === 'NK' || props.type === 'MH' ? head.maintenance_order_id ?? null : null,
      service_ticket_id: props.type === 'XK' || props.type === 'HD' ? head.service_ticket_id ?? null : null,
      price_only: (props.type === 'TL' || props.type === 'CP') && head.price_only,
      attachments_count: head.attachments_count ?? 0,
      currency: def.allowFx ? head.currency : 'VND',
      exchange_rate: rate,
      cost_method: hasCosts ? head.cost_method : null,
      is_import: isImport,
      customs_no: isImport || customsDoc ? head.customs_no.trim() || null : null,
      customs_date: isImport || customsDoc ? head.customs_date : null,
      customs_type: (isImport && moduleOn('customs')) || customsDoc ? head.customs_type.trim().toUpperCase() || null : null,
      customs_rate: isImport ? head.customs_rate : null,
      costs: hasCosts ? cleanCosts.map((c) => ({
        description: c.description || null, account: isCostVoucher ? null : c.account, partner_id: isCostVoucher ? null : c.partner_id,
        amount: c.amount, vat_rate: isCostVoucher ? c.vat_rate ?? null : null, in_currency: !isCostVoucher && isForeign && !!c.in_currency,
      })) : null,
      post: postIt,
      lines: clean.map((l) => ({
        item_id: l.item_id, warehouse_id: itemOf(l.item_id)?.item_type === 'service' ? null : l.warehouse_id ?? defaultWh, to_warehouse_id: def.move === 'transfer' ? l.to_warehouse_id : null,
        ...(binLine(l) ? { bin_id: l.bin_id ?? null, to_bin_id: def.move === 'transfer' ? l.to_bin_id ?? null : null } : {}),
        description: l.description || null, quantity: l.quantity ?? 0, unit_price: def.hasPrice ? l.unit_price ?? 0 : null, uom: l.uom ?? null,
        discount_rate: l.discount_rate, discount_amount: (l.discount_rate ?? 0) > 0 ? null : l.discount_amount,
        vat_rate: def.hasVat ? l.vat_rate : null, account: l.account || null, job_id: l.job_id, stat_code_id: l.stat_code_id ?? null, expense_item_id: l.expense_item_id ?? null, order_line_id: l.order_line_id,
        source_line_id: l.source_line_id ?? null, source_opening_id: l.source_opening_id ?? null,
        ...(def.code === 'HD' && l.delivery_line_id ? { delivery_line_id: l.delivery_line_id } : {}),
        ...(lotInput(itemOf(l.item_id)) ? { lot_no: l.lot_no || null, expiry_date: l.expiry_date || null } : {}),
        ...(serialLine(l) ? { serials: l.serials ?? [] } : {}),
        ...(def.code === 'HD' ? { promotion_id: l.promotion_id ?? null } : {}),
        ...(hasSaleTax ? { excise_rate: l.excise_rate ?? null, excise_tax: l.excise_tax ?? null, export_rate: l.export_rate ?? null, export_tax: l.export_tax ?? null } : {}),
        ...(hasMatTax ? { excise_rate: l.excise_rate ?? null, excise_tax: l.excise_tax ?? null } : {}),
        ...(isImport ? {
          customs_value: l.customs_value ?? null, import_rate: l.import_rate ?? null, import_tax: l.import_tax ?? null, excise_rate: l.excise_rate ?? null,
          excise_tax: l.excise_tax ?? null, env_tax: l.env_tax ?? null, import_vat: l.import_vat ?? null,
        } : {}),
      })),
    };
    setBusy(true);
    try {
      const r = await saveWithPromoOverride((promo_override) => saveWithCreditOverride((credit_override) => {
        const b = { ...body, credit_override, promo_override };
        return props.id === null ? post<SavedWithApproval>('/trade-vouchers', b) : put<SavedWithApproval>(`/trade-vouchers/${props.id}`, b);
      }));
      toast(r.approval?.message ?? (postIt ? 'Đã lưu và ghi sổ.' : 'Đã lưu nháp.'));
      await finishPending(r.id, newFiles);
      props.onSaved(r.id);
      if (thenPrint) printTrade(r.id);
      props.onClose();
      if (isForeign && bookRate && recalcAfter && can('voucher.post')) openFxBookRecalc(recalcFrom(body.posting_date ?? isoToday(), origPosting));
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
        e.preventDefault();
        if (!busy) save(can('voucher.post'));
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  });

  const isTransfer = def.move === 'transfer';
  // Chi phí mua hàng / giảm giá hàng mua: dòng luôn hạch toán vào TK của dòng nhập gốc (máy chủ tự lấy) — không hiện ô TK Nợ.
  const showAcc = def.side !== 'stock' && !isCostVoucher;
  const title = `${props.id === null ? 'Thêm' : 'Sửa'} ${isDelivery ? 'phiếu giao hàng' : def.title.toLowerCase()}${head.service_ticket_no ? ` — theo phiếu dịch vụ ${head.service_ticket_no}` : ''}`;
  const partnerLabel = isCostVoucher ? 'Nhà cung cấp dịch vụ' : def.side === 'sale' || isDelivery ? 'Khách hàng' : def.side === 'purchase' ? 'Nhà cung cấp' : 'Đối tượng';

  return (
    <Dialog
      title={
        <>
          {title}
          {status && <span className={'badge ' + (status === 'posted' ? 'badge-ok' : 'badge-warn')} style={{ marginLeft: 10 }}>{status === 'posted' ? 'Đã ghi sổ' : 'Nháp'}</span>}
          {head.order_no && <span className="badge" style={{ marginLeft: 8 }}>Từ đơn {head.order_no}</span>}
        </>
      }
      onClose={props.onClose}
      width="min(1320px, calc(97vw / var(--z, 1)))"
      bodyClass="voucher-body"
      footer={
        <>
          {err && <div className="form-error grow">{err}</div>}
          {!err && <span className="muted small grow">Ctrl+S: lưu và ghi sổ · Esc: đóng · {def.hasPrice ? 'giá vốn' : 'đơn giá xuất'} tính theo phương pháp tính giá của mặt hàng khi ghi sổ</span>}
          <button className="btn" onClick={props.onClose}>Đóng</button>
          <button className="btn" disabled={busy} onClick={() => save(false)}><Save size={15} /> Lưu nháp</button>
          {can('voucher.post') && (
            <>
              <button className="btn" disabled={busy} onClick={() => save(true, true)}><Printer size={15} /> Ghi sổ và in</button>
              <button className="btn btn-primary" disabled={busy} onClick={() => save(true)}><BookCheck size={15} /> Lưu và ghi sổ</button>
            </>
          )}
        </>
      }
    >
      {props.type === 'HD' && <CreditNotice partnerId={head.partner_id} amount={vnd.net + vnd.vat} voucherId={props.id} sourceOrderId={head.order_id} />}
      {(def.code === 'MH' || isCostVoucher) && <RiskNotice partnerId={head.partner_id} />}
      <div className="voucher-head">
        <div className="form-grid">
          <label className="fld">
            <span>{partnerLabel}</span>
            <Combo value={head.partner_id ? String(head.partner_id) : null} options={partnerOpts} onChange={pickPartner} placeholder="Gõ mã hoặc tên…" allowClear dropdownWidth={460} autoFocus={props.id === null && def.side !== 'stock'} />
          </label>
          <label className="fld span2">
            <span>Tên {partnerLabel.toLowerCase()}</span>
            <input className="inp" value={head.partner_name} onChange={(e) => setHead({ ...head, partner_name: e.target.value })} />
          </label>
          <label className="fld span2">
            <span>Địa chỉ</span>
            <input className="inp" value={head.partner_address} onChange={(e) => setHead({ ...head, partner_address: e.target.value })} />
          </label>
          <label className="fld">
            <span>{def.side === 'sale' ? 'Người mua hàng' : def.side === 'purchase' ? 'Người giao hàng' : 'Người giao / nhận'}</span>
            <input className="inp" value={head.contact_person} onChange={(e) => setHead({ ...head, contact_person: e.target.value })} />
          </label>
          <label className="fld span2">
            <span>Diễn giải</span>
            <input className="inp" value={head.description} onChange={(e) => setHead({ ...head, description: e.target.value })} />
          </label>
          {def.headerLabel && (
            <label className="fld">
              <span>{def.headerLabel}</span>
              <Combo value={head.header_account} options={headerAccOpts} onChange={(v) => setHead({ ...head, header_account: v })} showValue dropdownWidth={380} />
              <small className="muted">{accName(head.header_account)}</small>
            </label>
          )}
          {invoiceLater && (
            <div className="fld span2">
              <span>Hoá đơn</span>
              {head.receipt_label
                ? <b className="badge badge-ok" title="Sửa / xoá hoá đơn mua này: xoá lần nhận hoá đơn ở Mua hàng › Nhận hoá đơn trước">Đã nhận hoá đơn {head.receipt_label}</b>
                : <span className="badge badge-warn" title="Khi hoá đơn về: Mua hàng › Nhận hoá đơn — ghi số hoá đơn và thuế GTGT">Chưa nhận hoá đơn — thuế GTGT ghi khi nhận</span>}
            </div>
          )}
          {def.hasVat && !invoiceLater && (
            <>
              <label className="fld">
                <span>Ký hiệu hoá đơn</span>
                <input className="inp" value={head.invoice_series} placeholder="VD: 1C26TAA" onChange={(e) => setHead({ ...head, invoice_series: e.target.value })} />
              </label>
              <label className="fld">
                <span>Số hoá đơn</span>
                <input className="inp" value={head.invoice_no} onChange={(e) => setHead({ ...head, invoice_no: e.target.value })} />
              </label>
              <label className="fld">
                <span>Ngày hoá đơn</span>
                <DateInput value={head.invoice_date} onChange={(v) => setHead({ ...head, invoice_date: v })} />
              </label>
            </>
          )}
          {((isImport && moduleOn('customs')) || customsDoc) && (
            <label className="fld" title="Mã loại hình trên tờ khai hải quan: dùng lập báo cáo quyết toán nhập - xuất - tồn (Giá thành › Quyết toán hải quan)">
              <span>Mã loại hình</span>
              <input className="inp" list="customs-types" value={head.customs_type} maxLength={3} placeholder={customsTypes[0]?.code ?? 'E31'} data-testid="te-customs-type"
                onChange={(e) => setHead({ ...head, customs_type: e.target.value.toUpperCase() })} />
              <datalist id="customs-types">{customsTypes.map((t) => <option key={t.code} value={t.code}>{t.name}</option>)}</datalist>
            </label>
          )}
          {customsDoc && (
            <>
              <label className="fld">
                <span>Số tờ khai</span>
                <input className="inp" value={head.customs_no} maxLength={50} onChange={(e) => setHead({ ...head, customs_no: e.target.value })} data-testid="te-customs-no" />
              </label>
              <label className="fld">
                <span>Ngày tờ khai</span>
                <DateInput value={head.customs_date} onChange={(v) => setHead({ ...head, customs_date: v })} />
              </label>
            </>
          )}
          {isImport && (
            <>
              <label className="fld">
                <span>Số tờ khai hải quan</span>
                <input className="inp" value={head.customs_no} onChange={(e) => setHead({ ...head, customs_no: e.target.value })} />
              </label>
              <label className="fld">
                <span>Ngày tờ khai</span>
                <DateInput value={head.customs_date} onChange={(v) => setHead({ ...head, customs_date: v })} />
              </label>
              <label className="fld" title="Tỷ giá hải quan dùng tính thuế khâu nhập khẩu; để trống = tỷ giá chứng từ">
                <span>Tỷ giá tính thuế</span>
                <MoneyInput value={head.customs_rate} decimals={2} placeholder={fmtMoney(rate, 2)} onChange={(v) => setHead({ ...head, customs_rate: v })} />
              </label>
            </>
          )}
          {def.side === 'sale' && (
            <label className="fld">
              <span>NV bán hàng</span>
              <Combo value={head.salesperson_id ? String(head.salesperson_id) : null} options={staffOpts} allowClear dropdownWidth={360}
                onChange={(v) => setHead({ ...head, salesperson_id: v ? Number(v) : null })} />
            </label>
          )}
          {moduleOn('production') && (props.type === 'XK' && !isDelivery || props.type === 'NK') && (
            <label className="fld" title="Phiếu xuất NVL / nhập lại NVL thừa theo lệnh sản xuất: theo dõi NVL đã xuất so với định mức của lệnh">
              <span>Lệnh sản xuất</span>
              <ProductionOrderCombo value={head.production_order_id} onChange={(v) => setHead((h) => ({ ...h, production_order_id: v }))} />
            </label>
          )}
          {canRecover && (
            <label className="fld fld-check" title="Hàng nhập là phụ phẩm, phế liệu từ sản xuất: giá trị trừ vào chi phí nguyên vật liệu của lệnh, vụ việc khi tính giá thành; không tính là thành phẩm">
              <input type="checkbox" data-testid="trade-recovery" checked={head.recovery} onChange={(e) => setHead((h) => ({ ...h, recovery: e.target.checked }))} /> Thu hồi phụ phẩm, phế liệu
            </label>
          )}
          {moduleOn('maintenance') && ((props.type === 'XK' && !isDelivery) || props.type === 'NK' || props.type === 'MH') && (
            <label className="fld" title="Chi phí bảo trì thiết bị: phiếu xuất vật tư (Nợ TK tập hợp của lệnh), nhập lại vật tư thừa, hoá đơn mua dịch vụ sửa chữa theo lệnh bảo trì">
              <span>Lệnh bảo trì</span>
              <MaintenanceOrderCombo value={head.maintenance_order_id} onChange={(v) => setHead((h) => ({ ...h, maintenance_order_id: v }))} />
            </label>
          )}
          {contractKind && moduleOn('contracts') && (
            <label className="fld" title="Chứng từ thuộc hợp đồng: theo dõi giá trị đã thực hiện, đã thu / trả ở màn Hợp đồng">
              <span>Hợp đồng</span>
              <ContractCombo kind={contractKind} partnerId={head.partner_id} value={head.contract_id} onChange={(v) => setHead((h) => ({ ...h, contract_id: v }))} />
            </label>
          )}
          {def.side !== 'stock' && (
            <label className="fld">
              <span>Hạn thanh toán</span>
              <DateInput value={head.due_date} onChange={(v) => setHead({ ...head, due_date: v })} />
            </label>
          )}
        </div>

        <div className="voucher-side">
          <label className="fld">
            <span>Số chứng từ</span>
            <input className="inp" value={head.voucher_no} placeholder={nextNo ? `${nextNo} (tự cấp)` : 'Tự cấp khi lưu'} onChange={(e) => setHead({ ...head, voucher_no: e.target.value })} />
          </label>
          <label className="fld">
            <span>Ngày chứng từ</span>
            <DateInput value={head.voucher_date} onChange={(v) => setHead((h) => ({ ...h, voucher_date: v, posting_date: h.posting_date === h.voucher_date ? v : h.posting_date }))} />
          </label>
          <label className="fld">
            <span>Ngày hạch toán</span>
            <DateInput value={head.posting_date} onChange={(v) => setHead({ ...head, posting_date: v })} />
          </label>
          {def.allowFx && (
            <div className="fx-row">
              <label className="fld">
                <span>Loại tiền</span>
                <Combo value={head.currency} options={currencyOpts} onChange={(v) => { setRateTouched(false); setHead({ ...head, currency: v ?? 'VND' }); }} showValue dropdownWidth={220} />
              </label>
              <label className="fld">
                <span>Tỷ giá</span>
                <MoneyInput value={head.exchange_rate} decimals={2} disabled={!isForeign} onChange={(v) => { setRateTouched(true); setHead({ ...head, exchange_rate: v }); }} />
              </label>
            </div>
          )}
          {def.code === 'TL' && (
            <label className="fld fld-check" title="Hoá đơn điều chỉnh giảm giá / chiết khấu sau bán: không nhập lại kho, không đảo giá vốn; ghi Nợ 5213, giảm thuế GTGT đầu ra">
              <input type="checkbox" checked={head.price_only} onChange={(e) => setHead({ ...head, price_only: e.target.checked })} /> Chỉ giảm giá (không trả hàng)
            </label>
          )}
          {def.code === 'CP' && (
            <label className="fld fld-check" title="Hoá đơn điều chỉnh giảm giá của nhà cung cấp cho hàng đã nhập: giảm giá trị kho phần còn tồn, giảm giá vốn phần đã bán; Nợ 331, giảm thuế GTGT đầu vào">
              <input type="checkbox" checked={head.price_only} onChange={(e) => setHead({ ...head, price_only: e.target.checked })} /> Giảm giá hàng mua (nhà cung cấp giảm giá)
            </label>
          )}
          {def.code === 'MH' && (
            <label className="fld fld-check" title="Hàng nhập khẩu theo tờ khai hải quan: thuế nhập khẩu, TTĐB, bảo vệ môi trường vào giá kho; thuế GTGT hàng nhập khẩu Nợ 1331 / Có 33312">
              <input type="checkbox" checked={head.is_import} onChange={(e) => setHead({ ...head, is_import: e.target.checked })} /> Hàng nhập khẩu (tờ khai hải quan)
            </label>
          )}
          {def.code === 'TM' && (
            <label className="fld fld-check" title="Nhà cung cấp sẽ giao hàng thay thế: số trả lại trừ vào Đã nhận / Đã lập HĐ của đơn mua (dòng chọn từ hoá đơn mua lập theo đơn), đơn mở lại phần còn phải nhận để lập hoá đơn mua cho hàng giao bù. Không tích: đơn mua giữ nguyên.">
              <input type="checkbox" data-testid="trade-redeliver" checked={head.redeliver} onChange={(e) => setHead((h) => ({ ...h, redeliver: e.target.checked }))} /> Nhà cung cấp giao bù
            </label>
          )}
          {def.code === 'MH' && !head.is_import && (
            <label className="fld fld-check" title="Hàng về trước, hoá đơn về sau: ghi kho / công nợ tiền hàng, chưa thuế GTGT. Khi hoá đơn về: Mua hàng › Nhận hoá đơn (ghi số hoá đơn, thuế GTGT đầu vào đúng kỳ)">
              <input type="checkbox" checked={head.invoice_later} disabled={!!head.receipt_label}
                onChange={(e) => {
                  const on = e.target.checked;
                  setHead({ ...head, invoice_later: on, currency: on ? 'VND' : head.currency, exchange_rate: on ? 1 : head.exchange_rate });
                  // Bỏ đánh dấu: thuế suất lấy lại theo mặt hàng.
                  if (!on) setLines((ls) => ls.map((l) => (l.item_id && (l.vat_rate === null || l.vat_rate === undefined) ? { ...l, vat_rate: itemOf(l.item_id)?.vat_rate ?? null } : l)));
                }} /> Hàng về chưa có hoá đơn
            </label>
          )}
          <label className="fld">
            <span>{isTransfer ? 'Kho xuất mặc định' : 'Kho mặc định cho dòng mới'}</span>
            <Combo value={defaultWh ? String(defaultWh) : null} options={whOpts} onChange={(v) => setDefaultWh(v ? Number(v) : null)} dropdownWidth={300} />
          </label>
        </div>
      </div>

      <div className="lines">
        <table className="lines-table trade-lines">
          <thead>
            <tr>
              <th style={{ width: 32 }}>#</th>
              <th style={{ width: 210 }}>Mặt hàng</th>
              <th style={{ width: 110 }}>{isTransfer ? 'Kho xuất' : 'Kho'}</th>
              {isTransfer && <th style={{ width: 110 }}>Kho nhận</th>}
              <th style={{ width: 96 }} className="num">Số lượng</th>
              {isCostVoucher && <th style={{ width: 124 }} className="num" title="Phân bổ khi lưu">{purchaseAllowance ? 'Giảm giá phân bổ' : 'Chi phí phân bổ'}</th>}
              {def.hasPrice && <th style={{ width: 118 }} className="num">Đơn giá{isForeign ? ` (${head.currency})` : ''}</th>}
              {def.hasPrice && <th style={{ width: 124 }} className="num">Thành tiền{isForeign ? ` (${head.currency})` : ''}</th>}
              {def.hasPrice && def.code !== 'NK' && <th style={{ width: 64 }} className="num">CK %</th>}
              {def.hasPrice && def.code !== 'NK' && <th style={{ width: 108 }} className="num">Tiền CK</th>}
              {def.hasVat && <th style={{ width: 84 }}>Thuế</th>}
              {def.hasVat && <th style={{ width: 104 }} className="num">Tiền thuế</th>}
              {!def.hasPrice && !isCostVoucher && <th style={{ width: 124 }} className="num">Giá vốn</th>}
              {showAcc && <th style={{ width: 96 }}>{def.side === 'sale' ? 'TK doanh thu' : 'TK Nợ'}</th>}
              <th style={{ minWidth: 170 }}>Diễn giải</th>
              <th style={{ width: 110 }}>Vụ việc</th>
              {showStat && <th style={{ width: 130 }}>Mã thống kê</th>}
              {showExpense && <th style={{ width: 130 }}>Khoản mục phí</th>}
              <th style={{ width: 32 }} />
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => {
              const it = itemOf(l.item_id);
              const isService = it?.item_type === 'service';
              const wh = isService ? null : l.warehouse_id ?? defaultWh;
              const stock = l.item_id && wh ? onHand.get(`${l.item_id}:${wh}`) ?? 0 : null;
              const short = (def.move === 'out' || def.move === 'transfer') && stock !== null && baseQty(l) > stock && status !== 'posted' && !l.delivery_line_id;
              const units = unitsOf(l.item_id);
              // Dòng theo dòng nguồn (trả lại, lô đích danh, chi phí mua về sau) giữ đơn vị cơ bản.
              const canUom = units.length > 0 && !isCostVoucher && !l.source_line_id && !l.source_opening_id;
              const c = calc[i];
              return (
                <tr key={i}>
                  <td className="muted center">{i + 1}</td>
                  <td>
                    <Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} onChange={(v) => pickItem(i, v)} placeholder="Mã hoặc tên hàng…" dropdownWidth={460} showValue disabled={isCostVoucher} />
                    <div className="acc-hint" title={it?.name}>{it ? `${it.name} · ${it.unit}` : ''}{l.promotion_code ? <b> · KM {l.promotion_code}</b> : null}</div>
                    {l.source_line_id && !needsLot(it) && <div className="acc-hint src-hint">Từ {l.source_voucher_no ?? 'chứng từ gốc'}</div>}
                    {serialLine(l) && (() => {
                      const n = (l.serials ?? []).length;
                      return (
                        <button type="button" className={'link-btn small serial-btn ' + (n === baseQty(l) ? 'link' : 'text-err')} onClick={() => setSerialOf(i)}
                          title={(l.serials ?? []).join(', ') || 'Chưa ghi serial'}>Serial {n}/{baseQty(l)}</button>
                      );
                    })()}
                    {l.delivery_line_id && <div className="acc-hint src-hint" title="Hàng đã xuất ở phiếu giao — hoá đơn không xuất kho lại, giá vốn ghi Có 157">Từ phiếu giao {l.delivery_voucher_no ?? ''}</div>}
                    {lotInput(it) && (
                      <div className="lot-pick" style={{ display: 'flex', gap: 4 }}>
                        <input className="inp" style={{ width: 110 }} value={l.lot_no ?? ''} maxLength={60} aria-label={`Số lô dòng ${i + 1}`}
                          placeholder={it?.track_lot && def.code !== 'TL' ? 'Số lô (trống = tự sinh)' : 'Số lô'}
                          title={def.code === 'TL' ? 'Hàng bán trả lại lấy số lô, hạn dùng của lô đã bán' : it?.track_lot ? 'Để trống: tự sinh số lô theo mẫu ở Tuỳ chọn đơn vị khi lưu' : undefined}
                          onChange={(e) => setLine(i, { lot_no: e.target.value })} />
                        {it?.track_expiry && (
                          <span style={{ width: 130 }} title="Hạn dùng của lô"><DateInput value={l.expiry_date ? l.expiry_date.slice(0, 10) : null} onChange={(v) => setLine(i, { expiry_date: v })} /></span>
                        )}
                      </div>
                    )}
                    {needsLot(it) && l.source_expiry_date && <div className={'acc-hint' + (l.source_expiry_date.slice(0, 10) < (head.posting_date ?? head.voucher_date ?? '') ? ' text-err' : '')}>HSD lô {fmtDate(l.source_expiry_date)}</div>}
                    {needsLot(it) && (
                      <div className="lot-pick">
                        <Combo value={lotKey(l)} options={lotOpts(l.item_id, wh, l)} placeholder={isTransfer ? 'Chọn lô chuyển…' : 'Chọn lô xuất…'} dropdownWidth={420} showValue
                          onChange={(v) => setLine(i, {
                            source_line_id: v?.startsWith('L') ? Number(v.slice(1)) : null,
                            source_opening_id: v?.startsWith('O') ? Number(v.slice(1)) : null,
                            source_voucher_no: v ? lotOpts(l.item_id, wh).find((o) => o.value === v)?.code ?? null : null,
                            source_expiry_date: v ? (lots.get(l.item_id ?? 0) ?? []).find((t) => (t.source_line_id ? `L${t.source_line_id}` : `O${t.source_opening_id}`) === v)?.expiry_date ?? null : null,
                          })} />
                      </div>
                    )}
                  </td>
                  <td>
                    {isService ? <span className="muted small">Dịch vụ</span> : (
                      <>
                        <Combo value={wh && !priceOnly ? String(wh) : null} options={whOpts} onChange={(v) => setLine(i, { warehouse_id: v ? Number(v) : null, bin_id: suggestBin(l.item_id, v ? Number(v) : null) })} showValue dropdownWidth={300}
                          disabled={isCostVoucher || priceOnly || !!l.delivery_line_id} placeholder={priceOnly ? 'Không theo kho' : undefined} />
                        {stock !== null && <div className={'acc-hint' + (short ? ' text-err' : '')}>Tồn: {fmtMoney(stock, Number.isInteger(stock) ? 0 : 3)}</div>}
                        {binLine(l) && wh && (whOf(wh)?.bin_count ?? 0) > 0 && (
                          <div className="bin-pick" title={def.move === 'in' ? 'Vị trí để hàng (ngăn / kệ)' : 'Vị trí lấy hàng (ngăn / kệ)'}>
                            <Combo value={l.bin_id ? String(l.bin_id) : null} options={binOpts(wh, l.item_id, l.bin_id)} onChange={(v) => setLine(i, { bin_id: v ? Number(v) : null })}
                              showValue allowClear dropdownWidth={300} placeholder={whOf(wh)?.require_bin ? 'Vị trí (bắt buộc)…' : 'Vị trí…'} />
                            {overCapacity(l.bin_id, l) !== null && def.move === 'in' && (
                              <div className="acc-hint text-err">Vị trí còn trống {fmtMoney(overCapacity(l.bin_id, l)!, 3)} — vượt sức chứa</div>
                            )}
                            {canSplitBins(l, wh) && (
                              <button type="button" className="link-btn small text-err" onClick={() => splitBins(i, wh)}
                                title="Vị trí đang chọn không đủ hàng: tách dòng lấy hàng từ các vị trí còn hàng (nhiều nhất trước)">
                                Vị trí còn {fmtMoney(binStock.get(`${l.item_id}:${l.bin_id}`) ?? 0, 3)} — chia theo vị trí
                              </button>
                            )}
                          </div>
                        )}
                      </>
                    )}
                  </td>
                  {isTransfer && (
                    <td>
                      <Combo value={l.to_warehouse_id ? String(l.to_warehouse_id) : null} options={whOpts} onChange={(v) => setLine(i, { to_warehouse_id: v ? Number(v) : null, to_bin_id: suggestBin(l.item_id, v ? Number(v) : null, true) })} showValue dropdownWidth={300} />
                      {binLine(l) && l.to_warehouse_id && (whOf(l.to_warehouse_id)?.bin_count ?? 0) > 0 && (
                        <div className="bin-pick" title="Vị trí để hàng ở kho nhận">
                          <Combo value={l.to_bin_id ? String(l.to_bin_id) : null} options={binOpts(l.to_warehouse_id, l.item_id, l.to_bin_id)} onChange={(v) => setLine(i, { to_bin_id: v ? Number(v) : null })}
                            showValue allowClear dropdownWidth={300} placeholder={whOf(l.to_warehouse_id)?.require_bin ? 'Vị trí (bắt buộc)…' : 'Vị trí…'} />
                          {overCapacity(l.to_bin_id, l) !== null && (
                            <div className="acc-hint text-err">Vị trí còn trống {fmtMoney(overCapacity(l.to_bin_id, l)!, 3)} — vượt sức chứa</div>
                          )}
                        </div>
                      )}
                    </td>
                  )}
                  <td>{isCostVoucher
                    ? <div className="num cell-calc">{fmtMoney(l.quantity, 3)}</div>
                    : <MoneyInput value={l.quantity} decimals={3} onChange={(v) => setQty(i, v)} />}
                    {canUom && it && (
                      <select className="inp inp-uom" value={l.uom ?? ''} aria-label={`Đơn vị tính dòng ${i + 1}`} onChange={(e) => setUom(i, e.target.value || null)}
                        title={l.uom ? `1 ${l.uom} = ${fmtMoney(Number(l.uom_factor), 6)} ${it.unit} — kho ghi ${fmtMoney(baseQty(l), 3)} ${it.unit}` : 'Đơn vị cơ bản'}>
                        <option value="">{it.unit}</option>
                        {units.map((u) => <option key={u.unit} value={u.unit} title={`1 ${u.unit} = ${fmtMoney(Number(u.factor), 6)} ${it.unit}`}>{u.unit}</option>)}
                      </select>
                    )}
                    {!canUom && l.uom && <div className="acc-hint">{l.uom}</div>}</td>
                  {def.hasPrice && (
                    <td>
                      <MoneyInput value={l.unit_price} decimals={2} onChange={(v) => setLine(i, { unit_price: v, auto_price: false, price_list_code: null })} />
                      {l.price_list_code && <div className="acc-hint" title="Giá lấy từ bảng giá">Bảng giá {l.price_list_code}</div>}
                    </td>
                  )}
                  {isCostVoucher && (
                    <td className="num cell-calc">
                      {l.extra_cost ? fmtMoney(l.extra_cost) : <span className="muted">—</span>}
                      {!!l.expensed_cost && (
                        <div className="acc-hint" title={`${l.returned_qty
                          ? `Đã xuất ${fmtMoney((l.sold_qty ?? 0) - l.returned_qty, 3)}, đã trả lại nhà cung cấp ${fmtMoney(l.returned_qty, 3)}`
                          : `Đã xuất ${fmtMoney(l.sold_qty ?? 0, 3)}`} trước chứng từ: phần chi phí của số hàng này hạch toán thẳng vào giá vốn`}>
                          vào giá vốn {fmtMoney(l.expensed_cost)}
                        </div>
                      )}
                    </td>
                  )}
                  {def.hasPrice && <td className="num cell-calc">{fm(c.amount)}{hasCosts && !!l.extra_cost && <div className="acc-hint" title="Chi phí mua phân bổ vào giá nhập (VND)">+ CP {fmtMoney(l.extra_cost)}</div>}</td>}
                  {def.hasPrice && def.code !== 'NK' && <td><MoneyInput value={l.discount_rate} decimals={2} onChange={(v) => setLine(i, { discount_rate: v })} /></td>}
                  {def.hasPrice && def.code !== 'NK' && (
                    <td>
                      {(l.discount_rate ?? 0) > 0
                        ? <div className="num cell-calc">{fm(c.discount)}</div>
                        : <MoneyInput value={l.discount_amount} decimals={decimals} onChange={(v) => setLine(i, { discount_amount: v })} />}
                    </td>
                  )}
                  {def.hasVat && (
                    <td>
                      {invoiceLater
                        ? <span className="muted small" title="Thuế GTGT ghi khi nhận hoá đơn">khi nhận HĐ</span>
                        : <Combo value={l.vat_rate === null || l.vat_rate === undefined ? null : String(Number(l.vat_rate))} options={VAT_OPTS} onChange={(v) => setLine(i, { vat_rate: v === null ? null : Number(v) })} allowClear placeholder="KCT" dropdownWidth={140} />}
                    </td>
                  )}
                  {def.hasVat && <td className="num cell-calc">{fm(c.vat)}</td>}
                  {!def.hasPrice && !isCostVoucher && <td className="num cell-calc muted" title="Tính theo phương pháp tính giá của mặt hàng khi ghi sổ">{l.cost_amount ? fmtMoney(l.cost_amount) : '—'}</td>}
                  {showAcc && (
                    <td>
                      <Combo value={l.account} options={lineAccOpts} onChange={(v) => setLine(i, { account: v })} showValue allowClear placeholder="Tự động" dropdownWidth={380} />
                    </td>
                  )}
                  <td><input className="inp" value={l.description ?? ''} placeholder={head.description || 'Diễn giải'} onChange={(e) => setLine(i, { description: e.target.value })} /></td>
                  <td><Combo value={l.job_id ? String(l.job_id) : null} options={jobOpts} onChange={(v) => setLine(i, { job_id: v ? Number(v) : null })} allowClear dropdownWidth={360} showValue /></td>
                  {showStat && (
                    <td><Combo value={l.stat_code_id ? String(l.stat_code_id) : null} options={statOpts} onChange={(v) => setLine(i, { stat_code_id: v ? Number(v) : null })} allowClear dropdownWidth={360} showValue /></td>
                  )}
                  {showExpense && (
                    <td><Combo value={l.expense_item_id ? String(l.expense_item_id) : null} options={expenseOpts} onChange={(v) => setLine(i, { expense_item_id: v ? Number(v) : null })} allowClear dropdownWidth={360} showValue /></td>
                  )}
                  <td>
                    <button className="icon-btn" title="Xoá dòng" disabled={lines.length === 1} onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}>
                      <Trash2 size={15} />
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>
          <tfoot>
            <tr>
              <td colSpan={isTransfer ? 4 : 3}>
                {!isCostVoucher && <button className="btn btn-sm" onClick={() => setLines((ls) => [...ls, emptyLine(defaultWh)])}><Plus size={14} /> Thêm dòng</button>}
                {def.code === 'HD' && moduleOn('pricing') && <button className="btn btn-sm" style={{ marginLeft: 6 }} title="Tính chiết khấu / hàng tặng theo chương trình khuyến mại đang áp dụng" onClick={applyPromotions}><BadgePercent size={14} /> Áp khuyến mại</button>}
                {def.code === 'HD' && moduleOn('orders') && (
                  <button className="btn btn-sm" style={{ marginLeft: 6 }} title="Hàng đã giao (phiếu giao hàng) chưa xuất hoá đơn của khách hàng" onClick={() => {
                    if (!head.partner_id) return setErr('Hãy chọn khách hàng trước.');
                    setErr('');
                    setDeliveryPick(true);
                  }}><Truck size={14} /> Lấy từ phiếu giao</button>
                )}
                {def.sourceFrom && (
                  <button className="btn btn-sm" style={{ marginLeft: 6 }} onClick={() => {
                    if (!isCostVoucher && !head.partner_id) return setErr(`Hãy chọn ${partnerLabel.toLowerCase()} trước.`);
                    setErr('');
                    setPicker(true);
                  }}><FileInput size={14} /> Lấy từ {def.sourceFrom}</button>
                )}
              </td>
              <td className="num"><b>{mixedUnits ? '' : fmtMoney(totalQty, Number.isInteger(totalQty) ? 0 : 3)}</b></td>
              {def.hasPrice && <td />}
              {def.hasPrice && <td className="num"><b>{fm(totals.amount)}</b></td>}
              {def.hasPrice && def.code !== 'NK' && <td />}
              {def.hasPrice && def.code !== 'NK' && <td className="num"><b>{fm(totals.discount)}</b></td>}
              {def.hasVat && <td />}
              {def.hasVat && <td className="num"><b>{fm(totals.vat)}</b></td>}
              {isCostVoucher && <td className="num"><b>{fmtMoney(lines.reduce((s, l) => s + (l.extra_cost ?? 0), 0))}</b></td>}
              <td colSpan={(def.hasPrice || isCostVoucher ? 0 : 1) + (showAcc ? 1 : 0) + (showStat ? 1 : 0) + (showExpense ? 1 : 0) + 3} />
            </tr>
          </tfoot>
        </table>
      </div>

      {isImport && (
        <div className="trade-costs import-taxes">
          <div className="trade-costs-head">
            <b>Thuế khâu nhập khẩu (VND)</b>
            <span className="muted small">Theo tờ khai hải quan — ô để trống phần mềm tự tính (số mờ), ghi tay khi tờ khai khác. NK, TTĐB, BVMT cộng vào giá kho;
              GTGT hàng nhập khẩu được khấu trừ (Nợ 1331 / Có 33312).</span>
          </div>
          <table className="lines-table costs-table">
            <thead>
              <tr>
                <th style={{ width: 32 }}>#</th>
                <th style={{ minWidth: 180 }}>Mặt hàng</th>
                <th style={{ width: 140 }} className="num">Trị giá tính thuế</th>
                <th style={{ width: 72 }} className="num">TS NK %</th>
                <th style={{ width: 120 }} className="num">Thuế NK</th>
                <th style={{ width: 72 }} className="num">TS TTĐB %</th>
                <th style={{ width: 120 }} className="num">Thuế TTĐB</th>
                <th style={{ width: 110 }} className="num">Thuế BVMT</th>
                <th style={{ width: 64 }} className="num">TS GTGT</th>
                <th style={{ width: 120 }} className="num">Thuế GTGT NK</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((l, i) => {
                const x = imports[i];
                if (!x) return null;
                const it = itemOf(l.item_id);
                return (
                  <tr key={i}>
                    <td className="muted center">{i + 1}</td>
                    <td><div className="acc-hint" style={{ fontSize: 13 }} title={it?.name}>{it ? `${it.code} — ${it.name}` : ''}</div></td>
                    <td><MoneyInput value={l.customs_value} placeholder={fmtMoney(x.customs)} onChange={(v) => setImport(i, { customs_value: v })} /></td>
                    <td><MoneyInput value={l.import_rate} decimals={2} onChange={(v) => setImport(i, { import_rate: v })} /></td>
                    <td><MoneyInput value={l.import_tax} placeholder={fmtMoney(x.imp)} onChange={(v) => setImport(i, { import_tax: v })} /></td>
                    <td><MoneyInput value={l.excise_rate} decimals={2} onChange={(v) => setImport(i, { excise_rate: v })} /></td>
                    <td><MoneyInput value={l.excise_tax} placeholder={fmtMoney(x.exc)} onChange={(v) => setImport(i, { excise_tax: v })} /></td>
                    <td><MoneyInput value={l.env_tax} onChange={(v) => setImport(i, { env_tax: v })} /></td>
                    <td className="num cell-calc">{l.vat_rate === null || l.vat_rate === undefined ? 'KCT' : `${l.vat_rate}%`}</td>
                    <td><MoneyInput value={l.import_vat} placeholder={fmtMoney(x.vat)} onChange={(v) => setImport(i, { import_vat: v })} /></td>
                  </tr>
                );
              })}
            </tbody>
            <tfoot>
              <tr>
                <td /><td><b>Cộng</b></td>
                <td className="num"><b>{fmtMoney(importTotals.customs)}</b></td><td />
                <td className="num"><b>{fmtMoney(importTotals.imp)}</b></td><td />
                <td className="num"><b>{fmtMoney(importTotals.exc)}</b></td>
                <td className="num"><b>{fmtMoney(importTotals.env)}</b></td><td />
                <td className="num"><b>{fmtMoney(importTotals.vat)}</b></td>
              </tr>
            </tfoot>
          </table>
        </div>
      )}

      {showSaleTax && (
        <div className="trade-costs sale-taxes">
          <div className="trade-costs-head">
            <b>Thuế TTĐB, thuế xuất khẩu (VND)</b>
            <span className="muted small">Ghi giảm doanh thu (Có 3332 / 3333). TTĐB: giá bán đã gồm thuế — thuế suất trống = theo mặt hàng; hàng thuế suất GTGT 0%
              (xuất khẩu) không chịu TTĐB. Ô số tiền trống = tự tính (số mờ).</span>
          </div>
          <table className="lines-table costs-table">
            <thead>
              <tr>
                <th style={{ width: 32 }}>#</th>
                <th style={{ minWidth: 180 }}>Mặt hàng</th>
                <th style={{ width: 140 }} className="num">Doanh số chưa GTGT</th>
                <th style={{ width: 80 }} className="num">TS TTĐB %</th>
                <th style={{ width: 130 }} className="num">Thuế TTĐB</th>
                <th style={{ width: 140 }} className="num">Giá tính TTĐB</th>
                <th style={{ width: 80 }} className="num">TS XK %</th>
                <th style={{ width: 130 }} className="num">Thuế xuất khẩu</th>
                <th style={{ width: 140 }} className="num">Doanh thu</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((l, i) => {
                const x = saleTaxes[i];
                if (!x) return null;
                const it = itemOf(l.item_id);
                const netVnd = Math.round(calc[i].net * rate);
                return (
                  <tr key={i}>
                    <td className="muted center">{i + 1}</td>
                    <td><div className="acc-hint" style={{ fontSize: 13 }} title={it?.name}>{it ? `${it.code} — ${it.name}` : ''}</div></td>
                    <td className="num cell-calc">{fmtMoney(netVnd)}</td>
                    <td><MoneyInput value={l.excise_rate} decimals={2} placeholder={x.er !== null ? String(x.er) : ''} onChange={(v) => setImport(i, { excise_rate: v })} /></td>
                    <td><MoneyInput value={l.excise_tax} placeholder={fmtMoney(x.excise)} onChange={(v) => setImport(i, { excise_tax: v })} /></td>
                    <td className="num cell-calc">{fmtMoney(netVnd - x.excise)}</td>
                    <td><MoneyInput value={l.export_rate} decimals={2} onChange={(v) => setImport(i, { export_rate: v })} /></td>
                    <td><MoneyInput value={l.export_tax} placeholder={fmtMoney(x.exp)} onChange={(v) => setImport(i, { export_tax: v })} /></td>
                    <td className="num cell-calc">{fmtMoney(netVnd - x.excise - x.exp)}</td>
                  </tr>
                );
              })}
            </tbody>
            <tfoot>
              <tr>
                <td /><td><b>Cộng</b></td><td className="num"><b>{fmtMoney(vnd.net)}</b></td><td />
                <td className="num"><b>{fmtMoney(saleTaxTotals.excise)}</b></td><td /><td />
                <td className="num"><b>{fmtMoney(saleTaxTotals.exp)}</b></td>
                <td className="num"><b>{fmtMoney(vnd.net - saleTaxTotals.excise - saleTaxTotals.exp)}</b></td>
              </tr>
            </tfoot>
          </table>
        </div>
      )}

      {showMatTax && (
        <div className="trade-costs sale-taxes">
          <div className="trade-costs-head">
            <b>TTĐB nguyên liệu (được khấu trừ)</b>
            <span className="muted small">Chỉ ghi khi mua trực tiếp của cơ sở sản xuất hàng chịu TTĐB: thuế đã gồm trong giá mua (không hạch toán riêng), dùng để
              khấu trừ trên tờ khai 01/TTĐB khi bán hàng làm từ nguyên liệu này (theo định mức). Ô số tiền trống = tự tính (số mờ).</span>
          </div>
          <table className="lines-table costs-table">
            <thead>
              <tr>
                <th style={{ width: 32 }}>#</th>
                <th style={{ minWidth: 180 }}>Nguyên liệu</th>
                <th style={{ width: 150 }} className="num">Giá mua chưa GTGT</th>
                <th style={{ width: 90 }} className="num">TS TTĐB %</th>
                <th style={{ width: 140 }} className="num">TTĐB đã trả</th>
                <th style={{ width: 150 }} className="num">Giá tính TTĐB</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((l, i) => {
                const x = matTaxes[i];
                if (!x) return null;
                const it = itemOf(l.item_id);
                const netVnd = Math.round(calc[i].net * rate);
                return (
                  <tr key={i}>
                    <td className="muted center">{i + 1}</td>
                    <td><div className="acc-hint" style={{ fontSize: 13 }} title={it?.name}>{it ? `${it.code} — ${it.name}` : ''}</div></td>
                    <td className="num cell-calc">{fmtMoney(netVnd)}</td>
                    <td><MoneyInput value={l.excise_rate} decimals={2} placeholder={it?.excise_rate ? String(it.excise_rate) : ''}
                      onChange={(v) => setImport(i, { excise_rate: v })} /></td>
                    <td><MoneyInput value={l.excise_tax} placeholder={fmtMoney(x.excise)} onChange={(v) => setImport(i, { excise_tax: v })} /></td>
                    <td className="num cell-calc">{x.excise ? fmtMoney(netVnd - x.excise) : ''}</td>
                  </tr>
                );
              })}
            </tbody>
            <tfoot>
              <tr>
                <td /><td><b>Cộng</b></td><td className="num"><b>{fmtMoney(vnd.net)}</b></td><td />
                <td className="num"><b>{fmtMoney(matTaxTotal)}</b></td><td />
              </tr>
            </tfoot>
          </table>
        </div>
      )}

      {hasCosts && (
        <div className="trade-costs">
          <div className="trade-costs-head">
            <b>{purchaseAllowance ? 'Số tiền giảm giá trên hoá đơn điều chỉnh' : isCostVoucher ? 'Chi phí trên hoá đơn' : 'Chi phí mua phân bổ vào giá nhập'}</b>
            <span className="muted small">{isCostVoucher
              ? (purchaseAllowance
                ? 'Ghi Nợ TK phải trả của nhà cung cấp ở đầu chứng từ; phần hàng còn tồn giảm giá trị kho, phần đã bán giảm giá vốn; thuế GTGT kê âm trên bảng kê mua vào.'
                : 'Ghi Có TK và nhà cung cấp dịch vụ ở đầu chứng từ; thuế GTGT lên bảng kê mua vào.')
              : `Vận chuyển, bốc xếp, thuế nhập khẩu… — chia cho các dòng hàng tồn kho${isForeign ? `; từng dòng nhập VND hoặc ${head.currency} (quy đổi theo tỷ giá hoá đơn)` : ''}`}
              {costFx && ` Số tiền theo ${head.currency}, quy đổi VND theo tỷ giá chứng từ để phân bổ vào giá kho.`}</span>
            <label className="fld inline">
              <span>Phân bổ</span>
              <Combo value={head.cost_method} options={COST_METHOD_OPTS} onChange={(v) => setHead({ ...head, cost_method: v === 'quantity' ? 'quantity' : 'value' })} dropdownWidth={200} />
            </label>
          </div>
          {costs.length > 0 && (
            <table className="lines-table costs-table">
              <thead>
                <tr>
                  <th style={{ width: 32 }}>#</th>
                  <th style={{ minWidth: 220 }}>Nội dung chi phí</th>
                  {!isCostVoucher && <th style={{ width: 120 }}>TK Có</th>}
                  {!isCostVoucher && <th style={{ width: 220 }}>Đối tượng (nhà cung cấp dịch vụ)</th>}
                  {!isCostVoucher && isForeign && <th style={{ width: 80 }}>Loại tiền</th>}
                  <th style={{ width: 150 }} className="num">Số tiền{isCostVoucher || !isForeign ? ` (${costFx ? head.currency : 'VND'})` : ''}</th>
                  {isCostVoucher && <th style={{ width: 90 }}>Thuế suất</th>}
                  {isCostVoucher && <th style={{ width: 120 }} className="num">Tiền thuế</th>}
                  <th style={{ width: 32 }} />
                </tr>
              </thead>
              <tbody>
                {costs.map((c, i) => (
                  <tr key={i}>
                    <td className="muted center">{i + 1}</td>
                    <td><input className="inp" value={c.description ?? ''} placeholder="VD: Cước vận chuyển" onChange={(e) => setCosts((cs) => cs.map((x, k) => (k === i ? { ...x, description: e.target.value } : x)))} /></td>
                    {!isCostVoucher && (
                      <td>
                        <Combo value={c.account} options={costAccOpts} onChange={(v) => setCosts((cs) => cs.map((x, k) => (k === i ? { ...x, account: v } : x)))} showValue dropdownWidth={380} />
                      </td>
                    )}
                    {!isCostVoucher && (
                      <td>
                        <Combo value={c.partner_id ? String(c.partner_id) : null} options={supplierOpts} onChange={(v) => setCosts((cs) => cs.map((x, k) => (k === i ? { ...x, partner_id: v ? Number(v) : null } : x)))} allowClear placeholder="Theo chứng từ" dropdownWidth={420} />
                      </td>
                    )}
                    {!isCostVoucher && isForeign && (
                      <td>
                        <select className="inp" value={c.in_currency ? 'fc' : 'vnd'} aria-label={`Loại tiền chi phí dòng ${i + 1}`}
                          onChange={(e) => setCosts((cs) => cs.map((x, k) => (k === i ? { ...x, in_currency: e.target.value === 'fc' } : x)))}>
                          <option value="vnd">VND</option><option value="fc">{head.currency}</option>
                        </select>
                      </td>
                    )}
                    <td><MoneyInput value={c.amount} decimals={lineFx(c) ? decimals : 0} onChange={(v) => setCosts((cs) => cs.map((x, k) => (k === i ? { ...x, amount: v } : x)))} />
                      {!isCostVoucher && lineFx(c) && !!c.amount && <div className="acc-hint">≈ {fmtMoney(Math.round(c.amount * rate))} VND</div>}</td>
                    {isCostVoucher && (
                      <td>
                        <Combo value={c.vat_rate === null || c.vat_rate === undefined ? null : String(c.vat_rate)} options={VAT_OPTS}
                          onChange={(v) => setCosts((cs) => cs.map((x, k) => (k === i ? { ...x, vat_rate: v === null ? null : Number(v) } : x)))}
                          allowClear placeholder="KCT" dropdownWidth={140} />
                      </td>
                    )}
                    {isCostVoucher && <td className="num cell-calc">{fc(costVat(c))}</td>}
                    <td>
                      <button className="icon-btn" title="Xoá dòng" onClick={() => setCosts((cs) => cs.filter((_, k) => k !== i))}><Trash2 size={15} /></button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <div className="trade-costs-foot">
            <button className="btn btn-sm" onClick={() => setCosts((cs) => [...cs, isCostVoucher ? { ...emptyCost(), vat_rate: 10 } : { ...emptyCost(), account: '331' }])}><Plus size={14} /> Thêm chi phí</button>
            {totalCosts > 0 && <span className="muted small">Tổng chi phí{!isCostVoucher && isForeign ? ' (VND quy đổi)' : ''}: <b>{fc(totalCosts)}</b>{isCostVoucher && <> · thuế GTGT <b>{fc(totalCostVat)}</b> · tổng thanh toán <b>{fc(totalCosts + totalCostVat)}</b>{costFx && <> {head.currency} · quy đổi <b>{fmtMoney(costVnd)}</b> VND</>}</>} · phân bổ khi lưu</span>}
          </div>
        </div>
      )}

      {def.hasPrice && (
        <div className="trade-totals">
          <div><span>Tiền hàng</span><b>{fm(totals.amount)}</b></div>
          {def.code !== 'NK' && <div><span>Chiết khấu</span><b>{fm(totals.discount)}</b></div>}
          {def.hasVat && <div><span>Thuế GTGT</span><b>{fm(totals.vat)}</b></div>}
          <div className="grand"><span>Tổng thanh toán{isForeign ? ` (${head.currency})` : ''}</span><b>{fm(totals.total)}</b></div>
          {isForeign && <div><span>Quy đổi VND</span><b>{fmtMoney(vnd.net + (isImport ? 0 : vnd.vat))}</b></div>}
          {isImport && (
            <div title="Nộp hải quan theo tờ khai (không trả người bán)">
              <span>Thuế khâu nhập khẩu (VND)</span>
              <b>{fmtMoney(importTotals.imp + importTotals.exc + importTotals.env + importTotals.vat)}</b>
            </div>
          )}
          {hasMatTax && !showMatTax && (
            <div><button className="link-btn small" onClick={() => setMatTaxOpen(true)}
              title="Nguyên liệu chịu TTĐB mua trực tiếp của cơ sở sản xuất — thuế đã trả được khấu trừ trên tờ khai 01/TTĐB">+ TTĐB nguyên liệu (được khấu trừ)</button></div>
          )}
          {hasSaleTax && !showSaleTax && (
            <div><button className="link-btn small" onClick={() => setSaleTaxOpen(true)} title="Hàng chịu thuế tiêu thụ đặc biệt / thuế xuất khẩu">+ Thuế TTĐB, xuất khẩu</button></div>
          )}
          {hasSaleTax && saleTaxTotals.excise + saleTaxTotals.exp > 0 && (
            <div title="Đã gồm trong tiền hàng, ghi giảm doanh thu"><span>Trong đó thuế TTĐB, xuất khẩu (VND)</span><b>{fmtMoney(saleTaxTotals.excise + saleTaxTotals.exp)}</b></div>
          )}
          {totals.total > 0 && <div className="words muted small">Bằng chữ: {amountInWords(totals.total, isForeign ? head.currency : 'VND')}</div>}
        </div>
      )}
      {isForeign && bookRate && (
        <div className="muted small" style={{ margin: '6px 12px' }}>
          Đơn vị dùng tỷ giá ghi sổ: trả ngay bằng tiền ngoại tệ (mua hàng, trả lại hàng bán) quy đổi theo tỷ giá bình quân của tài khoản tiền; trả lại hàng
          trừ vào công nợ theo tỷ giá ghi sổ của đối tượng; chênh lệch với tỷ giá chứng từ tự thêm dòng lãi 515 / lỗ 635 khi lưu.
          {can('voucher.post') && (
            <label className="fld-check" style={{ marginTop: 4 }}>
              <input type="checkbox" checked={recalcAfter} onChange={(e) => setRecalcAfter(e.target.checked)} /> Sau khi lưu, tính lại tỷ giá ghi sổ các chứng từ
              ngoại tệ từ ngày hạch toán này
            </label>
          )}
        </div>
      )}

      <ApprovalPanel voucherId={props.id} />
      <AttachmentPanel voucherId={props.id} pending={newFiles} onPending={setNewFiles} onChanged={() => props.id !== null && props.onSaved(props.id)} />

      {serialOf !== null && lines[serialOf]?.item_id && (
        <SerialPickDialog itemId={lines[serialOf].item_id!} itemLabel={`${itemOf(lines[serialOf].item_id)?.code ?? ''} – ${itemOf(lines[serialOf].item_id)?.name ?? ''}`}
          mode={def.code === 'TL' ? 'return' : def.move === 'in' ? 'in' : 'out'} warehouseId={lines[serialOf].warehouse_id ?? defaultWh}
          date={head.posting_date ?? head.voucher_date} voucherId={props.id} partnerId={head.partner_id} quantity={baseQty(lines[serialOf])}
          value={lines[serialOf].serials ?? []} onClose={() => setSerialOf(null)}
          onOk={(s) => { setLine(serialOf, { serials: s }); setSerialOf(null); }} />
      )}
      {deliveryPick && head.partner_id && (
        <DeliveryPickDialog partnerId={head.partner_id} voucherId={props.id} taken={lines.map((l) => l.delivery_line_id).filter((x): x is number => !!x)}
          onClose={() => setDeliveryPick(false)}
          onPick={(rows) => {
            setDeliveryPick(false);
            const added = rows.map((d) => ({ ...emptyLine(d.warehouse_id), ...lineFromDelivery(d, itemOf(d.item_id)?.sale_price ?? null, itemOf(d.item_id)?.vat_rate ?? null) }));
            setLines((ls) => [...ls.filter((l) => l.item_id || l.quantity), ...added]);
            if (!head.order_id && rows[0]?.order_no) setHead((h) => ({ ...h, description: h.description || `Bán hàng theo phiếu giao ${[...new Set(rows.map((r) => r.voucher_no))].join(', ')}` }));
          }} />
      )}
      {picker && (
        <SourcePicker type={props.type} partnerId={head.partner_id} date={head.voucher_date} postingDate={head.posting_date} voucherId={props.id}
          exclude={isCostVoucher ? lines.map((l) => l.source_line_id ?? 0) : []}
          onPick={pickSources} onClose={() => setPicker(false)} />
      )}
    </Dialog>
  );
}

type CustomsType = { code: string; name: string };
let customsTypeCache: Promise<Record<string, CustomsType[]>> | null = null;
/** Gợi ý mã loại hình theo loại chứng từ (ô vẫn cho nhập mã khác). */
function useCustomsTypes(code: string | null): CustomsType[] {
  const [all, setAll] = useState<Record<string, CustomsType[]>>({});
  useEffect(() => {
    if (!code) return;
    customsTypeCache ??= get<Record<string, CustomsType[]>>('/customs-settlements/types').catch(() => { customsTypeCache = null; return {}; });
    void customsTypeCache.then(setAll);
  }, [code]);
  return code ? all[code] ?? [] : [];
}
