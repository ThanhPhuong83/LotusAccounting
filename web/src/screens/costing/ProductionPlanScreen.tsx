import { useEffect, useMemo, useRef, useState } from 'react';
import { Ban, Check, CornerUpLeft, Factory, FileSpreadsheet, ListChecks, Pencil, Plus, RefreshCw, Save, Trash2, Undo2, Wand2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Dialog, Empty, promptText, toast } from '../../components/ui';
import { del, errorText, exportXlsx, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoMonthEnd, isoToday } from '../../lib/format';
import { can, getSession } from '../../lib/session';
import { usePlants } from '../../lib/plants';
import '../../styles/plan.css';

// ================================================================ Kế hoạch sản xuất tổng thể (267)

type VStatus = 'draft' | 'pending' | 'active' | 'replaced';
type PlanRow = { id: number; name: string; from_date: string; to_date: string; bucket: 'week' | 'month'; warehouse_code: string | null; plant_code: string | null; active_no: number | null; draft_no: number | null; draft_status: VStatus | null;
  status: 'stopped' | VStatus; items: number };
type Cell = { quantity: number; ordered: number; completed: number; to_order: number; before: number | null; opening: number | null; demand: number | null; supply: number | null; ending: number | null };
type Flow = { date: string; kind: string; source: string; demand: number; supply: number };
type Item = { item_id: number; item_code: string; item_name: string; unit: string; min_order_qty: number; order_multiple: number; on_hand: number | null; min_stock: number | null; cells: Cell[]; flows: Flow[] };
type Part = { kind: 'plan' | 'other' | 'mrp' | 'order'; item_code: string; item_name: string; ref: string | null; quantity: number; hours: number };
type Center = { id: number; code: string; name: string; cells: ({ capacity: number; load: number; over: boolean; parts: Part[] } | null)[] };
type PlanOrder = { item_id: number; period: string; id: number; code: string; status: string; order_date: string; due_date: string | null; quantity: number; completed: number };
type Grid = { calc_date: string; periods: { start: string; end: string; past: boolean }[]; items: Item[]; centers: Center[]; warnings: string[]; orders: PlanOrder[] };
type Version = { id: number; version_no: number; status: VStatus; reason: string | null; reject_note: string | null; created_by: number | null; created_by_name: string | null; created_at: string; approved_by_name: string | null; approved_at: string | null };
type Plan = { id: number; name: string; from_date: string; to_date: string; bucket: 'week' | 'month'; warehouse_id: number | null; plant_id: number | null; stopped_at: string | null; stop_reason: string | null; approval: boolean; version_no: number; status: VStatus;
  versions: Version[]; grid: Grid };
type Cand = { id: number; code: string; name: string; unit: string; demand: number; short_qty: number };
type Tab = 'load' | 'detail' | 'progress' | 'versions';

const VSTATUS: Record<VStatus | 'stopped', string> = { draft: 'Đang soạn', pending: 'Chờ duyệt', active: 'Đang dùng', replaced: 'Bản cũ', stopped: 'Ngừng dùng' };
const BADGE: Record<VStatus | 'stopped', string> = { draft: 'badge', pending: 'badge badge-warn', active: 'badge badge-ok', replaced: 'badge', stopped: 'badge badge-err' };
const KIND: Record<string, string> = { SO: 'Đơn bán', FC: 'Dự báo', MO: 'Lệnh sản xuất', OUT: 'Xuất kho', DEP: 'Vật tư cho kế hoạch, lệnh dự kiến', PO: 'Đơn mua', PR: 'Đề nghị mua', TR: 'Điều chuyển giữa nhà máy', BY: 'Phụ phẩm lệnh sản xuất', BYP: 'Phụ phẩm lệnh dự kiến', WIP: 'Đã hoàn thành chưa nhập kho', SC: 'Gia công ngoài', IN: 'Nhập kho' };
const PART: Record<Part['kind'], string> = { plan: 'Kế hoạch này', other: 'Kế hoạch khác', mrp: 'Ngoài kế hoạch, phần mềm dự tính', order: 'Lệnh đang có' };
const OSTATUS: Record<string, string> = { open: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };
const q = (v: number | null | undefined) => (v === null || v === undefined ? '' : fmtMoney(v, 3));
const h = (v: number) => fmtMoney(v, 2);
const day = (v: string) => v.slice(0, 10);
const dm = (v: string) => `${v.slice(8, 10)}/${v.slice(5, 7)}`;
const label = (p: { start: string; end: string }, bucket: string) => (bucket === 'month' ? `Tháng ${p.start.slice(5, 7)}/${p.start.slice(0, 4)}` : `${dm(p.start)} – ${dm(p.end)}`);
const addDays = (iso: string, n: number) => {
  const d = new Date(iso + 'T00:00:00');
  d.setDate(d.getDate() + n);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};
const cellsOf = (g: Grid) => g.items.flatMap((i) => i.cells.map((c, k) => ({ item_id: i.item_id, period: g.periods[k].start, quantity: Number(c.quantity) })));
/** Màu ô tồn cuối: âm đỏ, dưới tồn tối thiểu vàng. */
const endClass = (i: Item, c: Cell) => (c.ending === null ? '' : c.ending < 0 ? ' pp-neg' : c.ending < (i.min_stock ?? 0) ? ' pp-low' : '');

export function ProductionPlanScreen() {
  const warehouses = useCatalog('warehouses');
  const canEdit = can('voucher.edit');
  const me = getSession()?.user.id;
  const [list, setList] = useState<{ approval: boolean; plans: PlanRow[] }>({ approval: false, plans: [] });
  const [plan, setPlan] = useState<Plan | null>(null);
  const [grid, setGrid] = useState<Grid | null>(null);
  const [name, setName] = useState('');
  const [dirty, setDirty] = useState(false);
  const [compact, setCompact] = useState(false);
  const [busy, setBusy] = useState(false);
  const [tab, setTab] = useState<Tab>('load');
  const [sel, setSel] = useState<{ item: number; k: number } | null>(null);
  const [loadCell, setLoadCell] = useState<{ c: number; k: number } | null>(null);
  const [picked, setPicked] = useState<Record<string, boolean>>({});
  const [dlg, setDlg] = useState<'new' | 'items' | 'orders' | null>(null);
  /** Lần tính lại mới nhất; kết quả của lần cũ về muộn thì bỏ. */
  const seq = useRef(0);
  const timer = useRef<number | undefined>(undefined);

  const draft = plan?.status === 'draft';
  const editable = draft && canEdit;
  const current = plan?.status === 'active' && !plan.stopped_at;
  const version = plan?.versions.find((v) => v.version_no === plan.version_no);
  const hasDraft = !!plan?.versions.some((v) => v.status === 'draft' || v.status === 'pending');

  const loadList = () => get<{ approval: boolean; plans: PlanRow[] }>('/production-plans').then((r) => { setList(r); return r; });
  async function open(id: number, v?: number) {
    window.clearTimeout(timer.current);
    seq.current++;
    const d = await get<Plan>(`/production-plans/${id}`, v ? { version: v } : undefined);
    setPlan(d); setGrid(d.grid); setName(d.name); setDirty(false); setPicked({});
    setSel((s) => (s && d.grid.items.some((i) => i.item_id === s.item) && s.k < d.grid.periods.length ? s : null));
    setLoadCell(null);
  }
  const fail = (e: unknown) => toast(errorText(e), 'error');
  useEffect(() => {
    loadList().then((r) => { const p = r.plans.find((x) => x.status !== 'stopped') ?? r.plans[0]; if (p) void open(p.id).catch(fail); }, fail);
    return () => window.clearTimeout(timer.current);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const leave = async () => !dirty || (await confirmDialog('Kế hoạch đang sửa chưa lưu. Bỏ các số vừa sửa?', { okText: 'Bỏ', danger: true }));

  async function act(work: () => Promise<unknown>, msg: string, reopen = true) {
    setBusy(true);
    try {
      await work();
      toast(msg);
      await loadList();
      if (reopen && plan) await open(plan.id);
    } catch (e) { fail(e); } finally { setBusy(false); }
  }

  // ---------------- sửa số
  async function preview(items: number[], cells: ReturnType<typeof cellsOf>, suggest: number[] = []) {
    if (!plan) return;
    const n = ++seq.current;
    try {
      const g = await post<Grid>(`/production-plans/${plan.id}/preview`, { item_ids: items, cells, suggest });
      if (n === seq.current) setGrid(g);
    } catch (e) { if (n === seq.current) fail(e); }
  }
  function edit(item: number, k: number, v: number | null) {
    if (!grid) return;
    const g = { ...grid, items: grid.items.map((i) => (i.item_id === item ? { ...i, cells: i.cells.map((c, j) => (j === k ? { ...c, quantity: v ?? 0 } : c)) } : i)) };
    setGrid(g); setDirty(true);
    seq.current++;
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => void preview(g.items.map((i) => i.item_id), cellsOf(g)), 450);
  }
  async function suggest(ids: number[]) {
    if (!grid) return;
    window.clearTimeout(timer.current);
    setDirty(true);
    await preview(grid.items.map((i) => i.item_id), cellsOf(grid), ids);
  }
  async function changeItems(ids: number[]) {
    if (!grid) return;
    const had = new Set(grid.items.map((i) => i.item_id));
    setDlg(null); setDirty(true); setSel(null);
    await preview(ids, cellsOf(grid).filter((c) => ids.includes(c.item_id)), ids.filter((i) => !had.has(i)));
  }
  const saveBody = () => ({ name, item_ids: grid!.items.map((i) => i.item_id), cells: cellsOf(grid!) });
  const save = () => act(() => put(`/production-plans/${plan!.id}`, saveBody()), 'Đã lưu kế hoạch.');

  // ---------------- chốt, bản mới
  async function finalize() {
    if (!plan || !grid) return;
    const neg = grid.items.filter((i) => i.cells.some((c) => (c.ending ?? 0) < 0)).map((i) => i.item_code);
    const over = grid.centers.filter((c) => c.cells.some((x) => x?.over)).map((c) => c.code);
    const ok = await confirmDialog(<>
      {list.approval ? 'Gửi kế hoạch cho người có quyền duyệt?' : <>Chốt kế hoạch? Hoạch định vật tư sẽ lấy đúng số này. Sửa sau khi chốt phải lập bản mới.</>}
      {neg.length > 0 && <div className="text-err" style={{ marginTop: 8 }}>Còn kỳ thiếu hàng (tồn cuối âm): {neg.join(', ')}.</div>}
      {over.length > 0 && <div className="text-err" style={{ marginTop: 8 }}>Còn kỳ quá tải: {over.join(', ')}.</div>}
    </>, { title: list.approval ? 'Gửi duyệt' : 'Chốt kế hoạch', okText: list.approval ? 'Gửi duyệt' : 'Chốt' });
    if (!ok) return;
    await act(async () => {
      if (dirty) await put(`/production-plans/${plan.id}`, saveBody());
      await post(`/production-plans/${plan.id}/finalize`, {});
    }, list.approval ? 'Đã gửi duyệt.' : 'Đã chốt kế hoạch.');
  }
  async function note(title: string, message: string, lab: string, path: string, msg: string) {
    const t = await promptText(message, { title, label: lab, okText: title, maxLength: 500 });
    if (t) await act(() => post(`/production-plans/${plan!.id}/${path}`, { note: t }), msg);
  }
  async function remove() {
    if (!plan) return;
    const first = plan.versions.length === 1;
    if (!(await confirmDialog(first ? `Xoá kế hoạch "${plan.name}"?` : `Bỏ bản ${plan.version_no} đang soạn? Bản đang dùng giữ nguyên.`, { danger: true, okText: 'Xoá' }))) return;
    if (!first) return act(() => del(`/production-plans/${plan.id}`), 'Đã bỏ bản đang soạn.');
    setBusy(true);
    try {
      await del(`/production-plans/${plan.id}`);
      setPlan(null); setGrid(null); setDirty(false);
      const r = await loadList();
      if (r.plans[0]) await open(r.plans[0].id);
    } catch (e) { fail(e); } finally { setBusy(false); }
  }

  // ---------------- ra lệnh
  const key = (item: number, k: number) => `${item}-${k}`;
  const chosen = useMemo(() => (!grid || !current ? [] : grid.items.flatMap((i) => i.cells.map((c, k) => ({ i, c, k })).filter((x) => picked[key(i.item_id, x.k)] && Number(x.c.to_order) > 0))), [grid, picked, current]);
  function pickPeriod(k: number) {
    if (!grid) return;
    const ids = grid.items.filter((i) => Number(i.cells[k].to_order) > 0).map((i) => key(i.item_id, k));
    const on = !ids.every((x) => picked[x]);
    setPicked({ ...picked, ...Object.fromEntries(ids.map((x) => [x, on])) });
  }

  async function toExcel() {
    if (!plan || !grid) return;
    const rows: unknown[][] = [];
    const line = (i: Item, t: string, f: (c: Cell) => number | null) => rows.push([i.item_code, i.item_name, i.unit, t, ...i.cells.map(f)]);
    for (const i of grid.items) {
      line(i, 'Tồn đầu', (c) => c.opening); line(i, 'Nhu cầu', (c) => c.demand); line(i, 'Đang làm, sắp về', (c) => c.supply); line(i, 'Kế hoạch sản xuất', (c) => c.quantity);
      line(i, 'Đã ra lệnh', (c) => c.ordered); line(i, 'Đã hoàn thành', (c) => c.completed); line(i, 'Tồn cuối', (c) => c.ending);
    }
    for (const c of grid.centers) {
      rows.push([c.code, c.name, 'Giờ', 'Giờ cần', ...c.cells.map((x) => x?.load ?? null)]);
      rows.push([c.code, c.name, 'Giờ', 'Giờ có', ...c.cells.map((x) => x?.capacity ?? null)]);
    }
    try {
      await exportXlsx(`Ke hoach san xuat ${plan.name}`, 'KẾ HOẠCH SẢN XUẤT', [{ title: 'Mã hàng', width: 14 }, { title: 'Tên hàng', width: 30 }, { title: 'ĐVT', width: 8 }, { title: 'Chỉ tiêu', width: 20 },
        ...grid.periods.map((p) => ({ title: label(p, plan.bucket), type: 'number', width: 14 }))], rows, null, `${plan.name}, bản ${plan.version_no} (${VSTATUS[plan.status].toLowerCase()}), tính ngày ${fmtDate(grid.calc_date)}`);
    } catch (e) { fail(e); }
  }

  // ---------------- bảng dưới
  const selItem = grid?.items.find((i) => i.item_id === sel?.item) ?? null;
  const flowRows = useMemo(() => {
    if (!grid || !selItem || !sel) return [];
    const p = grid.periods[sel.k];
    // Nhu cầu, nguồn trước ngày đầu kỳ đầu tiên nằm trong tồn đầu của kỳ đó.
    return selItem.flows.filter((f) => day(f.date) <= day(p.end) && (day(f.date) >= day(p.start) || sel.k === grid.periods.findIndex((x) => !x.past))).map((f, n) => ({ ...f, n }));
  }, [grid, selItem, sel]);
  const flowCols = useMemo<Column<Flow & { n: number }>[]>(() => [
    { key: 'kind', title: 'Loại', width: 210, value: (r) => KIND[r.kind] ?? r.kind }, { key: 'source', title: 'Chứng từ, nguồn', width: 380 },
    { key: 'demand', title: 'Nhu cầu', type: 'number', decimals: 3, width: 120 }, { key: 'supply', title: 'Có thêm', type: 'number', decimals: 3, width: 120 },
  ], []);
  type Prog = { key: string; item_code: string; item_name: string; unit: string; period: string; plan: number; ordered: number; completed: number; left: number; rate: number | null };
  const progress = useMemo<Prog[]>(() => (grid?.items ?? []).flatMap((i) => i.cells.map((c, k) => ({ c, k })).filter(({ c }) => Number(c.quantity) > 0 || Number(c.ordered) > 0).map(({ c, k }) => ({
    key: key(i.item_id, k), item_code: i.item_code, item_name: i.item_name, unit: i.unit, period: label(grid!.periods[k], plan?.bucket ?? 'week'), plan: Number(c.quantity), ordered: Number(c.ordered), completed: Number(c.completed),
    left: Math.max(0, Number(c.quantity) - Number(c.completed)), rate: Number(c.quantity) > 0 ? Math.round((Number(c.completed) * 1000) / Number(c.quantity)) / 10 : null,
  }))), [grid, plan?.bucket]);
  const progCols = useMemo<Column<Prog>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 100 }, { key: 'item_name', title: 'Tên hàng', width: 220 }, { key: 'unit', title: 'ĐVT', width: 60 }, { key: 'period', title: 'Kỳ', width: 120 },
    { key: 'plan', title: 'Kế hoạch', type: 'number', decimals: 3, width: 110 }, { key: 'ordered', title: 'Đã ra lệnh', type: 'number', decimals: 3, width: 110 },
    { key: 'completed', title: 'Đã hoàn thành', type: 'number', decimals: 3, width: 120 }, { key: 'left', title: 'Còn thiếu', type: 'number', decimals: 3, width: 110 }, { key: 'rate', title: 'Tỷ lệ đạt %', type: 'number', decimals: 1, width: 96 },
  ], []);
  const lc = loadCell && grid ? grid.centers[loadCell.c]?.cells[loadCell.k] : null;
  const orderRows = (grid?.orders ?? []).filter((o) => !sel || (o.item_id === sel.item && day(o.period) === day(grid!.periods[sel.k].start)));

  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <select className="inp tb-select" style={{ maxWidth: 380 }} aria-label="Kế hoạch" value={plan?.id ?? ''} data-testid="pp-plan" onChange={async (e) => { const id = Number(e.target.value); if (await leave()) await open(id).catch(fail); }}>
          {list.plans.length === 0 && <option value="">Chưa có kế hoạch</option>}
          {list.plans.map((p) => <option key={p.id} value={p.id}>{p.name} · {dm(p.from_date)}–{fmtDate(p.to_date)}{p.plant_code ? ` · ${p.plant_code}` : ''}{p.warehouse_code ? ` · kho ${p.warehouse_code}` : ''} · {VSTATUS[p.status].toLowerCase()}</option>)}
        </select>
        <button className={'btn' + (plan ? '' : ' btn-primary')} disabled={!canEdit} onClick={async () => { if (await leave()) setDlg('new'); }} data-testid="pp-new"><Plus size={14} /> Lập kế hoạch</button>
        {plan && <>
          <span className="toolbar-sep" />
          <select className="inp tb-select" aria-label="Bản" value={plan.version_no} data-testid="pp-version" onChange={async (e) => { const v = Number(e.target.value); if (await leave()) await open(plan.id, v).catch(fail); }}>
            {plan.versions.map((v) => <option key={v.id} value={v.version_no}>Bản {v.version_no} · {VSTATUS[v.status].toLowerCase()}</option>)}
          </select>
          <span className={BADGE[plan.stopped_at ? 'stopped' : plan.status]} data-testid="pp-status">{VSTATUS[plan.stopped_at ? 'stopped' : plan.status]}</span>
          {draft && <>
            <button className="btn" disabled={!editable || busy || !dirty && name === plan.name} onClick={save} data-testid="pp-save"><Save size={14} /> Lưu</button>
            <button className="btn" disabled={!editable || busy} onClick={() => setDlg('items')} data-testid="pp-items"><ListChecks size={14} /> Chọn mặt hàng</button>
            <button className="btn" disabled={!editable || busy} title="Tính lại số đề xuất cho mọi mặt hàng, thay số đang nhập" data-testid="pp-suggest"
              onClick={async () => { if (grid && await confirmDialog('Thay số của mọi mặt hàng bằng số phần mềm đề xuất?', { okText: 'Thay' })) await suggest(grid.items.map((i) => i.item_id)); }}><Wand2 size={14} /> Đề xuất lại</button>
            <button className="btn btn-primary" disabled={!editable || busy} onClick={finalize} data-testid="pp-finalize"><Check size={14} /> {list.approval ? 'Gửi duyệt' : 'Chốt kế hoạch'}</button>
            <button className="btn" disabled={!editable || busy} onClick={remove} data-testid="pp-delete"><Trash2 size={14} /> Xoá</button>
          </>}
          {plan.status === 'pending' && <>
            {can('plan.approve') && <button className="btn btn-primary" disabled={busy || version?.created_by === me} title={version?.created_by === me ? 'Người lập không tự duyệt' : undefined} data-testid="pp-approve"
              onClick={() => act(() => post(`/production-plans/${plan.id}/approve`, {}), 'Đã duyệt kế hoạch.')}><Check size={14} /> Duyệt</button>}
            {can('plan.approve') && <button className="btn" disabled={busy} data-testid="pp-reject" onClick={() => note('Trả lại', 'Trả kế hoạch cho người lập sửa?', 'Lý do trả lại', 'reject', 'Đã trả lại.')}><CornerUpLeft size={14} /> Trả lại</button>}
            <button className="btn" disabled={busy || !canEdit} onClick={() => act(() => post(`/production-plans/${plan.id}/recall`, {}), 'Đã rút lại, sửa tiếp được.')} data-testid="pp-recall"><Undo2 size={14} /> Rút lại</button>
          </>}
          {current && <>
            <button className="btn btn-primary" disabled={!canEdit || busy || chosen.length === 0} onClick={() => setDlg('orders')} data-testid="pp-orders"><Factory size={14} /> Ra lệnh sản xuất{chosen.length ? ` (${chosen.length})` : ''}</button>
            {!hasDraft && <button className="btn" disabled={!canEdit || busy} data-testid="pp-revise" onClick={() => note('Sửa kế hoạch', 'Lập bản mới từ bản đang dùng. Bản đang dùng vẫn có hiệu lực đến khi bản mới được chốt.', 'Lý do sửa', 'revise', 'Đã lập bản mới.')}><Pencil size={14} /> Sửa kế hoạch</button>}
            <button className="btn" disabled={!canEdit || busy} data-testid="pp-stop" onClick={() => note('Ngừng dùng', 'Hoạch định vật tư sẽ không lấy số của kế hoạch này nữa. Lệnh đã lập giữ nguyên.', 'Lý do ngừng', 'stop', 'Đã ngừng dùng kế hoạch.')}><Ban size={14} /> Ngừng dùng</button>
          </>}
          {plan.stopped_at && !hasDraft && plan.status === 'active' && <button className="btn" disabled={!canEdit || busy} onClick={() => note('Sửa kế hoạch', 'Lập bản mới để dùng lại kế hoạch này.', 'Lý do', 'revise', 'Đã lập bản mới.')}><Pencil size={14} /> Lập bản mới để dùng lại</button>}
          <span className="toolbar-sep" />
          <button className="btn" onClick={toExcel} data-testid="pp-excel"><FileSpreadsheet size={14} /> Excel</button>
          <button className="btn" onClick={async () => { if (await leave()) await open(plan.id, plan.version_no).catch(fail); }} title="Tải lại"><RefreshCw size={14} /></button>
        </>}
        {can('sys.admin') && (
          <label className="tb-field" title="Bật: kế hoạch chốt xong phải có người khác có quyền Duyệt kế hoạch sản xuất duyệt mới dùng">
            <input type="checkbox" checked={list.approval} data-testid="pp-approval" onChange={(e) => { const on = e.target.checked; void act(() => put('/production-plans/settings', { approval: on }), on ? 'Từ nay kế hoạch phải duyệt.' : 'Kế hoạch chốt xong dùng ngay.', false); }} /> Phải duyệt
          </label>
        )}
      </div>

      {!plan || !grid ? <Empty text="Chưa có kế hoạch sản xuất. Bấm Lập kế hoạch để bắt đầu." /> : <>
        <div className="split-top">
          <div className="toolbar" style={{ borderBottom: 'none' }}>
            {editable ? <input className="inp" style={{ width: 260 }} value={name} maxLength={200} aria-label="Tên kế hoạch" onChange={(e) => { setName(e.target.value); setDirty(true); }} data-testid="pp-name" /> : <b>{plan.name}</b>}
            <span className="muted small">{fmtDate(plan.from_date)} – {fmtDate(plan.to_date)}, theo {plan.bucket === 'week' ? 'tuần' : 'tháng'}, {plan.warehouse_id ? `kho ${warehouses.find((w) => w.id === plan.warehouse_id)?.code ?? ''}` : 'mọi kho'}. Tồn tính ngày {fmtDate(grid.calc_date)}.</span>
            <span className="grow" />
            <div className="seg"><button className={compact ? '' : 'on'} onClick={() => setCompact(false)}>Đầy đủ</button><button className={compact ? 'on' : ''} onClick={() => setCompact(true)} data-testid="pp-compact">Gọn</button></div>
          </div>
          {(version?.reject_note && draft || plan.stopped_at || grid.warnings.length > 0) && <div className="small pad" data-testid="pp-warn">
            {version?.reject_note && draft && <div className="text-err">Bị trả lại: {version.reject_note}</div>}
            {plan.stopped_at && <div className="text-err">Ngừng dùng từ {fmtDateTime(plan.stopped_at)}: {plan.stop_reason}</div>}
            {grid.warnings.map((w) => <div key={w} className="text-warn">{w}</div>)}
          </div>}
          <div className="pp-wrap">
            <table className="pp-table" data-testid="pp-grid">
              <thead><tr><th className="pp-fix">Mặt hàng</th><th className="pp-fix2">Chỉ tiêu</th>
                {grid.periods.map((p, k) => <th key={p.start} className={'num' + (p.past ? ' pp-past' : '')}>{label(p, plan.bucket)}
                  {current && grid.items.some((i) => Number(i.cells[k].to_order) > 0) && <input type="checkbox" style={{ marginLeft: 6 }} title="Chọn mọi ô chưa ra lệnh của kỳ" data-testid={`pp-pick-${k}`}
                    checked={grid.items.filter((i) => Number(i.cells[k].to_order) > 0).every((i) => picked[key(i.item_id, k)])} onChange={() => pickPeriod(k)} />}</th>)}</tr></thead>
              {grid.items.map((i) => {
                const rows: { t: string; f: (c: Cell) => number | null; cls?: (c: Cell) => string }[] = compact ? [] : [
                  { t: 'Tồn đầu', f: (c) => c.opening }, { t: 'Nhu cầu', f: (c) => c.demand }, { t: 'Đang làm, sắp về', f: (c) => c.supply }];
                const cell = (k: number, extra = '') => ({ className: 'num' + (grid.periods[k].past ? ' pp-past' : '') + (sel?.item === i.item_id && sel.k === k ? ' pp-sel' : '') + extra, onClick: () => setSel({ item: i.item_id, k }) });
                const span = rows.length + 2 + (compact ? 0 : 1);
                const head = (
                  <td className="pp-fix pp-item" rowSpan={span}>
                    <b>{i.item_code}</b> <span className="muted">{i.unit}</span><div>{i.item_name}</div>
                    <div className="muted small">{i.on_hand !== null && <>Tồn {q(i.on_hand)}</>}{Number(i.min_stock) > 0 && <>, tối thiểu {q(i.min_stock)}</>}{Number(i.min_order_qty) > 0 && <>, mỗi lần từ {q(i.min_order_qty)}</>}{Number(i.order_multiple) > 0 && <>, bội số {q(i.order_multiple)}</>}</div>
                    {editable && <button className="btn btn-sm" onClick={() => void suggest([i.item_id])} title="Thay số của mặt hàng này bằng số đề xuất" data-testid={`pp-suggest-${i.item_code}`}><Wand2 size={12} /> Đề xuất</button>}
                  </td>);
                return (
                  <tbody key={i.item_id} data-testid={`pp-item-${i.item_code}`}>
                    {rows.map((r, n) => <tr key={r.t}>{n === 0 && head}<td className="pp-fix2 muted">{r.t}</td>{i.cells.map((c, k) => <td key={k} {...cell(k)}>{q(r.f(c))}</td>)}</tr>)}
                    <tr className="pp-plan">{rows.length === 0 && head}<td className="pp-fix2"><b>Kế hoạch sản xuất</b></td>
                      {i.cells.map((c, k) => (
                        <td key={k} {...cell(k, c.before !== null && Number(c.before) !== Number(c.quantity) ? ' pp-changed' : '')} title={c.before !== null && Number(c.before) !== Number(c.quantity) ? `Bản trước: ${q(c.before) || '0'}` : undefined}>
                          {editable && !grid.periods[k].past
                            ? <MoneyInput value={Number(c.quantity)} decimals={3} onChange={(v) => edit(i.item_id, k, v)} />
                            : <>{current && Number(c.to_order) > 0 && <input type="checkbox" aria-label={`Chọn ${i.item_code} ${label(grid.periods[k], plan.bucket)}`} checked={!!picked[key(i.item_id, k)]} data-testid={`pp-pick-${i.item_code}-${k}`}
                              onClick={(e) => e.stopPropagation()} onChange={(e) => setPicked({ ...picked, [key(i.item_id, k)]: e.target.checked })} />} <b>{q(c.quantity)}</b></>}
                        </td>))}</tr>
                    {!compact && <tr><td className="pp-fix2 muted">Đã ra lệnh</td>{i.cells.map((c, k) => <td key={k} {...cell(k)}>{Number(c.ordered) > 0 ? q(c.ordered) : ''}{Number(c.completed) > 0 && <span className="muted"> (xong {q(c.completed)})</span>}</td>)}</tr>}
                    <tr className="pp-end"><td className="pp-fix2">Tồn cuối</td>{i.cells.map((c, k) => <td key={k} {...cell(k, endClass(i, c))}>{q(c.ending)}</td>)}</tr>
                  </tbody>);
              })}
            </table>
          </div>
        </div>
        <div className="split-bottom">
          <div className="panel-tabs">
            {([['load', 'Tải máy, tổ'], ['detail', 'Nhu cầu, nguồn của ô'], ['progress', 'Theo dõi thực hiện'], ['versions', `Các bản (${plan.versions.length})`]] as [Tab, string][]).map(([k, t]) =>
              <button key={k} className={'tab' + (tab === k ? ' on' : '')} onClick={() => setTab(k)} data-testid={`pp-tab-${k}`}>{t}{k === 'load' && grid.centers.some((c) => c.cells.some((x) => x?.over)) ? ' ⚠' : ''}</button>)}
          </div>
          {tab === 'load' && <div className="pp-wrap pp-load">
            {grid.centers.length === 0 ? <div className="muted pad">Chưa khai trung tâm công việc. Khai ở màn <span className="link" onClick={() => drillTo('costing/operations', {})}>Công đoạn &amp; năng lực</span> để xem giờ cần so với giờ có.</div> : <>
              <table className="pp-table" data-testid="pp-load"><thead><tr><th className="pp-fix">Trung tâm (giờ cần / giờ có)</th>{grid.periods.map((p) => <th key={p.start} className="num">{label(p, plan.bucket)}</th>)}</tr></thead>
                <tbody>{grid.centers.map((c, n) => <tr key={c.id}><td className="pp-fix"><b>{c.code}</b> {c.name}</td>
                  {c.cells.map((x, k) => x === null ? <td key={k} className="pp-past" /> : (
                    <td key={k} className={'num link' + (x.over ? ' pp-neg' : '') + (loadCell?.c === n && loadCell.k === k ? ' pp-sel' : '')} onClick={() => setLoadCell({ c: n, k })} data-testid={`pp-load-${c.code}-${k}`}>{h(x.load)}<span className="muted"> / {h(x.capacity)}</span></td>))}</tr>)}</tbody></table>
              {lc ? <table className="plain-table" data-testid="pp-load-detail" style={{ marginTop: 8 }}>
                <thead><tr><th>{grid.centers[loadCell!.c].code}, {label(grid.periods[loadCell!.k], plan.bucket)}</th><th>Mã hàng</th><th>Tên hàng</th><th>Lệnh, kế hoạch</th><th className="num">Số lượng</th><th className="num">Giờ</th></tr></thead>
                <tbody>{lc.parts.map((x, n) => <tr key={n}><td>{PART[x.kind]}</td><td>{x.item_code}</td><td>{x.item_name}</td><td>{x.ref}</td><td className="num">{q(x.quantity)}</td><td className="num">{h(x.hours)}</td></tr>)}
                  {lc.parts.length === 0 && <tr><td colSpan={6} className="muted">Kỳ này chưa có việc ở trung tâm.</td></tr>}</tbody></table>
                : <div className="muted small pad">Ô đỏ là quá tải. Bấm một ô để xem mặt hàng, lệnh nào dùng giờ.</div>}
            </>}
          </div>}
          {tab === 'detail' && <DataGrid rows={flowRows} columns={flowCols} rowKey={(r) => r.n} storageKey="costing/production-plan/flows" exportName={`Nhu cau ${selItem?.item_code ?? ''}`}
            emptyText={selItem ? `${selItem.item_code}, ${label(grid.periods[sel!.k], plan.bucket)}: không có nhu cầu, nguồn` : 'Bấm một ô trong bảng kế hoạch để xem đơn bán, dự báo, lệnh tạo ra số đó'} />}
          {tab === 'progress' && <div className="pp-cols">
            <div className="split-fill"><DataGrid rows={progress} columns={progCols} rowKey={(r) => r.key} selectedKey={sel ? key(sel.item, sel.k) : null} onSelect={(r) => { if (r) { const [i, k] = r.key.split('-').map(Number); setSel({ item: i, k }); } }}
              storageKey="costing/production-plan/progress" exportName={`Theo doi ${plan.name}`} emptyText="Kế hoạch chưa có số" /></div>
            <div className="pp-wrap"><table className="plain-table" data-testid="pp-order-list"><thead><tr><th>Lệnh sản xuất{sel ? ' của ô đang chọn' : ''}</th><th>Ngày xong</th><th className="num">SL</th><th className="num">Xong</th><th>Trạng thái</th></tr></thead>
              <tbody>{orderRows.map((o) => <tr key={o.id}><td><span className="link" onClick={() => drillTo('costing/production-orders', { open: o.id })}>{o.code}</span></td><td>{fmtDate(o.due_date)}</td><td className="num">{q(o.quantity)}</td><td className="num">{q(o.completed)}</td><td>{OSTATUS[o.status] ?? o.status}</td></tr>)}
                {orderRows.length === 0 && <tr><td colSpan={5} className="muted">Chưa ra lệnh.</td></tr>}</tbody></table></div>
          </div>}
          {tab === 'versions' && <div className="pp-wrap"><table className="plain-table" data-testid="pp-versions"><thead><tr><th>Bản</th><th>Trạng thái</th><th>Lý do</th><th>Người lập</th><th>Chốt, duyệt</th><th /></tr></thead>
            <tbody>{plan.versions.map((v) => <tr key={v.id}><td>{v.version_no}</td><td><span className={BADGE[v.status]}>{VSTATUS[v.status]}</span></td><td>{v.reason ?? (v.version_no === 1 ? 'Lập lần đầu' : '')}{v.reject_note && <div className="text-err">Trả lại: {v.reject_note}</div>}</td>
              <td>{v.created_by_name}<div className="muted small">{fmtDateTime(v.created_at)}</div></td><td>{v.approved_by_name}<div className="muted small">{v.approved_at ? fmtDateTime(v.approved_at) : ''}</div></td>
              <td>{v.version_no !== plan.version_no && <button className="btn btn-sm" onClick={async () => { if (await leave()) await open(plan.id, v.version_no).catch(fail); }}>Xem</button>}</td></tr>)}</tbody></table></div>}
        </div>
      </>}
      {dlg === 'new' && <NewDialog last={list.plans[0]} warehouses={warehouses.filter((w) => w.is_active && !w.is_subcontract).map((w) => ({ value: String(w.id), code: w.code, label: w.name }))} onClose={() => setDlg(null)}
        onDone={async (id) => { setDlg(null); toast('Đã lập kế hoạch với số phần mềm đề xuất.'); try { await loadList(); await open(id); } catch (e) { fail(e); } }} />}
      {dlg === 'items' && plan && grid && <Dialog title="Mặt hàng trong kế hoạch" width={760} onClose={() => setDlg(null)}>
        <ItemPicker to={day(plan.to_date)} warehouse={plan.warehouse_id} plant={plan.plant_id} initial={grid.items.map((i) => i.item_id)} okText="Đồng ý" onOk={(ids) => void changeItems(ids)} onClose={() => setDlg(null)} /></Dialog>}
      {dlg === 'orders' && plan && grid && <OrdersDialog plan={plan} rows={chosen.map((x) => ({ item: x.i, period: grid.periods[x.k], left: Number(x.c.to_order) }))} warehouses={warehouses.filter((w) => w.is_active && !w.is_subcontract).map((w) => ({ value: String(w.id), code: w.code, label: w.name }))}
        onClose={() => setDlg(null)} onDone={async (codes) => { setDlg(null); toast(`Đã lập ${codes.length} lệnh sản xuất: ${codes.join(', ')}.`); try { await open(plan.id); } catch (e) { fail(e); } }} />}
    </div>
  );
}

// ---------------------------------------------------------------- chọn mặt hàng

function ItemPicker({ to, warehouse, plant, initial, okText, busy, onOk, onClose }: { to: string | null; warehouse: number | null; plant: number | null; initial: number[] | null; okText: string; busy?: boolean; onOk: (ids: number[]) => void; onClose: () => void }) {
  const [rows, setRows] = useState<Cand[] | null>(null);
  const [on, setOn] = useState<Set<number>>(new Set(initial ?? []));
  const [text, setText] = useState('');
  const touched = useRef(initial !== null);
  useEffect(() => {
    if (!to) return;
    let live = true;
    get<Cand[]>('/production-plans/candidates', { to, warehouseId: warehouse ?? undefined, plantId: plant ?? undefined }).then((r) => {
      if (!live) return;
      setRows(r);
      // Lập mới: chọn sẵn mặt hàng đang có nhu cầu.
      if (!touched.current) setOn(new Set(r.filter((x) => Number(x.demand) > 0 || Number(x.short_qty) > 0).map((x) => x.id)));
    }, (e) => toast(errorText(e), 'error'));
    return () => { live = false; };
  }, [to, warehouse, plant]);
  const t = text.trim().toLowerCase();
  const shown = (rows ?? []).filter((r) => !t || r.code.toLowerCase().includes(t) || r.name.toLowerCase().includes(t));
  const set = (ids: number[], v: boolean) => { touched.current = true; setOn((s) => { const n = new Set(s); ids.forEach((i) => (v ? n.add(i) : n.delete(i))); return n; }); };
  return <>
    <div className="toolbar" style={{ padding: '6px 0' }}>
      <input className="inp" style={{ width: 260 }} placeholder="Tìm mã, tên" value={text} onChange={(e) => setText(e.target.value)} data-testid="pp-cand-find" />
      <span className="muted small grow">Đã chọn {on.size}. Nhu cầu tính đến {fmtDate(to)}, gồm cả nhu cầu cho thành phẩm dùng nó.</span>
    </div>
    <div className="pp-wrap" style={{ maxHeight: 330 }}>
      <table className="plain-table" data-testid="pp-cand"><thead><tr>
        <th style={{ width: 34 }}><input type="checkbox" aria-label="Chọn tất cả" checked={shown.length > 0 && shown.every((r) => on.has(r.id))} onChange={(e) => set(shown.map((r) => r.id), e.target.checked)} /></th>
        <th>Mã</th><th>Tên</th><th>ĐVT</th><th className="num">Nhu cầu</th><th className="num">Cần làm thêm</th></tr></thead>
        <tbody>{shown.map((r) => <tr key={r.id}><td><input type="checkbox" aria-label={`Chọn ${r.code}`} checked={on.has(r.id)} onChange={(e) => set([r.id], e.target.checked)} /></td><td>{r.code}</td><td>{r.name}</td><td>{r.unit}</td>
          <td className="num">{Number(r.demand) > 0 ? q(r.demand) : ''}</td><td className="num">{Number(r.short_qty) > 0 ? q(r.short_qty) : ''}</td></tr>)}
          {rows && shown.length === 0 && <tr><td colSpan={6} className="muted">{rows.length ? 'Không có mặt hàng khớp.' : 'Chưa có mặt hàng tự sản xuất. Khai định mức, hoặc đặt Cách cung ứng là Sản xuất ở danh mục vật tư.'}</td></tr>}</tbody></table>
    </div>
    <div className="dlg-actions" style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 12 }}>
      <button className="btn" onClick={onClose}>Huỷ</button>
      <button className="btn btn-primary" disabled={busy || on.size === 0} onClick={() => onOk([...on])} data-testid="pp-cand-ok">{okText}</button>
    </div>
  </>;
}

// ---------------------------------------------------------------- lập kế hoạch

function NewDialog({ last, warehouses, onClose, onDone }: { last?: PlanRow; warehouses: ComboOption[]; onClose: () => void; onDone: (id: number) => void }) {
  const today = isoToday();
  const monday = addDays(today, 7 - ((new Date(today + 'T00:00:00').getDay() + 6) % 7));
  const nextMonth = addDays(isoMonthEnd(today), 1);
  const range = (b: 'week' | 'month') => (b === 'week' ? { from: monday, to: addDays(monday, 27) } : { from: nextMonth, to: isoMonthEnd(addDays(nextMonth, 63)) });
  const first = last?.bucket ?? 'week';
  const [f, setF] = useState({ name: '', bucket: first, ...range(first) as { from: string | null; to: string | null }, warehouse: null as string | null, plant: null as number | null });
  const multi = usePlants();
  const home = f.plant ?? multi.plants.find((p) => p.is_default)?.id ?? null;
  const mine = multi.plants.find((p) => p.id === home)?.warehouses.map((w) => String(w.id));
  const [busy, setBusy] = useState(false);
  async function go(ids: number[]) {
    if (!f.name.trim()) return toast('Nhập tên kế hoạch.', 'error');
    if (!f.from || !f.to) return toast('Nhập từ ngày, đến ngày.', 'error');
    setBusy(true);
    try {
      const r = await post<{ id: number }>('/production-plans', { name: f.name, from: f.from, to: f.to, bucket: f.bucket, warehouse_id: f.warehouse ? Number(f.warehouse) : null, plant_id: home, item_ids: ids });
      onDone(r.id);
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  return (
    <Dialog title="Lập kế hoạch sản xuất" width={860} onClose={onClose}>
      <div className="form-grid">
        <label className="fld span2"><span>Tên kế hoạch<i className="req">*</i></span><input className="inp" autoFocus value={f.name} maxLength={200} placeholder={`Ví dụ: Kế hoạch tháng ${nextMonth.slice(5, 7)}/${nextMonth.slice(0, 4)}`} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="pp-new-name" /></label>
        <label className="fld"><span>Chia theo</span><select className="inp" value={f.bucket} data-testid="pp-new-bucket" onChange={(e) => { const b = e.target.value as 'week' | 'month'; setF({ ...f, bucket: b, ...range(b) }); }}><option value="week">Tuần</option><option value="month">Tháng</option></select></label>
        <label className="fld"><span>Từ ngày</span><DateInput value={f.from} onChange={(v) => setF({ ...f, from: v })} /></label>
        <label className="fld"><span>Đến ngày</span><DateInput value={f.to} onChange={(v) => setF({ ...f, to: v })} /></label>
        {multi.enabled && <label className="fld"><span>Nhà máy</span><select className="inp" value={home ?? ''} onChange={(e) => setF({ ...f, plant: Number(e.target.value), warehouse: null })} data-testid="plan-plant">{multi.plants.filter((p) => p.is_active).map((p) => <option key={p.id} value={p.id}>{p.code} – {p.name}</option>)}</select></label>}
        <label className="fld"><span>Kho</span><Combo value={f.warehouse} options={mine ? warehouses.filter((w) => mine.includes(w.value)) : warehouses} placeholder="Mọi kho" allowClear onChange={(v) => setF({ ...f, warehouse: v })} /></label>
      </div>
      <ItemPicker to={f.to} warehouse={f.warehouse ? Number(f.warehouse) : null} plant={home} initial={null} okText="Lập kế hoạch" busy={busy} onOk={(ids) => void go(ids)} onClose={onClose} />
    </Dialog>
  );
}

// ---------------------------------------------------------------- ra lệnh

function OrdersDialog({ plan, rows, warehouses, onClose, onDone }: { plan: Plan; rows: { item: Item; period: { start: string; end: string }; left: number }[]; warehouses: ComboOption[]; onClose: () => void; onDone: (codes: string[]) => void }) {
  const [qty, setQty] = useState<(number | null)[]>(rows.map((r) => r.left));
  const [date, setDate] = useState<string | null>(isoToday());
  const own = plan.warehouse_id ? String(plan.warehouse_id) : null;
  const [wh, setWh] = useState<{ out: string | null; into: string | null }>({ out: own, into: own });
  const [busy, setBusy] = useState(false);
  async function go() {
    setBusy(true);
    try {
      const r = await post<{ code: string }[]>(`/production-plans/${plan.id}/orders`, {
        cells: rows.map((x, n) => ({ item_id: x.item.item_id, period: x.period.start, quantity: qty[n] ?? 0 })), order_date: date, warehouse_id: wh.out ? Number(wh.out) : null, finished_warehouse_id: wh.into ? Number(wh.into) : null,
      });
      onDone(r.map((x) => x.code));
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  return (
    <Dialog title="Ra lệnh sản xuất theo kế hoạch" width={820} onClose={onClose} footer={<><span className="muted small grow">Mỗi ô một lệnh, ngày phải xong là cuối kỳ. {!wh.out && 'Chưa chọn kho xuất vật tư: phiếu xuất phải chọn kho từng dòng.'}</span>
      <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy || rows.length === 0} onClick={go} data-testid="pp-orders-ok"><Factory size={14} /> Lập {rows.length} lệnh</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Không lập trước ngày</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Kho xuất vật tư</span><Combo value={wh.out} options={warehouses} allowClear onChange={(v) => setWh({ ...wh, out: v })} /></label>
        <label className="fld"><span>Kho nhập thành phẩm</span><Combo value={wh.into} options={warehouses} allowClear onChange={(v) => setWh({ ...wh, into: v })} /></label>
      </div>
      <div className="pp-wrap" style={{ maxHeight: 360, marginTop: 8 }}><table className="plain-table"><thead><tr><th>Mã hàng</th><th>Tên hàng</th><th>Kỳ</th><th className="num">Chưa ra lệnh</th><th className="num" style={{ width: 130 }}>Ra lệnh</th></tr></thead>
        <tbody>{rows.map((r, n) => <tr key={n}><td>{r.item.item_code}</td><td>{r.item.item_name}</td><td>{label(r.period, plan.bucket)}</td><td className="num">{q(r.left)}</td><td><MoneyInput value={qty[n]} decimals={3} onChange={(v) => setQty(qty.map((x, m) => (m === n ? v : x)))} /></td></tr>)}</tbody></table></div>
    </Dialog>
  );
}
