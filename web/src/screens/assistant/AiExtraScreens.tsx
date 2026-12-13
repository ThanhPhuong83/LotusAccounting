import { useEffect, useMemo, useState } from 'react';
import { Copy, Database, Sparkles } from 'lucide-react';
import { DataGrid, gridParams, type Column, type GridPageResult } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { printVoucher } from '../printVoucher';
import { openTradeVoucher } from '../trade/tradeTypes';
import { ReportFrame, presetRange, useRemoteGrid, type Range } from '../reports/ReportFrame';
import { renderMarkdown } from './AssistantScreen';

// ================================================================ Soát xét chứng từ bất thường

type Severity = 'high' | 'medium' | 'low';
type AnoRow = {
  rule: string; rule_name: string; severity: Severity; voucher_id: number | null; voucher_type: string | null; voucher_no: string | null;
  voucher_date: string | null; partner_name: string | null; amount: number; detail: string;
};
type AnoSummary = { rule: string; name: string; severity: Severity; count: number };
const SEV: Record<Severity, { label: string; cls: string }> = { high: { label: 'Cao', cls: 'badge-err' }, medium: { label: 'Trung bình', cls: 'badge-warn' }, low: { label: 'Thấp', cls: '' } };

function openAny(type: string | null, id: number | null) {
  if (!type || !id) return;
  try {
    if (!openTradeVoucher(type, id)) printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

export function AnomalyScreen() {
  const [params, setParams] = useState<Range & { rule: string }>({ ...presetRange('month'), rule: '' });
  /** Đếm theo dấu hiệu (trên toàn bộ kết quả) — máy chủ trả kèm mỗi trang. */
  const [data, setData] = useState<{ all: number; summary: AnoSummary[] } | null>(null);
  // Phân trang phía máy chủ (cả năm có thể hàng chục nghìn dòng); chọn dấu hiệu = tải lại theo dấu hiệu đó.
  const { remote, run, ranAt, ran } = useRemoteGrid<AnoRow, typeof params>(params, async (p, g) => {
    const r = await get<GridPageResult<AnoRow> & { all: number; summary: AnoSummary[] }>('/reports/voucher-anomalies',
      { from: p.from, to: p.to, rule: p.rule || undefined, ...gridParams(g) });
    setData({ all: r.all, summary: r.summary });
    return r;
  });
  const rule = ran.rule;
  const pick = (r: string) => { const p = { ...params, rule: r }; setParams(p); run(p); };
  const columns = useMemo<Column<AnoRow>[]>(() => [
    {
      key: 'severity', title: 'Mức', width: 100, value: (r) => SEV[r.severity].label,
      render: (r) => <span className={'badge ' + SEV[r.severity].cls}>{SEV[r.severity].label}</span>,
    },
    { key: 'rule_name', title: 'Dấu hiệu', width: 300 },
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Chứng từ / TK', width: 120, render: (r) => (r.voucher_id ? <span className="link">{r.voucher_no}</span> : r.voucher_no) },
    { key: 'partner_name', title: 'Đối tượng', width: 180 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 130 },
    { key: 'detail', title: 'Chi tiết', width: 360 },
  ], []);
  return (
    <ReportFrame screenKey="ai/anomalies" params={params} setParams={setParams} onRun={() => run()} loading={false} ranAt={ranAt}>
      <div className="report-head">
        <h2>SOÁT XÉT CHỨNG TỪ BẤT THƯỜNG</h2>
        <div className="muted">Từ {fmtDate(ran.from)} đến {fmtDate(ran.to)} · kiểm theo quy tắc trên sổ sách; bấm đúp để mở chứng từ</div>
      </div>
      <div className="toolbar" style={{ flexWrap: 'wrap', rowGap: 6, padding: '0 0 6px' }}>
        <button className={'btn btn-sm' + (rule === '' ? ' btn-primary' : '')} onClick={() => pick('')}>Tất cả {data?.all ?? 0}</button>
        {(data?.summary ?? []).map((s) => (
          <button key={s.rule} className={'btn btn-sm' + (rule === s.rule ? ' btn-primary' : '')} disabled={s.count === 0} onClick={() => pick(s.rule)}>
            <span className={'badge ' + SEV[s.severity].cls} style={{ marginRight: 4 }}>{SEV[s.severity].label}</span>{s.name} {s.count}
          </button>
        ))}
      </div>
      <DataGrid rows={[]} remote={remote} columns={columns} rowKey={(r) => `${r.rule}-${r.voucher_id ?? r.voucher_no}-${r.detail}`} onOpen={(r) => openAny(r.voucher_type, r.voucher_id)}
        rowClass={(r) => (r.severity === 'high' ? 'row-overdue' : undefined)}
        storageKey="ai/anomalies" exportName={`Chung tu bat thuong ${ran.from}_${ran.to}`} emptyText="Không phát hiện chứng từ bất thường" />
    </ReportFrame>
  );
}

// ================================================================ AI nhận xét tình hình tài chính

type Insight = { text: string; model: string; usage: { input_tokens: number; output_tokens: number } };

export function InsightScreen() {
  const [params, setParams] = useState<Range>(presetRange('month'));
  const [status, setStatus] = useState<{ enabled: boolean; configured: boolean; model: string } | null>(null);
  const [result, setResult] = useState<Insight | null>(null);
  const [data, setData] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<{ enabled: boolean; configured: boolean; model: string }>('/assistant/status').then(setStatus, () => setStatus(null));
  }, []);
  async function generate() {
    setBusy(true);
    setResult(null);
    try {
      setResult(await post<Insight>('/assistant/insights', { from: params.from, to: params.to }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function showData() {
    try {
      setData(await get('/assistant/insights/data', { from: params.from, to: params.to }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const ready = !!status?.enabled && !!status?.configured;
  return (
    <ReportFrame screenKey="ai/insights" params={params} setParams={setParams} onRun={generate} loading={busy} ranAt={null}
      actions={<>
        <button className="btn" onClick={showData}><Database size={14} /> Xem số liệu gửi AI</button>
        <button className="btn" disabled={!result} onClick={() => result && navigator.clipboard.writeText(result.text).then(() => toast('Đã chép nhận xét.'))}><Copy size={14} /> Chép</button>
      </>}>
      <div className="report-head">
        <h2><Sparkles size={18} style={{ verticalAlign: -3 }} /> NHẬN XÉT TÌNH HÌNH TÀI CHÍNH</h2>
        <div className="muted">
          Kỳ {fmtDate(params.from)} – {fmtDate(params.to)} · bấm Xem để trợ lý AI đọc kết quả kinh doanh, bảng cân đối, tiền, công nợ, chứng từ bất thường và viết nhận xét
          {status && !ready && <span className="text-err"> · Chưa cấu hình nhà cung cấp AI (hoặc AI đang tắt / hết hạn mức) — chỉ xem được số liệu</span>}
        </div>
      </div>
      <div className="split-fill" style={{ overflow: 'auto', padding: '4px 4px 12px' }}>
        {busy && <div className="muted pad">Trợ lý đang đọc số liệu và viết nhận xét…</div>}
        {result && (
          <div className="from-inv-wrap" style={{ maxWidth: 900, padding: '8px 16px' }}>
            <div className="ai-md">{renderMarkdown(result.text)}</div>
            <div className="muted small pad">
              Viết bởi {result.model} · {fmtMoney(result.usage.input_tokens)} token đọc, {fmtMoney(result.usage.output_tokens)} token viết ·
              nhận xét do AI soạn từ sổ sách, cần kiểm tra trước khi gửi.
            </div>
          </div>
        )}
        {data !== null && (
          <details open={!result} style={{ marginTop: 10 }}>
            <summary className="muted">Số liệu gửi cho AI (JSON)</summary>
            <pre className="small" style={{ whiteSpace: 'pre-wrap', maxWidth: 900 }}>{JSON.stringify(data, null, 2)}</pre>
          </details>
        )}
      </div>
    </ReportFrame>
  );
}
