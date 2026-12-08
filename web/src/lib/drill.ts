/** Chuyển sang màn khác kèm điều kiện (bấm đúp xem chi tiết từ báo cáo tổng hợp). */
export function drillTo(screenKey: string, params: Record<string, unknown>) {
  sessionStorage.setItem('erp.drill.' + screenKey, JSON.stringify(params));
  window.location.hash = '#/' + screenKey;
}

export function takeDrill<T>(screenKey: string): T | null {
  const k = 'erp.drill.' + screenKey;
  const raw = sessionStorage.getItem(k);
  if (!raw) return null;
  // Xoá trễ: StrictMode gọi hàm khởi tạo useState hai lần, cả hai phải đọc được.
  setTimeout(() => sessionStorage.removeItem(k), 0);
  try {
    return JSON.parse(raw) as T;
  } catch {
    return null;
  }
}
