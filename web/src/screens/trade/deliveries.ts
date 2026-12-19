import { get } from '../../lib/api';
import type { TradeLine } from './tradeTypes';

/** Dòng phiếu giao hàng đã ghi sổ còn chưa lập hoá đơn (/deliveries/pending, 141). */
export type PendingDelivery = {
  delivery_line_id: number; voucher_id: number; voucher_no: string; voucher_date: string; partner_id: number; partner_name: string | null;
  order_no: string | null; order_line_id: number | null; item_id: number; item_code: string; item_name: string; unit: string; warehouse_id: number | null;
  description: string | null; quantity: number; billed_qty: number; remaining_qty: number; uom: string | null; uom_factor: number | null;
  cost_amount: number; remaining_cost: number; order_unit_price: number | null; order_uom_price: number | null; order_uom: string | null;
  order_discount_rate: number | null; order_vat_rate: number | null; days: number;
  /** Giao hàng điểm bán (318): 'assigned' = chờ người giao xác nhận, chưa lập hoá đơn được. */
  pod_status?: 'assigned' | 'confirmed' | null;
};

export const loadPendingDeliveries = (partnerId: number | null, voucherId?: number | null) =>
  get<PendingDelivery[]>('/deliveries/pending', { partnerId, voucherId: voucherId ?? null });

/** Phiếu giao đang chờ người giao xác nhận số khách nhận: câu báo (null = không có). */
export function waitingPod(rows: PendingDelivery[]): string | null {
  const no = [...new Set(rows.filter((r) => r.pod_status === 'assigned').map((r) => r.voucher_no))];
  return no.length ? `Phiếu giao ${no.join(', ')} đang chờ người giao xác nhận số khách nhận — lập hoá đơn sau khi xác nhận, hoặc bỏ giao ở màn Giao hàng điểm bán.` : null;
}

/**
 * Dòng hoá đơn từ dòng phiếu giao: số lượng còn lại (theo đơn vị của phiếu giao nếu chia hết tới 3 số lẻ), giá theo dòng đơn hàng (cùng đơn vị),
 * không có đơn hàng thì giá bán của mặt hàng do form tự điền.
 */
export function lineFromDelivery(d: PendingDelivery, salePrice: number | null, itemVat: number | null): Partial<TradeLine> {
  const f = d.uom ? Number(d.uom_factor) || 1 : 1;
  const left = Number(d.remaining_qty) / f;
  const inUom = !!d.uom && Math.abs(left * 1000 - Math.round(left * 1000)) < 1e-6;
  const factor = inUom ? f : 1;
  // Giá đơn hàng theo đơn vị cơ bản → quy theo đơn vị của dòng.
  const basePrice = d.order_unit_price !== null && d.order_unit_price !== undefined
    ? (d.order_uom && d.order_uom_price !== null ? Number(d.order_uom_price) / (Number(d.uom_factor) || 1) : Number(d.order_unit_price))
    : salePrice;
  return {
    item_id: d.item_id, warehouse_id: d.warehouse_id, description: d.description,
    quantity: inUom ? Math.round(left * 1000) / 1000 : Number(d.remaining_qty),
    uom: inUom ? d.uom : null, uom_factor: inUom ? f : null,
    unit_price: basePrice === null || basePrice === undefined ? null : Math.round(basePrice * factor * 100) / 100,
    discount_rate: d.order_discount_rate ? Number(d.order_discount_rate) : null, discount_amount: null,
    vat_rate: d.order_vat_rate !== null && d.order_vat_rate !== undefined ? Number(d.order_vat_rate) : itemVat,
    order_line_id: d.order_line_id, delivery_line_id: d.delivery_line_id, delivery_voucher_no: d.voucher_no, auto_price: false,
  };
}
