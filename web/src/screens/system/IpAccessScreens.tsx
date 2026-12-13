import { useEffect, useState } from 'react';
import { Plus, Save, Search, Trash2, TriangleAlert } from 'lucide-react';
import { toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';

type Range = { range: string; note: string | null };
type RoleRow = { id: number; code: string; name: string; users: number; exempt: boolean; ranges: Range[] };
type IpPolicy = {
  enabled: boolean; admins_exempt: boolean; ranges: Range[]; roles: RoleRow[]; admins: number;
  current_ip: string | null; emergency_disabled: boolean; limits: { ranges: number; note: number };
};
type TestResult = { ip: string; common: boolean; admins: boolean; no_role: boolean; roles: { id: number; name: string; allowed: boolean }[] };

/** Dải riêng của vai trò nhập một ô: phân tách bằng dấu phẩy / xuống dòng. */
const splitRanges = (s: string): Range[] => s.split(/[,\n;]/).map((x) => x.trim()).filter(Boolean).map((range) => ({ range, note: null }));

/** Giới hạn IP (188): dải chung, miễn quản trị, theo vai trò (miễn / thêm dải), thử một địa chỉ. */
export function IpAccessPanel() {
  const [d, setD] = useState<IpPolicy | null>(null);
  const [roleText, setRoleText] = useState<Record<number, string>>({});
  const [busy, setBusy] = useState(false);
  const [testIp, setTestIp] = useState('');
  const [result, setResult] = useState<TestResult | null>(null);

  const load = () => get<IpPolicy>('/admin/login-security/ip-policy').then((x) => {
    setD(x);
    setRoleText(Object.fromEntries(x.roles.map((r) => [r.id, r.ranges.map((g) => g.range).join(', ')])));
    setTestIp((t) => t || x.current_ip || '');
  }).catch((e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);
  if (!d) return null;

  const set = (x: Partial<IpPolicy>) => setD({ ...d, ...x });
  const setRange = (i: number, x: Partial<Range>) => set({ ranges: d.ranges.map((r, j) => (j === i ? { ...r, ...x } : r)) });
  const setRole = (id: number, x: Partial<RoleRow>) => set({ roles: d.roles.map((r) => (r.id === id ? { ...r, ...x } : r)) });
  const body = () => ({
    enabled: d.enabled, admins_exempt: d.admins_exempt, ranges: d.ranges,
    roles: d.roles.map((r) => ({ role_id: r.id, exempt: r.exempt, ranges: splitRanges(roleText[r.id] ?? '') })),
  });

  async function save() {
    setBusy(true);
    try {
      await put('/admin/login-security/ip-policy', body());
      toast(d!.enabled ? 'Đã lưu và bật giới hạn IP.' : 'Đã lưu (giới hạn IP đang tắt).');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  async function test() {
    try {
      setResult(await post<TestResult>('/admin/login-security/ip-policy/test', { ip: testIp, policy: body() }));
    } catch (e) {
      setResult(null);
      toast(errorText(e), 'error');
    }
  }

  const yes = (b: boolean) => <span className={'badge ' + (b ? 'badge-ok' : 'badge-err')}>{b ? 'Được' : 'Bị chặn'}</span>;
  return (
    <div className="page-pad" style={{ maxWidth: 1100, display: 'flex', flexDirection: 'column', gap: 10 }} data-testid="ip-form">
      {d.emergency_disabled && (
        <div className="einv-bar warn" data-testid="ip-emergency"><TriangleAlert size={15} /> Máy chủ đang đặt IpAccess__Disabled=true — giới hạn IP không có hiệu lực cho tới khi bỏ biến này và khởi động lại.</div>
      )}
      <div className="card">
        <label className="fld-check" style={{ display: 'flex' }}><input type="checkbox" data-testid="ip-enabled" checked={d.enabled} onChange={(e) => set({ enabled: e.target.checked })} />
          Chỉ cho dùng phần mềm từ các dải IP được phép (văn phòng, VPN)</label>
        <label className="fld-check" style={{ display: 'flex', marginTop: 6 }}><input type="checkbox" data-testid="ip-admins" checked={d.admins_exempt} onChange={(e) => set({ admins_exempt: e.target.checked })} />
          Miễn giới hạn cho tài khoản quản trị ({d.admins} tài khoản)</label>
        <div className="muted small" style={{ marginTop: 8 }}>
          Kiểm khi đăng nhập (mọi cách đăng nhập) và ở mọi thao tác: ra ngoài dải thì phiên kết thúc, lần đăng nhập bị chặn ghi ở "Đăng nhập sai".
          Bạn đang truy cập từ <b data-testid="ip-current">{d.current_ip ?? '?'}</b> — phần mềm không cho lưu chính sách chặn chính bạn.
          Nếu đặt sau máy chủ web (nginx), địa chỉ lấy từ X-Forwarded-For của máy chủ web cùng máy.
        </div>
      </div>

      <div className="card">
        <div className="card-title">Dải IP chung</div>
        <table className="mini-table" data-testid="ip-ranges">
          <thead><tr><th style={{ width: 320 }}>Dải IP</th><th>Ghi chú</th><th style={{ width: 40 }} /></tr></thead>
          <tbody>
            {d.ranges.map((r, i) => (
              <tr key={i}>
                <td><input className="inp" data-testid={`ip-range-${i}`} value={r.range} placeholder="203.0.113.0/24" onChange={(e) => setRange(i, { range: e.target.value })} /></td>
                <td><input className="inp" data-testid={`ip-note-${i}`} value={r.note ?? ''} maxLength={d.limits.note} placeholder="Văn phòng Hà Nội" onChange={(e) => setRange(i, { note: e.target.value })} /></td>
                <td><button className="icon-btn" aria-label="Xoá dải" onClick={() => set({ ranges: d.ranges.filter((_, j) => j !== i) })}><Trash2 size={14} /></button></td>
              </tr>
            ))}
            {d.ranges.length === 0 && <tr><td colSpan={3} className="muted">Chưa có dải nào.</td></tr>}
          </tbody>
        </table>
        <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
          <button className="btn btn-sm" data-testid="ip-add" disabled={d.ranges.length >= d.limits.ranges} onClick={() => set({ ranges: [...d.ranges, { range: '', note: null }] })}><Plus size={13} /> Thêm dải</button>
          {d.current_ip && !d.ranges.some((r) => r.range === d.current_ip) && (
            <button className="btn btn-sm" data-testid="ip-add-current" onClick={() => set({ ranges: [...d.ranges, { range: d.current_ip!, note: 'Máy đang dùng' }] })}><Plus size={13} /> Thêm IP đang dùng ({d.current_ip})</button>
          )}
        </div>
        <div className="muted small" style={{ marginTop: 6 }}>
          Một địa chỉ (203.0.113.10), CIDR (203.0.113.0/24, 2001:db8::/32) hoặc khoảng IPv4 (192.168.1.10-192.168.1.50); tối đa {d.limits.ranges} dải.
        </div>
      </div>

      <div className="card">
        <div className="card-title">Theo vai trò</div>
        <table className="mini-table" data-testid="ip-roles">
          <thead><tr><th>Vai trò</th><th className="num" style={{ width: 90 }}>Người dùng</th><th style={{ width: 130 }}>Miễn giới hạn</th><th>Dải riêng thêm vào dải chung</th></tr></thead>
          <tbody>
            {d.roles.map((r) => (
              <tr key={r.id} data-testid={`ip-role-${r.code}`}>
                <td>{r.code} — {r.name}</td>
                <td className="num">{r.users}</td>
                <td><label className="fld-check"><input type="checkbox" data-testid={`ip-role-exempt-${r.code}`} checked={r.exempt} onChange={(e) => setRole(r.id, { exempt: e.target.checked })} /> Miễn</label></td>
                <td><input className="inp" data-testid={`ip-role-ranges-${r.code}`} disabled={r.exempt} value={roleText[r.id] ?? ''} placeholder="vd 198.51.100.0/24, 192.0.2.7"
                  onChange={(e) => setRoleText({ ...roleText, [r.id]: e.target.value })} /></td>
              </tr>
            ))}
          </tbody>
        </table>
        <div className="muted small" style={{ marginTop: 6 }}>Miễn: dùng được từ mọi nơi (vd ban giám đốc đi công tác). Dải riêng: người có vai trò này dùng được dải chung và dải riêng.</div>
      </div>

      <div className="card">
        <div className="card-title">Thử một địa chỉ (theo nội dung đang sửa, chưa cần lưu)</div>
        <div style={{ display: 'flex', gap: 8 }}>
          <input className="inp" style={{ width: 260 }} data-testid="ip-test-input" value={testIp} onChange={(e) => setTestIp(e.target.value)} placeholder="Địa chỉ IP" />
          <button className="btn" data-testid="ip-test" onClick={test}><Search size={14} /> Thử</button>
        </div>
        {result && (
          <div data-testid="ip-test-result" style={{ marginTop: 8 }}>
            <div>{result.ip}: dải chung {yes(result.common)} · tài khoản quản trị (chưa tính dải của vai trò) {yes(result.admins)} · người dùng không có vai trò {yes(result.no_role)}</div>
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, marginTop: 4 }}>
              {result.roles.map((r) => <span key={r.id}>{r.name} {yes(r.allowed)}</span>)}
            </div>
          </div>
        )}
      </div>

      <div><button className="btn btn-primary" disabled={busy} data-testid="ip-save" onClick={save}><Save size={14} /> Lưu</button></div>
    </div>
  );
}
