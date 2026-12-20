import { useCallback, useEffect, useMemo, useState } from 'react';
import { Check, FileUp, KeyRound, Pencil, Plus, QrCode, RefreshCw, Search, Trash2, Wrench } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post, put, upload } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import '../../styles/plan.css';
import { StationSamplesTab } from '../inventory/StationSamples';

// ================================================================ Điều hành xưởng (274): phần văn phòng

type Worker = { id: number; code: string; name: string; team: string | null; is_active: boolean; is_leader: boolean; badge_no: string | null; has_pin: boolean; locked: boolean; station_code: string | null };
type Station = { id: number; code: string; name: string; kind: 'station' | 'board'; work_center_id: number | null; work_center_code: string | null; asset_id: number | null; asset_code: string | null; token_hint: string; is_active: boolean; last_seen: string | null };
type Reason = { id: number; code: string; name: string; planned: boolean; maintenance: boolean; is_active: boolean; used: boolean };
type Shift = { code: string; name: string; start: string; end: string; break_minutes: number; work_center_ids: number[]; breaks?: { start: string; end: string }[]; breaksText?: string };
type Center = { id: number; code: string; name: string };
type Andon = { id: number; kind: string; note: string | null; called_at: string; accepted_at: string | null; done_at: string | null; station_code: string; station_name: string; work_center_code: string | null; worker_name: string | null;
  accepted_by_name: string | null; done_by_name: string | null; wait_minutes: number };
type Down = { id: number; started_at: string; ended_at: string | null; minutes: number; station_code: string; work_center_code: string | null; asset_code: string | null; asset_id: number | null; reason_id: number | null; reason_name: string | null;
  planned: boolean | null; maintenance: boolean | null; worker_name: string | null; note: string | null; source: string; maintenance_order_id: number | null; maintenance_order_no: string | null };
type FloorStation = { id: number; code: string; name: string; work_center_code: string | null; asset_code: string | null; last_seen: string | null; workers: { id: number; code: string; name: string }[]; state: 'running' | 'paused' | 'down' | 'idle';
  run_started: string | null; order_code: string | null; seq: number | null; operation_name: string | null; item_code: string | null; item_name: string | null; down_started: string | null; down_reason: string | null; good_today: number; andon_open: number;
  machine_state: string | null; machine_online: boolean | null; machine_qty_today: number | null; shift_code: string | null; shift_target: number | null; shift_good: number | null };
type Floor = { now: string; stations: FloorStation[]; andon: Andon[] };

export const ANDON_KIND: Record<string, string> = { material: 'Vật tư', quality: 'Chất lượng', maintenance: 'Bảo trì', leader: 'Tổ trưởng' };
const STATE: Record<FloorStation['state'], [string, string]> = { running: ['Đang chạy', 'sf-run'], paused: ['Tạm dừng', 'sf-pause'], down: ['Máy dừng', 'sf-down'], idle: ['Chờ việc', 'sf-idle'] };
const TABS = [['floor', 'Tình hình xưởng'], ['andon', 'Gọi hỗ trợ'], ['down', 'Dừng máy'], ['stations', 'Trạm'], ['workers', 'Công nhân'], ['reasons', 'Lý do dừng'], ['shifts', 'Ca làm việc'], ['tools', 'Khuôn, chỉ số máy'], ['trace', 'Truy xuất tại máy'], ['machines', 'Kết nối máy'], ['samples', 'Đo tại trạm']] as const;
type Tab = (typeof TABS)[number][0];
// Thẻ gom theo nhóm (11 thẻ dồn một dòng thì nhãn xuống 2 dòng): việc theo dõi hằng ngày / danh mục khai một lần / kết nối máy (quản trị).
const GROUPS: [string, string, Tab[]][] = [
  ['mon', 'Giám sát', ['floor', 'andon', 'down', 'trace', 'samples']],
  ['cat', 'Danh mục', ['stations', 'workers', 'reasons', 'shifts', 'tools']],
  ['conn', 'Kết nối', ['machines']],
];
const tabTitle = (k: Tab) => TABS.find((t) => t[0] === k)![1];
const mins = (iso: string | null) => (iso ? Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60000)) : 0);

export function useShopfloorOn() {
  const [on, setOn] = useState<boolean | null>(null);
  useEffect(() => { get<{ enabled: boolean }>('/shopfloor/settings').then((r) => setOn(r.enabled), () => setOn(false)); }, []);
  return on;
}

export function ShopfloorScreen() {
  const on = useShopfloorOn();
  const [tab, setTab] = useState<Tab>('floor');
  const group = GROUPS.find((g) => g[2].includes(tab))!;
  if (on === null) return <Empty text="Đang tải…" />;
  if (!on) return <Empty text="Đơn vị chưa bật điều hành xưởng. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg seg-group" role="tablist" aria-label="Nhóm" data-testid="sf-groups">{GROUPS.map(([g, t, tabs]) => (
          <button key={g} role="tab" aria-selected={tabs.includes(tab)} className={tabs.includes(tab) ? 'on' : ''} onClick={() => !tabs.includes(tab) && setTab(tabs[0])} data-testid={`sf-grp-${g}`}>{t}</button>))}</div>
        <div className="seg" role="tablist" aria-label={group[1]} data-testid="sf-tabs">{group[2].map((k) => (
          <button key={k} role="tab" aria-selected={tab === k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)} data-testid={`sf-tab-${k}`}>{tabTitle(k)}</button>))}</div>
        <span className="grow" />
        <a className="btn" href="/#/xuong" target="_blank" rel="noreferrer" title="Màn hình tại trạm: mở trên máy tính bảng ở xưởng rồi gắn mã trạm">Mở màn hình tại trạm</a>
      </div>
      {tab === 'floor' && <FloorTab />}
      {tab === 'andon' && <AndonTab />}
      {tab === 'down' && <DownTab />}
      {tab === 'stations' && <StationsTab />}
      {tab === 'workers' && <WorkersTab />}
      {tab === 'reasons' && <ReasonsTab />}
      {tab === 'shifts' && <ShiftsTab />}
      {tab === 'tools' && <ToolsTab />}
      {tab === 'trace' && <TraceTab />}
      {tab === 'machines' && <MachinesTab />}
      {tab === 'samples' && <StationSamplesTab />}
    </div>
  );
}

function useLoad<T>(path: string, query?: Record<string, string>, every = 0) {
  const [rows, setRows] = useState<T | null>(null);
  const key = JSON.stringify(query ?? {});
  const load = useCallback(() => get<T>(path, query).then(setRows, (e) => toast(errorText(e), 'error')), [path, key]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); if (!every) return; const t = window.setInterval(() => void load(), every); return () => clearInterval(t); }, [load, every]);
  return [rows, load] as const;
}

function FloorTab() {
  const [f, load] = useLoad<Floor>('/shopfloor/floor', undefined, 15000);
  if (!f) return <Empty text="Đang tải…" />;
  return (
    <div className="pad" style={{ overflow: 'auto' }}>
      <div className="row" style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
        <span className="muted small">Tự làm tươi 15 giây. {f.stations.length} trạm · đang chạy {f.stations.filter((s) => s.state === 'running').length} · máy dừng {f.stations.filter((s) => s.state === 'down').length}
          {f.andon.length > 0 && <b className="sf-alert"> · {f.andon.length} lời gọi hỗ trợ đang chờ</b>}</span>
        <span className="grow" style={{ flex: 1 }} /><button className="btn btn-sm" onClick={() => void load()}><RefreshCw size={13} /> Tải lại</button>
      </div>
      {f.stations.length === 0 && <Empty text="Chưa có trạm. Khai ở Danh mục › Trạm." />}
      <div className="sf-tiles" data-testid="sf-floor">{f.stations.map((s) => (
        <div key={s.id} className={'sf-tile ' + STATE[s.state][1]}>
          <div className="sf-tile-head"><b>{s.code}</b> <span className="muted small">{s.work_center_code}{s.asset_code ? ` · ${s.asset_code}` : ''}</span><span className="grow" /><span className="sf-state">{STATE[s.state][0]}</span></div>
          <div className="small">{s.name}</div>
          {s.state === 'down'
            ? <div>{s.down_reason ?? <i>Chưa ghi lý do</i>} · {mins(s.down_started)} phút</div>
            : s.order_code ? <div>{s.order_code} · {s.item_code} · CĐ {s.seq} {s.operation_name}</div> : <div className="muted">Không có việc đang làm</div>}
          {s.shift_code && <div className="small" data-testid={`sf-target-${s.code}`}>Ca {s.shift_code}: đạt <b>{fmtMoney(s.shift_good, 3)}</b>{s.shift_target != null ? <> / chỉ tiêu <b>{fmtMoney(s.shift_target)}</b>{s.shift_target > 0 ? ` (${Math.round((Number(s.shift_good) / s.shift_target) * 100)}%)` : ''}</> : ' (công đoạn chưa có thời gian chuẩn)'}</div>}
          {s.machine_qty_today != null && <div className="small" data-testid={`sf-m-${s.code}`}>Máy {!s.machine_online ? <b className="sf-alert">mất tín hiệu</b> : s.machine_state === 'run' ? 'đang chạy' : <b className="sf-alert">đang dừng</b>} · đếm hôm nay <b>{fmtMoney(s.machine_qty_today, 3)}</b></div>}
          <div className="small">Đạt hôm nay <b>{fmtMoney(s.good_today, 3)}</b>{s.andon_open > 0 && <b className="sf-alert"> · gọi hỗ trợ {s.andon_open}</b>}</div>
          <div className="muted small">{s.workers.length ? s.workers.map((w) => w.name).join(', ') : 'Chưa ai đăng nhập'}{s.last_seen && mins(s.last_seen) > 5 ? ` · mất liên lạc ${mins(s.last_seen)} phút` : ''}</div>
        </div>))}</div>
    </div>
  );
}

function AndonTab() {
  const [open, setOpen] = useState(true);
  const [from, setFrom] = useState<string | null>(isoToday());
  const [to, setTo] = useState<string | null>(isoToday());
  const q: Record<string, string> = open ? { open: 'true' } : { open: 'false', from: from ?? isoToday(), to: to ?? isoToday() };
  const [rows, load] = useLoad<Andon[]>('/shopfloor/andon', q, open ? 15000 : 0);
  const [sel, setSel] = useState<Andon | null>(null);
  const cols = useMemo<Column<Andon>[]>(() => [
    { key: 'called_at', title: 'Lúc gọi', width: 130, value: (r) => fmtDateTime(r.called_at) }, { key: 'station_code', title: 'Trạm', width: 90 }, { key: 'work_center_code', title: 'Trung tâm', width: 90 },
    { key: 'kind', title: 'Loại', width: 90, value: (r) => ANDON_KIND[r.kind] ?? r.kind }, { key: 'worker_name', title: 'Người gọi', width: 140 }, { key: 'note', title: 'Ghi chú', width: 220 },
    { key: 'wait_minutes', title: 'Chờ (phút)', width: 80, type: 'number' },
    { key: 'accepted_at', title: 'Nhận', width: 170, value: (r) => (r.accepted_at ? `${fmtDateTime(r.accepted_at)} ${r.accepted_by_name ?? ''}` : '') },
    { key: 'done_at', title: 'Xong', width: 170, value: (r) => (r.done_at ? `${fmtDateTime(r.done_at)} ${r.done_by_name ?? ''}` : '') },
  ], []);
  async function act(kind: 'accept' | 'done') {
    if (!sel) return;
    try { await post(`/shopfloor/andon/${sel.id}/${kind}`); toast(kind === 'accept' ? 'Đã nhận.' : 'Đã xong.'); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!sel || !!sel.accepted_at || !!sel.done_at} onClick={() => void act('accept')} data-testid="sf-andon-accept"><Check size={14} /> Nhận</button>
        <button className="btn" disabled={!sel || !!sel.done_at} onClick={() => void act('done')} data-testid="sf-andon-done"><Check size={14} /> Đã xử lý xong</button>
        <span className="toolbar-sep" />
        <label className="tb-field"><input type="checkbox" checked={open} onChange={(e) => setOpen(e.target.checked)} /> Chỉ lời gọi chưa xong</label>
        {!open && <><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></>}
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} storageKey="costing/shopfloor/andon" exportName="Goi ho tro" emptyText="Không có lời gọi" />
    </>
  );
}

function DownTab() {
  const [from, setFrom] = useState<string | null>(isoToday());
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, load] = useLoad<Down[]>('/shopfloor/downtimes', { from: from ?? isoToday(), to: to ?? isoToday() });
  const [sel, setSel] = useState<Down | null>(null);
  const [editing, setEditing] = useState<Down | null>(null);
  const cols = useMemo<Column<Down>[]>(() => [
    { key: 'started_at', title: 'Từ', width: 130, value: (r) => fmtDateTime(r.started_at) }, { key: 'ended_at', title: 'Đến', width: 130, value: (r) => (r.ended_at ? fmtDateTime(r.ended_at) : 'đang dừng') },
    { key: 'minutes', title: 'Phút', width: 70, type: 'number', total: true }, { key: 'station_code', title: 'Trạm', width: 90 }, { key: 'work_center_code', title: 'Trung tâm', width: 90 }, { key: 'asset_code', title: 'Máy', width: 90 },
    { key: 'reason_name', title: 'Lý do', width: 180, value: (r) => r.reason_name ?? '(chưa ghi)' }, { key: 'planned', title: 'Có kế hoạch', width: 90, value: (r) => (r.planned ? '✓' : '') },
    { key: 'worker_name', title: 'Người báo', width: 140 }, { key: 'source', title: 'Ghi bởi', width: 80, value: (r) => (r.source === 'machine' ? 'Máy' : 'Trạm') },
    { key: 'maintenance_order_no', title: 'Lệnh bảo trì', width: 110 }, { key: 'note', title: 'Ghi chú', width: 220 },
  ], []);
  async function order() {
    if (!sel?.asset_id) return;
    if (!(await confirmDialog(`Lập lệnh bảo trì thường xuyên cho máy ${sel.asset_code} từ lần dừng ${fmtDateTime(sel.started_at)}${sel.reason_name ? ` (${sel.reason_name})` : ''}? Lệnh mở ra ở Bảo trì thiết bị để ghi chi phí và hoàn thành.`))) return;
    try {
      const o = await post<{ id: number; order_no?: string }>('/maintenance/orders', { asset_id: sel.asset_id, plan_id: null, kind: 'routine', order_date: isoToday(), description: `Sửa máy dừng ${fmtDateTime(sel.started_at)} ở trạm ${sel.station_code}${sel.reason_name ? `: ${sel.reason_name}` : ''}${sel.note ? `. ${sel.note}` : ''}`.slice(0, 500),
        planned_date: null, estimate: null, expense_account: null, job_id: null, performer: null, downtime_start: sel.started_at, downtime_end: sel.ended_at, costs: [] });
      await put(`/shopfloor/downtimes/${sel.id}/maintenance-order`, { maintenance_order_id: o.id });
      toast('Đã lập lệnh bảo trì.'); setSel(null); void load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn" disabled={!sel || !can('voucher.edit')} onClick={() => setEditing(sel)} data-testid="sf-down-edit"><Pencil size={14} /> Sửa lý do</button>
        {moduleOn('assets') && <button className="btn" disabled={!sel?.asset_id || !!sel.maintenance_order_id || !can('maintenance.edit')} onClick={() => void order()} data-testid="sf-down-order" title="Lập lệnh bảo trì cho máy của trạm từ lần dừng này"><Wrench size={14} /> Lập lệnh bảo trì</button>}
        {moduleOn('assets') && <button className="btn" disabled={!sel?.maintenance_order_id} onClick={() => drillTo('assets/maintenance', {})}>Mở Bảo trì thiết bị</button>}
        <span className="toolbar-sep" />
        <label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => can('voucher.edit') && setEditing(r)}
        storageKey="costing/shopfloor/down" exportName="Dung may" emptyText="Không có lần dừng máy" />
      {editing && <DownDialog row={editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function DownDialog({ row, onClose, onDone }: { row: Down; onClose: () => void; onDone: () => void }) {
  const [reasons] = useLoad<Reason[]>('/shopfloor/reasons');
  const [reason, setReason] = useState<number | null>(row.reason_id);
  const [note, setNote] = useState(row.note ?? '');
  const [err, setErr] = useState('');
  const opts = (reasons ?? []).filter((r) => r.is_active || r.id === row.reason_id).map<ComboOption>((r) => ({ value: String(r.id), code: r.code, label: r.name }));
  async function save() {
    if (!note.trim()) return setErr('Ghi lý do sửa vào ghi chú.');
    try { await put(`/shopfloor/downtimes/${row.id}`, { reason_id: reason, note }); toast('Đã sửa.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Dừng máy ${row.station_code} lúc ${fmtDateTime(row.started_at)}`} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="sf-down-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Lý do</span><Combo value={reason ? String(reason) : null} options={opts} onChange={(v) => setReason(v ? Number(v) : null)} /></label>
        <label className="fld span3"><span>Ghi chú (lý do sửa)<i className="req">*</i></span><input className="inp" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} data-testid="sf-down-note" /></label>
      </div>
      <p className="muted small">Mọi lần sửa được ghi nhật ký kèm lý do cũ.</p>
    </Dialog>
  );
}

function TokenDialog({ station, token, onClose }: { station: string; token: string; onClose: () => void }) {
  const link = `${window.location.origin}/#/xuong?t=${encodeURIComponent(token)}`;
  return (
    <Dialog title={`Mã trạm ${station}`} onClose={onClose} width={560} footer={<button className="btn btn-primary" onClick={onClose}>Đã ghi lại</button>}>
      <p>Mã chỉ hiện <b>một lần</b>. Trên máy tính bảng ở xưởng, mở đường dẫn dưới đây (hoặc mở <code>/#/xuong</code> rồi nhập mã). Mất mã thì bấm Cấp lại mã, mã cũ hết hiệu lực.</p>
      <div className="form-grid">
        <label className="fld span3"><span>Mã trạm</span><input className="inp" readOnly value={token} onFocus={(e) => e.target.select()} data-testid="sf-token" /></label>
        <label className="fld span3"><span>Đường dẫn gắn trạm</span><input className="inp" readOnly value={link} onFocus={(e) => e.target.select()} /></label>
      </div>
      <button className="btn btn-sm" onClick={() => void navigator.clipboard?.writeText(link).then(() => toast('Đã chép.'))}>Chép đường dẫn</button>
    </Dialog>
  );
}

function StationsTab() {
  const [rows, load] = useLoad<Station[]>('/shopfloor/stations');
  const [sel, setSel] = useState<Station | null>(null);
  const [editing, setEditing] = useState<Station | 'new' | null>(null);
  const [token, setToken] = useState<{ station: string; token: string } | null>(null);
  const admin = can('sys.admin');
  const cols = useMemo<Column<Station>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Tên trạm', width: 200 }, { key: 'kind', title: 'Loại', width: 130, value: (r) => (r.kind === 'board' ? 'Màn hình tổng xưởng' : 'Trạm tại máy') },
    { key: 'work_center_code', title: 'Trung tâm', width: 100 }, { key: 'asset_code', title: 'Máy', width: 100 }, { key: 'token_hint', title: 'Mã bắt đầu bằng', width: 120 },
    { key: 'last_seen', title: 'Liên lạc lần cuối', width: 140, value: (r) => (r.last_seen ? fmtDateTime(r.last_seen) : '') }, { key: 'is_active', title: 'Đang dùng', width: 80, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá trạm ${sel.code}?`, { danger: true }))) return;
    try { await del(`/shopfloor/stations/${sel.id}`); toast('Đã xoá.'); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function reissue() {
    if (!sel || !(await confirmDialog(`Cấp mã mới cho trạm ${sel.code}? Máy tính bảng đang gắn mã cũ phải gắn lại.`))) return;
    try { const r = await post<{ token: string }>(`/shopfloor/stations/${sel.id}/token`); setToken({ station: sel.code, token: r.token }); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!admin} onClick={() => setEditing('new')} data-testid="sf-st-new"><Plus size={14} /> Thêm trạm</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => void reissue()} data-testid="sf-st-token"><KeyRound size={14} /> Cấp lại mã</button>
      </div>
      <div className="muted small pad">Mỗi máy tính bảng ở xưởng là một trạm gắn với một trung tâm công việc (và máy nếu có). Màn hình tổng xưởng treo TV, chỉ xem. Chỉ quản trị khai trạm và cấp mã.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => admin && setEditing(r)}
        storageKey="costing/shopfloor/stations" exportName="Tram" emptyText="Chưa có trạm" />
      {editing && <StationDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)}
        onDone={(t, code) => { setEditing(null); setSel(null); void load(); if (t) setToken({ station: code, token: t }); }} />}
      {token && <TokenDialog station={token.station} token={token.token} onClose={() => setToken(null)} />}
    </>
  );
}

function StationDialog({ row, onClose, onDone }: { row: Station | null; onClose: () => void; onDone: (token: string | null, code: string) => void }) {
  const [centers, setCenters] = useState<Center[]>([]);
  const [assets, setAssets] = useState<{ id: number; code: string; name: string }[]>([]);
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', kind: row?.kind ?? 'station', work_center_id: row?.work_center_id ?? null as number | null, asset_id: row?.asset_id ?? null as number | null, is_active: row?.is_active ?? true });
  const [err, setErr] = useState('');
  useEffect(() => { get<Center[]>('/work-centers').then(setCenters, () => undefined); }, []);
  useEffect(() => {
    if (!f.work_center_id) { setAssets([]); return; }
    get<{ assets: { id: number; code: string; name: string }[] }>(`/work-centers/${f.work_center_id}`).then((r) => setAssets(r.assets), () => setAssets([]));
  }, [f.work_center_id]);
  async function save() {
    try {
      const r = row ? await put<{ token: string | null }>(`/shopfloor/stations/${row.id}`, f) : await post<{ token: string | null }>('/shopfloor/stations', f);
      toast('Đã lưu trạm.'); onDone(r?.token ?? null, f.code);
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Trạm ${row.code}` : 'Thêm trạm'} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow" data-testid="sf-st-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="sf-st-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="sf-st-code" /></label>
        <label className="fld span2"><span>Tên trạm<i className="req">*</i></span><input className="inp" value={f.name} maxLength={150} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="sf-st-name" /></label>
        <label className="fld"><span>Loại</span><select className="inp" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value as Station['kind'] })} data-testid="sf-st-kind">
          <option value="station">Trạm tại máy</option><option value="board">Màn hình tổng xưởng</option></select></label>
        {f.kind === 'station' && <>
          <label className="fld"><span>Trung tâm công việc<i className="req">*</i></span><Combo value={f.work_center_id ? String(f.work_center_id) : null} options={centers.map((c) => ({ value: String(c.id), code: c.code, label: c.name }))}
            onChange={(v) => setF({ ...f, work_center_id: v ? Number(v) : null, asset_id: null })} id="sf-st-wc" /></label>
          <label className="fld"><span>Máy</span><Combo value={f.asset_id ? String(f.asset_id) : null} allowClear options={assets.map((a) => ({ value: String(a.id), code: a.code, label: a.name }))} onChange={(v) => setF({ ...f, asset_id: v ? Number(v) : null })} /></label>
        </>}
        <label className="fld-check span3"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
      {!row && <p className="muted small">Lưu xong hệ thống cấp mã trạm, chỉ hiện một lần.</p>}
    </Dialog>
  );
}

function WorkersTab() {
  const [rows, load] = useLoad<Worker[]>('/shopfloor/workers');
  const [st, loadSt] = useLoad<{ station_login: 'pin' | 'badge' }>('/shopfloor/settings');
  async function mode(m: string) {
    try { await put('/shopfloor/login-mode', { mode: m }); toast(m === 'badge' ? 'Trạm đăng nhập bằng quét thẻ.' : 'Trạm đăng nhập bằng mã nhân viên và PIN.'); void loadSt(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const [sel, setSel] = useState<Worker | null>(null);
  const [editing, setEditing] = useState<Worker | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const cols = useMemo<Column<Worker>[]>(() => [
    { key: 'code', title: 'Mã nhân viên', width: 110 }, { key: 'name', title: 'Họ tên', width: 200 }, { key: 'team', title: 'Tổ', width: 120 },
    { key: 'is_leader', title: 'Tổ trưởng', width: 80, value: (r) => (r.is_leader ? '✓' : '') },
    { key: 'badge_no', title: 'Mã thẻ', width: 110 }, { key: 'has_pin', title: 'Đã có PIN', width: 80, value: (r) => (r.has_pin ? '✓' : '') }, { key: 'locked', title: 'Đang khoá', width: 80, value: (r) => (r.locked ? 'khoá' : '') },
    { key: 'station_code', title: 'Đang ở trạm', width: 100 }, { key: 'is_active', title: 'Đang làm', width: 80, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
  async function importFile(f: File) {
    try {
      const r = await upload<{ applied: boolean; created: number; updated: number; errors: number; rows: { row: number; key: string; action: string; message: string | null }[] }>('/shopfloor/workers/import', f);
      if (r.applied) toast(`Đã nhập: thêm ${r.created}, cập nhật ${r.updated}.`);
      else toast(`Có ${r.errors} dòng lỗi, chưa nhập gì: ` + r.rows.filter((x) => x.action === 'error').slice(0, 3).map((x) => `dòng ${x.row}: ${x.message}`).join('; '), 'error');
      void load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá công nhân ${sel.code}?`, { danger: true }))) return;
    try { await del(`/shopfloor/workers/${sel.id}`); toast('Đã xoá.'); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="sf-wk-new"><Plus size={14} /> Thêm công nhân</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa, đặt lại PIN</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <span className="toolbar-sep" />
        <label className={'btn' + (canEdit ? '' : ' disabled')} data-testid="sf-wk-import"><FileUp size={14} /> Nhập Excel
          <input type="file" accept=".xlsx" hidden disabled={!canEdit} onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void importFile(f); }} /></label>
        <span className="grow" />
        <label className="tb-field">Đăng nhập ở trạm <select className="inp tb-select" value={st?.station_login ?? 'pin'} disabled={!can('sys.admin')} onChange={(e) => void mode(e.target.value)} data-testid="sf-login-mode">
          <option value="pin">Mã nhân viên + PIN</option><option value="badge">Quét thẻ</option></select></label>
      </div>
      <div className="muted small pad">Tệp Excel có cột Mã nhân viên, Họ tên, Tổ, PIN, Mã thẻ, Tổ trưởng (x = tổ trưởng; PIN, mã thẻ, tổ trưởng tuỳ chọn; xoá tệp sau khi nhập). Tổ trưởng duyệt sản lượng của người cùng tổ ngay tại trạm bằng mã và PIN (cả khi trạm đăng nhập bằng thẻ). Quét thẻ: công nhân chỉ đưa thẻ vào máy đọc (hoặc quét mã trên thẻ bằng camera), không nhập PIN — thẻ phải do từng người giữ. Kéo từ phần mềm nhân sự ở Sản lượng công nhân, thẻ Kết nối HRM. Công nhân đăng nhập ở trạm bằng mã nhân viên và PIN 4–6 số. Sai PIN 5 lần thì khoá 5 phút; đặt lại PIN để mở khoá. Báo cho công nhân biết hệ thống ghi giờ bắt đầu, kết thúc và sản lượng của họ.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="costing/shopfloor/workers" exportName="Cong nhan" emptyText="Chưa có công nhân" />
      {editing && <WorkerDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function WorkerDialog({ row, onClose, onDone }: { row: Worker | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', team: row?.team ?? '', pin: '', is_active: row?.is_active ?? true, badge_no: row?.badge_no ?? '', is_leader: row?.is_leader ?? false });
  const [err, setErr] = useState('');
  async function save() {
    const body = { ...f, team: f.team || null, pin: f.pin || null, badge_no: f.badge_no.trim() || null };
    try { if (row) await put(`/shopfloor/workers/${row.id}`, body); else await post('/shopfloor/workers', body); toast('Đã lưu công nhân.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Công nhân ${row.code}` : 'Thêm công nhân'} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow" data-testid="sf-wk-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="sf-wk-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã nhân viên<i className="req">*</i></span><input className="inp" value={f.code} maxLength={50} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="sf-wk-code" /></label>
        <label className="fld span2"><span>Họ tên<i className="req">*</i></span><input className="inp" value={f.name} maxLength={150} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="sf-wk-name" /></label>
        <label className="fld"><span>Tổ</span><input className="inp" value={f.team} maxLength={100} onChange={(e) => setF({ ...f, team: e.target.value })} /></label>
        <label className="fld"><span>{row?.has_pin ? 'PIN mới (để trống giữ PIN cũ)' : 'PIN 4–6 số'}</span><input className="inp" type="password" inputMode="numeric" autoComplete="new-password" value={f.pin} maxLength={6}
          onChange={(e) => setF({ ...f, pin: e.target.value.replace(/\D/g, '') })} data-testid="sf-wk-pin" /></label>
        <label className="fld"><span>Mã thẻ</span><input className="inp" value={f.badge_no} maxLength={64} onChange={(e) => setF({ ...f, badge_no: e.target.value })} data-testid="sf-wk-badge" /></label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang làm</label>
        <label className="fld-check" title="Duyệt sản lượng của người cùng tổ tại trạm bằng mã và PIN"><input type="checkbox" checked={f.is_leader} onChange={(e) => setF({ ...f, is_leader: e.target.checked })} data-testid="sf-wk-leader" /> Tổ trưởng</label>
      </div>
      <p className="muted small">Mã nhân viên nên trùng mã ở phần mềm nhân sự để sau này chuyển sản lượng, giờ công tính lương sản phẩm.</p>
    </Dialog>
  );
}

function ReasonsTab() {
  const [rows, load] = useLoad<Reason[]>('/shopfloor/reasons');
  const [sel, setSel] = useState<Reason | null>(null);
  const [editing, setEditing] = useState<Reason | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const cols = useMemo<Column<Reason>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Lý do', width: 240 }, { key: 'planned', title: 'Dừng có kế hoạch', width: 120, value: (r) => (r.planned ? '✓' : '') },
    { key: 'maintenance', title: 'Gọi bảo trì', width: 90, value: (r) => (r.maintenance ? '✓' : '') }, { key: 'used', title: 'Đã dùng', width: 70, value: (r) => (r.used ? '✓' : '') }, { key: 'is_active', title: 'Đang dùng', width: 80, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá lý do ${sel.code}?`, { danger: true }))) return;
    try { await del(`/shopfloor/reasons/${sel.id}`); toast('Đã xoá.'); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="sf-rs-new"><Plus size={14} /> Thêm lý do</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditing(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
      </div>
      <div className="muted small pad">Dừng có kế hoạch (họp đầu ca, bảo trì định kỳ, không có đơn) không tính vào thời gian có kế hoạch của OEE. Lý do có “Gọi bảo trì” thì trạm tự gọi bảo trì khi chọn.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="costing/shopfloor/reasons" exportName="Ly do dung may" emptyText="Chưa có lý do dừng" />
      {editing && <ReasonDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function ReasonDialog({ row, onClose, onDone }: { row: Reason | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', planned: row?.planned ?? false, maintenance: row?.maintenance ?? false, is_active: row?.is_active ?? true });
  const [err, setErr] = useState('');
  async function save() {
    try { if (row) await put(`/shopfloor/reasons/${row.id}`, f); else await post('/shopfloor/reasons', f); toast('Đã lưu.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Lý do ${row.code}` : 'Thêm lý do dừng'} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="sf-rs-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="sf-rs-code" /></label>
        <label className="fld span2"><span>Lý do<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="sf-rs-name" /></label>
        <label className="fld-check span3"><input type="checkbox" checked={f.planned} onChange={(e) => setF({ ...f, planned: e.target.checked })} /> Dừng có kế hoạch (không tính vào thời gian có kế hoạch)</label>
        <label className="fld-check span3"><input type="checkbox" checked={f.maintenance} onChange={(e) => setF({ ...f, maintenance: e.target.checked })} /> Gọi bảo trì khi chọn lý do này</label>
        <label className="fld-check span3"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
    </Dialog>
  );
}

function ShiftsTab() {
  const [saved, load] = useLoad<Shift[]>('/shopfloor/shifts');
  const [rows, setRows] = useState<Shift[]>([]);
  const [centers, setCenters] = useState<Center[]>([]);
  const [err, setErr] = useState('');
  useEffect(() => { if (saved) setRows(saved.map((r) => ({ ...r, breaksText: (r.breaks ?? []).map((b) => `${b.start}-${b.end}`).join(', ') }))); }, [saved]);
  useEffect(() => { get<Center[]>('/work-centers').then(setCenters, () => undefined); }, []);
  const canEdit = can('cat.edit');
  const set = (i: number, p: Partial<Shift>) => setRows(rows.map((r, j) => (j === i ? { ...r, ...p } : r)));
  async function save() {
    const shifts = rows.map(({ breaksText, ...r }) => ({ ...r, breaks: (breaksText ?? '').split(',').map((x) => x.trim()).filter(Boolean).map((x) => { const [start, end] = x.split('-').map((y) => y.trim()); return { start, end }; }) }));
    try { await put('/shopfloor/shifts', { shifts }); toast('Đã lưu ca làm việc.'); setErr(''); void load(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <div className="pad" style={{ overflow: 'auto' }}>
      <div className="toolbar">
        <button className="btn" disabled={!canEdit} onClick={() => setRows([...rows, { code: `C${rows.length + 1}`, name: '', start: '06:00', end: '14:00', break_minutes: 30, work_center_ids: centers.map((c) => c.id) }])} data-testid="sf-sh-add"><Plus size={14} /> Thêm ca</button>
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => void save()} data-testid="sf-sh-save">Lưu</button>
        {err && <span className="form-error" data-testid="sf-sh-err">{err}</span>}
      </div>
      <p className="muted small">Ca là thời gian có kế hoạch để tính OEE: giờ ca trừ nghỉ giữa ca, trừ dừng có kế hoạch, chỉ tính ngày làm việc theo lịch của trung tâm. Ca qua nửa đêm (22:00–06:00) tính cho ngày bắt đầu. Khai giờ nghỉ cụ thể thì trừ đúng khoảng đó; chỉ khai số phút thì chia đều theo độ dài ca. Trung tâm không gắn ca nào thì OEE chỉ nêu hiệu suất và chất lượng.</p>
      <table className="lines-table" data-testid="sf-shifts">
        <thead><tr><th>Mã</th><th>Tên ca</th><th>Bắt đầu</th><th>Kết thúc</th><th>Nghỉ (phút)</th><th title="Giờ nghỉ cụ thể, ví dụ 10:00-10:15, 12:00-12:30; khai thì số phút nghỉ tính theo tổng các khoảng">Giờ nghỉ</th><th>Trung tâm áp dụng</th><th /></tr></thead>
        <tbody>{rows.map((r, i) => (
          <tr key={i}>
            <td><input className="inp" style={{ width: 70 }} value={r.code} onChange={(e) => set(i, { code: e.target.value })} /></td>
            <td><input className="inp" style={{ width: 140 }} value={r.name} onChange={(e) => set(i, { name: e.target.value })} /></td>
            <td><input className="inp" type="time" value={r.start} onChange={(e) => set(i, { start: e.target.value })} /></td>
            <td><input className="inp" type="time" value={r.end} onChange={(e) => set(i, { end: e.target.value })} /></td>
            <td><input className="inp" style={{ width: 70 }} type="number" min={0} disabled={!!r.breaksText?.trim()} value={r.break_minutes} onChange={(e) => set(i, { break_minutes: Number(e.target.value) || 0 })} /></td>
            <td><input className="inp" style={{ width: 190 }} placeholder="10:00-10:15, 12:00-12:30" value={r.breaksText ?? ''} onChange={(e) => set(i, { breaksText: e.target.value })} data-testid={`sf-sh-breaks-${i}`} /></td>
            <td>{centers.map((c) => <label key={c.id} className="chk" style={{ marginRight: 8 }}><input type="checkbox" checked={r.work_center_ids.includes(c.id)}
              onChange={() => set(i, { work_center_ids: r.work_center_ids.includes(c.id) ? r.work_center_ids.filter((x) => x !== c.id) : [...r.work_center_ids, c.id] })} /> {c.code}</label>)}</td>
            <td><button className="btn btn-sm" disabled={!canEdit} onClick={() => setRows(rows.filter((_, j) => j !== i))}><Trash2 size={13} /></button></td>
          </tr>))}</tbody>
      </table>
      {rows.length === 0 && <Empty text="Chưa khai ca." />}
    </div>
  );
}

// ---------------- Khuôn, chỉ số máy (275)
type Mold = { id: number; code: string; name: string; kind: string; mold_cavities: number; mold_life: number | null; mold_warn_pct: number; disposed: boolean; shots: number; shots_since_maintenance: number;
  last_maintenance: string | null; station_code: string | null; operations: string; life_pct: number | null };
type Meter = { asset_id: number; asset_code: string; asset_name: string; unit: string; source: string; base_date: string; base_value: number; current_value: number | null; current_date: string | null; plans: number };
const SOURCE: Record<string, string> = { run_hours: 'Giờ chạy', output: 'Số sản phẩm làm', shots: 'Số lần dập của khuôn' };

function ToolsTab() {
  const [molds, loadMolds] = useLoad<Mold[]>('/shopfloor/tools');
  const [meters, loadMeters] = useLoad<Meter[]>('/shopfloor/meters');
  const [sel, setSel] = useState<Mold | null>(null);
  const [editMold, setEditMold] = useState<Mold | 'new' | null>(null);
  const [editMeter, setEditMeter] = useState<Meter | 'new' | null>(null);
  const [selMeter, setSelMeter] = useState<Meter | null>(null);
  const canEdit = can('cat.edit');
  const canMeter = can('maintenance.edit');
  const cols = useMemo<Column<Mold>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Khuôn, dụng cụ', width: 180 }, { key: 'kind', title: 'Loại', width: 90, value: (r) => (r.kind === 'tool' ? 'Công cụ' : 'Tài sản') },
    { key: 'mold_cavities', title: 'Sản phẩm / lần dập', width: 110, type: 'number', decimals: 2 }, { key: 'mold_life', title: 'Tuổi thọ (lần)', width: 100, type: 'number' },
    { key: 'shots', title: 'Đã dập', width: 90, type: 'number' }, { key: 'life_pct', title: '% tuổi thọ', width: 80, type: 'number', decimals: 1, cellClass: (r) => (r.life_pct != null && r.life_pct >= r.mold_warn_pct ? 'sf-err' : undefined) },
    { key: 'shots_since_maintenance', title: 'Từ lần bảo trì', width: 100, type: 'number' }, { key: 'last_maintenance', title: 'Bảo trì gần nhất', width: 110, type: 'date' },
    { key: 'station_code', title: 'Đang lắp ở', width: 90 }, { key: 'operations', title: 'Dùng cho công đoạn', width: 220 },
  ], []);
  const mcols = useMemo<Column<Meter>[]>(() => [
    { key: 'asset_code', title: 'Mã', width: 90 }, { key: 'asset_name', title: 'Máy, khuôn', width: 180 }, { key: 'unit', title: 'Đơn vị đo', width: 100 },
    { key: 'source', title: 'Lấy từ', width: 140, value: (r) => SOURCE[r.source] ?? r.source }, { key: 'base_date', title: 'Ngày mốc', width: 90, type: 'date' }, { key: 'base_value', title: 'Chỉ số mốc', width: 90, type: 'number', decimals: 2 },
    { key: 'current_value', title: 'Chỉ số hiện tại', width: 100, type: 'number', decimals: 2 }, { key: 'current_date', title: 'Đến ngày', width: 90, type: 'date' }, { key: 'plans', title: 'Kế hoạch bảo trì', width: 100, type: 'number' },
  ], []);
  async function removeMold() {
    if (!sel || !(await confirmDialog(`Bỏ khai khuôn ${sel.code}? Tài sản vẫn còn, chỉ không còn là khuôn.`))) return;
    try { await del(`/shopfloor/tools/${sel.id}`); toast('Đã bỏ.'); setSel(null); void loadMolds(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function removeMeter() {
    if (!selMeter || !(await confirmDialog(`Thôi tự lấy chỉ số ${selMeter.unit} của ${selMeter.asset_code}? Các số đã ghi giữ lại thành số ghi tay.`))) return;
    try { await del(`/shopfloor/meters/${selMeter.asset_id}/${encodeURIComponent(selMeter.unit)}`); toast('Đã bỏ tự động.'); setSelMeter(null); void loadMeters(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8, minHeight: 0, flex: 1, overflow: 'auto' }}>
      <div className="toolbar">
        <b>Khuôn, dụng cụ</b>
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditMold('new')} data-testid="sf-mold-new"><Plus size={14} /> Khai khuôn</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && setEditMold(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => void removeMold()}><Trash2 size={14} /> Bỏ khai</button>
        <button className="btn" disabled={!molds?.length} onClick={() => openPdf(`/shopfloor/tools/labels.pdf${sel ? `?ids=${sel.id}` : ''}`, 'NhanKhuon.pdf').catch((e) => toast(errorText(e), 'error'))} data-testid="sf-mold-labels" title="In nhãn mã QR dán lên khuôn (khuôn đang chọn, hoặc tất cả)"><QrCode size={14} /> In nhãn</button>
      </div>
      <div className="muted small pad">Khuôn là tài sản hoặc công cụ dụng cụ đã có ở phân hệ Tài sản. Số lần dập = số làm / số sản phẩm mỗi lần dập, đếm theo báo cáo ở trạm có lắp khuôn. Gắn khuôn vào công đoạn ở quy trình công nghệ (Công đoạn & năng lực).</div>
      <div style={{ height: 260 }}><DataGrid rows={molds ?? []} columns={cols} rowKey={(r) => r.id} loading={!molds} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditMold(r)}
        storageKey="costing/shopfloor/molds" exportName="Khuon" emptyText="Chưa khai khuôn" /></div>
      <div className="toolbar">
        <b>Chỉ số máy tự lấy từ xưởng</b>
        <button className="btn btn-primary" disabled={!canMeter} onClick={() => setEditMeter('new')} data-testid="sf-meter-new"><Plus size={14} /> Thêm</button>
        <button className="btn" disabled={!canMeter || !selMeter} onClick={() => selMeter && setEditMeter(selMeter)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canMeter || !selMeter} onClick={() => void removeMeter()}><Trash2 size={14} /> Thôi tự động</button>
      </div>
      <div className="muted small pad">Chỉ số = chỉ số mốc + cộng dồn giờ máy, số làm hoặc số lần dập của các báo cáo công đoạn sau ngày mốc. Kế hoạch bảo trì theo chỉ số (Bảo trì thiết bị) cùng đơn vị đo tự nhắc khi đến hạn; không ghi tay chỉ số này nữa.</div>
      <div style={{ height: 220 }}><DataGrid rows={meters ?? []} columns={mcols} rowKey={(r) => `${r.asset_id}|${r.unit}`} loading={!meters} selectedKey={selMeter ? `${selMeter.asset_id}|${selMeter.unit}` : null}
        onSelect={(r) => setSelMeter(r ?? null)} onOpen={(r) => canMeter && setEditMeter(r)} storageKey="costing/shopfloor/meters" exportName="Chi so may" emptyText="Chưa có chỉ số tự động" /></div>
      {editMold && <MoldDialog row={editMold === 'new' ? null : editMold} onClose={() => setEditMold(null)} onDone={() => { setEditMold(null); setSel(null); void loadMolds(); }} />}
      {editMeter && <MeterDialog row={editMeter === 'new' ? null : editMeter} molds={molds ?? []} onClose={() => setEditMeter(null)} onDone={() => { setEditMeter(null); setSelMeter(null); void loadMeters(); }} />}
    </div>
  );
}

function MoldDialog({ row, onClose, onDone }: { row: Mold | null; onClose: () => void; onDone: () => void }) {
  const [cands] = useLoad<{ id: number; code: string; name: string; kind: string }[]>('/shopfloor/tools/candidates');
  const [f, setF] = useState({ id: row?.id ?? null as number | null, cavities: String(row?.mold_cavities ?? 1), life: row?.mold_life != null ? String(row.mold_life) : '', warn: String(row?.mold_warn_pct ?? 90) });
  const [err, setErr] = useState('');
  async function save() {
    if (!f.id) return setErr('Chọn tài sản, công cụ.');
    try { await put(`/shopfloor/tools/${f.id}`, { cavities: Number(f.cavities.replace(',', '.')), life: f.life ? Number(f.life) : null, warn_pct: Number(f.warn) }); toast('Đã lưu khuôn.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Khuôn ${row.code}` : 'Khai khuôn'} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow" data-testid="sf-mold-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="sf-mold-save">Lưu</button></>}>
      <div className="form-grid">
        {!row && <label className="fld span3"><span>Tài sản, công cụ<i className="req">*</i></span><Combo value={f.id ? String(f.id) : null} options={(cands ?? []).map((c) => ({ value: String(c.id), code: c.code, label: c.name, sub: c.kind === 'tool' ? 'Công cụ' : 'Tài sản' }))}
          onChange={(v) => setF({ ...f, id: v ? Number(v) : null })} id="sf-mold-asset" /></label>}
        <label className="fld"><span>Sản phẩm mỗi lần dập<i className="req">*</i></span><input className="inp" inputMode="decimal" value={f.cavities} onChange={(e) => setF({ ...f, cavities: e.target.value })} data-testid="sf-mold-cav" /></label>
        <label className="fld"><span>Tuổi thọ (số lần dập)</span><input className="inp" inputMode="numeric" value={f.life} onChange={(e) => setF({ ...f, life: e.target.value.replace(/\D/g, '') })} /></label>
        <label className="fld"><span>Nhắc khi đạt (% tuổi thọ)</span><input className="inp" inputMode="numeric" value={f.warn} onChange={(e) => setF({ ...f, warn: e.target.value.replace(/\D/g, '') })} /></label>
      </div>
      <p className="muted small">Khuôn 4 lòng khuôn ra 4 sản phẩm mỗi lần dập: làm 1.000 sản phẩm là 250 lần dập. In mã khuôn (KH:mã tài sản) dán lên khuôn để công nhân quét khi lắp.</p>
    </Dialog>
  );
}

function MeterDialog({ row, molds, onClose, onDone }: { row: Meter | null; molds: Mold[]; onClose: () => void; onDone: () => void }) {
  const [assets] = useLoad<{ id: number; code: string; name: string }[]>('/shopfloor/tools/candidates');
  const [f, setF] = useState({ asset_id: row?.asset_id ?? null as number | null, unit: row?.unit ?? 'giờ máy', source: row?.source ?? 'run_hours', base_date: row?.base_date?.slice(0, 10) ?? isoToday() as string | null, base_value: String(row?.base_value ?? 0) });
  const [err, setErr] = useState('');
  const opts = [...molds.map((m) => ({ value: String(m.id), code: m.code, label: m.name, sub: 'Khuôn' })), ...(assets ?? []).map((a) => ({ value: String(a.id), code: a.code, label: a.name }))];
  async function save() {
    try { await put('/shopfloor/meters', { asset_id: f.asset_id ?? 0, unit: f.unit, source: f.source, base_date: f.base_date, base_value: Number(f.base_value.replace(',', '.')) }); toast('Đã lưu chỉ số tự động.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Chỉ số ${row.unit} của ${row.asset_code}` : 'Chỉ số máy tự lấy từ xưởng'} onClose={onClose} width={600}
      footer={<>{err ? <div className="form-error grow" data-testid="sf-meter-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="sf-meter-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Máy, khuôn<i className="req">*</i></span><Combo value={f.asset_id ? String(f.asset_id) : null} options={opts} disabled={!!row} onChange={(v) => setF({ ...f, asset_id: v ? Number(v) : null })} /></label>
        <label className="fld"><span>Đơn vị đo<i className="req">*</i></span><input className="inp" value={f.unit} maxLength={30} disabled={!!row} onChange={(e) => setF({ ...f, unit: e.target.value })} data-testid="sf-meter-unit" /></label>
        <label className="fld span2"><span>Lấy từ</span><select className="inp" value={f.source} onChange={(e) => setF({ ...f, source: e.target.value })}>{Object.entries(SOURCE).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <label className="fld"><span>Ngày mốc</span><DateInput value={f.base_date} onChange={(v) => setF({ ...f, base_date: v })} /></label>
        <label className="fld"><span>Chỉ số tại ngày mốc</span><input className="inp" inputMode="decimal" value={f.base_value} onChange={(e) => setF({ ...f, base_value: e.target.value })} /></label>
      </div>
      <p className="muted small">Đơn vị đo phải trùng đơn vị ở kế hoạch bảo trì theo chỉ số. Ngày mốc từ ngày ghi tay cuối cùng trở đi; báo cáo công đoạn sau ngày mốc được cộng dồn.</p>
    </Dialog>
  );
}

// ---------------- Truy xuất tại máy (275)
type TraceRun = { report_id: number; order_code: string; item_code: string; seq: number; operation_name: string; report_date: string; good_qty: number; scrap_qty: number; rework_qty: number; station_code: string | null;
  asset_code: string | null; started_at: string | null; ended_at: string | null; workers: string | null; tools: string | null; materials: string | null; finished_lot: string | null };

function TraceTab() {
  const [lot, setLot] = useState('');
  const [kind, setKind] = useState<'finished' | 'material'>('finished');
  const [r, setR] = useState<{ roots: Record<string, unknown>[]; runs: TraceRun[] } | null>(null);
  async function go() {
    try { setR(await get('/shopfloor/trace', { lot, kind })); } catch (e) { setR(null); toast(errorText(e), 'error'); }
  }
  return (
    <div className="pad" style={{ overflow: 'auto' }}>
      <div className="toolbar" style={{ padding: 0 }}>
        <select className="inp tb-select" value={kind} onChange={(e) => setKind(e.target.value as typeof kind)} data-testid="sf-trace-kind"><option value="finished">Lô thành phẩm</option><option value="material">Lô vật tư</option></select>
        <input className="inp" placeholder="Số lô" value={lot} onChange={(e) => setLot(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && lot && void go()} data-testid="sf-trace-lot" />
        <button className="btn btn-primary" disabled={!lot.trim()} onClick={() => void go()} data-testid="sf-trace-go"><Search size={14} /> Truy xuất</button>
      </div>
      <p className="muted small">Lô thành phẩm: mọi lượt làm của dòng lệnh đã làm ra lô (trạm, máy, khuôn, người làm, lô vật tư nạp vào máy). Lô vật tư: nạp vào lượt nào, ra lô thành phẩm nào. Chỉ có số liệu khi công nhân quét lô ở trạm; truy xuất theo phiếu xuất kho xem ở Truy xuất lô của phân hệ Kho.</p>
      {r && (
        <table className="mini-table" data-testid="sf-trace">
          <thead><tr><th>Lệnh</th><th>CĐ</th><th>Ngày</th><th>Trạm, máy</th><th>Từ – đến</th><th>Người làm</th><th>Khuôn</th><th>Lô vật tư nạp</th><th className="num">Đạt</th><th className="num">Hỏng</th><th>Lô thành phẩm</th></tr></thead>
          <tbody>{r.runs.map((x) => (
            <tr key={x.report_id}><td>{x.order_code} {x.item_code}</td><td>{x.seq} {x.operation_name}</td><td>{fmtDate(x.report_date)}</td><td>{[x.station_code, x.asset_code].filter(Boolean).join(' · ')}</td>
              <td>{x.started_at ? `${fmtDateTime(x.started_at)} – ${x.ended_at ? fmtDateTime(x.ended_at) : ''}` : '(báo ở văn phòng)'}</td><td>{x.workers}</td><td>{x.tools}</td><td>{x.materials}</td>
              <td className="num">{fmtMoney(x.good_qty, 3)}</td><td className="num">{fmtMoney(Number(x.scrap_qty) + Number(x.rework_qty), 3)}</td><td>{x.finished_lot}</td></tr>))}</tbody>
        </table>)}
    </div>
  );
}

// ---------------- Kết nối máy (277)
type Cert = { thumbprint: string; subject: string | null; not_after: string | null };
type Gw = { id: number; code: string; name: string; token_hint: string; is_active: boolean; last_seen: string | null; last_ip: string | null; version: string | null; buffered: number | null;
  dropped: number | null; quarantined: number | null; own_cert: Cert | null; rejected_certs: Cert[] | null; trusted_certs: string[]; user_cert?: Cert | null };
type MLink = { station_id: number; station_code: string; station_name: string; gateway_id: number; gateway_code: string; protocol: 'modbus' | 'mqtt' | 'opcua'; config: Record<string, unknown>; units_per_count: number;
  auto_downtime: boolean; min_stop_seconds: number; offline_seconds: number; offline: boolean; is_active: boolean; last_data_at: string | null; last_state: string | null; last_state_at: string | null; last_error: string | null; qty_today: number; run_seconds_today: number };

function MachinesTab() {
  const [d, load] = useLoad<{ gateways: Gw[]; links: MLink[]; settings: { retention_days: number | null; pruned_at: string | null } | null }>('/shopfloor/machines', undefined, 15000);
  const [keep, setKeep] = useState<string | null>(null);
  const [selGw, setSelGw] = useState<Gw | null>(null);
  const [selLink, setSelLink] = useState<MLink | null>(null);
  const [editGw, setEditGw] = useState<Gw | 'new' | null>(null);
  const [editLink, setEditLink] = useState<MLink | 'new' | null>(null);
  const [token, setToken] = useState<{ code: string; token: string } | null>(null);
  const [hours, setHours] = useState<{ hour: number; qty: number; run_seconds: number; minutes: number }[] | null>(null);
  const admin = can('sys.admin');
  useEffect(() => { if (selLink) get<typeof hours>(`/shopfloor/machines/${selLink.station_id}/hours`).then(setHours, () => setHours(null)); else setHours(null); }, [selLink]);
  const gcols = useMemo<Column<Gw>[]>(() => [
    { key: 'code', title: 'Mã', width: 80 }, { key: 'name', title: 'Bộ thu số liệu', width: 200 }, { key: 'token_hint', title: 'Mã bắt đầu bằng', width: 110 },
    { key: 'last_seen', title: 'Liên lạc lần cuối', width: 140, value: (r) => (r.last_seen ? fmtDateTime(r.last_seen) : 'chưa'), cellClass: (r) => (!r.last_seen || mins(r.last_seen) > 3 ? 'sf-err' : undefined) },
    { key: 'last_ip', title: 'Địa chỉ', width: 110 }, { key: 'version', title: 'Phiên bản', width: 80 }, { key: 'buffered', title: 'Đang chờ gửi', width: 90, type: 'number' },
    { key: 'dropped', title: 'Bị bỏ (đầy)', width: 80, type: 'number', cellClass: (r) => (r.dropped ? 'sf-err' : undefined) }, { key: 'quarantined', title: 'Cách ly', width: 70, type: 'number', cellClass: (r) => (r.quarantined ? 'sf-err' : undefined) },
    { key: 'rejected', title: 'Chứng thư chờ tin cậy', width: 130, value: (r) => (r.rejected_certs?.length ?? 0) || '', cellClass: (r) => (r.rejected_certs?.length ? 'sf-err' : undefined) },
    { key: 'is_active', title: 'Đang dùng', width: 80, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
  const lcols = useMemo<Column<MLink>[]>(() => [
    { key: 'station_code', title: 'Trạm', width: 80 }, { key: 'gateway_code', title: 'Bộ thu', width: 70 }, { key: 'protocol', title: 'Giao thức', width: 90, value: (r) => (r.protocol === 'modbus' ? 'Modbus TCP' : r.protocol === 'opcua' ? 'OPC UA' : 'MQTT') },
    { key: 'host', title: 'Địa chỉ máy', width: 140, value: (r) => `${String(r.config.host)}:${String(r.config.port)}` },
    { key: 'state', title: 'Trạng thái', width: 110, value: (r) => (r.offline ? 'Mất tín hiệu' : r.last_state === 'run' ? 'Đang chạy' : 'Đang dừng'), cellClass: (r) => (r.offline || r.last_state !== 'run' ? 'sf-err' : undefined) },
    { key: 'last_data_at', title: 'Số liệu lần cuối', width: 130, value: (r) => (r.last_data_at ? fmtDateTime(r.last_data_at) : '') },
    { key: 'qty_today', title: 'Đếm hôm nay', width: 100, type: 'number', decimals: 3 }, { key: 'run', title: 'Chạy hôm nay', width: 100, value: (r) => `${Math.round(r.run_seconds_today / 60)} phút` },
    { key: 'units_per_count', title: 'Sp / lần đếm', width: 90, type: 'number', decimals: 4 }, { key: 'auto', title: 'Tự ghi dừng', width: 110, value: (r) => (r.auto_downtime ? `dừng > ${r.min_stop_seconds} giây` : 'không') },
    { key: 'last_error', title: 'Lỗi bộ thu báo', width: 260 },
  ], []);
  async function reissue() {
    if (!selGw || !(await confirmDialog(`Cấp mã mới cho bộ thu ${selGw.code}? Bộ thu đang chạy phải đổi mã mới.`))) return;
    try { const r = await post<{ token: string }>(`/shopfloor/machines/gateways/${selGw.id}/token`); setToken({ code: selGw.code, token: r.token }); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function trust(c: Cert) {
    if (!selGw || !(await confirmDialog(<>Tin cậy chứng thư máy chủ OPC UA <b>{c.subject}</b>?<br />Dấu vân tay: <code>{c.thumbprint}</code><br />Đối chiếu với dấu vân tay người quản trị máy cung cấp trước khi đồng ý.</>))) return;
    try { await post(`/shopfloor/machines/gateways/${selGw.id}/trust`, { thumbprint: c.thumbprint }); toast('Đã tin cậy. Bộ thu áp dụng ở lần lấy cấu hình sau (tối đa 5 phút).'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function saveKeep() {
    try { await put('/shopfloor/machines/settings', { retention_days: keep ? Number(keep) : null }); toast('Đã lưu.'); setKeep(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function removeGw() {
    if (!selGw || !(await confirmDialog(`Xoá bộ thu ${selGw.code}?`, { danger: true }))) return;
    try { await del(`/shopfloor/machines/gateways/${selGw.id}`); toast('Đã xoá.'); setSelGw(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function removeLink() {
    if (!selLink || !(await confirmDialog(`Bỏ kết nối máy của trạm ${selLink.station_code}? Số liệu đã nhận giữ lại.`, { danger: true }))) return;
    try { await del(`/shopfloor/machines/links/${selLink.station_id}`); toast('Đã bỏ.'); setSelLink(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8, minHeight: 0, flex: 1, overflow: 'auto' }}>
      <div className="toolbar">
        <b>Bộ thu số liệu</b>
        <button className="btn btn-primary" disabled={!admin} onClick={() => setEditGw('new')} data-testid="sf-gw-new"><Plus size={14} /> Thêm bộ thu</button>
        <button className="btn" disabled={!admin || !selGw} onClick={() => selGw && setEditGw(selGw)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!admin || !selGw} onClick={() => void reissue()}><KeyRound size={14} /> Cấp lại mã</button>
        <button className="btn" disabled={!admin || !selGw} onClick={() => void removeGw()}><Trash2 size={14} /> Xoá</button>
      </div>
      <div className="muted small pad">Bộ thu là chương trình chạy trên một máy tính nhỏ đặt ở xưởng, nối mạng với máy, PLC hoặc máy chủ MQTT, đọc bộ đếm và tín hiệu chạy rồi gửi về ERP theo phút. Mất mạng thì bộ thu giữ số, có mạng gửi bù. Bộ phận tin học cài theo tài liệu đi kèm chương trình.</div>
      {selGw && (() => { const g = d?.gateways.find((x) => x.id === selGw.id) ?? selGw; return (
        <div className="pad small" data-testid="sf-gw-certs">
          <div>Chứng thư của bộ thu: {g.own_cert ? <><b>{g.own_cert.subject}</b> · dấu vân tay <code>{g.own_cert.thumbprint}</code> (đưa người quản trị máy OPC UA để máy tin cậy)</> : 'chưa có (bộ thu chưa kết nối OPC UA)'}</div>
          {g.user_cert && <div data-testid="sf-gw-usercert">Chứng thư người dùng OPC UA (bộ thu tự tạo): <b>{g.user_cert.subject}</b> · dấu vân tay <code>{g.user_cert.thumbprint}</code>{g.user_cert.not_after ? ` · hạn ${fmtDate(g.user_cert.not_after)}` : ''} (tệp pki/user/certs/user.der trên máy bộ thu: đưa người quản trị máy chủ OPC UA gán quyền)</div>}
          {(g.rejected_certs ?? []).map((c) => <div key={c.thumbprint}>Chứng thư máy chủ chờ tin cậy: <b>{c.subject}</b> · <code>{c.thumbprint}</code> {admin && <button className="btn btn-sm" onClick={() => void trust(c)} data-testid="sf-gw-trust">Tin cậy</button>}</div>)}
          {(g.quarantined ?? 0) > 0 && <div className="sf-alert">{g.quarantined} dòng bị ERP từ chối nằm trong tệp quarantine.jsonl của bộ thu: báo bộ phận tin học xem.</div>}
          {(g.dropped ?? 0) > 0 && <div className="sf-alert">{g.dropped} dòng bị bỏ vì hàng đợi của bộ thu đầy (mất mạng quá lâu).</div>}
        </div>); })()}
      <div style={{ height: 180 }}><DataGrid rows={d?.gateways ?? []} columns={gcols} rowKey={(r) => r.id} loading={!d} selectedKey={selGw?.id ?? null} onSelect={(r) => setSelGw(r ?? null)} onOpen={(r) => admin && setEditGw(r)}
        storageKey="costing/shopfloor/gateways" exportName="Bo thu so lieu" emptyText="Chưa có bộ thu" /></div>
      <div className="toolbar">
        <b>Máy của trạm</b>
        <button className="btn btn-primary" disabled={!admin || !d?.gateways.length} onClick={() => setEditLink('new')} data-testid="sf-ml-new"><Plus size={14} /> Gắn máy</button>
        <button className="btn" disabled={!admin || !selLink} onClick={() => selLink && setEditLink(selLink)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!admin || !selLink} onClick={() => void removeLink()}><Trash2 size={14} /> Bỏ kết nối</button>
        <span className="grow" />
        <label className="tb-field">Giữ số liệu máy <input className="inp" style={{ width: 70 }} inputMode="numeric" placeholder="giữ hết" disabled={!admin} value={keep ?? String(d?.settings?.retention_days ?? '')} onChange={(e) => setKeep(e.target.value.replace(/\D/g, ''))} data-testid="sf-ml-keep" /> ngày</label>
        {keep != null && <button className="btn btn-sm" onClick={() => void saveKeep()}>Lưu</button>}
        <button className="btn btn-sm" onClick={() => void load()}><RefreshCw size={13} /> Tải lại</button>
      </div>
      <div style={{ height: 200 }}><DataGrid rows={d?.links ?? []} columns={lcols} rowKey={(r) => r.station_id} loading={!d} selectedKey={selLink?.station_id ?? null} onSelect={(r) => setSelLink(r ?? null)} onOpen={(r) => admin && setEditLink(r)}
        storageKey="costing/shopfloor/machine-links" exportName="Ket noi may" emptyText="Chưa gắn máy nào" /></div>
      {selLink && hours && <div className="pad"><div className="card-title">Số đếm theo giờ hôm nay — trạm {selLink.station_code}</div>
        <table className="mini-table" data-testid="sf-ml-hours" style={{ maxWidth: 520 }}><thead><tr><th>Giờ</th><th className="num">Số đếm (sản phẩm)</th><th className="num">Phút chạy</th><th className="num">Phút có số liệu</th></tr></thead>
          <tbody>{hours.map((h) => <tr key={h.hour}><td>{h.hour}:00</td><td className="num">{fmtMoney(h.qty, 3)}</td><td className="num">{Math.round(h.run_seconds / 60)}</td><td className="num">{h.minutes}</td></tr>)}</tbody></table>
        {hours.length === 0 && <div className="muted small">Hôm nay chưa có số liệu.</div>}</div>}
      {editGw && <GwDialog row={editGw === 'new' ? null : editGw} onClose={() => setEditGw(null)} onDone={(t, code) => { setEditGw(null); void load(); if (t) setToken({ code, token: t }); }} />}
      {editLink && d && <LinkDialog row={editLink === 'new' ? null : editLink} gateways={d.gateways} taken={d.links.map((l) => l.station_id)} onClose={() => setEditLink(null)} onDone={() => { setEditLink(null); setSelLink(null); void load(); }} />}
      {token && <Dialog title={`Mã bộ thu ${token.code}`} onClose={() => setToken(null)} width={600} footer={<button className="btn btn-primary" onClick={() => setToken(null)}>Đã ghi lại</button>}>
        <p>Mã chỉ hiện <b>một lần</b>. Đặt vào biến môi trường <code>Gateway__Token</code> trên máy chạy bộ thu (không ghi vào tệp cấu hình), cùng <code>Gateway__ErpUrl</code> = <code>{window.location.origin}</code>.</p>
        <input className="inp" readOnly value={token.token} onFocus={(e) => e.target.select()} data-testid="sf-gw-token" style={{ width: '100%' }} />
      </Dialog>}
    </div>
  );
}

function GwDialog({ row, onClose, onDone }: { row: Gw | null; onClose: () => void; onDone: (token: string | null, code: string) => void }) {
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', is_active: row?.is_active ?? true });
  const [err, setErr] = useState('');
  async function save() {
    try { const r = row ? await put<null>(`/shopfloor/machines/gateways/${row.id}`, f) : await post<{ token: string }>('/shopfloor/machines/gateways', f); toast('Đã lưu bộ thu.'); onDone(r && 'token' in r ? r.token : null, f.code); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Bộ thu ${row.code}` : 'Thêm bộ thu số liệu'} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow" data-testid="sf-gw-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="sf-gw-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="sf-gw-code" /></label>
        <label className="fld span2"><span>Tên<i className="req">*</i></span><input className="inp" value={f.name} maxLength={150} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="sf-gw-name" /></label>
        <label className="fld-check span3"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
    </Dialog>
  );
}

function LinkDialog({ row, gateways, taken, onClose, onDone }: { row: MLink | null; gateways: Gw[]; taken: number[]; onClose: () => void; onDone: () => void }) {
  const [stations] = useLoad<Station[]>('/shopfloor/stations');
  const c = (row?.config ?? {}) as Record<string, any>; // eslint-disable-line @typescript-eslint/no-explicit-any
  const [f, setF] = useState({
    station_id: row?.station_id ?? null as number | null, gateway_id: row?.gateway_id ?? gateways[0]?.id ?? null, protocol: row?.protocol ?? 'modbus' as MLink['protocol'],
    host: String(c.host ?? ''), port: String(c.port ?? ''), idle: String(c.idle_seconds ?? 60), units: String(row?.units_per_count ?? 1), auto: row?.auto_downtime ?? true, min_stop: String(row?.min_stop_seconds ?? 120), active: row?.is_active ?? true,
    unit_id: String(c.unit_id ?? 1), poll: String(c.poll_ms ?? 1000), c_area: c.counter?.area ?? 'holding', c_addr: String(c.counter?.address ?? 0), c_words: String(c.counter?.words ?? 1), c_order: c.counter?.word_order ?? 'big',
    c_reset: c.counter?.reset ?? c.counter_reset ?? (row?.protocol && row.protocol !== 'modbus' ? 'positive' : 'rollover'), c_max: String(c.counter?.max ?? c.counter_max ?? ''), offline: String(row?.offline_seconds ?? 180),
    has_run: row ? !!c.run : true, r_area: c.run?.area ?? 'coil', r_addr: String(c.run?.address ?? 0), r_bit: String(c.run?.bit ?? 0), r_value: String(c.run?.run_value ?? 1),
    counter_topic: c.counter_topic ?? '', counter_mode: c.counter_mode ?? 'total', counter_field: c.counter_field ?? '', run_topic: c.run_topic ?? '', run_field: c.run_field ?? '',
    run_values: (c.run_values as string[] | undefined)?.join(', ') ?? (row?.protocol === 'opcua' ? 'true, 1' : 'RUN, 1, on'), username: c.username ?? '', password_env: c.password_env ?? '', tls: !!c.tls,
    endpoint_url: c.endpoint_url ?? '', security_mode: c.security_mode ?? 'SignAndEncrypt', security_policy: c.security_policy ?? 'Basic256Sha256',
    user_auth: (c.user_auth ?? (c.username ? 'username' : 'anonymous')) as string, user_cert_source: (c.user_cert_source ?? 'auto') as string, user_cert_file: c.user_cert_file ?? '', user_cert_password_env: c.user_cert_password_env ?? '',
    counter_node: c.counter_node ?? '', run_node: c.run_node ?? '', sampling: String(c.sampling_ms ?? -1), publishing: String(c.publishing_ms ?? 1000),
  });
  const [err, setErr] = useState('');
  const n = (s: string) => (s.trim() === '' ? null : Number(s));
  const fld = (label: string, k: keyof typeof f, extra?: { w?: string; ph?: string; testid?: string }) => (
    <label className={'fld' + (extra?.w ? ' ' + extra.w : '')}><span>{label}</span><input className="inp" value={String(f[k])} placeholder={extra?.ph} onChange={(e) => setF({ ...f, [k]: e.target.value })} data-testid={extra?.testid} /></label>);
  async function save() {
    const config = f.protocol === 'opcua'
      ? { endpoint_url: f.endpoint_url, security_mode: f.security_mode, security_policy: f.security_mode === 'None' ? 'None' : f.security_policy, counter_reset: f.c_reset, counter_max: n(f.c_max),
        user_auth: f.user_auth, username: f.user_auth === 'username' ? f.username || null : null, password_env: f.user_auth === 'username' ? f.password_env || null : null,
        user_cert_source: f.user_auth === 'certificate' ? f.user_cert_source : null, user_cert_file: f.user_auth === 'certificate' && f.user_cert_source === 'file' ? f.user_cert_file || null : null,
        user_cert_password_env: f.user_auth === 'certificate' && f.user_cert_source === 'file' ? f.user_cert_password_env || null : null,
        counter_node: f.counter_node, counter_mode: f.counter_mode, run_node: f.run_node || null,
        run_values: f.run_values.split(',').map((x) => x.trim()).filter(Boolean), sampling_ms: n(f.sampling), publishing_ms: n(f.publishing), idle_seconds: n(f.idle) }
      : f.protocol === 'modbus'
      ? { host: f.host, port: n(f.port), unit_id: n(f.unit_id), poll_ms: n(f.poll), idle_seconds: n(f.idle), counter: { area: f.c_area, address: n(f.c_addr), words: n(f.c_words), word_order: f.c_order, reset: f.c_reset, max: n(f.c_max) },
        run: f.has_run ? { area: f.r_area, address: n(f.r_addr), bit: n(f.r_bit), run_value: n(f.r_value) } : null }
      : { host: f.host, port: n(f.port), tls: f.tls, username: f.username || null, password_env: f.password_env || null, counter_topic: f.counter_topic, counter_mode: f.counter_mode, counter_field: f.counter_field || null,
        counter_reset: f.c_reset, counter_max: n(f.c_max),
        run_topic: f.run_topic || null, run_field: f.run_field || null, run_values: f.run_values.split(',').map((x) => x.trim()).filter(Boolean), idle_seconds: n(f.idle) };
    try {
      await put('/shopfloor/machines/links', { station_id: f.station_id ?? 0, gateway_id: f.gateway_id ?? 0, protocol: f.protocol, config, units_per_count: Number(f.units.replace(',', '.')), auto_downtime: f.auto, min_stop_seconds: n(f.min_stop) ?? 0, offline_seconds: n(f.offline) ?? 180, is_active: f.active });
      toast('Đã lưu kết nối máy. Bộ thu lấy cấu hình mới trong vài phút.'); onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  const stationOpts = (stations ?? []).filter((s) => s.kind === 'station' && (s.id === row?.station_id || !taken.includes(s.id))).map((s) => ({ value: String(s.id), code: s.code, label: s.name, sub: s.work_center_code ?? '' }));
  return (
    <Dialog title={row ? `Máy của trạm ${row.station_code}` : 'Gắn máy vào trạm'} onClose={onClose} width={820}
      footer={<>{err ? <div className="form-error grow" data-testid="sf-ml-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="sf-ml-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Trạm<i className="req">*</i></span><Combo value={f.station_id ? String(f.station_id) : null} options={stationOpts} disabled={!!row} onChange={(v) => setF({ ...f, station_id: v ? Number(v) : null })} id="sf-ml-station" /></label>
        <label className="fld"><span>Bộ thu<i className="req">*</i></span><select className="inp" value={f.gateway_id ?? ''} onChange={(e) => setF({ ...f, gateway_id: Number(e.target.value) })}>{gateways.map((g) => <option key={g.id} value={g.id}>{g.code} {g.name}</option>)}</select></label>
        <label className="fld"><span>Giao thức</span><select className="inp" value={f.protocol} onChange={(e) => setF({ ...f, protocol: e.target.value as MLink['protocol'] })} data-testid="sf-ml-protocol"><option value="modbus">Modbus TCP (PLC, bộ đếm)</option><option value="opcua">OPC UA</option><option value="mqtt">MQTT</option></select></label>
        {f.protocol === 'opcua' ? fld('Địa chỉ điểm cuối*', 'endpoint_url', { w: 'span3', ph: 'opc.tcp://192.168.1.10:4840', testid: 'sf-ml-endpoint' }) : <>
          {fld(f.protocol === 'modbus' ? 'Địa chỉ IP của máy, PLC*' : 'Máy chủ MQTT*', 'host', { w: 'span2', testid: 'sf-ml-host' })}
          {fld('Cổng', 'port', { ph: f.protocol === 'modbus' ? '502' : '1883' })}</>}
      </div>
      {f.protocol === 'opcua' ? (
        <div className="form-grid">
          <label className="fld"><span>Chế độ bảo mật</span><select className="inp" value={f.security_mode} onChange={(e) => setF({ ...f, security_mode: e.target.value, security_policy: e.target.value === 'None' ? 'None' : f.security_policy === 'None' ? 'Basic256Sha256' : f.security_policy })} data-testid="sf-ml-secmode">
            <option value="None">None (không ký, không mã hoá)</option><option value="Sign">Sign</option><option value="SignAndEncrypt">SignAndEncrypt</option></select></label>
          <label className="fld"><span>Chính sách bảo mật</span><select className="inp" value={f.security_policy} disabled={f.security_mode === 'None'} onChange={(e) => setF({ ...f, security_policy: e.target.value })}>
            {f.security_mode === 'None' ? <option value="None">None</option> : ['Basic256Sha256', 'Aes128_Sha256_RsaOaep', 'Aes256_Sha256_RsaPss'].map((x) => <option key={x}>{x}</option>)}</select></label>
          {fld('Mã điểm bộ đếm (NodeId)*', 'counter_node', { w: 'span2', ph: 'ns=2;s=Machine1.Counter', testid: 'sf-ml-cnode' })}
          <label className="fld"><span>Bộ đếm là</span><select className="inp" value={f.counter_mode} onChange={(e) => setF({ ...f, counter_mode: e.target.value })}><option value="total">Số cộng dồn</option><option value="delta">Số tăng thêm</option></select></label>
          {fld('Mã điểm trạng thái chạy', 'run_node', { w: 'span2', ph: 'ns=2;s=Machine1.Running' })}{fld('Giá trị nghĩa là đang chạy', 'run_values')}
          {fld('Chu kỳ lấy mẫu (ms, -1 = bằng chu kỳ gửi)', 'sampling')}{fld('Chu kỳ gửi của máy chủ (ms)', 'publishing')}
          <label className="fld"><span>Đăng nhập máy chủ</span><select className="inp" value={f.user_auth} onChange={(e) => setF({ ...f, user_auth: e.target.value })} data-testid="sf-ml-auth">
            <option value="anonymous">Ẩn danh</option><option value="username">Tên, mật khẩu</option><option value="certificate">Chứng thư người dùng (X.509)</option></select></label>
          {f.user_auth === 'username' && <>{fld('Tên đăng nhập', 'username')}{fld('Biến môi trường chứa mật khẩu', 'password_env', { ph: 'OPCUA_PASS' })}</>}
          {f.user_auth === 'certificate' && <>
            <label className="fld"><span>Chứng thư lấy từ</span><select className="inp" value={f.user_cert_source} onChange={(e) => setF({ ...f, user_cert_source: e.target.value })} data-testid="sf-ml-certsrc">
              <option value="auto">Bộ thu tự tạo</option><option value="file">Tệp PFX trên máy bộ thu</option></select></label>
            {f.user_cert_source === 'file' && <>{fld('Đường dẫn tệp .pfx / .p12 trên máy bộ thu*', 'user_cert_file', { w: 'span2', ph: 'C:\\Gateway\\opcua-user.pfx', testid: 'sf-ml-certfile' })}
              {fld('Biến môi trường chứa mật khẩu tệp', 'user_cert_password_env', { ph: 'OPCUA_CERT_PASS' })}</>}
          </>}
        </div>) : f.protocol === 'modbus' ? (<>
        <div className="form-grid">
          {fld('Unit ID', 'unit_id')}{fld('Đọc mỗi (ms)', 'poll')}
          <label className="fld"><span>Bộ đếm ở thanh ghi</span><select className="inp" value={f.c_area} onChange={(e) => setF({ ...f, c_area: e.target.value })}><option value="holding">Holding (mã hàm 03)</option><option value="input">Input (mã hàm 04)</option></select></label>
          {fld('Địa chỉ bộ đếm', 'c_addr', { testid: 'sf-ml-caddr' })}
          <label className="fld"><span>Độ dài bộ đếm</span><select className="inp" value={f.c_words} onChange={(e) => setF({ ...f, c_words: e.target.value })}><option value="1">16 bit (1 thanh ghi)</option><option value="2">32 bit (2 thanh ghi)</option></select></label>
          {f.c_words === '2' && <label className="fld"><span>Thứ tự thanh ghi</span><select className="inp" value={f.c_order} onChange={(e) => setF({ ...f, c_order: e.target.value })}><option value="big">Cao trước (big)</option><option value="little">Thấp trước (little)</option></select></label>}
        </div>
        <label className="fld-check"><input type="checkbox" checked={f.has_run} onChange={(e) => setF({ ...f, has_run: e.target.checked })} /> Máy có tín hiệu chạy / dừng (không có thì coi là chạy khi bộ đếm còn tăng)</label>
        {f.has_run && <div className="form-grid">
          <label className="fld"><span>Tín hiệu chạy ở</span><select className="inp" value={f.r_area} onChange={(e) => setF({ ...f, r_area: e.target.value })}><option value="coil">Coil (01)</option><option value="discrete">Discrete input (02)</option><option value="holding">Bit của holding (03)</option><option value="input">Bit của input (04)</option></select></label>
          {fld('Địa chỉ', 'r_addr')}{(f.r_area === 'holding' || f.r_area === 'input') && fld('Bit (0–15)', 'r_bit')}
          <label className="fld"><span>Khi máy chạy, giá trị là</span><select className="inp" value={f.r_value} onChange={(e) => setF({ ...f, r_value: e.target.value })}><option value="1">1</option><option value="0">0</option></select></label>
        </div>}
      </>) : (
        <div className="form-grid">
          {fld('Chủ đề (topic) bộ đếm*', 'counter_topic', { w: 'span2', testid: 'sf-ml-ctopic' })}
          <label className="fld"><span>Bộ đếm gửi</span><select className="inp" value={f.counter_mode} onChange={(e) => setF({ ...f, counter_mode: e.target.value })}><option value="total">Số cộng dồn</option><option value="delta">Số tăng thêm</option></select></label>
          {fld('Trường JSON chứa số (trống = cả nội dung)', 'counter_field')}
          {fld('Chủ đề trạng thái chạy', 'run_topic')}{fld('Trường JSON trạng thái', 'run_field')}
          {fld('Giá trị nghĩa là đang chạy', 'run_values', { w: 'span2' })}
          {fld('Tên đăng nhập MQTT', 'username')}{fld('Biến môi trường chứa mật khẩu', 'password_env', { ph: 'MQTT_PASS' })}
          <label className="fld-check"><input type="checkbox" checked={f.tls} onChange={(e) => setF({ ...f, tls: e.target.checked })} /> Dùng TLS</label>
        </div>)}
      <div className="form-grid">
        {f.counter_mode !== 'delta' || f.protocol === 'modbus' ? <label className="fld"><span>Bộ đếm tụt xuống</span><select className="inp" value={f.c_reset} onChange={(e) => setF({ ...f, c_reset: e.target.value })} data-testid="sf-ml-reset">
          <option value="rollover">Quay vòng qua giá trị lớn nhất</option><option value="positive">Chỉ cộng phần tăng (bỏ qua lần tụt)</option></select></label> : null}
        {f.c_reset === 'rollover' && (f.counter_mode !== 'delta' || f.protocol === 'modbus') && fld('Giá trị lớn nhất của bộ đếm', 'c_max', { ph: f.protocol === 'modbus' ? (f.c_words === '2' ? '4294967295' : '65535') : 'bắt buộc' })}
        {fld('Sản phẩm mỗi lần đếm', 'units', { testid: 'sf-ml-units' })}{fld('Không đếm thêm bao lâu thì coi là dừng (giây)', 'idle')}
        <label className="fld-check"><input type="checkbox" checked={f.auto} onChange={(e) => setF({ ...f, auto: e.target.checked })} /> Tự ghi dừng máy</label>
        {f.auto && fld('khi dừng quá (giây)', 'min_stop')}
        {fld('Không có số liệu quá (giây) thì báo mất tín hiệu', 'offline')}
        <label className="fld-check"><input type="checkbox" checked={f.active} onChange={(e) => setF({ ...f, active: e.target.checked })} /> Đang dùng</label>
      </div>
      <p className="muted small">Địa chỉ thanh ghi, mã điểm OPC UA, chủ đề MQTT lấy từ tài liệu của máy hoặc người lập trình PLC. OPC UA có bảo mật: chứng thư máy chủ chưa tin cậy nằm trong thư mục pki/rejected của bộ thu, người quản trị chuyển sang pki/trusted; chứng thư của bộ thu ở pki/own cần được máy chủ tin cậy. Bộ đếm reset về 0 khi đổi ca hoặc mất kết nối thì chọn Chỉ cộng phần tăng; không cho người vận hành reset bộ đếm khi dùng Quay vòng. Mất tín hiệu là trạng thái riêng, không tính là dừng máy. Mật khẩu không lưu ở ERP: đặt vào biến môi trường trên máy chạy bộ thu. Dừng ngắn hơn ngưỡng là dừng vặt, tính vào hiệu suất, không thành lần dừng máy.</p>
    </Dialog>
  );
}
