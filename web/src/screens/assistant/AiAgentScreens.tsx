import { useCallback, useEffect, useState } from 'react';
import { Check, FileText, Save, X } from 'lucide-react';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { openVoucher } from '../cash/CashScreens';

/** Đề xuất của trợ lý (218): chỉ lập khi người hỏi bấm Duyệt; chứng từ lưu nháp. */
export type AgentLine = { debit_account: string; credit_account: string; amount: number; description: string | null; partner_code: string | null; partner_name: string | null };
export type AgentAction = {
  id: number; conversation_id: number | null; kind: string; summary: string; amount: number | null; status: string; status_label: string;
  created_at: string; expires_at: string; decided_at: string | null; result_id: number | null; result_no: string | null; error: string | null;
  display: { type: string; type_name: string; date: string; description: string; partner_code: string | null; partner_name: string | null; bank_code: string | null;
    total: number; lines: AgentLine[] } | null;
};

const STATUS_CLS: Record<string, string> = { pending: 'badge-warn', running: 'badge-warn', done: 'badge-ok', rejected: '', failed: 'badge-err', expired: '' };

export function ActionCard({ a, onChange }: { a: AgentAction; onChange: (a: AgentAction) => void }) {
  const [busy, setBusy] = useState(false);
  const d = a.display;
  async function approve() {
    if (!(await confirmDialog(<>Lập chứng từ <b>nháp</b> theo đề xuất này? Bạn vẫn kiểm tra và ghi sổ trên màn chứng từ.</>, { okText: 'Lập nháp' }))) return;
    setBusy(true);
    try {
      const r = await post<{ status: string; voucher_id: number; voucher_no: string }>(`/assistant/actions/${a.id}/approve`, {});
      onChange({ ...a, status: 'done', status_label: 'Đã lập', result_id: r.voucher_id, result_no: r.voucher_no });
      toast(`Đã lập nháp ${r.voucher_no}.`);
    } catch (e) {
      toast(errorText(e), 'error');
      // Trạng thái có thể đã đổi (hết hạn / không lập được) — đọc lại.
      get<AgentAction[]>(`/assistant/actions${a.conversation_id ? `?conversation_id=${a.conversation_id}` : ''}`)
        .then((xs) => { const x = xs.find((y) => y.id === a.id); if (x) onChange(x); }, () => undefined);
    } finally {
      setBusy(false);
    }
  }
  async function reject() {
    setBusy(true);
    try {
      await post(`/assistant/actions/${a.id}/reject`, {});
      onChange({ ...a, status: 'rejected', status_label: 'Đã từ chối' });
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className={`ai-action ${a.status}`} data-testid={`ai-action-${a.id}`}>
      <div className="ai-action-head">
        <FileText size={14} /> <b>Đề xuất lập chứng từ nháp</b>
        <span className={'badge ' + (STATUS_CLS[a.status] ?? '')} data-testid={`ai-action-status-${a.id}`}>{a.status_label}</span>
      </div>
      {d ? (
        <>
          <div className="small">
            {d.type_name} ({d.type}) · ngày {fmtDate(d.date)}{d.partner_name ? <> · {d.partner_code} — {d.partner_name}</> : null}{d.bank_code ? <> · TK ngân hàng {d.bank_code}</> : null}
          </div>
          <div className="small">Diễn giải: {d.description}</div>
          <table className="mini-table" style={{ marginTop: 4 }}>
            <thead><tr><th>TK Nợ</th><th>TK Có</th><th className="num">Số tiền</th><th>Diễn giải</th><th>Đối tượng</th></tr></thead>
            <tbody>
              {d.lines.map((l, i) => (
                <tr key={i}><td>{l.debit_account}</td><td>{l.credit_account}</td><td className="num">{fmtMoney(l.amount)}</td><td>{l.description ?? ''}</td>
                  <td>{l.partner_code ? `${l.partner_code} — ${l.partner_name ?? ''}` : ''}</td></tr>
              ))}
            </tbody>
            <tfoot><tr><td colSpan={2}><b>Tổng</b></td><td className="num"><b>{fmtMoney(d.total)}</b></td><td colSpan={2} /></tr></tfoot>
          </table>
        </>
      ) : <div className="small">{a.summary}</div>}
      {a.status === 'pending' && (
        <div className="ai-action-btns">
          <button className="btn btn-primary btn-sm" disabled={busy} onClick={approve} data-testid={`ai-action-approve-${a.id}`}><Check size={13} /> Duyệt — lập nháp</button>
          <button className="btn btn-sm" disabled={busy} onClick={reject} data-testid={`ai-action-reject-${a.id}`}><X size={13} /> Từ chối</button>
          <span className="muted small">Hết hạn {fmtDateTime(a.expires_at)}. Trợ lý không tự lập — chỉ lập khi bạn duyệt; ghi sổ vẫn làm trên màn chứng từ.</span>
        </div>
      )}
      {a.status === 'done' && a.result_id && (
        <div className="small">
          Đã lập nháp <button className="link-btn" data-testid={`ai-action-open-${a.id}`} onClick={() => openVoucher(d?.type, a.result_id)}>{a.result_no}</button> — kiểm tra rồi ghi sổ trên màn chứng từ.
        </div>
      )}
      {a.status === 'failed' && a.error && <div className="text-err small">{a.error}</div>}
    </div>
  );
}

// ---------------------------------------------------------------- Quản trị

type CompanyAgent = {
  id: number; code: string; name: string; enabled: boolean; actions: string[]; voucher_types: string[]; max_amount: number | null; pending_hours: number;
  updated_at: string | null; updated_by_name: string | null;
};
type AdminAction = {
  id: number; company_code: string; username: string; summary: string; amount: number | null; status: string; status_label: string; created_at: string;
  decided_at: string | null; result_no: string | null; error: string | null;
};
type AgentAdmin = {
  companies: CompanyAgent[]; actions: AdminAction[]; kinds: { code: string; label: string }[]; voucher_types: { code: string; name: string }[];
  roles: { id: number; code: string; name: string; ai_agent: boolean; voucher_edit: boolean; ai_use: boolean }[];
  limits: { max_pending_hours: number; max_lines: number; max_pending_per_user: number };
};

export function AgentPanel() {
  const [data, setData] = useState<AgentAdmin | null>(null);
  const [cid, setCid] = useState<number | null>(null);
  const [f, setF] = useState<CompanyAgent | null>(null);
  const [max, setMax] = useState('');
  const load = useCallback(() => {
    get<AgentAdmin>('/admin/ai/agent').then((d) => {
      setData(d);
      const c = d.companies.find((x) => x.id === cid) ?? d.companies[0] ?? null;
      setCid(c?.id ?? null);
      setF(c);
      setMax(c?.max_amount ? String(c.max_amount) : '');
    }, (e) => toast(errorText(e), 'error'));
  }, [cid]);
  useEffect(load, []);   // eslint-disable-line react-hooks/exhaustive-deps

  function pick(id: number) {
    const c = data?.companies.find((x) => x.id === id) ?? null;
    setCid(id);
    setF(c);
    setMax(c?.max_amount ? String(c.max_amount) : '');
  }
  async function save() {
    if (!f) return;
    const m = max.trim() === '' ? null : Number(max.replace(/[.\s]/g, ''));
    if (m !== null && !Number.isFinite(m)) { toast('Số tiền tối đa không hợp lệ.', 'error'); return; }
    try {
      const r = await put<{ expired: number }>(`/admin/ai/agent/${f.id}`, { enabled: f.enabled, actions: f.actions, voucher_types: f.voucher_types, max_amount: m, pending_hours: f.pending_hours });
      toast(r.expired ? `Đã lưu — ${r.expired} đề xuất đang chờ hết hiệu lực.` : 'Đã lưu.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  if (!data || !f) return <div className="page-pad muted">Đang tải…</div>;
  const agentRoles = data.roles.filter((r) => r.ai_agent);
  return (
    <div className="page-pad" style={{ maxWidth: 1100 }} data-testid="ai-agent">
      <div className="muted small" style={{ marginBottom: 8 }}>
        Trợ lý được <b>đề xuất</b> lập chứng từ nháp khi người dùng yêu cầu. Phần mềm kiểm tra đề xuất (TK, đối tượng, kỳ khoá…) rồi hiện thẻ cho chính người hỏi
        bấm <b>Duyệt</b> hoặc <b>Từ chối</b> — trợ lý không tự lập, không ghi sổ. Khi duyệt, phần mềm kiểm lại cấu hình dưới đây và quyền của người duyệt
        (quyền <i>Lập chứng từ nháp qua trợ lý AI</i> ở tab Quyền AI theo vai trò + quyền lập chứng từ + phạm vi dữ liệu).
      </div>
      <div className="form-grid" style={{ gridTemplateColumns: 'repeat(2, minmax(0, 1fr))' }}>
        <label className="fld"><span>Đơn vị</span>
          <select className="inp" value={cid ?? ''} onChange={(e) => pick(Number(e.target.value))} data-testid="aga-company">
            {data.companies.map((c) => <option key={c.id} value={c.id}>{c.code} — {c.name}{c.enabled ? ' (đang bật)' : ''}</option>)}
          </select></label>
        <label className="fld-check" style={{ alignSelf: 'end' }}><input type="checkbox" checked={f.enabled} data-testid="aga-enabled"
          onChange={(e) => setF({ ...f, enabled: e.target.checked })} /> Bật trợ lý lập chứng từ cho đơn vị này</label>
        <div className="fld"><span>Loại chứng từ trợ lý được đề xuất</span>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }}>
            {data.voucher_types.map((t) => (
              <label key={t.code} className="fld-check"><input type="checkbox" data-testid={`aga-type-${t.code}`} checked={f.voucher_types.includes(t.code)}
                onChange={(e) => setF({ ...f, voucher_types: e.target.checked ? [...f.voucher_types, t.code] : f.voucher_types.filter((x) => x !== t.code) })} /> {t.code} — {t.name}</label>
            ))}
          </div></div>
        <div />
        <label className="fld"><span>Tổng tiền tối đa mỗi đề xuất (VND, để trống = không giới hạn)</span>
          <input className="inp num" value={max} data-testid="aga-max" onChange={(e) => setMax(e.target.value)} placeholder="Không giới hạn" /></label>
        <label className="fld"><span>Đề xuất chờ duyệt còn hiệu lực (giờ, 1–{data.limits.max_pending_hours})</span>
          <input className="inp num" type="number" min={1} max={data.limits.max_pending_hours} value={f.pending_hours} data-testid="aga-hours"
            onChange={(e) => setF({ ...f, pending_hours: Number(e.target.value) })} /></label>
      </div>
      <div style={{ display: 'flex', gap: 8, alignItems: 'center', marginTop: 8 }}>
        <button className="btn btn-primary" onClick={save} data-testid="aga-save"><Save size={14} /> Lưu</button>
        {f.updated_at && <span className="muted small">Sửa lần cuối {fmtDateTime(f.updated_at)}{f.updated_by_name ? ` bởi ${f.updated_by_name}` : ''}.</span>}
      </div>
      <div className="small" style={{ marginTop: 10 }} data-testid="aga-roles">
        Vai trò được dùng: {agentRoles.length === 0 ? <span className="muted">chưa cấp cho vai trò nào (tab Quyền AI theo vai trò).</span>
          : agentRoles.map((r) => <span key={r.id} className={'badge ' + (r.voucher_edit && r.ai_use ? 'badge-info' : 'badge-warn')} style={{ marginRight: 6 }}
              title={r.voucher_edit && r.ai_use ? undefined : 'Vai trò thiếu quyền lập chứng từ hoặc quyền hỏi đáp AI — chưa dùng được'}>{r.code}{r.voucher_edit && r.ai_use ? '' : ' (thiếu quyền)'}</span>)}
        {' '}<span className="muted">Mỗi người tối đa {data.limits.max_pending_per_user} đề xuất đang chờ, {data.limits.max_lines} dòng mỗi chứng từ.</span>
      </div>
      <h4 style={{ marginTop: 16 }}>Đề xuất gần đây</h4>
      <table className="mini-table" data-testid="aga-actions">
        <thead><tr><th>Lúc</th><th>Đơn vị</th><th>Người hỏi</th><th>Nội dung</th><th className="num">Tổng tiền</th><th>Trạng thái</th><th>Chứng từ</th></tr></thead>
        <tbody>
          {data.actions.map((a) => (
            <tr key={a.id} data-testid="aga-row">
              <td>{fmtDateTime(a.created_at)}</td><td>{a.company_code}</td><td>{a.username}</td><td>{a.summary}{a.error ? <div className="text-err small">{a.error}</div> : null}</td>
              <td className="num">{a.amount === null ? '' : fmtMoney(a.amount)}</td><td>{a.status_label}</td><td>{a.result_no ?? ''}</td>
            </tr>
          ))}
          {data.actions.length === 0 && <tr><td colSpan={7} className="muted">Chưa có đề xuất.</td></tr>}
        </tbody>
      </table>
    </div>
  );
}
