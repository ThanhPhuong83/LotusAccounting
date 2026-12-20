import { useCallback, useEffect, useMemo, useState } from 'react';
import { DatabaseBackup, Plus, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { toast } from '../../components/ui';
import { download, errorText, get, put } from '../../lib/api';
import { FxBookRecalcDialog } from './FxBookRecalcDialog';
import { fmtDateTime, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { useCatalog } from '../../lib/catalog';

export type CompanySettings = {
  vat_period: 'M' | 'Q'; cit_rate: number; noncash_threshold: number; large_cash_threshold: number; draft_age_days: number; holidays: string[];
  payroll_pay_day: number;
  /** transaction = tỷ giá giao dịch (chênh lệch ở đánh giá cuối kỳ); book = tỷ giá ghi sổ (chênh lệch ghi ngay 515 / 635). */
  fx_rate_mode?: 'transaction' | 'book';
  /** Số ngày hoàn ứng mặc định của khoản tạm ứng (TK 141) không ghi hạn trên chứng từ. */
  advance_days?: number;
  prepay_days?: number;
  /** Tỷ lệ tối thiểu (%) TNDN tạm nộp 4 quý so với số quyết toán năm (mặc định 80). */
  cit_prepay_min_percent?: number;
  /** Số ngày phải giao hàng / xuất hoá đơn cho khoản khách trả trước (dư Có 131). */
  customer_prepay_days?: number;
  /** Số ngày báo trước lô hàng sắp hết hạn dùng. */
  expiry_warn_days?: number;
  /** Hạn mức tổng dung lượng tệp đính kèm của đơn vị (MB); null = không giới hạn. */
  attachment_quota_mb?: number | null;
  /** Đối chiếu hoá đơn mua với đơn mua: lệch quá dung sai → chặn thanh toán. */
  invoice_match?: boolean;
  match_price_percent?: number;
  match_qty_percent?: number;
  /** Khả năng đáp ứng đơn bán: dải kiểm tra trên đơn bán, nhắc dòng không đủ hàng trước hạn giao (ngày). */
  atp_check?: boolean;
  atp_warn_days?: number;
  /** Kiểm tra chất lượng khi nhập (158): loại phiếu nhập phải kiểm; hàng chờ kiểm có tính là đủ hàng cho đơn bán / MRP không. */
  qc_on_purchase?: boolean;
  qc_on_receipt?: boolean;
  qc_on_production?: boolean;
  qc_on_return?: boolean;
  qc_pending_available?: boolean;
  /** Mẫu số lô tự sinh (159): tiền tố + phần ngày nhập + số tự tăng. */
  lot_no_prefix?: string; lot_no_date?: string; lot_no_digits?: number;
  contractor_tax_period?: 'D' | 'M';
  scan_ai?: 'off' | 'local' | 'any';
  /** % vật tư dùng vượt định mức còn coi là bình thường (266); trống = không gợi ý. Gửi -1 để bỏ khai. */
  material_excess_rate?: number | null;
  labor_excess_rate?: number | null;
  completion_receipt?: boolean; completion_price?: 'standard' | 'last';
  /** Chiết khấu thương mại theo doanh số (157): TK ghi Nợ khoản chiết khấu cho khách; TK Nợ / Có trích trước hằng tháng (trống = không trích).
   *  Gửi chuỗi rỗng để bỏ chọn (null = giữ nguyên). */
  rebate_sale_account?: string | null;
  rebate_accrual_debit?: string | null;
  rebate_accrual_credit?: string | null;
};

/** Tuỳ chọn đơn vị (dùng làm mặc định ở màn Thuế, Soát xét). */
/** Phần ngày của số lô tự sinh (159). */
const LOT_DATE_PARTS: [string, string][] = [
  ['none', 'Không có'], ['yy', 'Năm (yy)'], ['yyyy', 'Năm (yyyy)'], ['yyMM', 'Năm tháng (yyMM)'], ['yyyyMM', 'Năm tháng (yyyyMM)'], ['yyMMdd', 'Ngày (yyMMdd)'],
];
function lotSample(prefix: string, part: string, digits: number) {
  const d = new Date();
  const p2 = (n: number) => String(n).padStart(2, '0');
  const y = String(d.getFullYear());
  const date = { none: '', yy: y.slice(2), yyyy: y, yyMM: y.slice(2) + p2(d.getMonth() + 1), yyyyMM: y + p2(d.getMonth() + 1),
    yyMMdd: y.slice(2) + p2(d.getMonth() + 1) + p2(d.getDate()) }[part] ?? '';
  return prefix + date + '1'.padStart(Math.min(8, Math.max(2, digits)), '0');
}

export function useCompanySettings() {
  const [s, setS] = useState<CompanySettings | null>(null);
  useEffect(() => {
    get<CompanySettings>('/system/settings').then(setS, () => setS(null));
  }, []);
  return s;
}

// ================================================================ Tuỳ chọn đơn vị

export function CompanySettingsScreen() {
  const [s, setS] = useState<CompanySettings | null>(null);
  const [holidays, setHolidays] = useState<(string | null)[]>([]);
  const [busy, setBusy] = useState(false);
  const [recalc, setRecalc] = useState(false);
  const [savedMode, setSavedMode] = useState<string | undefined>(undefined);
  const canEdit = can('sys.admin');
  const accounts = useCatalog('accounts');
  const accOpts = useMemo<ComboOption[]>(() => accounts.filter((a) => a.is_detail && a.is_active).map((a) => ({ value: a.code, label: a.name })), [accounts]);
  const load = useCallback(async () => {
    try {
      const r = await get<CompanySettings>('/system/settings');
      setS(r);
      setSavedMode(r.fx_rate_mode);
      setHolidays(r.holidays.map((d) => d.slice(0, 10)));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }, []);
  useEffect(() => {
    load();
  }, [load]);
  async function save() {
    if (!s) return;
    setBusy(true);
    try {
      // Hạn mức tệp: gửi 0 = không giới hạn (máy chủ hiểu trống là giữ nguyên).
      const r = await put<CompanySettings>('/system/settings', { ...s, holidays: holidays.filter(Boolean), attachment_quota_mb: s.attachment_quota_mb ?? 0, material_excess_rate: s.material_excess_rate ?? -1, labor_excess_rate: s.labor_excess_rate ?? -1 });
      setS(r);
      setSavedMode(r.fx_rate_mode);
      setHolidays(r.holidays.map((d) => d.slice(0, 10)));
      toast('Đã lưu tuỳ chọn đơn vị.');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  if (!s) return <div className="muted pad">Đang tải…</div>;
  const set = (patch: Partial<CompanySettings>) => setS({ ...s, ...patch });
  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={busy || !canEdit} onClick={save}><Save size={15} /> Lưu</button>
        <button className="icon-btn" title="Tải lại" onClick={load}><RefreshCw size={16} /></button>
        <span className="toolbar-sep" />
        <span className="muted small">Áp dụng cho đơn vị đang chọn.</span>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="from-inv-wrap" style={{ maxWidth: 820, padding: '12px 16px' }}>
          <div className="panel-title">Thuế</div>
          <div className="form-grid">
            <label className="fld"><span>Kỳ kê khai thuế GTGT</span>
              <select className="inp" value={s.vat_period} disabled={!canEdit} onChange={(e) => set({ vat_period: e.target.value as 'M' | 'Q' })}>
                <option value="M">Theo tháng</option><option value="Q">Theo quý</option>
              </select>
            </label>
            <label className="fld"><span>Thuế suất TNDN (%)</span><MoneyInput value={s.cit_rate} decimals={2} disabled={!canEdit} onChange={(v) => set({ cit_rate: v ?? 20 })} /></label>
            <label className="fld" title="Tổng tạm nộp TNDN 4 quý thấp hơn tỷ lệ này so với số quyết toán năm: phần thiếu tính tiền chậm nộp từ sau hạn tạm nộp quý 4 (30/01)">
              <span>TNDN tạm nộp 4 quý tối thiểu (% số quyết toán)</span>
              <MoneyInput value={s.cit_prepay_min_percent ?? 80} decimals={2} disabled={!canEdit} onChange={(v) => set({ cit_prepay_min_percent: Math.min(100, Math.max(0, v ?? 80)) })} /></label>
            <label className="fld"><span>Khai, nộp thuế nhà thầu nước ngoài</span>
              <select className="inp" data-testid="contractor-tax-period" value={s.contractor_tax_period ?? 'D'} disabled={!canEdit} onChange={(e) => set({ contractor_tax_period: e.target.value as 'D' | 'M' })}>
                <option value="D">Từng lần phát sinh (hạn ngày thứ 10)</option><option value="M">Đã đăng ký theo tháng (hạn ngày 20 tháng sau)</option>
              </select></label>
            <label className="fld"><span>Hoá đơn mua phải thanh toán không dùng tiền mặt từ (đ)</span>
              <MoneyInput value={s.noncash_threshold} disabled={!canEdit} onChange={(v) => set({ noncash_threshold: v ?? 5_000_000 })} /></label>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Soát xét chứng từ</div>
          <div className="form-grid">
            <label className="fld"><span>Chi tiền mặt lớn từ (đ)</span><MoneyInput value={s.large_cash_threshold} disabled={!canEdit} onChange={(v) => set({ large_cash_threshold: v ?? 20_000_000 })} /></label>
            <label className="fld"><span>Chứng từ nháp tồn quá (ngày)</span><MoneyInput value={s.draft_age_days} decimals={0} disabled={!canEdit} onChange={(v) => set({ draft_age_days: v ?? 30 })} /></label>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Ngoại tệ</div>
          <div className="form-grid">
            <label className="fld span2"><span>Tỷ giá khi chi ngoại tệ, thu hồi công nợ, trả nợ ngoại tệ</span>
              <select className="inp" value={s.fx_rate_mode ?? 'transaction'} disabled={!canEdit} onChange={(e) => set({ fx_rate_mode: e.target.value as 'transaction' | 'book' })}>
                <option value="transaction">Tỷ giá giao dịch (chênh lệch xử lý khi đánh giá tỷ giá cuối kỳ)</option>
                <option value="book">Tỷ giá ghi sổ (ghi ngay lãi 515 / lỗ 635)</option>
              </select></label>
            <span className="muted small" style={{ alignSelf: 'end' }}>
              Tỷ giá ghi sổ: tiền theo bình quân di động, công nợ đích danh theo đối tượng. Áp dụng cho chứng từ ngoại tệ lập / sửa từ khi đổi; chứng từ cũ giữ nguyên
              — muốn quy đổi lại từ một ngày thì bấm Tính lại.
            </span>
            {savedMode === 'book' && can('voucher.post') && (
              <div><button className="btn" onClick={() => setRecalc(true)}><RefreshCw size={14} /> Tính lại tỷ giá ghi sổ…</button></div>
            )}
          </div>
          {recalc && <FxBookRecalcDialog from={`${isoToday().slice(0, 4)}-01-01`} onClose={() => setRecalc(false)} />}
          <div className="panel-title" style={{ marginTop: 12 }}>Tiền lương</div>
          <div className="form-grid">
            <label className="fld"><span>Ngày trả lương hằng tháng (lương tháng trước)</span>
              <MoneyInput value={s.payroll_pay_day} decimals={0} disabled={!canEdit} onChange={(v) => set({ payroll_pay_day: Math.min(31, Math.max(1, Math.round(v ?? 10))) })} /></label>
            <span className="muted small span2" style={{ alignSelf: 'end' }}>Dùng trong Dự báo dòng tiền: lương tháng M trả ngày này của tháng M + 1; bảo hiểm, KPCĐ hạn cuối tháng M + 1.</span>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Tạm ứng, trả trước nhà cung cấp</div>
          <div className="form-grid">
            <label className="fld"><span>Hạn hoàn ứng mặc định (ngày kể từ ngày tạm ứng)</span>
              <MoneyInput value={s.advance_days ?? 30} decimals={0} disabled={!canEdit} onChange={(v) => set({ advance_days: Math.min(365, Math.max(1, Math.round(v ?? 30))) })} /></label>
            <span className="muted small span2" style={{ alignSelf: 'end' }}>
              Áp dụng cho phiếu tạm ứng (Nợ TK 141) không ghi "Hạn hoàn ứng": dùng ở Theo dõi tạm ứng, tuổi nợ TK 141, Việc cần làm và thư nhắc hoàn ứng.
            </span>
            <label className="fld"><span>Hạn giao hàng / hoá đơn cho khoản trả trước nhà cung cấp (ngày kể từ ngày trả)</span>
              <MoneyInput value={s.prepay_days ?? 30} decimals={0} disabled={!canEdit} onChange={(v) => set({ prepay_days: Math.min(365, Math.max(1, Math.round(v ?? 30))) })} /></label>
            <span className="muted small span2" style={{ alignSelf: 'end' }}>
              Số đã trả trước (dư Nợ TK 331) chưa trừ vào hoá đơn, chứng từ trả tiền chưa đặt hạn riêng (đặt ở chi tiết Tuổi nợ phải trả): quá hạn thì báo ở
              Việc cần làm và gửi thư nhắc nhà cung cấp.
            </span>
            <label className="fld"><span>Hạn giao hàng / xuất hoá đơn cho khoản khách trả trước (ngày kể từ ngày thu)</span>
              <MoneyInput value={s.customer_prepay_days ?? 30} decimals={0} disabled={!canEdit} onChange={(v) => set({ customer_prepay_days: Math.min(365, Math.max(1, Math.round(v ?? 30))) })} /></label>
            <label className="fld"><span>Báo trước lô hàng sắp hết hạn dùng (ngày)</span>
              <MoneyInput value={s.expiry_warn_days ?? 30} decimals={0} disabled={!canEdit} onChange={(v) => set({ expiry_warn_days: Math.min(365, Math.max(1, Math.round(v ?? 30))) })} /></label>
            <span className="muted small span2" style={{ alignSelf: 'end' }}>
              Số khách đã trả trước (dư Có TK 131) chưa trừ vào hoá đơn bán, chứng từ thu chưa đặt hạn riêng: quá hạn thì báo ở Việc cần làm / email tóm tắt
              (nhắc nội bộ, không gửi thư cho khách). Dịch vụ thu tiền trước phải lập hoá đơn khi thu tiền.
            </span>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Đối chiếu hoá đơn mua với đơn mua</div>
          <div className="form-grid">
            <label className="fld fld-check span2">
              <input type="checkbox" data-testid="invoice-match" checked={!!s.invoice_match} disabled={!canEdit} onChange={(e) => set({ invoice_match: e.target.checked })} />
              Chặn thanh toán hoá đơn mua lệch đơn mua
            </label>
            <span className="muted small span2" style={{ alignSelf: 'end' }}>
              Hoá đơn mua có dòng theo đơn mua: đơn giá sau chiết khấu cao hơn đơn mua, hoặc số lượng đã lên hoá đơn (cộng các hoá đơn trước) vượt số đặt quá
              dung sai → hoá đơn bị chặn thanh toán (không trả tiền, đối trừ theo hoá đơn được) đến khi sửa hoá đơn hoặc người có quyền "Gỡ chặn thanh toán" gỡ chặn.
              Áp dụng cho hoá đơn lưu / ghi sổ từ khi bật.
            </span>
            <label className="fld"><span>Dung sai đơn giá cao hơn đơn mua (%)</span>
              <MoneyInput value={s.match_price_percent ?? 0} decimals={2} disabled={!canEdit || !s.invoice_match}
                onChange={(v) => set({ match_price_percent: Math.min(100, Math.max(0, v ?? 0)) })} /></label>
            <label className="fld"><span>Dung sai số lượng vượt số đặt (%)</span>
              <MoneyInput value={s.match_qty_percent ?? 0} decimals={2} disabled={!canEdit || !s.invoice_match}
                onChange={(v) => set({ match_qty_percent: Math.min(100, Math.max(0, v ?? 0)) })} /></label>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Khả năng đáp ứng đơn bán</div>
          <div className="form-grid">
            <label className="fld fld-check span2">
              <input type="checkbox" data-testid="atp-check" checked={s.atp_check ?? true} disabled={!canEdit} onChange={(e) => set({ atp_check: e.target.checked })} />
              Kiểm tra đủ hàng khi lập đơn bán hàng
            </label>
            <span className="muted small span2" style={{ alignSelf: 'end' }}>
              Đơn bán hàng báo mặt hàng không đủ giao vào ngày giao (tồn kho + hàng sắp về theo đơn mua / lệnh sản xuất, trừ phần đã hứa cho các đơn bán khác) và
              ngày sớm nhất đủ hàng; Việc cần làm nhắc các dòng đơn bán không đủ hàng giao đúng hạn. Chỉ cảnh báo, không chặn lưu đơn.
            </span>
            <label className="fld"><span>Nhắc dòng không đủ hàng có hạn giao trong (ngày)</span>
              <MoneyInput value={s.atp_warn_days ?? 7} decimals={0} disabled={!canEdit || s.atp_check === false}
                onChange={(v) => set({ atp_warn_days: Math.min(90, Math.max(0, Math.round(v ?? 0))) })} /></label>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Kiểm tra chất lượng khi nhập</div>
          <div className="form-grid">
            <span className="muted small span2">
              Mặt hàng đánh dấu "Kiểm tra chất lượng khi nhập" sinh phiếu kiểm khi ghi sổ các loại chứng từ chọn dưới đây. Hàng chờ kiểm / không đạt vẫn ghi vào kho
              nhưng bị khoá — không xuất bán, xuất dùng, chuyển kho được cho đến khi kết luận đạt hoặc xử lý (trả lại, nhận có điều kiện, xuất huỷ, chuyển kho hàng lỗi).
              Thay đổi áp dụng cho chứng từ ghi sổ / ghi sổ lại sau khi lưu.
            </span>
            <label className="fld fld-check"><input type="checkbox" data-testid="qc-on-purchase" checked={s.qc_on_purchase ?? true} disabled={!canEdit}
              onChange={(e) => set({ qc_on_purchase: e.target.checked })} /> Hoá đơn mua hàng</label>
            <label className="fld fld-check"><input type="checkbox" data-testid="qc-on-receipt" checked={s.qc_on_receipt ?? true} disabled={!canEdit}
              onChange={(e) => set({ qc_on_receipt: e.target.checked })} /> Phiếu nhập kho từ nhà cung cấp</label>
            <label className="fld fld-check"><input type="checkbox" data-testid="qc-on-production" checked={s.qc_on_production ?? true} disabled={!canEdit}
              onChange={(e) => set({ qc_on_production: e.target.checked })} /> Thành phẩm nhập từ sản xuất / lắp ráp</label>
            <label className="fld fld-check"><input type="checkbox" data-testid="qc-on-return" checked={s.qc_on_return ?? true} disabled={!canEdit}
              onChange={(e) => set({ qc_on_return: e.target.checked })} /> Hàng bán bị trả lại</label>
            <label className="fld fld-check span2"><input type="checkbox" data-testid="qc-pending-available" checked={s.qc_pending_available ?? false} disabled={!canEdit}
              onChange={(e) => set({ qc_pending_available: e.target.checked })} /> Tính hàng chờ kiểm là đủ hàng khi xét khả năng đáp ứng đơn bán / MRP
              (hàng không đạt luôn bị loại)</label>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Nhập kho thành phẩm sản xuất</div>
          <div className="form-grid">
            <label className="fld fld-check span2">
              <input type="checkbox" data-testid="completion-receipt" checked={!!s.completion_receipt} disabled={!canEdit} onChange={(e) => set({ completion_receipt: e.target.checked })} />
              Nhập kho ngay khi báo hoàn thành lệnh sản xuất (giá tạm tính)
            </label>
            <label className="fld"><span>Giá tạm tính gợi ý</span>
              <select className="inp" data-testid="completion-price" value={s.completion_price ?? 'standard'} disabled={!canEdit || !s.completion_receipt}
                onChange={(e) => set({ completion_price: e.target.value as 'standard' | 'last' })}>
                <option value="standard">Giá thành định mức, không có thì giá thành gần nhất</option>
                <option value="last">Giá thành gần nhất, không có thì giá thành định mức</option>
              </select></label>
            <span className="muted small span3">
              Bật: mỗi lần báo hoàn thành lập và ghi sổ ngay một phiếu nhập Nợ TK thành phẩm / Có 154 theo giá tạm tính, bán / giao được ngay trong tháng; khi tính giá thành
              tháng, chính các phiếu đó lấy giá thành thực tế và giá vốn hàng đã xuất được tính lại. Tắt: thành phẩm nhập kho ngày cuối tháng khi tính giá thành.
              Áp dụng cho lần báo hoàn thành từ khi đổi; nên đổi vào đầu tháng.
            </span>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Vật tư, nhân công vượt mức khi tính giá thành</div>
          <div className="form-grid">
            <label className="fld"><span>Vượt còn coi là bình thường (%)</span>
              <span data-testid="material-excess"><MoneyInput value={s.material_excess_rate ?? null} decimals={2} placeholder="Chưa khai" disabled={!canEdit} onChange={(v) => set({ material_excess_rate: v })} /></span></label>
            <span className="muted small span2">
              Vật tư xuất cho lệnh sản xuất vượt định mức quá mức này thì màn Tính giá thành nêu tên và gợi ý số tiền ghi thẳng giá vốn (632). Kế toán quyết định số cuối cùng và ghi lý do.
              Để trống: không gợi ý. Nhập 0: vượt là nêu.
            </span>
            <label className="fld"><span>Giờ công vượt giờ chuẩn còn coi là bình thường (%)</span>
              <span data-testid="labor-excess"><MoneyInput value={s.labor_excess_rate ?? null} decimals={2} placeholder="Chưa khai" disabled={!canEdit} onChange={(v) => set({ labor_excess_rate: v })} /></span></label>
            <span className="muted small span2">
              So giờ công báo cáo công đoạn với giờ chuẩn theo quy trình công nghệ. Vượt quá mức này thì gợi ý phần tiền 622 ghi thẳng giá vốn. Khai TK chi phí chung cố định, công suất bình thường ở màn Tính giá thành.
            </span>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Nhập kho từ ảnh phiếu</div>
          <div className="form-grid">
            <label className="fld span2"><span>Đọc ảnh phiếu bằng AI</span>
              <select className="inp" data-testid="scan-ai" value={s.scan_ai ?? 'off'} disabled={!canEdit} onChange={(e) => set({ scan_ai: e.target.value as 'off' | 'local' | 'any' })}>
                <option value="off">Không dùng — chỉ nhận dạng chữ tại máy chủ</option>
                <option value="local">Chỉ AI chạy trên chính máy chủ — ảnh không ra ngoài</option>
                <option value="any">Cho gửi ảnh tới nhà cung cấp AI đã khai, kể cả dịch vụ bên ngoài</option>
              </select></label>
            <span className="muted small span3">
              Nhận dạng chữ tại máy chủ đọc được phiếu in; phiếu viết tay cần AI có khả năng đọc ảnh. Ảnh gửi AI giữ nguyên nội dung (tên, số tiền, chữ ký), không che được như câu hỏi bằng chữ.
              Nhà cung cấp AI khai ở Quản trị AI.
            </span>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Số lô tự sinh</div>
          <div className="form-grid">
            <label className="fld"><span>Tiền tố</span>
              <input className="inp" data-testid="lot-prefix" value={s.lot_no_prefix ?? 'L'} maxLength={10} disabled={!canEdit}
                onChange={(e) => set({ lot_no_prefix: e.target.value.toUpperCase() })} /></label>
            <label className="fld"><span>Phần ngày nhập</span>
              <select className="inp" data-testid="lot-date" value={s.lot_no_date ?? 'yyMM'} disabled={!canEdit} onChange={(e) => set({ lot_no_date: e.target.value })}>
                {LOT_DATE_PARTS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
              </select></label>
            <label className="fld"><span>Số chữ số tự tăng</span>
              <MoneyInput value={s.lot_no_digits ?? 4} decimals={0} disabled={!canEdit}
                onChange={(v) => set({ lot_no_digits: Math.min(8, Math.max(2, Math.round(v ?? 4))) })} /></label>
            <span className="muted small span3" data-testid="lot-sample">
              Mẫu: <b>{lotSample(s.lot_no_prefix ?? 'L', s.lot_no_date ?? 'yyMM', s.lot_no_digits ?? 4)}</b>. Dùng khi nhập hàng theo dõi lô (mua, nhập kho, thành phẩm
              báo hoàn thành, lắp ráp, tồn đầu kỳ) mà để trống số lô; số tự tăng đếm riêng theo tiền tố + phần ngày, bỏ qua số đã có người ghi tay.
              Tiền tố chỉ gồm chữ không dấu, chữ số và - _ / .
            </span>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Chiết khấu thương mại theo doanh số</div>
          <div className="form-grid">
            <label className="fld"><span>TK chiết khấu thương mại cho khách hàng (ghi Nợ khi quyết toán)</span>
              <Combo value={s.rebate_sale_account || null} options={accOpts} allowClear showValue disabled={!canEdit} dropdownWidth={380} id="rebate-sale-account"
                onChange={(v) => set({ rebate_sale_account: v ?? '' })} /></label>
            <label className="fld"><span>Trích trước hằng tháng — TK Nợ</span>
              <Combo value={s.rebate_accrual_debit || null} options={accOpts} allowClear showValue disabled={!canEdit} dropdownWidth={380} id="rebate-accrual-debit"
                onChange={(v) => set({ rebate_accrual_debit: v ?? '' })} /></label>
            <label className="fld"><span>Trích trước hằng tháng — TK Có</span>
              <Combo value={s.rebate_accrual_credit || null} options={accOpts} allowClear showValue disabled={!canEdit} dropdownWidth={380} id="rebate-accrual-credit"
                onChange={(v) => set({ rebate_accrual_credit: v ?? '' })} /></label>
            <span className="muted small span3">
              Quyết toán chiết khấu bên bán lập chứng từ giảm giá hàng bán ghi Nợ TK đã chọn (chưa chọn thì chưa quyết toán được). Trích trước: bước cuối kỳ
              "Trích trước chiết khấu thương mại" ghi Nợ / Có hai TK này theo doanh số đã đạt × bậc đang đạt của từng thoả thuận bên bán; quyết toán hoàn nhập
              phần đã trích. Để trống cả hai TK trích trước = không trích. Chọn TK theo chế độ kế toán đơn vị áp dụng (kế toán trưởng quyết định).
            </span>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Tệp đính kèm</div>
          <div className="form-grid">
            <label className="fld"><span>Hạn mức dung lượng tệp của đơn vị (MB, để trống = không giới hạn)</span>
              <MoneyInput value={s.attachment_quota_mb ?? null} decimals={0} disabled={!canEdit}
                onChange={(v) => set({ attachment_quota_mb: v && v > 0 ? Math.min(1_048_576, Math.round(v)) : null })} /></label>
            <span className="muted small span2" style={{ alignSelf: 'end' }}>
              Tệp đính kèm lưu trong CSDL nên bản sao lưu lớn theo. Đạt hạn mức thì không nhận tệp mới (tệp từ gói hoá đơn được bỏ qua, có cảnh báo);
              xem tệp lớn nhất ở Hệ thống → Dung lượng tệp đính kèm.
            </span>
          </div>
          <div className="panel-title" style={{ marginTop: 12 }}>Ngày lễ, ngày nghỉ (lùi hạn nộp thuế sang ngày làm việc kế tiếp)</div>
          <table className="plain-table" style={{ maxWidth: 420 }}>
            <tbody>
              {holidays.map((d, i) => (
                <tr key={i}>
                  <td><DateInput value={d} onChange={(v) => setHolidays((h) => h.map((x, k) => (k === i ? v : x)))} /></td>
                  <td style={{ width: 40 }}><button className="icon-btn" title="Xoá" disabled={!canEdit} onClick={() => setHolidays((h) => h.filter((_, k) => k !== i))}><Trash2 size={15} /></button></td>
                </tr>
              ))}
              {holidays.length === 0 && <tr><td className="muted">Chưa khai ngày lễ.</td></tr>}
            </tbody>
          </table>
          <button className="btn btn-sm" disabled={!canEdit} onClick={() => setHolidays((h) => [...h, isoToday()])}><Plus size={14} /> Thêm ngày lễ</button>
        </div>
      </div>
    </div>
  );
}

// ================================================================ Nhật ký hệ thống

type AuditRow = { id: number; at: string; user_id: number | null; username: string | null; full_name: string | null; action: string; entity: string; entity_id: string | null; detail: string | null };
type AuditData = { total: number; rows: AuditRow[]; by_user: { name: string; count: number; logins: number; failed: number }[] };

const ACTION: Record<string, string> = {
  create: 'Thêm', update: 'Sửa', delete: 'Xoá', post: 'Ghi sổ', unpost: 'Bỏ ghi sổ', run: 'Chạy', undo: 'Huỷ chạy', status: 'Đổi trạng thái',
  login: 'Đăng nhập', login_failed: 'Đăng nhập sai', login_blocked: 'Đăng nhập tài khoản khoá', export: 'Xuất dữ liệu', finish: 'Chốt / xử lý', bulk: 'Tạo hàng loạt',
  close: 'Đóng', reopen: 'Mở lại', refresh: 'Cập nhật', complete: 'Hoàn thành', 'undo-complete': 'Huỷ hoàn thành', cancel: 'Huỷ', upgrade: 'Nâng cấp',
  'undo-upgrade': 'Huỷ nâng cấp',
  dispatch: 'Giao NVL', return: 'Nhận lại NVL', 'delete-transfer': 'Xoá lần giao / nhận lại', receive: 'Nhận thành phẩm', 'update-receipt': 'Sửa lần nhận',
  'delete-receipt': 'Xoá lần nhận', settle: 'Quyết toán', 'undo-settle': 'Huỷ quyết toán',
  operations: 'Sửa công đoạn', schedule: 'Lập lại lịch công đoạn', 'op-dates': 'Dời ngày công đoạn', 'op-close': 'Kết thúc / mở lại công đoạn',
  'operation-report': 'Báo cáo công đoạn', 'delete-operation-report': 'Xoá báo cáo công đoạn', uncomplete: 'Xoá báo hoàn thành',
  'close-settings': 'Tuỳ chọn danh mục khoá sổ', 'close-template': 'Mẫu việc khoá sổ', 'delete-close-template': 'Xoá mẫu việc khoá sổ',
  'close-generate': 'Sinh danh mục khoá sổ', 'delete-close-checklist': 'Xoá danh mục khoá sổ', 'close-task': 'Thêm / sửa việc khoá sổ',
  'delete-close-task': 'Xoá việc khoá sổ', 'close-start': 'Bắt đầu việc khoá sổ', 'close-complete': 'Hoàn thành việc khoá sổ',
  'close-approve': 'Duyệt việc khoá sổ', 'close-reject': 'Trả lại việc khoá sổ', 'close-reopen': 'Mở lại việc khoá sổ',
  'close-na': 'Việc khoá sổ không áp dụng', 'close-restore': 'Bỏ không áp dụng việc khoá sổ', 'lock-override': 'Khoá sổ vượt danh mục',
};
const ENTITY: Record<string, string> = {
  voucher: 'Chứng từ', auth: 'Đăng nhập', 'period-end': 'Cuối kỳ', items: 'Mặt hàng', partners: 'Đối tượng', jobs: 'Vụ việc', accounts: 'Tài khoản',
  order: 'Đơn hàng', payroll: 'Bảng lương', settings: 'Tuỳ chọn đơn vị', backup: 'Sao lưu', stocktake: 'Kiểm kê kho', 'asset-count': 'Kiểm kê tài sản',
  bom: 'Định mức NVL', 'job-estimate': 'Dự toán dự án', 'crm-activity': 'Chăm sóc khách hàng', fixed_assets: 'Tài sản', einvoices: 'Hoá đơn điện tử',
  company: 'Đơn vị', companies: 'Đơn vị', users: 'Người dùng', roles: 'Vai trò', api_keys: 'Khoá API', payroll_mappings: 'Bộ phận → TK lương',
  warehouses: 'Kho', item_groups: 'Nhóm hàng', 'hr-cost': 'Chi phí nhân sự', 'cash-request': 'Đề nghị thu chi', 'credit': 'Hạn mức nợ',
  lot_recall: 'Hồ sơ thu hồi sản phẩm', maintenance_plan: 'Kế hoạch bảo trì', maintenance_order: 'Lệnh bảo trì', asset_meter: 'Chỉ số sử dụng tài sản', 'subcontract-order': 'Lệnh gia công',
  production_orders: 'Lệnh sản xuất', work_centers: 'Trung tâm công việc', routings: 'Quy trình công nghệ',
  close_task_templates: 'Mẫu việc khoá sổ', close_checklists: 'Danh mục khoá sổ', close_tasks: 'Việc khoá sổ', period: 'Kỳ kế toán',
};

export function AuditLogScreen() {
  const [from, setFrom] = useState<string | null>(() => { const d = new Date(); d.setDate(d.getDate() - 30); return d.toISOString().slice(0, 10); });
  const [to, setTo] = useState<string | null>(isoToday());
  const [action, setAction] = useState('');
  const [entity, setEntity] = useState('');
  const [q, setQ] = useState('');
  const [data, setData] = useState<AuditData | null>(null);
  const [loading, setLoading] = useState(false);
  async function load() {
    setLoading(true);
    try {
      setData(await get<AuditData>('/system/audit', { from, to, action: action || null, entity: entity || null, q: q.trim() || null }));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const columns = useMemo<Column<AuditRow>[]>(() => [
    { key: 'at', title: 'Thời điểm', width: 150, value: (r) => fmtDateTime(r.at) },
    { key: 'full_name', title: 'Người dùng', width: 170, value: (r) => r.full_name ?? r.username ?? '(không xác định)' },
    { key: 'action', title: 'Thao tác', width: 150, value: (r) => ACTION[r.action] ?? r.action, cellClass: (r) => (r.action === 'login_failed' || r.action === 'login_blocked' || r.action === 'delete' ? 'text-err' : undefined) },
    { key: 'entity', title: 'Đối tượng', width: 150, value: (r) => ENTITY[r.entity] ?? r.entity },
    { key: 'entity_id', title: 'Mã', width: 90 },
    { key: 'detail', title: 'Chi tiết', width: 460 },
  ], []);
  const userCols = useMemo<Column<AuditData['by_user'][number]>[]>(() => [
    { key: 'name', title: 'Người dùng', width: 170 },
    { key: 'count', title: 'Thao tác', type: 'number', width: 80, total: true },
    { key: 'logins', title: 'Đăng nhập', type: 'number', width: 84, total: true },
    { key: 'failed', title: 'Sai mật khẩu', type: 'number', width: 96, total: true, cellClass: (r) => (r.failed > 0 ? 'text-err' : undefined) },
  ], []);
  return (
    <div className="split">
      <div className="toolbar from-inv-bar">
        <span className="tb-range"><label className="tb-field">Từ <DateInput value={from} onChange={setFrom} /></label>
          <label className="tb-field">đến <DateInput value={to} onChange={setTo} /></label></span>
        <select className="inp tb-select" aria-label="Thao tác" value={action} onChange={(e) => setAction(e.target.value)}>
          <option value="">Mọi thao tác</option>
          {Object.entries(ACTION).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </select>
        <select className="inp tb-select" aria-label="Đối tượng" value={entity} onChange={(e) => setEntity(e.target.value)}>
          <option value="">Mọi đối tượng</option>
          {Object.entries(ENTITY).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </select>
        <label className="tb-field">Tìm <input className="inp" style={{ width: 180 }} value={q} placeholder="số chứng từ, tên, IP…" onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && load()} /></label>
        <button className="btn btn-primary" onClick={load}><RefreshCw size={14} /> Xem</button>
        <span className="toolbar-sep" />
        <span className="muted small">{data ? `${data.total.toLocaleString('vi-VN')} dòng${data.total > data.rows.length ? `, hiện ${data.rows.length} dòng mới nhất` : ''}` : ''}</span>
      </div>
      <div className="two-pane" style={{ gridTemplateColumns: 'minmax(0, 1fr) 380px' }}>
        <DataGrid rows={data?.rows ?? []} columns={columns} rowKey={(r) => r.id} loading={loading}
          rowClass={(r) => (r.action === 'login_failed' ? 'row-overdue' : undefined)}
          storageKey="sys-audit" exportName={`Nhat ky he thong ${from}_${to}`} emptyText="Không có nhật ký trong khoảng đã chọn" />
        <DataGrid rows={data?.by_user ?? []} columns={userCols} rowKey={(r) => r.name} totalsOnTop storageKey="sys-audit-users" exportName="Nhat ky theo nguoi dung" emptyText="—" />
      </div>
    </div>
  );
}

// ================================================================ Sao lưu dữ liệu đơn vị

export function BackupScreen() {
  const [busy, setBusy] = useState(false);
  const [last, setLast] = useState<string | null>(null);
  async function go() {
    setBusy(true);
    try {
      await download('/system/backup', `Sao_luu_${isoToday()}.xlsx`);
      setLast(new Date().toISOString());
      toast('Đã tải tệp sao lưu.');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="split">
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="from-inv-wrap" style={{ maxWidth: 760, padding: '14px 18px' }}>
          <div className="panel-title">Sao lưu dữ liệu đơn vị ra Excel</div>
          <p>Tải về một tệp Excel gồm toàn bộ dữ liệu kế toán của đơn vị đang chọn — để lưu trữ, đối chiếu hoặc chuyển sang phần mềm khác:</p>
          <ul>
            <li>Hệ thống tài khoản, đối tượng (khách hàng, nhà cung cấp, nhân viên), mặt hàng, kho, vụ việc</li>
            <li>Số dư đầu kỳ, tồn kho đầu kỳ</li>
            <li>Chứng từ, bút toán từng dòng, dòng hàng của chứng từ mua / bán / kho</li>
          </ul>
          <p className="muted small">Tệp chứa dữ liệu nhạy cảm của đơn vị — chỉ quản trị hệ thống tải được, mỗi lần tải đều ghi vào nhật ký hệ thống. Đây là bản xuất để lưu trữ; sao lưu CSDL định kỳ vẫn do máy chủ thực hiện.</p>
          <button className="btn btn-primary" disabled={busy || !can('sys.admin')} onClick={go}><DatabaseBackup size={15} /> {busy ? 'Đang tạo tệp…' : 'Tải tệp sao lưu'}</button>
          {last && <span className="muted small" style={{ marginLeft: 10 }}>Đã tải lúc {fmtDateTime(last)}</span>}
        </div>
      </div>
    </div>
  );
}

