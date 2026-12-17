import { useMemo } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { Combo, MoneyInput } from '../../components/inputs';
import { useCatalog } from '../../lib/catalog';
import { fmtMoney } from '../../lib/format';

/** Một người bồi thường hàng hỏng: Nợ TK 1388 (phải thu khác) hoặc 334 (trừ vào lương), đối tượng, số tiền. */
export type CompLine = { account: string | null; partner_id: number | null; amount: number | null; note: string };

export const emptyComp = (): CompLine => ({ account: null, partner_id: null, amount: null, note: '' });

export const compBody = (lines: CompLine[]) =>
  lines.filter((c) => c.account || c.partner_id || c.amount).map((c) => ({ account: c.account, partner_id: c.partner_id, amount: c.amount ?? 0, note: c.note || null }));

/** Bảng nhập người bồi thường (xuất huỷ hàng không đạt, sản phẩm hỏng trong sản xuất). */
export function CompensationLines({ value, onChange, credit, limit }: { value: CompLine[]; onChange: (v: CompLine[]) => void; credit: string; limit?: number | null }) {
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const accOpts = useMemo(() => accounts.filter((a) => a.is_detail && a.is_active && (a.code.startsWith('1388') || a.code.startsWith('334')))
    .map((a) => ({ value: a.code, label: `${a.code} — ${a.name}`, code: a.code })), [accounts]);
  const ptOpts = useMemo(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), label: `${p.code} — ${p.name}`, code: p.code })), [partners]);
  const total = value.reduce((s, c) => s + (c.amount ?? 0), 0);
  const upd = (k: number, p: Partial<CompLine>) => onChange(value.map((c, j) => (j === k ? { ...c, ...p } : c)));
  return (
    <div style={{ marginTop: 10 }} data-testid="comp-lines">
      <div className="muted small">Người bồi thường — ghi Nợ TK 1388 / 334, Có {credit}. Phần không bồi thường giữ nguyên ở TK đã ghi.</div>
      {value.length > 0 && (
        <table className="plain-table" style={{ marginTop: 4 }}>
          <thead><tr><th style={{ width: 170 }}>TK Nợ</th><th>Người bồi thường</th><th className="r" style={{ width: 140 }}>Số tiền</th><th>Ghi chú</th><th /></tr></thead>
          <tbody>
            {value.map((c, k) => (
              <tr key={k}>
                <td><Combo id={`comp-acc-${k}`} value={c.account} options={accOpts} dropdownWidth={340} onChange={(v) => upd(k, { account: v })} /></td>
                <td><Combo id={`comp-pt-${k}`} value={c.partner_id ? String(c.partner_id) : null} options={ptOpts} dropdownWidth={360} onChange={(v) => upd(k, { partner_id: v ? Number(v) : null })} /></td>
                <td><MoneyInput value={c.amount} onChange={(v) => upd(k, { amount: v })} /></td>
                <td><input className="inp" value={c.note} maxLength={500} onChange={(e) => upd(k, { note: e.target.value })} /></td>
                <td><button type="button" className="btn btn-sm" title="Bỏ dòng" onClick={() => onChange(value.filter((_, j) => j !== k))}><Trash2 size={13} /></button></td>
              </tr>
            ))}
          </tbody>
          <tfoot><tr><td colSpan={2} className="r">Cộng{limit != null ? ` (tối đa ${fmtMoney(limit)})` : ''}</td><td className="r">{fmtMoney(total)}</td><td colSpan={2} /></tr></tfoot>
        </table>
      )}
      <button type="button" className="btn btn-sm" style={{ marginTop: 4 }} data-testid="comp-add" onClick={() => onChange([...value, emptyComp()])}><Plus size={13} /> Thêm người bồi thường</button>
    </div>
  );
}
