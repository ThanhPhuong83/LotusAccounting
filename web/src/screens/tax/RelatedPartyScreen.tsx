import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, FileText, ListFilter, Lock, Pencil, Plus, RefreshCw, Save, Trash2, Undo2, Unlock } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { MoneyInput, DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, promptText, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import { ExportOnly } from '../../components/ExportOnly';

// ================================================================ Giao dịch liên kết — Phụ lục I Nghị định 255/2026/NĐ-CP (166)
// Danh mục bên liên kết (gắn đối tượng), thiết lập (ánh xạ TK, tham số), kê khai năm: Mục I–IV, khống chế lãi vay 30% + chuyển kỳ, miễn trừ Điều 20,
// chốt → điều chỉnh 03/TNDN (B4 / B6 / B11).

type Opt = { code: string; name: string };
type Meta = {
  decree: string; first_year: number; forms: { letter: string; text: string }[]; categories: Opt[]; methods: Opt[]; sectors: Opt[]; cap_exempt: Opt[];
  profit_input_rows: string[];
};
type Party = {
  id: number; code: string; name: string; country: string; tax_code: string | null; no_tax_code_reason: string | null; is_individual: boolean; forms: string[];
  valid_from: string | null; valid_to: string | null; cit_rate: number | null; has_incentive: boolean; note: string | null; is_active: boolean;
  partners: { id: number; code: string; name: string }[];
};
type Cell = {
  party_id: number; party_name: string; category: string; category_name: string; sale: number; sale_arm: number | null; sale_diff: number | null;
  sale_method: string | null; purchase: number; purchase_arm: number | null; purchase_diff: number | null; purchase_method: string | null; profit: number | null;
  collection: number | null; apa: boolean;
};
type Dossier = {
  party_id: number; category: string; sale_arm: number | null; sale_method: string | null; purchase_arm: number | null; purchase_method: string | null;
  collection: number | null; apa: boolean;
};
type Rate = { label: string; hs: number | null; apa: number | null; actual: number | null };
type ProfitRow = { code: string; name: string; c3: number | null; c4: number | null; c5: number | null; c6: number | null; bold: boolean; is_rate: boolean };
type Decl = {
  year: number; decree: string; exists: boolean; settlement_voucher: string | null;
  declaration: {
    sector: string | null; has_intangible: boolean; company_incentive: boolean; apa: boolean; ex1: boolean; ex2a: boolean; ex2b: boolean; ex2c: boolean;
    include_b4: boolean; include_b6: boolean; include_b11: boolean; status: 'draft' | 'confirmed'; confirmed_at: string | null; confirmed_by_name: string | null;
    profit_inputs: Record<string, (number | null)[]>; rates: Rate[];
  };
  parties: { id: number; code: string; name: string; country: string; tax_code: string | null; no_tax_code_reason: string | null; forms: string[]; cit_rate: number | null; has_incentive: boolean; has_tx: boolean }[];
  cells: Cell[]; dossier: Dossier[];
  totals: { book_sale: number; book_purchase: number; rpt_total: number; total_revenue: number; total_cost: number };
  interest: {
    applies: boolean; note: string | null; interest: number; interest_exempt: number; interest_income: number; depreciation: number; ebitda: number; net_subject: number;
    cap: number; cap_percent: number; disallowed: number; deductible: number; room: number; carry_in: number; used_total: number; ratio14: number | null; ratio16: number | null;
    carry: { origin: number; amount: number; used_before: number; remaining: number; last_year: number; used_now: number }[];
  };
  exemptions: { key: 'ex1' | 'ex2a' | 'ex2b' | 'ex2c'; met: boolean; reason: string; label: string }[];
  margin: number | null; company_rate: number | null; profit: ProfitRow[];
  cit: { b4: number; b6: number; b11: number; arm_adjust: number; disallowed: number; carry_used: number };
  warnings: string[]; drift: string[];
};
type Tx = {
  line_id: number; voucher_id: number; voucher_type: string; voucher_no: string; date: string; account: string; contra: string; party_id: number; party_name: string;
  side: 'sale' | 'purchase'; category: string | null; category_name: string; map_category: string | null; overridden: boolean; reason: string | null; amount: number;
  description: string | null;
};
type MapRow = { side: 'sale' | 'purchase'; prefix: string; category: string | null };
type Settings = {
  is_credit_or_insurance: boolean; interest_expense_accounts: string[]; interest_expense_contra: string[]; interest_income_accounts: string[];
  purchase_contra: string[]; sale_contra: string[]; cap_percent: number; carry_years: number; ex2a_revenue: number; ex2a_rpt: number; ex2c_revenue: number;
  margin_distribution: number; margin_production: number; margin_processing: number;
};
type Opening = { origin_year: number; amount: number; note: string | null };

const SIDE: Record<string, string> = { sale: 'Bán ra / thu', purchase: 'Mua vào / chi' };
const EX_KEYS = ['ex1', 'ex2a', 'ex2b', 'ex2c'] as const;

function useMeta() {
  const [meta, setMeta] = useState<Meta | null>(null);
  useEffect(() => { get<Meta>('/rpt/meta').then(setMeta, (e) => toast(errorText(e), 'error')); }, []);
  return meta;
}

export function RelatedPartyScreen() {
  const [tab, setTab] = useState<'decl' | 'parties' | 'settings'>('decl');
  const meta = useMeta();
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="rpt-tabs">
          <button className={tab === 'decl' ? 'on' : ''} onClick={() => setTab('decl')}>Kê khai năm (Phụ lục I)</button>
          <button className={tab === 'parties' ? 'on' : ''} onClick={() => setTab('parties')}>Bên liên kết</button>
          <button className={tab === 'settings' ? 'on' : ''} onClick={() => setTab('settings')}>Thiết lập</button>
        </div>
        <span className="grow" />
        <span className="muted small">{meta?.decree ?? ''}</span>
      </div>
      {meta && (tab === 'decl' ? <DeclarationTab meta={meta} /> : tab === 'parties' ? <PartiesTab meta={meta} /> : <SettingsTab meta={meta} />)}
    </div>
  );
}

// ---------------------------------------------------------------- kê khai năm

type Form = {
  sector: string | null; has_intangible: boolean; company_incentive: boolean; apa: boolean; ex1: boolean; ex2a: boolean; ex2b: boolean; ex2c: boolean;
  include_b4: boolean; include_b6: boolean; include_b11: boolean; profit_inputs: Record<string, (number | null)[]>; rates: Rate[]; dossier: Dossier[];
};

function toForm(d: Decl): Form {
  const x = d.declaration;
  return {
    sector: x.sector, has_intangible: x.has_intangible, company_incentive: x.company_incentive, apa: x.apa, ex1: x.ex1, ex2a: x.ex2a, ex2b: x.ex2b, ex2c: x.ex2c,
    include_b4: d.exists ? x.include_b4 : true, include_b6: d.exists ? x.include_b6 : true, include_b11: d.exists ? x.include_b11 : true,
    profit_inputs: x.profit_inputs ?? {}, rates: x.rates ?? [], dossier: d.dossier.map((r) => ({ ...r, sale_arm: num(r.sale_arm), purchase_arm: num(r.purchase_arm), collection: num(r.collection) })),
  };
}
const num = (v: unknown) => (v == null ? null : Number(v));

function DeclarationTab({ meta }: { meta: Meta }) {
  const thisYear = new Date().getFullYear();
  const years = useMemo(() => {
    const last = Math.max(thisYear + 1, meta.first_year);
    return Array.from({ length: last - meta.first_year + 1 }, (_, k) => last - k);
  }, [meta, thisYear]);
  const [year, setYear] = useState(() => Math.max(meta.first_year, new Date().getMonth() <= 3 ? thisYear - 1 : thisYear));
  const [data, setData] = useState<Decl | null>(null);
  const [form, setForm] = useState<Form | null>(null);
  const [dirty, setDirty] = useState(false);
  const [loading, setLoading] = useState(false);
  const [view, setView] = useState<'s3' | 's4' | 'interest'>('s3');
  const [cellEdit, setCellEdit] = useState<Cell | null>(null);
  const [txFor, setTxFor] = useState<{ party?: number; category?: string; title: string } | null>(null);
  const [sel, setSel] = useState<Cell | null>(null);
  const editable = can('voucher.edit');

  const load = useCallback(() => {
    setLoading(true);
    get<Decl>('/rpt/declaration', { year }).then((d) => { setData(d); setForm(toForm(d)); setDirty(false); }, (e) => { setData(null); toast(errorText(e), 'error'); })
      .finally(() => setLoading(false));
  }, [year]);
  useEffect(() => load(), [load]);

  const confirmed = data?.declaration.status === 'confirmed';
  const canEdit = editable && !confirmed;
  const limited = !!form && (form.ex2a || form.ex2c);
  const set = (patch: Partial<Form>) => { if (form) { setForm({ ...form, ...patch }); setDirty(true); } };
  const methodName = useMemo(() => new Map(meta.methods.map((m) => [m.code, m.name])), [meta]);

  async function save(quiet = false) {
    if (!form) return false;
    try {
      await put(`/rpt/declaration/${year}`, form);
      if (!quiet) toast('Đã lưu kê khai.');
      load();
      return true;
    } catch (e) { toast(errorText(e), 'error'); return false; }
  }
  async function confirm() {
    if (!data || !form) return;
    if (dirty && !(await save(true))) return;
    const d = await get<Decl>('/rpt/declaration', { year });
    const c = d.cit;
    if (!(await confirmDialog(<>
      Chốt kê khai giao dịch liên kết năm {year}. Phần mềm lập các dòng điều chỉnh quyết toán thuế TNDN năm {year} (quý 4):
      <ul>
        <li>B4 — chi phí lãi vay không được trừ: <b>{fmtMoney(c.b4)}</b>{!form.include_b4 && ' (đã bỏ chọn — không đưa vào)'}</li>
        <li>B6 — điều chỉnh tăng do xác định giá giao dịch liên kết: <b>{fmtMoney(c.b6)}</b>{!form.include_b6 && ' (đã bỏ chọn)'}</li>
        <li>B11 — chi phí lãi vay năm trước được trừ thêm: <b>{fmtMoney(c.b11)}</b>{!form.include_b11 && ' (đã bỏ chọn)'}</li>
      </ul>
      Số lãi vay không được trừ {fmtMoney(c.disallowed)} được chuyển sang các năm sau (tối đa 5 năm liên tục) theo khoản 3 Điều 16.
      {d.warnings.length > 0 && <div className="text-warn" style={{ marginTop: 8 }}>Còn {d.warnings.length} cảnh báo — xem trước khi chốt.</div>}
    </>, { title: `Chốt kê khai năm ${year}`, okText: 'Chốt' }))) return;
    try {
      const r = await post<{ b4: number; b6: number; b11: number }>(`/rpt/declaration/${year}/confirm`);
      toast(`Đã chốt: B4 ${fmtMoney(r.b4)}, B6 ${fmtMoney(r.b6)}, B11 ${fmtMoney(r.b11)}.`);
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function unconfirm() {
    const reason = await promptText(<>Bỏ chốt kê khai năm {year}: xoá các dòng điều chỉnh 03/TNDN do kê khai lập và số lãi vay năm trước đã trừ của năm {year}.</>,
      { title: 'Bỏ chốt kê khai', label: 'Lý do', minLength: 10, maxLength: 500, okText: 'Bỏ chốt', danger: true });
    if (!reason) return;
    try { await post(`/rpt/declaration/${year}/unconfirm`, { reason }); toast('Đã bỏ chốt.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function exportFile(format: 'xlsx' | 'pdf') {
    try { await download(`/rpt/declaration/${year}/export?format=${format}`, `Phu luc I GDLK ${year}.${format}`); } catch (e) { toast(errorText(e), 'error'); }
  }

  const dossierOf = (c: Cell) => form?.dossier.find((d) => d.party_id === c.party_id && d.category === c.category);
  const cellCols = useMemo<Column<Cell>[]>(() => [
    { key: 'category', title: 'Dòng', width: 56 },
    { key: 'category_name', title: 'Loại giao dịch', width: 230 },
    { key: 'party_name', title: 'Bên liên kết', width: 190 },
    { key: 'sale', title: '(3) Bán ra / thu theo sổ', type: 'money', width: 135, total: true },
    { key: 'sale_arm', title: '(4) Theo giá độc lập', type: 'money', width: 125 },
    { key: 'sale_diff', title: '(5) Chênh lệch', type: 'money', width: 110, total: true },
    { key: 'sale_method', title: '(6) PP', width: 64, render: (r) => <span title={r.sale_method ? methodName.get(r.sale_method) : undefined}>{r.sale_method ?? ''}</span> },
    { key: 'purchase', title: '(7) Mua vào / chi theo sổ', type: 'money', width: 135, total: true },
    { key: 'purchase_arm', title: '(8) Theo giá độc lập', type: 'money', width: 125 },
    { key: 'purchase_diff', title: '(9) Chênh lệch', type: 'money', width: 110, total: true },
    { key: 'purchase_method', title: '(10) PP', width: 64, render: (r) => <span title={r.purchase_method ? methodName.get(r.purchase_method) : undefined}>{r.purchase_method ?? ''}</span> },
    { key: 'profit', title: '(11) Điều chỉnh LN', type: 'money', width: 120, total: true, cellClass: (r) => ((r.profit ?? 0) < 0 ? 'text-warn' : undefined) },
    { key: 'collection', title: '(12) Thu hộ / chi hộ', type: 'money', width: 120, total: true },
    { key: 'apa', title: '(13) APA', width: 56, value: (r) => (r.apa ? '✓' : '') },
  ], [methodName]);

  if (!data || !form) return <div className="pad muted">{loading ? 'Đang tính…' : ''}</div>;
  const ex = new Map(data.exemptions.map((e) => [e.key, e]));
  const it = data.interest;
  const kpi = (label: string, v: number | null, hint?: string, cls?: string) => (
    <div className="kpi" style={{ cursor: 'default' }}>
      <div className="kpi-label muted small">{label}</div>
      <b className={cls} style={{ fontSize: 17 }}>{v == null ? '—' : fmtMoney(v)}</b>
      {hint && <div className="muted small">{hint}</div>}
    </div>
  );

  return (
    <div style={{ flex: 1, minHeight: 0, overflow: 'auto', display: 'flex', flexDirection: 'column', gap: 8 }}>
      <div className="toolbar">
        <label className="tb-field">Năm <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))} data-testid="rpt-year">
          {years.map((y) => <option key={y} value={y}>{y}</option>)}
        </select></label>
        <button className="btn" onClick={load} disabled={loading}><RefreshCw size={14} /> Tính lại</button>
        {canEdit && <button className="btn btn-primary" onClick={() => void save()} disabled={!dirty} data-testid="rpt-save"><Save size={14} /> Lưu</button>}
        {editable && !confirmed && <button className="btn" onClick={() => void confirm()} data-testid="rpt-confirm"><Lock size={14} /> Chốt → 03/TNDN</button>}
        {editable && confirmed && <button className="btn" onClick={() => void unconfirm()} data-testid="rpt-unconfirm"><Unlock size={14} /> Bỏ chốt</button>}
        <button className="btn" onClick={() => setTxFor({ title: 'Toàn bộ giao dịch liên kết theo sổ' })}><ListFilter size={14} /> Giao dịch theo sổ</button>
        <button className="btn" onClick={() => setTxFor({ category: 'none', title: 'Giao dịch với bên liên kết không tính vào Mục III' })}>Giao dịch không tính</button>
        <span className="grow" />
        <span className={'badge ' + (confirmed ? 'badge-ok' : '')} data-testid="rpt-status">
          {confirmed ? <><CheckCircle2 size={13} /> Đã chốt {data.declaration.confirmed_at ? fmtDateTime(data.declaration.confirmed_at) : ''} · {data.declaration.confirmed_by_name ?? ''}</>
            : data.exists ? 'Bản nháp đã lưu' : 'Chưa lưu kê khai'}
        </span>
        <ExportOnly><button className="btn" onClick={() => void exportFile('xlsx')}><Download size={14} /> Excel</button>
        <button className="btn" onClick={() => void exportFile('pdf')}><FileText size={14} /> PDF</button></ExportOnly>
      </div>

      {(data.warnings.length > 0 || data.drift.length > 0) && (
        <div className="check-strip warn" data-testid="rpt-warnings" style={{ display: 'block', margin: '0 12px' }}>
          {data.drift.length > 0 && <div><b>Số liệu đã thay đổi sau khi chốt — bỏ chốt và chốt lại:</b><ul>{data.drift.map((w, i) => <li key={'d' + i}>{w}</li>)}</ul></div>}
          {data.warnings.length > 0 && <ul>{data.warnings.map((w, i) => <li key={i}><AlertTriangle size={13} /> {w}</li>)}</ul>}
        </div>
      )}

      <div className="kpis" style={{ padding: '0 12px' }}>
        {kpi('Tổng doanh thu ([01]+[08]+[16])', data.totals.total_revenue)}
        {kpi('GDLK bán ra / thu', data.totals.book_sale)}
        {kpi('GDLK mua vào / chi', data.totals.book_purchase)}
        {kpi('B4 — lãi vay không được trừ', data.cit.b4, it.applies ? `Trần ${fmtMoney(it.cap)} (${it.cap_percent}% × ${fmtMoney(it.ebitda)})` : (it.note ?? 'Không áp dụng'), data.cit.b4 > 0 ? 'text-err' : undefined)}
        {kpi('B6 — điều chỉnh giá GDLK', data.cit.b6)}
        {kpi('B11 — lãi vay năm trước được trừ', data.cit.b11, it.carry_in > 0 ? `Còn chuyển ${fmtMoney(it.carry_in)}` : undefined)}
      </div>

      <div className="pad" style={{ paddingTop: 0 }}>
        <fieldset className="card" style={{ marginBottom: 10 }} disabled={!canEdit} data-testid="rpt-exempt">
          <legend>Mục II — miễn kê khai, lập hồ sơ (Điều 20) · phần mềm xét gợi ý, kế toán đánh dấu</legend>
          <div className="form-grid">
            {EX_KEYS.map((k) => {
              const e = ex.get(k)!;
              return (
                <label key={k} className="chk span3" title={e.reason}>
                  <input type="checkbox" checked={form[k]} onChange={(v) => set({ [k]: v.target.checked } as Partial<Form>)} data-testid={'rpt-' + k} />
                  <b>{e.label}</b>&nbsp;<span className={e.met ? 'text-ok' : 'muted'}>{k === 'ex2b' ? '(kế toán tự xác nhận)' : e.met ? '— đủ điều kiện' : '— chưa đủ'}</span>
                  <span className="muted small">&nbsp;{e.reason}</span>
                </label>
              );
            })}
            <label className="fld"><span>Lĩnh vực (điểm c)</span>
              <select className="inp" value={form.sector ?? ''} onChange={(e) => set({ sector: e.target.value || null })} data-testid="rpt-sector">
                <option value="">(Chưa chọn)</option>{meta.sectors.map((s) => <option key={s.code} value={s.code}>{s.name}</option>)}
              </select></label>
            <label className="chk"><input type="checkbox" checked={form.has_intangible} onChange={(e) => set({ has_intangible: e.target.checked })} /> Có giao dịch tài sản vô hình</label>
            <label className="chk"><input type="checkbox" checked={form.company_incentive} onChange={(e) => set({ company_incentive: e.target.checked })} /> Đơn vị đang hưởng ưu đãi thuế TNDN</label>
            <label className="chk"><input type="checkbox" checked={form.apa} onChange={(e) => set({ apa: e.target.checked })} /> Có thoả thuận trước về phương pháp xác định giá (APA)</label>
            <label className="chk"><input type="checkbox" checked={form.include_b4} onChange={(e) => set({ include_b4: e.target.checked })} data-testid="rpt-b4" /> Đưa B4 vào 03/TNDN khi chốt</label>
            <label className="chk"><input type="checkbox" checked={form.include_b6} onChange={(e) => set({ include_b6: e.target.checked })} /> Đưa B6 vào 03/TNDN khi chốt</label>
            <label className="chk"><input type="checkbox" checked={form.include_b11} onChange={(e) => set({ include_b11: e.target.checked })} /> Đưa B11 vào 03/TNDN khi chốt</label>
          </div>
        </fieldset>
      </div>

      <div className="toolbar">
        <div className="seg">
          <button className={view === 's3' ? 'on' : ''} onClick={() => setView('s3')}>Mục III — giao dịch</button>
          <button className={view === 'interest' ? 'on' : ''} onClick={() => setView('interest')} data-testid="rpt-view-interest">Khống chế lãi vay</button>
          <button className={view === 's4' ? 'on' : ''} onClick={() => setView('s4')} data-testid="rpt-view-s4">Mục IV — kết quả kinh doanh</button>
        </div>
        {view === 's3' && <>
          <button className="btn" disabled={!sel} onClick={() => sel && setTxFor({ party: sel.party_id, category: sel.category, title: `${sel.party_name} · ${sel.category} ${sel.category_name}` })}>Chi tiết chứng từ</button>
          {canEdit && !limited && <button className="btn" disabled={!sel} onClick={() => setCellEdit(sel)} data-testid="rpt-cell-edit"><Pencil size={14} /> Giá trị theo hồ sơ</button>}
          <span className="muted small">{limited ? 'Miễn điểm a / c: Mục III chỉ kê cột (3), (7), (12).' : 'Nhấp đúp một dòng để nhập giá trị theo giá giao dịch độc lập và phương pháp.'}</span>
        </>}
      </div>

      {view === 's3' && (
        <div style={{ height: 420, display: 'flex', flexDirection: 'column', padding: '0 12px' }}>
          <DataGrid rows={data.cells} columns={cellCols} rowKey={(r) => r.party_id + ':' + r.category} selectedKey={sel ? sel.party_id + ':' + sel.category : null}
            onSelect={(r) => setSel(r ?? null)} onOpen={(r) => (canEdit && !limited ? setCellEdit(r) : setTxFor({ party: r.party_id, category: r.category, title: `${r.party_name} · ${r.category}` }))}
            storageKey="tax/related-party/s3" exportName={`GDLK Muc III ${year}`} emptyText="Không có giao dịch với bên liên kết trong năm" />
        </div>
      )}

      {view === 'interest' && (
        <div className="pad" data-testid="rpt-interest">
          {it.note && <div className="notice" style={{ marginBottom: 8 }}>{it.note}</div>}
          <table className="plain-table" style={{ maxWidth: 900 }}>
            <tbody>
              <tr><td>Chi phí lãi vay trong kỳ (9.1)</td><td className="r">{fmtMoney(it.interest)}</td></tr>
              <tr><td>&nbsp;&nbsp;trong đó: khoản vay không áp dụng khống chế (điểm c khoản 3 Điều 16)</td><td className="r">{fmtMoney(it.interest_exempt)}</td></tr>
              <tr><td>Lãi tiền gửi, lãi cho vay (8.1)</td><td className="r">{fmtMoney(it.interest_income)}</td></tr>
              <tr><td>Chi phí khấu hao (10)</td><td className="r">{fmtMoney(it.depreciation)}</td></tr>
              <tr><td><b>(13) = (11) + (9.1) − (8.1) + (10)</b></td><td className="r"><b>{fmtMoney(it.ebitda)}</b></td></tr>
              <tr><td>Mức khống chế {it.cap_percent}% × (13)</td><td className="r">{fmtMoney(it.cap)}</td></tr>
              <tr><td>Chi phí lãi vay thuần chịu khống chế</td><td className="r">{fmtMoney(it.net_subject)}</td></tr>
              <tr><td><b>Không được trừ trong kỳ (9.1.b → B4)</b></td><td className={'r ' + (it.disallowed > 0 ? 'text-err' : '')}><b>{fmtMoney(it.disallowed)}</b></td></tr>
              <tr><td>Chỗ trống để trừ lãi vay năm trước</td><td className="r">{fmtMoney(it.room)}</td></tr>
              <tr><td><b>Lãi vay năm trước được trừ thêm (B11)</b></td><td className="r"><b>{fmtMoney(it.used_total)}</b></td></tr>
              <tr><td>Tỷ lệ (14) / (16)</td><td className="r">{it.ratio14 == null ? '—' : it.ratio14 + '%'} / {it.ratio16 == null ? '—' : it.ratio16 + '%'}</td></tr>
            </tbody>
          </table>
          <h4>Lãi vay không được trừ các năm trước còn chuyển (tối đa 5 năm liên tục)</h4>
          <table className="plain-table" style={{ maxWidth: 900 }}>
            <thead><tr><th>Năm phát sinh</th><th>Số không được trừ</th><th>Đã trừ các năm trước</th><th>Còn chuyển</th><th>Trừ năm nay</th><th>Chuyển đến hết năm</th></tr></thead>
            <tbody>
              {it.carry.length === 0 && <tr><td colSpan={6} className="muted">Không có</td></tr>}
              {it.carry.map((c) => (
                <tr key={c.origin}><td>{c.origin}</td><td className="r">{fmtMoney(c.amount)}</td><td className="r">{fmtMoney(c.used_before)}</td>
                  <td className="r">{fmtMoney(c.remaining)}</td><td className="r">{fmtMoney(c.used_now)}</td><td>{c.last_year}</td></tr>
              ))}
            </tbody>
          </table>
          <p className="muted small">Lãi vay gom theo khế ước vay (TK 635 gắn khế ước), TK chi phí / đối ứng khai ở Thiết lập. Khế ước thuộc điểm c chọn ở danh mục Khế ước vay.</p>
        </div>
      )}

      {view === 's4' && <ProfitTable data={data} form={form} limited={limited} canEdit={canEdit} inputRows={meta.profit_input_rows} set={set} />}

      {cellEdit && form && (
        <CellDialog cell={cellEdit} value={dossierOf(cellEdit)} meta={meta} onClose={() => setCellEdit(null)} onSave={(v) => {
          const rest = form.dossier.filter((d) => !(d.party_id === cellEdit.party_id && d.category === cellEdit.category));
          const empty = v.sale_arm == null && v.purchase_arm == null && v.collection == null && !v.apa;
          set({ dossier: empty ? rest : [...rest, v] });
          setCellEdit(null);
        }} />
      )}
      {txFor && <TxDialog year={year} meta={meta} partyId={txFor.party} category={txFor.category} title={txFor.title} canEdit={canEdit} onClose={() => setTxFor(null)} onChanged={load} />}
     </div>
  );
}

function ProfitTable({ data, form, limited, canEdit, inputRows, set }: {
  data: Decl; form: Form; limited: boolean; canEdit: boolean; inputRows: string[]; set: (p: Partial<Form>) => void;
}) {
  const inputs = new Set(inputRows);
  const val = (code: string, i: number) => form.profit_inputs[code]?.[i] ?? null;
  const setVal = (code: string, i: number, v: number | null) => {
    const row = [...(form.profit_inputs[code] ?? [null, null, null])];
    row[i] = v;
    set({ profit_inputs: { ...form.profit_inputs, [code]: row } });
  };
  const cell = (r: ProfitRow, i: 0 | 1 | 2) => {
    const v = [r.c3, r.c4, r.c5][i];
    if (!limited && canEdit && !r.is_rate && inputs.has(r.code))
      return <MoneyInput value={val(r.code, i)} onChange={(x) => setVal(r.code, i, x)} className="inp-sm" />;
    return v == null ? '' : r.is_rate ? fmtMoney(v, 2) : fmtMoney(v);
  };
  return (
    <div className="pad" data-testid="rpt-s4">
      {limited ? <p className="muted small">Miễn điểm a / c khoản 2 Điều 20: không kê cột (3)–(5) Mục IV{form.ex2a ? ', không kê dòng 17' : ''}.</p>
        : <p className="muted small">Cột (3) / (4) / (5): kế toán nhập các dòng 1, 2, 4, 6, 7 theo hồ sơ xác định giá (phần GDLK theo hồ sơ / theo APA / giao dịch độc lập); các dòng còn lại tự tính. Cột (6) lấy từ sổ.</p>}
      <table className="plain-table">
        <thead><tr><th>STT</th><th>Chỉ tiêu</th><th>(3) GDLK theo hồ sơ</th><th>(4) GDLK theo APA</th><th>(5) Giao dịch độc lập</th><th>(6) Tổng cộng</th></tr></thead>
        <tbody>
          {data.profit.map((r) => (
            <tr key={r.code} className={r.bold ? 'b' : undefined}>
              <td>{r.code}</td><td>{r.name}</td>
              <td className="r">{cell(r, 0)}</td><td className="r">{cell(r, 1)}</td><td className="r">{cell(r, 2)}</td>
              <td className="r">{r.c6 == null ? '' : r.is_rate ? fmtMoney(r.c6, 2) : fmtMoney(r.c6)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {!form.ex2a && <RatesEditor rates={form.rates} canEdit={canEdit} onChange={(rates) => set({ rates })} />}
    </div>
  );
}

function RatesEditor({ rates, canEdit, onChange }: { rates: Rate[]; canEdit: boolean; onChange: (r: Rate[]) => void }) {
  const upd = (i: number, p: Partial<Rate>) => onChange(rates.map((r, k) => (k === i ? { ...r, ...p } : r)));
  return (
    <div style={{ marginTop: 12 }}>
      <h4>Dòng 17 — tỷ suất lợi nhuận dùng để xác định giá (%)</h4>
      <table className="plain-table" style={{ maxWidth: 900 }}>
        <thead><tr><th>Tỷ suất</th><th>Theo hồ sơ</th><th>Theo APA</th><th>Thực tế</th><th /></tr></thead>
        <tbody>
          {rates.map((r, i) => (
            <tr key={i}>
              <td><input className="inp" value={r.label} maxLength={200} disabled={!canEdit} onChange={(e) => upd(i, { label: e.target.value })} /></td>
              <td><MoneyInput value={r.hs} decimals={2} disabled={!canEdit} onChange={(v) => upd(i, { hs: v })} /></td>
              <td><MoneyInput value={r.apa} decimals={2} disabled={!canEdit} onChange={(v) => upd(i, { apa: v })} /></td>
              <td><MoneyInput value={r.actual} decimals={2} disabled={!canEdit} onChange={(v) => upd(i, { actual: v })} /></td>
              <td>{canEdit && <button className="icon-btn" title="Xoá" onClick={() => onChange(rates.filter((_, k) => k !== i))}><Trash2 size={14} /></button>}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {canEdit && <button className="btn" onClick={() => onChange([...rates, { label: '', hs: null, apa: null, actual: null }])}><Plus size={14} /> Thêm tỷ suất</button>}
    </div>
  );
}

function CellDialog({ cell, value, meta, onClose, onSave }: { cell: Cell; value: Dossier | undefined; meta: Meta; onClose: () => void; onSave: (d: Dossier) => void }) {
  const [f, setF] = useState<Dossier>(value ?? { party_id: cell.party_id, category: cell.category, sale_arm: null, sale_method: null, purchase_arm: null, purchase_method: null, collection: null, apa: false });
  const [err, setErr] = useState('');
  const methodSel = (v: string | null, on: (x: string | null) => void, tid: string) => (
    <select className="inp" value={v ?? ''} onChange={(e) => on(e.target.value || null)} data-testid={tid}>
      <option value="">(Chưa chọn)</option>{meta.methods.map((m) => <option key={m.code} value={m.code}>{m.code} — {m.name}</option>)}
    </select>
  );
  function ok() {
    if ((f.sale_arm != null && !f.sale_method) || (f.purchase_arm != null && !f.purchase_method)) { setErr('Nhập giá trị theo hồ sơ thì phải chọn phương pháp xác định giá.'); return; }
    onSave(f);
  }
  return (
    <Dialog title={`${cell.party_name} · ${cell.category} ${cell.category_name}`} onClose={onClose} width={720}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Ghi vào kê khai khi bấm Lưu ở thanh công cụ.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={ok} data-testid="rpt-cell-ok">Đồng ý</button></>}>
      <div className="form-grid">
        <div className="fld"><span>(3) Bán ra / thu theo sổ</span><b>{fmtMoney(cell.sale)}</b></div>
        <label className="fld"><span>(4) Theo giá giao dịch độc lập</span><MoneyInput value={f.sale_arm} onChange={(v) => setF({ ...f, sale_arm: v })} /></label>
        <label className="fld"><span>(6) Phương pháp</span>{methodSel(f.sale_method, (x) => setF({ ...f, sale_method: x }), 'rpt-sale-method')}</label>
        <div className="fld"><span>(7) Mua vào / chi theo sổ</span><b>{fmtMoney(cell.purchase)}</b></div>
        <label className="fld"><span>(8) Theo giá giao dịch độc lập</span><MoneyInput value={f.purchase_arm} onChange={(v) => setF({ ...f, purchase_arm: v })} /></label>
        <label className="fld"><span>(10) Phương pháp</span>{methodSel(f.purchase_method, (x) => setF({ ...f, purchase_method: x }), 'rpt-purchase-method')}</label>
        <label className="fld"><span>(12) Thu hộ / chi hộ</span><MoneyInput value={f.collection} onChange={(v) => setF({ ...f, collection: v })} /></label>
        <label className="chk span2"><input type="checkbox" checked={f.apa} onChange={(e) => setF({ ...f, apa: e.target.checked })} /> (13) Giao dịch thuộc APA</label>
      </div>
      <p className="muted small">(5) = (4) − (3); (9) = (8) − (7); (11) = (5) + (9). Tổng (11) dương được đưa vào B6 khi chốt.</p>
    </Dialog>
  );
}

function TxDialog({ year, meta, partyId, category, title, canEdit, onClose, onChanged }: {
  year: number; meta: Meta; partyId?: number; category?: string; title: string; canEdit: boolean; onClose: () => void; onChanged: () => void;
}) {
  const [rows, setRows] = useState<Tx[]>([]);
  const [sel, setSel] = useState<Tx | null>(null);
  const [edit, setEdit] = useState<Tx | null>(null);
  const [reload, setReload] = useState(0);
  useEffect(() => {
    get<Tx[]>('/rpt/transactions', { year, partyId, category }).then(setRows, (e) => toast(errorText(e), 'error'));
  }, [year, partyId, category, reload]);
  const cols = useMemo<Column<Tx>[]>(() => [
    { key: 'date', title: 'Ngày', type: 'date', width: 88 },
    { key: 'voucher_no', title: 'Số CT', width: 110, render: (r) => <a className="link" onClick={() => openVoucher(r.voucher_type, r.voucher_id)}>{r.voucher_no}</a> },
    { key: 'party_name', title: 'Bên liên kết', width: 170 },
    { key: 'account', title: 'TK', width: 62 }, { key: 'contra', title: 'TK đ/ứ', width: 62 },
    { key: 'side', title: 'Chiều', width: 100, value: (r) => SIDE[r.side] },
    { key: 'category_name', title: 'Dòng Mục III', width: 220, value: (r) => (r.category ? `${r.category} ${r.category_name}` : r.category_name) + (r.overridden ? ' (chỉnh tay)' : '') },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 120, total: true },
    { key: 'description', title: 'Diễn giải', width: 220 },
    { key: 'reason', title: 'Lý do chỉnh tay', width: 200 },
  ], []);
  async function reset() {
    if (!sel?.overridden || !(await confirmDialog('Bỏ chỉnh tay, dòng này phân loại lại theo bảng ánh xạ TK?'))) return;
    try { await del(`/rpt/overrides/${sel.line_id}`); toast('Đã bỏ chỉnh tay.'); setReload((x) => x + 1); onChanged(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <Dialog title={title} onClose={onClose} width={1200} footer={<>
      {canEdit && <><button className="btn" disabled={!sel} onClick={() => setEdit(sel)} data-testid="rpt-tx-override"><Pencil size={14} /> Chỉnh phân loại</button>
        <button className="btn" disabled={!sel?.overridden} onClick={() => void reset()}><Undo2 size={14} /> Bỏ chỉnh tay</button></>}
      <span className="grow" /><button className="btn" onClick={onClose}>Đóng</button></>}>
      <div style={{ height: 460 }}>
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.line_id + ':' + r.side} selectedKey={sel ? sel.line_id + ':' + sel.side : null} onSelect={(r) => setSel(r ?? null)}
          storageKey="tax/related-party/tx" exportName={`GDLK chung tu ${year}`} emptyText="Không có chứng từ" />
      </div>
      {edit && <OverrideDialog tx={edit} meta={meta} onClose={() => setEdit(null)} onDone={() => { setEdit(null); setReload((x) => x + 1); onChanged(); }} />}
    </Dialog>
  );
}

function OverrideDialog({ tx, meta, onClose, onDone }: { tx: Tx; meta: Meta; onClose: () => void; onDone: () => void }) {
  const [category, setCategory] = useState<string>(tx.category ?? '');
  const [reason, setReason] = useState(tx.reason ?? '');
  const [err, setErr] = useState('');
  async function save() {
    try {
      await put(`/rpt/overrides/${tx.line_id}`, { category: category || null, exclude: !category, reason });
      toast('Đã chỉnh phân loại.');
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Chỉnh phân loại: ${tx.voucher_no} · TK ${tx.account} / ${tx.contra} · ${fmtMoney(tx.amount)}`} onClose={onClose} width={620}
      footer={<>{err && <div className="form-error grow">{err}</div>}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="rpt-ov-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Dòng Mục III</span>
          <select className="inp" value={category} onChange={(e) => setCategory(e.target.value)} data-testid="rpt-ov-category">
            <option value="">Không tính vào kê khai</option>{meta.categories.map((c) => <option key={c.code} value={c.code}>{c.code} {c.name}</option>)}
          </select></label>
        <label className="fld span3"><span>Lý do (10–500 ký tự)<i className="req">*</i></span>
          <textarea className="inp" rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} data-testid="rpt-ov-reason" /></label>
      </div>
      <p className="muted small">Theo bảng ánh xạ: {tx.map_category ? `${tx.map_category} ${meta.categories.find((c) => c.code === tx.map_category)?.name ?? ''}` : 'không tính'}.</p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- danh mục bên liên kết

function PartiesTab({ meta }: { meta: Meta }) {
  const [rows, setRows] = useState<Party[]>([]);
  const [sel, setSel] = useState<Party | null>(null);
  const [editing, setEditing] = useState<Party | 'new' | null>(null);
  const [reload, setReload] = useState(0);
  const editable = can('voucher.edit');
  useEffect(() => { get<Party[]>('/rpt/parties').then(setRows, (e) => toast(errorText(e), 'error')); }, [reload]);
  const cols = useMemo<Column<Party>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Tên bên liên kết', width: 230 }, { key: 'country', title: 'Quốc gia', width: 110 },
    { key: 'tax_code', title: 'MST / mã định danh', width: 140, value: (r) => r.tax_code ?? `(không có: ${r.no_tax_code_reason ?? ''})` },
    { key: 'forms', title: 'Hình thức', width: 90, value: (r) => r.forms.map((f) => f.toUpperCase()).join(', ') },
    { key: 'cit_rate', title: 'Thuế suất TNDN %', type: 'number', width: 100 },
    { key: 'has_incentive', title: 'Ưu đãi', width: 60, value: (r) => (r.has_incentive ? '✓' : '') },
    { key: 'partners', title: 'Đối tượng gắn', width: 260, value: (r) => r.partners.map((p) => p.code).join(', ') },
    { key: 'valid_from', title: 'Từ ngày', type: 'date', width: 90 }, { key: 'valid_to', title: 'Đến ngày', type: 'date', width: 90 },
    { key: 'is_active', title: 'Đang dùng', width: 70, value: (r) => (r.is_active ? '✓' : '') },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá bên liên kết ${sel.code} — ${sel.name}?`, { danger: true }))) return;
    try { await del(`/rpt/parties/${sel.id}`); toast('Đã xoá.'); setSel(null); setReload((x) => x + 1); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        {editable && <><button className="btn btn-primary" onClick={() => setEditing('new')} data-testid="rpt-party-add"><Plus size={14} /> Thêm</button>
          <button className="btn" disabled={!sel} onClick={() => setEditing(sel)}><Pencil size={14} /> Sửa</button>
          <button className="btn" disabled={!sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button></>}
        <span className="muted small">Bên có quan hệ liên kết theo khoản 2 Điều 5; gắn các đối tượng (khách hàng, nhà cung cấp, nhân viên…) để phần mềm gom giao dịch từ sổ.</span>
      </div>
      <div style={{ flex: 1, minHeight: 0, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => editable && setEditing(r)}
          storageKey="tax/related-party/parties" exportName="Ben lien ket" emptyText="Chưa có bên liên kết" />
      </div>
      {editing && <PartyDialog meta={meta} row={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setReload((x) => x + 1); }} />}
    </>
  );
}

type PartnerLite = { id: number; code: string; name: string; is_active: boolean };

function PartyDialog({ meta, row, onClose, onDone }: { meta: Meta; row: Party | null; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({
    code: row?.code ?? '', name: row?.name ?? '', country: row?.country ?? 'Việt Nam', tax_code: row?.tax_code ?? '', no_tax_code_reason: row?.no_tax_code_reason ?? '',
    is_individual: row?.is_individual ?? false, forms: row?.forms ?? [] as string[], valid_from: row?.valid_from?.slice(0, 10) ?? null as string | null,
    valid_to: row?.valid_to?.slice(0, 10) ?? null as string | null, cit_rate: row?.cit_rate ?? null as number | null, has_incentive: row?.has_incentive ?? false,
    note: row?.note ?? '', is_active: row?.is_active ?? true, partner_ids: row?.partners.map((p) => p.id) ?? [] as number[],
  });
  const [partners, setPartners] = useState<PartnerLite[]>([]);
  const [q, setQ] = useState('');
  const [err, setErr] = useState('');
  useEffect(() => { get<PartnerLite[]>('/partners').then(setPartners, () => undefined); }, []);
  const shown = useMemo(() => {
    const s = q.trim().toLowerCase();
    return partners.filter((p) => f.partner_ids.includes(p.id) || (p.is_active && (!s || p.code.toLowerCase().includes(s) || p.name.toLowerCase().includes(s)))).slice(0, 300);
  }, [partners, q, f.partner_ids]);
  const toggle = <T,>(list: T[], v: T) => (list.includes(v) ? list.filter((x) => x !== v) : [...list, v]);
  async function save() {
    const body = { ...f, tax_code: f.tax_code.trim() || null, no_tax_code_reason: f.no_tax_code_reason.trim() || null, note: f.note.trim() || null };
    try {
      if (row) await put(`/rpt/parties/${row.id}`, body); else await post('/rpt/parties', body);
      toast('Đã lưu bên liên kết.');
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Sửa bên liên kết ${row.code}` : 'Thêm bên liên kết'} onClose={onClose} width={980}
      footer={<>{err && <div className="form-error grow" data-testid="rpt-party-err">{err}</div>}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="rpt-party-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="rpt-party-code" /></label>
        <label className="fld span2"><span>Tên<i className="req">*</i></span><input className="inp" value={f.name} maxLength={300} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="rpt-party-name" /></label>
        <label className="fld"><span>Quốc gia / vùng lãnh thổ</span><input className="inp" value={f.country} maxLength={100} onChange={(e) => setF({ ...f, country: e.target.value })} /></label>
        <label className="fld"><span>MST / mã định danh</span><input className="inp" value={f.tax_code} maxLength={50} onChange={(e) => setF({ ...f, tax_code: e.target.value })} /></label>
        <label className="fld"><span>Lý do không có MST</span><input className="inp" value={f.no_tax_code_reason} maxLength={300} disabled={!!f.tax_code.trim()} onChange={(e) => setF({ ...f, no_tax_code_reason: e.target.value })} /></label>
        <label className="fld"><span>Thuế suất TNDN của bên liên kết (%)</span><MoneyInput value={f.cit_rate} decimals={2} onChange={(v) => setF({ ...f, cit_rate: v })} /></label>
        <label className="fld"><span>Hiệu lực từ</span><DateInput value={f.valid_from} onChange={(v) => setF({ ...f, valid_from: v })} /></label>
        <label className="fld"><span>Đến</span><DateInput value={f.valid_to} onChange={(v) => setF({ ...f, valid_to: v })} /></label>
        <label className="chk"><input type="checkbox" checked={f.is_individual} onChange={(e) => setF({ ...f, is_individual: e.target.checked })} /> Cá nhân</label>
        <label className="chk"><input type="checkbox" checked={f.has_incentive} onChange={(e) => setF({ ...f, has_incentive: e.target.checked })} /> Đang hưởng ưu đãi thuế TNDN</label>
        <label className="chk"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
        <div className="fld span3"><span>Hình thức quan hệ liên kết (khoản 2 Điều 5)<i className="req">*</i></span>
          <div className="checks" data-testid="rpt-party-forms">
            {meta.forms.map((x) => (
              <label key={x.letter} className="chk" title={x.text}><input type="checkbox" checked={f.forms.includes(x.letter)} onChange={() => setF({ ...f, forms: toggle(f.forms, x.letter) })} />
                <b>{x.letter.toUpperCase()}</b>&nbsp;<span className="small">{x.text.length > 150 ? x.text.slice(0, 150) + '…' : x.text}</span></label>
            ))}
          </div>
        </div>
        <div className="fld span3"><span>Đối tượng gắn ({f.partner_ids.length}) — một đối tượng chỉ thuộc một bên liên kết</span>
          <input className="inp" placeholder="Tìm mã / tên đối tượng" value={q} onChange={(e) => setQ(e.target.value)} />
          <div className="checks" data-testid="rpt-party-partners">
            {shown.map((p) => (
              <label key={p.id} className="chk"><input type="checkbox" checked={f.partner_ids.includes(p.id)} onChange={() => setF({ ...f, partner_ids: toggle(f.partner_ids, p.id) })} />
                {p.code} — {p.name}</label>
            ))}
          </div>
        </div>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={1000} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- thiết lập

const listText = (l: string[]) => l.join(', ');
const textList = (s: string) => s.split(/[\s,;]+/).map((x) => x.trim()).filter(Boolean);

function SettingsTab({ meta }: { meta: Meta }) {
  const [s, setS] = useState<Settings | null>(null);
  const [lists, setLists] = useState<Record<string, string>>({});
  const [map, setMap] = useState<MapRow[]>([]);
  const [opening, setOpening] = useState<Opening[]>([]);
  const [reload, setReload] = useState(0);
  const editable = can('voucher.edit');
  useEffect(() => {
    get<{ settings: Settings; map: MapRow[]; opening: Opening[] }>('/rpt/settings').then((r) => {
      setS(r.settings); setMap(r.map); setOpening(r.opening.map((o) => ({ ...o, amount: Number(o.amount) })));
      setLists({
        interest_expense_accounts: listText(r.settings.interest_expense_accounts), interest_expense_contra: listText(r.settings.interest_expense_contra),
        interest_income_accounts: listText(r.settings.interest_income_accounts), purchase_contra: listText(r.settings.purchase_contra), sale_contra: listText(r.settings.sale_contra),
      });
    }, (e) => toast(errorText(e), 'error'));
  }, [reload]);
  if (!s) return null;
  const n = (k: keyof Settings) => (v: number | null) => setS({ ...s, [k]: v ?? 0 });
  async function saveSettings() {
    if (!s) return;
    const body = { ...s, ...Object.fromEntries(Object.entries(lists).map(([k, v]) => [k, textList(v)])), map };
    try { await put('/rpt/settings', body); toast('Đã lưu thiết lập.'); setReload((x) => x + 1); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function saveOpening() {
    try { await put('/rpt/interest-opening', { lines: opening }); toast('Đã lưu số đầu kỳ.'); setReload((x) => x + 1); } catch (e) { toast(errorText(e), 'error'); }
  }
  const updMap = (i: number, p: Partial<MapRow>) => setMap(map.map((m, k) => (k === i ? { ...m, ...p } : m)));
  const updOpen = (i: number, p: Partial<Opening>) => setOpening(opening.map((m, k) => (k === i ? { ...m, ...p } : m)));
  const listFld = (k: string, label: string, help: string) => (
    <label className="fld span3" title={help}><span>{label}</span><input className="inp" value={lists[k] ?? ''} disabled={!editable}
      onChange={(e) => setLists({ ...lists, [k]: e.target.value })} data-testid={'rpt-set-' + k} /><small className="muted">{help}</small></label>
  );
  return (
    <div className="pad" style={{ overflow: 'auto' }}>
      <fieldset className="card" style={{ marginBottom: 10 }} disabled={!editable}>
        <legend>Khống chế chi phí lãi vay (khoản 3 Điều 16)</legend>
        <div className="form-grid">
          <label className="fld"><span>Tỷ lệ khống chế (%)</span><MoneyInput value={s.cap_percent} decimals={2} onChange={n('cap_percent')} /></label>
          <label className="fld"><span>Số năm chuyển tiếp</span><MoneyInput value={s.carry_years} decimals={0} onChange={n('carry_years')} /></label>
          <label className="chk"><input type="checkbox" checked={s.is_credit_or_insurance} onChange={(e) => setS({ ...s, is_credit_or_insurance: e.target.checked })} />
            Đơn vị là tổ chức tín dụng / doanh nghiệp bảo hiểm (không áp dụng khống chế)</label>
          {listFld('interest_expense_accounts', 'TK chi phí lãi vay thêm (ngoài 635 gắn khế ước vay)', 'Ghi Nợ các TK này được tính vào chi phí lãi vay (9.1). Để trống nếu chỉ dùng khế ước vay.')}
          {listFld('interest_expense_contra', 'TK đối ứng của chi phí lãi vay', 'Nợ 635 đối ứng Có các TK này được tính là lãi vay (vd 335, 341).')}
          {listFld('interest_income_accounts', 'TK lãi tiền gửi, lãi cho vay (8.1)', 'Ghi Có các TK này được trừ khỏi chi phí lãi vay (vd 515 nếu 515 chỉ gồm lãi tiền gửi / cho vay; dùng TK chi tiết nếu 515 có cổ tức, chênh lệch tỷ giá).')}
        </div>
      </fieldset>
      <fieldset className="card" style={{ marginBottom: 10 }} disabled={!editable}>
        <legend>Gom giao dịch từ sổ</legend>
        <div className="form-grid">
          {listFld('sale_contra', 'TK đối ứng của giao dịch bán ra / thu', 'Chỉ bút toán đối ứng các TK thanh toán này mới tính (loại trừ giá vốn, kết chuyển).')}
          {listFld('purchase_contra', 'TK đối ứng của giao dịch mua vào / chi', 'vd 111, 112, 331, 335, 336, 3388, 341.')}
        </div>
        <h4>Ánh xạ TK → dòng Mục III (khớp đầu TK dài nhất)</h4>
        <table className="plain-table" style={{ maxWidth: 820 }} data-testid="rpt-map">
          <thead><tr><th>Chiều</th><th>Đầu TK</th><th>Dòng Mục III</th><th /></tr></thead>
          <tbody>
            {map.map((m, i) => (
              <tr key={i}>
                <td><select className="inp" value={m.side} onChange={(e) => updMap(i, { side: e.target.value as MapRow['side'] })}>
                  <option value="sale">{SIDE.sale}</option><option value="purchase">{SIDE.purchase}</option></select></td>
                <td><input className="inp" value={m.prefix} maxLength={20} onChange={(e) => updMap(i, { prefix: e.target.value })} /></td>
                <td><select className="inp" value={m.category ?? ''} onChange={(e) => updMap(i, { category: e.target.value || null })}>
                  <option value="">Không tính</option>{meta.categories.map((c) => <option key={c.code} value={c.code}>{c.code} {c.name}</option>)}</select></td>
                <td>{editable && <button className="icon-btn" title="Xoá" onClick={() => setMap(map.filter((_, k) => k !== i))}><Trash2 size={14} /></button>}</td>
              </tr>
            ))}
          </tbody>
        </table>
        {editable && <button className="btn" onClick={() => setMap([...map, { side: 'purchase', prefix: '', category: null }])}><Plus size={14} /> Thêm dòng ánh xạ</button>}
      </fieldset>
      <fieldset className="card" style={{ marginBottom: 10 }} disabled={!editable}>
        <legend>Ngưỡng miễn trừ (khoản 2 Điều 20)</legend>
        <div className="form-grid">
          <label className="fld"><span>Điểm a — tổng doanh thu dưới</span><MoneyInput value={s.ex2a_revenue} onChange={n('ex2a_revenue')} /></label>
          <label className="fld"><span>Điểm a — tổng GDLK dưới</span><MoneyInput value={s.ex2a_rpt} onChange={n('ex2a_rpt')} /></label>
          <label className="fld"><span>Điểm c — tổng doanh thu dưới</span><MoneyInput value={s.ex2c_revenue} onChange={n('ex2c_revenue')} /></label>
          <label className="fld"><span>Điểm c — tỷ suất phân phối từ (%)</span><MoneyInput value={s.margin_distribution} decimals={2} onChange={n('margin_distribution')} /></label>
          <label className="fld"><span>Điểm c — tỷ suất sản xuất từ (%)</span><MoneyInput value={s.margin_production} decimals={2} onChange={n('margin_production')} /></label>
          <label className="fld"><span>Điểm c — tỷ suất gia công từ (%)</span><MoneyInput value={s.margin_processing} decimals={2} onChange={n('margin_processing')} /></label>
        </div>
      </fieldset>
      {editable && <div className="toolbar"><button className="btn btn-primary" onClick={() => void saveSettings()} data-testid="rpt-set-save"><Save size={14} /> Lưu thiết lập</button></div>}
      <fieldset className="card" style={{ marginBottom: 10 }} disabled={!editable}>
        <legend>Lãi vay không được trừ các năm trước khi dùng phần mềm (số đầu kỳ)</legend>
        <table className="plain-table" style={{ maxWidth: 820 }}>
          <thead><tr><th>Năm phát sinh</th><th>Số còn được chuyển</th><th>Ghi chú</th><th /></tr></thead>
          <tbody>
            {opening.map((o, i) => (
              <tr key={i}>
                <td><MoneyInput value={o.origin_year} decimals={0} onChange={(v) => updOpen(i, { origin_year: v ?? 0 })} /></td>
                <td><MoneyInput value={o.amount} onChange={(v) => updOpen(i, { amount: v ?? 0 })} /></td>
                <td><input className="inp" value={o.note ?? ''} maxLength={300} onChange={(e) => updOpen(i, { note: e.target.value || null })} /></td>
                <td>{editable && <button className="icon-btn" title="Xoá" onClick={() => setOpening(opening.filter((_, k) => k !== i))}><Trash2 size={14} /></button>}</td>
              </tr>
            ))}
          </tbody>
        </table>
        {editable && <div className="toolbar">
          <button className="btn" onClick={() => setOpening([...opening, { origin_year: new Date().getFullYear() - 1, amount: 0, note: null }])}><Plus size={14} /> Thêm năm</button>
          <button className="btn btn-primary" onClick={() => void saveOpening()}><Save size={14} /> Lưu số đầu kỳ</button>
          <span className="muted small">Năm đã chốt kê khai trên phần mềm lấy số từ kê khai, không khai ở đây.</span>
        </div>}
      </fieldset>
    </div>
  );
}
