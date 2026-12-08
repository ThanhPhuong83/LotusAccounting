import { useEffect, useRef, useState } from 'react';
import { AlertTriangle, CheckCircle2, FileCode2, FilePlus2, Trash2 } from 'lucide-react';
import { Combo, type ComboOption } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get, post, upload } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { openTradeVoucher } from '../trade/tradeTypes';

// ================================================================ Nhập hoá đơn mua vào từ tệp XML hoá đơn điện tử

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
type Map = { item_id: number | null; new_type: 'goods' | 'service'; expense_account: string };
type Card = { file: string; data: Parsed; maps: Record<number, Map>; done?: { voucher_id: number; voucher_no: string; warnings: string[] }; err?: string; busy?: boolean };

const MATCHED: Record<string, string> = { remembered: 'theo lần trước', code: 'theo mã hàng', name: 'theo tên hàng' };

export function PurchaseXmlScreen() {
  const [cards, setCards] = useState<Card[]>([]);
  const [items, setItems] = useState<ComboOption[]>([]);
  const [warehouses, setWarehouses] = useState<{ id: number; code: string; name: string }[]>([]);
  const [wh, setWh] = useState<number | null>(null);
  const [header, setHeader] = useState<'331' | '1111'>('331');
  const [postNow, setPostNow] = useState(true);
  const fileRef = useRef<HTMLInputElement>(null);
  const canPost = can('voucher.post');

  useEffect(() => {
    get<{ id: number; code: string; name: string; is_active: boolean }[]>('/items')
      .then((l) => setItems(l.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name }))), () => undefined);
    get<{ id: number; code: string; name: string }[]>('/warehouses').then((w) => { setWarehouses(w); setWh((cur) => cur ?? w[0]?.id ?? null); }, () => undefined);
  }, []);

  async function onFiles(files: FileList | null) {
    if (!files?.length) return;
    const added: Card[] = [];
    for (const f of Array.from(files)) {
      try {
        const data = await upload<Parsed>('/purchase-xml/parse', f);
        const maps: Record<number, Map> = {};
        for (const l of data.lines) maps[l.stt] = { item_id: l.item_id, new_type: l.suggest_type, expense_account: '6427' };
        added.push({ file: f.name, data, maps });
      } catch (e) {
        toast(`${f.name}: ${errorText(e)}`, 'error');
      }
    }
    setCards((c) => [...c, ...added]);
    if (fileRef.current) fileRef.current.value = '';
  }
  const update = (i: number, patch: Partial<Card>) => setCards((c) => c.map((x, k) => (k === i ? { ...x, ...patch } : x)));
  const setMap = (i: number, stt: number, patch: Partial<Map>) =>
    setCards((c) => c.map((x, k) => (k === i ? { ...x, maps: { ...x.maps, [stt]: { ...x.maps[stt], ...patch } } } : x)));

  async function create(i: number) {
    const c = cards[i];
    update(i, { busy: true, err: undefined });
    try {
      const r = await post<{ voucher_id: number; voucher_no: string; warnings: string[] }>('/purchase-xml/create', {
        xml: c.data.xml, warehouse_id: wh, header_account: header, post: postNow && canPost, description: null,
        lines: c.data.lines.map((l) => ({ stt: l.stt, item_id: c.maps[l.stt].item_id, new_type: c.maps[l.stt].new_type, expense_account: c.maps[l.stt].expense_account || null })),
      });
      update(i, { busy: false, done: r });
      toast(`Đã lập ${r.voucher_no}.`);
    } catch (e) {
      update(i, { busy: false, err: errorText(e) });
    }
  }
  async function createAll() {
    for (let i = 0; i < cards.length; i++) if (!cards[i].done && !cards[i].data.duplicate) await create(i);
  }
  const pending = cards.filter((c) => !c.done && !c.data.duplicate).length;

  return (
    <div className="split">
      <div className="toolbar">
        <input ref={fileRef} type="file" accept=".xml" multiple style={{ display: 'none' }} onChange={(e) => onFiles(e.target.files)} />
        <button className="btn btn-primary" disabled={!can('voucher.edit')} onClick={() => fileRef.current?.click()}><FileCode2 size={14} /> Chọn tệp XML hoá đơn</button>
        <span className="toolbar-sep" />
        <label className="tb-field">Kho nhập <select className="inp tb-select" value={wh ?? ''} onChange={(e) => setWh(e.target.value ? Number(e.target.value) : null)}>
          {warehouses.map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}
        </select></label>
        <label className="tb-field">Thanh toán <select className="inp tb-select" value={header} onChange={(e) => setHeader(e.target.value as '331' | '1111')}>
          <option value="331">Ghi công nợ (331)</option><option value="1111">Tiền mặt (1111)</option>
        </select></label>
        <label className="tb-field"><input type="checkbox" checked={postNow && canPost} disabled={!canPost} onChange={(e) => setPostNow(e.target.checked)} /> Ghi sổ ngay</label>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!pending} onClick={createAll}><FilePlus2 size={14} /> Lập tất cả ({pending})</button>
        <button className="btn" disabled={!cards.length} onClick={() => setCards([])}><Trash2 size={14} /> Xoá danh sách</button>
      </div>
      <div className="split-fill page-pad" style={{ overflow: 'auto', display: 'flex', flexDirection: 'column', gap: 12 }}>
        {!cards.length && (
          <div className="muted pad" style={{ maxWidth: 820 }}>
            Chọn một hoặc nhiều tệp XML hoá đơn điện tử nhà cung cấp gửi (tải từ email hoặc cổng tra cứu hoá đơn). Phần mềm đọc người bán, số hoá đơn, từng dòng hàng, thuế suất,
            tự nhận nhà cung cấp theo mã số thuế (chưa có thì tạo mới), ghép mặt hàng theo lần nhập trước / mã hàng / tên hàng, báo hoá đơn đã nhập, rồi lập hoá đơn mua.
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
                  <button className="btn btn-primary btn-sm" disabled={c.busy || !!c.data.duplicate || !can('voucher.edit')} onClick={() => create(i)}>
                    <FilePlus2 size={13} /> Lập hoá đơn mua</button>
                )}
              </div>
              {[...c.data.warnings, ...(c.done?.warnings.filter((w) => !c.data.warnings.includes(w)) ?? [])].map((w) => (
                <div key={w} className={'check-strip ' + (w.startsWith('Hoá đơn này đã nhập') || w.startsWith('Mã số thuế người mua') ? 'err' : 'warn')}><AlertTriangle size={14} /> {w}</div>
              ))}
              {c.err && <div className="check-strip err"><AlertTriangle size={14} /> {c.err}</div>}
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
                            placeholder="(tạo mặt hàng mới)" onChange={(v) => setMap(i, l.stt, { item_id: v ? Number(v) : null })} />
                          {l.matched_by && m.item_id === l.item_id && <div className="muted small">ghép {MATCHED[l.matched_by]}</div>}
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
    </div>
  );
}
