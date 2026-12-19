import { confirmDialog } from '../../components/ui';
import { ApiError, post } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

/** Lưu; nếu máy chủ chặn vì vượt ngân sách khuyến mại (409) và người dùng có quyền duyệt vượt thì hỏi rồi gửi lại với promo_override. */
export async function saveWithPromoOverride<T>(send: (override: boolean) => Promise<T>): Promise<T> {
  try {
    return await send(false);
  } catch (e) {
    if (e instanceof ApiError && e.status === 409 && e.message.includes('Vượt ngân sách khuyến mại') && can('promo.override')
      && (await confirmDialog(`${e.message}\n\nDuyệt vượt ngân sách khuyến mại và vẫn lưu? Lần duyệt được ghi nhật ký.`, { okText: 'Duyệt vượt', danger: true })))
      return await send(true);
    throw e;
  }
}

/** Dòng hàng có thể áp khuyến mại (hoá đơn bán, đơn đặt hàng, báo giá). */
export type PromoLine = {
  item_id: number | null; quantity: number | null; unit_price: number | null; discount_rate: number | null; discount_amount: number | null;
  promotion_id?: number | null; promotion_code?: string | null;
};

type ApplyResult = {
  discounts: { index: number; promotion_id: number; discount_rate: number | null; discount_amount: number | null }[];
  gifts: { promotion_id: number; item_id: number; item_code: string; quantity: number }[];
  applied: { promotion_id: number; code: string; name: string; kind: string; value: number; gift_qty: number }[];
  stopped?: { promotion_id: number; code: string; name: string; kind: string; value: number; gift_qty: number }[];
  available: number;
};

/**
 * Áp chương trình khuyến mại (VND): bỏ ưu đãi đã áp trước (dòng tặng giá 0, chiết khấu của chương trình), máy chủ tính chiết khấu từng dòng và hàng tặng;
 * gift(...) tạo dòng tặng theo kiểu dòng của màn gọi. Trả dòng mới + câu báo kết quả.
 */
export async function applyPromotions<T extends PromoLine>(lines: T[], partnerId: number | null, date: string | null,
  gift: (itemId: number, quantity: number, promotionId: number, code: string) => T, currency = 'VND', rate = 1,
  self?: { order_id?: number | null; voucher_id?: number | null; order_line_ids?: number[] }): Promise<{ lines: T[]; message: string }> {
  const base = lines
    .filter((l) => !(l.promotion_id && Number(l.unit_price) === 0))
    .map((l) => (l.promotion_id ? { ...l, promotion_id: null, promotion_code: null, discount_rate: null, discount_amount: null } : l));
  const buy = base.filter((l) => l.item_id && Number(l.quantity) > 0);
  const r = await post<ApplyResult>('/promotions/apply', {
    partner_id: partnerId, date, currency, rate, order_id: self?.order_id ?? null, voucher_id: self?.voucher_id ?? null, order_line_ids: self?.order_line_ids ?? null, lines: buy.map((l) => ({ item_id: l.item_id, quantity: Number(l.quantity), unit_price: Number(l.unit_price ?? 0) })),
  });
  const code = new Map(r.applied.map((a) => [a.promotion_id, a.code]));
  const next = base.map((l) => {
    const k = buy.indexOf(l);
    const d = k >= 0 ? r.discounts.find((x) => x.index === k) : undefined;
    return d ? { ...l, promotion_id: d.promotion_id, promotion_code: code.get(d.promotion_id) ?? null, discount_rate: d.discount_rate, discount_amount: d.discount_amount } : l;
  });
  for (const g of r.gifts) next.push(gift(g.item_id, g.quantity, g.promotion_id, code.get(g.promotion_id) ?? ''));
  const stopped = (r.stopped ?? []).length ? ` Hết ngân sách, không áp: ${(r.stopped ?? []).map((a) => a.code).join(', ')}.` : '';
  const message = (r.applied.length === 0
    ? (r.available === 0 ? 'Không có chương trình khuyến mại đang áp dụng cho khách / ngày này.' : 'Chưa đủ điều kiện chương trình khuyến mại nào.')
    : `Đã áp: ${r.applied.map((a) => `${a.code} (${a.kind === 'gift' ? `tặng ${fmtMoney(a.gift_qty, 3)}` : `giảm ${fmtMoney(a.value)}`})`).join(', ')}.`) + stopped;
  return { lines: next, message };
}
