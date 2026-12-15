import { useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, CheckCircle2, FilePlus2, FileUp, Trash2 } from 'lucide-react';
import { Combo, type ComboOption } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get, post, takeImportRun, uploadMany } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { openTradeVoucher } from './tradeTypes';
import { ImportHistoryButton } from '../../components/ImportHistory';
import { saveWithCreditOverride } from './CreditNotice';
import { SerialPickDialog } from './SerialPickDialog';
import { FileBinPick } from '../../components/FileBinPick';
import { useBinStockByDate } from '../../lib/binStock';

type Line = {
  stt: number; code: string | null; name: string; unit: string | null; quantity: number; unit_price: number; discount: number; amount: number;
  vat_rate: number | null; item_id: number | null; matched_by: string | null; looks_service: boolean;
};
type Parsed = {
  file: string; ok: boolean; message?: string; xml?: string;
  invoice?: { series: string | null; number: string; date: string | null; buyer_name: string | null; buyer_tax_code: string | null; currency: string;
    total_net: number; total_vat: number; total_payment: number };
  customer?: { id: number; code: string; name: string } | null;
  duplicate?: { voucher_id: number; voucher_no: string } | null;
  warnings?: string[]; lines?: Line[];
};
/** Một hoá đơn trên màn: ghép dòng (mặt hàng / dịch vụ mới), khách lẻ, kết quả lập. */
type Card = Parsed & { map: Record<number, string | null>; lots: Record<number, string | null>; serials: Record<number, string[]>;
  /** Vị trí lấy hàng: chưa chọn (không có khoá) = theo gợi ý; null = người dùng xoá. */
  bins: Record<number, number | null>; done?: { voucher_id: number; voucher_no: string; warnings: string[] }; error?: string; run?: string | null };
/** Lô còn tồn của mặt hàng (theo kho) tới ngày hoá đơn. */
type Lot = { source_line_id: number | null; source_opening_id: number | null; voucher_type: string; voucher_no: string; warehouse_id: number; warehouse_remaining: number;
  lot_no: string | null; expiry_date: string | null };
const lotValue = (t: Lot) => (t.source_line_id ? `L${t.source_line_id}` : `O${t.source_opening_id}`);
const lotsKey = (itemId: string, date: string | null) => `${itemId}|${date}`;
const NEW_SERVICE = 'new-service';
const BY: Record<string, string> = { remembered: 'ghép theo lần trước', code: 'ghép theo mã hàng', name: 'ghép theo tên hàng' };

/**
 * Nhập hoá đơn bán từ tệp XML hoá đơn điện tử đơn vị đã xuất ngoài phần mềm: đọc nhiều tệp, ghép dòng với mặt hàng (hàng hoá phải có sẵn; dịch vụ tạo mới được),
 * khách hàng theo MST người mua (chưa có thì tạo) hoặc khách lẻ chọn sẵn, chọn kho xuất / thu tiền → lập hoá đơn bán (xuất kho, giá vốn) theo số / ngày hoá đơn.
 */
export function SalesXmlScreen() {
  const items = useCatalog('items');
  const partners = useCatalog('partners');
  const [warehouses, setWarehouses] = useState<{ id: number; code: string; name: string }[]>([]);
  const [wh, setWh] = useState<number | null>(null);
  const [header, setHeader] = useState<'131' | '1111'>('131');
  const [retail, setRetail] = useState<string | null>(null);
  const [postNow, setPostNow] = useState(true);
  const [cards, setCards] = useState<Card[]>([]);
  const [busy, setBusy] = useState<string | null>(null);
  const [lots, setLots] = useState<Record<string, Lot[]>>({});
  const [serialOf, setSerialOf] = useState<{ card: Card; line: Line } | null>(null);
  const fileRef = useRef<HTMLInputElement>(null);
  const canEdit = can('voucher.edit');
  useEffect(() => { get<{ id: number; code: string; name: string }[]>('/warehouses').then((w) => { setWarehouses(w); setWh((c) => c ?? w[0]?.id ?? null); }, () => undefined); }, []);
  const itemOpts = useMemo<ComboOption[]>(() => [
    { value: NEW_SERVICE, label: '+ Tạo dịch vụ mới theo tên dòng' },
    ...items.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name })),
  ], [items]);
  const customerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active && p.is_customer).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);

  const itemOf = (c: Card, l: Line) => { const v = c.map[l.stt]; return v && v !== NEW_SERVICE ? items.find((x) => String(x.id) === v) : undefined; };
  const needsLot = (c: Card, l: Line) => { const it = itemOf(c, l); return !!it && it.item_type !== 'service' && (!!it.track_lot || it.cost_method === 'specific'); };
  const tracksSerial = (c: Card, l: Line) => { const it = itemOf(c, l); return !!it && it.item_type !== 'service' && !!it.track_serial; };
  const dates = useMemo(() => cards.map((c) => (c.ok && !c.done && !c.duplicate ? c.invoice?.date : null)), [cards]);
  const bs = useBinStockByDate(dates);
  const usesBin = (c: Card, l: Line) => { const it = itemOf(c, l); return !!it && it.item_type !== 'service' && bs.whHasBins(wh); };
  const qtyOf = (l: Line) => l.quantity || 1;
  const binOf = (c: Card, l: Line): number | null => {
    if (!usesBin(c, l)) return null;
    if (c.bins[l.stt] !== undefined) return c.bins[l.stt];
    const id = itemOf(c, l)!.id;
    return bs.suggest(c.invoice!.date, id, wh, (c.lines ?? []).filter((x) => itemOf(c, x)?.id === id).reduce((s, x) => s + qtyOf(x), 0), false);
  };
  /** Số lượng cần ở vị trí của dòng: mọi dòng cùng mặt hàng, cùng vị trí trên hoá đơn. */
  const binNeed = (c: Card, l: Line) => { const id = itemOf(c, l)?.id; const b = binOf(c, l);
    return (c.lines ?? []).filter((x) => itemOf(c, x)?.id === id && binOf(c, x) === b).reduce((s, x) => s + qtyOf(x), 0); };
  // Tải lô của các mặt hàng theo lô đang có trên màn (theo ngày hoá đơn).
  useEffect(() => {
    for (const c of cards) if (c.ok && !c.done && !c.duplicate) for (const l of c.lines ?? []) {
      if (!needsLot(c, l)) continue;
      const key = lotsKey(c.map[l.stt]!, c.invoice!.date);
      if (lots[key]) continue;
      setLots((m) => ({ ...m, [key]: [] }));
      get<Lot[]>('/inventory/lots', { itemId: Number(c.map[l.stt]), date: c.invoice!.date?.slice(0, 10) }).then((rows) => setLots((m) => ({ ...m, [key]: rows })), () => undefined);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [cards, items]);
  const lotOpts = (c: Card, l: Line): ComboOption[] => (lots[lotsKey(c.map[l.stt] ?? '', c.invoice!.date)] ?? []).filter((t) => t.warehouse_id === wh).map((t) => ({
    value: lotValue(t),
    code: t.lot_no && t.voucher_type !== 'DK' ? `${t.lot_no} (${t.voucher_no})` : t.voucher_no,
    label: `${t.expiry_date ? `HSD ${fmtDate(t.expiry_date)}${t.expiry_date.slice(0, 10) < (c.invoice!.date ?? '').slice(0, 10) ? ' — HẾT HẠN' : ''} · ` : ''}còn ${fmtMoney(t.warehouse_remaining, 3)}`,
  }));
  /** Đổi kho xuất: lô, serial, vị trí đã chọn thuộc kho cũ — bỏ ở các hoá đơn chưa lập. */
  function changeWh(id: number | null) {
    setWh(id);
    setCards((cs) => cs.map((c) => (c.done ? c : { ...c, lots: {}, serials: {}, bins: {} })));
  }

  async function onFiles(list: File[]) {
    const xmls = list.filter((f) => f.name.toLowerCase().endsWith('.xml'));
    if (!xmls.length) return toast('Chọn tệp .xml hoá đơn điện tử.', 'error');
    setBusy(`Đang đọc ${xmls.length} tệp…`);
    try {
      const r = await uploadMany<{ results: Parsed[] }>('/sales-xml/parse', xmls);
      const run = takeImportRun();
      const known = new Set(cards.map((c) => `${c.invoice?.series}-${c.invoice?.number}`));
      const add = r.results.filter((x) => !x.ok || !known.has(`${x.invoice?.series}-${x.invoice?.number}`))
        .map((x) => ({ ...x, run, lots: {}, serials: {}, bins: {}, map: Object.fromEntries((x.lines ?? []).map((l) => [l.stt, l.item_id ? String(l.item_id) : null])) }));
      setCards([...cards, ...add]);
      const bad = r.results.filter((x) => !x.ok).length;
      toast(`Đọc được ${r.results.length - bad} hoá đơn${bad ? `, ${bad} tệp lỗi` : ''}.`, bad ? 'error' : undefined);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(null);
      if (fileRef.current) fileRef.current.value = '';
    }
  }
  const ready = (c: Card) => c.ok && !c.done && !c.duplicate && (c.lines ?? []).every((l) => c.map[l.stt]) && (c.invoice?.buyer_tax_code || retail);

  async function create(c: Card): Promise<boolean> {
    try {
      // Ghi sổ vượt hạn mức nợ: máy chủ chặn (409) — người có quyền được hỏi duyệt vượt rồi gửi lại.
      const r = await saveWithCreditOverride((credit_override) => post<{ voucher_id: number; voucher_no: string; warnings: string[] }>('/sales-xml/create', {
        xml: c.xml, customer_id: c.invoice?.buyer_tax_code ? null : retail ? Number(retail) : null, warehouse_id: wh, header_account: header, post: postNow,
        lines: (c.lines ?? []).map((l) => ({ stt: l.stt, item_id: c.map[l.stt] && c.map[l.stt] !== NEW_SERVICE ? Number(c.map[l.stt]) : null, new_service: c.map[l.stt] === NEW_SERVICE,
          source_line_id: needsLot(c, l) && c.lots[l.stt]?.startsWith('L') ? Number(c.lots[l.stt]!.slice(1)) : null,
          source_opening_id: needsLot(c, l) && c.lots[l.stt]?.startsWith('O') ? Number(c.lots[l.stt]!.slice(1)) : null,
          serials: tracksSerial(c, l) ? c.serials[l.stt] ?? [] : null, bin_id: binOf(c, l) })),
        credit_override,
      }, c.run ? { 'X-Import-Run': c.run } : undefined));
      setCards((cs) => cs.map((x) => (x === c ? { ...x, done: r, error: undefined } : x)));
      setLots({});   // tồn lô đã đổi — tải lại cho các hoá đơn còn lại
      bs.reload();
      return true;
    } catch (e) {
      setCards((cs) => cs.map((x) => (x === c ? { ...x, error: errorText(e) } : x)));
      return false;
    }
  }
  async function createAll() {
    const list = cards.filter(ready);
    setBusy(`Đang lập ${list.length} hoá đơn bán…`);
    let ok = 0;
    for (const c of list) if (await create(c)) ok++;
    setBusy(null);
    toast(`Đã lập ${ok}/${list.length} hoá đơn bán.`, ok < list.length ? 'error' : undefined);
  }
  const setMap = (c: Card, stt: number, v: string | null) => setCards((cs) => cs.map((x) => (x === c ? { ...x, map: { ...x.map, [stt]: v }, lots: { ...x.lots, [stt]: null }, serials: { ...x.serials, [stt]: [] },
    bins: Object.fromEntries(Object.entries(x.bins).filter(([k]) => Number(k) !== stt)) } : x)));

  return (
    <div className="split">
      <div className="toolbar" style={{ flexWrap: 'wrap', rowGap: 6 }}>
        <input ref={fileRef} type="file" accept=".xml" multiple hidden onChange={(e) => void onFiles(Array.from(e.target.files ?? []))} />
        <button className="btn btn-primary" disabled={!canEdit || !!busy} onClick={() => fileRef.current?.click()}><FileUp size={14} /> Chọn tệp XML</button>
        <ImportHistoryButton source="sales-xml" title="Lịch sử nhập hoá đơn bán XML của tôi" />
        <label className="tb-field">Kho xuất
          <select className="inp tb-select" value={wh ?? ''} onChange={(e) => changeWh(e.target.value ? Number(e.target.value) : null)}>
            {warehouses.map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}
          </select>
        </label>
        <label className="tb-field">Thu tiền
          <select className="inp tb-select" value={header} onChange={(e) => setHeader(e.target.value as '131' | '1111')}>
            <option value="131">Ghi công nợ (131)</option><option value="1111">Tiền mặt (1111)</option>
          </select>
        </label>
        <label className="tb-field" title="Hoá đơn không có mã số thuế người mua (bán lẻ) ghi cho khách hàng này">Khách lẻ
          <span style={{ width: 220 }}><Combo value={retail} options={customerOpts} allowClear placeholder="Chọn khách lẻ" dropdownWidth={360} onChange={setRetail} /></span>
        </label>
        <label className="tb-field"><input type="checkbox" checked={postNow} onChange={(e) => setPostNow(e.target.checked)} /> Ghi sổ ngay</label>
        <button className="btn" disabled={!!busy || !cards.some(ready)} onClick={createAll}><FilePlus2 size={14} /> Lập tất cả ({cards.filter(ready).length})</button>
        <button className="btn" disabled={!cards.length} onClick={() => setCards([])}><Trash2 size={14} /> Xoá danh sách</button>
        {busy && <span className="muted small">{busy}</span>}
      </div>
      <div className="split-fill" style={{ overflow: 'auto', padding: 8 }}
        onDragOver={(e) => { if (canEdit) e.preventDefault(); }} onDrop={(e) => { e.preventDefault(); if (canEdit) void onFiles(Array.from(e.dataTransfer.files)); }}>
        {cards.length === 0 && (
          <div className="muted pad">
            Chọn hoặc kéo thả tệp XML hoá đơn điện tử <b>đơn vị đã xuất</b> trên cổng nhà cung cấp hoá đơn (không qua phần mềm). Mỗi hoá đơn thành một hoá đơn bán:
            hàng hoá ghép với mặt hàng có sẵn để xuất kho, tính giá vốn; dịch vụ tạo mới được. Hoá đơn đã nhập không phát hành hoá đơn điện tử lại.
          </div>
        )}
        {cards.map((c, k) => (
          <div key={k} className="card" style={{ marginBottom: 8 }}>
            {!c.ok ? <div className="form-error"><AlertTriangle size={14} /> {c.file}: {c.message}</div> : (
              <>
                <div className="card-title" style={{ justifyContent: 'flex-start', gap: 14 }}>
                  <span>HĐ {c.invoice!.series}-{c.invoice!.number} ngày {fmtDate(c.invoice!.date)}</span>
                  <span className="muted small">{c.invoice!.buyer_name ?? '(không tên người mua)'} {c.invoice!.buyer_tax_code ? `· MST ${c.invoice!.buyer_tax_code}` : '· khách lẻ'}</span>
                  <span className="small">Tiền hàng {fmtMoney(c.invoice!.total_net)} · thuế {fmtMoney(c.invoice!.total_vat)} · <b>tổng {fmtMoney(c.invoice!.total_payment)}</b></span>
                  <span className="muted small">{c.invoice!.buyer_tax_code ? (c.customer ? `Khách hàng có sẵn: ${c.customer.code}` : 'Sẽ tạo khách hàng mới theo MST') : retail ? '' : 'Chọn khách lẻ ở thanh trên'}</span>
                  <span className="grow" />
                  {c.done
                    ? <button className="btn btn-sm" onClick={() => openTradeVoucher('HD', c.done!.voucher_id)}><CheckCircle2 size={14} /> {c.done.voucher_no}</button>
                    : c.duplicate
                      ? <button className="btn btn-sm" onClick={() => openTradeVoucher('HD', c.duplicate!.voucher_id)}>Đã nhập: {c.duplicate.voucher_no}</button>
                      : <button className="btn btn-sm btn-primary" disabled={!ready(c) || !!busy} onClick={() => void create(c)}><FilePlus2 size={14} /> Lập hoá đơn bán</button>}
                </div>
                {[...(c.warnings ?? []), ...(c.done?.warnings ?? [])].map((w, i) => <div key={i} className="notice small"><AlertTriangle size={13} /> {w}</div>)}
                {c.error && <div className="form-error small">{c.error}</div>}
                <table className="plain-table">
                  <thead><tr><th style={{ width: 34 }}>#</th><th>Hàng hoá, dịch vụ trên hoá đơn</th><th style={{ width: 60 }}>ĐVT</th><th className="num" style={{ width: 80 }}>SL</th>
                    <th className="num" style={{ width: 110 }}>Đơn giá</th><th className="num" style={{ width: 120 }}>Thành tiền</th><th style={{ width: 60 }}>Thuế</th><th style={{ width: 320 }}>Mặt hàng trong phần mềm</th></tr></thead>
                  <tbody>{(c.lines ?? []).map((l) => (
                    <tr key={l.stt}>
                      <td>{l.stt}</td><td>{l.name}{l.code && <span className="muted small"> · {l.code}</span>}</td><td>{l.unit}</td>
                      <td className="num">{fmtMoney(l.quantity, 3).replace(/,000$/, '')}</td><td className="num">{fmtMoney(l.unit_price)}</td><td className="num">{fmtMoney(l.amount)}</td>
                      <td>{l.vat_rate === null ? 'KCT' : `${l.vat_rate}%`}</td>
                      <td>
                        <Combo value={c.map[l.stt] ?? null} options={itemOpts} placeholder={l.looks_service ? 'Chọn mặt hàng hoặc tạo dịch vụ' : 'Chọn mặt hàng'} dropdownWidth={380}
                          onChange={(v) => setMap(c, l.stt, v)} />
                        {l.matched_by && c.map[l.stt] === String(l.item_id) && <small className="muted">{BY[l.matched_by]}</small>}
                        {!c.done && !c.duplicate && needsLot(c, l) && (
                          <div className="lot-pick" style={{ marginTop: 4 }}>
                            <Combo value={c.lots[l.stt] ?? null} options={lotOpts(c, l)} allowClear showValue dropdownWidth={420} placeholder="Lô xuất: tự chọn (hạn dùng sớm trước)"
                              onChange={(v) => setCards((cs) => cs.map((x) => (x === c ? { ...x, lots: { ...x.lots, [l.stt]: v } } : x)))} />
                          </div>
                        )}
                        {!c.done && !c.duplicate && usesBin(c, l) && (
                          <FileBinPick bs={bs} date={c.invoice!.date} warehouseId={wh} itemId={itemOf(c, l)!.id} value={binOf(c, l)} need={binNeed(c, l)} inbound={false}
                            label={`Vị trí dòng ${l.stt}`} onChange={(v) => setCards((cs) => cs.map((x) => (x === c ? { ...x, bins: { ...x.bins, [l.stt]: v } } : x)))} />
                        )}
                        {!c.done && !c.duplicate && tracksSerial(c, l) && (
                          <button type="button" className={'link-btn small serial-btn ' + ((c.serials[l.stt] ?? []).length === l.quantity ? 'link' : 'text-err')}
                            title={(c.serials[l.stt] ?? []).join(', ') || 'Chưa chọn serial — ghi sổ cần đủ serial bằng số lượng'}
                            onClick={() => setSerialOf({ card: c, line: l })}>Serial {(c.serials[l.stt] ?? []).length}/{l.quantity}</button>
                        )}
                      </td>
                    </tr>
                  ))}</tbody>
                </table>
              </>
            )}
          </div>
        ))}
      </div>
      {serialOf && itemOf(serialOf.card, serialOf.line) && (
        <SerialPickDialog itemId={itemOf(serialOf.card, serialOf.line)!.id} itemLabel={`${itemOf(serialOf.card, serialOf.line)!.code} – ${itemOf(serialOf.card, serialOf.line)!.name}`}
          mode="out" warehouseId={wh} date={serialOf.card.invoice!.date?.slice(0, 10) ?? null} voucherId={null} partnerId={null} quantity={serialOf.line.quantity}
          value={serialOf.card.serials[serialOf.line.stt] ?? []} onClose={() => setSerialOf(null)}
          onOk={(s) => {
            setCards((cs) => cs.map((x) => (x === serialOf.card ? { ...x, serials: { ...x.serials, [serialOf.line.stt]: s } } : x)));
            setSerialOf(null);
          }} />
      )}
    </div>
  );
}
