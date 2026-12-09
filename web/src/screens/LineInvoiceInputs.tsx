import { useId, useMemo } from 'react';
import { DateInput } from '../components/inputs';
import { useCatalog } from '../lib/catalog';

/** Hoá đơn riêng của dòng thuế GTGT ghi tay — lên bảng kê thay thông tin đầu chứng từ (khớp VoucherRules.InvoiceOf phía máy chủ). */
export type LineInvoice = {
  invoice_series?: string | null;
  invoice_no?: string | null;
  invoice_date?: string | null;
  invoice_partner_name?: string | null;
  invoice_tax_code?: string | null;
};

export const INVOICE_KEYS = ['invoice_series', 'invoice_no', 'invoice_date', 'invoice_partner_name', 'invoice_tax_code'] as const;

/** Trường hoá đơn đã làm sạch để gửi máy chủ (chuỗi rỗng → null). */
export function invoicePayload(v: LineInvoice): Required<LineInvoice> {
  const t = (s: string | null | undefined) => (s && s.trim() ? s.trim() : null);
  return {
    invoice_series: t(v.invoice_series), invoice_no: t(v.invoice_no), invoice_date: v.invoice_date?.slice(0, 10) || null,
    invoice_partner_name: t(v.invoice_partner_name), invoice_tax_code: t(v.invoice_tax_code),
  };
}

/** Bỏ trống hoá đơn của dòng (sao chép chứng từ: hoá đơn không kê hai lần). */
export const clearInvoice = <T extends LineInvoice>(l: T): T => ({ ...l, invoice_series: null, invoice_no: null, invoice_date: null, invoice_partner_name: null, invoice_tax_code: null });

/**
 * Ô nhập hoá đơn của dòng thuế: ký hiệu, số, ngày, tên + MST người bán (đầu vào) / người mua (đầu ra). Gõ tên có trong danh mục đối tượng thì tự
 * điền MST. Để trống: bảng kê lấy hoá đơn, đối tượng ở đầu chứng từ.
 */
export function LineInvoiceInputs(props: { value: LineInvoice; onChange: (patch: LineInvoice) => void; side?: 'in' | 'out' }) {
  const partners = useCatalog('partners');
  const listId = useId();
  const v = props.value;
  const named = useMemo(
    () => partners.filter((p) => p.is_active && (props.side === 'out' ? p.is_customer : p.is_supplier) && p.tax_code),
    [partners, props.side],
  );
  const who = props.side === 'out' ? 'Người mua' : 'Người bán';
  function setName(name: string) {
    const p = named.find((x) => x.name === name);
    props.onChange(p && !v.invoice_tax_code ? { invoice_partner_name: name, invoice_tax_code: p.tax_code ?? null } : { invoice_partner_name: name });
  }
  return (
    <div className="vat-inline line-invoice" title={`Hoá đơn riêng của dòng thuế — để trống thì bảng kê lấy hoá đơn, đối tượng ở đầu chứng từ`}>
      <label>HĐ <input className="inp w-series" value={v.invoice_series ?? ''} maxLength={20} placeholder="Ký hiệu" aria-label="Ký hiệu hoá đơn"
        onChange={(e) => props.onChange({ invoice_series: e.target.value })} /></label>
      <input className="inp w-no" value={v.invoice_no ?? ''} maxLength={30} placeholder="Số hoá đơn" aria-label="Số hoá đơn"
        onChange={(e) => props.onChange({ invoice_no: e.target.value })} />
      <span className="w-date"><DateInput value={v.invoice_date?.slice(0, 10) ?? null} onChange={(d) => props.onChange({ invoice_date: d })} /></span>
      <label className="grow">{who} <input className="inp grow" list={listId} value={v.invoice_partner_name ?? ''} maxLength={250} placeholder={`Tên ${who.toLowerCase()}`}
        aria-label={`Tên ${who.toLowerCase()}`} onChange={(e) => setName(e.target.value)} /></label>
      <datalist id={listId}>{named.map((p) => <option key={p.id} value={p.name}>{p.tax_code}</option>)}</datalist>
      <label>MST <input className="inp w-tax" value={v.invoice_tax_code ?? ''} maxLength={20} placeholder="Mã số thuế" aria-label="Mã số thuế"
        onChange={(e) => props.onChange({ invoice_tax_code: e.target.value })} /></label>
    </div>
  );
}
