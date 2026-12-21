import { useCallback, useEffect, useMemo, useState } from 'react';
import { BadgePercent, ClipboardList, Factory, FileCheck2, FilePlus2, GitBranch, Mail, Paperclip, Pencil, Plus, Printer, RefreshCw, Route, Save, Scale, Target, Trash2, Truck } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put, openPdf } from '../../lib/api';
import { OrderMailDialog } from './OrderMailDialog';
import { QuoteRequestDialog } from './QuoteRequestDialog';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday, isoYearStart, fmtDateTime } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { PeggingDialog } from '../costing/MrpAdvice';
import '../../styles/plan.css';
import { TRADE_TYPES, calcLine } from './tradeTypes';
import { applyPromotions, saveWithPromoOverride } from './promotions';
import { lineFromDelivery, loadPendingDeliveries, waitingPod } from './deliveries';
import type { TradePrefill } from './TradeEditor';
import { CreditNotice, saveWithCreditOverride } from './CreditNotice';
import { BudgetNotice, saveWithBudgetOverride, useExpenseItems } from './BudgetNotice';
import { RiskNotice } from './RiskNotice';
import { AttachmentPanel, AttachmentsDialog, FileCountCell, finishPending } from '../../components/Attachments';
import { ApprovalPanel, type ApprovalDoc } from '../../components/ApprovalPanel';
import { ContractCombo } from './ContractScreen';
import { OrderJobDialog, createOrderJob } from './OrderJobDialog';
import type { ProductionPrefill } from '../costing/ProductionOrderScreen';
import { QuoteCompareDialog } from './QuoteCompareDialog';
import { AtpNotice } from './AtpNotice';

/** SO đơn bán, PO đơn mua, QT báo giá bán, PR đề nghị mua hàng, RQ báo giá nhà cung cấp (142). */
type Kind = 'SO' | 'PO' | 'QT' | 'PR' | 'RQ';
type Status = 'draft' | 'open' | 'done' | 'cancelled';
const ORDER_STATUS: Record<Status, string> = { draft: 'Nháp', open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };
const QUOTE_STATUS: Record<Status, string> = { draft: 'Nháp', open: 'Chờ khách', done: 'Đã chốt đơn', cancelled: 'Không thành' };
const REQUEST_STATUS: Record<Status, string> = { draft: 'Nháp', open: 'Chờ đặt mua', done: 'Đã đặt mua đủ', cancelled: 'Huỷ' };
const RFQ_STATUS: Record<Status, string> = { draft: 'Nháp', open: 'Chờ chọn', done: 'Đã lập đơn mua', cancelled: 'Không chọn' };
const statusNames = (kind: Kind) => (kind === 'QT' ? QUOTE_STATUS : kind === 'PR' ? REQUEST_STATUS : kind === 'RQ' ? RFQ_STATUS : ORDER_STATUS);
const SCREEN: Record<Kind, string> = { SO: 'sales/orders', PO: 'purchase/orders', QT: 'sales/quotes', PR: 'purchase/requests', RQ: 'purchase/supplier-quotes' };
/** Nhãn theo loại: tên màn, danh từ ngắn / đầy đủ (chữ thường), số, ngày, đối tượng. */
const META: Record<Kind, { title: string; noun: string; full: string; no: string; date: string; partner: string; partnerCode: string }> = {
  SO: { title: 'Đơn đặt hàng (bán)', noun: 'đơn', full: 'đơn đặt hàng', no: 'Số đơn', date: 'Ngày đặt', partner: 'Khách hàng', partnerCode: 'Mã khách' },
  PO: { title: 'Đơn mua hàng', noun: 'đơn', full: 'đơn mua hàng', no: 'Số đơn', date: 'Ngày đặt', partner: 'Nhà cung cấp', partnerCode: 'Mã NCC' },
  QT: { title: 'Báo giá', noun: 'báo giá', full: 'báo giá', no: 'Số báo giá', date: 'Ngày báo giá', partner: 'Khách hàng', partnerCode: 'Mã khách' },
  PR: { title: 'Đề nghị mua hàng', noun: 'đề nghị', full: 'đề nghị mua hàng', no: 'Số đề nghị', date: 'Ngày đề nghị', partner: 'Người đề nghị', partnerCode: 'Mã NV' },
  RQ: { title: 'Báo giá nhà cung cấp', noun: 'báo giá NCC', full: 'báo giá nhà cung cấp', no: 'Số báo giá', date: 'Ngày báo giá', partner: 'Nhà cung cấp', partnerCode: 'Mã NCC' },
};
const cap = (t: string) => t.charAt(0).toUpperCase() + t.slice(1);
const STATUS_CLASS: Record<Status, string> = { draft: 'badge-warn', open: 'badge', done: 'badge-ok', cancelled: 'badge-err' };

type Row = {
  id: number; order_no: string; order_date: string; delivery_date: string | null; partner_id: number; partner_code: string; partner_name: string;
  description: string | null; status: Status; auto_done?: boolean; total_goods: number; total_discount: number; total_vat: number; total_amount: number;
  /** invoiced_qty: theo hoá đơn đã ghi sổ; draft_invoiced_qty: trên hoá đơn nháp (chưa tính là đã lập). */
  ordered_qty: number; invoiced_qty: number; draft_invoiced_qty?: number; delivered_qty?: number; draft_delivered_qty?: number; vouchers: string | null; currency: string; exchange_rate: number;
  valid_until: string | null; salesperson_id: number | null; salesperson_code?: string | null; salesperson_name?: string | null; contract_id?: number | null;
  source_order_no: string | null; converted_order_no: string | null; file_count: number; emailed_at?: string | null; emailed_to?: string | null; asked_count?: number;
  /** Đơn bán: vụ việc (đối tượng tập hợp chi phí) của đơn (129). */
  job_id?: number | null; job_code?: string | null; job_name?: string | null;
  /** Báo giá NCC / đơn mua theo đề nghị mua hàng; đề nghị: đã đặt mua, số báo giá NCC, các đơn mua (142). */
  request_id?: number | null; request_no?: string | null; purchased_qty?: number; quote_count?: number; purchase_orders?: string | null;
};
type Line = {
  id?: number; item_id: number | null; item_code?: string; item_name?: string; unit?: string; item_type?: string; description: string | null;
  quantity: number | null; unit_price: number | null; amount?: number; discount_rate: number | null; discount_amount: number | null;
  vat_rate: number | null; vat_amount?: number; invoiced_qty?: number;
  /** Số lượng trên hoá đơn nháp lập theo dòng đơn — chưa tính là đã lập hoá đơn, nhưng không lập trùng. */
  draft_invoiced_qty?: number;
  /** Đơn bán: số đã xuất kho cho khách (phiếu giao hàng + hoá đơn xuất thẳng, 141). */
  delivered_qty?: number;
  /** Đơn bán: số trên phiếu giao / hoá đơn xuất thẳng còn nháp — chưa tính là đã giao, nhưng không lập trùng. */
  draft_delivered_qty?: number;
  /** Báo giá NCC / đơn mua: dòng đề nghị mua tương ứng; đề nghị: đã đặt mua, số báo giá NCC của dòng (142). */
  request_line_id?: number | null; purchased_qty?: number; quote_count?: number;
  /** Đơn bán / báo giá: chương trình khuyến mại của dòng (chiết khấu / hàng tặng giá 0). */
  promotion_id?: number | null; promotion_code?: string | null;
  /** Mã thống kê của dòng — chuyển sang hoá đơn / đơn lập từ báo giá. */
  stat_code_id?: number | null; stat_code_code?: string | null;
  /** Kho nhận của dòng đề nghị mua, đơn mua; kho xuất của dòng đơn bán (258) — chuyển sang đơn mua, hoá đơn, phiếu giao. */
  warehouse_id?: number | null; warehouse_code?: string | null;
  /** Đề nghị mua / báo giá NCC / đơn mua (165): vụ việc, khoản mục phí của dòng — so ngân sách, chuyển sang hoá đơn mua. */
  job_id?: number | null; job_code?: string | null; expense_item_id?: number | null; expense_item_code?: string | null;
  /** Đơn vị quy đổi (140): trên form quantity / unit_price theo đơn vị này; máy chủ trả uom_qty / uom_price, quantity / invoiced_qty theo đơn vị cơ bản. */
  uom?: string | null; uom_factor?: number | null; uom_qty?: number | null; uom_price?: number | null;
  /** Chỉ trên form: giá lấy từ bảng giá. */
  auto_price?: boolean; price_list_code?: string | null;
};
type PriceHit = { price: number; discount_rate: number; price_list_code: string } | null;
type Detail = { header: Row & { partner_address: string | null }; lines: Line[] };
/** Lập đơn từ màn khác (vd cơ hội CRM thắng): điền sẵn khách + diễn giải; lưu xong gắn đơn vào cơ hội. */
export type OrderPrefill = {
  partner_id: number | null; description: string; opportunity_id?: number;
  /** Lập đơn từ báo giá: chép dòng hàng, NV bán hàng, loại tiền; lưu xong báo giá chuyển "Đã chốt đơn". */
  source_order_id?: number; source_order_no?: string; salesperson_id?: number | null; currency?: string; exchange_rate?: number; lines?: Line[];
  /** Lập đơn từ hợp đồng (109). */
  contract_id?: number | null;
  /** Báo giá NCC / đơn mua theo đề nghị mua hàng (142). */
  request_id?: number | null; request_no?: string | null;
};

/** Số lượng đã có hoá đơn theo dòng đơn, kể cả hoá đơn nháp — dùng khi lập tiếp chứng từ / khoá dòng để không lập trùng. */
const billedQty = (l: Line) => Number(l.invoiced_qty ?? 0) + Number(l.draft_invoiced_qty ?? 0);
/** Số đã giao theo dòng đơn bán, kể cả chứng từ nháp — dùng khi lập tiếp phiếu giao / hoá đơn để không lập trùng. */
const shippedQty = (l: Line) => Number(l.delivered_qty ?? 0) + Number(l.draft_delivered_qty ?? 0);

/** Phần còn lại của dòng đơn (đặt − done, theo đơn vị cơ bản) quy theo đơn vị quy đổi (nếu số lượng quy ra đơn vị đó có tối đa 3 số lẻ). */
function uomRemaining(l: Line, done = billedQty(l)): Partial<Line> {
  if (!l.uom) return {};
  const f = Number(l.uom_factor) || 1;
  const left = (Number(l.quantity) - done) / f;
  if (Math.abs(left * 1000 - Math.round(left * 1000)) > 1e-6) return {};
  return { uom: l.uom, uom_factor: f, quantity: Math.round(left * 1000) / 1000, unit_price: Number(l.uom_price) };
}

export function OrderScreen({ kind }: { kind: Kind }) {
  const sale = kind === 'SO' || kind === 'QT';
  const quote = kind === 'QT';
  const req = kind === 'PR';
  const rfq = kind === 'RQ';
  const M = META[kind];
  const STATUS = statusNames(kind);
  const title = M.title;
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(`${new Date().getFullYear()}-12-31`);
  const [status, setStatus] = useState('');
  const [rows, setRows] = useState<Row[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Row | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [drill] = useState(() => takeDrill<{ prefill?: OrderPrefill; open?: number }>(SCREEN[kind]));
  const [editor, setEditor] = useState<{ id: number | null; prefill?: OrderPrefill } | null>(
    drill?.open ? { id: drill.open } : drill?.prefill ? { id: null, prefill: drill.prefill } : null);
  const canEdit = can('voucher.edit');
  const [mailOf, setMailOf] = useState<Row | null>(null);
  const [filesOf, setFilesOf] = useState<Row | null>(null);
  const [jobOf, setJobOf] = useState<Row | null>(null);
  const [pegOf, setPegOf] = useState<Row | null>(null);
  /** Truy nhu cầu (268): đơn bán lấy hàng từ đâu; đơn mua, đề nghị mua đang phục vụ đơn bán nào. */
  /** Hành trình đơn (đơn bán / đơn mua): màn xem đơn đã tới bước nào. */
  const journey = kind === 'SO' ? 'sales/order-journey' : kind === 'PO' ? 'purchase/order-journey' : null;
  const pegging = moduleOn('planning') && (kind === 'SO' || kind === 'PO' || kind === 'PR');
  const [askOf, setAskOf] = useState<Row | null>(null);
  const [compareOf, setCompareOf] = useState<Row | null>(null);
  const so = kind === 'SO';

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<Row[]>('/orders', { kind, from, to, status: status || null });
      setRows(data);
      setSel((s) => data.find((r) => r.id === (selectId ?? s?.id)) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [kind, from, to, status]);

  useEffect(() => {
    load();
  }, [load]);

  useEffect(() => {
    if (!sel) return setDetail(null);
    let alive = true;
    get<Detail>(`/orders/${sel.id}`).then((d) => alive && setDetail(d), (e) => toast(errorText(e), 'error'));
    return () => {
      alive = false;
    };
  }, [sel]);

  async function remove(r: Row) {
    if (!(await confirmDialog(<>Xoá đơn <b>{r.order_no}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/orders/${r.id}`);
      toast('Đã xoá đơn.');
      setSel(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function changeStatus(r: Row, s: Status) {
    try {
      await saveWithPromoOverride((promo_override) => saveWithBudgetOverride((budget_override_reason) => saveWithCreditOverride((credit_override) =>
        put(`/orders/${r.id}/status`, { status: s, budget_override_reason, credit_override, promo_override }))));
      toast('Đã cập nhật trạng thái.');
      load(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Lập hoá đơn bán/mua cho phần còn lại của đơn. */
  /** Đơn / báo giá thuộc quy trình phê duyệt mà chưa duyệt xong → báo, không lập tiếp (máy chủ cũng chặn). */
  const mailable = quote || kind === 'SO' || kind === 'PO';
  /** Đơn gửi đi được: không còn nháp, chưa huỷ (chưa duyệt thì máy chủ chặn). */
  const sent = (r: Row) => r.status === 'open' || r.status === 'done';
  const print = (r: Row) => openPdf(`/orders/${r.id}/pdf`, `${r.order_no}.pdf`).catch((e) => toast(errorText(e), 'error'));

  async function approvedOrWarn(r: Row) {
    const a = await get<ApprovalDoc>('/approvals/doc', { orderId: r.id });
    if (!a.rule || a.approved) return true;
    toast(`${cap(M.noun)} ${r.order_no} cần được duyệt theo quy trình "${a.rule.name}" trước — mở ${M.noun}, bấm Gửi duyệt.`, 'error');
    return false;
  }

  async function makeInvoice(r: Row) {
    try {
      if (!(await approvedOrWarn(r))) return;
      const d = await get<Detail>(`/orders/${r.id}`);
      if (!d.lines.some((l) => (l.quantity ?? 0) - billedQty(l) > 0)) {
        return toast(d.lines.some((l) => Number(l.draft_invoiced_qty ?? 0) > 0)
          ? 'Phần còn lại của đơn đã nằm trên hoá đơn nháp — mở hoá đơn nháp để ghi sổ (hoá đơn nháp chưa tính là đã lập).'
          : 'Đơn đã lập hoá đơn đủ số lượng.', 'error');
      }
      // Đơn bán: phần đã giao bằng phiếu giao hàng chưa lập hoá đơn → lấy từ phiếu giao (không xuất kho lại); phần chưa giao → xuất thẳng trên hoá đơn (141).
      const ids = new Set(d.lines.map((l) => l.id));
      const pend = sale ? (await loadPendingDeliveries(d.header.partner_id)).filter((p) => p.order_line_id && ids.has(p.order_line_id)) : [];
      const wait = waitingPod(pend);
      if (wait) return toast(wait, 'error');
      const done = (l: Line) => (sale && l.delivered_qty != null ? shippedQty(l) : billedQty(l));
      const remaining = d.lines.filter((l) => (l.quantity ?? 0) - done(l) > 0);
      const type = sale ? 'HD' : 'MH';
      const prefill: TradePrefill = {
        head: {
          partner_id: d.header.partner_id, partner_name: d.header.partner_name, partner_address: d.header.partner_address ?? '',
          description: `${sale ? 'Bán hàng' : 'Mua hàng'} theo đơn ${d.header.order_no}`, order_id: d.header.id, order_no: d.header.order_no,
          currency: d.header.currency ?? 'VND', exchange_rate: Number(d.header.exchange_rate) || 1,
          ...(sale ? { salesperson_id: d.header.salesperson_id ?? null } : {}),
          contract_id: d.header.contract_id ?? null,
        },
        lines: [...pend.map((p) => {
          const ol = d.lines.find((l) => l.id === p.order_line_id);
          return { ...lineFromDelivery(p, null, null), ...(ol ? { stat_code_id: ol.stat_code_id ?? null, promotion_id: ol.promotion_id ?? null, promotion_code: ol.promotion_code ?? null } : {}) };
        }), ...remaining.map((l) => ({
          item_id: l.item_id, quantity: Number(l.quantity) - done(l), unit_price: Number(l.unit_price),
          // Đơn theo đơn vị quy đổi: còn lại quy ra đơn vị đó nếu chia hết tới 3 số lẻ, không thì theo đơn vị cơ bản.
          ...uomRemaining(l, done(l)),
          discount_rate: Number(l.discount_rate) || null, discount_amount: Number(l.discount_rate) ? null : Number(l.discount_amount) || null,
          vat_rate: l.vat_rate === null ? null : Number(l.vat_rate), description: l.description, order_line_id: l.id ?? null, stat_code_id: l.stat_code_id ?? null,
          ...(l.warehouse_id ? { warehouse_id: l.warehouse_id } : {}),
          ...(sale ? { promotion_id: l.promotion_id ?? null, promotion_code: l.promotion_code ?? null } : { job_id: l.job_id ?? null, expense_item_id: l.expense_item_id ?? null }),
        }))],
      };
      drillTo(TRADE_TYPES[type].screen, { prefill });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Đơn bán → phiếu giao hàng cho phần chưa giao (141): xuất kho trước, lập hoá đơn sau từ phiếu giao. */
  async function makeDelivery(r: Row) {
    try {
      if (!(await approvedOrWarn(r))) return;
      const d = await get<Detail>(`/orders/${r.id}`);
      const done = (l: Line) => shippedQty(l);
      const remaining = d.lines.filter((l) => l.item_id && (l.quantity ?? 0) - done(l) > 0);
      if (remaining.length === 0) {
        return toast(d.lines.some((l) => Number(l.draft_delivered_qty ?? 0) > 0)
          ? 'Phần còn lại của đơn đã nằm trên phiếu giao / hoá đơn nháp — mở chứng từ nháp để ghi sổ (chứng từ nháp chưa tính là đã giao).'
          : 'Đơn đã giao đủ số lượng.', 'error');
      }
      const prefill: TradePrefill = {
        head: {
          delivery: true, header_account: '157', partner_id: d.header.partner_id, partner_name: d.header.partner_name, partner_address: d.header.partner_address ?? '',
          description: `Giao hàng theo đơn ${d.header.order_no}`, order_id: d.header.id, order_no: d.header.order_no,
        },
        lines: remaining.map((l) => ({
          item_id: l.item_id, quantity: Number(l.quantity) - done(l), ...uomRemaining(l, done(l)), unit_price: null,
          description: l.description, order_line_id: l.id ?? null, ...(l.warehouse_id ? { warehouse_id: l.warehouse_id } : {}),
        })),
      };
      drillTo('sales/deliveries', { prefill });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Báo giá → đơn đặt hàng; báo giá NCC → đơn mua hàng (theo cùng đề nghị mua, 142): mở form đơn mới điền sẵn từ báo giá. */
  async function makeOrder(r: Row) {
    if (r.converted_order_no) return toast(`${cap(M.noun)} đã lập đơn ${r.converted_order_no}.`, 'error');
    if (rfq && r.valid_until && r.valid_until.slice(0, 10) < (isoToday() as string)) return toast(`Báo giá NCC ${r.order_no} đã hết hiệu lực.`, 'error');
    try {
      if (!(await approvedOrWarn(r))) return;
      const d = await get<Detail>(`/orders/${r.id}`);
      // Báo giá NCC không ghi kho: kho nhận lấy theo dòng đề nghị mua.
      const pr = rfq && d.header.request_id ? (await get<Detail>(`/orders/${d.header.request_id}`)).lines : [];
      const prefill: OrderPrefill = {
        partner_id: d.header.partner_id, description: d.header.description || `Theo ${M.noun} ${d.header.order_no}`,
        source_order_id: d.header.id, source_order_no: d.header.order_no, salesperson_id: rfq ? null : d.header.salesperson_id,
        currency: d.header.currency ?? 'VND', exchange_rate: Number(d.header.exchange_rate) || 1,
        ...(rfq ? { request_id: d.header.request_id ?? null, request_no: d.header.request_no ?? null } : {}),
        lines: d.lines.map((l) => ({
          item_id: l.item_id, description: l.description, quantity: Number(l.quantity), unit_price: Number(l.unit_price),
          ...(l.uom ? { uom: l.uom, uom_factor: Number(l.uom_factor), quantity: Number(l.uom_qty), unit_price: Number(l.uom_price) } : {}),
          discount_rate: Number(l.discount_rate) || null, discount_amount: Number(l.discount_rate) ? null : Number(l.discount_amount) || null,
          vat_rate: l.vat_rate === null ? null : Number(l.vat_rate), auto_price: false, stat_code_id: l.stat_code_id ?? null,
          ...(rfq ? { request_line_id: l.request_line_id ?? null, warehouse_id: pr.find((x) => x.id === l.request_line_id)?.warehouse_id ?? null, job_id: l.job_id ?? null, expense_item_id: l.expense_item_id ?? null }
            : { promotion_id: l.promotion_id ?? null, promotion_code: l.promotion_code ?? null }),
        })),
      };
      drillTo(rfq ? 'purchase/orders' : 'sales/orders', { prefill });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Đề nghị mua hàng → báo giá nhà cung cấp cho phần chưa đặt mua (142): chọn NCC, nhập giá NCC chào. */
  async function makeRfq(r: Row, partnerId: number | null = null) {
    try {
      const d = await get<Detail>(`/orders/${r.id}`);
      const done = (l: Line) => Number(l.purchased_qty ?? 0);
      const left = d.lines.filter((l) => Number(l.quantity) - done(l) > 0);
      if (left.length === 0) return toast('Đề nghị đã đặt mua đủ số lượng.', 'error');
      const prefill: OrderPrefill = {
        partner_id: partnerId, description: `Báo giá theo đề nghị ${d.header.order_no}`, request_id: d.header.id, request_no: d.header.order_no,
        lines: left.map((l) => ({
          item_id: l.item_id, description: l.description, quantity: Number(l.quantity) - done(l), ...uomRemaining(l, done(l)), unit_price: null,
          discount_rate: null, discount_amount: null, vat_rate: l.vat_rate === null ? null : Number(l.vat_rate), request_line_id: l.id ?? null,
        })),
      };
      drillTo('purchase/supplier-quotes', { prefill });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Đơn bán → lệnh sản xuất: thành phẩm còn phải giao, vụ việc của đơn (tạo vụ việc nếu đơn chưa có). */
  async function makeProduction(r: Row) {
    try {
      if (!(await approvedOrWarn(r))) return;
      const d = await get<Detail>(`/orders/${r.id}`);
      const lines = d.lines.filter((l) => l.item_type === 'finished' && l.item_id && Number(l.quantity) - billedQty(l) > 0)
        .map((l) => ({ item_id: l.item_id as number, quantity: Number(l.quantity) - billedQty(l) }));
      if (lines.length === 0) return toast('Đơn không còn thành phẩm (loại Thành phẩm) phải giao để sản xuất.', 'error');
      let jobId = d.header.job_id ?? null;
      if (!jobId) {
        if (!(await confirmDialog(<>Đơn <b>{r.order_no}</b> chưa là đối tượng tập hợp chi phí. Tạo vụ việc từ đơn để xuất NVL, tính giá thành theo đơn?</>,
          { okText: 'Tạo vụ việc và lập lệnh' }))) return;
        jobId = (await createOrderJob(r.id)).id;
        load(r.id);
      }
      const today = isoToday();
      const prefill: ProductionPrefill = {
        job_id: jobId, description: `Sản xuất theo đơn ${d.header.order_no} – ${d.header.partner_name}`,
        due_date: d.header.delivery_date && d.header.delivery_date.slice(0, 10) >= today ? d.header.delivery_date.slice(0, 10) : null, lines,
      };
      drillTo('costing/production-orders', { prefill });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Row>[]>(() => {
    const today = isoToday();
    const fileCol: Column<Row> = {
      key: 'file_count', title: 'Tệp', width: 56, align: 'center', type: 'number', decimals: 0,
      render: (r) => <FileCountCell count={Number(r.file_count ?? 0)} onOpen={() => setFilesOf(r)} />,
    };
    const mailCol: Column<Row>[] = mailable ? [{ key: 'emailed_at', title: 'Đã gửi thư', width: 124, value: (r) => (r.emailed_at ? fmtDateTime(r.emailed_at) : ''), render: (r) => (r.emailed_at ? <span title={`Gửi tới ${r.emailed_to}`}>{fmtDateTime(r.emailed_at)}</span> : '') }] : [];
    const head: Column<Row>[] = [
    { key: 'order_date', title: M.date, type: 'date', width: 92 },
    { key: 'order_no', title: M.no, width: 112, render: (r) => <span className="link">{r.order_no}</span> },
    { key: 'partner_code', title: M.partnerCode, width: 90 },
    { key: 'partner_name', title: M.partner, width: 240 },
    { key: 'description', title: 'Diễn giải', width: 220 },
    ...(sale ? [{ key: 'salesperson_name', title: 'NV bán hàng', width: 150 } as Column<Row>] : []),
    ];
    // Đơn mua / đơn bán tự hoàn thành khi đã nhận / giao và lập hoá đơn đủ (303): ghi chú "tự", mở lại khi chứng từ làm thiếu.
    const statusCol: Column<Row> = {
      key: 'status', title: 'Trạng thái', width: 120, align: 'center', value: (r) => STATUS[r.status] + (r.status === 'done' && r.auto_done ? ' (tự)' : ''),
      render: (r) => <span className={'badge ' + STATUS_CLASS[r.status]} data-testid={r.auto_done ? `order-auto-${r.order_no}` : undefined}
        title={r.status === 'done' && r.auto_done ? `Tự hoàn thành: đã ${sale ? 'giao' : 'nhận'} đủ và lập hoá đơn đủ (chứng từ đã ghi sổ). Bỏ ghi / xoá chứng từ làm thiếu thì đơn tự mở lại.` : undefined}>
        {STATUS[r.status]}{r.status === 'done' && r.auto_done ? ' (tự)' : ''}</span>,
    };
    const pctCol = (key: string, title: string, done: (r: Row) => number): Column<Row> => ({
      key, title, width: 120, align: 'center',
      value: (r) => (r.ordered_qty ? Math.round((done(r) / Number(r.ordered_qty)) * 100) : 0),
      render: (r) => {
        const pct = r.ordered_qty ? Math.min(100, Math.round((done(r) / Number(r.ordered_qty)) * 100)) : 0;
        return <span className="progress"><i style={{ width: `${pct}%` }} /><b>{pct}%</b></span>;
      },
    });
    if (req) {
      return [...head,
        { key: 'delivery_date', title: 'Ngày cần', type: 'date', width: 92 },
        { key: 'total_amount', title: 'Giá trị dự kiến', type: 'money', width: 130 },
        { key: 'asked_count', title: 'Đã hỏi giá', type: 'number', decimals: 0, width: 90, align: 'center' },
        { key: 'quote_count', title: 'Báo giá NCC', type: 'number', decimals: 0, width: 96, align: 'center' },
        pctCol('progress', 'Đã đặt mua', (r) => Number(r.purchased_qty ?? 0)),
        { key: 'purchase_orders', title: 'Đơn mua', width: 160 },
        statusCol, fileCol,
      ];
    }
    if (quote || rfq) {
      return [...head,
        ...(rfq ? [{ key: 'request_no', title: 'Theo đề nghị', width: 110 } as Column<Row>] : []),
        {
          key: 'valid_until', title: 'Hiệu lực đến', type: 'date', width: 100,
          render: (r) => (r.valid_until ? <span className={r.status === 'open' && r.valid_until < today ? 'text-err' : ''}>{fmtDate(r.valid_until)}{r.status === 'open' && r.valid_until < today ? ' (hết hạn)' : ''}</span> : ''),
        },
        { key: 'total_amount', title: 'Tổng tiền', type: 'money', decimals: 2, width: 130 },
        { key: 'currency', title: 'Tiền', width: 56, align: 'center' },
        { key: 'converted_order_no', title: rfq ? 'Đơn mua' : 'Đơn đặt hàng', width: 120 },
        {
          key: 'status', title: 'Trạng thái', width: 120, align: 'center', value: (r) => STATUS[r.status],
          render: (r) => <span className={'badge ' + STATUS_CLASS[r.status]}>{STATUS[r.status]}</span>,
        },
        ...mailCol, fileCol,
      ];
    }
    return [...head,
    { key: 'source_order_no', title: sale ? 'Từ báo giá' : 'Từ báo giá NCC', width: 110 },
    ...(sale ? [] : [{ key: 'request_no', title: 'Theo đề nghị', width: 110 } as Column<Row>]),
    ...(sale ? [{ key: 'job_code', title: 'Đối tượng THCP', width: 110, render: (r) => (r.job_code ? <span title={r.job_name ?? ''}>{r.job_code}</span> : '') } as Column<Row>] : []),
    { key: 'delivery_date', title: 'Ngày giao', type: 'date', width: 92 },
    { key: 'total_amount', title: 'Tổng tiền', type: 'money', decimals: 2, width: 130 },
    { key: 'currency', title: 'Tiền', width: 56, align: 'center' },
    {
      key: 'progress', title: sale ? 'Đã xuất HĐ' : 'Đã nhận HĐ', width: 120, align: 'center',
      value: (r) => (r.ordered_qty ? Math.round((r.invoiced_qty / r.ordered_qty) * 100) : 0),
      render: (r) => {
        const pct = r.ordered_qty ? Math.min(100, Math.round((Number(r.invoiced_qty) / Number(r.ordered_qty)) * 100)) : 0;
        return <span className="progress"><i style={{ width: `${pct}%` }} /><b>{pct}%</b></span>;
      },
    },
    { key: 'vouchers', title: 'Hoá đơn', width: 150 },
    {
      key: 'status', title: 'Trạng thái', width: 120, align: 'center', value: (r) => STATUS[r.status],
      render: (r) => <span className={'badge ' + STATUS_CLASS[r.status]}>{STATUS[r.status]}</span>,
    },
    ...mailCol, fileCol,
    ];
  }, [sale, quote, req, rfq, M, STATUS]);

  const lineColumns = useMemo<Column<Line>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 96 },
    { key: 'item_name', title: 'Tên hàng', width: 260 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    ...(req || kind === 'PO' || kind === 'SO' ? [{ key: 'warehouse_code', title: kind === 'SO' ? 'Kho xuất' : 'Kho nhận', width: 90 } as Column<Line>] : []),
    { key: 'quantity', title: req ? 'SL đề nghị' : rfq ? 'SL báo giá' : 'SL đặt', type: 'number', decimals: 3, width: 90, total: true },
    { key: 'uom', title: 'Theo đơn vị nhập', width: 120, value: (l) => (l.uom ? `${fmtMoney(Number(l.uom_qty), 3)} ${l.uom}` : '') },
    ...(so ? [
      { key: 'delivered_qty', title: 'Đã giao', type: 'number', decimals: 3, width: 90, total: true },
      { key: 'draft_delivered_qty', title: 'Giao trên CT nháp', type: 'number', decimals: 3, width: 110, total: true },
    ] as Column<Line>[] : []),
    ...(req ? [
      { key: 'purchased_qty', title: 'Đã đặt mua', type: 'number', decimals: 3, width: 96, total: true },
      { key: 'remaining', title: 'Còn lại', type: 'number', decimals: 3, width: 90, total: true, value: (l) => Number(l.quantity) - Number(l.purchased_qty ?? 0) },
      { key: 'quote_count', title: 'Số báo giá NCC', type: 'number', decimals: 0, width: 104 },
    ] as Column<Line>[] : []),
    ...(quote || req || rfq ? [] : [
      { key: 'invoiced_qty', title: 'Đã lập HĐ', type: 'number', decimals: 3, width: 96, total: true },
      { key: 'remaining', title: 'Còn lại', type: 'number', decimals: 3, width: 90, total: true, value: (l) => Number(l.quantity) - Number(l.invoiced_qty ?? 0) },
      { key: 'draft_invoiced_qty', title: 'Trên HĐ nháp', type: 'number', decimals: 3, width: 96, total: true },
    ] as Column<Line>[]),
    { key: 'unit_price', title: req ? 'Giá dự kiến' : 'Đơn giá', type: 'money', decimals: 2, width: 110 },
    { key: 'amount', title: 'Thành tiền', type: 'money', width: 120, total: true },
    { key: 'discount_amount', title: 'Chiết khấu', type: 'money', width: 104, total: true },
    { key: 'vat_amount', title: 'Thuế GTGT', type: 'money', width: 104, total: true },
  ], [quote, so, req, rfq]);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditor({ id: null })}><Plus size={15} /> Mới</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditor({ id: sel.id })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        {quote || rfq ? (
          <button className="btn" disabled={!sel || !canEdit || sel.status === 'cancelled' || !!sel.converted_order_no} onClick={() => sel && makeOrder(sel)}>
            <ClipboardList size={15} /> {rfq ? 'Lập đơn mua hàng' : 'Lập đơn đặt hàng'}
          </button>
        ) : req ? (
          <>
            <button className="btn" disabled={!sel || !canEdit || sel.status === 'cancelled' || sel.status === 'done'} onClick={() => sel && makeRfq(sel)}
              title="Lập báo giá của một nhà cung cấp cho phần chưa đặt mua của đề nghị">
              <FilePlus2 size={15} /> Lập báo giá NCC
            </button>
            <button className="btn" disabled={!sel} onClick={() => sel && setAskOf(sel)} title="Gửi yêu cầu báo giá cho nhiều nhà cung cấp, theo dõi ai đã trả lời">
              <Mail size={15} /> Hỏi giá NCC
            </button>
            <button className="btn" disabled={!sel} onClick={() => sel && setCompareOf(sel)} title="So sánh giá các nhà cung cấp theo từng dòng, chọn và lập đơn mua">
              <Scale size={15} /> So sánh báo giá
            </button>
          </>
        ) : (
          <button className="btn" disabled={!sel || !canEdit || sel.status === 'cancelled' || sel.status === 'done'} onClick={() => sel && makeInvoice(sel)}>
            <FileCheck2 size={15} /> {sale ? 'Lập hoá đơn bán' : 'Lập hoá đơn mua'}
          </button>
        )}
        {so && (
          <>
            <button className="btn" disabled={!sel || !canEdit || sel.status === 'cancelled' || sel.status === 'done'} onClick={() => sel && makeDelivery(sel)} title="Xuất kho giao hàng cho phần chưa giao (Nợ 157), lập hoá đơn sau từ phiếu giao">
              <Truck size={15} /> Lập phiếu giao hàng
            </button>
            <button className="btn" disabled={!sel} onClick={() => sel && setJobOf(sel)} title="Tạo / gắn vụ việc cho đơn để tập hợp chi phí, tính giá thành, lãi gộp theo đơn hàng">
              <Target size={15} /> Đối tượng THCP
            </button>
            {moduleOn('production') && <button className="btn" disabled={!sel || !canEdit || sel.status === 'cancelled' || sel.status === 'done'} onClick={() => sel && makeProduction(sel)}>
              <Factory size={15} /> Lập lệnh sản xuất
            </button>}
          </>
        )}
        {pegging && <button className="btn" disabled={sel?.status !== 'open'} onClick={() => sel && setPegOf(sel)} data-testid="order-peg" title={so ? 'Hàng giao cho đơn này lấy từ tồn kho, đơn mua, lệnh sản xuất nào' : 'Đơn này về muộn thì ảnh hưởng khách nào'}><GitBranch size={15} /> {so ? 'Hàng từ đâu' : 'Phục vụ ai'}</button>}
        {journey && <button className="btn" disabled={!sel} onClick={() => sel && drillTo(journey, { open: sel.id })} data-testid="order-journey"
          title={so ? 'Đơn đã tới bước nào: duyệt, sản xuất, soạn kho, giao, hoá đơn, thu tiền' : 'Đơn đã tới bước nào: duyệt, nhận hàng, kiểm tra chất lượng, hoá đơn, trả tiền'}>
          <Route size={15} /> Hành trình</button>}
        <button className="btn" disabled={!sel} onClick={() => sel && print(sel)} title={`In ${M.noun} ra PDF`} hidden={rfq}><Printer size={15} /> In</button>
        {mailable && <button className="btn" disabled={!sel || !canEdit || !sent(sel)} onClick={() => sel && setMailOf(sel)} title={`Gửi ${M.noun} cho ${M.partner.toLowerCase()} qua thư, kèm PDF`}><Mail size={15} /> Gửi thư</button>}
        <select className="inp tb-select" disabled={!sel || !canEdit} value={sel?.status ?? ''} onChange={(e) => sel && changeStatus(sel, e.target.value as Status)} aria-label="Đổi trạng thái đơn">
          {(Object.keys(STATUS) as Status[]).map((s) => <option key={s} value={s}>{STATUS[s]}</option>)}
        </select>
        <span className="toolbar-sep" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Lọc trạng thái">
          <option value="">Mọi trạng thái</option>
          {(Object.keys(STATUS) as Status[]).map((s) => <option key={s} value={s}>{STATUS[s]}</option>)}
        </select>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top">
        <DataGrid
          rows={rows}
          columns={columns}
          rowKey={(r) => r.id}
          selectedKey={sel?.id}
          onSelect={setSel}
          onOpen={(r) => canEdit && setEditor({ id: r.id })}
          rowMenu={(r) => [
            { label: 'Sửa', icon: <Pencil size={14} />, onClick: () => setEditor({ id: r.id }), disabled: !canEdit },
            ...(quote || rfq
              ? [{ label: rfq ? 'Lập đơn mua hàng' : 'Lập đơn đặt hàng', icon: <ClipboardList size={14} />, onClick: () => makeOrder(r), disabled: !canEdit || r.status === 'cancelled' || !!r.converted_order_no }]
              : req
                ? [{ label: 'Lập báo giá NCC', icon: <FilePlus2 size={14} />, onClick: () => makeRfq(r), disabled: !canEdit || r.status === 'cancelled' || r.status === 'done' },
                  { label: 'Hỏi giá nhà cung cấp…', icon: <Mail size={14} />, onClick: () => setAskOf(r) },
                  { label: 'So sánh báo giá…', icon: <Scale size={14} />, onClick: () => setCompareOf(r) }]
                : [{ label: sale ? 'Lập hoá đơn bán' : 'Lập hoá đơn mua', icon: <FileCheck2 size={14} />, onClick: () => makeInvoice(r), disabled: !canEdit || r.status === 'cancelled' || r.status === 'done' }]),
            ...(so ? [
              { label: 'Lập phiếu giao hàng', icon: <Truck size={14} />, onClick: () => makeDelivery(r), disabled: !canEdit || r.status === 'cancelled' || r.status === 'done' },
              { label: 'Đối tượng tập hợp chi phí…', icon: <Target size={14} />, onClick: () => setJobOf(r) },
              ...(moduleOn('production') ? [{ label: 'Lập lệnh sản xuất', icon: <Factory size={14} />, onClick: () => makeProduction(r), disabled: !canEdit || r.status === 'cancelled' || r.status === 'done' }] : []),
            ] : []),
            ...(journey ? [{ label: 'Hành trình đơn hàng', icon: <Route size={14} />, onClick: () => drillTo(journey, { open: r.id }) }] : []),
            ...(pegging ? [{ label: so ? 'Hàng lấy từ đâu…' : 'Phục vụ đơn bán nào…', icon: <GitBranch size={14} />, onClick: () => setPegOf(r), disabled: r.status !== 'open' }] : []),
            ...(rfq ? [] : [{ label: 'In (PDF)', icon: <Printer size={14} />, onClick: () => print(r) }]),
            ...(mailable ? [{ label: 'Gửi thư…', icon: <Mail size={14} />, onClick: () => setMailOf(r), disabled: !canEdit || !sent(r) }] : []),
            { label: 'Tệp đính kèm…', icon: <Paperclip size={14} />, onClick: () => setFilesOf(r) },
            { label: 'Xoá', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canEdit, danger: true },
          ]}
          rowClass={(r) => (r.status === 'cancelled' ? 'row-inactive' : undefined)}
          loading={loading}
          storageKey={'orders.' + kind}
          exportName={title}
          emptyText={`Chưa có ${title.toLowerCase()} trong khoảng ngày đã chọn`}
        />
      </div>
      <div className="split-bottom">
        <div className="panel-title">
          Chi tiết {M.noun} {detail && <span className="muted">— {detail.header.order_no} · {detail.header.partner_name}</span>}
        </div>
        <DataGrid
          rows={detail?.lines ?? []}
          columns={lineColumns}
          rowKey={(l) => l.id ?? 0}
          storageKey={'order-lines'}
          exportName={`${title} - chi tiết`}
          defaultPageSize={25}
          emptyText={sel ? 'Đang tải…' : 'Chọn một đơn ở trên để xem chi tiết'}
        />
      </div>
      {editor && <OrderEditor kind={kind} id={editor.id} prefill={editor.prefill} onClose={() => setEditor(null)} onSaved={(id) => load(id)} />}
      {pegOf && <PeggingDialog kind={kind} doc={pegOf.id} title={pegOf.order_no} onClose={() => setPegOf(null)} />}
      {jobOf && <OrderJobDialog order={rows.find((x) => x.id === jobOf.id) ?? jobOf} onClose={() => setJobOf(null)} onChanged={() => void load(jobOf.id)} />}
      {mailOf && <OrderMailDialog id={mailOf.id} no={mailOf.order_no} onClose={() => setMailOf(null)} onSent={() => load()} />}
      {filesOf && (
        <AttachmentsDialog voucherId={filesOf.id} owner="order" title={`${M.noun} ${filesOf.order_no} · ${filesOf.partner_name}`}
          onClose={() => setFilesOf(null)} onChanged={() => load(filesOf.id)} />
      )}
      {askOf && <QuoteRequestDialog requestId={askOf.id} requestNo={askOf.order_no} canEdit={canEdit} onClose={() => setAskOf(null)} onChanged={() => load(askOf.id)}
        onQuote={(p) => { const r = askOf; setAskOf(null); void makeRfq(r, p); }} />}
      {compareOf && <QuoteCompareDialog requestId={compareOf.id} requestNo={compareOf.order_no} canEdit={canEdit} onClose={() => setCompareOf(null)}
        onDone={() => load(compareOf.id)} />}
    </div>
  );
}

const VAT_OPTS: ComboOption[] = [10, 8, 5, 0].map((r) => ({ value: String(r), label: `${r}%` }));
const emptyLine = (): Line => ({ item_id: null, description: null, quantity: null, unit_price: null, discount_rate: null, discount_amount: null, vat_rate: null });

function OrderEditor({ kind, id, prefill, onClose, onSaved }: { kind: Kind; id: number | null; prefill?: OrderPrefill; onClose: () => void; onSaved: (id: number) => void }) {
  const sale = kind === 'SO' || kind === 'QT';
  const quote = kind === 'QT';
  const req = kind === 'PR';
  const rfq = kind === 'RQ';
  const M = META[kind];
  const STATUS = statusNames(kind);
  const def = TRADE_TYPES[sale ? 'HD' : 'MH'];
  const partners = useCatalog('partners');
  const items = useCatalog('items');
  const itemUnits = useCatalog('item-units');
  const unitsOf = (id: number | null) => itemUnits.filter((u) => u.item_id === id);
  const defaultUnit = (id: number | null) => unitsOf(id).find((u) => (sale ? u.is_sale_default : u.is_purchase_default)) ?? null;
  const currencies = useCatalog('currencies');
  const [head, setHead] = useState({
    order_no: '', order_date: isoToday() as string | null, delivery_date: null as string | null, partner_id: (prefill?.partner_id ?? null) as number | null,
    description: prefill?.description ?? '', status: 'open' as Status, currency: prefill?.currency ?? 'VND', exchange_rate: (prefill?.exchange_rate ?? 1) as number | null,
    valid_until: null as string | null, salesperson_id: (prefill?.salesperson_id ?? null) as number | null,
    contract_id: (prefill?.contract_id ?? null) as number | null,
    request_id: (prefill?.request_id ?? null) as number | null, request_no: (prefill?.request_no ?? null) as string | null,
  });
  const [lines, setLines] = useState<Line[]>(prefill?.lines?.length ? prefill.lines : [emptyLine()]);
  const [locked, setLocked] = useState(false);
  const [nextNo, setNextNo] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [pending, setPending] = useState<File[]>([]);

  useEffect(() => {
    if (id === null) return;
    get<Detail>(`/orders/${id}`).then((d) => {
      const h = d.header;
      setHead({
        order_no: h.order_no, order_date: h.order_date, delivery_date: h.delivery_date, partner_id: h.partner_id, description: h.description ?? '',
        status: h.status, currency: h.currency ?? 'VND', exchange_rate: Number(h.exchange_rate) || 1,
        valid_until: h.valid_until ?? null, salesperson_id: h.salesperson_id ?? null, contract_id: h.contract_id ?? null,
        request_id: h.request_id ?? null, request_no: h.request_no ?? null,
      });
      setLines(d.lines.map((l) => ({ ...l, quantity: Number(l.uom ? l.uom_qty : l.quantity), unit_price: Number(l.uom ? l.uom_price : l.unit_price),
        uom_factor: l.uom ? Number(l.uom_factor) : null, discount_rate: Number(l.discount_rate) || null, discount_amount: Number(l.discount_amount) || null, vat_rate: l.vat_rate === null ? null : Number(l.vat_rate) })));
      setLocked(d.lines.some((l) => billedQty(l) > 0 || (req && (Number(l.purchased_qty ?? 0) > 0 || Number(l.quote_count ?? 0) > 0))));
    }, (e) => setErr(errorText(e)));
  }, [id]);

  useEffect(() => {
    if (id !== null || !head.order_date) return;
    get<{ order_no: string }>('/orders/next-number', { kind, date: head.order_date }).then((r) => setNextNo(r.order_no), () => undefined);
  }, [id, kind, head.order_date]);

  const partnerOpts = useMemo<ComboOption[]>(
    () => partners.filter((p) => p.is_active && (req ? p.is_employee : sale ? p.is_customer : p.is_supplier)).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    [partners, sale, req],
  );
  const staffOpts = useMemo<ComboOption[]>(
    () => partners.filter((p) => p.is_active && p.is_employee).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    [partners],
  );
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active).map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const isForeign = head.currency !== 'VND';
  const decimals = isForeign ? currencies.find((c) => c.code === head.currency)?.decimals ?? 2 : 0;
  const currencyOpts = useMemo<ComboOption[]>(() => currencies.filter((c) => c.kind !== 'gold').map((c) => ({ value: c.code, label: c.name })), [currencies]);
  const calc = lines.map((l) => calcLine(l, def, decimals));
  const total = calc.reduce((s, c) => s + c.total, 0);
  const fm = (v: number) => fmtMoney(v, decimals);
  const setLine = (i: number, patch: Partial<Line>) => setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...patch } : l)));
  const [statCodes, setStatCodes] = useState<{ id: number; code: string; name: string; is_active: boolean }[]>([]);
  useEffect(() => {
    get<typeof statCodes>('/stat-codes').then(setStatCodes, () => setStatCodes([]));
  }, []);
  const statOpts = useMemo<ComboOption[]>(() => statCodes.filter((e) => e.is_active).map((e) => ({ value: String(e.id), code: e.code, label: e.name })), [statCodes]);
  const showStat = statOpts.length > 0 || lines.some((l) => !!l.stat_code_id);
  // Vụ việc, khoản mục phí theo dòng (165): đề nghị mua, báo giá NCC, đơn mua.
  const purchaseDims = kind === 'PR' || kind === 'PO' || rfq;
  const jobs = useCatalog('jobs');
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const expenseItems = useExpenseItems();
  const expenseOpts = useMemo<ComboOption[]>(() => expenseItems.filter((e) => e.is_active).map((e) => ({ value: String(e.id), code: e.code, label: e.name })), [expenseItems]);
  // Kho nhận (đề nghị mua, đơn mua), kho xuất (đơn bán) theo dòng (258): chỉ đơn vị có nhiều kho.
  const whLabel = kind === 'SO' ? 'Kho xuất' : 'Kho nhận';
  const warehouses = useCatalog('warehouses');
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active && !w.is_subcontract).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const showWh = (req || kind === 'PO' || kind === 'SO') && (whOpts.length > 1 || lines.some((l) => !!l.warehouse_id));
  const stocked = (l: Line) => items.find((x) => x.id === l.item_id)?.item_type !== 'service';
  const usedWh = [...new Set(lines.filter((l) => l.item_id && stocked(l)).map((l) => l.warehouse_id ?? null))];
  const [defWh, setDefWh] = useState<number | null>(null);
  // Đơn bán: tồn của kho xuất đang chọn ở từng dòng.
  const [onHand, setOnHand] = useState<globalThis.Map<string, number> | null>(null);
  const wantStock = kind === 'SO' && showWh;
  useEffect(() => {
    if (wantStock) get<{ item_id: number; warehouse_id: number; quantity: number }[]>('/inventory/on-hand').then((r) => setOnHand(new globalThis.Map(r.map((x) => [`${x.item_id}:${x.warehouse_id}`, Number(x.quantity)]))), () => undefined);
  }, [wantStock]);
  const stockHint = (l: Line) => {
    if (!onHand || !l.item_id || !l.warehouse_id) return null;
    const have = onHand.get(`${l.item_id}:${l.warehouse_id}`) ?? 0;
    const left = (l.quantity ?? 0) * (l.uom ? Number(l.uom_factor) || 1 : 1) - Number(l.delivered_qty ?? 0);
    return <div className={'acc-hint' + (have < left ? ' text-err' : '')} title="Tồn hiện tại của kho, chưa trừ phần khách khác đã đặt">tồn {fmtMoney(have, 3)}</div>;
  };
  const extraCols = (showStat ? 1 : 0) + (purchaseDims ? 2 : 0) + (showWh ? 1 : 0);
  // Kiểm soát ngân sách khi phát sinh (165): đề nghị mua / đơn mua đang thực hiện.
  const budgetBody = (kind === 'PR' || kind === 'PO') && head.status === 'open' && head.order_date ? {
    kind: kind as 'PR' | 'PO', id, date: head.order_date, exchange_rate: kind === 'PO' && isForeign ? head.exchange_rate : 1,
    lines: lines.flatMap((l, i) => (l.item_id && l.quantity ? [{
      item_id: l.item_id, quantity: (l.quantity ?? 0) * (l.uom ? Number(l.uom_factor) || 1 : 1), net: calc[i].net, job_id: l.job_id ?? null,
      stat_code_id: l.stat_code_id ?? null, expense_item_id: l.expense_item_id ?? null, request_line_id: l.request_line_id ?? null,
      done_qty: Number(req ? l.purchased_qty ?? 0 : l.invoiced_qty ?? 0),
    }] : [])),
  } : null;

  /** Hỏi bảng giá cho các dòng chưa sửa tay đơn giá. */
  async function applyPrices(target: Line[], only?: number[], h = head) {
    const idx = target.map((_, i) => i).filter((i) => target[i].item_id && target[i].auto_price !== false && (!only || only.includes(i)));
    if (idx.length === 0) return;
    try {
      const hits = await post<PriceHit[]>('/prices/lookup', {
        side: sale ? 'sale' : 'purchase', partner_id: h.partner_id, date: h.order_date, currency: h.currency,
        lines: idx.map((i) => ({ item_id: target[i].item_id, quantity: (target[i].quantity || 1) * (target[i].uom ? Number(target[i].uom_factor) || 1 : 1) })),
      });
      setLines((ls) => ls.map((l, k) => {
        const j = idx.indexOf(k);
        if (j < 0 || l.item_id !== target[k].item_id) return l;
        const hit = hits[j];
        if (!hit) return l.auto_price ? { ...l, price_list_code: null } : l;
        const f = l.uom ? Number(l.uom_factor) || 1 : 1;
        return { ...l, unit_price: Math.round(hit.price * f * 100) / 100, discount_rate: hit.discount_rate > 0 ? hit.discount_rate : null, auto_price: true, price_list_code: hit.price_list_code };
      }));
    } catch {
      /* bảng giá chỉ là gợi ý */
    }
  }

  async function changeCurrency(cur: string) {
    const nh = { ...head, currency: cur, exchange_rate: cur === 'VND' ? 1 : head.exchange_rate };
    if (cur !== 'VND' && head.order_date) {
      try {
        const r = await get<{ rate: number | null }>('/exchange-rates/at', { currency: cur, date: head.order_date });
        if (r.rate) nh.exchange_rate = r.rate;
      } catch {
        /* nhập tay */
      }
    }
    setHead(nh);
    applyPrices(lines, undefined, nh);
  }

  async function save() {
    setErr('');
    const clean = lines.filter((l) => l.item_id || l.quantity);
    if (!head.partner_id) return setErr(`Chưa chọn ${M.partner.toLowerCase()}.`);
    if (!head.order_date) return setErr('Chưa nhập ngày đặt.');
    if (clean.length === 0 || clean.some((l) => !l.item_id)) return setErr('Dòng hàng chưa chọn mặt hàng.');
    const body = {
      kind, order_no: head.order_no.trim() || null, order_date: head.order_date, delivery_date: head.delivery_date, partner_id: head.partner_id,
      description: head.description || null, status: head.status, currency: req ? 'VND' : head.currency, exchange_rate: isForeign && !req ? head.exchange_rate : 1,
      valid_until: quote || rfq ? head.valid_until : null, salesperson_id: sale ? head.salesperson_id : null,
      contract_id: kind === 'SO' || kind === 'PO' ? head.contract_id : null, request_id: rfq || kind === 'PO' ? head.request_id : null,
      source_order_id: id === null ? prefill?.source_order_id ?? null : null,
      lines: clean.map((l) => ({
        item_id: l.item_id, description: l.description || null, quantity: l.quantity ?? 0, unit_price: l.unit_price ?? 0, uom: l.uom ?? null,
        discount_rate: l.discount_rate, discount_amount: (l.discount_rate ?? 0) > 0 ? null : l.discount_amount, vat_rate: l.vat_rate,
        promotion_id: sale ? l.promotion_id ?? null : null, stat_code_id: l.stat_code_id ?? null, request_line_id: head.request_id ? l.request_line_id ?? null : null,
        warehouse_id: req || kind === 'PO' || kind === 'SO' ? l.warehouse_id ?? null : null, job_id: purchaseDims ? l.job_id ?? null : null, expense_item_id: purchaseDims ? l.expense_item_id ?? null : null,
      })),
    };
    setBusy(true);
    try {
      const r = await saveWithPromoOverride((promo_override) => saveWithBudgetOverride((budget_override_reason) => saveWithCreditOverride((credit_override) => {
        const b = { ...body, credit_override, budget_override_reason, promo_override };
        return id === null ? post<{ id: number }>('/orders', b) : put<{ id: number }>(`/orders/${id}`, b);
      })));
      if (id === null && prefill?.opportunity_id) await post(`/crm/opportunities/${prefill.opportunity_id}/link-order`, { order_id: r.id });
      await finishPending(r.id, pending, 'order');
      toast(prefill?.opportunity_id ? (quote ? 'Đã lưu báo giá và gắn vào cơ hội bán hàng.' : 'Đã lưu đơn và gắn vào cơ hội bán hàng.') : prefill?.source_order_no ? `Đã lập đơn từ ${rfq || kind === 'PO' ? 'báo giá NCC' : 'báo giá'} ${prefill.source_order_no}.` : quote || req || rfq ? `Đã lưu ${M.noun}.` : 'Đã lưu đơn.');
      onSaved(r.id);
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog
      title={`${id === null ? 'Thêm' : 'Sửa'} ${M.full}${prefill?.source_order_no ? ` — từ báo giá ${prefill.source_order_no}` : ''}${head.request_no ? ` — theo đề nghị ${head.request_no}` : ''}`}
      onClose={onClose}
      width={extraCols >= 2 ? 'min(1420px, calc(97vw / var(--z, 1)))' : extraCols === 1 ? 'min(1240px, calc(96vw / var(--z, 1)))' : 'min(1100px, calc(96vw / var(--z, 1)))'}
      bodyClass="voucher-body"
      footer={
        <>
          {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">{locked ? (req ? 'Đề nghị đã có báo giá NCC / đơn mua: chỉ sửa được ngày cần, diễn giải, trạng thái, kho nhận, mã thống kê, vụ việc, khoản mục phí.' : `Đơn đã lập hoá đơn: chỉ sửa được ngày giao, diễn giải, trạng thái${showWh ? `, ${whLabel.toLowerCase()}` : ''}, mã thống kê${sale ? '' : ', vụ việc, khoản mục phí'}.`) : ''}</span>}
          <button className="btn" onClick={onClose}>Đóng</button>
          <button className="btn btn-primary" disabled={busy} onClick={save}><Save size={15} /> Lưu</button>
        </>
      }
    >
      {(kind === 'PO' || rfq) && <RiskNotice partnerId={head.partner_id} />}
      <BudgetNotice body={budgetBody} />
      {kind === 'SO' && head.status === 'open' && <CreditNotice partnerId={head.partner_id} amount={total * (isForeign ? head.exchange_rate ?? 0 : 1)} orderId={id} />}
      {kind === 'SO' && head.status === 'open' && <AtpNotice date={head.delivery_date ?? head.order_date} orderId={id} lines={lines}
        onMoveDate={(d) => setHead((h) => ({ ...h, delivery_date: d }))} />}
      <div className="voucher-head">
        <div className="form-grid">
          <label className="fld span2">
            <span>{M.partner}<i className="req">*</i></span>
            <Combo value={head.partner_id ? String(head.partner_id) : null} options={partnerOpts} dropdownWidth={460} autoFocus={id === null}
              onChange={(v) => { const nh = { ...head, partner_id: v ? Number(v) : null }; setHead(nh); applyPrices(lines, undefined, nh); }} />
          </label>
          <label className="fld">
            <span>Trạng thái</span>
            <select className="inp" value={head.status} onChange={(e) => setHead({ ...head, status: e.target.value as Status })}>
              {(Object.keys(STATUS) as Status[]).map((s) => <option key={s} value={s}>{STATUS[s]}</option>)}
            </select>
          </label>
          <label className={sale ? 'fld span2' : 'fld span3'}>
            <span>Diễn giải</span>
            <input className="inp" value={head.description} onChange={(e) => setHead({ ...head, description: e.target.value })} />
          </label>
          {sale && (
            <label className="fld">
              <span>NV bán hàng</span>
              <Combo value={head.salesperson_id ? String(head.salesperson_id) : null} options={staffOpts} allowClear dropdownWidth={360}
                onChange={(v) => setHead({ ...head, salesperson_id: v ? Number(v) : null })} />
            </label>
          )}
          {(kind === 'SO' || kind === 'PO') && moduleOn('contracts') && (
            <label className="fld" title="Đơn thuộc hợp đồng: hoá đơn lập từ đơn tự thuộc hợp đồng đó">
              <span>Hợp đồng</span>
              <ContractCombo kind={sale ? 'sale' : 'purchase'} partnerId={head.partner_id} value={head.contract_id} disabled={locked}
                onChange={(v) => setHead((h) => ({ ...h, contract_id: v }))} />
            </label>
          )}
          {showWh && (
            <label className="fld" title="Ghi cho mọi dòng hàng; từng dòng đổi được ở cột bên dưới">
              <span>{whLabel}</span>
              <Combo value={usedWh.length === 1 ? (usedWh[0] ? String(usedWh[0]) : null) : usedWh.length === 0 && defWh ? String(defWh) : null} options={whOpts} allowClear dropdownWidth={320}
                placeholder={usedWh.length > 1 ? 'Nhiều kho' : kind === 'SO' ? 'Chọn khi xuất hàng' : 'Chọn khi nhập hàng'}
                onChange={(v) => { const w = v ? Number(v) : null; setDefWh(w); setLines((ls) => ls.map((l) => ({ ...l, warehouse_id: stocked(l) ? w : null }))); }} />
            </label>
          )}
        </div>
        <div className="voucher-side">
          <label className="fld">
            <span>{M.no}</span>
            <input className="inp" value={head.order_no} disabled={locked} placeholder={nextNo ? `${nextNo} (tự cấp)` : 'Tự cấp khi lưu'} onChange={(e) => setHead({ ...head, order_no: e.target.value })} />
          </label>
          <label className="fld">
            <span>{M.date}</span>
            <DateInput value={head.order_date} onChange={(v) => setHead({ ...head, order_date: v })} />
          </label>
          {(quote || rfq) && (
            <label className="fld">
              <span>Hiệu lực đến</span>
              <DateInput value={head.valid_until} onChange={(v) => setHead({ ...head, valid_until: v })} />
            </label>
          )}
          {!quote && (
            <label className="fld">
              <span>{req ? 'Ngày cần hàng' : 'Ngày giao dự kiến'}</span>
              <DateInput value={head.delivery_date} onChange={(v) => setHead({ ...head, delivery_date: v })} />
            </label>
          )}
          {!req && <div className="fx-row">
            <label className="fld">
              <span>Loại tiền</span>
              <Combo value={head.currency} options={currencyOpts} onChange={(v) => changeCurrency(v ?? 'VND')} showValue dropdownWidth={220} disabled={locked} />
            </label>
            <label className="fld">
              <span>Tỷ giá</span>
              <MoneyInput value={head.exchange_rate} decimals={2} disabled={!isForeign || locked} onChange={(v) => setHead({ ...head, exchange_rate: v })} />
            </label>
          </div>}
        </div>
      </div>
      <div className="lines">
        <table className="lines-table">
          <thead>
            <tr>
              <th style={{ width: 32 }}>#</th>
              <th style={{ width: 230 }}>Mặt hàng</th>
              <th style={{ width: 96 }} className="num">Số lượng</th>
              <th style={{ width: 120 }} className="num">{req ? 'Giá dự kiến' : 'Đơn giá'}{isForeign ? ` (${head.currency})` : ''}</th>
              <th style={{ width: 124 }} className="num">Thành tiền{isForeign ? ` (${head.currency})` : ''}</th>
              <th style={{ width: 70 }} className="num">CK %</th>
              <th style={{ width: 84 }}>Thuế</th>
              <th style={{ width: 110 }} className="num">Tiền thuế</th>
              {showWh && <th style={{ width: 110 }}>{whLabel}</th>}
              {showStat && <th style={{ width: 130 }}>Mã thống kê</th>}
              {purchaseDims && <th style={{ width: 120 }}>Vụ việc</th>}
              {purchaseDims && <th style={{ width: 130 }}>Khoản mục phí</th>}
              <th>Ghi chú</th>
              <th style={{ width: 32 }} />
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => {
              const it = items.find((x) => x.id === l.item_id);
              return (
                <tr key={i}>
                  <td className="muted center">{i + 1}</td>
                  <td>
                    <Combo
                      value={l.item_id ? String(l.item_id) : null} options={itemOpts} showValue dropdownWidth={440} disabled={locked}
                      onChange={(v) => {
                        const x = items.find((k) => String(k.id) === v);
                        const du = x ? defaultUnit(x.id) : null;
                        const f = du ? Number(du.factor) : 1;
                        const p0 = x && !isForeign ? Number(sale ? x.sale_price : x.purchase_price) || null : null;
                        const patch: Partial<Line> = {
                          item_id: x?.id ?? null, unit_price: p0 === null ? null : Math.round(p0 * f * 100) / 100, uom: du?.unit ?? null, uom_factor: du ? f : null,
                          vat_rate: x?.vat_rate ?? null, auto_price: undefined, price_list_code: null, discount_rate: null,
                        };
                        setLine(i, patch);
                        applyPrices(lines.map((q, k) => (k === i ? { ...q, ...patch } : q)), [i]);
                      }}
                    />
                    <div className="acc-hint">{it ? `${it.name} · ${it.unit}` : ''}{l.promotion_code ? <b> · KM {l.promotion_code}</b> : null}</div>
                  </td>
                  <td><MoneyInput value={l.quantity} decimals={3} disabled={locked} onChange={(v) => {
                    const next = lines.map((q, k) => (k === i ? { ...q, quantity: v } : q));
                    setLines(next);
                    if (next[i].auto_price) applyPrices(next, [i]);
                  }} />
                  {it && unitsOf(it.id).length > 0 && (
                    <select className="inp inp-uom" value={l.uom ?? ''} disabled={locked} aria-label={`Đơn vị tính dòng ${i + 1}`}
                      title={l.uom ? `1 ${l.uom} = ${fmtMoney(Number(l.uom_factor), 6)} ${it.unit}` : 'Đơn vị cơ bản'} onChange={(e) => {
                      const u = unitsOf(it.id).find((x) => x.unit === e.target.value) ?? null;
                      const oldF = l.uom ? Number(l.uom_factor) || 1 : 1;
                      const newF = u ? Number(u.factor) : 1;
                      const next = lines.map((q, k) => (k === i ? { ...q, uom: u?.unit ?? null, uom_factor: u ? newF : null,
                        unit_price: q.unit_price === null ? null : Math.round((q.unit_price / oldF) * newF * 100) / 100 } : q));
                      setLines(next);
                      if (next[i].auto_price) applyPrices(next, [i]);
                    }}>
                      <option value="">{it.unit}</option>
                      {unitsOf(it.id).map((u) => <option key={u.unit} value={u.unit} title={`1 ${u.unit} = ${fmtMoney(Number(u.factor), 6)} ${it.unit}`}>{u.unit}</option>)}
                    </select>
                  )}</td>
                  <td>
                    <MoneyInput value={l.unit_price} decimals={2} disabled={locked} onChange={(v) => setLine(i, { unit_price: v, auto_price: false, price_list_code: null })} />
                    {l.price_list_code && <div className="acc-hint">Bảng giá {l.price_list_code}</div>}
                  </td>
                  <td className="num cell-calc">{fm(calc[i].amount)}</td>
                  <td><MoneyInput value={l.discount_rate} decimals={2} disabled={locked} onChange={(v) => setLine(i, { discount_rate: v })} /></td>
                  <td><Combo value={l.vat_rate === null ? null : String(l.vat_rate)} options={VAT_OPTS} allowClear placeholder="KCT" disabled={locked} onChange={(v) => setLine(i, { vat_rate: v === null ? null : Number(v) })} dropdownWidth={140} /></td>
                  <td className="num cell-calc">{fm(calc[i].vat)}</td>
                  {showWh && (
                    <td>{stocked(l) && <Combo value={l.warehouse_id ? String(l.warehouse_id) : null} options={whOpts} onChange={(v) => setLine(i, { warehouse_id: v ? Number(v) : null })} allowClear dropdownWidth={320} showValue />}{stockHint(l)}</td>
                  )}
                  {showStat && (
                    <td><Combo value={l.stat_code_id ? String(l.stat_code_id) : null} options={statOpts} onChange={(v) => setLine(i, { stat_code_id: v ? Number(v) : null })} allowClear dropdownWidth={360} showValue /></td>
                  )}
                  {purchaseDims && (
                    <td><Combo value={l.job_id ? String(l.job_id) : null} options={jobOpts} onChange={(v) => setLine(i, { job_id: v ? Number(v) : null })} allowClear dropdownWidth={360} showValue /></td>
                  )}
                  {purchaseDims && (
                    <td><Combo value={l.expense_item_id ? String(l.expense_item_id) : null} options={expenseOpts} onChange={(v) => setLine(i, { expense_item_id: v ? Number(v) : null })} allowClear dropdownWidth={360} showValue /></td>
                  )}
                  <td><input className="inp" value={l.description ?? ''} disabled={locked} onChange={(e) => setLine(i, { description: e.target.value })} /></td>
                  <td>
                    <button className="icon-btn" title="Xoá dòng" disabled={locked || lines.length === 1} onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><Trash2 size={15} /></button>
                  </td>
                </tr>
              );
            })}
          </tbody>
          <tfoot>
            <tr>
              <td colSpan={4}>
                <button className="btn btn-sm" disabled={locked} onClick={() => setLines((ls) => [...ls, { ...emptyLine(), warehouse_id: usedWh.length === 1 ? usedWh[0] : defWh }])}><Plus size={14} /> Thêm dòng</button>
                {sale && (
                  <button className="btn btn-sm" style={{ marginLeft: 6 }} disabled={locked} title="Tính chiết khấu / hàng tặng theo chương trình khuyến mại đang áp dụng"
                    onClick={() => applyPromotions(lines, head.partner_id, head.order_date, (item_id, quantity, promotion_id, code) => ({
                      ...emptyLine(), item_id, quantity, unit_price: 0, auto_price: false, vat_rate: items.find((x) => x.id === item_id)?.vat_rate ?? null,
                      description: `Hàng tặng — ${code}`, promotion_id, promotion_code: code,
                    }), head.currency ?? 'VND', head.exchange_rate ?? 1, { order_id: id }).then((r) => { setLines(r.lines); toast(r.message); }, (e) => toast(errorText(e), 'error'))}>
                    <BadgePercent size={14} /> Áp khuyến mại
                  </button>
                )}
              </td>
              <td className="num"><b>{fm(calc.reduce((s, c) => s + c.amount, 0))}</b></td>
              <td />
              <td />
              <td className="num"><b>{fm(calc.reduce((s, c) => s + c.vat, 0))}</b></td>
              <td colSpan={2 + extraCols} className="muted">Tổng: <b>{fm(total)}</b>{isForeign && ` ${head.currency} ≈ ${fmtMoney(Math.round(total * (head.exchange_rate ?? 0)))} VND`}{head.delivery_date && ` · giao ${fmtDate(head.delivery_date)}`}</td>
            </tr>
          </tfoot>
        </table>
      </div>
      <ApprovalPanel orderId={id} />
      <AttachmentPanel voucherId={id} owner="order" pending={pending} onPending={setPending} />
    </Dialog>
  );
}
