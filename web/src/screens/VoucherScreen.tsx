import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { BookCheck, BookX, Copy, Pencil, Plus, Printer, RefreshCw, Trash2 } from 'lucide-react';
import { DataGrid, gridParams, type Column, type GridPageResult, type GridQuery } from '../components/DataGrid';
import { AttachmentsDialog, FileCountCell } from '../components/Attachments';
import { DateInput } from '../components/inputs';
import { confirmDialog, toast } from '../components/ui';
import { del, errorText, get, post } from '../lib/api';
import { fmtMoney, isoYearStart, VOUCHER_STATUS } from '../lib/format';
import { can } from '../lib/session';
import { takeDrill } from '../lib/drill';
import { VoucherEditor } from './VoucherEditor';
import { printVoucher } from './printVoucher';
import { promptFxBookRecalc } from './system/FxBookRecalcDialog';
import { VOUCHER_TYPES, type VoucherDetail, type VoucherLine, type VoucherType } from './voucherTypes';

type Row = {
  id: number; voucher_type: VoucherType; voucher_no: string; voucher_date: string; posting_date: string;
  partner_code: string | null; partner_name: string | null; contact_person: string | null; description: string | null;
  currency: string; exchange_rate: number; header_account: string | null; bank_code: string | null;
  total_amount: number; total_amount_vnd: number; status: 'draft' | 'posted'; created_by_name: string | null; file_count: number;
};

export const SCREEN_OF: Record<VoucherType, string> = {
  PT: 'cash/receipts', PC: 'cash/payments', BC: 'cash/bank-credit', BN: 'cash/bank-debit', PK: 'gl/journal-vouchers',
};

export function VoucherScreen({ type }: { type: VoucherType }) {
  const def = VOUCHER_TYPES[type];
  // Lập từ màn khác (vd thu tiền theo hoá đơn bán): mở sẵn form với dữ liệu điền trước.
  // open: mở sẵn form sửa chứng từ đó (vd từ màn Phê duyệt chứng từ).
  const [drill] = useState(() => takeDrill<{ prefill?: VoucherDetail; open?: number }>(SCREEN_OF[type]));
  const year = new Date().getFullYear();
  const [from, setFrom] = useState<string | null>(isoYearStart());
  const [to, setTo] = useState<string | null>(`${year}-12-31`);
  const [status, setStatus] = useState('');
  const [sel, setSel] = useState<Row | null>(null);
  const [filesOf, setFilesOf] = useState<Row | null>(null);
  const [detail, setDetail] = useState<VoucherDetail | null>(null);
  const [editor, setEditor] = useState<{ id: number | null; copyFrom?: VoucherDetail } | null>(
    drill?.prefill ? { id: null, copyFrom: drill.prefill } : drill?.open ? { id: drill.open } : null,
  );

  const canEdit = can('voucher.edit');
  const canPost = can('voucher.post');

  // Danh sách lấy từng trang ở máy chủ (một loại chứng từ cả năm có thể vài chục nghìn dòng). want = chứng từ cần chọn (vừa lưu / mở từ màn khác).
  const want = useRef<number | undefined>(drill?.open);
  const [ver, setVer] = useState({ v: 0, reset: 0 });
  const loadPage = useCallback(async (g: GridQuery): Promise<GridPageResult<Row>> => {
    const r = await get<GridPageResult<Row>>('/vouchers', { type, from, to, status: status || null, focus: want.current, ...gridParams(g) });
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

  const reload = () => load();

  useEffect(() => {
    if (!sel) {
      setDetail(null);
      return;
    }
    let alive = true;
    get<VoucherDetail>(`/vouchers/${sel.id}`).then((d) => alive && setDetail(d), (e) => toast(errorText(e), 'error'));
    return () => {
      alive = false;
    };
  }, [sel]);

  async function remove(r: Row) {
    if (!(await confirmDialog(<>Xoá chứng từ <b>{r.voucher_no}</b> ngày {r.voucher_date.split('-').reverse().join('/')}?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/vouchers/${r.id}`);
      toast('Đã xoá chứng từ.');
      setSel(null);
      reload();
      promptFxBookRecalc(r.currency);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function setPosted(r: Row, postIt: boolean) {
    try {
      await post(`/vouchers/${r.id}/${postIt ? 'post' : 'unpost'}`);
      toast(postIt ? 'Đã ghi sổ.' : 'Đã bỏ ghi sổ.');
      reload();
      promptFxBookRecalc(r.currency);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function copy(r: Row) {
    try {
      const d = await get<VoucherDetail>(`/vouchers/${r.id}`);
      setEditor({ id: null, copyFrom: d });
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function print(r: Row, opts?: { bilingual?: boolean; copies?: number }) {
    try {
      printVoucher(r.id, opts);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Row>[]>(() => {
    const cols: Column<Row>[] = [
      { key: 'voucher_date', title: 'Ngày', type: 'date', width: 96 },
      { key: 'voucher_no', title: 'Số chứng từ', width: 120, render: (r) => <span className="link">{r.voucher_no}</span> },
      { key: 'partner_code', title: 'Mã đối tượng', width: 110 },
      { key: 'partner_name', title: 'Tên đối tượng', width: 240 },
    ];
    if (def.personLabel) cols.push({ key: 'contact_person', title: def.personLabel, width: 150 });
    cols.push({ key: 'description', title: def.reasonLabel, width: 280 });
    cols.push({ key: 'total_amount_vnd', title: 'Số tiền', type: 'money', width: 130, total: true });
    cols.push({ key: 'currency', title: 'Loại tiền', width: 72, align: 'center' });
    if (def.bank) cols.push({ key: 'bank_code', title: 'Ngân hàng', width: 90 });
    else if (def.side !== 'none') cols.push({ key: 'header_account', title: 'TK tiền', width: 76, align: 'center' });
    cols.push({
      key: 'status', title: 'Trạng thái', width: 100, align: 'center',
      value: (r) => VOUCHER_STATUS[r.status],
      render: (r) => <span className={'badge ' + (r.status === 'posted' ? 'badge-ok' : 'badge-warn')}>{VOUCHER_STATUS[r.status]}</span>,
    });
    cols.push({ key: 'created_by_name', title: 'Người lập', width: 100 });
    cols.push({ key: 'file_count', title: 'Tệp', width: 56, align: 'center', render: (r) => <FileCountCell count={r.file_count} onOpen={() => setFilesOf(r)} /> });
    return cols;
  }, [def]);

  const lineColumns = useMemo<Column<VoucherLine>[]>(() => {
    const isForeign = detail && detail.header.currency !== 'VND';
    const cols: Column<VoucherLine>[] = [
      { key: 'debit_account', title: 'TK Nợ', width: 80, align: 'center' },
      { key: 'credit_account', title: 'TK Có', width: 80, align: 'center' },
      {
        key: 'acc_name', title: 'Tên tài khoản', width: 260,
        value: (l) => (def.side === 'debit' ? l.credit_account_name : def.side === 'credit' ? l.debit_account_name : `${l.debit_account_name} / ${l.credit_account_name}`),
      },
    ];
    if (isForeign) cols.push({ key: 'amount', title: `Nguyên tệ (${detail!.header.currency})`, type: 'money', decimals: 2, width: 130, total: true });
    cols.push({ key: 'amount_vnd', title: 'Số tiền (VND)', type: 'money', width: 130, total: true });
    cols.push({ key: 'description', title: 'Diễn giải', width: 280 });
    cols.push({ key: 'partner_code', title: 'Mã đối tượng', width: 110 });
    cols.push({ key: 'job_code', title: 'Vụ việc', width: 90 });
    if (detail?.lines.some((l) => l.loan_id)) cols.push({ key: 'loan_code', title: 'Khế ước', width: 100 });
    return cols;
  }, [detail, def]);

  const toolbarRowMenu = (r: Row) => [
    { label: 'Sửa', icon: <Pencil size={14} />, onClick: () => setEditor({ id: r.id }), disabled: !canEdit },
    { label: 'Sao chép', icon: <Copy size={14} />, onClick: () => copy(r), disabled: !canEdit },
    { label: 'Xoá', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !canEdit, danger: true },
    r.status === 'posted'
      ? { label: 'Bỏ ghi sổ', icon: <BookX size={14} />, onClick: () => setPosted(r, false), disabled: !canPost }
      : { label: 'Ghi sổ', icon: <BookCheck size={14} />, onClick: () => setPosted(r, true), disabled: !canPost },
    { label: 'In chứng từ', icon: <Printer size={14} />, onClick: () => print(r) },
    { label: 'In song ngữ (Việt – Anh)', icon: <Printer size={14} />, onClick: () => print(r, { bilingual: true }) },
    { label: 'In 2 liên', icon: <Printer size={14} />, onClick: () => print(r, { copies: 2 }) },
  ];

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditor({ id: null })}>
          <Plus size={15} /> Mới
        </button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && setEditor({ id: sel.id })}>
          <Pencil size={15} /> Sửa
        </button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && remove(sel)}>
          <Trash2 size={15} /> Xoá
        </button>
        <button className="btn" disabled={!sel || !canEdit} onClick={() => sel && copy(sel)}>
          <Copy size={15} /> Sao chép
        </button>
        {sel?.status === 'posted' ? (
          <button className="btn" disabled={!canPost} onClick={() => sel && setPosted(sel, false)}>
            <BookX size={15} /> Bỏ ghi sổ
          </button>
        ) : (
          <button className="btn" disabled={!sel || !canPost} onClick={() => sel && setPosted(sel, true)}>
            <BookCheck size={15} /> Ghi sổ
          </button>
        )}
        <button className="btn" disabled={!sel} onClick={() => sel && print(sel)}>
          <Printer size={15} /> In
        </button>
        <span className="toolbar-sep" />
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Trạng thái">
          <option value="">Mọi trạng thái</option>
          <option value="posted">Đã ghi sổ</option>
          <option value="draft">Nháp</option>
        </select>
        <button className="icon-btn" onClick={reload} title="Làm tươi">
          <RefreshCw size={16} />
        </button>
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
          rowMenu={toolbarRowMenu}
          rowClass={(r) => (r.status === 'draft' ? 'row-draft' : undefined)}
          storageKey={'voucher.' + type}
          exportName={def.title}
          emptyText={`Chưa có ${def.title.toLowerCase()} trong khoảng ngày đã chọn`}
        />
      </div>

      <div className="split-bottom">
        <div className="panel-title">
          Chi tiết hạch toán
          {detail && (
            <span className="muted">
              {' '}— {detail.header.voucher_no}
              {detail.header.currency !== 'VND' && ` · ${detail.header.currency} tỷ giá ${fmtMoney(detail.header.exchange_rate, 2)}`}
              {detail.header.posted_by_name && ` · ghi sổ bởi ${detail.header.posted_by_name}`}
            </span>
          )}
        </div>
        <DataGrid
          rows={detail?.lines ?? []}
          columns={lineColumns}
          rowKey={(l) => l.id ?? 0}
          storageKey={'voucher-lines.' + type}
          exportName={`${def.title} - chi tiết`}
          defaultPageSize={25}
          emptyText={sel ? 'Đang tải…' : 'Chọn một chứng từ ở trên để xem chi tiết'}
        />
      </div>

      {filesOf && (
        <AttachmentsDialog voucherId={filesOf.id} title={filesOf.voucher_no} onClose={() => setFilesOf(null)} onChanged={() => load(filesOf.id)} />
      )}

      {editor && (
        <VoucherEditor
          type={type}
          id={editor.id}
          copyFrom={editor.copyFrom}
          onClose={() => setEditor(null)}
          onSaved={(id) => load(id)}
        />
      )}
    </div>
  );
}
