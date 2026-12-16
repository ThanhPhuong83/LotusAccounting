import { useMemo, useState } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

// ================================================================ Phân bổ thuế đầu vào, khai điều chỉnh trên tờ khai 01/GTGT (244)

export type VatAllocation = { nontaxable: number; shared: number; ineligible: number; numerator: number; denominator: number; ratio: number | null; shared_deductible: number;
  /** Kỳ không có doanh thu: tỷ lệ kế toán ghi (0–1), căn cứ; pending = chưa ghi, chưa chốt được tờ khai. */
  manual: number | null; manual_basis: string | null; pending: boolean;
  not_deductible: number; booked: number; to_book: number };
export type VatAdjustment = { id: number; code: string; amount: number; reason: string; document_no: string | null; source_filing_id: number | null };
export type VatSuggestion = { filing_id: number; label: string; delta: number; adjacent: boolean };

/** Mục đích sử dụng của hoá đơn trên bảng kê. */
export const VAT_USES: Record<'in' | 'out', { value: string; label: string }[]> = {
  in: [{ value: 'shared', label: 'Dùng chung, phân bổ' }, { value: 'nontaxable', label: 'Dùng cho hàng không chịu thuế' }, { value: 'ineligible', label: 'Không đủ điều kiện khấu trừ' }],
  out: [{ value: 'undeclared', label: 'Không phải kê khai, tính nộp thuế' }],
};
export const vatUseLabel = (u: string | null | undefined) => [...VAT_USES.in, ...VAT_USES.out].find((x) => x.value === u)?.label ?? '';

const CODES: { code: string; label: string; from?: string }[] = [
  { code: '37', label: '[37] Giảm số thuế còn được khấu trừ của các kỳ trước' },
  { code: '38', label: '[38] Tăng số thuế còn được khấu trừ của các kỳ trước' },
  { code: '25', label: '[25] Điều chỉnh thuế được khấu trừ kỳ này (±)' },
  { code: '39a', label: '[39a] Thuế của dự án đầu tư, đơn vị phụ thuộc chuyển sang' },
  { code: '40b', label: '[40b] Thuế mua vào của dự án đầu tư bù trừ trong kỳ' },
  { code: '42', label: '[42] Thuế đề nghị hoàn' },
  { code: '32b', label: '[32b] Giá trị không thuộc giá tính thuế', from: '2026-07-01' },
  { code: '34a', label: '[34a] Doanh thu ngoài phạm vi thuế GTGT', from: '2026-07-01' },
];

export function VatAllocationDialog({ from, to, allocation: a, adjustments, suggestions, onClose, onChanged }: { from: string; to: string; allocation: VatAllocation;
  adjustments: VatAdjustment[]; suggestions: VatSuggestion[]; onClose: () => void; onChanged: () => void }) {
  const [code, setCode] = useState('37');
  const [amount, setAmount] = useState<number | null>(null);
  const [reason, setReason] = useState('');
  const [doc, setDoc] = useState('');
  const [pct, setPct] = useState<number | null>(a.manual == null ? null : Math.round(a.manual * 10000) / 100);
  const [basis, setBasis] = useState(a.manual_basis ?? '');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const accounts = useCatalog('accounts');
  const opts = useMemo<ComboOption[]>(() => accounts.filter((x) => x.is_detail && x.is_active && !x.code.startsWith('133')).map((x) => ({ value: x.code, label: x.name })), [accounts]);
  const [book, setBook] = useState<{ debit: string | null; credit: string; amount: number | null }[]>([{ debit: null, credit: '1331', amount: null }]);
  const canEdit = can('voucher.post');
  async function act(fn: () => Promise<unknown>, msg: string) {
    setErr('');
    setBusy(true);
    try {
      await fn();
      toast(msg);
      onChanged();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  const lines = book.length === 1 && book[0].amount == null ? [{ ...book[0], amount: a.to_book }] : book;
  return (
    <Dialog title={`Phân bổ, điều chỉnh thuế GTGT — ${fmtDate(from)} đến ${fmtDate(to)}`} onClose={onClose} width={960}
      footer={<>{err ? <div className="form-error grow" data-testid="vat-alloc-err">{err}</div> : <span className="grow" />}<button className="btn" onClick={onClose}>Đóng</button></>}>
      <div className="section-title">Thuế đầu vào theo mục đích sử dụng</div>
      <table className="mini-table" data-testid="vat-alloc">
        <tbody>
          <tr><td>Dùng riêng cho hàng không chịu thuế — không khấu trừ</td><td className="num">{fmtMoney(a.nontaxable)}</td></tr>
          <tr><td>Không đủ điều kiện khấu trừ</td><td className="num">{fmtMoney(a.ineligible)}</td></tr>
          <tr><td>Dùng chung, phân bổ: {a.ratio == null ? (a.manual == null ? 'kỳ không có doanh thu, chưa ghi tỷ lệ' : `kỳ không có doanh thu, tỷ lệ ghi tay ${fmtMoney(a.manual * 100, 2)}%, được khấu trừ ${fmtMoney(a.shared_deductible)}`)
            : `${fmtMoney(a.numerator)} / ${fmtMoney(a.denominator)} doanh thu = ${fmtMoney(a.ratio * 100, 2)}%, được khấu trừ ${fmtMoney(a.shared_deductible)}`}</td><td className="num">{fmtMoney(a.shared)}</td></tr>
          <tr><td><b>Tổng không được khấu trừ</b></td><td className="num"><b>{fmtMoney(a.not_deductible)}</b></td></tr>
          <tr><td>Đã chuyển khỏi TK 133</td><td className="num">{fmtMoney(a.booked)}</td></tr>
        </tbody>
      </table>
      <div className="muted small" style={{ margin: '4px 0 8px' }}>Đánh dấu mục đích sử dụng ở <a className="link" onClick={() => drillTo('tax/vat-in', { from, to })}>Bảng kê mua vào</a>
        {' '}(hoá đơn không đánh dấu: khấu trừ toàn bộ); doanh thu không phải kê khai thuế ở <a className="link" onClick={() => drillTo('tax/vat-out', { from, to })}>Bảng kê bán ra</a>.</div>
      {a.shared !== 0 && a.ratio == null && (
        <div className={'check-strip ' + (a.pending ? 'warn' : 'ok')} data-testid="vat-ratio" style={{ marginBottom: 8 }}>
          <div style={{ width: '100%' }}>Quy định chỉ có tỷ lệ theo doanh thu của kỳ. Kỳ này không có doanh thu: ghi tỷ lệ được khấu trừ và căn cứ. Giai đoạn đầu tư: lấy tỷ lệ doanh thu chịu thuế theo phương án sản xuất, kinh doanh
            (tài sản cố định phải điều chỉnh lại trong 3 năm từ năm đầu có doanh thu). Chưa ghi thì chưa lập được tờ khai.</div>
          <div className="row-inline" style={{ width: '100%' }}>
            <span style={{ width: 90 }} title="Phần trăm được khấu trừ"><MoneyInput value={pct} decimals={2} onChange={setPct} /></span>%
            <input className="inp grow" value={basis} maxLength={500} placeholder="Căn cứ, VD: Phương án kinh doanh số 05/2026 ngày 02/01/2026" onChange={(e) => setBasis(e.target.value)} data-testid="vat-ratio-basis" />
            <button className="btn btn-sm" disabled={busy || !canEdit || pct == null || !basis.trim()} data-testid="vat-ratio-save" onClick={() => act(() => put('/tax/vat-shared-ratio', { from, to, percent: pct, basis }), 'Đã ghi tỷ lệ.')}>Lưu tỷ lệ</button>
            {a.manual != null && <button className="btn btn-sm" disabled={busy || !canEdit} onClick={() => act(() => put('/tax/vat-shared-ratio', { from, to, percent: null, basis: null }), 'Đã bỏ tỷ lệ.')}>Bỏ</button>}
          </div>
        </div>)}
      {a.to_book > 0 && (
        <div data-testid="vat-book">
          <div>Còn <b>{fmtMoney(a.to_book)}</b> phải chuyển khỏi TK 133. Chọn TK nhận: chi phí, hàng tồn kho hoặc nguyên giá tài sản của hoá đơn tương ứng.</div>
          <table className="mini-table"><thead><tr><th>TK Nợ</th><th style={{ width: 110 }}>TK Có</th><th className="num" style={{ width: 160 }}>Số tiền</th><th style={{ width: 36 }} /></tr></thead>
            <tbody>{lines.map((l, k) => {
              const set = (p: Partial<typeof l>) => setBook(lines.map((x, j) => (j === k ? { ...x, ...p } : x)));
              return (
                <tr key={k}><td><Combo value={l.debit} options={opts} showValue dropdownWidth={420} onChange={(v) => set({ debit: v })} /></td>
                  <td><select className="inp" value={l.credit} onChange={(e) => set({ credit: e.target.value })}><option>1331</option><option>1332</option></select></td>
                  <td><MoneyInput value={l.amount} onChange={(v) => set({ amount: v })} /></td>
                  <td>{lines.length > 1 && <button className="icon-btn" onClick={() => setBook(lines.filter((_, j) => j !== k))}><Trash2 size={14} /></button>}</td></tr>);
            })}</tbody></table>
          <div className="row-inline" style={{ marginTop: 6 }}>
            <button className="btn btn-sm" onClick={() => setBook([...lines, { debit: null, credit: '1331', amount: null }])}><Plus size={13} /> Thêm dòng</button>
            <button className="btn btn-sm btn-primary" disabled={busy || !canEdit} data-testid="vat-book-save" onClick={() => act(async () => {
              const r = await post<{ voucher_no: string }>('/tax/vat-nondeductible', { from, to, lines: lines.map((l) => ({ debit_account: l.debit, credit_account: l.credit, amount: l.amount ?? 0 })) });
              setBook([{ debit: null, credit: '1331', amount: null }]);
              toast(`Phiếu kế toán ${r.voucher_no}.`);
            }, 'Đã lập và ghi sổ bút toán.')}>Lập bút toán ngày {fmtDate(to)}</button>
          </div>
        </div>)}

      {suggestions.length > 0 && <>
        <div className="section-title">Tờ khai bổ sung chưa khai điều chỉnh</div>
        {suggestions.map((s) => (
          <div key={s.filing_id} className="row-inline" style={{ marginBottom: 4 }} data-testid="vat-suggest">
            <span className="grow">{s.label}: số còn được khấu trừ {s.delta < 0 ? 'giảm' : 'tăng'} <b>{fmtMoney(Math.abs(s.delta))}</b>.
              {s.adjacent ? ' Đang nằm trong [22]; khai điều chỉnh thì [22] trở về số lần khai trước.' : ' Chưa vào kỳ nào.'}</span>
            <button className="btn btn-sm" disabled={busy || !canEdit} onClick={() => act(() => post('/tax/vat-adjustments', { from, to, code: '', amount: 0, reason: null, document_no: null, source_filing_id: s.filing_id }),
              'Đã đưa vào tờ khai kỳ này.')}>Khai vào [{s.delta < 0 ? '37' : '38'}] kỳ này</button>
          </div>))}
      </>}

      <div className="section-title">Chỉ tiêu khai thêm</div>
      <table className="mini-table" data-testid="vat-adjust">
        <thead><tr><th style={{ width: 330 }}>Chỉ tiêu</th><th className="num" style={{ width: 130 }}>Số tiền</th><th>Lý do, căn cứ</th><th style={{ width: 150 }}>Số văn bản</th><th style={{ width: 70 }} /></tr></thead>
        <tbody>
          {adjustments.map((x) => (
            <tr key={x.id}><td>{CODES.find((c) => c.code === x.code)?.label ?? `[${x.code}]`}</td><td className="num">{fmtMoney(x.amount)}</td><td>{x.reason}</td><td>{x.document_no}</td>
              <td><button className="icon-btn" title="Xoá" disabled={busy || !canEdit} onClick={async () => {
                if (await confirmDialog(`Xoá dòng [${x.code}] ${fmtMoney(x.amount)}?`, { danger: true, okText: 'Xoá' })) act(() => del(`/tax/vat-adjustments/${x.id}`), 'Đã xoá.');
              }}><Trash2 size={14} /></button></td></tr>))}
          {canEdit && (
            <tr>
              <td><select className="inp" value={code} data-testid="vat-adj-code" onChange={(e) => setCode(e.target.value)}>
                {CODES.filter((c) => !c.from || from >= c.from).map((c) => <option key={c.code} value={c.code}>{c.label}</option>)}</select></td>
              <td><MoneyInput value={amount} onChange={setAmount} /></td>
              <td><input className="inp" value={reason} maxLength={500} placeholder="VD: Kết luận thanh tra thuế năm 2025" onChange={(e) => setReason(e.target.value)} data-testid="vat-adj-reason" /></td>
              <td><input className="inp" value={doc} maxLength={100} onChange={(e) => setDoc(e.target.value)} /></td>
              <td><button className="btn btn-sm" disabled={busy || !amount} data-testid="vat-adj-add" onClick={() => act(async () => {
                await post('/tax/vat-adjustments', { from, to, code, amount, reason: reason.trim() || null, document_no: doc.trim() || null, source_filing_id: null });
                setAmount(null); setReason(''); setDoc('');
              }, 'Đã thêm chỉ tiêu.')}>Thêm</button></td>
            </tr>)}
        </tbody>
      </table>
    </Dialog>
  );
}
