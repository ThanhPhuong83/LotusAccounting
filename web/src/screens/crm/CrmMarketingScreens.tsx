import { useEffect, useMemo, useState } from 'react';
import { Ban, ListChecks, Pause, Play, Plus, RefreshCw, Save, Send } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDateTime } from '../../lib/format';
import { can } from '../../lib/session';
import { SEG, type Segment } from './CrmExtraScreens';

/** Chiến dịch email / SMS quảng cáo và đồng ý nhận quảng cáo (232) — mặc định theo Nghị định 91/2020/NĐ-CP. */
type Settings = {
  label: string; sms_from_hour: number; sms_to_hour: number; max_sms_per_day: number; max_email_per_day: number; sender_name: string | null; sender_phone: string | null;
  sender_email: string | null; sender_address: string | null; sender_website: string | null; sms_optout_text: string | null; legal_basis: string;
};
type Meta = {
  settings: Settings; sms_sender: string | null; public_url_set: boolean; opt_in_methods: Record<string, string>; opt_out_methods: Record<string, string>;
  problems: { email: string[]; sms: string[] };
};
type Campaign = {
  id: number; code: string; name: string; channel: 'email' | 'sms'; subject: string | null; status: string; last_error: string | null; started_at: string | null;
  finished_at: string | null; created_at: string; created_by_name: string | null; total: number; sent: number; pending: number; skipped: number; failed: number;
};
type Recipient = { id: number; address: string; name: string | null; partner_code: string | null; partner_name: string | null; status: string; reason: string | null; sent_at: string | null; consent: string };
type Consent = {
  id: number; channel: string; address: string; status: string; method: string; evidence: string | null; partner_code: string | null; partner_name: string | null;
  contact_name: string | null; updated_by_name: string | null; updated_at: string;
};
type Audience = { contacts: boolean; partners: boolean; leads: boolean; partner_group_id: number | null; segment: Segment | null };

const CH: Record<string, string> = { email: 'Email', sms: 'SMS' };
const ST: Record<string, string> = { draft: 'Nháp', sending: 'Đang gửi', paused: 'Tạm dừng', done: 'Đã gửi xong', cancelled: 'Đã huỷ' };
const RST: Record<string, string> = { pending: 'Chờ gửi', sent: 'Đã gửi', failed: 'Lỗi', skipped: 'Bỏ qua' };
const CONSENT: Record<string, string> = { opt_in: 'Đồng ý', opt_out: 'Từ chối', none: 'Chưa có' };
const canRun = () => can('crm.edit') && can('crm.all');

function useMeta() {
  const [m, setM] = useState<Meta | null>(null);
  const load = () => get<Meta>('/crm/marketing/settings').then(setM, (e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);
  return [m, load] as const;
}

export function CampaignsScreen() {
  const [tab, setTab] = useState<'campaigns' | 'consents' | 'settings'>('campaigns');
  const [meta, reloadMeta] = useMeta();
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg">
          <button className={tab === 'campaigns' ? 'on' : ''} onClick={() => setTab('campaigns')} data-testid="mk-tab-campaigns">Chiến dịch</button>
          <button className={tab === 'consents' ? 'on' : ''} onClick={() => setTab('consents')} data-testid="mk-tab-consents">Đồng ý nhận quảng cáo</button>
          <button className={tab === 'settings' ? 'on' : ''} onClick={() => setTab('settings')} data-testid="mk-tab-settings">Cấu hình quảng cáo</button>
        </div>
        {meta && <span className="muted small">Căn cứ: {meta.settings.legal_basis}. Chỉ gửi cho người đã đồng ý trước; nhãn {meta.settings.label}, phần từ chối tự thêm khi gửi.</span>}
      </div>
      {meta && tab === 'campaigns' && <CampaignsTab meta={meta} />}
      {meta && tab === 'consents' && <ConsentsTab meta={meta} />}
      {meta && tab === 'settings' && <SettingsTab meta={meta} onSaved={reloadMeta} />}
    </div>
  );
}

function CampaignsTab({ meta }: { meta: Meta }) {
  const [rows, setRows] = useState<Campaign[]>([]);
  const [open, setOpen] = useState<number | 'new' | null>(null);
  const [loading, setLoading] = useState(false);
  const load = async () => {
    setLoading(true);
    try { setRows(await get<Campaign[]>('/crm/marketing/campaigns')); } catch (e) { toast(errorText(e), 'error'); } finally { setLoading(false); }
  };
  useEffect(() => { load(); }, []);
  const runNow = async () => {
    try { const r = await post<{ sent: number }>('/crm/marketing/campaigns/run', {}); toast(`Đã gửi ${r.sent} tin / thư.`); load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const columns = useMemo<Column<Campaign>[]>(() => [
    { key: 'code', title: 'Mã', width: 110, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Chiến dịch', width: 240 },
    { key: 'channel', title: 'Kênh', width: 70, value: (r) => CH[r.channel] },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => ST[r.status] ?? r.status },
    { key: 'total', title: 'Người nhận', type: 'number', width: 90 },
    { key: 'sent', title: 'Đã gửi', type: 'number', width: 80 },
    { key: 'pending', title: 'Chờ', type: 'number', width: 70 },
    { key: 'skipped', title: 'Bỏ qua', type: 'number', width: 80 },
    { key: 'failed', title: 'Lỗi', type: 'number', width: 60 },
    { key: 'started_at', title: 'Bắt đầu gửi', width: 130, value: (r) => fmtDateTime(r.started_at) },
    { key: 'last_error', title: 'Ghi chú', width: 260 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canRun()} onClick={() => setOpen('new')} data-testid="cp-add"><Plus size={15} /> Chiến dịch mới</button>
        <button className="btn" disabled={!canRun()} onClick={runNow} data-testid="cp-run"><Send size={14} /> Gửi lượt ngay</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="muted small">Phần mềm gửi theo lượt mỗi phút; SMS chỉ gửi {meta.settings.sms_from_hour}–{meta.settings.sms_to_hour} giờ; mỗi người nhận tối đa {meta.settings.max_sms_per_day} SMS / {meta.settings.max_email_per_day} thư trong 24 giờ.</span>
      </div>
      <div className="split-fill" data-testid="cp-grid">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r.id)} storageKey="crm-campaigns" exportName="Chien dich" emptyText="Chưa có chiến dịch" />
      </div>
      {open !== null && <CampaignDialog id={open === 'new' ? null : open} meta={meta} onClose={() => { setOpen(null); load(); }} />}
    </>
  );
}

function CampaignDialog({ id, meta, onClose }: { id: number | null; meta: Meta; onClose: () => void }) {
  const [curId, setCurId] = useState(id);
  const [f, setF] = useState({ code: '', name: '', channel: 'email' as 'email' | 'sms', subject: '', body: '' });
  const [aud, setAud] = useState<Audience>({ contacts: true, partners: false, leads: false, partner_group_id: null, segment: null });
  const [status, setStatus] = useState('draft');
  const [lastError, setLastError] = useState<string | null>(null);
  const [rcp, setRcp] = useState<Recipient[]>([]);
  const [groups, setGroups] = useState<{ id: number; code: string; name: string }[]>([]);
  const [err, setErr] = useState('');
  useEffect(() => { get<typeof groups>('/partner-groups').then(setGroups, () => setGroups([])); }, []);
  const load = async (cid: number) => {
    try {
      const d = await get<{ campaign: Campaign & { body: string }; audience: Audience; recipients: Recipient[] }>(`/crm/marketing/campaigns/${cid}`);
      setF({ code: d.campaign.code, name: d.campaign.name, channel: d.campaign.channel, subject: d.campaign.subject ?? '', body: d.campaign.body });
      setAud({ contacts: !!d.audience.contacts, partners: !!d.audience.partners, leads: !!d.audience.leads, partner_group_id: d.audience.partner_group_id ?? null, segment: d.audience.segment ?? null });
      setStatus(d.campaign.status); setLastError(d.campaign.last_error); setRcp(d.recipients);
    } catch (e) { setErr(errorText(e)); }
  };
  useEffect(() => { if (curId) load(curId); }, []);   // eslint-disable-line react-hooks/exhaustive-deps
  const draft = status === 'draft';
  const ro = !canRun() || !draft;
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p });
  async function save(): Promise<number | null> {
    setErr('');
    try {
      const body = { code: f.code.trim() || null, name: f.name, channel: f.channel, subject: f.channel === 'email' ? f.subject : null, body: f.body, audience: aud };
      const r = curId === null ? await post<{ id: number }>('/crm/marketing/campaigns', body) : await put<{ id: number }>(`/crm/marketing/campaigns/${curId}`, body);
      setCurId(r.id); await load(r.id); toast('Đã lưu chiến dịch.');
      return r.id;
    } catch (e) { setErr(errorText(e)); return null; }
  }
  async function prepare() {
    const cid = await save(); if (!cid) return;
    try {
      const r = await post<{ total: number; opt_in: number; opt_out: number; no_consent: number; invalid: number }>(`/crm/marketing/campaigns/${cid}/prepare`, {});
      toast(`${r.total} người nhận: ${r.opt_in} đã đồng ý, ${r.no_consent} chưa có đồng ý, ${r.opt_out} đã từ chối` + (r.invalid ? `; ${r.invalid} địa chỉ không hợp lệ bị bỏ` : '') + '. Chỉ gửi cho người đã đồng ý.');
      load(cid);
    } catch (e) { setErr(errorText(e)); }
  }
  async function act(path: string, ask?: string) {
    if (!curId) return;
    if (ask && !(await confirmDialog(ask, { okText: 'Đồng ý' }))) return;
    try { await post(`/crm/marketing/campaigns/${curId}/${path}`, {}); toast('Đã cập nhật.'); load(curId); } catch (e) { setErr(errorText(e)); }
  }
  const problems = meta.problems[f.channel];
  const optIn = rcp.filter((r) => r.consent === 'opt_in').length;
  const rcols = useMemo<Column<Recipient>[]>(() => [
    { key: 'address', title: 'Địa chỉ', width: 200 },
    { key: 'name', title: 'Tên', width: 160 },
    { key: 'partner_name', title: 'Khách', width: 180, value: (r) => (r.partner_code ? `${r.partner_code} — ${r.partner_name}` : '') },
    { key: 'consent', title: 'Đồng ý', width: 90, value: (r) => CONSENT[r.consent] ?? r.consent, cellClass: (r) => (r.consent === 'opt_in' ? 'text-ok' : r.consent === 'opt_out' ? 'text-err' : 'muted') },
    { key: 'status', title: 'Trạng thái', width: 90, value: (r) => RST[r.status] ?? r.status },
    { key: 'reason', title: 'Lý do', width: 260 },
    { key: 'sent_at', title: 'Gửi lúc', width: 130, value: (r) => fmtDateTime(r.sent_at) },
  ], []);
  return (
    <Dialog title={curId ? `${f.code} — ${f.name}` : 'Chiến dịch mới'} onClose={onClose} width={1100}
      footer={<>{err ? <div className="form-error grow" data-testid="cp-error">{err}</div> : <span className="grow" />}
        {curId && canRun() && ['draft', 'sending', 'paused'].includes(status) && <button className="btn btn-danger" onClick={() => act('cancel', 'Huỷ chiến dịch? Người nhận chưa gửi sẽ không được gửi nữa.')}><Ban size={14} /> Huỷ</button>}
        {curId && canRun() && status === 'sending' && <button className="btn" onClick={() => act('pause')} data-testid="cp-pause"><Pause size={14} /> Tạm dừng</button>}
        {draft && canRun() && <button className="btn" onClick={prepare} data-testid="cp-prepare"><ListChecks size={14} /> Lập danh sách người nhận</button>}
        {curId && canRun() && (draft || status === 'paused') && <button className="btn" onClick={() => act('start', `Bắt đầu gửi tới ${optIn} người đã đồng ý nhận quảng cáo?`)} data-testid="cp-start"><Play size={14} /> Gửi</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={ro} onClick={save} data-testid="cp-save"><Save size={14} /> Lưu</button></>}>
      {problems.length > 0 && <div className="form-error" style={{ marginBottom: 8 }} data-testid="cp-problems">Chưa gửi được {CH[f.channel]}: {problems.join(' ')}</div>}
      {lastError && <div className="form-error" style={{ marginBottom: 8 }}>{lastError}</div>}
      <div className="form-grid">
        <label className="fld">Mã<input className="inp" value={f.code} disabled={curId !== null} placeholder="Tự đánh" onChange={(e) => set({ code: e.target.value })} /></label>
        <label className="fld span2">Tên chiến dịch *<input className="inp" value={f.name} disabled={ro} onChange={(e) => set({ name: e.target.value })} data-testid="cp-name" /></label>
        <label className="fld">Kênh
          <select className="inp" value={f.channel} disabled={ro || curId !== null} onChange={(e) => set({ channel: e.target.value as 'email' | 'sms' })} data-testid="cp-channel">
            <option value="email">Email</option><option value="sms">SMS</option>
          </select></label>
        {f.channel === 'email' && <label className="fld span3">Chủ đề thư * <span className="muted small">(nhãn {meta.settings.label} tự thêm ở đầu)</span>
          <input className="inp" value={f.subject} disabled={ro} onChange={(e) => set({ subject: e.target.value })} data-testid="cp-subject" /></label>}
        <label className="fld span3">Nội dung * <span className="muted small">— biến {'{ten}'} (tên người nhận), {'{khach}'} (khách hàng).
          {f.channel === 'sms' ? ` Khi gửi: "${meta.settings.label} " + nội dung + " ${meta.settings.sms_optout_text ?? '(hướng dẫn từ chối)'}".` : ' Khi gửi: thêm thông tin người quảng cáo và phần từ chối ở cuối thư.'}</span>
          <textarea className="inp" rows={f.channel === 'sms' ? 3 : 7} value={f.body} disabled={ro} onChange={(e) => set({ body: e.target.value })} data-testid="cp-body" />
          {f.channel === 'sms' && <span className="muted small">{f.body.length}/320 ký tự</span>}</label>
        <div className="fld span3"><span>Người nhận</span>
          <div style={{ display: 'flex', gap: 14, flexWrap: 'wrap', alignItems: 'center' }}>
            <label className="fld-check"><input type="checkbox" checked={aud.contacts} disabled={ro} onChange={(e) => setAud({ ...aud, contacts: e.target.checked })} data-testid="cp-src-contacts" /> Người liên hệ của khách</label>
            <label className="fld-check"><input type="checkbox" checked={aud.partners} disabled={ro} onChange={(e) => setAud({ ...aud, partners: e.target.checked })} data-testid="cp-src-partners" /> Khách hàng (email / điện thoại trên danh mục)</label>
            <label className="fld-check"><input type="checkbox" checked={aud.leads} disabled={ro} onChange={(e) => setAud({ ...aud, leads: e.target.checked })} /> Khách tiềm năng (khi không lọc nhóm / hạng)</label>
            <select className="inp tb-select" value={aud.partner_group_id ?? ''} disabled={ro} onChange={(e) => setAud({ ...aud, partner_group_id: e.target.value ? Number(e.target.value) : null })} aria-label="Nhóm khách">
              <option value="">Mọi nhóm khách</option>{groups.map((g) => <option key={g.id} value={g.id}>{g.code} — {g.name}</option>)}
            </select>
            <select className="inp tb-select" value={aud.segment ?? ''} disabled={ro} onChange={(e) => setAud({ ...aud, segment: (e.target.value || null) as Segment | null })} aria-label="Hạng khách">
              <option value="">Mọi hạng khách</option>{(Object.keys(SEG) as Segment[]).map((k) => <option key={k} value={k}>{SEG[k].label}</option>)}
            </select>
          </div></div>
      </div>
      {curId && (
        <div style={{ height: 260, marginTop: 10 }} data-testid="cp-recipients">
          <div className="small muted" style={{ marginBottom: 4 }}>{rcp.length} người nhận — {optIn} đã đồng ý; người chưa đồng ý / đã từ chối sẽ bị bỏ qua khi gửi.</div>
          <DataGrid rows={rcp} columns={rcols} rowKey={(r) => r.id} storageKey="crm-campaign-rcp" exportName={`Nguoi nhan ${f.code}`} emptyText="Chưa lập danh sách" />
        </div>
      )}
    </Dialog>
  );
}

function ConsentsTab({ meta }: { meta: Meta }) {
  const [rows, setRows] = useState<Consent[]>([]);
  const [channel, setChannel] = useState('');
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const [add, setAdd] = useState(false);
  const [hist, setHist] = useState<Consent | null>(null);
  const load = async () => {
    try { setRows(await get<Consent[]>(`/crm/marketing/consents?channel=${channel}&status=${status}&q=${encodeURIComponent(q)}`)); } catch (e) { toast(errorText(e), 'error'); }
  };
  useEffect(() => { load(); }, [channel, status]);   // eslint-disable-line react-hooks/exhaustive-deps
  const method = (r: Consent) => (r.status === 'opt_in' ? meta.opt_in_methods : meta.opt_out_methods)[r.method] ?? r.method;
  const columns = useMemo<Column<Consent>[]>(() => [
    { key: 'channel', title: 'Kênh', width: 70, value: (r) => CH[r.channel] },
    { key: 'address', title: 'Địa chỉ', width: 200 },
    { key: 'status', title: 'Trạng thái', width: 90, value: (r) => CONSENT[r.status], cellClass: (r) => (r.status === 'opt_in' ? 'text-ok' : 'text-err') },
    { key: 'method', title: 'Cách thức', width: 300, value: method },
    { key: 'evidence', title: 'Căn cứ', width: 220 },
    { key: 'partner_name', title: 'Khách / người liên hệ', width: 220, value: (r) => [r.partner_code && `${r.partner_code} — ${r.partner_name}`, r.contact_name].filter(Boolean).join(' · ') },
    { key: 'updated_at', title: 'Cập nhật', width: 130, value: (r) => fmtDateTime(r.updated_at) },
    { key: 'updated_by_name', title: 'Người ghi', width: 120, value: (r) => r.updated_by_name ?? 'Người nhận (liên kết từ chối)' },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [meta]);
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!can('crm.edit')} onClick={() => setAdd(true)} data-testid="cs-add"><Plus size={15} /> Ghi đồng ý / từ chối</button>
        <select className="inp tb-select" value={channel} onChange={(e) => setChannel(e.target.value)} aria-label="Kênh"><option value="">Mọi kênh</option><option value="email">Email</option><option value="sms">SMS</option></select>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Trạng thái"><option value="">Mọi trạng thái</option><option value="opt_in">Đồng ý</option><option value="opt_out">Từ chối</option></select>
        <input className="inp w-220" placeholder="Tìm địa chỉ, khách…" value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && load()} />
        <span className="muted small">Lưu cả lịch sử đăng ký / từ chối (tối thiểu 01 năm — NĐ 91/2020 Đ11.7). Bấm đúp để xem lịch sử.</span>
      </div>
      <div className="split-fill" data-testid="cs-grid">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} onOpen={setHist} storageKey="crm-consents" exportName="Dong y nhan quang cao" emptyText="Chưa có" />
      </div>
      {add && <ConsentDialog meta={meta} onClose={() => setAdd(false)} onSaved={() => { setAdd(false); load(); }} />}
      {hist && <HistoryDialog c={hist} meta={meta} onClose={() => setHist(null)} />}
    </>
  );
}

function ConsentDialog({ meta, onClose, onSaved }: { meta: Meta; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({ channel: 'email', address: '', status: 'opt_in', method: 'form', evidence: '', partner_id: null as number | null });
  const [err, setErr] = useState('');
  const partners = useCatalog('partners');
  const opts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const methods = f.status === 'opt_in' ? meta.opt_in_methods : meta.opt_out_methods;
  async function save() {
    setErr('');
    try { await post('/crm/marketing/consents', { ...f, evidence: f.evidence.trim() || null }); toast('Đã ghi.'); onSaved(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Ghi đồng ý / từ chối nhận quảng cáo" onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow" data-testid="cs-error">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button><button className="btn btn-primary" onClick={save} data-testid="cs-save"><Save size={14} /> Ghi</button></>}>
      <div className="form-grid">
        <label className="fld">Kênh<select className="inp" value={f.channel} onChange={(e) => setF({ ...f, channel: e.target.value })} data-testid="cs-channel"><option value="email">Email</option><option value="sms">SMS</option></select></label>
        <label className="fld span2">{f.channel === 'email' ? 'Email' : 'Số di động'}<input className="inp" value={f.address} onChange={(e) => setF({ ...f, address: e.target.value })} data-testid="cs-address" /></label>
        <label className="fld">Trạng thái<select className="inp" value={f.status} onChange={(e) => setF({ ...f, status: e.target.value, method: e.target.value === 'opt_in' ? 'form' : 'manual' })} data-testid="cs-status">
          <option value="opt_in">Đồng ý nhận</option><option value="opt_out">Từ chối nhận</option></select></label>
        <label className="fld span2">Cách thức<select className="inp" value={f.method} onChange={(e) => setF({ ...f, method: e.target.value })} data-testid="cs-method">
          {Object.entries(methods).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <label className="fld span3">Căn cứ {f.status === 'opt_in' ? '*' : ''} <span className="muted small">(số phiếu đăng ký, thời điểm / nội dung tin trả lời, mã cuộc gọi… — để kiểm tra được việc đã đồng ý trước)</span>
          <input className="inp" value={f.evidence} onChange={(e) => setF({ ...f, evidence: e.target.value })} data-testid="cs-evidence" /></label>
        <label className="fld span3">Khách hàng (nếu có)<Combo value={f.partner_id ? String(f.partner_id) : null} options={opts} onChange={(v) => setF({ ...f, partner_id: v ? Number(v) : null })} allowClear placeholder="—" /></label>
      </div>
    </Dialog>
  );
}

function HistoryDialog({ c, meta, onClose }: { c: Consent; meta: Meta; onClose: () => void }) {
  const [rows, setRows] = useState<{ id: number; status: string; method: string; evidence: string | null; source: string; campaign_code: string | null; user_name: string | null; at: string }[]>([]);
  useEffect(() => { get<typeof rows>(`/crm/marketing/consents/history?channel=${c.channel}&address=${encodeURIComponent(c.address)}`).then(setRows, (e) => toast(errorText(e), 'error')); }, []);   // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Dialog title={`Lịch sử: ${c.address}`} onClose={onClose} width={820} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <table className="mini-table" data-testid="cs-history">
        <thead><tr><th>Lúc</th><th>Trạng thái</th><th>Cách thức</th><th>Căn cứ</th><th>Người ghi</th></tr></thead>
        <tbody>{rows.map((r) => (
          <tr key={r.id}><td>{fmtDateTime(r.at)}</td><td>{CONSENT[r.status]}</td><td>{(r.status === 'opt_in' ? meta.opt_in_methods : meta.opt_out_methods)[r.method] ?? r.method}</td>
            <td>{r.evidence}{r.campaign_code ? ` (${r.campaign_code})` : ''}</td><td>{r.user_name ?? (r.source === 'unsubscribe' ? 'Người nhận' : '')}</td></tr>
        ))}</tbody>
      </table>
    </Dialog>
  );
}

function SettingsTab({ meta, onSaved }: { meta: Meta; onSaved: () => void }) {
  const [f, setF] = useState<Settings>(meta.settings);
  const [err, setErr] = useState('');
  const ro = !can('sys.admin');
  const set = (p: Partial<Settings>) => setF({ ...f, ...p });
  async function save() {
    setErr('');
    try { await put('/crm/marketing/settings', f); toast('Đã lưu cấu hình quảng cáo.'); onSaved(); } catch (e) { setErr(errorText(e)); }
  }
  const txt = (k: keyof Settings, label: string, cls = 'fld span2') => (
    <label className={cls}>{label}<input className="inp" value={(f[k] as string | null) ?? ''} disabled={ro} onChange={(e) => set({ [k]: e.target.value } as Partial<Settings>)} data-testid={`ms-${k}`} /></label>
  );
  const num = (k: keyof Settings, label: string) => (
    <label className="fld">{label}<input className="inp" type="number" value={f[k] as number} disabled={ro} onChange={(e) => set({ [k]: Number(e.target.value) } as Partial<Settings>)} data-testid={`ms-${k}`} /></label>
  );
  return (
    <div className="split-fill" style={{ overflow: 'auto', padding: 12, maxWidth: 980 }}>
      <div className="small muted" style={{ marginBottom: 10 }}>Giá trị mặc định theo Nghị định 91/2020/NĐ-CP (Đ13 khoản 5, 6; Đ15; Đ18; Đ19). Khi văn bản thay thế có hiệu lực, quản trị sửa các ngưỡng và căn cứ tại đây.</div>
      <div className="form-grid">
        <label className="fld">Nhãn quảng cáo<select className="inp" value={f.label} disabled={ro} onChange={(e) => set({ label: e.target.value })} data-testid="ms-label"><option>[QC]</option><option>[AD]</option></select></label>
        {num('sms_from_hour', 'SMS từ giờ')}{num('sms_to_hour', 'SMS đến giờ')}
        {num('max_sms_per_day', 'SMS tối đa / người nhận / 24 giờ')}{num('max_email_per_day', 'Thư tối đa / người nhận / 24 giờ')}
        {txt('sms_optout_text', 'Hướng dẫn từ chối cuối SMS (VD: Tu choi soan TC gui 8x77)', 'fld span3')}
        {txt('sender_name', 'Tên người quảng cáo *')}{txt('sender_phone', 'Điện thoại *', 'fld')}
        {txt('sender_email', 'Email (nhận yêu cầu từ chối) *')}{txt('sender_website', 'Trang thông tin / mạng xã hội', 'fld')}
        {txt('sender_address', 'Địa chỉ *', 'fld span3')}
        {txt('legal_basis', 'Căn cứ', 'fld span3')}
      </div>
      <div className="small" style={{ marginTop: 10 }}>
        Tên định danh SMS (brandname): <b>{meta.sms_sender || 'chưa khai'}</b> (Hệ thống › Cấu hình SMS / Zalo) · Địa chỉ công khai cho liên kết từ chối: <b>{meta.public_url_set ? 'đã đặt' : 'chưa đặt App:PublicBaseUrl'}</b>
      </div>
      {err && <div className="form-error" style={{ marginTop: 8 }} data-testid="ms-error">{err}</div>}
      <div style={{ marginTop: 10 }}><button className="btn btn-primary" disabled={ro} onClick={save} data-testid="ms-save"><Save size={14} /> Lưu cấu hình</button></div>
    </div>
  );
}
