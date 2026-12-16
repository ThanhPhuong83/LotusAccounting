import { useEffect, useMemo, useRef, useState } from 'react';
import { EyeOff, FileCheck2, FilePlus2, RefreshCw, RotateCcw, Trash2, Upload } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post, uploadMany } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';
import { TRADE_TYPES, openTradeVoucher } from './tradeTypes';
import type { ReceiptPrefill } from './InvoiceReceiptScreen';
import { ImportHistoryButton } from '../../components/ImportHistory';

type Status = 'missing' | 'pending' | 'diff' | 'dup' | 'booked' | 'ignored';
type Booked = { voucher_id: number; voucher_type: string; voucher_no: string; net: number; vat: number };
type Row = {
  id: number; seller_tax_code: string; seller_name: string; partner_id: number | null; invoice_series: string; invoice_no: string; invoice_date: string | null;
  currency: string; net_amount: number; vat_amount: number; total_amount: number; source: string; files: number; note: string | null; file_name: string | null;
  status: Status; booked: Booked[]; booked_net: number; booked_vat: number;
  /** Người bán nằm trong danh sách NCC có rủi ro về thuế (hoá đơn từ ngày thông báo). */
  risk: string | null;
  /** Đã đọc, đang ở danh sách Chờ mã hàng của màn nhập hoá đơn mua từ tệp XML. */
  parked: boolean;
};
type Missing = {
  voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; invoice_series: string | null; invoice_no: string; invoice_date: string | null;
  partner_code: string | null; partner_name: string | null; tax_code: string | null; total_amount_vnd: number;
};
type UploadResult = { results: { file: string; ok: boolean; added: boolean; invoice: string | null; message: string | null }[] };

const STATUS: Record<Status, { label: string; cls: string; hint: string }> = {
  missing: { label: 'Chưa hạch toán', cls: 'badge-warn', hint: 'Chưa có chứng từ nào ghi hoá đơn này — lập hoá đơn mua từ tệp XML' },
  pending: { label: 'Có hàng chờ hoá đơn', cls: 'badge-warn', hint: 'Người bán còn hàng về chưa có hoá đơn — nhận hoá đơn cho các phiếu đó' },
  diff: { label: 'Lệch tiền / thuế', cls: 'badge-err', hint: 'Chứng từ ghi hoá đơn này khác tiền hàng hoặc thuế trên hoá đơn' },
  dup: { label: 'Hạch toán trùng', cls: 'badge-err', hint: 'Nhiều chứng từ cùng ghi hoá đơn này' },
  booked: { label: 'Đã hạch toán', cls: 'badge-ok', hint: 'Khớp một chứng từ' },
  ignored: { label: 'Bỏ qua', cls: '', hint: 'Không hạch toán (không phải hoá đơn của đơn vị, đã huỷ…)' },
};
const ORDER: Status[] = ['missing', 'pending', 'diff', 'dup', 'booked', 'ignored'];

/** Mở chứng từ đã ghi hoá đơn: chứng từ mua bán theo màn của loại, chứng từ tiền / phiếu kế toán / nhận hoá đơn theo màn chứng từ. */
function openBooked(b: Booked) {
  if (b.voucher_type in TRADE_TYPES) openTradeVoucher(b.voucher_type, b.voucher_id);
  else if (b.voucher_id) openVoucher(b.voucher_type, b.voucher_id);
}

/**
 * Hộp hoá đơn đầu vào: tải tệp XML hoá đơn điện tử người bán gửi, đối chiếu với sổ (chưa hạch toán, có hàng chờ hoá đơn, lệch, trùng, đã hạch toán);
 * lập hoá đơn mua từ tệp, nhận hoá đơn cho hàng về trước, bỏ qua. Tab "Chứng từ chưa có hoá đơn": hoá đơn mua đã ghi số hoá đơn mà hộp chưa có tệp.
 */
export function InputInvoiceScreen() {
  const [tab, setTab] = useState<'inbox' | 'missing'>('inbox');
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [rows, setRows] = useState<Row[]>([]);
  const [missing, setMissing] = useState<Missing[]>([]);
  const [filter, setFilter] = useState<Status | ''>('');
  const [sel, setSel] = useState<Row | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const fileRef = useRef<HTMLInputElement>(null);
  const canEdit = can('voucher.edit');

  async function load() {
    if (!from || !to) return;
    try {
      const [r, m] = await Promise.all([get<Row[]>('/input-invoices', { from, to }), get<Missing[]>('/input-invoices/missing', { from, to })]);
      setRows(r);
      setMissing(m);
      setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  useEffect(() => { void load(); }, [from, to]);

  async function upload(files: File[]) {
    if (!files.length) return;
    setBusy(`Đang đọc ${files.length} tệp…`);
    try {
      const r = await uploadMany<UploadResult>('/input-invoices/upload', files);
      const added = r.results.filter((x) => x.added).length;
      const had = r.results.filter((x) => x.ok && !x.added).length;
      const bad = r.results.filter((x) => !x.ok);
      toast(`Đã thêm ${added} hoá đơn${had ? `, ${had} đã có trong hộp` : ''}${bad.length ? `, ${bad.length} tệp lỗi: ${bad.slice(0, 3).map((x) => `${x.file} (${x.message})`).join('; ')}` : ''}.`,
        bad.length ? 'error' : undefined);
      setTab('inbox');
      void load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(null);
      if (fileRef.current) fileRef.current.value = '';
    }
  }

  async function createPurchase(r: Row) {
    if (r.parked) { window.location.hash = '#/purchase/xml-import'; return; }
    try {
      const x = await get<{ xml: string; file_name: string }>(`/input-invoices/${r.id}/xml`);
      drillTo('purchase/xml-import', { files: [{ name: x.file_name, xml: x.xml }] });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  /** Bản PDF đi cùng hoá đơn (agent lấy từ hộp thư). */
  async function openFiles(r: Row) {
    try {
      for (const f of await get<{ id: number; name: string }[]>(`/input-invoices/${r.id}/files`)) await openPdf(`/input-invoices/files/${f.id}`, f.name);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function receive(r: Row) {
    try {
      const s = await get<ReceiptPrefill & { message: string | null }>(`/input-invoices/${r.id}/receipt`);
      if (s.message) toast(s.message);
      drillTo('purchase/invoice-receipts', s);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function ignore(r: Row, on: boolean) {
    const note = on ? window.prompt('Lý do bỏ qua (không hạch toán):', '') : null;
    if (on && note === null) return;
    try {
      await post(`/input-invoices/${r.id}/ignore`, { ignored: on, note: note || null });
      void load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function remove(r: Row) {
    if (!(await confirmDialog(<>Xoá hoá đơn <b>{r.invoice_series}-{r.invoice_no}</b> của {r.seller_name} khỏi hộp? Chứng từ đã lập không bị ảnh hưởng.</>,
      { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/input-invoices/${r.id}`);
      void load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const counts = useMemo(() => Object.fromEntries(ORDER.map((s) => [s, rows.filter((r) => r.status === s).length])) as Record<Status, number>, [rows]);
  const shown = filter ? rows.filter((r) => r.status === filter) : rows;
  const cols = useMemo<Column<Row>[]>(() => [
    { key: 'status', title: 'Đối chiếu', width: 150, value: (r) => (r.parked ? 'Chờ mã hàng' : STATUS[r.status].label),
      render: (r) => <span className={'badge ' + STATUS[r.status].cls} title={r.parked ? 'Hoá đơn còn mã hàng chưa có trong danh mục — thêm mã rồi lập hoá đơn mua' : STATUS[r.status].hint}>{r.parked ? 'Chờ mã hàng' : STATUS[r.status].label}</span> },
    { key: 'invoice_date', title: 'Ngày HĐ', type: 'date', width: 88 },
    { key: 'invoice_no', title: 'Ký hiệu - số', width: 140, value: (r) => `${r.invoice_series ? r.invoice_series + '-' : ''}${r.invoice_no}` },
    { key: 'seller_name', title: 'Người bán', width: 240 },
    { key: 'seller_tax_code', title: 'MST', width: 105 },
    { key: 'risk', title: 'Rủi ro thuế', width: 150, cellClass: (r) => (r.risk ? 'text-err' : undefined) },
    { key: 'net_amount', title: 'Tiền hàng', type: 'money', width: 120, total: true },
    { key: 'vat_amount', title: 'Thuế GTGT', type: 'money', width: 105, total: true },
    { key: 'total_amount', title: 'Tổng thanh toán', type: 'money', width: 125, total: true },
    { key: 'booked', title: 'Chứng từ', width: 170, value: (r) => r.booked.map((b) => b.voucher_no).join(', ') },
    { key: 'diff', title: 'Chênh (tiền / thuế)', width: 150,
      value: (r) => (r.booked.length === 1 && r.status === 'diff' ? `${fmtMoney(Number(r.booked_net) - Number(r.net_amount))} / ${fmtMoney(Number(r.booked_vat) - Number(r.vat_amount))}` : '') },
    { key: 'source', title: 'Nguồn', width: 110, value: (r) => (r.source === 'email' ? 'Hộp thư' : r.source === 'xml-import' ? 'Nhập hoá đơn' : 'Tải lên') },
    { key: 'files', title: 'Bản PDF', width: 80, align: 'right', value: (r) => r.files || null },
    { key: 'note', title: 'Ghi chú', width: 220 },
  ], []);
  const mCols = useMemo<Column<Missing>[]>(() => [
    { key: 'posting_date', title: 'Ngày HT', type: 'date', width: 88 },
    { key: 'voucher_no', title: 'Chứng từ', width: 120 },
    { key: 'invoice_no', title: 'Ký hiệu - số HĐ', width: 150, value: (r) => `${r.invoice_series ? r.invoice_series + '-' : ''}${r.invoice_no}` },
    { key: 'invoice_date', title: 'Ngày HĐ', type: 'date', width: 88 },
    { key: 'partner_name', title: 'Người bán', width: 240 },
    { key: 'tax_code', title: 'MST', width: 105 },
    { key: 'total_amount_vnd', title: 'Tổng tiền', type: 'money', width: 125, total: true },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <div className="seg">
          <button className={tab === 'inbox' ? 'on' : ''} onClick={() => setTab('inbox')}>Hoá đơn trong hộp ({rows.length})</button>
          <button className={tab === 'missing' ? 'on' : ''} onClick={() => setTab('missing')} title="Hoá đơn mua / chi phí mua đã ghi số hoá đơn nhưng hộp chưa có tệp hoá đơn điện tử">
            Chứng từ chưa có hoá đơn ({missing.length})</button>
        </div>
        <input ref={fileRef} type="file" accept=".xml" multiple hidden onChange={(e) => void upload(Array.from(e.target.files ?? []))} />
        <button className="btn btn-primary" disabled={!canEdit || !!busy} onClick={() => fileRef.current?.click()}><Upload size={14} /> Tải tệp XML</button>
        <ImportHistoryButton source="input-invoices" title="Lịch sử tải hoá đơn đầu vào của tôi" />
        {tab === 'inbox' && sel && (
          <>
            {(sel.status === 'missing' || sel.status === 'pending') && <button className="btn" disabled={!canEdit} onClick={() => createPurchase(sel)}><FilePlus2 size={14} /> {sel.parked ? 'Mở hoá đơn chờ' : 'Lập hoá đơn mua'}</button>}
            {sel.status === 'pending' && <button className="btn" disabled={!can('voucher.post')} onClick={() => receive(sel)}><FileCheck2 size={14} /> Nhận hoá đơn</button>}
            {sel.status === 'ignored'
              ? <button className="btn" disabled={!canEdit} onClick={() => ignore(sel, false)}><RotateCcw size={14} /> Khôi phục</button>
              : <button className="btn" disabled={!canEdit} onClick={() => ignore(sel, true)}><EyeOff size={14} /> Bỏ qua</button>}
            <button className="btn" disabled={!canEdit} onClick={() => remove(sel)}><Trash2 size={14} /> Xoá</button>
          </>
        )}
        <span className="muted small">Từ</span><DateInput value={from} onChange={setFrom} /><span className="muted small">đến</span><DateInput value={to} onChange={setTo} />
        <button className="btn" onClick={() => void load()} title="Tải lại"><RefreshCw size={14} /></button>
        {busy && <span className="muted small">{busy}</span>}
      </div>
      {tab === 'inbox' && (
        <div className="toolbar" style={{ paddingTop: 0 }}>
          <div className="seg">
            <button className={filter === '' ? 'on' : ''} onClick={() => setFilter('')}>Tất cả</button>
            {ORDER.map((s) => <button key={s} className={filter === s ? 'on' : ''} title={STATUS[s].hint} onClick={() => setFilter(s)}>{STATUS[s].label} ({counts[s]})</button>)}
          </div>
          <span className="muted small">Đối chiếu theo mã số thuế người bán + ký hiệu + số hoá đơn với hoá đơn mua, chi phí mua, lần nhận hoá đơn, dòng thuế ghi tay.</span>
        </div>
      )}
      <div className="split-fill"
        onDragOver={(e) => { if (canEdit) e.preventDefault(); }}
        onDrop={(e) => { e.preventDefault(); if (canEdit) void upload(Array.from(e.dataTransfer.files).filter((f) => f.name.toLowerCase().endsWith('.xml'))); }}>
        {tab === 'inbox'
          ? <DataGrid rows={shown} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id ?? null} onSelect={(r) => setSel(r ?? null)}
            onOpen={(r) => (r.booked[0] ? openBooked(r.booked[0]) : r.status === 'pending' ? receive(r) : canEdit && r.status === 'missing' ? createPurchase(r) : undefined)}
            rowMenu={(r) => [...r.booked.map((b) => ({ label: `Mở ${b.voucher_no}`, onClick: () => openBooked(b) })), ...(r.files ? [{ label: `Mở bản PDF${r.files > 1 ? ` (${r.files} tệp)` : ''}`, onClick: () => void openFiles(r) }] : [])]}
            storageKey="purchase/input-invoices" exportName="Hoa don dau vao"
            emptyText="Chưa có hoá đơn — bấm Tải tệp XML hoặc kéo thả tệp XML hoá đơn điện tử người bán gửi vào đây" />
          : <DataGrid rows={missing} columns={mCols} rowKey={(r) => r.voucher_id} onOpen={(r) => openTradeVoucher(r.voucher_type, r.voucher_id)}
            storageKey="purchase/input-invoices-missing" exportName="Chung tu chua co hoa don dien tu"
            emptyText="Mọi hoá đơn mua có số hoá đơn trong kỳ đều đã có tệp hoá đơn trong hộp" />}
      </div>
    </div>
  );
}
