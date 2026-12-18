// ================================================================ Trạm ở xưởng (274): gọi máy chủ bằng mã trạm, hàng đợi khi mất mạng

const TOKEN = 'erp.station.token';
const QUEUE = 'erp.station.queue';
const CACHE = 'erp.station.cache';

export class StationError extends Error {
  constructor(message: string, public status: number) { super(message); }
}

export const getToken = () => localStorage.getItem(TOKEN);
export const setToken = (t: string | null) => (t ? localStorage.setItem(TOKEN, t.trim()) : localStorage.removeItem(TOKEN));
export const uuid = () => (crypto.randomUUID ? crypto.randomUUID() : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => { const r = (Math.random() * 16) | 0; return (c === 'x' ? r : (r & 3) | 8).toString(16); }));

export async function call<T>(path: string, body?: unknown): Promise<T> {
  let res: Response;
  try {
    res = await fetch('/api/station' + path, { method: body === undefined ? 'GET' : 'POST', headers: { 'X-Station-Token': getToken() ?? '', ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
      body: body === undefined ? undefined : JSON.stringify(body) });
  } catch {
    throw new StationError('Mất kết nối máy chủ.', 0);
  }
  const text = await res.text();
  if (!res.ok) {
    let msg = `Lỗi ${res.status}`;
    try { msg = JSON.parse(text).message ?? msg; } catch { /* không phải JSON */ }
    throw new StationError(msg, res.status);
  }
  return (text ? JSON.parse(text) : null) as T;
}

type Item = { id: string; path: string; body: unknown; label: string };
const read = (): Item[] => { try { return JSON.parse(localStorage.getItem(QUEUE) ?? '[]'); } catch { return []; } };
const write = (q: Item[]) => localStorage.setItem(QUEUE, JSON.stringify(q));
export const queueSize = () => read().length;

/** Thao tác ghi: đưa vào hàng đợi rồi gửi ngay. Mất mạng thì để lại, có mạng gửi bù theo đúng thứ tự (máy chủ bỏ qua thao tác đã nhận nhờ mã client_id). */
export function enqueue(path: string, body: unknown, label: string) {
  write([...read(), { id: uuid(), path, body, label }]);
}

/** Gửi hết hàng đợi. Lỗi nghiệp vụ (4xx) thì bỏ thao tác đó và trả về lời báo; mất mạng thì dừng, giữ phần còn lại. */
/** Gửi hàng đợi; trả lỗi từng việc và thông báo điểm bất thường tỷ lệ hỏng (295) máy chủ trả về khi ghi số. */
export async function flush(): Promise<{ errors: string[]; notices: string[] }> {
  const errors: string[] = [];
  const notices: string[] = [];
  for (;;) {
    const q = read();
    if (q.length === 0) return { errors, notices };
    try {
      const r = await call<{ spc_signals?: { message: string }[] } | null>(q[0].path, q[0].body);
      const sig = r?.spc_signals ?? [];
      if (sig.length) notices.push(`${q[0].label}: bất thường — ${sig.map((x) => x.message).join(' | ')}. Báo tổ trưởng, kiểm tra máy.`);
    } catch (e) {
      const err = e as StationError;
      if (err.status === 0 || err.status >= 500 || err.status === 401) return { errors, notices };
      errors.push(`${q[0].label}: ${err.message}`);
    }
    write(read().filter((x) => x.id !== q[0].id));
  }
}

export const saveCache = (key: string, v: unknown) => { try { localStorage.setItem(`${CACHE}.${key}`, JSON.stringify(v)); } catch { /* đầy bộ nhớ */ } };
export function loadCache<T>(key: string): T | null { try { const v = localStorage.getItem(`${CACHE}.${key}`); return v ? (JSON.parse(v) as T) : null; } catch { return null; } }
