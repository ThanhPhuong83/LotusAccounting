import { useEffect, useState } from 'react';
import { Truck } from 'lucide-react';
import { Dialog, toast } from '../../components/ui';
import { errorText } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { loadPendingDeliveries, type PendingDelivery } from './deliveries';

/** Chọn dòng phiếu giao hàng (đã ghi sổ, chưa lập hoá đơn hết) của khách hàng để lập hoá đơn bán (141). */
export function DeliveryPickDialog({ partnerId, voucherId, taken, onPick, onClose }: {
  partnerId: number; voucherId: number | null; taken: number[]; onPick: (rows: PendingDelivery[]) => void; onClose: () => void;
}) {
  const [rows, setRows] = useState<PendingDelivery[] | null>(null);
  const [chosen, setChosen] = useState<Set<number>>(new Set());
  useEffect(() => {
    loadPendingDeliveries(partnerId, voucherId).then((r) => {
      const list = r.filter((x) => !taken.includes(x.delivery_line_id));
      setRows(list);
      setChosen(new Set(list.filter((x) => x.pod_status !== 'assigned').map((x) => x.delivery_line_id)));
    }, (e) => { toast(errorText(e), 'error'); setRows([]); });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [partnerId, voucherId]);
  const toggle = (id: number) => setChosen((s) => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  return (
    <Dialog title="Lấy hàng từ phiếu giao chưa xuất hoá đơn" onClose={onClose} width={900}
      footer={<><span className="muted small grow">Hoá đơn lập từ phiếu giao không xuất kho lại; giá vốn ghi Nợ 632 / Có 157 theo giá trị đã giao.</span>
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={!rows || chosen.size === 0} onClick={() => onPick((rows ?? []).filter((r) => chosen.has(r.delivery_line_id)))}>
          <Truck size={14} /> Thêm {chosen.size} dòng</button></>}>
      {rows === null ? <div className="muted">Đang tải…</div> : rows.length === 0 ? <div className="muted">Khách hàng không còn phiếu giao chưa xuất hoá đơn.</div> : (
        <table className="mini-table" data-testid="delivery-pick">
          <thead><tr><th style={{ width: 30 }} /><th>Phiếu giao</th><th>Ngày</th><th>Đơn hàng</th><th>Mặt hàng</th><th className="num">Đã giao</th><th className="num">Đã lập HĐ</th>
            <th className="num">Còn lại</th><th className="num">Số ngày</th></tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.delivery_line_id}>
                <td><input type="checkbox" disabled={r.pod_status === 'assigned'} title={r.pod_status === 'assigned' ? 'Đang chờ người giao xác nhận số khách nhận' : undefined} checked={chosen.has(r.delivery_line_id)} onChange={() => toggle(r.delivery_line_id)} /></td>
                <td>{r.voucher_no}{r.pod_status === 'assigned' ? <div className="muted small">chờ xác nhận giao</div> : null}</td><td>{fmtDate(r.voucher_date)}</td><td>{r.order_no ?? ''}</td><td>{r.item_code} – {r.item_name}</td>
                <td className="num">{fmtMoney(Number(r.quantity), 3)} {r.unit}</td><td className="num">{fmtMoney(Number(r.billed_qty), 3)}</td>
                <td className="num"><b>{fmtMoney(Number(r.remaining_qty), 3)}</b></td><td className="num">{r.days}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Dialog>
  );
}
