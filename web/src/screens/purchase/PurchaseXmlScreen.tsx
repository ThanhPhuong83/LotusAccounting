import { useEffect, useMemo, useRef, useState, type DragEvent } from 'react';
import { AlertTriangle, CheckCircle2, Clock, FileCode2, FilePlus2, Paperclip, Plus, RefreshCw, Trash2, X } from 'lucide-react';
import { AttachmentViewer, fmtSize, TypeIcon, type Attachment } from '../../components/Attachments';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Spinner, toast } from '../../components/ui';
import { del, errorText, get, post, postForm, put, takeImportRun, uploadMany } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { takeDrill } from '../../lib/drill';
import { openTradeVoucher } from '../trade/tradeTypes';
import { SerialPickDialog } from '../trade/SerialPickDialog';
import { ImportHistoryButton } from '../../components/ImportHistory';
import { FileBinPick } from '../../components/FileBinPick';
import { invalidate, useCatalog } from '../../lib/catalog';
import { normalize } from '../../lib/helpSearch';
import { CatalogForm } from '../CatalogScreen';
import { itemCatalog } from '../catalogs';
import { PurchaseXmlMaps } from './PurchaseXmlMaps';
import { useBinStockByDate } from '../../lib/binStock';

// ================================================================ Nhập hoá đơn mua vào từ tệp XML hoá đơn điện tử / gói ZIP
// Máy chủ giải nén ZIP / RAR / 7z (cả tệp nén lồng nhau), đọc từng XML, ghép PDF với XML, giữ tạm tệp; lập hoá đơn mua thì XML gốc + PDF thành tệp đính kèm chứng từ.
// Dòng chưa có mã hàng (246): hoá đơn lưu ở thẻ Chờ mã hàng, chưa lập chứng từ; thêm mã / sửa bảng ghép mã thì dò lại, đủ mã mới lập và ghi sổ được.

type XLine = {
  stt: number; code: string | null; name: string; unit: string | null; quantity: number; unit_price: number; discount: number; amount: number;
  vat_rate: number | null; rate_label: string; item_id: number | null; item_code: string | null; item_name: string | null;
  matched_by: 'remembered' | 'code' | 'name' | 'chosen' | null; suggest_type: 'goods' | 'service';
  /** Hoá đơn chờ: người dùng đã bỏ mã tự ghép của dòng. */
  cleared?: boolean;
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
  /** Hoá đơn đang ở danh sách Chờ mã hàng. */
  parked_id: number | null;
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
/** item_id trống + new_type trống = chưa có mã hàng (chưa lập được chứng từ); new_type = người dùng chọn tạo mặt hàng theo hoá đơn. */
type Map = { item_id: number | null; new_type: 'goods' | 'service' | null; expense_account: string; lot_no?: string; expiry_date?: string; serials?: string[];
  /** Vị trí để hàng: undefined = theo gợi ý; null = người dùng xoá. */
  bin_id?: number | null;
  /** 1 đơn vị trên hoá đơn bằng bao nhiêu đơn vị kho, khi danh mục chưa khai. */
  unit_factor?: number | null };
/** Mặt hàng: cần ghi lô / hạn dùng / serial khi nhập kho hay không. */
type Item = { id: number; code: string; name: string; unit: string | null; is_active: boolean; item_type: string; track_lot?: boolean; track_expiry?: boolean; track_serial?: boolean };
type Done = { voucher_id: number; voucher_no: string; attachments_added: number; warnings: string[] };
type Card = {
  key: string; file: string; data: Parsed; maps: Record<number, Map>; files: Staged[]; done?: Done; err?: string; busy?: boolean; run?: string | null;
  /** Hoá đơn ở danh sách Chờ mã hàng: kho, thanh toán riêng từng hoá đơn; sửa là tự lưu. */
  parkedId?: number; wh?: number | null; header?: '331' | '1111'; note?: string;
};
type ParkedRow = {
  id: number; warehouse_id: number | null; header_account: string; created_by_name: string | null; created_at: string; attachments: Staged[]; data: Parsed;
  maps: { stt: number; item_id: number | null; new_type: string | null; expense_account: string | null; lot_no: string | null; expiry_date: string | null;
    serials: string[] | null; bin_id: number | null; unit_factor?: number | null }[];
};
type Match = Pick<XLine, 'stt' | 'item_id' | 'item_code' | 'item_name' | 'matched_by'>;
type Tab = 'file' | 'parked' | 'maps';
type Problem = { path: string; reason: string };

const MATCHED: Record<string, string> = { chosen: 'riêng cho dòng này', remembered: 'theo bảng ghép mã', code: 'theo mã hàng', name: 'theo tên hàng' };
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

let seq = 0;
const nextKey = () => `f${++seq}`;
const active = (c: Card) => !c.done && !c.data.duplicate && !(c.data.parked_id && !c.parkedId);
/** Dòng chưa có mã hàng và chưa chọn tạo mới. */
const missingOf = (c: Card) => c.data.lines.filter((l) => !c.maps[l.stt].item_id && !c.maps[l.stt].new_type);

const fromParked = (r: ParkedRow): Card => ({
  key: `p${r.id}`, parkedId: r.id, file: '', data: r.data, files: r.attachments, wh: r.warehouse_id, header: r.header_account === '1111' ? '1111' : '331',
  note: `${r.created_by_name ?? ''} lưu chờ ngày ${fmtDate(r.created_at)}`.trim(),
  maps: Object.fromEntries(r.data.lines.map((l) => {
    const m = r.maps.find((x) => x.stt === l.stt);
    return [l.stt, {
      item_id: l.item_id, new_type: l.item_id ? null : (m?.new_type as Map['new_type']) ?? null, expense_account: m?.expense_account ?? '6427',
      lot_no: m?.lot_no ?? undefined, expiry_date: m?.expiry_date?.slice(0, 10), serials: m?.serials ?? undefined, bin_id: m?.bin_id ?? undefined, unit_factor: m?.unit_factor ?? undefined,
    } satisfies Map];
  })),
});
/** Mã gửi khi lưu chờ: trống = theo danh mục (tự cập nhật khi thêm / sửa mã), 0 = người dùng bỏ mã tự ghép, còn lại = mã chọn tay. */
const parkItem = (l: XLine, m: Map) => (m.item_id !== l.item_id ? m.item_id ?? 0 : l.matched_by === 'chosen' ? l.item_id : l.cleared ? 0 : null);
const parkLines = (c: Card) => c.data.lines.map((l) => {
  const m = c.maps[l.stt];
  return {
    stt: l.stt, item_id: parkItem(l, m), new_type: m.item_id ? null : m.new_type, expense_account: m.item_id ? null : m.expense_account || null,
    lot_no: m.lot_no || null, expiry_date: m.expiry_date || null, serials: m.serials ?? null, bin_id: m.bin_id ?? null, unit_factor: m.unit_factor ?? null,
  };
});
/** Ghép lại theo danh mục vừa đổi: chỉ đổi dòng đang theo mã tự ghép, giữ lựa chọn của người dùng. */
function mergeMatch(c: Card, found: Match[]): Card {
  const maps = { ...c.maps };
  const lines = c.data.lines.map((l) => {
    const n = found.find((x) => x.stt === l.stt);
    if (!n) return l;
    const m = maps[l.stt];
    if (m.item_id === l.item_id && n.item_id !== l.item_id)
      maps[l.stt] = { ...m, item_id: n.item_id, new_type: n.item_id ? null : m.new_type, lot_no: undefined, expiry_date: undefined, serials: undefined, bin_id: undefined };
    return { ...l, ...n };
  });
  return { ...c, data: { ...c.data, lines }, maps };
}

const asAttachment = (f: Staged, i: number): Attachment => ({
  id: -1 - i, file_name: f.name, content_type: f.content_type, size_bytes: f.size, preview: f.preview, uploaded_by_name: null, uploaded_at: '',
  can_delete: false, content_url: `/purchase-xml/staged/${f.token}`,
});

export function PurchaseXmlScreen() {
  const [cards, setCards] = useState<Card[]>([]);
  const [tab, setTab] = useState<Tab>('file');
  const [adding, setAdding] = useState<{ card: string; line: XLine } | null>(null);
  const [loose, setLoose] = useState<Staged[]>([]);
  const [problems, setProblems] = useState<Problem[]>([]);
  const [loading, setLoading] = useState<string | null>(null);
  const [view, setView] = useState<{ files: Staged[]; index: number } | null>(null);
  const [drag, setDrag] = useState(false);
  const [items, setItems] = useState<ComboOption[]>([]);
  const [itemById, setItemById] = useState<globalThis.Map<number, Item>>(new globalThis.Map());
  const [serialOf, setSerialOf] = useState<{ card: string; line: XLine } | null>(null);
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

  const loadItems = () => get<Item[]>('/items').then((l) => {
    setItems(l.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name })));
    setItemById(new globalThis.Map(l.map((x) => [x.id, x])));
  }, () => undefined);

  /** Hoá đơn chờ có thay đổi chưa gửi lên máy chủ (đợi gõ xong). */
  const saving = useRef(new globalThis.Map<string, number>());
  async function loadParked(): Promise<number> {
    try {
      const list = await get<ParkedRow[]>('/purchase-xml/parked');
      setCards((cs) => {
        const old = new globalThis.Map(cs.filter((c) => c.parkedId).map((c) => [c.key, c] as const));
        const fresh = list.map((r) => {
          const o = old.get(`p${r.id}`);
          return o && (saving.current.has(o.key) || o.busy || o.done) ? o : { ...fromParked(r), err: o?.err };
        });
        const keep = new Set(fresh.map((c) => c.key));
        return [...cs.filter((c) => !c.parkedId), ...fresh, ...cs.filter((c) => c.parkedId && c.done && !keep.has(c.key))];
      });
      return list.length;
    } catch (e) {
      toast(errorText(e), 'error');
      return 0;
    }
  }
  /** Dò lại mã cho hoá đơn đã đọc chưa lưu. */
  async function rematch() {
    const open = cardsRef.current.filter((c) => !c.parkedId && active(c));
    if (!open.length) return;
    try {
      const r = await post<Match[][]>('/purchase-xml/match', {
        invoices: open.map((c) => ({ seller_tax_code: c.data.invoice.seller_tax_code, lines: c.data.lines.map((l) => ({ stt: l.stt, code: l.code, name: l.name })) })),
      });
      const found = new globalThis.Map(open.map((c, k) => [c.key, r[k]] as const));
      setCards((cs) => cs.map((c) => (found.has(c.key) && !c.done ? mergeMatch(c, found.get(c.key)!) : c)));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  /** Danh mục mặt hàng / bảng ghép mã vừa đổi (ở đây, thẻ trình duyệt khác, người khác): cập nhật mọi hoá đơn chưa lập. */
  const refresh = () => Promise.all([loadItems(), loadParked(), rematch()]);

  async function savePark(key: string, reload: boolean) {
    window.clearTimeout(saving.current.get(key));
    const c = cardsRef.current.find((x) => x.key === key);
    if (!c?.parkedId || c.done) { saving.current.delete(key); return; }
    try {
      await put(`/purchase-xml/parked/${c.parkedId}`, { warehouse_id: c.wh ?? null, header_account: c.header, lines: parkLines(c) });
      saving.current.delete(key);
      if (reload) await loadParked();
    } catch (e) {
      saving.current.delete(key);
      update(key, { err: `Chưa lưu được thay đổi: ${errorText(e)}` });
    }
  }
  const reloadAfter = useRef(new Set<string>());
  function queueSave(key: string, reload: boolean) {
    if (reload) reloadAfter.current.add(key);
    window.clearTimeout(saving.current.get(key));
    saving.current.set(key, window.setTimeout(() => void savePark(key, reloadAfter.current.delete(key)), reload ? 50 : 700));
  }
  useEffect(() => () => { for (const k of [...saving.current.keys()]) void savePark(k, false); }, []);

  useEffect(() => {
    let last = Date.now();
    const back = () => { if (document.visibilityState === 'visible' && Date.now() - last > 3000) { last = Date.now(); void refresh(); } };
    window.addEventListener('focus', back);
    return () => window.removeEventListener('focus', back);
  }, []);

  useEffect(() => {
    void loadItems();
    void loadParked().then((n) => { if (n && !drill?.files?.length && !cardsRef.current.some((c) => !c.parkedId)) setTab('parked'); });
    get<{ id: number; code: string; name: string }[]>('/warehouses').then((w) => { setWarehouses(w); setWh((cur) => cur ?? w[0]?.id ?? null); }, () => undefined);
  }, []);

  async function onFiles(list: File[]) {
    if (!list.length || loading) return;
    setTab('file');
    const found: Problem[] = [];
    const batches = planBatches(list, found);
    const added: Card[] = [];
    const known = new globalThis.Map<string, string | number>(cardsRef.current.filter((c) => !c.parkedId).map((c) => [keyOf(c.data), c.key] as const));   // số = vị trí trong added
    const extra = new globalThis.Map<string, Staged[]>();   // tệp gộp vào thẻ đã có (cùng hoá đơn tải lại)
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
            if (typeof at === 'string') extra.set(at, [...(extra.get(at) ?? []), ...x.attachments]);
            else added[at].files.push(...x.attachments.filter((f) => !added[at].files.some((g) => g.name === f.name && g.size === f.size)));
            continue;
          }
          const maps: Record<number, Map> = {};
          for (const l of x.data.lines) maps[l.stt] = { item_id: l.item_id, new_type: null, expense_account: '6427' };
          known.set(key, added.length);
          added.push({ key: nextKey(), file: x.file, data: x.data, maps, files: x.attachments, run });
        }
        looseAdd.push(...r.unmatched);
        found.push(...r.failed.map((f) => ({ path: f.file, reason: f.message })), ...r.skipped);
      } catch (e) {
        found.push({ path: label, reason: errorText(e) });
      }
    }
    setLoading(null);
    setCards((cs) => [
      ...cs.map((c) => {
        const more = extra.get(c.key)?.filter((f) => !c.files.some((g) => g.name === f.name && g.size === f.size));
        return more?.length && !c.done ? { ...c, files: [...c.files, ...more] } : c;
      }),
      ...added,
    ]);
    setLoose((l) => [...l, ...looseAdd]);
    setProblems((p) => [...found, ...p]);
    if (fileRef.current) fileRef.current.value = '';
    const lacking = added.filter((c) => active(c) && missingOf(c).length).length;
    const pdfs = added.reduce((s, c) => s + c.files.filter((f) => extOf(f.name) === 'pdf').length, 0);
    const byText = added.reduce((s, c) => s + c.files.filter((f) => f.by_content).length, 0);
    toast(
      `Đọc được ${read} hoá đơn${pdfs ? `, ghép ${pdfs} tệp PDF${byText ? ` (${byText} theo nội dung PDF — nên soát lại)` : ''}` : ''}` +
        (lacking ? `; ${lacking} hoá đơn có mã hàng chưa có trong danh mục` : '') +
        (looseAdd.length ? `; ${looseAdd.length} PDF chưa gắn hoá đơn` : '') +
        (found.length ? `; ${found.length} tệp bỏ qua / có vấn đề` : '') + '.',
      found.length || looseAdd.length || lacking ? 'warn' : 'ok',
    );
  }

  const update = (key: string, patch: Partial<Card>) => setCards((c) => c.map((x) => (x.key === key ? { ...x, ...patch } : x)));
  const setMap = (key: string, stt: number, patch: Partial<Map>) => {
    setCards((c) => c.map((x) => (x.key === key ? { ...x, err: undefined, maps: { ...x.maps, [stt]: { ...x.maps[stt], ...patch } } } : x)));
    if (key.startsWith('p')) queueSave(key, 'item_id' in patch);
  };
  /** Chọn tạo mặt hàng theo hoá đơn cho mọi dòng còn thiếu mã. */
  function createMissing(c: Card) {
    const lack = new Set(missingOf(c).map((l) => l.stt));
    update(c.key, { err: undefined, maps: Object.fromEntries(c.data.lines.map((l) => [l.stt, lack.has(l.stt) ? { ...c.maps[l.stt], new_type: l.suggest_type } : c.maps[l.stt]])) });
    if (c.parkedId) queueSave(c.key, false);
  }
  /** Kho / thanh toán riêng của hoá đơn chờ. */
  function setParked(c: Card, patch: Pick<Card, 'wh' | 'header'>) {
    update(c.key, { ...patch, ...('wh' in patch ? { maps: Object.fromEntries(Object.entries(c.maps).map(([k, m]) => [k, { ...m, bin_id: undefined }])) } : {}) });
    queueSave(c.key, false);
  }
  async function removeParked(c: Card) {
    if (!(await confirmDialog(<>Xoá hoá đơn <b>{c.data.invoice.series}-{c.data.invoice.number}</b> của {c.data.invoice.seller_name} khỏi danh sách chờ? Tệp kèm theo cũng bị xoá.</>,
      { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/purchase-xml/parked/${c.parkedId}`);
      setCards((cs) => cs.filter((x) => x.key !== c.key));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  /** Bỏ tệp khỏi hoá đơn → đưa về nhóm "chưa gắn" để gắn sang hoá đơn khác nếu cần. */
  function detach(c: Card, token: string) {
    const f = c.files.find((x) => x.token === token);
    if (!f) return;
    update(c.key, { files: c.files.filter((x) => x.token !== token) });
    setLoose((l) => [...l, f]);
  }
  function assign(token: string, key: string) {
    const f = loose.find((x) => x.token === token);
    if (!f) return;
    setLoose((l) => l.filter((x) => x.token !== token));
    setCards((c) => c.map((x) => (x.key === key ? { ...x, files: [...x.files, f] } : x)));
  }

  /** Mặt hàng có sẵn nhập kho (không phải dịch vụ) — để biết cần ô lô / hạn dùng / serial. */
  const stockItem = (m: Map) => { const it = m.item_id ? itemById.get(m.item_id) : undefined; return it && it.item_type !== 'service' ? it : undefined; };

  const itemUnits = useCatalog('item-units');
  /** Đơn vị trên hoá đơn so với đơn vị kho: hệ số đã khai, hoặc ask = đơn vị kho cần hỏi hệ số. */
  const unitOf = (l: XLine, m: Map): { factor: number; ask?: string } => {
    const it = stockItem(m);
    if (!it?.unit || !l.unit?.trim() || normalize(it.unit) === normalize(l.unit)) return { factor: 1 };
    const known = itemUnits.find((u) => u.item_id === it.id && u.unit.trim().toLowerCase() === l.unit!.trim().toLowerCase());
    return known ? { factor: Number(known.factor) } : { factor: m.unit_factor || 1, ask: it.unit };
  };

  const dates = useMemo(() => cards.map((c) => (c.done || c.data.duplicate ? null : c.data.invoice.date)), [cards]);
  const bs = useBinStockByDate(dates);
  /** Dòng nhập kho (mặt hàng có sẵn hoặc hàng hoá tạo mới) vào kho có khai báo vị trí. */
  const whOf = (c: Card) => (c.parkedId ? c.wh ?? null : wh);
  const usesBin = (c: Card, m: Map) => bs.whHasBins(whOf(c)) && (m.item_id ? !!stockItem(m) : m.new_type === 'goods');
  const binOf = (c: Card, l: XLine): number | null => {
    const m = c.maps[l.stt];
    if (!usesBin(c, m)) return null;
    if (m.bin_id !== undefined) return m.bin_id;
    return bs.suggest(c.data.invoice.date, m.item_id, whOf(c), c.data.lines.filter((x) => m.item_id && c.maps[x.stt].item_id === m.item_id).reduce((s, x) => s + x.quantity, 0), true);
  };
  /** Sức chứa tính chung mọi mặt hàng: cộng các dòng cùng vị trí trên hoá đơn. */
  const binNeed = (c: Card, l: XLine) => c.data.lines.filter((x) => binOf(c, x) === binOf(c, l)).reduce((s, x) => s + x.quantity, 0);
  /** Đổi kho nhập: vị trí đã chọn thuộc kho cũ — bỏ ở các hoá đơn chưa lập. */
  function changeWh(id: number | null) {
    setWh(id);
    setCards((cs) => cs.map((c) => (c.done || c.parkedId ? c : { ...c, maps: Object.fromEntries(Object.entries(c.maps).map(([k, m]) => [k, { ...m, bin_id: undefined }])) })));
  }

  /** Lưu hoá đơn còn thiếu mã vào danh sách chờ. */
  async function park(key: string): Promise<boolean> {
    const c = cardsRef.current.find((x) => x.key === key)!;
    update(key, { busy: true, err: undefined });
    try {
      const r = await post<{ attachments_missing: number }>('/purchase-xml/parked', {
        xml: c.data.xml, warehouse_id: wh, header_account: header, lines: parkLines(c), attachment_tokens: c.files.map((f) => f.token),
      });
      if (r.attachments_missing) toast(`${r.attachments_missing} tệp đính kèm của ${c.data.invoice.series}-${c.data.invoice.number} đã quá hạn giữ tạm, không lưu được.`, 'warn');
      setCards((cs) => cs.filter((x) => x.key !== key));
      return true;
    } catch (e) {
      update(key, { busy: false, err: errorText(e) });
      return false;
    }
  }
  async function parkOne(key: string) {
    if (!(await park(key))) return;
    await refresh();
    setTab('parked');
    toast('Đã lưu vào Chờ mã hàng — chưa lập chứng từ, chưa ghi sổ. Thêm mã còn thiếu rồi lập hoá đơn mua.', 'warn');
  }
  async function create(key: string) {
    const c = cardsRef.current.find((x) => x.key === key)!;
    window.clearTimeout(saving.current.get(key));
    saving.current.delete(key);
    update(key, { busy: true, err: undefined });
    try {
      const r = await post<Done>('/purchase-xml/create', {
        xml: c.parkedId ? '' : c.data.xml, parked_id: c.parkedId ?? null, warehouse_id: whOf(c), header_account: c.parkedId ? c.header : header, post: postNow && canPost, description: null,
        lines: c.data.lines.map((l) => ({ stt: l.stt, item_id: c.maps[l.stt].item_id, new_type: c.maps[l.stt].item_id ? null : c.maps[l.stt].new_type,
          // Mặt hàng có sẵn: ô TK chi phí ẩn — để máy chủ dùng TK chi phí của mặt hàng (không gửi 6427 mặc định).
          expense_account: c.maps[l.stt].item_id ? null : c.maps[l.stt].expense_account || null,
          ...(stockItem(c.maps[l.stt])?.track_lot || stockItem(c.maps[l.stt])?.track_expiry ? { lot_no: c.maps[l.stt].lot_no || null, expiry_date: c.maps[l.stt].expiry_date || null } : {}),
          ...(stockItem(c.maps[l.stt])?.track_serial ? { serials: c.maps[l.stt].serials ?? [] } : {}), bin_id: binOf(c, l), unit_factor: unitOf(l, c.maps[l.stt]).ask ? c.maps[l.stt].unit_factor ?? null : null })),
        attachment_tokens: c.files.map((f) => f.token),
      }, c.run ? { 'X-Import-Run': c.run } : undefined);
      update(key, { busy: false, done: r });
      bs.reload();
      if (c.data.lines.some((l) => c.maps[l.stt].unit_factor)) invalidate('item-units');
      toast(`Đã lập ${r.voucher_no}${r.attachments_added ? ` (đính kèm ${r.attachments_added} tệp)` : ''}.`);
      // Vừa tạo mặt hàng theo hoá đơn: hoá đơn khác có cùng mặt hàng ghép vào mã đó, không tạo trùng.
      if (c.data.lines.some((l) => !c.maps[l.stt].item_id)) { invalidate('items'); await refresh(); }
    } catch (e) {
      update(key, { busy: false, err: errorText(e) });
      if (c.parkedId) queueSave(key, false);
    }
  }
  const inTab = (c: Card) => !!c.parkedId === (tab === 'parked');
  async function createAll() {
    let parked = 0;
    for (const key of cardsRef.current.filter((c) => inTab(c) && active(c)).map((c) => c.key)) {
      await new Promise((r) => setTimeout(r));   // đợi màn cập nhật ghép mã của lần lập trước
      const c = cardsRef.current.find((x) => x.key === key);
      if (!c || !active(c)) continue;
      if (!missingOf(c).length) await create(key);
      else if (!c.parkedId && (await park(key))) parked++;
    }
    if (parked) {
      await refresh();
      setTab('parked');
      toast(`${parked} hoá đơn còn mã hàng chưa có — đã lưu vào Chờ mã hàng, chưa ghi sổ.`, 'warn');
    }
  }
  async function itemAdded(id: number) {
    if (!adding) return;
    const { card, line } = adding;
    setAdding(null);
    invalidate('items');
    const tax = cardsRef.current.find((c) => c.key === card)?.data.invoice.seller_tax_code;
    try {
      if (tax && line.name.trim()) await put('/purchase-xml/maps', { seller_tax_code: tax, name: line.name, item_id: id });
      setMap(card, line.stt, { item_id: id, new_type: null });
    } catch (e) {
      toast(errorText(e), 'error');
    }
    await refresh();
  }
  const shown = cards.filter(inTab);
  const parkedCount = cards.filter((c) => c.parkedId && !c.done).length;
  const pending = shown.filter((c) => active(c) && (tab === 'file' || !missingOf(c).length)).length;
  const open = cards.filter((c) => !c.done && !c.parkedId);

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
        <div className="seg">
          <button className={tab === 'file' ? 'on' : ''} onClick={() => setTab('file')}>Đọc từ tệp</button>
          <button className={tab === 'parked' ? 'on' : ''} data-testid="tab-parked" onClick={() => { setTab('parked'); void refresh(); }}
            title="Hoá đơn có mã hàng chưa có trong danh mục: đã lưu, chưa lập chứng từ, chưa ghi sổ"><Clock size={13} /> Chờ mã hàng ({parkedCount})</button>
          <button className={tab === 'maps' ? 'on' : ''} data-testid="tab-maps" onClick={() => setTab('maps')}
            title="Tên hàng trên hoá đơn của từng người bán ứng với mặt hàng nào trong phần mềm">Bảng ghép mã</button>
        </div>
        <span className="toolbar-sep" />
        {tab === 'file' && <><label className="tb-field">Kho nhập <select className="inp tb-select" value={wh ?? ''} onChange={(e) => changeWh(e.target.value ? Number(e.target.value) : null)}>
          {warehouses.map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}
        </select></label>
        <label className="tb-field">Thanh toán <select className="inp tb-select" value={header} onChange={(e) => setHeader(e.target.value as '331' | '1111')}>
          <option value="331">Ghi công nợ (331)</option><option value="1111">Tiền mặt (1111)</option>
        </select></label></>}
        {tab !== 'maps' && <><label className="tb-field"><input type="checkbox" checked={postNow && canPost} disabled={!canPost} onChange={(e) => setPostNow(e.target.checked)} /> Ghi sổ ngay</label>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!pending || !!loading} onClick={createAll}
          title={tab === 'file' ? 'Lập hoá đơn mua cho hoá đơn đủ mã hàng; hoá đơn còn thiếu mã lưu vào Chờ mã hàng' : 'Lập hoá đơn mua cho các hoá đơn đã đủ mã hàng'}>
          <FilePlus2 size={14} /> {tab === 'file' ? 'Lập tất cả' : 'Lập các hoá đơn đủ mã'} ({pending})</button>
        {tab === 'file' && <button className="btn" disabled={(!shown.length && !loose.length && !problems.length) || !!loading}
          onClick={() => { setCards((cs) => cs.filter((c) => c.parkedId)); setLoose([]); setProblems([]); }}><Trash2 size={14} /> Xoá danh sách</button>}
        {tab === 'parked' && <button className="btn" onClick={() => void refresh()} title="Dò lại danh mục mặt hàng"><RefreshCw size={14} /></button>}</>}
      </div>
      {tab === 'maps' && <PurchaseXmlMaps items={items} canEdit={canEdit} onChanged={() => void refresh()} />}
      {tab !== 'maps' && <div className={'split-fill page-pad pinv-body' + (drag ? ' is-drag' : '')} {...dropProps}>
        {tab === 'parked' && !shown.length && (
          <div className="muted pad" style={{ maxWidth: 860 }}>Không có hoá đơn nào chờ mã hàng. Hoá đơn đọc từ tệp có mã hàng chưa có trong danh mục sẽ nằm ở đây cho đến khi đủ mã.</div>
        )}
        {tab === 'file' && !shown.length && !loose.length && (
          <div className="muted pad" style={{ maxWidth: 860 }}>
            Chọn hoặc <b>kéo thả</b> vào đây các tệp hoá đơn nhà cung cấp gửi: tệp <b>XML</b> hoá đơn điện tử, kèm bản <b>PDF</b> nếu có, hoặc cả gói <b>ZIP</b> / <b>RAR</b> / <b>7z</b>{' '}
            (tải từ email / cổng tra cứu hoá đơn — ZIP trong ZIP, chia thư mục đều được; tệp nén tối đa 100 MB). Phần mềm đọc người bán, số hoá đơn, từng dòng hàng, thuế suất, tự nhận nhà cung cấp
            theo mã số thuế (chưa có thì tạo mới), ghép mặt hàng theo bảng ghép mã / mã hàng / tên hàng, báo hoá đơn đã nhập, rồi lập hoá đơn mua.
            Hoá đơn có mã hàng chưa có trong danh mục vẫn lưu được ở <b>Chờ mã hàng</b>; thêm mã xong mới ghi sổ.
            <br />Tệp XML gốc và PDF cùng hoá đơn (cùng tên, có số hoá đơn trong tên, cùng thư mục, hoặc trong PDF có MST người bán + ký hiệu + số hoá đơn) tự <b>đính kèm vào chứng từ</b>; PDF chưa rõ thuộc hoá đơn nào thì bạn chọn.
          </div>
        )}
        {tab === 'file' && problems.length > 0 && (
          <details className="pinv-problems">
            <summary><AlertTriangle size={14} /> {problems.length} tệp bỏ qua / không đọc được</summary>
            <ul>{problems.map((p, k) => <li key={k}><span className="pinv-path">{p.path}</span> — {p.reason}</li>)}</ul>
          </details>
        )}
        {tab === 'file' && loose.length > 0 && (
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
                    onChange={(e) => e.target.value && assign(f.token, e.target.value)}>
                    <option value="">{open.length ? 'Gắn vào hoá đơn…' : '(chưa có hoá đơn)'}</option>
                    {open.map((c) => (
                      <option key={c.key} value={c.key}>{c.data.invoice.series}-{c.data.invoice.number} · {c.data.invoice.seller_name}</option>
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
        {shown.map((c) => {
          const inv = c.data.invoice;
          const lack = active(c) ? missingOf(c) : [];
          return (
            <div key={c.key} className="from-inv-wrap" data-testid={c.parkedId ? 'parked-card' : 'file-card'} style={{ flexShrink: 0, overflow: 'visible', border: '1px solid var(--border)', borderRadius: 8, padding: 10 }}>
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
                  <>
                    {c.parkedId && <button className="btn btn-sm" disabled={c.busy || !canEdit} onClick={() => void removeParked(c)} title="Xoá khỏi danh sách chờ"><Trash2 size={13} /></button>}
                    {lack.length > 0 && !c.parkedId ? (
                      <button className="btn btn-primary btn-sm" data-testid="park" disabled={c.busy || !canEdit} onClick={() => void parkOne(c.key)}>
                        <Clock size={13} /> Lưu chờ mã hàng</button>
                    ) : (
                      <button className="btn btn-primary btn-sm" data-testid="create" disabled={c.busy || !active(c) || !canEdit || lack.length > 0} onClick={() => void create(c.key)}
                        title={lack.length ? 'Còn dòng chưa có mã hàng' : undefined}>
                        <FilePlus2 size={13} /> Lập hoá đơn mua</button>
                    )}
                  </>
                )}
              </div>
              {c.parkedId && !c.done && (
                <div style={{ display: 'flex', gap: 12, alignItems: 'center', flexWrap: 'wrap', margin: '6px 0' }}>
                  {lack.length === 0 && active(c) && <span className="badge badge-ok" data-testid="ready"><CheckCircle2 size={12} /> Đã đủ mã hàng — lập được</span>}
                  <label className="tb-field">Kho nhập <select className="inp tb-select" value={c.wh ?? ''} disabled={c.busy} onChange={(e) => setParked(c, { wh: e.target.value ? Number(e.target.value) : null })}>
                    <option value="">(chọn kho)</option>{warehouses.map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}
                  </select></label>
                  <label className="tb-field">Thanh toán <select className="inp tb-select" value={c.header} disabled={c.busy} onChange={(e) => setParked(c, { header: e.target.value as '331' | '1111' })}>
                    <option value="331">Ghi công nợ (331)</option><option value="1111">Tiền mặt (1111)</option>
                  </select></label>
                  <span className="muted small">{c.note}</span>
                </div>
              )}
              {lack.length > 0 && (
                <div className="check-strip warn" data-testid="missing"><AlertTriangle size={14} />
                  <span><b>{lack.length} mã hàng chưa có trong danh mục</b>, cần thêm mã hoặc chọn mã có sẵn mới ghi sổ được: {lack.slice(0, 6).map((l) => (l.code ? `${l.code} – ${l.name}` : l.name)).join('; ')}{lack.length > 6 ? '…' : ''}</span>
                  {canEdit && <button type="button" className="link-btn" onClick={() => createMissing(c)}
                    title="Khi lập hoá đơn mua, phần mềm tạo mặt hàng theo mã, tên, đơn vị tính, thuế suất trên hoá đơn">Tạo mới tất cả theo hoá đơn</button>}
                </div>
              )}
              {[...c.data.warnings, ...(c.done?.warnings.filter((w) => !c.data.warnings.includes(w)) ?? [])].map((w) => (
                <div key={w} className={'check-strip ' + (w.startsWith('Hoá đơn này đ') || w.startsWith('Mã số thuế người mua') ? 'err' : 'warn')}><AlertTriangle size={14} /> {w}</div>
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
                        {!c.done && !c.parkedId && (
                          <button type="button" className="icon-btn" title="Bỏ khỏi hoá đơn này" aria-label={`Bỏ ${f.name} khỏi hoá đơn`} onClick={() => detach(c, f.token)}>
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
                  <th style={{ width: 300 }}>Mặt hàng trong phần mềm</th><th style={{ width: 260 }}>Nếu chưa có mã</th></tr></thead>
                <tbody>
                  {c.data.lines.map((l) => {
                    const m = c.maps[l.stt];
                    return (
                      <tr key={l.stt} className={lack.includes(l) ? 'pinv-lack' : undefined}>
                        <td>{l.stt}</td>
                        <td>{l.name}{l.code ? <span className="muted small"> · {l.code}</span> : null}{l.discount ? <div className="muted small">chiết khấu {fmtMoney(l.discount)}</div> : null}</td>
                        <td>{l.unit}</td><td className="num">{fmtMoney(l.quantity, 3)}</td><td className="num">{fmtMoney(l.unit_price)}</td>
                        <td className="num">{fmtMoney(l.amount)}</td><td>{l.rate_label}</td>
                        <td>
                          <Combo value={m.item_id ? String(m.item_id) : null} options={items} allowClear dropdownWidth={420} disabled={!!c.done || c.busy}
                            placeholder={m.new_type ? '(tạo mới khi lập hoá đơn)' : '(chưa có mã hàng)'} onChange={(v) => setMap(c.key, l.stt, { item_id: v ? Number(v) : null, new_type: null, lot_no: undefined, expiry_date: undefined, serials: undefined, bin_id: undefined, unit_factor: undefined })} />
                          {!c.done && !c.data.duplicate && unitOf(l, m).ask && (
                            <div className="small text-warn" data-testid="unit-ask" style={{ display: 'flex', gap: 4, alignItems: 'center', marginTop: 4 }} title="Đơn vị trên hoá đơn khác đơn vị kho của mặt hàng. Cùng một đơn vị thì nhập 1. Phần mềm nhớ cho lần sau.">
                              1 {l.unit} = <span style={{ width: 90 }}><MoneyInput value={m.unit_factor ?? null} decimals={6} onChange={(v) => setMap(c.key, l.stt, { unit_factor: v })} /></span> {unitOf(l, m).ask}
                            </div>
                          )}
                          {unitOf(l, m).factor !== 1 && <div className="muted small">nhập kho {fmtMoney(l.quantity * unitOf(l, m).factor, 3)} {stockItem(m)?.unit}</div>}
                          {l.matched_by && m.item_id === l.item_id && <div className="muted small">ghép {MATCHED[l.matched_by]}</div>}
                          {!c.done && (stockItem(m)?.track_lot || stockItem(m)?.track_expiry) && (
                            <div className="lot-pick" style={{ display: 'flex', gap: 4, marginTop: 4 }}>
                              <input className="inp" style={{ width: 130 }} maxLength={60} value={m.lot_no ?? ''} aria-label={`Số lô dòng ${l.stt}`}
                                placeholder={stockItem(m)?.track_lot ? 'Số lô (trống = tự sinh)' : 'Số lô'} onChange={(e) => setMap(c.key, l.stt, { lot_no: e.target.value })} />
                              {stockItem(m)?.track_expiry && (
                                <span style={{ width: 130 }} title="Hạn dùng của lô"><DateInput value={m.expiry_date ?? null} onChange={(v) => setMap(c.key, l.stt, { expiry_date: v ?? undefined })} /></span>
                              )}
                            </div>
                          )}
                          {!c.done && !c.data.duplicate && usesBin(c, m) && (
                            <FileBinPick bs={bs} date={c.data.invoice.date} warehouseId={whOf(c)} itemId={m.item_id} value={binOf(c, l)} need={binNeed(c, l)} inbound
                              label={`Vị trí dòng ${l.stt}`} onChange={(v) => setMap(c.key, l.stt, { bin_id: v })} />
                          )}
                          {!c.done && stockItem(m)?.track_serial && (
                            <button type="button" className={'link-btn small serial-btn ' + ((m.serials ?? []).length === l.quantity * unitOf(l, m).factor ? 'link' : 'text-err')}
                              title={(m.serials ?? []).join(', ') || 'Chưa ghi serial — ghi sổ cần đủ serial bằng số lượng'}
                              onClick={() => setSerialOf({ card: c.key, line: l })}>Serial {(m.serials ?? []).length}/{l.quantity * unitOf(l, m).factor}</button>
                          )}
                        </td>
                        <td>
                          {m.item_id ? <span className="muted small">—</span> : (
                            <div style={{ display: 'flex', gap: 4 }}>
                              {!c.done && can('cat.edit') && <button type="button" className="btn btn-sm" data-testid="add-item" title="Thêm mặt hàng vào danh mục, điền sẵn theo hoá đơn"
                                onClick={() => setAdding({ card: c.key, line: l })}><Plus size={13} /> Thêm mã</button>}
                              <select className="inp" value={m.new_type ?? ''} disabled={!!c.done || c.busy} aria-label={`Cách xử lý dòng ${l.stt}`}
                                onChange={(e) => setMap(c.key, l.stt, { new_type: (e.target.value || null) as Map['new_type'] })}>
                                <option value="">Chờ thêm mã</option><option value="goods">Tạo hàng hoá</option><option value="service">Tạo dịch vụ</option>
                              </select>
                              {m.new_type === 'service' && <input className="inp" style={{ width: 64 }} value={m.expense_account} title="TK chi phí" disabled={!!c.done}
                                onChange={(e) => setMap(c.key, l.stt, { expense_account: e.target.value })} />}
                            </div>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
              <div className="muted small" style={{ marginTop: 4 }}>{[c.file, inv.authority_code && `mã CQT ${inv.authority_code}`, inv.buyer_tax_code && `người mua MST ${inv.buyer_tax_code}`].filter(Boolean).join(' · ')}</div>
            </div>
          );
        })}
      </div>}
      {adding && (() => {
        const c = cards.find((x) => x.key === adding.card);
        const l = adding.line;
        const rate = c && c.data.invoice.currency !== 'VND' ? c.data.invoice.exchange_rate : 1;
        return c && (
          <CatalogForm spec={itemCatalog} row={null} onClose={() => setAdding(null)} onSaved={(id) => void itemAdded(id)}
            initial={{ code: (l.code ?? '').slice(0, 40), name: l.name.slice(0, 300), unit: l.unit || 'Cái', item_type: l.suggest_type, vat_rate: l.vat_rate,
              purchase_price: Math.round(l.unit_price * rate * 100) / 100, supplier_id: c.data.partner?.id ?? null }} />
        );
      })()}
      {serialOf && (() => {
        const c = cards.find((x) => x.key === serialOf.card);
        const m = c?.maps[serialOf.line.stt];
        if (!c || !m || !stockItem(m)) return null;
        const it = stockItem(m)!;
        return (
          <SerialPickDialog itemId={it.id} itemLabel={`${it.code} – ${it.name}`} mode="in" warehouseId={whOf(c)} date={c.data.invoice.date?.slice(0, 10) ?? null}
            voucherId={null} partnerId={null} quantity={serialOf.line.quantity * unitOf(serialOf.line, m).factor} value={m.serials ?? []} onClose={() => setSerialOf(null)}
            onOk={(s) => { setMap(serialOf.card, serialOf.line.stt, { serials: s }); setSerialOf(null); }} />
        );
      })()}
      {view && (
        <AttachmentViewer files={view.files.map(asAttachment)} index={view.index} onIndex={(index) => setView({ ...view, index })} onClose={() => setView(null)} />
      )}
    </div>
  );
}
