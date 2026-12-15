import { DebtAccountPick, useDebtAccount } from '../../components/DebtAccountPick';
import { Fragment, useEffect, useMemo, useState } from 'react';
import { Printer, RefreshCw, Wallet } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, openPdf, post } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { GroupFilter } from '../ar/ReceivableScreens';
import { openVoucher, useCashOptions } from '../cash/CashScreens';

// ================================================================ Đề xuất thanh toán theo hạn + trả tiền hàng loạt

type DueRow = {
  partner_id: number; partner_code: string; partner_name: string; group_name: string | null; bank_account_no: string | null; bank_name: string | null;
  advance: number; kind: string; voucher_id: number | null; opening_id: number | null; voucher_type: string | null; doc_no: string; invoice_no: string | null;
  doc_date: string; due_date: string; amount: number; paid: number; remaining: number; days_overdue: number;
  /** Hoá đơn mua lệch đơn mua chưa gỡ chặn: không trả được. */
  blocked_reason?: string | null;
};
type DueResult = { account: string; due_by: string; rows: DueRow[]; advances: { partner_id: number; partner_code: string; partner_name: string; advance: number }[] };
type PaidRow = {
  partner_id: number; partner_code: string; partner_name: string; bank_account_no: string | null; bank_name: string | null;
  voucher_id: number; voucher_no: string; voucher_type: string; invoices: number; total: number; description: string;
};

const key = (d: DueRow) => (d.voucher_id ? `v${d.voucher_id}` : `o${d.opening_id}`);

function addDays(iso: string, n: number) {
  const d = new Date(iso + 'T00:00:00');
  d.setDate(d.getDate() + n);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

export function PaymentProposalScreen() {
  const { cashOpts, bankOpts } = useCashOptions();
  const [dueBy, setDueBy] = useState<string | null>(addDays(isoToday(), 7));
  const [groupId, setGroupId] = useState<number | null>(null);
  const ap = useDebtAccount('331');
  const [data, setData] = useState<DueResult | null>(null);
  const [pick, setPick] = useState<Record<string, number | null>>({});
  const [loading, setLoading] = useState(false);
  const [cash, setCash] = useState<string | null>('1121');
  const [bankId, setBankId] = useState<number | null>(null);
  const [date, setDate] = useState<string | null>(isoToday());
  const [desc, setDesc] = useState('');
  const [busy, setBusy] = useState(false);
  const [paid, setPaid] = useState<{ date: string; type: string; rows: PaidRow[] } | null>(null);
  const isBank = !!cash?.startsWith('112');

  async function load() {
    if (!dueBy) return;
    setLoading(true);
    try {
      setData(await get<DueResult>('/ap/due-invoices', { dueBy, groupId, account: ap.account }));
      setPick({});
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [groupId, ap.account]);

  const rows = useMemo(() => data?.rows ?? [], [data]);
  const groups = useMemo(() => {
    const m = new Map<number, DueRow[]>();
    for (const r of rows) m.set(r.partner_id, [...(m.get(r.partner_id) ?? []), r]);
    return [...m.values()].sort((a, b) => a[0].partner_code.localeCompare(b[0].partner_code));
  }, [rows]);
  const picked = rows.filter((r) => (pick[key(r)] ?? 0) > 0);
  const total = picked.reduce((s, r) => s + (pick[key(r)] ?? 0), 0);
  const suppliers = new Set(picked.map((r) => r.partner_id)).size;
  const overdueTotal = rows.filter((r) => r.days_overdue > 0).reduce((s, r) => s + Number(r.remaining), 0);
  const setMany = (list: DueRow[], on: boolean) => {
    const next = { ...pick };
    for (const d of list) next[key(d)] = on && !d.blocked_reason ? Number(d.remaining) : null;
    setPick(next);
  };

  async function pay() {
    if (!date || !cash || picked.length === 0) return;
    const noBank = isBank ? [...new Set(picked.filter((r) => !r.bank_account_no).map((r) => r.partner_code))] : [];
    const ok = await confirmDialog(
      <>
        <p>Lập {suppliers} {isBank ? 'giấy báo nợ' : 'phiếu chi'} (đã ghi sổ) cho {picked.length} hoá đơn, tổng <b>{fmtMoney(total)}</b>?</p>
        {noBank.length > 0 && <p className="muted small">Chưa có số tài khoản ngân hàng: {noBank.join(', ')}.</p>}
      </>,
      { title: 'Trả tiền hàng loạt', okText: 'Lập và ghi sổ' },
    );
    if (!ok) return;
    setBusy(true);
    try {
      const r = await post<PaidRow[]>('/ap/pay-batch', {
        account: data?.account ?? ap.account, cash_account: cash, bank_account_id: isBank ? bankId : null, date, description: desc.trim() || null,
        items: picked.map((d) => ({ partner_id: d.partner_id, invoice_voucher_id: d.voucher_id, opening_invoice_id: d.opening_id, amount: pick[key(d)] })),
      });
      setPaid({ date, type: r[0]?.voucher_type ?? (isBank ? 'BN' : 'PC'), rows: r });
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <label className="tb-field">Đến hạn đến ngày <DateInput value={dueBy} onChange={setDueBy} /></label>
        <DebtAccountPick label="TK phải trả" of={ap} />
        <GroupFilter value={groupId} onChange={setGroupId} />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <label className="tb-field">TK tiền <span style={{ width: 110 }}><Combo value={cash} options={cashOpts} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></span></label>
        {isBank && <label className="tb-field">Ngân hàng <span style={{ width: 220 }}><Combo value={bankId ? String(bankId) : null} options={bankOpts(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></span></label>}
        <label className="tb-field">Ngày chi <DateInput value={date} onChange={setDate} /></label>
        <label className="tb-field">Diễn giải <input className="inp" style={{ width: 180 }} value={desc} onChange={(e) => setDesc(e.target.value)} placeholder="Trả tiền N hoá đơn — tên NCC" /></label>
        <button className="btn btn-primary" disabled={busy || total <= 0 || !can('voucher.post')} onClick={pay}>
          <Wallet size={14} /> Trả {suppliers > 0 ? `${suppliers} NCC · ${fmtMoney(total)}` : 'tiền'}
        </button>
      </div>
      <div className="split-fill">
        <div className="from-inv-wrap">
          <div className="muted small pad">
            {loading ? 'Đang tải…' : `${rows.length} hoá đơn của ${groups.length} nhà cung cấp đến hạn đến ${fmtDate(dueBy)} — còn nợ ${fmtMoney(rows.reduce((s, r) => s + Number(r.remaining), 0))}, trong đó quá hạn ${fmtMoney(overdueTotal)}.`}
          </div>
          {(data?.advances.length ?? 0) > 0 && (
            <div className="form-error small pad">
              Có khoản đã trả, ứng trước chưa đối trừ đích danh — đã tạm trừ vào cột Đã trả, không trả lại phần này: {data!.advances.map((a) => `${a.partner_code} ${fmtMoney(a.advance)}`).join(' · ')} (nên đối trừ ở Phải trả › Đối trừ chi tiền với hoá đơn).
            </div>
          )}
          <table className="plain-table">
            <thead><tr>
              <th style={{ width: 34 }}><input type="checkbox" aria-label="Chọn tất cả" checked={rows.length > 0 && picked.length === rows.filter((r) => !r.blocked_reason).length} onChange={(e) => setMany(rows, e.target.checked)} /></th>
              <th>Chứng từ</th><th>Số hoá đơn</th><th>Ngày</th><th>Hạn</th><th className="num">Số tiền</th><th className="num">Đã trả</th>
              <th className="num">Còn nợ</th><th className="num">Quá hạn</th><th className="num" style={{ width: 160 }}>Trả lần này</th>
            </tr></thead>
            <tbody>
              {groups.map((list) => {
                const h = list[0];
                const on = list.some((d) => !d.blocked_reason) && list.every((d) => !!d.blocked_reason || (pick[key(d)] ?? 0) > 0);
                const sub = list.reduce((s, d) => s + (pick[key(d)] ?? 0), 0);
                return (
                  <Fragment key={h.partner_id}>
                    <tr className="group-row">
                      <td><input type="checkbox" aria-label={`Chọn ${h.partner_code}`} checked={on} onChange={(e) => setMany(list, e.target.checked)} /></td>
                      <td colSpan={6}>
                        <b>{h.partner_code} — {h.partner_name}</b>
                        <span className="muted small"> · {h.bank_account_no ? `${h.bank_account_no}${h.bank_name ? ` (${h.bank_name})` : ''}` : 'chưa có số tài khoản'}{h.group_name ? ` · ${h.group_name}` : ''}</span>
                      </td>
                      <td className="num"><b>{fmtMoney(list.reduce((s, d) => s + Number(d.remaining), 0))}</b></td>
                      <td />
                      <td className="num"><b>{sub > 0 ? fmtMoney(sub) : ''}</b></td>
                    </tr>
                    {list.map((d) => {
                      const k = key(d);
                      return (
                        <tr key={k} className={d.days_overdue > 0 ? 'row-overdue' : ''}>
                          <td><input type="checkbox" aria-label={`Chọn ${d.doc_no}`} checked={(pick[k] ?? 0) > 0} disabled={!!d.blocked_reason}
                            onChange={(e) => setPick({ ...pick, [k]: e.target.checked ? Number(d.remaining) : null })} /></td>
                          <td>{d.voucher_id ? <button type="button" className="link-btn" onClick={() => openVoucher(d.voucher_type, d.voucher_id)}>{d.doc_no}</button> : d.doc_no}
                            {d.blocked_reason && <> <span className="badge badge-err" title={d.blocked_reason}>Chặn thanh toán</span></>}</td>
                          <td>{d.invoice_no}</td><td>{fmtDate(d.doc_date)}</td><td>{fmtDate(d.due_date)}</td>
                          <td className="num">{fmtMoney(d.amount)}</td><td className="num">{fmtMoney(d.paid)}</td><td className="num">{fmtMoney(d.remaining)}</td>
                          <td className="num">{d.days_overdue > 0 ? `${d.days_overdue} ngày` : d.days_overdue < 0 ? <span className="muted">còn {-d.days_overdue} ngày</span> : 'hôm nay'}</td>
                          <td><MoneyInput value={pick[k] ?? null} disabled={!!d.blocked_reason} onChange={(v) => setPick({ ...pick, [k]: v })} /></td>
                        </tr>
                      );
                    })}
                  </Fragment>
                );
              })}
              {!loading && rows.length === 0 && <tr><td colSpan={10} className="muted center pad">Không có hoá đơn mua đến hạn.</td></tr>}
            </tbody>
            <tfoot><tr><td colSpan={7}><b>Tổng</b></td><td className="num"><b>{fmtMoney(rows.reduce((s, d) => s + Number(d.remaining), 0))}</b></td><td /><td className="num"><b>{fmtMoney(total)}</b></td></tr></tfoot>
          </table>
          <div className="muted small pad">Mỗi nhà cung cấp một {isBank ? 'giấy báo nợ' : 'phiếu chi'} đã ghi sổ (Nợ {data?.account ?? ap.account} / Có TK tiền từng hoá đơn), đối trừ đích danh vào đúng hoá đơn đã chọn; lỗi ở một nhà cung cấp thì không lập phiếu nào.</div>
        </div>
      </div>
      {paid && <PaidDialog paid={paid} onClose={() => setPaid(null)} />}
    </div>
  );
}

function PaidDialog({ paid, onClose }: { paid: { date: string; type: string; rows: PaidRow[] }; onClose: () => void }) {
  const columns = useMemo<Column<PaidRow>[]>(() => [
    { key: 'voucher_no', title: 'Số chứng từ', width: 110 },
    { key: 'partner_code', title: 'Mã NCC', width: 100 },
    { key: 'partner_name', title: 'Nhà cung cấp', width: 230 },
    { key: 'bank_account_no', title: 'Số tài khoản', width: 140 },
    { key: 'bank_name', title: 'Ngân hàng', width: 150 },
    { key: 'invoices', title: 'Số HĐ', type: 'number', width: 70 },
    { key: 'total', title: 'Số tiền', type: 'money', width: 130, total: true },
    { key: 'description', title: 'Nội dung', width: 240 },
  ], []);
  const total = paid.rows.reduce((s, r) => s + Number(r.total), 0);
  async function print() {
    const q = new URLSearchParams({ type: paid.type, from: paid.date, to: paid.date, ids: paid.rows.map((r) => r.voucher_id).join(',') });
    await openPdf(`/vouchers/pdf-batch?${q}`, `${paid.type}_${paid.date}.pdf`).catch((e) => toast(errorText(e), 'error'));
  }
  return (
    <Dialog title={`Đã lập ${paid.rows.length} chứng từ — ${fmtMoney(total)}`} onClose={onClose} width={1000}
      footer={<><span className="grow muted small">Bảng kê dùng để chuyển khoản: nút Xuất trên lưới ra Excel; tệp lệnh chi cho ngân hàng điện tử: Tiền › Lệnh chi ngân hàng (pain.001).</span>
        <button className="btn" onClick={print}><Printer size={14} /> In chứng từ</button><button className="btn btn-primary" onClick={onClose}>Đóng</button></>}>
      <div style={{ height: 360 }}>
        <DataGrid rows={paid.rows} columns={columns} rowKey={(r) => r.voucher_id} onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
          storageKey="ap-paid" exportName={`Bang ke chuyen khoan ${paid.date}`} />
      </div>
    </Dialog>
  );
}
