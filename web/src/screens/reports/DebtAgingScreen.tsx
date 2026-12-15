import { useEffect, useMemo, useState } from 'react';
import { CalendarClock, FileText, Mail, Pencil, Play, Plus, Printer, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can, currentCompany } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { isTradeType, openTradeVoucher } from '../trade/tradeTypes';
import { DebtReminderDialog, printDebtConfirmation } from './DebtSettlementScreens';
import { GroupFilter } from '../ar/ReceivableScreens';

// ================================================================ Tuổi nợ

type AgingRow = {
  partner_id: number; partner_code: string; partner_name: string; group_name?: string | null; balance: number; advance: number; not_due: number; d1_30: number;
  d31_60: number; d61_90: number; d91_180: number; over_180: number; overdue: number; max_days_overdue: number; oldest_due: string | null;
};
type AgingDoc = {
  partner_id: number; partner_code: string; partner_name: string; kind: 'voucher' | 'opening-invoice' | 'opening-rest'; voucher_id: number | null;
  voucher_type: string | null; doc_no: string; invoice_no: string | null; doc_date: string; due_date: string; amount: number; paid: number;
  remaining: number; days_overdue: number; bucket: number; settled: number; auto_paid: number;
};
/** Khoản trả trước / nhận trước chưa trừ vào hoá đơn: chứng từ trả tiền (mới nhất trước) hoặc số dư đầu kỳ; hạn giao hàng / xuất hoá đơn. */
type PrepaidDoc = {
  partner_id: number; kind: 'voucher' | 'opening-rest'; voucher_id: number | null; voucher_type: string | null; doc_no: string; doc_date: string;
  due_date: string; due_set: boolean; amount: number; days_overdue: number;
};
type AgingResult = { as_of: string; account: string; rows: AgingRow[]; docs: AgingDoc[] | null; prepaid: PrepaidDoc[] | null; prepay_days: number };

/**
 * Tuổi nợ phải thu (131, 136, 138) / phải trả (331): còn nợ theo hạn thanh toán, tiền đã thu / trả trừ vào hoá đơn hạn sớm nhất trước.
 * Chuột phải: thư nhắc nợ quá hạn (phải thu) hoặc thư nhắc nhà cung cấp giao hàng / hoá đơn cho khoản trả trước quá hạn (331).
 */
export function DebtAgingScreen({ account: defAccount, title }: { account: string; title?: string }) {
  const [account, setAccount] = useState(defAccount);
  const [groupId, setGroupId] = useState<number | null>(null);
  const [date, setDate] = useState<string | null>(isoToday());
  const [data, setData] = useState<AgingResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [detail, setDetail] = useState<AgingRow | null>(null);
  const [remind, setRemind] = useState<AgingRow | null>(null);
  const payable = defAccount.startsWith('3');

  async function run() {
    if (!date || !account) return;
    setLoading(true);
    try {
      setData(await get<AgingResult>('/reports/debt-aging', { account, date, groupId: groupId ?? undefined }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const columns = useMemo<Column<AgingRow>[]>(() => [
    { key: 'partner_code', title: 'Mã đối tượng', width: 110, render: (r) => <span className="link">{r.partner_code}</span> },
    { key: 'partner_name', title: 'Tên đối tượng', width: 250 },
    { key: 'group_name', title: 'Nhóm', width: 120 },
    { key: 'balance', title: 'Còn nợ', type: 'money', width: 125, total: true },
    { key: 'not_due', title: 'Trong hạn', type: 'money', width: 120, total: true },
    { key: 'd1_30', title: 'Quá 1–30 ngày', type: 'money', width: 120, total: true },
    { key: 'd31_60', title: '31–60 ngày', type: 'money', width: 115, total: true },
    { key: 'd61_90', title: '61–90 ngày', type: 'money', width: 115, total: true },
    { key: 'd91_180', title: '91–180 ngày', type: 'money', width: 115, total: true },
    { key: 'over_180', title: 'Trên 180 ngày', type: 'money', width: 120, total: true },
    { key: 'advance', title: payable ? 'Trả trước' : 'Nhận trước', type: 'money', width: 115, total: true },
    { key: 'max_days_overdue', title: 'Quá hạn lâu nhất (ngày)', type: 'number', width: 110 },
  ], [payable]);

  const overdue = (data?.rows ?? []).reduce((s, r) => s + Number(r.overdue), 0);
  // Chi tiết, in biên bản, thư nhắc theo tài khoản / ngày của lần Xem gần nhất (khớp lưới), không theo ô đang gõ.
  const ranAccount = data?.account ?? account;
  const ranDate = data?.as_of?.slice(0, 10) ?? date;

  return (
    <div className="split">
      <div className="toolbar report-params">
        <label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <label className="tb-field">Tài khoản <input className="inp w-80" value={account} onChange={(e) => setAccount(e.target.value.trim())} /></label>
        <GroupFilter value={groupId} onChange={setGroupId} />
        <button className="btn btn-primary" onClick={run} disabled={loading || !date || !account}><Play size={14} /> Xem</button>
      </div>
      <div className="split-fill">
        <div className="report-head">
          <h2>{title ?? `TUỔI NỢ ${payable ? 'PHẢI TRẢ' : 'PHẢI THU'}`}</h2>
          <div className="muted">
            Tài khoản {data?.account ?? account} · Đến ngày {fmtDate(data?.as_of ?? date)} · Quá hạn <b>{fmtMoney(overdue)}</b> ·
            Tiền {payable ? 'đã trả' : 'đã thu'} chưa đối trừ đích danh trừ vào hoá đơn hạn sớm nhất trước · Bấm đúp để xem từng hoá đơn
          </div>
        </div>
        <DataGrid
          rows={data?.rows ?? []}
          columns={columns}
          rowKey={(r) => r.partner_id}
          totalsOnTop
          loading={loading}
          onOpen={setDetail}
          rowClass={(r) => (Number(r.overdue) > 0 ? 'row-overdue' : undefined)}
          rowMenu={(r) => [
            { label: 'Xem hoá đơn còn nợ', icon: <FileText size={14} />, onClick: () => setDetail(r) },
            { label: 'In biên bản đối chiếu (từ đầu năm)', icon: <Printer size={14} />, onClick: () => ranDate && printDebtConfirmation(ranAccount, r.partner_id, `${ranDate.slice(0, 4)}-01-01`, ranDate) },
            payable
              ? { label: 'Nhắc giao hàng / hoá đơn cho khoản trả trước…', icon: <Mail size={14} />, onClick: () => setRemind(r), disabled: Number(r.advance) <= 0 }
              : { label: 'Gửi thư nhắc nợ…', icon: <Mail size={14} />, onClick: () => setRemind(r), disabled: Number(r.overdue) <= 0 },
          ]}
          storageKey={'debt-aging.' + defAccount}
          exportName={`Tuoi no ${account} ${date ?? ''}`}
          emptyText="Không có công nợ"
        />
      </div>
      {detail && ranDate && <AgingDetail account={ranAccount} date={ranDate} row={detail} onClose={() => setDetail(null)} />}
      {remind && ranDate && <DebtReminderDialog partnerId={remind.partner_id} partnerName={`${remind.partner_code} · ${remind.partner_name}`} date={ranDate}
        account={ranAccount} onClose={() => setRemind(null)} />}
    </div>
  );
}

function AgingDetail({ account, date, row, onClose }: { account: string; date: string; row: AgingRow; onClose: () => void }) {
  const [docs, setDocs] = useState<AgingDoc[] | null>(null);
  const [res, setRes] = useState<AgingResult | null>(null);
  const [rev, setRev] = useState(0);
  const [due, setDue] = useState<PrepaidDoc | null>(null);
  const payable = account.startsWith('3');
  const customer = account.startsWith('131');
  // Đặt hạn chỉ cho chứng từ tiền (không phải mua, bán, kho) ghi Nợ 331 / Có 131 — như máy chủ nhận.
  const canSetDue = (d: PrepaidDoc) => !!d.voucher_id && !!d.voucher_type && !isTradeType(d.voucher_type) && (customer || account.startsWith('331')) && can('voucher.edit');
  useEffect(() => {
    get<AgingResult>('/reports/debt-aging', { account, date, partnerId: row.partner_id })
      .then((r) => { setRes(r); setDocs(r.docs ?? []); }, (e) => toast(errorText(e), 'error'));
  }, [account, date, row.partner_id, rev]);
  const prepaid = res?.prepaid ?? [];

  const columns = useMemo<Column<AgingDoc>[]>(() => [
    { key: 'doc_no', title: 'Chứng từ', width: 210, render: (r) => (r.voucher_id ? <span className="link">{r.doc_no}</span> : r.doc_no) },
    { key: 'invoice_no', title: 'Số hoá đơn', width: 110 },
    { key: 'doc_date', title: 'Ngày', type: 'date', width: 95 },
    { key: 'due_date', title: 'Hạn thanh toán', type: 'date', width: 105 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 120, total: true },
    { key: 'settled', title: 'Trả đích danh', type: 'money', width: 115, total: true },
    { key: 'auto_paid', title: 'Tự trừ theo hạn', type: 'money', width: 115, total: true },
    { key: 'remaining', title: 'Còn nợ', type: 'money', width: 120, total: true },
    { key: 'days_overdue', title: 'Quá hạn (ngày)', type: 'number', width: 95 },
  ], []);

  function open(r: AgingDoc) {
    if (!r.voucher_id || !r.voucher_type) return;
    try {
      if (openTradeVoucher(r.voucher_type, r.voucher_id)) return onClose();
      printVoucher(r.voucher_id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <Dialog title={<>Hoá đơn còn nợ — {row.partner_code} · {row.partner_name}</>} onClose={onClose} width={1000}>
      <div style={{ height: prepaid.length > 0 ? 300 : 420 }}>
        <DataGrid
          rows={docs ?? []}
          columns={columns}
          rowKey={(r) => `${r.kind}-${r.voucher_id ?? r.doc_no}`}
          loading={docs === null}
          onOpen={open}
          rowClass={(r) => (r.days_overdue > 0 ? 'row-overdue' : undefined)}
          storageKey="debt-aging-detail"
          exportName={`Hoa don con no ${row.partner_code} ${date}`}
          emptyText="Không còn hoá đơn nợ"
        />
      </div>
      {Number(row.advance) > 0 && prepaid.length === 0 && (
        <div className="muted small pad">Số {payable ? 'trả' : 'nhận'} trước chưa trừ vào hoá đơn: <b>{fmtMoney(row.advance)}</b></div>
      )}
      {prepaid.length > 0 && (
        <>
          <div className="small pad" style={{ paddingBottom: 0 }}>
            <b>{payable ? 'Đã trả trước chưa nhận hoá đơn' : customer ? 'Khách đã trả trước chưa giao hàng / xuất hoá đơn' : 'Đối tượng đã trả trước chưa trừ vào khoản phải thu'}: {fmtMoney(prepaid.reduce((s, d) => s + Number(d.amount), 0))}</b>
            <span className="muted"> — gán cho lần {payable ? 'trả' : 'thu'} tiền mới nhất trước; hạn giao hàng / hoá đơn mặc định ngày {payable ? 'trả' : 'thu'} + {res?.prepay_days} ngày (Tuỳ chọn đơn vị)</span>
          </div>
          <table className="plain-table">
            <thead><tr><th>Chứng từ {payable ? 'trả' : 'thu'} tiền</th><th>Ngày {payable ? 'trả' : 'thu'}</th><th>Hạn giao hàng / hoá đơn</th><th className="num">Số trả trước</th><th className="num">Quá hạn (ngày)</th><th /></tr></thead>
            <tbody>{prepaid.map((d) => (
              <tr key={`${d.kind}-${d.voucher_id ?? d.doc_no}`} className={d.days_overdue > 0 ? 'row-overdue' : undefined}>
                <td>{d.voucher_id ? <span className="link" onClick={() => printVoucher(d.voucher_id!)}>{d.doc_no}</span> : d.doc_no}</td>
                <td>{fmtDate(d.doc_date)}</td>
                <td>{d.due_set ? <b title="Hạn ghi riêng cho chứng từ này">{fmtDate(d.due_date)}</b> : fmtDate(d.due_date)}</td>
                <td className="num">{fmtMoney(d.amount)}</td>
                <td className="num">{d.days_overdue || ''}</td>
                <td>{canSetDue(d) && (
                  <button className="link-btn" onClick={() => setDue(d)}><CalendarClock size={13} /> Đặt hạn</button>
                )}</td>
              </tr>
            ))}</tbody>
          </table>
        </>
      )}
      {due && <PrepayDueDialog doc={due} payable={payable} defaultDays={res?.prepay_days ?? 30} onClose={() => setDue(null)} onDone={() => { setDue(null); setRev(rev + 1); }} />}
    </Dialog>
  );
}

/** Hạn giao hàng / xuất hoá đơn cho một khoản trả trước (NCC) / khách trả trước — đổi cách tính quá hạn, nhắc; không sửa bút toán. */
function PrepayDueDialog({ doc, payable, defaultDays, onClose, onDone }: { doc: PrepaidDoc; payable: boolean; defaultDays: number; onClose: () => void; onDone: () => void }) {
  const [due, setDue] = useState<string | null>(doc.due_date.slice(0, 10));
  const [err, setErr] = useState('');
  async function save(value: string | null) {
    try {
      await post('/ap/prepayment-due', { voucher_id: doc.voucher_id, due_date: value });
      toast(value ? `Đã đặt hạn giao hàng / hoá đơn ${fmtDate(value)}.` : 'Đã về hạn mặc định.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={<>Hạn giao hàng / hoá đơn — {doc.doc_no}</>} onClose={onClose} width={480}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={() => save(null)} disabled={!doc.due_set}>Về mặc định ({defaultDays} ngày)</button>
        <button className="btn btn-primary" disabled={!due} onClick={() => save(due)}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày {payable ? 'trả' : 'thu'} tiền</span><div className="inp inp-static">{fmtDate(doc.doc_date)}</div></label>
        <label className="fld"><span>Hạn giao hàng / hoá đơn</span><DateInput value={due} onChange={setDue} /></label>
      </div>
      <p className="muted small">{payable
        ? <>Số trả trước chưa nhận hoá đơn {fmtMoney(doc.amount)}. Quá hạn thì nhắc ở việc cần làm và thư nhắc nhà cung cấp.</>
        : <>Khách đã trả trước {fmtMoney(doc.amount)} chưa trừ vào hoá đơn bán. Quá hạn thì nhắc ở việc cần làm (không gửi thư cho khách).</>}</p>
    </Dialog>
  );
}

// ================================================================ Công nợ đầu kỳ theo hoá đơn

type InvRow = {
  id: number; account: string; partner_id: number; partner_code: string; partner_name: string; invoice_no: string; invoice_date: string;
  due_date: string | null; effective_due: string; amount: number; note: string | null;
};
type InvCheck = { account: string; partner_id: number; partner_code: string; partner_name: string; invoices: number; balance: number };

/** Hoá đơn còn nợ tại ngày bắt đầu dùng phần mềm — chi tiết số dư đầu kỳ TK công nợ để tính tuổi nợ, quá hạn. */
export function OpeningInvoiceScreen({ account }: { account: string }) {
  const [data, setData] = useState<{ rows: InvRow[]; check: InvCheck[] } | null>(null);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<InvRow | null>(null);
  const [editing, setEditing] = useState<InvRow | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const company = currentCompany();

  const load = async () => {
    setLoading(true);
    try {
      setData(await get('/opening-invoices', { account: account.slice(0, 2) }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [account]);

  async function remove(r: InvRow) {
    if (!(await confirmDialog(<>Xoá hoá đơn đầu kỳ <b>{r.invoice_no}</b> của {r.partner_code}?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/opening-invoices/${r.id}`);
      toast('Đã xoá.');
      setSel(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<InvRow>[]>(() => [
    { key: 'account', title: 'TK', width: 70, align: 'center' },
    { key: 'partner_code', title: 'Mã đối tượng', width: 110 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 240 },
    { key: 'invoice_no', title: 'Số hoá đơn', width: 120 },
    { key: 'invoice_date', title: 'Ngày hoá đơn', type: 'date', width: 100 },
    { key: 'effective_due', title: 'Hạn thanh toán', type: 'date', width: 105 },
    { key: 'amount', title: 'Số còn nợ', type: 'money', width: 135, total: true },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')}><Plus size={15} /> Thêm</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditing(sel)}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <span className="toolbar-sep" />
        <span className="muted small">
          Hoá đơn còn nợ tại ngày bắt đầu {fmtDate(company?.start_date)} — chỉ để tính tuổi nợ, không ghi sổ. Nhập nhiều dòng: Hệ thống › Nhập dữ liệu ban đầu.
        </span>
      </div>
      {data && data.check.length > 0 && (
        <div className="check-strip warn">
          <b>Tổng hoá đơn khác số dư đầu kỳ:</b>
          {data.check.map((c) => (
            <span key={`${c.account}-${c.partner_id}`}>
              {c.account} · {c.partner_code}: hoá đơn {fmtMoney(c.invoices)} / số dư {fmtMoney(c.balance)}
            </span>
          ))}
        </div>
      )}
      <div className="split-fill">
        <DataGrid
          rows={data?.rows ?? []}
          columns={columns}
          rowKey={(r) => r.id}
          selectedKey={sel?.id}
          onSelect={setSel}
          onOpen={(r) => canEdit && setEditing(r)}
          loading={loading}
          storageKey={'opening-invoices.' + account}
          exportName={`Cong no dau ky theo hoa don ${account}`}
          emptyText="Chưa nhập hoá đơn công nợ đầu kỳ"
        />
      </div>
      {editing && (
        <OpeningInvoiceForm
          account={account}
          row={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); load(); }}
        />
      )}
    </div>
  );
}

function OpeningInvoiceForm({ account, row, onClose, onSaved }: { account: string; row: InvRow | null; onClose: () => void; onSaved: () => void }) {
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const accountOpts = useMemo(
    () => accounts.filter((a) => a.track_partner && a.is_detail && a.code.startsWith(account.slice(0, 2))).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    [accounts, account],
  );
  const partnerOpts = useMemo(() => partners.map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const [v, setV] = useState({
    account: row?.account ?? account, partner_id: row?.partner_id ?? null as number | null, invoice_no: row?.invoice_no ?? '',
    invoice_date: row?.invoice_date ? String(row.invoice_date).slice(0, 10) : null as string | null,
    due_date: row?.due_date ? String(row.due_date).slice(0, 10) : null as string | null, amount: row ? Number(row.amount) : null as number | null,
    note: row?.note ?? '',
  });
  const [err, setErr] = useState('');
  async function save() {
    if (!v.partner_id || !v.invoice_date) return setErr('Chưa chọn đối tượng và ngày hoá đơn.');
    try {
      await post('/opening-invoices', { id: row?.id ?? null, ...v, amount: v.amount ?? 0, note: v.note.trim() || null });
      toast('Đã lưu.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog
      title={row ? 'Sửa hoá đơn công nợ đầu kỳ' : 'Thêm hoá đơn công nợ đầu kỳ'}
      onClose={onClose}
      width={600}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}
    >
      <div className="form-grid">
        <label className="fld"><span>Tài khoản</span><Combo value={v.account} options={accountOpts} onChange={(x) => setV({ ...v, account: x ?? account })} dropdownWidth={360} /></label>
        <label className="fld"><span>Đối tượng</span><Combo value={v.partner_id ? String(v.partner_id) : null} options={partnerOpts} onChange={(x) => setV({ ...v, partner_id: x ? Number(x) : null })} dropdownWidth={420} autoFocus={!row} /></label>
        <label className="fld"><span>Số hoá đơn</span><input className="inp" value={v.invoice_no} maxLength={40} onChange={(e) => setV({ ...v, invoice_no: e.target.value })} /></label>
        <label className="fld"><span>Ngày hoá đơn</span><DateInput value={v.invoice_date} onChange={(x) => setV({ ...v, invoice_date: x })} /></label>
        <label className="fld"><span>Hạn thanh toán</span><DateInput value={v.due_date} onChange={(x) => setV({ ...v, due_date: x })} /></label>
        <label className="fld"><span>Số còn nợ (VND)</span><MoneyInput value={v.amount} onChange={(x) => setV({ ...v, amount: x })} /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={v.note} maxLength={250} onChange={(e) => setV({ ...v, note: e.target.value })} /></label>
      </div>
      <div className="muted small">Hạn thanh toán để trống: lấy ngày hoá đơn + số ngày được nợ khai ở danh mục đối tượng.</div>
    </Dialog>
  );
}
