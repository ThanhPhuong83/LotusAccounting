import { useEffect, useState } from 'react';
import { FileWarning, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDateTime, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Phiếu đo kiểm tại trạm (285): văn phòng xem, chỉ đọc

type Row = { id: number; sample_no: string; kind: string; kind_name: string; at: string; sample_date: string; passed: boolean; note: string | null; station_code: string; station_name: string;
  order_code: string; seq: number; operation_name: string; item_code: string; item_name: string; plan_code: string | null; worker_code: string | null; worker_name: string | null;
  counter_qty: number | null; tool: string | null };
type ToolChange = { id: number; at: string; tool: string; reason: string; reason_name: string; note: string | null; station_code: string; station_name: string; order_code: string | null; seq: number | null;
  operation_name: string | null; worker_code: string | null; worker_name: string | null; checked_by: string | null };
type Detail = { sample: Row & { order_id: number; operation_id: number }; kind_name: string;
  results: { seq: number; name: string; kind: 'check' | 'measure'; unit: string | null; min_value: number | null; max_value: number | null; method: string | null; subgroup_size: number;
    measured: number | null; passed: boolean; note: string | null; values: number[] | null }[] };

const q = (v: number | null | undefined) => (v == null ? '' : Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 6 }));

/** Danh sách phiếu đo tại trạm (thẻ của màn Điều hành xưởng). */
export function StationSamplesTab() {
  const [from, setFrom] = useState<string | null>(isoToday());
  const [to, setTo] = useState<string | null>(isoToday());
  const [failed, setFailed] = useState(false);
  const [view, setView] = useState<'samples' | 'tools'>('samples');
  const [rows, setRows] = useState<Row[]>([]);
  const [tools, setTools] = useState<ToolChange[]>([]);
  const [open, setOpen] = useState<number | null>(null);
  const load = () => (view === 'samples'
    ? get<Row[]>('/qc/station-samples', { from: from ?? undefined, to: to ?? undefined, failedOnly: failed || undefined }).then(setRows, (e) => toast(errorText(e), 'error'))
    : get<ToolChange[]>('/qc/station-tool-changes', { from: from ?? undefined, to: to ?? undefined }).then(setTools, (e) => toast(errorText(e), 'error')));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [from, to, failed, view]);
  const cols: Column<Row>[] = [
    { key: 'sample_no', title: 'Số phiếu', width: 110 },
    { key: 'at', title: 'Giờ đo', width: 130, value: (r) => fmtDateTime(r.at) },
    { key: 'kind_name', title: 'Lúc đo', width: 100 },
    { key: 'station_code', title: 'Trạm', width: 80 },
    { key: 'order_code', title: 'Lệnh', width: 110 },
    { key: 'operation_name', title: 'Công đoạn', width: 150, value: (r) => `${r.seq} ${r.operation_name}` },
    { key: 'item_code', title: 'Mặt hàng', width: 160, value: (r) => `${r.item_code} ${r.item_name}` },
    { key: 'plan_code', title: 'Kế hoạch', width: 90 },
    { key: 'counter_qty', title: 'Số đếm', width: 80, align: 'right', value: (r) => q(r.counter_qty) },
    { key: 'tool', title: 'Sau thay dao', width: 170 },
    { key: 'worker_name', title: 'Người đo', width: 140 },
    { key: 'passed', title: 'Kết quả', width: 90, align: 'center', value: (r) => (r.passed ? 'Đạt' : 'Không đạt'),
      render: (r) => (r.passed ? <span className="badge badge-ok">Đạt</span> : <span className="badge badge-err">Không đạt</span>) },
  ];
  const tcols: Column<ToolChange>[] = [
    { key: 'at', title: 'Giờ thay', width: 130, value: (r) => fmtDateTime(r.at) },
    { key: 'station_code', title: 'Trạm', width: 80 },
    { key: 'tool', title: 'Dao, khuôn', width: 140 },
    { key: 'reason_name', title: 'Lý do', width: 90 },
    { key: 'order_code', title: 'Lệnh', width: 110 },
    { key: 'operation_name', title: 'Công đoạn', width: 150, value: (r) => (r.seq == null ? '' : `${r.seq} ${r.operation_name}`) },
    { key: 'worker_name', title: 'Người thay', width: 140 },
    { key: 'note', title: 'Ghi chú', width: 160 },
    { key: 'checked_by', title: 'Đo sau thay', width: 150, value: (r) => r.checked_by ?? '',
      render: (r) => (r.checked_by ? r.checked_by : <span className="badge badge-warn">Chưa đo</span>) },
  ];
  return (
    <>
      <div className="toolbar">
        <span className="muted small">Từ</span><DateInput value={from} onChange={setFrom} /><span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
        <div className="seg">
          <button className={view === 'samples' ? 'on' : ''} onClick={() => setView('samples')} data-testid="ss-view-samples">Phiếu đo</button>
          <button className={view === 'tools' ? 'on' : ''} onClick={() => setView('tools')} data-testid="ss-view-tools">Thay dao</button>
        </div>
        {view === 'samples' && <label className="small" style={{ display: 'inline-flex', gap: 4, alignItems: 'center' }}><input type="checkbox" checked={failed} onChange={(e) => setFailed(e.target.checked)} data-testid="ss-failed" /> Chỉ phiếu không đạt</label>}
        <button className="btn" onClick={() => void load()} title="Tải lại"><RefreshCw size={14} /></button>
        <span className="muted small">Công nhân đo ở trạm theo kế hoạch đo của công đoạn (quy trình công nghệ). Số đo vào Biểu đồ kiểm soát.</span>
      </div>
      {view === 'samples'
        ? <div data-testid="ss-list"><DataGrid columns={cols} rows={rows} rowKey={(r) => r.id} onOpen={(r) => setOpen(r.id)} storageKey="station-samples" /></div>
        : <div data-testid="ss-tools"><DataGrid columns={tcols} rows={tools} rowKey={(r) => r.id} storageKey="station-tool-changes" /></div>}
      {open != null && <StationSampleDialog id={open} onClose={() => setOpen(null)} />}
    </>
  );
}

/** Chi tiết một phiếu đo: từng chỉ tiêu, từng giá trị; lập phiếu không phù hợp điền sẵn lệnh, công đoạn. */
export function StationSampleDialog({ id, onClose }: { id: number; onClose: () => void }) {
  const [d, setD] = useState<Detail | null>(null);
  useEffect(() => { get<Detail>(`/qc/station-samples/${id}`).then(setD, (e) => toast(errorText(e), 'error')); }, [id]);
  const s = d?.sample;
  return (
    <Dialog title={s ? `Phiếu đo tại trạm ${s.sample_no}` : 'Phiếu đo tại trạm'} onClose={onClose} width={820}
      footer={<>{can('qc.edit') && s && !s.passed && <button className="btn" onClick={() => drillTo('inventory/ncr', { prefill: { sampleId: id } })}><FileWarning size={14} /> Lập phiếu không phù hợp</button>}
        <span className="grow" /><button className="btn" onClick={onClose}>Đóng</button></>}>
      {s && <div data-testid="ss-detail">
        <div className="small" style={{ marginBottom: 8 }}>
          {fmtDateTime(s.at)} · {d!.kind_name} · trạm {s.station_code} · lệnh {s.order_code}, công đoạn {s.seq} {s.operation_name} · {s.item_code} {s.item_name}
          {s.worker_name ? ` · người đo ${s.worker_name}` : ''}{s.counter_qty != null ? ` · số đếm ${q(s.counter_qty)}` : ''}{s.tool ? ` · sau thay dao ${s.tool}` : ''}{s.plan_code ? ` · kế hoạch ${s.plan_code}` : ''} · {s.passed ? <span className="badge badge-ok">Đạt</span> : <span className="badge badge-err">Không đạt</span>}
        </div>
        <table className="plain-table">
          <thead><tr><th>#</th><th>Chỉ tiêu</th><th>Yêu cầu</th><th>Giá trị đo</th><th>Kết quả</th></tr></thead>
          <tbody>{d!.results.map((r) => (
            <tr key={r.seq}>
              <td>{r.seq}</td><td>{r.name}{r.method ? <div className="small muted">{r.method}</div> : null}</td>
              <td>{r.kind === 'measure' ? `${q(r.min_value)} – ${q(r.max_value)} ${r.unit ?? ''}` : 'Đạt / không đạt'}</td>
              <td>{r.kind === 'measure' ? (r.values?.length ? `${r.values.map(q).join('; ')} (trung bình ${q(r.measured)})` : q(r.measured)) : ''}</td>
              <td>{r.passed ? <span className="badge badge-ok">Đạt</span> : <span className="badge badge-err">Không đạt</span>}</td>
            </tr>))}</tbody>
        </table>
      </div>}
    </Dialog>
  );
}
