import { useEffect, useMemo, useState } from 'react';
import { Ban, Check, Copy, Plus, RefreshCw, RotateCcw, Save, Trash2, UserCheck, UserPlus, Users } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { invalidate, useCatalog } from '../../lib/catalog';
import { fmtDateTime } from '../../lib/format';
import { can, getSession } from '../../lib/session';

/** Khách tiềm năng (225). */
type Lead = {
  id: number; code: string; full_name: string | null; title: string | null; company_name: string | null; tax_code: string | null; phone: string | null;
  email: string | null; address: string | null; source: string | null; interest: string | null; expected_value: number | null; status: string; owner_id: number | null;
  owner_name: string | null; disqualify_reason: string | null; note: string | null; created_at: string; converted_at: string | null;
  converted_partner_id: number | null; converted_partner_code: string | null; converted_opportunity_id: number | null; converted_opportunity_code: string | null;
  next_activity: string | null; overdue: number;
};
type Dup = { kind: 'lead' | 'partner' | 'contact'; id: number; code: string | null; name: string; match: string; partner_id: number | null };
type Act = { id: number; kind: string; subject: string; due_at: string | null; done: boolean; created_at: string; user_name: string | null };

export const LEAD_STATUS: Record<string, string> = { new: 'Mới', contacted: 'Đã liên hệ', qualified: 'Đủ điều kiện', disqualified: 'Loại', converted: 'Đã chuyển thành khách' };
const STATUS_CLS: Record<string, string> = { new: 'badge-info', contacted: 'badge-warn', qualified: 'badge-ok', disqualified: '', converted: 'badge-ok' };
const DUP_KIND: Record<string, string> = { lead: 'Khách tiềm năng', partner: 'Khách hàng', contact: 'Người liên hệ' };
const KINDS: Record<string, string> = { call: 'Gọi điện', meeting: 'Gặp mặt', email: 'Email', task: 'Việc cần làm', note: 'Ghi chú' };
const SOURCES = ['Website', 'Giới thiệu', 'Hội chợ', 'Gọi điện', 'Mạng xã hội', 'Quảng cáo', 'Khách cũ'];

function useOwnerOptions() {
  const [owners, setOwners] = useState<{ id: number; username: string; full_name: string; email: string | null }[]>([]);
  useEffect(() => { get<typeof owners>('/crm/owners').then(setOwners, () => setOwners([])); }, []);
  return useMemo<ComboOption[]>(() => owners.map((u) => ({ value: String(u.id), code: u.username, label: u.full_name })), [owners]);
}

export function DuplicateList({ dups, testid }: { dups: Dup[]; testid?: string }) {
  if (!dups.length) return null;
  return (
    <div className="einv-bar warn" style={{ display: 'block' }} data-testid={testid ?? 'lead-dups'}>
      <b><Copy size={13} /> Có thể trùng ({dups.length}):</b>
      <ul style={{ margin: '4px 0 0', paddingLeft: 18 }}>
        {dups.map((d) => <li key={d.kind + d.id} className="small">{DUP_KIND[d.kind]} {d.code ? <b>{d.code}</b> : null} — {d.name} <span className="muted">(trùng {d.match})</span></li>)}
      </ul>
    </div>
  );
}

// ================================================================ Danh sách

export function LeadsScreen() {
  const [rows, setRows] = useState<Lead[]>([]);
  const [status, setStatus] = useState('open');
  const [owner, setOwner] = useState<string | null>(null);
  const [q, setQ] = useState('');
  const [loading, setLoading] = useState(false);
  const [open, setOpen] = useState<number | 'new' | null>(null);
  const [sel, setSel] = useState<Set<number>>(new Set());
  const [assignTo, setAssignTo] = useState<string | null>(null);
  const ownerOpts = useOwnerOptions();
  const canEdit = can('crm.edit');
  const load = async () => {
    setLoading(true);
    try {
      setRows((await get<{ rows: Lead[] }>('/crm/leads', { status: status || null, ownerId: owner ? Number(owner) : null, q: q || null })).rows);
      setSel(new Set());
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, [status, owner]);   // eslint-disable-line react-hooks/exhaustive-deps

  async function assign() {
    if (!assignTo || sel.size === 0) return;
    try {
      const r = await post<{ assigned: number }>('/crm/leads/assign', { ids: [...sel], owner_id: Number(assignTo) });
      toast(`Đã phân bổ ${r.assigned} khách tiềm năng.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const toggle = (id: number) => setSel((s) => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const columns = useMemo<Column<Lead>[]>(() => [
    { key: 'sel', title: '', width: 36, align: 'center', render: (r) => r.status === 'converted' ? null
      : <input type="checkbox" checked={sel.has(r.id)} data-testid={`lead-sel-${r.id}`} onClick={(e) => e.stopPropagation()} onChange={() => toggle(r.id)} /> },
    { key: 'code', title: 'Mã', width: 100, render: (r) => <span className="link">{r.code}</span> },
    { key: 'company_name', title: 'Công ty', width: 210 },
    { key: 'full_name', title: 'Người liên hệ', width: 160 },
    { key: 'phone', title: 'Điện thoại', width: 120 },
    { key: 'email', title: 'Email', width: 180 },
    { key: 'source', title: 'Nguồn', width: 100 },
    { key: 'status', title: 'Trạng thái', width: 130, value: (r) => LEAD_STATUS[r.status], render: (r) => <span className={'badge ' + STATUS_CLS[r.status]}>{LEAD_STATUS[r.status]}</span> },
    { key: 'expected_value', title: 'Giá trị dự kiến', type: 'money', width: 120 },
    { key: 'owner_name', title: 'Phụ trách', width: 130 },
    { key: 'next_activity', title: 'Hẹn tiếp', width: 128, value: (r) => (r.next_activity ? fmtDateTime(r.next_activity) : ''), cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'converted_partner_code', title: 'Khách hàng', width: 100 },
    { key: 'created_at', title: 'Tiếp nhận', width: 128, value: (r) => fmtDateTime(r.created_at) },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [sel]);
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setOpen('new')} data-testid="lead-add"><Plus size={15} /> Khách tiềm năng mới</button>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} data-testid="lead-status-filter" aria-label="Trạng thái">
          <option value="open">Đang xử lý</option>
          {Object.entries(LEAD_STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          <option value="">Tất cả</option>
        </select>
        <span className="w-220"><Combo value={owner} options={ownerOpts} onChange={setOwner} allowClear placeholder="Mọi người phụ trách" /></span>
        <input className="inp w-220" placeholder="Tìm mã, tên, email, điện thoại…" value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && load()} />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        {canEdit && sel.size > 0 && (
          <>
            <span className="toolbar-sep" />
            <span className="w-220" data-testid="lead-assign-to"><Combo value={assignTo} options={ownerOpts} onChange={setAssignTo} placeholder="Phân bổ cho…" /></span>
            <button className="btn" disabled={!assignTo} onClick={assign} data-testid="lead-assign"><Users size={14} /> Phân bổ {sel.size} khách</button>
          </>
        )}
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r.id)}
          storageKey="crm-leads" exportName="Khach tiem nang" emptyText="Chưa có khách tiềm năng" />
      </div>
      {open !== null && <LeadDialog id={open === 'new' ? null : open} onClose={() => setOpen(null)} onChanged={load} />}
    </div>
  );
}

// ================================================================ Hồ sơ lead

type Form = {
  code: string; full_name: string; title: string; company_name: string; tax_code: string; phone: string; email: string; address: string; source: string;
  interest: string; expected_value: number | null; owner_id: number | null; note: string;
};
const EMPTY: Form = { code: '', full_name: '', title: '', company_name: '', tax_code: '', phone: '', email: '', address: '', source: '', interest: '', expected_value: null, owner_id: null, note: '' };

function LeadDialog({ id, onClose, onChanged }: { id: number | null; onClose: () => void; onChanged: () => void }) {
  const [curId, setCurId] = useState(id);
  const [f, setF] = useState<Form>(EMPTY);
  const [lead, setLead] = useState<Lead | null>(null);
  const [dups, setDups] = useState<Dup[]>([]);
  const [acts, setActs] = useState<Act[]>([]);
  const [newAct, setNewAct] = useState({ kind: 'call', subject: '', due_at: '' });
  const [convert, setConvert] = useState(false);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const ownerOpts = useOwnerOptions();
  const canEdit = can('crm.edit');
  const locked = lead?.status === 'converted';

  const load = async (lid: number) => {
    try {
      const d = await get<{ lead: Lead; activities: Act[]; duplicates: Dup[] }>(`/crm/leads/${lid}`);
      const l = d.lead;
      setLead(l);
      setF({ code: l.code, full_name: l.full_name ?? '', title: l.title ?? '', company_name: l.company_name ?? '', tax_code: l.tax_code ?? '', phone: l.phone ?? '',
        email: l.email ?? '', address: l.address ?? '', source: l.source ?? '', interest: l.interest ?? '', expected_value: l.expected_value, owner_id: l.owner_id, note: l.note ?? '' });
      setActs(d.activities);
      setDups(d.duplicates);
    } catch (e) {
      setErr(errorText(e));
    }
  };
  useEffect(() => {
    if (curId !== null) load(curId);
    else {
      get<{ code: string }>('/crm/leads/next-code').then((r) => setF((x) => ({ ...x, code: r.code })), () => undefined);
      const me = getSession()?.user;
      if (me) setF((x) => ({ ...x, owner_id: me.id }));
    }
  }, []);   // eslint-disable-line react-hooks/exhaustive-deps
  const set = (p: Partial<Form>) => setF({ ...f, ...p });
  // Kiểm trùng ngay khi nhập xong điện thoại / email / MST.
  const checkDups = () => {
    if (!f.phone && !f.email && !f.tax_code) { setDups([]); return; }
    get<Dup[]>('/crm/leads/duplicates', { phone: f.phone || null, email: f.email || null, tax_code: f.tax_code || null, exclude_id: curId }).then(setDups, () => undefined);
  };

  async function save() {
    setErr('');
    const nz = (s: string) => (s.trim() ? s.trim() : null);
    const body = { code: nz(f.code), full_name: nz(f.full_name), title: nz(f.title), company_name: nz(f.company_name), tax_code: nz(f.tax_code), phone: nz(f.phone),
      email: nz(f.email), address: nz(f.address), source: nz(f.source), interest: nz(f.interest), expected_value: f.expected_value, owner_id: f.owner_id, note: nz(f.note) };
    setBusy(true);
    try {
      const r = curId === null ? await post<{ id: number; duplicates: Dup[] }>('/crm/leads', body) : await put<{ id: number; duplicates: Dup[] }>(`/crm/leads/${curId}`, body);
      toast(r.duplicates.length ? `Đã lưu — có ${r.duplicates.length} bản ghi có thể trùng, kiểm tra lại.` : 'Đã lưu khách tiềm năng.', r.duplicates.length ? 'error' : undefined);
      setCurId(r.id);
      await load(r.id);
      onChanged();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function status(s: string) {
    if (!curId) return;
    let reason: string | null = null;
    if (s === 'disqualified') {
      reason = window.prompt('Lý do loại khách tiềm năng:');
      if (!reason?.trim()) return;
    }
    try {
      await post(`/crm/leads/${curId}/status`, { status: s, reason });
      await load(curId);
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function addAct() {
    if (!curId || !newAct.subject.trim()) return;
    try {
      await post('/crm/activities', { lead_id: curId, opportunity_id: null, partner_id: null, kind: newAct.kind, subject: newAct.subject.trim(),
        due_at: newAct.due_at ? new Date(newAct.due_at).toISOString() : null, done: false, note: null });
      setNewAct({ kind: 'call', subject: '', due_at: '' });
      await load(curId);
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove() {
    if (!curId || !(await confirmDialog(<>Xoá khách tiềm năng <b>{f.code}</b> cùng các hoạt động?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/crm/leads/${curId}`);
      onChanged();
      onClose();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <Dialog title={curId === null ? 'Khách tiềm năng mới' : `${f.code} — ${f.company_name || f.full_name}`} onClose={onClose} width={1000}
      footer={<>
        {err ? <div className="form-error grow" data-testid="lead-error">{err}</div> : <span className="grow" />}
        {curId !== null && canEdit && !locked && <button className="btn" onClick={remove}><Trash2 size={14} /> Xoá</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !canEdit || locked} onClick={save} data-testid="lead-save"><Save size={14} /> Lưu</button>
      </>}>
      <div className="opp-layout">
        <div>
          {lead && (
            <div style={{ display: 'flex', gap: 8, alignItems: 'center', marginBottom: 8, flexWrap: 'wrap' }}>
              <span className={'badge ' + STATUS_CLS[lead.status]} data-testid="lead-status">{LEAD_STATUS[lead.status]}</span>
              {lead.status === 'disqualified' && <span className="text-err small">Lý do: {lead.disqualify_reason}</span>}
              {locked && <span className="small">Khách <b>{lead.converted_partner_code}</b>{lead.converted_opportunity_code ? <>, cơ hội <b>{lead.converted_opportunity_code}</b></> : null}</span>}
            </div>
          )}
          <DuplicateList dups={dups} />
          <div className="form-grid">
            <label className="fld">Mã<input className="inp" value={f.code} disabled={curId !== null} onChange={(e) => set({ code: e.target.value })} /></label>
            <label className="fld span2">Tên công ty<input className="inp" value={f.company_name} disabled={locked} data-testid="lead-company" onChange={(e) => set({ company_name: e.target.value })} /></label>
            <label className="fld">Người liên hệ<input className="inp" value={f.full_name} disabled={locked} data-testid="lead-name" onChange={(e) => set({ full_name: e.target.value })} /></label>
            <label className="fld">Chức vụ<input className="inp" value={f.title} disabled={locked} onChange={(e) => set({ title: e.target.value })} /></label>
            <label className="fld">MST<input className="inp" value={f.tax_code} disabled={locked} data-testid="lead-tax" onChange={(e) => set({ tax_code: e.target.value })} onBlur={checkDups} /></label>
            <label className="fld">Điện thoại<input className="inp" value={f.phone} disabled={locked} data-testid="lead-phone" onChange={(e) => set({ phone: e.target.value })} onBlur={checkDups} /></label>
            <label className="fld">Email<input className="inp" value={f.email} disabled={locked} data-testid="lead-email" onChange={(e) => set({ email: e.target.value })} onBlur={checkDups} /></label>
            <label className="fld">Nguồn<input className="inp" list="lead-sources" value={f.source} disabled={locked} data-testid="lead-source" onChange={(e) => set({ source: e.target.value })} /></label>
            <label className="fld span3">Địa chỉ<input className="inp" value={f.address} disabled={locked} onChange={(e) => set({ address: e.target.value })} /></label>
            <label className="fld span2">Nhu cầu<input className="inp" value={f.interest} disabled={locked} onChange={(e) => set({ interest: e.target.value })} /></label>
            <label className="fld">Giá trị dự kiến<MoneyInput value={f.expected_value} onChange={(v) => set({ expected_value: v })} /></label>
            <label className="fld span2">Người phụ trách
              <Combo value={f.owner_id ? String(f.owner_id) : null} options={ownerOpts} onChange={(v) => set({ owner_id: v ? Number(v) : null })} placeholder="Người tạo" /></label>
            <label className="fld span3">Ghi chú<textarea className="inp" rows={2} value={f.note} disabled={locked} onChange={(e) => set({ note: e.target.value })} /></label>
          </div>
          <datalist id="lead-sources">{SOURCES.map((s) => <option key={s} value={s} />)}</datalist>
          {lead && !locked && canEdit && (
            <div className="opp-actions">
              {lead.status === 'new' && <button className="btn btn-sm" onClick={() => status('contacted')} data-testid="lead-contacted"><Check size={13} /> Đã liên hệ</button>}
              {(lead.status === 'new' || lead.status === 'contacted') && <button className="btn btn-sm" onClick={() => status('qualified')} data-testid="lead-qualified"><UserCheck size={13} /> Đủ điều kiện</button>}
              {lead.status !== 'disqualified' && <button className="btn btn-sm" onClick={() => status('disqualified')}><Ban size={13} /> Loại</button>}
              {lead.status === 'disqualified' && <button className="btn btn-sm" onClick={() => status('new')}><RotateCcw size={13} /> Mở lại</button>}
              {lead.status !== 'disqualified' && <button className="btn btn-sm btn-primary" onClick={() => setConvert(true)} data-testid="lead-convert"><UserPlus size={13} /> Chuyển thành khách hàng</button>}
            </div>
          )}
        </div>
        <div className="opp-acts">
          <div className="card-title">Hoạt động chăm sóc</div>
          {curId !== null && !locked && (
            <div className="act-new">
              <select className="inp" value={newAct.kind} onChange={(e) => setNewAct({ ...newAct, kind: e.target.value })}>
                {Object.entries(KINDS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
              </select>
              <input className="inp" placeholder="Nội dung…" value={newAct.subject} data-testid="lead-act-subject" onChange={(e) => setNewAct({ ...newAct, subject: e.target.value })} onKeyDown={(e) => e.key === 'Enter' && addAct()} />
              <input className="inp" type="datetime-local" value={newAct.due_at} onChange={(e) => setNewAct({ ...newAct, due_at: e.target.value })} title="Hẹn lúc" />
              <button className="btn btn-sm" disabled={!canEdit || !newAct.subject.trim()} onClick={addAct} data-testid="lead-act-add"><Plus size={13} /> Thêm</button>
            </div>
          )}
          <div className="act-list">
            {acts.map((a) => (
              <div key={a.id} className={'act-item' + (a.done ? ' done' : '')}>
                <div className="grow">
                  <div><span className="badge">{KINDS[a.kind]}</span> {a.subject}</div>
                  <div className="small muted">{a.due_at ? `Hẹn ${fmtDateTime(a.due_at)}` : `Tạo ${fmtDateTime(a.created_at)}`}{a.user_name ? ` · ${a.user_name}` : ''}</div>
                </div>
              </div>
            ))}
            {acts.length === 0 && <div className="muted small">{curId === null ? 'Lưu khách tiềm năng để thêm hoạt động.' : 'Chưa có hoạt động.'}</div>}
          </div>
        </div>
      </div>
      {convert && curId !== null && lead && (
        <ConvertDialog lead={lead} dups={dups} onClose={() => setConvert(false)} onDone={async () => { setConvert(false); invalidate('partners'); await load(curId); onChanged(); }} />
      )}
    </Dialog>
  );
}

function ConvertDialog({ lead, dups, onClose, onDone }: { lead: Lead; dups: Dup[]; onClose: () => void; onDone: () => void }) {
  const partners = useCatalog('partners');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const dupPartner = dups.find((d) => d.partner_id)?.partner_id ?? null;
  const [mode, setMode] = useState<'new' | 'existing'>(dupPartner ? 'existing' : 'new');
  const [partnerId, setPartnerId] = useState<string | null>(dupPartner ? String(dupPartner) : null);
  const [contact, setContact] = useState(!!lead.full_name);
  const [opp, setOpp] = useState(true);
  const [oppName, setOppName] = useState(lead.interest ?? '');
  const [value, setValue] = useState<number | null>(lead.expected_value);
  const [close, setClose] = useState<string | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function go() {
    setErr('');
    if (mode === 'existing' && !partnerId) { setErr('Chọn khách hàng có sẵn.'); return; }
    setBusy(true);
    try {
      const r = await post<{ partner_code: string; opportunity_code: string | null }>(`/crm/leads/${lead.id}/convert`, {
        partner_id: mode === 'existing' ? Number(partnerId) : null, create_contact: contact, create_opportunity: opp,
        opportunity_name: oppName.trim() || null, expected_value: value, expected_close: close });
      toast(`Đã chuyển: khách ${r.partner_code}${r.opportunity_code ? `, cơ hội ${r.opportunity_code}` : ''}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Chuyển ${lead.code} thành khách hàng`} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow" data-testid="conv-error">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={go} data-testid="conv-go"><UserPlus size={14} /> Chuyển</button></>}>
      <div className="form-grid" style={{ gridTemplateColumns: '1fr' }} data-testid="conv-form">
        <label className="fld-check"><input type="radio" checked={mode === 'new'} onChange={() => setMode('new')} data-testid="conv-new" /> Tạo khách hàng mới: <b>{lead.company_name || lead.full_name}</b>{lead.tax_code ? ` (MST ${lead.tax_code})` : ''}</label>
        <label className="fld-check"><input type="radio" checked={mode === 'existing'} onChange={() => setMode('existing')} data-testid="conv-existing" /> Gắn vào khách hàng có sẵn{dupPartner ? ' (gợi ý theo bản ghi trùng)' : ''}</label>
        {mode === 'existing' && <Combo value={partnerId} options={partnerOpts} onChange={setPartnerId} placeholder="Chọn khách hàng" />}
        <label className="fld-check"><input type="checkbox" checked={contact} disabled={!lead.full_name} onChange={(e) => setContact(e.target.checked)} /> Thêm <b>{lead.full_name ?? '—'}</b> vào người liên hệ của khách</label>
        <label className="fld-check"><input type="checkbox" checked={opp} onChange={(e) => setOpp(e.target.checked)} data-testid="conv-opp" /> Tạo cơ hội bán hàng</label>
        {opp && (
          <div className="form-grid">
            <label className="fld span2">Tên cơ hội<input className="inp" value={oppName} data-testid="conv-opp-name" placeholder={`Cơ hội từ ${lead.code}`} onChange={(e) => setOppName(e.target.value)} /></label>
            <label className="fld">Giá trị dự kiến<MoneyInput value={value} onChange={setValue} /></label>
            <label className="fld">Dự kiến chốt<DateInput value={close} onChange={setClose} /></label>
          </div>
        )}
        <div className="muted small">Hoạt động chăm sóc của khách tiềm năng được gắn sang khách hàng{opp ? ' và cơ hội' : ''}.</div>
      </div>
    </Dialog>
  );
}
