import { Fragment, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Building2, Download } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Dialog, toast } from '../../components/ui';
import { errorText, exportXlsx, get } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { getSession } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

// ================================================================ BCTC tổng hợp nhiều đơn vị (cộng giản đơn, liệt kê giao dịch nội bộ)

type Code = 'B01' | 'B02' | 'B03' | 'B03I';
type Line = {
  code: string; name: string; level: number; bold: boolean; note: string | null; values: number[] | null; total: number | null; previous: number | null;
  elimination: number | null; consolidated: number | null;
};
type Co = { id: number; code: string; name: string; tax_code: string | null };
type Inter = {
  kind: 'none' | 'balances' | 'trades';
  rows: {
    company_code: string; partner_code: string; partner_name: string; partner_tax_code: string | null; counterpart: string | null;
    account?: string; debit?: number; credit?: number; kind?: 'sale' | 'purchase'; amount?: number;
  }[];
};
type ElimKind = 'balance' | 'trade-cost' | 'trade-revenue' | 'trade-asset-cost' | 'unrealized-inventory' | 'unrealized-asset' | 'unrealized-asset-dep' | 'unrealized-asset-disposal' | 'deferred-tax' | 'unrealized-prior' | 'subsidiary-investment' | 'subsidiary-equity' | 'nci' | 'goodwill' | 'bargain' | 'associate' | 'investment' | 'investment-capital' | 'cash' | 'associate-unrealized' | 'ownership-change' | 'control-lost' | 'disposed-cash';
type Elim = { kind: ElimKind; company: string; counterpart: string; line: string; amount: number };
type Data = {
  code: Code; title: string; current_label: string; previous_label: string; companies: Co[]; lines: Line[]; warnings: string[]; intercompany: Inter; note: string;
  eliminated: boolean; eliminations: Elim[] | null; elimination_notes: string[];
};
type Params = Range & { code: Code; eliminate: boolean };

const CODES: Record<Code, string> = {
  B01: 'B01 — Tình hình tài chính', B02: 'B02 — Kết quả kinh doanh', B03: 'B03 — Lưu chuyển tiền tệ (trực tiếp)', B03I: 'B03 — Lưu chuyển tiền tệ (gián tiếp)',
};
const KEY = 'erp.combined.companies';
const ELIM: Record<ElimKind, string> = {
  balance: 'Công nợ nội bộ', 'trade-cost': 'Chi phí mua nội bộ', 'trade-revenue': 'Doanh thu bán nội bộ', 'trade-asset-cost': 'Giá vốn tài sản bán nội bộ',
  'unrealized-inventory': 'Lãi nội bộ trong hàng tồn kho', 'unrealized-asset': 'Lãi nội bộ trong tài sản',
  'unrealized-asset-dep': 'Khấu hao trên lãi nội bộ trong tài sản', 'unrealized-asset-disposal': 'Lãi nội bộ thực hiện khi giảm tài sản',
  'deferred-tax': 'Thuế TNDN hoãn lại trên lãi nội bộ', 'unrealized-prior': 'Lãi nội bộ chưa thực hiện các năm trước (421a)',
  'subsidiary-investment': 'Khoản đầu tư vào công ty con', 'subsidiary-equity': 'Vốn chủ sở hữu công ty con', nci: 'Lợi ích cổ đông không kiểm soát',
  goodwill: 'Lợi thế thương mại', bargain: 'Lãi mua giá rẻ', associate: 'Phần lãi / lỗ công ty liên kết', investment: 'Đầu tư vào đơn vị trong nhóm',
  'investment-capital': 'Vốn góp của đơn vị trong nhóm', cash: 'Dòng tiền nội bộ', 'associate-unrealized': 'Lãi chưa thực hiện với công ty liên kết',
  'ownership-change': 'Thay đổi tỷ lệ sở hữu', 'control-lost': 'Thoái vốn mất quyền kiểm soát', 'disposed-cash': 'Tiền của công ty con tại ngày thoái vốn',
};

export function CombinedFinancialScreen() {
  const all = getSession()?.companies ?? [];
  const [params, setParams] = useState<Params>({ ...presetRange('year'), code: 'B02', eliminate: true });
  const [ids, setIds] = useState<number[]>(() => {
    const saved = (JSON.parse(localStorage.getItem(KEY) ?? '[]') as number[]).filter((id) => all.some((c) => c.id === id));
    return saved.length ? saved : all.map((c) => c.id);
  });
  const [pick, setPick] = useState(false);
  const { data, loading, ranAt, run } = useReport(() =>
    get<Data>('/reports/financial-combined', { code: params.code, from: params.from, to: params.to, companies: ids.join(','), eliminate: params.eliminate }),
  );
  useEffect(() => {
    if (ids.length) run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  useEffect(() => localStorage.setItem(KEY, JSON.stringify(ids)), [ids]);

  const money = (v: number | null | undefined) => (v == null || v === 0 ? '' : v < 0 ? `(${fmtMoney(-v)})` : fmtMoney(v));
  async function excel() {
    if (!data) return;
    const cols = [{ title: 'Chỉ tiêu', width: 340 }, { title: 'Mã số', width: 60 }, ...data.companies.map((c) => ({ title: c.code, type: 'money', width: 130 })),
      { title: 'Tổng cộng', type: 'money', width: 140 },
      ...(data.eliminated ? [{ title: 'Loại trừ', type: 'money', width: 130 }, { title: 'Hợp nhất', type: 'money', width: 140 }] : []),
      { title: data.previous_label, type: 'money', width: 140 }];
    const rows = data.lines.map((l) => ['  '.repeat(l.level) + l.name, l.code, ...(l.values ?? data.companies.map(() => null)), l.total,
      ...(data.eliminated ? [l.elimination, l.consolidated] : []), l.previous]);
    try {
      await exportXlsx(`${data.code} tong hop ${params.from}_${params.to}`, `${data.title} — tổng hợp ${data.companies.length} đơn vị`, cols, rows, null,
        `${data.current_label} · ${data.companies.map((c) => c.code).join(', ')} · ${data.eliminated ? 'có cột hợp nhất (loại trừ giao dịch nội bộ, giản lược)' : 'chưa loại trừ giao dịch nội bộ'}`);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const interCols = useMemo<Column<Inter['rows'][number]>[]>(() => data?.intercompany.kind === 'balances' ? [
    { key: 'company_code', title: 'Đơn vị', width: 90 },
    { key: 'account', title: 'TK', width: 70 },
    { key: 'partner_code', title: 'Đối tượng', width: 100 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 220 },
    { key: 'counterpart', title: 'Là đơn vị', width: 90 },
    { key: 'debit', title: 'Dư Nợ', type: 'money', width: 140, total: true },
    { key: 'credit', title: 'Dư Có', type: 'money', width: 140, total: true },
  ] : [
    { key: 'company_code', title: 'Đơn vị', width: 90 },
    { key: 'kind', title: 'Loại', width: 90, value: (r) => (r.kind === 'sale' ? 'Bán cho' : 'Mua của') },
    { key: 'partner_code', title: 'Đối tượng', width: 100 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 220 },
    { key: 'counterpart', title: 'Là đơn vị', width: 90 },
    { key: 'amount', title: 'Giá trị chưa thuế', type: 'money', width: 150, total: true },
  ], [data?.intercompany.kind]);

  return (
    <ReportFrame screenKey="gl/fs-combined" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <label className="tb-field">Mẫu <select className="inp tb-select" value={params.code} onChange={(e) => setParams({ ...params, code: e.target.value as Code })}>
          {(Object.keys(CODES) as Code[]).map((c) => <option key={c} value={c}>{CODES[c]}</option>)}
        </select></label>
        <button className="btn" onClick={() => setPick(true)}><Building2 size={14} /> {ids.length}/{all.length} đơn vị</button>
        <label className="tb-field" title="B01: công nợ phải thu / phải trả giữa các đơn vị; B02: doanh thu – chi phí mua bán nội bộ">
          <input type="checkbox" checked={params.eliminate} onChange={(e) => setParams({ ...params, eliminate: e.target.checked })} /> Loại trừ giao dịch nội bộ</label>
      </>}
      actions={<button className="btn" disabled={!data} onClick={excel}><Download size={14} /> Excel</button>}>
      <div className="page-pad fs-page" tabIndex={0} role="region" aria-label="Nội dung báo cáo">
        {data && (
          <>
            <div className="report-head">
              <h2>{data.title.toUpperCase()} — TỔNG HỢP {data.companies.length} ĐƠN VỊ</h2>
              <div className="muted">{data.current_label} · {data.companies.map((c) => c.code).join(', ')}</div>
            </div>
            {data.warnings.map((w) => <div key={w} className="check-strip warn"><AlertTriangle size={14} /> {w}</div>)}
            {data.elimination_notes.map((w) => <div key={w} className="check-strip err"><AlertTriangle size={14} /> {w}</div>)}
            <div style={{ overflowX: 'auto', flexShrink: 0 }}>
              <table className="fs-table" style={{ maxWidth: 'none', minWidth: 700 }}>
                <thead><tr><th>Chỉ tiêu</th><th className="c w-60">Mã số</th>
                  {data.companies.map((c) => <th key={c.id} className="r" title={c.name}>{c.code}</th>)}
                  <th className="r">Tổng cộng</th>
                  {data.eliminated && <><th className="r">Loại trừ</th><th className="r">Hợp nhất</th></>}
                  <th className="r">{data.previous_label}</th></tr></thead>
                <tbody>
                  {data.lines.map((l, i) => (
                    <Fragment key={i}>
                      <tr className={l.bold ? 'b' : undefined}>
                        <td style={{ paddingLeft: 8 + l.level * 14, minWidth: 280 }}>{l.name}</td>
                        <td className="c">{l.code}</td>
                        {data.companies.map((c, k) => <td key={c.id} className="r">{money(l.values?.[k])}</td>)}
                        <td className="r"><b>{money(l.total)}</b></td>
                        {data.eliminated && <><td className="r">{money(l.elimination)}</td><td className="r"><b>{money(l.consolidated)}</b></td></>}
                        <td className="r">{money(l.previous)}</td>
                      </tr>
                    </Fragment>
                  ))}
                </tbody>
              </table>
            </div>
            {data.intercompany.kind !== 'none' && (
              <>
                <div className="panel-title" style={{ marginTop: 14 }}>
                  {data.intercompany.kind === 'balances' ? `Công nợ giữa các đơn vị trong nhóm đến ${fmtDate(params.to)}` : 'Mua bán giữa các đơn vị trong nhóm trong kỳ'} — cần loại trừ khi hợp nhất
                </div>
                <div style={{ height: 240, display: 'flex', flexDirection: 'column', maxWidth: 1000, flexShrink: 0 }}>
                  <DataGrid rows={data.intercompany.rows} columns={interCols} rowKey={(r) => `${r.company_code}-${r.partner_code}-${r.account ?? r.kind}`} totalsOnTop
                    storageKey={'fs-combined-' + data.intercompany.kind} exportName="Giao dich noi bo" emptyText="Không có giao dịch nội bộ" />
                </div>
              </>
            )}
            {!!data.eliminations?.length && (
              <>
                <div className="panel-title" style={{ marginTop: 14 }}>Bút toán loại trừ (giảm chỉ tiêu)</div>
                <table className="plain-table" style={{ maxWidth: 760, flexShrink: 0 }}>
                  <thead><tr><th>Loại</th><th>Đơn vị</th><th>Với đơn vị</th><th className="c">Chỉ tiêu</th><th className="num">Số loại trừ</th></tr></thead>
                  <tbody>{data.eliminations.map((e, i) => (
                    <tr key={i}><td>{ELIM[e.kind]}</td><td>{e.company}</td><td>{e.counterpart}</td><td className="c">{e.line}</td><td className="num">{fmtMoney(e.amount)}</td></tr>
                  ))}</tbody>
                </table>
              </>
            )}
            <div className="muted small fs-note">{data.note} Đơn vị trong nhóm nhận ra theo mã số thuế: đối tượng có mã số thuế trùng một đơn vị được chọn.</div>
          </>
        )}
        {!ids.length && <div className="muted pad">Chọn ít nhất một đơn vị.</div>}
      </div>
      {pick && (
        <Dialog title="Chọn đơn vị tổng hợp" onClose={() => setPick(false)} width={520}
          footer={<><span className="grow muted small">{ids.length} đơn vị</span><button className="btn" onClick={() => setIds(all.map((c) => c.id))}>Chọn tất cả</button>
            <button className="btn btn-primary" disabled={!ids.length} onClick={() => { setPick(false); run(); }}>Xem</button></>}>
          {all.map((c) => (
            <label key={c.id} className="fld-check" style={{ display: 'flex', padding: '4px 0' }}>
              <input type="checkbox" checked={ids.includes(c.id)} onChange={(e) => setIds(e.target.checked ? [...ids, c.id] : ids.filter((x) => x !== c.id))} />
              <b style={{ minWidth: 70 }}>{c.code}</b> {c.name}{c.tax_code ? <span className="muted small"> · MST {c.tax_code}</span> : null}
            </label>
          ))}
        </Dialog>
      )}
    </ReportFrame>
  );
}
