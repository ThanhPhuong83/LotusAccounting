import { useEffect, useState } from 'react';
import { History } from 'lucide-react';
import { Dialog } from './ui';
import { errorText, get } from '../lib/api';
import { fmtDateTime } from '../lib/format';

export type ChangeField = { field: string; label: string; old: string | null; new: string | null };
export type ChangeItem = { table: string; table_label: string; row_id: string; op: 'I' | 'U' | 'D'; op_label: string; line: number | null; child: boolean; fields: ChangeField[] };
export type ChangeGroup = {
  tx_id: number; at: string; user_id: number | null; user: string | null; source: string | null; table: string; table_label: string; row_id: string;
  record: string | null; op: 'I' | 'U' | 'D'; items: ChangeItem[];
};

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
export function ChangeGroups({ groups, showRecord = false }: { groups: ChangeGroup[]; showRecord?: boolean }) {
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
export function ChangeHistoryDialog({ table, id, title, onClose }: { table: string; id: number | string; title?: string; onClose: () => void }) {
  const [data, setData] = useState<{ groups: ChangeGroup[]; truncated: boolean } | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => {
    get<{ groups: ChangeGroup[]; truncated: boolean }>('/change-log/record', { table, id: String(id) }).then(setData, (e) => setErr(errorText(e)));
  }, [table, id]);
  return (
    <Dialog title={<><History size={18} /> Lịch sử thay đổi{title ? ` — ${title}` : ''}</>} onClose={onClose} width="min(980px, 96vw)"
      footer={<button className="btn" onClick={onClose}>Đóng</button>}>
      <div data-testid="cl-dialog">
        {err && <div className="form-error">{err}</div>}
        {!data && !err && <div className="muted">Đang tải…</div>}
        {data && <ChangeGroups groups={data.groups} />}
        {data?.truncated && <div className="muted small" style={{ marginTop: 8 }}>Chỉ hiện các thay đổi gần nhất.</div>}
      </div>
    </Dialog>
  );
}

/** Nút mở lịch sử thay đổi (thanh công cụ). */
export function ChangeHistoryButton({ table, id, title, small = false }: { table: string; id: number | string | null | undefined; title?: string; small?: boolean }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button className={'btn' + (small ? ' btn-sm' : '')} disabled={id === null || id === undefined} title="Lịch sử thay đổi" data-testid="cl-open" onClick={() => setOpen(true)}>
        <History size={small ? 13 : 15} /> Lịch sử
      </button>
      {open && id !== null && id !== undefined && <ChangeHistoryDialog table={table} id={id} title={title} onClose={() => setOpen(false)} />}
    </>
  );
}
