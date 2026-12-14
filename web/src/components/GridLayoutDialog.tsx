import { useState } from 'react';
import { ArrowDown, ArrowUp, RotateCcw, Save } from 'lucide-react';
import { Dialog, confirmDialog, toast } from './ui';
import { del, errorText, put } from '../lib/api';
import { fmtDateTime } from '../lib/format';
import { refreshGridLayouts, type GridLayout } from '../lib/gridLayouts';

type Col = { key: string; title: string; width?: number };
type Row = { key: string; title: string; custom: string; show: boolean; width: string };

/** Quản trị cấu hình cột của một bảng cho cả đơn vị (209): hiện / ẩn, thứ tự, tên cột riêng, độ rộng mặc định, số cột khoá. */
export function GridLayoutDialog(props: { gridKey: string; columns: Col[]; layout: GridLayout | undefined; onClose: () => void }) {
  const l = props.layout;
  const init = (): Row[] => {
    const pos = new Map((l?.col_order ?? []).map((k, i) => [k, i]));
    return props.columns
      .map((c, i) => ({ c, i }))
      .sort((a, b) => (pos.get(a.c.key) ?? 1000 + a.i) - (pos.get(b.c.key) ?? 1000 + b.i))
      .map(({ c }) => ({ key: c.key, title: c.title, custom: l?.titles[c.key] ?? '', show: !(l?.hidden ?? []).includes(c.key),
        width: l?.widths[c.key] ? String(l.widths[c.key]) : '' }));
  };
  const [rows, setRows] = useState<Row[]>(init);
  const [frozen, setFrozen] = useState(l?.frozen != null ? String(l.frozen) : '');
  const set = (i: number, p: Partial<Row>) => setRows(rows.map((r, j) => (j === i ? { ...r, ...p } : r)));
  const move = (i: number, d: -1 | 1) => {
    const j = i + d;
    if (j < 0 || j >= rows.length) return;
    const n = [...rows];
    [n[i], n[j]] = [n[j], n[i]];
    setRows(n);
  };
  const save = async () => {
    const widths: Record<string, number> = {};
    for (const r of rows) if (r.width.trim()) widths[r.key] = Number(r.width);
    const titles: Record<string, string> = {};
    for (const r of rows) if (r.custom.trim() && r.custom.trim() !== r.title) titles[r.key] = r.custom.trim();
    try {
      await put(`/grid-layouts/${encodeURIComponent(props.gridKey)}`, {
        hidden: rows.filter((r) => !r.show).map((r) => r.key), col_order: rows.map((r) => r.key), titles, widths,
        frozen: frozen.trim() ? Number(frozen) : null, columns: props.columns.map((c) => c.key),
      });
      await refreshGridLayouts();
      toast('Đã lưu cấu hình cột cho đơn vị.');
      props.onClose();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const reset = async () => {
    if (!(await confirmDialog('Bỏ cấu hình cột của bảng này — mọi người dùng thấy lại cột mặc định?'))) return;
    try { await del(`/grid-layouts/${encodeURIComponent(props.gridKey)}`); await refreshGridLayouts(); toast('Đã trả cột mặc định.'); props.onClose(); }
    catch (e) { toast(errorText(e), 'error'); }
  };
  return (
    <Dialog title="Cấu hình cột cho đơn vị" onClose={props.onClose} width={760} footer={<>
      {l && <button className="btn" onClick={() => void reset()} data-testid="gl-reset"><RotateCcw size={14} /> Trả mặc định</button>}
      <span style={{ flex: 1 }} />
      <button className="btn" onClick={props.onClose}>Huỷ</button>
      <button className="btn btn-primary" onClick={() => void save()} data-testid="gl-save"><Save size={14} /> Lưu</button>
    </>}>
      <div className="muted small" style={{ marginBottom: 8 }}>
        Áp cho mọi người dùng của đơn vị ở bảng này. Độ rộng / khoá cột người dùng tự kéo trên máy của họ vẫn được giữ.
        {l && <> Sửa lần cuối {fmtDateTime(l.updated_at)}{l.updated_by ? ` — ${l.updated_by}` : ''}.</>}
      </div>
      <table className="grid-table" data-testid="gl-table">
        <thead><tr><th style={{ width: 50 }}>Hiện</th><th>Cột</th><th>Tên hiển thị riêng</th><th style={{ width: 90 }}>Độ rộng</th><th style={{ width: 70 }} /></tr></thead>
        <tbody>
          {rows.map((r, i) => (
            <tr key={r.key}>
              <td className="c"><input type="checkbox" aria-label={`Hiện ${r.title}`} checked={r.show} onChange={(e) => set(i, { show: e.target.checked })} /></td>
              <td>{r.title}</td>
              <td><input className="inp" style={{ width: '100%' }} aria-label={`Tên ${r.title}`} maxLength={100} placeholder={r.title} value={r.custom}
                onChange={(e) => set(i, { custom: e.target.value })} /></td>
              <td><input className="inp" style={{ width: 70 }} aria-label={`Độ rộng ${r.title}`} placeholder="mặc định" value={r.width}
                onChange={(e) => set(i, { width: e.target.value.replace(/\D/g, '') })} /></td>
              <td style={{ whiteSpace: 'nowrap' }}>
                <button className="icon-btn" disabled={i === 0} onClick={() => move(i, -1)} aria-label={`Lên ${r.title}`}><ArrowUp size={14} /></button>
                <button className="icon-btn" disabled={i === rows.length - 1} onClick={() => move(i, 1)} aria-label={`Xuống ${r.title}`}><ArrowDown size={14} /></button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <div style={{ marginTop: 8 }}>
        Khoá <input className="inp" style={{ width: 50 }} aria-label="Số cột khoá" placeholder="0" value={frozen} onChange={(e) => setFrozen(e.target.value.replace(/\D/g, ''))} /> cột đầu
        <span className="muted small"> (để trống = theo người dùng)</span>
      </div>
    </Dialog>
  );
}
