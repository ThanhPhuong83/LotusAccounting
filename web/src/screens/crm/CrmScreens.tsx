import { useEffect, useMemo, useState, type CSSProperties, type DragEvent } from 'react';
import { BellRing, CalendarClock, Check, FileText, List, Plus, RefreshCw, Save, ShoppingCart, Trash2, Trophy, UserPlus, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { invalidate, useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { can, getSession, moduleOn } from '../../lib/session';
import type { OrderPrefill } from '../trade/OrderScreen';
import { ContactDialog, contactOptions, useContacts } from './CrmContactScreens';

/** Quy trình bán hàng + giai đoạn cấu hình được (226). won / lost: hai giai đoạn kết thúc cố định mã. */
export type CrmStage = {
  id: number; pipeline_id: number; code: string; name: string; kind: 'open' | 'won' | 'lost'; probability: number; sort: number; color: string | null;
  stale_days: number | null; is_active: boolean; opportunities: number;
};
export type Pipeline = { id: number; code: string; name: string; is_default: boolean; is_active: boolean; opportunities: number; stages: CrmStage[] };

export function usePipelines(version = 0) {
  const [rows, setRows] = useState<Pipeline[]>([]);
  useEffect(() => { get<Pipeline[]>('/crm/pipelines').then(setRows, (e) => toast(errorText(e), 'error')); }, [version]);
  return rows;
}
export const stStyle = (color?: string | null) => (color ? ({ '--st': color } as CSSProperties) : undefined);
const openStages = (p?: Pipeline) => (p?.stages ?? []).filter((x) => x.kind === 'open' && x.is_active).sort((a, b) => a.sort - b.sort);
export const KINDS: Record<string, string> = { call: 'Gọi điện', meeting: 'Gặp mặt', email: 'Email', task: 'Việc cần làm', note: 'Ghi chú' };

type Opp = {
  id: number; code: string; name: string; partner_id: number | null; customer: string | null; contact_name: string | null; phone: string | null;
  email: string | null; source: string | null; stage: string; expected_value: number; probability: number; weighted_value: number;
  expected_close: string | null; owner_name: string | null; order_id: number | null; order_no: string | null; lost_reason: string | null;
  next_activity: string | null; overdue: number; created_at: string;
  pipeline_id: number | null; stage_name: string | null; stage_color: string | null; stage_kind: string | null; stale_days: number | null;
};
type Activity = {
  id: number; kind: string; subject: string; due_at: string | null; done: boolean; note: string | null; created_at: string; user_name: string | null;
  opportunity_id?: number | null; opportunity_code?: string | null; opportunity_name?: string | null; customer?: string | null; overdue?: boolean;
  contact_name?: string | null;
};

type Owner = { id: number; username: string; full_name: string; email: string | null };
type StageHist = { from_stage: string | null; to_stage: string; changed_at: string; user_name: string | null; from_name: string | null; to_name: string | null };

/** Người dùng chọn được làm người phụ trách / người thực hiện (vào được đơn vị đang làm việc). */
function useOwners() {
  const [owners, setOwners] = useState<Owner[]>([]);
  useEffect(() => {
    get<Owner[]>('/crm/owners').then(setOwners, () => setOwners([]));
  }, []);
  return useMemo<ComboOption[]>(() => owners.map((u) => ({ value: String(u.id), code: u.username, label: u.full_name, sub: u.email ?? 'chưa có email' })), [owners]);
}

// ================================================================ Bảng cơ hội theo giai đoạn

export function PipelineScreen() {
  const [rows, setRows] = useState<Opp[]>([]);
  const [view, setView] = useState<'board' | 'list'>('board');
  const [q, setQ] = useState('');
  const [showClosed, setShowClosed] = useState(false);
  const [open, setOpen] = useState<number | 'new' | null>(null);
  const [loading, setLoading] = useState(false);
  const [dragOver, setDragOver] = useState<string | null>(null);
  const [owner, setOwner] = useState<string | null>(null);
  const ownerOpts = useOwners();
  const canEdit = can('crm.edit');
  const pipelines = usePipelines();
  const [pipeId, setPipeId] = useState<number | null>(null);
  useEffect(() => { if (pipeId === null && pipelines.length) setPipeId((pipelines.find((x) => x.is_default) ?? pipelines[0]).id); }, [pipelines, pipeId]);
  const pipe = pipelines.find((x) => x.id === pipeId);

  const load = async () => {
    if (pipeId === null) return;
    setLoading(true);
    try {
      setRows(await get<Opp[]>('/crm/opportunities', { q: q || null, open: showClosed ? null : true, ownerId: owner ? Number(owner) : null, pipelineId: pipeId }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [showClosed, owner, pipeId]);

  async function moveTo(id: number, stage: string) {
    const o = rows.find((r) => r.id === id);
    if (!o || o.stage === stage) return;
    let lost_reason: string | null = null;
    if (stage === 'lost') {
      lost_reason = window.prompt('Lý do không thành công:');
      if (!lost_reason?.trim()) return;
    }
    try {
      await post(`/crm/opportunities/${id}/stage`, { stage, lost_reason });
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const stages = (pipe?.stages ?? []).filter((x) => (x.is_active || rows.some((r) => r.stage === x.code)) && (x.kind !== 'lost' || showClosed))
    .sort((a, b) => a.sort - b.sort);
  const columns = useMemo<Column<Opp>[]>(() => [
    { key: 'code', title: 'Mã', width: 100, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Cơ hội', width: 240 },
    { key: 'customer', title: 'Khách hàng', width: 210 },
    { key: 'stage', title: 'Giai đoạn', width: 130, value: (r) => r.stage_name ?? r.stage,
      render: (r) => <span className="badge stage-x" style={stStyle(r.stage_color)}>{r.stage_name ?? r.stage}</span> },
    { key: 'stale_days', title: 'Đứng yên', width: 80, align: 'right', value: (r) => (r.stale_days ? `${r.stale_days} ngày` : ''), cellClass: () => 'text-err' },
    { key: 'expected_value', title: 'Giá trị dự kiến', type: 'money', width: 130, total: true },
    { key: 'probability', title: 'Xác suất', width: 76, align: 'right', value: (r) => `${r.probability}%` },
    { key: 'weighted_value', title: 'Giá trị quy đổi', type: 'money', width: 130, total: true },
    { key: 'expected_close', title: 'Dự kiến chốt', type: 'date', width: 100 },
    { key: 'next_activity', title: 'Hẹn tiếp', width: 128, value: (r) => (r.next_activity ? fmtDateTime(r.next_activity) : ''), cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'owner_name', title: 'Phụ trách', width: 130 },
    { key: 'order_no', title: 'Đơn hàng', width: 110 },
    { key: 'source', title: 'Nguồn', width: 100 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setOpen('new')}><Plus size={15} /> Cơ hội mới</button>
        <input className="inp w-220" placeholder="Tìm tên, mã, khách hàng…" value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && load()} />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <label className="tb-field fld-check"><input type="checkbox" checked={showClosed} onChange={(e) => setShowClosed(e.target.checked)} /> Gồm cơ hội đã đóng</label>
        <span className="w-220"><Combo value={owner} options={ownerOpts} onChange={setOwner} allowClear placeholder="Mọi người phụ trách" /></span>
        {pipelines.filter((x) => x.is_active).length > 1 && (
          <select className="inp tb-select" value={pipeId ?? ''} onChange={(e) => setPipeId(Number(e.target.value))} data-testid="opp-pipeline-filter" aria-label="Quy trình">
            {pipelines.filter((x) => x.is_active).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
          </select>
        )}
        <span className="toolbar-sep" />
        <div className="seg">
          <button className={view === 'board' ? 'on' : ''} onClick={() => setView('board')}>Bảng</button>
          <button className={view === 'list' ? 'on' : ''} onClick={() => setView('list')}><List size={13} /> Danh sách</button>
        </div>
      </div>
      <div className="split-fill">
        {view === 'list' ? (
          <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r.id)}
            storageKey="crm-opps" exportName="Co hoi ban hang" emptyText="Chưa có cơ hội" />
        ) : (
          <div className="kanban" tabIndex={0} role="region" aria-label="Bảng cơ hội theo giai đoạn">
            {stages.map((s) => {
              const list = rows.filter((r) => r.stage === s.code);
              return (
                <div key={s.code} className={'kb-col' + (dragOver === s.code ? ' kb-over' : '')} data-testid={`kb-col-${s.code}`}
                  onDragOver={(e) => { if (canEdit) { e.preventDefault(); setDragOver(s.code); } }}
                  onDragLeave={() => setDragOver(null)}
                  onDrop={(e: DragEvent) => { setDragOver(null); moveTo(Number(e.dataTransfer.getData('text/plain')), s.code); }}>
                  <div className="kb-head">
                    <span className="kb-dot stage-x" style={stStyle(s.color)} /> {s.name} <span className="muted">({list.length})</span>
                    <span className="kb-sum">{fmtMoney(list.reduce((a, r) => a + Number(r.expected_value), 0))}</span>
                  </div>
                  <div className="kb-list">
                    {list.map((r) => (
                      <div key={r.id} className="kb-card" draggable={canEdit} onDragStart={(e) => e.dataTransfer.setData('text/plain', String(r.id))} onClick={() => setOpen(r.id)}>
                        <div className="kb-title">{r.name}</div>
                        <div className="muted small">{r.customer ?? r.contact_name}</div>
                        <div className="kb-meta">
                          <b>{fmtMoney(r.expected_value)}</b>
                          <span className="muted small">{r.probability}%</span>
                          {r.expected_close && <span className="muted small">· {fmtDate(r.expected_close)}</span>}
                        </div>
                        {(r.next_activity || r.overdue > 0) && (
                          <div className={'small ' + (r.overdue ? 'text-err' : 'muted')}><CalendarClock size={12} /> {r.overdue ? `${r.overdue} việc quá hạn` : fmtDateTime(r.next_activity)}</div>
                        )}
                        {r.order_no && <div className="small text-ok"><ShoppingCart size={12} /> {r.order_no}</div>}
                        {!!r.stale_days && <div className="small text-err" data-testid={`kb-stale-${r.id}`}>Đứng yên {r.stale_days} ngày</div>}
                      </div>
                    ))}
                    {list.length === 0 && <div className="kb-empty muted small">Kéo thẻ vào đây</div>}
                  </div>
                </div>
              );
            })}
          </div>
        )}
      </div>
      {open !== null && <OpportunityDialog id={open === 'new' ? null : open} onClose={() => setOpen(null)} onChanged={load} />}
    </div>
  );
}

// ================================================================ Hồ sơ cơ hội

type OppForm = {
  code: string; name: string; partner_id: number | null; contact_name: string; company_name: string; phone: string; email: string; source: string;
  stage: string; expected_value: number | null; probability: number | null; expected_close: string | null; note: string; contact_id: number | null;
  pipeline_id: number | null;
};

export function OpportunityDialog({ id, onClose, onChanged }: { id: number | null; onClose: () => void; onChanged: () => void }) {
  const partners = useCatalog('partners');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_customer && p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const [curId, setCurId] = useState(id);
  const [f, setF] = useState<OppForm>({ code: '', name: '', partner_id: null, contact_name: '', company_name: '', phone: '', email: '', source: '', stage: '', expected_value: 0, probability: null, expected_close: null, note: '', contact_id: null, pipeline_id: null });
  const [extra, setExtra] = useState<{ order_id: number | null; order_no: string | null; order_kind?: string | null; owner_id: number | null; owner_name: string | null; lost_reason: string | null }>({ order_id: null, order_no: null, order_kind: null, owner_id: null, owner_name: null, lost_reason: null });
  const [acts, setActs] = useState<Activity[]>([]);
  const [newAct, setNewAct] = useState<{ kind: string; subject: string; due_at: string; user_id: string | null }>({ kind: 'call', subject: '', due_at: '', user_id: null });
  const ownerOpts = useOwners();
  const [ctVersion, setCtVersion] = useState(0);
  const [hist, setHist] = useState<StageHist[]>([]);
  const pipelines = usePipelines();
  const pipe = pipelines.find((x) => x.id === f.pipeline_id);
  // Cơ hội mới: quy trình mặc định, giai đoạn mở đầu tiên.
  useEffect(() => {
    if (curId !== null || f.pipeline_id !== null || !pipelines.length) return;
    const d = pipelines.find((x) => x.is_default) ?? pipelines[0];
    setF((x) => ({ ...x, pipeline_id: d.id, stage: openStages(d)[0]?.code ?? '' }));
  }, [pipelines]);   // eslint-disable-line react-hooks/exhaustive-deps
  const [ctNew, setCtNew] = useState(false);
  const contacts = useContacts(f.partner_id, ctVersion);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const canEdit = can('crm.edit');

  const load = async (oid: number) => {
    try {
      const d = await get<{ opportunity: Record<string, unknown>; activities: Activity[]; history?: StageHist[] }>(`/crm/opportunities/${oid}`);
      const o = d.opportunity;
      const s = (k: string) => (o[k] as string | null) ?? '';
      setF({ code: s('code'), name: s('name'), partner_id: (o.partner_id as number | null) ?? null, contact_name: s('contact_name'), company_name: s('company_name'),
        phone: s('phone'), email: s('email'), source: s('source'), stage: s('stage'), expected_value: Number(o.expected_value), probability: Number(o.probability),
        expected_close: o.expected_close ? String(o.expected_close).slice(0, 10) : null, note: s('note'), contact_id: (o.contact_id as number | null) ?? null,
        pipeline_id: (o.pipeline_id as number | null) ?? null });
      setHist(d.history ?? []);
      setExtra({ order_id: (o.order_id as number | null) ?? null, order_no: (o.order_no as string | null) ?? null, order_kind: (o.order_kind as string | null) ?? null, owner_id: (o.owner_id as number | null) ?? null, owner_name: (o.owner_name as string | null) ?? null, lost_reason: (o.lost_reason as string | null) ?? null });
      setActs(d.activities);
    } catch (e) {
      setErr(errorText(e));
    }
  };
  useEffect(() => {
    if (curId !== null) load(curId);
    else {
      get<{ code: string }>('/crm/opportunities/next-code').then((r) => setF((x) => ({ ...x, code: r.code })), () => undefined);
      const me = getSession()?.user;
      if (me) setExtra((x) => ({ ...x, owner_id: me.id }));
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const set = (patch: Partial<OppForm>) => setF({ ...f, ...patch });

  async function save(): Promise<number | null> {
    setErr('');
    if (!f.name.trim()) {
      setErr('Chưa nhập tên cơ hội.');
      return null;
    }
    const body = { ...f, code: f.code || null, contact_name: f.contact_name || null, company_name: f.company_name || null, phone: f.phone || null,
      email: f.email || null, source: f.source || null, note: f.note || null, expected_value: f.expected_value ?? 0, owner_id: extra.owner_id };
    setBusy(true);
    try {
      const r = curId === null ? await post<{ id: number }>('/crm/opportunities', body) : await put<{ id: number }>(`/crm/opportunities/${curId}`, body);
      toast('Đã lưu cơ hội.');
      setCurId(r.id);
      await load(r.id);
      onChanged();
      return r.id;
    } catch (e) {
      setErr(errorText(e));
      return null;
    } finally {
      setBusy(false);
    }
  }

  async function action(fn: () => Promise<unknown>, msg: string) {
    try {
      await fn();
      toast(msg);
      if (curId) await load(curId);
      onChanged();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function addActivity() {
    const oid = curId ?? (await save());
    if (!oid || !newAct.subject.trim()) return;
    await action(() => post('/crm/activities', { opportunity_id: oid, partner_id: f.partner_id, contact_id: f.contact_id, kind: newAct.kind, subject: newAct.subject.trim(),
      due_at: newAct.due_at ? new Date(newAct.due_at).toISOString() : null, done: false, note: null, user_id: newAct.user_id ? Number(newAct.user_id) : null }), 'Đã thêm hoạt động.');
    setNewAct({ kind: 'call', subject: '', due_at: '', user_id: null });
  }

  function makeOrder(kind: 'SO' | 'QT' = 'SO') {
    if (!curId || !f.partner_id) return;
    const prefill: OrderPrefill = { partner_id: f.partner_id, description: `${f.code} – ${f.name}`, opportunity_id: curId };
    drillTo(kind === 'QT' ? 'sales/quotes' : 'sales/orders', { prefill });
  }

  async function remove() {
    if (!curId || !(await confirmDialog(<>Xoá cơ hội <b>{f.name}</b> cùng các hoạt động?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/crm/opportunities/${curId}`);
      onChanged();
      onClose();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const closed = f.stage === 'won' || f.stage === 'lost';
  return (
    <Dialog title={curId === null ? 'Cơ hội bán hàng mới' : `${f.code} — ${f.name}`} onClose={onClose} width={980}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        {curId !== null && canEdit && !extra.order_id && <button className="btn" onClick={remove}><Trash2 size={14} /> Xoá</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !canEdit} onClick={save}><Save size={14} /> Lưu</button>
      </>}>
      <div className="opp-layout">
        <div>
          <div className="form-grid">
            <label className="fld">Mã<input className="inp" value={f.code} disabled={curId !== null} onChange={(e) => set({ code: e.target.value })} /></label>
            <label className="fld span2">Tên cơ hội *<input className="inp" value={f.name} onChange={(e) => set({ name: e.target.value })} placeholder="VD: Trang bị nội thất văn phòng mới" /></label>
            <label className="fld span2">Khách hàng (đã có trong danh mục)
              <Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} onChange={(v) => set({ partner_id: v ? Number(v) : null, contact_id: null })} allowClear placeholder="Khách mới: nhập tên công ty bên dưới" />
            </label>
            {f.partner_id && (
              <label className="fld span3">Người liên hệ của khách
                <span style={{ display: 'flex', gap: 6 }}>
                  <span className="grow" data-testid="opp-contact"><Combo value={f.contact_id ? String(f.contact_id) : null} options={contactOptions(contacts)} onChange={(v) => set({ contact_id: v ? Number(v) : null })} allowClear
                    placeholder={contacts.length ? 'Chọn người liên hệ' : 'Khách chưa có người liên hệ'} /></span>
                  <button className="btn btn-sm" type="button" disabled={!canEdit} onClick={() => setCtNew(true)} data-testid="opp-contact-add"><Plus size={13} /> Thêm</button>
                </span>
              </label>
            )}
            <label className="fld">Nguồn<input className="inp" list="crm-sources" value={f.source} onChange={(e) => set({ source: e.target.value })} /></label>
            <label className="fld">Tên công ty (khách mới)<input className="inp" value={f.company_name} onChange={(e) => set({ company_name: e.target.value })} disabled={!!f.partner_id} /></label>
            <label className="fld">Người liên hệ<input className="inp" value={f.contact_name} onChange={(e) => set({ contact_name: e.target.value })} /></label>
            <label className="fld">Điện thoại<input className="inp" value={f.phone} onChange={(e) => set({ phone: e.target.value })} /></label>
            <label className="fld">Email<input className="inp" value={f.email} onChange={(e) => set({ email: e.target.value })} /></label>
            {pipelines.filter((x) => x.is_active || x.id === f.pipeline_id).length > 1 && (
              <label className="fld">Quy trình
                <select className="inp" value={f.pipeline_id ?? ''} disabled={closed} data-testid="opp-pipeline"
                  onChange={(e) => { const np = pipelines.find((x) => x.id === Number(e.target.value)); set({ pipeline_id: np?.id ?? null, stage: openStages(np)[0]?.code ?? '', probability: null }); }}>
                  {pipelines.filter((x) => x.is_active || x.id === f.pipeline_id).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
                </select>
              </label>
            )}
            <label className="fld">Giai đoạn
              <select className="inp" value={f.stage} onChange={(e) => set({ stage: e.target.value, probability: null })} disabled={curId !== null && closed} data-testid="opp-stage">
                {(pipe?.stages ?? []).filter((x) => (x.kind !== 'lost' && x.is_active) || x.code === f.stage).sort((a, b) => a.sort - b.sort)
                  .map((x) => <option key={x.code} value={x.code}>{x.name}</option>)}
              </select>
            </label>
            <label className="fld">Xác suất (%)<MoneyInput value={f.probability} onChange={(v) => set({ probability: v })} placeholder="theo giai đoạn" /></label>
            <label className="fld">Giá trị dự kiến<MoneyInput value={f.expected_value} onChange={(v) => set({ expected_value: v })} /></label>
            <label className="fld">Dự kiến chốt<DateInput value={f.expected_close} onChange={(v) => set({ expected_close: v })} /></label>
            <label className="fld span2">Người phụ trách
              <Combo value={extra.owner_id ? String(extra.owner_id) : null} options={ownerOpts} onChange={(v) => setExtra({ ...extra, owner_id: v ? Number(v) : null })} placeholder="Người tạo" />
            </label>
            <label className="fld span3">Ghi chú<textarea className="inp" rows={3} value={f.note} onChange={(e) => set({ note: e.target.value })} /></label>
          </div>
          <datalist id="crm-sources">{['Website', 'Giới thiệu', 'Hội chợ', 'Gọi điện', 'Mạng xã hội', 'Khách cũ'].map((s) => <option key={s} value={s} />)}</datalist>
          {curId !== null && (
            <div className="opp-actions">
              {!f.partner_id && (f.company_name || f.contact_name) && (
                <button className="btn btn-sm" disabled={!canEdit} onClick={() => action(async () => { await post(`/crm/opportunities/${curId}/convert-partner`); invalidate('partners'); }, 'Đã tạo khách hàng trong danh mục.')}>
                  <UserPlus size={13} /> Tạo khách hàng
                </button>
              )}
              {!closed && <button className="btn btn-sm" disabled={!canEdit} onClick={() => action(() => post(`/crm/opportunities/${curId}/stage`, { stage: 'won' }), 'Đã đánh dấu thành công.')}><Trophy size={13} /> Thành công</button>}
              {!closed && (
                <button className="btn btn-sm" disabled={!canEdit} onClick={() => {
                  const reason = window.prompt('Lý do không thành công:');
                  if (reason?.trim()) action(() => post(`/crm/opportunities/${curId}/stage`, { stage: 'lost', lost_reason: reason.trim() }), 'Đã đóng cơ hội.');
                }}><X size={13} /> Không thành</button>
              )}
              {closed && <button className="btn btn-sm" disabled={!canEdit || !openStages(pipe).length}
                onClick={() => action(() => post(`/crm/opportunities/${curId}/stage`, { stage: openStages(pipe)[openStages(pipe).length - 1].code }), 'Đã mở lại cơ hội.')}>Mở lại</button>}
              {extra.order_no && extra.order_kind === 'QT' ? (
                <span className="badge" title="Chốt đơn ở màn Báo giá (Lập đơn đặt hàng) — cơ hội tự chuyển Thắng"><FileText size={12} /> Báo giá {extra.order_no}</span>
              ) : extra.order_no ? (
                <span className="badge badge-ok"><ShoppingCart size={12} /> Đơn {extra.order_no}</span>
              ) : moduleOn('orders') && (
                <>
                  <button className="btn btn-sm" disabled={!f.partner_id || !can('voucher.edit') || closed} title={f.partner_id ? '' : 'Cần khách hàng trong danh mục — bấm Tạo khách hàng trước'} onClick={() => makeOrder('QT')}>
                    <FileText size={13} /> Lập báo giá
                  </button>
                  <button className="btn btn-sm btn-primary" disabled={!f.partner_id || !can('voucher.edit')} title={f.partner_id ? '' : 'Cần khách hàng trong danh mục — bấm Tạo khách hàng trước'} onClick={() => makeOrder('SO')}>
                    <ShoppingCart size={13} /> Lập đơn đặt hàng
                  </button>
                </>
              )}
              {f.stage === 'lost' && extra.lost_reason && <span className="text-err small">Lý do: {extra.lost_reason}</span>}
            </div>
          )}
        </div>
        <div className="opp-acts">
          <div className="card-title">Hoạt động chăm sóc</div>
          <div className="act-new">
            <select className="inp" value={newAct.kind} onChange={(e) => setNewAct({ ...newAct, kind: e.target.value })}>
              {Object.entries(KINDS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </select>
            <input className="inp" placeholder="Nội dung…" value={newAct.subject} onChange={(e) => setNewAct({ ...newAct, subject: e.target.value })} onKeyDown={(e) => e.key === 'Enter' && addActivity()} />
            <input className="inp" type="datetime-local" value={newAct.due_at} onChange={(e) => setNewAct({ ...newAct, due_at: e.target.value })} title="Hẹn lúc" />
            <button className="btn btn-sm" disabled={!canEdit || !newAct.subject.trim()} onClick={addActivity}><Plus size={13} /> Thêm</button>
            <span className="act-owner"><Combo value={newAct.user_id} options={ownerOpts} onChange={(v) => setNewAct({ ...newAct, user_id: v })} allowClear placeholder="Người thực hiện: người phụ trách cơ hội" /></span>
          </div>
          <div className="act-list">
            {acts.map((a) => {
              const overdue = !a.done && a.due_at && new Date(a.due_at) < new Date();
              return (
                <div key={a.id} className={'act-item' + (a.done ? ' done' : '')}>
                  <button className={'act-check' + (a.done ? ' on' : '')} disabled={!canEdit} title={a.done ? 'Đánh dấu chưa xong' : 'Đánh dấu đã xong'}
                    onClick={() => action(() => post(`/crm/activities/${a.id}/done`), a.done ? 'Đã mở lại.' : 'Đã xong.')}><Check size={12} /></button>
                  <div className="grow">
                    <div><span className="badge">{KINDS[a.kind]}</span> {a.subject}{a.contact_name ? <span className="muted small"> · {a.contact_name}</span> : null}</div>
                    <div className={'small ' + (overdue ? 'text-err' : 'muted')}>
                      {a.due_at ? `Hẹn ${fmtDateTime(a.due_at)}` : `Tạo ${fmtDateTime(a.created_at)}`}{a.user_name ? ` · ${a.user_name}` : ''}{overdue ? ' · quá hạn' : ''}
                    </div>
                  </div>
                  {canEdit && <button className="icon-btn" title="Xoá" onClick={() => action(() => del(`/crm/activities/${a.id}`), 'Đã xoá.')}><Trash2 size={12} /></button>}
                </div>
              );
            })}
            {acts.length === 0 && <div className="muted small">Chưa có hoạt động. Thêm lịch gọi điện, gặp mặt để không bỏ sót khách.</div>}
          </div>
          {hist.length > 0 && (
            <div data-testid="opp-history" style={{ marginTop: 12 }}>
              <div className="card-title">Lịch sử giai đoạn</div>
              {hist.map((h, i) => (
                <div key={i} className="small" style={{ padding: '2px 0' }}>
                  {fmtDateTime(h.changed_at)} · {h.from_stage ? <>{h.from_name ?? h.from_stage} → </> : 'Tạo ở '}<b>{h.to_name ?? h.to_stage}</b>{h.user_name ? <span className="muted"> · {h.user_name}</span> : null}
                </div>
              ))}
            </div>
          )}
        </div>
      </div>
      {ctNew && <ContactDialog contact={null} partnerId={f.partner_id} onClose={() => setCtNew(false)}
        onSaved={(cid) => { setCtNew(false); setCtVersion((v) => v + 1); set({ contact_id: cid }); }} />}
    </Dialog>
  );
}

// ================================================================ Lịch hoạt động

export function ActivityScreen() {
  const [rows, setRows] = useState<Activity[]>([]);
  const [filter, setFilter] = useState({ done: 'false', mine: false });
  const [loading, setLoading] = useState(false);
  const [open, setOpen] = useState<number | null>(null);
  const canEdit = can('crm.edit');

  const load = async () => {
    setLoading(true);
    try {
      setRows(await get<Activity[]>('/crm/activities', { done: filter.done || null, mine: filter.mine || null }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [filter]);

  const toggle = async (a: Activity) => {
    try {
      await post(`/crm/activities/${a.id}/done`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  };

  const columns = useMemo<Column<Activity>[]>(() => [
    { key: 'done', title: 'Xong', width: 56, align: 'center', value: (r) => r.done,
      render: (r) => <button className={'act-check' + (r.done ? ' on' : '')} disabled={!canEdit} onClick={(e) => { e.stopPropagation(); toggle(r); }}><Check size={12} /></button> },
    { key: 'due_at', title: 'Hẹn lúc', width: 130, value: (r) => (r.due_at ? fmtDateTime(r.due_at) : ''), cellClass: (r) => (r.overdue ? 'text-err' : undefined) },
    { key: 'kind', title: 'Loại', width: 100, value: (r) => KINDS[r.kind] },
    { key: 'subject', title: 'Nội dung', width: 300 },
    { key: 'customer', title: 'Khách hàng', width: 220 },
    { key: 'opportunity_name', title: 'Cơ hội', width: 220, render: (r) => (r.opportunity_code ? <span className="link">{r.opportunity_code} – {r.opportunity_name}</span> : '') },
    { key: 'user_name', title: 'Người thực hiện', width: 140 },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [canEdit]);

  return (
    <div className="split">
      <div className="toolbar">
        <select className="inp tb-select" value={filter.done} onChange={(e) => setFilter({ ...filter, done: e.target.value })} aria-label="Trạng thái">
          <option value="false">Chưa xong</option>
          <option value="true">Đã xong</option>
          <option value="">Tất cả</option>
        </select>
        <label className="tb-field fld-check"><input type="checkbox" checked={filter.mine} onChange={(e) => setFilter({ ...filter, mine: e.target.checked })} /> Chỉ việc của tôi</label>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <button className="btn" disabled={!canEdit} title="Máy chủ tự gửi thư nhắc việc quá hạn định kỳ; bấm để gửi ngay"
          onClick={async () => {
            try {
              const r = await post<{ sent: number }>('/crm/reminders/run');
              toast(r.sent ? `Đã gửi ${r.sent} thư nhắc việc.` : 'Không có việc quá hạn nào cần nhắc (đã nhắc rồi hoặc người thực hiện chưa có email).');
            } catch (e) {
              toast(errorText(e), 'error');
            }
          }}><BellRing size={14} /> Gửi nhắc việc quá hạn</button>
        <span className="toolbar-sep" />
        <span className="muted small">Thêm hoạt động trong hồ sơ cơ hội (màn Cơ hội bán hàng). Việc quá hạn được nhắc qua email người thực hiện.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => r.opportunity_id && setOpen(r.opportunity_id)}
          rowClass={(r) => (r.overdue ? 'row-overdue' : undefined)} storageKey="crm-activities" exportName="Lich cham soc khach hang" emptyText="Không có việc nào" />
      </div>
      {open !== null && <OpportunityDialog id={open} onClose={() => setOpen(null)} onChanged={load} />}
    </div>
  );
}

// ================================================================ Tổng quan CRM

type Summary = {
  stages: { stage: string; count: number; value: number; weighted: number }[];
  won: number; lost: number; won_value: number; win_rate: number | null; overdue_activities: number; today_activities: number;
};

export function CrmOverviewScreen() {
  const [s, setS] = useState<Summary | null>(null);
  const [dur, setDur] = useState<{ stage: string; count: number; avg_days: number }[]>([]);
  const pipelines = usePipelines();
  const [pipeId, setPipeId] = useState<number | null>(null);
  useEffect(() => { if (pipeId === null && pipelines.length) setPipeId((pipelines.find((x) => x.is_default) ?? pipelines[0]).id); }, [pipelines, pipeId]);
  useEffect(() => {
    if (pipeId === null) return;
    get<Summary>('/crm/summary', { pipelineId: pipeId }).then(setS, (e) => toast(errorText(e), 'error'));
    get<typeof dur>('/crm/stage-durations', { pipeline_id: pipeId }).then(setDur, () => setDur([]));
  }, [pipeId]);
  if (!s) return <div className="page-pad muted">Đang tải…</div>;
  const pipe = pipelines.find((x) => x.id === pipeId);
  const opens = openStages(pipe);
  const by = (k: string) => s.stages.find((x) => x.stage === k) ?? { count: 0, value: 0, weighted: 0 };
  const pipeline = opens.reduce((a, x) => a + Number(by(x.code).value), 0);
  const weighted = opens.reduce((a, x) => a + Number(by(x.code).weighted), 0);
  const max = Math.max(1, ...opens.map((x) => Number(by(x.code).value)));
  return (
    <div className="page-pad crm-overview">
      {pipelines.filter((x) => x.is_active).length > 1 && (
        <div className="toolbar" style={{ padding: 0, marginBottom: 8 }}>
          <select className="inp tb-select" value={pipeId ?? ''} onChange={(e) => setPipeId(Number(e.target.value))} aria-label="Quy trình">
            {pipelines.filter((x) => x.is_active).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
          </select>
        </div>
      )}
      <div className="kpi-row">
        <div className="kpi"><div className="muted small">Cơ hội đang mở</div><b>{opens.reduce((a, x) => a + Number(by(x.code).count), 0)}</b><span className="muted small">{fmtMoney(pipeline)} đ</span></div>
        <div className="kpi"><div className="muted small">Doanh số quy đổi theo xác suất</div><b>{fmtMoney(weighted)}</b><span className="muted small">đồng</span></div>
        <div className="kpi"><div className="muted small">Tỷ lệ thành công 12 tháng</div><b>{s.win_rate === null ? '—' : `${s.win_rate}%`}</b><span className="muted small">{s.won} thành / {s.lost} không thành</span></div>
        <div className="kpi"><div className="muted small">Việc hôm nay / quá hạn</div><b>{s.today_activities} / <span className={s.overdue_activities ? 'text-err' : ''}>{s.overdue_activities}</span></b>
          <button className="link-btn pj-link small" onClick={() => drillTo('crm/activities', {})}>Xem lịch</button></div>
      </div>
      <div className="card">
        <div className="card-title">Phễu bán hàng (giá trị dự kiến theo giai đoạn){pipe ? ` — ${pipe.name}` : ''}</div>
        <div className="funnel">
          {opens.map((x) => {
            const v = by(x.code);
            const d = dur.find((y) => y.stage === x.code);
            return (
              <div key={x.code} className="funnel-row" title={`${x.name}: ${v.count} cơ hội, ${fmtMoney(v.value)} đ (quy đổi ${fmtMoney(v.weighted)} đ)`}>
                <span className="funnel-label">{x.name}</span>
                <span className="funnel-bar"><span className="stage-x" style={{ ...stStyle(x.color), width: `${(Number(v.value) / max) * 100}%` }} /></span>
                <span className="funnel-val">{fmtMoney(v.value)}</span>
                <span className="muted small funnel-n">{v.count} cơ hội{d ? ` · TB ${d.avg_days} ngày` : ''}</span>
              </div>
            );
          })}
        </div>
        <div className="muted small">TB … ngày: thời gian trung bình cơ hội nằm ở giai đoạn trước khi chuyển tiếp (12 tháng gần nhất) — giai đoạn lâu nhất là chỗ cần thúc đẩy.</div>
        <button className="link-btn pj-link" onClick={() => drillTo('crm/pipeline', {})}>Mở bảng cơ hội →</button>
      </div>
    </div>
  );
}
