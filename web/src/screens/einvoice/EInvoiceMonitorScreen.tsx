import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, ExternalLink, RefreshCw, RefreshCcw } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { DateInput } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { drillTo } from '../../lib/drill';
import { fmtDateTime, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { EINV_STATUS } from './EInvoiceScreens';

type Problem = {
  id: number; voucher_id: number; voucher_no: string; voucher_date: string; customer: string | null; status: string; kind: string;
  template_code: string; serial: string; invoice_no: number | null; issue_date: string | null; error: string | null; total: number; updated_at: string;
  code: string; severity: 'high' | 'warn' | 'info'; problem: string; action: 'fix' | 'refresh' | 'notice' | 'issue';
};
type Event = {
  id: number; created_at: string; action: string; status: string; message: string | null; user_name: string | null; einvoice_id: number; kind: string;
  template_code: string; serial: string; invoice_no: number | null; provider: string; environment: string; voucher_no: string; customer: string | null;
};
const ACTIONS: Record<string, string> = {
  prepare: 'Lập XML', issue: 'Phát hành', refresh: 'Cập nhật trạng thái', cancel: 'Huỷ', email: 'Gửi email', replaced: 'Bị thay thế',
  find: 'Tra theo mã giao dịch', xml: 'Lấy XML có chữ ký', pdf: 'Lấy bản thể hiện PDF', payment: 'Trạng thái thanh toán',
};
const SEVERITY: Record<Problem['severity'], { label: string; cls: string }> = {
  high: { label: 'Lỗi', cls: 'badge-err' }, warn: { label: 'Cần kiểm tra', cls: 'badge-warn' }, info: { label: 'Nhắc', cls: 'badge-info' },
};

/**
 * Theo dõi hoá đơn điện tử: hoá đơn không hợp lệ / cần xử lý (lỗi, chờ kết quả, chưa có mã, huỷ chưa thông báo 04/SS, nháp để lâu) và lịch sử truyền nhận
 * với nhà cung cấp / cơ quan thuế của cả đơn vị.
 */
export function EInvoiceMonitorScreen({ tab: initial }: { tab: 'problems' | 'events' }) {
  const [tab, setTab] = useState(initial);
  useEffect(() => setTab(initial), [initial]);
  return (
    <div className="split">
      <div style={{ padding: '8px 12px 0' }}>
        <div className="seg">
          <button className={tab === 'problems' ? 'on' : ''} onClick={() => setTab('problems')}>Hoá đơn cần xử lý</button>
          <button className={tab === 'events' ? 'on' : ''} onClick={() => setTab('events')}>Lịch sử truyền nhận</button>
        </div>
      </div>
      {tab === 'problems' ? <ProblemsTab /> : <EventsTab />}
    </div>
  );
}

function ProblemsTab() {
  const [rows, setRows] = useState<Problem[]>([]);
  const [sel, setSel] = useState<Problem | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const canIssue = can('einvoice.issue');
  const load = useCallback(async () => {
    setLoading(true);
    try {
      const r = await get<Problem[]>('/einvoices/problems');
      setRows(r);
      setSel((s) => r.find((x) => x.id === s?.id) ?? r[0] ?? null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, []);
  useEffect(() => {
    void load();
  }, [load]);

  async function run(fn: () => Promise<string>) {
    setBusy(true);
    try {
      toast(await fn());
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const refreshAll = () => run(async () => {
    const r = await post<{ checked_count: number; changed: number; failed: number }>('/einvoices/refresh-pending');
    return `Đã kiểm tra ${r.checked_count} hoá đơn: ${r.changed} thay đổi trạng thái${r.failed ? `, ${r.failed} lỗi` : ''}.`;
  });
  const refreshOne = (p: Problem) => run(async () => {
    await post(`/einvoices/${p.id}/refresh`);
    return 'Đã cập nhật trạng thái.';
  });
  const notice = (p: Problem) => drillTo('sales/einvoice-error-notices', { prefill: { einvoice_ids: [p.id] } });
  const openList = () => (window.location.hash = '#/sales/einvoices');

  const columns = useMemo<Column<Problem>[]>(() => [
    { key: 'severity', title: 'Mức', width: 110, value: (r) => SEVERITY[r.severity].label, render: (r) => <span className={'badge ' + SEVERITY[r.severity].cls}>{SEVERITY[r.severity].label}</span> },
    { key: 'problem', title: 'Vấn đề', width: 360 },
    { key: 'voucher_no', title: 'Chứng từ', width: 110 },
    { key: 'voucher_date', title: 'Ngày CT', type: 'date', width: 90 },
    { key: 'customer', title: 'Khách hàng', width: 200 },
    { key: 'serial', title: 'Ký hiệu / số', width: 120, value: (r) => `${r.template_code}${r.serial}${r.invoice_no ? ' / ' + r.invoice_no : ''}` },
    { key: 'status', title: 'Trạng thái HĐĐT', width: 120, value: (r) => EINV_STATUS[r.status]?.label ?? r.status },
    { key: 'total', title: 'Tổng thanh toán', type: 'money', width: 120, total: true },
    { key: 'error', title: 'Nội dung lỗi', width: 300, cellClass: () => 'text-err' },
    { key: 'updated_at', title: 'Cập nhật lúc', width: 130, value: (r) => fmtDateTime(r.updated_at) },
  ], []);

  return (
    <>
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!canIssue || busy} onClick={refreshAll} title="Hỏi nhà cung cấp trạng thái mọi hoá đơn đang chờ kết quả / chưa có mã">
          <RefreshCcw size={15} /> Cập nhật trạng thái tất cả
        </button>
        <button className="btn" disabled={!canIssue || busy || sel?.action !== 'refresh'} onClick={() => sel && refreshOne(sel)}><RefreshCw size={15} /> Cập nhật hoá đơn này</button>
        <button className="btn" disabled={!canIssue || !sel?.invoice_no} onClick={() => sel && notice(sel)}><AlertTriangle size={15} /> Lập thông báo 04/SS</button>
        <button className="btn" onClick={openList}><ExternalLink size={15} /> Mở màn hoá đơn điện tử</button>
        <span className="toolbar-sep" />
        <span className="muted small">Lỗi: sửa chứng từ theo nội dung lỗi rồi phát hành lại ở màn Hoá đơn điện tử. Nháp để lâu: phát hành hoặc bỏ nháp.</span>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} loading={loading} totalsOnTop
          onOpen={(r) => (r.action === 'notice' ? notice(r) : openList())}
          rowClass={(r) => (r.severity === 'high' ? 'row-overdue' : undefined)}
          storageKey="einvoice-problems" exportName="Hoa don dien tu can xu ly" emptyText="Không có hoá đơn điện tử cần xử lý" />
      </div>
    </>
  );
}

function EventsTab() {
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 30); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [action, setAction] = useState('');
  const [rows, setRows] = useState<Event[]>([]);
  const [loading, setLoading] = useState(false);
  const load = useCallback(async () => {
    if (!from || !to) return;
    setLoading(true);
    try {
      setRows(await get<Event[]>('/einvoices/events', { from, to, action: action || null }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }, [from, to, action]);
  useEffect(() => {
    void load();
  }, [load]);
  const columns = useMemo<Column<Event>[]>(() => [
    { key: 'created_at', title: 'Thời điểm', width: 140, value: (r) => fmtDateTime(r.created_at) },
    { key: 'action', title: 'Thao tác', width: 140, value: (r) => ACTIONS[r.action] ?? r.action },
    { key: 'status', title: 'Kết quả', width: 130, value: (r) => EINV_STATUS[r.status]?.label ?? r.status,
      cellClass: (r) => (r.status === 'error' ? 'text-err' : undefined) },
    { key: 'message', title: 'Nội dung', width: 320 },
    { key: 'voucher_no', title: 'Chứng từ', width: 110 },
    { key: 'serial', title: 'Ký hiệu / số', width: 120, value: (r) => `${r.template_code}${r.serial}${r.invoice_no ? ' / ' + r.invoice_no : ''}` },
    { key: 'customer', title: 'Khách hàng', width: 200 },
    { key: 'provider', title: 'Nhà cung cấp', width: 100 },
    { key: 'environment', title: 'Môi trường', width: 90, value: (r) => (r.environment === 'production' ? 'Chính thức' : 'Thử') },
    { key: 'user_name', title: 'Người thực hiện', width: 150 },
  ], []);
  return (
    <>
      <div className="toolbar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" aria-label="Thao tác" value={action} onChange={(e) => setAction(e.target.value)}>
          <option value="">Mọi thao tác</option>
          {Object.entries(ACTIONS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </select>
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} storageKey="einvoice-events" exportName="Lich su truyen nhan HDDT"
          rowClass={(r) => (r.status === 'error' ? 'row-overdue' : undefined)} emptyText="Không có lần truyền nhận nào trong khoảng ngày" />
      </div>
    </>
  );
}
