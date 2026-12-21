import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Check, Circle, Clock, ExternalLink, Minus, RefreshCw, Search } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Empty, Spinner, toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { openDoc } from '../assistant/agentLinks';
import '../../styles/journey.css';

type Found = { id: number; order_no: string; order_date: string; delivery_date: string | null; status: string; total_amount: number; currency: string;
  partner_code: string; partner_name: string };
type Stage = { key: string; label: string; state: 'skip' | 'todo' | 'doing' | 'done' | 'problem'; text: string; issue: string | null; percent: number | null };
type JLine = { id: number; line_no: number; item_code: string; item_name: string; unit: string | null; warehouse_code: string | null; quantity: number;
  value: number; production_qty: number | null; produced_qty: number | null; pick_qty: number; picked_qty: number; short_qty: number;
  delivered_qty: number; draft_delivered_qty: number; received_qty: number | null; invoiced_qty: number; draft_invoiced_qty: number; remaining_qty: number;
  /** Đơn mua: trên hoá đơn mua "hàng về trước, hoá đơn về sau" chưa nhận hoá đơn. */
  await_invoice_qty?: number };
type JEvent = { at: string; stage: string; title: string; text: string | null; status: string | null; doc_type: string | null; id: number | null; open: string | null };
type Kind = 'SO' | 'PO';
type Journey = {
  kind: Kind;
  header: { id: number; order_no: string; order_date: string; delivery_date: string | null; status: string; auto_done: boolean; description: string | null;
    currency: string; total_amount: number; partner_code: string; partner_name: string; salesperson_name: string | null; job_code: string | null;
    quote_no: string | null; request_no?: string | null };
  current: Stage | null; stages: Stage[]; lines: JLine[]; events: JEvent[];
  payment: { invoiced: number; paid: number; remaining: number; overdue: number; max_days_overdue: number };
};

const ORDER_STATUS: Record<string, string> = { draft: 'Nháp', open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };
const STATE: Record<Stage['state'], string> = { skip: 'Không áp dụng', todo: 'Chưa làm', doing: 'Đang làm', done: 'Xong', problem: 'Có vướng' };
const EVENT_STATUS: Record<string, string> = {
  draft: 'Nháp', posted: 'Đã ghi sổ', open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ', pending: 'Chờ duyệt', approved: 'Đã duyệt',
  rejected: 'Từ chối', recalled: 'Rút lại', picked: 'Đã soạn xong', shipped: 'Đã giao', assigned: 'Chờ giao', confirmed: 'Khách đã nhận',
  issued: 'Đã phát hành', accepted: 'Đã phát hành', sent: 'Đã gửi', error: 'Lỗi', waiting: 'Chờ kiểm', 'rejected-open': 'Không đạt, chưa xử lý',
};
const STAGE_NAME: Record<string, string> = {
  request: 'Đề nghị mua', quote: 'Báo giá', order: 'Đơn hàng', receive: 'Nhận hàng', qc: 'Kiểm tra CL', approval: 'Phê duyệt', production: 'Sản xuất', pick: 'Soạn kho', delivery: 'Giao hàng', invoice: 'Hoá đơn',
  return: 'Trả lại', payment: 'Thu tiền',
};
const BAD = new Set(['error', 'rejected', 'cancelled', 'rejected-open']);
const GOOD = new Set(['posted', 'done', 'approved', 'shipped', 'confirmed', 'issued', 'accepted']);

function StateIcon({ state }: { state: Stage['state'] }) {
  if (state === 'done') return <Check size={16} />;
  if (state === 'problem') return <AlertTriangle size={16} />;
  if (state === 'doing') return <Clock size={16} />;
  if (state === 'skip') return <Minus size={16} />;
  return <Circle size={16} />;
}

const ORDER_SCREEN: Record<string, string> = { QT: 'sales/quotes', PR: 'purchase/requests', RQ: 'purchase/supplier-quotes', SO: 'sales/orders', PO: 'purchase/orders' };
/** Chữ theo loại đơn. */
const TXT: Record<Kind, { screen: string; partner: string; due: string; allDone: string; pay: [string, string, string, string]; payNote: string; empty: string }> = {
  SO: { screen: 'sales/order-journey', partner: 'khách', due: 'Hẹn giao', allDone: 'giao đủ, lập hoá đơn đủ, thu đủ tiền.', empty: 'Không có đơn đặt hàng phù hợp',
    pay: ['Thu tiền', 'Hoá đơn đã ghi sổ', 'Đã thu', 'Còn phải thu'],
    payNote: 'Tính theo công nợ của các hoá đơn lập từ đơn (VND, gồm thuế): đối trừ đích danh, phần còn lại tự trừ theo hạn sớm nhất.' },
  PO: { screen: 'purchase/order-journey', partner: 'nhà cung cấp', due: 'Ngày hàng về', allDone: 'nhận đủ hàng, nhận đủ hoá đơn, trả đủ tiền.',
    empty: 'Không có đơn mua hàng phù hợp', pay: ['Trả tiền', 'Hoá đơn mua đã ghi sổ', 'Đã trả', 'Còn phải trả'],
    payNote: 'Tính theo công nợ phải trả của các hoá đơn mua lập theo đơn và lần nhận hoá đơn (tiền thuế), VND: đối trừ đích danh, phần còn lại tự trừ theo hạn sớm nhất.' },
};

/** Mở chứng từ / lệnh / màn liên quan của một mốc trên dòng thời gian. */
function openEvent(e: JEvent) {
  switch (e.open) {
    case 'voucher': case 'einvoice': return openDoc(e.doc_type, e.id);
    case 'order': return drillTo(ORDER_SCREEN[e.doc_type ?? 'QT'] ?? 'sales/quotes', { open: e.id });
    case 'qc': return drillTo('inventory/quality', { open: e.id });
    case 'invoice-receipt': window.location.hash = '#/purchase/invoice-receipts'; return;
    case 'wms-receipt': window.location.hash = '#/inventory/wms-work'; return;
    case 'production': return drillTo('costing/production-orders', { open: e.id });
    case 'pick': window.location.hash = '#/inventory/wms-pick'; return;
    case 'approval': window.location.hash = '#/overview/approvals'; return;
    case 'dms-delivery': window.location.hash = '#/sales/dms-deliveries'; return;
  }
}

const qty = (v: number | null | undefined) => (v == null ? '' : fmtMoney(v, Number.isInteger(Number(v)) ? 0 : 3));

/**
 * Hành trình đơn: đơn đã tới bước nào, số lượng từng dòng ở mỗi bước, vướng ở đâu và dòng thời gian các chứng từ.
 * Đơn bán: báo giá → duyệt → sản xuất → soạn kho → giao → hoá đơn → thu tiền. Đơn mua: đề nghị mua → báo giá NCC → duyệt → nhận hàng →
 * kiểm tra chất lượng → hoá đơn → trả tiền.
 */
export function OrderJourneyScreen({ kind = 'SO' }: { kind?: Kind }) {
  const T = TXT[kind];
  const [orderId, setOrderId] = useState<number | null>(() => takeDrill<{ open?: number }>(TXT[kind].screen)?.open ?? null);
  const [q, setQ] = useState('');
  const [found, setFound] = useState<Found[]>([]);
  const [searching, setSearching] = useState(false);
  const [data, setData] = useState<Journey | null>(null);
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    const t = setTimeout(() => {
      setSearching(true);
      get<Found[]>('/orders/journey/search', { q: q.trim() || undefined, kind })
        .then(setFound)
        .catch((e) => toast(errorText(e), 'error'))
        .finally(() => setSearching(false));
    }, 300);
    return () => clearTimeout(t);
  }, [q, kind]);

  async function load(id: number) {
    setLoading(true);
    try {
      setData(await get<Journey>(`/orders/${id}/journey`));
    } catch (e) {
      setData(null);
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    if (orderId) void load(orderId);
  }, [orderId]);

  return (
    <div className="oj">
      <aside className="oj-side">
        <label className="oj-search">
          <Search size={14} />
          <input value={q} onChange={(e) => setQ(e.target.value)} placeholder={`Số đơn, mã / tên ${T.partner}`} aria-label="Tìm đơn" data-testid="oj-search" />
        </label>
        <div className="oj-list" data-testid="oj-list">
          {searching && found.length === 0 && <Spinner />}
          {!searching && found.length === 0 && <Empty text={T.empty} />}
          {found.map((o) => (
            <button type="button" key={o.id} className={`oj-item${o.id === orderId ? ' is-on' : ''}`} onClick={() => setOrderId(o.id)} data-testid={`oj-order-${o.order_no}`}>
              <div className="oj-item-top"><b>{o.order_no}</b><span className="muted small">{fmtDate(o.order_date)}</span></div>
              <div className="small">{o.partner_name}</div>
              <div className="oj-item-top small">
                <span className={`badge${o.status === 'done' ? ' badge-ok' : o.status === 'cancelled' ? ' badge-err' : o.status === 'open' ? ' badge-info' : ''}`}>
                  {ORDER_STATUS[o.status] ?? o.status}
                </span>
                <span>{fmtMoney(o.total_amount)} {o.currency !== 'VND' ? o.currency : ''}</span>
              </div>
            </button>
          ))}
        </div>
        <div className="muted small pad">50 đơn mới nhất khớp ô tìm.</div>
      </aside>
      <section className="oj-main">
        {!orderId && <Empty text="Chọn một đơn bên trái để xem đơn đã tới bước nào." />}
        {orderId && loading && !data && <Spinner />}
        {orderId && data && <JourneyView d={data} loading={loading} onReload={() => void load(orderId)} />}
      </section>
    </div>
  );
}

function JourneyView({ d, loading, onReload }: { d: Journey; loading: boolean; onReload: () => void }) {
  const h = d.header;
  const po = d.kind === 'PO';
  const T = TXT[d.kind];
  const anyProd = d.lines.some((l) => l.production_qty != null);
  const anyPick = d.lines.some((l) => Number(l.pick_qty) > 0);
  const anyDms = d.lines.some((l) => l.received_qty != null);
  const columns = useMemo<Column<JLine>[]>(() => {
    const n = (key: keyof JLine, title: string, width = 92): Column<JLine> =>
      ({ key, title, type: 'number', decimals: 3, width, align: 'right', render: (r) => qty(r[key] as number | null) });
    const cols: Column<JLine>[] = [
      { key: 'item_code', title: 'Mã hàng', width: 96 },
      { key: 'item_name', title: 'Tên hàng', width: 200 },
      { key: 'unit', title: 'ĐVT', width: 56 },
      { key: 'warehouse_code', title: po ? 'Kho nhận' : 'Kho xuất', width: 80 },
      n('quantity', 'SL đặt', 86),
    ];
    if (po) {
      cols.push(n('delivered_qty', 'Đã nhận'), n('draft_delivered_qty', 'Nhập trên CT nháp', 112), n('invoiced_qty', 'Đã nhận HĐ'),
        n('await_invoice_qty', 'Chờ hoá đơn', 96), n('draft_invoiced_qty', 'Trên HĐ nháp', 96), n('remaining_qty', 'Còn phải nhận', 104));
      return cols;
    }
    if (anyProd) cols.push(n('production_qty', 'Đưa vào SX'), n('produced_qty', 'Đã sản xuất'));
    if (anyPick) cols.push(n('pick_qty', 'Cần soạn'), n('picked_qty', 'Đã soạn'), n('short_qty', 'Soạn thiếu', 84));
    cols.push(n('delivered_qty', 'Đã giao'), n('draft_delivered_qty', 'Giao trên CT nháp', 110));
    if (anyDms) cols.push(n('received_qty', 'Khách đã nhận', 100));
    cols.push(n('invoiced_qty', 'Đã lập HĐ'), n('draft_invoiced_qty', 'Trên HĐ nháp', 96), n('remaining_qty', 'Còn phải giao', 100));
    return cols;
  }, [po, anyProd, anyPick, anyDms]);

  return (
    <div className="oj-view" data-testid="oj-view">
      <div className="card">
        <div className="card-title">
          <span>
            Đơn <b data-testid="oj-order-no">{h.order_no}</b> — {h.partner_code} {h.partner_name}{' '}
            <span className={`badge${h.status === 'done' ? ' badge-ok' : h.status === 'cancelled' ? ' badge-err' : h.status === 'open' ? ' badge-info' : ''}`}>
              {ORDER_STATUS[h.status] ?? h.status}{h.auto_done ? ' (tự)' : ''}
            </span>
          </span>
          <span className="oj-actions">
            <button className="btn btn-sm" onClick={() => drillTo(po ? 'purchase/orders' : 'sales/orders', { open: h.id })} data-testid="oj-open-order"><ExternalLink size={13} /> Mở đơn</button>
            <button className="icon-btn" onClick={onReload} disabled={loading} title="Làm tươi"><RefreshCw size={16} /></button>
          </span>
        </div>
        <div className="oj-facts small">
          <span>Ngày đặt <b>{fmtDate(h.order_date)}</b></span>
          <span>{T.due} <b>{h.delivery_date ? fmtDate(h.delivery_date) : '—'}</b></span>
          <span>Tổng tiền <b>{fmtMoney(h.total_amount)} {h.currency}</b></span>
          {h.salesperson_name && <span>NV bán hàng <b>{h.salesperson_name}</b></span>}
          {h.job_code && <span>Vụ việc <b>{h.job_code}</b></span>}
          {h.request_no && <span>Đề nghị mua <b>{h.request_no}</b></span>}
        </div>
        <div className={`oj-current${d.current?.state === 'problem' ? ' is-bad' : d.current ? '' : ' is-done'}`} data-testid="oj-current">
          {d.current
            ? <>Đơn đang ở bước <b>{d.current.label}</b>: {d.current.text}{d.current.issue ? <> — <span className="text-err">{d.current.issue}</span></> : null}</>
            : <>Đơn đã xong mọi bước: {T.allDone}</>}
        </div>
      </div>

      <div className="oj-steps" data-testid="oj-steps">
        {d.stages.map((s) => (
          <div key={s.key} className={`oj-step is-${s.state}${d.current?.key === s.key ? ' is-current' : ''}`} data-testid={`oj-step-${s.key}`} title={STATE[s.state]}>
            <div className="oj-step-head"><StateIcon state={s.state} /> <b>{s.label}</b></div>
            {s.percent != null && s.state !== 'skip' && (
              <div className="oj-bar" aria-label={`${s.percent}%`}><span style={{ width: `${Math.min(100, Number(s.percent))}%` }} /></div>
            )}
            <div className="oj-step-text small">{s.text}</div>
            {s.issue && <div className="oj-step-issue small">{s.issue}</div>}
          </div>
        ))}
      </div>

      <div className="card oj-lines">
        <div className="card-title">Số lượng từng dòng hàng</div>
        <DataGrid rows={d.lines} columns={columns} rowKey={(r) => r.id} storageKey={`${T.screen}-lines`} exportName={`Hanh trinh don ${h.order_no}`}
          rowClass={(r) => (Number(r.short_qty ?? 0) > 0 || (r.received_qty != null && Number(r.received_qty) < Number(r.delivered_qty)) ? 'row-overdue' : undefined)} />
      </div>

      <div className="oj-bottom">
        <div className="card">
          <div className="card-title">{T.pay[0]}</div>
          <table className="tbl small oj-pay">
            <tbody>
              <tr><td>{T.pay[1]}</td><td className="num">{fmtMoney(d.payment.invoiced)}</td></tr>
              <tr><td>{T.pay[2]}</td><td className="num text-ok">{fmtMoney(d.payment.paid)}</td></tr>
              <tr><td>{T.pay[3]}</td><td className="num">{fmtMoney(d.payment.remaining)}</td></tr>
              <tr><td>Quá hạn</td><td className={`num${d.payment.overdue > 0 ? ' text-err' : ''}`}>
                {fmtMoney(d.payment.overdue)}{d.payment.overdue > 0 ? ` (${d.payment.max_days_overdue} ngày)` : ''}</td></tr>
            </tbody>
          </table>
          <div className="muted small">{T.payNote}</div>
        </div>
        <div className="card oj-timeline-card">
          <div className="card-title">Dòng thời gian</div>
          <ol className="oj-timeline" data-testid="oj-timeline">
            {d.events.map((e, i) => (
              <li key={i} className={e.status && BAD.has(e.status) ? 'is-bad' : e.status && GOOD.has(e.status) ? 'is-good' : ''}>
                <span className="oj-time small muted">{fmtDate(e.at)}</span>
                <span className="badge">{e.stage === 'payment' && d.kind === 'PO' ? 'Trả tiền' : STAGE_NAME[e.stage] ?? e.stage}</span>
                {e.open ? <button type="button" className="link" onClick={() => openEvent(e)}>{e.title}</button> : <span>{e.title}</span>}
                {e.status && <span className={`badge${BAD.has(e.status) ? ' badge-err' : GOOD.has(e.status) ? ' badge-ok' : ''}`}>{EVENT_STATUS[e.status] ?? e.status}</span>}
                {e.text && <span className="small muted">{e.text}</span>}
              </li>
            ))}
          </ol>
        </div>
      </div>
    </div>
  );
}
