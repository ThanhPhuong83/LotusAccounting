import { errorText, openPdf } from '../../lib/api';

/** In chứng từ hàng hoá (hoá đơn bán, phiếu nhập / xuất kho, chuyển kho…): bản PDF dựng ở máy chủ, mở trong thẻ mới. */
export function printTrade(id: number) {
  openPdf(`/trade-vouchers/${id}/pdf`, `chung-tu-${id}.pdf`).catch((e) => alert(errorText(e)));
}

/** In giấy bảo hành của hoá đơn bán / phiếu giao hàng (serial + thời hạn bảo hành từng mặt hàng). */
export function printWarranty(id: number, no: string) {
  openPdf(`/trade-vouchers/${id}/warranty-pdf`, `Bao_hanh_${no}.pdf`).catch((e) => alert(errorText(e)));
}
