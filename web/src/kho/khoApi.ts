// ================================================================ Máy cầm tay kho (307): gọi máy chủ bằng mã máy, hàng đợi khi mất mạng

const TOKEN = 'erp.kho.token';
const QUEUE = 'erp.kho.queue';
const CACHE = 'erp.kho.cache';

export class KhoError extends Error {
  constructor(message: string, public status: number) { super(message); }
}

export const getToken = () => localStorage.getItem(TOKEN);
export const setToken = (t: string | null) => (t ? localStorage.setItem(TOKEN, t.trim()) : localStorage.removeItem(TOKEN));
export const uuid = () => (crypto.randomUUID ? crypto.randomUUID() : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => { const r = (Math.random() * 16) | 0; return (c === 'x' ? r : (r & 3) | 8).toString(16); }));

export async function call<T>(path: string, body?: unknown): Promise<T> {
  let res: Response;
  try {
    res = await fetch('/api/wms-device' + path, { method: body === undefined ? 'GET' : 'POST', headers: { 'X-Wms-Token': getToken() ?? '', ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
      body: body === undefined ? undefined : JSON.stringify(body) });
  } catch {
    throw new KhoError('Mất kết nối máy chủ.', 0);
  }
  const text = await res.text();
  if (!res.ok) {
    let msg = `Lỗi ${res.status}`;
    try { msg = JSON.parse(text).message ?? msg; } catch { /* không phải JSON */ }
    throw new KhoError(msg, res.status);
  }
  return (text ? JSON.parse(text) : null) as T;
}

type Item = { id: string; path: string; body: unknown; label: string };
const read = (): Item[] => { try { return JSON.parse(localStorage.getItem(QUEUE) ?? '[]'); } catch { return []; } };
const write = (q: Item[]) => localStorage.setItem(QUEUE, JSON.stringify(q));
export const queueSize = () => read().length;
export const queued = () => read();

/** Thao tác ghi (quét nhận, xác nhận cất): đưa vào hàng đợi rồi gửi. Mất mạng thì giữ lại, có mạng gửi bù đúng thứ tự (máy chủ bỏ qua thao tác đã nhận nhờ client_id). */
export function enqueue(path: string, body: unknown, label: string) {
  write([...read(), { id: uuid(), path, body, label }]);
}

/** Gửi hết hàng đợi. Lỗi nghiệp vụ (4xx) thì bỏ thao tác đó, trả lời báo; mất mạng / lỗi máy chủ thì dừng, giữ phần còn lại. */
export async function flush(): Promise<string[]> {
  const errors: string[] = [];
  for (;;) {
    const q = read();
    if (q.length === 0) return errors;
    try {
      await call(q[0].path, q[0].body);
    } catch (e) {
      const err = e as KhoError;
      if (err.status === 0 || err.status >= 500 || err.status === 401) return errors;
      errors.push(`${q[0].label}: ${err.message}`);
    }
    write(read().filter((x) => x.id !== q[0].id));
  }
}

export const saveCache = (key: string, v: unknown) => { try { localStorage.setItem(`${CACHE}.${key}`, JSON.stringify(v)); } catch { /* đầy bộ nhớ */ } };
export function loadCache<T>(key: string): T | null { try { const v = localStorage.getItem(`${CACHE}.${key}`); return v ? (JSON.parse(v) as T) : null; } catch { return null; } }
