import { useEffect, useMemo, useState } from 'react';
import { CheckCircle2, Clock, Lock, MessageSquare, Plus, RefreshCw, Save, Send, Settings2, Star } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { drillTo, takeDrill } from '../../lib/drill';
import { useCatalog } from '../../lib/catalog';
import { fmtDateTime } from '../../lib/format';
import { can, getSession, moduleOn } from '../../lib/session';
import { contactOptions, useContacts } from './CrmContactScreens';

/** Phiếu yêu cầu / khiếu nại có hạn xử lý (228). */
type Case = {
  id: number; code: string; partner_id: number | null; partner_code: string | null; customer: string | null; contact_id: number | null; contact_name: string | null;
  requester_name: string | null; requester_phone: string | null; requester_email: string | null; subject: string; description: string | null; category: string | null;
  priority: string; channel: string; status: string; owner_id: number | null; owner_name: string | null; received_at: string; first_response_due: string;
  resolve_due: string; first_responded_at: string | null; resolved_at: string | null; closed_at: string | null; resolution: string | null; satisfaction: number | null;
  satisfaction_note: string | null; response_state: string; resolve_state: string;
};
type Meta = {
  priorities: { code: string; label: string; first_response_hours: number; resolve_hours: number }[]; channels: { code: string; label: string }[];
  statuses: { code: string; label: string }[]; categories: string[];
};
type Ev = { id: number; kind: string; body: string | null; from_value: string | null; to_value: string | null; at: string; user_name: string | null };
type Summary = { open: number; response_breached: number; resolve_breached: number; resolved_30d: number; resolved_on_time_30d: number; satisfaction_90d: number | null };

const PRI_CLS: Record<string, string> = { urgent: 'badge-err', high: 'badge-warn', normal: 'badge-info', low: '' };
const ST_CLS: Record<string, string> = { new: 'badge-info', in_progress: 'badge-warn', waiting_customer: '', resolved: 'badge-ok', closed: 'badge-ok', cancelled: '' };
const SLA_LABEL: Record<string, string> = { done: 'Đúng hạn', late: 'Trễ hạn', breached: 'Quá hạn', due: 'Còn hạn' };
const SLA_CLS: Record<string, string> = { done: 'text-ok', late: 'text-err', breached: 'text-err', due: 'muted' };

export function useCaseMeta() {
  const [m, setM] = useState<Meta | null>(null);
  const load = () => get<Meta>('/crm/cases/meta').then(setM, (e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);
  return [m, load] as const;
}
function useOwnerOptions() {
  const [o, setO] = useState<{ id: number; username: string; full_name: string }[]>([]);
  useEffect(() => { get<typeof o>('/crm/owners').then(setO, () => setO([])); }, []);
  return useMemo<ComboOption[]>(() => o.map((u) => ({ value: String(u.id), code: u.username, label: u.full_name })), [o]);
}
const label = (m: Meta | null, k: 'priorities' | 'channels' | 'statuses', code: string) => m?.[k].find((x) => x.code === code)?.label ?? code;

export function CasesScreen() {
  const [meta, reloadMeta] = useCaseMeta();
  const [rows, setRows] = useState<Case[]>([]);
  const [sum, setSum] = useState<Summary | null>(null);
  const [status, setStatus] = useState('open');
  const [priority, setPriority] = useState('');
  const [breached, setBreached] = useState(false);
  const [q, setQ] = useState('');
  const [loading, setLoading] = useState(false);
  // Mở thẳng một phiếu (từ thẻ đề xuất của trợ lý AI).
  const [open, setOpen] = useState<number | 'new' | null>(() => takeDrill<{ case_id: number }>('crm/cases')?.case_id ?? null);
  const [slaOpen, setSlaOpen] = useState(false);
  const load = async () => {
    setLoading(true);
    try {
      setRows(await get<Case[]>('/crm/cases', { status: status || null, priority: priority || null, breached: breached || null, q: q || null }));
      setSum(await get<Summary>('/crm/cases/summary'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, [status, priority, breached]);   // eslint-disable-line react-hooks/exhaustive-deps
  const columns = useMemo<Column<Case>[]>(() => [
    { key: 'code', title: 'Mã', width: 100, render: (r) => <span className="link">{r.code}</span> },
    { key: 'priority', title: 'Ưu tiên', width: 100, value: (r) => label(meta, 'priorities', r.priority), render: (r) => <span className={'badge ' + PRI_CLS[r.priority]}>{label(meta, 'priorities', r.priority)}</span> },
    { key: 'subject', title: 'Tiêu đề', width: 260 },
    { key: 'customer', title: 'Khách', width: 200 },
    { key: 'category', title: 'Phân loại', width: 130 },
    { key: 'status', title: 'Trạng thái', width: 120, value: (r) => label(meta, 'statuses', r.status), render: (r) => <span className={'badge ' + ST_CLS[r.status]}>{label(meta, 'statuses', r.status)}</span> },
    { key: 'response_state', title: 'Phản hồi', width: 96, value: (r) => SLA_LABEL[r.response_state], cellClass: (r) => SLA_CLS[r.response_state] },
    { key: 'resolve_due', title: 'Hạn giải quyết', width: 130, value: (r) => fmtDateTime(r.resolve_due), cellClass: (r) => SLA_CLS[r.resolve_state] },
    { key: 'owner_name', title: 'Người xử lý', width: 130 },
    { key: 'received_at', title: 'Tiếp nhận', width: 130, value: (r) => fmtDateTime(r.received_at) },
    { key: 'satisfaction', title: 'Hài lòng', width: 80, align: 'center', value: (r) => (r.satisfaction ? '★'.repeat(r.satisfaction) : '') },
  ], [meta]);
  return (
    <div className="split">
      {sum && (
        <div className="kpi-row" style={{ padding: '8px 12px 0' }} data-testid="case-kpi">
          <div className="kpi"><div className="muted small">Đang mở</div><b>{sum.open}</b></div>
          <div className="kpi"><div className="muted small">Quá hạn phản hồi / giải quyết</div><b className={sum.response_breached + sum.resolve_breached ? 'text-err' : ''}>{sum.response_breached} / {sum.resolve_breached}</b></div>
          <div className="kpi"><div className="muted small">Giải quyết đúng hạn (30 ngày)</div><b>{sum.resolved_30d ? `${Math.round((sum.resolved_on_time_30d * 100) / sum.resolved_30d)}%` : '—'}</b><span className="muted small"> ({sum.resolved_on_time_30d}/{sum.resolved_30d} phiếu)</span></div>
          <div className="kpi"><div className="muted small">Hài lòng TB (90 ngày)</div><b>{sum.satisfaction_90d ?? '—'}</b><span className="muted small">/ 5</span></div>
        </div>
      )}
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!can('crm.edit')} onClick={() => setOpen('new')} data-testid="case-add"><Plus size={15} /> Phiếu mới</button>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} data-testid="case-status-filter" aria-label="Trạng thái">
          <option value="open">Đang mở</option>
          {meta?.statuses.map((s) => <option key={s.code} value={s.code}>{s.label}</option>)}
          <option value="">Tất cả</option>
        </select>
        <select className="inp tb-select" value={priority} onChange={(e) => setPriority(e.target.value)} aria-label="Ưu tiên">
          <option value="">Mọi mức ưu tiên</option>
          {meta?.priorities.map((s) => <option key={s.code} value={s.code}>{s.label}</option>)}
        </select>
        <label className="tb-field fld-check"><input type="checkbox" checked={breached} onChange={(e) => setBreached(e.target.checked)} data-testid="case-breached" /> Chỉ phiếu quá hạn</label>
        <input className="inp w-220" placeholder="Tìm mã, tiêu đề, khách…" value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && load()} />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        {can('sys.admin') && <button className="btn" onClick={() => setSlaOpen(true)} data-testid="sla-open"><Settings2 size={14} /> Chính sách SLA</button>}
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r.id)}
          rowClass={(r) => (r.resolve_state === 'breached' || r.response_state === 'breached' ? 'row-overdue' : undefined)}
          storageKey="crm-cases" exportName="Phieu yeu cau" emptyText="Không có phiếu" />
      </div>
      {open !== null && meta && <CaseDialog id={open === 'new' ? null : open} meta={meta} onClose={() => setOpen(null)} onChanged={load} />}
      {slaOpen && meta && <SlaDialog meta={meta} onClose={() => setSlaOpen(false)} onSaved={() => { setSlaOpen(false); reloadMeta(); }} />}
    </div>
  );
}

type Form = {
  code: string; partner_id: number | null; contact_id: number | null; requester_name: string; requester_phone: string; requester_email: string; subject: string;
  description: string; category: string; priority: string; channel: string; owner_id: number | null;
};
const EMPTY: Form = { code: '', partner_id: null, contact_id: null, requester_name: '', requester_phone: '', requester_email: '', subject: '', description: '', category: '',
  priority: 'normal', channel: 'phone', owner_id: null };

export function CaseDialog({ id, meta, partnerId, onClose, onChanged }: { id: number | null; meta: Meta; partnerId?: number; onClose: () => void; onChanged: () => void }) {
  const [curId, setCurId] = useState(id);
  const [f, setF] = useState<Form>({ ...EMPTY, partner_id: partnerId ?? null });
  const [c, setC] = useState<Case | null>(null);
  const [events, setEvents] = useState<Ev[]>([]);
  const [msg, setMsg] = useState('');
  const [internal, setInternal] = useState(false);
  const [err, setErr] = useState('');
  const partners = useCatalog('partners');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const contacts = useContacts(f.partner_id);
  const ownerOpts = useOwnerOptions();
  const canEdit = can('crm.edit');
  const done = c?.status === 'closed' || c?.status === 'cancelled';
  const load = async (cid: number) => {
    try {
      const d = await get<{ case: Case; events: Ev[] }>(`/crm/cases/${cid}`);
      const x = d.case;
      setC(x);
      setEvents(d.events);
      setF({ code: x.code, partner_id: x.partner_id, contact_id: x.contact_id, requester_name: x.requester_name ?? '', requester_phone: x.requester_phone ?? '',
        requester_email: x.requester_email ?? '', subject: x.subject, description: x.description ?? '', category: x.category ?? '', priority: x.priority, channel: x.channel,
        owner_id: x.owner_id });
    } catch (e) {
      setErr(errorText(e));
    }
  };
  useEffect(() => {
    if (curId !== null) load(curId);
    else {
      get<{ code: string }>('/crm/cases/next-code').then((r) => setF((x) => ({ ...x, code: r.code })), () => undefined);
      const me = getSession()?.user;
      if (me) setF((x) => ({ ...x, owner_id: me.id }));
    }
  }, []);   // eslint-disable-line react-hooks/exhaustive-deps
  const set = (p: Partial<Form>) => setF({ ...f, ...p });
  const nz = (s: string) => (s.trim() ? s.trim() : null);
  async function save() {
    setErr('');
    try {
      const body = { ...f, code: nz(f.code), requester_name: nz(f.requester_name), requester_phone: nz(f.requester_phone), requester_email: nz(f.requester_email),
        description: nz(f.description), category: nz(f.category) };
      const r = curId === null ? await post<{ id: number }>('/crm/cases', body) : await put<{ id: number }>(`/crm/cases/${curId}`, body);
      toast('Đã lưu phiếu.');
      setCurId(r.id);
      await load(r.id);
      onChanged();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function act(fn: () => Promise<unknown>, okMsg: string) {
    try { await fn(); toast(okMsg); if (curId) await load(curId); onChanged(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const status = (to: string, ask?: string) => {
    let note: string | null = null;
    if (ask) { note = window.prompt(ask); if (!note?.trim()) return; }
    act(() => post(`/crm/cases/${curId}/status`, { status: to, note }), 'Đã cập nhật trạng thái.');
  };
  const pri = meta.priorities.find((p) => p.code === f.priority);
  return (
    <Dialog title={curId === null ? 'Phiếu yêu cầu mới' : `${f.code} — ${f.subject}`} onClose={onClose} width={1040}
      footer={<>{err ? <div className="form-error grow" data-testid="case-error">{err}</div> : <span className="grow" />}
        {c && moduleOn('quality') && can('qc.edit') && <button className="btn" onClick={() => drillTo('inventory/ncr', { prefill: { caseId: c.id } })} data-testid="case-ncr" title="Lỗi sản phẩm: ghi nguyên nhân, việc khắc phục">Lập phiếu không phù hợp</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={!canEdit || done} onClick={save} data-testid="case-save"><Save size={14} /> Lưu</button></>}>
      <div className="opp-layout">
        <div>
          {c && (
            <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'center', marginBottom: 8 }} data-testid="case-sla">
              <span className={'badge ' + ST_CLS[c.status]} data-testid="case-status">{label(meta, 'statuses', c.status)}</span>
              <span className={'small ' + SLA_CLS[c.response_state]}><Clock size={12} /> Phản hồi: {SLA_LABEL[c.response_state]} (hạn {fmtDateTime(c.first_response_due)})</span>
              <span className={'small ' + SLA_CLS[c.resolve_state]}><CheckCircle2 size={12} /> Giải quyết: {SLA_LABEL[c.resolve_state]} (hạn {fmtDateTime(c.resolve_due)})</span>
            </div>
          )}
          <div className="form-grid">
            <label className="fld">Mã<input className="inp" value={f.code} disabled={curId !== null} onChange={(e) => set({ code: e.target.value })} /></label>
            <label className="fld span2">Tiêu đề *<input className="inp" value={f.subject} disabled={done} data-testid="case-subject" onChange={(e) => set({ subject: e.target.value })} /></label>
            <label className="fld span2" data-testid="case-partner">Khách hàng
              <Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} onChange={(v) => set({ partner_id: v ? Number(v) : null, contact_id: null })} allowClear placeholder="Khách lẻ: nhập tên bên dưới" /></label>
            <label className="fld">Người liên hệ
              <Combo value={f.contact_id ? String(f.contact_id) : null} options={contactOptions(contacts)} onChange={(v) => set({ contact_id: v ? Number(v) : null })} allowClear placeholder="—" /></label>
            {!f.partner_id && <>
              <label className="fld">Người yêu cầu<input className="inp" value={f.requester_name} data-testid="case-req-name" onChange={(e) => set({ requester_name: e.target.value })} /></label>
              <label className="fld">Điện thoại<input className="inp" value={f.requester_phone} onChange={(e) => set({ requester_phone: e.target.value })} /></label>
              <label className="fld">Email<input className="inp" value={f.requester_email} onChange={(e) => set({ requester_email: e.target.value })} /></label>
            </>}
            <label className="fld">Phân loại<input className="inp" list="case-cats" value={f.category} disabled={done} data-testid="case-category" onChange={(e) => set({ category: e.target.value })} /></label>
            <label className="fld">Mức ưu tiên
              <select className="inp" value={f.priority} disabled={done} data-testid="case-priority" onChange={(e) => set({ priority: e.target.value })}>
                {meta.priorities.map((p) => <option key={p.code} value={p.code}>{p.label}</option>)}
              </select></label>
            <label className="fld">Kênh tiếp nhận
              <select className="inp" value={f.channel} disabled={done} onChange={(e) => set({ channel: e.target.value })}>
                {meta.channels.map((p) => <option key={p.code} value={p.code}>{p.label}</option>)}
              </select></label>
            <label className="fld span2">Người xử lý
              <Combo value={f.owner_id ? String(f.owner_id) : null} options={ownerOpts} onChange={(v) => set({ owner_id: v ? Number(v) : null })} placeholder="Người tạo" /></label>
            <label className="fld span3">Nội dung<textarea className="inp" rows={3} value={f.description} disabled={done} onChange={(e) => set({ description: e.target.value })} /></label>
          </div>
          <datalist id="case-cats">{meta.categories.map((x) => <option key={x} value={x} />)}</datalist>
          {curId === null && pri && <div className="muted small">Hạn theo chính sách: phản hồi trong {pri.first_response_hours} giờ, giải quyết trong {pri.resolve_hours} giờ kể từ khi tiếp nhận.</div>}
          {c && canEdit && (
            <div className="opp-actions">
              {c.status === 'new' && <button className="btn btn-sm" onClick={() => status('in_progress')} data-testid="case-start">Nhận xử lý</button>}
              {(c.status === 'new' || c.status === 'in_progress') && <button className="btn btn-sm" onClick={() => status('waiting_customer')}>Chờ khách</button>}
              {c.status === 'waiting_customer' && <button className="btn btn-sm" onClick={() => status('in_progress')}>Tiếp tục xử lý</button>}
              {['new', 'in_progress', 'waiting_customer'].includes(c.status) && <>
                <button className="btn btn-sm btn-primary" onClick={() => status('resolved', 'Cách giải quyết:')} data-testid="case-resolve"><CheckCircle2 size={13} /> Đã giải quyết</button>
                <button className="btn btn-sm" onClick={() => status('cancelled', 'Lý do huỷ phiếu:')}>Huỷ phiếu</button></>}
              {c.status === 'resolved' && <>
                <button className="btn btn-sm btn-primary" onClick={() => status('closed')} data-testid="case-close"><Lock size={13} /> Đóng phiếu</button>
                <button className="btn btn-sm" onClick={() => status('in_progress')}>Mở lại</button></>}
              {(c.status === 'resolved' || c.status === 'closed') && (
                <span className="small" data-testid="case-stars">Hài lòng: {[1, 2, 3, 4, 5].map((n) => (
                  <button key={n} className="icon-btn" title={`${n}/5`} data-testid={`case-star-${n}`} onClick={() => act(() => post(`/crm/cases/${curId}/satisfaction`, { score: n, note: null }), 'Đã ghi mức hài lòng.')}>
                    <Star size={14} fill={c.satisfaction && n <= c.satisfaction ? 'currentColor' : 'none'} /></button>))}</span>
              )}
            </div>
          )}
          {c?.resolution && <div className="small" style={{ marginTop: 6 }}><b>Cách giải quyết:</b> {c.resolution}</div>}
        </div>
        <div className="opp-acts">
          <div className="card-title"><MessageSquare size={14} /> Trao đổi và lịch sử</div>
          {c && !done && canEdit && (
            <div className="act-new" style={{ gridTemplateColumns: '1fr auto' }}>
              <textarea className="inp" rows={2} placeholder={internal ? 'Ghi chú nội bộ (khách không thấy)…' : 'Nội dung trả lời / trao đổi với khách…'} value={msg} data-testid="case-msg"
                onChange={(e) => setMsg(e.target.value)} />
              <button className="btn btn-sm" disabled={!msg.trim()} data-testid="case-send"
                onClick={() => act(async () => { await post(`/crm/cases/${curId}/comment`, { body: msg, internal }); setMsg(''); }, internal ? 'Đã ghi chú.' : 'Đã ghi trao đổi.')}><Send size={13} /> Ghi</button>
              <label className="fld-check small"><input type="checkbox" checked={internal} onChange={(e) => setInternal(e.target.checked)} data-testid="case-internal" /> Ghi chú nội bộ</label>
            </div>
          )}
          <div className="act-list" data-testid="case-events">
            {events.map((e) => (
              <div key={e.id} className="act-item">
                <div className="grow">
                  <div className="small muted">{fmtDateTime(e.at)}{e.user_name ? ` · ${e.user_name}` : ''}</div>
                  {e.kind === 'status' && <div className="small">Trạng thái: {e.from_value ? `${label(meta, 'statuses', e.from_value)} → ` : ''}<b>{label(meta, 'statuses', e.to_value ?? '')}</b>{e.body ? ` — ${e.body}` : ''}</div>}
                  {e.kind === 'assign' && <div className="small">Đổi người xử lý</div>}
                  {(e.kind === 'reply' || e.kind === 'note') && <div><span className={'badge ' + (e.kind === 'note' ? '' : 'badge-info')}>{e.kind === 'note' ? 'Nội bộ' : 'Trao đổi với khách'}</span> {e.body}</div>}
                </div>
              </div>
            ))}
            {curId === null && <div className="muted small">Lưu phiếu để ghi trao đổi.</div>}
          </div>
        </div>
      </div>
    </Dialog>
  );
}

function SlaDialog({ meta, onClose, onSaved }: { meta: Meta; onClose: () => void; onSaved: () => void }) {
  const [rows, setRows] = useState(meta.priorities.map((p) => ({ priority: p.code, label: p.label, first_response_hours: p.first_response_hours, resolve_hours: p.resolve_hours })));
  async function save() {
    try {
      await put('/crm/cases/sla', rows.map(({ priority, first_response_hours, resolve_hours }) => ({ priority, first_response_hours, resolve_hours })));
      toast('Đã lưu chính sách SLA (áp cho phiếu tiếp nhận từ nay).');
      onSaved();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <Dialog title="Chính sách SLA theo mức ưu tiên" onClose={onClose} width={560}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save} data-testid="sla-save"><Save size={14} /> Lưu</button></>}>
      <table className="mini-table" data-testid="sla-table">
        <thead><tr><th>Mức ưu tiên</th><th className="num">Phản hồi trong (giờ)</th><th className="num">Giải quyết trong (giờ)</th></tr></thead>
        <tbody>
          {rows.map((r, i) => (
            <tr key={r.priority}>
              <td>{r.label}</td>
              <td><input className="inp num" type="number" min={1} value={r.first_response_hours} data-testid={`sla-resp-${r.priority}`}
                onChange={(e) => setRows(rows.map((x, j) => (j === i ? { ...x, first_response_hours: Number(e.target.value) } : x)))} /></td>
              <td><input className="inp num" type="number" min={1} value={r.resolve_hours} data-testid={`sla-res-${r.priority}`}
                onChange={(e) => setRows(rows.map((x, j) => (j === i ? { ...x, resolve_hours: Number(e.target.value) } : x)))} /></td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="muted small" style={{ marginTop: 8 }}>Giờ lịch tính từ lúc tiếp nhận (không trừ ngoài giờ / ngày nghỉ, không tạm dừng khi chờ khách). Hạn của phiếu chốt lúc tiếp nhận — đổi chính sách không dời hạn phiếu cũ.</div>
    </Dialog>
  );
}
