import { useEffect, useMemo, useState } from 'react';
import { Check, Pencil, Plus, RefreshCw, Trash2, X } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput } from '../../components/inputs';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { AttachmentPanel } from '../../components/Attachments';
import { del, errorText, get, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can, moduleOn } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import { useLoad } from '../inventory/WmsScreens';

// ================================================================ Chương trình trưng bày (312): mức trưng bày, đăng ký điểm bán, chấm ảnh trưng bày, thưởng theo tháng

type Opt = { id: number; code: string; name: string; is_active?: boolean };
const opt = (rows: Opt[] | null | undefined) => (rows ?? []).filter((r) => r.is_active !== false).map((r) => ({ value: String(r.id), code: r.code, label: r.name }));
const off = () => <Empty text="Đơn vị chưa bật Bán hàng hiện trường. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
const KIND: Record<string, string> = { allowance: 'Trừ vào hoá đơn bán kế tiếp', gift: 'Tặng hàng' };
const RESULT: Record<string, string> = { pending: 'Chờ chấm', pass: 'Đạt', fail: 'Không đạt' };
const OUTCOME: Record<string, string> = { pass: 'Đạt', pending: 'Còn lần chờ chấm', fail: 'Không đạt' };

type Program = { id: number; code: string; name: string; valid_from: string; valid_to: string; outlet_type_id: number | null; outlet_type: string | null; area_id: number | null;
  area_name: string | null; reward_kind: 'allowance' | 'gift'; allowance_account: string | null; min_passes: number; note: string | null; is_active: boolean; levels: number; regs: number };
type Level = { id?: number; key: string; name: string; facings: number; position: string; reward_amount: number | null; gift_item_id: number | null; gift_qty: number | null; items: number[]; used?: boolean };

export function DmsDisplayScreen() {
  const [tab, setTab] = useState<'programs' | 'regs' | 'checks' | 'rewards'>('programs');
  if (!moduleOn('dms')) return off();
  return (
    <div className="screen">
      <div className="card pad-v">
        <div className="seg">
          <button className={tab === 'programs' ? 'on' : ''} onClick={() => setTab('programs')} data-testid="dms-tab-programs">Chương trình</button>
          <button className={tab === 'regs' ? 'on' : ''} onClick={() => setTab('regs')} data-testid="dms-tab-regs">Điểm bán đăng ký</button>
          <button className={tab === 'checks' ? 'on' : ''} onClick={() => setTab('checks')} data-testid="dms-tab-checks">Chấm trưng bày</button>
          <button className={tab === 'rewards' ? 'on' : ''} onClick={() => setTab('rewards')} data-testid="dms-tab-rewards">Thưởng theo tháng</button>
        </div>
      </div>
      {tab === 'programs' ? <ProgramsTab /> : tab === 'regs' ? <RegsTab /> : tab === 'checks' ? <ChecksTab /> : <RewardsTab />}
    </div>
  );
}

// ---------------------------------------------------------------- chương trình

function ProgramsTab() {
  const [rows, load] = useLoad<Program[]>('/dms/display-programs');
  const [sel, setSel] = useState<Program | null>(null);
  const [editing, setEditing] = useState<Program | 'new' | null>(null);
  const canEdit = can('dms.manage');
  const cols = useMemo<Column<Program>[]>(() => [
    { key: 'code', title: 'Mã', width: 90 }, { key: 'name', title: 'Chương trình', width: 240 }, { key: 'valid_from', title: 'Từ ngày', type: 'date', width: 90 },
    { key: 'valid_to', title: 'Đến ngày', type: 'date', width: 90 }, { key: 'reward_kind', title: 'Cách thưởng', width: 190, value: (r) => KIND[r.reward_kind] },
    { key: 'outlet_type', title: 'Loại điểm bán', width: 120 }, { key: 'area_name', title: 'Khu vực', width: 120 }, { key: 'min_passes', title: 'Lần đạt / tháng', type: 'number', width: 90 },
    { key: 'levels', title: 'Mức', type: 'number', width: 56 }, { key: 'regs', title: 'Điểm đăng ký', type: 'number', width: 90 }, { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 76 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá chương trình ${sel.code}?`, { danger: true }))) return;
    try { await del(`/dms/display-programs/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')} data-testid="dms-prog-new"><Plus size={14} /> Thêm chương trình</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEditing(sel)} data-testid="dms-prog-edit"><Pencil size={14} /> {canEdit ? 'Sửa' : 'Xem'}</button>
        <button className="btn" disabled={!canEdit || !sel} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <div className="muted small pad">Chương trình trưng bày: điểm bán đăng ký một mức (số mặt kệ, vị trí, hàng bắt buộc), nhân viên chụp ảnh khi ghé, người phụ trách khu vực chấm đạt / không đạt; tháng có đủ số lần đạt thì được thưởng — trừ vào hoá đơn bán kế tiếp hoặc tặng hàng. Không trả tiền mặt.</div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => setEditing(r)}
        storageKey="sales/dms-display/programs" exportName="Chuong trinh trung bay" emptyText="Chưa có chương trình trưng bày" />
      {editing && <ProgramDialog row={editing === 'new' ? null : editing} readOnly={!canEdit} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
    </>
  );
}

let lk = 0;
function ProgramDialog({ row, readOnly, onClose, onDone }: { row: Program | null; readOnly: boolean; onClose: () => void; onDone: () => void }) {
  const [types] = useLoad<Opt[]>('/dms/outlet-types');
  const [areas] = useLoad<Opt[]>('/dms/areas');
  const [lv0] = useLoad<(Omit<Level, 'key' | 'items' | 'position'> & { id: number; position: string | null; items: { id: number }[] })[]>(row ? `/dms/display-programs/${row.id}` : null);
  const items = useCatalog('items');
  const accounts = useCatalog('accounts');
  const [f, setF] = useState({ code: row?.code ?? '', name: row?.name ?? '', valid_from: row?.valid_from?.slice(0, 10) ?? isoToday(), valid_to: row?.valid_to?.slice(0, 10) ?? isoToday(),
    outlet_type_id: row?.outlet_type_id ?? null as number | null, area_id: row?.area_id ?? null as number | null, reward_kind: row?.reward_kind ?? 'allowance' as 'allowance' | 'gift',
    allowance_account: row?.allowance_account ?? null as string | null, min_passes: row?.min_passes ?? 1, is_active: row?.is_active ?? true, note: row?.note ?? '' });
  const [levels, setLevels] = useState<Level[]>(row ? [] : [{ key: `n${lk++}`, name: '', facings: 1, position: '', reward_amount: null, gift_item_id: null, gift_qty: null, items: [] }]);
  const [err, setErr] = useState('');
  useEffect(() => { if (lv0) setLevels(lv0.map((l) => ({ ...l, key: `l${l.id}`, position: l.position ?? '', items: l.items.map((x) => x.id) }))); }, [lv0]);
  const set = (i: number, p: Partial<Level>) => setLevels(levels.map((l, k) => (k === i ? { ...l, ...p } : l)));
  const itemOpts = items.filter((i) => i.is_active).map((i) => ({ value: String(i.id), code: i.code, label: i.name }));
  const giftOpts = items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name }));
  const byId = useMemo(() => new Map(items.map((i) => [i.id, i])), [items]);
  const accOpts = accounts.filter((a) => a.is_detail && a.is_active).map((a) => ({ value: a.code, code: a.code, label: a.name }));
  async function save() {
    const body = { ...f, note: f.note.trim() || null, allowance_account: f.reward_kind === 'allowance' ? f.allowance_account : null,
      levels: levels.map((l) => ({ id: l.id ?? null, name: l.name, facings: Number(l.facings) || 0, position: l.position.trim() || null,
        reward_amount: f.reward_kind === 'allowance' ? l.reward_amount : null, gift_item_id: f.reward_kind === 'gift' ? l.gift_item_id : null,
        gift_qty: f.reward_kind === 'gift' ? l.gift_qty : null, items: l.items })) };
    try { if (row) await put(`/dms/display-programs/${row.id}`, body); else await post('/dms/display-programs', body); toast('Đã lưu chương trình trưng bày.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Chương trình trưng bày ${row.code}` : 'Thêm chương trình trưng bày'} onClose={onClose} width={1060}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-prog-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        {!readOnly && <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-prog-save">Lưu</button>}</>}>
      <fieldset disabled={readOnly} style={{ border: 0, padding: 0, margin: 0 }}>
        <div className="form-grid">
          <label className="fld"><span>Mã<i className="req">*</i></span><input className="inp" value={f.code} maxLength={30} onChange={(e) => setF({ ...f, code: e.target.value })} data-testid="dms-prog-code" /></label>
          <label className="fld span2"><span>Tên chương trình<i className="req">*</i></span><input className="inp" value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} data-testid="dms-prog-name" /></label>
          <label className="fld"><span>Từ ngày</span><DateInput value={f.valid_from} onChange={(v) => v && setF({ ...f, valid_from: v })} id="dms-prog-from" /></label>
          <label className="fld"><span>Đến ngày</span><DateInput value={f.valid_to} onChange={(v) => v && setF({ ...f, valid_to: v })} id="dms-prog-to" /></label>
          <label className="fld"><span>Số lần chấm đạt tối thiểu / tháng</span><input className="inp" inputMode="numeric" value={f.min_passes} onChange={(e) => setF({ ...f, min_passes: Number(e.target.value.replace(/\D/g, '')) })} data-testid="dms-prog-passes" /></label>
          <label className="fld"><span>Loại điểm bán</span><Combo value={f.outlet_type_id ? String(f.outlet_type_id) : null} options={opt(types)} allowClear onChange={(v) => setF({ ...f, outlet_type_id: v ? Number(v) : null })} id="dms-prog-type" /></label>
          <label className="fld"><span>Khu vực (và khu vực con)</span><Combo value={f.area_id ? String(f.area_id) : null} options={opt(areas)} allowClear onChange={(v) => setF({ ...f, area_id: v ? Number(v) : null })} id="dms-prog-area" /></label>
          <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => setF({ ...f, is_active: e.target.checked })} /> Đang dùng</label>
          <label className="fld"><span>Cách thưởng</span><select className="inp" value={f.reward_kind} onChange={(e) => setF({ ...f, reward_kind: e.target.value as 'allowance' | 'gift' })} data-testid="dms-prog-kind">
            <option value="allowance">{KIND.allowance}</option><option value="gift">{KIND.gift}</option></select></label>
          {f.reward_kind === 'allowance' && <label className="fld span2"><span>TK ghi Nợ khoản thưởng trừ trên hoá đơn (kế toán chọn)</span>
            <Combo value={f.allowance_account} options={accOpts} onChange={(v) => setF({ ...f, allowance_account: v })} id="dms-prog-account" /></label>}
          <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} maxLength={1000} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
        </div>
        <div className="toolbar" style={{ marginTop: 8 }}><b>Mức trưng bày</b>
          <button type="button" className="btn" onClick={() => setLevels([...levels, { key: `n${lk++}`, name: '', facings: 1, position: '', reward_amount: null, gift_item_id: null, gift_qty: null, items: [] }])}
            data-testid="dms-lv-add"><Plus size={14} /> Thêm mức</button></div>
        <table className="tbl" data-testid="dms-levels">
          <thead><tr><th>Tên mức</th><th style={{ width: 80 }}>Số mặt kệ</th><th>Vị trí</th>
            {f.reward_kind === 'allowance' ? <th style={{ width: 130 }}>Thưởng / tháng (đ)</th> : <><th style={{ width: 200 }}>Hàng tặng</th><th style={{ width: 80 }}>SL tặng</th></>}
            <th style={{ width: 280 }}>Hàng bắt buộc trên kệ</th><th style={{ width: 40 }} /></tr></thead>
          <tbody>{levels.map((l, i) => (
            <tr key={l.key}>
              <td><input className="inp" style={{ width: '100%' }} value={l.name} maxLength={200} onChange={(e) => set(i, { name: e.target.value })} data-testid={`dms-lv-name-${i}`} /></td>
              <td><input className="inp" inputMode="numeric" value={l.facings} onChange={(e) => set(i, { facings: Number(e.target.value.replace(/\D/g, '')) })} data-testid={`dms-lv-facings-${i}`} /></td>
              <td><input className="inp" style={{ width: '100%' }} value={l.position} maxLength={200} placeholder="VD: kệ ngang tầm mắt, đầu quầy" onChange={(e) => set(i, { position: e.target.value })} /></td>
              {f.reward_kind === 'allowance'
                ? <td><input className="inp num" inputMode="numeric" value={l.reward_amount ?? ''} onChange={(e) => set(i, { reward_amount: e.target.value ? Number(e.target.value.replace(/\D/g, '')) : null })} data-testid={`dms-lv-amount-${i}`} /></td>
                : <><td><Combo value={l.gift_item_id ? String(l.gift_item_id) : null} options={giftOpts} onChange={(v) => set(i, { gift_item_id: v ? Number(v) : null })} id={`dms-lv-gift-${i}`} /></td>
                  <td><input className="inp num" inputMode="decimal" value={l.gift_qty ?? ''} onChange={(e) => set(i, { gift_qty: e.target.value ? Number(e.target.value.replace(',', '.')) : null })} data-testid={`dms-lv-giftqty-${i}`} /></td></>}
              <td>
                <div className="small">{l.items.map((id) => <span key={id} className="chip">{byId.get(id)?.code ?? id}<button type="button" className="btn btn-sm" onClick={() => set(i, { items: l.items.filter((x) => x !== id) })}><X size={10} /></button></span>)}</div>
                <Combo value={null} options={itemOpts.filter((o) => !l.items.includes(Number(o.value)))} onChange={(v) => v && set(i, { items: [...l.items, Number(v)] })} id={`dms-lv-items-${i}`} />
              </td>
              <td><button type="button" className="btn btn-sm" disabled={l.used} title={l.used ? 'Đã có điểm bán đăng ký mức này' : 'Bỏ mức'} onClick={() => setLevels(levels.filter((_, k) => k !== i))}><X size={12} /></button></td>
            </tr>))}</tbody>
        </table>
        <div className="muted small">Mức đã có điểm bán đăng ký không bỏ được (sửa nội dung được). Thưởng tính theo mức, mỗi tháng đạt một lần thưởng.</div>
      </fieldset>
    </Dialog>
  );
}

// ---------------------------------------------------------------- điểm bán đăng ký

type Reg = { id: number; program_id: number; program_code: string; program_name: string; level_id: number; level_name: string; facings: number; partner_id: number; partner_code: string;
  partner_name: string; area_name: string | null; from_date: string; to_date: string | null; end_date: string; note: string | null; month_checks: number; month_passes: number; used: boolean };

function RegsTab() {
  const [programs] = useLoad<Program[]>('/dms/display-programs');
  const [pid, setPid] = useState<number | null>(null);
  const [all, setAll] = useState(false);
  const [rows, load] = useLoad<Reg[]>('/dms/display-regs', { ...(pid ? { programId: String(pid) } : {}), all: String(all) });
  const [sel, setSel] = useState<Reg | null>(null);
  const [adding, setAdding] = useState(false);
  const [ending, setEnding] = useState<Reg | null>(null);
  const cols = useMemo<Column<Reg>[]>(() => [
    { key: 'program_code', title: 'Chương trình', width: 100 }, { key: 'partner_code', title: 'Mã điểm', width: 90 }, { key: 'partner_name', title: 'Điểm bán', width: 200 },
    { key: 'area_name', title: 'Khu vực', width: 110 }, { key: 'level_name', title: 'Mức', width: 150 }, { key: 'facings', title: 'Mặt kệ', type: 'number', width: 64 },
    { key: 'from_date', title: 'Từ ngày', type: 'date', width: 90 }, { key: 'end_date', title: 'Đến ngày', type: 'date', width: 90 },
    { key: 'month_checks', title: 'Lần chụp tháng này', type: 'number', width: 110 }, { key: 'month_passes', title: 'Đạt tháng này', type: 'number', width: 90 }, { key: 'note', title: 'Ghi chú', width: 160 },
  ], []);
  async function remove() {
    if (!sel || !(await confirmDialog(`Xoá đăng ký của ${sel.partner_name}?`, { danger: true }))) return;
    try { await del(`/dms/display-regs/${sel.id}`); setSel(null); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Chương trình <div style={{ width: 240 }}><Combo value={pid ? String(pid) : null} options={opt(programs)} allowClear onChange={(v) => setPid(v ? Number(v) : null)} id="dms-reg-prog" /></div></label>
        <label className="fld-check"><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} /> Gồm đăng ký đã kết thúc</label>
        <button className="btn btn-primary" onClick={() => setAdding(true)} data-testid="dms-reg-new"><Plus size={14} /> Đăng ký điểm bán</button>
        <button className="btn" disabled={!sel} onClick={() => sel && setEnding(sel)} data-testid="dms-reg-end">Kết thúc</button>
        <button className="btn" disabled={!sel || sel.used} onClick={() => void remove()}><Trash2 size={14} /> Xoá</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
        storageKey="sales/dms-display/regs" exportName="Dang ky trung bay" emptyText="Chưa có điểm bán đăng ký" />
      {adding && <RegDialog programs={(programs ?? []).filter((p) => p.is_active)} programId={pid} onClose={() => setAdding(false)} onDone={() => { setAdding(false); void load(); }} />}
      {ending && <EndDialog reg={ending} onClose={() => setEnding(null)} onDone={() => { setEnding(null); setSel(null); void load(); }} />}
    </>
  );
}

function RegDialog({ programs, programId, onClose, onDone }: { programs: Program[]; programId: number | null; onClose: () => void; onDone: () => void }) {
  const [outlets] = useLoad<{ id: number; code: string; name: string; status: string }[]>('/dms/outlets', { status: 'active' });
  const [f, setF] = useState({ program_id: (programId ?? programs[0]?.id ?? null) as number | null, level_id: null as number | null, partner_id: null as number | null,
    from_date: isoToday(), to_date: null as string | null, note: '' });
  const [levels] = useLoad<{ id: number; name: string; facings: number }[]>(f.program_id ? `/dms/display-programs/${f.program_id}` : null);
  const [err, setErr] = useState('');
  useEffect(() => { if (levels && !levels.some((l) => l.id === f.level_id)) setF((x) => ({ ...x, level_id: levels[0]?.id ?? null })); }, [levels]); // eslint-disable-line react-hooks/exhaustive-deps
  async function save() {
    try { await post('/dms/display-regs', { ...f, note: f.note.trim() || null }); toast('Đã đăng ký điểm bán.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Đăng ký điểm bán tham gia trưng bày" onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-reg-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-reg-save">Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Chương trình</span><Combo value={f.program_id ? String(f.program_id) : null} options={opt(programs)} onChange={(v) => setF({ ...f, program_id: v ? Number(v) : null, level_id: null })} id="dms-reg-program" /></label>
        <label className="fld span3"><span>Điểm bán</span><Combo value={f.partner_id ? String(f.partner_id) : null} options={opt(outlets)} onChange={(v) => setF({ ...f, partner_id: v ? Number(v) : null })} id="dms-reg-partner" /></label>
        <label className="fld span3"><span>Mức trưng bày</span><select className="inp" value={f.level_id ?? ''} onChange={(e) => setF({ ...f, level_id: Number(e.target.value) || null })} data-testid="dms-reg-level">
          {(levels ?? []).map((l) => <option key={l.id} value={l.id}>{l.name} — {l.facings} mặt kệ</option>)}</select></label>
        <label className="fld"><span>Từ ngày</span><DateInput value={f.from_date} onChange={(v) => v && setF({ ...f, from_date: v })} id="dms-reg-from" /></label>
        <label className="fld"><span>Đến ngày (trống = hết chương trình)</span><DateInput value={f.to_date} onChange={(v) => setF({ ...f, to_date: v })} id="dms-reg-to" /></label>
        <label className="fld span3"><span>Ghi chú (biên bản / thoả thuận với điểm bán)</span><input className="inp" value={f.note} maxLength={500} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}

function EndDialog({ reg, onClose, onDone }: { reg: Reg; onClose: () => void; onDone: () => void }) {
  const [to, setTo] = useState<string | null>(isoToday());
  const [err, setErr] = useState('');
  async function save() {
    try { await post(`/dms/display-regs/${reg.id}/end`, { to_date: to }); toast('Đã kết thúc đăng ký.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Kết thúc đăng ký — ${reg.partner_name}`} onClose={onClose} width={460}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" onClick={() => void save()} data-testid="dms-end-save">Kết thúc</button></>}>
      <label className="fld"><span>Ngày kết thúc</span><DateInput value={to} onChange={setTo} id="dms-end-date" /></label>
      <p className="muted small">Sau ngày này điểm bán không còn chụp trưng bày cho chương trình; đổi mức thì kết thúc đăng ký cũ rồi đăng ký mức mới từ ngày hôm sau.</p>
    </Dialog>
  );
}

// ---------------------------------------------------------------- chấm trưng bày

type CheckRow = { id: number; reg_id: number; visit_id: number; visit_date: string; checkin_at: string; user_name: string; partner_code: string; partner_name: string; area_name: string | null;
  program_code: string; level_name: string; required_facings: number; position: string | null; required_items: string | null; facings: number; missing_items: string | null; note: string | null;
  photos: number; result: string; reviewed_by_name: string | null; reviewed_at: string | null; review_note: string | null; mine: boolean; rewarded: boolean };

function ChecksTab() {
  const [status, setStatus] = useState('pending');
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 30); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, load] = useLoad<CheckRow[]>('/dms/display-checks', { ...(status ? { status } : {}), ...(from ? { from } : {}), ...(to ? { to } : {}) });
  const [sel, setSel] = useState<CheckRow | null>(null);
  const [open, setOpen] = useState<CheckRow | null>(null);
  const cols = useMemo<Column<CheckRow>[]>(() => [
    { key: 'checkin_at', title: 'Ghé lúc', width: 125, value: (r) => fmtDateTime(r.checkin_at) }, { key: 'user_name', title: 'Nhân viên', width: 130 },
    { key: 'partner_name', title: 'Điểm bán', width: 180 }, { key: 'area_name', title: 'Khu vực', width: 100 }, { key: 'program_code', title: 'Chương trình', width: 95 },
    { key: 'level_name', title: 'Mức', width: 130 }, { key: 'facings', title: 'Mặt kệ', width: 80, value: (r) => `${r.facings} / ${r.required_facings}`, cellClass: (r) => (r.facings < r.required_facings ? 'text-warn' : undefined) },
    { key: 'missing_items', title: 'Hàng bắt buộc thiếu', width: 150, cellClass: (r) => (r.missing_items ? 'text-warn' : undefined) }, { key: 'photos', title: 'Ảnh', type: 'number', width: 50 },
    { key: 'result', title: 'Kết quả', width: 90, value: (r) => RESULT[r.result] }, { key: 'reviewed_by_name', title: 'Người chấm', width: 120 }, { key: 'review_note', title: 'Nhận xét', width: 160 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <select className="inp" value={status} onChange={(e) => setStatus(e.target.value)} style={{ width: 130 }} data-testid="dms-chk-status"><option value="pending">Chờ chấm</option><option value="pass">Đạt</option><option value="fail">Không đạt</option><option value="">Tất cả</option></select>
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} id="dms-chk-from" /></label>
          <label className="tb-field">Đến <DateInput value={to} onChange={setTo} id="dms-chk-to" /></label></span>
        <button className="btn btn-primary" disabled={!sel} onClick={() => sel && setOpen(sel)} data-testid="dms-chk-open">Xem ảnh, chấm</button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
      </div>
      <DataGrid rows={rows ?? []} columns={cols} rowKey={(r) => r.id} loading={!rows} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={setOpen}
        storageKey="sales/dms-display/checks" exportName="Cham trung bay" emptyText="Không có lần chụp trưng bày" />
      {open && <CheckDialog row={open} onClose={() => setOpen(null)} onDone={() => { setOpen(null); setSel(null); void load(); }} />}
    </>
  );
}

function CheckDialog({ row, onClose, onDone }: { row: CheckRow; onClose: () => void; onDone: () => void }) {
  const [note, setNote] = useState(row.review_note ?? '');
  const [err, setErr] = useState('');
  const can2 = !row.mine && !row.rewarded;
  async function review(result: 'pass' | 'fail') {
    try { await post(`/dms/display-checks/${row.id}/review`, { result, note: note.trim() || null }); toast(result === 'pass' ? 'Đã chấm đạt.' : 'Đã chấm không đạt.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`Trưng bày ${row.partner_name} — ${fmtDate(row.visit_date)}`} onClose={onClose} width={860}
      footer={<>{err ? <div className="form-error grow" data-testid="dms-chk-err">{err}</div> : <span className="grow muted small">{row.mine ? 'Không chấm lần chụp của chính mình.' : row.rewarded ? 'Tháng này đã quyết toán thưởng.' : ''}</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        {can2 && <><button className="btn btn-danger" onClick={() => void review('fail')} data-testid="dms-chk-fail"><X size={14} /> Không đạt</button>
          <button className="btn btn-primary" onClick={() => void review('pass')} data-testid="dms-chk-pass"><Check size={14} /> Đạt</button></>}</>}>
      <table className="tbl small" data-testid="dms-chk-info"><tbody>
        <tr><th>Chương trình, mức</th><td>{row.program_code} · {row.level_name}{row.position ? ` — ${row.position}` : ''}</td></tr>
        <tr><th>Mặt kệ</th><td className={row.facings < row.required_facings ? 'text-warn' : ''}>{row.facings} (yêu cầu {row.required_facings})</td></tr>
        <tr><th>Hàng bắt buộc</th><td>{row.required_items ?? '—'}{row.missing_items ? <span className="text-warn"> · thiếu {row.missing_items}</span> : row.required_items ? ' · đủ' : ''}</td></tr>
        <tr><th>Nhân viên</th><td>{row.user_name} · {fmtDateTime(row.checkin_at)}{row.note ? ` — ${row.note}` : ''}</td></tr>
        <tr><th>Kết quả</th><td>{RESULT[row.result]}{row.reviewed_by_name ? ` · ${row.reviewed_by_name} ${fmtDateTime(row.reviewed_at)}` : ''}</td></tr>
      </tbody></table>
      <h4>Ảnh của lần ghé</h4>
      <AttachmentPanel voucherId={row.visit_id} owner="dms_visit" />
      {can2 && <label className="fld"><span>Nhận xét (bắt buộc khi không đạt)</span><input className="inp" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} data-testid="dms-chk-note" /></label>}
    </Dialog>
  );
}

// ---------------------------------------------------------------- thưởng theo tháng

type RewardRow = { reg_id: number; partner_id: number; partner_code: string; partner_name: string; area_name: string | null; level_name: string; facings: number; reward_amount: number | null;
  gift_item_id: number | null; gift_item_code: string | null; gift_qty: number | null; passes: number; fails: number; pending: number; min_passes: number; outcome: string;
  reward_id: number | null; voucher_id: number | null; voucher_no: string | null; invoice_id: number | null; invoice_no: string | null; order_id: number | null; order_no: string | null;
  settled_amount: number | null; settled_gift_qty: number | null; distributor: string | null };
type Inv = { id: number; voucher_no: string; voucher_date: string; room: number };

function RewardsTab() {
  const [programs] = useLoad<Program[]>('/dms/display-programs');
  const [pid, setPid] = useState<number | null>(null);
  const now = new Date();
  const prev = new Date(now.getFullYear(), now.getMonth() - 1, 1);
  const [year, setYear] = useState(prev.getFullYear());
  const [month, setMonth] = useState(prev.getMonth() + 1);
  useEffect(() => { if (!pid && programs?.length) setPid(programs[0].id); }, [programs]); // eslint-disable-line react-hooks/exhaustive-deps
  const [raw, load] = useLoad<RewardRow[]>(pid ? '/dms/display-rewards' : null, { programId: String(pid ?? 0), year: String(year), month: String(month) });
  const rows = raw ?? [];
  const prog = (programs ?? []).find((p) => p.id === pid) ?? null;
  const [pick, setPick] = useState<Record<number, boolean>>({});
  const [inv, setInv] = useState<Record<number, number | null>>({});
  const [invOpts, setInvOpts] = useState<Record<number, Inv[]>>({});
  const canSettle = can('dms.manage') && (prog?.reward_kind === 'gift' ? can('voucher.edit') : can('voucher.post'));
  useEffect(() => { setPick({}); setInv({}); setInvOpts({}); }, [pid, year, month]);
  async function toggle(r: RewardRow, on: boolean) {
    setPick({ ...pick, [r.reg_id]: on });
    if (on && prog?.reward_kind === 'allowance' && !r.distributor && !invOpts[r.reg_id]) {
      try {
        const list = await get<Inv[]>('/dms/display-rewards/invoices', { partnerId: String(r.partner_id), year: String(year), month: String(month) });
        setInvOpts((x) => ({ ...x, [r.reg_id]: list }));
        if (list.length) setInv((x) => ({ ...x, [r.reg_id]: list[list.length - 1].id }));
      } catch (e) { toast(errorText(e), 'error'); }
    }
  }
  async function settle() {
    const sel = rows.filter((r) => pick[r.reg_id]);
    if (!pid || sel.length === 0) return;
    try {
      const res = await post<{ doc: string }[]>('/dms/display-rewards/settle', { program_id: pid, year, month, rows: sel.map((r) => ({ reg_id: r.reg_id, invoice_id: inv[r.reg_id] ?? null })) });
      toast(`Đã quyết toán ${res.length} điểm bán.`); setPick({}); void load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  async function unsettle(r: RewardRow) {
    if (!r.reward_id || !(await confirmDialog(`Huỷ quyết toán thưởng của ${r.partner_name} tháng ${month}/${year}?`, { danger: true }))) return;
    try { await del(`/dms/display-rewards/${r.reward_id}`); toast('Đã huỷ quyết toán.'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  const total = rows.filter((r) => pick[r.reg_id]).reduce((s, r) => s + Number(r.reward_amount ?? 0), 0);
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Chương trình <div style={{ width: 240 }}><Combo value={pid ? String(pid) : null} options={opt(programs)} onChange={(v) => setPid(v ? Number(v) : null)} id="dms-rw-prog" /></div></label>
        <label className="tb-field">Tháng <select className="inp" value={month} onChange={(e) => setMonth(Number(e.target.value))} data-testid="dms-rw-month">{Array.from({ length: 12 }, (_, i) => <option key={i} value={i + 1}>{i + 1}</option>)}</select></label>
        <label className="tb-field">Năm <input className="inp" style={{ width: 80 }} inputMode="numeric" value={year} onChange={(e) => setYear(Number(e.target.value.replace(/\D/g, '')) || year)} data-testid="dms-rw-year" /></label>
        <button title="Tải lại" aria-label="Tải lại" className="btn" onClick={() => void load()}><RefreshCw size={14} /></button>
        <span className="grow" />
        {canSettle && <button className="btn btn-primary" disabled={!Object.values(pick).some(Boolean)} onClick={() => void settle()} data-testid="dms-rw-settle">
          Quyết toán thưởng đã chọn{prog?.reward_kind === 'allowance' && total ? ` (${fmtMoney(total)} đ)` : ''}</button>}
      </div>
      {prog && <div className="muted small pad">{KIND[prog.reward_kind]}; tháng đạt khi có ít nhất {prog.min_passes} lần chấm đạt. {prog.reward_kind === 'allowance'
        ? 'Quyết toán lập chứng từ giảm giá hàng bán (ghi sổ, ngày = ngày hoá đơn, Nợ TK ' + (prog.allowance_account ?? '…') + ') gắn vào hoá đơn bán đã chọn — dòng giảm trừ lên hoá đơn điện tử của hoá đơn đó, nên chọn hoá đơn chưa lập hoá đơn điện tử.'
        : 'Quyết toán lập đơn bán nháp có dòng hàng tặng giá 0 — văn phòng giao hàng và lập hoá đơn theo hướng dẫn của kế toán.'} Chỉ quyết toán sau khi tháng kết thúc.</div>}
      <div className="pad">
        <table className="tbl" data-testid="dms-rewards">
          <thead><tr><th /><th>Điểm bán</th><th>Khu vực</th><th>Mức</th><th className="num">Đạt</th><th className="num">Không đạt</th><th className="num">Chờ chấm</th><th>Kết quả</th>
            <th className="num">Thưởng</th><th>{prog?.reward_kind === 'allowance' ? 'Hoá đơn được trừ' : ''}</th><th>Đã quyết toán</th><th /></tr></thead>
          <tbody>{rows.map((r) => (
            <tr key={r.reg_id} data-testid={`dms-rw-${r.partner_code}`}>
              <td>{!r.reward_id && r.outcome === 'pass' && canSettle && <input type="checkbox" checked={!!pick[r.reg_id]} onChange={(e) => void toggle(r, e.target.checked)} data-testid={`dms-rw-pick-${r.partner_code}`} />}</td>
              <td>{r.partner_code} · {r.partner_name}</td><td>{r.area_name}</td><td>{r.level_name}</td>
              <td className="num">{r.passes}</td><td className="num">{r.fails}</td><td className="num">{r.pending}</td>
              <td className={r.outcome === 'pass' ? '' : 'muted'}>{OUTCOME[r.outcome]}</td>
              <td className="num">{prog?.reward_kind === 'gift' ? `${r.gift_qty ?? ''} ${r.gift_item_code ?? ''}` : fmtMoney(r.reward_amount)}</td>
              <td>{r.distributor ? <span className="muted">Qua NPP {r.distributor}</span> : pick[r.reg_id] && prog?.reward_kind === 'allowance' && (
                <select className="inp" value={inv[r.reg_id] ?? ''} onChange={(e) => setInv({ ...inv, [r.reg_id]: Number(e.target.value) || null })} data-testid={`dms-rw-inv-${r.partner_code}`}>
                  <option value="">{(invOpts[r.reg_id] ?? []).length ? '— chọn hoá đơn —' : 'Chưa có hoá đơn trừ được'}</option>
                  {(invOpts[r.reg_id] ?? []).map((x) => <option key={x.id} value={x.id}>{x.voucher_no} · {fmtDate(x.voucher_date)} · còn {fmtMoney(x.room)}</option>)}</select>)}</td>
              <td>{r.voucher_id ? <a href="#" onClick={(e) => { e.preventDefault(); openVoucher('TL', r.voucher_id); }}>{r.voucher_no}</a> : null}
                {r.invoice_no ? ` trừ trên ${r.invoice_no}` : ''}
                {r.order_id ? <a href="#" onClick={(e) => { e.preventDefault(); drillTo('sales/orders', { open: r.order_id }); }}>đơn {r.order_no}</a> : null}
                {r.reward_id && !r.voucher_id && !r.order_id && r.distributor ? <span>Ghi nợ hỗ trợ cho NPP {r.distributor} — quyết toán ở màn Nhà phân phối</span> : null}
                {r.reward_id && !r.voucher_id && !r.order_id && !r.distributor ? <span className="text-warn">Đơn đã bị xoá</span> : null}</td>
              <td>{r.reward_id && can('dms.manage') && <button className="btn btn-sm" onClick={() => void unsettle(r)} data-testid={`dms-rw-undo-${r.partner_code}`}>Huỷ quyết toán</button>}</td>
            </tr>))}</tbody>
        </table>
        {raw && rows.length === 0 && <div className="muted small pad">Không có điểm bán đăng ký trong tháng.</div>}
      </div>
    </>
  );
}
