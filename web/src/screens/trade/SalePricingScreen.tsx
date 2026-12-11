import { useEffect, useMemo, useState } from 'react';
import { Calculator, Check } from 'lucide-react';
import { Combo, MoneyInput } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

type Row = {
  item_id: number; code: string; name: string; unit: string | null; group_name: string | null; cost: number | null; current_price: number | null;
  new_price: number | null; change: number | null; margin: number | null;
};
type PriceList = { id: number; code: string; name: string; side: string; is_active: boolean };

const BASES = [
  { value: 'avg', label: 'Giá vốn bình quân tồn kho' },
  { value: 'last', label: 'Giá nhập lần mua gần nhất' },
  { value: 'catalog', label: 'Giá mua khai trên mặt hàng' },
];
const METHODS = [
  { value: 'markup', label: '% lãi trên giá vốn', unit: '%' },
  { value: 'margin', label: '% lãi trên giá bán', unit: '%' },
  { value: 'add', label: 'Cộng thêm số tiền', unit: 'đ' },
];
const ROUNDS = [0, 100, 1000, 10000];
const pct = (v: number | null) => (v === null ? '' : `${v.toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%`);

/**
 * Tính giá bán hàng loạt: giá gốc (giá vốn bình quân / giá mua gần nhất / giá mua khai báo) + tỷ lệ lãi, làm tròn lên; xem trước giá hiện tại, giá mới, chênh lệch,
 * tỷ suất lãi; sửa tay từng giá, chọn mặt hàng rồi ghi vào giá bán của mặt hàng hoặc một bảng giá bán.
 */
export function SalePricingScreen() {
  const groups = useCatalog('item-groups');
  const [lists, setLists] = useState<PriceList[]>([]);
  const [f, setF] = useState({ base: 'avg', method: 'markup', value: 20 as number | null, round: 1000, group: null as string | null, search: '', target: 'items' });
  const [rows, setRows] = useState<Row[] | null>(null);
  const [edit, setEdit] = useState<Record<number, number | null>>({});
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [busy, setBusy] = useState(false);
  const canEdit = can('cat.edit');
  useEffect(() => { get<PriceList[]>('/price-lists', { side: 'sale' }).then((l) => setLists(l.filter((x) => x.is_active)), () => undefined); }, []);
  const groupOpts = useMemo(() => groups.map((g) => ({ value: String(g.id), code: g.code, label: g.name })), [groups]);
  const listId = f.target === 'items' ? null : Number(f.target);

  async function preview() {
    setBusy(true);
    try {
      const r = await post<Row[]>('/sale-pricing/preview', {
        base: f.base, method: f.method, value: f.value ?? 0, round_to: f.round, group_id: f.group ? Number(f.group) : null, search: f.search.trim() || null,
        price_list_id: listId,
      });
      setRows(r);
      setEdit({});
      // Chọn sẵn mặt hàng có giá mới khác giá hiện tại.
      setPicked(new Set(r.filter((x) => x.new_price !== null && Number(x.new_price) !== Number(x.current_price ?? -1)).map((x) => x.item_id)));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const priceOf = (r: Row) => (r.item_id in edit ? edit[r.item_id] : r.new_price === null ? null : Number(r.new_price));
  const chosen = (rows ?? []).filter((r) => picked.has(r.item_id) && priceOf(r) !== null);
  const all = rows !== null && rows.length > 0 && (rows ?? []).filter((r) => priceOf(r) !== null).every((r) => picked.has(r.item_id));

  async function apply() {
    const where = listId ? `bảng giá ${lists.find((l) => l.id === listId)?.code}` : 'giá bán của mặt hàng';
    if (!(await confirmDialog(<>Ghi giá mới của <b>{chosen.length}</b> mặt hàng vào {where}?</>, { okText: 'Cập nhật giá' }))) return;
    setBusy(true);
    try {
      const r = await post<{ updated: number; target: string }>('/sale-pricing/apply', {
        target: listId ? 'price_list' : 'items', price_list_id: listId, rows: chosen.map((x) => ({ item_id: x.item_id, price: priceOf(x) })),
      });
      toast(`Đã cập nhật ${r.updated} mặt hàng — ${r.target}.`);
      void preview();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const unit = METHODS.find((m) => m.value === f.method)!.unit;

  return (
    <div className="split">
      <div className="toolbar" style={{ flexWrap: 'wrap', rowGap: 6 }}>
        <label className="tb-field">Giá gốc
          <select className="inp tb-select" value={f.base} onChange={(e) => setF({ ...f, base: e.target.value })}>{BASES.map((b) => <option key={b.value} value={b.value}>{b.label}</option>)}</select>
        </label>
        <label className="tb-field">Cách tính
          <select className="inp tb-select" value={f.method} onChange={(e) => setF({ ...f, method: e.target.value })}>{METHODS.map((m) => <option key={m.value} value={m.value}>{m.label}</option>)}</select>
        </label>
        <label className="tb-field">{unit === '%' ? 'Tỷ lệ (%)' : 'Số tiền'}
          <span style={{ width: 110 }}><MoneyInput value={f.value} decimals={unit === '%' ? 2 : 0} onChange={(v) => setF({ ...f, value: v })} /></span>
        </label>
        <label className="tb-field">Làm tròn lên
          <select className="inp tb-select" value={f.round} onChange={(e) => setF({ ...f, round: Number(e.target.value) })}>
            {ROUNDS.map((r) => <option key={r} value={r}>{r ? fmtMoney(r) : 'Không'}</option>)}
          </select>
        </label>
        <label className="tb-field">Nhóm hàng
          <span style={{ width: 190 }}><Combo value={f.group} options={groupOpts} allowClear placeholder="Tất cả" dropdownWidth={300} onChange={(v) => setF({ ...f, group: v })} /></span>
        </label>
        <label className="tb-field">Tìm <input className="inp" style={{ width: 150 }} value={f.search} placeholder="Mã, tên hàng" onChange={(e) => setF({ ...f, search: e.target.value })}
          onKeyDown={(e) => e.key === 'Enter' && void preview()} /></label>
        <label className="tb-field">Ghi vào
          <select className="inp tb-select" value={f.target} onChange={(e) => { setF({ ...f, target: e.target.value }); setRows(null); }}>
            <option value="items">Giá bán của mặt hàng</option>
            {lists.map((l) => <option key={l.id} value={String(l.id)}>Bảng giá {l.code} — {l.name}</option>)}
          </select>
        </label>
        <button className="btn" disabled={busy} onClick={preview}><Calculator size={14} /> Tính thử</button>
        <button className="btn btn-primary" disabled={busy || !canEdit || chosen.length === 0} onClick={apply}><Check size={14} /> Cập nhật giá ({chosen.length})</button>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        {rows === null
          ? <div className="muted pad">Chọn giá gốc, cách tính, tỷ lệ lãi rồi bấm <b>Tính thử</b>. Giá mới làm tròn lên (không thấp hơn giá tính ra); sửa được từng giá trước khi cập nhật.
            {f.method === 'margin' && <> Lãi trên giá bán 20% nghĩa là giá bán = giá gốc ÷ 0,8.</>}</div>
          : (
            <table className="plain-table">
              <thead><tr>
                <th style={{ width: 30 }}><input type="checkbox" checked={all} onChange={() => setPicked(all ? new Set() : new Set(rows.filter((r) => priceOf(r) !== null).map((r) => r.item_id)))} /></th>
                <th style={{ width: 100 }}>Mã hàng</th><th>Tên hàng</th><th style={{ width: 60 }}>ĐVT</th><th style={{ width: 150 }}>Nhóm</th>
                <th className="num" style={{ width: 120 }}>Giá gốc</th><th className="num" style={{ width: 120 }}>Giá bán hiện tại</th>
                <th style={{ width: 130 }}>Giá bán mới</th><th className="num" style={{ width: 80 }}>Chênh</th><th className="num" style={{ width: 90 }}>Tỷ suất lãi</th>
              </tr></thead>
              <tbody>
                {rows.length === 0 && <tr><td colSpan={10} className="muted center">Không có mặt hàng nào.</td></tr>}
                {rows.map((r) => {
                  const p = priceOf(r);
                  const cost = r.cost === null ? null : Number(r.cost);
                  const cur = r.current_price === null ? null : Number(r.current_price);
                  const m = p && cost !== null ? ((p - cost) / p) * 100 : null;
                  const ch = p !== null && cur ? ((p - cur) / cur) * 100 : null;
                  return (
                    <tr key={r.item_id} className={cost === null ? 'muted' : undefined}>
                      <td className="center"><input type="checkbox" disabled={p === null} checked={picked.has(r.item_id)}
                        onChange={() => { const s = new Set(picked); if (s.has(r.item_id)) s.delete(r.item_id); else s.add(r.item_id); setPicked(s); }} /></td>
                      <td>{r.code}</td><td>{r.name}</td><td>{r.unit}</td><td className="small">{r.group_name}</td>
                      <td className="num">{cost === null ? <span className="small">chưa có</span> : fmtMoney(cost, 0)}</td>
                      <td className="num">{cur === null ? '' : fmtMoney(cur)}</td>
                      <td><MoneyInput value={p} onChange={(v) => setEdit({ ...edit, [r.item_id]: v })} /></td>
                      <td className={'num' + (ch !== null && ch < 0 ? ' neg' : '')}>{pct(ch === null ? null : Math.round(ch * 10) / 10)}</td>
                      <td className={'num' + (m !== null && m < 0 ? ' neg' : '')}>{pct(m === null ? null : Math.round(m * 10) / 10)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
      </div>
    </div>
  );
}
