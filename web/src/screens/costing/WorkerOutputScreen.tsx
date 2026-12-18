import { useCallback, useEffect, useMemo, useState } from 'react';
import { CheckCircle2, History, Lock, Pencil, RefreshCw, RotateCcw, Send, Unlock, Users } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Dialog, Empty, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { useShopfloorOn } from './ShopfloorScreen';
import '../../styles/plan.css';

// ================================================================ Sản lượng công nhân (275): xác nhận, chốt tháng, gửi lương sản phẩm của HRM

type Line = { id: number; work_date: string; shift_code: string | null; pay_code: string | null; qty: number; defect_qty: number; hours: number; status: 'draft' | 'confirmed'; edited: boolean;
  sent_at: string | null; send_error: string | null; hrm: 'unsent' | 'sent' | 'changed'; worker_code: string; worker_name: string; team: string | null; order_code: string; item_code: string; item_name: string;
  unit: string; seq: number; operation_name: string; work_center_code: string | null; report_id: number; closed: boolean; confirmed_name: string | null; confirmed_at: string | null };
type Data = { rows: Line[]; voids: { id: number; work_date: string; worker_code: string; pay_code: string | null; sent_at: string | null; send_error: string | null }[]; closed_months: string[]; teams: string[] };
type Conn = { base_url: string; key_hint: string; sync_team: boolean; send_when: 'closed' | 'confirmed'; last_sync_at: string | null; last_sync_note: string | null; updated_at: string };

const HRM: Record<Line['hrm'], string> = { unsent: 'Chưa gửi', sent: 'Đã gửi', changed: 'Đổi sau khi gửi' };
const monthOf = (iso: string) => iso.slice(0, 7);

export function WorkerOutputScreen() {
  const on = useShopfloorOn();
  const [tab, setTab] = useState<'output' | 'hrm'>('output');
  if (on === null) return <Empty text="Đang tải…" />;
  if (!on) return <Empty text="Đơn vị chưa bật điều hành xưởng. Quản trị bật ở Hệ thống › Phân hệ sử dụng." />;
  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg" data-testid="wo-tabs">
          <button className={tab === 'output' ? 'on' : ''} onClick={() => setTab('output')}>Sản lượng</button>
          <button className={tab === 'hrm' ? 'on' : ''} onClick={() => setTab('hrm')} data-testid="wo-tab-hrm">Kết nối HRM</button>
        </div>
      </div>
      {tab === 'output' ? <OutputTab /> : <HrmTab />}
    </div>
  );
}

function OutputTab() {
  const [month, setMonth] = useState(monthOf(isoToday()));
  const [team, setTeam] = useState('');
  const [status, setStatus] = useState('');
  const [d, setD] = useState<Data | null>(null);
  const [sel, setSel] = useState<Line | null>(null);
  const [checked, setChecked] = useState<number[]>([]);
  const [editing, setEditing] = useState<Line | null>(null);
  const [history, setHistory] = useState<Line | null>(null);
  const [y, m] = month.split('-').map(Number);
  const from = `${month}-01`;
  const to = new Date(Date.UTC(y, m, 0)).toISOString().slice(0, 10);
  const load = useCallback(() => get<Data>('/shopfloor/output', { from, to, team: team || undefined, status: status || undefined }).then((x) => { setD(x); setChecked([]); }, (e) => toast(errorText(e), 'error')), [from, to, team, status]);
  useEffect(() => { void load(); }, [load]);
  const closed = d?.closed_months.some((x) => x.startsWith(month)) ?? false;
  const rows = d?.rows ?? [];
  const cols = useMemo<Column<Line>[]>(() => [
    { key: 'pick', title: '', width: 34, render: (r) => <input type="checkbox" aria-label="Chọn" checked={checked.includes(r.id)} onChange={() => setChecked((c) => (c.includes(r.id) ? c.filter((x) => x !== r.id) : [...c, r.id]))} /> },
    { key: 'work_date', title: 'Ngày', width: 90, type: 'date' }, { key: 'shift_code', title: 'Ca', width: 50 }, { key: 'team', title: 'Tổ', width: 100 },
    { key: 'worker_code', title: 'Mã NV', width: 80 }, { key: 'worker_name', title: 'Họ tên', width: 150 }, { key: 'order_code', title: 'Lệnh', width: 110 },
    { key: 'item_code', title: 'Sản phẩm', width: 90 }, { key: 'operation', title: 'Công đoạn', width: 130, value: (r) => `${r.seq} ${r.operation_name}` }, { key: 'pay_code', title: 'Mã CĐ lương', width: 90, value: (r) => r.pay_code ?? '(chưa có)' },
    { key: 'qty', title: 'Số làm', width: 80, type: 'number', decimals: 3, total: true }, { key: 'defect_qty', title: 'Số lỗi', width: 70, type: 'number', decimals: 3, total: true },
    { key: 'hours', title: 'Giờ', width: 60, type: 'number', decimals: 3, total: true },
    { key: 'status', title: 'Trạng thái', width: 110, value: (r) => (r.status === 'confirmed' ? 'Đã xác nhận' : 'Chưa xác nhận') + (r.edited ? ', đã sửa' : '') },
    { key: 'confirmed_name', title: 'Người xác nhận', width: 170, value: (r) => (r.confirmed_name ? `${r.confirmed_name}${r.confirmed_at ? ' · ' + fmtDateTime(r.confirmed_at) : ''}` : '') },
    { key: 'hrm', title: 'HRM', width: 120, value: (r) => (r.send_error ? 'Lỗi: ' + r.send_error : HRM[r.hrm]), cellClass: (r) => (r.send_error ? 'sf-err' : undefined) },
  ], [checked]);
  async function confirm(undo: boolean) {
    const ids = checked.length ? checked : rows.filter((r) => r.status === (undo ? 'confirmed' : 'draft')).map((r) => r.id);
    if (ids.length === 0) return toast('Không có dòng để ' + (undo ? 'bỏ xác nhận.' : 'xác nhận.'), 'error');
    if (!checked.length && !(await confirmDialog(`${undo ? 'Bỏ xác nhận' : 'Xác nhận'} ${ids.length} dòng đang hiện?`))) return;
    try { const r = await post<{ count: number }>('/shopfloor/output/confirm', { ids, undo }); toast(`Đã ${undo ? 'bỏ xác nhận' : 'xác nhận'} ${r.count} dòng.`); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function close(reopen: boolean) {
    if (!(await confirmDialog(reopen ? `Mở lại sản lượng tháng ${m}/${y}? Sau đó sửa, xoá báo cáo được như thường.` : `Chốt sản lượng tháng ${m}/${y}? Sau khi chốt chỉ sửa bằng điều chỉnh có lý do, không xoá được báo cáo công đoạn của tháng.`))) return;
    try { await post(reopen ? '/shopfloor/output/reopen' : '/shopfloor/output/close', { month: from }); toast(reopen ? 'Đã mở lại.' : 'Đã chốt tháng.'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function send() {
    try {
      const t = await post<{ sent: number; added: number; updated: number; unchanged: number; errors: string[]; no_pay_code: number }>('/shopfloor/output/send', { month: from, dry_run: true });
      if (t.sent === 0) return toast(t.no_pay_code ? `Không có dòng để gửi. ${t.no_pay_code} dòng thiếu mã công đoạn lương.` : 'Không có dòng mới để gửi.');
      if (!(await confirmDialog(`HRM kiểm thử ${t.sent} dòng: thêm ${t.added}, cập nhật ${t.updated}, giữ nguyên ${t.unchanged}, lỗi ${t.errors.length}.${t.errors.length ? ' ' + t.errors.slice(0, 3).join(' | ') : ''}${t.no_pay_code ? ` ${t.no_pay_code} dòng thiếu mã công đoạn lương chưa gửi.` : ''} Gửi thật?`))) return;
      const r = await post<{ sent: number; added: number; updated: number; errors: string[] }>('/shopfloor/output/send', { month: from });
      toast(`Đã gửi ${r.sent} dòng: thêm ${r.added}, cập nhật ${r.updated}${r.errors.length ? `, lỗi ${r.errors.length}` : ''}.`, r.errors.length ? 'error' : 'ok');
      void load();
    } catch (e) { toast(errorText(e), 'error'); }
  }
  return (
    <>
      <div className="toolbar">
        <label className="tb-field">Tháng <input className="inp" type="month" value={month} onChange={(e) => e.target.value && setMonth(e.target.value)} data-testid="wo-month" /></label>
        <label className="tb-field">Tổ <select className="inp tb-select" value={team} onChange={(e) => setTeam(e.target.value)}><option value="">Tất cả</option>{d?.teams.map((t) => <option key={t}>{t}</option>)}</select></label>
        <label className="tb-field">Trạng thái <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)}><option value="">Tất cả</option><option value="draft">Chưa xác nhận</option><option value="confirmed">Đã xác nhận</option></select></label>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!sel || !can('voucher.edit') || (sel.closed && !can('voucher.post'))} onClick={() => setEditing(sel)} data-testid="wo-edit"><Pencil size={14} /> {sel?.closed ? 'Điều chỉnh' : 'Sửa'}</button>
        <button className="btn" disabled={!sel} onClick={() => setHistory(sel)}><History size={14} /> Lịch sử</button>
        <button className="btn btn-primary" disabled={!can('voucher.edit') || closed} onClick={() => void confirm(false)} data-testid="wo-confirm"><CheckCircle2 size={14} /> Xác nhận{checked.length ? ` (${checked.length})` : ''}</button>
        <button className="btn" disabled={!can('voucher.edit') || closed} onClick={() => void confirm(true)}><RotateCcw size={14} /> Bỏ xác nhận</button>
        <span className="toolbar-sep" />
        {closed
          ? <button className="btn" disabled={!can('sys.admin')} onClick={() => void close(true)}><Unlock size={14} /> Mở lại tháng</button>
          : <button className="btn" disabled={!can('voucher.post')} onClick={() => void close(false)} data-testid="wo-close"><Lock size={14} /> Chốt tháng</button>}
        <button className="btn" disabled={!can('voucher.post')} onClick={() => void send()} data-testid="wo-send"><Send size={14} /> Gửi HRM</button>
        <span className="grow" />
        <button className="icon-btn" onClick={() => void load()} title="Tải lại"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small pad" data-testid="wo-note">
        {closed ? <b>Tháng {m}/{y} đã chốt. </b> : null}
        Mỗi dòng là phần của một công nhân trong một lần báo ở trạm: số làm, số lỗi chia theo giờ có mặt. Tổ trưởng sửa (ghi lý do) rồi xác nhận; kế toán chốt tháng và gửi HRM tính lương sản phẩm.
        {d && d.voids.some((v) => !v.sent_at) && <> {d.voids.filter((v) => !v.sent_at).length} dòng đã gửi HRM mà báo cáo bị xoá sẽ gửi số 0.</>}
      </div>
      <DataGrid rows={rows} columns={cols} rowKey={(r) => r.id} loading={!d} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)} onOpen={(r) => can('voucher.edit') && (!r.closed || can('voucher.post')) && setEditing(r)}
        storageKey="costing/worker-output" exportName="San luong cong nhan" emptyText="Chưa có sản lượng báo từ trạm trong tháng" />
      {editing && <EditDialog row={editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setSel(null); void load(); }} />}
      {history && <HistoryDialog row={history} onClose={() => setHistory(null)} />}
    </>
  );
}

function EditDialog({ row, onClose, onDone }: { row: Line; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ qty: String(row.qty), defect_qty: String(row.defect_qty), hours: String(row.hours), reason: '' });
  const [err, setErr] = useState('');
  const num = (s: string) => Number(s.replace(',', '.'));
  async function save() {
    try { await put(`/shopfloor/output/${row.id}`, { qty: num(f.qty), defect_qty: num(f.defect_qty), hours: num(f.hours), reason: f.reason }); toast(row.closed ? 'Đã lập điều chỉnh.' : 'Đã sửa, cần xác nhận lại.'); onDone(); } catch (e) { setErr(errorText(e)); }
  }
  return (
    <Dialog title={`${row.closed ? 'Điều chỉnh sau chốt' : 'Sửa'}: ${row.worker_code} ${row.worker_name}, ${fmtDate(row.work_date)}`} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow" data-testid="wo-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="wo-save">Lưu</button></>}>
      <p className="muted small">{row.order_code} · {row.item_code} · CĐ {row.seq} {row.operation_name}. Báo cáo gốc: phần của cả trạm không đổi; chỉ sửa phần tính cho người này.</p>
      <div className="form-grid">
        <label className="fld"><span>Số làm</span><input className="inp" inputMode="decimal" value={f.qty} onChange={(e) => setF({ ...f, qty: e.target.value })} data-testid="wo-qty" /></label>
        <label className="fld"><span>Số lỗi</span><input className="inp" inputMode="decimal" value={f.defect_qty} onChange={(e) => setF({ ...f, defect_qty: e.target.value })} /></label>
        <label className="fld"><span>Giờ</span><input className="inp" inputMode="decimal" value={f.hours} onChange={(e) => setF({ ...f, hours: e.target.value })} /></label>
        <label className="fld span3"><span>Lý do<i className="req">*</i></span><input className="inp" maxLength={300} value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} data-testid="wo-reason" /></label>
      </div>
      {row.hrm !== 'unsent' && <p className="muted small">Dòng đã gửi HRM: lưu xong bấm Gửi HRM để gửi lại số mới. HRM đã chốt tháng lương thì báo lỗi, khi đó điều chỉnh ở HRM.</p>}
    </Dialog>
  );
}

function HistoryDialog({ row, onClose }: { row: Line; onClose: () => void }) {
  const [h, setH] = useState<{ kind: string; old_qty: number | null; new_qty: number | null; old_hours: number | null; new_hours: number | null; reason: string | null; at: string; user_name: string | null }[] | null>(null);
  useEffect(() => { get<typeof h>(`/shopfloor/output/${row.id}/history`).then(setH, (e) => toast(errorText(e), 'error')); }, [row.id]);
  const K: Record<string, string> = { edit: 'Sửa', adjust: 'Điều chỉnh sau chốt', confirm: 'Xác nhận', unconfirm: 'Bỏ xác nhận' };
  return (
    <Dialog title={`Lịch sử: ${row.worker_code} ${row.worker_name}, ${fmtDate(row.work_date)}`} onClose={onClose} width={680} footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <table className="mini-table" data-testid="wo-history"><thead><tr><th>Lúc</th><th>Người</th><th>Việc</th><th className="num">Số làm</th><th className="num">Giờ</th><th>Lý do</th></tr></thead>
        <tbody>{(h ?? []).map((x, i) => <tr key={i}><td>{fmtDateTime(x.at)}</td><td>{x.user_name}</td><td>{K[x.kind] ?? x.kind}</td>
          <td className="num">{x.new_qty != null ? `${fmtMoney(x.old_qty, 3)} → ${fmtMoney(x.new_qty, 3)}` : ''}</td><td className="num">{x.new_hours != null ? `${fmtMoney(x.old_hours, 3)} → ${fmtMoney(x.new_hours, 3)}` : ''}</td><td>{x.reason}</td></tr>)}</tbody></table>
      {h && h.length === 0 && <div className="muted small">Chưa sửa lần nào.</div>}
    </Dialog>
  );
}

function HrmTab() {
  const [c, setC] = useState<{ configured: boolean; connection: Conn | null } | null>(null);
  const [f, setF] = useState({ base_url: '', api_key: '', sync_team: true, send_when: 'closed' as Conn['send_when'] });
  const [err, setErr] = useState('');
  const admin = can('sys.admin');
  const load = () => get<{ configured: boolean; connection: Conn | null }>('/shopfloor/hrm').then((x) => {
    setC(x);
    if (x.connection) setF({ base_url: x.connection.base_url, api_key: '', sync_team: x.connection.sync_team, send_when: x.connection.send_when });
  }, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  async function save() {
    try { await put('/shopfloor/hrm', { ...f, api_key: f.api_key || null }); toast('Đã lưu kết nối HRM.'); setErr(''); void load(); } catch (e) { setErr(errorText(e)); }
  }
  async function remove() {
    if (!(await confirmDialog('Bỏ kết nối HRM? Khoá API đã lưu bị xoá.', { danger: true }))) return;
    try { await del('/shopfloor/hrm'); toast('Đã bỏ kết nối.'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  async function sync() {
    try { const r = await post<{ message: string; truncated: boolean }>('/shopfloor/hrm/sync-workers'); toast(r.message, r.truncated ? 'error' : 'ok'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  }
  if (!c) return <Empty text="Đang tải…" />;
  return (
    <div className="pad" style={{ maxWidth: 760 }}>
      <p>ERP gửi sản lượng đã xác nhận sang phần lương sản phẩm của HRM, và kéo danh sách công nhân từ HRM. Quản trị HRM cấp một khoá API gắn công ty, có phạm vi <b>hr.read</b> và <b>production.write</b>, và chọn nguồn sản lượng là MES ở màn kết nối của HRM.</p>
      <div className="form-grid">
        <label className="fld span3"><span>Địa chỉ HRM<i className="req">*</i></span><input className="inp" placeholder="https://hrm.congty.vn" value={f.base_url} disabled={!admin} onChange={(e) => setF({ ...f, base_url: e.target.value })} data-testid="hrm-url" /></label>
        <label className="fld span3"><span>Khoá API{c.connection ? ` (đang lưu: ${c.connection.key_hint}; để trống giữ khoá cũ)` : ''}</span>
          <input className="inp" type="password" autoComplete="new-password" value={f.api_key} disabled={!admin} onChange={(e) => setF({ ...f, api_key: e.target.value })} data-testid="hrm-key" /></label>
        <label className="fld"><span>Gửi HRM khi</span><select className="inp" value={f.send_when} disabled={!admin} onChange={(e) => setF({ ...f, send_when: e.target.value as Conn['send_when'] })} data-testid="hrm-when">
          <option value="closed">Đã chốt tháng</option><option value="confirmed">Đã xác nhận (gửi hằng ngày)</option></select></label>
        <label className="fld-check span2"><input type="checkbox" checked={f.sync_team} disabled={!admin} onChange={(e) => setF({ ...f, sync_team: e.target.checked })} /> Lấy tổ của công nhân theo phòng ban ở HRM</label>
      </div>
      {err && <div className="form-error" data-testid="hrm-err">{err}</div>}
      <div className="toolbar" style={{ padding: '8px 0' }}>
        <button className="btn btn-primary" disabled={!admin} onClick={() => void save()} data-testid="hrm-save">Lưu</button>
        {c.configured && <button className="btn" disabled={!admin} onClick={() => void remove()}>Bỏ kết nối</button>}
        <span className="toolbar-sep" />
        <button className="btn" disabled={!c.configured || !can('cat.edit')} onClick={() => void sync()} data-testid="hrm-sync"><Users size={14} /> Kéo công nhân từ HRM</button>
      </div>
      {c.connection?.last_sync_at && <p className="muted small" data-testid="hrm-last">Lần kéo gần nhất {fmtDateTime(c.connection.last_sync_at)}: {c.connection.last_sync_note}</p>}
      <p className="muted small">Kéo công nhân: thêm người mới (chưa có PIN, đặt PIN ở Điều hành xưởng, thẻ Công nhân), cập nhật họ tên, tổ; người đã nghỉ việc thì thôi làm. Không xoá công nhân vì sản lượng đã báo còn dùng cho lương, kế toán. HRM trả tối đa 1.000 người một lần.</p>
      <p className="muted small">Địa chỉ phải dùng https. Khoá API lưu mã hoá, chỉ hiện vài ký tự đầu.</p>
    </div>
  );
}
