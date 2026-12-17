import { useCallback, useEffect, useMemo, useState } from 'react';
import { Check, KeyRound, Pencil, Plus, RefreshCw, Trash2, Wrench } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import '../../styles/plan.css';

// ================================================================ Điều hành xưởng (274): phần văn phòng

type Worker = { id: number; code: string; name: string; team: string | null; is_active: boolean; has_pin: boolean; locked: boolean; station_code: string | null };
type Station = { id: number; code: string; name: string; kind: 'station' | 'board'; work_center_id: number | null; work_center_code: string | null; asset_id: number | null; asset_code: string | null; token_hint: string; is_active: boolean; last_seen: string | null };
type Reason = { id: number; code: string; name: string; planned: boolean; maintenance: boolean; is_active: boolean; used: boolean };
type Shift = { code: string; name: string; start: string; end: string; break_minutes: number; work_center_ids: number[] };
type Center = { id: number; code: string; name: string };
type Andon = { id: number; kind: string; note: string | null; called_at: string; accepted_at: string | null; done_at: string | null; station_code: string; station_name: string; work_center_code: string | null; worker_name: string | null;
  accepted_by_name: string | null; done_by_name: string | null; wait_minutes: number };
type Down = { id: number; started_at: string; ended_at: string | null; minutes: number; station_code: string; work_center_code: string | null; asset_code: string | null; asset_id: number | null; reason_id: number | null; reason_name: string | null;
  planned: boolean | null; maintenance: boolean | null; worker_name: string | null; note: string | null };
type FloorStation = { id: number; code: string; name: string; work_center_code: string | null; asset_code: string | null; last_seen: string | null; workers: { id: number; code: string; name: string }[]; state: 'running' | 'paused' | 'down' | 'idle';
  run_started: string | null; order_code: string | null; seq: number | null; operation_name: string | null; item_code: string | null; item_name: string | null; down_started: string | null; down_reason: string | null; good_today: number; andon_open: number };
type Floor = { now: string; stations: FloorStation[]; andon: Andon[] };

export const ANDON_KIND: Record<string, string> = { material: 'Vật tư', quality: 'Chất lượng', maintenance: 'Bảo trì', leader: 'Tổ trưởng' };
const STATE: Record<FloorStation['state'], [string, string]> = { running: ['Đang chạy', 'sf-run'], paused: ['Tạm dừng', 'sf-pause'], down: ['Máy dừng', 'sf-down'], idle: ['Chờ việc', 'sf-idle'] };
const TABS = [['floor', 'Tình hình xưởng'], ['andon', 'Gọi hỗ trợ'], ['down', 'Dừng máy'], ['stations', 'Trạm'], ['workers', 'Công nhân'], ['reasons', 'Lý do dừng'], ['shifts', 'Ca làm việc']] as const;
type Tab = (typeof TABS)[number][0];
const mins = (iso: string | null) => (iso ? Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60000)) : 0);

export function useShopfloorOn() {
  const [on, setOn] = useState<boolean | null>(null);
  useEffect(() => { get<{ enabled: boolean }>('/shopfloor/settings').then((r) => setOn(r.enabled), () => setOn(false)); }, []);
  return on;
}

export function ShopfloorScreen() {
  const on = useShopfloorOn();
  const [tab, setTab] = useState<Tab>('floor');
  if (on === null) return <Empty text="Đang tải…" />;
  if (!on) return <Empty text="Đơn vị chưa bật điều hành xưởng. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="sf-tabs">{TABS.map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)} data-testid={`sf-tab-${k}`}>{t}</button>)}</div>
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
      {f.stations.length === 0 && <Empty text="Chưa có trạm. Khai ở thẻ Trạm." />}
      <div className="sf-tiles" data-testid="sf-floor">{f.stations.map((s) => (
        <div key={s.id} className={'sf-tile ' + STATE[s.state][1]}>
          <div className="sf-tile-head"><b>{s.code}</b> <span className="muted small">{s.work_center_code}{s.asset_code ? ` · ${s.asset_code}` : ''}</span><span className="grow" /><span className="sf-state">{STATE[s.state][0]}</span></div>
          <div className="small">{s.name}</div>
          {s.state === 'down'
            ? <div>{s.down_reason ?? <i>Chưa ghi lý do</i>} · {mins(s.down_started)} phút</div>
            : s.order_code ? <div>{s.order_code} · {s.item_code} · CĐ {s.seq} {s.operation_name}</div> : <div className="muted">Không có việc đang làm</div>}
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
    { key: 'worker_name', title: 'Người báo', width: 140 }, { key: 'note', title: 'Ghi chú', width: 220 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <button className="btn" disabled={!sel || !can('voucher.edit')} onClick={() => setEditing(sel)} data-testid="sf-down-edit"><Pencil size={14} /> Sửa lý do</button>
        {moduleOn('assets') && <button className="btn" disabled={!sel?.asset_id} onClick={() => drillTo('assets/maintenance', {})} title="Mở Bảo trì thiết bị để lập lệnh sửa chữa cho máy"><Wrench size={14} /> Lập lệnh bảo trì</button>}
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
  const [sel, setSel] = useState<Worker | null>(null);
  const [editing, setEditing] = useState<Worker | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const cols = useMemo<Column<Worker>[]>(() => [
    { key: 'code', title: 'Mã nhân viên', width: 110 }, { key: 'name', title: 'Họ tên', width: 200 }, { key: 'team', title: 'Tổ', width: 120 },
    { key: 'has_pin', title: 'Đã có PIN', width: 80, value: (r) => (r.has_pin ? '✓' : '') }, { key: 'locked', title: 'Đang khoá', width: 80, value: (r) => (r.locked ? 'khoá' : '') },
    { key: 'station_code', title: 'Đang ở trạm', width: 100 }, { key: 'is_active', title: 'Đang làm', width: 80, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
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
      </div>
      <div className="muted small pad">Công nhân đăng nhập ở trạm bằng mã nhân viên và PIN 4–6 số. Sai PIN 5 lần thì khoá 5 phút; đặt lại PIN để mở khoá. Báo cho công nhân biết hệ thống ghi giờ bắt đầu, kết thúc và sản lượng của họ.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => canEdit && setEditing(r)}
        storageKey="costing/shopfloor/workers" exportName="Cong nhan" emptyText="Chưa có công nhân" />
      {editing && <WorkerDialog row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

function WorkerDialog({ row, onClose, onDone }: { row: Worker | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', team: row?.team ?? '', pin: '', is_active: row?.is_active ?? true });
  const [err, setErr] = useState('');
  async function save() {
    const body = { ...f, team: f.team || null, pin: f.pin || null };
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
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang làm</label>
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
  useEffect(() => { if (saved) setRows(saved); }, [saved]);
  useEffect(() => { get<Center[]>('/work-centers').then(setCenters, () => undefined); }, []);
  const canEdit = can('cat.edit');
  const set = (i: number, p: Partial<Shift>) => setRows(rows.map((r, j) => (j === i ? { ...r, ...p } : r)));
  async function save() {
    try { await put('/shopfloor/shifts', { shifts: rows }); toast('Đã lưu ca làm việc.'); setErr(''); void load(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <div className="pad" style={{ overflow: 'auto' }}>
      <div className="toolbar">
        <button className="btn" disabled={!canEdit} onClick={() => setRows([...rows, { code: `C${rows.length + 1}`, name: '', start: '06:00', end: '14:00', break_minutes: 30, work_center_ids: centers.map((c) => c.id) }])} data-testid="sf-sh-add"><Plus size={14} /> Thêm ca</button>
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => void save()} data-testid="sf-sh-save">Lưu</button>
        {err && <span className="form-error" data-testid="sf-sh-err">{err}</span>}
      </div>
      <p className="muted small">Ca là thời gian có kế hoạch để tính OEE: giờ ca trừ nghỉ giữa ca, trừ dừng có kế hoạch, chỉ tính ngày làm việc theo lịch của trung tâm. Ca qua nửa đêm (22:00–06:00) tính cho ngày bắt đầu. Trung tâm không gắn ca nào thì OEE chỉ nêu hiệu suất và chất lượng.</p>
      <table className="lines-table" data-testid="sf-shifts">
        <thead><tr><th>Mã</th><th>Tên ca</th><th>Bắt đầu</th><th>Kết thúc</th><th>Nghỉ (phút)</th><th>Trung tâm áp dụng</th><th /></tr></thead>
        <tbody>{rows.map((r, i) => (
          <tr key={i}>
            <td><input className="inp" style={{ width: 70 }} value={r.code} onChange={(e) => set(i, { code: e.target.value })} /></td>
            <td><input className="inp" style={{ width: 140 }} value={r.name} onChange={(e) => set(i, { name: e.target.value })} /></td>
            <td><input className="inp" type="time" value={r.start} onChange={(e) => set(i, { start: e.target.value })} /></td>
            <td><input className="inp" type="time" value={r.end} onChange={(e) => set(i, { end: e.target.value })} /></td>
            <td><input className="inp" style={{ width: 70 }} type="number" min={0} value={r.break_minutes} onChange={(e) => set(i, { break_minutes: Number(e.target.value) || 0 })} /></td>
            <td>{centers.map((c) => <label key={c.id} className="chk" style={{ marginRight: 8 }}><input type="checkbox" checked={r.work_center_ids.includes(c.id)}
              onChange={() => set(i, { work_center_ids: r.work_center_ids.includes(c.id) ? r.work_center_ids.filter((x) => x !== c.id) : [...r.work_center_ids, c.id] })} /> {c.code}</label>)}</td>
            <td><button className="btn btn-sm" disabled={!canEdit} onClick={() => setRows(rows.filter((_, j) => j !== i))}><Trash2 size={13} /></button></td>
          </tr>))}</tbody>
      </table>
      {rows.length === 0 && <Empty text="Chưa khai ca." />}
    </div>
  );
}
