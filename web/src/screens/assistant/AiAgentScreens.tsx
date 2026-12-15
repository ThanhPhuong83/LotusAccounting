import { useCallback, useEffect, useState } from 'react';
import { Check, FileText, Save, X } from 'lucide-react';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { drillTo } from '../../lib/drill';
import { openVoucher } from '../cash/CashScreens';

/** Đề xuất của trợ lý (218, 219): chỉ thực hiện khi người hỏi bấm Duyệt; chứng từ lưu nháp. */
export type AgentLine = { debit_account: string; credit_account: string; amount: number; description: string | null; partner_code: string | null; partner_name: string | null };
export type AgentItem = {
  item_code: string; item_name: string; unit: string; warehouse: string | null; quantity: number; unit_price: number; discount_rate: number | null; discount: number;
  vat_rate: number | null; vat: number; amount: number;
};
export type AgentAction = {
  id: number; conversation_id: number | null; kind: string; kind_label?: string; summary: string; amount: number | null; status: string; status_label: string;
  created_at: string; expires_at: string; decided_at: string | null; result_id: number | null; result_no: string | null; error: string | null;
  display: {
    title?: string; type: string; type_name: string; date: string | null; description: string | null; partner_code: string | null; partner_name: string | null;
    bank_code: string | null; total: number; lines: AgentLine[] | null; currency?: string; exchange_rate?: number; total_vnd?: number;
    items?: AgentItem[] | null; fields?: { label: string; value: string }[] | null; target_no?: string | null; old_lines?: AgentLine[] | null;
    goods?: number | null; discount?: number | null; vat?: number | null; old_items?: AgentItem[] | null;
  } | null;
};

const STATUS_CLS: Record<string, string> = { pending: 'badge-warn', running: 'badge-warn', done: 'badge-ok', rejected: '', failed: 'badge-err', expired: '' };
const CATALOG = ['partner_create', 'item_create'];
/** Thao tác CRM (234): thẻ hiện bảng trường như danh mục. */
const CRM = ['crm_activity_create', 'crm_case_create', 'crm_opp_stage', 'crm_case_update', 'crm_lead_create', 'crm_lead_convert'];
const fmtAmt = (n: number, cur?: string) => (!cur || cur === 'VND' ? fmtMoney(n) : n.toLocaleString('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 }));

function LinesTable({ lines, total, cur }: { lines: AgentLine[]; total?: number; cur?: string }) {
  return (
    <table className="mini-table" style={{ marginTop: 4 }}>
      <thead><tr><th>TK Nợ</th><th>TK Có</th><th className="num">Số tiền{cur && cur !== 'VND' ? ` (${cur})` : ''}</th><th>Diễn giải</th><th>Đối tượng</th></tr></thead>
      <tbody>
        {lines.map((l, i) => (
          <tr key={i}><td>{l.debit_account}</td><td>{l.credit_account}</td><td className="num">{fmtAmt(l.amount, cur)}</td><td>{l.description ?? ''}</td>
            <td>{l.partner_code ? `${l.partner_code} — ${l.partner_name ?? ''}` : ''}</td></tr>
        ))}
      </tbody>
      {total !== undefined && <tfoot><tr><td colSpan={2}><b>Tổng</b></td><td className="num"><b>{fmtAmt(total, cur)}</b></td><td colSpan={2} /></tr></tfoot>}
    </table>
  );
}

function ItemsTable({ items, cur, totals }: { items: AgentItem[]; cur?: string; totals?: { goods: number; discount: number; vat: number; total: number } }) {
  const wh = items.some((it) => it.warehouse);
  return (
    <table className="mini-table" style={{ marginTop: 4 }}>
      <thead><tr><th>Mã hàng</th><th>Tên hàng</th>{wh && <th>Kho</th>}<th className="num">SL</th><th className="num">Đơn giá</th><th className="num">CK</th>
        <th className="num">Thuế suất</th><th className="num">Thành tiền</th></tr></thead>
      <tbody>
        {items.map((it, i) => (
          <tr key={i}><td>{it.item_code}</td><td>{it.item_name} ({it.unit})</td>{wh && <td>{it.warehouse ?? ''}</td>}<td className="num">{it.quantity.toLocaleString('vi-VN')}</td>
            <td className="num">{fmtAmt(it.unit_price, cur)}</td><td className="num">{it.discount ? fmtAmt(it.discount, cur) : ''}</td>
            <td className="num">{it.vat_rate === null ? '' : `${it.vat_rate}%`}</td><td className="num">{fmtAmt(it.amount, cur)}</td></tr>
        ))}
      </tbody>
      {totals && (
        <tfoot>
          <tr><td colSpan={wh ? 7 : 6}>Tiền hàng{totals.discount ? ' − chiết khấu' : ''} / thuế GTGT</td>
            <td className="num">{fmtAmt(totals.goods - totals.discount, cur)} / {fmtAmt(totals.vat, cur)}</td></tr>
          <tr><td colSpan={wh ? 7 : 6}><b>Tổng thanh toán</b></td><td className="num"><b>{fmtAmt(totals.total, cur)}</b></td></tr>
        </tfoot>
      )}
    </table>
  );
}

const APPROVE: Record<string, [string, string, string]> = {
  // [nút, câu hỏi xác nhận, nút xác nhận]
  voucher_draft: ['Duyệt — lập nháp', 'Lập chứng từ nháp theo đề xuất này? Bạn vẫn kiểm tra và ghi sổ trên màn chứng từ.', 'Lập nháp'],
  trade_draft: ['Duyệt — lập nháp', 'Lập hoá đơn nháp theo đề xuất này? Bạn vẫn kiểm tra và ghi sổ trên màn hoá đơn.', 'Lập nháp'],
  voucher_update: ['Duyệt — sửa nháp', 'Thay nội dung chứng từ nháp bằng nội dung đề xuất (thay hết dòng cũ)?', 'Sửa nháp'],
  trade_update: ['Duyệt — sửa nháp', 'Thay nội dung hoá đơn nháp bằng nội dung đề xuất (thay hết dòng hàng cũ)?', 'Sửa nháp'],
  order_update: ['Duyệt — sửa nháp', 'Thay nội dung đơn nháp bằng nội dung đề xuất (thay hết dòng hàng cũ)?', 'Sửa nháp'],
  order_draft: ['Duyệt — lập nháp', 'Lập đơn hàng / báo giá nháp theo đề xuất này?', 'Lập nháp'],
  partner_create: ['Duyệt — thêm vào danh mục', 'Thêm đối tượng này vào danh mục?', 'Thêm'],
  item_create: ['Duyệt — thêm vào danh mục', 'Thêm mặt hàng này vào danh mục?', 'Thêm'],
  crm_activity_create: ['Duyệt — tạo việc', 'Tạo việc chăm sóc khách hàng này?', 'Tạo việc'],
  crm_case_create: ['Duyệt — tạo phiếu', 'Tạo phiếu yêu cầu / khiếu nại này? Hạn xử lý tính từ lúc tạo.', 'Tạo phiếu'],
  crm_opp_stage: ['Duyệt — chuyển giai đoạn', 'Chuyển cơ hội sang giai đoạn đề xuất?', 'Chuyển giai đoạn'],
  crm_case_update: ['Duyệt — cập nhật phiếu', 'Ghi nội dung / đổi trạng thái phiếu theo đề xuất? Phần mềm không gửi gì cho khách.', 'Cập nhật phiếu'],
  crm_lead_create: ['Duyệt — tạo khách tiềm năng', 'Tạo khách tiềm năng này?', 'Tạo'],
  crm_lead_convert: ['Duyệt — chuyển thành khách hàng', 'Chuyển khách tiềm năng này thành khách hàng theo đề xuất? Lịch sử chăm sóc đi theo khách / cơ hội.', 'Chuyển'],
};
/** Thông báo / dòng kết quả sau khi duyệt thao tác CRM. */
const CRM_DONE: Record<string, (no: string) => string> = {
  crm_activity_create: () => 'Đã tạo việc chăm sóc.',
  crm_case_create: (no) => `Đã tạo phiếu ${no}.`,
  crm_opp_stage: (no) => `Đã chuyển giai đoạn cơ hội ${no}.`,
  crm_case_update: (no) => `Đã cập nhật phiếu ${no}.`,
  crm_lead_create: (no) => `Đã tạo khách tiềm năng ${no}.`,
  crm_lead_convert: (no) => `Đã chuyển thành khách hàng ${no}.`,
};

export function ActionCard({ a, onChange }: { a: AgentAction; onChange: (a: AgentAction) => void }) {
  const [busy, setBusy] = useState(false);
  const d = a.display;
  const [btn, ask, ok] = APPROVE[a.kind] ?? APPROVE.voucher_draft;
  const catalog = CATALOG.includes(a.kind);
  const crm = CRM.includes(a.kind);
  async function approve() {
    if (!(await confirmDialog(<>{ask}</>, { okText: ok }))) return;
    setBusy(true);
    try {
      const r = await post<{ status: string; result_id: number; result_no: string }>(`/assistant/actions/${a.id}/approve`, {});
      onChange({ ...a, status: 'done', status_label: 'Đã lập', result_id: r.result_id, result_no: r.result_no });
      window.dispatchEvent(new Event('erp:ai-actions-changed'));
      toast(crm ? CRM_DONE[a.kind](r.result_no) : catalog ? `Đã thêm ${r.result_no}.` : a.kind.endsWith('_update') ? `Đã sửa nháp ${r.result_no}.` : `Đã lập nháp ${r.result_no}.`);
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
      window.dispatchEvent(new Event('erp:ai-actions-changed'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const cur = d?.currency;
  return (
    <div className={`ai-action ${a.status}`} data-testid={`ai-action-${a.id}`}>
      <div className="ai-action-head">
        <FileText size={14} /> <b>{d?.title ?? 'Đề xuất lập chứng từ nháp'}</b>
        <span className={'badge ' + (STATUS_CLS[a.status] ?? '')} data-testid={`ai-action-status-${a.id}`}>
          {a.status === 'done' ? (crm ? (a.kind === 'crm_opp_stage' || a.kind === 'crm_lead_convert' ? 'Đã chuyển' : a.kind === 'crm_case_update' ? 'Đã cập nhật' : 'Đã tạo') : catalog ? 'Đã thêm' : a.kind.endsWith('_update') ? 'Đã sửa' : 'Đã lập') : a.status_label}</span>
      </div>
      {!d ? <div className="small">{a.summary}</div> : catalog || crm ? (
        <table className="mini-table" style={{ marginTop: 4 }} data-testid={`ai-action-fields-${a.id}`}>
          <tbody>{(d.fields ?? []).map((f) => <tr key={f.label}><th style={{ width: 170 }}>{f.label}</th><td>{f.value}</td></tr>)}</tbody>
        </table>
      ) : (
        <>
          <div className="small">
            {d.type_name} ({d.type}){d.date ? <> · ngày {fmtDate(d.date)}</> : null}{d.partner_name ? <> · {d.partner_code} — {d.partner_name}</> : null}
            {d.bank_code ? <> · TK ngân hàng {d.bank_code}</> : null}
            {cur && cur !== 'VND' ? <> · <b>{cur}</b>, tỷ giá {fmtMoney(d.exchange_rate ?? 0)} — quy đổi {fmtMoney(d.total_vnd ?? 0)} đ</> : null}
          </div>
          {d.description && <div className="small">Diễn giải: {d.description}</div>}
          {(d.fields ?? []).map((f) => <div key={f.label} className="small">{f.label}: {f.value}</div>)}
          {d.items ? (
            <>
              {d.old_items && <><div className="small muted" style={{ marginTop: 4 }}>Nội dung hiện tại của {d.target_no}:</div><ItemsTable items={d.old_items} cur={cur} /></>}
              {d.old_items && <div className="small" style={{ marginTop: 4 }}><b>Sửa thành:</b></div>}
              <ItemsTable items={d.items} cur={cur} totals={{ goods: d.goods ?? 0, discount: d.discount ?? 0, vat: d.vat ?? 0, total: d.total }} />
            </>
          ) : (
            <>
              {d.old_lines && <><div className="small muted" style={{ marginTop: 4 }}>Nội dung hiện tại của {d.target_no}:</div><LinesTable lines={d.old_lines} cur={cur} /></>}
              {d.old_lines && <div className="small" style={{ marginTop: 4 }}><b>Sửa thành:</b></div>}
              <LinesTable lines={d.lines ?? []} total={d.total} cur={cur} />
            </>
          )}
        </>
      )}
      {a.status === 'pending' && (
        <div className="ai-action-btns">
          <button className="btn btn-primary btn-sm" disabled={busy} onClick={approve} data-testid={`ai-action-approve-${a.id}`}><Check size={13} /> {btn}</button>
          <button className="btn btn-sm" disabled={busy} onClick={reject} data-testid={`ai-action-reject-${a.id}`}><X size={13} /> Từ chối</button>
          <span className="muted small">Hết hạn {fmtDateTime(a.expires_at)}. Trợ lý không tự làm — chỉ thực hiện khi bạn duyệt{catalog || crm ? '' : '; ghi sổ vẫn làm trên màn chứng từ'}.</span>
        </div>
      )}
      {a.status === 'done' && a.result_id && (
        crm ? (a.kind === 'crm_case_create' || a.kind === 'crm_case_update'
          ? <div className="small">{a.kind === 'crm_case_create' ? 'Đã tạo phiếu' : 'Đã cập nhật phiếu'} <button className="link-btn" data-testid={`ai-action-open-${a.id}`} onClick={() => drillTo('crm/cases', { case_id: a.result_id })}>{a.result_no}</button>.</div>
          : a.kind === 'crm_opp_stage'
          ? <div className="small">Đã chuyển giai đoạn cơ hội <button className="link-btn" data-testid={`ai-action-open-${a.id}`} onClick={() => drillTo('crm/pipeline', {})}>{a.result_no}</button>.</div>
          : a.kind === 'crm_lead_convert'
          ? <div className="small">Đã chuyển thành khách hàng <button className="link-btn" data-testid={`ai-action-open-${a.id}`} onClick={() => drillTo('crm/customer360', { partner_id: a.result_id })}>{a.result_no}</button> — mở hồ sơ khách hàng.</div>
          : a.kind === 'crm_lead_create'
          ? <div className="small">Đã tạo khách tiềm năng <button className="link-btn" data-testid={`ai-action-open-${a.id}`} onClick={() => drillTo('crm/leads', {})}>{a.result_no}</button>.</div>
          : <div className="small">Đã tạo việc chăm sóc — xem ở <button className="link-btn" data-testid={`ai-action-open-${a.id}`} onClick={() => drillTo('crm/activities', {})}>Lịch chăm sóc khách hàng</button>.</div>)
        : catalog ? <div className="small">Đã thêm <b data-testid={`ai-action-open-${a.id}`}>{a.result_no}</b> vào danh mục.</div>
        : a.kind.startsWith('order_') ? <div className="small">{a.kind === 'order_update' ? 'Đã sửa nháp' : 'Đã lập nháp'} <b data-testid={`ai-action-open-${a.id}`}>{a.result_no}</b> — xem và xác nhận đơn trên màn đơn hàng / báo giá.</div> : (
          <div className="small">
            {a.kind.endsWith('_update') ? 'Đã sửa nháp' : 'Đã lập nháp'} <button className="link-btn" data-testid={`ai-action-open-${a.id}`} onClick={() => openVoucher(d?.type, a.result_id)}>{a.result_no}</button> — kiểm tra rồi ghi sổ trên màn chứng từ.
          </div>
        )
      )}
      {a.status === 'failed' && a.error && <div className="text-err small">{a.error}</div>}
    </div>
  );
}

// ---------------------------------------------------------------- Quản trị

type CompanyAgent = {
  id: number; code: string; name: string; enabled: boolean; actions: string[]; voucher_types: string[]; max_amount: number | null; pending_hours: number;
  schedules: boolean; active_schedules: number;
  updated_at: string | null; updated_by_name: string | null;
};
type AdminAction = {
  id: number; company_code: string; username: string; summary: string; amount: number | null; status: string; status_label: string; created_at: string;
  decided_at: string | null; result_no: string | null; error: string | null;
};
type AgentAdmin = {
  companies: CompanyAgent[]; actions: AdminAction[]; kinds: { code: string; label: string; perm: string }[]; voucher_types: { code: string; name: string }[];
  roles: { id: number; code: string; name: string; ai_agent: boolean; voucher_edit: boolean; cat_edit: boolean; crm_edit: boolean; ai_use: boolean }[];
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
      const r = await put<{ expired: number }>(`/admin/ai/agent/${f.id}`, { enabled: f.enabled, actions: f.actions, voucher_types: f.voucher_types, max_amount: m, pending_hours: f.pending_hours, schedules: f.schedules });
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
        Trợ lý được <b>đề xuất</b> lập chứng từ nháp, thêm danh mục, tạo việc chăm sóc / phiếu yêu cầu CRM khi người dùng yêu cầu. Phần mềm kiểm tra đề xuất (TK, đối tượng, kỳ khoá…) rồi hiện thẻ cho chính người hỏi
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
        <div className="fld" style={{ gridColumn: '1 / -1' }}><span>Thao tác trợ lý được đề xuất</span>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }}>
            {data.kinds.map((k) => (
              <label key={k.code} className="fld-check" title={k.perm === 'cat.edit' ? 'Người duyệt cần quyền sửa danh mục' : k.perm === 'crm.edit' ? 'Người duyệt cần quyền thao tác CRM' : 'Người duyệt cần quyền lập chứng từ'}>
                <input type="checkbox" data-testid={`aga-kind-${k.code}`} checked={f.actions.includes(k.code)}
                  onChange={(e) => setF({ ...f, actions: e.target.checked ? [...f.actions, k.code] : f.actions.filter((x) => x !== k.code) })} /> {k.label}</label>
            ))}
          </div></div>
        <div className="fld" style={{ gridColumn: '1 / -1' }}><span>Loại chứng từ trợ lý được đề xuất</span>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }}>
            {data.voucher_types.map((t) => (
              <label key={t.code} className="fld-check"><input type="checkbox" data-testid={`aga-type-${t.code}`} checked={f.voucher_types.includes(t.code)}
                onChange={(e) => setF({ ...f, voucher_types: e.target.checked ? [...f.voucher_types, t.code] : f.voucher_types.filter((x) => x !== t.code) })} /> {t.code} — {t.name}</label>
            ))}
          </div></div>
        <label className="fld-check" style={{ gridColumn: '1 / -1' }}><input type="checkbox" checked={f.schedules} data-testid="aga-schedules"
          onChange={(e) => setF({ ...f, schedules: e.target.checked })} /> Cho người dùng đặt <b>lịch hỏi trợ lý</b> (trợ lý tự chạy câu hỏi theo lịch bằng quyền của người đặt;
          đề xuất vẫn chờ duyệt){f.active_schedules ? <span className="muted"> — đang có {f.active_schedules} lịch chạy</span> : null}</label>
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
          : agentRoles.map((r) => {
              const ok = r.ai_use && (r.voucher_edit || r.cat_edit || r.crm_edit);
              const has = [r.voucher_edit && 'chứng từ', r.cat_edit && 'danh mục', r.crm_edit && 'CRM'].filter(Boolean);
              const note = !ok ? ' (thiếu quyền)' : has.length < 3 ? ` (chỉ ${has.join(', ')})` : '';
              return <span key={r.id} className={'badge ' + (ok ? 'badge-info' : 'badge-warn')} style={{ marginRight: 6 }}
                title={ok ? 'Đề xuất chứng từ cần quyền lập chứng từ; thêm danh mục cần quyền sửa danh mục; việc chăm sóc / phiếu yêu cầu cần quyền thao tác CRM' : 'Vai trò thiếu quyền hỏi đáp AI hoặc quyền lập chứng từ / sửa danh mục / thao tác CRM — chưa dùng được'}>{r.code}{note}</span>;
            })}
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
