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
  capacities: { plant_id: number | null; plant_code: string | null; job_id: number | null; job_code: string | null; basis: 'machine' | 'labor'; hours: number; note: string | null; actual: number }[] };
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
          : info.capacities.map((c) => `${c.job_code ? `phân xưởng ${c.job_code}` : c.plant_code ?? 'cả đơn vị'} ${h2(c.actual)} / ${h2(c.hours)} ${c.basis === 'labor' ? 'giờ công' : 'giờ máy'}`).join('; ') + '.'}
        {' '}Để trống số tiền thì tính hết vào giá thành.
      </div>}
      {rows.length > 0 && <table className="plain-table" data-testid="ab-table">
        <thead><tr><th>Khoản</th><th className="r">Chi phí tháng</th>{!off && <th className="r">Gợi ý</th>}<th className="r" style={{ width: 140 }}>Số tiền ghi 632</th><th>Lý do</th>{!off && <th style={{ width: 36 }} />}</tr></thead>
        <tbody>{rows.map((r, i) => {
          const s = src(r.key);
          return (
            <tr key={r.key}>
              <td>{s ? <>{s.kind === 'labor' ? 'Nhân công' : s.account.startsWith('623') ? 'Máy thi công cố định' : 'Chi phí chung cố định'} · TK {s.account}{s.job_code ? ` · ${s.job_code}` : ''}<div className="muted small">{s.basis}</div></> : 'Chi phí đã đổi sau lần tính'}</td>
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

type CapMonth = { year: number; month: number; hours: number };
type CapRow = { plant_id: number | null; job_id: number | null; center_ids: number[]; derived?: number[]; basis: 'machine' | 'labor'; hours: number | null; note: string; months: CapMonth[]; scope: 'all' | 'plant' | 'shop' };
type CenterOpt = { id: number; code: string; name: string; is_active: boolean; cost_job_id?: number | null };

/** Khai TK chi phí cố định (627, 623) và công suất bình thường: cả đơn vị, nhà máy hoặc phân xưởng (vụ việc + trung tâm), số chung và số riêng từng tháng (286). */
export function CapacityDialog({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const accounts = useCatalog('accounts');
  const jobs = useCatalog('jobs');
  const { enabled, plants } = usePlants();
  const [centers, setCenters] = useState<CenterOpt[]>([]);
  const [fixed, setFixed] = useState<string[]>([]);
  const [caps, setCaps] = useState<CapRow[]>([]);
  const [monthsOf, setMonthsOf] = useState<number | null>(null);
  const [err, setErr] = useState('');
  const canEdit = can('sys.admin');
  useEffect(() => {
    get<{ fixed_accounts: string[]; capacities: { plant_id: number | null; job_id: number | null; center_ids: number[]; derived_center_ids: number[]; basis: 'machine' | 'labor'; hours: number; note: string | null; months: CapMonth[] }[] }>('/costing/capacity')
      .then((r) => { setFixed(r.fixed_accounts); setCaps(r.capacities.map(({ derived_center_ids, ...c }) => ({ ...c, derived: derived_center_ids, hours: Number(c.hours), note: c.note ?? '', months: c.months.map((m) => ({ ...m, hours: Number(m.hours) })),
        scope: c.job_id ? 'shop' : c.plant_id ? 'plant' : 'all' }))); }, (e) => setErr(errorText(e)));
    get<CenterOpt[]>('/work-centers').then(setCenters, () => undefined);
  }, []);
  const opts = useMemo(() => accounts.filter((a) => (a.code.startsWith('627') || a.code.startsWith('623')) && a.is_active), [accounts]);
  const set = (k: number, p: Partial<CapRow>) => setCaps((cs) => cs.map((c, i) => (i === k ? { ...c, ...p } : c)));
  async function save() {
    try {
      await put('/costing/capacity', { fixed_accounts: fixed, capacities: caps.map((c) => ({ plant_id: c.scope === 'plant' ? c.plant_id : null, job_id: c.scope === 'shop' ? c.job_id : null,
        center_ids: c.scope === 'shop' ? c.center_ids : [], basis: c.basis, hours: c.hours ?? 0, note: c.note || null, months: c.months })) });
      toast('Đã lưu công suất bình thường.'); onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Chi phí chung cố định, công suất bình thường" onClose={onClose} width="min(1080px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="cap-err">{err}</div> : <span className="muted small grow">Chỉ áp cho các tháng tính giá thành từ nay. Không khai công suất thì giá thành tính như trước.</span>}
        <button className="btn" onClick={onClose}>{canEdit ? 'Huỷ' : 'Đóng'}</button>{canEdit && <button className="btn btn-primary" onClick={() => void save()} data-testid="cap-save">Lưu</button>}</>}>
      <div className="fld"><span>TK 627 là chi phí sản xuất chung cố định (khấu hao, thuê xưởng…); TK 623 là chi phí máy thi công cố định. Chọn TK cha thì gồm mọi TK con.</span>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }} data-testid="cap-accounts">{opts.map((a) => <label key={a.code} className="fld-check"><input type="checkbox" disabled={!canEdit} checked={fixed.includes(a.code)}
          onChange={(e) => setFixed(e.target.checked ? [...fixed, a.code] : fixed.filter((x) => x !== a.code))} /> {a.code} {a.name}</label>)}</div></div>
      <table className="lines-table tl-table" style={{ marginTop: 10 }} data-testid="cap-rows">
        <thead><tr><th style={{ width: 130 }}>Áp cho</th><th style={{ width: 300 }}>Nhà máy / phân xưởng</th><th style={{ width: 110 }}>Tính theo</th><th style={{ width: 120 }}>Giờ một tháng</th><th style={{ width: 110 }}>Từng tháng</th><th>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>{caps.map((c, k) => <tr key={k} data-testid={`cap-row-${k}`}>
          <td><select className="inp" value={c.scope} disabled={!canEdit} data-testid={`cap-scope-${k}`} onChange={(e) => set(k, { scope: e.target.value as CapRow['scope'] })}>
            <option value="all">Cả đơn vị</option>{enabled && <option value="plant">Nhà máy</option>}<option value="shop">Phân xưởng</option></select></td>
          <td>{c.scope === 'plant' ? <select className="inp" value={c.plant_id ?? ''} disabled={!canEdit} onChange={(e) => set(k, { plant_id: e.target.value ? Number(e.target.value) : null })}><option value="">— chọn —</option>{plants.map((p) => <option key={p.id} value={p.id}>{p.code}</option>)}</select>
            : c.scope === 'shop' ? <div>
              <select className="inp" value={c.job_id ?? ''} disabled={!canEdit} data-testid={`cap-job-${k}`} onChange={(e) => set(k, { job_id: e.target.value ? Number(e.target.value) : null })} title="Vụ việc tập hợp chi phí chung của phân xưởng (TK 627 ghi vụ việc này)">
                <option value="">Vụ việc chi phí chung của phân xưởng…</option>{jobs.filter((j) => j.is_active || j.id === c.job_id).map((j) => <option key={j.id} value={j.id}>{j.code} — {j.name}</option>)}</select>
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: 4, marginTop: 4 }} data-testid={`cap-centers-${k}`}>
                {c.center_ids.length === 0 && c.job_id && <span className="muted small" data-testid={`cap-derived-${k}`}>Theo trung tâm gắn vụ việc: {centers.filter((x) => x.cost_job_id === c.job_id).map((x) => x.code).join(', ') || 'chưa có'}</span>}
                {c.center_ids.map((w) => <span key={w} className="chip-sm">{centers.find((x) => x.id === w)?.code ?? w}{canEdit && <button className="icon-btn" title="Bỏ trung tâm" onClick={() => set(k, { center_ids: c.center_ids.filter((x) => x !== w) })}>×</button>}</span>)}
                {canEdit && <select className="inp" style={{ width: 150 }} value="" aria-label="Thêm trung tâm" data-testid={`cap-center-add-${k}`} onChange={(e) => e.target.value && set(k, { center_ids: [...c.center_ids, Number(e.target.value)] })}>
                  <option value="">+ trung tâm</option>{centers.filter((x) => x.is_active && !c.center_ids.includes(x.id)).map((x) => <option key={x.id} value={x.id}>{x.code} {x.name}</option>)}</select>}
              </div></div>
            : <span className="muted small">Mọi trung tâm{enabled ? ', mọi nhà máy' : ''}</span>}</td>
          <td><select className="inp" value={c.basis} disabled={!canEdit} onChange={(e) => set(k, { basis: e.target.value as CapRow['basis'] })}><option value="machine">Giờ máy</option><option value="labor">Giờ công</option></select></td>
          <td><MoneyInput value={c.hours} decimals={2} disabled={!canEdit} onChange={(v) => set(k, { hours: v })} /></td>
          <td><button type="button" className="btn btn-sm" data-testid={`cap-months-${k}`} onClick={() => setMonthsOf(k)}>{c.months.length ? `${c.months.length} tháng riêng` : 'Khai từng tháng'}</button></td>
          <td><input className="inp" value={c.note} maxLength={500} disabled={!canEdit} placeholder="Ví dụ 2 ca × 26 ngày × 8 giờ × 3 máy" onChange={(e) => set(k, { note: e.target.value })} /></td>
          <td>{canEdit && <button className="icon-btn" title="Bỏ dòng" aria-label="Bỏ dòng" onClick={() => setCaps(caps.filter((_, i) => i !== k))}><Trash2 size={13} /></button>}</td></tr>)}
          {caps.length === 0 && <tr><td colSpan={7} className="muted small">Chưa khai công suất bình thường.</td></tr>}</tbody>
      </table>
      {canEdit && <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => setCaps([...caps, { plant_id: null, job_id: null, center_ids: [], basis: 'machine', hours: null, note: '', months: [], scope: 'all' }])} data-testid="cap-add"><Plus size={13} /> Thêm công suất</button>}
      <div className="muted small" style={{ marginTop: 8 }}>
        Công suất bình thường là mức đạt được trung bình trong điều kiện bình thường, không phải mức tối đa. Giờ thực tế lấy từ báo cáo công đoạn trong tháng: phân xưởng tính giờ tại các trung tâm đã chọn.
        Chi phí cố định ghi vụ việc của phân xưởng thì so với công suất phân xưởng; ghi vụ việc chung của nhà máy thì so với nhà máy; còn lại so với cả đơn vị. TK 623 chỉ so với phân xưởng.
      </div>
      {monthsOf != null && caps[monthsOf] && <MonthsDialog row={caps[monthsOf]} canEdit={canEdit} centers={centers} onClose={() => setMonthsOf(null)} onSave={(months) => { set(monthsOf, { months }); setMonthsOf(null); }} />}
    </Dialog>
  );
}

/** Công suất riêng từng tháng của một năm; gợi ý theo lịch năng lực các trung tâm (ngày làm việc, ngày lễ, ngày ngoại lệ). Ô trống = dùng số chung. */
function MonthsDialog({ row, canEdit, centers, onClose, onSave }: { row: CapRow; canEdit: boolean; centers: CenterOpt[]; onClose: () => void; onSave: (m: CapMonth[]) => void }) {
  const [year, setYear] = useState(() => new Date().getFullYear());
  const [all, setAll] = useState<CapMonth[]>(row.months);
  const [cal, setCal] = useState<{ centers: string[]; months: { month: number; hours: number; work_days: number }[] } | null>(null);
  const [err, setErr] = useState('');
  const val = (m: number) => all.find((x) => x.year === year && x.month === m)?.hours ?? null;
  const setVal = (m: number, v: number | null) => setAll([...all.filter((x) => !(x.year === year && x.month === m)), ...(v ? [{ year, month: m, hours: v }] : [])]);
  async function suggest() {
    try {
      const r = await get<NonNullable<typeof cal>>('/costing/capacity/calendar', { year, plantId: row.scope === 'plant' ? row.plant_id ?? undefined : undefined, centerIds: row.scope === 'shop' ? (row.center_ids.length ? row.center_ids : centers.filter((x) => x.cost_job_id === row.job_id).map((x) => x.id)).join(',') : undefined });
      setCal(r); setErr('');
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Công suất từng tháng — năm ${year}`} onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Ô trống: dùng số chung {row.hours ? fmtMoney(row.hours, 2) : ''} giờ.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>{canEdit && <button className="btn btn-primary" onClick={() => onSave(all.sort((a, b) => a.year - b.year || a.month - b.month))} data-testid="capm-ok">Đồng ý</button>}</>}>
      <div className="toolbar" style={{ padding: 0, marginBottom: 8 }}>
        <button className="btn btn-sm" onClick={() => { setYear(year - 1); setCal(null); }}>‹</button><b>{year}</b><button className="btn btn-sm" onClick={() => { setYear(year + 1); setCal(null); }}>›</button>
        <button className="btn btn-sm" onClick={() => void suggest()} data-testid="capm-suggest" disabled={row.scope === 'shop' && row.center_ids.length === 0 && !centers.some((x) => x.cost_job_id === row.job_id)}>Gợi ý theo lịch trung tâm</button>
        {cal && canEdit && <button className="btn btn-sm" data-testid="capm-apply" onClick={() => setAll([...all.filter((x) => x.year !== year), ...cal.months.filter((m) => m.hours > 0).map((m) => ({ year, month: m.month, hours: m.hours }))])}>Lấy cả năm theo gợi ý</button>}
      </div>
      {cal && <div className="small muted" style={{ marginBottom: 6 }}>Theo lịch năng lực của {cal.centers.length ? cal.centers.join(', ') : 'không trung tâm nào'}: số máy × giờ ca × số ca × hiệu suất trên ngày làm việc, ngày ngoại lệ thay giờ; chưa trừ dừng máy, bảo trì. Công suất bình thường nên trừ thời gian bảo trì theo kế hoạch.{row.basis === 'labor' ? ' Dòng này tính theo giờ công: lịch trung tâm là giờ máy / người, sửa lại nếu khác.' : ''}</div>}
      <table className="plain-table" data-testid="capm-table">
        <thead><tr><th>Tháng</th>{cal && <th className="r">Ngày làm việc</th>}{cal && <th className="r">Gợi ý</th>}<th className="r" style={{ width: 160 }}>Công suất bình thường</th></tr></thead>
        <tbody>{Array.from({ length: 12 }, (_, i) => i + 1).map((m) => {
          const g = cal?.months.find((x) => x.month === m);
          return <tr key={m}><td>Tháng {m}</td>{cal && <td className="r">{g?.work_days ?? ''}</td>}{cal && <td className="r">{g ? fmtMoney(g.hours, 2) : ''}</td>}
            <td><MoneyInput value={val(m)} decimals={2} disabled={!canEdit} onChange={(v) => setVal(m, v)} /></td></tr>;
        })}</tbody>
      </table>
      {centers.length === 0 && <div className="small muted">Chưa khai trung tâm công việc.</div>}
    </Dialog>
  );
}
