import { useEffect, useState } from 'react';
import { Download, History, RefreshCw, Undo2 } from 'lucide-react';
import { confirmDialog, Dialog, Empty, toast } from './ui';
import { download, errorText, get, post } from '../lib/api';
import { fmtDateTime } from '../lib/format';
import { can } from '../lib/session';

export type ImportRun = {
  id: number; company_id: number; user_id: number | null; username: string | null; user_name: string | null; source: string; source_label: string; screen: string;
  undoable: boolean; mode: 'preview' | 'apply'; status: 'ok' | 'partial' | 'error' | 'failed'; http_status: number; message: string | null; error_ref: string | null;
  total_rows: number; created_count: number; updated_count: number; error_count: number; warning_count: number; started_at: string; duration_ms: number;
  file_name: string | null; file_count: number; file_size: number; file_sha256: string | null; file_stored: boolean; file_note: string | null;
  file_deleted_at: string | null; undone_at: string | null; undo_summary: string | null; docs: number;
};
type Issue = { row: string | null; key: string | null; message: string; level: 'error' | 'warn' };
type RunDetail = ImportRun & { issues: Issue[]; options: Record<string, string>; ip: string | null; undone_by_name: string | null };
type Doc = { id: number; doc_kind: string; doc_id: number; doc_no: string | null; undo_status: string | null; undo_note: string | null; voucher_type: string | null; exists_now: boolean };
export type RunPage = { total: number; page: number; size: number; rows: ImportRun[]; file_retention_days: number };

export const STATUS_LABEL: Record<string, string> = { ok: 'Thành công', partial: 'Một phần', error: 'Có lỗi', failed: 'Bị từ chối' };
const STATUS_CLASS: Record<string, string> = { ok: 'badge-ok', partial: 'badge-warn', error: 'badge-err', failed: 'badge-err' };
const DOC_KIND: Record<string, string> = { voucher: 'Chứng từ', trade: 'Chứng từ', statement: 'Sao kê', input_invoice: 'Hoá đơn đầu vào' };
const UNDO_LABEL: Record<string, string> = { deleted: 'Đã xoá', skipped: 'Bỏ qua', gone: 'Không còn' };

export function fileSize(b: number | null | undefined) {
  if (!b) return '';
  const u = ['B', 'KB', 'MB', 'GB'];
  let v = b, i = 0;
  while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
  return i === 0 ? `${b} B` : `${v.toLocaleString('vi-VN', { maximumFractionDigits: 1 })} ${u[i]}`;
}
const n = (v: number) => v.toLocaleString('vi-VN');

export function RunStatus({ r }: { r: Pick<ImportRun, 'status' | 'mode' | 'undone_at'> }) {
  return (
    <span style={{ whiteSpace: 'nowrap' }}>
      <span className={'badge ' + STATUS_CLASS[r.status]}>{STATUS_LABEL[r.status] ?? r.status}</span>
      {r.mode === 'preview' && <span className="badge" style={{ marginLeft: 4 }}>Kiểm tra thử</span>}
      {r.undone_at && <span className="badge badge-warn" style={{ marginLeft: 4 }}>Đã hoàn tác</span>}
    </span>
  );
}

export function RunCounts({ r }: { r: ImportRun }) {
  const parts: string[] = [];
  if (r.total_rows) parts.push(`${n(r.total_rows)} dòng`);
  if (r.created_count) parts.push(`${r.mode === 'preview' ? 'sẽ tạo' : 'tạo'} ${n(r.created_count)}`);
  if (r.updated_count) parts.push(`${r.mode === 'preview' ? 'sẽ sửa' : 'sửa'} ${n(r.updated_count)}`);
  return (
    <span className="small">
      {parts.join(' · ')}
      {r.error_count > 0 && <span className="el-err"> · {n(r.error_count)} lỗi</span>}
      {r.warning_count > 0 && <span className="ih-warn"> · {n(r.warning_count)} cảnh báo</span>}
    </span>
  );
}

export function RunFile({ r }: { r: ImportRun }) {
  if (!r.file_name) return <span className="muted small">—</span>;
  return (
    <span className="small el-loc">
      {r.file_name}{r.file_size ? <span className="muted"> · {fileSize(r.file_size)}</span> : null}
      {!r.file_stored && r.file_note && <div className="muted">{r.file_note}</div>}
      {r.file_deleted_at && <div className="muted">Tệp gốc đã tự xoá {fmtDateTime(r.file_deleted_at)}</div>}
    </span>
  );
}

/** Danh sách lần nhập (của chính mình, hoặc mọi người khi all) — dùng ở nút Lịch sử nhập trên màn nhập. */
export function ImportHistoryDialog({ source, title, onClose }: { source: string; title?: string; onClose: () => void }) {
  const [data, setData] = useState<RunPage | null>(null);
  const [status, setStatus] = useState('');
  const [mode, setMode] = useState('');
  const [open, setOpen] = useState<number | null>(null);
  async function load() {
    try { setData(await get<RunPage>('/import-history', { source, status: status || undefined, mode: mode || undefined, size: 100 })); }
    catch (e) { toast(errorText(e), 'error'); }
  }
  useEffect(() => { load(); }, [status, mode]);
  return (
    <Dialog title={<><History size={16} /> {title ?? 'Lịch sử nhập của tôi'}</>} onClose={onClose} width={1000}>
      <div className="toolbar" style={{ padding: '0 0 8px', flexWrap: 'wrap' }}>
        <div className="seg">
          {[['', 'Tất cả'], ['ok', 'Thành công'], ['partial', 'Một phần'], ['error', 'Có lỗi'], ['failed', 'Bị từ chối'], ['undone', 'Đã hoàn tác']].map(([v, l]) => (
            <button key={v} className={status === v ? 'on' : ''} onClick={() => setStatus(v)}>{l}</button>
          ))}
        </div>
        <select className="inp" value={mode} onChange={(e) => setMode(e.target.value)} style={{ width: 150 }}>
          <option value="">Ghi + kiểm tra thử</option><option value="apply">Chỉ lần ghi</option><option value="preview">Chỉ kiểm tra thử</option>
        </select>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={15} /></button>
        <span className="grow" />
        {data && <span className="muted small">Tệp gốc giữ {data.file_retention_days} ngày · đơn vị đang làm việc</span>}
      </div>
      {!data ? <div className="muted">Đang tải…</div> : data.rows.length === 0 ? <Empty text="Chưa có lần nhập nào." /> : (
        <div style={{ maxHeight: 'calc(60vh / var(--z, 1))', overflow: 'auto' }}>
          <table className="mini-table el-table" data-testid="ih-list">
            <thead><tr><th style={{ width: 130 }}>Lúc</th><th style={{ width: 200 }}>Kết quả</th><th style={{ width: 250 }}>Tệp</th><th style={{ width: 190 }}>Số liệu</th><th>Ghi chú</th></tr></thead>
            <tbody>
              {data.rows.map((r) => (
                <tr key={r.id} className="clickable" onClick={() => setOpen(r.id)} data-testid="ih-row">
                  <td className="small">{fmtDateTime(r.started_at)}{source.includes(',') || source.endsWith('*') ? <div className="muted">{r.source_label}</div> : null}</td>
                  <td><RunStatus r={r} /></td>
                  <td><RunFile r={r} /></td>
                  <td><RunCounts r={r} /></td>
                  <td className="small">{r.undo_summary ?? r.message}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {open !== null && <ImportRunDialog id={open} onClose={() => setOpen(null)} onChanged={load} />}
    </Dialog>
  );
}

/** Chi tiết một lần nhập: lỗi / cảnh báo theo dòng, chứng từ tạo ra, tải tệp gốc, hoàn tác. */
export function ImportRunDialog({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged?: () => void }) {
  const [d, setD] = useState<{ run: RunDetail; docs: Doc[] } | null>(null);
  const [busy, setBusy] = useState(false);
  async function load() {
    try { setD(await get<{ run: RunDetail; docs: Doc[] }>(`/import-history/${id}`)); }
    catch (e) { toast(errorText(e), 'error'); onClose(); }
  }
  useEffect(() => { load(); }, [id]);
  if (!d) return null;
  const r = d.run;
  const left = d.docs.filter((x) => x.undo_status !== 'deleted' && x.undo_status !== 'gone').length;
  const canUndo = r.undoable && left > 0 && can('voucher.edit');

  async function undo() {
    const ok = await confirmDialog(
      <>Xoá {left} {r.source === 'bank-statement' ? 'sao kê' : r.source === 'input-invoices' ? 'hoá đơn đầu vào' : 'chứng từ'} do lần nhập này tạo ra?
        <div className="muted small" style={{ marginTop: 6 }}>Xoá qua đúng kiểm tra như xoá tay (kỳ khoá sổ, phạm vi dữ liệu, chứng từ đang được dùng…).
          Chứng từ đã sửa / ghi sổ lại sau khi nhập được bỏ qua và báo lại.</div></>,
      { title: 'Hoàn tác lần nhập', okText: 'Hoàn tác', danger: true });
    if (!ok) return;
    setBusy(true);
    try {
      const res = await post<{ deleted: number; skipped: number; gone: number; summary: string }>(`/import-history/${id}/undo`);
      toast(res.summary, res.skipped ? 'warn' : 'ok');
      await load();
      onChanged?.();
    } catch (e) { toast(errorText(e), 'error'); }
    finally { setBusy(false); }
  }
  const fileName = r.file_count > 1 ? `nhap-${r.id}.zip` : r.file_name ?? `nhap-${r.id}`;
  const opts = Object.entries(r.options ?? {}).filter(([k]) => k !== 'apply');

  return (
    <Dialog title={`${r.source_label} — ${fmtDateTime(r.started_at)}`} onClose={onClose} width={960}
      footer={<>
        {r.file_stored && !r.file_deleted_at && (
          <button className="btn" onClick={() => download(`/import-history/${id}/file`, fileName).catch((e) => toast(errorText(e), 'error'))} data-testid="ih-file">
            <Download size={14} /> Tải tệp gốc</button>)}
        {canUndo && <button className="btn btn-danger" onClick={undo} disabled={busy} data-testid="ih-undo"><Undo2 size={14} /> Hoàn tác ({left})</button>}
        <span className="grow" />
        <button className="btn" onClick={onClose}>Đóng</button>
      </>}>
      <div className="ih-head" data-testid="ih-detail">
        <div><RunStatus r={r} /> <span className="muted small">HTTP {r.http_status} · {r.duration_ms.toLocaleString('vi-VN')} ms</span></div>
        <div className="small">Người nhập: <b>{r.user_name ?? r.username ?? '—'}</b>{r.ip && <span className="muted"> · {r.ip}</span>}</div>
        {r.message && <div className={r.status === 'failed' ? 'el-err' : ''}>{r.message}{r.error_ref && <span className="muted"> (mã lỗi {r.error_ref})</span>}</div>}
        <div><RunCounts r={r} /></div>
        <div><RunFile r={r} />{r.file_sha256 && <div className="muted small el-loc">SHA-256 {r.file_sha256}</div>}</div>
        {opts.length > 0 && <div className="muted small">Tham số: {opts.map(([k, v]) => `${k}=${v}`).join(', ')}</div>}
        {r.undone_at && <div className="ih-warn small">{r.undo_summary} — {r.undone_by_name ?? ''} {fmtDateTime(r.undone_at)}</div>}
        {!r.undoable && r.mode === 'apply' && <div className="muted small">Loại nhập này (danh mục / số dư đầu kỳ) không hoàn tác được — sửa / xoá trực tiếp ở danh mục.</div>}
      </div>
      {r.issues.length > 0 && <>
        <div className="el-sec">Lỗi / cảnh báo {r.issues.length >= 500 && <span className="muted small">(500 dòng đầu)</span>}</div>
        <div style={{ maxHeight: 240, overflow: 'auto' }}>
          <table className="mini-table el-table" data-testid="ih-issues">
            <thead><tr><th style={{ width: 90 }}>Dòng / tệp</th><th style={{ width: 130 }}>Mã</th><th>Nội dung</th></tr></thead>
            <tbody>
              {r.issues.map((x, i) => (
                <tr key={i}><td className="small">{x.row}</td><td className="small">{x.key}</td>
                  <td className={'small ' + (x.level === 'warn' ? 'ih-warn' : 'el-err')}>{x.message}</td></tr>
              ))}
            </tbody>
          </table>
        </div>
      </>}
      {d.docs.length > 0 && <>
        <div className="el-sec">Đã tạo ({d.docs.length})</div>
        <div style={{ maxHeight: 240, overflow: 'auto' }}>
          <table className="mini-table el-table" data-testid="ih-docs">
            <thead><tr><th style={{ width: 130 }}>Loại</th><th style={{ width: 180 }}>Số</th><th style={{ width: 100 }}>Hiện tại</th><th>Hoàn tác</th></tr></thead>
            <tbody>
              {d.docs.map((x) => (
                <tr key={x.id}>
                  <td className="small">{DOC_KIND[x.doc_kind] ?? x.doc_kind}{x.voucher_type ? ` ${x.voucher_type}` : ''}</td>
                  <td className="small">{x.doc_no ?? `#${x.doc_id}`}</td>
                  <td className="small">{x.exists_now ? 'Còn' : <span className="muted">Đã xoá</span>}</td>
                  <td className="small">{x.undo_status && <b className={x.undo_status === 'skipped' ? 'ih-warn' : ''}>{UNDO_LABEL[x.undo_status]}</b>} {x.undo_note}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </>}
    </Dialog>
  );
}

/** Nút "Lịch sử nhập" đặt trên màn nhập: lần nhập của chính người dùng ở đơn vị đang làm việc. source: mã nguồn ("import:*" = mọi loại danh mục). */
export function ImportHistoryButton({ source, title }: { source: string; title?: string }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button className="btn" onClick={() => setOpen(true)} data-testid="ih-open"><History size={15} /> Lịch sử nhập</button>
      {open && <ImportHistoryDialog source={source} title={title} onClose={() => setOpen(false)} />}
    </>
  );
}
