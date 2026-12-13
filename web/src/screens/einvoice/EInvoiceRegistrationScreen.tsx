import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, CheckCircle2, Download, FilePlus2, Pencil, Plus, RefreshCw, Send, Trash2, Undo2, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

type Cert = { issuer: string; serial: string; from: string | null; to: string | null; action: 'add' | 'extend' | 'stop' };
type Org = { name: string; tax_code: string; from: string | null; to: string | null; note: string | null };
/** Dòng mục 6 "Đăng ký ủy nhiệm lập hóa đơn" (thẻ DKUNhiem QĐ 1233/QĐ-CT Phần II mục I.2). */
type Deleg = {
  invoice_type_name: string; template_code: string; serial: string; party_tax_code: string; party_name: string;
  purpose: string; from: string | null; to: string | null; payment_method: string;
};
type Role = 'delegator' | 'receiver';
type Reg = {
  id: number; kind: 'new' | 'change'; reg_date: string; status: 'draft' | 'sent' | 'accepted' | 'rejected';
  with_code: boolean; without_code: boolean; cash_register: boolean; send_method: string | null; data_modes: string[]; invoice_types: string[];
  cash_register_no_code: boolean; hard_area: boolean; public_asset_body: boolean; foreign_platform: boolean;
  rep_phone: string | null; rep_id_no: string | null; rep_passport: string | null; rep_nationality_code: string; rep_nationality: string; rep_birth_date: string | null;
  providers: Org[]; transmitters: Org[]; delegation_role: Role | null; delegations: Deleg[];
  contact_name: string | null; contact_address: string | null; contact_email: string | null; contact_phone: string | null; place: string | null; signer: string | null;
  certificates: Cert[]; sent_date: string | null; transaction_no: string | null; accepted_date: string | null; notice_no: string | null;
  reject_reason: string | null; note: string | null; errors: string[]; legacy: boolean; format_version: string;
};
type Form = Omit<Reg, 'id' | 'status' | 'sent_date' | 'transaction_no' | 'accepted_date' | 'notice_no' | 'reject_reason' | 'errors' | 'legacy' | 'format_version'>;
type Status = { accepted: { id: number; accepted_date: string; notice_no: string | null } | null; pending: number; warnings: string[] };

const STATUS: Record<Reg['status'], { label: string; cls: string }> = {
  draft: { label: 'Nháp', cls: 'badge-info' }, sent: { label: 'Đã gửi CQT', cls: 'badge-warn' },
  accepted: { label: 'Được chấp nhận', cls: 'badge-ok' }, rejected: { label: 'Không chấp nhận', cls: 'badge-err' },
};
/** Loại hoá đơn (mục 4 mẫu TT 91/2026; legacy = có trên mẫu trước 01/7/2026). */
const TYPES: [string, string, boolean][] = [
  ['vat', 'Hoá đơn giá trị gia tăng', true], ['vat_receipt', 'Hoá đơn GTGT tích hợp biên lai thu thuế, phí, lệ phí', false],
  ['sales', 'Hoá đơn bán hàng', true], ['sales_receipt', 'Hoá đơn bán hàng tích hợp biên lai thu thuế, phí, lệ phí', false],
  ['commercial', 'Hoá đơn thương mại', false], ['foreign_supplier', 'Hoá đơn của nhà cung cấp ở nước ngoài (không có cơ sở thường trú tại VN)', false],
  ['public_asset', 'Hoá đơn bán tài sản công', true], ['reserve', 'Hoá đơn bán hàng dự trữ quốc gia', true],
  ['other', 'Các loại hoá đơn khác', true], ['voucher', 'Chứng từ được in, phát hành, sử dụng và quản lý như hoá đơn', true],
];
/** Phương thức chuyển dữ liệu (mục 3 mẫu TT 91/2026). */
const MODES: [string, string, boolean][] = [
  ['full', 'Chuyển đầy đủ nội dung từng hoá đơn', true], ['revenue', 'Chuyển dữ liệu bảng tổng hợp doanh thu (01/TH-DT)', false],
  ['summary', 'Chuyển theo bảng tổng hợp dữ liệu HĐĐT (01/TH-HĐĐT)', true], ['transactions', 'Chuyển cơ sở dữ liệu chi tiết giao dịch (01/TTGD)', false],
];
const TT91_FROM = '2026-07-01';
const ACTIONS: Record<Cert['action'], string> = { add: 'Thêm mới', extend: 'Gia hạn', stop: 'Ngừng sử dụng' };
/** Vai trò trên tờ khai ủy nhiệm (LDKUNhiem 1 / 2) — cột 5 mục 6 ghi bên còn lại (khoản 3 Điều 9 TT 91/2026). */
const ROLES: Record<Role, { label: string; party: string }> = {
  delegator: { label: 'Ủy nhiệm lập hoá đơn (đơn vị là bên ủy nhiệm)', party: 'Bên nhận ủy nhiệm' },
  receiver: { label: 'Nhận ủy nhiệm lập hoá đơn (đơn vị là bên nhận ủy nhiệm)', party: 'Bên ủy nhiệm' },
};
/** Ký hiệu mẫu hoá đơn điện tử (khoản 1 Phụ lục I TT 91/2026/TT-BTC). */
const TEMPLATE_NAMES: Record<string, string> = {
  '1': 'Hóa đơn giá trị gia tăng', '2': 'Hóa đơn bán hàng', '3': 'Hóa đơn bán tài sản công', '4': 'Hóa đơn bán hàng dự trữ quốc gia',
  '5': 'Các loại hóa đơn điện tử khác (tem, vé, thẻ, phiếu thu điện tử...)', '6': 'Chứng từ điện tử được sử dụng và quản lý như hóa đơn',
  '7': 'Hóa đơn thương mại điện tử', '8': 'Hóa đơn giá trị gia tăng tích hợp biên lai thu thuế, phí, lệ phí', '9': 'Hóa đơn bán hàng tích hợp biên lai thu thuế, phí, lệ phí',
};
const kindLabel = (r: Pick<Reg, 'kind' | 'delegation_role'>) =>
  r.delegation_role === 'delegator' ? 'Ủy nhiệm lập hoá đơn' : r.delegation_role === 'receiver' ? 'Nhận ủy nhiệm lập hoá đơn' : r.kind === 'new' ? 'Đăng ký mới' : 'Thay đổi thông tin';

/**
 * Tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử (mẫu 01/ĐKTĐ-HĐĐT): lập (điền sẵn), tải XML để ký / nộp qua cổng của cơ quan thuế hoặc
 * nhà cung cấp, ghi nhận đã gửi và kết quả; cảnh báo ký hiệu đang dùng chưa khớp hình thức / loại hoá đơn đã đăng ký.
 */
export function EInvoiceRegistrationScreen() {
  const [rows, setRows] = useState<Reg[]>([]);
  const [sel, setSel] = useState<Reg | null>(null);
  const [status, setStatus] = useState<Status | null>(null);
  const [loading, setLoading] = useState(false);
  const [editing, setEditing] = useState<{ id: number | null; form: Form } | null>(null);
  const [step, setStep] = useState<'submit' | 'accept' | 'reject' | null>(null);
  const canEdit = can('sys.admin');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const [list, st] = await Promise.all([get<Reg[]>('/einvoice/registrations'), get<Status>('/einvoice/registrations/status')]);
      setRows(list);
      setStatus(st);
      setSel((s) => list.find((r) => r.id === (selectId ?? s?.id)) ?? list[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, []);
  useEffect(() => {
    void load();
  }, [load]);

  async function create() {
    try {
      const d = await get<Form>('/einvoice/registrations/defaults');
      setEditing({ id: null, form: { ...d, reg_date: isoToday(), note: null } });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function act(fn: () => Promise<unknown>, ok: string) {
    try {
      await fn();
      toast(ok);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: Reg) {
    if (!(await confirmDialog('Xoá tờ khai nháp này?', { danger: true, okText: 'Xoá' }))) return;
    await act(() => del(`/einvoice/registrations/${r.id}`), 'Đã xoá.');
  }
  async function reopen(r: Reg) {
    if (!(await confirmDialog(r.status === 'sent' ? 'Đưa tờ khai về nháp (bỏ ngày gửi, mã giao dịch)?' : 'Bỏ kết quả của cơ quan thuế, đưa tờ khai về "Đã gửi"?', { okText: 'Mở lại' }))) return;
    await act(() => post(`/einvoice/registrations/${r.id}/reopen`), 'Đã mở lại.');
  }

  const columns = useMemo<Column<Reg>[]>(() => [
    { key: 'reg_date', title: 'Ngày lập', type: 'date', width: 92 },
    { key: 'kind', title: 'Loại tờ khai', width: 150, value: kindLabel },
    { key: 'status', title: 'Trạng thái', width: 130, value: (r) => STATUS[r.status].label, render: (r) => <span className={'badge ' + STATUS[r.status].cls}>{STATUS[r.status].label}</span> },
    { key: 'forms', title: 'Hình thức hoá đơn', width: 220, value: (r) => [r.with_code && 'Có mã', r.cash_register && 'Có mã từ MTT', r.cash_register_no_code && 'Không mã từ MTT', r.without_code && 'Không mã'].filter(Boolean).join(', ') },
    { key: 'format_version', title: 'XML', width: 60 },
    { key: 'invoice_types', title: 'Loại hoá đơn', width: 220, value: (r) => r.invoice_types.map((t) => TYPES.find((x) => x[0] === t)?.[1] ?? t).join(', ') },
    { key: 'certs', title: 'Chứng thư số', width: 90, align: 'right', value: (r) => r.certificates.length },
    { key: 'sent_date', title: 'Ngày gửi', type: 'date', width: 92 },
    { key: 'transaction_no', title: 'Mã giao dịch', width: 140 },
    { key: 'accepted_date', title: 'Ngày chấp nhận', type: 'date', width: 104 },
    { key: 'notice_no', title: 'Số thông báo', width: 130 },
    { key: 'note', title: 'Ghi chú', width: 260, value: (r) => r.reject_reason ?? (r.errors.length ? `Thiếu: ${r.errors.length} mục` : r.note ?? ''),
      cellClass: (r) => (r.reject_reason || r.errors.length ? 'text-err' : undefined) },
  ], []);

  const formOf = (r: Reg): Form => ({
    kind: r.kind, reg_date: r.reg_date.slice(0, 10), with_code: r.with_code, without_code: r.without_code, cash_register: r.cash_register,
    send_method: r.send_method, data_modes: r.data_modes, invoice_types: r.invoice_types, contact_name: r.contact_name, contact_address: r.contact_address,
    contact_email: r.contact_email, contact_phone: r.contact_phone, place: r.place, signer: r.signer, note: r.note,
    certificates: r.certificates.map((c) => ({ ...c, from: c.from?.slice(0, 19) ?? null, to: c.to?.slice(0, 19) ?? null })),
    cash_register_no_code: r.cash_register_no_code, hard_area: r.hard_area, public_asset_body: r.public_asset_body, foreign_platform: r.foreign_platform,
    rep_phone: r.rep_phone, rep_id_no: r.rep_id_no, rep_passport: r.rep_passport, rep_nationality_code: r.rep_nationality_code,
    rep_nationality: r.rep_nationality, rep_birth_date: r.rep_birth_date?.slice(0, 10) ?? null,
    providers: r.providers.map((o) => ({ ...o, from: o.from?.slice(0, 10) ?? null, to: o.to?.slice(0, 10) ?? null })),
    transmitters: r.transmitters.map((o) => ({ ...o, from: o.from?.slice(0, 10) ?? null, to: o.to?.slice(0, 10) ?? null })),
    delegation_role: r.delegation_role,
    delegations: r.delegations.map((x) => ({ ...x, from: x.from?.slice(0, 10) ?? null, to: x.to?.slice(0, 10) ?? null })),
  });

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={create}><Plus size={15} /> Lập tờ khai</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && setEditing({ id: sel.id, form: formOf(sel) })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="btn" disabled={!sel} onClick={() => sel && download(`/einvoice/registrations/${sel.id}/xml`, `01_DKTD_HDDT_${sel.id}.xml`).catch((e) => toast(errorText(e), 'error'))}>
          <Download size={15} /> Tải XML
        </button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!canEdit || sel?.status !== 'draft'} onClick={() => setStep('submit')}><Send size={15} /> Ghi nhận đã gửi</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'sent'} onClick={() => setStep('accept')}><CheckCircle2 size={15} /> CQT chấp nhận</button>
        <button className="btn" disabled={!canEdit || sel?.status !== 'sent'} onClick={() => setStep('reject')}><XCircle size={15} /> Không chấp nhận</button>
        <button className="btn" disabled={!canEdit || !sel || sel.status === 'draft'} onClick={() => sel && reopen(sel)}><Undo2 size={15} /> Mở lại</button>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      {status && (
        <div className={'check-strip ' + (status.accepted && status.warnings.length === 0 ? 'ok' : 'warn')} style={{ margin: '8px 12px 0' }} data-testid="reg-status">
          {status.accepted
            ? <><CheckCircle2 size={14} /> Đã được chấp nhận sử dụng hoá đơn điện tử ngày {fmtDate(status.accepted.accepted_date)}{status.accepted.notice_no ? ` (thông báo ${status.accepted.notice_no})` : ''}.</>
            : <><AlertTriangle size={14} /> Chưa có tờ khai được cơ quan thuế chấp nhận{status.pending ? ` — ${status.pending} tờ khai đang chờ kết quả` : ''}.</>}
          {status.warnings.map((w, i) => <span key={i} style={{ flexBasis: '100%' }}>• {w}</span>)}
        </div>
      )}
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading}
          onOpen={(r) => canEdit && r.status === 'draft' && setEditing({ id: r.id, form: formOf(r) })}
          storageKey="einvoice-registrations" exportName="To khai 01-DKTD-HDDT" emptyText="Chưa lập tờ khai đăng ký sử dụng hoá đơn điện tử" />
      </div>
      <div className="split-bottom page-pad">
        {sel && sel.errors.length > 0 && (
          <div className="check-strip warn" data-testid="reg-errors"><AlertTriangle size={14} /> Cần bổ sung trước khi gửi:
            {sel.errors.map((e, i) => <span key={i} style={{ flexBasis: '100%' }}>• {e}</span>)}
          </div>
        )}
        {sel && sel.errors.length === 0 && sel.status === 'draft' && (
          <div className="check-strip ok"><CheckCircle2 size={14} /> Tờ khai đủ thông tin — tải XML, ký số và nộp qua cổng của cơ quan thuế hoặc nhà cung cấp, rồi bấm "Ghi nhận đã gửi".</div>
        )}
        {sel && (
          <table className="mini-table" style={{ marginTop: 8 }}>
            <thead><tr><th>#</th><th>Tổ chức cung cấp chứng thư số</th><th>Số sê-ri</th><th>Từ ngày</th><th>Đến ngày</th><th>Hình thức</th></tr></thead>
            <tbody>
              {sel.certificates.map((c, i) => (
                <tr key={i}><td>{i + 1}</td><td>{c.issuer}</td><td className="mono">{c.serial}</td><td>{fmtCertTime(c.from, sel.legacy)}</td><td>{fmtCertTime(c.to, sel.legacy)}</td><td>{ACTIONS[c.action]}</td></tr>
              ))}
              {sel.certificates.length === 0 && <tr><td colSpan={6} className="muted">Chưa khai chứng thư số.</td></tr>}
            </tbody>
          </table>
        )}
        {sel?.delegation_role && (
          <table className="mini-table" style={{ marginTop: 8 }} data-testid="reg-delegations-view">
            <thead><tr><th>#</th><th>Tên loại hoá đơn ủy nhiệm</th><th>Ký hiệu mẫu</th><th>Ký hiệu</th><th>{ROLES[sel.delegation_role].party}</th><th>MST / số định danh</th>
              <th>Mục đích</th><th>Từ ngày</th><th>Đến ngày</th><th>Phương thức thanh toán</th></tr></thead>
            <tbody>
              {sel.delegations.map((x, i) => (
                <tr key={i}><td>{i + 1}</td><td>{x.invoice_type_name}</td><td>{x.template_code}</td><td className="mono">{x.serial}</td><td>{x.party_name}</td>
                  <td className="mono">{x.party_tax_code}</td><td>{x.purpose}</td><td>{fmtDate(x.from)}</td><td>{fmtDate(x.to)}</td><td>{x.payment_method}</td></tr>
              ))}
              {sel.delegations.length === 0 && <tr><td colSpan={10} className="muted">Chưa khai dòng ủy nhiệm.</td></tr>}
            </tbody>
          </table>
        )}
      </div>
      {editing && <RegDialog id={editing.id} initial={editing.form} onClose={() => setEditing(null)} onSaved={(id) => { setEditing(null); void load(id); }} />}
      {step && sel && (
        <StepDialog url={`/einvoice/registrations/${sel.id}`} step={step} what="tờ khai" acceptLabel="Số thông báo chấp nhận (01/TB-ĐKĐT)"
          onClose={() => setStep(null)} onDone={() => { setStep(null); void load(sel.id); }} />
      )}
    </div>
  );
}

/** Thời hạn chứng thư: mẫu mới khai đến giây (QĐ 1233/QĐ-CT), mẫu cũ chỉ ngày. */
function fmtCertTime(v: string | null, legacy: boolean) {
  if (!v) return '';
  return legacy || v.length < 19 ? fmtDate(v) : `${fmtDate(v)} ${v.slice(11, 19)}`;
}
const toDateTime = (v: string | null) => (v && v.length === 10 ? `${v}T00:00:00` : v);

function OrgTable({ title, rows, onChange, testId }: { title: string; rows: Org[]; onChange: (rows: Org[]) => void; testId: string }) {
  const setRow = (i: number, p: Partial<Org>) => onChange(rows.map((o, k) => (k === i ? { ...o, ...p } : o)));
  return (
    <div style={{ marginTop: 10 }} data-testid={testId}>
      <div className="small" style={{ fontWeight: 600 }}>{title}</div>
      <table className="mini-table">
        <thead><tr><th style={{ width: 30 }}>#</th><th>Tên tổ chức</th><th style={{ width: 140 }}>Mã số thuế</th><th style={{ width: 130 }}>Từ ngày</th>
          <th style={{ width: 130 }}>Đến ngày</th><th style={{ width: 180 }}>Ghi chú</th><th style={{ width: 30 }} /></tr></thead>
        <tbody>
          {rows.map((o, i) => (
            <tr key={i}>
              <td>{i + 1}</td>
              <td><input className="inp" value={o.name} onChange={(e) => setRow(i, { name: e.target.value })} /></td>
              <td><input className="inp mono" value={o.tax_code} onChange={(e) => setRow(i, { tax_code: e.target.value })} /></td>
              <td><DateInput value={o.from} onChange={(v) => setRow(i, { from: v })} /></td>
              <td><DateInput value={o.to} onChange={(v) => setRow(i, { to: v })} /></td>
              <td><input className="inp" value={o.note ?? ''} onChange={(e) => setRow(i, { note: e.target.value || null })} /></td>
              <td><button className="icon-btn" onClick={() => onChange(rows.filter((_, k) => k !== i))}><Trash2 size={13} /></button></td>
            </tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={7} className="muted">Không khai.</td></tr>}
        </tbody>
      </table>
      <button className="btn btn-sm" style={{ marginTop: 4 }} onClick={() => onChange([...rows, { name: '', tax_code: '', from: isoToday(), to: null, note: null }])}>
        <Plus size={13} /> Thêm dòng
      </button>
    </div>
  );
}

/** Mục 6 "Đăng ký ủy nhiệm lập hóa đơn": cột 5 ghi bên còn lại (bên nhận ủy nhiệm / bên ủy nhiệm) — điểm b khoản 3 Điều 9 TT 91/2026. */
function DelegTable({ role, rows, onChange }: { role: Role; rows: Deleg[]; onChange: (rows: Deleg[]) => void }) {
  const setRow = (i: number, p: Partial<Deleg>) => onChange(rows.map((x, k) => (k === i ? { ...x, ...p } : x)));
  const party = ROLES[role].party;
  return (
    <div style={{ marginTop: 10 }} data-testid="reg-delegations">
      <div className="small" style={{ fontWeight: 600 }}>6. Đăng ký ủy nhiệm lập hoá đơn</div>
      <div style={{ overflowX: 'auto' }}>
      <table className="mini-table" style={{ minWidth: 1500, tableLayout: 'fixed' }}>
        <thead><tr><th style={{ width: 30 }}>#</th><th style={{ width: 210 }}>Tên loại hoá đơn ủy nhiệm</th><th style={{ width: 64 }}>Mẫu</th><th style={{ width: 96 }}>Ký hiệu</th>
          <th style={{ width: 210 }}>{party}</th><th style={{ width: 136 }}>MST / số định danh</th><th style={{ width: 210 }}>Mục đích ủy nhiệm</th><th style={{ width: 140 }}>Từ ngày</th>
          <th style={{ width: 140 }}>Đến ngày</th><th style={{ width: 200 }}>Phương thức thanh toán</th><th style={{ width: 34 }} /></tr></thead>
        <tbody>
          {rows.map((x, i) => (
            <tr key={i}>
              <td>{i + 1}</td>
              <td><input className="inp" data-testid={`deleg-type-${i}`} value={x.invoice_type_name} onChange={(e) => setRow(i, { invoice_type_name: e.target.value })} /></td>
              <td><select className="inp" data-testid={`deleg-template-${i}`} value={x.template_code}
                onChange={(e) => {
                  const t = e.target.value;
                  // Gợi ý tên loại hoá đơn theo ký hiệu mẫu khi chưa nhập hoặc đang là tên gợi ý trước.
                  const auto = !x.invoice_type_name || Object.values(TEMPLATE_NAMES).includes(x.invoice_type_name);
                  setRow(i, { template_code: t, ...(auto ? { invoice_type_name: TEMPLATE_NAMES[t] ?? '' } : {}) });
                }}>
                {Object.keys(TEMPLATE_NAMES).map((k) => <option key={k} value={k}>{k}</option>)}</select></td>
              <td><input className="inp mono" data-testid={`deleg-serial-${i}`} maxLength={6} value={x.serial} onChange={(e) => setRow(i, { serial: e.target.value.toUpperCase() })} /></td>
              <td><input className="inp" data-testid={`deleg-party-${i}`} value={x.party_name} onChange={(e) => setRow(i, { party_name: e.target.value })} /></td>
              <td><input className="inp mono" data-testid={`deleg-tax-${i}`} value={x.party_tax_code} onChange={(e) => setRow(i, { party_tax_code: e.target.value })} /></td>
              <td><input className="inp" data-testid={`deleg-purpose-${i}`} value={x.purpose} onChange={(e) => setRow(i, { purpose: e.target.value })} /></td>
              <td><DateInput value={x.from} onChange={(v) => setRow(i, { from: v })} /></td>
              <td><DateInput value={x.to} onChange={(v) => setRow(i, { to: v })} /></td>
              <td><input className="inp" data-testid={`deleg-pay-${i}`} value={x.payment_method} onChange={(e) => setRow(i, { payment_method: e.target.value })} /></td>
              <td><button className="icon-btn" onClick={() => onChange(rows.filter((_, k) => k !== i))}><Trash2 size={13} /></button></td>
            </tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={11} className="muted">Chưa khai dòng ủy nhiệm.</td></tr>}
        </tbody>
      </table>
      </div>
      <button className="btn btn-sm" style={{ marginTop: 4 }} data-testid="deleg-add"
        onClick={() => onChange([...rows, { invoice_type_name: TEMPLATE_NAMES['1'], template_code: '1', serial: '', party_tax_code: '', party_name: '', purpose: '', from: isoToday(), to: null, payment_method: '' }])}>
        <Plus size={13} /> Thêm dòng
      </button>
      <div className="muted small" style={{ marginTop: 4 }}>Phương thức thanh toán: ghi rõ trách nhiệm thanh toán tiền hàng hoá, dịch vụ trên hoá đơn ủy nhiệm (điểm a khoản 2 Điều 9 TT 91/2026), tối đa 50 ký tự.</div>
    </div>
  );
}

function RegDialog({ id, initial, onClose, onSaved }: { id: number | null; initial: Form; onClose: () => void; onSaved: (id: number) => void }) {
  const [f, setF] = useState<Form>(initial);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const set = (p: Partial<Form>) => setF((x) => ({ ...x, ...p }));
  const setCert = (i: number, p: Partial<Cert>) => set({ certificates: f.certificates.map((c, k) => (k === i ? { ...c, ...p } : c)) });
  const toggle = (k: 'invoice_types' | 'data_modes', t: string) => set({ [k]: f[k].includes(t) ? f[k].filter((x) => x !== t) : [...f[k], t] } as Partial<Form>);
  const legacy = f.reg_date < TT91_FROM;
  const noCode = f.without_code || (!legacy && f.cash_register_no_code);
  const vn = (f.rep_nationality_code || '').toUpperCase() === 'VN';
  const deleg = f.delegation_role !== null;

  async function save() {
    setBusy(true);
    setErr('');
    try {
      const body = {
        ...f,
        // Mẫu cũ chỉ có các mục sẵn có trước 01/7/2026 — bỏ các mục chỉ có trên mẫu TT 91.
        invoice_types: legacy ? f.invoice_types.filter((t) => TYPES.find((x) => x[0] === t)?.[2]) : f.invoice_types,
        data_modes: (legacy ? f.data_modes.filter((m) => MODES.find((x) => x[0] === m)?.[2]) : f.data_modes),
        cash_register_no_code: !legacy && f.cash_register_no_code, hard_area: !legacy && f.hard_area,
        public_asset_body: !legacy && f.public_asset_body, foreign_platform: !legacy && f.foreign_platform,
        certificates: f.certificates.filter((c) => c.issuer || c.serial).map((c) => (legacy ? c : { ...c, from: toDateTime(c.from), to: toDateTime(c.to) })),
        providers: legacy || deleg ? [] : f.providers.filter((o) => o.name || o.tax_code),
        transmitters: legacy || deleg ? [] : f.transmitters.filter((o) => o.name || o.tax_code),
        delegations: deleg ? f.delegations.filter((x) => x.serial || x.party_tax_code || x.party_name) : [],
      };
      const r = id ? await put<{ id: number }>(`/einvoice/registrations/${id}`, body) : await post<{ id: number }>('/einvoice/registrations', body);
      toast('Đã lưu tờ khai.');
      onSaved(r.id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  const txt = (k: keyof Form, label: string, span = '') => (
    <label className={'fld ' + span}><span>{label}</span>
      <input className="inp" value={(f[k] as string | null) ?? ''} onChange={(e) => set({ [k]: e.target.value || null } as Partial<Form>)} /></label>
  );
  const chk = (k: keyof Form, label: string, disabled = false) => (
    <label className="fld-check"><input type="checkbox" disabled={disabled} checked={!!f[k]} onChange={(e) => set({ [k]: e.target.checked } as Partial<Form>)} /> {label}</label>
  );
  return (
    <Dialog title={`${id ? 'Sửa' : 'Lập'} tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử (01/ĐKTĐ-HĐĐT)`} onClose={onClose} width={980}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Lưu nháp được khi chưa đủ thông tin; kiểm tra đầy đủ khi ghi nhận đã gửi.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}><FilePlus2 size={14} /> Lưu</button></>}>
      <div className={'check-strip ' + (legacy ? 'warn' : 'ok')} data-testid="reg-form-version">
        {legacy
          ? <>Ngày lập trước 01/7/2026: mẫu cũ, XML 2.1.0 — chỉ các mục có trên mẫu cũ.</>
          : <>Mẫu 01/ĐKTĐ-HĐĐT Phụ lục III Thông tư 91/2026/TT-BTC, XML 2.1.1 (QĐ 1233/QĐ-CT).</>}
      </div>
      <div className="form-grid" style={{ marginTop: 8 }}>
        <label className="fld span2"><span>Nội dung tờ khai</span>
          <select className="inp" data-testid="reg-content" value={f.delegation_role ?? ''}
            onChange={(e) => {
              const role = (e.target.value || null) as Role | null;
              // Ủy nhiệm là thay đổi thông tin đăng ký (điểm a khoản 3 Điều 9 TT 91/2026).
              set({ delegation_role: role, ...(role ? { kind: 'change' as const } : {}) });
            }}>
            <option value="">Đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử</option>
            {!legacy && Object.entries(ROLES).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </select></label>
        <label className="fld"><span>Loại tờ khai</span>
          <select className="inp" disabled={deleg} value={f.kind} onChange={(e) => set({ kind: e.target.value as Form['kind'] })}>
            <option value="new">Đăng ký mới</option><option value="change">Thay đổi thông tin</option>
          </select></label>
        <label className="fld"><span>Ngày lập</span><DateInput value={f.reg_date} onChange={(v) => set({ reg_date: v ?? isoToday() })} /></label>
        {txt('place', 'Địa danh (nơi lập)')}
        {txt('contact_address', 'Địa chỉ liên hệ', 'span2')}
        {txt('contact_email', 'Thư điện tử')}
        {txt('contact_name', legacy ? 'Người liên hệ' : 'Người liên hệ (không bắt buộc)')}
        {txt('contact_phone', legacy ? 'Điện thoại liên hệ' : 'Điện thoại liên hệ (không bắt buộc)')}
      </div>
      <div className="small" style={{ fontWeight: 600, marginTop: 10 }}>Người đại diện theo pháp luật</div>
      <div className="form-grid" data-testid="reg-rep">
        {txt('signer', 'Họ và tên')}
        {!legacy && txt('rep_phone', 'Điện thoại')}
        {!legacy && <label className="fld"><span>Ngày sinh</span><DateInput value={f.rep_birth_date} onChange={(v) => set({ rep_birth_date: v })} /></label>}
        {!legacy && (
          <label className="fld"><span>Mã quốc tịch (Phụ lục XIX)</span>
            <input className="inp mono" maxLength={2} value={f.rep_nationality_code}
              onChange={(e) => {
                const code = e.target.value.toUpperCase();
                set({ rep_nationality_code: code, ...(code === 'VN' ? { rep_nationality: 'Việt Nam' } : {}) });
              }} /></label>
        )}
        {!legacy && txt('rep_nationality', 'Quốc tịch')}
        {!legacy && txt('rep_id_no', vn ? 'Số định danh cá nhân (12 số)' : 'Số định danh cá nhân (nếu có)')}
        {!legacy && txt('rep_passport', vn ? 'Số hộ chiếu (nếu có)' : 'Số hộ chiếu')}
      </div>
      {deleg && (
        <div className="check-strip ok" style={{ marginTop: 8 }} data-testid="reg-deleg-note">
          Tờ khai thay đổi thông tin khi {f.delegation_role === 'delegator' ? 'ủy nhiệm' : 'nhận ủy nhiệm'} lập hoá đơn (khoản 3 Điều 9 TT 91/2026; XML QĐ 1233/QĐ-CT Phần II mục I.2):
          mục 5 khai chứng thư số của cả hai bên; mục 6 ghi thông tin {f.delegation_role === 'delegator' ? 'bên nhận ủy nhiệm' : 'bên ủy nhiệm'}.
          Chấm dứt trước thời hạn: lập tờ khai mới với ngày "Đến ngày" là ngày chấm dứt. Hợp đồng / thỏa thuận ủy nhiệm do hai bên lưu giữ (khoản 2 Điều 9).
        </div>
      )}
      {!deleg && <>
      <div className="form-grid" style={{ marginTop: 8 }}>
        <div className="fld"><span>1. Hình thức hoá đơn</span>
          {chk('with_code', 'Có mã của cơ quan thuế')}
          {chk('cash_register', 'Có mã của cơ quan thuế khởi tạo từ máy tính tiền')}
          {!legacy && chk('cash_register_no_code', 'Không có mã của cơ quan thuế khởi tạo từ máy tính tiền')}
          {chk('without_code', 'Không có mã của cơ quan thuế')}
        </div>
        <div className="fld"><span>2. Hình thức gửi dữ liệu</span>
          {!legacy && <>
            <span className="muted small">a) Hoá đơn có mã:</span>
            {chk('hard_area', 'DN nhỏ và vừa, HTX, hộ / cá nhân kinh doanh tại địa bàn KT-XH khó khăn, đặc biệt khó khăn (khoản 1 Điều 11 NĐ 254/2026)', !(f.with_code || f.cash_register))}
            {chk('public_asset_body', 'Cơ quan thuế / cơ quan được giao tổ chức, xử lý tài sản công (khoản 2 Điều 11 NĐ 254/2026)', !(f.with_code || f.cash_register))}
            <span className="muted small">b) Hoá đơn không mã:</span>
          </>}
          <select className="inp" disabled={!noCode} value={f.send_method ?? ''} onChange={(e) => set({ send_method: e.target.value || null })}>
            <option value="">—</option><option value="direct">Chuyển dữ liệu trực tiếp đến cơ quan thuế</option><option value="provider">Thông qua tổ chức cung cấp dịch vụ HĐĐT</option>
          </select>
          {!legacy && chk('foreign_platform', 'Tổ chức nước ngoài kinh doanh qua nền tảng thương mại điện tử, nền tảng số khác (điểm a.1.3 khoản 3 Điều 16 NĐ 254/2026)', !noCode)}
        </div>
        <div className="fld"><span>3. Phương thức chuyển dữ liệu (hoá đơn không mã)</span>
          {MODES.filter((m) => !legacy || m[2]).map(([k, label]) => (
            <label key={k} className="fld-check"><input type="checkbox" disabled={!noCode} checked={f.data_modes.includes(k)} onChange={() => toggle('data_modes', k)} /> {label}</label>
          ))}
        </div>
      </div>
      <div className="fld" style={{ marginTop: 8 }}><span>4. Loại hoá đơn sử dụng</span>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '0 16px' }}>
          {TYPES.filter((t) => !legacy || t[2]).map(([k, label]) => (
            <label key={k} className="fld-check"><input type="checkbox" checked={f.invoice_types.includes(k)} onChange={() => toggle('invoice_types', k)} /> {label}</label>
          ))}
        </div>
      </div>
      </>}
      <div className="small" style={{ fontWeight: 600, marginTop: 10 }}>5. Danh sách chứng thư số sử dụng{deleg ? ' (của cả bên ủy nhiệm và bên nhận ủy nhiệm)' : ''}</div>
      <table className="mini-table">
        <thead><tr><th style={{ width: 30 }}>#</th><th>Tổ chức cung cấp chứng thư số</th><th style={{ width: 190 }}>Số sê-ri chứng thư</th><th style={{ width: legacy ? 130 : 190 }}>Từ ngày</th>
          <th style={{ width: legacy ? 130 : 190 }}>Đến ngày</th><th style={{ width: 120 }}>Hình thức</th><th style={{ width: 30 }} /></tr></thead>
        <tbody>
          {f.certificates.map((c, i) => (
            <tr key={i}>
              <td>{i + 1}</td>
              <td><input className="inp" value={c.issuer} onChange={(e) => setCert(i, { issuer: e.target.value })} /></td>
              <td><input className="inp mono" value={c.serial} onChange={(e) => setCert(i, { serial: e.target.value })} /></td>
              {legacy ? <>
                <td><DateInput value={c.from?.slice(0, 10) ?? null} onChange={(v) => setCert(i, { from: v })} /></td>
                <td><DateInput value={c.to?.slice(0, 10) ?? null} onChange={(v) => setCert(i, { to: v })} /></td>
              </> : <>
                <td><input className="inp" type="datetime-local" step={1} data-testid={`cert-from-${i}`} value={toDateTime(c.from) ?? ''} onChange={(e) => setCert(i, { from: e.target.value ? toDateTime(e.target.value.length === 16 ? e.target.value + ':00' : e.target.value) : null })} /></td>
                <td><input className="inp" type="datetime-local" step={1} data-testid={`cert-to-${i}`} value={toDateTime(c.to) ?? ''} onChange={(e) => setCert(i, { to: e.target.value ? toDateTime(e.target.value.length === 16 ? e.target.value + ':00' : e.target.value) : null })} /></td>
              </>}
              <td><select className="inp" value={c.action} onChange={(e) => setCert(i, { action: e.target.value as Cert['action'] })}>
                {Object.entries(ACTIONS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></td>
              <td><button className="icon-btn" onClick={() => set({ certificates: f.certificates.filter((_, k) => k !== i) })}><Trash2 size={13} /></button></td>
            </tr>
          ))}
        </tbody>
      </table>
      <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => set({ certificates: [...f.certificates, { issuer: '', serial: '', from: legacy ? isoToday() : `${isoToday()}T00:00:00`, to: null, action: 'add' }] })}>
        <Plus size={13} /> Thêm chứng thư số
      </button>
      {deleg && f.delegation_role && (
        <DelegTable role={f.delegation_role} rows={f.delegations} onChange={(rows) => set({ delegations: rows })} />
      )}
      {!legacy && !deleg && <>
        <OrgTable title="7. Tổ chức cung cấp dịch vụ hoá đơn điện tử" rows={f.providers} onChange={(rows) => set({ providers: rows })} testId="reg-providers" />
        <OrgTable title="8. Đơn vị truyền nhận dữ liệu" rows={f.transmitters} onChange={(rows) => set({ transmitters: rows })} testId="reg-transmitters" />
        <div className="muted small" style={{ marginTop: 6 }}>Mục 6 (ủy nhiệm lập hoá đơn): chọn "Nội dung tờ khai" là ủy nhiệm / nhận ủy nhiệm — tờ khai riêng.
          Chưa hỗ trợ khai trên phần mềm: mục 9 / 9a (đơn vị hạch toán phụ thuộc, đơn vị được ủy quyền tra cứu), 10 (tạm ngừng sử dụng) — khai trực tiếp trên cổng của cơ quan thuế.</div>
      </>}
      <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú</span>
        <input className="inp" value={f.note ?? ''} onChange={(e) => set({ note: e.target.value || null })} /></label>
    </Dialog>
  );
}

/** Ghi nhận đã gửi / kết quả của cơ quan thuế cho tờ khai, thông báo gửi cơ quan thuế (POST {url}/submit | accept | reject). */
export function StepDialog({ url, step, what, acceptLabel, onClose, onDone }: {
  url: string; step: 'submit' | 'accept' | 'reject'; what: string; acceptLabel: string; onClose: () => void; onDone: () => void;
}) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [ref, setRef] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const title = step === 'submit' ? `Ghi nhận đã gửi ${what}` : step === 'accept' ? `Cơ quan thuế chấp nhận / tiếp nhận ${what}` : `Cơ quan thuế không chấp nhận ${what}`;
  async function submit() {
    setBusy(true);
    setErr('');
    try {
      await post(`${url}/${step}`, step === 'reject' ? { date, reason: ref } : { date, reference: ref || null });
      toast('Đã ghi nhận.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={title} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={submit}>Ghi nhận</button></>}>
      <div className="form-grid two">
        {step !== 'reject' && <label className="fld"><span>{step === 'submit' ? 'Ngày gửi' : 'Ngày chấp nhận'}</span><DateInput value={date} onChange={setDate} /></label>}
        <label className={'fld' + (step === 'reject' ? ' span2' : '')}>
          <span>{step === 'submit' ? 'Mã giao dịch điện tử' : step === 'accept' ? acceptLabel : 'Lý do không chấp nhận'}</span>
          <input className="inp" value={ref} onChange={(e) => setRef(e.target.value)} /></label>
      </div>
    </Dialog>
  );
}
