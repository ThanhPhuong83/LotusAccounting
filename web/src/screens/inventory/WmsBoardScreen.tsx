import { useEffect, useMemo, useRef, useState } from 'react';
import { Maximize2, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Empty } from '../../components/ui';
import { fmtDateTime, isoToday } from '../../lib/format';
import { moduleOn } from '../../lib/session';
import { WhPicker, useLoad } from './WmsScreens';

// ================================================================ Điều hành kho, năng suất (WMS đợt 3, 309)

type Board = {
  warehouse: { id: number; code: string; name: string }; at: string; late_hours: number;
  summary: { open_receipts: number; putaway_open: number; putaway_qc: number; picks_open: number; picks_ready: number; picks_late: number; pick_tasks: number; replenish_open: number; counts_open: number; workers_on: number };
  zones: { zone_code: string; zone_name: string; kind: string; tasks: number; late: number }[];
  late: { kind: string; ref_no: string | null; item_code: string | null; item_name: string | null; quantity: number | null; unit: string | null; bin_code: string | null; created_at: string; due_date: string | null }[];
  workers: { worker_id: number; worker_code: string; worker_name: string; device_code: string; login_at: string; last_at: string | null; actions_today: number }[];
};
type Prod = { day: string; worker_id: number; worker_code: string; worker_name: string; team: string | null; receive_lines: number; receive_qty: number; putaway_tasks: number; pick_tasks: number; pick_qty: number;
  short_tasks: number; pack_lines: number; replenish_tasks: number; count_scans: number; actions: number; first_at: string; last_at: string; span_minutes: number; per_hour: number | null };

const KIND: Record<string, string> = { putaway: 'Cất hàng', pick: 'Soạn hàng', replenish: 'Bổ sung ô', ship: 'Chờ giao' };
const TABS = [['board', 'Điều hành'], ['prod', 'Năng suất nhân viên']] as const;
const dmy = (iso: string | null) => (iso ? iso.slice(0, 10).split('-').reverse().join('/') : '');
const hm = (iso: string | null) => (iso ? new Date(iso).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' }) : '');

export function WmsBoardScreen() {
  const [tab, setTab] = useState<(typeof TABS)[number][0]>('board');
  const [wh, setWh] = useState<number | null>(null);
  if (!moduleOn('wms')) return <Empty text="Đơn vị chưa bật Quản lý kho theo việc. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="wmsb-tabs">{TABS.map(([k, t]) => <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)} data-testid={`wmsb-tab-${k}`}>{t}</button>)}</div>
        <WhPicker value={wh} onChange={setWh} onlyWms />
      </div>
      {!wh ? <Empty text="Chưa có kho bật quản lý theo việc (Thiết lập kho theo việc › Kho)." /> : tab === 'board' ? <BoardTab wh={wh} /> : <ProdTab wh={wh} />}
    </div>
  );
}

function Kpi({ label, value, unit, warn, id }: { label: string; value: number; unit?: string; warn?: boolean; id: string }) {
  return (
    <div className="kpi" style={{ cursor: 'default', boxShadow: warn && value > 0 ? 'inset 4px 0 0 var(--danger, #c0392b)' : undefined }} data-testid={`wmsb-kpi-${id}`}>
      <div className="kpi-label">{label}</div><div className="kpi-value">{value}</div>{unit && <div className="kpi-unit">{unit}</div>}
    </div>
  );
}

function BoardTab({ wh }: { wh: number }) {
  const [late, setLate] = useState('4');
  const [auto, setAuto] = useState(true);
  const [d, load] = useLoad<Board>('/wms/board', { warehouseId: String(wh), lateHours: late });
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => { if (!auto) return; const t = window.setInterval(() => void load(), 30000); return () => window.clearInterval(t); }, [auto, load]);
  const zcols = useMemo<Column<Board['zones'][number]>[]>(() => [
    { key: 'zone_name', title: 'Khu', width: 200, value: (r) => (r.zone_code ? `${r.zone_code} · ${r.zone_name}` : r.zone_name) }, { key: 'kind', title: 'Việc', width: 110, value: (r) => KIND[r.kind] ?? r.kind },
    { key: 'tasks', title: 'Đang chờ', width: 90, type: 'number' }, { key: 'late', title: 'Chờ quá giờ', width: 100, type: 'number', cellClass: (r) => (r.late > 0 ? 'cell-warn' : undefined) },
  ], []);
  const lcols = useMemo<Column<Board['late'][number]>[]>(() => [
    { key: 'kind', title: 'Việc', width: 100, value: (r) => KIND[r.kind] ?? r.kind }, { key: 'ref_no', title: 'Phiếu / ô', width: 110 }, { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 180 }, { key: 'quantity', title: 'Số lượng', width: 80, type: 'number', decimals: 3 }, { key: 'bin_code', title: 'Vị trí', width: 80 },
    { key: 'created_at', title: 'Lập lúc', width: 130, value: (r) => fmtDateTime(r.created_at) }, { key: 'due_date', title: 'Ngày giao', width: 90, value: (r) => dmy(r.due_date), cellClass: (r) => (r.due_date ? 'cell-warn' : undefined) },
  ], []);
  const wcols = useMemo<Column<Board['workers'][number]>[]>(() => [
    { key: 'worker_name', title: 'Nhân viên', width: 160, value: (r) => `${r.worker_code} · ${r.worker_name}` }, { key: 'device_code', title: 'Máy', width: 80 },
    { key: 'login_at', title: 'Đăng nhập', width: 90, value: (r) => hm(r.login_at) }, { key: 'last_at', title: 'Thao tác gần nhất', width: 120, value: (r) => (r.last_at ? fmtDateTime(r.last_at) : '') },
    { key: 'actions_today', title: 'Thao tác hôm nay', width: 120, type: 'number' },
  ], []);
  const s = d?.summary;
  return (
    <div className="split" ref={box} style={{ background: 'var(--bg)' }}>
      <div className="toolbar">
        <label className="tb-field">Tính trễ khi chờ quá <input className="inp num" style={{ width: 60 }} inputMode="numeric" value={late} onChange={(e) => setLate(e.target.value.replace(/\D/g, '') || '1')} data-testid="wmsb-late" /> giờ</label>
        <label className="tb-field"><input type="checkbox" checked={auto} onChange={(e) => setAuto(e.target.checked)} /> Tự làm mới 30 giây</label>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
        <button className="btn" onClick={() => void (document.fullscreenElement ? document.exitFullscreen() : box.current?.requestFullscreen())} data-testid="wmsb-full"><Maximize2 size={14} /> Toàn màn hình (TV)</button>
        <span className="muted small">{d ? `Kho ${d.warehouse.code} · cập nhật ${hm(d.at)}` : ''}</span>
      </div>
      {s && <div className="kpis pad" data-testid="wmsb-kpis">
        <Kpi id="receipts" label="Phiếu nhận đang mở" value={s.open_receipts} />
        <Kpi id="putaway" label="Việc cất chờ làm" value={s.putaway_open} unit={s.putaway_qc ? `+ ${s.putaway_qc} chờ kiểm` : undefined} />
        <Kpi id="picks" label="Phiếu đang soạn" value={s.picks_open} unit={`${s.pick_tasks} việc soạn`} />
        <Kpi id="ready" label="Soạn xong chờ giao" value={s.picks_ready} />
        <Kpi id="late" label="Phiếu quá ngày giao" value={s.picks_late} warn />
        <Kpi id="repl" label="Bổ sung ô chờ làm" value={s.replenish_open} />
        <Kpi id="counts" label="Biên bản đang đếm" value={s.counts_open} />
        <Kpi id="workers" label="Nhân viên đang trên máy" value={s.workers_on} />
      </div>}
      <div className="pad" style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12, flex: 1, minHeight: 0 }}>
        <div className="split"><h4>Việc chờ theo khu</h4>
          <DataGrid rows={d?.zones ?? []} columns={zcols} rowKey={(r) => `${r.zone_code}-${r.kind}`} loading={!d} storageKey="inventory/wms-board/zones" exportName="Viec cho theo khu" emptyText="Không có việc chờ" /></div>
        <div className="split"><h4>Nhân viên đang trên máy</h4>
          <DataGrid rows={d?.workers ?? []} columns={wcols} rowKey={(r) => r.worker_id} loading={!d} storageKey="inventory/wms-board/workers" exportName="Nhan vien tren may" emptyText="Không ai đăng nhập" /></div>
      </div>
      <div className="pad split" style={{ flex: 1, minHeight: 0 }}><h4>Việc trễ (chờ quá {d?.late_hours ?? late} giờ hoặc quá ngày giao)</h4>
        <DataGrid rows={d?.late ?? []} columns={lcols} rowKey={(r) => `${r.kind}-${r.ref_no}-${r.item_code}-${r.created_at}`} loading={!d} storageKey="inventory/wms-board/late" exportName="Viec tre" emptyText="Không có việc trễ" /></div>
    </div>
  );
}

function ProdTab({ wh }: { wh: number }) {
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 6); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, load] = useLoad<Prod[]>('/wms/productivity', { warehouseId: String(wh), from: from ?? '', to: to ?? '' });
  const cols = useMemo<Column<Prod>[]>(() => [
    { key: 'day', title: 'Ngày', width: 90, value: (r) => dmy(r.day) }, { key: 'worker_code', title: 'Mã NV', width: 80 }, { key: 'worker_name', title: 'Nhân viên', width: 160 }, { key: 'team', title: 'Tổ', width: 90 },
    { key: 'receive_lines', title: 'Dòng nhận', width: 80, type: 'number' }, { key: 'putaway_tasks', title: 'Việc cất', width: 75, type: 'number' },
    { key: 'pick_tasks', title: 'Việc soạn', width: 80, type: 'number' }, { key: 'pick_qty', title: 'SL soạn', width: 85, type: 'number', decimals: 3 }, { key: 'short_tasks', title: 'Báo thiếu', width: 80, type: 'number' },
    { key: 'pack_lines', title: 'Dòng đóng thùng', width: 100, type: 'number' }, { key: 'replenish_tasks', title: 'Bổ sung ô', width: 80, type: 'number' }, { key: 'count_scans', title: 'Lần đếm', width: 75, type: 'number' },
    { key: 'actions', title: 'Tổng thao tác', width: 95, type: 'number' }, { key: 'first_at', title: 'Đầu', width: 60, value: (r) => hm(r.first_at) }, { key: 'last_at', title: 'Cuối', width: 60, value: (r) => hm(r.last_at) },
    { key: 'span_minutes', title: 'Phút làm', width: 75, type: 'number' }, { key: 'per_hour', title: 'Thao tác / giờ', width: 100, type: 'number', decimals: 1 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label><label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label>
        <button className="btn" onClick={() => void load()}><RefreshCw size={14} /> Xem</button>
      </div>
      <div className="muted small pad">Tính từ thao tác trên máy cầm tay: dòng nhận hàng đã quét, việc cất / soạn / bổ sung đã xác nhận, báo thiếu (soạn và bổ sung), dòng cho vào thùng, lần quét đếm. Phút làm = từ thao tác đầu đến thao tác cuối trong ngày (gồm cả lúc nghỉ); số lượng soạn cộng mọi mặt hàng theo đơn vị cơ bản, chỉ để so cùng loại hàng.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => `${r.day}-${r.worker_id}`} loading={!rows} storageKey="inventory/wms-board/prod" exportName="Nang suat kho" emptyText="Chưa có thao tác trong khoảng ngày" />
    </>
  );
}
