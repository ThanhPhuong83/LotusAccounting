import { useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, RotateCcw, ShieldCheck, Trash2, Undo2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { usePlants } from '../../lib/plants';
import { fmtDate, fmtDateTime } from '../../lib/format';
import { getSession } from '../../lib/session';

type Ref = { id: number; code: string; name: string };
type ScopeUser = {
  id: number; username: string; full_name: string; is_admin: boolean; is_active: boolean; role_name: string | null;
  warehouses: Ref[]; stat_codes: Ref[]; jobs: Ref[]; plants?: Ref[]; restricted: boolean;
};
type Rule = {
  id: number; code: string; name: string; perm_a: string; perm_b: string; risk: string | null; is_active: boolean; is_default: boolean;
  updated_at: string; updated_by_name: string | null;
};
type Violation = {
  user_id: number; username: string; full_name: string; is_admin: boolean; role_name: string | null;
  rule_id: number; rule_code: string; rule_name: string; perm_a: string; perm_b: string; risk: string | null;
  status: 'open' | 'accepted' | 'expired'; acceptance_id: number | null; reason: string | null; mitigation: string | null;
  expires_on: string | null; accepted_by_name: string | null; accepted_at: string | null;
};
type PermDef = { code: string; name: string };

const STATUS: Record<Violation['status'], string> = { open: 'Chưa xử lý', accepted: 'Đã chấp nhận rủi ro', expired: 'Hết hạn chấp nhận' };
const refs = (x: Ref[]) => x.map((r) => r.code).join(', ');

/** Phân quyền dữ liệu (kho / bộ phận / dự án theo người dùng) và xung đột quyền (phân tách nhiệm vụ) — 164. */
export function AccessControlScreen() {
  const [tab, setTab] = useState<'scope' | 'report' | 'rules'>('scope');
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="ac-tabs">
          <button className={tab === 'scope' ? 'on' : ''} onClick={() => setTab('scope')}>Phạm vi dữ liệu</button>
          <button className={tab === 'report' ? 'on' : ''} onClick={() => setTab('report')}>Người dùng vi phạm xung đột quyền</button>
          <button className={tab === 'rules' ? 'on' : ''} onClick={() => setTab('rules')}>Quy tắc xung đột quyền</button>
        </div>
      </div>
      {tab === 'scope' ? <ScopeTab /> : tab === 'report' ? <ReportTab /> : <RulesTab />}
    </div>
  );
}

// ================================================================ Phạm vi dữ liệu

function ScopeTab() {
  const [rows, setRows] = useState<ScopeUser[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<ScopeUser | null>(null);
  const [edit, setEdit] = useState<ScopeUser | null>(null);
  const load = async () => {
    setLoading(true);
    try {
      const r = await get<ScopeUser[]>('/data-scope/users');
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, []);
  const columns = useMemo<Column<ScopeUser>[]>(() => [
    { key: 'username', title: 'Tên đăng nhập', width: 130 },
    { key: 'full_name', title: 'Họ tên', width: 180 },
    { key: 'role_name', title: 'Vai trò', width: 150, value: (r) => (r.is_admin ? 'Quản trị hệ thống' : r.role_name ?? '') },
    { key: 'restricted', title: 'Phạm vi', width: 120, value: (r) => (r.is_admin ? 'Toàn quyền' : r.restricted ? 'Giới hạn' : 'Không giới hạn') },
    { key: 'warehouses', title: 'Kho', width: 180, value: (r) => refs([...(r.plants ?? []).map((p) => ({ ...p, code: `nhà máy ${p.code}` })), ...r.warehouses]) },
    { key: 'stat_codes', title: 'Bộ phận (mã thống kê)', width: 200, value: (r) => refs(r.stat_codes) },
    { key: 'jobs', title: 'Dự án (vụ việc)', width: 200, value: (r) => refs(r.jobs) },
    { key: 'is_active', title: 'Hoạt động', width: 80, align: 'center', value: (r) => (r.is_active ? 'Có' : 'Khoá') },
  ], []);
  return (
    <>
      <div className="toolbar">
        <button className="btn" disabled={!sel || sel.is_admin} onClick={() => sel && setEdit(sel)} data-testid="ds-edit"><Pencil size={14} /> Sửa phạm vi</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="grow" />
        <span className="muted small">Áp cho đơn vị đang làm việc. Chiều để trống = không giới hạn chiều đó.</span>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={setSel}
        onOpen={(r) => !r.is_admin && setEdit(r)} storageKey="sys-data-scope" exportName="pham-vi-du-lieu" />
      <div className="muted small" style={{ margin: 8 }}>
        Người bị giới hạn chỉ dùng: chứng từ tiền, phiếu kế toán, chứng từ mua / bán / kho, đơn hàng, đề nghị thu chi, tổng hợp nhập xuất tồn, thẻ kho.
        Mỗi dòng chứng từ phải gắn bộ phận / dự án trong phạm vi; kho trên dòng hàng phải thuộc phạm vi. Sổ sách, báo cáo tài chính, thuế, giá thành
        và báo cáo tổng hợp toàn đơn vị chỉ dành cho người không giới hạn. Mã thống kê cha gồm cả các mã con.
      </div>
      {edit && <ScopeDialog user={edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </>
  );
}

function CheckList({ title, items, value, onChange, testid }: { title: string; items: Ref[]; value: number[]; onChange: (v: number[]) => void; testid: string }) {
  const [q, setQ] = useState('');
  const shown = items.filter((i) => !q || `${i.code} ${i.name}`.toLowerCase().includes(q.toLowerCase()));
  return (
    <div className="fld" style={{ minWidth: 0 }}>
      <span>{title} ({value.length ? `${value.length} đã chọn` : 'không giới hạn'})</span>
      <input className="inp" placeholder="Tìm…" value={q} onChange={(e) => setQ(e.target.value)} />
      <div style={{ border: '1px solid var(--border)', borderRadius: 6, height: 220, overflow: 'auto', padding: 4 }} data-testid={testid}>
        {shown.map((i) => (
          <label key={i.id} style={{ display: 'flex', gap: 6, alignItems: 'center', padding: '2px 4px' }}>
            <input type="checkbox" checked={value.includes(i.id)}
              onChange={(e) => onChange(e.target.checked ? [...value, i.id] : value.filter((x) => x !== i.id))} />
            <b>{i.code}</b> <span className="muted">{i.name}</span>
          </label>
        ))}
        {shown.length === 0 && <div className="muted small">Không có.</div>}
      </div>
    </div>
  );
}

function ScopeDialog({ user, onClose, onSaved }: { user: ScopeUser; onClose: () => void; onSaved: () => void }) {
  const [wh, setWh] = useState<Ref[]>([]);
  const [sc, setSc] = useState<Ref[]>([]);
  const [jb, setJb] = useState<Ref[]>([]);
  const [w, setW] = useState(user.warehouses.map((x) => x.id));
  const [s, setS] = useState(user.stat_codes.map((x) => x.id));
  const [j, setJ] = useState(user.jobs.map((x) => x.id));
  const [pl, setPl] = useState((user.plants ?? []).map((x) => x.id));
  const multi = usePlants();
  const [err, setErr] = useState('');
  useEffect(() => {
    get<Ref[]>('/warehouses').then(setWh, () => setWh([]));
    get<Ref[]>('/stat-codes').then(setSc, () => setSc([]));
    get<Ref[]>('/jobs').then(setJb, () => setJb([]));
  }, []);
  async function save() {
    try {
      await put(`/data-scope/users/${user.id}`, { warehouse_ids: w, stat_code_ids: s, job_ids: j, plant_ids: pl });
      toast('Đã lưu phạm vi dữ liệu — áp dụng ngay từ thao tác kế tiếp của người dùng.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`Phạm vi dữ liệu — ${user.full_name} (${user.username})`} onClose={onClose} width={980}
      footer={<>{err ? <div className="form-error grow" data-testid="ds-err">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={() => { setW([]); setS([]); setJ([]); setPl([]); }}>Bỏ giới hạn</button>
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save} data-testid="ds-save">Lưu</button></>}>
      <div style={{ display: 'grid', gridTemplateColumns: `repeat(${multi.enabled ? 4 : 3}, minmax(0, 1fr))`, gap: 12 }}>
        {multi.enabled && <CheckList title="Nhà máy (mọi kho của nhà máy)" items={multi.plants} value={pl} onChange={setPl} testid="ds-plant" />}
        <CheckList title="Kho" items={wh} value={w} onChange={setW} testid="ds-wh" />
        <CheckList title="Bộ phận (mã thống kê)" items={sc} value={s} onChange={setS} testid="ds-sc" />
        <CheckList title="Dự án (vụ việc)" items={jb} value={j} onChange={setJ} testid="ds-job" />
      </div>
      <p className="muted small">
        Có giới hạn bộ phận / dự án: mọi dòng chứng từ, đề nghị phải gắn mã trong phạm vi. Có giới hạn kho: mọi kho trên dòng hàng phải thuộc phạm vi;
        chỉ giới hạn kho thì không lập được chứng từ tiền / phiếu kế toán / đề nghị thu chi (không có kho). Mọi lần đổi ghi nhật ký hệ thống.
      </p>
    </Dialog>
  );
}

// ================================================================ Báo cáo vi phạm

function ReportTab() {
  const [rows, setRows] = useState<Violation[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Violation | null>(null);
  const [accept, setAccept] = useState<Violation | null>(null);
  const [status, setStatus] = useState<string>('');
  const load = async () => {
    setLoading(true);
    try {
      const r = await get<Violation[]>('/sod/report');
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.user_id === s.user_id && x.rule_id === s.rule_id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, []);
  async function revoke(v: Violation) {
    if (!v.acceptance_id) return;
    const note = window.prompt('Lý do thu hồi chấp nhận rủi ro:') ?? null;
    if (note === null) return;
    try {
      await post(`/sod/acceptances/${v.acceptance_id}/revoke`, { note });
      toast('Đã thu hồi.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const me = getSession()?.user.id;
  const shown = rows.filter((r) => !status || r.status === status);
  const count = (s: Violation['status']) => rows.filter((r) => r.status === s).length;
  const columns = useMemo<Column<Violation>[]>(() => [
    { key: 'username', title: 'Người dùng', width: 120 },
    { key: 'full_name', title: 'Họ tên', width: 160 },
    { key: 'role_name', title: 'Vai trò', width: 140, value: (r) => (r.is_admin ? 'Quản trị hệ thống' : r.role_name ?? '') },
    { key: 'rule_code', title: 'Quy tắc', width: 80 },
    { key: 'rule_name', title: 'Xung đột', width: 260 },
    { key: 'perms', title: 'Cặp quyền', width: 200, value: (r) => `${r.perm_a} + ${r.perm_b}` },
    { key: 'risk', title: 'Rủi ro', width: 280 },
    { key: 'status', title: 'Trạng thái', width: 150, value: (r) => STATUS[r.status], cellClass: (r) => (r.status === 'accepted' ? undefined : 'neg') },
    { key: 'reason', title: 'Lý do chấp nhận', width: 220 },
    { key: 'mitigation', title: 'Biện pháp bù đắp', width: 220 },
    { key: 'expires_on', title: 'Hạn', type: 'date', width: 95 },
    { key: 'accepted_by_name', title: 'Người chấp nhận', width: 140 },
    { key: 'accepted_at', title: 'Lúc', width: 130, value: (r) => (r.accepted_at ? fmtDateTime(r.accepted_at) : '') },
  ], []);
  return (
    <>
      <div className="toolbar">
        <div className="seg" data-testid="sod-filter">
          <button className={status === '' ? 'on' : ''} onClick={() => setStatus('')}>Tất cả ({rows.length})</button>
          <button className={status === 'open' ? 'on' : ''} onClick={() => setStatus('open')}>Chưa xử lý ({count('open')})</button>
          <button className={status === 'expired' ? 'on' : ''} onClick={() => setStatus('expired')}>Hết hạn ({count('expired')})</button>
          <button className={status === 'accepted' ? 'on' : ''} onClick={() => setStatus('accepted')}>Đã chấp nhận ({count('accepted')})</button>
        </div>
        <button className="btn" disabled={!sel || sel.user_id === me} onClick={() => sel && setAccept(sel)} data-testid="sod-accept"
          title={sel?.user_id === me ? 'Không tự chấp nhận rủi ro của chính mình' : undefined}><ShieldCheck size={14} /> Chấp nhận rủi ro</button>
        <button className="btn" disabled={!sel?.acceptance_id} onClick={() => sel && revoke(sel)}><Undo2 size={14} /> Thu hồi chấp nhận</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
      </div>
      <DataGrid rows={shown} columns={columns} rowKey={(r) => `${r.user_id}-${r.rule_id}`} loading={loading} selectedKey={sel ? `${sel.user_id}-${sel.rule_id}` : null}
        onSelect={setSel} storageKey="sys-sod-report" exportName="vi-pham-xung-dot-quyen" emptyText="Không có người dùng vi phạm quy tắc đang bật." />
      {accept && <AcceptDialog v={accept} onClose={() => setAccept(null)} onSaved={() => { setAccept(null); load(); }} />}
    </>
  );
}

function AcceptDialog({ v, onClose, onSaved }: { v: Violation; onClose: () => void; onSaved: () => void }) {
  const [reason, setReason] = useState(v.reason ?? '');
  const [mitigation, setMitigation] = useState(v.mitigation ?? '');
  const [expires, setExpires] = useState<string | null>(v.expires_on?.slice(0, 10) ?? null);
  const [err, setErr] = useState('');
  async function save() {
    try {
      await post('/sod/acceptances', { rule_id: v.rule_id, user_id: v.user_id, reason, mitigation, expires_on: expires });
      toast('Đã ghi nhận chấp nhận rủi ro.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`Chấp nhận rủi ro — ${v.full_name} × ${v.rule_code}`} onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow" data-testid="acc-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={save} data-testid="acc-save">Chấp nhận</button></>}>
      <p><b>{v.rule_name}</b> ({v.perm_a} + {v.perm_b}){v.risk ? <> — {v.risk}</> : null}</p>
      <div className="form-grid">
        <label className="fld span2"><span>Lý do vẫn giao cả hai quyền</span><textarea className="inp" rows={2} value={reason} onChange={(e) => setReason(e.target.value)} data-testid="acc-reason" /></label>
        <label className="fld span2"><span>Biện pháp kiểm soát bù đắp</span><textarea className="inp" rows={2} value={mitigation} onChange={(e) => setMitigation(e.target.value)}
          placeholder="Ví dụ: kế toán trưởng soát xét chứng từ do người này lập hằng tuần" data-testid="acc-mitigation" /></label>
        <label className="fld"><span>Hiệu lực đến (trống = không hạn)</span><DateInput value={expires} onChange={setExpires} /></label>
      </div>
      <p className="muted small">Ghi người chấp nhận và thời điểm; hết hạn thì vi phạm trở lại trạng thái cần xử lý. Không tự chấp nhận cho chính mình.</p>
    </Dialog>
  );
}

// ================================================================ Quy tắc

function RulesTab() {
  const [rows, setRows] = useState<Rule[]>([]);
  const [perms, setPerms] = useState<PermDef[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Rule | null>(null);
  const [edit, setEdit] = useState<Rule | 'new' | null>(null);
  const load = async () => {
    setLoading(true);
    try {
      const r = await get<Rule[]>('/sod/rules');
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    get<PermDef[]>('/permissions').then(setPerms, () => setPerms([]));
  }, []);
  async function remove(r: Rule) {
    if (!(await confirmDialog(<>Xoá quy tắc <b>{r.code}</b>? Các lần chấp nhận rủi ro theo quy tắc này cũng bị xoá.</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/sod/rules/${r.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function defaults() {
    try {
      const r = await post<{ added: number }>('/sod/rules/defaults', {});
      toast(r.added ? `Đã nạp lại ${r.added} quy tắc mặc định.` : 'Đã đủ quy tắc mặc định.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const permName = (c: string) => perms.find((p) => p.code === c)?.name ?? c;
  const columns: Column<Rule>[] = [
    { key: 'code', title: 'Mã', width: 80 },
    { key: 'name', title: 'Tên quy tắc', width: 280 },
    { key: 'perm_a', title: 'Quyền thứ nhất', width: 240, value: (r) => `${r.perm_a} — ${permName(r.perm_a)}` },
    { key: 'perm_b', title: 'Quyền thứ hai', width: 240, value: (r) => `${r.perm_b} — ${permName(r.perm_b)}` },
    { key: 'risk', title: 'Rủi ro', width: 300 },
    { key: 'is_active', title: 'Đang bật', width: 80, align: 'center', value: (r) => (r.is_active ? 'Có' : 'Tắt') },
    { key: 'is_default', title: 'Mặc định', width: 80, align: 'center', value: (r) => (r.is_default ? 'Có' : '') },
    { key: 'updated_at', title: 'Sửa lúc', width: 100, value: (r) => fmtDate(r.updated_at) },
  ];
  return (
    <>
      <div className="toolbar">
        <button className="btn" onClick={() => setEdit('new')} data-testid="sr-add"><Plus size={14} /> Thêm</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEdit(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!sel} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Xoá</button>
        <button className="btn" onClick={defaults}><RotateCcw size={14} /> Nạp lại quy tắc mặc định</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
      </div>
      <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={setSel} onOpen={setEdit}
        storageKey="sys-sod-rules" exportName="quy-tac-xung-dot-quyen" />
      {edit && <RuleDialog rule={edit === 'new' ? null : edit} perms={perms} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </>
  );
}

function RuleDialog({ rule, perms, onClose, onSaved }: { rule: Rule | null; perms: PermDef[]; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({
    code: rule?.code ?? '', name: rule?.name ?? '', perm_a: rule?.perm_a ?? null as string | null, perm_b: rule?.perm_b ?? null as string | null,
    risk: rule?.risk ?? '', is_active: rule?.is_active ?? true,
  });
  const [err, setErr] = useState('');
  const opts = perms.map((p) => ({ value: p.code, code: p.code, label: p.name }));
  async function save() {
    try {
      if (rule) await put(`/sod/rules/${rule.id}`, f);
      else await post('/sod/rules', f);
      toast('Đã lưu quy tắc.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={rule ? `Sửa quy tắc ${rule.code}` : 'Thêm quy tắc xung đột quyền'} onClose={onClose} width={680}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã</span><input className="inp" value={f.code} maxLength={20} onChange={(e) => setF({ ...f, code: e.target.value })} /></label>
        <label className="fld span2"><span>Tên</span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} /></label>
        <label className="fld span2"><span>Quyền thứ nhất</span><Combo value={f.perm_a} options={opts} showValue dropdownWidth={520} onChange={(v) => setF({ ...f, perm_a: v })} /></label>
        <label className="fld span2"><span>Quyền thứ hai</span><Combo value={f.perm_b} options={opts} showValue dropdownWidth={520} onChange={(v) => setF({ ...f, perm_b: v })} /></label>
        <label className="fld span2"><span>Rủi ro</span><textarea className="inp" rows={2} value={f.risk} onChange={(e) => setF({ ...f, risk: e.target.value })} /></label>
        <label className="fld fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang bật</label>
      </div>
    </Dialog>
  );
}
