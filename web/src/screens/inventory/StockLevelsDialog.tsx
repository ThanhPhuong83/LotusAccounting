import { useEffect, useState } from 'react';
import { Warehouse } from 'lucide-react';
import { MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, put } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import type { Row } from '../CatalogScreen';

type Level = { warehouse_id: number; warehouse_code: string; warehouse_name: string; on_hand: number; min_stock: number | null; max_stock: number | null };

/** Nút "Tồn tối thiểu theo kho" trên danh mục mặt hàng (mặt hàng đang chọn). */
export function StockLevelsButton({ sel }: { sel: Row | null }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button className="btn" disabled={!sel || sel.item_type === 'service'} onClick={() => setOpen(true)} title="Khai tồn tối thiểu, tối đa riêng cho từng kho">
        <Warehouse size={15} /> Tồn tối thiểu theo kho
      </button>
      {open && sel && <StockLevelsDialog itemId={sel.id} onClose={() => setOpen(false)} />}
    </>
  );
}

/** Tồn tối thiểu, tối đa của mặt hàng ở từng kho (257). Mức cả đơn vị = số lớn hơn giữa mức chung trên mặt hàng và tổng các kho. */
function StockLevelsDialog({ itemId, onClose }: { itemId: number; onClose: () => void }) {
  const [head, setHead] = useState({ code: '', unit: '', min: 0 });
  const [rows, setRows] = useState<Level[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const canEdit = can('cat.edit');
  useEffect(() => {
    get<{ item_code: string; unit: string | null; min_stock: number; rows: Level[] }>(`/items/${itemId}/stock-levels`).then((d) => {
      setHead({ code: d.item_code, unit: d.unit ?? '', min: Number(d.min_stock) });
      setRows(d.rows.map((r) => ({ ...r, on_hand: Number(r.on_hand), min_stock: Number(r.min_stock) || null, max_stock: Number(r.max_stock) || null })));
    }, (e) => setErr(errorText(e)));
  }, [itemId]);
  const set = (id: number, p: Partial<Level>) => setRows((rs) => rs.map((r) => (r.warehouse_id === id ? { ...r, ...p } : r)));
  const sum = rows.reduce((s, r) => s + (r.min_stock ?? 0), 0);

  async function save() {
    setBusy(true);
    setErr('');
    try {
      await put(`/items/${itemId}/stock-levels`, { levels: rows.map((r) => ({ warehouse_id: r.warehouse_id, min_stock: r.min_stock ?? 0, max_stock: r.max_stock ?? 0 })) });
      toast('Đã lưu tồn tối thiểu theo kho.');
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Tồn tối thiểu theo kho — ${head.code}`} onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow">{err}</div>
        : <span className="muted small grow">Cả đơn vị: <b>{fmtMoney(Math.max(sum, head.min), 3)} {head.unit}</b>, số lớn hơn giữa mức chung {fmtMoney(head.min, 3)} và tổng các kho {fmtMoney(sum, 3)}.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || !canEdit} onClick={save}>Lưu</button></>}>
      <table className="mini-table" data-testid="stock-levels">
        <thead><tr><th>Kho</th><th className="num" style={{ width: 120 }}>Tồn hiện tại</th><th className="num" style={{ width: 130 }}>Tồn tối thiểu</th><th className="num" style={{ width: 130 }}>Tồn tối đa</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.warehouse_id}>
              <td>{r.warehouse_code} — {r.warehouse_name}</td>
              <td className={'num' + (r.min_stock && r.on_hand < r.min_stock ? ' text-err' : '')}>{fmtMoney(r.on_hand, 3)}</td>
              <td><MoneyInput value={r.min_stock} decimals={3} disabled={!canEdit} onChange={(v) => set(r.warehouse_id, { min_stock: v })} /></td>
              <td><MoneyInput value={r.max_stock} decimals={3} disabled={!canEdit} onChange={(v) => set(r.warehouse_id, { max_stock: v })} /></td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="muted small" style={{ marginTop: 8 }}>Để trống là không theo dõi kho đó. Nhiều mặt hàng: nhập Excel ở Nhập danh mục, số dư đầu kỳ, loại Tồn tối thiểu theo kho.</p>
    </Dialog>
  );
}
