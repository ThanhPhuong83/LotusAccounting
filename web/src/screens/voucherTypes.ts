export type VoucherType = 'PT' | 'PC' | 'BC' | 'BN' | 'PK';

export type VoucherTypeDef = {
  code: VoucherType;
  title: string;
  /** Phía của TK tiền ở đầu phiếu. */
  side: 'debit' | 'credit' | 'none';
  defaultAccount: string;
  bank: boolean;
  personLabel?: string;
  reasonLabel: string;
  printTitle: string;
  formNo?: string;
};

export const VOUCHER_TYPES: Record<VoucherType, VoucherTypeDef> = {
  PT: { code: 'PT', title: 'Phiếu thu tiền mặt', side: 'debit', defaultAccount: '1111', bank: false, personLabel: 'Người nộp tiền', reasonLabel: 'Lý do thu', printTitle: 'PHIẾU THU', formNo: '01-TT' },
  PC: { code: 'PC', title: 'Phiếu chi tiền mặt', side: 'credit', defaultAccount: '1111', bank: false, personLabel: 'Người nhận tiền', reasonLabel: 'Lý do chi', printTitle: 'PHIẾU CHI', formNo: '02-TT' },
  BC: { code: 'BC', title: 'Giấy báo có', side: 'debit', defaultAccount: '1121', bank: true, reasonLabel: 'Nội dung thu', printTitle: 'GIẤY BÁO CÓ' },
  BN: { code: 'BN', title: 'Giấy báo nợ', side: 'credit', defaultAccount: '1121', bank: true, reasonLabel: 'Nội dung chi', printTitle: 'GIẤY BÁO NỢ' },
  PK: { code: 'PK', title: 'Phiếu kế toán', side: 'none', defaultAccount: '', bank: false, reasonLabel: 'Diễn giải', printTitle: 'PHIẾU KẾ TOÁN' },
};

/** Chứng từ cuối kỳ do phần mềm tự lập (chỉ xem, in; chạy lại/huỷ ở màn Thực hiện cuối kỳ). */
const sys = (code: string, title: string): VoucherTypeDef =>
  ({ code: code as VoucherType, title, side: 'none', defaultAccount: '', bank: false, reasonLabel: 'Diễn giải', printTitle: 'PHIẾU KẾ TOÁN' });
export const SYSTEM_VOUCHER_TYPES: Record<string, VoucherTypeDef> = {
  KH: sys('KH', 'Khấu hao TSCĐ'),
  NT: sys('NT', 'Thuế nhà thầu nước ngoài'),
  NH: sys('NH', 'Nhận hoá đơn mua hàng'),
  PB: sys('PB', 'Phân bổ CCDC, chi phí trả trước'),
  GT: sys('GT', 'Kết chuyển chi phí sản xuất'),
  KT: sys('KT', 'Khấu trừ thuế GTGT'),
  LV: sys('LV', 'Trích lãi vay'),
  KC: sys('KC', 'Kết chuyển lãi lỗ cuối kỳ'),
  LG: sys('LG', 'Hạch toán tiền lương'),
  NS: sys('NS', 'Chi phí nhân sự từ HRM'),
  LN: sys('LN', 'Kết chuyển lợi nhuận năm trước'),
  TS: sys('TS', 'Ghi tăng tài sản'),
  GG: sys('GG', 'Ghi giảm tài sản'),
  TG: sys('TG', 'Đánh giá chênh lệch tỷ giá'),
  CT: sys('CT', 'Trích trước chiết khấu thương mại'),
  HT: sys('HT', 'Hoàn nhập trích trước chiết khấu thương mại'),
};

/** Định nghĩa loại chứng từ kế toán (gồm loại hệ thống); loại lạ rơi về Phiếu kế toán để in không lỗi. */
export function voucherDef(code: string): VoucherTypeDef {
  return (VOUCHER_TYPES as Record<string, VoucherTypeDef>)[code] ?? SYSTEM_VOUCHER_TYPES[code] ?? { ...VOUCHER_TYPES.PK, code: code as VoucherType };
}

export type VoucherHeader = {
  id: number;
  voucher_type: VoucherType;
  voucher_no: string;
  voucher_date: string;
  posting_date: string;
  partner_id: number | null;
  partner_code?: string | null;
  partner_name: string | null;
  partner_address?: string | null;
  contact_person: string | null;
  description: string | null;
  currency: string;
  exchange_rate: number;
  bank_account_id?: number | null;
  bank_code?: string | null;
  bank_account_no?: string | null;
  bank_name?: string | null;
  header_account: string | null;
  total_amount: number;
  total_amount_vnd: number;
  attachments_count: number;
  /** Hạn thanh toán / hạn hoàn ứng tạm ứng (trống = theo số ngày được nợ của đối tượng / số ngày hoàn ứng của đơn vị). */
  due_date?: string | null;
  /** Hợp đồng (109): phiếu thu / chi, báo có / báo nợ theo hợp đồng. */
  contract_id?: number | null;
  /** Lệnh bảo trì thiết bị (160): phiếu chi / báo nợ / phiếu kế toán chi phí theo lệnh. */
  maintenance_order_id?: number | null;
  status: 'draft' | 'posted';
  created_by_name?: string | null;
  posted_by_name?: string | null;
};

export type VoucherLine = {
  id?: number;
  line_no?: number;
  debit_account: string | null;
  debit_account_name?: string | null;
  credit_account: string | null;
  credit_account_name?: string | null;
  amount: number | null;
  amount_vnd?: number;
  description: string | null;
  partner_id: number | null;
  partner_code?: string | null;
  partner_name?: string | null;
  job_id: number | null;
  job_code?: string | null;
  /** Khế ước vay (dòng có TK 341 / 635 / 335). */
  loan_id?: number | null;
  /** Quản trị phí: khoản mục phí của dòng (thường dòng có TK chi phí 6xx / 8xx). */
  expense_item_id?: number | null;
  expense_item_code?: string | null;
  /** Mã thống kê của dòng (102). */
  stat_code_id?: number | null;
  stat_code_code?: string | null;
  loan_code?: string | null;
  /** Dòng thuế GTGT ghi tay (Nợ 133 / Có 3331): thuế suất % và giá trị chưa thuế. */
  vat_rate?: number | null;
  vat_base?: number | null;
  /** Hoá đơn riêng của dòng thuế (giấy thanh toán tạm ứng nhiều người bán…): ký hiệu, số, ngày, tên + MST người bán / người mua. */
  invoice_series?: string | null;
  invoice_no?: string | null;
  invoice_date?: string | null;
  invoice_partner_name?: string | null;
  invoice_tax_code?: string | null;
  /** Dòng chênh lệch tỷ giá ghi sổ (515 / 635) máy chủ tự sinh: số nguyên tệ 0, chỉ có số VNĐ; sửa chứng từ là tính lại. */
  fx_adjust?: boolean;
};

/** Dòng có TK vay / lãi vay — ghi được khế ước (khớp VoucherRules.IsLoanAccount). */
export const isLoanLine = (debit: string | null, credit: string | null) => [debit, credit].some((a) => !!a && /^(341|635|335)/.test(a));
/** Dòng của khế ước cho vay (121): gốc 128x / 228x, lãi 515, lãi dự thu 1388. */
export const isLendLine = (debit: string | null, credit: string | null) => [debit, credit].some((a) => !!a && /^(128|228|515|1388)/.test(a));

/** Dòng hạch toán thuế GTGT ghi tay — khớp VoucherRules.IsVatLine phía máy chủ (gồm điều chỉnh giảm: Có 133 / Nợ 33311; trừ bút toán khấu trừ). */
export const isVatLine = (debit: string | null, credit: string | null) => {
  const inV = (a: string | null) => !!a?.startsWith('133');
  const outV = (a: string | null) => !!a?.startsWith('33311');
  if ((outV(debit) && inV(credit)) || (inV(debit) && outV(credit))) return false;
  return inV(debit) || outV(credit) || inV(credit) || outV(debit);
};

export type VoucherDetail = { header: VoucherHeader; lines: VoucherLine[] };
