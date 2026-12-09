import { getSession, setSession } from './session';

export class ApiError extends Error {
  constructor(message: string, public status: number) {
    super(message);
  }
}

type Query = Record<string, string | number | boolean | null | undefined>;

function buildUrl(path: string, query?: Query) {
  const url = new URL('/api' + path, window.location.origin);
  if (query)
    for (const [k, v] of Object.entries(query))
      if (v !== null && v !== undefined && v !== '') url.searchParams.set(k, String(v));
  return url.pathname + url.search;
}

export async function api<T = unknown>(
  path: string,
  opts: { method?: string; body?: unknown; query?: Query } = {},
): Promise<T> {
  const s = getSession();
  const headers: Record<string, string> = {};
  if (s?.token) headers['Authorization'] = `Bearer ${s.token}`;
  if (s?.companyId) headers['X-Company-Id'] = String(s.companyId);
  if (opts.body !== undefined) headers['Content-Type'] = 'application/json';

  let res: Response;
  try {
    res = await fetch(buildUrl(path, opts.query), {
      method: opts.method ?? 'GET',
      headers,
      body: opts.body === undefined ? undefined : JSON.stringify(opts.body),
    });
  } catch {
    throw new ApiError('Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.', 0);
  }

  if (res.status === 401 && s && path !== '/auth/login') {
    setSession(null);
    throw new ApiError('Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.', 401);
  }
  const text = await res.text();
  const data = text ? safeJson(text) : null;
  if (!res.ok) {
    const msg = (data && typeof data === 'object' && 'message' in data && String((data as { message: unknown }).message)) || `Lỗi ${res.status}`;
    throw new ApiError(msg, res.status);
  }
  // Danh sách / báo cáo chạm giới hạn số dòng của máy chủ: báo người dùng (ToastHost nghe sự kiện này).
  const cut = res.headers.get('X-Truncated');
  if (cut) window.dispatchEvent(new CustomEvent('erp:truncated', { detail: Number(cut) }));
  return data as T;
}

function safeJson(text: string) {
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}

export const get = <T,>(path: string, query?: Query) => api<T>(path, { query });
export const post = <T,>(path: string, body?: unknown) => api<T>(path, { method: 'POST', body: body ?? {} });
export const put = <T,>(path: string, body: unknown) => api<T>(path, { method: 'PUT', body });
export const del = <T,>(path: string) => api<T>(path, { method: 'DELETE' });

export function errorText(e: unknown) {
  return e instanceof Error ? e.message : String(e);
}

function authHeaders(): Record<string, string> {
  const s = getSession();
  const h: Record<string, string> = {};
  if (s?.token) h['Authorization'] = `Bearer ${s.token}`;
  if (s?.companyId) h['X-Company-Id'] = String(s.companyId);
  return h;
}

async function failText(res: Response) {
  const t = await res.text();
  const d = t ? safeJson(t) : null;
  return (d && typeof d === 'object' && 'message' in d && String((d as { message: unknown }).message)) || `Lỗi ${res.status}`;
}

/** Gửi tệp (multipart) — vd đọc bảng lương Excel. */
export async function upload<T>(path: string, file: File): Promise<T> {
  const fd = new FormData();
  fd.append('file', file);
  const res = await fetch('/api' + path, { method: 'POST', headers: authHeaders(), body: fd });
  if (!res.ok) throw new ApiError(await failText(res), res.status);
  return (await res.json()) as T;
}

/** Gửi nhiều tệp một lần (multipart, cùng tên trường) — vd gói hoá đơn mua. */
export async function uploadMany<T>(path: string, files: File[], field = 'files'): Promise<T> {
  const fd = new FormData();
  for (const f of files) fd.append(field, f);
  let res: Response;
  try {
    res = await fetch('/api' + path, { method: 'POST', headers: authHeaders(), body: fd });
  } catch {
    throw new ApiError('Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.', 0);
  }
  if (res.status === 413) throw new ApiError('Gửi lên quá lớn — chia nhỏ gói rồi nhập từng phần.', 413);
  if (!res.ok) throw new ApiError(await failText(res), res.status);
  return (await res.json()) as T;
}

/** Lấy nội dung tệp (xem trước tệp đính kèm…) kèm khoá đăng nhập. */
export async function getBlob(path: string): Promise<Blob> {
  let res: Response;
  try {
    res = await fetch('/api' + path, { headers: authHeaders() });
  } catch {
    throw new ApiError('Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.', 0);
  }
  if (!res.ok) throw new ApiError(await failText(res), res.status);
  return res.blob();
}

/** Tải tệp do máy chủ sinh (Excel…): GET khi không có body, POST JSON khi có. */
export async function download(path: string, fileName: string, body?: unknown) {
  const headers = authHeaders();
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  let res: Response;
  try {
    res = await fetch('/api' + path, { method: body === undefined ? 'GET' : 'POST', headers, body: body === undefined ? undefined : JSON.stringify(body) });
  } catch {
    throw new ApiError('Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.', 0);
  }
  if (!res.ok) throw new ApiError(await failText(res), res.status);
  const a = document.createElement('a');
  a.href = URL.createObjectURL(await res.blob());
  a.download = fileName;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 2000);
}

/**
 * Mở bản PDF của máy chủ trong thẻ mới. Cửa sổ được mở ngay lúc bấm (trước khi chờ mạng) để trình duyệt không chặn;
 * bị chặn thì tải tệp về.
 */
export async function openPdf(path: string, fileName: string) {
  const w = window.open('', '_blank');
  if (w) w.document.write('<p style="font-family:sans-serif;color:#555">Đang tạo bản in…</p>');
  try {
    let res: Response;
    try {
      res = await fetch('/api' + path, { headers: authHeaders() });
    } catch {
      throw new ApiError('Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.', 0);
    }
    if (!res.ok) throw new ApiError(await failText(res), res.status);
    const url = URL.createObjectURL(await res.blob());
    if (w) w.location.href = url;
    else {
      const a = document.createElement('a');
      a.href = url;
      a.download = fileName;
      a.click();
    }
    setTimeout(() => URL.revokeObjectURL(url), 60_000);
  } catch (e) {
    w?.close();
    throw e;
  }
}

export type XlsxColumn = { title: string; type?: string; width?: number };
/** Kết xuất Excel phía máy chủ (định dạng số tiền, tiêu đề, dòng tổng). */
export function exportXlsx(fileName: string, title: string, columns: XlsxColumn[], rows: unknown[][], totals?: unknown[] | null, subtitle?: string) {
  return download('/export/xlsx', fileName + '.xlsx', { title, subtitle: subtitle ?? null, columns, rows, totals: totals ?? null, file_name: fileName });
}

/** Kết xuất PDF phía máy chủ (cùng dữ liệu với Excel; bảng rộng tự in khổ ngang). */
export function exportPdf(fileName: string, title: string, columns: XlsxColumn[], rows: unknown[][], totals?: unknown[] | null, subtitle?: string) {
  return download('/export/pdf', fileName + '.pdf', { title, subtitle: subtitle ?? null, columns, rows, totals: totals ?? null, file_name: fileName });
}
