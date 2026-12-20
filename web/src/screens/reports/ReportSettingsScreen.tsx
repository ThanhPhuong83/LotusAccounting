import { useEffect, useMemo, useState } from 'react';
import { Lock, RefreshCw, Save } from 'lucide-react';
import { Dialog, Empty, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, plain } from '../../lib/format';
import { refreshReports } from '../../lib/reportCenter';
import { MODULES } from '../registry';

type Row = {
  code: string; name: string; module: string; group: string; perm: string; confidential: boolean; routes: string[];
  enabled: boolean; can_export: boolean; display_name: string | null; role_ids: number[] | null; user_ids: number[] | null; customized: boolean;
};
type Role = { id: number; code: string; name: string };
type User = { id: number; username: string; full_name: string | null; is_active: boolean };
type Data = { reports: Row[]; roles: Role[]; users: User[]; unresolved: string[]; gated_endpoints: number };
type Options = { usage_keep_months: number; updated_at: string | null; usage_total: number; usage_oldest: string | null };
type Usage = { id: number; report_code: string; name: string; action: 'view' | 'export'; detail: string | null; at: string; username: string | null; full_name: string | null };

const modTitle = (k: string) => MODULES.find((m) => m.key === k)?.title ?? k;

/** Phân quyền báo cáo (195): theo đơn vị đang làm việc — bật / tắt, được xuất hay chỉ xem, giới hạn vai trò, đổi tên; nhật ký xem / xuất. */
export function ReportSettingsScreen() {
  const [tab, setTab] = useState<'settings' | 'usage'>('settings');
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="rs-tabs">
          <button className={tab === 'settings' ? 'on' : ''} onClick={() => setTab('settings')}>Phân quyền từng báo cáo</button>
          <button className={tab === 'usage' ? 'on' : ''} onClick={() => setTab('usage')}>Nhật ký xem / xuất</button>
        </div>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="page-pad">{tab === 'settings' ? <SettingsTab /> : <UsageTab />}</div>
      </div>
    </div>
  );
}

function SettingsTab() {
  const [data, setData] = useState<Data | null>(null);
  const [q, setQ] = useState('');
  const [mod, setMod] = useState('');
  const [only, setOnly] = useState(false);
  const [edit, setEdit] = useState<Row | null>(null);
  const load = () => get<Data>('/admin/report-center').then(setData, (e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);

  const roleName = useMemo(() => new Map((data?.roles ?? []).map((r) => [r.id, r.name])), [data]);
  const userName = useMemo(() => new Map((data?.users ?? []).map((u) => [u.id, u.full_name || u.username])), [data]);
  if (!data) return <div className="muted">Đang tải…</div>;
  const needle = plain(q.trim());
  const rows = data.reports.filter((r) => (!needle || plain(`${r.name} ${r.display_name ?? ''} ${r.code}`).includes(needle))
    && (!mod || r.module === mod) && (!only || r.customized || r.confidential));
  const mods = MODULES.filter((m) => data.reports.some((r) => r.module === m.key));
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
      <div className="card muted small">
        Áp dụng cho đơn vị đang làm việc. Người dùng phải có quyền cơ sở của màn hình (thường là "Xem báo cáo") <b>và</b> báo cáo đang bật,
        đúng vai trò hoặc người dùng được cấp. Báo cáo bảo mật về lương mặc định chỉ quản trị xem — cấp vai trò để người khác xem.
        "Chỉ xem" ẩn nút xuất và máy chủ chặn xuất Excel / PDF / tệp kê khai của báo cáo. Quản trị luôn xem / xuất được.
        Máy chủ chặn {data.gated_endpoints} điểm truy cập số liệu theo cấu hình này.
        {data.unresolved.length > 0 && <div className="ih-warn">Đường dẫn khai trong danh mục không tìm thấy ở máy chủ: {data.unresolved.join(', ')}</div>}
      </div>
      <div className="toolbar" style={{ padding: 0 }}>
        <input className="inp" placeholder="Tìm báo cáo…" value={q} onChange={(e) => setQ(e.target.value)} style={{ width: 260 }} data-testid="rs-search" />
        <select aria-label="Phân hệ" className="inp tb-select" value={mod} onChange={(e) => setMod(e.target.value)} style={{ width: 200 }}>
          <option value="">Mọi phân hệ</option>
          {mods.map((m) => <option key={m.key} value={m.key}>{m.title}</option>)}
        </select>
        <label className="small"><input type="checkbox" checked={only} onChange={(e) => setOnly(e.target.checked)} /> Chỉ báo cáo đã cấu hình / bảo mật</label>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="grow" />
        <span className="muted small">{rows.length}/{data.reports.length} báo cáo</span>
      </div>
      <div className="card">
        {rows.length === 0 ? <Empty text="Không có báo cáo khớp điều kiện." /> : (
          <table className="mini-table el-table" data-testid="rs-table">
            <thead><tr><th style={{ width: 170 }}>Phân hệ › nhóm</th><th>Báo cáo</th><th style={{ width: 90 }}>Trạng thái</th><th style={{ width: 110 }}>Xuất / in</th><th style={{ width: 300 }}>Vai trò / người được xem</th></tr></thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.code} className="clickable" onClick={() => setEdit(r)} data-testid="rs-row" data-key={r.code}>
                  <td className="small">{modTitle(r.module)} › {r.group}</td>
                  <td>
                    {r.display_name ? <><b>{r.display_name}</b><div className="muted small">Tên gốc: {r.name}</div></> : r.name}
                    {r.confidential && <span className="badge badge-warn" style={{ marginLeft: 6 }}><Lock size={11} /> Bảo mật</span>}
                  </td>
                  <td>{r.enabled ? <span className="badge badge-ok">Bật</span> : <span className="badge badge-err">Tắt</span>}</td>
                  <td className="small">{r.can_export ? 'Được xuất' : <b>Chỉ xem</b>}</td>
                  <td className="small">
                    {r.role_ids || r.user_ids ? <>
                      {(r.role_ids ?? []).map((id) => roleName.get(id) ?? `#${id}`).join(', ')}
                      {(r.user_ids ?? []).length > 0 && <div data-testid="rs-users-cell">Người dùng: {r.user_ids!.map((id) => userName.get(id) ?? `#${id}`).join(', ')}</div>}
                      {!(r.role_ids ?? []).length && !(r.user_ids ?? []).length && <b>Không vai trò / người nào</b>}
                    </> : r.confidential ? <span className="ih-warn">Chỉ quản trị (chưa cấp)</span> : <span className="muted">Mọi vai trò có quyền "{r.perm}"</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      {edit && <EditDialog row={edit} roles={data.roles} users={data.users} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); refreshReports(); }} />}
    </div>
  );
}

function EditDialog({ row, roles, users, onClose, onSaved }: { row: Row; roles: Role[]; users: User[]; onClose: () => void; onSaved: () => void }) {
  const [enabled, setEnabled] = useState(row.enabled);
  const [canExport, setCanExport] = useState(row.can_export);
  const [name, setName] = useState(row.display_name ?? '');
  const [limit, setLimit] = useState(row.role_ids !== null || row.user_ids !== null);
  const [ids, setIds] = useState<number[]>(row.role_ids ?? []);
  const [uids, setUids] = useState<number[]>(row.user_ids ?? []);
  const [uq, setUq] = useState('');
  const [busy, setBusy] = useState(false);
  async function save(reset = false) {
    setBusy(true);
    try {
      await put('/admin/report-center/settings', reset
        ? { code: row.code, enabled: true, can_export: true, display_name: null, role_ids: null, user_ids: null }
        : { code: row.code, enabled, can_export: canExport, display_name: name.trim() || null, role_ids: limit ? ids : null, user_ids: limit && uids.length ? uids : null });
      toast(reset ? 'Đã trả về mặc định.' : 'Đã lưu phân quyền báo cáo.');
      onSaved();
    } catch (e) { toast(errorText(e), 'error'); }
    finally { setBusy(false); }
  }
  return (
    <Dialog title={`Phân quyền: ${row.name}`} onClose={onClose} width={620}
      footer={<>
        {row.customized && <button className="btn" onClick={() => save(true)} disabled={busy} data-testid="rs-reset">Trả về mặc định</button>}
        <span className="grow" />
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" onClick={() => save()} disabled={busy} data-testid="rs-save"><Save size={14} /> Lưu</button>
      </>}>
      <div className="rs-dialog" data-testid="rs-dialog">
        <div className="el-form">
          <label>Tên hiển thị ở đơn vị này (trống = tên gốc)
            <input className="inp" value={name} maxLength={150} placeholder={row.name} onChange={(e) => setName(e.target.value)} data-testid="rs-name" /></label>
        </div>
        <label className="small"><input type="checkbox" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} data-testid="rs-enabled" /> Bật báo cáo (tắt: ẩn khỏi menu, máy chủ chặn số liệu với mọi người trừ quản trị)</label>
        <label className="small"><input type="checkbox" checked={canExport} onChange={(e) => setCanExport(e.target.checked)} data-testid="rs-export" /> Được xuất Excel / PDF / in (bỏ chọn: chỉ xem trên màn hình)</label>
        <label className="small"><input type="checkbox" checked={limit} onChange={(e) => setLimit(e.target.checked)} data-testid="rs-limit" /> Chỉ các vai trò / người dùng được chọn
          {!limit && <span className="muted"> — {row.confidential ? 'báo cáo bảo mật: hiện chỉ quản trị xem' : `mọi vai trò có quyền "${row.perm}"`}</span>}</label>
        {limit && (
          <div className="rs-roles" data-testid="rs-roles">
            {roles.map((r) => (
              <label key={r.id} className="small">
                <input type="checkbox" checked={ids.includes(r.id)} onChange={(e) => setIds(e.target.checked ? [...ids, r.id] : ids.filter((x) => x !== r.id))} />
                {' '}{r.name} <span className="muted">({r.code})</span>
              </label>
            ))}
          </div>
        )}
        {limit && (
          <div className="rs-roles" data-testid="rs-users">
            <div className="small b">Cấp riêng cho người dùng (ngoài vai trò)</div>
            <input className="inp" placeholder="Tìm người dùng…" value={uq} onChange={(e) => setUq(e.target.value)} style={{ width: 240 }} data-testid="rs-user-search" />
            {users.filter((u) => uids.includes(u.id) || !uq.trim() || plain(`${u.full_name ?? ''} ${u.username}`).includes(plain(uq.trim()))).slice(0, 60).map((u) => (
              <label key={u.id} className="small">
                <input type="checkbox" checked={uids.includes(u.id)} onChange={(e) => setUids(e.target.checked ? [...uids, u.id] : uids.filter((x) => x !== u.id))} />
                {' '}{u.full_name || u.username} <span className="muted">({u.username}{u.is_active ? '' : ', đã khoá'})</span>
              </label>
            ))}
            {users.length === 0 && <div className="muted small">Đơn vị chưa có người dùng nào (ngoài quản trị).</div>}
          </div>
        )}
        {limit && ids.length === 0 && uids.length === 0 && <div className="ih-warn small">Chưa chọn vai trò / người dùng nào: chỉ quản trị xem được.</div>}
        <div className="muted small">Vai trò / người được chọn vẫn phải có quyền "{row.perm}". Mã báo cáo: {row.code}.</div>
      </div>
    </Dialog>
  );
}

function UsageTab() {
  const [rows, setRows] = useState<Usage[] | null>(null);
  const [action, setAction] = useState('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [q, setQ] = useState('');
  const load = () => get<Usage[]>('/admin/report-center/usage', { action: action || undefined, from: from || undefined, to: to || undefined, limit: 1000 })
    .then(setRows, (e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, [action, from, to]); // eslint-disable-line react-hooks/exhaustive-deps
  const needle = plain(q.trim());
  const list = (rows ?? []).filter((r) => !needle || plain(`${r.name} ${r.username ?? ''} ${r.full_name ?? ''} ${r.detail ?? ''}`).includes(needle));
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
      <div className="toolbar" style={{ padding: 0 }}>
        <div className="seg" data-testid="ru-action">
          {[['', 'Tất cả'], ['view', 'Xem'], ['export', 'Xuất / in']].map(([v, l]) => <button key={v} className={action === v ? 'on' : ''} onClick={() => setAction(v)}>{l}</button>)}
        </div>
        <input className="inp" type="date" value={from} onChange={(e) => setFrom(e.target.value)} style={{ width: 140 }} title="Từ ngày" />
        <input className="inp" type="date" value={to} onChange={(e) => setTo(e.target.value)} style={{ width: 140 }} title="Đến ngày" />
        <input className="inp" placeholder="Tìm báo cáo, người…" value={q} onChange={(e) => setQ(e.target.value)} style={{ width: 220 }} />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="grow" />
        <span className="muted small">1.000 lần gần nhất theo điều kiện</span>
      </div>
      <KeepOptions onPurged={load} />
      <div className="card">
        {!rows ? <div className="muted">Đang tải…</div> : list.length === 0 ? <Empty text="Chưa có lần xem / xuất nào khớp điều kiện." /> : (
          <table className="mini-table el-table" data-testid="ru-table">
            <thead><tr><th style={{ width: 140 }}>Lúc</th><th style={{ width: 170 }}>Người</th><th style={{ width: 80 }}>Thao tác</th><th>Báo cáo</th><th style={{ width: 320 }}>Chi tiết</th></tr></thead>
            <tbody>
              {list.map((r) => (
                <tr key={r.id} data-testid="ru-row">
                  <td className="small">{fmtDateTime(r.at)}</td>
                  <td className="small">{r.full_name || r.username || '—'}</td>
                  <td>{r.action === 'export' ? <span className="badge badge-warn">Xuất / in</span> : <span className="badge">Xem</span>}</td>
                  <td className="small">{r.name}</td>
                  <td className="small muted" style={{ wordBreak: 'break-all' }}>{r.detail}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}

/** Thời hạn giữ nhật ký xem / xuất (201): dùng chung mọi đơn vị; tác vụ nền dọn mỗi 6 giờ, hoặc Dọn ngay. */
function KeepOptions({ onPurged }: { onPurged: () => void }) {
  const [o, setO] = useState<Options | null>(null);
  const [months, setMonths] = useState('0');
  const load = () => get<Options>('/admin/report-center/options').then((x) => { setO(x); setMonths(String(x.usage_keep_months)); }, (e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);
  if (!o) return null;
  async function save() {
    try {
      await put('/admin/report-center/options', { usage_keep_months: Number(months) || 0 });
      toast('Đã lưu thời hạn giữ nhật ký.');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function purge() {
    try {
      const r = await post<{ deleted: number }>('/admin/report-center/options/purge', {});
      toast(`Đã xoá ${r.deleted} dòng quá hạn.`);
      load(); onPurged();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  const n = Number(months);
  return (
    <div className="card small" data-testid="ru-keep" style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
      <label>Giữ nhật ký xem / xuất{' '}
        <input className="inp" type="number" min={0} max={120} value={months} onChange={(e) => setMonths(e.target.value)} style={{ width: 70 }} data-testid="ru-keep-months" /> tháng</label>
      <span className="muted">0 = giữ mãi · dùng chung mọi đơn vị · tự dọn mỗi 6 giờ{n > 0 && n < 6 ? ' · dưới 6 tháng thì mục "dùng gần đây" chỉ còn số tháng này' : ''}</span>
      <button className="btn" onClick={save} disabled={String(o.usage_keep_months) === months} data-testid="ru-keep-save"><Save size={14} /> Lưu</button>
      {o.usage_keep_months > 0 && <button className="btn" onClick={purge} data-testid="ru-keep-purge">Dọn ngay</button>}
      <span className="grow" />
      <span className="muted">Đang lưu {o.usage_total.toLocaleString('vi-VN')} dòng{o.usage_oldest ? `, cũ nhất ${fmtDateTime(o.usage_oldest)}` : ''}</span>
    </div>
  );
}
