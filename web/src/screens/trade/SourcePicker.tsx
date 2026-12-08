import { useEffect, useMemo, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { Dialog } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { fmtDate, fmtMoney, isoYearStart, plain } from '../../lib/format';
import { TRADE_TYPES, type TradeType } from './tradeTypes';

/** Một dòng có thể chọn làm dòng nguồn (trả lại theo hoá đơn gốc / chi phí mua về sau). */
export type SourceRow = {
  source_line_id: number; voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; invoice_no: string | null;
  partner_id: number | null; partner_name: string | null; currency: string; exchange_rate: number;
  item_id: number; item_code: string; item_name: string; unit: string; item_type: string; warehouse_id: number | null; warehouse_code: string | null;
  quantity: number; unit_price: number; discount_rate: number; discount_amount: number; vat_rate: number | null; account: string | null;
  job_id: number | null; unit_cost: number; cost_amount: number; remaining: number;
};

/**
 * Chọn dòng từ chứng từ khác: hàng bán trả lại ← hoá đơn bán, trả lại hàng mua ← hoá đơn mua (cùng đối tượng, còn số lượng chưa trả),
 * chi phí mua về sau ← dòng nhập kho của hoá đơn mua / phiếu nhập.
 */
export function SourcePicker(props: {
  type: TradeType;
  partnerId: number | null;
  date: string | null;
  voucherId: number | null;
  exclude: number[];
  onPick: (rows: SourceRow[]) => void;
  onClose: () => void;
}) {
  const def = TRADE_TYPES[props.type];
  const [from, setFrom] = useState<string | null>(isoYearStart(props.date ?? undefined));
  const [to, setTo] = useState<string | null>(props.date);
  const [rows, setRows] = useState<SourceRow[]>([]);
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [q, setQ] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);

  async function load() {
    setErr('');
    setBusy(true);
    try {
      setRows(await get<SourceRow[]>('/trade-vouchers/source-lines', {
        type: props.type, partnerId: props.partnerId, from, to, voucherId: props.voucherId,
      }));
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { load(); }, []);

  const shown = useMemo(() => {
    const k = plain(q.trim());
    return rows.filter((r) => !props.exclude.includes(r.source_line_id) &&
      (!k || plain(`${r.voucher_no} ${r.invoice_no ?? ''} ${r.item_code} ${r.item_name} ${r.partner_name ?? ''}`).includes(k)));
  }, [rows, q, props.exclude]);

  const toggle = (id: number) => setPicked((s) => {
    const n = new Set(s);
    if (n.has(id)) n.delete(id); else n.add(id);
    return n;
  });
  const allOn = shown.length > 0 && shown.every((r) => picked.has(r.source_line_id));
  const isCost = !!def.costVoucher;

  return (
    <Dialog
      title={`Lấy dòng từ ${def.sourceFrom}`}
      onClose={props.onClose}
      width="min(1100px, 96vw)"
      footer={
        <>
          {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">
            {isCost ? 'Chọn các dòng hàng nhập kho được cộng chi phí.' : 'Số lượng trả lại điền sẵn bằng số còn lại, sửa được trên chứng từ.'}
          </span>}
          <button className="btn" onClick={props.onClose}>Đóng</button>
          <button className="btn btn-primary" disabled={picked.size === 0}
            onClick={() => props.onPick(rows.filter((r) => picked.has(r.source_line_id)))}>
            Lấy {picked.size || ''} dòng
          </button>
        </>
      }
    >
      <div className="toolbar" style={{ marginBottom: 8 }}>
        <span className="muted small">Từ</span>
        <DateInput value={from} onChange={setFrom} />
        <span className="muted small">đến</span>
        <DateInput value={to} onChange={setTo} />
        <button className="btn" disabled={busy} onClick={load}><RefreshCw size={14} /> Tải</button>
        <input className="inp grow" placeholder="Lọc theo số chứng từ, hoá đơn, mặt hàng…" value={q} onChange={(e) => setQ(e.target.value)} />
      </div>
      <div className="picker-table">
        <table className="lines-table">
          <thead>
            <tr>
              <th style={{ width: 32 }}><input type="checkbox" checked={allOn} onChange={() => setPicked(allOn ? new Set() : new Set(shown.map((r) => r.source_line_id)))} /></th>
              <th style={{ width: 92 }}>Ngày</th>
              <th style={{ width: 120 }}>Số chứng từ</th>
              <th style={{ width: 90 }}>Số HĐ</th>
              {isCost && <th style={{ width: 200 }}>Đối tượng</th>}
              <th>Mặt hàng</th>
              <th style={{ width: 70 }}>Kho</th>
              <th style={{ width: 90 }} className="num">Số lượng</th>
              {!isCost && <th style={{ width: 90 }} className="num">Còn trả</th>}
              <th style={{ width: 110 }} className="num">{isCost ? 'Giá trị nhập' : 'Đơn giá'}</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((r) => (
              <tr key={r.source_line_id} className={picked.has(r.source_line_id) ? 'row-picked' : ''} onClick={() => toggle(r.source_line_id)}>
                <td className="center"><input type="checkbox" checked={picked.has(r.source_line_id)} onChange={() => toggle(r.source_line_id)} onClick={(e) => e.stopPropagation()} /></td>
                <td>{fmtDate(r.voucher_date)}</td>
                <td>{r.voucher_no}</td>
                <td>{r.invoice_no}</td>
                {isCost && <td>{r.partner_name}</td>}
                <td>{r.item_code} — {r.item_name}</td>
                <td>{r.warehouse_code}</td>
                <td className="num">{fmtMoney(r.quantity, 3)}</td>
                {!isCost && <td className="num">{fmtMoney(r.remaining, 3)}</td>}
                <td className="num">
                  {isCost ? fmtMoney(r.cost_amount) : fmtMoney(r.unit_price, 2)}
                  {!isCost && r.currency !== 'VND' && <span className="muted small"> {r.currency}</span>}
                </td>
              </tr>
            ))}
            {shown.length === 0 && (
              <tr><td colSpan={10} className="muted center" style={{ padding: 18 }}>{busy ? 'Đang tải…' : 'Không có dòng nào phù hợp.'}</td></tr>
            )}
          </tbody>
        </table>
      </div>
    </Dialog>
  );
}
