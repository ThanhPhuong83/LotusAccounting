import { ApiError, api } from '../lib/api';
import { getSession } from '../lib/session';

// ================================================================ Bán hàng hiện trường trên điện thoại (310): gọi /dms/field (giao hàng 318: /dms/deliver) bằng tài khoản người dùng, hàng đợi khi mất mạng

const key = (k: string) => { const s = getSession(); return `erp.ban.${s?.user.id ?? 0}.${s?.companyId ?? 0}.${k}`; };

export const uuid = () => (crypto.randomUUID ? crypto.randomUUID() : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => { const r = (Math.random() * 16) | 0; return (c === 'x' ? r : (r & 3) | 8).toString(16); }));

/** background: lượt tự hỏi định kỳ — máy chủ không tính là người dùng thao tác. */
export const call = <T,>(path: string, body?: unknown, background = false): Promise<T> =>
  api<T>((path.startsWith('/deliver') ? '/dms' : '/dms/field') + path, body === undefined ? { headers: background ? { 'X-Background': '1' } : {} } : { method: 'POST', body });

type Item = { id: string; path: string; body: unknown; label: string };
const read = (): Item[] => { try { return JSON.parse(localStorage.getItem(key('queue')) ?? '[]'); } catch { return []; } };
function write(q: Item[]) {
  try { localStorage.setItem(key('queue'), JSON.stringify(q)); }
  catch { throw new ApiError('Bộ nhớ điện thoại đầy — có mạng gửi các thao tác chờ rồi làm tiếp.', 400); }
}
export const queueSize = () => read().length;
export const queued = () => read();

export function enqueue(path: string, body: unknown, label: string) {
  write([...read(), { id: uuid(), path, body, label }]);
}

const offline = (e: unknown) => e instanceof ApiError && (e.status === 0 || e.status >= 500);

/**
 * Thao tác ghi: còn thao tác chờ thì xếp sau (giữ đúng thứ tự); không thì gửi ngay để có kết quả (khoảng cách, số đơn…).
 * Mất mạng / máy chủ lỗi thì đưa vào hàng đợi; lỗi nghiệp vụ (4xx) báo ngay. Máy chủ bỏ qua thao tác đã nhận nhờ mã thao tác (client_id).
 */
export async function send<T>(path: string, body: unknown, label: string): Promise<{ queued: true } | { queued: false; data: T }> {
  if (queueSize() > 0) { enqueue(path, body, label); return { queued: true }; }
  try { return { queued: false, data: await call<T>(path, body) }; }
  catch (e) { if (!offline(e)) throw e; enqueue(path, body, label); return { queued: true }; }
}

/** Gửi hết hàng đợi theo thứ tự. Lỗi nghiệp vụ thì bỏ thao tác đó và trả lời báo; mất mạng thì dừng, giữ phần còn lại. */
export async function flush(): Promise<string[]> {
  const errors: string[] = [];
  for (;;) {
    const q = read();
    if (q.length === 0) return errors;
    try { await call(q[0].path, q[0].body); }
    catch (e) {
      if (offline(e) || (e instanceof ApiError && e.status === 401)) return errors;
      errors.push(`${q[0].label}: ${(e as Error).message}`);
    }
    write(read().filter((x) => x.id !== q[0].id));
  }
}

export const saveCache = (k: string, v: unknown) => { try { if (v === null) localStorage.removeItem(key(`cache.${k}`)); else localStorage.setItem(key(`cache.${k}`), JSON.stringify(v)); } catch { /* đầy bộ nhớ */ } };
export function loadCache<T>(k: string): T | null { try { const v = localStorage.getItem(key(`cache.${k}`)); return v ? (JSON.parse(v) as T) : null; } catch { return null; } }

/** Vị trí hiện tại — chỉ gọi khi bấm thao tác (vào / ra điểm, cập nhật vị trí), không theo dõi liên tục. Từ chối / không lấy được thì null. */
export function position(): Promise<{ lat: number; lng: number; accuracy: number } | null> {
  if (!navigator.geolocation) return Promise.resolve(null);
  return new Promise((ok) => navigator.geolocation.getCurrentPosition(
    (p) => ok({ lat: Number(p.coords.latitude.toFixed(6)), lng: Number(p.coords.longitude.toFixed(6)), accuracy: Math.round(p.coords.accuracy) }),
    () => ok(null), { enableHighAccuracy: true, timeout: 15000, maximumAge: 30000 }));
}

/** Giờ hiện tại có trong giờ làm [từ, đến) của đơn vị không (ngoài giờ làm không lấy vị trí). */
export function inWorkHours(from: string, to: string, now = new Date()) {
  const m = now.getHours() * 60 + now.getMinutes();
  const t = (s: string) => { const [h, mm] = s.split(':').map(Number); return h * 60 + mm; };
  return m >= t(from) && m < t(to);
}

/** Thu nhỏ ảnh chụp (cạnh dài 1.280 px, JPEG 70%) để gửi nhanh và giữ được trong hàng đợi khi mất mạng. */
export async function compress(file: File, max = 1280, quality = 0.7): Promise<string> {
  const url = URL.createObjectURL(file);
  try {
    const img = await new Promise<HTMLImageElement>((ok, bad) => { const i = new Image(); i.onload = () => ok(i); i.onerror = () => bad(new Error('Không đọc được ảnh.')); i.src = url; });
    const k = Math.min(1, max / Math.max(img.naturalWidth, img.naturalHeight));
    const c = document.createElement('canvas');
    c.width = Math.round(img.naturalWidth * k); c.height = Math.round(img.naturalHeight * k);
    c.getContext('2d')?.drawImage(img, 0, 0, c.width, c.height);
    return c.toDataURL('image/jpeg', quality);
  } finally { URL.revokeObjectURL(url); }
}

/** Mở ứng dụng bản đồ của điện thoại chỉ đường tới điểm bán (có toạ độ) hoặc tìm theo địa chỉ. */
export const directions = (lat: number | null, lng: number | null, address: string | null) =>
  lat != null && lng != null ? `https://www.google.com/maps/dir/?api=1&destination=${lat},${lng}`
    : address ? `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(address)}` : null;
