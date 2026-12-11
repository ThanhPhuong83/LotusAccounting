import { useEffect, useMemo, useState } from 'react';
import { Link2, Plus, Unlink } from 'lucide-react';
import { Combo, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post } from '../../lib/api';
import { invalidate, useCatalog } from '../../lib/catalog';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

/** Một dòng báo cáo tổng hợp chi phí, giá thành theo đơn hàng (/reports/order-costing). */
export type OrderCostRow = {
  id: number; order_no: string; order_date: string; delivery_date: string | null; status: string; partner_code: string; partner_name: string;
  job_id: number; job_code: string; value: number; delivered_rate: number; incurred: number; wip: number; output: number;
  revenue: number; cogs: number; gross: number; margin: number | null; expected: number;
};

type OrderRef = { id: number; order_no: string; partner_id: number; status: string; job_id?: number | null; job_code?: string | null; job_name?: string | null };

/** Tạo vụ việc (đối tượng tập hợp chi phí) từ đơn đặt hàng bán; trả về vụ việc mới. */
export async function createOrderJob(orderId: number) {
  const r = await post<{ id: number; code: string; name: string }>(`/orders/${orderId}/job`, { job_id: null });
  invalidate('jobs');
  return r;
}

/**
 * Đơn đặt hàng bán là đối tượng tập hợp chi phí: tạo vụ việc từ đơn hoặc gắn vụ việc có sẵn; xem chi phí đã tập hợp, dở dang, giá thành,
 * doanh thu, lãi gộp của đơn.
 */
export function OrderJobDialog({ order, onClose, onChanged }: { order: OrderRef; onClose: () => void; onChanged: () => void }) {
  const jobs = useCatalog('jobs');
  const [pick, setPick] = useState<string | null>(null);
  const [cost, setCost] = useState<OrderCostRow | null>(null);
  const [busy, setBusy] = useState(false);
  const canEdit = can('voucher.edit') && order.status !== 'cancelled';
  const opts = useMemo<ComboOption[]>(
    () => jobs.filter((j) => j.is_active && j.id !== order.job_id && (!j.partner_id || j.partner_id === order.partner_id))
      .map((j) => ({ value: String(j.id), code: String(j.code), label: String(j.name) })),
    [jobs, order.job_id, order.partner_id],
  );

  useEffect(() => {
    if (!order.job_id || !can('report.view')) return setCost(null);
    get<OrderCostRow[]>('/reports/order-costing', { orderId: order.id }).then((r) => setCost(r[0] ?? null), () => setCost(null));
  }, [order.id, order.job_id]);

  async function run(f: () => Promise<unknown>, ok: string) {
    setBusy(true);
    try {
      await f();
      toast(ok);
      invalidate('jobs');
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const create = () => run(() => createOrderJob(order.id), 'Đã tạo vụ việc từ đơn.');
  const link = () => pick && run(() => post(`/orders/${order.id}/job`, { job_id: Number(pick) }), 'Đã gắn vụ việc cho đơn.');
  async function unlink() {
    if (!(await confirmDialog(<>Bỏ gắn vụ việc <b>{order.job_code}</b> khỏi đơn {order.order_no}? Chứng từ đã ghi vụ việc giữ nguyên; vụ việc vẫn còn trong danh mục.</>,
      { okText: 'Bỏ gắn' }))) return;
    await run(() => del(`/orders/${order.id}/job`), 'Đã bỏ gắn.');
  }

  const row = (label: string, v: number | null | undefined, cls = '') => (
    <tr className={cls}><td>{label}</td><td className="r">{v == null ? '—' : fmtMoney(v)}</td></tr>
  );
  return (
    <Dialog title={`Đối tượng tập hợp chi phí — đơn ${order.order_no}`} onClose={onClose} width={620}
      footer={<><span className="muted small grow">Hoá đơn, phiếu xuất lập theo đơn tự ghi vụ việc của đơn cho dòng chưa có vụ việc.</span>
        <button className="btn" onClick={onClose}>Đóng</button></>}>
      {order.job_id ? (
        <>
          <div className="check-strip ok"><Link2 size={14} /> Vụ việc <b>{order.job_code}</b> — {order.job_name}</div>
          {cost && (
            <table className="plain-table">
              <tbody>
                {row('Giá trị đơn (trước thuế, VND)', cost.value)}
                <tr><td>Đã giao / lập hoá đơn</td><td className="r">{cost.delivered_rate}%</td></tr>
                {row('Chi phí sản xuất đã tập hợp', cost.incurred, 'b')}
                {row('· Dở dang (154, 621–627)', cost.wip)}
                {row('· Giá thành đã nhập kho / kết chuyển', cost.output)}
                {row('Doanh thu', cost.revenue)}
                {row('Giá vốn', cost.cogs)}
                <tr className="b total-row"><td>Lãi gộp{cost.margin != null && ` (${cost.margin}%)`}</td><td className="r">{fmtMoney(cost.gross)}</td></tr>
                {row('Giá trị đơn − chi phí đã tập hợp', cost.expected)}
              </tbody>
            </table>
          )}
          {canEdit && (
            <div className="form-row" style={{ display: 'flex', gap: 8, alignItems: 'center', marginTop: 8 }}>
              <span>Đổi sang vụ việc</span>
              <div style={{ flex: 1 }}><Combo value={pick} options={opts} allowClear dropdownWidth={380} placeholder="Chọn vụ việc…" onChange={setPick} /></div>
              <button className="btn" disabled={busy || !pick} onClick={link}><Link2 size={14} /> Đổi</button>
              <button className="btn" disabled={busy} onClick={unlink}><Unlink size={14} /> Bỏ gắn</button>
            </div>
          )}
        </>
      ) : (
        <>
          <p className="muted">Đơn chưa là đối tượng tập hợp chi phí. Tạo vụ việc từ đơn (mã = số đơn, khách hàng, giá trị đơn, ngày giao) để ghi chi phí
            NVL, nhân công, sản xuất chung, lập lệnh sản xuất và tính giá thành theo đơn hàng.</p>
          {canEdit && (
            <>
              <button className="btn btn-primary" disabled={busy} onClick={create}><Plus size={14} /> Tạo vụ việc từ đơn</button>
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', marginTop: 12 }}>
                <span>hoặc gắn vụ việc có sẵn</span>
                <div style={{ flex: 1 }}><Combo value={pick} options={opts} allowClear dropdownWidth={380} placeholder="Chọn vụ việc…" onChange={setPick} /></div>
                <button className="btn" disabled={busy || !pick} onClick={link}><Link2 size={14} /> Gắn</button>
              </div>
            </>
          )}
        </>
      )}
    </Dialog>
  );
}
