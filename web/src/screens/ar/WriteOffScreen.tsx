import { useEffect, useMemo, useState } from 'react';
import { HandCoins, Play, RefreshCw, Trash2, Undo2, UserX } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, del } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher, useCashOptions } from '../cash/CashScreens';

// ================================================================ Xoá nợ phải thu không có khả năng thu hồi (TT 48/2019 Điều 8)

type Cand = {
  partner_id: number; partner_code: string; partner_name: string; kind: string; voucher_id: number | null; opening_invoice_id: number | null;
  doc_no: string; doc_date: string; due_date: string; days_overdue: number; remaining: number; rate: number; provision: number;
};
type Cands = { date: string; account: string; provision_account: string; provision_balance: number; docs: Cand[] };
type Recovery = { id: number; voucher_id: number; voucher_no: string; voucher_type: string; date: string; amount: number };
type WriteOff = {
  id: number; voucher_id: number; voucher_no: string; write_off_date: string; account: string; partner_id: number; partner_code: string; partner_name: string;
  doc_no: string; doc_date: string | null; due_date: string | null; amount: number; provision_used: number; expense: number; decision_no: string | null;
  decision_date: string | null; reason: string; track_until: string; recovered: number; outstanding: number; recoveries: Recovery[];
};
type Pick = { amount: number | null; used: number | null };

const ACCOUNTS: [string, string][] = [['131', '131 – Phải thu của khách hàng'], ['1388', '1388 – Phải thu khác']];
const keyOf = (d: { voucher_id: number | null; opening_invoice_id: number | null }) => (d.voucher_id ? `v${d.voucher_id}` : `o${d.opening_invoice_id}`);

export function WriteOffScreen() {
  const [view, setView] = useState<'new' | 'book'>('new');
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="writeoff-view">
          <button className={view === 'new' ? 'on' : ''} onClick={() => setView('new')}>Lập xoá nợ</button>
          <button className={view === 'book' ? 'on' : ''} onClick={() => setView('book')}>Sổ theo dõi nợ đã xoá</button>
        </div>
      </div>
      {view === 'new' ? <NewWriteOff onDone={() => setView('book')} /> : <WriteOffBook />}
    </div>
  );
}

function NewWriteOff({ onDone }: { onDone: () => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [account, setAccount] = useState('131');
  const [data, setData] = useState<Cands | null>(null);
  const [partner, setPartner] = useState<number | null>(null);
  const [picks, setPicks] = useState<Record<string, Pick>>({});
  const [decisionNo, setDecisionNo] = useState('');
  const [decisionDate, setDecisionDate] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  async function load() {
    if (!date) return;
    setLoading(true);
    try {
      setData(await get<Cands>('/ar/write-offs/candidates', { date, account }));
      setPicks({});
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const partners = useMemo(() => {
    const m = new Map<number, { code: string; name: string; total: number }>();
    for (const d of data?.docs ?? []) {
      const p = m.get(d.partner_id) ?? { code: d.partner_code, name: d.partner_name, total: 0 };
      p.total += d.remaining;
      m.set(d.partner_id, p);
    }
    return [...m.entries()].map(([id, p]) => ({ value: String(id), label: `${p.code} – ${p.name} (còn nợ ${fmtMoney(p.total)})` }));
  }, [data]);
  const rows = useMemo(() => (data?.docs ?? []).filter((d) => d.partner_id === partner), [data, partner]);
  const picked = rows.filter((r) => picks[keyOf(r)]);
  const total = picked.reduce((s, r) => s + (picks[keyOf(r)].amount ?? 0), 0);
  const used = picked.reduce((s, r) => s + (picks[keyOf(r)].used ?? 0), 0);
  const balance = data?.provision_balance ?? 0;
  function toggle(r: Cand) {
    setPicks((p) => {
      const k = keyOf(r);
      if (p[k]) {
        const n = { ...p };
        delete n[k];
        return n;
      }
      // Gợi ý dùng dự phòng: dự phòng theo tuổi nợ của khoản, không quá số dư dự phòng còn lại sau các khoản đã chọn.
      const left = Math.max(0, balance - Object.values(p).reduce((s, x) => s + (x.used ?? 0), 0));
      return { ...p, [k]: { amount: r.remaining, used: Math.min(left, r.provision, r.remaining) } };
    });
  }
  function setPick(r: Cand, patch: Partial<Pick>) {
    setPicks((p) => ({ ...p, [keyOf(r)]: { ...p[keyOf(r)], ...patch } }));
  }
  const columns = useMemo<Column<Cand>[]>(() => [
    { key: 'pick', title: '', width: 34, value: () => '', render: (r) => <input type="checkbox" aria-label={`Chọn ${r.doc_no}`} checked={!!picks[keyOf(r)]} onClick={(e) => e.stopPropagation()} onChange={() => toggle(r)} /> },
    { key: 'doc_no', title: 'Hoá đơn', width: 190 },
    { key: 'doc_date', title: 'Ngày', type: 'date', width: 100 },
    { key: 'due_date', title: 'Hạn thanh toán', type: 'date', width: 110 },
    { key: 'days_overdue', title: 'Quá hạn (ngày)', type: 'number', width: 100 },
    { key: 'remaining', title: 'Còn nợ', type: 'money', width: 130, total: true },
    { key: 'provision', title: 'Dự phòng theo tuổi nợ', type: 'money', width: 150, total: true },
    { key: 'amount', title: 'Số xoá', width: 150, value: (r) => picks[keyOf(r)]?.amount ?? '',
      render: (r) => (picks[keyOf(r)] ? <MoneyInput value={picks[keyOf(r)].amount} onChange={(v) => setPick(r, { amount: v })} /> : null) },
    { key: 'used', title: 'Bù bằng dự phòng (Nợ 2293)', width: 190, value: (r) => picks[keyOf(r)]?.used ?? '',
      render: (r) => (picks[keyOf(r)] ? <MoneyInput value={picks[keyOf(r)].used} onChange={(v) => setPick(r, { used: v })} /> : null) },
    // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [picks, balance]);
  async function save() {
    if (!data || !partner || picked.length === 0) return;
    if (!reason.trim()) return toast('Nhập lý do xoá nợ.', 'error');
    const p = partners.find((x) => x.value === String(partner));
    if (!(await confirmDialog(<>Xoá <b>{fmtMoney(total)}</b> nợ của {p?.label.split(' (')[0]} ngày {fmtDate(data.date)}?<br />
      Nợ {data.provision_account} {fmtMoney(used)} · Nợ 6426 {fmtMoney(total - used)} / Có {data.account} {fmtMoney(total)}</>, { okText: 'Xoá nợ', danger: true }))) return;
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string }>('/ar/write-offs', {
        date: data.date.slice(0, 10), account: data.account, partner_id: partner, decision_no: decisionNo.trim() || null, decision_date: decisionDate,
        reason: reason.trim(), provision_account: data.provision_account,
        items: picked.map((r) => ({ invoice_voucher_id: r.voucher_id, opening_invoice_id: r.opening_invoice_id, amount: picks[keyOf(r)].amount ?? 0, provision_used: picks[keyOf(r)].used ?? 0 })),
      });
      toast(`Đã lập ${r.voucher_no}.`);
      setReason('');
      setDecisionNo('');
      setDecisionDate(null);
      onDone();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Ngày xoá nợ <DateInput value={date} onChange={setDate} /></label>
        <label className="tb-field">Tài khoản <select className="inp" value={account} onChange={(e) => setAccount(e.target.value)}>
          {ACCOUNTS.map(([v, t]) => <option key={v} value={v}>{t}</option>)}</select></label>
        <button className="btn" onClick={load} disabled={loading}><Play size={14} /> Tính</button>
        <label className="tb-field">Đối tượng <Combo value={partner ? String(partner) : null} options={partners} dropdownWidth={460} onChange={(v) => { setPartner(v ? Number(v) : null); setPicks({}); }} /></label>
      </div>
      <div className="toolbar">
        <label className="tb-field">Số quyết định <input className="inp" value={decisionNo} maxLength={60} onChange={(e) => setDecisionNo(e.target.value)} /></label>
        <label className="tb-field">Ngày quyết định <DateInput value={decisionDate} onChange={setDecisionDate} /></label>
        <label className="tb-field grow">Lý do <input className="inp" style={{ minWidth: 320 }} value={reason} placeholder="Doanh nghiệp đã phá sản / giải thể; cá nhân chết, mất tích…" onChange={(e) => setReason(e.target.value)} /></label>
        <button className="btn btn-primary" disabled={busy || picked.length === 0 || !can('voucher.post')} onClick={save}><UserX size={14} /> Xoá nợ</button>
      </div>
      <div className="split-fill">
        {data && (
          <div className={'check-strip ' + (used > balance ? 'warn' : 'ok')}>
            <span>Số dư dự phòng TK {data.provision_account} <b>{fmtMoney(balance)}</b></span>
            <span>Đã chọn {picked.length} khoản, xoá <b>{fmtMoney(total)}</b></span>
            <span>Bù bằng dự phòng <b>{fmtMoney(used)}</b></span>
            <span>Vào chi phí (Nợ 6426) <b>{fmtMoney(total - used)}</b></span>
          </div>
        )}
        <DataGrid rows={rows} columns={columns} rowKey={keyOf} totalsOnTop loading={loading} storageKey="ar-writeoff-new"
          emptyText={partner ? 'Đối tượng không còn khoản nợ nào trên tài khoản này' : 'Chọn đối tượng cần xoá nợ'} />
      </div>
    </>
  );
}

function WriteOffBook() {
  const [rows, setRows] = useState<WriteOff[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<WriteOff | null>(null);
  const [recover, setRecover] = useState<WriteOff | null>(null);
  async function load() {
    setLoading(true);
    try {
      const r = await get<WriteOff[]>('/ar/write-offs');
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
  }, []);
  async function undo(w: WriteOff) {
    const same = rows.filter((r) => r.voucher_id === w.voucher_id);
    if (!(await confirmDialog(<>Huỷ phiếu xoá nợ <b>{w.voucher_no}</b> ({same.length} khoản, {fmtMoney(same.reduce((s, r) => s + r.amount, 0))})?<br />Nợ trở lại các hoá đơn.</>,
      { okText: 'Huỷ xoá nợ', danger: true }))) return;
    try {
      await del(`/ar/write-offs/voucher/${w.voucher_id}`);
      toast('Đã huỷ xoá nợ.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function undoRecovery(r: Recovery) {
    if (!(await confirmDialog(<>Huỷ lần thu hồi <b>{r.voucher_no}</b> ({fmtMoney(r.amount)})? Phiếu bị xoá.</>, { okText: 'Huỷ thu hồi', danger: true }))) return;
    try {
      await del(`/ar/write-offs/recoveries/${r.id}`);
      toast('Đã huỷ thu hồi.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const today = isoToday();
  const columns = useMemo<Column<WriteOff>[]>(() => [
    { key: 'write_off_date', title: 'Ngày xoá', type: 'date', width: 100 },
    { key: 'voucher_no', title: 'Phiếu', width: 110, render: (r) => <a className="link" onClick={(e) => { e.stopPropagation(); openVoucher('PK', r.voucher_id); }}>{r.voucher_no}</a> },
    { key: 'partner_code', title: 'Mã đối tượng', width: 100 },
    { key: 'partner_name', title: 'Tên đối tượng', width: 210 },
    { key: 'doc_no', title: 'Hoá đơn', width: 170 },
    { key: 'amount', title: 'Số đã xoá', type: 'money', width: 130, total: true },
    { key: 'provision_used', title: 'Bù bằng dự phòng', type: 'money', width: 130, total: true },
    { key: 'expense', title: 'Vào chi phí', type: 'money', width: 120, total: true },
    { key: 'recovered', title: 'Đã thu hồi', type: 'money', width: 120, total: true },
    { key: 'outstanding', title: 'Còn theo dõi', type: 'money', width: 130, total: true },
    { key: 'track_until', title: 'Theo dõi đến', type: 'date', width: 105 },
    { key: 'decision_no', title: 'Quyết định', width: 150, value: (r) => [r.decision_no, r.decision_date ? fmtDate(r.decision_date) : null].filter(Boolean).join(' ngày ') },
    { key: 'reason', title: 'Lý do', width: 260 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <button className="btn" disabled={!sel || sel.outstanding <= 0 || !can('voucher.post')} onClick={() => sel && setRecover(sel)}><HandCoins size={14} /> Thu hồi nợ</button>
        <button className="btn" disabled={!sel || sel.recoveries.length > 0 || !can('voucher.post')} onClick={() => sel && undo(sel)}><Undo2 size={14} /> Huỷ xoá nợ</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} totalsOnTop loading={loading} storageKey="ar-writeoff-book"
          selectedKey={sel?.id ?? null} onSelect={setSel} rowClass={(r) => (r.outstanding > 0 && r.track_until.slice(0, 10) >= today ? '' : 'muted')}
          exportName="So theo doi no da xoa" emptyText="Chưa xoá khoản nợ nào" />
        {sel && sel.recoveries.length > 0 && (
          <div className="card" style={{ marginTop: 8 }}>
            <b>Thu hồi khoản {sel.doc_no}</b>
            <table className="tbl small">
              <tbody>
                {sel.recoveries.map((r) => (
                  <tr key={r.id}>
                    <td>{fmtDate(r.date)}</td>
                    <td><a className="link" onClick={() => openVoucher(r.voucher_type, r.voucher_id)}>{r.voucher_no}</a></td>
                    <td className="num">{fmtMoney(r.amount)}</td>
                    <td>{can('voucher.post') && <button className="btn btn-sm" onClick={() => undoRecovery(r)}><Trash2 size={13} /> Huỷ</button>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      {recover && <RecoverDialog w={recover} onClose={() => setRecover(null)} onDone={() => { setRecover(null); load(); }} />}
    </>
  );
}

function RecoverDialog({ w, onClose, onDone }: { w: WriteOff; onClose: () => void; onDone: () => void }) {
  const { cashOpts, bankOpts } = useCashOptions();
  const [amount, setAmount] = useState<number | null>(w.outstanding);
  const [date, setDate] = useState<string | null>(isoToday());
  const [cash, setCash] = useState<string | null>('1121');
  const [bankId, setBankId] = useState<number | null>(null);
  const [desc, setDesc] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const isBank = !!cash?.startsWith('112');
  async function go() {
    setErr('');
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string }>(`/ar/write-offs/${w.id}/recover`, {
        date, amount, cash_account: cash, bank_account_id: isBank ? bankId : null, description: desc.trim() || null,
      });
      toast(`Đã lập ${r.voucher_no}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Thu hồi nợ đã xoá — ${w.partner_code} ${w.doc_no}`} onClose={onClose} width={620}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Nợ {cash ?? '111/112'} / Có 711 · {isBank ? 'giấy báo có' : 'phiếu thu'} ghi sổ ngay</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Số thu hồi</span><MoneyInput value={amount} onChange={setAmount} /></label>
        <label className="fld"><span>Ngày thu</span><DateInput value={date} onChange={setDate} /></label>
        <span />
        <label className="fld"><span>TK tiền</span><Combo value={cash} options={cashOpts} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></label>
        {isBank ? <label className="fld"><span>Tài khoản ngân hàng</span><Combo value={bankId ? String(bankId) : null} options={bankOpts(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></label> : <span />}
        <span />
        <label className="fld span3"><span>Diễn giải</span><input className="inp" value={desc} placeholder={`Thu hồi nợ đã xoá ${w.doc_no}`} onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      <p className="muted small">Còn theo dõi {fmtMoney(w.outstanding)}. Tiền thu hồi ghi thu nhập khác (Có 711) theo TT 48/2019; chi phí đòi nợ lập chứng từ riêng.</p>
    </Dialog>
  );
}
