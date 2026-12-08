import { errorText, openPdf } from '../lib/api';

/** In chứng từ (phiếu thu / chi, giấy báo nợ / có, phiếu kế toán): bản PDF dựng ở máy chủ, mở trong thẻ mới. */
export function printVoucher(id: number) {
  openPdf(`/vouchers/${id}/pdf`, `chung-tu-${id}.pdf`).catch((e) => alert(errorText(e)));
}
