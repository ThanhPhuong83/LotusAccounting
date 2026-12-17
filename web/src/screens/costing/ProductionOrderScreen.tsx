import { useEffect, useMemo, useRef, useState } from 'react';
import { FileWarning, Hammer, CalendarClock, CheckCircle2, ClipboardCheck, GitBranch, ListOrdered, PackageMinus, PackagePlus, Pencil, Plus, QrCode, RefreshCw, RotateCcw, Trash2, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post, put } from '../../lib/api';
import { useBinStock } from '../../lib/binStock';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { ReworkOrderDialog, ReworkReportDialog } from './QualityParts';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { PeggingDialog } from './MrpAdvice';
import '../../styles/plan.css';
import { SerialPickDialog } from '../trade/SerialPickDialog';
import { openTradeVoucher } from '../trade/tradeTypes';
import type { TradePrefill } from '../trade/TradeEditor';
import { DatesDialog, OrderOpsDialog, ReportDialog, closeOp, useOpColumns, type Op, type OpReport } from './OperationsScreen';
import { PRIORITY } from './ScheduleBoard';
import { PlantFilter, usePlants } from '../../lib/plants';

type Status = 'open' | 'done' | 'cancelled';
const STATUS: Record<Status, string> = { open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };
type OrderRow = {
  id: number; code: string; order_date: string; due_date: string | null; job_id: number | null; job_code: string | null; job_name: string | null;
  warehouse_id: number | null; finished_warehouse_id: number | null; status: Status; description: string | null; priority: number; plant_id: number | null; plant_code: string | null; toll_order_id: number | null; toll_order_no: string | null; is_rework: boolean; rework_of_id: number | null; rework_of_code: string | null; products: string;
  planned: number; completed: number; percent: number; overdue: boolean; voucher_count: number;
};
type Line = { id: number; line_no: number; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; note: string | null;
  completed: number; remaining: number; has_norm: boolean; bom_id: number | null; bom: string | null };
type Material = { item_id: number; item_code: string; item_name: string; unit: string; norm_planned: number; norm_completed: number; issued: number;
  to_issue: number; over_norm: number; in_norm: boolean; covered: number; replacing: number; fixed_loss: number; replaces: string[]; has_substitute: boolean };
/** Phụ phẩm, phế liệu của lệnh (266): dự kiến cả lệnh, dự kiến theo SL hoàn thành, đã nhập (đã ghi sổ), đang chờ ghi sổ. */
type Byproduct = { item_id: number; item_code: string; item_name: string; unit: string; planned: number; expected: number; price: number | null; recovered: number; amount: number;
  pending: number; in_norm: boolean };
type Completion = { id: number; line_id: number; completion_date: string; quantity: number; note: string | null; item_code: string; item_name: string; unit: string;
  created_by_name: string | null;
  /** Lô thành phẩm của lần hoàn thành (159); phiếu nhập kho thành phẩm (tính giá thành) đã nhận lô. */
  lot_no: string | null; expiry_date: string | null; receipt_no: string | null;
  /** Phiếu nhập lập ngay khi báo hoàn thành (242): giá tạm tính, đơn giá đang ghi, tháng đã tính giá thành. */
  receipt_voucher_id: number | null; provisional_cost: number | null; unit_cost: number | null; costed: boolean };
type LinkedVoucher = { id: number; voucher_type: string; voucher_no: string; voucher_date: string; description: string | null; status: string; amount: number | null; recovery: boolean };
type Detail = Omit<OrderRow, 'products' | 'planned' | 'completed' | 'overdue' | 'voucher_count'> & {
  lines: Line[]; materials: Material[]; byproducts: Byproduct[]; completions: Completion[]; vouchers: LinkedVoucher[];
  /** Công đoạn của lệnh (162) và báo cáo công đoạn. */
  operations: Op[]; operation_reports: OpReport[];
};
type Tab = 'lines' | 'materials' | 'operations' | 'opreports' | 'completions' | 'vouchers' | 'byproducts';
/** Lập lệnh từ đơn đặt hàng bán (129): vụ việc của đơn, thành phẩm còn phải giao. */
export type ProductionPrefill = { job_id: number | null; description: string; due_date: string | null; lines: { item_id: number; quantity: number }[] };

/**
 * Lệnh sản xuất: thành phẩm cần sản xuất, định mức NVL chụp lại lúc lập lệnh; xuất NVL theo lệnh (phiếu xuất kho Nợ 621, vụ việc của lệnh), báo cáo
 * hoàn thành theo ngày; cuối kỳ màn Tính giá thành lấy SL hoàn thành trong tháng để nhập kho thành phẩm theo giá thành.
 */
export function ProductionOrderScreen() {
  const [drill] = useState(() => takeDrill<{ prefill?: ProductionPrefill; open?: number }>('costing/production-orders'));
  const openId = useRef(drill?.open ?? null);
  const multi = usePlants();
  const [plant, setPlant] = useState<number | null>(null);
  const [status, setStatus] = useState<Status | ''>(drill?.open ? '' : 'open');
  const [rows, setRows] = useState<OrderRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<OrderRow | null>(null);
  const [peg, setPeg] = useState<{ doc: number; title: string } | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [tab, setTab] = useState<Tab>('lines');
  const prefill = drill?.prefill ?? null;
  const [editing, setEditing] = useState<Detail | 'new' | null>(prefill ? 'new' : null);
  const [completing, setCompleting] = useState(false);
  const [selComp, setSelComp] = useState<Completion | null>(null);
  const [selOp, setSelOp] = useState<Op | null>(null);
  const [selRep, setSelRep] = useState<OpReport | null>(null);
  const [opDlg, setOpDlg] = useState<'report' | 'rework' | 'dates' | 'edit' | null>(null);
  const [redo, setRedo] = useState(false);
  const canEdit = can('voucher.edit');
  const opCols = useOpColumns(false);
  const repCols = useMemo<Column<OpReport>[]>(() => [
    { key: 'report_date', title: 'Ngày', type: 'date', width: 90 }, { key: 'item_code', title: 'Thành phẩm', width: 90 },
    { key: 'seq', title: 'CĐ', type: 'number', width: 46 }, { key: 'operation_name', title: 'Công đoạn', width: 160 }, { key: 'work_center_code', title: 'Trung tâm', width: 90 },
    { key: 'good_qty', title: 'Đạt', type: 'number', decimals: 3, width: 90, total: true }, { key: 'scrap_qty', title: 'Hỏng', type: 'number', decimals: 3, width: 80, total: true }, { key: 'rework_qty', title: 'Cần làm lại', type: 'number', decimals: 3, width: 90, total: true },
    { key: 'kind', title: 'Loại', width: 150, value: (r) => (r.qc_check_id ? `Kết luận kiểm ${r.check_no}` : r.is_rework ? 'Làm lại' : r.check_no ? `${r.check_status === 'done' ? 'Đã kiểm' : 'Chờ kiểm'} ${r.check_no}` : '') },
    { key: 'defects', title: 'Lý do', width: 200 }, { key: 'asset_code', title: 'Máy', width: 80 },
    { key: 'machine_hours', title: 'Giờ máy', type: 'number', decimals: 3, width: 86, total: true },
    { key: 'labor_hours', title: 'Giờ công', type: 'number', decimals: 3, width: 86, total: true },
    { key: 'worker', title: 'Tổ / người làm', width: 140 }, { key: 'completion_id', title: 'Hoàn thành', width: 140,
      value: (r) => (r.completion_id ? `Báo hoàn thành${r.lot_no ? ` · lô ${r.lot_no}` : ''}` : '') },
    { key: 'note', title: 'Ghi chú', width: 180 }, { key: 'created_by_name', title: 'Người báo', width: 120 },
  ], []);
  useEffect(() => { setSelOp((o) => (o ? detail?.operations.find((x) => x.id === o.id) ?? null : null)); }, [detail]);

  async function load() {
    setLoading(true);
    try {
      const r = await get<OrderRow[]>('/production-orders', { status: status || undefined });
      setRows(r);
      // Mở từ màn khác (hoạch định nhu cầu): chọn đúng lệnh được bấm.
      const want = openId.current;
      openId.current = null;
      setSel((s) => (want ? r.find((x) => x.id === want) ?? null : s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  const loadDetail = (id: number) => get<Detail>(`/production-orders/${id}`).then(setDetail, () => setDetail(null));
  useEffect(() => {
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [status]);
  useEffect(() => {
    if (sel) void loadDetail(sel.id);
    else setDetail(null);
  }, [sel]);
  const refresh = async () => { await load(); if (sel) await loadDetail(sel.id); };

  const cols = useMemo<Column<OrderRow>[]>(() => [
    { key: 'code', title: 'Số lệnh', width: 110 },
    { key: 'order_date', title: 'Ngày lệnh', type: 'date', width: 90 },
    { key: 'due_date', title: 'Hoàn thành dự kiến', type: 'date', width: 110, cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'priority', title: 'Ưu tiên', width: 74, value: (r) => PRIORITY[r.priority] },
    ...(multi.enabled ? [{ key: 'plant_code', title: 'Nhà máy', width: 80 } as Column<OrderRow>] : []),
    { key: 'products', title: 'Thành phẩm', width: 260 },
    ...(rows.some((r) => r.toll_order_no) ? [{ key: 'toll_order_no', title: 'Đơn gia công', width: 110, render: (r) => r.toll_order_id && <button className="link-btn" onClick={() => drillTo('costing/toll-orders', { open: r.toll_order_id })}>{r.toll_order_no}</button> } as Column<OrderRow>] : []),
    ...(rows.some((r) => r.is_rework) ? [{ key: 'rework_of_code', title: 'Làm lại của', width: 110, value: (r) => (r.is_rework ? r.rework_of_code ?? 'Không rõ lệnh' : '') } as Column<OrderRow>] : []),
    { key: 'job_code', title: 'Vụ việc (đối tượng tính giá)', width: 150, value: (r) => (r.job_code ? `${r.job_code} - ${r.job_name ?? ''}` : '') },
    { key: 'percent', title: '% hoàn thành', width: 96, align: 'right', value: (r) => `${r.percent.toLocaleString('vi-VN')}%` },
    { key: 'voucher_count', title: 'Phiếu kho', type: 'number', width: 76 },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => STATUS[r.status] + (r.overdue ? ' (trễ hạn)' : ''),
      cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'description', title: 'Diễn giải', width: 220 },
  ], [multi.enabled, rows]);
  const lineCols = useMemo<Column<Line>[]>(() => [
    { key: 'item_code', title: 'Mã', width: 90 },
    { key: 'item_name', title: 'Thành phẩm', width: 240, value: (r) => r.item_name + (r.has_norm ? '' : ' (chưa có định mức NVL)') },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'quantity', title: 'SL kế hoạch', type: 'number', decimals: 3, width: 110, total: true },
    { key: 'completed', title: 'Đã hoàn thành', type: 'number', decimals: 3, width: 110, total: true },
    { key: 'remaining', title: 'Còn lại', type: 'number', decimals: 3, width: 110, total: true },
    { key: 'bom', title: 'Định mức', width: 200 },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ], []);
  const matCols = useMemo<Column<Material>[]>(() => [
    { key: 'item_code', title: 'Mã NVL', width: 90 },
    { key: 'item_name', title: 'Nguyên vật liệu', width: 260, value: (r) => r.item_name + (r.replaces.length ? ` (thay cho ${r.replaces.join(', ')})` : r.in_norm ? '' : ' (ngoài định mức)') },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'norm_planned', title: 'Định mức theo kế hoạch', type: 'number', decimals: 3, width: 140 },
    { key: 'issued', title: 'Đã xuất', type: 'number', decimals: 3, width: 110 },
    { key: 'covered', title: 'Đã thay (quy đổi)', type: 'number', decimals: 3, width: 120, value: (r) => Number(r.covered) || null },
    { key: 'to_issue', title: 'Còn phải xuất', type: 'number', decimals: 3, width: 120 },
    { key: 'norm_completed', title: 'Định mức theo SL hoàn thành', type: 'number', decimals: 3, width: 160 },
    { key: 'over_norm', title: 'Chênh lệch (+ vượt)', type: 'number', decimals: 3, width: 130,
      cellClass: (r) => (r.norm_completed > 0 && r.over_norm > 0 ? 'text-err' : undefined) },
  ], []);
  const byCols = useMemo<Column<Byproduct>[]>(() => [
    { key: 'item_code', title: 'Mã', width: 90 },
    { key: 'item_name', title: 'Phụ phẩm, phế liệu', width: 240, value: (r) => r.item_name + (r.in_norm ? '' : ' (ngoài định mức)') },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'planned', title: 'Dự kiến cả lệnh', type: 'number', decimals: 3, width: 120 },
    { key: 'expected', title: 'Dự kiến theo SL hoàn thành', type: 'number', decimals: 3, width: 160 },
    { key: 'recovered', title: 'Đã thu hồi', type: 'number', decimals: 3, width: 110 },
    { key: 'pending', title: 'Phiếu chưa ghi sổ', type: 'number', decimals: 3, width: 120, value: (r) => Number(r.pending) || null },
    { key: 'diff', title: 'Chênh lệch (− thu thiếu)', type: 'number', decimals: 3, width: 150, value: (r) => (r.in_norm ? Number(r.recovered) - Number(r.expected) : null),
      cellClass: (r) => (r.in_norm && Number(r.recovered) < Number(r.expected) ? 'text-err' : undefined) },
    { key: 'price', title: 'Giá ước tính', type: 'money', decimals: 2, width: 110 },
    { key: 'amount', title: 'Giá trị đã thu hồi', type: 'money', width: 130, total: true },
  ], []);
  const compCols = useMemo<Column<Completion>[]>(() => [
    { key: 'completion_date', title: 'Ngày hoàn thành', type: 'date', width: 110 },
    { key: 'item_code', title: 'Mã', width: 90 },
    { key: 'item_name', title: 'Thành phẩm', width: 240 },
    { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 110, total: true },
    { key: 'lot_no', title: 'Số lô', width: 120 },
    { key: 'expiry_date', title: 'Hạn dùng', type: 'date', width: 100 },
    { key: 'receipt_no', title: 'Phiếu nhập kho', width: 120,
      render: (r) => (r.receipt_voucher_id ? <button type="button" className="link-btn" onClick={() => openTradeVoucher('NK', r.receipt_voucher_id!)}>{r.receipt_no}</button> : r.receipt_no) },
    { key: 'provisional_cost', title: 'Giá tạm tính', type: 'money', decimals: 2, width: 110 },
    { key: 'actual_cost', title: 'Giá thành thực tế', type: 'money', decimals: 2, width: 120, value: (r) => (r.receipt_voucher_id && r.costed ? r.unit_cost : null) },
    { key: 'note', title: 'Ghi chú', width: 200 },
    { key: 'created_by_name', title: 'Người báo', width: 140 },
  ], []);
  const vCols = useMemo<Column<LinkedVoucher>[]>(() => [
    { key: 'voucher_no', title: 'Số phiếu', width: 116, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_type', title: 'Loại', width: 150, value: (r) => (r.recovery ? 'Thu hồi phụ phẩm, phế liệu' : r.voucher_type === 'XK' ? 'Xuất NVL' : 'Nhập lại NVL / nhập kho') },
    { key: 'description', title: 'Diễn giải', width: 280 },
    { key: 'amount', title: 'Giá trị', type: 'money', width: 128, total: true },
    { key: 'status', title: 'Trạng thái', width: 100, value: (r) => (r.status === 'posted' ? 'Đã ghi sổ' : 'Chưa ghi sổ') },
  ], []);

  async function setOrderStatus(s: Status) {
    if (!sel) return;
    const ask = s === 'done' ? `Đánh dấu lệnh ${sel.code} đã hoàn thành? Lệnh hoàn thành không nhận thêm phiếu xuất NVL, báo hoàn thành.`
      : s === 'cancelled' ? `Huỷ lệnh ${sel.code}?` : `Mở lại lệnh ${sel.code}?`;
    if (!(await confirmDialog(ask))) return;
    try {
      await post(`/production-orders/${sel.id}/status`, { status: s });
      toast('Đã cập nhật trạng thái lệnh.');
      await refresh();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá lệnh sản xuất ${sel.code}?`, { danger: true }))) return;
    try {
      await del(`/production-orders/${sel.id}`);
      toast('Đã xoá lệnh.');
      setSel(null);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function removeCompletion(c: Completion) {
    if (!(await confirmDialog(`Xoá lần báo hoàn thành ${fmtMoney(c.quantity, 3)} ${c.unit} ${c.item_code} ngày ${fmtDate(c.completion_date)}?${c.receipt_voucher_id ? ` Phiếu nhập kho ${c.receipt_no} cũng bị xoá.` : ''}`))) return;
    try {
      await del(`/production-orders/completions/${c.id}`);
      toast('Đã xoá.');
      await refresh();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function reschedule() {
    if (!detail || !(await confirmDialog(`Lập lại lịch toàn bộ công đoạn của lệnh ${detail.code} (bỏ các ngày đã dời tay)?`))) return;
    try { await post(`/production-ops/orders/${detail.id}/schedule`, {}); toast('Đã lập lại lịch công đoạn.'); await refresh(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function removeReport(r: OpReport) {
    if (!(await confirmDialog(`Xoá báo cáo công đoạn ${r.seq} ${r.operation_name} ngày ${fmtDate(r.report_date)}${r.completion_id ? ' (kèm lần báo hoàn thành thành phẩm)' : ''}?`))) return;
    try { await del(`/production-ops/reports/${r.id}`); toast('Đã xoá báo cáo công đoạn.'); setSelRep(null); await refresh(); } catch (e) { toast(errorText(e), 'error'); }
  }
  /** Phiếu xuất kho NVL còn phải xuất theo định mức: kho NVL của lệnh, Nợ 621, vụ việc của lệnh. */
  const [issuing, setIssuing] = useState<IssuePlan[] | null>(null);
  async function issueMaterials(picked?: { item_id: number; quantity: number }[]) {
    if (!detail) return;
    const need = detail.materials.filter((m) => m.to_issue > 0);
    if (need.length === 0) return toast('NVL đã xuất đủ theo định mức của lệnh.', 'error');
    // Có vật tư khai được thay: xem tồn trước, thiếu thì hỏi thay bằng gì.
    if (!picked && need.some((m) => m.has_substitute)) {
      try {
        const plan = await get<IssuePlan[]>(`/production-orders/${detail.id}/issue-plan`);
        if (plan.some((p) => Number(p.on_hand) < Number(p.to_issue) && p.substitutes.length)) return setIssuing(plan);
      } catch (e) { return toast(errorText(e), 'error'); }
    }
    setIssuing(null);
    const prefill: TradePrefill = {
      head: { voucher_date: isoToday(), posting_date: isoToday(), header_account: '621', description: `Xuất NVL sản xuất theo lệnh ${detail.code}`,
        production_order_id: detail.id },
      lines: (picked ?? need.map((m) => ({ item_id: m.item_id, quantity: m.to_issue }))).map((m) => ({ item_id: m.item_id, warehouse_id: detail.warehouse_id, quantity: m.quantity, job_id: detail.job_id })),
    };
    drillTo('inventory/issues', { prefill });
  }
  /** Phiếu nhập thu hồi (266): điền sẵn số dự kiến theo SL hoàn thành (chưa báo hoàn thành thì theo cả lệnh) trừ số đã nhập; người lập sửa theo số cân thật. */
  function recover() {
    if (!detail) return;
    const started = detail.completions.length > 0;
    const lines = detail.byproducts.filter((b) => b.in_norm).map((b) => ({ item_id: b.item_id, warehouse_id: detail.warehouse_id, job_id: detail.job_id, unit_price: b.price ?? undefined,
      quantity: Math.round((Number(started ? b.expected : b.planned) - Number(b.recovered) - Number(b.pending)) * 1000) / 1000 })).filter((l) => l.quantity > 0);
    const prefill: TradePrefill = {
      head: { voucher_date: isoToday(), posting_date: isoToday(), header_account: '154', description: `Thu hồi phụ phẩm, phế liệu lệnh ${detail.code}`, production_order_id: detail.id, recovery: true },
      lines: lines.length ? lines : [{ warehouse_id: detail.warehouse_id, job_id: detail.job_id }],
    };
    drillTo('inventory/receipts', { prefill });
  }

  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg">
          {(['open', 'done', 'cancelled', ''] as const).map((s) => (
            <button key={s || 'all'} className={status === s ? 'on' : ''} onClick={() => setStatus(s)}>{s ? STATUS[s] : 'Tất cả'}</button>
          ))}
        </div>
        <PlantFilter value={plant} onChange={setPlant} />
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')}><Plus size={14} /> Thêm lệnh</button>
        <button className="btn" disabled={!canEdit || !detail || detail.status === 'cancelled'} onClick={() => detail && setEditing(detail)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <button className="btn" disabled={!canEdit || detail?.status !== 'open'} onClick={() => void issueMaterials()}><PackageMinus size={14} /> Xuất NVL</button>
        <button className="btn" disabled={!canEdit || detail?.status !== 'open'} onClick={recover} data-testid="po-recover" title="Lập phiếu nhập kho phụ phẩm, phế liệu của lệnh"><PackagePlus size={14} /> Nhập thu hồi</button>
        <button className="btn" disabled={!canEdit || detail?.status !== 'open' || !detail.lines.some((l) => !detail.operations.some((o) => o.line_id === l.id))}
          title={detail && detail.lines.every((l) => detail.operations.some((o) => o.line_id === l.id)) ? 'Thành phẩm có công đoạn: báo hoàn thành bằng báo cáo công đoạn cuối' : undefined}
          onClick={() => setCompleting(true)}><ClipboardCheck size={14} /> Báo hoàn thành</button>
        {sel?.status === 'open'
          ? <>
            <button className="btn" disabled={!canEdit} onClick={() => setOrderStatus('done')}><CheckCircle2 size={14} /> Kết thúc lệnh</button>
            <button className="btn" disabled={!canEdit} onClick={() => setOrderStatus('cancelled')}><XCircle size={14} /> Huỷ lệnh</button>
          </>
          : <button className="btn" disabled={!canEdit || !sel} onClick={() => setOrderStatus('open')}><RotateCcw size={14} /> Mở lại</button>}
        <button className="btn" disabled={!canEdit || !detail || detail.status === 'cancelled' || !!detail.toll_order_id || detail.completions.length === 0} onClick={() => setRedo(true)} data-testid="po-redo" title="Lập lệnh làm lại cho hàng đã hoàn thành mà phát hiện lỗi"><Hammer size={14} /> Lệnh làm lại</button>
        {moduleOn('planning') && <button className="btn" disabled={sel?.status !== 'open'} onClick={() => sel && setPeg({ doc: sel.id, title: sel.code })} data-testid="po-peg" title="Lệnh này làm cho đơn bán nào, vật tư lấy từ đâu"><GitBranch size={14} /> Phục vụ ai</button>}
        {moduleOn('shopfloor') && <button className="btn" disabled={!sel || sel.status === 'cancelled'} onClick={() => sel && openPdf(`/shopfloor/orders/${sel.id}/tickets.pdf`, `PhieuCongDoan-${sel.code}.pdf`).catch((e) => toast(errorText(e), 'error'))}
          data-testid="po-tickets" title="In phiếu từng công đoạn có mã QR để công nhân quét ở trạm"><QrCode size={14} /> In phiếu công đoạn</button>}
        <button className="btn" onClick={() => void refresh()} title="Tải lại"><RefreshCw size={14} /></button>
      </div>
      <div className="split-top">
        <DataGrid rows={plant ? rows.filter((r) => r.plant_id === plant) : rows} columns={cols} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
          onOpen={(r) => canEdit && r.status !== 'cancelled' && get<Detail>(`/production-orders/${r.id}`).then(setEditing, (e) => toast(errorText(e), 'error'))}
          storageKey="costing/production-orders" exportName="Lenh san xuat" emptyText="Chưa có lệnh sản xuất" />
      </div>
      <div className="split-bottom">
        <div className="panel-tabs">
          <button className={'tab' + (tab === 'lines' ? ' on' : '')} onClick={() => setTab('lines')}>Thành phẩm {detail ? `— ${detail.code} (${detail.percent.toLocaleString('vi-VN')}%)` : ''}</button>
          <button className={'tab' + (tab === 'materials' ? ' on' : '')} onClick={() => setTab('materials')}>Nguyên vật liệu</button>
          <button className={'tab' + (tab === 'byproducts' ? ' on' : '')} onClick={() => setTab('byproducts')} data-testid="po-tab-by">Phụ phẩm, phế liệu ({detail?.byproducts.length ?? 0})</button>
          <button className={'tab' + (tab === 'operations' ? ' on' : '')} onClick={() => setTab('operations')} data-testid="po-tab-ops">Công đoạn ({detail?.operations.length ?? 0})</button>
          <button className={'tab' + (tab === 'opreports' ? ' on' : '')} onClick={() => setTab('opreports')} data-testid="po-tab-opreports">Báo cáo công đoạn ({detail?.operation_reports.length ?? 0})</button>
          <button className={'tab' + (tab === 'completions' ? ' on' : '')} onClick={() => setTab('completions')}>Báo hoàn thành ({detail?.completions.length ?? 0})</button>
          <button className={'tab' + (tab === 'vouchers' ? ' on' : '')} onClick={() => setTab('vouchers')}>Phiếu kho ({detail?.vouchers.length ?? 0})</button>
          {tab === 'operations' && detail?.status === 'open' && (
            <span style={{ marginLeft: 'auto', display: 'flex', gap: 4 }}>
              <button className="btn btn-sm" disabled={!canEdit || !selOp || selOp.closed} onClick={() => setOpDlg('report')} data-testid="po-op-report"><ClipboardCheck size={13} /> Báo cáo</button>
              <button className="btn btn-sm" disabled={!canEdit || !selOp || selOp.closed || Number(selOp.pending_rework) <= 0} onClick={() => setOpDlg('rework')} data-testid="po-op-rework"><Hammer size={13} /> Báo cáo làm lại</button>
              <button className="btn btn-sm" disabled={!canEdit || !selOp} onClick={() => setOpDlg('dates')}><CalendarClock size={13} /> Dời ngày</button>
              <button className="btn btn-sm" disabled={!canEdit || !selOp} onClick={() => selOp && void closeOp(selOp, () => void refresh())}>
                {selOp?.closed ? 'Mở lại công đoạn' : 'Kết thúc công đoạn'}</button>
              <button className="btn btn-sm" disabled={!canEdit} onClick={() => setOpDlg('edit')} data-testid="po-op-edit"><ListOrdered size={13} /> Sửa công đoạn</button>
              <button className="btn btn-sm" disabled={!canEdit || !detail.operations.length} onClick={() => void reschedule()}><RefreshCw size={13} /> Lập lại lịch</button>
            </span>
          )}
          {tab === 'opreports' && (<>
            {moduleOn('quality') && <button className="btn btn-sm" style={{ marginLeft: 'auto' }} disabled={!can('qc.edit') || !selRep || Number(selRep.scrap_qty) + Number(selRep.rework_qty) <= 0} onClick={() => selRep && drillTo('inventory/ncr', { prefill: { reportId: selRep.id } })}><FileWarning size={13} /> Lập phiếu không phù hợp</button>}
            <button className="btn btn-sm" style={moduleOn('quality') ? undefined : { marginLeft: 'auto' }} disabled={!canEdit || !selRep || !!selRep.parent_id || !!selRep.qc_check_id} onClick={() => selRep && void removeReport(selRep)}>
              <Trash2 size={13} /> Xoá báo cáo đã chọn
            </button>
          </>)}
          {tab === 'completions' && (
            <button className="btn btn-sm" style={{ marginLeft: 'auto' }} disabled={!canEdit || !selComp} onClick={() => selComp && void removeCompletion(selComp)}>
              <Trash2 size={13} /> Xoá lần báo đã chọn
            </button>
          )}
        </div>
        {tab === 'lines' && <DataGrid rows={detail?.lines ?? []} columns={lineCols} rowKey={(r) => r.id} storageKey="costing/production-orders/lines"
          emptyText={sel ? 'Lệnh chưa có thành phẩm' : 'Chọn một lệnh để xem tiến độ'} />}
        {tab === 'materials' && <DataGrid rows={detail?.materials ?? []} columns={matCols} rowKey={(r) => r.item_id} storageKey="costing/production-orders/materials"
          emptyText={sel ? 'Thành phẩm chưa có định mức NVL, chưa xuất NVL theo lệnh' : ''} />}
        {tab === 'byproducts' && <DataGrid rows={detail?.byproducts ?? []} columns={byCols} rowKey={(r) => r.item_id} storageKey="costing/production-orders/byproducts"
          emptyText={sel ? 'Định mức của lệnh không khai phụ phẩm, phế liệu; chưa nhập thu hồi' : ''} />}
        {tab === 'operations' && <DataGrid rows={detail?.operations ?? []} columns={opCols} rowKey={(r) => r.id} storageKey="costing/production-orders/operations"
          selectedKey={selOp?.id ?? null} onSelect={(r) => setSelOp(r ?? null)}
          onOpen={(r) => canEdit && detail?.status === 'open' && !r.closed && (setSelOp(r), setOpDlg('report'))}
          emptyText={sel ? 'Thành phẩm chưa có quy trình công nghệ (khai ở Công đoạn & năng lực, hoặc Sửa công đoạn)' : ''} />}
        {tab === 'opreports' && <DataGrid rows={detail?.operation_reports ?? []} columns={repCols} rowKey={(r) => r.id} storageKey="costing/production-orders/opreports"
          selectedKey={selRep?.id ?? null} onSelect={(r) => setSelRep(r ?? null)} emptyText={sel ? 'Chưa báo cáo công đoạn' : ''} />}
        {tab === 'completions' && <DataGrid rows={detail?.completions ?? []} columns={compCols} rowKey={(r) => r.id} storageKey="costing/production-orders/completions"
          selectedKey={selComp?.id ?? null} onSelect={(r) => setSelComp(r ?? null)} emptyText={sel ? 'Chưa báo hoàn thành' : ''} />}
        {tab === 'vouchers' && <DataGrid rows={detail?.vouchers ?? []} columns={vCols} rowKey={(r) => r.id} storageKey="costing/production-orders/vouchers"
          onOpen={(r) => openTradeVoucher(r.voucher_type, r.id)} emptyText={sel ? 'Chưa có phiếu kho gắn lệnh' : ''} />}
      </div>
      {peg && <PeggingDialog kind="MO" {...peg} onClose={() => setPeg(null)} />}
      {editing && <OrderDialog row={editing === 'new' ? null : editing} prefill={editing === 'new' ? prefill : null} onClose={() => setEditing(null)}
        onDone={async (id) => { setEditing(null); await load(); setSel((s) => (s?.id === id ? { ...s } : s)); if (sel?.id === id) await loadDetail(id); }} />}
      {opDlg === 'report' && selOp && <ReportDialog op={selOp} onClose={() => setOpDlg(null)} onDone={async () => { setOpDlg(null); await refresh(); }} />}
      {opDlg === 'rework' && selOp && <ReworkReportDialog op={selOp} onClose={() => setOpDlg(null)} onDone={async () => { setOpDlg(null); await refresh(); }} />}
      {redo && detail && <ReworkOrderDialog orderId={detail.id} orderCode={detail.code} items={detail.lines} onClose={() => setRedo(false)} onDone={(id) => { setRedo(false); openId.current = id; if (status === '') void load(); else setStatus(''); }} />}
      {opDlg === 'dates' && selOp && <DatesDialog op={selOp} onClose={() => setOpDlg(null)} onDone={async () => { setOpDlg(null); await refresh(); }} />}
      {issuing && detail && <IssueDialog code={detail.code} plan={issuing} onClose={() => setIssuing(null)} onDone={(rows) => void issueMaterials(rows)} />}
      {opDlg === 'edit' && detail && <OrderOpsDialog orderId={detail.id} code={detail.code} lines={detail.lines} ops={detail.operations} onClose={() => setOpDlg(null)}
        onDone={async () => { setOpDlg(null); await refresh(); }} />}
      {completing && detail && <CompletionDialog order={detail} onClose={() => setCompleting(false)}
        onDone={async () => { setCompleting(false); await refresh(); setTab('completions'); }} />}
    </div>
  );
}

type IssuePlan = { item_id: number; item_code: string; item_name: string; unit: string; to_issue: number; on_hand: number; suggest: number;
  substitutes: { item_id: number; item_code: string; item_name: string; unit: string; factor: number; on_hand: number; suggest: number }[] };

/** Vật tư chính không đủ tồn (265): người lập nhập số xuất của vật tư chính và vật tư thay; nút Theo gợi ý điền sẵn số thay. */
function IssueDialog({ code, plan, onClose, onDone }: { code: string; plan: IssuePlan[]; onClose: () => void; onDone: (rows: { item_id: number; quantity: number }[]) => void }) {
  const n3 = (v: number) => fmtMoney(v, 3).replace(/,?0+$/, (m) => (m.startsWith(',') ? '' : m));
  const [q, setQ] = useState<Record<string, number | null>>(() => Object.fromEntries(plan.map((p) => [`${p.item_id}`, Number(p.to_issue)])));
  const val = (k: string) => q[k] ?? 0;
  const suggest = () => setQ(Object.fromEntries(plan.flatMap((p) => [[`${p.item_id}`, Number(p.suggest)], ...p.substitutes.map((s) => [`${p.item_id}:${s.item_id}`, Number(s.suggest) || null] as [string, number | null])] as [string, number | null][])));
  function go() {
    // Một vật tư thay cho nhiều vật tư chính: gộp thành một dòng phiếu.
    const sum = new Map<number, number>();
    for (const [k, v] of Object.entries(q)) if (v) { const id = Number(k.split(':').pop()); sum.set(id, (sum.get(id) ?? 0) + v); }
    onDone([...sum].map(([item_id, quantity]) => ({ item_id, quantity })));
  }
  return (
    <Dialog title={`Xuất vật tư lệnh ${code}: có vật tư không đủ tồn`} onClose={onClose} width={860} footer={<>
      <span className="grow muted small">Số xuất đưa vào phiếu xuất kho, còn sửa được trước khi ghi sổ.</span>
      <button className="btn" onClick={suggest} data-testid="po-issue-suggest">Theo gợi ý</button><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={go} data-testid="po-issue-ok">Lập phiếu xuất</button></>}>
      <table className="plain-table" data-testid="po-issue">
        <thead><tr><th>Vật tư</th><th className="r">Còn phải xuất</th><th className="r">Tồn kho</th><th className="r" style={{ width: 130 }}>Số xuất</th><th>Kết quả</th></tr></thead>
        <tbody>{plan.map((p) => {
          const got = val(`${p.item_id}`) + p.substitutes.reduce((s, x) => s + val(`${p.item_id}:${x.item_id}`) / Number(x.factor), 0);
          const gap = Number(p.to_issue) - got;
          const over = val(`${p.item_id}`) > Number(p.on_hand);
          return [
            <tr key={p.item_id}><td><b>{p.item_code}</b> — {p.item_name}</td><td className="r">{n3(Number(p.to_issue))} {p.unit}</td><td className={'r' + (Number(p.on_hand) < Number(p.to_issue) ? ' text-err' : '')}>{n3(Number(p.on_hand))}</td>
              <td><MoneyInput value={q[`${p.item_id}`] ?? null} decimals={3} onChange={(v) => setQ({ ...q, [`${p.item_id}`]: v })} /></td>
              <td className="small">{over ? <span className="text-err">vượt tồn {n3(val(`${p.item_id}`) - Number(p.on_hand))}</span> : gap > 0.0005 ? <span className="text-err">còn thiếu {n3(gap)} {p.unit}</span> : 'đủ định mức'}</td></tr>,
            ...p.substitutes.map((s) => (
              <tr key={`${p.item_id}:${s.item_id}`}><td style={{ paddingLeft: 28 }}>thay bằng {s.item_code} — {s.item_name} <span className="muted small">(1 {p.unit} = {Number(s.factor).toLocaleString('vi-VN', { maximumFractionDigits: 6 })} {s.unit})</span></td><td /><td className="r">{n3(Number(s.on_hand))}</td>
                <td><MoneyInput value={q[`${p.item_id}:${s.item_id}`] ?? null} decimals={3} onChange={(v) => setQ({ ...q, [`${p.item_id}:${s.item_id}`]: v })} /></td>
                <td className="small">{val(`${p.item_id}:${s.item_id}`) > Number(s.on_hand) ? <span className="text-err">vượt tồn</span> : val(`${p.item_id}:${s.item_id}`) ? `thay được ${n3(val(`${p.item_id}:${s.item_id}`) / Number(s.factor))} ${p.unit}` : Number(s.suggest) ? `gợi ý ${n3(Number(s.suggest))}` : ''}</td></tr>)),
          ];
        })}</tbody>
      </table>
    </Dialog>
  );
}

type EditLine = { item_id: number | null; quantity: number | null; note: string; bom_id: number | null };
type BomOption = { id: number; product_id: number; code: string; name: string; kind: string; is_default: boolean };

function OrderDialog({ row, prefill, onClose, onDone }: { row: Detail | null; prefill?: ProductionPrefill | null; onClose: () => void; onDone: (id: number) => void }) {
  const items = useCatalog('items');
  const jobs = useCatalog('jobs');
  const warehouses = useCatalog('warehouses');
  const multi = usePlants();
  const [plant, setPlant] = useState<number | null>(row?.plant_id ?? null);
  const [f, setF] = useState({
    code: row?.code ?? '', order_date: (row?.order_date?.slice(0, 10) ?? isoToday()) as string | null,
    due_date: (row?.due_date?.slice(0, 10) ?? prefill?.due_date ?? null) as string | null,
    job_id: row?.job_id ?? prefill?.job_id ?? null as number | null, warehouse_id: row?.warehouse_id ?? null as number | null,
    finished_warehouse_id: row?.finished_warehouse_id ?? null as number | null, description: row?.description ?? prefill?.description ?? '', priority: row?.priority ?? 3,
  });
  const [lines, setLines] = useState<EditLine[]>(row?.lines.map((l) => ({ item_id: l.item_id, quantity: l.quantity, note: l.note ?? '', bom_id: l.bom_id }))
    ?? prefill?.lines.map((l) => ({ item_id: l.item_id, quantity: l.quantity, note: '', bom_id: null })) ?? [{ item_id: null, quantity: null, note: '', bom_id: null }]);
  // Bộ định mức có bản hiệu lực tại ngày lệnh; chỉ hỏi khi sản phẩm có từ hai bộ.
  const [boms, setBoms] = useState<BomOption[]>([]);
  useEffect(() => { if (f.order_date) get<BomOption[]>('/boms/options', { date: f.order_date }).then(setBoms, () => undefined); }, [f.order_date]);
  const bomsOf = (id: number | null) => boms.filter((b) => b.product_id === id);
  const pickBom = lines.some((l) => bomsOf(l.item_id).length > 1 || l.bom_id);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const started = !!row && row.completions.length > 0;
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && (i.item_type === 'finished' || i.item_type === 'goods'))
    .map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active || j.id === f.job_id).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs, f.job_id]);
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active && (!plant || w.plant_id === plant)).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses, plant]);
  // Nhiều nhà máy: chọn nhà máy thì điền kho khai ở nhà máy đó.
  function pickPlant(id: number) {
    const p = multi.plants.find((x) => x.id === id);
    setPlant(id);
    setF((x) => ({ ...x, warehouse_id: p?.material_warehouse_id ?? p?.warehouses[0]?.id ?? null, finished_warehouse_id: p?.finished_warehouse_id ?? p?.warehouses[0]?.id ?? null, job_id: multi.plants.some((y) => y.job_id === x.job_id) ? null : x.job_id }));
  }
  useEffect(() => {
    if (row || plant || !multi.enabled) return;
    const p = multi.plants.find((x) => x.is_default);
    if (p) pickPlant(p.id);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [multi]);
  // Kho mặc định: kho đầu tiên.
  useEffect(() => {
    if (row || whOpts.length === 0 || multi.enabled) return;
    setF((x) => ({ ...x, warehouse_id: x.warehouse_id ?? Number(whOpts[0].value), finished_warehouse_id: x.finished_warehouse_id ?? Number(whOpts[0].value) }));
  }, [whOpts, row, multi.enabled]);
  const setLine = (i: number, p: Partial<EditLine>) => setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...p } : l)));

  async function save() {
    const clean = lines.filter((l) => l.item_id || l.quantity);
    if (!f.order_date) return setErr('Nhập ngày lệnh.');
    if (clean.length === 0 || clean.some((l) => !l.item_id || !l.quantity)) return setErr('Nhập thành phẩm và số lượng.');
    setBusy(true);
    setErr('');
    try {
      const body = { ...f, code: f.code.trim() || null, description: f.description || null, plant_id: plant,
        lines: clean.map((l) => ({ item_id: l.item_id, quantity: l.quantity, note: l.note || null, bom_id: l.bom_id })) };
      const r = row ? await put<{ id: number; code: string }>(`/production-orders/${row.id}`, body) : await post<{ id: number; code: string }>('/production-orders', body);
      toast(row ? 'Đã lưu lệnh sản xuất.' : `Đã lập lệnh ${r.code}.`);
      onDone(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={row ? `Lệnh sản xuất ${row.code}` : 'Thêm lệnh sản xuất'} onClose={onClose} width={820}
      footer={<>
        {err ? <div className="form-error grow">{err}</div>
          : <span className="muted small grow">{started ? 'Lệnh đã báo hoàn thành: không đổi thành phẩm; số lượng sửa được nhưng không nhỏ hơn số đã hoàn thành.' : 'Định mức lấy theo bộ đã chọn, không chọn thì bộ mặc định có hiệu lực tại ngày lệnh.'}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button>
      </>}>
      <div className="form-grid">
        <label className="fld"><span>Số lệnh</span><input className="inp" value={f.code} placeholder="Để trống: tự cấp" onChange={(e) => setF((x) => ({ ...x, code: e.target.value }))} /></label>
        <label className="fld"><span>Ngày lệnh<i className="req">*</i></span><DateInput value={f.order_date} onChange={(v) => setF((x) => ({ ...x, order_date: v }))} /></label>
        <label className="fld"><span>Hoàn thành dự kiến</span><DateInput value={f.due_date} onChange={(v) => setF((x) => ({ ...x, due_date: v }))} /></label>
        {multi.enabled && <label className="fld"><span>Nhà máy<i className="req">*</i></span><select className="inp" value={plant ?? ''} onChange={(e) => pickPlant(Number(e.target.value))} data-testid="po-plant">{multi.plants.filter((p) => p.is_active || p.id === plant).map((p) => <option key={p.id} value={p.id}>{p.code} – {p.name}</option>)}</select></label>}
        <label className="fld"><span>Vụ việc (đối tượng tính giá thành)</span>
          <Combo value={f.job_id ? String(f.job_id) : null} options={jobOpts} allowClear dropdownWidth={360} placeholder={multi.enabled && multi.costing ? 'Theo nhà máy' : 'Không theo vụ việc'}
            onChange={(v) => setF((x) => ({ ...x, job_id: v ? Number(v) : null }))} /></label>
        <label className="fld"><span>Kho xuất NVL</span>
          <Combo value={f.warehouse_id ? String(f.warehouse_id) : null} options={whOpts} allowClear onChange={(v) => setF((x) => ({ ...x, warehouse_id: v ? Number(v) : null }))} /></label>
        <label className="fld"><span>Kho nhập thành phẩm</span>
          <Combo value={f.finished_warehouse_id ? String(f.finished_warehouse_id) : null} options={whOpts} allowClear
            onChange={(v) => setF((x) => ({ ...x, finished_warehouse_id: v ? Number(v) : null }))} /></label>
        <label className="fld"><span>Mức ưu tiên khi xếp lịch</span>
          <select className="inp" value={f.priority} onChange={(e) => setF((x) => ({ ...x, priority: Number(e.target.value) }))} data-testid="po-priority">{Object.entries(PRIORITY).map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></label>
        <label className={'fld ' + (multi.enabled ? 'span3' : 'span2')}><span>Diễn giải</span><input className="inp" value={f.description} maxLength={500} onChange={(e) => setF((x) => ({ ...x, description: e.target.value }))} /></label>
      </div>
      <table className="mini-table" style={{ marginTop: 10 }}>
        <thead><tr><th style={{ width: 36 }}>#</th><th>Thành phẩm</th><th className="num" style={{ width: 150 }}>Số lượng</th>{pickBom && <th style={{ width: 190 }}>Bộ định mức</th>}<th>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>
          {lines.map((l, i) => (
            <tr key={i}>
              <td>{i + 1}</td>
              <td><Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} disabled={started} dropdownWidth={420} placeholder="Gõ mã hoặc tên thành phẩm…"
                onChange={(v) => setLine(i, { item_id: v ? Number(v) : null, bom_id: null })} /></td>
              <td><MoneyInput value={l.quantity} decimals={3} onChange={(v) => setLine(i, { quantity: v })} /></td>
              {pickBom && <td><select className="inp" data-testid={`po-bom-${i}`} disabled={started} value={l.bom_id ?? ''} onChange={(e) => setLine(i, { bom_id: e.target.value ? Number(e.target.value) : null })}>
                <option value="">{row ? 'Giữ định mức đã chụp' : 'Mặc định'}</option>
                {bomsOf(l.item_id).map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}{b.is_default ? ' (mặc định)' : b.kind === 'trial' ? ' (làm thử)' : ''}</option>)}
                {l.bom_id && !bomsOf(l.item_id).some((b) => b.id === l.bom_id) && <option value={l.bom_id}>Bộ lúc lập lệnh (đã ngừng)</option>}
              </select></td>}
              <td><input className="inp" value={l.note} onChange={(e) => setLine(i, { note: e.target.value })} /></td>
              <td>{!started && lines.length > 1 && <button className="icon-btn" onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><Trash2 size={13} /></button>}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {!started && <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => setLines((ls) => [...ls, { item_id: null, quantity: null, note: '', bom_id: null }])}><Plus size={13} /> Thêm dòng</button>}
    </Dialog>
  );
}

/** Giá tạm tính gợi ý khi đơn vị nhập kho thành phẩm ngay lúc báo hoàn thành (242). */
export type ProvisionalCosts = { enabled: boolean; lines: { line_id: number; unit_cost: number | null; source: string | null }[] };

function CompletionDialog({ order, onClose, onDone }: { order: Detail; onClose: () => void; onDone: () => void }) {
  // Thành phẩm có công đoạn (162) báo hoàn thành bằng báo cáo công đoạn cuối.
  const plain = order.lines.filter((l) => !order.operations.some((o) => o.line_id === l.id));
  const [date, setDate] = useState<string | null>(isoToday());
  const [qty, setQty] = useState<Record<number, number | null>>(() => Object.fromEntries(plain.map((l) => [l.id, l.remaining || null])));
  const [note, setNote] = useState('');
  const [lot, setLot] = useState<Record<number, { lot_no: string; expiry_date: string | null }>>({});
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const items = useCatalog('items');
  // Thành phẩm theo dõi lô / hạn dùng (159): mỗi lần hoàn thành là một lô — số lô trống thì tự sinh theo mẫu ở Tuỳ chọn đơn vị.
  const flags = (itemId: number) => { const it = items.find((x) => x.id === itemId); return { lot: !!it?.track_lot, exp: !!it?.track_expiry }; };
  const anyLot = plain.some((l) => flags(l.item_id).lot || flags(l.item_id).exp);
  // Nhập kho ngay khi báo hoàn thành (242): giá tạm tính, serial, vị trí của phiếu nhập.
  const [prov, setProv] = useState<ProvisionalCosts | null>(null);
  const [rec, setRec] = useState<Record<number, { unit_cost: number | null; serials: string[]; bin_id: number | null }>>({});
  const [serialOf, setSerialOf] = useState<number | null>(null);
  const recOf = (id: number) => rec[id] ?? { unit_cost: null, serials: [], bin_id: null };
  const setRecOf = (id: number, p: Partial<ReturnType<typeof recOf>>) => setRec((m) => ({ ...m, [id]: { ...(m[id] ?? { unit_cost: null, serials: [], bin_id: null }), ...p } }));
  useEffect(() => {
    get<ProvisionalCosts>(`/production-orders/${order.id}/provisional-costs`, { date }).then(setProv, (e) => setErr(errorText(e)));
  }, [order.id, date]);
  const receive = !!prov?.enabled;
  const bs = useBinStock(date);
  const wh = order.finished_warehouse_id ?? bs.defaultWh;
  const bins = receive && bs.whHasBins(wh);
  const isSerial = (itemId: number) => !!items.find((x) => x.id === itemId)?.track_serial;
  const anySerial = receive && plain.some((l) => isSerial(l.item_id));
  async function save() {
    if (!date) return setErr('Nhập ngày hoàn thành.');
    const lines = plain.filter((l) => (qty[l.id] ?? 0) > 0).map((l) => ({
      line_id: l.id, quantity: qty[l.id], note: note || null,
      lot_no: flags(l.item_id).lot || flags(l.item_id).exp ? (lot[l.id]?.lot_no ?? '').trim() || null : null,
      expiry_date: flags(l.item_id).exp ? lot[l.id]?.expiry_date ?? null : null,
      ...(receive ? { unit_cost: recOf(l.id).unit_cost, serials: isSerial(l.item_id) ? recOf(l.id).serials : null, bin_id: bins ? recOf(l.id).bin_id : null } : {}),
    }));
    if (lines.length === 0) return setErr('Nhập số lượng hoàn thành.');
    const noExp = lines.find((x) => flags(plain.find((l) => l.id === x.line_id)!.item_id).exp && !x.expiry_date);
    if (noExp) return setErr(`${plain.find((l) => l.id === noExp.line_id)?.item_code}: thành phẩm theo dõi hạn dùng — nhập hạn dùng của lô.`);
    setBusy(true);
    setErr('');
    try {
      const r = await post<{ receipts: string[]; notes?: string[] }>(`/production-orders/${order.id}/completions`, { date, lines });
      if (r?.notes?.length) toast(`Đã báo hoàn thành. ${r.notes.join(' ')}`, 'warn');
      else toast(r?.receipts?.length ? `Đã báo hoàn thành và nhập kho ${r.receipts.join(', ')} theo giá tạm tính.` : 'Đã báo hoàn thành.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Báo hoàn thành — lệnh ${order.code}`} onClose={onClose} width={Math.min(1180, (anyLot ? 900 : 680) + (receive ? 150 : 0) + (anySerial ? 90 : 0) + (bins ? 150 : 0))}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">{receive ? 'Lưu là ghi sổ phiếu nhập kho theo giá tạm tính; tính giá thành tháng sẽ thay bằng giá thực tế.'
          : 'Cuối tháng, màn Tính giá thành lấy SL hoàn thành để nhập kho thành phẩm.'}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button>
      </>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày hoàn thành<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <table className="mini-table" style={{ marginTop: 10 }}>
        <thead><tr><th>Thành phẩm</th><th className="num">Kế hoạch</th><th className="num">Đã hoàn thành</th><th className="num" style={{ width: 160 }}>Hoàn thành lần này</th>
          {anyLot && <><th style={{ width: 130 }} title="Số lô thành phẩm của lần hoàn thành — theo dõi lô để trống thì tự sinh">Số lô</th><th style={{ width: 130 }}>Hạn dùng</th></>}
          {receive && <th style={{ width: 140 }} title="Đơn giá nhập kho tạm tính; trống = giá gợi ý">Giá tạm tính</th>}{anySerial && <th style={{ width: 80 }}>Serial</th>}
          {bins && <th style={{ width: 140 }}>Để vào vị trí</th>}</tr></thead>
        <tbody>
          {plain.map((l) => {
            const f = flags(l.item_id);
            const cur = lot[l.id] ?? { lot_no: '', expiry_date: null };
            return (
              <tr key={l.id}>
                <td>{l.item_code} - {l.item_name} ({l.unit})</td>
                <td className="num">{fmtMoney(l.quantity, 3)}</td><td className="num">{fmtMoney(l.completed, 3)}</td>
                <td><MoneyInput value={qty[l.id] ?? null} decimals={3} onChange={(v) => setQty((q) => ({ ...q, [l.id]: v }))} /></td>
                {anyLot && (f.lot || f.exp
                  ? <>
                      <td><input className="inp" value={cur.lot_no} maxLength={60} placeholder={f.lot ? 'trống = tự sinh' : 'Số lô'} aria-label={`Số lô ${l.item_code}`}
                        onChange={(e) => setLot((m) => ({ ...m, [l.id]: { ...cur, lot_no: e.target.value } }))} /></td>
                      <td>{f.exp ? <DateInput value={cur.expiry_date} onChange={(v) => setLot((m) => ({ ...m, [l.id]: { ...cur, expiry_date: v } }))} /> : <span className="muted small">—</span>}</td>
                    </>
                  : <><td><span className="muted small">—</span></td><td /></>)}
                {receive && (() => {
                  const s = prov!.lines.find((x) => x.line_id === l.id);
                  return <td data-testid={`cp-cost-${l.item_code}`}><MoneyInput value={recOf(l.id).unit_cost} decimals={2} placeholder={s?.unit_cost ? fmtMoney(s.unit_cost, 2) : 'Nhập giá'}
                    onChange={(v) => setRecOf(l.id, { unit_cost: v })} /><div className="muted small">{recOf(l.id).unit_cost ? 'nhập tay' : s?.source ?? 'chưa có giá gợi ý'}</div></td>;
                })()}
                {anySerial && <td>{isSerial(l.item_id)
                  ? <button type="button" className={'link-btn small ' + (recOf(l.id).serials.length === Number(qty[l.id] ?? 0) ? 'link' : 'text-err')} onClick={() => setSerialOf(l.id)}>
                      {recOf(l.id).serials.length}/{fmtMoney(qty[l.id] ?? 0, 0)}</button>
                  : <span className="muted small">—</span>}</td>}
                {bins && <td><Combo value={recOf(l.id).bin_id ? String(recOf(l.id).bin_id) : null} options={bs.options(wh, l.item_id, recOf(l.id).bin_id)} showValue allowClear
                  dropdownWidth={300} placeholder="Vị trí…" onChange={(v) => setRecOf(l.id, { bin_id: v ? Number(v) : null })} /></td>}
              </tr>
            );
          })}
        </tbody>
      </table>
      {serialOf != null && (() => {
        const l = plain.find((x) => x.id === serialOf)!;
        return <SerialPickDialog itemId={l.item_id} itemLabel={l.item_code} mode="in" warehouseId={wh} date={date} voucherId={null} partnerId={null} quantity={Number(qty[l.id] ?? 0)}
          value={recOf(l.id).serials} onClose={() => setSerialOf(null)} onOk={(s) => { setRecOf(l.id, { serials: s }); setSerialOf(null); }} />;
      })()}
    </Dialog>
  );
}

/** Ô chọn lệnh sản xuất trên phiếu xuất / nhập kho (lệnh đang thực hiện; giữ lệnh đã chọn). */
export function ProductionOrderCombo({ value, onChange }: { value: number | null; onChange: (v: number | null) => void }) {
  const [all, setAll] = useState<{ id: number; code: string; status: Status; products: string | null; description: string | null }[]>([]);
  useEffect(() => {
    get<typeof all>('/production-orders/options').then(setAll, () => undefined);
  }, []);
  const opts = useMemo<ComboOption[]>(() => all.filter((o) => o.status === 'open' || o.id === value)
    .map((o) => ({ value: String(o.id), code: o.code, label: `${o.code} · ${o.products ?? o.description ?? ''}` })), [all, value]);
  return <Combo value={value ? String(value) : null} options={opts} allowClear dropdownWidth={460} placeholder="Không theo lệnh"
    onChange={(v) => onChange(v ? Number(v) : null)} />;
}
