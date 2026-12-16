import { drillTo } from '../../lib/drill';
import { openVoucher } from '../cash/CashScreens';
import { openTradeVoucher } from '../trade/tradeTypes';

const CASH: Record<string, string> = { PT: 'cash/receipts', PC: 'cash/payments', BC: 'cash/bank-credit', BN: 'cash/bank-debit', PK: 'gl/journal-vouchers' };

/** Mở chứng từ để xem, sửa: chứng từ kho và tiền mở đúng màn; chứng từ phần mềm tự lập mở bản in. */
export function openDoc(type: string | null, id: number | null) {
  if (!type || !id) return;
  if (openTradeVoucher(type, id)) return;
  if (CASH[type]) drillTo(CASH[type], { open: id });
  else openVoucher(type, id);
}
