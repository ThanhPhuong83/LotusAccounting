import { useEffect, useMemo, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { can } from '../../lib/session';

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
