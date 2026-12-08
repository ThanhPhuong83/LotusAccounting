import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, FilePlus2, FileText, Plus, RefreshCw, Save, Scale, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput, MoneyInput } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from './CashScreens';

// ================================================================ Kiểm kê quỹ tiền mặt (mẫu 08a-TT)

type ListRow = {
  id: number; count_no: string; count_date: string; count_time: string | null; account: string; book_balance: number; counted_amount: number;
  difference: number; voucher_id: number | null; voucher_no: string | null; voucher_type: string | null; conclusion: string | null;
};
type Member = { name: string; position: string; represent: string };
type Denom = { value: number; count: number | null };
type Form = {
  id: number | null; count_no: string | null; count_date: string; count_time: string; account: string; members: Member[]; denominations: Denom[];
  reason: string; conclusion: string; book_balance: number; current_book: number | null; drafts: number;
  voucher_id: number | null; voucher_no: string | null; voucher_type: string | null;
};
type Detail = {
  id: number; count_no: string; count_date: string; count_time: string | null; account: string; book_balance: number; counted_amount: number;
  members: { name: string | null; position: string | null; represent: string | null }[] | null; denominations: { value: number; count: number }[];
  reason: string | null; conclusion: string | null; voucher_id: number | null; voucher_no: string | null; voucher_type: string | null;
  current_book: number; drafts: number;
};

const STANDARD = [500000, 200000, 100000, 50000, 20000, 10000, 5000, 2000, 1000, 500, 200];
const DEFAULT_MEMBERS: Member[] = [
  { name: '', position: 'Kế toán', represent: 'Kế toán' },
  { name: '', position: 'Thủ quỹ', represent: 'Thủ quỹ' },
  { name: '', position: '', represent: 'Ban giám đốc' },
];

function blank(account = '1111'): Form {
  return {
    id: null, count_no: null, count_date: isoToday(), count_time: new Date().toTimeString().slice(0, 5), account, members: DEFAULT_MEMBERS.map((m) => ({ ...m })),
    denominations: STANDARD.map((v) => ({ value: v, count: null })), reason: '', conclusion: '', book_balance: 0, current_book: null, drafts: 0,
    voucher_id: null, voucher_no: null, voucher_type: null,
  };
}

export function CashCountScreen() {
  const accounts = useCatalog('accounts');
  const cashAccounts = useMemo(() => accounts.filter((a) => a.code.startsWith('111') && a.is_detail && a.is_active), [accounts]);
  const [rows, setRows] = useState<ListRow[]>([]);
  const [form, setForm] = useState<Form>(blank());
  const [newValue, setNewValue] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const canEdit = can('voucher.edit');
  const canPost = can('voucher.post');
  const locked = !!form.voucher_id;

  async function loadList() {
    try { setRows(await get<ListRow[]>('/cash-counts')); } catch (e) { toast(errorText(e), 'error'); }
  }
  useEffect(() => { loadList(); }, []);

  // Bảng mới: số dư sổ quỹ theo ngày + TK.
  useEffect(() => {
    if (form.id) return;
    let stop = false;
    get<{ balance: number; drafts: number }>(`/cash-counts/book-balance?account=${form.account}&date=${form.count_date}`)
      .then((b) => { if (!stop) setForm((f) => (f.id ? f : { ...f, book_balance: b.balance, drafts: b.drafts })); }, () => undefined);
    return () => { stop = true; };
  }, [form.id, form.account, form.count_date]);

  async function open(id: number) {
    try {
      const d = await get<Detail>(`/cash-counts/${id}`);
      const counts = new Map(d.denominations.map((x) => [x.value, x.count]));
      const values = [...new Set([...STANDARD, ...d.denominations.map((x) => x.value)])].sort((a, b) => b - a);
      setForm({
        id: d.id, count_no: d.count_no, count_date: d.count_date.slice(0, 10), count_time: d.count_time ?? '', account: d.account,
        members: (d.members?.length ? d.members : DEFAULT_MEMBERS).map((m) => ({ name: m.name ?? '', position: m.position ?? '', represent: m.represent ?? '' })),
        denominations: values.map((v) => ({ value: v, count: counts.get(v) || null })), reason: d.reason ?? '', conclusion: d.conclusion ?? '',
        book_balance: d.book_balance, current_book: d.current_book, drafts: d.drafts, voucher_id: d.voucher_id, voucher_no: d.voucher_no, voucher_type: d.voucher_type,
      });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const counted = form.denominations.reduce((s, d) => s + d.value * (d.count ?? 0), 0);
  const diff = form.book_balance - counted; // III = I − II: dương = thiếu
  const setDenom = (i: number, count: number | null) => setForm({ ...form, denominations: form.denominations.map((d, k) => (k === i ? { ...d, count } : d)) });
  const setMember = (i: number, p: Partial<Member>) => setForm({ ...form, members: form.members.map((m, k) => (k === i ? { ...m, ...p } : m)) });

  async function save() {
    setBusy(true);
    try {
      const body = {
        count_date: form.count_date, count_time: form.count_time || null, account: form.account,
        members: form.members.filter((m) => m.name.trim()), denominations: form.denominations.filter((d) => (d.count ?? 0) > 0).map((d) => ({ value: d.value, count: d.count })),
        reason: form.reason || null, conclusion: form.conclusion || null,
      };
      const r = form.id ? await put<{ id: number }>(`/cash-counts/${form.id}`, body) : await post<{ id: number; count_no: string }>('/cash-counts', body);
      toast(form.id ? 'Đã lưu bảng kiểm kê.' : `Đã lập bảng kiểm kê ${(r as { count_no?: string }).count_no ?? ''}.`);
      await loadList();
      await open(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function settle() {
    if (!form.id) return;
    const kind = diff < 0 ? `phiếu thu ${fmtMoney(-diff)} (tiền thừa, Có 3381)` : `phiếu chi ${fmtMoney(diff)} (tiền thiếu, Nợ 1381)`;
    if (!(await confirmDialog(`Lập ${kind} để đưa chênh lệch vào tài khoản chờ xử lý?`, { okText: 'Lập phiếu' }))) return;
    try {
      const r = await post<{ voucher_no: string }>(`/cash-counts/${form.id}/settle`, { post: canPost });
      toast(`Đã lập ${r.voucher_no}.`);
      await loadList();
      await open(form.id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove() {
    if (!form.id || !(await confirmDialog(`Xoá bảng kiểm kê ${form.count_no}?`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/cash-counts/${form.id}`);
      toast('Đã xoá.');
      setForm(blank(form.account));
      await loadList();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<ListRow>[]>(() => [
    { key: 'count_no', title: 'Số', width: 105 },
    { key: 'count_date', title: 'Ngày', width: 90, value: (r) => fmtDate(r.count_date) },
    { key: 'counted_amount', title: 'Thực tế', width: 115, align: 'right', value: (r) => r.counted_amount, render: (r) => fmtMoney(r.counted_amount) },
    {
      key: 'difference', title: 'Chênh lệch', width: 105, align: 'right', value: (r) => r.difference,
      render: (r) => <span className={r.difference ? 'text-err' : 'text-ok'}>{r.difference > 0 ? `thiếu ${fmtMoney(r.difference)}` : r.difference < 0 ? `thừa ${fmtMoney(-r.difference)}` : 'khớp'}</span>,
    },
    { key: 'voucher_no', title: 'Phiếu xử lý', width: 110 },
  ], []);

  const staleBook = form.id && form.current_book != null && form.current_book !== form.book_balance;

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn" disabled={!canEdit} onClick={() => setForm(blank(form.account))}><Plus size={14} /> Bảng kiểm kê mới</button>
        <button className="btn btn-primary" disabled={!canEdit || busy || locked} onClick={save}><Save size={14} /> Lưu</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!form.id} onClick={() => form.id && download(`/cash-counts/${form.id}/pdf`, `Kiem_ke_quy_${form.count_no}.pdf`).catch((e) => toast(errorText(e), 'error'))}>
          <FileText size={14} /> In bảng kiểm kê (08a-TT)</button>
        <button className="btn" disabled={!canEdit || !form.id || locked || diff === 0 || !!staleBook} onClick={settle}
          title={staleBook ? 'Sổ quỹ đã thay đổi — bấm Lưu để cập nhật số dư trước' : ''}><FilePlus2 size={14} /> Lập phiếu xử lý chênh lệch</button>
        <button className="btn" disabled={!canEdit || !form.id || locked} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <button className="btn" onClick={loadList}><RefreshCw size={14} /> Tải lại</button>
      </div>
      <div className="split-fill" style={{ flexDirection: 'row', gap: 10 }}>
        <div style={{ width: 470, flexShrink: 0, display: 'flex', flexDirection: 'column', minHeight: 0 }}>
          <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={form.id ?? undefined} onSelect={(r) => open(r.id)}
            storageKey="cash-counts" exportName="Kiem ke quy" emptyText="Chưa có bảng kiểm kê quỹ." />
        </div>
        <div className="card" style={{ flex: 1, minWidth: 0, overflow: 'auto', padding: 12 }}>
          <div className="card-title"><Scale size={16} /> {form.id ? `Bảng kiểm kê quỹ ${form.count_no}` : 'Bảng kiểm kê quỹ mới'}
            {form.voucher_no && <span className="muted small"> · chênh lệch đã ghi nhận ở{' '}
              <button type="button" className="link-btn" onClick={() => openVoucher(form.voucher_type, form.voucher_id)}>{form.voucher_no}</button></span>}
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '100px 150px 36px 80px 64px minmax(170px, 1fr)', gap: '8px 10px', alignItems: 'center', marginBottom: 10 }}>
            <label>Ngày kiểm kê</label><DateInput value={form.count_date} disabled={locked} onChange={(v) => setForm({ ...form, count_date: v ?? isoToday() })} />
            <label>Giờ</label><input className="inp" value={form.count_time} disabled={locked} placeholder="08:30" onChange={(e) => setForm({ ...form, count_time: e.target.value })} />
            <label>TK quỹ</label>
            <select className="inp" value={form.account} disabled={locked || !!form.id} onChange={(e) => setForm({ ...form, account: e.target.value })}>
              {(cashAccounts.length ? cashAccounts : [{ code: '1111', name: 'Tiền Việt Nam' }]).map((a) => <option key={a.code} value={a.code}>{a.code} — {a.name}</option>)}
            </select>
          </div>
          {form.drafts > 0 && <div className="check-strip warn"><AlertTriangle size={14} /> Còn {form.drafts} chứng từ tiền mặt chưa ghi sổ đến ngày kiểm kê — số dư sổ quỹ chưa tính các chứng từ này.</div>}
          {staleBook && <div className="check-strip warn"><AlertTriangle size={14} /> Sổ quỹ đến ngày kiểm kê nay là {fmtMoney(form.current_book!)} (lúc lập bảng: {fmtMoney(form.book_balance)}) — bấm Lưu để cập nhật.</div>}

          <div style={{ display: 'flex', gap: 16, flexWrap: 'wrap', alignItems: 'flex-start' }}>
            <div style={{ flex: '1 1 380px', minWidth: 340 }}>
              <div className="section-title">Số kiểm kê thực tế theo mệnh giá</div>
              <table className="plain-table">
                <thead><tr><th>Mệnh giá</th><th className="r" style={{ width: 120 }}>Số tờ</th><th className="r" style={{ width: 150 }}>Số tiền</th></tr></thead>
                <tbody>
                  {form.denominations.map((d, i) => (
                    <tr key={d.value}>
                      <td>{fmtMoney(d.value)} đ</td>
                      <td><MoneyInput value={d.count} decimals={0} disabled={locked} onChange={(v) => setDenom(i, v)} /></td>
                      <td className="r">{d.count ? fmtMoney(d.value * d.count) : ''}</td>
                    </tr>
                  ))}
                  {!locked && (
                    <tr>
                      <td colSpan={2}>
                        <span className="row-inline" style={{ gap: 6 }}>
                          <span style={{ width: 110 }}><MoneyInput value={newValue} decimals={0} placeholder="Mệnh giá khác" onChange={setNewValue} /></span>
                          <button className="btn btn-sm" disabled={!newValue || form.denominations.some((d) => d.value === newValue)}
                            onClick={() => { setForm({ ...form, denominations: [...form.denominations, { value: newValue!, count: null }].sort((a, b) => b.value - a.value) }); setNewValue(null); }}>
                            <Plus size={12} /> Thêm</button>
                        </span>
                      </td>
                      <td />
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
            <div style={{ flex: '1 1 340px', minWidth: 320 }}>
              <div className="section-title">Kết quả</div>
              <table className="plain-table">
                <tbody>
                  <tr><td>I. Số dư theo sổ quỹ (TK {form.account})</td><td className="r b">{fmtMoney(form.book_balance)}</td></tr>
                  <tr><td>II. Số kiểm kê thực tế</td><td className="r b">{fmtMoney(counted)}</td></tr>
                  <tr className="b"><td>III. Chênh lệch (I − II)</td>
                    <td className={'r ' + (diff ? 'text-err' : 'text-ok')}>{diff > 0 ? `thiếu ${fmtMoney(diff)}` : diff < 0 ? `thừa ${fmtMoney(-diff)}` : 'khớp sổ'}</td></tr>
                </tbody>
              </table>
              <div className="section-title" style={{ marginTop: 10 }}>Ban kiểm kê</div>
              <table className="plain-table">
                <thead><tr><th>Họ tên</th><th style={{ width: 110 }}>Chức vụ</th><th style={{ width: 110 }}>Đại diện</th></tr></thead>
                <tbody>
                  {form.members.map((m, i) => (
                    <tr key={i}>
                      <td><input className="inp" value={m.name} disabled={locked} onChange={(e) => setMember(i, { name: e.target.value })} /></td>
                      <td><input className="inp" value={m.position} disabled={locked} onChange={(e) => setMember(i, { position: e.target.value })} /></td>
                      <td><input className="inp" value={m.represent} disabled={locked} onChange={(e) => setMember(i, { represent: e.target.value })} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {!locked && form.members.length < 10 && (
                <button className="btn btn-sm" style={{ marginTop: 4 }} onClick={() => setForm({ ...form, members: [...form.members, { name: '', position: '', represent: '' }] })}>
                  <Plus size={12} /> Thêm người</button>
              )}
              <div className="section-title" style={{ marginTop: 10 }}>Lý do thừa / thiếu</div>
              <textarea className="inp" rows={2} style={{ width: '100%' }} value={form.reason} disabled={locked} onChange={(e) => setForm({ ...form, reason: e.target.value })} />
              <div className="section-title" style={{ marginTop: 6 }}>Kết luận sau khi kiểm kê</div>
              <textarea className="inp" rows={2} style={{ width: '100%' }} value={form.conclusion} disabled={locked} onChange={(e) => setForm({ ...form, conclusion: e.target.value })} />
              <div className="muted small" style={{ marginTop: 6 }}>
                Chênh lệch chưa rõ nguyên nhân: tiền thừa lập phiếu thu ghi Có 3381, tiền thiếu lập phiếu chi ghi Nợ 1381; khi có quyết định xử lý thì hạch toán
                tiếp từ 3381 / 1381 bằng phiếu kế toán.
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
