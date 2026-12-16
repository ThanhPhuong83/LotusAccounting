import { useEffect, useState } from 'react';
import { Check } from 'lucide-react';
import { MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';

/** Số lượng lấy ở một lô (dòng nhập hoặc tồn đầu kỳ). */
export type LotPick = { source_line_id: number | null; source_opening_id: number | null; quantity: number };
type Lot = {
  source_line_id: number | null; source_opening_id: number | null; voucher_no: string; voucher_date: string; warehouse_id: number; remaining: number;
  warehouse_remaining: number; lot_no?: string | null; expiry_date?: string | null;
};
const keyOf = (x: { source_line_id: number | null; source_opening_id: number | null }) => (x.source_line_id ? `L${x.source_line_id}` : `O${x.source_opening_id}`);
const r3 = (v: number) => Math.round(v * 1000) / 1000;
const qty = (v: number) => fmtMoney(v, Number.isInteger(v) ? 0 : 3);
export const lotSum = (lots: LotPick[]) => r3(lots.reduce((a, l) => a + l.quantity, 0));

/** Nút chọn lô của một dòng: chưa chọn = máy chủ tự chọn nhập trước xuất trước; đỏ khi tổng theo lô khác số lượng dòng. */
export function LotButton({ lots, quantity, onClick, testId }: { lots: LotPick[]; quantity: number | null; onClick: () => void; testId?: string }) {
  const ok = !lots.length || lotSum(lots) === Number(quantity ?? 0);
  return <button type="button" className={'link-btn small ' + (ok ? 'link' : 'text-err')} title={ok ? 'Chọn lô xuất' : 'Số lượng theo lô khác số lượng dòng — chọn lại lô'}
    onClick={onClick} data-testid={testId}>{lots.length ? `${lots.length} lô: ${qty(lotSum(lots))}/${qty(Number(quantity ?? 0))}` : 'Lô: tự chọn'}</button>;
}

/** Tách một dòng thành các dòng theo lô đã chọn (serial chia theo thứ tự); chưa chọn lô thì giữ một dòng. Tổng theo lô khác số lượng dòng → lỗi. */
export function splitByLots(label: string, quantity: number, serials: string[], lots: LotPick[]) {
  if (!lots.length) return [{ quantity, serials, source_line_id: null as number | null, source_opening_id: null as number | null }];
  if (lotSum(lots) !== Number(quantity)) throw new Error(`${label}: số lượng theo lô ${qty(lotSum(lots))} khác số lượng dòng ${qty(Number(quantity))} — chọn lại lô.`);
  let at = 0;
  return lots.map((l) => {
    const part = serials.slice(at, at + Math.ceil(l.quantity));
    at += part.length;
    return { quantity: l.quantity, serials: part, source_line_id: l.source_line_id, source_opening_id: l.source_opening_id };
  });
}

/** Chọn lô xuất cho một dòng: nhập số lượng lấy ở từng lô còn hàng trong kho. voucherId = phiếu đang sửa (không tính phần phiếu đó đã lấy). */
export function LotPickDialog({ itemId, itemLabel, warehouseId, date, voucherId, quantity, value, onOk, onClose }: {
  itemId: number; itemLabel: string; warehouseId: number | null; date: string | null; voucherId: number | null; quantity: number; value: LotPick[];
  onOk: (lots: LotPick[]) => void; onClose: () => void;
}) {
  const [lots, setLots] = useState<Lot[] | null>(null);
  const [take, setTake] = useState<Record<string, number | null>>(() => Object.fromEntries(value.map((v) => [keyOf(v), v.quantity])));
  useEffect(() => {
    get<Lot[]>('/inventory/lots', { itemId, date, voucherId }).then((r) => setLots(r.filter((x) => x.warehouse_id === warehouseId)),
      (e) => { toast(errorText(e), 'error'); setLots([]); });
  }, [itemId, warehouseId, date, voucherId]);
  const left = (l: Lot) => Math.min(l.remaining, l.warehouse_remaining);
  const picks = (lots ?? []).filter((l) => Number(take[keyOf(l)] ?? 0) > 0)
    .map((l) => ({ source_line_id: l.source_line_id, source_opening_id: l.source_opening_id, quantity: Number(take[keyOf(l)]) }));
  const over = (lots ?? []).some((l) => Number(take[keyOf(l)] ?? 0) > left(l));
  const sum = lotSum(picks);
  const ok = !over && picks.length > 0 && sum === quantity;
  return (
    <Dialog title={`Chọn lô — ${itemLabel}`} onClose={onClose} width={680}
      footer={<>
        <span className={'small grow ' + (ok ? 'muted' : 'text-err')} data-testid="lot-pick-sum">{over ? 'Có lô lấy nhiều hơn số còn' : `Đã chọn ${qty(sum)} / ${qty(quantity)}`}</span>
        <button className="btn" onClick={() => onOk([])} title="Bỏ lô đã chọn, phần mềm lấy lô nhập trước" data-testid="lot-pick-auto">Để tự chọn</button>
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={!ok} onClick={() => onOk(picks)} data-testid="lot-pick-ok"><Check size={15} /> Chọn</button>
      </>}>
      {lots === null ? <div className="muted">Đang tải…</div> : lots.length === 0 ? <div className="muted">Kho xuất không còn lô nào của mặt hàng đến ngày chứng từ.</div> : (
        <div style={{ maxHeight: 340, overflow: 'auto' }}>
          <table className="lines-table" style={{ minWidth: 0 }} data-testid="lot-pick">
            <thead><tr><th>Số lô</th><th style={{ width: 120 }}>Chứng từ nhập</th><th style={{ width: 90 }}>Ngày nhập</th><th style={{ width: 90 }}>Hạn dùng</th>
              <th style={{ width: 90 }}>Còn</th><th style={{ width: 110 }}>Lấy</th></tr></thead>
            <tbody>{lots.map((l) => (
              <tr key={keyOf(l)}>
                <td>{l.lot_no || '—'}</td><td>{l.voucher_no}</td><td>{fmtDate(l.voucher_date)}</td><td>{l.expiry_date ? fmtDate(l.expiry_date) : ''}</td>
                <td className="num">{qty(left(l))}</td>
                <td><MoneyInput value={take[keyOf(l)] ?? null} decimals={3} onChange={(v) => setTake({ ...take, [keyOf(l)]: v })} /></td>
              </tr>))}</tbody>
          </table>
        </div>)}
    </Dialog>
  );
}
