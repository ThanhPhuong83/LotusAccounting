import { Fragment, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Calculator, CheckCircle2, ClipboardList, Download, Eye, FileText, Lightbulb, Play, Plus, Printer, RotateCcw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, openPdf, post, put } from '../../lib/api';
import { useBinStock } from '../../lib/binStock';
import { invalidate, useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';
import { openTradeVoucher } from '../trade/tradeTypes';
import { SerialPickDialog } from '../trade/SerialPickDialog';
import { FxBookRecalcDialog, fetchFxBookState, type FxBookState } from '../system/FxBookRecalcDialog';
import { ExportOnly } from '../../components/ExportOnly';
import { AbnormalCard, CapacityDialog, abnormalBody, abnormalRows, type AbnormalInfo, type AbnormalRow, type AbnormalSaved } from './AbnormalCost';
import { VAT_USES, VatAllocationDialog, vatUseLabel, type VatAdjustment, type VatAllocation, type VatSuggestion } from '../tax/VatAllocationDialog';

/** Mặc định: tháng trước (cuối kỳ thường làm sau khi hết tháng). */
function defaultMonth() {
  const t = isoToday();
  const d = new Date(Number(t.slice(0, 4)), Number(t.slice(5, 7)) - 2, 1);
  return { year: d.getFullYear(), month: d.getMonth() + 1 };
}

function MonthPicker(props: { year: number; month: number; onChange: (y: number, m: number) => void }) {
  const now = new Date().getFullYear();
  const years = Array.from({ length: 7 }, (_, i) => now - 5 + i);
  return (
    <>
      <label className="tb-field">
        Tháng
        <select className="inp tb-select" value={props.month} onChange={(e) => props.onChange(props.year, Number(e.target.value))}>
          {Array.from({ length: 12 }, (_, i) => <option key={i + 1} value={i + 1}>{String(i + 1).padStart(2, '0')}</option>)}
        </select>
      </label>
      <label className="tb-field">
        Năm
        <select className="inp tb-select" value={props.year} onChange={(e) => props.onChange(Number(e.target.value), props.month)}>
          {years.map((y) => <option key={y} value={y}>{y}</option>)}
        </select>
      </label>
    </>
  );
}

async function openVoucher(id: number | null | undefined, type?: string) {
  if (!id) return;
  try {
    if (type && openTradeVoucher(type, id)) return;
    printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

// ================================================================ Thực hiện cuối kỳ

type GenLine = { debit: string; credit: string; amount: number; description: string; job_id: number | null };
type JobStatus = {
  job: string; voucher_type: string; title: string; fresh_total: number | null; stale: boolean;
  run: { voucher_id: number | null; voucher_no: string | null; voucher2_id: number | null; voucher2_no: string | null; amount: number; run_at: string; run_by: string | null } | null;
};
type Status = { year: number; month: number; locked: boolean; jobs: JobStatus[] };

const STEP_HELP: Record<string, string> = {
  retained: 'Đầu năm: chuyển lợi nhuận chưa phân phối năm trước từ 4212 sang 4211 (ghi sổ ngày 01/01).',
  depreciation: 'Nợ TK chi phí / Có TK hao mòn 214x theo từng TSCĐ đang sử dụng.',
  allocation: 'Nợ TK chi phí / Có TK 242 theo từng công cụ dụng cụ, khoản chi phí trả trước.',
  'deferred-revenue': 'Nợ 3387 / Có TK doanh thu theo từng khoản doanh thu chưa thực hiện (Tổng hợp › Doanh thu chưa thực hiện): luỹ kế theo lịch trừ số đã phân bổ.',
  costing: 'Kết chuyển 621/622/627 sang 154 và nhập kho thành phẩm theo giá thành.',
  recalc: 'Tính lại giá xuất kho bình quân cả tháng cho hàng xuất bán, xuất dùng. Có sản xuất: chạy lại sau Tính giá thành để thành phẩm đã bán có giá vốn theo giá thành mới.',
  fxbook: 'Tỷ giá ghi sổ: sau khi sửa, xoá, huỷ hoặc ghi lùi ngày chứng từ ngoại tệ, quy đổi lại các chứng từ ngoại tệ sau đó (trước khi đánh giá tỷ giá cuối tháng).',
  fx: 'Đánh giá lại số dư ngoại tệ (tiền, phải thu, phải trả, vay) theo tỷ giá cuối tháng: lãi vào 515, lỗ vào 635; số dư VND còn lại khi nguyên tệ đã hết là chênh lệch đã thực hiện.',
  'loan-interest': 'Nợ 635 / Có 335 theo từng khế ước vay: dư nợ gốc từng ngày × lãi suất / 365 (trừ phần lãi đã ghi chi phí trong tháng).',
  'rebate-accrual': 'Trích trước chiết khấu thương mại bên bán: Nợ / Có hai TK chọn ở Tuỳ chọn đơn vị theo doanh số đã đạt × bậc đang đạt của từng thoả thuận (chưa quyết toán); tháng sau trích tiếp phần chênh, quyết toán hoàn nhập. Chưa chọn TK thì không trích.',
  'vat-offset': 'Nợ 33311 / Có 1331, 1332: bù trừ thuế đầu ra với thuế đầu vào được khấu trừ.',
  closing: 'Kết chuyển doanh thu, giá vốn, chi phí sang 911 và kết quả sang 4212.',
};

export function PeriodEndScreen() {
  const [{ year, month }, setYm] = useState(defaultMonth);
  const [status, setStatus] = useState<Status | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [preview, setPreview] = useState<{ job: JobStatus; lines: GenLine[]; total: number; notes: string[] } | null>(null);
  const [fxBook, setFxBook] = useState<FxBookState | null>(null);
  const [fxRecalc, setFxRecalc] = useState<string | null>(null);
  const canRun = can('voucher.post');

  const load = async () => {
    try {
      setStatus(await get<Status>('/period-end/status', { year, month }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
    fetchFxBookState().then(setFxBook, () => setFxBook(null));
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [year, month]);

  async function showPreview(j: JobStatus) {
    try {
      const p = await get<{ lines: GenLine[]; total: number; notes: string[] }>('/period-end/preview', { job: j.job, year, month });
      setPreview({ job: j, ...p });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function run(j: JobStatus) {
    setBusy(j.job);
    try {
      const r = await post<{ voucher_id: number | null; total: number; notes: string[] }>('/period-end/run', { job: j.job, year, month });
      toast(r.voucher_id ? `Đã lập chứng từ ${j.voucher_type}: ${fmtMoney(r.total)}.` : r.notes[0] ?? 'Không có số liệu.');
      setPreview(null);
      invalidate();
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(null);
    }
  }

  async function undo(j: JobStatus) {
    if (!(await confirmDialog(<>Huỷ <b>{j.title.toLowerCase()}</b> tháng {String(month).padStart(2, '0')}/{year}? Chứng từ {j.run?.voucher_no} sẽ bị xoá.</>, { danger: true, okText: 'Huỷ kết quả' }))) return;
    setBusy(j.job);
    try {
      if (j.job === 'costing') await del(`/costing?year=${year}&month=${month}`);
      else await post('/period-end/undo', { job: j.job, year, month });
      toast('Đã huỷ.');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(null);
    }
  }

  // Bước của phân hệ đã tắt (262) không hiện.
  const jobs = (status?.jobs ?? []).filter((j) => moduleOn(({ costing: 'production', depreciation: 'assets', allocation: 'assets', 'rebate-accrual': 'pricing' } as Record<string, string>)[j.job] ?? ''));
  const steps: (JobStatus | 'recalc' | 'fxbook')[] = [
    ...jobs.filter((j) => j.job === 'retained'),
    ...jobs.filter((j) => j.job === 'depreciation' || j.job === 'allocation' || j.job === 'deferred-revenue'),
    // Giá xuất kho trước giá thành: nguyên vật liệu xuất sản xuất (621) phải có giá đúng trước khi tính giá thành.
    'recalc',
    ...jobs.filter((j) => j.job === 'costing'),
    ...jobs.filter((j) => j.job === 'loan-interest' || j.job === 'rebate-accrual'),
    ...(fxBook?.mode === 'book' ? (['fxbook'] as const) : []),
    ...jobs.filter((j) => j.job === 'fx'),
    ...jobs.filter((j) => j.job === 'vat-offset' || j.job === 'closing'),
  ];
  const monthStart = `${year}-${String(month).padStart(2, '0')}-01`;
  const monthEnd = `${year}-${String(month).padStart(2, '0')}-${String(new Date(year, month, 0).getDate()).padStart(2, '0')}`;
  const fxDirty = fxBook?.dirty_from?.slice(0, 10) ?? null;
  /** Dấu cần tính lại nằm trong (hoặc trước) tháng đang xem → tháng này chưa xong. */
  const fxStale = fxDirty !== null && fxDirty <= monthEnd;

  return (
    <div className="split">
      <div className="toolbar">
        <MonthPicker year={year} month={month} onChange={(y, m) => setYm({ year: y, month: m })} />
        <button className="btn" onClick={load}><RotateCcw size={14} /> Tải lại</button>
        <span className="toolbar-sep" />
        <span className="muted small">Chứng từ cuối kỳ ghi sổ ngày cuối tháng. Chạy lại bao nhiêu lần cũng được: chứng từ cũ được thay bằng số liệu mới.</span>
      </div>
      <div className="split-fill page-pad">
        {status?.locked && <div className="check-strip err"><AlertTriangle size={15} /> Tháng {String(month).padStart(2, '0')}/{year} đã khoá sổ — chỉ xem được.</div>}
        <div className="pe-steps">
          {steps.map((j, i) => {
            if (j === 'fxbook')
              return (
                <div key="fxbook" className={'pe-step' + (fxStale ? ' pe-stale' : ' pe-done')}>
                  <div className="pe-no">{fxStale ? i + 1 : <CheckCircle2 size={18} />}</div>
                  <div className="pe-main">
                    <div className="pe-title">Tính lại tỷ giá ghi sổ</div>
                    <div className="muted small">{STEP_HELP.fxbook}</div>
                  </div>
                  <div className="pe-state">
                    {fxStale ? (
                      <div className="text-err small"><AlertTriangle size={12} /> Cần tính lại từ ngày {fmtDate(fxDirty!)}{fxDirty! < monthStart ? ' (tháng trước)' : ''}
                        {(fxBook?.currencies?.length ?? 0) > 1 && <> — {fxBook!.currencies!.map((d) => `${d.currency} từ ${fmtDate(d.dirty_from)}`).join(', ')}</>}.</div>
                    ) : (
                      <div>Đã khớp{fxDirty ? <span className="muted small"> · cần tính lại từ {fmtDate(fxDirty)} (sau tháng này)</span> : ''}</div>
                    )}
                    {fxBook?.recalc_at && <div className="muted small">Lần cuối: {fxBook.recalc_by_name ?? ''} · {fmtDateTime(fxBook.recalc_at)}</div>}
                  </div>
                  <div className="pe-actions">
                    <button className={'btn btn-sm' + (fxStale ? ' btn-primary' : '')} disabled={!canRun || status?.locked}
                      onClick={() => setFxRecalc(fxStale ? fxDirty : monthStart)}>
                      <Calculator size={13} /> Tính lại…
                    </button>
                  </div>
                </div>
              );
            if (j === 'recalc')
              return (
                <div key="recalc" className="pe-step">
                  <div className="pe-no">{i + 1}</div>
                  <div className="pe-main">
                    <div className="pe-title">Tính giá xuất kho</div>
                    <div className="muted small">{STEP_HELP.recalc}</div>
                  </div>
                  <div className="pe-state muted small">Chạy ở phân hệ Tồn kho</div>
                  <div className="pe-actions">
                    <button className="btn btn-sm" onClick={() => drillTo('inventory/recalc-cost', {})}>Mở màn tính giá</button>
                  </div>
                </div>
              );
            const done = !!j.run;
            return (
              <div key={j.job} className={'pe-step' + (j.stale ? ' pe-stale' : done ? ' pe-done' : '')}>
                <div className="pe-no">{done && !j.stale ? <CheckCircle2 size={18} /> : i + 1}</div>
                <div className="pe-main">
                  <div className="pe-title">{j.title} <span className="muted small">({j.voucher_type})</span></div>
                  <div className="muted small">{STEP_HELP[j.job]}</div>
                </div>
                <div className="pe-state">
                  {done ? (
                    <>
                      <div>
                        {j.run!.voucher_no ? <button className="link-btn" onClick={() => openVoucher(j.run!.voucher_id)}>{j.run!.voucher_no}</button> : <span className="muted">Không phát sinh</span>}
                        {j.run!.voucher2_no && <> · <button className="link-btn" onClick={() => openVoucher(j.run!.voucher2_id, 'NK')}>{j.run!.voucher2_no}</button></>}
                        <b className="pe-amount">{fmtMoney(j.run!.amount)}</b>
                      </div>
                      <div className="muted small">{j.run!.run_by} · {fmtDateTime(j.run!.run_at)}</div>
                      {j.stale && <div className="text-err small"><AlertTriangle size={12} /> Số liệu đã thay đổi sau lần chạy — cần chạy lại{j.fresh_total !== null && j.fresh_total !== j.run!.amount ? ` (${fmtMoney(j.fresh_total)})` : ''}.</div>}
                    </>
                  ) : (
                    <span className="muted">Chưa chạy{j.fresh_total ? ` · dự kiến ${fmtMoney(j.fresh_total)}` : ''}</span>
                  )}
                </div>
                <div className="pe-actions">
                  {j.job === 'costing' ? (
                    <button className="btn btn-sm" onClick={() => drillTo('costing/run', { year, month })}><Calculator size={13} /> Tính giá thành</button>
                  ) : (
                    <>
                      <button className="btn btn-sm" onClick={() => showPreview(j)}><Eye size={13} /> Xem trước</button>
                      <button className="btn btn-sm btn-primary" disabled={!canRun || status?.locked || busy !== null} onClick={() => run(j)}>
                        <Play size={13} /> {done ? 'Chạy lại' : 'Thực hiện'}
                      </button>
                    </>
                  )}
                  {done && (
                    <button className="btn btn-sm" disabled={!canRun || status?.locked || busy !== null} onClick={() => undo(j)} title="Xoá chứng từ đã lập">
                      <Trash2 size={13} />
                    </button>
                  )}
                </div>
              </div>
            );
          })}
        </div>
        <div className="muted small pe-foot">
          Sau khi kết chuyển, xem <button className="link-btn" onClick={() => drillTo('gl/fs-b02', {})}>Kết quả kinh doanh</button> và{' '}
          <button className="link-btn" onClick={() => drillTo('gl/fs-b01', {})}>Tình hình tài chính</button>; xong thì{' '}
          <button className="link-btn" onClick={() => drillTo('gl/periods', {})}>khoá sổ</button> tháng để tránh sửa nhầm.
        </div>
      </div>
      {fxRecalc && (
        <FxBookRecalcDialog from={fxRecalc} autoPreview={fxStale} onClose={() => { setFxRecalc(null); load(); }} onDone={() => { invalidate(); load(); }} />
      )}
      {preview && (
        <Dialog
          title={`${preview.job.title} tháng ${String(month).padStart(2, '0')}/${year} — xem trước`}
          onClose={() => setPreview(null)}
          width={760}
          footer={
            <>
              <span className="grow" />
              <button className="btn" onClick={() => setPreview(null)}>Đóng</button>
              <button className="btn btn-primary" disabled={!canRun || status?.locked || busy !== null || preview.lines.length === 0} onClick={() => run(preview.job)}>
                <Play size={14} /> {preview.job.run ? 'Chạy lại' : 'Thực hiện'}
              </button>
            </>
          }
        >
          {preview.notes.map((n) => <div key={n} className="muted small">{n}</div>)}
          <table className="plain-table">
            <thead><tr><th>Diễn giải</th><th>TK Nợ</th><th>TK Có</th><th className="r">Số tiền</th></tr></thead>
            <tbody>
              {preview.lines.map((l, i) => (
                <tr key={i}><td>{l.description}</td><td className="c">{l.debit}</td><td className="c">{l.credit}</td><td className="r">{fmtMoney(l.amount)}</td></tr>
              ))}
              {preview.lines.length === 0 && <tr><td colSpan={4} className="muted c">Không có bút toán.</td></tr>}
            </tbody>
            <tfoot><tr><td colSpan={3} className="b">Cộng</td><td className="r b">{fmtMoney(preview.total)}</td></tr></tfoot>
          </table>
        </Dialog>
      )}
    </div>
  );
}

// ================================================================ Giá thành

type CostEntryRow = { account: string; name: string; job_id: number | null; job_code: string | null; amount: number };
type PlanProduct = { job_id: number | null; item_id: number; warehouse_id: number | null; bin_id?: number | null; quantity: number; coefficient: number; norm_cost: number | null; amount: number; unit_cost: number;
  serials?: string[]; completion_id?: number | null; lot_no?: string | null; expiry_date?: string | null; receipt_no?: string | null; provisional_cost?: number | null };
type PlanPool = {
  job_id: number | null; job_code: string | null; job_name: string | null; wip_before: number; direct_cost: number; shared_cost: number;
  material: number; wip_quantity: number | null; wip_closing: number; total: number; products: PlanProduct[]; recovered?: number;
  transfer_in?: number; transfer_out?: number; output_quantity?: number | null;
  /** Đơn nhận gia công (271): phần chi phí của sản phẩm làm xong chưa giao. */
  toll_order_no?: string | null; wip_suggested?: number | null;
};
type CostingPlan = {
  mode?: CostMode; alloc_method?: 'coefficient' | 'norm'; wip_method?: 'manual' | 'material'; shared_basis?: string;
  wip_before: number; total_cost: number; wip_closing: number; total: number; products: PlanProduct[]; pools?: PlanPool[]; unassigned_wip?: number;
  /** Giờ báo cáo công đoạn trong tháng theo vụ việc khi phân bổ theo giờ (162). */
  hours?: { job_id: number; labor_hours: number; machine_hours: number }[] | null;
  /** Phụ phẩm, phế liệu thu hồi trừ vào giá thành; phần không thuộc vụ việc đang tính; vật tư vượt mức ghi 632 (266). */
  /** TK 632 đã ghi giá vốn của đơn nhận gia công (271). */
  toll_account?: string | null;
  recovered?: number; recovered_unassigned?: number; excess_total?: number; excess_account?: string | null; excess?: (ExcessKey & { quantity: number; amount: number; reason: string })[];
  /** Nhân công, chi phí chung cố định trên mức bình thường (273). */
  abnormal_total?: number; abnormal?: AbnormalSaved[];
};
/** Một khoản vật tư đã xuất trong tháng: lệnh, vật tư, TK chi phí, vụ việc. */
type ExcessKey = { order_id: number | null; material_id: number; account: string; job_id: number | null };
type ExcessSource = ExcessKey & { order_code: string | null; item_code: string; item_name: string; unit: string; job_code: string | null; quantity: number; amount: number;
  suggest_quantity: number; suggest_amount: number };
type ExcessRow = { key: string; amount: number | null; reason: string };
const exKey = (k: ExcessKey) => `${k.order_id ?? 0}:${k.material_id}:${k.account}:${k.job_id ?? 0}`;
type CostingInfo = {
  year: number; month: number; wip_before: number; total_cost: number; recovered?: number;
  abnormal?: AbnormalInfo;
  excess?: { rate: number | null; accounts: { code: string; name: string }[]; rows: ExcessSource[];
    /** Phần vượt của vật tư đã kết chuyển vào giá thành tháng trước. */
    carried: { order_code: string; item_code: string; item_name: string; unit: string; quantity: number }[] };
  costs: { account: string; name: string; amount: number }[];
  cost_entries: CostEntryRow[]; wip_entries: CostEntryRow[];
  run: { gt_voucher_no: string | null; gt_voucher_id: number | null; nk_voucher_no: string | null; nk_voucher_id: number | null; excess_voucher_id?: number | null; excess_voucher_no?: string | null; detail: CostingPlan | null;
    /** Chi phí, dở dang đã đổi sau lần tính. */
    stale?: boolean } | null;
  /** Các tháng sau đã tính giá thành (dở dang đầu kỳ phụ thuộc tháng này). */
  later?: { year: number; month: number; stale: boolean }[];
  /** Phiếu nhập thành phẩm lập khi báo hoàn thành trong tháng, theo giá tạm tính (242). */
  provisional?: { count: number; amount: number };
  /** Đơn nhận gia công (271): vụ việc của đơn, số đã giao trong tháng, số làm xong chưa giao cuối tháng. */
  toll?: { accounts: { code: string; name: string }[]; jobs: { job_id: number; order_no: string; delivered: number; waiting: number; pending: boolean }[] };
};
type ProductRow = { item_id: string | null; warehouse_id: string | null; bin_id?: string | null; quantity: number | null; coefficient: number | null; norm_cost: number | null;
  serials?: string[];
  /** Lần báo hoàn thành của lệnh sản xuất (159): thành phẩm theo dõi lô / hạn dùng nhập kho một dòng (một lô) mỗi lần hoàn thành. */
  completion_id?: number | null; lot_no?: string | null; expiry_date?: string | null;
  /** Phiếu nhập kho đã lập khi báo hoàn thành theo giá tạm tính (242) — tính giá thành chỉ thay đơn giá. */
  receipt_no?: string | null; provisional_cost?: number | null };
type PoolRow = { job_id: string | null; wip_closing: number | null; wip_quantity: number | null; output_quantity?: number | null; products: ProductRow[] };
type CostMode = 'simple' | 'job' | 'step';
/** Gợi ý phương pháp tính giá thành theo số liệu tháng (/costing/suggest). */
type CostingSuggest = {
  mode: CostMode; alloc_method: 'coefficient' | 'norm'; wip_method: 'manual' | 'material'; shared_basis: string; reasons: string[]; warnings: string[];
};
const MODE_LABEL: Record<CostMode, string> = { simple: 'Giản đơn', job: 'Theo đối tượng (vụ việc / đơn hàng / công trình)', step: 'Phân bước' };
const BASIS_LABEL: Record<string, string> = { direct: 'chi phí trực tiếp', '621': 'NVL trực tiếp', '622': 'nhân công trực tiếp',
  'labor-hours': 'giờ công (báo cáo công đoạn)', 'machine-hours': 'giờ máy (báo cáo công đoạn)', hours: '622 theo giờ công, còn lại theo giờ máy' };

const emptyProduct = (): ProductRow => ({ item_id: null, warehouse_id: null, quantity: null, coefficient: 1, norm_cost: null });
const emptyPool = (job: string | null = null): PoolRow => ({ job_id: job, wip_closing: 0, wip_quantity: 0, products: [emptyProduct()] });

/** Dựng lại ô nhập từ kết quả đã lưu (kể cả kết quả cũ chỉ có một nhóm). */
function poolsFromPlan(d: CostingPlan): PoolRow[] {
  const toRow = (p: PlanProduct): ProductRow => ({
    item_id: String(p.item_id), warehouse_id: p.warehouse_id ? String(p.warehouse_id) : null, bin_id: p.bin_id ? String(p.bin_id) : null, quantity: p.quantity,
    coefficient: p.coefficient, norm_cost: p.norm_cost ?? null, serials: p.serials ?? [],
    completion_id: p.completion_id ?? null, lot_no: p.lot_no ?? null, expiry_date: p.expiry_date ?? null, receipt_no: p.receipt_no ?? null, provisional_cost: p.provisional_cost ?? null,
  });
  if (!d.pools?.length) return [{ job_id: null, wip_closing: d.wip_closing, wip_quantity: 0, products: d.products.map(toRow) }];
  return d.pools.map((p) => ({
    job_id: p.job_id ? String(p.job_id) : null, wip_closing: p.wip_closing, wip_quantity: p.wip_quantity ?? 0, output_quantity: p.output_quantity ?? 0,
    products: p.products.length ? p.products.map(toRow) : [emptyProduct()],
  }));
}

/**
 * Vật tư vượt mức bình thường (266): phần mềm nêu vật tư vượt định mức quá mức đơn vị chấp nhận, kế toán nhập số tiền cuối cùng và lý do;
 * số đó ghi Nợ 632 / Có TK chi phí, không vào giá thành.
 */
function ExcessCard({ info, rows, setRows, account, setAccount, off, saved }: { info: NonNullable<CostingInfo['excess']>; rows: ExcessRow[]; setRows: (r: ExcessRow[]) => void;
  account: string | null; setAccount: (a: string | null) => void; off: boolean; saved: NonNullable<CostingPlan['excess']> }) {
  const src = (key: string) => info.rows.find((x) => exKey(x) === key);
  const set = (i: number, p: Partial<ExcessRow>) => setRows(rows.map((r, k) => (k === i ? { ...r, ...p } : r)));
  const n3 = (v: number) => Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 3 });
  const opts = info.rows.filter((x) => !rows.some((r) => r.key === exKey(x))).map((x) => ({ value: exKey(x), code: x.item_code, label: `${x.item_name} · ${x.order_code ?? 'không theo lệnh'}${x.job_code ? ` · ${x.job_code}` : ''}`, sub: `${n3(x.quantity)} ${x.unit}` }));
  const suggested = rows.filter((r) => Number(src(r.key)?.suggest_amount ?? 0) > 0);
  return (
    <div className="card" style={{ marginTop: 10 }} data-testid="costing-excess">
      <div className="card-title">Vật tư vượt mức bình thường, ghi thẳng giá vốn</div>
      {!off && <div className="muted small">
        {info.rate === null
          ? <>Đơn vị chưa khai mức vượt định mức còn coi là bình thường nên không có gợi ý. <button className="link-btn" onClick={() => drillTo('sys/settings', {})}>Khai ở Tuỳ chọn đơn vị</button>, hoặc thêm vật tư rồi tự nhập.</>
          : <>Gợi ý: phần xuất vượt định mức của lệnh quá {n3(info.rate)}%. Số tiền nhập ở đây ghi Nợ 632, không vào giá thành; để trống thì tính hết vào giá thành.</>}
      </div>}
      {rows.length > 0 && <table className="plain-table">
        <thead><tr><th>Vật tư</th><th>Lệnh</th><th className="r">Đã xuất trong tháng</th>{!off && <th className="r">Gợi ý vượt</th>}<th className="r" style={{ width: 130 }}>Số tiền ghi 632</th><th>Lý do</th>{!off && <th style={{ width: 32 }} />}</tr></thead>
        <tbody>{rows.map((r, i) => {
          const s = src(r.key);
          const q = off ? saved.find((x) => exKey(x) === r.key)?.quantity ?? 0 : s && r.amount && Number(s.amount) ? (Number(s.quantity) * r.amount) / Number(s.amount) : 0;
          return (
            <tr key={r.key}>
              <td>{s ? <>{s.item_code} — {s.item_name}<div className="muted small">TK {s.account}{s.job_code ? ` · ${s.job_code}` : ''}</div></> : 'Số xuất đã đổi sau lần tính'}</td>
              <td>{s?.order_code ?? ''}</td>
              <td className="r">{s && <>{n3(s.quantity)} {s.unit}<div className="muted small">{fmtMoney(s.amount)} đ</div></>}</td>
              {!off && <td className="r">{s && Number(s.suggest_amount) > 0 ? <>{n3(s.suggest_quantity)} {s.unit}<div className="muted small">{fmtMoney(s.suggest_amount)} đ</div></> : ''}</td>}
              <td className="r">{off ? fmtMoney(r.amount) : <MoneyInput value={r.amount} onChange={(v) => set(i, { amount: v })} />}{q ? <div className="muted small">{n3(q)} {s?.unit}</div> : null}</td>
              <td>{off ? r.reason : <input className="inp" value={r.reason} maxLength={500} placeholder={r.amount ? 'Bắt buộc' : ''} onChange={(e) => set(i, { reason: e.target.value })} />}</td>
              {!off && <td><button className="icon-btn" title="Bỏ dòng" onClick={() => setRows(rows.filter((_, k) => k !== i))}><Trash2 size={13} /></button></td>}
            </tr>
          );
        })}</tbody>
      </table>}
      {!off && (
        <div className="row-inline">
          {suggested.length > 0 && <button className="btn btn-sm" data-testid="excess-suggest" onClick={() => setRows(rows.map((r) => { const s = src(r.key); return s && Number(s.suggest_amount) > 0 ? { ...r, amount: Number(s.suggest_amount) } : r; }))}>Lấy theo gợi ý</button>}
          {opts.length > 0 && <span className="w-220" data-testid="excess-add"><Combo value={null} options={opts} dropdownWidth={460} placeholder="Thêm vật tư khác…" onChange={(v) => v && setRows([...rows, { key: v, amount: null, reason: '' }])} /></span>}
          {info.accounts.length > 1 && <label className="tb-field">Ghi vào TK <select className="inp tb-select" value={account ?? ''} onChange={(e) => setAccount(e.target.value || null)}>
            <option value="">Chọn TK 632</option>{info.accounts.map((a) => <option key={a.code} value={a.code}>{a.code} – {a.name}</option>)}</select></label>}
        </div>
      )}
      {!off && info.carried.map((c) => (
        <div className="muted small" key={c.order_code + c.item_code}>Lệnh {c.order_code}: {c.item_code} vượt {n3(c.quantity)} {c.unit} đã nằm trong giá thành tháng trước, muốn ghi 632 thì tính lại tháng đó.</div>
      ))}
    </div>
  );
}

export function CostingScreen() {
  const [{ year, month }, setYm] = useState(() => {
    const d = takeDrill<{ year?: number; month?: number }>('costing/run');
    return d?.year && d?.month ? { year: d.year, month: d.month } : defaultMonth();
  });
  const [info, setInfo] = useState<CostingInfo | null>(null);
  const [mode, setMode] = useState<CostMode>('simple');
  const byJob = mode !== 'simple';
  const steps = mode === 'step';
  const [allocMethod, setAllocMethod] = useState<'coefficient' | 'norm'>('coefficient');
  const [wipMethod, setWipMethod] = useState<'manual' | 'material'>('manual');
  const [basis, setBasis] = useState('direct');
  const [pools, setPools] = useState<PoolRow[]>([emptyPool()]);
  const [exRows, setExRows] = useState<ExcessRow[]>([]);
  const [abRows, setAbRows] = useState<AbnormalRow[]>([]);
  const [capOpen, setCapOpen] = useState(false);
  const [exAcc, setExAcc] = useState<string | null>(null);
  const [tollAcc, setTollAcc] = useState<string | null>(null);
  const [plan, setPlan] = useState<CostingPlan | null>(null);
  const [planErr, setPlanErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [suggest, setSuggest] = useState<CostingSuggest | null>(null);
  const [whyOpen, setWhyOpen] = useState(false);
  useEffect(() => {
    get<CostingSuggest>('/costing/suggest', { year, month }).then(setSuggest, () => setSuggest(null));
  }, [year, month]);
  const items = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const jobs = useCatalog('jobs');
  const itemOpts = useMemo<ComboOption[]>(
    () => items.filter((i) => i.is_active && (i.item_type === 'finished' || i.item_type === 'goods')).map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })),
    [items],
  );
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  // Vị trí để thành phẩm nhập kho (150) — tồn vị trí tại cuối tháng; kho trống = kho mặc định.
  const bs = useBinStock(`${year}-${String(month).padStart(2, '0')}-${String(new Date(year, month, 0).getDate()).padStart(2, '0')}`);
  const whOfRow = (p: ProductRow) => (p.warehouse_id ? Number(p.warehouse_id) : bs.defaultWh);
  // Thành phẩm theo dõi serial: serial nhập kho (phiếu nhập luôn ghi sổ nên cần đủ serial).
  const isSerial = (id: string | null) => !!id && !!items.find((x) => x.id === Number(id))?.track_serial;
  const [serialOf, setSerialOf] = useState<{ pool: number; row: number } | null>(null);
  const monthEnd = `${year}-${String(month).padStart(2, '0')}-${String(new Date(year, month, 0).getDate()).padStart(2, '0')}`;
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const canRun = can('voucher.post');
  const done = info?.run?.detail ?? null;

  /** keep: vừa huỷ kết quả của chính tháng này — giữ số vật tư vượt mức đã nhập. */
  const load = async (keep = false) => {
    try {
      const r = await get<CostingInfo>('/costing', { year, month });
      setInfo(r);
      const d = r.run?.detail;
      const known = new Set((r.excess?.rows ?? []).map(exKey));
      setExRows((cur) => {
        if (d) return (d.excess ?? []).map((x) => ({ key: exKey(x), amount: Number(x.amount), reason: x.reason }));
        const kept = keep ? cur.filter((x) => known.has(x.key)) : [];
        return [...kept, ...(r.excess?.rows ?? []).filter((x) => Number(x.suggest_amount) > 0 && !kept.some((k) => k.key === exKey(x))).map((x) => ({ key: exKey(x), amount: null, reason: '' }))];
      });
      setTollAcc((a) => d?.toll_account ?? (r.toll?.accounts.length === 1 ? r.toll.accounts[0].code : a));
      setAbRows((cur) => (d ? abnormalRows(r.abnormal, d.abnormal ?? []) : keep ? cur.filter((x) => r.abnormal?.rows.some((s) => `${s.kind}:${s.account}:${s.job_id ?? 0}` === x.key)) : abnormalRows(r.abnormal, undefined)));
      setExAcc((a) => d?.excess_account ?? (r.excess?.accounts.length === 1 ? r.excess.accounts[0].code : keep ? a : null));
      if (d) {
        setMode(d.mode ?? 'simple');
        setAllocMethod(d.alloc_method ?? 'coefficient');
        setWipMethod(d.wip_method ?? 'manual');
        setBasis(d.shared_basis ?? 'direct');
        setPools(poolsFromPlan(d));
        setPlan(d);
      } else {
        setPlan(null);
        // Theo vụ việc: gợi ý sẵn các vụ việc có chi phí hoặc dở dang trong tháng.
        const ids = [...new Set([...r.cost_entries, ...r.wip_entries].map((c) => c.job_id).filter((j): j is number => j != null))];
        setPools((cur) => (mode !== 'simple' && cur.every((p) => !p.job_id) && ids.length ? ids.map((j) => emptyPool(String(j))) : cur));
      }
    } catch (e) {
      toast(errorText(e), 'error');
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [year, month]);

  const exSource = (key: string) => info?.excess?.rows.find((x) => exKey(x) === key);
  const tollOf = (job: string | null) => (mode === 'job' && job ? info?.toll?.jobs.find((t) => t.job_id === Number(job)) : undefined);
  const body = () => ({
    toll_account: tollAcc,
    excess_account: exAcc,
    abnormal: abnormalBody(info?.abnormal, abRows),
    excess: exRows.flatMap((x) => { const s = exSource(x.key); return s && x.amount ? [{ order_id: s.order_id, material_id: s.material_id, account: s.account, job_id: s.job_id, amount: x.amount, reason: x.reason.trim() || null }] : []; }),
    year, month, mode, alloc_method: allocMethod, wip_method: wipMethod, shared_basis: basis,
    wip_closing: pools[0]?.wip_closing ?? 0, wip_quantity: pools[0]?.wip_quantity ?? 0,
    products: mode === 'simple' ? toProducts(pools[0]?.products ?? []) : [],
    pools: byJob
      ? pools.filter((p) => p.job_id).map((p) => ({ job_id: Number(p.job_id), wip_closing: p.wip_closing ?? 0, wip_quantity: p.wip_quantity ?? 0, output_quantity: p.output_quantity ?? 0, products: tollOf(p.job_id) ? [] : toProducts(p.products) }))
      : null,
  });
  function toProducts(rows: ProductRow[]) {
    return rows.filter((p) => p.item_id && (p.quantity ?? 0) > 0).map((p) => ({
      item_id: Number(p.item_id), warehouse_id: p.warehouse_id ? Number(p.warehouse_id) : null, quantity: p.quantity,
      bin_id: p.bin_id && bs.whHasBins(p.warehouse_id ? Number(p.warehouse_id) : bs.defaultWh) ? Number(p.bin_id) : null,
      coefficient: p.coefficient || 1, norm_cost: p.norm_cost,
      serials: isSerial(p.item_id) ? p.serials ?? [] : [],
      completion_id: p.completion_id ?? null, lot_no: p.lot_no ?? null, expiry_date: p.expiry_date ?? null,
    }));
  }

  /** SL hoàn thành trong tháng từ lệnh sản xuất: giản đơn — một nhóm; theo vụ việc / phân bước — vào nhóm của vụ việc của lệnh (thêm nhóm nếu chưa có). */
  async function fromOrders() {
    try {
      const rows = await get<{ job_id: number | null; item_id: number; warehouse_id: number | null; quantity: number; orders: string;
        completion_id: number | null; lot_no: string | null; expiry_date: string | null; receipt_no: string | null; provisional_cost: number | null }[]>(
        '/production-orders/completions', { year, month });
      if (rows.length === 0) return toast('Tháng này chưa có lệnh sản xuất báo hoàn thành.', 'error');
      const toRow = (r: (typeof rows)[number]): ProductRow => {
        const bin = bs.suggest(r.item_id, r.warehouse_id ?? bs.defaultWh, true);
        return { item_id: String(r.item_id), warehouse_id: r.warehouse_id ? String(r.warehouse_id) : null, bin_id: bin ? String(bin) : null,
          quantity: Number(r.quantity), coefficient: 1, norm_cost: null, completion_id: r.completion_id, lot_no: r.lot_no, expiry_date: r.expiry_date,
          receipt_no: r.receipt_no, provisional_cost: r.provisional_cost };
      };
      const orders = [...new Set(rows.flatMap((r) => r.orders.split(', ')))].join(', ');
      if (!byJob) {
        setPools((cur) => [{ ...(cur[0] ?? emptyPool()), products: rows.map(toRow) }]);
        return toast(`Đã lấy SL hoàn thành từ lệnh ${orders}.`);
      }
      const noJob = rows.filter((r) => r.job_id == null);
      setPools((cur) => {
        const next = cur.filter((p) => p.job_id).map((p) => ({ ...p }));
        for (const job of [...new Set(rows.filter((r) => r.job_id != null).map((r) => String(r.job_id)))]) {
          const list = rows.filter((r) => String(r.job_id) === job).map(toRow);
          const k = next.findIndex((p) => p.job_id === job);
          if (k >= 0) next[k] = { ...next[k], products: list };
          else next.push({ ...emptyPool(job), products: list });
        }
        return next.length ? next : [emptyPool()];
      });
      toast(noJob.length ? `Đã lấy SL từ lệnh ${orders}; ${noJob.length} dòng của lệnh không gắn vụ việc bị bỏ qua (tính theo vụ việc).` : `Đã lấy SL hoàn thành từ lệnh ${orders}.`,
        noJob.length ? 'error' : 'ok');
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  // Xem trước: máy chủ tính đúng như khi chạy (tập hợp, phân bổ chi phí chung, dở dang, chia giá thành).
  const key = JSON.stringify(body());
  useEffect(() => {
    if (done || !info) return;
    const t = setTimeout(() => {
      post<CostingPlan>('/costing/preview', JSON.parse(key)).then((r) => { setPlan(r); setPlanErr(''); }, (e) => { setPlan(null); setPlanErr(errorText(e)); });
    }, 300);
    return () => clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, done, info]);

  async function runIt() {
    setBusy(true);
    try {
      const r = await post<{ repriced: number; warning: string | null }>('/costing/run', body());
      if (r?.warning) toast(r.warning, 'error');
      else toast(r?.repriced ? `Đã tính giá thành; ${r.repriced} phiếu nhập giá tạm tính đã lấy giá thực tế, giá vốn trong tháng đã tính lại.` : 'Đã tính giá thành và nhập kho thành phẩm.');
      invalidate();
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  async function undo() {
    if (!(await confirmDialog('Huỷ kết quả tính giá thành tháng này? Chứng từ kết chuyển, chứng từ vật tư vượt mức và phiếu nhập kho thành phẩm do tính giá thành lập sẽ bị xoá; phiếu nhập khi báo hoàn thành trở về giá tạm tính (chạy lại Tính giá xuất kho nếu chưa tính lại giá thành ngay).', { danger: true, okText: 'Huỷ kết quả' }))) return;
    try {
      await del(`/costing?year=${year}&month=${month}`);
      toast('Đã huỷ.');
      invalidate();
      await load(true);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  function changeMode(m: CostMode) {
    setMode(m);
    if (m === 'simple') setPools([emptyPool()]);
    else {
      const ids = [...new Set([...(info?.cost_entries ?? []), ...(info?.wip_entries ?? [])].map((c) => c.job_id).filter((j): j is number => j != null))];
      setPools(ids.length ? ids.map((j) => emptyPool(String(j))) : [emptyPool()]);
    }
  }
  function applySuggest(s: CostingSuggest) {
    if (s.mode !== mode) changeMode(s.mode);
    setAllocMethod(s.alloc_method);
    setWipMethod(s.wip_method);
    setBasis(s.shared_basis);
    toast('Đã áp dụng phương pháp gợi ý — kiểm tra lại đối tượng, thành phẩm, dở dang trước khi tính.');
  }
  const suggestSame = !!suggest && suggest.mode === mode && suggest.alloc_method === allocMethod && suggest.wip_method === wipMethod
    && (mode === 'simple' || suggest.shared_basis === basis);
  const setPool = (i: number, patch: Partial<PoolRow>) => setPools(pools.map((p, k) => (k === i ? { ...p, ...patch } : p)));
  /** Hệ số / giá định mức: dòng theo lần báo hoàn thành thì áp cho mọi dòng cùng thành phẩm của nhóm (một thành phẩm một hệ số). */
  const setRate = (i: number, j: number, patch: Partial<ProductRow>) => setPools((cur) => cur.map((p, k) => (k !== i ? p : {
    ...p, products: p.products.map((x, n) => (n === j || (p.products[j].completion_id && x.completion_id && x.item_id === p.products[j].item_id) ? { ...x, ...patch } : x)) })));
  const setProd = (i: number, j: number, patch: Partial<ProductRow>) =>
    setPool(i, { products: pools[i].products.map((p, k) => (k === j ? { ...p, ...patch } : p)) });

  const planPool = (i: number): PlanPool | null => {
    if (!plan) return null;
    if (mode === 'simple') return plan.pools?.[0] ?? { job_id: null, job_code: null, job_name: null, wip_before: plan.wip_before, direct_cost: plan.total_cost, shared_cost: 0, material: 0, wip_quantity: null, wip_closing: plan.wip_closing, total: plan.total, products: plan.products };
    const id = Number(pools[i].job_id);
    return plan.pools?.find((p) => p.job_id === id) ?? null;
  };
  const totals = plan ?? (done as CostingPlan | null);
  // Phần do thu hồi không ghi vụ việc có cảnh báo riêng.
  const strayWip = (totals?.unassigned_wip ?? 0) + (totals?.recovered_unassigned ?? 0);
  const off = !!done;
  const jobEntries = info?.cost_entries ?? [];

  return (
    <div className="split">
      <div className="toolbar">
        <MonthPicker year={year} month={month} onChange={(y, m) => setYm({ year: y, month: m })} />
        <span className="toolbar-sep" />
        <label className="tb-field">
          Đối tượng
          <select className="inp tb-select" value={mode} disabled={off} onChange={(e) => changeMode(e.target.value as CostMode)}>
            <option value="simple">Giản đơn (cả kỳ)</option>
            <option value="job">Theo vụ việc</option>
            <option value="step">Phân bước (bán thành phẩm)</option>
          </select>
        </label>
        <label className="tb-field">
          Chia giá thành
          <select className="inp tb-select" value={allocMethod} disabled={off} onChange={(e) => setAllocMethod(e.target.value as 'coefficient' | 'norm')}>
            <option value="coefficient">Theo hệ số</option>
            <option value="norm">Theo định mức</option>
          </select>
        </label>
        <label className="tb-field">
          Dở dang cuối kỳ
          <select className="inp tb-select" value={wipMethod} disabled={off} onChange={(e) => setWipMethod(e.target.value as 'manual' | 'material')}>
            <option value="manual">Nhập số tiền</option>
            <option value="material">Theo NVL trực tiếp</option>
          </select>
        </label>
        {byJob && (
          <label className="tb-field">
            Phân bổ chi phí chung theo
            <select className="inp tb-select" value={basis} disabled={off} onChange={(e) => setBasis(e.target.value)}>
              <option value="direct">Chi phí trực tiếp</option>
              <option value="621">NVL trực tiếp (621)</option>
              <option value="622">Nhân công trực tiếp (622)</option>
              <option value="labor-hours">Giờ công thực tế (báo cáo công đoạn)</option>
              <option value="machine-hours">Giờ máy thực tế (báo cáo công đoạn)</option>
              <option value="hours">622 theo giờ công, 621 / 623 / 627 theo giờ máy</option>
            </select>
          </label>
        )}
        {!off && (
          <button className="btn" onClick={() => void fromOrders()} title="Điền thành phẩm hoàn thành trong tháng từ báo cáo hoàn thành của lệnh sản xuất">
            <ClipboardList size={14} /> Lấy SL hoàn thành từ lệnh sản xuất
          </button>
        )}
      </div>
      <div className="split-fill page-pad">
        {off && info?.run?.stale && (
          <div className="check-strip warn" style={{ marginBottom: 10 }} data-testid="costing-stale">
            <AlertTriangle size={14} /> <span>Chi phí hoặc dở dang đã thay đổi sau lần tính (chứng từ 621, 622, 623, 627, 154 được thêm, sửa, xoá) — kết quả dưới đây không còn đúng.
            Bấm <b>Huỷ để tính lại</b> rồi tính lại, sau đó tính lại giá xuất kho.</span>
          </div>
        )}
        {(info?.later?.length ?? 0) > 0 && (
          <div className={'check-strip ' + (info!.later!.some((x) => x.stale) ? 'warn' : '')} style={{ marginBottom: 10 }} data-testid="costing-later">
            <AlertTriangle size={14} /> <span>Tháng sau đã tính giá thành:{' '}
            {info!.later!.map((x, i) => (
              <span key={`${x.year}-${x.month}`}>{i > 0 && ', '}
                <button className={'link-btn' + (x.stale ? ' text-err' : '')} onClick={() => setYm({ year: x.year, month: x.month })}>
                  {String(x.month).padStart(2, '0')}/{x.year}{x.stale ? ' (cần tính lại)' : ''}
                </button>
              </span>
            ))}. Tính lại tháng này thì kiểm tra và tính lại lần lượt các tháng đó.</span>
          </div>
        )}
        {!off && suggest && (
          <div className={'check-strip ' + (suggest.warnings.length ? 'warn' : 'ok')} style={{ marginBottom: 10 }} data-testid="costing-suggest">
            <Lightbulb size={14} />
            <span>
              Gợi ý: <b>{MODE_LABEL[suggest.mode]}</b> · chia giá thành {suggest.alloc_method === 'norm' ? 'theo định mức' : 'theo hệ số'}
              {' '}· dở dang {suggest.wip_method === 'material' ? 'theo NVL trực tiếp' : 'nhập số tiền'}
              {suggest.mode !== 'simple' && <> · chi phí chung theo {BASIS_LABEL[suggest.shared_basis] ?? suggest.shared_basis}</>}
              {suggestSame && <span className="muted"> (đang dùng)</span>}
            </span>
            <button className="link-btn" onClick={() => setWhyOpen((v) => !v)}>{whyOpen ? 'Ẩn lý do' : 'Vì sao?'}</button>
            {!suggestSame && <button className="btn btn-sm" onClick={() => applySuggest(suggest)}>Áp dụng gợi ý</button>}
            {(whyOpen || suggest.warnings.length > 0) && (
              <ul style={{ flexBasis: '100%', margin: '2px 0 0 18px', padding: 0 }}>
                {whyOpen && suggest.reasons.map((r, i) => <li key={'r' + i}>{r}</li>)}
                {suggest.warnings.map((w, i) => <li key={'w' + i}><AlertTriangle size={12} /> {w}</li>)}
              </ul>
            )}
          </div>
        )}
        <div className="costing-grid">
          <div className="card">
            <div className="card-title"><Calculator size={16} /> Chi phí sản xuất tháng {String(month).padStart(2, '0')}/{year}</div>
            <table className="plain-table">
              <tbody>
                <tr><td>Dở dang đầu kỳ (dư Nợ TK 154)</td><td className="r">{fmtMoney(totals?.wip_before ?? info?.wip_before ?? 0)}</td></tr>
                {!off && jobEntries.map((c, i) => (
                  <tr key={i}><td>{c.account} – {c.name}{byJob && <span className="muted"> · {c.job_code ?? 'chi phí chung'}</span>}</td><td className="r">{fmtMoney(c.amount)}</td></tr>
                ))}
                {off && <tr><td>Chi phí trong kỳ đã kết chuyển ({info?.run?.gt_voucher_no})</td><td className="r">{fmtMoney(done!.total_cost)}</td></tr>}
                {!off && (totals?.excess_total ?? 0) > 0 && <tr><td>Trừ: vật tư vượt mức ghi {totals!.excess_account}</td><td className="r">−{fmtMoney(totals!.excess_total!)}</td></tr>}
                <tr className="b"><td>Tổng chi phí trong kỳ</td><td className="r">{fmtMoney(totals?.total_cost ?? info?.total_cost ?? 0)}</td></tr>
                {(totals?.recovered ?? info?.recovered ?? 0) !== 0 && <tr data-testid="costing-recovered"><td>Trừ: thu hồi phụ phẩm, phế liệu</td><td className="r">−{fmtMoney(totals?.recovered ?? info?.recovered ?? 0)}</td></tr>}
                <tr><td>Dở dang cuối kỳ</td><td className="r">{totals ? fmtMoney(totals.wip_closing) : '—'}</td></tr>
                <tr className="b total-row"><td>Tổng giá thành sản phẩm hoàn thành</td><td className="r">{totals ? fmtMoney(totals.total) : '—'}</td></tr>
                {!off && (totals?.abnormal_total ?? 0) > 0 && <tr data-testid="costing-abnormal-total"><td>Trừ: nhân công, chi phí chung vượt mức ghi {totals!.excess_account}</td><td className="r">−{fmtMoney(totals!.abnormal_total!)}</td></tr>}
                {off && (done!.abnormal_total ?? 0) > 0 && <tr className="muted"><td>Nhân công, chi phí chung vượt mức đã ghi {done!.excess_account}, ngoài giá thành</td><td className="r">{fmtMoney(done!.abnormal_total!)}</td></tr>}
                {off && (done!.excess_total ?? 0) > 0 && <tr className="muted"><td>Vật tư vượt mức đã ghi {done!.excess_account}, ngoài giá thành</td><td className="r">{fmtMoney(done!.excess_total!)}</td></tr>}
              </tbody>
            </table>
            {!off && (info?.cost_entries.length ?? 0) === 0 && (info?.wip_before ?? 0) === 0 && <div className="muted small">Tháng này chưa có chi phí 621/622/623/627 hay dở dang đầu kỳ.</div>}
            {byJob && strayWip !== 0 && (
              <div className="check-strip warn"><AlertTriangle size={14} /> Dở dang 154 không thuộc vụ việc đang tính: {fmtMoney(strayWip)} (giữ nguyên trên 154).</div>
            )}
            {byJob && (totals?.recovered_unassigned ?? 0) !== 0 && (
              <div className="check-strip warn"><AlertTriangle size={14} /> Thu hồi phụ phẩm, phế liệu không thuộc vụ việc đang tính: {fmtMoney(totals!.recovered_unassigned!)}, chưa trừ vào giá thành nào. Ghi vụ việc trên phiếu thu hồi rồi tính lại.</div>
            )}
            <div className="muted small">
              {wipMethod === 'material'
                ? 'Dở dang cuối kỳ = (dở dang đầu kỳ + NVL trực tiếp − thu hồi) × SL dở dang / (SL hoàn thành quy đổi + SL dở dang).'
                : 'Giá thành = dở dang đầu kỳ + chi phí trong kỳ − thu hồi phụ phẩm, phế liệu − dở dang cuối kỳ.'}
              {byJob && ' Chi phí ghi đúng vụ việc là chi phí trực tiếp; chi phí không có vụ việc là chi phí chung, được phân bổ cho các vụ việc.'}
              {steps && ' Phân bước: mỗi bước là một vụ việc, theo thứ tự từ trên xuống; giá thành bán thành phẩm bước trước chuyển hết sang bước sau, chỉ bước cuối nhập kho thành phẩm.'}
            </div>
          </div>
          <div>
            {pools.map((pool, i) => {
              const pp = planPool(i);
              const semi = steps && i < pools.length - 1;
              const toll = tollOf(pool.job_id);
              return (
                <div className="card" key={i}>
                  <div className="card-title">
                    {byJob ? (
                      <span className="row-inline">
                        {steps ? `Bước ${i + 1}` : 'Vụ việc'}
                        <span className="w-220"><Combo value={pool.job_id} options={jobOpts} onChange={(v) => setPool(i, { job_id: v })} disabled={off} placeholder="Chọn vụ việc" ariaLabel={steps ? `Vụ việc bước ${i + 1}` : 'Vụ việc'} /></span>
                        {!off && pools.length > 1 && <button className="icon-btn" title="Bỏ vụ việc" onClick={() => setPools(pools.filter((_, k) => k !== i))}><Trash2 size={13} /></button>}
                      </span>
                    ) : 'Sản phẩm hoàn thành nhập kho'}
                  </div>
                  {byJob && pp && (
                    <div className="muted small">
                      Dở dang đầu {fmtMoney(pp.wip_before)}{pp.transfer_in ? <> · BTP bước trước {fmtMoney(pp.transfer_in)}</> : null} · trực tiếp {fmtMoney(pp.direct_cost)} · chung phân bổ {fmtMoney(pp.shared_cost)}
                      {(() => { const hh = plan?.hours?.find((x) => x.job_id === pp.job_id); return hh ? <> (giờ công {fmtMoney(hh.labor_hours, 2)}, giờ máy {fmtMoney(hh.machine_hours, 2)})</> : null; })()}{pp.recovered ? <> · thu hồi −{fmtMoney(pp.recovered)}</> : null} · dở dang cuối {fmtMoney(pp.wip_closing)} ·{' '}
                      <b>{semi ? 'giá thành BTP chuyển bước sau' : 'giá thành'} {fmtMoney(pp.total)}</b>
                    </div>
                  )}
                  <div className="row-inline">
                    {wipMethod === 'manual' ? (
                      <label className="tb-field">Dở dang cuối kỳ <MoneyInput value={pool.wip_closing} onChange={(v) => setPool(i, { wip_closing: v })} disabled={off} className="w-160" /></label>
                    ) : (
                      <label className="tb-field">SL dở dang (quy đổi) <MoneyInput value={pool.wip_quantity} decimals={3} onChange={(v) => setPool(i, { wip_quantity: v })} disabled={off} className="w-160" /></label>
                    )}
                    {semi && wipMethod === 'material' && (
                      <label className="tb-field">SL bán thành phẩm hoàn thành <MoneyInput value={pool.output_quantity ?? 0} decimals={3} onChange={(v) => setPool(i, { output_quantity: v })} disabled={off} className="w-160" /></label>
                    )}
                  </div>
                  {toll ? (
                    <div data-testid="costing-toll">
                      <div className="muted small">Đơn nhận gia công {toll.order_no}: trong tháng đã giao {fmtMoney(toll.delivered, 3)}, làm xong chưa giao {fmtMoney(toll.waiting, 3)}. Sản phẩm là hàng của khách nên không nhập kho, giá thành ghi Nợ 632 / Có 154.</div>
                      {!off && wipMethod === 'manual' && pp?.wip_suggested != null && Number(pp.wip_suggested) !== Number(pool.wip_closing ?? 0) && (
                        <div className="small">Dở dang của phần làm xong chưa giao: {fmtMoney(pp.wip_suggested)} <button className="link-btn" onClick={() => setPool(i, { wip_closing: Number(pp.wip_suggested) })} data-testid="costing-toll-wip">Dùng số này</button> <span className="muted">Còn hàng đang làm trên chuyền thì cộng thêm.</span></div>
                      )}
                      {(info?.toll?.accounts.length ?? 0) > 1 && (
                        <label className="tb-field">Ghi giá vốn vào <select className="inp tb-select" value={tollAcc ?? ''} disabled={off} onChange={(e) => setTollAcc(e.target.value || null)} data-testid="costing-toll-acc">
                          <option value="">Chọn TK 632</option>{info!.toll!.accounts.map((a) => <option key={a.code} value={a.code}>{a.code} – {a.name}</option>)}</select></label>
                      )}
                    </div>
                  ) : semi ? <div className="muted small">Bước trung gian: không nhập kho, giá thành chuyển sang bước {i + 2}.</div> : <>
                  <table className="plain-table">
                    <thead>
                      <tr>
                        <th>Thành phẩm</th><th>Kho</th>{bs.hasBins && <th title="Vị trí (ngăn / kệ) để thành phẩm nhập kho; trống = chưa xếp vị trí">Vị trí</th>}<th className="r">Số lượng</th>
                        <th className="r">{allocMethod === 'norm' ? 'Giá ĐM / SP' : 'Hệ số'}</th>
                        {pool.products.some((x) => isSerial(x.item_id)) && <th title="Serial thành phẩm nhập kho">Serial</th>}
                        <th className="r">Giá thành</th><th className="r">Đơn giá</th><th />
                      </tr>
                    </thead>
                    <tbody>
                      {pool.products.map((p, j) => {
                        const k = pool.products.filter((x) => x.item_id && (x.quantity ?? 0) > 0).indexOf(p);
                        const r = k >= 0 ? pp?.products[k] : undefined;
                        return (
                          <tr key={j}>
                            <td className="w-220"><Combo value={p.item_id} options={itemOpts} disabled={off || !!p.receipt_no} placeholder="Chọn thành phẩm" ariaLabel={`Thành phẩm dòng ${j + 1}`}
                              onChange={(v) => { const b = bs.suggest(v ? Number(v) : null, whOfRow(p), true); setProd(i, j, { item_id: v, bin_id: b ? String(b) : null, completion_id: null, lot_no: null, expiry_date: null, receipt_no: null, provisional_cost: null }); }} />
                              {p.receipt_no && (
                                <div className="acc-hint" style={{ whiteSpace: 'normal' }} data-testid="costing-receipt" title="Đã nhập kho khi báo hoàn thành — tính giá thành chỉ thay đơn giá tạm tính bằng giá thực tế">
                                  Đã nhập kho {p.receipt_no} · giá tạm tính {fmtMoney(p.provisional_cost ?? 0, 2)}
                                </div>
                              )}
                              {(p.lot_no || (p.completion_id && !p.receipt_no)) && (
                                <div className="acc-hint" data-testid="costing-lot" title="Nhập kho theo lần báo hoàn thành của lệnh sản xuất — giữ đúng số lượng của lần hoàn thành">
                                  Lô {p.lot_no ?? 'tự sinh'}{p.expiry_date ? ` · HSD ${fmtDate(p.expiry_date)}` : ''}{p.completion_id ? ' · theo lần báo hoàn thành' : ''}
                                </div>
                              )}</td>
                            <td style={{ minWidth: 110 }}><Combo value={p.warehouse_id} options={whOpts} disabled={off || !!p.receipt_no} placeholder="Kho chính" showValue allowClear ariaLabel={`Kho nhập dòng ${j + 1}`}
                              onChange={(v) => { const b = bs.suggest(p.item_id ? Number(p.item_id) : null, v ? Number(v) : bs.defaultWh, true); setProd(i, j, { warehouse_id: v, bin_id: b ? String(b) : null }); }} /></td>
                            {bs.hasBins && <td style={{ minWidth: 100 }}>{!p.receipt_no && bs.whHasBins(whOfRow(p))
                              ? <Combo value={p.bin_id ?? null} options={bs.options(whOfRow(p), p.item_id ? Number(p.item_id) : null, p.bin_id ? Number(p.bin_id) : null)} disabled={off}
                                  placeholder="Chưa xếp vị trí" showValue allowClear dropdownWidth={300} onChange={(v) => setProd(i, j, { bin_id: v })} ariaLabel={`Vị trí kho dòng ${j + 1}`} />
                              : <span className="muted small">—</span>}</td>}
                            <td className="r"><MoneyInput value={p.quantity} decimals={3} onChange={(v) => setProd(i, j, { quantity: v })} disabled={off || !!p.receipt_no} ariaLabel={`Số lượng hoàn thành dòng ${j + 1}`} /></td>
                            <td className="r">
                              {allocMethod === 'norm'
                                ? <MoneyInput value={p.norm_cost} decimals={2} onChange={(v) => setRate(i, j, { norm_cost: v })} disabled={off} ariaLabel={`Giá định mức dòng ${j + 1}`}
                                    placeholder={r?.norm_cost ? `${fmtMoney(r.norm_cost, 2)} (danh mục)` : 'Theo danh mục'} />
                                : <MoneyInput value={p.coefficient} decimals={2} onChange={(v) => setRate(i, j, { coefficient: v })} disabled={off} ariaLabel={`Hệ số dòng ${j + 1}`} />}
                            </td>
                            {pool.products.some((x) => isSerial(x.item_id)) && <td>{isSerial(p.item_id) && !p.receipt_no
                              ? <button type="button" className={'link-btn small ' + ((p.serials ?? []).length === Number(p.quantity ?? 0) ? 'link' : 'text-err')}
                                  disabled={off} onClick={() => setSerialOf({ pool: i, row: j })}>{(p.serials ?? []).length}/{fmtMoney(p.quantity ?? 0, 0)}</button>
                              : <span className="muted small">—</span>}</td>}
                            <td className="r">{r ? fmtMoney(r.amount) : ''}</td>
                            <td className="r">{r ? fmtMoney(r.unit_cost, 2) : ''}</td>
                            <td>{!off && pool.products.length > 1 && <button className="icon-btn" onClick={() => setPool(i, { products: pool.products.filter((_, x) => x !== j) })}><Trash2 size={13} /></button>}</td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                  {!off && <button className="btn btn-sm" onClick={() => setPool(i, { products: [...pool.products, emptyProduct()] })}><Plus size={13} /> Thêm dòng</button>}
                  </>}
                </div>
              );
            })}
            {!off && byJob && <button className="btn btn-sm" onClick={() => setPools([...pools, emptyPool()])}><Plus size={13} /> {steps ? 'Thêm bước' : 'Thêm vụ việc'}</button>}
            {info?.excess && (off ? exRows.length > 0 : info.excess.rows.length + info.excess.carried.length > 0) && (
              <ExcessCard info={info.excess} rows={exRows} setRows={setExRows} account={exAcc} setAccount={setExAcc} off={off} saved={done?.excess ?? []} />
            )}
            {info?.abnormal && (off ? abRows.length > 0 : info.abnormal.rows.length > 0) && (
              <AbnormalCard info={info.abnormal} rows={abRows} setRows={setAbRows} off={off} onSettings={() => setCapOpen(true)} />
            )}
            {!off && info?.abnormal && info.abnormal.rows.length === 0 && <div className="muted small" style={{ marginTop: 6 }}>Tháng này chưa có chi phí 622 hoặc 627 cố định. <button className="link-btn" onClick={() => setCapOpen(true)} data-testid="ab-settings-empty">Khai công suất bình thường</button></div>}
            {capOpen && <CapacityDialog onClose={() => setCapOpen(false)} onDone={() => { setCapOpen(false); void load(true); }} />}
            {!off && !!info?.provisional?.count && (
              <div className="check-strip" data-testid="costing-provisional">
                {info.provisional.count} phiếu nhập thành phẩm đã lập khi báo hoàn thành theo giá tạm tính ({fmtMoney(info.provisional.amount)} đ). Bấm Lấy SL hoàn thành từ lệnh sản xuất để đưa đủ
                vào bảng; tính giá thành sẽ thay giá tạm tính bằng giá thực tế và tính lại giá vốn hàng đã xuất trong tháng.
              </div>
            )}
            <div className="row-inline costing-actions">
              {off ? (
                <>
                  <span className="check-strip ok">
                    Đã tính: <button className="link-btn" onClick={() => openVoucher(info?.run?.gt_voucher_id)}>{info?.run?.gt_voucher_no ?? '—'}</button>
                    {info?.run?.nk_voucher_no && <> · nhập kho <button className="link-btn" onClick={() => openVoucher(info.run!.nk_voucher_id, 'NK')}>{info.run.nk_voucher_no}</button></>}
                    {info?.run?.excess_voucher_no && <> · {(done?.abnormal_total ?? 0) > 0 ? 'chi phí vượt mức' : 'vật tư vượt mức'} <button className="link-btn" onClick={() => openVoucher(info.run!.excess_voucher_id)}>{info.run.excess_voucher_no}</button></>}
                  </span>
                  <button className="btn" disabled={!canRun} onClick={undo}><Trash2 size={14} /> Huỷ để tính lại</button>
                </>
              ) : (
                <>
                  <button className="btn btn-primary" disabled={!canRun || busy || !plan} onClick={runIt}>
                    <Play size={14} /> {busy ? 'Đang tính…' : 'Tính giá thành và nhập kho'}
                  </button>
                  {planErr && <span className="text-err small">{planErr}</span>}
                </>
              )}
            </div>
          </div>
        </div>
      </div>
      {serialOf && (() => {
        const p = pools[serialOf.pool]?.products[serialOf.row];
        if (!p?.item_id) return null;
        const it = items.find((x) => x.id === Number(p.item_id));
        return (
          <SerialPickDialog itemId={Number(p.item_id)} itemLabel={`${it?.code ?? ''} – ${it?.name ?? ''}`} mode="in"
            warehouseId={whOfRow(p)} date={monthEnd} voucherId={null} partnerId={null}
            quantity={Number(p.quantity ?? 0)} value={p.serials ?? []}
            onClose={() => setSerialOf(null)}
            onOk={(s) => { setProd(serialOf.pool, serialOf.row, { serials: s }); setSerialOf(null); }} />
        );
      })()}
    </div>
  );
}

// ================================================================ Bảng tính khấu hao

type ScheduleRow = {
  id: number; code: string; name: string; department: string | null; expense_account: string; original_cost: number;
  accumulated_before: number; months: { month: number; amount: number; done: boolean }[]; year_total: number; accumulated_end: number; residual_end: number;
};

export function AssetScheduleScreen() {
  const [kind, setKind] = useState<'fixed' | 'tool'>('fixed');
  const [year, setYear] = useState(new Date().getFullYear());
  const [rows, setRows] = useState<ScheduleRow[]>([]);
  const [loading, setLoading] = useState(false);
  useEffect(() => {
    setLoading(true);
    get<ScheduleRow[]>('/assets/schedule', { kind, year }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [kind, year]);

  const columns = useMemo<Column<ScheduleRow>[]>(() => [
    { key: 'code', title: 'Mã', width: 80 },
    { key: 'name', title: 'Tên tài sản', width: 200 },
    { key: 'original_cost', title: 'Nguyên giá', type: 'money', width: 116, total: true },
    { key: 'accumulated_before', title: 'Luỹ kế đầu năm', type: 'money', width: 116, total: true },
    ...Array.from({ length: 12 }, (_, i): Column<ScheduleRow> => ({
      key: 'm' + (i + 1), title: `T${i + 1}`, type: 'money', width: 96, total: true,
      value: (r) => r.months[i].amount,
      cellClass: (r) => (r.months[i].done ? 'cell-done' : r.months[i].amount ? 'cell-plan' : undefined),
    })),
    { key: 'year_total', title: 'Cả năm', type: 'money', width: 116, total: true },
    { key: 'residual_end', title: 'Còn lại cuối năm', type: 'money', width: 120, total: true },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <select className="inp tb-select" value={kind} onChange={(e) => setKind(e.target.value as 'fixed' | 'tool')} aria-label="Loại tài sản">
          <option value="fixed">Khấu hao TSCĐ</option>
          <option value="tool">Phân bổ CCDC, chi phí trả trước</option>
        </select>
        <label className="tb-field">Năm <input className="inp w-80" type="number" value={year} onChange={(e) => setYear(Number(e.target.value) || year)} /></label>
        <span className="toolbar-sep" />
        <span className="muted small"><span className="legend-done" /> đã ghi sổ · <span className="legend-plan" /> dự kiến (chưa chạy)</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} storageKey={'asset-schedule-' + kind}
          exportName={`Bang tinh ${kind === 'fixed' ? 'khau hao' : 'phan bo'} ${year}`} emptyText="Chưa có tài sản" />
      </div>
    </div>
  );
}

// ================================================================ Báo cáo tài chính

type FsRow = { code: string; name: string; level: number; bold: boolean; note: string | null; formula: string | null; current: number | null; previous: number | null };
type FsResult = {
  code: string; title: string; current_label: string; previous_label: string; lines: FsRow[]; warnings: string[];
  check: { balanced?: boolean; assets?: number; sources?: number; computed?: number; actual?: number; profit?: number } | null; disclaimer: string;
};

const FS_FORM: Record<string, string> = { B01: 'B01-DN', B02: 'B02-DN', B03: 'B03-DN', B03I: 'B03-DN' };

export function FinancialStatementScreen({ code }: { code: 'B01' | 'B02' | 'B03' | 'B03I' }) {
  // B01 là số dư tại một ngày: mặc định cuối tháng trước (tháng gần nhất đã hết), không lấy 31/12 năm nay khi năm chưa hết.
  // B02, B03: luỹ kế từ đầu năm.
  const [params, setParams] = useState<Range>(() => {
    if (code !== 'B01') return presetRange('year');
    const to = presetRange('prev-month').to!;
    return { from: `${to.slice(0, 4)}-01-01`, to };
  });
  const [showFormula, setShowFormula] = useState(false);
  const { data, loading, ranAt, run } = useReport(() => get<FsResult>('/reports/financial', { code, from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [code]);

  const money = (v: number | null) => (v === null ? '' : v < 0 ? `(${fmtMoney(-v)})` : v === 0 ? '' : fmtMoney(v));

  // Bản in theo mẫu dựng ở máy chủ (PDF / Excel): thụt lề chỉ tiêu, số âm trong ngoặc, khối chữ ký.
  const q = `code=${code}&from=${params.from}&to=${params.to}`;
  const pdf = () => openPdf(`/reports/financial/pdf?${q}`, `${code}_${params.to}.pdf`).catch((e) => toast(errorText(e), 'error'));
  const xlsx = () => download(`/reports/financial/xlsx?${q}`, `${code}_${params.to}.xlsx`).catch((e) => toast(errorText(e), 'error'));

  const check = data?.check;
  return (
    <ReportFrame
      screenKey={'gl/fs-' + code.toLowerCase()}
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={<label className="tb-field fld-check"><input type="checkbox" checked={showFormula} onChange={(e) => setShowFormula(e.target.checked)} /> Hiện công thức</label>}
      actions={<>
        <ExportOnly><button className="btn" disabled={!data} onClick={xlsx}><Download size={14} /> Excel</button>
        <button className="btn" disabled={!data} onClick={pdf}><Printer size={14} /> In (PDF)</button></ExportOnly>
      </>}
    >
      <div className="page-pad fs-page" tabIndex={0} role="region" aria-label="Nội dung báo cáo">
        <div className="report-head">
          <h2>{data?.title.toUpperCase() ?? ''}</h2>
          <div className="muted">{code === 'B01' ? `Tại ngày ${fmtDate(params.to)}` : `Từ ngày ${fmtDate(params.from)} đến ngày ${fmtDate(params.to)}`} · Mẫu {FS_FORM[code]}</div>
          {check && code === 'B01' && (
            <span className={'badge ' + (check.balanced ? 'badge-ok' : 'badge-err')}>
              {check.balanced ? 'Tổng tài sản = Tổng nguồn vốn' : `Lệch: tài sản ${fmtMoney(check.assets)} ≠ nguồn vốn ${fmtMoney(check.sources)}`}
            </span>
          )}
          {check && (code === 'B03' || code === 'B03I') && (
            <span className={'badge ' + (check.balanced ? 'badge-ok' : 'badge-err')}>
              {check.balanced ? 'Tiền cuối kỳ khớp số dư TK 111, 112, 113' : 'Tiền cuối kỳ chưa khớp sổ'}
            </span>
          )}
        </div>
        {data?.warnings.map((w) => <div key={w} className="check-strip err"><AlertTriangle size={14} /> {w}</div>)}
        {data && (
          <table className="fs-table">
            <thead>
              <tr><th>Chỉ tiêu</th><th className="c w-60">Mã số</th><th className="c w-80">Thuyết minh</th>{showFormula && <th>Công thức</th>}<th className="r">{data.current_label}</th><th className="r">{data.previous_label}</th></tr>
            </thead>
            <tbody>
              {data.lines.map((l, i) => (
                <tr key={i} className={l.bold ? 'b' : undefined}>
                  {/* Cột Thuyết minh chỉ giữ số tham chiếu ngắn (V.01…); ghi chú dài hiện dưới tên chỉ tiêu để dòng không bị kéo cao. */}
                  <td style={{ paddingLeft: 8 + l.level * 16 }}>{l.name}
                    {l.note && l.note.length > 8 && <div className="muted small" style={{ fontWeight: 400 }}>{l.note}</div>}</td>
                  <td className="c">{l.code}</td>
                  <td className="c muted">{l.note && l.note.length <= 8 ? l.note : ''}</td>
                  {showFormula && <td className="mono small muted">{l.formula}</td>}
                  <td className="r">{money(l.current)}</td>
                  <td className="r">{money(l.previous)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {data && <div className="muted small fs-note">{data.disclaimer}</div>}
      </div>
    </ReportFrame>
  );
}

// ================================================================ Thuyết minh BCTC (B09)

type NoteSection = { no: string; title: string; columns: string[]; note: string | null; rows: { label: string; values: (number | null)[]; bold: boolean; level: number }[] };
type NoteTextPart = { key: string; no: string; title: string; content: string; is_default: boolean; after: boolean };
type NotesResult = { title: string; year: number; texts: NoteTextPart[]; tables_part: { no: string; title: string }; sections: NoteSection[]; disclaimer: string };

export function FinancialNotesScreen() {
  const [params, setParams] = useState<Range>(presetRange('year'));
  const { data, loading, ranAt, run } = useReport(() => get<NotesResult>('/reports/financial-notes', { from: params.from, to: params.to }));
  const [editing, setEditing] = useState(false);
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const money = (v: number | null) => (v === null ? '' : v < 0 ? `(${fmtMoney(-v)})` : v === 0 ? '-' : fmtMoney(v));
  const q = `from=${params.from}&to=${params.to}`;
  const file = (ext: string) => download(`/reports/financial-notes/${ext}?${q}`, `Thuyet_minh_BCTC_${params.to}.${ext}`).catch((e) => toast(errorText(e), 'error'));

  const textBlock = (t: NoteTextPart) => (
    <section key={t.key} className="note-section">
      <h3>{t.no}. {t.title} {t.is_default && <span className="tag">gợi ý — chưa soạn</span>}</h3>
      <div className="note-text">{t.content}</div>
    </section>
  );

  return (
    <ReportFrame screenKey="gl/fs-b09" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      actions={
        <>
          <button className="btn" disabled={!data || !can('voucher.post')} onClick={() => setEditing(true)}><FileText size={14} /> Soạn thuyết minh</button>
          <ExportOnly><button className="btn" disabled={!data} onClick={() => file('xlsx')}><Download size={14} /> Excel</button>
          <button className="btn" disabled={!data} onClick={() => file('pdf')}><Printer size={14} /> PDF</button></ExportOnly>
        </>
      }>
      <div className="page-pad fs-page" tabIndex={0} role="region" aria-label="Nội dung báo cáo">
        <div className="report-head">
          <h2>THUYẾT MINH BÁO CÁO TÀI CHÍNH</h2>
          <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · Mẫu B09-DN</div>
        </div>
        {data?.texts.filter((t) => !t.after).map(textBlock)}
        {data && <h3 className="note-part">{data.tables_part.no}. {data.tables_part.title.toUpperCase()}</h3>}
        {data?.sections.map((s) => (
          <section key={s.no} className="note-section">
            <h3>{s.no}. {s.title}</h3>
            <div className="table-scroll">
              <table className="fs-table">
                <thead><tr><th />{s.columns.map((h) => <th key={h} className="r">{h}</th>)}</tr></thead>
                <tbody>
                  {s.rows.map((r, i) => (
                    <tr key={i} className={r.bold ? 'b' : undefined}>
                      <td style={{ paddingLeft: 8 + r.level * 16 }}>{r.label}</td>
                      {r.values.map((v, k) => <td key={k} className="r">{money(v)}</td>)}
                    </tr>
                  ))}
                  {s.rows.length === 0 && <tr><td colSpan={s.columns.length + 1} className="muted c">Không có số liệu.</td></tr>}
                </tbody>
              </table>
            </div>
            {s.note && <div className="muted small">{s.note}</div>}
          </section>
        ))}
        {data?.texts.filter((t) => t.after).map(textBlock)}
        {data && <div className="muted small fs-note">{data.disclaimer}</div>}
      </div>
      {editing && data && <NoteTextsDialog year={data.year} texts={data.texts} onClose={() => setEditing(false)} onSaved={() => { setEditing(false); run(); }} />}
    </ReportFrame>
  );
}

function NoteTextsDialog(props: { year: number; texts: NoteTextPart[]; onClose: () => void; onSaved: () => void }) {
  const [values, setValues] = useState<Record<string, string>>(() => Object.fromEntries(props.texts.map((t) => [t.key, t.content])));
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  async function save() {
    setBusy(true);
    setErr('');
    try {
      await put('/reports/financial-notes/texts', { year: props.year, items: props.texts.map((t) => ({ key: t.key, content: values[t.key] ?? '' })) });
      toast('Đã lưu thuyết minh.');
      props.onSaved();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Soạn thuyết minh năm ${props.year}`} onClose={props.onClose} width={760}
      footer={<><span className="text-err small">{err}</span><button className="btn" onClick={props.onClose}>Đóng</button><button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button></>}>
      <div className="muted small">Mỗi dòng là một đoạn. Thay các chỗ [...] bằng thông tin của doanh nghiệp. Xoá trắng một phần để trở về nội dung gợi ý.</div>
      {props.texts.map((t) => (
        <label key={t.key} className="fld note-field">
          <span className="section-title">{t.no}. {t.title}</span>
          <textarea className="inp note-textarea" rows={t.key === 'policies' ? 8 : 5} value={values[t.key] ?? ''} onChange={(e) => setValues({ ...values, [t.key]: e.target.value })} />
        </label>
      ))}
    </Dialog>
  );
}

// ================================================================ Thuế GTGT

type VatRow = {
  voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; invoice_series: string | null; invoice_no: string | null;
  invoice_date: string | null; partner_name: string | null; tax_code: string | null; description: string | null; vat_rate: number | null; net: number; vat: number; manual: boolean;
  /** Hàng nhập khẩu: số / ngày tờ khai hải quan, giá tính thuế GTGT khâu nhập khẩu. */
  imported?: boolean;
  /** Mục đích sử dụng đã đánh dấu (244). */
  use?: string | null;
};
type VatList = { rows: VatRow[]; groups: { vat_rate: number | null; net: number; vat: number; count: number }[]; total_net: number; total_vat: number };

const rateLabel = (r: VatRow) => (r.manual ? (r.vat_rate === null ? 'Ghi tay' : `${r.vat_rate}% · tay`) : r.vat_rate === null ? 'KCT' : `${r.vat_rate}%`);

export function VatListScreen({ side }: { side: 'out' | 'in' }) {
  // Mở từ tờ khai 01/GTGT: lấy đúng kỳ của tờ khai.
  const [params, setParams] = useState<Range>(() => takeDrill<Range>(side === 'out' ? 'tax/vat-out' : 'tax/vat-in') ?? presetRange('month'));
  const { data, loading, ranAt, run } = useReport(() => get<VatList>('/tax/vat-list', { side, from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [side]);

  const columns = useMemo<Column<VatRow>[]>(() => [
    { key: 'invoice_series', title: 'Ký hiệu HĐ', width: 90, value: (r) => (r.imported ? 'Tờ khai HQ' : r.invoice_series ?? '') },
    { key: 'invoice_no', title: 'Số hoá đơn', width: 96 },
    { key: 'invoice_date', title: 'Ngày hoá đơn', type: 'date', width: 96, value: (r) => r.invoice_date ?? r.voucher_date },
    { key: 'partner_name', title: side === 'out' ? 'Tên người mua' : 'Tên người bán', width: 240 },
    { key: 'tax_code', title: 'Mã số thuế', width: 110 },
    { key: 'description', title: 'Mặt hàng, diễn giải', width: 200 },
    { key: 'net', title: 'Doanh số chưa thuế', type: 'money', width: 132, total: true },
    { key: 'vat_rate', title: 'Thuế suất', width: 76, align: 'center', value: rateLabel },
    { key: 'vat', title: 'Thuế GTGT', type: 'money', width: 120, total: true },
    { key: 'use', title: side === 'in' ? 'Mục đích sử dụng' : 'Kê khai thuế', width: 190, value: (r) => vatUseLabel(r.use) },
    { key: 'voucher_no', title: 'Số chứng từ', width: 104, render: (r) => <span className="link">{r.voucher_no}</span> },
  ], [side]);
  const [filtered, setFiltered] = useState<VatRow[]>([]);
  const [bulk, setBulk] = useState('');
  const canMark = can('voucher.post');
  /** Bán ra chỉ đánh dấu dòng không có thuế suất (không chịu thuế hoặc không phải kê khai). */
  const markable = (r: VatRow) => side === 'in' || (r.vat_rate === null && !r.manual);
  async function mark(rows: VatRow[], use: string | null) {
    const list = rows.filter(markable);
    if (!list.length) return toast(side === 'out' ? 'Chỉ đánh dấu được dòng bán ra không có thuế suất (KCT).' : 'Không có dòng nào.', 'error');
    if (list.length > 1 && !(await confirmDialog(`${use ? `Đánh dấu "${vatUseLabel(use)}"` : 'Bỏ đánh dấu'} cho ${list.length} dòng đang lọc?`))) return;
    try {
      await put('/tax/vat-uses', { side, use, rows: list.map((r) => ({ voucher_id: r.voucher_id, invoice_no: r.invoice_no })) });
      toast('Đã ghi mục đích sử dụng.');
      run();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <ReportFrame screenKey={'tax/vat-' + side} params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      actions={canMark ? <span className="row-inline" data-testid="vat-mark">
        <select aria-label="Đánh dấu hoá đơn đã chọn" className="inp tb-select" value={bulk} style={{ width: 230 }} onChange={(e) => setBulk(e.target.value)}>
          <option value="">Bỏ đánh dấu</option>{VAT_USES[side].map((u) => <option key={u.value} value={u.value}>{u.label}</option>)}
        </select>
        <button className="btn" disabled={!data} title="Áp cho mọi dòng đang lọc trên bảng" onClick={() => mark(filtered, bulk || null)}>Đánh dấu dòng đang lọc</button>
      </span> : undefined}>
      <div className="split">
        <div className="report-head">
          <h2>{side === 'out' ? 'BẢNG KÊ HOÁ ĐƠN, CHỨNG TỪ HÀNG HOÁ, DỊCH VỤ BÁN RA' : 'BẢNG KÊ HOÁ ĐƠN, CHỨNG TỪ HÀNG HOÁ, DỊCH VỤ MUA VÀO'}</h2>
          <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · chứng từ đã ghi sổ; hàng trả lại ghi âm</div>
          {data && (
            <div className="vat-groups">
              {data.groups.map((g) => (
                <span key={String(g.vat_rate)} className="badge">
                  {g.vat_rate === null ? 'Không chịu thuế / ghi tay' : `Thuế suất ${g.vat_rate}%`}: {fmtMoney(g.net)} · thuế {fmtMoney(g.vat)}
                </span>
              ))}
            </div>
          )}
        </div>
        <div className="split-fill">
          <DataGrid
            rows={data?.rows ?? []}
            columns={columns}
            rowKey={(r) => `${r.voucher_id}-${r.vat_rate}-${r.manual}-${r.description}`}
            loading={loading}
            onOpen={(r) => openVoucher(r.voucher_id, r.voucher_type)}
            onFilteredChange={setFiltered}
            rowMenu={(r) => [...VAT_USES[side].map((u) => ({ label: u.label, onClick: () => mark([r], u.value), disabled: !canMark || !markable(r) })),
              { label: 'Bỏ đánh dấu', onClick: () => mark([r], null), disabled: !canMark || !r.use }]}
            storageKey={'vat-' + side}
            exportName={`Bang ke ${side === 'out' ? 'ban ra' : 'mua vao'} ${params.from}_${params.to}`}
            defaultPageSize={500}
            emptyText="Không có hoá đơn trong kỳ"
          />
        </div>
      </div>
    </ReportFrame>
  );
}

export const VAT_LINES: { code: string; name: string; bold?: boolean; level?: number }[] = [
  { code: '22', name: 'Thuế GTGT còn được khấu trừ kỳ trước chuyển sang' },
  { code: '', name: 'Kê khai thuế GTGT phải nộp ngân sách nhà nước', bold: true },
  { code: '', name: 'I. Hàng hoá, dịch vụ mua vào trong kỳ', bold: true },
  { code: '23', name: 'Giá trị và thuế GTGT của hàng hoá, dịch vụ mua vào', level: 1 },
  { code: '24', name: 'Thuế GTGT của hàng hoá, dịch vụ mua vào', level: 1 },
  { code: '23a', name: 'Trong đó: giá trị hàng hoá nhập khẩu', level: 2 },
  { code: '24a', name: 'Trong đó: thuế GTGT hàng hoá nhập khẩu', level: 2 },
  { code: '25', name: 'Tổng số thuế GTGT được khấu trừ kỳ này', level: 1 },
  { code: '', name: 'II. Hàng hoá, dịch vụ bán ra trong kỳ', bold: true },
  { code: '26', name: 'Hàng hoá, dịch vụ bán ra không chịu thuế GTGT', level: 1 },
  { code: '27', name: 'Hàng hoá, dịch vụ bán ra chịu thuế GTGT ([27]=[29]+[30]+[32]+[32a]−[32b])', level: 1 },
  { code: '28', name: 'Thuế GTGT của hàng hoá, dịch vụ bán ra ([28]=[31]+[33])', level: 1 },
  { code: '29', name: 'Hàng hoá, dịch vụ bán ra chịu thuế suất 0%', level: 2 },
  { code: '30', name: 'Hàng hoá, dịch vụ bán ra chịu thuế suất 5% — doanh số', level: 2 },
  { code: '31', name: 'Hàng hoá, dịch vụ bán ra chịu thuế suất 5% — thuế', level: 2 },
  { code: '32', name: 'Hàng hoá, dịch vụ bán ra chịu thuế suất 8%, 10% — doanh số', level: 2 },
  { code: '33', name: 'Hàng hoá, dịch vụ bán ra chịu thuế suất 8%, 10% — thuế', level: 2 },
  { code: '32a', name: 'Hàng hoá, dịch vụ không phải kê khai, tính nộp thuế GTGT', level: 2 },
  { code: '32b', name: 'Giá trị không thuộc giá tính thuế GTGT (mẫu từ kỳ 7/2026)', level: 2 },
  { code: '34a', name: 'Doanh thu ngoài phạm vi thuế GTGT (mẫu từ kỳ 7/2026)', level: 2 },
  { code: '34', name: 'Tổng doanh thu hàng hoá, dịch vụ bán ra ([34]=[26]+[27]+[34a])', level: 1 },
  { code: '35', name: 'Tổng thuế GTGT của hàng hoá, dịch vụ bán ra ([35]=[28])', level: 1 },
  { code: '36', name: 'Thuế GTGT phát sinh trong kỳ ([36]=[35]−[25])', bold: true },
  { code: '', name: 'III. Điều chỉnh số thuế còn được khấu trừ của các kỳ trước', bold: true },
  { code: '37', name: 'Điều chỉnh giảm', level: 1 },
  { code: '38', name: 'Điều chỉnh tăng', level: 1 },
  { code: '39a', name: 'Thuế GTGT còn được khấu trừ của dự án đầu tư, đơn vị phụ thuộc chuyển sang', level: 1 },
  { code: '', name: 'IV. Xác định nghĩa vụ thuế', bold: true },
  { code: '40a', name: 'Thuế GTGT phải nộp của hoạt động sản xuất kinh doanh trong kỳ ([40a]=[36]−[22]+[37]−[38]−[39a] ≥ 0)', level: 1 },
  { code: '40b', name: 'Thuế GTGT mua vào của dự án đầu tư bù trừ trong kỳ', level: 1 },
  { code: '40', name: 'Thuế GTGT còn phải nộp trong kỳ', level: 1, bold: true },
  { code: '41', name: 'Thuế GTGT chưa khấu trừ hết kỳ này', level: 1 },
  { code: '42', name: 'Thuế GTGT đề nghị hoàn', level: 1 },
  { code: '43', name: 'Thuế GTGT còn được khấu trừ chuyển kỳ sau ([43]=[41]−[42])', level: 1, bold: true },
];

export function VatReturnScreen() {
  const [params, setParams] = useState<Range>(() => takeDrill<Range>('tax/vat-return') ?? presetRange('month'));
  const { data, loading, ranAt, run } = useReport(() =>
    get<{ values: Record<string, number>; warnings: string[]; note: string; carry_source?: string; allocation: VatAllocation; adjustments: VatAdjustment[]; suggestions: VatSuggestion[] }>(
      '/tax/vat-return', { from: params.from, to: params.to }),
  );
  const [alloc, setAlloc] = useState<{ from: string; to: string } | null>(null);
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <ReportFrame screenKey="tax/vat-return" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      actions={<>
        <button className="btn" onClick={() => drillTo('tax/vat-out', { from: params.from, to: params.to })}><FileText size={14} /> Bảng kê bán ra</button>
        <button className="btn" onClick={() => drillTo('tax/vat-in', { from: params.from, to: params.to })}><FileText size={14} /> Bảng kê mua vào</button>
        <button className="btn" onClick={() => drillTo('tax/vat-reduction', { from: params.from, to: params.to })} title="Hàng hoá, dịch vụ thuế suất 8% (giảm từ 10%) — gửi kèm tờ khai">
          <FileText size={14} /> Phụ lục giảm thuế</button>
        <button className="btn" disabled={!data} data-testid="vat-alloc-open" title="Phân bổ thuế đầu vào dùng chung, bút toán phần không được khấu trừ, chỉ tiêu [37] [38] [39a] [40b] [42]"
          onClick={() => params.from && params.to && setAlloc({ from: params.from, to: params.to })}><Calculator size={14} /> Phân bổ, điều chỉnh{data?.suggestions.length ? ` (${data.suggestions.length})` : ''}</button>
        <ExportOnly><button className="btn" disabled={!data} title="Tệp XML để nhập vào phần mềm hỗ trợ kê khai; chỉ cho đúng một tháng hoặc một quý"
          onClick={() => download(`/tax/vat-return/xml?from=${params.from}&to=${params.to}`, `01GTGT_${params.from}_${params.to}.xml`).catch((e) => toast(errorText(e), 'error'))}>
          <Download size={14} /> Xuất XML
        </button></ExportOnly>
      </>}
    >
      <div className="page-pad fs-page" tabIndex={0} role="region" aria-label="Nội dung báo cáo">
        <div className="report-head">
          <h2>TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG (mẫu 01/GTGT — bản nháp)</h2>
          <div className="muted">Kỳ tính thuế từ {fmtDate(params.from)} đến {fmtDate(params.to)} · phương pháp khấu trừ
            {data?.carry_source && <> · {data.carry_source}</>} · lưu, nộp, bổ sung ở <a className="link" onClick={() => drillTo('tax/filings', {})}>Khai thuế</a></div>
        </div>
        {data?.warnings.map((w) => <div key={w} className="check-strip err"><AlertTriangle size={14} /> {w}</div>)}
        {data && (
          <table className="fs-table">
            <thead><tr><th>Chỉ tiêu</th><th className="c w-60">Mã</th><th className="r">Số tiền</th></tr></thead>
            <tbody>
              {VAT_LINES.map((l, i) => (
                <Fragment key={i}>
                  <tr className={l.bold ? 'b' : undefined}>
                    <td style={{ paddingLeft: 8 + (l.level ?? 0) * 16 }}>{l.name}</td>
                    <td className="c">{l.code && `[${l.code}]`}</td>
                    <td className="r">{l.code ? fmtMoney(data.values[l.code] ?? 0) : ''}</td>
                  </tr>
                </Fragment>
              ))}
            </tbody>
          </table>
        )}
        {data && <div className="muted small fs-note">{data.note}</div>}
      </div>
      {alloc && data && <VatAllocationDialog from={alloc.from} to={alloc.to} allocation={data.allocation} adjustments={data.adjustments} suggestions={data.suggestions}
        onClose={() => setAlloc(null)} onChanged={run} />}
    </ReportFrame>
  );
}
