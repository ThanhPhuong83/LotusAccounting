import { useCallback, useEffect, useMemo, useState } from 'react';
import { FileInput, Pencil, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

/** Khoản doanh thu chưa thực hiện (143). */
type Row = {
  id: number; code: string; name: string; partner_id: number | null; partner_code: string | null; partner_name: string | null;
  source_voucher_id: number | null; source_voucher_no: string | null; source_voucher_type: string | null;
  start_month: string; end_month: string; months: number; amount: number; allocated_before: number; deferred_account: string; revenue_account: string;
  job_id: number | null; job_code: string | null; description: string | null; is_active: boolean;
  allocated: number; remaining: number; last_period: string | null; line_count: number;
  service_contract_id: number | null; service_contract_code: string | null;
};
type Period = { year: number; month: number; planned: number; cumulative: number; before: number; allocated: number | null; voucher_id: number | null; voucher_no: string | null };
type Source = {
  voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; account: string; partner_id: number | null;
  partner_code: string | null; partner_name: string | null; amount: number; description: string | null;
};
type Form = {
  code: string; name: string; partner_id: number | null; source_voucher_id: number | null; source_voucher_no?: string | null; start_month: string | null;
  months: number | null; amount: number | null; allocated_before: number | null; deferred_account: string | null; revenue_account: string | null;
  job_id: number | null; description: string; is_active: boolean;
};

const ym = (d: string | null) => (d ? `${d.slice(5, 7)}/${d.slice(0, 4)}` : '');
const emptyForm = (): Form => ({
  code: '', name: '', partner_id: null, source_voucher_id: null, start_month: `${(isoToday() as string).slice(0, 7)}-01`, months: 12, amount: null, allocated_before: null,
  deferred_account: '3387', revenue_account: '5113', job_id: null, description: '', is_active: true,
});
const statusOf = (r: Row) => (!r.is_active ? 'Ngừng theo dõi' : Number(r.remaining) <= 0 ? 'Đã phân bổ hết' : 'Đang phân bổ');

/**
 * Doanh thu chưa thực hiện (TK 3387): khoản nhận trước nhiều kỳ (cho thuê, dịch vụ, lãi nhận trước…) phân bổ đều theo tháng.
 * Phân bổ hằng tháng ở Thực hiện cuối kỳ (chứng từ DT: Nợ 3387 / Có TK doanh thu).
 */
export function DeferredRevenueScreen() {
  const [rows, setRows] = useState<Row[]>([]);
  const [sel, setSel] = useState<Row | null>(null);
  const [schedule, setSchedule] = useState<Period[]>([]);
  const [loading, setLoading] = useState(false);
  const [editor, setEditor] = useState<{ id: number | null; form: Form } | null>(null);
  const [sources, setSources] = useState<Source[] | null>(null);
  const canEdit = can('cat.edit');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<Row[]>('/deferred-revenues');
      setRows(data);
      setSel((s) => data.find((r) => r.id === (selectId ?? s?.id)) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, []);
  useEffect(() => {
    load();
  }, [load]);
  useEffect(() => {
    if (!sel) return setSchedule([]);
    let alive = true;
    get<{ schedule: Period[] }>(`/deferred-revenues/${sel.id}`).then((d) => alive && setSchedule(d.schedule), (e) => toast(errorText(e), 'error'));
    return () => {
      alive = false;
    };
  }, [sel]);

  function edit(r: Row) {
    setEditor({
      id: r.id, form: {
        code: r.code, name: r.name, partner_id: r.partner_id, source_voucher_id: r.source_voucher_id, source_voucher_no: r.source_voucher_no,
        start_month: r.start_month.slice(0, 10), months: r.months, amount: Number(r.amount), allocated_before: Number(r.allocated_before) || null,
        deferred_account: r.deferred_account, revenue_account: r.revenue_account, job_id: r.job_id, description: r.description ?? '', is_active: r.is_active,
      },
    });
  }

  async function remove(r: Row) {
    if (!(await confirmDialog(<>Xoá khoản <b>{r.code}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/deferred-revenues/${r.id}`);
      toast('Đã xoá.');
      setSel(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function openSources() {
    try {
      setSources(await get<Source[]>('/deferred-revenues/sources'));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  function fromSource(s: Source) {
    setSources(null);
    setEditor({
      id: null, form: {
        ...emptyForm(), code: `DT-${s.voucher_no}`, name: s.description ?? `Doanh thu nhận trước theo ${s.voucher_no}`, partner_id: s.partner_id,
        source_voucher_id: s.voucher_id, source_voucher_no: s.voucher_no, start_month: `${s.posting_date.slice(0, 7)}-01`, amount: Number(s.amount),
        deferred_account: s.account,
      },
    });
  }

  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'code', title: 'Mã', width: 110, render: (r) => <span className="link">{r.code}</span> },
    { key: 'name', title: 'Nội dung', width: 240 },
    { key: 'partner_name', title: 'Khách hàng', width: 180 },
    { key: 'source_voucher_no', title: 'Chứng từ gốc', width: 110 },
    {
      key: 'service_contract_code', title: 'Hợp đồng dịch vụ', width: 120,
      render: (r) => (r.service_contract_code ? <a className="link" onClick={() => drillTo('sales/service-contracts', {})}>{r.service_contract_code}</a> : ''),
    },
    { key: 'start_month', title: 'Từ tháng', width: 80, align: 'center', value: (r) => ym(r.start_month) },
    { key: 'end_month', title: 'Đến tháng', width: 80, align: 'center', value: (r) => ym(r.end_month) },
    { key: 'months', title: 'Số tháng', type: 'number', decimals: 0, width: 72 },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 120, total: true },
    { key: 'allocated', title: 'Đã phân bổ', type: 'money', width: 120, total: true },
    { key: 'remaining', title: 'Còn lại (3387)', type: 'money', width: 120, total: true },
    { key: 'revenue_account', title: 'TK doanh thu', width: 90, align: 'center' },
    { key: 'last_period', title: 'Phân bổ gần nhất', width: 110, align: 'center', value: (r) => ym(r.last_period) },
    {
      key: 'status', title: 'Trạng thái', width: 120, align: 'center', value: statusOf,
      render: (r) => <span className={'badge ' + (!r.is_active ? 'badge-err' : Number(r.remaining) <= 0 ? 'badge-ok' : 'badge')}>{statusOf(r)}</span>,
    },
  ], []);
  const schedColumns = useMemo<Column<Period>[]>(() => [
    { key: 'period', title: 'Tháng', width: 90, align: 'center', value: (p) => `${String(p.month).padStart(2, '0')}/${p.year}` },
    { key: 'planned', title: 'Theo lịch', type: 'money', width: 120, total: true },
    { key: 'cumulative', title: 'Luỹ kế theo lịch', type: 'money', width: 130 },
    { key: 'before', title: 'Đã phân bổ trước khi dùng phần mềm', type: 'money', width: 150, total: true },
    { key: 'allocated', title: 'Đã phân bổ trên sổ', type: 'money', width: 130, total: true },
    {
      key: 'voucher_no', title: 'Chứng từ', width: 120,
      render: (p) => (p.voucher_id ? <a className="link" onClick={() => drillTo('gl/period-end', {})}>{p.voucher_no}</a> : ''),
    },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditor({ id: null, form: emptyForm() })}><Plus size={15} /> Mới</button>
        <button className="btn" disabled={!canEdit} onClick={openSources} title="Lập khoản từ chứng từ đã ghi Có TK 3387 (thu trước, hoá đơn nhận trước…)">
          <FileInput size={15} /> Lấy từ chứng từ ghi Có 3387
        </button>
        <button className="btn" disabled={!sel || !canEdit || !!sel.service_contract_id} onClick={() => sel && edit(sel)}
          title={sel?.service_contract_id ? 'Khoản lập theo hợp đồng dịch vụ — sửa trên hợp đồng' : undefined}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit || !!sel.service_contract_id} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <span className="muted small">Phân bổ hằng tháng ở <a className="link" onClick={() => drillTo('gl/period-end', {})}>Thực hiện cuối kỳ</a> — Nợ 3387 / Có TK doanh thu.</span>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={(r) => canEdit && !r.service_contract_id && edit(r)}
          rowClass={(r) => (r.is_active ? undefined : 'row-inactive')} loading={loading} storageKey="deferred-revenues" exportName="Doanh thu chưa thực hiện"
          emptyText="Chưa có khoản doanh thu chưa thực hiện — bấm Mới hoặc Lấy từ chứng từ ghi Có 3387" />
      </div>
      <div className="split-bottom">
        <div className="panel-title">Lịch phân bổ {sel && <span className="muted">— {sel.code} · {sel.name}</span>}</div>
        <DataGrid rows={schedule} columns={schedColumns} rowKey={(p) => `${p.year}-${p.month}`} storageKey="deferred-revenues.schedule"
          exportName={`Lịch phân bổ ${sel?.code ?? ''}`} emptyText="Chọn một khoản để xem lịch phân bổ" />
      </div>
      {editor && <DeferredEditor id={editor.id} initial={editor.form} onClose={() => setEditor(null)} onSaved={(id) => load(id)} />}
      {sources && (
        <Dialog title="Chứng từ đã ghi Có TK 3387 chưa lập khoản phân bổ" onClose={() => setSources(null)} width={900}
          footer={<button className="btn" onClick={() => setSources(null)}>Đóng</button>}>
          {sources.length === 0 ? <div className="muted">Không còn chứng từ ghi Có 3387 nào chưa lập khoản.</div> : (
            <table className="mini-table" data-testid="deferred-sources">
              <thead><tr><th>Chứng từ</th><th>Ngày</th><th>TK</th><th>Khách hàng</th><th>Diễn giải</th><th className="num">Số tiền</th><th /></tr></thead>
              <tbody>
                {sources.map((s) => (
                  <tr key={`${s.voucher_id}-${s.account}-${s.partner_id}`}>
                    <td>{s.voucher_type} {s.voucher_no}</td><td>{fmtDate(s.posting_date)}</td><td>{s.account}</td><td>{s.partner_name ?? ''}</td>
                    <td>{s.description ?? ''}</td><td className="num">{fmtMoney(Number(s.amount))}</td>
                    <td><button className="btn btn-sm" onClick={() => fromSource(s)}>Lập khoản</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </Dialog>
      )}
    </div>
  );
}

function DeferredEditor({ id, initial, onClose, onSaved }: { id: number | null; initial: Form; onClose: () => void; onSaved: (id: number) => void }) {
  const [f, setF] = useState<Form>(initial);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const jobs = useCatalog('jobs');
  const accOpts = (pred: (code: string) => boolean): ComboOption[] =>
    accounts.filter((a) => a.is_detail && a.is_active && pred(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name }));
  const deferredOpts = useMemo(() => accOpts((c) => c.startsWith('3387')), [accounts]); // eslint-disable-line react-hooks/exhaustive-deps
  const revenueOpts = useMemo(() => accOpts((c) => c.startsWith('5') || c.startsWith('711')), [accounts]); // eslint-disable-line react-hooks/exhaustive-deps
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);
  const perMonth = f.amount && f.months ? Math.round(Number(f.amount) / Number(f.months)) : null;
  const set = (patch: Partial<Form>) => setF((x) => ({ ...x, ...patch }));

  async function save() {
    setErr('');
    if (!f.start_month) return setErr('Chưa nhập tháng bắt đầu phân bổ.');
    const body = {
      code: f.code, name: f.name, partner_id: f.partner_id, source_voucher_id: f.source_voucher_id, start_month: `${f.start_month.slice(0, 7)}-01`,
      months: f.months ?? 0, amount: f.amount ?? 0, allocated_before: f.allocated_before ?? 0, deferred_account: f.deferred_account,
      revenue_account: f.revenue_account ?? '', job_id: f.job_id, description: f.description || null, is_active: f.is_active,
    };
    setBusy(true);
    try {
      const r = id === null ? await post<{ id: number }>('/deferred-revenues', body) : await put<{ id: number }>(`/deferred-revenues/${id}`, body);
      toast('Đã lưu.');
      onSaved(r.id);
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title={`${id === null ? 'Thêm' : 'Sửa'} khoản doanh thu chưa thực hiện${f.source_voucher_no ? ` — từ chứng từ ${f.source_voucher_no}` : ''}`} onClose={onClose}
      width={760} footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">{perMonth ? `≈ ${fmtMoney(perMonth)} / tháng; tháng cuối nhận phần còn lại.` : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}><Save size={15} /> Lưu</button>
      </>}>
      <div className="form-grid" data-testid="deferred-form">
        <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} autoFocus onChange={(e) => set({ code: e.target.value })} /></label>
        <label className="fld span2"><span>Nội dung<i className="req">*</i></span><input className="inp" value={f.name} onChange={(e) => set({ name: e.target.value })} /></label>
        <label className="fld span2"><span>Khách hàng</span>
          <Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} allowClear dropdownWidth={420} onChange={(v) => set({ partner_id: v ? Number(v) : null })} />
        </label>
        <label className="fld"><span>Vụ việc</span>
          <Combo value={f.job_id ? String(f.job_id) : null} options={jobOpts} allowClear dropdownWidth={380} onChange={(v) => set({ job_id: v ? Number(v) : null })} />
        </label>
        <label className="fld"><span>Số tiền<i className="req">*</i></span><MoneyInput value={f.amount} decimals={0} onChange={(v) => set({ amount: v })} /></label>
        <label className="fld"><span>Tháng bắt đầu<i className="req">*</i></span><DateInput value={f.start_month} onChange={(v) => set({ start_month: v })} /></label>
        <label className="fld"><span>Số tháng phân bổ<i className="req">*</i></span><MoneyInput value={f.months} decimals={0} onChange={(v) => set({ months: v })} /></label>
        <label className="fld"><span>TK doanh thu chưa thực hiện</span>
          <Combo value={f.deferred_account} options={deferredOpts} showValue dropdownWidth={360} onChange={(v) => set({ deferred_account: v })} />
        </label>
        <label className="fld"><span>TK doanh thu<i className="req">*</i></span>
          <Combo value={f.revenue_account} options={revenueOpts} showValue dropdownWidth={360} onChange={(v) => set({ revenue_account: v })} />
        </label>
        <label className="fld" title="Khoản bắt đầu trước khi dùng phần mềm: số đã phân bổ ở sổ cũ (tính vào các tháng đầu của lịch)">
          <span>Đã phân bổ trước</span><MoneyInput value={f.allocated_before} decimals={0} onChange={(v) => set({ allocated_before: v })} />
        </label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.description} onChange={(e) => set({ description: e.target.value })} /></label>
        <label className="fld fld-check span3"><input type="checkbox" checked={f.is_active} onChange={(e) => set({ is_active: e.target.checked })} /> Đang theo dõi (bỏ chọn để ngừng phân bổ)</label>
      </div>
    </Dialog>
  );
}
