import { useEffect, useState } from 'react';
import { ShieldAlert } from 'lucide-react';
import { confirmDialog } from '../../components/ui';
import { ApiError, get } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

type Check = {
  mode: 'off' | 'warn' | 'block'; limit: number | null; balance: number; after: number; available: number | null; overdue: number;
  max_days_overdue: number; over_limit: boolean; is_overdue: boolean; blocked: boolean; can_override: boolean; messages: string[];
};

/**
 * Dải hạn mức nợ trên hoá đơn bán / đơn bán hàng: dư nợ, hạn mức, còn được nợ; cảnh báo khi vượt hoặc khách còn nợ quá hạn.
 * amount = số chứng từ quy VND; voucherId / orderId = chứng từ đang sửa (không tính trùng).
 */
export function CreditNotice({ partnerId, amount, voucherId, orderId }: { partnerId: number | null; amount: number; voucherId?: number | null; orderId?: number | null }) {
  const [c, setC] = useState<Check | null>(null);
  useEffect(() => {
    if (!partnerId) return setC(null);
    const t = setTimeout(() => {
      get<Check>('/credit/check', { partnerId, amount: Math.round(amount), voucherId: voucherId ?? undefined, orderId: orderId ?? undefined })
        .then(setC, () => setC(null));
    }, 400);
    return () => clearTimeout(t);
  }, [partnerId, amount, voucherId, orderId]);
  if (!c || c.mode === 'off' || (!c.limit && !c.is_overdue)) return null;
  const issue = c.over_limit || c.is_overdue;
  return (
    <div className={'check-strip credit-strip ' + (issue ? (c.blocked ? 'err' : 'warn') : 'ok')}>
      {issue && <ShieldAlert size={15} />}
      {c.limit ? <span>Hạn mức nợ <b>{fmtMoney(c.limit)}</b> · dư nợ {fmtMoney(c.balance)} · sau chứng từ này <b>{fmtMoney(c.after)}</b></span> : null}
      {c.messages.map((m) => <span key={m}>{m}</span>)}
      {c.blocked && <b>{c.can_override ? 'Khi lưu sẽ hỏi duyệt vượt.' : 'Không lưu được — cần người có quyền duyệt vượt.'}</b>}
    </div>
  );
}

/** Lưu; nếu máy chủ chặn vì hạn mức nợ (409) và người dùng có quyền duyệt vượt thì hỏi rồi gửi lại với credit_override. */
export async function saveWithCreditOverride<T>(send: (override: boolean) => Promise<T>): Promise<T> {
  try {
    return await send(false);
  } catch (e) {
    if (e instanceof ApiError && e.status === 409 && e.message.includes('Duyệt vượt') && can('credit.override')
      && (await confirmDialog(<>{e.message}<br /><br />Duyệt vượt hạn mức và vẫn lưu? Lần duyệt được ghi nhật ký.</>, { okText: 'Duyệt vượt', danger: true })))
      return await send(true);
    throw e;
  }
}
