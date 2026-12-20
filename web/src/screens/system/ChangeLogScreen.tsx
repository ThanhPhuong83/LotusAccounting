import { useEffect, useState } from 'react';
import { Eraser, RefreshCw, Save, Search } from 'lucide-react';
import { ChangeGroups, type ChangeGroup } from '../../components/ChangeHistory';
import { DateInput } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, isoToday } from '../../lib/format';

type Data = { groups: ChangeGroup[]; truncated: boolean; tables: { code: string; label: string }[] };
type Settings = { retention_years: number; updated_at: string | null; total: number; oldest: string | null };
type UserRow = { id: number; username: string; full_name: string };

/** Nhật ký thay đổi dữ liệu (191): ai sửa trường nào, giá trị cũ → mới — danh mục, cấu hình, chứng từ. Quản trị. */
export function ChangeLogScreen() {
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 7); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [table, setTable] = useState('');
  const [userId, setUserId] = useState('');
  const [op, setOp] = useState('');
  const [q, setQ] = useState('');
  const [data, setData] = useState<Data | null>(null);
  const [users, setUsers] = useState<UserRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [s, setS] = useState<Settings | null>(null);
  const [years, setYears] = useState(0);

  async function load() {
    setLoading(true);
    try {
      setData(await get<Data>('/admin/change-log', { from, to, table: table || null, user_id: userId || null, op: op || null, q: q.trim() || null }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  const loadSettings = () => get<Settings>('/admin/change-log/settings').then((x) => { setS(x); setYears(x.retention_years); }).catch(() => undefined);
  useEffect(() => {
    load();
    loadSettings();
    get<UserRow[]>('/users').then(setUsers).catch(() => setUsers([]));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  async function saveYears() {
    try {
      await put('/admin/change-log/settings', { retention_years: years });
      toast(years === 0 ? 'Đã đặt giữ nhật ký thay đổi mãi.' : `Đã đặt giữ nhật ký thay đổi ${years} năm.`);
      loadSettings();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function purge() {
    if (!(await confirmDialog(<>Xoá ngay nhật ký thay đổi cũ hơn <b>{s?.retention_years} năm</b>? Không khôi phục được.</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      const r = await post<{ deleted: number }>('/admin/change-log/purge');
      toast(`Đã xoá ${r.deleted} dòng nhật ký quá hạn.`);
      loadSettings();
    } catch (e) { toast(errorText(e), 'error'); }
  }

  return (
    <div className="split">
      <div className="toolbar from-inv-bar" style={{ flexWrap: 'wrap' }}>
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select aria-label="Bảng dữ liệu" className="inp" style={{ width: 210 }} value={table} onChange={(e) => setTable(e.target.value)} data-testid="cl-table">
          <option value="">Mọi loại dữ liệu</option>
          {data?.tables.map((t) => <option key={t.code} value={t.code}>{t.label}</option>)}
        </select>
        <select aria-label="Người thao tác" className="inp" style={{ width: 190 }} value={userId} onChange={(e) => setUserId(e.target.value)} data-testid="cl-user">
          <option value="">Mọi người dùng</option>
          {users.map((u) => <option key={u.id} value={u.id}>{u.username} — {u.full_name}</option>)}
        </select>
        <select aria-label="Thao tác" className="inp" style={{ width: 120 }} value={op} onChange={(e) => setOp(e.target.value)} data-testid="cl-op">
          <option value="">Mọi thao tác</option><option value="I">Thêm</option><option value="U">Sửa</option><option value="D">Xoá</option>
        </select>
        <input className="inp" style={{ width: 200 }} placeholder="Tìm giá trị / mã bản ghi" value={q} onChange={(e) => setQ(e.target.value)}
          onKeyDown={(e) => e.key === 'Enter' && load()} data-testid="cl-q" />
        <button className="btn btn-primary" onClick={load} disabled={loading} data-testid="cl-search"><Search size={15} /> Xem</button>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 10, maxWidth: 1200 }}>
          {s && (
            <div className="card" data-testid="cl-settings" style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
              <span>Đang lưu <b>{s.total.toLocaleString('vi-VN')}</b> thay đổi{s.oldest ? `, cũ nhất ${fmtDateTime(s.oldest)}` : ''}.</span>
              <span className="grow" />
              <label className="tb-field">Giữ <input className="inp" type="number" min={0} max={100} style={{ width: 70 }} value={years}
                onChange={(e) => setYears(Number(e.target.value))} data-testid="cl-years" /> năm <span className="muted small">(0 = giữ mãi)</span></label>
              <button className="btn btn-sm" onClick={saveYears} disabled={years === s.retention_years} data-testid="cl-years-save"><Save size={13} /> Lưu</button>
              <button className="btn btn-sm" onClick={purge} disabled={s.retention_years === 0} title="Xoá ngay nhật ký quá số năm giữ"><Eraser size={13} /> Xoá quá hạn</button>
            </div>
          )}
          {data && <ChangeGroups groups={data.groups} showRecord />}
          {data?.truncated && <div className="muted small">Kết quả nhiều — chỉ hiện các thay đổi gần nhất; thu hẹp khoảng ngày hoặc bộ lọc.</div>}
        </div>
      </div>
    </div>
  );
}
