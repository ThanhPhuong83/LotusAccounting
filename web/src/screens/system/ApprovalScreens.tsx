import { useEffect, useMemo, useState } from 'react';
import { Check, ExternalLink, Pencil, Plus, RefreshCw, Trash2, Undo2, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { askNote } from '../../components/ApprovalPanel';
import { del, errorText, get, post } from '../../lib/api';
import { can, getSession } from '../../lib/session';
import { drillTo } from '../../lib/drill';
import { VOUCHER_TYPES, voucherDef } from '../voucherTypes';
import { TRADE_TYPES, openTradeVoucher } from '../trade/tradeTypes';
import { SCREEN_OF } from '../VoucherScreen';

// ================================================================ Phê duyệt chứng từ (danh sách lần gửi duyệt)

type Row = {
  id: number; voucher_id: number | null; cash_request_id: number | null; doc_kind: 'voucher' | 'cash_request'; doc_type: string; doc_no: string | null;
  amount: number; current_amount: number | null; rule_name: string; levels: number; current_level: number;
  status: 'pending' | 'approved' | 'rejected' | 'recalled'; submitted_at: string; decided_at: string | null; submit_note: string | null;
  submitted_by_name: string | null; doc_date: string | null; partner_name: string | null; description: string | null;
  voucher_status: string | null; request_status: string | null; step_name: string; approver: string | null; can_act: boolean; reject_note: string | null;
};
const STATUS: Record<Row['status'], string> = { pending: 'Chờ duyệt', approved: 'Đã duyệt', rejected: 'Từ chối', recalled: 'Đã thu hồi' };

/** Tên loại chứng từ / đề nghị. */
export function docTypeTitle(kind: string, type: string) {
  if (kind === 'cash_request') return type === 'payment' ? 'Đề nghị chi' : 'Đề nghị thu';
  return (TRADE_TYPES as Record<string, { title: string }>)[type]?.title ?? voucherDef(type).title;
}

/** Mở chứng từ / đề nghị ở đúng màn. */
export function openApprovalDoc(r: { doc_kind: string; doc_type: string; voucher_id: number | null }) {
  if (r.doc_kind === 'cash_request') return void (window.location.hash = '#/cash/requests');
  if (!r.voucher_id) return;
  if (openTradeVoucher(r.doc_type, r.voucher_id)) return;
  const screen = (SCREEN_OF as Record<string, string>)[r.doc_type];
  if (screen) drillTo(screen, { open: r.voucher_id });
}

export function ApprovalScreen() {
  const [scope, setScope] = useState<'mine' | 'sent' | 'all'>('mine');
  const [rows, setRows] = useState<Row[]>([]);
  const [sel, setSel] = useState<Row | null>(null);
  const [loading, setLoading] = useState(false);
  const me = getSession()?.user;
  const load = async () => {
    setLoading(true);
    try {
      const r = await get<Row[]>('/approvals', { scope });
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.id === s.id) ?? r[0] ?? null : r[0] ?? null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, [scope]); // eslint-disable-line react-hooks/exhaustive-deps

  async function decide(r: Row, approve: boolean) {
    const note = askNote(!approve);
    if (note === null) return;
    try {
      await post(`/approvals/${r.id}/${approve ? 'approve' : 'reject'}`, { note: note || null });
      toast(approve ? (r.current_level < r.levels ? `Đã duyệt cấp ${r.current_level} — chuyển cấp ${r.current_level + 1}.` : 'Đã duyệt xong.') : 'Đã từ chối.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function recall(r: Row) {
    if (!(await confirmDialog(<>Thu hồi lần gửi duyệt <b>{r.doc_no}</b>?</>, { okText: 'Thu hồi' }))) return;
    try {
      await post(`/approvals/${r.id}/recall`, {});
      toast('Đã thu hồi.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'doc_no', title: 'Số', width: 120, render: (r) => <span className="link">{r.doc_no}</span> },
    { key: 'doc_type', title: 'Loại', width: 150, value: (r) => docTypeTitle(r.doc_kind, r.doc_type) },
    { key: 'doc_date', title: 'Ngày', type: 'date', width: 95 },
    { key: 'partner_name', title: 'Đối tượng', width: 190 },
    { key: 'description', title: 'Diễn giải', width: 240 },
    { key: 'amount', title: 'Số tiền gửi duyệt', type: 'money', width: 130, total: true },
    {
      key: 'current_amount', title: 'Số tiền hiện tại', type: 'money', width: 125,
      cellClass: (r) => (r.current_amount !== null && Number(r.current_amount) > Number(r.amount) ? 'cell-warn' : undefined),
    },
    { key: 'status', title: 'Trạng thái', width: 100, value: (r) => STATUS[r.status] },
    {
      key: 'step_name', title: 'Cấp đang chờ', width: 210,
      value: (r) => (r.status === 'pending' ? `${r.current_level}/${r.levels} · ${r.step_name} (${r.approver})` : ''),
    },
    { key: 'rule_name', title: 'Quy trình', width: 170 },
    { key: 'submitted_by_name', title: 'Người gửi', width: 140 },
    { key: 'submitted_at', title: 'Gửi lúc', type: 'date', width: 95 },
    { key: 'reject_note', title: 'Lý do từ chối', width: 180 },
  ], []);

  const canRecall = sel?.status === 'pending' && (sel.submitted_by_name === me?.full_name || me?.is_admin) && can('voucher.edit');
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg">
          <button className={scope === 'mine' ? 'on' : ''} onClick={() => setScope('mine')}>Chờ tôi duyệt</button>
          <button className={scope === 'sent' ? 'on' : ''} onClick={() => setScope('sent')}>Tôi đã gửi</button>
          <button className={scope === 'all' ? 'on' : ''} onClick={() => setScope('all')}>Tất cả</button>
        </div>
        <button className="btn btn-primary" disabled={!sel?.can_act} onClick={() => sel && decide(sel, true)}><Check size={14} /> Duyệt</button>
        <button className="btn" disabled={!sel?.can_act} onClick={() => sel && decide(sel, false)}><X size={14} /> Từ chối</button>
        <button className="btn" disabled={!canRecall} onClick={() => sel && recall(sel)}><Undo2 size={14} /> Thu hồi</button>
        <button className="btn" disabled={!sel} onClick={() => sel && openApprovalDoc(sel)}><ExternalLink size={14} /> Mở chứng từ</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /></button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={setSel}
          onOpen={openApprovalDoc} rowClass={(r) => (r.can_act ? 'row-pending' : undefined)}
          storageKey="approvals" exportName="Phe duyet chung tu"
          emptyText={scope === 'mine' ? 'Không có chứng từ nào chờ bạn duyệt' : 'Chưa có lần gửi duyệt nào'} />
      </div>
    </div>
  );
}

// ================================================================ Quy trình phê duyệt (khai báo)

type Step = { name: string; user_id: number | null; role_id: number | null; user_name?: string | null; role_name?: string | null };
type Rule = {
  id: number; name: string; doc_kind: 'voucher' | 'cash_request'; doc_types: string[]; min_amount: number; is_active: boolean; note: string | null;
  pending: number; steps: (Step & { level: number })[];
};
type Pick = { id: number; name: string };

/** Loại chứng từ chọn được cho quy trình (chứng từ tiền / phiếu kế toán + chứng từ mua bán, kho). */
const DOC_TYPES: { code: string; title: string }[] = [
  ...Object.values(VOUCHER_TYPES).map((t) => ({ code: t.code as string, title: t.title })),
  ...Object.entries(TRADE_TYPES).map(([code, t]) => ({ code, title: (t as { title: string }).title })),
];
const REQ_TYPES = [{ code: 'payment', title: 'Đề nghị chi' }, { code: 'receipt', title: 'Đề nghị thu' }];

export function ApprovalRuleScreen() {
  const [rows, setRows] = useState<Rule[]>([]);
  const [sel, setSel] = useState<Rule | null>(null);
  const [edit, setEdit] = useState<Rule | 'new' | null>(null);
  const admin = can('sys.admin');
  const load = () => get<Rule[]>('/approval-rules').then((r) => {
    setRows(r);
    setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
  }, (e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);

  async function remove(r: Rule) {
    if (!(await confirmDialog(<>Xoá quy trình <b>{r.name}</b>? Lần gửi duyệt đang chờ vẫn duyệt tiếp theo các cấp đã chụp lúc gửi.</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/approval-rules/${r.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Rule>[]>(() => [
    { key: 'name', title: 'Tên quy trình', width: 220 },
    { key: 'doc_kind', title: 'Áp dụng cho', width: 110, value: (r) => (r.doc_kind === 'voucher' ? 'Chứng từ' : 'Đề nghị thu, chi') },
    {
      key: 'doc_types', title: 'Loại', width: 230,
      value: (r) => r.doc_types.map((t) => (r.doc_kind === 'voucher' ? t : REQ_TYPES.find((x) => x.code === t)?.title ?? t)).join(', '),
    },
    { key: 'min_amount', title: 'Số tiền từ', type: 'money', width: 120 },
    { key: 'steps', title: 'Các cấp duyệt', width: 380, value: (r) => r.steps.map((s) => `${s.level}. ${s.name} (${s.user_name ?? 'vai trò ' + s.role_name})`).join(' → ') },
    { key: 'is_active', title: 'Đang dùng', width: 85, align: 'center', value: (r) => (r.is_active ? '✓' : '') },
    { key: 'pending', title: 'Đang chờ', width: 80, type: 'number', decimals: 0 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!admin} onClick={() => setEdit('new')}><Plus size={14} /> Thêm quy trình</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => sel && setEdit(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Xoá</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /></button>
        <span className="muted small">Chứng từ khớp quy trình (loại + số tiền từ ngưỡng) phải duyệt đủ các cấp mới ghi sổ được; nhiều quy trình cùng khớp → lấy quy trình có ngưỡng cao nhất.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={setSel}
          onOpen={(r) => admin && setEdit(r)} storageKey="approval-rules" exportName="Quy trinh phe duyet" emptyText="Chưa khai quy trình phê duyệt — chứng từ ghi sổ không cần duyệt" />
      </div>
      {edit && <RuleForm init={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </div>
  );
}

function RuleForm({ init, onClose, onSaved }: { init: Rule | null; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({
    name: init?.name ?? '', doc_kind: init?.doc_kind ?? 'voucher' as Rule['doc_kind'], doc_types: init?.doc_types ?? ['PC', 'BN'],
    min_amount: init ? Number(init.min_amount) : 0 as number | null, is_active: init?.is_active ?? true, note: init?.note ?? '',
  });
  const [steps, setSteps] = useState<Step[]>(init?.steps.map((s) => ({ name: s.name, user_id: s.user_id, role_id: s.role_id })) ?? [{ name: 'Kế toán trưởng', user_id: null, role_id: null }]);
  const [users, setUsers] = useState<Pick[]>([]);
  const [roles, setRoles] = useState<Pick[]>([]);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<{ id: number; full_name: string; username: string; is_active: boolean }[]>('/users').then((u) => setUsers(u.filter((x) => x.is_active).map((x) => ({ id: x.id, name: `${x.full_name} (${x.username})` }))), () => {});
    get<{ id: number; name: string }[]>('/roles').then((r) => setRoles(r.map((x) => ({ id: x.id, name: x.name }))), () => {});
  }, []);
  const types = f.doc_kind === 'voucher' ? DOC_TYPES : REQ_TYPES;
  const who = useMemo(() => [
    ...users.map((u) => ({ value: 'u' + u.id, label: u.name, sub: 'Người dùng' })),
    ...roles.map((r) => ({ value: 'r' + r.id, label: 'Vai trò: ' + r.name, sub: 'Mọi người có vai trò này' })),
  ], [users, roles]);

  function setKind(k: Rule['doc_kind']) {
    setF({ ...f, doc_kind: k, doc_types: k === 'voucher' ? ['PC', 'BN'] : ['payment'] });
  }
  function toggle(code: string) {
    setF({ ...f, doc_types: f.doc_types.includes(code) ? f.doc_types.filter((x) => x !== code) : [...f.doc_types, code] });
  }
  async function save() {
    setErr('');
    try {
      await post('/approval-rules', { id: init?.id ?? null, ...f, min_amount: f.min_amount ?? 0, note: f.note || null, steps });
      toast('Đã lưu quy trình.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }

  return (
    <Dialog title={init ? 'Sửa quy trình phê duyệt' : 'Thêm quy trình phê duyệt'} onClose={onClose} width="min(760px, 96vw)"
      footer={<>{err && <div className="form-error grow">{err}</div>}<button className="btn" onClick={onClose}>Đóng</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Tên quy trình</span><input className="inp" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} autoFocus /></label>
        <label className="fld"><span>Áp dụng cho</span>
          <select className="inp" value={f.doc_kind} onChange={(e) => setKind(e.target.value as Rule['doc_kind'])}>
            <option value="voucher">Chứng từ</option><option value="cash_request">Đề nghị thu, chi</option>
          </select>
        </label>
        <label className="fld"><span>Số tiền từ (VND)</span><MoneyInput value={f.min_amount} onChange={(v) => setF({ ...f, min_amount: v })} /></label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
      </div>
      <div className="fld" style={{ marginTop: 8 }}>
        <span>Loại {f.doc_kind === 'voucher' ? 'chứng từ' : 'đề nghị'} cần duyệt</span>
        <div className="apv-types">
          {types.map((t) => (
            <label key={t.code}><input type="checkbox" checked={f.doc_types.includes(t.code)} onChange={() => toggle(t.code)} /> {t.title}</label>
          ))}
        </div>
      </div>
      <div className="fld" style={{ marginTop: 8 }}>
        <span>Các cấp duyệt (duyệt lần lượt từ cấp 1; người gửi không tự duyệt)</span>
        <table className="plain-table">
          <thead><tr><th style={{ width: 40 }}>Cấp</th><th>Tên cấp</th><th>Người duyệt / vai trò</th><th style={{ width: 36 }} /></tr></thead>
          <tbody>
            {steps.map((s, i) => (
              <tr key={i}>
                <td className="center">{i + 1}</td>
                <td><input className="inp" value={s.name} onChange={(e) => setSteps(steps.map((x, k) => (k === i ? { ...x, name: e.target.value } : x)))} /></td>
                <td>
                  <Combo value={s.user_id ? 'u' + s.user_id : s.role_id ? 'r' + s.role_id : null} options={who} dropdownWidth={360}
                    onChange={(v) => setSteps(steps.map((x, k) => (k === i ? { ...x, user_id: v?.startsWith('u') ? Number(v.slice(1)) : null, role_id: v?.startsWith('r') ? Number(v.slice(1)) : null } : x)))} />
                </td>
                <td><button className="icon-btn" title="Bỏ cấp này" disabled={steps.length === 1} onClick={() => setSteps(steps.filter((_, k) => k !== i))}><Trash2 size={14} /></button></td>
              </tr>
            ))}
          </tbody>
        </table>
        <button className="btn btn-sm" style={{ marginTop: 6 }} disabled={steps.length >= 9} onClick={() => setSteps([...steps, { name: `Cấp ${steps.length + 1}`, user_id: null, role_id: null }])}>
          <Plus size={14} /> Thêm cấp
        </button>
      </div>
      <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú</span><input className="inp" value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      <p className="muted small">Ví dụ: chi tiền từ 10 triệu: Trưởng phòng → Kế toán trưởng; từ 100 triệu thêm quy trình riêng có cấp Giám đốc.</p>
    </Dialog>
  );
}
