import { useEffect, useMemo, useState } from 'react';
import { FileOutput, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import type { TradePrefill } from '../trade/TradeEditor';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

export function useStockItemOpts() {
  const items = useCatalog('items');
  return useMemo<ComboOption[]>(
    () => items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })),
    [items],
  );
}

// ================================================================ Tính NVL cần xuất theo kế hoạch sản xuất

type Need = { item_id: number; item_code: string; item_name: string; unit: string; cost_method: string; quantity: number; on_hand: number; shortage: number };

export function MaterialPlanScreen() {
  const items = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const jobs = useCatalog('jobs');
  const itemOpts = useStockItemOpts();
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const [wh, setWh] = useState<number | null>(null);
  const [jobId, setJobId] = useState<number | null>(null);
  const [date, setDate] = useState<string | null>(isoToday());
  const [plan, setPlan] = useState<{ item_id: number | null; quantity: number | null }[]>([{ item_id: null, quantity: null }]);
  const [need, setNeed] = useState<Need[]>([]);
  const [busy, setBusy] = useState(false);

  async function calc() {
    const products = plan.filter((p) => p.item_id && (p.quantity ?? 0) > 0).map((p) => ({ item_id: p.item_id, quantity: p.quantity }));
    if (products.length === 0) return toast('Chưa nhập thành phẩm và số lượng.', 'error');
    setBusy(true);
    try {
      setNeed(await post<Need[]>('/boms/explode', { warehouse_id: wh, date, products }));
    } catch (e) {
      toast(errorText(e), 'error');
      setNeed([]);
    } finally {
      setBusy(false);
    }
  }
  function makeIssue() {
    if (need.length === 0) return;
    if (!wh) return toast('Chọn kho xuất trước khi lập phiếu.', 'error');
    const names = plan.filter((p) => p.item_id && p.quantity).map((p) => `${items.find((i) => i.id === p.item_id)?.code} × ${fmtMoney(p.quantity ?? 0, 3)}`).join(', ');
    const prefill: TradePrefill = {
      head: { voucher_date: date, posting_date: date, header_account: '621', description: `Xuất NVL sản xuất theo định mức: ${names}` },
      lines: need.map((n) => ({ item_id: n.item_id, warehouse_id: wh, quantity: n.quantity, job_id: jobId })),
    };
    drillTo('inventory/issues', { prefill });
  }

  const columns = useMemo<Column<Need>[]>(() => [
    { key: 'item_code', title: 'Mã NVL', width: 100 },
    { key: 'item_name', title: 'Nguyên vật liệu', width: 260 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'quantity', title: 'Cần xuất', type: 'number', decimals: 3, width: 110 },
    { key: 'on_hand', title: wh ? 'Tồn tại kho' : 'Tồn (mọi kho)', type: 'number', decimals: 3, width: 120 },
    { key: 'shortage', title: 'Còn thiếu', type: 'number', decimals: 3, width: 110, cellClass: (r) => (Number(r.shortage) > 0 ? 'text-err' : undefined) },
  ], [wh]);

  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <label className="tb-field">Kho xuất <span style={{ width: 200 }}><Combo value={wh ? String(wh) : null} options={whOpts} allowClear onChange={(v) => setWh(v ? Number(v) : null)} /></span></label>
        <label className="tb-field">Vụ việc <span style={{ width: 200 }}><Combo value={jobId ? String(jobId) : null} options={jobOpts} allowClear onChange={(v) => setJobId(v ? Number(v) : null)} /></span></label>
        <label className="tb-field">Ngày xuất <DateInput value={date} onChange={setDate} /></label>
        <button className="btn" disabled={busy} onClick={calc}><RefreshCw size={14} /> Tính NVL</button>
        <button className="btn btn-primary" disabled={need.length === 0 || !can('voucher.edit')} onClick={makeIssue}><FileOutput size={14} /> Lập phiếu xuất kho</button>
      </div>
      <div className="two-pane" style={{ gridTemplateColumns: '460px minmax(0, 1fr)' }}>
        <div className="from-inv-wrap">
          <table className="plain-table">
            <thead><tr><th>Thành phẩm cần sản xuất</th><th className="num" style={{ width: 130 }}>Số lượng</th><th style={{ width: 36 }} /></tr></thead>
            <tbody>
              {plan.map((p, i) => (
                <tr key={i}>
                  <td><Combo value={p.item_id ? String(p.item_id) : null} options={itemOpts} dropdownWidth={400} ariaLabel={`Thành phẩm dòng ${i + 1}`} onChange={(v) => setPlan((ps) => ps.map((x, k) => (k === i ? { ...x, item_id: v ? Number(v) : null } : x)))} /></td>
                  <td><MoneyInput value={p.quantity} decimals={3} ariaLabel={`Số lượng kế hoạch dòng ${i + 1}`} onChange={(v) => setPlan((ps) => ps.map((x, k) => (k === i ? { ...x, quantity: v } : x)))} /></td>
                  <td><button className="icon-btn" title="Xoá dòng" disabled={plan.length === 1} onClick={() => setPlan((ps) => ps.filter((_, k) => k !== i))}><Trash2 size={15} /></button></td>
                </tr>
              ))}
            </tbody>
            <tfoot><tr><td colSpan={3}><button className="btn btn-sm" onClick={() => setPlan((ps) => [...ps, { item_id: null, quantity: null }])}><Plus size={14} /> Thêm thành phẩm</button></td></tr></tfoot>
          </table>
          <div className="muted small pad">Số NVL = SL thành phẩm × định mức × (1 + hao hụt). Lập phiếu xuất kho mở form phiếu xuất (Nợ 621) điền sẵn để kiểm tra rồi lưu.</div>
        </div>
        <DataGrid rows={need} columns={columns} rowKey={(r) => r.item_id} storageKey="costing-material-plan" exportName="NVL can xuat" emptyText="Nhập thành phẩm rồi bấm Tính NVL" />
      </div>
    </div>
  );
}

// ================================================================ So sánh NVL thực tế với định mức

type UseRow = {
  item_id: number; item_code: string; item_name: string; unit: string; standard_qty: number; actual_qty: number; diff_qty: number; diff_rate: number | null;
  standard_value: number; actual_value: number; diff_value: number; has_standard: boolean; substituted_qty: number;
};
type UseProduct = { item_id: number; item_code: string; item_name: string; unit: string; quantity: number; value: number; has_bom: boolean };

export function MaterialUsageScreen() {
  const [params, setParams] = useState<Range>(presetRange('month'));
  const { data, loading, ranAt, run } = useReport(() => get<{ materials: UseRow[]; products: UseProduct[] }>('/reports/material-usage', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<UseRow>[]>(() => [
    { key: 'item_code', title: 'Mã NVL', width: 90 },
    { key: 'item_name', title: 'Nguyên vật liệu', width: 220 },
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'standard_qty', title: 'SL định mức', type: 'number', decimals: 3, width: 110 },
    { key: 'actual_qty', title: 'SL thực tế', type: 'number', decimals: 3, width: 110 },
    { key: 'substituted_qty', title: 'Trong đó vật tư thay', type: 'number', decimals: 3, width: 130, value: (r) => Number(r.substituted_qty) || null },
    { key: 'diff_qty', title: 'Chênh lệch SL', type: 'number', decimals: 3, width: 110, cellClass: (r) => (Number(r.diff_qty) > 0 ? 'text-err' : undefined) },
    { key: 'diff_rate', title: '% vượt', width: 80, align: 'right', render: (r) => (r.diff_rate === null ? (r.has_standard ? '' : <span className="muted">ngoài ĐM</span>) : `${r.diff_rate > 0 ? '+' : ''}${fmtMoney(r.diff_rate, 1)}%`) },
    { key: 'standard_value', title: 'Giá trị định mức', type: 'money', width: 130, total: true },
    { key: 'actual_value', title: 'Giá trị thực tế', type: 'money', width: 130, total: true },
    { key: 'diff_value', title: 'Chênh lệch', type: 'money', width: 120, total: true, cellClass: (r) => (Number(r.diff_value) > 0 ? 'text-err' : undefined) },
  ], []);
  const noBom = (data?.products ?? []).filter((p) => !p.has_bom);
  return (
    <ReportFrame screenKey="costing/material-usage" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>SO SÁNH NGUYÊN VẬT LIỆU THỰC TẾ VỚI ĐỊNH MỨC</h2>
        <div className="muted">
          Thực tế: phiếu xuất kho Nợ 621 trừ NVL nhập lại (Có 621) đã ghi sổ · định mức có hiệu lực tại ngày nhập × thành phẩm nhập kho (Có 154) trong kỳ:{' '}
          {(data?.products ?? []).map((p) => `${p.item_code} ${fmtMoney(p.quantity, 3)} ${p.unit}`).join(', ') || 'không có'}
          {noBom.length > 0 && <span className="text-err"> · chưa có định mức: {noBom.map((p) => p.item_code).join(', ')}</span>}
        </div>
      </div>
      <DataGrid rows={data?.materials ?? []} columns={columns} rowKey={(r) => r.item_id} totalsOnTop loading={loading}
        storageKey="costing/material-usage" exportName={`NVL thuc te dinh muc ${params.from}_${params.to}`} emptyText="Không có xuất NVL / nhập thành phẩm trong kỳ" />
    </ReportFrame>
  );
}

// ================================================================ Giá thành sản phẩm qua các kỳ

type HistMonth = { month: number; mode: string | null; wip_before: number; c621: number; c622: number; c623: number; c627: number; total_cost: number; wip_closing: number; total: number; recovered: number; excess: number; abnormal?: number };
type HistProduct = { month: number; item_id: number; item_code: string; item_name: string; unit: string; quantity: number; amount: number; unit_cost: number };
type HistPivot = { item_id: number; item_code: string; item_name: string; unit: string; quantity: number; amount: number; [m: string]: unknown };

export function CostHistoryScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [data, setData] = useState<{ months: HistMonth[]; products: HistProduct[] } | null>(null);
  const [loading, setLoading] = useState(false);
  async function load(y = year) {
    setLoading(true);
    try {
      setData(await get('/reports/cost-history', { year: y }));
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
  const months = data?.months ?? [];
  const pivot = useMemo<HistPivot[]>(() => {
    const m = new Map<number, HistPivot>();
    for (const p of data?.products ?? []) {
      const r = m.get(p.item_id) ?? { item_id: p.item_id, item_code: p.item_code, item_name: p.item_name, unit: p.unit, quantity: 0, amount: 0 };
      r[`m${p.month}`] = Number(p.unit_cost);
      r.quantity += Number(p.quantity);
      r.amount += Number(p.amount);
      m.set(p.item_id, r);
    }
    return [...m.values()];
  }, [data]);
  const monthCols = useMemo<Column<HistMonth>[]>(() => [
    { key: 'month', title: 'Tháng', width: 96, value: (r) => `${String(r.month).padStart(2, '0')}/${year}` },
    { key: 'wip_before', title: 'Dở dang đầu kỳ', type: 'money', width: 130 },
    { key: 'c621', title: 'NVL trực tiếp (621)', type: 'money', width: 140, total: true },
    { key: 'c622', title: 'Nhân công (622)', type: 'money', width: 130, total: true },
    { key: 'c623', title: 'Máy thi công (623)', type: 'money', width: 130, total: true },
    { key: 'c627', title: 'Sản xuất chung (627)', type: 'money', width: 140, total: true },
    { key: 'excess', title: 'Vật tư vượt mức ghi 632', type: 'money', width: 150, total: true, value: (r) => Number(r.excess) || null },
    { key: 'abnormal', title: 'Nhân công, chi phí chung vượt mức ghi 632', type: 'money', width: 170, total: true, value: (r) => Number(r.abnormal) || null },
    { key: 'recovered', title: 'Thu hồi phế liệu', type: 'money', width: 130, total: true, value: (r) => Number(r.recovered) || null },
    { key: 'wip_closing', title: 'Dở dang cuối kỳ', type: 'money', width: 130 },
    { key: 'total', title: 'Tổng giá thành', type: 'money', width: 140, total: true },
  ], [year]);
  const prodCols = useMemo<Column<HistPivot>[]>(() => [
    { key: 'item_code', title: 'Mã SP', width: 90 },
    { key: 'item_name', title: 'Sản phẩm', width: 200 },
    { key: 'unit', title: 'ĐVT', width: 56 },
    ...months.map((mo, i) => ({
      key: `m${mo.month}`, title: `Giá ĐV T${mo.month}`, type: 'money', decimals: 2, width: 120,
      cellClass: (r: HistPivot) => {
        const prev = i > 0 ? (r[`m${months[i - 1].month}`] as number | undefined) : undefined;
        const cur = r[`m${mo.month}`] as number | undefined;
        return prev && cur && cur > prev * 1.05 ? 'text-err' : undefined;
      },
    }) as Column<HistPivot>),
    { key: 'quantity', title: 'SL cả năm', type: 'number', decimals: 3, width: 100 },
    { key: 'amount', title: 'Giá thành cả năm', type: 'money', width: 140, total: true },
    { key: 'avg', title: 'Giá ĐV bình quân', type: 'money', decimals: 2, width: 130, value: (r) => (r.quantity ? Math.round((r.amount / r.quantity) * 100) / 100 : 0) },
  ], [months]);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm <select className="inp tb-select" value={year} onChange={(e) => { const y = Number(e.target.value); setYear(y); load(y); }}>
          {Array.from({ length: 6 }, (_, k) => new Date().getFullYear() - k).map((y) => <option key={y} value={y}>{y}</option>)}
        </select></label>
        <button className="icon-btn" title="Làm tươi" onClick={() => load()}><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <span className="muted small">Từ các tháng đã chạy Tính giá thành. Giá đơn vị tăng trên 5% so với tháng trước tô đỏ.</span>
      </div>
      <div className="split-top">
        <DataGrid rows={months} columns={monthCols} rowKey={(r) => r.month} totalsOnTop loading={loading} storageKey="costing-history-months"
          exportName={`Gia thanh theo thang ${year}`} emptyText="Chưa tính giá thành tháng nào trong năm" />
      </div>
      <div className="split-bottom">
        <div className="panel-title">Giá thành đơn vị từng sản phẩm</div>
        <DataGrid rows={pivot} columns={prodCols} rowKey={(r) => r.item_id} loading={loading} storageKey="costing-history-products"
          exportName={`Gia thanh san pham ${year}`} emptyText="Chưa có sản phẩm" />
      </div>
    </div>
  );
}
