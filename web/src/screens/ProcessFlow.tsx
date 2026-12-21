import { ArrowRight, ArrowDown } from 'lucide-react';
import { can, screenHidden } from '../lib/session';
import { screenIcon } from '../lib/screenIcons';
import { screenByKey, type ModuleKey } from './registry';

/**
 * Sơ đồ quy trình nghiệp vụ ở trang đầu mỗi phân hệ: các bước nối nhau bằng mũi tên, mỗi bước gồm các màn cần làm;
 * bên dưới là báo cáo / danh mục liên quan. Bấm vào ô là mở màn đó (màn không có quyền thì mờ đi).
 * Mã màn lấy từ registry — đổi mã màn nhớ sửa ở đây (mã không còn sẽ bị bỏ qua + cảnh báo trên console).
 */
type Stage = { title: string; hint?: string; nodes: string[] };
export type Flow = { intro: string; stages: Stage[]; reports?: string[]; catalogs?: string[] };

export const FLOWS: Partial<Record<ModuleKey, Flow>> = {
  overview: {
    intro: 'Dòng chảy chứng từ chính của đơn vị: mua hàng nhập kho, bán hàng xuất kho, thu chi tiền, cuối kỳ lập thuế và báo cáo tài chính.',
    stages: [
      { title: 'Mua hàng', hint: 'Đề nghị, báo giá NCC, đặt hàng, nhận hoá đơn, nhập kho', nodes: ['purchase/flow', 'purchase/requests', 'purchase/supplier-quotes', 'purchase/orders', 'purchase/invoices'] },
      { title: 'Kho', hint: 'Nhập, xuất, kiểm kê, tính giá', nodes: ['inventory/flow', 'inventory/stock-summary'] },
      { title: 'Bán hàng', hint: 'Báo giá, đơn hàng, giao hàng, hoá đơn', nodes: ['sales/flow', 'sales/orders', 'sales/deliveries', 'sales/invoices'] },
      { title: 'Tiền và công nợ', hint: 'Thu khách hàng, trả nhà cung cấp', nodes: ['cash/flow', 'ar/flow', 'ap/flow'] },
      { title: 'Cuối kỳ', hint: 'Khấu hao, giá thành, thuế, khoá sổ', nodes: ['assets/flow', 'costing/flow', 'tax/flow', 'gl/flow'] },
    ],
    reports: ['gl/fs-b01', 'gl/fs-b02', 'gl/fs-b03', 'gl/trial-balance', 'overview/todo', 'overview/approvals', 'overview/approval-delegations'],
    catalogs: ['sys/approval-rules'],
  },
  gl: {
    intro: 'Khai báo hệ thống tài khoản và số dư đầu kỳ, ghi phiếu kế toán, thực hiện bút toán cuối kỳ rồi khoá sổ và lập báo cáo tài chính.',
    stages: [
      { title: 'Khai báo ban đầu', hint: 'Làm một lần khi bắt đầu dùng', nodes: ['gl/accounts', 'gl/opening', 'gl/jobs', 'gl/expense-items'] },
      { title: 'Ghi nhận nghiệp vụ', hint: 'Phiếu kế toán, chứng từ lập lặp lại', nodes: ['gl/journal-vouchers', 'gl/recurring-vouchers', 'gl/post-batch'] },
      { title: 'Cuối kỳ', hint: 'Kết chuyển, đánh lại số, kiểm tra rồi khoá kỳ', nodes: ['gl/close-checklist', 'gl/period-end', 'gl/renumber', 'gl/periods'] },
      { title: 'Báo cáo tài chính', nodes: ['gl/trial-balance', 'gl/fs-b01', 'gl/fs-b02', 'gl/fs-b03', 'gl/fs-b09'] },
    ],
    reports: ['gl/general-journal', 'gl/account-ledger', 'gl/fx-ledger', 'gl/capital-ledger', 'gl/register', 'gl/t-account', 'gl/summary-stat', 'gl/budget-compare', 'gl/ratios', 'gl/mgmt-reports'],
    catalogs: ['gl/employees', 'gl/stat-codes', 'gl/budgets'],
  },
  cash: {
    intro: 'Nhân viên lập đề nghị thu / chi hoặc tạm ứng; kế toán lập phiếu thu, chi, giấy báo; định kỳ đối chiếu sao kê, kiểm kê quỹ và xem số dư.',
    stages: [
      { title: 'Đề nghị, phê duyệt', hint: 'Đề nghị thu chi, tạm ứng — gửi duyệt nhiều cấp', nodes: ['cash/requests', 'cash/advances', 'overview/approvals'] },
      { title: 'Thu, chi tiền', hint: 'Tiền mặt và ngân hàng', nodes: ['cash/receipts', 'cash/payments', 'cash/bank-credit', 'cash/bank-debit', 'cash/payment-orders'] },
      { title: 'Đối chiếu, kiểm kê', hint: 'Sao kê ngân hàng, kiểm kê quỹ, tỷ giá xuất quỹ ngoại tệ', nodes: ['cash/bank-reconcile', 'cash/cash-count', 'cash/bank-confirm', 'cash/fx-out-rate'] },
      { title: 'Sổ, số dư', nodes: ['cash/cash-book', 'cash/bank-book', 'cash/balances', 'cash/daily-balances', 'cash/forecast'] },
    ],
    reports: ['cash/journal-receipts', 'cash/journal-payments', 'cash/account-daily', 'cash/loans', 'cash/loan-schedule', 'cash/lendings', 'cash/lending-schedule'],
    catalogs: ['cash/bank-accounts', 'cash/currencies', 'cash/loan-contracts', 'cash/lending-contracts', 'cash/recurring'],
  },
  ar: {
    intro: 'Hoá đơn bán ghi nhận công nợ; thu tiền đối trừ theo hoá đơn; theo dõi hạn mức, tuổi nợ, nhắc nợ; cuối kỳ đối chiếu và trích lập dự phòng.',
    stages: [
      { title: 'Phát sinh công nợ', nodes: ['sales/invoices', 'sales/returns'] },
      { title: 'Thu tiền, đối trừ', nodes: ['cash/receipt-from-invoices', 'ar/settlements', 'ar/offset'] },
      { title: 'Kiểm soát, nhắc nợ', nodes: ['ar/credit', 'ar/aging', 'ar/reminders'] },
      { title: 'Cuối kỳ', hint: 'Đối chiếu, dự phòng nợ khó đòi, xoá nợ', nodes: ['ar/confirmations', 'ar/provision', 'ar/write-offs'] },
    ],
    reports: ['ar/balances', 'ar/ledger', 'ar/fx-ledger', 'ar/invoice-payments', 'ar/aging-other'],
    catalogs: ['ar/customers', 'ar/partner-groups', 'ar/opening-invoices'],
  },
  ap: {
    intro: 'Hoá đơn mua ghi nhận công nợ; lập đề xuất thanh toán theo hạn; chi tiền đối trừ theo hoá đơn; cuối kỳ đối chiếu với nhà cung cấp.',
    stages: [
      { title: 'Phát sinh công nợ', nodes: ['purchase/invoices', 'purchase/costs', 'purchase/returns'] },
      { title: 'Đề xuất thanh toán', hint: 'Chọn hoá đơn đến hạn', nodes: ['ap/payment-proposal'] },
      { title: 'Trả tiền, đối trừ', nodes: ['cash/payment-from-invoices', 'cash/payment-orders', 'ap/settlements', 'ap/offset'] },
      { title: 'Đối chiếu', nodes: ['ap/confirmations'] },
    ],
    reports: ['ap/balances', 'ap/ledger', 'ap/fx-ledger', 'ap/aging', 'ap/invoice-payments'],
    catalogs: ['ap/suppliers', 'ap/partner-groups', 'ap/opening-invoices'],
  },
  sales: {
    intro: 'Báo giá → hợp đồng / đơn đặt hàng → hoá đơn bán (xuất kho, phát hành hoá đơn điện tử) → thu tiền. Hàng bị trả lại lập theo hoá đơn gốc. Đơn, hoá đơn gắn hợp đồng để theo dõi giá trị đã thực hiện.',
    stages: [
      { title: 'Báo giá', nodes: ['sales/quotes'] },
      { title: 'Hợp đồng, đơn đặt hàng', hint: 'Kiểm tra hạn mức nợ, tồn kho', nodes: ['sales/contracts', 'sales/orders'] },
      { title: 'Bán hàng hiện trường', hint: 'Nhân viên ghé điểm bán theo tuyến trên điện thoại /ban: vào điểm theo vị trí, ảnh, đặt hàng, thu tiền, khảo sát, chụp trưng bày, đề nghị trả hàng, đề xuất điểm mới; giám sát xem bản đồ, ghé cùng chấm điểm, chấm trưng bày, chỉ số; thưởng trưng bày trừ hoá đơn kế tiếp; bán trên xe: xuất lên xe, bán lập hoá đơn tại điểm, quyết toán cuối ngày; bán qua nhà phân phối: đơn điểm bán chuyển nhà phân phối giao, nhận hàng, tồn, gợi ý đặt hàng, quyết toán hỗ trợ trừ hoá đơn; giao hàng: phân người giao, xác nhận số khách nhận trên điện thoại, nhập lại phần thiếu; thủ quỹ ghi sổ phiếu thu', nodes: ['sales/dms-visits', 'sales/dms-deliveries', 'sales/dms-monitor', 'sales/dms-kpi', 'sales/dms-surveys', 'sales/dms-display', 'sales/dms-vans', 'sales/dms-distributors', 'sales/dms-npp', 'sales/dms-npp-report', 'sales/dms-outlets', 'sales/dms-setup'] },
      { title: 'Hoá đơn bán', hint: 'Xuất kho, hoá đơn điện tử; hoá đơn xuất ngoài phần mềm → nhập từ XML', nodes: ['sales/invoices', 'sales/einvoices', 'sales/xml-import'] },
      { title: 'Trả lại, giảm giá', nodes: ['sales/returns', 'sales/allowances'] },
      { title: 'Thu tiền', nodes: ['sales/collect', 'ar/settlements'] },
    ],
    reports: ['sales/charts', 'sales/register', 'sales/order-profit', 'sales/journal', 'sales/order-progress', 'sales/order-journey', 'sales/promotion-sales', 'ar/balances', 'ar/invoice-payments'],
    catalogs: ['sales/customers', 'sales/items', 'sales/price-lists', 'sales/pricing', 'sales/promotions', 'sales/einvoice-settings'],
  },
  purchase: {
    intro: 'Gợi ý đặt hàng theo tồn kho → đơn mua → hoá đơn mua (nhập kho, nhập từ XML) → chi phí mua phân bổ vào giá kho → trả tiền.',
    stages: [
      { title: 'Lên nhu cầu', nodes: ['purchase/reorder', 'purchase/mrp'] },
      { title: 'Hợp đồng, đơn mua hàng', nodes: ['purchase/contracts', 'purchase/orders'] },
      { title: 'Hoá đơn mua', hint: 'Nhập kho, nhập từ tệp XML / Excel; hàng về trước → nhận hoá đơn sau', nodes: ['purchase/input-invoices', 'purchase/invoices', 'purchase/invoice-receipts', 'purchase/xml-import', 'purchase/excel-import', 'purchase/returns'] },
      { title: 'Chi phí mua, giảm giá', hint: 'Vận chuyển, bốc xếp phân bổ vào giá; nhà cung cấp giảm giá', nodes: ['purchase/costs', 'purchase/allowances', 'purchase/cost-import'] },
      { title: 'Trả tiền', nodes: ['ap/payment-proposal', 'cash/payment-from-invoices'] },
    ],
    reports: ['purchase/charts', 'purchase/register', 'purchase/journal', 'purchase/order-progress', 'purchase/order-journey', 'purchase/prices', 'ap/balances'],
    catalogs: ['purchase/suppliers', 'purchase/price-lists', 'purchase/items'],
  },
  inventory: {
    intro: 'Nhập kho, xuất kho, chuyển kho; định kỳ kiểm kê; cuối kỳ tính giá xuất kho rồi xem tổng hợp nhập xuất tồn.',
    stages: [
      { title: 'Nhập kho', nodes: ['inventory/receipts', 'inventory/receipt-scans', 'inventory/opening'] },
      { title: 'Xuất, chuyển kho', hint: 'Xuất NVL theo lệnh sản xuất', nodes: ['inventory/issues', 'inventory/transfers', 'inventory/production-orders', 'inventory/assembly', 'inventory/subcontract'] },
      { title: 'Kiểm tra chất lượng', hint: 'Kết luận hàng nhập, xử lý hàng không đạt, thu hồi lô', nodes: ['inventory/quality', 'inventory/quality-checks', 'inventory/spc', 'inventory/ncr', 'inventory/recalls'] },
      { title: 'Kiểm kê, vị trí', hint: 'Xếp hàng vào ngăn / kệ', nodes: ['inventory/stocktakes', 'inventory/cycle-count', 'inventory/bin-moves'] },
      { title: 'Kho theo việc', hint: 'Máy cầm tay: nhận theo đơn mua, cất có gợi ý vị trí; soạn theo đơn bán / điều chuyển / lệnh sản xuất, đóng gói, giao; bổ sung ô soạn, đếm tại vị trí; điều hành, năng suất', nodes: ['inventory/wms-work', 'inventory/wms-pick', 'inventory/wms-board', 'inventory/wms-setup'] },
      { title: 'Tính giá xuất', hint: 'Bình quân, FIFO, đích danh; dự phòng giảm giá', nodes: ['inventory/recalc-cost', 'inventory/provision'] },
    ],
    reports: ['inventory/charts', 'inventory/stock-summary', 'inventory/stock-by-account', 'inventory/item-ledger', 'inventory/by-warehouse', 'inventory/lot-expiry', 'inventory/lot-trace', 'inventory/serials', 'inventory/slow-moving', 'inventory/bin-stock'],
    catalogs: ['inventory/items', 'inventory/item-groups', 'inventory/warehouses', 'inventory/bins', 'inventory/excel-import'],
  },
  costing: {
    intro: 'Khai định mức nguyên vật liệu, lập lệnh sản xuất, xuất NVL theo lệnh, báo hoàn thành; cuối kỳ tập hợp chi phí, tính giá thành và nhập kho thành phẩm theo SL hoàn thành.',
    stages: [
      { title: 'Định mức', nodes: ['costing/boms', 'costing/material-plan'] },
      { title: 'Hoạch định', hint: 'Dự báo, đơn bán → kế hoạch sản xuất → lệnh, mua dự kiến', nodes: ['costing/mrp-forecasts', 'costing/production-plan', 'costing/mrp'] },
      { title: 'Lệnh sản xuất', hint: 'Định mức NVL, báo hoàn thành', nodes: ['costing/production-orders', 'costing/operations', 'costing/defects', 'costing/shopfloor', 'costing/worker-output', 'costing/oee', 'costing/toll-orders', 'inventory/plant-transfers'] },
      { title: 'Xuất NVL', nodes: ['costing/issues'] },
      { title: 'Nhập thành phẩm', nodes: ['costing/receipts'] },
      { title: 'Tính giá thành', hint: 'Kết chuyển chi phí, đánh giá dở dang', nodes: ['costing/period-end', 'costing/run'] },
    ],
    reports: ['costing/cost-card', 'costing/cost-ledger', 'costing/material-usage', 'costing/history'],
  },
  assets: {
    intro: 'Ghi tăng tài sản, công cụ dụng cụ; hằng tháng tính khấu hao, phân bổ; định kỳ kiểm kê; ghi giảm khi thanh lý.',
    stages: [
      { title: 'Ghi tăng', nodes: ['assets/fixed', 'assets/tools'] },
      { title: 'Khấu hao, phân bổ', hint: 'Hằng tháng', nodes: ['assets/period-end'] },
      { title: 'Kiểm kê', nodes: ['assets/counts'] },
    ],
    reports: ['assets/register', 'assets/usage', 'assets/construction-ledger', 'assets/schedule', 'assets/movement', 'assets/by-department'],
  },
  tax: {
    intro: 'Bảng kê hoá đơn bán ra / mua vào → đối chiếu với sổ cái → khấu trừ thuế cuối kỳ → lập tờ khai → nộp thuế.',
    stages: [
      { title: 'Bảng kê', nodes: ['tax/vat-out', 'tax/vat-in'] },
      { title: 'Đối chiếu', nodes: ['tax/vat-reconcile', 'tax/noncash'] },
      { title: 'Khấu trừ cuối kỳ', nodes: ['tax/period-end'] },
      { title: 'Tờ khai', nodes: ['tax/vat-return', 'tax/vat-reduction', 'tax/cit', 'tax/cit-annual'] },
      { title: 'Nộp thuế', nodes: ['tax/payments'] },
    ],
    reports: ['tax/calendar', 'tax/no-invoice', 'tax/contractor', 'tax/excise', 'tax/resource'],
  },
  payroll: {
    intro: 'Khai bộ phận → tài khoản chi phí; nhận bảng lương, chi phí nhân sự từ HRM và hạch toán; trả lương, nộp bảo hiểm, thuế TNCN.',
    stages: [
      { title: 'Khai báo', nodes: ['payroll/mappings', 'payroll/hr-cost-mappings'] },
      { title: 'Hạch toán', hint: 'Nhận từ HRM', nodes: ['payroll/batches', 'payroll/hr-costs'] },
      { title: 'Trả lương, nộp', nodes: ['payroll/payments'] },
    ],
    reports: ['payroll/summary', 'payroll/ledger-334'],
  },
  project: {
    intro: 'Khai dự án / vụ việc, lập dự toán và ngân sách; chứng từ ghi theo vụ việc; theo dõi tiến độ, lãi lỗ và so sánh với ngân sách.',
    stages: [
      { title: 'Khai dự án', nodes: ['project/list'] },
      { title: 'Dự toán, ngân sách', nodes: ['project/estimates', 'project/budgets'] },
      { title: 'Theo dõi', nodes: ['project/progress', 'project/summary', 'project/budget-compare'] },
    ],
  },
};

function go(key: string) {
  window.location.hash = '#/' + key;
}

function Node({ k }: { k: string }) {
  const s = screenByKey(k);
  if (!s) {
    console.warn('Sơ đồ quy trình: không có màn', k);
    return null;
  }
  const ok = !s.perm || can(s.perm);
  return (
    <button className="pf-node" disabled={!ok} onClick={() => go(k)} title={ok ? s.title : `${s.title} — chưa được cấp quyền`}>
      <span className="pf-ico">{screenIcon(s, 16)}</span>
      <span>{s.title}</span>
    </button>
  );
}

export function ProcessFlowScreen({ module }: { module: ModuleKey }) {
  const f = FLOWS[module];
  if (!f) return <div className="empty">Phân hệ này chưa có sơ đồ quy trình.</div>;
  return (
    <div className="page-pad pf">
      <div className="card">
        <div className="card-title">Quy trình nghiệp vụ</div>
        <p className="muted pf-intro">{f.intro}</p>
        <div className="pf-stages">
          {f.stages.filter((st) => st.nodes.some((k) => !screenHidden(k))).map((st, i) => (
            <div className="pf-step" key={st.title}>
              {i > 0 && (
                <div className="pf-arrow" aria-hidden>
                  <ArrowRight size={20} className="pf-arrow-h" />
                  <ArrowDown size={20} className="pf-arrow-v" />
                </div>
              )}
              <div className="pf-stage">
                <div className="pf-stage-head">
                  <span className="pf-no">{i + 1}</span>
                  <b>{st.title}</b>
                </div>
                {st.hint && <small className="muted">{st.hint}</small>}
                <div className="pf-nodes">
                  {st.nodes.filter((k) => !screenHidden(k)).map((k) => <Node key={k} k={k} />)}
                </div>
              </div>
            </div>
          ))}
        </div>
      </div>
      {f.reports?.some((k) => !screenHidden(k)) && (
        <div className="card">
          <div className="card-title">Báo cáo, sổ sách</div>
          <div className="pf-chips">{f.reports.filter((k) => !screenHidden(k)).map((k) => <Node key={k} k={k} />)}</div>
        </div>
      )}
      {f.catalogs?.some((k) => !screenHidden(k)) && (
        <div className="card">
          <div className="card-title">Danh mục, khai báo</div>
          <div className="pf-chips">{f.catalogs.filter((k) => !screenHidden(k)).map((k) => <Node key={k} k={k} />)}</div>
        </div>
      )}
    </div>
  );
}
