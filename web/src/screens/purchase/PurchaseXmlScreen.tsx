import { useEffect, useMemo, useRef, useState, type DragEvent } from 'react';
import { AlertTriangle, CheckCircle2, FileCode2, FilePlus2, Paperclip, Trash2, X } from 'lucide-react';
import { AttachmentViewer, fmtSize, TypeIcon, type Attachment } from '../../components/Attachments';
import { Combo, DateInput, type ComboOption } from '../../components/inputs';
import { Spinner, toast } from '../../components/ui';
import { errorText, get, post, postForm, takeImportRun, uploadMany } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { takeDrill } from '../../lib/drill';
import { openTradeVoucher } from '../trade/tradeTypes';
import { SerialPickDialog } from '../trade/SerialPickDialog';
import { ImportHistoryButton } from '../../components/ImportHistory';
import { FileBinPick } from '../../components/FileBinPick';
import { useBinStockByDate } from '../../lib/binStock';

// ================================================================ Nhập hoá đơn mua vào từ tệp XML hoá đơn điện tử / gói ZIP
// Máy chủ giải nén ZIP / RAR / 7z (cả tệp nén lồng nhau), đọc từng XML, ghép PDF với XML, giữ tạm tệp; lập hoá đơn mua thì XML gốc + PDF thành tệp đính kèm chứng từ.

type XLine = {
  stt: number; code: string | null; name: string; unit: string | null; quantity: number; unit_price: number; discount: number; amount: number;
  vat_rate: number | null; rate_label: string; item_id: number | null; item_code: string | null; item_name: string | null;
  matched_by: 'remembered' | 'code' | 'name' | null; suggest_type: 'goods' | 'service';
};
type Parsed = {
  xml: string;
  invoice: {
    template_code: string | null; series: string | null; number: string | null; date: string | null; currency: string; exchange_rate: number;
    seller_name: string; seller_tax_code: string | null; seller_address: string | null; buyer_name: string | null; buyer_tax_code: string | null;
    total_net: number; total_vat: number; total_payment: number; authority_code: string | null;
  };
  partner: { id: number; code: string; name: string } | null;
  duplicate: { voucher_id: number; voucher_no: string } | null;
  lines: XLine[]; warnings: string[];
};
/** Tệp máy chủ đang giữ tạm (token) chờ đính kèm vào hoá đơn mua. */
type Staged = {
  token: string; name: string; path: string; size: number; content_type: string; preview: Attachment['preview'];
  /** Ghép nhờ đọc chữ trong PDF (MST người bán + ký hiệu + số hoá đơn) — tên tệp không đủ để ghép, nên soát lại. */
  by_content?: boolean;
  /** Ghép theo chữ nhận dạng từ ảnh quét (OCR). */
  by_ocr?: boolean;
};
type Batch = {
  invoices: { file: string; attachments: Staged[]; data: Parsed }[];
  unmatched: Staged[];
  failed: { file: string; message: string }[];
  skipped: { path: string; reason: string }[];
};
type Map = { item_id: number | null; new_type: 'goods' | 'service'; expense_account: string; lot_no?: string; expiry_date?: string; serials?: string[];
  /** Vị trí để hàng: undefined = theo gợi ý; null = người dùng xoá. */
  bin_id?: number | null };
/** Mặt hàng: cần ghi lô / hạn dùng / serial khi nhập kho hay không. */
type Item = { id: number; code: string; name: string; is_active: boolean; item_type: string; track_lot?: boolean; track_expiry?: boolean; track_serial?: boolean };
type Done = { voucher_id: number; voucher_no: string; attachments_added: number; warnings: string[] };
type Card = { file: string; data: Parsed; maps: Record<number, Map>; files: Staged[]; done?: Done; err?: string; busy?: boolean; run?: string | null };
type Problem = { path: string; reason: string };

const MATCHED: Record<string, string> = { remembered: 'theo lần trước', code: 'theo mã hàng', name: 'theo tên hàng' };
const MB = 1024 * 1024;
const CAP: Record<string, number> = { zip: 25 * MB, rar: 25 * MB, '7z': 25 * MB, xml: 5 * MB, pdf: 10 * MB };
const ARCHIVES = ['zip', 'rar', '7z'];
const BATCH_BYTES = 20 * MB;
/** Tệp nén lớn hơn một lần gửi (25 MB): chia phần 8 MB gửi lần lượt, máy chủ ghép lại — cả gói tối đa 100 MB. */
const PART = 8 * MB;
const BIG = 100 * MB;
const isBig = (f: File) => ARCHIVES.includes(extOf(f.name)) && f.size > CAP[extOf(f.name)];

/** Gửi tệp nén lớn từng phần rồi đọc như gói thường. */
async function parseBig(f: File, progress: (pct: number) => void): Promise<Batch> {
  // randomUUID chỉ có ở trang https / localhost — máy chủ nội bộ chạy http thì tự dựng từ getRandomValues.
  const upload = typeof crypto.randomUUID === 'function' ? crypto.randomUUID()
    : [...crypto.getRandomValues(new Uint8Array(16))].map((x, i) => (i === 6 ? (x & 0x0f) | 0x40 : i === 8 ? (x & 0x3f) | 0x80 : x).toString(16).padStart(2, '0'))
      .join('').replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5');
  const total = Math.ceil(f.size / PART);
  for (let k = 0; k < total; k++) {
    const fd = new FormData();
    fd.append('upload', upload);
    fd.append('part', String(k));
    fd.append('total', String(total));
    fd.append('name', f.name);
    fd.append('file', f.slice(k * PART, Math.min(f.size, (k + 1) * PART)), f.name);
    await postForm('/purchase-xml/upload-part', fd);
    progress(Math.round(((k + 1) * 100) / total));
  }
  const fd = new FormData();
  fd.append('upload', upload);
  return postForm<Batch>('/purchase-xml/parse-batch', fd);
}
const extOf = (n: string) => (n.includes('.') ? n.slice(n.lastIndexOf('.') + 1).toLowerCase() : '');
const stemOf = (n: string) => (n.includes('.') ? n.slice(0, n.lastIndexOf('.')) : n).toLowerCase();
const keyOf = (p: Parsed) => `${p.invoice.seller_tax_code ?? ''}|${p.invoice.series ?? ''}|${(p.invoice.number ?? '').replace(/^0+/, '')}`;

/**
 * Chia tệp thành các lần gửi: mỗi tệp nén (ZIP / RAR / 7z) một lần (lớn hơn 25 MB: gửi từng phần — parseBig); tệp rời gom theo tên
 * (XML + PDF cùng tên đi cùng nhau), mỗi lần ≤ 20 MB.
 */
function planBatches(list: File[], problems: Problem[]): File[][] {
  const zips: File[][] = [];
  const groups = new globalThis.Map<string, File[]>();
  for (const f of list) {
    const e = extOf(f.name);
    const cap = CAP[e];
    if (!cap) problems.push({ path: f.name, reason: 'chỉ nhận tệp ZIP, RAR, 7z, XML, PDF' });
    else if (f.size > (ARCHIVES.includes(e) ? BIG : cap)) problems.push({ path: f.name, reason: `lớn hơn ${(ARCHIVES.includes(e) ? BIG : cap) / MB} MB` });
    else if (ARCHIVES.includes(e)) zips.push([f]);
    else groups.set(stemOf(f.name), [...(groups.get(stemOf(f.name)) ?? []), f]);
  }
  const loose: File[][] = [];
  let cur: File[] = [];
  let size = 0;
  for (const g of groups.values()) {
    const gs = g.reduce((s, f) => s + f.size, 0);
    if (cur.length && size + gs > BATCH_BYTES) {
      loose.push(cur);
      cur = [];
      size = 0;
    }
    cur.push(...g);
    size += gs;
  }
  if (cur.length) loose.push(cur);
  return [...loose, ...zips];
}

const asAttachment = (f: Staged, i: number): Attachment => ({
  id: -1 - i, file_name: f.name, content_type: f.content_type, size_bytes: f.size, preview: f.preview, uploaded_by_name: null, uploaded_at: '',
  can_delete: false, content_url: `/purchase-xml/staged/${f.token}`,
});

export function PurchaseXmlScreen() {
  const [cards, setCards] = useState<Card[]>([]);
  const [loose, setLoose] = useState<Staged[]>([]);
  const [problems, setProblems] = useState<Problem[]>([]);
  const [loading, setLoading] = useState<string | null>(null);
  const [view, setView] = useState<{ files: Staged[]; index: number } | null>(null);
  const [drag, setDrag] = useState(false);
  const [items, setItems] = useState<ComboOption[]>([]);
  const [itemById, setItemById] = useState<globalThis.Map<number, Item>>(new globalThis.Map());
  const [serialOf, setSerialOf] = useState<{ card: number; line: XLine } | null>(null);
  const [warehouses, setWarehouses] = useState<{ id: number; code: string; name: string }[]>([]);
  const [wh, setWh] = useState<number | null>(null);
  const [header, setHeader] = useState<'331' | '1111'>('331');
  const [postNow, setPostNow] = useState(true);
  const fileRef = useRef<HTMLInputElement>(null);
  const cardsRef = useRef(cards);
  cardsRef.current = cards;
  const canPost = can('voucher.post');
  const canEdit = can('voucher.edit');
  // Mở từ Hộp hoá đơn đầu vào (Lập hoá đơn mua): đọc ngay tệp XML của hoá đơn đó.
  const [drill] = useState(() => takeDrill<{ files: { name: string; xml: string }[] }>('purchase/xml-import'));
  const drillDone = useRef(false);
  useEffect(() => {
    if (drillDone.current || !drill?.files?.length) return;
    drillDone.current = true;
    void onFiles(drill.files.map((f) => new File([f.xml], f.name, { type: 'text/xml' })));
  }, []);

  useEffect(() => {
    get<Item[]>('/items').then((l) => {
      setItems(l.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name })));
      setItemById(new globalThis.Map(l.map((x) => [x.id, x])));
    }, () => undefined);
    get<{ id: number; code: string; name: string }[]>('/warehouses').then((w) => { setWarehouses(w); setWh((cur) => cur ?? w[0]?.id ?? null); }, () => undefined);
  }, []);

  async function onFiles(list: File[]) {
    if (!list.length || loading) return;
    const found: Problem[] = [];
    const batches = planBatches(list, found);
    const added: Card[] = [];
    const known = new globalThis.Map(cardsRef.current.map((c, i) => [keyOf(c.data), i] as const));
    const extra = new globalThis.Map<number, Staged[]>();   // tệp gộp vào thẻ đã có (cùng hoá đơn tải lại)
    const looseAdd: Staged[] = [];
    let read = 0;
    for (let k = 0; k < batches.length; k++) {
      const b = batches[k];
      const label = b.length === 1 ? b[0].name : `${b.length} tệp`;
      setLoading(batches.length > 1 ? `Đang đọc ${label} (${k + 1}/${batches.length})…` : `Đang đọc ${label}…`);
      try {
        const r = b.length === 1 && isBig(b[0])
          ? await parseBig(b[0], (pct) => setLoading(pct < 100 ? `Đang gửi ${label} — ${pct}%${batches.length > 1 ? ` (${k + 1}/${batches.length})` : ''}…`
            : `Đang đọc ${label}${batches.length > 1 ? ` (${k + 1}/${batches.length})` : ''}…`))
          : await uploadMany<Batch>('/purchase-xml/parse-batch', b);
        const run = takeImportRun();   // lần đọc tệp — lập chứng từ gửi lại để gắn vào lịch sử nhập
        for (const x of r.invoices) {
          read++;
          const key = keyOf(x.data);
          const at = known.get(key);
          if (at !== undefined) {
            found.push({ path: x.file, reason: 'hoá đơn đã có trong danh sách — gộp tệp đính kèm vào thẻ hoá đơn đó' });
            if (at >= 0) extra.set(at, [...(extra.get(at) ?? []), ...x.attachments]);
            else added[-1 - at].files.push(...x.attachments.filter((f) => !added[-1 - at].files.some((g) => g.name === f.name && g.size === f.size)));
            continue;
          }
          const maps: Record<number, Map> = {};
          for (const l of x.data.lines) maps[l.stt] = { item_id: l.item_id, new_type: l.suggest_type, expense_account: '6427' };
          known.set(key, -1 - added.length);
          added.push({ file: x.file, data: x.data, maps, files: x.attachments, run });
        }
        looseAdd.push(...r.unmatched);
        found.push(...r.failed.map((f) => ({ path: f.file, reason: f.message })), ...r.skipped);
      } catch (e) {
        found.push({ path: label, reason: errorText(e) });
      }
    }
    setLoading(null);
    setCards((cs) => [
      ...cs.map((c, i) => {
        const more = extra.get(i)?.filter((f) => !c.files.some((g) => g.name === f.name && g.size === f.size));
        return more?.length && !c.done ? { ...c, files: [...c.files, ...more] } : c;
      }),
      ...added,
    ]);
    setLoose((l) => [...l, ...looseAdd]);
    setProblems((p) => [...found, ...p]);
    if (fileRef.current) fileRef.current.value = '';
    const pdfs = added.reduce((s, c) => s + c.files.filter((f) => extOf(f.name) === 'pdf').length, 0);
    const byText = added.reduce((s, c) => s + c.files.filter((f) => f.by_content).length, 0);
    toast(
      `Đọc được ${read} hoá đơn${pdfs ? `, ghép ${pdfs} tệp PDF${byText ? ` (${byText} theo nội dung PDF — nên soát lại)` : ''}` : ''}` +
        (looseAdd.length ? `; ${looseAdd.length} PDF chưa gắn hoá đơn` : '') +
        (found.length ? `; ${found.length} tệp bỏ qua / có vấn đề` : '') + '.',
      found.length || looseAdd.length ? 'warn' : 'ok',
    );
  }

  const update = (i: number, patch: Partial<Card>) => setCards((c) => c.map((x, k) => (k === i ? { ...x, ...patch } : x)));
  const setMap = (i: number, stt: number, patch: Partial<Map>) =>
    setCards((c) => c.map((x, k) => (k === i ? { ...x, maps: { ...x.maps, [stt]: { ...x.maps[stt], ...patch } } } : x)));
  /** Bỏ tệp khỏi hoá đơn → đưa về nhóm "chưa gắn" để gắn sang hoá đơn khác nếu cần. */
  function detach(i: number, token: string) {
    const f = cards[i].files.find((x) => x.token === token);
    if (!f) return;
    update(i, { files: cards[i].files.filter((x) => x.token !== token) });
    setLoose((l) => [...l, f]);
  }
  function assign(token: string, i: number) {
    const f = loose.find((x) => x.token === token);
    if (!f) return;
    setLoose((l) => l.filter((x) => x.token !== token));
    setCards((c) => c.map((x, k) => (k === i ? { ...x, files: [...x.files, f] } : x)));
  }

  /** Mặt hàng có sẵn nhập kho (không phải dịch vụ) — để biết cần ô lô / hạn dùng / serial. */
  const stockItem = (m: Map) => { const it = m.item_id ? itemById.get(m.item_id) : undefined; return it && it.item_type !== 'service' ? it : undefined; };

  const dates = useMemo(() => cards.map((c) => (c.done || c.data.duplicate ? null : c.data.invoice.date)), [cards]);
  const bs = useBinStockByDate(dates);
  /** Dòng nhập kho (mặt hàng có sẵn hoặc hàng hoá tạo mới) vào kho có khai báo vị trí. */
  const usesBin = (m: Map) => bs.whHasBins(wh) && (m.item_id ? !!stockItem(m) : m.new_type === 'goods');
  const binOf = (c: Card, l: XLine): number | null => {
    const m = c.maps[l.stt];
    if (!usesBin(m)) return null;
    if (m.bin_id !== undefined) return m.bin_id;
    return bs.suggest(c.data.invoice.date, m.item_id, wh, c.data.lines.filter((x) => m.item_id && c.maps[x.stt].item_id === m.item_id).reduce((s, x) => s + x.quantity, 0), true);
  };
  /** Sức chứa tính chung mọi mặt hàng: cộng các dòng cùng vị trí trên hoá đơn. */
  const binNeed = (c: Card, l: XLine) => c.data.lines.filter((x) => binOf(c, x) === binOf(c, l)).reduce((s, x) => s + x.quantity, 0);
  /** Đổi kho nhập: vị trí đã chọn thuộc kho cũ — bỏ ở các hoá đơn chưa lập. */
  function changeWh(id: number | null) {
    setWh(id);
    setCards((cs) => cs.map((c) => (c.done ? c : { ...c, maps: Object.fromEntries(Object.entries(c.maps).map(([k, m]) => [k, { ...m, bin_id: undefined }])) })));
  }

  async function create(i: number) {
    const c = cardsRef.current[i];
    update(i, { busy: true, err: undefined });
    try {
      const r = await post<Done>('/purchase-xml/create', {
        xml: c.data.xml, warehouse_id: wh, header_account: header, post: postNow && canPost, description: null,
        lines: c.data.lines.map((l) => ({ stt: l.stt, item_id: c.maps[l.stt].item_id, new_type: c.maps[l.stt].new_type, 
          // Mặt hàng có sẵn: ô TK chi phí ẩn — để máy chủ dùng TK chi phí của mặt hàng (không gửi 6427 mặc định).
          expense_account: c.maps[l.stt].item_id ? null : c.maps[l.stt].expense_account || null,
          ...(stockItem(c.maps[l.stt])?.track_lot || stockItem(c.maps[l.stt])?.track_expiry ? { lot_no: c.maps[l.stt].lot_no || null, expiry_date: c.maps[l.stt].expiry_date || null } : {}),
          ...(stockItem(c.maps[l.stt])?.track_serial ? { serials: c.maps[l.stt].serials ?? [] } : {}), bin_id: binOf(c, l) })),
        attachment_tokens: c.files.map((f) => f.token),
      }, c.run ? { 'X-Import-Run': c.run } : undefined);
      update(i, { busy: false, done: r });
      bs.reload();
      toast(`Đã lập ${r.voucher_no}${r.attachments_added ? ` (đính kèm ${r.attachments_added} tệp)` : ''}.`);
    } catch (e) {
      update(i, { busy: false, err: errorText(e) });
    }
  }
  async function createAll() {
    for (let i = 0; i < cardsRef.current.length; i++) if (!cardsRef.current[i].done && !cardsRef.current[i].data.duplicate) await create(i);
  }
  const pending = cards.filter((c) => !c.done && !c.data.duplicate).length;
  const open = cards.map((c, i) => [c, i] as const).filter(([c]) => !c.done);

  const dropProps = canEdit
    ? {
        onDragOver: (e: DragEvent) => {
          if (!e.dataTransfer.types.includes('Files')) return;
          e.preventDefault();
          setDrag(true);
        },
        onDragLeave: (e: DragEvent) => {
          if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDrag(false);
        },
        onDrop: (e: DragEvent) => {
          e.preventDefault();
          setDrag(false);
          onFiles(Array.from(e.dataTransfer.files));
        },
      }
    : {};

  return (
    <div className="split">
      <div className="toolbar">
        <input ref={fileRef} type="file" accept=".xml,.zip,.rar,.7z,.pdf" multiple style={{ display: 'none' }} onChange={(e) => onFiles(Array.from(e.target.files ?? []))} />
        <button className="btn btn-primary" disabled={!canEdit || !!loading} onClick={() => fileRef.current?.click()}
          title="Tệp XML hoá đơn điện tử, PDF đi kèm, hoặc cả gói ZIP / RAR / 7z — chọn nhiều tệp hoặc kéo thả vào trang">
          <FileCode2 size={14} /> Chọn tệp hoá đơn</button>
        <ImportHistoryButton source="purchase-xml" title="Lịch sử nhập hoá đơn mua XML của tôi" />
        {loading && <span className="muted small"><Spinner /> {loading}</span>}
        <span className="toolbar-sep" />
        <label className="tb-field">Kho nhập <select className="inp tb-select" value={wh ?? ''} onChange={(e) => changeWh(e.target.value ? Number(e.target.value) : null)}>
          {warehouses.map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}
        </select></label>
        <label className="tb-field">Thanh toán <select className="inp tb-select" value={header} onChange={(e) => setHeader(e.target.value as '331' | '1111')}>
          <option value="331">Ghi công nợ (331)</option><option value="1111">Tiền mặt (1111)</option>
        </select></label>
        <label className="tb-field"><input type="checkbox" checked={postNow && canPost} disabled={!canPost} onChange={(e) => setPostNow(e.target.checked)} /> Ghi sổ ngay</label>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!pending || !!loading} onClick={createAll}><FilePlus2 size={14} /> Lập tất cả ({pending})</button>
        <button className="btn" disabled={(!cards.length && !loose.length && !problems.length) || !!loading}
          onClick={() => { setCards([]); setLoose([]); setProblems([]); }}><Trash2 size={14} /> Xoá danh sách</button>
      </div>
      <div className={'split-fill page-pad pinv-body' + (drag ? ' is-drag' : '')} {...dropProps}>
        {!cards.length && !loose.length && (
          <div className="muted pad" style={{ maxWidth: 860 }}>
            Chọn hoặc <b>kéo thả</b> vào đây các tệp hoá đơn nhà cung cấp gửi: tệp <b>XML</b> hoá đơn điện tử, kèm bản <b>PDF</b> nếu có, hoặc cả gói <b>ZIP</b> / <b>RAR</b> / <b>7z</b>{' '}
            (tải từ email / cổng tra cứu hoá đơn — ZIP trong ZIP, chia thư mục đều được; tệp nén tối đa 100 MB). Phần mềm đọc người bán, số hoá đơn, từng dòng hàng, thuế suất, tự nhận nhà cung cấp
            theo mã số thuế (chưa có thì tạo mới), ghép mặt hàng theo lần nhập trước / mã hàng / tên hàng, báo hoá đơn đã nhập, rồi lập hoá đơn mua.
            <br />Tệp XML gốc và PDF cùng hoá đơn (cùng tên, có số hoá đơn trong tên, cùng thư mục, hoặc trong PDF có MST người bán + ký hiệu + số hoá đơn) tự <b>đính kèm vào chứng từ</b>; PDF chưa rõ thuộc hoá đơn nào thì bạn chọn.
          </div>
        )}
        {problems.length > 0 && (
          <details className="pinv-problems">
            <summary><AlertTriangle size={14} /> {problems.length} tệp bỏ qua / không đọc được</summary>
            <ul>{problems.map((p, k) => <li key={k}><span className="pinv-path">{p.path}</span> — {p.reason}</li>)}</ul>
          </details>
        )}
        {loose.length > 0 && (
          <div className="pinv-loose">
            <div className="pinv-loose-head">
              <Paperclip size={15} /> <b>{loose.length} tệp chưa gắn với hoá đơn</b>
              <span className="muted small">— bấm tên để xem, chọn hoá đơn cần đính kèm; không chọn thì tệp không được lưu.</span>
            </div>
            <ul className="att-list">
              {loose.map((f, k) => (
                <li key={f.token} className="att-chip" title={f.path}>
                  <button type="button" className="att-name" onClick={() => setView({ files: loose, index: k })}><TypeIcon name={f.name} /> <span>{f.name}</span></button>
                  <span className="att-size">{fmtSize(f.size)}</span>
                  <select className="inp inp-sm" value="" disabled={!open.length} aria-label={`Gắn ${f.name} vào hoá đơn`}
                    onChange={(e) => e.target.value && assign(f.token, Number(e.target.value))}>
                    <option value="">{open.length ? 'Gắn vào hoá đơn…' : '(chưa có hoá đơn)'}</option>
                    {open.map(([c, i]) => (
                      <option key={i} value={i}>{c.data.invoice.series}-{c.data.invoice.number} · {c.data.invoice.seller_name}</option>
                    ))}
                  </select>
                  <button type="button" className="icon-btn" title="Bỏ tệp" aria-label={`Bỏ ${f.name}`} onClick={() => setLoose((l) => l.filter((x) => x.token !== f.token))}>
                    <X size={13} />
                  </button>
                </li>
              ))}
            </ul>
          </div>
        )}
        {cards.map((c, i) => {
          const inv = c.data.invoice;
          return (
            <div key={i} className="from-inv-wrap" style={{ flexShrink: 0, overflow: 'visible', border: '1px solid var(--border)', borderRadius: 8, padding: 10 }}>
              <div style={{ display: 'flex', gap: 12, alignItems: 'baseline', flexWrap: 'wrap' }}>
                <b>{inv.seller_name}</b>
                <span className="muted">MST {inv.seller_tax_code ?? '—'}</span>
                <span>HĐ <b>{inv.series}-{inv.number}</b> ngày {fmtDate(inv.date)}</span>
                <span>Tiền hàng {fmtMoney(inv.total_net)} · thuế {fmtMoney(inv.total_vat)} · <b>tổng {fmtMoney(inv.total_payment)}</b> {inv.currency !== 'VND' ? inv.currency : ''}</span>
                <span className="muted small">{c.data.partner ? `Nhà cung cấp có sẵn: ${c.data.partner.code}` : 'Sẽ tạo nhà cung cấp mới'}</span>
                <span className="grow" />
                {c.done ? (
                  <button type="button" className="link-btn" onClick={() => openTradeVoucher('MH', c.done!.voucher_id)}><CheckCircle2 size={14} /> Đã lập {c.done.voucher_no}</button>
                ) : (
                  <button className="btn btn-primary btn-sm" disabled={c.busy || !!c.data.duplicate || !canEdit} onClick={() => create(i)}>
                    <FilePlus2 size={13} /> Lập hoá đơn mua</button>
                )}
              </div>
              {[...c.data.warnings, ...(c.done?.warnings.filter((w) => !c.data.warnings.includes(w)) ?? [])].map((w) => (
                <div key={w} className={'check-strip ' + (w.startsWith('Hoá đơn này đã nhập') || w.startsWith('Mã số thuế người mua') ? 'err' : 'warn')}><AlertTriangle size={14} /> {w}</div>
              ))}
              {c.err && <div className="check-strip err"><AlertTriangle size={14} /> {c.err}</div>}
              <div className="pinv-files">
                <span className="pinv-files-label"><Paperclip size={14} />
                  {c.done ? (c.done.attachments_added ? `Đã đính kèm ${c.done.attachments_added} tệp` : 'Không đính kèm tệp') : c.files.length ? 'Đính kèm vào chứng từ' : 'Chưa có tệp đính kèm'}
                </span>
                {c.files.length > 0 && (
                  <ul className="att-list">
                    {c.files.map((f, k) => (
                      <li key={f.token} className={'att-chip' + (c.done ? ' is-done' : '')}
                        title={f.by_content ? `${f.path} — ghép theo nội dung PDF (MST người bán, ký hiệu, số hoá đơn đọc được trong tệp)` : f.path}>
                        {c.done ? (
                          <span className="att-name"><TypeIcon name={f.name} /> <span>{f.name}</span></span>
                        ) : (
                          <button type="button" className="att-name" onClick={() => setView({ files: c.files, index: k })}><TypeIcon name={f.name} /> <span>{f.name}</span></button>
                        )}
                        <span className="att-size">{fmtSize(f.size)}</span>
                        {f.by_content && <span className="badge" title={f.by_ocr ? 'PDF ảnh quét: đã nhận dạng chữ (OCR) để ghép — kiểm tra lại đúng hoá đơn' : 'Tên tệp không đủ để ghép: đã đọc chữ trong PDF'}>
                          {f.by_ocr ? 'nhận dạng ảnh quét' : 'theo nội dung'}</span>}
                        {!c.done && (
                          <button type="button" className="icon-btn" title="Bỏ khỏi hoá đơn này" aria-label={`Bỏ ${f.name} khỏi hoá đơn`} onClick={() => detach(i, f.token)}>
                            <X size={13} />
                          </button>
                        )}
                      </li>
                    ))}
                  </ul>
                )}
              </div>
              <table className="plain-table" style={{ marginTop: 6 }}>
                <thead><tr><th style={{ width: 36 }}>#</th><th>Hàng hoá, dịch vụ trên hoá đơn</th><th style={{ width: 60 }}>ĐVT</th><th className="num" style={{ width: 70 }}>SL</th>
                  <th className="num" style={{ width: 110 }}>Đơn giá</th><th className="num" style={{ width: 120 }}>Thành tiền</th><th style={{ width: 56 }}>Thuế</th>
                  <th style={{ width: 300 }}>Mặt hàng trong phần mềm</th><th style={{ width: 170 }}>Nếu tạo mới</th></tr></thead>
                <tbody>
                  {c.data.lines.map((l) => {
                    const m = c.maps[l.stt];
                    return (
                      <tr key={l.stt}>
                        <td>{l.stt}</td>
                        <td>{l.name}{l.code ? <span className="muted small"> · {l.code}</span> : null}{l.discount ? <div className="muted small">chiết khấu {fmtMoney(l.discount)}</div> : null}</td>
                        <td>{l.unit}</td><td className="num">{fmtMoney(l.quantity, 3)}</td><td className="num">{fmtMoney(l.unit_price)}</td>
                        <td className="num">{fmtMoney(l.amount)}</td><td>{l.rate_label}</td>
                        <td>
                          <Combo value={m.item_id ? String(m.item_id) : null} options={items} allowClear dropdownWidth={420} disabled={!!c.done}
                            placeholder="(tạo mặt hàng mới)" onChange={(v) => setMap(i, l.stt, { item_id: v ? Number(v) : null, lot_no: undefined, expiry_date: undefined, serials: undefined, bin_id: undefined })} />
                          {l.matched_by && m.item_id === l.item_id && <div className="muted small">ghép {MATCHED[l.matched_by]}</div>}
                          {!c.done && (stockItem(m)?.track_lot || stockItem(m)?.track_expiry) && (
                            <div className="lot-pick" style={{ display: 'flex', gap: 4, marginTop: 4 }}>
                              <input className="inp" style={{ width: 130 }} maxLength={60} value={m.lot_no ?? ''} aria-label={`Số lô dòng ${l.stt}`}
                                placeholder={stockItem(m)?.track_lot ? 'Số lô (trống = tự sinh)' : 'Số lô'} onChange={(e) => setMap(i, l.stt, { lot_no: e.target.value })} />
                              {stockItem(m)?.track_expiry && (
                                <span style={{ width: 130 }} title="Hạn dùng của lô"><DateInput value={m.expiry_date ?? null} onChange={(v) => setMap(i, l.stt, { expiry_date: v ?? undefined })} /></span>
                              )}
                            </div>
                          )}
                          {!c.done && !c.data.duplicate && usesBin(m) && (
                            <FileBinPick bs={bs} date={c.data.invoice.date} warehouseId={wh} itemId={m.item_id} value={binOf(c, l)} need={binNeed(c, l)} inbound
                              label={`Vị trí dòng ${l.stt}`} onChange={(v) => setMap(i, l.stt, { bin_id: v })} />
                          )}
                          {!c.done && stockItem(m)?.track_serial && (
                            <button type="button" className={'link-btn small serial-btn ' + ((m.serials ?? []).length === l.quantity ? 'link' : 'text-err')}
                              title={(m.serials ?? []).join(', ') || 'Chưa ghi serial — ghi sổ cần đủ serial bằng số lượng'}
                              onClick={() => setSerialOf({ card: i, line: l })}>Serial {(m.serials ?? []).length}/{l.quantity}</button>
                          )}
                        </td>
                        <td>
                          {m.item_id ? <span className="muted small">—</span> : (
                            <div style={{ display: 'flex', gap: 4 }}>
                              <select className="inp" value={m.new_type} disabled={!!c.done} onChange={(e) => setMap(i, l.stt, { new_type: e.target.value as 'goods' | 'service' })}>
                                <option value="goods">Hàng hoá</option><option value="service">Dịch vụ</option>
                              </select>
                              {m.new_type === 'service' && <input className="inp" style={{ width: 64 }} value={m.expense_account} title="TK chi phí" disabled={!!c.done}
                                onChange={(e) => setMap(i, l.stt, { expense_account: e.target.value })} />}
                            </div>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
              <div className="muted small" style={{ marginTop: 4 }}>{c.file}{inv.authority_code ? ` · mã CQT ${inv.authority_code}` : ''}{inv.buyer_tax_code ? ` · người mua MST ${inv.buyer_tax_code}` : ''}</div>
            </div>
          );
        })}
      </div>
      {serialOf && stockItem(cards[serialOf.card]?.maps[serialOf.line.stt] ?? { item_id: null, new_type: 'goods', expense_account: '' }) && (() => {
        const m = cards[serialOf.card].maps[serialOf.line.stt];
        const it = stockItem(m)!;
        return (
          <SerialPickDialog itemId={it.id} itemLabel={`${it.code} – ${it.name}`} mode="in" warehouseId={wh} date={cards[serialOf.card].data.invoice.date?.slice(0, 10) ?? null}
            voucherId={null} partnerId={null} quantity={serialOf.line.quantity} value={m.serials ?? []} onClose={() => setSerialOf(null)}
            onOk={(s) => { setMap(serialOf.card, serialOf.line.stt, { serials: s }); setSerialOf(null); }} />
        );
      })()}
      {view && (
        <AttachmentViewer files={view.files.map(asAttachment)} index={view.index} onIndex={(index) => setView({ ...view, index })} onClose={() => setView(null)} />
      )}
    </div>
  );
}
