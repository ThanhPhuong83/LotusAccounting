import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Ban, CircleDollarSign, CloudDownload, Combine, Eye, FileCode2, FileText, Mail, RefreshCw, Replace, Save, Send, Settings, SlidersHorizontal } from 'lucide-react';
import { DataGrid, type Column, type MenuItem } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { download, errorText, get, post, put } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { MailTemplateDialog } from '../reports/MailTemplateDialog';

export const EINV_STATUS: Record<string, { label: string; cls: string }> = {
  none: { label: 'Chưa lập', cls: '' },
  draft: { label: 'Đã lập XML', cls: 'badge-info' },
  sent: { label: 'Đã gửi', cls: 'badge-warn' },
  issued: { label: 'Đã phát hành', cls: 'badge-ok' },
  accepted: { label: 'Đã có mã CQT', cls: 'badge-ok' },
  error: { label: 'Lỗi', cls: 'badge-err' },
  cancelled: { label: 'Đã huỷ', cls: 'badge-err' },
  replaced: { label: 'Đã bị thay thế', cls: 'badge-err' },
  external: { label: 'Xuất ngoài phần mềm', cls: 'badge-ok' },
};
const KIND_LABEL: Record<string, string> = { original: 'Gốc', replace: 'Thay thế', adjust: 'Điều chỉnh' };
/** Đã có hoá đơn hiệu lực (gồm hoá đơn xuất ngoài phần mềm, nhập từ XML) — không lập / phát hành lại. */
const LIVE = ['sent', 'issued', 'accepted', 'external'];
/** Hoá đơn điện tử do phần mềm phát hành (huỷ, thay thế, cập nhật trạng thái, gửi email). */
const OWN = ['sent', 'issued', 'accepted'];

type Row = {
  voucher_id: number; voucher_no: string; voucher_date: string; voucher_status: string; customer: string | null; customer_tax_code: string | null;
  total_payment: number; id: number | null; status: string; template_code: string | null; serial: string | null; invoice_no: number | null;
  issue_date: string | null; lookup_code: string | null; tax_auth_code: string | null; provider: string | null; environment: string | null;
  error: string | null; cancel_reason: string | null;
  voucher_type: 'HD' | 'TL'; partner_id: number | null; kind: string | null; related_id: number | null; related_label: string | null;
  pending_replace_id: number | null; emailed_at: string | null; pending?: boolean | null; provider_invoice_no?: string | null;
  provider_paid?: boolean | null; provider_paid_at?: string | null; has_provider_pdf?: boolean | null;
  /** Hoá đơn gộp nhiều chứng từ: số các chứng từ của hoá đơn và tổng thanh toán của cả hoá đơn. */
  combined_nos: string | null; invoice_total: number | null;
  /** Thông báo sai sót 04/SS gần nhất có hoá đơn này (trạng thái · tính chất). */
  error_notice: string | null;
};
/** Căn cứ với người mua trước khi điều chỉnh / thay thế hoá đơn lập sai (điểm b khoản 1 Điều 10 Thông tư 91/2026/TT-BTC). */
const BUYER_ACK: [string, string][] = [
  ['agreement', 'Văn bản thoả thuận ghi rõ sai sót (tổ chức, hộ / cá nhân kinh doanh)'],
  ['notice', 'Đã thông báo cho người mua (cá nhân)'],
  ['website', 'Đã thông báo trên trang thông tin điện tử của người bán'],
  ['platform', 'Mua bán trên sàn thương mại điện tử / nền tảng số (không bắt buộc)'],
];
/** Lý do điều chỉnh / thay thế (thẻ LDDCTThe — Phụ lục XVII Quyết định 1233/QĐ-CT của Cục Thuế). */
type AdjustReason = { code: number; label: string; kind: 'adjust' | 'replace' | 'both' };

/** Chọn lý do điều chỉnh / thay thế theo loại hoá đơn xử lý. */
export function ReasonSelect({ kind, value, onChange }: { kind: 'adjust' | 'replace'; value: number; onChange: (v: number) => void }) {
  const [list, setList] = useState<AdjustReason[]>([]);
  useEffect(() => {
    get<AdjustReason[]>('/einvoices/adjust-reasons').then((l) => setList(l.filter((x) => x.kind === kind || x.kind === 'both')), () => setList([]));
  }, [kind]);
  return (
    <label className="fld"><span>Lý do {kind === 'replace' ? 'thay thế' : 'điều chỉnh'} (mã trên XML)</span>
      <select className="inp" value={value} onChange={(e) => onChange(Number(e.target.value))} data-testid="adjust-reason">
        {list.map((x) => <option key={x.code} value={x.code}>{x.code} — {x.label}</option>)}
      </select></label>
  );
}

type LiveInvoice = { id: number; template_code: string; serial: string; invoice_no: number; issue_date: string; total_payment: number; kind: string; voucher_no: string };
type Provider = { code: string; name: string; test_only: boolean; needs_provider_template?: boolean; needs_agreement?: boolean; api_url_hint?: string | null };
/** Mẫu số / ký hiệu trong danh mục (130). */
type Series = { id: number; template_code: string; serial: string; code: string; name: string | null; is_default: boolean; year: number; last_no: number | null;
  provider?: string; connection_name?: string | null };
type SettingsForm = {
  provider: string; environment: string; template_code: string; serial: string; api_url: string; username: string; secret_env: string; payment_method: string;
  email_cc: string; auto_email: boolean;
};

function StatusBadge({ s }: { s: string }) {
  const d = EINV_STATUS[s] ?? { label: s, cls: '' };
  return <span className={'badge ' + d.cls}>{d.label}</span>;
}

function useEInvoiceSetup() {
  const [providers, setProviders] = useState<Provider[]>([]);
  const [settings, setSettings] = useState<SettingsForm | null>(null);
  const reload = () => {
    get<Provider[]>('/einvoice/providers').then(setProviders, () => undefined);
    get<Record<string, string | boolean | null>>('/einvoice/settings').then((s) => setSettings({
      provider: String(s.provider ?? 'none'), environment: String(s.environment ?? 'test'), template_code: String(s.template_code ?? '1'), serial: String(s.serial ?? ''),
      api_url: String(s.api_url ?? ''), username: String(s.username ?? ''), secret_env: String(s.secret_env ?? ''), payment_method: String(s.payment_method ?? 'TM/CK'),
      email_cc: String(s.email_cc ?? ''), auto_email: s.auto_email === true,
    }), (e) => toast(errorText(e), 'error'));
  };
  useEffect(reload, []);
  return { providers, settings, reload };
}

// ================================================================ Danh sách hoá đơn điện tử

export function EInvoiceScreen() {
  const year = new Date().getFullYear();
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(`${year}-12-31`);
  const [status, setStatus] = useState('');
  const [rows, setRows] = useState<Row[]>([]);
  const [sel, setSel] = useState<Row | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [detail, setDetail] = useState<number | null>(null);
  const [issuing, setIssuing] = useState<{ row: Row; replace: boolean } | null>(null);
  const [adjusting, setAdjusting] = useState<Row | null>(null);
  const [replacing, setReplacing] = useState<Row | null>(null);
  const [combining, setCombining] = useState(false);
  const { providers, settings } = useEInvoiceSetup();
  const canIssue = can('einvoice.issue');

  const load = async () => {
    if (!from || !to) return;
    setLoading(true);
    try {
      const r = await get<Row[]>('/einvoices', { from, to, status: status || null });
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.voucher_id === s.voucher_id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [status]);

  async function run(fn: () => Promise<unknown>, okText: string) {
    setBusy(true);
    try {
      await fn();
      toast(okText);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
      await load();
    } finally {
      setBusy(false);
    }
  }

  const prepare = (r: Row) => run(() => post('/einvoices/prepare', { voucher_id: r.voucher_id }), `Đã lập XML cho ${r.voucher_no}.`);

  const issue = (r: Row) => setIssuing({ row: r, replace: false });

  const makeReplace = (r: Row) => setReplacing(r);

  async function dropReplace(r: Row) {
    if (!r.pending_replace_id || !(await confirmDialog(<>Bỏ bản thay thế đang lập của <b>{r.voucher_no}</b>? Chứng từ bị khoá lại theo hoá đơn đang có hiệu lực.</>, { okText: 'Bỏ', danger: true }))) return;
    await run(() => post(`/einvoices/${r.pending_replace_id}/cancel`, { reason: 'Bỏ bản thay thế' }), 'Đã bỏ bản thay thế.');
  }

  async function email(r: Row) {
    const to = window.prompt('Gửi hoá đơn tới email (để trống = email người mua trên hoá đơn):', '');
    if (to === null) return;
    await run(() => post(`/einvoices/${r.id}/email`, { to: to.trim() || null }), 'Đã gửi email hoá đơn cho người mua.');
  }

  const refresh = (r: Row) => run(() => post(`/einvoices/${r.id}/refresh`), 'Đã cập nhật trạng thái.');
  async function payment(r: Row) {
    setBusy(true);
    try {
      const x = await post<{ result: string; paid: boolean }>(`/einvoices/${r.id}/payment`);
      toast(x.result === 'same'
        ? (x.paid ? 'Nhà cung cấp đã ghi nhận hoá đơn đã thanh toán — không đổi.' : 'Theo sổ hoá đơn chưa thu đủ, nhà cung cấp đang ghi chưa thanh toán — không đổi.')
        : x.paid ? 'Đã báo nhà cung cấp: hoá đơn đã thanh toán.' : 'Đã báo nhà cung cấp: hoá đơn chưa thanh toán.');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      await load();
      setBusy(false);
    }
  }
  const files = (r: Row) => run(() => post(`/einvoices/${r.id}/files`), 'Đã lấy lại tệp từ nhà cung cấp.');
  async function syncAll() {
    setBusy(true);
    try {
      const x = await post<{ refreshed: number; accepted: number; files: number; paid: number; unpaid: number; errors: number }>('/einvoices/sync');
      toast(`Đồng bộ xong: tra ${x.refreshed} hoá đơn (có mã CQT ${x.accepted}), lấy tệp ${x.files}, báo đã thanh toán ${x.paid}, chưa thanh toán ${x.unpaid}`
        + (x.errors ? ` · ${x.errors} lỗi (xem lịch sử truyền nhận)` : '') + '.', x.errors ? 'error' : undefined);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  async function removeDraft(r: Row) {
    if (!(await confirmDialog(<>Bỏ bản XML {r.status === 'error' ? 'lỗi' : 'nháp'} của <b>{r.voucher_no}</b>?</>, { okText: 'Bỏ', danger: true }))) return;
    await run(() => post(`/einvoices/${r.id}/cancel`, { reason: 'Bỏ bản nháp' }), 'Đã bỏ bản nháp.');
  }

  const xml = (r: Row) => download(`/einvoices/${r.id}/xml`, `${r.voucher_no}${r.invoice_no ? '-' + r.invoice_no : ''}.xml`).catch((e) => toast(errorText(e), 'error'));
  const pdf = (r: Row) => downloadEInvoicePdf(r.id!, r.voucher_no, r.invoice_no);

  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'voucher_no', title: 'Số chứng từ', width: 110, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'voucher_date', title: 'Ngày CT', type: 'date', width: 92 },
    { key: 'customer', title: 'Khách hàng', width: 230 },
    { key: 'customer_tax_code', title: 'MST người mua', width: 110 },
    { key: 'total_payment', title: 'Tổng thanh toán', type: 'money', width: 130, total: true },
    { key: 'voucher_type', title: 'Loại CT', width: 64, align: 'center' },
    { key: 'status', title: 'Trạng thái HĐĐT', width: 122, value: (r) => EINV_STATUS[r.status]?.label ?? r.status, render: (r) => <StatusBadge s={r.status} /> },
    { key: 'combined_nos', title: 'Hoá đơn gộp', width: 190, value: (r) => (r.combined_nos ? `${r.combined_nos} · ${fmtMoney(r.invoice_total ?? 0)}` : '') },
    { key: 'kind', title: 'Loại HĐ', width: 160, value: (r) => (r.kind ? KIND_LABEL[r.kind] + (r.related_label ? ` · ${r.related_label}` : '') : '') + (r.pending_replace_id ? ' · đang lập thay thế' : '') },
    { key: 'serial', title: 'Ký hiệu', width: 86, value: (r) => (r.serial ? `${r.template_code}${r.serial}` : '') },
    { key: 'invoice_no', title: 'Số HĐ', width: 76, align: 'right', value: (r) => (r.invoice_no && r.status !== 'cancelled' ? r.invoice_no : r.invoice_no ? `(${r.invoice_no})` : '') },
    { key: 'issue_date', title: 'Ngày lập HĐ', type: 'date', width: 92 },
    { key: 'lookup_code', title: 'Mã tra cứu', width: 120 },
    { key: 'provider_paid', title: 'Thanh toán (NCC)', width: 116, value: (r) => (r.provider_paid == null ? '' : r.provider_paid ? 'Đã thanh toán' : 'Chưa thanh toán'),
      render: (r) => (r.provider_paid == null ? null : <span className={'badge ' + (r.provider_paid ? 'badge-ok' : '')} title={r.provider_paid_at ? 'Báo nhà cung cấp lúc ' + fmtDateTime(r.provider_paid_at) : undefined}>
        {r.provider_paid ? 'Đã thanh toán' : 'Chưa thanh toán'}</span>) },
    { key: 'error_notice', title: 'Thông báo sai sót', width: 170 },
    { key: 'emailed_at', title: 'Đã gửi email', width: 120, value: (r) => (r.emailed_at ? fmtDateTime(r.emailed_at) : '') },
    { key: 'note', title: 'Ghi chú', width: 260, value: (r) => r.error ?? (r.status === 'cancelled' ? `Huỷ: ${r.cancel_reason ?? ''}` : r.voucher_status !== 'posted' ? 'Chứng từ chưa ghi sổ' : ''),
      cellClass: (r) => (r.error ? 'text-err' : undefined) },
  ], []);

  const posted = sel?.voucher_status === 'posted';
  const live = !!sel && OWN.includes(sel.status);
  const draft = !!sel && (sel.status === 'draft' || sel.status === 'error');

  const menu = (r: Row): MenuItem[] => [
    { label: 'Lập / cập nhật XML', icon: <FileCode2 size={14} />, onClick: () => prepare(r), disabled: !canIssue || r.voucher_status !== 'posted' || LIVE.includes(r.status) || (r.voucher_type === 'TL' && r.status === 'none') },
    { label: 'Phát hành', icon: <Send size={14} />, onClick: () => issue(r), disabled: !canIssue || r.voucher_status !== 'posted' || LIVE.includes(r.status) || (r.voucher_type === 'TL' && r.status === 'none') },
    { label: 'Cập nhật trạng thái', icon: <RefreshCw size={14} />, onClick: () => refresh(r), disabled: !canIssue || !OWN.includes(r.status) },
    { label: 'Cập nhật thanh toán lên nhà cung cấp', icon: <CircleDollarSign size={14} />, onClick: () => payment(r),
      disabled: !canIssue || !OWN.includes(r.status) || r.provider_paid == null || r.kind === 'adjust' },
    { label: 'Lấy lại tệp từ nhà cung cấp (XML, PDF)', icon: <CloudDownload size={14} />, onClick: () => files(r), disabled: !canIssue || !OWN.includes(r.status) || !r.provider_invoice_no },
    'sep',
    { label: 'Xem chi tiết', icon: <Eye size={14} />, onClick: () => r.id && setDetail(r.id), disabled: !r.id },
    { label: 'Tải bản thể hiện PDF', icon: <FileText size={14} />, onClick: () => pdf(r), disabled: !r.id },
    { label: 'Tải tệp XML', icon: <FileCode2 size={14} />, onClick: () => xml(r), disabled: !r.id },
    // Hàng bán trả lại / giảm giá (TL): màn trả lại tự chuyển sang màn giảm giá khi chứng từ chỉ giảm giá.
    { label: 'Mở chứng từ', onClick: () => drillTo(r.voucher_type === 'TL' ? 'sales/returns' : 'sales/invoices', { select: r.voucher_id }) },
    'sep',
    // Hoá đơn đã phát hành không huỷ (Điều 10, 24 Thông tư 91/2026/TT-BTC): điều chỉnh / thay thế, hoặc thông báo 04/SS khi chỉ sai tên, địa chỉ…
    { label: 'Bỏ bản nháp', icon: <Ban size={14} />, onClick: () => removeDraft(r), disabled: !canIssue || !(r.status === 'draft' || r.status === 'error'), danger: true },
    'sep',
    r.pending_replace_id
      ? { label: 'Phát hành hoá đơn thay thế', icon: <Replace size={14} />, onClick: () => setIssuing({ row: r, replace: true }), disabled: !canIssue }
      : { label: 'Lập hoá đơn thay thế', icon: <Replace size={14} />, onClick: () => makeReplace(r), disabled: !canIssue || !OWN.includes(r.status) || r.kind === 'adjust' },
    { label: 'Bỏ bản thay thế', icon: <Ban size={14} />, onClick: () => dropReplace(r), disabled: !canIssue || !r.pending_replace_id },
    { label: 'Lập hoá đơn điều chỉnh…', icon: <SlidersHorizontal size={14} />, onClick: () => setAdjusting(r), disabled: !canIssue || r.voucher_status !== 'posted' || r.status !== 'none' },
    { label: 'Gửi email người mua…', icon: <Mail size={14} />, onClick: () => email(r), disabled: !canIssue || !OWN.includes(r.status) },
    { label: 'Thông báo hoá đơn đã lập sai (04/SS)…', icon: <AlertTriangle size={14} />, disabled: !canIssue || !r.id || !r.invoice_no || r.status === 'external',
      onClick: () => r.id && drillTo('sales/einvoice-error-notices', { prefill: { einvoice_ids: [r.id] } }) },
  ];

  const prov = settings ? providers.find((p) => p.code === settings.provider) : undefined;
  return (
    <div className="split">
      {settings && (
        <div className={'einv-bar' + (settings.provider === 'none' ? ' warn' : '')}>
          {settings.provider === 'none' ? (
            <><AlertTriangle size={15} /> Chưa chọn nhà cung cấp hoá đơn điện tử — vẫn lập và kiểm tra XML được, nhưng chưa phát hành được.</>
          ) : (
            <>Nhà cung cấp: <b>{prov?.name ?? settings.provider}</b> · môi trường <b>{settings.environment === 'production' ? 'chính thức' : 'thử nghiệm'}</b> ·
              ký hiệu <b>{settings.template_code}{settings.serial}</b>{prov?.test_only && <span className="badge badge-warn">Giả lập — không gửi cơ quan thuế</span>}</>
          )}
          {can('sys.admin') && <button className="btn btn-sm einv-bar-btn" onClick={() => (window.location.hash = '#/sales/einvoice-settings')}><Settings size={13} /> Cấu hình</button>}
        </div>
      )}
      <div className="toolbar">
        <button className="btn" disabled={!canIssue || !sel || !posted || live || busy} onClick={() => sel && prepare(sel)}><FileCode2 size={14} /> Lập XML</button>
        <button className="btn" disabled={!canIssue || busy} onClick={() => setCombining(true)} title="Một hoá đơn cho nhiều chứng từ bán hàng cùng khách hàng">
          <Combine size={14} /> Lập HĐ gộp</button>
        <button className="btn btn-primary" disabled={!canIssue || !sel || !posted || live || busy || (sel.voucher_type === 'TL' && sel.status === 'none')} onClick={() => sel && issue(sel)}><Send size={14} /> Phát hành</button>
        <button className="btn" disabled={!canIssue || !live || busy} onClick={() => sel && refresh(sel)}><RefreshCw size={14} /> Cập nhật trạng thái</button>
        <button className="btn" disabled={!canIssue || busy} onClick={syncAll} title="Tra mã cơ quan thuế, lấy tệp còn thiếu, cập nhật trạng thái thanh toán theo sổ lên nhà cung cấp"
          data-testid="einv-sync"><CloudDownload size={14} /> Đồng bộ nhà cung cấp</button>
        <button className="btn" disabled={!sel?.id} onClick={() => sel?.id && setDetail(sel.id)}><Eye size={14} /> Chi tiết</button>
        <button className="btn" disabled={!sel?.id} onClick={() => sel && pdf(sel)}><FileText size={14} /> PDF</button>
        <button className="btn" disabled={!canIssue || busy || !sel || !(live || !!sel.pending_replace_id) || sel.kind === 'adjust'}
          onClick={() => sel && (sel.pending_replace_id ? setIssuing({ row: sel, replace: true }) : makeReplace(sel))}>
          <Replace size={14} /> {sel?.pending_replace_id ? 'Phát hành HĐ thay thế' : 'Thay thế'}
        </button>
        <button className="btn" disabled={!canIssue || busy || !sel || !posted || sel.status !== 'none'} onClick={() => sel && setAdjusting(sel)}><SlidersHorizontal size={14} /> Điều chỉnh</button>
        <button className="btn" disabled={!canIssue || busy || !live} onClick={() => sel && email(sel)}><Mail size={14} /> Gửi email</button>
        <button className="btn" disabled={!canIssue || busy || !draft} onClick={() => sel && removeDraft(sel)}
          title="Hoá đơn đã phát hành không huỷ — lập điều chỉnh / thay thế, hoặc thông báo 04/SS-HĐĐT khi chỉ sai tên, địa chỉ… (Điều 10 Thông tư 91/2026/TT-BTC)">
          <Ban size={14} /> Bỏ nháp
        </button>
        <span className="toolbar-sep" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Trạng thái hoá đơn điện tử">
          <option value="">Mọi trạng thái</option>
          {Object.entries(EINV_STATUS).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </select>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Xem</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.voucher_id} loading={loading} selectedKey={sel?.voucher_id ?? null} onSelect={setSel}
          onOpen={(r) => (r.id ? setDetail(r.id) : setSel(r))} rowMenu={menu} storageKey="einvoices" exportName="Hoa don dien tu"
          emptyText="Không có hoá đơn bán hàng / hàng bán trả lại trong kỳ" />
      </div>
      {detail !== null && <EInvoiceDetail id={detail} onClose={() => setDetail(null)} />}
      {issuing && <IssueDialog row={issuing.row} replace={issuing.replace} serial={settings ? settings.template_code + settings.serial : ''}
        testOnly={!!(settings && providers.find((p) => p.code === settings.provider)?.test_only)} providers={providers}
        onClose={() => setIssuing(null)} onDone={() => { setIssuing(null); load(); }} />}
      {combining && <CombineDialog rows={rows} start={sel} onClose={() => setCombining(false)}
        onDone={(id, first) => { setCombining(false); load(); setIssuing({ row: { ...first, id, status: 'draft' }, replace: false }); }} />}
      {replacing && <ReplaceDialog row={replacing} onClose={() => setReplacing(null)} onDone={() => { const r = replacing; setReplacing(null); void load();
        toast(`Đã lập bản thay thế — sửa chứng từ ${r.voucher_no} nếu cần rồi bấm Phát hành HĐ thay thế.`); }} />}
      {adjusting && <AdjustDialog row={adjusting} onClose={() => setAdjusting(null)} onDone={(id) => { setAdjusting(null); load(); setIssuing({ row: { ...adjusting, id, status: 'draft' }, replace: false }); }} />}
    </div>
  );
}

function downloadEInvoicePdf(id: number, voucherNo: string, invoiceNo: number | null) {
  download(`/einvoices/${id}/pdf`, `${voucherNo}${invoiceNo ? '-' + invoiceNo : ''}.pdf`).catch((e) => toast(errorText(e), 'error'));
}

/** Phát hành (hoặc phát hành bản thay thế): chọn ngày lập; lập lại XML từ chứng từ ngay trước khi phát hành. */
function IssueDialog({ row, replace, serial, testOnly, providers, onClose, onDone }: {
  row: Row; replace: boolean; serial: string; testOnly: boolean; providers: Provider[]; onClose: () => void; onDone: () => void;
}) {
  const today = isoToday();
  const vdate = String(row.voucher_date).slice(0, 10);
  const [date, setDate] = useState<string | null>(today);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const late = date !== null && date !== vdate;
  // Ký hiệu: bản nháp đang có → ký hiệu của bản nháp; chưa có → mặc định. Chọn khác để phát hành bằng ký hiệu khác.
  const [series, setSeries] = useState<Series[]>([]);
  const [seriesId, setSeriesId] = useState<number | null>(null);
  useEffect(() => {
    get<Series[]>('/einvoice/series', { active: true }).then((all) => {
      // Ký hiệu mẫu 6 dùng cho phiếu xuất kho điện tử (màn riêng), không cho hoá đơn bán hàng.
      const list = all.filter((x) => x.template_code !== '6');
      setSeries(list);
      const cur = row.id && row.serial && !replace ? list.find((x) => x.template_code === row.template_code && x.serial === row.serial) : undefined;
      setSeriesId((cur ?? list.find((x) => x.is_default) ?? list[0])?.id ?? null);
    }, () => setSeries([]));
  }, [row, replace]);
  const chosen = series.find((x) => x.id === seriesId);
  const year = date ? Number(date.slice(0, 4)) : null;
  // Lần gửi trước chưa rõ kết quả: phát hành lại đúng bản đó (máy chủ tra theo mã giao dịch trước, không lập trùng).
  const pending = !!row.pending && row.status === 'error' && !!row.id;
  const related = replace || row.voucher_type === 'TL' || row.kind === 'adjust';
  const needsAgreement = related && !!providers.find((p) => p.code === (pending ? row.provider : chosen?.provider))?.needs_agreement;
  const [agDesc, setAgDesc] = useState('');
  const [agDate, setAgDate] = useState<string | null>(null);
  // Căn cứ với người mua (điểm b khoản 1 Điều 10 TT 91/2026): người mua có MST → gợi ý văn bản thoả thuận; không có → thông báo cho người mua (cá nhân).
  const [ackKind, setAckKind] = useState<string>(row.customer_tax_code ? 'agreement' : 'notice');
  async function submit() {
    if (!date) return setErr('Chọn ngày lập hoá đơn.');
    if (needsAgreement && !pending && (!agDesc.trim() || !agDate)) return setErr('Nhập văn bản thoả thuận (tên / số, ngày) giữa người bán và người mua.');
    if (related && !pending && agDate && date && agDate > date) return setErr('Ngày thoả thuận / thông báo không được sau ngày lập hoá đơn.');
    setErr('');
    setBusy(true);
    try {
      // Lập lại XML từ chứng từ hiện tại (bản nháp / bản thay thế / bản điều chỉnh đang có), rồi phát hành.
      const id = pending ? row.id! : (await post<{ id: number }>('/einvoices/prepare', { voucher_id: row.voucher_id, series_id: seriesId })).id;
      const r = await post<{ invoice_no: number | null; emailed: string | null; email_error: string | null }>(`/einvoices/${id}/issue`,
        pending ? {} : { issue_date: date, series_id: seriesId, agreement_desc: agDesc.trim() || null, agreement_date: agDate,
          buyer_ack_kind: related && (agDesc.trim() || ackKind === 'platform') ? ackKind : null });
      toast(`Đã phát hành hoá đơn${r.invoice_no ? ' số ' + r.invoice_no : ''} cho ${row.voucher_no}.${r.emailed ? ` Đã gửi email tới ${r.emailed}.` : ''}`);
      if (r.email_error) toast(`Chưa gửi được email hoá đơn: ${r.email_error}`, 'error');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  const what = replace ? 'hoá đơn thay thế' : row.voucher_type === 'TL' || row.kind === 'adjust' ? 'hoá đơn điều chỉnh' : 'hoá đơn điện tử';
  return (
    <Dialog title={`Phát hành ${what}`} onClose={onClose} width={560}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={submit}><Send size={14} /> Phát hành</button>
      </>}>
      <div className="einv-confirm">
        {row.combined_nos
          ? <p>Hoá đơn gộp các chứng từ <b>{row.combined_nos}</b> — {row.customer}, tổng thanh toán <b>{fmtMoney(row.invoice_total ?? 0)}</b>.</p>
          : <p>Chứng từ <b>{row.voucher_no}</b> — {row.customer}, tổng thanh toán <b>{fmtMoney(row.total_payment)}</b>.</p>}
        {replace && <p>Thay thế cho hoá đơn <b>{row.template_code}{row.serial} số {row.invoice_no}</b> — phát hành xong, hoá đơn này hết hiệu lực.</p>}
        {row.related_label && !replace && <p>Điều chỉnh cho hoá đơn <b>{row.related_label}</b>.</p>}
        {pending && <p className="einv-warn"><AlertTriangle size={14} /> Lần gửi trước chưa nhận được kết quả từ nhà cung cấp. Phát hành lại: phần mềm tra theo mã giao dịch trước —
          nhà cung cấp đã lập thì ghi nhận số đó, chưa thì gửi lại đúng bản cũ (cùng ký hiệu, ngày lập).</p>}
        {!pending && <label className="fld">Ngày lập hoá đơn <DateInput value={date} onChange={setDate} /></label>}
        {!pending && series.length > 0 && (
          <label className="fld">Mẫu số, ký hiệu
            <select className="inp" value={seriesId ?? ''} onChange={(e) => setSeriesId(e.target.value ? Number(e.target.value) : null)} data-testid="issue-series">
              {series.map((x) => (
                <option key={x.id} value={x.id}>{x.code}{x.name ? ` — ${x.name}` : ''}{x.is_default ? ' (mặc định)' : ''}{x.last_no ? ` · số cuối ${x.last_no}` : ''}{x.connection_name ? ` · ${x.connection_name}` : ''}</option>
              ))}
            </select>
          </label>
        )}
        {related && !pending && (<>
          <label className="fld">Căn cứ với người mua
            <select className="inp" value={ackKind} onChange={(e) => setAckKind(e.target.value)} data-testid="issue-ack-kind">
              {BUYER_ACK.map(([k, l]) => <option key={k} value={k}>{l}</option>)}
            </select></label>
          {ackKind !== 'platform' && (
            <div className="form-grid two">
              <label className="fld"><span>{ackKind === 'agreement' ? 'Văn bản thoả thuận' : 'Nội dung / cách thông báo'} {needsAgreement && <i className="req">*</i>}</span>
                <input className="inp" maxLength={255} value={agDesc} onChange={(e) => setAgDesc(e.target.value)} data-testid="issue-ag-desc"
                  placeholder={ackKind === 'agreement' ? 'VD: Biên bản điều chỉnh số 01/BB' : ackKind === 'website' ? 'VD: Đường dẫn trang thông báo' : 'VD: Email / tin nhắn thông báo số …'} /></label>
              <label className="fld">{ackKind === 'agreement' ? 'Ngày văn bản' : 'Ngày thông báo'} <DateInput value={agDate} onChange={setAgDate} /></label>
            </div>
          )}
          <p className="muted small">Hoá đơn lập sai (lý do 13 / 14): trước khi điều chỉnh / thay thế phải có văn bản thoả thuận với người mua là tổ chức, hộ / cá nhân kinh doanh,
            hoặc đã thông báo cho người mua là cá nhân (điểm b khoản 1 Điều 10 Thông tư 91/2026/TT-BTC). Không bắt buộc với ký hiệu chuyển theo bảng tổng hợp và
            mua bán trên sàn thương mại điện tử; trả lại hàng, chiết khấu… có thoả thuận thì nhập để lưu.</p>
        </>)}
        {chosen && year && chosen.year !== year && !pending && (
          <p className="einv-warn"><AlertTriangle size={14} /> Ký hiệu {chosen.code} dùng cho năm {chosen.year}, ngày lập thuộc năm {year} — chọn / thêm ký hiệu của năm {year}.</p>
        )}
        <p className="muted small">Cấp số tiếp theo của ký hiệu {chosen?.code ?? serial}. Ngày lập không sau hôm nay và không trước hoá đơn đã cấp số gần nhất của ký hiệu.</p>
        {late && (
          <p className="einv-warn"><AlertTriangle size={14} /> Ngày chứng từ là {fmtDate(vdate)}, khác ngày lập hoá đơn. Thời điểm lập hoá đơn bán hàng là thời điểm
            chuyển giao quyền sở hữu hàng hoá / hoàn thành dịch vụ — kiểm tra lại trước khi phát hành.</p>
        )}
        {testOnly && <p className="muted small">Đang dùng nhà cung cấp giả lập: số hoá đơn chỉ để thử, không gửi cơ quan thuế.</p>}
      </div>
    </Dialog>
  );
}

/**
 * Lập một hoá đơn cho nhiều chứng từ bán hàng (HD) đã ghi sổ, chưa có hoá đơn, cùng khách hàng — chọn khách, tích các chứng từ trong kỳ đang xem.
 * Lập xong mở hộp phát hành; huỷ / thay thế / lập lại từ bất kỳ dòng chứng từ nào của hoá đơn.
 */
function CombineDialog({ rows, start, onClose, onDone }: { rows: Row[]; start: Row | null; onClose: () => void; onDone: (id: number, first: Row) => void }) {
  const free = useMemo(() => rows.filter((r) => r.voucher_type === 'HD' && r.voucher_status === 'posted' && (r.status === 'none' || r.status === 'cancelled') && r.partner_id),
    [rows]);
  const customers = useMemo(() => {
    const m = new Map<number, { id: number; name: string; count: number }>();
    for (const r of free) {
      const c = m.get(r.partner_id!) ?? { id: r.partner_id!, name: r.customer ?? '', count: 0 };
      c.count++;
      m.set(r.partner_id!, c);
    }
    return [...m.values()].filter((c) => c.count > 1).sort((a, b) => a.name.localeCompare(b.name));
  }, [free]);
  const [partner, setPartner] = useState<number | null>(() =>
    start?.partner_id && customers.some((c) => c.id === start.partner_id) ? start.partner_id : customers[0]?.id ?? null);
  const list = free.filter((r) => r.partner_id === partner);
  const [picked, setPicked] = useState<Set<number>>(() => new Set(list.map((r) => r.voucher_id)));
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const choose = (id: number | null) => {
    setPartner(id);
    setPicked(new Set(free.filter((r) => r.partner_id === id).map((r) => r.voucher_id)));
  };
  const toggle = (id: number) => setPicked((p) => { const n = new Set(p); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const chosen = list.filter((r) => picked.has(r.voucher_id));
  const total = chosen.reduce((a, r) => a + Number(r.total_payment), 0);
  async function submit() {
    if (chosen.length < 2) return setErr('Chọn ít nhất hai chứng từ.');
    setErr('');
    setBusy(true);
    try {
      const { id } = await post<{ id: number }>('/einvoices/prepare-combined', { voucher_ids: chosen.map((r) => r.voucher_id) });
      toast(`Đã lập XML hoá đơn gộp ${chosen.length} chứng từ.`);
      const first = [...chosen].sort((a, b) => a.voucher_date.localeCompare(b.voucher_date) || a.voucher_no.localeCompare(b.voucher_no))[0];
      onDone(id, { ...first, combined_nos: chosen.map((r) => r.voucher_no).join(', '), invoice_total: total });
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Lập một hoá đơn cho nhiều chứng từ bán hàng" onClose={onClose} width={720}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{chosen.length} chứng từ · tổng thanh toán {fmtMoney(total)}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || chosen.length < 2} onClick={submit}><Combine size={14} /> Lập XML gộp</button>
      </>}>
      <p className="muted small">Hoá đơn bán hàng đã ghi sổ, chưa xuất hoá đơn, cùng khách hàng, cùng loại tiền trong kỳ đang xem. Các dòng hàng nối tiếp theo thứ tự chứng từ;
        phát hành xong số hoá đơn ghi lên mọi chứng từ được gộp.</p>
      {customers.length === 0 ? <p className="muted">Không có khách hàng nào có từ hai hoá đơn bán hàng chưa xuất hoá đơn trong kỳ đang xem.</p> : (
        <>
          <label className="fld">Khách hàng
            <select className="inp" value={partner ?? ''} onChange={(e) => choose(e.target.value ? Number(e.target.value) : null)}>
              {customers.map((c) => <option key={c.id} value={c.id}>{c.name} ({c.count} chứng từ)</option>)}
            </select>
          </label>
          <div className="picker-table">
            <table className="plain-table">
              <thead><tr><th style={{ width: 30 }} /><th>Số chứng từ</th><th>Ngày</th><th className="r">Tổng thanh toán</th><th>Hoá đơn trước</th></tr></thead>
              <tbody>
                {list.map((r) => (
                  <tr key={r.voucher_id} className={picked.has(r.voucher_id) ? 'row-picked' : undefined} onClick={() => toggle(r.voucher_id)}>
                    <td className="c"><input type="checkbox" aria-label={`Chọn ${r.voucher_no}`} checked={picked.has(r.voucher_id)} onChange={() => toggle(r.voucher_id)}
                      onClick={(e) => e.stopPropagation()} /></td>
                    <td>{r.voucher_no}</td><td>{fmtDate(r.voucher_date)}</td><td className="r">{fmtMoney(r.total_payment)}</td>
                    <td className="muted">{r.status === 'cancelled' ? `Đã huỷ số ${r.invoice_no ?? ''}` : ''}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </Dialog>
  );
}

/** Lập hoá đơn điều chỉnh: TL (giảm) tự tìm hoá đơn gốc theo dòng trả lại, hoặc chọn hoá đơn còn hiệu lực của khách. */
/** Lập hoá đơn thay thế: chọn lý do (Phụ lục XVII) — mặc định 13, hoá đơn máy tính tiền (ký hiệu chữ M) 14. */
function ReplaceDialog({ row, onClose, onDone }: { row: Row; onClose: () => void; onDone: () => void }) {
  const [reason, setReason] = useState(row.serial?.[3] === 'M' ? 14 : 13);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function submit() {
    setBusy(true);
    try {
      await post(`/einvoices/${row.id}/replace`, { reason });
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Lập hoá đơn thay thế cho ${row.template_code}${row.serial} số ${row.invoice_no}`} onClose={onClose} width={620}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={submit} data-testid="replace-ok"><Replace size={14} /> Lập bản thay thế</button>
      </>}>
      <p className="small">Chứng từ {row.voucher_no} được mở để sửa; phát hành bản thay thế xong, hoá đơn cũ hết hiệu lực. Trước khi thay thế: người mua là tổ chức /
        hộ, cá nhân kinh doanh phải có văn bản thoả thuận ghi rõ nội dung sai; người mua là cá nhân thì thông báo cho người mua (Điều 10 Thông tư 91/2026/TT-BTC).</p>
      <ReasonSelect kind="replace" value={reason} onChange={setReason} />
    </Dialog>
  );
}

function AdjustDialog({ row, onClose, onDone }: { row: Row; onClose: () => void; onDone: (id: number) => void }) {
  const [list, setList] = useState<LiveInvoice[]>([]);
  const [pick, setPick] = useState<number | null>(null);
  const [reason, setReason] = useState(row.voucher_type === 'TL' ? 5 : 13);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (row.partner_id) get<LiveInvoice[]>('/einvoices/live', { partnerId: row.partner_id }).then(setList, (e) => setErr(errorText(e)));
  }, [row.partner_id]);
  async function submit() {
    if (row.voucher_type === 'HD' && !pick) return setErr('Chọn hoá đơn cần điều chỉnh tăng.');
    setErr('');
    setBusy(true);
    try {
      const r = await post<{ id: number }>('/einvoices/adjust', { voucher_id: row.voucher_id, related_id: pick, reason });
      toast('Đã lập hoá đơn điều chỉnh — kiểm tra rồi phát hành.');
      onDone(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Hoá đơn điều chỉnh ${row.voucher_type === 'TL' ? 'giảm' : 'tăng'} — ${row.voucher_no}`} onClose={onClose} width={640}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={submit}><SlidersHorizontal size={14} /> Lập hoá đơn điều chỉnh</button>
      </>}>
      <p className="small">
        {row.voucher_type === 'TL'
          ? 'Hàng bán trả lại / giảm giá: hoá đơn điều chỉnh giảm (số âm). Để trống để tự tìm hoá đơn gốc theo dòng trả lại.'
          : 'Hoá đơn bán bổ sung: hoá đơn điều chỉnh tăng cho hoá đơn đã phát hành của cùng khách hàng.'}
      </p>
      <ReasonSelect kind="adjust" value={reason} onChange={setReason} />
      <table className="plain-table">
        <thead><tr><th /><th>Ký hiệu</th><th className="r">Số</th><th>Ngày</th><th>Chứng từ</th><th className="r">Tổng thanh toán</th></tr></thead>
        <tbody>
          {list.map((i) => (
            <tr key={i.id} className={pick === i.id ? 'row-sel' : undefined} onClick={() => setPick(pick === i.id ? null : i.id)}>
              <td><input type="radio" checked={pick === i.id} readOnly /></td>
              <td>{i.template_code}{i.serial}{i.kind === 'replace' ? ' (thay thế)' : ''}</td><td className="r">{i.invoice_no}</td>
              <td>{fmtDate(i.issue_date)}</td><td>{i.voucher_no}</td><td className="r">{fmtMoney(i.total_payment)}</td>
            </tr>
          ))}
          {list.length === 0 && <tr><td colSpan={6} className="muted c">Khách hàng chưa có hoá đơn điện tử còn hiệu lực.</td></tr>}
        </tbody>
      </table>
    </Dialog>
  );
}

type Detail = {
  einvoice: Record<string, string | number | null>;
  events: { action: string; status: string; message: string | null; created_at: string; user_name: string | null }[];
};
const ACTIONS: Record<string, string> = { prepare: 'Lập XML', issue: 'Phát hành', refresh: 'Cập nhật', cancel: 'Huỷ', error: 'Lỗi', email: 'Gửi email', replaced: 'Bị thay thế',
  find: 'Tra theo mã giao dịch', xml: 'Lấy XML có chữ ký', pdf: 'Lấy bản thể hiện PDF', payment: 'Trạng thái thanh toán' };

export function EInvoiceDetail({ id, onClose }: { id: number; onClose: () => void }) {
  const [d, setD] = useState<Detail | null>(null);
  const [xml, setXml] = useState('');
  const [tab, setTab] = useState<'info' | 'xml'>('info');
  useEffect(() => {
    get<Detail>(`/einvoices/${id}`).then(setD, (e) => toast(errorText(e), 'error'));
    get<string>(`/einvoices/${id}/xml`).then((t) => setXml(typeof t === 'string' ? t : ''), () => undefined);
  }, [id]);
  const e = d?.einvoice;
  const v = (k: string) => (e?.[k] ?? '') as string;
  return (
    <Dialog title={e ? `Hoá đơn điện tử — ${v('voucher_no')}` : 'Hoá đơn điện tử'} onClose={onClose} width={860}
      footer={<>
        <span className="grow" />
        {e && <button className="btn" onClick={() => downloadEInvoicePdf(id, v('voucher_no'), (e.invoice_no as number | null) ?? null)}><FileText size={14} /> Tải PDF</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
      </>}>
      <div className="seg einv-tabs">
        <button className={tab === 'info' ? 'on' : ''} onClick={() => setTab('info')}>Thông tin</button>
        <button className={tab === 'xml' ? 'on' : ''} onClick={() => setTab('xml')}><FileCode2 size={13} /> XML</button>
      </div>
      {!e ? <div className="muted">Đang tải…</div> : tab === 'info' ? (
        <>
          <div className="einv-kv">
            <span>Trạng thái</span><b><StatusBadge s={v('status')} /></b>
            <span>Ký hiệu / số</span><b>{v('template_code')}{v('serial')} · {e.invoice_no ?? '—'}</b>
            <span>Ngày lập</span><b>{e.issue_date ? fmtDate(e.issue_date) : '—'}</b>
            <span>Tổng thanh toán</span><b>{fmtMoney(e.total_payment)}</b>
            <span>Nhà cung cấp</span><b>{v('provider')} ({v('environment') === 'production' ? 'chính thức' : 'thử nghiệm'})</b>
            <span>Mã tra cứu</span><b>{v('lookup_code') || '—'}</b>
            <span>Mã của CQT</span><b className="mono">{v('tax_auth_code') || '—'}</b>
            <span>Mã băm XML</span><b className="mono small">{v('xml_sha256')}</b>
            {e.error && <><span>Lỗi</span><b className="text-err">{v('error')}</b></>}
            {e.cancel_reason && <><span>Lý do huỷ</span><b>{v('cancel_reason')}</b></>}
          </div>
          <div className="panel-title inline">Nhật ký</div>
          <table className="einv-log">
            <tbody>
              {d!.events.map((ev, i) => (
                <tr key={i}>
                  <td className="muted">{fmtDateTime(ev.created_at)}</td>
                  <td>{ACTIONS[ev.action] ?? ev.action}</td>
                  <td><StatusBadge s={ev.status} /></td>
                  <td>{ev.message}</td>
                  <td className="muted">{ev.user_name}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      ) : (
        <pre className="einv-xml">{xml || 'Không đọc được XML.'}</pre>
      )}
    </Dialog>
  );
}

// ================================================================ Cấu hình hoá đơn điện tử

export function EInvoiceSettingsScreen() {
  const { providers, settings } = useEInvoiceSetup();
  const [mailTpl, setMailTpl] = useState(false);
  const [f, setF] = useState<SettingsForm | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (settings) setF(settings);
  }, [settings]);
  if (!f) return <div className="page-pad muted">Đang tải…</div>;
  const set = (p: Partial<SettingsForm>) => setF({ ...f, ...p });
  const prov = providers.find((p) => p.code === f.provider);

  async function save() {
    setErr('');
    setBusy(true);
    try {
      const form = f!;
      await put('/einvoice/settings', { ...form, serial: form.serial.trim().toUpperCase(), api_url: form.api_url || null, username: form.username || null,
        secret_env: form.secret_env || null, email_cc: form.email_cc.trim() || null });
      toast('Đã lưu cấu hình hoá đơn điện tử.');
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="page-pad">
      <div className="card einv-settings">
        <div className="card-title">Kết nối mặc định
          <a className="link small" style={{ marginLeft: 12, fontWeight: 400 }} href="#/sales/einvoice-connections">Nhiều kết nối / nhà cung cấp…</a></div>
        <div className="form-grid two">
          <label className="fld">Nhà cung cấp
            <select className="inp" value={f.provider} onChange={(e) => set({ provider: e.target.value, environment: providers.find((p) => p.code === e.target.value)?.test_only ? 'test' : f.environment })}>
              {providers.map((p) => <option key={p.code} value={p.code}>{p.name}</option>)}
            </select>
          </label>
          <label className="fld">Môi trường
            <select className="inp" value={f.environment} onChange={(e) => set({ environment: e.target.value })} disabled={prov?.test_only}>
              <option value="test">Thử nghiệm</option>
              <option value="production">Chính thức</option>
            </select>
          </label>
          <label className="fld">Mẫu số
            <select className="inp" value={f.template_code} onChange={(e) => set({ template_code: e.target.value })}>
              <option value="1">1 — Hoá đơn giá trị gia tăng</option>
              <option value="2">2 — Hoá đơn bán hàng</option>
            </select>
          </label>
          <label className="fld">Ký hiệu hoá đơn
            <input className="inp mono" maxLength={6} value={f.serial} onChange={(e) => set({ serial: e.target.value.toUpperCase() })} placeholder="C26TAA" />
          </label>
          <label className="fld">Hình thức thanh toán
            <select className="inp" value={f.payment_method} onChange={(e) => set({ payment_method: e.target.value })}>
              {['TM/CK', 'TM', 'CK', 'Bù trừ công nợ'].map((x) => <option key={x}>{x}</option>)}
            </select>
          </label>
          <span />
          <label className="fld span2">Địa chỉ API của nhà cung cấp
            <input className="inp" value={f.api_url} onChange={(e) => set({ api_url: e.target.value })} placeholder={prov?.api_url_hint ?? 'https://…'} disabled={f.provider === 'none'} />
          </label>
          <label className="fld">Tài khoản
            <input className="inp" value={f.username} onChange={(e) => set({ username: e.target.value })} autoComplete="off" disabled={f.provider === 'none'} />
          </label>
          <label className="fld">Tên biến môi trường chứa mật khẩu
            <input className="inp mono" value={f.secret_env} onChange={(e) => set({ secret_env: e.target.value })} placeholder="EINVOICE_PASSWORD" disabled={f.provider === 'none'} />
          </label>
        </div>
        <ul className="einv-help small muted">
          <li>Ký hiệu 6 ký tự: <b>C</b> (có mã của cơ quan thuế) hoặc <b>K</b> (không mã) · 2 số cuối năm lập · 1 chữ loại hoá đơn (T = đăng ký với CQT) · 2 chữ do đơn vị tự đặt. Ví dụ C{String(new Date().getFullYear()).slice(2)}TAA.</li>
          <li>Mật khẩu không lưu trong phần mềm: đặt nó vào biến môi trường trên máy chủ rồi ghi tên biến ở đây.</li>
          <li>Nhà cung cấp <b>Giả lập</b> chỉ để thử quy trình — cấp số và mã tra cứu giả, không gửi cơ quan thuế. <b>Viettel (SInvoice)</b>: nhà cung cấp ký số (HSM) và truyền
            cơ quan thuế; khai mã mẫu theo hệ thống Viettel ở danh mục ký hiệu.</li>
          <li>Phần này là <b>kết nối mặc định</b>. Thêm kết nối khác (nhà cung cấp khác, tài khoản chi nhánh, MST phát hành riêng) ở{' '}
            <a className="link" href="#/sales/einvoice-connections">Kết nối nhà cung cấp hoá đơn điện tử</a>, rồi gán cho từng ký hiệu.</li>
          <li>Thông tin người bán (tên, mã số thuế, địa chỉ) lấy từ danh mục <b>Đơn vị</b>.</li>
          <li>Mẫu số / ký hiệu ở đây là <b>ký hiệu mặc định</b>. Dùng nhiều ký hiệu (theo năm, theo cửa hàng, có mã / không mã): khai ở{' '}
            <a className="link" href="#/sales/einvoice-series">Mẫu số, ký hiệu hoá đơn</a> và chọn ký hiệu khi phát hành.</li>
        </ul>
        <div className="card-title" style={{ marginTop: 14 }}>Email gửi hoá đơn cho người mua</div>
        <div className="form-grid two">
          <label className="fld span2">Gửi kèm bản sao (CC) tới
            <input className="inp" value={f.email_cc} onChange={(e) => set({ email_cc: e.target.value })} placeholder="ketoan@congty.vn; banhang@congty.vn" data-testid="einv-cc" /></label>
          <label className="fld-check"><input type="checkbox" checked={f.auto_email} onChange={(e) => set({ auto_email: e.target.checked })} data-testid="einv-auto" />
            Phát hành xong tự gửi email hoá đơn (PDF + XML) cho người mua có email</label>
          <div><button type="button" className="btn btn-sm" onClick={() => setMailTpl(true)}><Mail size={13} /> Soạn mẫu thư gửi hoá đơn…</button></div>
        </div>
        <p className="muted small">Máy chủ gửi thư (SMTP) thiết lập ở Hệ thống › Cấu hình thư điện tử. Tối đa 5 địa chỉ CC, cách nhau dấu chấm phẩy.</p>
        {mailTpl && <MailTemplateDialog kind="einvoice" onClose={() => setMailTpl(false)} />}
        {err && <div className="form-error">{err}</div>}
        <div className="einv-actions">
          <button className="btn btn-primary" disabled={busy || !can('sys.admin')} onClick={save}><Save size={14} /> Lưu cấu hình</button>
        </div>
      </div>
      <SyncSettingsCard />
    </div>
  );
}

type SyncForm = { auto_refresh: boolean; refresh_days: number; payment_sync: boolean; payment_sync_days: number; cert_warn_days: number };

/** Đồng bộ với nhà cung cấp + cảnh báo chứng thư số (171) — lưu riêng với kết nối mặc định. */
function SyncSettingsCard() {
  const [f, setF] = useState<SyncForm | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<SyncForm>('/einvoice/sync-settings').then(setF).catch((e) => setErr(errorText(e)));
  }, []);
  if (!f) return err ? <div className="card einv-settings"><div className="form-error">{err}</div></div> : null;
  const set = (p: Partial<SyncForm>) => setF({ ...f, ...p });
  const num = (v: string) => (v === '' ? 0 : Math.trunc(Number(v)));

  async function save() {
    setErr('');
    setBusy(true);
    try {
      await put('/einvoice/sync-settings', f);
      toast('Đã lưu thiết lập đồng bộ.');
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="card einv-settings" style={{ marginTop: 12 }} data-testid="einv-sync-card">
      <div className="card-title">Đồng bộ với nhà cung cấp, chữ ký số</div>
      <div className="form-grid two">
        <label className="fld-check"><input type="checkbox" checked={f.auto_refresh} onChange={(e) => set({ auto_refresh: e.target.checked })} data-testid="sync-refresh" />
          Tự tra mã cơ quan thuế và lấy tệp (XML, PDF) từ nhà cung cấp</label>
        <label className="fld">Hoá đơn lập trong (ngày gần đây)
          <input className="inp num" type="number" min={1} max={365} value={f.refresh_days} onChange={(e) => set({ refresh_days: num(e.target.value) })} /></label>
        <label className="fld-check"><input type="checkbox" checked={f.payment_sync} onChange={(e) => set({ payment_sync: e.target.checked })} data-testid="sync-payment" />
          Tự báo trạng thái thanh toán theo sổ lên nhà cung cấp</label>
        <label className="fld">Hoá đơn lập trong (ngày gần đây)
          <input className="inp num" type="number" min={1} max={1095} value={f.payment_sync_days} onChange={(e) => set({ payment_sync_days: num(e.target.value) })} /></label>
        <label className="fld">Báo trước khi chứng thư số hết hạn (ngày)
          <input className="inp num" type="number" min={0} max={365} value={f.cert_warn_days} onChange={(e) => set({ cert_warn_days: num(e.target.value) })} data-testid="sync-cert" /></label>
      </div>
      <ul className="einv-help small muted">
        <li>Tiến trình nền chạy định kỳ (mặc định 10 phút) cho các đơn vị bật tự đồng bộ; nút <b>Đồng bộ nhà cung cấp</b> ở màn Hoá đơn điện tử chạy ngay.</li>
        <li><span>Hoá đơn <b>đã thanh toán</b> khi mọi chứng từ của hoá đơn đã ghi sổ và: thu tiền ngay (Nợ TK 111 / 112), hoặc phần còn nợ của chứng từ trên TK công nợ
          (theo đối trừ đích danh, phần còn lại trừ theo hạn sớm nhất) bằng 0. Chỉ theo dõi hoá đơn gốc / thay thế còn hiệu lực, qua nhà cung cấp có ghi nhận thanh toán.</span></li>
        <li><span>Nhà cung cấp ký số hoá đơn bằng chứng thư của đơn vị lưu tại nhà cung cấp (HSM). Chứng thư số khai trên tờ khai{' '}
          <a className="link" href="#/sales/einvoice-registration">01/ĐKTĐ-HĐĐT</a> đã được chấp nhận — sắp hết hạn thì báo ở Việc cần làm để gia hạn và khai thay đổi.</span></li>
      </ul>
      {err && <div className="form-error">{err}</div>}
      <div className="einv-actions">
        <button className="btn btn-primary" disabled={busy || !can('sys.admin')} onClick={save} data-testid="sync-save"><Save size={14} /> Lưu thiết lập đồng bộ</button>
      </div>
    </div>
  );
}
