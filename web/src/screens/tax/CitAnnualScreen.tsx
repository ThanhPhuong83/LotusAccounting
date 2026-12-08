import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Download, FileText, History, Percent, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, exportPdf, exportXlsx, get, post, type XlsxColumn } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Quyết toán thuế TNDN — tờ khai 03/TNDN (bản nháp) + phụ lục chuyển lỗ 03-2A

type FormLine = { code: string; name: string; value: number | null; level: number; bold: boolean; formula: string | null; is_rate: boolean };
type LossLine = { loss_year: number; amount: number; used_before: number; used_this_year: number; remaining: number; last_year: number };
type Annual = {
  year: number; rate: number; company: { name: string; tax_code: string | null; address: string | null };
  lines: FormLine[]; losses: LossLine[]; loss_this_year: number; payable: number; prepaid: number; recorded: number; warnings: string[]; note: string;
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
  const formCols: XlsxColumn[] = [{ title: 'Mã chỉ tiêu', width: 12 }, { title: 'Chỉ tiêu', width: 80 }, { title: 'Số tiền', type: 'money', width: 20 }, { title: 'Cách tính', width: 26 }];
  const formRows = () => (data?.lines ?? []).map((l) => [l.code, '  '.repeat(l.level) + l.name, l.is_rate ? null : l.value, l.formula ?? '']);
  async function exportForm(kind: 'xlsx' | 'pdf') {
    if (!data) return;
    const name = `Quyet toan TNDN ${data.year}`;
    const title = 'TỜ KHAI QUYẾT TOÁN THUẾ THU NHẬP DOANH NGHIỆP (mẫu 03/TNDN — bản nháp)';
    try {
      if (kind === 'xlsx') await exportXlsx(name, title, formCols, formRows(), null, subtitle);
      else await exportPdf(name, title, formCols, formRows(), null, subtitle);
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
        <button className="btn" disabled={!data} onClick={() => exportForm('xlsx')}><Download size={14} /> Excel</button>
        <button className="btn" disabled={!data} onClick={() => exportForm('pdf')}><FileText size={14} /> PDF</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!data || data.loss_this_year <= 0 || !can('voucher.edit')} onClick={recordLoss}
          title="Năm quyết toán lỗ: đưa số lỗ vào danh sách lỗ được chuyển cho 5 năm sau"><History size={14} /> Ghi nhận lỗ năm nay</button>
        <button className="btn" onClick={() => drillTo('tax/cit', {})} title="Điều chỉnh thu nhập chịu thuế, lỗ được chuyển, bút toán 8211"><Percent size={14} /> Điều chỉnh & tạm tính</button>
      </div>
      <div className="split-fill fs-page page-pad">
        <div className="report-head">
          <h2>TỜ KHAI QUYẾT TOÁN THUẾ THU NHẬP DOANH NGHIỆP (mẫu 03/TNDN — bản nháp)</h2>
          {data && <div className="muted">{subtitle} · thuế suất {fmtMoney(data.rate, 2)}%</div>}
        </div>
        {data && (
          <div className="kpis" style={{ maxWidth: 1100, marginBottom: 8 }}>
            {kpi('Thuế TNDN phải nộp (D)', data.payable)}
            {kpi('Đã tạm nộp trong năm (E)', data.prepaid, 'Nợ 3334 / Có 111, 112 từ 31/01 đến 30/01 năm sau')}
            {kpi(remaining >= 0 ? 'Còn phải nộp (G)' : 'Nộp thừa (G âm)', Math.abs(remaining), undefined, remaining > 0)}
            {kpi('Chênh lệch so với 80% (I)', Math.max(gap, 0), gap > 0 ? 'bị tính tiền chậm nộp' : 'tạm nộp đủ 80%', gap > 0)}
          </div>
        )}
        {data?.warnings.map((w) => <div key={w} className="check-strip err" style={{ maxWidth: 1100 }}><AlertTriangle size={14} /> {w}</div>)}
        {data && (
          <table className="fs-table">
            <thead><tr><th className="c w-60">Mã</th><th>Chỉ tiêu</th><th className="r" style={{ width: 170 }}>Số tiền</th><th style={{ width: 190 }}>Cách tính</th></tr></thead>
            <tbody>
              {data.lines.map((l) => (
                <tr key={l.code} className={l.bold ? 'b' : undefined}>
                  <td className="c">{l.level === 0 ? l.code : `[${l.code}]`}</td>
                  <td style={{ paddingLeft: 8 + l.level * 16 }}>{l.name}</td>
                  <td className={'r' + (l.value != null && l.value < 0 ? ' text-err' : '')}>{value(l)}</td>
                  <td className="muted small">{l.formula}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {data && (
          <>
            <div className="panel-title" style={{ marginTop: 14 }}>Phụ lục 03-2A — chuyển lỗ từ hoạt động sản xuất, kinh doanh</div>
            <div style={{ height: 230, maxWidth: 1100, display: 'flex', flexDirection: 'column' }}>
              <DataGrid rows={data.losses} columns={lossCols} rowKey={(r) => r.loss_year} totalsOnTop loading={loading} storageKey="tax/cit-annual-losses"
                exportName={`Chuyen lo 03-2A ${data.year}`} emptyText="Không có lỗ các năm trước còn được chuyển" />
            </div>
            <div className="muted small fs-note" style={{ maxWidth: 1100 }}>
              {data.note} Lỗ được trừ theo năm phát sinh, năm cũ trước; mỗi năm lỗ chuyển liên tục tối đa 5 năm. Các chỉ tiêu chưa theo dõi trên phần mềm (chuyển nhượng
              bất động sản, ưu đãi, miễn giảm, thuế đã nộp ở nước ngoài…) để 0 — bổ sung khi khai chính thức.
            </div>
          </>
        )}
      </div>
    </div>
  );
}
