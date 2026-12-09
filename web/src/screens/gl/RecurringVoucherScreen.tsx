import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CalendarClock, Copy, FilePlus2, Pencil, Plus, RefreshCw, SkipForward, Trash2, Zap } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Chứng từ định kỳ

type Tpl = {
  id: number; name: string; voucher_type: string; partner: string | null; description: string | null; frequency: string; day_of_month: number;
  start_date: string; end_date: string | null; auto_post: boolean; is_active: boolean; amount: number; currency: string; rate_mode: string; lines: number; due: number;
  last_period: string | null; next_date: string | null; auto_generate: boolean; auto_error: string | null; auto_error_at: string | null;
};
type Due = { template_id: number; name: string; voucher_type: string; period: string; period_label: string; date: string; amount: number; auto_post: boolean; currency: string };
type Line = { debit_account: string | null; credit_account: string | null; amount: number | null; description: string; partner_id: number | null; job_id: number | null };
/** Dòng hàng của mẫu hoá đơn bán / mua định kỳ. */
type ItemLine = {
  item_id: number | null; warehouse_id: number | null; description: string; quantity: number | null; unit_price: number | null; discount_rate: number | null;
  vat_rate: number | null; account: string | null; job_id: number | null;
};
type Edit = {
  id: number | null; name: string; voucher_type: string; partner_id: number | null; contact_person: string; description: string; header_account: string | null;
  bank_account_id: number | null; frequency: string; day_of_month: number; start_date: string; end_date: string | null; auto_post: boolean; is_active: boolean;
  auto_generate: boolean; currency: string; rate_mode: string; fixed_rate: number | null; lines: Line[]; items: ItemLine[];
};
type GenResult = { template_id: number; period: string; period_label: string | null; ok: boolean; message: string; voucher_no: string | null };
type Run = {
  period: string; run_date: string; skipped: boolean; auto: boolean; voucher_id: number | null; voucher_no: string | null; status: string | null; total_amount: number | null;
  total_amount_vnd: number | null; exchange_rate: number | null; currency: string | null;
};

const TYPE: Record<string, string> = {
  PT: 'Phiếu thu', PC: 'Phiếu chi', BC: 'Giấy báo có', BN: 'Giấy báo nợ', PK: 'Phiếu kế toán', HD: 'Hoá đơn bán hàng', MH: 'Hoá đơn mua hàng',
};
const isTrade = (t: string) => t === 'HD' || t === 'MH';
const VAT_OPTS: ComboOption[] = [{ value: '10', label: '10%' }, { value: '8', label: '8%' }, { value: '5', label: '5%' }, { value: '0', label: '0%' }];
const blankItem = (): ItemLine => ({ item_id: null, warehouse_id: null, description: '', quantity: 1, unit_price: null, discount_rate: null, vat_rate: null, account: null, job_id: null });
/** Tiền dòng hàng sau chiết khấu, cộng thuế GTGT (ước tính theo mẫu). */
const itemTotal = (l: ItemLine) => {
  const net = (l.quantity ?? 0) * (l.unit_price ?? 0) * (1 - (l.discount_rate ?? 0) / 100);
  return Math.round((net * (1 + (l.vat_rate ?? 0) / 100)) * 100) / 100;
};
const FREQ: Record<string, string> = { monthly: 'Hàng tháng', quarterly: 'Hàng quý', yearly: 'Hàng năm' };
const dueKey = (d: { template_id: number; period: string }) => `${d.template_id}|${d.period}`;
/** Cách lấy tỷ giá mỗi kỳ của mẫu ngoại tệ ("book" chỉ cho phiếu chi / giấy báo nợ — chi ra từ quỹ, tài khoản ngoại tệ). */
const RATE: Record<string, string> = { day: 'Tỷ giá danh mục ngày lập', book: 'Tỷ giá ghi sổ bình quân của quỹ / TK', fixed: 'Tỷ giá cố định' };
const RATE_HINT: Record<string, string> = {
  day: 'tỷ giá danh mục gần nhất đến ngày lập', book: 'tỷ giá ghi sổ bình quân của quỹ / tài khoản (hết số dư thì theo danh mục)', fixed: 'tỷ giá cố định của mẫu',
};
const defaultRateMode = (type: string) => (type === 'PC' || type === 'BN' ? 'book' : 'day');
/** Số tiền kèm loại tiền: VND không số lẻ, ngoại tệ 2 số lẻ. */
const money = (v: number, cur: string) => (cur === 'VND' ? fmtMoney(v) : `${fmtMoney(v, 2)} ${cur}`);
function sumByCurrency(items: { amount: number; currency: string }[]) {
  const m = new Map<string, number>();
  for (const x of items) m.set(x.currency, (m.get(x.currency) ?? 0) + x.amount);
  return [...m.entries()].sort(([a], [b]) => (a === 'VND' ? -1 : b === 'VND' ? 1 : a.localeCompare(b))).map(([c, v]) => money(v, c)).join(' + ');
}

function blank(): Edit {
  const t = new Date();
  return {
    id: null, name: '', voucher_type: 'PK', partner_id: null, contact_person: '', description: '{ky}', header_account: null, bank_account_id: null,
    frequency: 'monthly', day_of_month: 0, start_date: new Date(t.getFullYear(), t.getMonth(), 1).toISOString().slice(0, 10), end_date: null, auto_post: true, is_active: true, auto_generate: true,
    currency: 'VND', rate_mode: 'day', fixed_rate: null,
    lines: [{ debit_account: null, credit_account: null, amount: null, description: '', partner_id: null, job_id: null }], items: [blankItem()],
  };
}

export function RecurringVoucherScreen() {
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const banks = useCatalog('bank-accounts');
  const jobs = useCatalog('jobs');
  const currencies = useCatalog('currencies');
  const itemsCat = useCatalog('items');
  const warehouses = useCatalog('warehouses');
  const itemOpts = useMemo<ComboOption[]>(() => itemsCat.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name })), [itemsCat]);
  const whOpts = useMemo<ComboOption[]>(() => warehouses.filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name })), [warehouses]);
  const curOpts = useMemo(() => currencies.filter((c) => c.kind !== 'gold'), [currencies]);
  const accOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_detail && a.is_active).map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const cashOpts = useMemo(() => accOpts.filter((a) => a.value.startsWith('111')), [accOpts]);
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const bankOpts = useMemo<ComboOption[]>(() => banks.map((b) => ({ value: String(b.id), code: b.code, label: `${b.account_no} — ${b.bank_name}` })), [banks]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);

  const [tpls, setTpls] = useState<Tpl[]>([]);
  const [due, setDue] = useState<Due[]>([]);
  const [picked, setPicked] = useState<Set<string>>(new Set());
  const [sel, setSel] = useState<number | null>(null);
  const [runs, setRuns] = useState<Run[]>([]);
  const [edit, setEdit] = useState<Edit | null>(null);
  const [fromNo, setFromNo] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const canEdit = can('voucher.edit');

  async function load() {
    try {
      const [t, d] = await Promise.all([get<Tpl[]>('/voucher-templates'), get<Due[]>('/voucher-templates/due')]);
      setTpls(t);
      setDue(d);
      setPicked(new Set(d.map(dueKey)));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  useEffect(() => { load(); }, []);
  useEffect(() => {
    if (!sel) { setRuns([]); return; }
    get<{ runs: Run[] }>(`/voucher-templates/${sel}`).then((d) => setRuns(d.runs), () => setRuns([]));
  }, [sel, tpls]);

  async function openEdit(id: number) {
    try {
      const d = await get<Edit & { start_date: string; end_date: string | null; lines: Line[] }>(`/voucher-templates/${id}`);
      setEdit({ ...d, contact_person: d.contact_person ?? '', description: d.description ?? '', start_date: d.start_date.slice(0, 10), end_date: d.end_date?.slice(0, 10) ?? null,
        lines: d.lines.length ? d.lines.map((l) => ({ ...l, description: l.description ?? '' })) : blank().lines,
        items: d.items?.length ? d.items.map((l) => ({ ...l, description: l.description ?? '' })) : [blankItem()] });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function save() {
    if (!edit) return;
    setBusy(true);
    try {
      const trade = isTrade(edit.voucher_type);
      const body = {
        ...edit,
        lines: trade ? [] : edit.lines.filter((l) => l.amount).map((l) => ({ ...l, amount: l.amount ?? 0 })),
        items: trade ? edit.items.filter((l) => l.item_id && l.quantity).map((l) => ({ ...l, description: l.description || null })) : [],
      };
      const url = edit.id ? `/voucher-templates/${edit.id}` : '/voucher-templates';
      const r = edit.id ? await put<{ id: number; auto: GenResult[] }>(url, body) : await post<{ id: number; auto: GenResult[] }>(url, body);
      const made = r.auto.filter((x) => x.ok);
      const bad = r.auto.filter((x) => !x.ok);
      toast(made.length ? `Đã lưu mẫu và tự lập ${made.map((x) => `${x.voucher_no} (${x.period_label})`).join(', ')}.` : 'Đã lưu mẫu chứng từ định kỳ.');
      for (const b of bad) toast(`Không tự lập được kỳ ${b.period_label}: ${b.message}`, 'error');
      setEdit(null);
      setSel(r.id);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function fromVoucher() {
    if (!fromNo) return;
    try {
      const r = await post<{ id: number }>('/voucher-templates/from-voucher', { voucher_no: fromNo, name: null });
      setFromNo(null);
      await load();
      setSel(r.id);
      await openEdit(r.id);
      toast('Đã tạo mẫu từ chứng từ — kiểm tra lịch lập rồi Lưu.');
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function generate() {
    const items = due.filter((d) => picked.has(dueKey(d))).map((d) => ({ template_id: d.template_id, period: d.period }));
    if (!items.length) return;
    setBusy(true);
    try {
      const r = await post<{ created: number; results: { ok: boolean; message: string; voucher_no: string | null; period: string; template_id: number }[] }>('/voucher-templates/generate', { items });
      const bad = r.results.filter((x) => !x.ok);
      toast(`Đã lập ${r.created} chứng từ.${bad.length ? ` ${bad.length} kỳ lỗi.` : ''}`, bad.length ? 'error' : undefined);
      for (const b of bad.slice(0, 3)) toast(`${tpls.find((t) => t.id === b.template_id)?.name ?? ''} ${b.period}: ${b.message}`, 'error');
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function skip(d: Due) {
    if (!(await confirmDialog(`Bỏ qua kỳ ${d.period_label} của "${d.name}"? Kỳ này sẽ không lập chứng từ.`, { okText: 'Bỏ qua kỳ' }))) return;
    try {
      await post('/voucher-templates/skip', { template_id: d.template_id, period: d.period });
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove() {
    const t = tpls.find((x) => x.id === sel);
    if (!t || !(await confirmDialog(`Xoá mẫu "${t.name}"? Các chứng từ đã lập vẫn giữ nguyên.`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/voucher-templates/${t.id}`);
      setSel(null);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Tpl>[]>(() => [
    { key: 'name', title: 'Tên mẫu', width: 200 },
    { key: 'voucher_type', title: 'Loại', width: 105, value: (r) => TYPE[r.voucher_type] },
    { key: 'frequency', title: 'Lặp lại', width: 160, value: (r) => `${FREQ[r.frequency]}, ${r.day_of_month ? `ngày ${r.day_of_month}` : 'cuối tháng'}` },
    {
      key: 'auto_generate', title: 'Cách lập', width: 100, value: (r) => (r.auto_error ? 'lỗi tự lập' : r.auto_generate ? 'tự lập' : 'bấm tay'),
      render: (r) => (!r.is_active ? '' : r.auto_error ? <span className="badge badge-err" title={r.auto_error}><AlertTriangle size={11} /> lỗi tự lập</span>
        : r.auto_generate ? <span className="badge badge-ok" title="Chương trình tự lập khi đến ngày"><Zap size={11} /> tự lập</span> : <span className="muted">bấm tay</span>),
    },
    { key: 'amount', title: 'Số tiền', width: 120, align: 'right', value: (r) => r.amount, render: (r) => money(r.amount, r.currency) },
    {
      key: 'due', title: 'Đến hạn', width: 80, align: 'right', value: (r) => r.due,
      render: (r) => (r.due ? <span className="badge badge-warn">{r.due} kỳ</span> : r.is_active ? '' : <span className="badge">ngừng</span>),
    },
    { key: 'next_date', title: 'Lần tới', width: 95, value: (r) => (r.next_date ? fmtDate(r.next_date) : r.is_active ? 'hết hạn' : '') },
    { key: 'last_period', title: 'Kỳ lập gần nhất', width: 110 },
    { key: 'partner', title: 'Đối tượng', width: 180 },
    { key: 'auto_post', title: 'Ghi sổ', width: 70, value: (r) => (r.auto_post ? 'tự động' : 'để nháp') },
  ], []);
  const selTpl = tpls.find((t) => t.id === sel);

  const total = sumByCurrency(due.filter((d) => picked.has(dueKey(d))));

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEdit(blank())}><Plus size={14} /> Thêm mẫu</button>
        <button className="btn" disabled={!canEdit} onClick={() => setFromNo('')}><Copy size={14} /> Tạo từ chứng từ có sẵn</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => sel && openEdit(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
      </div>

      <div className="card" style={{ flexShrink: 0, padding: 10 }}>
        <div className="card-title" style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
          <CalendarClock size={16} /> Đến hạn lập ({due.length} kỳ)
          <span className="grow" />
          {due.length > 0 && <span className="muted small">Đã chọn {picked.size} kỳ{total ? ` · ${total}` : ''}</span>}
          <button className="btn btn-primary btn-sm" disabled={!canEdit || busy || picked.size === 0} onClick={generate}><FilePlus2 size={13} /> Lập chứng từ đã chọn</button>
        </div>
        {due.length === 0 ? <div className="muted small">Không có kỳ nào đến hạn — các mẫu đã lập đủ đến hôm nay.</div> : (
          <div style={{ maxHeight: 210, overflow: 'auto' }}>
            <table className="plain-table">
              <thead><tr>
                <th style={{ width: 30 }}><input type="checkbox" checked={picked.size === due.length} onChange={(e) => setPicked(e.target.checked ? new Set(due.map(dueKey)) : new Set())} /></th>
                <th>Mẫu</th><th style={{ width: 110 }}>Loại</th><th style={{ width: 130 }}>Kỳ</th><th style={{ width: 100 }}>Ngày lập</th><th className="r" style={{ width: 130 }}>Số tiền</th>
                <th style={{ width: 90 }}>Ghi sổ</th><th style={{ width: 90 }} />
              </tr></thead>
              <tbody>
                {due.map((d) => (
                  <tr key={dueKey(d)}>
                    <td><input type="checkbox" checked={picked.has(dueKey(d))} onChange={(e) => {
                      const n = new Set(picked); if (e.target.checked) n.add(dueKey(d)); else n.delete(dueKey(d)); setPicked(n);
                    }} /></td>
                    <td>{d.name}</td><td>{TYPE[d.voucher_type]}</td><td>{d.period_label}</td><td>{fmtDate(d.date)}</td><td className="r">{money(d.amount, d.currency)}</td>
                    <td>{d.auto_post ? 'tự động' : 'để nháp'}</td>
                    <td><button className="link-btn" disabled={!canEdit} onClick={() => skip(d)}><SkipForward size={12} /> Bỏ qua kỳ</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <div className="split-fill" style={{ flexDirection: 'row', gap: 10 }}>
        <div style={{ flex: 3, minWidth: 0, display: 'flex', flexDirection: 'column' }}>
          <DataGrid rows={tpls} columns={columns} rowKey={(r) => r.id} selectedKey={sel ?? undefined} onSelect={(r) => setSel(r.id)} onOpen={(r) => canEdit && openEdit(r.id)}
            storageKey="voucher-templates" exportName="Chung tu dinh ky"
            emptyText="Chưa có mẫu. Thêm mẫu cho các khoản lặp lại hàng tháng (thuê nhà, khấu hao ngoài sổ TSCĐ, phân bổ, phí dịch vụ…) hoặc tạo từ một chứng từ đã lập." />
        </div>
        <div className="card" style={{ flex: 1, minWidth: 260, overflow: 'auto', padding: 10 }}>
          <div className="card-title">Các kỳ đã lập</div>
          {selTpl?.auto_error && (
            <div className="form-error" style={{ marginBottom: 8 }}>
              <b>Không tự lập được</b>{selTpl.auto_error_at ? ` (${fmtDateTime(selTpl.auto_error_at)})` : ''}: {selTpl.auto_error}
              <div className="muted">Sửa nguyên nhân rồi bấm Lập chứng từ ở mục Đến hạn lập, hoặc mở mẫu và Lưu lại — chương trình sẽ thử lại.</div>
            </div>
          )}
          {!sel ? <div className="muted small">Chọn một mẫu để xem.</div> : runs.length === 0 ? <div className="muted small">Chưa lập kỳ nào.</div> : (
            <table className="plain-table">
              <thead><tr><th>Kỳ</th><th>Ngày</th><th>Chứng từ</th></tr></thead>
              <tbody>
                {runs.map((r) => (
                  <tr key={r.period}><td>{r.period}</td><td>{fmtDate(r.run_date)}</td>
                    <td>{r.skipped ? <span className="muted">bỏ qua</span> : `${r.voucher_no ?? ''}${r.status === 'draft' ? ' (nháp)' : ''}`}
                      {r.auto && <span className="muted small" title="Chương trình tự lập"> · tự lập</span>}
                      {r.currency && r.currency !== 'VND' && r.exchange_rate != null && (
                        <div className="muted small" title="Tỷ giá của kỳ và số quy đổi VNĐ">× {fmtMoney(r.exchange_rate, 4)} = {fmtMoney(r.total_amount_vnd)} đ</div>)}</td></tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </div>

      {fromNo !== null && (
        <Dialog title="Tạo mẫu từ chứng từ có sẵn" onClose={() => setFromNo(null)} width={440}
          footer={<><button className="btn" onClick={() => setFromNo(null)}>Đóng</button><button className="btn btn-primary" disabled={!fromNo} onClick={fromVoucher}>Tạo mẫu</button></>}>
          <div className="muted small" style={{ marginBottom: 8 }}>Nhập số phiếu thu, phiếu chi, giấy báo có / nợ, phiếu kế toán, hoá đơn bán hoặc hoá đơn mua đã lập. Mẫu chép đầu phiếu
            và các dòng hạch toán / dòng hàng, lặp lại hàng tháng từ tháng sau.</div>
          <input className="inp" autoFocus value={fromNo} placeholder="VD: PK26030001" onChange={(e) => setFromNo(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && fromVoucher()} />
        </Dialog>
      )}

      {edit && (
        <Dialog title={edit.id ? 'Sửa mẫu chứng từ định kỳ' : 'Thêm mẫu chứng từ định kỳ'} onClose={() => setEdit(null)} width={isTrade(edit.voucher_type) ? 1200 : 980}
          footer={<><button className="btn" onClick={() => setEdit(null)}>Đóng</button><button className="btn btn-primary" disabled={busy} onClick={save}>Lưu mẫu</button></>}>
          <div style={{ display: 'grid', gridTemplateColumns: '120px minmax(0, 1fr) 120px minmax(0, 1fr)', gap: '8px 12px', alignItems: 'center' }}>
            <label>Tên mẫu</label><input className="inp" value={edit.name} placeholder="VD: Tiền thuê văn phòng" onChange={(e) => setEdit({ ...edit, name: e.target.value })} />
            <label>Loại chứng từ</label>
            <select className="inp" value={edit.voucher_type} onChange={(e) => setEdit({ ...edit, voucher_type: e.target.value,
              rate_mode: edit.rate_mode === 'book' && e.target.value !== 'PC' && e.target.value !== 'BN' ? 'day' : edit.rate_mode,
              // Hoá đơn mua: mặc định để nháp — số / ngày hoá đơn của nhà cung cấp nhập khi nhận hoá đơn rồi mới ghi sổ.
              auto_post: e.target.value === 'MH' && edit.voucher_type !== 'MH' ? false : edit.auto_post,
              header_account: isTrade(e.target.value) !== isTrade(edit.voucher_type) ? null : edit.header_account })}>
              {Object.entries(TYPE).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </select>
            <label>{edit.voucher_type === 'HD' ? 'Khách hàng' : edit.voucher_type === 'MH' ? 'Nhà cung cấp' : 'Đối tượng'}</label>
            <Combo value={edit.partner_id ? String(edit.partner_id) : null} options={partnerOpts} allowClear dropdownWidth={420} onChange={(v) => setEdit({ ...edit, partner_id: v ? Number(v) : null })} />
            {edit.voucher_type === 'BC' || edit.voucher_type === 'BN' ? (<>
              <label>Tài khoản NH</label>
              <Combo value={edit.bank_account_id ? String(edit.bank_account_id) : null} options={bankOpts} onChange={(v) => {
                // Tài khoản ngoại tệ: mẫu ghi theo loại tiền của tài khoản.
                const b = banks.find((x) => String(x.id) === v);
                setEdit({ ...edit, bank_account_id: v ? Number(v) : null,
                  ...(b && b.currency !== 'VND' && b.currency !== edit.currency ? { currency: b.currency, rate_mode: defaultRateMode(edit.voucher_type) } : {}) });
              }} />
            </>) : edit.voucher_type === 'PT' || edit.voucher_type === 'PC' ? (<>
              <label>TK tiền mặt</label>
              <Combo value={edit.header_account ?? '1111'} options={cashOpts} showValue onChange={(v) => setEdit({ ...edit, header_account: v })} />
            </>) : isTrade(edit.voucher_type) ? (<>
              <label>TK công nợ</label>
              <Combo value={edit.header_account} options={accOpts.filter((a) => a.value.startsWith(edit.voucher_type === 'HD' ? '131' : '331'))} showValue allowClear
                placeholder={edit.voucher_type === 'HD' ? '131' : '331'} onChange={(v) => setEdit({ ...edit, header_account: v })} />
            </>) : (<><span /><span /></>)}
            <label>Diễn giải</label>
            <input className="inp" value={edit.description} title="{ky} = tháng 03/2026 / quý 1/2026 / năm 2026; {thang} = 03/2026; {nam} = 2026"
              onChange={(e) => setEdit({ ...edit, description: e.target.value })} />
            <label>{isTrade(edit.voucher_type) ? 'Người liên hệ' : 'Người nộp / nhận'}</label><input className="inp" value={edit.contact_person} onChange={(e) => setEdit({ ...edit, contact_person: e.target.value })} />
            <label>Loại tiền</label>
            <select className="inp" value={edit.currency} onChange={(e) => setEdit({ ...edit, currency: e.target.value,
              rate_mode: e.target.value !== 'VND' && edit.currency === 'VND' ? defaultRateMode(edit.voucher_type) : edit.rate_mode })}>
              {(curOpts.length ? curOpts : [{ code: 'VND', name: 'Việt Nam đồng' }]).map((c) => <option key={c.code} value={c.code}>{c.code} — {c.name}</option>)}
            </select>
            <label>Tỷ giá mỗi kỳ</label>
            {edit.currency === 'VND' ? <span className="muted small">—</span> : (
              <span style={{ display: 'flex', gap: 6 }}>
                <select className="inp" style={{ flex: 1, minWidth: 0 }} value={edit.rate_mode} onChange={(e) => setEdit({ ...edit, rate_mode: e.target.value })}>
                  {Object.entries(RATE).filter(([k]) => k !== 'book' || edit.voucher_type === 'PC' || edit.voucher_type === 'BN').map(([k, v]) => <option key={k} value={k}>{v}</option>)}
                </select>
                {edit.rate_mode === 'fixed' && <span style={{ width: 120 }}><MoneyInput value={edit.fixed_rate} decimals={4} placeholder="tỷ giá" onChange={(v) => setEdit({ ...edit, fixed_rate: v })} /></span>}
              </span>
            )}
            <label>Lặp lại</label>
            <span style={{ display: 'flex', gap: 6 }}>
              <select className="inp" style={{ flex: 1 }} value={edit.frequency} onChange={(e) => setEdit({ ...edit, frequency: e.target.value })}>
                {Object.entries(FREQ).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
              </select>
              <select className="inp" style={{ flex: 1 }} value={edit.day_of_month} onChange={(e) => setEdit({ ...edit, day_of_month: Number(e.target.value) })}>
                <option value={0}>ngày cuối tháng</option>
                {Array.from({ length: 31 }, (_, k) => <option key={k + 1} value={k + 1}>ngày {k + 1}</option>)}
              </select>
            </span>
            <label>Từ ngày / đến ngày</label>
            <span className="row-inline" style={{ gap: 6 }}>
              <DateInput value={edit.start_date} onChange={(v) => setEdit({ ...edit, start_date: v ?? isoToday() })} />
              <DateInput value={edit.end_date} onChange={(v) => setEdit({ ...edit, end_date: v })} />
            </span>
            <label />
            <span className="row-inline" style={{ gap: 16, gridColumn: 'span 3' }}>
              <label className="tb-field" title="Chương trình tự lập chứng từ vào ngày lập của mỗi kỳ, không cần bấm">
                <input type="checkbox" checked={edit.auto_generate} onChange={(e) => setEdit({ ...edit, auto_generate: e.target.checked })} /> Tự lập khi đến ngày</label>
              <label className="tb-field"><input type="checkbox" checked={edit.auto_post} onChange={(e) => setEdit({ ...edit, auto_post: e.target.checked })} /> Ghi sổ khi lập</label>
              <label className="tb-field"><input type="checkbox" checked={edit.is_active} onChange={(e) => setEdit({ ...edit, is_active: e.target.checked })} /> Đang dùng</label>
            </span>
          </div>
          <div className="muted small" style={{ margin: '8px 0 4px' }}>
            Diễn giải có thể dùng <b>{'{ky}'}</b> (tháng 03/2026, quý 1/2026, năm 2026), <b>{'{thang}'}</b>, <b>{'{nam}'}</b> — tự điền theo kỳ khi lập.
            {!isTrade(edit.voucher_type) && edit.voucher_type !== 'PK' && ' Phiếu thu / báo có chỉ nhập TK Có, phiếu chi / báo nợ chỉ nhập TK Nợ (TK tiền lấy ở đầu phiếu).'}
            {edit.voucher_type === 'HD' && ' Hoá đơn bán: ngày hoá đơn = ngày lập, hạn thanh toán theo số ngày nợ của khách; ghi sổ có kiểm hạn mức nợ; hoá đơn điện tử phát hành ở màn Hoá đơn bán hàng.'}
            {edit.voucher_type === 'MH' && ' Hoá đơn mua: số / ngày hoá đơn của nhà cung cấp để trống — nhập khi nhận hoá đơn (nên để nháp, nhập xong mới ghi sổ).'}
            {edit.auto_generate && ' Tự lập: chứng từ đứng tên người lưu mẫu, lập từ kỳ có ngày lập hôm nay trở đi — kỳ trước đó lập ở mục Đến hạn lập.'}
            {edit.currency !== 'VND' && ` Mẫu ${edit.currency}: số tiền dòng là nguyên tệ; mỗi kỳ lấy ${RATE_HINT[edit.rate_mode] ?? ''}; kỳ chưa có tỷ giá sẽ báo lỗi để bổ sung.`}
          </div>
          {isTrade(edit.voucher_type) ? (<>
            <table className="plain-table">
              <thead><tr><th style={{ width: 28 }}>#</th><th style={{ width: 160 }}>Mặt hàng / dịch vụ</th><th style={{ minWidth: 200 }}>Diễn giải</th><th style={{ width: 110 }}>Kho</th>
                <th className="r" style={{ width: 72 }}>Số lượng</th><th className="r" style={{ width: 110 }}>Đơn giá{edit.currency !== 'VND' ? ` (${edit.currency})` : ''}</th>
                <th className="r" style={{ width: 56 }}>CK %</th><th style={{ width: 80 }}>Thuế suất</th><th className="r" style={{ width: 110 }}>Gồm thuế</th>
                <th style={{ width: 110 }}>Vụ việc</th><th style={{ width: 32 }} /></tr></thead>
              <tbody>
                {edit.items.map((l, i) => {
                  const set = (p: Partial<ItemLine>) => setEdit({ ...edit, items: edit.items.map((x, k) => (k === i ? { ...x, ...p } : x)) });
                  return (
                    <tr key={i}>
                      <td>{i + 1}</td>
                      <td><Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} showValue dropdownWidth={380} onChange={(v) => {
                        // Chọn mặt hàng: lấy sẵn giá bán / giá mua và thuế suất của mặt hàng (VND).
                        const it = itemsCat.find((x) => String(x.id) === v);
                        set({ item_id: v ? Number(v) : null, ...(it ? {
                          unit_price: l.unit_price ?? (edit.currency === 'VND' ? (edit.voucher_type === 'HD' ? it.sale_price : it.purchase_price) || null : null),
                          vat_rate: l.vat_rate ?? it.vat_rate,
                        } : {}) });
                      }} /></td>
                      <td><input className="inp" value={l.description} placeholder="theo tên hàng · {ky}" onChange={(e) => set({ description: e.target.value })} /></td>
                      <td><Combo value={l.warehouse_id ? String(l.warehouse_id) : null} options={whOpts} allowClear placeholder="mặc định" dropdownWidth={260}
                        onChange={(v) => set({ warehouse_id: v ? Number(v) : null })} /></td>
                      <td><MoneyInput value={l.quantity} decimals={3} onChange={(v) => set({ quantity: v })} /></td>
                      <td><MoneyInput value={l.unit_price} decimals={edit.currency === 'VND' ? 0 : 2} onChange={(v) => set({ unit_price: v })} /></td>
                      <td><MoneyInput value={l.discount_rate} decimals={2} onChange={(v) => set({ discount_rate: v })} /></td>
                      <td><Combo value={l.vat_rate == null ? null : String(Number(l.vat_rate))} options={VAT_OPTS} allowClear placeholder="KCT" dropdownWidth={120}
                        onChange={(v) => set({ vat_rate: v === null ? null : Number(v) })} /></td>
                      <td className="r">{l.item_id && l.quantity ? money(itemTotal(l), edit.currency) : ''}</td>
                      <td><Combo value={l.job_id ? String(l.job_id) : null} options={jobOpts} showValue allowClear dropdownWidth={320} onChange={(v) => set({ job_id: v ? Number(v) : null })} /></td>
                      <td><button className="icon-btn" title="Bỏ dòng" onClick={() => setEdit({ ...edit, items: edit.items.filter((_, k) => k !== i) })}><Trash2 size={13} /></button></td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
            <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => setEdit({ ...edit, items: [...edit.items, blankItem()] })}><Plus size={12} /> Thêm dòng</button>
            <span className="muted small" style={{ marginLeft: 10 }}>Tổng gồm thuế: {money(edit.items.filter((l) => l.item_id).reduce((s, l) => s + itemTotal(l), 0), edit.currency)}</span>
          </>) : (<>
            <table className="plain-table">
              <thead><tr><th style={{ width: 28 }}>#</th><th>Diễn giải dòng</th><th style={{ width: 150 }}>TK Nợ</th><th style={{ width: 150 }}>TK Có</th>
                <th className="r" style={{ width: 130 }}>Số tiền{edit.currency !== 'VND' ? ` (${edit.currency})` : ''}</th><th style={{ width: 170 }}>Đối tượng</th><th style={{ width: 130 }}>Vụ việc</th><th style={{ width: 32 }} /></tr></thead>
              <tbody>
                {edit.lines.map((l, i) => {
                  const set = (p: Partial<Line>) => setEdit({ ...edit, lines: edit.lines.map((x, k) => (k === i ? { ...x, ...p } : x)) });
                  const debitLocked = edit.voucher_type === 'PT' || edit.voucher_type === 'BC';
                  const creditLocked = edit.voucher_type === 'PC' || edit.voucher_type === 'BN';
                  return (
                    <tr key={i}>
                      <td>{i + 1}</td>
                      <td><input className="inp" value={l.description} onChange={(e) => set({ description: e.target.value })} /></td>
                      <td>{debitLocked ? <span className="muted small">TK tiền</span> : <Combo value={l.debit_account} options={accOpts} showValue dropdownWidth={360} onChange={(v) => set({ debit_account: v })} />}</td>
                      <td>{creditLocked ? <span className="muted small">TK tiền</span> : <Combo value={l.credit_account} options={accOpts} showValue dropdownWidth={360} onChange={(v) => set({ credit_account: v })} />}</td>
                      <td><MoneyInput value={l.amount} decimals={edit.currency === 'VND' ? 0 : 2} onChange={(v) => set({ amount: v })} /></td>
                      <td><Combo value={l.partner_id ? String(l.partner_id) : null} options={partnerOpts} showValue allowClear dropdownWidth={380} onChange={(v) => set({ partner_id: v ? Number(v) : null })} /></td>
                      <td><Combo value={l.job_id ? String(l.job_id) : null} options={jobOpts} showValue allowClear dropdownWidth={320} onChange={(v) => set({ job_id: v ? Number(v) : null })} /></td>
                      <td><button className="icon-btn" title="Bỏ dòng" onClick={() => setEdit({ ...edit, lines: edit.lines.filter((_, k) => k !== i) })}><Trash2 size={13} /></button></td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
            <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => setEdit({ ...edit, lines: [...edit.lines, { debit_account: null, credit_account: null, amount: null, description: '', partner_id: null, job_id: null }] })}>
              <Plus size={12} /> Thêm dòng</button>
            <span className="muted small" style={{ marginLeft: 10 }}>Tổng: {money(edit.lines.reduce((s, l) => s + (l.amount ?? 0), 0), edit.currency)}</span>
          </>)}
        </Dialog>
      )}
    </div>
  );
}
