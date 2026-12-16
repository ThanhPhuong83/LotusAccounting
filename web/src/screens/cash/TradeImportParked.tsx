import { Fragment, useEffect, useState, type ReactNode } from 'react';
import { AlertTriangle, CheckCircle2, ChevronDown, ChevronRight, FilePlus2, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { Combo, type ComboOption } from '../../components/inputs';
import { confirmDialog, Spinner, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { invalidate } from '../../lib/catalog';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { CatalogForm } from '../CatalogScreen';
import { itemCatalog } from '../catalogs';
import { openVoucher } from './CashScreens';

// ================================================================ Chứng từ nhập từ Excel chờ mã hàng (251)
// Hoá đơn mua, phiếu nhập kho có mã hàng chưa khai: chưa lập chứng từ. Thêm mặt hàng hoặc chọn mặt hàng có sẵn cho mã trong tệp → máy chủ dò lại, đủ mã thì lập.

type Ref = { id: number; code: string; name: string };
type Code = { code: string; name: string | null; docs: number; quantity: number; item: Ref | null; suggestions: Ref[]; unit_price: number | null; vat_rate: number | null };
type Line = { row: number; code: string | null; item: string | null; description: string | null; warehouse: string | null; quantity: number | null; unit_price: number | null;
  vat_rate: number | null; lot: string | null; expiry: string | null; cost_amount: number | null };
type Doc = { id: number; type: 'MH' | 'NK'; no: string | null; date: string; partner_code: string | null; partner_name: string | null; invoice: string | null; description: string | null;
  currency: string; amount: number; file: string; rows: string; created_by_name: string | null; created_at: string; missing: string[]; lines: Line[] };
type Parked = { codes: Code[]; docs: Doc[] };
type Made = { created: number; pending: number; items: { id: number; type: string; voucher_id: number | null; voucher_no: string | null; action: string; message: string | null }[] };

const TYPE: Record<string, string> = { MH: 'Hoá đơn mua hàng', NK: 'Phiếu nhập kho' };

export function TradeImportParked({ lead, onCount }: { lead: ReactNode; onCount: (n: number) => void }) {
  const [data, setData] = useState<Parked | null>(null);
  const [items, setItems] = useState<ComboOption[]>([]);
  const [busy, setBusy] = useState(false);
  const canPost = can('voucher.post');
  const [toPost, setToPost] = useState(true);
  const [open, setOpen] = useState<Set<number>>(new Set());
  const [errs, setErrs] = useState<Record<number, string>>({});
  const [made, setMade] = useState<Made['items']>([]);
  const [adding, setAdding] = useState<Code | null>(null);

  async function load(): Promise<Parked | null> {
    try {
      const r = await get<Parked>('/trade-import/parked');
      setData(r);
      onCount(r.docs.length);
      return r;
    } catch (e) {
      toast(errorText(e), 'error');
      setData((d) => d ?? { codes: [], docs: [] });
      return null;
    }
  }
  const loadItems = () => get<{ id: number; code: string; name: string; is_active: boolean }[]>('/items')
    .then((l) => setItems(l.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name }))), () => undefined);
  useEffect(() => {
    void load();
    void loadItems();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  async function choose(code: string, itemId: number | null) {
    setBusy(true);
    try {
      const r = await put<{ docs: number }>('/trade-import/parked/codes', { code, item_id: itemId });
      toast(itemId ? `Đã ghép mã ${code} ở ${r.docs} chứng từ chờ.` : `Đã bỏ ghép mã ${code}.`);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  /** Vừa thêm mặt hàng: cùng mã với tệp thì tự khớp; đặt mã khác thì ghép mã trong tệp với mặt hàng mới. */
  async function added(c: Code, id: number) {
    setAdding(null);
    invalidate('items');
    void loadItems();
    const r = await load();
    if (r?.codes.some((x) => x.code.toUpperCase() === c.code.toUpperCase() && !x.item)) await choose(c.code, id);
  }

  async function create(ids: number[]) {
    setBusy(true);
    try {
      const r = await post<Made>('/trade-import/parked/create', { ids, post: toPost && canPost });
      setErrs(Object.fromEntries(r.items.filter((x) => !x.voucher_id).map((x) => [x.id, x.message ?? 'Chưa lập được'])));
      setMade((m) => [...r.items.filter((x) => x.voucher_id), ...m]);
      const left = r.items.length - r.created;
      if (r.created) toast(`Đã lập ${r.created} chứng từ${r.pending ? ` (${r.pending} lưu nháp chờ duyệt)` : toPost && canPost ? ' và ghi sổ' : ''}${left ? `, ${left} chứng từ còn lỗi` : ''}.`);
      else toast('Chưa lập được chứng từ nào — xem lý do ở từng dòng.', 'error');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  async function remove(d: Doc) {
    if (!(await confirmDialog(`Xoá ${TYPE[d.type].toLowerCase()} ${d.no ?? `dòng ${d.rows} tệp ${d.file}`} khỏi danh sách chờ? Muốn lập lại thì nhập lại từ tệp Excel.`))) return;
    try {
      await del(`/trade-import/parked/${d.id}`);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const ready = (data?.docs ?? []).filter((d) => d.missing.length === 0);
  const toggle = (id: number) => setOpen((s) => { const n = new Set(s); if (!n.delete(id)) n.add(id); return n; });
  return (
    <div className="split">
      <div className="toolbar">
        {lead}
        <button className="btn" disabled={busy} onClick={() => void load()}><RefreshCw size={14} /> Tải lại</button>
        <label className="tb-field" title={canPost ? '' : 'Bạn không có quyền ghi sổ'}>
          <input type="checkbox" checked={toPost && canPost} disabled={!canPost} onChange={(e) => setToPost(e.target.checked)} /> Ghi sổ luôn
        </label>
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={busy || ready.length === 0} onClick={() => create(ready.map((d) => d.id))} data-testid="parked-create-all"
          title={ready.length ? '' : 'Chưa có chứng từ nào đủ mã hàng'}><FilePlus2 size={14} /> Lập {ready.length} chứng từ đủ mã</button>
      </div>
      <div className="split-fill page-pad" style={{ overflow: 'auto', display: 'flex', flexDirection: 'column', gap: 12 }}>
        {!data && <Spinner />}
        {made.length > 0 && (
          <div className="check-strip ok" style={{ flexShrink: 0 }}><CheckCircle2 size={14} /> Đã lập:{' '}
            <span>{made.map((m, k) => <Fragment key={m.voucher_id}>{k > 0 && ', '}<button type="button" className="link-btn" onClick={() => openVoucher(m.type, m.voucher_id!)}>{m.voucher_no}</button>
              {m.message ? ` (${m.message})` : ''}</Fragment>)}</span></div>)}
        {data && data.docs.length === 0 && <p className="muted">Không có chứng từ nào chờ mã hàng. Hoá đơn mua, phiếu nhập kho nhập từ Excel mà có mã hàng chưa khai sẽ nằm ở đây.</p>}
        {data && data.codes.length > 0 && (
          <section>
            <h4 style={{ margin: '0 0 6px' }}>Mã hàng cần xử lý</h4>
            <table className="plain-table" data-testid="parked-codes" style={{ width: '100%', maxWidth: 1240 }}>
              <thead><tr><th style={{ width: 130 }}>Mã trong tệp</th><th>Diễn giải trong tệp</th><th className="num" style={{ width: 90 }}>Chứng từ</th><th className="num" style={{ width: 100 }}>Số lượng</th>
                <th style={{ width: 590 }}>Mặt hàng</th></tr></thead>
              <tbody>{data.codes.map((c) => (
                <tr key={c.code}>
                  <td><b>{c.code}</b></td><td>{c.name}</td><td className="num">{c.docs}</td><td className="num">{fmtMoney(c.quantity, 3)}</td>
                  <td>{c.item ? (
                    <span>→ {c.item.code} — {c.item.name} <button className="btn btn-sm" disabled={busy} onClick={() => choose(c.code, null)}>Bỏ ghép</button></span>
                  ) : (
                    <span style={{ display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
                      {can('cat.edit') && <button className="btn btn-sm" disabled={busy} onClick={() => setAdding(c)}><Plus size={13} /> Thêm mặt hàng</button>}
                      <span style={{ width: 220 }}><Combo value={null} options={items} dropdownWidth={380} placeholder="Chọn mặt hàng có sẵn" onChange={(v) => v && void choose(c.code, Number(v))} /></span>
                      {c.suggestions.map((x) => <button key={x.id} className="btn btn-sm" disabled={busy} title={`Dùng ${x.code} — ${x.name}`} onClick={() => choose(c.code, x.id)}>Dùng {x.code}</button>)}
                    </span>)}</td>
                </tr>))}</tbody>
            </table>
          </section>)}
        {data && data.docs.length > 0 && (
          <section>
            <h4 style={{ margin: '0 0 6px' }}>Chứng từ chờ ({data.docs.length})</h4>
            <table className="plain-table" data-testid="parked-docs" style={{ width: '100%', maxWidth: 1240 }}>
              <thead><tr><th style={{ width: 28 }} /><th>Loại</th><th>Số</th><th>Ngày</th><th>Đối tượng</th><th>Hoá đơn</th><th className="num">Số tiền</th><th>Tình trạng</th><th>Tệp</th><th style={{ width: 130 }} /></tr></thead>
              <tbody>{data.docs.map((d) => (
                <Fragment key={d.id}>
                  <tr>
                    <td><button className="icon-btn" aria-label={`Xem dòng hàng ${d.no ?? d.id}`} onClick={() => toggle(d.id)}>{open.has(d.id) ? <ChevronDown size={14} /> : <ChevronRight size={14} />}</button></td>
                    <td>{TYPE[d.type]}</td><td>{d.no ?? <span className="muted">tự cấp</span>}</td><td>{fmtDate(d.date)}</td>
                    <td>{d.partner_code}{d.partner_name ? ` — ${d.partner_name}` : ''}</td><td>{d.invoice}</td>
                    <td className="num">{fmtMoney(d.amount, d.currency === 'VND' ? 0 : 2)}{d.currency !== 'VND' ? ` ${d.currency}` : ''}</td>
                    <td>{d.missing.length > 0 ? <span className="badge badge-warn">Thiếu mã {d.missing.join(', ')}</span> : <span className="badge badge-ok">Đủ mã</span>}
                      {errs[d.id] && d.missing.length === 0 && <div className="text-err small"><AlertTriangle size={12} /> {errs[d.id]}</div>}</td>
                    <td className="small" title={`Nhập lúc ${fmtDate(d.created_at)}${d.created_by_name ? ` — ${d.created_by_name}` : ''}`}>{d.file}<div className="muted">dòng {d.rows}</div></td>
                    <td style={{ whiteSpace: 'nowrap' }}><button className="btn btn-sm" disabled={busy || d.missing.length > 0} onClick={() => create([d.id])}>Lập</button>{' '}
                      <button className="icon-btn" title="Xoá khỏi danh sách chờ" disabled={busy} onClick={() => remove(d)}><Trash2 size={14} /></button></td>
                  </tr>
                  {open.has(d.id) && (
                    <tr><td /><td colSpan={9}>
                      <table className="mini-table"><thead><tr><th>Dòng</th><th>Mã trong tệp</th><th>Mặt hàng</th><th>Diễn giải</th><th>Kho</th><th className="num">Số lượng</th><th className="num">Đơn giá</th>
                        <th className="num">Thuế suất</th></tr></thead>
                        <tbody>{d.lines.map((l) => (
                          <tr key={l.row}><td>{l.row}</td><td>{l.code ?? 'Chi phí mua'}</td><td className={l.code && !l.item ? 'text-err' : undefined}>{l.code ? l.item ?? 'chưa có mã' : ''}</td><td>{l.description}</td>
                            <td>{l.warehouse}</td><td className="num">{l.quantity === null ? '' : fmtMoney(l.quantity, 3)}</td><td className="num">{fmtMoney(l.cost_amount ?? l.unit_price, 2)}</td>
                            <td className="num">{l.vat_rate === null ? '' : `${l.vat_rate}%`}</td></tr>))}</tbody></table>
                    </td></tr>)}
                </Fragment>))}</tbody>
            </table>
          </section>)}
      </div>
      {adding && <CatalogForm spec={itemCatalog} row={null} onClose={() => setAdding(null)} onSaved={(id) => void added(adding, id)}
        initial={{ code: adding.code.slice(0, 40), name: (adding.name ?? '').slice(0, 300), ...(adding.vat_rate !== null ? { vat_rate: adding.vat_rate } : {}),
          ...(adding.unit_price !== null ? { purchase_price: adding.unit_price } : {}) }} />}
    </div>
  );
}
