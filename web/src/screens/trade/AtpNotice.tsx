import { useEffect, useState } from 'react';
import { PackageX } from 'lucide-react';
import { post } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { AtpItemDialog } from './AvailabilityScreen';

type CheckItem = {
  item_id: number; item_code: string; item_name: string; unit: string; quantity: number; on_hand: number; available: number; ok: boolean;
  earliest_date: string | null; short: number;
};
type Check = { enabled: boolean; today: string; date: string; items: CheckItem[] };

/**
 * Dải khả năng đáp ứng trên đơn bán hàng (156): các mặt hàng không đủ giao vào ngày giao (không lấy hàng đã cam kết cho đơn khác), ngày sớm nhất đủ hàng;
 * nút dời ngày giao đến ngày đủ hàng của mọi dòng. orderId = đơn đang sửa (không tính nhu cầu của chính đơn).
 */
export function AtpNotice({ date, orderId, lines, onMoveDate }: {
  date: string | null; orderId: number | null; lines: { item_id: number | null; quantity: number | null; uom?: string | null }[];
  onMoveDate?: (d: string) => void;
}) {
  const [c, setC] = useState<Check | null>(null);
  const [open, setOpen] = useState<number | null>(null);
  const body = lines.filter((l) => l.item_id && (l.quantity ?? 0) > 0).map((l) => ({ item_id: l.item_id, quantity: l.quantity, uom: l.uom ?? null }));
  const key = JSON.stringify([date, orderId, body]);
  useEffect(() => {
    if (body.length === 0) return setC(null);
    const t = setTimeout(() => {
      post<Check>('/atp/check', { date, order_id: orderId, lines: body }).then(setC, () => setC(null));
    }, 500);
    return () => clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);
  if (!c || !c.enabled || c.items.length === 0) return null;
  const bad = c.items.filter((x) => !x.ok);
  const latest = bad.every((x) => x.earliest_date) ? bad.map((x) => x.earliest_date!.slice(0, 10)).sort().at(-1) : null;
  return (
    <div className={'check-strip atp-strip ' + (bad.length ? 'warn' : 'ok')} data-testid="atp-notice">
      {bad.length === 0 ? <span>Đủ hàng giao ngày {fmtDate(c.date)} ({c.items.length} mặt hàng).</span> : (
        <>
          <PackageX size={15} />
          <span>Không đủ hàng giao ngày <b>{fmtDate(c.date)}</b>:</span>
          {bad.map((x) => (
            <button key={x.item_id} type="button" className="link-btn atp-item" title="Xem diễn biến tồn của mặt hàng" onClick={() => setOpen(x.item_id)}>
              {x.item_code} cần {fmtMoney(x.quantity, 3)}, đáp ứng được {fmtMoney(x.available, 3)} — {x.earliest_date ? `đủ từ ${fmtDate(x.earliest_date)}` : 'chưa có nguồn đủ'}
            </button>
          ))}
          {latest && onMoveDate && <button type="button" className="btn btn-sm" onClick={() => onMoveDate(latest)}>Dời ngày giao đến {fmtDate(latest)}</button>}
        </>
      )}
      {open && <AtpItemDialog itemId={open} onClose={() => setOpen(null)} />}
    </div>
  );
}
