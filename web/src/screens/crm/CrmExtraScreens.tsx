import { useEffect, useMemo, useState } from 'react';
import { CalendarPlus, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { drillTo } from '../../lib/drill';
import { can } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

// ================================================================ Phân hạng khách hàng

export type Segment = 'vip' | 'loyal' | 'new' | 'regular' | 'at_risk' | 'lost' | 'none';
export const SEG: Record<Segment, { label: string; cls: string; hint: string }> = {
  vip: { label: 'VIP', cls: 'badge-ok', hint: '20% khách doanh số cao nhất, mua trong 90 ngày' },
  loyal: { label: 'Mua thường xuyên', cls: 'badge-ok', hint: 'Từ 4 lần mua trong kỳ, mua trong 90 ngày' },
  new: { label: 'Khách mới', cls: '', hint: 'Lần mua đầu trong 90 ngày' },
  regular: { label: 'Bình thường', cls: '', hint: 'Mua trong 90 ngày' },
  at_risk: { label: 'Có nguy cơ rời bỏ', cls: 'badge-warn', hint: '91–180 ngày chưa mua' },
  lost: { label: 'Đã rời bỏ', cls: 'badge-err', hint: 'Trên 180 ngày chưa mua' },
  none: { label: 'Chưa mua', cls: '', hint: 'Chưa có hoá đơn bán' },
};
type SegRow = {
  partner_id: number; code: string; name: string; phone: string | null; email: string | null; group_name: string | null;
  first_date: string | null; last_date: string | null; recency_days: number | null; orders: number; revenue: number; prev_revenue: number;
  growth: number | null; avg_order: number; receivable: number; last_contact: string | null; open_opportunities: number; segment: Segment;
};

export function CustomerSegmentScreen() {
  const [date, setDate] = useState<string | null>(isoToday());
  const [months, setMonths] = useState(12);
  const [filter, setFilter] = useState<Segment | ''>('');
  const [rows, setRows] = useState<SegRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [bulk, setBulk] = useState(false);
  async function load() {
    setLoading(true);
    try {
      setRows(await get<SegRow[]>('/crm/customer-segments', { date, months }));
      setPicked(new Set());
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
  const counts = useMemo(() => {
    const c: Partial<Record<Segment, { n: number; v: number }>> = {};
    for (const r of rows) {
      const x = c[r.segment] ?? { n: 0, v: 0 };
      x.n += 1;
      x.v += Number(r.revenue);
      c[r.segment] = x;
    }
    return c;
  }, [rows]);
  const shown = rows.filter((r) => !filter || r.segment === filter);
  const toggle = (id: number) => setPicked((p) => { const n = new Set(p); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const columns = useMemo<Column<SegRow>[]>(() => [
    {
      key: 'pick', title: '', width: 36, align: 'center', value: () => '',
      render: (r) => <input type="checkbox" aria-label={`Chọn ${r.code}`} checked={picked.has(r.partner_id)} onClick={(e) => e.stopPropagation()} onChange={() => toggle(r.partner_id)} />,
    },
    { key: 'code', title: 'Mã KH', width: 90 },
    { key: 'name', title: 'Khách hàng', width: 220, render: (r) => <span className="link" title="Xem hồ sơ 360°" data-testid={`seg-360-${r.code}`} onClick={(e) => { e.stopPropagation(); drillTo('crm/customer360', { partner_id: r.partner_id }); }}>{r.name}</span> },
    {
      key: 'segment', title: 'Hạng', width: 150, value: (r) => SEG[r.segment].label,
      render: (r) => <span className={'badge ' + SEG[r.segment].cls} title={SEG[r.segment].hint}>{SEG[r.segment].label}</span>,
    },
    { key: 'last_date', title: 'Mua gần nhất', type: 'date', width: 100 },
    { key: 'recency_days', title: 'Cách đây (ngày)', type: 'number', width: 110 },
    { key: 'orders', title: 'Số lần mua', type: 'number', width: 90 },
    { key: 'revenue', title: 'Doanh số kỳ này', type: 'money', width: 130, total: true },
    { key: 'prev_revenue', title: 'Kỳ trước', type: 'money', width: 120, total: true },
    {
      key: 'growth', title: 'Tăng / giảm', width: 90, align: 'right', value: (r) => r.growth ?? 0,
      render: (r) => (r.growth === null ? '' : <span className={r.growth < 0 ? 'text-err' : ''}>{r.growth > 0 ? '+' : ''}{fmtMoney(r.growth, 1)}%</span>),
    },
    { key: 'avg_order', title: 'Bình quân / lần', type: 'money', width: 120 },
    { key: 'receivable', title: 'Đang nợ', type: 'money', width: 120, total: true },
    { key: 'last_contact', title: 'Chăm sóc gần nhất', type: 'date', width: 120 },
    { key: 'open_opportunities', title: 'Cơ hội mở', type: 'number', width: 84 },
    { key: 'phone', title: 'Điện thoại', width: 110 },
    { key: 'group_name', title: 'Nhóm', width: 120 },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [picked]);
  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <label className="tb-field">Kỳ phân tích <select className="inp tb-select" value={months} onChange={(e) => setMonths(Number(e.target.value))}>
          {[3, 6, 12, 24].map((m) => <option key={m} value={m}>{m} tháng</option>)}
        </select></label>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={picked.size === 0 || !can('crm.edit')} onClick={() => setBulk(true)}><CalendarPlus size={14} /> Tạo lịch chăm sóc ({picked.size})</button>
        <button className="btn" disabled={shown.length === 0} onClick={() => setPicked(new Set(shown.map((r) => r.partner_id)))}>Chọn {shown.length} khách đang lọc</button>
      </div>
      <div className="toolbar" style={{ flexWrap: 'wrap', rowGap: 6 }}>
        <button className={'btn btn-sm' + (filter === '' ? ' btn-primary' : '')} onClick={() => setFilter('')}>Tất cả {rows.length}</button>
        {(Object.keys(SEG) as Segment[]).map((k) => (
          <button key={k} className={'btn btn-sm' + (filter === k ? ' btn-primary' : '')} title={SEG[k].hint} onClick={() => setFilter(k)}>
            {SEG[k].label} {counts[k]?.n ?? 0}{counts[k]?.v ? ` · ${fmtMoney(counts[k]!.v)}` : ''}
          </button>
        ))}
      </div>
      <div className="split-fill">
        <DataGrid rows={shown} columns={columns} rowKey={(r) => r.partner_id} totalsOnTop loading={loading} onOpen={(r) => toggle(r.partner_id)}
          rowClass={(r) => (r.segment === 'at_risk' || r.segment === 'lost' ? 'row-overdue' : undefined)}
          storageKey="crm-segments" exportName={`Phan hang khach hang ${date}`} emptyText="Không có khách hàng" />
      </div>
      {bulk && <BulkActivityDialog ids={[...picked]} onClose={() => setBulk(false)} onDone={() => { setBulk(false); setPicked(new Set()); }} />}
    </div>
  );
}

function BulkActivityDialog({ ids, onClose, onDone }: { ids: number[]; onClose: () => void; onDone: () => void }) {
  const [kind, setKind] = useState('call');
  const [subject, setSubject] = useState('Gọi chăm sóc khách hàng');
  const [due, setDue] = useState<string | null>(isoToday());
  const [note, setNote] = useState('');
  const [err, setErr] = useState('');
  async function go() {
    try {
      const r = await post<{ created: number }>('/crm/activities/bulk', {
        partner_ids: ids, kind, subject: subject.trim(), due_at: due ? new Date(`${due}T09:00:00`).toISOString() : null, note: note.trim() || null,
      });
      toast(`Đã tạo ${r.created} lịch chăm sóc (giao cho bạn) — xem ở Lịch chăm sóc khách hàng.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`Tạo lịch chăm sóc cho ${ids.length} khách hàng`} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Mỗi khách một hoạt động, hạn 9 giờ ngày chọn.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={go}>Tạo</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Loại</span>
          <select className="inp" value={kind} onChange={(e) => setKind(e.target.value)}>
            <option value="call">Gọi điện</option><option value="meeting">Gặp mặt</option><option value="email">Gửi email</option><option value="task">Việc cần làm</option>
          </select>
        </label>
        <label className="fld"><span>Hạn</span><DateInput value={due} onChange={setDue} /></label>
        <span />
        <label className="fld span3"><span>Nội dung</span><input className="inp" value={subject} onChange={(e) => setSubject(e.target.value)} /></label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
    </Dialog>
  );
}

// ================================================================ Hiệu quả bán hàng

type OwnerRow = {
  owner_id: number | null; owner_name: string; created: number; won: number; lost: number; won_value: number; open: number; weighted: number;
  avg_days: number | null; activities_done: number; activities_overdue: number;
};
type SourceRow = { source: string; created: number; won: number; lost: number; won_value: number };
type ReasonRow = { reason: string; count: number; value: number };
type Perf = { owners: OwnerRow[]; sources: SourceRow[]; reasons: ReasonRow[] };

const rate = (won: number, lost: number) => (won + lost ? Math.round((won * 1000) / (won + lost)) / 10 : null);

export function SalesPerformanceScreen() {
  const [params, setParams] = useState<Range>(presetRange('quarter'));
  const { data, loading, ranAt, run } = useReport(() => get<Perf>('/crm/performance', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const rateCol = <T extends { won: number; lost: number }>(): Column<T> => ({
    key: 'win_rate', title: 'Tỷ lệ thắng', width: 96, align: 'right', value: (r) => rate(Number(r.won), Number(r.lost)) ?? 0,
    render: (r) => { const v = rate(Number(r.won), Number(r.lost)); return v === null ? '' : `${fmtMoney(v, 1)}%`; },
  });
  const ownerCols = useMemo<Column<OwnerRow>[]>(() => [
    { key: 'owner_name', title: 'Người phụ trách', width: 180 },
    { key: 'created', title: 'Cơ hội mới', type: 'number', width: 90, total: true },
    { key: 'won', title: 'Thắng', type: 'number', width: 70, total: true },
    { key: 'lost', title: 'Không thành', type: 'number', width: 90, total: true },
    rateCol<OwnerRow>(),
    { key: 'won_value', title: 'Giá trị thắng', type: 'money', width: 130, total: true },
    { key: 'avg_days', title: 'Ngày chốt bình quân', type: 'number', decimals: 1, width: 130 },
    { key: 'open', title: 'Đang theo', type: 'number', width: 84, total: true },
    { key: 'weighted', title: 'Giá trị kỳ vọng', type: 'money', width: 130, total: true },
    { key: 'activities_done', title: 'Hoạt động đã làm', type: 'number', width: 120, total: true },
    { key: 'activities_overdue', title: 'Hoạt động quá hạn', type: 'number', width: 120, total: true, cellClass: (r) => (r.activities_overdue > 0 ? 'text-err' : undefined) },
  ], []);
  const sourceCols = useMemo<Column<SourceRow>[]>(() => [
    { key: 'source', title: 'Nguồn khách', width: 180 },
    { key: 'created', title: 'Cơ hội mới', type: 'number', width: 90, total: true },
    { key: 'won', title: 'Thắng', type: 'number', width: 70, total: true },
    { key: 'lost', title: 'Không thành', type: 'number', width: 90, total: true },
    rateCol<SourceRow>(),
    { key: 'won_value', title: 'Giá trị thắng', type: 'money', width: 130, total: true },
  ], []);
  const reasonCols = useMemo<Column<ReasonRow>[]>(() => [
    { key: 'reason', title: 'Lý do không thành công', width: 260 },
    { key: 'count', title: 'Số cơ hội', type: 'number', width: 90, total: true },
    { key: 'value', title: 'Giá trị mất', type: 'money', width: 130, total: true },
  ], []);
  return (
    <ReportFrame screenKey="crm/performance" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}>
      <div className="report-head">
        <h2>HIỆU QUẢ BÁN HÀNG</h2>
        <div className="muted">Cơ hội tạo / đóng từ {fmtDate(params.from)} đến {fmtDate(params.to)} · tỷ lệ thắng = thắng / (thắng + không thành) · "đang theo" tính tại hiện tại</div>
      </div>
      <div style={{ height: 240, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={data?.owners ?? []} columns={ownerCols} rowKey={(r) => String(r.owner_id ?? 0)} totalsOnTop loading={loading}
          storageKey="crm-perf-owners" exportName={`Hieu qua ban hang ${params.from}_${params.to}`} emptyText="Chưa có cơ hội" />
      </div>
      <div className="two-pane" style={{ gridTemplateColumns: 'minmax(0, 1.3fr) minmax(0, 1fr)', minHeight: 240 }}>
        <div style={{ display: 'flex', flexDirection: 'column' }}>
          <div className="panel-title">Theo nguồn khách</div>
          <DataGrid rows={data?.sources ?? []} columns={sourceCols} rowKey={(r) => r.source} totalsOnTop storageKey="crm-perf-sources" exportName="Hieu qua theo nguon" emptyText="Chưa có" />
        </div>
        <div style={{ display: 'flex', flexDirection: 'column' }}>
          <div className="panel-title">Lý do không thành công</div>
          <DataGrid rows={data?.reasons ?? []} columns={reasonCols} rowKey={(r) => r.reason} totalsOnTop storageKey="crm-perf-reasons" exportName="Ly do khong thanh cong" emptyText="Không có cơ hội không thành trong kỳ" />
        </div>
      </div>
    </ReportFrame>
  );
}
