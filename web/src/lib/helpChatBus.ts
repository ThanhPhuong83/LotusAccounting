/**
 * Kênh nối hộp chat hướng dẫn (241) với phần còn lại của phần mềm — không import gì của app để api.ts dùng được:
 * - api.ts ghi lỗi gần nhất → biểu tượng hộp chat có chấm đỏ, mở ra có thẻ "Lỗi vừa gặp" + nút Giải thích.
 * - explainError / askHelpChat mở hộp chat và hỏi ngay.
 */

export type RecentError = { message: string; status?: number; path?: string; route: string; at: number };
export type HelpChatAsk = { question: string; query?: string; error?: RecentError };

const ERROR_EVENT = 'erp:help-chat-error';
const ASK_EVENT = 'erp:help-chat-ask';
/** Lỗi cũ hơn mức này coi như không còn liên quan tới thao tác đang làm. */
export const RECENT_ERROR_MS = 5 * 60_000;

let lastError: RecentError | null = null;

const currentRoute = () => window.location.hash.replace(/^#\/?/, '').split('?')[0];

/** Đường dẫn của chính hộp chat / trợ lý / hướng dẫn / chuông thông báo: lỗi ở đây tự báo, không mời "giải thích lỗi" vòng lặp. */
const IGNORED = /^\/(assistant|screen-guides|notifications)(\/|$|\?)/;

/** Ghi lỗi API gần nhất. Bỏ qua lỗi phiên (401) và mất kết nối (0) — không phải lỗi nghiệp vụ cần giải thích. */
export function reportApiError(info: { message?: string; status?: number; path?: string }) {
  const message = (info.message ?? '').trim();
  if (!message || !info.status || info.status === 401) return;
  if (info.path && IGNORED.test(info.path)) return;
  lastError = { message: message.slice(0, 400), status: info.status, path: info.path, route: currentRoute(), at: Date.now() };
  window.dispatchEvent(new CustomEvent<RecentError>(ERROR_EVENT, { detail: lastError }));
}

export function getRecentError(): RecentError | null {
  return lastError && Date.now() - lastError.at < RECENT_ERROR_MS ? lastError : null;
}

export function clearRecentError() {
  lastError = null;
  window.dispatchEvent(new CustomEvent<RecentError | null>(ERROR_EVENT, { detail: null }));
}

export function onRecentError(handler: (e: RecentError | null) => void) {
  const l = (e: Event) => handler((e as CustomEvent<RecentError | null>).detail);
  window.addEventListener(ERROR_EVENT, l);
  return () => window.removeEventListener(ERROR_EVENT, l);
}

export function askHelpChat(ask: HelpChatAsk) {
  window.dispatchEvent(new CustomEvent<HelpChatAsk>(ASK_EVENT, { detail: ask }));
}

export function onHelpChatAsk(handler: (ask: HelpChatAsk) => void) {
  const l = (e: Event) => handler((e as CustomEvent<HelpChatAsk>).detail);
  window.addEventListener(ASK_EVENT, l);
  return () => window.removeEventListener(ASK_EVENT, l);
}

/** Mở hộp chat và hỏi "lỗi này nghĩa là gì, xử lý thế nào". screenTitle: tên màn gặp lỗi (để câu hỏi dễ hiểu). */
export function explainError(screenTitle?: string) {
  const e = getRecentError();
  if (!e) return;
  const code = e.status ? ` (mã ${e.status})` : '';
  askHelpChat({
    question: `Mình vừa gặp lỗi ở màn ${screenTitle || e.route || 'đang mở'}: "${e.message}"${code}. Lỗi này nghĩa là gì và xử lý thế nào?`,
    // Tìm hướng dẫn theo nội dung lỗi, bỏ phần câu chữ chung để khỏi nhiễu xếp hạng.
    query: e.message,
    error: e,
  });
}
