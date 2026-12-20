import { useCallback, useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';

type Side = 'sale' | 'purchase';
type Row = {
  id: number; code: string; name: string; side: Side; partner_id: number | null; partner_code: string | null; partner_name: string | null;
  currency: string; valid_from: string | null; valid_to: string | null; note: string | null; is_active: boolean; item_count: number;
  channel_id: number | null; channel_name?: string | null; area_id: number | null; area_name?: string | null; outlet_type_id: number | null; outlet_type_name?: string | null;
};
type Opt = { id: number; code: string; name: string };
const toOpts = (xs: Opt[]): ComboOption[] => xs.map((x) => ({ value: String(x.id), code: x.code, label: x.name }));
/** Đối tượng của bảng giá bán theo kênh / khu vực / loại điểm bán (312). */
const targetText = (r: Row) => [r.channel_name && `Kênh ${r.channel_name}`, r.area_name && `Khu vực ${r.area_name}`, r.outlet_type_name].filter(Boolean).join(' · ');
type ItemRow = { id?: number; item_id: number | null; item_code?: string; item_name?: string; unit?: string; min_qty: number | null; price: number | null; discount_rate: number | null };
type Detail = { header: Row; items: ItemRow[] };

const emptyItem = (): ItemRow => ({ item_id: null, min_qty: null, price: null, discount_rate: null });

/**
 * Bảng giá bán / mua: giá theo khách hàng (nhà cung cấp) hoặc chung, theo số lượng tối thiểu, loại tiền, thời hạn.
 * Hoá đơn và đơn hàng tự lấy giá khi chọn hàng, đổi số lượng, đổi đối tượng; bảng riêng của đối tượng được ưu tiên,
 * rồi bảng giá bán theo kênh / khu vực / loại điểm bán của khách (bán hàng hiện trường), rồi bảng chung.
 */
export function PriceListScreen({ side }: { side: Side }) {
  const sale = side === 'sale';
  const title = sale ? 'Bảng giá bán' : 'Bảng giá mua';
  const [rows, setRows] = useState<Row[]>([]);
  const [sel, setSel] = useState<Row | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [loading, setLoading] = useState(false);
  const [editor, setEditor] = useState<{ id: number | null } | null>(null);
  const canEdit = can('cat.edit');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<Row[]>('/price-lists', { side });
      setRows(data);
      setSel((s) => data.find((r) => r.id === (selectId ?? s?.id)) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [side]);
  useEffect(() => { load(); }, [load]);

  useEffect(() => {
    if (!sel) return setDetail(null);
    let alive = true;
    get<Detail>(`/price-lists/${sel.id}`).then((d) => alive && setDetail(d), (e) => toast(errorText(e), 'error'));
    return () => { alive = false; };
  }, [sel]);

  async function remove(r: Row) {
    if (!(await confirmDialog(<>Xoá bảng giá <b>{r.code}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/price-lists/${r.id}`);
      toast('Đã xoá bảng giá.');
      setSel(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'code', title: 'Mã', width: 110, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Tên bảng giá', width: 260 },
    { key: 'partner_name', title: sale ? 'Khách hàng' : 'Nhà cung cấp', width: 240, value: (r) => r.partner_name ?? (targetText(r) || (sale ? 'Mọi khách hàng' : 'Mọi nhà cung cấp')) },
    { key: 'currency', title: 'Tiền', width: 60, align: 'center' },
    { key: 'valid_from', title: 'Từ ngày', type: 'date', width: 92 },
    { key: 'valid_to', title: 'Đến ngày', type: 'date', width: 92 },
    { key: 'item_count', title: 'Số dòng', type: 'number', decimals: 0, width: 80 },
    { key: 'note', title: 'Ghi chú', width: 220 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ], [sale]);

  const itemColumns = useMemo<Column<ItemRow>[]>(() => [
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 280 },
    { key: 'unit', title: 'ĐVT', width: 70 },
    { key: 'min_qty', title: 'Từ số lượng', type: 'number', decimals: 3, width: 110 },
    { key: 'price', title: 'Đơn giá', type: 'money', decimals: 2, width: 130 },
    { key: 'discount_rate', title: 'CK %', type: 'number', decimals: 2, width: 80 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditor({ id: null })}><Plus size={15} /> Mới</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditor({ id: sel.id })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <span className="muted small grow" style={{ marginLeft: 8 }}>
          Giá tự điền khi chọn hàng trên {sale ? 'đơn đặt hàng, hoá đơn bán' : 'đơn mua, hoá đơn mua'}: bảng riêng của đối tượng trước{sale && moduleOn('dms') ? ', rồi bảng theo kênh / khu vực / loại điểm bán,' : ''} bảng chung sau; mức số lượng cao nhất đạt được.
        </span>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel}
          onOpen={(r) => canEdit && setEditor({ id: r.id })} rowClass={(r) => (r.is_active ? undefined : 'row-inactive')}
          loading={loading} storageKey={'price-lists.' + side} exportName={title} emptyText={`Chưa có ${title.toLowerCase()}`} />
      </div>
      <div className="split-bottom">
        <div className="panel-title">
          Giá theo mặt hàng {detail && <span className="muted">— {detail.header.code} · {detail.header.currency}
            {detail.header.valid_from && ` · từ ${fmtDate(detail.header.valid_from)}`}{detail.header.valid_to && ` đến ${fmtDate(detail.header.valid_to)}`}</span>}
        </div>
        <DataGrid rows={detail?.items ?? []} columns={itemColumns} rowKey={(l) => l.id ?? 0} storageKey="price-list-items"
          exportName={`${title} - chi tiết`} defaultPageSize={50} emptyText={sel ? 'Đang tải…' : 'Chọn một bảng giá ở trên'} />
      </div>
      {editor && <PriceListEditor side={side} id={editor.id} onClose={() => setEditor(null)} onSaved={(id) => load(id)} />}
    </div>
  );
}

function PriceListEditor({ side, id, onClose, onSaved }: { side: Side; id: number | null; onClose: () => void; onSaved: (id: number) => void }) {
  const sale = side === 'sale';
  const partners = useCatalog('partners');
  const items = useCatalog('items');
  const currencies = useCatalog('currencies');
  const [head, setHead] = useState({
    code: '', name: '', partner_id: null as number | null, currency: 'VND', valid_from: null as string | null, valid_to: null as string | null,
    note: '', is_active: true, channel_id: null as number | null, area_id: null as number | null, outlet_type_id: null as number | null,
  });
  // Bảng giá bán theo kênh / khu vực / loại điểm bán — khi bật bán hàng hiện trường; người không có quyền xem DMS thấy danh sách trống.
  const targets = sale && moduleOn('dms');
  const [tOpts, setTOpts] = useState<{ ch: ComboOption[]; ar: ComboOption[]; ty: ComboOption[] }>({ ch: [], ar: [], ty: [] });
  useEffect(() => {
    if (!targets) return;
    void Promise.all([get<Opt[]>('/stat-codes').catch(() => []), get<Opt[]>('/dms/areas').catch(() => []), get<Opt[]>('/dms/outlet-types').catch(() => [])])
      .then(([ch, ar, ty]) => setTOpts({ ch: toOpts(ch), ar: toOpts(ar), ty: toOpts(ty) }));
  }, [targets]);
  const [lines, setLines] = useState<ItemRow[]>([emptyItem()]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (id === null) return;
    get<Detail>(`/price-lists/${id}`).then((d) => {
      const h = d.header;
      setHead({ code: h.code, name: h.name, partner_id: h.partner_id, currency: h.currency, valid_from: h.valid_from, valid_to: h.valid_to, note: h.note ?? '', is_active: h.is_active,
        channel_id: h.channel_id ?? null, area_id: h.area_id ?? null, outlet_type_id: h.outlet_type_id ?? null });
      setLines(d.items.map((x) => ({ ...x, min_qty: Number(x.min_qty) || null, price: Number(x.price), discount_rate: Number(x.discount_rate) || null })));
    }, (e) => setErr(errorText(e)));
  }, [id]);

  const partnerOpts = useMemo<ComboOption[]>(
    () => partners.filter((p) => p.is_active && (sale ? p.is_customer : p.is_supplier)).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    [partners, sale],
  );
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active).map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items]);
  const currencyOpts = useMemo<ComboOption[]>(() => currencies.filter((c) => c.kind !== 'gold').map((c) => ({ value: c.code, label: c.name })), [currencies]);
  const setLine = (i: number, patch: Partial<ItemRow>) => setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...patch } : l)));

  async function save() {
    setErr('');
    const clean = lines.filter((l) => l.item_id || l.price);
    if (!head.code.trim() || !head.name.trim()) return setErr('Nhập mã và tên bảng giá.');
    if (clean.length === 0) return setErr('Bảng giá chưa có mặt hàng.');
    const bad = clean.findIndex((l) => !l.item_id || l.price === null);
    if (bad >= 0) return setErr(`Dòng ${bad + 1}: cần mặt hàng và đơn giá.`);
    const body = {
      ...head, side, code: head.code.trim(), name: head.name.trim(), note: head.note || null,
      items: clean.map((l) => ({ item_id: l.item_id, min_qty: l.min_qty ?? 0, price: l.price, discount_rate: l.discount_rate ?? 0 })),
    };
    setBusy(true);
    try {
      const r = id === null ? await post<{ id: number }>('/price-lists', body) : await put<{ id: number }>(`/price-lists/${id}`, body);
      toast('Đã lưu bảng giá.');
      onSaved(r.id);
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog
      title={`${id === null ? 'Thêm' : 'Sửa'} ${sale ? 'bảng giá bán' : 'bảng giá mua'}`}
      onClose={onClose}
      width="min(980px, calc(96vw / var(--z, 1)))"
      bodyClass="voucher-body"
      footer={
        <>
          {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Cùng mặt hàng nhập nhiều dòng với "Từ số lượng" khác nhau để có giá theo bậc số lượng.</span>}
          <button className="btn" onClick={onClose}>Đóng</button>
          <button className="btn btn-primary" disabled={busy} onClick={save}><Save size={15} /> Lưu</button>
        </>
      }
    >
      <div className="form-grid">
        <label className="fld">
          <span>Mã bảng giá<i className="req">*</i></span>
          <input className="inp" value={head.code} autoFocus={id === null} placeholder="VD: BG-SI" onChange={(e) => setHead({ ...head, code: e.target.value })} />
        </label>
        <label className="fld span2">
          <span>Tên bảng giá<i className="req">*</i></span>
          <input className="inp" value={head.name} onChange={(e) => setHead({ ...head, name: e.target.value })} />
        </label>
        <label className="fld span2">
          <span>{sale ? 'Khách hàng' : 'Nhà cung cấp'}</span>
          <Combo value={head.partner_id ? String(head.partner_id) : null} options={partnerOpts} allowClear dropdownWidth={460}
            placeholder={sale ? 'Mọi khách hàng' : 'Mọi nhà cung cấp'} onChange={(v) => setHead({ ...head, partner_id: v ? Number(v) : null, ...(v ? { channel_id: null, area_id: null, outlet_type_id: null } : {}) })} />
        </label>
        {targets && <>
          <label className="fld">
            <span>Kênh (mã thống kê)</span>
            <Combo value={head.channel_id ? String(head.channel_id) : null} options={tOpts.ch} allowClear placeholder="Mọi kênh" disabled={!!head.partner_id}
              onChange={(v) => setHead({ ...head, channel_id: v ? Number(v) : null })} id="pl-channel" />
          </label>
          <label className="fld">
            <span>Khu vực (gồm khu vực con)</span>
            <Combo value={head.area_id ? String(head.area_id) : null} options={tOpts.ar} allowClear placeholder="Mọi khu vực" disabled={!!head.partner_id}
              onChange={(v) => setHead({ ...head, area_id: v ? Number(v) : null })} id="pl-area" />
          </label>
          <label className="fld">
            <span>Loại điểm bán</span>
            <Combo value={head.outlet_type_id ? String(head.outlet_type_id) : null} options={tOpts.ty} allowClear placeholder="Mọi loại" disabled={!!head.partner_id}
              onChange={(v) => setHead({ ...head, outlet_type_id: v ? Number(v) : null })} id="pl-type" />
          </label>
        </>}
        <label className="fld">
          <span>Loại tiền</span>
          <Combo value={head.currency} options={currencyOpts} showValue dropdownWidth={220} onChange={(v) => setHead({ ...head, currency: v ?? 'VND' })} />
        </label>
        <label className="fld">
          <span>Hiệu lực từ ngày</span>
          <DateInput value={head.valid_from} onChange={(v) => setHead({ ...head, valid_from: v })} />
        </label>
        <label className="fld">
          <span>Đến ngày</span>
          <DateInput value={head.valid_to} onChange={(v) => setHead({ ...head, valid_to: v })} />
        </label>
        <label className="fld span2">
          <span>Ghi chú</span>
          <input className="inp" value={head.note} onChange={(e) => setHead({ ...head, note: e.target.value })} />
        </label>
        <label className="fld fld-check">
          <input type="checkbox" checked={head.is_active} onChange={(e) => setHead({ ...head, is_active: e.target.checked })} /> Đang dùng
        </label>
      </div>
      <div className="lines">
        <table className="lines-table">
          <thead>
            <tr>
              <th style={{ width: 32 }}>#</th>
              <th>Mặt hàng</th>
              <th style={{ width: 120 }} className="num">Từ số lượng</th>
              <th style={{ width: 150 }} className="num">Đơn giá ({head.currency})</th>
              <th style={{ width: 90 }} className="num">CK %</th>
              <th style={{ width: 32 }} />
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => {
              const it = items.find((x) => x.id === l.item_id);
              return (
                <tr key={i}>
                  <td className="muted center">{i + 1}</td>
                  <td>
                    <Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} showValue dropdownWidth={440}
                      onChange={(v) => {
                        const x = items.find((k) => String(k.id) === v);
                        setLine(i, { item_id: x?.id ?? null, price: l.price ?? (x && head.currency === 'VND' ? Number(sale ? x.sale_price : x.purchase_price) || null : null) });
                      }} />
                    <div className="acc-hint">{it ? `${it.name} · ${it.unit}` : ''}</div>
                  </td>
                  <td><MoneyInput value={l.min_qty} decimals={3} onChange={(v) => setLine(i, { min_qty: v })} /></td>
                  <td><MoneyInput value={l.price} decimals={2} onChange={(v) => setLine(i, { price: v })} /></td>
                  <td><MoneyInput value={l.discount_rate} decimals={2} onChange={(v) => setLine(i, { discount_rate: v })} /></td>
                  <td>
                    <button className="icon-btn" title="Xoá dòng" disabled={lines.length === 1} onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><Trash2 size={15} /></button>
                  </td>
                </tr>
              );
            })}
          </tbody>
          <tfoot>
            <tr>
              <td colSpan={6}>
                <button className="btn btn-sm" onClick={() => setLines((ls) => [...ls, emptyItem()])}><Plus size={14} /> Thêm dòng</button>
              </td>
            </tr>
          </tfoot>
        </table>
      </div>
    </Dialog>
  );
}
