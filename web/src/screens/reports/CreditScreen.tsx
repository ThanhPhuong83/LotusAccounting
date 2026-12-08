import { useEffect, useMemo, useState } from 'react';
import { BookOpenText, Printer, RefreshCw, Settings } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Dialog, toast } from '../../components/ui';
import { errorText, get, put } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { printDebtConfirmation } from './DebtSettlementScreens';

type Row = {
  partner_id: number; partner_code: string; partner_name: string; credit_limit: number | null; limit_group: string | null; payment_terms_days: number | null;
  balance: number; exposure: number; available: number | null; used_percent: number | null; open_orders: number; overdue: number; max_days_overdue: number;
  status: 'over' | 'overdue' | 'near' | 'ok';
};
type Mode = 'off' | 'warn' | 'block';
type Group = { group_id: number; group_code: string; group_name: string; group_limit: number; members: number; exposure: number; available: number; used_percent: number; status: 'over' | 'near' | 'ok' };
type Data = { mode: Mode; block_overdue: boolean; grace_days: number; include_orders: boolean; rows: Row[]; groups: Group[] };

const STATUS: Record<Row['status'], string> = { over: 'Vượt hạn mức', overdue: 'Nợ quá hạn', near: 'Gần hết hạn mức (≥ 90%)', ok: 'Bình thường' };
const GROUP_STATUS: Record<Group['status'], string> = { over: 'Vượt hạn mức nhóm', near: 'Gần hết (≥ 90%)', ok: 'Bình thường' };
const MODE: Record<Mode, string> = { off: 'Không kiểm', warn: 'Chỉ cảnh báo', block: 'Chặn (người có quyền duyệt vượt)' };

/** Hạn mức nợ khách hàng: dư nợ so với hạn mức, đơn bán đang mở, nợ quá hạn; cấu hình cách kiểm khi bán hàng. */
export function CreditScreen() {
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [setup, setSetup] = useState(false);
  const load = async () => {
    setLoading(true);
    try {
      setData(await get<Data>('/credit/overview'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
  }, []);

  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'partner_code', title: 'Mã khách', width: 100 },
    { key: 'partner_name', title: 'Tên khách hàng', width: 190 },
    { key: 'status', title: 'Tình trạng', width: 140, value: (r) => STATUS[r.status] },
    { key: 'credit_limit', title: 'Hạn mức nợ', type: 'money', width: 125 },
    { key: 'limit_group', title: 'Theo nhóm', width: 100 },
    { key: 'balance', title: 'Dư nợ', type: 'money', width: 125, total: true },
    { key: 'open_orders', title: 'Đơn bán chưa lập HĐ', type: 'money', width: 135, total: true },
    { key: 'exposure', title: 'Tổng nợ tính hạn mức', type: 'money', width: 140, total: true },
    { key: 'available', title: 'Còn được nợ', type: 'money', width: 125 },
    { key: 'used_percent', title: '% đã dùng', type: 'number', decimals: 1, width: 85 },
    { key: 'overdue', title: 'Nợ quá hạn', type: 'money', width: 125, total: true },
    { key: 'max_days_overdue', title: 'Quá hạn lâu nhất (ngày)', type: 'number', width: 110 },
    { key: 'payment_terms_days', title: 'Số ngày được nợ', type: 'number', width: 90 },
  ], []);
  const today = isoToday();

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
        {can('sys.admin') && <button className="btn" onClick={() => setSetup(true)}><Settings size={14} /> Cách kiểm khi bán hàng</button>}
        <span className="toolbar-sep" />
        {data && <span className="muted small">
          Khi ghi sổ hoá đơn bán / lưu đơn bán: <b>{MODE[data.mode]}</b>
          {data.mode === 'block' && <>{data.block_overdue ? ` · chặn cả khi nợ quá hạn trên ${data.grace_days} ngày` : ' · chỉ chặn khi vượt hạn mức'}</>}
          {data.include_orders ? ' · tính cả đơn bán chưa lập hoá đơn' : ' · chỉ tính dư nợ'}
          . Hạn mức đặt ở danh mục Khách hàng, hoặc ở Nhóm khách cho khách chưa đặt riêng.
        </span>}
      </div>
      <div className="split-fill" style={{ display: 'flex', flexDirection: 'column' }}>
        {!!data?.groups.length && (
          <table className="plain-table" style={{ maxWidth: 1100, flexShrink: 0, margin: '6px 8px 8px' }}>
            <thead><tr><th>Nhóm có hạn mức chung</th><th className="num">Số khách</th><th className="num">Hạn mức nhóm</th><th className="num">Tổng nợ cả nhóm</th>
              <th className="num">Còn được nợ</th><th className="num">% đã dùng</th><th>Tình trạng</th></tr></thead>
            <tbody>{data.groups.map((g) => (
              <tr key={g.group_id} className={g.status === 'over' ? 'row-overdue' : undefined}>
                <td><b>{g.group_code}</b> {g.group_name}</td><td className="num">{g.members}</td><td className="num">{fmtMoney(g.group_limit)}</td>
                <td className="num">{fmtMoney(g.exposure)}</td><td className={'num' + (g.available < 0 ? ' text-err' : '')}>{fmtMoney(g.available)}</td>
                <td className="num">{g.used_percent}</td><td className={g.status === 'over' ? 'text-err' : undefined}>{GROUP_STATUS[g.status]}</td>
              </tr>
            ))}</tbody>
          </table>
        )}
        <div style={{ flex: 1, minHeight: 0, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.partner_id} loading={loading} totalsOnTop
          rowClass={(r) => (r.status === 'over' || r.status === 'overdue' ? 'row-overdue' : undefined)}
          onOpen={() => drillTo('ar/aging', {})}
          rowMenu={(r) => [
            { label: 'Sổ chi tiết công nợ', icon: <BookOpenText size={14} />, onClick: () => drillTo('ar/ledger', { account: '131', partner_id: r.partner_id, from: `${today.slice(0, 4)}-01-01`, to: today }) },
            { label: 'In biên bản đối chiếu (từ đầu năm)', icon: <Printer size={14} />, onClick: () => printDebtConfirmation('131', r.partner_id, `${today.slice(0, 4)}-01-01`, today) },
          ]}
          storageKey="credit-overview" exportName="Han muc no khach hang" emptyText="Chưa khách nào có hạn mức hoặc dư nợ" />
        </div>
      </div>
      {setup && data && <CreditSetup data={data} onClose={() => setSetup(false)} onSaved={() => { setSetup(false); load(); }} />}
    </div>
  );
}

function CreditSetup({ data, onClose, onSaved }: { data: Data; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({ mode: data.mode, block_overdue: data.block_overdue, grace_days: data.grace_days, include_orders: data.include_orders });
  const [err, setErr] = useState('');
  async function save() {
    try {
      await put('/credit/settings', f);
      toast('Đã lưu.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title="Kiểm hạn mức nợ khi bán hàng" onClose={onClose} width={560}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld span3"><span>Khi ghi sổ hoá đơn bán / lưu đơn bán hàng vượt hạn mức</span>
          <select className="inp" value={f.mode} onChange={(e) => setF({ ...f, mode: e.target.value as Mode })}>
            {(Object.keys(MODE) as Mode[]).map((m) => <option key={m} value={m}>{MODE[m]}</option>)}
          </select>
        </label>
        <label className="fld-check span2"><input type="checkbox" disabled={f.mode !== 'block'} checked={f.block_overdue} onChange={(e) => setF({ ...f, block_overdue: e.target.checked })} /> Chặn cả khi khách còn nợ quá hạn</label>
        <label className="fld"><span>Cho phép quá hạn (ngày)</span>
          <input className="inp num" type="number" min={0} max={365} disabled={f.mode !== 'block' || !f.block_overdue} value={f.grace_days}
            onChange={(e) => setF({ ...f, grace_days: Math.max(0, Number(e.target.value) || 0) })} /></label>
        <label className="fld-check" style={{ gridColumn: '1 / -1' }}><input type="checkbox" checked={f.include_orders} onChange={(e) => setF({ ...f, include_orders: e.target.checked })} />
          Cộng phần chưa lập hoá đơn của các đơn bán đang mở vào dư nợ khi kiểm hạn mức</label>
      </div>
      <p className="muted small">Người có quyền "Duyệt bán vượt hạn mức nợ" (Hệ thống › Vai trò) vẫn lưu được sau khi xác nhận; mỗi lần duyệt được ghi nhật ký.
        Chỉ kiểm khi chứng từ làm tăng nợ (hoá đơn bán đã ghi sổ, đơn bán đang mở).</p>
    </Dialog>
  );
}
