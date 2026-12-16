import { useEffect, useState } from 'react';
import { AlertTriangle, CalendarClock, FilePlus2, Mail, Phone, Sparkles } from 'lucide-react';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { get } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { openDoc } from './agentLinks';
import type { AgentItem } from './AgentScreen';

// Phần riêng của từng agent: ô cấu hình, nội dung và nút duyệt của từng loại việc.

/** Loại việc duyệt được bằng một nút, không cần nhập gì thêm: nhãn nút. Đều cần quyền ghi sổ chứng từ. */
export const APPROVE: Record<string, string> = { review: 'Ghi sổ', taxfile: 'Lập tờ khai nháp', taxrefresh: 'Cập nhật số liệu tờ khai', taxamend: 'Lập tờ khai bổ sung', settle: 'Đối trừ lại' };

type Config = Record<string, unknown>;
type Wh = { id: number; code: string; name: string; is_active: boolean; is_subcontract?: boolean };

function useWarehouses() {
  const [list, setList] = useState<Wh[]>([]);
  useEffect(() => { get<Wh[]>('/warehouses').then((l) => setList(l.filter((w) => w.is_active)), () => undefined); }, []);
  return list;
}

// ================================================================ Cấu hình

export function AgentConfigFields({ code, mode, config, onChange }: { code: string; mode: string; config: Config; onChange: (c: Config) => void }) {
  if (code === 'invoice-post') return <InvoicePostConfig mode={mode} config={config} onChange={onChange} />;
  if (code === 'close-review') return <CloseConfig config={config} onChange={onChange} />;
  if (code === 'cash-watch') return <CashConfig config={config} onChange={onChange} />;
  if (code === 'stock-watch') return <StockConfig config={config} onChange={onChange} />;
  if (code === 'tax-review') return <TaxConfig config={config} onChange={onChange} />;
  if (code === 'debt-collect') return <DebtConfig config={config} onChange={onChange} />;
  if (code === 'bank-match') return <BankConfig mode={mode} config={config} onChange={onChange} />;
  return null;
}

function InvoicePostConfig({ mode, config, onChange }: { mode: string; config: Config; onChange: (c: Config) => void }) {
  const whs = useWarehouses();
  const set = (p: Config) => onChange({ ...config, ...p });
  return (
    <>
      <label className="fld"><span>Xét hoá đơn từ ngày</span><DateInput value={(config.since as string | null)?.slice(0, 10) ?? null} onChange={(v) => set({ since: v })} /></label>
      <label className="fld"><span>Kho nhập mặc định</span><select className="inp" value={(config.warehouse_id as number | null) ?? ''} onChange={(e) => set({ warehouse_id: e.target.value ? Number(e.target.value) : null })}>
        <option value="">{whs.length === 1 ? `${whs[0].code} — ${whs[0].name}` : 'Hỏi từng hoá đơn'}</option>{whs.length > 1 && whs.map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}</select></label>
      <label className="fld"><span>Nhà cung cấp chưa có</span><select className="inp" value={(config.new_supplier as string) ?? 'ask'} onChange={(e) => set({ new_supplier: e.target.value })}>
        <option value="ask">Hỏi trước khi thêm</option><option value="create">Tự thêm vào danh mục</option></select></label>
      <label className="fld fld-check span3"><input type="checkbox" checked={!!config.use_ai} data-testid="agent-use-ai" onChange={(e) => set({ use_ai: e.target.checked })} />
        Dùng AI gợi ý mã hàng, tài khoản chi phí cho dòng chưa có mã (gửi tên hàng, tên người bán tới nhà cung cấp AI của đơn vị)</label>
      {mode === 'auto' && <>
        <label className="fld"><span>Tự ghi sổ tối đa mỗi hoá đơn</span><MoneyInput value={(config.max_amount as number) ?? 5_000_000} onChange={(v) => set({ max_amount: v ?? 0 })} /></label>
        <label className="fld"><span>Người bán đã có ít nhất (hoá đơn)</span><input className="inp" type="number" min={1} max={100} value={(config.min_history as number) ?? 3} onChange={(e) => set({ min_history: Number(e.target.value) })} /></label>
        <label className="fld fld-check"><input type="checkbox" checked={config.require_order !== false} onChange={(e) => set({ require_order: e.target.checked })} /> Hàng hoá phải khớp đơn mua</label>
        <p className="muted small" style={{ gridColumn: '1 / -1', margin: 0 }}>Ngoài các điều kiện trên, hoá đơn phải có chữ ký số đúng người bán, không có cảnh báo nào và mọi dòng đã ghép mã theo lần trước hoặc theo mã hàng. Thiếu một điều kiện thì chỉ lập nháp.</p></>}
    </>
  );
}

function BankConfig({ mode, config, onChange }: { mode: string; config: Config; onChange: (c: Config) => void }) {
  const set = (p: Config) => onChange({ ...config, ...p });
  return (
    <>
      <label className="fld"><span>Xét sao kê trong (ngày gần đây)</span><input className="inp" type="number" min={1} max={400} value={(config.days as number) ?? 90} onChange={(e) => set({ days: Number(e.target.value) })} /></label>
      {mode === 'auto' && <label className="fld"><span>Tự ghi sổ tối đa mỗi dòng</span><MoneyInput value={(config.max_amount as number) ?? 20_000_000} onChange={(v) => set({ max_amount: v ?? 0 })} /></label>}
      <label className="fld fld-check span3"><input type="checkbox" checked={!!config.use_ai} onChange={(e) => set({ use_ai: e.target.checked })} />
        Dùng AI gợi ý tài khoản cho dòng chưa tìm được căn cứ (gửi diễn giải sao kê tới nhà cung cấp AI của đơn vị)</label>
      {mode === 'auto' && <p className="muted small" style={{ gridColumn: '1 / -1', margin: 0 }}>Chỉ tự ghi sổ dòng đủ căn cứ: đúng hoá đơn và đúng số tiền, phí ngân hàng đến 1.000.000, hoặc giống từ 2 lần trước. Dòng do AI gợi ý luôn chờ người duyệt.</p>}
    </>
  );
}

function CloseConfig({ config, onChange }: { config: Config; onChange: (c: Config) => void }) {
  const set = (p: Config) => onChange({ ...config, ...p });
  return (
    <>
      <label className="fld"><span>Soát tháng này từ ngày (0: không soát)</span><input className="inp" type="number" min={0} max={31} value={(config.current_from_day as number) ?? 25} onChange={(e) => set({ current_from_day: Number(e.target.value) })} /></label>
      <label className="fld"><span>Biến động đáng xem từ</span><MoneyInput value={(config.min_change as number) ?? 10_000_000} onChange={(v) => set({ min_change: v ?? 0 })} /></label>
      <label className="fld"><span>và từ (% so với bình quân)</span><input className="inp" type="number" min={5} max={1000} value={(config.min_percent as number) ?? 30} onChange={(e) => set({ min_percent: Number(e.target.value) })} /></label>
      <label className="fld fld-check span3"><input type="checkbox" checked={!!config.use_ai} onChange={(e) => set({ use_ai: e.target.checked })} />
        Dùng AI giải thích biến động (gửi số liệu tài khoản, diễn giải chứng từ lớn nhất tới nhà cung cấp AI của đơn vị)</label>
    </>
  );
}

function CashConfig({ config, onChange }: { config: Config; onChange: (c: Config) => void }) {
  const set = (p: Config) => onChange({ ...config, ...p });
  return (
    <>
      <label className="fld"><span>Tồn quỹ tối thiểu muốn giữ</span><MoneyInput value={(config.min_balance as number) ?? 0} onChange={(v) => set({ min_balance: v ?? 0 })} /></label>
      <label className="fld"><span>Xem trước (ngày)</span><input className="inp" type="number" min={7} max={120} value={(config.days as number) ?? 30} onChange={(e) => set({ days: Number(e.target.value) })} /></label>
      <label className="fld"><span>Kế hoạch trả nợ, nhắc nợ vay trước (ngày)</span><input className="inp" type="number" min={1} max={30} value={(config.pay_days as number) ?? 7} onChange={(e) => set({ pay_days: Number(e.target.value) })} /></label>
    </>
  );
}

function StockConfig({ config, onChange }: { config: Config; onChange: (c: Config) => void }) {
  const set = (p: Config) => onChange({ ...config, ...p });
  return (
    <>
      <label className="fld"><span>Báo hàng không xuất từ (ngày)</span><input className="inp" type="number" min={30} max={1000} value={(config.slow_days as number) ?? 90} onChange={(e) => set({ slow_days: Number(e.target.value) })} /></label>
      <label className="fld"><span>Hàng chưa khai tồn tối thiểu: báo khi chỉ đủ dùng (ngày)</span><input className="inp" type="number" min={1} max={180} value={(config.cover_days as number) ?? 14} onChange={(e) => set({ cover_days: Number(e.target.value) })} /></label>
    </>
  );
}

function TaxConfig({ config, onChange }: { config: Config; onChange: (c: Config) => void }) {
  const set = (p: Config) => onChange({ ...config, ...p });
  return (
    <>
      <label className="fld"><span>Nhắc trước hạn (ngày)</span><input className="inp" type="number" min={3} max={30} value={(config.warn_days as number) ?? 7} onChange={(e) => set({ warn_days: Number(e.target.value) })} /></label>
      <label className="fld"><span>So lại tờ khai đã nộp (tháng gần đây)</span><input className="inp" type="number" min={3} max={60} value={(config.look_back_months as number) ?? 12} onChange={(e) => set({ look_back_months: Number(e.target.value) })} /></label>
    </>
  );
}

function DebtConfig({ config, onChange }: { config: Config; onChange: (c: Config) => void }) {
  const set = (p: Config) => onChange({ ...config, ...p });
  return (
    <>
      <label className="fld"><span>Nhắc khi quá hạn từ (ngày)</span><input className="inp" type="number" min={1} max={365} value={(config.min_days as number) ?? 1} onChange={(e) => set({ min_days: Number(e.target.value) })} /></label>
      <label className="fld"><span>Số quá hạn tối thiểu</span><MoneyInput value={(config.min_amount as number) ?? 100_000} onChange={(v) => set({ min_amount: v ?? 0 })} /></label>
      <label className="fld"><span>Nhắc lại sau (ngày)</span><input className="inp" type="number" min={1} max={90} value={(config.remind_days as number) ?? 7} onChange={(e) => set({ remind_days: Number(e.target.value) })} /></label>
      <label className="fld fld-check span3"><input type="checkbox" checked={!!config.use_ai} onChange={(e) => set({ use_ai: e.target.checked })} />
        Dùng AI viết lời nhắn trong thư (gửi tên khách, số quá hạn tới nhà cung cấp AI của đơn vị)</label>
    </>
  );
}

// ================================================================ Nội dung từng việc

export function AgentItemBody({ item, busy, onApprove }: { item: AgentItem; busy: boolean; onApprove: (input: unknown) => void }) {
  if (item.kind === 'mail') {
    const links = (item.payload.links as string[] | undefined) ?? [];
    return links.length === 0 ? null : (
      <div className="small">Đường dẫn trong thư (kiểm tra người gửi trước khi mở): {links.map((u) => <div key={u} className="agent-link"><a href={u} target="_blank" rel="noopener noreferrer nofollow">{u}</a></div>)}</div>
    );
  }
  if (['check', 'bills', 'taxcheck', 'taxamend', 'stock'].includes(item.kind)) return <DocList docs={item.payload.docs as DocRef[] | undefined} />;
  if (item.kind === 'cash') return <>{((item.payload.groups as { title: string; docs: DocRef[] }[] | undefined) ?? []).filter((g) => g.docs.length > 0).map((g) => (
    <div key={g.title}><div className="small" style={{ marginTop: 6 }}><b>{g.title}</b></div><DocList docs={g.docs} /></div>))}</>;
  if (item.kind === 'change') return <Changes rows={item.payload.rows as ChangeRow[]} />;
  if (item.kind === 'reorder' && item.status === 'open') return <Reorder key={item.updated_at} item={item} busy={busy} onApprove={onApprove} />;
  if (item.kind === 'transfer' && item.status === 'open') return <TransferLines key={item.updated_at} item={item} busy={busy} onApprove={onApprove} />;
  if (item.kind === 'debt' && item.status === 'open') return <DebtItem key={item.updated_at} item={item} busy={busy} onApprove={onApprove} />;
  if (item.kind === 'bank' && item.status === 'open') return <BankLines key={item.updated_at} item={item} busy={busy} onApprove={onApprove} />;
  if (item.kind === 'post' && item.status === 'open') return <InvoicePost key={item.updated_at} item={item} busy={busy} onApprove={onApprove} />;
  return null;
}

type PostLine = { stt: number; name: string; unit: string | null; quantity: number; unit_price: number; amount: number; vat_rate: number | null; item_id: number | null; item_code: string | null; item_name: string | null;
  service: boolean; order_no: string | null; ai_item_id: number | null; ai_item: string | null; ai_new: 'goods' | 'service' | null; ai_account: string | null; ai_reason: string | null; ask_unit?: string | null; warehouse_id?: number | null; warehouse_code?: string | null };
type Pick = { item_id: number | null; new_type: 'goods' | 'service' | null; expense_account: string };

/** Hoá đơn mua chờ duyệt: xem cách ghép từng dòng, bổ sung dòng chưa có mã rồi lập nháp hoặc ghi sổ. Gợi ý của AI phải bấm Dùng mới có hiệu lực. */
function InvoicePost({ item, busy, onApprove }: { item: AgentItem; busy: boolean; onApprove: (input: unknown) => void }) {
  const p = item.payload as unknown as { lines: PostLine[]; warehouse_id: number | null; net: number; vat: number };
  const open = p.lines.filter((l) => !l.item_id);
  const [show, setShow] = useState((open.length > 0 && open.length <= 5) || p.lines.some((l) => l.ask_unit));
  const [items, setItems] = useState<ComboOption[]>([]);
  const [pick, setPick] = useState<Record<number, Pick>>({});
  const [wh, setWh] = useState<number | null>(p.warehouse_id);
  // Đơn vị trên hoá đơn chưa khai hệ số so với đơn vị kho.
  const units = p.lines.filter((l) => l.item_id && l.ask_unit);
  const [factor, setFactor] = useState<Record<number, number | null>>({});
  const whs = useWarehouses();
  useEffect(() => {
    if (!show || open.length === 0) return;
    get<{ id: number; code: string; name: string; is_active: boolean }[]>('/items').then((l) => setItems(l.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name }))), () => undefined);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [show]);
  const set = (stt: number, v: Partial<Pick>) => setPick((x) => ({ ...x, [stt]: { ...(x[stt] ?? { item_id: null, new_type: null, expense_account: '' }), ...v } }));
  const left = open.filter((l) => !pick[l.stt]?.item_id && !pick[l.stt]?.new_type).length;
  const goods = p.lines.some((l) => (l.item_id ? !l.service && !l.warehouse_id : pick[l.stt]?.new_type ? pick[l.stt].new_type === 'goods' : !!pick[l.stt]?.item_id));
  const send = (post: boolean) => onApprove({ post, warehouse_id: wh, lines: [...units.map((l) => ({ stt: l.stt, item_id: l.item_id, new_type: null, expense_account: null, unit_factor: factor[l.stt] ?? null })), ...open.map((l) => ({ stt: l.stt, item_id: pick[l.stt]?.item_id ?? null, new_type: pick[l.stt]?.item_id ? null : pick[l.stt]?.new_type ?? null,
    expense_account: pick[l.stt]?.new_type === 'service' ? pick[l.stt].expense_account || null : null }))] });
  return (
    <div className="agent-post">
      {!show ? <button type="button" className="link-btn" onClick={() => setShow(true)}>Xem {p.lines.length} dòng hàng</button> : (
        <table className="mini-table">
          <thead><tr><th>Tên trên hoá đơn</th><th className="num">SL</th><th className="num">Đơn giá</th><th className="num">Thành tiền</th><th className="num">Thuế</th><th style={{ width: 430 }}>Ghi vào</th></tr></thead>
          <tbody>{p.lines.map((l) => (
            <tr key={l.stt}>
              <td>{l.name}</td><td className="num">{fmtMoney(l.quantity, 3)}</td><td className="num">{fmtMoney(l.unit_price, 2)}</td><td className="num">{fmtMoney(l.amount)}</td><td className="num">{l.vat_rate === null ? '' : `${l.vat_rate}%`}</td>
              <td>{l.item_id ? <>{l.item_code} — {l.item_name}{l.order_no && <span className="muted small"> · đơn mua {l.order_no}{l.warehouse_code ? `, kho ${l.warehouse_code}` : ''}</span>}
                {l.ask_unit && <div className="agent-pick-row small text-warn" title="Cùng một đơn vị thì nhập 1. Phần mềm nhớ cho lần sau.">1 {l.unit} = <span style={{ width: 90 }}><MoneyInput value={factor[l.stt] ?? null} decimals={6} onChange={(v) => setFactor((x) => ({ ...x, [l.stt]: v }))} /></span> {l.ask_unit}</div>}</> : (
                <div className="agent-pick">
                  <div className="agent-pick-row">
                    <span style={{ width: 210 }}><Combo value={pick[l.stt]?.item_id ? String(pick[l.stt].item_id) : null} options={items} dropdownWidth={380} placeholder="Chọn mã hàng có sẵn" onChange={(v) => set(l.stt, { item_id: v ? Number(v) : null, new_type: null })} /></span>
                    <select className="inp" aria-label={`Cách xử lý dòng ${l.stt}`} value={pick[l.stt]?.new_type ?? ''} onChange={(e) => set(l.stt, { item_id: null, new_type: (e.target.value || null) as Pick['new_type'], expense_account: pick[l.stt]?.expense_account || l.ai_account || '6427' })}>
                      <option value="">Chưa chọn</option><option value="goods">Tạo hàng hoá mới</option><option value="service">Tạo dịch vụ mới</option></select>
                    {pick[l.stt]?.new_type === 'service' && <input className="inp" style={{ width: 80 }} aria-label={`Tài khoản chi phí dòng ${l.stt}`} value={pick[l.stt].expense_account} onChange={(e) => set(l.stt, { expense_account: e.target.value })} />}
                  </div>
                  {(l.ai_item || l.ai_new) && <div className="small"><Sparkles size={12} /> AI gợi ý: {l.ai_item ?? (l.ai_new === 'service' ? `dịch vụ, tài khoản ${l.ai_account ?? 'chưa rõ'}` : 'hàng hoá mới')} ({l.ai_reason}){' '}
                    <button type="button" className="btn btn-sm" onClick={() => (l.ai_item_id ? set(l.stt, { item_id: l.ai_item_id, new_type: null }) : set(l.stt, { item_id: null, new_type: l.ai_new, expense_account: l.ai_account ?? '' }))}>Dùng</button></div>}
                </div>)}</td>
            </tr>))}</tbody>
        </table>)}
      <div className="agent-acts">
        {goods && whs.length > 1 && <select className="inp" style={{ width: 220 }} aria-label="Kho nhập" value={wh ?? ''} onChange={(e) => setWh(e.target.value ? Number(e.target.value) : null)}><option value="">Chọn kho nhập</option>{whs.map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}</select>}
        <button className="btn btn-sm" disabled={busy || left > 0} onClick={() => send(false)}><FilePlus2 size={13} /> Lập nháp</button>
        {can('voucher.post') && <button className="btn btn-sm btn-primary" disabled={busy || left > 0 || units.some((l) => !factor[l.stt])} title={units.some((l) => !factor[l.stt]) ? 'Nhập hệ số quy đổi trước khi ghi sổ' : undefined} onClick={() => send(true)}>Lập và ghi sổ</button>}
        {left > 0 && <span className="muted small"><AlertTriangle size={12} /> Còn {left} dòng chưa chọn mã</span>}
      </div>
    </div>
  );
}

type BankLine = { line_id: number; date: string; description: string | null; counterparty: string | null; amount: number; account: string | null; partner_id: number | null; partner_name: string | null; reason: string;
  sure: boolean; manual: boolean; docs: unknown[]; ai: boolean };

/** Dòng sao kê chưa có chứng từ: dòng đủ căn cứ chọn sẵn, dòng khác người dùng soát tài khoản, đối tượng rồi chọn. Lập là ghi sổ ngay. */
function BankLines({ item, busy, onApprove }: { item: AgentItem; busy: boolean; onApprove: (input: unknown) => void }) {
  const lines = item.payload.lines as BankLine[];
  const [on, setOn] = useState<Set<number>>(() => new Set(lines.filter((l) => l.sure).map((l) => l.line_id)));
  const [edit, setEdit] = useState<Record<number, { account: string; partner_id: number | null }>>(() => Object.fromEntries(lines.map((l) => [l.line_id, { account: l.account ?? '', partner_id: l.partner_id }])));
  const [partners, setPartners] = useState<ComboOption[]>([]);
  const [all, setAll] = useState(lines.length <= 15);
  useEffect(() => { get<{ id: number; code: string; name: string; is_active: boolean }[]>('/partners').then((l) => setPartners(l.filter((x) => x.is_active).map((x) => ({ value: String(x.id), code: x.code, label: x.name }))), () => undefined); }, []);
  const toggle = (id: number) => setOn((s) => { const n = new Set(s); if (!n.delete(id)) n.add(id); return n; });
  const set = (id: number, v: Partial<{ account: string; partner_id: number | null }>) => { setEdit((x) => ({ ...x, [id]: { ...x[id], ...v } })); setOn((s) => new Set(s).add(id)); };
  const chosen = lines.filter((l) => on.has(l.line_id) && !l.manual);
  const bad = chosen.filter((l) => !edit[l.line_id].account.trim()).length;
  const sum = (sign: number) => chosen.filter((l) => Math.sign(l.amount) === sign).reduce((a, l) => a + Math.abs(l.amount), 0);
  return (
    <div className="agent-post">
      <table className="mini-table">
        <thead><tr><th style={{ width: 28 }} /><th style={{ width: 84 }}>Ngày</th><th>Diễn giải</th><th className="num" style={{ width: 116 }}>Tiền vào</th><th className="num" style={{ width: 116 }}>Tiền ra</th><th style={{ width: 84 }}>TK đối ứng</th><th style={{ width: 220 }}>Đối tượng</th></tr></thead>
        <tbody>{(all ? lines : lines.slice(0, 15)).map((l) => (
          <tr key={l.line_id}>
            <td>{!l.manual && <input type="checkbox" checked={on.has(l.line_id)} aria-label={`Chọn dòng ${l.description ?? ''}`} onChange={() => toggle(l.line_id)} />}</td>
            <td>{fmtDate(l.date)}</td>
            <td>{l.description}{l.counterparty && <span className="muted"> · {l.counterparty}</span>}
              <div className={'small ' + (l.manual ? 'text-warn' : l.sure ? 'text-ok' : 'muted')}>{l.ai && <Sparkles size={12} />} {l.reason}</div></td>
            <td className="num">{l.amount > 0 ? fmtMoney(l.amount) : ''}</td><td className="num">{l.amount < 0 ? fmtMoney(-l.amount) : ''}</td>
            <td>{!l.manual && <input className="inp" aria-label={`Tài khoản đối ứng ${l.description ?? ''}`} value={edit[l.line_id].account} onChange={(e) => set(l.line_id, { account: e.target.value })} />}</td>
            <td>{!l.manual && <Combo value={edit[l.line_id].partner_id ? String(edit[l.line_id].partner_id) : null} options={partners} dropdownWidth={380} placeholder={l.partner_name ?? ''} onChange={(v) => set(l.line_id, { partner_id: v ? Number(v) : null })} />}</td>
          </tr>))}</tbody>
      </table>
      <div className="agent-acts">
        {!all && <button type="button" className="link-btn" onClick={() => setAll(true)}>Xem cả {lines.length} dòng</button>}
        <button className="btn btn-sm btn-primary" disabled={busy || chosen.length === 0 || bad > 0 || !can('voucher.post')} title={can('voucher.post') ? '' : 'Cần quyền ghi sổ chứng từ'}
          onClick={() => onApprove({ lines: chosen.map((l) => ({ line_id: l.line_id, account: edit[l.line_id].account.trim(), partner_id: edit[l.line_id].partner_id })) })}>Lập và ghi sổ {chosen.length} dòng</button>
        {chosen.length > 0 && <span className="muted small">Vào {fmtMoney(sum(1))}, ra {fmtMoney(sum(-1))}</span>}
        {bad > 0 && <span className="text-err small">{bad} dòng chưa có tài khoản</span>}
      </div>
    </div>
  );
}

type ReLine = { item_id: number; code: string; name: string; unit: string | null; on_hand: number; on_order: number; reserved: number; pending: number; min: number; cover: number | null; lead_days: number; quantity: number; unit_price: number | null };

/** Mặt hàng cần đặt của một nhà cung cấp: sửa số lượng, giá, ngày giao rồi lập một đơn mua nháp. */
function Reorder({ item, busy, onApprove }: { item: AgentItem; busy: boolean; onApprove: (input: unknown) => void }) {
  const p = item.payload as unknown as { lines: ReLine[]; delivery_date: string };
  const [rows, setRows] = useState(() => p.lines.map((l) => ({ ...l, on: true, qty: Number(l.quantity) as number | null, price: l.unit_price === null ? null : Number(l.unit_price) })));
  const [date, setDate] = useState<string | null>(p.delivery_date.slice(0, 10));
  const whs = useWarehouses().filter((w) => !w.is_subcontract);
  const [wh, setWh] = useState<number | null>(null);
  const set = (id: number, v: Partial<(typeof rows)[number]>) => setRows((x) => x.map((r) => (r.item_id === id ? { ...r, ...v } : r)));
  const chosen = rows.filter((r) => r.on && (r.qty ?? 0) > 0);
  return (
    <div className="agent-post">
      <table className="mini-table">
        <thead><tr><th style={{ width: 28 }} /><th>Mặt hàng</th><th className="num">Tồn</th><th className="num">Sắp về</th><th className="num">Đã nhận đặt</th><th className="num">Tối thiểu</th><th className="num">Đủ dùng (ngày)</th>
          <th className="num" style={{ width: 110 }}>Số lượng đặt</th><th className="num" style={{ width: 120 }}>Đơn giá</th><th className="num" style={{ width: 110 }}>Thành tiền</th></tr></thead>
        <tbody>{rows.map((r) => (
          <tr key={r.item_id}>
            <td><input type="checkbox" checked={r.on} aria-label={`Chọn ${r.code}`} onChange={(e) => set(r.item_id, { on: e.target.checked })} /></td>
            <td>{r.code} — {r.name} <span className="muted">({r.unit})</span>{r.pending > 0 && <div className="small text-warn">Đơn nháp, đề nghị mua đang có {fmtMoney(r.pending, 3)}, đã trừ</div>}</td>
            <td className="num">{fmtMoney(r.on_hand, 3)}</td><td className="num">{fmtMoney(r.on_order, 3)}</td><td className="num">{fmtMoney(r.reserved, 3)}</td><td className="num">{fmtMoney(r.min, 3)}</td>
            <td className={'num' + (r.cover !== null && r.cover < r.lead_days ? ' text-err' : '')} title={r.lead_days ? `Thời gian mua hàng ${r.lead_days} ngày` : undefined}>{r.cover ?? ''}</td>
            <td><MoneyInput value={r.qty} decimals={3} onChange={(v) => set(r.item_id, { qty: v })} /></td><td><MoneyInput value={r.price} decimals={2} onChange={(v) => set(r.item_id, { price: v })} /></td>
            <td className="num">{fmtMoney((r.qty ?? 0) * (r.price ?? 0))}</td>
          </tr>))}</tbody>
      </table>
      <div className="agent-acts">
        <span className="small">Ngày giao</span><span style={{ width: 130 }}><DateInput value={date} onChange={setDate} /></span>
        {whs.length > 1 && <select className="inp" style={{ width: 200 }} aria-label="Kho nhận" value={wh ?? ''} onChange={(e) => setWh(e.target.value ? Number(e.target.value) : null)}><option value="">Kho nhận: chưa chọn</option>{whs.map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}</select>}
        <button className="btn btn-sm btn-primary" disabled={busy || chosen.length === 0 || !can('voucher.edit')} title={can('voucher.edit') ? '' : 'Cần quyền lập chứng từ'}
          onClick={() => onApprove({ delivery_date: date, warehouse_id: wh, lines: chosen.map((r) => ({ item_id: r.item_id, quantity: r.qty, unit_price: r.price })) })}><FilePlus2 size={13} /> Lập đơn mua nháp {chosen.length} mặt hàng</button>
        <span className="muted small">{fmtMoney(chosen.reduce((s, r) => s + (r.qty ?? 0) * (r.price ?? 0), 0))} chưa thuế</span>
      </div>
    </div>
  );
}

type MoveLine = { item_id: number; code: string; name: string; unit: string | null; by_lot: boolean; have: number; reserved: number; min: number; max: number; from_id: number | null; from_code: string | null; quantity: number };

/** Kho dưới mức tối thiểu, hoặc không đủ giao đơn bán: chọn mặt hàng lấy từ kho còn thừa rồi lập một phiếu chuyển kho nháp. */
function TransferLines({ item, busy, onApprove }: { item: AgentItem; busy: boolean; onApprove: (input: unknown) => void }) {
  const [rows, setRows] = useState(() => (item.payload.lines as MoveLine[]).map((l, k) => ({ ...l, k, on: l.from_id !== null && !l.by_lot, qty: Number(l.quantity) as number | null })));
  const set = (k: number, v: Partial<(typeof rows)[number]>) => setRows((x) => x.map((r) => (r.k === k ? { ...r, ...v } : r)));
  const chosen = rows.filter((r) => r.on && (r.qty ?? 0) > 0);
  return (
    <div className="agent-post">
      <table className="mini-table">
        <thead><tr><th style={{ width: 28 }} /><th>Mặt hàng</th><th className="num" title="Tồn, cộng hàng sắp về kho, trừ phần khách đặt">Khả dụng</th><th className="num">Khách đặt</th><th className="num">Tối thiểu</th><th className="num">Tối đa</th><th style={{ width: 200 }}>Lấy từ kho</th><th className="num" style={{ width: 120 }}>Số lượng</th></tr></thead>
        <tbody>{rows.map((r) => (
          <tr key={r.k}>
            <td>{r.from_id !== null && !r.by_lot && <input type="checkbox" checked={r.on} aria-label={`Chọn ${r.code} từ ${r.from_code}`} onChange={(e) => set(r.k, { on: e.target.checked })} />}</td>
            <td>{r.code} — {r.name} <span className="muted">({r.unit})</span></td>
            <td className={'num' + (r.have <= 0 ? ' text-err' : '')}>{fmtMoney(r.have, 3)}</td><td className="num">{r.reserved ? fmtMoney(r.reserved, 3) : ''}</td><td className="num">{fmtMoney(r.min, 3)}</td><td className="num">{r.max ? fmtMoney(r.max, 3) : ''}</td>
            <td>{r.from_id === null ? <span className="text-warn">Không kho nào thừa, đặt mua</span> : <>{r.from_code}{r.by_lot && <span className="text-warn small"> · theo lô, lập ở màn Chuyển kho</span>}</>}</td>
            <td>{r.from_id !== null && !r.by_lot ? <MoneyInput value={r.qty} decimals={3} onChange={(v) => set(r.k, { qty: v })} /> : <div className="num">{fmtMoney(r.quantity, 3)}</div>}</td>
          </tr>))}</tbody>
      </table>
      {rows.some((r) => r.from_id !== null && !r.by_lot) && (
        <div className="agent-acts">
          <button className="btn btn-sm btn-primary" disabled={busy || chosen.length === 0 || !can('voucher.edit')} title={can('voucher.edit') ? '' : 'Cần quyền lập chứng từ'}
            onClick={() => onApprove({ lines: chosen.map((r) => ({ item_id: r.item_id, from_id: r.from_id, quantity: r.qty })) })}><FilePlus2 size={13} /> Lập phiếu chuyển kho nháp {chosen.length} dòng</button>
        </div>)}
    </div>
  );
}

type Debt = { partner_id: number; email: string | null; phone: string | null; next: 'resolve' | 'call' | 'email'; note: string; note_ai: boolean; docs: { no: string; invoice: string | null; due: string; days: number; remaining: number }[] };

/** Khách có khoản quá hạn: xem khoản nợ, rồi gửi thư (sửa lời nhắn được), ghi lời hẹn trả, hoặc tạo việc gọi điện. */
function DebtItem({ item, busy, onApprove }: { item: AgentItem; busy: boolean; onApprove: (input: unknown) => void }) {
  const p = item.payload as unknown as Debt;
  const [act, setAct] = useState<'' | 'send' | 'promise' | 'call'>('');
  const [to, setTo] = useState(p.email ?? '');
  const [note, setNote] = useState(p.note);
  const [attach, setAttach] = useState(true);
  const [date, setDate] = useState<string | null>(isoToday());
  const [amount, setAmount] = useState<number | null>(item.amount);
  const [memo, setMemo] = useState('');
  const [preview, setPreview] = useState<{ subject: string; html: string } | null>(null);
  const pick = (a: 'send' | 'promise' | 'call') => {
    setAct(act === a ? '' : a);
    if (a === 'send' && !preview) get<{ subject: string; html: string }>('/debt-reminders/preview', { partnerId: p.partner_id }).then(setPreview, () => undefined);
  };
  const cls = (a: string) => 'btn btn-sm' + ((act || { email: 'send', call: 'call', resolve: '' }[p.next]) === a ? ' btn-primary' : '');
  return (
    <div className="agent-post">
      <details><summary className="small">{p.docs.length} khoản quá hạn{p.phone ? ` · Điện thoại ${p.phone}` : ''}{p.email ? ` · ${p.email}` : ''}</summary>
        <table className="mini-table" style={{ maxWidth: 640 }}><thead><tr><th>Chứng từ</th><th>Hoá đơn</th><th>Hạn trả</th><th className="num">Quá hạn (ngày)</th><th className="num">Còn nợ</th></tr></thead>
          <tbody>{p.docs.map((d) => <tr key={d.no + d.due}><td>{d.no}</td><td>{d.invoice}</td><td>{fmtDate(d.due)}</td><td className="num">{d.days}</td><td className="num">{fmtMoney(d.remaining)}</td></tr>)}</tbody></table></details>
      <div className="agent-acts">
        <button className={cls('send')} disabled={busy || !can('voucher.post')} title={can('voucher.post') ? '' : 'Cần quyền ghi sổ chứng từ'} onClick={() => pick('send')}><Mail size={13} /> Gửi thư nhắc</button>
        <button className={cls('call')} disabled={busy || !can('crm.edit')} title={can('crm.edit') ? '' : 'Cần quyền sửa CRM'} onClick={() => pick('call')}><Phone size={13} /> Tạo việc gọi điện</button>
        <button className={cls('promise')} disabled={busy || !can('voucher.edit')} onClick={() => pick('promise')}><CalendarClock size={13} /> Ghi lời hẹn trả</button>
      </div>
      {act === 'send' && (
        <div className="agent-form">
          <label className="fld"><span>Gửi tới</span><input className="inp" value={to} onChange={(e) => setTo(e.target.value)} /></label>
          <label className="fld"><span>Lời nhắn (đặt sau câu chào){p.note_ai && note === p.note && <> <Sparkles size={12} /> AI viết, đọc lại trước khi gửi</>}</span>
            <textarea className="inp" rows={3} maxLength={2000} value={note} onChange={(e) => setNote(e.target.value)} /></label>
          {preview && <details><summary className="small">Xem mẫu thư: {preview.subject}</summary><iframe title="Mẫu thư nhắc nợ" sandbox="" srcDoc={preview.html} className="agent-mail" /></details>}
          <label className="fld fld-check"><input type="checkbox" checked={attach} onChange={(e) => setAttach(e.target.checked)} /> Kèm biên bản đối chiếu công nợ (PDF)</label>
          <div className="agent-acts"><button className="btn btn-sm btn-primary" disabled={busy || !to.trim()} onClick={() => onApprove({ action: 'send', to: to.trim(), note, attach })}>{busy ? 'Đang gửi…' : 'Gửi thư'}</button></div>
        </div>)}
      {act === 'promise' && (
        <div className="agent-form agent-form-row">
          <label className="fld"><span>Ngày hẹn trả</span><DateInput value={date} onChange={setDate} /></label>
          <label className="fld"><span>Số tiền</span><MoneyInput value={amount} onChange={setAmount} /></label>
          <label className="fld grow"><span>Ghi chú</span><input className="inp" maxLength={500} value={memo} placeholder="VD: chị Lan kế toán hẹn qua điện thoại" onChange={(e) => setMemo(e.target.value)} /></label>
          <button className="btn btn-sm btn-primary" disabled={busy || !date || !amount} onClick={() => onApprove({ action: 'promise', date, amount, note: memo })}>Ghi lời hẹn</button>
        </div>)}
      {act === 'call' && (
        <div className="agent-form agent-form-row">
          <label className="fld"><span>Gọi ngày</span><DateInput value={date} onChange={setDate} /></label>
          <button className="btn btn-sm btn-primary" disabled={busy || !date} onClick={() => onApprove({ action: 'call', date })}>Tạo việc</button>
        </div>)}
    </div>
  );
}

type DocRef = { voucher_id: number | null; type: string | null; no: string | null; date: string | null; text: string | null; amount: number | null };
type ChangeRow = { account: string; name: string; kind: 'up' | 'down' | 'missing'; current: number; average: number; percent: number | null; docs: DocRef[]; reason: string | null };

function VoucherLink({ d }: { d: DocRef }) {
  if (!d.voucher_id || !d.type) return <>{d.no}</>;
  return <button type="button" className="link-btn" onClick={() => openDoc(d.type, d.voucher_id)}>{d.no}</button>;
}

/** Chứng từ gây ra mục kiểm tra chưa đạt. */
function DocList({ docs }: { docs?: DocRef[] }) {
  if (!docs || docs.length === 0) return null;
  return (
    <table className="mini-table agent-docs"><tbody>{docs.map((d, k) => (
      <tr key={k}>{d.no !== null && <><td style={{ width: 120 }}><VoucherLink d={d} /></td><td style={{ width: 90 }}>{fmtDate(d.date)}</td></>}<td>{d.text}</td><td className="num" style={{ width: 130 }}>{fmtMoney(d.amount)}</td></tr>))}</tbody></table>
  );
}

const KIND: Record<ChangeRow['kind'], string> = { up: 'Tăng', down: 'Giảm', missing: 'Tháng này chưa có' };
function Changes({ rows }: { rows: ChangeRow[] }) {
  return (
    <table className="mini-table agent-docs">
      <thead><tr><th style={{ width: 240 }}>Tài khoản</th><th className="num" style={{ width: 120 }}>Tháng này</th><th className="num" style={{ width: 130 }}>Bình quân 3 tháng</th><th style={{ width: 140 }}>Biến động</th><th>Chứng từ lớn nhất</th></tr></thead>
      <tbody>{rows.map((r) => (
        <tr key={r.account}><td>{r.account} — {r.name}</td><td className="num">{fmtMoney(r.current)}</td><td className="num">{fmtMoney(r.average)}</td>
          <td className={r.kind === 'missing' ? 'text-warn' : undefined}>{KIND[r.kind]}{r.kind !== 'missing' && r.percent !== null ? ` ${Math.abs(r.percent)}%` : ''}</td>
          <td>{r.reason && <div><Sparkles size={12} /> {r.reason}</div>}
            {r.docs.map((d, k) => <div key={k} className="small">{r.kind === 'missing' && k === 0 && <span className="muted">Tháng trước: </span>}<VoucherLink d={d} /> {d.text} <span className="muted">{fmtMoney(d.amount)}</span></div>)}</td></tr>))}</tbody>
    </table>
  );
}
