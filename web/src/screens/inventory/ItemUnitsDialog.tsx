import { useEffect, useState } from 'react';
import { Plus, Ruler, Trash2 } from 'lucide-react';
import { MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, put } from '../../lib/api';
import { invalidate } from '../../lib/catalog';
import { can } from '../../lib/session';
import type { Row } from '../CatalogScreen';

type U = { unit: string; factor: number | null; is_sale_default: boolean; is_purchase_default: boolean; barcode: string | null };

/** Nút "Đơn vị quy đổi" trên danh mục mặt hàng (mặt hàng đang chọn). */
export function ItemUnitsButton({ sel }: { sel: Row | null }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button className="btn" disabled={!sel || sel.item_type === 'service'} onClick={() => setOpen(true)}
        title="Thùng, hộp, lốc… quy ra đơn vị cơ bản — chọn khi mua, bán, đặt hàng">
        <Ruler size={15} /> Đơn vị quy đổi
      </button>
      {open && sel && <ItemUnitsDialog itemId={sel.id} onClose={() => setOpen(false)} />}
    </>
  );
}

/**
 * Đơn vị tính quy đổi của mặt hàng (140): mỗi dòng = 1 đơn vị bằng bao nhiêu đơn vị cơ bản; đơn vị mặc định khi bán / khi mua; mã vạch riêng.
 * Kho, giá vốn luôn tính theo đơn vị cơ bản; chứng từ đã lập giữ đơn vị và hệ số lúc lập.
 */
export function ItemUnitsDialog({ itemId, onClose }: { itemId: number; onClose: () => void }) {
  const [base, setBase] = useState('');
  const [code, setCode] = useState('');
  const [rows, setRows] = useState<U[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const canEdit = can('cat.edit');
  useEffect(() => {
    get<{ item_code: string; base_unit: string; units: U[] }>(`/items/${itemId}/units`).then((d) => {
      setBase(d.base_unit);
      setCode(d.item_code);
      setRows(d.units.map((u) => ({ ...u, factor: Number(u.factor) })));
    }, (e) => setErr(errorText(e)));
  }, [itemId]);
  const set = (i: number, p: Partial<U>) => setRows((rs) => rs.map((r, k) => (k === i ? { ...r, ...p } : r)));
  const only = (i: number, key: 'is_sale_default' | 'is_purchase_default', v: boolean) =>
    setRows((rs) => rs.map((r, k) => ({ ...r, [key]: k === i ? v : v ? false : r[key] })));

  async function save() {
    setBusy(true);
    setErr('');
    try {
      const units = rows.filter((r) => r.unit.trim() || r.factor).map((r) => ({ ...r, unit: r.unit.trim(), factor: r.factor ?? 0, barcode: r.barcode?.trim() || null }));
      await put(`/items/${itemId}/units`, { units });
      invalidate('item-units');
      toast('Đã lưu đơn vị quy đổi.');
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Đơn vị quy đổi — ${code}`} onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow">{err}</div>
        : <span className="muted small grow">Đơn vị cơ bản <b>{base}</b>: tồn kho, giá vốn, báo cáo kho luôn tính theo đơn vị này.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || !canEdit} onClick={save}>Lưu</button></>}>
      <table className="mini-table" data-testid="item-units">
        <thead><tr><th>Đơn vị</th><th className="num" style={{ width: 150 }}>= số {base || 'đơn vị cơ bản'}</th><th style={{ width: 90 }}>Mặc định bán</th>
          <th style={{ width: 90 }}>Mặc định mua</th><th>Mã vạch</th><th style={{ width: 30 }} /></tr></thead>
        <tbody>
          {rows.map((r, i) => (
            <tr key={i}>
              <td><input className="inp" value={r.unit} maxLength={30} placeholder="VD: Thùng" disabled={!canEdit} onChange={(e) => set(i, { unit: e.target.value })} /></td>
              <td><MoneyInput value={r.factor} decimals={6} disabled={!canEdit} onChange={(v) => set(i, { factor: v })} /></td>
              <td className="center"><input type="checkbox" checked={r.is_sale_default} disabled={!canEdit} onChange={(e) => only(i, 'is_sale_default', e.target.checked)} /></td>
              <td className="center"><input type="checkbox" checked={r.is_purchase_default} disabled={!canEdit} onChange={(e) => only(i, 'is_purchase_default', e.target.checked)} /></td>
              <td><input className="inp" value={r.barcode ?? ''} maxLength={60} disabled={!canEdit} onChange={(e) => set(i, { barcode: e.target.value })} /></td>
              <td>{canEdit && <button className="icon-btn" title="Bỏ đơn vị" onClick={() => setRows(rows.filter((_, k) => k !== i))}><Trash2 size={13} /></button>}</td>
            </tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={6} className="muted">Chưa có đơn vị quy đổi — mặt hàng chỉ dùng đơn vị {base}.</td></tr>}
        </tbody>
      </table>
      {canEdit && (
        <button className="btn btn-sm" style={{ marginTop: 6 }} disabled={rows.length >= 10}
          onClick={() => setRows([...rows, { unit: '', factor: null, is_sale_default: false, is_purchase_default: false, barcode: null }])}>
          <Plus size={13} /> Thêm đơn vị
        </button>
      )}
      <p className="muted small" style={{ marginTop: 8 }}>VD: Thùng = 24 {base || 'chai'}; Lốc = 6. Chứng từ đã lập giữ đơn vị và hệ số lúc lập; đổi hệ số chỉ áp dụng chứng từ mới.</p>
    </Dialog>
  );
}
