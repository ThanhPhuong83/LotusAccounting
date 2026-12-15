import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { Link2, Mail, RefreshCw, Send, Trash2, Unlink, Users, Wand2 } from 'lucide-react';
import { DataGrid, gridParams, type Column, type GridPageResult } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtDateTime, fmtMoney, isoMonthEnd, isoMonthStart } from '../../lib/format';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { openTradeVoucher } from '../trade/tradeTypes';
import { ReportFrame, presetRange, useRemoteGrid, type Range } from './ReportFrame';
import { MailTemplateDialog, mailKindOf } from './MailTemplateDialog';

/** Biên bản đối chiếu công nợ PDF (máy chủ dựng), mở ở thẻ mới. */
export function printDebtConfirmation(account: string, partnerId: number, from: string, to: string) {
  const q = new URLSearchParams({ account, partnerId: String(partnerId), from, to });
  openPdf(`/reports/debt-confirmation/pdf?${q}`, `doi-chieu-cong-no-${partnerId}.pdf`).catch((e) => toast(errorText(e), 'error'));
}

function openVoucher(type: string | null, id: number | null) {
  if (!id || !type) return;
  try {
    if (!openTradeVoucher(type, id)) printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

// ================================================================ Đối trừ thanh toán với hoá đơn

type WsInvoice = {
  kind: string; voucher_id: number | null; opening_invoice_id: number | null; voucher_type: string | null; doc_no: string; invoice_no: string | null;
  doc_date: string; due_date: string; amount: number; settled: number; remaining: number;
  /** Hoá đơn mua lệch đơn mua chưa gỡ chặn: không đối trừ được. */
  blocked_reason?: string | null;
};
type WsPayment = { voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; description: string | null; amount: number; settled: number; available: number };
type WsSettle = { id: number; amount: number; created_at: string; payment_no: string; payment_date: string; invoice_doc_no: string; invoice_no: string | null; created_by_name: string | null };
type Ws = { invoices: WsInvoice[]; payments: WsPayment[]; settlements: WsSettle[] };
type AutoItem = { payment_voucher_id: number; payment_no: string; invoice_voucher_id: number | null; opening_invoice_id: number | null; invoice_doc_no: string; amount: number };

const invKey = (i: { voucher_id: number | null; opening_invoice_id: number | null }) => (i.voucher_id ? `v${i.voucher_id}` : `o${i.opening_invoice_id}`);

/** Chỉ ra phiếu thu / chi (hoặc bù trừ, trả lại hàng…) trả cho hoá đơn nào. Phần chưa đối trừ vẫn tự trừ theo hạn sớm nhất. */
export function DebtSettlementScreen({ account: defAccount }: { account: string }) {
  const payable = defAccount.startsWith('3');
  const partners = useCatalog('partners');
  const partnerOpts = useMemo(
    () => partners.filter((p) => p.is_active && (payable ? p.is_supplier : p.is_customer)).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    [partners, payable],
  );
  const [account, setAccount] = useState(defAccount);
  const [partnerId, setPartnerId] = useState<number | null>(null);
  const [ws, setWs] = useState<Ws | null>(null);
  const [loading, setLoading] = useState(false);
  const [pay, setPay] = useState<WsPayment | null>(null);
  const [alloc, setAlloc] = useState<WsPayment | null>(null);
  const [auto, setAuto] = useState<AutoItem[] | null>(null);
  const [batch, setBatch] = useState<'settle' | 'undo' | null>(null);
  const canPost = can('voucher.post');

  const load = async (pid = partnerId) => {
    if (!pid || !account) return;
    setLoading(true);
    try {
      setWs(await get<Ws>('/debt-settlements/workspace', { account, partnerId: pid }));
      setPay(null);
    } catch (e) {
      toast(errorText(e), 'error');
      setWs(null);
    } finally {
      setLoading(false);
    }
  };

  async function suggest() {
    if (!partnerId) return;
    try {
      const r = await post<{ items: AutoItem[] }>('/debt-settlements/auto', { account, partner_id: partnerId, apply: false });
      if (!r.items.length) return toast('Không còn chứng từ thanh toán hoặc hoá đơn nào để đối trừ.');
      setAuto(r.items);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function applyAuto() {
    try {
      const r = await post<{ total: number }>('/debt-settlements/auto', { account, partner_id: partnerId, apply: true });
      toast(`Đã đối trừ ${fmtMoney(r.total)}.`);
      setAuto(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function remove(s: WsSettle) {
    if (!(await confirmDialog(<>Bỏ đối trừ <b>{s.payment_no}</b> → <b>{s.invoice_doc_no}</b> ({fmtMoney(s.amount)})?</>, { danger: true, okText: 'Bỏ đối trừ' }))) return;
    try {
      await del(`/debt-settlements/${s.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const invCols = useMemo<Column<WsInvoice>[]>(() => [
    { key: 'doc_no', title: 'Chứng từ', width: 110, render: (r) => (<>
        {r.voucher_id ? <span className="link">{r.doc_no}</span> : r.doc_no}
        {r.blocked_reason && <> <span className="badge badge-err" title={r.blocked_reason}>Chặn TT</span></>}
      </>) },
    { key: 'invoice_no', title: 'Số HĐ', width: 70 },
    { key: 'doc_date', title: 'Ngày', type: 'date', width: 92 },
    { key: 'due_date', title: 'Hạn', type: 'date', width: 92 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 110, total: true },
    { key: 'remaining', title: 'Chưa đối trừ', type: 'money', width: 110, total: true },
  ], []);
  const payCols = useMemo<Column<WsPayment>[]>(() => [
    { key: 'voucher_no', title: 'Chứng từ', width: 110, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 92 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 110, total: true },
    { key: 'available', title: 'Chưa đối trừ', type: 'money', width: 110, total: true },
    { key: 'description', title: 'Diễn giải', width: 170 },
  ], []);
  const setCols = useMemo<Column<WsSettle>[]>(() => [
    { key: 'payment_no', title: 'Chứng từ thanh toán', width: 140 },
    { key: 'payment_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'invoice_doc_no', title: 'Trả cho hoá đơn', width: 140 },
    { key: 'invoice_no', title: 'Số HĐ', width: 90 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 120, total: true },
    { key: 'created_by_name', title: 'Người đối trừ', width: 140 },
    { key: 'created_at', title: 'Lúc', width: 130, value: (r) => fmtDateTime(r.created_at) },
  ], []);

  const pane = (title: string, child: ReactNode, extra?: ReactNode) => (
    <div style={{ display: 'flex', flexDirection: 'column', minHeight: 0, minWidth: 0 }}>
      <div className="settle-pane-head"><b>{title}</b>{extra}</div>
      <div style={{ flex: 1, minHeight: 0, display: 'flex', flexDirection: 'column' }}>{child}</div>
    </div>
  );

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Tài khoản <input className="inp w-80" value={account} onChange={(e) => setAccount(e.target.value.trim())} /></label>
        <label className="tb-field">{payable ? 'Nhà cung cấp' : 'Khách hàng'}
          <span style={{ width: 280 }}><Combo value={partnerId ? String(partnerId) : null} options={partnerOpts} dropdownWidth={420}
            onChange={(v) => { const id = v ? Number(v) : null; setPartnerId(id); setWs(null); if (id) load(id); }} /></span>
        </label>
        <button className="btn" disabled={!partnerId} onClick={() => load()}><RefreshCw size={14} /> Tải lại</button>
        <button className="btn btn-primary" disabled={!ws || !canPost} onClick={suggest}><Wand2 size={14} /> Đối trừ tự động</button>
        <button className="btn" disabled={!pay || !canPost || Number(pay.available) <= 0} onClick={() => pay && setAlloc(pay)}><Link2 size={14} /> Phân bổ chứng từ đã chọn</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canPost || !account} onClick={() => setBatch('settle')} title="Đối trừ tự động cho nhiều / mọi đối tượng một lần"><Users size={14} /> Đối trừ nhiều đối tượng</button>
        <button className="btn" disabled={!canPost || !account} onClick={() => setBatch('undo')} title="Bỏ đối trừ các chứng từ thanh toán trong khoảng ngày, nhiều đối tượng"><Unlink size={14} /> Bỏ đối trừ hàng loạt</button>
        <span className="toolbar-sep" />
        <span className="muted small">Chọn chứng từ thanh toán bên phải rồi phân bổ vào hoá đơn. Phần chưa đối trừ, báo cáo tuổi nợ tự trừ vào hoá đơn hạn sớm nhất.</span>
      </div>
      <div className="split-fill">
        {!partnerId && <div className="muted pad">Chọn {payable ? 'nhà cung cấp' : 'khách hàng'} để xem hoá đơn và chứng từ thanh toán.</div>}
        {partnerId && (
          <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0,1fr) minmax(0,1fr)', gridTemplateRows: 'minmax(0,3fr) minmax(0,2fr)', gap: 8, flex: 1, minHeight: 0 }}>
            {pane('Hoá đơn (ghi tăng công nợ)', <DataGrid rows={ws?.invoices ?? []} columns={invCols} rowKey={invKey} loading={loading}
              onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)} storageKey="settle-invoices" exportName="Hoa don doi tru" emptyText="Không có hoá đơn" />)}
            {pane('Chứng từ thanh toán (ghi giảm)', <DataGrid rows={ws?.payments ?? []} columns={payCols} rowKey={(r) => r.voucher_id} loading={loading}
              selectedKey={pay?.voucher_id ?? null} onSelect={setPay} onOpen={(r) => canPost && Number(r.available) > 0 && setAlloc(r)}
              rowMenu={(r) => [
                { label: 'Phân bổ vào hoá đơn…', icon: <Link2 size={14} />, onClick: () => setAlloc(r), disabled: !canPost || Number(r.available) <= 0 },
                { label: 'Mở chứng từ', onClick: () => openVoucher(r.voucher_type, r.voucher_id) },
              ]}
              storageKey="settle-payments" exportName="Chung tu thanh toan" emptyText="Không có chứng từ thanh toán" />)}
            <div style={{ gridColumn: '1 / span 2', display: 'flex', flexDirection: 'column', minHeight: 0 }}>
              {pane('Đã đối trừ', <DataGrid rows={ws?.settlements ?? []} columns={setCols} rowKey={(r) => r.id} loading={loading}
                rowMenu={(r) => [{ label: 'Bỏ đối trừ', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canPost, danger: true }]}
                storageKey="settle-done" exportName="Da doi tru" emptyText="Chưa đối trừ đích danh" />)}
            </div>
          </div>
        )}
      </div>
      {batch && <BatchSettleDialog mode={batch} account={account} payable={payable} onClose={() => setBatch(null)} onDone={() => { setBatch(null); if (partnerId) load(); }} />}
      {alloc && ws && partnerId && (
        <AllocateDialog account={account} partnerId={partnerId} payment={alloc} invoices={ws.invoices.filter((i) => Number(i.remaining) > 0 && !i.blocked_reason)}
          blocked={ws.invoices.filter((i) => Number(i.remaining) > 0 && !!i.blocked_reason).length}
          onClose={() => setAlloc(null)} onSaved={() => { setAlloc(null); load(); }} />
      )}
      {auto && (
        <Dialog title="Đối trừ tự động theo hạn" onClose={() => setAuto(null)} width={640}
          footer={<><span className="grow muted small">Tổng {fmtMoney(auto.reduce((s, i) => s + Number(i.amount), 0))}</span>
            <button className="btn" onClick={() => setAuto(null)}>Huỷ</button><button className="btn btn-primary" onClick={applyAuto}>Đối trừ</button></>}>
          <p className="muted small">Tiền chưa đối trừ của từng chứng từ thanh toán (cũ trước) trả cho hoá đơn còn lại có hạn sớm nhất:</p>
          <table className="plain-table">
            <thead><tr><th>Chứng từ thanh toán</th><th>Hoá đơn</th><th className="num">Số tiền</th></tr></thead>
            <tbody>{auto.map((i, k) => <tr key={k}><td>{i.payment_no}</td><td>{i.invoice_doc_no}</td><td className="num">{fmtMoney(i.amount)}</td></tr>)}</tbody>
          </table>
        </Dialog>
      )}
    </div>
  );
}

type BatchRow = { partner_id: number; partner_code: string; partner_name: string; count: number; total: number };

/** Đối trừ tự động nhiều đối tượng / bỏ đối trừ hàng loạt: xem trước từng đối tượng → tích chọn → áp dụng. */
function BatchSettleDialog({ mode, account, payable, onClose, onDone }: {
  mode: 'settle' | 'undo'; account: string; payable: boolean; onClose: () => void; onDone: () => void;
}) {
  const undo = mode === 'undo';
  const [from, setFrom] = useState<string | null>(isoMonthStart());
  const [to, setTo] = useState<string | null>(isoMonthEnd());
  const [rows, setRows] = useState<BatchRow[] | null>(null);
  const [picked, setPicked] = useState<number[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const url = undo ? '/debt-settlements/undo-batch' : '/debt-settlements/auto-batch';
  const body = (apply: boolean, ids: number[] | null) => (undo ? { account, from, to, partner_ids: ids, apply } : { account, partner_ids: ids, apply });

  async function preview() {
    setErr('');
    setBusy(true);
    try {
      const r = await post<{ partners: BatchRow[] }>(url, body(false, null));
      setRows(r.partners);
      setPicked(r.partners.map((x) => x.partner_id));
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  useEffect(() => { if (!undo) void preview(); }, []);

  async function apply() {
    if (!picked.length) return setErr('Chọn ít nhất một đối tượng.');
    const sel = (rows ?? []).filter((x) => picked.includes(x.partner_id));
    const sum = sel.reduce((a, x) => a + Number(x.total), 0);
    if (undo && !(await confirmDialog(<>Bỏ đối trừ <b>{sel.reduce((a, x) => a + x.count, 0)}</b> dòng ({fmtMoney(sum)}) của <b>{sel.length}</b> đối tượng?</>,
      { danger: true, okText: 'Bỏ đối trừ' }))) return;
    setBusy(true);
    try {
      const r = await post<{ total: number; partners: BatchRow[] }>(url, body(true, picked));
      toast(`${undo ? 'Đã bỏ đối trừ' : 'Đã đối trừ'} ${fmtMoney(r.total)} — ${r.partners.length} đối tượng.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  const all = rows !== null && rows.length > 0 && picked.length === rows.length;
  const chosen = (rows ?? []).filter((x) => picked.includes(x.partner_id));
  const who = payable ? 'nhà cung cấp' : 'khách hàng';
  return (
    <Dialog title={undo ? `Bỏ đối trừ hàng loạt — TK ${account}` : `Đối trừ tự động nhiều ${who} — TK ${account}`} onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{rows ? `Chọn ${chosen.length}/${rows.length} — ${fmtMoney(chosen.reduce((a, x) => a + Number(x.total), 0))}` : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className={'btn ' + (undo ? 'btn-danger' : 'btn-primary')} disabled={busy || !rows || !picked.length} onClick={apply}>
          {undo ? <><Unlink size={14} /> Bỏ đối trừ</> : <><Wand2 size={14} /> Đối trừ</>} {picked.length} đối tượng</button></>}>
      <p className="muted small">
        {undo
          ? 'Bỏ các dòng đối trừ của chứng từ thanh toán có ngày trong khoảng — hoá đơn trở lại chưa đối trừ (báo cáo tuổi nợ tự trừ theo hạn). Không đổi sổ cái.'
          : `Mỗi ${who}: tiền chưa đối trừ của chứng từ thanh toán (cũ trước) trả hoá đơn còn lại hạn sớm nhất; chứng từ gắn hợp đồng trả hoá đơn cùng hợp đồng trước.`}
      </p>
      {undo && (
        <div className="toolbar" style={{ padding: 0 }}>
          <span className="muted small">Chứng từ thanh toán từ</span><DateInput value={from} onChange={setFrom} /><span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
          <button className="btn" disabled={busy || !from || !to} onClick={preview}><RefreshCw size={14} /> Xem</button>
        </div>
      )}
      {rows === null
        ? <div className="muted pad">{busy ? 'Đang tính…' : 'Chọn khoảng ngày rồi bấm Xem.'}</div>
        : rows.length === 0
          ? <div className="muted pad">{undo ? 'Không có dòng đối trừ nào trong khoảng.' : `Không ${who} nào còn chứng từ thanh toán và hoá đơn để đối trừ.`}</div>
          : (
            <div style={{ maxHeight: 380, overflow: 'auto' }}>
              <table className="plain-table">
                <thead><tr>
                  <th style={{ width: 30 }}><input type="checkbox" checked={all} onChange={() => setPicked(all ? [] : rows.map((x) => x.partner_id))} /></th>
                  <th style={{ width: 100 }}>Mã</th><th>Tên</th><th className="num" style={{ width: 70 }}>Số dòng</th><th className="num" style={{ width: 130 }}>Số tiền</th>
                </tr></thead>
                <tbody>{rows.map((x) => (
                  <tr key={x.partner_id}>
                    <td className="center"><input type="checkbox" checked={picked.includes(x.partner_id)}
                      onChange={() => setPicked(picked.includes(x.partner_id) ? picked.filter((k) => k !== x.partner_id) : [...picked, x.partner_id])} /></td>
                    <td>{x.partner_code}</td><td>{x.partner_name}</td><td className="num">{x.count}</td><td className="num">{fmtMoney(x.total)}</td>
                  </tr>
                ))}</tbody>
              </table>
            </div>
          )}
    </Dialog>
  );
}

function AllocateDialog({ account, partnerId, payment, invoices, blocked, onClose, onSaved }: {
  account: string; partnerId: number; payment: WsPayment; invoices: WsInvoice[]; blocked: number; onClose: () => void; onSaved: () => void;
}) {
  // Gợi ý: số còn lại của chứng từ trả lần lượt hoá đơn hạn sớm nhất.
  const [amounts, setAmounts] = useState<Record<string, number | null>>(() => {
    let left = Number(payment.available);
    const a: Record<string, number | null> = {};
    for (const i of invoices) {
      const x = Math.min(left, Number(i.remaining));
      a[invKey(i)] = x > 0 ? x : null;
      left -= Math.max(x, 0);
    }
    return a;
  });
  const [err, setErr] = useState('');
  const total = Object.values(amounts).reduce<number>((s, v) => s + (v ?? 0), 0);
  async function save() {
    const items = invoices.filter((i) => (amounts[invKey(i)] ?? 0) > 0).map((i) => ({
      payment_voucher_id: payment.voucher_id, invoice_voucher_id: i.voucher_id, opening_invoice_id: i.opening_invoice_id, amount: amounts[invKey(i)],
    }));
    if (!items.length) return setErr('Chưa nhập số tiền cho hoá đơn nào.');
    if (total > Number(payment.available)) return setErr(`Vượt số còn lại của ${payment.voucher_no} (${fmtMoney(payment.available)}).`);
    try {
      await post('/debt-settlements', { account, partner_id: partnerId, items });
      toast('Đã đối trừ.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={<>Phân bổ {payment.voucher_no} ({fmtDate(payment.voucher_date)}) — còn {fmtMoney(payment.available)}</>} onClose={onClose} width={760}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Đang phân bổ {fmtMoney(total)}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu đối trừ</button></>}>
      {blocked > 0 && <div className="check-strip warn">{blocked} hoá đơn mua đang bị chặn thanh toán vì lệch đơn mua — không đối trừ được cho tới khi gỡ chặn.</div>}
      {invoices.length === 0 ? <div className="muted">Không còn hoá đơn nào chưa đối trừ.</div> : (
        <table className="plain-table">
          <thead><tr><th>Hoá đơn</th><th>Số HĐ</th><th>Ngày</th><th>Hạn</th><th className="num">Còn chưa đối trừ</th><th className="num" style={{ width: 160 }}>Trừ lần này</th></tr></thead>
          <tbody>{invoices.map((i) => (
            <tr key={invKey(i)}>
              <td>{i.doc_no}</td><td>{i.invoice_no}</td><td>{fmtDate(i.doc_date)}</td><td>{fmtDate(i.due_date)}</td>
              <td className="num">{fmtMoney(i.remaining)}</td>
              <td><MoneyInput value={amounts[invKey(i)] ?? null} onChange={(v) => setAmounts({ ...amounts, [invKey(i)]: v })} /></td>
            </tr>
          ))}</tbody>
        </table>
      )}
    </Dialog>
  );
}

// ================================================================ Sổ theo dõi thanh toán hoá đơn

type PayRow = {
  partner_id: number; partner_code: string; partner_name: string; kind: string; voucher_id: number | null; voucher_type: string | null; doc_no: string;
  invoice_no: string | null; doc_date: string; due_date: string; amount: number; settled: number; auto_paid: number; paid: number; remaining: number;
  days_overdue: number; status: 'paid' | 'partial' | 'open' | 'overdue'; payments: string;
};
const STATUS: Record<string, string> = { paid: 'Đã trả hết', partial: 'Trả một phần', open: 'Chưa đến hạn', overdue: 'Quá hạn' };

/** Từng hoá đơn trong kỳ: đã trả đích danh, tự trừ theo hạn, còn lại, quá hạn. */
export function InvoicePaymentScreen({ screenKey, account }: { screenKey: string; account: string }) {
  const [params, setParams] = useState<Range & { account: string; status: string }>({ ...presetRange('year'), account, status: 'all' });
  // Phân trang phía máy chủ (TK 131 cả năm vài chục nghìn hoá đơn).
  const { remote, run, ranAt, ran } = useRemoteGrid(params, (p, g) => get<GridPageResult<PayRow>>('/reports/invoice-payments', { ...p, ...gridParams(g) }));
  const columns = useMemo<Column<PayRow>[]>(() => [
    { key: 'partner_code', title: 'Mã đối tượng', width: 100 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 200 },
    { key: 'doc_no', title: 'Chứng từ', width: 150, render: (r) => (r.voucher_id ? <span className="link">{r.doc_no}</span> : r.doc_no) },
    { key: 'invoice_no', title: 'Số HĐ', width: 90 },
    { key: 'doc_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'due_date', title: 'Hạn', type: 'date', width: 90 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 120, total: true },
    { key: 'settled', title: 'Trả đích danh', type: 'money', width: 120, total: true },
    { key: 'auto_paid', title: 'Tự trừ theo hạn', type: 'money', width: 120, total: true },
    { key: 'remaining', title: 'Còn nợ', type: 'money', width: 120, total: true },
    { key: 'days_overdue', title: 'Quá hạn (ngày)', type: 'number', width: 90 },
    { key: 'status', title: 'Tình trạng', width: 110, value: (r) => STATUS[r.status] ?? r.status },
    { key: 'payments', title: 'Chứng từ thanh toán đích danh', width: 300 },
  ], []);
  return (
    <ReportFrame screenKey={screenKey} params={params} setParams={setParams} onRun={() => run()} loading={false} ranAt={ranAt}
      extra={<>
        <label className="tb-field">Tài khoản <input className="inp w-80" value={params.account} onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>
        <label className="tb-field">Tình trạng
          <select className="inp tb-select" value={params.status} onChange={(e) => setParams({ ...params, status: e.target.value })}>
            <option value="all">Tất cả</option><option value="unpaid">Còn nợ</option><option value="overdue">Quá hạn</option>
            <option value="partial">Trả một phần</option><option value="open">Chưa đến hạn</option><option value="paid">Đã trả hết</option>
          </select>
        </label>
      </>}>
      <div className="report-head">
        <h2>SỔ THEO DÕI THANH TOÁN HOÁ ĐƠN {account.startsWith('3') ? 'PHẢI TRẢ' : 'PHẢI THU'}</h2>
        <div className="muted">Tài khoản {ran.account} · Hoá đơn từ {fmtDate(ran.from)} đến {fmtDate(ran.to)} · Số đã trả tính đến {fmtDate(ran.to)}</div>
      </div>
      <DataGrid rows={[]} remote={remote} columns={columns} rowKey={(r) => `${r.partner_id}-${r.kind}-${r.voucher_id ?? r.doc_no}`} totalsOnTop
        onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
        rowClass={(r) => (r.status === 'overdue' ? 'row-overdue' : undefined)}
        storageKey={'invoice-payments.' + screenKey} exportName={`Theo doi thanh toan ${ran.account} ${ran.from}_${ran.to}`} emptyText="Không có hoá đơn" />
    </ReportFrame>
  );
}

// ================================================================ Thư nhắc nợ

type Preview = {
  account: string; prepay: boolean; to: string | null; subject: string; html: string; overdue: number; invoices: number; attachment_from: string;
  template_min_days: number | null;
};
type Reminder = { id: number; to_address: string; overdue_amount: number; invoices: number; status: string; error: string | null; sent_at: string; sent_by_name: string };

/**
 * Xem trước + gửi thư nhắc cho một đối tượng; kèm các lần nhắc trước. account: 131 = nhắc nợ khách hàng; 136 / 138 = nhắc khoản phải thu nội bộ / khác;
 * 331 = nhắc nhà cung cấp giao hàng / xuất hoá đơn cho khoản đã trả trước quá hạn — mỗi loại một bộ mẫu thư (MailTemplateDialog).
 */
export function DebtReminderDialog({ partnerId, partnerName, date, account = '131', onClose }: {
  partnerId: number; partnerName: string; date: string; account?: string; onClose: () => void;
}) {
  const prepay = account.startsWith('331');
  const [pv, setPv] = useState<Preview | null>(null);
  const [to, setTo] = useState('');
  const [attach, setAttach] = useState(true);
  const [log, setLog] = useState<Reminder[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const [tpl, setTpl] = useState(false);
  const [rev, setRev] = useState(0);
  const canPost = can('voucher.post');
  useEffect(() => {
    get<Preview>('/debt-reminders/preview', { partnerId, date, account }).then((p) => { setPv(p); setTo(p.to ?? ''); }, (e) => setErr(errorText(e)));
    get<Reminder[]>('/debt-reminders', { partnerId, account }).then(setLog, () => undefined);
  }, [partnerId, date, account, rev]);
  async function send() {
    setBusy(true);
    setErr('');
    try {
      await post('/debt-reminders/send', { partner_id: partnerId, to: to.trim() || null, attach, account, date });
      toast(`Đã gửi thư nhắc ${prepay ? 'giao hàng / hoá đơn' : 'nợ'} tới ${to}.`);
      onClose();
    } catch (e) {
      setErr(errorText(e));
      get<Reminder[]>('/debt-reminders', { partnerId, account }).then(setLog, () => undefined);
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={<>{prepay ? 'Thư nhắc giao hàng / hoá đơn cho khoản trả trước' : 'Thư nhắc nợ'} — {partnerName}<span className="muted small" style={{ marginLeft: 8 }}>TK {account}</span></>}
      onClose={onClose} width={860}
      footer={<>{err ? <div className="form-error grow">{err}</div>
        : <span className="grow muted small">{pv ? `${pv.invoices} khoản ${prepay ? 'trả trước ' : ''}quá hạn · ${fmtMoney(pv.overdue)}` : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !canPost || !pv || pv.invoices === 0} onClick={send}><Send size={14} /> Gửi thư</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Gửi tới</span><input className="inp" value={to} onChange={(e) => setTo(e.target.value)} placeholder={prepay ? 'email nhà cung cấp' : 'email đối tượng'} /></label>
        <label className="fld-check"><input type="checkbox" checked={attach} onChange={(e) => setAttach(e.target.checked)} /> Kèm biên bản đối chiếu (PDF)
          {pv && <button type="button" className="link-btn" style={{ marginLeft: 6 }} onClick={() => printDebtConfirmation(account, partnerId, pv.attachment_from.slice(0, 10), date)}>xem</button>}</label>
        <div className="fld span3"><span>Tiêu đề
          {pv && <span className="muted small"> · mẫu {pv.template_min_days ? `quá hạn từ ${pv.template_min_days} ngày` : 'mặc định'}</span>}
          <button type="button" className="link-btn" style={{ marginLeft: 8 }} onClick={() => setTpl(true)}>{can('sys.admin') ? 'Sửa mẫu thư' : 'Xem mẫu thư'}</button>
          {prepay && <span className="muted small"> · hạn giao hàng / hoá đơn đặt trên phiếu chi / giấy báo nợ hoặc ở chi tiết tuổi nợ phải trả</span>}</span>
          <div className="inp inp-static" style={{ justifyContent: 'flex-start' }}>{pv?.subject}</div></div>
      </div>
      {pv && <iframe title="Nội dung thư" className="mail-preview" sandbox="" srcDoc={pv.html} />}
      {tpl && <MailTemplateDialog partnerId={partnerId} kind={mailKindOf(account)} account={account} onClose={() => { setTpl(false); setRev(rev + 1); }} />}
      {log.length > 0 && (
        <table className="plain-table" style={{ marginTop: 8 }}>
          <thead><tr><th><Mail size={13} /> Lúc</th><th>Gửi tới</th><th>Người gửi</th><th className="num">Quá hạn</th><th>Kết quả</th></tr></thead>
          <tbody>{log.slice(0, 8).map((r) => (
            <tr key={r.id}><td>{fmtDateTime(r.sent_at)}</td><td>{r.to_address}</td><td>{r.sent_by_name}</td><td className="num">{fmtMoney(r.overdue_amount)}</td>
              <td className={r.status === 'sent' ? 'text-ok' : 'text-err'}>{r.status === 'sent' ? 'Đã gửi' : r.error}</td></tr>
          ))}</tbody>
        </table>
      )}
    </Dialog>
  );
}
