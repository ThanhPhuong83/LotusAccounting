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

// ================================================================ Kiểm kê quỹ tiền mặt: VND (mẫu 08a-TT), ngoại tệ và vàng tiền tệ (mẫu 08b-TT)

type ListRow = {
  id: number; count_no: string; count_date: string; count_time: string | null; account: string; currency: string; decimals: number; unit: string | null;
  book_balance: number; counted_amount: number; difference: number; book_fc: number; counted_fc: number; difference_fc: number;
  voucher_id: number | null; voucher_no: string | null; voucher_type: string | null; conclusion: string | null;
};
type Member = { name: string; position: string; represent: string };
type Denom = { value: number; count: number | null };
type FundBalance = { currency: string; fc: number; vnd: number };
type Form = {
  id: number | null; count_no: string | null; count_date: string; count_time: string; account: string;
  currency: string; foreign: boolean; decimals: number; unit: string | null; currency_name: string | null; denom_currency: string; currencies: FundBalance[];
  members: Member[]; denominations: Denom[]; reason: string; conclusion: string;
  book_balance: number; book_fc: number; book_rate: number | null; day_rate: number | null; rate: number | null; rate_touched: boolean;
  stale: boolean; current_book: number | null; current_book_fc: number | null; drafts: number;
  voucher_id: number | null; voucher_no: string | null; voucher_type: string | null;
};
type BookBalance = {
  account: string; currency: string; foreign: boolean; decimals: number; unit: string | null; currency_name: string | null;
  balance: number; balance_fc: number; book_rate: number | null;
  day_rate: number | null; drafts: number; currencies: FundBalance[]; standard: number[];
};
type Detail = {
  id: number; count_no: string; count_date: string; count_time: string | null; account: string; currency: string; foreign: boolean; decimals: number;
  unit: string | null; currency_name: string | null; book_balance: number; counted_amount: number; book_fc: number; counted_fc: number; rate: number | null; book_rate: number | null; day_rate: number | null;
  members: { name: string | null; position: string | null; represent: string | null }[] | null; denominations: { value: number; count: number }[];
  reason: string | null; conclusion: string | null; voucher_id: number | null; voucher_no: string | null; voucher_type: string | null;
  current_book: number; current_book_fc: number; stale: boolean; drafts: number;
};

const VND_NOTES = [500000, 200000, 100000, 50000, 20000, 10000, 5000, 2000, 1000, 500, 200];
const DEFAULT_MEMBERS: Member[] = [
  { name: '', position: 'Kế toán', represent: 'Kế toán' },
  { name: '', position: 'Thủ quỹ', represent: 'Thủ quỹ' },
  { name: '', position: '', represent: 'Ban giám đốc' },
];
/** TK 1112 quỹ ngoại tệ, TK 1113 quỹ vàng tiền tệ — kiểm kê theo từng loại tiền / loại vàng (08b-TT). */
const isGoldAccount = (acc: string) => acc.startsWith('1113');
const isForeignAccount = (acc: string) => acc.startsWith('1112') || isGoldAccount(acc);

function blank(account = '1111', currency = ''): Form {
  const foreign = isForeignAccount(account);
  return {
    id: null, count_no: null, count_date: isoToday(), count_time: new Date().toTimeString().slice(0, 5), account,
    currency: foreign ? currency : 'VND', foreign, decimals: 0, unit: null, currency_name: null, denom_currency: foreign ? '' : 'VND', currencies: [],
    members: DEFAULT_MEMBERS.map((m) => ({ ...m })), denominations: foreign ? [] : VND_NOTES.map((v) => ({ value: v, count: null })),
    reason: '', conclusion: '', book_balance: 0, book_fc: 0, book_rate: null, day_rate: null, rate: null, rate_touched: false,
    stale: false, current_book: null, current_book_fc: null, drafts: 0, voucher_id: null, voucher_no: null, voucher_type: null,
  };
}

/** Làm tròn như máy chủ: nguyên tệ 2 số lẻ, VNĐ tới đồng (|x| làm tròn rồi lấy dấu). */
const round2 = (v: number) => Math.round(v * 100) / 100;
const roundVnd = (v: number) => Math.sign(v) * Math.round(Math.abs(v));

export function CashCountScreen() {
  const accounts = useCatalog('accounts');
  const currencyList = useCatalog('currencies');
  const cashAccounts = useMemo(() => accounts.filter((a) => a.code.startsWith('111') && a.is_detail && a.is_active), [accounts]);
  const [rows, setRows] = useState<ListRow[]>([]);
  const [form, setForm] = useState<Form>(blank());
  const [newValue, setNewValue] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const canEdit = can('voucher.edit');
  const canPost = can('voucher.post');
  const locked = !!form.voucher_id;
  const cur = form.currency || '…';
  const gold = isGoldAccount(form.account);
  const unit = gold ? form.unit || '' : cur; // đơn vị hiển thị số nguyên tệ: vàng theo chỉ / lượng…, ngoại tệ theo mã
  const choices = useMemo(() => currencyList.filter((c) => c.code !== 'VND' && (c.kind === 'gold') === gold), [currencyList, gold]);

  async function loadList() {
    try { setRows(await get<ListRow[]>('/cash-counts')); } catch (e) { toast(errorText(e), 'error'); }
  }
  useEffect(() => { loadList(); }, []);

  // Bảng mới: số dư sổ quỹ theo ngày + TK (+ loại tiền với quỹ ngoại tệ; chưa chọn thì máy chủ lấy loại đang có số dư).
  useEffect(() => {
    if (form.id) return;
    let stop = false;
    const q = `/cash-counts/book-balance?account=${form.account}&date=${form.count_date}` + (form.foreign && form.currency ? `&currency=${form.currency}` : '');
    get<BookBalance>(q).then((b) => {
      if (stop) return;
      setForm((f) => {
        if (f.id || f.account !== b.account) return f;
        const sameDenoms = f.denom_currency === b.currency;
        return {
          ...f, currency: b.currency, foreign: b.foreign, decimals: b.decimals, unit: b.unit, currency_name: b.currency_name, currencies: b.currencies, drafts: b.drafts,
          book_balance: b.balance, book_fc: b.balance_fc, book_rate: b.book_rate, day_rate: b.day_rate,
          rate: f.rate_touched && sameDenoms ? f.rate : b.foreign ? b.book_rate ?? b.day_rate : null,
          rate_touched: f.rate_touched && sameDenoms,
          denom_currency: b.currency, denominations: sameDenoms ? f.denominations : b.standard.map((v) => ({ value: v, count: null })),
        };
      });
    }, (e) => { if (!stop) toast(errorText(e), 'error'); });
    return () => { stop = true; };
  }, [form.id, form.account, form.currency, form.foreign, form.count_date]);

  async function open(id: number) {
    try {
      const d = await get<Detail>(`/cash-counts/${id}`);
      setForm({
        id: d.id, count_no: d.count_no, count_date: d.count_date.slice(0, 10), count_time: d.count_time ?? '', account: d.account,
        currency: d.currency, foreign: d.foreign, decimals: d.decimals, unit: d.unit, currency_name: d.currency_name, denom_currency: d.currency, currencies: [],
        members: (d.members?.length ? d.members : DEFAULT_MEMBERS).map((m) => ({ name: m.name ?? '', position: m.position ?? '', represent: m.represent ?? '' })),
        denominations: d.denominations.map((x) => ({ value: x.value, count: x.count || null })), reason: d.reason ?? '', conclusion: d.conclusion ?? '',
        book_balance: d.book_balance, book_fc: d.book_fc, book_rate: d.book_rate, day_rate: d.day_rate, rate: d.rate, rate_touched: true,
        stale: d.stale, current_book: d.current_book, current_book_fc: d.current_book_fc, drafts: d.drafts,
        voucher_id: d.voucher_id, voucher_no: d.voucher_no, voucher_type: d.voucher_type,
      });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const countedRaw = form.denominations.reduce((s, d) => s + d.value * (d.count ?? 0), 0);
  // VND: III = I − II (dương = thiếu). Ngoại tệ: chênh lệch nguyên tệ quy VNĐ theo tỷ giá quy đổi; VNĐ thực tế = VNĐ sổ − VNĐ chênh lệch.
  const counted = form.foreign ? round2(countedRaw) : countedRaw;
  const diffFc = form.foreign ? round2(form.book_fc - counted) : 0;
  const diffVnd = form.foreign ? roundVnd(diffFc * (form.rate ?? 0)) : form.book_balance - counted;
  const countedVnd = form.foreign ? form.book_balance - diffVnd : counted;
  const diff = form.foreign ? diffFc : diffVnd;
  const money = (v: number) => (form.foreign ? `${fmtMoney(v, form.decimals)} ${unit}` : fmtMoney(v));
  const rateWord = gold ? `giá vàng (đ/${unit})` : 'tỷ giá';
  const setDenom = (i: number, count: number | null) => setForm({ ...form, denominations: form.denominations.map((d, k) => (k === i ? { ...d, count } : d)) });
  const setMember = (i: number, p: Partial<Member>) => setForm({ ...form, members: form.members.map((m, k) => (k === i ? { ...m, ...p } : m)) });

  async function save() {
    setBusy(true);
    try {
      const body = {
        count_date: form.count_date, count_time: form.count_time || null, account: form.account, currency: form.foreign ? form.currency : 'VND',
        rate: form.foreign ? form.rate : null,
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
    const what = gold ? 'vàng' : 'ngoại tệ';
    const kind = form.foreign
      ? diff < 0
        ? `phiếu thu ${money(-diff)} × ${fmtMoney(form.rate, 4)} = ${fmtMoney(-diffVnd)} đ (${what} thừa, Có 3381)`
        : `phiếu chi ${money(diff)} × ${fmtMoney(form.rate, 4)} = ${fmtMoney(diffVnd)} đ (${what} thiếu, Nợ 1381)`
      : diff < 0 ? `phiếu thu ${fmtMoney(-diff)} (tiền thừa, Có 3381)` : `phiếu chi ${fmtMoney(diff)} (tiền thiếu, Nợ 1381)`;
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
      setForm(blank(form.account, form.currency));
      await loadList();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<ListRow>[]>(() => {
    const amt = (r: ListRow, fc: number, vnd: number) => (r.currency !== 'VND' ? `${fmtMoney(fc, r.decimals)} ${r.unit ? `${r.unit} ${r.currency}` : r.currency}` : fmtMoney(vnd));
    return [
      { key: 'count_no', title: 'Số', width: 98 },
      { key: 'count_date', title: 'Ngày', width: 96, value: (r) => fmtDate(r.count_date) },
      { key: 'counted_amount', title: 'Thực tế', width: 120, align: 'right', value: (r) => r.counted_amount, render: (r) => amt(r, r.counted_fc, r.counted_amount) },
      {
        key: 'difference', title: 'Chênh lệch', width: 115, align: 'right', value: (r) => r.difference,
        render: (r) => {
          const d = r.currency !== 'VND' ? r.difference_fc : r.difference;
          return <span className={d ? 'text-err' : 'text-ok'}>{d > 0 ? `thiếu ${amt(r, d, d)}` : d < 0 ? `thừa ${amt(r, -d, -d)}` : 'khớp'}</span>;
        },
      },
      { key: 'voucher_no', title: 'Phiếu xử lý', width: 105 },
    ];
  }, []);

  const staleBook = !!form.id && form.stale;
  const pickAccount = (account: string) => {
    const foreign = isForeignAccount(account);
    setForm({ ...form, account, foreign, currency: foreign ? '' : 'VND', denom_currency: '', rate: null, rate_touched: false });
  };
  const pickCurrency = (currency: string) => setForm({ ...form, currency, denom_currency: '', rate: null, rate_touched: false });
  const fundBalance = (code: string) => form.currencies.find((c) => c.currency === code);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn" disabled={!canEdit} onClick={() => setForm(blank(form.account, form.foreign ? form.currency : ''))}><Plus size={14} /> Bảng kiểm kê mới</button>
        <button className="btn btn-primary" disabled={!canEdit || busy || locked || (form.foreign && !form.currency)} onClick={save}><Save size={14} /> Lưu</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!form.id} onClick={() => form.id && download(`/cash-counts/${form.id}/pdf`, `Kiem_ke_quy_${form.count_no}.pdf`).catch((e) => toast(errorText(e), 'error'))}>
          <FileText size={14} /> In bảng kiểm kê ({form.foreign ? '08b-TT' : '08a-TT'})</button>
        <button className="btn" disabled={!canEdit || !form.id || locked || diff === 0 || staleBook} onClick={settle}
          title={staleBook ? 'Sổ quỹ đã thay đổi — bấm Lưu để cập nhật số dư trước' : ''}><FilePlus2 size={14} /> Lập phiếu xử lý chênh lệch</button>
        <button className="btn" disabled={!canEdit || !form.id || locked} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <button className="btn" onClick={loadList}><RefreshCw size={14} /> Tải lại</button>
      </div>
      <div className="split-fill" style={{ flexDirection: 'row', gap: 10 }}>
        <div style={{ width: 550, flexShrink: 0, display: 'flex', flexDirection: 'column', minHeight: 0 }}>
          <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={form.id ?? undefined} onSelect={(r) => open(r.id)}
            storageKey="cash-counts" exportName="Kiem ke quy" emptyText="Chưa có bảng kiểm kê quỹ." />
        </div>
        <div className="card" style={{ flex: 1, minWidth: 0, overflow: 'auto', padding: 12 }}>
          <div className="card-title"><Scale size={16} /> {form.id ? `Bảng kiểm kê quỹ ${form.count_no}` : 'Bảng kiểm kê quỹ mới'}
            {form.foreign && form.currency && <span className="badge">{form.currency} · 08b-TT</span>}
            {form.voucher_no && <span className="muted small"> · chênh lệch đã ghi nhận ở{' '}
              <button type="button" className="link-btn" onClick={() => openVoucher(form.voucher_type, form.voucher_id)}>{form.voucher_no}</button></span>}
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '100px 150px 36px 80px 64px minmax(170px, 1fr)', gap: '8px 10px', alignItems: 'center', marginBottom: 10 }}>
            <label>Ngày kiểm kê</label><DateInput value={form.count_date} disabled={locked} onChange={(v) => setForm({ ...form, count_date: v ?? isoToday() })} />
            <label>Giờ</label><input className="inp" aria-label="Giờ kiểm kê" value={form.count_time} disabled={locked} placeholder="08:30" onChange={(e) => setForm({ ...form, count_time: e.target.value })} />
            <label>TK quỹ</label>
            <select aria-label="Tài khoản quỹ" className="inp" value={form.account} disabled={locked || !!form.id} onChange={(e) => pickAccount(e.target.value)}>
              {(cashAccounts.length ? cashAccounts : [{ code: '1111', name: 'Tiền Việt Nam' }]).map((a) => <option key={a.code} value={a.code}>{a.code} — {a.name}</option>)}
            </select>
            {form.foreign && <>
              <label>{gold ? 'Loại vàng' : 'Loại tiền'}</label>
              <select aria-label="Loại tiền" className="inp" style={{ gridColumn: 'span 3' }} value={form.currency} disabled={locked || !!form.id} onChange={(e) => pickCurrency(e.target.value)}>
                {!form.currency && <option value="">…</option>}
                {choices.map((c) => {
                  const b = fundBalance(c.code);
                  return <option key={c.code} value={c.code}>{c.code} — {c.name}{b ? ` (quỹ còn ${fmtMoney(b.fc, c.decimals)}${c.unit ? ` ${c.unit}` : ''})` : ''}</option>;
                })}
              </select>
            </>}
          </div>
          {gold && form.id == null && choices.length === 0 && <div className="check-strip warn"><AlertTriangle size={14} /> Chưa khai báo loại vàng tiền tệ — thêm ở Danh mục › Tiền tệ và tỷ giá.</div>}
          {form.drafts > 0 && <div className="check-strip warn"><AlertTriangle size={14} /> Còn {form.drafts} chứng từ {gold ? `vàng ${cur}` : form.foreign ? `ngoại tệ ${cur}` : 'tiền mặt'} chưa ghi sổ đến ngày kiểm kê — số dư sổ quỹ chưa tính các chứng từ này.</div>}
          {staleBook && <div className="check-strip warn"><AlertTriangle size={14} /> Sổ quỹ đến ngày kiểm kê nay là{' '}
            {form.foreign ? `${money(form.current_book_fc ?? 0)} / ${fmtMoney(form.current_book)} đ` : fmtMoney(form.current_book)}
            {' '}(lúc lập bảng: {form.foreign ? `${money(form.book_fc)} / ${fmtMoney(form.book_balance)} đ` : fmtMoney(form.book_balance)}) — bấm Lưu để cập nhật.</div>}

          <div style={{ display: 'flex', gap: 16, flexWrap: 'wrap', alignItems: 'flex-start' }}>
            <div style={{ flex: '1 1 380px', minWidth: 340 }}>
              <div className="section-title">{gold ? 'Số kiểm kê thực tế theo từng loại (khối lượng một miếng / nhẫn)' : 'Số kiểm kê thực tế theo mệnh giá'}</div>
              <table className="plain-table">
                <thead><tr><th>{gold ? 'Loại' : 'Mệnh giá'}</th><th className="r" style={{ width: 120 }}>{gold ? 'Số cái' : 'Số tờ'}</th>
                  <th className="r" style={{ width: 150 }}>{gold ? `Khối lượng (${unit})` : `Số tiền${form.foreign ? ` (${cur})` : ''}`}</th></tr></thead>
                <tbody>
                  {form.denominations.map((d, i) => (
                    <tr key={d.value}>
                      <td>{gold ? `${fmtMoney(d.value, form.decimals)} ${unit} / cái` : form.foreign ? `${fmtMoney(d.value, form.decimals)} ${cur}` : `${fmtMoney(d.value)} đ`}</td>
                      <td><MoneyInput value={d.count} decimals={0} disabled={locked} onChange={(v) => setDenom(i, v)}
                        ariaLabel={`${gold ? 'Số cái loại' : 'Số tờ mệnh giá'} ${fmtMoney(d.value, form.decimals)}`} /></td>
                      <td className="r">{d.count ? fmtMoney(form.foreign ? round2(d.value * d.count) : d.value * d.count, form.decimals) : ''}</td>
                    </tr>
                  ))}
                  {form.foreign && form.denominations.length === 0 && form.currency && (
                    <tr><td colSpan={3} className="muted small">{gold ? `Chưa có loại sẵn cho đơn vị ${unit} — thêm khối lượng từng loại ở dòng dưới.`
                      : `Chưa có mệnh giá sẵn cho ${cur} — thêm từng mệnh giá ở dòng dưới.`}</td></tr>
                  )}
                  {!locked && (
                    <tr>
                      <td colSpan={2}>
                        <span className="row-inline" style={{ gap: 6 }}>
                          <span style={{ width: 110 }}><MoneyInput value={newValue} decimals={form.foreign ? Math.min(form.decimals, 2) : 0} placeholder={gold ? 'Khối lượng khác' : 'Mệnh giá khác'} ariaLabel={gold ? 'Khối lượng khác' : 'Mệnh giá khác'} onChange={setNewValue} /></span>
                          <button className="btn btn-sm" disabled={!newValue || newValue <= 0 || form.denominations.some((d) => d.value === newValue)}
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
              {form.foreign ? (
                <table className="plain-table">
                  <thead><tr><th /><th className="r">{gold ? 'Khối lượng' : 'Nguyên tệ'}</th><th className="r">Quy ra VNĐ</th></tr></thead>
                  <tbody>
                    <tr><td>I. Số dư theo sổ quỹ (TK {form.account})</td><td className="r b">{money(form.book_fc)}</td><td className="r b">{fmtMoney(form.book_balance)}</td></tr>
                    <tr><td>II. Số kiểm kê thực tế</td><td className="r b">{money(counted)}</td><td className="r b">{fmtMoney(countedVnd)}</td></tr>
                    <tr className="b"><td>III. Chênh lệch (I − II)</td>
                      <td className={'r ' + (diff ? 'text-err' : 'text-ok')}>{diff > 0 ? `thiếu ${money(diff)}` : diff < 0 ? `thừa ${money(-diff)}` : 'khớp sổ'}</td>
                      <td className={'r ' + (diff ? 'text-err' : 'text-ok')}>{diff ? fmtMoney(Math.abs(diffVnd)) : ''}</td></tr>
                  </tbody>
                </table>
              ) : (
                <table className="plain-table">
                  <tbody>
                    <tr><td>I. Số dư theo sổ quỹ (TK {form.account})</td><td className="r b">{fmtMoney(form.book_balance)}</td></tr>
                    <tr><td>II. Số kiểm kê thực tế</td><td className="r b">{fmtMoney(counted)}</td></tr>
                    <tr className="b"><td>III. Chênh lệch (I − II)</td>
                      <td className={'r ' + (diff ? 'text-err' : 'text-ok')}>{diff > 0 ? `thiếu ${fmtMoney(diff)}` : diff < 0 ? `thừa ${fmtMoney(-diff)}` : 'khớp sổ'}</td></tr>
                  </tbody>
                </table>
              )}
              {form.foreign && (
                <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', marginTop: 6 }}>
                  <label title={`${gold ? 'Giá vàng' : 'Tỷ giá'} đổi phần chênh lệch ra VNĐ — cũng là ${rateWord} của phiếu xử lý chênh lệch`}>
                    {gold ? `Giá quy đổi chênh lệch (đ/${unit})` : 'Tỷ giá quy đổi chênh lệch'}</label>
                  <span style={{ width: 120 }}><MoneyInput value={form.rate} decimals={4} disabled={locked} onChange={(v) => setForm({ ...form, rate: v, rate_touched: true })}
                    ariaLabel={gold ? `Giá quy đổi chênh lệch (đ/${unit})` : 'Tỷ giá quy đổi chênh lệch'} /></span>
                  <span className="muted small">
                    {form.book_rate != null && <>ghi sổ bình quân{' '}
                      <button type="button" className="link-btn" disabled={locked} onClick={() => setForm({ ...form, rate: form.book_rate, rate_touched: true })}>{fmtMoney(form.book_rate, 4)}</button></>}
                    {form.book_rate != null && form.day_rate != null && ' · '}
                    {form.day_rate != null && <>{gold ? 'giá vàng danh mục' : 'tỷ giá danh mục'}{' '}
                      <button type="button" className="link-btn" disabled={locked} onClick={() => setForm({ ...form, rate: form.day_rate, rate_touched: true })}>{fmtMoney(form.day_rate, 4)}</button></>}
                  </span>
                </div>
              )}
              <div className="section-title" style={{ marginTop: 10 }}>Ban kiểm kê</div>
              <table className="plain-table">
                <thead><tr><th>Họ tên</th><th style={{ width: 110 }}>Chức vụ</th><th style={{ width: 110 }}>Đại diện</th></tr></thead>
                <tbody>
                  {form.members.map((m, i) => (
                    <tr key={i}>
                      <td><input className="inp" aria-label={`Họ tên thành viên ${i + 1}`} value={m.name} disabled={locked} onChange={(e) => setMember(i, { name: e.target.value })} /></td>
                      <td><input className="inp" aria-label={`Chức vụ thành viên ${i + 1}`} value={m.position} disabled={locked} onChange={(e) => setMember(i, { position: e.target.value })} /></td>
                      <td><input className="inp" aria-label={`Đại diện (bên) thành viên ${i + 1}`} value={m.represent} disabled={locked} onChange={(e) => setMember(i, { represent: e.target.value })} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {!locked && form.members.length < 10 && (
                <button className="btn btn-sm" style={{ marginTop: 4 }} onClick={() => setForm({ ...form, members: [...form.members, { name: '', position: '', represent: '' }] })}>
                  <Plus size={12} /> Thêm người</button>
              )}
              <div className="section-title" style={{ marginTop: 10 }}>Lý do thừa / thiếu</div>
              <textarea className="inp" rows={2} style={{ width: '100%' }} aria-label="Lý do thừa / thiếu" value={form.reason} disabled={locked} onChange={(e) => setForm({ ...form, reason: e.target.value })} />
              <div className="section-title" style={{ marginTop: 6 }}>Kết luận sau khi kiểm kê</div>
              <textarea className="inp" rows={2} style={{ width: '100%' }} aria-label="Kết luận sau khi kiểm kê" value={form.conclusion} disabled={locked} onChange={(e) => setForm({ ...form, conclusion: e.target.value })} />
              <div className="muted small" style={{ marginTop: 6 }}>
                {gold
                  ? <>Quỹ vàng tiền tệ: mỗi bảng kiểm kê một loại vàng (khai ở Danh mục › Tiền tệ và tỷ giá, kèm giá vàng theo ngày). Đếm số miếng / nhẫn theo
                    khối lượng một cái; chênh lệch quy ra VNĐ theo giá quy đổi (mặc định giá ghi sổ bình quân của quỹ); phiếu xử lý ghi khối lượng {cur}:
                    thừa ghi Có 3381, thiếu ghi Nợ 1381.</>
                  : form.foreign
                  ? <>Quỹ ngoại tệ: mỗi bảng kiểm kê một loại tiền. Chênh lệch quy ra VNĐ theo tỷ giá quy đổi (mặc định tỷ giá ghi sổ bình quân của quỹ);
                    phiếu xử lý lập bằng {cur}: thừa ghi Có 3381, thiếu ghi Nợ 1381. Hai TK chờ xử lý này không đánh giá lại tỷ giá cuối kỳ.</>
                  : <>Chênh lệch chưa rõ nguyên nhân: tiền thừa lập phiếu thu ghi Có 3381, tiền thiếu lập phiếu chi ghi Nợ 1381; khi có quyết định xử lý thì hạch toán
                    tiếp từ 3381 / 1381 bằng phiếu kế toán.</>}
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
