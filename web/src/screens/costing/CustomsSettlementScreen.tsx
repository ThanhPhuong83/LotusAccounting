import { useEffect, useState } from 'react';
import { AlertTriangle, Download, Lock, LockOpen, Plus, Save, Trash2 } from 'lucide-react';
import { DateInput, MoneyInput } from '../../components/inputs';
import { confirmDialog, Dialog, Empty, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

type Kind = 'sxxk' | 'gc';
type Head = { id: number; kind: Kind; kind_name: string; from_date: string; to_date: string; note: string | null; status: 'draft' | 'final'; created_by_name: string | null; deadline: string };
type ItemLine = { part: 'm' | 'p'; item_id: number; code: string; name: string; unit: string; share: number; opening_from: 'prior' | 'manual' | 'ledger'; opening: number; in: number; in_return: number;
  out1: number; out2: number; out3: number; out4: number; closing: number; book: number };
type Row = { no: number; code: string; name: string; unit: string; opening: number; in: number; in_return: number; out1: number; out2: number; out3: number; out4: number; closing: number; note: string; items: number[] };
type Opening = { part: 'm' | 'p'; item_id: number; quantity: number };
type Detail = Head & { customs_office: string | null; finalized_by_name: string | null; finalized_at: string | null; company_name: string; tax_code: string | null; openings: Opening[];
  items: ItemLine[]; materials: Row[]; products: Row[]; warnings: string[]; errors: string[] };
type Move = { date: string; ref: string; kind: string; customs_type: string | null; customs_no: string | null; col: string; quantity: number };
type Tab = 'm' | 'p' | 'items';

const q = (v: number) => (Number(v) === 0 ? '' : fmtMoney(v, Math.abs(v) < 0.01 ? 6 : 3));
const span = (r: { from_date: string; to_date: string }) => `${fmtDate(r.from_date)} – ${fmtDate(r.to_date)}`;
const FROM: Record<ItemLine['opening_from'], string> = { prior: 'theo bản chốt kỳ trước', manual: 'nhập tay', ledger: 'cộng theo sổ' };

/** Báo cáo quyết toán nhập - xuất - tồn nộp hải quan, mẫu 25 / 26 (290). */
export function CustomsSettlementScreen() {
  const [list, setList] = useState<Head[]>([]);
  const [id, setId] = useState<number | null>(null);
  const [d, setD] = useState<Detail | null>(null);
  const [tab, setTab] = useState<Tab>('m');
  const [creating, setCreating] = useState(false);
  const [moves, setMoves] = useState<{ line: ItemLine; rows: Move[] } | null>(null);
  const canEdit = can('voucher.edit');

  const loadList = () => get<Head[]>('/customs-settlements').then((r) => { setList(r); return r; }, (e) => { toast(errorText(e), 'error'); return [] as Head[]; });
  const open = (x: number) => { setId(x); get<Detail>(`/customs-settlements/${x}`).then(setD, (e) => toast(errorText(e), 'error')); };
  useEffect(() => { void loadList().then((r) => { if (r[0]) open(r[0].id); }); }, []);

  async function act(fn: () => Promise<unknown>, msg: string) {
    if (!d) return;
    try { await fn(); toast(msg); open(d.id); await loadList(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function remove() {
    if (!d || !(await confirmDialog(`Xoá báo cáo quyết toán ${d.kind_name.toLowerCase()} kỳ ${span(d)}?`, { danger: true }))) return;
    try { await del(`/customs-settlements/${d.id}`); toast('Đã xoá.'); setD(null); setId(null); const r = await loadList(); if (r[0]) open(r[0].id); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function saveOpenings(openings: Opening[]) {
    if (!d) return;
    try {
      await put(`/customs-settlements/${d.id}`, { kind: d.kind, from_date: d.from_date.slice(0, 10), to_date: d.to_date.slice(0, 10), customs_office: d.customs_office, note: d.note, openings });
      toast('Đã lưu tồn đầu kỳ.');
      open(d.id);
    } catch (e) { toast(errorText(e), 'error'); }
  }
  const showMoves = (line: ItemLine) => d && get<Move[]>(`/customs-settlements/${d.id}/moves?part=${line.part}&itemId=${line.item_id}`).then((rows) => setMoves({ line, rows }), (e) => toast(errorText(e), 'error'));

  const draft = d?.status === 'draft';
  const late = !!d && draft && d.deadline.slice(0, 10) < isoToday();

  return (
    <div className="split">
      <div className="toolbar">
        <select aria-label="Báo cáo quyết toán" className="inp" style={{ width: 'auto' }} value={id ?? ''} onChange={(e) => open(Number(e.target.value))} data-testid="cs-pick" disabled={!list.length}>
          {!list.length && <option value="">Chưa có báo cáo nào</option>}
          {list.map((r) => <option key={r.id} value={r.id}>{r.kind_name} · kỳ {span(r)}{r.status === 'final' ? ' · đã chốt' : ' · nháp'}</option>)}
        </select>
        <button className="btn" disabled={!canEdit} onClick={() => setCreating(true)} data-testid="cs-new"><Plus size={14} /> Lập báo cáo</button>
        {d && <>
          <span className="toolbar-sep" />
          <button className="btn" onClick={() => void download(`/customs-settlements/${d.id}/xlsx`, `Quyet-toan-hai-quan-${d.kind}-${d.to_date.slice(0, 4)}.xlsx`).catch((e) => toast(errorText(e), 'error'))} data-testid="cs-xlsx"><Download size={14} /> Xuất Excel mẫu 25, 26</button>
          {draft ? <button className="btn btn-primary" disabled={!can('voucher.post') || d.errors.length > 0} title={d.errors[0]} data-testid="cs-final" onClick={async () => {
            if (await confirmDialog('Chốt báo cáo quyết toán? Số liệu được giữ lại làm hồ sơ; tồn cuối kỳ thành tồn đầu kỳ của báo cáo kỳ sau.', { okText: 'Chốt' })) await act(() => post(`/customs-settlements/${d.id}/finalize`), 'Đã chốt báo cáo.');
          }}><Lock size={14} /> Chốt</button>
            : <button className="btn" disabled={!can('voucher.post')} data-testid="cs-reopen" onClick={async () => {
              if (await confirmDialog('Mở lại báo cáo đã chốt? Số liệu sẽ tính lại theo sổ hiện tại.', { okText: 'Mở lại' })) await act(() => post(`/customs-settlements/${d.id}/reopen`), 'Đã mở lại.');
            }}><LockOpen size={14} /> Mở lại</button>}
          {draft && <button className="btn" disabled={!canEdit} onClick={remove}><Trash2 size={14} /> Xoá</button>}
          <span className="toolbar-sep" />
          <span className={late ? 'text-err small' : 'muted small'}>{draft ? `Hạn nộp hải quan ${fmtDate(d.deadline)}${late ? ', đã quá hạn' : ''}` : `Chốt bởi ${d.finalized_by_name ?? ''} lúc ${fmtDateTime(d.finalized_at)}`}</span>
        </>}
      </div>
      <div className="panel-tabs">
        {([['m', 'Mẫu 25 — nguyên liệu, vật tư'], ['p', 'Mẫu 26 — sản phẩm'], ['items', 'Theo mặt hàng, tồn đầu kỳ']] as [Tab, string][]).map(([k, t]) =>
          <button key={k} className={'tab' + (tab === k ? ' on' : '')} onClick={() => setTab(k)} data-testid={`cs-tab-${k}`}>{t}</button>)}
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        {!d ? <Empty text="Bấm Lập báo cáo để lập báo cáo quyết toán của năm tài chính" /> : <>
          {[...d.errors, ...d.warnings].map((w, i) => <div key={w} className={'check-strip' + (i < d.errors.length ? ' err' : '')}><AlertTriangle size={14} /> {w}</div>)}
          <div className="muted small pad" data-testid="cs-head">
            ({tab === 'p' ? '26' : '25'}.1) Mã hải quan: <b>{d.customs_office || '—'}</b> · ({tab === 'p' ? '26' : '25'}.2) Mã tổ chức: <b>{d.tax_code || '—'}</b> · ({tab === 'p' ? '26' : '25'}.3) {d.company_name}
            {' '}· ({tab === 'p' ? '26' : '25'}.4) Loại hình: <b>{d.kind_name}</b>{d.note ? <> · ({tab === 'p' ? '26' : '25'}.5) {d.note}</> : null}
          </div>
          {tab === 'items' ? <ItemsTab d={d} draft={!!draft && canEdit} onSave={saveOpenings} onMoves={showMoves} />
            : <FormTable rows={tab === 'm' ? d.materials : d.products} product={tab === 'p'} onOpen={(r) => { const line = d.items.find((x) => x.part === tab && x.item_id === r.items[0]); if (line) void showMoves(line); }} />}
        </>}
      </div>
      {creating && <CreateDialog onClose={() => setCreating(false)} onDone={async (x) => { setCreating(false); await loadList(); open(x); setTab('m'); }} />}
      {moves && <MovesDialog line={moves.line} rows={moves.rows} onClose={() => setMoves(null)} />}
    </div>
  );
}

function FormTable({ rows, product, onOpen }: { rows: Row[]; product: boolean; onOpen: (r: Row) => void }) {
  if (!rows.length) return <Empty text={product ? 'Không có sản phẩm nào trong kỳ' : 'Không có nguyên liệu, vật tư nào trong kỳ'} />;
  const p = product ? '26' : '25';
  return (
    <table className="plain-table" data-testid={product ? 'cs-form26' : 'cs-form25'}>
      <thead><tr><th>Stt</th><th>({p}.6) Mã</th><th>({p}.7) Tên</th><th>({p}.8) ĐVT</th><th className="r">({p}.9) Tồn đầu kỳ</th>
        {product ? <><th className="r">(26.10) Nhập từ sản xuất</th><th className="r">(26.10a) Tái nhập</th><th className="r">(26.11.1) Tiêu thụ nội địa, huỷ</th><th className="r">(26.11.2) Xuất khẩu</th><th className="r">(26.11.3) Xuất khác</th></>
          : <><th className="r">(25.10) Nhập trong kỳ</th><th className="r">(25.11.1) Tái xuất</th><th className="r">(25.11.2) Tiêu thụ nội địa, huỷ</th><th className="r">(25.11.3) Xuất sản xuất</th><th className="r">(25.11.4) Xuất khác</th></>}
        <th className="r">({p}.12) Tồn cuối kỳ</th><th>({p}.13) Ghi chú</th></tr></thead>
      <tbody>{rows.map((r) => (
        <tr key={r.no} onDoubleClick={() => onOpen(r)} style={{ cursor: 'pointer' }} title="Bấm đúp để xem chứng từ">
          <td>{r.no}</td><td>{r.code}</td><td>{r.name}</td><td>{r.unit}</td><td className="r">{q(r.opening)}</td>
          {product ? <><td className="r">{q(r.in)}</td><td className="r">{q(r.in_return)}</td><td className="r">{q(r.out1)}</td><td className="r">{q(r.out2)}</td><td className="r">{q(r.out3)}</td></>
            : <><td className="r">{q(r.in)}</td><td className="r">{q(r.out1)}</td><td className="r">{q(r.out2)}</td><td className="r">{q(r.out3)}</td><td className="r">{q(r.out4)}</td></>}
          <td className={'r' + (r.closing < 0 ? ' text-err' : '')}><b>{fmtMoney(r.closing, 3)}</b></td><td className="small">{r.note}</td>
        </tr>))}</tbody>
    </table>
  );
}

function ItemsTab({ d, draft, onSave, onMoves }: { d: Detail; draft: boolean; onSave: (o: Opening[]) => Promise<void>; onMoves: (l: ItemLine) => void }) {
  const [edit, setEdit] = useState<Record<string, number | null>>({});
  useEffect(() => { setEdit({}); }, [d]);
  const key = (l: ItemLine) => `${l.part}:${l.item_id}`;
  const save = () => onSave([...d.openings.filter((o) => !(`${o.part}:${o.item_id}` in edit)),
    ...Object.entries(edit).filter(([, v]) => v !== null).map(([k, v]) => ({ part: k.split(':')[0] as 'm' | 'p', item_id: Number(k.split(':')[1]), quantity: v! }))]);
  if (!d.items.length) return <Empty text="Không có mặt hàng nào" />;
  return (
    <div>
      <div className="toolbar"><span className="muted small">Số theo đơn vị tính kho. Bảng mẫu 25, 26 quy ra mã, đơn vị tính khai hải quan. Bấm đúp một dòng để xem chứng từ.</span><span className="toolbar-sep" />
        <button className="btn btn-sm btn-primary" disabled={!draft || Object.keys(edit).length === 0} onClick={() => void save()} data-testid="cs-open-save"><Save size={13} /> Lưu tồn đầu kỳ</button></div>
      <table className="plain-table" data-testid="cs-items">
        <thead><tr><th>Phần</th><th>Mặt hàng</th><th>ĐVT</th><th className="r">Phần nhập khẩu</th><th className="r" style={{ width: 140 }}>Tồn đầu kỳ</th><th className="r">Nhập</th><th className="r">Xuất</th><th className="r">Tồn cuối kỳ</th><th className="r">Tồn theo sổ</th></tr></thead>
        <tbody>{d.items.map((l) => (
          <tr key={key(l)} onDoubleClick={() => onMoves(l)} style={{ cursor: 'pointer' }}>
            <td>{l.part === 'm' ? 'NL, VT' : 'SP'}</td><td>{l.code} — {l.name}</td><td>{l.unit}</td><td className="r">{Number(l.share) === 1 ? '' : `${fmtMoney(Number(l.share) * 100, 2)}%`}</td>
            <td className="r">{draft && l.opening_from !== 'prior' ? <MoneyInput value={key(l) in edit ? edit[key(l)] : Number(l.opening)} decimals={3} onChange={(v) => setEdit((e) => ({ ...e, [key(l)]: v }))} /> : q(l.opening)}
              <div className="muted small">{FROM[l.opening_from]}</div></td>
            <td className="r">{q(Number(l.in) + Number(l.in_return))}</td><td className="r">{q(Number(l.out1) + Number(l.out2) + Number(l.out3) + Number(l.out4))}</td>
            <td className={'r' + (l.closing < 0 ? ' text-err' : '')}><b>{fmtMoney(l.closing, 3)}</b></td><td className="r">{fmtMoney(l.book, 3)}</td>
          </tr>))}</tbody>
      </table>
      <p className="muted small pad">Tồn đầu kỳ: lấy theo tồn cuối kỳ của báo cáo đã chốt liền trước cùng loại hình; chưa có thì cộng theo sổ từ khi bắt đầu dùng. Lần đầu báo cáo, nhập số đã chốt tồn với cơ quan hải quan rồi bấm Lưu tồn đầu kỳ. Xoá trống ô thì trở về số cộng theo sổ.</p>
    </div>
  );
}

function MovesDialog({ line, rows, onClose }: { line: ItemLine; rows: Move[]; onClose: () => void }) {
  return (
    <Dialog title={`Chứng từ trong kỳ: ${line.code} — ${line.name}`} onClose={onClose} width={900} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      {!rows.length ? <Empty text="Không có biến động trong kỳ" /> : (
        <table className="plain-table" data-testid="cs-moves">
          <thead><tr><th>Ngày</th><th>Số</th><th>Loại</th><th>Loại hình</th><th>Tờ khai</th><th>Chỉ tiêu</th><th className="r">Số lượng ({line.unit})</th></tr></thead>
          <tbody>{rows.map((m, i) => <tr key={i}><td>{fmtDate(m.date)}</td><td>{m.ref}</td><td>{m.kind}</td><td>{m.customs_type ?? ''}</td><td>{m.customs_no ?? ''}</td><td>{m.col}</td><td className="r">{q(m.quantity)}</td></tr>)}</tbody>
        </table>
      )}
      {Number(line.share) !== 1 && <p className="muted small">Vật tư cả hai nguồn: số xuất đã nhân phần nhập khẩu {fmtMoney(Number(line.share) * 100, 2)}%.</p>}
    </Dialog>
  );
}

function CreateDialog({ onClose, onDone }: { onClose: () => void; onDone: (id: number) => void }) {
  // Trong 90 ngày đầu năm: lập cho năm trước; sau đó lập cho năm nay.
  const t = isoToday();
  const y = Number(t.slice(0, 4)) - (t.slice(5) <= '03-31' ? 1 : 0);
  const [f, setF] = useState<{ kind: Kind; from_date: string | null; to_date: string | null; customs_office: string; note: string }>({ kind: 'sxxk', from_date: `${y}-01-01`, to_date: `${y}-12-31`, customs_office: '', note: '' });
  const [err, setErr] = useState('');
  async function go() {
    if (!f.from_date || !f.to_date) return setErr('Nhập kỳ báo cáo.');
    try { onDone((await post<{ id: number }>('/customs-settlements', { ...f, customs_office: f.customs_office.trim() || null, note: f.note.trim() || null })).id); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Lập báo cáo quyết toán hải quan" onClose={onClose} width={640} footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Kỳ báo cáo là năm tài chính của đơn vị. Mỗi loại hình một báo cáo.</span>}
      <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={go} data-testid="cs-new-ok">Lập báo cáo</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Loại hình</span><select className="inp" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value as Kind })} data-testid="cs-kind">
          <option value="sxxk">Sản xuất xuất khẩu (nhập E31, xuất E62) — theo sổ kho</option><option value="gc">Gia công (đơn nhận gia công có mã E21, E23) — theo sổ hàng của khách</option></select></label>
        <label className="fld"><span>Từ ngày</span><DateInput value={f.from_date} onChange={(v) => setF({ ...f, from_date: v })} /></label>
        <label className="fld"><span>Đến ngày</span><DateInput value={f.to_date} onChange={(v) => setF({ ...f, to_date: v })} /></label>
        <label className="fld"><span>Mã hải quan nơi nộp</span><input className="inp" value={f.customs_office} maxLength={20} placeholder="Để trống: như lần trước" onChange={(e) => setF({ ...f, customs_office: e.target.value })} /></label>
        <label className="fld span3"><span>Ghi chú khác</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}
