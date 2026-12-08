import { useCallback, useEffect, useMemo, useState } from 'react';
import { Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../components/inputs';
import { Dialog, confirmDialog, toast } from '../components/ui';
import { del, errorText, get, post } from '../lib/api';
import { invalidate, useCatalog, type Currency } from '../lib/catalog';
import { isoToday } from '../lib/format';
import { can } from '../lib/session';

type Rate = { id: number; currency: string; rate_date: string; rate: number };

export function CurrencyScreen() {
  const currencies = useCatalog('currencies');
  const [rates, setRates] = useState<Rate[]>([]);
  const [cur, setCur] = useState<Currency | null>(null);
  const [adding, setAdding] = useState(false);
  const canEdit = can('cat.edit');

  const loadRates = useCallback(async () => {
    try {
      setRates(await get<Rate[]>('/exchange-rates', { currency: cur?.code }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }, [cur]);
  useEffect(() => {
    loadRates();
  }, [loadRates]);

  const curCols = useMemo<Column<Currency>[]>(() => [
    { key: 'code', title: 'Mã', width: 70 },
    { key: 'name', title: 'Tên loại tiền', width: 180 },
    { key: 'decimals', title: 'Số lẻ', type: 'number', decimals: 0, width: 70 },
    { key: 'last_rate', title: 'Tỷ giá gần nhất', type: 'money', decimals: 2, width: 130 },
  ], []);
  const rateCols = useMemo<Column<Rate>[]>(() => [
    { key: 'currency', title: 'Loại tiền', width: 90 },
    { key: 'rate_date', title: 'Ngày áp dụng', type: 'date', width: 120 },
    { key: 'rate', title: 'Tỷ giá (VND)', type: 'money', decimals: 2, width: 150 },
  ], []);

  async function remove(r: Rate) {
    if (!(await confirmDialog(`Xoá tỷ giá ${r.currency} ngày ${r.rate_date.split('-').reverse().join('/')}?`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/exchange-rates/${r.id}`);
      invalidate('currencies');
      loadRates();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <div className="two-pane">
      <div className="pane">
        <div className="panel-title">Loại tiền</div>
        <DataGrid rows={currencies} columns={curCols} rowKey={(c) => c.code} selectedKey={cur?.code} onSelect={setCur} storageKey="currencies" defaultPageSize={25} />
      </div>
      <div className="pane">
        <div className="toolbar">
          <span className="panel-title inline">Tỷ giá {cur ? cur.code : '(tất cả)'}</span>
          <button className="btn btn-primary" disabled={!canEdit} onClick={() => setAdding(true)}><Plus size={15} /> Thêm tỷ giá</button>
          <button className="icon-btn" onClick={loadRates} title="Làm tươi"><RefreshCw size={16} /></button>
        </div>
        <DataGrid rows={rates} columns={rateCols} rowKey={(r) => r.id} storageKey="rates" exportName="Ty gia"
          rowMenu={(r) => [{ label: 'Xoá', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canEdit, danger: true }]} />
        <p className="muted small">Form chứng từ tự lấy tỷ giá gần nhất tính đến ngày chứng từ. Chuột phải vào dòng để xoá.</p>
      </div>
      {adding && <RateForm currencies={currencies} initial={cur?.code !== 'VND' ? cur?.code ?? 'USD' : 'USD'} onClose={() => setAdding(false)} onSaved={() => { setAdding(false); invalidate('currencies'); loadRates(); }} />}
    </div>
  );
}

function RateForm({ currencies, initial, onClose, onSaved }: { currencies: Currency[]; initial: string; onClose: () => void; onSaved: () => void }) {
  const [currency, setCurrency] = useState<string | null>(initial);
  const [date, setDate] = useState<string | null>(isoToday());
  const [rate, setRate] = useState<number | null>(null);
  const [err, setErr] = useState('');
  async function save() {
    try {
      await post('/exchange-rates', { currency, rate_date: date, rate });
      toast('Đã lưu tỷ giá.');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title="Thêm tỷ giá" onClose={onClose} width={480}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Loại tiền</span>
          <Combo value={currency} options={currencies.filter((c) => c.code !== 'VND').map((c) => ({ value: c.code, label: c.name }))} onChange={setCurrency} showValue />
        </label>
        <label className="fld"><span>Ngày áp dụng</span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Tỷ giá</span><MoneyInput value={rate} decimals={2} onChange={setRate} autoFocus /></label>
      </div>
    </Dialog>
  );
}
