import { useEffect, useMemo, useState } from 'react';
import { Ban, CalendarClock, Check, FilePlus2, FileText, Pencil, Plus, Printer, RefreshCw, Send, Trash2, X } from 'lucide-react';
import { AttachmentPanel, AttachmentsDialog, FileCountCell, finishPending } from '../../components/Attachments';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { openTradeVoucher } from '../trade/tradeTypes';
import { BudgetNotice, saveWithBudgetOverride, useExpenseItems } from '../trade/BudgetNotice';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

export function openVoucher(type: string | null | undefined, id: number | null | undefined) {
  if (!id || !type) return;
  try {
    if (!openTradeVoucher(type, id)) printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

/** Ô chọn TK tiền chi tiết (111x / 112x) + TK ngân hàng khi là 112x. */
export function useCashOptions() {
  const accounts = useCatalog('accounts');
  const banks = useCatalog('bank-accounts');
  const cashOpts = useMemo<ComboOption[]>(
    () => accounts.filter((a) => a.is_active && a.is_detail && /^11[12]/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    [accounts],
  );
  const bankOpts = (gl: string | null) =>
    banks.filter((b) => b.is_active && (!gl || b.gl_account === gl)).map((b) => ({ value: String(b.id), code: b.code, label: `${b.bank_name} — ${b.account_no}` }));
  return { cashOpts, bankOpts };
}

// ================================================================ Số dư tại quỹ và ngân hàng

type BalRow = {
  account: string; account_name: string | null; bank_account_id: number | null; bank: string | null; kind: 'cash' | 'bank' | 'transit';
  currency: string; unit: string | null; opening: number; debit: number; credit: number; closing: number; closing_fc: number | null;
};

export function CashBalanceScreen() {
  const [params, setParams] = useState<Range>(presetRange('month'));
  const { data, loading, ranAt, run } = useReport(() => get<BalRow[]>('/reports/cash-balances', params));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<BalRow>[]>(() => [
    { key: 'account', title: 'TK', width: 80, render: (r) => <span className="link">{r.account}</span> },
    { key: 'account_name', title: 'Tên tài khoản', width: 220 },
    { key: 'bank', title: 'Tài khoản ngân hàng', width: 280 },
    { key: 'currency', title: 'Loại tiền', width: 90, align: 'center', value: (r) => (r.unit ? `${r.currency} (${r.unit})` : r.currency) },
    { key: 'opening', title: 'Số dư đầu kỳ', type: 'money', width: 140, total: true },
    { key: 'debit', title: 'Thu (phát sinh Nợ)', type: 'money', width: 140, total: true },
    { key: 'credit', title: 'Chi (phát sinh Có)', type: 'money', width: 140, total: true },
    { key: 'closing', title: 'Số dư cuối kỳ', type: 'money', width: 140, total: true },
    { key: 'closing_fc', title: 'Cuối kỳ nguyên tệ / khối lượng', type: 'money', decimals: 2, width: 150 },
  ], []);
  return (
    <ReportFrame screenKey="cash/balances" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>SỐ DƯ TẠI QUỸ VÀ NGÂN HÀNG</h2>
        <div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · TK 111, 112 (tách theo tài khoản ngân hàng của chứng từ), 113 · ngoại tệ, vàng tách theo loại tiền · Bấm đúp xem sổ chi tiết</div>
      </div>
      <DataGrid rows={data ?? []} columns={columns} rowKey={(r) => `${r.account}-${r.bank_account_id ?? 0}-${r.currency}`} totalsOnTop loading={loading}
        onOpen={(r) => drillTo('gl/account-ledger', { account: r.account, from: params.from, to: params.to })}
        rowClass={(r) => (Number(r.closing) < 0 ? 'row-overdue' : undefined)}
        storageKey="cash-balances" exportName={`So du quy ngan hang ${params.from}_${params.to}`} emptyText="Không có số dư tiền" />
    </ReportFrame>
  );
}

// ================================================================ Bảng cân đối phát sinh theo ngày của một tài khoản

type DayRow = { date: string; opening: number; debit: number; credit: number; closing: number; vouchers: number };

export function AccountDailyScreen() {
  const [params, setParams] = useState<Range & { account: string }>({ ...presetRange('month'), account: '1111' });
  const { data, loading, ranAt, run } = useReport(() => get<{ opening: number; closing: number; rows: DayRow[] }>('/reports/account-daily', params));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<DayRow>[]>(() => [
    { key: 'date', title: 'Ngày', type: 'date', width: 100, render: (r) => <span className="link">{fmtDate(r.date)}</span> },
    { key: 'opening', title: 'Số dư đầu ngày', type: 'money', width: 150 },
    { key: 'debit', title: 'Phát sinh Nợ', type: 'money', width: 150, total: true },
    { key: 'credit', title: 'Phát sinh Có', type: 'money', width: 150, total: true },
    { key: 'closing', title: 'Số dư cuối ngày', type: 'money', width: 150 },
    { key: 'vouchers', title: 'Số chứng từ', type: 'number', width: 100 },
  ], []);
  return (
    <ReportFrame screenKey="cash/account-daily" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<label className="tb-field">Tài khoản <input className="inp w-80" value={params.account} onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>}>
      <div className="report-head">
        <h2>BẢNG CÂN ĐỐI PHÁT SINH THEO NGÀY — TK {params.account}</h2>
        {data && <div className="muted">Số dư đầu kỳ <b>{fmtMoney(data.opening)}</b> · cuối kỳ <b>{fmtMoney(data.closing)}</b> · số dương = dư Nợ · Bấm đúp một ngày để xem sổ chi tiết</div>}
      </div>
      <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.date} totalsOnTop loading={loading}
        onOpen={(r) => drillTo('gl/account-ledger', { account: params.account, from: r.date.slice(0, 10), to: r.date.slice(0, 10) })}
        storageKey="account-daily" exportName={`CDPS theo ngay ${params.account} ${params.from}_${params.to}`} emptyText="Không có phát sinh" />
    </ReportFrame>
  );
}

// ================================================================ Sổ nhật ký thu tiền / chi tiền

type JRow = {
  posting_date: string; voucher_id: number; voucher_type: string; voucher_no: string; description: string | null; account: string;
  contra_account: string; contra_name: string | null; amount: number; partner_code: string | null; partner_name: string | null;
};
type JResult = { rows: JRow[]; by_contra: { account: string; name: string | null; amount: number; lines: number }[]; total: number };

export function CashJournalScreen({ kind }: { kind: 'receipt' | 'payment' }) {
  const receipt = kind === 'receipt';
  const [params, setParams] = useState<Range & { account: string }>({ ...presetRange('month'), account: '111' });
  const { data, loading, ranAt, run } = useReport(() => get<JResult>('/reports/cash-journal', { ...params, kind }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<JRow>[]>(() => [
    { key: 'posting_date', title: 'Ngày ghi sổ', type: 'date', width: 95 },
    { key: 'voucher_no', title: 'Chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'description', title: 'Diễn giải', width: 280 },
    { key: 'account', title: receipt ? 'Ghi Nợ TK' : 'Ghi Có TK', width: 85, align: 'center' },
    { key: 'contra_account', title: receipt ? 'Ghi Có TK' : 'Ghi Nợ TK', width: 85, align: 'center' },
    { key: 'amount', title: receipt ? 'Số tiền thu' : 'Số tiền chi', type: 'money', width: 140, total: true },
    { key: 'partner_code', title: 'Mã đối tượng', width: 100 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 200 },
  ], [receipt]);
  return (
    <ReportFrame screenKey={`cash/journal-${kind}s`} params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<label className="tb-field">TK tiền <input className="inp w-80" value={params.account} onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>}>
      <div className="report-head">
        <h2>{receipt ? 'SỔ NHẬT KÝ THU TIỀN' : 'SỔ NHẬT KÝ CHI TIỀN'}</h2>
        <div className="muted">TK {params.account} · Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · Tổng {receipt ? 'thu' : 'chi'} <b>{fmtMoney(data?.total ?? 0)}</b></div>
      </div>
      {data && data.by_contra.length > 0 && (
        <div className="check-strip ok journal-contra">
          <b>Theo TK đối ứng:</b>
          {data.by_contra.map((c) => <span key={c.account}>{c.account}{c.name ? ` ${c.name}` : ''}: <b>{fmtMoney(c.amount)}</b></span>)}
        </div>
      )}
      <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => `${r.voucher_id}-${r.contra_account}-${r.amount}-${r.description}`} totalsOnTop loading={loading}
        onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
        storageKey={`cash-journal-${kind}`} exportName={`So nhat ky ${receipt ? 'thu' : 'chi'} tien ${params.from}_${params.to}`} emptyText="Không có phát sinh" />
    </ReportFrame>
  );
}

// ================================================================ Lập phiếu thu / chi từ hoá đơn

type OpenDoc = {
  kind: string; voucher_id: number | null; opening_id: number | null; voucher_type: string | null; doc_no: string; invoice_no: string | null;
  doc_date: string; due_date: string; amount: number; paid: number; remaining: number; days_overdue: number;
  /** Hoá đơn mua lệch đơn mua chưa gỡ chặn: không trả được. */
  blocked_reason?: string | null;
};

export function CashFromInvoicesScreen({ kind }: { kind: 'receipt' | 'payment' }) {
  const receipt = kind === 'receipt';
  const partners = useCatalog('partners');
  const { cashOpts, bankOpts } = useCashOptions();
  const partnerOpts = useMemo(
    () => partners.filter((p) => p.is_active && (receipt ? p.is_customer : p.is_supplier)).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    [partners, receipt],
  );
  const [partnerId, setPartnerId] = useState<number | null>(null);
  const [cash, setCash] = useState<string | null>('1111');
  const [bankId, setBankId] = useState<number | null>(null);
  const [date, setDate] = useState<string | null>(isoToday());
  const [desc, setDesc] = useState('');
  const [docs, setDocs] = useState<OpenDoc[]>([]);
  const [undetailed, setUndetailed] = useState(0);
  const [pick, setPick] = useState<Record<string, number | null>>({});
  const [busy, setBusy] = useState(false);
  const key = (d: OpenDoc) => (d.voucher_id ? `v${d.voucher_id}` : `o${d.opening_id}`);
  const isBank = !!cash?.startsWith('112');

  async function load(pid = partnerId) {
    if (!pid) return;
    try {
      const r = await get<{ rows: OpenDoc[]; undetailed: number }>('/cash/open-invoices', { kind, partnerId: pid });
      setDocs(r.rows);
      setUndetailed(r.undetailed);
      setPick({});
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const total = Object.values(pick).reduce<number>((s, v) => s + (v ?? 0), 0);
  async function create() {
    if (!partnerId || !date || !cash) return;
    const items = docs.filter((d) => (pick[key(d)] ?? 0) > 0).map((d) => ({ invoice_voucher_id: d.voucher_id, opening_invoice_id: d.opening_id, amount: pick[key(d)] }));
    if (!items.length) return toast('Chưa chọn hoá đơn nào.', 'error');
    setBusy(true);
    try {
      const r = await post<{ id: number; voucher_no: string; voucher_type: string }>('/cash/from-invoices', {
        kind, partner_id: partnerId, cash_account: cash, bank_account_id: isBank ? bankId : null, date, description: desc.trim() || null, items,
      });
      toast(`Đã lập ${r.voucher_no} — ${fmtMoney(total)}, đã đối trừ vào ${items.length} hoá đơn.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const allOn = docs.some((d) => !d.blocked_reason) && docs.every((d) => !!d.blocked_reason || (pick[key(d)] ?? 0) > 0);
  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <label className="tb-field">{receipt ? 'Khách hàng' : 'Nhà cung cấp'}
          <span style={{ width: 260 }}><Combo value={partnerId ? String(partnerId) : null} options={partnerOpts} dropdownWidth={420}
            onChange={(v) => { const id = v ? Number(v) : null; setPartnerId(id); setDocs([]); if (id) load(id); }} /></span>
        </label>
        <label className="tb-field">TK tiền <span style={{ width: 110 }}><Combo value={cash} options={cashOpts} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></span></label>
        {isBank && <label className="tb-field">Ngân hàng <span style={{ width: 220 }}><Combo value={bankId ? String(bankId) : null} options={bankOpts(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></span></label>}
        <label className="tb-field">Ngày <DateInput value={date} onChange={setDate} /></label>
        <label className="tb-field">Diễn giải <input className="inp" style={{ width: 200 }} value={desc} onChange={(e) => setDesc(e.target.value)} placeholder={receipt ? 'Thu tiền hoá đơn' : 'Trả tiền hoá đơn'} /></label>
        <button className="btn btn-primary" disabled={busy || !partnerId || total <= 0 || !can('voucher.post')} onClick={create}>
          <FilePlus2 size={14} /> {receipt ? (isBank ? 'Lập giấy báo có' : 'Lập phiếu thu') : (isBank ? 'Lập giấy báo nợ' : 'Lập phiếu chi')} {total > 0 ? fmtMoney(total) : ''}
        </button>
      </div>
      <div className="split-fill">
        {!partnerId && <div className="muted pad">Chọn {receipt ? 'khách hàng' : 'nhà cung cấp'} để xem hoá đơn còn nợ.</div>}
        {partnerId && (
          <div className="from-inv-wrap">
            <table className="plain-table">
              <thead><tr>
                <th style={{ width: 34 }}><input type="checkbox" checked={allOn} onChange={(e) => setPick(e.target.checked ? Object.fromEntries(docs.filter((d) => !d.blocked_reason).map((d) => [key(d), Number(d.remaining)])) : {})} /></th>
                <th>Chứng từ</th><th>Số hoá đơn</th><th>Ngày</th><th>Hạn</th><th className="num">Số tiền</th><th className="num">Đã {receipt ? 'thu' : 'trả'}</th>
                <th className="num">Còn nợ</th><th className="num">Quá hạn</th><th className="num" style={{ width: 160 }}>{receipt ? 'Thu lần này' : 'Trả lần này'}</th>
              </tr></thead>
              <tbody>
                {docs.map((d) => {
                  const k = key(d);
                  const on = (pick[k] ?? 0) > 0;
                  return (
                    <tr key={k} className={d.days_overdue > 0 ? 'row-overdue' : ''}>
                      <td><input type="checkbox" checked={on} disabled={!!d.blocked_reason} onChange={(e) => setPick({ ...pick, [k]: e.target.checked ? Number(d.remaining) : null })} /></td>
                      <td>{d.voucher_id ? <button type="button" className="link-btn" onClick={() => openVoucher(d.voucher_type, d.voucher_id)}>{d.doc_no}</button> : d.doc_no}
                        {d.blocked_reason && <> <span className="badge badge-err" title={d.blocked_reason}>Chặn thanh toán</span></>}</td>
                      <td>{d.invoice_no}</td><td>{fmtDate(d.doc_date)}</td><td>{fmtDate(d.due_date)}</td>
                      <td className="num">{fmtMoney(d.amount)}</td><td className="num">{fmtMoney(d.paid)}</td><td className="num"><b>{fmtMoney(d.remaining)}</b></td>
                      <td className="num">{d.days_overdue > 0 ? `${d.days_overdue} ngày` : ''}</td>
                      <td><MoneyInput value={pick[k] ?? null} disabled={!!d.blocked_reason} onChange={(v) => setPick({ ...pick, [k]: v })} /></td>
                    </tr>
                  );
                })}
                {docs.length === 0 && <tr><td colSpan={10} className="muted center pad">Không còn hoá đơn nợ.</td></tr>}
              </tbody>
              <tfoot><tr><td colSpan={7}><b>Tổng</b></td><td className="num"><b>{fmtMoney(docs.reduce((s, d) => s + Number(d.remaining), 0))}</b></td><td /><td className="num"><b>{fmtMoney(total)}</b></td></tr></tfoot>
            </table>
            {undetailed > 0 && <div className="muted small pad">Còn {fmtMoney(undetailed)} số dư đầu kỳ chưa chi tiết theo hoá đơn — thu / trả phần này bằng phiếu thường.</div>}
            <div className="muted small pad">Lập phiếu đã ghi sổ: {receipt ? 'Nợ TK tiền / Có 131' : 'Nợ 331 / Có TK tiền'} từng hoá đơn, đồng thời đối trừ đích danh tiền vào đúng các hoá đơn đã chọn.</div>
          </div>
        )}
      </div>
    </div>
  );
}

// ================================================================ In nhiều chứng từ

export function CashPrintBatchScreen({ defaultType = 'PT' }: { defaultType?: string }) {
  const [p, setP] = useState({ type: defaultType, ...presetRange('month'), posted: true, bilingual: false, copies: 1 });
  const [busy, setBusy] = useState(false);
  async function print() {
    if (!p.from || !p.to) return;
    setBusy(true);
    const q = new URLSearchParams({ type: p.type, from: p.from, to: p.to, ...(p.posted ? { status: 'posted' } : {}),
      ...(p.bilingual ? { bilingual: 'true' } : {}), ...(p.copies > 1 ? { copies: String(p.copies) } : {}) });
    await openPdf(`/vouchers/pdf-batch?${q}`, `${p.type}_${p.from}_${p.to}.pdf`).catch((e) => toast(errorText(e), 'error'));
    setBusy(false);
  }
  return (
    <div className="split">
      <div className="pad">
        <div className="form-grid print-batch">
          <label className="fld"><span>Loại chứng từ</span>
            <select className="inp" value={p.type} onChange={(e) => setP({ ...p, type: e.target.value })}>
              <option value="PT">Phiếu thu tiền mặt</option><option value="PC">Phiếu chi tiền mặt</option>
              <option value="BC">Giấy báo có</option><option value="BN">Giấy báo nợ</option><option value="PK">Phiếu kế toán</option>
            </select>
          </label>
          <label className="fld"><span>Từ ngày</span><DateInput value={p.from} onChange={(v) => setP({ ...p, from: v })} /></label>
          <label className="fld"><span>Đến ngày</span><DateInput value={p.to} onChange={(v) => setP({ ...p, to: v })} /></label>
          <label className="fld-check"><input type="checkbox" checked={p.posted} onChange={(e) => setP({ ...p, posted: e.target.checked })} /> Chỉ chứng từ đã ghi sổ</label>
          <label className="fld-check"><input type="checkbox" checked={p.bilingual} onChange={(e) => setP({ ...p, bilingual: e.target.checked })} /> Mẫu song ngữ (Việt – Anh)</label>
          <label className="fld-check"><input type="checkbox" checked={p.copies === 2} onChange={(e) => setP({ ...p, copies: e.target.checked ? 2 : 1 })} /> In 2 liên</label>
        </div>
        <button className="btn btn-primary" disabled={busy || !p.from || !p.to} onClick={print}><Printer size={15} /> In thành một tệp PDF</button>
        <p className="muted small">Mỗi chứng từ một trang theo mẫu in của loại đó (phiếu thu / chi khổ A5), tối đa 500 chứng từ một lần.</p>
      </div>
    </div>
  );
}

// ================================================================ Đề nghị thu / chi

type Req = {
  id: number; kind: 'receipt' | 'payment'; request_no: string; request_date: string; due_date: string | null; partner_id: number | null;
  partner_code: string | null; partner_name: string | null; requester: string | null; account: string; amount: number; reason: string;
  status: 'draft' | 'submitted' | 'approved' | 'rejected' | 'done' | 'cancelled'; decided_at: string | null; decided_by_name: string | null;
  decision_note: string | null; voucher_id: number | null; voucher_no: string | null; voucher_type: string | null; created_by_name: string | null;
  file_count: number;
  /** Bộ phận (mã thống kê) / dự án (vụ việc) của đề nghị — phạm vi dữ liệu (164), mang sang phiếu thu / chi. */
  stat_code_id: number | null; stat_code_code: string | null; job_id: number | null; job_code: string | null;
  /** Khoản mục phí (165) — so ngân sách theo khoản mục, mang sang phiếu chi. */
  expense_item_id: number | null; expense_item_code: string | null;
  /** Duyệt nhiều cấp: lần duyệt đang chờ, cấp hiện tại / số cấp, tên cấp, người / vai trò duyệt, tôi duyệt được cấp này không. */
  approval_id: number | null; approval_level: number | null; approval_levels: number | null; approval_step: string | null;
  approval_approver: string | null; approval_can_act: boolean | null;
};
const REQ_STATUS: Record<Req['status'], string> = {
  draft: 'Nháp', submitted: 'Chờ duyệt', approved: 'Đã duyệt', rejected: 'Từ chối', done: 'Đã lập phiếu', cancelled: 'Đã huỷ',
};

export function CashRequestScreen() {
  const [rows, setRows] = useState<Req[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Req | null>(null);
  const [status, setStatus] = useState('');
  const [edit, setEdit] = useState<Req | { kind: 'receipt' | 'payment' } | null>(null);
  const [mk, setMk] = useState<Req | null>(null);
  const [filesOf, setFilesOf] = useState<Req | null>(null);
  const canEdit = can('voucher.edit');
  const canApprove = can('cash.approve');
  const load = async () => {
    setLoading(true);
    try {
      const r = await get<Req[]>('/cash-requests', { status: status || undefined });
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [status]);

  async function act(r: Req, action: 'submit' | 'approve' | 'reject' | 'cancel') {
    let note: string | null = null;
    if (action === 'reject') {
      note = window.prompt('Lý do từ chối:');
      if (!note?.trim()) return;
    }
    if (action === 'cancel' && !(await confirmDialog(<>Huỷ đề nghị <b>{r.request_no}</b>?</>, { danger: true, okText: 'Huỷ đề nghị' }))) return;
    try {
      // Gửi duyệt đề nghị chi phát sinh cam kết ngân sách (165): bị chặn vì vượt → người có quyền ghi lý do để vẫn gửi.
      if (action === 'submit') await saveWithBudgetOverride((budget_override_reason) => post(`/cash-requests/${r.id}/submit`, { budget_override_reason }));
      else await post(`/cash-requests/${r.id}/${action}`, action === 'approve' || action === 'reject' ? { note } : {});
      toast({ submit: 'Đã gửi duyệt.', approve: 'Đã duyệt.', reject: 'Đã từ chối.', cancel: 'Đã huỷ.' }[action]);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: Req) {
    if (!(await confirmDialog(<>Xoá đề nghị <b>{r.request_no}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/cash-requests/${r.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Req>[]>(() => [
    { key: 'request_no', title: 'Số đề nghị', width: 120 },
    { key: 'kind', title: 'Loại', width: 80, value: (r) => (r.kind === 'receipt' ? 'Thu' : 'Chi') },
    { key: 'request_date', title: 'Ngày', type: 'date', width: 95 },
    { key: 'due_date', title: 'Cần thanh toán', type: 'date', width: 105 },
    { key: 'partner_name', title: 'Đối tượng', width: 200 },
    { key: 'requester', title: 'Người đề nghị', width: 140 },
    { key: 'reason', title: 'Lý do', width: 260 },
    { key: 'account', title: 'TK đối ứng', width: 85, align: 'center' },
    { key: 'stat_code_code', title: 'Bộ phận (mã TK)', width: 110 },
    { key: 'job_code', title: 'Dự án', width: 100 },
    { key: 'expense_item_code', title: 'Khoản mục phí', width: 110 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 130, total: true },
    {
      key: 'file_count', title: 'Tệp', width: 56, align: 'center', type: 'number', decimals: 0,
      render: (r) => <FileCountCell count={Number(r.file_count ?? 0)} onOpen={() => setFilesOf(r)} />,
    },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => REQ_STATUS[r.status] + (r.status === 'done' && !r.voucher_id ? ' (phiếu đã xoá)' : '') },
    { key: 'voucher_no', title: 'Phiếu', width: 110, render: (r) => (r.voucher_no ? <span className="link">{r.voucher_no}</span> : '') },
    {
      key: 'approval_step', title: 'Đang chờ duyệt', width: 190,
      value: (r) => (r.approval_id ? `Cấp ${r.approval_level}/${r.approval_levels} · ${r.approval_step} (${r.approval_approver})` : ''),
    },
    { key: 'decided_by_name', title: 'Người duyệt', width: 130 },
    { key: 'decision_note', title: 'Ý kiến duyệt', width: 200 },
  ], []);
  const s = sel?.status;
  /** Đề nghị theo quy trình duyệt nhiều cấp: chỉ người duyệt cấp hiện tại; không theo quy trình: quyền duyệt đề nghị thu chi như cũ. */
  const mayDecide = (r: Req) => (r.approval_id ? !!r.approval_can_act : canApprove);
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEdit({ kind: 'payment' })}><Plus size={14} /> Đề nghị chi</button>
        <button className="btn" disabled={!canEdit} onClick={() => setEdit({ kind: 'receipt' })}><Plus size={14} /> Đề nghị thu</button>
        <button className="btn" disabled={!sel || !canEdit || (s !== 'draft' && s !== 'rejected')} onClick={() => sel && setEdit(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit || (s !== 'draft' && s !== 'rejected')} onClick={() => sel && act(sel, 'submit')}><Send size={14} /> Gửi duyệt</button>
        <button className="btn" disabled={!sel || s !== 'submitted' || !mayDecide(sel)} onClick={() => sel && act(sel, 'approve')}><Check size={14} /> Duyệt</button>
        <button className="btn" disabled={!sel || !((s === 'submitted' && mayDecide(sel)) || (s === 'approved' && canApprove))} onClick={() => sel && act(sel, 'reject')}><X size={14} /> Từ chối</button>
        <button className="btn" disabled={!sel || !can('voucher.post') || !(s === 'approved' || (s === 'done' && !sel.voucher_id))} onClick={() => sel && setMk(sel)}><FilePlus2 size={14} /> Lập phiếu</button>
        <button className="btn" disabled={!sel || !canEdit || s === 'done' || s === 'cancelled'} onClick={() => sel && act(sel, 'cancel')}><Ban size={14} /> Huỷ</button>
        <button className="btn" disabled={!sel || !canEdit || (s !== 'draft' && s !== 'cancelled')} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Xoá</button>
        <select aria-label="Trạng thái" className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">Mọi trạng thái</option>
          {(Object.keys(REQ_STATUS) as Req['status'][]).map((k) => <option key={k} value={k}>{REQ_STATUS[k]}</option>)}
        </select>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={load}><RefreshCw size={14} /></button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={setSel}
          onOpen={(r) => (r.voucher_id ? openVoucher(r.voucher_type, r.voucher_id) : (r.status === 'draft' || r.status === 'rejected') && canEdit && setEdit(r))}
          rowClass={(r) => (r.status === 'submitted' ? 'row-pending' : undefined)}
          storageKey="cash-requests" exportName="De nghi thu chi" emptyText="Chưa có đề nghị thu / chi" />
      </div>
      {edit && <RequestForm init={edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
      {mk && <MakeVoucherDialog req={mk} onClose={() => setMk(null)} onDone={() => { setMk(null); load(); }} />}
      {filesOf && (
        <AttachmentsDialog voucherId={filesOf.id} owner="cash_request" title={`đề nghị ${filesOf.kind === 'payment' ? 'chi' : 'thu'} ${filesOf.request_no}`}
          onClose={() => setFilesOf(null)} onChanged={load} />
      )}
    </div>
  );
}

function RequestForm({ init, onClose, onSaved }: { init: Req | { kind: 'receipt' | 'payment' }; onClose: () => void; onSaved: () => void }) {
  const r = 'id' in init ? init : null;
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const jobs = useCatalog('jobs');
  const [statCodes, setStatCodes] = useState<{ id: number; code: string; name: string; is_active: boolean }[]>([]);
  useEffect(() => {
    get<typeof statCodes>('/stat-codes').then(setStatCodes, () => setStatCodes([]));
  }, []);
  const statOpts = useMemo<ComboOption[]>(() => statCodes.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name })), [statCodes]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const expenseItems = useExpenseItems();
  const expenseOpts = useMemo<ComboOption[]>(() => expenseItems.filter((e) => e.is_active).map((e) => ({ value: String(e.id), code: e.code, label: e.name })), [expenseItems]);
  const accountOpts = useMemo(() => accounts.filter((a) => a.is_active && a.is_detail && !a.code.startsWith('11')).map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const partnerOpts = useMemo(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const [f, setF] = useState({
    kind: init.kind, request_date: r?.request_date?.slice(0, 10) ?? isoToday(), due_date: r?.due_date?.slice(0, 10) ?? null as string | null,
    partner_id: r?.partner_id ?? null as number | null, requester: r?.requester ?? '', account: r?.account ?? (init.kind === 'payment' ? '331' : '131'),
    amount: r ? Number(r.amount) : null as number | null, reason: r?.reason ?? '',
    stat_code_id: r?.stat_code_id ?? null as number | null, job_id: r?.job_id ?? null as number | null,
    expense_item_id: r?.expense_item_id ?? null as number | null,
  });
  const [err, setErr] = useState('');
  const [pending, setPending] = useState<File[]>([]);
  async function save() {
    try {
      // Quy trình tự gửi duyệt khi lưu: cam kết ngân sách phát sinh ngay (165) — vượt mà bị chặn thì người có quyền ghi lý do.
      const res = await saveWithBudgetOverride((budget_override_reason) => post<{ id: number; submitted?: boolean; approved?: boolean }>('/cash-requests',
        { id: r?.id ?? null, ...f, amount: f.amount ?? 0, requester: f.requester || null, budget_override_reason }));
      await finishPending(res.id, pending, 'cash_request');
      toast(res.approved ? 'Đã lưu đề nghị — tự duyệt (người lập là người duyệt).' : res.submitted ? 'Đã lưu đề nghị và gửi duyệt.' : 'Đã lưu đề nghị.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`${r ? 'Sửa' : 'Thêm'} đề nghị ${f.kind === 'payment' ? 'chi' : 'thu'} tiền${r ? ` ${r.request_no}` : ''}`} onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu nháp</button></>}>
      {f.kind === 'payment' && (
        <BudgetNotice note="Tính khi gửi duyệt." body={f.request_date && f.account && f.amount ? {
          kind: 'CR', id: r?.id ?? null, date: f.request_date, account: f.account, amount: f.amount, job_id: f.job_id, stat_code_id: f.stat_code_id,
          expense_item_id: f.expense_item_id,
        } : null} />
      )}
      <div className="form-grid">
        <label className="fld"><span>Ngày đề nghị</span><DateInput value={f.request_date} onChange={(v) => setF({ ...f, request_date: v ?? isoToday() })} /></label>
        <label className="fld"><span>Cần {f.kind === 'payment' ? 'chi' : 'thu'} trước ngày</span><DateInput value={f.due_date} onChange={(v) => setF({ ...f, due_date: v })} /></label>
        <label className="fld"><span>Người đề nghị</span><input className="inp" value={f.requester} onChange={(e) => setF({ ...f, requester: e.target.value })} /></label>
        <label className="fld span2"><span>Đối tượng</span><Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} allowClear dropdownWidth={420} onChange={(v) => setF({ ...f, partner_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>TK đối ứng</span><Combo value={f.account} options={accountOpts} showValue dropdownWidth={380} onChange={(v) => setF({ ...f, account: v ?? '' })} /></label>
        <label className="fld"><span>Số tiền (VND)</span><MoneyInput value={f.amount} onChange={(v) => setF({ ...f, amount: v })} /></label>
        <label className="fld span2"><span>Lý do</span><input className="inp" value={f.reason} maxLength={500} onChange={(e) => setF({ ...f, reason: e.target.value })} /></label>
        <label className="fld"><span>Bộ phận (mã thống kê)</span><Combo value={f.stat_code_id ? String(f.stat_code_id) : null} options={statOpts} allowClear showValue dropdownWidth={360} onChange={(v) => setF({ ...f, stat_code_id: v ? Number(v) : null })} /></label>
        <label className="fld span2"><span>Dự án (vụ việc)</span><Combo value={f.job_id ? String(f.job_id) : null} options={jobOpts} allowClear showValue dropdownWidth={420} onChange={(v) => setF({ ...f, job_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Khoản mục phí</span><Combo value={f.expense_item_id ? String(f.expense_item_id) : null} options={expenseOpts} allowClear showValue dropdownWidth={360} onChange={(v) => setF({ ...f, expense_item_id: v ? Number(v) : null })} /></label>
      </div>
      <AttachmentPanel voucherId={r ? r.id : null} owner="cash_request" pending={pending} onPending={setPending} />
      <p className="muted small">Kèm hoá đơn, báo giá, bảng kê để người duyệt xem; đã gửi duyệt thì không thêm / xoá tệp được nữa. Sau khi lưu, bấm "Gửi duyệt". Người có quyền duyệt đề nghị thu / chi duyệt hoặc từ chối; đề nghị đã duyệt thì lập phiếu {f.kind === 'payment' ? 'chi / giấy báo nợ' : 'thu / giấy báo có'} một bấm.</p>
    </Dialog>
  );
}

function MakeVoucherDialog({ req, onClose, onDone }: { req: Req; onClose: () => void; onDone: () => void }) {
  const { cashOpts, bankOpts } = useCashOptions();
  const [cash, setCash] = useState<string | null>('1111');
  const [bankId, setBankId] = useState<number | null>(null);
  const [date, setDate] = useState<string | null>(isoToday());
  const [err, setErr] = useState('');
  const isBank = !!cash?.startsWith('112');
  async function go() {
    try {
      const r = await post<{ voucher_no: string }>(`/cash-requests/${req.id}/voucher`, { cash_account: cash, bank_account_id: isBank ? bankId : null, date });
      toast(`Đã lập ${r.voucher_no}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`Lập phiếu từ đề nghị ${req.request_no} — ${fmtMoney(req.amount)}`} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>TK tiền</span><Combo value={cash} options={cashOpts} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></label>
        {isBank && <label className="fld span2"><span>Tài khoản ngân hàng</span><Combo value={bankId ? String(bankId) : null} options={bankOpts(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></label>}
        <label className="fld"><span>Ngày chứng từ</span><DateInput value={date} onChange={setDate} /></label>
      </div>
      <p className="muted small">{req.kind === 'payment' ? `Nợ ${req.account} / Có TK tiền` : `Nợ TK tiền / Có ${req.account}`} — {req.reason}{req.decided_by_name ? ` · duyệt bởi ${req.decided_by_name} ${fmtDateTime(req.decided_at)}` : ''}</p>
    </Dialog>
  );
}

// ================================================================ Báo cáo tiền vay

type LoanRow = {
  loan_id: number | null; code: string; contract_no: string | null; lender_code: string | null; lender_name: string | null; account: string;
  amount: number; interest_rate: number; start_date: string | null; end_date: string | null; opening: number; drawn: number; repaid: number;
  closing: number; interest: number; monthly_interest: number; days_to_maturity: number | null;
  status: 'active' | 'due_soon' | 'overdue' | 'settled' | 'unassigned';
  /**
   * Khế ước ngoại tệ: số theo nguyên tệ (_fc); VND đầu kỳ = giá trị ghi sổ của khế ước, revalued = đánh giá lại tỷ giá cuối kỳ đã ghi trong khoảng,
   * book_closing = giá trị ghi sổ cuối kỳ, closing = quy đổi tỷ giá ngày "đến", fx_diff = chênh lệch chưa đánh giá (closing − book_closing).
   */
  currency: string; closing_fc: number | null; drawn_fc: number | null; repaid_fc: number | null; rate: number | null; fx_diff: number;
  revalued: number; book_closing: number;
};
const LOAN_STATUS: Record<LoanRow['status'], string> = {
  active: 'Đang vay', due_soon: 'Sắp đáo hạn (≤ 30 ngày)', overdue: 'Quá hạn', settled: 'Đã trả hết', unassigned: 'Chưa ghi khế ước',
};

export function LoanReportScreen() {
  const [params, setParams] = useState<Range>(presetRange('year'));
  const { data, loading, ranAt, run } = useReport(() => get<LoanRow[]>('/reports/loans', params));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<LoanRow>[]>(() => [
    { key: 'code', title: 'Khế ước', width: 120 },
    { key: 'contract_no', title: 'Số hợp đồng', width: 120 },
    { key: 'lender_name', title: 'Bên cho vay', width: 200 },
    { key: 'account', title: 'TK', width: 70, align: 'center' },
    { key: 'amount', title: 'Số tiền vay (HĐ)', type: 'money', width: 135 },
    { key: 'interest_rate', title: 'Lãi suất %/năm', type: 'number', decimals: 2, width: 95 },
    { key: 'currency', title: 'Loại tiền', width: 70, align: 'center' },
    { key: 'opening', title: 'Dư nợ đầu kỳ', type: 'money', width: 135, total: true },
    { key: 'drawn', title: 'Vay thêm', type: 'money', width: 125, total: true },
    { key: 'repaid', title: 'Trả gốc', type: 'money', width: 125, total: true },
    { key: 'revalued', title: 'Đánh giá lại tỷ giá', type: 'money', width: 130, total: true },
    { key: 'book_closing', title: 'Dư nợ cuối kỳ ghi sổ', type: 'money', width: 145, total: true },
    { key: 'closing', title: 'Dư nợ cuối kỳ (VND)', type: 'money', width: 145, total: true },
    { key: 'closing_fc', title: 'Dư nợ cuối kỳ (nguyên tệ)', type: 'money', decimals: 2, width: 160, value: (r) => r.closing_fc ?? null },
    { key: 'fx_diff', title: 'Chênh lệch chưa đánh giá', type: 'money', width: 135, total: true },
    { key: 'interest', title: 'Lãi đã ghi chi phí', type: 'money', width: 130, total: true },
    { key: 'monthly_interest', title: 'Lãi ước tính / tháng', type: 'money', width: 130, total: true },
    { key: 'end_date', title: 'Đáo hạn', type: 'date', width: 95 },
    { key: 'days_to_maturity', title: 'Còn (ngày)', type: 'number', width: 85 },
    { key: 'status', title: 'Tình trạng', width: 160, value: (r) => LOAN_STATUS[r.status] },
  ], []);
  return (
    <ReportFrame screenKey="cash/loans" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>BÁO CÁO TIỀN VAY</h2>
        <div className="muted">
          Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · Theo khế ước ghi ở dòng hạch toán TK 341 / 635 · Khế ước ngoại tệ: dư nợ cuối kỳ quy đổi tỷ giá
          ngày đến, chênh lệch chưa đánh giá = phần chưa ghi ở bước Đánh giá tỷ giá cuối kỳ · Bấm đúp xem chứng từ của khế ước
        </div>
      </div>
      <DataGrid rows={data ?? []} columns={columns} rowKey={(r) => r.loan_id ?? 0} totalsOnTop loading={loading}
        onOpen={(r) => drillTo('gl/register', { account: r.account, loan_id: r.loan_id ?? 0, loan_label: r.code || 'chưa ghi khế ước', from: params.from, to: params.to })}
        rowMenu={(r) => [
          { label: 'Chứng từ của khế ước', icon: <FileText size={14} />, onClick: () => drillTo('gl/register', { account: r.account, loan_id: r.loan_id ?? 0, loan_label: r.code || 'chưa ghi khế ước', from: params.from, to: params.to }) },
          { label: 'Lịch trả nợ, trả nợ vay', icon: <CalendarClock size={14} />, onClick: () => drillTo('cash/loan-schedule', { loan_id: r.loan_id }), disabled: !r.loan_id },
          { label: 'Sổ chi tiết TK vay', icon: <FileText size={14} />, onClick: () => drillTo('gl/account-ledger', { account: r.account, from: params.from, to: params.to }) },
        ]}
        rowClass={(r) => (r.status === 'overdue' || r.status === 'unassigned' ? 'row-overdue' : undefined)}
        storageKey="loan-report" exportName={`Bao cao tien vay ${params.from}_${params.to}`} emptyText="Chưa có khế ước vay" />
    </ReportFrame>
  );
}


// ================================================================ Bảng kê số dư tiền theo ngày

type DailyCol = { key: string; account: string; label: string };
type DailyRow = { date: string; receipts: number; payments: number; moved: boolean; balances: Record<string, number>; total: number };
type DailyData = { columns: DailyCol[]; opening: Record<string, number>; opening_total: number; rows: DailyRow[] };
type DailyGridRow = { key: string; date: string | null; receipts: number | null; payments: number | null; total: number; [col: string]: unknown };

/** Số dư cuối từng ngày của mọi quỹ / tài khoản ngân hàng (VND) trong khoảng ngày; dòng đầu là số dư đầu kỳ. Bấm đúp một ngày: mọi chứng từ tiền ngày đó. */
export function CashDailyScreen() {
  const [params, setParams] = useState<Range & { movedOnly: boolean }>({ ...presetRange('month'), movedOnly: true });
  const { data, loading, ranAt, run } = useReport(() => get<DailyData>('/reports/cash-daily', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const rows = useMemo<DailyGridRow[]>(() => {
    if (!data) return [];
    const head: DailyGridRow = { key: 'open', date: null, receipts: null, payments: null, total: Number(data.opening_total),
      ...Object.fromEntries(data.columns.map((c) => [`c_${c.key}`, Number(data.opening[c.key] ?? 0)])) };
    return [head, ...data.rows.filter((r) => !params.movedOnly || r.moved).map((r) => ({
      key: r.date, date: r.date, receipts: Number(r.receipts), payments: Number(r.payments), total: Number(r.total),
      ...Object.fromEntries(data.columns.map((c) => [`c_${c.key}`, Number(r.balances[c.key] ?? 0)])),
    }))];
  }, [data, params.movedOnly]);
  const columns = useMemo<Column<DailyGridRow>[]>(() => [
    { key: 'date', title: 'Ngày', width: 100, value: (r) => (r.date ? fmtDate(r.date) : 'Đầu kỳ') },
    { key: 'receipts', title: 'Thu trong ngày', type: 'money', width: 130 },
    { key: 'payments', title: 'Chi trong ngày', type: 'money', width: 130 },
    ...(data?.columns ?? []).map((c) => ({ key: `c_${c.key}`, title: `${c.account} · ${c.label}`, type: 'money' as const, width: 170 })),
    { key: 'total', title: 'Tổng số dư tiền', type: 'money', width: 150 },
  ], [data]);
  return (
    <ReportFrame screenKey="cash/daily-balances" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<label className="tb-field"><input type="checkbox" checked={params.movedOnly} onChange={(e) => setParams({ ...params, movedOnly: e.target.checked })} /> Chỉ ngày có phát sinh</label>}>
      <div className="report-head">
        <h2>BẢNG KÊ SỐ DƯ TIỀN THEO NGÀY</h2>
        <div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · số dư cuối ngày (VNĐ) của quỹ tiền mặt, từng tài khoản ngân hàng, tiền đang chuyển · bấm đúp xem chứng từ tiền ngày đó, chuột phải mở sổ từng tài khoản</div>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key} loading={loading}
        onOpen={(r) => r.date && drillTo('gl/register', { account: '11', from: r.date, to: r.date })}
        rowMenu={(r) => (r.date === null ? [] : [
          { label: 'Mọi chứng từ tiền trong ngày', icon: <FileText size={14} />, onClick: () => drillTo('gl/register', { account: '11', from: r.date, to: r.date }) },
          // Mỗi quỹ / TK tiền gửi một mục; nhiều TK ngân hàng chung một TK kế toán thì chung một sổ.
          ...[...new Set((data?.columns ?? []).map((c) => c.account))].map((a) => ({
            label: `Sổ TK ${a} ngày này`, icon: <FileText size={14} />,
            onClick: () => drillTo(a.startsWith('111') ? 'cash/cash-book' : a.startsWith('112') ? 'cash/bank-book' : 'gl/account-ledger', { account: a, from: r.date, to: r.date }),
          })),
        ])}
        rowClass={(r) => (Number(r.total) < 0 ? 'row-overdue' : undefined)}
        storageKey="cash-daily" exportName={`So du tien theo ngay ${params.from}_${params.to}`} emptyText="Không có số dư tiền" />
    </ReportFrame>
  );
}


// ================================================================ Tổng hợp tình hình khế ước cho vay

type LendRow = {
  id: number; code: string; contract_no: string | null; borrower: string | null; account: string; currency: string; amount: number; interest_rate: number;
  start_date: string | null; end_date: string | null; opening: number; disbursed: number; collected: number; closing: number; overdue_principal: number;
  interest_income: number; interest_received: number; interest_receivable: number; days_to_maturity: number | null;
};

/** Từng khế ước cho vay: dư nợ gốc đầu / cuối kỳ, cho vay thêm, thu hồi gốc, gốc quá hạn, lãi ghi nhận / đã thu / còn phải thu, đáo hạn. Bấm đúp: lịch thu nợ. */
export function LendingReportScreen() {
  const [params, setParams] = useState<Range>(presetRange('year'));
  const { data, loading, ranAt, run } = useReport(() => get<LendRow[]>('/reports/lendings', params));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<LendRow>[]>(() => [
    { key: 'code', title: 'Khế ước', width: 100, render: (r) => <span className="link">{r.code}</span> },
    { key: 'borrower', title: 'Bên vay', width: 200 },
    { key: 'account', title: 'TK', width: 60, align: 'center' },
    { key: 'currency', title: 'Tiền', width: 56, align: 'center' },
    { key: 'interest_rate', title: 'Lãi %/năm', type: 'number', decimals: 2, width: 80 },
    { key: 'opening', title: 'Dư nợ đầu kỳ', type: 'money', decimals: 2, width: 130, total: true },
    { key: 'disbursed', title: 'Cho vay thêm', type: 'money', decimals: 2, width: 125, total: true },
    { key: 'collected', title: 'Thu hồi gốc', type: 'money', decimals: 2, width: 125, total: true },
    { key: 'closing', title: 'Dư nợ cuối kỳ', type: 'money', decimals: 2, width: 130, total: true },
    { key: 'overdue_principal', title: 'Gốc quá hạn', type: 'money', decimals: 2, width: 120, total: true },
    { key: 'interest_income', title: 'Lãi ghi nhận (515)', type: 'money', width: 130, total: true },
    { key: 'interest_received', title: 'Lãi đã thu', type: 'money', decimals: 2, width: 120, total: true },
    { key: 'interest_receivable', title: 'Lãi dự thu còn phải thu', type: 'money', decimals: 2, width: 140, total: true },
    { key: 'end_date', title: 'Đáo hạn', type: 'date', width: 92 },
    { key: 'days_to_maturity', title: 'Còn (ngày)', type: 'number', width: 84 },
  ], []);
  return (
    <ReportFrame screenKey="cash/lendings" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>TỔNG HỢP TÌNH HÌNH KHẾ ƯỚC CHO VAY</h2>
        <div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · số theo loại tiền của khế ước (lãi ghi nhận theo VNĐ) · gốc quá hạn theo lịch thu nợ · bấm đúp xem lịch thu nợ</div>
      </div>
      <DataGrid rows={data ?? []} columns={columns} rowKey={(r) => r.id} totalsOnTop loading={loading}
        onOpen={(r) => drillTo('cash/lending-schedule', { loan_id: r.id })}
        rowClass={(r) => (Number(r.overdue_principal) > 0 ? 'row-overdue' : undefined)}
        storageKey="cash-lendings" exportName={`Khe uoc cho vay ${params.from}_${params.to}`} emptyText="Chưa có khế ước cho vay — khai ở Tiền › Danh mục › Khế ước cho vay" />
    </ReportFrame>
  );
}
