import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ArrowLeftRight, FileText, Mail, Play, Printer, RefreshCw, ShieldPlus } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, openPdf, post } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';
import { MailTemplateDialog, mailKindOf } from '../reports/MailTemplateDialog';
import { DebtAccountPick, useDebtAccount } from '../../components/DebtAccountPick';
import { ExportOnly } from '../../components/ExportOnly';

/** Nhóm đối tượng cho ô lọc. */
export function usePartnerGroups() {
  const [groups, setGroups] = useState<{ id: number; code: string; name: string }[]>([]);
  useEffect(() => {
    get<{ id: number; code: string; name: string }[]>('/partner-groups').then(setGroups, () => setGroups([]));
  }, []);
  return groups;
}

export function GroupFilter({ value, onChange }: { value: number | null; onChange: (v: number | null) => void }) {
  const groups = usePartnerGroups();
  if (groups.length === 0) return null;
  return (
    <select className="inp tb-select" aria-label="Nhóm" value={value ?? ''} onChange={(e) => onChange(e.target.value ? Number(e.target.value) : null)}>
      <option value="">Mọi nhóm</option>
      {groups.map((g) => <option key={g.id} value={g.id}>{g.code} – {g.name}</option>)}
    </select>
  );
}

// ================================================================ Bù trừ công nợ

type Cand = { partner_id: number; code: string; name: string; ar: number; ap: number; ap_blocked: number; max: number };

export function OffsetScreen() {
  const [rows, setRows] = useState<Cand[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Cand | null>(null);
  const [form, setForm] = useState<Cand | null>(null);
  const ar = useDebtAccount('131');
  const ap = useDebtAccount('331');
  const load = async () => {
    setLoading(true);
    try {
      setRows(await get<Cand[]>('/ar/offset/candidates', { arAccount: ar.account, apAccount: ap.account }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    setSel(null);
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ar.account, ap.account]);
  const columns = useMemo<Column<Cand>[]>(() => [
    { key: 'code', title: 'Mã đối tượng', width: 120 },
    { key: 'name', title: 'Tên đối tượng', width: 300 },
    { key: 'ar', title: `Phải thu (${ar.account})`, type: 'money', width: 150, total: true },
    { key: 'ap', title: `Phải trả (${ap.account})`, type: 'money', width: 150, total: true },
    { key: 'max', title: 'Bù trừ được tối đa', type: 'money', width: 160, value: (r) => Number(r.max) },
    { key: 'ap_blocked', title: 'Phải trả đang bị chặn', type: 'money', width: 160, total: true },
  ], [ar.account, ap.account]);
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!sel || !can('voucher.post')} onClick={() => sel && setForm(sel)}><ArrowLeftRight size={14} /> Bù trừ</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <DebtAccountPick label="TK phải thu" of={ar} />
        <DebtAccountPick label="TK phải trả" of={ap} />
        <span className="toolbar-sep" />
        <span className="muted small">Đối tượng vừa nợ mình ({ar.account}) vừa là chủ nợ ({ap.account}): lập phiếu kế toán Nợ {ap.account} / Có {ar.account}, tự đối trừ vào hoá đơn còn lại hạn sớm nhất của cả hai bên.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.partner_id} loading={loading} selectedKey={sel?.partner_id ?? null} onSelect={setSel}
          onOpen={(r) => can('voucher.post') && setForm(r)} storageKey="ar-offset" exportName="Bu tru cong no" emptyText="Không có đối tượng vừa phải thu vừa phải trả" />
      </div>
      {form && <OffsetDialog cand={form} ar={ar.account} ap={ap.account} onClose={() => setForm(null)} onDone={() => { setForm(null); load(); }} />}
    </div>
  );
}

function OffsetDialog({ cand, ar, ap, onClose, onDone }: { cand: Cand; ar: string; ap: string; onClose: () => void; onDone: () => void }) {
  const max = Number(cand.max);
  const [amount, setAmount] = useState<number | null>(max);
  const [date, setDate] = useState<string | null>(isoToday());
  const [desc, setDesc] = useState('');
  const [err, setErr] = useState('');
  async function go() {
    try {
      const r = await post<{ voucher_no: string; settled: number }>('/ar/offset', { partner_id: cand.partner_id, amount: amount ?? 0, date, description: desc.trim() || null, ar_account: ar, ap_account: ap });
      toast(`Đã lập ${r.voucher_no}, đối trừ ${fmtMoney(r.settled)} vào hoá đơn hai bên.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`Bù trừ công nợ — ${cand.code} · ${cand.name}`} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Tối đa {fmtMoney(max)}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Số bù trừ</span><MoneyInput value={amount} onChange={setAmount} /></label>
        <label className="fld"><span>Ngày</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span3"><span>Diễn giải</span><input className="inp" value={desc} placeholder={`Bù trừ công nợ ${cand.code}`} onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      <p className="muted small">Phải thu {fmtMoney(cand.ar)} · phải trả {fmtMoney(cand.ap)} → sau bù trừ còn phải thu {fmtMoney(Number(cand.ar) - (amount ?? 0))}, phải trả {fmtMoney(Number(cand.ap) - (amount ?? 0))}.{Number(cand.ap_blocked) > 0 && <> Không tính {fmtMoney(cand.ap_blocked)} thuộc hoá đơn mua đang bị chặn thanh toán.</>}</p>
    </Dialog>
  );
}

// ================================================================ Dự phòng nợ phải thu khó đòi

type PDoc = { partner_id: number; partner_code: string; partner_name: string; doc_no: string; due_date: string; remaining: number; days_overdue: number; band: string; rate: number; provision: number };
type Plan = { date: string; account: string; required: number; existing: number; difference: number; docs: PDoc[] };

export function ProvisionScreen() {
  const [date, setDate] = useState<string | null>(isoToday());
  const [plan, setPlan] = useState<Plan | null>(null);
  const [loading, setLoading] = useState(false);
  async function load() {
    if (!date) return;
    setLoading(true);
    try {
      setPlan(await get<Plan>('/ar/provision', { date }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  async function make() {
    if (!plan || plan.difference === 0) return;
    // Lập theo ngày của lần Tính đang hiện, không theo ô ngày vừa sửa mà chưa bấm Tính.
    const at = plan.date.slice(0, 10);
    const up = plan.difference > 0;
    if (!(await confirmDialog(<>{up ? 'Trích lập thêm' : 'Hoàn nhập'} dự phòng <b>{fmtMoney(Math.abs(plan.difference))}</b> ngày {fmtDate(at)}?<br />
      {up ? 'Nợ 6426 / Có 2293' : 'Nợ 2293 / Có 6426'}</>, { okText: up ? 'Trích lập' : 'Hoàn nhập' }))) return;
    try {
      const r = await post<{ id: number; voucher_no: string }>('/ar/provision', { date: at });
      toast(`Đã lập ${r.voucher_no}.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const columns = useMemo<Column<PDoc>[]>(() => [
    { key: 'partner_code', title: 'Mã khách', width: 100 },
    { key: 'partner_name', title: 'Tên khách hàng', width: 230 },
    { key: 'doc_no', title: 'Hoá đơn', width: 170 },
    { key: 'due_date', title: 'Hạn thanh toán', type: 'date', width: 110 },
    { key: 'days_overdue', title: 'Quá hạn (ngày)', type: 'number', width: 105 },
    { key: 'band', title: 'Thời gian quá hạn', width: 170 },
    { key: 'remaining', title: 'Còn nợ', type: 'money', width: 140, total: true },
    { key: 'rate', title: 'Tỷ lệ %', type: 'number', width: 80 },
    { key: 'provision', title: 'Dự phòng cần có', type: 'money', width: 145, total: true },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <button className="btn" onClick={load} disabled={loading}><Play size={14} /> Tính</button>
        <button className="btn btn-primary" disabled={!plan || plan.difference === 0 || !can('voucher.post')} onClick={make}><ShieldPlus size={14} />
          {plan && plan.difference < 0 ? ' Hoàn nhập dự phòng' : ' Lập bút toán trích lập'}</button>
      </div>
      <div className="split-fill">
        {plan && (
          <div className={'check-strip ' + (plan.difference === 0 ? 'ok' : 'warn')}>
            <span>Dự phòng cần có <b>{fmtMoney(plan.required)}</b></span>
            <span>Số dư TK {plan.account} <b>{fmtMoney(plan.existing)}</b></span>
            <span>{plan.difference > 0 ? 'Cần trích thêm' : plan.difference < 0 ? 'Cần hoàn nhập' : 'Không chênh lệch'} <b>{fmtMoney(Math.abs(plan.difference))}</b></span>
            <span className="muted">Mức trích theo TT48/2019: quá hạn 6 tháng–dưới 1 năm 30%, 1–dưới 2 năm 50%, 2–dưới 3 năm 70%, từ 3 năm 100%.</span>
          </div>
        )}
        <DataGrid rows={plan?.docs ?? []} columns={columns} rowKey={(r) => `${r.partner_id}-${r.doc_no}`} totalsOnTop loading={loading}
          storageKey="ar-provision" exportName={`Du phong phai thu ${date}`} emptyText="Không có khoản quá hạn từ 6 tháng" />
      </div>
    </div>
  );
}

// ================================================================ Biên bản đối chiếu công nợ (hàng loạt)

type BalRow = { partner_id: number | null; partner_code: string | null; partner_name: string; group_name: string | null; closing_debit: number; closing_credit: number; period_debit: number; period_credit: number };
type SendResult = { partner_id: number; code: string; status: 'sent' | 'skipped' | 'failed'; message: string };
const PRINT_MAX = 300;
const SEND_MAX = 200;
const chunk = <T,>(a: T[], n: number) => Array.from({ length: Math.ceil(a.length / n) }, (_, i) => a.slice(i * n, i * n + n));

export function ConfirmationScreen({ account: defAccount }: { account: string }) {
  const [params, setParams] = useState<Range & { account: string; groupId: number | null }>({ ...presetRange('year'), account: defAccount, groupId: null });
  // Điều kiện của lần Xem đang hiện trên lưới: in / gửi theo đúng số đang thấy, không theo ô lọc vừa sửa mà chưa bấm Xem.
  const [shown, setShown] = useState(params);
  const { data, loading, ranAt, run } = useReport(async () => {
    const d = await get<BalRow[]>('/reports/partner-balances', { account: params.account, from: params.from, to: params.to, groupId: params.groupId ?? undefined });
    setShown(params);
    // Đối tượng đã chọn mà không còn trong kết quả mới: bỏ chọn (tránh gửi thư cho người không còn hiện trên lưới).
    const ids = new Set(d.map((r) => r.partner_id));
    setPick((p) => new Set([...p].filter((x) => ids.has(x))));
    return d;
  });
  const [pick, setPick] = useState<Set<number>>(new Set());
  const visible = useRef<BalRow[]>([]);
  const onFiltered = useCallback((r: BalRow[]) => { visible.current = r; }, []);
  const [result, setResult] = useState<SendResult[] | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const rows = useMemo(() => (data ?? []).filter((r) => r.partner_id), [data]);
  const ids = [...pick];
  // Máy chủ nhận tối đa PRINT_MAX đối tượng một tệp in, SEND_MAX một lần gửi: chọn nhiều hơn thì in theo từng phần, gửi tự chia lô.
  const [parts, setParts] = useState<number[][] | null>(null);
  async function printIds(part: number[], no?: number) {
    const q = new URLSearchParams({ account: shown.account, from: shown.from ?? '', to: shown.to ?? '', partnerIds: part.join(',') });
    await openPdf(`/reports/debt-confirmation/pdf-batch?${q}`, `doi-chieu-cong-no${no ? '-' + no : ''}.pdf`).catch((e) => toast(errorText(e), 'error'));
  }
  async function print() {
    if (ids.length <= PRINT_MAX) return printIds(ids);
    setParts(chunk(ids, PRINT_MAX));
  }
  async function send() {
    if (!(await confirmDialog(<>Gửi biên bản đối chiếu TK <b>{shown.account}</b> từ {fmtDate(shown.from)} đến {fmtDate(shown.to)} cho <b>{ids.length}</b> đối tượng qua email (đối tượng chưa có email sẽ bỏ qua)?</>, { okText: 'Gửi' }))) return;
    setBusy(true);
    try {
      const all: SendResult[] = [];
      for (const part of chunk(ids, SEND_MAX))
        all.push(...await post<SendResult[]>('/ar/confirmations/send', { account: shown.account, from: shown.from, to: shown.to, partner_ids: part }));
      setResult(all);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const columns = useMemo<Column<BalRow>[]>(() => [
    { key: 'pick', title: '', width: 36, align: 'center', render: (r) => (
      <input type="checkbox" aria-label="Chọn khách hàng" checked={pick.has(r.partner_id!)} onChange={(e) => { const s = new Set(pick); if (e.target.checked) s.add(r.partner_id!); else s.delete(r.partner_id!); setPick(s); }} />
    ) },
    { key: 'partner_code', title: 'Mã đối tượng', width: 110 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 260 },
    { key: 'group_name', title: 'Nhóm', width: 130 },
    { key: 'period_debit', title: 'Phát sinh Nợ', type: 'money', width: 130, total: true },
    { key: 'period_credit', title: 'Phát sinh Có', type: 'money', width: 130, total: true },
    { key: 'closing_debit', title: 'Dư Nợ cuối kỳ', type: 'money', width: 135, total: true },
    { key: 'closing_credit', title: 'Dư Có cuối kỳ', type: 'money', width: 135, total: true },
  ], [pick]);
  return (
    <ReportFrame screenKey={`confirm.${defAccount}`} params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <label className="tb-field">Tài khoản <input className="inp w-80" value={params.account} onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>
        <GroupFilter value={params.groupId} onChange={(v) => setParams({ ...params, groupId: v })} />
      </>}
      actions={<>
        <button className="btn" disabled={ids.length === 0} onClick={() => setPick(new Set())}>Bỏ chọn</button>
        <button className="btn" disabled={rows.length === 0} title="Chọn mọi đối tượng đang hiện (theo ô lọc của lưới)" onClick={() => setPick(new Set(visible.current.map((r) => r.partner_id!)))}>Chọn tất cả</button>
        <ExportOnly><button className="btn" disabled={ids.length === 0} onClick={print}><Printer size={14} /> In {ids.length || ''}</button></ExportOnly>
        <button className="btn btn-primary" disabled={ids.length === 0 || busy || !can('voucher.post')} onClick={send}><Mail size={14} /> Gửi email</button>
      </>}>
      <div className="report-head"><h2>BIÊN BẢN ĐỐI CHIẾU CÔNG NỢ</h2><div className="muted">TK {shown.account} · từ {fmtDate(shown.from)} đến {fmtDate(shown.to)} · chọn đối tượng rồi in một tệp PDF hoặc gửi email kèm biên bản</div></div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.partner_id!} totalsOnTop loading={loading} onFilteredChange={onFiltered}
        onOpen={(r) => drillTo(defAccount.startsWith('33') ? 'ap/ledger' : 'ar/ledger', { account: shown.account, partner_id: r.partner_id, from: shown.from, to: shown.to })}
        storageKey={`confirm.${defAccount}`} exportName="Doi chieu cong no" emptyText="Không có công nợ trong kỳ" />
      {parts && (
        <Dialog title="In biên bản đối chiếu theo từng phần" onClose={() => setParts(null)} width={520}>
          <p>Đang chọn <b>{ids.length}</b> đối tượng; mỗi tệp in tối đa {PRINT_MAX} đối tượng. Bấm in lần lượt từng phần:</p>
          <div className="row gap" style={{ flexWrap: 'wrap' }}>
            {parts.map((part, i) => (
              <button key={i} className="btn" onClick={() => printIds(part, i + 1)}><Printer size={14} /> Phần {i + 1} ({i * PRINT_MAX + 1}–{i * PRINT_MAX + part.length})</button>
            ))}
          </div>
        </Dialog>
      )}
      {result && (
        <Dialog title="Kết quả gửi biên bản đối chiếu" onClose={() => setResult(null)} width={640}>
          <table className="plain-table">
            <thead><tr><th>Đối tượng</th><th>Kết quả</th><th>Ghi chú</th></tr></thead>
            <tbody>{result.map((x) => (
              <tr key={x.partner_id}><td>{x.code}</td><td className={x.status === 'sent' ? 'text-ok' : x.status === 'failed' ? 'text-err' : 'muted'}>
                {x.status === 'sent' ? 'Đã gửi' : x.status === 'failed' ? 'Lỗi' : 'Bỏ qua'}</td><td>{x.message}</td></tr>
            ))}</tbody>
          </table>
        </Dialog>
      )}
    </ReportFrame>
  );
}

// ================================================================ Thư nhắc nợ đã gửi

type Rem = { id: number; account: string; partner_code: string; partner_name: string; to_address: string; overdue_amount: number; invoices: number; status: string; error: string | null; sent_at: string; sent_by_name: string };

/** TK của thư nhắc: phải thu quá hạn (theo mẫu thư), trả trước nhà cung cấp, tạm ứng (thư cố định). */
const REMINDER_ACCOUNTS: [string, string][] = [
  ['131', '131 — Phải thu khách hàng'], ['136', '136 — Phải thu nội bộ'], ['138', '138 — Phải thu khác'],
  ['331', '331 — Trả trước nhà cung cấp'], ['141', '141 — Tạm ứng'],
];

type PromiseRow = { id: number; partner_code: string; partner_name: string; promised_date: string; amount: number; note: string | null; status: 'open' | 'kept' | 'broken' | 'cancelled'; received: number | null;
  created_at: string; created_by_name: string | null };
const PROMISE: Record<PromiseRow['status'], string> = { open: 'Đang chờ', kept: 'Đã trả đủ', broken: 'Không trả đủ', cancelled: 'Đã huỷ' };

/** Lời hẹn trả nợ của khách (254): ghi từ agent Thu hồi công nợ, đến ngày agent so với tiền đã thu. */
function PromiseList() {
  const [rows, setRows] = useState<PromiseRow[]>([]);
  const [loading, setLoading] = useState(true);
  const load = () => get<PromiseRow[]>('/debt-promises').then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  useEffect(() => { void load(); }, []);
  async function cancel(r: PromiseRow) {
    if (!(await confirmDialog(`Huỷ lời hẹn trả ${fmtMoney(r.amount)} ngày ${fmtDate(r.promised_date)} của ${r.partner_name}?`))) return;
    try {
      await post(`/debt-promises/${r.id}/cancel`, {});
      void load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const columns = useMemo<Column<PromiseRow>[]>(() => [
    { key: 'partner_code', title: 'Mã khách', width: 100 },
    { key: 'partner_name', title: 'Tên khách', width: 260 },
    { key: 'promised_date', title: 'Hẹn trả ngày', type: 'date', width: 110 },
    { key: 'amount', title: 'Số tiền hẹn', type: 'money', width: 130, total: true },
    { key: 'status', title: 'Tình trạng', width: 120, value: (r) => PROMISE[r.status], cellClass: (r) => (r.status === 'broken' ? 'text-err' : undefined) },
    { key: 'received', title: 'Đã nhận', type: 'money', width: 130, total: true },
    { key: 'note', title: 'Ghi chú', width: 260 },
    { key: 'created_by_name', title: 'Người ghi', width: 150 },
    { key: 'created_at', title: 'Ghi lúc', width: 140, value: (r) => fmtDateTime(r.created_at) },
  ], []);
  return (
    <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} rowClass={(r) => (r.status === 'broken' ? 'row-overdue' : undefined)} storageKey="debt-promises" exportName="Loi hen tra no"
      rowMenu={(r) => [{ label: 'Huỷ lời hẹn', onClick: () => void cancel(r), disabled: r.status !== 'open' || !can('voucher.edit') }]} emptyText="Chưa có lời hẹn trả nợ nào" />
  );
}

export function ReminderLogScreen() {
  const [view, setView] = useState<'mail' | 'promise'>('mail');
  const [account, setAccount] = useState('131');
  const [rows, setRows] = useState<Rem[]>([]);
  const [tpl, setTpl] = useState(false);
  const [loading, setLoading] = useState(false);
  const load = async () => {
    setLoading(true);
    try {
      setRows(await get<Rem[]>('/debt-reminders', { account }));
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
  async function runNow() {
    try {
      const r = await post<{ sent: number }>('/debt-reminders/run', {});
      toast(`Đã gửi ${r.sent} thư nhắc (phải thu, phải thu khác, trả trước, tạm ứng — theo cấu hình thư điện tử).`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const columns = useMemo<Column<Rem>[]>(() => [
    { key: 'sent_at', title: 'Lúc', width: 140, value: (r) => fmtDateTime(r.sent_at) },
    { key: 'account', title: 'TK', width: 60 },
    { key: 'partner_code', title: 'Mã đối tượng', width: 100 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 240 },
    { key: 'to_address', title: 'Gửi tới', width: 200 },
    { key: 'invoices', title: 'Số khoản quá hạn', type: 'number', width: 120 },
    { key: 'overdue_amount', title: 'Số quá hạn', type: 'money', width: 140, total: true },
    { key: 'sent_by_name', title: 'Người gửi', width: 130 },
    { key: 'status', title: 'Kết quả', width: 260, value: (r) => (r.status === 'sent' ? 'Đã gửi' : `Lỗi: ${r.error ?? ''}`) },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="reminder-view">
          <button className={view === 'mail' ? 'on' : ''} onClick={() => setView('mail')}>Thư đã gửi</button>
          <button className={view === 'promise' ? 'on' : ''} onClick={() => setView('promise')}>Lời hẹn trả nợ</button>
        </div>
        <label className="tb-field">Tài khoản <select className="inp" value={account} disabled={view === 'promise'} onChange={(e) => setAccount(e.target.value)}>
          {REMINDER_ACCOUNTS.map(([v, t]) => <option key={v} value={v}>{t}</option>)}</select></label>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        {can('sys.admin') && <button className="btn btn-primary" onClick={runNow}><Mail size={14} /> Chạy nhắc nợ tự động ngay</button>}
        <button className="btn" onClick={() => setTpl(true)}><FileText size={14} /> Mẫu thư nhắc</button>
        <span className="toolbar-sep" />
        <span className="muted small">Gửi tay ở Tuổi nợ phải thu / phải thu khác / phải trả (chuột phải một đối tượng). Tự động: bật ở Hệ thống › Cấu hình thư điện tử.</span>
      </div>
      <div className="split-fill">
        {view === 'promise' ? <PromiseList /> : <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading}
          rowClass={(r) => (r.status !== 'sent' ? 'row-overdue' : undefined)} storageKey="debt-reminders" exportName="Thu nhac no" emptyText="Chưa gửi thư nhắc nợ nào" />}
      </div>
      {tpl && <MailTemplateDialog initialKind={account === '141' ? undefined : mailKindOf(account)} onClose={() => setTpl(false)} />}
    </div>
  );
}

