import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Download, FilePlus2, FileText, History, Percent, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { confirmDialog, toast } from '../../components/ui';
import { download, errorText, get, post } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { ExportOnly } from '../../components/ExportOnly';

// ================================================================ Quyết toán thuế TNDN — tờ khai 03/TNDN (bản nháp) + phụ lục chuyển lỗ 03-2A

type FormLine = { code: string; name: string; value: number | null; level: number; bold: boolean; formula: string | null; is_rate: boolean };
type LossLine = { loss_year: number; amount: number; used_before: number; used_this_year: number; remaining: number; last_year: number };
type Annual = {
  year: number; rate: number; company: { name: string; tax_code: string | null; address: string | null };
  lines: FormLine[]; appendix_1a: FormLine[]; losses: LossLine[]; loss_this_year: number; payable: number; prepaid: number; recorded: number; warnings: string[]; note: string;
  /** Bút toán chênh lệch quyết toán đã lập (Nợ 8211 / Có 3334 ngày 31/12) — Nộp thuế tách hạn ngày settlement_due. */
  settlement: { voucher_id: number; voucher_no: string; amount: number; status: string } | null;
  settlement_due: string;
};

const TITLES = {
  form: 'TỜ KHAI QUYẾT TOÁN THUẾ THU NHẬP DOANH NGHIỆP (mẫu 03/TNDN — bản nháp)',
  '1a': 'PHỤ LỤC KẾT QUẢ HOẠT ĐỘNG SẢN XUẤT, KINH DOANH (mẫu 03-1A/TNDN — bản nháp)',
  '2a': 'PHỤ LỤC CHUYỂN LỖ TỪ HOẠT ĐỘNG SẢN XUẤT, KINH DOANH (mẫu 03-2A/TNDN — bản nháp)',
};

/** Quyết toán làm trong quý 1 năm sau: từ tháng 1 đến tháng 4 mặc định năm trước, sau đó năm hiện tại (xem trước). */
function defaultYear() {
  const now = new Date();
  return now.getMonth() <= 3 ? now.getFullYear() - 1 : now.getFullYear();
}

export function CitAnnualScreen() {
  const thisYear = new Date().getFullYear();
  const [year, setYear] = useState(defaultYear);
  const [data, setData] = useState<Annual | null>(null);
  const [loading, setLoading] = useState(false);
  const [view, setView] = useState<'form' | '1a' | '2a'>('form');

  async function load(y = year) {
    setLoading(true);
    try {
      setData(await get<Annual>('/tax/cit-annual', { year: y }));
    } catch (e) {
      setData(null);
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const value = (l: FormLine) => (l.value == null ? '' : l.is_rate ? fmtMoney(l.value, 2) : fmtMoney(l.value));
  const subtitle = data ? `Năm ${data.year} · ${data.company.name}${data.company.tax_code ? ' · MST ' + data.company.tax_code : ''}` : '';
  /** Cả bộ hồ sơ (tờ khai + 03-1A + 03-2A) dựng ở máy chủ: Excel 3 trang tính, PDF 3 trang. */
  async function exportDossier(format: 'xlsx' | 'pdf') {
    if (!data) return;
    try {
      await download(`/tax/cit-annual/export?year=${data.year}&format=${format}`, `Quyet toan TNDN ${data.year}.${format}`);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function settle() {
    if (!data) return;
    const diff = Math.round(data.payable - data.recorded);
    if (!(await confirmDialog(<>Lập phiếu kế toán ngày 31/12/{data.year}: {diff > 0 ? 'Nợ 8211 / Có 3334' : 'Nợ 3334 / Có 8211'} số tiền <b>{fmtMoney(Math.abs(diff))}</b>
      (số quyết toán {fmtMoney(data.payable)} − đã ghi nhận {fmtMoney(data.recorded)}). Phần này theo dõi nộp riêng, hạn {fmtDate(data.settlement_due)}.</>,
      { title: 'Bút toán chênh lệch quyết toán thuế TNDN', okText: 'Lập và ghi sổ' }))) return;
    try {
      const r = await post<{ voucher_no: string }>('/tax/cit-annual/settle', { year: data.year });
      toast(`Đã lập ${r.voucher_no}.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function recordLoss() {
    if (!data || data.loss_this_year <= 0) return;
    if (!(await confirmDialog(<>Ghi lỗ năm {data.year} số tiền <b>{fmtMoney(data.loss_this_year)}</b> vào danh sách lỗ được chuyển (thay số cũ của năm {data.year} nếu đã có)?</>,
      { title: 'Ghi nhận lỗ được chuyển', okText: 'Ghi nhận' }))) return;
    try {
      const r = await post<{ amount: number }>('/tax/cit-annual/record-loss', { year: data.year });
      toast(`Đã ghi lỗ năm ${data.year}: ${fmtMoney(r.amount)}.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const lossCols = useMemo<Column<LossLine>[]>(() => [
    { key: 'loss_year', title: 'Năm phát sinh lỗ', width: 120, value: (r) => String(r.loss_year) },
    { key: 'amount', title: 'Số lỗ phát sinh', type: 'money', width: 150, total: true },
    { key: 'used_before', title: 'Đã chuyển các kỳ trước', type: 'money', width: 170, total: true },
    { key: 'used_this_year', title: 'Chuyển trong kỳ này', type: 'money', width: 160, total: true },
    { key: 'remaining', title: 'Còn được chuyển kỳ sau', type: 'money', width: 170, total: true },
    { key: 'last_year', title: 'Chuyển đến hết năm', width: 140, value: (r) => String(r.last_year) },
  ], []);
  const kpi = (label: string, v: number, hint?: string, err?: boolean) => (
    <div className="kpi" style={{ cursor: 'default' }}>
      <div className="kpi-label muted small">{label}</div>
      <b className={err ? 'text-err' : undefined} style={{ fontSize: 18 }}>{fmtMoney(v)}</b>
      {hint && <div className="muted small">{hint}</div>}
    </div>
  );
  const remaining = data?.lines.find((l) => l.code === 'G')?.value ?? 0;
  const gap = data?.lines.find((l) => l.code === 'I')?.value ?? 0;

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm quyết toán <select className="inp tb-select" value={year} onChange={(e) => { const y = Number(e.target.value); setYear(y); load(y); }}>
          {Array.from({ length: 6 }, (_, k) => thisYear - k).map((y) => <option key={y} value={y}>{y}</option>)}
        </select></label>
        <button className="btn" onClick={() => load()} disabled={loading}><RefreshCw size={14} /> Tính lại</button>
        <span className="toolbar-sep" />
        <div className="seg">
          <button className={view === 'form' ? 'on' : ''} onClick={() => setView('form')} title="Tờ khai quyết toán">Tờ khai 03/TNDN</button>
          <button className={view === '1a' ? 'on' : ''} onClick={() => setView('1a')} title="Phụ lục kết quả hoạt động sản xuất, kinh doanh">PL 03-1A</button>
          <button className={view === '2a' ? 'on' : ''} onClick={() => setView('2a')} title="Phụ lục chuyển lỗ">PL 03-2A</button>
        </div>
        <span className="toolbar-sep" />
        <ExportOnly><button className="btn" disabled={!data} onClick={() => exportDossier('xlsx')} title="Cả bộ: tờ khai + 2 phụ lục, mỗi mẫu một trang tính"><Download size={14} /> Excel</button>
        <button className="btn" disabled={!data} onClick={() => exportDossier('pdf')} title="Cả bộ: tờ khai + 2 phụ lục"><FileText size={14} /> PDF</button></ExportOnly>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!data || data.loss_this_year <= 0 || !can('voucher.edit')} onClick={recordLoss}
          title="Năm quyết toán lỗ: đưa số lỗ vào danh sách lỗ được chuyển cho 5 năm sau"><History size={14} /> Ghi nhận lỗ năm nay</button>
        <button className="btn" disabled={!data || !!data.settlement || Math.round(data.payable - data.recorded) === 0 || !can('voucher.post')} onClick={settle}
          title={data?.settlement ? `Đã lập ${data.settlement.voucher_no}` : 'Chi phí thuế đã ghi nhận (8211) khác số quyết toán: lập phiếu chênh lệch ngày 31/12, hạn nộp riêng ngày cuối tháng 3'}>
          <FilePlus2 size={14} /> Lập bút toán chênh lệch</button>
        <button className="btn" onClick={() => drillTo('tax/cit', {})} title="Điều chỉnh thu nhập chịu thuế, lỗ được chuyển, bút toán 8211"><Percent size={14} /> Điều chỉnh</button>
      </div>
      <div className="split-fill fs-page page-pad" tabIndex={0} role="region" aria-label="Nội dung tờ khai">
        <div className="report-head">
          <h2>{TITLES[view]}</h2>
          {data && <div className="muted">{subtitle} · thuế suất {fmtMoney(data.rate, 2)}%</div>}
        </div>
        {data && (
          <div className="kpis" style={{ maxWidth: 1100, marginBottom: 8 }}>
            {kpi('Thuế TNDN phải nộp (D)', data.payable)}
            {kpi('Đã tạm nộp trong năm (E)', data.prepaid, 'Nợ 3334 / Có 111, 112 sau hạn quý 4 năm trước đến hạn quý 4 năm này (30/01 năm sau, lùi ngày nghỉ)')}
            {kpi(remaining >= 0 ? 'Còn phải nộp (G)' : 'Nộp thừa (G âm)', Math.abs(remaining), undefined, remaining > 0)}
            {kpi('Chênh lệch so với 80% (I)', Math.max(gap, 0), gap > 0 ? 'bị tính tiền chậm nộp' : 'tạm nộp đủ 80%', gap > 0)}
          </div>
        )}
        {data?.warnings.map((w) => <div key={w} className="check-strip err" style={{ maxWidth: 1100 }}><AlertTriangle size={14} /> {w}</div>)}
        {data?.settlement && (
          <div className="check-strip ok" style={{ maxWidth: 1100 }}>
            Đã lập bút toán chênh lệch quyết toán {data.settlement.voucher_no}: {fmtMoney(data.settlement.amount)} — theo dõi nộp ở kỳ "Quyết toán năm {data.year}", hạn {fmtDate(data.settlement_due)}.
          </div>
        )}
        {data && view !== '2a' && (
          <table className="fs-table">
            <thead><tr><th className="c w-60">Mã</th><th>Chỉ tiêu</th><th className="r" style={{ width: 170 }}>Số tiền</th><th style={{ width: 190 }}>Cách tính / nguồn</th></tr></thead>
            <tbody>
              {(view === 'form' ? data.lines : data.appendix_1a).map((l) => (
                <tr key={l.code} className={l.bold ? 'b' : undefined}>
                  <td className="c">{view === 'form' && l.level === 0 ? l.code : `[${l.code}]`}</td>
                  <td style={{ paddingLeft: 8 + l.level * 16 }}>{l.name}</td>
                  <td className={'r' + (l.value != null && l.value < 0 ? ' text-err' : '')}>{value(l)}</td>
                  <td className="muted small">{l.formula}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {data && view === '2a' && (
          <>
            <div style={{ height: 300, maxWidth: 1100, display: 'flex', flexDirection: 'column' }}>
              <DataGrid rows={data.losses} columns={lossCols} rowKey={(r) => r.loss_year} totalsOnTop loading={loading} storageKey="tax/cit-annual-losses"
                exportName={`Chuyen lo 03-2A ${data.year}`} emptyText="Không có lỗ các năm trước còn được chuyển" />
            </div>
          </>
        )}
        {data && (
          <div className="muted small fs-note" style={{ maxWidth: 1100 }}>
            {data.note} Lỗ được trừ theo năm phát sinh, năm cũ trước; mỗi năm lỗ chuyển liên tục tối đa 5 năm. Phụ lục 03-1A lấy từ báo cáo kết quả kinh doanh
            cả năm. Các chỉ tiêu chưa theo dõi trên phần mềm (chuyển nhượng bất động sản, ưu đãi, miễn giảm, thuế đã nộp ở nước ngoài…) để 0 — bổ sung khi khai chính thức.
          </div>
        )}
      </div>
    </div>
  );
}
