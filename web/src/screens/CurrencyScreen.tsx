import { useCallback, useEffect, useMemo, useState } from 'react';
import { Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../components/DataGrid';
import { Combo, DateInput, MoneyInput } from '../components/inputs';
import { Dialog, confirmDialog, toast } from '../components/ui';
import { del, errorText, get, post, put } from '../lib/api';
import { invalidate, useCatalog, type Currency } from '../lib/catalog';
import { isoToday } from '../lib/format';
import { can } from '../lib/session';

type Rate = { id: number; currency: string; rate_date: string; rate: number };

export function CurrencyScreen() {
  const currencies = useCatalog('currencies');
  const [rates, setRates] = useState<Rate[]>([]);
  const [cur, setCur] = useState<Currency | null>(null);
  const [adding, setAdding] = useState(false);
  const [editCur, setEditCur] = useState<Currency | 'new' | null>(null);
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
    { key: 'code', title: 'Mã', width: 64 },
    { key: 'name', title: 'Tên loại tiền', width: 170 },
    { key: 'kind', title: 'Loại', width: 96, value: (c) => (c.kind === 'gold' ? 'Vàng tiền tệ' : 'Tiền tệ') },
    { key: 'unit', title: 'Đơn vị', width: 64, value: (c) => c.unit ?? '' },
    { key: 'decimals', title: 'Số lẻ', type: 'number', decimals: 0, width: 56 },
    { key: 'last_rate', title: 'Tỷ giá / giá gần nhất', type: 'money', decimals: 2, width: 140 },
  ], []);
  const unitOf = useMemo(() => new Map(currencies.filter((c) => c.kind === 'gold').map((c) => [c.code, c.unit ?? ''])), [currencies]);
  const rateCols = useMemo<Column<Rate>[]>(() => [
    { key: 'currency', title: 'Loại tiền', width: 90 },
    { key: 'rate_date', title: 'Ngày áp dụng', type: 'date', width: 120 },
    { key: 'rate', title: 'Tỷ giá (VND)', type: 'money', decimals: 2, width: 150 },
    { key: 'unit', title: 'Ghi chú', width: 150, value: (r) => (unitOf.has(r.currency) ? `giá vàng đ/${unitOf.get(r.currency)}` : '') },
  ], [unitOf]);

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
        <div className="toolbar">
          <span className="panel-title inline">Loại tiền, vàng tiền tệ</span>
          <button className="btn" disabled={!canEdit} onClick={() => setEditCur('new')}><Plus size={15} /> Thêm loại tiền / vàng</button>
        </div>
        <DataGrid rows={currencies} columns={curCols} rowKey={(c) => c.code} selectedKey={cur?.code} onSelect={setCur} storageKey="currencies" defaultPageSize={25}
          onOpen={(c) => canEdit && c.code !== 'VND' && setEditCur(c)}
          rowMenu={(c) => [{ label: 'Sửa', icon: <Pencil size={14} />, onClick: () => setEditCur(c), disabled: !canEdit || c.code === 'VND' }]} />
        <p className="muted small">Vàng tiền tệ (TK 1113) khai như một loại tiền: số tiền trên chứng từ là khối lượng theo đơn vị (chỉ, lượng…),
          tỷ giá là giá vàng VNĐ cho một đơn vị — dùng để kiểm kê quỹ vàng và đánh giá lại cuối kỳ.</p>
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
      {editCur && <CurrencyForm initial={editCur === 'new' ? null : editCur} onClose={() => setEditCur(null)}
        onSaved={() => { setEditCur(null); invalidate('currencies'); }} />}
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
        <label className="fld"><span>{currencies.find((c) => c.code === currency)?.kind === 'gold'
          ? `Giá vàng (đ/${currencies.find((c) => c.code === currency)?.unit ?? ''})` : 'Tỷ giá'}</span><MoneyInput value={rate} decimals={2} onChange={setRate} autoFocus /></label>
      </div>
    </Dialog>
  );
}

/** Thêm / sửa loại tiền hoặc loại vàng tiền tệ (danh mục dùng chung mọi đơn vị). */
function CurrencyForm({ initial, onClose, onSaved }: { initial: Currency | null; onClose: () => void; onSaved: () => void }) {
  const [code, setCode] = useState(initial?.code ?? '');
  const [name, setName] = useState(initial?.name ?? '');
  const [kind, setKind] = useState<'currency' | 'gold'>(initial?.kind ?? 'gold');
  const [unit, setUnit] = useState(initial?.unit ?? 'chỉ');
  const [decimals, setDecimals] = useState<number | null>(initial?.decimals ?? 2);
  const [err, setErr] = useState('');
  async function save() {
    try {
      const body = { code, name, decimals: decimals ?? 0, kind, unit: kind === 'gold' ? unit : null };
      if (initial) await put(`/currencies/${initial.code}`, body);
      else await post('/currencies', body);
      toast(initial ? 'Đã lưu.' : `Đã thêm ${code.toUpperCase()}.`);
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={initial ? `Sửa ${initial.code}` : 'Thêm loại tiền / vàng tiền tệ'} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={save}>Lưu</button></>}>
      <div className="form-grid">
        <label className="fld"><span>Loại</span>
          <select className="inp" value={kind} onChange={(e) => setKind(e.target.value as 'currency' | 'gold')}>
            <option value="gold">Vàng tiền tệ (TK 1113)</option>
            <option value="currency">Tiền tệ (ngoại tệ)</option>
          </select>
        </label>
        <label className="fld"><span>Mã (3 ký tự)</span>
          <input className="inp" value={code} maxLength={3} disabled={!!initial} placeholder={kind === 'gold' ? 'VNH' : 'THB'} onChange={(e) => setCode(e.target.value.toUpperCase())} autoFocus={!initial} />
        </label>
        <label className="fld"><span>Tên</span>
          <input className="inp" value={name} placeholder={kind === 'gold' ? 'Vàng nhẫn 99,99' : 'Bạt Thái'} onChange={(e) => setName(e.target.value)} />
        </label>
        {kind === 'gold' && (
          <label className="fld"><span>Đơn vị tính</span>
            <input className="inp" value={unit} list="gold-units" onChange={(e) => setUnit(e.target.value)} />
            <datalist id="gold-units"><option value="chỉ" /><option value="lượng" /><option value="gram" /></datalist>
          </label>
        )}
        <label className="fld"><span>Số lẻ</span><MoneyInput value={decimals} decimals={0} onChange={setDecimals} /></label>
      </div>
      {kind === 'gold' && <p className="muted small">Đơn vị chỉ / lượng có sẵn các loại miếng, nhẫn khi kiểm kê quỹ vàng; giá vàng nhập ở nút Thêm tỷ giá (đ cho một {unit || 'đơn vị'}).</p>}
    </Dialog>
  );
}
