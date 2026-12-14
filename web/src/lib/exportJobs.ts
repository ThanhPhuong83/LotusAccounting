import { useEffect } from 'react';
import { toast } from '../components/ui';
import { download, errorText, get, post } from './api';
import { getSession, subscribeSession } from './session';

/** Việc xuất nền báo cáo phân tích (197) — máy chủ chạy lại báo cáo và ghi tệp; tải ở /report-engine/exports/<id>/file khi xong. */
export type ExportJob = {
  id: number; report_code: string; report_title: string; file_name: string; status: 'queued' | 'running' | 'done' | 'error' | 'cancelled';
  rows: number | null; size: number | null; error: string | null; created_at: string; started_at: string | null; finished_at: string | null; expires_at: string;
};
export type ExportList = { enabled: boolean; keep_hours: number; items: ExportJob[] };

export const EXPORT_STATUS: Record<ExportJob['status'], string> = {
  queued: 'Đang chờ', running: 'Đang xuất', done: 'Xong', error: 'Lỗi', cancelled: 'Đã huỷ',
};

/** Việc do thẻ trình duyệt này đưa vào hàng chờ — chỉ thẻ đó tự tải tệp về khi xong (tránh nhiều thẻ cùng tải). Gắn đơn vị: danh sách theo đơn vị đang chọn. */
type Pending = { id: number; company: number | null };
const KEY = 'erp.exports.pending';
const EVENT = 'erp:export-queued';
const readPending = (): Pending[] => {
  try { const v = JSON.parse(sessionStorage.getItem(KEY) ?? '[]'); return Array.isArray(v) ? v : []; } catch { return []; }
};
const writePending = (l: Pending[]) => (l.length ? sessionStorage.setItem(KEY, JSON.stringify(l)) : sessionStorage.removeItem(KEY));

export const exportsList = () => get<ExportList>('/report-engine/exports');

/** Đưa yêu cầu xuất Excel (thân như POST /report-engine/<mã>/xlsx) vào hàng chờ; trình theo dõi tự tải tệp về khi xong. */
export async function queueExport(code: string, body: Record<string, unknown>) {
  const r = await post<{ id: number }>(`/report-engine/${code}/xlsx`, { ...body, background: true });
  writePending([...readPending(), { id: r.id, company: getSession()?.companyId ?? null }]);
  window.dispatchEvent(new CustomEvent(EVENT));
  return r.id;
}

export const downloadExport = (j: Pick<ExportJob, 'id' | 'file_name'>) => download(`/report-engine/exports/${j.id}/file`, j.file_name);

/**
 * Theo dõi việc xuất nền của thẻ này (gắn một lần ở khung ứng dụng): hỏi máy chủ mỗi 3 giây khi còn việc chờ của đơn vị đang chọn;
 * xong → tải tệp về + thông báo; lỗi → thông báo lỗi. Không có việc chờ thì không hỏi.
 */
export function useExportWatcher() {
  useEffect(() => {
    let timer: number | undefined;
    let busy = false;
    const tick = async () => {
      timer = undefined;
      const company = getSession()?.companyId ?? null;
      const mine = readPending().filter((p) => p.company === company);
      if (!getSession() || mine.length === 0 || busy) return;
      busy = true;
      try {
        const list = await exportsList();
        const byId = new Map(list.items.map((j) => [j.id, j]));
        const finished = new Set<number>();
        for (const p of mine) {
          const j = byId.get(p.id);
          if (!j) { finished.add(p.id); continue; }   // đã bị xoá / hết hạn
          if (j.status === 'done') {
            finished.add(p.id);
            try {
              await downloadExport(j);
              toast(`Đã xuất xong ${j.report_title} (${(j.rows ?? 0).toLocaleString('vi-VN')} dòng) — tệp đã tải về.`);
            } catch (e) {
              toast(`Đã xuất xong ${j.report_title} nhưng không tải được tệp: ${errorText(e)}. Mở Tệp xuất để tải lại.`, 'error');
            }
          } else if (j.status === 'error') {
            finished.add(p.id);
            toast(`Xuất nền ${j.report_title} lỗi: ${j.error ?? ''}`, 'error');
          } else if (j.status === 'cancelled') finished.add(p.id);
        }
        if (finished.size) writePending(readPending().filter((p) => !finished.has(p.id)));
      } catch {
        /* mất mạng / hết phiên: thử lại lượt sau */
      } finally {
        busy = false;
      }
      schedule(3000);
    };
    const schedule = (ms: number) => {
      const company = getSession()?.companyId ?? null;
      if (timer === undefined && readPending().some((p) => p.company === company)) timer = window.setTimeout(tick, ms);
    };
    const kick = () => schedule(1000);
    kick();
    window.addEventListener(EVENT, kick);
    const unsub = subscribeSession(kick);   // đổi đơn vị: theo dõi việc của đơn vị đó
    return () => {
      window.removeEventListener(EVENT, kick);
      unsub();
      if (timer !== undefined) window.clearTimeout(timer);
    };
  }, []);
}
