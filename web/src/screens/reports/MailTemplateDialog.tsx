import { useEffect, useRef, useState } from 'react';
import { Eye, Plus, RotateCcw, Trash2 } from 'lucide-react';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Mẫu thư nhắc nợ (nhiều mức theo số ngày quá hạn)

type Tpl = { min_days: number; subject: string; body: string };
type Field = { key: string; label: string; block: boolean };
type Data = { is_default: boolean; templates: Tpl[]; default: { subject: string; body: string }; fields: Field[] };

const levelName = (d: number) => (d === 0 ? 'Mặc định' : `Quá hạn từ ${d} ngày`);

/** Soạn mẫu thư nhắc nợ: văn bản + trường {{...}}; mỗi mức áp dụng khi số ngày quá hạn lâu nhất của khách đạt "từ N ngày". */
export function MailTemplateDialog({ onClose, partnerId }: { onClose: () => void; partnerId?: number | null }) {
  const [data, setData] = useState<Data | null>(null);
  const [list, setList] = useState<Tpl[]>([]);
  const [cur, setCur] = useState(0);
  const [customers, setCustomers] = useState<ComboOption[]>([]);
  const [pid, setPid] = useState<number | null>(partnerId ?? null);
  const [pv, setPv] = useState<{ subject: string; html: string; overdue: number; invoices: number } | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const lastFocus = useRef<'subject' | 'body'>('body');
  const subjectRef = useRef<HTMLInputElement>(null);
  const bodyRef = useRef<HTMLTextAreaElement>(null);
  const canEdit = can('sys.admin');

  useEffect(() => {
    get<Data>('/mail-templates/debt-reminder').then((d) => { setData(d); setList(d.templates); }, (e) => setErr(errorText(e)));
    get<{ id: number; code: string; name: string; is_customer: boolean; is_active: boolean }[]>('/partners')
      .then((l) => setCustomers(l.filter((p) => p.is_customer && p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name }))), () => undefined);
  }, []);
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
    if (!t || !pid) return setErr('Chọn khách hàng để xem thử.');
    setErr('');
    try {
      setPv(await post('/mail-templates/debt-reminder/preview', { partner_id: pid, subject: t.subject, body: t.body }));
    } catch (e) {
      setErr(errorText(e));
    }
  }
  async function save(reset = false) {
    if (reset && !(await confirmDialog(<>Bỏ mọi mẫu đã soạn và dùng lại <b>mẫu thư mặc định</b> của phần mềm?</>, { okText: 'Dùng mẫu mặc định', danger: true }))) return;
    setBusy(true);
    setErr('');
    try {
      await put('/mail-templates/debt-reminder', { templates: reset ? [] : list });
      toast(reset ? 'Đã trở về mẫu mặc định.' : 'Đã lưu mẫu thư nhắc nợ.');
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title="Mẫu thư nhắc nợ" onClose={onClose} width="min(1180px, 96vw)"
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{data?.is_default ? 'Đang dùng mẫu mặc định của phần mềm.' : `${data?.templates.length ?? 0} mức đã lưu.`}</span>}
        {canEdit && <button className="btn" disabled={busy} onClick={() => save(true)}><RotateCcw size={14} /> Dùng mẫu mặc định</button>}
        <button className="btn" onClick={onClose}>Đóng</button>
        {canEdit && <button className="btn btn-primary" disabled={busy || !list.length} onClick={() => save()}>Lưu mẫu</button>}</>}>
      <div className="toolbar" style={{ padding: 0, marginBottom: 8, border: 0 }}>
        <div className="seg">
          {list.map((x, i) => <button key={x.min_days} className={i === cur ? 'on' : ''} onClick={() => { setCur(i); setPv(null); }}>{levelName(x.min_days)}</button>)}
        </div>
        {canEdit && <button className="btn btn-sm" disabled={list.length >= 5} onClick={addLevel}><Plus size={13} /> Thêm mức</button>}
        {canEdit && list.length > 1 && <button className="btn btn-sm" onClick={() => { setList(list.filter((_, i) => i !== cur)); setCur(0); setPv(null); }}><Trash2 size={13} /> Xoá mức này</button>}
      </div>
      {t && (
        <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) minmax(0, 1fr)', gap: 14 }}>
          <div>
            <div className="form-grid">
              <label className="fld"><span>Áp dụng khi quá hạn lâu nhất từ (ngày)</span>
                <MoneyInput value={t.min_days} decimals={0} disabled={!canEdit} onChange={(v) => update({ min_days: Math.max(0, Math.round(v ?? 0)) })} /></label>
              <label className="fld span2"><span>Tiêu đề</span>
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
              <label className="fld" style={{ flex: 1 }}><span>Xem thử với khách hàng</span>
                <Combo value={pid ? String(pid) : null} options={customers} showValue dropdownWidth={380} onChange={(v) => setPid(v ? Number(v) : null)} placeholder="Chọn khách hàng" /></label>
              <button className="btn" onClick={preview}><Eye size={14} /> Xem thử</button>
            </div>
            {pv ? (
              <>
                <div className="muted small" style={{ margin: '6px 0' }}>Tiêu đề: <b>{pv.subject}</b> · {pv.invoices} khoản quá hạn · {fmtMoney(pv.overdue)}</div>
                <iframe title="Xem thử thư" className="mail-preview" sandbox="" srcDoc={pv.html} style={{ flex: 1, minHeight: 360 }} />
              </>
            ) : <div className="muted small pad">Chọn khách hàng rồi bấm Xem thử để thấy thư thật (với số liệu nợ quá hạn đến hôm nay).</div>}
          </div>
        </div>
      )}
    </Dialog>
  );
}
