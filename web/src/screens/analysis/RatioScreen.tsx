import { useEffect, useState } from 'react';
import { ArrowDown, ArrowUp, Settings2 } from 'lucide-react';
import { MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, put } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

type Ratio = {
  group: string; code: string; name: string; unit: string; formula: string; hint: string; current: number | null; previous: number | null;
  min: number | null; max: number | null; standard: string | null; custom_standard: boolean;
  status: 'ok' | 'low' | 'high' | null; previous_status: 'ok' | 'low' | 'high' | null; trend: 'up' | 'down' | 'same' | null; better: boolean | null;
};
type Data = { days: number; compare: 'period' | 'year'; prev_from: string; prev_to: string; rows: Ratio[]; basis: Record<string, number> };
type Params = Range & { compare: 'period' | 'year' };
type Std = { group: string; code: string; name: string; unit: string; default_min: number | null; default_max: number | null; min: number | null; max: number | null; custom: boolean };

/**
 * Các chỉ số phân tích tài chính: cơ cấu tài chính, khả năng thanh toán, hiệu quả hoạt động, khả năng sinh lời — kỳ này so với kỳ liền trước hoặc cùng kỳ
 * năm trước; tô đỏ chỉ số ngoài tiêu chuẩn (tiêu chuẩn mặc định, đơn vị sửa được); mũi tên xanh / đỏ theo chiều tốt / xấu.
 */
export function RatioScreen() {
  const [params, setParams] = useState<Params>({ ...presetRange('month'), compare: 'period' });
  const [editStd, setEditStd] = useState(false);
  const { data, loading, ranAt, run } = useReport(() => get<Data>('/reports/financial-ratios', params));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const fmt = (v: number | null, unit: string) => (v === null || v === undefined ? '—' : fmtMoney(v, unit === 'ngày' ? 0 : 2));
  const groups = [...new Set((data?.rows ?? []).map((r) => r.group))];
  const bad = (s: Ratio['status']) => (s === 'low' || s === 'high' ? 'text-err' : undefined);
  const outCount = (data?.rows ?? []).filter((r) => r.status === 'low' || r.status === 'high').length;
  return (
    <ReportFrame screenKey="analysis/ratios" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <select className="inp tb-select" aria-label="So sánh với" value={params.compare} onChange={(e) => setParams({ ...params, compare: e.target.value as Params['compare'] })}
          data-testid="ratio-compare">
          <option value="period">So với kỳ liền trước</option>
          <option value="year">So với cùng kỳ năm trước</option>
        </select>
      </>}
      actions={can('sys.admin') ? <button className="btn" onClick={() => setEditStd(true)}><Settings2 size={14} /> Tiêu chuẩn</button> : undefined}>
      <div className="report-head">
        <h2>CÁC CHỈ SỐ TÀI CHÍNH CƠ BẢN</h2>
        <div className="muted">Kỳ này {fmtDate(params.from)} – {fmtDate(params.to)} ({data?.days ?? 0} ngày)
          {data && <> · kỳ trước {fmtDate(data.prev_from)} – {fmtDate(data.prev_to)} ({data.compare === 'period' ? 'kỳ liền trước' : 'cùng kỳ năm trước'})</>}
          {data && <> · Tổng tài sản {fmtMoney(data.basis.assets)} · Doanh thu thuần {fmtMoney(data.basis.revenue)} · LNST {fmtMoney(data.basis.profit_after_tax)}</>}</div>
        {data && <div className={outCount ? 'text-err small' : 'muted small'} data-testid="ratio-out">
          {outCount ? `${outCount} chỉ số nằm ngoài tiêu chuẩn (tô đỏ).` : 'Mọi chỉ số có tiêu chuẩn đều đạt.'} Chỉ số vòng quay được quy năm khi so với tiêu chuẩn.</div>}
      </div>
      <div className="cf-table-wrap">
        <table className="plain-table cf-table ratio-table" data-testid="ratio-table">
          <thead><tr><th>Chỉ số</th><th>ĐVT</th><th className="num">Kỳ trước</th><th className="num">Kỳ này</th><th>+/−</th><th className="num">Tiêu chuẩn</th><th>Cách tính</th></tr></thead>
          <tbody>{groups.map((g) => [
            <tr key={g} className="cf-strong"><td colSpan={7}>{g}</td></tr>,
            ...(data?.rows ?? []).filter((r) => r.group === g).map((r) => (
              <tr key={r.code} title={r.hint || undefined}>
                <td style={{ paddingLeft: /days$/.test(r.code) ? 28 : undefined }}>{r.name}</td>
                <td>{r.unit}</td>
                <td className={'num ' + (bad(r.previous_status) ?? '')}>{fmt(r.previous, r.unit)}</td>
                <td className={'num ' + (bad(r.status) ?? '')}><b>{fmt(r.current, r.unit)}</b></td>
                <td>{r.trend === 'up' || r.trend === 'down'
                  ? <span className={r.better === true ? 'text-ok' : r.better === false ? 'text-err' : 'muted'} title={r.better === true ? 'Tốt lên' : r.better === false ? 'Xấu đi' : ''}>
                      {r.trend === 'up' ? <ArrowUp size={14} /> : <ArrowDown size={14} />}</span>
                  : null}</td>
                <td className="num">{r.standard ?? ''}{r.custom_standard && <span className="muted small"> *</span>}</td>
                <td className="muted small">{r.formula}</td>
              </tr>
            )),
          ])}</tbody>
        </table>
      </div>
      {editStd && <StandardsDialog onClose={() => setEditStd(false)} onSaved={() => { setEditStd(false); run(); }} />}
    </ReportFrame>
  );
}

/** Sửa tiêu chuẩn chỉ số của đơn vị (trống cả hai cận = không đánh giá); "Mặc định" trả về mức của phần mềm. */
function StandardsDialog({ onClose, onSaved }: { onClose: () => void; onSaved: () => void }) {
  const [rows, setRows] = useState<Std[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<Std[]>('/reports/financial-ratios/standards').then(setRows, (e) => setErr(errorText(e)));
  }, []);
  const set = (code: string, p: Partial<Std>) => setRows((rs) => rs.map((r) => (r.code === code ? { ...r, ...p } : r)));
  async function save() {
    setBusy(true);
    setErr('');
    try {
      const r = await put<{ saved: number }>('/reports/financial-ratios/standards', { items: rows.map((x) => ({ code: x.code, min: x.min, max: x.max })) });
      toast(`Đã lưu tiêu chuẩn (${r.saved} chỉ số khác mặc định).`);
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Tiêu chuẩn chỉ số tài chính" onClose={onClose} width={760}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Tiêu chuẩn vòng quay tính theo năm. Để trống cả hai = không đánh giá.</span>}
        <button className="btn" onClick={() => setRows(rows.map((r) => ({ ...r, min: r.default_min, max: r.default_max })))}>Dùng mặc định</button>
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button></>}>
      <div style={{ maxHeight: 520, overflow: 'auto' }}>
        <table className="mini-table">
          <thead><tr><th>Chỉ số</th><th>ĐVT</th><th className="num" style={{ width: 120 }}>Từ (≥)</th><th className="num" style={{ width: 120 }}>Đến (≤)</th><th>Mặc định</th></tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.code}>
                <td>{r.name}</td><td>{r.unit}</td>
                <td><MoneyInput value={r.min} decimals={2} onChange={(v) => set(r.code, { min: v })} /></td>
                <td><MoneyInput value={r.max} decimals={2} onChange={(v) => set(r.code, { max: v })} /></td>
                <td className="muted small">{[r.default_min != null && `≥ ${r.default_min}`, r.default_max != null && `≤ ${r.default_max}`].filter(Boolean).join(', ') || '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </Dialog>
  );
}
