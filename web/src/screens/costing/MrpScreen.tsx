import { useEffect, useMemo, useState } from 'react';
import { CalendarClock, ClipboardList, Factory, FileText, GitBranch, Play, RefreshCw, Settings, Trash2, Truck } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { PlantFilter } from '../../lib/plants';
import { AdviceTab, MrpSettingsDialog, PeggingDialog, type Advice } from './MrpAdvice';
import '../../styles/plan.css';

// ================================================================ Hoạch định nhu cầu vật tư (MRP, 147)

type Bucket = 'day' | 'week' | 'month';
const BUCKET: Record<Bucket, string> = { day: 'Theo ngày', week: 'Gộp theo tuần', month: 'Gộp theo tháng' };
const KIND: Record<string, string> = {
  OH: 'Tồn kho', SO: 'Đơn bán', FC: 'Dự báo / kế hoạch', MO: 'Lệnh sản xuất', OUT: 'Xuất kho', DEP: 'NVL cho lệnh dự kiến',
  PO: 'Đơn mua', PR: 'Đề nghị mua', WIP: 'Đã hoàn thành chưa nhập kho', BY: 'Phụ phẩm lệnh sản xuất', BYP: 'Phụ phẩm lệnh dự kiến', SC: 'Lệnh gia công ngoài', TR: 'Điều chuyển giữa nhà máy', IN: 'Nhập kho', PLAN: 'Lệnh dự kiến', MPS: 'Kế hoạch sản xuất đã chốt',
};

type RunRow = { id: number; run_date: string; end_date: string; bucket: Bucket; note: string | null; created_at: string; created_by_name: string | null;
  planned: number; converted: number; late: number };
type Planned = {
  id: number; seq: number; item_id: number; item_code: string; item_name: string; unit: string; make: boolean; quantity: number; release_date: string;
  need_date: string; late: boolean; supplier_id: number | null; supplier_code: string | null; supplier_name: string | null; unit_price: number | null;
  lead_time_days: number; order_id: number | null; order_kind: string | null; order_no: string | null; production_order_id: number | null;
  production_order_code: string | null; plan_id: number | null; plan_name: string | null;
  plant_id: number | null; plant_code: string | null; source_plant_id: number | null; source_plant_code: string | null; transfer_id: number | null; transfer_no: string | null;
};
type MrpLine = { date: string; kind: string; source: string; demand: number; supply: number; balance: number; seq: number | null; idx?: number };
type ItemSum = { plant_id?: number | null; plant_code?: string | null; source_plant_code?: string | null; item_id: number; item_code: string; item_name: string; unit: string; make: boolean; level: number; on_hand: number; safety_stock: number;
  demand: number; supply: number; planned: number; ending: number; planned_count: number; substitutes?: string | null; lead_time_days: number; lines: MrpLine[] };
type RunDetail = { id: number; run_date: string; end_date: string; bucket: Bucket; note: string | null; created_at: string; created_by_name: string | null;
  items: ItemSum[]; warnings: string[]; orders: Planned[]; advices: Advice[]; options: { warehouse_ids: number[] | null; plant_id?: number | null; by_plant?: boolean; advice?: boolean; fence_days?: number | null } };
type Pick = { on: boolean; qty: number | null; price: number | null; supplier: number | null };
type Filter = 'open' | 'buy' | 'make' | 'move' | 'all';
const rowKey = (r: { item_id: number; plant_id?: number | null }) => `${r.item_id}-${r.plant_id ?? 0}`;
const supplyOf = (r: { make: boolean; source_plant_code?: string | null }) => (r.source_plant_code ? `Điều chuyển từ ${r.source_plant_code}` : r.make ? 'Sản xuất' : 'Mua');

const addDays = (iso: string, n: number) => {
  const d = new Date(iso + 'T00:00:00');
  d.setDate(d.getDate() + n);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};
const NONE: Advice[] = [];
const converted = (o: Planned) => o.order_id !== null || o.production_order_id !== null || o.transfer_id !== null;

export function MrpScreen() {
  const partners = useCatalog('partners');
  const warehouses = useCatalog('warehouses');
  const canEdit = can('voucher.edit');
  const [p, setP] = useState({
    date: isoToday() as string | null, to: addDays(isoToday(), 90) as string | null, bucket: 'day' as Bucket, warehouse: null as number | null, plant: null as number | null,
    safety: true, forecasts: true, consume: true, requests: true, byproducts: true,
  });
  const [runs, setRuns] = useState<RunRow[]>([]);
  const [run, setRun] = useState<RunDetail | null>(null);
  const [pick, setPick] = useState<Record<number, Pick>>({});
  const [filter, setFilter] = useState<Filter>('open');
  const [tab, setTab] = useState<'items' | 'timeline' | 'advice'>('items');
  const [settings, setSettings] = useState(false);
  const [peg, setPeg] = useState<{ kind: string; doc: number; title: string } | null>(null);
  const [selItem, setSelItem] = useState<string | null>(null);
  const [orderDate, setOrderDate] = useState<string | null>(isoToday());
  const [requester, setRequester] = useState<number | null>(null);
  /** Kho xuất NVL / kho nhập thành phẩm ghi vào lệnh sản xuất lập từ đây (phiếu Xuất NVL lấy theo lệnh). */
  const [moWh, setMoWh] = useState<{ out: number | null; into: number | null }>({ out: null, into: null });
  const [busy, setBusy] = useState(false);

  const supplierOpts = useMemo<ComboOption[]>(
    () => partners.filter((x) => x.is_active && x.is_supplier).map((x) => ({ value: String(x.id), code: x.code, label: x.name })), [partners]);
  const ownWh = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active && !w.is_subcontract).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const employeeOpts = useMemo<ComboOption[]>(
    () => partners.filter((x) => x.is_active && x.is_employee).map((x) => ({ value: String(x.id), code: x.code, label: x.name })), [partners]);

  const loadRuns = () => get<RunRow[]>('/mrp/runs').then(setRuns, (e) => toast(errorText(e), 'error'));
  /** keep: nạp lại cùng lần chạy (sau khi lập chứng từ) — giữ lựa chọn / số đã sửa của các dòng chưa lập. */
  function show(d: RunDetail, keep = false) {
    setRun(d);
    // Hoạch định riêng một kho: lệnh sản xuất lập ra ghi kho đó, để lần chạy sau còn tính vào kho.
    const one = d.options.warehouse_ids?.length === 1 && ownWh.some((w) => w.value === String(d.options.warehouse_ids![0])) ? d.options.warehouse_ids[0] : null;
    if (!keep) setMoWh({ out: one, into: one });
    setPick((prev) => Object.fromEntries(d.orders.map((o) => [o.id, keep && prev[o.id] && !converted(o) ? prev[o.id]
      : { on: false, qty: Number(o.quantity), price: o.unit_price === null ? null : Number(o.unit_price), supplier: o.supplier_id }])));
    setSelItem((s) => (s && d.items.some((i) => rowKey(i) === s) ? s : d.items[0] ? rowKey(d.items[0]) : null));
  }
  const open = (id: number, keep = false) => get<RunDetail>(`/mrp/runs/${id}`).then((d) => show(d, keep), (e) => toast(errorText(e), 'error'));
  useEffect(() => {
    get<RunRow[]>('/mrp/runs').then((r) => { setRuns(r); if (r[0]) void open(r[0].id); }, (e) => toast(errorText(e), 'error'));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  async function execute() {
    if (!p.date || !p.to) return toast('Nhập ngày tính và hết kỳ hoạch định.', 'error');
    setBusy(true);
    try {
      const d = await post<RunDetail>('/mrp/runs', {
        date: p.date, to: p.to, bucket: p.bucket, use_safety_stock: p.safety, include_forecasts: p.forecasts, consume_forecasts: p.consume,
        include_requests: p.requests, include_byproducts: p.byproducts, warehouse_ids: p.warehouse ? [p.warehouse] : null, plant_id: p.warehouse ? null : p.plant, note: null,
      });
      show(d);
      setFilter('open');
      await loadRuns();
      toast(`Đã chạy MRP: ${d.orders.length} lệnh dự kiến cho ${d.items.filter((i) => i.planned_count > 0).length} mặt hàng${d.advices.length ? `, ${d.advices.length} nhắc điều chỉnh` : ''}.`);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function removeRun() {
    if (!run || !(await confirmDialog(`Xoá lần chạy MRP #${run.id} (${fmtDate(run.run_date)})? Đơn / lệnh đã lập từ lần chạy này vẫn giữ nguyên.`, { danger: true }))) return;
    try {
      await del(`/mrp/runs/${run.id}`);
      setRun(null);
      const r = await get<RunRow[]>('/mrp/runs');
      setRuns(r);
      if (r[0]) await open(r[0].id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const orders = useMemo(() => (run?.orders ?? []).filter((o) =>
    filter === 'all' ? true : filter === 'open' ? !converted(o) : filter === 'move' ? !!o.source_plant_id : filter === 'buy' ? !o.make && !o.source_plant_id : o.make), [run, filter]);
  const set = (id: number, patch: Partial<Pick>) => setPick((x) => ({ ...x, [id]: { ...x[id], ...patch } }));
  const chosen = orders.filter((o) => pick[o.id]?.on && !converted(o));
  const chosenMake = chosen.filter((o) => o.make);
  const chosenBuy = chosen.filter((o) => !o.make && !o.source_plant_id);
  const chosenMove = chosen.filter((o) => o.source_plant_id);
  const nSup = new Set(chosenBuy.map((o) => pick[o.id].supplier)).size;
  const selectable = orders.filter((o) => !converted(o));
  const allOn = selectable.length > 0 && selectable.every((o) => pick[o.id]?.on);

  async function convert(kind: 'MO' | 'PO' | 'PR' | 'TR') {
    if (!run) return;
    const list = kind === 'MO' ? chosenMake : kind === 'TR' ? chosenMove : chosenBuy;
    if (list.length === 0) return;
    if (kind === 'PO') {
      const noSup = list.filter((o) => !pick[o.id].supplier).map((o) => o.item_code);
      if (noSup.length) return toast(`Chưa chọn nhà cung cấp cho: ${noSup.join(', ')}.`, 'error');
    }
    if (kind === 'PR' && !requester) return toast('Chọn người đề nghị (nhân viên) trước khi lập đề nghị mua.', 'error');
    const what = kind === 'TR' ? <>Lập lệnh điều chuyển cho <b>{list.length}</b> dòng (mỗi cặp nhà máy một lệnh)?</>
      : kind === 'MO' ? <>Lập <b>{list.length}</b> lệnh sản xuất (mỗi lệnh dự kiến một lệnh; ngày lệnh = ngày bắt đầu sản xuất)?
      {!moWh.out && <span className="muted"> Chưa chọn kho xuất NVL — phiếu Xuất NVL của lệnh phải chọn kho từng dòng.</span>}</>
      : kind === 'PO' ? <>Lập <b>{nSup}</b> đơn mua hàng cho {list.length} lệnh dự kiến (mỗi nhà cung cấp một đơn; ngày giao = ngày cần sớm nhất)?</>
        : <>Lập <b>một</b> đề nghị mua hàng gồm {list.length} lệnh dự kiến?</>;
    if (!(await confirmDialog(what, { title: 'Chuyển lệnh dự kiến', okText: 'Lập' }))) return;
    setBusy(true);
    try {
      const r = await post<{ kind: string; id: number; no: string }[]>(`/mrp/runs/${run.id}/convert`, {
        kind, order_date: orderDate, requester_id: kind === 'PR' ? requester : null,
        warehouse_id: kind === 'MO' ? moWh.out : null, finished_warehouse_id: kind === 'MO' ? moWh.into : null,
        lines: list.map((o) => ({ id: o.id, quantity: pick[o.id].qty, supplier_id: pick[o.id].supplier, unit_price: pick[o.id].price })),
      });
      toast(`Đã lập: ${r.map((x) => x.no).join(', ')}.`);
      await open(run.id, true);
      await loadRuns();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  function openDoc(o: Planned) {
    if (o.transfer_id) drillTo('inventory/plant-transfers', { open: o.transfer_id });
    else if (o.production_order_id) drillTo('costing/production-orders', { open: o.production_order_id });
    else if (o.order_kind === 'PR') drillTo('purchase/requests', { open: o.order_id });
    else if (o.order_id) drillTo('purchase/orders', { open: o.order_id });
  }

  const itemCols = useMemo<Column<ItemSum>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 220 },
    ...(run?.options.by_plant ? [{ key: 'plant_code', title: 'Nhà máy', width: 80 } as Column<ItemSum>] : []),
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'level', title: 'Cấp', type: 'number', width: 50 },
    { key: 'make', title: 'Cung ứng', width: run?.options.by_plant ? 160 : 90, value: supplyOf },
    { key: 'lead_time_days', title: 'Thời gian (ngày)', type: 'number', width: 90 },
    { key: 'on_hand', title: 'Tồn kho', type: 'number', decimals: 3, width: 100 },
    { key: 'safety_stock', title: 'Tồn an toàn', type: 'number', decimals: 3, width: 100 },
    { key: 'demand', title: 'Tổng nhu cầu', type: 'number', decimals: 3, width: 110 },
    { key: 'supply', title: 'Nguồn đã có', type: 'number', decimals: 3, width: 110 },
    { key: 'planned', title: 'Cần đặt / sản xuất thêm', type: 'number', decimals: 3, width: 140, cellClass: (r) => (r.planned > 0 ? 'text-err' : undefined) },
    { key: 'planned_count', title: 'Số lệnh dự kiến', type: 'number', width: 100 },
    { key: 'substitutes', title: 'Vật tư thay còn tồn', width: 220 },
    { key: 'ending', title: 'Tồn dự kiến cuối kỳ', type: 'number', decimals: 3, width: 130 },
  ], [run?.options.by_plant]);
  const lineCols = useMemo<Column<MrpLine>[]>(() => [
    { key: 'date', title: 'Ngày', type: 'date', width: 96 },
    { key: 'kind', title: 'Loại', width: 170, value: (r) => KIND[r.kind] ?? r.kind },
    { key: 'source', title: 'Chứng từ / nguồn', width: 340 },
    { key: 'demand', title: 'Nhu cầu', type: 'number', decimals: 3, width: 110 },
    { key: 'supply', title: 'Nhập / có thêm', type: 'number', decimals: 3, width: 110 },
    { key: 'balance', title: 'Tồn dự kiến', type: 'number', decimals: 3, width: 120, cellClass: (r) => (r.balance < 0 ? 'text-err' : undefined) },
  ], []);
  const item = run?.items.find((i) => rowKey(i) === selItem) ?? null;
  const timeline = useMemo(() => (item?.lines ?? []).map((l, idx) => ({ ...l, idx })), [item]);
  const total = chosenBuy.reduce((s, o) => s + (pick[o.id].qty ?? 0) * (pick[o.id].price ?? 0), 0);

  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <label className="tb-field">Ngày tính <DateInput value={p.date} onChange={(v) => setP({ ...p, date: v })} /></label>
        <label className="tb-field">Đến ngày <DateInput value={p.to} onChange={(v) => setP({ ...p, to: v })} /></label>
        <select className="inp tb-select" aria-label="Gộp kỳ" value={p.bucket} onChange={(e) => setP({ ...p, bucket: e.target.value as Bucket })}>
          {(Object.keys(BUCKET) as Bucket[]).map((b) => <option key={b} value={b}>{BUCKET[b]}</option>)}
        </select>
        <PlantFilter value={p.plant} onChange={(plant) => setP({ ...p, plant, warehouse: null })} />
        <select className="inp tb-select" aria-label="Kho hoạch định" title="Chọn một kho: chỉ tính tồn, đơn mua, đơn bán, lệnh sản xuất ghi kho đó" value={p.warehouse ?? ''} onChange={(e) => setP({ ...p, warehouse: e.target.value ? Number(e.target.value) : null })}>
          <option value="">Mọi kho</option>
          {warehouses.filter((w) => w.is_active && (!p.plant || w.plant_id === p.plant)).map((w) => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}
        </select>
        <label className="tb-field" title="Tồn tối thiểu của mặt hàng là tồn an toàn"><input type="checkbox" checked={p.safety} onChange={(e) => setP({ ...p, safety: e.target.checked })} /> Tồn an toàn</label>
        <label className="tb-field"><input type="checkbox" checked={p.forecasts} onChange={(e) => setP({ ...p, forecasts: e.target.checked })} /> Dự báo</label>
        <label className="tb-field" title="Dự báo được trừ bởi đơn bán cùng mặt hàng cùng tháng"><input type="checkbox" disabled={!p.forecasts} checked={p.consume} onChange={(e) => setP({ ...p, consume: e.target.checked })} /> Trừ đơn bán khỏi dự báo</label>
        <label className="tb-field" title="Đề nghị mua đang mở, phần chưa đặt mua, coi như nguồn sẽ về"><input type="checkbox" checked={p.requests} onChange={(e) => setP({ ...p, requests: e.target.checked })} /> Tính đề nghị mua</label>
        <label className="tb-field" title="Phụ phẩm, phế liệu thu hồi khai ở định mức, coi như nguồn về kho ngày xong lệnh"><input type="checkbox" data-testid="mrp-byproducts" checked={p.byproducts} onChange={(e) => setP({ ...p, byproducts: e.target.checked })} /> Tính phụ phẩm thu hồi</label>
        <button className="btn btn-primary" disabled={busy || !canEdit} onClick={execute}><Play size={14} /> Chạy MRP</button>
        <span className="toolbar-sep" />
        <select className="inp tb-select" aria-label="Lần chạy" value={run?.id ?? ''} onChange={(e) => e.target.value && void open(Number(e.target.value))}>
          {runs.length === 0 && <option value="">Chưa chạy lần nào</option>}
          {runs.map((r) => (
            <option key={r.id} value={r.id}>
              #{r.id} · {fmtDate(r.run_date)}–{fmtDate(r.end_date)} · {r.planned} lệnh dự kiến{r.converted ? `, đã lập ${r.converted}` : ''}
            </option>
          ))}
        </select>
        <button className="btn" disabled={!run} onClick={() => run && void open(run.id)} title="Tải lại"><RefreshCw size={14} /></button>
        <button className="btn" disabled={!run || !canEdit} onClick={removeRun}><Trash2 size={14} /> Xoá lần chạy</button>
        <button className="btn" onClick={() => drillTo('costing/mrp-forecasts', {})}><CalendarClock size={14} /> Dự báo, kế hoạch</button>
        {can('sys.admin') && <button className="btn" onClick={() => setSettings(true)} data-testid="mrp-settings-btn"><Settings size={14} /> Tuỳ chọn</button>}
      </div>
      <div className="split-top">
        <div className="from-inv-wrap">
          <div className="toolbar" style={{ borderBottom: 'none' }}>
            <div className="seg">
              {([['open', 'Chưa lập'], ['buy', 'Mua'], ['make', 'Sản xuất'], ...(run?.options.by_plant ? [['move', 'Điều chuyển']] : []), ['all', 'Tất cả']] as [Filter, string][]).map(([k, t]) => (
                <button key={k} className={filter === k ? 'on' : ''} onClick={() => setFilter(k)}>{t}</button>
              ))}
            </div>
            <label className="tb-field">Ngày lập <DateInput value={orderDate} onChange={setOrderDate} /></label>
            <span className="tb-field" style={{ width: 150 }} title="Kho xuất nguyên vật liệu của lệnh sản xuất">
              <Combo value={moWh.out ? String(moWh.out) : null} options={ownWh} placeholder="Kho xuất NVL" allowClear dropdownWidth={300}
                onChange={(v) => setMoWh({ ...moWh, out: v ? Number(v) : null })} />
            </span>
            <span className="tb-field" style={{ width: 150 }} title="Kho nhập thành phẩm của lệnh sản xuất">
              <Combo value={moWh.into ? String(moWh.into) : null} options={ownWh} placeholder="Kho nhập TP" allowClear dropdownWidth={300}
                onChange={(v) => setMoWh({ ...moWh, into: v ? Number(v) : null })} />
            </span>
            <button className="btn" disabled={busy || !canEdit || chosenMake.length === 0} onClick={() => convert('MO')}>
              <Factory size={14} /> Lập lệnh sản xuất{chosenMake.length ? ` (${chosenMake.length})` : ''}
            </button>
            {run?.options.by_plant && <button className="btn" disabled={busy || !canEdit || chosenMove.length === 0} onClick={() => convert('TR')} data-testid="mrp-transfer"><Truck size={14} /> Lập lệnh điều chuyển{chosenMove.length ? ` (${chosenMove.length})` : ''}</button>}
            <button className="btn" disabled={busy || !canEdit || chosenBuy.length === 0} onClick={() => convert('PO')}>
              <ClipboardList size={14} /> Lập đơn mua{chosenBuy.length ? ` (${nSup} NCC · ${fmtMoney(total)})` : ''}
            </button>
            <span className="tb-field" style={{ width: 230 }}>
              <Combo value={requester ? String(requester) : null} options={employeeOpts} placeholder="Người đề nghị" dropdownWidth={320}
                onChange={(v) => setRequester(v ? Number(v) : null)} />
            </span>
            <button className="btn" disabled={busy || !canEdit || chosenBuy.length === 0} onClick={() => convert('PR')}>
              <FileText size={14} /> Lập đề nghị mua
            </button>
          </div>
          {run && (
            <div className="muted small pad">
              Lần chạy #{run.id} lúc {new Date(run.created_at).toLocaleString('vi-VN')}{run.created_by_name ? ` · ${run.created_by_name}` : ''}: {run.options.warehouse_ids ? <b>riêng kho {run.options.warehouse_ids.map((id) => warehouses.find((w) => w.id === id)?.code ?? id).join(', ')}</b> : run.options.by_plant ? (run.options.plant_id ? <b>riêng một nhà máy</b> : <b>từng nhà máy</b>) : 'mọi kho'}, tồn tại ngày {fmtDate(run.run_date)},
              nhu cầu đến {fmtDate(run.end_date)} ({BUCKET[run.bucket].toLowerCase()}). Nhu cầu = đơn bán còn phải giao + dự báo + NVL còn phải xuất của lệnh sản xuất;
              nguồn = tồn kho + đơn mua còn phải nhận + đề nghị mua chưa đặt + thành phẩm còn phải làm. Ngày đặt / bắt đầu = ngày cần − thời gian mua / sản xuất.
              {run.warnings.map((w) => <div key={w} className="text-err">{w}</div>)}
            </div>
          )}
          <table className="plain-table">
            <thead><tr>
              <th style={{ width: 34 }}><input type="checkbox" aria-label="Chọn tất cả" checked={allOn} disabled={selectable.length === 0}
                onChange={(e) => setPick((x) => ({ ...x, ...Object.fromEntries(selectable.map((o) => [o.id, { ...x[o.id], on: e.target.checked }])) }))} /></th>
              <th>Loại</th><th>Mã hàng</th><th>Tên hàng</th><th>ĐVT</th><th className="num" style={{ width: 110 }}>Số lượng</th>
              <th>Đặt / bắt đầu SX</th><th>Ngày cần</th><th style={{ width: 230 }}>Nhà cung cấp</th><th className="num" style={{ width: 120 }}>Đơn giá</th>
              <th className="num">Thành tiền</th><th>Đã lập</th>
            </tr></thead>
            <tbody>
              {orders.map((o) => {
                const k = pick[o.id] ?? { on: false, qty: null, price: null, supplier: null };
                const done = converted(o);
                return (
                  <tr key={o.id} className={o.late && !done ? 'row-overdue' : ''} onClick={() => { setSelItem(rowKey(o)); setTab('timeline'); }}>
                    <td onClick={(e) => e.stopPropagation()}>
                      <input type="checkbox" aria-label={`Chọn ${o.item_code}`} disabled={done} checked={k.on && !done} onChange={(e) => set(o.id, { on: e.target.checked })} />
                    </td>
                    <td>{o.source_plant_code ? <span className="badge badge-warn">Điều chuyển</span> : o.make ? <span className="badge">Sản xuất</span> : <span className="badge badge-ok">Mua</span>}{o.plant_code && <div className="muted small">{o.source_plant_code ? `${o.source_plant_code} → ` : ''}{o.plant_code}</div>}</td>
                    <td>{o.item_code}</td><td>{o.item_name}{o.plan_id !== null && <div className="muted small">theo kế hoạch sản xuất {o.plan_name}</div>}{run?.items.find((i) => i.item_id === o.item_id)?.substitutes && <div className="muted small">có vật tư thay: {run.items.find((i) => i.item_id === o.item_id)!.substitutes}</div>}</td><td>{o.unit}</td>
                    <td onClick={(e) => e.stopPropagation()}>
                      {done ? <div className="num">{fmtMoney(o.quantity, 3)}</div> : <MoneyInput value={k.qty} decimals={3} onChange={(v) => set(o.id, { qty: v, on: (v ?? 0) > 0 })} />}
                    </td>
                    <td className={o.late ? 'text-err' : undefined}>{fmtDate(o.release_date)}{o.late ? ' (trễ)' : ''}</td>
                    <td>{fmtDate(o.need_date)} <button type="button" className="btn btn-sm" title="Phục vụ đơn bán nào" aria-label={`Phục vụ đơn bán nào: ${o.item_code}`}
                      onClick={(e) => { e.stopPropagation(); setPeg({ kind: 'PLAN', doc: o.seq, title: `${o.source_plant_code ? 'điều chuyển' : o.make ? 'sản xuất' : 'mua'} dự kiến ${o.item_code}, ${fmtMoney(o.quantity, 3)} ${o.unit}` }); }}><GitBranch size={12} /></button></td>
                    <td onClick={(e) => e.stopPropagation()}>
                      {o.make || o.source_plant_id ? <span className="muted">—</span> : done ? (o.supplier_name ?? '')
                        : <Combo value={k.supplier ? String(k.supplier) : null} options={supplierOpts} dropdownWidth={380} onChange={(v) => set(o.id, { supplier: v ? Number(v) : null })} />}
                    </td>
                    <td onClick={(e) => e.stopPropagation()}>
                      {o.make || o.source_plant_id ? null : done ? <div className="num">{fmtMoney(o.unit_price ?? 0)}</div>
                        : <MoneyInput value={k.price} decimals={2} onChange={(v) => set(o.id, { price: v })} />}
                    </td>
                    <td className="num">{o.make || o.source_plant_id ? '' : fmtMoney((done ? Number(o.quantity) : k.qty ?? 0) * (done ? Number(o.unit_price ?? 0) : k.price ?? 0))}</td>
                    <td>
                      {o.production_order_code || o.order_no || o.transfer_no
                        ? <span className="link" onClick={(e) => { e.stopPropagation(); openDoc(o); }}>
                          {o.production_order_code ?? o.transfer_no ?? o.order_no}{o.order_kind === 'PR' ? ' (đề nghị)' : ''}
                        </span>
                        : null}
                    </td>
                  </tr>
                );
              })}
              {orders.length === 0 && <tr><td colSpan={12} className="muted center pad">
                {run ? (filter === 'open' ? 'Không còn lệnh dự kiến chưa lập — nhu cầu đã đủ nguồn.' : 'Không có lệnh dự kiến.') : 'Bấm "Chạy MRP" để hoạch định.'}
              </td></tr>}
            </tbody>
          </table>
        </div>
      </div>
      <div className="split-bottom">
        <div className="panel-tabs">
          <button className={'tab' + (tab === 'items' ? ' on' : '')} onClick={() => setTab('items')}>Tổng hợp theo mặt hàng ({run?.items.length ?? 0})</button>
          <button className={'tab' + (tab === 'timeline' ? ' on' : '')} onClick={() => setTab('timeline')}>
            Diễn biến tồn dự kiến {item ? `— ${item.item_code} ${item.item_name}` : ''}
          </button>
          <button className={'tab' + (tab === 'advice' ? ' on' : '')} onClick={() => setTab('advice')} data-testid="mrp-tab-advice">
            Nhắc điều chỉnh{run?.advices.length ? ` (${run.advices.filter((a) => !a.applied_at).length})` : ''}
          </button>
        </div>
        {tab === 'items' && <DataGrid rows={run?.items ?? []} columns={itemCols} rowKey={rowKey} selectedKey={selItem}
          onSelect={(r) => r && setSelItem(rowKey(r))} onOpen={(r) => { setSelItem(rowKey(r)); setTab('timeline'); }}
          storageKey="costing/mrp/items" exportName={`MRP ${run ? `#${run.id}` : ''}`} emptyText="Chưa có kết quả" />}
        {tab === 'timeline' && <DataGrid rows={timeline} columns={lineCols} rowKey={(r) => r.idx ?? 0}
          storageKey="costing/mrp/lines" exportName={`MRP dien bien ${item?.item_code ?? ''}`} emptyText="Chọn một mặt hàng" />}
        {tab === 'advice' && <AdviceTab runId={run?.id ?? null} rows={run?.advices ?? NONE} enabled={!!run?.options.advice} onApplied={() => run && void open(run.id, true)}
          onPeg={(a) => setPeg({ kind: a.doc_kind, doc: a.doc_id, title: a.doc_no ?? '' })} />}
      </div>
      {settings && <MrpSettingsDialog onClose={() => setSettings(false)} />}
      {peg && <PeggingDialog {...peg} runId={run?.id} onClose={() => setPeg(null)} />}
    </div>
  );
}
