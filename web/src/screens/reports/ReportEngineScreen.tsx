import { useEffect, useMemo, useRef, useState } from 'react';
import { AlarmClock, AlertTriangle, ArrowDown, ArrowUp, CheckCircle2, Columns3, Download, ExternalLink, FileText, FolderDown, Info, MoreHorizontal, ShieldCheck } from 'lucide-react';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { del, download, errorText, exportPdf, exportXlsx, get, put, EXPORT_MAX_ROWS, type XlsxColumn } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { getSession } from '../../lib/session';
import { EXPORT_STATUS, downloadExport, exportsList, queueExport, type ExportList } from '../../lib/exportJobs';
import { exportBlocked, reportTitle } from '../../lib/reportCenter';
import { ReportFrame, presetRange, useReport, type Range } from './ReportFrame';
import { ReportScheduleDialog } from './ReportScheduleDialog';

type ValType = 'text' | 'date' | 'money' | 'qty' | 'percent' | 'price';
type Field = { code: string; label: string; type: ValType };
type FilterDef = { code: string; label: string; kind: 'partner' | 'item' | 'warehouse' | 'job' | 'account' | 'select'; default: string | null; required: boolean;
  options: { value: string; label: string }[] | null };
export type EngineDef = {
  code: string; title: string; description: string; note: string; draft_option: boolean; default_group1: string | null; default_group2: string | null;
  dims: { code: string; label: string; time: boolean; empty: string }[]; measures: Field[]; detail: Field[]; filters: FilterDef[];
};
type Row = { kind: 'group' | 'row' | 'detail' | 'other' | 'total'; level: number; label: string | null; cells: Record<string, unknown> };
type Result = { code: string; title: string; from: string; to: string; group1: string | null; group2: string | null; detail: boolean; truncated: boolean;
  max_rows: number; export_max_rows: number; background_export?: boolean; sort: string | null; desc: boolean; top: number | null; rows: Row[];
  compare: { mode: string; label: string; from: string; to: string; measure: string; measures: string[]; columns: (Field & { measure: string })[] } | null };
type Params = Range & { group1: string; group2: string; detail: boolean; total: boolean; draft: boolean; filters: Record<string, string>;
  sort?: string; desc?: boolean; top?: string; compare?: string; cmpMeasure?: string; cmpFrom?: string; cmpTo?: string };

let defsCache: Promise<{ def: EngineDef; can_export: boolean }[]> | null = null;
const loadDefs = () => (defsCache ??= get<{ def: EngineDef; can_export: boolean }[]>('/report-engine/defs').catch((e) => { defsCache = null; throw e; }));

function fmt(v: unknown, t: ValType): string {
  if (v == null || v === '') return '';
  switch (t) {
    case 'date': return fmtDate(v);
    case 'money': return Number(v) === 0 ? '' : Number(v) < 0 ? `(${fmtMoney(-Number(v))})` : fmtMoney(v);
    case 'qty': return Number(v) === 0 ? '' : fmtMoney(v, Number.isInteger(Number(v)) ? 0 : 3);
    case 'price': return fmtMoney(v, 2);
    case 'percent': return `${fmtMoney(v, 2)}%`;
    default: return String(v);
  }
}
const isNum = (t: ValType) => t !== 'text' && t !== 'date';
/** Cùng ngày năm trước (yyyy-MM-dd; 29/02 → 28/02) — gợi ý kỳ so sánh tự chọn. */
const yearBefore = (iso: string) => { const s = `${Number(iso.slice(0, 4)) - 1}${iso.slice(4, 10)}`; return s.endsWith('-02-29') ? s.replace(/29$/, '28') : s; };
/** Tên chỉ tiêu đặt giữa câu: hạ chữ đầu, giữ chữ viết tắt (SL, TK…) — như EngineCompare.InText phía máy chủ. */
const inText = (s: string) => (s.length > 1 && s[1] !== s[1].toLowerCase() ? s : s.charAt(0).toLowerCase() + s.slice(1));
const CMP_LABEL: Record<string, string> = { prev: 'kỳ trước', year: 'cùng kỳ năm trước', custom: 'kỳ so sánh' };
const xlsxType = (t: ValType) => (t === 'money' ? 'money' : t === 'date' ? 'date' : t === 'text' ? undefined : 'number');

/** Một mục kiểm tra dữ liệu: warn = số liệu có thể thiếu / chưa đúng (hỏi lại trước khi xuất), info = lưu ý, ok = không có vấn đề. */
type CheckItem = { key: string; severity: 'warn' | 'high' | 'info' | 'ok'; title: string; detail: string; route: string | null };

/** Hộp kết quả kiểm tra dữ liệu; onExport có → hỏi "Vẫn xuất" (trước khi xuất), không → chỉ xem. */
/**
 * "Không hỏi lại" khi xuất: theo báo cáo, nhớ các loại cảnh báo (khoá mục) người dùng đã chấp nhận — chỉ trong phiên làm việc (sessionStorage của thẻ trình duyệt,
 * gắn với phiên đăng nhập + đơn vị; đăng nhập lại / đổi đơn vị / mở thẻ mới thì hỏi lại). Có loại cảnh báo mới thì vẫn hỏi.
 */
const ACK_KEY = 'erp.engine.ack';
type AckStore = { s: string; r: Record<string, string[]> };
const ackTag = () => { const s = getSession(); return s ? `${s.token.slice(-16)}|${s.companyId ?? ''}` : ''; };
function readAck(): AckStore {
  try {
    const v = JSON.parse(sessionStorage.getItem(ACK_KEY) ?? 'null') as AckStore | null;
    if (v && v.s === ackTag() && v.r && typeof v.r === 'object') return v;
  } catch { /* hỏng → như chưa có */ }
  return { s: ackTag(), r: {} };
}
const loadAck = (code: string) => { const a = readAck().r[code]; return Array.isArray(a) ? a : []; };
function saveAck(code: string, keys: string[] | null) {
  const v = readAck();
  if (keys?.length) v.r[code] = keys; else delete v.r[code];
  sessionStorage.setItem(ACK_KEY, JSON.stringify(v));
}
const warnKeys = (items: CheckItem[]) => items.filter((i) => i.severity === 'warn' || i.severity === 'high').map((i) => i.key);

/** Chọn nhiều chỉ tiêu so sánh (giữ thứ tự chọn, phải còn ít nhất một): nút tóm tắt + danh sách ô tích xổ xuống. */
function MeasurePicker({ measures, value, onChange }: { measures: Field[]; value: string[]; onChange: (v: string[]) => void }) {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => { if (!box.current?.contains(e.target as Node)) setOpen(false); };
    document.addEventListener('mousedown', close);
    return () => document.removeEventListener('mousedown', close);
  }, [open]);
  const first = measures.find((m) => m.code === value[0])?.label ?? '';
  return (
    <div className="eng-multi" ref={box}>
      <button type="button" className="inp tb-select eng-multi-btn" aria-label="Chỉ tiêu so sánh" aria-expanded={open} onClick={() => setOpen(!open)}>
        {first}{value.length > 1 ? ` (+${value.length - 1})` : ''}
      </button>
      {open && <div className="eng-multi-menu" role="group" aria-label="Các chỉ tiêu so sánh">
        {measures.map((m) => {
          const on = value.includes(m.code);
          return <label key={m.code} className="eng-col-row">
            <input type="checkbox" checked={on} disabled={on && value.length === 1} aria-label={`So sánh ${m.label}`}
              onChange={() => onChange(on ? value.filter((c) => c !== m.code) : [...value, m.code])} /> {m.label}
          </label>;
        })}
      </div>}
    </div>
  );
}

function CheckDialog({ items, onClose, onExport, acked, onResetAck }: {
  items: CheckItem[]; onClose: () => void; onExport?: (remember: boolean) => void; acked: string[]; onResetAck: () => void;
}) {
  const warn = items.some((i) => i.severity === 'warn' || i.severity === 'high');
  const [remember, setRemember] = useState(false);
  return (
    <Dialog title={onExport ? 'Kiểm tra dữ liệu trước khi xuất' : 'Kiểm tra dữ liệu'} onClose={onClose} width={620}
      footer={onExport ? <>
        {warn && <label className="small" style={{ marginRight: 'auto', display: 'flex', gap: 6, alignItems: 'center' }}>
          <input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} /> Không hỏi lại các cảnh báo này trong phiên làm việc
        </label>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn primary" onClick={() => { onClose(); onExport(remember); }}>Vẫn xuất</button>
      </> : <>
        {acked.length > 0 && <button className="btn" style={{ marginRight: 'auto' }} title="Xuất báo cáo này sẽ hỏi lại khi có cảnh báo"
          onClick={onResetAck}>Hỏi lại khi xuất</button>}
        <button className="btn primary" onClick={onClose}>Đóng</button>
      </>}>
      {onExport && warn && <div className="small muted" style={{ marginBottom: 8 }}>Số liệu báo cáo có thể thiếu hoặc chưa đúng — xử lý rồi bấm Xem lại, hoặc vẫn xuất.</div>}
      {!onExport && acked.length > 0 && <div className="small muted" style={{ marginBottom: 8 }}>
        Đã chọn không hỏi lại {acked.length} loại cảnh báo khi xuất báo cáo này trong phiên làm việc.</div>}
      {items.map((i) => (
        <div key={i.key} className={`eng-check eng-check-${i.severity}`}>
          {i.severity === 'ok' ? <CheckCircle2 size={16} /> : i.severity === 'info' ? <Info size={16} /> : <AlertTriangle size={16} />}
          <div style={{ flex: 1 }}>
            <div style={{ fontWeight: 600 }}>{i.title}</div>
            <div className="small">{i.detail}</div>
          </div>
          {i.route && <button className="btn btn-sm" title="Mở màn xử lý" onClick={() => { window.location.hash = '#/' + i.route; }}><ExternalLink size={13} /> Xử lý</button>}
        </div>
      ))}
    </Dialog>
  );
}

/** Cột người dùng chọn cho một báo cáo: mã cột bị ẩn + thứ tự đã đổi (cột chưa có trong thứ tự giữ chỗ theo khai báo, đứng sau).
 *  Lưu theo tài khoản ở máy chủ (/report-engine/prefs, 196) — đổi máy vẫn giữ; bản trên máy chỉ để hiện ngay khi mở màn hình. */
type ColPrefs = { hidden: string[]; order: string[] };
const NO_COLS: ColPrefs = { hidden: [], order: [] };
const legacyKey = (code: string) => `erp.engine.cols.${code}`;
const colKey = (code: string) => `erp.engine.cols.${getSession()?.user.id ?? 0}.${code}`;
function readCols(key: string): ColPrefs | null {
  try {
    const raw = localStorage.getItem(key);
    if (!raw) return null;
    const v = JSON.parse(raw) as Partial<ColPrefs>;
    return { hidden: Array.isArray(v.hidden) ? v.hidden : [], order: Array.isArray(v.order) ? v.order : [] };
  } catch {
    return null;
  }
}
const loadCols = (code: string): ColPrefs => readCols(colKey(code)) ?? NO_COLS;
function cacheCols(code: string, p: ColPrefs) {
  if (p.hidden.length || p.order.length) localStorage.setItem(colKey(code), JSON.stringify(p));
  else localStorage.removeItem(colKey(code));
}
/** Sắp danh sách cột theo thứ tự đã lưu (mã lạ bỏ qua, cột mới của khai báo đứng sau theo thứ tự khai báo). */
function ordered<T extends { code: string }>(list: T[], order: string[]): T[] {
  const pos = new Map(order.map((c, i) => [c, i]));
  return [...list].sort((a, b) => (pos.get(a.code) ?? 1e6 + list.indexOf(a)) - (pos.get(b.code) ?? 1e6 + list.indexOf(b)));
}

/** Hộp chọn cột: bật / tắt, đưa lên / xuống; phải còn ít nhất một chỉ tiêu. */
/** Tệp xuất nền của người dùng trong đơn vị đang chọn: trạng thái, tải về, huỷ việc đang chờ / đang chạy, xoá. Tự cập nhật khi còn việc chưa xong. */
type ExportKind = 'xlsx' | 'pdf' | 'csv';
type CsvStyleCode = 'standard' | 'excel-vn';
const CSV_STYLE_KEY = 'erp.engine.csvStyle';
/** Kiểu CSV (máy chủ ReportEngineCsv.CsvStyle): chuẩn cho công cụ phân tích / Excel tiếng Việt mở thẳng bằng bấm đúp. */
const CSV_STYLES: { code: CsvStyleCode; label: string; hint: string }[] = [
  { code: 'excel-vn', label: 'CSV mở bằng Excel tiếng Việt (dấu ;)', hint: 'Phân cách dấu chấm phẩy, số 1234,5, ngày dd/mm/yyyy — bấm đúp mở thẳng bằng Excel máy cài vùng Việt Nam' },
  { code: 'standard', label: 'CSV chuẩn (dấu phẩy)', hint: 'RFC 4180: phân cách dấu phẩy, số 1234.5, ngày yyyy-mm-dd — cho công cụ phân tích / nạp dữ liệu' },
];

function ExportsDialog({ onClose }: { onClose: () => void }) {
  const [list, setList] = useState<ExportList | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const load = () => exportsList().then((l) => { setList(l); setErr(null); }, (e) => setErr(errorText(e)));
  useEffect(() => { void load(); }, []);
  const active = !!list?.items.some((j) => j.status === 'queued' || j.status === 'running');
  useEffect(() => {
    if (!active) return;
    const t = window.setInterval(() => void load(), 3000);
    return () => window.clearInterval(t);
  }, [active]);
  const remove = async (id: number) => {
    try { await del(`/report-engine/exports/${id}`); await load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const fmtSize = (n: number | null) => (n == null ? '' : n >= 1048576 ? `${(n / 1048576).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} MB` : `${Math.max(1, Math.round(n / 1024))} KB`);
  return (
    <Dialog title="Tệp xuất nền" onClose={onClose} width={860}
      footer={<button className="btn primary" onClick={onClose}>Đóng</button>}>
      {err && <div className="check-strip warn">{err}</div>}
      {list && !list.enabled && <div className="check-strip info">Máy chủ chưa bật xuất nền — bảng lớn được xuất ngay khi bấm Excel.</div>}
      {list && list.items.length === 0 && <div className="muted pad">Chưa có tệp xuất nền nào. Khi kết quả quá giới hạn màn hình, bấm Excel để máy chủ xuất đủ ở nền.</div>}
      {list && list.items.length > 0 && <>
        <table className="fs-table" aria-label="Tệp xuất nền">
          <thead><tr><th>Báo cáo</th><th>Tệp</th><th>Trạng thái</th><th className="num">Số dòng</th><th className="num">Dung lượng</th><th>Lúc yêu cầu</th><th>Hết hạn</th><th /></tr></thead>
          <tbody>
            {list.items.map((j) => (
              <tr key={j.id}>
                <td>{j.report_title}</td>
                <td>{j.file_name}</td>
                <td className={j.status === 'error' ? 'text-err' : undefined} title={j.error ?? undefined}>
                  {EXPORT_STATUS[j.status]}{j.status === 'error' && j.error ? `: ${j.error}` : ''}</td>
                <td className="num">{j.rows?.toLocaleString('vi-VN') ?? ''}</td>
                <td className="num">{fmtSize(j.size)}</td>
                <td>{fmtDateTime(j.created_at)}</td>
                <td>{j.status === 'done' ? fmtDateTime(j.expires_at) : ''}</td>
                <td style={{ whiteSpace: 'nowrap' }}>
                  {j.status === 'done' && <button className="btn btn-sm" onClick={() => downloadExport(j).catch((e) => toast(errorText(e), 'error'))}>Tải về</button>}{' '}
                  {(j.status === 'queued' || j.status === 'running')
                    ? <button className="btn btn-sm" onClick={() => remove(j.id)}>Huỷ</button>
                    : <button className="btn btn-sm" onClick={() => remove(j.id)}>Xoá</button>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        <div className="muted small" style={{ marginTop: 8 }}>Tệp được giữ {list.keep_hours} giờ sau khi xuất xong rồi tự xoá.</div>
      </>}
    </Dialog>
  );
}

function ColumnsDialog({ def, prefs, onChange, onClose }: { def: EngineDef; prefs: ColPrefs; onChange: (p: ColPrefs) => void; onClose: () => void }) {
  const section = (title: string, list: Field[], keepOne: boolean) => {
    const cols = ordered(list, prefs.order);
    const shownCount = cols.filter((c) => !prefs.hidden.includes(c.code)).length;
    const move = (i: number, d: -1 | 1) => {
      const next = cols.map((c) => c.code);
      [next[i], next[i + d]] = [next[i + d], next[i]];
      onChange({ ...prefs, order: [...prefs.order.filter((c) => !next.includes(c)), ...next] });
    };
    return (
      <div style={{ marginBottom: 12 }}>
        <div className="small muted" style={{ fontWeight: 600, marginBottom: 4 }}>{title}</div>
        {cols.map((c, i) => {
          const on = !prefs.hidden.includes(c.code);
          return (
            <div key={c.code} className="eng-col-row">
              <label style={{ flex: 1 }}>
                <input type="checkbox" checked={on} disabled={on && keepOne && shownCount === 1} aria-label={`Hiện cột ${c.label}`}
                  onChange={() => onChange({ ...prefs, hidden: on ? [...prefs.hidden, c.code] : prefs.hidden.filter((x) => x !== c.code) })} /> {c.label}
              </label>
              <button className="icon-btn" disabled={i === 0} title="Đưa lên" aria-label={`Đưa ${c.label} lên`} onClick={() => move(i, -1)}><ArrowUp size={14} /></button>
              <button className="icon-btn" disabled={i === cols.length - 1} title="Đưa xuống" aria-label={`Đưa ${c.label} xuống`} onClick={() => move(i, 1)}><ArrowDown size={14} /></button>
            </div>
          );
        })}
      </div>
    );
  };
  return (
    <Dialog title="Cột hiển thị" onClose={onClose} width={420}
      footer={<>
        <button className="btn" onClick={() => onChange({ hidden: [], order: [] })}>Mặc định</button>
        <button className="btn primary" onClick={onClose}>Đóng</button>
      </>}>
      <div className="small muted" style={{ marginBottom: 8 }}>Lựa chọn lưu trên máy này, áp dụng cả khi xuất Excel / PDF. Cột so sánh kỳ đi theo chỉ tiêu được so sánh.</div>
      {section('Chỉ tiêu', def.measures, true)}
      {def.detail.length > 0 && section('Cột của dòng chi tiết', def.detail, false)}
    </Dialog>
  );
}

/** Báo cáo phân tích chạy bằng động cơ chung (196): cộng nhóm 2 cấp theo chiều chọn, dòng chi tiết, TỔNG CỘNG; điều kiện lọc theo khai báo máy chủ. */
/** Báo cáo tự thiết kế (203): khai báo đã dựng + tham số mặc định của thiết kế; không xuất nền / hẹn giờ. */
export type CustomOpen = { def: EngineDef; can_export: boolean; args: Record<string, string | null>; toolbar?: React.ReactNode };

export function ReportEngineScreen({ code, custom }: { code: string; custom?: CustomOpen }) {
  const [def, setDef] = useState<EngineDef | null>(null);
  const [missing, setMissing] = useState(false);
  const [params, setParams] = useState<Params>({ ...presetRange('year'), group1: '', group2: '', detail: false, total: true, draft: false, filters: {} });
  const partners = useCatalog('partners');
  const items = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const jobs = useCatalog('jobs');
  const [cols, setCols] = useState<ColPrefs>(() => loadCols(code));
  const [colsOpen, setColsOpen] = useState(false);
  const [filesOpen, setFilesOpen] = useState(false);
  const [scheduleOpen, setScheduleOpen] = useState(false);
  const [csvOpen, setCsvOpen] = useState(false);
  const csvRef = useRef<HTMLDivElement>(null);
  // Nút "⋯": việc ít dùng (Tệp xuất, Hẹn giờ gửi) — thanh công cụ không xuống dòng ở màn 1366 px.
  const [moreOpen, setMoreOpen] = useState(false);
  const moreRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!moreOpen) return;
    const close = (e: MouseEvent) => !moreRef.current?.contains(e.target as Node) && setMoreOpen(false);
    window.addEventListener('mousedown', close);
    return () => window.removeEventListener('mousedown', close);
  }, [moreOpen]);
  const csvStyle = useRef<CsvStyleCode>(localStorage.getItem(CSV_STYLE_KEY) === 'excel-vn' ? 'excel-vn' : 'standard');
  useEffect(() => {
    if (!csvOpen) return;
    const close = (e: MouseEvent) => !csvRef.current?.contains(e.target as Node) && setCsvOpen(false);
    window.addEventListener('mousedown', close);
    return () => window.removeEventListener('mousedown', close);
  }, [csvOpen]);
  const colGen = useRef(0);
  // Mẫu mở từ Trung tâm báo cáo được áp trong lúc khung báo cáo gắn vào (chạy trước hiệu ứng này) — cột của mẫu thắng, không nạp lại.
  const colsFromPreset = useRef<string | null>(null);
  useEffect(() => {
    const fromPreset = colsFromPreset.current === code;
    colsFromPreset.current = null;
    if (fromPreset) return;
    setCols(loadCols(code));
    let live = true;
    const gen = colGen.current;
    const q = `/report-engine/prefs?code=${encodeURIComponent(code)}`;
    get<ColPrefs | null>(q).then(async (srv) => {
      // Lựa chọn cũ chỉ lưu trên máy (trước 196): đẩy lên tài khoản một lần rồi bỏ khoá cũ.
      const legacy = srv ? null : readCols(legacyKey(code));
      if (legacy) {
        srv = await put<ColPrefs>('/report-engine/prefs', { code, ...legacy }).catch(() => null);
        localStorage.removeItem(legacyKey(code));
      }
      const p = srv ? { hidden: srv.hidden ?? [], order: srv.order ?? [] } : NO_COLS;
      if (!live || gen !== colGen.current) return;   // người dùng đã đổi cột trong lúc chờ → giữ lựa chọn mới
      cacheCols(code, p);
      setCols(p);
    }).catch(() => { /* mất mạng: dùng bản trên máy */ });
    return () => { live = false; };
  }, [code]);
  /** Mẫu điều kiện lọc lưu kèm lựa chọn cột; áp mẫu = dùng bộ cột đó (lưu theo tài khoản như khi chọn tay). */
  const presetCols = {
    label: 'kèm cột',
    get: () => cols,
    apply: (v: unknown) => {
      const x = (v ?? {}) as Partial<ColPrefs>;
      const str = (a: unknown) => (Array.isArray(a) ? a.filter((c): c is string => typeof c === 'string') : []);
      colsFromPreset.current = code;
      saveCols({ hidden: str(x.hidden), order: str(x.order) });
    },
  };
  const saveCols = (p: ColPrefs) => {
    colGen.current++;
    setCols(p);
    cacheCols(code, p);
    const req = p.hidden.length || p.order.length
      ? put<ColPrefs>('/report-engine/prefs', { code, ...p })
      : del(`/report-engine/prefs?code=${encodeURIComponent(code)}`);
    req.catch((e) => toast(`Không lưu được lựa chọn cột: ${errorText(e)}`, 'error'));
  };

  useEffect(() => {
    if (custom) {
      const d = custom.def, a = custom.args;
      const filters = Object.fromEntries(Object.entries(a).filter(([k, v]) => k.startsWith('f_') && v).map(([k, v]) => [k.slice(2), v!]));
      setDef(d);
      setParams((p) => ({
        ...p, group1: a.group1 ?? '', group2: a.group2 ?? '', detail: a.detail === 'true', total: a.total !== 'false', draft: a.draft === 'true',
        sort: a.sort ?? '', desc: a.desc !== 'false', top: a.top ?? '', compare: a.compare ?? '', cmpMeasure: a.cmp_measure ?? '',
        filters: Object.keys(filters).length ? filters : Object.fromEntries(d.filters.filter((f) => f.default).map((f) => [f.code, f.default!])),
      }));
      return;
    }
    loadDefs().then((list) => {
      const d = list.find((x) => x.def.code === code)?.def;
      if (!d) { setMissing(true); return; }
      setDef(d);
      setParams((p) => ({
        ...p, group1: p.group1 || d.default_group1 || '', group2: p.group2 || d.default_group2 || '',
        filters: Object.keys(p.filters).length ? p.filters : Object.fromEntries(d.filters.filter((f) => f.default).map((f) => [f.code, f.default!])),
      }));
    }, (e) => toast(errorText(e), 'error'));
  }, [code]);

  // So sánh kỳ chỉ khi có cộng nhóm và không hiện dòng chi tiết.
  // Cộng nhóm theo tháng: máy chủ ghép tháng tương ứng của kỳ so sánh (cùng kỳ năm trước, hoặc kỳ bắt đầu cùng ngày trong tháng).
  const canCompare = !!params.group1;
  const compare = canCompare && params.compare ? params.compare : '';
  // Chỉ tiêu so sánh: danh sách mã theo thứ tự chọn (chuỗi cách dấu phẩy) — chỉ tiêu đầu giữ mã cột cmp / cmp_diff / cmp_pct, chỉ tiêu sau thêm ".mã".
  const cmpCodes = compare && def ? (() => {
    const list = (params.cmpMeasure ?? '').split(',').filter((c, i, a) => def.measures.some((m) => m.code === c) && a.indexOf(c) === i);
    return list.length ? list : def.measures.slice(0, 1).map((m) => m.code);
  })() : [];
  const cmpMeasure = cmpCodes.join(',');
  const cmpCols = cmpCodes.flatMap((c, i) => {
    const m = def!.measures.find((x) => x.code === c)!;
    const sfx = i ? `.${c}` : '';
    const of = cmpCodes.length > 1 ? ` ${inText(m.label)}` : '';
    return [{ code: `cmp${sfx}`, label: `${m.label} ${CMP_LABEL[compare]}` }, { code: `cmp_diff${sfx}`, label: `Chênh lệch${of} so với ${CMP_LABEL[compare]}` },
      ...(m.type === 'percent' ? [] : [{ code: `cmp_pct${sfx}`, label: `% tăng / giảm${of}` }])];
  });
  const sort = params.sort && (def?.measures.some((m) => m.code === params.sort) || cmpCols.some((c) => c.code === params.sort)) ? params.sort : '';
  // Tham số của lần Xem gần nhất — xuất Excel phía máy chủ chạy lại đúng các tham số đã cho ra bảng đang xem.
  const lastQuery = useRef<Record<string, unknown>>({});
  const [exporting, setExporting] = useState(false);
  const [check, setCheck] = useState<{ items: CheckItem[]; kind?: ExportKind } | null>(null);
  const { data, loading, ranAt, run } = useReport(() => get<Result>(`/report-engine/${code}/run`, lastQuery.current = {
    from: params.from, to: params.to, group1: params.group1 || null, group2: params.group1 ? params.group2 || null : null, detail: compare ? false : params.detail,
    compare: compare || null, cmp_measure: cmpMeasure || null,
    cmp_from: compare === 'custom' ? params.cmpFrom || null : null, cmp_to: compare === 'custom' ? params.cmpTo || null : null,
    total: params.total, draft: def?.draft_option ? params.draft : null, sort: sort || null, desc: sort ? params.desc !== false : null,
    top: params.group1 && sort && params.top ? params.top : null,
    ...Object.fromEntries(Object.entries(params.filters).filter(([, v]) => v).map(([k, v]) => [`f_${k}`, v])),
  }));

  const opts = useMemo(() => {
    const m = (list: { id: number; code: string; name: string }[]): ComboOption[] => list.map((x) => ({ value: String(x.id), label: x.name, code: x.code }));
    return { partner: m(partners), item: m(items), warehouse: m(warehouses), job: m(jobs) } as Record<string, ComboOption[]>;
  }, [partners, items, warehouses, jobs]);

  const title = reportTitle(code, def?.title ?? '');
  const setFilter = (k: string, v: string | null) => setParams({ ...params, filters: { ...params.filters, [k]: v ?? '' } });
  // Cột của bảng: [nhóm / diễn giải] + cột chi tiết (khi có dòng chi tiết) + chỉ tiêu.
  // So sánh kỳ: ba cột so sánh đặt ngay sau chỉ tiêu được so sánh.
  // Cột người dùng chọn: thứ tự + ẩn; cột so sánh đứng sau vị trí chỉ tiêu được so sánh (kể cả khi chỉ tiêu đó bị ẩn).
  const visible = (list: Field[]) => ordered(list, cols.order).filter((c) => !cols.hidden.includes(c.code));
  const measures = def ? ordered(def.measures, cols.order).flatMap((m) => [
    ...(cols.hidden.includes(m.code) ? [] : [m]), ...(data?.compare ? data.compare.columns.filter((c) => c.measure === m.code) : []),
  ]) : [];
  const shown = data && def ? { label: !!data.group1, detail: data.detail ? visible(def.detail) : [], measures } : null;
  const labelTitle = data ? [data.group1, data.group2].filter(Boolean).join(' / ') : '';
  const subtitle = data ? `Từ ngày ${fmtDate(data.from)} đến ngày ${fmtDate(data.to)}${labelTitle ? ` · Cộng nhóm theo ${labelTitle.toLowerCase()}` : ''}`
    + `${!data.compare ? '' : data.compare.mode === 'custom' ? ` · So sánh với kỳ ${fmtDate(data.compare.from)} – ${fmtDate(data.compare.to)}`
      : ` · So sánh với ${data.compare.label.toLowerCase()} (${fmtDate(data.compare.from)} – ${fmtDate(data.compare.to)})`}`
    + `${data.sort ? ` · Sắp theo ${data.sort.toLowerCase()} ${data.desc ? 'giảm' : 'tăng'} dần` : ''}${data.top ? ` · ${data.top} nhóm đầu` : ''}`
    + `${def?.draft_option ? (params.draft ? ' · gồm chứng từ chưa ghi sổ' : ' · chỉ chứng từ đã ghi sổ') : ''}` : '';

  function table(): { cols: XlsxColumn[]; rows: unknown[][] } {
    const cols: XlsxColumn[] = [];
    if (shown!.label) cols.push({ title: labelTitle, width: 300 });
    shown!.detail.forEach((c) => cols.push({ title: c.label, type: xlsxType(c.type), width: c.type === 'text' ? 160 : 100 }));
    shown!.measures.forEach((m) => cols.push({ title: m.label, type: xlsxType(m.type), width: 130 }));
    const rows = data!.rows.map((r) => [
      ...(shown!.label ? [(r.kind === 'group' && r.level === 2 ? '   ' : r.kind === 'detail' ? '      ' : '') + (r.label ?? '')] : []),
      ...shown!.detail.map((c) => (r.kind === 'detail' ? r.cells[c.code] ?? null : r.kind === 'total' && !shown!.label && c === shown!.detail[0] ? r.label : null)),
      ...shown!.measures.map((m) => r.cells[m.code] ?? null),
    ]);
    return { cols, rows };
  }
  /**
   * Kiểm tra dữ liệu của lần Xem gần nhất: máy chủ (chứng từ nháp, giá xuất / tỷ giá cần tính lại, tồn âm, kỳ chưa khoá) + trên bảng (số liệu không gắn chiều
   * cộng nhóm cấp 1, kết quả bị cắt).
   */
  async function checkData(): Promise<CheckItem[]> {
    const q = lastQuery.current;
    // Có so sánh kỳ thì máy chủ kiểm cả kỳ so sánh (cột so sánh cũng lấy từ sổ).
    const r = await get<{ items: CheckItem[] }>(`/report-engine/${code}/check`, {
      from: q.from as string, to: q.to as string, draft: (q.draft as boolean | null) ?? null,
      compare: (q.compare as string | null) ?? null, cmp_from: (q.cmp_from as string | null) ?? null, cmp_to: (q.cmp_to as string | null) ?? null,
      // Điều kiện lọc của lần Xem: chứng từ nháp / dòng xuất chưa tính giá / tồn âm đếm theo đúng bộ lọc.
      ...Object.fromEntries(Object.entries(q).filter(([k, v]) => k.startsWith('f_') && v != null && v !== '').map(([k, v]) => [k, String(v)])),
    });
    const extra: CheckItem[] = [];
    const dim = def!.dims.find((d) => d.code === q.group1);
    const money = def!.measures.find((m) => m.type === 'money') ?? def!.measures[0];
    const none = dim && data!.rows.find((x) => (x.kind === 'row' || (x.kind === 'group' && x.level === 1)) && x.label === dim.empty);
    if (none && dim) extra.push({ key: 'unassigned', severity: 'info', title: `Có số liệu chưa gắn ${dim.label.toLowerCase()}`,
      detail: `Dòng "${dim.empty}": ${money.label.toLowerCase()} ${fmt(none.cells[money.code], money.type) || '0'} — bổ sung trên chứng từ nếu cần phân tích đủ.`, route: null });
    if (data!.truncated) extra.push({ key: 'truncated', severity: 'info', title: `Màn hình chỉ hiện ${data!.max_rows.toLocaleString('vi-VN')} dòng đầu`,
      detail: `Excel do máy chủ chạy lại và xuất đủ (tối đa ${data!.export_max_rows.toLocaleString('vi-VN')} dòng); PDF không in được bảng lớn như vậy.`, route: null });
    const items = [...r.items.filter((i) => i.severity !== 'ok' || extra.length === 0), ...extra];
    return items;
  }
  async function openCheck() {
    try { setCheck({ items: await checkData() }); } catch (e) { toast(errorText(e), 'error'); }
  }
  /** Xuất: kiểm tra trước — có cảnh báo thì hỏi lại, không thì xuất ngay. */
  async function doExport(kind: ExportKind) {
    if (!data) return;
    let items: CheckItem[];
    try { items = await checkData(); } catch (e) { toast(errorText(e), 'error'); return; }
    const keys = warnKeys(items);
    const acked = loadAck(code);
    if (keys.some((k) => !acked.includes(k))) { setCheck({ items, kind }); return; }
    // Mọi cảnh báo đều đã chọn không hỏi lại trong phiên — vẫn nhắc ngắn.
    if (keys.length) toast(`Xuất kèm ${keys.length} cảnh báo dữ liệu (đã chọn không hỏi lại trong phiên làm việc).`, 'warn');
    await runExport(kind);
  }
  async function runExport(kind: ExportKind) {
    if (!data) return;
    const codesShown = () => [...(shown!.label ? ['label'] : []), ...shown!.detail.map((c) => c.code), ...shown!.measures.map((m) => m.code)];
    // PDF quá 10.000 dòng (199): máy chủ xuất nền, chia nhiều tệp PDF (mỗi tệp tối đa 10.000 dòng), gói zip.
    const queuePdf = async () => {
      try {
        await queueExport(code, { query: lastQuery.current, columns: codesShown(), format: 'pdf', title: title.toUpperCase(), subtitle,
          label_title: labelTitle || null, file_name: `${title} ${data.from.slice(0, 10)}_${data.to.slice(0, 10)}` });
        toast(`Bảng quá ${EXPORT_MAX_ROWS.pdf.toLocaleString('vi-VN')} dòng — đã đưa vào hàng chờ xuất PDF nhiều tệp (mỗi tệp tối đa ${EXPORT_MAX_ROWS.pdf.toLocaleString('vi-VN')} dòng, gói zip); tệp tự tải về khi xong.`, 'info');
      } catch (e) {
        toast(errorText(e), 'error');
      }
    };
    // CSV (198): luôn xuất nền ở máy chủ — liệt kê từng dòng thì không giới hạn 20.000 / 500.000 dòng; cột theo màn hình.
    if (kind === 'csv') {
      try {
        await queueExport(code, { query: lastQuery.current, columns: codesShown(), format: 'csv', csv_style: csvStyle.current, label_title: labelTitle || null,
          file_name: `${title} ${data.from.slice(0, 10)}_${data.to.slice(0, 10)}` });
        toast('Đã đưa vào hàng chờ xuất CSV — tệp tự tải về khi xong (xem ở Tệp xuất).', 'info');
      } catch (e) {
        toast(errorText(e), 'error');
      }
      return;
    }
    // Màn hình bị cắt ở giới hạn dòng: Excel do máy chủ chạy lại báo cáo và ghi tệp (tối đa export_max_rows dòng); PDF không in được bảng lớn như vậy.
    if (data.truncated) {
      if (kind === 'pdf') {
        if (data.background_export) await queuePdf();
        else toast(`Kết quả quá ${data.max_rows.toLocaleString('vi-VN')} dòng — PDF không in được, hãy dùng Excel hoặc thu hẹp điều kiện.`, 'error');
        return;
      }
      const codes = codesShown();
      const body = {
        query: lastQuery.current, columns: codes, title: title.toUpperCase(), subtitle, label_title: labelTitle || null, file_name: `${title} ${data.from.slice(0, 10)}_${data.to.slice(0, 10)}`,
      };
      setExporting(true);
      try {
        // Xuất nền (197): không giữ màn hình chờ — tệp tự tải về khi xong (trình theo dõi ở khung ứng dụng), danh sách ở Tệp xuất.
        if (data.background_export) {
          await queueExport(code, body);
          toast('Đã đưa vào hàng chờ xuất nền — tệp tự tải về khi xong (xem ở Tệp xuất). Có thể làm việc khác trong lúc chờ.', 'info');
        } else await download(`/report-engine/${code}/xlsx`, `${body.file_name}.xlsx`, body);
      } catch (e) {
        toast(errorText(e), 'error');
      } finally {
        setExporting(false);
      }
      return;
    }
    const t = table();
    if (kind === 'pdf' && t.rows.length > EXPORT_MAX_ROWS.pdf && data.background_export) { await queuePdf(); return; }
    if (t.rows.length > EXPORT_MAX_ROWS[kind]) { toast(`Quá ${EXPORT_MAX_ROWS[kind]} dòng — thu hẹp điều kiện hoặc bỏ dòng chi tiết.`, 'error'); return; }
    try {
      await (kind === 'xlsx' ? exportXlsx : exportPdf)(`${title} ${data.from.slice(0, 10)}_${data.to.slice(0, 10)}`, title.toUpperCase(), t.cols, t.rows, null, subtitle);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Điều kiện của lần Xem gần nhất cho lịch gửi (202): bỏ từ / đến ngày (tính theo kỳ lúc gửi), giữ cột đang hiện, phần tiêu đề phụ sau ngày. */
  const scheduleRequest = () => {
    if (!data || !shown) return null;
    const { from: _f, to: _t, ...query } = lastQuery.current;
    void _f; void _t;
    return {
      query, columns: [...(shown.label ? ['label'] : []), ...shown.detail.map((c) => c.code), ...shown.measures.map((m) => m.code)],
      title: title.toUpperCase(), label_title: labelTitle || null, subtitle_suffix: subtitle.replace(/^Từ ngày \S+ đến ngày \S+/, ''),
    };
  };

  if (missing) return <div className="page-pad muted">Không có quyền xem báo cáo này hoặc báo cáo đã bị tắt.</div>;
  const blocked = custom ? !custom.can_export : exportBlocked(code);
  return (
    <ReportFrame screenKey={code} params={params} setParams={setParams} onRun={run} loading={loading || !def} ranAt={ranAt} presetExtra={presetCols}
      extra={def && <>
        <label className="tb-field">Cộng nhóm
          <select className="inp tb-select" aria-label="Cộng nhóm cấp 1" value={params.group1}
            onChange={(e) => setParams({ ...params, group1: e.target.value, group2: params.group2 === e.target.value ? '' : params.group2 })}>
            <option value="">(Không — liệt kê từng dòng)</option>
            {def.dims.map((d) => <option key={d.code} value={d.code}>{d.label}</option>)}
          </select>
        </label>
        {params.group1 && (
          <label className="tb-field">Cấp 2
            <select className="inp tb-select" aria-label="Cộng nhóm cấp 2" value={params.group2} onChange={(e) => setParams({ ...params, group2: e.target.value })}>
              <option value="">(Không)</option>
              {def.dims.filter((d) => d.code !== params.group1).map((d) => <option key={d.code} value={d.code}>{d.label}</option>)}
            </select>
          </label>
        )}
        {canCompare && (
          <label className="tb-field" title="Thêm cột số liệu kỳ so sánh, chênh lệch và % tăng / giảm của một chỉ tiêu">So sánh
            <select className="inp tb-select" aria-label="Kỳ so sánh" value={params.compare ?? ''} onChange={(e) => setParams({
              ...params, compare: e.target.value,
              // Lần đầu chọn kỳ tự chọn: gợi ý cùng kỳ năm trước, người dùng sửa lại.
              ...(e.target.value === 'custom' && !params.cmpFrom && !params.cmpTo && params.from && params.to
                ? { cmpFrom: yearBefore(params.from), cmpTo: yearBefore(params.to) } : {}),
            })}>
              <option value="">(Không)</option>
              <option value="prev">Kỳ trước</option>
              <option value="year">Cùng kỳ năm trước</option>
              <option value="custom">Kỳ tự chọn</option>
            </select>
          </label>
        )}
        {compare === 'custom' && <>
          <label className="tb-field">So sánh từ <DateInput value={params.cmpFrom} onChange={(v) => setParams({ ...params, cmpFrom: v ?? '' })} /></label>
          <label className="tb-field">đến <DateInput value={params.cmpTo} onChange={(v) => setParams({ ...params, cmpTo: v ?? '' })} /></label>
        </>}
        {compare && (
          <div className="tb-field">Chỉ tiêu
            <MeasurePicker measures={def.measures} value={cmpCodes} onChange={(v) => setParams({ ...params, cmpMeasure: v.join(',') })} />
          </div>
        )}
        {params.group1 && !compare && <label className="tb-field"><input type="checkbox" checked={params.detail} onChange={(e) => setParams({ ...params, detail: e.target.checked })} /> Hiện dòng chi tiết</label>}
        <label className="tb-field">Sắp theo
          <select className="inp tb-select" aria-label="Sắp theo chỉ tiêu" value={sort}
            onChange={(e) => setParams({ ...params, sort: e.target.value, top: e.target.value ? params.top : '' })}>
            <option value="">{params.group1 ? '(Mã nhóm)' : '(Ngày, số chứng từ)'}</option>
            {def.measures.map((m) => <option key={m.code} value={m.code}>{m.label}</option>)}
            {cmpCols.map((c) => <option key={c.code} value={c.code}>{c.label}</option>)}
          </select>
        </label>
        {sort && (
          <select className="inp tb-select" aria-label="Chiều sắp xếp" value={params.desc === false ? 'asc' : 'desc'}
            onChange={(e) => setParams({ ...params, desc: e.target.value !== 'asc' })}>
            <option value="desc">Giảm dần</option>
            <option value="asc">Tăng dần</option>
          </select>
        )}
        {params.group1 && sort && (
          <label className="tb-field" title="Chỉ hiện N nhóm cấp 1 đầu theo chỉ tiêu sắp xếp; các nhóm sau gộp một dòng, TỔNG CỘNG vẫn gồm tất cả">Hiện
            <input className="inp" style={{ width: 56 }} aria-label="Số nhóm đầu" inputMode="numeric" placeholder="tất cả" value={params.top ?? ''}
              onChange={(e) => setParams({ ...params, top: e.target.value.replace(/\D/g, '').slice(0, 4) })} /> nhóm đầu
          </label>
        )}
        <label className="tb-field"><input type="checkbox" checked={params.total} onChange={(e) => setParams({ ...params, total: e.target.checked })} /> Dòng TỔNG CỘNG</label>
        {def.draft_option && <label className="tb-field" title="Mặc định chỉ lấy chứng từ đã ghi sổ">
          <input type="checkbox" checked={params.draft} onChange={(e) => setParams({ ...params, draft: e.target.checked })} /> Gồm chứng từ chưa ghi sổ</label>}
        {def.filters.map((f) => (
          <label key={f.code} className="tb-field">{f.label}
            {f.kind === 'select' ? (
              <select className="inp tb-select" aria-label={f.label} value={params.filters[f.code] ?? ''} onChange={(e) => setFilter(f.code, e.target.value)}>
                {!f.required && <option value="">(Tất cả)</option>}
                {f.options!.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
              </select>
            ) : f.kind === 'account' ? (
              <input className="inp" style={{ width: 80 }} aria-label={f.label} inputMode="numeric" value={params.filters[f.code] ?? ''}
                onChange={(e) => setFilter(f.code, e.target.value.replace(/\D/g, ''))} />
            ) : (
              <span style={{ width: 150 }}><Combo value={params.filters[f.code] || null} options={opts[f.kind]} allowClear showValue dropdownWidth={380}
                onChange={(v) => setFilter(f.code, v)} /></span>
            )}
          </label>
        ))}
      </>}
      actions={<>
        {custom?.toolbar}
        <button className="btn" disabled={!data} onClick={openCheck} title="Kiểm tra chứng từ nháp, giá xuất / tỷ giá cần tính lại, kỳ chưa khoá… của kỳ đang xem">
          <ShieldCheck size={14} /> Kiểm tra</button>
        <button className={'btn' + (cols.hidden.length || cols.order.length ? ' is-on' : '')} disabled={!def} onClick={() => setColsOpen(true)}
          title="Chọn, ẩn, sắp xếp cột"><Columns3 size={14} /> Cột</button>
        {!blocked && <>
          <button className="btn" disabled={!data || exporting} onClick={() => doExport('xlsx')}
            title={data?.truncated ? `Máy chủ chạy lại báo cáo và xuất đủ (tối đa ${data.export_max_rows.toLocaleString('vi-VN')} dòng)` : undefined}>
            <Download size={14} /> {exporting ? 'Đang tạo tệp…' : 'Excel'}</button>
          <button className="btn" disabled={!data || exporting} onClick={() => doExport('pdf')}><FileText size={14} /> PDF</button>
          {data?.background_export && <div className="top-menu-wrap" ref={csvRef}>
            <button className="btn" disabled={exporting} onClick={() => setCsvOpen(!csvOpen)} aria-haspopup="menu"
              title="CSV xuất nền ở máy chủ — liệt kê từng dòng thì không giới hạn số dòng; tệp lớn được nén zip"><FileText size={14} /> CSV</button>
            {csvOpen && <div className="top-menu" role="menu" aria-label="Kiểu CSV">
              {CSV_STYLES.map((o) => (
                <button key={o.code} role="menuitem" className="top-menu-item link-btn" title={o.hint}
                  onClick={() => { csvStyle.current = o.code; localStorage.setItem(CSV_STYLE_KEY, o.code); setCsvOpen(false); void doExport('csv'); }}>
                  {o.label}{csvStyle.current === o.code ? ' ✓' : ''}</button>
              ))}
            </div>}
          </div>}
          {!custom && <div className="top-menu-wrap" ref={moreRef}>
            <button className="btn btn-icon" onClick={() => setMoreOpen(!moreOpen)} aria-haspopup="menu" aria-expanded={moreOpen}
              title="Thêm: Tệp xuất, Hẹn giờ gửi" aria-label="Thêm thao tác" data-testid="report-more"><MoreHorizontal size={15} /></button>
            {moreOpen && <div className="top-menu top-menu-right" role="menu" aria-label="Thêm thao tác">
              <button role="menuitem" className="top-menu-item" onClick={() => { setMoreOpen(false); setFilesOpen(true); }}
                title="Tệp Excel xuất nền (bảng lớn) của bạn trong đơn vị này"><FolderDown size={14} /> Tệp xuất</button>
              <button role="menuitem" className="top-menu-item" onClick={() => { setMoreOpen(false); setScheduleOpen(true); }}
                title="Tự gửi báo cáo này qua email theo lịch (hằng ngày / tuần / tháng)" data-testid="rsch-open"><AlarmClock size={14} /> Hẹn giờ gửi</button>
            </div>}
          </div>}
        </>}
      </>}>
      {check && <CheckDialog items={check.items} onClose={() => setCheck(null)} acked={loadAck(code)}
        onResetAck={() => { saveAck(code, null); setCheck({ ...check }); toast('Xuất báo cáo này sẽ hỏi lại khi có cảnh báo.', 'info'); }}
        onExport={check.kind ? (remember) => {
          // Nhớ thêm các loại cảnh báo đang có (giữ loại đã nhớ trước đó).
          if (remember) saveAck(code, [...new Set([...loadAck(code), ...warnKeys(check.items)])]);
          void runExport(check.kind!);
        } : undefined} />}
      {filesOpen && <ExportsDialog onClose={() => setFilesOpen(false)} />}
      {scheduleOpen && <ReportScheduleDialog code={code} title={title} current={scheduleRequest()} onClose={() => setScheduleOpen(false)} />}
      {colsOpen && def && <ColumnsDialog def={def} prefs={cols} onChange={saveCols} onClose={() => setColsOpen(false)} />}
      <div className="page-pad fs-page">
        <div className="report-head">
          <h2>{title.toUpperCase()}</h2>
          <div className="muted">{data ? subtitle : def?.description}</div>
        </div>
        {data?.truncated && <div className="check-strip warn">Kết quả quá {data.max_rows.toLocaleString('vi-VN')} dòng — chỉ hiện {data.max_rows.toLocaleString('vi-VN')} dòng đầu, tổng cộng chưa đủ. Thu hẹp điều kiện, hoặc cộng nhóm và bỏ dòng chi tiết{!blocked && <>; bấm <b>Excel</b> để máy chủ xuất đủ (tối đa {data.export_max_rows.toLocaleString('vi-VN')} dòng{data.background_export ? ' — chạy nền, tệp tự tải về khi xong' : ''})</>}.</div>}
        {data && shown && (
          <div style={{ overflowX: 'auto', flexShrink: 0 }}>
            <table className="fs-table eng-table">
              <thead><tr>
                {shown.label && <th>{labelTitle}</th>}
                {shown.detail.map((c) => <th key={c.code} className={isNum(c.type) ? 'r' : undefined}>{c.label}</th>)}
                {shown.measures.map((m) => <th key={m.code} className="r">{m.label}</th>)}
              </tr></thead>
              <tbody>
                {data.rows.length === 0 && <tr><td colSpan={99} className="muted c">Không có số liệu trong kỳ đã chọn.</td></tr>}
                {data.rows.map((r, i) => (
                  <tr key={i} className={`eng-${r.kind}${r.kind === 'group' ? ` eng-l${r.level}` : ''}`}>
                    {shown.label && <td className="eng-label">{r.label}</td>}
                    {shown.detail.map((c, k) => (
                      <td key={c.code} className={isNum(c.type) ? 'r' : undefined}>
                        {r.kind === 'detail' ? fmt(r.cells[c.code], c.type) : r.kind === 'total' && !shown.label && k === 0 ? r.label : ''}
                      </td>
                    ))}
                    {shown.measures.map((m) => <td key={m.code} className="r">{fmt(r.cells[m.code], m.type)}</td>)}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {def?.note && <div className="fs-note muted small">Ghi chú: {def.note}</div>}
      </div>
    </ReportFrame>
  );
}
