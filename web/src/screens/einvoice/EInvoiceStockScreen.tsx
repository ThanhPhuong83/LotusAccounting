import { useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Ban, Eye, FileCode2, FileText, RefreshCw, Replace, Send, Truck } from 'lucide-react';
import { DataGrid, type Column, type MenuItem } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { download, errorText, get, post } from '../../lib/api';
import { fmtDate, fmtMoney, isoToday, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { takeDrill } from '../../lib/drill';
import { EINV_STATUS, EInvoiceDetail } from './EInvoiceScreens';

type Row = {
  voucher_id: number; voucher_no: string; voucher_date: string; voucher_status: string; description: string | null;
  from_warehouse: string | null; to_warehouse: string | null; agency: boolean; total_cost: number | null;
  id: number | null; status: string; template_code: string | null; serial: string | null; invoice_no: number | null; issue_date: string | null;
  lookup_code: string | null; tax_auth_code: string | null; provider: string | null; environment: string | null; error: string | null;
  kind: string | null; related_id: number | null; pending: boolean; related_label: string | null; pending_replace_id: number | null;
  vehicle: string | null; receiver: string | null;
};
type Transport = {
  order_ref: string | null; contract_no: string | null; contract_date: string | null; transport_contract: string | null; shipper: string | null;
  carrier: string | null; vehicle: string | null; from_address: string | null; receiver_name: string | null; receiver_tax_code: string | null;
  to_address: string | null; receiver_contact: string | null; show_price: boolean;
};
type Defaults = {
  voucher_no: string; voucher_date: string; agency: boolean; form: string; title: string; from_warehouse: string; to_warehouse: string;
  lines: number; total_cost: number; transport: Transport; series: { id: number; code: string }[];
};

const LIVE = ['sent', 'issued', 'accepted'];

/**
 * Phiếu xuất kho điện tử (chứng từ quản lý như hoá đơn, khoản 7 Điều 8 NĐ 254/2026/NĐ-CP): lập từ phiếu chuyển kho đã ghi sổ — kho nhận là kho hàng gửi bán
 * đại lý (TK 157) → phiếu xuất kho hàng gửi bán đại lý (04/HGĐL), còn lại → phiếu xuất kho kiêm vận chuyển nội bộ (03/XKNB). Mẫu số 6, ký hiệu chữ B / N.
 */
export function EInvoiceStockScreen() {
  const year = new Date().getFullYear();
  // Mở thẳng một phiếu chuyển kho (từ lệnh điều chuyển giữa nhà máy, 288).
  const [drill] = useState(() => takeDrill<{ voucherId?: number; date?: string }>('invoice/stock-transfers'));
  const [from, setFrom] = useState<string | null>(drill?.date ?? isoYearStart());
  const [to, setTo] = useState<string | null>(drill?.date ?? `${year}-12-31`);
  const [status, setStatus] = useState('');
  const [rows, setRows] = useState<Row[]>([]);
  const [sel, setSel] = useState<Row | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [editing, setEditing] = useState<Row | null>(null);
  const [issuing, setIssuing] = useState<Row | null>(null);
  const [detail, setDetail] = useState<number | null>(null);
  const canIssue = can('einvoice.issue');
  const drillDone = useRef(false);

  const load = async () => {
    if (!from || !to) return;
    setLoading(true);
    try {
      const r = await get<Row[]>('/einvoices/stock', { from, to, status: status || null });
      setRows(r);
      if (drill?.voucherId && !drillDone.current) {
        drillDone.current = true;
        const x = r.find((v) => v.voucher_id === drill.voucherId);
        if (x) { setSel(x); if (canIssue && x.voucher_status === 'posted' && (!LIVE.includes(x.status) || x.pending_replace_id)) setEditing(x); }
      }
      setSel((s) => (s ? r.find((x) => x.voucher_id === s.voucher_id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [status]);

  async function run(fn: () => Promise<unknown>, okText: string) {
    setBusy(true);
    try {
      await fn();
      toast(okText);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
      await load();
    }
  }
  const pdf = (r: Row) => r.id && download(`/einvoices/${r.id}/pdf`, `PXK_${r.voucher_no}${r.invoice_no ? '_' + r.invoice_no : ''}.pdf`).catch((e) => toast(errorText(e), 'error'));
  const xml = (r: Row) => r.id && download(`/einvoices/${r.id}/xml`, `PXK_${r.voucher_no}.xml`).catch((e) => toast(errorText(e), 'error'));
  async function replace(r: Row) {
    if (!r.id || !(await confirmDialog(`Lập phiếu thay thế cho phiếu ${r.serial} số ${r.invoice_no}? Phiếu chuyển kho ${r.voucher_no} được mở để sửa tới khi phát hành phiếu thay thế; `
      + 'phát hành xong phiếu cũ hết hiệu lực.', { okText: 'Lập phiếu thay thế' }))) return;
    await run(() => post(`/einvoices/${r.id}/replace`, { reason: 13 }), 'Đã lập phiếu thay thế — sửa phiếu chuyển kho / thông tin vận chuyển nếu cần rồi phát hành.');
  }
  async function dropDraft(r: Row) {
    const id = r.pending_replace_id ?? r.id;
    if (!id || !(await confirmDialog('Bỏ bản nháp phiếu xuất kho này?', { danger: true, okText: 'Bỏ nháp' }))) return;
    await run(() => post(`/einvoices/${id}/cancel`, { reason: 'Bỏ bản nháp phiếu xuất kho' }), 'Đã bỏ bản nháp.');
  }

  const live = !!sel && LIVE.includes(sel.status);
  const draft = !!sel && (sel.status === 'draft' || sel.status === 'error' || !!sel.pending_replace_id);
  const posted = sel?.voucher_status === 'posted';
  const columns = useMemo<Column<Row>[]>(() => [
    { key: 'voucher_date', title: 'Ngày CK', type: 'date', width: 92 },
    { key: 'voucher_no', title: 'Phiếu chuyển kho', width: 120 },
    { key: 'route', title: 'Kho xuất → kho nhận', width: 240, value: (r) => `${r.from_warehouse ?? '—'} → ${r.to_warehouse ?? '—'}` },
    { key: 'agency', title: 'Loại phiếu', width: 170, value: (r) => (r.agency ? '04/HGĐL — gửi bán đại lý' : '03/XKNB — vận chuyển nội bộ') },
    { key: 'status', title: 'Trạng thái', width: 130, value: (r) => (r.pending_replace_id ? 'Đang thay thế' : EINV_STATUS[r.status]?.label ?? r.status),
      render: (r) => <span className={'badge ' + (r.pending_replace_id ? 'badge-warn' : EINV_STATUS[r.status]?.cls ?? '')}>{r.pending_replace_id ? 'Đang thay thế' : EINV_STATUS[r.status]?.label ?? r.status}</span> },
    { key: 'serial', title: 'Ký hiệu', width: 90, value: (r) => (r.serial ? `${r.template_code}${r.serial}` : '') },
    { key: 'invoice_no', title: 'Số', width: 80, align: 'right', value: (r) => (r.invoice_no ? String(r.invoice_no).padStart(8, '0') : '') },
    { key: 'issue_date', title: 'Ngày lập', type: 'date', width: 92 },
    { key: 'receiver', title: 'Người nhận hàng', width: 200 },
    { key: 'vehicle', title: 'Phương tiện', width: 130 },
    { key: 'total_cost', title: 'Giá vốn xuất kho', type: 'money', width: 120 },
    { key: 'related_label', title: 'Thay thế cho', width: 150 },
    { key: 'error', title: 'Lỗi', width: 260, cellClass: () => 'text-err' },
  ], []);
  const menu = (r: Row): MenuItem[] => [
    { label: 'Lập / sửa phiếu…', icon: <Truck size={14} />, onClick: () => setEditing(r), disabled: !canIssue || r.voucher_status !== 'posted' || (LIVE.includes(r.status) && !r.pending_replace_id) },
    { label: 'Phát hành…', icon: <Send size={14} />, onClick: () => setIssuing(r), disabled: !canIssue || !((r.status === 'draft' || r.status === 'error') || r.pending_replace_id) },
    { label: 'Xem PDF', icon: <FileText size={14} />, onClick: () => pdf(r), disabled: !r.id },
    { label: 'Tải XML', icon: <FileCode2 size={14} />, onClick: () => xml(r), disabled: !r.id },
    { label: 'Lập phiếu thay thế', icon: <Replace size={14} />, onClick: () => replace(r), disabled: !canIssue || !LIVE.includes(r.status) || !!r.pending_replace_id },
  ];

  return (
    <div className="split">
      <div className="einv-bar">
        <Truck size={15} /> Phiếu xuất kho điện tử lập từ <b>phiếu chuyển kho</b> đã ghi sổ: kho nhận là kho hàng gửi bán đại lý (TK 157) → phiếu gửi bán đại lý (04/HGĐL, ký hiệu chữ B),
        còn lại → phiếu kiêm vận chuyển nội bộ (03/XKNB, chữ N). Ký hiệu mẫu số 6 khai ở Hoá đơn › Mẫu số, ký hiệu hoá đơn.
      </div>
      <div className="toolbar">
        <button className="btn" disabled={!canIssue || !sel || !posted || (live && !sel.pending_replace_id) || busy} onClick={() => sel && setEditing(sel)} data-testid="pxk-edit">
          <Truck size={14} /> {sel?.id && !live ? 'Sửa phiếu' : 'Lập phiếu'}</button>
        <button className="btn btn-primary" disabled={!canIssue || !sel || !draft || busy} onClick={() => sel && setIssuing(sel)} data-testid="pxk-issue"><Send size={14} /> Phát hành</button>
        <button className="btn" disabled={!canIssue || !live || busy} onClick={() => sel?.id && run(() => post(`/einvoices/${sel.id}/refresh`), 'Đã cập nhật trạng thái.')}>
          <RefreshCw size={14} /> Cập nhật trạng thái</button>
        <button className="btn" disabled={!sel?.id} onClick={() => sel?.id && setDetail(sel.pending_replace_id ?? sel.id)}><Eye size={14} /> Chi tiết</button>
        <button className="btn" disabled={!sel?.id} onClick={() => sel && pdf(sel)}><FileText size={14} /> PDF</button>
        <button className="btn" disabled={!sel?.id} onClick={() => sel && xml(sel)}><FileCode2 size={14} /> XML</button>
        <button className="btn" disabled={!canIssue || busy || !live || !!sel?.pending_replace_id} onClick={() => sel && replace(sel)}><Replace size={14} /> Thay thế</button>
        <button className="btn" disabled={!canIssue || busy || !draft} onClick={() => sel && dropDraft(sel)}><Ban size={14} /> Bỏ nháp</button>
        <span className="toolbar-sep" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Trạng thái phiếu">
          <option value="">Mọi trạng thái</option>
          {['none', 'draft', 'sent', 'issued', 'accepted', 'error', 'replaced'].map((k) => <option key={k} value={k}>{EINV_STATUS[k].label}</option>)}
        </select>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Xem</button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.voucher_id} loading={loading} selectedKey={sel?.voucher_id ?? null} onSelect={setSel}
          onOpen={(r) => (r.id ? setDetail(r.id) : setEditing(r))} rowMenu={menu} storageKey="einvoice-stock" exportName="Phieu xuat kho dien tu"
          emptyText="Không có phiếu chuyển kho trong kỳ" />
      </div>
      {editing && <StockDialog row={editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); void load(); }} />}
      {issuing && <StockIssueDialog row={issuing} onClose={() => setIssuing(null)} onDone={() => { setIssuing(null); void load(); }} />}
      {detail !== null && <EInvoiceDetail id={detail} onClose={() => setDetail(null)} />}
    </div>
  );
}

/** Lập / sửa phiếu: ký hiệu đúng loại phiếu + thông tin vận chuyển (điền sẵn từ danh mục kho / đại lý). */
function StockDialog({ row, onClose, onSaved }: { row: Row; onClose: () => void; onSaved: () => void }) {
  const [d, setD] = useState<Defaults | null>(null);
  const [t, setT] = useState<Transport | null>(null);
  const [seriesId, setSeriesId] = useState<number | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<Defaults>('/einvoices/stock/defaults', { voucherId: row.voucher_id }).then((x) => {
      setD(x);
      setT(x.transport);
      setSeriesId((x.series.find((s) => row.serial && s.code === `${row.template_code}${row.serial}`) ?? x.series[0])?.id ?? null);
    }, (e) => setErr(errorText(e)));
  }, [row]);
  const set = (p: Partial<Transport>) => setT((x) => (x ? { ...x, ...p } : x));
  async function save() {
    setBusy(true);
    setErr('');
    try {
      await post('/einvoices/stock/prepare', { voucher_id: row.voucher_id, series_id: seriesId, transport: t });
      toast('Đã lập phiếu xuất kho điện tử (bản nháp).');
      onSaved();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  const txt = (k: keyof Transport, label: string, opts: { req?: boolean; span?: string; max?: number } = {}) => (
    <label className={'fld ' + (opts.span ?? '')}><span>{label}{opts.req && <i className="req"> *</i>}</span>
      <input className="inp" maxLength={opts.max} value={(t?.[k] as string | null) ?? ''} data-testid={`pxk-${k}`}
        onChange={(e) => set({ [k]: e.target.value || null } as Partial<Transport>)} /></label>
  );
  const agency = !!d?.agency;
  return (
    <Dialog title={d ? `${d.title} (${d.form}) — phiếu chuyển kho ${d.voucher_no}` : 'Phiếu xuất kho điện tử'} onClose={onClose} width={860}
      footer={<>{err ? <div className="form-error grow" style={{ whiteSpace: 'pre-line' }}>{err}</div> : <span className="muted small grow">Lưu là lập bản nháp XML; kiểm tra đủ thông tin theo mẫu trước khi lưu.</span>}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy || !t} onClick={save} data-testid="pxk-save"><FileCode2 size={14} /> Lập phiếu</button></>}>
      {d && t && <>
        <div className="check-strip ok" data-testid="pxk-kind">
          {d.from_warehouse} → {d.to_warehouse} · {d.lines} dòng hàng · giá vốn {fmtMoney(d.total_cost)} ·
          {agency ? ' kho nhận là kho hàng gửi bán đại lý (TK 157) → phiếu xuất kho hàng gửi bán đại lý.' : ' phiếu xuất kho kiêm vận chuyển nội bộ.'}
        </div>
        {d.series.length === 0 && <p className="einv-warn"><AlertTriangle size={14} /> Chưa khai ký hiệu mẫu số 6 chữ {agency ? 'B' : 'N'} (VD: K{String(new Date().getFullYear()).slice(2)}{agency ? 'B' : 'N'}AA) ở Hoá đơn › Mẫu số, ký hiệu hoá đơn.</p>}
        <div className="form-grid" style={{ marginTop: 8 }}>
          <label className="fld"><span>Mẫu số, ký hiệu</span>
            <select className="inp" value={seriesId ?? ''} onChange={(e) => setSeriesId(e.target.value ? Number(e.target.value) : null)} data-testid="pxk-series">
              {d.series.map((s) => <option key={s.id} value={s.id}>{s.code}</option>)}
            </select></label>
          {agency ? <>
            {txt('contract_no', 'Hợp đồng kinh tế số', { req: true, max: 255 })}
            <label className="fld"><span>Ngày hợp đồng<i className="req"> *</i></span><DateInput value={t.contract_date?.slice(0, 10) ?? null} onChange={(v) => set({ contract_date: v })} /></label>
          </> : txt('order_ref', 'Lệnh điều động nội bộ (số, nội dung)', { req: true, span: 'span2', max: 255 })}
          {txt('from_address', 'Địa chỉ kho xuất hàng', { req: true, span: 'span2', max: 400 })}
          {txt('shipper', 'Họ tên người xuất hàng', { max: 100 })}
          {txt('carrier', 'Tên người vận chuyển', { req: agency, max: 100 })}
          {txt('vehicle', 'Phương tiện vận chuyển', { req: true, max: 50 })}
          {txt('transport_contract', 'Hợp đồng vận chuyển số', { max: agency ? 50 : 255 })}
          {txt('receiver_name', agency ? 'Đại lý nhận hàng' : 'Tên người nhận hàng', { req: agency, span: 'span2', max: 400 })}
          {txt('receiver_tax_code', 'Mã số thuế người nhận', { req: agency, max: 14 })}
          {txt('to_address', 'Địa chỉ kho nhận hàng', { req: true, span: 'span2', max: 400 })}
          {txt('receiver_contact', 'Họ tên người nhận hàng', { max: 100 })}
        </div>
        {!agency && (
          <label className="fld-check" style={{ marginTop: 6 }}><input type="checkbox" checked={t.show_price} onChange={(e) => set({ show_price: e.target.checked })} data-testid="pxk-show-price" />
            Ghi đơn giá, thành tiền (giá vốn xuất kho) trên phiếu</label>
        )}
        <p className="muted small" style={{ marginTop: 6 }}>
          {agency ? 'Phiếu gửi bán đại lý ghi đơn giá, thành tiền theo giá vốn xuất kho của phiếu chuyển kho (tính giá xuất kho trước khi lập). '
            : 'Phiếu kiêm vận chuyển nội bộ không thể hiện thuế, tổng tiền thanh toán; đơn giá, thành tiền ghi nếu có. '}
          Sửa hàng hoá, số lượng ở phiếu chuyển kho rồi lập lại phiếu.
        </p>
      </>}
    </Dialog>
  );
}

function StockIssueDialog({ row, onClose, onDone }: { row: Row; onClose: () => void; onDone: () => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const id = row.pending_replace_id ?? row.id;
  const pending = row.pending && row.status === 'error';
  async function submit() {
    if (!id) return setErr('Lập phiếu trước khi phát hành.');
    if (!date) return setErr('Chọn ngày lập phiếu.');
    setBusy(true);
    setErr('');
    try {
      const r = await post<{ invoice_no: number | null }>(`/einvoices/${id}/issue`, pending ? {} : { issue_date: date });
      toast(`Đã phát hành phiếu xuất kho${r.invoice_no ? ' số ' + r.invoice_no : ''} cho ${row.voucher_no}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={row.pending_replace_id ? 'Phát hành phiếu xuất kho thay thế' : 'Phát hành phiếu xuất kho điện tử'} onClose={onClose} width={520}
      footer={<>{err ? <div className="form-error grow" style={{ whiteSpace: 'pre-line' }}>{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={submit} data-testid="pxk-issue-ok"><Send size={14} /> Phát hành</button></>}>
      <div className="einv-confirm">
        <p>Phiếu chuyển kho <b>{row.voucher_no}</b> ngày {fmtDate(row.voucher_date)}: {row.from_warehouse} → {row.to_warehouse}.</p>
        {row.pending_replace_id && <p>Thay thế cho phiếu <b>{row.template_code}{row.serial} số {row.invoice_no}</b> — phát hành xong, phiếu này hết hiệu lực.</p>}
        {!pending && <label className="fld">Ngày lập phiếu <DateInput value={date} onChange={setDate} /></label>}
        <p className="muted small">Phiếu xuất kho lập khi xuất hàng vận chuyển. Ngày lập không sau hôm nay, không trước phiếu đã cấp số gần nhất của ký hiệu.</p>
      </div>
    </Dialog>
  );
}

