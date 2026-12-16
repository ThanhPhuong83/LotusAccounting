import { useEffect, useMemo, useState } from 'react';
import { Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, type ComboOption } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, put } from '../../lib/api';

type Row = {
  seller_tax_code: string; seller_name: string | null; line_key: string; line_name: string; item_id: number; item_code: string; item_name: string; item_unit: string;
  item_active: boolean; updated_at: string;
};
const keyOf = (r: Row) => `${r.seller_tax_code}|${r.line_key}`;

/** Bảng ghép mã: tên hàng trên hoá đơn của từng người bán ↔ mặt hàng. Sửa ở đây thì hoá đơn chờ mã hàng và lần đọc tệp sau ghép theo. */
export function PurchaseXmlMaps({ items, canEdit, onChanged }: { items: ComboOption[]; canEdit: boolean; onChanged: () => void }) {
  const [rows, setRows] = useState<Row[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Row | null>(null);

  async function load() {
    setLoading(true);
    try {
      const r = await get<Row[]>('/purchase-xml/maps');
      setRows(r);
      setSel((s) => (s ? r.find((x) => keyOf(x) === keyOf(s)) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => { void load(); }, []);

  async function change(r: Row, itemId: number) {
    try {
      await put('/purchase-xml/maps', { seller_tax_code: r.seller_tax_code, line_key: r.line_key, item_id: itemId });
      toast('Đã đổi mã ghép — hoá đơn chờ cập nhật theo. Chứng từ đã lập không đổi.');
      await load();
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: Row) {
    if (!(await confirmDialog(<>Bỏ ghép <b>{r.line_name}</b> với <b>{r.item_code}</b>? Lần đọc hoá đơn sau sẽ dò lại theo mã hàng, tên hàng.</>, { danger: true, okText: 'Bỏ ghép' }))) return;
    try {
      await del(`/purchase-xml/maps?seller=${encodeURIComponent(r.seller_tax_code)}&key=${encodeURIComponent(r.line_key)}`);
      await load();
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const cols = useMemo<Column<Row>[]>(() => [
    { key: 'seller_tax_code', title: 'MST người bán', width: 120 },
    { key: 'seller_name', title: 'Người bán', width: 260 },
    { key: 'line_name', title: 'Tên hàng trên hoá đơn', width: 340 },
    { key: 'item_code', title: 'Mã hàng', width: 110 },
    { key: 'item_name', title: 'Mặt hàng trong phần mềm', width: 300 },
    { key: 'item_unit', title: 'ĐVT', width: 70 },
    { key: 'item_active', title: 'Đang dùng', type: 'bool', width: 80 },
    { key: 'updated_at', title: 'Cập nhật', type: 'date', width: 95 },
  ], []);

  return (
    <div className="split-fill" style={{ display: 'flex', flexDirection: 'column' }} data-testid="xml-maps">
      <div className="toolbar">
        {sel ? (
          <>
            <span className="small">Ghép <b>{sel.line_name}</b> với</span>
            <span style={{ width: 320 }}><Combo value={String(sel.item_id)} options={items} dropdownWidth={420} disabled={!canEdit}
              onChange={(v) => { if (v && Number(v) !== sel.item_id) void change(sel, Number(v)); }} /></span>
            <button className="btn" disabled={!canEdit} onClick={() => void remove(sel)}><Trash2 size={14} /> Bỏ ghép</button>
          </>
        ) : <span className="muted small">Chọn một dòng để đổi mã ghép. Phần mềm tự thêm dòng khi bạn thêm mã, chọn mã cho hoá đơn chờ hoặc lập hoá đơn mua từ tệp.</span>}
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={cols} rowKey={keyOf} selectedKey={sel ? keyOf(sel) : undefined} onSelect={setSel} loading={loading} storageKey="purchase.xml-maps"
          exportName="Bảng ghép mã hàng hoá đơn mua" />
      </div>
    </div>
  );
}
