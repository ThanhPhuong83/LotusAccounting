import { Fragment, useEffect, useMemo, useState } from 'react';
import { CalendarClock, FileDown, FilePlus2, FileText, HandCoins, Mail, Paperclip, Play, Plus, Printer, ReceiptText, Send, Trash2, Undo2 } from 'lucide-react';
import { AttachmentPanel, AttachmentsDialog, FileCountCell, finishPending } from '../../components/Attachments';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, openPdf, post } from '../../lib/api';
import { loadCatalog, useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import type { VoucherDetail } from '../voucherTypes';
import { openVoucher, useCashOptions } from './CashScreens';
import { LineInvoiceInputs, invoicePayload, type LineInvoice } from '../LineInvoiceInputs';

// ================================================================ Theo dõi tạm ứng, hoàn ứng (TK 141)

type Row = {
  partner_id: number; partner_code: string; partner_name: string; email: string | null; phone: string | null; is_employee: boolean;
  balance: number; open: number; owed: number; count: number; not_due: number; overdue: number; max_days_overdue: number;
  oldest_due: string | null; next_due: string | null; last_reminded_at: string | null;
};
type Doc = {
  key: string; partner_id: number; kind: 'voucher' | 'opening-invoice' | 'opening-rest'; voucher_id: number | null; voucher_type: string | null;
  doc_no: string; doc_date: string; due_date: string; amount: number; paid: number; remaining: number; days_overdue: number;
  description: string | null; due_set: boolean;
};
type Data = { as_of: string; account: string; advance_days: number; rows: Row[]; docs: Doc[] };
type Settlement = {
  id: number; settle_date: string; partner_id: number; partner_code: string; partner_name: string; account: string; description: string | null;
  diff_kind: 'none' | 'refund' | 'payroll' | 'pay'; advance_total: number; spent: number; diff: number;
  voucher_id: number | null; voucher_no: string | null; voucher_type: string | null;
  diff_voucher_id: number | null; diff_voucher_no: string | null; diff_voucher_type: string | null; created_by_name: string | null;
  /** Chứng từ giữ tệp đính kèm của giấy thanh toán: phiếu kế toán chi phí, không có thì chứng từ chênh lệch. */
  attach_voucher_id: number | null; file_count: number;
};
type DiffAction = 'keep' | 'refund' | 'payroll' | 'pay';

const DIFF_LABEL: Record<Settlement['diff_kind'], string> = { none: 'Chuyển theo dõi tiếp', refund: 'Thu hồi', payroll: 'Trừ lương', pay: 'Chi bù' };

export const printAdvanceSettlement = (id: number, no: string | null) =>
  openPdf(`/advances/settlements/${id}/pdf`, `Thanh_toan_tam_ung_${no ?? id}.pdf`).catch((e) => toast(errorText(e), 'error'));

/** Phiếu chi tạm ứng mới (Nợ 141) cho nhân viên, mở ở màn Phiếu chi. */
async function newAdvancePayment(r: Row | null) {
  // TK 141 chia tài khoản con: chỉ điền sẵn khi có đúng một TK chi tiết, không thì để người dùng chọn.
  const detail = await loadCatalog('accounts').then((l) => l.filter((a) => a.code.startsWith('141') && a.is_detail && a.is_active), () => []);
  const acc = detail.length === 1 ? detail[0].code : null;
  const prefill = {
    header: {
      voucher_type: 'PC', voucher_no: '', partner_id: r?.partner_id ?? null, partner_name: r?.partner_name ?? null, partner_address: null,
      contact_person: r?.partner_name ?? null, description: 'Tạm ứng', currency: 'VND', exchange_rate: 1, bank_account_id: null, header_account: '1111',
      attachments_count: 0, status: 'draft',
    },
    lines: [{ debit_account: acc, credit_account: null, amount: null, description: 'Tạm ứng', partner_id: null, job_id: null }],
  } as unknown as VoucherDetail;
  drillTo('cash/payments', { prefill });
}

export function AdvanceScreen() {
  const [date, setDate] = useState<string | null>(isoToday());
  const [onlyOverdue, setOnlyOverdue] = useState(false);
  const [data, setData] = useState<Data | null>(null);
  const [settlements, setSettlements] = useState<Settlement[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Row | null>(null);
  const [tab, setTab] = useState<'docs' | 'settlements'>('docs');
  const [settle, setSettle] = useState<{ row: Row; mode: 'expense' | 'recover' } | null>(null);
  const [hrm, setHrm] = useState(false);
  const [remind, setRemind] = useState<Row | null>(null);
  const [due, setDue] = useState<Doc | null>(null);
  const [pick, setPick] = useState(false);
  const [filesOf, setFilesOf] = useState<Settlement | null>(null);
  const canPost = can('voucher.post');
  const canEdit = can('voucher.edit');

  async function run() {
    if (!date) return;
    setLoading(true);
    try {
      const d = await get<Data>('/advances', { date });
      setData(d);
      setSel((s) => (s ? d.rows.find((r) => r.partner_id === s.partner_id) ?? null : null));
      if (can('voucher.view')) setSettlements(await get<Settlement[]>('/advances/settlements', { from: `${date.slice(0, 4)}-01-01`, to: date }));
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

  const rows = useMemo(() => (data?.rows ?? []).filter((r) => !onlyOverdue || Number(r.overdue) > 0), [data, onlyOverdue]);
  const docs = useMemo(() => (data?.docs ?? []).filter((d) => sel && d.partner_id === sel.partner_id), [data, sel]);
  const mySettlements = useMemo(() => settlements.filter((s) => !sel || s.partner_id === sel.partner_id), [settlements, sel]);
  const totals = useMemo(() => {
    const all = data?.rows ?? [];
    return {
      open: all.reduce((s, r) => s + Number(r.open), 0),
      overdue: all.reduce((s, r) => s + Number(r.overdue), 0),
      people: all.filter((r) => Number(r.overdue) > 0).length,
    };
  }, [data]);

  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'partner_code', title: 'Mã nhân viên', width: 110 },
    { key: 'partner_name', title: 'Họ và tên', width: 220, render: (r) => <>{r.partner_name}{!r.is_employee && <span className="muted small"> (không phải NV)</span>}</> },
    { key: 'count', title: 'Số khoản', type: 'number', width: 75 },
    { key: 'open', title: 'Còn phải hoàn ứng', type: 'money', width: 140, total: true },
    { key: 'not_due', title: 'Trong hạn', type: 'money', width: 125, total: true },
    { key: 'overdue', title: 'Quá hạn', type: 'money', width: 125, total: true },
    { key: 'max_days_overdue', title: 'Quá hạn lâu nhất (ngày)', type: 'number', width: 110 },
    { key: 'next_due', title: 'Hạn gần nhất', type: 'date', width: 100 },
    { key: 'owed', title: 'Đơn vị còn nợ NV (chi quá)', type: 'money', width: 150, total: true },
    { key: 'email', title: 'Email', width: 190 },
    { key: 'last_reminded_at', title: 'Nhắc gần nhất', width: 130, value: (r) => (r.last_reminded_at ? fmtDateTime(r.last_reminded_at) : '') },
  ], []);
  const docColumns = useMemo<Column<Doc>[]>(() => [
    { key: 'doc_no', title: 'Chứng từ', width: 190, render: (r) => (r.voucher_id ? <span className="link">{r.doc_no}</span> : r.doc_no) },
    { key: 'doc_date', title: 'Ngày', type: 'date', width: 95 },
    { key: 'description', title: 'Nội dung', width: 260 },
    { key: 'due_date', title: 'Hạn hoàn ứng', type: 'date', width: 105, render: (r) => (r.due_set ? <b title="Hạn ghi riêng trên chứng từ">{fmtDate(r.due_date)}</b> : fmtDate(r.due_date)) },
    { key: 'amount', title: 'Số tạm ứng', type: 'money', width: 125, total: true },
    { key: 'paid', title: 'Đã hoàn ứng', type: 'money', width: 120, total: true },
    { key: 'remaining', title: 'Còn phải hoàn ứng', type: 'money', width: 135, total: true },
    { key: 'days_overdue', title: 'Quá hạn (ngày)', type: 'number', width: 95 },
  ], []);
  const stColumns = useMemo<Column<Settlement>[]>(() => [
    { key: 'settle_date', title: 'Ngày', type: 'date', width: 95 },
    { key: 'voucher_no', title: 'Số giấy (phiếu kế toán)', width: 150, render: (r) => (r.voucher_no ? <span className="link">{r.voucher_no}</span> : '') },
    { key: 'partner_name', title: 'Nhân viên', width: 200 },
    { key: 'description', title: 'Nội dung', width: 220 },
    { key: 'advance_total', title: 'Số tạm ứng', type: 'money', width: 120, total: true },
    { key: 'spent', title: 'Đã chi', type: 'money', width: 120, total: true },
    { key: 'diff', title: 'Chênh lệch', type: 'money', width: 115, total: true },
    { key: 'diff_kind', title: 'Xử lý chênh lệch', width: 140, value: (r) => (r.diff === 0 ? '' : DIFF_LABEL[r.diff_kind]) },
    { key: 'diff_voucher_no', title: 'Chứng từ chênh lệch', width: 140, render: (r) => (r.diff_voucher_no ? <span className="link">{r.diff_voucher_no}</span> : '') },
    { key: 'created_by_name', title: 'Người lập', width: 130 },
    {
      key: 'file_count', title: 'Tệp', width: 56, align: 'center', type: 'number', decimals: 0,
      render: (r) => (r.attach_voucher_id ? <FileCountCell count={Number(r.file_count ?? 0)} onOpen={() => setFilesOf(r)} /> : ''),
    },
  ], []);

  async function removeSettlement(s: Settlement) {
    const nos = [s.voucher_no, s.diff_voucher_no].filter(Boolean).join(', ');
    if (!(await confirmDialog(<>Huỷ giấy thanh toán tạm ứng của <b>{s.partner_name}</b> — xoá các chứng từ <b>{nos}</b>?</>, { danger: true, okText: 'Huỷ và xoá chứng từ' }))) return;
    try {
      await del(`/advances/settlements/${s.id}`);
      toast('Đã huỷ giấy thanh toán.');
      run();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const rowMenu = (r: Row) => [
    { label: 'Thanh toán tạm ứng (khoản đã chi)…', icon: <ReceiptText size={14} />, onClick: () => setSettle({ row: r, mode: 'expense' }), disabled: !canPost },
    { label: 'Thu hồi / trừ lương số chưa chi…', icon: <Undo2 size={14} />, onClick: () => setSettle({ row: r, mode: 'recover' }), disabled: !canPost || Number(r.open) <= 0 },
    { label: 'Gửi thư nhắc hoàn ứng…', icon: <Mail size={14} />, onClick: () => setRemind(r), disabled: Number(r.overdue) <= 0 },
    { label: 'Lập phiếu chi tạm ứng mới', icon: <FilePlus2 size={14} />, onClick: () => newAdvancePayment(r) },
    { label: 'Sổ chi tiết TK 141 của nhân viên', icon: <FileText size={14} />, onClick: () => drillTo('gl/account-ledger', { account: data?.account ?? '141', partner_id: r.partner_id, from: `${(date ?? isoToday()).slice(0, 4)}-01-01`, to: date }) },
  ];

  return (
    <div className="split">
      <div className="toolbar report-params">
        <label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <label className="fld-check"><input type="checkbox" checked={onlyOverdue} onChange={(e) => setOnlyOverdue(e.target.checked)} /> Chỉ người quá hạn</label>
        <button className="btn btn-primary" onClick={run} disabled={loading || !date}><Play size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn" onClick={() => newAdvancePayment(sel)}><Plus size={14} /> Phiếu chi tạm ứng</button>
        <button className="btn" disabled={!canPost} title={sel ? undefined : 'Chưa chọn nhân viên ở danh sách — chọn người cần thanh toán (kể cả người không còn tạm ứng)'}
          onClick={() => (sel ? setSettle({ row: sel, mode: 'expense' }) : setPick(true))}><ReceiptText size={14} /> Thanh toán tạm ứng</button>
        <button className="btn" disabled={!sel || !canPost || Number(sel.open) <= 0} onClick={() => sel && setSettle({ row: sel, mode: 'recover' })}><Undo2 size={14} /> Thu hồi / trừ lương</button>
        <button className="btn" disabled={!sel || Number(sel.overdue) <= 0} onClick={() => sel && setRemind(sel)}><Mail size={14} /> Nhắc hoàn ứng</button>
        <button className="btn" title="Khoản trừ lương hoàn ứng (Nợ 334 / Có 141) trong tháng — xuất tệp gán khấu trừ để nhập vào bảng lương HRM"
          onClick={() => setHrm(true)}><FileDown size={14} /> Trừ lương → HRM</button>
      </div>
      <div className="split-top">
        <div className="report-head">
          <h2>THEO DÕI TẠM ỨNG</h2>
          <div className="muted">
            TK {data?.account ?? '141'} · Đến ngày {fmtDate(data?.as_of ?? date)} · Còn phải hoàn ứng <b>{fmtMoney(totals.open)}</b> · Quá hạn <b className={totals.overdue > 0 ? 'text-err' : undefined}>{fmtMoney(totals.overdue)}</b>
            {totals.people > 0 && <> ({totals.people} người)</>} · Hạn hoàn ứng mặc định {data?.advance_days ?? 30} ngày (Tuỳ chọn đơn vị; ghi hạn riêng ở phiếu tạm ứng hoặc "Gia hạn")
          </div>
        </div>
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.partner_id} totalsOnTop loading={loading} selectedKey={sel?.partner_id ?? null}
          onSelect={(r) => { setSel(r); setTab('docs'); }} onOpen={(r) => canPost && setSettle({ row: r, mode: 'expense' })}
          rowMenu={rowMenu} rowClass={(r) => (Number(r.overdue) > 0 ? 'row-overdue' : undefined)}
          storageKey="advances" exportName={`Theo doi tam ung ${date ?? ''}`} emptyText="Không có khoản tạm ứng nào còn phải hoàn ứng" />
      </div>
      <div className="split-bottom">
        <div className="panel-title panel-tabs">
          <button className={'tab' + (tab === 'docs' ? ' on' : '')} onClick={() => setTab('docs')}>Khoản tạm ứng {sel ? `— ${sel.partner_name}` : ''}</button>
          <button className={'tab' + (tab === 'settlements' ? ' on' : '')} onClick={() => setTab('settlements')}>
            Giấy thanh toán tạm ứng năm {(date ?? isoToday()).slice(0, 4)} {sel ? `— ${sel.partner_name}` : ''} ({mySettlements.length})
          </button>
        </div>
        {tab === 'docs' ? (
          <DataGrid rows={docs} columns={docColumns} rowKey={(r) => r.key} defaultPageSize={25}
            onOpen={(r) => openVoucher(r.voucher_type, r.voucher_id)}
            rowMenu={(r) => [
              { label: 'Gia hạn / đặt hạn hoàn ứng…', icon: <CalendarClock size={14} />, onClick: () => setDue(r), disabled: !r.voucher_id || !canEdit },
              { label: 'Xem chứng từ', icon: <FileText size={14} />, onClick: () => openVoucher(r.voucher_type, r.voucher_id), disabled: !r.voucher_id },
            ]}
            rowClass={(r) => (r.days_overdue > 0 ? 'row-overdue' : undefined)}
            storageKey="advances-docs" exportName={`Tam ung ${sel?.partner_code ?? ''}`}
            emptyText={sel ? 'Không còn khoản tạm ứng nào phải hoàn ứng' : 'Chọn một nhân viên ở trên để xem từng khoản tạm ứng'} />
        ) : (
          <DataGrid rows={mySettlements} columns={stColumns} rowKey={(r) => r.id} defaultPageSize={25}
            onOpen={(r) => printAdvanceSettlement(r.id, r.voucher_no ?? r.diff_voucher_no)}
            rowMenu={(r) => [
              { label: 'In giấy thanh toán tạm ứng (04-TT)', icon: <Printer size={14} />, onClick: () => printAdvanceSettlement(r.id, r.voucher_no ?? r.diff_voucher_no) },
              { label: 'Xem phiếu kế toán chi phí', icon: <FileText size={14} />, onClick: () => openVoucher(r.voucher_type, r.voucher_id), disabled: !r.voucher_id },
              { label: 'Xem chứng từ chênh lệch', icon: <FileText size={14} />, onClick: () => openVoucher(r.diff_voucher_type, r.diff_voucher_id), disabled: !r.diff_voucher_id },
              { label: 'Tệp đính kèm (hoá đơn, chứng từ gốc)…', icon: <Paperclip size={14} />, onClick: () => setFilesOf(r), disabled: !r.attach_voucher_id },
              'sep',
              { label: 'Huỷ giấy thanh toán (xoá chứng từ)', icon: <Trash2 size={14} />, onClick: () => removeSettlement(r), disabled: !canEdit, danger: true },
            ]}
            storageKey="advances-settlements" exportName="Giay thanh toan tam ung" emptyText="Chưa lập giấy thanh toán tạm ứng nào" />
        )}
      </div>
      {settle && date && (
        <SettleDialog row={settle.row} mode={settle.mode} date={date} onClose={() => setSettle(null)} onDone={() => { run(); setTab('settlements'); }} />
      )}
      {remind && date && <AdvanceReminderDialog row={remind} date={date} onClose={() => { setRemind(null); run(); }} />}
      {filesOf?.attach_voucher_id && (
        <AttachmentsDialog voucherId={filesOf.attach_voucher_id}
          title={`giấy thanh toán tạm ứng ${filesOf.voucher_no ?? filesOf.diff_voucher_no ?? ''} · ${filesOf.partner_name}`}
          onClose={() => setFilesOf(null)} onChanged={run} />
      )}
      {pick && <PickEmployeeDialog onClose={() => setPick(false)} onPick={(row) => { setPick(false); setSettle({ row, mode: 'expense' }); }} />}
      {hrm && <HrmDeductionDialog date={date ?? isoToday()} onClose={() => setHrm(false)} />}
      {due && <DueDialog doc={due} defaultDays={data?.advance_days ?? 30} onClose={() => setDue(null)} onDone={() => { setDue(null); run(); }} />}
    </div>
  );
}

// ---------------------------------------------------------------- Giấy thanh toán tạm ứng

type Line = { account: string | null; description: string; amount: number | null; vat_rate: number | null; vat: number | null; vat_auto: boolean; job_id: number | null } & LineInvoice;
const emptyLine = (): Line => ({ account: null, description: '', amount: null, vat_rate: null, vat: null, vat_auto: true, job_id: null });
type SettleResult = {
  id: number; target: number; spent: number; diff: number; diff_kind: Settlement['diff_kind']; diff_amount: number;
  voucher_id: number | null; voucher_no: string | null; diff_voucher_id: number | null; diff_voucher_type: string | null; diff_voucher_no: string | null;
};

function SettleDialog({ row, mode, date: initDate, onClose, onDone }: { row: Row; mode: 'expense' | 'recover'; date: string; onClose: () => void; onDone: () => void }) {
  const accounts = useCatalog('accounts');
  const jobs = useCatalog('jobs');
  const { cashOpts, bankOpts } = useCashOptions();
  const [date, setDate] = useState<string | null>(initDate);
  const [docs, setDocs] = useState<Doc[] | null>(null);
  const [chosen, setChosen] = useState<Set<string>>(new Set());
  const [lines, setLines] = useState<Line[]>(mode === 'expense' ? [emptyLine()] : []);
  const [description, setDescription] = useState(mode === 'expense' ? `Thanh toán tạm ứng — ${row.partner_name}` : '');
  const [attachments, setAttachments] = useState<number | null>(0);
  const [pending, setPending] = useState<File[]>([]);
  const [filed, setFiled] = useState(0);
  const [action, setAction] = useState<DiffAction | 'auto'>(mode === 'recover' ? 'refund' : 'auto');
  const [cash, setCash] = useState<string | null>('1111');
  const [bankId, setBankId] = useState<number | null>(null);
  const [payroll, setPayroll] = useState<string | null>('3341');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const [done, setDone] = useState<SettleResult | null>(null);

  // Khoản tạm ứng còn phải hoàn ứng tại ngày thanh toán (mặc định chọn tất cả).
  useEffect(() => {
    if (!date) return;
    setDocs(null);
    get<Data>('/advances', { date }).then((d) => {
      const mine = d.docs.filter((x) => x.partner_id === row.partner_id);
      setDocs(mine);
      setChosen(new Set(mine.map((x) => x.key)));
    }, (e) => setErr(errorText(e)));
  }, [date, row.partner_id]);

  const accountOpts = useMemo<ComboOption[]>(
    () => accounts.filter((a) => a.is_active && a.is_detail && !/^(11|141|133)/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    [accounts],
  );
  const payrollOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_active && a.is_detail && a.code.startsWith('334')).map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);

  const target = (docs ?? []).filter((d) => chosen.has(d.key)).reduce((s, d) => s + Number(d.remaining), 0);
  const spent = lines.reduce((s, l) => s + (l.amount ?? 0) + (l.vat ?? 0), 0);
  const diff = target - spent;
  const valid = (a: DiffAction) => (diff > 0 ? a !== 'pay' : diff < 0 ? a === 'keep' || a === 'pay' : a === 'keep');
  const effective: DiffAction = action !== 'auto' && valid(action) ? action : diff < 0 ? 'pay' : mode === 'recover' && diff > 0 ? 'refund' : 'keep';
  const needCash = effective === 'refund' || effective === 'pay';
  const isBank = !!cash?.startsWith('112');

  function setLine(i: number, patch: Partial<Line>) {
    setLines((ls) => ls.map((l, k) => {
      if (k !== i) return l;
      const n = { ...l, ...patch };
      if (n.vat_auto && ('amount' in patch || 'vat_rate' in patch)) n.vat = n.vat_rate ? Math.round(((n.amount ?? 0) * n.vat_rate) / 100) : null;
      return n;
    }));
  }

  async function save() {
    setErr('');
    const clean = lines.filter((l) => l.account || l.amount || l.vat);
    setBusy(true);
    try {
      const r = await post<SettleResult>('/advances/settle', {
        partner_id: row.partner_id, date, description: description.trim() || null, advances: [...chosen],
        lines: clean.map((l) => ({
          account: l.account, amount: l.amount ?? 0, vat_rate: l.vat_rate, vat: l.vat ?? 0, description: l.description.trim() || null, job_id: l.job_id,
          ...((l.vat ?? 0) > 0 ? invoicePayload(l) : {}),
        })),
        diff_action: effective, cash_account: needCash ? cash : null, bank_account_id: needCash && isBank ? bankId : null,
        payroll_account: effective === 'payroll' ? payroll : null, attachments: attachments ?? 0,
      });
      // Tệp (hoá đơn, vé, chứng từ gốc) gắn vào phiếu kế toán chi phí; giấy chỉ có chứng từ chênh lệch thì gắn vào chứng từ đó.
      const holder = r.voucher_id ?? r.diff_voucher_id;
      if (holder && pending.length) {
        await finishPending(holder, pending);
        setFiled(pending.length);
      }
      setDone(r);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  if (done) {
    const nos = [done.voucher_no, done.diff_voucher_no].filter(Boolean).join(', ');
    return (
      <Dialog title={<>Đã lập giấy thanh toán tạm ứng — {row.partner_name}</>} onClose={onClose} width={560}
        footer={<><span className="grow" /><button className="btn" onClick={onClose}>Đóng</button>
          <button className="btn btn-primary" onClick={() => printAdvanceSettlement(done.id, done.voucher_no ?? done.diff_voucher_no)}><Printer size={14} /> In giấy thanh toán (04-TT)</button></>}>
        <p>Đã lập và ghi sổ: <b>{nos}</b>.{filed > 0 && <> Đính kèm {filed} tệp vào {done.voucher_no ?? done.diff_voucher_no}.</>}</p>
        <table className="plain-table">
          <tbody>
            <tr><td>Số tạm ứng được thanh toán</td><td className="num">{fmtMoney(done.target)}</td></tr>
            <tr><td>Số đã chi</td><td className="num">{fmtMoney(done.spent)}</td></tr>
            <tr><td>{done.diff >= 0 ? 'Chi không hết' : 'Chi quá tạm ứng'}</td><td className="num">{fmtMoney(Math.abs(done.diff))}</td></tr>
            {done.diff !== 0 && <tr><td>Xử lý</td><td>{DIFF_LABEL[done.diff_kind]}{done.diff_voucher_no ? ` — ${done.diff_voucher_no}` : ''}</td></tr>}
          </tbody>
        </table>
      </Dialog>
    );
  }

  return (
    <Dialog title={<>{mode === 'expense' ? 'Giấy thanh toán tạm ứng' : 'Thu hồi / trừ lương tạm ứng'} — {row.partner_code} · {row.partner_name}</>} onClose={onClose}
      width="min(1100px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Lập và ghi sổ ngay; đối trừ đích danh với các khoản tạm ứng đã chọn (hạn sớm trước).</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || !date || docs === null} onClick={save}><HandCoins size={14} /> Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày thanh toán</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Nội dung</span><input className="inp" value={description} maxLength={500} placeholder="Thanh toán tạm ứng công tác…" onChange={(e) => setDescription(e.target.value)} /></label>
        {mode === 'expense' && <label className="fld"><span>Kèm theo (chứng từ gốc)</span><MoneyInput value={attachments} decimals={0} onChange={setAttachments} /></label>}
      </div>

      <div className="panel-title" style={{ padding: '8px 0 4px' }}>I. Khoản tạm ứng được thanh toán</div>
      <table className="plain-table">
        <thead><tr><th style={{ width: 30 }} /><th>Chứng từ</th><th>Ngày</th><th>Nội dung</th><th>Hạn hoàn ứng</th><th className="num">Số tạm ứng</th><th className="num">Còn phải hoàn ứng</th></tr></thead>
        <tbody>
          {docs === null && <tr><td colSpan={7} className="muted">Đang tải…</td></tr>}
          {docs?.length === 0 && <tr><td colSpan={7} className="muted">Không có khoản tạm ứng nào còn phải hoàn ứng tại ngày này{mode === 'expense' ? ' — số đã chi sẽ chi bù cho nhân viên hoặc theo dõi là đơn vị còn nợ.' : '.'}</td></tr>}
          {docs?.map((d) => (
            <tr key={d.key} className={d.days_overdue > 0 ? 'text-err' : undefined}>
              <td><input type="checkbox" checked={chosen.has(d.key)} onChange={(e) => setChosen((c) => { const n = new Set(c); if (e.target.checked) n.add(d.key); else n.delete(d.key); return n; })} /></td>
              <td>{d.doc_no}</td><td>{fmtDate(d.doc_date)}</td><td>{d.description}</td>
              <td>{fmtDate(d.due_date)}{d.days_overdue > 0 ? ` (quá ${d.days_overdue} ngày)` : ''}</td>
              <td className="num">{fmtMoney(d.amount)}</td><td className="num">{fmtMoney(d.remaining)}</td>
            </tr>
          ))}
          <tr><td colSpan={6}><b>Cộng số tạm ứng được thanh toán</b></td><td className="num"><b>{fmtMoney(target)}</b></td></tr>
        </tbody>
      </table>

      {mode === 'expense' && (
        <>
          <div className="panel-title" style={{ padding: '10px 0 4px' }}>II. Số tiền đã chi</div>
          <table className="lines-table">
            <thead>
              <tr>
                <th style={{ width: 30 }}>#</th><th style={{ width: 130 }}>TK chi phí</th><th>Diễn giải (số hoá đơn, người bán…)</th>
                <th style={{ width: 140 }} className="num">Tiền chưa thuế</th><th style={{ width: 90 }}>Thuế suất</th><th style={{ width: 120 }} className="num">Tiền thuế GTGT</th>
                <th style={{ width: 150 }}>Vụ việc</th><th style={{ width: 34 }} />
              </tr>
            </thead>
            <tbody>
              {lines.map((l, i) => (
                <Fragment key={i}>
                <tr className={(l.vat ?? 0) > 0 ? 'has-sub' : undefined}>
                  <td className="muted center">{i + 1}</td>
                  <td><Combo value={l.account} options={accountOpts} showValue dropdownWidth={380} onChange={(v) => setLine(i, { account: v })} /></td>
                  <td><input className="inp" value={l.description} maxLength={500} onChange={(e) => setLine(i, { description: e.target.value })} /></td>
                  <td><MoneyInput value={l.amount} onChange={(v) => setLine(i, { amount: v })} /></td>
                  <td>
                    <select className="inp" value={l.vat_rate ?? ''} aria-label="Thuế suất" onChange={(e) => setLine(i, { vat_rate: e.target.value === '' ? null : Number(e.target.value), vat_auto: true })}>
                      <option value="">—</option>{[0, 5, 8, 10].map((r) => <option key={r} value={r}>{r}%</option>)}
                    </select>
                  </td>
                  <td><MoneyInput value={l.vat} onChange={(v) => setLine(i, { vat: v, vat_auto: false })} /></td>
                  <td><Combo value={l.job_id ? String(l.job_id) : null} options={jobOpts} allowClear dropdownWidth={320} onChange={(v) => setLine(i, { job_id: v ? Number(v) : null })} /></td>
                  <td><button className="icon-btn" title="Xoá dòng" onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><Trash2 size={15} /></button></td>
                </tr>
                {(l.vat ?? 0) > 0 && (
                  <tr className="sub-row">
                    <td /><td colSpan={7}><LineInvoiceInputs value={l} side="in" onChange={(p) => setLine(i, p)} /></td>
                  </tr>
                )}
                </Fragment>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <td colSpan={3}><button className="btn btn-sm" onClick={() => setLines((ls) => [...ls, { ...emptyLine(), account: ls[ls.length - 1]?.account ?? null }])}><Plus size={14} /> Thêm khoản chi</button></td>
                <td className="num"><b>{fmtMoney(lines.reduce((s, l) => s + (l.amount ?? 0), 0))}</b></td><td />
                <td className="num"><b>{fmtMoney(lines.reduce((s, l) => s + (l.vat ?? 0), 0))}</b></td>
                <td colSpan={2} className="num">Cộng đã chi <b>{fmtMoney(spent)}</b></td>
              </tr>
            </tfoot>
          </table>
          <p className="muted small" style={{ margin: '4px 0 0' }}>
            Mỗi khoản: Nợ TK chi phí / Có 141; thuế GTGT: Nợ 1331 / Có 141. Khoản có thuế: ghi ký hiệu, số, ngày hoá đơn, tên + MST người bán — bảng kê mua vào,
            tờ khai GTGT kê theo người bán (để trống thì kê theo tên nhân viên).
          </p>
        </>
      )}

      <div className="panel-title" style={{ padding: '10px 0 4px' }}>
        III. Chênh lệch: {diff > 0 ? <>chi không hết <b>{fmtMoney(diff)}</b></> : diff < 0 ? <>chi quá tạm ứng <b>{fmtMoney(-diff)}</b></> : 'không có'}
      </div>
      {diff !== 0 && (
        <div className="seg-row">
          {diff > 0 && <label><input type="radio" checked={effective === 'refund'} onChange={() => setAction('refund')} /> Thu hồi tiền (phiếu thu / giấy báo có)</label>}
          {diff > 0 && <label><input type="radio" checked={effective === 'payroll'} onChange={() => setAction('payroll')} /> Trừ vào lương (Nợ 334 / Có 141)</label>}
          {diff < 0 && <label><input type="radio" checked={effective === 'pay'} onChange={() => setAction('pay')} /> Chi bù cho nhân viên (phiếu chi / giấy báo nợ)</label>}
          <label><input type="radio" checked={effective === 'keep'} onChange={() => setAction('keep')} /> {diff > 0 ? 'Để lại, theo dõi hoàn ứng tiếp' : 'Chưa chi bù (đơn vị còn nợ nhân viên)'}</label>
        </div>
      )}
      {diff !== 0 && (
        <div className="form-grid">
          {needCash && <label className="fld"><span>TK tiền</span><Combo value={cash} options={cashOpts} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></label>}
          {needCash && isBank && <label className="fld span2"><span>Tài khoản ngân hàng</span><Combo value={bankId ? String(bankId) : null} options={bankOpts(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></label>}
          {effective === 'payroll' && <label className="fld"><span>TK phải trả người lao động</span><Combo value={payroll} options={payrollOpts} showValue dropdownWidth={320} onChange={setPayroll} /></label>}
          {effective === 'payroll' && <span className="muted small span2" style={{ alignSelf: 'end' }}>Nếu bảng lương lập ở HRM, nhớ ghi khoản trừ tạm ứng vào bảng lương của nhân viên để số thực lĩnh khớp.</span>}
        </div>
      )}
      <AttachmentPanel voucherId={null} pending={pending}
        onPending={(f) => { setPending(f); if (mode === 'expense' && (attachments ?? 0) < f.length) setAttachments(f.length); }} />
    </Dialog>
  );
}

// ---------------------------------------------------------------- Gia hạn hoàn ứng

/** Chọn nhân viên để lập giấy thanh toán khi danh sách không có người đó (đã hoàn ứng hết / chưa tạm ứng — chi bù toàn bộ). */
function PickEmployeeDialog({ onClose, onPick }: { onClose: () => void; onPick: (row: Row) => void }) {
  const partners = useCatalog('partners');
  const [id, setId] = useState<string | null>(null);
  const opts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active && p.is_employee).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  function ok() {
    const p = partners.find((x) => String(x.id) === id);
    if (!p) return;
    onPick({
      partner_id: p.id, partner_code: p.code, partner_name: p.name, email: null, phone: null, is_employee: true, balance: 0, open: 0, owed: 0, count: 0,
      not_due: 0, overdue: 0, max_days_overdue: 0, oldest_due: null, next_due: null, last_reminded_at: null,
    });
  }
  return (
    <Dialog title="Giấy thanh toán tạm ứng — chọn nhân viên" onClose={onClose} width={480}
      footer={<><span className="grow" /><button className="btn btn-primary" disabled={!id} onClick={ok}>Tiếp tục</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Nhân viên</span><Combo value={id} options={opts} dropdownWidth={360} onChange={setId} /></label>
      </div>
      <p className="muted small">Người còn tạm ứng hiện ở danh sách — chọn dòng đó rồi bấm Thanh toán tạm ứng. Ở đây chọn người không còn tạm ứng: số đã chi được chi bù toàn bộ.</p>
    </Dialog>
  );
}

function DueDialog({ doc, defaultDays, onClose, onDone }: { doc: Doc; defaultDays: number; onClose: () => void; onDone: () => void }) {
  const [due, setDue] = useState<string | null>(doc.due_date.slice(0, 10));
  const [err, setErr] = useState('');
  async function save(value: string | null) {
    try {
      await post('/advances/due', { voucher_id: doc.voucher_id, due_date: value });
      toast(value ? `Đã đặt hạn hoàn ứng ${fmtDate(value)}.` : 'Đã về hạn mặc định.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={<>Hạn hoàn ứng — {doc.doc_no}</>} onClose={onClose} width={480}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={() => save(null)} disabled={!doc.due_set}>Về mặc định ({defaultDays} ngày)</button>
        <button className="btn btn-primary" disabled={!due} onClick={() => save(due)}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày tạm ứng</span><div className="inp inp-static">{fmtDate(doc.doc_date)}</div></label>
        <label className="fld"><span>Hạn hoàn ứng</span><DateInput value={due} onChange={setDue} /></label>
      </div>
      <p className="muted small">Còn phải hoàn ứng {fmtMoney(doc.remaining)}. Đổi hạn không sửa bút toán, chỉ đổi cách tính quá hạn, nhắc hoàn ứng.</p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- Thư nhắc hoàn ứng

type Preview = { to: string | null; subject: string; html: string; overdue: number; count: number };
type Reminder = { id: number; to_address: string; overdue_amount: number; invoices: number; status: string; error: string | null; sent_at: string; sent_by_name: string };

function AdvanceReminderDialog({ row, date, onClose }: { row: Row; date: string; onClose: () => void }) {
  const [pv, setPv] = useState<Preview | null>(null);
  const [to, setTo] = useState('');
  const [log, setLog] = useState<Reminder[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const canPost = can('voucher.post');
  useEffect(() => {
    get<Preview>('/advances/reminders/preview', { partnerId: row.partner_id, date }).then((p) => { setPv(p); setTo(p.to ?? ''); }, (e) => setErr(errorText(e)));
    get<Reminder[]>('/debt-reminders', { partnerId: row.partner_id, account: '141' }).then(setLog, () => undefined);
  }, [row.partner_id, date]);
  async function send() {
    setBusy(true);
    setErr('');
    try {
      await post('/advances/reminders/send', { partner_id: row.partner_id, to: to.trim() || null });
      toast(`Đã gửi thư nhắc hoàn ứng tới ${to}.`);
      onClose();
    } catch (e) {
      setErr(errorText(e));
      get<Reminder[]>('/debt-reminders', { partnerId: row.partner_id, account: '141' }).then(setLog, () => undefined);
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={<>Nhắc hoàn ứng — {row.partner_code} · {row.partner_name}</>} onClose={onClose} width={860}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{pv ? `${pv.count} khoản quá hạn · ${fmtMoney(pv.overdue)}` : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !canPost || !pv || pv.count === 0} onClick={send}><Send size={14} /> Gửi thư</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Gửi tới</span><input className="inp" value={to} onChange={(e) => setTo(e.target.value)} placeholder="email nhân viên" /></label>
        <div className="fld span3"><span>Tiêu đề</span><div className="inp inp-static" style={{ justifyContent: 'flex-start' }}>{pv?.subject}</div></div>
      </div>
      {pv && <iframe title="Nội dung thư" className="mail-preview" sandbox="" srcDoc={pv.html} />}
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

type HrmRow = {
  partner_id: number; partner_code: string; partner_name: string; amount: number; remark: string;
  docs: { voucher_id: number; voucher_no: string; date: string; amount: number; description: string | null }[];
};
const HRM_CODE_KEY = 'erp.advance.hrmDeduction';

/**
 * Trừ lương hoàn ứng → HRM: khoản Nợ 334 / Có 141 đã ghi sổ trong tháng, gộp theo nhân viên; tải tệp "gán khấu trừ" đúng mẫu nhập của HRM
 * (mã khấu trừ theo danh mục khấu trừ HRM, nhớ lần trước). Xuất lại cả tháng không cộng trùng — HRM ghi đè theo nhân viên + mã + từ ngày.
 */
function HrmDeductionDialog({ date, onClose }: { date: string; onClose: () => void }) {
  const saved = (() => { try { return JSON.parse(localStorage.getItem(HRM_CODE_KEY) ?? '{}') as { code?: string; name?: string }; } catch { return {}; } })();
  const [month, setMonth] = useState(date.slice(0, 7));
  const [code, setCode] = useState(saved.code ?? '');
  const [name, setName] = useState(saved.name ?? 'Hoàn ứng tạm ứng');
  const [data, setData] = useState<{ total: number; rows: HrmRow[] } | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [y, m] = month.split('-').map(Number);

  useEffect(() => {
    if (!y || !m) return;
    setData(null);
    setErr('');
    get<{ total: number; rows: HrmRow[] }>('/advances/payroll-deductions', { year: y, month: m }).then(setData, (e) => setErr(errorText(e)));
  }, [y, m]);

  async function exportFile() {
    setErr('');
    setBusy(true);
    try {
      localStorage.setItem(HRM_CODE_KEY, JSON.stringify({ code: code.trim(), name: name.trim() }));
      await download(`/advances/payroll-deductions/xlsx?${new URLSearchParams({ year: String(y), month: String(m), deductionCode: code.trim(), deductionName: name.trim() })}`,
        `Gan_khau_tru_hoan_ung_${month}.xlsx`);
      toast('Đã tải tệp — nhập ở HRM: Thiết lập lương › Gán khấu trừ › Nhập Excel.');
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title="Trừ lương hoàn ứng → bảng lương HRM" onClose={onClose} width={880}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">
        Mã nhân viên HRM = mã đối tượng nhân viên ở ERP. Xuất lại cả tháng khi có thêm chứng từ: HRM ghi đè, không cộng trùng.</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !code.trim() || !data?.rows.length} onClick={exportFile}><FileDown size={14} /> Tải tệp gán khấu trừ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Tháng lương</span><input className="inp" type="month" value={month} onChange={(e) => setMonth(e.target.value)} /></label>
        <label className="fld"><span>Mã khấu trừ (danh mục HRM) *</span><input className="inp" value={code} maxLength={50} placeholder="VD: HOANUNG" onChange={(e) => setCode(e.target.value)} /></label>
        <label className="fld span2"><span>Tên khấu trừ</span><input className="inp" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} /></label>
      </div>
      <table className="plain-table" style={{ marginTop: 8 }}>
        <thead><tr><th>Mã NV</th><th>Họ tên</th><th>Chứng từ trừ lương</th><th className="num">Số tiền</th></tr></thead>
        <tbody>
          {data === null && !err && <tr><td colSpan={4} className="muted">Đang tải…</td></tr>}
          {data?.rows.length === 0 && <tr><td colSpan={4} className="muted">Tháng này không có khoản trừ lương hoàn ứng nào (Nợ 334 / Có 141) đã ghi sổ.</td></tr>}
          {data?.rows.map((r) => (
            <tr key={r.partner_id}>
              <td>{r.partner_code}</td><td>{r.partner_name}</td>
              <td>{r.docs.map((d, k) => (
                <span key={d.voucher_id}>{k > 0 && ', '}<a className="link" onClick={() => openVoucher('PK', d.voucher_id)}>{d.voucher_no}</a> ({fmtDate(d.date)}: {fmtMoney(d.amount)})</span>
              ))}</td>
              <td className="num">{fmtMoney(r.amount)}</td>
            </tr>
          ))}
          {!!data?.rows.length && <tr><td colSpan={3}><b>Cộng {data.rows.length} nhân viên</b></td><td className="num"><b>{fmtMoney(data.total)}</b></td></tr>}
        </tbody>
      </table>
    </Dialog>
  );
}
