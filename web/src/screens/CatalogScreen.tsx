import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { History, Paperclip, Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { ChangeHistoryDialog } from '../components/ChangeHistory';
import { AttachmentPanel, AttachmentsDialog, FileCountCell, finishPending, type AttachOwner } from '../components/Attachments';
import { DataGrid, type Column } from '../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../components/inputs';
import { Dialog, confirmDialog, toast } from '../components/ui';
import { del, errorText, get, post, put } from '../lib/api';
import { invalidate, type Kind } from '../lib/catalog';
import { can, moduleOn } from '../lib/session';

export type FieldDef = {
  key: string;
  label: string;
  type?: 'text' | 'textarea' | 'bool' | 'int' | 'money' | 'date' | 'select' | 'multi' | 'password';
  required?: boolean;
  span?: 1 | 2 | 3;
  options?: () => Promise<ComboOption[]>;
  /** Không cho sửa khi đang sửa bản ghi đã có. */
  lockOnEdit?: boolean;
  placeholder?: string;
  help?: string;
  /** Chữ hướng dẫn nạp từ máy chủ (vd quy tắc mật khẩu theo chính sách) — thay cho help khi đã nạp. */
  helpAsync?: () => Promise<string>;
  /** Ô số (money): số chữ số lẻ. */
  decimals?: number;
  /** Ô của phân hệ bật / tắt (262): tắt thì ẩn ô, giá trị giữ nguyên khi lưu. */
  module?: string;
  /** Chỉ hỏi khi thêm mới. */
  createOnly?: boolean;
};

export type Row = Record<string, unknown> & { id: number };

export type CatalogSpec = {
  key: string;
  title: string;
  endpoint: string;
  columns: (Column<Row> & { module?: string })[];
  fields: FieldDef[];
  defaults: Record<string, unknown>;
  filter?: (r: Row) => boolean;
  canDelete?: boolean;
  editPerm: string;
  invalidates?: Kind | Kind[];
  dialogWidth?: number;
  onSaved?: () => Promise<void> | void;
  /** Hỏi lại trước khi lưu (vd cảnh báo xung đột quyền khi gán vai trò); false = không lưu. */
  confirmSave?: (values: Record<string, unknown>, row: Row | null) => Promise<boolean>;
  /** Câu cảnh báo thêm khi xoá (vd nhóm còn thành viên sẽ mất hạn mức nhóm). */
  deleteWarning?: (r: Row) => ReactNode;
  /** Nút nghiệp vụ thêm trên thanh công cụ (theo dòng đang chọn). */
  toolbar?: (sel: Row | null, reload: () => void) => ReactNode;
  /** Có tệp đính kèm (hợp đồng, giấy tờ…): cột "Tệp" (máy chủ trả file_count), khung tệp trong hộp thoại sửa. */
  attachments?: AttachOwner;
  /** Bảng CSDL có nhật ký thay đổi theo trường (191): nút "Lịch sử" trên thanh công cụ / menu dòng. */
  history?: string;
  /** Giá trị mặc định nạp từ máy chủ khi thêm mới (gộp đè lên defaults). */
  loadDefaults?: () => Promise<Record<string, unknown>>;
  /** Khi một ô đổi giá trị: trả các ô khác cần đổi theo (vd nhập mật khẩu mới → bật "bắt đổi mật khẩu" theo chính sách). */
  onFieldChange?: (key: string, value: unknown, values: Record<string, unknown>, row: Row | null) => Promise<Record<string, unknown> | void> | Record<string, unknown> | void;
};

export function CatalogScreen({ spec }: { spec: CatalogSpec }) {
  const [rows, setRows] = useState<Row[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Row | null>(null);
  const [editing, setEditing] = useState<Row | 'new' | null>(null);
  const [filesOf, setFilesOf] = useState<Row | null>(null);
  const [historyOf, setHistoryOf] = useState<Row | null>(null);
  const canEdit = can(spec.editPerm);
  const rowName = (r: Row) => String(r.code ?? r.username ?? r.name ?? r.id);
  const columns = useMemo<Column<Row>[]>(
    () =>
      spec.attachments
        ? [
            ...spec.columns.filter((c) => !c.module || moduleOn(c.module)),
            {
              key: 'file_count', title: 'Tệp', width: 56, align: 'center', type: 'number', decimals: 0,
              render: (r) => <FileCountCell count={Number(r.file_count ?? 0)} onOpen={() => setFilesOf(r)} />,
            },
          ]
        : spec.columns.filter((c) => !c.module || moduleOn(c.module)),
    [spec],
  );

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const data = await get<Row[]>(spec.endpoint);
      setRows(spec.filter ? data.filter(spec.filter) : data);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [spec]);

  useEffect(() => {
    load();
  }, [load]);

  async function remove(r: Row) {
    const warn = spec.deleteWarning?.(r);
    if (!(await confirmDialog(<>Xoá <b>{String(r.code ?? r.username ?? r.name ?? r.id)}</b>?{warn && <><br /><br />{warn}</>}</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`${spec.endpoint}/${r.id}`);
      toast('Đã xoá.');
      if (spec.invalidates) [spec.invalidates].flat().forEach((k) => invalidate(k));
      setSel(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')}>
          <Plus size={15} /> Thêm
        </button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditing(sel)}>
          <Pencil size={15} /> Sửa
        </button>
        {spec.canDelete !== false && (
          <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}>
            <Trash2 size={15} /> Xoá
          </button>
        )}
        {spec.history && (
          <button className="btn" disabled={!sel} onClick={() => sel && setHistoryOf(sel)} title="Lịch sử thay đổi" data-testid="cat-history">
            <History size={15} /> Lịch sử
          </button>
        )}
        {spec.toolbar && <><span className="toolbar-sep" />{spec.toolbar(rows.find((r) => r.id === sel?.id) ?? null, load)}</>}
        <span className="toolbar-sep" />
        <button className="icon-btn" onClick={load} title="Làm tươi">
          <RefreshCw size={16} />
        </button>
      </div>
      <div className="split-fill">
        <DataGrid
          rows={rows}
          columns={columns}
          rowKey={(r) => r.id}
          selectedKey={sel?.id}
          onSelect={setSel}
          onOpen={(r) => canEdit && setEditing(r)}
          rowMenu={(r) => [
            { label: 'Sửa', icon: <Pencil size={14} />, onClick: () => setEditing(r), disabled: !canEdit },
            ...(spec.canDelete !== false ? [{ label: 'Xoá', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canEdit, danger: true }] : []),
            ...(spec.attachments ? [{ label: 'Tệp đính kèm…', icon: <Paperclip size={14} />, onClick: () => setFilesOf(r) }] : []),
            ...(spec.history ? [{ label: 'Lịch sử thay đổi…', icon: <History size={14} />, onClick: () => setHistoryOf(r) }] : []),
          ]}
          rowClass={(r) => (r.is_active === false ? 'row-inactive' : undefined)}
          loading={loading}
          storageKey={'cat.' + spec.key}
          exportName={spec.title}
        />
      </div>
      {historyOf && spec.history && <ChangeHistoryDialog table={spec.history} id={historyOf.id} title={rowName(historyOf)} onClose={() => setHistoryOf(null)} onRestored={load} />}
      {editing && (
        <CatalogForm
          spec={spec}
          row={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={async () => {
            setEditing(null);
            if (spec.invalidates) [spec.invalidates].flat().forEach((k) => invalidate(k));
            await spec.onSaved?.();
            load();
          }}
        />
      )}
      {filesOf && spec.attachments && (
        <AttachmentsDialog voucherId={filesOf.id} owner={spec.attachments} title={`${spec.title} ${rowName(filesOf)}`}
          onClose={() => setFilesOf(null)} onChanged={load} />
      )}
    </div>
  );
}

/** Hộp thoại thêm / sửa một bản ghi danh mục. initial: giá trị điền sẵn khi thêm từ màn khác; onSaved nhận id bản ghi. */
export function CatalogForm({ spec, row, initial, onClose, onSaved }: {
  spec: CatalogSpec; row: Row | null; initial?: Record<string, unknown>; onClose: () => void; onSaved: (id: number) => void;
}) {
  const [values, setValues] = useState<Record<string, unknown>>(() => {
    const v: Record<string, unknown> = { ...spec.defaults, ...(row ? undefined : initial) };
    if (row) for (const f of spec.fields) v[f.key] = f.type === 'password' ? '' : row[f.key] ?? null;
    return v;
  });
  const [options, setOptions] = useState<Record<string, ComboOption[]>>({});
  const [err, setErr] = useState('');
  /** Tệp chọn khi đang thêm mới: tải lên sau khi lưu (cần id). */
  const [pending, setPending] = useState<File[]>([]);
  const [busy, setBusy] = useState(false);

  const [helps, setHelps] = useState<Record<string, string>>({});
  useEffect(() => {
    for (const f of spec.fields) {
      if (f.options) f.options().then((o) => setOptions((m) => ({ ...m, [f.key]: o })), () => undefined);
      if (f.helpAsync) f.helpAsync().then((h) => setHelps((m) => ({ ...m, [f.key]: h })), () => undefined);
    }
    if (!row && spec.loadDefaults) spec.loadDefaults().then((d) => setValues((s) => ({ ...s, ...d })), () => undefined);
  }, [spec, row]);

  const set = (k: string, v: unknown) => {
    setValues((s) => ({ ...s, [k]: v }));
    if (spec.onFieldChange)
      void Promise.resolve(spec.onFieldChange(k, v, values, row)).then((x) => { if (x) setValues((s) => ({ ...s, ...x })); }, () => undefined);
  };

  async function save() {
    setErr('');
    for (const f of spec.fields) {
      const v = values[f.key];
      const needed = f.required && !(f.type === 'password' && row);
      if (needed && (v === null || v === undefined || v === '' || (Array.isArray(v) && !v.length))) return setErr(`Chưa nhập ${f.label}.`);
    }
    setBusy(true);
    try {
      if (spec.confirmSave && !(await spec.confirmSave(values, row))) return;
      let id = row?.id ?? 0;
      if (row) await put(`${spec.endpoint}/${row.id}`, values);
      else {
        const r = await post<{ id: number }>(spec.endpoint, values);
        id = r?.id ?? 0;
        if (spec.attachments && r?.id) await finishPending(r.id, pending, spec.attachments);
      }
      toast('Đã lưu.');
      onSaved(id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  const ordered = useMemo(() => spec.fields.filter((f) => (!f.module || moduleOn(f.module)) && (!f.createOnly || !row)), [spec, row]);

  return (
    <Dialog
      title={`${row ? 'Sửa' : 'Thêm'} ${spec.title.toLowerCase()}`}
      onClose={onClose}
      width={spec.dialogWidth ?? 720}
      footer={
        <>
          {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
          <button className="btn" onClick={onClose}>Huỷ</button>
          <button className="btn btn-primary" disabled={busy} onClick={save}>Lưu</button>
        </>
      }
    >
      <div className="form-grid" onKeyDown={(e) => e.key === 'Enter' && e.ctrlKey && save()}>
        {ordered.map((f, i) => {
          const v = values[f.key];
          const disabled = !!row && f.lockOnEdit;
          const cls = 'fld' + (f.span === 2 ? ' span2' : f.span === 3 ? ' span3' : '');
          const label = (
            <span>
              {f.label}
              {f.required && !(f.type === 'password' && row) && <i className="req">*</i>}
            </span>
          );
          const hint = (helps[f.key] ?? f.help) ? <small className="muted">{helps[f.key] ?? f.help}</small> : null;
          switch (f.type) {
            case 'bool':
              return (
                <label key={f.key} className={cls + ' fld-check'}>
                  <input type="checkbox" checked={!!v} onChange={(e) => set(f.key, e.target.checked)} />
                  {hint ? <span>{f.label}<br />{hint}</span> : f.label}
                </label>
              );
            case 'textarea':
              return (
                <label key={f.key} className={cls}>
                  {label}
                  <textarea className="inp" rows={3} value={String(v ?? '')} onChange={(e) => set(f.key, e.target.value)} />
                  {hint}
                </label>
              );
            case 'money':
            case 'int':
              return (
                <label key={f.key} className={cls}>
                  {label}
                  <MoneyInput value={v as number | null} decimals={f.decimals} onChange={(x) => set(f.key, x)} />
                  {hint}
                </label>
              );
            case 'date':
              return (
                <label key={f.key} className={cls}>
                  {label}
                  <DateInput value={v as string | null} disabled={disabled} onChange={(x) => set(f.key, x)} />
                  {hint}
                </label>
              );
            case 'select':
              return (
                <label key={f.key} className={cls}>
                  {label}
                  <Combo
                    value={v === null || v === undefined ? null : String(v)}
                    options={options[f.key] ?? []}
                    disabled={disabled}
                    allowClear={!f.required}
                    onChange={(x) => set(f.key, x === null ? null : /^\d+$/.test(x) && typeof spec.defaults[f.key] !== 'string' ? Number(x) : x)}
                  />
                  {hint}
                </label>
              );
            case 'multi': {
              const arr = (Array.isArray(v) ? v : []) as (string | number)[];
              return (
                <div key={f.key} className={cls}>
                  {label}
                  <div className="checks">
                    {(options[f.key] ?? []).map((o) => {
                      const val = /^\d+$/.test(o.value) ? Number(o.value) : o.value;
                      const on = arr.includes(val);
                      return (
                        <label key={o.value} className="fld-check">
                          <input type="checkbox" checked={on} onChange={() => set(f.key, on ? arr.filter((x) => x !== val) : [...arr, val])} />
                          <span>
                            {o.label}
                            {o.sub && <small className="muted"> — {o.sub}</small>}
                          </span>
                        </label>
                      );
                    })}
                  </div>
                  {hint}
                </div>
              );
            }
            default:
              return (
                <label key={f.key} className={cls}>
                  {label}
                  <input
                    className="inp"
                    type={f.type === 'password' ? 'password' : 'text'}
                    autoFocus={i === 0}
                    disabled={disabled}
                    value={String(v ?? '')}
                    placeholder={f.type === 'password' && row ? 'Để trống nếu không đổi' : f.placeholder}
                    onChange={(e) => set(f.key, e.target.value)}
                  />
                  {hint}
                </label>
              );
          }
        })}
      </div>
      {spec.attachments && (
        <div className="cat-files">
          <AttachmentPanel voucherId={row ? row.id : null} owner={spec.attachments} pending={pending} onPending={setPending} />
        </div>
      )}
    </Dialog>
  );
}
