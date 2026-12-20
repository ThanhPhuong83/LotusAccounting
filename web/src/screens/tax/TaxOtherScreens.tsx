import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Download, FilePlus2, Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { openTradeVoucher } from '../trade/tradeTypes';
import { openVoucher } from '../cash/CashScreens';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';
import { ExportOnly } from '../../components/ExportOnly';

// ================================================================ Thuế tiêu thụ đặc biệt (01/TTĐB nháp) + thuế xuất khẩu theo hoá đơn

type ExciseItem = {
  item_code: string; item_name: string; unit: string; rate: number | null; quantity: number; sales: number; taxable: number; excise: number;
  deductible: number; payable: number;
};
type ExciseMaterial = {
  item_code: string; item_name: string; unit: string; products: string; paid_qty: number; paid_excise: number; used_qty: number; taxed_qty: number;
  covered_qty: number; deductible: number; unit_excise: number; remaining_qty: number; remaining_excise: number; shortfall_qty: number;
};
type ExciseInvoice = {
  voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; invoice_series: string | null; invoice_no: string | null;
  partner_name: string | null; item_code: string; item_name: string; unit: string; rate: number | null; quantity: number; sales: number; taxable: number;
  excise: number; export_rate: number | null; export: number;
};
type ExciseData = {
  items: ExciseItem[]; invoices: ExciseInvoice[]; materials: ExciseMaterial[]; total_sales: number; total_taxable: number; total_excise: number;
  total_deductible: number; total_payable: number; total_export: number; import_excise: number; warnings: string[]; note: string; month: boolean;
  deduction: { voucher_id: number | null; voucher_no: string | null; amount: number; account: string } | null;
};

const pct = (v: number | null) => (v === null || v === undefined ? '' : `${Number(v)}%`);

export function ExciseScreen() {
  const [params, setParams] = useState<Range>(() => takeDrill<Range>('tax/excise') ?? presetRange('month'));
  const { data, loading, ranAt, run } = useReport(() => get<ExciseData>('/tax/excise', { from: params.from, to: params.to }));
  const [busy, setBusy] = useState(false);
  const from = params.from ?? '';
  const ym = { year: Number(from.slice(0, 4)), month: Number(from.slice(5, 7)) };
  const mmyy = `${String(ym.month).padStart(2, '0')}/${ym.year}`;
  async function makeDeduction() {
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string | null; amount: number }>('/tax/excise/deduction', { ...ym, account: data?.deduction?.account ?? null });
      toast(r.voucher_no ? `Đã lập bút toán khấu trừ ${r.voucher_no}: ${fmtMoney(r.amount)}.` : 'Đã gỡ bút toán khấu trừ (không còn số được khấu trừ).');
      run();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function dropDeduction() {
    if (!(await confirmDialog(<>Xoá bút toán khấu trừ thuế TTĐB nguyên liệu tháng {mmyy} ({data?.deduction?.voucher_no})?</>, { danger: true, okText: 'Xoá' }))) return;
    setBusy(true);
    try {
      await del(`/tax/excise/deduction?year=${ym.year}&month=${ym.month}`);
      toast('Đã xoá bút toán khấu trừ.');
      run();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const itemCols = useMemo<Column<ExciseItem>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng hoá, dịch vụ chịu thuế TTĐB', width: 200 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 90, total: true },
    { key: 'sales', title: 'Doanh số bán (chưa GTGT)', type: 'money', width: 160, total: true },
    { key: 'taxable', title: 'Giá tính thuế TTĐB', type: 'money', width: 140, total: true },
    { key: 'rate', title: 'Thuế suất', width: 75, align: 'center', value: (r) => pct(r.rate) },
    { key: 'excise', title: 'Thuế TTĐB', type: 'money', width: 120, total: true },
    { key: 'deductible', title: 'Được khấu trừ', type: 'money', width: 120, total: true },
    { key: 'payable', title: 'Thuế TTĐB phải nộp', type: 'money', width: 140, total: true },
  ], []);
  // Bảng xác định thuế TTĐB được khấu trừ của nguyên liệu (số lượng theo đơn vị nguyên liệu).
  const matCols = useMemo<Column<ExciseMaterial>[]>(() => [
    { key: 'item_code', title: 'Mã nguyên liệu', width: 100 },
    { key: 'item_name', title: 'Tên nguyên liệu', width: 160 },
    { key: 'unit', title: 'ĐVT', width: 55 },
    { key: 'products', title: 'Dùng cho', width: 100 },
    { key: 'paid_qty', title: 'SL nhập có TTĐB', type: 'number', width: 105, total: true },
    { key: 'paid_excise', title: 'TTĐB đã nộp / trả', type: 'money', width: 125, total: true },
    { key: 'used_qty', title: 'SL dùng', type: 'number', width: 85, total: true },
    { key: 'taxed_qty', title: 'SL chịu TTĐB', type: 'number', width: 95, total: true },
    { key: 'unit_excise', title: 'TTĐB / đơn vị', type: 'money', width: 95 },
    { key: 'deductible', title: 'Được khấu trừ', type: 'money', width: 115, total: true },
    { key: 'remaining_qty', title: 'SL còn lại', type: 'number', width: 85, total: true },
    { key: 'remaining_excise', title: 'TTĐB còn lại', type: 'money', width: 115, total: true },
  ], []);
  const invCols = useMemo<Column<ExciseInvoice>[]>(() => [
    { key: 'posting_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'invoice_no', title: 'Số hoá đơn', width: 100, value: (r) => [r.invoice_series, r.invoice_no].filter(Boolean).join('-') },
    { key: 'partner_name', title: 'Khách hàng', width: 200 },
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'quantity', title: 'Số lượng', type: 'number', width: 90, total: true },
    { key: 'sales', title: 'Doanh số (chưa GTGT)', type: 'money', width: 140, total: true },
    { key: 'rate', title: 'TS TTĐB', width: 70, align: 'center', value: (r) => pct(r.rate) },
    { key: 'excise', title: 'Thuế TTĐB', type: 'money', width: 120, total: true },
    { key: 'export_rate', title: 'TS XK', width: 64, align: 'center', value: (r) => pct(r.export_rate) },
    { key: 'export', title: 'Thuế xuất khẩu', type: 'money', width: 120, total: true },
  ], []);
  return (
    <ReportFrame screenKey="tax/excise" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      actions={
        <ExportOnly><button className="btn" disabled={!data?.month || !data.items.length}
          title="Tệp XML tờ khai 01/TTĐB + phụ lục 01-1/TTĐB (chỉ cho đúng một tháng) — chưa đối chiếu lược đồ chính thức, thử nhập vào phần mềm kê khai trước khi nộp"
          onClick={() => download(`/tax/excise/xml?from=${params.from}&to=${params.to}`, `01TTDB_${params.from}_${params.to}.xml`).catch((e) => toast(errorText(e), 'error'))}>
          <Download size={14} /> Xuất XML
        </button></ExportOnly>
      }>
      {/* Cuộn cả vùng báo cáo: tờ khai + bảng nguyên liệu + bảng kê không bị ép mất dòng trên màn nhỏ. */}
      <div className="split-fill" style={{ overflow: 'auto', gap: 8 }}>
      <div className="report-head">
        <h2>THUẾ TIÊU THỤ ĐẶC BIỆT (mẫu 01/TTĐB — bản nháp) · THUẾ XUẤT KHẨU</h2>
        <div className="muted">Từ {fmtDate(params.from)} đến {fmtDate(params.to)} · hoá đơn bán đã ghi sổ, hàng bán bị trả lại ghi âm</div>
      </div>
      {data?.warnings.map((w) => <div key={w} className="check-strip err"><AlertTriangle size={14} /> {w}</div>)}
      {data && (
        <div className="kpis" style={{ flexShrink: 0 }}>
          <div className="kpi"><div className="kpi-label muted small">Thuế TTĐB phải nộp</div><b style={{ fontSize: 18 }}>{fmtMoney(data.total_payable)}</b>
            <div className="muted small">{data.total_deductible
              ? `thuế ${fmtMoney(data.total_excise)} − khấu trừ nguyên liệu ${fmtMoney(data.total_deductible)}`
              : `giá tính thuế ${fmtMoney(data.total_taxable)}`}</div></div>
          <div className="kpi"><div className="kpi-label muted small">Thuế xuất khẩu</div><b style={{ fontSize: 18 }}>{fmtMoney(data.total_export)}</b>
            <div className="muted small">khai trên tờ khai hải quan</div></div>
          <div className="kpi"><div className="kpi-label muted small">TTĐB khâu nhập khẩu trong kỳ</div><b style={{ fontSize: 18 }}>{fmtMoney(data.import_excise)}</b>
            <div className="muted small">tham khảo khi khấu trừ</div></div>
        </div>
      )}
      <div style={{ height: Math.min(156 + (data?.items.length ?? 1) * 33, 300), flexShrink: 0, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={data?.items ?? []} columns={itemCols} rowKey={(r) => `${r.item_code}-${r.rate}`} totalsOnTop loading={loading} storageKey="tax/excise.items"
          exportName={`To khai TTDB ${params.from}_${params.to}`} emptyText="Không có hàng hoá, dịch vụ chịu thuế TTĐB trong kỳ" />
      </div>
      {data && (data.materials.length > 0 || data.deduction) && (
        <>
          <div className="panel-title">Thuế TTĐB được khấu trừ của nguyên liệu</div>
          <div className="toolbar" style={{ padding: '0 0 6px' }}>
            {data.deduction ? (
              <span>Bút toán khấu trừ tháng {mmyy}:{' '}
                {data.deduction.voucher_id
                  ? <button type="button" className="link-btn" style={{ color: 'var(--primary-text)', fontWeight: 500 }}
                      onClick={() => openVoucher('PK', data.deduction!.voucher_id!)}>{data.deduction.voucher_no}</button>
                  : <span className="muted">(phiếu đã bị xoá)</span>}{' '}
                Nợ 3332 / Có {data.deduction.account} <b>{fmtMoney(data.deduction.amount)}</b></span>
            ) : (
              <span className="muted small">{data.month
                ? 'Chưa lập bút toán khấu trừ (Nợ 3332 / Có 632) — sổ cái TK 3332 còn ghi số TTĐB trước khấu trừ.'
                : 'Chọn đúng một tháng để lập bút toán khấu trừ.'}</span>
            )}
            {data.month && can('voucher.post') && (data.total_deductible > 0 || data.deduction) && (
              <button className="btn btn-sm" disabled={busy} onClick={makeDeduction}
                title="Phiếu kế toán ngày cuối tháng: Nợ 3332 / Có TK giá vốn số thuế được khấu trừ">
                <FilePlus2 size={13} /> {data.deduction ? 'Lập lại bút toán khấu trừ' : 'Lập bút toán khấu trừ'}
              </button>
            )}
            {data.month && can('voucher.post') && data.deduction && (
              <button className="btn btn-sm" disabled={busy} onClick={dropDeduction} title="Xoá bút toán khấu trừ"><Trash2 size={13} /></button>
            )}
          </div>
          <div style={{ height: Math.min(156 + data.materials.length * 33, 290), flexShrink: 0, display: 'flex', flexDirection: 'column' }}>
            <DataGrid rows={data.materials} columns={matCols} rowKey={(r) => r.item_code} totalsOnTop loading={loading} storageKey="tax/excise.materials"
              exportName={`TTDB nguyen lieu duoc khau tru ${params.from}_${params.to}`} emptyText="Không có nguyên liệu có TTĐB đã nộp / đã trả" />
          </div>
        </>
      )}
      <div className="panel-title">Bảng kê hoá đơn</div>
      <div style={{ flex: 1, minHeight: 280, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={data?.invoices ?? []} columns={invCols} rowKey={(r) => `${r.voucher_id}-${r.item_code}-${r.rate}-${r.quantity}`} totalsOnTop
          onOpen={(r) => openTradeVoucher(r.voucher_type, r.voucher_id)} storageKey="tax/excise.invoices"
          exportName={`Bang ke TTDB xuat khau ${params.from}_${params.to}`} emptyText="Không có hoá đơn chịu thuế TTĐB / xuất khẩu" />
      </div>
      {data && <div className="muted small fs-note">{data.note}</div>}
      </div>
    </ReportFrame>
  );
}

// ================================================================ Thuế tài nguyên (tờ khai tháng 01/TAIN nháp → phiếu kế toán Nợ chi phí / Có 3336)

type ResReturn = {
  id: number; period_start: string; description: string | null; voucher_id: number | null; voucher_no: string | null; voucher_status: string | null;
  total_tax: number; line_count: number; resources: string | null;
  /** Hạn nộp (ngày 20 tháng sau, đã lùi ngày nghỉ) — máy chủ tính. */
  due_date: string;
};
type ResLine = { resource: string; unit: string; quantity: number | null; price: number | null; rate: number | null; tax: number | null; account: string | null; job_id: number | null };

const emptyResLine = (): ResLine => ({ resource: '', unit: '', quantity: null, price: null, rate: null, tax: null, account: null, job_id: null });
const resAuto = (l: ResLine) => Math.round(((l.quantity ?? 0) * (l.price ?? 0) * (l.rate ?? 0)) / 100 + 1e-9);

export function ResourceTaxScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [rows, setRows] = useState<ResReturn[]>([]);
  const [loading, setLoading] = useState(false);
  const [edit, setEdit] = useState<number | 'new' | null>(null);
  const canPost = can('voucher.post');
  async function load() {
    setLoading(true);
    try {
      setRows(await get<ResReturn[]>('/resource-tax', { year }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [year]);
  async function remove(r: ResReturn) {
    if (!(await confirmDialog(`Xoá tờ khai thuế tài nguyên tháng ${fmtDate(r.period_start).slice(3)} và phiếu kế toán ${r.voucher_no ?? ''}?`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/resource-tax/${r.id}`);
      toast('Đã xoá tờ khai.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const cols = useMemo<Column<ResReturn>[]>(() => [
    { key: 'period_start', title: 'Tháng', width: 90, value: (r) => fmtDate(r.period_start).slice(3) },
    { key: 'resources', title: 'Loại tài nguyên', width: 340 },
    { key: 'line_count', title: 'Số dòng', type: 'number', decimals: 0, width: 80 },
    { key: 'total_tax', title: 'Thuế tài nguyên phải nộp', type: 'money', width: 170, total: true },
    { key: 'due', title: 'Hạn nộp', type: 'date', width: 100, value: (r) => r.due_date },
    {
      key: 'voucher_no', title: 'Phiếu kế toán', width: 130,
      render: (r) => (r.voucher_id ? <button type="button" className="link-btn" onClick={() => printVoucher(r.voucher_id!)}>{r.voucher_no}</button> : ''),
    },
    { key: 'description', title: 'Diễn giải', width: 260 },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))}>
          {Array.from({ length: 5 }, (_, k) => new Date().getFullYear() + 1 - k).map((y) => <option key={y} value={y}>{y}</option>)}
        </select></label>
        <button className="btn" disabled={loading} onClick={load}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={!canPost} onClick={() => setEdit('new')}><FilePlus2 size={14} /> Lập tờ khai tháng</button>
        <span className="muted small">Lưu tờ khai là lập phiếu kế toán Nợ chi phí / Có 3336 (ghi sổ). Nộp tiền ở màn Nộp thuế, loại "Thuế tài nguyên", hạn ngày 20 tháng sau (trùng ngày nghỉ thì lùi sang ngày làm việc kế tiếp).</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={cols} rowKey={(r) => String(r.id)} totalsOnTop loading={loading} storageKey="tax/resource"
          onOpen={(r) => setEdit(r.id)}
          rowMenu={(r) => [
            { label: 'Sửa tờ khai', icon: <Pencil size={14} />, onClick: () => setEdit(r.id), disabled: !canPost },
            { label: 'Xoá tờ khai', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canPost },
            'sep',
            { label: 'Xuất XML tờ khai 01/TAIN', icon: <Download size={14} />,
              onClick: () => download(`/resource-tax/${r.id}/xml`, `01TAIN_${r.period_start.slice(0, 7)}.xml`).catch((e) => toast(errorText(e), 'error')) },
          ]}
          exportName={`Thue tai nguyen ${year}`} emptyText="Chưa có tờ khai thuế tài nguyên trong năm" />
      </div>
      {edit !== null && <ResourceTaxDialog id={edit === 'new' ? null : edit} year={year} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </div>
  );
}

function ResourceTaxDialog({ id, year, onClose, onSaved }: { id: number | null; year: number; onClose: () => void; onSaved: () => void }) {
  const accounts = useCatalog('accounts');
  const jobs = useCatalog('jobs');
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const now = new Date();
  const [month, setMonth] = useState(year === now.getFullYear() ? now.getMonth() + 1 : 12);
  const [yy, setYy] = useState(year);
  const [desc, setDesc] = useState('');
  const [lines, setLines] = useState<ResLine[]>([emptyResLine()]);
  const [voucherNo, setVoucherNo] = useState<string | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const accOpts = useMemo<ComboOption[]>(() => accounts
    .filter((a) => a.is_detail && a.is_active && ['15', '24', '62', '63', '64', '81'].some((p) => a.code.startsWith(p)))
    .map((a) => ({ value: a.code, label: a.name })), [accounts]);
  useEffect(() => {
    if (id === null) return;
    get<{ header: { period_start: string; description: string | null; voucher_no: string | null }; lines: ResLine[] }>(`/resource-tax/${id}`).then((d) => {
      const [y, m] = d.header.period_start.slice(0, 10).split('-').map(Number);
      setYy(y); setMonth(m); setDesc(d.header.description ?? ''); setVoucherNo(d.header.voucher_no);
      setLines(d.lines.map((l) => {
        const x = { ...l, quantity: Number(l.quantity), price: Number(l.price), rate: Number(l.rate), tax: Number(l.tax) };
        return { ...x, tax: resAuto(x) === x.tax ? null : x.tax };
      }));
    }, (e) => setErr(errorText(e)));
  }, [id]);
  const set = (i: number, patch: Partial<ResLine>) => setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...patch } : l)));
  const total = lines.reduce((s, l) => s + (l.tax ?? resAuto(l)), 0);
  async function save() {
    setErr('');
    const clean = lines.filter((l) => l.resource.trim() || l.quantity);
    if (clean.length === 0) return setErr('Chưa nhập loại tài nguyên.');
    const body = {
      period: `${yy}-${String(month).padStart(2, '0')}-01`, description: desc.trim() || null,
      lines: clean.map((l) => ({ resource: l.resource, unit: l.unit, quantity: l.quantity ?? 0, price: l.price ?? 0, rate: l.rate ?? 0, tax: l.tax, account: l.account, job_id: l.job_id ?? null })),
    };
    setBusy(true);
    try {
      const r = id === null ? await post<{ voucher_no: string | null }>('/resource-tax', body) : await put<{ voucher_no: string | null }>(`/resource-tax/${id}`, body);
      toast(r.voucher_no ? `Đã lưu tờ khai và lập ${r.voucher_no}.` : 'Đã lưu tờ khai (không có số thuế phải nộp).');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={id === null ? 'Lập tờ khai thuế tài nguyên' : 'Sửa tờ khai thuế tài nguyên'} onClose={onClose} width={1180}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">
        Phiếu kế toán ngày cuối tháng: Nợ TK chi phí / Có 3336{voucherNo ? ` — đang là ${voucherNo}, lưu lại sẽ lập lại phiếu` : ''}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save}>Lưu và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Tháng kê khai</span>
          <span style={{ display: 'flex', gap: 6 }}>
            <select className="inp" value={month} onChange={(e) => setMonth(Number(e.target.value))}>
              {Array.from({ length: 12 }, (_, k) => k + 1).map((m) => <option key={m} value={m}>Tháng {String(m).padStart(2, '0')}</option>)}
            </select>
            <select className="inp" value={yy} onChange={(e) => setYy(Number(e.target.value))}>
              {Array.from({ length: 5 }, (_, k) => now.getFullYear() + 1 - k).map((y) => <option key={y} value={y}>{y}</option>)}
            </select>
          </span>
        </label>
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={desc} placeholder="Thuế tài nguyên tháng …" onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      <table className="lines-table" style={{ marginTop: 10 }}>
        <thead>
          <tr>
            <th style={{ width: 32 }}>#</th>
            <th style={{ minWidth: 220 }}>Loại tài nguyên</th>
            <th style={{ width: 80 }}>ĐVT</th>
            <th style={{ width: 120 }} className="num">Sản lượng chịu thuế</th>
            <th style={{ width: 130 }} className="num">Giá tính thuế</th>
            <th style={{ width: 80 }} className="num">Thuế suất %</th>
            <th style={{ width: 130 }} className="num">Thuế phải nộp</th>
            <th style={{ width: 130 }}>TK chi phí</th>
            <th style={{ width: 130 }}>Vụ việc</th>
            <th style={{ width: 32 }} />
          </tr>
        </thead>
        <tbody>
          {lines.map((l, i) => (
            <tr key={i}>
              <td className="muted center">{i + 1}</td>
              <td><input className="inp" value={l.resource} placeholder="VD: Đá xây dựng, nước mặt…" onChange={(e) => set(i, { resource: e.target.value })} /></td>
              <td><input className="inp" value={l.unit} placeholder="m3" onChange={(e) => set(i, { unit: e.target.value })} /></td>
              <td><MoneyInput value={l.quantity} decimals={3} onChange={(v) => set(i, { quantity: v })} /></td>
              <td><MoneyInput value={l.price} onChange={(v) => set(i, { price: v })} /></td>
              <td><MoneyInput value={l.rate} decimals={2} onChange={(v) => set(i, { rate: v })} /></td>
              <td><MoneyInput value={l.tax} placeholder={fmtMoney(resAuto(l))} onChange={(v) => set(i, { tax: v })} /></td>
              <td><Combo value={l.account} options={accOpts} placeholder="6278" onChange={(v) => set(i, { account: v })} showValue allowClear dropdownWidth={360} /></td>
              <td><Combo value={l.job_id ? String(l.job_id) : null} options={jobOpts} onChange={(v) => set(i, { job_id: v ? Number(v) : null })} showValue allowClear dropdownWidth={360} /></td>
              <td><button className="icon-btn" title="Xoá dòng" onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><Trash2 size={15} /></button></td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr><td /><td colSpan={5}><button className="btn btn-sm" onClick={() => setLines((ls) => [...ls, emptyResLine()])}><Plus size={14} /> Thêm dòng</button></td>
            <td className="num"><b>{fmtMoney(total)}</b></td><td colSpan={3} /></tr>
        </tfoot>
      </table>
      <p className="muted small">Thuế = sản lượng × giá tính thuế đơn vị (theo bảng giá tính thuế tài nguyên của UBND tỉnh) × thuế suất. Ô thuế để trống = tự tính (số mờ),
        ghi tay khi tờ khai khác. TK chi phí trống = 6278.</p>
    </Dialog>
  );
}
