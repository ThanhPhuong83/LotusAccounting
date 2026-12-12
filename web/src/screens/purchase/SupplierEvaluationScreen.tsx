import { useEffect, useMemo, useState } from 'react';
import { Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

// ================================================================ Đánh giá nhà cung cấp (155)

type EvalRow = {
  partner_id: number; partner_code: string; partner_name: string; purchase: number; price_diff_percent: number | null;
  po_lines: number; late_lines: number; po_value: number; on_time_value: number; received_value: number;
  returns: number; allowances: number; match_issues: number;
  price_score: number | null; time_score: number | null; qty_score: number | null; quality_score: number | null;
  qc_inspections: number; qc_inspected_value: number; qc_rejected_value: number; qc_reject_percent: number | null; qc_score: number | null;
  total_score: number | null; grade: string | null; last_grade: string | null; last_total: number | null; last_period_to: string | null;
};
type EvalResult = { from: string; to: string; rows: EvalRow[] };
type Params = Range & { wPrice: number; wTime: number; wQty: number; wQuality: number; wQc: number; graceDays: number };

type PoLine = { order_no: string; item_code: string; item_name: string; quantity: number; value: number; delivery_date: string; on_time: number; received: number; first_receipt: string | null; late: boolean };
type PriceLine = { voucher_no: string; voucher_date: string; item_code: string; item_name: string; quantity: number; unit_price: number; avg_price: number; diff_percent: number };
type Defect = { voucher_no: string; voucher_type: string; voucher_date: string; description: string | null; amount: number };
type Inspection = { id: number; insp_no: string; decided_date: string; voucher_type: string; voucher_no: string; item_code: string; item_name: string; quantity: number; accepted_qty: number; rejected_qty: number; reject_reason: string | null };
type History = { id: number; period_from: string; period_to: string; price_score: number | null; time_score: number | null; qty_score: number | null; quality_score: number | null; qc_score: number | null; total_score: number; grade: string; note: string | null; created_at: string; created_by_name: string | null };
type Detail = { po_lines: PoLine[]; prices: PriceLine[]; defects: Defect[]; history: History[]; inspections: Inspection[] };

const GRADE_CLASS: Record<string, string> = { A: 'badge-ok', B: 'badge-info', C: 'badge-warn', D: 'badge-err' };

export function GradeBadge({ grade, title }: { grade: string | null | undefined; title?: string }) {
  if (!grade) return <span className="muted">—</span>;
  return <span className={'badge ' + (GRADE_CLASS[grade] ?? '')} title={title}>Hạng {grade}</span>;
}

const sc = (v: number | null) => (v == null ? '—' : fmtMoney(v, 1));
const score = (v: number | null) => (v == null ? <span className="muted" title="Không có số liệu trong kỳ — bỏ khỏi tổng điểm">—</span> : fmtMoney(v, 1));

export function SupplierEvaluationScreen() {
  const [params, setParams] = useState<Params>({ ...presetRange('year'), wPrice: 30, wTime: 30, wQty: 20, wQuality: 20, wQc: 0, graceDays: 0 });
  const query = () => ({ from: params.from, to: params.to, wPrice: params.wPrice, wTime: params.wTime, wQty: params.wQty, wQuality: params.wQuality, wQc: params.wQc, graceDays: params.graceDays });
  const { data, loading, ranAt, run } = useReport(() => get<EvalResult>('/ap/supplier-evaluation', query()));
  const [open, setOpen] = useState<EvalRow | null>(null);
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  async function saveRun() {
    if (!params.from || !params.to) return;
    if (!(await confirmDialog(<>Lưu kết quả đánh giá kỳ {fmtDate(params.from)} – {fmtDate(params.to)} cho {(data?.rows ?? []).filter((r) => r.total_score != null).length} nhà cung cấp?
      Đã lưu cùng kỳ thì thay điểm (giữ ghi chú). Xếp hạng gần nhất hiện ở so sánh báo giá nhà cung cấp.</>, { okText: 'Lưu kết quả' }))) return;
    try {
      const r = await post<{ saved: number }>('/ap/supplier-evaluations', {
        from: params.from, to: params.to, w_price: params.wPrice, w_time: params.wTime, w_qty: params.wQty, w_quality: params.wQuality, w_qc: params.wQc, grace_days: params.graceDays,
      });
      toast(`Đã lưu kết quả ${r.saved} nhà cung cấp.`);
      run();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<EvalRow>[]>(() => [
    { key: 'grade', title: 'Hạng', width: 74, align: 'center', render: (r) => <GradeBadge grade={r.grade} /> },
    { key: 'partner_code', title: 'Mã NCC', width: 86, render: (r) => <span className="link">{r.partner_code}</span> },
    { key: 'partner_name', title: 'Nhà cung cấp', width: 190 },
    { key: 'total_score', title: 'Tổng điểm', type: 'number', decimals: 1, width: 86, render: (r) => <b>{score(r.total_score)}</b> },
    { key: 'price_score', title: 'Giá', type: 'number', decimals: 1, width: 70, render: (r) => score(r.price_score) },
    {
      key: 'price_diff_percent', title: 'Chênh giá BQ', width: 98, align: 'right',
      value: (r) => r.price_diff_percent ?? '',
      render: (r) => (r.price_diff_percent == null ? <span className="muted" title="Không có mặt hàng mua từ 2 nhà cung cấp trở lên">—</span>
        : <span className={r.price_diff_percent > 0 ? 'text-err' : ''}>{r.price_diff_percent > 0 ? '+' : ''}{fmtMoney(r.price_diff_percent, 1)}%</span>),
    },
    { key: 'time_score', title: 'Đúng hạn', type: 'number', decimals: 1, width: 80, render: (r) => score(r.time_score) },
    { key: 'qty_score', title: 'Đủ SL', type: 'number', decimals: 1, width: 70, render: (r) => score(r.qty_score) },
    { key: 'quality_score', title: 'Chất lượng', type: 'number', decimals: 1, width: 84, render: (r) => score(r.quality_score) },
    { key: 'qc_score', title: 'Kiểm tra nhập', type: 'number', decimals: 1, width: 90, render: (r) => score(r.qc_score) },
    {
      key: 'qc_reject_percent', title: 'Tỷ lệ không đạt', width: 104, align: 'right',
      value: (r) => r.qc_reject_percent ?? '',
      render: (r) => (r.qc_reject_percent == null ? <span className="muted" title="Không có phiếu kiểm tra chất lượng kết luận trong kỳ">—</span>
        : <span className={r.qc_reject_percent > 0 ? 'text-err' : ''} title={`${r.qc_inspections} phiếu kiểm · giá trị kiểm ${fmtMoney(r.qc_inspected_value)} · không đạt ${fmtMoney(r.qc_rejected_value)}`}>{fmtMoney(r.qc_reject_percent, 2)}%</span>),
    },
    { key: 'po_lines', title: 'Dòng đơn đến hạn', type: 'number', width: 96 },
    { key: 'late_lines', title: 'Trễ / thiếu', type: 'number', width: 80, render: (r) => (r.late_lines > 0 ? <span className="text-err">{r.late_lines}</span> : '0') },
    { key: 'purchase', title: 'Giá trị mua', type: 'money', width: 120, total: true },
    { key: 'defects', title: 'Trả lại + giảm giá', type: 'money', width: 120, total: true, value: (r) => Number(r.returns) + Number(r.allowances) },
    { key: 'match_issues', title: 'HĐ lệch đơn', type: 'number', width: 84 },
    {
      key: 'last_grade', title: 'Đã lưu gần nhất', width: 120, align: 'center',
      value: (r) => (r.last_grade ? `${r.last_grade} (${fmtDate(r.last_period_to)})` : ''),
      render: (r) => (r.last_grade ? <><GradeBadge grade={r.last_grade} /> <span className="muted small">{fmtDate(r.last_period_to)}</span></> : <span className="muted">—</span>),
    },
  ], []);

  const num = (key: keyof Params, label: string, max = 100) => (
    <label className="tb-field" title={label}>{label}
      <input className="inp" type="number" min={0} max={max} style={{ width: 54 }} aria-label={label} value={params[key] as number}
        onChange={(e) => setParams({ ...params, [key]: Math.max(0, Math.min(max, Math.round(Number(e.target.value) || 0))) })} />
    </label>
  );

  return (
    <ReportFrame
      screenKey="purchase/supplier-evaluation"
      params={params}
      setParams={setParams}
      onRun={run}
      loading={loading}
      ranAt={ranAt}
      extra={<>
        {num('wPrice', 'Giá %')}{num('wTime', 'Đúng hạn %')}{num('wQty', 'Đủ SL %')}{num('wQuality', 'Chất lượng %')}{num('wQc', 'Kiểm tra nhập %')}{num('graceDays', 'Trễ cho phép (ngày)', 60)}
      </>}
      actions={<button className="btn" disabled={!can('voucher.edit') || !data?.rows.length} onClick={saveRun}><Save size={14} /> Lưu kết quả kỳ</button>}
    >
      <div className="report-head">
        <h2>ĐÁNH GIÁ NHÀ CUNG CẤP</h2>
        <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · trọng số giá {params.wPrice} · đúng hạn {params.wTime} · đủ số lượng {params.wQty} · chất lượng {params.wQuality} · kiểm tra nhập {params.wQc}</div>
      </div>
      <div className="muted small pad">
        Giá: đơn giá mua sau chiết khấu so với giá bình quân các nhà cung cấp cùng mặt hàng trong kỳ (đắt hơn 1% trừ 2 điểm). Đúng hạn / đủ số lượng: phần giá trị dòng
        đơn mua (có ngày giao trong kỳ) đã nhận đến hạn giao (+ số ngày trễ cho phép) / đến cuối kỳ. Chất lượng: trả lại + giảm giá hàng mua so với giá trị mua (1% trừ 5 điểm).
        Kiểm tra nhập: giá trị hàng đạt trên giá trị hàng đã kiểm theo đơn giá nhập (phiếu kiểm tra chất lượng hoá đơn mua / phiếu nhập từ nhà cung cấp kết luận trong kỳ) — điểm = % giá trị đạt.
        Tiêu chí không có số liệu bỏ khỏi tổng. Hạng A ≥ 85, B ≥ 70, C ≥ 50, D dưới 50. Bấm đúp một dòng để xem chi tiết.
      </div>
      <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.partner_id} totalsOnTop loading={loading} onOpen={setOpen}
        storageKey="purchase/supplier-evaluation" exportName={`Danh gia nha cung cap ${params.from}_${params.to}`}
        emptyText="Không có nhà cung cấp có hoá đơn mua / đơn mua đến hạn trong kỳ" />
      {open && <SupplierEvalDetail row={open} params={params} onClose={() => setOpen(null)} onChanged={run} />}
    </ReportFrame>
  );
}

function SupplierEvalDetail({ row, params, onClose, onChanged }: { row: EvalRow; params: Params; onClose: () => void; onChanged: () => void }) {
  const [d, setD] = useState<Detail | null>(null);
  const [tab, setTab] = useState<'po' | 'price' | 'defect' | 'qc' | 'history'>('po');
  const load = () => get<Detail>('/ap/supplier-evaluation/detail', { partnerId: row.partner_id, from: params.from, to: params.to, graceDays: params.graceDays })
    .then(setD, (e) => toast(errorText(e), 'error'));
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [row.partner_id]);
  const canEdit = can('voucher.edit');

  async function note(h: History) {
    const text = window.prompt(`Ghi chú kỳ ${fmtDate(h.period_from)} – ${fmtDate(h.period_to)}`, h.note ?? '');
    if (text === null) return;
    try {
      await put(`/ap/supplier-evaluations/${h.id}`, { note: text });
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function remove(h: History) {
    if (!(await confirmDialog(<>Xoá kết quả đã lưu kỳ {fmtDate(h.period_from)} – {fmtDate(h.period_to)}?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/ap/supplier-evaluations/${h.id}`);
      load();
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <Dialog title={<>{row.partner_code} — {row.partner_name} <GradeBadge grade={row.grade} /></>} onClose={onClose} width={980}
      footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div className="muted small" style={{ marginBottom: 6 }}>
        Tổng điểm <b>{row.total_score == null ? '—' : fmtMoney(row.total_score, 1)}</b> · giá {sc(row.price_score)} · đúng hạn {sc(row.time_score)} · đủ số lượng {sc(row.qty_score)}
        {' '}· chất lượng {sc(row.quality_score)} · kiểm tra nhập {sc(row.qc_score)}
        {row.qc_reject_percent != null && <> (không đạt {fmtMoney(row.qc_reject_percent, 2)}% giá trị kiểm)</>}
      </div>
      <div className="panel-title panel-tabs">
        <button className={'tab' + (tab === 'po' ? ' on' : '')} onClick={() => setTab('po')}>Đơn mua đến hạn ({d?.po_lines.length ?? 0})</button>
        <button className={'tab' + (tab === 'price' ? ' on' : '')} onClick={() => setTab('price')}>Giá so bình quân ({d?.prices.length ?? 0})</button>
        <button className={'tab' + (tab === 'defect' ? ' on' : '')} onClick={() => setTab('defect')}>Trả lại, giảm giá ({d?.defects.length ?? 0})</button>
        <button className={'tab' + (tab === 'qc' ? ' on' : '')} onClick={() => setTab('qc')}>Kiểm tra khi nhập ({d?.inspections.length ?? 0})</button>
        <button className={'tab' + (tab === 'history' ? ' on' : '')} onClick={() => setTab('history')}>Kết quả đã lưu ({d?.history.length ?? 0})</button>
      </div>
      <div style={{ maxHeight: 420, overflow: 'auto' }}>
        {!d ? <div className="muted pad">Đang tải…</div> : tab === 'po' ? (
          <table className="plain-table">
            <thead><tr><th>Đơn mua</th><th>Mặt hàng</th><th className="r">Số đặt</th><th className="r">Giá trị</th><th>Hạn giao</th><th className="r">Nhận đúng hạn</th><th className="r">Đã nhận</th><th>Nhận lần đầu</th></tr></thead>
            <tbody>
              {d.po_lines.map((l, k) => (
                <tr key={k} className={l.late ? 'row-overdue' : ''}>
                  <td>{l.order_no}</td><td>{l.item_code} – {l.item_name}</td><td className="r">{fmtMoney(l.quantity, 3)}</td><td className="r">{fmtMoney(l.value)}</td>
                  <td>{fmtDate(l.delivery_date)}</td><td className="r">{fmtMoney(l.on_time, 3)}</td><td className="r">{fmtMoney(l.received, 3)}</td><td>{fmtDate(l.first_receipt)}</td>
                </tr>
              ))}
              {d.po_lines.length === 0 && <tr><td colSpan={8} className="muted center pad">Không có dòng đơn mua có ngày giao trong kỳ.</td></tr>}
            </tbody>
          </table>
        ) : tab === 'price' ? (
          <table className="plain-table">
            <thead><tr><th>Hoá đơn</th><th>Ngày</th><th>Mặt hàng</th><th className="r">Số lượng</th><th className="r">Đơn giá</th><th className="r">Giá BQ các NCC</th><th className="r">Chênh</th></tr></thead>
            <tbody>
              {d.prices.map((l, k) => (
                <tr key={k}>
                  <td>{l.voucher_no}</td><td>{fmtDate(l.voucher_date)}</td><td>{l.item_code} – {l.item_name}</td><td className="r">{fmtMoney(l.quantity, 3)}</td>
                  <td className="r">{fmtMoney(l.unit_price, 2)}</td><td className="r">{fmtMoney(l.avg_price, 2)}</td>
                  <td className={'r' + (Number(l.diff_percent) > 0 ? ' text-err' : '')}>{Number(l.diff_percent) > 0 ? '+' : ''}{fmtMoney(l.diff_percent, 1)}%</td>
                </tr>
              ))}
              {d.prices.length === 0 && <tr><td colSpan={7} className="muted center pad">Không có mặt hàng mua từ 2 nhà cung cấp trở lên trong kỳ.</td></tr>}
            </tbody>
          </table>
        ) : tab === 'defect' ? (
          <table className="plain-table">
            <thead><tr><th>Chứng từ</th><th>Loại</th><th>Ngày</th><th>Diễn giải</th><th className="r">Số tiền</th></tr></thead>
            <tbody>
              {d.defects.map((x, k) => (
                <tr key={k}><td>{x.voucher_no}</td><td>{x.voucher_type === 'TM' ? 'Trả lại hàng mua' : 'Giảm giá hàng mua'}</td><td>{fmtDate(x.voucher_date)}</td><td>{x.description}</td><td className="r">{fmtMoney(x.amount)}</td></tr>
              ))}
              {d.defects.length === 0 && <tr><td colSpan={5} className="muted center pad">Không có hàng trả lại / giảm giá hàng mua trong kỳ.</td></tr>}
            </tbody>
          </table>
        ) : tab === 'qc' ? (
          <table className="plain-table">
            <thead><tr><th>Phiếu kiểm</th><th>Kết luận</th><th>Chứng từ nhập</th><th>Mặt hàng</th><th className="r">Số nhập</th><th className="r">Đạt</th><th className="r">Không đạt</th><th>Lý do</th></tr></thead>
            <tbody>
              {d.inspections.map((x) => (
                <tr key={x.id} className={Number(x.rejected_qty) > 0 ? 'row-overdue' : ''}>
                  <td>{x.insp_no}</td><td>{fmtDate(x.decided_date)}</td><td>{x.voucher_no}</td><td>{x.item_code} – {x.item_name}</td>
                  <td className="r">{fmtMoney(x.quantity, 3)}</td><td className="r">{fmtMoney(x.accepted_qty, 3)}</td><td className="r">{fmtMoney(x.rejected_qty, 3)}</td><td>{x.reject_reason}</td>
                </tr>
              ))}
              {d.inspections.length === 0 && <tr><td colSpan={8} className="muted center pad">Không có phiếu kiểm tra chất lượng kết luận trong kỳ.</td></tr>}
            </tbody>
          </table>
        ) : (
          <table className="plain-table">
            <thead><tr><th>Kỳ</th><th>Hạng</th><th className="r">Tổng</th><th className="r">Giá</th><th className="r">Đúng hạn</th><th className="r">Đủ SL</th><th className="r">Chất lượng</th><th className="r">Kiểm tra nhập</th><th>Ghi chú</th><th>Lưu bởi</th><th /></tr></thead>
            <tbody>
              {d.history.map((h) => (
                <tr key={h.id}>
                  <td>{fmtDate(h.period_from)} – {fmtDate(h.period_to)}</td><td><GradeBadge grade={h.grade} /></td><td className="r"><b>{fmtMoney(h.total_score, 1)}</b></td>
                  <td className="r">{sc(h.price_score)}</td><td className="r">{sc(h.time_score)}</td><td className="r">{sc(h.qty_score)}</td><td className="r">{sc(h.quality_score)}</td><td className="r">{sc(h.qc_score)}</td>
                  <td>{canEdit ? <button type="button" className="link-btn" onClick={() => note(h)}>{h.note || 'Thêm ghi chú'}</button> : h.note}</td>
                  <td className="small">{h.created_by_name} · {fmtDate(h.created_at)}</td>
                  <td>{canEdit && <button className="icon-btn" aria-label="Xoá kết quả" onClick={() => remove(h)}><Trash2 size={14} /></button>}</td>
                </tr>
              ))}
              {d.history.length === 0 && <tr><td colSpan={11} className="muted center pad">Chưa lưu kết quả kỳ nào — bấm "Lưu kết quả kỳ".</td></tr>}
            </tbody>
          </table>
        )}
      </div>
    </Dialog>
  );
}
