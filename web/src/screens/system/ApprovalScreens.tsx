import { useEffect, useMemo, useState } from 'react';
import { Check, CheckCheck, ExternalLink, Pencil, Plus, RefreshCw, Trash2, Undo2, UserCheck, Wand2, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { askNote } from '../../components/ApprovalPanel';
import { del, errorText, get, post } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can, getSession } from '../../lib/session';
import { drillTo } from '../../lib/drill';
import { VOUCHER_TYPES, voucherDef } from '../voucherTypes';
import { TRADE_TYPES, openTradeVoucher } from '../trade/tradeTypes';
import { SCREEN_OF } from '../VoucherScreen';

// ================================================================ Phê duyệt chứng từ (danh sách lần gửi duyệt)

type Row = {
  id: number; voucher_id: number | null; cash_request_id: number | null; order_id: number | null; doc_kind: 'voucher' | 'cash_request' | 'order';
  doc_type: string; doc_no: string | null;
  amount: number; current_amount: number | null; rule_name: string; levels: number; current_level: number;
  status: 'pending' | 'approved' | 'rejected' | 'recalled'; submitted_at: string; decided_at: string | null; submit_note: string | null;
  submitted_by_name: string | null; doc_date: string | null; partner_name: string | null; description: string | null;
  voucher_status: string | null; request_status: string | null; step_name: string; approver: string | null; can_act: boolean; reject_note: string | null;
  acting_for: string | null; auto_post: boolean; waiting_hours: number | null; overdue: boolean;
};
/** Số giờ cấp hiện tại đã chờ: "5 giờ", "2 ngày 3 giờ"; ô vàng = quá hạn theo cấu hình Nhắc duyệt quá hạn. */
const waitLabel = (hours: number) => {
  const h = Math.floor(Math.max(0, hours));
  return h < 24 ? `${h} giờ` : h % 24 === 0 ? `${h / 24} ngày` : `${Math.floor(h / 24)} ngày ${h % 24} giờ`;
};
type DecideResult = { final: boolean; posted: boolean; post_error: string | null };
type BatchResult = DecideResult & { id: number; ok: boolean; error: string | null };
const STATUS: Record<Row['status'], string> = { pending: 'Chờ duyệt', approved: 'Đã duyệt', rejected: 'Từ chối', recalled: 'Đã thu hồi' };

/** Tên loại chứng từ / đề nghị. */
export function docTypeTitle(kind: string, type: string) {
  if (kind === 'cash_request') return type === 'payment' ? 'Đề nghị chi' : 'Đề nghị thu';
  if (kind === 'order') return ORDER_TYPES.find((t) => t.code === type)?.title ?? type;
  return (TRADE_TYPES as Record<string, { title: string }>)[type]?.title ?? voucherDef(type).title;
}

/** Mở chứng từ / đề nghị ở đúng màn. */
export function openApprovalDoc(r: { doc_kind: string; doc_type: string; voucher_id: number | null; order_id?: number | null }) {
  if (r.doc_kind === 'cash_request') return void (window.location.hash = '#/cash/requests');
  if (r.doc_kind === 'order') {
    const screen = ORDER_TYPES.find((t) => t.code === r.doc_type)?.screen;
    if (screen && r.order_id) drillTo(screen, { open: r.order_id });
    return;
  }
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
  const [pick, setPick] = useState<Set<number>>(new Set());
  const [busy, setBusy] = useState(false);
  const me = getSession()?.user;
  const load = async () => {
    setLoading(true);
    try {
      const r = await get<Row[]>('/approvals', { scope });
      setRows(r);
      setPick(new Set());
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
      const res = await post<DecideResult>(`/approvals/${r.id}/${approve ? 'approve' : 'reject'}`, { note: note || null });
      if (res.post_error) toast(res.post_error, 'error');
      else toast(approve ? (r.current_level < r.levels ? `Đã duyệt cấp ${r.current_level} — chuyển cấp ${r.current_level + 1}.` : res.posted ? 'Đã duyệt xong và ghi sổ chứng từ.' : 'Đã duyệt xong.') : 'Đã từ chối.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function decideMany(approve: boolean) {
    const ids = rows.filter((r) => pick.has(r.id) && r.can_act).map((r) => r.id);
    if (ids.length === 0) return;
    const note = askNote(!approve);
    if (note === null) return;
    if (!(await confirmDialog(<>{approve ? 'Duyệt' : 'Từ chối'} <b>{ids.length}</b> lần gửi duyệt đã chọn?</>, { okText: approve ? 'Duyệt' : 'Từ chối', danger: !approve }))) return;
    setBusy(true);
    try {
      const res = await post<BatchResult[]>('/approvals/batch', { ids, approve, note: note || null });
      const ok = res.filter((x) => x.ok).length;
      const bad = res.filter((x) => !x.ok || x.post_error);
      toast(`${approve ? 'Đã duyệt' : 'Đã từ chối'} ${ok} / ${res.length}.` + (bad.length ? ' ' + bad.map((x) => x.error ?? x.post_error).join(' · ') : ''), bad.length ? 'error' : 'ok');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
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
    ...(scope === 'mine' ? [{
      key: 'pick', title: '', width: 36, align: 'center' as const, render: (r: Row) => (
        <input type="checkbox" checked={pick.has(r.id)} disabled={!r.can_act || busy} onClick={(e) => e.stopPropagation()}
          onChange={(e) => { const x = new Set(pick); if (e.target.checked) x.add(r.id); else x.delete(r.id); setPick(x); }} />
      ),
    }] : []),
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
      value: (r) => (r.status === 'pending' ? `${r.current_level}/${r.levels} · ${r.step_name} (${r.approver})${r.acting_for ? ` — bạn duyệt thay ${r.acting_for}` : ''}` : ''),
    },
    {
      key: 'waiting_hours', title: 'Đã chờ', width: 95,
      value: (r) => (r.waiting_hours === null ? '' : waitLabel(Number(r.waiting_hours))),
      cellClass: (r) => (r.overdue ? 'cell-warn' : undefined),
    },
    { key: 'rule_name', title: 'Quy trình', width: 170 },
    { key: 'submitted_by_name', title: 'Người gửi', width: 140 },
    { key: 'submitted_at', title: 'Gửi lúc', type: 'date', width: 95 },
    { key: 'reject_note', title: 'Lý do từ chối', width: 180 },
    { key: 'auto_post', title: 'Tự ghi sổ', width: 80, align: 'center', value: (r) => (r.auto_post ? '✓' : '') },
  ], [scope, pick, busy]);
  const pickable = rows.filter((r) => r.can_act);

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
        {scope === 'mine' && (
          <>
            <label className="fld-check" title="Chọn / bỏ chọn tất cả"><input type="checkbox" checked={pickable.length > 0 && pickable.every((r) => pick.has(r.id))}
              onChange={(e) => setPick(e.target.checked ? new Set(pickable.map((r) => r.id)) : new Set())} /> Tất cả</label>
            <button className="btn" disabled={busy || pick.size === 0} onClick={() => decideMany(true)}><CheckCheck size={14} /> Duyệt {pick.size} mục</button>
            <button className="btn" disabled={busy || pick.size === 0} onClick={() => decideMany(false)}><X size={14} /> Từ chối {pick.size} mục</button>
          </>
        )}
        <button className="btn" disabled={!canRecall} onClick={() => sel && recall(sel)}><Undo2 size={14} /> Thu hồi</button>
        <button className="btn" disabled={!sel} onClick={() => sel && openApprovalDoc(sel)}><ExternalLink size={14} /> Mở chứng từ</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={load}><RefreshCw size={14} /></button>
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

/** Một cấp duyệt: các người dùng (một người duyệt là xong cấp) và / hoặc một vai trò. */
type Step = { name: string; user_ids: number[]; role_id: number | null; max_amount: number | null; approver?: string | null };
type Rule = {
  id: number; name: string; doc_kind: 'voucher' | 'cash_request' | 'order'; doc_types: string[]; min_amount: number; is_active: boolean; note: string | null;
  auto_post: boolean; auto_submit: boolean; skip_submitter: boolean; auto_recurring: boolean; pending: number; steps: (Step & { level: number })[];
};
type Pick = { id: number; name: string };

/** Loại chứng từ chọn được cho quy trình (chứng từ tiền / phiếu kế toán + chứng từ mua bán, kho). */
const DOC_TYPES: { code: string; title: string }[] = [
  ...Object.values(VOUCHER_TYPES).map((t) => ({ code: t.code as string, title: t.title })),
  ...Object.entries(TRADE_TYPES).map(([code, t]) => ({ code, title: (t as { title: string }).title })),
];
const REQ_TYPES = [{ code: 'payment', title: 'Đề nghị chi' }, { code: 'receipt', title: 'Đề nghị thu' }];
/** Đơn hàng duyệt được (106) + màn mở đơn. */
const ORDER_TYPES = [
  { code: 'SO', title: 'Đơn đặt hàng', screen: 'sales/orders' }, { code: 'QT', title: 'Báo giá', screen: 'sales/quotes' },
  { code: 'PO', title: 'Đơn mua hàng', screen: 'purchase/orders' }, { code: 'PR', title: 'Đề nghị mua hàng', screen: 'purchase/requests' },
];
const KIND_TITLE: Record<Rule['doc_kind'], string> = { voucher: 'Chứng từ', cash_request: 'Đề nghị thu, chi', order: 'Đơn hàng, báo giá' };

export function ApprovalRuleScreen() {
  const [rows, setRows] = useState<Rule[]>([]);
  const [sel, setSel] = useState<Rule | null>(null);
  const [edit, setEdit] = useState<Rule | 'new' | null>(null);
  const [samples, setSamples] = useState(false);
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
    { key: 'doc_kind', title: 'Áp dụng cho', width: 120, value: (r) => KIND_TITLE[r.doc_kind] ?? r.doc_kind },
    {
      key: 'doc_types', title: 'Loại', width: 230,
      value: (r) => r.doc_types.map((t) => (r.doc_kind === 'voucher' ? t : [...REQ_TYPES, ...ORDER_TYPES].find((x) => x.code === t)?.title ?? t)).join(', '),
    },
    { key: 'min_amount', title: 'Số tiền từ', type: 'money', width: 120 },
    {
      key: 'steps', title: 'Các cấp duyệt', width: 380,
      value: (r) => r.steps.map((s) => `${s.level}. ${s.name} (${s.approver ?? ''})${s.max_amount != null ? ` ≤ ${fmtMoney(s.max_amount)}` : ''}`).join(' → '),
    },
    { key: 'auto_post', title: 'Tự ghi sổ', width: 80, align: 'center', value: (r) => (r.auto_post ? '✓' : '') },
    {
      key: 'auto', title: 'Tự động', width: 160,
      value: (r) => [r.auto_submit && 'gửi duyệt khi lưu', r.skip_submitter && 'qua cấp người lập', r.auto_recurring && 'duyệt định kỳ'].filter(Boolean).join(', '),
    },
    { key: 'is_active', title: 'Đang dùng', width: 85, align: 'center', value: (r) => (r.is_active ? '✓' : '') },
    { key: 'pending', title: 'Đang chờ', width: 80, type: 'number', decimals: 0 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!admin} onClick={() => setEdit('new')}><Plus size={14} /> Thêm quy trình</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => sel && setEdit(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Xoá</button>
        <button className="btn" disabled={!admin} onClick={() => setSamples(true)}><Wand2 size={14} /> Tạo quy trình mẫu</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={load}><RefreshCw size={14} /></button>
        <span className="muted small">Chứng từ khớp quy trình (loại + số tiền từ ngưỡng) phải duyệt đủ các cấp mới ghi sổ được; nhiều quy trình cùng khớp → lấy quy trình có ngưỡng cao nhất.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={setSel}
          onOpen={(r) => admin && setEdit(r)} storageKey="approval-rules" exportName="Quy trinh phe duyet" emptyText="Chưa khai quy trình phê duyệt — chứng từ ghi sổ không cần duyệt" />
      </div>
      {edit && <RuleForm init={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
      {samples && <SampleRulesDialog existing={rows.map((r) => r.name)} onClose={() => setSamples(false)} onDone={() => { setSamples(false); load(); }} />}
    </div>
  );
}

// ---------------------------------------------------------------- Quy trình mẫu

/** Chức danh duyệt dùng trong mẫu. */
type Who = 'ktt' | 'gd';
type SampleStep = { who: Who; max?: number };
type Sample = {
  key: string; name: string; doc_kind: Rule['doc_kind']; doc_types: string[]; min_amount: number; steps: SampleStep[]; why: string;
  auto_post?: boolean; auto_submit?: boolean; skip_submitter?: boolean; auto_recurring?: boolean;
};
const WHO_TITLE: Record<Who, string> = { ktt: 'Kế toán trưởng', gd: 'Giám đốc' };

/** Bộ quy trình mẫu theo thông lệ doanh nghiệp vừa và nhỏ: kế toán trưởng duyệt khoản nhỏ, giám đốc duyệt khoản lớn. Sửa ngưỡng / hạn mức sau khi tạo. */
const SAMPLES: Sample[] = [
  {
    key: 'pay', name: 'Chi tiền (phiếu chi, giấy báo nợ)', doc_kind: 'voucher', doc_types: ['PC', 'BN'], min_amount: 0,
    steps: [{ who: 'ktt', max: 20_000_000 }, { who: 'gd' }], auto_post: true, auto_submit: true, skip_submitter: true, auto_recurring: true,
    why: 'Mọi khoản chi tiền: kế toán trưởng duyệt đến 20 triệu, trên 20 triệu thêm giám đốc. Lưu là gửi duyệt, duyệt xong tự ghi sổ; chi định kỳ theo mẫu tự duyệt.',
  },
  {
    key: 'req', name: 'Đề nghị chi, tạm ứng', doc_kind: 'cash_request', doc_types: ['payment'], min_amount: 0,
    steps: [{ who: 'ktt', max: 10_000_000 }, { who: 'gd' }], auto_submit: true, skip_submitter: true,
    why: 'Đề nghị chi / tạm ứng của các bộ phận: kế toán trưởng duyệt đến 10 triệu, trên 10 triệu thêm giám đốc. Lưu đề nghị là gửi duyệt.',
  },
  {
    key: 'po', name: 'Đơn mua hàng', doc_kind: 'order', doc_types: ['PO'], min_amount: 0,
    steps: [{ who: 'ktt', max: 50_000_000 }, { who: 'gd' }], skip_submitter: true,
    why: 'Đơn mua hàng phải duyệt trước khi nhận hoá đơn: kế toán trưởng duyệt đến 50 triệu, trên 50 triệu thêm giám đốc.',
  },
  {
    key: 'so', name: 'Báo giá, đơn bán giá trị lớn', doc_kind: 'order', doc_types: ['QT', 'SO'], min_amount: 100_000_000,
    steps: [{ who: 'gd' }], skip_submitter: true,
    why: 'Báo giá / đơn đặt hàng từ 100 triệu: giám đốc duyệt trước khi lập đơn, xuất hoá đơn (kiểm giá, chiết khấu, điều khoản).',
  },
  {
    key: 'pk', name: 'Phiếu kế toán (bút toán điều chỉnh)', doc_kind: 'voucher', doc_types: ['PK'], min_amount: 0,
    steps: [{ who: 'ktt' }], auto_post: true, auto_submit: true, skip_submitter: true, auto_recurring: true,
    why: 'Bút toán điều chỉnh, kết chuyển tay do kế toán viên lập: kế toán trưởng duyệt rồi tự ghi sổ. Kế toán trưởng tự lập thì tự qua.',
  },
];

/** Tạo nhanh bộ quy trình mẫu: chọn người / vai trò cho từng chức danh, chọn mẫu; tạo ở trạng thái chưa dùng (mặc định) để xem lại rồi bật. */
function SampleRulesDialog({ existing, onClose, onDone }: { existing: string[]; onClose: () => void; onDone: () => void }) {
  type RoleRow = { id: number; code: string; name: string; user_count: number };
  const [roles, setRoles] = useState<RoleRow[] | null>(null);
  const [users, setUsers] = useState<Pick[]>([]);
  const [who, setWho] = useState<Record<Who, string | null>>({ ktt: null, gd: null });
  const [picked, setPicked] = useState<string[]>(SAMPLES.filter((x) => !existing.includes(x.name)).map((x) => x.key));
  const [active, setActive] = useState(false);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<RoleRow[]>('/roles').then((r) => {
      setRoles(r);
      const find = (code: string, name: string) => r.find((x) => x.code === code || x.name.toLowerCase().includes(name));
      setWho({ ktt: find('KTT', 'kế toán trưởng') ? `r:${find('KTT', 'kế toán trưởng')!.id}` : null, gd: find('GIAMDOC', 'giám đốc') ? `r:${find('GIAMDOC', 'giám đốc')!.id}` : 'new' });
    }, (e) => setErr(errorText(e)));
    get<{ id: number; full_name: string; username: string; is_active: boolean }[]>('/users')
      .then((u) => setUsers(u.filter((x) => x.is_active).map((x) => ({ id: x.id, name: `${x.full_name} (${x.username})` }))), () => {});
  }, []);
  const opts = useMemo(() => [
    ...(roles ?? []).map((r) => ({ value: `r:${r.id}`, label: `Vai trò: ${r.name} (${r.user_count} người)` })),
    ...users.map((u) => ({ value: `u:${u.id}`, label: `Người: ${u.name}` })),
  ], [roles, users]);
  const gdOpts = useMemo(() => [{ value: 'new', label: '+ Tạo vai trò "Giám đốc" (chỉ xem, duyệt)' }, ...opts], [opts]);
  const needed = new Set(SAMPLES.filter((x) => picked.includes(x.key)).flatMap((x) => x.steps.map((st) => st.who)));
  /** Vai trò được chọn mà chưa có người → quy trình đang dùng sẽ không ai duyệt được. */
  const empty = (w: Who) => {
    const v = who[w];
    if (v === 'new') return true;
    return v?.startsWith('r:') ? (roles ?? []).find((r) => `r:${r.id}` === v)?.user_count === 0 : false;
  };
  const warn = [...needed].filter(empty).map((w) => WHO_TITLE[w]);
  const label = (w: Who) => (who[w] === 'new' ? 'Vai trò Giám đốc (sẽ tạo)' : opts.find((o) => o.value === who[w])?.label.replace(/^(Vai trò|Người): /, '') ?? '?');

  async function create() {
    setErr('');
    const missing = [...needed].filter((w) => !who[w]);
    if (missing.length) return setErr(`Chọn người hoặc vai trò cho: ${missing.map((w) => WHO_TITLE[w]).join(', ')}.`);
    if (!picked.length) return setErr('Chọn ít nhất một quy trình mẫu.');
    setBusy(true);
    try {
      const ref: Record<Who, string | null> = { ...who };
      if (needed.has('gd') && ref.gd === 'new') {
        const r = (roles ?? []).find((x) => x.code === 'GIAMDOC');
        ref.gd = r ? `r:${r.id}` : `r:${(await post<{ id: number }>('/roles', { code: 'GIAMDOC', name: 'Giám đốc', permissions: ['voucher.view', 'cat.view', 'report.view'] })).id}`;
      }
      const step = (st: SampleStep, last: boolean) => {
        const v = ref[st.who]!;
        const id = Number(v.slice(2));
        return { name: WHO_TITLE[st.who], user_ids: v.startsWith('u:') ? [id] : [], role_id: v.startsWith('r:') ? id : null, max_amount: last ? null : st.max ?? null };
      };
      let n = 0;
      for (const x of SAMPLES.filter((y) => picked.includes(y.key))) {
        await post('/approval-rules', {
          id: null, name: x.name, doc_kind: x.doc_kind, doc_types: x.doc_types, min_amount: x.min_amount, is_active: active, note: x.why,
          auto_post: !!x.auto_post, auto_submit: !!x.auto_submit, skip_submitter: !!x.skip_submitter, auto_recurring: !!x.auto_recurring,
          steps: x.steps.map((st, i) => step(st, i === x.steps.length - 1)),
        });
        n++;
      }
      toast(`Đã tạo ${n} quy trình mẫu${active ? '' : ' (chưa dùng — xem lại rồi tích "Đang dùng")'}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title="Tạo quy trình phê duyệt mẫu" onClose={onClose} width="min(860px, calc(96vw / var(--z, 1)))"
      footer={<>{err && <div className="form-error grow">{err}</div>}<button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !roles} onClick={create}><Wand2 size={14} /> Tạo {picked.length} quy trình</button></>}>
      <div className="form-grid">
        {(['ktt', 'gd'] as Who[]).map((w) => (
          <label key={w} className="fld span2"><span>{WHO_TITLE[w]} là</span>
            <Combo value={who[w]} options={w === 'gd' ? gdOpts : opts} placeholder="Chọn vai trò hoặc người" dropdownWidth={380} onChange={(v) => setWho({ ...who, [w]: v })} />
          </label>
        ))}
      </div>
      <table className="plain-table" style={{ marginTop: 10 }}>
        <thead><tr><th style={{ width: 30 }} /><th style={{ width: 210 }}>Quy trình</th><th>Các cấp duyệt</th><th style={{ width: 300 }}>Nội dung</th></tr></thead>
        <tbody>
          {SAMPLES.map((x) => {
            const has = existing.includes(x.name);
            return (
              <tr key={x.key} className={has ? 'muted' : undefined}>
                <td className="center">
                  <input type="checkbox" disabled={has} checked={picked.includes(x.key)}
                    onChange={() => setPicked(picked.includes(x.key) ? picked.filter((k) => k !== x.key) : [...picked, x.key])} />
                </td>
                <td><b>{x.name}</b>{has && <div className="small">đã có quy trình cùng tên</div>}
                  {x.min_amount > 0 && <div className="small muted">từ {fmtMoney(x.min_amount)}</div>}</td>
                <td className="small">{x.steps.map((st, i) => `${i + 1}. ${label(st.who)}${st.max && i < x.steps.length - 1 ? ` ≤ ${fmtMoney(st.max)}` : ''}`).join(' → ')}</td>
                <td className="small">{x.why}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <label className="fld-check" style={{ marginTop: 10 }}>
        <input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} /> Dùng ngay (bỏ tích: tạo ở trạng thái chưa dùng để xem lại, sửa ngưỡng rồi bật)
      </label>
      {warn.length > 0 && (
        <div className="form-error" style={{ marginTop: 8 }}>
          {warn.join(', ')}: vai trò chưa có người dùng nào — gán người vào vai trò (Hệ thống › Người dùng) trước khi bật quy trình, nếu không chứng từ không ai duyệt được.
        </div>
      )}
    </Dialog>
  );
}

function RuleForm({ init, onClose, onSaved }: { init: Rule | null; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({
    name: init?.name ?? '', doc_kind: init?.doc_kind ?? 'voucher' as Rule['doc_kind'], doc_types: init?.doc_types ?? ['PC', 'BN'],
    min_amount: init ? Number(init.min_amount) : 0 as number | null, is_active: init?.is_active ?? true, note: init?.note ?? '',
    auto_post: init?.auto_post ?? false, auto_submit: init?.auto_submit ?? false, skip_submitter: init?.skip_submitter ?? false,
    auto_recurring: init?.auto_recurring ?? false,
  });
  const [steps, setSteps] = useState<Step[]>(init?.steps.map((s) => ({ name: s.name, user_ids: s.user_ids ?? [], role_id: s.role_id, max_amount: s.max_amount == null ? null : Number(s.max_amount) }))
    ?? [{ name: 'Kế toán trưởng', user_ids: [], role_id: null, max_amount: null }]);
  const setStep = (i: number, patch: Partial<Step>) => setSteps(steps.map((x, k) => (k === i ? { ...x, ...patch } : x)));
  const [users, setUsers] = useState<Pick[]>([]);
  const [roles, setRoles] = useState<Pick[]>([]);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<{ id: number; full_name: string; username: string; is_active: boolean }[]>('/users').then((u) => setUsers(u.filter((x) => x.is_active).map((x) => ({ id: x.id, name: `${x.full_name} (${x.username})` }))), () => {});
    get<{ id: number; name: string }[]>('/roles').then((r) => setRoles(r.map((x) => ({ id: x.id, name: x.name }))), () => {});
  }, []);
  const types = f.doc_kind === 'voucher' ? DOC_TYPES : f.doc_kind === 'order' ? ORDER_TYPES : REQ_TYPES;
  const userOpts = useMemo(() => users.map((u) => ({ value: String(u.id), label: u.name })), [users]);
  const roleOpts = useMemo(() => roles.map((r) => ({ value: String(r.id), label: r.name })), [roles]);
  const userName = (id: number) => users.find((u) => u.id === id)?.name ?? `#${id}`;

  function setKind(k: Rule['doc_kind']) {
    setF({ ...f, doc_kind: k, doc_types: k === 'voucher' ? ['PC', 'BN'] : k === 'order' ? ['SO'] : ['payment'] });
  }
  function toggle(code: string) {
    setF({ ...f, doc_types: f.doc_types.includes(code) ? f.doc_types.filter((x) => x !== code) : [...f.doc_types, code] });
  }
  async function save() {
    setErr('');
    try {
      await post('/approval-rules', { id: init?.id ?? null, ...f, min_amount: f.min_amount ?? 0, note: f.note || null,
        steps: steps.map((s, i) => ({ name: s.name, user_ids: s.user_ids, role_id: s.role_id, max_amount: i < steps.length - 1 ? s.max_amount : null })) });
      toast('Đã lưu quy trình.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }

  return (
    <Dialog title={init ? 'Sửa quy trình phê duyệt' : 'Thêm quy trình phê duyệt'} onClose={onClose} width="min(760px, calc(96vw / var(--z, 1)))"
      footer={<>{err && <div className="form-error grow">{err}</div>}<button className="btn" onClick={onClose}>Đóng</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Tên quy trình</span><input className="inp" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} autoFocus /></label>
        <label className="fld"><span>Áp dụng cho</span>
          <select className="inp" value={f.doc_kind} onChange={(e) => setKind(e.target.value as Rule['doc_kind'])}>
            <option value="voucher">Chứng từ</option><option value="cash_request">Đề nghị thu, chi</option><option value="order">Đơn hàng, báo giá</option>
          </select>
        </label>
        <label className="fld"><span>Số tiền từ (VND)</span><MoneyInput value={f.min_amount} onChange={(v) => setF({ ...f, min_amount: v })} /></label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
        {f.doc_kind === 'voucher' && (
          <label className="fld-check span2" title="Duyệt xong cấp cuối thì chứng từ (đang nháp) ghi sổ luôn — không phải mở lại chứng từ để ghi sổ">
            <input type="checkbox" checked={f.auto_post} onChange={(e) => setF({ ...f, auto_post: e.target.checked })} /> Tự ghi sổ khi duyệt xong
          </label>
        )}
        {f.doc_kind !== 'order' && (
          <label className="fld-check span2" title="Bấm Lưu / Ghi sổ chứng từ (hoặc lưu đề nghị) thuộc quy trình → tự lưu nháp và gửi duyệt, không phải bấm Gửi duyệt">
            <input type="checkbox" checked={f.auto_submit} onChange={(e) => setF({ ...f, auto_submit: e.target.checked })} /> Tự gửi duyệt khi lưu
          </label>
        )}
        <label className="fld-check span2" title="Người lập (gửi duyệt) có tên ở cấp nào thì cấp đó tự qua — ví dụ kế toán trưởng tự lập phiếu chi không phải tự bấm duyệt cấp của mình">
          <input type="checkbox" checked={f.skip_submitter} onChange={(e) => setF({ ...f, skip_submitter: e.target.checked })} /> Cấp mà người lập là người duyệt thì tự qua
        </label>
        {f.doc_kind === 'voucher' && (
          <label className="fld-check span2" title="Chứng từ lập từ chứng từ định kỳ (thuê nhà, điện nước…) — số tiền đúng như mẫu đã khai — được duyệt tự động">
            <input type="checkbox" checked={f.auto_recurring} onChange={(e) => setF({ ...f, auto_recurring: e.target.checked })} /> Tự duyệt chứng từ định kỳ (lập từ mẫu)
          </label>
        )}
      </div>
      <div className="fld" style={{ marginTop: 8 }}>
        <span>Loại {f.doc_kind === 'voucher' ? 'chứng từ' : f.doc_kind === 'order' ? 'đơn' : 'đề nghị'} cần duyệt</span>
        <div className="apv-types">
          {types.map((t) => (
            <label key={t.code}><input type="checkbox" checked={f.doc_types.includes(t.code)} onChange={() => toggle(t.code)} /> {t.title}</label>
          ))}
        </div>
      </div>
      <div className="fld" style={{ marginTop: 8 }}>
        <span>Các cấp duyệt (duyệt lần lượt từ cấp 1; một cấp có nhiều người / vai trò thì một người duyệt là xong cấp; hạn mức: khoản không quá hạn mức của cấp thì duyệt xong ở cấp đó)</span>
        <table className="plain-table">
          <thead><tr><th style={{ width: 40 }}>Cấp</th><th style={{ width: 150 }}>Tên cấp</th><th>Người duyệt</th><th style={{ width: 170 }}>hoặc vai trò</th><th style={{ width: 130 }} title="Khoản không quá hạn mức → duyệt xong ở cấp này, không qua các cấp sau. Để trống = không hạn mức">Hạn mức (≤)</th><th style={{ width: 36 }} /></tr></thead>
          <tbody>
            {steps.map((s, i) => (
              <tr key={i}>
                <td className="center">{i + 1}</td>
                <td><input className="inp" value={s.name} onChange={(e) => setStep(i, { name: e.target.value })} /></td>
                <td>
                  <div className="apv-users">
                    {s.user_ids.map((u) => (
                      <span key={u} className="apv-chip">{userName(u)}
                        <button className="icon-btn" title="Bỏ người này" onClick={() => setStep(i, { user_ids: s.user_ids.filter((x) => x !== u) })}><X size={12} /></button>
                      </span>
                    ))}
                    <Combo value={null} placeholder={s.user_ids.length ? '+ thêm người' : 'Chọn người duyệt'} dropdownWidth={340}
                      options={userOpts.filter((o) => !s.user_ids.includes(Number(o.value)))}
                      onChange={(v) => v && setStep(i, { user_ids: [...s.user_ids, Number(v)] })} />
                  </div>
                </td>
                <td>
                  <Combo value={s.role_id ? String(s.role_id) : null} options={roleOpts} allowClear placeholder="(không)" dropdownWidth={260}
                    onChange={(v) => setStep(i, { role_id: v ? Number(v) : null })} />
                </td>
                <td>
                  {i < steps.length - 1
                    ? <MoneyInput value={s.max_amount} onChange={(v) => setStep(i, { max_amount: v })} />
                    : <span className="muted small">cấp cuối</span>}
                </td>
                <td><button className="icon-btn" title="Bỏ cấp này" disabled={steps.length === 1} onClick={() => setSteps(steps.filter((_, k) => k !== i))}><Trash2 size={14} /></button></td>
              </tr>
            ))}
          </tbody>
        </table>
        <button className="btn btn-sm" style={{ marginTop: 6 }} disabled={steps.length >= 9} onClick={() => setSteps([...steps, { name: `Cấp ${steps.length + 1}`, user_ids: [], role_id: null, max_amount: null }])}>
          <Plus size={14} /> Thêm cấp
        </button>
      </div>
      <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú</span><input className="inp" value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      <p className="muted small">Ví dụ: chi tiền từ 10 triệu: Trưởng phòng → Kế toán trưởng; từ 100 triệu thêm quy trình riêng có cấp Giám đốc.</p>
    </Dialog>
  );
}

// ================================================================ Uỷ quyền phê duyệt (khi vắng)

type Delegation = {
  id: number; user_id: number; user_name: string; delegate_id: number; delegate_name: string; from_date: string; to_date: string;
  note: string | null; created_by_name: string | null; active: boolean; expired: boolean;
};

export function ApprovalDelegationScreen() {
  const [rows, setRows] = useState<Delegation[]>([]);
  const [sel, setSel] = useState<Delegation | null>(null);
  const [open, setOpen] = useState(false);
  const me = getSession()?.user;
  const admin = can('sys.admin');
  const load = () => get<Delegation[]>('/approval-delegations').then((r) => {
    setRows(r);
    setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
  }, (e) => toast(errorText(e), 'error'));
  useEffect(() => { load(); }, []);
  async function remove(d: Delegation) {
    if (!(await confirmDialog(<>Huỷ uỷ quyền của <b>{d.user_name}</b> cho <b>{d.delegate_name}</b>?</>, { danger: true, okText: 'Huỷ uỷ quyền' }))) return;
    try {
      await del(`/approval-delegations/${d.id}`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const columns = useMemo<Column<Delegation>[]>(() => [
    { key: 'user_name', title: 'Người uỷ quyền (vắng)', width: 200 },
    { key: 'delegate_name', title: 'Người duyệt thay', width: 200 },
    { key: 'from_date', title: 'Từ ngày', type: 'date', width: 100 },
    { key: 'to_date', title: 'Đến ngày', type: 'date', width: 100 },
    { key: 'state', title: 'Trạng thái', width: 110, value: (r) => (r.active ? 'Đang hiệu lực' : r.expired ? 'Đã hết hạn' : 'Sắp tới') },
    { key: 'note', title: 'Ghi chú', width: 260 },
    { key: 'created_by_name', title: 'Người lập', width: 140 },
  ], []);
  const canRemove = !!sel && (sel.user_id === me?.id || admin);
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" onClick={() => setOpen(true)}><UserCheck size={14} /> Uỷ quyền duyệt</button>
        <button className="btn" disabled={!canRemove} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Huỷ uỷ quyền</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={load}><RefreshCw size={14} /></button>
        <span className="muted small">Trong khoảng ngày uỷ quyền, người duyệt thay duyệt / từ chối được các cấp mà người uỷ quyền được duyệt (kể cả qua vai trò); nhật ký ghi "thay cho".</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={setSel}
          rowClass={(r) => (r.expired ? 'row-inactive' : undefined)} storageKey="approval-delegations" exportName="Uy quyen phe duyet"
          emptyText="Chưa có uỷ quyền nào" />
      </div>
      {open && <DelegationForm admin={admin} meId={me?.id ?? 0} onClose={() => setOpen(false)} onSaved={() => { setOpen(false); load(); }} />}
    </div>
  );
}

function DelegationForm({ admin, meId, onClose, onSaved }: { admin: boolean; meId: number; onClose: () => void; onSaved: () => void }) {
  const today = new Date().toISOString().slice(0, 10);
  const [f, setF] = useState({ user_id: meId, delegate_id: null as number | null, from_date: today as string | null, to_date: today as string | null, note: '' });
  const [users, setUsers] = useState<{ id: number; full_name: string; username: string }[]>([]);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<typeof users>('/approval-delegations/users').then(setUsers, (e) => setErr(errorText(e)));
  }, []);
  const opts = useMemo(() => users.map((u) => ({ value: String(u.id), label: `${u.full_name} (${u.username})` })), [users]);
  async function save() {
    setErr('');
    try {
      await post('/approval-delegations', { ...f, note: f.note || null });
      toast('Đã lưu uỷ quyền.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title="Uỷ quyền phê duyệt" onClose={onClose} width="min(560px, calc(96vw / var(--z, 1)))"
      footer={<>{err && <div className="form-error grow">{err}</div>}<button className="btn" onClick={onClose}>Đóng</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Người uỷ quyền (vắng)</span>
          <Combo value={String(f.user_id)} options={opts} disabled={!admin} onChange={(v) => v && setF({ ...f, user_id: Number(v) })} dropdownWidth={360} />
        </label>
        <label className="fld span2"><span>Người duyệt thay</span>
          <Combo value={f.delegate_id ? String(f.delegate_id) : null} options={opts.filter((o) => Number(o.value) !== f.user_id)}
            onChange={(v) => setF({ ...f, delegate_id: v ? Number(v) : null })} dropdownWidth={360} autoFocus />
        </label>
        <label className="fld"><span>Từ ngày</span><DateInput value={f.from_date} onChange={(v) => setF({ ...f, from_date: v })} /></label>
        <label className="fld"><span>Đến ngày</span><DateInput value={f.to_date} onChange={(v) => setF({ ...f, to_date: v })} /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} placeholder="Ví dụ: nghỉ phép, đi công tác" /></label>
      </div>
    </Dialog>
  );
}
