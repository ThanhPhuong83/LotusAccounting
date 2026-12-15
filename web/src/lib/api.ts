import { getSession, setSession } from './session';
import { reportApiError } from './helpChatBus';

export class ApiError extends Error {
  constructor(message: string, public status: number) {
    super(message);
  }
}

/** Lý do phiên kết thúc — màn đăng nhập đọc rồi xoá. */
export const LOGOUT_REASON_KEY = 'erp.logoutReason';

/** Đăng xuất: kết thúc phiên ở máy chủ (không chờ được cũng xoá phiên trên trình duyệt). */
export async function logout() {
  let url: string | null = null;
  try {
    url = (await api<{ logout_url?: string | null } | null>('/auth/logout', { method: 'POST', body: {} }))?.logout_url ?? null;
  } catch {
    /* máy chủ không phản hồi / phiên đã hết — vẫn xoá phiên cục bộ */
  }
  setSession(null);
  // Phiên SSO với nhà cung cấp bật đăng xuất cả nhà cung cấp (214): chuyển sang trang đăng xuất của nhà cung cấp (quay về trang chủ sau đó).
  if (url && /^https?:\/\//.test(url)) window.location.assign(url);
}

type Query = Record<string, string | number | boolean | null | undefined>;

function buildUrl(path: string, query?: Query) {
  const url = new URL('/api' + path, window.location.origin);
  if (query)
    for (const [k, v] of Object.entries(query))
      if (v !== null && v !== undefined && v !== '') url.searchParams.set(k, String(v));
  return url.pathname + url.search;
}

/** Mã thiết bị ngẫu nhiên của trình duyệt (212) — máy chủ nhận biết đăng nhập từ thiết bị mới. */
function deviceId() {
  try {
    let id = localStorage.getItem('erp.device');
    if (!id) {
      id = Array.from(crypto.getRandomValues(new Uint8Array(16)), (b) => b.toString(16).padStart(2, '0')).join('');
      localStorage.setItem('erp.device', id);
    }
    return id;
  } catch {
    return '';
  }
}

export async function api<T = unknown>(
  path: string,
  opts: { method?: string; body?: unknown; query?: Query; headers?: Record<string, string> } = {},
): Promise<T> {
  const s = getSession();
  const headers: Record<string, string> = { ...opts.headers };
  if (s?.token) headers['Authorization'] = `Bearer ${s.token}`;
  if (s?.companyId) headers['X-Company-Id'] = String(s.companyId);
  headers['X-Screen'] = screenKey();
  if (path.startsWith('/auth/')) headers['X-Erp-Device'] = deviceId();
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
    // Máy chủ trả lý do kết thúc phiên (181: bị thu hồi, đăng nhập nơi khác, không thao tác…) — màn đăng nhập hiện lại một lần.
    const body = safeJson(await res.text());
    const msg = (body && typeof body === 'object' && 'message' in body && String((body as { message: unknown }).message)) || 'Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.';
    sessionStorage.setItem(LOGOUT_REASON_KEY, msg);
    setSession(null);
    throw new ApiError(msg, 401);
  }
  const text = await res.text();
  const data = text ? safeJson(text) : null;
  if (!res.ok) {
    const message = bodyMessage(data, res.status);
    reportApiError({ message, status: res.status, path });
    throw new ApiError(message, res.status);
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

export const get = <T,>(path: string, query?: Query, headers?: Record<string, string>) => api<T>(path, { query, headers });
/** Lượt tự hỏi định kỳ (chuông thông báo…): máy chủ không tính là người dùng thao tác, phiên vẫn tự kết thúc theo chính sách. */
export const BACKGROUND = { 'X-Background': '1' };
export const post = <T,>(path: string, body?: unknown, headers?: Record<string, string>) => api<T>(path, { method: 'POST', body: body ?? {}, headers });

// 194: máy chủ trả mã lần nhập (X-Import-Run) cho mỗi lần gửi tệp nhập — lần lập chứng từ từ hoá đơn XML gửi lại mã này để gắn vào đúng lần đọc tệp.
let lastImportRun: string | null = null;
/** Mã lần nhập của lần gửi tệp gần nhất (upload / uploadMany / postForm), lấy xong thì xoá. */
export function takeImportRun(): string | null {
  const r = lastImportRun;
  lastImportRun = null;
  return r;
}
function keepRun(res: Response) {
  lastImportRun = res.headers.get('X-Import-Run');
}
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
  h['X-Screen'] = screenKey();
  return h;
}

/** Màn đang mở (195): máy chủ xét quyền xuất của báo cáo khi xuất từ lưới (/export/*) và ghi nhật ký xuất đúng báo cáo. */
function screenKey() {
  return window.location.hash.replace(/^#\/?/, '').split('?')[0].slice(0, 80);
}

/**
 * Gọi API trả lời dạng luồng (text/event-stream): gọi onEvent(tên sự kiện, dữ liệu JSON) theo thứ tự tới khi máy chủ đóng luồng.
 * Lỗi trước khi mở luồng (trả JSON) ném ApiError như api(); huỷ bằng signal → ném DOMException AbortError.
 */
export async function postStream(path: string, body: unknown, onEvent: (event: string, data: unknown) => void, signal?: AbortSignal): Promise<void> {
  const s = getSession();
  let res: Response;
  try {
    res = await fetch('/api' + path, { method: 'POST', headers: { ...authHeaders(), 'Content-Type': 'application/json' }, body: JSON.stringify(body), signal });
  } catch (e) {
    if (e instanceof DOMException && e.name === 'AbortError') throw e;
    throw new ApiError('Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.', 0);
  }
  if (res.status === 401 && s) {
    const msg = await failText(res);
    sessionStorage.setItem(LOGOUT_REASON_KEY, msg);
    setSession(null);
    throw new ApiError(msg, 401);
  }
  if (!res.ok) throw new ApiError(await failText(res), res.status);
  if (!(res.headers.get('Content-Type') ?? '').startsWith('text/event-stream') || !res.body) throw new ApiError('Máy chủ không trả lời dạng luồng.', 502);
  const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
  let buf = '';
  for (;;) {
    const { value, done } = await reader.read();
    if (done) break;
    buf += value;
    let cut: number;
    while ((cut = buf.indexOf('\n\n')) >= 0) {
      const block = buf.slice(0, cut);
      buf = buf.slice(cut + 2);
      let name = 'message';
      const data: string[] = [];
      for (const line of block.split('\n')) {
        if (line.startsWith('event:')) name = line.slice(6).trim();
        else if (line.startsWith('data:')) data.push(line.slice(5).replace(/^ /, ''));
      }
      if (data.length) onEvent(name, safeJson(data.join('\n')));
    }
  }
}

/** Lỗi không kèm thông điệp JSON (trang lỗi của máy chủ web: quá lớn, máy chủ chưa chạy, quá thời gian). */
function statusText(status: number) {
  switch (status) {
    case 413:
      return 'Dữ liệu gửi lên quá lớn — hãy lọc bớt hoặc chia nhỏ rồi thử lại.';
    case 502:
    case 503:
      return 'Máy chủ ứng dụng đang khởi động lại hoặc chưa chạy — thử lại sau ít phút.';
    case 504:
      return 'Máy chủ xử lý quá lâu — hãy thu hẹp khoảng ngày / lọc bớt rồi thử lại.';
    default:
      return `Lỗi ${status}`;
  }
}

async function failText(res: Response) {
  const t = await res.text();
  const d = t ? safeJson(t) : null;
  const message = bodyMessage(d, res.status);
  // Hộp chat hướng dẫn (241): ghi lỗi gần nhất để người dùng bấm Giải thích. Phiên hết hạn (401) bus tự bỏ qua.
  let path: string | undefined;
  try { path = new URL(res.url).pathname.replace(/^\/api/, ''); } catch { /* không có địa chỉ: vẫn ghi lỗi */ }
  reportApiError({ message, status: res.status, path });
  return message;
}

/** Câu báo lỗi từ thân trả về; lỗi hệ thống có mã lỗi (192) thì kèm mã để người dùng báo quản trị. */
function bodyMessage(d: unknown, status: number) {
  const o = d && typeof d === 'object' ? (d as { message?: unknown; error_ref?: unknown }) : null;
  const msg = (o && o.message !== undefined && String(o.message)) || statusText(status);
  const ref = o && typeof o.error_ref === 'string' ? o.error_ref : '';
  return ref && !msg.includes(ref) ? `${msg} (mã lỗi ${ref})` : msg;
}

/**
 * Thân JSON lớn (bảng kết xuất cả năm) nén gzip trước khi gửi: lọt giới hạn tải lên của máy chủ web (25 MB) và gửi nhanh hơn
 * ~8 lần; máy chủ giải nén (giới hạn sau giải nén riêng từng chức năng). Trình duyệt quá cũ không có CompressionStream thì gửi thường.
 */
const GZIP_MIN_CHARS = 64 * 1024;
async function jsonBody(body: unknown): Promise<{ data: BodyInit; gzip: boolean }> {
  const text = JSON.stringify(body);
  if (text.length < GZIP_MIN_CHARS || typeof CompressionStream === 'undefined') return { data: text, gzip: false };
  try {
    const stream = new Blob([text]).stream().pipeThrough(new CompressionStream('gzip'));
    return { data: await new Response(stream).blob(), gzip: true };
  } catch {
    return { data: text, gzip: false };
  }
}

/** Gửi tệp (multipart) — vd đọc bảng lương Excel. */
export async function upload<T>(path: string, file: File): Promise<T> {
  const fd = new FormData();
  fd.append('file', file);
  const res = await fetch('/api' + path, { method: 'POST', headers: authHeaders(), body: fd });
  keepRun(res);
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
  keepRun(res);
  if (res.status === 413) throw new ApiError('Gửi lên quá lớn — chia nhỏ gói rồi nhập từng phần.', 413);
  if (!res.ok) throw new ApiError(await failText(res), res.status);
  return (await res.json()) as T;
}

/** Gửi biểu mẫu multipart tự dựng (trường + tệp) — vd từng phần của gói lớn. */
export async function postForm<T>(path: string, fd: FormData): Promise<T> {
  let res: Response;
  try {
    res = await fetch('/api' + path, { method: 'POST', headers: authHeaders(), body: fd });
  } catch {
    throw new ApiError('Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.', 0);
  }
  keepRun(res);
  if (res.status === 413) throw new ApiError('Gửi lên quá lớn.', 413);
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

/** Tải tệp do máy chủ sinh (Excel…): GET khi không có body, POST JSON khi có (thân lớn nén gzip). */
export async function download(path: string, fileName: string, body?: unknown) {
  const headers = authHeaders();
  let payload: BodyInit | undefined;
  if (body !== undefined) {
    const b = await jsonBody(body);
    headers['Content-Type'] = 'application/json';
    if (b.gzip) headers['Content-Encoding'] = 'gzip';
    payload = b.data;
  }
  let res: Response;
  try {
    res = await fetch('/api' + path, { method: body === undefined ? 'GET' : 'POST', headers, body: payload });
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
/** Giới hạn số dòng của máy chủ (Excel.MaxRows / Pdf.MaxRows) — kiểm trước để báo ngay, không gửi bảng lớn đi rồi mới bị từ chối. */
export const EXPORT_MAX_ROWS = { xlsx: 500_000, pdf: 10_000 } as const;
/** Kết xuất Excel phía máy chủ (định dạng số tiền, tiêu đề, dòng tổng). */
export function exportXlsx(fileName: string, title: string, columns: XlsxColumn[], rows: unknown[][], totals?: unknown[] | null, subtitle?: string) {
  return download('/export/xlsx', fileName + '.xlsx', { title, subtitle: subtitle ?? null, columns, rows, totals: totals ?? null, file_name: fileName });
}

/** Kết xuất PDF phía máy chủ (cùng dữ liệu với Excel; bảng rộng tự in khổ ngang). */
export function exportPdf(fileName: string, title: string, columns: XlsxColumn[], rows: unknown[][], totals?: unknown[] | null, subtitle?: string) {
  return download('/export/pdf', fileName + '.pdf', { title, subtitle: subtitle ?? null, columns, rows, totals: totals ?? null, file_name: fileName });
}

/** Mã có dấu "/" (mã màn hình, khoá bảng) đặt vào đường dẫn API: mã hoá từng đoạn, giữ "/" (máy chủ nhận bằng route {**key}). */
export const keyPath = (key: string) => key.split('/').map(encodeURIComponent).join('/');
