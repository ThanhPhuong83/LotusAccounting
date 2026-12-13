import { useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../components/DataGrid';
import { ChangeHistoryButton } from '../components/ChangeHistory';
import { Combo } from '../components/inputs';
import { Dialog, confirmDialog, toast } from '../components/ui';
import { del, errorText, post, put } from '../lib/api';
import { invalidate, useCatalog, type Account } from '../lib/catalog';
import { can } from '../lib/session';

const NATURE: Record<string, string> = { D: 'Dư Nợ', C: 'Dư Có', B: 'Lưỡng tính' };

export function AccountsScreen() {
  const accounts = useCatalog('accounts');
  const [sel, setSel] = useState<Account | null>(null);
  const [editing, setEditing] = useState<Account | 'new' | null>(null);
  const canEdit = can('cat.edit');

  const columns = useMemo<Column<Account>[]>(
    () => [
      {
        key: 'code', title: 'Số tài khoản', width: 140,
        render: (a) => <span style={{ paddingLeft: (a.level - 1) * 14 }} className={a.is_detail ? '' : 'b'}>{a.code}</span>,
      },
      { key: 'name', title: 'Tên tài khoản', width: 380, cellClass: (a) => (a.is_detail ? undefined : 'b') },
      { key: 'name_en', title: 'Tên tiếng Anh', width: 220 },
      { key: 'level', title: 'Cấp', type: 'number', decimals: 0, width: 60 },
      { key: 'nature', title: 'Tính chất', width: 100, value: (a) => NATURE[a.nature] },
      { key: 'is_detail', title: 'Chi tiết', type: 'bool', width: 72 },
      { key: 'track_partner', title: 'Theo đối tượng', type: 'bool', width: 110 },
      { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
    ],
    [],
  );

  async function remove(a: Account) {
    if (!(await confirmDialog(<>Xoá tài khoản <b>{a.code} - {a.name}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/accounts/${a.id}`);
      toast('Đã xoá tài khoản.');
      invalidate('accounts');
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditing('new')}>
          <Plus size={15} /> Thêm tài khoản
        </button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditing(sel)}>
          <Pencil size={15} /> Sửa
        </button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}>
          <Trash2 size={15} /> Xoá
        </button>
        <ChangeHistoryButton table="accounts" id={sel?.id} title={sel?.code} />
        <span className="toolbar-sep" />
        <span className="muted small">Tài khoản in đậm là tài khoản tổng hợp — chỉ hạch toán vào tài khoản chi tiết.</span>
        <button className="icon-btn" onClick={() => invalidate('accounts')} title="Làm tươi">
          <RefreshCw size={16} />
        </button>
      </div>
      <div className="split-fill">
        <DataGrid
          rows={accounts}
          columns={columns}
          rowKey={(a) => a.id}
          selectedKey={sel?.id}
          onSelect={setSel}
          onOpen={(a) => canEdit && setEditing(a)}
          rowClass={(a) => (!a.is_active ? 'row-inactive' : undefined)}
          storageKey="accounts"
          exportName="He thong tai khoan"
          defaultPageSize={500}
        />
      </div>
      {editing && (
        <AccountForm
          account={editing === 'new' ? null : editing}
          parentHint={editing === 'new' ? sel?.code ?? null : null}
          accounts={accounts}
          onClose={() => setEditing(null)}
        />
      )}
    </div>
  );
}

function AccountForm({ account, parentHint, accounts, onClose }: { account: Account | null; parentHint: string | null; accounts: Account[]; onClose: () => void }) {
  const [v, setV] = useState({
    code: account?.code ?? parentHint ?? '',
    name: account?.name ?? '',
    name_en: account?.name_en ?? '',
    parent_code: account?.parent_code ?? parentHint,
    nature: account?.nature ?? 'B',
    track_partner: account?.track_partner ?? false,
    is_active: account?.is_active ?? true,
  });
  const [err, setErr] = useState('');
  const parentOpts = useMemo(() => accounts.map((a) => ({ value: a.code, label: a.name })), [accounts]);

  async function save() {
    setErr('');
    try {
      if (account) await put(`/accounts/${account.id}`, v);
      else await post('/accounts', v);
      toast('Đã lưu tài khoản.');
      invalidate('accounts');
      onClose();
    } catch (e) {
      setErr(errorText(e));
    }
  }

  return (
    <Dialog
      title={account ? `Sửa tài khoản ${account.code}` : 'Thêm tài khoản'}
      onClose={onClose}
      width={620}
      footer={
        <>
          {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
          <button className="btn" onClick={onClose}>Huỷ</button>
          <button className="btn btn-primary" onClick={save}>Lưu</button>
        </>
      }
    >
      <div className="form-grid">
        <label className="fld">
          <span>Tài khoản cấp trên</span>
          <Combo value={v.parent_code} options={parentOpts} disabled={!!account} allowClear showValue dropdownWidth={420}
            onChange={(x) => setV({ ...v, parent_code: x, code: !account && x && !v.code.startsWith(x) ? x : v.code })} />
        </label>
        <label className="fld">
          <span>Số tài khoản<i className="req">*</i></span>
          <input className="inp" autoFocus={!account} disabled={!!account} value={v.code} onChange={(e) => setV({ ...v, code: e.target.value.trim() })} />
        </label>
        <label className="fld">
          <span>Tính chất</span>
          <select className="inp" value={v.nature} onChange={(e) => setV({ ...v, nature: e.target.value as Account['nature'] })}>
            <option value="D">Dư Nợ</option>
            <option value="C">Dư Có</option>
            <option value="B">Lưỡng tính</option>
          </select>
        </label>
        <label className="fld span3">
          <span>Tên tài khoản<i className="req">*</i></span>
          <input className="inp" autoFocus={!!account} value={v.name} onChange={(e) => setV({ ...v, name: e.target.value })} />
        </label>
        <label className="fld span3">
          <span>Tên tiếng Anh</span>
          <input className="inp" value={v.name_en ?? ''} onChange={(e) => setV({ ...v, name_en: e.target.value })} />
        </label>
        <label className="fld fld-check span2">
          <input type="checkbox" checked={v.track_partner} onChange={(e) => setV({ ...v, track_partner: e.target.checked })} />
          Bắt buộc chọn đối tượng khi hạch toán (công nợ, tạm ứng…)
        </label>
        <label className="fld fld-check">
          <input type="checkbox" checked={v.is_active} onChange={(e) => setV({ ...v, is_active: e.target.checked })} />
          Đang sử dụng
        </label>
      </div>
    </Dialog>
  );
}
