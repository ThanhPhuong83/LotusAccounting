import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Banknote, BookCheck, BookX, Copy, FileCheck2, Landmark, Lock, Pencil, Plus, Printer, RefreshCw, ShieldCheck, Trash2, Unlock } from 'lucide-react';
import { DataGrid, gridParams, type Column, type GridPageResult, type GridQuery } from '../../components/DataGrid';
import { AttachmentsDialog, FileCountCell } from '../../components/Attachments';
import { DateInput } from '../../components/inputs';
import { confirmDialog, Dialog, toast } from '../../components/ui';
import { del, errorText, get, post } from '../../lib/api';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney, isoYearStart, VOUCHER_STATUS } from '../../lib/format';
import { can } from '../../lib/session';
import { loadCatalog } from '../../lib/catalog';
import { lineFromDelivery, loadPendingDeliveries, waitingPod } from './deliveries';
import { TradeEditor, type TradePrefill } from './TradeEditor';
import { printTrade, printWarranty } from './printTrade';
import { promptFxBookRecalc } from '../system/FxBookRecalcDialog';
import { TRADE_TYPES, type Posting, type TradeDetail, type TradeLine, type TradeType } from './tradeTypes';

type Row = {
  id: number; voucher_type: TradeType; voucher_no: string; voucher_date: string; posting_date: string;
  partner_id: number | null; partner_code: string | null; partner_name: string | null; description: string | null; header_account: string | null;
  invoice_series: string | null; invoice_no: string | null; invoice_date: string | null; due_date: string | null; order_no: string | null; order_id?: number | null;
  is_delivery?: boolean;
  total_goods: number; total_discount: number; total_vat: number; total_cost: number; total_amount_vnd: number;
  currency: string; exchange_rate: number; total_amount: number;
  status: 'draft' | 'posted'; created_by_name: string | null; warehouses: string | null; file_count: number;
  /** Hoá đơn mua lệch đơn mua, chưa gỡ chặn. */
  payment_blocked?: boolean;
};

type Drill = { select?: number; prefill?: TradePrefill };

/** allowance: màn Giảm giá hàng mua — chứng từ chi phí mua đánh dấu giảm giá (lọc + lập mới đã tích sẵn). */
/** delivery: màn Phiếu giao hàng — phiếu xuất kho đánh dấu giao hàng (141), lọc + lập mới đã đánh dấu, lập hoá đơn từ phiếu đang chọn. */
export function TradeScreen({ type, allowance = false, delivery = false }: { type: TradeType; allowance?: boolean; delivery?: boolean }) {
  const def = TRADE_TYPES[type];
  const screenKey = delivery ? 'sales/deliveries' : allowance ? 'sales/allowances' : def.screen;
  const [drill] = useState(() => takeDrill<Drill>(screenKey));
  // Hàng bán trả lại và Giảm giá hàng bán cùng loại TL: mở chứng từ từ màn khác (luôn tới màn trả lại) thì chuyển sang đúng màn của chứng từ.
  useEffect(() => {
    if (type !== 'TL' || !drill?.select) return;
    get<TradeDetail>(`/trade-vouchers/${drill.select}`).then((d) => {
      if (!!d.header.price_only !== allowance) drillTo(allowance ? 'sales/returns' : 'sales/allowances', { select: drill.select });
    }, () => undefined);
  }, []);
  const year = new Date().getFullYear();
  const [from, setFrom] = useState<string | null>(drill?.select ? `${year - 5}-01-01` : isoYearStart());
  const [to, setTo] = useState<string | null>(`${year}-12-31`);
  const [status, setStatus] = useState('');
  const [sel, setSel] = useState<Row | null>(null);
  const [filesOf, setFilesOf] = useState<Row | null>(null);
  const [detail, setDetail] = useState<TradeDetail | null>(null);
  const [tab, setTab] = useState<'lines' | 'postings'>('lines');
  const [editor, setEditor] = useState<{ id: number | null; copyFrom?: TradeDetail; prefill?: TradePrefill } | null>(
    drill?.prefill ? { id: null, prefill: drill.prefill } : null,
  );

  const canEdit = can('voucher.edit');
  const canPost = can('voucher.post');
  const canRelease = can('payment.release');
  const [releaseOf, setReleaseOf] = useState<{ id: number; no: string; note: string } | null>(null);
  // Chặn thanh toán chỉ có hiệu lực khi hoá đơn đã ghi sổ.
  const blocked = (r: Row | null) => !!r?.payment_blocked && r.status === 'posted';

  // Danh sách lấy từng trang ở máy chủ (hoá đơn bán cả năm có thể vài chục nghìn chứng từ). want = chứng từ cần chọn (vừa lưu / mở từ màn khác).
  const want = useRef<number | undefined>(drill?.select);
  const [ver, setVer] = useState({ v: 0, reset: 0 });
  const loadPage = useCallback(async (g: GridQuery): Promise<GridPageResult<Row>> => {
    const r = await get<GridPageResult<Row>>('/trade-vouchers', { type, from, to, status: status || null, focus: want.current, priceOnly: allowance ? true : type === 'TL' ? false : null, delivery: delivery ? true : null, ...gridParams(g) });
    setSel((s) => r.rows.find((x) => x.id === (want.current ?? s?.id)) ?? r.rows[0] ?? null);
    want.current = undefined;
    return r;
  }, [type, from, to, status]);
  useEffect(() => setVer((x) => ({ v: x.v + 1, reset: x.reset + 1 })), [type, from, to, status]);   // đổi bộ lọc → trang đầu
  /** Tải lại trang đang xem (sau khi sửa / xoá); selectId: chọn chứng từ đó (máy chủ chuyển tới trang có nó). */
  const load = (selectId?: number) => {
    want.current = selectId;
    setVer((x) => ({ v: x.v + 1, reset: x.reset }));
  };
  const remote = useMemo(() => ({ load: loadPage, version: ver.v, reset: ver.reset }), [loadPage, ver]);

  useEffect(() => {
    if (!sel) {
      setDetail(null);
      return;
    }
    let alive = true;
    get<TradeDetail>(`/trade-vouchers/${sel.id}`).then((d) => alive && setDetail(d), (e) => toast(errorText(e), 'error'));
    return () => {
      alive = false;
    };
  }, [sel]);

  async function remove(r: Row) {
    if (!(await confirmDialog(<>Xoá chứng từ <b>{r.voucher_no}</b> ngày {fmtDate(r.voucher_date)}?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/trade-vouchers/${r.id}`);
      toast('Đã xoá chứng từ.');
      setSel(null);
      load();
      promptFxBookRecalc(r.currency);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function setPosted(r: Row, postIt: boolean) {
    try {
      await post(`/trade-vouchers/${r.id}/${postIt ? 'post' : 'unpost'}`);
      toast(postIt ? 'Đã ghi sổ.' : 'Đã bỏ ghi sổ.');
      load();
      promptFxBookRecalc(r.currency);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function withDetail(r: Row, fn: (d: TradeDetail) => void) {
    try {
      fn(await get<TradeDetail>(`/trade-vouchers/${r.id}`));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Phiếu giao hàng → hoá đơn bán: các dòng của phiếu còn chưa lập hoá đơn, giá theo đơn hàng (141). */
  async function invoiceFromDelivery(r: Row) {
    try {
      const [pend, items] = await Promise.all([loadPendingDeliveries(r.partner_id), loadCatalog('items')]);
      const mine = pend.filter((p) => p.voucher_id === r.id);
      if (mine.length === 0) return toast(`Phiếu giao ${r.voucher_no} đã lập hoá đơn đủ.`, 'error');
      const wait = waitingPod(mine);
      if (wait) return toast(wait, 'error');
      const prefill: TradePrefill = {
        head: {
          partner_id: r.partner_id, partner_name: r.partner_name ?? '', description: `Bán hàng theo phiếu giao ${r.voucher_no}`,
          ...(r.order_id ? { order_id: r.order_id, order_no: r.order_no } : {}),
        },
        lines: mine.map((d) => {
          const it = items.find((x) => x.id === d.item_id);
          return lineFromDelivery(d, it ? Number(it.sale_price) || null : null, it?.vat_rate ?? null);
        }),
      };
      drillTo(TRADE_TYPES.HD.screen, { prefill });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function release() {
    if (!releaseOf) return;
    try {
      await post(`/trade-vouchers/${releaseOf.id}/payment-release`, { note: releaseOf.note });
      toast(`Đã gỡ chặn thanh toán ${releaseOf.no}.`);
      setReleaseOf(null);
      load(releaseOf.id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function reblock(id: number, no: string) {
    if (!(await confirmDialog(<>Chặn lại thanh toán hoá đơn <b>{no}</b> (huỷ lần gỡ chặn)?</>, { okText: 'Chặn lại', danger: true }))) return;
    try {
      await post(`/trade-vouchers/${id}/payment-block`);
      toast(`Đã chặn lại thanh toán ${no}.`);
      load(id);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  /** Lập phiếu thu/chi (tiền mặt hoặc ngân hàng) điền sẵn số còn nợ của hoá đơn; hoá đơn ngoại tệ đã thu một phần thì để trống số tiền. */
  async function settle(r: Row, bank: boolean) {
    const receipt = def.side === 'sale';
    const fx = !!r.currency && r.currency !== 'VND';
    let amount: number | null = fx ? Number(r.total_amount) : Number(r.total_amount_vnd);
    if (r.status === 'posted' && r.partner_id) {
      try {
        const o = await get<{ rows: { voucher_id: number | null; amount: number; remaining: number }[] }>('/cash/open-invoices', { kind: receipt ? 'receipt' : 'payment', partnerId: r.partner_id, account: r.header_account });
        const left = o.rows.find((x) => x.voucher_id === r.id);
        if (!left) return toast(`Hoá đơn ${r.invoice_no || r.voucher_no} đã ${receipt ? 'thu' : 'trả'} đủ tiền.`, 'error');
        if (Number(left.remaining) < Number(left.amount)) amount = fx ? null : Number(left.remaining);
      } catch (e) {
        return toast(errorText(e), 'error');
      }
    }
    const target = receipt ? (bank ? 'BC' : 'PT') : bank ? 'BN' : 'PC';
    const screen = { PT: 'cash/receipts', PC: 'cash/payments', BC: 'cash/bank-credit', BN: 'cash/bank-debit' }[target];
    const account = r.header_account ?? (receipt ? '131' : '331');
    const description = `${receipt ? 'Thu tiền' : 'Trả tiền'} hoá đơn ${r.invoice_no || r.voucher_no}`;
    drillTo(screen, {
      prefill: {
        header: {
          voucher_type: target, partner_id: r.partner_id, partner_name: r.partner_name,
          partner_address: detail?.header.id === r.id ? detail.header.partner_address : null,
          contact_person: null, description, currency: r.currency || 'VND', exchange_rate: fx ? null : 1, header_account: bank ? null : fx ? '1112' : '1111', attachments_count: 1,
        },
        lines: [{ debit_account: receipt ? null : account, credit_account: receipt ? account : null, amount, description, partner_id: null, job_id: null }],
      },
    });
  }

  const priced = def.hasPrice;
  const columns = useMemo<Column<Row>[]>(() => {
    const cols: Column<Row>[] = [
      { key: 'voucher_date', title: 'Ngày', type: 'date', width: 92 },
      { key: 'voucher_no', title: 'Số chứng từ', width: 116, render: (r) => <span className="link">{r.voucher_no}</span> },
    ];
    if (def.hasVat) cols.push({ key: 'invoice_no', title: 'Số hoá đơn', width: 100 });
    if (def.side !== 'stock') {
      cols.push({ key: 'partner_code', title: def.side === 'sale' ? 'Mã khách' : 'Mã NCC', width: 90 });
      cols.push({ key: 'partner_name', title: def.side === 'sale' ? 'Tên khách hàng' : 'Tên nhà cung cấp', width: 230 });
    }
    cols.push({ key: 'description', title: 'Diễn giải', width: 240 });
    if (priced) {
      cols.push({ key: 'total_goods', title: 'Tiền hàng', type: 'money', width: 120, total: true });
      if (type !== 'NK') cols.push({ key: 'total_discount', title: 'Chiết khấu', type: 'money', width: 104, total: true });
      if (def.hasVat) cols.push({ key: 'total_vat', title: 'Thuế GTGT', type: 'money', width: 110, total: true });
      cols.push({ key: 'total_amount_vnd', title: def.hasVat ? 'Tổng thanh toán' : 'Giá trị', type: 'money', width: 130, total: true });
      if (def.allowFx) {
        cols.push({ key: 'currency', title: 'Tiền', width: 56, align: 'center' });
        cols.push({
          key: 'total_amount', title: 'Nguyên tệ', width: 110, align: 'right',
          render: (r) => (r.currency && r.currency !== 'VND' ? fmtMoney(Number(r.total_amount), 2) : ''),
        });
      }
    }
    if (def.costVoucher) {
      cols.push({ key: 'total_cost', title: 'Chi phí phân bổ', type: 'money', width: 120, total: true });
      cols.push({ key: 'total_vat', title: 'Thuế GTGT', type: 'money', width: 110, total: true });
      cols.push({ key: 'total_amount_vnd', title: 'Tổng thanh toán', type: 'money', width: 130, total: true });
    } else if (type === 'HD' || type === 'TL' || !priced) cols.push({ key: 'total_cost', title: 'Giá vốn', type: 'money', width: 120, total: true });
    if (def.side !== 'stock') cols.push({ key: 'header_account', title: 'TK', width: 60, align: 'center' });
    else if (def.headerLabel) cols.push({ key: 'header_account', title: 'TK đối ứng', width: 84, align: 'center' });
    cols.push({ key: 'warehouses', title: 'Kho', width: 90 });
    if (type === 'HD' || type === 'MH') cols.push({ key: 'order_no', title: 'Đơn hàng', width: 104 });
    if (type === 'MH') cols.push({
      key: 'payment_blocked', title: 'Thanh toán', width: 96, align: 'center',
      value: (r) => (r.payment_blocked && r.status === 'posted' ? 'Bị chặn' : ''),
      render: (r) => (r.payment_blocked && r.status === 'posted' ? <span className="badge badge-err" title="Lệch đơn mua quá dung sai — xem dưới chi tiết">Bị chặn</span> : null),
    });
    cols.push({
      key: 'status', title: 'Trạng thái', width: 96, align: 'center',
      value: (r) => VOUCHER_STATUS[r.status],
      render: (r) => <span className={'badge ' + (r.status === 'posted' ? 'badge-ok' : 'badge-warn')}>{VOUCHER_STATUS[r.status]}</span>,
    });
    cols.push({ key: 'created_by_name', title: 'Người lập', width: 96 });
    cols.push({ key: 'file_count', title: 'Tệp', width: 56, align: 'center', render: (r) => <FileCountCell count={r.file_count} onOpen={() => setFilesOf(r)} /> });
    return cols;
  }, [def, type, priced]);

  const lineCur = detail?.header.currency && detail.header.currency !== 'VND' ? detail.header.currency : null;
  const lineColumns = useMemo<Column<TradeLine>[]>(() => {
    const dec = lineCur ? 2 : 0;
    const cols: Column<TradeLine>[] = [
      { key: 'item_code', title: 'Mã hàng', width: 96 },
      { key: 'item_name', title: 'Tên hàng', width: 240 },
      { key: 'unit', title: 'ĐVT', width: 60 },
      { key: 'warehouse_code', title: def.move === 'transfer' ? 'Kho xuất' : 'Kho', width: 72 },
    ];
    if (def.move === 'transfer') cols.push({ key: 'to_warehouse_code', title: 'Kho nhận', width: 72 });
    cols.push({ key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 90, total: true });
    if (priced) {
      const cur = lineCur ? ` (${lineCur})` : '';
      cols.push({ key: 'unit_price', title: 'Đơn giá' + cur, type: 'money', decimals: 2, width: 110 });
      cols.push({ key: 'amount', title: 'Thành tiền' + cur, type: 'money', decimals: dec, width: 120, total: true });
      if (type !== 'NK') cols.push({ key: 'discount_amount', title: 'Chiết khấu', type: 'money', decimals: dec, width: 104, total: true });
      if (def.hasVat) {
        cols.push({ key: 'vat_rate', title: 'Thuế suất', width: 76, align: 'center', value: (l) => (l.vat_rate === null ? 'KCT' : `${Number(l.vat_rate)}%`) });
        cols.push({ key: 'vat_amount', title: 'Tiền thuế', type: 'money', decimals: dec, width: 110, total: true });
      }
      if (lineCur) {
        cols.push({ key: 'net_vnd', title: 'Tiền hàng VND', type: 'money', width: 120, total: true });
        if (def.hasVat) cols.push({ key: 'vat_vnd', title: 'Thuế VND', type: 'money', width: 104, total: true });
      }
      if (type === 'MH') cols.push({ key: 'extra_cost', title: 'CP mua phân bổ', type: 'money', width: 116, total: true });
    }
    if (type !== 'MH' && type !== 'TM' && type !== 'NK') {
      cols.push({ key: 'unit_cost', title: 'Giá vốn ĐV', type: 'money', decimals: 2, width: 110 });
      cols.push({ key: 'cost_amount', title: 'Tiền vốn', type: 'money', width: 120, total: true });
    }
    if (def.side !== 'stock') cols.push({ key: 'account', title: def.side === 'sale' ? 'TK DT' : 'TK Nợ', width: 66, align: 'center' });
    cols.push({ key: 'description', title: 'Diễn giải', width: 200 });
    cols.push({ key: 'job_code', title: 'Vụ việc', width: 80 });
    return cols;
  }, [def, type, priced, lineCur]);

  const postingColumns = useMemo<Column<Posting>[]>(() => [
    { key: 'debit_account', title: 'TK Nợ', width: 80, align: 'center' },
    { key: 'credit_account', title: 'TK Có', width: 80, align: 'center' },
    { key: 'names', title: 'Tên tài khoản', width: 360, value: (p) => `${p.debit_account_name ?? ''} / ${p.credit_account_name ?? ''}` },
    { key: 'amount', title: 'Số tiền', type: 'money', width: 130, total: true },
    { key: 'description', title: 'Diễn giải', width: 220 },
    { key: 'partner_code', title: 'Đối tượng', width: 100 },
    { key: 'job_code', title: 'Vụ việc', width: 80 },
  ], []);

  // Giấy bảo hành: hoá đơn bán (không phải giảm giá) và phiếu giao hàng.
  const warrantable = (type === 'HD' && !allowance) || delivery;
  const rowMenu = (r: Row) => [
    { label: 'Sửa', icon: <Pencil size={14} />, onClick: () => setEditor({ id: r.id }), disabled: !canEdit },
    { label: 'Sao chép', icon: <Copy size={14} />, onClick: () => withDetail(r, (d) => setEditor({ id: null, copyFrom: d })), disabled: !canEdit },
    { label: 'Xoá', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canEdit, danger: true },
    r.status === 'posted'
      ? { label: 'Bỏ ghi sổ', icon: <BookX size={14} />, onClick: () => setPosted(r, false), disabled: !canPost }
      : { label: 'Ghi sổ', icon: <BookCheck size={14} />, onClick: () => setPosted(r, true), disabled: !canPost },
    { label: 'In chứng từ', icon: <Printer size={14} />, onClick: () => printTrade(r.id) },
    ...(warrantable ? [{ label: 'In giấy bảo hành', icon: <ShieldCheck size={14} />, onClick: () => printWarranty(r.id, r.voucher_no) }] : []),
    // Giảm giá hàng mua (CP chỉ giá) làm giảm số phải trả — không lập phiếu chi / uỷ nhiệm chi từ đây.
    ...(type === 'HD' || type === 'MH' || (type === 'CP' && !allowance)
      ? [
          { label: type === 'HD' ? 'Lập phiếu thu tiền mặt' : 'Lập phiếu chi tiền mặt', icon: <Banknote size={14} />, onClick: () => settle(r, false), disabled: !canEdit || blocked(r) },
          { label: type === 'HD' ? 'Lập giấy báo có' : 'Lập giấy báo nợ (uỷ nhiệm chi)', icon: <Landmark size={14} />, onClick: () => settle(r, true), disabled: !canEdit || blocked(r) },
        ]
      : []),
  ];

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditor(allowance ? { id: null, prefill: { head: { price_only: true }, lines: [] } }
          : delivery ? { id: null, prefill: { head: { delivery: true, header_account: '157', description: 'Giao hàng cho khách' }, lines: [] } } : { id: null })}><Plus size={15} /> Mới</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditor({ id: sel.id })}><Pencil size={15} /> Sửa</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}><Trash2 size={15} /> Xoá</button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && withDetail(sel, (d) => setEditor({ id: null, copyFrom: d }))}><Copy size={15} /> Sao chép</button>
        {sel?.status === 'posted' ? (
          <button className="btn" disabled={!canPost} onClick={() => sel && setPosted(sel, false)}><BookX size={15} /> Bỏ ghi sổ</button>
        ) : (
          <button className="btn" disabled={!sel || !canPost} onClick={() => sel && setPosted(sel, true)}><BookCheck size={15} /> Ghi sổ</button>
        )}
        <button className="btn" disabled={!sel} onClick={() => sel && printTrade(sel.id)}><Printer size={15} /> In</button>
        {warrantable && (
          <button className="btn" disabled={!sel} onClick={() => sel && printWarranty(sel.id, sel.voucher_no)} aria-label="In giấy bảo hành"
            title="In giấy bảo hành giao khách: serial, thời hạn, ngày bảo hành đến của hàng trên chứng từ"><ShieldCheck size={15} /></button>
        )}
        {delivery && (
          <button className="btn" disabled={!sel || !canEdit || sel.status !== 'posted'} onClick={() => sel && invoiceFromDelivery(sel)}
            title="Lập hoá đơn bán cho phần hàng của phiếu giao này chưa xuất hoá đơn"><FileCheck2 size={15} /> Lập hoá đơn</button>
        )}
        {(type === 'HD' || type === 'MH' || (type === 'CP' && !allowance)) && (
          <button className="btn" disabled={!sel || !canEdit || sel.header_account?.startsWith('11') || blocked(sel)} onClick={() => sel && settle(sel, false)}
            title={sel?.header_account?.startsWith('11') ? 'Hoá đơn đã thu/chi tiền ngay' : blocked(sel) ? 'Hoá đơn bị chặn thanh toán vì lệch đơn mua' : undefined}>
            <Banknote size={15} /> {type === 'HD' ? 'Thu tiền' : 'Trả tiền'}
          </button>
        )}
        <span className="toolbar-sep" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Trạng thái">
          <option value="">Mọi trạng thái</option>
          <option value="posted">Đã ghi sổ</option>
          <option value="draft">Nháp</option>
        </select>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>

      <div className="split-top">
        <DataGrid
          rows={[]}
          remote={remote}
          columns={columns}
          rowKey={(r) => r.id}
          selectedKey={sel?.id}
          onSelect={setSel}
          onOpen={(r) => canEdit && setEditor({ id: r.id })}
          rowMenu={rowMenu}
          rowClass={(r) => (r.status === 'draft' ? 'row-draft' : undefined)}
          storageKey={'trade.' + type}
          exportName={def.title}
          emptyText={`Chưa có ${def.title.toLowerCase()} trong khoảng ngày đã chọn`}
        />
      </div>

      <div className="split-bottom">
        <div className="panel-title panel-tabs">
          <button className={'tab' + (tab === 'lines' ? ' on' : '')} onClick={() => setTab('lines')}>Dòng hàng</button>
          <button className={'tab' + (tab === 'postings' ? ' on' : '')} onClick={() => setTab('postings')}>
            Bút toán {detail ? `(${detail.postings.length})` : ''}
          </button>
          {detail && (
            <span className="muted">
              {' '}— {detail.header.voucher_no}
              {detail.header.posted_by_name && ` · ghi sổ bởi ${detail.header.posted_by_name}`}
              {detail.header.status === 'draft' && ' · nháp: bút toán dự kiến, chưa vào sổ và kho'}
            </span>
          )}
          {detail && def.side !== 'stock' && <span className="muted panel-right">Tổng thanh toán: <b>{fmtMoney(detail.header.total_amount_vnd)}</b></span>}
        </div>
        {type === 'MH' && detail?.header.match_issues && (
          <div className={'form-error match-issues' + (detail.header.payment_released_at ? ' released' : '')} data-testid="match-issues">
            <div className="mi-head">
              <b>{detail.header.payment_released_at
                ? `Lệch đơn mua — đã gỡ chặn thanh toán bởi ${detail.header.payment_released_by_name ?? ''} lúc ${fmtDate(detail.header.payment_released_at)}: ${detail.header.payment_release_note ?? ''}`
                : detail.header.status === 'posted' ? 'Chặn thanh toán — hoá đơn lệch đơn mua quá dung sai:' : 'Lệch đơn mua (ghi sổ thì bị chặn thanh toán):'}</b>
              {canRelease && detail.header.status === 'posted' && (detail.header.payment_released_at
                ? <button className="btn btn-sm" onClick={() => reblock(detail.header.id, detail.header.voucher_no)}><Lock size={13} /> Chặn lại</button>
                : <button className="btn btn-sm" onClick={() => setReleaseOf({ id: detail.header.id, no: detail.header.voucher_no, note: '' })}><Unlock size={13} /> Gỡ chặn thanh toán</button>)}
            </div>
            {detail.header.match_issues.split('\n').map((m, k) => <div key={k}>• {m}</div>)}
          </div>
        )}
        {tab === 'lines' ? (
          <DataGrid
            rows={detail?.lines ?? []}
            columns={lineColumns}
            rowKey={(l) => l.id ?? 0}
            storageKey={'trade-lines.' + type}
            exportName={`${def.title} - dòng hàng`}
            defaultPageSize={25}
            emptyText={sel ? 'Đang tải…' : 'Chọn một chứng từ ở trên để xem chi tiết'}
          />
        ) : (
          <DataGrid
            rows={detail?.postings ?? []}
            columns={postingColumns}
            rowKey={(p) => p.line_no}
            storageKey={'trade-postings'}
            exportName={`${def.title} - bút toán`}
            defaultPageSize={25}
            emptyText={def.move === 'transfer' ? 'Chuyển kho trong cùng TK hàng: không phát sinh bút toán' : 'Không có bút toán'}
          />
        )}
      </div>

      {releaseOf && (
        <Dialog title={`Gỡ chặn thanh toán ${releaseOf.no}`} onClose={() => setReleaseOf(null)} width={520}
          footer={<>
            <button className="btn" onClick={() => setReleaseOf(null)}>Huỷ</button>
            <button className="btn btn-primary" disabled={!releaseOf.note.trim()} onClick={release}><Unlock size={14} /> Gỡ chặn</button>
          </>}>
          <label className="fld"><span>Lý do chấp nhận chênh lệch (vd nhà cung cấp tăng giá đã thoả thuận, giao dư đã nhận)</span>
            <textarea className="inp" rows={3} autoFocus value={releaseOf.note} onChange={(e) => setReleaseOf({ ...releaseOf, note: e.target.value })} /></label>
          <p className="muted small">Gỡ chặn được ghi người, thời điểm, lý do vào nhật ký. Sửa hoá đơn làm thay đổi chênh lệch thì phải gỡ chặn lại.</p>
        </Dialog>
      )}

      {filesOf && (
        <AttachmentsDialog voucherId={filesOf.id} title={filesOf.voucher_no} onClose={() => setFilesOf(null)} onChanged={() => load(filesOf.id)} />
      )}

      {editor && (
        <TradeEditor
          type={type}
          id={editor.id}
          copyFrom={editor.copyFrom}
          prefill={editor.prefill}
          onClose={() => setEditor(null)}
          onSaved={(id) => load(id)}
        />
      )}
    </div>
  );
}
