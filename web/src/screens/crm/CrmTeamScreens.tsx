import { useEffect, useMemo, useState } from 'react';
import { ArrowRightLeft, Plus, Save, Trash2, Users } from 'lucide-react';
import { Combo, type ComboOption } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { can } from '../../lib/session';

/** Nhóm bán hàng + chuyển giao khách (227). Trưởng nhóm thấy dữ liệu CRM của thành viên; người không có crm.all chỉ thấy của mình / nhóm mình. */
type Team = { id: number; name: string; manager_id: number; manager_name: string; is_active: boolean; members: { id: number; name: string }[] };
type Form = { id: number | null; name: string; manager_id: string | null; members: number[]; is_active: boolean };
const EMPTY: Form = { id: null, name: '', manager_id: null, members: [], is_active: true };

export function CrmTeamsScreen() {
  const [teams, setTeams] = useState<Team[]>([]);
  const [users, setUsers] = useState<{ id: number; username: string; full_name: string }[]>([]);
  const [f, setF] = useState<Form>(EMPTY);
  const [tr, setTr] = useState<{ from: string | null; to: string | null }>({ from: null, to: null });
  const all = can('crm.all');
  const load = () => get<Team[]>('/crm/teams').then(setTeams, (e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); get<typeof users>('/crm/owners').then(setUsers, () => setUsers([])); }, []);
  const opts = useMemo<ComboOption[]>(() => users.map((u) => ({ value: String(u.id), code: u.username, label: u.full_name })), [users]);
  const name = (id: number) => users.find((u) => u.id === id)?.full_name ?? `#${id}`;

  async function save() {
    if (!f.manager_id) { toast('Chọn trưởng nhóm.', 'error'); return; }
    try {
      const body = { name: f.name, manager_id: Number(f.manager_id), member_ids: f.members, is_active: f.is_active };
      if (f.id) await put(`/crm/teams/${f.id}`, body); else await post('/crm/teams', body);
      toast('Đã lưu nhóm.');
      setF(EMPTY);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(t: Team) {
    if (!(await confirmDialog(<>Xoá nhóm <b>{t.name}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try { await del(`/crm/teams/${t.id}`); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function transfer() {
    if (!tr.from || !tr.to) return;
    if (!(await confirmDialog(<>Chuyển toàn bộ cơ hội đang mở, khách tiềm năng chưa chuyển và việc chưa xong của <b>{name(Number(tr.from))}</b> sang <b>{name(Number(tr.to))}</b>?</>, { okText: 'Chuyển giao' }))) return;
    try {
      const r = await post<{ opportunities: number; leads: number; activities: number }>('/crm/transfer', { from_user_id: Number(tr.from), to_user_id: Number(tr.to) });
      toast(`Đã chuyển ${r.opportunities} cơ hội, ${r.leads} khách tiềm năng, ${r.activities} việc.`);
      setTr({ from: null, to: null });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <div className="page-pad" style={{ maxWidth: 1000 }} data-testid="crm-teams">
      <div className="muted small" style={{ marginBottom: 8 }}>
        Người không có quyền <i>Xem / sửa mọi dữ liệu CRM</i> chỉ thấy cơ hội, khách tiềm năng, việc chăm sóc do mình phụ trách — trưởng nhóm thấy thêm của các thành viên nhóm.
      </div>
      <table className="mini-table">
        <thead><tr><th>Nhóm</th><th>Trưởng nhóm</th><th>Thành viên</th><th>Đang dùng</th><th /></tr></thead>
        <tbody>
          {teams.map((t) => (
            <tr key={t.id} data-testid={`team-${t.id}`}>
              <td><b>{t.name}</b></td><td>{t.manager_name}</td><td className="small">{t.members.map((m) => m.name).join(', ') || '—'}</td><td>{t.is_active ? 'Có' : 'Không'}</td>
              <td style={{ whiteSpace: 'nowrap' }}>{all && <>
                <button className="icon-btn" title="Sửa" onClick={() => setF({ id: t.id, name: t.name, manager_id: String(t.manager_id), members: t.members.map((m) => m.id), is_active: t.is_active })}><Users size={14} /></button>
                <button className="icon-btn" title="Xoá" onClick={() => remove(t)}><Trash2 size={14} /></button></>}</td>
            </tr>
          ))}
          {teams.length === 0 && <tr><td colSpan={5} className="muted">Chưa có nhóm.</td></tr>}
        </tbody>
      </table>
      {all && (
        <div className="card" style={{ marginTop: 12 }}>
          <div className="card-title">{f.id ? 'Sửa nhóm' : 'Nhóm mới'}</div>
          <div className="form-grid">
            <label className="fld">Tên nhóm<input className="inp" value={f.name} data-testid="team-name" onChange={(e) => setF({ ...f, name: e.target.value })} /></label>
            <label className="fld span2" data-testid="team-manager">Trưởng nhóm<Combo value={f.manager_id} options={opts} onChange={(v) => setF({ ...f, manager_id: v })} placeholder="Chọn trưởng nhóm" /></label>
            <div className="fld span3">Thành viên
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10 }}>
                {users.filter((u) => String(u.id) !== f.manager_id).map((u) => (
                  <label key={u.id} className="fld-check"><input type="checkbox" checked={f.members.includes(u.id)} data-testid={`team-member-${u.username}`}
                    onChange={(e) => setF({ ...f, members: e.target.checked ? [...f.members, u.id] : f.members.filter((x) => x !== u.id) })} /> {u.full_name}</label>
                ))}
              </div></div>
            <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
          </div>
          <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
            <button className="btn btn-primary" disabled={!f.name.trim()} onClick={save} data-testid="team-save">{f.id ? <Save size={14} /> : <Plus size={14} />} Lưu nhóm</button>
            {f.id && <button className="btn" onClick={() => setF(EMPTY)}>Huỷ</button>}
          </div>
        </div>
      )}
      {all && (
        <div className="card" style={{ marginTop: 12 }} data-testid="crm-transfer">
          <div className="card-title"><ArrowRightLeft size={14} /> Chuyển giao khách (nhân viên nghỉ việc / đổi tuyến)</div>
          <div className="form-grid">
            <label className="fld span2" data-testid="tr-from">Từ người<Combo value={tr.from} options={opts} onChange={(v) => setTr({ ...tr, from: v })} placeholder="Người đang phụ trách" /></label>
            <label className="fld span2" data-testid="tr-to">Sang người<Combo value={tr.to} options={opts} onChange={(v) => setTr({ ...tr, to: v })} placeholder="Người nhận" /></label>
          </div>
          <button className="btn" disabled={!tr.from || !tr.to || tr.from === tr.to} onClick={transfer} style={{ marginTop: 8 }} data-testid="tr-go"><ArrowRightLeft size={14} /> Chuyển giao</button>
          <div className="muted small" style={{ marginTop: 4 }}>Chuyển cơ hội đang mở, khách tiềm năng chưa chuyển thành khách và việc chăm sóc chưa xong; dữ liệu đã đóng giữ nguyên người cũ.</div>
        </div>
      )}
    </div>
  );
}
