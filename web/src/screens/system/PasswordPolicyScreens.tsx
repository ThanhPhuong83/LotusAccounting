import { useCallback, useEffect, useMemo, useState } from 'react';
import { KeyRound, RefreshCw, Save, Undo2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime } from '../../lib/format';
import type { PasswordPolicy } from '../../lib/password';

type PwUser = {
  id: number; username: string; full_name: string | null; is_admin: boolean; is_active: boolean; role_name: string | null; changed_at: string;
  must_change: boolean; policy_ok: boolean | null; last_login_at: string | null; status: string; status_label: string; expires_at: string | null; days_left: number | null;
};

const BADGE: Record<string, string> = { ok: 'badge-ok', expiring: 'badge-info', expired: 'badge-err', weak: 'badge-err', must_change: 'badge-info' };

/** Hệ thống › Phiên đăng nhập › Mật khẩu (184): tình trạng mật khẩu từng tài khoản + chính sách mật khẩu. */
export function PasswordAdminPanel() {
  const [view, setView] = useState<'users' | 'policy'>('users');
  const [rows, setRows] = useState<PwUser[]>([]);
  const [filter, setFilter] = useState<'all' | 'attention'>('all');
  const [sel, setSel] = useState<PwUser | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    if (view !== 'users') return;
    setLoading(true);
    try {
      setRows(await get<PwUser[]>('/admin/login-security/password/users'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [view]);
  useEffect(() => {
    setSel(null);
    void load();
  }, [load]);

  async function require(u: PwUser, on: boolean) {
    const msg = on
      ? `Yêu cầu ${u.username} đổi mật khẩu ở lần đăng nhập tới? Phiên đang dùng không bị kết thúc.`
      : `Bỏ yêu cầu đổi mật khẩu của ${u.username}?`;
    if (!(await confirmDialog(msg, { okText: on ? 'Yêu cầu đổi' : 'Bỏ yêu cầu' }))) return;
    try {
      await post(`/admin/login-security/password/users/${u.id}/require-change`, { require: on });
      toast(on ? 'Đã yêu cầu đổi mật khẩu.' : 'Đã bỏ yêu cầu.');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const cols = useMemo<Column<PwUser>[]>(() => [
    { key: 'username', title: 'Tên đăng nhập', width: 130 },
    { key: 'full_name', title: 'Họ tên', width: 180 },
    { key: 'role_name', title: 'Vai trò', width: 140, value: (r) => (r.is_admin ? 'Quản trị' + (r.role_name ? ` · ${r.role_name}` : '') : r.role_name ?? '') },
    { key: 'status', title: 'Tình trạng', width: 190, value: (r) => r.status_label,
      render: (r) => <span className={'badge ' + (BADGE[r.status] ?? '')}>{r.status_label}</span> },
    { key: 'changed_at', title: 'Đổi lần cuối', width: 140, value: (r) => fmtDateTime(r.changed_at) },
    { key: 'expires_at', title: 'Hết hạn', width: 110, value: (r) => (r.expires_at ? fmtDate(r.expires_at) : 'Không hết hạn') },
    { key: 'days_left', title: 'Còn (ngày)', width: 90, align: 'right', value: (r) => (r.days_left === null ? '' : String(r.days_left)),
      cellClass: (r) => (r.days_left !== null && r.days_left <= 0 ? 'text-err' : undefined) },
    { key: 'policy_ok', title: 'Đạt chính sách', width: 120,
      value: (r) => (r.policy_ok === null ? 'Chưa kiểm' : r.policy_ok ? 'Đạt' : 'Không đạt'), cellClass: (r) => (r.policy_ok === false ? 'text-err' : undefined) },
    { key: 'last_login_at', title: 'Đăng nhập gần nhất', width: 140, value: (r) => fmtDateTime(r.last_login_at) },
    { key: 'is_active', title: 'Hoạt động', width: 90, value: (r) => (r.is_active ? '' : 'Ngừng') },
  ], []);
  const shown = filter === 'all' ? rows : rows.filter((r) => r.status !== 'ok');

  return (
    <div className="split" data-testid="pw-admin">
      <div className="toolbar">
        <div className="panel-tabs">
          {([['users', 'Tài khoản'], ['policy', 'Chính sách mật khẩu']] as const).map(([k, l]) => (
            <button key={k} className={'tab' + (view === k ? ' on' : '')} data-testid={`pw-view-${k}`} onClick={() => setView(k)}>{l}</button>
          ))}
        </div>
        {view === 'users' && <>
          <select className="inp" style={{ width: 220 }} value={filter} onChange={(e) => setFilter(e.target.value as typeof filter)} data-testid="pw-filter">
            <option value="all">Tất cả tài khoản</option><option value="attention">Cần chú ý (hết hạn, không đạt, phải đổi)</option>
          </select>
          <button className="btn" disabled={!sel || sel.must_change} onClick={() => sel && require(sel, true)} data-testid="pw-require"><KeyRound size={15} /> Yêu cầu đổi mật khẩu</button>
          <button className="btn" disabled={!sel || !sel.must_change} onClick={() => sel && require(sel, false)}><Undo2 size={15} /> Bỏ yêu cầu</button>
          <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
          <span className="muted small">{rows.filter((r) => r.status !== 'ok').length} / {rows.length} tài khoản cần chú ý.
            "Đạt chính sách" kiểm ở lần đăng nhập gần nhất.</span>
        </>}
      </div>
      <div className="grow" style={{ minHeight: 0, display: 'flex', flexDirection: 'column' }}>
        {view === 'users' && <DataGrid rows={shown} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
          storageKey="pw-users" exportName="Tinh trang mat khau" emptyText="Không có tài khoản" />}
        {view === 'policy' && <PasswordPolicyForm />}
      </div>
    </div>
  );
}

function PasswordPolicyForm() {
  const [p, setP] = useState<PasswordPolicy | null>(null);
  const [rules, setRules] = useState('');
  const [common, setCommon] = useState(0);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<{ policy: PasswordPolicy; rules: string; common_count: number }>('/admin/login-security/password-policy')
      .then((r) => { setP(r.policy); setRules(r.rules); setCommon(r.common_count); })
      .catch((e) => toast(errorText(e), 'error'));
  }, []);
  if (!p) return null;
  const set = (x: Partial<PasswordPolicy>) => setP({ ...p, ...x });
  const num = (k: keyof PasswordPolicy, label: string, help: string) => (
    <label className="fld"><span>{label}</span>
      <input className="inp" type="number" data-testid={`pp-${k}`} value={Number(p[k])} onChange={(e) => set({ [k]: Number(e.target.value) } as Partial<PasswordPolicy>)} />
      <span className="muted small">{help}</span></label>
  );
  const chk = (k: keyof PasswordPolicy, label: string) => (
    <label className="fld-check"><input type="checkbox" data-testid={`pp-${k}`} checked={Boolean(p[k])} onChange={(e) => set({ [k]: e.target.checked } as Partial<PasswordPolicy>)} /> {label}</label>
  );
  async function save() {
    setBusy(true);
    try {
      const r = await put<{ rules: string }>('/admin/login-security/password-policy', p);
      setRules(r.rules);
      toast('Đã lưu chính sách mật khẩu.');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="page-pad" style={{ maxWidth: 900 }} data-testid="pp-form">
      <div className="form-grid">
        {num('min_length', 'Độ dài tối thiểu (ký tự)', `8–64. Tối đa ${p.max_length} ký tự.`)}
        {num('expire_days', 'Hết hạn sau (ngày)', '0 = không hết hạn; tối đa 365.')}
        {num('remind_days', 'Nhắc trước khi hết hạn (ngày)', '1–60, nhỏ hơn số ngày hết hạn.')}
        {num('history', 'Không dùng lại số mật khẩu gần nhất', '0 = không cấm; tối đa 24 (tính cả mật khẩu đang dùng).')}
      </div>
      <div className="card" style={{ marginTop: 10 }}>
        <div className="card-title">Mật khẩu phải có</div>
        <div style={{ display: 'flex', gap: 18, flexWrap: 'wrap' }}>
          {chk('require_letter', 'Chữ cái')}
          {chk('require_upper', 'Chữ hoa')}
          {chk('require_lower', 'Chữ thường')}
          {chk('require_digit', 'Chữ số')}
          {chk('require_special', 'Ký tự đặc biệt (! @ # $ % …)')}
        </div>
      </div>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 6, marginTop: 10 }}>
        {chk('block_common', `Chặn mật khẩu phổ biến (danh sách ${common.toLocaleString('vi-VN')} mật khẩu hay bị dò, kể cả khi thêm số / ký tự ở đầu hoặc cuối như "Admin@123")`)}
        {chk('force_change', 'Mật khẩu do quản trị đặt (thêm người dùng, đặt lại mật khẩu): mặc định bắt đổi ở lần đăng nhập đầu — quản trị bỏ chọn được từng lần')}
      </div>
      <div className="check-strip ok" style={{ marginTop: 10 }} data-testid="pp-rules">Đang áp dụng: {rules}</div>
      <div className="muted small" style={{ marginTop: 8 }}>
        Chính sách áp dụng khi đặt mật khẩu mới. Mật khẩu đang dùng không đạt chính sách mới hoặc đã hết hạn: người dùng được nhắc đổi sau khi đăng nhập, vẫn vào được.
        Tài khoản có từ trước khi có chính sách mật khẩu tính hạn từ lúc nâng cấp.
      </div>
      <button className="btn btn-primary" style={{ marginTop: 10 }} disabled={busy} data-testid="pp-save" onClick={save}><Save size={14} /> Lưu</button>
    </div>
  );
}
