import { ApiError } from './api';
import { getSession } from './session';

/**
 * Báo lỗi JavaScript về máy chủ (192) — Hệ thống › Nhật ký lỗi hệ thống.
 * Mỗi lần tải trang tối đa 20 lần báo; cùng một lỗi chỉ báo một lần. Lỗi API (máy chủ đã ghi) và lỗi mạng không báo.
 */
const sent = new Set<string>();
let count = 0;

export type ClientError = { message: string; kind?: string; stack?: string; source?: string; line?: number; column?: number; component?: string };

export async function reportClientError(e: ClientError): Promise<string | null> {
  const message = (e.message || '').trim();
  if (!message) return null;
  const key = `${e.kind}|${message}|${(e.stack ?? '').split('\n')[1] ?? e.source ?? ''}`;
  if (sent.has(key) || count >= 20) return null;
  sent.add(key);
  count++;
  const s = getSession();
  const headers: Record<string, string> = { 'Content-Type': 'application/json' };
  if (s?.token) headers['Authorization'] = `Bearer ${s.token}`;
  if (s?.companyId) headers['X-Company-Id'] = String(s.companyId);
  try {
    const res = await fetch('/api/client-errors', {
      method: 'POST',
      headers,
      keepalive: true,
      body: JSON.stringify({
        message: message.slice(0, 2000), kind: e.kind, stack: e.stack?.slice(0, 12000), source: e.source, line: e.line, column: e.column,
        component: e.component?.slice(0, 6000), url: window.location.href,
      }),
    });
    if (!res.ok) return null;
    const d = (await res.json().catch(() => null)) as { error_ref?: string } | null;
    return d?.error_ref ?? null;
  } catch {
    return null;
  }
}

function fromUnknown(reason: unknown): ClientError | null {
  if (reason instanceof ApiError) return null;
  if (reason instanceof Error) {
    if (reason.name === 'AbortError') return null;
    return { message: reason.message || String(reason), kind: reason.name || 'Error', stack: reason.stack };
  }
  if (reason === undefined || reason === null) return null;
  return { message: typeof reason === 'string' ? reason : safeString(reason), kind: 'UnhandledRejection' };
}

function safeString(v: unknown) {
  try {
    return JSON.stringify(v).slice(0, 500);
  } catch {
    return String(v);
  }
}

/** Gắn bắt lỗi toàn trang (gọi một lần trong main.tsx). */
export function installErrorReporting() {
  window.addEventListener('error', (ev) => {
    // Lỗi tải tài nguyên (ảnh / script) không có ev.error và target không phải window — bỏ qua.
    if (!ev.message && !ev.error) return;
    const fromErr = ev.error instanceof Error ? fromUnknown(ev.error) : null;
    if (ev.error instanceof ApiError) return;
    void reportClientError(fromErr ?? { message: ev.message, kind: 'Error', source: ev.filename, line: ev.lineno, column: ev.colno });
  });
  window.addEventListener('unhandledrejection', (ev) => {
    const e = fromUnknown(ev.reason);
    if (e) void reportClientError({ ...e, kind: e.kind === 'Error' ? 'UnhandledRejection' : e.kind });
  });
}
