import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../components/inputs';
import { Dialog, confirmDialog, toast } from '../components/ui';
import { del, errorText, get, post, put } from '../lib/api';
import { invalidate, type Kind } from '../lib/catalog';
import { can } from '../lib/session';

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
};

export type Row = Record<string, unknown> & { id: number };

export type CatalogSpec = {
  key: string;
  title: string;
  endpoint: string;
  columns: Column<Row>[];
  fields: FieldDef[];
  defaults: Record<string, unknown>;
  filter?: (r: Row) => boolean;
  canDelete?: boolean;
  editPerm: string;
  invalidates?: Kind;
  dialogWidth?: number;
  onSaved?: () => Promise<void> | void;
  /** Nút nghiệp vụ thêm trên thanh công cụ (theo dòng đang chọn). */
  toolbar?: (sel: Row | null, reload: () => void) => ReactNode;
};

export function CatalogScreen({ spec }: { spec: CatalogSpec }) {
  const [rows, setRows] = useState<Row[]>([]);
  const [loading, setLoading] = useState(false);
  const [sel, setSel] = useState<Row | null>(null);
  const [editing, setEditing] = useState<Row | 'new' | null>(null);
  const canEdit = can(spec.editPerm);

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
    if (!(await confirmDialog(<>Xoá <b>{String(r.code ?? r.username ?? r.name ?? r.id)}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`${spec.endpoint}/${r.id}`);
      toast('Đã xoá.');
      if (spec.invalidates) invalidate(spec.invalidates);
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
        {spec.toolbar && <><span className="toolbar-sep" />{spec.toolbar(rows.find((r) => r.id === sel?.id) ?? null, load)}</>}
        <span className="toolbar-sep" />
        <button className="icon-btn" onClick={load} title="Làm tươi">
          <RefreshCw size={16} />
        </button>
      </div>
      <div className="split-fill">
        <DataGrid
          rows={rows}
          columns={spec.columns}
          rowKey={(r) => r.id}
          selectedKey={sel?.id}
          onSelect={setSel}
          onOpen={(r) => canEdit && setEditing(r)}
          rowMenu={(r) => [
            { label: 'Sửa', icon: <Pencil size={14} />, onClick: () => setEditing(r), disabled: !canEdit },
            ...(spec.canDelete !== false ? [{ label: 'Xoá', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canEdit, danger: true }] : []),
          ]}
          rowClass={(r) => (r.is_active === false ? 'row-inactive' : undefined)}
          loading={loading}
          storageKey={'cat.' + spec.key}
          exportName={spec.title}
        />
      </div>
      {editing && (
        <CatalogForm
          spec={spec}
          row={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={async () => {
            setEditing(null);
            if (spec.invalidates) invalidate(spec.invalidates);
            await spec.onSaved?.();
            load();
          }}
        />
      )}
    </div>
  );
}

function CatalogForm({ spec, row, onClose, onSaved }: { spec: CatalogSpec; row: Row | null; onClose: () => void; onSaved: () => void }) {
  const [values, setValues] = useState<Record<string, unknown>>(() => {
    const v: Record<string, unknown> = { ...spec.defaults };
    if (row) for (const f of spec.fields) v[f.key] = f.type === 'password' ? '' : row[f.key] ?? null;
    return v;
  });
  const [options, setOptions] = useState<Record<string, ComboOption[]>>({});
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    for (const f of spec.fields)
      if (f.options) f.options().then((o) => setOptions((m) => ({ ...m, [f.key]: o })), () => undefined);
  }, [spec]);

  const set = (k: string, v: unknown) => setValues((s) => ({ ...s, [k]: v }));

  async function save() {
    setErr('');
    for (const f of spec.fields) {
      const v = values[f.key];
      const needed = f.required && !(f.type === 'password' && row);
      if (needed && (v === null || v === undefined || v === '' || (Array.isArray(v) && !v.length))) return setErr(`Chưa nhập ${f.label}.`);
    }
    setBusy(true);
    try {
      if (row) await put(`${spec.endpoint}/${row.id}`, values);
      else await post(spec.endpoint, values);
      toast('Đã lưu.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  const ordered = useMemo(() => spec.fields, [spec]);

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
          switch (f.type) {
            case 'bool':
              return (
                <label key={f.key} className={cls + ' fld-check'}>
                  <input type="checkbox" checked={!!v} onChange={(e) => set(f.key, e.target.checked)} />
                  {f.label}
                </label>
              );
            case 'textarea':
              return (
                <label key={f.key} className={cls}>
                  {label}
                  <textarea className="inp" rows={3} value={String(v ?? '')} onChange={(e) => set(f.key, e.target.value)} />
                </label>
              );
            case 'money':
            case 'int':
              return (
                <label key={f.key} className={cls}>
                  {label}
                  <MoneyInput value={v as number | null} onChange={(x) => set(f.key, x)} />
                </label>
              );
            case 'date':
              return (
                <label key={f.key} className={cls}>
                  {label}
                  <DateInput value={v as string | null} disabled={disabled} onChange={(x) => set(f.key, x)} />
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
                  {f.help && <small className="muted">{f.help}</small>}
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
                  {f.help && <small className="muted">{f.help}</small>}
                </label>
              );
          }
        })}
      </div>
    </Dialog>
  );
}
