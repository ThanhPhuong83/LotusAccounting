import { useEffect, useMemo, useState } from 'react';
import { Download, EyeOff, Plus, Save } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime } from '../../lib/format';
import { invalidate, useCatalog } from '../../lib/catalog';

/**
 * Bảo vệ dữ liệu cá nhân (211): người phụ trách + liên hệ, số ngày trả lời yêu cầu (đơn vị tự đặt theo quy định hiện hành), sổ yêu cầu của chủ thể dữ liệu,
 * tra dữ liệu của một đối tượng (nằm ở bảng nào), xuất dữ liệu (JSON), ẩn danh trường liên hệ / định danh — chứng từ đã lập giữ nguyên.
 */
type Meta = { kinds: Record<string, string>; statuses: Record<string, string>; fields: Record<string, string> };
type Settings = { controller_name: string | null; dpo_name: string | null; dpo_email: string | null; dpo_phone: string | null; response_days: number | null; notes: string | null };
type Req = { id: number; subject_type: 'partner' | 'other'; partner_id: number | null; partner_code: string | null; subject_name: string; contact: string | null; kind: string;
  detail: string | null; received_on: string; due_on: string | null; status: string; result: string | null; handled_by_name: string | null; created_by_name: string | null;
  created_at: string; closed_at: string | null; overdue: boolean };
type MapResp = { partner: Record<string, unknown> & { id: number; code: string; name: string }; tables: { table: string; label: string; rows: number }[] };

export function PersonalDataScreen() {
  const [tab, setTab] = useState<'requests' | 'subject' | 'settings'>('requests');
  const [meta, setMeta] = useState<Meta | null>(null);
  const [s, setS] = useState<Settings | null>(null);
  const [company, setCompany] = useState('');
  const [reqs, setReqs] = useState<Req[]>([]);
  const [sel, setSel] = useState<Req | null>(null);
  const [newReq, setNewReq] = useState(false);
  const [partnerId, setPartnerId] = useState<number | null>(null);
  const [map, setMap] = useState<MapResp | null>(null);
  const [anon, setAnon] = useState<string[]>([]);
  const partners = useCatalog('partners');
  const load = () => {
    get<{ settings: Settings | null; company: string }>('/pdp/settings').then((x) => {
      setCompany(x.company);
      setS(x.settings ?? { controller_name: null, dpo_name: null, dpo_email: null, dpo_phone: null, response_days: null, notes: null });
    }, (e) => toast(errorText(e), 'error'));
    get<Req[]>('/pdp/requests').then(setReqs, () => undefined);
  };
  useEffect(() => { get<Meta>('/pdp/meta').then(setMeta, () => undefined); load(); }, []);
  const openMap = (id: number | null) => {
    setPartnerId(id); setAnon([]);
    if (id) get<MapResp>(`/pdp/subjects/partner/${id}/map`).then(setMap, (e) => toast(errorText(e), 'error')); else setMap(null);
  };
  const saveSettings = async () => {
    try { await put('/pdp/settings', s); toast('Đã lưu.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const close = async (r: Req, status: string) => {
    const result = window.prompt(status === 'rejected' ? 'Lý do từ chối:' : 'Kết quả xử lý:', r.result ?? '');
    if (result === null) return;
    try { await put(`/pdp/requests/${r.id}`, { status, result }); load(); setSel(null); } catch (e) { toast(errorText(e), 'error'); }
  };
  const anonymize = async () => {
    if (!map || !meta) return;
    const open = reqs.find((r) => r.partner_id === map.partner.id && (r.status === 'new' || r.status === 'in_progress'));
    if (!(await confirmDialog(`Ẩn danh ${anon.map((f) => meta.fields[f]).join(', ')} của ${map.partner.code} - ${map.partner.name}? Không hoàn tác được (giá trị cũ vẫn nằm trong nhật ký thay đổi).`,
      { danger: true }))) return;
    try {
      const r = await post<{ note: string }>(`/pdp/subjects/partner/${map.partner.id}/anonymize`, { fields: anon, request_id: open?.id ?? null });
      toast(r.note); invalidate('partners'); openMap(map.partner.id); load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const cols = useMemo<Column<Req>[]>(() => [
    { key: 'id', title: '#', width: 55, type: 'number' },
    { key: 'received_on', title: 'Ngày nhận', width: 100, type: 'date' },
    { key: 'subject_name', title: 'Chủ thể', width: 200, value: (r) => (r.partner_code ? `${r.partner_code} - ${r.subject_name}` : r.subject_name) },
    { key: 'kind', title: 'Yêu cầu', width: 170, value: (r) => meta?.kinds[r.kind] ?? r.kind },
    { key: 'due_on', title: 'Hạn trả lời', width: 100, type: 'date', cellClass: (r) => (r.overdue ? 'cell-warn' : undefined) },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => (meta?.statuses[r.status] ?? r.status) + (r.overdue ? ' (quá hạn)' : '') },
    { key: 'result', title: 'Kết quả', width: 260 },
    { key: 'handled_by_name', title: 'Người xử lý', width: 140 },
  ], [meta]);
  if (!meta || !s) return <div className="page-pad muted">Đang tải…</div>;
  const pOpts = partners.map((p) => ({ value: String(p.id), label: `${p.code} - ${p.name}`, code: p.code }));
  return (
    <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 10, height: '100%' }}>
      <div style={{ display: 'flex', gap: 6 }}>
        {([['requests', 'Yêu cầu của chủ thể'], ['subject', 'Tra cứu / ẩn danh đối tượng'], ['settings', 'Người phụ trách & thời hạn']] as const).map(([k, t]) => (
          <button key={k} className={`btn${tab === k ? ' btn-primary' : ''}`} onClick={() => setTab(k)} data-testid={`pdp-tab-${k}`}>{t}</button>))}
      </div>
      {s.response_days == null && <div className="check-strip warn" data-testid="pdp-no-days">Chưa đặt số ngày trả lời yêu cầu — yêu cầu mới không có hạn. Đặt ở thẻ "Người phụ trách &amp; thời hạn" theo quy định hiện hành.</div>}

      {tab === 'requests' && <>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn" onClick={() => setNewReq(true)} data-testid="pdp-new"><Plus size={14} /> Ghi nhận yêu cầu</button>
          {sel && (sel.status === 'new' || sel.status === 'in_progress') && <>
            {sel.status === 'new' && <button className="btn" onClick={() => void put(`/pdp/requests/${sel.id}`, { status: 'in_progress', result: sel.result }).then(load, (e) => toast(errorText(e), 'error'))}>Bắt đầu xử lý</button>}
            <button className="btn" onClick={() => void close(sel, 'done')} data-testid="pdp-done">Đã xử lý…</button>
            <button className="btn" onClick={() => void close(sel, 'rejected')}>Từ chối…</button>
            {sel.partner_id && <button className="btn" onClick={() => { setTab('subject'); openMap(sel.partner_id); }}>Tra dữ liệu đối tượng</button>}
          </>}
        </div>
        <div style={{ flex: 1, minHeight: 240 }}>
          <DataGrid rows={reqs} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} storageKey="pdp-requests" exportName="Yeu cau chu the du lieu"
            emptyText="Chưa có yêu cầu" />
        </div>
      </>}

      {tab === 'subject' && <div style={{ maxWidth: 1000 }}>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <span>Đối tượng</span>
          <div style={{ width: 360 }} data-testid="pdp-partner"><Combo value={partnerId ? String(partnerId) : null} options={pOpts} onChange={(v) => openMap(v ? Number(v) : null)} placeholder="Chọn khách hàng / NCC / nhân viên" /></div>
          {map && <button className="btn" onClick={() => void download(`/pdp/subjects/partner/${map.partner.id}/export`, `du-lieu-ca-nhan-${map.partner.code}.json`)}
            data-testid="pdp-export"><Download size={14} /> Xuất dữ liệu (JSON)</button>}
        </div>
        {map && <>
          <h4>Trường liên hệ / định danh</h4>
          <table className="grid-table" data-testid="pdp-fields"><tbody>
            {Object.entries(meta.fields).map(([k, label]) => (
              <tr key={k}>
                <td style={{ width: 30 }}><input type="checkbox" aria-label={`Ẩn danh ${label}`} disabled={map.partner[k] == null || map.partner[k] === ''} checked={anon.includes(k)}
                  onChange={(e) => setAnon(e.target.checked ? [...anon, k] : anon.filter((x) => x !== k))} /></td>
                <td style={{ width: 200 }}>{label}</td><td>{map.partner[k] == null || map.partner[k] === '' ? <span className="muted">—</span> : String(map.partner[k])}</td>
              </tr>))}
          </tbody></table>
          <div style={{ margin: '8px 0' }}>
            <button className="btn" disabled={anon.length === 0} onClick={() => void anonymize()} data-testid="pdp-anon"><EyeOff size={14} /> Ẩn danh trường đã chọn</button>
            <span className="muted small"> Tên, mã số thuế và chứng từ đã lập giữ nguyên (lưu theo quy định kế toán).</span>
          </div>
          <h4>Dữ liệu liên quan trong phần mềm</h4>
          <table className="grid-table" data-testid="pdp-map"><thead><tr><th>Bảng</th><th>Số dòng</th></tr></thead><tbody>
            {map.tables.length === 0 && <tr><td colSpan={2} className="muted c">Không có dữ liệu liên quan.</td></tr>}
            {map.tables.map((t) => <tr key={t.table}><td>{t.label}</td><td className="r">{t.rows}</td></tr>)}
          </tbody></table>
        </>}
      </div>}

      {tab === 'settings' && <div style={{ maxWidth: 900 }}>
        <div style={{ display: 'grid', gridTemplateColumns: '240px 1fr', gap: '8px 12px', alignItems: 'start' }}>
          <label>Đơn vị xử lý dữ liệu</label><input className="inp" aria-label="Đơn vị xử lý" placeholder={company} value={s.controller_name ?? ''} onChange={(e) => setS({ ...s, controller_name: e.target.value || null })} />
          <label>Người phụ trách bảo vệ DLCN</label><input className="inp" aria-label="Người phụ trách" value={s.dpo_name ?? ''} onChange={(e) => setS({ ...s, dpo_name: e.target.value || null })} />
          <label>Email liên hệ</label><input className="inp" aria-label="Email người phụ trách" value={s.dpo_email ?? ''} onChange={(e) => setS({ ...s, dpo_email: e.target.value || null })} />
          <label>Điện thoại</label><input className="inp" aria-label="Điện thoại người phụ trách" value={s.dpo_phone ?? ''} onChange={(e) => setS({ ...s, dpo_phone: e.target.value || null })} />
          <label>Số ngày trả lời yêu cầu</label>
          <div><input className="inp" style={{ width: 80 }} aria-label="Số ngày trả lời" value={s.response_days ?? ''} onChange={(e) => setS({ ...s, response_days: e.target.value ? Number(e.target.value.replace(/\D/g, '')) : null })} />
            <div className="muted small">Đơn vị tự đặt theo quy định hiện hành về bảo vệ dữ liệu cá nhân (ghi văn bản căn cứ ở Hệ thống › Văn bản pháp luật). Hạn = ngày nhận + số ngày.</div></div>
          <label>Ghi chú</label><textarea className="inp" aria-label="Ghi chú bảo vệ DLCN" rows={3} value={s.notes ?? ''} onChange={(e) => setS({ ...s, notes: e.target.value || null })} />
        </div>
        <button className="btn btn-primary" style={{ marginTop: 10 }} onClick={() => void saveSettings()} data-testid="pdp-save"><Save size={14} /> Lưu</button>
      </div>}

      {newReq && <NewRequest meta={meta} pOpts={pOpts} onClose={(saved) => { setNewReq(false); if (saved) load(); }} />}
    </div>
  );
}

function NewRequest({ meta, pOpts, onClose }: { meta: Meta; pOpts: { value: string; label: string; code: string }[]; onClose: (saved: boolean) => void }) {
  const today = new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);
  const [f, setF] = useState({ subject_type: 'partner', partner_id: null as number | null, subject_name: '', contact: '', kind: 'access', detail: '', received_on: today });
  const save = async () => {
    try {
      const r = await post<{ id: number; due_on: string | null }>('/pdp/requests', f);
      toast(`Đã ghi nhận yêu cầu #${r.id}${r.due_on ? ` — hạn trả lời ${fmtDate(r.due_on)}` : ''}.`);
      onClose(true);
    } catch (e) { toast(errorText(e), 'error'); }
  };
  return (
    <Dialog title="Ghi nhận yêu cầu của chủ thể dữ liệu" onClose={() => onClose(false)} width={620} footer={<>
      <span style={{ flex: 1 }} /><button className="btn" onClick={() => onClose(false)}>Huỷ</button>
      <button className="btn btn-primary" onClick={() => void save()} data-testid="pdp-req-save">Lưu</button></>}>
      <div style={{ display: 'grid', gridTemplateColumns: '140px 1fr', gap: '8px 10px', alignItems: 'start' }}>
        <label>Chủ thể</label>
        <select className="inp" aria-label="Loại chủ thể" value={f.subject_type} onChange={(e) => setF({ ...f, subject_type: e.target.value })}>
          <option value="partner">Đối tượng trong danh mục</option><option value="other">Người khác</option></select>
        {f.subject_type === 'partner' ? <><label>Đối tượng</label>
          <div data-testid="pdp-req-partner"><Combo value={f.partner_id ? String(f.partner_id) : null} options={pOpts} onChange={(v) => setF({ ...f, partner_id: v ? Number(v) : null })} /></div></>
          : <><label>Họ tên</label><input className="inp" aria-label="Họ tên chủ thể" value={f.subject_name} onChange={(e) => setF({ ...f, subject_name: e.target.value })} /></>}
        <label>Liên hệ</label><input className="inp" aria-label="Liên hệ chủ thể" value={f.contact} onChange={(e) => setF({ ...f, contact: e.target.value })} />
        <label>Loại yêu cầu</label>
        <select className="inp" aria-label="Loại yêu cầu" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}>
          {Object.entries(meta.kinds).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        <label>Ngày nhận</label><DateInput value={f.received_on} onChange={(v) => setF({ ...f, received_on: v ?? today })} />
        <label>Nội dung</label><textarea className="inp" aria-label="Nội dung yêu cầu" rows={4} value={f.detail} onChange={(e) => setF({ ...f, detail: e.target.value })} />
      </div>
      <div className="muted small" style={{ marginTop: 6 }}>Nhận lúc {fmtDateTime(new Date().toISOString())}.</div>
    </Dialog>
  );
}
