import { useEffect, useMemo, useState } from 'react';
import { FilePlus2, History, Lightbulb, Pencil, Plus, Printer, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post, put } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { openTradeVoucher } from '../trade/tradeTypes';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';
import { useCompanySettings } from '../system/SystemExtraScreens';
import { ExportOnly } from '../../components/ExportOnly';

function openAny(type: string, id: number) {
  try {
    if (!openTradeVoucher(type, id)) printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

// ================================================================ Đối chiếu thuế GTGT

type RecMonth = { side: 'out' | 'in'; year: number; month: number; list_vat: number; gl_vat: number };
type RecIssue = {
  side: 'out' | 'in'; voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; description: string | null;
  list_vat: number; gl_vat: number; diff: number; reason: string;
};
type MonthRow = { key: string; label: string; out_list: number; out_gl: number; in_list: number; in_gl: number };

export function VatReconcileScreen() {
  const [params, setParams] = useState<Range>(presetRange('quarter'));
  const { data, loading, ranAt, run } = useReport(() => get<{ months: RecMonth[]; issues: RecIssue[]; vat_paid: number }>('/tax/vat-reconcile', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const months = useMemo<MonthRow[]>(() => {
    const m = new Map<string, MonthRow>();
    for (const r of data?.months ?? []) {
      const key = `${r.year}-${String(r.month).padStart(2, '0')}`;
      const a = m.get(key) ?? { key, label: `${String(r.month).padStart(2, '0')}/${r.year}`, out_list: 0, out_gl: 0, in_list: 0, in_gl: 0 };
      if (r.side === 'out') { a.out_list += Number(r.list_vat); a.out_gl += Number(r.gl_vat); } else { a.in_list += Number(r.list_vat); a.in_gl += Number(r.gl_vat); }
      m.set(key, a);
    }
    return [...m.values()].sort((a, b) => a.key.localeCompare(b.key));
  }, [data]);
  const diffCls = (a: number, b: number) => (Math.abs(a - b) > 0 ? 'text-err' : undefined);
  const monthCols = useMemo<Column<MonthRow>[]>(() => [
    { key: 'label', title: 'Tháng', width: 90 },
    { key: 'out_list', title: 'Đầu ra – bảng kê', type: 'money', width: 140, total: true },
    { key: 'out_gl', title: 'Đầu ra – sổ cái 3331', type: 'money', width: 150, total: true, cellClass: (r) => diffCls(r.out_list, r.out_gl) },
    { key: 'in_list', title: 'Đầu vào – bảng kê', type: 'money', width: 140, total: true },
    { key: 'in_gl', title: 'Đầu vào – sổ cái 133', type: 'money', width: 150, total: true, cellClass: (r) => diffCls(r.in_list, r.in_gl) },
  ], []);
  const issueCols = useMemo<Column<RecIssue>[]>(() => [
    { key: 'side', title: 'Loại', width: 80, value: (r) => (r.side === 'out' ? 'Đầu ra' : 'Đầu vào') },
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'description', title: 'Diễn giải', width: 240 },
    { key: 'list_vat', title: 'Bảng kê', type: 'money', width: 120, total: true },
    { key: 'gl_vat', title: 'Sổ cái', type: 'money', width: 120, total: true },
    { key: 'diff', title: 'Chênh lệch', type: 'money', width: 120, total: true, cellClass: () => 'text-err' },
    { key: 'reason', title: 'Nguyên nhân', width: 280 },
  ], []);
  const issues = data?.issues ?? [];
  return (
    <ReportFrame screenKey="tax/vat-reconcile" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>ĐỐI CHIẾU THUẾ GTGT GIỮA SỔ CÁI VÀ BẢNG KÊ</h2>
        <div className="muted">
          Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · sổ cái không tính bút toán khấu trừ, kết chuyển ·{' '}
          {issues.length ? <span className="text-err">{issues.length} chứng từ lệch</span> : 'khớp'}
          {Number(data?.vat_paid ?? 0) !== 0 && <> · đã nộp thuế GTGT trong kỳ {fmtMoney(data!.vat_paid)} (không tính là lệch)</>}
        </div>
      </div>
      <div style={{ height: 260, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={months} columns={monthCols} rowKey={(r) => r.key} totalsOnTop loading={loading} storageKey="tax/vat-reconcile.months"
          exportName={`Doi chieu GTGT ${params.from}_${params.to}`} emptyText="Không có phát sinh thuế GTGT" />
      </div>
      <div className="panel-title">Chứng từ lệch</div>
      <DataGrid rows={issues} columns={issueCols} rowKey={(r) => `${r.side}-${r.voucher_id}`} onOpen={(r) => openAny(r.voucher_type, r.voucher_id)}
        storageKey="tax/vat-reconcile.issues" exportName={`Chung tu lech GTGT ${params.from}_${params.to}`} emptyText="Không có chứng từ lệch" />
    </ReportFrame>
  );
}

// ================================================================ Thuế TNDN tạm tính + điều chỉnh thu nhập chịu thuế

type CitPlan = {
  year: number; quarter: number; quarter_end: string; rate: number; quarter_profit: number; ytd_profit: number;
  adjust_add: number; adjust_less: number; taxable: number; exempt: number; loss_used: number; loss_available: number; taxable_income: number;
  ytd_tax: number; recorded: number; to_record: number;
  quarters: { quarter: number; profit: number; revenue: number; tax_expense: number }[];
};
type AdjKind = { kind: string; name: string; group: 'add' | 'less' | 'exempt' | 'loss' };
type AdjRow = { id: number; year: number; quarter: number; kind: string; description: string; amount: number; account: string | null; source: string | null; created_by_name: string | null };
type Suggestion = { source: string; kind: string; account: string | null; amount: number; voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; description: string; reason: string };
type LossRow = { loss_year: number | null; amount: number | null; note: string };

export function CitScreen() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [quarter, setQuarter] = useState(Math.floor(now.getMonth() / 3) + 1);
  const [rate, setRate] = useState<number | null>(null);
  const [plan, setPlan] = useState<CitPlan | null>(null);
  const [adj, setAdj] = useState<{ rows: AdjRow[]; kinds: AdjKind[] }>({ rows: [], kinds: [] });
  const [loading, setLoading] = useState(false);
  const [edit, setEdit] = useState<Partial<AdjRow> | null>(null);
  const [suggest, setSuggest] = useState<Suggestion[] | null>(null);
  const [losses, setLosses] = useState<LossRow[] | null>(null);
  const canEdit = can('voucher.edit');
  const kindName = (k: string) => adj.kinds.find((x) => x.kind === k)?.name ?? k;

  async function load(y = year, q = quarter) {
    setLoading(true);
    try {
      const [p, a] = await Promise.all([get<CitPlan>('/tax/cit', { year: y, quarter: q, rate }), get<{ rows: AdjRow[]; kinds: AdjKind[] }>('/tax/cit-adjustments', { year: y })]);
      setPlan(p);
      setAdj(a);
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
  async function record() {
    if (!plan || plan.to_record === 0) return;
    const up = plan.to_record > 0;
    if (!(await confirmDialog(<>{up ? 'Lập bút toán Nợ 8211 / Có 3334' : 'Lập bút toán giảm Nợ 3334 / Có 8211'} số tiền <b>{fmtMoney(Math.abs(plan.to_record))}</b> ngày {fmtDate(plan.quarter_end)}?</>, { title: 'Thuế TNDN tạm tính', okText: 'Lập và ghi sổ' }))) return;
    try {
      const r = await post<{ voucher_no: string }>('/tax/cit', { year, quarter, rate });
      toast(`Đã lập ${r.voucher_no}.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function saveAdj() {
    if (!edit) return;
    const body = { year, quarter: edit.quarter ?? quarter, kind: edit.kind, description: edit.description ?? '', amount: edit.amount ?? 0, account: edit.account || null, source: edit.source ?? null };
    try {
      if (edit.id) await put(`/tax/cit-adjustments/${edit.id}`, body); else await post('/tax/cit-adjustments', body);
      setEdit(null);
      toast('Đã lưu điều chỉnh.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function removeAdj(r: AdjRow) {
    if (!(await confirmDialog(<>Xoá điều chỉnh <b>{r.description}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/tax/cit-adjustments/${r.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function openSuggest() {
    try {
      setSuggest(await get<Suggestion[]>('/tax/cit-adjustments/suggest', { year, quarter }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function takeSuggestion(sg: Suggestion) {
    try {
      await post('/tax/cit-adjustments', { year, quarter, kind: sg.kind, description: `${sg.description} (${sg.voucher_no})`, amount: sg.amount, account: sg.account, source: sg.source });
      setSuggest((l) => (l ?? []).filter((x) => x.source !== sg.source));
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function openLosses() {
    try {
      const r = await get<{ rows: { loss_year: number; amount: number; note: string | null }[] }>('/tax/cit-losses', { year });
      setLosses(r.rows.length ? r.rows.map((x) => ({ loss_year: x.loss_year, amount: Number(x.amount), note: x.note ?? '' })) : [{ loss_year: year - 1, amount: null, note: '' }]);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function saveLosses() {
    try {
      await put('/tax/cit-losses', { losses: (losses ?? []).filter((l) => l.loss_year && l.amount).map((l) => ({ loss_year: l.loss_year, amount: l.amount, note: l.note || null })) });
      setLosses(null);
      toast('Đã lưu lỗ được chuyển.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const cols = useMemo<Column<CitPlan['quarters'][number]>[]>(() => [
    { key: 'quarter', title: 'Quý', width: 70, value: (r) => `Quý ${r.quarter}` },
    { key: 'revenue', title: 'Doanh thu thuần', type: 'money', width: 150, total: true },
    { key: 'profit', title: 'Lợi nhuận trước thuế', type: 'money', width: 160, total: true },
    { key: 'tax_expense', title: 'Chi phí thuế TNDN đã ghi', type: 'money', width: 170, total: true },
  ], []);
  const adjCols = useMemo<Column<AdjRow>[]>(() => [
    { key: 'quarter', title: 'Quý', width: 60, value: (r) => `Q${r.quarter}` },
    { key: 'kind', title: 'Loại điều chỉnh', width: 260, value: (r) => kindName(r.kind) },
    { key: 'description', title: 'Nội dung', width: 360 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 130, total: true },
    { key: 'account', title: 'TK', width: 70 },
    { key: 'created_by_name', title: 'Người lập', width: 140 },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [adj.kinds]);
  const line = (label: string, value: number | null | undefined, opts: { bold?: boolean; sign?: string; hint?: string; err?: boolean } = {}) => (
    <tr>
      <td>{opts.bold ? <b>{label}</b> : label}{opts.hint && <span className="muted small"> — {opts.hint}</span>}</td>
      <td className={'num' + (opts.err ? ' text-err' : '')}>{opts.sign ?? ''}{opts.bold ? <b>{fmtMoney(value ?? 0)}</b> : fmtMoney(value ?? 0)}</td>
    </tr>
  );
  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <label className="tb-field">Năm <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))}>
          {Array.from({ length: 5 }, (_, k) => now.getFullYear() - k).map((y) => <option key={y} value={y}>{y}</option>)}
        </select></label>
        <label className="tb-field">Đến hết quý <select className="inp tb-select" value={quarter} onChange={(e) => setQuarter(Number(e.target.value))}>
          {[1, 2, 3, 4].map((q) => <option key={q} value={q}>Quý {q}{q === 4 ? ' (cả năm)' : ''}</option>)}
        </select></label>
        <label className="tb-field">Thuế suất % <span style={{ width: 70 }}><MoneyInput value={rate ?? plan?.rate ?? null} decimals={2} onChange={setRate} /></span></label>
        <button className="btn" onClick={() => load()}><RefreshCw size={14} /> Tính</button>
        <button className="btn btn-primary" disabled={!plan || plan.to_record === 0 || !can('voucher.post')} onClick={record}><FilePlus2 size={14} /> Lập bút toán</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit} onClick={() => setEdit({ quarter, kind: 'nondeductible', description: '', amount: undefined })}><Plus size={14} /> Thêm điều chỉnh</button>
        <button className="btn" onClick={openSuggest}><Lightbulb size={14} /> Gợi ý từ sổ sách</button>
        <button className="btn" onClick={openLosses}><History size={14} /> Lỗ được chuyển</button>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        {plan && (
          <div className="from-inv-wrap" style={{ maxWidth: 820, flexShrink: 0, overflow: 'visible' }}>
            <table className="plain-table">
              <tbody>
                {line(`Lợi nhuận kế toán trước thuế luỹ kế đến hết quý ${plan.quarter}/${plan.year}`, plan.ytd_profit, { hint: `riêng quý ${plan.quarter}: ${fmtMoney(plan.quarter_profit)}` })}
                {line('Cộng: điều chỉnh tăng (chi phí không được trừ, tăng doanh thu…)', plan.adjust_add, { sign: '+ ' })}
                {line('Trừ: điều chỉnh giảm (thu nhập không chịu thuế…)', plan.adjust_less, { sign: '− ' })}
                {line('Thu nhập chịu thuế', plan.taxable, { bold: true })}
                {line('Trừ: thu nhập miễn thuế', plan.exempt, { sign: '− ' })}
                {line('Trừ: lỗ các năm trước được chuyển', plan.loss_used, { sign: '− ', hint: `còn được chuyển ${fmtMoney(plan.loss_available)}` })}
                {line('Thu nhập tính thuế', plan.taxable_income, { bold: true })}
                {line(`Thuế TNDN luỹ kế (${fmtMoney(plan.rate, 2)}%)`, plan.ytd_tax, { bold: true })}
                {line('Đã ghi nhận chi phí thuế TNDN (TK 8211) đến hết quý', plan.recorded)}
                {line(plan.to_record >= 0 ? 'Cần ghi nhận thêm' : 'Cần điều chỉnh giảm', Math.abs(plan.to_record), { bold: true, err: plan.to_record !== 0 })}
              </tbody>
            </table>
            <div className="muted small pad">
              Lợi nhuận lấy từ báo cáo kết quả kinh doanh (chỉ tiêu 50); điều chỉnh cộng dồn từ quý 1 đến quý chọn. Thuế tạm nộp hạn ngày 30 tháng đầu quý sau; tổng tạm nộp 4 quý
              không thấp hơn 80% số quyết toán năm. Lỗ còn được chuyển tính theo từng năm phát sinh (năm cũ trừ trước, mỗi năm lỗ tối đa 5 năm) — chi tiết ở màn Quyết toán thuế TNDN (03/TNDN).
            </div>
          </div>
        )}
        <div className="panel-title" style={{ marginTop: 10 }}>Các khoản điều chỉnh năm {year}</div>
        <div style={{ height: 260, display: 'flex', flexDirection: 'column' }}>
          <DataGrid rows={adj.rows} columns={adjCols} rowKey={(r) => r.id} totalsOnTop loading={loading} onOpen={(r) => canEdit && setEdit(r)}
            rowMenu={(r) => [
              { label: 'Sửa', icon: <Pencil size={14} />, onClick: () => setEdit(r), disabled: !canEdit },
              { label: 'Xoá', icon: <Trash2 size={14} />, onClick: () => removeAdj(r), disabled: !canEdit, danger: true },
            ]}
            storageKey="tax/cit-adjustments" exportName={`Dieu chinh TNDN ${year}`} emptyText="Chưa có điều chỉnh — dùng Thêm điều chỉnh hoặc Gợi ý từ sổ sách" />
        </div>
        <div style={{ height: 200, marginTop: 10, display: 'flex', flexDirection: 'column' }}>
          <DataGrid rows={plan?.quarters ?? []} columns={cols} rowKey={(r) => r.quarter} totalsOnTop loading={loading} storageKey="tax/cit"
            exportName={`TNDN tam tinh ${year}`} emptyText="Chưa có số liệu" />
        </div>
      </div>
      {edit && (
        <Dialog title={edit.id ? 'Sửa điều chỉnh' : 'Thêm điều chỉnh thu nhập chịu thuế'} onClose={() => setEdit(null)} width={620}
          footer={<><span className="grow" /><button className="btn" onClick={() => setEdit(null)}>Huỷ</button><button className="btn btn-primary" onClick={saveAdj}>Lưu</button></>}>
          <div className="form-grid">
            <label className="fld"><span>Quý</span><select className="inp" value={edit.quarter ?? quarter} onChange={(e) => setEdit({ ...edit, quarter: Number(e.target.value) })}>
              {[1, 2, 3, 4].map((q) => <option key={q} value={q}>Quý {q}/{year}</option>)}
            </select></label>
            <label className="fld span2"><span>Loại</span><select className="inp" value={edit.kind ?? ''} onChange={(e) => setEdit({ ...edit, kind: e.target.value })}>
              {adj.kinds.map((k) => <option key={k.kind} value={k.kind}>{k.group === 'add' ? '(+) ' : '(−) '}{k.name}</option>)}
            </select></label>
            <label className="fld span3"><span>Nội dung</span><input className="inp" value={edit.description ?? ''} placeholder="VD: Chi phí không có hoá đơn hợp lệ" onChange={(e) => setEdit({ ...edit, description: e.target.value })} /></label>
            <label className="fld"><span>Số tiền</span><MoneyInput value={edit.amount ?? null} onChange={(v) => setEdit({ ...edit, amount: v ?? undefined })} /></label>
            <label className="fld"><span>TK liên quan</span><input className="inp" value={edit.account ?? ''} placeholder="tuỳ chọn" onChange={(e) => setEdit({ ...edit, account: e.target.value })} /></label>
          </div>
        </Dialog>
      )}
      {suggest && (
        <Dialog title={`Gợi ý điều chỉnh từ sổ sách — quý ${quarter}/${year}`} onClose={() => setSuggest(null)} width="min(1000px, calc(96vw / var(--z, 1)))"
          footer={<><span className="grow muted small">Gợi ý để kiểm tra — chỉ nhận khoản đúng thực tế. Mỗi gợi ý nhận một lần.</span><button className="btn" onClick={() => setSuggest(null)}>Đóng</button></>}>
          {suggest.length === 0 && <div className="muted pad">Không có gợi ý mới trong quý.</div>}
          {suggest.length > 0 && (
            <table className="plain-table">
              <thead><tr><th>Chứng từ</th><th>Loại</th><th>Nội dung</th><th className="num">Số tiền</th><th style={{ width: 80 }} /></tr></thead>
              <tbody>
                {suggest.map((sg) => (
                  <tr key={sg.source}>
                    <td><button type="button" className="link-btn" onClick={() => openAny(sg.voucher_type, sg.voucher_id)}>{sg.voucher_no}</button><div className="muted small">{fmtDate(sg.voucher_date)}</div></td>
                    <td>{kindName(sg.kind)}</td>
                    <td>{sg.description}<div className="muted small">{sg.reason}</div></td>
                    <td className="num">{fmtMoney(sg.amount)}</td>
                    <td><button className="btn btn-sm btn-primary" disabled={!canEdit} onClick={() => takeSuggestion(sg)}>Nhận</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </Dialog>
      )}
      {losses && (
        <Dialog title="Lỗ các năm trước được chuyển" onClose={() => setLosses(null)} width={620}
          footer={<><span className="grow muted small">Lỗ được chuyển liên tục tối đa 5 năm kể từ năm sau năm phát sinh lỗ.</span>
            <button className="btn" onClick={() => setLosses(null)}>Huỷ</button><button className="btn btn-primary" disabled={!canEdit} onClick={saveLosses}>Lưu</button></>}>
          <table className="plain-table">
            <thead><tr><th style={{ width: 110 }}>Năm phát sinh lỗ</th><th className="num" style={{ width: 170 }}>Số lỗ (theo quyết toán)</th><th>Ghi chú</th><th style={{ width: 40 }} /></tr></thead>
            <tbody>
              {losses.map((l, i) => (
                <tr key={i}>
                  <td><MoneyInput value={l.loss_year} decimals={0} onChange={(v) => setLosses(losses.map((x, k) => (k === i ? { ...x, loss_year: v } : x)))} /></td>
                  <td><MoneyInput value={l.amount} onChange={(v) => setLosses(losses.map((x, k) => (k === i ? { ...x, amount: v } : x)))} /></td>
                  <td><input className="inp" value={l.note} onChange={(e) => setLosses(losses.map((x, k) => (k === i ? { ...x, note: e.target.value } : x)))} /></td>
                  <td><button className="icon-btn" title="Xoá" onClick={() => setLosses(losses.filter((_, k) => k !== i))}><Trash2 size={15} /></button></td>
                </tr>
              ))}
            </tbody>
          </table>
          <button className="btn btn-sm" onClick={() => setLosses([...losses, { loss_year: year - 1, amount: null, note: '' }])}><Plus size={14} /> Thêm năm</button>
          <p className="muted small">Khi quyết toán năm có thu nhập, thêm dòng điều chỉnh loại "Chuyển lỗ các năm trước" với số lỗ chuyển vào năm đó.</p>
        </Dialog>
      )}
    </div>
  );
}

// ================================================================ Hoá đơn mua vào phải thanh toán không dùng tiền mặt

type NcRow = {
  voucher_id: number; voucher_no: string; voucher_date: string; invoice_no: string | null; invoice_date: string | null; partner_name: string | null; tax_code: string | null;
  total: number; vat: number; paid_bank: number; paid_cash: number; paid_other: number; unpaid: number; status: 'ok' | 'cash' | 'unpaid' | 'advance'; paid_advance: number; payments: string; vat_at_risk: number;
  voucher_type: string; same_day_total: number;
};
type NcParams = Range & { threshold: number | null; onlyIssues: boolean };
const NC_STATUS = { ok: 'Đã chuyển khoản / bù trừ', cash: 'Có trả tiền mặt', unpaid: 'Chưa thanh toán hết', advance: 'Trả qua tạm ứng — kiểm chứng từ' };

export function NonCashPaymentScreen() {
  const [params, setParams] = useState<NcParams>({ ...presetRange('quarter'), threshold: null, onlyIssues: true });
  const { data, loading, ranAt, run } = useReport(() => get<{ threshold: number; rows: NcRow[] }>('/tax/noncash-payments', { from: params.from, to: params.to, threshold: params.threshold }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const rows = useMemo(() => (data?.rows ?? []).filter((r) => !params.onlyIssues || r.status !== 'ok').map((r, i) => ({ ...r, key: `${r.voucher_id}:${i}` })),
    [data, params.onlyIssues]);
  const cols = useMemo<Column<NcRow & { key: string }>[]>(() => [
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số CT', width: 112, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'invoice_no', title: 'Số HĐ', width: 90 },
    { key: 'partner_name', title: 'Nhà cung cấp', width: 200 },
    { key: 'tax_code', title: 'MST', width: 100 },
    { key: 'total', title: 'Tổng thanh toán', type: 'money', width: 124, total: true },
    { key: 'vat', title: 'Thuế GTGT', type: 'money', width: 110, total: true },
    { key: 'vat_at_risk', title: 'Thuế có thể không được khấu trừ', type: 'money', width: 130, total: true, cellClass: (r) => (r.vat_at_risk > 0 ? 'text-err' : undefined) },
    { key: 'paid_bank', title: 'Chuyển khoản', type: 'money', width: 116, total: true },
    { key: 'paid_cash', title: 'Tiền mặt', type: 'money', width: 110, total: true, cellClass: (r) => (r.paid_cash > 0 ? 'text-err' : undefined) },
    { key: 'paid_other', title: 'Bù trừ / khác', type: 'money', width: 110, total: true },
    { key: 'paid_advance', title: 'Qua tạm ứng', type: 'money', width: 110, total: true },
    { key: 'unpaid', title: 'Chưa trả', type: 'money', width: 110, total: true },
    { key: 'status', title: 'Tình trạng', width: 200, value: (r) => NC_STATUS[r.status] },
    { key: 'payments', title: 'Chứng từ thanh toán', width: 180 },
    { key: 'same_day_total', title: 'Cùng ngày, cùng người bán', type: 'money', width: 130,
      value: (r) => r.same_day_total || null },
  ], []);
  return (
    <ReportFrame screenKey="tax/noncash" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <label className="tb-field" title="Để trống = theo Tuỳ chọn đơn vị">Từ <span style={{ width: 120 }}><MoneyInput value={params.threshold ?? data?.threshold ?? null} onChange={(v) => setParams({ ...params, threshold: v })} /></span> đồng</label>
        <label className="tb-field"><input type="checkbox" checked={params.onlyIssues} onChange={(e) => setParams({ ...params, onlyIssues: e.target.checked })} /> Chỉ hoá đơn cần lưu ý</label>
      </>}>
      <div className="report-head">
        <h2>HOÁ ĐƠN MUA VÀO PHẢI THANH TOÁN KHÔNG DÙNG TIỀN MẶT</h2>
        <div className="muted">
          Hoá đơn mua có thuế GTGT (hoá đơn mua hàng, dòng thuế trên phiếu chi / báo nợ, chi phí mua chịu, quyết toán tạm ứng), tổng thanh toán từ {fmtMoney(data?.threshold ?? params.threshold ?? 0)} đồng,
          hoặc dưới mức đó nhưng cộng các hoá đơn cùng ngày, cùng người bán từ mức đó · phần trả tiền mặt không đủ điều kiện khấu trừ thuế đầu vào;
          hoá đơn trả chậm phải thanh toán không dùng tiền mặt khi đến hạn.
        </div>
      </div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => r.key} totalsOnTop loading={loading} onOpen={(r) => openAny(r.voucher_type, r.voucher_id)}
        rowClass={(r) => (r.status === 'cash' ? 'row-overdue' : undefined)}
        storageKey="tax/noncash" exportName={`Hoa don mua khong dung tien mat ${params.from}_${params.to}`} emptyText="Không có hoá đơn cần lưu ý" />
    </ReportFrame>
  );
}

// ================================================================ Bảng kê mua vào không có hoá đơn (01/TNDN)
type NiRow = {
  voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; seller: string | null; address: string | null; id_no: string | null;
  item: string | null; quantity: number | null; unit_price: number | null; amount: number; note: string | null;
};
type NiParams = Range & { place: string; buyer: string };

/** Bảng kê thu mua hàng hoá, dịch vụ mua vào không có hoá đơn (mẫu 01/TNDN) — căn cứ ghi nhận chi phí được trừ khi mua của cá nhân không kinh doanh. */
export function NoInvoicePurchaseScreen() {
  const [params, setParams] = useState<NiParams>({ ...presetRange('quarter'), place: '', buyer: '' });
  const { data, loading, ranAt, run } = useReport(() => get<NiRow[]>('/tax/no-invoice-purchases', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const rows = useMemo(() => (data ?? []).map((r, i) => ({ ...r, key: `${r.voucher_id}:${i}`, stt: i + 1 })), [data]);
  const cols = useMemo<Column<NiRow & { key: string; stt: number }>[]>(() => [
    { key: 'stt', title: 'STT', type: 'number', width: 50 },
    { key: 'voucher_date', title: 'Ngày mua', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số CT', width: 112, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'seller', title: 'Tên người bán', width: 180 },
    { key: 'address', title: 'Địa chỉ', width: 160 },
    { key: 'id_no', title: 'Số CCCD / CMND', width: 120, cellClass: (r) => (r.id_no ? undefined : 'text-err'), value: (r) => r.id_no ?? 'Chưa có' },
    { key: 'item', title: 'Tên mặt hàng', width: 160 },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 86 },
    { key: 'unit_price', title: 'Đơn giá', type: 'money', width: 110 },
    { key: 'amount', title: 'Tổng giá thanh toán', type: 'money', width: 130, total: true },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ], []);
  const missing = rows.filter((r) => !r.id_no).length;
  const print = () => {
    const q = new URLSearchParams({ from: params.from ?? '', to: params.to ?? '' });
    if (params.place.trim()) q.set('place', params.place.trim());
    if (params.buyer.trim()) q.set('buyer', params.buyer.trim());
    openPdf(`/tax/no-invoice-purchases/pdf?${q}`, `Bang_ke_01TNDN_${params.from}_${params.to}.pdf`);
  };
  return (
    <ReportFrame screenKey="tax/no-invoice" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <label className="tb-field">Nơi thu mua <input className="inp" style={{ width: 160 }} value={params.place} placeholder="Mặc định: địa chỉ đơn vị"
          onChange={(e) => setParams({ ...params, place: e.target.value })} /></label>
        <label className="tb-field">Người phụ trách <input className="inp" style={{ width: 140 }} value={params.buyer}
          onChange={(e) => setParams({ ...params, buyer: e.target.value })} /></label>
      </>}
      actions={<ExportOnly><button className="btn" onClick={print} disabled={!params.from || !params.to}><Printer size={14} /> In bảng kê</button></ExportOnly>}>
      <div className="report-head">
        <h2>BẢNG KÊ THU MUA HÀNG HOÁ, DỊCH VỤ MUA VÀO KHÔNG CÓ HOÁ ĐƠN</h2>
        <div className="muted">
          Mẫu 01/TNDN · từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · đã ghi sổ: hoá đơn mua hàng / chi phí mua không có số hoá đơn (trừ hàng nhập khẩu), phiếu chi / báo nợ / phiếu kế toán trả thẳng cho cá nhân có số CCCD mà không kê hoá đơn
          {missing > 0 && <span className="text-err"> · {missing} dòng người bán chưa có số CCCD — khai ở danh mục Nhà cung cấp</span>}
        </div>
        <div className="small b">Tổng giá trị hàng hoá mua vào: {fmtMoney(rows.reduce((a, r) => a + r.amount, 0))}</div>
      </div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => r.key} totalsOnTop loading={loading} onOpen={(r) => openAny(r.voucher_type, r.voucher_id)}
        storageKey="tax/no-invoice" exportName={`Bang ke mua vao khong hoa don ${params.from}_${params.to}`} emptyText="Không có chứng từ mua không có hoá đơn" />
    </ReportFrame>
  );
}

// ================================================================ Lịch nộp thuế

type CalRow = { due_date: string; kind: 'fee' | 'annual' | 'vat' | 'cit' | 'other'; title: string; days_left: number };
const KIND_LABEL = { fee: 'Lệ phí', annual: 'Quyết toán năm', vat: 'Tờ khai GTGT, TNCN', cit: 'Tạm nộp TNDN', other: 'Thuế khác (tháng)' };

export function TaxCalendarScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const settings = useCompanySettings();
  const [chosen, setChosen] = useState<'M' | 'Q' | null>(null);
  const period = chosen ?? settings?.vat_period ?? 'M';
  const [rows, setRows] = useState<CalRow[]>([]);
  useEffect(() => {
    get<CalRow[]>('/tax/calendar', { year, period: chosen }).then(setRows, (e) => toast(errorText(e), 'error'));
  }, [year, chosen]);
  const cols = useMemo<Column<CalRow>[]>(() => [
    { key: 'due_date', title: 'Hạn', type: 'date', width: 100 },
    { key: 'kind', title: 'Loại', width: 150, value: (r) => KIND_LABEL[r.kind] },
    { key: 'title', title: 'Nội dung', width: 520 },
    {
      key: 'days_left', title: 'Còn', width: 120, align: 'right', value: (r) => r.days_left,
      render: (r) => (r.days_left < 0 ? <span className="muted">đã qua</span> : r.days_left <= 7 ? <span className="text-err">{r.days_left} ngày</span> : `${r.days_left} ngày`),
    },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))}>
          {Array.from({ length: 4 }, (_, k) => new Date().getFullYear() + 1 - k).map((y) => <option key={y} value={y}>{y}</option>)}
        </select></label>
        <select className="inp tb-select" aria-label="Kỳ kê khai" value={period} onChange={(e) => setChosen(e.target.value as 'M' | 'Q')}>
          <option value="M">Kê khai GTGT theo tháng</option>
          <option value="Q">Kê khai GTGT theo quý</option>
        </select>
        <span className="toolbar-sep" />
        <span className="muted small">Mặc định theo Tuỳ chọn đơn vị. Hạn rơi vào thứ Bảy, Chủ nhật, ngày lễ đã khai lùi sang ngày làm việc kế tiếp. Còn ≤ 7 ngày tô đỏ.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={cols} rowKey={(r) => `${r.due_date}-${r.title}`} rowClass={(r) => (r.days_left < 0 ? 'row-inactive' : undefined)}
          storageKey="tax/calendar" exportName={`Lich nop thue ${year}`} emptyText="Không có hạn nộp" />
      </div>
    </div>
  );
}
