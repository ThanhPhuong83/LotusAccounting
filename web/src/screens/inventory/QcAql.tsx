import { useEffect, useMemo, useState } from 'react';
import { Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { useDefectReasons } from '../costing/QualityParts';

// ================================================================ Kiểm theo lô lấy mẫu (281, TCVN 7790-1 / ISO 2859-1)

export const AQLS = ['0.010', '0.015', '0.025', '0.040', '0.065', '0.10', '0.15', '0.25', '0.40', '0.65', '1.0', '1.5', '2.5', '4.0', '6.5', '10'];
export const LEVELS = ['S-1', 'S-2', 'S-3', 'S-4', 'I', 'II', 'III'];
export const SEVERITY: Record<string, string> = { normal: 'Kiểm thường', tightened: 'Kiểm ngặt', reduced: 'Kiểm giảm' };

export type AqlFields = { aql: number | null; sample_letter: string | null; severity: string | null; ac: number | null; re: number | null; full_inspection: boolean; defectives: number | null; sample_qty: number | null };

/** Phương án lấy mẫu đã áp cho phiếu và kết quả lô theo số đơn vị không phù hợp trong mẫu. */
export function AqlBlock({ d, defectives, onDefectives, disabled }: { d: AqlFields; defectives: number | null; onDefectives: (v: number | null) => void; disabled: boolean }) {
  if (d.aql == null) return null;
  const result = d.full_inspection || defectives == null || d.ac == null ? null : defectives <= d.ac ? 'accept' : 'reject';
  return (
    <div className="aql-box" data-testid="qc-aql">
      <div><b>Lấy mẫu theo TCVN 7790-1</b> · AQL {String(Number(d.aql))} · {SEVERITY[d.severity ?? 'normal']} · chữ mã {d.sample_letter}</div>
      {d.full_inspection
        ? <div>Cỡ mẫu không nhỏ hơn cỡ lô: <b>kiểm 100%</b>, loại từng đơn vị không phù hợp.</div>
        : <div>Cỡ mẫu <b>{d.sample_qty != null ? Number(d.sample_qty) : ''}</b> · chấp nhận khi không quá <b>{d.ac}</b> đơn vị không phù hợp, loại bỏ lô khi từ <b>{d.re}</b>.</div>}
      {!d.full_inspection && <label className="fld" style={{ maxWidth: 260 }}><span>Số đơn vị không phù hợp trong mẫu</span>
        <input className="inp" inputMode="numeric" value={defectives ?? ''} disabled={disabled} onChange={(e) => onDefectives(e.target.value.trim() === '' ? null : Math.max(0, Math.floor(Number(e.target.value) || 0)))} data-testid="qc-defectives" /></label>}
      {result && <div className={result === 'accept' ? 'aql-ok' : 'aql-bad'} data-testid="qc-aql-result">{result === 'accept' ? 'Lô đạt theo phương án lấy mẫu.' : 'Lô không đạt theo phương án lấy mẫu: xử lý cả lô (trả, kiểm 100%, nhận có điều kiện…).'}</div>}
    </div>
  );
}

// ================================================================ Số khuyết tật trong mẫu (294, biểu đồ c / u — TCVN 9945-2 / ISO 7870-2)

export type DefectCountFields = { nonconformities: number | null; inspected_units: number | null; sample_qty: number | null; count_defects: boolean; defect_unit: string | null;
  defect_counts?: { reason_id: number; code: string; name: string; count: number }[] };
export type DefectCounts = { total: number | null; units: number | null; rows: { reason_id: number | null; count: number | null }[] };

/** Trạng thái nhập từ phiếu đã lưu; số đơn vị kiểm bằng cỡ mẫu thì để trống (theo cỡ mẫu khi đổi cỡ mẫu). */
export function defectCountsOf(x: DefectCountFields): DefectCounts {
  const rows = (x.defect_counts ?? []).map((r) => ({ reason_id: r.reason_id, count: Number(r.count) }));
  const units = x.inspected_units == null || Number(x.inspected_units) === Number(x.sample_qty ?? NaN) ? null : Number(x.inspected_units);
  return { total: x.nonconformities == null ? null : Number(x.nonconformities), units, rows };
}

/** Phần thân gửi kèm lần ghi kết quả; dòng chưa chọn loại và chưa ghi số thì bỏ. */
export function defectCountsBody(v: DefectCounts) {
  const rows = v.rows.filter((r) => r.reason_id != null || r.count != null);
  if (rows.some((r) => r.reason_id == null)) throw new Error('Chọn loại khuyết tật cho từng dòng số khuyết tật.');
  return { nonconformities: rows.length > 0 ? null : v.total, inspected_units: v.total == null && rows.length === 0 ? null : v.units,
    defect_counts: rows.map((r) => ({ reason_id: r.reason_id, count: r.count ?? 0 })) };
}

/** Ghi số khuyết tật tìm thấy trong mẫu (một đơn vị có thể có nhiều khuyết tật) theo loại, cho biểu đồ c / u. */
export function DefectCountBlock({ d, value, onChange, disabled }: { d: DefectCountFields; value: DefectCounts; onChange: (v: DefectCounts) => void; disabled: boolean }) {
  const { reasons } = useDefectReasons();
  if (!d.count_defects && value.total == null && value.rows.length === 0) return null;
  const unit = d.defect_unit || 'đơn vị';
  const sum = value.rows.reduce((s, r) => s + (r.count ?? 0), 0);
  const total = value.rows.length > 0 ? sum : value.total;
  const units = value.units ?? (d.sample_qty != null && Number(d.sample_qty) > 0 ? Number(d.sample_qty) : null);
  const set = (k: number, p: Partial<DefectCounts['rows'][number]>) => onChange({ ...value, rows: value.rows.map((r, i) => (i === k ? { ...r, ...p } : r)) });
  const opts: ComboOption[] = reasons.filter((x) => x.is_active || value.rows.some((r) => r.reason_id === x.id)).map((x) => ({ value: String(x.id), code: x.code, label: x.name }));
  return (
    <div className="aql-box" data-testid="qc-nc">
      <div><b>Số khuyết tật trong mẫu</b> <span className="muted small">— đếm mọi khuyết tật (một {unit} có thể có nhiều), dùng cho biểu đồ kiểm soát c / u.</span></div>
      <div className="form-grid">
        <label className="fld"><span>Tổng số khuyết tật</span>
          <input className="inp" inputMode="numeric" value={total ?? ''} disabled={disabled || value.rows.length > 0} title={value.rows.length > 0 ? 'Cộng từ các dòng theo loại' : undefined}
            onChange={(e) => onChange({ ...value, total: e.target.value.trim() === '' ? null : Math.max(0, Math.floor(Number(e.target.value) || 0)) })} data-testid="qc-nc-total" /></label>
        <label className="fld"><span>Số {unit} kiểm</span><MoneyInput value={value.units} decimals={3} disabled={disabled} placeholder={d.sample_qty != null ? `Theo cỡ mẫu: ${fmtMoney(Number(d.sample_qty), 3)}` : 'Theo cỡ mẫu'}
          onChange={(v) => onChange({ ...value, units: v })} /></label>
        <div className="fld"><span>Khuyết tật / {unit}</span><div data-testid="qc-nc-rate">{total != null && units ? fmtMoney(total / units, 4) : <span className="muted">—</span>}</div></div>
      </div>
      {(value.rows.length > 0 || !disabled) && opts.length > 0 && (
        <table className="lines-table tl-table" style={{ maxWidth: 620 }} data-testid="qc-nc-rows">
          <thead><tr><th>Loại khuyết tật</th><th style={{ width: 130 }}>Số khuyết tật</th><th style={{ width: 36 }} /></tr></thead>
          <tbody>{value.rows.map((r, k) => (
            <tr key={k}><td><Combo value={r.reason_id ? String(r.reason_id) : null} options={opts} dropdownWidth={360} placeholder="Chọn loại" disabled={disabled} onChange={(v) => set(k, { reason_id: v ? Number(v) : null })} /></td>
              <td><input className="inp num" inputMode="numeric" value={r.count ?? ''} disabled={disabled} onChange={(e) => set(k, { count: e.target.value.trim() === '' ? null : Math.max(0, Math.floor(Number(e.target.value) || 0)) })} /></td>
              <td>{!disabled && <button className="icon-btn" title="Bỏ dòng" aria-label="Bỏ dòng" onClick={() => onChange({ ...value, rows: value.rows.filter((_, i) => i !== k) })}><Trash2 size={13} /></button>}</td></tr>))}
          </tbody>
        </table>)}
      {!disabled && (opts.length > 0
        ? <div><button className="btn btn-sm" onClick={() => onChange({ ...value, rows: [...value.rows, { reason_id: null, count: null }] })} data-testid="qc-nc-add"><Plus size={13} /> Thêm loại khuyết tật</button></div>
        : <div className="muted small">Chưa có danh mục lý do hỏng: chỉ ghi tổng. Khai ở Giá thành › Tỷ lệ hỏng, làm lại để ghi theo loại.</div>)}
    </div>
  );
}

type Level = { plan_id: number; plan_code: string; aql: number; inspection_level: string; switching: boolean; item_id: number; item_code: string; item_name: string; partner_id: number | null;
  partner_code: string | null; partner_name: string | null; lots: number; severity: string; switching_score: number; eligible_reduced: boolean; discontinued: boolean; tightened_accepted: number; tightened_rejected: number; recent_normal: boolean[] };

/** Mức độ kiểm từng dòng kiểm (kế hoạch, mặt hàng, nhà cung cấp) và quyết định của người có thẩm quyền. */
export function QcLevels() {
  const [rows, setRows] = useState<Level[] | null>(null);
  const [sel, setSel] = useState<Level | null>(null);
  const [dlg, setDlg] = useState<'reduced' | 'normal' | 'resume' | null>(null);
  const load = () => get<Level[]>('/qc/levels').then(setRows, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  const key = (r: Level) => `${r.plan_id}|${r.item_id}|${r.partner_id ?? 0}`;
  const cols = useMemo<Column<Level>[]>(() => [
    { key: 'plan_code', title: 'Kế hoạch', width: 90 }, { key: 'item_code', title: 'Mặt hàng', width: 90 }, { key: 'item_name', title: 'Tên hàng', width: 160 },
    { key: 'partner_code', title: 'Nhà cung cấp', width: 100, value: (r) => r.partner_code ?? '(sản xuất)' }, { key: 'aql', title: 'AQL', width: 60, value: (r) => String(Number(r.aql)) },
    { key: 'inspection_level', title: 'Mức kiểm', width: 70 }, { key: 'lots', title: 'Số lô', width: 60, type: 'number' },
    { key: 'severity', title: 'Mức độ kiểm', width: 150, value: (r) => (r.discontinued ? 'Ngừng kiểm' : (SEVERITY[r.severity] ?? r.severity) + (r.switching ? '' : ' (không chuyển đổi)')), cellClass: (r) => (r.discontinued || r.severity === 'tightened' ? 'text-err' : undefined) },
    { key: 'switching_score', title: 'Điểm chuyển đổi', width: 100, type: 'number' },
    { key: 'note', title: 'Ghi chú', width: 280, value: (r) => (r.discontinued ? `5 lô không đạt khi kiểm ngặt: chờ cho kiểm lại` : r.severity === 'tightened' ? `Kiểm ngặt: ${r.tightened_accepted}/5 lô liên tiếp đạt để về kiểm thường; ${r.tightened_rejected}/5 lô không đạt thì ngừng`
      : r.eligible_reduced ? 'Đủ điểm chuyển sang kiểm giảm (cần người có thẩm quyền đồng ý)' : r.severity === 'normal' ? `5 lô gần nhất: ${r.recent_normal.map((x) => (x ? 'đạt' : 'không đạt')).join(', ') || 'chưa có'}` : '') },
  ], []);
  const approve = can('qc.approve');
  return (
    <>
      <div className="toolbar">
        <button className="btn" disabled={!approve || !sel?.eligible_reduced} onClick={() => setDlg('reduced')} data-testid="qc-lv-reduced">Cho kiểm giảm</button>
        <button className="btn" disabled={!approve || !sel || sel.discontinued || sel.severity === 'normal'} onClick={() => setDlg('normal')}>Về kiểm thường</button>
        <button className="btn" disabled={!approve || !sel?.discontinued} onClick={() => setDlg('resume')} data-testid="qc-lv-resume">Cho kiểm lại</button>
        <span className="grow" /><button className="icon-btn" onClick={() => void load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">Quy tắc chuyển đổi TCVN 7790-1 (ISO 2859-1) mục 9: 2 trong 5 lô liên tiếp không đạt khi kiểm thường → kiểm ngặt; 5 lô liên tiếp đạt khi kiểm ngặt → kiểm thường; điểm chuyển đổi từ 30, sản xuất ổn định và người có thẩm quyền đồng ý → kiểm giảm; một lô không đạt khi kiểm giảm → kiểm thường; cộng dồn 5 lô không đạt khi kiểm ngặt → ngừng kiểm. Chỉ tính lô kiểm lần đầu.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={key} loading={!rows} selectedKey={sel ? key(sel) : null} onSelect={(r) => setSel(r ?? null)} storageKey="qc-levels" exportName="Muc do kiem" emptyText="Chưa có dòng kiểm theo lô lấy mẫu" />
      {dlg && sel && <DecisionDialog kind={dlg} row={sel} onClose={() => setDlg(null)} onDone={() => { setDlg(null); setSel(null); void load(); }} />}
    </>
  );
}

function DecisionDialog({ kind, row, onClose, onDone }: { kind: 'reduced' | 'normal' | 'resume'; row: Level; onClose: () => void; onDone: () => void }) {
  const [reason, setReason] = useState('');
  const [err, setErr] = useState('');
  const title = { reduced: 'Cho kiểm giảm', normal: 'Về kiểm thường', resume: 'Cho kiểm lại (bắt đầu bằng kiểm ngặt)' }[kind];
  async function save() {
    try { await post('/qc/levels/decision', { plan_id: row.plan_id, item_id: row.item_id, partner_id: row.partner_id, kind, reason }); toast('Đã ghi quyết định.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`${title}: ${row.item_code}${row.partner_code ? ` · ${row.partner_code}` : ''}`} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="qc-lv-save">Ghi quyết định</button></>}>
      <label className="fld"><span>Căn cứ<i className="req">*</i></span><input className="inp" value={reason} maxLength={500} placeholder={kind === 'resume' ? 'Nhà cung cấp đã khắc phục…' : 'Sản xuất ổn định…'} onChange={(e) => setReason(e.target.value)} data-testid="qc-lv-reason" /></label>
    </Dialog>
  );
}
