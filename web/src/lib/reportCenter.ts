import { useEffect, useState } from 'react';
import { get, post } from './api';
import { getSession } from './session';

/** Quyền + thông tin của một báo cáo cho người đang đăng nhập ở đơn vị đang làm việc (195). Mã = khoá màn hình. */
export type ReportMeta = {
  code: string;
  display_name: string | null;
  can_view: boolean;
  can_export: boolean;
  reason: string | null;
  enabled: boolean;
  confidential: boolean;
  favorite: boolean;
  uses: number;
  last_used: string | null;
};
export type ReportPreset = { id: number; screen_key: string; name: string; payload: string; created_at: string };
type State = { companyId: number | null; reports: Map<string, ReportMeta>; presets: ReportPreset[]; loaded: boolean };

let state: State = { companyId: null, reports: new Map(), presets: [], loaded: false };
const listeners = new Set<() => void>();
const emit = () => listeners.forEach((l) => l());

/** Nạp lại quyền báo cáo của tôi (khi vào / đổi đơn vị, sau khi quản trị sửa cấu hình). Lỗi: giữ nguyên, không chặn menu. */
export async function refreshReports() {
  const cid = getSession()?.companyId ?? null;
  if (!cid) return;
  try {
    const r = await get<{ reports: ReportMeta[]; presets: ReportPreset[] }>('/report-center/my');
    if (getSession()?.companyId !== cid) return;
    state = { companyId: cid, reports: new Map(r.reports.map((x) => [x.code, x])), presets: r.presets, loaded: true };
  } catch {
    state = { ...state, companyId: cid, loaded: true };
  }
  emit();
}

export function reportsState() {
  return state;
}

export function useReports() {
  const [, setV] = useState(0);
  useEffect(() => {
    const l = () => setV((v) => v + 1);
    listeners.add(l);
    return () => {
      listeners.delete(l);
    };
  }, []);
  return state;
}

export function reportMeta(code: string): ReportMeta | undefined {
  return state.reports.get(code);
}

/** Báo cáo bị tắt / không được cấp: ẩn khỏi menu, tìm kiếm. Chưa nạp xong hoặc không phải báo cáo: không ẩn. */
export function reportHidden(code: string) {
  const m = state.reports.get(code);
  return !!m && !m.can_view;
}

/** Tên hiển thị riêng của đơn vị (đổi tên báo cáo). */
export function reportTitle(code: string, fallback: string) {
  return state.reports.get(code)?.display_name || fallback;
}

/** Màn đang mở là báo cáo chỉ được xem (không xuất / in). */
export function exportBlocked(screenKey = currentScreenKey()) {
  const m = state.reports.get(screenKey);
  return !!m && m.can_view && !m.can_export;
}

export function currentScreenKey() {
  return window.location.hash.replace(/^#\/?/, '').split('?')[0];
}

export async function setFavorite(code: string, on: boolean) {
  await post('/report-center/favorites', { code, on });
  const m = state.reports.get(code);
  if (m) {
    state.reports.set(code, { ...m, favorite: on });
    state = { ...state };
    emit();
  }
}

/** Ghi lần mở báo cáo (dùng gần đây, nhật ký xem). Không chờ, lỗi bỏ qua. */
export function logReportUse(code: string) {
  const m = state.reports.get(code);
  if (!m || !m.can_view) return;
  post('/report-center/use', { code }).then(() => {
    state.reports.set(code, { ...m, uses: m.uses + 1, last_used: new Date().toISOString() });
    state = { ...state };
    emit();
  }, () => undefined);
}

/* ---------- Bộ lọc đã lưu mở từ Trung tâm báo cáo: màn báo cáo (ReportFrame) lấy khi mở ---------- */
const PRESET_KEY = 'erp.preset.';

export function openWithPreset(p: ReportPreset) {
  sessionStorage.setItem(PRESET_KEY + p.screen_key, p.payload);
  window.location.hash = '#/' + p.screen_key;
}

export function takePreset(screenKey: string): Record<string, unknown> | null {
  const k = PRESET_KEY + screenKey;
  const raw = sessionStorage.getItem(k);
  if (!raw) return null;
  // Xoá trễ: StrictMode gọi hàm khởi tạo hai lần, cả hai phải đọc được.
  setTimeout(() => sessionStorage.removeItem(k), 0);
  try {
    return JSON.parse(raw) as Record<string, unknown>;
  } catch {
    return null;
  }
}
