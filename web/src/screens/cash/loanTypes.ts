/** Cách trả nợ gốc của khế ước vay (khớp LoanRules.Methods phía máy chủ). */
export const REPAYMENT_METHODS: Record<string, string> = {
  none: 'Chưa khai (không lập lịch)',
  bullet: 'Trả gốc một lần cuối kỳ, lãi hằng tháng',
  equal_principal: 'Gốc chia đều hằng tháng, lãi theo dư nợ',
  annuity: 'Gốc + lãi bằng nhau hằng tháng',
  custom: 'Theo lịch ngân hàng (nhập tay / dán từ Excel)',
};
