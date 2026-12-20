import { useEffect, useState } from 'react';
import { Check, GitBranch } from 'lucide-react';
import { MoneyInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Giữ kế hoạch ổn định, nhắc điều chỉnh, truy nhu cầu (268)

export type Advice = {
  id: number; item_id: number; item_code: string; item_name: string; unit: string; action: 'in' | 'out' | 'overdue' | 'reduce' | 'cancel'; doc_kind: 'PO' | 'PR' | 'MO' | 'SC'; doc_id: number;
  quantity: number; new_quantity: number; old_date: string; new_date: string | null; reason: string; applied_at: string | null; applied_by_name: string | null; doc_no: string | null;
  doc_status: string | null; partner_name: string | null;
};
const ACTION: Record<Advice['action'], [string, string]> = {
  overdue: ['Quá hạn, đang cần ngay', 'badge badge-err'], in: ['Kéo sớm', 'badge badge-err'], out: ['Dời muộn', 'badge'], reduce: ['Giảm số lượng', 'badge'], cancel: ['Không còn cần', 'badge'],
};
const DOC: Record<string, string> = { PO: 'Đơn mua', PR: 'Đề nghị mua', MO: 'Lệnh sản xuất', SC: 'Lệnh gia công', SO: 'Đơn bán' };
const KIND: Record<string, string> = {
  ...DOC, OH: 'Tồn kho', FC: 'Dự báo', OUT: 'Xuất kho', DEP: 'Lệnh dự kiến', PLAN: 'Lệnh dự kiến', MPS: 'Kế hoạch đã chốt', WIP: 'Đã hoàn thành, chưa nhập kho', IN: 'Nhập kho', TR: 'Điều chuyển giữa nhà máy', BY: 'Phụ phẩm lệnh sản xuất', BYP: 'Phụ phẩm lệnh dự kiến', NONE: 'Chưa có nguồn', FREE: 'Không có nhu cầu',
};

export function openMrpDoc(kind: string, id: number) {
  const path = { PO: 'purchase/orders', PR: 'purchase/requests', SO: 'sales/orders', MO: 'costing/production-orders', BY: 'costing/production-orders', TR: 'inventory/plant-transfers', SC: 'inventory/subcontract', TOLL: 'costing/toll-orders' }[kind];
  if (path) drillTo(path, { open: id });
}

type Settings = { fence_days: number | null; advice: boolean; tolerance: number; horizon: number | null; own_fence: number };

export function MrpSettingsDialog({ onClose }: { onClose: () => void }) {
  const [s, setS] = useState<Settings | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => { get<Settings>('/mrp/settings').then(setS, (e) => setErr(errorText(e))); }, []);
  async function save() {
    if (!s) return;
    try {
      await put('/mrp/settings', { fence_days: s.fence_days || null, advice: s.advice, tolerance: s.tolerance || 0, horizon: s.horizon || null });
      toast('Đã lưu. Áp dụng từ lần chạy hoạch định sau.');
      onClose();
    } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title="Tuỳ chọn hoạch định" onClose={onClose} width={600}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={!s} onClick={save} data-testid="mrp-set-save">Lưu</button></>}>
      {s && <div className="mrp-set" data-testid="mrp-settings">
        <label className="fld"><span>Số ngày giữ nguyên, tính từ ngày chạy</span>
          <MoneyInput value={s.fence_days} placeholder="Không giữ" onChange={(v) => setS({ ...s, fence_days: v })} /></label>
        <p className="muted small">Trong khoảng này phần mềm không tự đề xuất mua, sản xuất. Thiếu thì đề xuất vào ngày đầu tiên sau khoảng và đánh dấu trễ. Áp dụng cho cả hàng mua và hàng sản xuất;
          mặt hàng khai số riêng ở Vật tư hàng hoá thì theo số riêng{s.own_fence > 0 ? ` (đang có ${s.own_fence} mặt hàng)` : ''}.</p>
        <label className="chk"><input type="checkbox" checked={s.advice} data-testid="mrp-set-advice" onChange={(e) => setS({ ...s, advice: e.target.checked })} /> Nhắc điều chỉnh đơn mua, lệnh đang có</label>
        <p className="muted small">Khi bật, thiếu hàng mà đã có đơn hoặc lệnh ghi ngày muộn hơn thì phần mềm nhắc kéo sớm, không đề xuất đặt thêm.</p>
        <div className="mrp-set-two">
          <label className="fld"><span>Bỏ qua khi lệch dưới (ngày)</span><MoneyInput value={s.tolerance} disabled={!s.advice} onChange={(v) => setS({ ...s, tolerance: v ?? 0 })} /></label>
          <label className="fld"><span>Kéo sớm tối đa (ngày)</span><MoneyInput value={s.horizon} disabled={!s.advice} placeholder="Không giới hạn" onChange={(v) => setS({ ...s, horizon: v })} /></label>
        </div>
      </div>}
    </Dialog>
  );
}

export function AdviceTab({ runId, rows, enabled, onApplied, onPeg }: { runId: number | null; rows: Advice[]; enabled: boolean; onApplied: () => void; onPeg: (a: Advice) => void }) {
  const [on, setOn] = useState<Set<number>>(new Set());
  const [move, setMove] = useState(true);
  const [busy, setBusy] = useState(false);
  useEffect(() => setOn(new Set()), [runId, rows]);
  const usable = (a: Advice) => a.doc_kind === 'MO' && !a.applied_at && a.doc_status === 'open';
  const pick = rows.filter(usable);
  const toggle = (id: number) => setOn((s) => { const n = new Set(s); if (!n.delete(id)) n.add(id); return n; });
  async function apply() {
    const chosen = rows.filter((a) => on.has(a.id));
    if (!(await confirmDialog(<>Sửa {new Set(chosen.map((a) => a.doc_id)).size} lệnh sản xuất theo {chosen.length} dòng nhắc đã chọn?
      {chosen.some((a) => a.action === 'cancel') && <> Lệnh không còn cần sẽ bị <b>huỷ</b>.</>}</>, { title: 'Áp dụng nhắc điều chỉnh', okText: 'Áp dụng' }))) return;
    setBusy(true);
    try {
      const r = await post<{ text: string }[]>(`/mrp/runs/${runId}/advices/apply`, { ids: chosen.map((a) => a.id), move_start: move });
      toast(`Đã sửa. ${r.map((x) => x.text).join('. ')}.`);
      onApplied();
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }
  if (rows.length === 0) return <div className="muted pad" data-testid="adv-empty">{!runId ? 'Chưa có lần chạy.' : enabled ? 'Không có đơn, lệnh nào cần điều chỉnh.'
    : 'Lần chạy này không xét nhắc điều chỉnh. Bật ở nút Tuỳ chọn rồi chạy lại.'}</div>;
  return (
    <div className="mrp-adv">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={busy || on.size === 0 || !can('voucher.edit')} onClick={apply} data-testid="adv-apply"><Check size={14} /> Áp dụng cho lệnh sản xuất{on.size ? ` (${on.size})` : ''}</button>
        <label className="tb-field" title="Chỉ dời ngày lệnh khi lệnh chưa xuất vật tư, chưa báo hoàn thành"><input type="checkbox" checked={move} onChange={(e) => setMove(e.target.checked)} /> Dời cả ngày lệnh</label>
        <span className="muted small">Đơn mua, đề nghị mua, lệnh gia công: bấm số chứng từ để mở, thống nhất với nhà cung cấp rồi tự sửa.</span>
      </div>
      <div className="mrp-adv-scroll">
        <table className="plain-table" data-testid="adv-table">
          <thead><tr>
            <th style={{ width: 34 }}><input type="checkbox" aria-label="Chọn mọi lệnh sản xuất" disabled={pick.length === 0} checked={pick.length > 0 && pick.every((a) => on.has(a.id))}
              onChange={(e) => setOn(new Set(e.target.checked ? pick.map((a) => a.id) : []))} /></th>
            <th>Nên làm</th><th>Chứng từ</th><th>Mặt hàng</th><th className="num">Còn phải nhận / làm</th><th className="num">Nên còn</th><th>Ngày đang ghi</th><th>Nên đổi thành</th><th>Lý do</th><th />
          </tr></thead>
          <tbody>{rows.map((a) => (
            <tr key={a.id} data-testid={`adv-${a.action}-${a.item_code}`}>
              <td>{a.doc_kind === 'MO' && <input type="checkbox" aria-label={`Chọn ${a.doc_no} ${a.item_code}`} disabled={!usable(a)} checked={on.has(a.id)} onChange={() => toggle(a.id)} />}</td>
              <td><span className={ACTION[a.action][1]}>{ACTION[a.action][0]}</span></td>
              <td>{a.doc_no ? <button type="button" className="link-btn" onClick={() => openMrpDoc(a.doc_kind, a.doc_id)}>{a.doc_no}</button> : <span className="muted">đã xoá</span>}
                <div className="muted small">{DOC[a.doc_kind]}{a.partner_name ? `, ${a.partner_name}` : ''}</div></td>
              <td><b>{a.item_code}</b> {a.item_name}</td>
              <td className="num">{fmtMoney(a.quantity, 3)} {a.unit}</td>
              <td className="num">{a.action === 'reduce' || a.action === 'cancel' ? fmtMoney(a.new_quantity, 3) || '0' : ''}</td>
              <td>{fmtDate(a.old_date)}</td>
              <td>{a.new_date ? <b>{fmtDate(a.new_date)}</b> : ''}</td>
              <td>{a.reason}</td>
              <td className="nowrap">{a.applied_at ? <span className="muted small">Đã áp dụng{a.applied_by_name ? `, ${a.applied_by_name}` : ''}</span>
                : <button className="btn btn-sm" title="Đang phục vụ đơn bán nào" onClick={() => onPeg(a)}><GitBranch size={13} /> Phục vụ ai</button>}</td>
            </tr>))}</tbody>
        </table>
      </div>
    </div>
  );
}

type PegRow = { level: number; item_code: string; item_name: string; unit: string; quantity: number; kind: string; doc: number | null; source: string; date: string; late_days: number };
type PegSale = { order_id: number; order_no: string; partner_code: string; partner_name: string; item_code: string; item_name: string; unit: string; date: string; quantity: number; late_days: number };
type PegView = { end_date: string; serves: PegRow[]; sources: PegRow[]; sales: PegSale[] };

const late = (n: number) => (n > 0 ? <span className="text-err">muộn {n} ngày</span> : '');

function PegTable({ rows, testid }: { rows: PegRow[]; testid: string }) {
  return (
    <table className="plain-table" data-testid={testid}>
      <thead><tr><th>Chứng từ</th><th>Mặt hàng</th><th className="num">Số lượng</th><th>Ngày</th><th>So với ngày cần</th></tr></thead>
      <tbody>{rows.map((r, i) => (
        <tr key={i}>
          <td style={{ paddingLeft: 8 + r.level * 20 }}>{r.level > 0 && <span className="muted">└ </span>}
            {DOC[r.kind] && r.doc ? <button type="button" className="link-btn" onClick={() => openMrpDoc(r.kind, r.doc!)}>{r.source}</button>
              : r.kind === 'NONE' ? <span className="text-err">{r.source}</span> : r.source}
            {!DOC[r.kind] && r.source !== KIND[r.kind] && r.kind !== 'NONE' && r.kind !== 'DEP' && <span className="muted small"> ({KIND[r.kind] ?? r.kind})</span>}</td>
          <td><b>{r.item_code}</b> {r.item_name}</td>
          <td className="num">{fmtMoney(r.quantity, 3)} {r.unit}</td>
          <td>{r.kind === 'OH' || r.kind === 'NONE' || r.kind === 'FREE' ? '' : fmtDate(r.date)}</td>
          <td>{late(r.late_days)}</td>
        </tr>))}</tbody>
    </table>
  );
}

/** Nguồn này phục vụ đơn bán nào, nhu cầu này lấy từ đâu. runId: theo số liệu lần chạy; bỏ trống: tính ngay theo số liệu hiện tại. */
export function PeggingDialog({ kind, doc, title, runId, onClose }: { kind: string; doc: number; title: string; runId?: number; onClose: () => void }) {
  const [v, setV] = useState<PegView | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => {
    setV(null); setErr('');
    get<PegView>(runId ? `/mrp/runs/${runId}/pegging` : '/mrp/pegging', { kind, doc }).then(setV, (e) => setErr(errorText(e)));
  }, [kind, doc, runId]);
  const lateSales = v?.sales.filter((s) => s.late_days > 0) ?? [];
  return (
    <Dialog title={`Phục vụ nhu cầu nào: ${title}`} onClose={onClose} width="min(1040px, calc(96vw / var(--z, 1)))" footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div className="mrp-peg" data-testid="peg-dialog">
        {err && <div className="form-error">{err}</div>}
        {!v && !err && <div className="muted pad">Đang tính…</div>}
        {v && kind !== 'SO' && <>
          <h4>Đơn bán phụ thuộc {lateSales.length > 0 && <span className="text-err small">{new Set(lateSales.map((s) => s.partner_code)).size} khách có thể nhận hàng muộn</span>}</h4>
          {v.sales.length === 0 ? <p className="muted">Không phục vụ đơn bán nào đến {fmtDate(v.end_date)}.</p>
            : <table className="plain-table" data-testid="peg-sales">
              <thead><tr><th>Đơn bán</th><th>Khách hàng</th><th>Mặt hàng</th><th className="num">Số lượng</th><th>Ngày giao</th><th>Dự kiến</th></tr></thead>
              <tbody>{v.sales.map((s, i) => (
                <tr key={i}><td><button type="button" className="link-btn" onClick={() => openMrpDoc('SO', s.order_id)}>{s.order_no}</button></td><td><b>{s.partner_code}</b> {s.partner_name}</td>
                  <td><b>{s.item_code}</b> {s.item_name}</td><td className="num">{fmtMoney(s.quantity, 3)} {s.unit}</td><td>{fmtDate(s.date)}</td><td>{s.late_days > 0 ? late(s.late_days) : 'kịp'}</td></tr>))}</tbody>
            </table>}
          <h4>Phục vụ qua các cấp</h4>
          {v.serves.length === 0 ? <p className="muted">Không còn phần nào chờ nhận hoặc chờ làm.</p> : <PegTable rows={v.serves} testid="peg-serves" />}
        </>}
        {v && kind !== 'PO' && kind !== 'PR' && <>
          <h4>{kind === 'SO' ? 'Hàng giao cho đơn này lấy từ đâu' : 'Vật tư lấy từ đâu'}</h4>
          {v.sources.length === 0 ? <p className="muted">{kind === 'SO' ? 'Đơn không còn phần nào phải giao.' : 'Không còn vật tư phải xuất.'}</p> : <PegTable rows={v.sources} testid="peg-sources" />}
        </>}
        {v && <p className="muted small">Gắn theo thứ tự ngày: hàng có trước phục vụ nhu cầu đến trước. Phần mềm không giữ chỗ hàng cho đơn nào, có đơn mới hoặc đổi ngày thì kết quả đổi theo.
          {runId ? ` Theo số liệu lần chạy #${runId}.` : ' Tính theo số liệu hiện tại, mọi kho.'}</p>}
      </div>
    </Dialog>
  );
}
