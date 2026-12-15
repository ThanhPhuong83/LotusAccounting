import { Combo } from './inputs';
import { fmtMoney } from '../lib/format';
import type { useBinStockByDate } from '../lib/binStock';

/** Ô vị trí (ngăn / kệ) của một dòng hàng trên màn nhập hoá đơn từ tệp: danh sách kèm tồn tại ngày hoá đơn, báo khi vị trí không đủ hàng / không đủ chỗ. */
export function FileBinPick({ bs, date, warehouseId, itemId, value, need, inbound, label, onChange }: {
  bs: ReturnType<typeof useBinStockByDate>; date: string | null; warehouseId: number | null; itemId: number | null; value: number | null;
  /** Tổng số lượng các dòng cùng mặt hàng, cùng vị trí trên hoá đơn. */
  need: number; inbound: boolean; label: string; onChange: (v: number | null) => void;
}) {
  const left = bs.short(date, itemId, value, need, inbound);
  return (
    <div className="bin-pick" role="group" aria-label={label} title={inbound ? 'Vị trí để hàng (ngăn / kệ)' : 'Vị trí lấy hàng (ngăn / kệ)'}>
      <Combo value={value ? String(value) : null} options={bs.options(date, warehouseId, itemId)} allowClear showValue dropdownWidth={360}
        placeholder={bs.required(warehouseId) ? 'Vị trí (bắt buộc)…' : 'Vị trí…'} onChange={(v) => onChange(v ? Number(v) : null)} />
      {left !== null && (
        <div className="acc-hint text-err">{inbound ? `Vị trí còn trống ${fmtMoney(left, 3)} — vượt sức chứa` : `Vị trí còn ${fmtMoney(left, 3)} / cần ${fmtMoney(need, 3)}`}</div>
      )}
    </div>
  );
}
