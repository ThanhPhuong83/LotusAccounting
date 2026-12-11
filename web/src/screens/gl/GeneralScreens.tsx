import { useEffect, useMemo, useState } from 'react';
import { ArrowDown01, BookCheck, RotateCcw, Search } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { promptFxBookRecalc } from '../system/FxBookRecalcDialog';
import { openTradeVoucher } from '../trade/tradeTypes';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

function openVoucher(type: string | null | undefined, id: number | null | undefined) {
  if (!id || !type) return;
  try {
    if (!openTradeVoucher(type, id)) printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

// ================================================================ Chuyển các giao dịch vào sổ cái (ghi sổ hàng loạt)

type Draft = {
  id: number; voucher_type: string; voucher_no: string; voucher_date: string; posting_date: string; description: string | null;
  partner_name: string | null; total_amount_vnd: number; is_trade: boolean; created_by_name: string | null;
};

export function PostBatchScreen() {
  const [range, setRange] = useState<Range>(presetRange('month'));
  const [rows, setRows] = useState<Draft[]>([]);
  const [loading, setLoading] = useState(false);
  const [pick, setPick] = useState<Set<number>>(new Set());
  const [result, setResult] = useState<Record<number, string>>({});
  const [busy, setBusy] = useState(false);
  const load = async () => {
    setLoading(true);
    try {
      const r = await get<Draft[]>('/vouchers/drafts', range);
      setRows(r);
      setPick(new Set(r.map((x) => x.id)));
      setResult({});
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  async function postAll() {
    setBusy(true);
    const res: Record<number, string> = {};
    let ok = 0;
    // Ghi sổ theo ngày (đúng thứ tự giá vốn), từng chứng từ — lỗi chứng từ nào ghi lại lý do, chứng từ khác vẫn ghi tiếp.
    for (const d of rows.filter((x) => pick.has(x.id))) {
      try {
        await post(`/${d.is_trade ? 'trade-vouchers' : 'vouchers'}/${d.id}/post`, {});
        res[d.id] = 'Đã ghi sổ';
        ok++;
      } catch (e) {
        res[d.id] = errorText(e);
      }
      setResult({ ...res });
    }
    setBusy(false);
    toast(`Đã ghi sổ ${ok} / ${Object.keys(res).length} chứng từ.`, ok === Object.keys(res).length ? undefined : 'error');
    if (ok > 0) promptFxBookRecalc();
  }
  const columns = useMemo<Column<Draft>[]>(() => [
    { key: 'pick', title: '', width: 36, align: 'center', render: (r) => (
      <input type="checkbox" checked={pick.has(r.id)} disabled={busy || result[r.id] === 'Đã ghi sổ'}
        onChange={(e) => { const s = new Set(pick); if (e.target.checked) s.add(r.id); else s.delete(r.id); setPick(s); }} />
    ) },
    { key: 'posting_date', title: 'Ngày hạch toán', type: 'date', width: 105 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'voucher_type', title: 'Loại', width: 60, align: 'center' },
    { key: 'partner_name', title: 'Đối tượng', width: 200 },
    { key: 'description', title: 'Diễn giải', width: 260 },
    { key: 'total_amount_vnd', title: 'Số tiền', type: 'money', width: 130, total: true },
    { key: 'created_by_name', title: 'Người lập', width: 120 },
    { key: 'result', title: 'Kết quả', width: 320, value: (r) => result[r.id] ?? '' },
  ], [pick, result, busy]);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Từ <DateInput value={range.from} onChange={(v) => setRange({ ...range, from: v })} /></label>
        <label className="tb-field">đến <DateInput value={range.to} onChange={(v) => setRange({ ...range, to: v })} /></label>
        <button className="btn" onClick={load} disabled={loading || busy}><Search size={14} /> Tìm chứng từ nháp</button>
        <button className="btn btn-primary" disabled={busy || pick.size === 0 || !can('voucher.post')} onClick={postAll}><BookCheck size={14} /> Ghi sổ {pick.size} chứng từ</button>
        <span className="toolbar-sep" />
        <span className="muted small">Chứng từ nháp (thu, chi, phiếu kế toán, mua, bán, kho) chuyển vào sổ cái theo thứ tự ngày hạch toán; chứng từ lỗi giữ nháp và ghi lý do.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => openVoucher(r.voucher_type, r.id)}
          rowClass={(r) => (result[r.id] && result[r.id] !== 'Đã ghi sổ' ? 'row-overdue' : undefined)}
          storageKey="post-batch" exportName="Chung tu chua ghi so" emptyText="Không có chứng từ nháp trong khoảng ngày" />
      </div>
    </div>
  );
}

// ================================================================ Bút toán huỷ

type Rev = { id: number; voucher_no: string; voucher_date: string; description: string | null; total_amount_vnd: number; original_id: number; original_no: string; original_type: string; original_date: string; created_by_name: string | null };
type Cand = { id: number; voucher_type: string; voucher_no: string; voucher_date: string; description: string | null; total_amount_vnd: number; partner_name: string | null };

export function ReversalScreen() {
  const [params, setParams] = useState<Range>(presetRange('year'));
  const { data, loading, ranAt, run } = useReport(() => get<Rev[]>('/vouchers/reversals', params));
  const [open, setOpen] = useState(false);
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<Rev>[]>(() => [
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 95 },
    { key: 'voucher_no', title: 'Bút toán huỷ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'original_no', title: 'Huỷ chứng từ', width: 120 },
    { key: 'original_date', title: 'Ngày chứng từ gốc', type: 'date', width: 120 },
    { key: 'description', title: 'Diễn giải', width: 320 },
    { key: 'total_amount_vnd', title: 'Số tiền', type: 'money', width: 130, total: true },
    { key: 'created_by_name', title: 'Người lập', width: 130 },
  ], []);
  return (
    <ReportFrame screenKey="gl/reversals" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      actions={<button className="btn" disabled={!can('voucher.post')} onClick={() => setOpen(true)}><RotateCcw size={14} /> Lập bút toán huỷ</button>}>
      <div className="report-head"><h2>BÚT TOÁN HUỶ</h2><div className="muted">Phiếu kế toán ghi ngược Nợ / Có của chứng từ đã ghi sổ — chứng từ gốc giữ nguyên để đối chiếu</div></div>
      <DataGrid rows={data ?? []} columns={columns} rowKey={(r) => r.id} loading={loading} totalsOnTop onOpen={(r) => printVoucher(r.id)}
        storageKey="reversals" exportName="But toan huy" emptyText="Chưa có bút toán huỷ" />
      {open && <ReverseDialog onClose={() => setOpen(false)} onDone={() => { setOpen(false); run(); }} />}
    </ReportFrame>
  );
}

function ReverseDialog({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const [q, setQ] = useState('');
  const [list, setList] = useState<Cand[]>([]);
  const [sel, setSel] = useState<Cand | null>(null);
  const [date, setDate] = useState<string | null>(isoToday());
  const [desc, setDesc] = useState('');
  const [err, setErr] = useState('');
  async function find() {
    try {
      setList(await get<Cand[]>('/vouchers/reversible', { q }));
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function go() {
    if (!sel || !date) return;
    try {
      const r = await post<{ voucher_no: string }>(`/vouchers/${sel.id}/reverse`, { date, description: desc.trim() || null });
      toast(`Đã lập bút toán huỷ ${r.voucher_no}.`);
      onDone();
      promptFxBookRecalc();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title="Lập bút toán huỷ" onClose={onClose} width={760}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{sel ? `Huỷ ${sel.voucher_no} — ${fmtMoney(sel.total_amount_vnd)}` : 'Chọn chứng từ cần huỷ'}</span>}
        <button className="btn" onClick={onClose}>Đóng</button><button className="btn btn-primary" disabled={!sel || !date} onClick={go}>Lập và ghi sổ</button></>}>
      <div className="toolbar" style={{ padding: 0, marginBottom: 6 }}>
        <input className="inp" style={{ width: 260 }} placeholder="Số chứng từ hoặc diễn giải" value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && find()} />
        <button className="btn" onClick={find}><Search size={14} /> Tìm</button>
        <label className="tb-field">Ngày huỷ <DateInput value={date} onChange={setDate} /></label>
      </div>
      <table className="plain-table">
        <thead><tr><th /><th>Số</th><th>Ngày</th><th>Đối tượng</th><th>Diễn giải</th><th className="num">Số tiền</th></tr></thead>
        <tbody>{list.map((c) => (
          <tr key={c.id} className={sel?.id === c.id ? 'is-sel' : ''} onClick={() => setSel(c)} style={{ cursor: 'pointer' }}>
            <td><input type="radio" checked={sel?.id === c.id} onChange={() => setSel(c)} /></td><td>{c.voucher_no}</td><td>{fmtDate(c.voucher_date)}</td>
            <td>{c.partner_name}</td><td>{c.description}</td><td className="num">{fmtMoney(c.total_amount_vnd)}</td>
          </tr>
        ))}
        {list.length === 0 && <tr><td colSpan={6} className="muted center pad">Gõ số chứng từ rồi bấm Tìm (phiếu thu, chi, báo nợ, báo có, phiếu kế toán đã ghi sổ).</td></tr>}</tbody>
      </table>
      <label className="fld" style={{ marginTop: 8 }}><span>Diễn giải (để trống = "Huỷ bút toán …")</span><input className="inp" value={desc} onChange={(e) => setDesc(e.target.value)} /></label>
    </Dialog>
  );
}

// ================================================================ Tổng hợp phát sinh theo đối tượng / vụ việc / tiểu khoản; số dư tài khoản

type SumRow = { key: string | null; code: string; name: string; level?: number; is_group?: boolean; opening_debit: number; opening_credit: number; debit: number; credit: number; closing_debit: number; closing_credit: number };

export function AccountSummaryScreen(props: { screenKey: string; title: string; groupBy: 'partner' | 'job' | 'account' | 'loan' | 'stat'; defaultAccount: string; requireAccount?: boolean; closingOnly?: boolean }) {
  const [params, setParams] = useState<Range & { account: string }>({ ...presetRange('year'), account: props.defaultAccount });
  // Mã thống kê: dạng cây — mã cha có mã con thành dòng nhóm (cộng cả mã con), dòng tổng cộng chỉ cộng dòng không phải nhóm.
  const tree = props.groupBy === 'stat';
  const { data, loading, ranAt, run } = useReport(() => get<SumRow[]>('/reports/account-summary', { ...params, groupBy: props.groupBy, ...(tree ? { tree: true } : {}) }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const label = { partner: 'Đối tượng', job: 'Vụ việc', account: 'Tài khoản', loan: 'Khế ước', stat: 'Mã thống kê' }[props.groupBy];
  const columns = useMemo<Column<SumRow>[]>(() => {
    const c: Column<SumRow>[] = [
      { key: 'code', title: props.groupBy === 'stat' ? label : `Mã ${label.toLowerCase()}`, width: 110,
        render: (r) => <span className={r.is_group ? 'b' : 'link'} style={r.level ? { paddingLeft: r.level * 14 } : undefined}>{r.code}</span> },
      { key: 'name', title: `Tên ${label.toLowerCase()}`, width: 280,
        render: (r) => <span className={r.is_group ? 'b' : undefined} style={r.level ? { paddingLeft: r.level * 14 } : undefined}>{r.name}</span> },
    ];
    if (!props.closingOnly) c.push(
      { key: 'opening_debit', title: 'Dư Nợ đầu kỳ', type: 'money', width: 130, total: true },
      { key: 'opening_credit', title: 'Dư Có đầu kỳ', type: 'money', width: 130, total: true },
      { key: 'debit', title: 'Phát sinh Nợ', type: 'money', width: 130, total: true },
      { key: 'credit', title: 'Phát sinh Có', type: 'money', width: 130, total: true },
    );
    c.push({ key: 'closing_debit', title: props.closingOnly ? 'Dư Nợ' : 'Dư Nợ cuối kỳ', type: 'money', width: 140, total: true },
      { key: 'closing_credit', title: props.closingOnly ? 'Dư Có' : 'Dư Có cuối kỳ', type: 'money', width: 140, total: true });
    for (const x of c) if (x.type === 'money') x.cellClass = (r) => (r.is_group ? 'b' : undefined);
    return c;
  }, [label, props.closingOnly]);
  const groupTotals = useMemo(() => {
    if (!tree || !data) return undefined;
    const t: Record<string, number> = {};
    for (const k of ['opening_debit', 'opening_credit', 'debit', 'credit', 'closing_debit', 'closing_credit'])
      t[k] = data.filter((r) => !r.is_group).reduce((s, r) => s + Number((r as Record<string, unknown>)[k] ?? 0), 0);
    return t;
  }, [tree, data]);
  function open(r: SumRow) {
    if (props.groupBy === 'account') drillTo('gl/account-ledger', { account: r.code, from: params.from, to: params.to });
    else if (props.groupBy === 'partner' && r.key) drillTo('gl/account-ledger', { account: params.account, partner_id: Number(r.key), from: params.from, to: params.to });
  }
  return (
    <ReportFrame screenKey={props.screenKey} params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<label className="tb-field">Tài khoản <input className="inp w-80" value={params.account} placeholder={props.requireAccount ? '' : 'tất cả'} onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>}>
      <div className="report-head">
        <h2>{props.title.toUpperCase()}</h2>
        <div className="muted">{params.account ? `Tài khoản ${params.account}` : 'Mọi tài khoản'} · {props.closingOnly ? `Tại ngày ${fmtDate(params.to)}` : `Từ ${fmtDate(params.from)} đến ${fmtDate(params.to)}`} · Bấm đúp xem sổ chi tiết</div>
      </div>
      <DataGrid rows={data ?? []} columns={columns} rowKey={(r) => r.key ?? '-'} totalsOnTop loading={loading} onOpen={open} externalTotals={groupTotals}
        storageKey={'acc-summary.' + props.screenKey} exportName={`${props.title} ${params.account} ${params.to}`} emptyText="Không có số liệu" />
    </ReportFrame>
  );
}

// ================================================================ Tổng hợp phát sinh theo tài khoản, tài khoản đối ứng

type ContraRow = { account: string; account_name: string | null; contra_account: string; contra_name: string | null; debit: number; credit: number; vouchers: number };

export function ContraSummaryScreen() {
  const [params, setParams] = useState<Range & { account: string }>({ ...presetRange('month'), account: '' });
  const { data, loading, ranAt, run } = useReport(() => get<ContraRow[]>('/reports/contra-summary', params));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<ContraRow>[]>(() => [
    { key: 'account', title: 'TK', width: 80 },
    { key: 'account_name', title: 'Tên tài khoản', width: 220 },
    { key: 'contra_account', title: 'TK đối ứng', width: 90 },
    { key: 'contra_name', title: 'Tên TK đối ứng', width: 220 },
    { key: 'debit', title: 'Phát sinh Nợ', type: 'money', width: 140, total: true },
    { key: 'credit', title: 'Phát sinh Có', type: 'money', width: 140, total: true },
    { key: 'vouchers', title: 'Số chứng từ', type: 'number', width: 100 },
  ], []);
  return (
    <ReportFrame screenKey="gl/contra-summary" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<label className="tb-field">Tài khoản <input className="inp w-80" value={params.account} placeholder="tất cả" onChange={(e) => setParams({ ...params, account: e.target.value.trim() })} /></label>}>
      <div className="report-head"><h2>TỔNG HỢP PHÁT SINH THEO TÀI KHOẢN, TÀI KHOẢN ĐỐI ỨNG</h2><div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · Bấm đúp xem bảng kê chứng từ</div></div>
      <DataGrid rows={data ?? []} columns={columns} rowKey={(r) => `${r.account}-${r.contra_account}`} totalsOnTop loading={loading}
        onOpen={(r) => drillTo('gl/register', { account: r.account, contra: r.contra_account, from: params.from, to: params.to })}
        storageKey="contra-summary" exportName={`Phat sinh TK doi ung ${params.from}_${params.to}`} emptyText="Không có phát sinh" />
    </ReportFrame>
  );
}

// ================================================================ Chứng từ ghi sổ + sổ đăng ký

type Ctgs = { no: string; seq: number; date: string; voucher_type: string; summary: string; total: number; vouchers: number; lines: { debit: string; credit: string; amount: number }[] };

export function CtgsScreen() {
  const [params, setParams] = useState<Range>(presetRange('month'));
  const { data, loading, ranAt, run } = useReport(() => get<Ctgs[]>('/reports/ctgs', params));
  const [sel, setSel] = useState<Ctgs | null>(null);
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<Ctgs>[]>(() => [
    { key: 'seq', title: 'STT', type: 'number', width: 60 },
    { key: 'no', title: 'Số CTGS', width: 120 },
    { key: 'date', title: 'Ngày', type: 'date', width: 95 },
    { key: 'summary', title: 'Trích yếu', width: 230 },
    { key: 'vouchers', title: 'Số CT gốc', type: 'number', width: 85 },
    { key: 'total', title: 'Số tiền', type: 'money', width: 150, total: true },
  ], []);
  type L = Ctgs['lines'][number];
  const lineCols = useMemo<Column<L>[]>(() => [
    { key: 'debit', title: 'TK Nợ', width: 90 },
    { key: 'credit', title: 'TK Có', width: 90 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 150, total: true },
  ], []);
  return (
    <ReportFrame screenKey="gl/ctgs" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head"><h2>SỔ ĐĂNG KÝ CHỨNG TỪ GHI SỔ</h2><div className="muted">Mỗi tháng × loại chứng từ một chứng từ ghi sổ (mẫu S02a / S02b-DN) · chọn một dòng xem chi tiết Nợ / Có</div></div>
      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0,1.6fr) minmax(0,1fr)', gap: 8, flex: 1, minHeight: 0 }}>
        <div style={{ display: 'flex', flexDirection: 'column', minHeight: 0 }}>
          <DataGrid rows={data ?? []} columns={columns} rowKey={(r) => r.no} totalsOnTop loading={loading} selectedKey={sel?.no ?? null} onSelect={setSel}
            storageKey="ctgs" exportName={`So dang ky CTGS ${params.from}_${params.to}`} emptyText="Không có chứng từ đã ghi sổ" />
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', minHeight: 0 }}>
          <div className="settle-pane-head"><b>{sel ? `Chứng từ ghi sổ ${sel.no}` : 'Chọn một chứng từ ghi sổ'}</b></div>
          <DataGrid rows={sel?.lines ?? []} columns={lineCols} rowKey={(r) => `${r.debit}-${r.credit}`} totalsOnTop
            storageKey="ctgs-lines" exportName={`CTGS ${sel?.no ?? ''}`} emptyText="—" />
        </div>
      </div>
    </ReportFrame>
  );
}

// ================================================================ Kết quả kinh doanh theo vụ việc / bộ phận

type Pl = {
  job_id: number | null; job_code: string; job_name: string; revenue: number; deductions: number; net_revenue: number; cogs: number; gross_profit: number;
  fin_income: number; fin_expense: number; selling: number; admin: number; operating_profit: number; other_income: number; other_expense: number;
  other_profit: number; profit_before_tax: number;
};
const PL_LINES: { key: keyof Pl; title: string; bold?: boolean }[] = [
  { key: 'revenue', title: '1. Doanh thu bán hàng và cung cấp dịch vụ' },
  { key: 'deductions', title: '2. Các khoản giảm trừ doanh thu' },
  { key: 'net_revenue', title: '3. Doanh thu thuần', bold: true },
  { key: 'cogs', title: '4. Giá vốn hàng bán' },
  { key: 'gross_profit', title: '5. Lợi nhuận gộp', bold: true },
  { key: 'fin_income', title: '6. Doanh thu hoạt động tài chính' },
  { key: 'fin_expense', title: '7. Chi phí tài chính' },
  { key: 'selling', title: '8. Chi phí bán hàng' },
  { key: 'admin', title: '9. Chi phí quản lý doanh nghiệp' },
  { key: 'operating_profit', title: '10. Lợi nhuận thuần từ HĐKD', bold: true },
  { key: 'other_income', title: '11. Thu nhập khác' },
  { key: 'other_expense', title: '12. Chi phí khác' },
  { key: 'other_profit', title: '13. Lợi nhuận khác' },
  { key: 'profit_before_tax', title: '14. Tổng lợi nhuận trước thuế', bold: true },
];

export function PlByJobScreen() {
  const [params, setParams] = useState<Range>(presetRange('year'));
  const { data, loading, ranAt, run } = useReport(() => get<Pl[]>('/reports/pl-by-job', params));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const cols = data ?? [];
  const sum = (k: keyof Pl) => cols.reduce((s, r) => s + Number(r[k] ?? 0), 0);
  return (
    <ReportFrame screenKey="gl/pl-by-job" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head"><h2>KẾT QUẢ KINH DOANH THEO VỤ VIỆC / BỘ PHẬN</h2><div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · theo vụ việc ghi trên dòng hạch toán · trước kết chuyển cuối kỳ</div></div>
      <div className="cf-table-wrap">
        <table className="plain-table cf-table">
          <thead><tr><th>Chỉ tiêu</th>{cols.map((c) => <th key={c.job_id ?? 0} className="num" title={c.job_name}>{c.job_code || c.job_name}</th>)}<th className="num">Tổng cộng</th></tr></thead>
          <tbody>{PL_LINES.map((l) => (
            <tr key={l.key} className={l.bold ? 'cf-strong' : ''}>
              <td>{l.title}</td>
              {cols.map((c) => { const v = Number(c[l.key]); return <td key={c.job_id ?? 0} className={'num' + (v < 0 ? ' text-err' : '')}>{v ? fmtMoney(v) : ''}</td>; })}
              <td className={'num' + (sum(l.key) < 0 ? ' text-err' : '')}><b>{fmtMoney(sum(l.key))}</b></td>
            </tr>
          ))}</tbody>
        </table>
        {cols.length === 0 && !loading && <div className="muted pad">Không có phát sinh doanh thu, chi phí trong kỳ.</div>}
      </div>
    </ReportFrame>
  );
}

// ================================================================ Phân tích báo cáo tài chính

type Ratio = { group: string; code: string; name: string; unit: string; formula: string; hint: string; current: number | null; previous: number | null };

export function RatioScreen() {
  const [params, setParams] = useState<Range>(presetRange('year'));
  const { data, loading, ranAt, run } = useReport(() => get<{ days: number; rows: Ratio[]; basis: Record<string, number> }>('/reports/financial-ratios', params));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const fmt = (v: number | null, unit: string) => (v === null || v === undefined ? '—' : `${fmtMoney(v, 2)}${unit === '%' ? '%' : ''}`);
  const groups = [...new Set((data?.rows ?? []).map((r) => r.group))];
  return (
    <ReportFrame screenKey="gl/ratios" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>PHÂN TÍCH BÁO CÁO TÀI CHÍNH</h2>
        <div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} ({data?.days ?? 0} ngày) · so với cùng kỳ năm trước · số liệu lấy từ B01 / B02
          {data && <> · Tổng tài sản {fmtMoney(data.basis.assets)} · Doanh thu thuần {fmtMoney(data.basis.revenue)} · LNST {fmtMoney(data.basis.profit_after_tax)}</>}</div>
      </div>
      <div className="cf-table-wrap">
        <table className="plain-table cf-table ratio-table">
          <thead><tr><th>Chỉ số</th><th>Cách tính</th><th className="num">Kỳ này</th><th className="num">Cùng kỳ năm trước</th><th>Đơn vị</th><th>Ghi chú</th></tr></thead>
          <tbody>{groups.map((g) => [
            <tr key={g} className="cf-strong"><td colSpan={6}>{g}</td></tr>,
            ...(data?.rows ?? []).filter((r) => r.group === g).map((r) => (
              <tr key={r.code}>
                <td>{r.name}</td><td className="muted small">{r.formula}</td>
                <td className="num"><b>{fmt(r.current, r.unit)}</b></td><td className="num">{fmt(r.previous, r.unit)}</td>
                <td>{r.unit}</td><td className="muted small">{r.hint}</td>
              </tr>
            )),
          ])}</tbody>
        </table>
      </div>
    </ReportFrame>
  );
}


// ================================================================ Đánh lại số chứng từ

type RenumRow = {
  id: number; voucher_type: string; old_no: string; new_no: string; voucher_date: string; posting_date: string; status: string;
  partner_name: string | null; total_amount_vnd: number; state: 'changed' | 'same' | 'manual';
};
type RenumResult = { applied: boolean; total: number; changed: number; skipped_manual: number; rows: RenumRow[] };

const RENUM_STATE: Record<RenumRow['state'], string> = { changed: 'Đổi số', same: 'Giữ nguyên', manual: 'Số gõ tay — giữ nguyên' };

export function RenumberScreen() {
  const [month, setMonth] = useState(isoToday().slice(0, 7));
  const [toMonth, setToMonth] = useState(isoToday().slice(0, 7));
  const [type, setType] = useState('');
  const [includeManual, setIncludeManual] = useState(false);
  const [types, setTypes] = useState<{ code: string; name: string }[]>([]);
  const [data, setData] = useState<RenumResult | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<{ code: string; name: string }[]>('/voucher-renumber/types').then(setTypes).catch((e) => toast(errorText(e), 'error'));
  }, []);
  const body = (apply: boolean) => ({
    year: Number(month.slice(0, 4)), month: Number(month.slice(5, 7)), to_year: Number(toMonth.slice(0, 4)), to_month: Number(toMonth.slice(5, 7)), types: type ? [type] : [], include_manual: includeManual, apply,
  });
  async function preview() {
    setBusy(true);
    try {
      setData(await post<RenumResult>('/voucher-renumber', body(false)));
    } catch (e) {
      setData(null);
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const ym = (m: string) => `${m.slice(5, 7)}/${m.slice(0, 4)}`;
  const range = toMonth && toMonth !== month ? `tháng ${ym(month)} – ${ym(toMonth)}` : `tháng ${ym(month)}`;
  async function apply() {
    if (!data || data.changed === 0) return;
    if (!(await confirmDialog(<>Đánh lại số <b>{data.changed}</b> chứng từ {range}?<br />
      Số mới thay ở chứng từ, sổ cái, sổ kho; bản in / tệp đã gửi đi trước đây vẫn mang số cũ.</>, { okText: 'Đánh lại số' }))) return;
    setBusy(true);
    try {
      const r = await post<RenumResult>('/voucher-renumber', body(true));
      setData(r);
      toast(`Đã đánh lại số ${r.changed} chứng từ.`);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const columns = useMemo<Column<RenumRow>[]>(() => [
    { key: 'voucher_date', title: 'Ngày chứng từ', type: 'date', width: 105 },
    { key: 'voucher_type', title: 'Loại', width: 60, align: 'center' },
    { key: 'old_no', title: 'Số hiện tại', width: 130, render: (r) => <span className="link">{r.old_no}</span> },
    { key: 'new_no', title: 'Số mới', width: 130, render: (r) => (r.state === 'changed' ? <b>{r.new_no}</b> : <span className="muted">{r.new_no}</span>) },
    { key: 'state', title: 'Kết quả', width: 170, value: (r) => RENUM_STATE[r.state] },
    { key: 'status', title: 'Trạng thái', width: 90, value: (r) => (r.status === 'posted' ? 'Đã ghi sổ' : 'Nháp') },
    { key: 'posting_date', title: 'Ngày hạch toán', type: 'date', width: 105 },
    { key: 'partner_name', title: 'Đối tượng', width: 220 },
    { key: 'total_amount_vnd', title: 'Số tiền', type: 'money', width: 130, total: true },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Từ tháng <input className="inp" type="month" value={month}
          onChange={(e) => { setMonth(e.target.value); if (!toMonth || toMonth < e.target.value) setToMonth(e.target.value); setData(null); }} /></label>
        <label className="tb-field">đến <input className="inp" type="month" value={toMonth} min={month} onChange={(e) => { setToMonth(e.target.value); setData(null); }} /></label>
        <label className="tb-field">Loại chứng từ
          <select className="inp" value={type} onChange={(e) => { setType(e.target.value); setData(null); }}>
            <option value="">Tất cả loại</option>
            {types.map((t) => <option key={t.code} value={t.code}>{t.code} — {t.name}</option>)}
          </select>
        </label>
        <label className="fld-check"><input type="checkbox" checked={includeManual} onChange={(e) => { setIncludeManual(e.target.checked); setData(null); }} /> Cả số gõ tay</label>
        <button className="btn" onClick={preview} disabled={busy || !month || !toMonth}><Search size={14} /> Xem trước</button>
        <button className="btn btn-primary" onClick={apply} disabled={busy || !data || data.applied || data.changed === 0 || !can('voucher.post')}>
          <ArrowDown01 size={14} /> Đánh lại số{data && !data.applied ? ` ${data.changed} chứng từ` : ''}
        </button>
        <span className="toolbar-sep" />
        <span className="muted small">
          {data
            ? `${data.total} chứng từ, ${data.changed} ${data.applied ? 'đã đổi số' : 'sẽ đổi số'}${data.skipped_manual ? `, ${data.skipped_manual} số gõ tay giữ nguyên` : ''}.`
            : 'Xếp theo ngày chứng từ rồi số hiện tại, cấp lại số liền mạch từ 1 trong từng tháng (tiền tố loại + năm tháng + số thứ tự), tối đa 12 tháng. Chỉ tháng chưa khoá sổ.'}
        </span>
      </div>
      <div className="split-fill">
        <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.id} loading={busy} onOpen={(r) => openVoucher(r.voucher_type, r.id)}
          rowClass={(r) => (r.state === 'changed' ? 'row-pending' : undefined)}
          storageKey="voucher-renumber" exportName="Danh lai so chung tu" emptyText="Chọn tháng, loại chứng từ rồi bấm Xem trước" />
      </div>
    </div>
  );
}
