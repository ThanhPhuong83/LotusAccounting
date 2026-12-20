import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, ListPlus, Play } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';

type Period = {
  index: number; label: string; from: string; to: string; opening: number; ar_in: number; so_in: number; rec_in: number; lend_in: number; ap_out: number; po_out: number;
  loan_out: number; tax_out: number; tax_est_out: number; rec_out: number; pay_out: number; net: number; closing: number;
};
type Item = { kind: 'ar' | 'so' | 'rin' | 'lend' | 'ap' | 'po' | 'loan' | 'tax' | 'taxe' | 'rout' | 'pay'; partner_code: string | null; partner_name: string | null; doc: string; date: string; amount: number; overdue: boolean; period: number };
type Data = {
  as_of: string; unit: 'week' | 'month'; opening: number; warnings: string[]; periods: Period[]; beyond_in: number; beyond_out: number; lowest: number;
  first_negative: string | null; items: Item[];
};

const KIND: Record<Item['kind'], string> = {
  ar: 'Thu — hoá đơn bán', so: 'Thu — đơn bán chưa lập HĐ', rin: 'Thu — định kỳ', lend: 'Thu — thu nợ cho vay', ap: 'Chi — hoá đơn mua', po: 'Chi — đơn mua chưa lập HĐ',
  loan: 'Chi — trả nợ vay', tax: 'Chi — nộp thuế', taxe: 'Chi — thuế ước tính', rout: 'Chi — định kỳ', pay: 'Chi — lương, bảo hiểm',
};
const ROWS: { key: keyof Period; title: string; sign?: 1 | -1; bold?: boolean }[] = [
  { key: 'opening', title: 'Tồn quỹ đầu kỳ', bold: true },
  { key: 'ar_in', title: 'Thu theo hạn hoá đơn bán', sign: 1 },
  { key: 'so_in', title: 'Thu từ đơn bán chưa lập hoá đơn', sign: 1 },
  { key: 'rec_in', title: 'Thu định kỳ', sign: 1 },
  { key: 'lend_in', title: 'Thu nợ cho vay (gốc + lãi theo lịch)', sign: 1 },
  { key: 'ap_out', title: 'Chi theo hạn hoá đơn mua', sign: -1 },
  { key: 'po_out', title: 'Chi cho đơn mua chưa lập hoá đơn', sign: -1 },
  { key: 'loan_out', title: 'Trả nợ vay (gốc + lãi theo lịch)', sign: -1 },
  { key: 'tax_out', title: 'Nộp thuế đã ghi nhận còn nợ (theo hạn nộp)', sign: -1 },
  { key: 'tax_est_out', title: 'Nộp thuế ước tính (kỳ đang mở, kỳ sau, hàng nhập khẩu về)', sign: -1 },
  { key: 'pay_out', title: 'Trả lương, nộp bảo hiểm (bảng lương + ước tính)', sign: -1 },
  { key: 'rec_out', title: 'Chi định kỳ (lương, thuê nhà…)', sign: -1 },
  { key: 'net', title: 'Chênh lệch thu − chi' },
  { key: 'closing', title: 'Tồn quỹ cuối kỳ', bold: true },
];

/** Dự báo dòng tiền theo tuần / tháng từ hạn thanh toán của công nợ còn lại và đơn hàng đang mở. */
export function CashForecastScreen() {
  const [p, setP] = useState({
    unit: 'week' as 'week' | 'month', count: 12, includeOverdue: true, includeOrders: true, includeLoans: true, includeTaxes: true, includeTaxEstimates: true, includeRecurring: true,
    includePayroll: true,
  });
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [period, setPeriod] = useState<number | null>(null);
  async function run() {
    setLoading(true);
    try {
      setData(await get<Data>('/reports/cash-forecast', p));
      setPeriod(null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Thang biểu đồ: có kỳ âm thì đo từ số thấp nhất; không thì đáy = thấp nhất trừ nửa biên độ để thấy rõ lên xuống.
  const vals = (data?.periods ?? []).map((x) => Number(x.closing));
  const hi = Math.max(0, ...vals);
  const loRaw = Math.min(...vals, hi);
  const lo = loRaw < 0 ? loRaw : Math.max(0, loRaw - Math.max((hi - loRaw) * 0.5, hi * 0.05));
  const barH = (v: number) => (hi === lo ? 60 : 8 + ((v - lo) / (hi - lo)) * 92);
  const items = useMemo(() => (data?.items ?? []).filter((i) => period === null || i.period === period), [data, period]);
  const columns = useMemo<Column<Item>[]>(() => [
    { key: 'date', title: 'Ngày dự kiến', type: 'date', width: 100 },
    { key: 'kind', title: 'Loại', width: 190, value: (r) => KIND[r.kind] },
    { key: 'partner_code', title: 'Mã đối tượng', width: 100 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 180 },
    { key: 'doc', title: 'Chứng từ / đơn / căn cứ', width: 420 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 130, total: true },
    { key: 'overdue', title: 'Quá hạn', type: 'bool', width: 75 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar report-params">
        <label className="tb-field">Theo
          <select className="inp tb-select" value={p.unit} onChange={(e) => { const u = e.target.value as 'week' | 'month'; setP({ ...p, unit: u, count: u === 'month' ? 6 : 12 }); }}>
            <option value="week">Tuần</option><option value="month">Tháng</option>
          </select>
        </label>
        <label className="tb-field">Số kỳ <input className="inp num" style={{ width: 60 }} type="number" min={1} max={p.unit === 'month' ? 24 : 52} value={p.count}
          onChange={(e) => setP({ ...p, count: Number(e.target.value) || 1 })} /></label>
        <label className="tb-field"><input type="checkbox" checked={p.includeOverdue} onChange={(e) => setP({ ...p, includeOverdue: e.target.checked })} /> Gồm khoản đã quá hạn (dồn vào kỳ đầu)</label>
        <span className="tb-field">Gồm
          <label><input type="checkbox" checked={p.includeOrders} onChange={(e) => setP({ ...p, includeOrders: e.target.checked })} /> đơn hàng mở</label>
          <label><input type="checkbox" checked={p.includeLoans} onChange={(e) => setP({ ...p, includeLoans: e.target.checked })} /> nợ vay, cho vay</label>
          <label><input type="checkbox" checked={p.includeTaxes} onChange={(e) => setP({ ...p, includeTaxes: e.target.checked })} /> thuế</label>
          <label title="Kỳ đang mở và các kỳ sau: bình quân 3 kỳ đã kết thúc gần nhất; TNDN quý chưa ghi nhận theo lợi nhuận × thuế suất">
            <input type="checkbox" checked={p.includeTaxes && p.includeTaxEstimates} disabled={!p.includeTaxes}
              onChange={(e) => setP({ ...p, includeTaxEstimates: e.target.checked })} /> thuế kỳ tới (ước tính)</label>
          <label><input type="checkbox" checked={p.includePayroll} onChange={(e) => setP({ ...p, includePayroll: e.target.checked })} /> lương</label>
          <label><input type="checkbox" checked={p.includeRecurring} onChange={(e) => setP({ ...p, includeRecurring: e.target.checked })} /> thu chi định kỳ</label>
        </span>
        <button className="btn btn-primary" onClick={run} disabled={loading}><Play size={14} /> Xem</button>
        <button className="btn" onClick={() => drillTo('cash/recurring', {})} title="Lương, thuê nhà, điện nước… lặp lại hằng tháng / quý / năm"><ListPlus size={14} /> Khoản định kỳ</button>
      </div>
      <div className="split-fill" style={{ overflowY: 'auto' }}>
        {data && (
          <>
            <div className="report-head">
              <h2>DỰ BÁO DÒNG TIỀN</h2>
              <div className="muted">
                Từ {fmtDate(data.as_of)} · Tồn quỹ hiện tại <b>{fmtMoney(data.opening)}</b> · Thấp nhất <b className={data.lowest < 0 ? 'text-err' : ''}>{fmtMoney(data.lowest)}</b>
                {data.first_negative ? <> · <b className="text-err">Thiếu tiền từ kỳ {data.first_negative}</b></> : ' · Không kỳ nào âm tiền'}
                {(data.beyond_in > 0 || data.beyond_out > 0) && <> · Sau khoảng dự báo: thu {fmtMoney(data.beyond_in)}, chi {fmtMoney(data.beyond_out)}</>}
              </div>
            </div>
            {data.warnings?.map((w) => <div key={w} className="check-strip warn"><AlertTriangle size={14} /> {w}</div>)}
            <div className="cf-bars" role="group" aria-label="Tồn quỹ cuối từng kỳ — bấm cột để xem chi tiết kỳ">
              {data.periods.map((x) => (
                <button key={x.index} type="button" className={'cf-bar' + (period === x.index ? ' is-on' : '')} onClick={() => setPeriod(period === x.index ? null : x.index)}
                  title={`${x.label}: tồn cuối ${fmtMoney(x.closing)}`}>
                  <span className={'cf-fill' + (x.closing < 0 ? ' neg' : '')} style={{ height: `${barH(Number(x.closing))}%` }} />
                  <small>{x.label}</small>
                </button>
              ))}
            </div>
            <div className="cf-table-wrap" tabIndex={0} role="region" aria-label="Bảng dự báo dòng tiền">
              <table className="plain-table cf-table">
                <thead><tr><th>Khoản mục</th>{data.periods.map((x) => (
                  <th key={x.index} className={'num' + (period === x.index ? ' is-on' : '')} onClick={() => setPeriod(period === x.index ? null : x.index)}>{x.label}</th>
                ))}</tr></thead>
                <tbody>{ROWS.map((r) => (
                  <tr key={r.key} className={r.bold ? 'cf-strong' : ''}>
                    <td>{r.title}</td>
                    {data.periods.map((x) => {
                      const v = Number(x[r.key]);
                      return <td key={x.index} className={'num' + (v < 0 && (r.key === 'closing' || r.key === 'opening' || r.key === 'net') ? ' text-err' : '')}>
                        {v === 0 && r.sign ? '' : (r.sign === -1 && v ? '−' : '') + fmtMoney(v)}
                      </td>;
                    })}
                  </tr>
                ))}</tbody>
              </table>
            </div>
            <div className="muted small pad">
              {period === null ? 'Tất cả khoản dự kiến' : `Khoản dự kiến kỳ ${data.periods[period]?.label}`} — bấm cột / thanh để lọc theo kỳ.
              Thu / chi lấy theo hạn thanh toán của hoá đơn còn nợ (đã trừ tiền đã thu / trả); đơn hàng: ngày giao + số ngày được nợ; nợ vay theo lịch
              trả nợ khế ước (khế ước chưa khai lịch: tiền lãi theo ngày trả lãi, gốc + lãi kỳ cuối vào ngày đáo hạn); thuế theo hạn nộp của số còn nợ (GTGT kỳ chưa khấu trừ đã trừ thuế
              đầu vào); thuế ước tính: kỳ đang mở và kỳ sau = bình quân 3 kỳ đã kết thúc gần nhất trừ số đã ghi nhận, TNDN quý chưa ghi nhận = lợi nhuận
              quý × thuế suất, TNDN quý đang mở (đã qua từ 30 ngày) = lợi nhuận từ đầu quý đến ngày xem quy ra cả quý × thuế suất; đơn mua của nhà cung cấp
              nước ngoài: thuế nhập khẩu, TTĐB, GTGT hàng nhập khẩu nộp khi hàng về (ngày giao) theo thuế suất lần nhập khẩu gần nhất của mặt hàng — GTGT
              hàng nhập khẩu được trừ vào GTGT ước tính của kỳ hàng về; khoản định kỳ theo danh mục;
              lương: phần còn phải trả của bảng lương + ước tính các tháng sau bằng bảng lương gần nhất (ngày trả lương ở Tuỳ chọn đơn vị).
            </div>
          </>
        )}
        <div style={{ flex: 1, minHeight: 260, display: 'flex', flexDirection: 'column' }}>
          <DataGrid rows={items} columns={columns} rowKey={(r) => `${r.kind}-${r.doc}-${r.date}-${r.partner_code}`} loading={loading}
            rowClass={(r) => (r.overdue ? 'row-overdue' : undefined)} storageKey="cash-forecast-items" exportName="Du bao dong tien"
            emptyText="Không có khoản thu / chi dự kiến" />
        </div>
      </div>
    </div>
  );
}
