import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { CheckCircle2, Clock, Download, ShieldCheck, Upload, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { download, errorText, get, upload } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from './CashScreens';
import { ImportHistoryButton } from '../../components/ImportHistory';
import { TradeImportParked } from './TradeImportParked';

// ================================================================ Nhập chứng từ thu, chi, báo có, báo nợ, phiếu kế toán từ Excel

type Item = {
  rows: string; type: string; voucher_no: string | null; date: string | null; partner: string | null; description: string | null; lines: number;
  amount: number; action: 'create' | 'error' | 'wait'; message: string | null; voucher_id: number | null;
  /** Nhập hoá đơn: chứng từ ngoại tệ (trống = VND). */
  currency?: string | null; rate?: number | null; amount_fc?: number | null;
};
type Result = {
  applied: boolean; posted: boolean; rows: number; vouchers: number; errors: number; warnings: number; amount: number;
  /** Chứng từ cần duyệt: lưu nháp và tự gửi duyệt, chưa ghi sổ. */
  pending?: number;
  /** Nhập hoá đơn: chứng từ có mã hàng chưa khai — lưu ở Chờ mã hàng, chưa lập. */
  waiting?: number;
  by_type: { type: string; count: number; amount: number }[]; items: Item[];
};
type Col = { title: string; required: boolean; hint: string | null };

const CASH_TYPES: Record<string, string> = { PT: 'Phiếu thu', PC: 'Phiếu chi', BC: 'Giấy báo có', BN: 'Giấy báo nợ', PK: 'Phiếu kế toán' };
const TRADE_TYPES: Record<string, string> = {
  HD: 'Hoá đơn bán hàng', MH: 'Hoá đơn mua hàng', TL: 'Hàng bán bị trả lại', TM: 'Trả lại hàng mua', NK: 'Phiếu nhập kho', XK: 'Phiếu xuất kho', CK: 'Phiếu chuyển kho',
};

type Props = {
  endpoint: string; templateFile: string; typeNames: Record<string, string>; storageKey: string; exportName: string;
  intro: (required: string) => ReactNode;
  /** Nút chuyển thẻ đặt đầu thanh công cụ; báo khi vừa nhập xong. */
  lead?: ReactNode; onApplied?: (waiting: number) => void;
};

/** Nhập chứng từ hàng loạt từ Excel: tải mẫu → chọn tệp → Kiểm tra (chạy thật rồi huỷ) → Nhập (chỉ khi không lỗi). */
function ExcelDocImport({ endpoint, templateFile, typeNames: TYPE_NAME, storageKey, exportName, intro, lead, onApplied }: Props) {
  const [file, setFile] = useState<File | null>(null);
  const [post, setPost] = useState(true);
  const [result, setResult] = useState<Result | null>(null);
  const [busy, setBusy] = useState(false);
  const [cols, setCols] = useState<Col[]>([]);
  const canEdit = can('voucher.edit');
  const canPost = can('voucher.post');

  useEffect(() => { get<Col[]>(`${endpoint}/columns`).then(setCols, () => undefined); }, [endpoint]);

  async function run(apply: boolean) {
    if (!file) return;
    setBusy(true);
    try {
      const r = await upload<Result>(`${endpoint}?apply=${apply}&post=${post && canPost}`, file);
      setResult(r);
      if (r.applied) {
        toast(`${r.vouchers || !r.waiting ? `Đã nhập ${r.vouchers} chứng từ${r.pending ? ` (${r.pending} lưu nháp chờ duyệt)` : r.posted ? ' và ghi sổ' : ''}. ` : ''}${r.waiting ? `${r.waiting} chứng từ ở thẻ Chờ mã hàng.` : ''}`.trim());
        onApplied?.(r.waiting ?? 0);
      }
      else if (apply && r.errors > 0) toast(`Có ${r.errors} chứng từ lỗi — chưa ghi chứng từ nào.`, 'error');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  const checked = !!result && !result.applied && result.errors === 0;
  const foreign = (result?.items ?? []).some((i) => i.currency);
  const notes = (result?.items ?? []).filter((i) => i.message).sort((a, b) => (a.action === b.action ? 0 : a.action === 'error' ? -1 : 1));
  const columns = useMemo<Column<Item>[]>(() => [
    { key: 'rows', title: 'Dòng Excel', width: 84, align: 'right' },
    { key: 'type', title: 'Loại', width: 150, value: (r) => TYPE_NAME[r.type] ?? r.type },
    {
      key: 'voucher_no', title: 'Số chứng từ', width: 120,
      render: (r) => (r.voucher_id ? <button type="button" className="link-btn" onClick={() => openVoucher(r.type, r.voucher_id!)}>{r.voucher_no}</button> : r.voucher_no ?? ''),
    },
    { key: 'date', title: 'Ngày', width: 92, value: (r) => fmtDate(r.date) },
    { key: 'partner', title: 'Đối tượng', width: 180 },
    { key: 'description', title: 'Diễn giải', width: 200 },
    { key: 'lines', title: 'Số dòng', width: 72, align: 'right' },
    ...(foreign ? [{
      key: 'amount_fc', title: 'Nguyên tệ', width: 120, align: 'right' as const, value: (r: Item) => r.amount_fc ?? null,
      render: (r: Item) => (r.currency ? `${fmtMoney(r.amount_fc, 2)} ${r.currency}` : ''),
    }, {
      key: 'rate', title: 'Tỷ giá', width: 76, align: 'right' as const, value: (r: Item) => r.rate ?? null, render: (r: Item) => (r.rate ? fmtMoney(r.rate) : ''),
    }] : []),
    { key: 'amount', title: 'Số tiền (VND)', width: 130, align: 'right', value: (r) => r.amount, render: (r) => fmtMoney(r.amount), total: true },
    {
      key: 'action', title: 'Kết quả', width: 100, value: (r) => (r.action === 'error' ? 'Lỗi' : r.action === 'wait' ? 'Chờ mã' : r.message ? 'Lưu ý' : 'Hợp lệ'),
      render: (r) => <span className={'badge ' + (r.action === 'error' ? 'badge-err' : r.message ? 'badge-warn' : 'badge-ok')}>{r.action === 'error' ? 'Lỗi' : r.action === 'wait' ? 'Chờ mã' : r.message ? 'Lưu ý' : result?.applied ? 'Đã nhập' : 'Hợp lệ'}</span>,
    },
    { key: 'message', title: 'Ghi chú', width: 460, cellClass: (r) => (r.action === 'error' ? 'text-err' : r.message ? 'text-warn' : undefined) },
  ], [result?.applied, TYPE_NAME, foreign]);

  return (
    <div className="split">
      <div className="toolbar">
        {lead}
        <button className="btn" onClick={() => download(`${endpoint}/template`, templateFile).catch((e) => toast(errorText(e), 'error'))}>
          <Download size={14} /> Tải tệp mẫu
        </button>
        <ImportHistoryButton source={endpoint.slice(1)} />
        <label className="btn">
          <Upload size={14} /> {file ? file.name : 'Chọn tệp Excel…'}
          <input type="file" accept=".xlsx" hidden onChange={(e) => { setFile(e.target.files?.[0] ?? null); setResult(null); e.target.value = ''; }} />
        </label>
        <label className="tb-field" title={canPost ? '' : 'Bạn không có quyền ghi sổ'}>
          <input type="checkbox" checked={post && canPost} disabled={!canPost} onChange={(e) => { setPost(e.target.checked); setResult(null); }} /> Ghi sổ luôn
        </label>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!file || busy || !canEdit} onClick={() => run(false)}><ShieldCheck size={14} /> Kiểm tra</button>
        <button className="btn btn-primary" disabled={!file || busy || !canEdit || !checked} onClick={() => run(true)}
          title={checked ? '' : 'Bấm Kiểm tra trước; chỉ nhập khi không còn chứng từ lỗi'}>
          <CheckCircle2 size={14} /> {busy ? 'Đang xử lý…' : 'Nhập vào phần mềm'}
        </button>
      </div>
      <div style={{ flexShrink: 0, display: 'flex', flexDirection: 'column', gap: 6 }}>
        {!result && <div className="muted small" style={{ maxWidth: 1100 }}>{intro(cols.filter((c) => c.required).map((c) => c.title).join(', '))}</div>}
        {result && (
          <div className={'check-strip ' + (result.errors ? 'err' : result.warnings || result.waiting ? 'warn' : 'ok')}>
            {result.errors ? <XCircle size={14} /> : <CheckCircle2 size={14} />}
            {result.applied ? 'Đã nhập' : 'Kiểm tra'}: {result.rows} dòng Excel → {result.vouchers} chứng từ hợp lệ, tổng {fmtMoney(result.amount)}
            {result.by_type.length > 0 && ` (${result.by_type.map((t) => `${t.count} ${TYPE_NAME[t.type]?.toLowerCase() ?? t.type}`).join(', ')})`}
            {result.errors > 0 ? ` · ${result.errors} chứng từ lỗi — sửa tệp rồi kiểm tra lại (chưa ghi chứng từ nào)` : ''}
            {result.waiting ? ` · ${result.waiting} chứng từ có mã hàng chưa khai — ${result.applied ? 'đã lưu ở' : 'sẽ lưu ở'} thẻ Chờ mã hàng, chưa lập chứng từ` : ''}
            {result.warnings > 0 ? ` · ${result.warnings} chứng từ có thể trùng — xem phần Lưu ý` : ''}
            {!result.applied && !result.errors ? ' · bấm Nhập vào phần mềm để ghi' : ''}
            {result.pending ? ` · ${result.pending} chứng từ cần duyệt — ${result.applied ? 'đã lưu nháp và gửi duyệt' : 'sẽ lưu nháp và gửi duyệt'}` : ''}
            {result.applied && result.posted && result.vouchers > (result.pending ?? 0) ? ` · ${result.pending ? `${result.vouchers - result.pending} chứng từ ` : ''}đã ghi sổ` : ''}
          </div>
        )}
        {notes.length > 0 && (
          <div className="card" style={{ padding: '6px 10px', maxHeight: 190, overflow: 'auto' }}>
            <div className="muted small" style={{ marginBottom: 4 }}>{result?.errors ? 'Cần sửa trong tệp:' : 'Lưu ý:'}</div>
            {notes.map((n) => (
              <div key={n.rows + n.type + (n.voucher_no ?? '')} className={n.action === 'error' ? 'text-err' : 'text-warn'} style={{ fontSize: 13, lineHeight: 1.6 }}>
                <b>Dòng {n.rows}</b> · {TYPE_NAME[n.type] ?? n.type}{n.voucher_no ? ` ${n.voucher_no}` : ''} — {n.message?.replace(/^Dòng \d+: /, '')}
              </div>
            ))}
          </div>
        )}
      </div>
      <div className="split-fill">
        <DataGrid rows={result?.items ?? []} columns={columns} rowKey={(r) => `${r.rows}-${r.type}-${r.voucher_no}`} storageKey={storageKey} totalsOnTop
          exportName={exportName} emptyText="Tải tệp mẫu, điền chứng từ, chọn tệp rồi bấm Kiểm tra để xem trước" />
      </div>
    </div>
  );
}

export function VoucherImportScreen() {
  return (
    <ExcelDocImport endpoint="/voucher-import" templateFile="Mau_nhap_chung_tu.xlsx" typeNames={CASH_TYPES} storageKey="voucher-import" exportName="Ket qua nhap chung tu"
      intro={(req) => (<>
        Mỗi dòng Excel là một dòng hạch toán. Các dòng cùng loại và cùng <b>Số chứng từ</b> gộp thành một chứng từ nhiều dòng; để trống số thì mỗi dòng là một
        chứng từ, phần mềm tự cấp số. Phiếu thu / báo có: TK Nợ là TK tiền, TK Có là TK đối ứng; phiếu chi / báo nợ ngược lại. Cột bắt buộc: {req || 'Loại chứng từ, Ngày chứng từ, Số tiền'}.
        Bấm <b>Kiểm tra</b> để xem trước — phần mềm chạy đủ các kiểm tra như khi lập tay (TK chi tiết, đối tượng, kỳ khoá sổ…), chỉ nhập khi không còn lỗi.
      </>)} />
  );
}

export function TradeImportScreen() {
  const [tab, setTab] = useState<'file' | 'parked'>('file');
  const [count, setCount] = useState(0);
  const refresh = () => get<{ docs: unknown[] }>('/trade-import/parked').then((r) => setCount(r.docs.length), () => undefined);
  useEffect(() => { if (can('voucher.edit')) void refresh(); }, []);
  const lead = (
    <div className="seg" data-testid="trade-import-tabs">
      <button className={tab === 'file' ? 'on' : ''} onClick={() => setTab('file')}>Nhập từ tệp</button>
      <button className={tab === 'parked' ? 'on' : ''} disabled={!can('voucher.edit')} onClick={() => setTab('parked')}><Clock size={13} /> Chờ mã hàng{count > 0 ? ` (${count})` : ''}</button>
    </div>
  );
  if (tab === 'parked') return <TradeImportParked lead={lead} onCount={setCount} />;
  return (
    <ExcelDocImport lead={lead} onApplied={(n) => { if (n) void refresh(); }} endpoint="/trade-import" templateFile="Mau_nhap_hoa_don_phieu_kho.xlsx" typeNames={TRADE_TYPES} storageKey="trade-import" exportName="Ket qua nhap hoa don"
      intro={(req) => (<>
        Nhập hoá đơn bán, hoá đơn mua, hàng bán bị trả lại, trả lại hàng mua, phiếu nhập / xuất / chuyển kho: mỗi dòng Excel là một dòng hàng; các dòng cùng loại
        và cùng <b>Số chứng từ</b> gộp thành một chứng từ nhiều dòng hàng, để trống số thì mỗi dòng một chứng từ. Mặt hàng, kho, đối tượng ghi theo mã trong danh mục.
        Cột bắt buộc: {req || 'Loại chứng từ, Ngày chứng từ, Mã hàng, Số lượng'}. Hoá đơn ngoại tệ: ghi <b>Loại tiền</b>, đơn giá nguyên tệ (trống tỷ giá = tỷ giá
        trong danh mục). Hàng trả lại: ghi <b>Chứng từ gốc</b> để lấy giá vốn, đơn giá, thuế, đối tượng của hoá đơn gốc. Hàng theo lô tự lấy lô hạn dùng sớm trước, rồi nhập trước
        nếu để trống <b>Lô xuất</b>; bán hàng bỏ qua lô hết hạn, đang thu hồi. Hoá đơn mua có chi phí mua không có hoá đơn riêng (bốc xếp, vận chuyển trả ngay): thêm dòng cùng số chứng từ, bỏ trống mã hàng,
        ghi <b>Chi phí mua (VND)</b> + <b>TK Có chi phí</b> — phân bổ vào giá kho theo giá trị hoặc số lượng. Bấm <b>Kiểm tra</b> — phần mềm tính đủ thuế, giá vốn, tồn kho, lô, hạn mức nợ, quy trình duyệt như khi lập tay; chỉ nhập khi không còn lỗi.
        Hoá đơn đã nhập (trùng ký hiệu + số) bị chặn. Hoá đơn mua, phiếu nhập kho có mã hàng chưa khai không phải lỗi: lưu ở thẻ <b>Chờ mã hàng</b>, thêm mã xong mới lập và ghi sổ.
      </>)} />
  );
}

const COST_TYPES: Record<string, string> = { CP: 'Chi phí mua hàng' };

export function PurchaseCostImportScreen() {
  return (
    <ExcelDocImport endpoint="/cost-import" templateFile="Mau_nhap_chi_phi_mua_hang.xlsx" typeNames={COST_TYPES} storageKey="cost-import" exportName="Ket qua nhap chi phi mua"
      intro={(req) => (<>
        Nhập chứng từ <b>chi phí mua hàng</b> (vận chuyển, bốc xếp, bảo hiểm… có hoá đơn riêng, về sau hoá đơn mua): mỗi dòng Excel là một khoản chi phí (số tiền chưa
        thuế, thuế suất) và <b>Chứng từ nhập</b> được cộng chi phí — số chứng từ hoặc số hoá đơn của hoá đơn mua / phiếu nhập kho đã ghi sổ, nhiều số cách nhau dấu phẩy;
        ghi <b>Mã hàng</b> để chỉ cộng vào mặt hàng đó. Các dòng cùng <b>Số chứng từ</b> gộp thành một chứng từ: các khoản cộng lại, phân bổ chung theo giá trị (mặc định)
        hoặc số lượng. Cột bắt buộc: {req || 'Ngày chứng từ, Chứng từ nhập, Số tiền'}. Hàng đã xuất trước ngày chi phí: phần chi phí tương ứng vào thẳng giá vốn
        như khi lập tay. Bấm <b>Kiểm tra</b> để xem trước; hoá đơn chi phí đã nhập (trùng nhà cung cấp + ký hiệu + số) bị chặn.
      </>)} />
  );
}
