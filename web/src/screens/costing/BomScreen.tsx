import { useEffect, useMemo, useState } from 'react';
import { Ban, Calculator, Check, CornerUpLeft, Factory, ListTree, Paperclip, Plus, RotateCcw, Save, Search, Star, Trash2 } from 'lucide-react';
import { AttachmentsDialog } from '../../components/Attachments';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { confirmDialog, Dialog, Empty, promptText, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, getSession, screenHidden } from '../../lib/session';
import { useStockItemOpts } from './CostingExtraScreens';

type Product = { id: number; code: string; name: string; unit: string; sets: number; lines: number; draft: boolean };
type Kind = 'production' | 'subcontract' | 'trial';
type BomSet = { id: number; code: string; name: string; kind: Kind; is_active: boolean; note: string | null; files: number; orders: number };
type Version = {
  id: number; bom_id: number; version_no: number; valid_from: string | null; valid_to: string | null; status: 'draft' | 'active' | 'replaced'; base_quantity: number; reason: string | null;
  reject_note: string | null; created_by: number | null; created_by_name: string | null; created_at: string; approved_by_name: string | null; approved_at: string | null;
};
type Line = { material_id: number; material_code: string; material_name: string; material_unit: string; quantity: number; loss_rate: number; note: string | null; fixed_loss: number };
/** Vật tư được thay cho dòng định mức (265): 1 vật tư chính = factor vật tư thay. */
type Sub = { material_id: number | null; factor: number | null; priority: number | null; valid_from: string | null; valid_to: string | null; note: string };
type SubRow = { version_id: number; main_id: number; material_id: number; material_code: string; factor: number; priority: number; valid_from: string | null; valid_to: string | null; note: string | null };
/** Phụ phẩm, phế liệu dự kiến thu được (266): số lượng cho cả lượng sản phẩm của định mức, giá thu hồi ước tính một đơn vị. */
type By = { item_id: number | null; quantity: number | null; price: number | null; note: string };
type ByRow = { version_id: number; item_id: number; item_code: string; item_name: string; item_unit: string; quantity: number; price: number | null; note: string | null };
type Detail = { sets: BomSet[]; versions: Version[]; lines: (Line & { version_id: number })[]; substitutes: SubRow[]; byproducts: ByRow[]; defaults: { kind: Kind; bom_id: number | null; code: string | null; valid_from: string | null; valid_to: string | null }[] };
type EditLine = { material_id: number | null; quantity: number | null; loss_rate: number | null; note: string; fixed_loss: number | null; subs: Sub[] };
type Norms = { base: number; byproducts: { item_id: number; quantity: number; price: number | null }[]; lines: { material_id: number; quantity: number; loss_rate: number; fixed_loss: number; subs: { material_id: number; factor: number }[] }[] };

const KINDS: Record<Kind, string> = { production: 'Sản xuất', subcontract: 'Gia công ngoài', trial: 'Làm thử' };
const iso = (v: string | null) => v?.slice(0, 10) ?? null;
const within = (from: string | null, to: string | null, d: string) => (!from || iso(from)! <= d) && (!to || iso(to)! >= d);
const emptyLine = (): EditLine => ({ material_id: null, quantity: null, loss_rate: null, note: '', fixed_loss: null, subs: [] });
const period = (v: { valid_from: string | null; valid_to: string | null }) => `${v.valid_from ? 'Từ ' + fmtDate(v.valid_from) : 'Từ đầu'}${v.valid_to ? ' đến ' + fmtDate(v.valid_to) : ''}`;
/** Cần cho 1 sản phẩm, gồm hao hụt. */
const gross = (q: number, loss: number, base: number) => (q * (1 + loss / 100)) / (base || 1);
const fmtNum = (v: number) => Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 6 });
const qty = (v: number) => fmtMoney(v, v !== 0 && Math.abs(v) < 0.01 ? 6 : 4);

/** Trạng thái một bản so với hôm nay. */
function stateOf(v: Version): { label: string; cls: string } {
  if (v.status === 'draft') return v.reject_note ? { label: 'Bị trả lại', cls: 'badge-err' } : { label: 'Chờ duyệt', cls: 'badge-warn' };
  if (v.status === 'replaced') return { label: 'Đã thay', cls: '' };
  if (v.valid_from && iso(v.valid_from)! > isoToday()) return { label: 'Sắp áp dụng', cls: 'badge-info' };
  return within(v.valid_from, v.valid_to, isoToday()) ? { label: 'Đang dùng', cls: 'badge-ok' } : { label: 'Đã qua', cls: '' };
}

/** So hai định mức cho 1 sản phẩm: dòng thêm, bớt, đổi và tiền vật tư theo giá hiện tại. */
function BomDiff({ before, after }: { before: Norms | null; after: Norms }) {
  const items = useCatalog('items');
  const [prices, setPrices] = useState<Record<number, number> | null>(null);
  const ids = [...new Set([...(before?.lines ?? []), ...after.lines].map((l) => l.material_id))].sort((a, b) => a - b).join(',');
  useEffect(() => {
    if (ids) get<{ item_id: number; price: number }[]>('/boms/prices', { ids }).then((r) => setPrices(Object.fromEntries(r.map((x) => [x.item_id, Number(x.price)]))), () => setPrices({}));
  }, [ids]);
  const at = (n: Norms | null, id: number) => { const l = n?.lines.find((x) => x.material_id === id); return l ? gross(l.quantity, l.loss_rate, n!.base) : 0; };
  const rows = ids.split(',').filter(Boolean).map(Number).map((id) => ({ id, old: at(before, id), now: at(after, id), it: items.find((i) => i.id === id), price: prices?.[id] ?? 0 }));
  const changed = rows.filter((r) => Math.abs(r.old - r.now) > 1e-9);
  // Hao cố định, vật tư thay đổi: nêu bằng chữ, không tính vào tiền vật tư của 1 sản phẩm.
  const lineAt = (n: Norms | null, id: number) => n?.lines.find((x) => x.material_id === id);
  const code = (id: number) => items.find((i) => i.id === id)?.code ?? String(id);
  const subText = (l: Norms['lines'][number] | undefined) => (l?.subs.length ? l.subs.map((s) => `${code(s.material_id)} × ${fmtNum(s.factor)}`).join(', ') : 'không có');
  const notes = rows.flatMap((r) => {
    const [o, n] = [lineAt(before, r.id), lineAt(after, r.id)];
    const out: string[] = [];
    if (before && (o?.fixed_loss ?? 0) !== (n?.fixed_loss ?? 0)) out.push(`${code(r.id)}: hao cố định mỗi lệnh ${fmtNum(o?.fixed_loss ?? 0)} → ${fmtNum(n?.fixed_loss ?? 0)}`);
    if (before && subText(o) !== subText(n)) out.push(`${code(r.id)}: vật tư thay ${subText(o)} → ${subText(n)}`);
    return out;
  });
  const byText = (n: Norms | null, id: number) => { const b = n?.byproducts.find((x) => x.item_id === id); return b ? `${qty(b.quantity / (n!.base || 1))}${b.price === null ? '' : ` × ${fmtMoney(b.price, 2).replace(/,00$/, '')}`}` : 'không có'; };
  for (const id of new Set([...(before?.byproducts ?? []), ...after.byproducts].map((b) => b.item_id)))
    if (byText(before, id) !== byText(after, id)) notes.push(`${code(id)}: thu hồi cho 1 SP ${before ? `${byText(before, id)} → ` : ''}${byText(after, id)}`);
  const sum = (k: 'old' | 'now') => rows.reduce((s, r) => s + r[k] * r.price, 0);
  const noteList = notes.length > 0 && <ul className="pad small" style={{ margin: 0, paddingLeft: 28 }}>{notes.map((t) => <li key={t}>{t}</li>)}</ul>;
  if (before && changed.length === 0) return <div data-testid="bom-diff"><div className="muted pad">Số lượng vật tư không đổi.</div>{noteList}</div>;
  return (
    <div data-testid="bom-diff">
      <table className="plain-table">
        <thead><tr><th>Vật tư</th><th className="r">{before ? 'Đang dùng / 1 SP' : ''}</th><th className="r">Mới / 1 SP</th><th className="r">Chênh lệch</th><th className="r">Tiền chênh</th></tr></thead>
        <tbody>
          {(before ? changed : rows).map((r) => (
            <tr key={r.id}>
              <td>{r.it ? `${r.it.code} — ${r.it.name}` : r.id} {before && (r.old === 0 ? <span className="badge badge-ok">Thêm</span> : r.now === 0 ? <span className="badge badge-err">Bỏ</span> : null)}</td>
              <td className="r">{before && r.old ? qty(r.old) : ''}</td><td className="r">{r.now ? qty(r.now) : ''}</td>
              <td className="r">{before ? `${r.now > r.old ? '+' : ''}${qty(r.now - r.old)}` : ''}</td>
              <td className="r">{prices ? fmtMoney((r.now - r.old) * r.price) : '…'}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {noteList}
      <div className="pad">Tiền vật tư cho 1 sản phẩm: {before && <>{prices ? fmtMoney(sum('old')) : '…'} → </>}<b>{prices ? fmtMoney(sum('now')) : '…'}</b>
        {before && prices && sum('old') > 0 && Math.abs(sum('now') - sum('old')) >= 1 && <b className={sum('now') > sum('old') ? 'text-err' : undefined}> ({sum('now') >= sum('old') ? '+' : ''}{(((sum('now') - sum('old')) / sum('old')) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%)</b>}
        <span className="muted small"> · giá bình quân tồn kho, hết tồn thì giá mua ở danh mục</span>
      </div>
    </div>
  );
}

// ================================================================ Màn định mức

export function BomScreen() {
  const items = useCatalog('items');
  const itemOpts = useStockItemOpts();
  const [list, setList] = useState<{ approval: boolean; products: Product[] }>({ approval: false, products: [] });
  const [productId, setProductId] = useState<number | null>(null);
  const [d, setD] = useState<Detail | null>(null);
  const [setId, setSetId] = useState<number | null>(null);
  const [lines, setLines] = useState<EditLine[]>([emptyLine()]);
  const [bys, setBys] = useState<By[]>([]);
  const [base, setBase] = useState<number | null>(1);
  const [dlg, setDlg] = useState<'save' | 'new' | 'tree' | 'where' | 'files' | 'default' | null>(null);
  const [viewing, setViewing] = useState<Version | null>(null);
  const [applying, setApplying] = useState<Version | null>(null);
  /** Dòng đang khai vật tư thay. */
  const [subAt, setSubAt] = useState<number | null>(null);
  const canEdit = can('cat.edit');
  const me = getSession()?.user.id;

  const loadList = () => get<{ approval: boolean; products: Product[] }>('/boms/products').then(setList, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void loadList(); }, []);

  const today = isoToday();
  const linesOf = (x: Detail, vid: number) => x.lines.filter((l) => l.version_id === vid);
  const subsOf = (x: Detail, vid: number, mid: number) => x.substitutes.filter((s) => s.version_id === vid && s.main_id === mid);
  const bysOf = (x: Detail, vid: number) => x.byproducts.filter((b) => b.version_id === vid);
  const currentOf = (x: Detail | null, sid: number | null) => x?.versions.find((v) => v.bom_id === sid && v.status === 'active' && within(v.valid_from, v.valid_to, today));
  const normsOf = (x: Detail, v: Version | undefined): Norms | null => (v ? { base: Number(v.base_quantity), byproducts: bysOf(x, v.id).map((b) => ({ item_id: b.item_id, quantity: Number(b.quantity), price: b.price === null ? null : Number(b.price) })), lines: linesOf(x, v.id).map((l) => ({ ...l, quantity: Number(l.quantity), loss_rate: Number(l.loss_rate), fixed_loss: Number(l.fixed_loss), subs: subsOf(x, v.id, l.material_id).map((s) => ({ material_id: s.material_id, factor: Number(s.factor) })) })) } : null);
  const defaultOf = (x: Detail | null, kind: Kind) => x?.defaults.find((r) => r.kind === kind && within(r.valid_from, r.valid_to, today))?.bom_id ?? null;

  /** Điền bảng sửa theo bản đang dùng của bộ; bộ chưa có bản nào đang dùng thì theo bản mới nhất (chờ duyệt, sắp áp dụng). */
  function fill(x: Detail, sid: number | null) {
    const v = currentOf(x, sid) ?? x.versions.find((y) => y.bom_id === sid);
    setSetId(sid);
    setBase(v ? Number(v.base_quantity) : 1);
    setBys(v ? bysOf(x, v.id).map((b) => ({ item_id: b.item_id, quantity: Number(b.quantity), price: b.price === null ? null : Number(b.price), note: b.note ?? '' })) : []);
    setLines(v ? linesOf(x, v.id).map((l) => ({ material_id: l.material_id, quantity: Number(l.quantity), loss_rate: Number(l.loss_rate) || null, note: l.note ?? '', fixed_loss: Number(l.fixed_loss) || null,
      subs: subsOf(x, v.id, l.material_id).map((s) => ({ material_id: s.material_id, factor: Number(s.factor), priority: s.priority, valid_from: iso(s.valid_from), valid_to: iso(s.valid_to), note: s.note ?? '' })) })) : [emptyLine()]);
  }
  async function pick(id: number, keepSet?: number | null) {
    setProductId(id);
    try {
      const x = await get<Detail>(`/boms/${id}/sets`);
      setD(x);
      fill(x, (keepSet && x.sets.some((s) => s.id === keepSet) ? keepSet : null) ?? defaultOf(x, 'production') ?? x.sets[0]?.id ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const refresh = async (sid?: number | null) => { await loadList(); if (productId) await pick(productId, sid ?? setId); };
  async function act(fn: () => Promise<unknown>, msg: string, sid?: number | null) {
    try { await fn(); toast(msg); await refresh(sid); } catch (e) { toast(errorText(e), 'error'); }
  }

  const prod = list.products.find((p) => p.id === productId);
  const set = d?.sets.find((s) => s.id === setId);
  const versions = d?.versions.filter((v) => v.bom_id === setId) ?? [];
  const current = currentOf(d, setId);
  const isDefault = !!set && set.kind !== 'trial' && defaultOf(d, set.kind) === set.id;
  const next = d?.defaults.find((r) => set && r.kind === set.kind && r.valid_from && iso(r.valid_from)! > today);
  const editable = canEdit && (!set || set.is_active);
  const setLine = (i: number, patch: Partial<EditLine>) => setLines((ls) => ls.map((l, k) => (k === i ? { ...l, ...patch } : l)));
  const setBy = (i: number, patch: Partial<By>) => setBys((bs) => bs.map((b, k) => (k === i ? { ...b, ...patch } : b)));
  /** Bảng đang sửa đã hợp lệ để lưu chưa; chưa thì báo. */
  function ready(): Norms | null {
    const clean = lines.filter((l) => l.material_id || l.quantity);
    if (clean.length === 0) { toast('Chưa có vật tư nào.', 'error'); return null; }
    if (clean.some((l) => !l.material_id || !l.quantity)) { toast('Dòng định mức chưa đủ nguyên vật liệu và số lượng.', 'error'); return null; }
    if (!base) { toast('Nhập số lượng sản phẩm của định mức.', 'error'); return null; }
    const by = bys.filter((b) => b.item_id || b.quantity);
    if (by.some((b) => !b.item_id || !b.quantity)) { toast('Dòng phụ phẩm, phế liệu chưa đủ mặt hàng và số lượng.', 'error'); return null; }
    return { base, byproducts: by.map((b) => ({ item_id: b.item_id!, quantity: b.quantity!, price: b.price })), lines: clean.map((l) => ({ material_id: l.material_id!, quantity: l.quantity!, loss_rate: l.loss_rate ?? 0, fixed_loss: l.fixed_loss ?? 0, subs: l.subs.map((s) => ({ material_id: s.material_id!, factor: s.factor ?? 1 })) })) };
  }
  const bodyLines = () => lines.filter((l) => l.material_id).map((l) => ({ material_id: l.material_id, quantity: l.quantity, loss_rate: l.loss_rate ?? 0, note: l.note.trim() || null, fixed_loss: l.fixed_loss ?? 0,
    substitutes: l.subs.map((s) => ({ ...s, factor: s.factor ?? 1, priority: s.priority ?? 1, note: s.note.trim() || null })) }));

  const bodyBys = () => bys.filter((b) => b.item_id).map((b) => ({ item_id: b.item_id, quantity: b.quantity, price: b.price, note: b.note.trim() || null }));

  async function save(validFrom: string | null, reason: string | null) {
    const r = await put<{ bom_id: number; version_id: number; draft: boolean }>(`/boms/${productId}`, { bom_id: setId, base_quantity: base, lines: bodyLines(), byproducts: bodyBys(), valid_from: validFrom, reason });
    toast(r.draft ? 'Đã lưu, chờ duyệt. Định mức đang dùng chưa đổi.' : 'Đã lưu định mức.');
    setDlg(null);
    await refresh(r.bom_id);
    if (!r.draft) await offerOrders(r.version_id);
  }
  /** Có lệnh đang mở lấy được bản vừa dùng thì hỏi luôn. */
  async function offerOrders(versionId: number) {
    if (!can('voucher.view') || screenHidden('costing/production-orders')) return;
    const rows = await get<OpenOrder[]>(`/boms/versions/${versionId}/orders`).catch(() => []);
    const x = await get<Detail>(`/boms/${productId}/sets`).catch(() => null);
    if (rows.some((o) => !o.blocked)) setApplying(x?.versions.find((v) => v.id === versionId) ?? null);
  }
  function onSave() {
    if (!ready()) return;
    if (!versions.some((v) => v.status === 'active')) void save(null, null).catch((e) => toast(errorText(e), 'error'));
    else setDlg('save');
  }
  async function approve(v: Version) {
    try {
      await post(`/boms/versions/${v.id}/approve`);
      toast('Đã duyệt định mức.');
      setViewing(null);
      await refresh();
      await offerOrders(v.id);
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function reject(v: Version) {
    const note = await promptText(`Trả lại bản ${v.version_no} cho người lập sửa?`, { title: 'Trả lại định mức', label: 'Lý do trả lại', okText: 'Trả lại', maxLength: 500 });
    if (!note) return;
    setViewing(null);
    await act(() => post(`/boms/versions/${v.id}/reject`, { note }), 'Đã trả lại.');
  }
  async function stop() {
    if (!set) return;
    if (set.is_active && !(await confirmDialog(`Ngừng dùng bộ ${set.code}?${isDefault ? ' Đây là bộ mặc định: từ hôm nay sản phẩm không có định mức mặc định cho tới khi bạn chọn bộ khác.' : ''} Lệnh đã lập và số liệu các kỳ trước giữ nguyên.`, { okText: 'Ngừng dùng' }))) return;
    await act(() => put(`/boms/sets/${set.id}`, { code: null, name: null, note: set.note, is_active: !set.is_active }), set.is_active ? 'Đã ngừng dùng.' : 'Đã dùng lại. Đặt làm mặc định nếu cần.');
  }

  const productCols = useMemo<Column<Product>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 },
    { key: 'name', title: 'Sản phẩm', width: 190, render: (r) => <>{r.name}{r.draft && <span className="badge badge-warn" style={{ marginLeft: 6 }}>Chờ duyệt</span>}</> },
    { key: 'lines', title: 'Số vật tư', type: 'number', width: 70 },
    { key: 'sets', title: 'Số bộ', type: 'number', width: 60 },
  ], []);

  return (
    <div className="two-pane" style={{ gridTemplateColumns: '430px minmax(0, 1fr)', padding: 0 }}>
      <div className="split">
        <div className="toolbar">
          <button className="btn" onClick={() => setDlg('where')} data-testid="bom-where"><Search size={14} /> Vật tư dùng ở đâu</button>
          {can('sys.admin') && (
            <label className="fld-check" style={{ display: 'inline-flex' }} title="Bật: định mức lưu xong phải có người khác có quyền Duyệt định mức duyệt mới dùng">
              <input type="checkbox" data-testid="bom-approval" checked={list.approval} onChange={(e) => {
                const on = e.target.checked;
                void put('/boms/settings', { approval: on }).then(() => { toast(on ? 'Từ nay định mức phải duyệt.' : 'Định mức lưu xong dùng ngay.'); return loadList(); }, (x) => toast(errorText(x), 'error'));
              }} /> Định mức phải duyệt
            </label>
          )}
        </div>
        <div className="split-fill">
          <DataGrid rows={list.products} columns={productCols} rowKey={(r) => r.id} selectedKey={productId} onSelect={(r) => void pick(r.id)}
            storageKey="costing-bom-products-2" exportName="Dinh muc" emptyText="Chưa có mặt hàng loại Thành phẩm" />
        </div>
      </div>
      <div className="split">
        {!prod || !d ? <Empty text="Chọn sản phẩm bên trái" /> : <>
          <div className="toolbar">
            <b>{prod.code} — {prod.name}</b>
            <span className="toolbar-sep" />
            {d.sets.length > 0 && (
              <select className="inp" style={{ width: 'auto', maxWidth: 320 }} value={setId ?? ''} data-testid="bom-set" onChange={(e) => fill(d, Number(e.target.value))}>
                {d.sets.map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name} ({KINDS[s.kind].toLowerCase()}{s.kind !== 'trial' && defaultOf(d, s.kind) === s.id ? ', mặc định' : ''}{s.is_active ? '' : ', ngừng dùng'})</option>)}
              </select>
            )}
            {set && <button className="btn" disabled={!canEdit} onClick={() => setDlg('new')} data-testid="bom-new"><Plus size={14} /> Thêm bộ</button>}
            <button className="btn btn-primary" disabled={!editable} onClick={onSave} data-testid="bom-save"><Save size={14} /> Lưu định mức</button>
            {set && set.kind !== 'trial' && !isDefault && set.is_active && current && <button className="btn" disabled={!canEdit} onClick={() => setDlg('default')} data-testid="bom-default"><Star size={14} /> Đặt mặc định</button>}
            {set && <button className="btn" onClick={() => setDlg('tree')} data-testid="bom-tree"><ListTree size={14} /> Cây cấu trúc</button>}
            {set && <button className="btn" onClick={() => setDlg('files')}><Paperclip size={14} /> Bản vẽ, tài liệu{set.files ? ` (${set.files})` : ''}</button>}
            {set && <button className="btn" disabled={!canEdit} onClick={stop} data-testid="bom-stop">{set.is_active ? <><Ban size={14} /> Ngừng dùng</> : <><RotateCcw size={14} /> Dùng lại</>}</button>}
            {!screenHidden('costing/material-plan') && <button className="btn" onClick={() => drillTo('costing/material-plan', {})}><Calculator size={14} /> Tính NVL cần xuất</button>}
          </div>
          <div className="split-fill" style={{ overflow: 'auto' }}>
            {set && !set.is_active && <div className="check-strip">Bộ này đã ngừng dùng: chỉ xem.</div>}
            {next && <div className="check-strip">{next.bom_id ? `Từ ${fmtDate(next.valid_from)} bộ mặc định là ${next.code}.` : `Từ ${fmtDate(next.valid_from)} ngừng dùng định mức.`}</div>}
            <label className="tb-field pad">Số lượng vật tư dưới đây làm được <span style={{ width: 110 }}><MoneyInput value={base} decimals={3} disabled={!editable} onChange={setBase} /></span> {prod.unit}
              {current && <span className="muted small">· đang dùng bản {current.version_no}, {period(current).toLowerCase()}</span>}</label>
            <table className="plain-table">
              <thead><tr>
                <th style={{ width: 32 }}>#</th><th>Nguyên vật liệu</th><th className="r" style={{ width: 130 }}>Số lượng</th>
                <th className="r" style={{ width: 90 }}>Hao hụt %</th><th className="r" style={{ width: 110 }} title="Lượng hao cố định của mỗi lệnh sản xuất: chỉnh máy, cắt thử. Cộng thêm vào hao hụt %">Hao cố định / lệnh</th><th className="r" style={{ width: 110 }}>Cần xuất / 1 SP</th><th>Ghi chú</th><th style={{ width: 36 }} />
              </tr></thead>
              <tbody>
                {lines.map((l, i) => {
                  const it = items.find((x) => x.id === l.material_id);
                  return (
                    <tr key={i}>
                      <td className="muted center">{i + 1}</td>
                      <td><Combo value={l.material_id ? String(l.material_id) : null} options={itemOpts.filter((o) => o.value !== String(productId))} dropdownWidth={420} disabled={!editable}
                        onChange={(v) => setLine(i, { material_id: v ? Number(v) : null, subs: [] })} />{it && <div className="acc-hint">{it.name} · {it.unit}{' · '}
                          <button type="button" className="link" style={{ border: 0, background: 'none', padding: 0, cursor: 'pointer' }} data-testid={`bom-sub-${i}`} onClick={() => setSubAt(i)}>{l.subs.length ? `thay bằng ${l.subs.map((s) => items.find((x) => x.id === s.material_id)?.code ?? '?').join(', ')}` : editable ? 'thêm vật tư thay' : 'không có vật tư thay'}</button></div>}</td>
                      <td><MoneyInput value={l.quantity} decimals={6} disabled={!editable} onChange={(v) => setLine(i, { quantity: v })} /></td>
                      <td><MoneyInput value={l.loss_rate} decimals={2} disabled={!editable} onChange={(v) => setLine(i, { loss_rate: v })} /></td>
                      <td><MoneyInput value={l.fixed_loss} decimals={3} disabled={!editable} onChange={(v) => setLine(i, { fixed_loss: v })} /></td>
                      <td className="r">{l.quantity ? qty(gross(l.quantity, l.loss_rate ?? 0, base ?? 1)) : ''}</td>
                      <td><input className="inp" value={l.note} disabled={!editable} onChange={(e) => setLine(i, { note: e.target.value })} /></td>
                      <td><button className="icon-btn" title="Xoá dòng" disabled={!editable} onClick={() => setLines((ls) => ls.filter((_, k) => k !== i))}><Trash2 size={15} /></button></td>
                    </tr>
                  );
                })}
              </tbody>
              <tfoot><tr><td colSpan={8}><button className="btn btn-sm" disabled={!editable} onClick={() => setLines((ls) => [...ls, emptyLine()])}><Plus size={14} /> Thêm nguyên vật liệu</button></td></tr></tfoot>
            </table>
            <div className="panel-title pad">Phụ phẩm, phế liệu thu hồi</div>
            {bys.length > 0 && <table className="plain-table" data-testid="bom-by">
              <thead><tr><th style={{ width: 32 }}>#</th><th>Mặt hàng</th><th className="r" style={{ width: 130 }}>Số lượng dự kiến</th><th className="r" style={{ width: 150 }} title="Giá một đơn vị dùng điền sẵn phiếu nhập thu hồi, kế toán sửa được">Giá thu hồi ước tính</th>
                <th className="r" style={{ width: 130 }}>Thu hồi / 1 SP</th><th>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
              <tbody>{bys.map((b, i) => {
                const it = items.find((x) => x.id === b.item_id);
                return (
                  <tr key={i}><td className="muted center">{i + 1}</td>
                    <td><Combo value={b.item_id ? String(b.item_id) : null} options={itemOpts.filter((o) => o.value !== String(productId))} dropdownWidth={420} disabled={!editable} onChange={(v) => setBy(i, { item_id: v ? Number(v) : null })} />{it && <div className="acc-hint">{it.name} · {it.unit}</div>}</td>
                    <td><MoneyInput value={b.quantity} decimals={6} disabled={!editable} onChange={(v) => setBy(i, { quantity: v })} /></td>
                    <td><MoneyInput value={b.price} decimals={2} disabled={!editable} onChange={(v) => setBy(i, { price: v })} /></td>
                    <td className="r">{b.quantity ? <>{qty(b.quantity / (base || 1))}{b.price ? <div className="muted small">{fmtMoney((b.quantity * b.price) / (base || 1))} đ</div> : null}</> : ''}</td>
                    <td><input className="inp" value={b.note} maxLength={300} disabled={!editable} onChange={(e) => setBy(i, { note: e.target.value })} /></td>
                    <td><button className="icon-btn" title="Xoá dòng" disabled={!editable} onClick={() => setBys((bs) => bs.filter((_, k) => k !== i))}><Trash2 size={15} /></button></td></tr>
                );
              })}</tbody>
            </table>}
            <div className="pad"><button className="btn btn-sm" disabled={!editable} data-testid="bom-by-add" onClick={() => setBys((bs) => [...bs, { item_id: null, quantity: null, price: null, note: '' }])}><Plus size={14} /> Thêm phụ phẩm, phế liệu</button></div>
            {versions.length > 0 && <>
              <div className="panel-title pad">Các bản của bộ {set?.code}</div>
              <table className="plain-table" data-testid="bom-versions">
                <thead><tr><th>Bản</th><th>Hiệu lực</th><th>Trạng thái</th><th>Lý do</th><th>Người lập</th><th>Người duyệt</th><th /></tr></thead>
                <tbody>
                  {versions.map((v) => {
                    const s = stateOf(v);
                    const future = v.status === 'active' && !!v.valid_from && iso(v.valid_from)! > today;
                    return (
                      <tr key={v.id}>
                        <td>{v.version_no}</td><td>{v.status === 'replaced' ? '' : period(v)}</td><td><span className={'badge ' + s.cls}>{s.label}</span></td>
                        <td>{v.reason}{v.reject_note && <div className="text-err small">Trả lại: {v.reject_note}</div>}</td>
                        <td>{v.created_by_name}<div className="muted small">{fmtDateTime(v.created_at)}</div></td>
                        <td>{v.approved_by_name && v.approved_by_name !== v.created_by_name ? <>{v.approved_by_name}<div className="muted small">{fmtDateTime(v.approved_at)}</div></> : ''}</td>
                        <td style={{ whiteSpace: 'nowrap' }}>
                          <button className="btn btn-sm" onClick={() => setViewing(v)} data-testid={`bom-view-${v.version_no}`}>{v.status === 'draft' && can('bom.approve') ? 'Xem, duyệt' : 'Xem'}</button>
                          {v.status === 'active' && !screenHidden('costing/production-orders') && can('voucher.view') && <button className="btn btn-sm" style={{ marginLeft: 4 }} title="Cho lệnh sản xuất đang mở lấy bản này" onClick={() => setApplying(v)}><Factory size={13} /> Đưa vào lệnh</button>}
                          {(v.status === 'draft' || future) && canEdit && <button className="icon-btn" title={v.status === 'draft' ? 'Bỏ bản chờ duyệt' : 'Bỏ bản sắp áp dụng'}
                            onClick={async () => { if (await confirmDialog(`Bỏ bản ${v.version_no}?`, { danger: true })) await act(() => del(`/boms/versions/${v.id}`), 'Đã bỏ.'); }}><Trash2 size={14} /></button>}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </>}
          </div>
        </>}
      </div>
      {dlg === 'save' && d && <SaveDialog before={normsOf(d, current)} after={ready()!} approval={list.approval} currentFrom={iso(current?.valid_from ?? null)} onClose={() => setDlg(null)} onSave={save} />}
      {dlg === 'new' && d && prod && <NewSetDialog product={prod} codes={d.sets.map((s) => s.code)} onClose={() => setDlg(null)} onSave={async (b) => {
        if (!ready()) return;
        const r = await post<{ bom_id: number; draft: boolean }>(`/boms/${productId}/sets`, { ...b, base_quantity: base, lines: bodyLines(), byproducts: bodyBys() });
        toast(r.draft ? 'Đã thêm bộ, chờ duyệt.' : 'Đã thêm bộ định mức.'); setDlg(null); await refresh(r.bom_id);
      }} />}
      {dlg === 'default' && set && <DefaultDialog set={set} onClose={() => setDlg(null)} onSave={async (from) => {
        await put(`/boms/${productId}/default`, { kind: set.kind, bom_id: set.id, valid_from: from }); toast('Đã đặt bộ mặc định.'); setDlg(null); await refresh();
      }} />}
      {dlg === 'tree' && prod && <TreeDialog product={prod} versionId={current?.id ?? versions[0]?.id} onClose={() => setDlg(null)} />}
      {dlg === 'where' && <WhereDialog onClose={() => setDlg(null)} onPick={(id) => { setDlg(null); void pick(id); }} />}
      {dlg === 'files' && set && prod && <AttachmentsDialog voucherId={set.id} owner="bom" title={`${prod.code} · bộ ${set.code}`} onClose={() => setDlg(null)} onChanged={() => void refresh()} />}
      {viewing && d && (
        <Dialog title={`Bộ ${set?.code} bản ${viewing.version_no} · ${stateOf(viewing).label}`} onClose={() => setViewing(null)} width={760}
          footer={<>
            <span className="grow muted small">{viewing.status === 'draft' && viewing.created_by === me ? 'Bản do bạn lập: cần người khác duyệt.' : ''}</span>
            {viewing.status === 'draft' && can('bom.approve') && <>
              <button className="btn" onClick={() => void reject(viewing)} data-testid="bom-reject"><CornerUpLeft size={14} /> Trả lại…</button>
              <button className="btn btn-primary" disabled={viewing.created_by === me} onClick={() => void approve(viewing)} data-testid="bom-approve"><Check size={14} /> Duyệt</button>
            </>}
            <button className="btn" onClick={() => setViewing(null)}>Đóng</button>
          </>}>
          <div className="pad">{period(viewing)} · tính cho {fmtMoney(viewing.base_quantity, 3).replace(/,000$/, '')} {prod?.unit}{viewing.reason && <> · lý do: {viewing.reason}</>}</div>
          <table className="plain-table">
            <thead><tr><th>Nguyên vật liệu</th><th className="r">Số lượng</th><th className="r">Hao hụt %</th><th className="r">Hao cố định / lệnh</th><th className="r">Cần xuất / 1 SP</th><th>Ghi chú</th></tr></thead>
            <tbody>{linesOf(d, viewing.id).map((l) => <tr key={l.material_id}><td>{l.material_code} — {l.material_name}{subsOf(d, viewing.id, l.material_id).length > 0 && <div className="muted small">thay bằng {subsOf(d, viewing.id, l.material_id).map((s) => `${s.material_code} (1 = ${fmtNum(s.factor)})`).join(', ')}</div>}</td><td className="r">{qty(Number(l.quantity))} {l.material_unit}</td><td className="r">{Number(l.loss_rate) || ''}</td><td className="r">{Number(l.fixed_loss) ? fmtNum(l.fixed_loss) : ''}</td>
              <td className="r">{qty(gross(Number(l.quantity), Number(l.loss_rate), Number(viewing.base_quantity)))}</td><td>{l.note}</td></tr>)}</tbody>
          </table>
          {bysOf(d, viewing.id).length > 0 && <>
            <div className="panel-title pad">Phụ phẩm, phế liệu thu hồi</div>
            <table className="plain-table"><thead><tr><th>Mặt hàng</th><th className="r">Số lượng dự kiến</th><th className="r">Giá thu hồi ước tính</th><th>Ghi chú</th></tr></thead>
              <tbody>{bysOf(d, viewing.id).map((b) => <tr key={b.item_id}><td>{b.item_code} — {b.item_name}</td><td className="r">{qty(Number(b.quantity))} {b.item_unit}</td><td className="r">{b.price === null ? '' : fmtMoney(b.price, 2)}</td><td>{b.note}</td></tr>)}</tbody></table>
          </>}
          {current && current.id !== viewing.id && <><div className="panel-title pad">So với bản đang dùng</div><BomDiff before={normsOf(d, current)} after={normsOf(d, viewing)!} /></>}
        </Dialog>
      )}
      {subAt !== null && lines[subAt] && <SubstituteDialog main={items.find((x) => x.id === lines[subAt].material_id)} productId={productId} subs={lines[subAt].subs} editable={editable} onClose={() => setSubAt(null)} onDone={(subs) => { setLine(subAt, { subs }); setSubAt(null); }} />}
      {applying && <ApplyDialog version={applying} onClose={() => setApplying(null)} />}
    </div>
  );
}

/** Vật tư được phép thay cho một dòng định mức: tỷ lệ quy đổi, thứ tự ưu tiên, thời gian cho phép. */
function SubstituteDialog({ main, productId, subs, editable, onClose, onDone }: { main?: { id: number; code: string; name: string; unit: string }; productId: number | null; subs: Sub[]; editable: boolean; onClose: () => void; onDone: (s: Sub[]) => void }) {
  const items = useCatalog('items');
  const opts = useStockItemOpts();
  const [rows, setRows] = useState<Sub[]>(subs.length ? subs : [{ material_id: null, factor: 1, priority: 1, valid_from: null, valid_to: null, note: '' }]);
  const [err, setErr] = useState('');
  const set = (i: number, p: Partial<Sub>) => setRows((r) => r.map((x, k) => (k === i ? { ...x, ...p } : x)));
  function done() {
    const clean = rows.filter((r) => r.material_id);
    if (clean.some((r) => !r.factor)) return setErr('Nhập tỷ lệ thay.');
    if (new Set(clean.map((r) => r.material_id)).size !== clean.length) return setErr('Mỗi vật tư thay chỉ một dòng.');
    onDone(clean);
  }
  return (
    <Dialog title={`Vật tư thay cho ${main?.code ?? ''} — ${main?.name ?? ''}`} onClose={onClose} width={900} footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{editable ? 'Bấm Xong rồi bấm Lưu định mức để áp dụng.' : ''}</span>}
      <button className="btn" onClick={onClose}>{editable ? 'Huỷ' : 'Đóng'}</button>{editable && <button className="btn btn-primary" onClick={done} data-testid="bom-sub-ok">Xong</button>}</>}>
      <table className="plain-table" data-testid="bom-subs">
        <thead><tr><th>Vật tư thay</th><th className="r" style={{ width: 150 }}>1 {main?.unit} {main?.code} bằng</th><th className="r" style={{ width: 80 }}>Ưu tiên</th><th style={{ width: 130 }}>Từ ngày</th><th style={{ width: 130 }}>Đến ngày</th><th>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>{rows.map((r, i) => (
          <tr key={i}>
            <td><Combo value={r.material_id ? String(r.material_id) : null} options={opts.filter((o) => o.value !== String(main?.id) && o.value !== String(productId))} dropdownWidth={420} disabled={!editable} onChange={(v) => set(i, { material_id: v ? Number(v) : null })} />
              {r.material_id && <div className="acc-hint">{items.find((x) => x.id === r.material_id)?.name} · {items.find((x) => x.id === r.material_id)?.unit}</div>}</td>
            <td><MoneyInput value={r.factor} decimals={6} disabled={!editable} onChange={(v) => set(i, { factor: v })} /></td>
            <td><MoneyInput value={r.priority} decimals={0} disabled={!editable} onChange={(v) => set(i, { priority: v })} /></td>
            <td><DateInput value={r.valid_from} disabled={!editable} onChange={(v) => set(i, { valid_from: v })} /></td><td><DateInput value={r.valid_to} disabled={!editable} onChange={(v) => set(i, { valid_to: v })} /></td>
            <td><input className="inp" value={r.note} maxLength={300} disabled={!editable} onChange={(e) => set(i, { note: e.target.value })} /></td>
            <td>{editable && <button className="icon-btn" title="Xoá dòng" onClick={() => setRows((x) => x.filter((_, k) => k !== i))}><Trash2 size={15} /></button>}</td>
          </tr>))}</tbody>
        {editable && <tfoot><tr><td colSpan={7}><button className="btn btn-sm" onClick={() => setRows((x) => [...x, { material_id: null, factor: 1, priority: x.length + 1, valid_from: null, valid_to: null, note: '' }])}><Plus size={14} /> Thêm vật tư thay</button></td></tr></tfoot>}
      </table>
      <p className="muted small">Ưu tiên số nhỏ dùng trước. Để trống ngày: thay được mọi lúc. Phần mềm chỉ gợi ý khi vật tư chính không đủ tồn, người lập phiếu xuất quyết định.</p>
    </Dialog>
  );
}

function SaveDialog({ before, after, approval, currentFrom, onClose, onSave }: { before: Norms | null; after: Norms; approval: boolean; currentFrom: string | null; onClose: () => void; onSave: (from: string | null, reason: string | null) => Promise<void> }) {
  const [mode, setMode] = useState<'from' | 'fix'>('from');
  const [from, setFrom] = useState<string | null>(isoToday());
  const [reason, setReason] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function go() {
    if (!reason.trim()) return setErr('Nhập lý do đổi định mức.');
    if (mode === 'from' && !from) return setErr('Nhập ngày áp dụng.');
    setBusy(true);
    try { await onSave(mode === 'from' ? from : null, reason.trim()); } catch (e) { setErr(errorText(e)); setBusy(false); }
  }
  return (
    <Dialog title="Lưu định mức" onClose={onClose} width={720} footer={<>
      {err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{approval ? 'Lưu xong chờ duyệt, định mức đang dùng chưa đổi.' : 'Lệnh sản xuất đã lập giữ định mức cũ.'}</span>}
      <button className="btn" onClick={onClose}>Huỷ</button>
      <button className="btn btn-primary" disabled={busy} onClick={go} data-testid="bom-save-ok">{approval ? 'Lưu, gửi duyệt' : 'Lưu'}</button></>}>
      <BomDiff before={before} after={after} />
      <div className="form-grid">
        <div className="span3" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
          <label className="tb-field"><input type="radio" checked={mode === 'from'} onChange={() => setMode('from')} /> Áp dụng từ ngày</label>
          <span style={{ width: 140 }}><DateInput value={from} onChange={setFrom} disabled={mode !== 'from'} /></span>
          <span className="muted small">bản đang dùng giữ cho các ngày trước đó</span>
        </div>
        <div className="span3" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
          <label className="tb-field"><input type="radio" checked={mode === 'fix'} data-testid="bom-mode-fix" onChange={() => setMode('fix')} /> Sửa sai: thay bản đang dùng {currentFrom ? `từ ${fmtDate(currentFrom)}` : 'từ đầu'}</label>
          <span className="muted small">báo cáo các kỳ trước tính lại theo số mới</span>
        </div>
        <label className="fld span3"><span>Lý do đổi<i className="req">*</i></span><input className="inp" value={reason} maxLength={500} autoFocus placeholder="VD: đổi nhà cung cấp gỗ, khổ ván lớn hơn" onChange={(e) => setReason(e.target.value)} data-testid="bom-reason" /></label>
      </div>
    </Dialog>
  );
}

function NewSetDialog({ product, codes, onClose, onSave }: { product: Product; codes: string[]; onClose: () => void; onSave: (b: { code: string | null; name: string | null; note: string | null; kind: Kind }) => Promise<void> }) {
  const [f, setF] = useState({ code: '', name: '', note: '', kind: 'production' as Kind });
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function go() {
    setBusy(true);
    try { await onSave({ code: f.code.trim() || null, name: f.name.trim() || null, note: f.note.trim() || null, kind: f.kind }); } catch (e) { setErr(errorText(e)); }
    setBusy(false);
  }
  return (
    <Dialog title={`Thêm bộ định mức cho ${product.code}`} onClose={onClose} width={620} footer={<>
      {err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Bộ mới chép số lượng đang có trên màn. Đã có: {codes.join(', ')}.</span>}
      <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={go} data-testid="bom-new-ok">Thêm</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã bộ</span><input className="inp" value={f.code} maxLength={20} placeholder="Để trống: tự cấp" onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="bom-new-code" /></label>
        <label className="fld span2"><span>Tên</span><input className="inp" value={f.name} maxLength={200} placeholder="VD: Dùng gỗ cao su" onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="bom-new-name" /></label>
        <label className="fld"><span>Dùng cho</span><select className="inp" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value as Kind })} data-testid="bom-new-kind">
          {Object.entries(KINDS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
      <p className="muted small">Làm thử: chỉ dùng khi chọn tay trên lệnh sản xuất. Gia công ngoài: lệnh gia công tự lấy; chưa khai thì lấy bộ sản xuất mặc định.</p>
    </Dialog>
  );
}

function DefaultDialog({ set, onClose, onSave }: { set: BomSet; onClose: () => void; onSave: (from: string | null) => Promise<void> }) {
  const [from, setFrom] = useState<string | null>(isoToday());
  const [err, setErr] = useState('');
  return (
    <Dialog title={`Đặt bộ ${set.code} làm mặc định`} onClose={onClose} width={520} footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
      <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" data-testid="bom-default-ok" onClick={() => onSave(from).catch((e) => setErr(errorText(e)))}>Đặt mặc định</button></>}>
      <label className="fld"><span>Từ ngày</span><DateInput value={from} onChange={setFrom} /></label>
      <p className="muted small">Lệnh lập từ ngày này, hoạch định vật tư và báo cáo so định mức lấy bộ này. Các ngày trước vẫn theo bộ cũ.</p>
    </Dialog>
  );
}

type TreeRow = { id: number; level: number; item_code: string; item_name: string; unit: string; per_parent: number; per_root: number; has_bom: boolean; price: number | null; amount: number };

function TreeDialog({ product, versionId, onClose }: { product: Product; versionId?: number; onClose: () => void }) {
  const [t, setT] = useState<{ amount: number; rows: TreeRow[] } | null>(null);
  useEffect(() => { get<{ amount: number; rows: TreeRow[] }>(`/boms/${product.id}/tree`, { versionId }).then(setT, (e) => { toast(errorText(e), 'error'); onClose(); }); }, [product.id, versionId]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Dialog title={`Cây cấu trúc ${product.code} — ${product.name}`} onClose={onClose} width={860} footer={<>
      <span className="grow muted small">Cấp dưới theo định mức mặc định hôm nay. Tiền theo giá bình quân tồn kho, hết tồn thì giá mua ở danh mục; chưa có nhân công, chi phí chung.</span><button className="btn" onClick={onClose}>Đóng</button></>}>
      {!t ? <Empty text="Đang tải…" /> : (
        <table className="plain-table" data-testid="bom-tree-table">
          <thead><tr><th>Mặt hàng</th><th>ĐVT</th><th className="r">Cho 1 cấp trên</th><th className="r">Cho 1 {product.unit}</th><th className="r">Đơn giá</th><th className="r">Tiền</th></tr></thead>
          <tbody>{t.rows.map((r) => (
            <tr key={r.id}><td style={{ paddingLeft: 8 + (r.level - 1) * 22 }}>{r.has_bom ? <b>{r.item_code} — {r.item_name}</b> : `${r.item_code} — ${r.item_name}`}</td><td>{r.unit}</td><td className="r">{qty(Number(r.per_parent))}</td>
              <td className="r">{qty(Number(r.per_root))}</td><td className="r">{r.price === null ? '' : fmtMoney(r.price, 2)}</td><td className="r">{r.has_bom ? <b>{fmtMoney(r.amount)}</b> : fmtMoney(r.amount)}</td></tr>))}</tbody>
          <tfoot><tr><td colSpan={5}><b>Tiền vật tư cho 1 {product.unit}</b></td><td className="r"><b>{fmtMoney(t.amount)}</b></td></tr></tfoot>
        </table>
      )}
    </Dialog>
  );
}

type UseRow = { id: number; level: number; product_id: number; product_code: string; product_name: string; product_unit: string; via: string | null; per_unit: number; bom: string; is_default: boolean };

function WhereDialog({ onClose, onPick }: { onClose: () => void; onPick: (productId: number) => void }) {
  const opts = useStockItemOpts();
  const [id, setId] = useState<number | null>(null);
  const [rows, setRows] = useState<UseRow[]>([]);
  useEffect(() => { if (id) get<UseRow[]>(`/boms/where-used/${id}`).then(setRows, (e) => toast(errorText(e), 'error')); else setRows([]); }, [id]);
  const cols = useMemo<Column<UseRow>[]>(() => [
    { key: 'level', title: 'Cấp', type: 'number', width: 60 },
    { key: 'product_code', title: 'Mã', width: 100 },
    { key: 'product_name', title: 'Sản phẩm', width: 240 },
    { key: 'via', title: 'Qua bán thành phẩm', width: 130 },
    { key: 'per_unit', title: 'Cần cho 1 SP', type: 'number', decimals: 4, width: 110 },
    { key: 'bom', title: 'Bộ định mức', width: 160, value: (r) => r.bom + (r.bom && r.is_default ? ' (mặc định)' : '') },
  ], []);
  return (
    <Dialog title="Vật tư dùng ở đâu" onClose={onClose} width={900} footer={<><span className="grow muted small">Bấm đúp một dòng để mở định mức của sản phẩm đó.</span><button className="btn" onClick={onClose}>Đóng</button></>}>
      <label className="fld"><span>Vật tư, bán thành phẩm</span><Combo value={id ? String(id) : null} options={opts} dropdownWidth={460} onChange={(v) => setId(v ? Number(v) : null)} /></label>
      <div style={{ height: 340, display: 'flex', marginTop: 10 }}>
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} onOpen={(r) => onPick(r.product_id)} storageKey="bom-where" exportName="Vat tu dung o dau" emptyText={id ? 'Chưa sản phẩm nào dùng' : 'Chọn vật tư'} />
      </div>
    </Dialog>
  );
}

type OpenOrder = { line_id: number; code: string; order_date: string; due_date: string | null; quantity: number; completed: number; bom: string | null; blocked: string | null };

function ApplyDialog({ version, onClose }: { version: Version; onClose: () => void }) {
  const [rows, setRows] = useState<OpenOrder[] | null>(null);
  const [sel, setSel] = useState<number[]>([]);
  const [busy, setBusy] = useState(false);
  useEffect(() => { get<OpenOrder[]>(`/boms/versions/${version.id}/orders`).then(setRows, (e) => { toast(errorText(e), 'error'); onClose(); }); }, [version.id]); // eslint-disable-line react-hooks/exhaustive-deps
  async function go() {
    setBusy(true);
    try {
      await post(`/boms/versions/${version.id}/apply`, { line_ids: sel });
      toast(`Đã đưa định mức mới vào ${sel.length} lệnh.`);
      onClose();
    } catch (e) { toast(errorText(e), 'error'); setBusy(false); }
  }
  return (
    <Dialog title={`Lệnh sản xuất đang mở: lấy bản ${version.version_no}?`} onClose={onClose} width={760} footer={<>
      <span className="grow muted small">Lệnh không chọn giữ định mức lúc lập. Lệnh đã xuất vật tư hoặc đã báo hoàn thành không đổi được.</span>
      <button className="btn" onClick={onClose}>Để sau</button><button className="btn btn-primary" disabled={busy || sel.length === 0 || !can('voucher.edit')} onClick={go} data-testid="bom-apply-ok">Đổi {sel.length || ''} lệnh</button></>}>
      {!rows ? <Empty text="Đang tải…" /> : rows.length === 0 ? <Empty text="Không có lệnh sản xuất nào đang mở cho sản phẩm này" /> : (
        <table className="plain-table" data-testid="bom-apply">
          <thead><tr><th style={{ width: 30 }} /><th>Lệnh</th><th>Ngày lệnh</th><th className="r">Số lượng</th><th className="r">Đã hoàn thành</th><th>Định mức đang dùng</th><th /></tr></thead>
          <tbody>{rows.map((r) => (
            <tr key={r.line_id}><td><input type="checkbox" aria-label={r.code} disabled={!!r.blocked} checked={sel.includes(r.line_id)} onChange={(e) => setSel(e.target.checked ? [...sel, r.line_id] : sel.filter((x) => x !== r.line_id))} /></td>
              <td>{r.code}</td><td>{fmtDate(r.order_date)}</td><td className="r">{fmtMoney(r.quantity, 3)}</td><td className="r">{fmtMoney(r.completed, 3)}</td><td>{r.bom ?? 'Định mức lúc lập lệnh'}</td><td className="muted small">{r.blocked}</td></tr>))}</tbody>
        </table>
      )}
    </Dialog>
  );
}
