import { useEffect, useMemo, useState } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { fmtMoney, isoToday } from '../../lib/format';
import '../../styles/plan.css';
import type { Op } from './OperationsScreen';

// ================================================================ Lý do hỏng, báo cáo làm lại, lệnh làm lại (272)

export type DefectReason = { id: number; code: string; name: string; repairable: boolean; note: string | null; is_active: boolean; used: boolean };
export type DefectLine = { kind: 'scrap' | 'rework'; reason_id: number | null; quantity: number | null };
const q3 = (v: number | null | undefined) => fmtMoney(Number(v ?? 0), 3);

export function useDefectReasons() {
  const [data, setData] = useState<{ required: boolean; reasons: DefectReason[] }>({ required: false, reasons: [] });
  useEffect(() => { get<typeof data>('/production-ops/defects/reasons').then(setData, () => undefined); }, []);
  return data;
}

export const defectBody = (rows: DefectLine[]) => rows.filter((r) => r.reason_id && r.quantity).map((r) => ({ kind: r.kind, reason_id: r.reason_id, quantity: r.quantity }));

/** Bảng số lượng theo lý do; chỉ hiện khi có phần hỏng hoặc cần làm lại. */
export function DefectTable({ rows, setRows, scrap, rework, reasons, required }: { rows: DefectLine[]; setRows: (r: DefectLine[]) => void; scrap: number; rework: number; reasons: DefectReason[]; required: boolean }) {
  if (scrap + rework <= 0) return null;
  const left = (k: DefectLine['kind']) => (k === 'scrap' ? scrap : rework) - rows.filter((r) => r.kind === k).reduce((s, r) => s + (r.quantity ?? 0), 0);
  const add = () => { const kind = scrap > 0 && left('scrap') > 0 ? 'scrap' : rework > 0 ? 'rework' : 'scrap'; setRows([...rows, { kind, reason_id: null, quantity: Math.max(0, left(kind)) || null }]); };
  const set = (k: number, p: Partial<DefectLine>) => setRows(rows.map((r, i) => (i === k ? { ...r, ...p } : r)));
  if (reasons.filter((r) => r.is_active).length === 0) return <div className="muted small" style={{ marginTop: 8 }}>Chưa có danh mục lý do hỏng. Khai ở Giá thành › Tỷ lệ hỏng, làm lại để báo cáo theo lý do.</div>;
  return (
    <div style={{ marginTop: 8 }} data-testid="df-table">
      <table className="lines-table tl-table">
        <thead><tr><th style={{ width: 150 }}>Phần</th><th>Lý do{required && <i className="req">*</i>}</th><th style={{ width: 130 }}>Số lượng</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>{rows.map((r, k) => {
          const opts: ComboOption[] = reasons.filter((x) => x.is_active && (r.kind === 'scrap' || x.repairable)).map((x) => ({ value: String(x.id), code: x.code, label: x.name }));
          return (
            <tr key={k}><td><select className="inp" aria-label="Phần" value={r.kind} onChange={(e) => set(k, { kind: e.target.value as DefectLine['kind'], reason_id: null })}>{scrap > 0 && <option value="scrap">Hỏng</option>}{rework > 0 && <option value="rework">Cần làm lại</option>}</select></td>
              <td><Combo value={r.reason_id ? String(r.reason_id) : null} options={opts} dropdownWidth={360} placeholder="Chọn lý do" onChange={(v) => set(k, { reason_id: v ? Number(v) : null })} /></td>
              <td><MoneyInput value={r.quantity} decimals={3} onChange={(v) => set(k, { quantity: v })} /></td>
              <td><button className="icon-btn" title="Bỏ dòng" aria-label="Bỏ dòng" onClick={() => setRows(rows.filter((_, i) => i !== k))}><Trash2 size={13} /></button></td></tr>);
        })}</tbody>
      </table>
      <div className="row-inline" style={{ marginTop: 6 }}><button className="btn btn-sm" onClick={add} data-testid="df-add"><Plus size={13} /> Thêm lý do</button>
        {(['scrap', 'rework'] as const).filter((k) => left(k) !== 0 && rows.length > 0).map((k) => <span key={k} className="muted small">{k === 'scrap' ? 'Hỏng' : 'Cần làm lại'} còn {q3(left(k))} chưa ghi lý do</span>)}</div>
    </div>
  );
}

/** Báo cáo làm lại: số đạt, hỏng lấy từ số đang chờ làm lại của công đoạn; giờ ghi ở công đoạn này và các công đoạn trước. */
export function ReworkReportDialog({ op, onClose, onDone }: { op: Op; onClose: () => void; onDone: () => void }) {
  const { reasons, required } = useDefectReasons();
  const [date, setDate] = useState<string | null>(isoToday());
  const [good, setGood] = useState<number | null>(Number(op.pending_rework));
  const [scrap, setScrap] = useState<number | null>(null);
  const [defects, setDefects] = useState<DefectLine[]>([]);
  const [ops, setOps] = useState<Op[]>([]);
  const [hours, setHours] = useState<Record<number, { m: number | null; l: number | null }>>({});
  const [worker, setWorker] = useState('');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => { get<{ operations: Op[] }>(`/production-orders/${op.order_id}`).then((d) => setOps(d.operations.filter((o) => o.line_id === op.line_id && o.seq <= op.seq)), (e) => setErr(errorText(e))); }, [op]);
  const set = (id: number, p: Partial<{ m: number | null; l: number | null }>) => setHours((h) => ({ ...h, [id]: { ...(h[id] ?? { m: null, l: null }), ...p } }));
  async function save() {
    setBusy(true); setErr('');
    try {
      await post(`/production-ops/${op.id}/reports`, { date, good: good ?? 0, scrap: scrap ?? 0, is_rework: true, machine_hours: hours[op.id]?.m ?? 0, labor_hours: hours[op.id]?.l ?? null, worker: worker || null, note: note || null, defects: defectBody(defects),
        hours: ops.filter((o) => o.id !== op.id && ((hours[o.id]?.m ?? 0) > 0 || (hours[o.id]?.l ?? 0) > 0)).map((o) => ({ operation_id: o.id, machine_hours: hours[o.id]?.m ?? 0, labor_hours: hours[o.id]?.l ?? null })) });
      toast('Đã ghi kết quả làm lại.'); onDone();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={`Báo cáo làm lại, công đoạn ${op.seq} ${op.name} — lệnh ${op.order_code}`} onClose={onClose} width="min(780px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="rw-err">{err}</div> : <span className="muted small grow">{op.qc_required ? 'Công đoạn này phải kiểm: số làm lại đạt sẽ vào phiếu chờ kiểm.' : 'Giờ làm lại được tách riêng để biết tốn bao nhiêu.'}</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="rw-save">Lưu</button></>}>
      <div className="check-strip" style={{ marginBottom: 8 }}>Đang chờ làm lại {q3(op.pending_rework)} {op.unit}.</div>
      <div className="form-grid">
        <label className="fld"><span>Ngày<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Làm lại đạt</span><MoneyInput value={good} decimals={3} onChange={setGood} /></label>
        <label className="fld"><span>Vẫn hỏng, loại bỏ</span><MoneyInput value={scrap} decimals={3} onChange={setScrap} /></label>
        <label className="fld"><span>Tổ, người làm</span><input className="inp" value={worker} maxLength={200} onChange={(e) => setWorker(e.target.value)} /></label>
        <label className="fld span2"><span>Ghi chú</span><input className="inp" value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} /></label>
      </div>
      <DefectTable rows={defects} setRows={setDefects} scrap={scrap ?? 0} rework={0} reasons={reasons} required={required} />
      <table className="lines-table tl-table" style={{ marginTop: 10 }} data-testid="rw-hours">
        <thead><tr><th>Công đoạn đã làm lại</th><th style={{ width: 150 }}>Giờ máy</th><th style={{ width: 170 }}>Giờ công</th></tr></thead>
        <tbody>{ops.map((o) => <tr key={o.id}><td>{o.seq} {o.name} <span className="muted small">{o.work_center_code}</span></td><td><MoneyInput value={hours[o.id]?.m ?? null} decimals={3} onChange={(v) => set(o.id, { m: v })} /></td>
          <td><MoneyInput value={hours[o.id]?.l ?? null} decimals={3} placeholder={hours[o.id]?.m ? `trống = ${q3(hours[o.id].m! * o.crew)}` : ''} onChange={(v) => set(o.id, { l: v })} /></td></tr>)}</tbody>
      </table>
    </Dialog>
  );
}

export type ReworkSetup = { seqs: number[]; materials: { item_id: number | null; per_unit: number | null }[] };

/** Chọn công đoạn phải làm lại và vật tư thêm; dùng ở lệnh làm lại và khi xử lý hàng không đạt. */
export function ReworkSetupFields({ itemId, orderId, value, onChange }: { itemId: number; orderId: number | null; value: ReworkSetup; onChange: (v: ReworkSetup) => void }) {
  const items = useCatalog('items');
  const [ops, setOps] = useState<{ seq: number; name: string; center: string }[]>([]);
  useEffect(() => {
    const routing = () => get<{ seq: number; name: string; work_center_code: string }[]>(`/routings/${itemId}`).then((r) => setOps(r.map((o) => ({ seq: o.seq, name: o.name, center: o.work_center_code }))), () => setOps([]));
    if (!orderId) { void routing(); return; }
    get<{ lines: { id: number; item_id: number }[]; operations: Op[] }>(`/production-orders/${orderId}`).then((d) => {
      const line = d.lines.find((l) => l.item_id === itemId)?.id;
      const mine = d.operations.filter((o) => o.line_id === line);
      if (mine.length) setOps(mine.map((o) => ({ seq: o.seq, name: o.name, center: o.work_center_code }))); else void routing();
    }, () => void routing());
  }, [itemId, orderId]);
  const matOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && i.item_type !== 'service' && i.id !== itemId).map((i) => ({ value: String(i.id), code: i.code, label: i.name, sub: i.unit })), [items, itemId]);
  const setMat = (k: number, p: Partial<ReworkSetup['materials'][number]>) => onChange({ ...value, materials: value.materials.map((m, i) => (i === k ? { ...m, ...p } : m)) });
  return (
    <div data-testid="rs-fields">
      <div className="fld" style={{ marginTop: 8 }}><span>Công đoạn phải làm lại</span>
        {ops.length === 0 ? <div className="muted small">Sản phẩm chưa có quy trình công nghệ: lệnh làm lại báo hoàn thành trực tiếp.</div>
          : <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }}>{ops.map((o) => <label key={o.seq} className="fld-check"><input type="checkbox" checked={value.seqs.includes(o.seq)}
            onChange={(e) => onChange({ ...value, seqs: e.target.checked ? [...value.seqs, o.seq] : value.seqs.filter((s) => s !== o.seq) })} /> {o.seq} {o.name} <span className="muted small">{o.center}</span></label>)}</div>}
      </div>
      {value.materials.length > 0 && <table className="lines-table tl-table" style={{ marginTop: 8 }}>
        <thead><tr><th>Vật tư thêm</th><th style={{ width: 150 }}>Cho 1 sản phẩm</th><th style={{ width: 36 }} /></tr></thead>
        <tbody>{value.materials.map((m, k) => <tr key={k}><td><Combo value={m.item_id ? String(m.item_id) : null} options={matOpts} dropdownWidth={420} onChange={(v) => setMat(k, { item_id: v ? Number(v) : null })} /></td>
          <td><MoneyInput value={m.per_unit} decimals={6} onChange={(v) => setMat(k, { per_unit: v })} /></td><td><button className="icon-btn" title="Bỏ dòng" aria-label="Bỏ dòng" onClick={() => onChange({ ...value, materials: value.materials.filter((_, i) => i !== k) })}><Trash2 size={13} /></button></td></tr>)}</tbody>
      </table>}
      <button className="btn btn-sm" style={{ marginTop: 6 }} onClick={() => onChange({ ...value, materials: [...value.materials, { item_id: null, per_unit: null }] })}><Plus size={13} /> Thêm vật tư</button>
    </div>
  );
}

export const reworkBody = (v: ReworkSetup) => ({ seqs: v.seqs, materials: v.materials.filter((m) => m.item_id && m.per_unit) });

/** Lập lệnh làm lại từ một lệnh đã có, hoặc từ phiếu không phù hợp. */
export function ReworkOrderDialog({ orderId, orderCode, items, ncrId, quantity, onClose, onDone }: { orderId: number | null; orderCode: string | null; items: { item_id: number; item_code: string; item_name: string }[]; ncrId?: number; quantity?: number | null;
  onClose: () => void; onDone: (id: number) => void }) {
  const [item, setItem] = useState(items[0]?.item_id ?? 0);
  const [f, setF] = useState({ quantity: (quantity ?? null) as number | null, date: isoToday() as string | null, due: null as string | null, note: '' });
  const [setup, setSetup] = useState<ReworkSetup>({ seqs: [], materials: [] });
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  async function save() {
    setBusy(true); setErr('');
    try {
      const r = await post<{ id: number; code: string }>('/production-orders/rework', { of_order_id: orderId, item_id: item, quantity: f.quantity ?? 0, order_date: f.date, due_date: f.due, description: f.note || null, ncr_id: ncrId ?? null, ...reworkBody(setup) });
      toast(`Đã lập lệnh làm lại ${r.code}. Xuất hàng lỗi và vật tư thêm cho lệnh này.`); onDone(r.id);
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }
  return (
    <Dialog title={orderCode ? `Lệnh làm lại hàng của lệnh ${orderCode}` : 'Lệnh làm lại'} onClose={onClose} width="min(760px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow" data-testid="ro-err">{err}</div> : <span className="muted small grow">Vật tư của lệnh là chính hàng lỗi, một đổi một, cộng vật tư thêm. Chi phí làm lại theo dõi riêng ở lệnh này.</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={() => void save()} data-testid="ro-save">Lập lệnh</button></>}>
      <div className="form-grid">
        <label className="fld span2"><span>Sản phẩm</span><select className="inp" value={item} onChange={(e) => { setItem(Number(e.target.value)); setSetup({ seqs: [], materials: [] }); }}>{items.map((i) => <option key={i.item_id} value={i.item_id}>{i.item_code} {i.item_name}</option>)}</select></label>
        <label className="fld"><span>Số lượng làm lại<i className="req">*</i></span><MoneyInput value={f.quantity} decimals={3} onChange={(v) => setF({ ...f, quantity: v })} /></label>
        <label className="fld"><span>Ngày lệnh<i className="req">*</i></span><DateInput value={f.date} onChange={(v) => setF({ ...f, date: v })} /></label>
        <label className="fld"><span>Hạn xong</span><DateInput value={f.due} onChange={(v) => setF({ ...f, due: v })} /></label>
        <label className="fld"><span>Diễn giải</span><input className="inp" value={f.note} maxLength={500} placeholder="Tự ghi nếu để trống" onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
      {item > 0 && <ReworkSetupFields itemId={item} orderId={orderId} value={setup} onChange={setSetup} />}
    </Dialog>
  );
}
