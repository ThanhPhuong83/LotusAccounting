import { useCallback, useEffect, useMemo, useState } from 'react';
import { FileText, FolderOpen, RefreshCw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { AttachmentsDialog, TypeIcon, fmtSize, type AttachOwner } from '../../components/Attachments';
import { confirmDialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtDateTime, fmtMoney } from '../../lib/format';
import { SYSTEM_VOUCHER_TYPES, VOUCHER_TYPES } from '../voucherTypes';
import { TRADE_TYPES, isTradeType } from '../trade/tradeTypes';
import { openVoucher } from '../cash/CashScreens';

// ================================================================ Dung lượng tệp đính kèm
// Tệp nằm trong CSDL (bảng attachment_data) — màn này cho biết đơn vị đang dùng bao nhiêu, ở đâu, tệp nào lớn nhất
// để quyết định dọn bớt / nén lại. Quản trị hệ thống xem thêm từng đơn vị và cỡ CSDL.

type Usage = {
  files: number; bytes: number; max_bytes: number; staging_files: number; staging_bytes: number;
  /** Hạn mức dung lượng tệp của đơn vị (byte); null = không giới hạn (Tuỳ chọn đơn vị). */
  quota_bytes: number | null;
  by_owner: { kind: AttachOwner; label: string; files: number; bytes: number }[];
  by_voucher_type: { voucher_type: string; files: number; bytes: number }[];
  by_month: { month: string; files: number; bytes: number }[];
  largest: Big[];
  all: {
    database_bytes: number; attachment_data_bytes: number; companies: { id: number; code: string; name: string; files: number; bytes: number }[];
    /** Nơi lưu tệp mới (086): db = trong CSDL, disk = thư mục trên máy chủ; số tệp ở thư mục / còn trong CSDL. */
    store: 'db' | 'disk' | 's3'; disk_files: number; disk_bytes: number; db_files: number;
  } | null;
};
type Big = {
  id: number; file_name: string; content_type: string; size_bytes: number; uploaded_at: string; uploaded_by_name: string | null;
  owner_kind: AttachOwner; owner_id: number; owner_name: string | null; voucher_type: string | null; order_kind: string | null;
};

const cap = (s: string) => s.charAt(0).toUpperCase() + s.slice(1);
const ORDER_KIND: Record<string, string> = { SO: 'đơn đặt hàng', PO: 'đơn mua hàng', QT: 'báo giá' };
const typeTitle = (t: string) =>
  isTradeType(t) ? TRADE_TYPES[t].title : ((VOUCHER_TYPES as Record<string, { title: string }>)[t] ?? SYSTEM_VOUCHER_TYPES[t])?.title ?? t;
/** Cột dung lượng tính bằng KB: màn hình, sắp xếp, cộng và tệp Excel cùng một số. */
function sizeCol<T>(key: string, bytes: (r: T) => number, total = true): Column<T> {
  return { key, title: 'Cỡ (KB)', type: 'number', decimals: 0, width: 108, total, value: (r) => Math.ceil(bytes(r) / 1024) };
}
const share = (part: number, total: number) => (total > 0 ? `${((part / total) * 100).toFixed(1).replace('.', ',')}%` : '');

export function AttachmentUsageScreen() {
  const [data, setData] = useState<Usage | null>(null);
  const [loading, setLoading] = useState(false);
  const [filesOf, setFilesOf] = useState<Big | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setData(await get<Usage>('/attachments/usage'));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, []);
  useEffect(() => {
    load();
  }, [load]);

  const [moving, setMoving] = useState(false);
  /** Chuyển dần tệp cũ trong CSDL ra thư mục (mỗi lần 200 tệp, lặp đến hết). */
  async function moveToDisk() {
    if (!data?.all || !(await confirmDialog(<>Chuyển <b>{fmtMoney(data.all.db_files)}</b> tệp đang lưu trong CSDL ra thư mục trên máy chủ? Nhớ sao lưu cả thư mục đó.</>,
      { okText: 'Chuyển' }))) return;
    setMoving(true);
    try {
      let moved = 0;
      for (;;) {
        const r = await post<{ moved: number; left: number }>('/attachments/storage/move-to-disk?batch=200', {});
        moved += r.moved;
        if (r.left === 0 || r.moved === 0) break;
      }
      toast(`Đã chuyển ${fmtMoney(moved)} tệp ra thư mục.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setMoving(false);
    }
  }

  const total = data?.bytes ?? 0;
  const ownerKind = (r: Big) => (r.owner_kind === 'order' && r.order_kind ? ORDER_KIND[r.order_kind] ?? 'đơn hàng' : data?.by_owner.find((o) => o.kind === r.owner_kind)?.label ?? r.owner_kind);

  const ownerCols = useMemo<Column<Usage['by_owner'][number]>[]>(() => [
    { key: 'label', title: 'Gắn vào', width: 130, value: (r) => cap(r.label) },
    { key: 'files', title: 'Số tệp', type: 'number', decimals: 0, width: 64, total: true },
    sizeCol('bytes', (r) => Number(r.bytes)),
    { key: 'share', title: 'Tỷ trọng', width: 70, align: 'right', value: (r) => share(Number(r.bytes), total) },
  ], [total]);
  const typeCols = useMemo<Column<Usage['by_voucher_type'][number]>[]>(() => [
    { key: 'voucher_type', title: 'Loại chứng từ', width: 170, value: (r) => `${r.voucher_type} — ${typeTitle(r.voucher_type)}` },
    { key: 'files', title: 'Số tệp', type: 'number', decimals: 0, width: 64, total: true },
    sizeCol('bytes', (r) => Number(r.bytes)),
  ], []);
  const monthCols = useMemo<Column<Usage['by_month'][number]>[]>(() => [
    { key: 'month', title: 'Tháng tải lên', width: 100, value: (r) => `${r.month.slice(5)}/${r.month.slice(0, 4)}` },
    { key: 'files', title: 'Số tệp', type: 'number', decimals: 0, width: 64, total: true },
    sizeCol('bytes', (r) => Number(r.bytes)),
  ], []);
  const bigCols = useMemo<Column<Big>[]>(() => [
    { key: 'file_name', title: 'Tệp', width: 280, render: (r) => <span className="att-name-cell"><TypeIcon name={r.file_name} size={14} /> {r.file_name}</span> },
    sizeCol('size_bytes', (r) => Number(r.size_bytes), false),
    { key: 'owner_kind', title: 'Gắn vào', width: 120, value: (r) => cap(ownerKind(r)) },
    { key: 'owner_name', title: 'Số / tên', width: 240, render: (r) => <span className="link">{r.owner_name}</span>, value: (r) => r.owner_name ?? '' },
    { key: 'uploaded_by_name', title: 'Người tải lên', width: 150 },
    { key: 'uploaded_at', title: 'Lúc tải lên', width: 130, value: (r) => fmtDateTime(r.uploaded_at) },
  // eslint-disable-next-line react-hooks/exhaustive-deps
  ], [data]);
  const coCols = useMemo<Column<NonNullable<Usage['all']>['companies'][number]>[]>(() => [
    { key: 'code', title: 'Mã đơn vị', width: 100 },
    { key: 'name', title: 'Tên đơn vị', width: 280 },
    { key: 'files', title: 'Số tệp', type: 'number', decimals: 0, width: 64, total: true },
    sizeCol('bytes', (r) => Number(r.bytes)),
  ], []);

  const d = data;
  return (
    <div className="split">
      <div className="toolbar">
        <span className="muted small grow">
          Tệp đính kèm lưu {d?.all?.store === 'disk' ? 'trong thư mục trên máy chủ (cấu hình Attachments__Path — sao lưu cùng CSDL)'
            : d?.all?.store === 's3' ? 'trên kho đối tượng S3 (cấu hình Attachments__S3 — bật lưu phiên bản / sao lưu ở kho)' : 'trong CSDL'};
          mỗi tệp tối đa {d ? fmtSize(d.max_bytes) : '10 MB'}. Tệp lớn: nén PDF / giảm độ phân giải ảnh trước khi đính kèm.
        </span>
        {(d?.all?.store === 'disk' || d?.all?.store === 's3') && d.all.db_files > 0 && (
          <button className="btn btn-sm" disabled={moving} onClick={moveToDisk}><FolderOpen size={14} /> Chuyển {fmtMoney(d.all.db_files)} tệp cũ ra {d.all.store === 's3' ? 'kho S3' : 'thư mục'}</button>
        )}
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="page-pad att-usage">
        <div className="kpi-row">
          <div className="kpi"><div className="muted small">Tệp đính kèm của đơn vị</div><b>{d ? fmtMoney(d.files) : '—'}</b><span className="muted small">tệp</span></div>
          {d?.quota_bytes ? (
            // Hạn mức tính cả tệp gói hoá đơn đang giữ tạm (giữ chỗ cho tệp sẽ đính kèm khi lập hoá đơn mua).
            <div className={'kpi' + (d.bytes + d.staging_bytes >= d.quota_bytes * 0.9 ? ' is-warn' : '')}><div className="muted small">Dung lượng / hạn mức của đơn vị</div>
              <b>{fmtSize(d.bytes + d.staging_bytes)} / {fmtSize(d.quota_bytes)}</b>
              <span className="muted small">đã dùng {share(d.bytes + d.staging_bytes, d.quota_bytes) || '0%'}{d.staging_bytes > 0 ? ` (kể cả ${fmtSize(d.staging_bytes)} giữ tạm)` : ''}, còn {fmtSize(Math.max(0, d.quota_bytes - d.bytes - d.staging_bytes))}</span></div>
          ) : (
            <div className="kpi"><div className="muted small">Dung lượng</div><b>{d ? fmtSize(d.bytes) : '—'}</b>
              <span className="muted small">{d && d.files > 0 ? `bình quân ${fmtSize(Math.round(d.bytes / d.files))} / tệp` : 'không đặt hạn mức'}</span></div>
          )}
          <div className="kpi"><div className="muted small">Đang giữ tạm (nhập gói hoá đơn chưa lập chứng từ)</div><b>{d ? fmtMoney(d.staging_files) : '—'}</b>
            <span className="muted small">{d ? fmtSize(d.staging_bytes) : ' '}</span></div>
          {d?.all ? (
            <div className="kpi"><div className="muted small">Cỡ CSDL (mọi đơn vị)</div><b>{fmtSize(d.all.database_bytes)}</b>
              <span className="muted small">tệp đính kèm chiếm {fmtSize(d.all.attachment_data_bytes)} ({share(d.all.attachment_data_bytes, d.all.database_bytes)})
                {d.all.disk_files > 0 && <> · thư mục: {fmtMoney(d.all.disk_files)} tệp, {fmtSize(d.all.disk_bytes)}</>}</span></div>
          ) : (
            <div className="kpi"><div className="muted small">Gắn vào chứng từ</div><b>{d ? share(Number(d.by_owner.find((o) => o.kind === 'voucher')?.bytes ?? 0), d.bytes) || '—' : '—'}</b>
              <span className="muted small">dung lượng</span></div>
          )}
        </div>
        <div className="att-usage-grid">
          <div className="card">
            <div className="card-title">Theo nơi gắn tệp</div>
            <DataGrid rows={d?.by_owner ?? []} columns={ownerCols} rowKey={(r) => r.kind} loading={loading} storageKey="att-usage-owner"
              exportName="Dung luong tep theo noi gan" emptyText="Chưa có tệp đính kèm" />
          </div>
          <div className="card">
            <div className="card-title">Theo loại chứng từ</div>
            <DataGrid rows={d?.by_voucher_type ?? []} columns={typeCols} rowKey={(r) => r.voucher_type} loading={loading} storageKey="att-usage-type"
              exportName="Dung luong tep theo loai chung tu" emptyText="Chưa có chứng từ nào đính kèm tệp" />
          </div>
          <div className="card">
            <div className="card-title">Theo tháng tải lên (24 tháng gần nhất)</div>
            <DataGrid rows={d?.by_month ?? []} columns={monthCols} rowKey={(r) => r.month} loading={loading} storageKey="att-usage-month"
              exportName="Dung luong tep theo thang" emptyText="Chưa có tệp đính kèm" />
          </div>
        </div>
        <div className="card att-usage-big">
          <div className="card-title">50 tệp lớn nhất <span className="muted small">bấm đúp để mở danh sách tệp của nơi gắn (xem, tải, xoá)</span></div>
          <DataGrid rows={d?.largest ?? []} columns={bigCols} rowKey={(r) => r.id} loading={loading} storageKey="att-usage-largest"
            exportName="Tep dinh kem lon nhat" onOpen={setFilesOf}
            rowMenu={(r) => [
              { label: `Tệp của ${ownerKind(r)} này…`, icon: <FolderOpen size={14} />, onClick: () => setFilesOf(r) },
              { label: 'Xem chứng từ', icon: <FileText size={14} />, onClick: () => openVoucher(r.voucher_type, r.owner_id), disabled: r.owner_kind !== 'voucher' },
            ]}
            emptyText="Chưa có tệp đính kèm" />
        </div>
        {d?.all && (
          <div className="card att-usage-co">
            <div className="card-title">Từng đơn vị <span className="muted small">chỉ quản trị hệ thống thấy</span></div>
            <DataGrid rows={d.all.companies} columns={coCols} rowKey={(r) => r.id} storageKey="att-usage-companies" exportName="Dung luong tep theo don vi" />
          </div>
        )}
      </div>
      {filesOf && (
        <AttachmentsDialog voucherId={filesOf.owner_id} owner={filesOf.owner_kind} title={`${ownerKind(filesOf)} ${filesOf.owner_name ?? ''}`}
          onClose={() => setFilesOf(null)} onChanged={load} />
      )}
    </div>
  );
}
