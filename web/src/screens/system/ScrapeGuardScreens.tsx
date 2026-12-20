import { useEffect, useState } from 'react';
import { Plus, RefreshCw, RotateCcw, Save, ShieldAlert, Trash2, TriangleAlert } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, isoToday } from '../../lib/format';
import { deviceOf } from './LoginSessionsScreen';

type Range = { range: string; note: string | null };
type Guard = {
  enabled: boolean; user_per_minute: number; ip_per_minute: number; window_minutes: number; read_limit: number; detail_limit: number;
  end_session: boolean; notify: boolean; block_bots: boolean; bot_agents: string[]; exempt_ranges: Range[]; export_rows_per_day: number; export_stamp: boolean;
  export_files_per_day: number; stamp_forms: boolean; honey_end_session: boolean; honey_entities: Record<string, string>;
  emergency_disabled: boolean; current_ip: string | null; last24h: Record<string, number>; kinds: Record<string, string>; actions: Record<string, string>;
  limits: { bots: number; ranges: number };
};
type Ev = {
  id: number; at: string; kind: string; kind_label: string; action: string; action_label: string; username: string | null; full_name: string | null;
  company_code: string | null; ip: string | null; user_agent: string | null; path: string | null; count: number; limit: number; detail: string | null; notified: boolean;
};
type Usage = { user_id: number; username: string; full_name: string | null; rows: number; files: number };

const ACTION_CLS: Record<string, string> = { throttle: 'badge-warn', alert: 'badge-warn', end_session: 'badge-err', block: 'badge-info', reject: 'badge-warn' };
const n0 = (v: number) => v.toLocaleString('vi-VN');
const lines = (s: string) => s.split(/[\n,;]/).map((x) => x.trim()).filter(Boolean);

const evCols: Column<Ev>[] = [
  { key: 'at', title: 'Lúc', width: 140, value: (r) => fmtDateTime(r.at) },
  { key: 'kind_label', title: 'Loại', width: 230 },
  { key: 'action_label', title: 'Xử lý', width: 120, render: (r) => <span className={'badge ' + (ACTION_CLS[r.action] ?? '')}>{r.action_label}</span> },
  { key: 'username', title: 'Tài khoản', width: 120 },
  { key: 'full_name', title: 'Họ tên', width: 150 },
  { key: 'company_code', title: 'Đơn vị', width: 80 },
  { key: 'ip', title: 'Địa chỉ IP', width: 120 },
  { key: 'count', title: 'Số lượt', width: 90, type: 'number' },
  { key: 'limit', title: 'Ngưỡng', width: 90, type: 'number' },
  { key: 'detail', title: 'Chi tiết', width: 260 },
  { key: 'path', title: 'Đường dẫn', width: 220 },
  { key: 'device', title: 'Thiết bị', width: 150, value: (r) => deviceOf(r.user_agent), render: (r) => <span title={r.user_agent ?? ''}>{deviceOf(r.user_agent) || (r.user_agent ?? '')}</span> },
];

/**
 * Chống quét dữ liệu (236): giới hạn tốc độ theo tài khoản / IP, phát hiện đọc bất thường (email quản trị, tuỳ chọn kết thúc phiên),
 * chặn bot AI theo User-Agent, dải IP miễn, hạn mức xuất mỗi ngày + dấu người xuất; nhật ký sự kiện và số dòng đã xuất trong ngày.
 */
export function ScrapeGuardPanel() {
  const [d, setD] = useState<Guard | null>(null);
  const [bots, setBots] = useState('');
  const [ranges, setRanges] = useState('');
  const [busy, setBusy] = useState(false);
  const [from, setFrom] = useState<string | null>(isoToday().slice(0, 8) + '01');
  const [to, setTo] = useState<string | null>(isoToday());
  const [kind, setKind] = useState('');
  const [events, setEvents] = useState<Ev[]>([]);
  const [usage, setUsage] = useState<Usage[]>([]);
  const [loading, setLoading] = useState(false);

  const load = () => get<Guard>('/admin/login-security/scrape-guard').then((x) => {
    setD(x);
    setBots(x.bot_agents.join('\n'));
    setRanges(x.exempt_ranges.map((r) => r.range).join('\n'));
  }).catch((e) => toast(errorText(e), 'error'));
  const loadEvents = async () => {
    setLoading(true);
    try {
      const [ev, us] = await Promise.all([
        get<Ev[]>('/admin/login-security/scrape-guard/events', { from, to, kind: kind || null }),
        get<Usage[]>('/admin/login-security/scrape-guard/exports'),
      ]);
      setEvents(ev);
      setUsage(us);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, []);
  useEffect(() => { loadEvents(); }, [from, to, kind]);
  if (!d) return null;

  const set = (x: Partial<Guard>) => setD({ ...d, ...x });
  const num = (k: keyof Guard, label: string, testid: string, hint: string) => (
    <label className="fld" style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
      <span>{label}</span>
      <input className="inp num" type="number" min={0} style={{ width: 150 }} data-testid={testid} value={d[k] as number}
        onChange={(e) => set({ [k]: Number(e.target.value) } as Partial<Guard>)} />
      <span className="muted small">{hint}</span>
    </label>
  );

  async function save() {
    setBusy(true);
    try {
      await put('/admin/login-security/scrape-guard', {
        enabled: d!.enabled, user_per_minute: d!.user_per_minute, ip_per_minute: d!.ip_per_minute, window_minutes: d!.window_minutes,
        read_limit: d!.read_limit, detail_limit: d!.detail_limit, end_session: d!.end_session, notify: d!.notify, block_bots: d!.block_bots,
        bot_agents: lines(bots), exempt_ranges: lines(ranges).map((range) => ({ range, note: null })),
        export_rows_per_day: d!.export_rows_per_day, export_stamp: d!.export_stamp,
        export_files_per_day: d!.export_files_per_day, stamp_forms: d!.stamp_forms, honey_end_session: d!.honey_end_session,
      });
      toast(d!.enabled ? 'Đã lưu — chống quét dữ liệu đang bật.' : 'Đã lưu (chống quét dữ liệu đang tắt).');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  async function reset() {
    if (!(await confirmDialog(<>Xoá mọi bộ đếm lượt gọi / lượt đọc hiện tại? Dùng sau khi đã xử lý một tài khoản bị tạm chặn. Nhật ký sự kiện giữ nguyên.</>, { okText: 'Đặt lại' }))) return;
    try {
      await post('/admin/login-security/scrape-guard/reset', {});
      toast('Đã đặt lại bộ đếm.');
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <div className="page-pad" style={{ maxWidth: 1200, display: 'flex', flexDirection: 'column', gap: 10 }} data-testid="sg-form">
      {d.emergency_disabled && (
        <div className="einv-bar warn" data-testid="sg-emergency"><TriangleAlert size={15} /> Máy chủ đang đặt ScrapeGuard__Disabled=true — chống quét dữ liệu không có hiệu lực cho tới khi bỏ biến này và khởi động lại.</div>
      )}
      <div className="card">
        <label className="fld-check" style={{ display: 'flex' }}><input type="checkbox" data-testid="sg-enabled" checked={d.enabled} onChange={(e) => set({ enabled: e.target.checked })} />
          <ShieldAlert size={15} style={{ margin: '0 4 0 2' }} /> Bật chống quét dữ liệu (giới hạn tốc độ, phát hiện đọc bất thường, chặn bot, hạn mức xuất)</label>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginTop: 8 }} data-testid="sg-stats">
          <span className="muted small">24 giờ qua:</span>
          {Object.entries(d.kinds).map(([k, label]) => (
            <span key={k} className={'badge ' + (d.last24h[k] ? 'badge-warn' : '')} data-testid={`sg-stat-${k}`}>{label}: {n0(d.last24h[k] ?? 0)}</span>
          ))}
        </div>
        <div className="muted small" style={{ marginTop: 8 }}>
          Phần mềm đã yêu cầu đăng nhập và phân quyền cho mọi dữ liệu; lớp này chặn việc dùng một tài khoản hợp lệ (hoặc công cụ / AI điều khiển tài khoản đó) để kéo
          hàng loạt dữ liệu trong quyền của mình. Bộ đếm nằm trong bộ nhớ của máy chủ (khởi động lại thì đếm lại từ đầu).
        </div>
      </div>

      <div className="card">
        <div className="card-title">Giới hạn tốc độ gọi (vượt → tạm chặn vài giây, mã 429)</div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 24 }}>
          {num('user_per_minute', 'Lượt / phút mỗi tài khoản', 'sg-user-rate', '0 = không giới hạn; tối thiểu 60')}
          {num('ip_per_minute', 'Lượt / phút mỗi địa chỉ IP', 'sg-ip-rate', 'Kể cả chưa đăng nhập; tối thiểu 120')}
        </div>
        <div className="muted small" style={{ marginTop: 6 }}>Mở một màn hình thường gọi 5–30 lượt; người thao tác tay hiếm khi vượt 200 lượt / phút. Nhiều người dùng chung IP văn phòng thì đặt giới hạn IP cao hơn.</div>
      </div>

      <div className="card">
        <div className="card-title">Phát hiện đọc dữ liệu bất thường</div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 24 }}>
          {num('window_minutes', 'Cửa sổ (phút)', 'sg-window', '1–60 phút')}
          {num('read_limit', 'Lượt đọc dữ liệu trong cửa sổ', 'sg-read', '0 = tắt; mọi lượt xem danh sách, báo cáo, chi tiết')}
          {num('detail_limit', 'Lượt mở từng bản ghi trong cửa sổ', 'sg-detail', '0 = tắt; mở chứng từ / khách hàng… theo mã số')}
        </div>
        <label className="fld-check" style={{ display: 'flex', marginTop: 8 }}><input type="checkbox" data-testid="sg-notify" checked={d.notify} onChange={(e) => set({ notify: e.target.checked })} />
          Gửi email cảnh báo cho quản trị (người nhận như Nhật ký lỗi hệ thống; mỗi phút gom một thư)</label>
        <label className="fld-check" style={{ display: 'flex', marginTop: 6 }}><input type="checkbox" data-testid="sg-end-session" checked={d.end_session} onChange={(e) => set({ end_session: e.target.checked })} />
          Kết thúc phiên đăng nhập khi phát hiện (người dùng phải đăng nhập lại; lý do ghi ở Lịch sử đăng nhập)</label>
        <label className="fld-check" style={{ display: 'flex', marginTop: 6 }}><input type="checkbox" data-testid="sg-honey-end" checked={d.honey_end_session} onChange={(e) => set({ honey_end_session: e.target.checked })} />
          Mở bản ghi mồi (khai báo ở dưới) thì kết thúc phiên ngay — không chờ vượt ngưỡng</label>
      </div>

      <div className="card">
        <div className="card-title">Bot / trình thu thập dữ liệu AI</div>
        <label className="fld-check" style={{ display: 'flex' }}><input type="checkbox" data-testid="sg-block-bots" checked={d.block_bots} onChange={(e) => set({ block_bots: e.target.checked })} />
          Chặn (mã 403) yêu cầu có User-Agent chứa một trong các mẫu dưới (không phân biệt hoa thường)</label>
        <textarea className="inp" rows={5} style={{ width: '100%', marginTop: 6, fontFamily: 'monospace' }} data-testid="sg-bots" value={bots} onChange={(e) => setBots(e.target.value)} />
        <div className="muted small">Mỗi dòng một mẫu, tối đa {d.limits.bots}. Bot tự khai tên mới chặn được theo cách này; công cụ giả trình duyệt thường được phát hiện nhờ tốc độ / khối lượng đọc ở trên.
          Trang web còn có robots.txt và thẻ noindex; máy chủ web (nginx) chặn thêm theo danh sách gốc.</div>
      </div>

      <div className="card">
        <div className="card-title">Dải IP miễn giới hạn tốc độ / phát hiện</div>
        <textarea className="inp" rows={3} style={{ width: '100%', fontFamily: 'monospace' }} data-testid="sg-ranges" value={ranges} placeholder="vd 10.0.0.5 (máy chủ tích hợp HRM)"
          onChange={(e) => setRanges(e.target.value)} />
        <div className="muted small">Mỗi dòng một địa chỉ, CIDR hoặc khoảng IPv4; tối đa {d.limits.ranges}. Chỉ nên miễn máy chủ tích hợp nội bộ. Bạn đang truy cập từ <b data-testid="sg-current-ip">{d.current_ip ?? '?'}</b>.</div>
      </div>

      <div className="card">
        <div className="card-title">Xuất dữ liệu (Excel / PDF / CSV của lưới, báo cáo, BCTC, tờ khai, bảng kê, in hàng loạt, sao lưu Excel)</div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 24 }}>
          {num('export_rows_per_day', 'Số dòng tối đa mỗi tài khoản mỗi ngày', 'sg-export-limit', '0 = không giới hạn; tính theo ngày giờ Việt Nam')}
          {num('export_files_per_day', 'Số tệp tối đa mỗi tài khoản mỗi ngày', 'sg-export-files', '0 = không giới hạn; chặn kéo dữ liệu bằng nhiều tệp nhỏ')}
        </div>
        <label className="fld-check" style={{ display: 'flex', marginTop: 8 }}><input type="checkbox" data-testid="sg-stamp" checked={d.export_stamp} onChange={(e) => set({ export_stamp: e.target.checked })} />
          Ghi "Xuất bởi &lt;tài khoản&gt; lúc &lt;giờ&gt;" ở chân trang tệp Excel / PDF (truy được nguồn khi tệp bị phát tán)</label>
        <label className="fld-check" style={{ display: 'flex', marginTop: 4, marginLeft: 22 }}><input type="checkbox" data-testid="sg-stamp-forms" disabled={!d.export_stamp} checked={d.stamp_forms}
          onChange={(e) => set({ stamp_forms: e.target.checked })} />
          Ghi dấu cả lên biểu mẫu / báo cáo (BCTC, thuyết minh, tờ khai, bảng kê hoá đơn, biên bản đối chiếu)</label>
        <div className="muted small" style={{ marginLeft: 22 }}>Mặc định tắt vì các biểu mẫu này có thể nộp cơ quan thuế / ngân hàng. Chứng từ in hàng loạt và thư xác nhận công nợ chỉ tính hạn mức, không ghi dấu; tệp CSV không ghi dấu được (sẽ làm hỏng tệp khi nhập lại).</div>
      </div>

      <div style={{ display: 'flex', gap: 8 }}>
        <button className="btn btn-primary" disabled={busy} data-testid="sg-save" onClick={save}><Save size={14} /> Lưu</button>
        <button className="btn" data-testid="sg-reset" onClick={reset}><RotateCcw size={14} /> Đặt lại bộ đếm</button>
      </div>

      <RoleLimits ipPerMinute={d.ip_per_minute} general={d} />
      <Honeytokens entities={d.honey_entities} onChange={loadEvents} />

      <div className="card">
        <div className="card-title">Nhật ký sự kiện</div>
        <div className="toolbar" style={{ padding: 0, marginBottom: 6 }}>
          <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
            <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
          <select className="inp" style={{ width: 260 }} data-testid="sg-kind" value={kind} onChange={(e) => setKind(e.target.value)}>
            <option value="">Mọi loại</option>
            {Object.entries(d.kinds).map(([k, label]) => <option key={k} value={k}>{label}</option>)}
          </select>
          <button className="icon-btn" title="Làm tươi" onClick={() => { load(); loadEvents(); }}><RefreshCw size={16} /></button>
        </div>
        <div style={{ height: 360, display: 'flex', flexDirection: 'column' }} data-testid="sg-events">
          <DataGrid rows={events} columns={evCols} rowKey={(r) => r.id} loading={loading} storageKey="scrape-events"
            exportName={`Su kien chong quet ${from ?? ''} ${to ?? ''}`} emptyText="Không có sự kiện nào trong khoảng ngày" />
        </div>
      </div>

      <div className="card">
        <div className="card-title">Đã xuất hôm nay</div>
        <table className="mini-table" data-testid="sg-usage">
          <thead><tr><th>Tài khoản</th><th>Họ tên</th><th className="num">Số dòng</th><th className="num">Số tệp</th>{d.export_rows_per_day > 0 && <th className="num">% hạn mức</th>}</tr></thead>
          <tbody>
            {usage.map((u) => (
              <tr key={u.user_id}>
                <td>{u.username}</td><td>{u.full_name}</td><td className="num">{n0(u.rows)}</td><td className="num">{n0(u.files)}</td>
                {d.export_rows_per_day > 0 && <td className="num">{Math.round((u.rows * 100) / d.export_rows_per_day)}%</td>}
              </tr>
            ))}
            {usage.length === 0 && <tr><td colSpan={5} className="muted">Hôm nay chưa ai xuất dữ liệu.</td></tr>}
          </tbody>
        </table>
      </div>
    </div>
  );
}

type RoleRow = {
  role_id: number; code: string; name: string; users: number; user_per_minute: number | null; export_rows_per_day: number | null; export_files_per_day: number | null;
  updated_at: string | null; updated_by: string | null;
};
const numOrNull = (v: string) => (v.trim() === '' ? null : Number(v));
const showNum = (v: number | null) => (v === null ? '' : String(v));

/** Ngưỡng riêng theo vai trò (239): ô trống = theo mức chung, 0 = không giới hạn. */
function RoleLimits({ ipPerMinute, general }: { ipPerMinute: number; general: Guard }) {
  const [rows, setRows] = useState<RoleRow[]>([]);
  const [edit, setEdit] = useState<Record<number, [string, string, string]>>({});
  const load = () => get<RoleRow[]>('/admin/login-security/scrape-guard/role-limits').then((x) => {
    setRows(x);
    setEdit(Object.fromEntries(x.map((r) => [r.role_id, [showNum(r.user_per_minute), showNum(r.export_rows_per_day), showNum(r.export_files_per_day)]])));
  }).catch((e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);
  async function save(r: RoleRow) {
    const [u, rw, f] = edit[r.role_id];
    try {
      await put(`/admin/login-security/scrape-guard/role-limits/${r.role_id}`, { user_per_minute: numOrNull(u), export_rows_per_day: numOrNull(rw), export_files_per_day: numOrNull(f) });
      toast(u.trim() === '' && rw.trim() === '' && f.trim() === '' ? `Vai trò ${r.code} theo mức chung.` : `Đã lưu ngưỡng riêng của vai trò ${r.code}.`);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const cell = (r: RoleRow, i: 0 | 1 | 2, ph: string) => (
    <input className="inp num" style={{ width: 120 }} data-testid={`sg-role-${r.role_id}-${i}`} placeholder={ph} value={edit[r.role_id]?.[i] ?? ''}
      onChange={(e) => setEdit({ ...edit, [r.role_id]: Object.assign([...(edit[r.role_id] ?? ['', '', ''])], { [i]: e.target.value }) as [string, string, string] })} />
  );
  return (
    <div className="card" data-testid="sg-roles">
      <div className="card-title">Ngưỡng riêng theo vai trò</div>
      <div className="muted small" style={{ marginBottom: 6 }}>
        Ô trống = theo mức chung ở trên; 0 = không giới hạn. Ví dụ kế toán tổng hợp xuất nhiều báo cáo hơn nhân viên bán hàng. Lượt / phút của vai trò không vượt giới hạn theo IP
        ({ipPerMinute > 0 ? n0(ipPerMinute) : 'không giới hạn'}). Tài khoản quản trị không có vai trò thì theo mức chung.
      </div>
      <table className="mini-table">
        <thead><tr><th>Vai trò</th><th className="num">Người dùng</th><th>Lượt / phút</th><th>Dòng xuất / ngày</th><th>Tệp xuất / ngày</th><th>Cập nhật</th><th /></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.role_id}>
              <td>{r.code} — {r.name}</td><td className="num">{r.users}</td>
              <td>{cell(r, 0, `chung: ${n0(general.user_per_minute)}`)}</td>
              <td>{cell(r, 1, `chung: ${n0(general.export_rows_per_day)}`)}</td>
              <td>{cell(r, 2, `chung: ${n0(general.export_files_per_day)}`)}</td>
              <td className="small muted">{r.updated_at ? `${fmtDateTime(r.updated_at)} · ${r.updated_by ?? ''}` : ''}</td>
              <td><button className="btn btn-sm" data-testid={`sg-role-save-${r.role_id}`} onClick={() => save(r)}><Save size={13} /> Lưu</button></td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

type HoneyRow = {
  id: number; company_id: number; company_code: string; entity: string; entity_label: string; entity_id: number; label: string; note: string | null;
  created_at: string; created_by: string | null; has_activity: boolean; hits: number; last_hit: string | null;
};

/** Bản ghi mồi (239): đối tượng / mặt hàng / khách tiềm năng không ai cần mở — mở chi tiết hoặc tra cứu theo mã thì ghi sự kiện, email cảnh báo. */
function Honeytokens({ entities, onChange }: { entities: Record<string, string>; onChange: () => void }) {
  const [rows, setRows] = useState<HoneyRow[]>([]);
  const [companies, setCompanies] = useState<{ id: number; code: string; name: string }[]>([]);
  const [f, setF] = useState({ company_id: 0, entity: 'partner', code: '', note: '' });
  const load = () => get<HoneyRow[]>('/admin/login-security/scrape-guard/honeytokens').then(setRows).catch((e) => toast(errorText(e), 'error'));
  useEffect(() => {
    load();
    get<{ id: number; code: string; name: string }[]>('/companies').then((c) => { setCompanies(c); if (c.length) setF((x) => ({ ...x, company_id: x.company_id || c[0].id })); },
      (e) => toast(errorText(e), 'error'));
  }, []);
  async function add() {
    try {
      await post('/admin/login-security/scrape-guard/honeytokens', { company_id: f.company_id, entity: f.entity, code: f.code, note: f.note || null });
      toast('Đã thêm bản ghi mồi.');
      setF({ ...f, code: '', note: '' });
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: HoneyRow) {
    if (!(await confirmDialog(<>Bỏ bản ghi mồi <b>{r.label}</b>? Bản ghi gốc giữ nguyên, chỉ không theo dõi nữa.</>, { okText: 'Bỏ' }))) return;
    try {
      await del(`/admin/login-security/scrape-guard/honeytokens/${r.id}`);
      await load();
      onChange();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <div className="card" data-testid="sg-honey">
      <div className="card-title">Bản ghi mồi</div>
      <div className="muted small" style={{ marginBottom: 6 }}>
        Tạo một đối tượng / mặt hàng / khách tiềm năng giả (tên giống thật, không phát sinh nghiệp vụ, nhân viên không cần mở) rồi khai báo ở đây. Bản ghi vẫn hiện trong danh sách như
        mọi bản ghi khác; ai mở chi tiết hoặc tra cứu theo mã bản ghi này (thường là công cụ / AI đang dò từng bản ghi) thì phần mềm ghi sự kiện và email cảnh báo quản trị — áp cho mọi tài khoản (cả quản trị), kể cả từ dải IP miễn.
        Bản ghi có phát sinh nghiệp vụ dễ bị mở nhầm khi làm việc bình thường — nên chọn bản ghi không phát sinh.
      </div>
      <div className="toolbar" style={{ padding: 0, marginBottom: 6, flexWrap: 'wrap' }}>
        <select className="inp" style={{ width: 220 }} data-testid="sg-honey-company" value={f.company_id} onChange={(e) => setF({ ...f, company_id: Number(e.target.value) })}>
          {companies.map((c) => <option key={c.id} value={c.id}>{c.code} — {c.name}</option>)}
        </select>
        <select className="inp" style={{ width: 240 }} data-testid="sg-honey-entity" value={f.entity} onChange={(e) => setF({ ...f, entity: e.target.value })}>
          {Object.entries(entities).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </select>
        <input className="inp" style={{ width: 140 }} placeholder="Mã" data-testid="sg-honey-code" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} />
        <input className="inp" style={{ width: 260 }} placeholder="Ghi chú (tuỳ chọn)" data-testid="sg-honey-note" value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
        <button className="btn" data-testid="sg-honey-add" disabled={!f.code.trim() || !f.company_id} onClick={add}><Plus size={14} /> Thêm</button>
      </div>
      <table className="mini-table" data-testid="sg-honey-list">
        <thead><tr><th>Đơn vị</th><th>Loại</th><th>Bản ghi</th><th>Ghi chú</th><th className="num">Lần bị mở</th><th>Lần cuối</th><th /></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td>{r.company_code}</td><td>{r.entity_label}</td>
              <td>{r.label}{r.has_activity && <span className="badge badge-warn" style={{ marginLeft: 6 }} title="Bản ghi có phát sinh nghiệp vụ — dễ bị mở nhầm">có phát sinh</span>}</td>
              <td>{r.note}</td>
              <td className="num">{r.hits > 0 ? <span className="badge badge-err">{n0(r.hits)}</span> : 0}</td>
              <td className="small">{r.last_hit ? fmtDateTime(r.last_hit) : ''}</td>
              <td><button className="icon-btn" title="Bỏ bản ghi mồi" data-testid={`sg-honey-del-${r.id}`} onClick={() => remove(r)}><Trash2 size={14} /></button></td>
            </tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={7} className="muted">Chưa có bản ghi mồi.</td></tr>}
        </tbody>
      </table>
    </div>
  );
}
