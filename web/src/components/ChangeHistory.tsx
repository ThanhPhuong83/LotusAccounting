import { useEffect, useState } from 'react';
import { History, RotateCcw } from 'lucide-react';
import { Dialog, toast } from './ui';
import { errorText, get, post } from '../lib/api';
import { can } from '../lib/session';
import { fmtDateTime } from '../lib/format';

export type ChangeField = { field: string; label: string; old: string | null; new: string | null };
export type ChangeItem = { table: string; table_label: string; row_id: string; op: 'I' | 'U' | 'D'; op_label: string; line: number | null; child: boolean; fields: ChangeField[] };
export type ChangeGroup = {
  tx_id: number; at: string; user_id: number | null; user: string | null; source: string | null; table: string; table_label: string; row_id: string;
  record: string | null; op: 'I' | 'U' | 'D'; items: ChangeItem[]; can_restore?: boolean;
};
type RestoreField = { field: string; label: string; old: string | null; new: string | null; current: string | null; status: string; status_label: string; restorable: boolean };

const OP_CLASS: Record<string, string> = { I: 'badge-ok', U: 'badge-warn', D: 'badge-err' };
const OP_GROUP: Record<string, string> = { I: 'Thêm mới', U: 'Sửa', D: 'Xoá' };

function Val({ v }: { v: string | null }) {
  return v === null || v === '' ? <span className="muted">(trống)</span> : <span style={{ whiteSpace: 'pre-wrap', wordBreak: 'break-word' }}>{v}</span>;
}

function Fields({ item }: { item: ChangeItem }) {
  // Thêm / xoá: một cột giá trị; sửa: cũ → mới.
  if (item.op !== 'U')
    return (
      <table className="mini-table cl-fields">
        <tbody>
          {item.fields.map((f) => (
            <tr key={f.field}><td className="cl-label">{f.label}</td><td><Val v={item.op === 'I' ? f.new : f.old} /></td></tr>
          ))}
        </tbody>
      </table>
    );
  return (
    <table className="mini-table cl-fields">
      <thead><tr><th>Trường</th><th>Giá trị cũ</th><th>Giá trị mới</th></tr></thead>
      <tbody>
        {item.fields.map((f) => (
          <tr key={f.field}><td className="cl-label">{f.label}</td><td className="cl-old"><Val v={f.old} /></td><td className="cl-new"><Val v={f.new} /></td></tr>
        ))}
      </tbody>
    </table>
  );
}

/** Danh sách nhóm thay đổi (mỗi nhóm = một lần lưu một bản ghi). <paramref name="showRecord"/>: hiện tên bảng + bản ghi (màn tra cứu chung). */
export function ChangeGroups({ groups, showRecord = false, onRestore }: { groups: ChangeGroup[]; showRecord?: boolean; onRestore?: (g: ChangeGroup) => void }) {
  if (groups.length === 0) return <div className="muted" data-testid="cl-empty">Chưa có thay đổi nào được ghi.</div>;
  return (
    <div className="cl-groups" data-testid="cl-groups">
      {groups.map((g) => (
        <div key={`${g.tx_id}-${g.table}-${g.row_id}`} className="cl-group" data-testid="cl-group">
          <div className="cl-head">
            <span className={'badge ' + OP_CLASS[g.op]}>{OP_GROUP[g.op]}</span>
            {showRecord && <b>{g.table_label}: {g.record ?? `#${g.row_id}`}</b>}
            <span>{fmtDateTime(g.at)}</span>
            <span>· {g.user ?? 'Hệ thống / tác vụ nền'}</span>
            {g.source && <span className="muted small" title="Yêu cầu">· {g.source}</span>}
            {onRestore && g.can_restore && (
              <button className="btn btn-sm" style={{ marginLeft: 'auto' }} onClick={() => onRestore(g)} data-testid="cl-restore" title="Khôi phục giá trị cũ của lần sửa này">
                <RotateCcw size={13} /> Khôi phục giá trị cũ</button>
            )}
          </div>
          {g.items.map((i) => (
            <div key={`${i.table}-${i.row_id}-${i.op}`} className={i.child ? 'cl-child' : undefined}>
              {(i.child || (showRecord && i.table !== g.table)) && (
                <div className="cl-sub">
                  <span className={'badge ' + OP_CLASS[i.op]}>{i.op_label}</span> {i.table_label}{i.line !== null ? ` — dòng ${i.line}` : ''}
                </div>
              )}
              {i.fields.length > 0 && <Fields item={i} />}
            </div>
          ))}
        </div>
      ))}
    </div>
  );
}

/** Hộp "Lịch sử thay đổi" của một bản ghi (gồm dòng con, vd dòng chứng từ). */
export function ChangeHistoryDialog({ table, id, title, onClose, onRestored }: {
  table: string; id: number | string; title?: string; onClose: () => void; onRestored?: () => void;
}) {
  const [data, setData] = useState<{ groups: ChangeGroup[]; truncated: boolean } | null>(null);
  const [err, setErr] = useState('');
  const [restore, setRestore] = useState<ChangeGroup | null>(null);
  const [tick, setTick] = useState(0);
  useEffect(() => {
    get<{ groups: ChangeGroup[]; truncated: boolean }>('/change-log/record', { table, id: String(id) }).then(setData, (e) => setErr(errorText(e)));
  }, [table, id, tick]);
  return (
    <Dialog title={<><History size={18} /> Lịch sử thay đổi{title ? ` — ${title}` : ''}</>} onClose={onClose} width="min(980px, calc(96vw / var(--z, 1)))"
      footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div data-testid="cl-dialog">
        {err && <div className="form-error">{err}</div>}
        {!data && !err && <div className="muted">Đang tải…</div>}
        {data && <ChangeGroups groups={data.groups} onRestore={can('cat.edit') ? setRestore : undefined} />}
        {data?.truncated && <div className="muted small" style={{ marginTop: 8 }}>Chỉ hiện các thay đổi gần nhất.</div>}
      </div>
      {restore && <RestoreDialog group={restore} onClose={() => setRestore(null)} onDone={() => { setRestore(null); setTick((t) => t + 1); onRestored?.(); }} />}
    </Dialog>
  );
}

/** Khôi phục giá trị cũ của một lần sửa (danh mục): chọn trường; trường đã bị sửa tiếp / giá trị bị cắt không chọn được. */
function RestoreDialog({ group, onClose, onDone }: { group: ChangeGroup; onClose: () => void; onDone: () => void }) {
  const [fields, setFields] = useState<RestoreField[] | null>(null);
  const [pick, setPick] = useState<Set<string>>(new Set());
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<{ fields: RestoreField[] }>('/change-log/restore', { table: group.table, id: group.row_id, tx: String(group.tx_id) }).then((r) => {
      setFields(r.fields);
      setPick(new Set(r.fields.filter((f) => f.restorable).map((f) => f.field)));
    }, (e) => setErr(errorText(e)));
  }, [group]);
  async function save() {
    setBusy(true);
    try {
      const r = await post<{ restored: number }>('/change-log/restore', { table: group.table, id: group.row_id, tx_id: group.tx_id, fields: [...pick] });
      toast(`Đã khôi phục ${r.restored} trường.`);
      onDone();
    } catch (e) { toast(errorText(e), 'error'); }
    finally { setBusy(false); }
  }
  const toggle = (f: string) => setPick((p) => { const n = new Set(p); if (n.has(f)) n.delete(f); else n.add(f); return n; });
  return (
    <Dialog title={<><RotateCcw size={17} /> Khôi phục giá trị cũ — lần sửa {fmtDateTime(group.at)}</>} onClose={onClose} width="min(900px, calc(94vw / var(--z, 1)))"
      footer={<><span className="grow" /><button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || pick.size === 0} onClick={save} data-testid="clr-save"><RotateCcw size={14} /> Khôi phục {pick.size} trường</button></>}>
      <div data-testid="clr-dialog">
        {err && <div className="form-error">{err}</div>}
        {!fields && !err && <div className="muted">Đang tải…</div>}
        {fields && (
          <table className="mini-table cl-fields">
            <thead><tr><th style={{ width: 30 }} /><th>Trường</th><th>Giá trị cũ (khôi phục về)</th><th>Sau lần sửa</th><th>Hiện tại</th><th>Tình trạng</th></tr></thead>
            <tbody>
              {fields.map((f) => (
                <tr key={f.field} data-testid="clr-row" data-field={f.field}>
                  <td><input type="checkbox" disabled={!f.restorable} checked={pick.has(f.field)} onChange={() => toggle(f.field)} aria-label={'Khôi phục ' + f.label} /></td>
                  <td className="cl-label">{f.label}</td>
                  <td className="cl-old"><Val v={f.old} /></td>
                  <td><Val v={f.new} /></td>
                  <td><Val v={f.current} /></td>
                  <td className={'small' + (f.restorable ? '' : ' muted')}>{f.status_label}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <div className="muted small" style={{ marginTop: 8 }}>
          Chỉ khôi phục được trường có giá trị hiện tại vẫn là giá trị sau lần sửa này. Lần khôi phục ghi vào nhật ký thay đổi và nhật ký kiểm toán.
        </div>
      </div>
    </Dialog>
  );
}

/** Nút mở lịch sử thay đổi (thanh công cụ). */
export function ChangeHistoryButton({ table, id, title, small = false, onRestored }: {
  table: string; id: number | string | null | undefined; title?: string; small?: boolean; onRestored?: () => void;
}) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button className={'btn' + (small ? ' btn-sm' : '')} disabled={id === null || id === undefined} title="Lịch sử thay đổi" data-testid="cl-open" onClick={() => setOpen(true)}>
        <History size={small ? 13 : 15} /> Lịch sử
      </button>
      {open && id !== null && id !== undefined && <ChangeHistoryDialog table={table} id={id} title={title} onClose={() => setOpen(false)} onRestored={onRestored} />}
    </>
  );
}
