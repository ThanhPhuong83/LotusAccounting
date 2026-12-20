import { Fragment, useEffect, useMemo, useState } from 'react';
import { CalendarClock, CheckCircle2, ClipboardCheck, Hammer, Pencil, Plus, RefreshCw, RotateCcw, Settings, Shuffle, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { BoardTab, SCHEDULE_ORDERS } from './ScheduleBoard';
import { OvertimeTab } from './OvertimeTab';
import { SetupMatrixTab, useSetupGroups } from './SetupMatrixTab';
import { PlantFilter, usePlants } from '../../lib/plants';
import { moduleOn } from '../../lib/session';
import { DefectTable, ReworkReportDialog, defectBody, useDefectReasons, type DefectLine } from './QualityParts';

// ================================================================ Công đoạn sản xuất, trung tâm công việc, năng lực máy (162)

export type Op = {
  id: number; order_id: number; order_code: string; order_status: string; line_id: number; seq: number; name: string; work_center_id: number;
  work_center_code: string; work_center_name: string; setup_hours: number; run_hours: number; setup_group_id?: number | null; crew: number; machines: number; move_days: number;
  start_date: string | null; end_date: string | null; manual_dates: boolean; late: boolean; closed: boolean; note: string | null; item_code: string;
  item_name: string; unit: string; planned: number; good: number; scrap: number; remaining: number; available: number | null; machine_hours: number;
  labor_hours: number; reports: number; is_first: boolean; is_last: boolean; planned_hours: number; remaining_hours: number; shift_setup_hours?: number | null;
  state: 'waiting' | 'running' | 'done' | 'closed'; overdue: boolean;
  /** Chất lượng (272): chờ làm lại, phải kiểm, số đang chờ kiểm, công đoạn trước phải kiểm. */
  pending_rework: number; qc_required: boolean; qc_plan_id: number | null; to_check: number; prev_qc: boolean;
};
export type OpReport = {
  id: number; operation_id: number; seq: number; operation_name: string; work_center_code: string; item_code: string; report_date: string; good_qty: number;
  scrap_qty: number; machine_hours: number; labor_hours: number; worker: string | null; note: string | null; completion_id: number | null; lot_no: string | null;
  expiry_date: string | null; created_by_name: string | null; rework_qty: number; is_rework: boolean; parent_id: number | null; qc_check_id: number | null; asset_code: string | null; check_no: string | null; check_status: string | null; defects: string | null;
};
type WorkCenter = {
  id: number; code: string; name: string; units: number; hours_per_shift: number; shifts: number; efficiency: number; work_days: string; queue_days: number;
  labor_rate: number; machine_rate: number; overhead_rate: number; note: string | null; is_active: boolean; daily_hours: number; assets: string | null;
  routing_count: number; plant_id?: number | null; plant_code?: string | null; cost_job_id?: number | null; cost_job_code?: string | null;
};

export const OP_STATE: Record<Op['state'], [string, string]> = {
  waiting: ['Chưa bắt đầu', ''], running: ['Đang làm', 'badge-warn'], done: ['Xong', 'badge-ok'], closed: ['Đã kết thúc', 'badge-ok'],
};
const WEEK = ['T2', 'T3', 'T4', 'T5', 'T6', 'T7', 'CN'];
const h = (v: number | null | undefined) => (v == null ? '' : fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : 2));
const q3 = (v: number | null | undefined) => (v == null ? '' : fmtMoney(Number(v), 3));

function useCenters(reload = 0) {
  const [rows, setRows] = useState<WorkCenter[]>([]);
  useEffect(() => { get<WorkCenter[]>('/work-centers').then(setRows, (e) => toast(errorText(e), 'error')); }, [reload]);
  return rows;
}

export function OperationsScreen() {
  const [tab, setTab] = useState<'jobs' | 'board' | 'capacity' | 'overtime' | 'centers' | 'routings' | 'setup'>('jobs');
  const [settings, setSettings] = useState(false);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="op-tabs">
          {([['jobs', 'Công việc theo trung tâm'], ['board', 'Bảng lịch'], ['capacity', 'Tải năng lực'], ['overtime', 'Làm thêm giờ'], ['centers', 'Trung tâm công việc'], ['routings', 'Quy trình công nghệ'], ['setup', 'Chuẩn bị theo thứ tự']] as const).map(([k, t]) => (
            <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)} data-testid={`op-tab-${k}`}>{t}</button>
          ))}
        </div>
        <span className="grow" />
        {can('sys.admin') && <button className="btn" onClick={() => setSettings(true)} data-testid="op-settings"><Settings size={14} /> Tuỳ chọn</button>}
      </div>
      {tab === 'jobs' && <JobsTab />}
      {tab === 'board' && <BoardTab />}
      {tab === 'capacity' && <CapacityTab />}
      {tab === 'overtime' && <OvertimeTab />}
      {tab === 'centers' && <CentersTab />}
      {tab === 'routings' && <RoutingsTab />}
      {tab === 'setup' && <SetupMatrixTab />}
      {settings && <SettingsDialog onClose={() => setSettings(false)} />}
    </div>
  );
}

const REPLAN_MODES: ComboOption[] = [
  { value: 'auto', code: 'Tự động', label: 'Tự xếp lại giờ, ca trong khoảng 1 phút' },
  { value: 'manual', code: 'Chỉ nhắc', label: 'Bảng giờ, ca nhắc, người lập lịch bấm Xếp giờ, ca' },
];

const OT_LIMITS: ComboOption[] = [
  { value: '200', code: '200 giờ', label: 'Mức chung (Điều 107 Bộ luật Lao động)' },
  { value: '300', code: '300 giờ', label: 'Ngành, nghề, công việc được làm đến 300 giờ (Điều 61 Nghị định 145/2020)' },
];

function SettingsDialog({ onClose }: { onClose: () => void }) {
  const [days, setDays] = useState<number | null>(null);
  const [order, setOrder] = useState<string | null>(null);
  const [replan, setReplan] = useState<'auto' | 'manual'>('auto');
  const [otLimit, setOtLimit] = useState('200');
  const [err, setErr] = useState('');
  useEffect(() => { get<{ horizon_days: number; schedule_order: string; shift_replan: 'auto' | 'manual'; overtime_year_limit: number }>('/production-ops/settings').then((r) => { setDays(r.horizon_days); setOrder(r.schedule_order); setReplan(r.shift_replan); setOtLimit(String(r.overtime_year_limit)); }, (e) => setErr(errorText(e))); }, []);
  async function save() {
    try { await put('/production-ops/settings', { horizon_days: days, schedule_order: order, shift_replan: replan, overtime_year_limit: Number(otLimit) }); toast('Đã lưu tuỳ chọn.'); onClose(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Tuỳ chọn năng lực sản xuất" onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <label className="fld"><span>Số ngày tới xét quá tải (Việc cần làm, mặc định khoảng xem tải)</span>
        <MoneyInput value={days} decimals={0} onChange={setDays} /></label>
      <label className="fld" style={{ marginTop: 10 }}><span>Thứ tự xếp lệnh khi bấm Xếp lịch (lệnh đứng trước giữ giờ máy trước)</span>
        <Combo value={order} options={SCHEDULE_ORDERS} onChange={(v) => v && setOrder(v)} /></label>
      <label className="fld" style={{ marginTop: 10 }}><span>Khi trạm bắt đầu / kết thúc việc, báo cáo công đoạn, công đoạn hoặc lệnh đổi tình trạng</span>
        <div data-testid="ops-replan"><Combo value={replan} options={REPLAN_MODES} onChange={(v) => v && setReplan(v as 'auto' | 'manual')} /></div></label>
      <label className="fld" style={{ marginTop: 10 }}><span>Giới hạn giờ làm thêm một năm để cảnh báo (ngày, tháng theo luật)</span>
        <div data-testid="ops-ot-limit"><Combo value={otLimit} options={OT_LIMITS} onChange={(v) => v && setOtLimit(v)} /></div></label>
    </Dialog>
  );
}

// ---------------------------------------------------------------- công việc theo trung tâm

function JobsTab() {
  const centers = useCenters();
  const [wc, setWc] = useState<number | null>(null);
  const [state, setState] = useState<'open' | 'late' | 'all'>('open');
  const [rows, setRows] = useState<Op[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Op | null>(null);
  const [reporting, setReporting] = useState<Op | null>(null);
  const [dating, setDating] = useState<Op | null>(null);
  const [reworking, setReworking] = useState<Op | null>(null);
  const canEdit = can('voucher.edit');
  function load() {
    setLoading(true);
    get<Op[]>('/production-ops', { workCenterId: wc ?? undefined, state }).then((r) => { setRows(r); setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null)); },
      (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [wc, state]);
  const wcOpts = useMemo<ComboOption[]>(() => centers.map((c) => ({ value: String(c.id), code: c.code, label: c.name })), [centers]);
  const cols = useOpColumns(true);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field" style={{ minWidth: 280 }}>Trung tâm <Combo value={wc ? String(wc) : null} options={wcOpts} allowClear placeholder="Tất cả trung tâm"
          onChange={(v) => setWc(v ? Number(v) : null)} /></label>
        <div className="seg" data-testid="op-state">
          {([['open', 'Chưa xong'], ['late', 'Quá hạn'], ['all', 'Tất cả']] as const).map(([k, t]) => (
            <button key={k} className={state === k ? 'on' : ''} onClick={() => setState(k)}>{t}</button>
          ))}
        </div>
        <span className="grow" />
        <button className="btn" disabled={!canEdit || !sel || sel.order_status !== 'open' || sel.closed} onClick={() => sel && setReporting(sel)} data-testid="op-report">
          <ClipboardCheck size={14} /> Báo cáo công đoạn</button>
        <button className="btn" disabled={!canEdit || !sel || sel.order_status !== 'open' || sel.closed || Number(sel.pending_rework) <= 0} onClick={() => sel && setReworking(sel)} data-testid="op-rework"><Hammer size={14} /> Báo cáo làm lại</button>
        <button className="btn" disabled={!canEdit || !sel || sel.order_status !== 'open'} onClick={() => sel && setDating(sel)}><CalendarClock size={14} /> Dời ngày</button>
        <button className="btn" disabled={!canEdit || !sel || sel.order_status !== 'open'} onClick={() => sel && void closeOp(sel, load)}>
          {sel?.closed ? <><RotateCcw size={14} /> Mở lại công đoạn</> : <><CheckCircle2 size={14} /> Kết thúc công đoạn</>}</button>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Công đoạn của lệnh sản xuất đang thực hiện theo lịch (lập lùi từ ngày hoàn thành dự kiến theo lịch năng lực của trung tâm). SL sẵn sàng = SL đạt của công
        đoạn trước còn chưa làm ở công đoạn này. Báo cáo công đoạn cuối tự lập báo hoàn thành thành phẩm.
      </div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
        onOpen={(r) => canEdit && r.order_status === 'open' && !r.closed && setReporting(r)} storageKey="costing/operations/jobs" exportName="Cong viec theo trung tam"
        emptyText="Không có công đoạn" />
      {reporting && <ReportDialog op={reporting} onClose={() => setReporting(null)} onDone={() => { setReporting(null); load(); }} />}
      {reworking && <ReworkReportDialog op={reworking} onClose={() => setReworking(null)} onDone={() => { setReworking(null); load(); }} />}
      {dating && <DatesDialog op={dating} onClose={() => setDating(null)} onDone={() => { setDating(null); load(); }} />}
    </>
  );
}

export function useOpColumns(withOrder: boolean) {
  return useMemo<Column<Op>[]>(() => [
    ...(withOrder ? [{ key: 'order_code', title: 'Lệnh', width: 100 } as Column<Op>] : []),
    { key: 'item_code', title: 'Thành phẩm', width: 90 },
    { key: 'seq', title: 'CĐ', type: 'number', width: 46 },
    { key: 'name', title: 'Công đoạn', width: 160, value: (r) => r.name + (r.is_last ? ' (cuối)' : r.qc_required ? ' (phải kiểm)' : '') },
    { key: 'work_center_code', title: 'Trung tâm', width: 90 },
    { key: 'start_date', title: 'Bắt đầu', type: 'date', width: 88 },
    { key: 'end_date', title: 'Kết thúc', type: 'date', width: 88, cellClass: (r) => (r.overdue || r.late ? 'text-err' : undefined) },
    { key: 'planned', title: 'SL kế hoạch', type: 'number', decimals: 3, width: 90 },
    { key: 'good', title: 'Đạt', type: 'number', decimals: 3, width: 80 },
    { key: 'scrap', title: 'Hỏng', type: 'number', decimals: 3, width: 70 },
    { key: 'pending_rework', title: 'Chờ làm lại', type: 'number', decimals: 3, width: 90 },
    { key: 'to_check', title: 'Chờ kiểm', type: 'number', decimals: 3, width: 80 },
    { key: 'available', title: 'Sẵn sàng', type: 'number', decimals: 3, width: 80 },
    { key: 'planned_hours', title: 'Giờ kế hoạch', type: 'number', decimals: 2, width: 90, total: true },
    { key: 'machine_hours', title: 'Giờ máy TT', type: 'number', decimals: 2, width: 86, total: true },
    { key: 'labor_hours', title: 'Giờ công TT', type: 'number', decimals: 2, width: 86, total: true },
    { key: 'remaining_hours', title: 'Giờ còn lại', type: 'number', decimals: 2, width: 86, total: true,
      render: (r) => (r.shift_setup_hours == null ? h(r.remaining_hours)
        : <span title={`Gồm ${h(r.shift_setup_hours)} giờ chuẩn bị theo bảng giờ, ca (quy trình ${h(r.setup_hours)} giờ)`} data-testid={`op-rem-setup-${r.seq}`}>{h(r.remaining_hours)}*</span>) },
    { key: 'state', title: 'Tình trạng', width: 130, render: (r) => <span className={`badge ${r.overdue ? 'badge-err' : OP_STATE[r.state][1]}`}>
      {OP_STATE[r.state][0]}{r.overdue ? ' — quá hạn' : r.late && r.state !== 'done' && r.state !== 'closed' ? ' — lịch trễ' : ''}</span> },
    { key: 'manual_dates', title: 'Dời tay', width: 64, value: (r) => (r.manual_dates ? '✓' : '') },
  ], [withOrder]);
}

export async function closeOp(op: Op, done: () => void) {
  const ask = op.closed ? `Mở lại công đoạn ${op.seq} ${op.name} (lệnh ${op.order_code})?`
    : `Kết thúc công đoạn ${op.seq} ${op.name} (lệnh ${op.order_code}) dù mới đạt ${q3(op.good)}/${q3(op.planned)}? Công đoạn không còn tính tải.`;
  if (!(await confirmDialog(ask))) return;
  try { await post(`/production-ops/${op.id}/close`, { closed: !op.closed }); toast('Đã cập nhật công đoạn.'); done(); } catch (e) { toast(errorText(e), 'error'); }
}

export function ReportDialog({ op, onClose, onDone }: { op: Op; onClose: () => void; onDone: () => void }) {
  const items = useCatalog('items');
  const [date, setDate] = useState<string | null>(isoToday());
  const left = op.available ?? op.remaining;
  const [good, setGood] = useState<number | null>(left > 0 ? left : null);
  const [scrap, setScrap] = useState<number | null>(null);
  const [rework, setRework] = useState<number | null>(null);
  const [defects, setDefects] = useState<DefectLine[]>([]);
  const { reasons, required } = useDefectReasons();
  const [machines, setMachines] = useState<{ id: number; code: string; name: string }[]>([]);
  const [asset, setAsset] = useState<number | null>(null);
  const [molds, setMolds] = useState<{ id: number; code: string; name: string }[]>([]);
  const [mold, setMold] = useState<number | null>(null);
  useEffect(() => { if (moduleOn('shopfloor')) get<{ id: number; code: string; name: string }[]>(`/shopfloor/operations/${op.id}/tools`).then((m) => { setMolds(m); if (m.length === 1) setMold(m[0].id); }, () => undefined); }, [op.id]);
  useEffect(() => { get<typeof machines>('/production-ops/defects/machines', { workCenterId: op.work_center_id }).then((r) => { setMachines(r); if (r.length === 1) setAsset(r[0].id); }, () => undefined); }, [op.work_center_id]);
  const [mh, setMh] = useState<number | null>(null);
  const [lh, setLh] = useState<number | null>(null);
  const [worker, setWorker] = useState('');
  const [note, setNote] = useState('');
  const [lot, setLot] = useState('');
  const [expiry, setExpiry] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const it = items.find((x) => x.code === op.item_code);
  const needLot = op.is_last && (!!it?.track_lot || !!it?.track_expiry);
  // Công đoạn cuối + đơn vị nhập kho ngay khi báo hoàn thành (242): giá tạm tính, serial của phiếu nhập.
  const [prov, setProv] = useState<{ enabled: boolean; lines: { line_id: number; unit_cost: number | null; source: string | null }[] } | null>(null);
  const [unitCost, setUnitCost] = useState<number | null>(null);
  const [serials, setSerials] = useState('');
  useEffect(() => {
    if (op.is_last) get<NonNullable<typeof prov>>(`/production-orders/${op.order_id}/provisional-costs`, { date }).then(setProv, (e) => setErr(errorText(e)));
  }, [op.is_last, op.order_id, date]);
  const receive = op.is_last && !!prov?.enabled && (good ?? 0) > 0;
  const hint = prov?.lines.find((l) => l.line_id === op.line_id);
  // Giờ chuẩn: chuẩn bị ở lần báo đầu + giờ máy × (đạt + hỏng); giờ công = giờ máy × số người — để trống ô giờ thì lấy theo giờ chuẩn.
  const stdM = (op.reports === 0 ? op.setup_hours : 0) + op.run_hours * ((good ?? 0) + (scrap ?? 0) + (rework ?? 0));
  async function save() {
    if (!date) return setErr('Nhập ngày báo cáo.');
    setBusy(true);
    setErr('');
    try {
      const r = await post<{ receipt_no: string | null; receipt_note?: string | null; spc_signals?: { message: string }[] }>(`/production-ops/${op.id}/reports`, { date, good: good ?? 0, scrap: scrap ?? 0, rework: rework ?? 0, defects: defectBody(defects), asset_id: asset, tool_ids: mold ? [mold] : null, machine_hours: mh, labor_hours: lh, worker: worker || null,
        note: note || null, lot_no: needLot ? lot.trim() || null : null, expiry_date: needLot ? expiry : null,
        ...(receive ? { unit_cost: unitCost, serials: it?.track_serial ? serials.split(/\r?\n/).map((s) => s.trim()).filter(Boolean) : null } : {}) });
      if (r?.receipt_note) toast(`Đã báo cáo công đoạn cuối và báo hoàn thành. ${r.receipt_note}`, 'warn');
      else toast(op.is_last && (good ?? 0) > 0 ? `Đã báo cáo công đoạn cuối và báo hoàn thành thành phẩm${r?.receipt_no ? `, nhập kho ${r.receipt_no} theo giá tạm tính` : ''}.`
        : 'Đã báo cáo công đoạn.');
      // Tỷ lệ hỏng của ngày vượt giới hạn kiểm soát đã chốt của trung tâm (295).
      if (r?.spc_signals?.length) toast(`Điểm bất thường trên biểu đồ kiểm soát — ${r.spc_signals.map((x) => x.message).join(' | ')}. Ghi nguyên nhân ở Biểu đồ kiểm soát (SPC).`, 'warn');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Báo cáo công đoạn ${op.seq} ${op.name} — lệnh ${op.order_code} (${op.item_code})`} onClose={onClose} width={760}
      footer={<>{err ? <div className="form-error grow" data-testid="op-rp-err">{err}</div>
        : <span className="muted small grow">{op.is_last ? 'Công đoạn cuối: SL đạt được báo hoàn thành thành phẩm (vào giá thành tháng).' : op.qc_required ? 'Công đoạn phải kiểm: SL đạt vào phiếu chờ kiểm, kiểm đạt mới làm công đoạn sau.' : op.prev_qc ? 'Công đoạn trước phải kiểm: chỉ làm được số đã kiểm đạt.' : 'SL đạt không vượt SL đạt của công đoạn trước.'}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save} data-testid="op-rp-save">Lưu</button></>}>
      <div className="check-strip" style={{ marginBottom: 8 }} data-testid="op-rp-info">
        Kế hoạch {q3(op.planned)} {op.unit} · đã đạt {q3(op.good)} · hỏng {q3(op.scrap)}{Number(op.pending_rework) > 0 ? ` · chờ làm lại ${q3(op.pending_rework)}` : ''}{op.available != null ? ` · sẵn sàng từ công đoạn trước ${q3(op.available)}` : ''}
        · trung tâm {op.work_center_code} · giờ chuẩn bị {h(op.setup_hours)}, giờ máy / sp {h(op.run_hours)}, {h(op.crew)} người
      </div>
      <div className="form-grid">
        <label className="fld"><span>Ngày<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>SL đạt</span><MoneyInput value={good} decimals={3} onChange={setGood} /></label>
        <label className="fld"><span>SL hỏng</span><MoneyInput value={scrap} decimals={3} onChange={setScrap} /></label>
        <label className="fld" data-testid="op-rp-rework"><span>SL cần làm lại</span><MoneyInput value={rework} decimals={3} onChange={setRework} /></label>
        <label className="fld"><span>Giờ máy (trống = {h(stdM)})</span><MoneyInput value={mh} decimals={3} onChange={setMh} /></label>
        <label className="fld"><span>Giờ công (trống = {h((mh ?? stdM) * op.crew)})</span><MoneyInput value={lh} decimals={3} onChange={setLh} /></label>
        <label className="fld"><span>Tổ / người làm</span><input className="inp" value={worker} maxLength={200} onChange={(e) => setWorker(e.target.value)} /></label>
        {molds.length > 0 && <label className="fld"><span>Khuôn<i className="req">*</i></span><select className="inp" value={mold ?? ''} onChange={(e) => setMold(e.target.value ? Number(e.target.value) : null)} data-testid="op-rp-mold"><option value="">Chọn khuôn</option>{molds.map((m) => <option key={m.id} value={m.id}>{m.code} {m.name}</option>)}</select></label>}
        {machines.length > 0 && <label className="fld"><span>Máy</span><select className="inp" value={asset ?? ''} onChange={(e) => setAsset(e.target.value ? Number(e.target.value) : null)} data-testid="op-rp-asset"><option value="">Không ghi</option>{machines.map((m) => <option key={m.id} value={m.id}>{m.code} {m.name}</option>)}</select></label>}
        {needLot && <>
          <label className="fld"><span>Số lô thành phẩm</span><input className="inp" value={lot} maxLength={60} placeholder={it?.track_lot ? 'trống = tự sinh' : ''}
            onChange={(e) => setLot(e.target.value)} /></label>
          {it?.track_expiry && <label className="fld"><span>Hạn dùng<i className="req">*</i></span><DateInput value={expiry} onChange={setExpiry} /></label>}
        </>}
        {receive && <label className="fld" data-testid="op-rp-cost" title="Đơn giá nhập kho tạm tính; trống = giá gợi ý. Tính giá thành tháng thay bằng giá thực tế">
          <span>Giá tạm tính nhập kho{hint?.source ? ` (${hint.source})` : ''}</span>
          <MoneyInput value={unitCost} decimals={2} placeholder={hint?.unit_cost ? fmtMoney(hint.unit_cost, 2) : 'Nhập giá'} onChange={setUnitCost} /></label>}
        {receive && it?.track_serial && <label className="fld span2"><span>Serial nhập kho (mỗi dòng một số)</span>
          <textarea className="inp" rows={3} value={serials} onChange={(e) => setSerials(e.target.value)} /></label>}
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <DefectTable rows={defects} setRows={setDefects} scrap={scrap ?? 0} rework={rework ?? 0} reasons={reasons} required={required} />
    </Dialog>
  );
}

export function DatesDialog({ op, onClose, onDone }: { op: Op; onClose: () => void; onDone: () => void }) {
  const [s, setS] = useState<string | null>(op.start_date?.slice(0, 10) ?? null);
  const [e, setE] = useState<string | null>(op.end_date?.slice(0, 10) ?? null);
  const [err, setErr] = useState('');
  async function save(auto: boolean) {
    try {
      await put(`/production-ops/${op.id}/dates`, auto ? { start_date: null, end_date: null } : { start_date: s, end_date: e });
      toast(auto ? 'Đã trả công đoạn về lịch tự động.' : 'Đã dời ngày công đoạn.');
      onDone();
    } catch (x) {
      setErr(errorText(x));
    }
  }
  return (
    <Dialog title={`Dời ngày công đoạn ${op.seq} ${op.name} — lệnh ${op.order_code}`} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Ngày dời tay được giữ khi lập lại lịch tự động của lệnh.</span>}
        {op.manual_dates && <button className="btn" onClick={() => void save(true)}>Lịch tự động</button>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save(false)} data-testid="op-dt-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Bắt đầu</span><DateInput value={s} onChange={setS} /></label>
        <label className="fld"><span>Kết thúc</span><DateInput value={e} onChange={setE} /></label>
      </div>
    </Dialog>
  );
}

type OpEdit = { id: number | null; line_id: number; seq: number | null; name: string; work_center_id: number | null; setup_hours: number | null;
  run_hours: number | null; crew: number | null; machines: number | null; move_days: number | null; note: string; qc_required: boolean; qc_plan_id: number | null; setup_group_id: number | null };

/** Công đoạn phải kiểm (272) và kế hoạch kiểm dùng tại công đoạn; không có ở công đoạn cuối. */
function QcCell({ value, planId, last, plans, disabled, onChange }: { value: boolean; planId: number | null; last: boolean; plans: { id: number; code: string; name: string }[]; disabled: boolean; onChange: (p: { qc_required: boolean; qc_plan_id: number | null }) => void }) {
  if (last && !value) return <span className="muted small">Công đoạn cuối</span>;
  return (
    <select className="inp" aria-label="Phải kiểm" disabled={disabled} value={value ? String(planId ?? 0) : ''} onChange={(e) => onChange({ qc_required: e.target.value !== '', qc_plan_id: Number(e.target.value) || null })}>
      <option value="">Không</option><option value="0">Có, chỉ đếm số</option>{plans.map((p) => <option key={p.id} value={p.id}>Có, {p.code}</option>)}
    </select>
  );
}

function useOpPlans() {
  const [plans, setPlans] = useState<{ id: number; code: string; name: string }[]>([]);
  useEffect(() => { if (moduleOn('quality')) get<{ id: number; code: string; name: string; usage: string; is_active: boolean }[]>('/qc/plans').then((r) => setPlans(r.filter((p) => p.usage === 'operation' && p.is_active)), () => undefined); }, []);
  return plans;
}

const lastSeq = (ops: { seq: number | null }[]) => Math.max(0, ...ops.map((o) => o.seq ?? 0));

/** Sửa công đoạn của lệnh sản xuất (thành phẩm đã báo cáo chỉ sửa thông số). */
export function OrderOpsDialog({ orderId, code, lines, ops, onClose, onDone }: {
  orderId: number; code: string; lines: { id: number; item_code: string; item_name: string }[]; ops: Op[]; onClose: () => void; onDone: () => void;
}) {
  const centers = useCenters();
  const wcOpts = useMemo<ComboOption[]>(() => centers.filter((c) => c.is_active || ops.some((o) => o.work_center_id === c.id))
    .map((c) => ({ value: String(c.id), code: c.code, label: c.name })), [centers, ops]);
  const [rows, setRows] = useState<OpEdit[]>(() => ops.map((o) => ({ id: o.id, line_id: o.line_id, seq: o.seq, name: o.name, work_center_id: o.work_center_id,
    setup_hours: o.setup_hours, run_hours: o.run_hours, crew: o.crew, machines: o.machines, move_days: o.move_days, note: o.note ?? '', qc_required: o.qc_required, qc_plan_id: o.qc_plan_id, setup_group_id: o.setup_group_id ?? null })));
  const plans = useOpPlans();
  const setupGroups = useSetupGroups();
  const [err, setErr] = useState('');
  const reported = (lineId: number) => ops.some((o) => o.line_id === lineId && o.reports > 0);
  const set = (k: number, p: Partial<OpEdit>) => setRows((rs) => rs.map((r, i) => (i === k ? { ...r, ...p } : r)));
  async function save() {
    try {
      await put(`/production-ops/orders/${orderId}`, { operations: rows.map((r) => ({ ...r, note: r.note || null, seq: r.seq ?? 0, work_center_id: r.work_center_id ?? 0,
        setup_hours: r.setup_hours ?? 0, run_hours: r.run_hours ?? 0, crew: r.crew ?? 0, machines: r.machines ?? 1, move_days: r.move_days ?? 0 })) });
      toast('Đã lưu công đoạn, lập lại lịch.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`Công đoạn của lệnh ${code}`} onClose={onClose} width={1180}
      footer={<>{err ? <div className="form-error grow" data-testid="op-ed-err">{err}</div> : <span className="muted small grow">Lệnh lập chụp quy trình công nghệ của thành phẩm; sửa ở đây chỉ áp dụng cho lệnh này.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save} data-testid="op-ed-save">Lưu</button></>}>
      {lines.map((l) => (
        <div key={l.id} style={{ marginBottom: 10 }}>
          <div className="muted small" style={{ margin: '4px 0' }}><b>{l.item_code} — {l.item_name}</b>{reported(l.id) ? ' · đã có báo cáo: chỉ sửa thông số' : ''}</div>
          <table className="lines-table">
            <thead><tr><th style={{ width: 60 }}>CĐ</th><th>Tên công đoạn</th><th style={{ width: 200 }}>Trung tâm</th><th style={{ width: 90 }}>Giờ chuẩn bị</th>
              {setupGroups.length > 0 && <th style={{ width: 110 }}>Nhóm chuẩn bị</th>}
              <th style={{ width: 100 }}>Giờ máy / sp</th><th style={{ width: 70 }}>Số người</th><th style={{ width: 70 }}>Số máy</th><th style={{ width: 70 }}>Ngày chuyển</th>{moduleOn('quality') && <th style={{ width: 130 }}>Phải kiểm</th>}
              <th style={{ width: 130 }}>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
            <tbody>
              {rows.map((r, k) => r.line_id !== l.id ? null : (
                <tr key={k}>
                  <td><MoneyInput value={r.seq} decimals={0} disabled={reported(l.id)} onChange={(v) => set(k, { seq: v })} /></td>
                  <td><input className="inp" value={r.name} maxLength={200} onChange={(e) => set(k, { name: e.target.value })} /></td>
                  <td><Combo value={r.work_center_id ? String(r.work_center_id) : null} options={wcOpts} dropdownWidth={360} onChange={(v) => set(k, { work_center_id: v ? Number(v) : null })} /></td>
                  <td><MoneyInput value={r.setup_hours} decimals={3} onChange={(v) => set(k, { setup_hours: v })} /></td>
                  {setupGroups.length > 0 && <td><select className="inp" value={r.setup_group_id ?? ''} onChange={(e) => set(k, { setup_group_id: e.target.value ? Number(e.target.value) : null })} data-testid={`op-ed-sg-${r.seq}`}>
                    <option value="">—</option>{setupGroups.filter((g) => g.is_active || g.id === r.setup_group_id).map((g) => <option key={g.id} value={g.id}>{g.code}</option>)}</select></td>}
                  <td><MoneyInput value={r.run_hours} decimals={5} onChange={(v) => set(k, { run_hours: v })} /></td>
                  <td><MoneyInput value={r.crew} decimals={2} onChange={(v) => set(k, { crew: v })} /></td>
                  <td><MoneyInput value={r.machines} decimals={0} onChange={(v) => set(k, { machines: v })} /></td>
                  <td><MoneyInput value={r.move_days} decimals={0} onChange={(v) => set(k, { move_days: v })} /></td>
                  {moduleOn('quality') && <td><QcCell value={r.qc_required} planId={r.qc_plan_id} last={r.seq === lastSeq(rows.filter((x) => x.line_id === l.id))} plans={plans} disabled={false} onChange={(p) => set(k, p)} /></td>}
                  <td><input className="inp" value={r.note} maxLength={500} onChange={(e) => set(k, { note: e.target.value })} /></td>
                  <td>{!reported(l.id) && <button className="icon-btn" title="Bỏ công đoạn" onClick={() => setRows((rs) => rs.filter((_, i) => i !== k))}><Trash2 size={13} /></button>}</td>
                </tr>))}
            </tbody>
          </table>
          {!reported(l.id) && <button className="btn btn-sm" style={{ marginTop: 4 }} onClick={() => setRows((rs) => [...rs, { id: null, line_id: l.id,
            seq: Math.max(0, ...rs.filter((x) => x.line_id === l.id).map((x) => x.seq ?? 0)) + 10, name: '', work_center_id: null, setup_hours: 0, run_hours: 0, crew: 1,
            machines: 1, move_days: 0, note: '', qc_required: false, qc_plan_id: null, setup_group_id: null }])}><Plus size={13} /> Thêm công đoạn</button>}
        </div>
      ))}
    </Dialog>
  );
}

// ---------------------------------------------------------------- tải năng lực

type Capacity = {
  from: string; to: string; bucket: 'day' | 'week'; buckets: { from: string; to: string }[];
  centers: { id: number; code: string; name: string; normal_daily: number; cells: { capacity: number; load: number; percent: number | null; over: boolean }[];
    capacity: number; load: number; overdue: number; over_count: number }[];
};
type LoadDetail = { source: 'order' | 'planned'; order_id: number | null; order_code: string; operation_id: number | null; seq: number; name: string; item_code: string;
  item_name: string; planned: number; good: number; start_date: string; end_date: string; late: boolean; overdue: boolean; remaining_hours: number; load: number;
  setup_hours: number | null; routing_setup_hours: number | null };

function CapacityTab() {
  const [from, setFrom] = useState<string | null>(isoToday());
  const [to, setTo] = useState<string | null>(null);
  const [bucket, setBucket] = useState<'day' | 'week'>('day');
  const [planned, setPlanned] = useState(false);
  const [data, setData] = useState<Capacity | null>(null);
  const [cell, setCell] = useState<{ wc: number; code: string; from: string; to: string } | null>(null);
  const [detail, setDetail] = useState<LoadDetail[]>([]);
  function load() {
    get<Capacity>('/production-ops/capacity', { from: from ?? undefined, to: to ?? undefined, bucket, includePlanned: planned }).then((r) => {
      setData(r);
      if (!to) setTo(r.to.slice(0, 10));
    }, (e) => toast(errorText(e), 'error'));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [from, to, bucket, planned]);
  useEffect(() => {
    if (!cell) { setDetail([]); return; }
    get<LoadDetail[]>('/production-ops/capacity/detail', { workCenterId: cell.wc, from: cell.from, to: cell.to, includePlanned: planned, anchor: data?.from.slice(0, 10) })
      .then(setDetail, (e) => toast(errorText(e), 'error'));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [cell, planned]);
  const dcols = useMemo<Column<LoadDetail>[]>(() => [
    { key: 'order_code', title: 'Lệnh', width: 110, value: (r) => r.order_code + (r.source === 'planned' ? ' (dự kiến)' : '') },
    { key: 'item_code', title: 'Thành phẩm', width: 90 }, { key: 'item_name', title: 'Tên', width: 180 },
    { key: 'seq', title: 'CĐ', type: 'number', width: 46 }, { key: 'name', title: 'Công đoạn', width: 150 },
    { key: 'start_date', title: 'Bắt đầu', type: 'date', width: 88 }, { key: 'end_date', title: 'Kết thúc', type: 'date', width: 88 },
    { key: 'remaining_hours', title: 'Giờ còn lại', type: 'number', decimals: 2, width: 90 },
    { key: 'setup_hours', title: 'Chuẩn bị', width: 130, value: (r) => (r.setup_hours == null ? '' : `${h(r.setup_hours)} giờ (quy trình ${h(r.routing_setup_hours)})`),
      render: (r) => (r.setup_hours == null ? <span className="muted">theo quy trình</span>
        : <span title="Giờ chuẩn bị theo bảng giờ, ca (ma trận chuẩn bị) đã tính vào giờ còn lại">{h(r.setup_hours)} giờ <span className="muted">(quy trình {h(r.routing_setup_hours)})</span></span>) },
    { key: 'load', title: 'Giờ trong ô', type: 'number', decimals: 2, width: 90, total: true },
    { key: 'overdue', title: 'Ghi chú', width: 150, value: (r) => (r.overdue ? 'Quá hạn — dồn vào ngày đầu' : r.late ? 'Lịch trễ hạn' : '') },
  ], []);
  const label = (b: { from: string; to: string }) => (bucket === 'day' ? `${WEEK[(new Date(b.from).getDay() + 6) % 7]} ${fmtDate(b.from).slice(0, 5)}`
    : `${fmtDate(b.from).slice(0, 5)}–${fmtDate(b.to).slice(0, 5)}`);
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ ngày <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">Đến ngày <DateInput value={to} onChange={setTo} /></label></span>
        <div className="seg" data-testid="cap-bucket">
          <button className={bucket === 'day' ? 'on' : ''} onClick={() => setBucket('day')}>Theo ngày</button>
          <button className={bucket === 'week' ? 'on' : ''} onClick={() => setBucket('week')}>Theo tuần</button>
        </div>
        <label className="chk"><input type="checkbox" checked={planned} onChange={(e) => setPlanned(e.target.checked)} data-testid="cap-planned" /> Tính cả lệnh dự kiến MRP</label>
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">Giờ tải / giờ năng lực từng trung tâm. Ô đỏ: quá tải. Công đoạn quá hạn chưa xong dồn vào ngày đầu. Bấm một ô để xem công đoạn gây tải.</div>
      <div style={{ overflow: 'auto', maxHeight: '45%' }}>
        <table className="lines-table" data-testid="cap-table">
          <thead><tr><th style={{ minWidth: 180 }}>Trung tâm</th><th style={{ width: 80 }}>Giờ / ngày</th>
            {data?.buckets.map((b) => <th key={b.from} style={{ minWidth: 78 }}>{label(b)}</th>)}<th style={{ width: 90 }}>Tổng tải</th><th style={{ width: 80 }}>Quá hạn</th></tr></thead>
          <tbody>
            {data?.centers.map((c) => (
              <tr key={c.id}>
                <td><b>{c.code}</b> {c.name}</td><td className="num">{h(c.normal_daily)}</td>
                {c.cells.map((x, i) => (
                  <td key={i} className={'num link' + (x.over ? ' text-err' : '')} style={x.over ? { background: 'var(--err-bg, #fdecec)' } : undefined}
                    title={`Tải ${h(x.load)} / năng lực ${h(x.capacity)} giờ`} data-testid={`cap-${c.code}-${i}`}
                    onClick={() => setCell({ wc: c.id, code: c.code, from: data.buckets[i].from.slice(0, 10), to: data.buckets[i].to.slice(0, 10) })}>
                    {x.load > 0 || x.capacity > 0 ? <>{h(x.load)}<span className="muted">/{h(x.capacity)}</span></> : ''}
                  </td>))}
                <td className="num">{h(c.load)}<span className="muted">/{h(c.capacity)}</span></td>
                <td className={'num' + (c.overdue > 0 ? ' text-err' : '')}>{c.overdue > 0 ? h(c.overdue) : ''}</td>
              </tr>))}
            {data && data.centers.length === 0 && <tr><td colSpan={99} className="muted small">Chưa có trung tâm công việc.</td></tr>}
          </tbody>
        </table>
      </div>
      {cell && <div className="muted small pad" data-testid="cap-detail-title">Công đoạn gây tải {cell.code}, {fmtDate(cell.from)}{cell.to !== cell.from ? ` – ${fmtDate(cell.to)}` : ''}</div>}
      <DataGrid rows={detail} columns={dcols} rowKey={(r) => `${r.source}-${r.order_code}-${r.seq}-${r.operation_id ?? ''}`} storageKey="costing/operations/load"
        exportName="Cong doan gay tai" emptyText={cell ? 'Không có công đoạn' : 'Bấm một ô của bảng tải để xem'} />
    </>
  );
}

// ---------------------------------------------------------------- trung tâm công việc

function CentersTab() {
  const [reload, setReload] = useState(0);
  const rows = useCenters(reload);
  const multi = usePlants();
  const [editing, setEditing] = useState<WorkCenter | 'new' | null>(null);
  const [sel, setSel] = useState<WorkCenter | null>(null);
  const canEdit = can('cat.edit');
  const cols = useMemo<Column<WorkCenter>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Tên trung tâm', width: 200 }, ...(multi.enabled ? [{ key: 'plant_code', title: 'Nhà máy', width: 80 } as Column<WorkCenter>] : []),
    { key: 'units', title: 'Số máy / người', type: 'number', width: 90 }, { key: 'hours_per_shift', title: 'Giờ / ca', type: 'number', decimals: 2, width: 70 },
    { key: 'shifts', title: 'Số ca', type: 'number', width: 60 }, { key: 'efficiency', title: 'Hiệu suất %', type: 'number', decimals: 2, width: 80 },
    { key: 'daily_hours', title: 'Giờ năng lực / ngày', type: 'number', decimals: 2, width: 110 },
    { key: 'work_days', title: 'Ngày làm việc', width: 150, value: (r) => WEEK.filter((_, i) => r.work_days[i] === '1').join(' ') },
    { key: 'queue_days', title: 'Ngày chờ', type: 'number', width: 70 },
    { key: 'labor_rate', title: 'Đơn giá giờ công', type: 'money', width: 104 }, { key: 'machine_rate', title: 'Đơn giá giờ máy', type: 'money', width: 104 },
    { key: 'overhead_rate', title: 'SXC / giờ máy', type: 'money', width: 100 }, { key: 'assets', title: 'Máy (TSCĐ)', width: 160 },
    { key: 'cost_job_code', title: 'Phân xưởng (vụ việc chi phí chung)', width: 150 },
    { key: 'is_active', title: 'Đang dùng', width: 74, value: (r) => (r.is_active ? '✓' : '') },
  ], [multi.enabled]);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá trung tâm ${sel.code}?`, { danger: true }))) return;
    try { await del(`/work-centers/${sel.id}`); toast('Đã xoá.'); setSel(null); setReload((x) => x + 1); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="wc-new"><Plus size={14} /> Thêm trung tâm</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <button className="icon-btn" onClick={() => setReload((x) => x + 1)} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">Năng lực một ngày = số máy / người × giờ mỗi ca × số ca × hiệu suất; trừ ngày nghỉ lễ của đơn vị (Tuỳ chọn đơn vị), ngày ngoại lệ và giờ dừng máy của lệnh bảo trì (TSCĐ gắn trung tâm).</div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
        onOpen={(r) => canEdit && setEditing(r)} storageKey="costing/operations/centers" exportName="Trung tam cong viec" emptyText="Chưa có trung tâm công việc" />
      {editing && <CenterDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setReload((x) => x + 1); }} />}
    </>
  );
}

type AssetLite = { id: number; kind: 'fixed' | 'tool'; code: string; name: string; disposal_date: string | null };

function CenterDialog({ row, onClose, onDone }: { row: WorkCenter | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({
    code: row?.code ?? '', name: row?.name ?? '', units: row?.units ?? 1 as number | null, hours_per_shift: row?.hours_per_shift ?? 8 as number | null,
    shifts: row?.shifts ?? 1 as number | null, efficiency: row?.efficiency ?? 100 as number | null, work_days: row?.work_days ?? '1111100',
    queue_days: row?.queue_days ?? 0 as number | null, labor_rate: row?.labor_rate ?? 0 as number | null, machine_rate: row?.machine_rate ?? 0 as number | null,
    overhead_rate: row?.overhead_rate ?? 0 as number | null, note: row?.note ?? '', is_active: row?.is_active ?? true,
    cost_job_id: row?.cost_job_id ?? null as number | null,
  });
  const jobs = useCatalog('jobs');
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active || j.id === f.cost_job_id).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs, f.cost_job_id]);
  const [assets, setAssets] = useState<number[]>([]);
  const [ex, setEx] = useState<{ day: string | null; hours: number | null; note: string }[]>([]);
  const [all, setAll] = useState<AssetLite[]>([]);
  const [cal, setCal] = useState<{ normal_daily: number; days: { day: string; work_day: boolean; capacity: number; downtime: number; exception: boolean; overtime?: number }[] } | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<AssetLite[]>('/assets').then(setAll, () => undefined);
    if (!row) return;
    get<{ assets: { id: number }[]; exceptions: { day: string; hours: number; note: string | null }[] }>(`/work-centers/${row.id}`).then((d) => {
      setAssets(d.assets.map((a) => a.id));
      setEx(d.exceptions.map((x) => ({ day: x.day.slice(0, 10), hours: x.hours, note: x.note ?? '' })));
    }, (e) => setErr(errorText(e)));
    const t = new Date(); const end = new Date(); end.setDate(t.getDate() + 27);
    const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    get<typeof cal>(`/work-centers/${row.id}/calendar`, { from: iso(t), to: iso(end) }).then(setCal, () => undefined);
  }, [row]);
  const assetOpts = useMemo<ComboOption[]>(() => all.filter((a) => !assets.includes(a.id) && !a.disposal_date)
    .map((a) => ({ value: String(a.id), code: a.code, label: a.name, sub: a.kind === 'fixed' ? 'TSCĐ' : 'CCDC' })), [all, assets]);
  async function save() {
    const body = { ...f, note: f.note || null, asset_ids: assets, exceptions: ex.filter((x) => x.day).map((x) => ({ day: x.day, hours: x.hours ?? 0, note: x.note || null })) };
    try {
      if (row) await put(`/work-centers/${row.id}`, body); else await post('/work-centers', body);
      toast('Đã lưu trung tâm công việc.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  const daily = (f.units ?? 0) * (f.hours_per_shift ?? 0) * (f.shifts ?? 0) * (f.efficiency ?? 0) / 100;
  return (
    <Dialog title={row ? `Trung tâm công việc ${row.code}` : 'Thêm trung tâm công việc'} onClose={onClose} width={980}
      footer={<>{err ? <div className="form-error grow" data-testid="wc-err">{err}</div> : <span className="muted small grow">Năng lực một ngày làm việc: {h(daily)} giờ.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save} data-testid="wc-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="wc-code" /></label>
        <label className="fld span2"><span>Tên<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="wc-name" /></label>
        <label className="fld"><span>Số máy / người</span><MoneyInput value={f.units} decimals={0} onChange={(v) => setF({ ...f, units: v })} /></label>
        <label className="fld"><span>Giờ mỗi ca</span><MoneyInput value={f.hours_per_shift} decimals={2} onChange={(v) => setF({ ...f, hours_per_shift: v })} /></label>
        <label className="fld"><span>Số ca / ngày</span><MoneyInput value={f.shifts} decimals={0} onChange={(v) => setF({ ...f, shifts: v })} /></label>
        <label className="fld"><span>Hiệu suất %</span><MoneyInput value={f.efficiency} decimals={2} onChange={(v) => setF({ ...f, efficiency: v })} /></label>
        <label className="fld"><span>Ngày chờ trước công đoạn</span><MoneyInput value={f.queue_days} decimals={0} onChange={(v) => setF({ ...f, queue_days: v })} /></label>
        <div className="fld"><span>Ngày làm việc trong tuần</span>
          <div data-testid="wc-days">{WEEK.map((d, i) => (
            <label key={d} className="chk" style={{ marginRight: 8 }}><input type="checkbox" checked={f.work_days[i] === '1'}
              onChange={(e) => setF({ ...f, work_days: f.work_days.slice(0, i) + (e.target.checked ? '1' : '0') + f.work_days.slice(i + 1) })} /> {d}</label>))}</div></div>
        <label className="fld"><span>Đơn giá giờ công</span><MoneyInput value={f.labor_rate} decimals={2} onChange={(v) => setF({ ...f, labor_rate: v })} /></label>
        <label className="fld"><span>Đơn giá giờ máy</span><MoneyInput value={f.machine_rate} decimals={2} onChange={(v) => setF({ ...f, machine_rate: v })} /></label>
        <label className="fld"><span>Sản xuất chung / giờ máy</span><MoneyInput value={f.overhead_rate} decimals={2} onChange={(v) => setF({ ...f, overhead_rate: v })} /></label>
        <label className="fld span2" title="Vụ việc tập hợp chi phí sản xuất chung (TK 627) của phân xưởng chứa trung tâm này. Nhiều trung tâm cùng vụ việc là một phân xưởng."><span>Vụ việc chi phí chung (phân xưởng)</span>
          <Combo id="wc-cost-job" value={f.cost_job_id ? String(f.cost_job_id) : null} options={jobOpts} allowClear dropdownWidth={360} placeholder="Không — chi phí chung theo cả đơn vị"
            onChange={(v) => setF({ ...f, cost_job_id: v ? Number(v) : null })} /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
        <label className="chk"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) minmax(0, 1fr)', gap: 12, marginTop: 10 }}>
        <div>
          <div className="muted small">Máy gắn trung tâm (giờ dừng máy của lệnh bảo trì trừ vào năng lực)</div>
          <div data-testid="wc-assets" style={{ margin: '4px 0' }}>{assets.map((id) => { const a = all.find((x) => x.id === id); return (
            <span key={id} className="badge" style={{ marginRight: 4 }}>{a?.code ?? id} {a?.name ?? ''} <span className="link" onClick={() => setAssets(assets.filter((x) => x !== id))}>×</span></span>); })}</div>
          <Combo value={null} options={assetOpts} dropdownWidth={420} placeholder="Thêm máy…" onChange={(v) => v && setAssets([...assets, Number(v)])} />
        </div>
        <div>
          <div className="muted small">Ngày ngoại lệ (giờ năng lực cả trung tâm ngày đó, 0 = nghỉ; làm thêm thứ bảy / chủ nhật…)</div>
          <table className="lines-table" data-testid="wc-ex">
            <thead><tr><th style={{ width: 130 }}>Ngày</th><th style={{ width: 90 }}>Giờ</th><th>Ghi chú</th><th style={{ width: 30 }} /></tr></thead>
            <tbody>{ex.map((x, i) => (
              <tr key={i}><td><DateInput value={x.day} onChange={(v) => setEx(ex.map((y, j) => (j === i ? { ...y, day: v } : y)))} /></td>
                <td><MoneyInput value={x.hours} decimals={2} onChange={(v) => setEx(ex.map((y, j) => (j === i ? { ...y, hours: v } : y)))} /></td>
                <td><input className="inp" value={x.note} maxLength={300} onChange={(e) => setEx(ex.map((y, j) => (j === i ? { ...y, note: e.target.value } : y)))} /></td>
                <td><button className="icon-btn" onClick={() => setEx(ex.filter((_, j) => j !== i))}><Trash2 size={13} /></button></td></tr>))}</tbody>
          </table>
          <button className="btn btn-sm" style={{ marginTop: 4 }} onClick={() => setEx([...ex, { day: null, hours: 0, note: '' }])}><Plus size={13} /> Thêm ngày</button>
        </div>
      </div>
      {cal && <div style={{ marginTop: 10 }}>
        <div className="muted small">Năng lực 4 tuần tới (giờ; đỏ: có dừng máy, gạch: ngày ngoại lệ, +: có làm thêm giờ)</div>
        <div data-testid="wc-cal" style={{ display: 'grid', gridTemplateColumns: 'repeat(14, 1fr)', gap: 2, marginTop: 4 }}>
          {cal.days.map((d) => (
            <div key={d.day} className="small" title={[d.downtime > 0 ? `Dừng máy ${h(d.downtime)} giờ` : '', d.overtime ? `Làm thêm ${h(d.overtime)} giờ / máy` : ''].filter(Boolean).join(' · ') || undefined}
              style={{ border: '1px solid var(--border, #ddd)', padding: 2, textAlign: 'center', opacity: d.capacity > 0 ? 1 : 0.5,
                color: d.downtime > 0 ? 'var(--err, #c00)' : undefined, textDecoration: d.exception ? 'underline' : undefined }}>
              {fmtDate(d.day).slice(0, 5)}<br />{h(d.capacity)}{d.overtime ? '+' : ''}</div>))}
        </div>
      </div>}
    </Dialog>
  );
}

// ---------------------------------------------------------------- quy trình công nghệ

type RoutingRow = { plant_id: number | null; plant_code: string | null; item_id: number; item_code: string; item_name: string; unit: string; operations: number; setup_hours: number; run_hours: number; centers: string };
type RoutingOp = { seq: number | null; name: string; work_center_id: number | null; setup_hours: number | null; run_hours: number | null; crew: number | null;
  machines: number | null; move_days: number | null; note: string; alternatives: RoutingAlt[]; qc_required: boolean; qc_plan_id: number | null; pay_code: string | null; tool_ids: number[]; stop_seconds: number | null;
  sample_plan_id: number | null; sample_first: boolean; sample_minutes: number | null; sample_at_finish: boolean; sample_every_qty?: number | null; sample_tool_change?: boolean; setup_group_id?: number | null };
type SampleCfg = Pick<RoutingOp, 'sample_plan_id' | 'sample_first' | 'sample_minutes' | 'sample_at_finish' | 'sample_every_qty' | 'sample_tool_change'>;
const sampleText = (o: SampleCfg, plans: { id: number; code: string }[]) => o.sample_plan_id == null ? '—'
  : [plans.find((p) => p.id === o.sample_plan_id)?.code ?? '?', o.sample_first ? 'SP đầu' : null, o.sample_minutes ? `${o.sample_minutes}'` : null,
    o.sample_every_qty ? `${Number(o.sample_every_qty).toLocaleString('vi-VN')} cái` : null, o.sample_tool_change ? 'thay dao' : null, o.sample_at_finish ? 'cuối' : null].filter(Boolean).join(' · ');

/** Đo kiểm tại trạm (285): kế hoạch đo (dùng tại công đoạn) và lúc đo. */
function SampleCfgDialog({ op, plans, onClose, onSave }: { op: RoutingOp; plans: { id: number; code: string; name: string }[]; onClose: () => void; onSave: (c: SampleCfg) => void }) {
  const [c, setC] = useState<SampleCfg>({ sample_plan_id: op.sample_plan_id, sample_first: op.sample_first, sample_minutes: op.sample_minutes, sample_at_finish: op.sample_at_finish,
    sample_every_qty: op.sample_every_qty ?? null, sample_tool_change: op.sample_tool_change ?? false });
  const none = c.sample_plan_id == null;
  return (
    <Dialog title={`Đo kiểm tại trạm — công đoạn ${op.seq ?? ''} ${op.name}`} onClose={onClose} width={560}
      footer={<><span className="grow" /><button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" data-testid="rt-smp-ok" onClick={() => onSave(none ? { sample_plan_id: null, sample_first: false, sample_minutes: null, sample_at_finish: false, sample_every_qty: null, sample_tool_change: false } : c)}>Đồng ý</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Kế hoạch đo tại trạm</span>
          <select className="inp" value={c.sample_plan_id ?? ''} data-testid="rt-smp-plan" onChange={(e) => setC({ ...c, sample_plan_id: e.target.value ? Number(e.target.value) : null })}>
            <option value="">Không đo tại trạm</option>{plans.map((p) => <option key={p.id} value={p.id}>{p.code} — {p.name}</option>)}
          </select></label>
        <label className="fld fld-check span3"><input type="checkbox" disabled={none} checked={c.sample_first} data-testid="rt-smp-first" onChange={(e) => setC({ ...c, sample_first: e.target.checked })} />
          Đo sản phẩm đầu — phải đạt mới kết thúc lượt được; lắp khuôn trong lượt thì đo lại</label>
        <label className="fld"><span>Đo định kỳ mỗi (phút)</span>
          <input className="inp r" type="number" min={5} max={1440} disabled={none} value={c.sample_minutes ?? ''} data-testid="rt-smp-min" placeholder="không"
            onChange={(e) => setC({ ...c, sample_minutes: e.target.value ? Math.round(Number(e.target.value)) : null })} /></label>
        <label className="fld fld-check span2"><input type="checkbox" disabled={none} checked={c.sample_at_finish} data-testid="rt-smp-finish" onChange={(e) => setC({ ...c, sample_at_finish: e.target.checked })} />
          Đo khi kết thúc lượt — phải ghi mới kết thúc được</label>
        <label className="fld"><span>Đo mỗi (sản phẩm, theo bộ đếm máy)</span>
          <input className="inp r" type="number" min={1} disabled={none} value={c.sample_every_qty ?? ''} data-testid="rt-smp-qty" placeholder="không"
            onChange={(e) => setC({ ...c, sample_every_qty: e.target.value ? Number(e.target.value) : null })} /></label>
        <label className="fld fld-check span2"><input type="checkbox" disabled={none} checked={!!c.sample_tool_change} data-testid="rt-smp-tool" onChange={(e) => setC({ ...c, sample_tool_change: e.target.checked })} />
          Đo sau mỗi lần thay dao (dụng cụ cắt ngoài khuôn) — phải đạt mới kết thúc lượt được</label>
      </div>
      <div className="small muted" style={{ marginTop: 8 }}>Kế hoạch đo lấy ở Kiểm tra chất lượng khi nhập, thẻ Kế hoạch kiểm, loại Dùng khi Tại công đoạn. Công nhân luôn bấm được Đo thêm ở trạm khi công đoạn có kế hoạch đo.
        Đo theo số sản phẩm cần trạm nối máy (bộ đếm) ở Điều hành xưởng, thẻ Kết nối máy — trạm không nối máy thì không nhắc theo số.</div>
    </Dialog>
  );
}
type RoutingAlt = { work_center_id: number | null; setup_hours: number | null; run_hours: number | null; crew: number | null; machines: number | null };

function RoutingsTab() {
  const items = useCatalog('items');
  const [rows, setRows] = useState<RoutingRow[]>([]);
  const [reload, setReload] = useState(0);
  const [open, setOpen] = useState<{ item: number; plant: number | null } | null>(null);
  const multi = usePlants();
  const [plant, setPlant] = useState<number | null>(null);
  const [pick, setPick] = useState<number | null>(null);
  const canEdit = can('cat.edit');
  useEffect(() => { get<RoutingRow[]>('/routings').then(setRows, (e) => toast(errorText(e), 'error')); }, [reload]);
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && (i.item_type === 'finished' || i.item_type === 'goods'))
    .map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const cols = useMemo<Column<RoutingRow>[]>(() => [
    { key: 'item_code', title: 'Mã', width: 100 }, { key: 'item_name', title: 'Thành phẩm', width: 240 }, { key: 'unit', title: 'ĐVT', width: 60 },
    ...(multi.enabled ? [{ key: 'plant_code', title: 'Nhà máy', width: 90, value: (r) => r.plant_code ?? 'Chung' } as Column<RoutingRow>] : []),
    { key: 'operations', title: 'Số công đoạn', type: 'number', width: 90 }, { key: 'setup_hours', title: 'Giờ chuẩn bị', type: 'number', decimals: 3, width: 90 },
    { key: 'run_hours', title: 'Giờ máy / sp', type: 'number', decimals: 5, width: 100 }, { key: 'centers', title: 'Trung tâm', width: 200 },
  ], [multi.enabled]);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field" style={{ minWidth: 360 }}>Thành phẩm <Combo value={pick ? String(pick) : null} options={itemOpts} allowClear dropdownWidth={420}
          placeholder="Chọn thành phẩm để khai quy trình…" onChange={(v) => setPick(v ? Number(v) : null)} /></label>
        <PlantFilter value={plant} onChange={setPlant} all="Quy trình chung" />
        <button className="btn btn-primary" disabled={!pick} onClick={() => pick && setOpen({ item: pick, plant })} data-testid="rt-open"><Pencil size={14} /> Khai quy trình</button>
        <span className="grow" />
        <button className="icon-btn" onClick={() => setReload((x) => x + 1)} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">Quy trình công nghệ: các công đoạn theo thứ tự; lệnh sản xuất lập từ nay chụp quy trình này và lập lịch theo năng lực trung tâm. MRP lấy thời gian sản xuất từ quy trình.{!canEdit ? ' (Chỉ xem.)' : ''}</div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => `${r.item_id}-${r.plant_id ?? 0}`} onOpen={(r) => setOpen({ item: r.item_id, plant: r.plant_id })} storageKey="costing/operations/routings"
        exportName="Quy trinh cong nghe" emptyText="Chưa khai quy trình công nghệ" />
      {open && <RoutingDialog itemId={open.item} plantId={open.plant} item={items.find((i) => i.id === open.item)} onClose={() => setOpen(null)}
        onDone={() => { setOpen(null); setReload((x) => x + 1); }} />}
    </>
  );
}

function RoutingDialog({ itemId, plantId, item, onClose, onDone }: { itemId: number; plantId: number | null; item?: { code: string; name: string; unit: string }; onClose: () => void; onDone: () => void }) {
  const centers = useCenters();
  const { plants } = usePlants();
  const at = plantId ? `?plantId=${plantId}` : '';
  const wcOpts = useMemo<ComboOption[]>(() => centers.filter((c) => c.is_active && (!plantId || c.plant_id === plantId)).map((c) => ({ value: String(c.id), code: c.code, label: c.name })), [centers, plantId]);
  const [ops, setOps] = useState<RoutingOp[]>([]);
  const plans = useOpPlans();
  const setupGroups = useSetupGroups();
  const floor = moduleOn('shopfloor');
  const [molds, setMolds] = useState<{ id: number; code: string; name: string }[]>([]);
  useEffect(() => { if (floor) get<{ id: number; code: string; name: string }[]>('/shopfloor/tools').then(setMolds, () => undefined); }, [floor]);
  const [err, setErr] = useState('');
  const [qty, setQty] = useState<number | null>(100);
  const [due, setDue] = useState<string | null>(null);
  const [lead, setLead] = useState<{ late: boolean; start: string; end: string; operations: { seq: number; name: string; work_center_code: string; hours: number; start: string; end: string }[] } | null>(null);
  const [lot, setLot] = useState<number | null>(100);
  const [std, setStd] = useState<{ labor: number; machine: number; overhead: number; labor_hours: number; machine_hours: number; current: { effective_from: string; material: number } | null } | null>(null);
  const [stdFrom, setStdFrom] = useState<string | null>(isoToday());
  const canEdit = can('cat.edit');
  useEffect(() => {
    get<(RoutingOp & { work_center_code: string })[]>(`/routings/${itemId}${at}`).then((r) => setOps(r.map((o) => ({ ...o, note: o.note ?? '', tool_ids: o.tool_ids ?? [] }))), (e) => setErr(errorText(e)));
  }, [itemId, at]);
  const set = (k: number, p: Partial<RoutingOp>) => setOps((rs) => rs.map((r, i) => (i === k ? { ...r, ...p } : r)));
  const [smp, setSmp] = useState<number | null>(null);
  const setAlt = (k: number, n: number, p: Partial<RoutingAlt>) => set(k, { alternatives: ops[k].alternatives.map((a, i) => (i === n ? { ...a, ...p } : a)) });
  async function save() {
    try {
      await put(`/routings/${itemId}${at}`, { operations: ops.map((o) => ({ seq: o.seq ?? 0, name: o.name, work_center_id: o.work_center_id ?? 0, setup_hours: o.setup_hours ?? 0,
        run_hours: o.run_hours ?? 0, crew: o.crew ?? 0, machines: o.machines ?? 1, move_days: o.move_days ?? 0, note: o.note || null, qc_required: o.qc_required, qc_plan_id: o.qc_plan_id, pay_code: o.pay_code || null, tool_ids: o.tool_ids, stop_seconds: o.stop_seconds,
        sample_plan_id: o.sample_plan_id, sample_first: o.sample_first, sample_minutes: o.sample_minutes, sample_at_finish: o.sample_at_finish,
        sample_every_qty: o.sample_every_qty ?? null, sample_tool_change: o.sample_tool_change ?? false, setup_group_id: o.setup_group_id ?? null,
        alternatives: o.alternatives.map((a) => ({ work_center_id: a.work_center_id ?? 0, setup_hours: a.setup_hours ?? 0, run_hours: a.run_hours ?? 0, crew: a.crew ?? 0, machines: a.machines ?? 1 })) })) });
      toast(ops.length ? 'Đã lưu quy trình công nghệ.' : 'Đã xoá quy trình công nghệ.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function calcLead() {
    try { setLead(await get(`/routings/${itemId}/lead-time`, { quantity: qty ?? 0, due: due ?? undefined, plantId: plantId ?? undefined })); setErr(''); } catch (e) { setErr(errorText(e)); }
  }
  async function calcStd() {
    try { setStd(await get(`/routings/${itemId}/standard-cost`, { lotSize: lot ?? 0, plantId: plantId ?? undefined })); setErr(''); } catch (e) { setErr(errorText(e)); }
  }
  async function saveStd() {
    if (!std || !stdFrom) return;
    if (!(await confirmDialog(`Lưu giá thành định mức ${item?.code ?? ''} áp dụng từ ${fmtDate(stdFrom)}: NVL ${fmtMoney(std.current?.material ?? 0)} (giữ theo định mức hiện hành), nhân công ${fmtMoney(std.labor)}, máy ${fmtMoney(std.machine)}, sản xuất chung ${fmtMoney(std.overhead)}?`))) return;
    try {
      await post('/standard-costs', { item_id: itemId, effective_from: stdFrom, material: std.current?.material ?? 0, labor: std.labor, machine: std.machine,
        overhead: std.overhead, note: `Từ quy trình công nghệ, cỡ lô ${lot}` });
      toast('Đã lưu giá thành định mức.');
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`Quy trình công nghệ — ${item ? `${item.code} ${item.name}` : itemId}${plantId ? `, ${plants.find((p) => p.id === plantId)?.code ?? ''}` : ''}`} onClose={onClose} width={1180}
      footer={<>{err ? <div className="form-error grow" data-testid="rt-err">{err}</div> : <span className="muted small grow">Áp dụng cho lệnh sản xuất lập từ nay; lệnh đã lập giữ công đoạn đã chụp.</span>}
        <button className="btn" onClick={onClose}>{canEdit ? 'Huỷ' : 'Đóng'}</button>{canEdit && <button className="btn btn-primary" onClick={save} data-testid="rt-save">Lưu</button>}</>}>
      <table className="lines-table" data-testid="rt-ops">
        <thead><tr><th style={{ width: 60 }}>CĐ</th><th>Tên công đoạn</th><th style={{ width: 200 }}>Trung tâm</th><th style={{ width: 90 }}>Giờ chuẩn bị / lệnh</th>
          {setupGroups.length > 0 && <th style={{ width: 90 }} title="Nhóm chuẩn bị (khuôn, màu, cỡ): bảng giờ, ca lấy giờ chuẩn bị theo ma trận khi đổi nhóm (thẻ Chuẩn bị theo thứ tự)">Nhóm chuẩn bị</th>}
          <th style={{ width: 100 }}>Giờ máy / sp</th><th style={{ width: 70 }}>Số người</th><th style={{ width: 70 }}>Số máy</th><th style={{ width: 70 }}>Ngày chuyển</th>{moduleOn('quality') && <th style={{ width: 130 }}>Phải kiểm</th>}
          {floor && moduleOn('quality') && <th style={{ width: 120 }} title="Kế hoạch đo và lúc đo tại trạm xưởng: sản phẩm đầu, định kỳ, khi kết thúc">Đo tại trạm</th>}
          {floor && <th style={{ width: 100 }} title="Mã công đoạn tính lương sản phẩm, trùng mã ở phần mềm nhân sự">Mã CĐ lương</th>}{floor && <th style={{ width: 150 }} title="Trạm phải lắp một trong các khuôn này mới bắt đầu được">Khuôn</th>}{floor && <th style={{ width: 80 }} title="Máy dừng quá bao nhiêu giây thì tự ghi dừng máy khi làm sản phẩm này; trống = ngưỡng của máy">Dừng quá (giây)</th>}
          <th style={{ width: 130 }}>Ghi chú</th><th style={{ width: 66 }} /></tr></thead>
        <tbody>
          {ops.map((o, k) => (<Fragment key={k}>
            <tr>
              <td><MoneyInput value={o.seq} decimals={0} disabled={!canEdit} onChange={(v) => set(k, { seq: v })} /></td>
              <td><input className="inp" value={o.name} maxLength={200} disabled={!canEdit} onChange={(e) => set(k, { name: e.target.value })} /></td>
              <td><Combo value={o.work_center_id ? String(o.work_center_id) : null} options={wcOpts} disabled={!canEdit} dropdownWidth={360} onChange={(v) => set(k, { work_center_id: v ? Number(v) : null })} /></td>
              <td><MoneyInput value={o.setup_hours} decimals={3} disabled={!canEdit} onChange={(v) => set(k, { setup_hours: v })} /></td>
              {setupGroups.length > 0 && <td><select className="inp" value={o.setup_group_id ?? ''} disabled={!canEdit} onChange={(e) => set(k, { setup_group_id: e.target.value ? Number(e.target.value) : null })} data-testid={`rt-sg-${o.seq}`}>
                <option value="">—</option>{setupGroups.filter((g) => g.is_active || g.id === o.setup_group_id).map((g) => <option key={g.id} value={g.id}>{g.code}</option>)}</select></td>}
              <td><MoneyInput value={o.run_hours} decimals={5} disabled={!canEdit} onChange={(v) => set(k, { run_hours: v })} /></td>
              <td><MoneyInput value={o.crew} decimals={2} disabled={!canEdit} onChange={(v) => set(k, { crew: v })} /></td>
              <td><MoneyInput value={o.machines} decimals={0} disabled={!canEdit} onChange={(v) => set(k, { machines: v })} /></td>
              <td><MoneyInput value={o.move_days} decimals={0} disabled={!canEdit} onChange={(v) => set(k, { move_days: v })} /></td>
              {moduleOn('quality') && <td data-testid={`rt-qc-${o.seq}`}><QcCell value={o.qc_required} planId={o.qc_plan_id} last={o.seq === lastSeq(ops)} plans={plans} disabled={!canEdit} onChange={(p) => set(k, p)} /></td>}
              {floor && moduleOn('quality') && <td><button type="button" className="btn btn-sm" style={{ width: '100%', justifyContent: 'flex-start' }} disabled={!canEdit && o.sample_plan_id == null}
                data-testid={`rt-smp-${o.seq}`} onClick={() => setSmp(k)}>{sampleText(o, plans)}</button></td>}
              {floor && <td><input className="inp" value={o.pay_code ?? ''} maxLength={50} disabled={!canEdit} onChange={(e) => set(k, { pay_code: e.target.value })} data-testid={`rt-pay-${o.seq}`} /></td>}
              {floor && <td data-testid={`rt-tools-${o.seq}`}>{o.tool_ids.map((t) => <span key={t} className="chip-sm">{molds.find((m) => m.id === t)?.code ?? t}{canEdit && <button className="icon-btn" title="Bỏ khuôn" onClick={() => set(k, { tool_ids: o.tool_ids.filter((x) => x !== t) })}>×</button>}</span>)}
                {canEdit && molds.some((m) => !o.tool_ids.includes(m.id)) && <select className="inp" value="" aria-label="Thêm khuôn" onChange={(e) => e.target.value && set(k, { tool_ids: [...o.tool_ids, Number(e.target.value)] })}>
                  <option value="">+ khuôn</option>{molds.filter((m) => !o.tool_ids.includes(m.id)).map((m) => <option key={m.id} value={m.id}>{m.code} {m.name}</option>)}</select>}</td>}
              {floor && <td><MoneyInput value={o.stop_seconds} decimals={0} disabled={!canEdit} onChange={(v) => set(k, { stop_seconds: v })} /></td>}
              <td><input className="inp" value={o.note} maxLength={500} disabled={!canEdit} onChange={(e) => set(k, { note: e.target.value })} /></td>
              <td style={{ whiteSpace: 'nowrap' }}>{canEdit && <><button className="icon-btn" title="Thêm trung tâm làm thay" aria-label="Thêm trung tâm làm thay" data-testid={`rt-alt-${o.seq}`} onClick={() => set(k, { alternatives: [...o.alternatives,
                { work_center_id: null, setup_hours: o.setup_hours, run_hours: o.run_hours, crew: o.crew, machines: o.machines }] })}><Shuffle size={13} /></button>
                <button className="icon-btn" title="Bỏ công đoạn" onClick={() => setOps(ops.filter((_, i) => i !== k))}><Trash2 size={13} /></button></>}</td>
            </tr>
            {o.alternatives.map((a, n) => (
              <tr key={n} data-testid={`rt-altrow-${o.seq}`}>
                <td /><td className="muted small" style={{ textAlign: 'right' }}>Làm thay khi trung tâm chính hết giờ</td>
                <td><Combo value={a.work_center_id ? String(a.work_center_id) : null} options={wcOpts.filter((w) => w.value !== String(o.work_center_id))} disabled={!canEdit} dropdownWidth={360} onChange={(v) => setAlt(k, n, { work_center_id: v ? Number(v) : null })} /></td>
                <td><MoneyInput value={a.setup_hours} decimals={3} disabled={!canEdit} onChange={(v) => setAlt(k, n, { setup_hours: v })} /></td>
                {setupGroups.length > 0 && <td />}
                <td><MoneyInput value={a.run_hours} decimals={5} disabled={!canEdit} onChange={(v) => setAlt(k, n, { run_hours: v })} /></td>
                <td><MoneyInput value={a.crew} decimals={2} disabled={!canEdit} onChange={(v) => setAlt(k, n, { crew: v })} /></td>
                <td><MoneyInput value={a.machines} decimals={0} disabled={!canEdit} onChange={(v) => setAlt(k, n, { machines: v })} /></td>
                <td />{moduleOn('quality') && <td />}{floor && moduleOn('quality') && <td />}{floor && <><td /><td /><td /></>}<td /><td>{canEdit && <button className="icon-btn" title="Bỏ trung tâm làm thay" onClick={() => set(k, { alternatives: o.alternatives.filter((_, i) => i !== n) })}><Trash2 size={13} /></button>}</td>
              </tr>))}
          </Fragment>))}
          {ops.length === 0 && <tr><td colSpan={10} className="muted small">Chưa có công đoạn.</td></tr>}
        </tbody>
      </table>
      {canEdit && <button className="btn btn-sm" style={{ marginTop: 6 }} data-testid="rt-add" onClick={() => setOps([...ops, { seq: Math.max(0, ...ops.map((o) => o.seq ?? 0)) + 10,
        name: '', work_center_id: null, setup_hours: 0, run_hours: 0, crew: 1, machines: 1, move_days: 0, note: '', alternatives: [], qc_required: false, qc_plan_id: null, pay_code: null, tool_ids: [], stop_seconds: null,
        sample_plan_id: null, sample_first: false, sample_minutes: null, sample_at_finish: false, sample_every_qty: null, sample_tool_change: false }])}><Plus size={13} /> Thêm công đoạn</button>}
      {smp != null && ops[smp] && <SampleCfgDialog op={ops[smp]} plans={plans} onClose={() => setSmp(null)} onSave={(c) => { if (canEdit) set(smp, c); setSmp(null); }} />}
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12, marginTop: 12 }}>
        <div>
          <div className="toolbar" style={{ padding: 0 }}>
            <label className="tb-field">SL <MoneyInput value={qty} decimals={3} onChange={setQty} /></label>
            <label className="tb-field">Phải xong <DateInput value={due} onChange={setDue} /></label>
            <button className="btn btn-sm" onClick={() => void calcLead()} data-testid="rt-lead">Thời gian sản xuất</button>
          </div>
          {lead && <div className="small" data-testid="rt-lead-result">
            <div className={lead.late ? 'text-err' : ''}>Bắt đầu {fmtDate(lead.start)} — xong {fmtDate(lead.end)}{lead.late ? ' (không kịp ngày phải xong, lập tiến từ hôm nay)' : ''}</div>
            {lead.operations.map((o) => <div key={o.seq}>CĐ {o.seq} {o.name} ({o.work_center_code}, {h(o.hours)} giờ): {fmtDate(o.start)} – {fmtDate(o.end)}</div>)}
          </div>}
        </div>
        <div>
          <div className="toolbar" style={{ padding: 0 }}>
            <label className="tb-field">Cỡ lô <MoneyInput value={lot} decimals={3} onChange={setLot} /></label>
            <button className="btn btn-sm" onClick={() => void calcStd()} data-testid="rt-std">Giá định mức từ quy trình</button>
          </div>
          {std && <div className="small" data-testid="rt-std-result">
            <div>1 sản phẩm: {h(std.machine_hours)} giờ máy, {h(std.labor_hours)} giờ công → nhân công {fmtMoney(std.labor)}, máy {fmtMoney(std.machine)}, sản xuất chung {fmtMoney(std.overhead)}</div>
            <div className="muted">NVL theo giá định mức hiện hành: {std.current ? `${fmtMoney(std.current.material)} (từ ${fmtDate(std.current.effective_from)})` : 'chưa có'}</div>
            {can('cat.edit') && <div style={{ marginTop: 4 }}><label className="tb-field">Áp dụng từ <DateInput value={stdFrom} onChange={setStdFrom} /></label>
              <button className="btn btn-sm" onClick={() => void saveStd()} data-testid="rt-std-save">Lưu vào giá thành định mức</button></div>}
          </div>}
        </div>
      </div>
    </Dialog>
  );
}
