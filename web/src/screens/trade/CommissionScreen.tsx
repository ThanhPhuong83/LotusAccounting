import { useCallback, useEffect, useMemo, useState } from 'react';
import { BookCheck, History, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney, isoMonthEnd, isoMonthStart } from '../../lib/format';
import { can } from '../../lib/session';
import { openTradeVoucher } from './tradeTypes';

type Summary = {
  salesperson_id: number; salesperson_code: string; salesperson_name: string; invoices: number; revenue: number; gross: number;
  commission: number; earned: number; posted: number; due: number;
};
type Doc = {
  voucher_id: number; voucher_type: string; voucher_no: string; date: string; partner_name: string | null; salesperson_id: number; salesperson_name: string;
  revenue: number; gross: number; commission: number; collected_ratio: number; earned: number; posted: number; due: number; rules: string;
};
type Result = { summary: Summary[]; docs: Doc[]; no_salesperson: number; mode: string };
type Posting = { id: number; voucher_id: number; voucher_no: string; posting_date: string; from_date: string; to_date: string; as_of: string; mode: string; total: number; created_by_name: string | null };

/**
 * Hoa hồng nhân viên bán hàng (145): bảng tính theo hoá đơn bán / hàng trả lại trong kỳ theo chính sách, ghi nhận khi xuất hoá đơn hoặc theo tiền đã thu;
 * hạch toán phần chưa hạch toán (Nợ chi phí bán hàng / Có phải trả NV), xem / huỷ các lần hạch toán.
 */
export function CommissionScreen() {
  const [from, setFrom] = useState<string | null>(isoMonthStart());
  const [to, setTo] = useState<string | null>(isoMonthEnd());
  const [mode, setMode] = useState('invoiced');
  const [asOf, setAsOf] = useState<string | null>(isoMonthEnd());
  const [data, setData] = useState<Result | null>(null);
  const [sel, setSel] = useState<Summary | null>(null);
  const [loading, setLoading] = useState(false);
  const [posting, setPosting] = useState(false);
  const [history, setHistory] = useState<Posting[] | null>(null);
  const canPost = can('voucher.post');

  const load = useCallback(async () => {
    if (!from || !to) return;
    setLoading(true);
    try {
      const r = await get<Result>('/commissions', { from, to, mode, asOf: mode === 'collected' ? asOf : null });
      setData(r);
      setSel((s) => r.summary.find((x) => x.salesperson_id === s?.salesperson_id) ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [from, to, mode, asOf]);
  useEffect(() => {
    load();
  }, [load]);

  async function openHistory() {
    try {
      setHistory(await get<Posting[]>('/commission-postings'));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function unpost(p: Posting) {
    if (!(await confirmDialog(<>Huỷ lần hạch toán hoa hồng <b>{p.voucher_no}</b> ({fmtMoney(Number(p.total))})? Phiếu kế toán sẽ bị xoá.</>, { danger: true, okText: 'Huỷ hạch toán' }))) return;
    try {
      await del(`/commission-postings/${p.id}`);
      toast('Đã huỷ lần hạch toán.');
      await openHistory();
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const sumColumns = useMemo<Column<Summary>[]>(() => [
    { key: 'salesperson_code', title: 'Mã NV', width: 90 },
    { key: 'salesperson_name', title: 'Nhân viên bán hàng', width: 200 },
    { key: 'invoices', title: 'Số hoá đơn', type: 'number', decimals: 0, width: 90, total: true },
    { key: 'revenue', title: 'Doanh thu thuần', type: 'money', width: 140, total: true },
    { key: 'gross', title: 'Lãi gộp', type: 'money', width: 130, total: true },
    { key: 'commission', title: 'Hoa hồng', type: 'money', width: 120, total: true },
    { key: 'earned', title: mode === 'collected' ? 'Được hưởng (đã thu)' : 'Được hưởng', type: 'money', width: 140, total: true },
    { key: 'posted', title: 'Đã hạch toán', type: 'money', width: 120, total: true },
    { key: 'due', title: 'Cần hạch toán', type: 'money', width: 120, total: true, render: (r) => <b className={Number(r.due) < 0 ? 'text-err' : ''}>{fmtMoney(Number(r.due))}</b> },
  ], [mode]);
  const docColumns = useMemo<Column<Doc>[]>(() => [
    { key: 'date', title: 'Ngày', type: 'date', width: 92 },
    {
      key: 'voucher_no', title: 'Chứng từ', width: 120,
      render: (d) => <a className="link" onClick={() => openTradeVoucher(d.voucher_type, d.voucher_id)}>{d.voucher_type === 'TL' ? 'Trả lại ' : ''}{d.voucher_no}</a>,
    },
    { key: 'partner_name', title: 'Khách hàng', width: 180 },
    { key: 'salesperson_name', title: 'Nhân viên', width: 150 },
    { key: 'revenue', title: 'Doanh thu thuần', type: 'money', width: 130, total: true },
    { key: 'gross', title: 'Lãi gộp', type: 'money', width: 120, total: true },
    { key: 'rules', title: 'Chính sách', width: 200 },
    { key: 'commission', title: 'Hoa hồng', type: 'money', width: 110, total: true },
    ...(mode === 'collected' ? [{ key: 'collected_ratio', title: 'Đã thu', width: 70, align: 'center', value: (d: Doc) => `${Math.round(Number(d.collected_ratio) * 100)}%` } as Column<Doc>] : []),
    { key: 'earned', title: 'Được hưởng', type: 'money', width: 110, total: true },
    { key: 'posted', title: 'Đã hạch toán', type: 'money', width: 110, total: true },
    { key: 'due', title: 'Cần hạch toán', type: 'money', width: 110, total: true },
  ], [mode]);
  const docs = (data?.docs ?? []).filter((d) => !sel || d.salesperson_id === sel.salesperson_id);
  const due = (data?.summary ?? []).reduce((s, x) => s + Number(x.due), 0);

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Hoá đơn từ <DateInput value={from} onChange={setFrom} /></label>
        <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label>
        <select className="inp tb-select" value={mode} onChange={(e) => setMode(e.target.value)} aria-label="Ghi nhận hoa hồng">
          <option value="invoiced">Ghi nhận khi xuất hoá đơn</option>
          <option value="collected">Theo tiền đã thu</option>
        </select>
        {mode === 'collected' && <label className="tb-field">thu tới <DateInput value={asOf} onChange={setAsOf} /></label>}
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={!canPost || due === 0} onClick={() => setPosting(true)}><BookCheck size={15} /> Hạch toán {due ? fmtMoney(due) : ''}</button>
        <button className="btn" onClick={openHistory}><History size={15} /> Các lần hạch toán</button>
        <a className="link small" onClick={() => drillTo('sales/commission-rules', {})}>Chính sách hoa hồng</a>
      </div>
      {data && data.no_salesperson > 0 && (
        <div className="check-strip warn">{data.no_salesperson} hoá đơn bán trong kỳ chưa ghi nhân viên bán hàng — không tính hoa hồng.</div>
      )}
      <div className="split-top">
        <DataGrid rows={data?.summary ?? []} columns={sumColumns} rowKey={(r) => r.salesperson_id} selectedKey={sel?.salesperson_id}
          onSelect={(r) => setSel((s) => (s?.salesperson_id === r.salesperson_id ? null : r))} loading={loading} storageKey="commissions.summary"
          exportName="Hoa hong theo nhan vien" emptyText="Không có hoá đơn có nhân viên bán hàng trong kỳ, hoặc chưa khai chính sách hoa hồng" />
      </div>
      <div className="split-bottom">
        <div className="panel-title">Chi tiết theo hoá đơn {sel ? <span className="muted">— {sel.salesperson_name} (bấm lại để xem tất cả)</span> : null}</div>
        <DataGrid rows={docs} columns={docColumns} rowKey={(d) => `${d.voucher_id}-${d.salesperson_id}`} storageKey="commissions.docs"
          exportName="Hoa hong theo hoa don" emptyText="Không có hoá đơn" />
      </div>
      {posting && from && to && (
        <PostDialog from={from} to={to} mode={mode} asOf={mode === 'collected' ? asOf : to} due={due} onClose={() => setPosting(false)}
          onDone={() => { setPosting(false); load(); }} />
      )}
      {history && (
        <Dialog title="Các lần hạch toán hoa hồng" onClose={() => setHistory(null)} width={860} footer={<button className="btn" onClick={() => setHistory(null)}>Đóng</button>}>
          {history.length === 0 ? <div className="muted">Chưa hạch toán lần nào.</div> : (
            <table className="mini-table" data-testid="commission-postings">
              <thead><tr><th>Phiếu</th><th>Ngày</th><th>Kỳ hoá đơn</th><th>Ghi nhận</th><th className="num">Số tiền</th><th>Người lập</th><th /></tr></thead>
              <tbody>
                {history.map((p, i) => (
                  <tr key={p.id}>
                    <td>{p.voucher_no}</td><td>{fmtDate(p.posting_date)}</td><td>{fmtDate(p.from_date)} – {fmtDate(p.to_date)}</td>
                    <td>{p.mode === 'collected' ? `Đã thu tới ${fmtDate(p.as_of)}` : 'Khi xuất hoá đơn'}</td>
                    <td className="num">{fmtMoney(Number(p.total))}</td><td>{p.created_by_name ?? ''}</td>
                    <td>{i === 0 && canPost && <button className="icon-btn" title="Huỷ lần hạch toán này" onClick={() => unpost(p)}><Trash2 size={15} /></button>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </Dialog>
      )}
    </div>
  );
}

function PostDialog({ from, to, mode, asOf, due, onClose, onDone }: {
  from: string; to: string; mode: string; asOf: string | null; due: number; onClose: () => void; onDone: () => void;
}) {
  const [date, setDate] = useState<string | null>(mode === 'collected' ? asOf : to);
  const [expense, setExpense] = useState<string | null>('6411');
  const [payable, setPayable] = useState<string | null>('3341');
  const [busy, setBusy] = useState(false);
  const accounts = useCatalog('accounts');
  const opts = (pred: (c: string) => boolean): ComboOption[] => accounts.filter((a) => a.is_detail && a.is_active && pred(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name }));

  async function go() {
    setBusy(true);
    try {
      const r = await post<{ voucher_id: number; total: number }>('/commissions/post', {
        from, to, as_of: asOf, mode, date, expense_account: expense, payable_account: payable,
      });
      toast(`Đã hạch toán hoa hồng ${fmtMoney(Number(r.total))}.`);
      onDone();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title="Hạch toán hoa hồng" onClose={onClose} width={560}
      footer={<><span className="muted small grow">Một phiếu kế toán, mỗi nhân viên một dòng; số âm (trả lại hàng, hoá đơn bị huỷ) ghi ngược.</span>
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !date} onClick={go}><BookCheck size={15} /> Hạch toán {fmtMoney(due)}</button></>}>
      <div className="form-grid" data-testid="commission-post">
        <label className="fld"><span>Ngày hạch toán</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>TK chi phí (Nợ)</span><Combo value={expense} options={opts((c) => c.startsWith('6'))} showValue dropdownWidth={360} onChange={setExpense} /></label>
        <label className="fld"><span>TK phải trả (Có)</span>
          <Combo value={payable} options={opts((c) => c.startsWith('334') || c.startsWith('338') || c.startsWith('331'))} showValue dropdownWidth={360} onChange={setPayable} /></label>
      </div>
    </Dialog>
  );
}
