import { dataScope, moduleOn } from '../lib/session';

/**
 * Phân hệ lớn (319): Kế toán, DMS, WMS, MES — chọn ở thanh trên cùng thì menu chỉ còn chức năng của phân hệ đó.
 * Một chức năng thuộc nhiều phân hệ được (mặt hàng, đơn bán…). Chỉ đổi menu: không thay quyền, không thay bật / tắt ở Domain/AppModules.cs.
 * Đơn vị sửa đánh dấu ở Hệ thống › Phân hệ sử dụng; máy chủ lưu phần khác mặc định. Chức năng mới không khai ở đây thì thuộc Kế toán.
 */
export type SuiteKey = 'acc' | 'dms' | 'wms' | 'mes';

export type SuiteDef = {
  key: SuiteKey; title: string; name: string; hint: string;
  /** Mục menu mở ra khi chọn phân hệ. */
  home: string;
  /** Có một trong các phân hệ bật / tắt này thì mới hiện ở thanh chọn; trống = luôn có. */
  gate: string[];
};

export const SUITES: SuiteDef[] = [
  { key: 'acc', title: 'Kế toán', name: 'Kế toán, quản trị', hint: 'Sổ sách, tiền, công nợ, mua bán, hoá đơn, tồn kho, giá thành, tài sản, thuế, lương, dự án, CRM', home: 'gl', gate: [] },
  { key: 'dms', title: 'DMS', name: 'Bán hàng hiện trường, phân phối', hint: 'Điểm bán, tuyến, ghé thăm, giao hàng, trưng bày, xe bán hàng, nhà phân phối; đơn bán, bảng giá, khuyến mại dùng chung', home: 'sales', gate: ['dms'] },
  { key: 'wms', title: 'WMS', name: 'Quản lý kho', hint: 'Nhận, cất, soạn, giao, đếm hàng, vị trí, lô, serial; phiếu kho, đơn mua, đơn bán dùng chung', home: 'inventory', gate: ['wms', 'stock-plus'] },
  { key: 'mes', title: 'MES', name: 'Điều hành sản xuất', hint: 'Kế hoạch, lệnh sản xuất, công đoạn, trạm xưởng, OEE, chất lượng, bảo trì máy; định mức, truy xuất lô dùng chung', home: 'costing', gate: ['production'] },
];

/** Luôn hiện ở mọi phân hệ, không đánh dấu: tổng quan, báo cáo, trợ lý, hệ thống. */
const ALWAYS = ['overview', 'report', 'ai', 'sys'];

/** Chỉ thuộc phân hệ ghi ở đây, không thuộc Kế toán. Mã kết thúc bằng "-" = cả nhóm mã. */
export const OWN: Record<Exclude<SuiteKey, 'acc'>, string[]> = {
  dms: ['sales/dms-'],
  wms: ['inventory/wms-', 'inventory/bins', 'inventory/bin-import', 'inventory/bin-moves', 'inventory/bin-stock', 'inventory/quality', 'inventory/quality-checks', 'inventory/ncr'],
  mes: ['costing/production-plan', 'costing/mrp', 'costing/mrp-forecasts', 'costing/operations', 'costing/shopfloor', 'costing/oee', 'costing/worker-output', 'costing/defects',
    'inventory/spc', 'inventory/quality', 'inventory/quality-checks', 'inventory/ncr'],
};

/** Thuộc Kế toán và dùng chung với phân hệ ghi ở đây. */
export const SHARED: Record<Exclude<SuiteKey, 'acc'>, string[]> = {
  dms: ['sales/flow', 'sales/orders', 'sales/deliveries', 'sales/returns', 'sales/availability', 'sales/order-progress', 'sales/order-journey', 'sales/price-lists', 'sales/pricing', 'sales/promotions', 'sales/promotion-sales',
    'sales/customers', 'sales/items', 'ar/credit'],
  wms: ['inventory/flow', 'inventory/receipts', 'inventory/issues', 'inventory/transfers', 'inventory/plant-transfers', 'inventory/receipt-scans', 'inventory/excel-import', 'inventory/stocktakes', 'inventory/cycle-count',
    'inventory/assembly', 'inventory/recalls', 'inventory/lot-trace', 'inventory/lot-expiry', 'inventory/serials', 'inventory/charts', 'inventory/stock-summary', 'inventory/item-ledger', 'inventory/by-warehouse',
    'inventory/slow-moving', 'inventory/items', 'inventory/item-groups', 'inventory/warehouses', 'purchase/orders', 'purchase/order-progress', 'purchase/order-journey', 'sales/orders', 'sales/deliveries'],
  mes: ['costing/flow', 'costing/production-orders', 'inventory/production-orders', 'costing/boms', 'costing/issues', 'costing/receipts', 'costing/material-plan', 'costing/material-usage', 'costing/toll-orders', 'costing/plants',
    'inventory/subcontract', 'inventory/plant-transfers', 'inventory/lot-trace', 'inventory/recalls', 'inventory/by-warehouse', 'inventory/items', 'purchase/mrp', 'assets/maintenance'],
};

const has = (list: string[], key: string) => list.some((x) => x === key || (x.endsWith('-') && key.startsWith(x)));

/** Chức năng luôn hiện, không đánh dấu phân hệ. */
export const alwaysShown = (key: string) => ALWAYS.includes(key.split('/')[0]);

export function defaultSuites(key: string): SuiteKey[] {
  const own = (['dms', 'wms', 'mes'] as const).filter((s) => has(OWN[s], key));
  return SUITES.map((s) => s.key).filter((s) => (s === 'acc' ? own.length === 0 : own.includes(s) || has(SHARED[s], key)));
}

/** Chức năng có thuộc phân hệ không, theo đánh dấu của đơn vị đang làm việc. */
export function inSuite(key: string, suite: SuiteKey) {
  return alwaysShown(key) || ((dataScope()?.screen_suites?.[key] as SuiteKey[] | undefined) ?? defaultSuites(key)).includes(suite);
}

/** Phân hệ chọn được: đơn vị đang bật và người dùng mở được ít nhất một chức năng của nó. */
export function suitesFor(keys: string[]) {
  return SUITES.filter((s) => (s.gate.length === 0 || s.gate.some(moduleOn)) && keys.some((k) => !alwaysShown(k) && inSuite(k, s.key)));
}

const PICK_KEY = 'erp.suite';
export const savedSuite = () => localStorage.getItem(PICK_KEY) as SuiteKey | null;
export function saveSuite(s: SuiteKey | null) {
  if (s) localStorage.setItem(PICK_KEY, s);
  else localStorage.removeItem(PICK_KEY);
}
