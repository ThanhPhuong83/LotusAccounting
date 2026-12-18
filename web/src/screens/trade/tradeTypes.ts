import { drillTo } from '../../lib/drill';

export type TradeType = 'HD' | 'TL' | 'MH' | 'TM' | 'NK' | 'XK' | 'CK' | 'CP';

export type TradeTypeDef = {
  code: TradeType;
  title: string;
  /** Màn hiển thị chứng từ loại này. */
  screen: string;
  /** Bán (khách hàng), mua (nhà cung cấp) hoặc kho (không bắt buộc đối tượng). */
  side: 'sale' | 'purchase' | 'stock';
  move: 'in' | 'out' | 'transfer' | 'none';
  /** TK đầu chứng từ: công nợ/tiền (mua, bán) hoặc TK đối ứng (nhập/xuất khác). */
  headerLabel?: string;
  headerDefault?: string;
  headerPrefixes?: string[];
  hasPrice: boolean;
  hasVat: boolean;
  allowService: boolean;
  printTitle: string;
  /** Cho lập bằng ngoại tệ (mua, bán, trả lại). */
  allowFx?: boolean;
  /** Lấy dòng từ chứng từ khác (hàng trả lại ← hoá đơn gốc; chi phí mua ← dòng nhập kho). */
  sourceFrom?: string;
  /** Chứng từ chi phí mua về sau: dòng là dòng nhập kho được cộng chi phí, không nhập giá. */
  costVoucher?: boolean;
};

export const TRADE_TYPES: Record<TradeType, TradeTypeDef> = {
  HD: {
    code: 'HD', allowFx: true, title: 'Hoá đơn bán hàng', screen: 'sales/invoices', side: 'sale', move: 'out',
    headerLabel: 'TK Nợ (phải thu / tiền)', headerDefault: '131', headerPrefixes: ['131', '111', '112'],
    hasPrice: true, hasVat: true, allowService: true, printTitle: 'HOÁ ĐƠN BÁN HÀNG',
  },
  TL: {
    sourceFrom: 'hoá đơn bán',
    code: 'TL', allowFx: true, title: 'Hàng bán bị trả lại', screen: 'sales/returns', side: 'sale', move: 'in',
    headerLabel: 'TK Có (phải thu / tiền)', headerDefault: '131', headerPrefixes: ['131', '111', '112'],
    hasPrice: true, hasVat: true, allowService: true, printTitle: 'PHIẾU NHẬP HÀNG BÁN BỊ TRẢ LẠI',
  },
  MH: {
    code: 'MH', allowFx: true, title: 'Hoá đơn mua hàng', screen: 'purchase/invoices', side: 'purchase', move: 'in',
    headerLabel: 'TK Có (phải trả / tiền)', headerDefault: '331', headerPrefixes: ['331', '111', '112', '141'],
    hasPrice: true, hasVat: true, allowService: true, printTitle: 'PHIẾU NHẬP KHO MUA HÀNG',
  },
  TM: {
    sourceFrom: 'hoá đơn mua',
    code: 'TM', allowFx: true, title: 'Trả lại hàng mua', screen: 'purchase/returns', side: 'purchase', move: 'out',
    headerLabel: 'TK Nợ (phải trả / tiền)', headerDefault: '331', headerPrefixes: ['331', '111', '112'],
    hasPrice: true, hasVat: true, allowService: false, printTitle: 'PHIẾU XUẤT TRẢ LẠI HÀNG MUA',
  },
  NK: {
    code: 'NK', title: 'Phiếu nhập kho', screen: 'inventory/receipts', side: 'stock', move: 'in',
    headerLabel: 'TK Có (đối ứng)', headerDefault: '154', headerPrefixes: ['154', '3381', '411', '711', '621', '627', '641', '642'],
    hasPrice: true, hasVat: false, allowService: false, printTitle: 'PHIẾU NHẬP KHO',
  },
  XK: {
    code: 'XK', title: 'Phiếu xuất kho', screen: 'inventory/issues', side: 'stock', move: 'out',
    headerLabel: 'TK Nợ (đối ứng)', headerDefault: '621', headerPrefixes: ['154', '1381', '621', '627', '641', '642', '811'],
    hasPrice: false, hasVat: false, allowService: false, printTitle: 'PHIẾU XUẤT KHO',
  },
  CK: {
    code: 'CK', title: 'Phiếu chuyển kho', screen: 'inventory/transfers', side: 'stock', move: 'transfer',
    hasPrice: false, hasVat: false, allowService: false, printTitle: 'PHIẾU XUẤT KHO KIÊM VẬN CHUYỂN NỘI BỘ',
  },
  CP: {
    code: 'CP', allowFx: true, title: 'Chi phí mua hàng', screen: 'purchase/costs', side: 'purchase', move: 'none',
    headerLabel: 'TK Có (phải trả / tiền)', headerDefault: '331', headerPrefixes: ['331', '111', '112', '141'],
    hasPrice: false, hasVat: true, allowService: false, printTitle: 'CHỨNG TỪ CHI PHÍ MUA HÀNG',
    sourceFrom: 'hoá đơn mua, phiếu nhập kho', costVoucher: true,
  },
};

export const isTradeType = (t: string): t is TradeType => t in TRADE_TYPES;

export type TradeLine = {
  id?: number;
  /** Dòng nhập của mặt hàng theo dõi hạn dùng: số lô, hạn dùng của lô; source_expiry_date: hạn của lô đã chọn khi xuất. */
  lot_no?: string | null; expiry_date?: string | null; source_expiry_date?: string | null;
  /** Số serial của dòng (mặt hàng theo dõi serial, 144). */
  serials?: string[]; track_serial?: boolean;
  /** Hoá đơn bán: chương trình khuyến mại của dòng (chiết khấu / hàng tặng giá 0). */
  promotion_id?: number | null; promotion_code?: string | null;
  /**
   * Đơn vị quy đổi (140). Trên form: có uom thì quantity / unit_price là theo đơn vị này (uom_factor = số đơn vị cơ bản / 1 đơn vị);
   * máy chủ trả thêm uom_qty / uom_price (số đã nhập), quantity / unit_price theo đơn vị cơ bản.
   */
  uom?: string | null; uom_factor?: number | null; uom_qty?: number | null; uom_price?: number | null;
  /** Hoá đơn bán lập từ phiếu giao hàng (141): dòng phiếu giao — không xuất kho lại. */
  delivery_line_id?: number | null; delivery_voucher_no?: string | null;
  line_no?: number;
  item_id: number | null;
  item_code?: string;
  item_name?: string;
  unit?: string;
  item_type?: string;
  warehouse_id: number | null;
  warehouse_code?: string | null;
  to_warehouse_id: number | null;
  to_warehouse_code?: string | null;
  /** Vị trí trong kho (148): vị trí lấy / để hàng ở kho của dòng; to_bin_id: vị trí ở kho nhận (chuyển kho). */
  bin_id?: number | null;
  bin_code?: string | null;
  to_bin_id?: number | null;
  to_bin_code?: string | null;
  description: string | null;
  quantity: number | null;
  unit_price: number | null;
  amount?: number;
  discount_rate: number | null;
  discount_amount: number | null;
  vat_rate: number | null;
  vat_amount?: number;
  unit_cost?: number;
  cost_amount?: number;
  account: string | null;
  job_id: number | null;
  job_code?: string | null;
  /** Mã thống kê của dòng (mang xuống mọi bút toán của dòng). */
  stat_code_id?: number | null;
  stat_code_code?: string | null;
  /** Khoản mục phí của dòng (165). */
  expense_item_id?: number | null;
  expense_item_code?: string | null;
  order_line_id: number | null;
  /** Dòng nguồn: dòng hoá đơn gốc (trả lại), dòng nhập được cộng chi phí (CP) hoặc lô xuất đích danh. */
  source_line_id?: number | null;
  source_opening_id?: number | null;
  source_voucher_no?: string | null;
  source_opening_label?: string | null;
  source_voucher_type?: string | null;
  cost_method?: string;
  /** Chỉ trên form: giá lấy từ bảng giá (đổi số lượng thì hỏi lại); sửa tay đơn giá thì thôi. */
  auto_price?: boolean;
  price_list_code?: string | null;
  net_vnd?: number;
  vat_vnd?: number;
  /** Chi phí mua phân bổ vào giá nhập (VND). */
  extra_cost?: number;
  /** Chi phí mua về sau: số lượng dòng nhập không còn trong kho trước chứng từ (đã xuất + đã trả lại) và phần chi phí vào thẳng giá vốn. */
  sold_qty?: number;
  /** Phần của sold_qty đã trả lại nhà cung cấp theo dòng gốc (hàng nhập trước xuất trước). */
  returned_qty?: number;
  expensed_cost?: number;
  /** Hoá đơn mua hàng nhập khẩu (VND): null = tự tính theo tờ khai, có số = ghi tay theo tờ khai hải quan. */
  customs_value?: number | null;
  import_rate?: number | null;
  import_tax?: number | null;
  excise_rate?: number | null;
  excise_tax?: number | null;
  env_tax?: number | null;
  import_vat?: number | null;
  /** Hoá đơn bán / hàng bán bị trả lại: TTĐB đầu ra (thuế suất trống = theo mặt hàng) và thuế xuất khẩu — VND, null = tự tính. */
  export_rate?: number | null;
  export_tax?: number | null;
};

export type TradeHeader = {
  id: number;
  voucher_type: TradeType;
  voucher_no: string;
  voucher_date: string;
  posting_date: string;
  partner_id: number | null;
  partner_code?: string | null;
  partner_name: string | null;
  partner_address: string | null;
  partner_tax_code?: string | null;
  contact_person: string | null;
  salesperson_id?: number | null;
  contract_id?: number | null;
  production_order_id?: number | null;
  /** Lệnh bảo trì thiết bị (160). */
  maintenance_order_id?: number | null;
  price_only?: boolean;
  /** Phiếu xuất kho là phiếu giao hàng (141). */
  is_delivery?: boolean;
  /** Phiếu nhập kho thu hồi phụ phẩm, phế liệu (266): Có 154, trừ vào chi phí NVL khi tính giá thành. */
  recovery?: boolean;
  /** Trả lại hàng mua, nhà cung cấp giao bù (304). */
  redeliver?: boolean;
  service_ticket_id?: number | null; service_ticket_no?: string | null;
  description: string | null;
  header_account: string | null;
  invoice_series: string | null;
  invoice_no: string | null;
  invoice_date: string | null;
  due_date: string | null;
  order_id: number | null;
  order_no?: string | null;
  attachments_count: number;
  total_goods: number;
  total_discount: number;
  total_vat: number;
  total_cost: number;
  total_amount_vnd: number;
  currency: string;
  exchange_rate: number;
  cost_method: 'value' | 'quantity' | null;
  is_import?: boolean;
  invoice_later?: boolean;
  invoice_receipt_id?: number | null;
  customs_no?: string | null;
  customs_date?: string | null;
  customs_type?: string | null;
  customs_rate?: number | null;
  status: 'draft' | 'posted';
  created_by_name?: string | null;
  posted_by_name?: string | null;
  /** Hoá đơn mua lệch đơn mua (mỗi dòng một câu); null = khớp / chưa bật đối chiếu. */
  match_issues?: string | null;
  payment_released_at?: string | null;
  payment_released_by_name?: string | null;
  payment_release_note?: string | null;
};

export type Posting = {
  line_no: number; debit_account: string; debit_account_name: string | null; credit_account: string; credit_account_name: string | null;
  amount: number; description: string | null; partner_code: string | null; job_code: string | null;
};

/** Chi phí mua (vận chuyển, thuế nhập khẩu…) phân bổ vào giá nhập kho — luôn bằng VND. */
export type TradeCost = {
  line_no?: number; description: string | null; account: string | null; partner_id: number | null;
  partner_code?: string | null; partner_name?: string | null; amount: number | null;
  vat_rate?: number | null; vat_amount?: number;
  /** Chứng từ chi phí mua ngoại tệ: số nguyên tệ (amount / vat_amount là VND đã quy đổi). */
  amount_fc?: number | null; vat_amount_fc?: number | null;
  /** Hoá đơn mua ngoại tệ: dòng chi phí nhập theo loại tiền hoá đơn (false / thiếu = VND). */
  in_currency?: boolean;
};

export type TradeDetail = { header: TradeHeader; lines: TradeLine[]; postings: Posting[]; costs?: TradeCost[] };

/** Dòng tính tiền giống máy chủ (làm tròn nửa lên theo số lẻ của loại tiền) để xem trước trên form. */
export function calcLine(l: Pick<TradeLine, 'quantity' | 'unit_price' | 'discount_rate' | 'discount_amount' | 'vat_rate'>, def: TradeTypeDef, decimals = 0) {
  const k = 10 ** decimals;
  const r = (v: number) => (Math.sign(v) * Math.round(Math.abs(v) * k + 1e-9)) / k;
  if (!def.hasPrice) return { amount: 0, discount: 0, net: 0, vat: 0, total: 0 };
  const amount = r((l.quantity ?? 0) * (l.unit_price ?? 0));
  const discount = def.code === 'NK' ? 0 : (l.discount_rate ?? 0) > 0 ? r((amount * (l.discount_rate ?? 0)) / 100) : r(l.discount_amount ?? 0);
  const net = amount - discount;
  const vat = def.hasVat && (l.vat_rate ?? 0) > 0 ? r((net * (l.vat_rate ?? 0)) / 100) : 0;
  return { amount, discount, net, vat, total: net + vat };
}

export type ImportFields = Pick<TradeLine, 'customs_value' | 'import_rate' | 'import_tax' | 'excise_rate' | 'excise_tax' | 'env_tax' | 'import_vat' | 'vat_rate'>;

/**
 * Thuế khâu nhập khẩu của dòng (VND) như máy chủ (ImportTaxRules): trị giá tính thuế = tiền hàng nguyên tệ × tỷ giá tính thuế; NK = trị giá × TS;
 * TTĐB = (trị giá + NK) × TS; GTGT = (trị giá + NK + TTĐB + BVMT) × TS GTGT. Ô ghi tay thay cho số tự tính.
 */
export function calcImport(l: ImportFields, netFc: number, customsRate: number) {
  const r = (v: number) => Math.sign(v) * Math.round(Math.abs(v) + 1e-9);
  const customs = l.customs_value ?? r(netFc * customsRate);
  const imp = l.import_tax ?? r((customs * (l.import_rate ?? 0)) / 100);
  const exc = l.excise_tax ?? r(((customs + imp) * (l.excise_rate ?? 0)) / 100);
  const env = l.env_tax ?? 0;
  const base = customs + imp + exc + env;
  const vat = l.import_vat ?? (l.vat_rate === null || l.vat_rate === undefined ? 0 : r((base * l.vat_rate) / 100));
  return { customs, imp, exc, env, base, vat };
}

/** Số thuế đã lưu → chỉ giữ là "ghi tay" khi khác số tự tính (đổi số lượng, đơn giá thì phần tự tính tính lại). */
export function importOverrides(stored: ImportFields, netFc: number, customsRate: number): ImportFields {
  const num = (v: unknown) => (v === null || v === undefined ? null : Number(v));
  let l: ImportFields = {
    customs_value: num(stored.customs_value), import_rate: num(stored.import_rate), import_tax: num(stored.import_tax), excise_rate: num(stored.excise_rate),
    excise_tax: num(stored.excise_tax), env_tax: num(stored.env_tax) || null, import_vat: num(stored.import_vat), vat_rate: num(stored.vat_rate),
  };
  const pick = { customs_value: 'customs', import_tax: 'imp', excise_tax: 'exc', import_vat: 'vat' } as const;
  for (const k of ['customs_value', 'import_tax', 'excise_tax', 'import_vat'] as const) {
    const auto = calcImport({ ...l, [k]: null }, netFc, customsRate)[pick[k]];
    if (auto === l[k]) l = { ...l, [k]: null };
  }
  return l;
}

export type SaleTaxFields = Pick<TradeLine, 'excise_rate' | 'excise_tax' | 'export_rate' | 'export_tax' | 'vat_rate'>;

/**
 * TTĐB đầu ra + thuế xuất khẩu của dòng bán (VND) như máy chủ (SalesTaxRules): TTĐB = doanh số × TS / (100 + TS) — giá bán đã gồm TTĐB;
 * thuế suất trống = theo mặt hàng, hàng thuế suất GTGT 0% (xuất khẩu) mặc định không chịu TTĐB; thuế xuất khẩu = doanh số × TS.
 */
export function calcSaleTax(l: SaleTaxFields, netVnd: number, itemRate: number | null | undefined) {
  const r = (v: number) => Math.sign(v) * Math.round(Math.abs(v) + 1e-9);
  const er = l.excise_rate ?? (l.vat_rate === 0 ? null : itemRate ?? null);
  const xr = l.export_rate ?? null;
  const excise = l.excise_tax ?? (er && er > 0 ? r((netVnd * er) / (100 + er)) : 0);
  const exp = l.export_tax ?? (xr && xr > 0 ? r((netVnd * xr) / 100) : 0);
  return { er, excise, xr, exp };
}

/** Số đã lưu → ô ghi tay chỉ khi khác số tự tính / thuế suất mặt hàng. */
export function saleTaxOverrides(stored: SaleTaxFields, netVnd: number, itemRate: number | null | undefined): SaleTaxFields {
  const num = (v: unknown) => (v === null || v === undefined ? null : Number(v));
  let l: SaleTaxFields = {
    vat_rate: num(stored.vat_rate), excise_rate: num(stored.excise_rate), excise_tax: num(stored.excise_tax),
    export_rate: num(stored.export_rate), export_tax: num(stored.export_tax),
  };
  if (calcSaleTax({ ...l, excise_rate: null }, netVnd, itemRate).er === l.excise_rate) l = { ...l, excise_rate: null };
  if (calcSaleTax({ ...l, excise_tax: null }, netVnd, itemRate).excise === l.excise_tax) l = { ...l, excise_tax: null };
  if (calcSaleTax({ ...l, export_tax: null }, netVnd, itemRate).exp === l.export_tax) l = { ...l, export_tax: null };
  return l;
}

/**
 * Hoá đơn mua trong nước: TTĐB đã trả của nguyên liệu mua trực tiếp của cơ sở sản xuất (như máy chủ SalesTaxRules.Material) — đã gồm trong giá mua,
 * thuế = giá mua chưa GTGT × TS / (100 + TS); không hạch toán riêng, dùng để khấu trừ trên tờ khai 01/TTĐB.
 */
export function calcMaterialTax(l: Pick<TradeLine, 'excise_rate' | 'excise_tax'>, netVnd: number) {
  const er = l.excise_rate ?? null;
  const excise = l.excise_tax ?? (er && er > 0 ? Math.round((netVnd * er) / (100 + er) + 1e-9) : 0);
  return { er, excise };
}

/** Số đã lưu → ô ghi tay chỉ khi khác số tự tính. */
export function materialTaxOverrides(stored: Pick<TradeLine, 'excise_rate' | 'excise_tax'>, netVnd: number) {
  const er = stored.excise_rate === null || stored.excise_rate === undefined ? null : Number(stored.excise_rate);
  const tax = stored.excise_tax === null || stored.excise_tax === undefined ? null : Number(stored.excise_tax);
  const auto = calcMaterialTax({ excise_rate: er, excise_tax: null }, netVnd).excise;
  return { excise_rate: er, excise_tax: tax === null || (er !== null && tax === auto) || (er === null && tax === 0) ? null : tax };
}

/** Mở chứng từ ở đúng màn (chứng từ hàng hoá) — dùng từ sổ sách, bảng kê. */
export function openTradeVoucher(type: string, id: number) {
  if (!isTradeType(type)) return false;
  drillTo(TRADE_TYPES[type].screen, { select: id });
  return true;
}
