import { errorText, openPdf } from '../../lib/api';

/** In chứng từ hàng hoá (hoá đơn bán, phiếu nhập / xuất kho, chuyển kho…): bản PDF dựng ở máy chủ, mở trong thẻ mới. */
export function printTrade(id: number) {
  openPdf(`/trade-vouchers/${id}/pdf`, `chung-tu-${id}.pdf`).catch((e) => alert(errorText(e)));
}
