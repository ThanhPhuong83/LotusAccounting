import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, FilePlus2, Landmark, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { useCashOptions } from '../cash/CashScreens';
import { autoApplied, TaxPeriodSelect, TaxVouchersPanel, type TaxPeriod } from './TaxVouchersPanel';

// ================================================================ Nộp thuế & tiền chậm nộp (GTGT, khâu nhập khẩu, TTĐB, TNDN, TNCN, BVMT, phí)

/** vat, vat_import, customs, excise, cit, pit, env, other… — danh sách theo máy chủ. */
type Kind = string;
type Status = 'paid' | 'late_paid' | 'open' | 'due' | 'overdue';
type Row = {
  kind: Kind; kind_name: string; period_key: string | null; period: string; period_end: string; due: string; amount: number; paid: number; paid_late: number; last_paid: string | null;
  late_days: number; interest: number; unpaid: number; overdue_days: number; accruing: number; status: Status;
  /** Khoản phải nộp ngay (thuế khâu nhập khẩu, phí, tiền chậm nộp) — không tính quá hạn. */
  immediate?: boolean;
};
type Sum = {
  kind: Kind; kind_name: string; account: string; amount: number; paid: number; unpaid: number; overdue: number; due_soon: number; interest: number;
  advance: number; ledger_balance: number;
  /** Đã nộp chưa ghi kỳ — chưa trừ vào kỳ nào. */
  unassigned: number;
  /** Có phát sinh / số dư (loại chính GTGT, TNDN, TNCN luôn có). */
  used: boolean;
  immediate: boolean;
};

/** Nhãn ngắn ở nút lọc. */
const SHORT: Record<string, string> = {
  vat: 'GTGT', vat_import: 'GTGT hàng NK', customs: 'Xuất nhập khẩu', excise: 'TTĐB', cit: 'TNDN', pit: 'TNCN', env: 'BVMT, khác', resource: 'Tài nguyên',
  other: 'Chậm nộp, phí', contractor_vat: 'GTGT nhà thầu', contractor_cit: 'TNDN nhà thầu',
};
type Data = { as_of: string; vat_period: string; no_auto_from: string; rows: Row[]; summary: Sum[]; warnings: string[]; totals: { unpaid: number; overdue: number; interest: number; advance: number; unassigned: number }; note: string };

/** "Thuế GTGT" → "thuế GTGT" (giữa câu). */
const lower = (name: string) => name.charAt(0).toLowerCase() + name.slice(1);

const STATUS: Record<Status, string> = { paid: 'Đã nộp đủ', late_paid: 'Đã nộp, có chậm', open: 'Kỳ chưa kết thúc', due: 'Chưa đến hạn', overdue: 'Quá hạn' };

export function TaxPaymentScreen() {
  const [asOf, setAsOf] = useState<string | null>(isoToday());
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [onlyOpen, setOnlyOpen] = useState(true);
  const [kind, setKind] = useState<Kind | 'all'>('all');
  const [pay, setPay] = useState<{ kind: Kind; amount: number; desc: string; period?: string | null } | null>(null);
  const [view, setView] = useState<'periods' | 'vouchers'>('periods');
  const [late, setLate] = useState(false);

  async function load(d = asOf) {
    setLoading(true);
    try {
      setData(await get<Data>('/tax/payment-status', { asOf: d }));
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

  const used = (data?.summary ?? []).filter((s) => s.used || s.kind === 'other');
  const rows = (data?.rows ?? []).filter((r) => (kind === 'all' || r.kind === kind) && (!onlyOpen || r.unpaid > 0 || r.interest > 0));
  const payRow = (r: Row) => setPay({ kind: r.kind, amount: r.unpaid, desc: `Nộp ${lower(r.kind_name)} ${r.period.toLowerCase()}`, period: r.period_key });
  const cols = useMemo<Column<Row>[]>(() => [
    { key: 'kind_name', title: 'Loại thuế', width: 170 },
    { key: 'period', title: 'Kỳ', width: 160 },
    { key: 'due', title: 'Hạn nộp', type: 'date', width: 100 },
    { key: 'amount', title: 'Phải nộp', type: 'money', width: 130, total: true },
    { key: 'paid', title: 'Đã nộp', type: 'money', width: 130, total: true },
    { key: 'unpaid', title: 'Còn nợ', type: 'money', width: 130, total: true, cellClass: (r) => (r.status === 'overdue' ? 'text-err' : undefined) },
    { key: 'status', title: 'Tình trạng', width: 150, value: (r) => (r.status === 'overdue' ? `Quá hạn ${r.overdue_days} ngày` : r.immediate && r.status === 'due' ? 'Chưa nộp' : STATUS[r.status]),
      cellClass: (r) => (r.status === 'overdue' ? 'text-err' : undefined) },
    { key: 'last_paid', title: 'Nộp gần nhất', type: 'date', width: 110 },
    { key: 'late_days', title: 'Số ngày chậm', width: 100, value: (r) => (r.late_days || r.overdue_days ? String(Math.max(r.late_days, r.overdue_days)) : '') },
    { key: 'interest', title: 'Tiền chậm nộp (ước tính)', type: 'money', width: 150, total: true, value: (r) => r.interest + r.accruing },
  ], []);
  const kpi = (label: string, v: number, hint?: string, err?: boolean) => (
    <div className="kpi" style={{ cursor: 'default' }}>
      <div className="kpi-label muted small">{label}</div>
      <b className={err ? 'text-err' : undefined} style={{ fontSize: 18 }}>{fmtMoney(v)}</b>
      {hint && <div className="muted small">{hint}</div>}
    </div>
  );

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Tính đến ngày <span style={{ width: 130 }}><DateInput value={asOf} onChange={setAsOf} /></span></label>
        <button className="btn" disabled={loading} onClick={() => load()}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <div className="seg" data-testid="tax-view">
          <button className={view === 'periods' ? 'on' : ''} onClick={() => setView('periods')}>Theo kỳ</button>
          <button className={view === 'vouchers' ? 'on' : ''} onClick={() => setView('vouchers')}>Chứng từ nộp thuế</button>
        </div>
        <div className="seg">
          {['all', ...used.map((s) => s.kind)].map((k) => (
            <button key={k} className={kind === k ? 'on' : ''} onClick={() => setKind(k)}>{k === 'all' ? 'Tất cả' : SHORT[k] ?? k}</button>
          ))}
        </div>
        <label className="tb-field"><input type="checkbox" checked={onlyOpen} onChange={(e) => setOnlyOpen(e.target.checked)} /> Chỉ kỳ còn nợ / có tiền chậm nộp</label>
        <span className="toolbar-sep" />
        <button className="btn btn-primary" disabled={!data || !can('voucher.post')}
          onClick={() => setPay({ kind: kind === 'all' ? 'vat' : kind, amount: data?.summary.find((s) => s.kind === (kind === 'all' ? 'vat' : kind))?.unpaid ?? 0, desc: '' })}>
          <Landmark size={14} /> Nộp thuế</button>
        <button className="btn" disabled={!data || !can('voucher.post')} onClick={() => setLate(true)}
          title="Hạch toán tiền chậm nộp theo thông báo của cơ quan thuế: Nợ 811 / Có 3339"><FilePlus2 size={14} /> Ghi nhận tiền chậm nộp</button>
      </div>
      <div className="split-fill page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 8, overflow: 'auto' }}>
        {data && (
          <div className="kpis" style={{ flexShrink: 0 }}>
            {kpi('Còn phải nộp', data.totals.unpaid, `tính đến ${fmtDate(data.as_of)}`)}
            {kpi('Trong đó quá hạn', data.totals.overdue, undefined, data.totals.overdue > 0)}
            {kpi('Tiền chậm nộp ước tính', data.totals.interest, '0,03%/ngày', data.totals.interest > 0)}
            {kpi('Nộp thừa (chuyển kỳ sau)', data.totals.advance)}
            {data.totals.unassigned > 0 && kpi('Đã nộp chưa ghi kỳ', data.totals.unassigned, 'chưa trừ vào kỳ nào', true)}
          </div>
        )}
        {data?.warnings.map((w) => <div key={w} className="check-strip err" style={{ flexShrink: 0 }}><AlertTriangle size={14} /> {w}</div>)}
        {view === 'vouchers' && data && <TaxVouchersPanel kinds={data.summary} noAutoFrom={data.no_auto_from} unassigned={data.totals.unassigned} onChanged={() => load()} />}
        {view === 'periods' && data && (
          <table className="plain-table" style={{ maxWidth: 1180, flexShrink: 0 }}>
            <thead><tr><th>Loại thuế</th><th>TK</th><th className="num">Phải nộp</th><th className="num">Đã nộp</th><th className="num">Còn nợ</th><th className="num">Quá hạn</th>
              <th className="num">Tiền chậm nộp</th><th className="num">Nộp thừa</th><th className="num">Chưa ghi kỳ</th><th className="num">Số dư sổ cái</th></tr></thead>
            <tbody>
              {data.summary.filter((s) => s.used).map((s) => (
                <tr key={s.kind}>
                  <td><b>{s.kind_name}</b></td><td>{s.account}</td><td className="num">{fmtMoney(s.amount)}</td><td className="num">{fmtMoney(s.paid)}</td>
                  <td className="num"><b>{fmtMoney(s.unpaid)}</b></td><td className={'num' + (s.overdue > 0 ? ' text-err' : '')}>{fmtMoney(s.overdue)}</td>
                  <td className={'num' + (s.interest > 0 ? ' text-err' : '')}>{fmtMoney(s.interest)}</td><td className="num">{fmtMoney(s.advance)}</td>
                  <td className={'num' + (s.unassigned > 0 ? ' text-err' : '')} title="Tiền đã nộp chưa ghi kỳ, chưa trừ vào kỳ nào">{fmtMoney(s.unassigned)}</td>
                  <td className="num" title="Dư Có TK 333x (âm = dư Nợ, nộp thừa)">{fmtMoney(s.ledger_balance)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {view === 'periods' && <div style={{ flex: 1, minHeight: 260, display: 'flex', flexDirection: 'column' }}>
          <DataGrid rows={rows} columns={cols} rowKey={(r) => `${r.kind}-${r.period}`} totalsOnTop loading={loading}
            rowClass={(r) => (r.status === 'overdue' ? 'row-overdue' : undefined)}
            onOpen={(r) => r.unpaid > 0 && can('voucher.post') && payRow(r)}
            rowMenu={(r) => [{ label: 'Nộp thuế kỳ này', icon: <Landmark size={14} />, onClick: () => payRow(r), disabled: r.unpaid <= 0 || !can('voucher.post') }]}
            storageKey="tax/payments" exportName={`Tinh hinh nop thue ${data?.as_of ?? ''}`} emptyText={onlyOpen ? 'Không còn kỳ nào nợ thuế' : 'Chưa có số thuế phải nộp'} />
        </div>}
        {data && <div className="muted small fs-note">{data.note}</div>}
      </div>
      {late && data && <LateDialog summary={data.summary} asOf={data.as_of} onClose={() => setLate(false)} onDone={() => { setLate(false); load(); }} />}
      {pay && <PayDialog init={pay} summary={data?.summary ?? []} noAutoFrom={data?.no_auto_from} onClose={() => setPay(null)} onDone={() => { setPay(null); load(); }} />}
    </div>
  );
}

function PayDialog({ init, summary, noAutoFrom, onClose, onDone }: { init: { kind: Kind; amount: number; desc: string; period?: string | null }; summary: Sum[]; noAutoFrom?: string; onClose: () => void; onDone: () => void }) {
  const { cashOpts, bankOpts } = useCashOptions();
  const [kind, setKind] = useState<Kind>(init.kind);
  const [period, setPeriod] = useState(init.period ?? '');
  const [amount, setAmount] = useState<number | null>(init.amount > 0 ? init.amount : null);
  const [cash, setCash] = useState<string | null>('1121');
  const [bankId, setBankId] = useState<number | null>(null);
  const [date, setDate] = useState<string | null>(isoToday());
  const [desc, setDesc] = useState(init.desc);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const isBank = !!cash?.startsWith('112');
  const s = summary.find((x) => x.kind === kind);
  const auto = autoApplied(noAutoFrom, date, s?.immediate);
  /** Chưa chọn kỳ: chọn sẵn kỳ còn nợ có hạn sớm nhất (sửa được). */
  function pickEarliest(list: TaxPeriod[]) {
    if (period) return;
    const p = list.filter((x) => x.unpaid > 0 && x.due).sort((a, b) => a.due!.localeCompare(b.due!))[0];
    if (p) { setPeriod(p.key); setAmount(p.unpaid); }
  }
  async function go() {
    setErr('');
    if (!amount || amount <= 0) return setErr('Chưa nhập số tiền.');
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string }>('/tax/payments', { kind, amount, date, cash_account: cash, bank_account_id: isBank ? bankId : null, description: desc.trim() || null,
        period_type: period ? period[0] : null, period_end: period ? period.slice(2) : null });
      toast(`Đã lập ${r.voucher_no} — ${fmtMoney(amount)}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Nộp thuế" onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Nợ {s?.account} / Có {cash ?? ''} · {isBank ? 'giấy báo nợ' : 'phiếu chi'} ghi sổ ngay</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Loại thuế</span><select className="inp" value={kind} onChange={(e) => { const k = e.target.value as Kind; setKind(k); setAmount(summary.find((x) => x.kind === k)?.unpaid || null); setDesc(''); setPeriod(''); }}>
          {summary.filter((x) => x.used || x.kind === kind || x.kind === 'other' || x.kind.startsWith('contractor_')).map((x) => <option key={x.kind} value={x.kind}>{x.kind_name} (TK {x.account})</option>)}
        </select></label>
        <label className="fld span2"><span>Kỳ tính thuế</span><TaxPeriodSelect kind={kind} value={period} auto={auto} onLoaded={pickEarliest} onChange={(k, p) => { setPeriod(k); if (p && p.unpaid > 0) setAmount(p.unpaid); }} /></label>
        <label className="fld"><span>Số tiền</span><MoneyInput value={amount} onChange={setAmount} /></label>
        <label className="fld"><span>Ngày nộp</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>TK tiền</span><Combo value={cash} options={cashOpts} showValue dropdownWidth={320} onChange={(v) => { setCash(v); setBankId(null); }} /></label>
        {isBank ? <label className="fld span2"><span>Tài khoản ngân hàng</span><Combo value={bankId ? String(bankId) : null} options={bankOpts(cash)} dropdownWidth={360} onChange={(v) => setBankId(v ? Number(v) : null)} /></label>
          : <span className="span2" />}
        <label className="fld span3"><span>Diễn giải</span><input className="inp" value={desc} placeholder={`Nộp ${s ? lower(s.kind_name) : 'thuế'}`} onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      {s && <p className="muted small">{s.kind_name}: còn nợ {fmtMoney(s.unpaid)}{s.overdue > 0 ? `, trong đó quá hạn ${fmtMoney(s.overdue)}` : ''}. Ghi kỳ thì tiền nộp trừ đúng kỳ đó; {auto ? 'không ghi thì trừ vào kỳ có hạn nộp sớm nhất trước' : 'không ghi thì chưa trừ vào kỳ nào, phải ghi sau ở Chứng từ nộp thuế'}.</p>}
    </Dialog>
  );
}

/** Ghi nhận tiền chậm nộp: số gợi ý = tiền chậm nộp ước tính của loại thuế; sửa theo thông báo của cơ quan thuế. Nợ 811 / Có 3339. */
function LateDialog({ summary, asOf, onClose, onDone }: { summary: Sum[]; asOf: string; onClose: () => void; onDone: () => void }) {
  // Tiền chậm nộp ước tính chỉ có ở loại thuế theo kỳ (khâu nhập khẩu, phí: theo thông báo — ghi trực tiếp).
  const kinds = summary.filter((s) => !s.immediate && s.used);
  const first = kinds.find((s) => s.interest > 0) ?? kinds[0];
  const [kind, setKind] = useState<Kind>(first?.kind ?? 'vat');
  const [amount, setAmount] = useState<number | null>(first?.interest || null);
  const [date, setDate] = useState<string | null>(asOf.slice(0, 10));
  const [desc, setDesc] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function go() {
    setErr('');
    if (!amount || amount <= 0) return setErr('Chưa nhập số tiền.');
    setBusy(true);
    try {
      const r = await post<{ voucher_no: string }>('/tax/late-interest', { kind, amount: Math.round(amount), date, description: desc.trim() || null });
      toast(`Đã lập ${r.voucher_no} — ${fmtMoney(amount)}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Ghi nhận tiền chậm nộp" onClose={onClose} width={600}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Phiếu kế toán Nợ 811 / Có 3339, ghi sổ ngay</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={go}>Lập và ghi sổ</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Tiền chậm nộp của</span><select className="inp" value={kind} onChange={(e) => {
          const k = e.target.value as Kind; setKind(k); setAmount(kinds.find((x) => x.kind === k)?.interest || null);
        }}>{kinds.map((x) => <option key={x.kind} value={x.kind}>{x.kind_name}</option>)}</select></label>
        <label className="fld"><span>Số tiền</span><MoneyInput value={amount} onChange={setAmount} /></label>
        <label className="fld"><span>Ngày ghi nhận</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span3"><span>Diễn giải</span><input className="inp" value={desc} placeholder="VD: Tiền chậm nộp theo thông báo số …/TB-CT ngày …" onChange={(e) => setDesc(e.target.value)} /></label>
      </div>
      <p className="muted small">Số gợi ý là tiền chậm nộp ước tính tính đến ngày xem ({fmtMoney(kinds.find((x) => x.kind === kind)?.interest ?? 0)}) — sửa theo thông báo của
        cơ quan thuế. Khoản này là chi phí không được trừ khi tính thuế TNDN (Gợi ý từ sổ sách ở màn Thuế TNDN tự nhận). Nộp bằng nút Nộp thuế, loại "Phí, lệ phí,
        tiền chậm nộp".</p>
    </Dialog>
  );
}
