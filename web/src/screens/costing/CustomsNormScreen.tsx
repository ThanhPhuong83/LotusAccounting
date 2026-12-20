import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Download, Lock, LockOpen, Plus, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput, MoneyInput } from '../../components/inputs';
import { confirmDialog, Dialog, Empty, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';

type Head = { id: number; from_date: string; to_date: string; note: string | null; status: 'draft' | 'final'; created_by_name: string | null; deadline: string };
type Material = { material_id: number; code: string; name: string; unit: string; input: number; returned: number; wip: number; wip_estimated: number; used: number; norm: number; made: boolean; supplied?: boolean };
type Product = { product_id: number; code: string; name: string; unit: string; completed: number; selected: boolean; materials: Material[] };
type FormRow = { no: number; product_code: string; product_name: string; product_unit: string; material_code: string; material_name: string; material_unit: string; quantity: number | null; note: string };
type Wip = { product_id: number; material_id: number; quantity: number };
type Detail = Head & { customs_office: string | null; finalized_by_name: string | null; finalized_at: string | null; wip: Wip[]; products: Product[]; rows: FormRow[]; warnings: string[]; errors: string[] };
type Tab = 'data' | 'form' | 'codes';

const q = (v: number) => fmtMoney(v, v !== 0 && Math.abs(v) < 0.01 ? 6 : 4);
const span = (r: { from_date: string; to_date: string }) => `${fmtDate(r.from_date)} – ${fmtDate(r.to_date)}`;

/** Định mức thực tế sản phẩm xuất khẩu nộp hải quan (264). */
export function CustomsNormScreen() {
  const [list, setList] = useState<Head[]>([]);
  const [id, setId] = useState<number | null>(null);
  const [d, setD] = useState<Detail | null>(null);
  const [tab, setTab] = useState<Tab>('data');
  const [creating, setCreating] = useState(false);
  const [busy, setBusy] = useState(false);
  const canEdit = can('voucher.edit');

  const loadList = () => get<Head[]>('/customs-norms').then((r) => { setList(r); return r; }, (e) => { toast(errorText(e), 'error'); return [] as Head[]; });
  const open = (x: number) => { setId(x); get<Detail>(`/customs-norms/${x}`).then(setD, (e) => toast(errorText(e), 'error')); };
  useEffect(() => { void loadList().then((r) => { if (r[0]) open(r[0].id); }); }, []);

  const body = (x: Detail, p: Partial<{ customs_office: string | null; note: string | null; products: number[]; wip: Wip[] }>) => ({
    from_date: x.from_date.slice(0, 10), to_date: x.to_date.slice(0, 10), customs_office: x.customs_office, note: x.note, products: x.products.filter((y) => y.selected).map((y) => y.product_id), wip: x.wip, ...p,
  });
  async function save(p: Parameters<typeof body>[1]) {
    if (!d) return;
    setBusy(true);
    try { await put(`/customs-norms/${d.id}`, body(d, p)); setD(await get<Detail>(`/customs-norms/${d.id}`)); } catch (e) { toast(errorText(e), 'error'); }
    setBusy(false);
  }
  async function act(fn: () => Promise<unknown>, msg: string) {
    if (!d) return;
    try { await fn(); toast(msg); open(d.id); await loadList(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function remove() {
    if (!d || !(await confirmDialog(`Xoá bảng định mức kỳ ${span(d)}?`, { danger: true }))) return;
    try { await del(`/customs-norms/${d.id}`); toast('Đã xoá.'); setD(null); setId(null); const r = await loadList(); if (r[0]) open(r[0].id); } catch (e) { toast(errorText(e), 'error'); }
  }

  const draft = d?.status === 'draft';
  const late = !!d && draft && d.deadline.slice(0, 10) < isoToday();

  return (
    <div className="split">
      <div className="toolbar">
        <select aria-label="Bảng định mức" className="inp" style={{ width: 'auto' }} value={id ?? ''} onChange={(e) => open(Number(e.target.value))} data-testid="cn-pick" disabled={!list.length}>
          {!list.length && <option value="">Chưa có bảng nào</option>}
          {list.map((r) => <option key={r.id} value={r.id}>Kỳ {span(r)}{r.status === 'final' ? ' · đã chốt' : ' · nháp'}</option>)}
        </select>
        <button className="btn" disabled={!canEdit} onClick={() => setCreating(true)} data-testid="cn-new"><Plus size={14} /> Lập bảng</button>
        {d && <>
          <span className="toolbar-sep" />
          <button className="btn" onClick={() => void download(`/customs-norms/${d.id}/xlsx`, `Dinh-muc-thuc-te-${d.to_date.slice(0, 4)}.xlsx`).catch((e) => toast(errorText(e), 'error'))} data-testid="cn-xlsx"><Download size={14} /> Xuất Excel theo mẫu</button>
          {draft ? <button className="btn btn-primary" disabled={!can('voucher.post') || d.errors.length > 0} title={d.errors[0]} data-testid="cn-final" onClick={async () => {
            if (await confirmDialog('Chốt bảng định mức? Số liệu được giữ lại làm hồ sơ, chứng từ sửa về sau không làm đổi bảng này.', { okText: 'Chốt' })) await act(() => post(`/customs-norms/${d.id}/finalize`), 'Đã chốt bảng định mức.');
          }}><Lock size={14} /> Chốt</button>
            : <button className="btn" disabled={!can('voucher.post')} data-testid="cn-reopen" onClick={async () => {
              if (await confirmDialog('Mở lại bảng đã chốt? Số liệu sẽ tính lại theo sổ hiện tại.', { okText: 'Mở lại' })) await act(() => post(`/customs-norms/${d.id}/reopen`), 'Đã mở lại.');
            }}><LockOpen size={14} /> Mở lại</button>}
          {draft && <button className="btn" disabled={!canEdit} onClick={remove}><Trash2 size={14} /> Xoá</button>}
          <span className="toolbar-sep" />
          <span className={late ? 'text-err small' : 'muted small'}>{draft ? `Hạn nộp hải quan ${fmtDate(d.deadline)}${late ? ', đã quá hạn' : ''}` : `Chốt bởi ${d.finalized_by_name ?? ''} lúc ${fmtDateTime(d.finalized_at)}`}</span>
        </>}
      </div>
      <div className="panel-tabs">
        {([['data', 'Sản phẩm, vật tư đã dùng'], ['form', 'Bảng theo mẫu 27'], ['codes', 'Mã khai hải quan']] as [Tab, string][]).map(([k, t]) => <button key={k} className={'tab' + (tab === k ? ' on' : '')} onClick={() => setTab(k)} data-testid={`cn-tab-${k}`}>{t}</button>)}
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        {tab === 'codes' ? <CustomsCodes onSaved={() => id && open(id)} /> : !d ? <Empty text="Bấm Lập bảng để tính định mức thực tế của năm" /> : <>
          {[...d.errors, ...d.warnings].map((w, i) => <div key={w} className={'check-strip' + (i < d.errors.length ? ' err' : '')}><AlertTriangle size={14} /> {w}</div>)}
          {tab === 'data' ? <DataTab d={d} draft={!!draft && canEdit && !busy} onSave={save} /> : (
            <table className="plain-table" data-testid="cn-form">
              <thead><tr><th>Stt</th><th>Mã sản phẩm</th><th>Tên sản phẩm</th><th>ĐVT</th><th>Mã NL, VT</th><th>Tên NL, VT</th><th>ĐVT</th><th className="r">Lượng thực tế cho 1 sản phẩm</th><th>Ghi chú</th></tr></thead>
              <tbody>{d.rows.map((r, i) => {
                const first = r.no !== d.rows[i - 1]?.no;
                return <tr key={i}><td>{first ? r.no : ''}</td><td>{first ? r.product_code : ''}</td><td>{first ? r.product_name : ''}</td><td>{first ? r.product_unit : ''}</td><td>{r.material_code}</td><td>{r.material_name}</td><td>{r.material_unit}</td>
                  <td className="r">{r.quantity === null ? '' : Number(r.quantity).toLocaleString('vi-VN', { maximumFractionDigits: 6 })}</td><td>{r.note}</td></tr>;
              })}</tbody>
            </table>
          )}
        </>}
      </div>
      {creating && <CreateDialog onClose={() => setCreating(false)} onDone={async (x) => { setCreating(false); await loadList(); open(x); setTab('data'); }} />}
    </div>
  );
}

function DataTab({ d, draft, onSave }: { d: Detail; draft: boolean; onSave: (p: { products?: number[]; wip?: Wip[] }) => Promise<void> }) {
  const [pid, setPid] = useState<number | null>(null);
  const [edit, setEdit] = useState<Record<number, number | null>>({});
  const p = d.products.find((x) => x.product_id === pid) ?? d.products.find((x) => x.selected) ?? d.products[0];
  useEffect(() => { setEdit({}); }, [p?.product_id, d]);
  const toggle = (x: Product) => onSave({ products: d.products.filter((y) => (y.product_id === x.product_id ? !y.selected : y.selected)).map((y) => y.product_id) });
  const saveWip = () => onSave({ wip: [...d.wip.filter((w) => w.product_id !== p.product_id || !(w.material_id in edit)),
    ...Object.entries(edit).filter(([, v]) => v !== null).map(([m, v]) => ({ product_id: p.product_id, material_id: Number(m), quantity: v! }))] });
  if (!p) return <Empty text="Kỳ này chưa có lệnh sản xuất nào báo hoàn thành" />;
  return (
    <div className="two-pane" style={{ gridTemplateColumns: '420px minmax(0, 1fr)' }}>
      <div><table className="plain-table" data-testid="cn-products">
        <thead><tr><th style={{ width: 70 }}>Xuất khẩu</th><th>Sản phẩm</th><th className="r">Thu được</th></tr></thead>
        <tbody>{d.products.map((x) => (
          <tr key={x.product_id} onClick={() => setPid(x.product_id)} style={{ cursor: 'pointer', background: x.product_id === p.product_id ? 'var(--primary-light)' : undefined }}>
            <td><input type="checkbox" aria-label={`Đưa ${x.code} vào bảng`} checked={x.selected} disabled={!draft} onClick={(e) => e.stopPropagation()} onChange={() => void toggle(x)} /></td>
            <td>{x.code} — {x.name}</td><td className="r">{fmtMoney(x.completed, 3)} {x.unit}</td></tr>))}</tbody>
      </table></div>
      <div>
        <div className="toolbar"><b>{p.code} — {p.name}</b><span className="toolbar-sep" /><button className="btn btn-sm btn-primary" disabled={!draft || Object.keys(edit).length === 0} onClick={() => void saveWip()} data-testid="cn-wip-save"><Save size={13} /> Lưu số dở dang</button></div>
        <table className="plain-table" data-testid="cn-materials">
          <thead><tr><th>Vật tư</th><th>ĐVT</th><th className="r">Đưa vào sản xuất</th><th className="r">Thu hồi</th><th className="r" style={{ width: 130 }}>Đang dở dang</th><th className="r">Đã dùng</th><th className="r">Cho 1 sản phẩm</th></tr></thead>
          <tbody>{p.materials.map((m) => (
            <tr key={m.material_id}>
              <td>{m.code} — {m.name}{m.made && <div className="muted small">tự sản xuất, quy ra vật tư ở bảng theo mẫu</div>}{m.supplied && <div className="muted small" data-testid="cn-supplied">khách giao (đơn nhận gia công có mã loại hình) — nhập khẩu</div>}</td><td>{m.unit}</td><td className="r">{q(m.input)}</td><td className="r">{m.returned ? q(m.returned) : ''}</td>
              <td className="r">{draft ? <MoneyInput value={m.material_id in edit ? edit[m.material_id] : m.wip} decimals={3} onChange={(v) => setEdit((e) => ({ ...e, [m.material_id]: v }))} /> : q(m.wip)}
                {m.wip !== m.wip_estimated ? <div className="muted small">ước tính {q(m.wip_estimated)}</div> : m.wip > 0 ? <div className="muted small">ước tính</div> : null}</td>
              <td className="r">{q(m.used)}</td><td className="r"><b>{q(m.norm)}</b></td>
            </tr>))}</tbody>
        </table>
        <p className="muted small pad">Cho 1 sản phẩm = (đưa vào − thu hồi − đang dở dang) / số thu được, tính từ đầu lệnh tới hết kỳ. Số này gồm cả phần tiêu hao, phế liệu, phế phẩm. Xoá trống ô dở dang thì trở về số ước tính.</p>
      </div>
    </div>
  );
}

function CreateDialog({ onClose, onDone }: { onClose: () => void; onDone: (id: number) => void }) {
  // Trong 90 ngày đầu năm: lập cho năm trước; sau đó lập cho năm nay.
  const t = isoToday();
  const y = Number(t.slice(0, 4)) - (t.slice(5) <= '03-31' ? 1 : 0);
  const [f, setF] = useState<{ from_date: string | null; to_date: string | null; customs_office: string; note: string }>({ from_date: `${y}-01-01`, to_date: `${y}-12-31`, customs_office: '', note: '' });
  const [err, setErr] = useState('');
  async function go() {
    if (!f.from_date || !f.to_date) return setErr('Nhập kỳ báo cáo.');
    try { onDone((await post<{ id: number }>('/customs-norms', { ...f, customs_office: f.customs_office.trim() || null, note: f.note.trim() || null })).id); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Lập bảng định mức thực tế" onClose={onClose} width={600} footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">Kỳ báo cáo là năm tài chính của đơn vị.</span>}
      <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={go} data-testid="cn-new-ok">Lập bảng</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Từ ngày</span><DateInput value={f.from_date} onChange={(v) => setF({ ...f, from_date: v })} /></label>
        <label className="fld"><span>Đến ngày</span><DateInput value={f.to_date} onChange={(v) => setF({ ...f, to_date: v })} /></label>
        <label className="fld"><span>Mã hải quan nơi nộp</span><input className="inp" value={f.customs_office} maxLength={20} placeholder="Để trống: như lần trước" onChange={(e) => setF({ ...f, customs_office: e.target.value })} /></label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}

type CodeRow = { id: number; code: string; name: string; unit: string; customs_code: string | null; customs_name: string | null; customs_unit: string | null; unit_factor: number; source: string | null; import_percent: number | null; no_norm: boolean; source_now: string; percent_now: number | null };
const SOURCES: Record<string, string> = { import: 'Nhập khẩu', domestic: 'Mua trong nước', mixed: 'Cả hai' };

function CustomsCodes({ onSaved }: { onSaved: () => void }) {
  const [rows, setRows] = useState<CodeRow[]>([]);
  const [edit, setEdit] = useState<CodeRow | null>(null);
  const load = () => get<CodeRow[]>('/customs-norms/items').then(setRows, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  const cols = useMemo<Column<CodeRow>[]>(() => [
    { key: 'code', title: 'Mã nội bộ', width: 110 },
    { key: 'name', title: 'Tên', width: 240 },
    { key: 'unit', title: 'ĐVT kho', width: 70 },
    { key: 'customs_code', title: 'Mã khai hải quan', width: 130, value: (r) => r.customs_code ?? r.code },
    { key: 'customs_name', title: 'Tên khai hải quan', width: 220, value: (r) => r.customs_name ?? r.name },
    { key: 'customs_unit', title: 'ĐVT hải quan', width: 100, value: (r) => (r.customs_unit ?? r.unit) + (Number(r.unit_factor) !== 1 ? ` (× ${Number(r.unit_factor).toLocaleString('vi-VN')})` : '') },
    { key: 'source_now', title: 'Nguồn', width: 190, value: (r) => SOURCES[r.source_now] + (r.percent_now ? ` (nhập khẩu ${Number(r.percent_now).toLocaleString('vi-VN')}%)` : '') + (r.source ? '' : ' · tự nhận') },
    { key: 'no_norm', title: 'Không có định mức', type: 'bool', width: 110 },
  ], []);
  return (
    <div style={{ height: '100%', display: 'flex', flexDirection: 'column' }}>
      <p className="muted small pad">Mã, tên, đơn vị tính phải đúng như đã khai trên tờ khai hải quan. Để trống thì lấy theo danh mục mặt hàng. Bấm đúp một dòng để sửa.</p>
      <div style={{ flex: 1, minHeight: 300, display: 'flex' }}><DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} onOpen={(r) => can('cat.edit') && setEdit(r)} storageKey="customs-codes" exportName="Bang quy doi ma hai quan" /></div>
      {edit && <CodeDialog row={edit} onClose={() => setEdit(null)} onDone={() => { setEdit(null); void load(); onSaved(); }} />}
    </div>
  );
}

function CodeDialog({ row, onClose, onDone }: { row: CodeRow; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ customs_code: row.customs_code ?? '', customs_name: row.customs_name ?? '', customs_unit: row.customs_unit ?? '', unit_factor: Number(row.unit_factor) as number | null, source: row.source ?? '',
    import_percent: row.import_percent === null ? null : Number(row.import_percent) as number | null, no_norm: row.no_norm });
  const [err, setErr] = useState('');
  async function go() {
    try {
      await put(`/customs-norms/items/${row.id}`, { ...f, unit_factor: f.unit_factor ?? 1, source: f.source || null });
      toast('Đã lưu.');
      onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Khai hải quan: ${row.code} — ${row.name}`} onClose={onClose} width={720} footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
      <button className="btn btn-primary" onClick={go} data-testid="cn-code-ok">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã khai hải quan</span><input className="inp" value={f.customs_code} maxLength={50} placeholder={row.code} onChange={(e) => setF({ ...f, customs_code: e.target.value })} data-testid="cn-code" /></label>
        <label className="fld span2"><span>Tên khai hải quan</span><input className="inp" value={f.customs_name} maxLength={300} placeholder={row.name} onChange={(e) => setF({ ...f, customs_name: e.target.value })} /></label>
        <label className="fld"><span>ĐVT hải quan</span><input className="inp" value={f.customs_unit} maxLength={20} placeholder={row.unit} onChange={(e) => setF({ ...f, customs_unit: e.target.value })} /></label>
        <label className="fld span2"><span>1 {row.unit} bằng bao nhiêu {f.customs_unit || row.unit}</span><MoneyInput value={f.unit_factor} decimals={6} onChange={(v) => setF({ ...f, unit_factor: v })} /></label>
        <label className="fld"><span>Nguồn vật tư</span><select className="inp" value={f.source} onChange={(e) => setF({ ...f, source: e.target.value })} data-testid="cn-source"><option value="">Tự nhận theo hoá đơn mua</option>{Object.entries(SOURCES).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
          <small className="muted">Vật tư bên đặt gia công gửi sang không có hoá đơn mua: chọn Nhập khẩu.</small></label>
        {f.source === 'mixed' && <label className="fld"><span>Phần nhập khẩu (%)</span><MoneyInput value={f.import_percent} decimals={2} onChange={(v) => setF({ ...f, import_percent: v })} /><small className="muted">Để trống: theo lượng đã mua từng nguồn.</small></label>}
        <label className="fld fld-check span3"><input type="checkbox" checked={f.no_norm} onChange={(e) => setF({ ...f, no_norm: e.target.checked })} /> Vật tư không xây dựng được định mức theo sản phẩm (KXDĐM), ví dụ phấn, dầu máy</label>
      </div>
    </Dialog>
  );
}
