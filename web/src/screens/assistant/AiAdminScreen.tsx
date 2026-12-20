import { useCallback, useEffect, useMemo, useState } from 'react';
import { BarChart3, Eye, PlugZap, RefreshCw, Save, Table2, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { AssistantConfigPanel, KnowledgePanel } from './AiAssistantConfig';
import { AgentPanel } from './AiAgentScreens';

type Tab = 'usage' | 'providers' | 'config' | 'knowledge' | 'quotas' | 'roles' | 'agent' | 'privacy' | 'log';
type Preset = { code: string; name: string; kind: string; endpoint: string; model: string; local: boolean; note: string };
type ProviderRow = {
  id: number; company_id: number | null; company_code: string | null; company_name: string | null; kind: string; kind_label: string; model: string;
  endpoint: string | null; has_key: boolean; key_masked: string | null; effort: string | null; max_output_tokens: number; is_active: boolean; note: string | null;
  updated_at: string; updated_by_name: string | null; local: boolean;
};
type CompanyEff = { id: number; code: string; name: string; source: 'company' | 'system' | 'config'; kind: string; kind_label: string; model: string };
type Providers = { server: { claude_key: boolean; model: string; enabled: boolean }; rows: ProviderRow[]; companies: CompanyEff[] };
type Quota = {
  id: number; username: string; full_name: string; is_active: boolean; role_name: string | null; has_ai: boolean; monthly_tokens: number | null;
  limit: number; used: number; enabled: boolean; last_used_at: string | null; percent: number | null;
};
type RoleAi = { id: number; code: string; name: string; users: number; ai_use: boolean; ai_insights: boolean; ai_admin: boolean; ai_agent: boolean; voucher_edit: boolean; cat_edit?: boolean; crm_edit?: boolean };
type Summary = {
  kpi: { requests: number; ok: number; errors: number; blocked: number; input_tokens: number; output_tokens: number; users: number };
  by_day: { day: string; requests: number; tokens: number }[];
  by_feature: { feature: string; label: string; requests: number; tokens: number }[];
  by_user: { user_id: number; username: string; full_name: string; requests: number; tokens: number }[];
  by_company: { company_id: number | null; code: string | null; name: string | null; requests: number; tokens: number }[];
  by_model: { provider_kind: string; model: string; requests: number; input_tokens: number; output_tokens: number }[];
};
type UsageRow = {
  id: number; at: string; company_code: string | null; username: string | null; full_name: string | null; feature_label: string; provider: string | null;
  provider_source: string | null; model: string | null; input_tokens: number; output_tokens: number; status: string; status_label: string; error: string | null;
  duration_ms: number | null; masked: number;
};
type Privacy = {
  mask_email: boolean; mask_phone: boolean; mask_id_number: boolean; mask_bank_account: boolean; mask_tax_code: boolean; mask_partner_name: boolean;
  blocked_keywords: string[]; tools: { name: string; description: string; perm: string; perm_label: string }[];
};

const SOURCE: Record<string, string> = { company: 'Riêng đơn vị', system: 'Mặc định hệ thống', config: 'Cấu hình máy chủ', user: 'Máy người dùng' };

/**
 * Quản trị AI (183): thống kê sử dụng, nhà cung cấp (mặc định hệ thống / riêng đơn vị, khoá mã hoá, kiểm tra kết nối), hạn mức token theo tháng,
 * quyền AI theo vai trò, nhật ký từng lần gọi.
 */
const EFFORT_LABEL: Record<string, string> = { low: 'thấp', medium: 'vừa', high: 'cao' };

export function AiAdminScreen() {
  const [tab, setTab] = useState<Tab>('usage');
  const [from, setFrom] = useState<string | null>(isoToday().slice(0, 8) + '01');
  const [to, setTo] = useState<string | null>(isoToday());
  const dated = tab === 'usage' || tab === 'log';
  return (
    <div className="split">
      <div className="panel-title panel-tabs">
        {([['usage', 'Thống kê sử dụng'], ['providers', 'Nhà cung cấp AI'], ['config', 'Cấu hình trợ lý'], ['knowledge', 'Kho kiến thức'], ['quotas', 'Hạn mức người dùng'], ['roles', 'Quyền AI theo vai trò'], ['agent', 'Trợ lý lập chứng từ'], ['privacy', 'Bảo vệ dữ liệu'], ['log', 'Nhật ký']] as [Tab, string][]).map(([k, l]) => (
          <button key={k} data-testid={`ai-tab-${k}`} className={'tab' + (tab === k ? ' on' : '')} onClick={() => setTab(k)}>{l}</button>
        ))}
      </div>
      {dated && (
        <div className="toolbar">
          <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
            <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        </div>
      )}
      <div className="grow" style={{ minHeight: 0, display: 'flex', flexDirection: 'column', overflow: 'auto' }}>
        {tab === 'usage' && from && to && <UsagePanel from={from} to={to} />}
        {tab === 'providers' && <ProvidersPanel />}
        {tab === 'config' && <AssistantConfigPanel />}
        {tab === 'knowledge' && <KnowledgePanel />}
        {tab === 'quotas' && <QuotasPanel />}
        {tab === 'roles' && <RolesPanel />}
        {tab === 'agent' && <AgentPanel />}
        {tab === 'privacy' && <PrivacyPanel />}
        {tab === 'log' && from && to && <LogPanel from={from} to={to} />}
      </div>
    </div>
  );
}

/** Đơn vị nào cho phép từng người dùng tài khoản AI của chính họ trên máy của họ (248). */
function CliPolicyCard() {
  const [rows, setRows] = useState<{ id: number; code: string; name: string; allowed: boolean; updated_at: string | null; updated_by_name: string | null }[]>([]);
  const load = () => get<typeof rows>('/admin/ai/cli-policies').then(setRows, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  async function change(id: number, code: string, allowed: boolean) {
    if (allowed && !(await confirmDialog(`Cho phép người dùng của ${code} chạy trợ lý AI bằng tài khoản AI cá nhân (Claude, ChatGPT) trên máy của họ? Số liệu họ được xem và ảnh phiếu sẽ được gửi tới nhà cung cấp của tài khoản đó, theo điều khoản của gói cá nhân.`, { okText: 'Cho phép' }))) return;
    try {
      await put(`/admin/ai/cli-policies/${id}`, { allowed });
      toast('Đã lưu.');
    } catch (e) {
      toast(errorText(e), 'error');
    }
    void load();
  }
  return (
    <div className="card" data-testid="ai-cli-policy">
      <div className="card-title">Tài khoản AI cá nhân trên máy người dùng</div>
      <p className="muted small" style={{ marginTop: 0 }}>Cho phép thì từng người tự bật ở màn AI trên máy của tôi; câu hỏi của ai chạy bằng tài khoản và máy của người đó, được ưu tiên hơn các nhà cung cấp ở trên. Không dùng một tài khoản cá nhân để phục vụ cả đơn vị — muốn dùng chung thì cấu hình khoá API ở trên.</p>
      <table className="mini-table"><tbody>{rows.map((r) => (
        <tr key={r.id}><td><label className="fld-check"><input type="checkbox" checked={r.allowed} onChange={(e) => void change(r.id, r.code, e.target.checked)} data-testid={`ai-cli-allow-${r.code}`} /> {r.code} — {r.name}</label></td>
          <td className="muted small">{r.updated_by_name ? `${r.updated_by_name} đổi` : ''}</td></tr>
      ))}</tbody></table>
    </div>
  );
}

function UsagePanel({ from, to }: { from: string; to: string }) {
  const [s, setS] = useState<Summary | null>(null);
  useEffect(() => {
    get<Summary>('/admin/ai/summary', { from, to }).then(setS).catch((e) => toast(errorText(e), 'error'));
  }, [from, to]);
  if (!s) return null;
  const k = s.kpi;
  const kpi = (label: string, value: number, unit: string, id: string) => (
    <div className="kpi" style={{ cursor: 'default' }} data-testid={`ai-kpi-${id}`}><div className="kpi-label">{label}</div>
      <div className="kpi-value">{fmtMoney(value)}</div><div className="kpi-unit">{unit}</div></div>
  );
  return (
    <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 10 }} data-testid="ai-usage">
      <div className="kpis">
        {kpi('Lượt hỏi', Number(k.requests), `${fmtMoney(k.ok)} thành công · ${fmtMoney(k.errors)} lỗi · ${fmtMoney(k.blocked)} bị chặn`, 'requests')}
        {kpi('Token', Number(k.input_tokens) + Number(k.output_tokens), `${fmtMoney(k.input_tokens)} đọc · ${fmtMoney(k.output_tokens)} viết`, 'tokens')}
        {kpi('Người dùng', Number(k.users), 'có ít nhất một lượt thành công', 'users')}
      </div>
      <div className="card"><DayChart days={s.by_day} from={from} to={to} /></div>
      <div className="ov-grid" style={{ gridTemplateColumns: '1fr 1fr' }}>
        <div className="card"><div className="card-title">Theo chức năng</div>
          <table className="mini-table"><thead><tr><th>Chức năng</th><th className="num">Lượt</th><th className="num">Token</th></tr></thead>
            <tbody>{s.by_feature.map((f) => <tr key={f.feature}><td>{f.label}</td><td className="num">{fmtMoney(f.requests)}</td><td className="num">{fmtMoney(f.tokens)}</td></tr>)}</tbody></table></div>
        <div className="card"><div className="card-title">Người dùng nhiều nhất</div>
          <table className="mini-table"><thead><tr><th>Người dùng</th><th className="num">Lượt</th><th className="num">Token</th></tr></thead>
            <tbody>{s.by_user.map((u) => <tr key={u.user_id ?? 0}><td>{u.username ? `${u.username} — ${u.full_name}` : '(đã xoá)'}</td><td className="num">{fmtMoney(u.requests)}</td><td className="num">{fmtMoney(u.tokens)}</td></tr>)}</tbody></table></div>
        <div className="card"><div className="card-title">Theo đơn vị</div>
          <table className="mini-table"><thead><tr><th>Đơn vị</th><th className="num">Lượt</th><th className="num">Token</th></tr></thead>
            <tbody>{s.by_company.map((c) => <tr key={c.company_id ?? 0}><td>{c.code ? `${c.code} — ${c.name}` : '(kiểm tra mặc định)'}</td><td className="num">{fmtMoney(c.requests)}</td><td className="num">{fmtMoney(c.tokens)}</td></tr>)}</tbody></table></div>
        <div className="card"><div className="card-title">Theo mô hình</div>
          <table className="mini-table"><thead><tr><th>Mô hình</th><th className="num">Lượt</th><th className="num">Token đọc</th><th className="num">Token viết</th></tr></thead>
            <tbody>{s.by_model.map((m) => <tr key={m.provider_kind + m.model}><td>{m.model}</td><td className="num">{fmtMoney(m.requests)}</td><td className="num">{fmtMoney(m.input_tokens)}</td><td className="num">{fmtMoney(m.output_tokens)}</td></tr>)}</tbody></table></div>
      </div>
    </div>
  );
}

/** Token theo ngày (đủ mọi ngày trong khoảng, tối đa 92 cột). */
function DayChart({ days, from, to }: { days: Summary['by_day']; from: string; to: string }) {
  const [table, setTable] = useState(false);
  const [hover, setHover] = useState<number | null>(null);
  const slots: { day: string; tokens: number; requests: number }[] = [];
  const end = new Date(to + 'T00:00:00');
  for (let d = new Date(from + 'T00:00:00'); d <= end && slots.length < 92; d.setDate(d.getDate() + 1)) {
    const key = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    const x = days.find((r) => r.day.slice(0, 10) === key);
    slots.push({ day: key, tokens: Number(x?.tokens ?? 0), requests: Number(x?.requests ?? 0) });
  }
  const max = Math.max(1, ...slots.map((s) => s.tokens));
  const p = Math.pow(10, Math.floor(Math.log10(max)));
  const nice = [1, 2, 2.5, 5, 10].map((m) => m * p).find((v) => v >= max) ?? 10 * p;
  const W = 900, H = 200, L = 60, B = 24, T = 10;
  const plotH = H - B - T;
  const slotW = (W - L) / Math.max(1, slots.length);
  const barW = Math.max(2, Math.min(18, slotW * 0.7));
  const every = Math.ceil(slots.length / 15);
  return (
    <>
      <div className="card-title">Token theo ngày
        <button className="icon-btn" onClick={() => setTable(!table)} title={table ? 'Xem biểu đồ' : 'Xem dạng bảng'}>{table ? <BarChart3 size={15} /> : <Table2 size={15} />}</button>
      </div>
      {slots.every((s) => s.tokens === 0) ? <div className="chart-empty">Chưa có lượt dùng AI trong khoảng ngày.</div>
        : table ? (
          <table className="mini-table"><thead><tr><th>Ngày</th><th className="num">Lượt</th><th className="num">Token</th></tr></thead>
            <tbody>{slots.filter((s) => s.requests > 0).map((s) => <tr key={s.day}><td>{fmtDate(s.day)}</td><td className="num">{fmtMoney(s.requests)}</td><td className="num">{fmtMoney(s.tokens)}</td></tr>)}</tbody></table>
        ) : (
          <div className="chart-wrap">
            <svg viewBox={`0 0 ${W} ${H}`} className="chart" role="img" aria-label="Biểu đồ token AI theo ngày">
              {[0, 0.5, 1].map((f) => {
                const y = T + plotH * (1 - f);
                return <g key={f}><line x1={L} x2={W} y1={y} y2={y} className="grid-line" /><text x={L - 8} y={y + 4} textAnchor="end" className="axis-text">{fmtMoney(nice * f)}</text></g>;
              })}
              {slots.map((s, i) => {
                const h = Math.max(s.tokens > 0 ? 2 : 0, (s.tokens / nice) * plotH);
                const x = L + slotW * i + (slotW - barW) / 2;
                return (
                  <g key={s.day}>
                    <rect x={x} y={T + plotH - h} width={barW} height={h} rx={Math.min(3, barW / 2)} style={{ fill: 'var(--series-1)' }} opacity={hover !== null && hover !== i ? 0.45 : 1} />
                    <rect x={L + slotW * i} y={T} width={slotW} height={plotH} fill="transparent" onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)} />
                    {i % every === 0 && <text x={x + barW / 2} y={H - 6} textAnchor="middle" className="axis-text">{s.day.slice(8, 10)}/{s.day.slice(5, 7)}</text>}
                  </g>
                );
              })}
            </svg>
            {hover !== null && (
              <div className="chart-tip" style={{ left: `${((L + slotW * hover + slotW / 2) / W) * 100}%`, top: '10%' }}>
                <b>{fmtDate(slots[hover].day)}</b><div>{fmtMoney(slots[hover].tokens)} token · {fmtMoney(slots[hover].requests)} lượt</div>
              </div>
            )}
          </div>
        )}
    </>
  );
}

function ProvidersPanel() {
  const [d, setD] = useState<Providers | null>(null);
  const [edit, setEdit] = useState<{ scope: number; title: string; row: ProviderRow | null } | null>(null);
  const [testing, setTesting] = useState<number | null>(null);
  const load = useCallback(() => {
    get<Providers>('/admin/ai/providers').then(setD).catch((e) => toast(errorText(e), 'error'));
  }, []);
  useEffect(load, [load]);
  if (!d) return null;
  const sys = d.rows.find((r) => r.company_id === null) ?? null;
  async function test(scope: number) {
    setTesting(scope);
    try {
      const r = await post<{ ok: boolean; message: string }>(`/admin/ai/providers/${scope}/test`);
      toast(r.message, r.ok ? 'ok' : 'error');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setTesting(null);
    }
  }
  async function remove(scope: number, label: string) {
    if (!(await confirmDialog(`Xoá cấu hình nhà cung cấp ${label}? ${scope === 0 ? 'Các đơn vị không có cấu hình riêng sẽ dùng cấu hình máy chủ.' : 'Đơn vị sẽ dùng mặc định hệ thống.'}`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/admin/ai/providers/${scope}`);
      toast('Đã xoá cấu hình.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const desc = (r: ProviderRow | null) => r
    ? <>{r.kind_label} · <b>{r.model}</b>{r.endpoint ? <> · {r.endpoint}</> : null} · khoá {r.has_key ? r.key_masked : r.kind === 'anthropic' ? 'của máy chủ' : 'không cần'}{r.effort ? ` · mức suy nghĩ ${EFFORT_LABEL[r.effort] ?? r.effort}` : ''}{!r.is_active && <span className="badge badge-err" style={{ marginLeft: 6 }}>Đang tắt</span>}</>
    : <span className="muted">Chưa cấu hình</span>;
  return (
    <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 10, maxWidth: 1200 }} data-testid="ai-providers">
      <div className="check-strip">
        <span>Thứ tự dùng: tài khoản trên máy người hỏi (nếu cho phép và đang chạy) → cấu hình riêng của đơn vị (đang bật) → mặc định hệ thống → cấu hình máy chủ (Assistant:*; khoá Claude máy chủ: <b>{d.server.claude_key ? 'có' : 'không'}</b>, mô hình {d.server.model}).
          Khoá lưu mã hoá, chỉ hiện 4 ký tự cuối. Số liệu hỏi đáp được gửi tới nhà cung cấp đã chọn — với dịch vụ chạy trên chính máy chủ (localhost) dữ liệu không ra ngoài.</span>
      </div>
      <div className="card" data-testid="ai-provider-system">
        <div className="card-title">Mặc định hệ thống
          <span style={{ display: 'flex', gap: 6 }}>
            <button className="btn btn-sm" disabled={testing !== null} onClick={() => test(0)} data-testid="ai-test-0"><PlugZap size={13} /> {testing === 0 ? 'Đang kiểm tra…' : 'Kiểm tra kết nối'}</button>
            <button className="btn btn-sm btn-primary" onClick={() => setEdit({ scope: 0, title: 'Mặc định hệ thống', row: sys })} data-testid="ai-edit-0">{sys ? 'Sửa' : 'Cấu hình'}</button>
            {sys && <button className="btn btn-sm" onClick={() => remove(0, 'mặc định hệ thống')}><Trash2 size={13} /></button>}
          </span>
        </div>
        <div>{desc(sys)}</div>
      </div>
      <div className="card">
        <div className="card-title">Theo đơn vị</div>
        <table className="mini-table">
          <thead><tr><th>Đơn vị</th><th>Đang dùng</th><th>Cấu hình riêng</th><th style={{ width: 260 }} /></tr></thead>
          <tbody>
            {d.companies.map((c) => {
              const row = d.rows.find((r) => r.company_id === c.id) ?? null;
              return (
                <tr key={c.id} data-testid={`ai-company-${c.code}`}>
                  <td>{c.code} — {c.name}</td>
                  <td><span className={'badge ' + (c.source === 'company' ? 'badge-ok' : 'badge-info')}>{SOURCE[c.source]}</span> {c.kind_label} · {c.model}</td>
                  <td>{desc(row)}</td>
                  <td style={{ textAlign: 'right', whiteSpace: 'nowrap' }}>
                    <button className="btn btn-sm" disabled={testing !== null} onClick={() => test(c.id)}><PlugZap size={13} /> {testing === c.id ? 'Đang kiểm tra…' : 'Kiểm tra'}</button>{' '}
                    <button className="btn btn-sm" onClick={() => setEdit({ scope: c.id, title: `${c.code} — ${c.name}`, row })}>{row ? 'Sửa' : 'Cấu hình riêng'}</button>{' '}
                    {row && <button className="btn btn-sm" onClick={() => remove(c.id, c.code)}><Trash2 size={13} /></button>}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      <CliPolicyCard />
      {edit && <ProviderDialog scope={edit.scope} title={edit.title} row={edit.row} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </div>
  );
}

function ProviderDialog({ scope, title, row, onClose, onSaved }: { scope: number; title: string; row: ProviderRow | null; onClose: () => void; onSaved: () => void }) {
  const [presets, setPresets] = useState<Preset[]>([]);
  const [f, setF] = useState({
    kind: row?.kind ?? 'anthropic', model: row?.model ?? 'claude-opus-5-5', endpoint: row?.endpoint ?? '', api_key: '', clear_key: false,
    effort: row ? row.effort ?? '' : 'medium', max_output_tokens: row?.max_output_tokens ?? 16000, is_active: row?.is_active ?? true, note: row?.note ?? '',
  });
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<Preset[]>('/admin/ai/presets').then(setPresets).catch(() => undefined);
  }, []);
  const set = (x: Partial<typeof f>) => setF({ ...f, ...x });
  function applyPreset(code: string) {
    const p = presets.find((x) => x.code === code);
    if (!p) return;
    set({ kind: p.kind, endpoint: p.endpoint, model: p.model || (p.kind === f.kind ? f.model : ''), effort: p.kind === 'anthropic' ? f.effort || 'medium' : '' });
  }
  async function save() {
    setBusy(true);
    try {
      await put(`/admin/ai/providers/${scope}`, { ...f, effort: f.kind === 'anthropic' && f.effort ? f.effort : null, api_key: f.api_key || null, endpoint: f.endpoint || null });
      toast('Đã lưu nhà cung cấp AI. Bấm Kiểm tra kết nối để thử.');
      onSaved();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const preset = presets.find((p) => p.kind === f.kind && p.endpoint === f.endpoint);
  return (
    <Dialog title={`Nhà cung cấp AI — ${title}`} onClose={onClose} width={720}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save} data-testid="ai-prov-save"><Save size={14} /> Lưu</button></>}>
      <div className="form-grid" data-testid="ai-prov-form">
        <label className="fld"><span>Mẫu có sẵn</span>
          <select className="inp" value={preset?.code ?? ''} onChange={(e) => applyPreset(e.target.value)} data-testid="ai-prov-preset">
            <option value="">— Chọn để điền sẵn —</option>
            {presets.map((p) => <option key={p.code} value={p.code}>{p.name}</option>)}
          </select>
          {preset && <span className="muted small">{preset.note}</span>}</label>
        <label className="fld"><span>Loại</span>
          <select className="inp" value={f.kind} onChange={(e) => set({ kind: e.target.value, effort: e.target.value === 'anthropic' ? 'medium' : '' })} data-testid="ai-prov-kind">
            <option value="anthropic">Claude (Anthropic)</option><option value="openai">Chuẩn OpenAI (chat completions)</option>
          </select></label>
        <label className="fld"><span>Mô hình</span>
          <input className="inp" value={f.model} onChange={(e) => set({ model: e.target.value })} data-testid="ai-prov-model" /></label>
        <label className="fld" style={{ gridColumn: '1 / -1' }}><span>{f.kind === 'anthropic' ? 'Địa chỉ (để trống = api.anthropic.com)' : 'Địa chỉ đầy đủ …/chat/completions'}</span>
          <input className="inp" value={f.endpoint} onChange={(e) => set({ endpoint: e.target.value })} data-testid="ai-prov-endpoint" />
          <span className="muted small">Bắt buộc https; http chỉ cho dịch vụ chạy trên chính máy chủ ERP (localhost).</span></label>
        <label className="fld"><span>Khoá API {row?.has_key ? `(đang lưu ${row.key_masked})` : ''}</span>
          <input className="inp" type="password" autoComplete="new-password" value={f.api_key} disabled={f.clear_key} onChange={(e) => set({ api_key: e.target.value })} data-testid="ai-prov-key"
            placeholder={row?.has_key ? 'Để trống = giữ khoá đang lưu' : f.kind === 'anthropic' ? 'Để trống = dùng khoá của máy chủ' : ''} />
          {row?.has_key && <label className="fld-check"><input type="checkbox" checked={f.clear_key} onChange={(e) => set({ clear_key: e.target.checked, api_key: '' })} /> Xoá khoá đang lưu</label>}</label>
        {f.kind === 'anthropic' && (
          <label className="fld"><span>Mức suy nghĩ</span>
            <select className="inp" value={f.effort} onChange={(e) => set({ effort: e.target.value })}>
              <option value="">Không gửi (theo mặc định của mô hình)</option><option value="low">Thấp</option><option value="medium">Vừa</option><option value="high">Cao</option>
            </select>
            <span className="muted small">Mô hình không hỗ trợ thì chọn "Không gửi".</span></label>
        )}
        <label className="fld"><span>Số token trả lời tối đa mỗi lượt</span>
          <input className="inp" type="number" value={f.max_output_tokens} onChange={(e) => set({ max_output_tokens: Number(e.target.value) })} />
          <span className="muted small">256–64000.</span></label>
        <label className="fld"><span>Ghi chú</span><input className="inp" value={f.note} onChange={(e) => set({ note: e.target.value })} /></label>
        <label className="fld-check" style={{ gridColumn: '1 / -1' }}><input type="checkbox" checked={f.is_active} onChange={(e) => set({ is_active: e.target.checked })} />
          Đang dùng {scope === 0 ? '(tắt: đơn vị không có cấu hình riêng dùng cấu hình máy chủ)' : '(tắt: đơn vị dùng mặc định hệ thống)'}</label>
      </div>
    </Dialog>
  );
}

function QuotasPanel() {
  const [rows, setRows] = useState<Quota[]>([]);
  const [settings, setSettings] = useState<{ enabled: boolean; default_monthly_tokens: number } | null>(null);
  const [filter, setFilter] = useState<'ai' | 'near' | 'over' | 'all'>('ai');
  const [sel, setSel] = useState<Quota | null>(null);
  const [edit, setEdit] = useState<Quota | null>(null);
  const load = useCallback(() => {
    get<Quota[]>('/admin/ai/quotas').then(setRows).catch((e) => toast(errorText(e), 'error'));
    get<{ enabled: boolean; default_monthly_tokens: number }>('/admin/ai/settings').then(setSettings).catch(() => undefined);
  }, []);
  useEffect(load, [load]);
  async function saveSettings() {
    try {
      await put('/admin/ai/settings', settings);
      toast('Đã lưu cài đặt chung.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const shown = rows.filter((r) => filter === 'all' || (filter === 'ai' && r.has_ai) || (filter === 'near' && r.percent !== null && r.percent >= 80 && r.percent < 100)
    || (filter === 'over' && r.percent !== null && r.percent >= 100));
  const cols = useMemo<Column<Quota>[]>(() => [
    { key: 'username', title: 'Tên đăng nhập', width: 130 },
    { key: 'full_name', title: 'Họ tên', width: 180 },
    { key: 'role_name', title: 'Vai trò', width: 130 },
    { key: 'has_ai', title: 'Có quyền AI', width: 100, value: (r) => (r.has_ai ? 'Có' : '') },
    { key: 'limit', title: 'Hạn mức / tháng', width: 150, align: 'right', value: (r) => (r.limit > 0 ? fmtMoney(r.limit) : 'Không giới hạn') + (r.monthly_tokens === null ? ' (mặc định)' : '') },
    { key: 'used', title: 'Đã dùng tháng này', width: 140, align: 'right', value: (r) => fmtMoney(r.used) },
    { key: 'percent', title: '%', width: 70, align: 'right', value: (r) => (r.percent === null ? '' : r.percent.toLocaleString('vi-VN')),
      cellClass: (r) => (r.percent !== null && r.percent >= 100 ? 'text-err' : undefined) },
    { key: 'enabled', title: 'Được dùng', width: 100, value: (r) => (r.enabled ? 'Có' : 'Tạm ngừng'), cellClass: (r) => (r.enabled ? undefined : 'text-err') },
    { key: 'last_used_at', title: 'Dùng gần nhất', width: 140, value: (r) => fmtDateTime(r.last_used_at) },
  ], []);
  return (
    <div className="split" data-testid="ai-quotas">
      {settings && (
        <div className="toolbar">
          <label className="fld-check"><input type="checkbox" checked={settings.enabled} onChange={(e) => setSettings({ ...settings, enabled: e.target.checked })} data-testid="ai-enabled" /> Bật chức năng AI</label>
          <label className="tb-field">Hạn mức mặc định (token / người / tháng, 0 = không giới hạn)
            <input className="inp" type="number" style={{ width: 140 }} value={settings.default_monthly_tokens} onChange={(e) => setSettings({ ...settings, default_monthly_tokens: Number(e.target.value) })} data-testid="ai-default-quota" /></label>
          <button className="btn" onClick={saveSettings}><Save size={14} /> Lưu</button>
          <span className="grow" />
          <select className="inp" style={{ width: 200 }} value={filter} onChange={(e) => setFilter(e.target.value as typeof filter)}>
            <option value="ai">Người có quyền AI</option><option value="near">Gần hết hạn mức (≥ 80%)</option><option value="over">Hết hạn mức</option><option value="all">Tất cả</option>
          </select>
          <button className="btn" disabled={!sel} onClick={() => sel && setEdit(sel)} data-testid="ai-quota-edit">Sửa hạn mức</button>
          <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        </div>
      )}
      <div className="grow" style={{ minHeight: 0, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={shown} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={(r: Quota) => setEdit(r)}
          storageKey="ai-quotas" exportName="Han muc AI" emptyText="Không có người dùng phù hợp" />
      </div>
      {edit && <QuotaDialog q={edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </div>
  );
}

function QuotaDialog({ q, onClose, onSaved }: { q: Quota; onClose: () => void; onSaved: () => void }) {
  const [useDefault, setUseDefault] = useState(q.monthly_tokens === null);
  const [tokens, setTokens] = useState(q.monthly_tokens ?? 0);
  const [enabled, setEnabled] = useState(q.enabled);
  async function save() {
    try {
      await put(`/admin/ai/quotas/${q.id}`, { monthly_tokens: useDefault ? null : tokens, enabled });
      toast('Đã lưu hạn mức.');
      onSaved();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <Dialog title={`Hạn mức AI — ${q.username}`} onClose={onClose} width={480}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save} data-testid="ai-quota-save"><Save size={14} /> Lưu</button></>}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
        <div className="muted">Tháng này đã dùng {fmtMoney(q.used)} token.</div>
        <label className="fld-check"><input type="checkbox" checked={useDefault} onChange={(e) => setUseDefault(e.target.checked)} /> Theo hạn mức mặc định</label>
        {!useDefault && <label className="fld"><span>Hạn mức riêng (token / tháng, 0 = không giới hạn)</span>
          <input className="inp" type="number" value={tokens} onChange={(e) => setTokens(Number(e.target.value))} data-testid="ai-quota-tokens" /></label>}
        <label className="fld-check"><input type="checkbox" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} /> Được dùng AI (bỏ chọn = tạm ngừng)</label>
      </div>
    </Dialog>
  );
}

function RolesPanel() {
  const [rows, setRows] = useState<RoleAi[]>([]);
  const load = useCallback(() => {
    get<RoleAi[]>('/admin/ai/roles').then(setRows).catch((e) => toast(errorText(e), 'error'));
  }, []);
  useEffect(load, [load]);
  async function toggle(r: RoleAi, k: 'ai_use' | 'ai_insights' | 'ai_admin' | 'ai_agent', v: boolean) {
    try {
      await put(`/admin/ai/roles/${r.id}`, { ai_use: r.ai_use, ai_insights: r.ai_insights, ai_admin: r.ai_admin, ai_agent: r.ai_agent, [k]: v });
      setRows(rows.map((x) => (x.id === r.id ? { ...x, [k]: v } : x)));
      toast('Đã lưu — có hiệu lực khi người dùng đăng nhập lại.');
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <div className="page-pad" style={{ maxWidth: 900 }} data-testid="ai-roles">
      <table className="mini-table">
        <thead><tr><th>Vai trò</th><th className="num">Người dùng</th><th>Hỏi đáp số liệu</th><th>Nhận xét tài chính</th><th>Quản trị AI</th><th>Lập chứng từ nháp</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id} data-testid={`ai-role-${r.code}`}>
              <td>{r.code} — {r.name}</td><td className="num">{r.users}</td>
              {(['ai_use', 'ai_insights', 'ai_admin', 'ai_agent'] as const).map((k) => (
                <td key={k}><input type="checkbox" data-testid={`ai-role-${k}-${r.code}`} checked={r[k]} onChange={(e) => toggle(r, k, e.target.checked)} />
                  {k === 'ai_agent' && r.ai_agent && !r.voucher_edit && !r.cat_edit && !r.crm_edit && <span className="text-err small"> thiếu quyền lập chứng từ / sửa danh mục / thao tác CRM</span>}</td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
      <div className="muted small" style={{ marginTop: 8 }}>
        Hỏi đáp số liệu: gửi câu hỏi và số liệu tra được tới nhà cung cấp AI. Nhận xét tài chính: gửi số liệu tổng hợp (B01, B02, tiền, công nợ…). Quản trị AI: màn này.
        Lập chứng từ nháp: trợ lý được đề xuất chứng từ, người hỏi duyệt từng đề xuất (cần cả quyền lập chứng từ; đơn vị phải bật ở tab Trợ lý lập chứng từ).
        Tài khoản quản trị (is_admin) luôn có mọi quyền. Quyền nằm trong phiên đăng nhập — đổi xong người dùng đăng nhập lại (hoặc kết thúc phiên ở Hệ thống › Phiên đăng nhập).
      </div>
    </div>
  );
}

const MASKS: [keyof Privacy, string, string][] = [
  ['mask_email', 'Email', 'a@b.vn → ***@***'],
  ['mask_phone', 'Số điện thoại', '0912 345 678 → ***SĐT***'],
  ['mask_id_number', 'Số CCCD / CMND', 'CCCD 12 số; CMND 9 số khi có chữ "CMND" đi trước'],
  ['mask_bank_account', 'Số tài khoản ngân hàng', 'khi có chữ "STK", "số tài khoản" đi trước, hoặc cột số tài khoản'],
  ['mask_tax_code', 'Mã số thuế', '10 hoặc 13 số (kể cả dạng 0101112217-001)'],
  ['mask_partner_name', 'Tên khách hàng / nhà cung cấp', 'thay bằng [ĐT:mã]; câu trả lời hiện lại tên thật cho người hỏi'],
];

/** Bảo vệ dữ liệu (185): che thông tin trước khi gửi tới nhà cung cấp AI, từ khoá chặn câu hỏi, quyền từng công cụ tra cứu. */
function PrivacyPanel() {
  const [p, setP] = useState<Privacy | null>(null);
  const [kw, setKw] = useState('');
  const [dirty, setDirty] = useState(false);
  const [companies, setCompanies] = useState<{ id: number; code: string; name: string }[]>([]);
  const [sample, setSample] = useState('Khách Công ty ABC (MST 0101112217) liên hệ 0912 345 678, email ketoan@abc.vn, STK: 0021000123456, CCCD 001085012345 — hỏi công nợ 155.317.500 đ.');
  const [companyId, setCompanyId] = useState<number | null>(null);
  const [preview, setPreview] = useState<{ masked: string; count: number; blocked: string | null } | null>(null);
  const load = useCallback(() => {
    get<Privacy>('/admin/ai/privacy').then((x) => { setP(x); setKw(x.blocked_keywords.join('\n')); setDirty(false); }).catch((e) => toast(errorText(e), 'error'));
  }, []);
  useEffect(() => {
    load();
    get<Providers>('/admin/ai/providers').then((d) => { setCompanies(d.companies); setCompanyId(d.companies[0]?.id ?? null); }).catch(() => undefined);
  }, [load]);
  if (!p) return null;
  const set = (x: Partial<Privacy>) => { setP({ ...p, ...x }); setDirty(true); };
  async function save() {
    if (!p) return;
    try {
      const { tools: _t, ...rest } = p;
      await put('/admin/ai/privacy', { ...rest, blocked_keywords: kw.split('\n').map((s) => s.trim()).filter(Boolean) });
      toast('Đã lưu cài đặt bảo vệ dữ liệu — áp dụng từ câu hỏi tiếp theo.');
      load();
      setPreview(null);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function runPreview() {
    try {
      setPreview(await post('/admin/ai/privacy/preview', { text: sample, company_id: companyId }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 10, maxWidth: 1200 }} data-testid="ai-privacy">
      <div className="check-strip">
        <span>Các thông tin chọn dưới đây được che trước khi gửi tới nhà cung cấp AI (câu hỏi, kết quả tra cứu, số liệu nhận xét). Số tiền, số lượng không bị che.
          Người hỏi vẫn thấy câu hỏi và tên đối tượng thật; nhật ký ghi số chỗ đã che, không ghi nội dung.</span>
      </div>
      <div className="ov-grid" style={{ gridTemplateColumns: '1fr 1fr' }}>
        <div className="card">
          <div className="card-title">Che thông tin</div>
          {MASKS.map(([k, label, hint]) => (
            <label key={k} className="fld-check" style={{ display: 'flex', alignItems: 'flex-start', gap: 6, marginBottom: 8 }}>
              <input type="checkbox" checked={p[k] as boolean} onChange={(e) => set({ [k]: e.target.checked } as Partial<Privacy>)} data-testid={`ai-${k}`} />
              <span>{label}<br /><span className="muted small">{hint}</span></span>
            </label>
          ))}
        </div>
        <div className="card">
          <div className="card-title">Từ khoá chặn câu hỏi</div>
          <textarea className="inp" rows={11} value={kw} onChange={(e) => { setKw(e.target.value); setDirty(true); }} data-testid="ai-keywords" style={{ width: '100%', fontFamily: 'inherit' }} />
          <div className="muted small">Mỗi dòng một từ / cụm từ (tối đa 200). So khớp nguyên từ, không phân biệt hoa thường và dấu ("xoá" = "xóa" = "xoa").
            Câu hỏi chứa từ khoá bị từ chối, không gửi tới AI, ghi nhật ký "Chặn theo từ khoá".</div>
        </div>
      </div>
      <div><button className="btn btn-primary" disabled={!dirty} onClick={save} data-testid="ai-privacy-save"><Save size={14} /> Lưu</button>
        {dirty && <span className="muted small" style={{ marginLeft: 8 }}>Có thay đổi chưa lưu.</span>}</div>
      <div className="card" data-testid="ai-privacy-preview">
        <div className="card-title">Thử che (theo cài đặt đã lưu, không gọi AI)</div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'flex-start' }}>
          <textarea className="inp" rows={3} value={sample} onChange={(e) => setSample(e.target.value)} style={{ flex: 1, fontFamily: 'inherit' }} data-testid="ai-preview-text" />
          <div style={{ display: 'flex', flexDirection: 'column', gap: 6, width: 240 }}>
            <select className="inp" value={companyId ?? ''} onChange={(e) => setCompanyId(e.target.value ? Number(e.target.value) : null)} title="Tên đối tượng lấy theo đơn vị">
              {companies.map((c) => <option key={c.id} value={c.id}>{c.code} — {c.name}</option>)}
            </select>
            <button className="btn" onClick={runPreview} data-testid="ai-preview-run"><Eye size={14} /> Thử</button>
          </div>
        </div>
        {preview && (
          <div style={{ marginTop: 8 }} data-testid="ai-preview-result">
            {preview.blocked && <div className="text-err" style={{ marginBottom: 4 }}>Câu này sẽ bị chặn (từ khoá "{preview.blocked}").</div>}
            <div className="muted small">Gửi tới AI ({preview.count} chỗ đã che):</div>
            <div style={{ whiteSpace: 'pre-wrap', background: 'var(--bg-soft, #f6f7f9)', padding: 8, borderRadius: 6 }}>{preview.masked}</div>
          </div>
        )}
      </div>
      <div className="card">
        <div className="card-title">Quyền của công cụ tra cứu</div>
        <div className="muted small" style={{ marginBottom: 6 }}>Trợ lý chỉ được dùng công cụ mà người hỏi có quyền tương ứng (quản trị luôn đủ quyền). Phân quyền ở Hệ thống › Vai trò.</div>
        <table className="mini-table" data-testid="ai-tool-perms">
          <thead><tr><th>Công cụ</th><th>Tra cứu</th><th>Cần quyền</th></tr></thead>
          <tbody>{p.tools.map((t) => <tr key={t.name}><td><code>{t.name}</code></td><td>{t.description.split('. ')[0]}</td><td>{t.perm_label}</td></tr>)}</tbody>
        </table>
      </div>
    </div>
  );
}

function LogPanel({ from, to }: { from: string; to: string }) {
  const [rows, setRows] = useState<UsageRow[]>([]);
  const [status, setStatus] = useState('');
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<UsageRow | null>(null);
  useEffect(() => {
    setLoading(true);
    get<UsageRow[]>('/admin/ai/usage', { from, to, status: status || null }).then(setRows).catch((e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [from, to, status]);
  const cols = useMemo<Column<UsageRow>[]>(() => [
    { key: 'at', title: 'Thời điểm', width: 140, value: (r) => fmtDateTime(r.at) },
    { key: 'username', title: 'Người dùng', width: 120 },
    { key: 'company_code', title: 'Đơn vị', width: 80 },
    { key: 'feature_label', title: 'Chức năng', width: 170 },
    { key: 'status_label', title: 'Kết quả', width: 150, cellClass: (r) => (r.status === 'ok' ? undefined : 'text-err') },
    { key: 'model', title: 'Mô hình', width: 150 },
    { key: 'provider_source', title: 'Cấu hình', width: 130, value: (r) => (r.provider_source ? SOURCE[r.provider_source] ?? r.provider_source : '') },
    { key: 'input_tokens', title: 'Token đọc', width: 100, align: 'right', value: (r) => fmtMoney(r.input_tokens) },
    { key: 'output_tokens', title: 'Token viết', width: 100, align: 'right', value: (r) => fmtMoney(r.output_tokens) },
    { key: 'masked', title: 'Số chỗ đã che', width: 110, align: 'right', value: (r) => (r.masked ? fmtMoney(r.masked) : '') },
    { key: 'duration_ms', title: 'Thời gian (ms)', width: 110, align: 'right', value: (r) => (r.duration_ms === null ? '' : fmtMoney(r.duration_ms)) },
    { key: 'error', title: 'Lỗi / lý do', width: 360 },
  ], []);
  return (
    <div className="split">
      <div className="toolbar">
        <select className="inp" style={{ width: 180 }} value={status} onChange={(e) => setStatus(e.target.value)} data-testid="ai-log-status">
          <option value="">Mọi kết quả</option><option value="ok">Thành công</option><option value="error">Lỗi</option><option value="quota">Hết hạn mức</option><option value="disabled">AI tắt / tạm ngừng</option><option value="blocked">Chặn theo từ khoá</option><option value="cancelled">Người dùng dừng</option>
        </select>
        <span className="muted small">Nhật ký chỉ ghi số token, kết quả và lỗi — không ghi nội dung câu hỏi (nội dung nằm trong hội thoại của từng người).</span>
      </div>
      <div className="grow" style={{ minHeight: 0, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading} storageKey="ai-usage-log"
          exportName={`Nhat ky AI ${from} ${to}`} emptyText="Không có lượt gọi AI trong khoảng ngày" />
      </div>
    </div>
  );
}
