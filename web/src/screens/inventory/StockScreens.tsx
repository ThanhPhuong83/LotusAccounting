import { useCallback, useEffect, useMemo, useState } from 'react';
import { BookCheck, CheckCheck, ClipboardCheck, Pencil, Plus, RefreshCw, Save, Trash2, Undo2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { openTradeVoucher } from '../trade/tradeTypes';
import { PlantFilter, usePlants } from '../../lib/plants';

function GroupSelect({ value, onChange }: { value: number | null; onChange: (v: number | null) => void }) {
  const groups = useCatalog('item-groups');
  return (
    <select className="inp tb-select" aria-label="Nhóm hàng" value={value ?? ''} onChange={(e) => onChange(e.target.value ? Number(e.target.value) : null)}>
      <option value="">Mọi nhóm hàng</option>
      {groups.filter((g) => g.is_active).map((g) => <option key={g.id} value={g.id}>{g.code} – {g.name}</option>)}
    </select>
  );
}

// ================================================================ Kiểm kê kho

type StRow = {
  id: number; stocktake_no: string; stocktake_date: string; warehouse_id: number; warehouse_code: string; warehouse_name: string;
  description: string | null; members: string | null; status: 'draft' | 'done'; unposted?: boolean; surplus_voucher_no: string | null; surplus_voucher_id: number | null;
  shortage_voucher_no: string | null; shortage_voucher_id: number | null; lines: number; counted: number; diff_lines: number;
  surplus_value: number; shortage_value: number;
  /** Kiểm kê theo vị trí (149); phiếu điều chuyển vị trí tự lập khi xử lý chênh lệch. */
  by_bin?: boolean; bin_move_id?: number | null; bin_move_no?: string | null;
  /** Kiểm kê luân phiên (169): biên bản một số mặt hàng; đếm mù — ẩn sổ sách đến khi nhập đủ số thực tế. */
  cycle?: boolean; blind?: boolean;
};
type StLine = {
  item_id: number; item_code: string; item_name: string; unit: string; group_name: string | null; cost_method: string;
  system_qty: number; system_value: number; unit_cost: number | null; actual_qty: number | null; note: string | null;
  bin_id?: number | null; bin_code?: string | null; bin_name?: string | null; abc_class?: string | null;
};
const lineKey = (l: { item_id: number; bin_id?: number | null }) => `${l.item_id}:${l.bin_id ?? 0}`;
type StDetail = { header: StRow; lines: StLine[]; blind_hidden?: boolean };

export function StocktakeScreen() {
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(`${new Date().getFullYear()}-12-31`);
  const [rows, setRows] = useState<StRow[]>([]);
  const [sel, setSel] = useState<StRow | null>(null);
  const [loading, setLoading] = useState(false);
  const [creating, setCreating] = useState(false);
  const [editId, setEditId] = useState<number | null>(null);
  const canEdit = can('voucher.edit');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<StRow[]>('/stocktakes', { from, to });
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

  async function remove(r: StRow) {
    if (!(await confirmDialog(<>Xoá biên bản kiểm kê <b>{r.stocktake_no}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/stocktakes/${r.id}`);
      toast('Đã xoá biên bản.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<StRow>[]>(() => [
    { key: 'stocktake_date', title: 'Ngày kiểm kê', type: 'date', width: 100 },
    { key: 'stocktake_no', title: 'Số biên bản', width: 120, render: (r) => <span className="link">{r.stocktake_no}</span> },
    { key: 'warehouse_name', title: 'Kho', width: 160, value: (r) => `${r.warehouse_code} – ${r.warehouse_name}${r.by_bin ? ' (theo vị trí)' : ''}` },
    { key: 'description', title: 'Diễn giải', width: 200 },
    { key: 'members', title: 'Thành phần kiểm kê', width: 180 },
    { key: 'progress', title: 'Đã đếm', width: 90, align: 'center', value: (r) => `${r.counted}/${r.lines}` },
    { key: 'diff_lines', title: 'Dòng lệch', type: 'number', width: 80 },
    { key: 'surplus_value', title: 'Giá trị thừa', type: 'money', width: 120 },
    { key: 'shortage_value', title: 'Giá trị thiếu', type: 'money', width: 120 },
    {
      key: 'vouchers', title: 'Phiếu xử lý', width: 190, value: (r) => [r.surplus_voucher_no, r.shortage_voucher_no, r.bin_move_no].filter(Boolean).join(', '),
      render: (r) => (
        <>
          {r.surplus_voucher_id && <button type="button" className="link-btn" onClick={(e) => { e.stopPropagation(); openTradeVoucher('NK', r.surplus_voucher_id!); }}>{r.surplus_voucher_no}</button>}
          {r.surplus_voucher_id && r.shortage_voucher_id && ', '}
          {r.shortage_voucher_id && <button type="button" className="link-btn" onClick={(e) => { e.stopPropagation(); openTradeVoucher('XK', r.shortage_voucher_id!); }}>{r.shortage_voucher_no}</button>}
          {r.bin_move_no && <>{(r.surplus_voucher_id || r.shortage_voucher_id) && ', '}<button type="button" className="link-btn" onClick={(e) => { e.stopPropagation(); window.location.hash = '#/inventory/bin-moves'; }}>{r.bin_move_no}</button></>}
        </>
      ),
    },
    {
      key: 'status', title: 'Trạng thái', width: 120, align: 'center', value: (r) => (r.status !== 'done' ? 'Đang kiểm' : r.unposted ? 'Chờ ghi sổ' : 'Đã xử lý'),
      render: (r) => <span className={'badge ' + (r.status === 'done' && !r.unposted ? 'badge-ok' : 'badge-warn')}>{r.status !== 'done' ? 'Đang kiểm' : r.unposted ? 'Chờ ghi sổ' : 'Đã xử lý'}</span>,
    },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setCreating(true)}><Plus size={15} /> Kiểm kê mới</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEditId(sel.id)}><Pencil size={15} /> {sel?.status === 'done' ? 'Xem' : 'Nhập số thực tế'}</button>
        <button className="btn" disabled={!sel || !canEdit || sel.status === 'done'} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <span className="toolbar-sep" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={(r) => setEditId(r.id)} loading={loading}
          storageKey="stocktakes" exportName="Kiem ke kho" emptyText="Chưa có biên bản kiểm kê trong khoảng ngày đã chọn" />
      </div>
      {creating && <StocktakeCreate onClose={() => setCreating(false)} onDone={(id) => { setCreating(false); load(id); setEditId(id); }} />}
      {editId !== null && <StocktakeEditor id={editId} onClose={() => setEditId(null)} onChanged={() => load(editId)} />}
    </div>
  );
}

function StocktakeCreate({ onClose, onDone }: { onClose: () => void; onDone: (id: number) => void }) {
  const warehouses = useCatalog('warehouses');
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const [date, setDate] = useState<string | null>(isoToday());
  const [wh, setWh] = useState<number | null>(null);
  const [groupId, setGroupId] = useState<number | null>(null);
  const [desc, setDesc] = useState('');
  const [members, setMembers] = useState('');
  const [byBin, setByBin] = useState(false);
  const [err, setErr] = useState('');
  const hasBins = (warehouses.find((w) => w.id === wh)?.bin_count ?? 0) > 0;
  async function go() {
    if (!date || !wh) return setErr('Chọn ngày và kho kiểm kê.');
    try {
      const r = await post<{ id: number; stocktake_no: string; lines: number; items: number }>('/stocktakes', {
        date, warehouse_id: wh, group_id: groupId, description: desc.trim() || null, members: members.trim() || null, by_bin: byBin && hasBins,
      });
      toast(byBin && hasBins ? `Đã lập ${r.stocktake_no}: ${r.items} mặt hàng, ${r.lines} dòng theo vị trí.` : `Đã lập ${r.stocktake_no}: ${r.lines} mặt hàng có tồn sổ sách.`);
      onDone(r.id);
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title="Kiểm kê kho mới" onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Chụp tồn sổ sách của kho đến hết ngày kiểm kê.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={go}>Lập biên bản</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày kiểm kê</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Kho</span><Combo value={wh ? String(wh) : null} options={whOpts} onChange={(v) => setWh(v ? Number(v) : null)} /></label>
        <label className="fld"><span>Nhóm hàng</span><GroupSelect value={groupId} onChange={setGroupId} /></label>
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={desc} placeholder="VD: Kiểm kê cuối năm" onChange={(e) => setDesc(e.target.value)} /></label>
        <label className="fld span3"><span>Thành phần kiểm kê</span><input className="inp" value={members} placeholder="VD: Thủ kho, kế toán kho, trưởng bộ phận" onChange={(e) => setMembers(e.target.value)} /></label>
        <label className="fld span3 fld-check" title={hasBins ? '' : 'Kho chưa khai báo vị trí (danh mục Vị trí trong kho)'}>
          <input type="checkbox" checked={byBin && hasBins} disabled={!hasBins} onChange={(e) => setByBin(e.target.checked)} />
          Kiểm kê theo vị trí (ngăn / kệ) — đếm từng vị trí; hàng để nhầm vị trí tự lập phiếu điều chuyển vị trí
        </label>
      </div>
    </Dialog>
  );
}

export function StocktakeEditor({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const items = useCatalog('items');
  const bins = useCatalog('warehouse-bins');
  const [addBin, setAddBin] = useState<string | null>(null);
  const [d, setD] = useState<StDetail | null>(null);
  const [lines, setLines] = useState<StLine[]>([]);
  const [desc, setDesc] = useState('');
  const [members, setMembers] = useState('');
  const [addItem, setAddItem] = useState<string | null>(null);
  const [filter, setFilter] = useState<'all' | 'todo' | 'diff'>('all');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const done = d?.header.status === 'done';
  const hidden = !!d?.blind_hidden;

  const load = useCallback(async () => {
    try {
      const r = await get<StDetail>(`/stocktakes/${id}`);
      setD(r);
      setLines(r.lines.map((l) => ({ ...l, system_qty: Number(l.system_qty), actual_qty: l.actual_qty === null ? null : Number(l.actual_qty) })));
      setDesc(r.header.description ?? '');
      setMembers(r.header.members ?? '');
    } catch (e) {
      setErr(errorText(e));
    }
  }, [id]);
  useEffect(() => {
    load();
  }, [load]);

  const byBin = !!d?.header.by_bin;
  const binId = addBin ? Number(addBin) : null;
  const itemOpts = useMemo<ComboOption[]>(
    () => items.filter((i) => i.is_active && i.item_type !== 'service' && !lines.some((l) => l.item_id === i.id && (l.bin_id ?? null) === binId))
      .map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })),
    [items, lines, binId],
  );
  const binOpts = useMemo<ComboOption[]>(() => bins.filter((b) => b.warehouse_id === d?.header.warehouse_id && b.is_active)
    .map((b) => ({ value: String(b.id), code: b.code, label: b.name ?? b.code })), [bins, d]);
  const setLine = (key: string, patch: Partial<StLine>) => setLines((ls) => ls.map((l) => (lineKey(l) === key ? { ...l, ...patch } : l)));
  const cost = (l: StLine) => Number(l.unit_cost ?? 0);
  const diffQty = (l: StLine) => (l.actual_qty === null ? 0 : l.actual_qty - l.system_qty);
  const shown = lines.filter((l) => filter === 'all' || (filter === 'todo' ? l.actual_qty === null : l.actual_qty !== null && diffQty(l) !== 0));
  // Thừa / thiếu theo chênh lệch ròng từng mặt hàng (theo vị trí: thừa chỗ này thiếu chỗ kia là để nhầm vị trí, không có giá trị).
  const byItem = useMemo(() => {
    const m = new Map<number, { dq: number; sq: number; sv: number; fallback: number }>();
    for (const l of lines) {
      const x = m.get(l.item_id) ?? { dq: 0, sq: 0, sv: 0, fallback: cost(l) };
      x.dq += diffQty(l); x.sq += Number(l.system_qty); x.sv += Number(l.system_value);
      m.set(l.item_id, x);
    }
    return [...m.values()].map((x) => ({ dq: x.dq, cost: x.sq > 0 && x.sv > 0 ? Math.round((x.sv / x.sq) * 100) / 100 : x.fallback }));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [lines]);
  const surplus = byItem.reduce((s, x) => s + Math.max(x.dq, 0) * x.cost, 0);
  const shortage = byItem.reduce((s, x) => s + Math.max(-x.dq, 0) * x.cost, 0);
  const todo = lines.filter((l) => l.actual_qty === null).length;

  async function save(silent = false) {
    await put(`/stocktakes/${id}`, {
      description: desc.trim() || null, members: members.trim() || null,
      lines: lines.map((l) => ({ item_id: l.item_id, bin_id: l.bin_id ?? null, actual_qty: l.actual_qty, note: l.note || null })),
    });
    if (!silent) toast('Đã lưu số kiểm kê.');
    onChanged();
  }
  async function doSave() {
    setBusy(true);
    setErr('');
    try {
      await save();
      await load();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function finish() {
    setErr('');
    if (todo > 0) return setErr(`Còn ${todo} dòng chưa nhập số thực tế.`);
    if (hidden) return setErr('Đếm mù: bấm Lưu để hiện số sổ sách, xem chênh lệch trước khi xử lý.');
    // Theo vị trí: chênh lệch thật của mặt hàng = cộng các vị trí; phần còn lại là để nhầm vị trí (phiếu điều chuyển).
    const net = new Map<number, number>();
    lines.forEach((l) => net.set(l.item_id, (net.get(l.item_id) ?? 0) + diffQty(l)));
    const nPlus = [...net.values()].filter((v) => v > 0).length;
    const nMinus = [...net.values()].filter((v) => v < 0).length;
    const nMoved = byBin ? [...net.keys()].filter((k) => lines.some((l) => l.item_id === k && diffQty(l) > 0) && lines.some((l) => l.item_id === k && diffQty(l) < 0)).length : 0;
    let postNow = true;
    if (!(await confirmDialog(<>
      <p>Xử lý chênh lệch biên bản <b>{d?.header.stocktake_no}</b>:</p>
      <p>{nPlus > 0 ? <>Phiếu nhập kho hàng thừa ({nPlus} mặt hàng, khoảng {fmtMoney(surplus)}) — Nợ TK kho / Có 3381.</> : 'Không có hàng thừa.'}<br />
        {nMinus > 0 ? <>Phiếu xuất kho hàng thiếu ({nMinus} mặt hàng, khoảng {fmtMoney(shortage)}) — Nợ 1381 / Có TK kho.</> : 'Không có hàng thiếu.'}
        {byBin && <><br />{nMoved > 0 ? <>Phiếu điều chuyển vị trí cho {nMoved} mặt hàng thừa ở vị trí này, thiếu ở vị trí khác (không hạch toán).</> : 'Không có hàng để nhầm vị trí.'}</>}</p>
      <p><label className="chk"><input type="checkbox" defaultChecked onChange={(e) => { postNow = e.target.checked; }} /> Ghi sổ phiếu ngay (bỏ chọn khi phiếu phải duyệt: lập nháp, gửi duyệt rồi ghi sổ)</label></p>
      <p className="muted small">Biên bản khoá lại sau khi xử lý.</p>
    </>, { title: 'Xử lý chênh lệch kiểm kê', okText: 'Lập phiếu' }))) return;
    setBusy(true);
    try {
      await save(true);
      const r = await post<{ surplus_voucher_no: string | null; shortage_voucher_no: string | null; bin_move_no: string | null }>(`/stocktakes/${id}/finish`, { post: postNow });
      toast(`Đã xử lý: ${[r.surplus_voucher_no, r.shortage_voucher_no, r.bin_move_no].filter(Boolean).join(', ') || 'không có chênh lệch'}.`);
      onChanged();
      await load();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  /** Ghi sổ cả phiếu thừa và phiếu thiếu đang nháp (máy chủ ghi sổ cả bộ khi ghi một phiếu). */
  async function postDocs() {
    const x = d?.header;
    const vid = x?.surplus_voucher_id ?? x?.shortage_voucher_id;
    if (!vid) return;
    setErr('');
    setBusy(true);
    try {
      await post(`/trade-vouchers/${vid}/post`);
      toast('Đã ghi sổ phiếu xử lý chênh lệch.');
      onChanged();
      await load();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  async function undo() {
    const x = d?.header;
    if (!x) return;
    const docs = [x.surplus_voucher_no, x.shortage_voucher_no, x.bin_move_no].filter(Boolean).join(', ');
    if (!(await confirmDialog(<>Huỷ xử lý biên bản <b>{x.stocktake_no}</b>?{docs && <> Các phiếu <b>{docs}</b> bị xoá;</>} biên bản về trạng thái đang kiểm, giữ nguyên số đã đếm.</>,
      { danger: true, okText: 'Huỷ xử lý' }))) return;
    setErr('');
    setBusy(true);
    try {
      await post(`/stocktakes/${id}/undo`, {});
      toast(`Đã huỷ xử lý ${x.stocktake_no}.`);
      onChanged();
      await load();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  const h = d?.header;
  return (
    <Dialog title={h ? `${h.cycle ? 'Kiểm kê luân phiên' : 'Kiểm kê'} ${h.stocktake_no} — kho ${h.warehouse_code}${byBin ? ' theo vị trí' : ''}${h.blind ? ' · đếm mù' : ''} · ${fmtDate(h.stocktake_date)}${done ? (h.unposted ? ' (đã lập phiếu, chờ ghi sổ)' : ' (đã xử lý)') : ''}` : 'Kiểm kê kho'} onClose={onClose}
      width="min(1180px, calc(96vw / var(--z, 1)))" bodyClass="voucher-body"
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{hidden ? 'Đếm mù — số sổ sách hiện khi đã nhập đủ số thực tế và lưu' : <>Thừa {fmtMoney(surplus)} · thiếu {fmtMoney(shortage)}{todo > 0 ? ` · còn ${todo} dòng chưa đếm` : ''}{byBin ? ' · theo từng vị trí (cộng các vị trí mới là chênh lệch thật)' : ''}</>}{h?.cycle ? ' · dòng vượt dung sai của nhóm phải ghi nguyên nhân / kết quả đếm lại' : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        {done && h?.unposted && <button className="btn btn-primary" disabled={busy || !can('voucher.post')} onClick={postDocs}><BookCheck size={15} /> Ghi sổ</button>}
        {done && <button className="btn btn-danger" disabled={busy || !can('voucher.post')} onClick={undo}><Undo2 size={15} /> Huỷ xử lý</button>}
        {!done && <button className="btn" disabled={busy || !can('voucher.edit')} onClick={doSave}><Save size={15} /> Lưu</button>}
        {!done && <button className="btn btn-primary" disabled={busy || !can('voucher.post')} onClick={finish}><ClipboardCheck size={15} /> Xử lý chênh lệch</button>}
      </>}>
      <div className="form-grid">
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={desc} disabled={done} onChange={(e) => setDesc(e.target.value)} /></label>
        <label className="fld"><span>Thành phần kiểm kê</span><input className="inp" value={members} disabled={done} onChange={(e) => setMembers(e.target.value)} /></label>
      </div>
      <div className="toolbar" style={{ padding: '6px 0' }}>
        {!done && !hidden && <button className="btn btn-sm" onClick={() => setLines((ls) => ls.map((l) => (l.actual_qty === null ? { ...l, actual_qty: l.system_qty } : l)))}><CheckCheck size={14} /> Dòng chưa đếm = sổ sách</button>}
        {!done && byBin && (
          <span style={{ width: 170 }} title="Vị trí của dòng thêm (để trống = chưa xếp vị trí)">
            <Combo value={addBin} options={binOpts} placeholder="Vị trí dòng thêm…" allowClear showValue dropdownWidth={300} onChange={setAddBin} />
          </span>
        )}
        {!done && (
          <span style={{ width: 320 }}>
            <Combo value={addItem} options={itemOpts} placeholder={byBin ? 'Thêm mặt hàng có thực tế ở vị trí này…' : 'Thêm mặt hàng có thực tế nhưng sổ sách không có tồn…'} dropdownWidth={440}
              onChange={(v) => {
                const it = items.find((x) => String(x.id) === v);
                const b = bins.find((x) => x.id === binId);
                // Tồn sổ sách của vị trí mới: máy chủ tính khi lưu (dòng mới mặc định 0).
                if (it) setLines((ls) => [...ls, { item_id: it.id, item_code: it.code, item_name: it.name, unit: it.unit, group_name: null, cost_method: it.cost_method ?? 'average', system_qty: 0, system_value: 0, unit_cost: Number(it.purchase_price) || 0, actual_qty: null, note: null, bin_id: byBin ? binId : null, bin_code: byBin ? b?.code ?? null : null, bin_name: byBin ? b?.name ?? null : null }]);
                setAddItem(null);
              }} />
          </span>
        )}
        <span className="toolbar-sep" />
        <select className="inp tb-select" value={filter} onChange={(e) => setFilter(e.target.value as typeof filter)} aria-label="Lọc dòng">
          <option value="all">Tất cả ({lines.length})</option>
          <option value="todo">Chưa đếm ({todo})</option>
          <option value="diff">Có chênh lệch ({lines.filter((l) => l.actual_qty !== null && diffQty(l) !== 0).length})</option>
        </select>
      </div>
      <div className="lines">
        <table className="lines-table">
          <thead><tr>
            <th style={{ width: 90 }}>Mã hàng</th><th>Tên hàng</th><th style={{ width: 56 }}>ĐVT</th>{byBin && <th style={{ width: 120 }}>Vị trí</th>}<th className="num" style={{ width: 100 }}>Sổ sách</th>
            <th className="num" style={{ width: 120 }}>Thực tế</th><th className="num" style={{ width: 90 }}>Chênh lệch</th><th className="num" style={{ width: 110 }}>Đơn giá vốn</th>
            <th className="num" style={{ width: 120 }}>Giá trị lệch</th><th style={{ width: 200 }}>Ghi chú</th>
          </tr></thead>
          <tbody>
            {shown.map((l) => {
              const dq = diffQty(l);
              return (
                <tr key={lineKey(l)} className={l.actual_qty !== null && dq !== 0 && !hidden ? 'row-overdue' : ''}>
                  <td>{l.item_code}{l.abc_class ? <span className="tag" style={{ marginLeft: 4 }} title="Nhóm ABC lúc lập biên bản">{l.abc_class}</span> : null}</td><td>{l.item_name}{l.cost_method === 'specific' ? <span className="muted small"> · đích danh</span> : null}</td><td>{l.unit}</td>
                  {byBin && <td title={l.bin_name ?? ''}>{l.bin_code ?? <span className="muted">Chưa xếp vị trí</span>}</td>}
                  <td className="num">{hidden ? <span className="muted">ẩn</span> : fmtMoney(l.system_qty, 3)}</td>
                  <td>{done ? <div className="num">{l.actual_qty === null ? '' : fmtMoney(l.actual_qty, 3)}</div>
                    : <MoneyInput value={l.actual_qty} decimals={3} onChange={(v) => setLine(lineKey(l), { actual_qty: v })} />}</td>
                  <td className="num">{l.actual_qty === null || hidden ? '' : dq > 0 ? `+${fmtMoney(dq, 3)}` : fmtMoney(dq, 3)}</td>
                  <td className="num">{hidden ? '' : fmtMoney(cost(l))}</td>
                  <td className="num">{dq !== 0 && !hidden ? fmtMoney(dq * cost(l)) : ''}</td>
                  <td>{done ? l.note : <input className="inp" value={l.note ?? ''} onChange={(e) => setLine(lineKey(l), { note: e.target.value })} />}</td>
                </tr>
              );
            })}
            {shown.length === 0 && <tr><td colSpan={byBin ? 10 : 9} className="muted center pad">{d ? 'Không có dòng.' : 'Đang tải…'}</td></tr>}
          </tbody>
        </table>
      </div>
      {done && h && (
        <div className="muted small pad">
          Đã xử lý: {h.surplus_voucher_no ? <button type="button" className="link-btn" onClick={() => openTradeVoucher('NK', h.surplus_voucher_id!)}>{h.surplus_voucher_no}</button> : 'không có hàng thừa'}
          {' · '}{h.shortage_voucher_no ? <button type="button" className="link-btn" onClick={() => openTradeVoucher('XK', h.shortage_voucher_id!)}>{h.shortage_voucher_no}</button> : 'không có hàng thiếu'}
          {byBin && <>{' · '}{h.bin_move_no ? <>điều chuyển vị trí <button type="button" className="link-btn" onClick={() => { window.location.hash = '#/inventory/bin-moves'; onClose(); }}>{h.bin_move_no}</button></> : 'không có hàng để nhầm vị trí'}</>}
        </div>
      )}
    </Dialog>
  );
}

// ================================================================ Tồn kho theo kho

type SbwRow = {
  item_id: number; item_code: string; item_name: string; unit: string; group_name: string | null; min_stock: number; warehouse_min: number;
  warehouse_id: number; warehouse_code: string; warehouse_name: string; quantity: number; value: number;
  plant_id: number | null; plant_code: string | null;
};
type Pivot = { item_id: number; item_code: string; item_name: string; unit: string; group_name: string | null; min_stock: number; total: number; value: number; [wh: string]: unknown };

export function StockByWarehouseScreen() {
  const [date, setDate] = useState<string | null>(isoToday());
  const [groupId, setGroupId] = useState<number | null>(null);
  const [plantId, setPlantId] = useState<number | null>(null);
  const [byPlant, setByPlant] = useState(false);
  const multi = usePlants().enabled;
  const [data, setData] = useState<SbwRow[]>([]);
  const [loading, setLoading] = useState(false);
  async function load() {
    setLoading(true);
    try {
      setData(await get<SbwRow[]>('/reports/stock-by-warehouse', { date, groupId, plantId: plantId ?? undefined }));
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
  // Gộp theo nhà máy: mỗi nhà máy một cột (cộng các kho của nhà máy), như xem tồn theo cấp nhà máy → kho.
  const plantMode = multi && byPlant;
  const colKey = (r: SbwRow) => (plantMode ? r.plant_id ?? 0 : r.warehouse_id);
  const whs = useMemo(() => [...new Map(data.map((r) => [colKey(r), { warehouse_id: colKey(r), warehouse_code: plantMode ? r.plant_code ?? '(chưa gắn)' : r.warehouse_code }])).values()]
    .sort((a, b) => a.warehouse_code.localeCompare(b.warehouse_code)), [data, plantMode]); // eslint-disable-line react-hooks/exhaustive-deps
  const rows = useMemo<Pivot[]>(() => {
    const m = new Map<number, Pivot>();
    for (const r of data) {
      const p = m.get(r.item_id) ?? { item_id: r.item_id, item_code: r.item_code, item_name: r.item_name, unit: r.unit, group_name: r.group_name, min_stock: Number(r.min_stock), total: 0, value: 0 };
      const k = colKey(r);
      p[`w${k}`] = Number(p[`w${k}`] ?? 0) + Number(r.quantity);
      p[`m${k}`] = Number(p[`m${k}`] ?? 0) + Number(r.warehouse_min);
      p.total += Number(r.quantity);
      p.value += Number(r.value);
      m.set(r.item_id, p);
    }
    return [...m.values()];
  }, [data, plantMode]); // eslint-disable-line react-hooks/exhaustive-deps
  const columns = useMemo<Column<Pivot>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 220 },
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'group_name', title: 'Nhóm', width: 130 },
    ...whs.map((w) => ({ key: `w${w.warehouse_id}`, title: w.warehouse_code, type: 'number', decimals: 3, width: 100, total: true,
      cellClass: (r: Pivot) => (Number(r[`m${w.warehouse_id}`] ?? 0) > Number(r[`w${w.warehouse_id}`] ?? 0) ? 'text-err' : undefined) }) as Column<Pivot>),
    {
      key: 'total', title: 'Tổng tồn', type: 'number', decimals: 3, width: 100, total: true,
      cellClass: (r) => (r.min_stock > 0 && r.total < r.min_stock ? 'text-err' : undefined),
    },
    { key: 'value', title: 'Giá trị', type: 'money', width: 130, total: true },
  ], [whs]);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <GroupSelect value={groupId} onChange={setGroupId} />
        <PlantFilter value={plantId} onChange={setPlantId} />
        {multi && <label className="tb-field"><input type="checkbox" checked={byPlant} onChange={(e) => setByPlant(e.target.checked)} data-testid="sbw-by-plant" /> Gộp theo nhà máy</label>}
        <button className="btn btn-primary" onClick={load}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <span className="muted small">{plantMode ? 'Mỗi nhà máy một cột (cộng các kho của nhà máy);' : 'Mỗi kho một cột;'} tô đỏ khi dưới tồn tối thiểu của kho, của cả đơn vị.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.item_id} totalsOnTop loading={loading} storageKey="inventory/by-warehouse"
          exportName={`Ton kho theo kho ${date}`} emptyText="Không có tồn kho" />
      </div>
    </div>
  );
}

// ================================================================ Hàng chậm luân chuyển

type SlowRow = {
  item_id: number; item_code: string; item_name: string; unit: string; group_name: string | null; quantity: number; value: number;
  last_in: string | null; last_out: string | null; out_12m: number; idle_days: number; months_of_stock: number | null;
};

export function SlowMovingScreen() {
  const [date, setDate] = useState<string | null>(isoToday());
  const [days, setDays] = useState<number | null>(90);
  const [groupId, setGroupId] = useState<number | null>(null);
  const [rows, setRows] = useState<SlowRow[]>([]);
  const [loading, setLoading] = useState(false);
  async function load() {
    setLoading(true);
    try {
      setRows(await get<SlowRow[]>('/reports/slow-moving', { date, days: days ?? 0, groupId }));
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
  const columns = useMemo<Column<SlowRow>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 90 },
    { key: 'item_name', title: 'Tên hàng', width: 220 },
    { key: 'unit', title: 'ĐVT', width: 56 },
    { key: 'group_name', title: 'Nhóm', width: 130 },
    { key: 'quantity', title: 'Tồn', type: 'number', decimals: 3, width: 90 },
    { key: 'value', title: 'Giá trị tồn', type: 'money', width: 130, total: true },
    { key: 'last_in', title: 'Nhập gần nhất', type: 'date', width: 104 },
    { key: 'last_out', title: 'Xuất gần nhất', type: 'date', width: 104 },
    {
      key: 'idle_days', title: 'Không xuất (ngày)', type: 'number', width: 120,
      cellClass: (r) => (r.idle_days >= 365 ? 'text-err' : undefined),
    },
    { key: 'out_12m', title: 'Xuất 12 tháng', type: 'number', decimals: 3, width: 104 },
    { key: 'months_of_stock', title: 'Đủ bán (tháng)', type: 'number', decimals: 1, width: 104 },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <label className="tb-field">Không xuất từ <span style={{ width: 70 }}><MoneyInput value={days} decimals={0} onChange={setDays} /></span> ngày</label>
        <GroupSelect value={groupId} onChange={setGroupId} />
        <button className="btn btn-primary" onClick={load}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <span className="muted small">
          {rows.length} mặt hàng, giá trị {fmtMoney(rows.reduce((s, r) => s + Number(r.value), 0))}. Chưa xuất lần nào thì tính từ lần nhập gần nhất (hoặc ngày bắt đầu dùng phần mềm); chuyển kho không tính là xuất.
        </span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.item_id} totalsOnTop loading={loading} storageKey="inventory/slow-moving"
          exportName={`Hang cham luan chuyen ${date}`} emptyText="Không có hàng tồn lâu không xuất" />
      </div>
    </div>
  );
}
