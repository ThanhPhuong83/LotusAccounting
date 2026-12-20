import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, FilePlus2, FileText, Landmark, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput, MoneyInput } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from './CashScreens';

// ================================================================ Xác nhận số dư tiền gửi ngân hàng (VNĐ, ngoại tệ, vàng gửi ngân hàng TK 1123)

type BankInfo = {
  id: number; code: string; account_no: string; bank_name: string; gl_account: string; currency: string; currency_name: string;
  decimals: number; kind: 'vnd' | 'currency' | 'gold'; unit: string | null; shared_with: number;
};
type ListRow = {
  id: number; confirm_no: string; confirm_date: string; bank_code: string; account_no: string; bank_name: string; account: string; currency: string;
  decimals: number; unit: string | null; book_balance: number; confirmed_amount: number; difference: number; book_fc: number; confirmed_fc: number;
  difference_fc: number; reference: string | null; voucher_id: number | null; voucher_no: string | null; voucher_type: string | null;
};
type Book = { bank: BankInfo; balance: number; balance_fc: number; book_rate: number | null; day_rate: number | null; drafts: number };
type Detail = {
  id: number; confirm_no: string; confirm_date: string; bank: BankInfo; reference: string | null; reason: string | null; conclusion: string | null;
  book_fc: number; book_balance: number; confirmed_fc: number; confirmed_amount: number; rate: number | null; book_rate: number | null; day_rate: number | null;
  voucher_id: number | null; voucher_no: string | null; voucher_type: string | null; current_book: number; current_book_fc: number; stale: boolean; drafts: number;
};
type Form = {
  id: number | null; confirm_no: string | null; confirm_date: string; bank_account_id: number | null; bank: BankInfo | null;
  reference: string; reason: string; conclusion: string; confirmed: number | null;
  book_balance: number; book_fc: number; book_rate: number | null; day_rate: number | null; rate: number | null; rate_touched: boolean;
  stale: boolean; current_book: number | null; current_book_fc: number | null; drafts: number;
  voucher_id: number | null; voucher_no: string | null; voucher_type: string | null;
};

function blank(bankId: number | null = null): Form {
  return {
    id: null, confirm_no: null, confirm_date: isoToday(), bank_account_id: bankId, bank: null, reference: '', reason: '', conclusion: '', confirmed: null,
    book_balance: 0, book_fc: 0, book_rate: null, day_rate: null, rate: null, rate_touched: false, stale: false, current_book: null, current_book_fc: null,
    drafts: 0, voucher_id: null, voucher_no: null, voucher_type: null,
  };
}

const round2 = (v: number) => Math.round(v * 100) / 100;
const roundVnd = (v: number) => Math.sign(v) * Math.round(Math.abs(v));

export function BankConfirmScreen() {
  const banks = useCatalog('bank-accounts');
  const activeBanks = useMemo(() => banks.filter((b) => b.is_active), [banks]);
  const [rows, setRows] = useState<ListRow[]>([]);
  const [form, setForm] = useState<Form>(blank());
  const [busy, setBusy] = useState(false);
  const canEdit = can('voucher.edit');
  const canPost = can('voucher.post');
  const locked = !!form.voucher_id;
  const b = form.bank;
  const foreign = !!b && b.currency !== 'VND';
  const gold = b?.kind === 'gold';
  const unit = gold ? b?.unit ?? '' : b?.currency ?? '';

  async function loadList() {
    try { setRows(await get<ListRow[]>('/bank-confirmations')); } catch (e) { toast(errorText(e), 'error'); }
  }
  useEffect(() => { loadList(); }, []);
  // Bảng mới: mặc định tài khoản ngân hàng đầu tiên (ưu tiên tài khoản gửi vàng / ngoại tệ).
  useEffect(() => {
    if (form.id || form.bank_account_id || activeBanks.length === 0) return;
    const first = [...activeBanks].sort((x, y) => Number(x.currency === 'VND') - Number(y.currency === 'VND'))[0];
    setForm((f) => (f.id || f.bank_account_id ? f : { ...f, bank_account_id: first.id }));
  }, [activeBanks, form.id, form.bank_account_id]);

  // Bảng mới: số dư sổ theo tài khoản ngân hàng + ngày.
  useEffect(() => {
    if (form.id || !form.bank_account_id) return;
    let stop = false;
    get<Book>(`/bank-confirmations/book?bankAccountId=${form.bank_account_id}&date=${form.confirm_date}`).then((r) => {
      if (stop) return;
      setForm((f) => {
        if (f.id || f.bank_account_id !== r.bank.id) return f;
        const same = f.bank?.id === r.bank.id;
        return {
          ...f, bank: r.bank, book_balance: r.balance, book_fc: r.balance_fc, book_rate: r.book_rate, day_rate: r.day_rate, drafts: r.drafts,
          rate: f.rate_touched && same ? f.rate : r.bank.currency !== 'VND' ? r.book_rate ?? r.day_rate : null, rate_touched: f.rate_touched && same,
          confirmed: same ? f.confirmed : null,
        };
      });
    }, (e) => { if (!stop) toast(errorText(e), 'error'); });
    return () => { stop = true; };
  }, [form.id, form.bank_account_id, form.confirm_date]);

  async function open(id: number) {
    try {
      const d = await get<Detail>(`/bank-confirmations/${id}`);
      const fc = d.bank.currency !== 'VND';
      setForm({
        id: d.id, confirm_no: d.confirm_no, confirm_date: d.confirm_date.slice(0, 10), bank_account_id: d.bank.id, bank: d.bank, reference: d.reference ?? '',
        reason: d.reason ?? '', conclusion: d.conclusion ?? '', confirmed: fc ? d.confirmed_fc : d.confirmed_amount,
        book_balance: d.book_balance, book_fc: d.book_fc, book_rate: d.book_rate, day_rate: d.day_rate, rate: d.rate, rate_touched: true,
        stale: d.stale, current_book: d.current_book, current_book_fc: d.current_book_fc, drafts: d.drafts,
        voucher_id: d.voucher_id, voucher_no: d.voucher_no, voucher_type: d.voucher_type,
      });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  // VND: III = I − II. Ngoại tệ / vàng: chênh lệch nguyên tệ / khối lượng quy VNĐ theo tỷ giá quy đổi; VNĐ theo ngân hàng = VNĐ sổ − VNĐ chênh lệch.
  const confirmed = form.confirmed ?? 0;
  const diffFc = foreign ? round2(form.book_fc - confirmed) : 0;
  const diffVnd = foreign ? roundVnd(diffFc * (form.rate ?? 0)) : form.book_balance - confirmed;
  const confirmedVnd = foreign ? form.book_balance - diffVnd : confirmed;
  const diff = foreign ? diffFc : diffVnd;
  const qty = (v: number) => (foreign ? `${fmtMoney(v, b?.decimals ?? 2)} ${unit}` : fmtMoney(v));
  const staleBook = !!form.id && form.stale;

  async function save() {
    if (!form.bank_account_id) return;
    setBusy(true);
    try {
      const body = {
        confirm_date: form.confirm_date, bank_account_id: form.bank_account_id, confirmed: form.confirmed ?? 0, rate: foreign ? form.rate : null,
        reference: form.reference || null, reason: form.reason || null, conclusion: form.conclusion || null,
      };
      const r = form.id ? await put<{ id: number }>(`/bank-confirmations/${form.id}`, body) : await post<{ id: number; confirm_no: string }>('/bank-confirmations', body);
      toast(form.id ? 'Đã lưu.' : `Đã lập bảng xác nhận ${(r as { confirm_no?: string }).confirm_no ?? ''}.`);
      await loadList();
      await open(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function settle() {
    if (!form.id || !b) return;
    const amount = foreign ? `${qty(Math.abs(diff))} × ${fmtMoney(form.rate, 4)} = ${fmtMoney(Math.abs(diffVnd))} đ` : `${fmtMoney(Math.abs(diff))} đ`;
    const text = diff > 0
      ? `Lập giấy báo nợ ${amount} (sổ lớn hơn ngân hàng: Nợ 1388 / Có ${b.gl_account})?`
      : `Lập giấy báo có ${amount} (sổ nhỏ hơn ngân hàng: Nợ ${b.gl_account} / Có 3388)?`;
    if (!(await confirmDialog(text, { okText: 'Lập chứng từ' }))) return;
    try {
      const r = await post<{ voucher_no: string }>(`/bank-confirmations/${form.id}/settle`, { post: canPost });
      toast(`Đã lập ${r.voucher_no}.`);
      await loadList();
      await open(form.id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove() {
    if (!form.id || !(await confirmDialog(`Xoá bảng xác nhận ${form.confirm_no}?`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/bank-confirmations/${form.id}`);
      toast('Đã xoá.');
      setForm(blank(form.bank_account_id));
      await loadList();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<ListRow>[]>(() => {
    const amt = (r: ListRow, fc: number, vnd: number) => (r.currency !== 'VND' ? `${fmtMoney(fc, r.decimals)} ${r.unit ?? r.currency}` : fmtMoney(vnd));
    return [
      { key: 'confirm_no', title: 'Số', width: 106 },
      { key: 'confirm_date', title: 'Ngày', width: 88, value: (r) => fmtDate(r.confirm_date) },
      { key: 'bank_code', title: 'Tài khoản', width: 94, value: (r) => `${r.bank_code} · ${r.currency}` },
      { key: 'confirmed_amount', title: 'Ngân hàng', width: 110, align: 'right', value: (r) => r.confirmed_amount, render: (r) => amt(r, r.confirmed_fc, r.confirmed_amount) },
      {
        key: 'difference', title: 'Chênh lệch', width: 128, align: 'right', value: (r) => r.difference,
        render: (r) => {
          const d = r.currency !== 'VND' ? r.difference_fc : r.difference;
          return <span className={d ? 'text-err' : 'text-ok'}>{d > 0 ? `sổ hơn ${amt(r, d, d)}` : d < 0 ? `sổ kém ${amt(r, -d, -d)}` : 'khớp'}</span>;
        },
      },
      { key: 'voucher_no', title: 'Chứng từ', width: 106 },
    ];
  }, []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn" disabled={!canEdit} onClick={() => setForm(blank(form.bank_account_id))}><Plus size={14} /> Bảng xác nhận mới</button>
        <button className="btn btn-primary" disabled={!canEdit || busy || locked || !form.bank || form.confirmed == null} onClick={save}><Save size={14} /> Lưu</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!form.id} onClick={() => form.id && download(`/bank-confirmations/${form.id}/pdf`, `Xac_nhan_so_du_${form.confirm_no}.pdf`).catch((e) => toast(errorText(e), 'error'))}>
          <FileText size={14} /> In bảng đối chiếu</button>
        <button className="btn" disabled={!canEdit || !form.id || locked || diff === 0 || staleBook} onClick={settle}
          title={staleBook ? 'Sổ tiền gửi đã thay đổi — bấm Lưu để cập nhật số dư trước' : ''}><FilePlus2 size={14} /> Lập chứng từ xử lý chênh lệch</button>
        <button className="btn" disabled={!canEdit || !form.id || locked} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <button className="btn" onClick={loadList}><RefreshCw size={14} /> Tải lại</button>
      </div>
      <div className="split-fill" style={{ flexDirection: 'row', gap: 10 }}>
        <div style={{ width: 654, flexShrink: 0, display: 'flex', flexDirection: 'column', minHeight: 0 }}>
          <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={form.id ?? undefined} onSelect={(r) => open(r.id)}
            storageKey="bank-confirmations" exportName="Xac nhan so du ngan hang" emptyText="Chưa có bảng xác nhận số dư." />
        </div>
        <div className="card" style={{ flex: 1, minWidth: 0, overflow: 'auto', padding: 12 }}>
          <div className="card-title"><Landmark size={16} /> {form.id ? `Xác nhận số dư ${form.confirm_no}` : 'Xác nhận số dư mới'}
            {b && b.currency !== 'VND' && <span className="badge">{gold ? `vàng ${b.currency} · ${unit}` : b.currency}</span>}
            {form.voucher_no && <span className="muted small"> · chênh lệch đã ghi ở{' '}
              <button type="button" className="link-btn" onClick={() => openVoucher(form.voucher_type, form.voucher_id)}>{form.voucher_no}</button></span>}
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '104px 140px 96px minmax(0, 1fr)', gap: '8px 10px', alignItems: 'center', marginBottom: 10 }}>
            <label>Ngày xác nhận</label><DateInput value={form.confirm_date} disabled={locked} onChange={(v) => setForm({ ...form, confirm_date: v ?? isoToday() })} />
            <label>Tài khoản NH</label>
            <select aria-label="Tài khoản ngân hàng" className="inp" style={{ minWidth: 0, width: '100%' }} value={form.bank_account_id ?? ''} disabled={locked || !!form.id}
              onChange={(e) => setForm({ ...form, bank_account_id: Number(e.target.value) || null, bank: null, rate: null, rate_touched: false, confirmed: null })}>
              {activeBanks.length === 0 && <option value="">(chưa khai báo tài khoản ngân hàng)</option>}
              {activeBanks.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.account_no} · TK {x.gl_account} · {x.currency}</option>)}
            </select>
            <label>Căn cứ</label>
            <input className="inp" style={{ gridColumn: 'span 3', minWidth: 0 }} value={form.reference} disabled={locked} placeholder="Số thư xác nhận / sao kê của ngân hàng"
              onChange={(e) => setForm({ ...form, reference: e.target.value })} />
          </div>
          {b && <div className="muted small" style={{ marginBottom: 6 }}>{b.bank_name} · TK {b.gl_account} ·{' '}
            {gold ? `vàng tiền tệ ${b.currency_name} (${b.currency}), tính theo ${unit}` : foreign ? `${b.currency_name} (${b.currency})` : 'VNĐ'}</div>}
          {b && b.shared_with > 0 && <div className="check-strip warn"><AlertTriangle size={14} /> TK {b.gl_account} dùng chung cho {b.shared_with + 1} tài khoản ngân hàng —
            số dư sổ là tổng của TK; nên mở TK chi tiết riêng cho từng tài khoản.</div>}
          {form.drafts > 0 && <div className="check-strip warn"><AlertTriangle size={14} /> Còn {form.drafts} chứng từ trên TK {b?.gl_account} chưa ghi sổ đến ngày xác nhận — số dư sổ chưa tính các chứng từ này.</div>}
          {staleBook && <div className="check-strip warn"><AlertTriangle size={14} /> Sổ đến ngày xác nhận nay là{' '}
            {foreign ? `${qty(form.current_book_fc ?? 0)} / ${fmtMoney(form.current_book)} đ` : fmtMoney(form.current_book)}
            {' '}(lúc lập bảng: {foreign ? `${qty(form.book_fc)} / ${fmtMoney(form.book_balance)} đ` : fmtMoney(form.book_balance)}) — bấm Lưu để cập nhật.</div>}

          {b && (
            <table className="plain-table" style={{ maxWidth: 760 }}>
              <thead><tr><th /><th className="r" style={{ width: 170 }}>{foreign ? (gold ? `Khối lượng (${unit})` : `Nguyên tệ (${b.currency})`) : 'Số tiền (VNĐ)'}</th>
                {foreign && <th className="r" style={{ width: 150 }}>Quy ra VNĐ</th>}</tr></thead>
              <tbody>
                <tr><td>I. Số dư theo sổ kế toán</td><td className="r b">{qty(foreign ? form.book_fc : form.book_balance)}</td>{foreign && <td className="r b">{fmtMoney(form.book_balance)}</td>}</tr>
                <tr><td>II. Số dư theo xác nhận của ngân hàng</td>
                  <td className="r"><MoneyInput value={form.confirmed} decimals={foreign ? Math.min(b.decimals, 2) : 0} disabled={locked}
                    placeholder={gold ? `số ${unit} ngân hàng xác nhận` : 'số ngân hàng xác nhận'} onChange={(v) => setForm({ ...form, confirmed: v })} /></td>
                  {foreign && <td className="r b">{form.confirmed == null ? '' : fmtMoney(confirmedVnd)}</td>}</tr>
                <tr className="b"><td>III. Chênh lệch (I − II)</td>
                  <td className={'r ' + (diff ? 'text-err' : 'text-ok')}>{form.confirmed == null ? '' : diff > 0 ? `sổ hơn ${qty(diff)}` : diff < 0 ? `sổ kém ${qty(-diff)}` : 'khớp'}</td>
                  {foreign && <td className={'r ' + (diff ? 'text-err' : 'text-ok')}>{form.confirmed != null && diff ? fmtMoney(Math.abs(diffVnd)) : ''}</td>}</tr>
              </tbody>
            </table>
          )}
          {foreign && (
            <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', marginTop: 6 }}>
              <label>{gold ? `Giá quy đổi chênh lệch (đ/${unit})` : 'Tỷ giá quy đổi chênh lệch'}</label>
              <span style={{ width: 130 }}><MoneyInput value={form.rate} decimals={4} disabled={locked} onChange={(v) => setForm({ ...form, rate: v, rate_touched: true })} /></span>
              <span className="muted small">
                {form.book_rate != null && <>ghi sổ bình quân{' '}
                  <button type="button" className="link-btn" disabled={locked} onClick={() => setForm({ ...form, rate: form.book_rate, rate_touched: true })}>{fmtMoney(form.book_rate, 4)}</button></>}
                {form.book_rate != null && form.day_rate != null && ' · '}
                {form.day_rate != null && <>{gold ? 'giá vàng danh mục' : 'tỷ giá danh mục'}{' '}
                  <button type="button" className="link-btn" disabled={locked} onClick={() => setForm({ ...form, rate: form.day_rate, rate_touched: true })}>{fmtMoney(form.day_rate, 4)}</button></>}
              </span>
            </div>
          )}
          <div className="section-title" style={{ marginTop: 12 }}>Lý do chênh lệch</div>
          <textarea aria-label="Lý do chênh lệch" className="inp" rows={2} style={{ width: '100%' }} value={form.reason} disabled={locked} onChange={(e) => setForm({ ...form, reason: e.target.value })} />
          <div className="section-title" style={{ marginTop: 6 }}>Kết luận</div>
          <textarea aria-label="Kết luận" className="inp" rows={2} style={{ width: '100%' }} value={form.conclusion} disabled={locked} onChange={(e) => setForm({ ...form, conclusion: e.target.value })} />
          <div className="muted small" style={{ marginTop: 6 }}>
            Đối chiếu số dư sổ với thư xác nhận / sao kê của ngân hàng (cuối tháng, cuối năm, khi kiểm toán). Chênh lệch chưa rõ nguyên nhân ghi theo số của ngân
            hàng: sổ lớn hơn lập giấy báo nợ ghi Nợ 1388, sổ nhỏ hơn lập giấy báo có ghi Có 3388; tìm ra nguyên nhân thì hạch toán tiếp từ 1388 / 3388.
            {foreign && <> {gold ? 'Vàng gửi ngân hàng (TK 1123)' : 'Tiền gửi ngoại tệ'} so theo {gold ? 'khối lượng' : 'nguyên tệ'}; chứng từ xử lý ghi
              bằng {b?.currency} theo {gold ? 'giá' : 'tỷ giá'} quy đổi (mặc định ghi sổ bình quân).</>}
          </div>
        </div>
      </div>
    </div>
  );
}
