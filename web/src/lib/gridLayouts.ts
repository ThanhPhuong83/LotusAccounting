import { useEffect, useState } from 'react';
import { get } from './api';
import { getSession } from './session';

/** Cấu hình cột bảng lưới theo đơn vị (209): quản trị đặt; mọi người dùng của đơn vị thấy theo. Khoá = storageKey của lưới. */
export type GridLayout = { grid_key: string; hidden: string[]; col_order: string[]; titles: Record<string, string>; widths: Record<string, number>;
  frozen: number | null; updated_at: string; updated_by: string | null };

let state: { companyId: number | null; map: Map<string, GridLayout>; loading: Promise<void> | null } = { companyId: null, map: new Map(), loading: null };
const listeners = new Set<() => void>();
const emit = () => listeners.forEach((l) => l());

/** Nạp lại (đổi đơn vị / sau khi quản trị lưu). Lỗi: coi như chưa cấu hình. */
export function refreshGridLayouts() {
  const cid = getSession()?.companyId ?? null;
  if (!cid) return Promise.resolve();
  const p = get<GridLayout[]>('/grid-layouts').then(
    (rows) => { if (getSession()?.companyId === cid) state = { companyId: cid, map: new Map(rows.map((r) => [r.grid_key, r])), loading: null }; },
    () => { state = { companyId: cid, map: new Map(), loading: null }; },
  ).then(emit);
  state = { ...state, loading: p };
  return p;
}

/** Cấu hình của một bảng (undefined = chưa cấu hình / chưa nạp xong); tự nạp khi đổi đơn vị. */
export function useGridLayout(key: string | undefined) {
  const [, setV] = useState(0);
  useEffect(() => {
    const l = () => setV((v) => v + 1);
    listeners.add(l);
    const cid = getSession()?.companyId ?? null;
    if (key && cid && state.companyId !== cid && !state.loading) void refreshGridLayouts();
    return () => { listeners.delete(l); };
  }, [key]);
  const cid = getSession()?.companyId ?? null;
  return key && state.companyId === cid ? state.map.get(key) : undefined;
}

/** Áp cấu hình: bỏ cột ẩn, xếp theo thứ tự (cột không có trong thứ tự giữ vị trí tương đối, xếp sau), đổi tên. */
export function applyGridLayout<C extends { key: string; title: string }>(cols: C[], l: GridLayout | undefined): C[] {
  if (!l) return cols;
  const hidden = new Set(l.hidden);
  const visible = cols.filter((c) => !hidden.has(c.key));
  if (visible.length === 0) return cols;
  const pos = new Map(l.col_order.map((k, i) => [k, i]));
  const ordered = visible
    .map((c, i) => ({ c, i }))
    .sort((a, b) => (pos.get(a.c.key) ?? 1000 + a.i) - (pos.get(b.c.key) ?? 1000 + b.i))
    .map((x) => x.c);
  return ordered.map((c) => (l.titles[c.key] ? { ...c, title: l.titles[c.key] } : c));
}
