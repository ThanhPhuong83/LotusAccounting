import { useEffect, useState } from 'react';
import { PackageX } from 'lucide-react';
import { post } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { AtpItemDialog } from './AvailabilityScreen';

type CheckItem = {
  item_id: number; item_code: string; item_name: string; unit: string; quantity: number; on_hand: number; available: number; ok: boolean;
  earliest_date: string | null; short: number;
  /** Kho xuất ghi trên dòng mà không đủ giao vào ngày đó. */
  warehouses: { warehouse_id: number; warehouse_code: string; quantity: number; available: number; earliest_date: string | null }[];
};
type Check = { enabled: boolean; today: string; date: string; items: CheckItem[] };

/**
 * Dải khả năng đáp ứng trên đơn bán hàng (156): các mặt hàng không đủ giao vào ngày giao (không lấy hàng đã cam kết cho đơn khác), ngày sớm nhất đủ hàng;
 * dòng ghi kho xuất thì xét thêm riêng kho đó (cả đơn vị đủ thì cần đưa hàng về kho);
 * nút dời ngày giao đến ngày đủ hàng của mọi dòng. orderId = đơn đang sửa (không tính nhu cầu của chính đơn).
 */
export function AtpNotice({ date, orderId, lines, onMoveDate }: {
  date: string | null; orderId: number | null; lines: { id?: number; item_id: number | null; quantity: number | null; uom?: string | null; warehouse_id?: number | null }[];
  onMoveDate?: (d: string) => void;
}) {
  const [c, setC] = useState<Check | null>(null);
  const [open, setOpen] = useState<{ item: number; wh: number | null } | null>(null);
  const body = lines.filter((l) => l.item_id && (l.quantity ?? 0) > 0).map((l) => ({ item_id: l.item_id, quantity: l.quantity, uom: l.uom ?? null, warehouse_id: l.warehouse_id ?? null, line_id: l.id ?? null }));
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
  const at = c.items.flatMap((x) => x.warehouses.map((w) => ({ ...w, item: x })));
  // Dời ngày giúp được khi mọi mặt hàng, mọi kho xuất đều có ngày đủ hàng.
  const dates = [...bad.map((x) => x.earliest_date), ...at.map((w) => w.earliest_date)];
  const latest = dates.length > 0 && dates.every(Boolean) ? dates.map((d) => d!.slice(0, 10)).sort().at(-1) : null;
  return (
    <div className={'check-strip atp-strip ' + (dates.length ? 'warn' : 'ok')} data-testid="atp-notice">
      {dates.length === 0 ? <span>Đủ hàng giao ngày {fmtDate(c.date)} ({c.items.length} mặt hàng).</span> : (
        <>
          <PackageX size={15} />
          <span>Không đủ hàng giao ngày <b>{fmtDate(c.date)}</b>:</span>
          {bad.map((x) => (
            <button key={x.item_id} type="button" className="link-btn atp-item" title="Xem diễn biến tồn của mặt hàng" onClick={() => setOpen({ item: x.item_id, wh: null })}>
              {x.item_code} cần {fmtMoney(x.quantity, 3)}, đáp ứng được {fmtMoney(x.available, 3)} — {x.earliest_date ? `đủ từ ${fmtDate(x.earliest_date)}` : 'chưa có nguồn đủ'}
            </button>
          ))}
          {at.map((w) => (
            <button key={`${w.item.item_id}:${w.warehouse_id}`} type="button" className="link-btn atp-item" title="Xem diễn biến tồn của mặt hàng ở kho này" onClick={() => setOpen({ item: w.item.item_id, wh: w.warehouse_id })}>
              {w.item.item_code} ở kho {w.warehouse_code} cần {fmtMoney(w.quantity, 3)}, đáp ứng được {fmtMoney(w.available, 3)} — {w.item.ok ? 'cả đơn vị đủ, cần chuyển hàng về kho này' : 'cả đơn vị cũng không đủ'}{w.earliest_date ? `, kho đủ từ ${fmtDate(w.earliest_date)}` : ''}
            </button>
          ))}
          {latest && onMoveDate && <button type="button" className="btn btn-sm" onClick={() => onMoveDate(latest)}>Dời ngày giao đến {fmtDate(latest)}</button>}
        </>
      )}
      {open && <AtpItemDialog itemId={open.item} warehouseId={open.wh} onClose={() => setOpen(null)} />}
    </div>
  );
}
