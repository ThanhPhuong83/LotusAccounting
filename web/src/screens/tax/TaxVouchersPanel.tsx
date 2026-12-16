import { useEffect, useMemo, useState } from 'react';
import { CalendarCheck, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, put } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Loại thuế, kỳ tính thuế của chứng từ nộp thuế (243)

export type TaxPeriod = { key: string; period_type: string; period_end: string; label: string; amount: number; unpaid: number };
type Item = { kind: string; kind_name: string; period_type: string | null; period_end: string | null; period: string | null; amount: number };
type PayVoucher = { id: number; voucher_type: string; voucher_no: string; date: string; description: string | null; accounts: { account: string; amount: number }[]; amount: number;
  allocated: number; unallocated: number; items: Item[] };
export type TaxKindOption = { kind: string; kind_name: string; account: string };

/** Ô chọn kỳ tính thuế của một loại thuế; trống = trừ vào kỳ có hạn nộp sớm nhất. */
export function TaxPeriodSelect({ kind, value, onChange, onLoaded }: { kind: string; value: string; onChange: (key: string, p: TaxPeriod | undefined) => void;
  onLoaded?: (p: TaxPeriod[]) => void }) {
  const [list, setList] = useState<TaxPeriod[]>([]);
  useEffect(() => {
    let live = true;
    setList([]);
    get<TaxPeriod[]>('/tax/payment-periods', { kind }).then((r) => { if (live) { setList(r); onLoaded?.(r); } }, (e) => toast(errorText(e), 'error'));
    return () => { live = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [kind]);
  return (
    <select className="inp" value={value} data-testid="tax-period" onChange={(e) => onChange(e.target.value, list.find((p) => p.key === e.target.value))}>
      <option value="">Không ghi kỳ (trừ kỳ có hạn sớm nhất)</option>
      {/* Kỳ đã ghi nhưng không còn trong danh sách (kỳ cũ) vẫn giữ. */}
      {value && !list.some((p) => p.key === value) && <option value={value}>{value.slice(2)}</option>}
      {list.map((p) => <option key={p.key} value={p.key}>{p.label}{p.unpaid > 0 ? ` — còn nợ ${fmtMoney(p.unpaid)}` : ''}</option>)}
    </select>
  );
}

const keyOf = (i: { period_type: string | null; period_end: string | null }) => (i.period_type && i.period_end ? `${i.period_type}:${i.period_end.slice(0, 10)}` : '');

export function TaxVouchersPanel({ kinds, onChanged }: { kinds: TaxKindOption[]; onChanged: () => void }) {
  const [from, setFrom] = useState<string | null>(`${isoToday().slice(0, 4)}-01-01`);
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<PayVoucher[]>([]);
  const [loading, setLoading] = useState(false);
  const [onlyMissing, setOnlyMissing] = useState(false);
  const [edit, setEdit] = useState<PayVoucher | null>(null);
  async function load() {
    setLoading(true);
    try {
      setRows(await get<PayVoucher[]>('/tax/payment-vouchers', { from, to }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const cols = useMemo<Column<PayVoucher>[]>(() => [
    { key: 'date', title: 'Ngày nộp', type: 'date', width: 96 },
    { key: 'voucher_no', title: 'Số chứng từ', width: 116 },
    { key: 'description', title: 'Diễn giải', width: 280 },
    { key: 'accounts', title: 'TK', width: 110, value: (r) => r.accounts.map((a) => a.account).join(', ') },
    { key: 'amount', title: 'Số nộp', type: 'money', width: 130, total: true },
    { key: 'items', title: 'Loại thuế, kỳ đã ghi', width: 360, value: (r) => r.items.map((i) => `${i.kind_name}${i.period ? ` ${i.period.toLowerCase()}` : ' (chưa ghi kỳ)'}: ${fmtMoney(i.amount)}`).join('; ') },
    { key: 'unallocated', title: 'Chưa ghi kỳ', type: 'money', width: 120, total: true, cellClass: (r) => (r.unallocated > 0 ? 'text-err' : undefined) },
  ], []);
  const canEdit = can('voucher.post');
  return (
    <>
      <div className="toolbar" style={{ padding: 0 }}>
        <label className="tb-field">Từ ngày <span style={{ width: 130 }}><DateInput value={from} onChange={setFrom} /></span></label>
        <label className="tb-field">Đến ngày <span style={{ width: 130 }}><DateInput value={to} onChange={setTo} /></span></label>
        <button className="btn" disabled={loading} onClick={load}><RefreshCw size={14} /> Xem chứng từ</button>
        <label className="tb-field"><input type="checkbox" checked={onlyMissing} onChange={(e) => setOnlyMissing(e.target.checked)} /> Chỉ chứng từ chưa ghi đủ kỳ</label>
        <span className="muted small">Nhấp đúp để ghi loại thuế, kỳ tính thuế. Không đổi sổ cái.</span>
      </div>
      <div style={{ flex: 1, minHeight: 300, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={rows.filter((r) => !onlyMissing || r.unallocated > 0)} columns={cols} rowKey={(r) => r.id} totalsOnTop loading={loading} onOpen={(r) => canEdit && setEdit(r)}
          rowMenu={(r) => [{ label: 'Ghi loại thuế, kỳ', icon: <CalendarCheck size={14} />, onClick: () => setEdit(r), disabled: !canEdit }]}
          storageKey="tax/payments/vouchers" exportName={`Chung tu nop thue ${from}_${to}`} emptyText="Không có chứng từ nộp thuế trong khoảng ngày" />
      </div>
      {edit && <AllocationDialog v={edit} kinds={kinds} onClose={() => setEdit(null)} onDone={() => { setEdit(null); load(); onChanged(); }} />}
    </>
  );
}

type Line = { kind: string; key: string; amount: number | null };

function AllocationDialog({ v, kinds, onClose, onDone }: { v: PayVoucher; kinds: TaxKindOption[]; onClose: () => void; onDone: () => void }) {
  const usable = kinds.filter((k) => v.accounts.some((a) => a.account.startsWith(k.account)));
  const [lines, setLines] = useState<Line[]>(() => (v.items.length ? v.items.map((i) => ({ kind: i.kind, key: keyOf(i), amount: i.amount }))
    : v.accounts.map((a) => ({ kind: usable.find((k) => a.account.startsWith(k.account))?.kind ?? usable[0]?.kind ?? '', key: '', amount: a.amount }))));
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const set = (k: number, p: Partial<Line>) => setLines(lines.map((l, j) => (j === k ? { ...l, ...p } : l)));
  const sum = lines.reduce((a, l) => a + (l.amount ?? 0), 0);
  async function save() {
    setBusy(true);
    setErr('');
    try {
      await put(`/tax/payment-vouchers/${v.id}/allocations`, { items: lines.filter((l) => l.kind && l.amount).map((l) => ({
        kind: l.kind, period_type: l.key ? l.key[0] : null, period_end: l.key ? l.key.slice(2) : null, amount: l.amount })) });
      toast(`Đã ghi loại thuế, kỳ cho ${v.voucher_no}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Loại thuế, kỳ tính thuế — ${v.voucher_no} ngày ${fmtDate(v.date)}`} onClose={onClose} width={820}
      footer={<>{err ? <div className="form-error grow" data-testid="tax-alloc-err">{err}</div>
        : <span className={'small grow ' + (sum > v.amount ? 'text-err' : 'muted')}>Đã ghi {fmtMoney(sum)} / {fmtMoney(v.amount)}; phần chưa ghi tính là thuế của đơn vị, trừ kỳ có hạn sớm nhất.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save} data-testid="tax-alloc-save">Lưu</button></>}>
      <table className="mini-table" data-testid="tax-alloc">
        <thead><tr><th style={{ width: 250 }}>Loại thuế</th><th>Kỳ tính thuế</th><th className="num" style={{ width: 150 }}>Số tiền</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>{lines.map((l, k) => (
          <tr key={k}>
            <td><select className="inp" value={l.kind} onChange={(e) => set(k, { kind: e.target.value, key: '' })}>
              {usable.map((x) => <option key={x.kind} value={x.kind}>{x.kind_name} (TK {x.account})</option>)}</select></td>
            <td>{l.kind && <TaxPeriodSelect kind={l.kind} value={l.key} onChange={(key) => set(k, { key })} />}</td>
            <td><MoneyInput value={l.amount} onChange={(x) => set(k, { amount: x })} /></td>
            <td><button className="icon-btn" title="Bỏ dòng" onClick={() => setLines(lines.filter((_, j) => j !== k))}><Trash2 size={14} /></button></td>
          </tr>))}</tbody>
      </table>
      <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => setLines([...lines, { kind: usable[0]?.kind ?? '', key: '', amount: Math.max(0, v.amount - sum) || null }])}><Plus size={13} /> Thêm dòng</button>
    </Dialog>
  );
}
