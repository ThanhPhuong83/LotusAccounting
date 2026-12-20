import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, ClipboardList, Star } from 'lucide-react';
import { DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { GradeBadge } from '../purchase/SupplierEvaluationScreen';
import { saveWithBudgetOverride } from './BudgetNotice';

type Quote = {
  id: number; order_no: string; order_date: string; valid_until: string | null; delivery_date: string | null; status: string; currency: string;
  exchange_rate: number; total_amount: number; partner_id: number; partner_code: string; partner_name: string; purchase_order_no: string | null;
  /** Xếp hạng đánh giá nhà cung cấp đã lưu gần nhất (155). */
  supplier_grade?: string | null; supplier_score?: number | null; supplier_grade_to?: string | null;
};
type Offer = {
  quote_id: number; quote_line_id: number; quantity: number; unit_price: number; currency: string; discount_rate: number; vat_rate: number | null;
  uom: string | null; uom_price: number | null; net_unit_price_vnd: number; usable: boolean;
};
type CmpLine = {
  id: number; line_no: number; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; estimated_price: number;
  purchased_qty: number; remaining_qty: number; best_quote_line_id: number | null; offers: Offer[];
};
type Comparison = {
  request: { id: number; order_no: string; order_date: string; delivery_date: string | null; status: string; description: string | null; partner_name: string; approved: boolean };
  quotes: Quote[]; lines: CmpLine[];
  /** Nhà cung cấp đã hỏi giá mà chưa trả lời. */
  waiting: { partner_name: string; reply_by: string }[];
};
type Pick = { quote_line_id: number | null; quantity: number | null };

/**
 * So sánh báo giá nhà cung cấp theo đề nghị mua hàng (142): mỗi dòng đề nghị một hàng, mỗi báo giá một cột — đơn giá VND sau chiết khấu theo đơn vị
 * cơ bản (★ rẻ nhất trong báo giá còn hiệu lực). Chọn báo giá + số lượng từng dòng → lập đơn mua (mỗi báo giá một đơn).
 */
export function QuoteCompareDialog({ requestId, requestNo, canEdit, onClose, onDone }: {
  requestId: number; requestNo: string; canEdit: boolean; onClose: () => void; onDone: () => void;
}) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [data, setData] = useState<Comparison | null>(null);
  const [picks, setPicks] = useState<Record<number, Pick>>({});
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!date) return;
    let alive = true;
    get<Comparison>(`/purchase-requests/${requestId}/comparison`, { asOf: date }).then((d) => {
      if (!alive) return;
      setData(d);
      // Mặc định: báo giá tốt nhất, số lượng còn chưa đặt.
      setPicks(Object.fromEntries(d.lines.map((l) => [l.id, {
        quote_line_id: Number(l.remaining_qty) > 0 ? l.best_quote_line_id : null, quantity: Number(l.remaining_qty) || null,
      }])));
    }, (e) => { toast(errorText(e), 'error'); onClose(); });
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [requestId, date]);

  const offerOf = (l: CmpLine, quoteLineId: number | null) => l.offers.find((o) => o.quote_line_id === quoteLineId) ?? null;
  const chosen = useMemo(() => (data?.lines ?? []).map((l) => {
    const p = picks[l.id];
    const o = p ? offerOf(l, p.quote_line_id) : null;
    return { line: l, offer: o, qty: o && p?.quantity ? Number(p.quantity) : 0 };
  }).filter((x) => x.offer && x.qty > 0), [data, picks]);
  const bySupplier = useMemo(() => {
    const m = new Map<number, { quote: Quote; amount: number; lines: number }>();
    for (const c of chosen) {
      const q = data!.quotes.find((x) => x.id === c.offer!.quote_id)!;
      const cur = m.get(q.id) ?? { quote: q, amount: 0, lines: 0 };
      cur.amount += Math.round(Number(c.offer!.net_unit_price_vnd) * c.qty);
      cur.lines += 1;
      m.set(q.id, cur);
    }
    return [...m.values()];
  }, [chosen, data]);
  const total = bySupplier.reduce((s, x) => s + x.amount, 0);

  async function create() {
    if (!date) return;
    setBusy(true);
    try {
      // Vượt ngân sách: người có quyền vượt được hỏi lý do rồi lập lại (như lưu đơn mua).
      const r = await saveWithBudgetOverride((budget_override_reason) => post<{ id: number; order_no: string; partner_name: string }[]>(`/purchase-requests/${requestId}/purchase-orders`, {
        order_date: date, picks: chosen.map((c) => ({ request_line_id: c.line.id, quote_line_id: c.offer!.quote_line_id, quantity: c.qty })), budget_override_reason,
      }));
      toast(`Đã lập ${r.length} đơn mua: ${r.map((x) => `${x.order_no} (${x.partner_name})`).join(', ')}.`);
      onDone();
      onClose();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  const quotes = data?.quotes ?? [];
  const approved = data?.request.approved ?? true;
  return (
    <Dialog title={`So sánh báo giá nhà cung cấp — đề nghị ${requestNo}`} onClose={onClose} width="min(1280px, calc(96vw / var(--z, 1)))"
      footer={<>
        <span className="muted small grow">
          {bySupplier.length > 0
            ? <>Lập {bySupplier.length} đơn mua: {bySupplier.map((x) => `${x.quote.partner_name} ${fmtMoney(x.amount)}`).join(' · ')} — tổng <b>{fmtMoney(total)}</b> VND (chưa thuế)</>
            : 'Chọn báo giá ở từng dòng (đơn giá VND sau chiết khấu, chưa thuế; ★ rẻ nhất còn hiệu lực).'}
        </span>
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !canEdit || !approved || chosen.length === 0} onClick={create}>
          <ClipboardList size={15} /> Lập đơn mua
        </button>
      </>}>
      <div className="toolbar" style={{ marginBottom: 8 }}>
        <label className="tb-field">Ngày đặt mua <DateInput value={date} onChange={setDate} /></label>
        {data && <span className="muted small">Người đề nghị: {data.request.partner_name}{data.request.delivery_date ? ` · cần ngày ${fmtDate(data.request.delivery_date)}` : ''}
          {data.request.description ? ` · ${data.request.description}` : ''}</span>}
      </div>
      {data && data.waiting.length > 0 && <div className="muted small" style={{ marginBottom: 8 }}>Chưa trả lời: {data.waiting.map((w) => `${w.partner_name} (hạn ${fmtDate(w.reply_by)})`).join(', ')}</div>}
      {!approved && (
        <div className="notice" style={{ marginBottom: 8 }}>
          <AlertTriangle size={15} /> Đề nghị chưa được duyệt theo quy trình — mở đề nghị, bấm Gửi duyệt; duyệt xong mới lập đơn mua được.
        </div>
      )}
      {!data ? <div className="muted">Đang tải…</div> : quotes.length === 0 ? (
        <div className="muted">Chưa có báo giá nhà cung cấp nào theo đề nghị này — bấm Hỏi giá NCC hoặc Lập báo giá NCC ở màn đề nghị mua hàng.</div>
      ) : (
        <div style={{ overflowX: 'auto' }}>
          <table className="mini-table quote-compare" data-testid="quote-compare">
            <thead>
              <tr>
                <th>Mặt hàng</th><th className="num">Đề nghị</th><th className="num">Đã đặt</th>
                {quotes.map((q) => {
                  const expired = !!q.valid_until && !!date && q.valid_until.slice(0, 10) < date;
                  return (
                    <th key={q.id} className="num" title={`${q.order_no} · ${fmtDate(q.order_date)}${q.purchase_order_no ? ` · đã lập đơn ${q.purchase_order_no}` : ''}`}>
                      <div><b>{q.partner_name}</b>{q.supplier_grade && <> <GradeBadge grade={q.supplier_grade}
                        title={`Đánh giá nhà cung cấp: ${fmtMoney(Number(q.supplier_score ?? 0), 1)} điểm (kỳ đến ${fmtDate(q.supplier_grade_to)})`} /></>}</div>
                      <div className="muted small">{q.order_no}{q.currency !== 'VND' ? ` · ${q.currency} × ${fmtMoney(Number(q.exchange_rate), 2)}` : ''}</div>
                      <div className={'small ' + (expired || q.status !== 'open' ? 'text-err' : 'muted')}>
                        {q.status === 'cancelled' ? 'Không chọn' : q.status === 'done' ? `Đã lập ${q.purchase_order_no ?? 'đơn mua'}`
                          : q.valid_until ? `${expired ? 'Hết hạn' : 'Đến'} ${fmtDate(q.valid_until)}` : 'Không ghi hạn'}
                        {q.delivery_date ? ` · giao ${fmtDate(q.delivery_date)}` : ''}
                      </div>
                    </th>
                  );
                })}
                <th className="num" style={{ width: 110 }}>SL đặt</th><th className="num">Thành tiền (VND)</th>
              </tr>
            </thead>
            <tbody>
              {data.lines.map((l) => {
                const p = picks[l.id] ?? { quote_line_id: null, quantity: null };
                const o = offerOf(l, p.quote_line_id);
                const set = (patch: Partial<Pick>) => setPicks((ps) => ({ ...ps, [l.id]: { ...p, ...patch } }));
                return (
                  <tr key={l.id}>
                    <td>{l.item_code} – {l.item_name}<div className="muted small">{l.unit}{Number(l.estimated_price) ? ` · dự kiến ${fmtMoney(Number(l.estimated_price))}` : ''}</div></td>
                    <td className="num">{fmtMoney(Number(l.quantity), 3)}</td>
                    <td className="num">{fmtMoney(Number(l.purchased_qty), 3)}</td>
                    {quotes.map((q) => {
                      const off = l.offers.find((x) => x.quote_id === q.id);
                      if (!off) return <td key={q.id} className="num muted">—</td>;
                      const best = off.quote_line_id === l.best_quote_line_id;
                      return (
                        <td key={q.id} className={'num' + (best ? ' cell-best' : '')}>
                          <label className={off.usable ? '' : 'muted'} title={off.usable ? 'Chọn báo giá này' : 'Báo giá hết hiệu lực / đã lập đơn / không chọn'}>
                            <input type="radio" name={`pick-${l.id}`} disabled={!off.usable} checked={p.quote_line_id === off.quote_line_id}
                              onChange={() => set({ quote_line_id: off.quote_line_id, quantity: p.quantity ?? (Number(l.remaining_qty) || Number(off.quantity)) })} />
                            {' '}{best && <Star size={12} className="text-ok" />} <b>{fmtMoney(Number(off.net_unit_price_vnd), 2)}</b>
                          </label>
                          <div className="muted small">
                            {off.currency !== 'VND' ? `${fmtMoney(Number(off.unit_price), 4)} ${off.currency}` : ''}
                            {Number(off.discount_rate) ? ` CK ${fmtMoney(Number(off.discount_rate), 2)}%` : ''}
                            {` · SL ${fmtMoney(Number(off.quantity), 3)}`}
                          </div>
                        </td>
                      );
                    })}
                    <td>
                      <MoneyInput value={p.quantity} decimals={3} disabled={!o} onChange={(v) => set({ quantity: v })} />
                      {o && <button className="link-btn link small" onClick={() => set({ quote_line_id: null })}>Bỏ chọn</button>}
                    </td>
                    <td className="num">{o && p.quantity ? fmtMoney(Math.round(Number(o.net_unit_price_vnd) * Number(p.quantity))) : ''}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </Dialog>
  );
}
