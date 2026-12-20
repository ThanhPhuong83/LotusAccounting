import { useMemo, useState } from 'react';
import { Check, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Dialog, toast } from '../../components/ui';
import { errorText, post } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDateTime, fmtMoney } from '../../lib/format';
import { useLoad } from '../inventory/WmsScreens';

// ================================================================ Giá đề nghị tại điểm bán (317): duyệt → đơn mở theo giá đó, từ chối → huỷ đơn, nhân viên được báo

type Row = { id: number; status: string; created_at: string; user_name: string; mine: boolean; partner_code: string; partner_name: string; area_name: string | null; order_id: number; order_no: string;
  total_amount: number; order_status: string; order_hold: string | null; decided_at: string | null; decision_note: string | null; decided_by_name: string | null; lines: string | null; worst_pct: number | null };
type Detail = { lines: { code: string; name: string; unit: string; quantity: number; list_price: number; price: number; reason: string; pct: number | null }[];
  order_lines: { code: string; name: string; unit: string; quantity: number; unit_price: number; amount: number; discount_amount: number; promotion: string | null }[] };
const STATUS: Record<string, string> = { pending: 'Chờ duyệt', approved: 'Đã duyệt', rejected: 'Từ chối', auto: 'Trong ngưỡng', cancelled: 'Đơn đã huỷ' };
const pct = (v: number | null) => (v == null ? 'chưa có giá' : `${v > 0 ? '+' : ''}${fmtMoney(v, 2)}%`);

export function PriceRequestsTab() {
  const [status, setStatus] = useState('pending');
  const [rows, load] = useLoad<Row[]>('/dms/price-requests', status ? { status } : undefined);
  const [sel, setSel] = useState<Row | null>(null);
  const [open, setOpen] = useState<Row | null>(null);
  const cols = useMemo<Column<Row>[]>(() => [
    { key: 'created_at', title: 'Gửi lúc', width: 130, value: (r) => fmtDateTime(r.created_at) }, { key: 'user_name', title: 'Nhân viên', width: 140 },
    { key: 'partner_name', title: 'Điểm bán', width: 200 }, { key: 'area_name', title: 'Khu vực', width: 110 }, { key: 'order_no', title: 'Đơn', width: 110 },
    { key: 'lines', title: 'Giá đề nghị / giá quy định', width: 260 }, { key: 'worst_pct', title: 'Lệch nhiều nhất', width: 110, value: (r) => pct(r.worst_pct), cellClass: (r) => (Number(r.worst_pct) < 0 ? 'text-warn' : undefined) },
    { key: 'total_amount', title: 'Giá trị đơn', type: 'money', width: 120 }, { key: 'status', title: 'Tình trạng', width: 100, value: (r) => STATUS[r.status] ?? r.status },
    { key: 'decided_by_name', title: 'Người xử lý', width: 130 }, { key: 'decision_note', title: 'Ghi chú', width: 180 }, { key: 'order_hold', title: 'Đơn còn chờ', width: 200 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <select className="inp" value={status} onChange={(e) => setStatus(e.target.value)} style={{ width: 150 }} data-testid="dms-price-status">
          {Object.entries(STATUS).map(([k, t]) => <option key={k} value={k}>{t}</option>)}<option value="">Tất cả</option></select>
        <button className="btn btn-primary" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="dms-price-open"><Check size={14} /> Xem, duyệt</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <div className="muted small pad">Nhân viên đề nghị giá khác giá quy định khi đặt hàng tại điểm bán; lệch quá ngưỡng của đơn vị (Thiết lập › Tuỳ chọn) thì đơn để nháp chờ duyệt. Duyệt: đơn mở theo giá đề nghị, rồi qua hạn mức nợ và quy trình phê duyệt như đơn thường. Từ chối: đơn bị huỷ, nhân viên thấy lý do trên điện thoại.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey="sales/dms-visits/prices" exportName="Gia de nghi" emptyText="Không có đề nghị giá" />
      {open && <PriceDialog row={open} onClose={() => setOpen(null)} onDone={() => { setOpen(null); setSel(null); void load(); }} />}
    </>
  );
}

function PriceDialog({ row, onClose, onDone }: { row: Row; onClose: () => void; onDone: () => void }) {
  const [d] = useLoad<Detail>(`/dms/price-requests/${row.id}`);
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const pending = row.status === 'pending';
  async function act(kind: 'approve' | 'reject') {
    if (busy) return;
    if (kind === 'reject' && !note.trim()) { setErr('Nhập lý do từ chối.'); return; }
    setBusy(true);
    try {
      const r = await post<{ hold?: string | null }>(`/dms/price-requests/${row.id}/${kind}`, { note: note.trim() || null });
      toast(kind === 'reject' ? `Đã từ chối, huỷ đơn ${row.order_no}.` : r?.hold ? `Đã duyệt giá. Đơn ${row.order_no} còn chờ: ${r.hold}` : `Đã duyệt giá, đơn ${row.order_no} đã mở.`, r?.hold ? 'warn' : undefined);
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`Giá đề nghị — ${row.partner_code} · ${row.partner_name}`} onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-price-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {pending && !row.mine && <><button className="btn btn-danger" disabled={busy} onClick={() => void act('reject')} data-testid="dms-price-reject">Từ chối, huỷ đơn</button>
          <button className="btn btn-primary" disabled={busy} onClick={() => void act('approve')} data-testid="dms-price-approve">Duyệt giá</button></>}</>}>
      <div className="small">{row.user_name} gửi lúc {fmtDateTime(row.created_at)} · Đơn <a href="#" onClick={(e) => { e.preventDefault(); drillTo('sales/orders', { open: row.order_id }); }}>{row.order_no}</a> · {fmtMoney(row.total_amount)}
        {!pending && ` · ${STATUS[row.status] ?? row.status}${row.decided_by_name ? ` bởi ${row.decided_by_name}` : ''}${row.decided_at ? ` ${fmtDateTime(row.decided_at)}` : ''}${row.decision_note ? `: ${row.decision_note}` : ''}`}</div>
      {pending && row.mine && <div className="notice warn">Bạn là người đề nghị giá này — người khác phụ trách khu vực hoặc người thiết lập duyệt.</div>}
      <h4>Giá đề nghị (trước thuế)</h4>
      <table className="tbl small" data-testid="dms-price-lines"><thead><tr><th>Mặt hàng</th><th>ĐVT</th><th className="num">SL</th><th className="num">Giá quy định</th><th className="num">Giá đề nghị</th><th className="num">Lệch</th><th>Lý do</th></tr></thead>
        <tbody>{(d?.lines ?? []).map((l, i) => <tr key={i}><td>{l.code} · {l.name}</td><td>{l.unit}</td><td className="num">{fmtMoney(l.quantity, 3)}</td><td className="num">{l.list_price ? fmtMoney(l.list_price, 2) : 'chưa có giá'}</td>
          <td className="num"><b>{fmtMoney(l.price, 2)}</b></td><td className={`num ${Number(l.pct) < 0 ? 'text-warn' : ''}`}>{pct(l.pct)}</td><td>{l.reason}</td></tr>)}</tbody></table>
      <p className="muted small">Giá quy định: theo bảng giá của khách, đã trừ chiết khấu, khuyến mại. Dòng có giá đề nghị không cộng thêm chiết khấu, khuyến mại, hàng tặng.</p>
      <h4>Cả đơn</h4>
      <table className="tbl small"><thead><tr><th>Mặt hàng</th><th>ĐVT</th><th className="num">SL</th><th className="num">Đơn giá</th><th className="num">Thành tiền</th><th className="num">Giảm</th><th>Khuyến mại</th></tr></thead>
        <tbody>{(d?.order_lines ?? []).map((l, i) => <tr key={i}><td>{l.code} · {l.name}</td><td>{l.unit}</td><td className="num">{fmtMoney(l.quantity, 3)}</td><td className="num">{fmtMoney(l.unit_price, 2)}</td><td className="num">{fmtMoney(l.amount)}</td><td className="num">{fmtMoney(l.discount_amount)}</td><td>{l.promotion}</td></tr>)}</tbody></table>
      {pending && !row.mine && <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú duyệt / lý do từ chối</span><input className="inp" value={note} maxLength={400} onChange={(e) => setNote(e.target.value)} data-testid="dms-price-note" /></label>}
    </Dialog>
  );
}
