import { useEffect, useMemo, useState } from 'react';
import { Plus, RefreshCw, Save, Star, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtDateTime } from '../../lib/format';
import { can } from '../../lib/session';

/** Người liên hệ của khách hàng / nhà cung cấp (224). */
export type Contact = {
  id: number; partner_id: number; partner_code: string; partner_name: string; full_name: string; title: string | null; department: string | null;
  phone: string | null; mobile: string | null; email: string | null; birthday: string | null; decision_role: string | null; is_primary: boolean;
  is_active: boolean; note: string | null; opportunities: number; last_activity: string | null;
};
type ContactList = { rows: Contact[]; roles: { code: string; label: string }[] };

export const ROLE_LABEL: Record<string, string> = {
  decision_maker: 'Người quyết định', influencer: 'Người ảnh hưởng', user: 'Người sử dụng', gatekeeper: 'Người kiểm soát / trợ lý', other: 'Khác',
};

/** Người liên hệ của một đối tượng (cho ô chọn trong cơ hội / hoạt động). */
export function useContacts(partnerId: number | null, version = 0) {
  const [rows, setRows] = useState<Contact[]>([]);
  useEffect(() => {
    if (!partnerId) { setRows([]); return; }
    get<ContactList>('/crm/contacts', { partner_id: partnerId, active: true }).then((r) => setRows(r.rows), () => setRows([]));
  }, [partnerId, version]);
  return rows;
}

export function contactOptions(rows: Contact[]): ComboOption[] {
  return rows.map((c) => ({ value: String(c.id), code: c.is_primary ? '★' : '', label: c.full_name, sub: [c.title, c.mobile ?? c.phone, c.email].filter(Boolean).join(' · ') }));
}

type Form = {
  partner_id: number | null; full_name: string; title: string; department: string; phone: string; mobile: string; email: string; birthday: string | null;
  decision_role: string; is_primary: boolean; is_active: boolean; note: string;
};

export function ContactDialog({ contact, partnerId, onClose, onSaved }: { contact: Contact | null; partnerId?: number | null; onClose: () => void; onSaved: (id: number) => void }) {
  const partners = useCatalog('partners');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const [f, setF] = useState<Form>(contact ? {
    partner_id: contact.partner_id, full_name: contact.full_name, title: contact.title ?? '', department: contact.department ?? '', phone: contact.phone ?? '',
    mobile: contact.mobile ?? '', email: contact.email ?? '', birthday: contact.birthday ? contact.birthday.slice(0, 10) : null, decision_role: contact.decision_role ?? '',
    is_primary: contact.is_primary, is_active: contact.is_active, note: contact.note ?? '',
  } : { partner_id: partnerId ?? null, full_name: '', title: '', department: '', phone: '', mobile: '', email: '', birthday: null, decision_role: '', is_primary: false, is_active: true, note: '' });
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const set = (p: Partial<Form>) => setF({ ...f, ...p });
  async function save() {
    setErr('');
    if (!f.partner_id) { setErr('Chọn khách hàng / nhà cung cấp.'); return; }
    const body = { ...f, title: f.title || null, department: f.department || null, phone: f.phone || null, mobile: f.mobile || null, email: f.email || null,
      decision_role: f.decision_role || null, note: f.note || null };
    setBusy(true);
    try {
      const r = contact ? await put<{ id: number }>(`/crm/contacts/${contact.id}`, body) : await post<{ id: number }>('/crm/contacts', body);
      toast('Đã lưu người liên hệ.');
      onSaved(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={contact ? `Người liên hệ — ${contact.full_name}` : 'Người liên hệ mới'} onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow" data-testid="ct-error">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !can('crm.edit')} onClick={save} data-testid="ct-save"><Save size={14} /> Lưu</button></>}>
      <div className="form-grid" data-testid="ct-form">
        <label className="fld span2">Khách hàng / nhà cung cấp *
          <Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} onChange={(v) => set({ partner_id: v ? Number(v) : null })} placeholder="Chọn đối tượng" />
        </label>
        <label className="fld">Họ tên *<input className="inp" value={f.full_name} data-testid="ct-name" onChange={(e) => set({ full_name: e.target.value })} /></label>
        <label className="fld">Chức vụ<input className="inp" value={f.title} data-testid="ct-title" onChange={(e) => set({ title: e.target.value })} /></label>
        <label className="fld">Phòng ban<input className="inp" value={f.department} onChange={(e) => set({ department: e.target.value })} /></label>
        <label className="fld">Vai trò khi mua hàng
          <select className="inp" value={f.decision_role} data-testid="ct-role" onChange={(e) => set({ decision_role: e.target.value })}>
            <option value="">—</option>
            {Object.entries(ROLE_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select></label>
        <label className="fld">Di động<input className="inp" value={f.mobile} data-testid="ct-mobile" onChange={(e) => set({ mobile: e.target.value })} /></label>
        <label className="fld">Điện thoại bàn<input className="inp" value={f.phone} onChange={(e) => set({ phone: e.target.value })} /></label>
        <label className="fld">Email<input className="inp" value={f.email} data-testid="ct-email" onChange={(e) => set({ email: e.target.value })} /></label>
        <label className="fld">Ngày sinh<DateInput value={f.birthday} onChange={(v) => set({ birthday: v })} /></label>
        <label className="fld-check"><input type="checkbox" checked={f.is_primary} data-testid="ct-primary" onChange={(e) => set({ is_primary: e.target.checked })} /> Người liên hệ chính</label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => set({ is_active: e.target.checked })} /> Đang liên hệ</label>
        <label className="fld span3">Ghi chú<textarea className="inp" rows={2} value={f.note} onChange={(e) => set({ note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}

export function ContactsScreen() {
  const [data, setData] = useState<ContactList | null>(null);
  const [q, setQ] = useState('');
  const [open, setOpen] = useState<Contact | 'new' | null>(null);
  const [loading, setLoading] = useState(false);
  const canEdit = can('crm.edit');
  const load = async () => {
    setLoading(true);
    try {
      setData(await get<ContactList>('/crm/contacts', { q: q || null }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, []);   // eslint-disable-line react-hooks/exhaustive-deps
  async function remove(c: Contact) {
    if (!(await confirmDialog(<>Xoá người liên hệ <b>{c.full_name}</b> ({c.partner_name})? Cơ hội / hoạt động đang gắn sẽ bỏ gắn.</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/crm/contacts/${c.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const columns = useMemo<Column<Contact>[]>(() => [
    { key: 'is_primary', title: 'Chính', width: 56, align: 'center', value: (r) => r.is_primary, render: (r) => (r.is_primary ? <Star size={13} fill="currentColor" /> : '') },
    { key: 'full_name', title: 'Họ tên', width: 180 },
    { key: 'title', title: 'Chức vụ', width: 140 },
    { key: 'partner_name', title: 'Khách hàng / NCC', width: 230, value: (r) => `${r.partner_code} — ${r.partner_name}` },
    { key: 'decision_role', title: 'Vai trò khi mua', width: 150, value: (r) => (r.decision_role ? ROLE_LABEL[r.decision_role] : '') },
    { key: 'mobile', title: 'Di động', width: 120 },
    { key: 'phone', title: 'Điện thoại', width: 120 },
    { key: 'email', title: 'Email', width: 190 },
    { key: 'birthday', title: 'Sinh nhật', width: 96, value: (r) => (r.birthday ? fmtDate(r.birthday) : '') },
    { key: 'opportunities', title: 'Cơ hội', width: 70, align: 'right' },
    { key: 'last_activity', title: 'Hoạt động gần nhất', width: 140, value: (r) => (r.last_activity ? fmtDateTime(r.last_activity) : '') },
    { key: 'is_active', title: 'Đang liên hệ', width: 90, align: 'center', value: (r) => (r.is_active ? 'Có' : 'Ngừng') },
    { key: 'id', title: '', width: 46, render: (r) => canEdit ? <button className="icon-btn" title="Xoá" onClick={(e) => { e.stopPropagation(); remove(r); }}><Trash2 size={13} /></button> : null },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [canEdit]);
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setOpen('new')} data-testid="ct-add"><Plus size={15} /> Người liên hệ mới</button>
        <input className="inp w-220" placeholder="Tìm tên, khách, email, số điện thoại…" value={q} data-testid="ct-q" onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && load()} />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.id} loading={loading} onOpen={(r) => setOpen(r)}
          storageKey="crm-contacts" exportName="Nguoi lien he" emptyText="Chưa có người liên hệ" />
      </div>
      {open !== null && <ContactDialog contact={open === 'new' ? null : open} onClose={() => setOpen(null)} onSaved={() => { setOpen(null); load(); }} />}
    </div>
  );
}
