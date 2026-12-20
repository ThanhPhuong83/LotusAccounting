import { useEffect, useMemo, useState } from 'react';
import { CheckCircle2, ClipboardList, FileText, Gauge, Package, Plus, RefreshCw, RotateCcw, Save, Settings, Trash2, Wallet, Wrench, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import type { VoucherDetail } from '../voucherTypes';
import type { TradePrefill } from '../trade/TradeEditor';

// ================================================================ Bảo trì thiết bị nội bộ (160)

type Kind = 'routine' | 'major' | 'upgrade';
const KIND: Record<Kind, string> = { routine: 'Bảo dưỡng / sửa chữa thường xuyên', major: 'Sửa chữa lớn', upgrade: 'Nâng cấp' };
const KIND_SHORT: Record<Kind, string> = { routine: 'Thường xuyên', major: 'Sửa chữa lớn', upgrade: 'Nâng cấp' };
const STATE: Record<string, [string, string]> = {
  overdue: ['Quá hạn', 'badge-err'], due: ['Sắp đến hạn', 'badge-warn'], ok: ['Chưa đến hạn', 'badge-ok'], unknown: ['Chưa có chỉ số', ''],
  ordered: ['Đã lập lệnh', 'badge-ok'], inactive: ['Ngừng áp dụng', ''],
};
const STATUS: Record<string, [string, string]> = { open: ['Đang thực hiện', 'badge-warn'], done: ['Hoàn thành', 'badge-ok'], cancelled: ['Đã huỷ', ''] };
const num = (v: number | null | undefined, d = 2) => (v == null ? '' : fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : d));
const dt = (v: string | null | undefined) => (v ? v.slice(0, 16) : '');

type Asset = { id: number; kind: 'fixed' | 'tool'; code: string; name: string; expense_account: string; disposal_date: string | null; job_id: number | null };

function useAssets() {
  const [rows, setRows] = useState<Asset[]>([]);
  useEffect(() => { get<Asset[]>('/assets').then(setRows, (e) => toast(errorText(e), 'error')); }, []);
  return rows;
}

function useAccountOpts() {
  const accounts = useCatalog('accounts');
  return useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_active)
    .map((a) => ({ value: a.code, label: a.name, disabled: !a.is_detail, sub: a.is_detail ? undefined : 'TK tổng hợp' })), [accounts]);
}

function assetOpts(assets: Asset[], value: number | null, fixedOnly = false): ComboOption[] {
  return assets.filter((a) => (!a.disposal_date || a.id === value) && (!fixedOnly || a.kind === 'fixed'))
    .map((a) => ({ value: String(a.id), code: a.code, label: a.name, sub: a.kind === 'fixed' ? 'TSCĐ' : 'CCDC' }));
}

/** Lệnh bảo trì đang mở để gắn chứng từ (phiếu xuất / nhập lại vật tư, hoá đơn mua dịch vụ, phiếu chi, báo nợ, phiếu kế toán). */
export function MaintenanceOrderCombo({ value, onChange }: { value: number | null | undefined; onChange: (v: number | null) => void }) {
  const [all, setAll] = useState<{ id: number; order_no: string; description: string; asset_code: string; target_account: string; status: string }[]>([]);
  useEffect(() => {
    get<typeof all>('/maintenance/orders/open', value ? { include: value } : undefined).then(setAll, () => undefined);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const opts = useMemo<ComboOption[]>(() => all.map((o) => ({ value: String(o.id), code: o.order_no,
    label: `${o.order_no} · ${o.asset_code} · ${o.description}`, sub: `TK ${o.target_account}` })), [all]);
  return <Combo value={value ? String(value) : null} options={opts} allowClear dropdownWidth={520} placeholder="Không theo lệnh"
    onChange={(v) => onChange(v ? Number(v) : null)} />;
}

// ---------------------------------------------------------------- màn chính

export function MaintenanceScreen() {
  const [tab, setTab] = useState<'plans' | 'orders' | 'meters' | 'summary'>('plans');
  const [settings, setSettings] = useState(false);
  const [newOrder, setNewOrder] = useState<Partial<OrderForm> | null>(null);
  const [openOrder, setOpenOrder] = useState<number | null>(null);
  const [reload, setReload] = useState(0);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="mt-tabs">
          {([['plans', 'Kế hoạch bảo trì'], ['orders', 'Lệnh bảo trì'], ['meters', 'Chỉ số sử dụng'], ['summary', 'Tổng hợp theo tài sản']] as const).map(([k, t]) => (
            <button key={k} className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{t}</button>
          ))}
        </div>
        <span className="grow" />
        {can('sys.admin') && <button className="btn" onClick={() => setSettings(true)} data-testid="mt-settings"><Settings size={14} /> Tuỳ chọn TK</button>}
      </div>
      {tab === 'plans' && <PlansTab key={reload} onOrder={(p) => setNewOrder(p)} />}
      {tab === 'orders' && <OrdersTab key={reload} onOpen={setOpenOrder} onNew={() => setNewOrder({})} />}
      {tab === 'meters' && <MetersTab />}
      {tab === 'summary' && <SummaryTab />}
      {settings && <SettingsDialog onClose={() => setSettings(false)} />}
      {newOrder && <OrderDialog id={null} init={newOrder} onClose={() => setNewOrder(null)}
        onChanged={(id) => { setNewOrder(null); setTab('orders'); setReload((x) => x + 1); if (id) setOpenOrder(id); }} />}
      {openOrder != null && <OrderDialog id={openOrder} onClose={() => setOpenOrder(null)} onChanged={() => setReload((x) => x + 1)} />}
    </div>
  );
}

function SettingsDialog({ onClose }: { onClose: () => void }) {
  const opts = useAccountOpts();
  const [v, setV] = useState<{ wip_account: string | null; prepaid_account: string | null }>({ wip_account: null, prepaid_account: null });
  const [err, setErr] = useState('');
  useEffect(() => { get<typeof v>('/maintenance/settings').then(setV, (e) => setErr(errorText(e))); }, []);
  async function save() {
    try { await put('/maintenance/settings', v); toast('Đã lưu tuỳ chọn bảo trì.'); onClose(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Tuỳ chọn bảo trì thiết bị" onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Áp dụng cho lệnh lập từ nay; lệnh đã lập giữ TK lúc lập.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>TK tập hợp chi phí sửa chữa lớn / nâng cấp TSCĐ</span>
          <Combo value={v.wip_account} options={opts} showValue dropdownWidth={420} onChange={(x) => setV({ ...v, wip_account: x })} /></label>
        <label className="fld span3"><span>TK chi phí trả trước (chi phí sửa chữa lớn phân bổ nhiều kỳ)</span>
          <Combo value={v.prepaid_account} options={opts} showValue dropdownWidth={420} onChange={(x) => setV({ ...v, prepaid_account: x })} /></label>
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- kế hoạch

type Plan = {
  id: number; code: string; name: string; asset_id: number; asset_code: string; asset_name: string; asset_kind: string; kind: Kind;
  interval_days: number | null; interval_months: number | null; meter_unit: string | null; meter_interval: number | null; warn_days: number; warn_meter: number;
  start_date: string; start_meter: number | null; task: string | null; estimate: number; is_active: boolean; last_order_no: string | null; last_date: string | null;
  last_meter: number | null; current_meter: number | null; current_meter_date: string | null; open_order_id: number | null; open_order_no: string | null;
  order_count: number; next_date: string | null; next_meter: number | null; state: string; days_left: number | null; meter_left: number | null;
};

function cycleText(p: Plan) {
  const t = [p.interval_days ? `${p.interval_days} ngày` : p.interval_months ? `${p.interval_months} tháng` : null,
    p.meter_interval ? `${num(p.meter_interval)} ${p.meter_unit}` : null].filter(Boolean);
  return t.join(' hoặc ');
}

function PlansTab({ onOrder }: { onOrder: (init: Partial<OrderForm>) => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [filter, setFilter] = useState<'all' | 'attention'>('all');
  const [rows, setRows] = useState<Plan[]>([]);
  const [loading, setLoading] = useState(false);
  const [edit, setEdit] = useState<Plan | 'new' | null>(null);
  function load() {
    setLoading(true);
    get<Plan[]>('/maintenance/plans', { date, state: filter === 'all' ? undefined : filter }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [date, filter]);
  const columns = useMemo<Column<Plan>[]>(() => [
    { key: 'state', title: 'Tình trạng', width: 110, align: 'center', value: (r) => STATE[r.state]?.[0] ?? r.state,
      render: (r) => <span className={'badge ' + (STATE[r.state]?.[1] ?? '')}>{STATE[r.state]?.[0] ?? r.state}</span> },
    { key: 'code', title: 'Mã KH', width: 80, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Tên kế hoạch', width: 180 },
    { key: 'asset_code', title: 'Mã TS', width: 80 },
    { key: 'asset_name', title: 'Tài sản', width: 160 },
    { key: 'kind', title: 'Loại', width: 100, value: (r) => KIND_SHORT[r.kind] },
    { key: 'cycle', title: 'Chu kỳ', width: 150, value: cycleText },
    { key: 'last_date', title: 'Lần gần nhất', type: 'date', width: 92 },
    { key: 'last_order_no', title: 'Lệnh gần nhất', width: 100 },
    { key: 'next_date', title: 'Hạn kế tiếp', type: 'date', width: 92, cellClass: (r) => (r.days_left != null && r.days_left < 0 ? 'text-err' : undefined) },
    { key: 'days_left', title: 'Còn (ngày)', type: 'number', width: 74 },
    { key: 'next_meter', title: 'Chỉ số đến hạn', type: 'number', decimals: 2, width: 92 },
    { key: 'current_meter', title: 'Chỉ số hiện tại', type: 'number', decimals: 2, width: 92 },
    { key: 'meter_left', title: 'Còn (chỉ số)', type: 'number', decimals: 2, width: 84, cellClass: (r) => (r.meter_left != null && r.meter_left <= 0 ? 'text-err' : undefined) },
    { key: 'open_order_no', title: 'Lệnh đang mở', width: 100 },
    { key: 'estimate', title: 'Chi phí dự kiến', type: 'money', width: 104 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Xét đến ngày <DateInput value={date} onChange={setDate} /></label>
        <div className="seg" data-testid="mt-plan-filter">
          <button className={filter === 'all' ? 'on' : ''} onClick={() => setFilter('all')}>Tất cả</button>
          <button className={filter === 'attention' ? 'on' : ''} onClick={() => setFilter('attention')}>Đến hạn / quá hạn</button>
        </div>
        <span className="grow" />
        {can('maintenance.edit') && <button className="btn btn-primary" onClick={() => setEdit('new')} data-testid="mt-plan-new"><Plus size={14} /> Thêm kế hoạch</button>}
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Chu kỳ theo thời gian và / hoặc chỉ số sử dụng — đến hạn theo điều kiện nào đến trước; mốc kế tiếp tính từ ngày / chỉ số lúc hoàn thành lệnh gần nhất của kế hoạch
        (chưa có thì từ mốc bắt đầu). Kế hoạch đến hạn / quá hạn chưa lập lệnh hiện ở Việc cần làm. Bấm đúp để sửa; chọn dòng rồi Lập lệnh.
      </div>
      <PlanGrid rows={rows} columns={columns} loading={loading} onEdit={(p) => setEdit(p)} onOrder={(p) => onOrder({
        asset_id: p.asset_id, plan_id: p.id, kind: p.kind, description: p.task ? `${p.name}: ${p.task}` : p.name, estimate: p.estimate,
      })} />
      {edit && <PlanDialog plan={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </>
  );
}

function PlanGrid({ rows, columns, loading, onEdit, onOrder }: { rows: Plan[]; columns: Column<Plan>[]; loading: boolean; onEdit: (p: Plan) => void; onOrder: (p: Plan) => void }) {
  const [sel, setSel] = useState<Plan | null>(null);
  return (
    <>
      {can('maintenance.edit') && (
        <div className="toolbar" style={{ paddingTop: 0 }}>
          <button className="btn btn-sm" disabled={!sel || !!sel.open_order_id || sel.state === 'inactive'} onClick={() => sel && onOrder(sel)} data-testid="mt-plan-order">
            <ClipboardList size={13} /> Lập lệnh từ kế hoạch</button>
          {sel && <span className="muted small">{sel.code} — {sel.asset_code}{sel.open_order_no ? ` · đang có lệnh ${sel.open_order_no}` : ''}</span>}
        </div>
      )}
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={onEdit} onSelect={(r) => setSel(r)} storageKey="maintenance-plans"
        exportName="Ke hoach bao tri" emptyText="Chưa có kế hoạch bảo trì" />
    </>
  );
}

function PlanDialog({ plan, onClose, onSaved }: { plan: Plan | null; onClose: () => void; onSaved: () => void }) {
  const assets = useAssets();
  const [v, setV] = useState(() => ({
    code: plan?.code ?? '', name: plan?.name ?? '', asset_id: plan?.asset_id ?? null as number | null, kind: plan?.kind ?? 'routine' as Kind,
    cycle: plan?.interval_months ? 'months' : plan?.interval_days ? 'days' : 'none', interval: plan?.interval_months ?? plan?.interval_days ?? null as number | null,
    meter_unit: plan?.meter_unit ?? '', meter_interval: plan?.meter_interval ?? null as number | null, warn_days: plan?.warn_days ?? 0, warn_meter: plan?.warn_meter ?? 0,
    start_date: plan?.start_date?.slice(0, 10) ?? isoToday() as string | null, start_meter: plan?.start_meter ?? null as number | null, task: plan?.task ?? '',
    estimate: plan?.estimate ?? 0, is_active: plan?.is_active ?? true,
  }));
  const [err, setErr] = useState('');
  const asset = assets.find((a) => a.id === v.asset_id);
  async function save() {
    const body = {
      code: v.code, name: v.name, asset_id: v.asset_id ?? 0, kind: v.kind, interval_days: v.cycle === 'days' ? v.interval : null,
      interval_months: v.cycle === 'months' ? v.interval : null, meter_unit: v.meter_unit.trim() || null, meter_interval: v.meter_unit.trim() ? v.meter_interval : null,
      warn_days: v.warn_days, warn_meter: v.warn_meter, start_date: v.start_date, start_meter: v.meter_unit.trim() ? v.start_meter : null, task: v.task.trim() || null,
      estimate: v.estimate ?? 0, is_active: v.is_active,
    };
    try {
      if (plan) await put(`/maintenance/plans/${plan.id}`, body); else await post('/maintenance/plans', body);
      toast('Đã lưu kế hoạch bảo trì.');
      onSaved();
    } catch (e) { setErr(errorText(e)); }
  }
  async function remove() {
    if (!plan || !(await confirmDialog(`Xoá kế hoạch ${plan.code}?`))) return;
    try { await del(`/maintenance/plans/${plan.id}`); toast('Đã xoá kế hoạch.'); onSaved(); } catch (e) { setErr(errorText(e)); }
  }
  const editable = can('maintenance.edit');
  return (
    <Dialog title={plan ? `Kế hoạch bảo trì ${plan.code}` : 'Thêm kế hoạch bảo trì'} onClose={onClose} width={820}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Chu kỳ theo chỉ số cần ghi chỉ số sử dụng định kỳ ở thẻ Chỉ số sử dụng.</span>}
        {plan && editable && <button className="btn" onClick={remove}><Trash2 size={14} /> Xoá</button>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        {editable && <button className="btn btn-primary" onClick={save} data-testid="mt-plan-save"><Save size={14} /> Lưu</button>}</>}>
      <div className="form-grid">
        <label className="fld"><span>Mã kế hoạch<i className="req">*</i></span><input className="inp" value={v.code} maxLength={40} onChange={(e) => setV({ ...v, code: e.target.value })} data-testid="mt-plan-code" /></label>
        <label className="fld span2"><span>Tên kế hoạch<i className="req">*</i></span><input className="inp" value={v.name} maxLength={300} onChange={(e) => setV({ ...v, name: e.target.value })} data-testid="mt-plan-name" /></label>
        <label className="fld span2"><span>Tài sản (TSCĐ / CCDC)<i className="req">*</i></span>
          <Combo value={v.asset_id ? String(v.asset_id) : null} options={assetOpts(assets, v.asset_id, v.kind !== 'routine')} dropdownWidth={460}
            onChange={(x) => setV({ ...v, asset_id: x ? Number(x) : null })} /></label>
        <label className="fld"><span>Loại bảo trì</span>
          <select className="inp" value={v.kind} onChange={(e) => setV({ ...v, kind: e.target.value as Kind })}>
            {(Object.keys(KIND) as Kind[]).filter((k) => k === 'routine' || asset?.kind !== 'tool').map((k) => <option key={k} value={k}>{KIND[k]}</option>)}
          </select></label>
        <label className="fld"><span>Chu kỳ theo thời gian</span>
          <select className="inp" value={v.cycle} onChange={(e) => setV({ ...v, cycle: e.target.value })}>
            <option value="none">Không theo thời gian</option><option value="days">Theo ngày</option><option value="months">Theo tháng</option>
          </select></label>
        <label className="fld"><span>Số {v.cycle === 'days' ? 'ngày' : 'tháng'} mỗi lần</span>
          <MoneyInput value={v.interval} disabled={v.cycle === 'none'} onChange={(x) => setV({ ...v, interval: x })} /></label>
        <label className="fld"><span>Báo trước (ngày)</span><MoneyInput value={v.warn_days} onChange={(x) => setV({ ...v, warn_days: x ?? 0 })} /></label>
        <label className="fld"><span>Đơn vị đo chỉ số (giờ máy, km…)</span><input className="inp" value={v.meter_unit} maxLength={30} onChange={(e) => setV({ ...v, meter_unit: e.target.value })} data-testid="mt-plan-unit" /></label>
        <label className="fld"><span>Chỉ số mỗi lần</span><MoneyInput value={v.meter_interval} decimals={2} disabled={!v.meter_unit.trim()} onChange={(x) => setV({ ...v, meter_interval: x })} /></label>
        <label className="fld"><span>Báo trước (chỉ số)</span><MoneyInput value={v.warn_meter} decimals={2} disabled={!v.meter_unit.trim()} onChange={(x) => setV({ ...v, warn_meter: x ?? 0 })} /></label>
        <label className="fld"><span>Mốc bắt đầu<i className="req">*</i></span><DateInput value={v.start_date} onChange={(x) => setV({ ...v, start_date: x })} /></label>
        <label className="fld"><span>Chỉ số tại mốc bắt đầu</span><MoneyInput value={v.start_meter} decimals={2} disabled={!v.meter_unit.trim()} onChange={(x) => setV({ ...v, start_meter: x })} /></label>
        <label className="fld"><span>Chi phí dự kiến mỗi lần</span><MoneyInput value={v.estimate} onChange={(x) => setV({ ...v, estimate: x ?? 0 })} /></label>
        <label className="fld span3"><span>Nội dung công việc</span><textarea className="inp" rows={3} value={v.task} onChange={(e) => setV({ ...v, task: e.target.value })} /></label>
        <label className="fld fld-check span3"><input type="checkbox" checked={v.is_active} onChange={(e) => setV({ ...v, is_active: e.target.checked })} /> Đang áp dụng</label>
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- lệnh

type OrderRow = {
  id: number; order_no: string; order_date: string; asset_id: number; asset_code: string; asset_name: string; asset_kind: string; plan_id: number | null;
  plan_code: string | null; plan_name: string | null; kind: Kind; kind_name: string; description: string; planned_date: string | null; estimate: number;
  expense_account: string; wip_account: string | null; target_account: string; job_id: number | null; performer: string | null; status: 'open' | 'done' | 'cancelled';
  downtime_start: string | null; downtime_end: string | null; downtime_hours: number | null; completed_date: string | null; completed_meter: number | null;
  result_note: string | null; treatment: 'expense' | 'prepaid' | null; prepaid_months: number | null; remaining_months: number | null; actual_cost: number | null;
  completion_voucher_id: number | null; completion_voucher_no: string | null; prepaid_asset_id: number | null; prepaid_asset_code: string | null;
  cancel_reason: string | null; meter_unit: string | null; other_cost: number; linked_cost: number; total_cost: number; cost_drift: number;
  voucher_count: number; draft_count: number;
};

function OrdersTab({ onOpen, onNew }: { onOpen: (id: number) => void; onNew: () => void }) {
  const [status, setStatus] = useState<'open' | 'done' | 'cancelled' | 'all'>('open');
  const [rows, setRows] = useState<OrderRow[]>([]);
  const [loading, setLoading] = useState(false);
  function load() {
    setLoading(true);
    get<OrderRow[]>('/maintenance/orders', { status: status === 'all' ? undefined : status }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [status]);
  const columns = useMemo<Column<OrderRow>[]>(() => [
    { key: 'status', title: 'Tình trạng', width: 104, align: 'center', value: (r) => STATUS[r.status][0],
      render: (r) => <span className={'badge ' + STATUS[r.status][1]}>{STATUS[r.status][0]}</span> },
    { key: 'order_no', title: 'Số lệnh', width: 100, render: (r) => <span className="link">{r.order_no}</span> },
    { key: 'order_date', title: 'Ngày lập', type: 'date', width: 88 },
    { key: 'asset_code', title: 'Mã TS', width: 80 },
    { key: 'asset_name', title: 'Tài sản', width: 150 },
    { key: 'kind', title: 'Loại', width: 96, value: (r) => KIND_SHORT[r.kind] },
    { key: 'description', title: 'Nội dung', width: 200 },
    { key: 'plan_code', title: 'Kế hoạch', width: 76 },
    { key: 'planned_date', title: 'Dự kiến xong', type: 'date', width: 90,
      cellClass: (r) => (r.status === 'open' && r.planned_date && r.planned_date.slice(0, 10) < isoToday() ? 'text-err' : undefined) },
    { key: 'target_account', title: 'TK tập hợp', width: 76 },
    { key: 'estimate', title: 'Dự kiến', type: 'money', width: 100, total: true },
    { key: 'total_cost', title: 'Chi phí thực tế', type: 'money', width: 108, total: true },
    { key: 'variance', title: 'Chênh lệch', type: 'money', width: 100, value: (r) => r.total_cost - r.estimate, total: true },
    { key: 'downtime_hours', title: 'Dừng máy (giờ)', type: 'number', decimals: 2, width: 90, total: true },
    { key: 'completed_date', title: 'Ngày xong', type: 'date', width: 88 },
    { key: 'completion_voucher_no', title: 'Phiếu hoàn thành', width: 110 },
    { key: 'voucher_count', title: 'CT gắn', type: 'number', width: 60 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <div className="seg" data-testid="mt-order-status">
          {([['open', 'Đang thực hiện'], ['done', 'Hoàn thành'], ['cancelled', 'Đã huỷ'], ['all', 'Tất cả']] as const).map(([k, t]) => (
            <button key={k} className={status === k ? 'on' : ''} onClick={() => setStatus(k)}>{t}</button>
          ))}
        </div>
        <span className="grow" />
        {can('maintenance.edit') && <button className="btn btn-primary" onClick={onNew} data-testid="mt-order-new"><Plus size={14} /> Lập lệnh</button>}
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad">
        Chi phí lệnh = chứng từ gắn lệnh đã ghi sổ hạch toán vào TK tập hợp (phiếu xuất vật tư, hoá đơn mua dịch vụ, phiếu chi / báo nợ / phiếu kế toán; phiếu nhập lại vật tư thừa
        ghi giảm) + dòng chi phí khác trên lệnh (lập phiếu kế toán khi hoàn thành). Thường xuyên: TK chi phí của lệnh; sửa chữa lớn / nâng cấp: TK tập hợp sửa chữa lớn.
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => onOpen(r.id)} storageKey="maintenance-orders"
        exportName="Lenh bao tri" emptyText="Không có lệnh bảo trì" />
    </>
  );
}

type CostLine = { description: string; credit_account: string | null; partner_id: number | null; amount: number | null };
type OrderForm = {
  asset_id: number | null; plan_id: number | null; kind: Kind; order_date: string | null; description: string; planned_date: string | null; estimate: number | null;
  expense_account: string | null; job_id: number | null; performer: string; downtime_start: string; downtime_end: string; costs: CostLine[];
};
type OrderDetail = {
  order: OrderRow;
  costs: { line_no: number; description: string; credit_account: string; partner_id: number | null; partner_code: string | null; amount: number }[];
  vouchers: { id: number; voucher_type: string; voucher_no: string; voucher_date: string; posting_date: string; status: string; description: string | null; partner_name: string | null; amount: number }[];
  materials: { item_code: string; item_name: string; unit: string; quantity: number }[];
};

function OrderDialog({ id, init, onClose, onChanged }: { id: number | null; init?: Partial<OrderForm>; onClose: () => void; onChanged: (id?: number) => void }) {
  const assets = useAssets();
  const accountOpts = useAccountOpts();
  const partners = useCatalog('partners');
  const jobs = useCatalog('jobs');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const [d, setD] = useState<OrderDetail | null>(null);
  const [f, setF] = useState<OrderForm>(() => ({
    asset_id: null, plan_id: null, kind: 'routine', order_date: isoToday(), description: '', planned_date: null, estimate: 0, expense_account: null, job_id: null,
    performer: '', downtime_start: '', downtime_end: '', costs: [], ...init,
  }));
  const [tab, setTab] = useState<'costs' | 'vouchers' | 'materials'>('costs');
  const [err, setErr] = useState('');
  const [completing, setCompleting] = useState(false);
  function load() {
    if (id == null) return;
    get<OrderDetail>(`/maintenance/orders/${id}`).then((x) => {
      setD(x);
      const o = x.order;
      setF({ asset_id: o.asset_id, plan_id: o.plan_id, kind: o.kind, order_date: o.order_date.slice(0, 10), description: o.description,
        planned_date: o.planned_date?.slice(0, 10) ?? null, estimate: o.estimate, expense_account: o.expense_account, job_id: o.job_id, performer: o.performer ?? '',
        downtime_start: dt(o.downtime_start), downtime_end: dt(o.downtime_end),
        costs: x.costs.map((c) => ({ description: c.description, credit_account: c.credit_account, partner_id: c.partner_id, amount: c.amount })) });
    }, (e) => setErr(errorText(e)));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [id]);
  const asset = assets.find((a) => a.id === f.asset_id);
  // Lệnh mới: TK chi phí mặc định theo tài sản (người dùng đổi được, vd TK sửa chữa thay vì TK khấu hao).
  useEffect(() => {
    if (id == null && asset && !f.expense_account) setF((x) => ({ ...x, expense_account: asset.expense_account, job_id: x.job_id ?? asset.job_id }));
  }, [asset, id, f.expense_account]);
  const o = d?.order;
  const open = !o || o.status === 'open';
  const editable = open && can('maintenance.edit');
  const otherCost = f.costs.reduce((a, c) => a + (c.amount ?? 0), 0);
  function body() {
    return { ...f, asset_id: f.asset_id ?? 0, downtime_start: f.downtime_start || null, downtime_end: f.downtime_end || null, performer: f.performer.trim() || null,
      costs: f.costs.map((c) => ({ ...c, amount: c.amount ?? 0 })) };
  }
  async function save() {
    try {
      if (id == null) {
        const r = await post<{ id: number; order_no: string }>('/maintenance/orders', body());
        toast(`Đã lập lệnh ${r.order_no}.`);
        onChanged(r.id);
      } else {
        await put(`/maintenance/orders/${id}`, body());
        toast('Đã lưu lệnh.');
        load(); onChanged();
      }
    } catch (e) { setErr(errorText(e)); }
  }
  /** Hoàn thành tính theo dữ liệu đã lưu: lưu lệnh (dòng chi phí khác, dừng máy…) trước khi mở hộp hoàn thành. */
  async function saveThenComplete() {
    if (id == null) return;
    try {
      if (editable) { await put(`/maintenance/orders/${id}`, body()); setErr(''); }
      const x = await get<OrderDetail>(`/maintenance/orders/${id}`);
      setD(x);
      setCompleting(true);
    } catch (e) { setErr(errorText(e)); }
  }
  async function act(fn: () => Promise<unknown>, msg: string) {
    try { await fn(); toast(msg); setErr(''); load(); onChanged(); } catch (e) { setErr(errorText(e)); }
  }
  /** Mở chứng từ mới gắn lệnh ở màn tương ứng (phiếu xuất vật tư / hoá đơn mua dịch vụ ghi Nợ TK tập hợp; phiếu chi). */
  function newVoucher(kind: 'XK' | 'MH' | 'PC') {
    if (!o) return;
    const desc = `${kind === 'XK' ? 'Xuất vật tư' : kind === 'MH' ? 'Dịch vụ sửa chữa' : 'Chi phí'} lệnh bảo trì ${o.order_no} - ${o.asset_code}`;
    if (kind === 'PC') {
      const prefill = {
        header: { voucher_type: 'PC', voucher_no: '', partner_id: null, partner_name: null, partner_address: null, contact_person: null, description: desc, currency: 'VND',
          exchange_rate: 1, bank_account_id: null, header_account: '1111', attachments_count: 0, status: 'draft', maintenance_order_id: o.id },
        lines: [{ debit_account: o.target_account, credit_account: null, amount: null, description: desc, partner_id: null, job_id: o.job_id }],
      } as unknown as VoucherDetail;
      drillTo('cash/payments', { prefill });
    } else {
      const prefill: TradePrefill = kind === 'XK'
        ? { head: { voucher_date: isoToday(), posting_date: isoToday(), header_account: o.target_account, description: desc, maintenance_order_id: o.id }, lines: [{ job_id: o.job_id }] }
        : { head: { voucher_date: isoToday(), posting_date: isoToday(), description: desc, maintenance_order_id: o.id }, lines: [{ account: o.target_account, job_id: o.job_id }] };
      drillTo(kind === 'XK' ? 'inventory/issues' : 'purchase/invoices', { prefill });
    }
    onClose();
  }
  const costCols = (
    <table className="lines-table" data-testid="mt-costs">
      <thead><tr><th style={{ width: 30 }}>#</th><th>Diễn giải</th><th style={{ width: 110 }}>TK Có</th><th style={{ width: 200 }}>Đối tượng</th><th style={{ width: 130 }}>Số tiền</th><th style={{ width: 36 }} /></tr></thead>
      <tbody>
        {f.costs.map((c, i) => (
          <tr key={i}>
            <td className="num">{i + 1}</td>
            <td><input className="inp" value={c.description} disabled={!editable} onChange={(e) => setF({ ...f, costs: f.costs.map((x, j) => (j === i ? { ...x, description: e.target.value } : x)) })} /></td>
            <td><Combo value={c.credit_account} options={accountOpts} showValue disabled={!editable} dropdownWidth={420}
              onChange={(v) => setF({ ...f, costs: f.costs.map((x, j) => (j === i ? { ...x, credit_account: v } : x)) })} /></td>
            <td><Combo value={c.partner_id ? String(c.partner_id) : null} options={partnerOpts} allowClear disabled={!editable} dropdownWidth={360}
              onChange={(v) => setF({ ...f, costs: f.costs.map((x, j) => (j === i ? { ...x, partner_id: v ? Number(v) : null } : x)) })} /></td>
            <td><MoneyInput value={c.amount} disabled={!editable} onChange={(v) => setF({ ...f, costs: f.costs.map((x, j) => (j === i ? { ...x, amount: v } : x)) })} /></td>
            <td>{editable && <button className="icon-btn" title="Xoá dòng" onClick={() => setF({ ...f, costs: f.costs.filter((_, j) => j !== i) })}><Trash2 size={14} /></button>}</td>
          </tr>
        ))}
        {f.costs.length === 0 && <tr><td colSpan={6} className="muted small">Không có chi phí khác (nhân công nội bộ, trích trước…). Vật tư, dịch vụ thuê ngoài ghi bằng chứng từ gắn lệnh.</td></tr>}
      </tbody>
    </table>
  );
  return (
    <Dialog title={o ? `Lệnh bảo trì ${o.order_no} — ${o.asset_code} ${o.asset_name}` : 'Lập lệnh bảo trì'} onClose={onClose} width={1180}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">{o ? `${STATUS[o.status][0]}${o.status === 'cancelled' ? `: ${o.cancel_reason ?? ''}` : ''}` : 'Lệnh mới'}</span>}
        {o && o.status === 'open' && can('maintenance.edit') && <>
          <button className="btn" onClick={() => newVoucher('XK')} data-testid="mt-issue"><Package size={14} /> Xuất vật tư</button>
          <button className="btn" onClick={() => newVoucher('MH')}><FileText size={14} /> Hoá đơn dịch vụ</button>
          <button className="btn" onClick={() => newVoucher('PC')}><Wallet size={14} /> Phiếu chi</button>
        </>}
        {o && o.status === 'open' && can('maintenance.edit') && o.voucher_count === 0 && <>
          <button className="btn" onClick={async () => { const reason = window.prompt('Lý do huỷ lệnh'); if (reason) await act(() => post(`/maintenance/orders/${o.id}/cancel`, { reason }), 'Đã huỷ lệnh.'); }}>
            <XCircle size={14} /> Huỷ lệnh</button>
          <button className="btn" onClick={async () => { if (await confirmDialog(`Xoá lệnh ${o.order_no}?`)) { try { await del(`/maintenance/orders/${o.id}`); toast('Đã xoá lệnh.'); onChanged(); onClose(); } catch (e) { setErr(errorText(e)); } } }}>
            <Trash2 size={14} /> Xoá</button>
        </>}
        {o && o.status === 'cancelled' && can('maintenance.edit') && <button className="btn" onClick={() => void act(() => post(`/maintenance/orders/${o.id}/reopen`), 'Đã mở lại lệnh.')}><RotateCcw size={14} /> Mở lại</button>}
        {o && o.status === 'done' && can('maintenance.approve') && (
          <button className="btn" onClick={async () => { if (await confirmDialog(`Huỷ hoàn thành lệnh ${o.order_no}? Phiếu hoàn thành${o.kind === 'upgrade' ? ', phần tăng nguyên giá' : o.prepaid_asset_id ? ', chi phí trả trước' : ''} sẽ bị xoá.`)) await act(() => post(`/maintenance/orders/${o.id}/undo-complete`), 'Đã huỷ hoàn thành.'); }} data-testid="mt-undo">
            <RotateCcw size={14} /> Huỷ hoàn thành</button>
        )}
        {editable && <button className="btn" onClick={save} data-testid="mt-order-save"><Save size={14} /> {id == null ? 'Lập lệnh' : 'Lưu'}</button>}
        {o && o.status === 'open' && can('maintenance.approve') && <button className="btn btn-primary" onClick={() => void saveThenComplete()} data-testid="mt-complete"><CheckCircle2 size={14} /> Hoàn thành</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
      </>}>
      <div className="form-grid">
        <label className="fld span2"><span>Tài sản<i className="req">*</i></span>
          <Combo value={f.asset_id ? String(f.asset_id) : null} options={assetOpts(assets, f.asset_id, f.kind !== 'routine')} disabled={!editable || !!f.plan_id} dropdownWidth={460}
            onChange={(x) => setF({ ...f, asset_id: x ? Number(x) : null, expense_account: null })} /></label>
        <label className="fld"><span>Loại lệnh</span>
          <select className="inp" value={f.kind} disabled={!editable} onChange={(e) => setF({ ...f, kind: e.target.value as Kind })} data-testid="mt-kind">
            {(Object.keys(KIND) as Kind[]).filter((k) => k === 'routine' || asset?.kind !== 'tool').map((k) => <option key={k} value={k}>{KIND[k]}</option>)}
          </select></label>
        <label className="fld"><span>Ngày lập</span><DateInput value={f.order_date} disabled={!editable} onChange={(x) => setF({ ...f, order_date: x })} /></label>
        <label className="fld"><span>Dự kiến hoàn thành</span><DateInput value={f.planned_date} disabled={!editable} onChange={(x) => setF({ ...f, planned_date: x })} /></label>
        <label className="fld"><span>Chi phí dự kiến</span><MoneyInput value={f.estimate} disabled={!editable} onChange={(x) => setF({ ...f, estimate: x })} /></label>
        <label className="fld span3"><span>Nội dung<i className="req">*</i></span><input className="inp" value={f.description} disabled={!editable} maxLength={2000}
          onChange={(e) => setF({ ...f, description: e.target.value })} data-testid="mt-desc" /></label>
        <label className="fld" title={f.kind === 'routine' ? 'Chi phí lệnh thường xuyên hạch toán thẳng vào TK này' : 'Sửa chữa lớn kết chuyển / phân bổ vào TK này'}>
          <span>TK chi phí</span>
          <Combo value={f.expense_account} options={accountOpts} showValue disabled={!editable} dropdownWidth={420} onChange={(x) => setF({ ...f, expense_account: x })} /></label>
        <label className="fld"><span>Vụ việc</span>
          <Combo value={f.job_id ? String(f.job_id) : null} options={jobOpts} allowClear disabled={!editable} dropdownWidth={360} onChange={(x) => setF({ ...f, job_id: x ? Number(x) : null })} /></label>
        <label className="fld"><span>Người / đơn vị thực hiện</span><input className="inp" value={f.performer} disabled={!editable} maxLength={300} onChange={(e) => setF({ ...f, performer: e.target.value })} /></label>
        <label className="fld"><span>Bắt đầu dừng máy</span><input className="inp" type="datetime-local" value={f.downtime_start} disabled={!editable}
          onChange={(e) => setF({ ...f, downtime_start: e.target.value })} /></label>
        <label className="fld"><span>Kết thúc dừng máy</span><input className="inp" type="datetime-local" value={f.downtime_end} disabled={!editable}
          onChange={(e) => setF({ ...f, downtime_end: e.target.value })} /></label>
        <div className="fld"><span>Kế hoạch</span><div className="muted" style={{ paddingTop: 6 }}>{o?.plan_code ? `${o.plan_code} — ${o.plan_name}` : f.plan_id ? 'Theo kế hoạch' : 'Không theo kế hoạch'}</div></div>
      </div>
      {o && (
        <div className="check-strip" data-testid="mt-cost-strip" style={{ margin: '8px 0' }}>
          TK tập hợp {o.target_account} · chứng từ gắn lệnh {fmtMoney(o.linked_cost)} · chi phí khác {fmtMoney(o.other_cost)} · <b>tổng {fmtMoney(o.total_cost)}</b>
          {' '}· dự kiến {fmtMoney(o.estimate)} · chênh lệch {fmtMoney(o.total_cost - o.estimate)}
          {o.downtime_hours != null ? ` · dừng máy ${num(o.downtime_hours)} giờ` : ''}
          {o.draft_count > 0 ? ` · ${o.draft_count} chứng từ chưa ghi sổ` : ''}
          {o.status === 'done' && <> · hoàn thành {fmtDate(o.completed_date)}{o.completed_meter != null ? ` (chỉ số ${num(o.completed_meter)} ${o.meter_unit ?? ''})` : ''}
            {o.completion_voucher_no ? <> · phiếu <span className="link" onClick={() => openVoucher('PK', o.completion_voucher_id)}>{o.completion_voucher_no}</span></> : ''}
            {o.kind === 'major' ? (o.treatment === 'prepaid' ? ` · chi phí trả trước ${o.prepaid_asset_code} phân bổ ${o.prepaid_months} kỳ` : ' · kết chuyển vào chi phí') : ''}
            {o.kind === 'upgrade' ? ` · tăng nguyên giá, khấu hao còn ${o.remaining_months} tháng` : ''}</>}
          {o.cost_drift !== 0 && <span className="text-err"> · chi phí chứng từ đã thay đổi {fmtMoney(o.cost_drift)} sau khi hoàn thành — huỷ hoàn thành rồi hoàn thành lại</span>}
        </div>
      )}
      <div className="seg" style={{ margin: '6px 0' }}>
        <button className={tab === 'costs' ? 'on' : ''} onClick={() => setTab('costs')}>Chi phí khác ({f.costs.length})</button>
        {d && <button className={tab === 'vouchers' ? 'on' : ''} onClick={() => setTab('vouchers')} data-testid="mt-tab-vouchers">Chứng từ gắn lệnh ({d.vouchers.length})</button>}
        {d && <button className={tab === 'materials' ? 'on' : ''} onClick={() => setTab('materials')}>Vật tư đã xuất ({d.materials.length})</button>}
      </div>
      <div style={{ height: 260, display: 'flex', flexDirection: 'column', overflow: 'auto' }}>
        {tab === 'costs' && <>
          {costCols}
          {editable && <div style={{ marginTop: 6 }}>
            <button className="btn btn-sm" onClick={() => setF({ ...f, costs: [...f.costs, { description: '', credit_account: null, partner_id: null, amount: null }] })} data-testid="mt-add-cost">
              <Plus size={13} /> Thêm dòng</button>
            <span className="muted small"> Tổng chi phí khác {fmtMoney(otherCost)} — ghi Nợ TK tập hợp / Có TK của dòng khi hoàn thành.</span>
          </div>}
        </>}
        {tab === 'vouchers' && d && <DataGrid rows={d.vouchers} rowKey={(v) => v.id} storageKey="maintenance-order-vouchers" exportName={`Lenh ${o?.order_no} - chung tu`}
          onOpen={(v) => openVoucher(v.voucher_type, v.id)} emptyText="Chưa có chứng từ gắn lệnh"
          columns={[
            { key: 'voucher_no', title: 'Số CT', width: 110, render: (v) => <span className="link">{v.voucher_no}</span> },
            { key: 'voucher_type', title: 'Loại', width: 50 },
            { key: 'posting_date', title: 'Ngày HT', type: 'date', width: 90 },
            { key: 'status', title: 'Ghi sổ', width: 70, value: (v) => (v.status === 'posted' ? 'Đã ghi' : 'Nháp') },
            { key: 'partner_name', title: 'Đối tượng', width: 180 },
            { key: 'description', title: 'Diễn giải', width: 280 },
            { key: 'amount', title: `Vào TK ${o?.target_account ?? ''}`, type: 'money', width: 120, total: true },
          ]} />}
        {tab === 'materials' && d && <DataGrid rows={d.materials} rowKey={(m) => m.item_code} storageKey="maintenance-order-materials" exportName={`Lenh ${o?.order_no} - vat tu`}
          emptyText="Chưa xuất vật tư theo lệnh"
          columns={[
            { key: 'item_code', title: 'Mã hàng', width: 100 }, { key: 'item_name', title: 'Tên hàng', width: 260 }, { key: 'unit', title: 'ĐVT', width: 60 },
            { key: 'quantity', title: 'Số lượng đã xuất', type: 'number', decimals: 3, width: 120 },
          ]} />}
      </div>
      {completing && o && <CompleteDialog order={o} onClose={() => setCompleting(false)} onDone={() => { setCompleting(false); load(); onChanged(); }} />}
    </Dialog>
  );
}

function CompleteDialog({ order: o, onClose, onDone }: { order: OrderRow; onClose: () => void; onDone: () => void }) {
  const [v, setV] = useState({ completed_date: isoToday() as string | null, completed_meter: null as number | null, result_note: '', downtime_end: dt(o.downtime_end),
    treatment: 'expense' as 'expense' | 'prepaid', prepaid_months: 12 as number | null, prepaid_code: `SCL-${o.order_no}`, remaining_months: null as number | null });
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function save() {
    setBusy(true);
    try {
      const r = await post<{ actual_cost: number }>(`/maintenance/orders/${o.id}/complete`, {
        completed_date: v.completed_date, completed_meter: v.completed_meter, result_note: v.result_note.trim() || null, downtime_end: v.downtime_end || null,
        treatment: o.kind === 'major' ? v.treatment : null, prepaid_months: o.kind === 'major' && v.treatment === 'prepaid' ? v.prepaid_months : null,
        prepaid_code: o.kind === 'major' && v.treatment === 'prepaid' ? v.prepaid_code.trim() || null : null, remaining_months: o.kind === 'upgrade' ? v.remaining_months : null,
      });
      toast(`Đã hoàn thành lệnh, chi phí ${fmtMoney(r.actual_cost)}.`);
      onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  const effect = o.kind === 'routine'
    ? `Dòng chi phí khác ghi Nợ ${o.target_account}; chi phí chứng từ gắn lệnh đã nằm ở ${o.target_account}.`
    : o.kind === 'upgrade'
      ? `Kết chuyển ${fmtMoney(o.total_cost)} Nợ TK nguyên giá / Có ${o.target_account}: tăng nguyên giá từ tháng hoàn thành, khấu hao lại theo số tháng còn lại (cần trích khấu hao đủ các tháng trước).`
      : v.treatment === 'prepaid'
        ? `Kết chuyển ${fmtMoney(o.total_cost)} Nợ TK chi phí trả trước / Có ${o.target_account}, lập chi phí trả trước phân bổ vào ${o.expense_account} từ tháng hoàn thành.`
        : `Kết chuyển ${fmtMoney(o.total_cost)} Nợ ${o.expense_account} / Có ${o.target_account}.`;
  return (
    <Dialog title={`Hoàn thành lệnh ${o.order_no} — ${KIND[o.kind]}`} onClose={onClose} width={680}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">{effect}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save} data-testid="mt-complete-save"><CheckCircle2 size={14} /> Hoàn thành</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày hoàn thành<i className="req">*</i></span><DateInput value={v.completed_date} onChange={(x) => setV({ ...v, completed_date: x })} /></label>
        <label className="fld"><span>Chỉ số lúc hoàn thành{o.meter_unit ? ` (${o.meter_unit})` : ''}{o.meter_unit && <i className="req">*</i>}</span>
          <MoneyInput value={v.completed_meter} decimals={2} onChange={(x) => setV({ ...v, completed_meter: x })} /></label>
        <label className="fld"><span>Kết thúc dừng máy{o.downtime_start && <i className="req">*</i>}</span><input className="inp" type="datetime-local" value={v.downtime_end}
          disabled={!o.downtime_start} onChange={(e) => setV({ ...v, downtime_end: e.target.value })} /></label>
        {o.kind === 'major' && <>
          <label className="fld"><span>Chi phí sửa chữa lớn</span>
            <select className="inp" value={v.treatment} onChange={(e) => setV({ ...v, treatment: e.target.value as 'expense' | 'prepaid' })} data-testid="mt-treatment">
              <option value="expense">Kết chuyển hết vào chi phí</option><option value="prepaid">Chi phí trả trước, phân bổ nhiều kỳ</option>
            </select></label>
          <label className="fld"><span>Số kỳ phân bổ (tháng)</span><MoneyInput value={v.prepaid_months} disabled={v.treatment !== 'prepaid'} onChange={(x) => setV({ ...v, prepaid_months: x })} /></label>
          <label className="fld"><span>Mã chi phí trả trước</span><input className="inp" value={v.prepaid_code} disabled={v.treatment !== 'prepaid'} maxLength={40}
            onChange={(e) => setV({ ...v, prepaid_code: e.target.value })} /></label>
        </>}
        {o.kind === 'upgrade' && <label className="fld"><span>Số tháng khấu hao còn lại<i className="req">*</i></span>
          <MoneyInput value={v.remaining_months} onChange={(x) => setV({ ...v, remaining_months: x })} /></label>}
        <label className="fld span3"><span>Kết quả / ghi chú</span><textarea className="inp" rows={3} value={v.result_note} onChange={(e) => setV({ ...v, result_note: e.target.value })} /></label>
      </div>
      <div className="check-strip" style={{ marginTop: 8 }}>
        Chi phí lệnh {fmtMoney(o.total_cost)} (chứng từ gắn lệnh {fmtMoney(o.linked_cost)} + chi phí khác {fmtMoney(o.other_cost)}) · dự kiến {fmtMoney(o.estimate)}
        {o.draft_count > 0 ? ` · còn ${o.draft_count} chứng từ chưa ghi sổ — phải ghi sổ hoặc gỡ khỏi lệnh trước` : ''}
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- chỉ số sử dụng

type Reading = { id: number; asset_id: number; asset_code: string; asset_name: string; unit: string; reading_date: string; value: number; note: string | null; used: number | null };

function MetersTab() {
  const assets = useAssets();
  const [assetId, setAssetId] = useState<number | null>(null);
  const [rows, setRows] = useState<Reading[]>([]);
  const [loading, setLoading] = useState(false);
  const [v, setV] = useState({ asset_id: null as number | null, unit: '', reading_date: isoToday() as string | null, value: null as number | null, note: '' });
  function load() {
    setLoading(true);
    get<Reading[]>('/maintenance/meters', { assetId: assetId ?? undefined }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [assetId]);
  const units = useMemo(() => [...new Set(rows.filter((r) => !v.asset_id || r.asset_id === v.asset_id).map((r) => r.unit))], [rows, v.asset_id]);
  async function add() {
    try {
      await post('/maintenance/meters', { ...v, asset_id: v.asset_id ?? 0, value: v.value ?? 0, note: v.note.trim() || null });
      toast('Đã ghi chỉ số.');
      setV({ ...v, value: null, note: '' });
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  const columns = useMemo<Column<Reading>[]>(() => [
    { key: 'asset_code', title: 'Mã TS', width: 90 }, { key: 'asset_name', title: 'Tài sản', width: 200 }, { key: 'unit', title: 'Đơn vị đo', width: 90 },
    { key: 'reading_date', title: 'Ngày', type: 'date', width: 92 }, { key: 'value', title: 'Chỉ số', type: 'number', decimals: 2, width: 100 },
    { key: 'used', title: 'Sử dụng từ lần trước', type: 'number', decimals: 2, width: 120 }, { key: 'note', title: 'Ghi chú', width: 220 },
    { key: 'del', title: '', width: 40, render: (r) => can('maintenance.edit') ? <button className="icon-btn" title="Xoá số đọc" onClick={async () => {
      if (!(await confirmDialog(`Xoá chỉ số ${r.unit} ngày ${fmtDate(r.reading_date)} của ${r.asset_code}?`))) return;
      try { await del(`/maintenance/meters/${r.id}`); load(); } catch (e) { toast(errorText(e), 'error'); }
    }}><Trash2 size={14} /></button> : null },
  // eslint-disable-next-line react-hooks/exhaustive-deps
  ], []);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Tài sản <div style={{ width: 280 }}><Combo value={assetId ? String(assetId) : null} options={assetOpts(assets, assetId)} allowClear placeholder="Tất cả"
          dropdownWidth={420} onChange={(x) => setAssetId(x ? Number(x) : null)} /></div></label>
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      {can('maintenance.edit') && (
        <div className="toolbar" data-testid="mt-meter-form">
          <Gauge size={16} />
          <div style={{ width: 240 }}><Combo value={v.asset_id ? String(v.asset_id) : null} options={assetOpts(assets, v.asset_id)} placeholder="Tài sản" dropdownWidth={420}
            onChange={(x) => setV({ ...v, asset_id: x ? Number(x) : null })} /></div>
          <input className="inp" style={{ width: 120 }} list="mt-units" placeholder="Đơn vị đo" value={v.unit} maxLength={30} onChange={(e) => setV({ ...v, unit: e.target.value })} />
          <datalist id="mt-units">{units.map((u) => <option key={u} value={u} />)}</datalist>
          <div style={{ width: 120 }}><DateInput value={v.reading_date} onChange={(x) => setV({ ...v, reading_date: x })} /></div>
          <div style={{ width: 120 }}><MoneyInput value={v.value} decimals={2} placeholder="Chỉ số" onChange={(x) => setV({ ...v, value: x })} /></div>
          <input className="inp" style={{ width: 200 }} placeholder="Ghi chú" value={v.note} onChange={(e) => setV({ ...v, note: e.target.value })} />
          <button className="btn btn-primary btn-sm" onClick={add} data-testid="mt-meter-add"><Plus size={13} /> Ghi chỉ số</button>
        </div>
      )}
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} storageKey="maintenance-meters" exportName="Chi so su dung tai san"
        emptyText="Chưa ghi chỉ số sử dụng" />
    </>
  );
}

// ---------------------------------------------------------------- tổng hợp

type SummaryRow = { asset_id: number; asset_code: string; asset_name: string; asset_kind: string; done_count: number; open_count: number; routine_cost: number;
  major_cost: number; upgrade_cost: number; estimate: number; downtime_hours: number };

function SummaryTab() {
  const [from, setFrom] = useState<string | null>(`${isoToday().slice(0, 4)}-01-01`);
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<SummaryRow[]>([]);
  const [loading, setLoading] = useState(false);
  function load() {
    if (!from || !to) return;
    setLoading(true);
    get<SummaryRow[]>('/maintenance/summary', { from, to }).then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, [from, to]);
  const columns = useMemo<Column<SummaryRow>[]>(() => [
    { key: 'asset_code', title: 'Mã TS', width: 90 }, { key: 'asset_name', title: 'Tài sản', width: 220 },
    { key: 'asset_kind', title: 'Loại', width: 60, value: (r) => (r.asset_kind === 'fixed' ? 'TSCĐ' : 'CCDC') },
    { key: 'done_count', title: 'Lệnh xong', type: 'number', width: 76, total: true }, { key: 'open_count', title: 'Đang làm', type: 'number', width: 76, total: true },
    { key: 'routine_cost', title: 'Thường xuyên', type: 'money', width: 110, total: true }, { key: 'major_cost', title: 'Sửa chữa lớn', type: 'money', width: 110, total: true },
    { key: 'upgrade_cost', title: 'Nâng cấp', type: 'money', width: 110, total: true },
    { key: 'total', title: 'Tổng chi phí', type: 'money', width: 116, total: true, value: (r) => Number(r.routine_cost) + Number(r.major_cost) + Number(r.upgrade_cost) },
    { key: 'estimate', title: 'Dự kiến (lệnh xong)', type: 'money', width: 120, total: true },
    { key: 'downtime_hours', title: 'Dừng máy (giờ)', type: 'number', decimals: 2, width: 100, total: true },
  ], []);
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label></span>
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad"><Wrench size={13} /> Lệnh trong kỳ theo ngày hoàn thành (lệnh chưa xong theo ngày lập); chi phí là chi phí chốt lúc hoàn thành.</div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.asset_id} loading={loading} storageKey="maintenance-summary" exportName="Tong hop bao tri theo tai san"
        emptyText="Không có lệnh bảo trì trong kỳ" />
    </>
  );
}
