import { useEffect, useMemo, useState } from 'react';
import { Download, FileCode2, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { download, errorText, get } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtDateTime, fmtMoney, isoMonthStart, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from './CashScreens';

// ================================================================ Lệnh chi gửi ngân hàng (ISO 20022 pain.001.001.03)

type Cand = {
  voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; status: string; description: string | null;
  partner_code: string | null; partner_name: string | null; partner_bank_account: string | null; partner_bank_name: string | null; amount: number;
  last_msg_id: string | null; last_exported: string | null; problem: string | null;
};
type Data = { bank: { id: number; code: string; account_no: string; bank_name: string; currency: string; decimals: number }; rows: Cand[] };
type Order = { id: number; msg_id: string; execution_date: string; tx_count: number; total: number; created_at: string; created_by: string | null; bank_code: string; currency: string; matched: number };

/** Chọn giấy báo nợ chi từ một tài khoản ngân hàng → tệp XML lệnh chi nộp lên ngân hàng điện tử; sao kê camt trả lại EndToEndId thì tự khớp. */
export function PaymentOrderScreen() {
  const banks = useCatalog('bank-accounts');
  const opts = useMemo(() => banks.filter((b) => b.is_active).map((b) => ({ value: String(b.id), label: `${b.code} — ${b.account_no} · ${b.bank_name}` })), [banks]);
  const [bankId, setBankId] = useState<number | null>(null);
  const [from, setFrom] = useState(isoMonthStart());
  const [to, setTo] = useState(isoToday());
  const [exec, setExec] = useState(isoToday());
  const [data, setData] = useState<Data | null>(null);
  const [pick, setPick] = useState<Record<number, boolean>>({});
  const [orders, setOrders] = useState<Order[]>([]);
  const [busy, setBusy] = useState(false);

  useEffect(() => { if (bankId === null && opts.length > 0) setBankId(Number(opts[0].value)); }, [opts, bankId]);
  async function load() {
    if (!bankId) return;
    try {
      const [d, o] = await Promise.all([get<Data>('/payment-orders/candidates', { bankAccountId: bankId, from, to }), get<Order[]>('/payment-orders', { bankAccountId: bankId })]);
      setData(d);
      setOrders(o);
      setPick(Object.fromEntries(d.rows.filter((r) => !r.problem && !r.last_msg_id && r.status !== 'draft').map((r) => [r.voucher_id, true])));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  useEffect(() => { void load(); }, [bankId]); // eslint-disable-line react-hooks/exhaustive-deps

  const rows = data?.rows ?? [];
  const chosen = rows.filter((r) => pick[r.voucher_id]);
  const total = chosen.reduce((s, r) => s + Number(r.amount), 0);
  const dec = data?.bank.decimals ?? 0;

  async function exportXml() {
    if (chosen.some((r) => r.problem)) return toast('Bỏ chọn chứng từ còn lỗi (cột Kiểm tra) trước khi xuất.', 'error');
    const again = chosen.filter((r) => r.last_msg_id);
    if (again.length > 0 && !(await confirmDialog(`${again.length} chứng từ đã xuất lệnh chi trước đó (${again.map((r) => r.voucher_no).slice(0, 3).join(', ')}${again.length > 3 ? '…' : ''}). Xuất lại có thể làm ngân hàng chi hai lần — vẫn xuất?`))) return;
    setBusy(true);
    try {
      await download('/payment-orders/export', `lenh_chi_${data?.bank.code}_${exec}.xml`, { bank_account_id: bankId, execution_date: exec, voucher_ids: chosen.map((r) => r.voucher_id) });
      toast(`Đã xuất lệnh chi ${chosen.length} chứng từ — ${fmtMoney(total, dec)} ${data?.bank.currency}.`);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  const orderCols = useMemo<Column<Order>[]>(() => [
    { key: 'msg_id', title: 'Mã lệnh (MsgId)', width: 210 },
    { key: 'execution_date', title: 'Ngày chi', type: 'date', width: 95 },
    { key: 'tx_count', title: 'Số giao dịch', type: 'number', width: 90 },
    { key: 'total', title: 'Tổng tiền', type: 'money', width: 130 },
    { key: 'matched', title: 'Đã khớp sao kê', type: 'number', width: 105 },
    { key: 'created_at', title: 'Lúc xuất', width: 140, render: (r) => fmtDateTime(r.created_at) },
    { key: 'created_by', title: 'Người xuất', width: 110 },
    { key: 'dl', title: '', width: 70, render: (r) => <button className="link-btn" onClick={() => download(`/payment-orders/${r.id}/xml`, `${r.msg_id}.xml`).catch((e) => toast(errorText(e), 'error'))}><Download size={13} /> Tải</button> },
  ], []);

  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <label className="tb-field">Tài khoản <span style={{ width: 320 }}><Combo value={bankId ? String(bankId) : null} options={opts} dropdownWidth={420} onChange={(v) => setBankId(v ? Number(v) : null)} /></span></label>
        <label className="tb-field">Chứng từ từ <DateInput value={from} onChange={(v) => setFrom(v ?? isoMonthStart())} /></label>
        <label className="tb-field">đến <DateInput value={to} onChange={(v) => setTo(v ?? isoToday())} /></label>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <label className="tb-field">Ngày ngân hàng chi <DateInput value={exec} onChange={(v) => setExec(v ?? isoToday())} /></label>
        <button className="btn btn-primary" disabled={busy || chosen.length === 0 || !can('voucher.post')} onClick={exportXml}>
          <FileCode2 size={14} /> Xuất lệnh chi {chosen.length > 0 ? `${chosen.length} · ${fmtMoney(total, dec)}` : ''}
        </button>
      </div>
      <div className="split-fill">
        <div className="from-inv-wrap">
          <div className="muted small pad">
            Giấy báo nợ / chứng từ chi ghi tài khoản ngân hàng này (Có TK tiền gửi). Tệp XML theo chuẩn ISO 20022 pain.001.001.03 — nộp ở ngân hàng điện tử
            (chức năng chuyển tiền theo lô / tải tệp). Số tham chiếu (EndToEndId) = số chứng từ: khi nhập sao kê camt.053 ở Đối chiếu ngân hàng, dòng sao kê
            tự khớp đúng chứng từ. Tên, nội dung bỏ dấu tiếng Việt.
          </div>
          <table className="plain-table">
            <thead><tr>
              <th style={{ width: 34 }}><input type="checkbox" aria-label="Chọn tất cả" checked={rows.length > 0 && chosen.length === rows.filter((r) => !r.problem).length}
                onChange={(e) => setPick(Object.fromEntries(rows.filter((r) => !r.problem).map((r) => [r.voucher_id, e.target.checked])))} /></th>
              <th>Chứng từ</th><th>Ngày</th><th>Người nhận</th><th>Số tài khoản</th><th>Ngân hàng</th><th className="num">Số tiền</th><th>Nội dung</th><th>Kiểm tra</th>
            </tr></thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.voucher_id} className={r.problem ? 'row-overdue' : ''}>
                  <td><input type="checkbox" aria-label={`Chọn ${r.voucher_no}`} disabled={!!r.problem} checked={!!pick[r.voucher_id]} onChange={(e) => setPick({ ...pick, [r.voucher_id]: e.target.checked })} /></td>
                  <td><button type="button" className="link-btn" onClick={() => openVoucher(r.voucher_type, r.voucher_id)}>{r.voucher_no}</button>{r.status === 'draft' && <span className="muted small"> (nháp)</span>}</td>
                  <td>{fmtDate(r.voucher_date)}</td>
                  <td>{r.partner_code ? `${r.partner_code} — ` : ''}{r.partner_name}</td>
                  <td>{r.partner_bank_account}</td><td>{r.partner_bank_name}</td>
                  <td className="num">{fmtMoney(r.amount, dec)}</td>
                  <td>{r.description}</td>
                  <td className="small">{r.problem ? <span className="form-error">{r.problem}</span>
                    : r.last_msg_id ? <span className="muted">đã xuất {fmtDateTime(r.last_exported)} ({r.last_msg_id})</span> : <span className="muted">sẵn sàng</span>}</td>
                </tr>
              ))}
              {rows.length === 0 && <tr><td colSpan={9} className="muted center pad">Không có chứng từ chi từ tài khoản này trong khoảng ngày.</td></tr>}
            </tbody>
          </table>
          <div className="panel-title" style={{ marginTop: 12 }}>Các lần đã xuất</div>
          <div style={{ height: 220 }}>
            <DataGrid rows={orders} columns={orderCols} rowKey={(r) => r.id} storageKey="payment-orders" emptyText="Chưa xuất lệnh chi nào" />
          </div>
        </div>
      </div>
    </div>
  );
}
