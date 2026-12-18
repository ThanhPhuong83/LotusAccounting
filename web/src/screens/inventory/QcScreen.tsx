import { useEffect, useMemo, useState } from 'react';
import { CheckCircle2, FileWarning, Paperclip, Pencil, Plus, RefreshCw, RotateCcw, Save, Trash2, Undo2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { AttachmentPanel } from '../../components/Attachments';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { drillTo, takeDrill } from '../../lib/drill';
import { openVoucher } from '../cash/CashScreens';
import { ReworkSetupFields, reworkBody, type ReworkSetup } from '../costing/QualityParts';
import { AQLS, AqlBlock, DefectCountBlock, defectCountsBody, defectCountsOf, LEVELS, QcLevels, type AqlFields, type DefectCounts } from './QcAql';
import { CompensationLines, compBody, type CompLine } from './QcCompensation';
import '../../styles/plan.css';

// ================================================================ Kiểm tra chất lượng khi nhập (158)

const SOURCE: Record<string, string> = { MH: 'Hoá đơn mua', NK: 'Nhập kho từ NCC', SX: 'Thành phẩm sản xuất', TL: 'Hàng bán trả lại' };
const KIND: Record<string, string> = { return: 'Trả lại NCC', concession: 'Nhận có điều kiện', rework: 'Đưa vào lệnh làm lại', scrap: 'Xuất huỷ', transfer: 'Chuyển kho hàng lỗi', downgrade: 'Hạ cấp sang mã khác' };
const USAGE: Record<string, string> = { receipt: 'Nhập kho', operation: 'Tại công đoạn', delivery: 'Trước khi giao' };
const qty = (v: number | null | undefined) => (v == null ? '' : Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 3 }));

type InspRow = {
  id: number; insp_no: string; status: 'pending' | 'done'; source: string; receipt_date: string; voucher_id: number; voucher_type: string; voucher_no: string;
  line_no: number; item_id: number; item_code: string; item_name: string; unit: string; warehouse_code: string; bin_code: string | null; quantity: number;
  accepted_qty: number | null; rejected_qty: number | null; decided_date: string | null; partner_code: string | null; partner_name: string | null;
  plan_code: string | null; inspector: string | null; criteria_count: number; recorded_count: number; failed_count: number; rejected_open: number; age_days: number;
};

export function QcScreen() {
  const [tab, setTab] = useState<'list' | 'plans' | 'stock' | 'suppliers' | 'levels'>('list');
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="qc-tabs">
          {([['list', 'Phiếu kiểm tra'], ['plans', 'Kế hoạch kiểm'], ['stock', 'Tồn chờ kiểm / không đạt'], ['suppliers', 'Tỷ lệ không đạt theo NCC'], ['levels', 'Mức độ kiểm']] as const).map(([k, t]) => (
            <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{t}</button>
          ))}
        </div>
      </div>
      {tab === 'list' && <InspectionList />}
      {tab === 'plans' && <PlanList />}
      {tab === 'stock' && <HoldStock />}
      {tab === 'suppliers' && <SupplierRates />}
      {tab === 'levels' && <QcLevels />}
    </div>
  );
}

function StatusBadge({ r }: { r: { status: string; rejected_qty: number | null; rejected_open?: number } }) {
  if (r.status === 'pending') return <span className="badge badge-warn">Chờ kiểm</span>;
  if ((r.rejected_open ?? 0) > 0) return <span className="badge badge-err">Còn hàng không đạt</span>;
  return <span className="badge badge-ok">{Number(r.rejected_qty ?? 0) > 0 ? 'Đã xử lý xong' : 'Đạt'}</span>;
}

function InspectionList() {
  // Mở thẳng một phiếu kiểm (từ biểu đồ kiểm soát, 283).
  const [drill] = useState(() => takeDrill<{ open?: number }>('inventory/quality'));
  const [status, setStatus] = useState<'pending' | 'open' | 'done' | 'all'>(drill?.open ? 'all' : 'pending');
  const [from, setFrom] = useState<string | null>(null);
  const [to, setTo] = useState<string | null>(null);
  const [rows, setRows] = useState<InspRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [open, setOpen] = useState<number | null>(drill?.open ?? null);
  function load() {
    setLoading(true);
    get<InspRow[]>('/qc/inspections', { status, from: from ?? undefined, to: to ?? undefined })
      .then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [status, from, to]);
  const columns = useMemo<Column<InspRow>[]>(() => [
    { key: 'status', title: 'Tình trạng', width: 130, align: 'center', value: (r) => (r.status === 'pending' ? 'Chờ kiểm' : r.rejected_open > 0 ? 'Còn hàng không đạt' : 'Đã kết luận'), render: (r) => <StatusBadge r={r} /> },
    { key: 'insp_no', title: 'Số phiếu', width: 110, render: (r) => <span className="link">{r.insp_no}</span> },
    { key: 'receipt_date', title: 'Ngày nhập', type: 'date', width: 90 },
    { key: 'age_days', title: 'Số ngày', type: 'number', width: 64 },
    { key: 'source', title: 'Nguồn', width: 120, value: (r) => SOURCE[r.source] ?? r.source },
    { key: 'voucher_no', title: 'Phiếu nhập', width: 120, value: (r) => `${r.voucher_type} ${r.voucher_no}` },
    { key: 'partner_code', title: 'Đối tượng', width: 90 },
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 170 },
    { key: 'warehouse_code', title: 'Kho', width: 70 },
    { key: 'quantity', title: 'SL nhập', type: 'number', width: 80 },
    { key: 'recorded_count', title: 'Chỉ tiêu đã ghi', width: 96, align: 'center', value: (r) => (r.criteria_count ? `${r.recorded_count}/${r.criteria_count}` : '—') },
    { key: 'failed_count', title: 'Chỉ tiêu không đạt', type: 'number', width: 90 },
    { key: 'accepted_qty', title: 'Đạt', type: 'number', width: 74 },
    { key: 'rejected_qty', title: 'Không đạt', type: 'number', width: 80 },
    { key: 'rejected_open', title: 'Chưa xử lý', type: 'number', width: 80 },
    { key: 'decided_date', title: 'Ngày kết luận', type: 'date', width: 96 },
    { key: 'plan_code', title: 'Kế hoạch', width: 80 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <div className="seg" data-testid="qc-status">
          {([['pending', 'Chờ kiểm'], ['open', 'Còn hàng không đạt'], ['done', 'Đã kết luận'], ['all', 'Tất cả']] as const).map(([k, t]) => (
            <button key={k} className={status === k ? 'on' : ''} onClick={() => setStatus(k)}>{t}</button>
          ))}
        </div>
        <span className="muted small">Ngày nhập từ</span><DateInput value={from} onChange={setFrom} />
        <span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Phiếu kiểm lập tự động khi ghi sổ phiếu nhập của mặt hàng có đánh dấu "Kiểm tra chất lượng khi nhập" (loại phiếu nhập phải kiểm ở Tuỳ chọn đơn vị).
        Hàng chờ kiểm và hàng không đạt chưa xử lý bị khoá: không bán / xuất / chuyển kho được. Bấm đúp một phiếu để ghi kết quả, kết luận và xử lý hàng không đạt.
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r.id)} storageKey="qc-inspections"
        exportName="Phieu kiem tra chat luong" emptyText="Không có phiếu kiểm tra" />
      {open != null && <InspectionDialog id={open} onClose={() => setOpen(null)} onChanged={load} />}
    </>
  );
}

// ---------------------------------------------------------------- phiếu kiểm tra

type Detail = {
  inspection: {
    id: number; insp_no: string; status: 'pending' | 'done'; source: string; receipt_date: string; voucher_id: number; voucher_type: string; voucher_no: string;
    line_no: number; item_id: number; item_code: string; item_name: string; unit: string; track_serial: boolean; cost_method: string; warehouse_id: number;
    warehouse_code: string; warehouse_name: string; bin_code: string | null; quantity: number; lot_no: string | null; expiry_date: string | null;
    partner_code: string | null; partner_name: string | null; plan_code: string | null; plan_name: string | null; sampling: string | null;
    sample_qty: number | null; inspector: string | null; inspected_date: string | null; result_note: string | null; accepted_qty: number | null;
    aql: number | null; sample_letter: string | null; severity: string | null; ac: number | null; re: number | null; full_inspection: boolean; defectives: number | null;
    nonconformities: number | null; inspected_units: number | null; count_defects: boolean; defect_unit: string | null;
    rejected_qty: number | null; reject_reason: string | null; decided_date: string | null; decided_by: string | null; decided_at: string | null;
    updated_by: string | null; updated_at: string | null; unit_cost: number | null;
  };
  results: { seq: number; name: string; kind: 'check' | 'measure'; unit: string | null; min_value: number | null; max_value: number | null; method: string | null;
    measured: number | null; passed: boolean | null; note: string | null; subgroup_size: number; values: number[] | null }[];
  defect_counts: { reason_id: number; code: string; name: string; count: number }[];
  line_serials: { id: number; serial_no: string; rejected: boolean }[];
  dispositions: { id: number; kind: string; disp_date: string; quantity: number; from_warehouse_code: string; from_bin_code: string | null; to_warehouse_code: string | null;
    to_bin_code: string | null; account: string | null; amount: number; vat_rate: number | null; voucher_id: number | null; voucher_type: string | null;
    voucher_no: string | null; reason: string | null; created_by: string | null; serials: string | null; production_order_id: number | null; production_order_code: string | null;
    to_item_code: string | null; to_item_name: string | null; assembly_order_id: number | null; assembly_order_no: string | null;
    compensation_voucher_id: number | null; compensation_voucher_no: string | null; compensation_amount: number | null }[];
  locations: { warehouse_id: number; warehouse_code: string; bin_id: number | null; bin_code: string | null; quantity: number; serials: { id: number; serial_no: string }[] }[];
  kinds: { kind: string; name: string }[];
  discount_allowed: boolean;
  source_name: string;
  attachments: number;
};

export type ResultEdit = { seq: number; measured: number | null; passed: boolean | null; note: string; values: (number | null)[] };

/** Chỉ tiêu có cỡ nhóm con n > 1 (283): ghi n giá trị đo, giá trị đo = trung bình, đạt khi mọi giá trị trong giới hạn. */
export function editOf(x: QcResult): ResultEdit {
  const n = Number(x.subgroup_size ?? 1);
  return { seq: x.seq, measured: x.measured == null ? null : Number(x.measured), passed: x.passed, note: x.note ?? '',
    values: n > 1 ? Array.from({ length: n }, (_, k) => (x.values?.[k] == null ? null : Number(x.values[k]))) : [] };
}
export function resultBody(r: QcResult, e: ResultEdit | undefined) {
  const multi = r.kind === 'measure' && Number(r.subgroup_size ?? 1) > 1;
  const vals = (e?.values ?? []).filter((v): v is number => v != null);
  return { seq: r.seq, measured: r.kind === 'measure' && !multi ? e?.measured ?? null : null, passed: r.kind === 'check' ? e?.passed ?? null : null, note: e?.note || null,
    values: multi && vals.length > 0 ? vals : null };
}
/** Lưu kết quả mà nhóm con vi phạm giới hạn kiểm soát đã chốt (284): báo người kiểm ngay. */
export function warnSpc(res: unknown) {
  const sig = (res as { spc_signals?: { message: string }[] } | null)?.spc_signals ?? [];
  if (sig.length) toast(`Điểm bất thường trên biểu đồ kiểm soát — ${sig.map((s) => s.message).join(' | ')}. Tìm nguyên nhân và ghi ở màn Biểu đồ kiểm soát.`, 'warn');
}
const inSpec = (r: QcResult, v: number) => (r.min_value == null || v >= Number(r.min_value)) && (r.max_value == null || v <= Number(r.max_value));

function limitText(r: { min_value: number | null; max_value: number | null; unit: string | null }) {
  const u = r.unit ? ` ${r.unit}` : '';
  if (r.min_value != null && r.max_value != null) return `${qty(r.min_value)} – ${qty(r.max_value)}${u}`;
  if (r.min_value != null) return `≥ ${qty(r.min_value)}${u}`;
  if (r.max_value != null) return `≤ ${qty(r.max_value)}${u}`;
  return '';
}

export type QcResult = Detail['results'][number];
export function passOf(r: QcResult, e: ResultEdit | undefined): boolean | null {
  if (r.kind === 'check') return e ? e.passed : r.passed;
  if (Number(r.subgroup_size ?? 1) > 1) {
    if (!e) return r.passed;
    if (e.values.some((v) => v == null)) return null;
    return e.values.every((v) => inSpec(r, v as number));
  }
  const v = e ? e.measured : r.measured;
  if (v == null) return null;
  return inSpec(r, v);
}

/** Bảng chỉ tiêu kiểm: ghi giá trị đo hoặc chọn đạt; dùng chung với phiếu kiểm công đoạn, giao hàng (272). */
export function ResultsTable({ rows, edits, setEdits, readOnly: ro }: { rows: QcResult[]; edits: Record<number, ResultEdit>; setEdits: (e: Record<number, ResultEdit>) => void; readOnly: boolean }) {
  return (
    <table className="plain-table" data-testid="qc-results">
      <thead><tr><th>#</th><th>Chỉ tiêu</th><th>Phương pháp</th><th>Yêu cầu</th><th className="r">Giá trị đo</th><th>Kết quả</th><th>Ghi chú</th></tr></thead>
      <tbody>
        {rows.map((r) => {
          const e = edits[r.seq];
          const p = passOf(r, e);
          return (
            <tr key={r.seq}>
              <td>{r.seq}</td>
              <td>{r.name}</td>
              <td className="small muted">{r.method ?? ''}</td>
              <td>{r.kind === 'measure' ? limitText(r) : 'Đạt / không đạt'}</td>
              <td className="r" style={{ width: Number(r.subgroup_size ?? 1) > 1 ? Math.min(Number(r.subgroup_size), 5) * 84 : 120 }}>{r.kind !== 'measure' ? ''
                : Number(r.subgroup_size ?? 1) > 1
                  ? <SubgroupInputs r={r} e={e} disabled={ro} onChange={(values) => setEdits({ ...edits, [r.seq]: { ...e, values } })} />
                  : <MoneyInput value={e?.measured ?? null} decimals={6} disabled={ro} onChange={(v) => setEdits({ ...edits, [r.seq]: { ...e, measured: v } })} />}</td>
              <td style={{ width: 150 }}>{r.kind === 'check'
                ? <select className="inp" value={e?.passed == null ? '' : e.passed ? '1' : '0'} disabled={ro}
                    onChange={(x) => setEdits({ ...edits, [r.seq]: { ...e, passed: x.target.value === '' ? null : x.target.value === '1' } })}>
                    <option value="">— chưa ghi —</option><option value="1">Đạt</option><option value="0">Không đạt</option>
                  </select>
                : p == null ? <span className="muted">—</span> : p ? <span className="badge badge-ok">Đạt</span> : <span className="badge badge-err">Không đạt</span>}</td>
              <td><input className="inp" value={e?.note ?? ''} disabled={ro} maxLength={500} onChange={(x) => setEdits({ ...edits, [r.seq]: { ...e, note: x.target.value } })} /></td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

/** n ô giá trị đo của một nhóm con; giá trị ngoài giới hạn tô đỏ, dưới cùng là trung bình. */
function SubgroupInputs({ r, e, disabled, onChange }: { r: QcResult; e: ResultEdit | undefined; disabled: boolean; onChange: (v: (number | null)[]) => void }) {
  const n = Number(r.subgroup_size);
  const vals = e?.values?.length === n ? e.values : Array.from({ length: n }, () => null as number | null);
  const filled = vals.filter((v): v is number => v != null);
  return (
    <div data-testid={`qc-sub-${r.seq}`}>
      <div style={{ display: 'grid', gridTemplateColumns: `repeat(${Math.min(n, 5)}, 1fr)`, gap: 3 }}>
        {vals.map((v, k) => (
          <div key={k} title={`Đơn vị đo ${k + 1}`} className={v != null && !inSpec(r, v) ? 'inp-err' : undefined}>
            <MoneyInput value={v} decimals={6} disabled={disabled} onChange={(x) => onChange(vals.map((y, j) => (j === k ? x : y)))} />
          </div>
        ))}
      </div>
      <div className="small muted" style={{ marginTop: 2 }}>
        {filled.length === n ? <>Trung bình {qty(Math.round((filled.reduce((a, b) => a + b, 0) / n) * 1e6) / 1e6)}</> : `Ghi đủ ${n} giá trị (đã ghi ${filled.length})`}
      </div>
    </div>
  );
}

function InspectionDialog({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const [d, setD] = useState<Detail | null>(null);
  const [edits, setEdits] = useState<Record<number, ResultEdit>>({});
  const [head, setHead] = useState({ sample_qty: null as number | null, inspector: '', inspected_date: null as string | null, result_note: '' });
  const [defectives, setDefectives] = useState<number | null>(null);
  const [nc, setNc] = useState<DefectCounts>({ total: null, units: null, rows: [] });
  const [dec, setDec] = useState({ accepted: null as number | null, rejected: null as number | null, date: isoToday() as string | null, reason: '', serials: [] as number[] });
  const [disp, setDisp] = useState(false);
  const [files, setFiles] = useState(false);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const canEdit = can('qc.edit');
  const canApprove = can('qc.approve');
  async function load() {
    try {
      const r = await get<Detail>(`/qc/inspections/${id}`);
      setD(r);
      setEdits(Object.fromEntries(r.results.map((x) => [x.seq, editOf(x)])));
      const i = r.inspection;
      setHead({ sample_qty: i.sample_qty == null ? null : Number(i.sample_qty), inspector: i.inspector ?? '', inspected_date: i.inspected_date?.slice(0, 10) ?? null, result_note: i.result_note ?? '' });
      setDefectives(i.defectives);
      setNc(defectCountsOf({ ...i, defect_counts: r.defect_counts }));
      setDec({ accepted: Number(i.quantity), rejected: 0, date: isoToday(), reason: '', serials: [] });
    } catch (e) { toast(errorText(e), 'error'); }
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [id]);
  const i = d?.inspection;
  const pending = i?.status === 'pending';
  const failed = d ? d.results.filter((r) => passOf(r, edits[r.seq]) === false).length : 0;

  async function saveResults(silent = false) {
    if (!d) return false;
    setBusy(true); setErr('');
    try {
      const res = await put(`/qc/inspections/${id}/results`, {
        sample_qty: head.sample_qty, inspector: head.inspector || null, inspected_date: head.inspected_date, result_note: head.result_note || null, defectives, ...defectCountsBody(nc),
        results: d.results.map((r) => resultBody(r, edits[r.seq])),
      });
      warnSpc(res);
      if (!silent) toast('Đã lưu kết quả kiểm');
      await load(); onChanged();
      return true;
    } catch (e) { setErr(errorText(e)); return false; } finally { setBusy(false); }
  }
  async function decide() {
    if (!i) return;
    if (canEdit && !(await saveResults(true))) return;
    setBusy(true); setErr('');
    try {
      await post(`/qc/inspections/${id}/decide`, { accepted_qty: dec.accepted ?? 0, rejected_qty: dec.rejected ?? 0, decided_date: dec.date,
        reject_reason: dec.reason || null, rejected_serials: dec.serials });
      toast('Đã kết luận — phần đạt được giải phóng');
      await load(); onChanged();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  async function undecide() {
    if (!(await confirmDialog('Huỷ kết luận? Hàng quay lại chờ kiểm (khoá) — phần đạt đã xuất / bán thì không huỷ được.', { okText: 'Huỷ kết luận', danger: true }))) return;
    try { await post(`/qc/inspections/${id}/undecide`, {}); await load(); onChanged(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function undispose(did: number) {
    if (!(await confirmDialog('Huỷ lần xử lý này? Chứng từ đã lập bị xoá, hàng quay lại khoá không đạt.', { okText: 'Huỷ xử lý', danger: true }))) return;
    try { await del(`/qc/dispositions/${did}`); await load(); onChanged(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const setRej = (rejected: number | null) => setDec((x) => ({ ...x, rejected, accepted: i ? Number(i.quantity) - (rejected ?? 0) : x.accepted }));
  const openQty = d ? d.locations.reduce((s, l) => s + Number(l.quantity), 0) : 0;

  return (
    <Dialog title={i ? `Phiếu kiểm tra ${i.insp_no} — ${i.item_code} ${i.item_name}` : 'Phiếu kiểm tra'} onClose={onClose} width={1100}
      footer={i && (
        <>
          <button className="btn" onClick={() => setFiles(true)}><Paperclip size={14} /> Biên bản, tệp ({d?.attachments ?? 0})</button>
          <span className="grow" />
          {pending && canEdit && <button className="btn" disabled={busy} data-testid="qc-save" onClick={() => void saveResults()}><Save size={14} /> Lưu kết quả</button>}
          {!pending && canApprove && d && d.dispositions.length === 0 && <button className="btn" onClick={undecide}><Undo2 size={14} /> Huỷ kết luận</button>}
          {!pending && canEdit && Number(i.rejected_qty ?? 0) > 0 && <button className="btn" onClick={() => drillTo('inventory/ncr', { prefill: { inspectionId: id } })}><FileWarning size={14} /> Lập phiếu không phù hợp</button>}
          {!pending && canApprove && openQty > 0 && <button className="btn btn-primary" data-testid="qc-dispose" onClick={() => setDisp(true)}>Xử lý hàng không đạt</button>}
          <button className="btn" onClick={onClose}>Đóng cửa sổ</button>
        </>
      )}>
      {!d || !i ? <div className="muted pad">Đang tải…</div> : (
        <>
          {err && <div className="form-error" style={{ marginBottom: 8 }}>{err}</div>}
          <div className="form-grid" style={{ marginBottom: 10 }} data-testid="qc-head">
            <div className="fld"><span>Tình trạng</span><div><StatusBadge r={{ status: i.status, rejected_qty: i.rejected_qty, rejected_open: openQty }} /></div></div>
            <div className="fld"><span>Phiếu nhập</span><div>
              <button type="button" className="link-btn" onClick={() => openVoucher(i.voucher_type, i.voucher_id)}>{i.voucher_type} {i.voucher_no}</button> dòng {i.line_no}
              {' '}· {fmtDate(i.receipt_date)} · {d.source_name}</div></div>
            <div className="fld"><span>Đối tượng</span><div>{i.partner_code ? `${i.partner_code} ${i.partner_name}` : <span className="muted">—</span>}</div></div>
            <div className="fld"><span>Số lượng nhập</span><div><b>{qty(i.quantity)}</b> {i.unit} · kho {i.warehouse_code}{i.bin_code ? ` / ${i.bin_code}` : ''}
              {i.unit_cost != null && <span className="muted small"> · đơn giá nhập {fmtMoney(i.unit_cost)}</span>}</div></div>
            <div className="fld"><span>Lô / hạn dùng</span><div>{i.lot_no || i.expiry_date ? `${i.lot_no ?? ''}${i.expiry_date ? ` · HSD ${fmtDate(i.expiry_date)}` : ''}` : <span className="muted">—</span>}</div></div>
            <div className="fld"><span>Kế hoạch kiểm</span><div>{i.plan_code ? `${i.plan_code} ${i.plan_name}` : <span className="muted">Không có — chỉ kết luận số lượng</span>}
              {i.sampling && <div className="muted small">Lấy mẫu: {i.sampling}</div>}</div></div>
          </div>

          <div className="panel-title">Kết quả kiểm</div>
          <AqlBlock d={{ ...(i as unknown as AqlFields), sample_qty: head.sample_qty }} defectives={defectives} onDefectives={setDefectives} disabled={!pending || !canEdit} />
          <DefectCountBlock d={{ ...i, sample_qty: head.sample_qty }} value={nc} onChange={setNc} disabled={!pending || !canEdit} />
          <div className="form-grid" style={{ marginBottom: 8 }}>
            <label className="fld"><span>Cỡ mẫu</span><MoneyInput value={head.sample_qty} decimals={3} disabled={!pending || !canEdit} onChange={(v) => setHead({ ...head, sample_qty: v })} /></label>
            <label className="fld"><span>Người kiểm</span><input className="inp" value={head.inspector} maxLength={150} disabled={!pending || !canEdit} onChange={(e) => setHead({ ...head, inspector: e.target.value })} /></label>
            <label className="fld"><span>Ngày kiểm</span><DateInput value={head.inspected_date} disabled={!pending || !canEdit} onChange={(v) => setHead({ ...head, inspected_date: v })} /></label>
            <label className="fld span3"><span>Nhận xét</span><input className="inp" value={head.result_note} maxLength={1000} disabled={!pending || !canEdit} onChange={(e) => setHead({ ...head, result_note: e.target.value })} /></label>
          </div>
          {d.results.length > 0 && (
            <ResultsTable rows={d.results} edits={edits} setEdits={setEdits} readOnly={!pending || !canEdit} />
          )}
          {failed > 0 && pending && <div className="check-strip warn" style={{ marginTop: 6 }}>{failed} chỉ tiêu không đạt — kết luận số không đạt và lý do (hoặc nhận đạt nếu đơn vị chấp nhận sai lệch).</div>}

          <div className="panel-title" style={{ marginTop: 12 }}>Kết luận</div>
          {pending ? (canApprove ? (
            <>
              <div className="form-grid" data-testid="qc-decide-form">
                <label className="fld"><span>Số đạt (giải phóng)</span><MoneyInput value={dec.accepted} decimals={3} onChange={(v) => setDec({ ...dec, accepted: v, rejected: Number(i.quantity) - (v ?? 0) })} /></label>
                <label className="fld"><span>Số không đạt (khoá tiếp)</span><MoneyInput value={dec.rejected} decimals={3} onChange={setRej} /></label>
                <label className="fld"><span>Ngày kết luận</span><DateInput value={dec.date} onChange={(v) => setDec({ ...dec, date: v })} /></label>
                <label className="fld span3"><span>Lý do không đạt</span><input className="inp" value={dec.reason} maxLength={1000} onChange={(e) => setDec({ ...dec, reason: e.target.value })} /></label>
              </div>
              {i.track_serial && Number(dec.rejected ?? 0) > 0 && (
                <div style={{ margin: '6px 0' }}>
                  <div className="muted small">Chọn serial không đạt ({dec.serials.length}/{qty(dec.rejected)}):</div>
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8 }}>
                    {d.line_serials.map((s) => (
                      <label key={s.id} className="fld-check"><input type="checkbox" checked={dec.serials.includes(s.id)}
                        onChange={(e) => setDec({ ...dec, serials: e.target.checked ? [...dec.serials, s.id] : dec.serials.filter((x) => x !== s.id) })} /> {s.serial_no}</label>
                    ))}
                  </div>
                </div>
              )}
              <button className="btn btn-primary" disabled={busy} data-testid="qc-decide" onClick={decide}><CheckCircle2 size={14} /> Kết luận</button>
            </>
          ) : <div className="muted">Chưa kết luận.</div>) : (
            <div className="form-grid">
              <div className="fld"><span>Đạt</span><div><b>{qty(i.accepted_qty)}</b></div></div>
              <div className="fld"><span>Không đạt</span><div><b>{qty(i.rejected_qty)}</b>{i.reject_reason ? ` — ${i.reject_reason}` : ''}</div></div>
              <div className="fld"><span>Ngày kết luận</span><div>{fmtDate(i.decided_date)} <span className="muted small">{i.decided_by ?? ''}</span></div></div>
              {i.track_serial && d.line_serials.some((s) => s.rejected) && (
                <div className="fld span3"><span>Serial không đạt</span><div>{d.line_serials.filter((s) => s.rejected).map((s) => s.serial_no).join(', ')}</div></div>
              )}
            </div>
          )}

          {!pending && (
            <>
              <div className="panel-title" style={{ marginTop: 12 }}>Xử lý hàng không đạt</div>
              {d.locations.length > 0
                ? <div className="check-strip warn">Còn khoá: {d.locations.map((l) => `${qty(l.quantity)} ở ${l.warehouse_code}${l.bin_code ? ` / ${l.bin_code}` : ''}`).join('; ')}</div>
                : Number(i.rejected_qty ?? 0) > 0 && <div className="check-strip ok">Đã xử lý hết hàng không đạt.</div>}
              {d.dispositions.length > 0 && (
                <table className="plain-table" data-testid="qc-dispositions" style={{ marginTop: 6 }}>
                  <thead><tr><th>Ngày</th><th>Cách xử lý</th><th className="r">Số lượng</th><th>Từ</th><th>Đến / TK</th><th className="r">Giảm giá</th><th>Chứng từ</th><th>Lý do</th><th /></tr></thead>
                  <tbody>
                    {d.dispositions.map((x) => (
                      <tr key={x.id}>
                        <td>{fmtDate(x.disp_date)}</td>
                        <td>{KIND[x.kind] ?? x.kind}{x.serials ? <div className="muted small">{x.serials}</div> : null}</td>
                        <td className="r">{qty(x.quantity)}</td>
                        <td>{x.from_warehouse_code}{x.from_bin_code ? ` / ${x.from_bin_code}` : ''}</td>
                        <td>{x.to_warehouse_code ? `${x.to_warehouse_code}${x.to_bin_code ? ` / ${x.to_bin_code}` : ''}` : x.to_item_code ? `→ ${x.to_item_code} ${x.to_item_name ?? ''}` : x.account ? `Nợ ${x.account}` : ''}</td>
                        <td className="r">{Number(x.amount) ? `${fmtMoney(x.amount)} (${Number(x.vat_rate)}%)` : ''}</td>
                        <td>{x.voucher_id ? <button type="button" className="link-btn" onClick={() => openVoucher(x.voucher_type, x.voucher_id)}>{x.voucher_type} {x.voucher_no}</button> : !x.assembly_order_id && <span className="muted">—</span>}
                          {x.production_order_id && <div className="small">lệnh <button type="button" className="link-btn" onClick={() => drillTo('costing/production-orders', { open: x.production_order_id })}>{x.production_order_code}</button></div>}
                          {x.assembly_order_id && <div className="small">lệnh lắp ráp <button type="button" className="link-btn" onClick={() => drillTo('inventory/assembly', {})}>{x.assembly_order_no}</button></div>}
                          {x.compensation_voucher_id && <div className="small">bồi thường <button type="button" className="link-btn" onClick={() => openVoucher('PK', x.compensation_voucher_id)}>PK {x.compensation_voucher_no}</button> {fmtMoney(x.compensation_amount ?? 0)}</div>}</td>
                        <td className="small">{x.reason ?? ''}</td>
                        <td>{canApprove && <button className="btn btn-sm" title="Huỷ xử lý" onClick={() => undispose(x.id)}><RotateCcw size={13} /></button>}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </>
          )}
        </>
      )}
      {disp && d && <DisposeDialog d={d} onClose={() => setDisp(false)} onDone={() => { setDisp(false); void load(); onChanged(); }} />}
      {files && i && (
        <Dialog title={`Biên bản, tệp — phiếu kiểm tra ${i.insp_no}`} onClose={() => { setFiles(false); void load(); }} width={760}
          footer={<button className="btn" onClick={() => { setFiles(false); void load(); }}>Đóng</button>}>
          <AttachmentPanel voucherId={i.id} owner="qc" />
        </Dialog>
      )}
    </Dialog>
  );
}

function DisposeDialog({ d, onClose, onDone }: { d: Detail; onClose: () => void; onDone: () => void }) {
  const i = d.inspection;
  const warehouses = useCatalog('warehouses');
  const bins = useCatalog('warehouse-bins');
  const accounts = useCatalog('accounts');
  const items = useCatalog('items');
  const [kind, setKind] = useState(d.kinds[0]?.kind ?? 'scrap');
  const [toItem, setToItem] = useState<number | null>(null);
  const [comps, setComps] = useState<CompLine[]>([]);
  const [loc, setLoc] = useState(0);
  const l = d.locations[loc];
  const [f, setF] = useState({
    date: isoToday() as string | null, quantity: Number(l?.quantity ?? 0) as number | null, to_wh: null as number | null, to_bin: null as number | null,
    account: null as string | null, amount: null as number | null, vat_rate: 10 as number | null, inv_series: '', inv_no: '', inv_date: null as string | null,
    reason: '', serials: [] as number[],
  });
  const [setup, setSetup] = useState<ReworkSetup>({ seqs: [], materials: [] });
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const set = (p: Partial<typeof f>) => setF((x) => ({ ...x, ...p }));
  const accOpts = useMemo(() => accounts.filter((a) => a.is_detail && a.is_active).map((a) => ({ value: a.code, label: `${a.code} — ${a.name}`, code: a.code })), [accounts]);
  const whOpts = useMemo(() => warehouses.filter((w) => w.is_active).map((w) => ({ value: String(w.id), label: `${w.code} — ${w.name}`, code: w.code })), [warehouses]);
  const binOpts = useMemo(() => bins.filter((b) => b.is_active && b.warehouse_id === f.to_wh).map((b) => ({ value: String(b.id), label: b.code, code: b.code })), [bins, f.to_wh]);
  // Hạ cấp: mã hàng tồn kho khác, cùng đơn vị tính (giữ số lượng).
  const fromUnit = items.find((x) => x.id === i.item_id)?.unit;
  const itemOpts = useMemo(() => items.filter((x) => x.is_active && x.item_type !== 'service' && x.id !== i.item_id && x.unit === fromUnit)
    .map((x) => ({ value: String(x.id), label: `${x.code} — ${x.name}`, code: x.code })), [items, i.item_id, fromUnit]);
  async function save() {
    if (!l) return;
    setBusy(true); setErr('');
    try {
      const r = await post<{ voucher: string | null }>(`/qc/inspections/${i.id}/dispositions`, {
        kind, date: f.date, quantity: f.quantity ?? 0, from_warehouse_id: l.warehouse_id, from_bin_id: l.bin_id,
        to_warehouse_id: kind === 'transfer' ? f.to_wh : null, to_bin_id: kind === 'transfer' ? f.to_bin : null,
        account: kind === 'scrap' || kind === 'rework' ? f.account : null, rework: kind === 'rework' ? reworkBody(setup) : null, amount: kind === 'concession' ? f.amount ?? 0 : null,
        vat_rate: kind === 'concession' && (f.amount ?? 0) > 0 ? f.vat_rate : null,
        invoice_series: f.inv_series || null, invoice_no: f.inv_no || null, invoice_date: f.inv_date, reason: f.reason || null,
        serials: i.track_serial ? f.serials : null,
        to_item_id: kind === 'downgrade' ? toItem : null, compensations: kind === 'scrap' ? compBody(comps) : null,
      });
      toast(r.voucher ? `Đã xử lý — lập ${r.voucher}` : 'Đã xử lý');
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const supplierDoc = kind === 'return' || (kind === 'concession' && (f.amount ?? 0) > 0);
  return (
    <Dialog title={`Xử lý hàng không đạt — ${i.insp_no} ${i.item_code}`} onClose={onClose} width={760}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} data-testid="qc-dispose-save" onClick={save}>Xử lý</button></>}>
      {err && <div className="form-error" style={{ marginBottom: 8 }}>{err}</div>}
      <div className="form-grid">
        <label className="fld"><span>Cách xử lý</span>
          <select className="inp" data-testid="qc-kind" value={kind} onChange={(e) => setKind(e.target.value)}>
            {d.kinds.map((k) => <option key={k.kind} value={k.kind}>{k.name}</option>)}
          </select></label>
        <label className="fld"><span>Hàng đang ở</span>
          <select className="inp" value={loc} onChange={(e) => { const n = Number(e.target.value); setLoc(n); set({ quantity: Number(d.locations[n]?.quantity ?? 0), serials: [] }); }}>
            {d.locations.map((x, k) => <option key={k} value={k}>{x.warehouse_code}{x.bin_code ? ` / ${x.bin_code}` : ''} — còn {qty(x.quantity)}</option>)}
          </select></label>
        <label className="fld"><span>Ngày xử lý</span><DateInput value={f.date} onChange={(v) => set({ date: v })} /></label>
        <label className="fld"><span>Số lượng</span><MoneyInput value={f.quantity} decimals={3} onChange={(v) => set({ quantity: v })} /></label>
        {(kind === 'scrap' || kind === 'rework') && <label className="fld span2"><span>{kind === 'rework' ? 'TK chi phí ghi Nợ (thường là 621)' : 'TK ghi Nợ (chi phí / thiệt hại)'}<i className="req">*</i></span>
          <Combo id="qc-account" value={f.account} options={accOpts} dropdownWidth={380} onChange={(v) => set({ account: v })} /></label>}
        {kind === 'downgrade' && <label className="fld span2"><span>Mặt hàng hạ cấp (cùng đơn vị tính {fromUnit ?? ''})<i className="req">*</i></span>
          <Combo id="qc-to-item" value={toItem ? String(toItem) : null} options={itemOpts} dropdownWidth={420} onChange={(v) => setToItem(v ? Number(v) : null)} /></label>}
        {kind === 'transfer' && <>
          <label className="fld"><span>Kho hàng lỗi đến<i className="req">*</i></span>
            <Combo id="qc-to-wh" value={f.to_wh ? String(f.to_wh) : null} options={whOpts} dropdownWidth={320} onChange={(v) => set({ to_wh: v ? Number(v) : null, to_bin: null })} /></label>
          <label className="fld"><span>Vị trí đến</span>
            <Combo value={f.to_bin ? String(f.to_bin) : null} options={binOpts} allowClear onChange={(v) => set({ to_bin: v ? Number(v) : null })} /></label>
        </>}
        {kind === 'concession' && d.discount_allowed && <>
          <label className="fld"><span>Giảm giá hàng mua (trước thuế)</span><MoneyInput value={f.amount} onChange={(v) => set({ amount: v })} /></label>
          <label className="fld"><span>Thuế suất GTGT (%)</span><MoneyInput value={f.vat_rate} decimals={2} onChange={(v) => set({ vat_rate: v })} /></label>
        </>}
        {supplierDoc && <>
          <label className="fld"><span>Ký hiệu HĐ NCC</span><input className="inp" value={f.inv_series} maxLength={20} onChange={(e) => set({ inv_series: e.target.value })} /></label>
          <label className="fld"><span>Số HĐ NCC</span><input className="inp" value={f.inv_no} maxLength={20} onChange={(e) => set({ inv_no: e.target.value })} /></label>
          <label className="fld"><span>Ngày HĐ</span><DateInput value={f.inv_date} onChange={(v) => set({ inv_date: v })} /></label>
        </>}
        <label className="fld span3"><span>Lý do / ghi chú</span><input className="inp" value={f.reason} maxLength={500} onChange={(e) => set({ reason: e.target.value })} /></label>
      </div>
      {i.track_serial && l && (
        <div style={{ marginTop: 8 }}>
          <div className="muted small">Serial ({f.serials.length}/{qty(f.quantity)}):</div>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8 }}>
            {l.serials.map((s) => (
              <label key={s.id} className="fld-check"><input type="checkbox" checked={f.serials.includes(s.id)}
                onChange={(e) => set({ serials: e.target.checked ? [...f.serials, s.id] : f.serials.filter((x) => x !== s.id) })} /> {s.serial_no}</label>
            ))}
          </div>
        </div>
      )}
      {kind === 'rework' && <ReworkSetupFields itemId={i.item_id} orderId={null} value={setup} onChange={setSetup} />}
      {kind === 'scrap' && <CompensationLines value={comps} onChange={setComps} credit={f.account ? `TK ${f.account}` : 'TK ghi Nợ ở trên'} />}
      <div className="muted small" style={{ marginTop: 10 }}>
        {kind === 'return' && (i.voucher_type === 'MH'
          ? 'Lập phiếu trả lại hàng mua (TM) theo dòng hoá đơn mua: đơn giá, chiết khấu, thuế suất như hoá đơn — Nợ 331 / Có TK kho, giảm thuế đầu vào.'
          : 'Lập phiếu trả lại hàng mua (TM) theo đơn giá phiếu nhập, không thuế, TK đối ứng như phiếu nhập.')}
        {kind === 'concession' && 'Giải phóng số lượng này để dùng / bán. Có giảm giá: lập chứng từ giảm giá hàng mua (CP) — giảm hết giá trị kho (hàng còn khoá tới ngày xử lý), giảm thuế đầu vào.'}
        {kind === 'rework' && 'Lập lệnh làm lại và phiếu xuất hàng lỗi vào lệnh, đã ghi sổ. Làm xong báo hoàn thành ở lệnh đó.'}
        {kind === 'scrap' && 'Lập phiếu xuất kho (XK) đã ghi sổ: Nợ TK chọn / Có TK kho theo giá xuất. Có người bồi thường: lập thêm phiếu kế toán (PK) Nợ 1388 / 334 / Có TK chọn, tổng không quá giá trị xuất.'}
        {kind === 'downgrade' && 'Lập lệnh lắp ráp đã thực hiện: xuất mã không đạt (Nợ 154) và nhập mã hạ cấp cùng số lượng (Có 154) đúng bằng giá trị đã xuất — giữ giá gốc; giảm giá trị (nếu có) do lập dự phòng giảm giá hàng tồn kho.'}
        {kind === 'transfer' && 'Lập phiếu chuyển kho (CK) sang kho hàng lỗi — hàng vẫn khoá ở kho đến, xử lý tiếp từ đó.'}
        {' '}Chứng từ lập ra chỉ huỷ bằng "Huỷ xử lý".
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- kế hoạch kiểm

type PlanRow = {
  id: number; code: string; name: string; item_id: number | null; item_code: string | null; item_name: string | null; group_id: number | null;
  group_code: string | null; group_name: string | null; sampling: string | null; note: string | null; is_active: boolean; usage: string; criteria_count: number; used_count: number;
};
type CritForm = { name: string; kind: 'check' | 'measure'; unit: string; min_value: number | null; max_value: number | null; method: string; subgroup_size: number };
const emptyCrit = (): CritForm => ({ name: '', kind: 'check', unit: '', min_value: null, max_value: null, method: '', subgroup_size: 1 });

function PlanList() {
  const [rows, setRows] = useState<PlanRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [edit, setEdit] = useState<{ id: number | null } | null>(null);
  function load() {
    setLoading(true);
    get<PlanRow[]>('/qc/plans').then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  useEffect(load, []);
  const columns = useMemo<Column<PlanRow>[]>(() => [
    { key: 'code', title: 'Mã', width: 100, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Tên kế hoạch', width: 220 },
    { key: 'scope', title: 'Áp cho', width: 240, value: (r) => (r.item_code ? `Mặt hàng ${r.item_code} ${r.item_name}` : `Nhóm ${r.group_code} ${r.group_name}`) },
    { key: 'criteria_count', title: 'Số chỉ tiêu', type: 'number', width: 84 },
    { key: 'sampling', title: 'Lấy mẫu', width: 200 },
    { key: 'usage', title: 'Dùng khi', width: 130, value: (r) => USAGE[r.usage] },
    { key: 'is_active', title: 'Đang dùng', width: 84, align: 'center', value: (r) => (r.is_active ? 'Có' : 'Ngừng') },
    { key: 'used_count', title: 'Phiếu đã dùng', type: 'number', width: 96 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <span className="grow" />
        {can('qc.edit') && <button className="btn btn-primary" data-testid="qc-plan-add" onClick={() => setEdit({ id: null })}><Plus size={14} /> Thêm kế hoạch kiểm</button>}
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Kế hoạch kiểm theo mặt hàng (ưu tiên) hoặc nhóm hàng: chỉ tiêu định tính (đạt / không đạt) hoặc định lượng (giới hạn dưới / trên — phần mềm tự xét đạt).
        Phiếu kiểm chụp chỉ tiêu lúc lập; sửa kế hoạch không đổi phiếu đã lập.
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setEdit({ id: r.id })} storageKey="qc-plans"
        exportName="Ke hoach kiem tra chat luong" emptyText="Chưa có kế hoạch kiểm" />
      {edit && <PlanEditor id={edit.id} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </>
  );
}

function PlanEditor({ id, onClose, onSaved }: { id: number | null; onClose: () => void; onSaved: () => void }) {
  const items = useCatalog('items');
  const groups = useCatalog('item-groups');
  const [f, setF] = useState({ code: '', name: '', scope: 'item' as 'item' | 'group' | 'any', item_id: null as number | null, group_id: null as number | null,
    sampling: '', note: '', is_active: true, usage: 'receipt', aql: '', inspection_level: 'II', switching: true, count_defects: false, defect_unit: '' });
  const [crit, setCrit] = useState<CritForm[]>([emptyCrit()]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const canEdit = can('qc.edit');
  useEffect(() => {
    if (id == null) return;
    get<{ plan: { code: string; name: string; item_id: number | null; group_id: number | null; sampling: string | null; note: string | null; is_active: boolean; usage: string; aql: number | null; inspection_level: string | null; switching: boolean; count_defects: boolean; defect_unit: string | null };
      criteria: { name: string; kind: 'check' | 'measure'; unit: string | null; min_value: number | null; max_value: number | null; method: string | null; subgroup_size: number }[] }>(`/qc/plans/${id}`)
      .then((r) => {
        setF({ code: r.plan.code, name: r.plan.name, scope: r.plan.item_id ? 'item' : r.plan.group_id ? 'group' : 'any', usage: r.plan.usage, item_id: r.plan.item_id, group_id: r.plan.group_id,
          sampling: r.plan.sampling ?? '', note: r.plan.note ?? '', is_active: r.plan.is_active,
          aql: r.plan.aql == null ? '' : AQLS.find((a) => Number(a) === Number(r.plan.aql)) ?? '', inspection_level: r.plan.inspection_level ?? 'II', switching: r.plan.switching,
          count_defects: r.plan.count_defects, defect_unit: r.plan.defect_unit ?? '' });
        setCrit(r.criteria.map((c) => ({ name: c.name, kind: c.kind, unit: c.unit ?? '', min_value: c.min_value == null ? null : Number(c.min_value),
          max_value: c.max_value == null ? null : Number(c.max_value), method: c.method ?? '', subgroup_size: Number(c.subgroup_size ?? 1) })));
      }, (e) => toast(errorText(e), 'error'));
  }, [id]);
  const set = (p: Partial<typeof f>) => setF((x) => ({ ...x, ...p }));
  const setC = (k: number, p: Partial<CritForm>) => setCrit((xs) => xs.map((x, j) => (j === k ? { ...x, ...p } : x)));
  const itemOpts = useMemo(() => items.filter((x) => x.is_active && x.item_type !== 'service').map((x) => ({ value: String(x.id), label: `${x.code} — ${x.name}`, code: x.code })), [items]);
  const groupOpts = useMemo(() => groups.filter((x) => x.is_active).map((x) => ({ value: String(x.id), label: `${x.code} — ${x.name}`, code: x.code })), [groups]);
  async function save() {
    setBusy(true); setErr('');
    try {
      const body = { code: f.code, name: f.name, item_id: f.scope === 'item' ? f.item_id : null, group_id: f.scope === 'group' ? f.group_id : null,
        sampling: f.sampling || null, note: f.note || null, is_active: f.is_active, usage: f.usage, aql: f.aql ? Number(f.aql) : null, inspection_level: f.aql ? f.inspection_level : null, switching: f.switching,
        count_defects: f.count_defects, defect_unit: f.count_defects ? f.defect_unit.trim() || null : null,
        criteria: crit.map((c) => ({ name: c.name, kind: c.kind, unit: c.kind === 'measure' ? c.unit || null : null,
          min_value: c.kind === 'measure' ? c.min_value : null, max_value: c.kind === 'measure' ? c.max_value : null, method: c.method || null,
          subgroup_size: c.kind === 'measure' ? c.subgroup_size : 1 })) };
      if (id == null) await post('/qc/plans', body); else await put(`/qc/plans/${id}`, body);
      toast('Đã lưu kế hoạch kiểm');
      onSaved();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  async function remove() {
    if (id == null || !(await confirmDialog('Xoá kế hoạch kiểm? Phiếu kiểm đã lập giữ nguyên chỉ tiêu đã chụp.', { okText: 'Xoá', danger: true }))) return;
    try { await del(`/qc/plans/${id}`); onSaved(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <Dialog title={id == null ? 'Thêm kế hoạch kiểm' : `Kế hoạch kiểm ${f.code}`} onClose={onClose} width={960}
      footer={<>
        {id != null && canEdit && <button className="btn" onClick={remove}><Trash2 size={14} /> Xoá</button>}
        <span className="grow" />
        <button className="btn" onClick={onClose}>Huỷ</button>
        {canEdit && <button className="btn btn-primary" disabled={busy} data-testid="qc-plan-save" onClick={save}><Pencil size={14} /> Lưu</button>}
      </>}>
      {err && <div className="form-error" style={{ marginBottom: 8 }}>{err}</div>}
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => set({ code: e.target.value })} /></label>
        <label className="fld span2"><span>Tên<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => set({ name: e.target.value })} /></label>
        <label className="fld"><span>Dùng khi</span>
          <select className="inp" value={f.usage} data-testid="qc-plan-usage" onChange={(e) => set({ usage: e.target.value, scope: e.target.value !== 'operation' && f.scope === 'any' ? 'item' : f.scope })}>
            {Object.entries(USAGE).map(([k, t]) => <option key={k} value={k}>{t}</option>)}
          </select></label>
        <label className="fld"><span>Áp cho</span>
          <select className="inp" value={f.scope} onChange={(e) => set({ scope: e.target.value as 'item' | 'group' | 'any' })}>
            <option value="item">Một mặt hàng</option><option value="group">Một nhóm hàng</option>{f.usage === 'operation' && <option value="any">Mọi mặt hàng</option>}
          </select></label>
        {f.scope === 'any' ? null : f.scope === 'item'
          ? <label className="fld span2"><span>Mặt hàng<i className="req">*</i></span><Combo id="qc-plan-item" value={f.item_id ? String(f.item_id) : null} options={itemOpts} dropdownWidth={380} onChange={(v) => set({ item_id: v ? Number(v) : null })} /></label>
          : <label className="fld span2"><span>Nhóm hàng<i className="req">*</i></span><Combo id="qc-plan-group" value={f.group_id ? String(f.group_id) : null} options={groupOpts} dropdownWidth={380} onChange={(v) => set({ group_id: v ? Number(v) : null })} /></label>}
        <label className="fld"><span>AQL (% không phù hợp)</span><select className="inp" value={f.aql} onChange={(e) => set({ aql: e.target.value })} data-testid="qc-plan-aql">
          <option value="">Không lấy mẫu theo AQL</option>{AQLS.map((a) => <option key={a} value={a}>{a.replace('.', ',')}</option>)}</select></label>
        {f.aql && <label className="fld"><span>Mức kiểm</span><select className="inp" value={f.inspection_level} onChange={(e) => set({ inspection_level: e.target.value })} data-testid="qc-plan-level">
          {LEVELS.map((l) => <option key={l} value={l}>{l}{l === 'II' ? ' (thường dùng)' : ''}</option>)}</select></label>}
        {f.aql && <label className="fld fld-check"><input type="checkbox" checked={f.switching} onChange={(e) => set({ switching: e.target.checked })} /> Chuyển đổi thường, ngặt, giảm theo kết quả các lô</label>}
        <label className="fld fld-check" title="Đếm mọi khuyết tật tìm thấy trong mẫu (một đơn vị có thể có nhiều), theo loại — để vẽ biểu đồ kiểm soát c / u"><input type="checkbox" checked={f.count_defects} onChange={(e) => set({ count_defects: e.target.checked })} data-testid="qc-plan-count" /> Ghi số khuyết tật (biểu đồ c / u)</label>
        {f.count_defects && <label className="fld"><span>Đơn vị kiểm</span><input className="inp" value={f.defect_unit} maxLength={30} placeholder="VD: tấm, m², cuộn — trống: đơn vị" onChange={(e) => set({ defect_unit: e.target.value })} data-testid="qc-plan-unit" /></label>}
        <label className="fld span2"><span>Cách lấy mẫu</span><input className="inp" value={f.sampling} maxLength={500} placeholder="VD: 5 mẫu / lô, TCVN…" onChange={(e) => set({ sampling: e.target.value })} /></label>
        <label className="fld fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => set({ is_active: e.target.checked })} /> Đang dùng</label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={1000} onChange={(e) => set({ note: e.target.value })} /></label>
      </div>
      <div className="panel-title" style={{ marginTop: 10 }}>Chỉ tiêu kiểm</div>
      <table className="plain-table" data-testid="qc-plan-criteria">
        <thead><tr><th>#</th><th>Tên chỉ tiêu</th><th>Loại</th><th>Đơn vị đo</th><th className="r">Giới hạn dưới</th><th className="r">Giới hạn trên</th><th className="r" title="Số đơn vị đo mỗi lần kiểm — dùng cho biểu đồ kiểm soát">Cỡ nhóm con</th><th>Phương pháp</th><th /></tr></thead>
        <tbody>
          {crit.map((c, k) => (
            <tr key={k}>
              <td>{k + 1}</td>
              <td><input className="inp" value={c.name} maxLength={200} onChange={(e) => setC(k, { name: e.target.value })} /></td>
              <td style={{ width: 120 }}><select className="inp" value={c.kind} onChange={(e) => setC(k, { kind: e.target.value as CritForm['kind'] })}>
                <option value="check">Định tính</option><option value="measure">Định lượng</option></select></td>
              <td style={{ width: 90 }}><input className="inp" value={c.unit} maxLength={30} disabled={c.kind !== 'measure'} onChange={(e) => setC(k, { unit: e.target.value })} /></td>
              <td style={{ width: 110 }}><MoneyInput value={c.min_value} decimals={6} disabled={c.kind !== 'measure'} onChange={(v) => setC(k, { min_value: v })} /></td>
              <td style={{ width: 110 }}><MoneyInput value={c.max_value} decimals={6} disabled={c.kind !== 'measure'} onChange={(v) => setC(k, { max_value: v })} /></td>
              <td style={{ width: 84 }}><input className="inp r" type="number" min={1} max={25} step={1} data-testid={`qc-crit-n-${k}`} value={c.kind === 'measure' ? c.subgroup_size : 1} disabled={c.kind !== 'measure'}
                onChange={(e) => setC(k, { subgroup_size: Math.max(1, Math.min(25, Math.round(Number(e.target.value) || 1))) })} /></td>
              <td><input className="inp" value={c.method} maxLength={500} onChange={(e) => setC(k, { method: e.target.value })} /></td>
              <td><button className="btn btn-sm" title="Bỏ dòng" onClick={() => setCrit((xs) => xs.filter((_, j) => j !== k))}><Trash2 size={13} /></button></td>
            </tr>
          ))}
        </tbody>
      </table>
      <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => setCrit((xs) => [...xs, emptyCrit()])}>
        <Plus size={13} /> Thêm chỉ tiêu</button>
    </Dialog>
  );
}

// ---------------------------------------------------------------- báo cáo

type HoldRow = {
  item_id: number; item_code: string; item_name: string; unit: string; warehouse_id: number; warehouse_code: string; warehouse_name: string;
  pending_qty: number | null; rejected_qty: number | null; pending_value: number | null; rejected_value: number | null; inspections: number;
};

function HoldStock() {
  const [date, setDate] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<HoldRow[]>([]);
  const [loading, setLoading] = useState(false);
  function load() {
    setLoading(true);
    get<{ rows: HoldRow[] }>('/qc/stock', { date: date ?? undefined }).then((r) => setRows(r.rows), (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [date]);
  const columns = useMemo<Column<HoldRow>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 220 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'warehouse_code', title: 'Kho', width: 80 },
    { key: 'pending_qty', title: 'SL chờ kiểm', type: 'number', width: 100 },
    { key: 'pending_value', title: 'Giá trị chờ kiểm', type: 'money', width: 130, total: true },
    { key: 'rejected_qty', title: 'SL không đạt chưa xử lý', type: 'number', width: 120 },
    { key: 'rejected_value', title: 'Giá trị không đạt', type: 'money', width: 130, total: true },
    { key: 'inspections', title: 'Số phiếu', type: 'number', width: 76 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <span className="muted small">Đến ngày</span><DateInput value={date} onChange={setDate} />
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">Hàng đang khoá (không xuất / bán được) theo kho, giá trị theo đơn giá nhập của dòng nhập. Tồn kho trên sổ vẫn gồm số này.</div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => `${r.item_id}-${r.warehouse_id}`} loading={loading} storageKey="qc-hold-stock"
        exportName="Ton cho kiem khong dat" emptyText="Không có hàng đang khoá" />
    </>
  );
}

type RateRow = { partner_id: number; partner_code: string; partner_name: string; inspections: number; rejected_inspections: number; inspected_value: number;
  rejected_value: number; reject_rate: number | null };

function SupplierRates() {
  const [from, setFrom] = useState<string | null>(`${new Date().getFullYear()}-01-01`);
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<RateRow[]>([]);
  const [loading, setLoading] = useState(false);
  function load() {
    setLoading(true);
    get<{ rows: RateRow[] }>('/qc/suppliers', { from: from ?? undefined, to: to ?? undefined })
      .then((r) => setRows(r.rows), (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [from, to]);
  const columns = useMemo<Column<RateRow>[]>(() => [
    { key: 'partner_code', title: 'Mã NCC', width: 90 },
    { key: 'partner_name', title: 'Nhà cung cấp', width: 240 },
    { key: 'inspections', title: 'Số phiếu kiểm', type: 'number', width: 100, total: true },
    { key: 'rejected_inspections', title: 'Phiếu có hàng không đạt', type: 'number', width: 120, total: true },
    { key: 'inspected_value', title: 'Giá trị kiểm', type: 'money', width: 130, total: true },
    { key: 'rejected_value', title: 'Giá trị không đạt', type: 'money', width: 130, total: true },
    { key: 'reject_rate', title: 'Tỷ lệ không đạt (%)', type: 'number', width: 110 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <span className="muted small">Kết luận từ</span><DateInput value={from} onChange={setFrom} />
        <span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Phiếu kiểm hàng mua của nhà cung cấp (hoá đơn mua, nhập kho từ NCC) kết luận trong kỳ, theo giá trị nhập. Đưa vào Đánh giá nhà cung cấp bằng tiêu chí
        "Kiểm tra khi nhập" (đặt trọng số ở màn đánh giá).
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.partner_id} loading={loading} storageKey="qc-supplier-rates"
        exportName="Ty le khong dat theo NCC" emptyText="Chưa có phiếu kiểm kết luận trong kỳ" />
    </>
  );
}
