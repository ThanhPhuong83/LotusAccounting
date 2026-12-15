import { useEffect, useMemo, useState } from 'react';
import type { ComboOption } from '../components/inputs';
import { get } from './api';
import { binFull, binRoomLabel, invalidate, useCatalog } from './catalog';
import { fmtMoney } from './format';

/**
 * Vị trí trong kho (148) cho màn lập lệnh / phiếu tự lập (lắp ráp, tính giá thành): danh mục vị trí, tồn từng vị trí tại ngày,
 * danh sách chọn kèm tồn, gợi ý vị trí đang chứa mặt hàng nhiều nhất. Đơn vị chưa khai báo vị trí → không gọi API, không hiện ô.
 */
export function useBinStock(date: string | null) {
  const bins = useCatalog('warehouse-bins');
  const warehouses = useCatalog('warehouses');
  const [stock, setStock] = useState<Map<string, number>>(new Map());
  const hasBins = bins.length > 0;
  useEffect(() => {
    if (!date || !hasBins) return;
    get<{ bin_id: number; item_id: number; quantity: number }[]>('/warehouse-bins/on-hand', { date }).then(
      (rows) => setStock(new Map(rows.map((r) => [`${r.item_id}:${r.bin_id}`, Number(r.quantity)]))),
      () => undefined,
    );
  }, [date, hasBins]);
  const qty = (itemId: number | null, binId: number) => (itemId ? stock.get(`${itemId}:${binId}`) ?? 0 : 0);
  /** Kho có khai báo vị trí. */
  const whHasBins = (whId: number | null) => !!whId && bins.some((b) => b.warehouse_id === whId);
  /** Kho đặt bắt buộc ghi vị trí. */
  const required = (whId: number | null) => !!warehouses.find((w) => w.id === whId)?.require_bin;
  /** Vị trí của kho kèm tồn của mặt hàng (vị trí còn hàng lên trước). */
  const options = (whId: number | null, itemId: number | null, current?: number | null): ComboOption[] => bins
    .filter((b) => b.warehouse_id === whId && (b.is_active || b.id === current))
    .map((b) => ({ b, q: qty(itemId, b.id) }))
    .sort((x, y) => (y.q > 0 ? 1 : 0) - (x.q > 0 ? 1 : 0) || x.b.code.localeCompare(y.b.code))
    .map(({ b, q }) => ({ value: String(b.id), code: b.code, label: `${b.name ?? b.code} · tồn ${fmtMoney(q, Number.isInteger(q) ? 0 : 3)}${binRoomLabel(b)}` }));
  /** Vị trí đang chứa mặt hàng nhiều nhất trong kho (không có → null); nhập vào (inbound) bỏ qua vị trí đã đầy sức chứa. */
  const suggest = (itemId: number | null, whId: number | null, inbound = false): number | null => {
    if (!hasBins || !itemId || !whId) return null;
    const best = bins.filter((b) => b.warehouse_id === whId && b.is_active && !(inbound && binFull(b))).map((b) => ({ id: b.id, q: qty(itemId, b.id) }))
      .filter((x) => x.q > 0).sort((x, y) => y.q - x.q)[0];
    return best?.id ?? null;
  };
  /** Kho mặc định của dòng để trống kho (giống máy chủ: kho đang dùng có mã nhỏ nhất). */
  const defaultWh = [...warehouses].filter((w) => w.is_active).sort((x, y) => x.code.localeCompare(y.code))[0]?.id ?? null;
  return { bins, hasBins, qty, whHasBins, required, options, suggest, defaultWh };
}

/**
 * Vị trí trong kho cho màn nhập hoá đơn từ tệp: nhiều hoá đơn, mỗi hoá đơn một ngày nên tồn vị trí lấy theo từng ngày hoá đơn.
 * Đơn vị chưa khai báo vị trí → không gọi API tồn.
 */
export function useBinStockByDate(dates: (string | null | undefined)[]) {
  const bins = useCatalog('warehouse-bins');
  const warehouses = useCatalog('warehouses');
  const [stock, setStock] = useState<Record<string, Map<string, number>>>({});
  const [ver, setVer] = useState(0);
  const hasBins = bins.length > 0;
  const days = useMemo(() => [...new Set(dates.filter((d): d is string => !!d).map((d) => d.slice(0, 10)))].sort().join(','), [dates]);
  useEffect(() => {
    if (!days || !hasBins) return;
    let alive = true;
    for (const d of days.split(','))
      get<{ bin_id: number; item_id: number; quantity: number }[]>('/warehouse-bins/on-hand', { date: d }).then(
        (rows) => { if (alive) setStock((m) => ({ ...m, [d]: new Map(rows.map((r) => [`${r.item_id}:${r.bin_id}`, Number(r.quantity)])) })); },
        () => undefined,
      );
    return () => { alive = false; };
  }, [days, hasBins, ver]);
  const qty = (date: string | null | undefined, itemId: number | null, binId: number) => (itemId ? stock[date?.slice(0, 10) ?? '']?.get(`${itemId}:${binId}`) ?? 0 : 0);
  const whHasBins = (whId: number | null) => !!whId && bins.some((b) => b.warehouse_id === whId);
  const required = (whId: number | null) => !!warehouses.find((w) => w.id === whId)?.require_bin;
  /** Vị trí của kho kèm tồn mặt hàng tại ngày hoá đơn (vị trí còn hàng lên trước). */
  const options = (date: string | null | undefined, whId: number | null, itemId: number | null): ComboOption[] => bins
    .filter((b) => b.warehouse_id === whId && b.is_active)
    .map((b) => ({ b, q: qty(date, itemId, b.id) }))
    .sort((x, y) => (y.q > 0 ? 1 : 0) - (x.q > 0 ? 1 : 0) || x.b.code.localeCompare(y.b.code))
    .map(({ b, q }) => ({ value: String(b.id), code: b.code, label: `${b.name ?? b.code} · tồn ${fmtMoney(q, Number.isInteger(q) ? 0 : 3)}${binRoomLabel(b)}` }));
  /** Số còn lấy được (xuất) / còn trống (nhập, vị trí có sức chứa) khi vị trí không đủ cho số lượng; đủ → null. */
  const short = (date: string | null | undefined, itemId: number | null, binId: number | null, need: number, inbound: boolean): number | null => {
    if (!binId) return null;
    if (!inbound) return need > qty(date, itemId, binId) ? Math.max(0, qty(date, itemId, binId)) : null;
    const b = bins.find((x) => x.id === binId);
    return b && b.capacity != null && b.free != null && need > Number(b.free) ? Math.max(0, Number(b.free)) : null;
  };
  /** Vị trí đang chứa mặt hàng nhiều nhất; không đủ cho số lượng thì chỉ gợi ý khi kho bắt buộc ghi vị trí. */
  const suggest = (date: string | null | undefined, itemId: number | null, whId: number | null, need: number, inbound: boolean): number | null => {
    if (!itemId || !whId) return null;
    const best = bins.filter((b) => b.warehouse_id === whId && b.is_active && !(inbound && binFull(b))).map((b) => ({ id: b.id, q: qty(date, itemId, b.id) }))
      .filter((x) => x.q > 0).sort((x, y) => y.q - x.q)[0]?.id ?? null;
    return best && short(date, itemId, best, need, inbound) !== null && !required(whId) ? null : best;
  };
  /** Vừa lập chứng từ: tồn và chỗ trống của vị trí đã đổi — tải lại. */
  const reload = () => { if (hasBins) { invalidate('warehouse-bins'); setVer((v) => v + 1); } };
  return { whHasBins, required, options, short, suggest, reload };
}
