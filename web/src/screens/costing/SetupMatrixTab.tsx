import { useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import '../../styles/plan.css';

// ================================================================ Chuẩn bị theo thứ tự (301): nhóm chuẩn bị, ma trận giờ đổi nhóm

export type SetupGroup = { id: number; code: string; name: string; note: string | null; is_active: boolean; routing_ops: number; open_ops: number };
type Rule = { work_center_id: number | null; from_group_id: number | null; to_group_id: number | null; hours: number | null; note: string };
type SeqCenter = { id: number; code: string; name: string; is_active: boolean; setup_sequence: boolean; has_shifts: boolean };
type Data = { groups: SetupGroup[]; rules: (Rule & { id: number })[]; centers: SeqCenter[] };
type Center = { id: number; code: string; name: string; is_active: boolean };

const hrs = (v: number) => fmtMoney(Number(v), Number.isInteger(Number(v)) ? 0 : 3);

/** Nhóm chuẩn bị của đơn vị (cho cột Nhóm chuẩn bị ở quy trình, công đoạn lệnh). */
export function useSetupGroups() {
  const [groups, setGroups] = useState<SetupGroup[]>([]);
  useEffect(() => { get<Data>('/production-ops/setup').then((d) => setGroups(d.groups), () => undefined); }, []);
  return groups;
}

/**
 * Thời gian chuẩn bị phụ thuộc thứ tự: nhóm chuẩn bị (khuôn, màu, cỡ…) gắn vào công đoạn quy trình; ma trận giờ chuẩn bị khi máy đổi từ nhóm này sang nhóm khác,
 * riêng trung tâm hoặc mọi trung tâm. Bảng giờ, ca thay giờ chuẩn bị của quy trình bằng giờ trong ma trận theo việc chạy liền trước trên máy.
 */
export function SetupMatrixTab() {
  const [d, setD] = useState<Data | null>(null);
  const [rules, setRules] = useState<Rule[]>([]);
  const [dirty, setDirty] = useState(false);
  const [centers, setCenters] = useState<Center[]>([]);
  const [edit, setEdit] = useState<SetupGroup | 'new' | null>(null);
  const [view, setView] = useState<'list' | 'cross'>('cross');
  const [scope, setScope] = useState<number | null>(null);             // trung tâm của bảng chéo; null = mọi trung tâm
  const [busy, setBusy] = useState(false);
  const [seq, setSeq] = useState<number[]>([]);                         // trung tâm tự gom theo nhóm chuẩn bị (302)
  const canEdit = can('voucher.edit');
  function load() {
    get<Data>('/production-ops/setup').then((x) => { setD(x); setRules(x.rules.map((r) => ({ ...r, hours: Number(r.hours), note: r.note ?? '' }))); setDirty(false); setSeq(x.centers.filter((c) => c.setup_sequence).map((c) => c.id)); }, (e) => toast(errorText(e), 'error'));
  }
  useEffect(() => { load(); get<Center[]>('/work-centers').then(setCenters, () => undefined); }, []);
  const groups = d?.groups ?? [];
  const active = groups.filter((g) => g.is_active);
  const gcode = (id: number | null) => (id == null ? '' : groups.find((g) => g.id === id)?.code ?? '?');
  const change = (next: Rule[]) => { setRules(next); setDirty(true); };
  async function removeGroup(g: SetupGroup) {
    if (!(await confirmDialog(`Xoá nhóm chuẩn bị ${g.code}? Các dòng ma trận của nhóm xoá theo.`, { title: 'Xoá nhóm chuẩn bị', okText: 'Xoá', danger: true }))) return;
    try { await del(`/production-ops/setup/groups/${g.id}`); toast('Đã xoá nhóm. Giờ, ca đã xếp lại.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function save() {
    const bad = rules.findIndex((r) => r.to_group_id == null || r.hours == null);
    if (bad >= 0) { toast(`Dòng ${bad + 1}: chọn Sang nhóm và nhập giờ chuẩn bị.`, 'error'); return; }
    setBusy(true);
    try {
      const r = await put<{ rules: number; placed: number }>('/production-ops/setup/matrix', { rules: rules.map((x) => ({ work_center_id: x.work_center_id, from_group_id: x.from_group_id,
        to_group_id: x.to_group_id, hours: x.hours, note: x.note || null })) });
      toast(`Đã lưu ${r.rules} dòng ma trận. Giờ, ca đã xếp lại (${r.placed} công đoạn).`);
      load();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  const seqSaved = (d?.centers ?? []).filter((c) => c.setup_sequence).map((c) => c.id);
  const seqDirty = seq.length !== seqSaved.length || seq.some((x) => !seqSaved.includes(x));
  async function saveSeq() {
    setBusy(true);
    try {
      const r = await put<{ changed: number; placed: number }>('/production-ops/setup/sequence', { center_ids: seq });
      toast(r.changed ? `Đã lưu gom theo nhóm. Giờ, ca đã xếp lại (${r.placed} công đoạn).` : 'Không có gì thay đổi.');
      load();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  const gcols: Column<SetupGroup>[] = [
    { key: 'code', title: 'Mã nhóm', width: 100 },
    { key: 'name', title: 'Tên nhóm', width: 200 },
    { key: 'routing_ops', title: 'CĐ quy trình', width: 90, type: 'number', align: 'right' },
    { key: 'open_ops', title: 'CĐ lệnh mở', width: 90, type: 'number', align: 'right' },
    { key: 'is_active', title: 'Đang dùng', width: 80, align: 'center', value: (r) => (r.is_active ? 'Có' : 'Ngừng'), render: (r) => (r.is_active ? '✓' : <span className="muted">ngừng</span>) },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ];
  return (
    <div className="split" style={{ gap: 12 }}>
      <div className="toolbar">
        <span className="muted small">Gắn nhóm chuẩn bị (khuôn, màu, cỡ…) cho công đoạn ở thẻ Quy trình công nghệ. Bảng giờ, ca lấy giờ chuẩn bị theo việc chạy liền trước trên máy:
          có dòng khớp thì dùng giờ của dòng; không có thì cùng nhóm là 0 giờ, khác nhóm dùng giờ chuẩn bị của quy trình.</span>
        <span className="grow" />
        <button className="btn" onClick={load} title="Tải lại"><RefreshCw size={14} /></button>
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(360px, 1fr) minmax(0, 2fr)', gap: 12, alignItems: 'start' }}>
        <section style={{ minWidth: 0 }}>
          <div className="toolbar"><b>Nhóm chuẩn bị</b><span className="grow" />
            {canEdit && <button className="btn btn-sm" onClick={() => setEdit('new')} data-testid="su-add-group"><Plus size={13} /> Thêm nhóm</button>}</div>
          <div data-testid="su-groups"><DataGrid columns={gcols} rows={groups} rowKey={(r) => r.id} storageKey="setup-groups" onOpen={canEdit ? (r) => setEdit(r) : undefined}
            emptyText="Chưa có nhóm chuẩn bị. Thêm nhóm, ví dụ TRANG — Màu trắng, KH01 — Khuôn 01." /></div>
          {canEdit && groups.length > 0 && <div className="muted small" style={{ marginTop: 4 }}>Nhấp đúp để sửa; nhóm đang dùng ở quy trình / lệnh mở thì đánh dấu ngừng dùng thay vì xoá.</div>}
          <div className="toolbar" style={{ marginTop: 12 }}><b>Tự gom việc cùng nhóm trong ngày</b><span className="grow" />
            {canEdit && <button className="btn btn-sm btn-primary" disabled={!seqDirty || busy} onClick={() => void saveSeq()} data-testid="su-seq-save"><Save size={13} /> Lưu</button>}</div>
          <div className="su-seq" data-testid="su-seq">
            {(d?.centers ?? []).map((c) => (
              <label key={c.id} className="fld-check" title={c.has_shifts ? undefined : 'Trung tâm chưa khai ca — bảng giờ, ca chưa xếp'}>
                <input type="checkbox" checked={seq.includes(c.id)} disabled={!canEdit || (!c.is_active && !seq.includes(c.id))}
                  onChange={(e) => setSeq(e.target.checked ? [...seq, c.id] : seq.filter((x) => x !== c.id))} data-testid={`su-seq-${c.code}`} />
                {' '}<b>{c.code}</b> {c.name}{!c.has_shifts && <span className="muted small"> (chưa khai ca)</span>}{!c.is_active && <span className="muted small"> (ngừng dùng)</span>}
              </label>))}
            {(d?.centers ?? []).length === 0 && <span className="muted">Chưa có trung tâm công việc.</span>}
          </div>
          {seqDirty && <div className="form-error" style={{ marginTop: 4 }} data-testid="su-seq-dirty">Đã đổi trung tâm gom, chưa lưu.</div>}
          <div className="muted small" style={{ marginTop: 4 }}>Trung tâm được chọn: trong mỗi ngày của lịch ngày, bảng giờ, ca chạy liền các việc cùng nhóm chuẩn bị, hết nhóm thì chọn việc mất ít giờ máy nhất
            (chờ máy / công đoạn trước + giờ chuẩn bị theo ma trận), bằng nhau thì theo thứ tự xếp lệnh. Việc không đổi sang ngày khác; việc đang chạy, việc ghim giữ nguyên.</div>
        </section>
        <section style={{ minWidth: 0 }}>
          <div className="toolbar" style={{ flexWrap: 'wrap' }}><b>Ma trận giờ chuẩn bị</b>
            <div className="seg" data-testid="su-view">
              <button className={view === 'cross' ? 'on' : ''} onClick={() => setView('cross')} data-testid="su-view-cross">Bảng chéo</button>
              <button className={view === 'list' ? 'on' : ''} onClick={() => setView('list')} data-testid="su-view-list">Danh sách ({rules.length})</button>
            </div>
            {view === 'cross' && <label className="tb-field">Trung tâm <select className="inp" value={scope ?? ''} onChange={(e) => setScope(e.target.value ? Number(e.target.value) : null)} data-testid="su-scope">
              <option value="">Mọi trung tâm</option>{centers.filter((c) => c.is_active || rules.some((r) => r.work_center_id === c.id)).map((c) => <option key={c.id} value={c.id}>{c.code} {c.name}</option>)}</select></label>}
            <span className="grow" />
            {canEdit && view === 'list' && <button className="btn btn-sm" disabled={active.length === 0} onClick={() => change([...rules, { work_center_id: null, from_group_id: null, to_group_id: null, hours: null, note: '' }])}
              data-testid="su-add-rule"><Plus size={13} /> Thêm dòng</button>}
            {canEdit && <button className="btn btn-sm btn-primary" disabled={!dirty || busy} onClick={() => void save()} data-testid="su-save"><Save size={13} /> Lưu ma trận</button>}
          </div>
          {groups.length === 0 ? <div className="muted" style={{ padding: 12 }}>Thêm nhóm chuẩn bị trước.</div>
            : view === 'cross' ? <CrossTable groups={groups} rules={rules} scope={scope} disabled={!canEdit} onChange={change} />
            : <RuleList groups={groups} centers={centers} rules={rules} disabled={!canEdit} onChange={change} />}
          {dirty && <div className="form-error" style={{ marginTop: 4 }} data-testid="su-dirty">Ma trận đã sửa, chưa lưu.</div>}
          <div className="muted small" style={{ marginTop: 6 }}>Thứ tự tìm dòng: trung tâm này, đúng cặp → trung tâm này, từ bất kỳ → mọi trung tâm, đúng cặp → mọi trung tâm, từ bất kỳ.
            Dòng “Bất kỳ” chỉ áp khi đổi sang nhóm khác hoặc máy chưa biết đang ở nhóm nào (chưa có việc trước trong lịch, việc trước không gắn nhóm); cùng nhóm chạy liền là 0 giờ trừ khi nhập ô cùng nhóm. Công đoạn đã báo số hoặc đang chạy ở trạm không tính lại.
            Ví dụ: {gcode(active[0]?.id ?? null) || 'A'} → {gcode(active[1]?.id ?? null) || 'B'} {hrs(1.5)} giờ.</div>
        </section>
      </div>
      {edit && <GroupDialog row={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onRemove={edit !== 'new' ? () => { const g = edit; setEdit(null); void removeGroup(g); } : undefined}
        onDone={() => { setEdit(null); load(); }} />}
    </div>
  );
}

/** Bảng chéo: hàng là nhóm máy đang chạy (từ), cột là nhóm sắp chạy (sang); ô trống = không có dòng. */
function CrossTable({ groups, rules, scope, disabled, onChange }: { groups: SetupGroup[]; rules: Rule[]; scope: number | null; disabled: boolean; onChange: (r: Rule[]) => void }) {
  const cols = groups.filter((g) => g.is_active || rules.some((r) => r.work_center_id === scope && r.to_group_id === g.id));
  const rows: (SetupGroup | null)[] = [null, ...groups.filter((g) => g.is_active || rules.some((r) => r.work_center_id === scope && r.from_group_id === g.id))];
  const find = (from: number | null, to: number) => rules.findIndex((r) => r.work_center_id === scope && r.from_group_id === from && r.to_group_id === to);
  function set(from: number | null, to: number, v: number | null) {
    const k = find(from, to);
    if (v == null) { if (k >= 0) onChange(rules.filter((_, i) => i !== k)); return; }
    if (k >= 0) onChange(rules.map((r, i) => (i === k ? { ...r, hours: v } : r)));
    else onChange([...rules, { work_center_id: scope, from_group_id: from, to_group_id: to, hours: v, note: '' }]);
  }
  return (
    <>
    <div style={{ overflow: 'auto' }}>
      <table className="lines-table" style={{ minWidth: 0, width: 'auto' }} data-testid="su-cross">
        <thead><tr><th style={{ minWidth: 150 }}>Từ \ Sang</th>{cols.map((c) => <th key={c.id} style={{ width: 90 }} title={c.name}>{c.code}</th>)}</tr></thead>
        <tbody>{rows.map((f) => (
          <tr key={f?.id ?? 0}>
            <th style={{ textAlign: 'left' }} title={f?.name ?? 'Máy đang chạy nhóm bất kỳ, hoặc chưa biết'}>{f ? f.code : <i>Bất kỳ</i>}</th>
            {cols.map((c) => {
              const k = find(f?.id ?? null, c.id);
              const same = f?.id === c.id;
              return <td key={c.id} className={same ? 'su-same' : undefined} data-testid={`su-cell-${f?.code ?? 'any'}-${c.code}`}>
                <MoneyInput value={k >= 0 ? rules[k].hours : null} decimals={3} disabled={disabled} placeholder={same ? '0' : f ? 'quy trình' : ''} onChange={(v) => set(f?.id ?? null, c.id, v)} /></td>;
            })}
          </tr>))}</tbody>
      </table>
    </div>
      <div className="muted small">Ô trống: cùng nhóm (đường chéo, gợi ý 0) là 0 giờ, ô khác dùng hàng “Bất kỳ” hoặc giờ chuẩn bị của quy trình. Nhập 0 để đổi nhóm không mất giờ chuẩn bị.</div>
    </>
  );
}

function RuleList({ groups, centers, rules, disabled, onChange }: { groups: SetupGroup[]; centers: Center[]; rules: Rule[]; disabled: boolean; onChange: (r: Rule[]) => void }) {
  const set = (k: number, p: Partial<Rule>) => onChange(rules.map((r, i) => (i === k ? { ...r, ...p } : r)));
  const opts = (cur: number | null) => groups.filter((g) => g.is_active || g.id === cur);
  return (
    <table className="lines-table" data-testid="su-rules">
      <thead><tr><th style={{ width: 40 }}>#</th><th style={{ width: 180 }}>Trung tâm</th><th style={{ width: 150 }}>Từ nhóm</th><th style={{ width: 150 }}>Sang nhóm</th><th style={{ width: 100 }}>Giờ chuẩn bị</th><th>Ghi chú</th><th style={{ width: 36 }} /></tr></thead>
      <tbody>{rules.map((r, k) => (
        <tr key={k}>
          <td>{k + 1}</td>
          <td><select className="inp" value={r.work_center_id ?? ''} disabled={disabled} onChange={(e) => set(k, { work_center_id: e.target.value ? Number(e.target.value) : null })} data-testid={`su-r-wc-${k}`}>
            <option value="">Mọi trung tâm</option>{centers.filter((c) => c.is_active || c.id === r.work_center_id).map((c) => <option key={c.id} value={c.id}>{c.code} {c.name}</option>)}</select></td>
          <td><select className="inp" value={r.from_group_id ?? ''} disabled={disabled} onChange={(e) => set(k, { from_group_id: e.target.value ? Number(e.target.value) : null })} data-testid={`su-r-from-${k}`}>
            <option value="">Bất kỳ</option>{opts(r.from_group_id).map((g) => <option key={g.id} value={g.id}>{g.code} {g.name}</option>)}</select></td>
          <td><select className="inp" value={r.to_group_id ?? ''} disabled={disabled} onChange={(e) => set(k, { to_group_id: e.target.value ? Number(e.target.value) : null })} data-testid={`su-r-to-${k}`}>
            <option value="">—</option>{opts(r.to_group_id).map((g) => <option key={g.id} value={g.id}>{g.code} {g.name}</option>)}</select></td>
          <td><MoneyInput value={r.hours} decimals={3} disabled={disabled} onChange={(v) => set(k, { hours: v })} /></td>
          <td><input className="inp" value={r.note} maxLength={200} disabled={disabled} onChange={(e) => set(k, { note: e.target.value })} /></td>
          <td>{!disabled && <button className="icon-btn" title="Bỏ dòng" onClick={() => onChange(rules.filter((_, i) => i !== k))}><Trash2 size={13} /></button>}</td>
        </tr>))}
        {rules.length === 0 && <tr><td colSpan={7} className="muted">Chưa có dòng nào — cùng nhóm 0 giờ, khác nhóm dùng giờ chuẩn bị của quy trình.</td></tr>}</tbody>
    </table>
  );
}

function GroupDialog({ row, onClose, onDone, onRemove }: { row: SetupGroup | null; onClose: () => void; onDone: () => void; onRemove?: () => void }) {
  const [code, setCode] = useState(row?.code ?? '');
  const [name, setName] = useState(row?.name ?? '');
  const [note, setNote] = useState(row?.note ?? '');
  const [active, setActive] = useState(row?.is_active ?? true);
  const [err, setErr] = useState('');
  const used = useMemo(() => (row ? row.routing_ops + row.open_ops : 0), [row]);
  async function save() {
    setErr('');
    try {
      const body = { code, name, note: note || null, is_active: active };
      if (row) await put(`/production-ops/setup/groups/${row.id}`, body); else await post('/production-ops/setup/groups', body);
      toast('Đã lưu nhóm chuẩn bị.'); onDone();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={row ? `Sửa nhóm chuẩn bị ${row.code}` : 'Thêm nhóm chuẩn bị'} onClose={onClose} width={520}
      footer={<>{onRemove && <button className="btn btn-danger" onClick={onRemove} disabled={used > 0} title={used > 0 ? 'Nhóm đang dùng — đánh dấu ngừng dùng' : undefined} data-testid="su-g-del"><Trash2 size={13} /> Xoá</button>}
        {err ? <div className="form-error grow" data-testid="su-g-err">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="su-g-save"><Pencil size={13} /> Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Mã nhóm</span><input className="inp" value={code} maxLength={30} onChange={(e) => setCode(e.target.value)} placeholder="Ví dụ TRANG, KH01, CO40" data-testid="su-g-code" /></label>
        <label className="fld"><span>Tên nhóm</span><input className="inp" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} placeholder="Màu trắng; Khuôn 01; Cỡ 40" data-testid="su-g-name" /></label>
      </div>
      <label className="fld" style={{ marginTop: 8 }}><span>Ghi chú</span><input className="inp" value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} /></label>
      <label className="fld-check" style={{ marginTop: 8 }}><input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} data-testid="su-g-active" /> Đang dùng</label>
      {row && used > 0 && <p className="muted small">Đang dùng ở {row.routing_ops} công đoạn quy trình, {row.open_ops} công đoạn lệnh mở.</p>}
    </Dialog>
  );
}
