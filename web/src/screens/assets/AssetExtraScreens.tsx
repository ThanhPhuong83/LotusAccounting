import { useCallback, useEffect, useMemo, useState } from 'react';
import { CheckCheck, ClipboardCheck, Pencil, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

type Kind = 'fixed' | 'tool';
const KIND_LABEL: Record<Kind, string> = { fixed: 'Tài sản cố định', tool: 'Công cụ dụng cụ, chi phí trả trước' };

function KindSelect({ value, onChange }: { value: Kind; onChange: (v: Kind) => void }) {
  return (
    <select className="inp tb-select" aria-label="Loại tài sản" value={value} onChange={(e) => onChange(e.target.value as Kind)}>
      <option value="fixed">{KIND_LABEL.fixed}</option>
      <option value="tool">{KIND_LABEL.tool}</option>
    </select>
  );
}

// ================================================================ Báo cáo tăng giảm tài sản

type MoveRow = {
  id: number; code: string; name: string; category: string; department: string | null; asset_account: string; start_date: string; disposal_date: string | null;
  open_cost: number; increase_cost: number; reval_cost: number; decrease_cost: number; close_cost: number;
  open_acc: number; increase_acc: number; depreciation: number; reval_acc: number; decrease_acc: number; close_acc: number;
  close_residual: number; fully_depreciated: boolean; key?: string;
};
type MoveParams = Range & { kind: Kind; byCategory: boolean };
const NUMS: (keyof MoveRow)[] = ['open_cost', 'increase_cost', 'reval_cost', 'decrease_cost', 'close_cost', 'open_acc', 'increase_acc', 'depreciation', 'reval_acc', 'decrease_acc', 'close_acc', 'close_residual'];

export function AssetMovementScreen() {
  const [params, setParams] = useState<MoveParams>({ ...presetRange('year'), kind: 'fixed', byCategory: false });
  const { data, loading, ranAt, run } = useReport(() => get<MoveRow[]>('/reports/asset-movement', { kind: params.kind, from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const tool = params.kind === 'tool';
  const rows = useMemo<MoveRow[]>(() => {
    const list = (data ?? []).map((r) => ({ ...r, key: String(r.id) }));
    if (!params.byCategory) return list;
    const m = new Map<string, MoveRow>();
    for (const r of list) {
      const a = m.get(r.category);
      if (!a) {
        m.set(r.category, { ...r, key: r.category, code: '', name: '', department: null });
        continue;
      }
      for (const k of NUMS) (a as Record<string, unknown>)[k] = Number(a[k]) + Number(r[k]);
    }
    return [...m.values()];
  }, [data, params.byCategory]);
  const columns = useMemo<Column<MoveRow>[]>(() => {
    const acc = tool ? 'Đã phân bổ' : 'Hao mòn';
    const cols: Column<MoveRow>[] = [{ key: 'category', title: 'Nhóm', width: 150 }];
    if (!params.byCategory) {
      cols.push(
        { key: 'code', title: 'Mã', width: 80 },
        { key: 'name', title: 'Tên tài sản', width: 190 },
        { key: 'department', title: 'Bộ phận', width: 110 },
      );
    }
    cols.push(
      { key: 'open_cost', title: 'Nguyên giá đầu kỳ', type: 'money', width: 124, total: true },
      { key: 'increase_cost', title: 'Tăng', type: 'money', width: 110, total: true },
      { key: 'reval_cost', title: 'Đánh giá lại', type: 'money', width: 104, total: true },
      { key: 'decrease_cost', title: 'Giảm', type: 'money', width: 110, total: true },
      { key: 'close_cost', title: 'Nguyên giá cuối kỳ', type: 'money', width: 126, total: true },
      { key: 'open_acc', title: `${acc} đầu kỳ`, type: 'money', width: 120, total: true },
      { key: 'depreciation', title: tool ? 'Phân bổ trong kỳ' : 'Khấu hao trong kỳ', type: 'money', width: 124, total: true },
      { key: 'decrease_acc', title: `${acc} giảm`, type: 'money', width: 110, total: true },
      { key: 'close_acc', title: `${acc} cuối kỳ`, type: 'money', width: 120, total: true },
      {
        key: 'close_residual', title: 'Giá trị còn lại', type: 'money', width: 124, total: true,
        cellClass: (r) => (!params.byCategory && r.fully_depreciated ? 'text-err' : undefined),
      },
    );
    if (!params.byCategory) cols.push({ key: 'status', title: 'Ghi chú', width: 150, value: (r) => (r.disposal_date ? `Ghi giảm ${fmtDate(r.disposal_date)}` : r.fully_depreciated ? 'Hết khấu hao, còn dùng' : '') });
    return cols;
  }, [params.byCategory, tool]);
  return (
    <ReportFrame screenKey="assets/movement" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <KindSelect value={params.kind} onChange={(k) => setParams({ ...params, kind: k })} />
        <label className="tb-field"><input type="checkbox" checked={params.byCategory} onChange={(e) => setParams({ ...params, byCategory: e.target.checked })} /> Gộp theo nhóm</label>
      </>}>
      <div className="report-head">
        <h2>{tool ? 'TÌNH HÌNH TĂNG GIẢM CÔNG CỤ DỤNG CỤ, CHI PHÍ TRẢ TRƯỚC' : 'TÌNH HÌNH TĂNG GIẢM TÀI SẢN CỐ ĐỊNH'}</h2>
        <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · giá trị còn lại 0 mà chưa ghi giảm tô đỏ (hết khấu hao vẫn sử dụng)</div>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key ?? String(r.id)} totalsOnTop loading={loading}
        storageKey={`assets/movement.${params.byCategory ? 'cat' : 'asset'}`} exportName={`Tang giam tai san ${params.from}_${params.to}`} emptyText="Không có tài sản trong kỳ" />
    </ReportFrame>
  );
}

// ================================================================ Sổ tài sản cố định (S21-DN)
type RegRow = {
  id: number; key?: string; category: string; code: string; name: string; department: string | null; asset_account: string;
  increase_no: string | null; increase_date: string; start_date: string; original_cost: number; rate: number; depreciation: number;
  accumulated: number; residual: number; accumulated_at_disposal: number | null;
  disposal_no: string | null; disposal_date: string | null; disposal_reason: string | null; group?: boolean;
};

/** Sổ TSCĐ theo năm (mẫu S21-DN): ghi tăng, khấu hao, ghi giảm từng tài sản, nhóm theo loại có dòng cộng nhóm. */
export function AssetRegisterScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const { data, loading, ranAt, run } = useReport(() => get<RegRow[]>('/reports/asset-register', { year }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const rows = useMemo<RegRow[]>(() => {
    const out: RegRow[] = [];
    let cur: RegRow | null = null;
    for (const r of data ?? []) {
      if (!cur || cur.category !== r.category) {
        cur = { ...r, key: `g:${r.category}`, group: true, code: '', name: `Nhóm: ${r.category}`, department: null, asset_account: '', increase_no: null,
          increase_date: '', start_date: '', original_cost: 0, rate: 0, depreciation: 0, accumulated: 0, residual: 0, accumulated_at_disposal: null,
          disposal_no: null, disposal_date: null, disposal_reason: null };
        out.push(cur);
      }
      cur.original_cost += r.original_cost;
      cur.depreciation += r.depreciation;
      if (r.accumulated_at_disposal != null) cur.accumulated_at_disposal = (cur.accumulated_at_disposal ?? 0) + r.accumulated_at_disposal;
      out.push({ ...r, key: String(r.id) });
    }
    return out;
  }, [data]);
  const sum = (k: 'original_cost' | 'depreciation' | 'accumulated_at_disposal') => rows.filter((r) => !r.group).reduce((a, r) => a + Number(r[k] ?? 0), 0);
  const columns = useMemo<Column<RegRow>[]>(() => [
    { key: 'increase_no', title: 'Số CT ghi tăng', width: 104 },
    { key: 'increase_date', title: 'Ngày ghi tăng', type: 'date', width: 96 },
    { key: 'code', title: 'Mã', width: 80 },
    { key: 'name', title: 'Tên, đặc điểm, ký hiệu TSCĐ', width: 220, cellClass: (r) => (r.group ? 'b' : undefined) },
    { key: 'department', title: 'Bộ phận sử dụng', width: 120 },
    { key: 'start_date', title: 'Tháng năm đưa vào SD', width: 104, value: (r) => (r.start_date ? r.start_date.slice(5, 7) + '/' + r.start_date.slice(0, 4) : '') },
    { key: 'original_cost', title: 'Nguyên giá', type: 'money', width: 128, cellClass: (r) => (r.group ? 'b' : undefined) },
    { key: 'rate', title: 'Tỷ lệ KH (%/năm)', type: 'number', width: 86, value: (r) => (r.group ? '' : r.rate) },
    { key: 'depreciation', title: `Khấu hao năm ${year}`, type: 'money', width: 120, cellClass: (r) => (r.group ? 'b' : undefined) },
    { key: 'accumulated_at_disposal', title: 'KH đã tính đến khi ghi giảm', type: 'money', width: 124 },
    { key: 'disposal_no', title: 'Số CT ghi giảm', width: 104 },
    { key: 'disposal_date', title: 'Ngày ghi giảm', type: 'date', width: 96 },
    { key: 'disposal_reason', title: 'Lý do giảm', width: 180 },
  ], [year]);
  return (
    <div className="split">
      <div className="toolbar report-params">
        <label className="tb-field">Năm <input className="inp" type="number" min={1990} max={2100} style={{ width: 80 }} value={year}
          onChange={(e) => setYear(Number(e.target.value) || new Date().getFullYear())} /></label>
        <button className="btn btn-primary" onClick={run} disabled={loading}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        {ranAt && <span className="muted small">Số liệu tại lúc {ranAt.toLocaleString('vi-VN')}</span>}
      </div>
      <div className="split-fill">
        <div className="report-head">
          <h2>SỔ TÀI SẢN CỐ ĐỊNH</h2>
          <div className="muted">Năm {year} · mẫu S21-DN · tài sản dùng trong năm, nhóm theo loại · nguyên giá cuối năm (hoặc tại ngày ghi giảm)</div>
          <div className="muted small">
            Cộng: nguyên giá {fmtMoney(sum('original_cost'))} · khấu hao năm {fmtMoney(sum('depreciation'))} · KH đến khi ghi giảm {fmtMoney(sum('accumulated_at_disposal'))}
          </div>
        </div>
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key ?? String(r.id)} loading={loading}
          storageKey="assets/register" exportName={`So TSCD ${year}`} emptyText="Không có tài sản cố định dùng trong năm" />
      </div>
    </div>
  );
}

// ================================================================ Khấu hao theo bộ phận

type DepRow = { asset_id: number; code: string; name: string; kind: Kind; period: string; amount: number; department: string | null; expense_account: string; job_code: string | null };
type DepParams = Range & { kind: Kind; by: 'department' | 'expense_account' | 'job_code' | 'asset' };
type DepAgg = { key: string; label: string; total: number; [p: string]: unknown };
const BY_LABEL: Record<DepParams['by'], string> = { department: 'Bộ phận sử dụng', expense_account: 'TK chi phí', job_code: 'Vụ việc', asset: 'Tài sản' };

export function DepreciationByDepartmentScreen() {
  const [params, setParams] = useState<DepParams>({ ...presetRange('year'), kind: 'fixed', by: 'department' });
  const { data, loading, ranAt, run } = useReport(() => get<DepRow[]>('/reports/depreciation-by-department', { kind: params.kind, from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const periods = useMemo(() => [...new Set((data ?? []).map((r) => r.period.slice(0, 7)))].sort(), [data]);
  const rows = useMemo<DepAgg[]>(() => {
    const m = new Map<string, DepAgg>();
    for (const r of data ?? []) {
      const key = params.by === 'asset' ? `${r.code}` : String(r[params.by] ?? '');
      const label = params.by === 'asset' ? `${r.code} — ${r.name}` : String(r[params.by] ?? '(Không có)');
      const a = m.get(key) ?? { key, label, total: 0 };
      const p = `p${r.period.slice(0, 7)}`;
      a[p] = Number(a[p] ?? 0) + Number(r.amount);
      a.total += Number(r.amount);
      m.set(key, a);
    }
    return [...m.values()].sort((x, y) => x.label.localeCompare(y.label));
  }, [data, params.by]);
  const columns = useMemo<Column<DepAgg>[]>(() => [
    { key: 'label', title: BY_LABEL[params.by], width: 240 },
    ...periods.map((p) => ({ key: `p${p}`, title: `T${Number(p.slice(5, 7))}/${p.slice(0, 4)}`, type: 'money', width: 110, total: true }) as Column<DepAgg>),
    { key: 'total', title: 'Cộng', type: 'money', width: 130, total: true },
  ], [periods, params.by]);
  return (
    <ReportFrame screenKey="assets/by-department" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={<>
        <KindSelect value={params.kind} onChange={(k) => setParams({ ...params, kind: k })} />
        <select className="inp tb-select" aria-label="Tổng hợp theo" value={params.by} onChange={(e) => setParams({ ...params, by: e.target.value as DepParams['by'] })}>
          {(Object.keys(BY_LABEL) as DepParams['by'][]).map((k) => <option key={k} value={k}>Theo {BY_LABEL[k].toLowerCase()}</option>)}
        </select>
      </>}>
      <div className="report-head">
        <h2>{params.kind === 'tool' ? 'PHÂN BỔ CÔNG CỤ DỤNG CỤ' : 'KHẤU HAO TÀI SẢN CỐ ĐỊNH'} THEO {BY_LABEL[params.by].toUpperCase()}</h2>
        <div className="muted">Các tháng đã trích từ {fmtDate(params.from)} đến {fmtDate(params.to)} · tài sản điều chuyển tính theo nơi sử dụng của từng tháng</div>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.key} totalsOnTop loading={loading}
        storageKey="assets/by-department" exportName={`Khau hao theo ${params.by} ${params.from}_${params.to}`} emptyText="Chưa trích khấu hao / phân bổ trong kỳ" />
    </ReportFrame>
  );
}

// ================================================================ Kiểm kê tài sản

type Status = 'ok' | 'damaged' | 'unused' | 'missing';
const STATUS: Record<Status, string> = { ok: 'Đang dùng tốt', damaged: 'Hỏng', unused: 'Không dùng', missing: 'Mất' };
type CountRow = {
  id: number; count_no: string; count_date: string; kind: Kind; department: string | null; description: string | null; members: string | null;
  status: 'draft' | 'done'; lines: number; checked: number; ok: number; damaged: number; unused: number; missing: number;
};
type CountLine = {
  asset_id: number; code: string; name: string; category: string | null; department: string | null; original_cost: number; start_date: string;
  status: Status | null; location: string | null; note: string | null;
};

export function AssetCountScreen() {
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(`${new Date().getFullYear()}-12-31`);
  const [rows, setRows] = useState<CountRow[]>([]);
  const [sel, setSel] = useState<CountRow | null>(null);
  const [loading, setLoading] = useState(false);
  const [creating, setCreating] = useState(false);
  const [editId, setEditId] = useState<number | null>(null);
  const canEdit = can('cat.edit');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<CountRow[]>('/asset-counts', { from, to });
      setRows(data);
      setSel((s) => data.find((r) => r.id === (selectId ?? s?.id)) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [from, to]);
  useEffect(() => {
    load();
  }, [load]);

  async function remove(r: CountRow) {
    if (!(await confirmDialog(<>Xoá biên bản <b>{r.count_no}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/asset-counts/${r.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<CountRow>[]>(() => [
    { key: 'count_date', title: 'Ngày kiểm kê', type: 'date', width: 100 },
    { key: 'count_no', title: 'Số biên bản', width: 120, render: (r) => <span className="link">{r.count_no}</span> },
    { key: 'kind', title: 'Loại', width: 150, value: (r) => (r.kind === 'tool' ? 'CCDC, chi phí trả trước' : 'TSCĐ') },
    { key: 'department', title: 'Bộ phận', width: 130 },
    { key: 'description', title: 'Diễn giải', width: 200 },
    { key: 'members', title: 'Thành phần', width: 160 },
    { key: 'progress', title: 'Đã kiểm', width: 80, align: 'center', value: (r) => `${r.checked}/${r.lines}` },
    { key: 'ok', title: 'Tốt', type: 'number', width: 60 },
    { key: 'damaged', title: 'Hỏng', type: 'number', width: 60, cellClass: (r) => (r.damaged > 0 ? 'text-err' : undefined) },
    { key: 'unused', title: 'Không dùng', type: 'number', width: 86 },
    { key: 'missing', title: 'Mất', type: 'number', width: 60, cellClass: (r) => (r.missing > 0 ? 'text-err' : undefined) },
    {
      key: 'status', title: 'Trạng thái', width: 110, align: 'center', value: (r) => (r.status === 'done' ? 'Đã chốt' : 'Đang kiểm'),
      render: (r) => <span className={'badge ' + (r.status === 'done' ? 'badge-ok' : 'badge-warn')}>{r.status === 'done' ? 'Đã chốt' : 'Đang kiểm'}</span>,
    },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setCreating(true)}><Plus size={15} /> Kiểm kê mới</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEditId(sel.id)}><Pencil size={15} /> {sel?.status === 'done' ? 'Xem' : 'Ghi tình trạng'}</button>
        <button className="btn" disabled={!sel || !canEdit || sel.status === 'done'} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <span className="toolbar-sep" />
        <label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
        <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={(r) => setEditId(r.id)} loading={loading}
          storageKey="asset-counts" exportName="Kiem ke tai san" emptyText="Chưa có biên bản kiểm kê tài sản" />
      </div>
      {creating && <AssetCountCreate onClose={() => setCreating(false)} onDone={(id) => { setCreating(false); load(id); setEditId(id); }} />}
      {editId !== null && <AssetCountEditor id={editId} onClose={() => setEditId(null)} onChanged={() => load(editId)} />}
    </div>
  );
}

function AssetCountCreate({ onClose, onDone }: { onClose: () => void; onDone: (id: number) => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [kind, setKind] = useState<Kind>('fixed');
  const [dept, setDept] = useState('');
  const [desc, setDesc] = useState('');
  const [members, setMembers] = useState('');
  const [err, setErr] = useState('');
  async function go() {
    if (!date) return setErr('Chọn ngày kiểm kê.');
    try {
      const r = await post<{ id: number; count_no: string; lines: number }>('/asset-counts', { date, kind, department: dept.trim() || null, description: desc.trim() || null, members: members.trim() || null });
      toast(`Đã lập ${r.count_no}: ${r.lines} tài sản.`);
      onDone(r.id);
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title="Kiểm kê tài sản mới" onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Lấy mọi tài sản đang theo dõi tại ngày kiểm kê.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={go}>Lập biên bản</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày kiểm kê</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Loại</span><KindSelect value={kind} onChange={setKind} /></label>
        <label className="fld"><span>Bộ phận sử dụng</span><input className="inp" value={dept} placeholder="Để trống = mọi bộ phận" onChange={(e) => setDept(e.target.value)} /></label>
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={desc} onChange={(e) => setDesc(e.target.value)} /></label>
        <label className="fld span3"><span>Thành phần kiểm kê</span><input className="inp" value={members} onChange={(e) => setMembers(e.target.value)} /></label>
      </div>
    </Dialog>
  );
}

function AssetCountEditor({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const [head, setHead] = useState<CountRow | null>(null);
  const [lines, setLines] = useState<CountLine[]>([]);
  const [desc, setDesc] = useState('');
  const [members, setMembers] = useState('');
  const [filter, setFilter] = useState<'all' | 'todo' | 'issue'>('all');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const done = head?.status === 'done';

  const load = useCallback(async () => {
    try {
      const r = await get<{ header: CountRow; lines: CountLine[] }>(`/asset-counts/${id}`);
      setHead(r.header);
      setLines(r.lines);
      setDesc(r.header.description ?? '');
      setMembers(r.header.members ?? '');
    } catch (e) {
      setErr(errorText(e));
    }
  }, [id]);
  useEffect(() => {
    load();
  }, [load]);

  const setLine = (assetId: number, patch: Partial<CountLine>) => setLines((ls) => ls.map((l) => (l.asset_id === assetId ? { ...l, ...patch } : l)));
  const todo = lines.filter((l) => !l.status).length;
  const shown = lines.filter((l) => filter === 'all' || (filter === 'todo' ? !l.status : l.status && l.status !== 'ok'));
  async function save(silent = false) {
    await put(`/asset-counts/${id}`, {
      description: desc.trim() || null, members: members.trim() || null,
      lines: lines.map((l) => ({ asset_id: l.asset_id, status: l.status, location: l.location || null, note: l.note || null })),
    });
    if (!silent) toast('Đã lưu.');
    onChanged();
  }
  async function act(fn: () => Promise<void>) {
    setBusy(true);
    setErr('');
    try {
      await fn();
      await load();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function finish() {
    if (todo > 0) return setErr(`Còn ${todo} tài sản chưa ghi tình trạng.`);
    if (!(await confirmDialog(<>Chốt biên bản <b>{head?.count_no}</b>? Sau khi chốt không sửa được. Tài sản mất / hỏng cần xử lý thì ghi giảm ở danh mục tài sản.</>, { title: 'Chốt kiểm kê', okText: 'Chốt' }))) return;
    await act(async () => {
      await save(true);
      await post(`/asset-counts/${id}/finish`, {});
      toast('Đã chốt biên bản.');
      onChanged();
    });
  }
  const count = (s: Status) => lines.filter((l) => l.status === s).length;
  return (
    <Dialog title={head ? `Kiểm kê ${head.count_no} — ${fmtDate(head.count_date)}${done ? ' (đã chốt)' : ''}` : 'Kiểm kê tài sản'} onClose={onClose}
      width="min(1180px, 96vw)" bodyClass="voucher-body"
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{(Object.keys(STATUS) as Status[]).map((s) => `${STATUS[s]} ${count(s)}`).join(' · ')}{todo ? ` · chưa kiểm ${todo}` : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        {!done && <button className="btn" disabled={busy || !can('cat.edit')} onClick={() => act(() => save())}><Save size={15} /> Lưu</button>}
        {!done && <button className="btn btn-primary" disabled={busy || !can('cat.edit')} onClick={finish}><ClipboardCheck size={15} /> Chốt biên bản</button>}
      </>}>
      <div className="form-grid">
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={desc} disabled={done} onChange={(e) => setDesc(e.target.value)} /></label>
        <label className="fld"><span>Thành phần kiểm kê</span><input className="inp" value={members} disabled={done} onChange={(e) => setMembers(e.target.value)} /></label>
      </div>
      <div className="toolbar" style={{ padding: '6px 0' }}>
        {!done && <button className="btn btn-sm" onClick={() => setLines((ls) => ls.map((l) => (l.status ? l : { ...l, status: 'ok' })))}><CheckCheck size={14} /> Chưa kiểm = Đang dùng tốt</button>}
        <span className="toolbar-sep" />
        <select className="inp tb-select" value={filter} onChange={(e) => setFilter(e.target.value as typeof filter)} aria-label="Lọc dòng">
          <option value="all">Tất cả ({lines.length})</option>
          <option value="todo">Chưa kiểm ({todo})</option>
          <option value="issue">Hỏng / không dùng / mất ({count('damaged') + count('unused') + count('missing')})</option>
        </select>
      </div>
      <div className="lines">
        <table className="lines-table">
          <thead><tr>
            <th style={{ width: 80 }}>Mã</th><th>Tên tài sản</th><th style={{ width: 120 }}>Nhóm</th><th style={{ width: 120 }}>Bộ phận</th>
            <th className="num" style={{ width: 120 }}>Nguyên giá</th><th style={{ width: 150 }}>Tình trạng</th><th style={{ width: 160 }}>Vị trí</th><th style={{ width: 180 }}>Ghi chú</th>
          </tr></thead>
          <tbody>
            {shown.map((l) => (
              <tr key={l.asset_id} className={l.status && l.status !== 'ok' ? 'row-overdue' : ''}>
                <td>{l.code}</td><td>{l.name}</td><td>{l.category}</td><td>{l.department}</td><td className="num">{fmtMoney(l.original_cost)}</td>
                <td>{done ? (l.status ? STATUS[l.status] : '') : (
                  <select className="inp" value={l.status ?? ''} onChange={(e) => setLine(l.asset_id, { status: (e.target.value || null) as Status | null })}>
                    <option value="">— chưa kiểm —</option>
                    {(Object.keys(STATUS) as Status[]).map((s) => <option key={s} value={s}>{STATUS[s]}</option>)}
                  </select>
                )}</td>
                <td>{done ? l.location : <input className="inp" value={l.location ?? ''} onChange={(e) => setLine(l.asset_id, { location: e.target.value })} />}</td>
                <td>{done ? l.note : <input className="inp" value={l.note ?? ''} onChange={(e) => setLine(l.asset_id, { note: e.target.value })} />}</td>
              </tr>
            ))}
            {shown.length === 0 && <tr><td colSpan={8} className="muted center pad">{head ? 'Không có dòng.' : 'Đang tải…'}</td></tr>}
          </tbody>
        </table>
      </div>
    </Dialog>
  );
}
