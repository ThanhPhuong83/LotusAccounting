import { useEffect, useMemo, useState } from 'react';
import { BadgeCheck, Plus, Printer, Trash2, Undo2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { ReportFrame, presetRange, useReport, type Range } from '../reports/ReportFrame';

type BizType = { code: string; name: string; vat_rate: number; cit_rate: number; note: string | null };
type CtRow = {
  id: number; doc_date: string; voucher_id: number | null; voucher_no: string | null; partner_name: string; tax_code: string | null; contract_no: string | null;
  description: string | null; business_name: string; method: 'gross' | 'net'; amount: number; vat_rate: number; cit_rate: number; vat_revenue: number;
  vat: number; cit_revenue: number; cit: number; net_payable: number; expense_account: string; deduct_vat: boolean;
  currency: string; exchange_rate: number; amount_fc: number | null; net_payable_fc: number | null;
  deduct_status: 'none' | 'now' | 'pending' | 'done'; deduct_date: string | null; tax_receipt_no: string | null; deduct_voucher_no: string | null;
};
type Preview = { vat_revenue: number; vat: number; cit_revenue: number; cit: number; net_payable: number; total_tax: number;
  currency: string; exchange_rate: number; amount_vnd: number; net_payable_fc: number | null };

/**
 * Thuế nhà thầu nước ngoài (bên Việt Nam khấu trừ, nộp thay): lập khoản thanh toán cho nhà thầu → chứng từ NT ghi sổ ngay
 * (chi phí, thuế GTGT được khấu trừ, phải trả nhà thầu; khấu trừ thuế GTGT 33311, TNDN 3334); in tờ khai 01/NTNN theo kỳ.
 */
export function ContractorTaxScreen() {
  const [params, setParams] = useState<Range>(presetRange('month'));
  const [adding, setAdding] = useState(false);
  const [sel, setSel] = useState<CtRow | null>(null);
  const [deducting, setDeducting] = useState(false);
  const { data, loading, ranAt, run } = useReport(() => get<CtRow[]>('/contractor-taxes', { from: params.from, to: params.to }));
  useEffect(() => {
    run();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const canPost = can('voucher.post');
  const rows = data ?? [];
  const cols = useMemo<Column<CtRow>[]>(() => [
    { key: 'doc_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Chứng từ', width: 112, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'partner_name', title: 'Nhà thầu', width: 190 },
    { key: 'contract_no', title: 'Hợp đồng', width: 100 },
    { key: 'business_name', title: 'Ngành nghề', width: 200 },
    { key: 'method', title: 'Cách tính', width: 110, value: (r) => (r.method === 'gross' ? 'Giá gồm thuế' : 'Giá thực nhận') },
    { key: 'vat_revenue', title: 'Doanh thu tính GTGT', type: 'money', width: 128, total: true },
    { key: 'vat', title: 'Thuế GTGT', type: 'money', width: 112, total: true },
    { key: 'cit_revenue', title: 'Doanh thu tính TNDN', type: 'money', width: 128, total: true },
    { key: 'cit', title: 'Thuế TNDN', type: 'money', width: 112, total: true },
    { key: 'net_payable', title: 'Trả nhà thầu (VNĐ)', type: 'money', width: 128, total: true },
    { key: 'net_payable_fc', title: 'Trả nhà thầu (nguyên tệ)', width: 150, align: 'right',
      value: (r) => (r.net_payable_fc != null ? `${fmtMoney(r.net_payable_fc, 2)} ${r.currency}` : '') },
    { key: 'exchange_rate', title: 'Tỷ giá', width: 90, align: 'right', value: (r) => (r.currency !== 'VND' ? fmtMoney(r.exchange_rate, 2) : '') },
    { key: 'deduct_status', title: 'Khấu trừ GTGT', width: 190, value: (r) => ({ none: 'Không khấu trừ', now: 'Khi lập chứng từ',
      pending: 'Chờ nộp thuế', done: `Đã khấu trừ ${fmtDate(r.deduct_date)} (${r.tax_receipt_no ?? ''})` })[r.deduct_status],
      cellClass: (r) => (r.deduct_status === 'pending' ? 'text-warn' : undefined) },
    { key: 'expense_account', title: 'TK chi phí', width: 80, align: 'center' },
  ], []);
  async function remove() {
    if (!sel) return;
    if (!(await confirmDialog(`Xoá khoản thuế nhà thầu ${sel.partner_name} ngày ${fmtDate(sel.doc_date)} và chứng từ ${sel.voucher_no ?? ''}?`))) return;
    try {
      await del(`/contractor-taxes/${sel.id}`);
      toast('Đã xoá.');
      setSel(null);
      run();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function undeduct() {
    if (!sel || !(await confirmDialog(`Bỏ khấu trừ thuế GTGT của ${sel.partner_name} (chứng từ ${sel.deduct_voucher_no ?? ''})?`))) return;
    try {
      await del(`/contractor-taxes/${sel.id}/deduct`);
      toast('Đã bỏ khấu trừ.');
      setSel(null);
      run();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const total = rows.reduce((s, r) => s + r.vat + r.cit, 0);
  return (
    <ReportFrame screenKey="tax/contractor" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      actions={<>
        <button className="btn btn-primary" disabled={!canPost} onClick={() => setAdding(true)}><Plus size={14} /> Thêm</button>
        <button className="btn" disabled={!canPost || !sel} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <button className="btn" disabled={!canPost || sel?.deduct_status !== 'pending'} onClick={() => setDeducting(true)}
          title="Đã nộp thuế GTGT thay nhà thầu: ghi Nợ 1331 / Có 331 theo chứng từ nộp thuế"><BadgeCheck size={14} /> Ghi khấu trừ</button>
        <button className="btn" disabled={!canPost || sel?.deduct_status !== 'done'} onClick={undeduct}><Undo2 size={14} /> Bỏ khấu trừ</button>
        <button className="btn" disabled={!params.from || !params.to}
          onClick={() => openPdf(`/contractor-taxes/declaration-pdf?from=${params.from}&to=${params.to}`, `To_khai_01NTNN_${params.from}_${params.to}.pdf`)}>
          <Printer size={14} /> Tờ khai 01/NTNN
        </button>
      </>}>
      <div className="report-head">
        <h2>THUẾ NHÀ THẦU NƯỚC NGOÀI</h2>
        <div className="muted">
          Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)} · bên Việt Nam khấu trừ, nộp thay theo tỷ lệ % trên doanh thu ·
          tổng thuế phải nộp <b>{fmtMoney(total)}</b> · thuế GTGT nộp thay không lên thuế đầu ra của tờ khai 01/GTGT (phần được khấu trừ lên bảng kê mua vào)
        </div>
      </div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} totalsOnTop loading={loading} onSelect={(r) => setSel(r ?? null)}
        onOpen={(r) => r.voucher_id && printVoucher(r.voucher_id)}
        storageKey="tax/contractor" exportName={`Thue nha thau ${params.from}_${params.to}`} emptyText="Chưa có khoản thuế nhà thầu trong kỳ" />
      {adding && <ContractorTaxDialog onClose={() => setAdding(false)} onDone={() => { setAdding(false); run(); }} />}
      {deducting && sel && <DeductDialog row={sel} onClose={() => setDeducting(false)} onDone={() => { setDeducting(false); setSel(null); run(); }} />}
    </ReportFrame>
  );
}

function ContractorTaxDialog({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const partners = useCatalog('partners');
  const accounts = useCatalog('accounts');
  const currencies = useCatalog('currencies');
  const [currency, setCurrency] = useState<string | null>('VND');
  const [rate, setRate] = useState<number | null>(1);
  const [types, setTypes] = useState<BizType[]>([]);
  const [date, setDate] = useState<string | null>(isoToday());
  const [partnerId, setPartnerId] = useState<string | null>(null);
  const [contract, setContract] = useState('');
  const [desc, setDesc] = useState('');
  const [type, setType] = useState('service');
  const [method, setMethod] = useState<'gross' | 'net'>('gross');
  const [amount, setAmount] = useState<number | null>(null);
  const [vatRate, setVatRate] = useState<number | null>(5);
  const [citRate, setCitRate] = useState<number | null>(5);
  const [expense, setExpense] = useState<string | null>('6427');
  const [deduct, setDeduct] = useState(true);
  const [deductWhen, setDeductWhen] = useState<'now' | 'paid'>('now');
  const [preview, setPreview] = useState<Preview | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<BizType[]>('/contractor-taxes/types').then(setTypes, () => undefined);
  }, []);
  const partnerOpts = useMemo<ComboOption[]>(
    () => partners.filter((p) => p.is_active && p.is_supplier).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const accOpts = useMemo<ComboOption[]>(
    () => accounts.filter((a) => a.is_active && a.is_detail && /^(15|2|6|8)/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const biz = types.find((t) => t.code === type);
  const foreign = !!currency && currency !== 'VND';
  const curOpts = useMemo<ComboOption[]>(() => currencies.filter((c) => c.kind !== 'gold').map((c) => ({ value: c.code.trim(), code: c.code.trim(), label: c.name })),
    [currencies]);
  // Tỷ giá theo ngày của loại tiền (sửa được).
  useEffect(() => {
    if (!foreign || !date) { setRate(1); return; }
    get<{ rate: number | null }>('/exchange-rates/at', { currency, date }).then((r) => setRate(r.rate ?? null), () => undefined);
  }, [currency, date, foreign]);
  useEffect(() => {
    if (!amount || amount <= 0 || vatRate == null || citRate == null || (foreign && !rate)) { setPreview(null); return; }
    const t = setTimeout(() => {
      post<Preview>('/contractor-taxes/preview', { method, amount, vat_rate: vatRate, cit_rate: citRate, currency, exchange_rate: foreign ? rate : 1 })
        .then((p) => { setPreview(p); setErr(''); }, (e) => { setPreview(null); setErr(errorText(e)); });
    }, 250);
    return () => clearTimeout(t);
  }, [method, amount, vatRate, citRate, currency, rate, foreign]);
  function pickType(code: string) {
    setType(code);
    const t = types.find((x) => x.code === code);
    if (t) { setVatRate(t.vat_rate); setCitRate(t.cit_rate); }
  }
  async function save() {
    if (!date || !partnerId || !amount || !expense) { setErr('Nhập ngày, nhà thầu, số tiền và TK chi phí.'); return; }
    setBusy(true);
    try {
      const r = await post<{ id: number; voucher_id: number }>('/contractor-taxes', {
        date, partner_id: Number(partnerId), contract_no: contract || null, description: desc || null, business_type: type, method, amount,
        vat_rate: vatRate ?? 0, cit_rate: citRate ?? 0, expense_account: expense, deduct_vat: deduct, deduct_when: deductWhen, currency, exchange_rate: foreign ? rate : 1,
      });
      toast('Đã lập chứng từ thuế nhà thầu.');
      onDone();
      void r;
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Khoản thanh toán cho nhà thầu nước ngoài" onClose={onClose} width={720}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || !preview} onClick={save}>Lập chứng từ</button>
      </>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Nhà thầu (nhà cung cấp)<i className="req">*</i></span>
          <Combo value={partnerId} options={partnerOpts} onChange={setPartnerId} showValue dropdownWidth={420} placeholder="Chọn nhà thầu…" /></label>
        <label className="fld"><span>Số hợp đồng</span><input className="inp" value={contract} onChange={(e) => setContract(e.target.value)} /></label>
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={desc} placeholder="Mặc định: Thuế nhà thầu nước ngoài - tên nhà thầu"
          onChange={(e) => setDesc(e.target.value)} /></label>
        <label className="fld span3"><span>Ngành nghề tính thuế</span>
          <select className="inp" value={type} onChange={(e) => pickType(e.target.value)}>
            {types.map((t) => <option key={t.code} value={t.code}>{t.name} — GTGT {t.vat_rate}%, TNDN {t.cit_rate}%</option>)}
          </select>
          {biz?.note && <small className="muted">{biz.note}</small>}
        </label>
      </div>
      <div className="seg-row" style={{ margin: '10px 0' }}>
        <label><input type="radio" checked={method === 'gross'} onChange={() => setMethod('gross')} /> Giá hợp đồng đã gồm thuế (nhà thầu chịu thuế)</label>
        <label><input type="radio" checked={method === 'net'} onChange={() => setMethod('net')} /> Giá nhà thầu thực nhận (bên Việt Nam chịu thuế)</label>
      </div>
      <div className="form-grid">
        <label className="fld"><span>Loại tiền hợp đồng</span>
          <Combo value={currency} options={curOpts} showValue dropdownWidth={260} onChange={(v) => setCurrency(v ?? 'VND')} /></label>
        {foreign && <label className="fld"><span>Tỷ giá quy đổi<i className="req">*</i></span><MoneyInput value={rate} decimals={2} onChange={setRate} /></label>}
        <label className="fld"><span>{method === 'gross' ? `Giá trị hợp đồng (${currency ?? 'VND'})` : `Số nhà thầu thực nhận (${currency ?? 'VND'})`}<i className="req">*</i></span>
          <MoneyInput value={amount} decimals={foreign ? 2 : 0} onChange={setAmount} /></label>
        <label className="fld"><span>Tỷ lệ % GTGT trên doanh thu</span><MoneyInput value={vatRate} onChange={setVatRate} decimals={3} /></label>
        <label className="fld"><span>Tỷ lệ % TNDN</span><MoneyInput value={citRate} onChange={setCitRate} decimals={3} /></label>
        <label className="fld"><span>TK chi phí / tài sản<i className="req">*</i></span>
          <Combo value={expense} options={accOpts} onChange={setExpense} showValue dropdownWidth={360} /></label>
        <label className="fld span2"><span>&nbsp;</span>
          <span><input type="checkbox" checked={deduct} onChange={(e) => setDeduct(e.target.checked)} /> Thuế GTGT nộp thay được khấu trừ (Nợ 1331)</span></label>
        {deduct && (
          <label className="fld span3"><span>Thời điểm khấu trừ</span>
            <span className="seg-row">
              <label><input type="radio" checked={deductWhen === 'now'} onChange={() => setDeductWhen('now')} /> Ngay khi lập chứng từ</label>
              <label title="Đúng căn cứ khấu trừ: chứng từ nộp thuế. Chứng từ này chưa ghi Nợ 1331; sau khi nộp thuế bấm Ghi khấu trừ">
                <input type="radio" checked={deductWhen === 'paid'} onChange={() => setDeductWhen('paid')} /> Khi đã nộp thuế (ghi khấu trừ sau theo chứng từ nộp thuế)</label>
            </span></label>
        )}
      </div>
      {preview && (
        <table className="mini-table">
          <tbody>
            <tr><td>Doanh thu tính thuế GTGT</td><td className="num">{fmtMoney(preview.vat_revenue)}</td><td>Thuế GTGT ({vatRate}%) — Có 33311</td><td className="num b">{fmtMoney(preview.vat)}</td></tr>
            <tr><td>Doanh thu tính thuế TNDN</td><td className="num">{fmtMoney(preview.cit_revenue)}</td><td>Thuế TNDN ({citRate}%) — Có 3334</td><td className="num b">{fmtMoney(preview.cit)}</td></tr>
            <tr>
              <td>{deduct && preview.vat > 0 ? `Chi phí Nợ ${expense ?? ''}` : `Chi phí Nợ ${expense ?? ''} (gồm thuế GTGT)`}</td>
              <td className="num">{fmtMoney(deduct ? preview.vat_revenue - preview.vat : preview.vat_revenue)}</td>
              <td>Còn phải trả nhà thầu (331)</td><td className="num b">{fmtMoney(preview.net_payable)}
                {preview.net_payable_fc != null && <div className="muted small">= {fmtMoney(preview.net_payable_fc, 2)} {preview.currency}</div>}</td>
            </tr>
            {foreign && (
              <tr className="muted"><td colSpan={4}>Quy đổi {fmtMoney(amount ?? 0, 2)} {currency} × {fmtMoney(rate ?? 0, 2)} = {fmtMoney(preview.amount_vnd)} VNĐ; thuế tính trên
                VNĐ quy đổi; phải trả nhà thầu theo dõi bằng {currency} (đánh giá lại cuối kỳ).</td></tr>
            )}
          </tbody>
        </table>
      )}
    </Dialog>
  );
}

/** Ghi khấu trừ thuế GTGT nộp thay khi đã nộp thuế: ngày nộp + số chứng từ nộp thuế (lên bảng kê mua vào kỳ nộp). */
function DeductDialog({ row, onClose, onDone }: { row: CtRow; onClose: () => void; onDone: () => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [receipt, setReceipt] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  async function save() {
    if (!date || !receipt.trim()) return setErr('Nhập ngày nộp thuế và số chứng từ nộp thuế.');
    setBusy(true);
    try {
      await post(`/contractor-taxes/${row.id}/deduct`, { date, receipt_no: receipt.trim() });
      toast('Đã ghi khấu trừ thuế GTGT nộp thay.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Ghi khấu trừ thuế GTGT nộp thay — ${row.partner_name}`} onClose={onClose} width={560}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Nợ 1331 / Có 331: {fmtMoney(row.vat)} — lên bảng kê mua vào kỳ của ngày nộp.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Ghi khấu trừ</button>
      </>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày nộp thuế<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Số chứng từ nộp thuế (giấy nộp tiền vào NSNN)<i className="req">*</i></span>
          <input className="inp" value={receipt} maxLength={50} onChange={(e) => setReceipt(e.target.value)} /></label>
      </div>
    </Dialog>
  );
}
