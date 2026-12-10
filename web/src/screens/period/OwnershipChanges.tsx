import { useEffect, useState } from 'react';
import { Percent, Plus, Trash2 } from 'lucide-react';
import { DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import type { Row } from '../CatalogScreen';

type Change = { id: number; change_date: string; ownership_percent: number; consideration: number; note: string | null; loses_control: boolean };

/** Nút trên danh mục quan hệ hợp nhất: các lần thay đổi tỷ lệ sở hữu công ty con (mua thêm / bán bớt; lần cuối có thể là thoái vốn mất quyền kiểm soát). */
export function OwnershipChangesButton({ sel }: { sel: Row | null }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button className="btn" disabled={!sel || sel.method === 'equity'} title="Mua thêm / bán bớt cổ phần công ty con, thoái vốn mất quyền kiểm soát" onClick={() => setOpen(true)}>
        <Percent size={14} /> Thay đổi tỷ lệ sở hữu
      </button>
      {open && sel && <OwnershipChangesDialog link={sel} onClose={() => setOpen(false)} />}
    </>
  );
}

function OwnershipChangesDialog({ link, onClose }: { link: Row; onClose: () => void }) {
  const [rows, setRows] = useState<Change[]>([]);
  const [v, setV] = useState({ change_date: isoToday() as string | null, ownership_percent: null as number | null, consideration: null as number | null, note: '', loses_control: false });
  const [err, setErr] = useState('');
  const edit = can('sys.admin');
  const load = () => get<Change[]>(`/consolidation-links/${link.id}/changes`).then(setRows, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  async function add() {
    try {
      await post(`/consolidation-links/${link.id}/changes`, { change_date: v.change_date, ownership_percent: v.ownership_percent, consideration: v.consideration ?? 0, note: v.note || null, loses_control: v.loses_control });
      setErr('');
      setV({ ...v, ownership_percent: null, consideration: null, note: '', loses_control: false });
      await load();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function remove(c: Change) {
    if (!(await confirmDialog(`Xoá lần thay đổi ngày ${fmtDate(c.change_date)}?`, { danger: true, okText: 'Xoá' }))) return;
    await del(`/consolidation-links/changes/${c.id}`).then(load, (e) => toast(errorText(e), 'error'));
  }
  return (
    <Dialog title={<>Thay đổi tỷ lệ sở hữu — {String(link.parent_code)} → {String(link.subsidiary_code)} (ban đầu {Number(link.ownership_percent)}%)</>} onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Vẫn kiểm soát: chênh lệch so với phần tài sản thuần ghi vào LNST chưa phân phối, lãi / lỗ sổ riêng khi bán bớt loại khỏi kết quả hợp nhất. Mất quyền kiểm soát: từ ngày đó không cộng công ty con, lãi / lỗ thoái vốn tính lại theo hợp nhất; phần còn giữ ≥ 20% là công ty liên kết (vốn chủ sở hữu), dưới 20% là đầu tư khác.</span>}
        <button className="btn" onClick={onClose}>Đóng</button></>}>
      <table className="plain-table">
        <thead><tr><th>Ngày</th><th className="num">Tỷ lệ sau thay đổi (%)</th><th className="num">Tiền mua thêm / thu về</th><th>Ghi chú</th><th /></tr></thead>
        <tbody>
          {rows.map((c) => (
            <tr key={c.id}><td>{fmtDate(c.change_date)}</td><td className="num">{Number(c.ownership_percent)}</td><td className="num">{fmtMoney(c.consideration)}</td><td>{c.loses_control && <b>Mất quyền kiểm soát{Number(c.ownership_percent) > 0 ? (Number(c.ownership_percent) >= 20 ? ' — còn là công ty liên kết' : ' — còn là đầu tư khác') : ' — bán hết'}. </b>}{c.note}</td>
              <td>{edit && <button className="icon-btn" title="Xoá" onClick={() => remove(c)}><Trash2 size={14} /></button>}</td></tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={5} className="muted center">Chưa có thay đổi</td></tr>}
        </tbody>
      </table>
      {edit && (
        <div className="form-grid" style={{ marginTop: 10 }}>
          <label className="fld"><span>Ngày thay đổi</span><DateInput value={v.change_date} onChange={(x) => setV({ ...v, change_date: x })} /></label>
          <label className="fld"><span>{v.loses_control ? 'Tỷ lệ còn giữ sau thoái vốn (%)' : 'Tỷ lệ sở hữu sau thay đổi (%)'}</span><MoneyInput value={v.ownership_percent} decimals={2} onChange={(x) => setV({ ...v, ownership_percent: x })} /></label>
          <label className="fld"><span>Số tiền mua thêm / thu về (đ)</span><MoneyInput value={v.consideration} onChange={(x) => setV({ ...v, consideration: x })} /></label>
          <label className="fld fld-check" title="Thoái vốn làm mất quyền kiểm soát — phải là lần thay đổi cuối cùng"><input type="checkbox" checked={v.loses_control} onChange={(e) => setV({ ...v, loses_control: e.target.checked })} /> Mất quyền kiểm soát</label>
          <label className="fld span2"><span>Ghi chú</span><input className="inp" value={v.note} onChange={(e) => setV({ ...v, note: e.target.value })} /></label>
          <div className="fld"><span>&nbsp;</span><button className="btn btn-primary" disabled={!v.change_date || (v.ownership_percent == null || (!v.loses_control && !v.ownership_percent))} onClick={add}><Plus size={14} /> Thêm</button></div>
        </div>
      )}
    </Dialog>
  );
}
