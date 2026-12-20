import { useCallback, useEffect, useMemo, useState } from 'react';
import { FileCheck2, PackageMinus, Pencil, Plus, Printer, RefreshCw, Save, Search, ShieldCheck, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post, put } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { openTradeVoucher } from './tradeTypes';
import { ExportOnly } from '../../components/ExportOnly';

/** Tình trạng serial (144). */
type SerialInfo = {
  id: number; serial_no: string; item_id: number; item_code: string; item_name: string;
  status: 'new' | 'in_stock' | 'sold' | 'issued' | 'returned_supplier'; warehouse_code: string | null; last_doc: string | null;
  customer_id: number | null; customer_name: string | null; sale_date: string | null; sale_doc: string | null; warranty_until: string | null; in_warranty: boolean;
};
type HistoryRow = {
  voucher_id: number | null; voucher_type: string; voucher_no: string; posting_date: string | null; status: string; is_delivery: boolean;
  partner_name: string | null; warehouse_code: string | null; to_warehouse_code: string | null; warranty_months: number | null;
};
type ClaimBrief = { id: number; claim_no: string; received_date: string; status: ClaimStatus; issue: string; resolution: string | null; in_warranty: boolean };
type ClaimStatus = 'received' | 'repairing' | 'done' | 'returned' | 'rejected';
type ClaimKind = 'warranty' | 'repair' | 'maintenance' | 'install';
type Coverage = 'warranty' | 'contract' | 'paid';
type Claim = ClaimBrief & {
  serial_id: number | null; serial_no: string | null; item_id: number | null; item_code: string | null; item_name: string | null; partner_id: number | null;
  partner_name: string | null; contact: string | null; warranty_until: string | null; returned_date: string | null; cost: number; note: string | null;
  kind: ClaimKind; technician_id: number | null; technician_name: string | null; priority: string; due_date: string | null; contract_id: number | null;
  contract_code: string | null; planned_date: string | null; labor_amount: number; coverage: Coverage; parts_cost: number; revenue: number;
  vouchers: string | null; overdue: boolean;
};
/** Lập phiếu từ màn khác: tra cứu serial (serial_id) hoặc lịch bảo trì (hợp đồng + kỳ). */
export type ClaimPrefill = { serial_id?: number; kind?: ClaimKind; contract_id?: number; planned_date?: string; partner_id?: number; issue?: string };

const SERIAL_STATUS: Record<SerialInfo['status'], string> = {
  new: 'Chưa nhập', in_stock: 'Trong kho', sold: 'Đã bán', issued: 'Đã xuất', returned_supplier: 'Đã trả NCC',
};
export const CLAIM_STATUS: Record<ClaimStatus, string> = {
  received: 'Đã nhận', repairing: 'Đang sửa', done: 'Đã sửa xong', returned: 'Đã trả khách', rejected: 'Từ chối bảo hành',
};
const CLAIM_CLASS: Record<ClaimStatus, string> = { received: 'badge-warn', repairing: 'badge', done: 'badge-ok', returned: 'badge-ok', rejected: 'badge-err' };
const TYPE_LABEL: Record<string, string> = {
  DK: 'Tồn đầu kỳ', MH: 'Mua hàng', NK: 'Nhập kho', HD: 'Bán hàng', XK: 'Xuất kho', CK: 'Chuyển kho', TL: 'Khách trả lại', TM: 'Trả lại NCC',
};

function WarrantyBadge({ s }: { s: Pick<SerialInfo, 'warranty_until' | 'in_warranty'> }) {
  if (!s.warranty_until) return <span className="muted">—</span>;
  return <span className={s.in_warranty ? 'text-ok' : 'text-err'}>{fmtDate(s.warranty_until)}{s.in_warranty ? '' : ' (hết hạn)'}</span>;
}

/** Tra cứu serial: tình trạng (trong kho / đã bán), khách mua, hạn bảo hành, lịch sử nhập – xuất, phiếu bảo hành. */
export function SerialScreen() {
  const [q, setQ] = useState('');
  const [itemId, setItemId] = useState<number | null>(null);
  const [status, setStatus] = useState('');
  const [rows, setRows] = useState<SerialInfo[]>([]);
  const [sel, setSel] = useState<SerialInfo | null>(null);
  const [detail, setDetail] = useState<{ history: HistoryRow[]; claims: ClaimBrief[] } | null>(null);
  const [loading, setLoading] = useState(false);
  const items = useCatalog('items');
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.track_serial).map((i) => ({ value: String(i.id), code: i.code, label: i.name })), [items]);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const data = await get<SerialInfo[]>('/serials', { q: q.trim() || null, itemId, status: status || null });
      setRows(data);
      setSel((s) => data.find((r) => r.id === s?.id) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [q, itemId, status]);
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [itemId, status]);
  useEffect(() => {
    if (!sel) return setDetail(null);
    let alive = true;
    get<{ history: HistoryRow[]; claims: ClaimBrief[] }>(`/serials/${sel.id}`).then((d) => alive && setDetail(d), (e) => toast(errorText(e), 'error'));
    return () => {
      alive = false;
    };
  }, [sel]);

  const columns = useMemo<Column<SerialInfo>[]>(() => [
    { key: 'serial_no', title: 'Serial', width: 150, render: (r) => <b>{r.serial_no}</b> },
    { key: 'item_code', title: 'Mã hàng', width: 100 },
    { key: 'item_name', title: 'Tên hàng', width: 220 },
    {
      key: 'status', title: 'Tình trạng', width: 110, align: 'center', value: (r) => SERIAL_STATUS[r.status],
      render: (r) => <span className={'badge ' + (r.status === 'in_stock' ? 'badge-ok' : r.status === 'sold' ? '' : 'badge-warn')}>{SERIAL_STATUS[r.status]}</span>,
    },
    { key: 'warehouse_code', title: 'Kho', width: 70, align: 'center' },
    { key: 'customer_name', title: 'Khách hàng', width: 180 },
    { key: 'sale_date', title: 'Ngày bán', type: 'date', width: 92 },
    { key: 'warranty_until', title: 'Bảo hành đến', width: 130, value: (r) => r.warranty_until ?? '', render: (r) => <WarrantyBadge s={r} /> },
    { key: 'last_doc', title: 'Chứng từ gần nhất', width: 220 },
  ], []);
  const histColumns = useMemo<Column<HistoryRow>[]>(() => [
    { key: 'posting_date', title: 'Ngày', type: 'date', width: 92 },
    {
      key: 'voucher_type', title: 'Nghiệp vụ', width: 120,
      value: (h) => (h.voucher_type === 'XK' && h.is_delivery ? 'Giao hàng' : TYPE_LABEL[h.voucher_type] ?? h.voucher_type),
    },
    {
      key: 'voucher_no', title: 'Chứng từ', width: 120,
      render: (h) => (h.voucher_id ? <a className="link" onClick={() => openTradeVoucher(h.voucher_type, h.voucher_id!)}>{h.voucher_no}</a> : h.voucher_no),
    },
    { key: 'status', title: 'Ghi sổ', width: 80, value: (h) => (h.status === 'posted' ? 'Đã ghi' : 'Nháp') },
    { key: 'partner_name', title: 'Đối tượng', width: 200 },
    { key: 'warehouse_code', title: 'Kho', width: 70 },
    { key: 'to_warehouse_code', title: 'Kho nhận', width: 80 },
    { key: 'warranty_months', title: 'Bảo hành (tháng)', type: 'number', decimals: 0, width: 110 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field"><Search size={14} />
          <input className="inp" style={{ width: 200 }} placeholder="Serial hoặc mã hàng, Enter để tìm" value={q} onChange={(e) => setQ(e.target.value)}
            onKeyDown={(e) => e.key === 'Enter' && load()} aria-label="Tìm serial" />
        </label>
        <span style={{ width: 260 }}><Combo value={itemId ? String(itemId) : null} options={itemOpts} allowClear placeholder="Mọi mặt hàng theo dõi serial" dropdownWidth={420}
          onChange={(v) => setItemId(v ? Number(v) : null)} /></span>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Tình trạng">
          <option value="">Mọi tình trạng</option>
          {(['in_stock', 'sold', 'issued', 'returned_supplier'] as const).map((s) => <option key={s} value={s}>{SERIAL_STATUS[s]}</option>)}
        </select>
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!sel || !can('voucher.edit')} onClick={() => sel && drillTo('sales/warranty', { prefill: { serial_id: sel.id, kind: sel.status === 'sold' ? 'warranty' : 'repair' } })}
          title="Lập phiếu tiếp nhận bảo hành cho serial đang chọn"><ShieldCheck size={15} /> Lập phiếu bảo hành</button>
        <ExportOnly><button className="btn" disabled={!sel || sel.status !== 'sold'} title="Giấy bảo hành của serial đã bán (theo chứng từ bán)"
          onClick={() => sel && openPdf(`/serials/${sel.id}/warranty-pdf`, `Bao_hanh_${sel.serial_no}.pdf`).catch((e) => toast(errorText(e), 'error'))}>
          <Printer size={15} /> In giấy bảo hành</button></ExportOnly>
      </div>
      <div className="split-top">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading} storageKey="serials"
          exportName="Tra cuu serial" emptyText="Không có serial — bật Theo dõi số serial ở danh mục mặt hàng, ghi serial khi nhập / xuất kho" />
      </div>
      <div className="split-bottom">
        <div className="panel-title">Lịch sử {sel && <span className="muted">— {sel.serial_no} · {sel.item_code}
          {detail && detail.claims.length > 0 ? ` · ${detail.claims.length} lần bảo hành: ${detail.claims.map((c) => `${c.claim_no} (${CLAIM_STATUS[c.status]})`).join(', ')}` : ''}</span>}</div>
        <DataGrid rows={detail?.history ?? []} columns={histColumns} rowKey={(h) => `${h.voucher_id ?? 0}-${h.voucher_type}`} storageKey="serials.history"
          exportName={`Lich su serial ${sel?.serial_no ?? ''}`} emptyText="Chọn một serial" />
      </div>
    </div>
  );
}

export const CLAIM_KIND: Record<ClaimKind, string> = { warranty: 'Bảo hành', repair: 'Sửa chữa', maintenance: 'Bảo trì', install: 'Lắp đặt' };
const COVERAGE: Record<Coverage, string> = { warranty: 'Bảo hành', contract: 'Theo hợp đồng', paid: 'Tính phí' };
const COVERAGE_CLASS: Record<Coverage, string> = { warranty: 'badge-ok', contract: 'badge', paid: 'badge-warn' };
const PRIORITY: Record<string, string> = { low: 'Thấp', normal: 'Bình thường', high: 'Cao', urgent: 'Khẩn' };

/**
 * Phiếu dịch vụ sau bán (144, 146): bảo hành / sửa chữa / bảo trì / lắp đặt theo serial, mặt hàng hoặc hợp đồng; diện chi trả (bảo hành → theo hợp đồng → tính phí)
 * theo ngày nhận; kỹ thuật viên, hạn xử lý; xuất linh kiện, lập hoá đơn tính phí gắn phiếu (chi phí, doanh thu của phiếu).
 */
export function WarrantyScreen() {
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(isoToday());
  const [status, setStatus] = useState('');
  const [kind, setKind] = useState('');
  const [rows, setRows] = useState<Claim[]>([]);
  const [sel, setSel] = useState<Claim | null>(null);
  const [loading, setLoading] = useState(false);
  const [drill] = useState(() => takeDrill<{ prefill?: ClaimPrefill }>('sales/warranty'));
  const [editor, setEditor] = useState<{ row: Claim | null; prefill?: ClaimPrefill } | null>(drill?.prefill ? { row: null, prefill: drill.prefill } : null);
  const canEdit = can('voucher.edit');

  const load = useCallback(async (selectId?: number) => {
    setLoading(true);
    try {
      const data = await get<Claim[]>('/warranty-claims', { from, to, status: status || null, kind: kind || null });
      setRows(data);
      setSel((s) => data.find((r) => r.id === (selectId ?? s?.id)) ?? data[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [from, to, status, kind]);
  useEffect(() => {
    load();
  }, [load]);

  async function remove(r: Claim) {
    if (!(await confirmDialog(<>Xoá phiếu dịch vụ <b>{r.claim_no}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/warranty-claims/${r.id}`);
      toast('Đã xoá.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Phiếu xuất linh kiện (Nợ 6415 chi phí bảo hành khi không tính phí) hoặc hoá đơn bán tính phí, gắn phiếu dịch vụ. */
  function makeVoucher(r: Claim, invoice: boolean) {
    const desc = `${invoice ? 'Thu phí' : 'Linh kiện'} ${CLAIM_KIND[r.kind].toLowerCase()} theo phiếu ${r.claim_no}${r.serial_no ? ` — serial ${r.serial_no}` : ''}`;
    const prefill = {
      head: {
        service_ticket_id: r.id, service_ticket_no: r.claim_no, description: desc,
        ...(invoice ? { partner_id: r.partner_id, partner_name: r.partner_name ?? '' } : { header_account: r.coverage === 'paid' ? '632' : '6415' }),
      },
      lines: [],
    };
    drillTo(invoice ? 'sales/invoices' : 'inventory/issues', { prefill });
  }

  const columns = useMemo<Column<Claim>[]>(() => [
    { key: 'claim_no', title: 'Số phiếu', width: 110, render: (r) => <span className="link">{r.claim_no}</span> },
    { key: 'received_date', title: 'Ngày nhận', type: 'date', width: 92 },
    { key: 'kind', title: 'Loại', width: 90, value: (r) => CLAIM_KIND[r.kind] },
    { key: 'serial_no', title: 'Serial', width: 120 },
    { key: 'item_name', title: 'Thiết bị', width: 170, value: (r) => (r.item_code ? `${r.item_code} – ${r.item_name}` : r.contract_code ? `HĐ ${r.contract_code}` : '') },
    { key: 'partner_name', title: 'Khách hàng', width: 160 },
    { key: 'issue', title: 'Yêu cầu / lỗi', width: 200 },
    {
      key: 'coverage', title: 'Chi trả', width: 120, align: 'center', value: (r) => COVERAGE[r.coverage],
      render: (r) => <span className={'badge ' + COVERAGE_CLASS[r.coverage]} title={r.warranty_until ? `Bảo hành đến ${fmtDate(r.warranty_until)}` : ''}>{COVERAGE[r.coverage]}</span>,
    },
    { key: 'technician_name', title: 'Kỹ thuật viên', width: 140 },
    { key: 'priority', title: 'Ưu tiên', width: 90, value: (r) => PRIORITY[r.priority] ?? r.priority },
    {
      key: 'due_date', title: 'Hạn xử lý', width: 100, value: (r) => r.due_date ?? '',
      render: (r) => (r.due_date ? <span className={r.overdue ? 'text-err' : ''}>{fmtDate(r.due_date)}{r.overdue ? ' (quá hạn)' : ''}</span> : ''),
    },
    {
      key: 'status', title: 'Xử lý', width: 120, align: 'center', value: (r) => CLAIM_STATUS[r.status],
      render: (r) => <span className={'badge ' + CLAIM_CLASS[r.status]}>{CLAIM_STATUS[r.status]}</span>,
    },
    { key: 'resolution', title: 'Kết quả', width: 160 },
    { key: 'returned_date', title: 'Ngày trả', type: 'date', width: 92 },
    { key: 'parts_cost', title: 'Linh kiện (giá vốn)', type: 'money', width: 120, total: true },
    { key: 'revenue', title: 'Doanh thu', type: 'money', width: 110, total: true },
    { key: 'cost', title: 'Chi phí khác', type: 'money', width: 100, total: true },
    { key: 'vouchers', title: 'Chứng từ', width: 150 },
  ], []);

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditor({ row: null })}><Plus size={15} /> Mới</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditor({ row: sel })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && makeVoucher(sel, false)}
          title="Lập phiếu xuất kho linh kiện gắn phiếu (bảo hành / hợp đồng: Nợ 6415 chi phí bảo hành)"><PackageMinus size={15} /> Xuất linh kiện</button>
        <button className="btn" disabled={!sel || !canEdit || !sel.partner_id} onClick={() => sel && makeVoucher(sel, true)}
          title="Lập hoá đơn bán thu phí sửa chữa (linh kiện, tiền công) gắn phiếu"><FileCheck2 size={15} /> Lập hoá đơn</button>
        <button className="btn" disabled={!sel} onClick={() => sel && openPdf(`/warranty-claims/${sel.id}/pdf`, `Phieu_dich_vu_${sel.claim_no}.pdf`)}
          title="In phiếu dịch vụ (khách ký nhận khi giao và khi nhận lại thiết bị)"><Printer size={15} /> In phiếu</button>
        <span className="toolbar-sep" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" value={kind} onChange={(e) => setKind(e.target.value)} aria-label="Lọc loại">
          <option value="">Mọi loại</option>
          {(Object.keys(CLAIM_KIND) as ClaimKind[]).map((k) => <option key={k} value={k}>{CLAIM_KIND[k]}</option>)}
        </select>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Lọc trạng thái">
          <option value="">Mọi trạng thái</option>
          <option value="open">Đang mở (mọi ngày)</option>
          <option value="overdue">Quá hạn xử lý (mọi ngày)</option>
          {(Object.keys(CLAIM_STATUS) as ClaimStatus[]).map((s) => <option key={s} value={s}>{CLAIM_STATUS[s]}</option>)}
        </select>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={(r) => canEdit && setEditor({ row: r })}
          rowClass={(r) => (r.overdue ? 'row-overdue' : undefined)} loading={loading} storageKey="warranty-claims" exportName="Phieu dich vu"
          emptyText="Chưa có phiếu dịch vụ trong khoảng ngày" />
      </div>
      {editor && <ClaimEditor row={editor.row} prefill={editor.prefill} onClose={() => setEditor(null)} onSaved={(id) => load(id)} />}
    </div>
  );
}

function ClaimEditor({ row, prefill, onClose, onSaved }: { row: Claim | null; prefill?: ClaimPrefill; onClose: () => void; onSaved: (id: number) => void }) {
  const [serial, setSerial] = useState<SerialInfo | null>(null);
  const [search, setSearch] = useState(row?.serial_no ?? '');
  const [found, setFound] = useState<SerialInfo[] | null>(null);
  const [f, setF] = useState({
    claim_no: row?.claim_no ?? '', received_date: (row?.received_date?.slice(0, 10) ?? prefill?.planned_date ?? isoToday()) as string | null,
    partner_id: row?.partner_id ?? prefill?.partner_id ?? null, contact: row?.contact ?? '', issue: row?.issue ?? prefill?.issue ?? '',
    status: (row?.status ?? 'received') as ClaimStatus, resolution: row?.resolution ?? '', returned_date: (row?.returned_date?.slice(0, 10) ?? null) as string | null,
    cost: (row ? Number(row.cost) : null) as number | null, note: row?.note ?? '',
    kind: (row?.kind ?? prefill?.kind ?? 'warranty') as ClaimKind, item_id: row?.serial_id ? null : row?.item_id ?? null,
    technician_id: row?.technician_id ?? null, priority: row?.priority ?? 'normal', due_date: (row?.due_date?.slice(0, 10) ?? null) as string | null,
    contract_id: row?.contract_id ?? prefill?.contract_id ?? null, planned_date: (row?.planned_date?.slice(0, 10) ?? prefill?.planned_date ?? null) as string | null,
    labor_amount: (row ? Number(row.labor_amount) : null) as number | null,
  });
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const partners = useCatalog('partners');
  const items = useCatalog('items');
  const [contracts, setContracts] = useState<{ id: number; code: string; name: string; partner_id: number; is_active: boolean }[]>([]);
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const staffOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active && p.is_employee).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const itemOpts = useMemo<ComboOption[]>(() => items.filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name })), [items]);
  const contractOpts = useMemo<ComboOption[]>(() => contracts.filter((c) => c.is_active && (!f.partner_id || c.partner_id === f.partner_id))
    .map((c) => ({ value: String(c.id), code: c.code, label: c.name })), [contracts, f.partner_id]);
  useEffect(() => {
    get<typeof contracts>('/service-contracts').then(setContracts, () => setContracts([]));
  }, []);

  useEffect(() => {
    const id = row?.serial_id ?? prefill?.serial_id;
    if (!id) return;
    get<{ info: SerialInfo }>(`/serials/${id}`).then((d) => {
      setSerial(d.info);
      setSearch(d.info.serial_no);
      if (!row) setF((x) => ({ ...x, partner_id: x.partner_id ?? d.info.customer_id }));
    }, (e) => setErr(errorText(e)));
  }, [row, prefill]);

  async function find() {
    if (!search.trim()) { setSerial(null); return; }
    try {
      const list = await get<SerialInfo[]>('/serials', { q: search.trim() });
      const exact = list.filter((s) => s.serial_no.toLowerCase() === search.trim().toLowerCase());
      const use = exact.length ? exact : list;
      if (use.length === 1) pick(use[0]);
      else setFound(use);
      if (use.length === 0) setErr(`Không tìm thấy serial ${search.trim()}.`);
    } catch (e) {
      setErr(errorText(e));
    }
  }
  function pick(s: SerialInfo) {
    setSerial(s);
    setSearch(s.serial_no);
    setFound(null);
    setErr('');
    setF((x) => ({ ...x, partner_id: x.partner_id ?? s.customer_id, item_id: null }));
  }

  async function save() {
    setErr('');
    if (!serial && !f.item_id && !f.contract_id) return setErr('Chọn serial, mặt hàng hoặc hợp đồng dịch vụ.');
    if (!f.received_date) return setErr('Chưa nhập ngày nhận.');
    const body = {
      claim_no: f.claim_no.trim() || null, received_date: f.received_date, serial_id: serial?.id ?? null, partner_id: f.partner_id, contact: f.contact || null,
      issue: f.issue, status: f.status, resolution: f.resolution || null, returned_date: f.returned_date, cost: f.cost ?? 0, note: f.note || null,
      kind: f.kind, item_id: serial ? null : f.item_id, technician_id: f.technician_id, priority: f.priority, due_date: f.due_date,
      contract_id: f.contract_id, planned_date: f.kind === 'maintenance' ? f.planned_date : null, labor_amount: f.labor_amount ?? 0,
    };
    setBusy(true);
    try {
      const r = row ? await put<{ id: number }>(`/warranty-claims/${row.id}`, body) : await post<{ id: number }>('/warranty-claims', body);
      toast('Đã lưu phiếu dịch vụ.');
      onSaved(r.id);
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  const inWarranty = serial?.warranty_until && f.received_date ? serial.warranty_until.slice(0, 10) >= f.received_date : false;
  return (
    <Dialog title={`${row ? 'Sửa' : 'Thêm'} phiếu dịch vụ${row ? ` ${row.claim_no}` : ''}${row ? ` — ${COVERAGE[row.coverage].toLowerCase()}` : ''}`} onClose={onClose} width={860}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="muted small grow">Diện chi trả tự xét khi lưu: còn bảo hành → theo hợp đồng dịch vụ → tính phí.</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}><Save size={15} /> Lưu</button>
      </>}>
      <div className="form-grid" data-testid="claim-form">
        <label className="fld"><span>Loại</span>
          <select className="inp" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value as ClaimKind })}>
            {(Object.keys(CLAIM_KIND) as ClaimKind[]).map((k) => <option key={k} value={k}>{CLAIM_KIND[k]}</option>)}
          </select>
        </label>
        <label className="fld"><span>Serial</span>
          <span style={{ display: 'flex', gap: 6 }}>
            <input className="inp" value={search} autoFocus={!row && !prefill} placeholder="Gõ / quét serial rồi Enter" onChange={(e) => setSearch(e.target.value)}
              onKeyDown={(e) => e.key === 'Enter' && find()} />
            <button className="btn btn-sm" onClick={find} title="Tìm serial"><Search size={14} /></button>
          </span>
        </label>
        <label className="fld"><span>Số phiếu</span><input className="inp" value={f.claim_no} placeholder="Tự cấp khi lưu" onChange={(e) => setF({ ...f, claim_no: e.target.value })} /></label>
        {found && found.length > 1 && (
          <div className="span3">
            {found.map((s) => <button key={s.id} className="btn btn-sm" style={{ margin: 2 }} onClick={() => pick(s)}>{s.serial_no} · {s.item_code}</button>)}
          </div>
        )}
        {serial ? (
          <div className={'span3 check-strip ' + (inWarranty ? 'ok' : 'warn')} data-testid="claim-serial">
            <b>{serial.item_code} – {serial.item_name}</b>
            <span>{SERIAL_STATUS[serial.status]}{serial.customer_name ? ` · khách ${serial.customer_name}` : ''}{serial.sale_date ? ` · bán ${fmtDate(serial.sale_date)}` : ''}</span>
            <span>{serial.warranty_until ? `Bảo hành đến ${fmtDate(serial.warranty_until)} — ${inWarranty ? 'còn hạn' : 'hết hạn'} tại ngày nhận` : 'Không có hạn bảo hành'}</span>
          </div>
        ) : (
          <label className="fld span3"><span>Thiết bị (không có serial)</span>
            <Combo value={f.item_id ? String(f.item_id) : null} options={itemOpts} allowClear dropdownWidth={420} onChange={(v) => setF({ ...f, item_id: v ? Number(v) : null })} />
          </label>
        )}
        <label className="fld"><span>Ngày nhận<i className="req">*</i></span><DateInput value={f.received_date} onChange={(v) => setF({ ...f, received_date: v })} /></label>
        <label className="fld span2"><span>Khách hàng</span>
          <Combo value={f.partner_id ? String(f.partner_id) : null} options={partnerOpts} allowClear dropdownWidth={420} onChange={(v) => setF({ ...f, partner_id: v ? Number(v) : null })} />
        </label>
        <label className="fld"><span>Hợp đồng dịch vụ</span>
          <Combo value={f.contract_id ? String(f.contract_id) : null} options={contractOpts} allowClear placeholder="Tự tìm theo serial" dropdownWidth={380}
            onChange={(v) => setF({ ...f, contract_id: v ? Number(v) : null })} />
        </label>
        {f.kind === 'maintenance' && (
          <label className="fld"><span>Kỳ bảo trì</span><DateInput value={f.planned_date} onChange={(v) => setF({ ...f, planned_date: v })} /></label>
        )}
        <label className="fld"><span>Người liên hệ</span><input className="inp" value={f.contact} onChange={(e) => setF({ ...f, contact: e.target.value })} /></label>
        <label className="fld span3"><span>Yêu cầu / lỗi khách báo<i className="req">*</i></span>
          <input className="inp" value={f.issue} onChange={(e) => setF({ ...f, issue: e.target.value })} /></label>
        <label className="fld"><span>Kỹ thuật viên</span>
          <Combo value={f.technician_id ? String(f.technician_id) : null} options={staffOpts} allowClear dropdownWidth={340} onChange={(v) => setF({ ...f, technician_id: v ? Number(v) : null })} />
        </label>
        <label className="fld"><span>Ưu tiên</span>
          <select className="inp" value={f.priority} onChange={(e) => setF({ ...f, priority: e.target.value })}>
            {Object.entries(PRIORITY).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select>
        </label>
        <label className="fld"><span>Hạn xử lý</span><DateInput value={f.due_date} onChange={(v) => setF({ ...f, due_date: v })} /></label>
        <label className="fld"><span>Xử lý</span>
          <select className="inp" value={f.status} onChange={(e) => setF({ ...f, status: e.target.value as ClaimStatus })}>
            {(Object.keys(CLAIM_STATUS) as ClaimStatus[]).map((s) => <option key={s} value={s}>{CLAIM_STATUS[s]}</option>)}
          </select>
        </label>
        <label className="fld"><span>Ngày trả khách</span><DateInput value={f.returned_date} onChange={(v) => setF({ ...f, returned_date: v })} /></label>
        <label className="fld" title="Tiền công dự kiến thu khách (lập hoá đơn bằng nút Lập hoá đơn)"><span>Tiền công</span>
          <MoneyInput value={f.labor_amount} decimals={0} onChange={(v) => setF({ ...f, labor_amount: v })} /></label>
        <label className="fld span2"><span>Kết quả xử lý</span><input className="inp" value={f.resolution} onChange={(e) => setF({ ...f, resolution: e.target.value })} /></label>
        <label className="fld" title="Chi phí khác (đi lại, thuê ngoài…) — theo dõi, không ghi sổ"><span>Chi phí khác</span>
          <MoneyInput value={f.cost} decimals={0} onChange={(v) => setF({ ...f, cost: v })} /></label>
        <label className="fld span3"><span>Ghi chú</span><input className="inp" value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></label>
      </div>
    </Dialog>
  );
}
