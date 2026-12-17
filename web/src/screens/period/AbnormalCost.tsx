import { useEffect, useMemo, useState } from 'react';
import { Plus, Settings2, Trash2 } from 'lucide-react';
import { MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtMoney } from '../../lib/format';
import { usePlants } from '../../lib/plants';
import { can } from '../../lib/session';

// ================================================================ Nhân công, chi phí chung cố định trên mức bình thường (273)

export type AbnormalSource = { kind: 'labor' | 'overhead'; account: string; name: string; job_id: number | null; job_code: string | null; amount: number; suggest_amount: number; basis: string };
export type AbnormalInfo = { labor_rate: number | null; fixed_accounts: string[]; rows: AbnormalSource[];
  capacities: { plant_id: number | null; plant_code: string | null; basis: 'machine' | 'labor'; hours: number; note: string | null; actual: number }[] };
export type AbnormalRow = { key: string; amount: number | null; reason: string };
export type AbnormalSaved = { kind: string; account: string; job_id: number | null; amount: number; reason: string };
export const abKey = (x: { kind: string; account: string; job_id: number | null }) => `${x.kind}:${x.account}:${x.job_id ?? 0}`;
const h2 = (v: number) => fmtMoney(Number(v), 2);

/** Dòng ban đầu: kết quả đã lưu, hoặc mọi khoản có gợi ý (để trống số tiền, kế toán bấm Lấy theo gợi ý). */
export function abnormalRows(info: AbnormalInfo | undefined, saved: AbnormalSaved[] | undefined): AbnormalRow[] {
  if (saved) return saved.map((x) => ({ key: abKey(x), amount: Number(x.amount), reason: x.reason }));
  return (info?.rows ?? []).filter((r) => Number(r.suggest_amount) > 0).map((r) => ({ key: abKey(r), amount: null, reason: '' }));
}

export function abnormalBody(info: AbnormalInfo | undefined, rows: AbnormalRow[]) {
  return rows.flatMap((x) => { const s = info?.rows.find((r) => abKey(r) === x.key); return s && x.amount ? [{ kind: s.kind, account: s.account, job_id: s.job_id, amount: x.amount, reason: x.reason.trim() }] : []; });
}

export function AbnormalCard({ info, rows, setRows, off, onSettings }: { info: AbnormalInfo; rows: AbnormalRow[]; setRows: (r: AbnormalRow[]) => void; off: boolean; onSettings: () => void }) {
  const src = (key: string) => info.rows.find((r) => abKey(r) === key);
  const set = (i: number, p: Partial<AbnormalRow>) => setRows(rows.map((r, k) => (k === i ? { ...r, ...p } : r)));
  const free = info.rows.filter((r) => !rows.some((x) => x.key === abKey(r)));
  const suggested = rows.filter((r) => Number(src(r.key)?.suggest_amount ?? 0) > 0);
  return (
    <div className="card" style={{ marginTop: 10 }} data-testid="costing-abnormal">
      <div className="card-title row-inline">Nhân công, chi phí chung trên mức bình thường, ghi thẳng giá vốn
        {!off && <button className="btn btn-sm" onClick={onSettings} data-testid="ab-settings"><Settings2 size={13} /> Công suất bình thường</button>}</div>
      {!off && <div className="muted small">
        Nhân công: {info.labor_rate === null ? <>chưa khai mức giờ công vượt còn coi là bình thường. <button className="link-btn" onClick={() => drillTo('sys/settings', {})}>Khai ở Tuỳ chọn đơn vị</button>.</> : <>gợi ý phần giờ công vượt giờ chuẩn quá {h2(info.labor_rate)}%.</>}
        {' '}Chi phí chung cố định: {info.fixed_accounts.length === 0 ? 'chưa khai TK cố định.' : info.capacities.length === 0 ? `TK ${info.fixed_accounts.join(', ')}; chưa khai công suất bình thường.`
          : info.capacities.map((c) => `${c.plant_code ?? 'cả đơn vị'} ${h2(c.actual)} / ${h2(c.hours)} ${c.basis === 'labor' ? 'giờ công' : 'giờ máy'}`).join('; ') + '.'}
        {' '}Để trống số tiền thì tính hết vào giá thành.
      </div>}
      {rows.length > 0 && <table className="plain-table" data-testid="ab-table">
        <thead><tr><th>Khoản</th><th className="r">Chi phí tháng</th>{!off && <th className="r">Gợi ý</th>}<th className="r" style={{ width: 140 }}>Số tiền ghi 632</th><th>Lý do</th>{!off && <th style={{ width: 36 }} />}</tr></thead>
        <tbody>{rows.map((r, i) => {
          const s = src(r.key);
          return (
            <tr key={r.key}>
              <td>{s ? <>{s.kind === 'labor' ? 'Nhân công' : 'Chi phí chung cố định'} · TK {s.account}{s.job_code ? ` · ${s.job_code}` : ''}<div className="muted small">{s.basis}</div></> : 'Chi phí đã đổi sau lần tính'}</td>
              <td className="r">{s ? fmtMoney(s.amount) : ''}</td>
              {!off && <td className="r">{s && Number(s.suggest_amount) > 0 ? fmtMoney(s.suggest_amount) : ''}</td>}
              <td className="r">{off ? fmtMoney(r.amount ?? 0) : <MoneyInput value={r.amount} onChange={(v) => set(i, { amount: v })} />}</td>
              <td>{off ? r.reason : <input className="inp" value={r.reason} maxLength={500} placeholder={r.amount ? 'Bắt buộc' : ''} onChange={(e) => set(i, { reason: e.target.value })} />}</td>
              {!off && <td><button className="icon-btn" title="Bỏ dòng" aria-label="Bỏ dòng" onClick={() => setRows(rows.filter((_, k) => k !== i))}><Trash2 size={13} /></button></td>}
            </tr>
          );
        })}</tbody>
      </table>}
      {!off && <div className="row-inline">
        {suggested.length > 0 && <button className="btn btn-sm" data-testid="ab-suggest" onClick={() => setRows(rows.map((r) => { const s = src(r.key); return s && Number(s.suggest_amount) > 0 ? { ...r, amount: Number(s.suggest_amount), reason: r.reason || s.basis } : r; }))}>Lấy theo gợi ý</button>}
        {free.length > 0 && <select className="inp tb-select" value="" aria-label="Thêm khoản" onChange={(e) => e.target.value && setRows([...rows, { key: e.target.value, amount: null, reason: '' }])} data-testid="ab-add">
          <option value="">Thêm khoản khác…</option>{free.map((r) => <option key={abKey(r)} value={abKey(r)}>{r.kind === 'labor' ? 'Nhân công' : 'Chung cố định'} · {r.account}{r.job_code ? ` · ${r.job_code}` : ''} · {fmtMoney(r.amount)}</option>)}</select>}
      </div>}
    </div>
  );
}

type CapRow = { plant_id: number | null; basis: 'machine' | 'labor'; hours: number | null; note: string };

/** Khai TK chi phí chung cố định và công suất bình thường một tháng. */
export function CapacityDialog({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const accounts = useCatalog('accounts');
  const { enabled, plants } = usePlants();
  const [fixed, setFixed] = useState<string[]>([]);
  const [caps, setCaps] = useState<CapRow[]>([]);
  const [err, setErr] = useState('');
  const canEdit = can('sys.admin');
  useEffect(() => {
    get<{ fixed_accounts: string[]; capacities: { plant_id: number | null; basis: 'machine' | 'labor'; hours: number; note: string | null }[] }>('/costing/capacity')
      .then((r) => { setFixed(r.fixed_accounts); setCaps(r.capacities.map((c) => ({ ...c, hours: Number(c.hours), note: c.note ?? '' }))); }, (e) => setErr(errorText(e)));
  }, []);
  const opts = useMemo(() => accounts.filter((a) => a.code.startsWith('627') && a.is_active), [accounts]);
  const set = (k: number, p: Partial<CapRow>) => setCaps((cs) => cs.map((c, i) => (i === k ? { ...c, ...p } : c)));
  async function save() {
    try { await put('/costing/capacity', { fixed_accounts: fixed, capacities: caps.map((c) => ({ ...c, hours: c.hours ?? 0, note: c.note || null })) }); toast('Đã lưu công suất bình thường.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Chi phí chung cố định, công suất bình thường" onClose={onClose} width="min(780px, 96vw)"
      footer={<>{err ? <div className="form-error grow" data-testid="cap-err">{err}</div> : <span className="muted small grow">Chỉ áp cho các tháng tính giá thành từ nay. Không khai công suất thì giá thành tính như trước.</span>}
        <button className="btn" onClick={onClose}>{canEdit ? 'Huỷ' : 'Đóng'}</button>{canEdit && <button className="btn btn-primary" onClick={() => void save()} data-testid="cap-save">Lưu</button>}</>}>
      <div className="fld"><span>TK 627 là chi phí cố định (khấu hao, thuê xưởng…). Chọn TK cha thì gồm mọi TK con.</span>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }} data-testid="cap-accounts">{opts.map((a) => <label key={a.code} className="fld-check"><input type="checkbox" disabled={!canEdit} checked={fixed.includes(a.code)}
          onChange={(e) => setFixed(e.target.checked ? [...fixed, a.code] : fixed.filter((x) => x !== a.code))} /> {a.code} {a.name}</label>)}</div></div>
      <table className="lines-table tl-table" style={{ marginTop: 10 }} data-testid="cap-rows">
        <thead><tr><th style={{ width: 170 }}>Áp cho</th><th style={{ width: 140 }}>Tính theo</th><th style={{ width: 140 }}>Giờ một tháng</th><th>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>{caps.map((c, k) => <tr key={k}>
          <td>{enabled ? <select className="inp" value={c.plant_id ?? ''} disabled={!canEdit} onChange={(e) => set(k, { plant_id: e.target.value ? Number(e.target.value) : null })}><option value="">Cả đơn vị</option>{plants.map((p) => <option key={p.id} value={p.id}>{p.code}</option>)}</select> : 'Cả đơn vị'}</td>
          <td><select className="inp" value={c.basis} disabled={!canEdit} onChange={(e) => set(k, { basis: e.target.value as CapRow['basis'] })}><option value="machine">Giờ máy</option><option value="labor">Giờ công</option></select></td>
          <td><MoneyInput value={c.hours} decimals={2} disabled={!canEdit} onChange={(v) => set(k, { hours: v })} /></td>
          <td><input className="inp" value={c.note} maxLength={500} disabled={!canEdit} placeholder="Ví dụ 2 ca × 26 ngày × 8 giờ × 3 máy" onChange={(e) => set(k, { note: e.target.value })} /></td>
          <td>{canEdit && <button className="icon-btn" title="Bỏ dòng" aria-label="Bỏ dòng" onClick={() => setCaps(caps.filter((_, i) => i !== k))}><Trash2 size={13} /></button>}</td></tr>)}
          {caps.length === 0 && <tr><td colSpan={5} className="muted small">Chưa khai công suất bình thường.</td></tr>}</tbody>
      </table>
      {canEdit && <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => setCaps([...caps, { plant_id: null, basis: 'machine', hours: null, note: '' }])} data-testid="cap-add"><Plus size={13} /> Thêm công suất</button>}
      <div className="muted small" style={{ marginTop: 8 }}>Công suất bình thường là mức đạt được trung bình trong điều kiện bình thường, không phải mức tối đa. Giờ thực tế lấy từ báo cáo công đoạn trong tháng.</div>
    </Dialog>
  );
}
