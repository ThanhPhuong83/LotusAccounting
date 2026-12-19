// Định dạng số, ngày dùng chung các màn điện thoại /#/ban.
export type Say = (t: string, bad?: boolean) => void;
export const money = (v: number | null | undefined) => Number(v ?? 0).toLocaleString('vi-VN', { maximumFractionDigits: 0 });
export const num = (v: number | null | undefined) => Number(v ?? 0).toLocaleString('vi-VN', { maximumFractionDigits: 3 });
export const hm = (iso: string | null) => (iso ? new Date(iso).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' }) : '');
export const dmy = (iso: string | null) => (iso ? iso.slice(0, 10).split('-').reverse().join('/') : '');
/** Số gõ trên điện thoại: dấu phẩy hoặc chấm là dấu thập phân. */
export const qty = (s: string) => Number(s.replace(',', '.'));
/** Giá gõ trên điện thoại: bỏ dấu chấm ngăn nghìn (8.500), dấu phẩy là thập phân (8500,5). */
export const vnd = (s: string) => Number((/^\d{1,3}(\.\d{3})+(,\d+)?$/.test(s.trim()) ? s.replace(/\./g, '') : s).replace(',', '.'));
