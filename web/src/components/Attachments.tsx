import { useCallback, useEffect, useRef, useState, type DragEvent } from 'react';
import {
  ChevronLeft, ChevronRight, Download, File as FileIcon, FileArchive, FileCode2, FileImage, FileSpreadsheet, FileText, Paperclip, Trash2, Upload, X,
} from 'lucide-react';
import { confirmDialog, Dialog, Spinner, toast } from './ui';
import { del, download, errorText, get, getBlob, upload } from '../lib/api';
import { fmtDateTime } from '../lib/format';
import { can } from '../lib/session';

// ================================================================ Tệp đính kèm chứng từ, đơn hàng, tài sản, khế ước vay, đối tượng, đề nghị thu / chi
// Bản ghi đã lưu: tải lên ngay. Bản ghi mới: giữ tệp chờ, lưu xong mới tải (uploadPending).
// Máy chủ kiểm lại loại / nội dung / dung lượng; chỉ PDF và ảnh xem trực tiếp, XML / văn bản xem dạng chữ.

/** Chủ của tệp (máy chủ: AttachmentOwners) — đường dẫn API, quyền thêm tệp, tên gọi trong thông báo. */
export type AttachOwner = 'voucher' | 'order' | 'asset' | 'loan' | 'partner' | 'cash_request' | 'job' | 'qc' | 'close_task' | 'bom' | 'ncr' | 'dms_visit' | 'dms_request' | 'dms_outlet' | 'dms_delivery';
const OWNERS: Record<AttachOwner, { path: string; perm: string; label: string }> = {
  voucher: { path: '/vouchers', perm: 'voucher.edit', label: 'chứng từ' },
  order: { path: '/orders', perm: 'voucher.edit', label: 'đơn hàng' },
  asset: { path: '/assets', perm: 'cat.edit', label: 'tài sản' },
  loan: { path: '/loans', perm: 'cat.edit', label: 'khế ước vay' },
  partner: { path: '/partners', perm: 'cat.edit', label: 'đối tượng' },
  cash_request: { path: '/cash-requests', perm: 'voucher.edit', label: 'đề nghị thu / chi' },
  job: { path: '/jobs', perm: 'cat.edit', label: 'dự án, hợp đồng' },
  qc: { path: '/qc/inspections', perm: 'qc.edit', label: 'phiếu kiểm tra chất lượng' },
  close_task: { path: '/close/tasks', perm: 'voucher.view', label: 'việc khoá sổ' },
  bom: { path: '/boms/sets', perm: 'cat.edit', label: 'bộ định mức' },
  ncr: { path: '/qc/ncrs', perm: 'qc.edit', label: 'phiếu không phù hợp' },
  dms_visit: { path: '/dms/visits', perm: 'dms.manage', label: 'lần ghé điểm bán' },
  dms_request: { path: '/dms/requests', perm: 'dms.manage', label: 'đề xuất điểm bán' },
  dms_outlet: { path: '/dms/outlets', perm: 'dms.manage', label: 'điểm bán' },
  dms_delivery: { path: '/dms/deliveries', perm: 'dms.manage', label: 'lần giao hàng' },
};
export const ownerLabel = (o: AttachOwner) => OWNERS[o].label;
const filesPath = (o: AttachOwner, id: number) => `${OWNERS[o].path}/${id}/attachments`;

export type Attachment = {
  id: number; file_name: string; content_type: string; size_bytes: number; preview: 'image' | 'pdf' | 'text' | null;
  uploaded_by_name: string | null; uploaded_at: string; can_delete: boolean;
  /** Tệp chưa thành tệp đính kèm (vd đang giữ tạm khi nhập gói hoá đơn): đường dẫn lấy nội dung. */
  content_url?: string;
};
type ListResult = { locked: boolean; locked_reason?: string | null; can_add: boolean; max_bytes: number; max_files: number; files: Attachment[] };

const EXTENSIONS = ['pdf', 'jpg', 'jpeg', 'png', 'gif', 'webp', 'heic', 'heif', 'tif', 'tiff', 'xml', 'txt', 'csv', 'doc', 'xls', 'docx', 'xlsx', 'zip'];
const MAX_BYTES = 10 * 1024 * 1024;
const ACCEPT = EXTENSIONS.map((e) => '.' + e).join(',');

export function fmtSize(n: number) {
  if (n < 1024) return `${n} B`;
  if (n < 1024 * 1024) return `${(n / 1024).toFixed(n < 10 * 1024 ? 1 : 0).replace('.', ',')} KB`;
  return `${(n / 1024 / 1024).toFixed(1).replace('.', ',')} MB`;
}

const extOf = (name: string) => (name.includes('.') ? name.slice(name.lastIndexOf('.') + 1).toLowerCase() : '');

export function TypeIcon({ name, size = 15 }: { name: string; size?: number }) {
  const e = extOf(name);
  if (['jpg', 'jpeg', 'png', 'gif', 'webp', 'heic', 'heif', 'tif', 'tiff'].includes(e)) return <FileImage size={size} />;
  if (['xls', 'xlsx', 'csv'].includes(e)) return <FileSpreadsheet size={size} />;
  if (e === 'xml') return <FileCode2 size={size} />;
  if (e === 'zip') return <FileArchive size={size} />;
  if (['pdf', 'doc', 'docx', 'txt'].includes(e)) return <FileText size={size} />;
  return <FileIcon size={size} />;
}

/** Kiểm nhanh ở trình duyệt (đuôi, dung lượng) để báo ngay, không phải chờ gửi. */
function precheck(f: File): string | null {
  if (!EXTENSIONS.includes(extOf(f.name))) return `"${f.name}": chỉ đính kèm PDF, ảnh, XML, TXT / CSV, Word, Excel, ZIP.`;
  if (f.size === 0) return `"${f.name}" rỗng.`;
  if (f.size > MAX_BYTES) return `"${f.name}" lớn hơn 10 MB — hãy nén / giảm độ phân giải.`;
  return null;
}

/** Tải các tệp chờ lên bản ghi vừa lưu. Trả về lỗi từng tệp (bản ghi vẫn đã lưu). */
export async function uploadPending(ownerId: number, files: File[], owner: AttachOwner = 'voucher'): Promise<string[]> {
  const errs: string[] = [];
  for (const f of files) {
    try {
      await upload(filesPath(owner, ownerId), f);
    } catch (e) {
      errs.push(errorText(e));
    }
  }
  return errs;
}

/** Sau khi lưu (chứng từ, đơn hàng…): tải tệp chờ, báo nếu có tệp lỗi. */
export async function finishPending(ownerId: number, files: File[], owner: AttachOwner = 'voucher') {
  if (files.length === 0) return;
  const errs = await uploadPending(ownerId, files, owner);
  if (errs.length) toast(`Đã lưu ${OWNERS[owner].label} nhưng chưa đính kèm được: ` + errs.join(' '), 'warn');
}

/**
 * Khung tệp đính kèm trong form chứng từ / đơn hàng / danh mục hoặc hộp thoại: danh sách tệp, kéo thả, nút đính kèm.
 * voucherId (= id của chủ, mặc định chủ là chứng từ) = null: bản ghi chưa lưu — tệp giữ ở `pending` (onPending) để tải sau khi lưu.
 */
export function AttachmentPanel(props: {
  voucherId: number | null; owner?: AttachOwner; pending?: File[]; onPending?: (f: File[]) => void; onChanged?: () => void; title?: boolean;
}) {
  const { voucherId } = props;
  const owner = props.owner ?? 'voucher';
  const pending = props.pending ?? [];
  const [data, setData] = useState<ListResult | null>(null);
  const [busy, setBusy] = useState<string[]>([]);
  const [drag, setDrag] = useState(false);
  const [view, setView] = useState<number | null>(null);
  const input = useRef<HTMLInputElement>(null);

  const load = useCallback(() => {
    if (voucherId === null) return;
    get<ListResult>(filesPath(owner, voucherId)).then(setData, (e) => toast(errorText(e), 'error'));
  }, [voucherId, owner]);
  useEffect(load, [load]);

  const files = data?.files ?? [];
  const canAdd = voucherId === null ? can(OWNERS[owner].perm) && !!props.onPending : !!data?.can_add;
  const count = files.length + pending.length;

  async function add(list: FileList | File[]) {
    const picked = Array.from(list);
    const bad = picked.map(precheck).filter((x): x is string => !!x);
    const ok = picked.filter((f) => !precheck(f));
    if (bad.length) toast(bad.join(' '), 'error');
    if (ok.length === 0) return;
    if (voucherId === null) {
      const known = new Set(pending.map((f) => f.name + '|' + f.size));
      props.onPending?.([...pending, ...ok.filter((f) => !known.has(f.name + '|' + f.size))]);
      return;
    }
    const errs: string[] = [];
    for (const f of ok) {
      setBusy((b) => [...b, f.name]);
      try {
        await upload(filesPath(owner, voucherId), f);
      } catch (e) {
        errs.push(errorText(e));
      } finally {
        setBusy((b) => b.filter((n) => n !== f.name));
      }
    }
    if (errs.length) toast(errs.join(' '), 'error');
    if (errs.length < ok.length) toast(`Đã đính kèm ${ok.length - errs.length} tệp.`);
    load();
    props.onChanged?.();
  }

  async function remove(f: Attachment) {
    if (!(await confirmDialog(`Xoá tệp đính kèm "${f.file_name}"?`, { okText: 'Xoá tệp', danger: true }))) return;
    try {
      await del(`/attachments/${f.id}`);
      toast('Đã xoá tệp.');
      load();
      props.onChanged?.();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const dropProps = canAdd
    ? {
        onDragOver: (e: DragEvent) => {
          if (!e.dataTransfer.types.includes('Files')) return;
          e.preventDefault();
          setDrag(true);
        },
        onDragLeave: (e: DragEvent) => {
          if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDrag(false);
        },
        onDrop: (e: DragEvent) => {
          e.preventDefault();
          setDrag(false);
          if (e.dataTransfer.files.length) add(e.dataTransfer.files);
        },
      }
    : {};

  return (
    <div className={'att-panel' + (drag ? ' is-drag' : '')} {...dropProps}>
      <div className="att-head">
        {props.title !== false && <><Paperclip size={15} /> <b>Tệp đính kèm</b></>}
        {count > 0 && <span className="badge">{props.title === false ? `${count} tệp` : count}</span>}
        <span className="muted small att-hint">
          {data?.locked
            ? data.locked_reason ?? 'Kỳ đã khoá sổ — chỉ xem, không thêm / xoá tệp.'
            : canAdd
              ? 'Hoá đơn, hợp đồng, ảnh chụp: PDF, ảnh, XML, Word, Excel, ZIP — tối đa 10 MB / tệp, kéo thả vào đây.'
              : ''}
        </span>
        <span className="grow" />
        {canAdd && (
          <button type="button" className="btn btn-sm" onClick={() => input.current?.click()}>
            <Upload size={14} /> Đính kèm tệp
          </button>
        )}
        <input
          ref={input} type="file" multiple hidden accept={ACCEPT}
          onChange={(e) => {
            if (e.target.files?.length) add(e.target.files);
            e.target.value = '';
          }}
        />
      </div>
      {(count > 0 || busy.length > 0) && (
        <ul className="att-list">
          {files.map((f, i) => (
            <li key={f.id} className="att-chip" title={`${f.file_name} · ${fmtSize(f.size_bytes)} · ${f.uploaded_by_name ?? ''} ${fmtDateTime(f.uploaded_at)}`}>
              <button type="button" className="att-name" onClick={() => setView(i)}>
                <TypeIcon name={f.file_name} /> <span>{f.file_name}</span>
              </button>
              <span className="att-size">{fmtSize(f.size_bytes)}</span>
              <button type="button" className="icon-btn" title="Tải về" aria-label={`Tải về ${f.file_name}`}
                onClick={() => download(`/attachments/${f.id}/content`, f.file_name).catch((e) => toast(errorText(e), 'error'))}>
                <Download size={13} />
              </button>
              {f.can_delete && (
                <button type="button" className="icon-btn" title="Xoá tệp" aria-label={`Xoá ${f.file_name}`} onClick={() => remove(f)}>
                  <Trash2 size={13} />
                </button>
              )}
            </li>
          ))}
          {pending.map((f, i) => (
            <li key={'p' + i} className="att-chip is-pending" title={`Tải lên khi lưu ${OWNERS[owner].label}`}>
              <span className="att-name"><TypeIcon name={f.name} /> <span>{f.name}</span></span>
              <span className="att-size">{fmtSize(f.size)} · chờ lưu</span>
              <button type="button" className="icon-btn" title="Bỏ tệp" aria-label={`Bỏ ${f.name}`}
                onClick={() => props.onPending?.(pending.filter((_, k) => k !== i))}>
                <X size={13} />
              </button>
            </li>
          ))}
          {busy.map((n) => (
            <li key={'u' + n} className="att-chip is-pending">
              <span className="att-name"><Spinner /> <span>{n}</span></span>
              <span className="att-size">đang tải lên…</span>
            </li>
          ))}
        </ul>
      )}
      {view !== null && files[view] && <AttachmentViewer files={files} index={view} onIndex={setView} onClose={() => setView(null)} />}
    </div>
  );
}

/** Xem tệp: PDF / ảnh hiển thị trực tiếp, XML / văn bản dạng chữ, loại khác chỉ tải về. ← → chuyển tệp. */
export function AttachmentViewer(props: { files: Attachment[]; index: number; onIndex: (i: number) => void; onClose: () => void }) {
  const { files, index } = props;
  const f = files[index];
  const src = f.content_url ?? `/attachments/${f.id}/content`;
  const [url, setUrl] = useState<string | null>(null);
  const [text, setText] = useState<string | null>(null);
  const [err, setErr] = useState('');

  useEffect(() => {
    let alive = true;
    let made: string | null = null;
    setUrl(null);
    setText(null);
    setErr('');
    if (f.preview) {
      getBlob(src).then(
        async (b) => {
          if (!alive) return;
          if (f.preview === 'text') {
            const t = await b.slice(0, 200_000).text();
            if (alive) setText(t + (b.size > 200_000 ? '\n…' : ''));
          } else {
            made = URL.createObjectURL(b);
            setUrl(made);
          }
        },
        (e) => alive && setErr(errorText(e)),
      );
    }
    return () => {
      alive = false;
      if (made) URL.revokeObjectURL(made);
    };
  }, [src, f.preview]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'ArrowLeft' && index > 0) props.onIndex(index - 1);
      if (e.key === 'ArrowRight' && index < files.length - 1) props.onIndex(index + 1);
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  });

  return (
    <Dialog
      title={<><TypeIcon name={f.file_name} size={17} /> <span className="att-view-title">{f.file_name}</span></>}
      onClose={props.onClose}
      width="min(1100px, calc(96vw / var(--z, 1)))"
      bodyClass="att-view"
      footer={
        <>
          <span className="muted small grow">
            {fmtSize(f.size_bytes)}{f.uploaded_at ? ` · ${f.uploaded_by_name ?? ''} ${fmtDateTime(f.uploaded_at)}` : ''}
            {files.length > 1 && ` · tệp ${index + 1}/${files.length} (← → để chuyển)`}
          </span>
          {files.length > 1 && (
            <>
              <button className="btn" disabled={index === 0} onClick={() => props.onIndex(index - 1)}><ChevronLeft size={15} /> Trước</button>
              <button className="btn" disabled={index === files.length - 1} onClick={() => props.onIndex(index + 1)}>Sau <ChevronRight size={15} /></button>
            </>
          )}
          <button className="btn" onClick={() => download(src, f.file_name).catch((e) => toast(errorText(e), 'error'))}>
            <Download size={15} /> Tải về
          </button>
          <button className="btn" onClick={props.onClose}>Đóng</button>
        </>
      }
    >
      {err && <div className="form-error">{err}</div>}
      {!f.preview && (
        <div className="att-noview">
          <TypeIcon name={f.file_name} size={40} />
          <div>Không xem trước được loại tệp này trên trình duyệt — bấm <b>Tải về</b> để mở bằng phần mềm trên máy.</div>
        </div>
      )}
      {f.preview && !url && text === null && !err && <div className="att-noview"><Spinner /> Đang tải tệp…</div>}
      {url && f.preview === 'image' && <img className="att-img" src={url} alt={f.file_name} />}
      {url && f.preview === 'pdf' && <iframe className="att-pdf" src={url} title={f.file_name} />}
      {text !== null && <pre className="att-text">{text}</pre>}
    </Dialog>
  );
}

/** Hộp thoại tệp đính kèm của một chứng từ / đơn hàng / tài sản… (mở từ danh sách). */
export function AttachmentsDialog(props: { voucherId: number; owner?: AttachOwner; title: string; onClose: () => void; onChanged?: () => void }) {
  return (
    <Dialog title={<><Paperclip size={17} /> Tệp đính kèm — {props.title}</>} onClose={props.onClose} width={760}
      footer={<button className="btn" onClick={props.onClose}>Đóng</button>}>
      <AttachmentPanel voucherId={props.voucherId} owner={props.owner} onChanged={props.onChanged} title={false} />
    </Dialog>
  );
}

/** Ô số tệp ở danh sách chứng từ: bấm mở hộp thoại tệp. */
export function FileCountCell({ count, onOpen }: { count: number; onOpen: () => void }) {
  return (
    <button type="button" className={'att-count' + (count ? '' : ' is-empty')} title={count ? `${count} tệp đính kèm` : 'Đính kèm tệp'}
      onClick={(e) => {
        e.stopPropagation();
        onOpen();
      }}>
      <Paperclip size={13} />{count > 0 && <span>{count}</span>}
    </button>
  );
}
