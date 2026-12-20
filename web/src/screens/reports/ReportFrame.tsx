import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Bookmark, Clock, Play, Trash2 } from 'lucide-react';
import type { GridPageResult, GridQuery } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { toast } from '../../components/ui';
import { del, errorText, get, post } from '../../lib/api';
import { fmtDateTime, isoMonthEnd, isoMonthStart, isoToday, isoYearStart } from '../../lib/format';
import { takePreset } from '../../lib/reportCenter';

export type Range = { from: string | null; to: string | null };

export function presetRange(key: string): Range {
  const t = isoToday();
  const y = t.slice(0, 4);
  const m = Number(t.slice(5, 7));
  switch (key) {
    case 'month':
      return { from: isoMonthStart(t), to: isoMonthEnd(t) };
    case 'prev-month': {
      const d = new Date(Number(y), m - 2, 1);
      const iso = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-01`;
      return { from: iso, to: isoMonthEnd(iso) };
    }
    case 'quarter': {
      const q = Math.floor((m - 1) / 3);
      const start = `${y}-${String(q * 3 + 1).padStart(2, '0')}-01`;
      return { from: start, to: isoMonthEnd(`${y}-${String(q * 3 + 3).padStart(2, '0')}-01`) };
    }
    case 'last-year':
      return { from: `${Number(y) - 1}-01-01`, to: `${Number(y) - 1}-12-31` };
    default:
      return { from: isoYearStart(t), to: `${y}-12-31` };
  }
}

type Saved = { id: number; name: string; payload: string };

/** Khoá riêng trong payload mẫu cho phần không phải điều kiện lọc (vd lựa chọn cột của báo cáo phân tích) — không đưa vào params. */
export const PRESET_EXTRA = '_cols';
/** Tách payload mẫu thành điều kiện lọc + phần kèm theo (null khi mẫu không có — mẫu lưu trước khi có tính năng). */
export function splitPreset(payload: Record<string, unknown>): { params: Record<string, unknown>; extra: unknown } {
  const { [PRESET_EXTRA]: extra, ...params } = payload;
  return { params, extra: extra ?? null };
}

/**
 * Khung báo cáo: điều kiện + nút Xem + mẫu lọc đã lưu. Báo cáo chạy khi bấm Xem (không tự chạy lại
 * mỗi lần gõ), giống thói quen dùng sổ sách kế toán.
 */
export function ReportFrame<P extends Range>(props: {
  screenKey: string;
  params: P;
  setParams: (p: P) => void;
  extra?: ReactNode;
  onRun: () => void;
  loading: boolean;
  ranAt: Date | null;
  actions?: ReactNode;
  children: ReactNode;
  /** Phần lưu kèm mẫu ngoài điều kiện lọc: get khi lưu mẫu, apply khi áp mẫu có phần này; label hiện cạnh tên mẫu. */
  presetExtra?: { get: () => unknown; apply: (v: unknown) => void; label: string };
}) {
  const { params, setParams } = props;
  const [saved, setSaved] = useState<Saved[]>([]);
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);

  const loadSaved = () => get<Saved[]>('/saved-filters', { screen: props.screenKey }).then(setSaved, () => undefined);
  // Bộ lọc đã lưu chọn từ Trung tâm báo cáo (195): áp vào điều kiện khi mở màn.
  useEffect(() => {
    const pre = takePreset(props.screenKey);
    if (pre) {
      applyPayload(pre);
      toast('Đã áp bộ lọc đã lưu — bấm Xem để chạy báo cáo.');
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  useEffect(() => {
    loadSaved();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [props.screenKey]);
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => !ref.current?.contains(e.target as Node) && setOpen(false);
    window.addEventListener('mousedown', close);
    return () => window.removeEventListener('mousedown', close);
  }, [open]);

  function applyPayload(payload: Record<string, unknown>) {
    const { params: p, extra } = splitPreset(payload);
    setParams({ ...params, ...p });
    if (extra != null) props.presetExtra?.apply(extra);
  }
  const hasExtra = (s: Saved) => { try { return PRESET_EXTRA in JSON.parse(s.payload); } catch { return false; } };

  async function saveCurrent() {
    const name = window.prompt('Tên mẫu điều kiện lọc:');
    if (!name?.trim()) return;
    try {
      await post('/saved-filters', { screen_key: props.screenKey, name: name.trim(), payload: JSON.stringify(props.presetExtra ? { ...params, [PRESET_EXTRA]: props.presetExtra.get() } : params) });
      toast('Đã lưu mẫu.');
      loadSaved();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <div className="split">
      <div className="toolbar report-params">
        <select
          className="inp tb-select"
          aria-label="Kỳ báo cáo"
          value=""
          onChange={(e) => e.target.value && setParams({ ...params, ...presetRange(e.target.value) })}
        >
          <option value="">Kỳ nhanh…</option>
          <option value="month">Tháng này</option>
          <option value="prev-month">Tháng trước</option>
          <option value="quarter">Quý này</option>
          <option value="year">Năm nay</option>
          <option value="last-year">Năm trước</option>
        </select>
        <span className="tb-range"><label className="tb-field">Từ ngày <DateInput value={params.from} onChange={(v) => setParams({ ...params, from: v })} /></label>
          <label className="tb-field">Đến ngày <DateInput value={params.to} onChange={(v) => setParams({ ...params, to: v })} /></label></span>
        {props.extra}
        <button className="btn btn-primary" onClick={props.onRun} disabled={props.loading || !params.from || !params.to}>
          <Play size={14} /> Xem
        </button>
        {props.actions}
        <span className="toolbar-sep" />
        {props.ranAt && (
          <span className="muted small ran-at" title={`Số liệu tại lúc ${fmtDateTime(props.ranAt.toISOString())}`}>
            <Clock size={13} aria-hidden="true" /> <span className="sr-only">Số liệu tại lúc </span>{fmtDateTime(props.ranAt.toISOString()).slice(-5)}</span>
        )}
        <div className="top-menu-wrap" ref={ref}>
          <button className="btn btn-icon" onClick={() => setOpen(!open)} title="Mẫu điều kiện lọc: lưu, áp mẫu đã lưu" aria-label="Mẫu điều kiện lọc"
            aria-haspopup="menu" aria-expanded={open}><Bookmark size={15} /></button>
          {open && (
            <div className="top-menu top-menu-right">
              <div className="top-menu-title">
                Mẫu điều kiện lọc
                <button className="btn btn-sm" onClick={saveCurrent}>+ Lưu mẫu hiện tại</button>
              </div>
              {saved.length === 0 && <div className="muted small pad">Chưa có mẫu nào.</div>}
              {saved.map((s) => (
                <div key={s.id} className="top-menu-item saved-item">
                  <button
                    className="link-btn"
                    onClick={() => {
                      try {
                        applyPayload(JSON.parse(s.payload));
                        setOpen(false);
                      } catch {
                        toast('Mẫu bị hỏng.', 'error');
                      }
                    }}
                  >
                    {s.name}
                  </button>
                  {props.presetExtra && hasExtra(s) && <span className="muted small" title="Mẫu lưu kèm lựa chọn cột">{props.presetExtra.label}</span>}
                  <button className="icon-btn" title="Xoá mẫu" onClick={() => del(`/saved-filters/${s.id}`).then(loadSaved)}>
                    <Trash2 size={13} />
                  </button>
                </div>
              ))}
            </div>
          )}
        </div>
      </div>
      <div className="split-fill">{props.children}</div>
    </div>
  );
}

/** Hook chạy báo cáo: gom loading/ranAt/lỗi. */
export function useReport<T>(fetcher: () => Promise<T>) {
  const [data, setData] = useState<T | null>(null);
  const [loading, setLoading] = useState(false);
  const [ranAt, setRanAt] = useState<Date | null>(null);
  const run = async () => {
    setLoading(true);
    try {
      setData(await fetcher());
      setRanAt(new Date());
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  return { data, loading, ranAt, run };
}

/**
 * Báo cáo bảng lớn phân trang phía máy chủ (DataGrid remote): "Xem" chốt tham số đang chọn và tải lại từ trang đầu; lưới tự hỏi từng trang.
 * fetchPage nhận tham số đã chốt (không phải tham số đang sửa trên thanh công cụ).
 */
export function useRemoteGrid<T, P>(params: P, fetchPage: (p: P, g: GridQuery) => Promise<GridPageResult<T>>, autoRun = true) {
  const [query, setQuery] = useState<{ v: number; p: P }>(() => ({ v: autoRun ? 1 : 0, p: params }));
  const [ranAt, setRanAt] = useState<Date | null>(null);
  const fetchRef = useRef(fetchPage);
  fetchRef.current = fetchPage;
  /** Tải lại từ trang đầu với tham số đang chọn (hoặc tham số truyền vào — khi vừa đổi state mà chưa render lại). */
  const run = (p?: P) => setQuery((q) => ({ v: q.v + 1, p: p ?? params }));
  const load = useCallback(async (g: GridQuery) => {
    const r = await fetchRef.current(query.p, g);
    setRanAt(new Date());
    return r;
  }, [query]);
  const remote = useMemo(() => ({ load, version: query.v }), [load, query.v]);
  return { remote, run, ranAt, ran: query.p };
}
