import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, FilePlus2, RefreshCw, Settings, Trash2, Undo2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { VAT_LINES } from '../period/PeriodEndScreens';

type Filing = {
  id: number; form: string; period_kind: 'M' | 'Q'; year: number; period: number; version: number; period_label: string; version_label: string;
  status: 'draft' | 'filed'; filed_at: string | null; transaction_no: string | null; note: string | null;
};
type ListRow = { filing: Filing; payable: number; carry: number };
type DiffRow = { key: string; declared: number; adjusted: number; difference: number };
type Detail = {
  filing: Filing; values: Record<string, number>; warnings: string[]; diff: DiffRow[] | null; live_diff: DiffRow[] | null; live_error: string | null; is_latest: boolean;
};

const FORMS: Record<string, string> = { '01/GTGT': 'Tờ khai thuế GTGT khấu trừ', '05/KK-TNCN': 'Tờ khai khấu trừ thuế TNCN (tiền lương, tiền công)' };
const PIT_LINES: { code: string; name: string; money?: boolean; level?: number; bold?: boolean }[] = [
  { code: 'employees', name: 'Tổng số người lao động', bold: true },
  { code: 'contract_employees', name: 'Trong đó: cá nhân cư trú có hợp đồng lao động', level: 1 },
  { code: 'withheld', name: 'Tổng số cá nhân đã khấu trừ thuế', bold: true },
  { code: 'withheld_resident', name: 'Cá nhân cư trú', level: 1 },
  { code: 'withheld_nonresident', name: 'Cá nhân không cư trú', level: 1 },
  { code: 'taxable', name: 'Tổng thu nhập chịu thuế trả cho cá nhân', money: true, bold: true },
  { code: 'taxable_contract', name: 'Cá nhân cư trú có hợp đồng lao động', money: true, level: 1 },
  { code: 'taxable_casual', name: 'Cá nhân cư trú không có hợp đồng lao động / dưới 3 tháng', money: true, level: 1 },
  { code: 'taxable_nonresident', name: 'Cá nhân không cư trú', money: true, level: 1 },
  { code: 'taxable_withheld', name: 'Tổng thu nhập chịu thuế trả cho cá nhân thuộc diện phải khấu trừ thuế', money: true, bold: true },
  { code: 'taxable_withheld_resident', name: 'Cá nhân cư trú', money: true, level: 1 },
  { code: 'taxable_withheld_nonresident', name: 'Cá nhân không cư trú', money: true, level: 1 },
  { code: 'pit', name: 'Tổng số thuế thu nhập cá nhân đã khấu trừ', money: true, bold: true },
  { code: 'pit_resident', name: 'Cá nhân cư trú', money: true, level: 1 },
  { code: 'pit_nonresident', name: 'Cá nhân không cư trú', money: true, level: 1 },
];
const label = (form: string, key: string) =>
  form === '01/GTGT' ? `[${key}] ${VAT_LINES.find((l) => l.code === key)?.name ?? ''}` : PIT_LINES.find((l) => l.code === key)?.name ?? key;
const money = (form: string, key: string) => form === '01/GTGT' || !!PIT_LINES.find((l) => l.code === key)?.money;

function StatusBadge({ f }: { f: Filing }) {
  return <span className={'badge ' + (f.status === 'filed' ? 'badge-ok' : 'badge-warn')}>{f.status === 'filed' ? 'Đã nộp' : 'Chưa nộp'}</span>;
}

/** Khai thuế: tờ khai đã lập theo kỳ (lần đầu / bổ sung lần n), trạng thái nộp, mã giao dịch; lập, cập nhật, nộp, bổ sung, tải XML. */
export function TaxFilingScreen() {
  const now = new Date();
  const [year, setYear] = useState(now.getFullYear());
  const [rows, setRows] = useState<ListRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<ListRow | null>(null);
  const [creating, setCreating] = useState(false);
  const [open, setOpen] = useState<number | null>(null);
  const [settings, setSettings] = useState(false);
  const canPost = can('voucher.post');

  const load = async () => {
    setLoading(true);
    try {
      const r = await get<ListRow[]>('/tax-filings', { year });
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.filing.id === s.filing.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [year]);

  const columns = useMemo<Column<ListRow>[]>(() => [
    { key: 'form', title: 'Tờ khai', width: 300, value: (r) => `${r.filing.form} - ${FORMS[r.filing.form] ?? ''}` },
    { key: 'period', title: 'Kỳ kê khai', width: 140, value: (r) => r.filing.period_label },
    { key: 'version', title: 'Loại tờ khai', width: 120, value: (r) => r.filing.version_label },
    { key: 'status', title: 'Trạng thái', width: 100, value: (r) => (r.filing.status === 'filed' ? 'Đã nộp' : 'Chưa nộp'), render: (r) => <StatusBadge f={r.filing} /> },
    { key: 'filed_at', title: 'Ngày nộp', type: 'date', width: 95, value: (r) => r.filing.filed_at },
    { key: 'transaction_no', title: 'Mã giao dịch điện tử', width: 180, value: (r) => r.filing.transaction_no ?? '' },
    { key: 'payable', title: 'Thuế phải nộp / đã khấu trừ', type: 'money', width: 160 },
    { key: 'carry', title: 'GTGT chuyển kỳ sau [43]', type: 'money', width: 150 },
    { key: 'note', title: 'Ghi chú', width: 220, value: (r) => r.filing.note ?? '' },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Năm
          <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))}>
            {Array.from({ length: 6 }, (_, i) => now.getFullYear() + 1 - i).map((y) => <option key={y} value={y}>{y}</option>)}
          </select>
        </label>
        <button className="btn btn-primary" disabled={!canPost} onClick={() => setCreating(true)}><FilePlus2 size={15} /> Lập tờ khai</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setOpen(sel.filing.id)}>Xem tờ khai</button>
        <button className="btn" onClick={() => setSettings(true)}><Settings size={14} /> Thông tin cơ quan thuế, đại lý thuế</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        <span className="toolbar-sep" />
        <span className="muted small">Tờ khai bổ sung lập khi lần khai trước đã nộp; số liệu đã nộp được giữ nguyên để so chênh lệch.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.filing.id} loading={loading} selectedKey={sel?.filing.id ?? null} onSelect={setSel}
          onOpen={(r) => setOpen(r.filing.id)} storageKey="tax/filings" exportName={`Khai thue ${year}`} emptyText="Chưa lập tờ khai nào trong năm" />
      </div>
      {creating && <CreateDialog year={year} onClose={() => setCreating(false)} onDone={(id) => { setCreating(false); load(); setOpen(id); }} />}
      {open !== null && <FilingDialog id={open} onClose={() => setOpen(null)} onChanged={load} onOpen={(id) => { load(); setOpen(id); }} />}
      {settings && <SettingsDialog onClose={() => setSettings(false)} />}
    </div>
  );
}

function CreateDialog({ year, onClose, onDone }: { year: number; onClose: () => void; onDone: (id: number) => void }) {
  const now = new Date();
  const [form, setForm] = useState('01/GTGT');
  const [kind, setKind] = useState<'M' | 'Q'>('Q');
  const [y, setY] = useState(year);
  const curQ = Math.floor(now.getMonth() / 3) + 1;
  const [period, setPeriod] = useState(curQ > 1 ? curQ - 1 : 4);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function save() {
    setErr('');
    setBusy(true);
    try {
      const r = await post<{ id: number; version: number }>('/tax-filings', { form, period_kind: kind, year: y, period });
      toast(r.version ? `Đã lập tờ khai bổ sung lần ${r.version}.` : 'Đã lập tờ khai.');
      onDone(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Lập tờ khai thuế" onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save}>Lập tờ khai</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Mẫu tờ khai</span>
          <select className="inp" value={form} onChange={(e) => setForm(e.target.value)}>
            {Object.entries(FORMS).map(([k, v]) => <option key={k} value={k}>{k} - {v}</option>)}
          </select>
        </label>
        <label className="fld"><span>Khai theo</span>
          <select className="inp" value={kind} onChange={(e) => { const k = e.target.value as 'M' | 'Q'; setKind(k); setPeriod(1); }}>
            <option value="Q">Quý</option><option value="M">Tháng</option>
          </select>
        </label>
        <label className="fld"><span>{kind === 'Q' ? 'Quý' : 'Tháng'}</span>
          <select className="inp" value={period} onChange={(e) => setPeriod(Number(e.target.value))}>
            {Array.from({ length: kind === 'Q' ? 4 : 12 }, (_, i) => i + 1).map((p) => <option key={p} value={p}>{p}</option>)}
          </select>
        </label>
        <label className="fld"><span>Năm</span><input className="inp" type="number" min={2000} max={2100} value={y} onChange={(e) => setY(Number(e.target.value))} /></label>
      </div>
      <div className="muted small">Kỳ chưa có tờ khai → lập lần đầu; lần khai sau cùng đã nộp → lập tờ khai bổ sung lần tiếp theo (số liệu theo sổ sách hiện tại).</div>
    </Dialog>
  );
}

function FilingDialog({ id, onClose, onChanged, onOpen }: { id: number; onClose: () => void; onChanged: () => void; onOpen: (id: number) => void }) {
  const [d, setD] = useState<Detail | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [filing, setFiling] = useState(false);
  const [filedAt, setFiledAt] = useState<string | null>(isoToday());
  const [txNo, setTxNo] = useState('');
  const [note, setNote] = useState('');
  const canPost = can('voucher.post');
  const reload = () => get<Detail>(`/tax-filings/${id}`).then(setD, (e) => setErr(errorText(e)));
  useEffect(() => {
    reload();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id]);
  async function act(fn: () => Promise<unknown>, ok: string, close = false) {
    setErr('');
    setBusy(true);
    try {
      await fn();
      toast(ok);
      onChanged();
      if (close) onClose();
      else await reload();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  if (!d) return <Dialog title="Tờ khai" onClose={onClose} width={860}>{err ? <div className="form-error">{err}</div> : <div className="muted">Đang tải…</div>}</Dialog>;
  const f = d.filing;
  const draft = f.status === 'draft';
  const changed = (d.live_diff ?? []).length > 0;
  async function supplement() {
    try {
      const r = await post<{ id: number; version: number }>('/tax-filings', { form: f.form, period_kind: f.period_kind, year: f.year, period: f.period });
      toast(`Đã lập tờ khai bổ sung lần ${r.version}.`);
      onOpen(r.id);
    } catch (e) {
      setErr(errorText(e));
    }
  }
  const fmt = (k: string, v: number) => (money(f.form, k) ? fmtMoney(v) : String(v));
  const lines = f.form === '01/GTGT' ? VAT_LINES : PIT_LINES;
  return (
    <Dialog title={`${f.form} — ${f.period_label} — ${f.version_label}`} onClose={onClose} width={880}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        {draft && <button className="btn" disabled={busy || !canPost} onClick={async () => {
          if (await confirmDialog(<>Xoá tờ khai <b>{f.form} {f.period_label}</b> ({f.version_label.toLowerCase()}) chưa nộp?</>, { danger: true, okText: 'Xoá' }))
            act(() => del(`/tax-filings/${id}`), 'Đã xoá tờ khai.', true);
        }}><Trash2 size={14} /> Xoá</button>}
        {draft && <button className="btn" disabled={busy || !canPost} onClick={() => act(() => post(`/tax-filings/${id}/refresh`), 'Đã cập nhật số liệu.')}>
          <RefreshCw size={14} /> Cập nhật số liệu</button>}
        {!draft && d.is_latest && <button className="btn" disabled={busy || !canPost}
          onClick={() => act(() => post(`/tax-filings/${id}/unfile`), 'Đã chuyển về chưa nộp.')}><Undo2 size={14} /> Huỷ trạng thái đã nộp</button>}
        {!draft && d.is_latest && <button className="btn" disabled={busy || !canPost} onClick={supplement}><FilePlus2 size={14} /> Lập tờ khai bổ sung</button>}
        {f.form === '01/GTGT' && <button className="btn" onClick={() => download(`/tax-filings/${id}/xml`, `01GTGT_${f.period_label}_${f.version_label}.xml`)
          .catch((e) => setErr(errorText(e)))}><Download size={14} /> Tải XML</button>}
        {draft && <button className="btn btn-primary" disabled={busy || !canPost} onClick={() => setFiling(true)}><CheckCircle2 size={14} /> Đánh dấu đã nộp</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
      </>}>
      <div className="muted">
        {FORMS[f.form]} · <StatusBadge f={f} />
        {f.filed_at && <> · nộp ngày {fmtDate(f.filed_at)}</>}{f.transaction_no && <> · mã giao dịch <b>{f.transaction_no}</b></>}{f.note && <> · {f.note}</>}
      </div>
      {d.warnings.map((w) => <div key={w} className={'check-strip ' + (w.startsWith('Ghi chú') ? 'ok' : 'err')}>{w.startsWith('Ghi chú') ? null : <AlertTriangle size={14} />} {w}</div>)}
      {changed && (
        <div className="check-strip err"><AlertTriangle size={14} /> Số liệu sổ sách hiện khác tờ khai này ({d.live_diff!.length} chỉ tiêu) —
          {draft ? ' bấm Cập nhật số liệu.' : d.is_latest ? ' lập tờ khai bổ sung.' : ' đã có lần khai sau.'}</div>
      )}
      {d.live_error && <div className="check-strip err"><AlertTriangle size={14} /> {d.live_error}</div>}
      {filing && (
        <div className="form-grid" style={{ margin: '8px 0' }}>
          <label className="fld"><span>Ngày nộp</span><DateInput value={filedAt} onChange={setFiledAt} /></label>
          <label className="fld"><span>Mã giao dịch điện tử</span><input className="inp" value={txNo} onChange={(e) => setTxNo(e.target.value)} placeholder="Theo thông báo của cơ quan thuế" /></label>
          <label className="fld"><span>Ghi chú</span><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></label>
          <div className="fld span3">
            <button className="btn btn-primary btn-sm" disabled={busy || !filedAt} onClick={() => act(() => post(`/tax-filings/${id}/file`,
              { filed_at: filedAt, transaction_no: txNo || null, note: note || null }).then(() => setFiling(false)), 'Đã đánh dấu đã nộp.')}>Xác nhận đã nộp</button>
          </div>
        </div>
      )}
      {d.diff && d.diff.length > 0 && (
        <>
          <div className="section-title">Chênh lệch so với lần khai trước</div>
          <table className="plain-table">
            <thead><tr><th>Chỉ tiêu</th><th className="r">Số đã kê khai</th><th className="r">Số điều chỉnh</th><th className="r">Chênh lệch</th></tr></thead>
            <tbody>{d.diff.map((x) => (
              <tr key={x.key}><td>{label(f.form, x.key)}</td><td className="r">{fmt(x.key, x.declared)}</td><td className="r">{fmt(x.key, x.adjusted)}</td>
                <td className="r b">{fmt(x.key, x.difference)}</td></tr>
            ))}</tbody>
          </table>
        </>
      )}
      <table className="fs-table">
        <thead><tr><th>Chỉ tiêu</th>{f.form === '01/GTGT' && <th className="c w-60">Mã</th>}<th className="r">Giá trị</th></tr></thead>
        <tbody>
          {lines.map((l, i) => (
            <tr key={i} className={l.bold ? 'fs-bold' : undefined}>
              <td style={{ paddingLeft: `${(l.level ?? 0) * 16 + 6}px` }}>{l.name}</td>
              {f.form === '01/GTGT' && <td className="c">{l.code ? `[${l.code}]` : ''}</td>}
              <td className="r">{l.code ? fmt(l.code, d.values[l.code] ?? 0) : ''}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </Dialog>
  );
}

type TaxSettings = {
  tax_code: string | null; tax_office_code: string | null; tax_office_name: string | null; tax_agent_tax_code: string | null; tax_agent_name: string | null;
  tax_agent_contract: string | null; tax_signer: string | null; director: string | null;
};

function SettingsDialog({ onClose }: { onClose: () => void }) {
  const [s, setS] = useState<TaxSettings | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const admin = can('sys.admin');
  useEffect(() => {
    get<TaxSettings>('/tax-filings/settings').then(setS, (e) => setErr(errorText(e)));
  }, []);
  const set = (k: keyof TaxSettings, v: string) => setS((x) => (x ? { ...x, [k]: v } : x));
  async function save() {
    if (!s) return;
    setErr('');
    setBusy(true);
    try {
      await put('/tax-filings/settings', {
        tax_office_code: s.tax_office_code, tax_office_name: s.tax_office_name, tax_agent_tax_code: s.tax_agent_tax_code, tax_agent_name: s.tax_agent_name,
        tax_agent_contract: s.tax_agent_contract, tax_signer: s.tax_signer,
      });
      toast('Đã lưu thông tin cơ quan thuế.');
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  const field = (k: keyof TaxSettings, title: string, span = 1, placeholder?: string) => (
    <label className={'fld' + (span > 1 ? ` span${span}` : '')}><span>{title}</span>
      <input className="inp" value={s?.[k] ?? ''} disabled={!admin} placeholder={placeholder} onChange={(e) => set(k, e.target.value)} /></label>
  );
  return (
    <Dialog title="Thông tin cơ quan thuế, tổ chức cung cấp dịch vụ thuế" onClose={onClose} width={680}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>{admin && <button className="btn btn-primary" disabled={busy || !s} onClick={save}>Lưu</button>}</>}>
      <div className="muted small">Dùng cho phần thông tin chung của tờ khai (tệp XML). Mã số thuế đơn vị: <b>{s?.tax_code ?? '—'}</b> (sửa ở Hệ thống › Đơn vị).</div>
      <div className="section-title">Cơ quan thuế quản lý</div>
      <div className="form-grid">
        {field('tax_office_code', 'Mã cơ quan thuế', 1, 'VD: 10101')}
        {field('tax_office_name', 'Tên cơ quan thuế', 2)}
      </div>
      <div className="section-title">Tổ chức, cá nhân cung cấp dịch vụ làm thủ tục về thuế (đại lý thuế)</div>
      <div className="form-grid">
        {field('tax_agent_tax_code', 'Mã số thuế đại lý')}
        {field('tax_agent_name', 'Tên đại lý thuế', 2)}
        {field('tax_agent_contract', 'Hợp đồng đại lý số, ngày', 3)}
      </div>
      <div className="section-title">Người ký tờ khai</div>
      <div className="form-grid">{field('tax_signer', 'Họ tên người ký', 2, s?.director ? `Để trống = ${s.director}` : undefined)}</div>
    </Dialog>
  );
}
