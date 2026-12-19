import { useEffect, useMemo, useState } from 'react';
import { Save, X } from 'lucide-react';
import { Combo } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { useLoad } from '../inventory/WmsScreens';

// ================================================================ Tồn chuẩn (316): mức hàng cần có trên kệ theo loại điểm bán, riêng từng điểm bán — điện thoại gợi ý số đặt = tồn chuẩn − số đếm trên kệ

type Row = { item_id: number; code: string; name: string; unit: string; type_par: number | null; own_par: number | null };
type Opt = { id: number; code: string; name: string; is_active?: boolean };
const num = (s: string) => Number(s.trim().replace(',', '.'));
const show = (v: number | null) => (v == null ? '' : String(Number(v)).replace('.', ','));

/** Bảng khai mức của một loại điểm bán (typeId) hoặc mức riêng của một điểm bán (partnerId, kèm cột mức theo loại). */
function ParEditor({ typeId, partnerId, onSaved }: { typeId?: number; partnerId?: number; onSaved?: () => void }) {
  const own = partnerId != null;
  const [rows, load] = useLoad<Row[]>('/dms/par-levels', own ? { partnerId: String(partnerId) } : { outletTypeId: String(typeId) });
  const items = useCatalog('items');
  const [list, setList] = useState<Row[]>([]);
  const [val, setVal] = useState<Record<number, string>>({});
  const canEdit = can('dms.manage');
  useEffect(() => {
    if (!rows) return;
    setList(rows);
    setVal(Object.fromEntries(rows.map((r) => [r.item_id, show(own ? r.own_par : r.type_par)])));
  }, [rows, own]);
  const have = useMemo(() => new Set(list.map((r) => r.item_id)), [list]);
  const options = useMemo(() => items.filter((i) => i.is_active && ['goods', 'finished'].includes(i.item_type) && !have.has(i.id)).map((i) => ({ value: String(i.id), code: i.code, label: i.name })), [items, have]);
  function add(v: string | null) {
    const it = items.find((i) => String(i.id) === v);
    if (it) setList([...list, { item_id: it.id, code: it.code, name: it.name, unit: it.unit, type_par: null, own_par: null }]);
  }
  async function save() {
    const lines: { item_id: number; par_qty: number }[] = [];
    for (const r of list) {
      const s = (val[r.item_id] ?? '').trim();
      if (!s) { if (!own) { toast(`Nhập tồn chuẩn của ${r.code} hoặc bỏ dòng.`, 'error'); return; } continue; }
      const q = num(s);
      if (!Number.isFinite(q) || q < 0) { toast(`Tồn chuẩn của ${r.code} không hợp lệ.`, 'error'); return; }
      lines.push({ item_id: r.item_id, par_qty: q });
    }
    try {
      await put('/dms/par-levels', { outlet_type_id: own ? null : typeId, partner_id: own ? partnerId : null, lines });
      toast('Đã lưu tồn chuẩn.'); void load(); onSaved?.();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  if (!rows) return <div className="pad muted">Đang tải…</div>;
  return (
    <>
      {canEdit && <div className="toolbar">
        <div style={{ width: 340 }}><Combo value={null} id="dms-par-pick" options={options} onChange={add} placeholder="Thêm mặt hàng" /></div>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-par-save"><Save size={14} /> Lưu</button>
      </div>}
      <table className="tbl" data-testid="dms-par-list">
        <thead><tr><th>Mã hàng</th><th>Mặt hàng</th><th>ĐVT</th>{own && <th className="num">Theo loại điểm bán</th>}<th className="num">{own ? 'Riêng điểm này' : 'Tồn chuẩn'}</th><th /></tr></thead>
        <tbody>{list.map((r) => (
          <tr key={r.item_id}><td>{r.code}</td><td>{r.name}</td><td>{r.unit}</td>{own && <td className="num">{r.type_par == null ? '' : fmtMoney(r.type_par, 3)}</td>}
            <td className="num"><input className="inp" style={{ width: 110, textAlign: 'right' }} inputMode="decimal" disabled={!canEdit} value={val[r.item_id] ?? ''} placeholder={own && r.type_par != null ? 'theo loại' : ''}
              onChange={(e) => setVal({ ...val, [r.item_id]: e.target.value })} aria-label={`Tồn chuẩn ${r.code}`} data-testid={`dms-par-qty-${r.code}`} /></td>
            <td>{canEdit && r.type_par == null || canEdit && !own ? <button className="btn btn-sm" aria-label={`Bỏ ${r.code}`} onClick={() => setList(list.filter((x) => x.item_id !== r.item_id))}><X size={12} /></button> : null}</td></tr>))}</tbody>
      </table>
      {list.length === 0 && <div className="muted small pad">Chưa khai tồn chuẩn.</div>}
    </>
  );
}

/** Thẻ Tồn chuẩn ở màn Thiết lập. */
export function ParLevelsTab() {
  const [types] = useLoad<Opt[]>('/dms/outlet-types');
  const [typeId, setTypeId] = useState<number | null>(null);
  const active = (types ?? []).filter((t) => t.is_active !== false);
  useEffect(() => { if (typeId === null && active.length > 0) setTypeId(active[0].id); }, [active, typeId]);
  return (
    <div className="pad" style={{ maxWidth: 860 }}>
      <p className="muted small">Mức hàng cần có trên kệ của điểm bán, theo đơn vị tính chính. Nhân viên đếm hàng trên kệ khi ghé, điện thoại gợi ý số đặt = tồn chuẩn − số đếm (nhân viên sửa được). Điểm bán cần mức khác: khai ở màn Điểm bán, nút Tồn chuẩn riêng.</p>
      <label className="tb-field">Loại điểm bán <div style={{ width: 260 }}><Combo value={typeId ? String(typeId) : null} options={active.map((t) => ({ value: String(t.id), code: t.code, label: t.name }))}
        onChange={(v) => setTypeId(v ? Number(v) : null)} id="dms-par-type" /></div></label>
      {typeId ? <ParEditor key={typeId} typeId={typeId} /> : <div className="muted small pad">Chưa có loại điểm bán — khai ở thẻ Loại điểm bán.</div>}
    </div>
  );
}

/** Tồn chuẩn riêng của một điểm bán. */
export function OutletParDialog({ outlet, onClose }: { outlet: { id: number; code: string; name: string; outlet_type: string | null }; onClose: () => void }) {
  return (
    <Dialog title={`Tồn chuẩn riêng — ${outlet.code} · ${outlet.name}`} onClose={onClose} width={760} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <p className="muted small">Để trống: dùng mức của loại điểm bán{outlet.outlet_type ? ` (${outlet.outlet_type})` : ' (điểm này chưa có loại)'}. Nhập 0: điểm này không cần mặt hàng đó, không gợi ý.</p>
      <ParEditor partnerId={outlet.id} />
    </Dialog>
  );
}
