import { useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Làm thêm giờ ngoài ca (292)

type Row = { id: number; work_center_id: number; work_center_code: string; work_center_name: string; day: string; start: string; end: string; break_minutes: number; hours: number;
  units: number | null; center_units: number; machine_hours: number; overnight: boolean; note: string | null; created_by: string | null; created_at: string };
type Data = { from: string; to: string; year_limit: number; warnings: string[]; rows: Row[]; totals: { work_center_id: number; code: string; hours: number }[] };
type Center = { id: number; code: string; name: string; is_active: boolean; units?: number };

const WEEK = ['T2', 'T3', 'T4', 'T5', 'T6', 'T7', 'CN'];
const DOW = ['CN', 'T2', 'T3', 'T4', 'T5', 'T6', 'T7'];
const hrs = (v: number) => fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : 2);
const monthStart = () => `${isoToday().slice(0, 7)}-01`;
const monthEnd = (s: string) => { const d = new Date(`${s.slice(0, 7)}-01T00:00:00`); d.setMonth(d.getMonth() + 1); d.setDate(0); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };

/**
 * Làm thêm giờ ngoài ca: khung giờ làm thêm của trung tâm theo ngày (cả ngày nghỉ). Cộng vào năng lực ngày, bảng giờ, ca xếp việc vào được, OEE tính là thời gian
 * có kế hoạch. Cảnh báo giới hạn làm thêm theo luật lao động (ngày, tháng, năm) — kiểm theo trung tâm.
 */
export function OvertimeTab() {
  const [from, setFrom] = useState<string | null>(monthStart());
  const [to, setTo] = useState<string | null>(monthEnd(monthStart()));
  const [center, setCenter] = useState<number | null>(null);
  const [centers, setCenters] = useState<Center[]>([]);
  const [d, setD] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [edit, setEdit] = useState<Row | 'new' | null>(null);
  const canEdit = can('voucher.edit');
  useEffect(() => { get<Center[]>('/work-centers').then(setCenters, () => undefined); }, []);
  function load() {
    setLoading(true);
    get<Data>('/production-ops/overtime', { from: from ?? '', to: to ?? '', ...(center ? { workCenterId: String(center) } : {}) })
      .then(setD, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  useEffect(load, [from, to, center]); // eslint-disable-line react-hooks/exhaustive-deps
  const centerOpts: ComboOption[] = useMemo(() => centers.map((c) => ({ value: String(c.id), code: c.code, label: c.name })), [centers]);
  async function remove(r: Row) {
    if (!(await confirmDialog(`Bỏ làm thêm giờ ${r.work_center_code} ngày ${fmtDate(r.day)} ${r.start}–${r.end}?`, { title: 'Bỏ làm thêm giờ', okText: 'Bỏ', danger: true }))) return;
    try { await del(`/production-ops/overtime/${r.id}`); toast('Đã bỏ lần làm thêm. Giờ, ca đã xếp lại.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const columns: Column<Row>[] = [
    { key: 'day', title: 'Ngày', width: 110, type: 'date', render: (r) => <>{DOW[new Date(`${r.day.slice(0, 10)}T00:00:00`).getDay()]} {fmtDate(r.day)}</> },
    { key: 'work_center_code', title: 'Trung tâm', width: 100 },
    { key: 'work_center_name', title: 'Tên trung tâm', width: 180 },
    { key: 'start', title: 'Từ', width: 70 },
    { key: 'end', title: 'Đến', width: 110, render: (r) => <>{r.end}{r.overnight && <span className="muted small"> (hôm sau)</span>}</> },
    { key: 'break_minutes', title: 'Nghỉ (phút)', width: 90, type: 'number', align: 'right' },
    { key: 'hours', title: 'Giờ làm thêm', width: 100, type: 'number', align: 'right', total: true, decimals: 2 },
    { key: 'units', title: 'Số máy', width: 90, align: 'right', value: (r) => r.units ?? r.center_units,
      render: (r) => r.units == null ? <span className="muted" title="Mọi máy của trung tâm">{r.center_units} (mọi máy)</span> : <>{r.units} / {r.center_units}</> },
    { key: 'machine_hours', title: 'Giờ máy', width: 90, type: 'number', align: 'right', total: true, decimals: 2 },
    { key: 'note', title: 'Ghi chú', width: 220 },
    { key: 'created_by', title: 'Người lập', width: 140, render: (r) => <span title={fmtDateTime(r.created_at)}>{r.created_by ?? ''}</span> },
    { key: 'act', title: '', width: 80, value: () => '', render: (r) => canEdit ? <span style={{ display: 'inline-flex', gap: 4 }}>
      <button className="btn btn-sm" title="Sửa" data-testid={`ot-edit-${r.id}`} onClick={(e) => { e.stopPropagation(); setEdit(r); }}><Pencil size={12} /></button>
      <button className="btn btn-sm" title="Bỏ" data-testid={`ot-del-${r.id}`} onClick={(e) => { e.stopPropagation(); void remove(r); }}><Trash2 size={12} /></button></span> : null },
  ];
  return (
    <div className="split">
      <div className="toolbar">
        <span>Từ</span><DateInput value={from} onChange={setFrom} />
        <span>đến</span><DateInput value={to} onChange={setTo} />
        <div style={{ width: 220 }} data-testid="ot-center"><Combo value={center ? String(center) : null} options={centerOpts} placeholder="Mọi trung tâm" onChange={(v) => setCenter(v ? Number(v) : null)} /></div>
        <button className="btn" onClick={load} title="Tải lại"><RefreshCw size={14} /></button>
        <span className="grow" />
        {canEdit && <button className="btn btn-primary" data-testid="ot-add" onClick={() => setEdit('new')}><Plus size={14} /> Thêm làm thêm giờ</button>}
      </div>
      <div className="pad small muted" style={{ paddingBottom: 0 }}>
        Khung làm thêm ngoài các ca đã khai (cả ngày nghỉ) cộng vào năng lực của trung tâm: bảng giờ, ca xếp việc vào ngay; bảng lịch dùng ở lần Xếp lịch sau; OEE tính là thời gian
        có kế hoạch. Giới hạn theo người lao động (Điều 107 Bộ luật Lao động, Điều 60, 61 Nghị định 145/2020): ngày thường không quá 50% giờ làm việc bình thường, ngày nghỉ không quá 12 giờ,
        tháng không quá 40 giờ, năm không quá {d?.year_limit ?? 200} giờ — phần mềm kiểm theo trung tâm (coi như cùng tổ làm) và chỉ cảnh báo.
        Số máy làm thêm để trống là mọi máy của trung tâm; nhập số thì năng lực ngày chỉ cộng giờ máy của chừng đó máy và bảng giờ, ca chỉ xếp việc vào các hàng máy đầu tiên
        (Máy 1…N) trong khung làm thêm. Vượt giới hạn trong 31 ngày tới được nhắc ở Việc cần làm.
      </div>
      {d && d.warnings.length > 0 && <div className="pad" style={{ paddingBottom: 0 }}>
        <div className="notice" style={{ flexDirection: 'column', alignItems: 'flex-start', gap: 2 }} data-testid="ot-warn">{d.warnings.map((w, i) => <div key={i}>{w}</div>)}</div>
      </div>}
      {d && d.totals.length > 0 && <div className="pad small" style={{ paddingBottom: 0 }} data-testid="ot-totals">
        Tổng trong khoảng xem: {d.totals.map((t) => `${t.code} ${hrs(t.hours)} giờ`).join(' · ')}
      </div>}
      <DataGrid rows={d?.rows ?? []} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={canEdit ? (r) => setEdit(r) : undefined} emptyText="Chưa có lần làm thêm giờ nào trong khoảng ngày này." />
      {edit && <OvertimeDialog row={edit === 'new' ? null : edit} centers={centers.filter((c) => c.is_active || (edit !== 'new' && c.id === edit.work_center_id))}
        onClose={() => setEdit(null)} onDone={(warnings) => { setEdit(null); load(); if (warnings.length) toast(`Lưu xong, có ${warnings.length} cảnh báo giới hạn làm thêm: ${warnings[0]}`, 'warn'); }} />}
    </div>
  );
}

function OvertimeDialog({ row, centers, onClose, onDone }: { row: Row | null; centers: Center[]; onClose: () => void; onDone: (warnings: string[]) => void }) {
  const [ids, setIds] = useState<number[]>(row ? [row.work_center_id] : []);
  const [from, setFrom] = useState<string | null>(row ? row.day.slice(0, 10) : isoToday());
  const [to, setTo] = useState<string | null>(row ? row.day.slice(0, 10) : isoToday());
  const [week, setWeek] = useState('1111111');
  const [start, setStart] = useState(row?.start ?? '17:00');
  const [end, setEnd] = useState(row?.end ?? '19:00');
  const [brk, setBrk] = useState(row?.break_minutes ?? 0);
  const [note, setNote] = useState(row?.note ?? '');
  const [units, setUnits] = useState<string>(row?.units != null ? String(row.units) : '');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const maxUnits = Math.min(...(row ? [row.center_units] : centers.filter((c) => ids.includes(c.id)).map((c) => c.units ?? 1)), 999);
  async function save() {
    setBusy(true); setErr('');
    const u = units.trim() === '' ? null : Number(units);
    try {
      const r: { created?: number; warnings: string[] } = row
        ? await put<{ warnings: string[] }>(`/production-ops/overtime/${row.id}`, { day: from, start, end, break_minutes: brk, note: note || null, units: u })
        : await post<{ created: number; warnings: string[] }>('/production-ops/overtime', { work_center_ids: ids, from, to, start, end, break_minutes: brk, note: note || null, weekdays: week, units: u });
      toast(row ? 'Đã lưu. Giờ, ca đã xếp lại.' : `Đã thêm ${r.created ?? 0} lần làm thêm. Giờ, ca đã xếp lại.`);
      onDone(r.warnings ?? []);
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={row ? `Sửa làm thêm giờ — ${row.work_center_code}` : 'Thêm làm thêm giờ'} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow" data-testid="ot-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || ids.length === 0} onClick={() => void save()} data-testid="ot-save">Lưu</button></>}>
      {!row && <div className="fld"><span>Trung tâm làm thêm</span>
        <div data-testid="ot-centers">{centers.map((c) => <label key={c.id} className="fld-check" style={{ display: 'inline-flex', marginRight: 12 }}><input type="checkbox" checked={ids.includes(c.id)}
          onChange={() => setIds(ids.includes(c.id) ? ids.filter((x) => x !== c.id) : [...ids, c.id])} /> {c.code}</label>)}</div></div>}
      <div className="form-grid" style={{ marginTop: 8 }}>
        <label className="fld"><span>{row ? 'Ngày' : 'Từ ngày'}</span><DateInput value={from} onChange={(v) => { setFrom(v); if (!row && v && (!to || to < v)) setTo(v); }} /></label>
        {!row && <label className="fld"><span>Đến ngày</span><DateInput value={to} onChange={setTo} /></label>}
        {!row && <div className="fld"><span>Các thứ</span><div data-testid="ot-week">{WEEK.map((w, i) => <label key={w} className="fld-check" style={{ display: 'inline-flex', marginRight: 6, gap: 3 }}><input type="checkbox" checked={week[i] === '1'}
          onChange={() => setWeek(week.slice(0, i) + (week[i] === '1' ? '0' : '1') + week.slice(i + 1))} /> {w}</label>)}</div></div>}
      </div>
      <div className="form-grid" style={{ marginTop: 8 }}>
        <label className="fld"><span>Từ giờ</span><input className="inp" type="time" value={start} onChange={(e) => setStart(e.target.value)} data-testid="ot-start" /></label>
        <label className="fld"><span>Đến giờ (nhỏ hơn: sang hôm sau)</span><input className="inp" type="time" value={end} onChange={(e) => setEnd(e.target.value)} data-testid="ot-end" /></label>
        <label className="fld"><span>Nghỉ (phút)</span><input className="inp" type="number" min={0} value={brk} onChange={(e) => setBrk(Math.max(0, Number(e.target.value) || 0))} data-testid="ot-break" /></label>
        <label className="fld"><span>Số máy làm thêm (trống = mọi máy)</span><input className="inp" type="number" min={1} max={maxUnits < 999 ? maxUnits : undefined} value={units}
          placeholder={maxUnits < 999 ? `mọi máy (${maxUnits})` : 'mọi máy'} onChange={(e) => setUnits(e.target.value.replace(/[^0-9]/g, ''))} data-testid="ot-units" /></label>
      </div>
      <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú (lý do, tổ làm thêm…)</span><input className="inp" value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} data-testid="ot-note" /></label>
      <p className="muted small" style={{ marginTop: 8 }}>Khung làm thêm không được trùng ca của trung tâm hay lần làm thêm khác. Đồng ý của người lao động, phân người và tiền lương làm thêm (ít nhất 150% ngày thường,
        200% ngày nghỉ hằng tuần, 300% ngày lễ, tết) theo dõi ở quản lý nhân sự.</p>
    </Dialog>
  );
}
