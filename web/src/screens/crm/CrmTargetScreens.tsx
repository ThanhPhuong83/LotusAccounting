import { useEffect, useMemo, useState } from 'react';
import { Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

/** Chỉ tiêu và dự báo doanh số (231). */
type Target = {
  id: number; year: number; period_kind: string; period_no: number; scope: string; subject_id: number | null; subject_name: string | null; metric: string;
  amount: number; note: string | null; period_from: string; period_to: string; actual: number; percent: number; elapsed: number; expected_to_date: number;
  run_rate: number; pipeline_weighted: number | null; with_pipeline: number | null; gap: number;
};
type Subjects = Record<'salespeople' | 'owners' | 'teams', { id: number; code: string; name: string }[]>;
type Forecast = {
  months: { month: string; open_count: number; open_value: number; weighted: number; won_value: number }[];
  overdue: { count: number; value: number; weighted: number }; undated: { count: number; value: number };
  by_owner: { owner_name: string; owner_id: number | null; open_count: number; open_value: number; weighted: number; overdue_count: number }[];
};

const METRIC: Record<string, string> = { revenue: 'Doanh thu thuần', won_value: 'Giá trị cơ hội thắng' };
const SCOPE: Record<string, string> = { company: 'Cả đơn vị', salesperson: 'Nhân viên bán hàng', owner: 'Người phụ trách', team: 'Nhóm bán hàng' };
const SCOPES_OF: Record<string, string[]> = { revenue: ['company', 'salesperson'], won_value: ['company', 'owner', 'team'] };
const SUBJ_KEY: Record<string, keyof Subjects> = { salesperson: 'salespeople', owner: 'owners', team: 'teams' };
const period = (k: string, n: number, y: number) => (k === 'month' ? `Tháng ${n}/${y}` : k === 'quarter' ? `Quý ${n}/${y}` : `Năm ${y}`);
const canManage = () => can('crm.edit') && can('crm.all');

function Bar({ pct, mark }: { pct: number; mark?: number }) {
  return (
    <span className="funnel-bar" style={{ position: 'relative', display: 'block' }}>
      <span style={{ width: `${Math.min(pct, 100)}%`, background: pct >= 100 ? 'var(--ok)' : 'var(--primary)' }} />
      {mark !== undefined && <i style={{ position: 'absolute', top: -2, bottom: -2, left: `${Math.min(mark, 100)}%`, borderLeft: '2px solid var(--text)' }} title={`Tiến độ thời gian ${mark}%`} />}
    </span>
  );
}

export function TargetsScreen() {
  const thisYear = new Date().getFullYear();
  const [year, setYear] = useState(thisYear);
  const [kind, setKind] = useState('');
  const [rows, setRows] = useState<Target[]>([]);
  const [fc, setFc] = useState<Forecast | null>(null);
  const [months, setMonths] = useState(6);
  const [open, setOpen] = useState<Target | 'new' | null>(null);
  const [loading, setLoading] = useState(false);
  const load = async () => {
    setLoading(true);
    try {
      setRows(await get<Target[]>(`/crm/targets?year=${year}${kind ? `&kind=${kind}` : ''}`));
      setFc(await get<Forecast>(`/crm/forecast?months=${months}`));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, [year, kind, months]);   // eslint-disable-line react-hooks/exhaustive-deps
  const columns = useMemo<Column<Target>[]>(() => [
    { key: 'period', title: 'Kỳ', width: 112, value: (r) => period(r.period_kind, r.period_no, r.year) },
    { key: 'metric', title: 'Thước đo', width: 150, value: (r) => METRIC[r.metric] },
    { key: 'subject_name', title: 'Đối tượng', width: 240, value: (r) => (r.scope === 'company' ? 'Cả đơn vị' : `${SCOPE[r.scope]}: ${r.subject_name ?? ''}`) },
    { key: 'amount', title: 'Chỉ tiêu', type: 'money', width: 130 },
    { key: 'actual', title: 'Thực hiện', type: 'money', width: 130 },
    { key: 'percent', title: '% đạt', width: 190, value: (r) => r.percent,
      render: (r) => <span style={{ display: 'grid', gridTemplateColumns: '1fr 52px', gap: 6, alignItems: 'center' }}><Bar pct={r.percent} mark={r.elapsed} /><span className={r.percent < r.elapsed ? 'text-err' : 'text-ok'} style={{ textAlign: 'right' }}>{fmtMoney(r.percent, 1)}%</span></span> },
    { key: 'expected_to_date', title: 'Kế hoạch đến nay', type: 'money', width: 130 },
    { key: 'run_rate', title: 'Dự báo theo tốc độ', type: 'money', width: 140 },
    { key: 'with_pipeline', title: 'Thực hiện + pipeline', width: 150, align: 'right', value: (r) => r.with_pipeline ?? 0,
      render: (r) => (r.with_pipeline === null ? <span className="muted" title="Cơ hội không gắn nhân viên bán hàng">—</span> : fmtMoney(r.with_pipeline)) },
    { key: 'gap', title: 'Còn thiếu', type: 'money', width: 120 },
    { key: 'note', title: 'Ghi chú', width: 160 },
  ], []);
  const maxM = Math.max(1, ...(fc?.months ?? []).map((m) => Math.max(m.open_value, m.won_value)));
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))} data-testid="tg-year">
          {[thisYear - 2, thisYear - 1, thisYear, thisYear + 1].map((y) => <option key={y} value={y}>{y}</option>)}
        </select></label>
        <label className="tb-field">Kỳ <select className="inp tb-select" value={kind} onChange={(e) => setKind(e.target.value)}>
          <option value="">Tất cả</option><option value="month">Tháng</option><option value="quarter">Quý</option><option value="year">Năm</option>
        </select></label>
        <button className="btn btn-primary" disabled={!canManage()} onClick={() => setOpen('new')} data-testid="tg-add"><Plus size={15} /> Giao chỉ tiêu</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="muted small">Vạch đứng trên thanh = tiến độ thời gian của kỳ (chia đều theo ngày). Pipeline = cơ hội đang mở có ngày chốt dự kiến trong kỳ × xác suất.</span>
      </div>
      <div style={{ height: 300, minHeight: 200 }} data-testid="tg-grid">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => canManage() && setOpen(r)}
          rowClass={(r) => (r.elapsed > 0 && r.percent < r.elapsed ? 'row-overdue' : undefined)}
          storageKey="crm-targets" exportName={`Chi tieu doanh so ${year}`} emptyText="Chưa giao chỉ tiêu" />
      </div>
      <div className="split-fill" style={{ overflow: 'auto', padding: '6px 12px' }} data-testid="tg-forecast">
        <div style={{ display: 'flex', gap: 10, alignItems: 'center', margin: '4px 0 8px' }}>
          <b>Dự báo từ cơ hội đang mở</b>
          <select className="inp tb-select" value={months} onChange={(e) => setMonths(Number(e.target.value))} aria-label="Số tháng">
            {[3, 6, 12].map((m) => <option key={m} value={m}>{m} tháng tới</option>)}
          </select>
          {fc && <span className="small muted">Quá hạn chốt: <b className={fc.overdue.count ? 'text-err' : ''}>{fc.overdue.count}</b> cơ hội ({fmtMoney(fc.overdue.value)}) · Chưa có ngày chốt: {fc.undated.count} ({fmtMoney(fc.undated.value)})</span>}
        </div>
        {fc && (
          <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1.4fr) minmax(0, 1fr)', gap: 16, alignItems: 'start' }}>
            <table className="mini-table" data-testid="tg-months">
              <thead><tr><th>Tháng</th><th>Số cơ hội</th><th style={{ width: '38%' }}>Giá trị mở / có trọng số</th><th>Có trọng số</th><th>Đã thắng</th></tr></thead>
              <tbody>
                {fc.months.map((m) => (
                  <tr key={m.month}>
                    <td>{m.month.slice(5)}/{m.month.slice(0, 4)}</td><td style={{ textAlign: 'right' }}>{m.open_count}</td>
                    <td><span className="funnel-bar" style={{ display: 'block', position: 'relative' }} title={`Giá trị mở ${fmtMoney(m.open_value)}`}>
                      <span style={{ width: `${(m.open_value / maxM) * 100}%`, background: 'var(--border)' }} />
                      <span style={{ position: 'absolute', top: 0, left: 0, width: `${(m.weighted / maxM) * 100}%`, background: 'var(--primary)' }} /></span></td>
                    <td style={{ textAlign: 'right' }}>{fmtMoney(m.weighted)}</td><td style={{ textAlign: 'right' }}>{fmtMoney(m.won_value)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            <table className="mini-table" data-testid="tg-owners">
              <thead><tr><th>Người phụ trách</th><th>Cơ hội</th><th>Giá trị mở</th><th>Có trọng số</th><th>Quá hạn</th></tr></thead>
              <tbody>
                {fc.by_owner.map((o) => (
                  <tr key={o.owner_id ?? 0}><td>{o.owner_name}</td><td style={{ textAlign: 'right' }}>{o.open_count}</td><td style={{ textAlign: 'right' }}>{fmtMoney(o.open_value)}</td>
                    <td style={{ textAlign: 'right' }}>{fmtMoney(o.weighted)}</td><td className={o.overdue_count ? 'text-err' : ''} style={{ textAlign: 'right' }}>{o.overdue_count || ''}</td></tr>
                ))}
                {fc.by_owner.length === 0 && <tr><td colSpan={5} className="muted">Không có cơ hội đang mở.</td></tr>}
              </tbody>
            </table>
          </div>
        )}
      </div>
      {open !== null && <TargetDialog t={open === 'new' ? null : open} year={year} onClose={() => setOpen(null)} onSaved={() => { setOpen(null); load(); }} />}
    </div>
  );
}

function TargetDialog({ t, year, onClose, onSaved }: { t: Target | null; year: number; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({
    year: t?.year ?? year, period_kind: t?.period_kind ?? 'month', period_no: t?.period_no ?? new Date().getMonth() + 1, metric: t?.metric ?? 'revenue',
    scope: t?.scope ?? 'company', subject_id: t?.subject_id ?? null as number | null, amount: t?.amount ?? null as number | null, note: t?.note ?? '',
  });
  const [subj, setSubj] = useState<Subjects | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => { get<Subjects>('/crm/targets/subjects').then(setSubj, (e) => setErr(errorText(e))); }, []);
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p });
  const opts = useMemo<ComboOption[]>(() => (f.scope === 'company' || !subj ? [] : subj[SUBJ_KEY[f.scope]].map((s) => ({ value: String(s.id), code: s.code, label: s.name }))), [subj, f.scope]);
  const maxNo = f.period_kind === 'month' ? 12 : f.period_kind === 'quarter' ? 4 : 1;
  async function save() {
    setErr('');
    try {
      const body = { ...f, amount: f.amount ?? 0, note: f.note.trim() || null, subject_id: f.scope === 'company' ? null : f.subject_id };
      if (t) await put(`/crm/targets/${t.id}`, body); else await post('/crm/targets', body);
      toast('Đã lưu chỉ tiêu.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function remove() {
    if (!t || !(await confirmDialog('Xoá chỉ tiêu này?', { danger: true, okText: 'Xoá' }))) return;
    try { await del(`/crm/targets/${t.id}`); toast('Đã xoá chỉ tiêu.'); onSaved(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={t ? 'Sửa chỉ tiêu' : 'Giao chỉ tiêu doanh số'} onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow" data-testid="tg-error">{err}</div> : <span className="grow" />}
        {t && <button className="btn btn-danger" onClick={remove}><Trash2 size={14} /> Xoá</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" onClick={save} data-testid="tg-save"><Save size={14} /> Lưu</button></>}>
      <div className="form-grid">
        <label className="fld">Năm<input className="inp" type="number" value={f.year} onChange={(e) => set({ year: Number(e.target.value) })} /></label>
        <label className="fld">Kỳ
          <select className="inp" value={f.period_kind} onChange={(e) => set({ period_kind: e.target.value, period_no: 1 })} data-testid="tg-kind">
            <option value="month">Tháng</option><option value="quarter">Quý</option><option value="year">Năm</option>
          </select></label>
        <label className="fld">Số kỳ
          <select className="inp" value={f.period_no} disabled={maxNo === 1} onChange={(e) => set({ period_no: Number(e.target.value) })} data-testid="tg-no">
            {Array.from({ length: maxNo }, (_, i) => i + 1).map((n) => <option key={n} value={n}>{n}</option>)}
          </select></label>
        <label className="fld span2">Thước đo
          <select className="inp" value={f.metric} onChange={(e) => set({ metric: e.target.value, scope: SCOPES_OF[e.target.value].includes(f.scope) ? f.scope : 'company', subject_id: null })} data-testid="tg-metric">
            {Object.entries(METRIC).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select></label>
        <label className="fld">Giao cho
          <select className="inp" value={f.scope} onChange={(e) => set({ scope: e.target.value, subject_id: null })} data-testid="tg-scope">
            {SCOPES_OF[f.metric].map((s) => <option key={s} value={s}>{SCOPE[s]}</option>)}
          </select></label>
        {f.scope !== 'company' && (
          <label className="fld span2" data-testid="tg-subject">{SCOPE[f.scope]}
            <Combo value={f.subject_id ? String(f.subject_id) : null} options={opts} onChange={(v) => set({ subject_id: v ? Number(v) : null })} placeholder="Chọn…" /></label>
        )}
        <label className="fld" data-testid="tg-amount">Chỉ tiêu (đồng)<MoneyInput value={f.amount} onChange={(v) => set({ amount: v })} /></label>
        <label className="fld span3">Ghi chú<input className="inp" value={f.note} onChange={(e) => set({ note: e.target.value })} /></label>
      </div>
      <div className="muted small" style={{ marginTop: 8 }}>
        {f.metric === 'revenue'
          ? 'Doanh thu thuần = hoá đơn bán hàng trừ hàng bán bị trả lại / giảm giá đã ghi sổ trong kỳ (theo ngày ghi sổ, chưa gồm thuế GTGT); nhân viên bán hàng theo trường "Nhân viên bán hàng" trên chứng từ.'
          : 'Giá trị cơ hội thắng = tổng giá trị dự kiến của cơ hội chuyển sang "Thắng" trong kỳ; nhóm gồm trưởng nhóm và thành viên.'}
      </div>
    </Dialog>
  );
}
