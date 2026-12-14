import type { ReactNode } from 'react';
import { exportBlocked, useReports } from '../lib/reportCenter';

/**
 * Nút xuất / in riêng của màn báo cáo (BCTC, tờ khai XML, bảng kê PDF…): ẩn khi đơn vị đặt báo cáo "chỉ xem" (195) — máy chủ vẫn chặn 403.
 * screen: mã báo cáo (mặc định màn đang mở).
 */
export function ExportOnly({ screen, children }: { screen?: string; children: ReactNode }) {
  useReports();
  return exportBlocked(screen) ? null : <>{children}</>;
}
