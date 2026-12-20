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
  /** Trả lại hàng mua: số còn trả lại được tại ngày ghi sổ theo giá nhập thực tế (hàng nhập trước xuất trước / đích danh đã xuất khỏi lô thì giảm). */
  available?: number;
};

/** Số lượng còn lấy được của dòng nguồn (trả lại hàng mua: theo số còn trả lại được). */
export const sourceQty = (r: SourceRow) => Number(r.available ?? r.remaining);

/**
 * Chọn dòng từ chứng từ khác: hàng bán trả lại ← hoá đơn bán, trả lại hàng mua ← hoá đơn mua (cùng đối tượng, còn số lượng chưa trả),
 * chi phí mua về sau ← dòng nhập kho của hoá đơn mua / phiếu nhập.
 */
export function SourcePicker(props: {
  type: TradeType;
  partnerId: number | null;
  date: string | null;
  /** Ngày ghi sổ của chứng từ đang lập: tính số còn trả lại được của hàng mua. */
  postingDate?: string | null;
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
        type: props.type, partnerId: props.partnerId, from, to, voucherId: props.voucherId, date: props.postingDate ?? props.date,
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

  // Trả lại hàng mua: lô nhập trước xuất trước / đích danh đã xuất hết thì không trả theo dòng gốc được nữa.
  const blocked = (r: SourceRow) => r.available !== undefined && Number(r.available) <= 0;
  const toggle = (id: number) => setPicked((s) => {
    if (rows.some((r) => r.source_line_id === id && blocked(r))) return s;
    const n = new Set(s);
    if (n.has(id)) n.delete(id); else n.add(id);
    return n;
  });
  const pickable = shown.filter((r) => !blocked(r));
  const allOn = pickable.length > 0 && pickable.every((r) => picked.has(r.source_line_id));
  const isCost = !!def.costVoucher;
  const hasBlocked = shown.some(blocked);

  return (
    <Dialog
      title={`Lấy dòng từ ${def.sourceFrom}`}
      onClose={props.onClose}
      width="min(1100px, calc(96vw / var(--z, 1)))"
      footer={
        <>
          {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">
            {isCost ? 'Chọn các dòng hàng nhập kho được cộng chi phí.' : 'Số lượng trả lại điền sẵn bằng số còn lại, sửa được trên chứng từ.'}
            {hasBlocked && ' Dòng mờ: hàng của lô đã xuất hết theo nhập trước xuất trước / đích danh — bỏ dòng gốc để trả lại theo hàng đợi.'}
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
              <th style={{ width: 32 }}><input type="checkbox" checked={allOn} onChange={() => setPicked(allOn ? new Set() : new Set(pickable.map((r) => r.source_line_id)))} /></th>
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
              <tr key={r.source_line_id} className={picked.has(r.source_line_id) ? 'row-picked' : blocked(r) ? 'muted' : ''}
                title={blocked(r) ? `Lô đã xuất hết (còn chưa trả ${fmtMoney(r.remaining, 3)} nhưng đã xuất theo nhập trước xuất trước / đích danh)` : undefined}
                onClick={() => toggle(r.source_line_id)}>
                <td className="center"><input type="checkbox" checked={picked.has(r.source_line_id)} disabled={blocked(r)}
                  onChange={() => toggle(r.source_line_id)} onClick={(e) => e.stopPropagation()} /></td>
                <td>{fmtDate(r.voucher_date)}</td>
                <td>{r.voucher_no}</td>
                <td>{r.invoice_no}</td>
                {isCost && <td>{r.partner_name}</td>}
                <td>{r.item_code} — {r.item_name}</td>
                <td>{r.warehouse_code}</td>
                <td className="num">{fmtMoney(r.quantity, 3)}</td>
                {!isCost && <td className="num">{fmtMoney(sourceQty(r), 3)}</td>}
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
