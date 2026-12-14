import { useEffect, useMemo, useState } from 'react';
import { Eye, Play, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { KINDS } from './CrmScreens';

/** Quy tắc chăm sóc tự động (230). */
type Rule = {
  id: number; name: string; trigger: string; days: number; partner_group_id: number | null; partner_group_name: string | null; activity_kind: string; subject: string;
  assign_mode: 'fixed' | 'owner'; user_id: number; user_name: string | null; due_days: number; due_hour: number; start_date: string; is_active: boolean;
  created_total: number; last_created_at: string | null;
};
type Trigger = { code: string; label: string; days_label: string; min: number; max: number };
type Data = { rules: Rule[]; triggers: Trigger[]; placeholders: string[] };
type Preview = { partner_id: number; partner_code: string; partner_name: string; contact_name: string | null; doc: string | null; event_date: string; subject: string; assignee_id: number };
type Log = { id: number; rule_name: string; partner_code: string | null; partner_name: string | null; subject: string | null; due_at: string | null; done: boolean | null;
  user_name: string | null; created_at: string };

const ASSIGN: Record<string, string> = { fixed: 'Người nhận cố định', owner: 'Người phụ trách khách (nếu có)' };
const canManage = () => can('crm.edit') && can('crm.all');

function useOwners() {
  const [o, setO] = useState<{ id: number; username: string; full_name: string }[]>([]);
  useEffect(() => { get<typeof o>('/crm/owners').then(setO, () => setO([])); }, []);
  return o;
}

export function CareRulesScreen() {
  const [d, setD] = useState<Data | null>(null);
  const [log, setLog] = useState<Log[]>([]);
  const [open, setOpen] = useState<Rule | 'new' | null>(null);
  const [loading, setLoading] = useState(false);
  const load = async () => {
    setLoading(true);
    try {
      setD(await get<Data>('/crm/care-rules'));
      setLog(await get<Log[]>('/crm/care-rules/log'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, []);
  const tLabel = (c: string) => d?.triggers.find((t) => t.code === c)?.label ?? c;
  const runAll = async () => {
    try {
      const r = await post<{ created: number; notes: string[] }>('/crm/care-rules/run', {});
      toast(`Đã tạo ${r.created} việc chăm sóc.` + (r.notes.length ? ' ' + r.notes.join(' ') : ''));
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  };
  const columns = useMemo<Column<Rule>[]>(() => [
    { key: 'name', title: 'Quy tắc', width: 240, render: (r) => <span className="link">{r.name}</span> },
    { key: 'trigger', title: 'Khi', width: 230, value: (r) => `${tLabel(r.trigger)} — ${r.days} ngày` },
    { key: 'partner_group_name', title: 'Nhóm khách', width: 140, value: (r) => r.partner_group_name ?? 'Tất cả' },
    { key: 'activity_kind', title: 'Việc', width: 100, value: (r) => KINDS[r.activity_kind] ?? r.activity_kind },
    { key: 'subject', title: 'Nội dung việc', width: 260 },
    { key: 'user_name', title: 'Giao cho', width: 200, value: (r) => (r.assign_mode === 'owner' ? `Người phụ trách, không có: ${r.user_name}` : r.user_name ?? '') },
    { key: 'start_date', title: 'Áp dụng từ', width: 100, value: (r) => fmtDate(r.start_date) },
    { key: 'is_active', title: 'Đang dùng', width: 84, align: 'center', value: (r) => (r.is_active ? '✓' : '') },
    { key: 'created_total', title: 'Đã tạo', type: 'number', width: 76 },
    { key: 'last_created_at', title: 'Lần tạo gần nhất', width: 130, value: (r) => fmtDateTime(r.last_created_at) },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [d]);
  const logCols = useMemo<Column<Log>[]>(() => [
    { key: 'created_at', title: 'Lúc tạo', width: 130, value: (r) => fmtDateTime(r.created_at) },
    { key: 'rule_name', title: 'Quy tắc', width: 200 },
    { key: 'partner_name', title: 'Khách', width: 200, value: (r) => (r.partner_code ? `${r.partner_code} — ${r.partner_name}` : '') },
    { key: 'subject', title: 'Việc', width: 280, value: (r) => r.subject ?? '(đã xoá)' },
    { key: 'user_name', title: 'Người làm', width: 130 },
    { key: 'due_at', title: 'Hạn', width: 130, value: (r) => fmtDateTime(r.due_at) },
    { key: 'done', title: 'Xong', width: 60, align: 'center', value: (r) => (r.done ? '✓' : '') },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canManage()} onClick={() => setOpen('new')} data-testid="care-add"><Plus size={15} /> Quy tắc mới</button>
        <button className="btn" disabled={!canManage() || !d?.rules.some((r) => r.is_active)} onClick={runAll} data-testid="care-run"><Play size={14} /> Chạy ngay</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="muted small">Phần mềm tự chạy các quy tắc đang dùng mỗi giờ; mỗi sự kiện chỉ tạo việc một lần. Việc tạo ra nằm ở Lịch chăm sóc khách hàng.</span>
      </div>
      <div style={{ height: 260, minHeight: 200 }}>
        <DataGrid rows={d?.rules ?? []} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r)}
          storageKey="crm-care-rules" exportName="Quy tac cham soc" emptyText="Chưa có quy tắc" />
      </div>
      <div className="toolbar"><b>Việc đã tạo tự động gần đây</b></div>
      <div className="split-fill" data-testid="care-log">
        <DataGrid rows={log} columns={logCols} rowKey={(r) => r.id} storageKey="crm-care-log" exportName="Viec cham soc tu dong" emptyText="Chưa tạo việc nào" />
      </div>
      {open !== null && d && <RuleDialog rule={open === 'new' ? null : open} data={d} onClose={() => setOpen(null)} onSaved={() => { setOpen(null); load(); }} />}
    </div>
  );
}

function RuleDialog({ rule, data, onClose, onSaved }: { rule: Rule | null; data: Data; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({
    name: rule?.name ?? '', trigger: rule?.trigger ?? 'no_purchase', days: rule?.days ?? 60, partner_group_id: rule?.partner_group_id ?? null,
    activity_kind: rule?.activity_kind ?? 'call', subject: rule?.subject ?? 'Gọi hỏi thăm {khach}', assign_mode: rule?.assign_mode ?? 'owner', user_id: rule?.user_id ?? null as number | null,
    due_days: rule?.due_days ?? 0, due_hour: rule?.due_hour ?? 9, start_date: rule?.start_date?.slice(0, 10) ?? isoToday(), is_active: rule?.is_active ?? true,
  });
  const [err, setErr] = useState('');
  const [pv, setPv] = useState<Preview[] | null>(null);
  const [groups, setGroups] = useState<{ id: number; code: string; name: string }[]>([]);
  const owners = useOwners();
  useEffect(() => { get<typeof groups>('/partner-groups').then(setGroups, () => setGroups([])); }, []);
  const ownerOpts = useMemo<ComboOption[]>(() => owners.map((u) => ({ value: String(u.id), code: u.username, label: u.full_name })), [owners]);
  const userName = (id: number) => owners.find((u) => u.id === id)?.full_name ?? `#${id}`;
  const t = data.triggers.find((x) => x.code === f.trigger);
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p });
  const ro = !canManage();
  async function save() {
    setErr('');
    try {
      const body = { ...f, user_id: f.user_id ?? 0 };
      if (rule) await put(`/crm/care-rules/${rule.id}`, body); else await post('/crm/care-rules', body);
      toast('Đã lưu quy tắc.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function remove() {
    if (!rule || !(await confirmDialog(`Xoá quy tắc "${rule.name}"? Các việc đã tạo vẫn giữ.`, { danger: true, okText: 'Xoá' }))) return;
    try { await del(`/crm/care-rules/${rule.id}`); toast('Đã xoá quy tắc.'); onSaved(); } catch (e) { setErr(errorText(e)); }
  }
  async function preview() {
    if (!rule) return;
    try { setPv(await get<Preview[]>(`/crm/care-rules/${rule.id}/preview`)); } catch (e) { setErr(errorText(e)); }
  }
  async function runOne() {
    if (!rule) return;
    try {
      const r = await post<{ created: number; notes: string[] }>(`/crm/care-rules/run?ruleId=${rule.id}`, {});
      toast(`Đã tạo ${r.created} việc chăm sóc.` + (r.notes.length ? ' ' + r.notes.join(' ') : ''));
      setPv(null);
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={rule ? `Quy tắc: ${rule.name}` : 'Quy tắc chăm sóc mới'} onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow" data-testid="care-error">{err}</div> : <span className="grow" />}
        {rule && !ro && <button className="btn btn-danger" onClick={remove}><Trash2 size={14} /> Xoá</button>}
        {rule && <button className="btn" onClick={preview} data-testid="care-preview"><Eye size={14} /> Xem trước hôm nay</button>}
        {rule && !ro && rule.is_active && <button className="btn" onClick={runOne} data-testid="care-run-one"><Play size={14} /> Chạy quy tắc này</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={ro} onClick={save} data-testid="care-save"><Save size={14} /> Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span2">Tên quy tắc *<input className="inp" value={f.name} disabled={ro} onChange={(e) => set({ name: e.target.value })} data-testid="care-name" /></label>
        <label className="fld">Đang dùng<input type="checkbox" checked={f.is_active} disabled={ro} onChange={(e) => set({ is_active: e.target.checked })} data-testid="care-active" /></label>
        <label className="fld span2">Sự kiện kích hoạt
          <select className="inp" value={f.trigger} disabled={ro} onChange={(e) => set({ trigger: e.target.value })} data-testid="care-trigger">
            {data.triggers.map((x) => <option key={x.code} value={x.code}>{x.label}</option>)}
          </select></label>
        <label className="fld">{t?.days_label ?? 'Số ngày'} ({t?.min}–{t?.max})
          <input className="inp" type="number" value={f.days} disabled={ro} onChange={(e) => set({ days: Number(e.target.value) })} data-testid="care-days" /></label>
        <label className="fld span2">Áp dụng cho nhóm khách
          <select className="inp" value={f.partner_group_id ?? ''} disabled={ro} onChange={(e) => set({ partner_group_id: e.target.value ? Number(e.target.value) : null })} data-testid="care-group">
            <option value="">Tất cả khách hàng</option>
            {groups.map((g) => <option key={g.id} value={g.id}>{g.code} — {g.name}</option>)}
          </select></label>
        <label className="fld">Áp dụng từ ngày<DateInput value={f.start_date} onChange={(v) => set({ start_date: v ?? isoToday() })} /></label>
        <label className="fld">Loại việc
          <select className="inp" value={f.activity_kind} disabled={ro} onChange={(e) => set({ activity_kind: e.target.value })}>
            {Object.entries(KINDS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select></label>
        <label className="fld span2">Nội dung việc *<input className="inp" value={f.subject} disabled={ro} onChange={(e) => set({ subject: e.target.value })} data-testid="care-subject" />
          <span className="muted small">Biến: {data.placeholders.join(' ')} — tên khách, mã khách, người liên hệ, số chứng từ / mã phiếu / hợp đồng, ngày sự kiện, số ngày.</span></label>
        <label className="fld">Giao việc
          <select className="inp" value={f.assign_mode} disabled={ro} onChange={(e) => set({ assign_mode: e.target.value as 'fixed' | 'owner' })} data-testid="care-assign">
            {Object.entries(ASSIGN).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select></label>
        <label className="fld span2" data-testid="care-user">{f.assign_mode === 'owner' ? 'Người nhận khi khách chưa có người phụ trách *' : 'Người nhận việc *'}
          <Combo value={f.user_id ? String(f.user_id) : null} options={ownerOpts} onChange={(v) => set({ user_id: v ? Number(v) : null })} placeholder="Chọn người…" /></label>
        <label className="fld">Hạn làm (ngày sau khi tạo)<input className="inp" type="number" value={f.due_days} disabled={ro} onChange={(e) => set({ due_days: Number(e.target.value) })} /></label>
        <label className="fld">Giờ hẹn<input className="inp" type="number" value={f.due_hour} disabled={ro} onChange={(e) => set({ due_hour: Number(e.target.value) })} /></label>
      </div>
      {f.assign_mode === 'owner' && <div className="muted small" style={{ marginTop: 6 }}>Người phụ trách: phiếu yêu cầu → người xử lý phiếu; sự kiện khác → người phụ trách cơ hội gần nhất của khách.</div>}
      {pv && (
        <div style={{ marginTop: 10 }} data-testid="care-preview-table">
          <b>Sẽ tạo {pv.length} việc nếu chạy hôm nay</b>
          <table className="mini-table" style={{ marginTop: 6 }}>
            <thead><tr><th>Khách</th><th>Ngày sự kiện</th><th>Nội dung việc</th><th>Giao cho</th></tr></thead>
            <tbody>
              {pv.map((x, i) => <tr key={i}><td>{x.partner_code} — {x.partner_name}</td><td>{fmtDate(x.event_date)}</td><td>{x.subject}</td><td>{userName(x.assignee_id)}</td></tr>)}
              {pv.length === 0 && <tr><td colSpan={4} className="muted">Không có sự kiện đến hạn.</td></tr>}
            </tbody>
          </table>
        </div>
      )}
    </Dialog>
  );
}
