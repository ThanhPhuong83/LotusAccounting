import { useEffect, useMemo, useRef, useState, type DragEvent } from 'react';
import { AlertTriangle, Bot, Camera, CheckCircle2, FilePlus2, Plus, RefreshCw, ScanText, Trash2, ZoomIn, ZoomOut } from 'lucide-react';
import { FileBinPick } from '../../components/FileBinPick';
import { Combo, DateInput, MoneyInput } from '../../components/inputs';
import { confirmDialog, Spinner, toast } from '../../components/ui';
import { del, errorText, get, getBlob, post, postForm, put } from '../../lib/api';
import { useBinStockByDate } from '../../lib/binStock';
import { invalidate, useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { CatalogForm } from '../CatalogScreen';
import { itemCatalog } from '../catalogs';
import { TRADE_TYPES, openTradeVoucher } from './tradeTypes';

// ================================================================ Nhập kho từ ảnh phiếu (247)
// Ảnh chụp / bản quét phiếu nhập kho, phiếu giao hàng → phần mềm đọc → người dùng soát cạnh ảnh gốc → chứng từ NHÁP kèm ảnh. Ghi sổ ở màn chứng từ.

type Line = {
  stt: number; code: string | null; name: string | null; unit: string | null; qty_doc: number | null; quantity: number | null; price: number | null; amount: number | null;
  lot_no: string | null; expiry_date: string | null; bin_id: number | null; unsure: string[];
  /** Mã người dùng chọn: null = theo danh mục, 0 = bỏ mã tự ghép. */
  chosen: number | null;
  item_id: number | null; item_code: string | null; item_name: string | null; matched_by: string | null; suggest: { id: number; code: string; name: string }[];
};
type Doc = {
  doc_no: string | null; doc_date: string | null; partner_name: string | null; partner_tax: string | null; deliverer: string | null; reference: string | null;
  warehouse_text: string | null; credit_account: string | null; total: number | null; unsure: string[]; target: 'NK' | 'MH'; partner_id: number | null;
  warehouse_id: number | null; header_account: string | null; description: string | null; lines: Line[];
};
type Scan = {
  id: number; file_name: string; content_type: string; size_bytes: number; read_by: 'pdf' | 'ocr' | 'ai' | null; created_by_name: string | null; created_at: string;
  warnings: string[]; data: Doc;
};
type Options = { ocr: boolean; ocr_vietnamese: boolean; ai: boolean; ai_local: boolean; ai_model: string | null; ai_reason: string | null };
type Item = { id: number; code: string; name: string; is_active: boolean; item_type: string; track_lot?: boolean; track_expiry?: boolean; track_serial?: boolean };
type Mode = 'local' | 'ai';

const READ_BY: Record<string, string> = { pdf: 'đọc chữ trong PDF', ocr: 'nhận dạng chữ tại máy chủ', ai: 'đọc bằng AI' };
const emptyLine = (n: number): Line => ({
  stt: n, code: null, name: null, unit: null, qty_doc: null, quantity: null, price: null, amount: null, lot_no: null, expiry_date: null, bin_id: null, unsure: [], chosen: null,
  item_id: null, item_code: null, item_name: null, matched_by: null, suggest: [],
});
const payload = (d: Doc) => ({
  ...d, lines: d.lines.map(({ item_code: _c, item_name: _n, matched_by: _m, suggest: _s, chosen, ...l }) => ({ ...l, item_id: chosen })),
});

/** Ảnh / PDF gốc, phóng to thu nhỏ để soát từng ô. */
function ScanView({ scan }: { scan: Scan }) {
  const [url, setUrl] = useState<string | null>(null);
  const [err, setErr] = useState('');
  const [zoom, setZoom] = useState(100);
  useEffect(() => {
    let alive = true;
    let made: string | null = null;
    setUrl(null); setErr(''); setZoom(100);
    getBlob(`/receipt-scans/${scan.id}/content`).then((b) => { if (alive) { made = URL.createObjectURL(b); setUrl(made); } }, (e) => alive && setErr(errorText(e)));
    return () => { alive = false; if (made) URL.revokeObjectURL(made); };
  }, [scan.id]);
  if (err) return <div className="form-error pad">{err}</div>;
  if (!url) return <div className="pad"><Spinner /></div>;
  if (scan.content_type === 'application/pdf') return <iframe className="scan-pdf" src={url} title={scan.file_name} />;
  return (
    <>
      <div className="scan-zoom">
        <button type="button" className="icon-btn" title="Thu nhỏ" onClick={() => setZoom((z) => Math.max(50, z - 25))}><ZoomOut size={15} /></button>
        <span className="small">{zoom}%</span>
        <button type="button" className="icon-btn" title="Phóng to" onClick={() => setZoom((z) => Math.min(400, z + 25))}><ZoomIn size={15} /></button>
      </div>
      <div className="scan-img"><img src={url} alt={`Ảnh gốc ${scan.file_name}`} style={{ width: `${zoom}%` }} /></div>
    </>
  );
}

export function ReceiptScanScreen() {
  const [scans, setScans] = useState<Scan[]>([]);
  const [selId, setSelId] = useState<number | null>(null);
  const [doc, setDoc] = useState<Doc | null>(null);
  const [opt, setOpt] = useState<Options | null>(null);
  const [mode, setMode] = useState<Mode>('local');
  const [busy, setBusy] = useState<string | null>(null);
  const [err, setErr] = useState('');
  const [drag, setDrag] = useState(false);
  const [adding, setAdding] = useState<number | null>(null);
  const items = useCatalog('items') as unknown as Item[];
  const partners = useCatalog('partners');
  const warehouses = useCatalog('warehouses');
  const accounts = useCatalog('accounts');
  const fileRef = useRef<HTMLInputElement>(null);
  const canEdit = can('voucher.edit');
  const sel = scans.find((s) => s.id === selId) ?? null;

  const docRef = useRef(doc);
  docRef.current = doc;
  /** Thay đổi chưa lưu của phiếu đang soát. */
  const pending = useRef<{ id: number; timer: number } | null>(null);

  async function load(pick?: number | null) {
    const list = await get<Scan[]>('/receipt-scans');
    setScans(list);
    const id = pick !== undefined ? pick : selIdRef.current;
    const next = list.find((s) => s.id === id) ?? list[0] ?? null;
    selIdRef.current = next?.id ?? null;
    setSelId(next?.id ?? null);
    if (!pending.current || pending.current.id !== next?.id) setDoc(next?.data ?? null);
    return list;
  }
  const selIdRef = useRef<number | null>(null);
  const reload = (pick?: number | null) => load(pick).catch((e) => { toast(errorText(e), 'error'); return [] as Scan[]; });

  useEffect(() => {
    void reload();
    get<Options>('/receipt-scans/options').then((o) => { setOpt(o); if (!o.ocr && o.ai) setMode('ai'); }, () => undefined);
    return () => { void flush(); };
  }, []);
  // Vừa thêm / sửa mặt hàng ở thẻ khác: dò lại mã.
  useEffect(() => {
    const back = () => { if (!pending.current) { invalidate('items'); void reload(); } };
    window.addEventListener('focus', back);
    return () => window.removeEventListener('focus', back);
  }, []);

  /** Lưu ngay phần đang sửa; trả false khi lỗi. */
  async function flush(): Promise<boolean> {
    const p = pending.current;
    if (!p) return true;
    window.clearTimeout(p.timer);
    pending.current = null;
    try {
      if (docRef.current) await put(`/receipt-scans/${p.id}`, payload(docRef.current));
      return true;
    } catch (e) {
      setErr(`Chưa lưu được: ${errorText(e)}`);
      return false;
    }
  }
  function change(patch: Partial<Doc>, rematch = false) {
    if (!docRef.current || selId === null) return;
    const next = { ...docRef.current, ...patch };
    docRef.current = next;
    setDoc(next);
    setErr('');
    window.clearTimeout(pending.current?.timer);
    pending.current = {
      id: selId,
      timer: window.setTimeout(async () => { if (await flush()) await reload(); }, rematch ? 50 : 900),
    };
  }
  const setField = (key: string, patch: Partial<Doc>, rematch = false) => change({ ...patch, unsure: (docRef.current?.unsure ?? []).filter((u) => u !== key) }, rematch);
  function setLine(i: number, patch: Partial<Line>, seen: string[] = [], rematch = false) {
    change({ lines: docRef.current!.lines.map((l, k) => (k === i ? { ...l, ...patch, unsure: l.unsure.filter((u) => !seen.includes(u)) } : l)) }, rematch);
  }
  async function pick(id: number) {
    await flush();
    selIdRef.current = id;
    setErr('');
    await reload(id);
  }

  async function upload(list: File[]) {
    if (!list.length || busy || !opt) return;
    if (mode === 'ai' && !opt.ai_local
      && !(await confirmDialog(<>Gửi {list.length} ảnh tới dịch vụ AI <b>{opt.ai_model}</b> ở ngoài máy chủ để đọc? Ảnh được gửi nguyên nội dung, không che tên, số tiền hay chữ ký.</>, { okText: 'Gửi và đọc' }))) return;
    await flush();
    const bad: string[] = [];
    let first: number | null = null, done = 0;
    for (let k = 0; k < list.length; k++) {
      setBusy(`Đang đọc ${list[k].name}${list.length > 1 ? ` (${k + 1}/${list.length})` : ''}…`);
      try {
        const fd = new FormData();
        fd.append('file', list[k], list[k].name);
        const r = await postForm<{ id: number; lines: number; message: string | null }>(`/receipt-scans/upload?mode=${mode}`, fd);
        first ??= r.id;
        done++;
        if (r.message) bad.push(`${list[k].name}: ${r.message}`);
      } catch (e) {
        bad.push(errorText(e));
      }
    }
    setBusy(null);
    if (fileRef.current) fileRef.current.value = '';
    await reload(first ?? undefined);
    toast(`Đã đọc ${done} phiếu${bad.length ? `. ${bad.slice(0, 3).join('; ')}` : ' — soát lại với ảnh gốc rồi tạo chứng từ.'}`, bad.length ? 'warn' : 'ok');
  }
  async function reread(m: Mode) {
    if (!sel || !opt) return;
    if (!(await confirmDialog(<>Đọc lại phiếu {m === 'ai' ? <>bằng AI{opt.ai_local ? '' : <> (<b>gửi ảnh ra ngoài máy chủ</b>)</>}</> : 'bằng nhận dạng chữ tại máy chủ'}? Số liệu đang soát của phiếu này được thay bằng kết quả mới.</>, { okText: 'Đọc lại' }))) return;
    window.clearTimeout(pending.current?.timer);
    pending.current = null;
    setBusy('Đang đọc lại…');
    try {
      await post(`/receipt-scans/${sel.id}/read?mode=${m}`, {});
      setErr('');
      await reload();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(null);
    }
  }
  async function remove() {
    if (!sel || !(await confirmDialog(<>Xoá phiếu <b>{sel.file_name}</b> và ảnh khỏi danh sách chờ soát?</>, { danger: true, okText: 'Xoá' }))) return;
    window.clearTimeout(pending.current?.timer);
    pending.current = null;
    try {
      await del(`/receipt-scans/${sel.id}`);
      await reload(null);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function create() {
    if (!sel || !doc) return;
    const doubt = doc.unsure.length + doc.lines.reduce((s, l) => s + l.unsure.length, 0);
    if (doubt && !(await confirmDialog(<>Còn <b>{doubt} ô</b> phần mềm đọc chưa chắc (nền vàng). Bạn đã đối chiếu với ảnh gốc?</>, { okText: 'Đã soát, tạo chứng từ' }))) return;
    window.clearTimeout(pending.current?.timer);
    pending.current = null;
    setBusy('Đang tạo chứng từ…');
    try {
      const r = await post<{ voucher_id: number; voucher_no: string; voucher_type: 'NK' | 'MH'; warnings?: string[] }>(`/receipt-scans/${sel.id}/create`, payload(doc));
      if (r.warnings?.length) toast(r.warnings.join(' '), 'warn');
      toast(`Đã tạo ${r.voucher_no} (nháp, chưa ghi sổ).`);
      const left = await reload(null);
      if (!left.length) openTradeVoucher(r.voucher_type, r.voucher_id);
      else setMade((m) => [...m, r]);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(null);
    }
  }
  const [made, setMade] = useState<{ voucher_id: number; voucher_no: string; voucher_type: 'NK' | 'MH' }[]>([]);

  async function itemAdded(id: number) {
    const i = adding!;
    setAdding(null);
    invalidate('items');
    setLine(i, { chosen: id, item_id: id }, ['code', 'name'], true);
  }

  const itemById = useMemo(() => new Map(items.map((x) => [x.id, x])), [items]);
  const itemOpts = useMemo(() => items.filter((x) => x.is_active && x.item_type !== 'service').map((x) => ({ value: String(x.id), code: x.code, label: x.name })), [items]);
  const partnerOpts = useMemo(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const accOpts = useMemo(() => accounts.filter((a) => a.is_detail && a.is_active && TRADE_TYPES.NK.headerPrefixes?.some((p) => a.code.startsWith(p))).map((a) => ({ value: a.code, code: a.code, label: a.name })), [accounts]);
  const bs = useBinStockByDate([doc?.doc_date ?? null]);
  const missing = doc?.lines.filter((l) => !l.item_id).length ?? 0;
  const sum = doc?.lines.reduce((s, l) => s + Math.round((l.quantity ?? 0) * (l.price ?? 0)), 0) ?? 0;
  const mark = (on: boolean) => (on ? ' scan-unsure' : '');
  const doubt = (l: Line, k: string) => l.unsure.includes(k);

  const drop = canEdit ? {
    onDragOver: (e: DragEvent) => { if (e.dataTransfer.types.includes('Files')) { e.preventDefault(); setDrag(true); } },
    onDragLeave: (e: DragEvent) => { if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDrag(false); },
    onDrop: (e: DragEvent) => { e.preventDefault(); setDrag(false); void upload(Array.from(e.dataTransfer.files)); },
  } : {};

  return (
    <div className="split">
      <div className="toolbar">
        <input ref={fileRef} type="file" accept=".jpg,.jpeg,.png,.webp,.pdf" multiple hidden onChange={(e) => void upload(Array.from(e.target.files ?? []))} />
        <button className="btn btn-primary" disabled={!canEdit || !!busy || !opt} onClick={() => fileRef.current?.click()}><Camera size={14} /> Chọn ảnh phiếu</button>
        <label className="tb-field">Cách đọc <select className="inp tb-select" data-testid="scan-mode" value={mode} onChange={(e) => setMode(e.target.value as Mode)}>
          <option value="local">Tại máy chủ (phiếu in)</option>
          <option value="ai" disabled={!opt?.ai}>Bằng AI (cả viết tay){opt?.ai ? (opt.ai_local ? ' — trên máy chủ' : ' — gửi ra ngoài') : ' — chưa dùng được'}</option>
        </select></label>
        {busy && <span className="muted small"><Spinner /> {busy}</span>}
        <span className="toolbar-sep" />
        {sel && <>
          <button className="btn" disabled={!canEdit || !!busy || !opt?.ocr} onClick={() => void reread('local')} title="Đọc lại bằng nhận dạng chữ tại máy chủ"><ScanText size={14} /> Đọc lại</button>
          <button className="btn" disabled={!canEdit || !!busy || !opt?.ai} onClick={() => void reread('ai')} title={opt?.ai ? 'Đọc lại bằng AI — dùng cho phiếu viết tay' : opt?.ai_reason ?? undefined}><Bot size={14} /> Đọc bằng AI</button>
          <button className="btn" disabled={!canEdit || !!busy} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        </>}
        <button className="icon-btn" title="Làm tươi" onClick={() => void flush().then(() => reload())}><RefreshCw size={15} /></button>
      </div>
      {opt && !opt.ocr && !opt.ai && <div className="check-strip warn"><AlertTriangle size={14} /> Máy chủ chưa cài bộ nhận dạng chữ và chưa dùng được AI: {opt.ai_reason} Ảnh tải lên vẫn giữ được để nhập tay theo ảnh; PDF xuất từ phần mềm vẫn đọc được.</div>}
      {opt && opt.ocr && !opt.ocr_vietnamese && <div className="check-strip warn"><AlertTriangle size={14} /> Bộ nhận dạng chữ trên máy chủ thiếu gói tiếng Việt — tên hàng sẽ sai dấu nhiều. Nhờ quản trị cài thêm.</div>}
      {made.length > 0 && <div className="check-strip ok"><CheckCircle2 size={14} /> Đã tạo chứng từ nháp: {made.map((m) => <button key={m.voucher_id} type="button" className="scan-suggest" onClick={() => openTradeVoucher(m.voucher_type, m.voucher_id)}>{m.voucher_no}</button>)} — mở để kiểm tra, ghi sổ.</div>}
      <div className={'split-fill scan-body' + (drag ? ' is-drag' : '')} {...drop}>
        {!scans.length ? (
          <div className="muted pad" style={{ maxWidth: 820 }}>
            Chọn hoặc <b>kéo thả</b> ảnh chụp, bản quét (JPG, PNG, WEBP, PDF) của phiếu nhập kho hoặc phiếu giao hàng — mỗi tệp một phiếu. Phần mềm đọc số phiếu, ngày, người giao, từng dòng hàng
            rồi điền sẵn; bạn soát lại cạnh ảnh gốc và tạo chứng từ <b>nháp</b>. Chụp thẳng, đủ sáng, lấy trọn tờ phiếu thì đọc đúng hơn. Phiếu viết tay nên đọc bằng AI.
          </div>
        ) : (
          <>
            <div className="scan-list">
              {scans.map((s) => {
                const lack = s.data.lines.filter((l) => !l.item_id).length;
                return (
                  <button key={s.id} type="button" className={'scan-item' + (s.id === selId ? ' on' : '')} onClick={() => void pick(s.id)} data-testid="scan-item">
                    <b>{s.data.doc_no ?? s.file_name}</b>
                    <span className="small muted">{s.data.doc_date ? fmtDate(s.data.doc_date) : 'chưa rõ ngày'} · {s.data.lines.length} dòng</span>
                    {lack > 0 && <span className="badge badge-warn">{lack} dòng chưa có mã</span>}
                    {!s.data.lines.length && <span className="badge badge-err">chưa đọc được</span>}
                  </button>
                );
              })}
            </div>
            {sel && doc && (
              <>
                <div className="scan-view"><ScanView key={sel.id} scan={sel} /></div>
                <div className="scan-form" data-testid="scan-form">
                  <div className="muted small">{sel.file_name} · {sel.read_by ? READ_BY[sel.read_by] : 'chưa đọc được'} · {sel.created_by_name} tải lên {fmtDate(sel.created_at)}. Ô nền vàng: đọc chưa chắc, soát với ảnh.</div>
                  {sel.warnings.map((w) => <div key={w} className="check-strip warn"><AlertTriangle size={14} /> {w}</div>)}
                  {missing > 0 && <div className="check-strip warn" data-testid="scan-missing"><AlertTriangle size={14} /> {missing} dòng chưa có mã hàng trong danh mục — thêm mã hoặc chọn mã có sẵn mới tạo được chứng từ.</div>}
                  {err && <div className="check-strip err"><AlertTriangle size={14} /> {err}</div>}
                  <div className="form-grid">
                    <label className="fld"><span>Tạo chứng từ</span>
                      <select className="inp" data-testid="scan-target" value={doc.target} onChange={(e) => change({ target: e.target.value as Doc['target'], header_account: e.target.value === 'MH' ? '331' : '154' })}>
                        <option value="MH">Hàng mua, hoá đơn về sau</option><option value="NK">Phiếu nhập kho (không mua)</option>
                      </select></label>
                    <label className={'fld' + mark(doc.unsure.includes('doc_date'))}><span>Ngày nhập<i className="req">*</i></span><DateInput value={doc.doc_date?.slice(0, 10) ?? null} onChange={(v) => setField('doc_date', { doc_date: v })} /></label>
                    <label className={'fld' + mark(doc.unsure.includes('doc_no'))}><span>Số phiếu trên giấy</span><input className="inp" maxLength={50} value={doc.doc_no ?? ''} onChange={(e) => setField('doc_no', { doc_no: e.target.value || null })} /></label>
                    <label className={'fld span2' + mark(doc.unsure.includes('partner_name'))}><span>{doc.target === 'MH' ? <>Nhà cung cấp<i className="req">*</i></> : 'Đối tượng'}</span>
                      <Combo value={doc.partner_id ? String(doc.partner_id) : null} options={partnerOpts} allowClear placeholder={doc.partner_name ?? undefined}
                        onChange={(v) => setField('partner_name', { partner_id: v ? Number(v) : null }, true)} />
                      {(doc.partner_name || doc.partner_tax) && <small className="muted">Trên phiếu: {doc.partner_name}{doc.partner_tax ? ` — MST ${doc.partner_tax}` : ''}</small>}</label>
                    <label className={'fld' + mark(doc.unsure.includes('deliverer'))}><span>Người giao</span><input className="inp" maxLength={150} value={doc.deliverer ?? ''} onChange={(e) => setField('deliverer', { deliverer: e.target.value || null })} /></label>
                    <label className="fld"><span>Kho nhập<i className="req">*</i></span>
                      <select className="inp" value={doc.warehouse_id ?? ''} onChange={(e) => change({ warehouse_id: e.target.value ? Number(e.target.value) : null, lines: doc.lines.map((l) => ({ ...l, bin_id: null })) })}>
                        <option value="">(chọn kho)</option>{warehouses.filter((w) => w.is_active || w.id === doc.warehouse_id).map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}
                      </select></label>
                    <label className={'fld' + mark(doc.unsure.includes('credit_account'))}><span>TK Có</span>
                      {doc.target === 'MH'
                        ? <select className="inp" value={doc.header_account === '1111' ? '1111' : '331'} onChange={(e) => setField('credit_account', { header_account: e.target.value })}><option value="331">Công nợ (331)</option><option value="1111">Tiền mặt (1111)</option></select>
                        : <Combo value={doc.header_account} options={accOpts} showValue dropdownWidth={360} onChange={(v) => setField('credit_account', { header_account: v })} />}</label>
                    <label className="fld"><span>Diễn giải</span><input className="inp" maxLength={450} value={doc.description ?? ''} placeholder="Tự ghi theo đối tượng, người giao, số phiếu" onChange={(e) => change({ description: e.target.value || null })} /></label>
                  </div>
                  <div className="scan-lines">
                    <table className="plain-table">
                      <thead><tr><th style={{ width: 28 }}>#</th><th style={{ minWidth: 170 }}>Trên phiếu (tên, mã, ĐVT)</th><th style={{ minWidth: 190 }}>Mặt hàng trong phần mềm</th><th className="num" style={{ minWidth: 84 }}>Thực nhập</th>
                        <th className="num" style={{ minWidth: 104 }}>Đơn giá</th><th className="num" style={{ minWidth: 86 }}>Thành tiền</th><th style={{ width: 30 }} /></tr></thead>
                      <tbody>
                        {doc.lines.map((l, i) => {
                          const it = l.item_id ? itemById.get(l.item_id) : undefined;
                          const amount = Math.round((l.quantity ?? 0) * (l.price ?? 0));
                          return (
                            <tr key={i} className={l.item_id ? undefined : 'pinv-lack'}>
                              <td>{i + 1}</td>
                              <td>
                                <input className={'inp' + mark(doubt(l, 'name'))} value={l.name ?? ''} maxLength={300} aria-label={`Tên hàng dòng ${i + 1}`} placeholder="Tên hàng" onChange={(e) => setLine(i, { name: e.target.value || null }, ['name'])} />
                                <div style={{ display: 'flex', gap: 4, marginTop: 3 }}>
                                  <input className={'inp inp-sm' + mark(doubt(l, 'code'))} value={l.code ?? ''} maxLength={40} aria-label={`Mã trên phiếu dòng ${i + 1}`} placeholder="Mã" onChange={(e) => setLine(i, { code: e.target.value || null }, ['code'])} />
                                  <input className={'inp inp-sm' + mark(doubt(l, 'unit'))} style={{ width: 70 }} value={l.unit ?? ''} maxLength={30} aria-label={`Đơn vị tính dòng ${i + 1}`} placeholder="ĐVT" onChange={(e) => setLine(i, { unit: e.target.value || null }, ['unit'])} />
                                </div>
                              </td>
                              <td>
                                <div style={{ display: 'flex', gap: 4 }}>
                                  <div style={{ flex: 1, minWidth: 0 }} role="group" aria-label={`Mặt hàng dòng ${i + 1}`}><Combo value={l.item_id ? String(l.item_id) : null} options={itemOpts} allowClear dropdownWidth={420} placeholder="(chưa có mã hàng)"
                                    onChange={(v) => setLine(i, { chosen: v ? Number(v) : 0, item_id: v ? Number(v) : null, bin_id: null }, v ? ['name', 'code'] : [], true)} /></div>
                                  {!l.item_id && can('cat.edit') && <button type="button" className="btn btn-sm" data-testid="scan-add-item" title="Thêm mặt hàng vào danh mục, điền sẵn theo phiếu" onClick={() => setAdding(i)}><Plus size={13} /> Thêm mã</button>}
                                </div>
                                {l.item_code && <small className="muted">{l.item_code}{l.matched_by === 'name' ? ' · ghép theo tên' : l.matched_by === 'code' ? ' · ghép theo mã' : l.matched_by === 'remembered' ? ' · ghép theo lần trước' : ''}</small>}
                                {!l.item_id && l.suggest.length > 0 && <div className="small">Gần giống: {l.suggest.map((s) => <button key={s.id} type="button" className="scan-suggest" title={s.name}
                                  onClick={() => setLine(i, { chosen: s.id, item_id: s.id }, ['name', 'code'], true)}>{s.code} – {s.name}</button>)}</div>}
                                {(it?.track_lot || it?.track_expiry) && (
                                  <div style={{ display: 'flex', gap: 4, marginTop: 3 }}>
                                    <input className="inp inp-sm" value={l.lot_no ?? ''} maxLength={60} aria-label={`Số lô dòng ${i + 1}`} placeholder={it.track_lot ? 'Số lô (trống = tự sinh)' : 'Số lô'} onChange={(e) => setLine(i, { lot_no: e.target.value || null })} />
                                    {it.track_expiry && <span style={{ width: 130 }} title="Hạn dùng"><DateInput value={l.expiry_date?.slice(0, 10) ?? null} onChange={(v) => setLine(i, { expiry_date: v })} /></span>}
                                  </div>
                                )}
                                {it?.track_serial && <small className="muted">Số serial ghi trên chứng từ trước khi ghi sổ.</small>}
                                {bs.whHasBins(doc.warehouse_id) && <FileBinPick bs={bs} date={doc.doc_date} warehouseId={doc.warehouse_id} itemId={l.item_id} value={l.bin_id} inbound label={`Vị trí dòng ${i + 1}`}
                                  need={doc.lines.filter((x) => x.bin_id === l.bin_id).reduce((s, x) => s + (x.quantity ?? 0), 0)} onChange={(v) => setLine(i, { bin_id: v })} />}
                              </td>
                              <td className="num">
                                <MoneyInput className={mark(doubt(l, 'quantity')).trim()} value={l.quantity} decimals={3} onChange={(v) => setLine(i, { quantity: v, amount: l.price === null || v === null ? l.amount : Math.round(v * l.price) }, ['quantity', 'amount'])} />
                                {l.qty_doc !== null && l.qty_doc !== l.quantity && <small className="text-err">chứng từ {fmtMoney(l.qty_doc, 3)}</small>}
                              </td>
                              <td className="num"><MoneyInput className={mark(doubt(l, 'price')).trim()} value={l.price} decimals={2} onChange={(v) => setLine(i, { price: v, amount: l.quantity === null || v === null ? l.amount : Math.round(v * l.quantity) }, ['price', 'amount'])} /></td>
                              <td className="num">{fmtMoney(amount)}{l.amount !== null && Math.abs(l.amount - amount) > 1 && <small className="text-err"><br />trên phiếu {fmtMoney(l.amount)}</small>}</td>
                              <td><button type="button" className="icon-btn" title="Bỏ dòng" aria-label={`Bỏ dòng ${i + 1}`} onClick={() => change({ lines: doc.lines.filter((_, k) => k !== i) })}><Trash2 size={13} /></button></td>
                            </tr>
                          );
                        })}
                      </tbody>
                      <tfoot><tr><td /><td colSpan={4}><button type="button" className="link-btn" onClick={() => change({ lines: [...doc.lines, emptyLine(doc.lines.length + 1)] })}><Plus size={13} /> Thêm dòng</button>
                        {doc.total !== null && <span className={'small' + (Math.abs(doc.total - sum) > Math.max(1, doc.lines.length) ? ' text-err' : ' muted')} style={{ marginLeft: 16 }}>Dòng cộng trên phiếu: {fmtMoney(doc.total)}</span>}</td>
                        <td className="num"><b>{fmtMoney(sum)}</b></td><td /></tr></tfoot>
                    </table>
                  </div>
                  <div className="scan-foot">
                    <button className="btn btn-primary" data-testid="scan-create" disabled={!canEdit || !!busy || missing > 0 || !doc.lines.length} title={missing ? 'Còn dòng chưa có mã hàng' : undefined} onClick={() => void create()}>
                      <FilePlus2 size={14} /> Tạo chứng từ nháp</button>
                    <span className="muted small">Kèm ảnh gốc, chưa ghi sổ; kiểm tra và ghi sổ ở màn chứng từ.</span>
                  </div>
                </div>
              </>
            )}
          </>
        )}
      </div>
      {adding !== null && doc?.lines[adding] && (
        <CatalogForm spec={itemCatalog} row={null} onClose={() => setAdding(null)} onSaved={(id) => void itemAdded(id)}
          initial={{ code: doc.lines[adding].code ?? '', name: doc.lines[adding].name ?? '', unit: doc.lines[adding].unit ?? 'Cái', purchase_price: doc.lines[adding].price ?? 0, supplier_id: doc.target === 'MH' ? doc.partner_id : null }} />
      )}
    </div>
  );
}
