import { useEffect, useMemo, useState } from 'react';
import { CheckCircle2, FileWarning, RefreshCw, RotateCcw, Save, Trash2, Undo2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput, MoneyInput } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import { DefectTable, defectBody, useDefectReasons, type DefectLine } from '../costing/QualityParts';
import { editOf, passOf, resultBody, ResultsTable, warnSpc, type QcResult, type ResultEdit } from './QcScreen';
import { AqlBlock, DefectCountBlock, defectCountsBody, defectCountsOf, type AqlFields, type DefectCounts } from './QcAql';
import '../../styles/plan.css';

// ================================================================ Kiểm tại công đoạn, trước khi giao hàng (272)

type Check = {
  id: number; check_no: string; kind: 'op' | 'delivery'; check_date: string; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; status: 'pending' | 'done'; order_id: number | null; order_code: string | null;
  seq: number | null; operation_name: string | null; work_center_code: string | null; worker: string | null; voucher_id: number | null; voucher_type: string | null; voucher_no: string | null; voucher_status: string | null; toll_order_id: number | null;
  toll_order_no: string | null; partner_code: string | null; partner_name: string | null; recheck_of_no: string | null; plan_code: string | null; sample_qty: number | null; aql: number | null; sample_letter: string | null; severity: string | null; ac: number | null; re: number | null; full_inspection: boolean; defectives: number | null; nonconformities: number | null; inspected_units: number | null; count_defects: boolean; defect_unit: string | null; inspector: string | null; inspected_date: string | null; result_note: string | null;
  accepted_qty: number | null; scrap_qty: number | null; rework_qty: number | null; rejected_qty: number | null; reject_reason: string | null; decided_date: string | null; decided_by_name: string | null; age_days: number; criteria_count: number;
  recorded_count: number; failed_count: number; ncr_no: string | null; rechecked: boolean;
};
type Detail = { check: Check; results: QcResult[]; defects: { kind: 'scrap' | 'rework'; code: string; name: string; quantity: number }[]; defect_counts: { reason_id: number; code: string; name: string; count: number }[] };
const q = (v: number | null | undefined) => (Number(v) ? fmtMoney(Number(v), 3) : '');

function Badge({ c }: { c: Check }) {
  if (c.status === 'pending') return <span className="badge badge-warn">Chờ kiểm</span>;
  return Number(c.rejected_qty) === 0 ? <span className="badge badge-ok">Đạt</span> : <span className="badge badge-err">{Number(c.accepted_qty) === 0 ? 'Không đạt' : 'Đạt một phần'}</span>;
}

export function QcCheckScreen() {
  // Mở thẳng một phiếu kiểm (từ biểu đồ kiểm soát, 283).
  const [drill] = useState(() => takeDrill<{ open?: number }>('inventory/quality-checks'));
  const [status, setStatus] = useState<'pending' | 'done' | ''>(drill?.open ? '' : 'pending');
  const [kind, setKind] = useState<'' | 'op' | 'delivery'>('');
  const [rows, setRows] = useState<Check[]>([]);
  const [open, setOpen] = useState<number | null>(drill?.open ?? null);
  const load = () => get<Check[]>('/qc/checks', { status: status || undefined, kind: kind || undefined }).then(setRows, (e) => toast(errorText(e), 'error'));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [status, kind]);
  const cols = useMemo<Column<Check>[]>(() => [
    { key: 'check_no', title: 'Số phiếu', width: 110 }, { key: 'check_date', title: 'Ngày', type: 'date', width: 88 }, { key: 'kind', title: 'Kiểm ở', width: 110, value: (r) => (r.kind === 'op' ? 'Công đoạn' : 'Trước khi giao') },
    { key: 'item_code', title: 'Mã hàng', width: 100 }, { key: 'item_name', title: 'Tên hàng', width: 180 }, { key: 'quantity', title: 'Đưa kiểm', type: 'number', decimals: 3, width: 90 }, { key: 'unit', title: 'ĐVT', width: 55 },
    { key: 'where', title: 'Công đoạn, phiếu giao', width: 230, value: (r) => (r.kind === 'op' ? `${r.order_code} · ${r.seq} ${r.operation_name}` : r.voucher_no ?? `Gia công ${r.toll_order_no}`) },
    { key: 'worker', title: 'Tổ làm, khách', width: 170, value: (r) => (r.kind === 'op' ? r.worker ?? '' : `${r.partner_code ?? ''} ${r.partner_name ?? ''}`) },
    { key: 'status', title: 'Kết quả', width: 110, render: (r) => <Badge c={r} /> }, { key: 'accepted_qty', title: 'Đạt', type: 'number', decimals: 3, width: 80 }, { key: 'rejected_qty', title: 'Không đạt', type: 'number', decimals: 3, width: 84 },
    { key: 'reject_reason', title: 'Lý do', width: 180 }, { key: 'age_days', title: 'Chờ (ngày)', width: 80, value: (r) => (r.status === 'pending' ? String(r.age_days) : '') }, { key: 'recheck_of_no', title: 'Kiểm lại của', width: 110 }, { key: 'ncr_no', title: 'Phiếu không phù hợp', width: 130 },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="qk-status">{([['pending', 'Chờ kiểm'], ['done', 'Đã kết luận'], ['', 'Tất cả']] as const).map(([k, t]) => <button key={t} className={status === k ? 'on' : ''} onClick={() => setStatus(k)}>{t}</button>)}</div>
        <div className="seg" data-testid="qk-kind">{([['', 'Mọi nơi'], ['op', 'Công đoạn'], ['delivery', 'Trước khi giao']] as const).map(([k, t]) => <button key={t} className={kind === k ? 'on' : ''} onClick={() => setKind(k)}>{t}</button>)}</div>
        <span className="grow" />
        <button className="icon-btn" onClick={() => void load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-fill"><DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} onOpen={(r) => setOpen(r.id)} storageKey="inventory/quality-checks" exportName="Phieu kiem cong doan, giao hang" emptyText="Không có phiếu kiểm" /></div>
      {open && <CheckDialog id={open} onClose={() => setOpen(null)} onChanged={() => void load()} />}
    </div>
  );
}

function CheckDialog({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const { reasons, required } = useDefectReasons();
  const [d, setD] = useState<Detail | null>(null);
  const [edits, setEdits] = useState<Record<number, ResultEdit>>({});
  const [head, setHead] = useState({ sample_qty: null as number | null, inspector: '', inspected_date: null as string | null, result_note: '' });
  const [defectives, setDefectives] = useState<number | null>(null);
  const [nc, setNc] = useState<DefectCounts>({ total: null, units: null, rows: [] });
  const [dec, setDec] = useState({ scrap: null as number | null, rework: null as number | null, rejected: null as number | null, date: isoToday() as string | null, reason: '' });
  const [defects, setDefects] = useState<DefectLine[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  async function load() {
    try {
      const r = await get<Detail>(`/qc/checks/${id}`);
      setD(r);
      setEdits(Object.fromEntries(r.results.map((x) => [x.seq, editOf(x)])));
      const c = r.check;
      setHead({ sample_qty: c.sample_qty == null ? null : Number(c.sample_qty), inspector: c.inspector ?? '', inspected_date: c.inspected_date?.slice(0, 10) ?? null, result_note: c.result_note ?? '' });
      setDefectives(c.defectives);
      setNc(defectCountsOf({ ...c, defect_counts: r.defect_counts }));
      setDec({ scrap: null, rework: null, rejected: null, date: isoToday(), reason: '' }); setDefects([]);
    } catch (e) { toast(errorText(e), 'error'); }
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [id]);
  const c = d?.check;
  const pending = c?.status === 'pending';
  const ro = !pending || !can('qc.edit');
  const bad = (c?.kind === 'op' ? (dec.scrap ?? 0) + (dec.rework ?? 0) : dec.rejected ?? 0);
  const accepted = Number(c?.quantity ?? 0) - bad;
  const failed = d ? d.results.filter((r) => passOf(r, edits[r.seq]) === false).length : 0;
  async function run(fn: () => Promise<unknown>, ok: string) { setBusy(true); setErr(''); try { await fn(); if (ok) toast(ok); await load(); onChanged(); return true; } catch (e) { setErr(errorText(e)); return false; } finally { setBusy(false); } }
  const saveResults = () => Promise.resolve().then(() => put(`/qc/checks/${id}/results`, { sample_qty: head.sample_qty, inspector: head.inspector || null, inspected_date: head.inspected_date, result_note: head.result_note || null, defectives, ...defectCountsBody(nc),
    results: d!.results.map((r) => resultBody(r, edits[r.seq])) })).then(warnSpc);
  const decide = () => run(async () => {
    if (can('qc.edit')) await saveResults();
    await post(`/qc/checks/${id}/decide`, { accepted, scrap: dec.scrap ?? 0, rework: dec.rework ?? 0, rejected: dec.rejected ?? 0, decided_date: dec.date, reason: dec.reason || null, defects: defectBody(defects) });
  }, 'Đã kết luận.');
  async function undecide() { if (await confirmDialog('Huỷ kết luận của phiếu này? Số đã chuyển sang hỏng, làm lại trở về như trước.', { okText: 'Huỷ kết luận', danger: true })) await run(() => post(`/qc/checks/${id}/undecide`, {}), 'Đã huỷ kết luận.'); }
  async function remove() { try { await del(`/qc/checks/${id}`); onChanged(); onClose(); } catch (e) { setErr(errorText(e)); } }
  return (
    <Dialog title={c ? `Phiếu kiểm ${c.check_no} — ${c.item_code} ${c.item_name}` : 'Phiếu kiểm'} onClose={onClose} width="min(1000px, calc(96vw / var(--z, 1)))"
      footer={c && <>
        {!pending && Number(c.rejected_qty) > 0 && can('qc.edit') && <button className="btn" onClick={() => drillTo('inventory/ncr', { prefill: { checkId: id } })} data-testid="qk-ncr"><FileWarning size={14} /> Lập phiếu không phù hợp</button>}
        {err ? <div className="form-error grow" data-testid="qk-err">{err}</div> : <span className="grow" />}
        {pending && c.recheck_of_no && can('qc.edit') && <button className="btn" onClick={() => void remove()}><Trash2 size={14} /> Xoá phiếu kiểm lại</button>}
        {pending && can('qc.edit') && <button className="btn" disabled={busy} onClick={() => void run(saveResults, 'Đã lưu kết quả.')} data-testid="qk-save"><Save size={14} /> Lưu kết quả</button>}
        {!pending && c.kind === 'delivery' && Number(c.rejected_qty) > 0 && !c.rechecked && can('qc.edit') && <button className="btn" disabled={busy} onClick={() => void run(() => post(`/qc/checks/${id}/recheck`, {}), 'Đã lập phiếu kiểm lại.')} data-testid="qk-recheck"><RotateCcw size={14} /> Kiểm lại phần không đạt</button>}
        {!pending && can('qc.approve') && <button className="btn" disabled={busy} onClick={() => void undecide()} data-testid="qk-undecide"><Undo2 size={14} /> Huỷ kết luận</button>}
        <button className="btn" onClick={onClose}>Đóng cửa sổ</button></>}>
      {!d || !c ? <div className="muted pad">Đang tải…</div> : <>
        <div className="form-grid" data-testid="qk-head">
          <div className="fld"><span>Tình trạng</span><div><Badge c={c} /></div></div>
          <div className="fld"><span>{c.kind === 'op' ? 'Công đoạn' : 'Phiếu giao'}</span><div>{c.kind === 'op' ? <>{moduleOn('production') ? <button className="link-btn" onClick={() => drillTo('costing/production-orders', { open: c.order_id })}>{c.order_code}</button> : c.order_code} · {c.seq} {c.operation_name} · {c.work_center_code}</>
            : c.voucher_id ? <button className="link-btn" onClick={() => openVoucher(c.voucher_type, c.voucher_id)}>{c.voucher_no}</button> : `Đơn nhận gia công ${c.toll_order_no}`}</div></div>
          <div className="fld"><span>{c.kind === 'op' ? 'Tổ, người làm' : 'Khách hàng'}</span><div>{(c.kind === 'op' ? c.worker : `${c.partner_code ?? ''} ${c.partner_name ?? ''}`) || <span className="muted">—</span>}</div></div>
          <div className="fld"><span>Số đưa kiểm</span><div><b>{q(c.quantity)}</b> {c.unit}</div></div>
          <div className="fld"><span>Kế hoạch kiểm</span><div>{c.plan_code ?? <span className="muted">Không có, chỉ kết luận số lượng</span>}</div></div>
          {c.recheck_of_no && <div className="fld"><span>Kiểm lại của</span><div>{c.recheck_of_no}</div></div>}
        </div>
        <AqlBlock d={{ ...(c as unknown as AqlFields), sample_qty: head.sample_qty }} defectives={defectives} onDefectives={setDefectives} disabled={ro} />
        <DefectCountBlock d={{ ...c, sample_qty: head.sample_qty }} value={nc} onChange={setNc} disabled={ro} />
        <div className="form-grid" style={{ margin: '10px 0 8px' }}>
          <label className="fld"><span>Cỡ mẫu</span><MoneyInput value={head.sample_qty} decimals={3} disabled={ro} onChange={(v) => setHead({ ...head, sample_qty: v })} /></label>
          <label className="fld"><span>Người kiểm</span><input className="inp" value={head.inspector} maxLength={150} disabled={ro} onChange={(e) => setHead({ ...head, inspector: e.target.value })} /></label>
          <label className="fld"><span>Ngày kiểm</span><DateInput value={head.inspected_date} disabled={ro} onChange={(v) => setHead({ ...head, inspected_date: v })} /></label>
          <label className="fld span3"><span>Nhận xét</span><input className="inp" value={head.result_note} maxLength={1000} disabled={ro} onChange={(e) => setHead({ ...head, result_note: e.target.value })} /></label>
        </div>
        {d.results.length > 0 && <ResultsTable rows={d.results} edits={edits} setEdits={setEdits} readOnly={ro} />}
        {failed > 0 && pending && <div className="check-strip warn" style={{ marginTop: 6 }}>{failed} chỉ tiêu không đạt. Ghi số không đạt bên dưới.</div>}
        <div className="panel-title" style={{ marginTop: 12 }}>Kết luận</div>
        {pending ? (can('qc.approve') ? <>
          <div className="form-grid" data-testid="qk-decide-form">
            {c.kind === 'op' ? <>
              <label className="fld"><span>Hỏng, loại bỏ</span><MoneyInput value={dec.scrap} decimals={3} onChange={(v) => setDec({ ...dec, scrap: v })} /></label>
              <label className="fld"><span>Cần làm lại</span><MoneyInput value={dec.rework} decimals={3} onChange={(v) => setDec({ ...dec, rework: v })} /></label>
            </> : <label className="fld"><span>Không đạt</span><MoneyInput value={dec.rejected} decimals={3} onChange={(v) => setDec({ ...dec, rejected: v })} /></label>}
            <div className="fld"><span>Đạt</span><div data-testid="qk-accepted"><b>{fmtMoney(accepted, 3)}</b> {c.unit}</div></div>
            <label className="fld"><span>Ngày kết luận</span><DateInput value={dec.date} onChange={(v) => setDec({ ...dec, date: v })} /></label>
            {bad > 0 && <label className="fld span2"><span>Lý do không đạt{c.kind === 'delivery' && <i className="req">*</i>}</span><input className="inp" value={dec.reason} maxLength={1000} onChange={(e) => setDec({ ...dec, reason: e.target.value })} data-testid="qk-reason" /></label>}
          </div>
          {c.kind === 'op' && <DefectTable rows={defects} setRows={setDefects} scrap={dec.scrap ?? 0} rework={dec.rework ?? 0} reasons={reasons} required={required} />}
          <button className="btn btn-primary" style={{ marginTop: 10 }} disabled={busy} onClick={() => void decide()} data-testid="qk-decide"><CheckCircle2 size={14} /> Kết luận</button>
        </> : <div className="muted">Chưa kết luận.</div>) : <div data-testid="qk-result">
          <p>Đạt <b>{fmtMoney(Number(c.accepted_qty), 3)}</b>{c.kind === 'op' ? <>, hỏng <b>{fmtMoney(Number(c.scrap_qty), 3)}</b>, cần làm lại <b>{fmtMoney(Number(c.rework_qty), 3)}</b></> : <>, không đạt <b>{fmtMoney(Number(c.rejected_qty), 3)}</b></>} {c.unit}. Ngày {fmtDate(c.decided_date)}, {c.decided_by_name}.</p>
          {c.reject_reason && <p>Lý do: {c.reject_reason}</p>}
          {d.defects.length > 0 && <p>{d.defects.map((x) => `${x.name} ${fmtMoney(Number(x.quantity), 3)}${x.kind === 'rework' ? ' (làm lại)' : ''}`).join(', ')}</p>}
          {c.ncr_no && <p>Phiếu không phù hợp: {c.ncr_no}</p>}
        </div>}
      </>}
    </Dialog>
  );
}
