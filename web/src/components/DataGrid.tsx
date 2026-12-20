import { pageRect, pageZoom, viewH, viewW } from '../lib/theme';
import { useEffect, useMemo, useRef, useState, type ReactNode, type MouseEvent as RMouseEvent } from 'react';
import { createPortal } from 'react-dom';
import { ArrowDown, ArrowUp, ChevronLeft, ChevronRight, ChevronsLeft, ChevronsRight, Columns3, Copy, Download, FileSpreadsheet, FileText, Filter, Lock, Unlock } from 'lucide-react';
import { EXPORT_MAX_ROWS, errorText, exportPdf, exportXlsx } from '../lib/api';
import { exportBlocked, useReports } from '../lib/reportCenter';
import { fmtDate, fmtMoney, plain } from '../lib/format';
import { Spinner, toast } from './ui';
import { GridLayoutDialog } from './GridLayoutDialog';
import { applyGridLayout, useGridLayout } from '../lib/gridLayouts';
import { can } from '../lib/session';

export type ColType = 'text' | 'money' | 'number' | 'date' | 'bool';

export type Column<T> = {
  key: string;
  title: string;
  width?: number;
  type?: ColType;
  align?: 'left' | 'right' | 'center';
  /** Giá trị thô dùng để lọc/sắp xếp/tổng; mặc định row[key]. */
  value?: (row: T) => unknown;
  render?: (row: T) => ReactNode;
  total?: boolean;
  decimals?: number;
  /** Lớp CSS cho ô theo dòng (vd. tô đậm dòng tổng hợp). */
  cellClass?: (row: T) => string | undefined;
};

/** Yêu cầu một trang gửi máy chủ (chế độ remote): trang từ 0, cỡ trang, cột sắp xếp, chiều, lọc theo cột (như lọc của lưới). */
export type GridQuery = { page: number; size: number; sort: string | null; dir: 1 | -1; filters: Record<string, string> };
/** Một trang máy chủ trả: dòng của trang, số dòng sau lọc, tổng các cột có cộng (trên toàn bộ dòng sau lọc). */
export type GridPageResult<T> = { rows: T[]; total: number; totals?: Record<string, number>; /** Trang thực trả (máy chủ chuyển tới dòng focus). */ page?: number };
/** Tham số dạng query cho API phân trang (Infrastructure/GridQuery.cs). */
export const gridParams = (q: GridQuery) => ({
  page: q.page, size: q.size, sort: q.sort ?? undefined, dir: q.dir === -1 ? -1 : undefined,
  f: Object.keys(q.filters).length ? JSON.stringify(q.filters) : undefined,
});

export type MenuItem = { label: string; icon?: ReactNode; onClick: () => void; disabled?: boolean; danger?: boolean } | 'sep';

type Props<T> = {
  rows: T[];
  columns: Column<T>[];
  rowKey: (row: T) => string | number;
  selectedKey?: string | number | null;
  onSelect?: (row: T) => void;
  onOpen?: (row: T) => void;
  rowMenu?: (row: T) => MenuItem[];
  rowClass?: (row: T) => string | undefined;
  loading?: boolean;
  emptyText?: string;
  /** Lưu độ rộng cột, số cột khoá, cỡ trang theo màn. */
  storageKey?: string;
  exportName?: string;
  pageSizes?: number[];
  defaultPageSize?: number;
  /** Tổng do máy chủ tính sẵn (báo cáo có dòng cha/con — cộng dòng sẽ trùng). */
  externalTotals?: Record<string, number>;
  /** Dòng tổng ở trên cùng (như báo cáo) thay vì chỉ ở chân. */
  totalsOnTop?: boolean;
  footerExtra?: ReactNode;
  /** Gọi khi tập dòng sau lọc thay đổi (để màn cha tính tổng/xuất). */
  onFilteredChange?: (rows: T[]) => void;
  initialFilters?: Record<string, string>;
  onFiltersChange?: (f: Record<string, string>) => void;
  /**
   * Dữ liệu ở máy chủ (bảng rất lớn): lưới chỉ giữ trang đang xem — mỗi lần đổi trang / lọc / sắp xếp gọi load; rows bỏ qua.
   * version: tăng để tải lại từ trang đầu (0 = chưa tải).
   */
  remote?: { load: (q: GridQuery) => Promise<GridPageResult<T>>; version: number; /** Đổi thì về trang đầu (không có: theo version). */ reset?: number };
};

type Prefs = { widths: Record<string, number>; /** null = theo cấu hình đơn vị (209). */ frozen: number | null; pageSize: number };

function cellValue<T>(c: Column<T>, r: T): unknown {
  return c.value ? c.value(r) : (r as Record<string, unknown>)[c.key];
}

function cellText<T>(c: Column<T>, r: T): string {
  const v = cellValue(c, r);
  switch (c.type) {
    case 'money':
      // Sổ sách kế toán để trống ô không phát sinh thay vì in số 0.
      return Number(v) === 0 ? '' : fmtMoney(v, c.decimals ?? 0);
    case 'number':
      return fmtMoney(v, c.decimals ?? 2);
    case 'date':
      return fmtDate(v);
    case 'bool':
      return v ? '✓' : '';
    default:
      return v === null || v === undefined ? '' : String(v);
  }
}

/** Lọc cột: số hỗ trợ >, <, >=, <=, =; còn lại tìm chuỗi không dấu. */
function matches<T>(c: Column<T>, r: T, f: string): boolean {
  const q = f.trim();
  if (!q) return true;
  if ((c.type === 'money' || c.type === 'number') && /^(>=|<=|>|<|=)/.test(q)) {
    const m = /^(>=|<=|>|<|=)\s*(.+)$/.exec(q);
    if (m) {
      const target = Number(m[2].replace(/\./g, '').replace(',', '.'));
      const v = Number(cellValue(c, r) ?? 0);
      if (Number.isFinite(target)) {
        switch (m[1]) {
          case '>': return v > target;
          case '<': return v < target;
          case '>=': return v >= target;
          case '<=': return v <= target;
          default: return v === target;
        }
      }
    }
  }
  if (c.type === 'bool') {
    const v = !!cellValue(c, r);
    const p = plain(q);
    if (['1', 'x', 'co', 'true', '✓'].includes(p)) return v;
    if (['0', 'khong', 'false'].includes(p)) return !v;
  }
  return plain(cellText(c, r)).includes(plain(q));
}

export function DataGrid<T>(p: Props<T>) {
  useReports();
  // 195: báo cáo chỉ được xem trên màn hình — ẩn xuất Excel / PDF / CSV (máy chủ cũng chặn xuất Excel / PDF theo màn đang mở).
  const noExport = exportBlocked();
  const prefsKey = p.storageKey ? 'erp.grid.' + p.storageKey : null;
  const [prefs, setPrefs] = useState<Prefs>(() => {
    const def: Prefs = { widths: {}, frozen: null, pageSize: p.defaultPageSize ?? 50 };
    if (!prefsKey) return def;
    try {
      return { ...def, ...JSON.parse(localStorage.getItem(prefsKey) ?? '{}') };
    } catch {
      return def;
    }
  });
  useEffect(() => {
    if (prefsKey) localStorage.setItem(prefsKey, JSON.stringify(prefs));
  }, [prefs, prefsKey]);

  // 209: cấu hình cột theo đơn vị (ẩn / thứ tự / tên / độ rộng / khoá mặc định) — áp trước mọi xử lý của lưới (lọc, tổng, xuất).
  const layout = useGridLayout(p.storageKey);
  const columns = useMemo(() => applyGridLayout(p.columns, layout), [p.columns, layout]);
  const frozen = prefs.frozen ?? layout?.frozen ?? 0;
  const [layoutOpen, setLayoutOpen] = useState(false);

  const [filters, setFilters] = useState<Record<string, string>>(p.initialFilters ?? {});
  const [sort, setSort] = useState<{ key: string; dir: 1 | -1 } | null>(null);
  const [page, setPage] = useState(0);
  const [menu, setMenu] = useState<{ x: number; y: number; row: T; col: Column<T> } | null>(null);
  /** Đang tạo tệp Excel / PDF ở máy chủ (bảng cả năm mất vài giây): khoá nút, tránh bấm lặp. */
  const [exporting, setExporting] = useState<'xlsx' | 'pdf' | null>(null);

  useEffect(() => {
    if (p.initialFilters) setFilters(p.initialFilters);
  }, [p.initialFilters]);

  /* ----- chế độ remote: trang hiện tại do máy chủ trả ----- */
  const [remoteData, setRemoteData] = useState<GridPageResult<T> | null>(null);
  const [remoteBusy, setRemoteBusy] = useState(false);
  const [remoteFilters, setRemoteFilters] = useState(filters);
  useEffect(() => {
    if (!p.remote) return;
    const t = setTimeout(() => setRemoteFilters(filters), 350);   // gõ lọc xong mới hỏi máy chủ
    return () => clearTimeout(t);
  }, [filters, p.remote]);
  const remoteVersion = p.remote?.version ?? 0;
  const remoteReset = p.remote?.reset ?? remoteVersion;
  useEffect(() => {
    setPage(0);
  }, [remoteReset]);

  const setFilter = (key: string, v: string) => {
    const next = { ...filters, [key]: v };
    if (!v) delete next[key];
    setFilters(next);
    setPage(0);
    p.onFiltersChange?.(next);
  };

  const filtered = useMemo(() => {
    const active = columns.filter((c) => filters[c.key]);
    let list = active.length ? p.rows.filter((r) => active.every((c) => matches(c, r, filters[c.key]))) : p.rows;
    if (sort) {
      const c = columns.find((x) => x.key === sort.key);
      if (c) {
        const numeric = c.type === 'money' || c.type === 'number';
        list = [...list].sort((a, b) => {
          const va = cellValue(c, a);
          const vb = cellValue(c, b);
          if (numeric) return (Number(va ?? 0) - Number(vb ?? 0)) * sort.dir;
          return String(va ?? '').localeCompare(String(vb ?? ''), 'vi', { numeric: true }) * sort.dir;
        });
      }
    }
    return list;
  }, [p.rows, columns, filters, sort]);

  const { onFilteredChange } = p;
  useEffect(() => {
    onFilteredChange?.(filtered);
  }, [filtered, onFilteredChange]);

  const pageSize = prefs.pageSize;
  const count = p.remote ? remoteData?.total ?? 0 : filtered.length;
  const pageCount = Math.max(1, Math.ceil(count / pageSize));
  const curPage = Math.min(page, pageCount - 1);
  const pageRows = p.remote ? remoteData?.rows ?? [] : filtered.slice(curPage * pageSize, curPage * pageSize + pageSize);

  const remoteLoad = p.remote?.load;
  useEffect(() => {
    if (!remoteLoad || !remoteVersion) return;
    let alive = true;
    setRemoteBusy(true);
    remoteLoad({ page, size: pageSize, sort: sort?.key ?? null, dir: sort?.dir ?? 1, filters: remoteFilters })
      .then((r) => {
        if (!alive) return;
        // Trang vượt quá số trang sau khi lọc → quay về trang cuối còn dữ liệu.
        if (r.rows.length === 0 && r.total > 0 && page > 0) setPage(Math.max(0, Math.ceil(r.total / pageSize) - 1));
        else {
          setRemoteData(r);
          if (r.page !== undefined && r.page !== page) setPage(r.page);   // máy chủ chuyển tới trang có dòng cần hiện
        }
      })
      .catch((e) => alive && toast(errorText(e), 'error'))
      .finally(() => alive && setRemoteBusy(false));
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [remoteVersion, page, pageSize, sort, remoteFilters]);

  /** Mọi dòng đang lọc / sắp xếp (kết xuất): remote thì hỏi máy chủ cả bảng (tối đa max + 1 dòng để biết vượt giới hạn). */
  async function allRows(max: number): Promise<{ rows: T[]; total: number }> {
    if (!p.remote) return { rows: filtered, total: filtered.length };
    const r = await p.remote.load({ page: 0, size: max + 1, sort: sort?.key ?? null, dir: sort?.dir ?? 1, filters });
    return { rows: r.rows, total: r.total };
  }

  const totals = useMemo(() => {
    if (p.externalTotals) return p.externalTotals;
    if (p.remote) return remoteData?.totals ?? {};
    const t: Record<string, number> = {};
    for (const c of columns)
      if (c.total) t[c.key] = filtered.reduce((s, r) => s + Number(cellValue(c, r) ?? 0), 0);
    return t;
  }, [filtered, columns, p.externalTotals, p.remote, remoteData]);
  const hasTotals = columns.some((c) => c.total);

  const widthOf = (c: Column<T>) => prefs.widths[c.key] ?? layout?.widths[c.key] ?? c.width ?? 120;
  const lefts: number[] = [];
  columns.reduce((acc, c, i) => {
    lefts[i] = acc;
    return acc + widthOf(c);
  }, 0);
  const tableWidth = columns.reduce((s, c) => s + widthOf(c), 0);

  const alignOf = (c: Column<T>) => c.align ?? (c.type === 'money' || c.type === 'number' ? 'right' : c.type === 'date' || c.type === 'bool' ? 'center' : 'left');
  const stickyStyle = (i: number) =>
    i < frozen ? { position: 'sticky' as const, left: lefts[i], zIndex: 2 } : undefined;

  /* ----- kéo đổi độ rộng cột ----- */
  const drag = useRef<{ key: string; startX: number; startW: number } | null>(null);
  function startResize(e: RMouseEvent, c: Column<T>) {
    e.preventDefault();
    e.stopPropagation();
    drag.current = { key: c.key, startX: e.clientX, startW: widthOf(c) };
    const move = (ev: MouseEvent) => {
      const d = drag.current;
      if (!d) return;
      const w = Math.max(48, d.startW + (ev.clientX - d.startX) / pageZoom());
      setPrefs((pr) => ({ ...pr, widths: { ...pr.widths, [d.key]: w } }));
    };
    const up = () => {
      drag.current = null;
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  }

  async function exportCsv() {
    let data: T[];
    try {
      data = (await allRows(EXPORT_MAX_ROWS.xlsx)).rows;
    } catch (e) {
      toast(errorText(e), 'error');
      return;
    }
    const esc = (s: string) => (/[",\n;]/.test(s) ? '"' + s.replace(/"/g, '""') + '"' : s);
    const raw = (c: Column<T>, r: T) => {
      const v = cellValue(c, r);
      if (c.type === 'money' || c.type === 'number') return v === null || v === undefined ? '' : String(v);
      return cellText(c, r);
    };
    const lines = [columns.map((c) => esc(c.title)).join(',')];
    for (const r of data) lines.push(columns.map((c) => esc(raw(c, r))).join(','));
    if (hasTotals) lines.push(columns.map((c, i) => (c.total ? String(totals[c.key]) : i === 0 ? 'Tổng cộng' : '')).join(','));
    const blob = new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = (p.exportName ?? 'du-lieu') + '.csv';
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 2000);
  }

  /** Excel phía máy chủ: gửi đúng các dòng đang lọc/sắp xếp; số tiền giữ dạng số để cộng được trong Excel. */
  async function exportServer(kind: 'xlsx' | 'pdf') {
    if (exporting) return;
    const max = EXPORT_MAX_ROWS[kind];
    const tooMany = (n: number) => toast(
      `${kind === 'pdf' ? 'PDF' : 'Excel'} tối đa ${max.toLocaleString('vi-VN')} dòng mỗi lần — bảng đang có ${n.toLocaleString('vi-VN')} dòng. ` +
        (kind === 'pdf' ? 'Hãy lọc bớt hoặc xuất Excel.' : 'Hãy lọc bớt / thu hẹp khoảng ngày.'),
      'error',
    );
    if (count > max) return tooMany(count);
    const raw = (c: Column<T>, r: T) => {
      const v = cellValue(c, r);
      if (c.type === 'money' || c.type === 'number') return v === null || v === undefined || v === '' ? null : Number(v);
      if (c.type === 'date') return v ? String(v).slice(0, 10) : null;
      if (c.type === 'bool') return !!v;
      return cellText(c, r);
    };
    setExporting(kind);
    try {
      const all = await allRows(max);
      if (all.total > max) return tooMany(all.total);
      await (kind === 'pdf' ? exportPdf : exportXlsx)(
        p.exportName ?? 'du-lieu',
        p.exportName ?? 'Dữ liệu',
        columns.map((c) => ({ title: c.title, type: c.type ?? 'text', width: widthOf(c) })),
        all.rows.map((r) => columns.map((c) => raw(c, r))),
        hasTotals ? columns.map((c) => (c.total ? Number(totals[c.key] ?? 0) : null)) : null,
      );
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setExporting(null);
    }
  }

  function onContext(e: RMouseEvent, row: T, col: Column<T>) {
    e.preventDefault();
    p.onSelect?.(row);
    setMenu({ x: e.clientX / pageZoom(), y: e.clientY / pageZoom(), row, col });
  }

  // Chữ "Tổng cộng" đặt ở cột đầu đủ rộng (cột ô chọn / số thứ tự hẹp làm chữ bị cắt còn "T…"), trước cột có tổng đầu tiên.
  const firstTotal = columns.findIndex((c) => c.total);
  const wideIdx = columns.findIndex((c, i) => !c.total && (firstTotal < 0 || i < firstTotal) && (c.width ?? 120) >= 70);
  const totalLabelIdx = wideIdx < 0 ? 0 : wideIdx;
  const totalRow = hasTotals ? (
    <tr className="dg-total">
      {columns.map((c, i) => (
        <td key={c.key} style={{ ...stickyStyle(i), textAlign: alignOf(c) }}>
          {c.total ? fmtMoney(totals[c.key], c.decimals ?? 0) : i === totalLabelIdx ? 'Tổng cộng' : ''}
        </td>
      ))}
    </tr>
  ) : null;

  const colIndex = menu ? columns.indexOf(menu.col) : -1;

  return (
    <div className="dg">
      <div className="dg-scroll">
        <table className="dg-table" style={{ width: tableWidth }}>
          <colgroup>
            {columns.map((c) => (
              <col key={c.key} style={{ width: widthOf(c) }} />
            ))}
          </colgroup>
          <thead>
            <tr className="dg-head">
              {columns.map((c, i) => (
                <th
                  key={c.key}
                  style={{ ...stickyStyle(i), textAlign: alignOf(c) }}
                  className={i === frozen - 1 ? 'dg-frozen-edge' : undefined}
                  onClick={() => {
                    setSort((s) => (s?.key === c.key ? (s.dir === 1 ? { key: c.key, dir: -1 } : null) : { key: c.key, dir: 1 }));
                    if (p.remote) setPage(0);
                  }}
                  title="Bấm để sắp xếp"
                >
                  <span className="dg-th">
                    {c.title}
                    {sort?.key === c.key && (sort.dir === 1 ? <ArrowUp size={12} /> : <ArrowDown size={12} />)}
                  </span>
                  <span className="dg-resize" onMouseDown={(e) => startResize(e, c)} onClick={(e) => e.stopPropagation()} />
                </th>
              ))}
            </tr>
            <tr className="dg-filter">
              {columns.map((c, i) => (
                <th key={c.key} style={stickyStyle(i)} className={i === frozen - 1 ? 'dg-frozen-edge' : undefined}>
                  <input
                    className="dg-filter-inp"
                    placeholder={c.type === 'money' || c.type === 'number' ? '> < =' : 'Lọc…'}
                    value={filters[c.key] ?? ''}
                    onChange={(e) => setFilter(c.key, e.target.value)}
                    aria-label={'Lọc ' + c.title}
                  />
                </th>
              ))}
            </tr>
            {p.totalsOnTop && totalRow}
          </thead>
          <tbody>
            {pageRows.map((r) => {
              const k = p.rowKey(r);
              return (
                <tr
                  key={k}
                  className={(k === p.selectedKey ? 'is-sel ' : '') + (p.rowClass?.(r) ?? '')}
                  onClick={() => p.onSelect?.(r)}
                  onDoubleClick={() => p.onOpen?.(r)}
                >
                  {columns.map((c, i) => (
                    <td
                      key={c.key}
                      style={{ ...stickyStyle(i), textAlign: alignOf(c) }}
                      className={(i === frozen - 1 ? 'dg-frozen-edge ' : '') + (c.cellClass?.(r) ?? '')}
                      onContextMenu={(e) => onContext(e, r, c)}
                    >
                      {c.render ? c.render(r) : cellText(c, r)}
                    </td>
                  ))}
                </tr>
              );
            })}
          </tbody>
          {!p.totalsOnTop && hasTotals && <tfoot>{totalRow}</tfoot>}
        </table>
        {(p.loading || remoteBusy) && (
          <div className="dg-overlay">
            <Spinner />
          </div>
        )}
        {!p.loading && !remoteBusy && count === 0 && <div className="dg-empty">{p.emptyText ?? 'Không có dữ liệu'}</div>}
      </div>

      <div className="dg-pager">
        <span>
          Hiển thị <b>{count ? curPage * pageSize + 1 : 0}–{Math.min(count, (curPage + 1) * pageSize)}</b> /{' '}
          <b>{count.toLocaleString('vi-VN')}</b> bản ghi
          {!p.remote && filtered.length !== p.rows.length && <span className="muted"> (lọc từ {p.rows.length})</span>}
        </span>
        {p.footerExtra}
        <span className="dg-pager-right">
          {exporting && (
            <span className="muted dg-exporting">
              <Spinner /> Đang tạo tệp {exporting === 'pdf' ? 'PDF' : 'Excel'}…
            </span>
          )}
          {noExport ? (
            <span className="muted small dg-view-only" title="Quản trị đặt báo cáo này chỉ xem trên màn hình">
              <Lock size={13} /> Chỉ được xem trên màn hình
            </span>
          ) : (
            <>
              <button className="icon-btn" title="Xuất Excel (.xlsx)" disabled={!!exporting} onClick={() => exportServer('xlsx')}>
                <FileSpreadsheet size={15} />
              </button>
              <button className="icon-btn" title="Xuất PDF" disabled={!!exporting} onClick={() => exportServer('pdf')}>
                <FileText size={15} />
              </button>
              <button className="icon-btn" title="Kết xuất CSV" onClick={exportCsv}>
                <Download size={15} />
              </button>
            </>
          )}
          {p.storageKey && can('sys.admin') && (
            <button className={'icon-btn' + (layout ? ' is-on' : '')} title="Cấu hình cột cho đơn vị (ẩn / thứ tự / tên cột — áp cho mọi người dùng)"
              onClick={() => setLayoutOpen(true)} data-testid="grid-layout">
              <Columns3 size={15} />
            </button>
          )}
          <button
            className={'icon-btn' + (frozen ? ' is-on' : '')}
            title={frozen ? 'Bỏ khoá cột' : 'Khoá cột đầu (chuột phải vào ô để khoá đến cột đó)'}
            onClick={() => setPrefs((pr) => ({ ...pr, frozen: frozen ? 0 : 1 }))}
          >
            {frozen ? <Lock size={15} /> : <Unlock size={15} />}
          </button>
          <label className="muted">
            Mỗi trang{' '}
            <select
              className="inp inp-sm"
              value={pageSize}
              onChange={(e) => {
                setPrefs((pr) => ({ ...pr, pageSize: Number(e.target.value) }));
                setPage(0);
              }}
            >
              {(p.pageSizes ?? [25, 50, 100, 500]).map((n) => (
                <option key={n} value={n}>{n}</option>
              ))}
            </select>
          </label>
          <button className="icon-btn" disabled={curPage === 0} onClick={() => setPage(0)} aria-label="Trang đầu"><ChevronsLeft size={15} /></button>
          <button className="icon-btn" disabled={curPage === 0} onClick={() => setPage(curPage - 1)} aria-label="Trang trước"><ChevronLeft size={15} /></button>
          <span className="dg-page">{curPage + 1}/{pageCount}</span>
          <button className="icon-btn" disabled={curPage >= pageCount - 1} onClick={() => setPage(curPage + 1)} aria-label="Trang sau"><ChevronRight size={15} /></button>
          <button className="icon-btn" disabled={curPage >= pageCount - 1} onClick={() => setPage(pageCount - 1)} aria-label="Trang cuối"><ChevronsRight size={15} /></button>
        </span>
      </div>

      {layoutOpen && p.storageKey && (
        <GridLayoutDialog gridKey={p.storageKey} columns={p.columns} layout={layout} onClose={() => setLayoutOpen(false)} />
      )}
      {menu && (
        <ContextMenu
          x={menu.x}
          y={menu.y}
          onClose={() => setMenu(null)}
          items={[
            { label: 'Sao chép giá trị', icon: <Copy size={14} />, onClick: () => navigator.clipboard?.writeText(cellText(menu.col, menu.row)) },
            {
              label: `Lọc theo: "${truncate(cellText(menu.col, menu.row), 28)}"`,
              icon: <Filter size={14} />,
              onClick: () => setFilter(menu.col.key, cellText(menu.col, menu.row)),
            },
            {
              label: frozen === colIndex + 1 ? 'Bỏ khoá cột' : `Khoá cột đến "${menu.col.title}"`,
              icon: <Lock size={14} />,
              onClick: () => setPrefs((pr) => ({ ...pr, frozen: frozen === colIndex + 1 ? 0 : colIndex + 1 })),
            },
            ...(p.rowMenu ? (['sep', ...p.rowMenu(menu.row)] as MenuItem[]) : []),
            ...(noExport ? [] : ([
              'sep',
              { label: 'Xuất Excel (.xlsx)', icon: <FileSpreadsheet size={14} />, onClick: () => exportServer('xlsx'), disabled: !!exporting },
              { label: 'Xuất PDF', icon: <FileText size={14} />, onClick: () => exportServer('pdf'), disabled: !!exporting },
              { label: 'Kết xuất CSV', icon: <Download size={14} />, onClick: exportCsv },
            ] as MenuItem[])),
          ]}
        />
      )}
    </div>
  );
}

function truncate(s: string, n: number) {
  return s.length > n ? s.slice(0, n - 1) + '…' : s;
}

export function ContextMenu(props: { x: number; y: number; items: MenuItem[]; onClose: () => void }) {
  const ref = useRef<HTMLDivElement>(null);
  const [pos, setPos] = useState({ x: props.x, y: props.y });
  useEffect(() => {
    const el = ref.current;
    if (el) {
      const r = pageRect(el);
      setPos({
        x: Math.min(props.x, viewW() - r.width - 8),
        y: Math.min(props.y, viewH() - r.height - 8),
      });
    }
    const close = (e: Event) => {
      if (e instanceof KeyboardEvent && e.key !== 'Escape') return;
      if (e.type === 'mousedown' && ref.current?.contains(e.target as Node)) return;
      props.onClose();
    };
    window.addEventListener('mousedown', close);
    window.addEventListener('keydown', close);
    window.addEventListener('blur', close);
    return () => {
      window.removeEventListener('mousedown', close);
      window.removeEventListener('keydown', close);
      window.removeEventListener('blur', close);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  return createPortal(
    <div className="ctx" ref={ref} style={{ left: pos.x, top: pos.y }} role="menu">
      {props.items.map((it, i) =>
        it === 'sep' ? (
          <div key={i} className="ctx-sep" />
        ) : (
          <button
            key={i}
            role="menuitem"
            className={'ctx-item' + (it.danger ? ' is-danger' : '')}
            disabled={it.disabled}
            onClick={() => {
              props.onClose();
              it.onClick();
            }}
          >
            <span className="ctx-icon">{it.icon}</span>
            {it.label}
          </button>
        ),
      )}
    </div>,
    document.body,
  );
}
