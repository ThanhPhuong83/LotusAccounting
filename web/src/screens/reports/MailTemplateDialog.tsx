import { useEffect, useMemo, useRef, useState } from 'react';
import { Eye, Plus, RotateCcw, Trash2 } from 'lucide-react';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Mẫu thư nhắc (nhiều mức theo số ngày quá hạn), theo loại thư

type Tpl = { min_days: number; subject: string; body: string };
type Field = { key: string; label: string; block: boolean };
type Data = { kind: MailKind; title: string; is_default: boolean; templates: Tpl[]; default: { subject: string; body: string }; fields: Field[] };
type PartnerRow = { id: number; code: string; name: string; is_customer: boolean; is_supplier: boolean; is_active: boolean };

/** Loại thư nhắc: nhắc nợ khách hàng (131), phải thu nội bộ / khác (136, 138), trả trước nhà cung cấp (331). */
export type MailKind = 'debt-reminder' | 'other-reminder' | 'prepay-reminder' | 'invoice-request' | 'einvoice' | 'order' | 'quote-request';
const KINDS: { key: MailKind; label: string; who: string }[] = [
  { key: 'debt-reminder', label: 'Nhắc nợ khách hàng (131)', who: 'khách hàng' },
  { key: 'other-reminder', label: 'Phải thu nội bộ / khác (136, 138)', who: 'đối tượng' },
  { key: 'prepay-reminder', label: 'Trả trước nhà cung cấp (331)', who: 'nhà cung cấp' },
  { key: 'invoice-request', label: 'Đề nghị gửi hoá đơn', who: 'nhà cung cấp' },
  { key: 'einvoice', label: 'Gửi hoá đơn điện tử', who: 'khách hàng' },
  { key: 'order', label: 'Gửi đơn hàng, báo giá', who: 'khách hàng / nhà cung cấp' },
  { key: 'quote-request', label: 'Yêu cầu báo giá', who: 'nhà cung cấp' },
];
/** Loại thư theo TK nhắc. */
export const mailKindOf = (account: string): MailKind =>
  account.startsWith('331') ? 'prepay-reminder' : /^(136|138)/.test(account) ? 'other-reminder' : 'debt-reminder';

const levelName = (d: number, k?: MailKind) => (d === 0 ? 'Mặc định' : k === 'invoice-request' ? `Chờ hoá đơn từ ${d} ngày` : `Quá hạn từ ${d} ngày`);

/**
 * Soạn mẫu thư nhắc: văn bản + trường {{...}}; mỗi mức áp dụng khi số ngày quá hạn lâu nhất của đối tượng đạt "từ N ngày".
 * kind: mở sẵn một loại (từ hộp thư nhắc của đối tượng), trống = chọn loại ở đầu hộp (initialKind: loại chọn sẵn). account: TK để xem thử (136 hay 138…).
 */
export function MailTemplateDialog({ onClose, partnerId, kind: fixedKind, initialKind, account }: {
  onClose: () => void; partnerId?: number | null; kind?: MailKind; initialKind?: MailKind; account?: string;
}) {
  const [kind, setKind] = useState<MailKind>(fixedKind ?? initialKind ?? 'debt-reminder');
  const [data, setData] = useState<Data | null>(null);
  const [list, setList] = useState<Tpl[]>([]);
  const [cur, setCur] = useState(0);
  const [partners, setPartners] = useState<PartnerRow[]>([]);
  const [pid, setPid] = useState<number | null>(partnerId ?? null);
  const [pv, setPv] = useState<{ subject: string; html: string; overdue: number; invoices: number } | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const lastFocus = useRef<'subject' | 'body'>('body');
  const subjectRef = useRef<HTMLInputElement>(null);
  const bodyRef = useRef<HTMLTextAreaElement>(null);
  const canEdit = can('sys.admin');

  useEffect(() => {
    setData(null);
    setPv(null);
    setCur(0);
    get<Data>(`/mail-templates/${kind}`).then((d) => { setData(d); setList(d.templates); }, (e) => setErr(errorText(e)));
  }, [kind]);
  useEffect(() => {
    get<PartnerRow[]>('/partners').then(setPartners, () => undefined);
  }, []);
  const who = KINDS.find((k) => k.key === kind)!.who;
  /** Thư gửi chứng từ: một mẫu, không có mức theo số ngày quá hạn. */
  const single = kind === 'einvoice' || kind === 'order' || kind === 'quote-request';
  const options = useMemo<ComboOption[]>(() => partners
    .filter((p) => p.is_active && (kind === 'debt-reminder' || kind === 'einvoice' ? p.is_customer : kind === 'prepay-reminder' || kind === 'invoice-request' || kind === 'quote-request' ? p.is_supplier : true))
    .map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners, kind]);
  const dirty = !!data && JSON.stringify(list) !== JSON.stringify(data.templates);
  async function switchKind(k: MailKind) {
    if (k === kind) return;
    if (dirty && !(await confirmDialog(<>Bỏ các thay đổi chưa lưu của mẫu đang soạn?</>, { okText: 'Bỏ thay đổi', danger: true }))) return;
    setKind(k);
  }
  const t = list[cur];
  const update = (patch: Partial<Tpl>) => setList(list.map((x, i) => (i === cur ? { ...x, ...patch } : x)));

  function insert(key: string) {
    if (!t) return;
    const token = `{{${key}}}`;
    const field = data?.fields.find((f) => f.key === key);
    const target = field?.block ? 'body' : lastFocus.current;
    const el = target === 'subject' ? subjectRef.current : bodyRef.current;
    const text = target === 'subject' ? t.subject : t.body;
    const start = el?.selectionStart ?? text.length;
    const end = el?.selectionEnd ?? text.length;
    // Trường khối (bảng, tài khoản, chữ ký) đứng thành đoạn riêng.
    const ins = field?.block ? `\n\n${token}\n\n` : token;
    const next = text.slice(0, start) + ins + text.slice(end);
    update(target === 'subject' ? { subject: next } : { body: next });
    setTimeout(() => { el?.focus(); el?.setSelectionRange(start + ins.length, start + ins.length); }, 0);
  }
  function addLevel() {
    const used = new Set(list.map((x) => x.min_days));
    const d = [30, 60, 90, 15, 120].find((x) => !used.has(x)) ?? Math.max(0, ...list.map((x) => x.min_days)) + 30;
    const base = list[cur] ?? { subject: data?.default.subject ?? '', body: data?.default.body ?? '' };
    setList([...list, { min_days: d, subject: base.subject, body: base.body }].sort((a, b) => a.min_days - b.min_days));
    setCur(list.filter((x) => x.min_days < d).length);
  }
  async function preview() {
    if (!t || !pid) return setErr(`Chọn ${who} để xem thử.`);
    setErr('');
    try {
      const acc = account && mailKindOf(account) === kind ? account : null;
      setPv(await post(`/mail-templates/${kind}/preview`, { partner_id: pid, subject: t.subject, body: t.body, account: acc }));
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function save(reset = false) {
    if (reset && !(await confirmDialog(<>Bỏ mọi mẫu đã soạn và dùng lại <b>mẫu thư mặc định</b> của phần mềm?</>, { okText: 'Dùng mẫu mặc định', danger: true }))) return;
    setBusy(true);
    setErr('');
    try {
      await put(`/mail-templates/${kind}`, { templates: reset ? [] : list });
      toast(reset ? 'Đã trở về mẫu mặc định.' : 'Đã lưu mẫu thư.');
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title={fixedKind ? `Mẫu ${data?.title.charAt(0).toLowerCase() ?? ''}${data?.title.slice(1) ?? ''}` : 'Mẫu thư nhắc'} onClose={onClose} width="min(1180px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{data?.is_default ? 'Đang dùng mẫu mặc định của phần mềm.' : `${data?.templates.length ?? 0} mức đã lưu.`}</span>}
        {canEdit && <button className="btn" disabled={busy} onClick={() => save(true)}><RotateCcw size={14} /> Dùng mẫu mặc định</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
        {canEdit && <button className="btn btn-primary" disabled={busy || !list.length} onClick={() => save()}>Lưu mẫu</button>}</>}>
      {!fixedKind && (
        <div className="toolbar" style={{ padding: 0, marginBottom: 8, border: 0 }}>
          <span className="muted small">Loại thư</span>
          <div className="seg">
            {KINDS.map((k) => <button key={k.key} className={k.key === kind ? 'on' : ''} onClick={() => switchKind(k.key)}>{k.label}</button>)}
          </div>
        </div>
      )}
      <div className="toolbar" style={{ padding: 0, marginBottom: 8, border: 0 }}>
        <div className="seg">
          {list.map((x, i) => <button key={x.min_days} className={i === cur ? 'on' : ''} onClick={() => { setCur(i); setPv(null); }}>{levelName(x.min_days, kind)}</button>)}
        </div>
        {canEdit && !single && <button className="btn btn-sm" disabled={list.length >= 5} onClick={addLevel}><Plus size={13} /> Thêm mức</button>}
        {canEdit && list.length > 1 && <button className="btn btn-sm" onClick={() => { setList(list.filter((_, i) => i !== cur)); setCur(0); setPv(null); }}><Trash2 size={13} /> Xoá mức này</button>}
      </div>
      {t && (
        <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) minmax(0, 1fr)', gap: 14 }}>
          <div>
            <div className="form-grid">
              {!single && <label className="fld"><span>Áp dụng khi quá hạn lâu nhất từ (ngày)</span>
                <MoneyInput value={t.min_days} decimals={0} disabled={!canEdit} onChange={(v) => update({ min_days: Math.max(0, Math.round(v ?? 0)) })} /></label>}
              <label className={'fld ' + (single ? 'span3' : 'span2')}><span>Tiêu đề</span>
                <input ref={subjectRef} className="inp" value={t.subject} disabled={!canEdit} onFocus={() => { lastFocus.current = 'subject'; }} onChange={(e) => update({ subject: e.target.value })} /></label>
            </div>
            <label className="fld" style={{ marginTop: 6 }}><span>Nội dung (dòng trống = sang đoạn mới)</span>
              <textarea ref={bodyRef} className="inp" rows={16} style={{ fontFamily: 'inherit', resize: 'vertical' }} value={t.body} disabled={!canEdit}
                onFocus={() => { lastFocus.current = 'body'; }} onChange={(e) => update({ body: e.target.value })} /></label>
            <div className="muted small" style={{ margin: '6px 0 4px' }}>Bấm để chèn trường vào chỗ con trỏ:</div>
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: 4 }}>
              {data?.fields.map((f) => (
                <button key={f.key} type="button" className="btn btn-sm" disabled={!canEdit} title={`{{${f.key}}}${f.block ? ' — đứng thành đoạn riêng' : ''}`} onClick={() => insert(f.key)}>
                  {f.label}</button>
              ))}
            </div>
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', minHeight: 0 }}>
            <div style={{ display: 'flex', gap: 6, alignItems: 'end' }}>
              <label className="fld" style={{ flex: 1 }}><span>Xem thử với {who}{account && mailKindOf(account) === kind ? ` (TK ${account})` : ''}</span>
                <Combo value={pid ? String(pid) : null} options={options} showValue dropdownWidth={380} onChange={(v) => setPid(v ? Number(v) : null)} placeholder={`Chọn ${who}`} /></label>
              <button className="btn" onClick={preview}><Eye size={14} /> Xem thử</button>
            </div>
            {pv ? (
              <>
                <div className="muted small" style={{ margin: '6px 0' }}>Tiêu đề: <b>{pv.subject}</b>{!single && <> · {pv.invoices} khoản quá hạn · {fmtMoney(pv.overdue)}</>}</div>
                <iframe title="Xem thử thư" className="mail-preview" sandbox="" srcDoc={pv.html} style={{ flex: 1, minHeight: 360 }} />
              </>
            ) : <div className="muted small pad">{kind === 'quote-request' ? 'Chọn nhà cung cấp rồi bấm Xem thử: dùng đề nghị mua hàng gần nhất của đơn vị.' : kind === 'order' ? 'Chọn đối tượng rồi bấm Xem thử: dùng đơn hàng, báo giá gần nhất của đối tượng (chưa có thì của đơn vị).' : kind === 'einvoice' ? 'Chọn khách hàng rồi bấm Xem thử: dùng hoá đơn gần nhất đã cấp số của khách (chưa có thì của đơn vị).'
              : `Chọn ${who} rồi bấm Xem thử để thấy thư thật (với số liệu quá hạn đến hôm nay).`}</div>}
          </div>
        </div>
      )}
    </Dialog>
  );
}
