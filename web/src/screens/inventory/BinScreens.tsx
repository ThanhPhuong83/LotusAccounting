import { useCallback, useEffect, useMemo, useState } from 'react';
import { BookOpen, Pencil, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { openTradeVoucher } from '../trade/tradeTypes';

/* Vị trí trong kho (148): phiếu điều chuyển vị trí, tồn kho theo vị trí, sổ chi tiết vị trí. */

const qty = (v: number) => fmtMoney(v, Number.isInteger(v) ? 0 : 3);

function useBinOptions() {
  const warehouses = useCatalog('warehouses');
  const bins = useCatalog('warehouse-bins');
  const items = useCatalog('items');
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active && (w.bin_count ?? 0) > 0)
    .map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && i.item_type !== 'service')
    .map((i) => ({ value: String(i.id), code: i.code, label: `${i.name} · ${i.unit}` })), [items]);
  return { warehouses, bins, items, whOpts, itemOpts };
}

// ================================================================ Phiếu điều chuyển vị trí

type MoveRow = {
  id: number; move_no: string; move_date: string; warehouse_id: number; warehouse_code: string; warehouse_name: string; description: string | null;
  line_count: number; quantity: number; created_by_name: string | null;
};
type MoveLine = { item_id: number | null; from_bin_id: number | null; to_bin_id: number | null; quantity: number | null; note: string | null };
type MoveDetail = { header: MoveRow; lines: (MoveLine & { item_code: string; item_name: string; unit: string; from_bin_code: string | null; to_bin_code: string | null })[] };

export function BinMoveScreen() {
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<MoveRow[]>([]);
  const [sel, setSel] = useState<MoveRow | null>(null);
  const [detail, setDetail] = useState<MoveDetail | null>(null);
  const [loading, setLoading] = useState(false);
  const [edit, setEdit] = useState<number | 'new' | null>(null);
  const canEdit = can('voucher.edit');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<MoveRow[]>('/bin-moves', { from, to });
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
  useEffect(() => {
    if (!sel) { setDetail(null); return; }
    get<MoveDetail>(`/bin-moves/${sel.id}`).then(setDetail, (e) => toast(errorText(e), 'error'));
  }, [sel]);

  async function remove(r: MoveRow) {
    if (!(await confirmDialog(<>Xoá phiếu điều chuyển vị trí <b>{r.move_no}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/bin-moves/${r.id}`);
      toast('Đã xoá phiếu.', 'ok');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns: Column<MoveRow>[] = [
    { key: 'move_date', title: 'Ngày', type: 'date', width: 96 },
    { key: 'move_no', title: 'Số phiếu', width: 120 },
    { key: 'warehouse_code', title: 'Kho', width: 80 },
    { key: 'description', title: 'Diễn giải', width: 280 },
    { key: 'line_count', title: 'Số dòng', type: 'number', decimals: 0, width: 76 },
    { key: 'quantity', title: 'Tổng SL', type: 'number', decimals: 3, width: 100, total: true },
    { key: 'created_by_name', title: 'Người lập', width: 150 },
  ];
  return (
    <div className="split">
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label></span>
        <button className="btn" onClick={() => load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        {canEdit && <button className="btn btn-primary" onClick={() => setEdit('new')}><Plus size={14} /> Lập phiếu</button>}
        {canEdit && <button className="btn" disabled={!sel} onClick={() => sel && setEdit(sel.id)}><Pencil size={14} /> Sửa</button>}
        {canEdit && <button className="btn" disabled={!sel} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Xoá</button>}
        <span className="toolbar-sep" />
        <span className="muted small">Chuyển hàng giữa các vị trí trong cùng kho (chỉ số lượng, không hạch toán). Để trống vị trí đi = xếp hàng chưa có vị trí.</span>
      </div>
      <div className="split-fill" style={{ display: 'grid', gridTemplateRows: '1fr auto', gap: 8 }}>
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={(r) => canEdit && setEdit(r.id)}
          loading={loading} storageKey="inventory/bin-moves" exportName="Dieu chuyen vi tri" emptyText="Chưa có phiếu điều chuyển vị trí" />
        {detail && (
          <div className="card" style={{ maxHeight: 260, overflow: 'auto' }}>
            <table className="lines-table">
              <thead><tr><th>#</th><th>Mã hàng</th><th>Tên hàng</th><th>ĐVT</th><th>Từ vị trí</th><th>Đến vị trí</th><th className="num">Số lượng</th><th>Ghi chú</th></tr></thead>
              <tbody>
                {detail.lines.map((l, i) => (
                  <tr key={i}>
                    <td className="muted center">{i + 1}</td><td>{l.item_code}</td><td>{l.item_name}</td><td>{l.unit}</td>
                    <td>{l.from_bin_code ?? <span className="muted">Chưa xếp vị trí</span>}</td>
                    <td>{l.to_bin_code ?? <span className="muted">Chưa xếp vị trí</span>}</td>
                    <td className="num">{qty(Number(l.quantity))}</td><td>{l.note}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      {edit !== null && (
        <BinMoveDialog id={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={(id) => { setEdit(null); load(id); }} />
      )}
    </div>
  );
}

function BinMoveDialog({ id, onClose, onSaved }: { id: number | null; onClose: () => void; onSaved: (id: number) => void }) {
  const { bins, whOpts, itemOpts } = useBinOptions();
  const [no, setNo] = useState('');
  const [date, setDate] = useState<string | null>(isoToday());
  const [wh, setWh] = useState<number | null>(null);
  const [desc, setDesc] = useState('');
  const [lines, setLines] = useState<MoveLine[]>([{ item_id: null, from_bin_id: null, to_bin_id: null, quantity: null, note: null }]);
  const [stock, setStock] = useState<Map<string, number>>(new Map());
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    if (id === null) return;
    get<MoveDetail>(`/bin-moves/${id}`).then((d) => {
      setNo(d.header.move_no); setDate(d.header.move_date.slice(0, 10)); setWh(d.header.warehouse_id); setDesc(d.header.description ?? '');
      setLines(d.lines.map((l) => ({ item_id: l.item_id, from_bin_id: l.from_bin_id, to_bin_id: l.to_bin_id, quantity: Number(l.quantity), note: l.note })));
    }, (e) => toast(errorText(e), 'error'));
  }, [id]);
  useEffect(() => {
    if (!date) return;
    get<{ bin_id: number; item_id: number; quantity: number }[]>('/warehouse-bins/on-hand', { date }).then(
      (rows) => setStock(new Map(rows.map((r) => [`${r.item_id}:${r.bin_id}`, Number(r.quantity)]))), () => undefined);
  }, [date]);

  const binOpts = (itemId: number | null): ComboOption[] => bins.filter((b) => b.warehouse_id === wh && b.is_active).map((b) => {
    const q = itemId ? stock.get(`${itemId}:${b.id}`) ?? 0 : 0;
    return { value: String(b.id), code: b.code, label: `${b.name ?? b.code} · tồn ${qty(q)}` };
  });
  const setLine = (i: number, p: Partial<MoveLine>) => setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...p } : l)));

  async function save() {
    const clean = lines.filter((l) => l.item_id);
    if (!wh) { toast('Chọn kho.', 'error'); return; }
    if (clean.length === 0) { toast('Nhập ít nhất một dòng.', 'error'); return; }
    setSaving(true);
    try {
      const body = { move_no: no.trim() || null, move_date: date, warehouse_id: wh, description: desc.trim() || null, lines: clean };
      const r = id === null ? await post<{ id: number; move_no: string }>('/bin-moves', body) : await put<{ id: number; move_no: string }>(`/bin-moves/${id}`, body);
      toast(`Đã lưu phiếu ${r.move_no}.`, 'ok');
      onSaved(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setSaving(false);
    }
  }

  return (
    <Dialog title={id === null ? 'Lập phiếu điều chuyển vị trí' : `Sửa phiếu điều chuyển vị trí ${no}`} onClose={onClose} width={980}
      footer={<>
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={saving} onClick={save}><Save size={14} /> Lưu</button>
      </>}>
      <div className="form-grid" style={{ gridTemplateColumns: '140px 150px 220px 1fr', gap: 8, marginBottom: 10 }}>
        <label className="fld"><span>Số phiếu</span><input className="inp" value={no} maxLength={30} placeholder="Tự cấp" onChange={(e) => setNo(e.target.value)} /></label>
        <label className="fld"><span>Ngày</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Kho</span>
          <Combo value={wh ? String(wh) : null} options={whOpts} showValue dropdownWidth={300} placeholder="Kho có khai báo vị trí…"
            onChange={(v) => { setWh(v ? Number(v) : null); setLines((ls) => ls.map((l) => ({ ...l, from_bin_id: null, to_bin_id: null }))); }} />
        </label>
        <label className="fld"><span>Diễn giải</span><input className="inp" value={desc} maxLength={500} onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      <table className="lines-table">
        <thead>
          <tr>
            <th style={{ width: 32 }}>#</th><th style={{ width: 260 }}>Mặt hàng</th><th style={{ width: 170 }}>Từ vị trí</th><th style={{ width: 170 }}>Đến vị trí</th>
            <th style={{ width: 110 }} className="num">Số lượng</th><th>Ghi chú</th><th style={{ width: 32 }} />
          </tr>
        </thead>
        <tbody>
          {lines.map((l, i) => (
            <tr key={i}>
              <td className="muted center">{i + 1}</td>
              <td><Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} showValue dropdownWidth={420} placeholder="Mã hoặc tên hàng…"
                onChange={(v) => setLine(i, { item_id: v ? Number(v) : null })} /></td>
              <td><Combo value={l.from_bin_id ? String(l.from_bin_id) : null} options={binOpts(l.item_id)} showValue allowClear dropdownWidth={300} placeholder="Chưa xếp vị trí"
                onChange={(v) => setLine(i, { from_bin_id: v ? Number(v) : null })} /></td>
              <td><Combo value={l.to_bin_id ? String(l.to_bin_id) : null} options={binOpts(l.item_id)} showValue allowClear dropdownWidth={300} placeholder="Chưa xếp vị trí"
                onChange={(v) => setLine(i, { to_bin_id: v ? Number(v) : null })} /></td>
              <td><MoneyInput value={l.quantity} decimals={3} onChange={(v) => setLine(i, { quantity: v })} /></td>
              <td><input className="inp" value={l.note ?? ''} maxLength={500} onChange={(e) => setLine(i, { note: e.target.value || null })} /></td>
              <td><button className="icon-btn" title="Xoá dòng" onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><Trash2 size={14} /></button></td>
            </tr>
          ))}
        </tbody>
      </table>
      <button className="btn" style={{ marginTop: 6 }} onClick={() => setLines((ls) => [...ls, { item_id: null, from_bin_id: null, to_bin_id: null, quantity: null, note: null }])}>
        <Plus size={14} /> Thêm dòng
      </button>
    </Dialog>
  );
}

// ================================================================ Tồn kho theo vị trí + sổ chi tiết vị trí

type BinStockRow = {
  warehouse_id: number; warehouse_code: string; warehouse_name: string; bin_id: number | null; bin_code: string | null; bin_name: string | null;
  item_id: number; item_code: string; item_name: string; unit: string; group_name: string | null; quantity: number;
};
type LedgerLine = { date: string; doc: string; voucher_id: number | null; move_id: number | null; description: string | null; qty_in: number; qty_out: number; balance: number };
type Ledger = { opening: number; lines: LedgerLine[]; closing: number };

export function BinStockScreen() {
  const { bins, whOpts, itemOpts } = useBinOptions();
  const [date, setDate] = useState<string | null>(isoToday());
  const [wh, setWh] = useState<number | null>(null);
  const [binId, setBinId] = useState<number | null>(null);
  const [itemId, setItemId] = useState<number | null>(null);
  const [rows, setRows] = useState<BinStockRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<BinStockRow | null>(null);
  const [ledgerOf, setLedgerOf] = useState<BinStockRow | null>(null);

  async function load() {
    setLoading(true);
    try {
      setRows(await get<BinStockRow[]>('/reports/bin-stock', { date, warehouseId: wh, binId, itemId }));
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
  const binOpts = useMemo<ComboOption[]>(() => bins.filter((b) => !wh || b.warehouse_id === wh)
    .map((b) => ({ value: String(b.id), code: b.code, label: `${b.warehouse_code} · ${b.name ?? b.code}` })), [bins, wh]);
  const columns: Column<BinStockRow>[] = [
    { key: 'warehouse_code', title: 'Kho', width: 80 },
    { key: 'bin_code', title: 'Vị trí', width: 110, render: (r) => r.bin_code ?? <span className="muted">Chưa xếp vị trí</span> },
    { key: 'bin_name', title: 'Tên vị trí', width: 170 },
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 240 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'group_name', title: 'Nhóm', width: 130 },
    { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 110, total: true, cellClass: (r) => (Number(r.quantity) < 0 ? 'text-err' : undefined) },
  ];
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Đến ngày <DateInput value={date} onChange={setDate} /></label>
        <span style={{ width: 200 }}><Combo value={wh ? String(wh) : null} options={whOpts} showValue allowClear dropdownWidth={300} placeholder="Mọi kho"
          onChange={(v) => { setWh(v ? Number(v) : null); setBinId(null); }} /></span>
        <span style={{ width: 200 }}><Combo value={binId ? String(binId) : null} options={binOpts} showValue allowClear dropdownWidth={300} placeholder="Mọi vị trí"
          onChange={(v) => setBinId(v ? Number(v) : null)} /></span>
        <span style={{ width: 220 }}><Combo value={itemId ? String(itemId) : null} options={itemOpts} showValue allowClear dropdownWidth={420} placeholder="Mọi mặt hàng"
          onChange={(v) => setItemId(v ? Number(v) : null)} /></span>
        <button className="btn btn-primary" onClick={load}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!sel} onClick={() => sel && setLedgerOf(sel)}><BookOpen size={14} /> Sổ chi tiết vị trí</button>
        <span className="muted small">Bấm đúp một dòng để xem sổ chi tiết. "Chưa xếp vị trí": tồn đầu kỳ, hàng nhập / xuất không ghi vị trí.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => `${r.warehouse_id}:${r.bin_id ?? 0}:${r.item_id}`} totalsOnTop loading={loading}
          selectedKey={sel ? `${sel.warehouse_id}:${sel.bin_id ?? 0}:${sel.item_id}` : null} onSelect={setSel} onOpen={(r) => setLedgerOf(r)} storageKey="inventory/bin-stock" exportName={`Ton kho theo vi tri ${date}`} emptyText="Không có tồn theo vị trí" />
      </div>
      {ledgerOf && <BinLedgerDialog row={ledgerOf} to={date ?? isoToday()} onClose={() => setLedgerOf(null)} />}
    </div>
  );
}

function BinLedgerDialog({ row, to: initialTo, onClose }: { row: BinStockRow; to: string; onClose: () => void }) {
  const [from, setFrom] = useState<string | null>(`${initialTo.slice(0, 4)}-01-01`);
  const [to, setTo] = useState<string | null>(initialTo);
  const [data, setData] = useState<Ledger | null>(null);
  const load = useCallback(async () => {
    try {
      setData(await get<Ledger>('/reports/bin-ledger', {
        itemId: row.item_id, warehouseId: row.warehouse_id, binId: row.bin_id ?? undefined, unassigned: row.bin_id ? undefined : true, from, to,
      }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }, [row, from, to]);
  useEffect(() => {
    load();
  }, [load]);
  function open(l: LedgerLine) {
    if (l.voucher_id) {
      const t = l.doc.split(' ')[0];
      if (openTradeVoucher(t, l.voucher_id)) onClose();
    } else if (l.move_id) {
      window.location.hash = '#/inventory/bin-moves';
      onClose();
    }
  }
  return (
    <Dialog title={`Sổ chi tiết vị trí — ${row.item_code} ${row.item_name} · kho ${row.warehouse_code} · ${row.bin_code ?? 'chưa xếp vị trí'}`} onClose={onClose} width={900}
      footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div className="toolbar" style={{ padding: 0, marginBottom: 8 }}>
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={setTo} /></label></span>
      </div>
      {data && (
        <table className="lines-table" style={{ width: '100%', minWidth: 0, tableLayout: 'fixed' }}>
          <thead><tr><th style={{ width: 96 }}>Ngày</th><th style={{ width: 230 }}>Chứng từ</th><th>Diễn giải</th>
            <th className="num" style={{ width: 100 }}>Nhập</th><th className="num" style={{ width: 100 }}>Xuất</th><th className="num" style={{ width: 100 }}>Tồn</th></tr></thead>
          <tbody>
            <tr><td /><td colSpan={2}><b>Tồn đầu kỳ</b></td><td /><td /><td className="num"><b>{qty(Number(data.opening))}</b></td></tr>
            {data.lines.map((l, i) => (
              <tr key={i}>
                <td>{fmtDate(l.date)}</td>
                <td>{l.voucher_id || l.move_id ? <button className="link-btn" onClick={() => open(l)}>{l.doc}</button> : l.doc}</td>
                <td>{l.description}</td>
                <td className="num">{Number(l.qty_in) ? qty(Number(l.qty_in)) : ''}</td>
                <td className="num">{Number(l.qty_out) ? qty(Number(l.qty_out)) : ''}</td>
                <td className={'num' + (Number(l.balance) < 0 ? ' text-err' : '')}>{qty(Number(l.balance))}</td>
              </tr>
            ))}
            <tr><td /><td colSpan={2}><b>Tồn cuối kỳ</b></td>
              <td className="num"><b>{qty(data.lines.reduce((s, l) => s + Number(l.qty_in), 0))}</b></td>
              <td className="num"><b>{qty(data.lines.reduce((s, l) => s + Number(l.qty_out), 0))}</b></td>
              <td className="num"><b>{qty(Number(data.closing))}</b></td></tr>
          </tbody>
        </table>
      )}
    </Dialog>
  );
}
