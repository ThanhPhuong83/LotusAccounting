import { useEffect, useMemo, useState } from 'react';
import { Ban, CheckCircle2, Coins, Hammer, Paperclip, Pencil, Plus, Printer, RefreshCw, RotateCcw, ShieldCheck, Trash2 } from 'lucide-react';
import { AttachmentPanel } from '../../components/Attachments';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Dialog, Empty, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { ReworkOrderDialog, useDefectReasons } from '../costing/QualityParts';
import { openVoucher } from '../cash/CashScreens';
import { CompensationLines, compBody, emptyComp, type CompLine } from './QcCompensation';
import '../../styles/plan.css';

// ================================================================ Phiếu không phù hợp (272)

type Stage = 'new' | 'acting' | 'verifying' | 'ready' | 'closed' | 'cancelled';
type Ncr = {
  id: number; ncr_no: string; ncr_date: string; source: string; title: string; description: string | null; severity: string; item_id: number | null; item_code: string | null; item_name: string | null; unit: string | null; quantity: number | null;
  lot_no: string | null; partner_id: number | null; partner_code: string | null; partner_name: string | null; production_order_id: number | null; production_order_code: string | null; operation_id: number | null; seq: number | null; operation_name: string | null;
  reason_id: number | null; reason_name: string | null; qc_check_id: number | null; check_no: string | null; qc_inspection_id: number | null; insp_no: string | null; crm_case_id: number | null; case_code: string | null; case_subject: string | null;
  rework_order_id: number | null; rework_order_code: string | null; treatment: string | null; treatment_note: string | null; root_cause: string | null; no_action_reason: string | null; owner_id: number | null; owner_name: string | null;
  status: 'open' | 'closed' | 'cancelled'; closed_date: string | null; created_by_name: string | null; action_count: number; done_count: number; next_due: string | null; attachments: number; stage: Stage; close_problem?: string | null;
  compensation_voucher_id: number | null; compensation_voucher_no: string | null; compensation_date: string | null; compensation_amount: number | null;
};
type Action = { id: number; kind: string; description: string; assignee: string; due_date: string; done_date: string | null; result: string | null };
type Detail = { ncr: Ncr; actions: Action[]; verifications: { id: number; check_date: string; effective: boolean; note: string; checked_by_name: string | null }[] };
type Prefill = Partial<Pick<Ncr, 'source' | 'title' | 'description' | 'item_id' | 'quantity' | 'lot_no' | 'partner_id' | 'production_order_id' | 'operation_id' | 'reason_id' | 'qc_check_id' | 'qc_inspection_id' | 'crm_case_id' | 'treatment'>>;

const SOURCE: Record<string, string> = { operation: 'Tại công đoạn', receipt: 'Khi nhập kho', delivery: 'Trước khi giao', customer: 'Khách khiếu nại', other: 'Nguồn khác' };
const SEVERITY: Record<string, string> = { minor: 'Nhẹ', major: 'Nặng', critical: 'Nghiêm trọng' };
const TREAT: Record<string, string> = { rework: 'Làm lại', scrap: 'Loại bỏ', concession: 'Chấp nhận có điều kiện', return: 'Trả nhà cung cấp', other: 'Cách khác' };
const ACTION: Record<string, string> = { contain: 'Xử lý ngay', correct: 'Khắc phục nguyên nhân', prevent: 'Phòng ngừa' };
const STAGE: Record<Stage, [string, string]> = { new: ['Mới ghi', 'badge-warn'], acting: ['Đang khắc phục', 'badge-warn'], verifying: ['Chờ kiểm lại', 'badge-warn'], ready: ['Chờ đóng', 'badge-warn'], closed: ['Đã đóng', 'badge-ok'], cancelled: ['Đã huỷ', ''] };
const q = (v: number | null | undefined) => (Number(v) ? fmtMoney(Number(v), 3) : '');
const late = (d: string | null) => !!d && d.slice(0, 10) < isoToday();

export function NcrScreen() {
  const [drill] = useState(() => takeDrill<{ open?: number; prefill?: { checkId?: number; inspectionId?: number; caseId?: number; reportId?: number; sampleId?: number } }>('inventory/ncr'));
  const [status, setStatus] = useState<'open' | ''>(drill?.open ? '' : 'open');
  const [rows, setRows] = useState<Ncr[]>([]);
  const [sel, setSel] = useState<number | null>(drill?.open ?? null);
  const [d, setD] = useState<Detail | null>(null);
  const [editing, setEditing] = useState<{ row: Ncr | null; prefill: Prefill } | null>(null);
  const [act, setAct] = useState<Action | 'new' | null>(null);
  const [dlg, setDlg] = useState<'verify' | 'rework' | 'files' | 'comp' | null>(null);
  const canEdit = can('qc.edit');
  const canApprove = can('qc.approve');
  const load = () => get<Ncr[]>('/qc/ncrs', { status: status || undefined }).then(setRows, (e) => toast(errorText(e), 'error'));
  const loadDetail = (id: number) => get<Detail>(`/qc/ncrs/${id}`).then(setD, () => setD(null));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [status]);
  useEffect(() => { if (sel) void loadDetail(sel); else setD(null); }, [sel]);
  useEffect(() => { if (drill?.prefill) get<Prefill | null>('/qc/ncrs/prefill', drill.prefill).then((p) => setEditing({ row: null, prefill: p ?? {} }), (e) => toast(errorText(e), 'error')); }, [drill]);
  const refresh = async () => { await load(); if (sel) await loadDetail(sel); };
  const run = async (fn: () => Promise<unknown>, ok: string) => { try { await fn(); toast(ok); await refresh(); } catch (e) { toast(errorText(e), 'error'); } };
  const cols = useMemo<Column<Ncr>[]>(() => [
    { key: 'ncr_no', title: 'Số phiếu', width: 120 }, { key: 'ncr_date', title: 'Ngày', type: 'date', width: 88 }, { key: 'title', title: 'Nội dung lỗi', width: 260 }, { key: 'severity', title: 'Mức độ', width: 100, value: (r) => SEVERITY[r.severity] },
    { key: 'source', title: 'Phát hiện', width: 120, value: (r) => SOURCE[r.source] }, { key: 'item_code', title: 'Mã hàng', width: 100 }, { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 84 }, { key: 'reason_name', title: 'Loại lỗi', width: 130 },
    { key: 'production_order_code', title: 'Lệnh sản xuất', width: 110 }, { key: 'partner_name', title: 'Đối tượng', width: 160 }, { key: 'case_code', title: 'Khiếu nại', width: 100 }, { key: 'treatment', title: 'Xử lý hàng', width: 150, value: (r) => (r.treatment ? TREAT[r.treatment] : '') },
    { key: 'owner_name', title: 'Phụ trách', width: 130 }, { key: 'done_count', title: 'Việc xong', width: 80, value: (r) => (r.action_count ? `${r.done_count}/${r.action_count}` : '') },
    { key: 'next_due', title: 'Hạn gần nhất', type: 'date', width: 96, cellClass: (r) => (r.status === 'open' && late(r.next_due) ? 'text-err' : undefined) },
    { key: 'stage', title: 'Tình trạng', width: 130, render: (r) => <span className={`badge ${r.status === 'open' && late(r.next_due) ? 'badge-err' : STAGE[r.stage][1]}`}>{STAGE[r.stage][0]}</span> },
  ], []);
  const n = d?.ncr;
  const open = n?.status === 'open';
  async function remove() { if (n && await confirmDialog(`Xoá phiếu ${n.ncr_no}?`, { danger: true })) await run(async () => { await del(`/qc/ncrs/${n.id}`); setSel(null); }, 'Đã xoá.'); }
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing({ row: null, prefill: {} })} data-testid="nc-new"><Plus size={14} /> Thêm phiếu</button>
        <button className="btn" disabled={!canEdit || !open} onClick={() => n && setEditing({ row: n, prefill: {} })} data-testid="nc-edit"><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !open || !!d?.actions.length} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <span className="toolbar-sep" />
        {moduleOn('production') && <button className="btn" disabled={!can('voucher.edit') || !open || !n?.item_id || !!n.rework_order_id} onClick={() => setDlg('rework')} data-testid="nc-rework"><Hammer size={14} /> Lập lệnh làm lại</button>}
        <button className="btn" disabled={!canApprove || !open || !n?.production_order_id || n.treatment !== 'scrap' || !!n.compensation_voucher_id} title="Sản phẩm hỏng không sửa chữa được có người bồi thường: Nợ 1388 / 334, Có 154 theo lệnh"
          onClick={() => setDlg('comp')} data-testid="nc-comp"><Coins size={14} /> Ghi bồi thường</button>
        <button className="btn" disabled={!n} onClick={() => setDlg('files')}><Paperclip size={14} /> Ảnh, tệp ({n?.attachments ?? 0})</button>
        <button className="btn" disabled={!n} onClick={() => n && void openPdf(`/qc/ncrs/${n.id}/print.pdf`, `${n.ncr_no}.pdf`).catch((e) => toast(errorText(e), 'error'))}><Printer size={14} /> In</button>
        <span className="toolbar-sep" />
        {n && !open ? <button className="btn" disabled={!canApprove} onClick={() => void run(() => post(`/qc/ncrs/${n.id}/reopen`, {}), 'Đã mở lại phiếu.')}><RotateCcw size={14} /> Mở lại</button> : <>
          <button className="btn" disabled={!canApprove || !open} title={n?.close_problem ?? ''} onClick={() => n && void run(() => post(`/qc/ncrs/${n.id}/close`, { date: isoToday() }), 'Đã đóng phiếu.')} data-testid="nc-close"><CheckCircle2 size={14} /> Đóng phiếu</button>
          <button className="btn" disabled={!canApprove || !open} onClick={() => n && void confirmDialog(`Huỷ phiếu ${n.ncr_no}?`).then((ok) => { if (ok) void run(() => post(`/qc/ncrs/${n.id}/cancel`, {}), 'Đã huỷ phiếu.'); })}><Ban size={14} /> Huỷ phiếu</button></>}
        <span className="grow" />
        <div className="seg"><button className={status === 'open' ? 'on' : ''} onClick={() => setStatus('open')}>Đang mở</button><button className={status === '' ? 'on' : ''} onClick={() => setStatus('')}>Tất cả</button></div>
        <button className="icon-btn" onClick={() => void refresh()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top"><DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel} onSelect={(r) => setSel(r?.id ?? null)} storageKey="inventory/ncr" exportName="Phieu khong phu hop" emptyText="Không có phiếu" /></div>
      <div className="split-bottom tl-detail" data-testid="nc-detail">
        {!d || !n ? <Empty text="Chọn một phiếu để xem nguyên nhân, việc khắc phục." /> : <>
          <div className="form-grid">
            <div className="fld span3"><span>{n.ncr_no}, {SOURCE[n.source]?.toLowerCase()}</span><div><b>{n.title}</b>{n.description && <div className="small">{n.description}</div>}</div></div>
            <div className="fld"><span>Hàng</span><div>{n.item_code ? `${n.item_code} ${n.item_name}` : '—'}{n.quantity ? `, ${q(n.quantity)} ${n.unit}` : ''}{n.lot_no ? `, lô ${n.lot_no}` : ''}</div></div>
            <div className="fld"><span>Liên quan</span><div>{[n.production_order_code && <button key="po" className="link-btn" onClick={() => drillTo('costing/production-orders', { open: n.production_order_id })}>{n.production_order_code}</button>,
              n.operation_name && <span key="op"> công đoạn {n.seq} {n.operation_name}</span>, n.check_no && <span key="ck"> phiếu kiểm {n.check_no}</span>, n.insp_no && <span key="in"> phiếu kiểm nhập {n.insp_no}</span>, n.case_code && <span key="cs"> khiếu nại {n.case_code}</span>]}
              {!n.production_order_code && !n.check_no && !n.insp_no && !n.case_code && '—'}</div></div>
            <div className="fld"><span>Xử lý hàng lỗi</span><div>{n.treatment ? TREAT[n.treatment] : <span className="text-err">Chưa chọn</span>}{n.treatment_note ? `. ${n.treatment_note}` : ''}{n.rework_order_code && <> · lệnh <button className="link-btn" onClick={() => drillTo('costing/production-orders', { open: n.rework_order_id })}>{n.rework_order_code}</button></>}</div></div>
            {n.compensation_voucher_id && <div className="fld span3"><span>Bồi thường</span><div data-testid="nc-comp-info">
              <button className="link-btn" onClick={() => openVoucher('PK', n.compensation_voucher_id)}>PK {n.compensation_voucher_no}</button> ngày {fmtDate(n.compensation_date)}, {fmtMoney(n.compensation_amount ?? 0)} — Có 154 theo lệnh, giảm giá thành như thu hồi
              {canApprove && open && <button className="btn btn-sm" style={{ marginLeft: 8 }} data-testid="nc-comp-del"
                onClick={() => void confirmDialog(`Xoá bút toán bồi thường PK ${n.compensation_voucher_no}?`, { danger: true }).then((ok) => { if (ok) void run(() => del(`/qc/ncrs/${n.id}/compensation`), 'Đã xoá bút toán bồi thường.'); })}><Trash2 size={13} /> Xoá</button>}</div></div>}
            <div className="fld span3"><span>Nguyên nhân</span><div>{n.root_cause ?? <span className="text-err">Chưa ghi</span>}</div></div>
          </div>
          <div className="row-inline" style={{ margin: '8px 0 4px' }}><b>Việc khắc phục</b>
            <button className="btn btn-sm" disabled={!canEdit || !open} onClick={() => setAct('new')} data-testid="nc-add-action"><Plus size={13} /> Thêm việc</button>
            <button className="btn btn-sm" disabled={!canApprove || n.stage !== 'verifying'} onClick={() => setDlg('verify')} data-testid="nc-verify"><ShieldCheck size={13} /> Kiểm lại hiệu lực</button>
            {open && n.close_problem && <span className="muted small" data-testid="nc-problem">Chưa đóng được: {n.close_problem}</span>}</div>
          <table className="mini-table" data-testid="nc-actions">
            <thead><tr><th>Loại</th><th>Nội dung</th><th>Người làm</th><th>Hạn</th><th>Xong</th><th>Kết quả</th><th style={{ width: 70 }} /></tr></thead>
            <tbody>{d.actions.map((a) => <tr key={a.id}><td>{ACTION[a.kind]}</td><td>{a.description}</td><td>{a.assignee}</td><td className={!a.done_date && late(a.due_date) ? 'text-err' : ''}>{fmtDate(a.due_date)}</td><td>{a.done_date ? fmtDate(a.done_date) : ''}</td><td>{a.result}</td>
              <td className="nowrap">{canEdit && open && <button className="icon-btn" title="Sửa, ghi kết quả" aria-label="Sửa, ghi kết quả" onClick={() => setAct(a)}><Pencil size={13} /></button>}
                {canEdit && open && !a.done_date && <button className="icon-btn" title="Bỏ việc" aria-label="Bỏ việc" onClick={() => void run(() => del(`/qc/ncrs/${n.id}/actions/${a.id}`), 'Đã bỏ việc.')}><Trash2 size={13} /></button>}</td></tr>)}
              {d.actions.length === 0 && <tr><td colSpan={7} className="muted">{n.no_action_reason ? `Không cần khắc phục: ${n.no_action_reason}` : 'Chưa có việc. Thêm việc, hoặc bấm Sửa để ghi lý do không cần khắc phục.'}</td></tr>}</tbody>
          </table>
          {d.verifications.map((v) => <div key={v.id} className="small" style={{ marginTop: 4 }}><span className={`badge ${v.effective ? 'badge-ok' : 'badge-err'}`}>{v.effective ? 'Có hiệu lực' : 'Chưa hiệu lực'}</span> {fmtDate(v.check_date)}, {v.checked_by_name}: {v.note}</div>)}
        </>}
      </div>
      {editing && <EditDialog row={editing.row} prefill={editing.prefill} onClose={() => setEditing(null)} onDone={(id) => { setEditing(null); void load(); if (sel === id) void loadDetail(id); else setSel(id); }} />}
      {act && n && <ActionDialog ncrId={n.id} row={act === 'new' ? null : act} onClose={() => setAct(null)} onDone={() => { setAct(null); void refresh(); }} />}
      {dlg === 'verify' && n && <VerifyDialog ncrId={n.id} onClose={() => setDlg(null)} onDone={() => { setDlg(null); void refresh(); }} />}
      {dlg === 'rework' && n?.item_id && <ReworkOrderDialog orderId={n.production_order_id} orderCode={n.production_order_code} items={[{ item_id: n.item_id, item_code: n.item_code!, item_name: n.item_name! }]} ncrId={n.id} quantity={n.quantity ? Number(n.quantity) : null}
        onClose={() => setDlg(null)} onDone={() => { setDlg(null); void refresh(); }} />}
      {dlg === 'comp' && n && <CompDialog n={n} onClose={() => setDlg(null)} onDone={() => { setDlg(null); void refresh(); }} />}
      {dlg === 'files' && n && <Dialog title={`Ảnh, tệp của phiếu ${n.ncr_no}`} onClose={() => { setDlg(null); void refresh(); }} width={760} footer={<button className="btn" onClick={() => { setDlg(null); void refresh(); }}>Đóng</button>}><AttachmentPanel voucherId={n.id} owner="ncr" /></Dialog>}
    </div>
  );
}

function EditDialog({ row, prefill, onClose, onDone }: { row: Ncr | null; prefill: Prefill; onClose: () => void; onDone: (id: number) => void }) {
  const items = useCatalog('items');
  const partners = useCatalog('partners');
  const { reasons } = useDefectReasons();
  const [people, setPeople] = useState<{ id: number; full_name: string }[]>([]);
  useEffect(() => { get<typeof people>('/qc/ncrs/people').then(setPeople, () => undefined); }, []);
  const s: Prefill & Partial<Ncr> = row ?? prefill;
  const [f, setF] = useState({ date: row?.ncr_date.slice(0, 10) ?? isoToday() as string | null, source: s.source ?? 'other', title: s.title ?? '', description: s.description ?? '', severity: row?.severity ?? 'minor', item_id: s.item_id ?? null, quantity: s.quantity ? Number(s.quantity) : null as number | null,
    lot_no: s.lot_no ?? '', partner_id: s.partner_id ?? null, reason_id: s.reason_id ?? null, treatment: s.treatment ?? '', treatment_note: row?.treatment_note ?? '', root_cause: row?.root_cause ?? '', no_action_reason: row?.no_action_reason ?? '', owner_id: row?.owner_id ?? null });
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const partnerOpts = useMemo<ComboOption[]>(() => partners.map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const set = (p: Partial<typeof f>) => setF((x) => ({ ...x, ...p }));
  async function save() {
    setBusy(true); setErr('');
    const body = { ...f, description: f.description || null, lot_no: f.lot_no || null, treatment: f.treatment || null, treatment_note: f.treatment_note || null, root_cause: f.root_cause || null, no_action_reason: f.no_action_reason || null,
      production_order_id: s.production_order_id ?? null, operation_id: s.operation_id ?? null, qc_check_id: s.qc_check_id ?? null, qc_inspection_id: s.qc_inspection_id ?? null, crm_case_id: s.crm_case_id ?? null, rework_order_id: row?.rework_order_id ?? null };
    try { const r = row ? await put<{ id: number }>(`/qc/ncrs/${row.id}`, body) : await post<{ id: number }>('/qc/ncrs', body); toast('Đã lưu phiếu.'); onDone(r.id); } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={row ? `Phiếu không phù hợp ${row.ncr_no}` : 'Thêm phiếu không phù hợp'} onClose={onClose} width="min(920px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="nc-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="nc-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Nội dung lỗi<i className="req">*</i></span><input className="inp" value={f.title} maxLength={250} onChange={(e) => set({ title: e.target.value })} data-testid="nc-title" /></label>
        <label className="fld"><span>Ngày<i className="req">*</i></span><DateInput value={f.date} onChange={(v) => set({ date: v })} /></label>
        <label className="fld"><span>Phát hiện<i className="req">*</i></span><select className="inp" value={f.source} onChange={(e) => set({ source: e.target.value })}>{Object.entries(SOURCE).map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></label>
        <label className="fld"><span>Mức độ</span><select className="inp" value={f.severity} onChange={(e) => set({ severity: e.target.value })}>{Object.entries(SEVERITY).map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></label>
        <label className="fld"><span>Mặt hàng</span><Combo value={f.item_id ? String(f.item_id) : null} options={itemOpts} allowClear dropdownWidth={420} onChange={(v) => set({ item_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Số lượng lỗi</span><MoneyInput value={f.quantity} decimals={3} onChange={(v) => set({ quantity: v })} /></label>
        <label className="fld"><span>Số lô</span><input className="inp" value={f.lot_no} maxLength={60} onChange={(e) => set({ lot_no: e.target.value })} /></label>
        <label className="fld"><span>Loại lỗi</span><select className="inp" value={f.reason_id ?? ''} onChange={(e) => set({ reason_id: e.target.value ? Number(e.target.value) : null })}><option value="">Chưa chọn</option>{reasons.filter((r) => r.is_active || r.id === f.reason_id).map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}</select></label>
        <label className="fld"><span>Khách hàng, nhà cung cấp</span><Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} allowClear dropdownWidth={380} onChange={(v) => set({ partner_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Người phụ trách</span><select className="inp" value={f.owner_id ?? ''} onChange={(e) => set({ owner_id: e.target.value ? Number(e.target.value) : null })}><option value="">Chưa giao</option>{people.map((p) => <option key={p.id} value={p.id}>{p.full_name}</option>)}</select></label>
        <label className="fld span3"><span>Mô tả</span><textarea className="inp" rows={2} value={f.description} maxLength={4000} onChange={(e) => set({ description: e.target.value })} /></label>
        <label className="fld"><span>Xử lý hàng lỗi</span><select className="inp" value={f.treatment} onChange={(e) => set({ treatment: e.target.value })} data-testid="nc-treatment"><option value="">Chưa quyết</option>{Object.entries(TREAT).map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></label>
        <label className="fld span2"><span>Ghi chú xử lý</span><input className="inp" value={f.treatment_note} maxLength={2000} onChange={(e) => set({ treatment_note: e.target.value })} /></label>
        <label className="fld span3"><span>Nguyên nhân</span><textarea className="inp" rows={2} value={f.root_cause} maxLength={4000} onChange={(e) => set({ root_cause: e.target.value })} data-testid="nc-cause" /></label>
        <label className="fld span3"><span>Không cần khắc phục vì</span><input className="inp" value={f.no_action_reason} maxLength={500} placeholder="Chỉ ghi khi lỗi đơn lẻ, không cần giao việc" onChange={(e) => set({ no_action_reason: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}

function ActionDialog({ ncrId, row, onClose, onDone }: { ncrId: number; row: Action | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ kind: row?.kind ?? 'correct', description: row?.description ?? '', assignee: row?.assignee ?? '', due_date: row?.due_date.slice(0, 10) ?? null as string | null, done_date: row?.done_date?.slice(0, 10) ?? null as string | null, result: row?.result ?? '' });
  const [err, setErr] = useState('');
  async function save() {
    if (!f.due_date) return setErr('Nhập hạn.');
    const body = { ...f, result: f.result || null };
    try { if (row) await put(`/qc/ncrs/${ncrId}/actions/${row.id}`, body); else await post(`/qc/ncrs/${ncrId}/actions`, body); toast('Đã lưu việc.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? 'Việc khắc phục' : 'Thêm việc khắc phục'} onClose={onClose} width="min(680px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="na-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="na-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Loại</span><select className="inp" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}>{Object.entries(ACTION).map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></label>
        <label className="fld"><span>Người làm<i className="req">*</i></span><input className="inp" value={f.assignee} maxLength={150} onChange={(e) => setF({ ...f, assignee: e.target.value })} data-testid="na-who" /></label>
        <label className="fld"><span>Hạn<i className="req">*</i></span><DateInput value={f.due_date} onChange={(v) => setF({ ...f, due_date: v })} /></label>
        <label className="fld span3"><span>Nội dung<i className="req">*</i></span><textarea className="inp" rows={2} value={f.description} maxLength={1000} onChange={(e) => setF({ ...f, description: e.target.value })} data-testid="na-desc" /></label>
        <label className="fld"><span>Ngày xong</span><DateInput value={f.done_date} onChange={(v) => setF({ ...f, done_date: v })} /></label>
        <label className="fld span2"><span>Kết quả{f.done_date && <i className="req">*</i>}</span><input className="inp" value={f.result} maxLength={1000} onChange={(e) => setF({ ...f, result: e.target.value })} data-testid="na-result" /></label>
      </div>
    </Dialog>
  );
}

function VerifyDialog({ ncrId, onClose, onDone }: { ncrId: number; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ date: isoToday() as string | null, effective: '', note: '' });
  const [err, setErr] = useState('');
  async function save() {
    if (!f.effective) return setErr('Chọn kết quả.');
    try { await post(`/qc/ncrs/${ncrId}/verify`, { date: f.date, effective: f.effective === '1', note: f.note }); toast('Đã ghi kết quả kiểm lại.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Kiểm lại hiệu lực" onClose={onClose} width="min(620px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="nv-err">{err}</div> : <span className="muted small grow">Chưa hiệu lực thì phải thêm việc mới rồi kiểm lại.</span>}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="nv-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày<i className="req">*</i></span><DateInput value={f.date} onChange={(v) => setF({ ...f, date: v })} /></label>
        <label className="fld"><span>Kết quả<i className="req">*</i></span><select className="inp" value={f.effective} onChange={(e) => setF({ ...f, effective: e.target.value })} data-testid="nv-result"><option value="">Chọn…</option><option value="1">Có hiệu lực, lỗi không lặp lại</option><option value="0">Chưa hiệu lực</option></select></label>
        <label className="fld span3"><span>Đã kiểm thế nào<i className="req">*</i></span><textarea className="inp" rows={2} value={f.note} maxLength={1000} onChange={(e) => setF({ ...f, note: e.target.value })} data-testid="nv-note" /></label>
      </div>
    </Dialog>
  );
}

/** Bồi thường sản phẩm hỏng không sửa chữa được trong sản xuất: phiếu kế toán Nợ 1388 / 334, Có 154 theo vụ việc của lệnh. */
function CompDialog({ n, onClose, onDone }: { n: Ncr; onClose: () => void; onDone: () => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [lines, setLines] = useState<CompLine[]>([emptyComp()]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function save() {
    setBusy(true); setErr('');
    try {
      await post(`/qc/ncrs/${n.id}/compensation`, { date, lines: compBody(lines) });
      toast('Đã ghi bồi thường.');
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`Bồi thường sản phẩm hỏng — ${n.ncr_no}, lệnh ${n.production_order_code}`} onClose={onClose} width={760}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save} data-testid="nc-comp-save">Ghi bồi thường</button></>}>
      {err && <div className="form-error" style={{ marginBottom: 8 }}>{err}</div>}
      <div className="form-grid">
        <label className="fld"><span>Ngày ghi sổ</span><DateInput value={date} onChange={setDate} /></label>
        <div className="fld span2"><span>Hàng hỏng</span><div>{n.item_code ? `${n.item_code} ${n.item_name}` : '—'}{n.quantity ? `, ${Number(n.quantity)} ${n.unit ?? ''}` : ''}</div></div>
      </div>
      <CompensationLines value={lines} onChange={setLines} credit="154 (vụ việc của lệnh)" />
      <div className="muted small" style={{ marginTop: 10 }}>Lập phiếu kế toán (PK) đã ghi sổ. Khi tính giá thành, khoản Có 154 này được trừ khỏi chi phí của lệnh như thu hồi.</div>
    </Dialog>
  );
}
