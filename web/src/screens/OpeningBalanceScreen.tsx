import { useCallback, useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../components/DataGrid';
import { Combo, MoneyInput } from '../components/inputs';
import { Dialog, confirmDialog, toast } from '../components/ui';
import { del, errorText, get, post } from '../lib/api';
import { useCatalog } from '../lib/catalog';
import { fmtDate, fmtMoney } from '../lib/format';
import { can, currentCompany } from '../lib/session';

type Row = {
  id: number; account: string; account_name: string | null; partner_id: number | null; partner_code: string | null;
  partner_name: string | null; job_id: number | null; job_code: string | null; job_name: string | null; stat_code_id: number | null; stat_code: string | null;
  expense_item_id: number | null; expense_item_code: string | null; debit: number; credit: number; debit_fc: number; credit_fc: number; currency: string;
};

type Dim = { id: number; code: string; name: string };

export function OpeningBalanceScreen() {
  const [rows, setRows] = useState<Row[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Row | null>(null);
  const [editing, setEditing] = useState<Row | 'new' | null>(null);
  const canEdit = can('cat.edit');
  const company = currentCompany();

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setRows(await get<Row[]>('/opening-balances'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, []);
  useEffect(() => {
    load();
  }, [load]);

  const totalD = rows.reduce((s, r) => s + r.debit, 0);
  const totalC = rows.reduce((s, r) => s + r.credit, 0);

  const columns = useMemo<Column<Row>[]>(
    () => [
      { key: 'account', title: 'Tài khoản', width: 100 },
      { key: 'account_name', title: 'Tên tài khoản', width: 300 },
      { key: 'partner_code', title: 'Mã đối tượng', width: 120 },
      { key: 'partner_name', title: 'Tên đối tượng', width: 240 },
      { key: 'job_code', title: 'Vụ việc', width: 120, value: (r) => (r.job_code ? `${r.job_code} - ${r.job_name}` : '') },
      { key: 'stat_code', title: 'Mã thống kê', width: 110 },
      { key: 'expense_item_code', title: 'Khoản mục phí', width: 110 },
      { key: 'debit', title: 'Dư Nợ', type: 'money', width: 150, total: true },
      { key: 'credit', title: 'Dư Có', type: 'money', width: 150, total: true },
      { key: 'currency', title: 'Loại tiền', width: 80, align: 'center' },
      { key: 'fc', title: 'Nguyên tệ / khối lượng', type: 'money', decimals: 2, width: 150, value: (r) => (r.currency === 'VND' ? null : r.debit_fc || r.credit_fc) },
    ],
    [],
  );

  async function remove(r: Row) {
    if (!(await confirmDialog(<>Xoá số dư TK <b>{r.account}</b>{r.partner_code ? ` – ${r.partner_code}` : ''}?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/opening-balances/${r.id}`);
      toast('Đã xoá.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')}><Plus size={15} /> Thêm số dư</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditing(sel)}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <span className="toolbar-sep" />
        <span className="muted small">Số dư tại ngày bắt đầu sử dụng: <b>{fmtDate(company?.start_date)}</b></span>
        <span className={'badge ' + (totalD === totalC ? 'badge-ok' : 'badge-err')} title="Tổng dư Nợ phải bằng tổng dư Có">
          {totalD === totalC ? 'Cân đối' : `Lệch ${fmtMoney(totalD - totalC)}`}
        </span>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel}
          onOpen={(r) => canEdit && setEditing(r)} loading={loading} storageKey="opening" exportName="So du dau ky" />
      </div>
      {editing && <OpeningForm row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); load(); }} />}
    </div>
  );
}

function OpeningForm({ row, onClose, onSaved }: { row: Row | null; onClose: () => void; onSaved: () => void }) {
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const currencies = useCatalog('currencies');
  const jobs = useCatalog('jobs');
  const [stats, setStats] = useState<Dim[]>([]);
  const [expenseItems, setExpenseItems] = useState<Dim[]>([]);
  useEffect(() => {
    get<Dim[]>('/stat-codes').then(setStats, () => setStats([]));
    get<Dim[]>('/expense-items').then(setExpenseItems, () => setExpenseItems([]));
  }, []);
  const [job, setJob] = useState<number | null>(row?.job_id ?? null);
  const [stat, setStat] = useState<number | null>(row?.stat_code_id ?? null);
  const [item, setItem] = useState<number | null>(row?.expense_item_id ?? null);
  const opts = (list: Dim[]) => list.map((x) => ({ value: String(x.id), code: x.code, label: x.name }));
  // Số dư ngoại tệ / vàng (TK 1112, 1122, 1113, 1123, công nợ ngoại tệ…): giữ loại tiền và nguyên tệ — trước đây form luôn gửi VND, sửa dòng ngoại tệ làm mất nguyên tệ.
  const [currency, setCurrency] = useState<string>(row?.currency ?? 'VND');
  const [fc, setFc] = useState<number | null>(row && row.currency !== 'VND' ? row.debit_fc || row.credit_fc : null);
  const [account, setAccount] = useState<string | null>(row?.account ?? null);
  const [partner, setPartner] = useState<number | null>(row?.partner_id ?? null);
  const [side, setSide] = useState<'D' | 'C'>(row && row.credit > 0 ? 'C' : 'D');
  const [amount, setAmount] = useState<number | null>(row ? row.debit || row.credit : null);
  const [err, setErr] = useState('');

  const acc = accounts.find((a) => a.code === account);
  const curInfo = currencies.find((c) => c.code === currency);
  const goldUnit = curInfo?.kind === 'gold' ? curInfo.unit ?? '' : null;
  const currencyOpts = useMemo(() => currencies.map((c) => ({ value: c.code, label: c.name })), [currencies]);
  const accountOpts = useMemo(() => accounts.filter((a) => a.is_active).map((a) => ({ value: a.code, label: a.name, disabled: !a.is_detail })), [accounts]);
  const partnerOpts = useMemo(() => partners.map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);

  useEffect(() => {
    if (!row && acc) setSide(acc.nature === 'C' ? 'C' : 'D');
  }, [acc, row]);

  async function save() {
    setErr('');
    if (!account) return setErr('Chưa chọn tài khoản.');
    const foreign = currency !== 'VND';
    if (foreign && !(fc && fc > 0) && (amount ?? 0) > 0) return setErr(goldUnit != null ? 'Nhập khối lượng vàng.' : `Nhập số nguyên tệ (${currency}).`);
    try {
      await post('/opening-balances', {
        account, partner_id: partner, debit: side === 'D' ? amount ?? 0 : 0, credit: side === 'C' ? amount ?? 0 : 0,
        debit_fc: foreign && side === 'D' ? fc ?? 0 : 0, credit_fc: foreign && side === 'C' ? fc ?? 0 : 0, currency,
        job_id: job, stat_code_id: stat, expense_item_id: item, id: row?.id ?? null,
      });
      toast('Đã lưu số dư.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }

  return (
    <Dialog title={row ? 'Sửa số dư đầu kỳ' : 'Thêm số dư đầu kỳ'} onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid two">
        <label className="fld span2"><span>Tài khoản<i className="req">*</i></span>
          <Combo value={account} options={accountOpts} onChange={setAccount} disabled={!!row} autoFocus={!row} dropdownWidth={420} />
        </label>
        <label className="fld span2"><span>Đối tượng{acc?.track_partner && <i className="req">*</i>}</span>
          <Combo value={partner ? String(partner) : null} options={partnerOpts} onChange={(v) => setPartner(v ? Number(v) : null)} disabled={!!row} allowClear dropdownWidth={420} />
        </label>
        <label className="fld span2" data-testid="ob-job"><span>Vụ việc, công trình (chi tiết, không bắt buộc)</span>
          <Combo value={job ? String(job) : null} options={opts(jobs)} onChange={(v) => setJob(v ? Number(v) : null)} allowClear dropdownWidth={420} />
        </label>
        <label className="fld"><span>Mã thống kê</span>
          <Combo value={stat ? String(stat) : null} options={opts(stats)} onChange={(v) => setStat(v ? Number(v) : null)} allowClear dropdownWidth={360} />
        </label>
        <label className="fld"><span>Khoản mục phí</span>
          <Combo value={item ? String(item) : null} options={opts(expenseItems)} onChange={(v) => setItem(v ? Number(v) : null)} allowClear dropdownWidth={360} />
        </label>
        <label className="fld"><span>Bên</span>
          <select className="inp" value={side} onChange={(e) => setSide(e.target.value as 'D' | 'C')}>
            <option value="D">Dư Nợ</option>
            <option value="C">Dư Có</option>
          </select>
        </label>
        <label className="fld"><span>Số tiền (VND)</span>
          <MoneyInput value={amount} onChange={setAmount} autoFocus={!!row} />
        </label>
        <label className="fld"><span>Loại tiền</span>
          <Combo value={currency} options={currencyOpts} onChange={(v) => { setCurrency(v ?? 'VND'); if (!v || v === 'VND') setFc(null); }} showValue dropdownWidth={240} />
        </label>
        {currency !== 'VND' && (
          <label className="fld"><span>{goldUnit != null ? `Khối lượng (${goldUnit})` : `Nguyên tệ (${currency})`}<i className="req">*</i></span>
            <MoneyInput value={fc} decimals={curInfo?.decimals ?? 2} onChange={setFc} />
          </label>
        )}
      </div>
    </Dialog>
  );
}
