import { Fragment, useEffect, useMemo, useState } from 'react';
import { Plus, Printer, Save, Trash2, BookCheck } from 'lucide-react';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../components/inputs';
import { Dialog, toast } from '../components/ui';
import { AttachmentPanel, finishPending } from '../components/Attachments';
import { ChangeHistoryButton } from '../components/ChangeHistory';
import { ApprovalPanel, type SavedWithApproval } from '../components/ApprovalPanel';
import { errorText, get, post, put } from '../lib/api';
import { useCatalog } from '../lib/catalog';
import { fmtMoney, isoToday } from '../lib/format';
import { can, moduleOn } from '../lib/session';
import { amountInWords } from '../lib/amountInWords';
import { printVoucher } from './printVoucher';
import { openFxBookRecalc, recalcFrom } from './system/FxBookRecalcDialog';
import { VOUCHER_TYPES, isLendLine, isLoanLine, isVatLine, type VoucherDetail, type VoucherLine, type VoucherType } from './voucherTypes';
import { LineInvoiceInputs, clearInvoice, invoicePayload } from './LineInvoiceInputs';
import { ContractCombo } from './trade/ContractScreen';
import { MaintenanceOrderCombo } from './assets/MaintenanceScreen';

type Head = {
  voucher_no: string;
  voucher_date: string | null;
  posting_date: string | null;
  partner_id: number | null;
  partner_name: string;
  partner_address: string;
  contact_person: string;
  description: string;
  currency: string;
  exchange_rate: number | null;
  bank_account_id: number | null;
  header_account: string | null;
  attachments_count: number | null;
  due_date: string | null;
  contract_id: number | null;
  maintenance_order_id: number | null;
};

const emptyLine = (): VoucherLine => ({ debit_account: null, credit_account: null, amount: null, description: null, partner_id: null, job_id: null });

export function VoucherEditor(props: {
  type: VoucherType;
  id: number | null;
  copyFrom?: VoucherDetail;
  onClose: () => void;
  onSaved: (id: number) => void;
}) {
  const def = VOUCHER_TYPES[props.type];
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const jobs = useCatalog('jobs');
  const banks = useCatalog('bank-accounts');
  const currencies = useCatalog('currencies');

  const [head, setHead] = useState<Head>({
    voucher_no: '', voucher_date: isoToday(), posting_date: isoToday(), partner_id: null, partner_name: '', partner_address: '',
    contact_person: '', description: '', currency: 'VND', exchange_rate: 1, bank_account_id: null,
    header_account: def.side === 'none' ? null : def.defaultAccount, attachments_count: 0, due_date: null, contract_id: null, maintenance_order_id: null,
  });
  const [lines, setLines] = useState<VoucherLine[]>([emptyLine()]);
  const [status, setStatus] = useState<'draft' | 'posted' | null>(null);
  const [nextNo, setNextNo] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [loaded, setLoaded] = useState(props.id === null);
  /** Tệp chọn khi chứng từ chưa lưu: tải lên ngay sau khi lưu. */
  const [newFiles, setNewFiles] = useState<File[]>([]);
  // Tỷ giá đã chốt (gõ tay, hoặc của chứng từ đang sửa): không tự thay bằng tỷ giá danh mục.
  const [rateTouched, setRateTouched] = useState(false);
  // Tuỳ chọn đơn vị "tỷ giá ghi sổ": nhắc rằng máy chủ quy đổi lại khi lưu và tự thêm dòng chênh lệch 515 / 635.
  const [bookRate, setBookRate] = useState(false);
  useEffect(() => { get<{ fx_rate_mode?: string }>('/system/settings').then((s) => setBookRate(s.fx_rate_mode === 'book'), () => undefined); }, []);
  // Sửa chứng từ cũ: sau khi lưu mở hộp tính lại tỷ giá ghi sổ các chứng từ sau (ngày hạch toán gốc để tính từ ngày sớm hơn).
  const [recalcAfter, setRecalcAfter] = useState(props.id !== null);
  const [origPosting, setOrigPosting] = useState<string | null>(null);

  // Nạp chứng từ (sửa) hoặc bản gốc (sao chép).
  useEffect(() => {
    const apply = (d: VoucherDetail, isCopy: boolean) => {
      const h = d.header;
      setHead({
        voucher_no: isCopy ? '' : h.voucher_no,
        voucher_date: isCopy ? isoToday() : h.voucher_date,
        posting_date: isCopy ? isoToday() : h.posting_date,
        partner_id: h.partner_id, partner_name: h.partner_name ?? '', partner_address: h.partner_address ?? '',
        contact_person: h.contact_person ?? '', description: h.description ?? '', currency: h.currency,
        exchange_rate: h.exchange_rate, bank_account_id: h.bank_account_id ?? null, header_account: h.header_account,
        attachments_count: h.attachments_count, due_date: isCopy ? null : h.due_date?.slice(0, 10) ?? null, contract_id: h.contract_id ?? null,
        maintenance_order_id: h.maintenance_order_id ?? null,
      });
      // Dòng chênh lệch tỷ giá ghi sổ do máy chủ sinh: bỏ khỏi lưới, lưu lại sẽ tính lại theo số dư lúc đó.
      // Sao chép: bỏ hoá đơn riêng của dòng thuế (một hoá đơn không kê hai lần).
      setLines(d.lines.filter((l) => !l.fx_adjust).map((l) => (isCopy ? clearInvoice({ ...l, id: undefined }) : { ...l, id: undefined })));
      setStatus(isCopy ? null : h.status);
      setOrigPosting(isCopy ? null : h.posting_date?.slice(0, 10) ?? null);
      // Sửa chứng từ: giữ tỷ giá đã lưu (trước đây bị thay bằng tỷ giá danh mục khi mở → lưu lại là đổi số VNĐ); sao chép: lấy tỷ giá theo ngày mới.
      setRateTouched(!isCopy);
      setLoaded(true);
    };
    if (props.copyFrom) apply(props.copyFrom, true);
    else if (props.id !== null) get<VoucherDetail>(`/vouchers/${props.id}`).then((d) => apply(d, false), (e) => setErr(errorText(e)));
  }, [props.id, props.copyFrom]);

  // Số chứng từ dự kiến.
  useEffect(() => {
    if (props.id !== null || !head.voucher_date) return;
    get<{ voucher_no: string }>('/vouchers/next-number', { type: props.type, date: head.voucher_date }).then((r) => setNextNo(r.voucher_no), () => undefined);
  }, [props.id, props.type, head.voucher_date]);

  // Tỷ giá theo ngày khi đổi loại tiền / ngày.
  useEffect(() => {
    if (!loaded || head.currency === 'VND') {
      if (head.currency === 'VND' && head.exchange_rate !== 1) setHead((h) => ({ ...h, exchange_rate: 1 }));
      return;
    }
    if (rateTouched || !head.voucher_date) return;
    get<{ rate: number | null }>('/exchange-rates/at', { currency: head.currency, date: head.voucher_date }).then(
      (r) => r.rate && setHead((h) => ({ ...h, exchange_rate: r.rate })),
      () => undefined,
    );
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [head.currency, head.voucher_date, loaded]);

  /* ----- danh sách chọn ----- */
  const accountOpts = useMemo<ComboOption[]>(
    () => accounts.filter((a) => a.is_active).map((a) => ({ value: a.code, label: a.name, disabled: !a.is_detail, sub: a.is_detail ? undefined : 'TK tổng hợp' })),
    [accounts],
  );
  const cashAccountOpts = useMemo(() => accountOpts.filter((o) => o.value.startsWith('111') && !o.disabled), [accountOpts]);
  const partnerOpts = useMemo<ComboOption[]>(
    () => partners.filter((p) => p.is_active).map((p) => ({
      value: String(p.id), code: p.code, label: p.name,
      sub: [p.is_customer && 'KH', p.is_supplier && 'NCC', p.is_employee && 'NV'].filter(Boolean).join(', '),
    })),
    [partners],
  );
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const [loans, setLoans] = useState<{ id: number; code: string; contract_no: string | null; lender_name: string | null; is_active: boolean }[]>([]);
  const [lendings, setLendings] = useState<typeof loans>([]);
  useEffect(() => {
    get<typeof loans>('/loans').then(setLoans, () => setLoans([]));
    get<typeof loans>('/lendings').then(setLendings, () => setLendings([]));
  }, []);
  // Khoản mục phí (quản trị phí): hiện ô chọn ở dòng có TK chi phí (6xx, 8xx) hoặc dòng đã có khoản mục.
  const [expenseItems, setExpenseItems] = useState<{ id: number; code: string; name: string; is_active: boolean }[]>([]);
  useEffect(() => {
    get<typeof expenseItems>('/expense-items').then(setExpenseItems, () => setExpenseItems([]));
  }, []);
  const expenseOpts = useMemo<ComboOption[]>(() => expenseItems.filter((e) => e.is_active).map((e) => ({ value: String(e.id), code: e.code, label: e.name })), [expenseItems]);
  const expenseOf = (l: VoucherLine) => expenseOpts.length > 0 && (!!l.expense_item_id
    || [def.side === 'debit' ? head.header_account || def.defaultAccount : l.debit_account, def.side === 'credit' ? head.header_account || def.defaultAccount : l.credit_account]
      .some((a) => !!a && /^[68]/.test(a)));
  // Mã thống kê (102): cột riêng ở bảng dòng khi đơn vị có khai mã thống kê (hoặc chứng từ đã có dòng gắn mã).
  const [statCodes, setStatCodes] = useState<{ id: number; code: string; name: string; is_active: boolean }[]>([]);
  useEffect(() => {
    get<typeof statCodes>('/stat-codes').then(setStatCodes, () => setStatCodes([]));
  }, []);
  const statOpts = useMemo<ComboOption[]>(() => statCodes.filter((e) => e.is_active).map((e) => ({ value: String(e.id), code: e.code, label: e.name })), [statCodes]);
  const loanOpts = useMemo<ComboOption[]>(() => loans.filter((l) => l.is_active).map((l) => ({ value: String(l.id), code: l.code, label: [l.code, l.contract_no, l.lender_name].filter(Boolean).join(' · ') })), [loans]);
  const lendOpts = useMemo<ComboOption[]>(() => lendings.filter((l) => l.is_active).map((l) => ({ value: String(l.id), code: l.code, label: [l.code, l.contract_no, l.lender_name].filter(Boolean).join(' · ') })), [lendings]);
  const sides = (l: VoucherLine) => [def.side === 'debit' ? head.header_account || def.defaultAccount : l.debit_account, def.side === 'credit' ? head.header_account || def.defaultAccount : l.credit_account] as const;
  // Khế ước vay (341 / 635 / 335) hoặc khế ước cho vay (128x / 228x / 515 / 1388 — chỉ khi đơn vị có khế ước cho vay).
  const lendOf = (l: VoucherLine) => !isLoanLine(...sides(l)) && lendOpts.length > 0 && isLendLine(...sides(l));
  const loanOf = (l: VoucherLine) => isLoanLine(...sides(l)) || lendOf(l);
  const bankOpts = useMemo<ComboOption[]>(
    () => banks.filter((b) => b.is_active).map((b) => ({ value: String(b.id), code: b.code, label: `${b.bank_name} — ${b.account_no}`, sub: `TK ${b.gl_account} · ${b.currency}` })),
    [banks],
  );
  const currencyOpts = useMemo<ComboOption[]>(() => currencies.map((c) => ({ value: c.code, label: c.name })), [currencies]);
  const accName = (code: string | null) => accounts.find((a) => a.code === code)?.name ?? '';

  const curInfo = currencies.find((c) => c.code === head.currency);
  const decimals = curInfo?.decimals ?? 0;
  // Vàng tiền tệ: số tiền dòng là khối lượng (chỉ, lượng…), "tỷ giá" là giá VNĐ cho một đơn vị.
  const goldUnit = curInfo?.kind === 'gold' ? curInfo.unit ?? '' : null;
  const isForeign = head.currency !== 'VND';
  const rate = isForeign ? head.exchange_rate ?? 0 : 1;
  const total = lines.reduce((s, l) => s + (l.amount ?? 0), 0);
  const totalVnd = lines.reduce((s, l) => s + Math.round((l.amount ?? 0) * rate), 0);

  /** Dòng thuế GTGT ghi tay (tính cả TK tiền đầu phiếu): hiện ô thuế suất + giá trị chưa thuế cho bảng kê, tờ khai. */
  const vatOf = (l: VoucherLine) =>
    isVatLine(def.side === 'debit' ? head.header_account || def.defaultAccount : l.debit_account, def.side === 'credit' ? head.header_account || def.defaultAccount : l.credit_account);

  /** TK Nợ / Có thực của dòng (tính cả TK tiền đầu phiếu). */
  const debitOf = (l: VoucherLine) => (def.side === 'debit' ? head.header_account || def.defaultAccount : l.debit_account) ?? '';
  const creditOf = (l: VoucherLine) => (def.side === 'credit' ? head.header_account || def.defaultAccount : l.credit_account) ?? '';
  // Hạn hoàn ứng (Nợ 141) / hạn giao hàng, hoá đơn của khoản trả trước nhà cung cấp (Nợ 331) / hạn thanh toán (Nợ phải thu, Có phải trả) — dùng cho
  // tuổi nợ, nhắc hoàn ứng, nhắc nhà cung cấp giao hàng.
  const dueLabel = lines.some((l) => debitOf(l).startsWith('141'))
    ? 'Hạn hoàn ứng'
    : lines.some((l) => debitOf(l).startsWith('331')) ? 'Hạn giao hàng / hoá đơn'
      : lines.some((l) => /^(131|1368|1388)/.test(debitOf(l)) || /^(331|3388)/.test(creditOf(l))) ? 'Hạn thanh toán' : null;

  function setLine(i: number, patch: Partial<VoucherLine>) {
    setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...patch } : l)));
  }

  function pickPartner(id: string | null) {
    const p = partners.find((x) => String(x.id) === id);
    setHead((h) => ({
      ...h,
      partner_id: p?.id ?? null,
      partner_name: p?.name ?? '',
      partner_address: p?.address ?? '',
      contact_person: h.contact_person || p?.contact_person || '',
    }));
  }

  async function save(postIt: boolean, thenPrint = false) {
    setErr('');
    const clean = lines.filter((l) => l.amount || l.debit_account || l.credit_account);
    if (!head.voucher_date) return setErr('Chưa nhập ngày chứng từ.');
    if (clean.length === 0) return setErr('Chưa nhập dòng hạch toán.');
    const body = {
      voucher_type: props.type,
      voucher_no: head.voucher_no.trim() || null,
      voucher_date: head.voucher_date,
      posting_date: head.posting_date || head.voucher_date,
      partner_id: head.partner_id,
      partner_name: head.partner_name || null,
      partner_address: head.partner_address || null,
      contact_person: head.contact_person || null,
      description: head.description || null,
      currency: head.currency,
      exchange_rate: rate,
      bank_account_id: head.bank_account_id,
      header_account: def.bank ? null : head.header_account,
      attachments_count: head.attachments_count ?? 0,
      // Khách trả trước (Có 131): hạn giao hàng đặt ở Tuổi nợ phải thu, không có ô trên phiếu — giữ nguyên, không xoá khi lưu lại.
      due_date: dueLabel || lines.some((l) => creditOf(l).startsWith('131')) ? head.due_date : null,
      contract_id: def.side !== 'none' ? head.contract_id : null,
      maintenance_order_id: ['PC', 'BN', 'PK'].includes(props.type) ? head.maintenance_order_id : null,
      post: postIt,
      lines: clean.map((l) => ({
        debit_account: def.side === 'debit' ? null : l.debit_account,
        credit_account: def.side === 'credit' ? null : l.credit_account,
        amount: l.amount ?? 0,
        description: l.description || null,
        partner_id: l.partner_id,
        job_id: l.job_id,
        loan_id: loanOf(l) ? l.loan_id ?? null : null,
        expense_item_id: l.expense_item_id ?? null,
        stat_code_id: l.stat_code_id ?? null,
        ...(vatOf(l) ? { vat_rate: l.vat_rate ?? null, vat_base: l.vat_base ?? null, ...invoicePayload(l) } : {}),
      })),
    };
    setBusy(true);
    try {
      const r = props.id === null ? await post<SavedWithApproval>('/vouchers', body) : await put<SavedWithApproval>(`/vouchers/${props.id}`, body);
      toast(r.approval?.message ?? (postIt ? 'Đã lưu và ghi sổ.' : 'Đã lưu nháp.'));
      await finishPending(r.id, newFiles);
      props.onSaved(r.id);
      if (thenPrint) printVoucher(r.id);
      props.onClose();
      if (isForeign && bookRate && recalcAfter && can('voucher.post')) openFxBookRecalc(recalcFrom(body.posting_date ?? isoToday(), origPosting));
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  // Ctrl+S lưu và ghi sổ.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
        e.preventDefault();
        if (!busy) save(can('voucher.post'));
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  });

  const showDebit = def.side !== 'debit';
  const showCredit = def.side !== 'credit';
  /** Số cột của bảng dòng (dòng phụ thuế GTGT trải hết). */
  const showStat = statOpts.length > 0 || lines.some((l) => !!l.stat_code_id);
  const colCount = 6 + (showDebit ? 1 : 0) + (showCredit ? 1 : 0) + (isForeign ? 1 : 0) + (showStat ? 1 : 0);
  const title = `${props.id === null ? 'Thêm' : 'Sửa'} ${def.title.toLowerCase()}`;

  return (
    <Dialog
      title={
        <>
          {title}
          {status && <span className={'badge ' + (status === 'posted' ? 'badge-ok' : 'badge-warn')} style={{ marginLeft: 10 }}>{status === 'posted' ? 'Đã ghi sổ' : 'Nháp'}</span>}
        </>
      }
      onClose={props.onClose}
      width="min(1180px, calc(96vw / var(--z, 1)))"
      bodyClass="voucher-body"
      footer={
        <>
          {err && <div className="form-error grow">{err}</div>}
          {!err && <span className="muted small grow">Ctrl+S: lưu và ghi sổ · Esc: đóng</span>}
          {props.id !== null && <ChangeHistoryButton table="vouchers" id={props.id} title={head.voucher_no ?? undefined} />}
          <button className="btn" onClick={props.onClose}>Đóng</button>
          <button className="btn" disabled={busy} onClick={() => save(false)}>
            <Save size={15} /> Lưu nháp
          </button>
          {can('voucher.post') && (
            <>
              <button className="btn" disabled={busy} onClick={() => save(true, true)}>
                <Printer size={15} /> Ghi sổ và in
              </button>
              <button className="btn btn-primary" disabled={busy} onClick={() => save(true)}>
                <BookCheck size={15} /> Lưu và ghi sổ
              </button>
            </>
          )}
        </>
      }
    >
      <div className="voucher-head">
        <div className="form-grid">
          <label className="fld">
            <span>Đối tượng</span>
            <Combo value={head.partner_id ? String(head.partner_id) : null} options={partnerOpts} onChange={pickPartner} placeholder="Gõ mã hoặc tên…" allowClear dropdownWidth={460} autoFocus={props.id === null} />
          </label>
          <label className="fld span2">
            <span>Tên đối tượng</span>
            <input className="inp" value={head.partner_name} onChange={(e) => setHead({ ...head, partner_name: e.target.value })} />
          </label>
          <label className="fld span2">
            <span>Địa chỉ</span>
            <input className="inp" value={head.partner_address} onChange={(e) => setHead({ ...head, partner_address: e.target.value })} />
          </label>
          {def.personLabel && (
            <label className="fld">
              <span>{def.personLabel}</span>
              <input className="inp" value={head.contact_person} onChange={(e) => setHead({ ...head, contact_person: e.target.value })} />
            </label>
          )}
          <label className={'fld ' + (def.personLabel ? 'span2' : 'span3')}>
            <span>{def.reasonLabel}</span>
            <input className="inp" value={head.description} onChange={(e) => setHead({ ...head, description: e.target.value })} />
          </label>
          {def.bank && (
            <label className="fld span2">
              <span>Tài khoản ngân hàng</span>
              <Combo value={head.bank_account_id ? String(head.bank_account_id) : null} options={bankOpts} placeholder="Chọn tài khoản…" dropdownWidth={420}
                onChange={(v) => {
                  // Tài khoản ngoại tệ / gửi vàng: chứng từ ghi theo loại tiền của tài khoản (tỷ giá / giá vàng lấy theo ngày).
                  const bank = banks.find((b) => String(b.id) === v);
                  if (bank && bank.currency !== 'VND' && bank.currency !== head.currency) {
                    setRateTouched(false);
                    setHead({ ...head, bank_account_id: Number(v), currency: bank.currency });
                  } else {
                    // Đổi từ tài khoản ngoại tệ về tài khoản VND: chứng từ trở lại VND.
                    const was = banks.find((b) => b.id === head.bank_account_id);
                    const back = bank?.currency === 'VND' && !!was && was.currency !== 'VND' && head.currency === was.currency;
                    setHead({ ...head, bank_account_id: v ? Number(v) : null, ...(back ? { currency: 'VND', exchange_rate: 1 } : {}) });
                  }
                }} />
            </label>
          )}
          {def.side !== 'none' && moduleOn('contracts') && (
            <label className="fld" title="Thu / chi theo hợp đồng của đối tượng: số chưa trừ vào hoá đơn là tiền ứng trước của hợp đồng">
              <span>Hợp đồng</span>
              <ContractCombo partnerId={head.partner_id} value={head.contract_id} onChange={(v) => setHead((h) => ({ ...h, contract_id: v }))} />
            </label>
          )}
          {['PC', 'BN', 'PK'].includes(props.type) && moduleOn('maintenance') && (
            <label className="fld" title="Chi phí bảo trì thiết bị (thuê ngoài, chi phí khác) theo lệnh bảo trì: dòng phải ghi Nợ TK tập hợp của lệnh">
              <span>Lệnh bảo trì</span>
              <MaintenanceOrderCombo value={head.maintenance_order_id} onChange={(v) => setHead((h) => ({ ...h, maintenance_order_id: v }))} />
            </label>
          )}
          {def.side !== 'none' && !def.bank && (
            <label className="fld">
              <span>{def.side === 'debit' ? 'TK Nợ (tiền)' : 'TK Có (tiền)'}</span>
              <Combo value={head.header_account} options={cashAccountOpts} onChange={(v) => setHead({ ...head, header_account: v })} showValue />
            </label>
          )}
          <label className="fld">
            <span>Kèm theo (chứng từ gốc)</span>
            <input className="inp num" type="number" min={0} value={head.attachments_count ?? 0} onChange={(e) => setHead({ ...head, attachments_count: Number(e.target.value) })} />
          </label>
        </div>

        <div className="voucher-side">
          <label className="fld">
            <span>Số chứng từ</span>
            <input className="inp" value={head.voucher_no} placeholder={nextNo ? `${nextNo} (tự cấp)` : 'Tự cấp khi lưu'} onChange={(e) => setHead({ ...head, voucher_no: e.target.value })} />
          </label>
          <label className="fld">
            <span>Ngày chứng từ</span>
            <DateInput
              value={head.voucher_date}
              onChange={(v) => setHead((h) => ({ ...h, voucher_date: v, posting_date: h.posting_date === h.voucher_date ? v : h.posting_date }))}
            />
          </label>
          <label className="fld">
            <span>Ngày hạch toán</span>
            <DateInput value={head.posting_date} onChange={(v) => setHead({ ...head, posting_date: v })} />
          </label>
          {dueLabel && (
            <label className="fld" title={dueLabel === 'Hạn hoàn ứng' ? 'Trống = ngày chứng từ + số ngày hoàn ứng mặc định (Tuỳ chọn đơn vị)'
              : dueLabel === 'Hạn giao hàng / hoá đơn' ? 'Phần trả trước chưa nhận hoá đơn: quá hạn này thì nhắc nhà cung cấp giao hàng / xuất hoá đơn. Trống = ngày chứng từ + số ngày trả trước (Tuỳ chọn đơn vị)'
                : 'Trống = ngày chứng từ + số ngày được nợ của đối tượng'}>
              <span>{dueLabel}</span>
              <DateInput value={head.due_date} onChange={(v) => setHead({ ...head, due_date: v })} />
            </label>
          )}
          <div className="row2">
            <label className="fld">
              <span>Loại tiền</span>
              <Combo value={head.currency} options={currencyOpts} onChange={(v) => { setRateTouched(false); setHead({ ...head, currency: v ?? 'VND' }); }} showValue dropdownWidth={220} />
            </label>
            <label className="fld">
              <span>{goldUnit != null ? `Giá vàng (đ/${goldUnit})` : 'Tỷ giá'}</span>
              <MoneyInput value={head.exchange_rate} decimals={2} disabled={!isForeign} onChange={(v) => { setRateTouched(true); setHead({ ...head, exchange_rate: v }); }} />
            </label>
          </div>
        </div>
      </div>

      <div className="lines">
        <table className="lines-table">
          <thead>
            <tr>
              <th style={{ width: 36 }}>#</th>
              {showDebit && <th style={{ width: 120 }}>TK Nợ</th>}
              {showCredit && <th style={{ width: 120 }}>TK Có</th>}
              <th style={{ width: 150 }} className="num">{goldUnit != null ? `Khối lượng (${goldUnit})` : `Số tiền${isForeign ? ` (${head.currency})` : ''}`}</th>
              {isForeign && <th style={{ width: 130 }} className="num">Quy đổi VND</th>}
              <th>Diễn giải</th>
              <th style={{ width: 190 }}>Đối tượng</th>
              <th style={{ width: 150 }}>Vụ việc</th>
              {showStat && <th style={{ width: 160 }}>Mã thống kê</th>}
              <th style={{ width: 36 }} />
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => (
              <Fragment key={i}>
              <tr className={vatOf(l) ? 'has-sub' : undefined}>
                <td className="muted center">{i + 1}</td>
                {showDebit && (
                  <td>
                    <Combo value={l.debit_account} options={accountOpts} onChange={(v) => setLine(i, { debit_account: v })} showValue dropdownWidth={420} />
                    <div className="acc-hint">{accName(l.debit_account)}</div>
                  </td>
                )}
                {showCredit && (
                  <td>
                    <Combo value={l.credit_account} options={accountOpts} onChange={(v) => setLine(i, { credit_account: v })} showValue dropdownWidth={420} />
                    <div className="acc-hint">{accName(l.credit_account)}</div>
                  </td>
                )}
                <td>
                  <MoneyInput value={l.amount} decimals={decimals} onChange={(v) => setLine(i, { amount: v })} />
                </td>
                {isForeign && <td className="num muted">{fmtMoney(Math.round((l.amount ?? 0) * rate))}</td>}
                <td>
                  <input className="inp" value={l.description ?? ''} placeholder={head.description || 'Diễn giải'} onChange={(e) => setLine(i, { description: e.target.value })} />
                </td>
                <td>
                  <Combo value={l.partner_id ? String(l.partner_id) : null} options={partnerOpts} onChange={(v) => setLine(i, { partner_id: v ? Number(v) : null })} placeholder={head.partner_id ? 'Theo đầu phiếu' : ''} allowClear dropdownWidth={420} />
                </td>
                <td>
                  <Combo value={l.job_id ? String(l.job_id) : null} options={jobOpts} onChange={(v) => setLine(i, { job_id: v ? Number(v) : null })} allowClear dropdownWidth={360} />
                  {expenseOf(l) && (
                    <div className="loan-inline">
                      <Combo value={l.expense_item_id ? String(l.expense_item_id) : null} options={expenseOpts} placeholder="Khoản mục phí" onChange={(v) => setLine(i, { expense_item_id: v ? Number(v) : null })} allowClear dropdownWidth={360} />
                    </div>
                  )}
                  {loanOf(l) && (
                    <div className="loan-inline">
                      <Combo value={l.loan_id ? String(l.loan_id) : null} options={lendOf(l) ? lendOpts : loanOpts} placeholder={lendOf(l) ? 'Khế ước cho vay' : 'Khế ước vay'} onChange={(v) => setLine(i, { loan_id: v ? Number(v) : null })} allowClear dropdownWidth={360} />
                    </div>
                  )}
                </td>
                {showStat && (
                  <td>
                    <Combo value={l.stat_code_id ? String(l.stat_code_id) : null} options={statOpts} onChange={(v) => setLine(i, { stat_code_id: v ? Number(v) : null })} allowClear dropdownWidth={360} />
                  </td>
                )}
                <td>
                  <button className="icon-btn" title="Xoá dòng" disabled={lines.length === 1} onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}>
                    <Trash2 size={15} />
                  </button>
                </td>
              </tr>
              {/* Dòng thuế GTGT ghi tay: thuế suất, giá trị chưa thuế, hoá đơn riêng của dòng — cho bảng kê, tờ khai. */}
              {vatOf(l) && (
                <tr className="sub-row">
                  <td />
                  <td colSpan={colCount - 1}>
                    <div className="vat-sub">
                      <div className="vat-inline">
                        <label>
                          Thuế suất
                          <select className="inp" value={l.vat_rate ?? ''} aria-label="Thuế suất"
                            onChange={(e) => {
                              const r = e.target.value === '' ? null : Number(e.target.value);
                              // Gợi ý giá trị chưa thuế từ tiền thuế khi chưa nhập.
                              setLine(i, { vat_rate: r, vat_base: l.vat_base ?? (r && l.amount ? Math.round((l.amount * 100) / r * 100) / 100 : null) });
                            }}>
                            <option value="">—</option>
                            {[0, 5, 8, 10].map((r) => <option key={r} value={r}>{r}%</option>)}
                          </select>
                        </label>
                        <label>
                          Giá trị chưa thuế
                          <MoneyInput value={l.vat_base ?? null} decimals={decimals} onChange={(v) => setLine(i, { vat_base: v })} />
                        </label>
                      </div>
                      <LineInvoiceInputs value={l} side={debitOf(l).startsWith('133') ? 'in' : 'out'} onChange={(p) => setLine(i, p)} />
                    </div>
                  </td>
                </tr>
              )}
              </Fragment>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <td colSpan={1 + (showDebit ? 1 : 0) + (showCredit ? 1 : 0)}>
                <button className="btn btn-sm" onClick={() => setLines((ls) => [...ls, { ...emptyLine(), debit_account: ls[ls.length - 1]?.debit_account ?? null, credit_account: ls[ls.length - 1]?.credit_account ?? null }])}>
                  <Plus size={14} /> Thêm dòng
                </button>
              </td>
              <td className="num"><b>{fmtMoney(total, decimals)}</b></td>
              {isForeign && <td className="num"><b>{fmtMoney(totalVnd)}</b></td>}
              <td colSpan={4} className="muted small">{total > 0 && 'Bằng chữ: ' + (goldUnit != null ? amountInWords(totalVnd, 'VND') : amountInWords(total, head.currency))}</td>
            </tr>
          </tfoot>
        </table>
        {isForeign && bookRate && (
          <div className="muted small" style={{ marginTop: 6 }}>
            Đơn vị dùng tỷ giá ghi sổ: khi lưu, dòng chi tiền ngoại tệ (bình quân di động), thu hồi phải thu, trả nợ phải trả (đích danh theo đối tượng) quy đổi theo tỷ giá ghi sổ;
            chênh lệch với tỷ giá chứng từ tự thêm dòng lãi 515 / lỗ 635.
            {can('voucher.post') && (
              <label className="fld-check" style={{ marginTop: 4 }}>
                <input type="checkbox" checked={recalcAfter} onChange={(e) => setRecalcAfter(e.target.checked)} /> Sau khi lưu, tính lại tỷ giá ghi sổ các chứng từ
                ngoại tệ từ ngày hạch toán này (chứng từ có ngày cũ làm đổi số dư của các chứng từ sau)
              </label>
            )}
          </div>
        )}
      </div>
      <ApprovalPanel voucherId={props.id} />
      <AttachmentPanel voucherId={props.id} pending={newFiles} onPending={setNewFiles} onChanged={() => props.id !== null && props.onSaved(props.id)} />
    </Dialog>
  );
}
