import { Fragment, useEffect, useMemo, useState } from 'react';
import { FileSpreadsheet, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, type ComboOption } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, exportXlsx, get } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { openVoucher } from '../cash/CashScreens';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

// ================================================================ Thẻ tính giá thành (S37-DN)

type Elem = { element: string; name: string; wip_open: number; cost: number; transfer_in: number; wip_close: number; product_cost: number; recovered?: number };
type Product = {
  item_id: number; item_code: string; item_name: string; unit: string; quantity: number; amount: number; unit_cost: number;
  elements: number[] | null; unit_elements: number[] | null;
};
type Pool = {
  job_id: number | null; job_code: string | null; job_name: string | null; transfer_out: number; has_elements: boolean;
  wip_open: number; cost: number; transfer_in: number; wip_close: number; total: number; recovered?: number; elements: Elem[] | null; products: Product[];
};
type CardData = { year: number; month: number; run: boolean; mode?: string | null; has_elements: boolean; pools: Pool[] };
const ELEM_SHORT = ['NVL trực tiếp (621)', 'Nhân công trực tiếp (622)', 'Máy thi công (623)', 'Sản xuất chung (627)'];

/**
 * Thẻ tính giá thành sản phẩm, dịch vụ (S37-DN) của một tháng đã tính giá thành: theo từng đối tượng (giản đơn: toàn bộ; theo vụ việc / bước),
 * dở dang đầu kỳ, phát sinh, giá thành, dở dang cuối kỳ theo khoản mục; giá thành từng sản phẩm (tổng, đơn vị) theo khoản mục.
 */
export function CostCardScreen() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [month, setMonth] = useState(now.getMonth() === 0 ? 12 : now.getMonth());
  const [data, setData] = useState<CardData | null>(null);
  const [loading, setLoading] = useState(false);
  async function load() {
    setLoading(true);
    try {
      setData(await get<CardData>('/reports/cost-card', { year, month }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const pools = data?.pools ?? [];
  // Cột 623 chỉ hiện khi có máy thi công.
  const keep = [0, 1, 2, 3].filter((i) => i !== 2 || pools.some((p) => p.elements?.[2] && (p.elements[2].cost !== 0 || p.elements[2].wip_open !== 0)));
  const title = (p: Pool) => (p.job_code ? `${p.job_code} - ${p.job_name ?? ''}` : 'Toàn bộ sản xuất (giản đơn)');

  function exportCard() {
    if (!data) return;
    const cols = [{ title: 'Đối tượng / chỉ tiêu', width: 46 }, { title: 'Tổng số tiền', type: 'money', width: 18 },
      ...keep.map((i) => ({ title: ELEM_SHORT[i], type: 'money', width: 18 }))];
    const rows: unknown[][] = [];
    for (const p of pools) {
      rows.push([`Đối tượng: ${title(p)}`, null, ...keep.map(() => null)]);
      if (!p.elements) continue;
      const row = (label: string, total: number, f: (e: Elem) => number) => rows.push([label, total, ...keep.map((i) => f(p.elements![i]))]);
      row('1. Chi phí SXKD dở dang đầu kỳ', p.wip_open, (e) => e.wip_open);
      row('2. Chi phí SXKD phát sinh trong kỳ', p.cost, (e) => e.cost);
      if (p.recovered) row('   Trừ: thu hồi phụ phẩm, phế liệu', -p.recovered, (e) => -(e.recovered ?? 0));
      row('3. Giá thành sản phẩm, dịch vụ trong kỳ', p.total, (e) => e.product_cost);
      row('4. Chi phí SXKD dở dang cuối kỳ', p.wip_close, (e) => e.wip_close);
      for (const x of p.products)
        rows.push([`   ${x.item_code} - ${x.item_name}: ${x.quantity} ${x.unit}, đơn vị ${fmtMoney(x.unit_cost)}`, x.amount, ...keep.map((i) => x.elements?.[i] ?? null)]);
    }
    void exportXlsx(`The tinh gia thanh ${String(month).padStart(2, '0')}-${year}`, 'THẺ TÍNH GIÁ THÀNH SẢN PHẨM, DỊCH VỤ', cols, rows, null,
      `Tháng ${String(month).padStart(2, '0')}/${year} · mẫu S37-DN`);
  }

  return (
    <div className="split">
      <div className="toolbar report-params">
        <label className="tb-field">Tháng <select className="inp" value={month} onChange={(e) => setMonth(Number(e.target.value))}>
          {Array.from({ length: 12 }, (_, i) => <option key={i + 1} value={i + 1}>{String(i + 1).padStart(2, '0')}</option>)}
        </select></label>
        <label className="tb-field">Năm <input className="inp" type="number" min={1990} max={2100} style={{ width: 80 }} value={year}
          onChange={(e) => setYear(Number(e.target.value) || now.getFullYear())} /></label>
        <button className="btn btn-primary" onClick={() => void load()} disabled={loading}><RefreshCw size={14} /> Xem</button>
        <button className="btn" onClick={exportCard} disabled={!data?.has_elements}><FileSpreadsheet size={14} /> Xuất Excel</button>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="report-head">
          <h2>THẺ TÍNH GIÁ THÀNH SẢN PHẨM, DỊCH VỤ</h2>
          <div className="muted">Tháng {String(month).padStart(2, '0')}/{year} · mẫu S37-DN · theo khoản mục chi phí
            {data?.mode && <> · cách tính {data.mode === 'simple' ? 'giản đơn' : data.mode === 'step' ? 'phân bước' : 'theo vụ việc'}</>}</div>
        </div>
        {data && !data.run && (
          <div className="check-strip"><span>Tháng này chưa tính giá thành.</span>
            <button className="btn btn-sm" onClick={() => drillTo('costing/run', {})}>Mở màn Tính giá thành</button></div>
        )}
        {data?.run && !data.has_elements && (
          <div className="check-strip"><span className="text-warn">Tháng này tính giá thành trước khi có theo dõi khoản mục — vào Tính giá thành, chạy lại tháng
            này để có thẻ theo khoản mục.</span></div>
        )}
        {pools.filter((p) => p.elements).map((p) => (
          <div key={p.job_id ?? 0} className="card" style={{ margin: "10px 0" }}>
            <div className="card-title">Đối tượng: {title(p)}</div>
            <table className="mini-table">
              <thead>
                <tr><th>Chỉ tiêu</th><th className="num">Tổng số tiền</th>{keep.map((i) => <th key={i} className="num">{ELEM_SHORT[i]}</th>)}</tr>
              </thead>
              <tbody>
                <tr><td>1. Chi phí SXKD dở dang đầu kỳ</td><td className="num">{fmtMoney(p.wip_open)}</td>
                  {keep.map((i) => <td key={i} className="num">{fmtMoney(p.elements![i].wip_open)}</td>)}</tr>
                <tr><td>2. Chi phí SXKD phát sinh trong kỳ</td><td className="num">{fmtMoney(p.cost)}</td>
                  {keep.map((i) => <td key={i} className="num">{fmtMoney(p.elements![i].cost)}</td>)}</tr>
                {p.transfer_in > 0 && (
                  <tr className="muted"><td>&nbsp;&nbsp;&nbsp;trong đó: bán thành phẩm bước trước</td><td className="num">{fmtMoney(p.transfer_in)}</td>
                    {keep.map((i) => <td key={i} className="num">{i === 0 ? fmtMoney(p.transfer_in) : ''}</td>)}</tr>
                )}
                {!!p.recovered && (
                  <tr data-testid="card-recovered"><td>&nbsp;&nbsp;&nbsp;Trừ: thu hồi phụ phẩm, phế liệu</td><td className="num">−{fmtMoney(p.recovered)}</td>
                    {keep.map((i) => <td key={i} className="num">{p.elements![i].recovered ? `−${fmtMoney(p.elements![i].recovered!)}` : ''}</td>)}</tr>
                )}
                <tr className="b"><td>3. Giá thành sản phẩm, dịch vụ trong kỳ</td><td className="num">{fmtMoney(p.total)}</td>
                  {keep.map((i) => <td key={i} className="num">{fmtMoney(p.elements![i].product_cost)}</td>)}</tr>
                <tr><td>4. Chi phí SXKD dở dang cuối kỳ</td><td className="num">{fmtMoney(p.wip_close)}</td>
                  {keep.map((i) => <td key={i} className="num">{fmtMoney(p.elements![i].wip_close)}</td>)}</tr>
              </tbody>
            </table>
            {p.transfer_out > 0 && <div className="muted small" style={{ marginTop: 6 }}>Bán thành phẩm chuyển sang bước sau: <b>{fmtMoney(p.transfer_out)}</b></div>}
            {p.products.length > 0 && (
              <table className="mini-table" style={{ marginTop: 10 }}>
                <thead>
                  <tr><th>Sản phẩm</th><th>ĐVT</th><th className="num">Số lượng</th><th className="num">Tổng giá thành</th><th className="num">Giá thành đơn vị</th>
                    {keep.map((i) => <th key={i} className="num">{ELEM_SHORT[i]} — tổng / đơn vị</th>)}</tr>
                </thead>
                <tbody>
                  {p.products.map((x) => (
                    <Fragment key={x.item_id + '-' + x.quantity}>
                      <tr>
                        <td>{x.item_code} - {x.item_name}</td><td>{x.unit}</td><td className="num">{x.quantity.toLocaleString('vi-VN')}</td>
                        <td className="num b">{fmtMoney(x.amount)}</td><td className="num b">{fmtMoney(x.unit_cost, 2)}</td>
                        {keep.map((i) => <td key={i} className="num">{fmtMoney(x.elements?.[i] ?? 0)} / {fmtMoney(x.unit_elements?.[i] ?? 0, 2)}</td>)}
                      </tr>
                    </Fragment>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        ))}
      </div>
    </div>
  );
}

// ================================================================ Sổ chi phí sản xuất, kinh doanh (S36-DN)

type LedgerLine = {
  posting_date: string; voucher_no: string; voucher_date: string; voucher_id: number; voucher_type: string; description: string | null;
  contra_account: string | null; account: string; amount: number; by: Record<string, number> | null;
};
type Ledger = {
  account: string; account_name: string; by_contra: boolean; mode?: 'contra' | 'sub' | 'item'; credit_nature?: boolean; columns: { key: string; title: string }[];
  opening: { total: number; by: Record<string, number> | null }; debits: LedgerLine[]; credits: LedgerLine[];
  total_debit: { total: number; by: Record<string, number> }; total_credit: { total: number; by: Record<string, number> | null };
  closing: { total: number; by: Record<string, number> | null };
};
type GridRow = {
  key: string; kind: 'sum' | 'debit' | 'credit'; posting_date?: string; voucher_no?: string; voucher_date?: string; voucher_id?: number; voucher_type?: string;
  description: string; contra_account?: string | null; amount: number | null; [col: string]: unknown;
};
type LedgerParams = Range & { account: string; job_id: number | null; partner_id: number | null };
const COST_ACCOUNTS = /^(154|621|622|623|627|631|632|635|641|642|811)/;

/**
 * Sổ chi phí sản xuất, kinh doanh (S36-DN) của một TK chi phí: số dư đầu kỳ, phát sinh Nợ chia cột theo TK chi tiết (154: theo khoản mục đối ứng
 * 621 / 622 / 623 / 627), cộng phát sinh, ghi Có (kết chuyển), số dư cuối kỳ; lọc theo vụ việc (đối tượng tập hợp chi phí).
 */
/** Cấu hình từng sổ dùng chung màn: S36-DN chi phí SXKD, S44-DN nguồn vốn kinh doanh (411, theo người góp vốn), S45-DN chi phí đầu tư xây dựng (241). */
type LedgerBook = { screenKey: string; account: string; title: string; form: string; accounts: RegExp; jobLabel: string; partner?: boolean; range: 'month' | 'year' };
const BOOKS: Record<'s36' | 's44' | 's45', LedgerBook> = {
  s36: { screenKey: 'costing/cost-ledger', account: '154', title: 'SỔ CHI PHÍ SẢN XUẤT, KINH DOANH', form: 'S36-DN', accounts: COST_ACCOUNTS, jobLabel: 'Vụ việc', range: 'month' },
  s44: { screenKey: 'gl/capital-ledger', account: '411', title: 'SỔ THEO DÕI CHI TIẾT NGUỒN VỐN KINH DOANH', form: 'S44-DN', accounts: /^(41)/, jobLabel: 'Vụ việc',
    partner: true, range: 'year' },
  s45: { screenKey: 'assets/construction-ledger', account: '241', title: 'SỔ CHI PHÍ ĐẦU TƯ XÂY DỰNG', form: 'S45-DN', accounts: /^(241)/, jobLabel: 'Công trình (vụ việc)',
    range: 'year' },
};

export function ProductionCostLedgerScreen({ book = 's36' }: { book?: keyof typeof BOOKS }) {
  const cfg = BOOKS[book];
  const accounts = useCatalog('accounts');
  const jobs = useCatalog('jobs');
  const partners = useCatalog('partners');
  const [params, setParams] = useState<LedgerParams>({ ...presetRange(cfg.range), account: cfg.account, job_id: null, partner_id: null });
  const { data, loading, ranAt, run } = useReport(() => get<Ledger>('/reports/production-cost-ledger',
    { account: params.account, from: params.from, to: params.to, jobId: params.job_id ?? undefined, partnerId: params.partner_id ?? undefined }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const accOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_active && cfg.accounts.test(a.code) && a.code.length <= 4)
    .map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts, cfg]);
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name })), [partners]);
  const credit = !!data?.credit_nature;
  const jobOpts = useMemo<ComboOption[]>(() => jobs.map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const cols = data?.columns ?? [];
  const rows = useMemo<GridRow[]>(() => {
    if (!data) return [];
    const spread = (by: Record<string, number> | null) => Object.fromEntries(cols.map((c) => [`c_${c.key}`, by ? by[c.key] ?? null : null]));
    const out: GridRow[] = [{ key: 'open', kind: 'sum', description: `Số dư đầu kỳ${data.credit_nature ? ' (dư Có)' : ''}`, amount: data.opening.total, ...spread(data.opening.by) }];
    data.debits.forEach((l, i) => out.push({ key: `d${i}`, kind: 'debit', ...l, description: l.description ?? '', amount: l.amount, ...spread(l.by) }));
    out.push({ key: 'sumd', kind: 'sum', description: data.credit_nature ? 'Cộng số phát sinh tăng (ghi Có)' : 'Cộng số phát sinh trong kỳ', amount: data.total_debit.total,
      ...spread(data.total_debit.by) });
    out.push({ key: 'sumc', kind: 'sum', description: data.credit_nature ? `Ghi Nợ TK ${data.account} (giảm)` : `Ghi Có TK ${data.account}`, amount: data.total_credit.total,
      ...spread(data.total_credit.by) });
    data.credits.forEach((l, i) => out.push({ key: `c${i}`, kind: 'credit', ...l, description: `   ${l.description ?? ''}`, amount: l.amount, ...spread(l.by) }));
    out.push({ key: 'close', kind: 'sum', description: 'Số dư cuối kỳ', amount: data.closing.total, ...spread(data.closing.by) });
    return out;
  }, [data, cols]);
  const columns = useMemo<Column<GridRow>[]>(() => [
    { key: 'posting_date', title: 'Ngày ghi sổ', type: 'date', width: 92 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 116, render: (r) => (r.voucher_no ? <span className="link">{r.voucher_no}</span> : null) },
    { key: 'voucher_date', title: 'Ngày chứng từ', type: 'date', width: 96 },
    { key: 'description', title: 'Diễn giải', width: 260, cellClass: (r) => (r.kind === 'sum' ? 'b' : r.kind === 'credit' ? 'muted' : undefined) },
    { key: 'contra_account', title: 'TK đối ứng', width: 84, align: 'center' },
    { key: 'amount', title: 'Tổng số tiền', type: 'money', width: 130, cellClass: (r) => (r.kind === 'sum' ? 'b' : undefined) },
    ...cols.map<Column<GridRow>>((c) => ({ key: `c_${c.key}`, title: c.title, type: 'money', width: 140,
      cellClass: (r) => (r.kind === 'sum' ? 'b' : undefined) })),
  ], [cols]);
  return (
    <ReportFrame screenKey={cfg.screenKey} params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <label className="tb-field">Tài khoản <span style={{ width: 200, display: 'inline-block' }}>
          <Combo value={params.account} options={accOpts} showValue dropdownWidth={360} onChange={(v) => v && setParams({ ...params, account: v })} /></span></label>
        <label className="tb-field">{cfg.jobLabel} <span style={{ width: 180, display: 'inline-block' }}>
          <Combo value={params.job_id ? String(params.job_id) : null} options={jobOpts} allowClear placeholder="Tất cả" dropdownWidth={360}
            onChange={(v) => setParams({ ...params, job_id: v ? Number(v) : null })} /></span></label>
        {cfg.partner && (
          <label className="tb-field">Người góp vốn <span style={{ width: 200, display: 'inline-block' }}>
            <Combo value={params.partner_id ? String(params.partner_id) : null} options={partnerOpts} allowClear placeholder="Tất cả" dropdownWidth={360}
              onChange={(v) => setParams({ ...params, partner_id: v ? Number(v) : null })} /></span></label>
        )}
      </>}>
      <div className="report-head">
        <h2>{cfg.title}</h2>
        <div className="muted">Mẫu {cfg.form} · TK {data?.account ?? params.account} {data?.account_name ? `- ${data.account_name}` : ''} · từ {fmtDate(params.from)}
          {' '}đến {fmtDate(params.to)}{data?.mode === 'contra' ? ' · cột theo khoản mục đối ứng (dở dang theo khoản mục xem ở thẻ tính giá thành)'
            : data?.mode === 'item' ? ' · cột theo khoản mục phí (chọn khoản mục phí trên chứng từ)' : ' · cột theo TK chi tiết'}
          {credit && ' · TK dư Có: phát sinh tăng là bên Có'}</div>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key} loading={loading} rowClass={(r) => (r.kind === 'sum' ? 'row-group' : undefined)}
        onOpen={(r) => r.voucher_id && openVoucher(r.voucher_type, r.voucher_id)}
        storageKey={cfg.screenKey} exportName={`${cfg.form} ${params.account} ${params.from}_${params.to}`} emptyText="Không có số liệu" />
    </ReportFrame>
  );
}
