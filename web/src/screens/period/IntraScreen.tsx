import { useCallback, useEffect, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, FileText, Link2, Pencil, Plus, RefreshCw, RotateCcw, Save, Scale, Trash2, Undo2 } from 'lucide-react';
import { DataGrid, type Column, type MenuItem } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, promptText, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { can, currentCompany } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';

// ================================================================ Giao dịch nội bộ giữa các đơn vị (167)
// Chứng từ nội bộ ↔ phiếu đối ứng tự lập (nháp) ở đơn vị bên kia, xử lý (lập lại, bỏ qua, ghép tay, xác nhận đã xử lý); biên bản đối chiếu hai bên xác nhận,
// phiếu bù trừ 136 / 336; quan hệ từng cặp đơn vị + bảng ánh xạ TK (quản trị hệ thống).

type Opt = { code: string; name: string };
type Meta = { kinds: Opt[]; states: Opt[] };
type Relation = {
  id: number; kind: 'branch' | 'group'; kind_name: string; company_a_id: number; company_a_code: string; company_a_name: string; company_b_id: number;
  company_b_code: string; company_b_name: string; partner_a_id: number; partner_a_code: string; partner_b_id: number; partner_b_code: string;
  capital_account: string | null; from_date: string; auto_draft: boolean; is_active: boolean; note: string | null; my_side: 'a' | 'b' | null;
  other_code: string | null; other_name: string | null;
};
type Link = {
  id: number; relation_id: number; kind: string; mode: 'auto' | 'manual'; source_company_id: number; source_company_code: string; source_voucher_id: number;
  source_type: string; source_no: string; source_date: string; target_company_id: number; target_company_code: string; target_voucher_id: number | null;
  target_no: string | null; target_status: string | null; target_date: string | null; amount: number; state: string; state_name: string; message: string | null;
  reason: string | null; direction: 'out' | 'in'; updated_at: string; updated_by_name: string | null;
};
type Bal = { account: string; name: string | null; opening: number; debit: number; credit: number; balance: number };
type Item = {
  link_id: number | null; kind: string; company_id: number; company_code: string; voucher_id: number; voucher_type: string; voucher_no: string; date: string;
  amount: number; state: string; state_name: string; message: string | null; target_voucher_id: number | null; target_no: string | null; target_status: string | null;
};
type Recon = { relation: Relation; from: string; as_of: string; a: Bal[]; b: Bal[]; a_balance: number; b_balance: number; diff: number; items: Item[] };
type ReconRow = {
  id: number; relation_id: number; company_a_code: string; company_b_code: string; as_of: string; a_balance: number; b_balance: number; diff: number;
  a_confirmed_at: string | null; a_confirmed_by_name: string | null; a_note: string | null; b_confirmed_at: string | null; b_confirmed_by_name: string | null;
  b_note: string | null; created_at: string; created_by_name: string | null; unresolved: number; offsets: string | null; offset_done: boolean; my_side: 'a' | 'b';
  kind: string;
};
type MapRow = { side: 'a' | 'b'; prefix: string; target: string; dir?: 'd' | 'c' | '*' };

const today = () => new Date().toISOString().slice(0, 10);
const monthEnd = () => { const d = new Date(); return new Date(d.getFullYear(), d.getMonth() + 1, 0, 12).toISOString().slice(0, 10); };
const yearStart = () => `${new Date().getFullYear()}-01-01`;

function useRelations(all = false, version = 0) {
  const [rows, setRows] = useState<Relation[]>([]);
  useEffect(() => { get<Relation[]>('/intra/relations', all ? { all: true } : undefined).then(setRows, (e) => toast(errorText(e), 'error')); }, [all, version]);
  return rows;
}

export function IntraScreen() {
  const admin = can('sys.admin');
  const [tab, setTab] = useState<'links' | 'recon' | 'relations'>('links');
  const [meta, setMeta] = useState<Meta | null>(null);
  useEffect(() => { get<Meta>('/intra/meta').then(setMeta, (e) => toast(errorText(e), 'error')); }, []);
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="intra-tabs">
          <button className={tab === 'links' ? 'on' : ''} onClick={() => setTab('links')}>Chứng từ nội bộ</button>
          <button className={tab === 'recon' ? 'on' : ''} onClick={() => setTab('recon')}>Đối chiếu, bù trừ</button>
          {admin && <button className={tab === 'relations' ? 'on' : ''} onClick={() => setTab('relations')}>Quan hệ, ánh xạ TK</button>}
        </div>
        <span className="grow" />
        <span className="muted small">TK 136 / 336 chỉ dùng giữa cấp trên và đơn vị trực thuộc hạch toán phụ thuộc; công ty mẹ – con dùng 131 / 331, 1388 / 3388.</span>
      </div>
      {meta && (tab === 'links' ? <LinksTab meta={meta} /> : tab === 'recon' ? <ReconTab /> : <RelationsTab meta={meta} />)}
    </div>
  );
}

// ---------------------------------------------------------------- chứng từ nội bộ

function LinksTab({ meta }: { meta: Meta }) {
  const relations = useRelations();
  const me = currentCompany()?.id;
  const [rel, setRel] = useState<string | null>(null);
  const [from, setFrom] = useState<string | null>(yearStart());
  const [to, setTo] = useState<string | null>(today());
  const [state, setState] = useState<string>('open');
  const [rows, setRows] = useState<Link[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Link | null>(null);
  const [matchFor, setMatchFor] = useState<Link | null>(null);
  const editable = can('voucher.edit');

  const load = useCallback(() => {
    setLoading(true);
    get<Link[]>('/intra/links', { relationId: rel ?? undefined, from: from ?? undefined, to: to ?? undefined, state: state || undefined })
      .then(setRows, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [rel, from, to, state]);
  useEffect(() => load(), [load]);

  async function sync() {
    try {
      const r = await post<{ processed: number }>('/intra/sync');
      toast(`Đã xử lý ${r.processed} chứng từ trong hàng đợi.`);
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }

  async function act(l: Link, action: string, body: { reason?: string | null; date?: string | null; voucher_id?: number | null } = {}) {
    try {
      const r = await post<{ state: string; message: string | null; target_no: string | null }>(`/intra/links/${l.id}/${action}`, { reason: null, date: null, voucher_id: null, ...body });
      toast(r.state === 'error' ? (r.message ?? 'Chưa lập được phiếu đối ứng.') : 'Đã xử lý.', r.state === 'error' ? 'error' : 'ok');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function withReason(l: Link, action: string, title: string) {
    const reason = await promptText(title, { label: 'Lý do', minLength: 10 });
    if (reason) await act(l, action, { reason });
  }
  async function retry(l: Link) {
    const d = await promptText(<>Lập lại phiếu đối ứng của {l.source_no}. Kỳ của {l.target_company_code} đã khoá thì nhập ngày trong kỳ còn mở (dd/MM/yyyy), để trống = ngày chứng từ gốc.</>,
      { title: 'Lập lại phiếu đối ứng', label: 'Ngày phiếu đối ứng', minLength: 0 });
    if (d === null) return;
    const m = d.trim().match(/^(\d{1,2})\/(\d{1,2})\/(\d{4})$/);
    if (d.trim() && !m) { toast('Ngày không hợp lệ (dd/MM/yyyy).', 'error'); return; }
    await act(l, 'retry', { date: m ? `${m[3]}-${m[2].padStart(2, '0')}-${m[1].padStart(2, '0')}` : null });
  }

  const menu = (l: Link): MenuItem[] => {
    const atTarget = l.target_company_id === me;
    const items: MenuItem[] = [];
    if (l.source_company_id === me) items.push({ label: `Mở chứng từ gốc ${l.source_no}`, icon: <FileText size={14} />, onClick: () => openVoucher(l.source_type, l.source_voucher_id) });
    if (atTarget && l.target_voucher_id) items.push({ label: `Mở phiếu đối ứng ${l.target_no}`, icon: <FileText size={14} />, onClick: () => openVoucher('PK', l.target_voucher_id) });
    if (!editable) return items;
    items.push('sep');
    items.push({ label: 'Lập lại phiếu đối ứng…', icon: <RotateCcw size={14} />, disabled: !(l.state === 'error' || l.state === 'pending' || l.state === 'target_deleted' || (l.state === 'ok' && !l.target_voucher_id)), onClick: () => void retry(l) });
    items.push({ label: 'Ghép với chứng từ có sẵn…', icon: <Link2 size={14} />, disabled: !atTarget || l.state === 'ignored', onClick: () => setMatchFor(l) });
    items.push({ label: 'Bỏ ghép tay', icon: <Undo2 size={14} />, disabled: !atTarget || l.mode !== 'manual', onClick: () => void act(l, 'unlink') });
    items.push({ label: 'Bỏ qua (không lập đối ứng)…', icon: <Trash2 size={14} />, disabled: !atTarget || l.state === 'ignored' || l.target_status === 'posted', onClick: () => void withReason(l, 'ignore', 'Bỏ qua chứng từ nội bộ') });
    items.push({ label: 'Bỏ đánh dấu bỏ qua', disabled: !atTarget || l.state !== 'ignored', onClick: () => void act(l, 'unignore') });
    items.push({ label: 'Xác nhận đã xử lý…', icon: <CheckCircle2 size={14} />, disabled: !(l.state === 'changed' || l.state === 'source_deleted'), onClick: () => void withReason(l, 'accept', 'Xác nhận đã điều chỉnh bên kia') });
    return items;
  };

  const badge = (l: Link) => {
    const cls = l.state === 'ok' ? (l.target_status === 'posted' ? 'badge-ok' : 'badge-warn') : l.state === 'ignored' ? '' : l.state === 'pending' ? 'badge-warn' : 'badge-err';
    return <span className={'badge ' + cls}>{l.state_name}</span>;
  };
  const cols: Column<Link>[] = [
    { key: 'source_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'direction', title: 'Chiều', width: 70, value: (l) => (l.direction === 'out' ? 'Đi' : 'Đến') },
    { key: 'source_company_code', title: 'Đơn vị lập', width: 90 },
    { key: 'source_no', title: 'Chứng từ gốc', width: 120, render: (l) => <>{l.source_type} {l.source_no}</> },
    { key: 'amount', title: 'Số tiền (VND)', type: 'money', width: 130, total: true },
    { key: 'target_company_code', title: 'Đơn vị nhận', width: 90 },
    { key: 'target_no', title: 'Phiếu đối ứng', width: 120, render: (l) => (l.target_no ? <>{l.target_no}{l.mode === 'manual' && <span className="tag" style={{ marginLeft: 4 }}>ghép tay</span>}</> : '') },
    { key: 'target_date', title: 'Ngày đối ứng', type: 'date', width: 95 },
    { key: 'state_name', title: 'Trạng thái', width: 170, render: badge },
    { key: 'message', title: 'Thông báo / lý do', width: 360, value: (l) => l.message ?? l.reason ?? '' },
    { key: 'updated_by_name', title: 'Người xử lý', width: 130 },
  ];
  const relOpts = relations.map((r) => ({ value: String(r.id), label: `${r.other_code} – ${r.other_name} (${r.kind === 'branch' ? '136/336' : 'tập đoàn'})` }));
  return (
    <>
      <div className="toolbar">
        <Combo value={rel} options={relOpts} onChange={(v) => setRel(v)} placeholder="Mọi đơn vị nội bộ" allowClear dropdownWidth={380} />
        <span className="muted">Từ</span><DateInput value={from} onChange={setFrom} />
        <span className="muted">đến</span><DateInput value={to} onChange={setTo} />
        <select aria-label="Tình trạng đối chiếu" value={state} onChange={(e) => setState(e.target.value)} data-testid="intra-state">
          <option value="open">Cần xử lý</option>
          <option value="">Tất cả</option>
          {meta.states.map((s) => <option key={s.code} value={s.code}>{s.name}</option>)}
        </select>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Nạp</button>
        <span className="grow" />
        <button className="btn" onClick={() => void sync()} data-testid="intra-sync"><RefreshCw size={14} /> Đồng bộ ngay</button>
      </div>
      {relations.length === 0 && <div className="check-strip warn"><AlertTriangle size={14} /> Đơn vị chưa có quan hệ nội bộ — quản trị hệ thống khai ở thẻ Quan hệ, ánh xạ TK.</div>}
      <div className="split-fill">
        <DataGrid rows={rows} columns={cols} rowKey={(l) => l.id} selectedKey={sel?.id ?? null} onSelect={(l) => setSel(l ?? null)} rowMenu={menu} loading={loading}
          onOpen={(l) => (l.target_company_id === me && l.target_voucher_id ? openVoucher('PK', l.target_voucher_id) : l.source_company_id === me ? openVoucher(l.source_type, l.source_voucher_id) : undefined)}
          storageKey="gl/intra/links" exportName="Giao dich noi bo" emptyText="Không có chứng từ nội bộ" />
      </div>
      <p className="muted small">Phiếu đối ứng tự lập ở dạng nháp: kế toán đơn vị nhận kiểm tra TK rồi ghi sổ. Gốc sửa / huỷ khi phiếu còn nháp thì phiếu cập nhật / xoá theo;
        bên kia đã ghi sổ thì báo “Chứng từ gốc đã đổi”. Chuột phải để xử lý.</p>
      {matchFor && <MatchDialog link={matchFor} onClose={() => setMatchFor(null)} onDone={() => { setMatchFor(null); load(); }} />}
    </>
  );
}

function MatchDialog({ link, onClose, onDone }: { link: Link; onClose: () => void; onDone: () => void }) {
  type Cand = { id: number; voucher_type: string; voucher_no: string; posting_date: string; status: string; description: string | null; amount: number };
  const [rows, setRows] = useState<Cand[]>([]);
  const [sel, setSel] = useState<Cand | null>(null);
  const [reason, setReason] = useState('');
  const [err, setErr] = useState('');
  useEffect(() => { get<Cand[]>('/intra/candidates', { linkId: link.id }).then(setRows, (e) => setErr(errorText(e))); }, [link.id]);
  async function ok() {
    if (!sel) { setErr('Chọn chứng từ để ghép.'); return; }
    try {
      await post(`/intra/links/${link.id}/match`, { reason, date: null, voucher_id: sel.id });
      toast(`Đã ghép ${link.source_no} với ${sel.voucher_no}.`);
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  const cols: Column<Cand>[] = [
    { key: 'posting_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số', width: 120, render: (c) => <>{c.voucher_type} {c.voucher_no}</> },
    { key: 'amount', title: 'Số tiền TK nội bộ', type: 'money', width: 140 },
    { key: 'status', title: 'Trạng thái', width: 90, value: (c) => (c.status === 'posted' ? 'Đã ghi sổ' : 'Nháp') },
    { key: 'description', title: 'Diễn giải', width: 320 },
  ];
  return (
    <Dialog title={`Ghép ${link.source_company_code} ${link.source_no} (${fmtMoney(link.amount)}) với chứng từ có sẵn`} onClose={onClose} width={880}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void ok()} data-testid="intra-match-ok">Ghép</button></>}>
      <div style={{ height: 300 }}>
        <DataGrid rows={rows} columns={cols} rowKey={(c) => c.id} selectedKey={sel?.id ?? null} onSelect={(c) => setSel(c ?? null)} emptyText="Không có chứng từ trên TK nội bộ với đối tượng này (±2 tháng)" />
      </div>
      <label className="fld" style={{ marginTop: 8 }}><span>Lý do ghép (ít nhất 10 ký tự)</span>
        <input value={reason} onChange={(e) => setReason(e.target.value)} data-testid="intra-match-reason" /></label>
      <p className="muted small">Phiếu nháp đối ứng đã tự lập (nếu có) bị xoá; chứng từ chọn trở thành đối ứng. Chứng từ chọn đã tự sinh phiếu nháp ngược lại thì phiếu nháp đó cũng bị xoá.</p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- đối chiếu

function ReconTab() {
  const relations = useRelations();
  const [rel, setRel] = useState<number | null>(null);
  const [asOf, setAsOf] = useState<string | null>(monthEnd());
  const [from, setFrom] = useState<string | null>(yearStart());
  const [data, setData] = useState<Recon | null>(null);
  const [list, setList] = useState<ReconRow[]>([]);
  const [loading, setLoading] = useState(false);
  const canPost = can('voucher.post');
  useEffect(() => { if (rel == null && relations.length) setRel(relations[0].id); }, [relations, rel]);

  const load = useCallback(() => {
    if (rel == null || !asOf) return;
    setLoading(true);
    Promise.all([get<Recon>('/intra/recon', { relationId: rel, asOf, from: from ?? undefined }), get<ReconRow[]>('/intra/recons', { relationId: rel })])
      .then(([d, l]) => { setData(d); setList(l); }, (e) => toast(errorText(e), 'error')).finally(() => setLoading(false));
  }, [rel, asOf, from]);
  useEffect(() => load(), [load]);

  async function run(f: () => Promise<unknown>, ok: string) {
    try { await f(); toast(ok); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function create() {
    await run(() => post('/intra/recons', { relation_id: rel, as_of: asOf, from }), 'Đã lập biên bản đối chiếu.');
  }
  async function confirm(x: ReconRow) {
    let note: string | null = null;
    if (x.diff !== 0 || x.unresolved > 0) {
      note = await promptText(<>Biên bản còn chênh lệch {fmtMoney(x.diff)} / {x.unresolved} chứng từ chưa đối ứng — ghi ý kiến của đơn vị.</>, { title: 'Xác nhận biên bản', label: 'Ý kiến', minLength: 10 });
      if (!note) return;
    } else if (!(await confirmDialog(`Xác nhận số liệu biên bản đối chiếu ngày ${fmtDate(x.as_of)}?`))) return;
    await run(() => post(`/intra/recons/${x.id}/confirm`, { note }), 'Đã xác nhận.');
  }
  async function unconfirm(x: ReconRow) {
    const note = await promptText('Bỏ xác nhận biên bản của đơn vị.', { title: 'Bỏ xác nhận', label: 'Lý do', minLength: 10 });
    if (note) await run(() => post(`/intra/recons/${x.id}/unconfirm`, { note }), 'Đã bỏ xác nhận.');
  }
  async function offset(x: ReconRow) {
    if (!(await confirmDialog('Lập phiếu kế toán bù trừ phải thu / phải trả nội bộ (1368 / 3368, 1362 / 3362, 1363 / 3363) trong sổ đơn vị này theo biên bản?'))) return;
    try {
      const r = await post<{ voucher_no: string; amount: number }>(`/intra/recons/${x.id}/offset`);
      toast(`Đã lập phiếu bù trừ ${r.voucher_no}: ${fmtMoney(r.amount)}.`);
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }

  const relOpts = relations.map((r) => ({ value: String(r.id), label: `${r.other_code} – ${r.other_name} (${r.kind === 'branch' ? '136/336' : 'tập đoàn'})` }));
  const side = data?.relation.my_side;
  const mine = side === 'b' ? data?.b : data?.a;
  const theirs = side === 'b' ? data?.a : data?.b;
  const balTable = (title: string, rows: Bal[] | undefined, total: number | undefined) => (
    <div className="card" style={{ flex: 1 }}>
      <div className="card-title">{title}</div>
      <table className="plain-table">
        <thead><tr><th>TK</th><th>Tên TK</th><th className="r">Đầu kỳ</th><th className="r">Phát sinh Nợ</th><th className="r">Phát sinh Có</th><th className="r">Số dư (Nợ +, Có −)</th></tr></thead>
        <tbody>
          {(rows ?? []).map((b) => <tr key={b.account}><td>{b.account}</td><td>{b.name}</td><td className="r">{fmtMoney(b.opening)}</td><td className="r">{fmtMoney(b.debit)}</td>
            <td className="r">{fmtMoney(b.credit)}</td><td className="r b">{fmtMoney(b.balance)}</td></tr>)}
          <tr><td colSpan={5} className="b">Cộng</td><td className="r b">{fmtMoney(total ?? 0)}</td></tr>
        </tbody>
      </table>
    </div>
  );
  const listCols: Column<ReconRow>[] = [
    { key: 'as_of', title: 'Ngày đối chiếu', type: 'date', width: 100 },
    { key: 'a_balance', title: 'Số dư bên A', type: 'money', width: 130 },
    { key: 'b_balance', title: 'Số dư bên B', type: 'money', width: 130 },
    { key: 'diff', title: 'Chênh lệch', type: 'money', width: 120 },
    { key: 'unresolved', title: 'CT chưa đối ứng', type: 'number', width: 90 },
    { key: 'a_confirmed_at', title: 'A xác nhận', width: 200, value: (x) => (x.a_confirmed_at ? `${x.a_confirmed_by_name ?? ''} ${fmtDateTime(x.a_confirmed_at)}` : 'Chưa') },
    { key: 'b_confirmed_at', title: 'B xác nhận', width: 200, value: (x) => (x.b_confirmed_at ? `${x.b_confirmed_by_name ?? ''} ${fmtDateTime(x.b_confirmed_at)}` : 'Chưa') },
    { key: 'offsets', title: 'Phiếu bù trừ', width: 200 },
    { key: 'created_by_name', title: 'Người lập', width: 130 },
  ];
  const listMenu = (x: ReconRow): MenuItem[] => {
    const mineConfirmed = x.my_side === 'a' ? !!x.a_confirmed_at : !!x.b_confirmed_at;
    const items: MenuItem[] = [
      { label: 'Tải biên bản Excel', icon: <Download size={14} />, onClick: () => void download(`/intra/recons/${x.id}/export?format=xlsx`, `Bien ban doi chieu noi bo ${x.as_of.slice(0, 10)}.xlsx`) },
      { label: 'Tải biên bản PDF', icon: <FileText size={14} />, onClick: () => void download(`/intra/recons/${x.id}/export?format=pdf`, `Bien ban doi chieu noi bo ${x.as_of.slice(0, 10)}.pdf`) },
    ];
    if (!canPost) return items;
    items.push('sep',
      { label: 'Xác nhận số liệu của đơn vị', icon: <CheckCircle2 size={14} />, disabled: mineConfirmed, onClick: () => void confirm(x) },
      { label: 'Bỏ xác nhận…', icon: <Undo2 size={14} />, disabled: !mineConfirmed, onClick: () => void unconfirm(x) },
      { label: 'Lập phiếu bù trừ 136 / 336', icon: <Scale size={14} />, disabled: x.kind !== 'branch' || !x.a_confirmed_at || !x.b_confirmed_at || x.offset_done, onClick: () => void offset(x) },
      { label: 'Xoá biên bản', icon: <Trash2 size={14} />, danger: true, disabled: !!x.a_confirmed_at || !!x.b_confirmed_at,
        onClick: () => void (async () => { if (await confirmDialog('Xoá biên bản đối chiếu?', { danger: true })) await run(() => del(`/intra/recons/${x.id}`), 'Đã xoá biên bản.'); })() });
    return items;
  };
  return (
    <>
      <div className="toolbar">
        <Combo value={rel == null ? null : String(rel)} options={relOpts} onChange={(v) => setRel(v ? Number(v) : null)} placeholder="Chọn đơn vị nội bộ" dropdownWidth={380} />
        <span className="muted">Từ</span><DateInput value={from} onChange={setFrom} />
        <span className="muted">Đối chiếu đến</span><DateInput value={asOf} onChange={setAsOf} />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Nạp</button>
        <span className="grow" />
        {canPost && <button className="btn btn-primary" disabled={!data} onClick={() => void create()} data-testid="intra-recon-create"><Save size={14} /> Lập biên bản</button>}
      </div>
      {loading && <div className="muted">Đang tải…</div>}
      {data && (
        <div style={{ overflow: 'auto', flex: 1, minHeight: 0 }}>
          <div className={'check-strip ' + (data.diff === 0 && data.items.length === 0 ? 'ok' : 'warn')} data-testid="intra-recon-status">
            {data.diff === 0 && data.items.length === 0 ? <CheckCircle2 size={14} /> : <AlertTriangle size={14} />}
            Số dư {data.relation.company_a_code}: <b>{fmtMoney(data.a_balance)}</b> · {data.relation.company_b_code}: <b>{fmtMoney(data.b_balance)}</b> ·
            chênh lệch <b>{fmtMoney(data.diff)}</b> · {data.items.length} chứng từ chưa đối ứng
          </div>
          <div style={{ display: 'flex', gap: 10, marginTop: 8 }}>
            {balTable(`Sổ ${currentCompany()?.code ?? ''} (theo dõi ${data.relation.other_code})`, mine, side === 'b' ? data.b_balance : data.a_balance)}
            {balTable(`Sổ ${data.relation.other_code}`, theirs, side === 'b' ? data.a_balance : data.b_balance)}
          </div>
          {data.items.length > 0 && (
            <div className="card" style={{ marginTop: 8 }}>
              <div className="card-title">Chứng từ chưa đối ứng</div>
              <table className="plain-table">
                <thead><tr><th>Ngày</th><th>Đơn vị</th><th>Chứng từ</th><th className="r">Số tiền</th><th>Tình trạng</th><th>Phiếu đối ứng</th></tr></thead>
                <tbody>{data.items.map((i) => <tr key={i.kind + i.voucher_id}><td>{fmtDate(i.date)}</td><td>{i.company_code}</td><td>{i.voucher_type} {i.voucher_no}</td>
                  <td className="r">{fmtMoney(i.amount)}</td><td>{i.state_name}</td><td>{i.target_no ?? ''}</td></tr>)}</tbody>
              </table>
            </div>
          )}
          <div className="card" style={{ marginTop: 8 }}>
            <div className="card-title">Biên bản đối chiếu</div>
            <div style={{ height: 220 }}>
              <DataGrid rows={list} columns={listCols} rowKey={(x) => x.id} rowMenu={listMenu} storageKey="gl/intra/recons" exportName="Bien ban doi chieu noi bo" emptyText="Chưa có biên bản" />
            </div>
            <p className="muted small">Hai bên cùng xác nhận (còn chênh lệch thì ghi ý kiến); số dư thay đổi sau khi lập phải lập lại. Bù trừ 136 / 336 theo biên bản hai bên đã xác nhận,
              mỗi đơn vị lập trong sổ của mình (chuột phải).</p>
          </div>
        </div>
      )}
    </>
  );
}

// ---------------------------------------------------------------- quan hệ (quản trị hệ thống)

type CompanyOpt = { id: number; code: string; name: string };
type Options = { partners: { id: number; code: string; name: string }[]; accounts: { code: string; name: string }[] };

function RelationsTab({ meta }: { meta: Meta }) {
  const [version, setVersion] = useState(0);
  const rows = useRelations(true, version);
  const [sel, setSel] = useState<Relation | null>(null);
  const [edit, setEdit] = useState<Relation | 'new' | null>(null);
  const [maps, setMaps] = useState<Relation | null>(null);
  const cols: Column<Relation>[] = [
    { key: 'kind_name', title: 'Loại quan hệ', width: 300 },
    { key: 'company_a_code', title: 'Đơn vị A (cấp trên / bên thứ nhất)', width: 220, value: (r) => `${r.company_a_code} – ${r.company_a_name}` },
    { key: 'partner_a_code', title: 'Đối tượng trong sổ A', width: 140 },
    { key: 'company_b_code', title: 'Đơn vị B', width: 220, value: (r) => `${r.company_b_code} – ${r.company_b_name}` },
    { key: 'partner_b_code', title: 'Đối tượng trong sổ B', width: 140 },
    { key: 'capital_account', title: 'TK vốn ở B', width: 90 },
    { key: 'from_date', title: 'Từ ngày', type: 'date', width: 95 },
    { key: 'auto_draft', title: 'Tự lập nháp', type: 'bool', width: 90 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 80 },
    { key: 'note', title: 'Ghi chú', width: 220 },
  ];
  async function remove(r: Relation) {
    if (!(await confirmDialog(`Xoá quan hệ ${r.company_a_code} – ${r.company_b_code}?`, { danger: true }))) return;
    try { await del(`/intra/relations/${r.id}`); toast('Đã xoá.'); setVersion((v) => v + 1); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" onClick={() => setEdit('new')} data-testid="intra-rel-new"><Plus size={14} /> Thêm quan hệ</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEdit(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setMaps(sel)} data-testid="intra-rel-maps"><Link2 size={14} /> Ánh xạ TK</button>
        <button className="btn" disabled={!sel} onClick={() => sel && void remove(sel)}><Trash2 size={14} /> Xoá</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => setEdit(r)}
          storageKey="gl/intra/relations" exportName="Quan he noi bo" emptyText="Chưa khai quan hệ nội bộ" />
      </div>
      <p className="muted small">Mỗi cặp đơn vị một quan hệ; đối tượng đại diện đơn vị bên kia trong sổ từng đơn vị (mỗi đối tượng chỉ đại diện một quan hệ). Báo cáo tổng hợp / hợp nhất
        nhận ra giao dịch nội bộ theo quan hệ này (đơn vị không có mã số thuế riêng vẫn nhận ra).</p>
      {edit && <RelationDialog meta={meta} rel={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onDone={() => { setEdit(null); setVersion((v) => v + 1); }} />}
      {maps && <MapsDialog rel={maps} onClose={() => setMaps(null)} />}
    </>
  );
}

function RelationDialog({ meta, rel, onClose, onDone }: { meta: Meta; rel: Relation | null; onClose: () => void; onDone: () => void }) {
  const [companies, setCompanies] = useState<CompanyOpt[]>([]);
  const [f, setF] = useState({
    kind: rel?.kind ?? 'branch', company_a_id: rel?.company_a_id ?? null as number | null, company_b_id: rel?.company_b_id ?? null as number | null,
    partner_a_id: rel?.partner_a_id ?? null as number | null, partner_b_id: rel?.partner_b_id ?? null as number | null, capital_account: rel?.capital_account ?? '3361',
    from_date: rel?.from_date?.slice(0, 10) ?? yearStart(), auto_draft: rel?.auto_draft ?? true, is_active: rel?.is_active ?? true, note: rel?.note ?? '',
  });
  const [optA, setOptA] = useState<Options | null>(null);
  const [optB, setOptB] = useState<Options | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => { get<CompanyOpt[]>('/companies').then(setCompanies, (e) => setErr(errorText(e))); }, []);
  useEffect(() => { if (f.company_a_id) get<Options>(`/intra/companies/${f.company_a_id}/options`).then(setOptA, (e) => setErr(errorText(e))); else setOptA(null); }, [f.company_a_id]);
  useEffect(() => { if (f.company_b_id) get<Options>(`/intra/companies/${f.company_b_id}/options`).then(setOptB, (e) => setErr(errorText(e))); else setOptB(null); }, [f.company_b_id]);
  const coOpts = companies.map((c) => ({ value: String(c.id), label: `${c.code} – ${c.name}` }));
  const pOpts = (o: Options | null) => (o?.partners ?? []).map((p) => ({ value: String(p.id), label: `${p.code} – ${p.name}` }));
  const capOpts = (optB?.accounts ?? []).filter((a) => a.code.startsWith('3361') || a.code.startsWith('411')).map((a) => ({ value: a.code, label: `${a.code} – ${a.name}` }));
  async function save() {
    try {
      const body = { ...f, capital_account: f.kind === 'branch' ? f.capital_account : null, note: f.note || null };
      if (rel) await put(`/intra/relations/${rel.id}`, body); else await post('/intra/relations', body);
      toast(rel ? 'Đã lưu quan hệ.' : 'Đã thêm quan hệ và nạp bảng ánh xạ TK mặc định.');
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  const fixed = !!rel;
  return (
    <Dialog title={rel ? `Quan hệ ${rel.company_a_code} – ${rel.company_b_code}` : 'Thêm quan hệ nội bộ'} onClose={onClose} width={760}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="intra-rel-save">Lưu</button></>}>
      <div className="form-grid two">
        <label className="fld span2"><span>Loại quan hệ</span>
          <select value={f.kind} disabled={fixed} onChange={(e) => setF({ ...f, kind: e.target.value as 'branch' | 'group' })}>
            {meta.kinds.map((k) => <option key={k.code} value={k.code}>{k.name}</option>)}
          </select></label>
        <label className="fld"><span>{f.kind === 'branch' ? 'Đơn vị A — cấp trên' : 'Đơn vị A'}</span>
          <Combo value={f.company_a_id ? String(f.company_a_id) : null} options={coOpts} disabled={fixed} onChange={(v) => setF({ ...f, company_a_id: v ? Number(v) : null, partner_a_id: null })} /></label>
        <label className="fld"><span>{f.kind === 'branch' ? 'Đơn vị B — trực thuộc hạch toán phụ thuộc' : 'Đơn vị B'}</span>
          <Combo value={f.company_b_id ? String(f.company_b_id) : null} options={coOpts} disabled={fixed} onChange={(v) => setF({ ...f, company_b_id: v ? Number(v) : null, partner_b_id: null })} /></label>
        <label className="fld"><span>Đối tượng đại diện B trong sổ A</span>
          <Combo value={f.partner_a_id ? String(f.partner_a_id) : null} options={pOpts(optA)} onChange={(v) => setF({ ...f, partner_a_id: v ? Number(v) : null })} dropdownWidth={360} /></label>
        <label className="fld"><span>Đối tượng đại diện A trong sổ B</span>
          <Combo value={f.partner_b_id ? String(f.partner_b_id) : null} options={pOpts(optB)} onChange={(v) => setF({ ...f, partner_b_id: v ? Number(v) : null })} dropdownWidth={360} /></label>
        {f.kind === 'branch' && <label className="fld"><span>TK ghi vốn được cấp ở B (3361 hoặc 411 theo phân cấp)</span>
          <Combo value={f.capital_account} options={capOpts} onChange={(v) => setF({ ...f, capital_account: v ?? '3361' })} showValue /></label>}
        <label className="fld"><span>Tự lập đối ứng cho chứng từ từ ngày</span><DateInput value={f.from_date} onChange={(v) => setF({ ...f, from_date: v ?? yearStart() })} /></label>
        <label className="chk"><input type="checkbox" checked={f.auto_draft} onChange={(e) => setF({ ...f, auto_draft: e.target.checked })} /> Tự lập phiếu nháp đối ứng (tắt: bấm Lập lại từng chứng từ)</label>
        <label className="chk"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
        <label className="fld span2"><span>Ghi chú</span><input value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
      <p className="muted small">Theo Thông tư 99/2025/TT-BTC: TK 136 / 336 chỉ dùng giữa doanh nghiệp và đơn vị trực thuộc hạch toán phụ thuộc (và giữa các đơn vị trực thuộc);
        công ty mẹ – công ty con / các công ty cùng tập đoàn dùng 131 / 331, 1388 / 3388.</p>
    </Dialog>
  );
}

function MapsDialog({ rel, onClose }: { rel: Relation; onClose: () => void }) {
  const [acc, setAcc] = useState<MapRow[]>([]);
  const [contra, setContra] = useState<MapRow[]>([]);
  const [err, setErr] = useState('');
  const load = useCallback(() => {
    get<{ accounts: MapRow[]; contra: MapRow[] }>(`/intra/relations/${rel.id}`).then((d) => { setAcc(d.accounts); setContra(d.contra); }, (e) => setErr(errorText(e)));
  }, [rel.id]);
  useEffect(() => load(), [load]);
  const code = (s: 'a' | 'b') => (s === 'a' ? rel.company_a_code : rel.company_b_code);
  async function save() {
    try {
      await put(`/intra/relations/${rel.id}/maps`, { accounts: acc.map(({ side, prefix, target }) => ({ side, prefix, target })), contra });
      toast('Đã lưu bảng ánh xạ — chứng từ nội bộ được xét lại.');
      onClose();
    } catch (e) { setErr(errorText(e)); }
  }
  async function reset() {
    if (!(await confirmDialog('Nạp lại bảng ánh xạ mặc định (xoá các dòng đã sửa)?'))) return;
    try { await post(`/intra/relations/${rel.id}/maps/reset`); toast('Đã nạp lại mặc định.'); load(); } catch (e) { setErr(errorText(e)); }
  }
  const table = (rows: MapRow[], set: (r: MapRow[]) => void, withDir: boolean, testid: string) => (
    <table className="plain-table" data-testid={testid}>
      <thead><tr><th>Chứng từ ở đơn vị</th><th>TK (đầu TK)</th>{withDir && <th>Vế trên chứng từ gốc</th>}<th>→ TK bên kia</th><th /></tr></thead>
      <tbody>
        {rows.map((m, i) => {
          const upd = (p: Partial<MapRow>) => set(rows.map((x, k) => (k === i ? { ...x, ...p } : x)));
          return (
            <tr key={i}>
              <td><select value={m.side} onChange={(e) => upd({ side: e.target.value as 'a' | 'b' })}><option value="a">{code('a')}</option><option value="b">{code('b')}</option></select></td>
              <td><input value={m.prefix} onChange={(e) => upd({ prefix: e.target.value.trim() })} style={{ width: 90 }} /></td>
              {withDir && <td><select value={m.dir ?? '*'} onChange={(e) => upd({ dir: e.target.value as 'd' | 'c' | '*' })}>
                <option value="*">Nợ hoặc Có</option><option value="d">Nợ</option><option value="c">Có</option></select></td>}
              <td><input value={m.target} onChange={(e) => upd({ target: e.target.value.trim() })} style={{ width: 90 }} /> <span className="muted small">({code(m.side === 'a' ? 'b' : 'a')})</span></td>
              <td><button className="btn btn-icon" title="Xoá dòng" onClick={() => set(rows.filter((_, k) => k !== i))}><Trash2 size={13} /></button></td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
  return (
    <Dialog title={`Ánh xạ TK ${rel.company_a_code} – ${rel.company_b_code}`} onClose={onClose} width={900}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={() => void reset()}><RotateCcw size={14} /> Nạp mặc định</button>
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="intra-maps-save">Lưu</button></>}>
      <div style={{ maxHeight: 'calc(64vh / var(--z, 1))', overflow: 'auto' }}>
        <div className="card-title">TK nội bộ <span className="muted small">— dòng có đối tượng đại diện bên kia trên TK này là chứng từ nội bộ; vế này đổi sang TK bên kia và đảo Nợ / Có</span></div>
        {table(acc, setAcc, false, 'intra-map-accounts')}
        <button className="btn" onClick={() => setAcc([...acc, { side: 'a', prefix: '', target: '' }])}><Plus size={14} /> Thêm dòng</button>
        <div className="card-title" style={{ marginTop: 12 }}>TK đối ứng <span className="muted small">— vế còn lại; không có trong bảng thì dùng cùng số TK nếu bên kia có TK chi tiết đó</span></div>
        {table(contra, setContra, true, 'intra-map-contra')}
        <button className="btn" onClick={() => setContra([...contra, { side: 'a', prefix: '', target: '', dir: '*' }])}><Plus size={14} /> Thêm dòng</button>
      </div>
    </Dialog>
  );
}

