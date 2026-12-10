import { errorText, openPdf } from '../lib/api';

/**
 * In chứng từ (phiếu thu / chi, giấy báo nợ / có, phiếu kế toán): bản PDF dựng ở máy chủ, mở trong thẻ mới.
 * bilingual: mẫu song ngữ Việt – Anh; copies = 2: in 2 liên (mỗi liên một trang).
 */
export function printVoucher(id: number, opts?: { bilingual?: boolean; copies?: number }) {
  const q = new URLSearchParams();
  if (opts?.bilingual) q.set('bilingual', 'true');
  if (opts?.copies && opts.copies > 1) q.set('copies', String(opts.copies));
  const qs = q.toString();
  openPdf(`/vouchers/${id}/pdf${qs ? `?${qs}` : ''}`, `chung-tu-${id}.pdf`).catch((e) => alert(errorText(e)));
}
