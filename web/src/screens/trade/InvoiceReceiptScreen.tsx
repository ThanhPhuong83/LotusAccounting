import { useEffect, useMemo, useState } from 'react';
import { FileCheck2, FileText, Mail, Plus, RefreshCw, Send, Trash2, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { takeDrill } from '../../lib/drill';
import { openTradeVoucher } from './tradeTypes';
import { MailTemplateDialog } from '../reports/MailTemplateDialog';

/** Điền sẵn hộp nhận hoá đơn từ hoá đơn điện tử trong hộp hoá đơn đầu vào. groups: chỉ khi chọn đúng một hoá đơn mua. */
export type ReceiptPrefill = {
  partner_id: number; invoice_series: string; invoice_no: string; invoice_date: string | null; purchase_ids: number[];
  groups: { rate: number | null; base: number; vat: number }[] | null;
};

/** Một nhóm thuế suất của hoá đơn mua khi nhận hoá đơn (rate null = không chịu thuế). */
type Group = { rate: number | null; base: number; vat: number };
type Pending = {
  id: number; voucher_no: string; voucher_date: string; partner_id: number; partner_name: string | null; description: string | null;
  net: number; days: number; groups: Group[];
};
type Receipt = {
  id: number; receipt_date: string; partner_id: number; partner_code: string; partner_name: string; invoice_series: string | null; invoice_no: string;
  invoice_date: string; description: string | null; net_amount: number; vat_amount: number; voucher_id: number | null; voucher_no: string | null;
  purchases: string | null; created_by_name: string | null;
};

const RATE_OPTS: ComboOption[] = [10, 8, 5, 0].map((r) => ({ value: String(r), label: `${r}%` }));
const vatOf = (base: number, rate: number | null) => (rate && rate > 0 ? Math.round((base * rate) / 100) : 0);

/**
 * Nhận hoá đơn (hàng về trước, hoá đơn về sau): danh sách hoá đơn mua chưa nhận hoá đơn (chờ bao lâu), các lần đã nhận.
 * Nhận: chọn người bán + các hoá đơn mua, nhập ký hiệu / số / ngày hoá đơn, thuế từng thuế suất → chứng từ NH Nợ 1331 / Có 331, lên bảng kê mua vào.
 */
export function InvoiceReceiptScreen() {
  const [tab, setTab] = useState<'pending' | 'done'>('pending');
  const [pending, setPending] = useState<Pending[]>([]);
  const [receipts, setReceipts] = useState<Receipt[]>([]);
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [selP, setSelP] = useState<Pending | null>(null);
  const [selR, setSelR] = useState<Receipt | null>(null);
  const [dialog, setDialog] = useState<{ partnerId: number | null; ids: number[]; prefill?: ReceiptPrefill } | null>(null);
  // Từ Hộp hoá đơn đầu vào: mở hộp nhận hoá đơn điền sẵn số / ngày / thuế, chọn sẵn hoá đơn mua khớp tiền (khi danh sách chờ đã tải).
  const [drill, setDrill] = useState(() => takeDrill<ReceiptPrefill>('purchase/invoice-receipts'));
  const [mail, setMail] = useState<Pending | null>(null);
  const [tpl, setTpl] = useState(false);
  const [loading, setLoading] = useState(false);
  const canPost = can('voucher.post');

  async function load() {
    setLoading(true);
    try {
      const [p, r] = await Promise.all([
        get<Pending[]>('/invoice-receipts/pending'),
        from && to ? get<Receipt[]>('/invoice-receipts', { from, to }) : Promise.resolve([] as Receipt[]),
      ]);
      setPending(p);
      setReceipts(r);
      setSelP((s) => (s ? p.find((x) => x.id === s.id) ?? null : null));
      setSelR((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => { void load(); }, [from, to]);
  useEffect(() => {
    if (!drill || loading || !pending.some((p) => p.partner_id === drill.partner_id)) return;
    setDialog({ partnerId: drill.partner_id, ids: drill.purchase_ids, prefill: drill });
    setDrill(null);
  }, [drill, pending, loading]);

  async function remove(r: Receipt) {
    if (!(await confirmDialog(<>Xoá lần nhận hoá đơn <b>{r.invoice_series ? r.invoice_series + '-' : ''}{r.invoice_no}</b>? Chứng từ thuế {r.voucher_no ?? ''} bị xoá,
      các hoá đơn mua {r.purchases} trở lại chờ hoá đơn.</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/invoice-receipts/${r.id}`);
      toast('Đã xoá lần nhận hoá đơn.');
      void load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const pCols = useMemo<Column<Pending>[]>(() => [
    { key: 'voucher_date', title: 'Ngày', type: 'date', width: 88 },
    { key: 'voucher_no', title: 'Hoá đơn mua', width: 120 },
    { key: 'partner_name', title: 'Nhà cung cấp', width: 260 },
    { key: 'description', title: 'Diễn giải', width: 260 },
    { key: 'net', title: 'Tiền hàng', type: 'money', width: 130 },
    { key: 'vat', title: 'Thuế dự kiến', type: 'money', width: 115, value: (r) => r.groups.reduce((s, g) => s + Number(g.vat), 0) },
    { key: 'days', title: 'Chờ (ngày)', type: 'number', decimals: 0, width: 90 },
  ], []);
  const rCols = useMemo<Column<Receipt>[]>(() => [
    { key: 'receipt_date', title: 'Ngày nhận', type: 'date', width: 88 },
    { key: 'invoice_no', title: 'Số hoá đơn', width: 150, value: (r) => `${r.invoice_series ? r.invoice_series + '-' : ''}${r.invoice_no}` },
    { key: 'invoice_date', title: 'Ngày HĐ', type: 'date', width: 88 },
    { key: 'partner_name', title: 'Nhà cung cấp', width: 240 },
    { key: 'purchases', title: 'Hoá đơn mua', width: 200 },
    { key: 'net_amount', title: 'Tiền hàng', type: 'money', width: 125 },
    { key: 'vat_amount', title: 'Thuế GTGT', type: 'money', width: 110 },
    { key: 'voucher_no', title: 'Chứng từ thuế', width: 115 },
    { key: 'created_by_name', title: 'Người lập', width: 140 },
  ], []);

  const waiting = pending.filter((p) => p.days > 30).length;
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg">
          <button className={tab === 'pending' ? 'on' : ''} onClick={() => setTab('pending')}>Chờ hoá đơn ({pending.length})</button>
          <button className={tab === 'done' ? 'on' : ''} onClick={() => setTab('done')}>Đã nhận</button>
        </div>
        <button className="btn btn-primary" disabled={!canPost || pending.length === 0}
          onClick={() => setDialog({ partnerId: selP?.partner_id ?? null, ids: selP ? [selP.id] : [] })}><FileCheck2 size={14} /> Nhận hoá đơn</button>
        {tab === 'pending' && (
          <>
            <button className="btn" disabled={!selP || !can('voucher.edit')} onClick={() => selP && setMail(selP)} title="Gửi thư đề nghị nhà cung cấp xuất hoá đơn cho mọi lần nhận hàng chưa có hoá đơn"><Mail size={14} /> Gửi thư đề nghị hoá đơn</button>
            <button className="btn" onClick={() => setTpl(true)} title="Soạn mẫu thư đề nghị gửi hoá đơn"><FileText size={14} /> Mẫu thư</button>
          </>
        )}
        {tab === 'done' && (
          <>
            <button className="btn" disabled={!canPost || !selR} onClick={() => selR && remove(selR)}><Trash2 size={14} /> Xoá lần nhận</button>
            <span className="muted small">Từ</span><DateInput value={from} onChange={setFrom} /><span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
          </>
        )}
        <button className="btn" onClick={() => void load()} title="Tải lại"><RefreshCw size={14} /></button>
        <span className="muted small">
          {tab === 'pending'
            ? <>Hoá đơn mua đánh dấu "Hàng về chưa có hoá đơn" (đã ghi sổ tiền hàng, chưa thuế).{waiting > 0 && <b> {waiting} hoá đơn chờ quá 30 ngày — đòi hoá đơn người bán.</b>}</>
            : 'Mỗi lần nhận: chứng từ thuế Nợ 1331 / Có 331 lên bảng kê mua vào kỳ của ngày nhận. Xoá lần nhận để sửa hoá đơn mua đã nhận.'}
        </span>
      </div>
      <div className="split-fill">
        {tab === 'pending'
          ? <DataGrid rows={pending} columns={pCols} rowKey={(r) => r.id} loading={loading} selectedKey={selP?.id ?? null} onSelect={(r) => setSelP(r ?? null)}
            onOpen={(r) => openTradeVoucher('MH', r.id)} storageKey="purchase/invoice-pending" exportName="Hang ve chua co hoa don"
            emptyText='Không có hoá đơn mua chờ hoá đơn — khi hàng về trước, lập hoá đơn mua và tích "Hàng về chưa có hoá đơn"' />
          : <DataGrid rows={receipts} columns={rCols} rowKey={(r) => r.id} loading={loading} selectedKey={selR?.id ?? null} onSelect={(r) => setSelR(r ?? null)}
            storageKey="purchase/invoice-receipts" exportName="Nhan hoa don" emptyText="Chưa nhận hoá đơn nào trong kỳ" />}
      </div>
      {mail && <RequestDialog partnerId={mail.partner_id} partnerName={mail.partner_name ?? ''} onClose={() => setMail(null)} />}
      {tpl && <MailTemplateDialog kind="invoice-request" partnerId={selP?.partner_id ?? null} onClose={() => setTpl(false)} />}
      {dialog && <ReceiptDialog pending={pending} init={dialog} onClose={() => setDialog(null)} onDone={() => { setDialog(null); setTab('done'); void load(); }} />}
    </div>
  );
}

function ReceiptDialog({ pending, init, onClose, onDone }: {
  pending: Pending[]; init: { partnerId: number | null; ids: number[]; prefill?: ReceiptPrefill }; onClose: () => void; onDone: () => void;
}) {
  const pre = init.prefill;
  const partners = useMemo(() => [...new Map(pending.map((p) => [p.partner_id, p.partner_name ?? ''])).entries()], [pending]);
  const [partnerId, setPartnerId] = useState<number | null>(init.partnerId ?? (partners.length === 1 ? partners[0][0] : null));
  const [f, setF] = useState({ date: isoToday() as string | null, series: pre?.invoice_series ?? '', no: pre?.invoice_no ?? '',
    inv_date: (pre?.invoice_date?.slice(0, 10) ?? isoToday()) as string | null, description: '' });
  // Hoá đơn mua đã chọn → các nhóm thuế suất (sửa được).
  const [picked, setPicked] = useState<Record<number, Group[]>>(() =>
    Object.fromEntries(pending.filter((p) => init.ids.includes(p.id)).map((p) => [p.id,
      (pre?.groups && init.ids.length === 1 ? pre.groups : p.groups).map((g) => ({ rate: g.rate === null ? null : Number(g.rate), base: Number(g.base), vat: Number(g.vat) }))])));
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const rows = pending.filter((p) => p.partner_id === partnerId);
  const partnerOpts = useMemo<ComboOption[]>(() => partners.map(([id, name]) => ({ value: String(id), label: name })), [partners]);

  function toggle(p: Pending) {
    const next = { ...picked };
    if (next[p.id]) delete next[p.id];
    else next[p.id] = p.groups.map((g) => ({ ...g, base: Number(g.base), vat: Number(g.vat) }));
    setPicked(next);
  }
  function setGroup(id: number, k: number, patch: Partial<Group>) {
    setPicked({
      ...picked,
      [id]: picked[id].map((g, i) => {
        if (i !== k) return g;
        const n = { ...g, ...patch };
        // Đổi thuế suất / tiền hàng → tính lại thuế (sửa tay thuế theo đúng số trên hoá đơn nếu lệch làm tròn).
        return 'vat' in patch ? n : { ...n, vat: vatOf(n.base, n.rate) };
      }),
    });
  }
  const chosen = rows.filter((p) => picked[p.id]);
  const total = chosen.reduce((s, p) => {
    const gs = picked[p.id];
    return { net: s.net + gs.reduce((a, g) => a + g.base, 0), vat: s.vat + gs.reduce((a, g) => a + g.vat, 0) };
  }, { net: 0, vat: 0 });

  async function save() {
    setErr('');
    if (!partnerId) return setErr('Chọn nhà cung cấp.');
    if (!chosen.length) return setErr('Chọn hoá đơn mua được nhận hoá đơn.');
    setBusy(true);
    try {
      await post('/invoice-receipts', {
        partner_id: partnerId, date: f.date, invoice_series: f.series.trim() || null, invoice_no: f.no.trim() || null, invoice_date: f.inv_date,
        description: f.description.trim() || null,
        items: chosen.flatMap((p) => picked[p.id].map((g) => ({ purchase_id: p.id, rate: g.rate, base: g.base, vat: g.vat }))),
      });
      toast(`Đã nhận hoá đơn ${f.no} — ${chosen.length} hoá đơn mua, thuế GTGT ${fmtMoney(total.vat)}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title="Nhận hoá đơn mua hàng" onClose={onClose} width="min(980px, calc(97vw / var(--z, 1)))"
      footer={<>{err && <div className="form-error grow">{err}</div>}<button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}><FileCheck2 size={14} /> Nhận hoá đơn</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Nhà cung cấp</span>
          <Combo value={partnerId ? String(partnerId) : null} options={partnerOpts} placeholder="Chọn nhà cung cấp có hàng chờ hoá đơn" dropdownWidth={420}
            onChange={(v) => { setPartnerId(v ? Number(v) : null); setPicked({}); }} autoFocus={!partnerId} />
        </label>
        <label className="fld"><span>Ngày nhận (hạch toán thuế)</span><DateInput value={f.date} onChange={(v) => setF({ ...f, date: v })} /></label>
        <label className="fld"><span>Ký hiệu hoá đơn</span><input className="inp" value={f.series} placeholder="VD: 1C26TAA" onChange={(e) => setF({ ...f, series: e.target.value })} /></label>
        <label className="fld"><span>Số hoá đơn</span><input className="inp" value={f.no} onChange={(e) => setF({ ...f, no: e.target.value })} autoFocus={!!partnerId} /></label>
        <label className="fld"><span>Ngày hoá đơn</span><DateInput value={f.inv_date} onChange={(v) => setF({ ...f, inv_date: v })} /></label>
        <label className="fld span2"><span>Diễn giải</span><input className="inp" value={f.description} placeholder="Để trống: Nhận hoá đơn số … - tên nhà cung cấp"
          onChange={(e) => setF({ ...f, description: e.target.value })} /></label>
      </div>
      <table className="plain-table" style={{ marginTop: 10 }}>
        <thead>
          <tr><th style={{ width: 30 }} /><th style={{ width: 110 }}>Hoá đơn mua</th><th style={{ width: 82 }}>Ngày</th><th>Diễn giải</th>
            <th style={{ width: 120 }} className="num">Tiền hàng đã ghi</th><th style={{ width: 96 }}>Thuế suất</th><th style={{ width: 130 }}>Tiền hàng</th><th style={{ width: 120 }}>Thuế GTGT</th><th style={{ width: 30 }} /></tr>
        </thead>
        <tbody>
          {rows.length === 0 && <tr><td colSpan={9} className="muted center">{partnerId ? 'Nhà cung cấp này không có hoá đơn mua chờ hoá đơn.' : 'Chọn nhà cung cấp.'}</td></tr>}
          {rows.map((p) => {
            const gs = picked[p.id];
            const n = gs ? gs.length : 1;
            return (gs ?? [null]).map((g, k) => (
              <tr key={`${p.id}-${k}`} className={gs ? undefined : 'muted'}>
                {k === 0 && <>
                  <td rowSpan={n} className="center"><input type="checkbox" checked={!!gs} onChange={() => toggle(p)} /></td>
                  <td rowSpan={n}>{p.voucher_no}</td><td rowSpan={n}>{fmtDate(p.voucher_date)}</td><td rowSpan={n} className="small">{p.description}</td>
                  <td rowSpan={n} className="num">{fmtMoney(p.net)}</td>
                </>}
                {g ? <>
                  <td><Combo value={g.rate === null ? null : String(g.rate)} options={RATE_OPTS} allowClear placeholder="KCT" dropdownWidth={120}
                    onChange={(v) => setGroup(p.id, k, { rate: v === null ? null : Number(v) })} /></td>
                  <td><MoneyInput value={g.base} onChange={(v) => setGroup(p.id, k, { base: v ?? 0 })} /></td>
                  <td><MoneyInput value={g.vat} disabled={!g.rate} onChange={(v) => setGroup(p.id, k, { vat: v ?? 0 })} /></td>
                  <td>{k === 0
                    ? <button className="icon-btn" title="Thêm thuế suất (hoá đơn nhiều thuế suất)" onClick={() => setPicked({ ...picked, [p.id]: [...gs, { rate: 10, base: 0, vat: 0 }] })}><Plus size={14} /></button>
                    : <button className="icon-btn" title="Bỏ dòng thuế suất" onClick={() => setPicked({ ...picked, [p.id]: gs.filter((_, i) => i !== k) })}><X size={14} /></button>}</td>
                </> : <td colSpan={4} className="small">Tích để nhận hoá đơn cho hoá đơn mua này</td>}
              </tr>
            ));
          })}
        </tbody>
        {chosen.length > 0 && (
          <tfoot><tr><td colSpan={6} className="num"><b>Cộng {chosen.length} hoá đơn mua</b></td><td className="num"><b>{fmtMoney(total.net)}</b></td>
            <td className="num"><b>{fmtMoney(total.vat)}</b></td><td /></tr></tfoot>
        )}
      </table>
      <p className="muted small" style={{ marginTop: 6 }}>
        Thuế suất mặc định theo mặt hàng; tiền hàng từng hoá đơn mua phải bằng số đã ghi (giá trên hoá đơn khác → sửa hoá đơn mua trước, hoặc ghi giảm giá hàng mua sau).
        Sửa thuế khi hoá đơn làm tròn khác. Hạch toán: Nợ 1331 / Có 331 — lên bảng kê mua vào kỳ của ngày nhận.
      </p>
    </Dialog>
  );
}

/** Thư đề nghị nhà cung cấp xuất hoá đơn: xem trước (theo mẫu thư của đơn vị), sửa địa chỉ nhận, gửi. */
function RequestDialog({ partnerId, partnerName, onClose }: { partnerId: number; partnerName: string; onClose: () => void }) {
  const [pv, setPv] = useState<{ to: string | null; subject: string; html: string; total: number; count: number } | null>(null);
  const [to, setTo] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<NonNullable<typeof pv>>('/invoice-receipts/request', { partnerId }).then((r) => { setPv(r); setTo(r.to ?? ''); }, (e) => setErr(errorText(e)));
  }, [partnerId]);
  async function send() {
    setErr('');
    setBusy(true);
    try {
      const r = await post<{ to: string; count: number }>('/invoice-receipts/request', { partner_id: partnerId, to: to.trim() || null });
      toast(`Đã gửi thư đề nghị hoá đơn tới ${r.to}.`);
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={`Thư đề nghị gửi hoá đơn — ${partnerName}`} onClose={onClose} width="min(820px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{pv ? `${pv.count} lần nhận hàng, tiền hàng ${fmtMoney(pv.total)}` : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !pv || !pv.count} onClick={send}><Send size={14} /> Gửi thư</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Gửi tới</span><input className="inp" value={to} placeholder="Email nhà cung cấp" onChange={(e) => setTo(e.target.value)} /></label>
        <div className="fld span2"><span>Tiêu đề</span><b>{pv?.subject ?? '…'}</b></div>
      </div>
      {pv && <iframe title="Xem thử thư" className="mail-preview" sandbox="" srcDoc={pv.html} style={{ width: '100%', minHeight: 380, marginTop: 8 }} />}
    </Dialog>
  );
}
