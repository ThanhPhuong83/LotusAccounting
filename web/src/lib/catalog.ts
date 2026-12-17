import { useEffect, useState } from 'react';
import { get } from './api';
import { getSession } from './session';

export type Account = {
  id: number; code: string; name: string; name_en?: string | null; parent_code: string | null; level: number;
  nature: 'D' | 'C' | 'B'; track_partner: boolean; is_active: boolean; is_detail: boolean;
};
export type Partner = {
  id: number; code: string; name: string; tax_code?: string | null; address?: string | null; contact_person?: string | null;
  is_customer: boolean; is_supplier: boolean; is_employee: boolean; is_active: boolean;
};
export type Job = { id: number; code: string; name: string; is_active: boolean; contract_value?: number; end_date?: string | null; status?: string; partner_id?: number | null };
export type BankAccount = { id: number; code: string; account_no: string; bank_name: string; gl_account: string; currency: string; is_active: boolean };
export type Currency = { code: string; name: string; decimals: number; kind: 'currency' | 'gold'; unit: string | null; last_rate: number | null };
export type ItemType = 'goods' | 'material' | 'finished' | 'tool' | 'service';
export type Item = {
  id: number; code: string; name: string; unit: string; item_type: ItemType; group_id: number | null; group_name: string | null;
  inventory_account: string | null; revenue_account: string | null; cogs_account: string | null; expense_account: string | null;
  vat_rate: number | null; sale_price: number; purchase_price: number; min_stock: number; barcode: string | null; is_active: boolean;
  cost_method?: 'average' | 'fifo' | 'specific';
  /** Thuế suất TTĐB khi bán (giá bán đã gồm TTĐB); trống = không chịu TTĐB. */
  excise_rate?: number | null;
  /** Theo dõi hạn dùng theo lô (tính giá đích danh). */
  track_expiry?: boolean;
  /** Theo dõi lô (159): nhập ghi số lô (trống = tự sinh), xuất phải chọn lô — giá xuất kho vẫn theo cách tính của mặt hàng. */
  track_lot?: boolean;
  /** Theo dõi số serial; bảo hành (tháng) từ ngày bán (144). */
  track_serial?: boolean; warranty_months?: number;
};
export type Warehouse = {
  id: number; code: string; name: string; address: string | null; keeper: string | null; is_active: boolean;
  /** Vị trí trong kho (148): dòng nhập / xuất / chuyển của kho phải ghi vị trí; số vị trí đã khai báo. */
  require_bin?: boolean; bin_count?: number;
  /** Kho tại bên gia công (161): partner_id = bên gia công. */
  is_subcontract?: boolean; partner_id?: number | null;
  /** Nhà máy (270); is_transit = kho hàng đi đường của lệnh điều chuyển. */
  plant_id?: number | null; plant_code?: string | null; is_transit?: boolean;
};
/** Vị trí (ngăn / kệ) trong kho (148). */
export type WarehouseBin = {
  id: number; warehouse_id: number; warehouse_code: string; warehouse_name: string; code: string; name: string | null; note: string | null;
  is_active: boolean; quantity: number; items: number;
  /** Sức chứa (151): tổng số lượng tối đa (mọi mặt hàng, đơn vị cơ bản); free = còn trống hiện tại; capacity_block = chặn khi vượt. */
  capacity: number | null; capacity_block: boolean; free: number | null; fill_pct: number | null;
};
/** Nhãn sức chứa của vị trí cho ô chọn: "trống 12" / "đầy"; không khai báo sức chứa → rỗng. */
export function binRoomLabel(b: { capacity: number | null; free: number | null }): string {
  if (b.capacity == null || b.free == null) return '';
  const f = Number(b.free);
  return f <= 0 ? ' · đầy' : ` · trống ${f.toLocaleString('vi-VN', { maximumFractionDigits: 3 })}`;
}
/** Vị trí đã đầy (có sức chứa, không còn chỗ) — không gợi ý khi nhập hàng vào. */
export const binFull = (b: { capacity: number | null; free: number | null }) => b.capacity != null && b.free != null && Number(b.free) <= 0;
export type ItemGroup = { id: number; code: string; name: string; is_active: boolean };
/** Đơn vị tính quy đổi (140): factor = số đơn vị cơ bản trong 1 đơn vị này. */
export type ItemUnit = { id: number; item_id: number; unit: string; factor: number; is_sale_default: boolean; is_purchase_default: boolean; barcode: string | null };

type Kinds = {
  accounts: Account[]; partners: Partner[]; jobs: Job[]; 'bank-accounts': BankAccount[]; currencies: Currency[];
  items: Item[]; warehouses: Warehouse[]; 'item-groups': ItemGroup[]; 'item-units': ItemUnit[]; 'warehouse-bins': WarehouseBin[];
};
export type Kind = keyof Kinds;

// Bộ nhớ đệm danh mục theo đơn vị: màn nào sửa danh mục thì gọi invalidate() để mọi ô chọn nạp lại.
const cache = new Map<string, Promise<unknown>>();
const listeners = new Set<() => void>();

function key(kind: Kind) {
  return `${getSession()?.companyId ?? 0}:${kind}`;
}

export function loadCatalog<K extends Kind>(kind: K): Promise<Kinds[K]> {
  const k = key(kind);
  let p = cache.get(k) as Promise<Kinds[K]> | undefined;
  if (!p) {
    p = get<Kinds[K]>('/' + kind);
    p.catch(() => cache.delete(k));
    cache.set(k, p);
  }
  return p;
}

export function invalidate(kind?: Kind) {
  if (kind) cache.delete(key(kind));
  else cache.clear();
  listeners.forEach((l) => l());
}

export function useCatalog<K extends Kind>(kind: K): Kinds[K] {
  const [data, setData] = useState<Kinds[K]>([] as unknown as Kinds[K]);
  const [ver, setVer] = useState(0);
  useEffect(() => {
    const l = () => setVer((v) => v + 1);
    listeners.add(l);
    return () => {
      listeners.delete(l);
    };
  }, []);
  useEffect(() => {
    let alive = true;
    loadCatalog(kind).then((d) => alive && setData(d), () => undefined);
    return () => {
      alive = false;
    };
  }, [kind, ver]);
  return data;
}
