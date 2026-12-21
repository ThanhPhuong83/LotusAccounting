import type { ReactElement, ReactNode } from 'react';
import {
  BookOpen, Boxes, ChartColumnBig, Briefcase, Building2, Calculator, ChartNoAxesCombined, FileInput, FileText, FileOutput, Handshake, LayoutDashboard, PackagePlus, Receipt,
  Settings, ShoppingCart, Sparkles, Star, Users, Wallet,
} from 'lucide-react';
import { Overview } from './Overview';
import { TodoScreen } from './TodoPanel';
import { VoucherScreen } from './VoucherScreen';
import { AccountsScreen } from './AccountsScreen';
import { CatalogScreen } from './CatalogScreen';
import { commissionRuleCatalog, partnerCatalog, bankCatalog, jobCatalog, companyCatalog, userCatalog, roleCatalog, itemCatalog, itemGroupCatalog, warehouseCatalog, assetCatalog, payrollMappingCatalog, hrCostMappingCatalog, loanCatalog, lendingCatalog, partnerGroupCatalog, cashRecurringCatalog, promotionCatalog, consolidationLinkCatalog, expenseItemCatalog, statCodeCatalog, riskyTaxpayerCatalog, wipOpeningCatalog, einvoiceSeriesCatalog, standardCostCatalog, mrpForecastCatalog, warehouseBinCatalog } from './catalogs';
import { ExpenseItemReportScreen } from './reports/ExpenseItemReportScreen';
import { PromotionSalesScreen } from './trade/PromotionSalesScreen';
import { BudgetCompareScreen, BudgetScreen, ProjectSummaryScreen } from './project/ProjectScreens';
import { ActivityScreen, CrmOverviewScreen, PipelineScreen } from './crm/CrmScreens';
import { ApiKeyScreen, HrCostBatchScreen, PayrollBatchScreen } from './payroll/PayrollScreens';
import { EInvoiceScreen, EInvoiceSettingsScreen } from './einvoice/EInvoiceScreens';
import { EInvoiceStockScreen } from './einvoice/EInvoiceStockScreen';
import { EInvoiceSummaryScreen } from './einvoice/EInvoiceSummaryScreen';
import { EInvoiceTaxNoticeScreen } from './einvoice/EInvoiceTaxNoticeScreen';
import { EInvoiceRegistrationScreen } from './einvoice/EInvoiceRegistrationScreen';
import { EInvoiceErrorNoticeScreen } from './einvoice/EInvoiceErrorNoticeScreen';
import { EInvoiceErrorListScreen } from './einvoice/EInvoiceErrorListScreen';
import { EInvoiceMonitorScreen } from './einvoice/EInvoiceMonitorScreen';
import { EInvoiceConnectionScreen } from './einvoice/EInvoiceConnectionScreen';
import { MailSettingsScreen } from './system/MailSettingsScreen';
import { SmsSettingsScreen } from './system/SmsSettingsScreen';
import { ModulesScreen } from './system/ModulesScreen';
import { ApprovalReminderScreen } from './system/ApprovalReminderScreen';
import { IntegrationScreen } from './system/IntegrationScreen';
import { IssueScreen } from './system/IssueScreen';
import { PersonalDataScreen } from './system/PersonalDataScreen';
import { ImportScreen } from './system/ImportScreen';
import { ImportHistoryScreen } from './system/ImportHistoryScreen';
import { AssistantScreen } from './assistant/AssistantScreen';
import { CitAnnualScreen } from './tax/CitAnnualScreen';
import { RelatedPartyScreen } from './tax/RelatedPartyScreen';
import { VatReductionScreen } from './tax/VatReductionScreen';
import { TaxPaymentScreen } from './tax/TaxPaymentScreen';
import { ExciseScreen, ResourceTaxScreen } from './tax/TaxOtherScreens';
import { MgmtReportScreen } from './reports/MgmtReportScreen';
import { LoanScheduleScreen } from './cash/LoanScheduleScreen';
import { CombinedFinancialScreen } from './period/CombinedFinancialScreen';
import { TAccountScreen } from './reports/TAccountScreen';
import { BankReconScreen } from './cash/BankReconScreen';
import { PaymentOrderScreen } from './cash/PaymentOrderScreen';
import { PurchaseCostImportScreen, TradeImportScreen, VoucherImportScreen } from './cash/VoucherImportScreen';
import { CashCountScreen } from './cash/CashCountScreen';
import { BankConfirmScreen } from './cash/BankConfirmScreen';
import { RecurringVoucherScreen } from './gl/RecurringVoucherScreen';
import { AssemblyScreen } from './inventory/AssemblyScreen';
import { SubcontractScreen } from './inventory/SubcontractScreen';
import { QcScreen } from './inventory/QcScreen';
import { LotTraceScreen, RecallScreen } from './inventory/LotScreens';
import { PurchaseXmlScreen } from './purchase/PurchaseXmlScreen';
import { ReceiptScanScreen } from './trade/ReceiptScanScreen';
import { DeferredRevenueScreen } from './period/DeferredRevenueScreen';
import { SegmentProfitScreen } from './reports/SegmentProfitScreen';
import { SerialScreen, WarrantyScreen } from './trade/SerialScreens';
import { CommissionScreen } from './trade/CommissionScreen';
import { MaintenanceScheduleScreen, ServiceContractScreen } from './trade/ServiceContractScreens';
import { AssetScheduleScreen, CostingScreen, FinancialNotesScreen, FinancialStatementScreen, PeriodEndScreen, VatListScreen, VatReturnScreen } from './period/PeriodEndScreens';
import { TradeScreen } from './trade/TradeScreen';
import { OrderScreen } from './trade/OrderScreen';
import { CostCardScreen, ProductionCostLedgerScreen } from './costing/CostBookScreens';
import { FxLedgerScreen } from './reports/FxLedgerScreen';
import { ProductionOrderScreen } from './costing/ProductionOrderScreen';
import { MrpScreen } from './costing/MrpScreen';
import { ProductionPlanScreen } from './costing/ProductionPlanScreen';
import { OperationsScreen } from './costing/OperationsScreen';
import { PlantScreen } from './costing/PlantScreen';
import { DefectScreen } from './costing/DefectScreen';
import { ShopfloorScreen } from './costing/ShopfloorScreen';
import { OeeScreen } from './costing/OeeScreen';
import { WorkerOutputScreen } from './costing/WorkerOutputScreen';
import { QcCheckScreen } from './inventory/QcCheckScreen';
import { NcrScreen } from './inventory/NcrScreen';
import { SpcScreen } from './inventory/SpcScreen';
import { TollOrderScreen } from './costing/TollOrderScreen';
import { PlantTransferScreen } from './inventory/PlantTransferScreen';
import { CloseChecklistScreen } from './period/CloseChecklistScreen';
import { IntraScreen } from './period/IntraScreen';
import { AccessControlScreen } from './system/AccessControlScreen';
import { OrderCostingScreen } from './costing/OrderCostingScreen';
import { CostVarianceScreen } from './costing/CostVarianceScreen';
import { ContractScreen } from './trade/ContractScreen';
import { InvoiceReceiptScreen } from './trade/InvoiceReceiptScreen';
import { PurchaseDashboard, SalesDashboard } from './trade/TradeDashboard';
import { InputInvoiceScreen } from './trade/InputInvoiceScreen';
import { SalePricingScreen } from './trade/SalePricingScreen';
import { SalesXmlScreen } from './trade/SalesXmlScreen';
import { InventoryDashboard } from './trade/InventoryDashboard';
import { ReportEngineScreen } from './reports/ReportEngineScreen';
import { OrderProgressScreen } from './trade/OrderProgressScreen';
import { OrderJourneyScreen } from './trade/OrderJourneyScreen';
import { AvailabilityScreen } from './trade/AvailabilityScreen';
import { PurchasePriceScreen, ReorderScreen } from './purchase/PurchaseScreens';
import { SupplierEvaluationScreen } from './purchase/SupplierEvaluationScreen';
import { RebateScreen } from './trade/RebateScreens';
import { SlowMovingScreen, StockByWarehouseScreen, StocktakeScreen } from './inventory/StockScreens';
import { CycleCountScreen } from './inventory/CycleCountScreen';
import { BinMoveScreen, BinStockScreen } from './inventory/BinScreens';
import { WmsSetupScreen, WmsWorkScreen } from './inventory/WmsScreens';
import { DmsOutletsScreen, DmsSetupScreen, DmsVisitsScreen } from './trade/DmsScreens';
import { DmsKpiScreen, DmsMonitorScreen, DmsSurveysScreen } from './trade/DmsMonitorScreens';
import { DmsDisplayScreen } from './trade/DmsDisplayScreens';
import { DmsVanScreen } from './trade/DmsVanScreens';
import { DmsDeliveriesScreen } from './trade/DmsDeliveries';
import { DmsDistributorScreen, DmsNppPortalScreen, DmsNppReportScreen } from './trade/DmsNppScreens';
import { WmsPickScreen } from './inventory/WmsPickScreen';
import { WmsBoardScreen } from './inventory/WmsBoardScreen';
import { BomScreen } from './costing/BomScreen';
import { CustomsNormScreen } from './costing/CustomsNormScreen';
import { CustomsSettlementScreen } from './costing/CustomsSettlementScreen';
import { CostHistoryScreen, MaterialPlanScreen, MaterialUsageScreen } from './costing/CostingExtraScreens';
import { AssetCountScreen, AssetMovementScreen, AssetRegisterScreen, AssetUsageScreen, DepreciationByDepartmentScreen } from './assets/AssetExtraScreens';
import { MaintenanceScreen } from './assets/MaintenanceScreen';
import { CitScreen, NoInvoicePurchaseScreen, NonCashPaymentScreen, TaxCalendarScreen, VatReconcileScreen } from './tax/TaxExtraScreens';
import { PayrollPaymentScreen, PayrollSummaryScreen } from './payroll/PayrollPaymentScreens';
import { EmployeeSummaryScreen, PayslipSheetScreen, PitWithholdingScreen } from './payroll/PayrollEmployeeScreens';
import { TaxFilingScreen } from './tax/TaxFilingScreen';
import { RiskyPurchasesScreen } from './tax/RiskyPurchasesScreen';
import { ProjectEstimateScreen, ProjectProgressScreen } from './project/ProjectExtraScreens';
import { ConstructionScreen } from './project/ConstructionScreen';
import { CustomerSegmentScreen, SalesPerformanceScreen } from './crm/CrmExtraScreens';
import { ContactsScreen } from './crm/CrmContactScreens';
import { LeadsScreen } from './crm/CrmLeadScreens';
import { PipelinesScreen } from './crm/CrmPipelineScreens';
import { CrmTeamsScreen } from './crm/CrmTeamScreens';
import { CasesScreen } from './crm/CrmCaseScreens';
import { Customer360Screen } from './crm/Crm360Screen';
import { CareRulesScreen } from './crm/CrmCareScreens';
import { TargetsScreen } from './crm/CrmTargetScreens';
import { CampaignsScreen } from './crm/CrmMarketingScreens';
import { AnomalyScreen, InsightScreen } from './assistant/AiExtraScreens';
import { AiAdminScreen } from './assistant/AiAdminScreen';
import { AiMyMachineScreen } from './assistant/AiMyMachineScreen';
import { AgentScreen } from './assistant/AgentScreen';
import { AuditLogScreen, BackupScreen, CompanySettingsScreen } from './system/SystemExtraScreens';
import { ChangeLogScreen } from './system/ChangeLogScreen';
import { ErrorLogScreen } from './system/ErrorLogScreen';
import { OpsScreen } from './system/OpsScreen';
import { AttachmentUsageScreen } from './system/AttachmentUsageScreen';
import { PriceListScreen } from './trade/PriceListScreen';
import { ItemLedgerScreen, LotExpiryScreen, OpeningStockScreen, RecalcCostScreen, StockByAccountScreen, StockSummaryScreen, TradeRegisterScreen } from './trade/InventoryScreens';
import { OpeningBalanceScreen } from './OpeningBalanceScreen';
import { CurrencyScreen } from './CurrencyScreen';
import { PeriodsScreen } from './PeriodsScreen';
import { TrialBalanceScreen } from './reports/TrialBalanceScreen';
import { LedgerScreen } from './reports/LedgerScreen';
import { RegisterScreen } from './reports/RegisterScreen';
import { JournalScreen } from './reports/JournalScreen';
import { PartnerBalanceScreen } from './reports/PartnerBalanceScreen';
import { DebtAgingScreen, OpeningInvoiceScreen } from './reports/DebtAgingScreen';
import { DebtSettlementScreen, InvoicePaymentScreen } from './reports/DebtSettlementScreens';
import { CreditScreen } from './reports/CreditScreen';
import { CashForecastScreen } from './reports/CashForecastScreen';
import { ConfirmationScreen, OffsetScreen, ProvisionScreen, ReminderLogScreen } from './ar/ReceivableScreens';
import { WriteOffScreen } from './ar/WriteOffScreen';
import { InventoryProvisionScreen } from './inventory/InventoryProvisionScreen';
import { PaymentProposalScreen } from './ap/PayableScreens';
import { AccountSummaryScreen, ContraSummaryScreen, CtgsScreen, PlByJobScreen, PostBatchScreen, RenumberScreen, ReversalScreen } from './gl/GeneralScreens';
import { RatioScreen } from './analysis/RatioScreen';
import { AccountDailyScreen, CashBalanceScreen, CashDailyScreen, LendingReportScreen, CashFromInvoicesScreen, CashJournalScreen, CashPrintBatchScreen, CashRequestScreen, LoanReportScreen } from './cash/CashScreens';
import { FxOutRateScreen } from './cash/FxOutRateScreen';
import { AdvanceScreen } from './cash/AdvanceScreen';
import { FLOWS, ProcessFlowScreen } from './ProcessFlow';
import { ApprovalDelegationScreen, ApprovalRuleScreen, ApprovalScreen } from './system/ApprovalScreens';
import { TradeJournalScreen } from './trade/TradeJournalScreen';
import { ContractorTaxScreen } from './tax/ContractorTaxScreen';
import { SupportSettingsScreen } from './system/SupportSettingsScreen';
import { LoginSessionsScreen } from './system/LoginSessionsScreen';
import { ReportCenterScreen } from './reports/ReportCenterScreen';
import { ReportSettingsScreen } from './reports/ReportSettingsScreen';
import { CustomReportsScreen } from './reports/CustomReportsScreen';
import { BiDashboardScreen } from './reports/BiDashboardScreen';
import { LegalDocumentsScreen, LegalParamsScreen } from './system/LegalScreens';

export type ModuleKey = 'overview' | 'fav' | 'report' | 'gl' | 'cash' | 'ar' | 'ap' | 'sys' | 'sales' | 'purchase' | 'inventory' | 'costing' | 'assets' | 'tax' | 'project' | 'crm' | 'payroll' | 'analysis' | 'ai' | 'invoice';

export type ModuleDef = { key: ModuleKey; title: string; icon: ReactNode; soon?: string };

export type ScreenDef = {
  key: string;
  title: string;
  module: ModuleKey;
  group: string;
  perm?: string;
  keywords?: string;
  /** Biểu tượng riêng (mục menu dựng từ phân hệ, vd nhóm báo cáo); không có thì theo khoá / nhóm (screenIcons). */
  icon?: ReactElement<{ size?: number }>;
  render: () => ReactNode;
};

const ic = 20;
export const MODULES: ModuleDef[] = [
  { key: 'fav', title: 'Hay dùng', icon: <Star size={ic} /> },
  { key: 'overview', title: 'Tổng quan', icon: <LayoutDashboard size={ic} /> },
  { key: 'report', title: 'Báo cáo', icon: <ChartColumnBig size={ic} /> },
  { key: 'gl', title: 'Tổng hợp', icon: <BookOpen size={ic} /> },
  { key: 'cash', title: 'Tiền', icon: <Wallet size={ic} /> },
  { key: 'ar', title: 'Phải thu', icon: <FileInput size={ic} /> },
  { key: 'ap', title: 'Phải trả', icon: <FileOutput size={ic} /> },
  { key: 'sales', title: 'Bán hàng', icon: <ShoppingCart size={ic} /> },
  { key: 'purchase', title: 'Mua hàng', icon: <PackagePlus size={ic} /> },
  { key: 'invoice', title: 'Hoá đơn', icon: <FileText size={ic} /> },
  { key: 'inventory', title: 'Tồn kho', icon: <Boxes size={ic} /> },
  { key: 'costing', title: 'Giá thành', icon: <Calculator size={ic} /> },
  { key: 'assets', title: 'Tài sản', icon: <Building2 size={ic} /> },
  { key: 'tax', title: 'Thuế', icon: <Receipt size={ic} /> },
  { key: 'payroll', title: 'Tiền lương', icon: <Users size={ic} /> },
  { key: 'project', title: 'Dự án', icon: <Briefcase size={ic} /> },
  { key: 'crm', title: 'Khách hàng (CRM)', icon: <Handshake size={ic} /> },
  { key: 'analysis', title: 'Phân tích tài chính', icon: <ChartNoAxesCombined size={ic} /> },
  { key: 'ai', title: 'Trợ lý AI', icon: <Sparkles size={ic} /> },
  { key: 'sys', title: 'Hệ thống', icon: <Settings size={ic} /> },
];

/**
 * Chức năng người dùng bị giới hạn phạm vi dữ liệu (kho / bộ phận / dự án — 164) được dùng: API đã lọc danh sách và kiểm khi ghi.
 * Chức năng khác (sổ sách, báo cáo tổng hợp, thuế, giá thành…) chỉ dành cho người không giới hạn.
 */
export const SCOPED_SCREENS = new Set([
  'report/center', 'sys/issues',
  'overview/approvals', 'gl/journal-vouchers', 'cash/receipts', 'cash/payments', 'cash/bank-credit', 'cash/bank-debit', 'cash/requests',
  'sales/quotes', 'sales/orders', 'sales/order-journey', 'sales/deliveries', 'sales/invoices', 'sales/returns', 'sales/allowances',
  'purchase/requests', 'purchase/supplier-quotes', 'purchase/orders', 'purchase/order-journey', 'purchase/invoices', 'purchase/costs', 'purchase/allowances', 'purchase/returns',
  'inventory/receipts', 'inventory/issues', 'inventory/transfers', 'inventory/stock-summary', 'inventory/item-ledger',
  'costing/issues', 'costing/receipts',
]);

export const SCREENS: ScreenDef[] = [
  { key: 'overview', title: 'Tổng quan', module: 'overview', group: 'Tổng quan', perm: 'report.view', keywords: 'dashboard', render: () => <Overview /> },
  { key: 'overview/todo', title: 'Việc cần làm', module: 'overview', group: 'Tổng quan', perm: 'voucher.view', keywords: 'viec can lam nhac viec den han qua han ton dong hom nay', render: () => <TodoScreen /> },
  { key: 'overview/approvals', title: 'Phê duyệt chứng từ', module: 'overview', group: 'Tổng quan', perm: 'voucher.view', keywords: 'phe duyet duyet chung tu cho toi duyet gui duyet tu choi thu hoi nhieu cap workflow', render: () => <ApprovalScreen /> },
  { key: 'overview/approval-delegations', title: 'Uỷ quyền phê duyệt', module: 'overview', group: 'Tổng quan', perm: 'voucher.view', keywords: 'uy quyen duyet thay vang nghi phep cong tac phe duyet', render: () => <ApprovalDelegationScreen /> },
  { key: 'overview/flow', title: 'Sơ đồ quy trình tổng thể', module: 'overview', group: 'Tổng quan', keywords: 'so do quy trinh nghiep vu luong chung tu huong dan', render: () => <ProcessFlowScreen module="overview" /> },
  // Sơ đồ quy trình ở đầu mỗi phân hệ (nhóm "Quy trình" đứng đầu menu trái).
  ...(Object.keys(FLOWS) as ModuleKey[]).filter((m) => m !== 'overview').map((m): ScreenDef => ({
    key: `${m}/flow`, title: `Quy trình ${moduleOf(m).title}`, module: m, group: 'Quy trình', keywords: 'so do quy trinh nghiep vu huong dan buoc',
    render: () => <ProcessFlowScreen module={m} />,
  })),

  // ---- Tổng hợp
  { key: 'gl/journal-vouchers', title: 'Phiếu kế toán', module: 'gl', group: 'Chứng từ', perm: 'voucher.view', keywords: 'pk but toan', render: () => <VoucherScreen type="PK" /> },
  { key: 'gl/recurring-vouchers', title: 'Chứng từ định kỳ', module: 'gl', group: 'Chứng từ', perm: 'voucher.view', keywords: 'but toan dinh ky lap lai hang thang thue nha phan bo mau chung tu lap tu dong', render: () => <RecurringVoucherScreen /> },
  { key: 'gl/post-batch', title: 'Chuyển các giao dịch vào sổ cái', module: 'gl', group: 'Chứng từ', perm: 'voucher.view', keywords: 'ghi so hang loat chung tu nhap', render: () => <PostBatchScreen /> },
  { key: 'gl/reversals', title: 'Bút toán huỷ', module: 'gl', group: 'Chứng từ', perm: 'voucher.view', keywords: 'dao but toan huy chung tu', render: () => <ReversalScreen /> },
  { key: 'gl/renumber', title: 'Đánh lại số chứng từ', module: 'gl', group: 'Chứng từ', perm: 'voucher.view', keywords: 'danh lai so chung tu sap xep so thu tu lien mach theo ngay', render: () => <RenumberScreen /> },
  { key: 'gl/print-batch', title: 'In phiếu kế toán tổng hợp', module: 'gl', group: 'Chứng từ', perm: 'voucher.view', keywords: 'in hang loat phieu ke toan pdf', render: () => <CashPrintBatchScreen defaultType="PK" /> },
  { key: 'gl/ctgs', title: 'Chứng từ ghi sổ, sổ đăng ký CTGS', module: 'gl', group: 'Sổ sách', perm: 'report.view', keywords: 's02a s02b chung tu ghi so', render: () => <CtgsScreen /> },
  { key: 'gl/summary-partner', title: 'Tổng hợp phát sinh theo đối tượng', module: 'gl', group: 'Lọc tìm số liệu', perm: 'report.view', keywords: 'khach hang nha cung cap cong no', render: () => <AccountSummaryScreen screenKey="gl/summary-partner" title="Tổng hợp phát sinh theo đối tượng" groupBy="partner" defaultAccount="131" requireAccount /> },
  { key: 'gl/summary-job', title: 'Tổng hợp phát sinh theo vụ việc', module: 'gl', group: 'Lọc tìm số liệu', perm: 'report.view', keywords: 'du an hop dong cong trinh', render: () => <AccountSummaryScreen screenKey="gl/summary-job" title="Tổng hợp phát sinh theo vụ việc" groupBy="job" defaultAccount="5111" requireAccount /> },
  { key: 'gl/summary-stat', title: 'Tổng hợp phát sinh theo mã thống kê', module: 'gl', group: 'Lọc tìm số liệu', perm: 'report.view', keywords: 'ma thong ke kenh ban khu vuc tieu chi rieng', render: () => <AccountSummaryScreen screenKey="gl/summary-stat" title="Tổng hợp phát sinh theo mã thống kê" groupBy="stat" defaultAccount="6" requireAccount /> },
  { key: 'gl/summary-sub', title: 'Bảng cân đối phát sinh các tiểu khoản của một tài khoản', module: 'gl', group: 'Lọc tìm số liệu', perm: 'report.view', keywords: 'tieu khoan tk chi tiet', render: () => <AccountSummaryScreen screenKey="gl/summary-sub" title="Cân đối phát sinh các tiểu khoản" groupBy="account" defaultAccount="112" requireAccount /> },
  { key: 'gl/contra-summary', title: 'Tổng hợp phát sinh theo tài khoản, tài khoản đối ứng', module: 'gl', group: 'Lọc tìm số liệu', perm: 'report.view', keywords: 'doi ung', render: () => <ContraSummaryScreen /> },
  { key: 'gl/account-balances', title: 'Báo cáo số dư tài khoản', module: 'gl', group: 'Lọc tìm số liệu', perm: 'report.view', keywords: 'so du cuoi ky tai ngay', render: () => <AccountSummaryScreen screenKey="gl/account-balances" title="Báo cáo số dư tài khoản" groupBy="account" defaultAccount="" closingOnly /> },
  { key: 'gl/general-journal', title: 'Sổ nhật ký chung', module: 'gl', group: 'Sổ sách', perm: 'report.view', render: () => <JournalScreen /> },
  { key: 'gl/account-ledger', title: 'Sổ chi tiết tài khoản', module: 'gl', group: 'Sổ sách', perm: 'report.view', keywords: 'so cai chu t', render: () => <LedgerScreen screenKey="gl/account-ledger" defaultAccount="1111" /> },
  { key: 'gl/fx-ledger', title: 'Sổ theo dõi thanh toán bằng ngoại tệ (S33-DN)', module: 'gl', group: 'Sổ sách', perm: 'report.view', keywords: 's33 ngoai te nguyen te ty gia usd 1122 1112', render: () => <FxLedgerScreen screenKey="gl/fx-ledger" defaultAccount="1122" title="SỔ THEO DÕI THANH TOÁN BẰNG NGOẠI TỆ" form="S33-DN" /> },
  { key: 'gl/capital-ledger', title: 'Sổ theo dõi chi tiết nguồn vốn kinh doanh (S44-DN)', module: 'gl', group: 'Sổ sách', perm: 'report.view', keywords: 's44 nguon von kinh doanh 411 von gop chu so huu thang du', render: () => <ProductionCostLedgerScreen book="s44" /> },
  { key: 'gl/register', title: 'Bảng kê chứng từ', module: 'gl', group: 'Lọc tìm số liệu', perm: 'report.view', keywords: 'loc tim so lieu', render: () => <RegisterScreen /> },
  { key: 'gl/expense-items', title: 'Khoản mục phí', module: 'gl', group: 'Danh mục', perm: 'cat.view', keywords: 'quan tri phi khoan muc chi phi ma phi', render: () => <CatalogScreen spec={expenseItemCatalog} /> },
  { key: 'gl/stat-codes', title: 'Mã thống kê', module: 'gl', group: 'Danh mục', perm: 'cat.view', keywords: 'ma thong ke kenh ban khu vuc tieu chi rieng danh muc', render: () => <CatalogScreen spec={statCodeCatalog} /> },
  { key: 'gl/segment-profit', title: 'Lãi lỗ theo bộ phận, kênh, khu vực', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'lai lo bo phan kenh ban khu vuc chi nhanh trung tam loi nhuan trung tam chi phi ma thong ke phan bo chi phi chung quan tri', render: () => <SegmentProfitScreen /> },
  { key: 'gl/expense-report', title: 'Chi phí theo khoản mục phí', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'quan tri phi khoan muc chi phi theo thang', render: () => <ExpenseItemReportScreen /> },
  { key: 'gl/budgets', title: 'Kế hoạch, ngân sách', module: 'gl', group: 'Kế hoạch', perm: 'report.view', keywords: 'ke hoach ngan sach nam thang khoan muc phi tai khoan', render: () => <BudgetScreen /> },
  { key: 'gl/budget-compare', title: 'So sánh kế hoạch – thực hiện', module: 'gl', group: 'Kế hoạch', perm: 'report.view', keywords: 'ke hoach ngan sach thuc hien chenh lech khoan muc phi', render: () => <BudgetCompareScreen /> },
  { key: 'gl/t-account', title: 'Sổ chữ T của một tài khoản', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'chu t tong hop doi ung tai khoan no co', render: () => <TAccountScreen /> },
  { key: 'gl/trial-balance', title: 'Bảng cân đối phát sinh các tài khoản', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'cdps can doi so phat sinh', render: () => <TrialBalanceScreen /> },
  { key: 'gl/accounts', title: 'Hệ thống tài khoản', module: 'gl', group: 'Danh mục', perm: 'cat.view', keywords: 'danh muc tai khoan', render: () => <AccountsScreen /> },
  { key: 'gl/opening', title: 'Số dư đầu kỳ', module: 'gl', group: 'Danh mục', perm: 'cat.view', render: () => <OpeningBalanceScreen /> },
  { key: 'gl/jobs', title: 'Dự án, vụ việc, hợp đồng', module: 'gl', group: 'Danh mục', perm: 'cat.view', render: () => <CatalogScreen spec={jobCatalog} /> },
  { key: 'gl/employees', title: 'Nhân viên (đối tượng)', module: 'gl', group: 'Danh mục', perm: 'cat.view', keywords: 'tam ung', render: () => <CatalogScreen spec={partnerCatalog('employee')} /> },
  { key: 'gl/fs-b01', title: 'Báo cáo tình hình tài chính (B01)', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'bang can doi ke toan tai san nguon von bctc', render: () => <FinancialStatementScreen key="B01" code="B01" /> },
  { key: 'gl/fs-b02', title: 'Kết quả hoạt động kinh doanh (B02)', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'lai lo doanh thu loi nhuan bctc', render: () => <FinancialStatementScreen key="B02" code="B02" /> },
  { key: 'gl/fs-b03', title: 'Lưu chuyển tiền tệ trực tiếp (B03)', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'dong tien truc tiep bctc', render: () => <FinancialStatementScreen key="B03" code="B03" /> },
  { key: 'gl/fs-b03i', title: 'Lưu chuyển tiền tệ gián tiếp (B03)', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'dong tien gian tiep bctc', render: () => <FinancialStatementScreen key="B03I" code="B03I" /> },
  { key: 'gl/consolidation-links', title: 'Công ty mẹ – công ty con (hợp nhất)', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'hop nhat cong ty me con ty le so huu loi the thuong mai co dong khong kiem soat', render: () => <CatalogScreen spec={consolidationLinkCatalog} /> },
  { key: 'gl/fs-combined', title: 'BCTC tổng hợp nhiều đơn vị', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'tong hop hop nhat nhieu don vi cong ty me con tap doan bctc', render: () => <CombinedFinancialScreen /> },
  { key: 'gl/pl-by-job', title: 'Kết quả kinh doanh theo vụ việc / bộ phận', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'b02 theo bo phan du an lai lo', render: () => <PlByJobScreen /> },
  { key: 'gl/mgmt-reports', title: 'Báo cáo quản trị tự thiết kế', module: 'gl', group: 'Báo cáo quản trị', perm: 'report.view', keywords: 'quan tri mau bao cao tu tao chi tieu cong thuc kpi lai gop chi phi theo vu viec thang quy so sanh', render: () => <MgmtReportScreen /> },
  { key: 'gl/ratios', title: 'Phân tích báo cáo tài chính', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'chi so tai chinh roa roe thanh toan vong quay', render: () => <RatioScreen /> },
  { key: 'gl/fs-b09', title: 'Thuyết minh báo cáo tài chính (B09)', module: 'gl', group: 'Báo cáo tài chính', perm: 'report.view', keywords: 'thuyet minh bctc tscd von chu so huu thue', render: () => <FinancialNotesScreen /> },
  { key: 'gl/deferred-revenues', title: 'Doanh thu chưa thực hiện', module: 'gl', group: 'Cuối kỳ', perm: 'cat.view', keywords: '3387 doanh thu nhan truoc phan bo nhieu ky cho thue dich vu tra truoc lai nhan truoc', render: () => <DeferredRevenueScreen /> },
  { key: 'gl/period-end', title: 'Thực hiện cuối kỳ', module: 'gl', group: 'Cuối kỳ', perm: 'voucher.view', keywords: 'ket chuyen lai lo 911 khau hao phan bo khau tru thue', render: () => <PeriodEndScreen /> },
  { key: 'gl/intra', title: 'Giao dịch nội bộ giữa các đơn vị', module: 'gl', group: 'Cuối kỳ', perm: 'report.view', keywords: 'giao dich noi bo don vi truc thuoc chi nhanh hach toan phu thuoc 136 336 1361 1368 3361 3368 doi ung doi chieu bien ban bu tru tap doan cong ty me con 131 331 hop nhat loai tru', render: () => <IntraScreen /> },
  { key: 'gl/close-checklist', title: 'Danh mục khoá sổ', module: 'gl', group: 'Cuối kỳ', perm: 'voucher.view', keywords: 'danh muc viec khoa so cuoi ky checklist phan cong nguoi phu trach han duyet phu thuoc', render: () => <CloseChecklistScreen /> },
  { key: 'gl/periods', title: 'Khoá sổ kỳ kế toán', module: 'gl', group: 'Cuối kỳ', perm: 'voucher.view', render: () => <PeriodsScreen /> },
  { key: 'gl/expense-analysis', title: 'Chi phí phân tích', module: 'gl', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'chi phi tai khoan 6 8 khoan muc phi ma thong ke vu viec doi tuong thang cong nhom', render: () => <ReportEngineScreen code="gl/expense-analysis" /> },
  { key: 'gl/revenue-analysis', title: 'Doanh thu phân tích theo sổ cái', module: 'gl', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'doanh thu 511 515 711 521 giam tru theo doi tuong vu viec thang cong nhom', render: () => <ReportEngineScreen code="gl/revenue-analysis" /> },

  // ---- Tiền
  { key: 'cash/receipts', title: 'Phiếu thu tiền mặt', module: 'cash', group: 'Chứng từ', perm: 'voucher.view', keywords: 'pt thu', render: () => <VoucherScreen type="PT" /> },
  { key: 'cash/payments', title: 'Phiếu chi tiền mặt', module: 'cash', group: 'Chứng từ', perm: 'voucher.view', keywords: 'pc chi', render: () => <VoucherScreen type="PC" /> },
  { key: 'cash/bank-credit', title: 'Giấy báo có', module: 'cash', group: 'Chứng từ', perm: 'voucher.view', keywords: 'bc ngan hang thu', render: () => <VoucherScreen type="BC" /> },
  { key: 'cash/bank-debit', title: 'Giấy báo nợ', module: 'cash', group: 'Chứng từ', perm: 'voucher.view', keywords: 'bn ngan hang chi uy nhiem chi', render: () => <VoucherScreen type="BN" /> },
  { key: 'cash/requests', title: 'Đề nghị thu chi', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'de nghi thanh toan tam ung duyet chi', render: () => <CashRequestScreen /> },
  { key: 'cash/advances', title: 'Theo dõi tạm ứng, hoàn ứng', module: 'cash', group: 'Nghiệp vụ', perm: 'report.view', keywords: '141 tam ung hoan ung nhan vien qua han nhac thanh toan tam ung 04-tt thu hoi tru luong chi bu cong tac', render: () => <AdvanceScreen /> },
  { key: 'cash/receipt-from-invoices', title: 'Tạo phiếu thu từ hoá đơn', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'thu tien hoa don ban 131', render: () => <CashFromInvoicesScreen kind="receipt" /> },
  { key: 'cash/payment-from-invoices', title: 'Tạo phiếu chi từ hoá đơn', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'tra tien hoa don mua 331', render: () => <CashFromInvoicesScreen kind="payment" /> },
  { key: 'cash/print-batch', title: 'In nhiều chứng từ', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'in hang loat phieu thu chi pdf', render: () => <CashPrintBatchScreen /> },
  { key: 'cash/payment-orders', title: 'Lệnh chi ngân hàng (tệp pain.001)', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'lenh chi uy nhiem chi chuyen khoan theo lo pain 001 iso 20022 xml ngan hang dien tu giay bao no endtoendid', render: () => <PaymentOrderScreen /> },
  { key: 'cash/bank-reconcile', title: 'Đối chiếu ngân hàng (sao kê)', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'sao ke ngan hang doi chieu khop chung tu 112 phi lai', render: () => <BankReconScreen /> },
  { key: 'cash/voucher-import', title: 'Nhập chứng từ thu, chi, phiếu kế toán từ Excel', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.edit', keywords: 'nhap excel hang loat phieu thu phieu chi bao co bao no phieu ke toan but toan', render: () => <VoucherImportScreen /> },
  { key: 'cash/cash-count', title: 'Kiểm kê quỹ tiền mặt', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'kiem ke quy 08a 08b menh gia thua thieu 1381 3381 dem tien ngoai te usd 1112 vang tien te 1113', render: () => <CashCountScreen /> },
  { key: 'cash/fx-out-rate', title: 'Tính tỷ giá xuất quỹ', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'ty gia xuat quy ty gia ghi so binh quan ngoai te chenh lech', render: () => <FxOutRateScreen /> },
  { key: 'cash/bank-confirm', title: 'Xác nhận số dư tiền gửi ngân hàng', module: 'cash', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'xac nhan so du ngan hang doi chieu thu xac nhan kiem toan vang gui ngan hang 1123 1122 1388 3388', render: () => <BankConfirmScreen /> },
  { key: 'cash/cash-book', title: 'Sổ quỹ tiền mặt', module: 'cash', group: 'Sổ sách', perm: 'report.view', render: () => <LedgerScreen screenKey="cash/cash-book" defaultAccount="111" lockAccountPrefix="111" cashBook /> },
  { key: 'cash/bank-book', title: 'Sổ tiền gửi ngân hàng', module: 'cash', group: 'Sổ sách', perm: 'report.view', render: () => <LedgerScreen screenKey="cash/bank-book" defaultAccount="112" lockAccountPrefix="112" cashBook /> },
  { key: 'cash/journal-receipts', title: 'Sổ nhật ký thu tiền', module: 'cash', group: 'Sổ sách', perm: 'report.view', keywords: 's03a1 nhat ky thu', render: () => <CashJournalScreen kind="receipt" /> },
  { key: 'cash/journal-payments', title: 'Sổ nhật ký chi tiền', module: 'cash', group: 'Sổ sách', perm: 'report.view', keywords: 's03a2 nhat ky chi', render: () => <CashJournalScreen kind="payment" /> },
  { key: 'cash/account-daily', title: 'Bảng cân đối phát sinh theo ngày của một tài khoản', module: 'cash', group: 'Sổ sách', perm: 'report.view', keywords: 'phat sinh theo ngay so du hang ngay', render: () => <AccountDailyScreen /> },
  { key: 'cash/balances', title: 'Số dư tại quỹ và ngân hàng', module: 'cash', group: 'Báo cáo', perm: 'report.view', keywords: 'so du tien mat ngan hang ton quy', render: () => <CashBalanceScreen /> },
  { key: 'cash/daily-balances', title: 'Bảng kê số dư tiền theo ngày', module: 'cash', group: 'Báo cáo', perm: 'report.view', keywords: 'so du tien hang ngay quy ngan hang theo ngay', render: () => <CashDailyScreen /> },
  { key: 'cash/loans', title: 'Báo cáo tiền vay', module: 'cash', group: 'Báo cáo', perm: 'report.view', keywords: '341 vay no khe uoc lai vay dao han', render: () => <LoanReportScreen /> },
  { key: 'cash/lendings', title: 'Tổng hợp tình hình khế ước cho vay', module: 'cash', group: 'Báo cáo', perm: 'report.view', keywords: 'cho vay 1283 khe uoc lai cho vay 515 1388 du thu', render: () => <LendingReportScreen /> },
  { key: 'cash/forecast', title: 'Dự báo dòng tiền', module: 'cash', group: 'Báo cáo', perm: 'report.view', keywords: 'dong tien thieu tien thu chi du kien cash flow', render: () => <CashForecastScreen /> },
  { key: 'cash/loan-schedule', title: 'Lịch trả nợ vay', module: 'cash', group: 'Báo cáo', perm: 'report.view', keywords: '341 khe uoc lich tra no goc lai vay 335 635', render: () => <LoanScheduleScreen /> },
  { key: 'cash/lending-schedule', title: 'Lịch thu nợ cho vay', module: 'cash', group: 'Báo cáo', perm: 'report.view', keywords: '1283 khe uoc cho vay lich thu no goc lai', render: () => <LoanScheduleScreen lend /> },
  { key: 'cash/recurring', title: 'Khoản thu, chi định kỳ', module: 'cash', group: 'Danh mục', perm: 'cat.view', keywords: 'du bao dong tien luong thue nha dien nuoc dinh ky', render: () => <CatalogScreen spec={cashRecurringCatalog} /> },
  { key: 'cash/loan-contracts', title: 'Khế ước vay', module: 'cash', group: 'Danh mục', perm: 'cat.view', keywords: '341 hop dong vay ngan hang', render: () => <CatalogScreen spec={loanCatalog} /> },
  { key: 'cash/lending-contracts', title: 'Khế ước cho vay', module: 'cash', group: 'Danh mục', perm: 'cat.view', keywords: '1283 2288 hop dong cho vay ben vay lai 515', render: () => <CatalogScreen spec={lendingCatalog} /> },
  { key: 'cash/bank-accounts', title: 'Tài khoản ngân hàng', module: 'cash', group: 'Danh mục', perm: 'cat.view', render: () => <CatalogScreen spec={bankCatalog} /> },
  { key: 'cash/currencies', title: 'Tiền tệ và tỷ giá', module: 'cash', group: 'Danh mục', perm: 'cat.view', keywords: 'ty gia ngoai te vang tien te gia vang xau loai tien', render: () => <CurrencyScreen /> },
  { key: 'cash/cash-analysis', title: 'Thu – chi tiền phân tích', module: 'cash', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'thu chi tien mat tien gui 111 112 113 tk doi ung doi tuong khoan muc cong nhom', render: () => <ReportEngineScreen code="cash/cash-analysis" /> },

  // ---- Phải thu
  { key: 'ar/customers', title: 'Khách hàng', module: 'ar', group: 'Danh mục', perm: 'cat.view', render: () => <CatalogScreen spec={partnerCatalog('customer')} /> },
  { key: 'ar/balances', title: 'Tổng hợp công nợ phải thu', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '131 cong no khach hang', render: () => <PartnerBalanceScreen screenKey="ar/balances" account="131" /> },
  { key: 'ar/ledger', title: 'Sổ chi tiết công nợ phải thu', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '131', render: () => <LedgerScreen screenKey="ar/ledger" defaultAccount="131" lockAccountPrefix="131,136,138" partnerRole="customer" /> },
  { key: 'ar/fx-ledger', title: 'Sổ chi tiết thanh toán với người mua bằng ngoại tệ (S32-DN)', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: 's32 131 ngoai te nguyen te usd', render: () => <FxLedgerScreen screenKey="ar/fx-ledger" defaultAccount="131" title="SỔ CHI TIẾT THANH TOÁN VỚI NGƯỜI MUA BẰNG NGOẠI TỆ" form="S32-DN" /> },
  { key: 'ar/aging', title: 'Tuổi nợ phải thu', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '131 qua han no xau han thanh toan', render: () => <DebtAgingScreen account="131" /> },
  { key: 'ar/aging-other', title: 'Tuổi nợ phải thu khác', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '1388 136 138 phai thu khac noi bo qua han nhac no', render: () => <DebtAgingScreen account="138" title="TUỔI NỢ PHẢI THU KHÁC / NỘI BỘ" /> },
  { key: 'ar/credit', title: 'Hạn mức nợ khách hàng', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '131 han muc no vuot no xau qua han', render: () => <CreditScreen /> },
  { key: 'ar/offset', title: 'Bù trừ công nợ', module: 'ar', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'bu tru 131 331 cong no hai chieu', render: () => <OffsetScreen /> },
  { key: 'ar/provision', title: 'Trích lập dự phòng nợ phải thu khó đòi', module: 'ar', group: 'Nghiệp vụ', perm: 'report.view', keywords: '2293 6426 no xau du phong tt48', render: () => <ProvisionScreen /> },
  { key: 'ar/write-offs', title: 'Xoá nợ phải thu khó đòi', module: 'ar', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'xoa no xau khong co kha nang thu hoi 2293 6426 711 tt48 thu hoi no da xoa ngoai bang', render: () => <WriteOffScreen /> },
  { key: 'ar/confirmations', title: 'Biên bản đối chiếu công nợ', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: 'doi chieu xac nhan cong no gui email', render: () => <ConfirmationScreen account="131" /> },
  { key: 'ar/reminders', title: 'Thư nhắc nợ đã gửi', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: 'nhac no email qua han', render: () => <ReminderLogScreen /> },
  { key: 'ar/partner-groups', title: 'Nhóm khách hàng, nhà cung cấp', module: 'ar', group: 'Danh mục', perm: 'cat.view', keywords: 'phan nhom khach hang', render: () => <CatalogScreen spec={partnerGroupCatalog} /> },
  { key: 'ar/settlements', title: 'Đối trừ thu tiền với hoá đơn', module: 'ar', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: '131 doi tru phieu thu hoa don thanh toan', render: () => <DebtSettlementScreen account="131" /> },
  { key: 'ar/invoice-payments', title: 'Theo dõi thanh toán hoá đơn bán', module: 'ar', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '131 da thu con no hoa don', render: () => <InvoicePaymentScreen screenKey="ar/invoice-payments" account="131" /> },
  { key: 'ar/opening-invoices', title: 'Công nợ đầu kỳ theo hoá đơn', module: 'ar', group: 'Danh mục', perm: 'cat.view', keywords: '131 so du dau ky hoa don han thanh toan', render: () => <OpeningInvoiceScreen account="131" /> },
  { key: 'ar/debt-analysis', title: 'Phát sinh công nợ phân tích', module: 'ar', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'phat sinh cong no 131 331 141 136 138 336 338 doi tuong nhom cong nhom', render: () => <ReportEngineScreen code="ar/debt-analysis" /> },

  // ---- Phải trả
  { key: 'ap/suppliers', title: 'Nhà cung cấp', module: 'ap', group: 'Danh mục', perm: 'cat.view', keywords: 'ncc', render: () => <CatalogScreen spec={partnerCatalog('supplier')} /> },
  { key: 'ap/balances', title: 'Tổng hợp công nợ phải trả', module: 'ap', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '331 cong no nha cung cap', render: () => <PartnerBalanceScreen screenKey="ap/balances" account="331" /> },
  { key: 'ap/ledger', title: 'Sổ chi tiết công nợ phải trả', module: 'ap', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '331', render: () => <LedgerScreen screenKey="ap/ledger" defaultAccount="331" lockAccountPrefix="331,336,338" partnerRole="supplier" /> },
  { key: 'ap/fx-ledger', title: 'Sổ chi tiết thanh toán với người bán bằng ngoại tệ (S32-DN)', module: 'ap', group: 'Báo cáo công nợ', perm: 'report.view', keywords: 's32 331 ngoai te nguyen te usd', render: () => <FxLedgerScreen screenKey="ap/fx-ledger" defaultAccount="331" title="SỔ CHI TIẾT THANH TOÁN VỚI NGƯỜI BÁN BẰNG NGOẠI TỆ" form="S32-DN" /> },
  { key: 'ap/aging', title: 'Tuổi nợ phải trả', module: 'ap', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '331 qua han han thanh toan', render: () => <DebtAgingScreen account="331" /> },
  { key: 'ap/settlements', title: 'Đối trừ chi tiền với hoá đơn', module: 'ap', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: '331 doi tru phieu chi hoa don thanh toan', render: () => <DebtSettlementScreen account="331" /> },
  { key: 'ap/invoice-payments', title: 'Theo dõi thanh toán hoá đơn mua', module: 'ap', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '331 da tra con no hoa don', render: () => <InvoicePaymentScreen screenKey="ap/invoice-payments" account="331" /> },
  { key: 'ap/opening-invoices', title: 'Công nợ đầu kỳ theo hoá đơn', module: 'ap', group: 'Danh mục', perm: 'cat.view', keywords: '331 so du dau ky hoa don han thanh toan', render: () => <OpeningInvoiceScreen account="331" /> },
  { key: 'ap/payment-proposal', title: 'Đề xuất thanh toán theo hạn', module: 'ap', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: '331 tra tien hang loat den han uy nhiem chi chuyen khoan', render: () => <PaymentProposalScreen /> },
  { key: 'ap/offset', title: 'Bù trừ công nợ', module: 'ap', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'bu tru 131 331 cong no hai chieu', render: () => <OffsetScreen /> },
  { key: 'ap/confirmations', title: 'Biên bản đối chiếu công nợ', module: 'ap', group: 'Báo cáo công nợ', perm: 'report.view', keywords: '331 doi chieu xac nhan cong no nha cung cap', render: () => <ConfirmationScreen account="331" /> },
  { key: 'ap/partner-groups', title: 'Nhóm khách hàng, nhà cung cấp', module: 'ap', group: 'Danh mục', perm: 'cat.view', keywords: 'phan nhom nha cung cap', render: () => <CatalogScreen spec={partnerGroupCatalog} /> },

  // ---- Bán hàng
  { key: 'sales/dms-visits', title: 'Ghé thăm, đơn hiện trường', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms ban hang hien truong nhan vien thi truong ghe tham diem ban check in vao diem ra diem anh chup don dat tai diem ban thu tien tai diem ban tien thu cho nop thu quy ghi so phieu thu giam sat tuyen', render: () => <DmsVisitsScreen /> },
  { key: 'sales/dms-deliveries', title: 'Giao hàng điểm bán', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms giao hang diem ban phan nguoi giao tai xe xac nhan giao hang bien nhan pod giao thieu khach khong nhan nhap lai kho', render: () => <DmsDeliveriesScreen /> },
  { key: 'sales/dms-monitor', title: 'Giám sát bán hàng hiện trường', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms giam sat ban do vi tri nhan vien trong ngay da ghe chua ghe ngoai tuyen xa diem ban di cung tuyen ghe cung cham diem tieu chi huan luyen coaching', render: () => <DmsMonitorScreen /> },
  { key: 'sales/dms-kpi', title: 'Chỉ số bán hàng hiện trường', module: 'sales', group: 'Báo cáo', perm: 'dms.view', keywords: 'dms chi so kpi nhan vien tuyen khu vuc diem phai ghe da ghe dung tuyen don thanh cong doanh so mat hang moi don do phu diem mua moi gio vao diem dau ra diem cuoi chi tieu diem co mua hang trong diem', render: () => <DmsKpiScreen /> },
  { key: 'sales/dms-npp-report', title: 'Bán vào, bán ra nhà phân phối', module: 'sales', group: 'Báo cáo', perm: 'dms.view', keywords: 'dms nha phan phoi npp sell in sell out ban vao ban ra ton nha phan phoi du ban ngay diem ban mua hang', render: () => <DmsNppReportScreen /> },
  { key: 'sales/dms-surveys', title: 'Khảo sát điểm bán', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms khao sat diem ban cau hoi mau khao sat gia doi thu khuyen mai doi thu trung bay anh ket qua khao sat', render: () => <DmsSurveysScreen /> },
  { key: 'sales/dms-display', title: 'Chương trình trưng bày', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms trung bay ke hang mat ke dang ky diem ban cham anh thuong trung bay tru hoa don tang hang', render: () => <DmsDisplayScreen /> },
  { key: 'sales/dms-vans', title: 'Xe bán hàng', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms ban tren xe van sales xe hang xuat len xe quyet toan cuoi ngay ton xe tra ve kho', render: () => <DmsVanScreen /> },
  { key: 'sales/dms-distributors', title: 'Nhà phân phối', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms nha phan phoi npp distributor khu vuc phu trach nguoi cua nha phan phoi ton an toan quyet toan ho tro khuyen mai trung bay doi chieu tru hoa don', render: () => <DmsDistributorScreen /> },
  { key: 'sales/dms-npp', title: 'Cổng nhà phân phối', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.npp|dms.view', keywords: 'dms cong nha phan phoi npp don thu cap diem ban xac nhan giao hang so hoa don nhan hang ton kiem ke goi y dat hang', render: () => <DmsNppPortalScreen /> },
  { key: 'sales/dms-outlets', title: 'Điểm bán', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms diem ban cua hang tap hoa outlet toa do vi tri ban do kenh khu vuc duyet diem ban moi de xuat doi vi tri trung', render: () => <DmsOutletsScreen /> },
  { key: 'sales/dms-setup', title: 'Thiết lập bán hàng hiện trường', module: 'sales', group: 'Nghiệp vụ', perm: 'dms.view', keywords: 'dms thiet lap ban hang hien truong khu vuc nguoi phu trach giam sat tuyen lich ghe tan suat tuan le chan loai diem ban ly do khong dat hang ban kinh vao diem gio lam ung dung dien thoai /ban', render: () => <DmsSetupScreen /> },
  { key: 'sales/contracts', title: 'Hợp đồng bán', module: 'sales', group: 'Chứng từ', perm: 'voucher.view', keywords: 'hop dong ban khach hang gia tri thuc hien thanh ly het han da thu con lai', render: () => <ContractScreen kind="sale" /> },
  { key: 'sales/quotes', title: 'Báo giá', module: 'sales', group: 'Chứng từ', perm: 'voucher.view', keywords: 'bao gia khach hang hieu luc chot don', render: () => <OrderScreen kind="QT" /> },
  { key: 'sales/orders', title: 'Đơn đặt hàng', module: 'sales', group: 'Chứng từ', perm: 'voucher.view', keywords: 'so don ban bao gia', render: () => <OrderScreen kind="SO" /> },
  { key: 'sales/deliveries', title: 'Phiếu giao hàng', module: 'sales', group: 'Chứng từ', perm: 'voucher.view', keywords: 'giao hang xuat kho giao cho khach chua xuat hoa don hang gui di ban 157 lap hoa don sau', render: () => <TradeScreen type="XK" delivery /> },
  { key: 'sales/invoices', title: 'Hoá đơn bán hàng', module: 'sales', group: 'Chứng từ', perm: 'voucher.view', keywords: 'hd ban hang xuat hoa don doanh thu', render: () => <TradeScreen type="HD" /> },
  { key: 'sales/returns', title: 'Hàng bán bị trả lại', module: 'sales', group: 'Chứng từ', perm: 'voucher.view', keywords: 'tl tra lai 5212', render: () => <TradeScreen type="TL" /> },
  { key: 'sales/allowances', title: 'Giảm giá hàng bán', module: 'sales', group: 'Chứng từ', perm: 'voucher.view', keywords: 'giam gia hang ban chiet khau sau ban hoa don dieu chinh giam 5213', render: () => <TradeScreen type="TL" allowance /> },
  { key: 'sales/collect', title: 'Thu nợ khách hàng', module: 'sales', group: 'Chứng từ', perm: 'voucher.view', keywords: 'thu no thu tien khach hang theo hoa don 131', render: () => <CashFromInvoicesScreen kind="receipt" /> },
  { key: 'sales/xml-import', title: 'Nhập hoá đơn bán từ tệp XML', module: 'sales', group: 'Chứng từ', perm: 'voucher.edit', keywords: 'xml hoa don dien tu da xuat ngoai phan mem tu dong hach toan hoa don ban', render: () => <SalesXmlScreen /> },
  { key: 'sales/excel-import', title: 'Nhập hoá đơn bán, mua, phiếu kho từ Excel', module: 'sales', group: 'Chứng từ', perm: 'voucher.edit', keywords: 'nhap excel hang loat hoa don ban hang mua hang phieu nhap xuat kho tra lai ngoai te usd chuyen kho', render: () => <TradeImportScreen /> },
  { key: 'sales/warranty', title: 'Phiếu dịch vụ, bảo hành', module: 'sales', group: 'Dịch vụ sau bán', perm: 'voucher.view', keywords: 'bao hanh sua chua bao tri lap dat dich vu sau ban serial tiep nhan ky thuat vien tra khach het han con han linh kien', render: () => <WarrantyScreen /> },
  { key: 'sales/service-contracts', title: 'Hợp đồng dịch vụ, bảo trì', module: 'sales', group: 'Dịch vụ sau bán', perm: 'voucher.view', keywords: 'hop dong dich vu bao tri dinh ky thiet bi serial chu ky', render: () => <ServiceContractScreen /> },
  { key: 'sales/maintenance-schedule', title: 'Lịch bảo trì', module: 'sales', group: 'Dịch vụ sau bán', perm: 'voucher.view', keywords: 'lich bao tri dinh ky den han qua han hop dong dich vu', render: () => <MaintenanceScheduleScreen /> },
  { key: 'sales/serials', title: 'Tra cứu serial, bảo hành', module: 'sales', group: 'Dịch vụ sau bán', perm: 'voucher.view', keywords: 'serial so may imei khach mua han bao hanh', render: () => <SerialScreen /> },
  { key: 'sales/rebates', title: 'Chiết khấu thương mại theo doanh số', module: 'sales', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'chiet khau thuong mai doanh so san luong bac thang thuong doanh so quyet toan bang ke hoa don dieu chinh 5211 trich truoc', render: () => <RebateScreen side="sale" /> },
  { key: 'sales/availability', title: 'Khả năng đáp ứng đơn bán', module: 'sales', group: 'Báo cáo', perm: 'voucher.view', keywords: 'du hang thieu hang giao dung han ton kho hang sap ve atp hua giao', render: () => <AvailabilityScreen /> },
  { key: 'sales/order-progress', title: 'Tình hình thực hiện đơn đặt hàng', module: 'sales', group: 'Báo cáo', perm: 'report.view', keywords: 'don hang da giao con lai tre han', render: () => <OrderProgressScreen kind="SO" /> },
  { key: 'sales/order-journey', title: 'Hành trình đơn hàng', module: 'sales', group: 'Báo cáo', perm: 'voucher.view', keywords: 'theo doi don hang tien do buoc trang thai san xuat soan kho giao hang hoa don thu tien', render: () => <OrderJourneyScreen /> },
  { key: 'sales/journal', title: 'Sổ nhật ký bán hàng', module: 'sales', group: 'Báo cáo', perm: 'report.view', keywords: 's03a4 nhat ky ban hang ban chiu 131', render: () => <TradeJournalScreen kind="sale" /> },
  { key: 'sales/charts', title: 'Biểu đồ bán hàng', module: 'sales', group: 'Báo cáo', perm: 'report.view', keywords: 'bieu do phan tich doanh thu lai gop khach hang mat hang tuoi no phai thu', render: () => <SalesDashboard /> },
  { key: 'sales/register', title: 'Sổ chi tiết bán hàng', module: 'sales', group: 'Báo cáo', perm: 'report.view', keywords: 'doanh so lai gop bang ke hoa don ban ra', render: () => <TradeRegisterScreen side="sale" /> },
  { key: 'sales/order-profit', title: 'Lãi lỗ theo đơn đặt hàng', module: 'sales', group: 'Báo cáo', perm: 'report.view', keywords: 'lai lo don hang doanh thu gia von lai gop theo don', render: () => <TradeRegisterScreen side="sale" mode="order" screen="sales/order-profit" /> },
  { key: 'sales/commission-rules', title: 'Chính sách hoa hồng', module: 'sales', group: 'Danh mục', perm: 'cat.view', keywords: 'hoa hong nhan vien ban hang ty le doanh so lai gop', render: () => <CatalogScreen spec={commissionRuleCatalog} /> },
  { key: 'sales/commissions', title: 'Tính, hạch toán hoa hồng', module: 'sales', group: 'Nghiệp vụ', perm: 'report.view', keywords: 'hoa hong nhan vien ban hang doanh so da thu tien hach toan 6411 334', render: () => <CommissionScreen /> },
  { key: 'sales/promotions', title: 'Chương trình khuyến mại', module: 'sales', group: 'Danh mục', perm: 'cat.view', keywords: 'khuyen mai chiet khau tang hang mua x tang y giam gia', render: () => <CatalogScreen spec={promotionCatalog} /> },
  { key: 'sales/promotion-sales', title: 'Doanh số theo chương trình khuyến mại', module: 'sales', group: 'Báo cáo', perm: 'report.view', keywords: 'khuyen mai chiet khau hang tang', render: () => <PromotionSalesScreen /> },
  { key: 'sales/price-lists', title: 'Bảng giá bán', module: 'sales', group: 'Danh mục', perm: 'cat.view', keywords: 'bang gia khach hang so luong chiet khau', render: () => <PriceListScreen side="sale" /> },
  { key: 'sales/pricing', title: 'Tính giá bán', module: 'sales', group: 'Danh mục', perm: 'cat.view', keywords: 'tinh gia ban ty le lai gia von markup bang gia cap nhat gia hang loat', render: () => <SalePricingScreen /> },
  { key: 'sales/customers', title: 'Khách hàng', module: 'sales', group: 'Danh mục', perm: 'cat.view', render: () => <CatalogScreen spec={partnerCatalog('customer')} /> },
  { key: 'sales/items', title: 'Mặt hàng, giá bán', module: 'sales', group: 'Danh mục', perm: 'cat.view', keywords: 'bang gia', render: () => <CatalogScreen spec={itemCatalog} /> },
  { key: 'sales/sales-analysis', title: 'Doanh số bán hàng phân tích', module: 'sales', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'doanh so ban hang lai gop gia von theo khach mat hang nhan vien thang cong nhom', render: () => <ReportEngineScreen code="sales/sales-analysis" /> },
  { key: 'sales/order-analysis', title: 'Đơn hàng bán / mua phân tích', module: 'sales', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'don dat hang don mua so luong dat da giao da xuat hoa don con lai cong nhom', render: () => <ReportEngineScreen code="sales/order-analysis" /> },

  // ---- Mua hàng
  // Hoá đơn: đầu ra, xử lý sai sót, đầu vào, đăng ký / thiết lập (giữ khoá màn cũ — Hay dùng, liên kết, kiểm thử).
  { key: 'sales/einvoices', title: 'Hoá đơn điện tử', module: 'invoice', group: 'Hoá đơn đầu ra', perm: 'voucher.view', keywords: 'hddt phat hanh xml huy ma cqt tra cuu', render: () => <EInvoiceScreen /> },
  { key: 'invoice/stock-transfers', title: 'Phiếu xuất kho điện tử', module: 'invoice', group: 'Hoá đơn đầu ra', perm: 'voucher.view', keywords: 'pxk phieu xuat kho kiem van chuyen noi bo gui ban dai ly 03/xknb 04/hgdl chuyen kho mau so 6', render: () => <EInvoiceStockScreen /> },
  { key: 'invoice/summaries', title: 'Bảng tổng hợp dữ liệu hoá đơn điện tử (01/TH-HĐĐT)', module: 'invoice', group: 'Hoá đơn đầu ra', perm: 'voucher.view', keywords: 'bang tong hop du lieu hoa don 01/th-hddt khong ma vien thong bao hiem ngan hang hang khong dien nuoc gui co quan thue', render: () => <EInvoiceSummaryScreen /> },
  { key: 'sales/einvoice-problems', title: 'Hoá đơn điện tử cần xử lý (không hợp lệ)', module: 'invoice', group: 'Hoá đơn đầu ra', perm: 'voucher.view', keywords: 'hddt hoa don khong hop le loi tu choi cap ma cho ket qua chua co ma huy chua thong bao nhap', render: () => <EInvoiceMonitorScreen key="p" tab="problems" /> },
  { key: 'sales/einvoice-events', title: 'Lịch sử truyền nhận hoá đơn điện tử', module: 'invoice', group: 'Hoá đơn đầu ra', perm: 'voucher.view', keywords: 'hddt lich su truyen nhan co quan thue nha cung cap gui phat hanh huy', render: () => <EInvoiceMonitorScreen key="e" tab="events" /> },
  { key: 'sales/einvoice-error-notices', title: 'Thông báo hoá đơn đã lập sai (04/SS-HĐĐT)', module: 'invoice', group: 'Xử lý sai sót', perm: 'voucher.view', keywords: 'hddt thong bao hoa don da lap sai sai sot 04 ss giai trinh ra soat 01 tb rsdt', render: () => <EInvoiceErrorNoticeScreen /> },
  { key: 'sales/einvoice-error-lists', title: 'Bảng kê hoá đơn đã lập sai (01/BK-ĐCTT)', module: 'invoice', group: 'Xử lý sai sót', perm: 'voucher.view', keywords: 'hddt bang ke 01 bk dctt dieu chinh thay the nhieu hoa don cung nguoi mua cung thang lap sai', render: () => <EInvoiceErrorListScreen /> },
  { key: 'invoice/tax-notices', title: 'Sổ thông báo của cơ quan thuế', module: 'invoice', group: 'Xử lý sai sót', perm: 'voucher.view', keywords: 'so thong bao co quan thue 01/tb-rsdt ra soat 01/tb-ssdt 01/tb-ktdl 01/tb-dkdt 01/tb-tndt 01/tb-nsd ngung su dung 01/tb-bstt giai trinh han tra loi', render: () => <EInvoiceTaxNoticeScreen /> },
  { key: 'purchase/input-invoices', title: 'Hoá đơn đầu vào', module: 'invoice', group: 'Hoá đơn đầu vào', perm: 'voucher.view', keywords: 'hop hoa don dau vao xml doi chieu chua hach toan trung lech hoa don dien tu nguoi ban', render: () => <InputInvoiceScreen /> },
  { key: 'purchase/xml-import', title: 'Nhập hoá đơn mua từ tệp XML', module: 'invoice', group: 'Hoá đơn đầu vào', perm: 'voucher.edit', keywords: 'xml zip pdf goi hoa don dien tu dau vao nhap tu dong nha cung cap dinh kem', render: () => <PurchaseXmlScreen /> },
  { key: 'sales/einvoice-registration', title: 'Đăng ký sử dụng hoá đơn điện tử (01/ĐKTĐ-HĐĐT)', module: 'invoice', group: 'Đăng ký, thiết lập', perm: 'voucher.view', keywords: 'hddt dang ky thay doi thong tin su dung 01 dktd chung thu so co quan thue chap nhan', render: () => <EInvoiceRegistrationScreen /> },
  { key: 'sales/einvoice-series', title: 'Mẫu số, ký hiệu hoá đơn', module: 'invoice', group: 'Đăng ký, thiết lập', perm: 'voucher.view', keywords: 'hddt khoi tao mau ky hieu mau so nam co ma khong ma', render: () => <CatalogScreen key="einv-series" spec={einvoiceSeriesCatalog} /> },
  { key: 'sales/einvoice-connections', title: 'Kết nối nhà cung cấp hoá đơn điện tử', module: 'invoice', group: 'Đăng ký, thiết lập', perm: 'voucher.view', keywords: 'hddt ket noi nha cung cap viettel sinvoice tai khoan api ky so hsm', render: () => <EInvoiceConnectionScreen /> },
  { key: 'sales/einvoice-settings', title: 'Cấu hình hoá đơn điện tử', module: 'invoice', group: 'Đăng ký, thiết lập', perm: 'sys.admin', keywords: 'hddt ky hieu mau so nha cung cap', render: () => <EInvoiceSettingsScreen /> },
  { key: 'purchase/contracts', title: 'Hợp đồng mua', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'hop dong mua nha cung cap gia tri thuc hien thanh ly het han da tra con lai', render: () => <ContractScreen kind="purchase" /> },
  { key: 'purchase/requests', title: 'Đề nghị mua hàng', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'pr de nghi mua yeu cau mua hang vat tu bo phan duyet bao gia nha cung cap so sanh', render: () => <OrderScreen kind="PR" /> },
  { key: 'purchase/supplier-quotes', title: 'Báo giá nhà cung cấp', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'rfq bao gia ncc chao gia nha cung cap so sanh gia chon ncc', render: () => <OrderScreen kind="RQ" /> },
  { key: 'purchase/orders', title: 'Đơn mua hàng', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'po dat mua', render: () => <OrderScreen kind="PO" /> },
  { key: 'purchase/invoices', title: 'Hoá đơn mua hàng', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'mh mua hang nhap kho chi phi mua dich vu', render: () => <TradeScreen type="MH" /> },
  { key: 'purchase/excel-import', title: 'Nhập hoá đơn mua, bán, phiếu kho từ Excel', module: 'purchase', group: 'Nghiệp vụ', perm: 'voucher.edit', keywords: 'nhap excel hang loat hoa don mua hang ban hang phieu nhap xuat kho tra lai ngoai te usd chuyen kho', render: () => <TradeImportScreen /> },
  { key: 'purchase/cost-import', title: 'Nhập chi phí mua hàng từ Excel', module: 'purchase', group: 'Nghiệp vụ', perm: 'voucher.edit', keywords: 'nhap excel hang loat chi phi mua van chuyen boc xep bao hiem phan bo gia nhap kho cp', render: () => <PurchaseCostImportScreen /> },
  { key: 'purchase/costs', title: 'Chi phí mua hàng', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'cp chi phi van chuyen boc xep phan bo gia nhap kho ve sau', render: () => <TradeScreen type="CP" /> },
  { key: 'purchase/allowances', title: 'Giảm giá hàng mua', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'giam gia hang mua hoa don dieu chinh giam nha cung cap chiet khau', render: () => <TradeScreen type="CP" allowance /> },
  { key: 'purchase/items', title: 'Hàng hoá, dịch vụ', module: 'purchase', group: 'Danh mục', perm: 'cat.view', keywords: 'mat hang vat tu dich vu gia mua', render: () => <CatalogScreen spec={itemCatalog} /> },
  { key: 'purchase/returns', title: 'Trả lại hàng mua', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'tm tra lai nha cung cap', render: () => <TradeScreen type="TM" /> },
  { key: 'purchase/invoice-receipts', title: 'Nhận hoá đơn', module: 'purchase', group: 'Chứng từ', perm: 'voucher.view', keywords: 'nhan hoa don hang ve truoc hoa don ve sau chua co hoa don 1331', render: () => <InvoiceReceiptScreen /> },
  { key: 'purchase/reorder', title: 'Gợi ý đặt hàng theo tồn kho', module: 'purchase', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'ton toi thieu toi da dat hang bo sung lap don mua', render: () => <ReorderScreen /> },
  { key: 'purchase/mrp', title: 'Hoạch định nhu cầu vật tư (MRP)', module: 'purchase', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'mrp hoach dinh nhu cau vat tu mua nvl thieu hang lap don mua de nghi mua', render: () => <MrpScreen /> },
  { key: 'purchase/order-progress', title: 'Tình hình thực hiện đơn mua hàng', module: 'purchase', group: 'Báo cáo', perm: 'report.view', keywords: 'don mua da nhan con lai tre han', render: () => <OrderProgressScreen kind="PO" /> },
  { key: 'purchase/order-journey', title: 'Hành trình đơn mua hàng', module: 'purchase', group: 'Báo cáo', perm: 'voucher.view', keywords: 'theo doi don mua tien do buoc trang thai de nghi mua nhan hang kiem tra chat luong hoa don tra tien', render: () => <OrderJourneyScreen kind="PO" /> },
  { key: 'purchase/prices', title: 'Phân tích giá mua', module: 'purchase', group: 'Báo cáo', perm: 'report.view', keywords: 'so sanh gia nha cung cap lich su gia mua re nhat', render: () => <PurchasePriceScreen /> },
  { key: 'purchase/rebates', title: 'Chiết khấu thương mại được hưởng theo doanh số', module: 'purchase', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'chiet khau thuong mai nha cung cap doanh so mua bac thang thuong doanh so quyet toan giam gia hang mua bang ke', render: () => <RebateScreen side="purchase" /> },
  { key: 'purchase/supplier-evaluation', title: 'Đánh giá nhà cung cấp', module: 'purchase', group: 'Báo cáo', perm: 'report.view', keywords: 'xep hang cham diem nha cung cap giao dung han du so luong chat luong tra lai gia', render: () => <SupplierEvaluationScreen /> },
  { key: 'purchase/charts', title: 'Biểu đồ mua hàng', module: 'purchase', group: 'Báo cáo', perm: 'report.view', keywords: 'bieu do phan tich mua hang nha cung cap mat hang tuoi no phai tra', render: () => <PurchaseDashboard /> },
  { key: 'purchase/journal', title: 'Sổ nhật ký mua hàng', module: 'purchase', group: 'Báo cáo', perm: 'report.view', keywords: 's03a3 nhat ky mua hang mua chiu 331', render: () => <TradeJournalScreen kind="purchase" /> },
  { key: 'purchase/register', title: 'Bảng kê hàng hoá mua vào', module: 'purchase', group: 'Báo cáo', perm: 'report.view', keywords: 'hoa don mua vao', render: () => <TradeRegisterScreen side="purchase" /> },
  { key: 'purchase/price-lists', title: 'Bảng giá mua', module: 'purchase', group: 'Danh mục', perm: 'cat.view', keywords: 'bang gia nha cung cap', render: () => <PriceListScreen side="purchase" /> },
  { key: 'purchase/suppliers', title: 'Nhà cung cấp', module: 'purchase', group: 'Danh mục', perm: 'cat.view', keywords: 'ncc', render: () => <CatalogScreen spec={partnerCatalog('supplier')} /> },
  { key: 'purchase/purchase-analysis', title: 'Mua hàng phân tích', module: 'purchase', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'mua hang theo nha cung cap mat hang gia binh quan chi phi mua thue nhap khau cong nhom', render: () => <ReportEngineScreen code="purchase/purchase-analysis" /> },

  // ---- Tồn kho
  { key: 'inventory/receipts', title: 'Phiếu nhập kho', module: 'inventory', group: 'Chứng từ', perm: 'voucher.view', keywords: 'nk nhap thanh pham kiem ke thua', render: () => <TradeScreen type="NK" /> },
  { key: 'inventory/serials', title: 'Tra cứu serial', module: 'inventory', group: 'Báo cáo', perm: 'voucher.view', keywords: 'serial so may imei tinh trang ton kho da ban khach hang bao hanh lich su', render: () => <SerialScreen /> },
  { key: 'inventory/issues', title: 'Phiếu xuất kho', module: 'inventory', group: 'Chứng từ', perm: 'voucher.view', keywords: 'xk xuat vat tu san xuat', render: () => <TradeScreen type="XK" /> },
  { key: 'inventory/plant-transfers', title: 'Điều chuyển giữa nhà máy', module: 'inventory', group: 'Chứng từ', perm: 'voucher.view', keywords: 'dieu chuyen nha may hang di duong lenh dieu chuyen hao hut van chuyen', render: () => <PlantTransferScreen /> },
  { key: 'inventory/transfers', title: 'Phiếu chuyển kho', module: 'inventory', group: 'Chứng từ', perm: 'voucher.view', keywords: 'ck dieu chuyen', render: () => <TradeScreen type="CK" /> },
  { key: 'inventory/receipt-scans', title: 'Nhập kho từ ảnh phiếu', module: 'inventory', group: 'Chứng từ', perm: 'voucher.edit', keywords: 'anh chup scan quet ocr ai doc phieu nhap kho giao hang viet tay tu dien', render: () => <ReceiptScanScreen /> },
  { key: 'inventory/excel-import', title: 'Nhập phiếu kho, chuyển kho từ Excel', module: 'inventory', group: 'Chứng từ', perm: 'voucher.edit', keywords: 'nhap excel hang loat phieu nhap xuat chuyen kho lo dich danh', render: () => <TradeImportScreen /> },
  { key: 'inventory/cycle-count', title: 'Kiểm kê luân phiên (ABC)', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'kiem ke luan phien dem vong cycle count phan loai abc pareto lich dem dung sai do chinh xac ton kho dem mu', render: () => <CycleCountScreen /> },
  { key: 'inventory/stocktakes', title: 'Kiểm kê kho', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'kiem ke bien ban thua thieu 1381 3381 chenh lech', render: () => <StocktakeScreen /> },
  { key: 'inventory/bin-moves', title: 'Điều chuyển vị trí trong kho', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'vi tri ngan ke o xep hang doi ke bin', render: () => <BinMoveScreen /> },
  { key: 'inventory/wms-work', title: 'Nhận hàng, việc kho', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'wms kho theo viec may cam tay quet ma nhan hang theo don mua cat hang putaway goi y vi tri phieu nhan viec cat bo sung o soan replenishment toi thieu toi da dem tren may kiem ke theo vi tri dem mu dem lai o', render: () => <WmsWorkScreen /> },
  { key: 'inventory/wms-pick', title: 'Soạn hàng, giao hàng', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'wms kho theo viec soan hang picking dot soan wave fefo lo han dung dong goi thung nhan thung phieu dong goi giao hang xuat kho cap vat tu ra chuyen tram goi vat tu andon dieu chuyen nha may giao thieu', render: () => <WmsPickScreen /> },
  { key: 'inventory/wms-board', title: 'Điều hành kho, năng suất', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'wms kho theo viec dieu hanh kho bang dieu khien tv viec cho viec tre theo khu nang suat nhan vien kho thao tac moi gio nguoi dang tren may', render: () => <WmsBoardScreen /> },
  { key: 'inventory/wms-setup', title: 'Thiết lập kho theo việc', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'wms thiet lap kho theo viec khu vi tri thu tu di o co dinh may cam tay ma may nhan vien kho in nhan qr gs1 ma vach', render: () => <WmsSetupScreen /> },
  { key: 'inventory/assembly', title: 'Lắp ráp, tháo dỡ', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'lap rap thao do linh kien bo phan dinh muc 154 gop hang tach hang', render: () => <AssemblyScreen /> },
  { key: 'inventory/subcontract', title: 'Gia công ngoài', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'gia cong ngoai thue gia cong xuong may nvl giao gia cong phi gia cong quyet toan dinh muc kho tai ben gia cong 154', render: () => <SubcontractScreen /> },
  { key: 'inventory/quality-checks', title: 'Kiểm công đoạn, giao hàng', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'kiem tra chat luong cong doan kcs truoc khi giao hang xuat xuong', render: () => <QcCheckScreen /> },
  { key: 'inventory/spc', title: 'Biểu đồ kiểm soát (SPC)', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'spc bieu do kiem soat thong ke qua trinh shewhart xbar r i-mr p chart cp cpk nang luc qua trinh ucl lcl', render: () => <SpcScreen /> },
  { key: 'inventory/ncr', title: 'Phiếu không phù hợp', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'ncr capa khong phu hop nguyen nhan khac phuc phong ngua hang loi khieu nai', render: () => <NcrScreen /> },
  { key: 'inventory/quality', title: 'Kiểm tra chất lượng khi nhập', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'kiem tra chat luong qc kcs nghiem thu hang nhap chi tieu mau khong dat tra lai huy hang loi chap nhan co dieu kien giam gia khoa ton', render: () => <QcScreen /> },
  { key: 'inventory/recalls', title: 'Thu hồi sản phẩm', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'thu hoi san pham recall lo loi chan lo khach hang da ban truy xuat nguon goc', render: () => <RecallScreen /> },
  { key: 'inventory/production-orders', title: 'Lệnh sản xuất', module: 'inventory', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'lenh san xuat xuat nvl thanh pham', render: () => <ProductionOrderScreen /> },
  { key: 'inventory/lot-trace', title: 'Truy xuất lô', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 'truy xuat lo nguon goc truy xuoi truy nguoc lo hang so lo thanh pham nvl nha cung cap khach hang traceability', render: () => <LotTraceScreen /> },
  { key: 'inventory/lot-expiry', title: 'Tồn kho theo lô, hạn dùng', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 'han dung hsd het han lo fefo duoc pham thuc pham', render: () => <LotExpiryScreen /> },
  { key: 'inventory/charts', title: 'Biểu đồ kho', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 'bieu do ton kho nhap xuat cham luan chuyen gia tri ton', render: () => <InventoryDashboard /> },
  { key: 'inventory/stock-summary', title: 'Tổng hợp nhập xuất tồn', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 'nxt ton kho', render: () => <StockSummaryScreen /> },
  { key: 'inventory/stock-by-account', title: 'Tổng hợp chi tiết vật tư, hàng hoá theo TK (S11-DN)', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 's11 tong hop chi tiet doi chieu so cai 152 153 155 156 ton kho', render: () => <StockByAccountScreen /> },
  { key: 'inventory/item-ledger', title: 'Thẻ kho', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 'so chi tiet vat tu hang hoa s10 s12 don gia', render: () => <ItemLedgerScreen /> },
  { key: 'inventory/bin-stock', title: 'Tồn kho theo vị trí', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 'vi tri ngan ke o kho bin so chi tiet vi tri', render: () => <BinStockScreen /> },
  { key: 'inventory/by-warehouse', title: 'Tồn kho theo kho', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 'ton tung kho nhieu kho', render: () => <StockByWarehouseScreen /> },
  { key: 'inventory/slow-moving', title: 'Hàng chậm luân chuyển', module: 'inventory', group: 'Báo cáo', perm: 'report.view', keywords: 'ton lau khong xuat ton dong', render: () => <SlowMovingScreen /> },
  { key: 'inventory/recalc-cost', title: 'Tính giá xuất kho', module: 'inventory', group: 'Cuối kỳ', perm: 'voucher.view', keywords: 'binh quan gia von', render: () => <RecalcCostScreen /> },
  { key: 'inventory/provision', title: 'Dự phòng giảm giá hàng tồn kho', module: 'inventory', group: 'Cuối kỳ', perm: 'report.view', keywords: 'du phong giam gia hang ton kho 2294 632 gia tri thuan co the thuc hien duoc tt48 hoan nhap', render: () => <InventoryProvisionScreen /> },
  { key: 'inventory/items', title: 'Mặt hàng, vật tư', module: 'inventory', group: 'Danh mục', perm: 'cat.view', keywords: 'vat tu hang hoa', render: () => <CatalogScreen spec={itemCatalog} /> },
  { key: 'inventory/item-groups', title: 'Nhóm hàng', module: 'inventory', group: 'Danh mục', perm: 'cat.view', render: () => <CatalogScreen spec={itemGroupCatalog} /> },
  { key: 'inventory/warehouses', title: 'Kho', module: 'inventory', group: 'Danh mục', perm: 'cat.view', render: () => <CatalogScreen spec={warehouseCatalog} /> },
  { key: 'inventory/bins', title: 'Vị trí trong kho', module: 'inventory', group: 'Danh mục', perm: 'cat.view', keywords: 'vi tri ngan ke o bin location kho', render: () => <CatalogScreen key="bins" spec={warehouseBinCatalog} /> },
  { key: 'inventory/bin-import', title: 'Nhập vị trí, xếp hàng vào vị trí từ Excel', module: 'inventory', group: 'Danh mục', perm: 'cat.edit', keywords: 'nhap excel vi tri ngan ke xep hang ton dau ky bin', render: () => <ImportScreen key="bins" initial="warehouse-bins" /> },
  { key: 'inventory/opening', title: 'Tồn kho đầu kỳ', module: 'inventory', group: 'Danh mục', perm: 'cat.view', render: () => <OpeningStockScreen /> },
  { key: 'inventory/stock-analysis', title: 'Nhập – xuất kho phân tích', module: 'inventory', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'nhap xuat kho theo kho mat hang loai chung tu tk doi ung vu viec cong nhom', render: () => <ReportEngineScreen code="inventory/stock-analysis" /> },

  // ---- Hệ thống
  { key: 'costing/run', title: 'Tính giá thành', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'gia thanh 154 621 622 627 do dang thanh pham', render: () => <CostingScreen /> },
  { key: 'costing/production-orders', title: 'Lệnh sản xuất', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'lenh san xuat ke hoach bao hoan thanh xuat nvl dinh muc', render: () => <ProductionOrderScreen /> },
  { key: 'costing/operations', title: 'Công đoạn & năng lực', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'cong doan quy trinh cong nghe routing trung tam cong viec nang luc may tai qua tai lich san xuat bao cao cong doan gio may gio cong ca lam viec', render: () => <OperationsScreen /> },
  { key: 'costing/defects', title: 'Tỷ lệ hỏng, làm lại', module: 'costing', group: 'Báo cáo', perm: 'voucher.view', keywords: 'ty le hong phe pham ly do hong lam lai chi phi lam lai chat luong cong doan', render: () => <DefectScreen /> },
  { key: 'costing/shopfloor', title: 'Điều hành xưởng', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'dieu hanh xuong mes tram may tinh bang cong nhan pin goi ho tro andon dung may ly do ca lam viec tinh hinh xuong', render: () => <ShopfloorScreen /> },
  { key: 'costing/oee', title: 'Hiệu suất thiết bị (OEE)', module: 'costing', group: 'Báo cáo', perm: 'voucher.view', keywords: 'oee hieu suat thiet bi tong the kha dung hieu suat chat luong dung may pareto ca', render: () => <OeeScreen /> },
  { key: 'costing/worker-output', title: 'Sản lượng công nhân', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'san luong cong nhan luong san pham hrm chot thang xac nhan to truong gui hrm ket noi hrm', render: () => <WorkerOutputScreen /> },
  { key: 'costing/toll-orders', title: 'Nhận gia công', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'nhan gia cong cho khach vat tu khach giao hang cua khach tien cong quyet toan vat tu', render: () => <TollOrderScreen /> },
  { key: 'costing/plants', title: 'Nhà máy', module: 'costing', group: 'Danh mục', perm: 'cat.view', keywords: 'nhieu nha may xuong plant noi lam mat hang kho thuoc nha may gia thanh tung nha may', render: () => <PlantScreen /> },
  { key: 'costing/production-plan', title: 'Kế hoạch sản xuất', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'ke hoach san xuat tong the mps tuan thang chot duyet ban ke hoach nang luc tai may qua tai ra lenh ton cuoi', render: () => <ProductionPlanScreen /> },
  { key: 'costing/mrp', title: 'Hoạch định nhu cầu vật tư (MRP)', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'mrp hoach dinh nhu cau vat tu ke hoach san xuat mua nvl dinh muc nhieu cap don ban du bao lenh du kien thieu hang', render: () => <MrpScreen /> },
  { key: 'costing/mrp-forecasts', title: 'Dự báo nhu cầu', module: 'costing', group: 'Danh mục', perm: 'cat.view', keywords: 'du bao ban hang nhu cau du kien mrp', render: () => <CatalogScreen key="mrpfc" spec={mrpForecastCatalog} /> },
  { key: 'costing/issues', title: 'Xuất nguyên vật liệu sản xuất', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'xk 621', render: () => <TradeScreen type="XK" /> },
  { key: 'costing/receipts', title: 'Nhập kho thành phẩm', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'nk 155', render: () => <TradeScreen type="NK" /> },
  { key: 'costing/material-plan', title: 'Tính NVL cần xuất theo định mức', module: 'costing', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'ke hoach san xuat dinh muc bom xuat nvl 621', render: () => <MaterialPlanScreen /> },
  { key: 'costing/material-usage', title: 'So sánh NVL thực tế với định mức', module: 'costing', group: 'Báo cáo', perm: 'report.view', keywords: 'vuot dinh muc hao hut nguyen vat lieu 621', render: () => <MaterialUsageScreen /> },
  { key: 'costing/history', title: 'Giá thành sản phẩm qua các kỳ', module: 'costing', group: 'Báo cáo', perm: 'report.view', keywords: 'gia thanh don vi theo thang 621 622 627 do dang', render: () => <CostHistoryScreen /> },
  { key: 'costing/order-costing', title: 'Chi phí, giá thành theo đơn hàng', module: 'costing', group: 'Báo cáo', perm: 'report.view', keywords: 'don dat hang doi tuong tap hop chi phi vu viec gia thanh lai gop do dang', render: () => <OrderCostingScreen /> },
  { key: 'costing/cost-card', title: 'Thẻ tính giá thành sản phẩm, dịch vụ (S37-DN)', module: 'costing', group: 'Báo cáo', perm: 'report.view', keywords: 's37 the tinh gia thanh khoan muc 621 622 627 do dang', render: () => <CostCardScreen /> },
  { key: 'costing/cost-ledger', title: 'Sổ chi phí sản xuất, kinh doanh (S36-DN)', module: 'costing', group: 'Báo cáo', perm: 'report.view', keywords: 's36 so chi phi san xuat kinh doanh 154 621 622 627 641 642', render: () => <ProductionCostLedgerScreen /> },
  { key: 'costing/wip-openings', title: 'Chi phí dở dang đầu kỳ', module: 'costing', group: 'Danh mục', perm: 'cat.view', keywords: 'do dang dau ky 154 doi tuong tap hop chi phi cong trinh don hang hop dong khoan muc 621 622 623 627 so du ban dau', render: () => <CatalogScreen key="wip" spec={wipOpeningCatalog} /> },
  { key: 'costing/standard-costs', title: 'Giá thành định mức / kế hoạch', module: 'costing', group: 'Danh mục', perm: 'cat.view', keywords: 'gia thanh dinh muc ke hoach ty le san pham khoan muc nvl nhan cong san xuat chung', render: () => <CatalogScreen key="stdcost" spec={standardCostCatalog} /> },
  { key: 'costing/cost-variance', title: 'So sánh giá thành thực tế với định mức', module: 'costing', group: 'Báo cáo', perm: 'report.view', keywords: 'chenh lech gia thanh thuc te dinh muc ke hoach vuot', render: () => <CostVarianceScreen /> },
  { key: 'costing/customs-norms', title: 'Định mức thực tế nộp hải quan', module: 'costing', group: 'Báo cáo', perm: 'voucher.view', keywords: 'hai quan xuat khau gia cong sxxk quyet toan mau 27 16 dmtt ma hai quan', render: () => <CustomsNormScreen /> },
  { key: 'costing/customs-settlement', title: 'Quyết toán hải quan nhập - xuất - tồn', module: 'costing', group: 'Báo cáo', perm: 'voucher.view', keywords: 'hai quan quyet toan nhap xuat ton mau 25 26 15 bcqt nguyen lieu nhap khau san pham xuat khau gia cong sxxk e31 e62 e21 loai hinh', render: () => <CustomsSettlementScreen /> },
  { key: 'costing/boms', title: 'Định mức nguyên vật liệu', module: 'costing', group: 'Danh mục', perm: 'cat.view', keywords: 'bom dinh muc vat tu thanh pham hao hut phien ban duyet cay cau truc noi dung ban ve', render: () => <BomScreen /> },
  { key: 'costing/period-end', title: 'Thực hiện cuối kỳ', module: 'costing', group: 'Cuối kỳ', perm: 'voucher.view', render: () => <PeriodEndScreen /> },

  { key: 'assets/fixed', title: 'Tài sản cố định', module: 'assets', group: 'Danh mục', perm: 'cat.view', keywords: 'tscd 211 nguyen gia', render: () => <CatalogScreen key="fixed" spec={assetCatalog('fixed')} /> },
  { key: 'assets/tools', title: 'Công cụ dụng cụ, chi phí trả trước', module: 'assets', group: 'Danh mục', perm: 'cat.view', keywords: 'ccdc 242 153', render: () => <CatalogScreen key="tool" spec={assetCatalog('tool')} /> },
  { key: 'assets/schedule', title: 'Bảng tính khấu hao, phân bổ', module: 'assets', group: 'Báo cáo', perm: 'report.view', keywords: 'lich khau hao', render: () => <AssetScheduleScreen /> },
  { key: 'assets/opening', title: 'Khai báo TSCĐ, CCDC đầu kỳ', module: 'assets', group: 'Nghiệp vụ', perm: 'cat.edit', keywords: 'nhap excel tscd ccdc dau ky so du hao mon luy ke ban dau', render: () => <ImportScreen key="assets" initial="assets" /> },
  { key: 'assets/maintenance', title: 'Bảo trì thiết bị', module: 'assets', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'bao tri bao duong sua chua lon nang cap thiet bi may moc ke hoach lenh chi so gio may km dung may 2413', render: () => <MaintenanceScreen /> },
  { key: 'assets/counts', title: 'Kiểm kê tài sản', module: 'assets', group: 'Nghiệp vụ', perm: 'cat.view', keywords: 'kiem ke tscd ccdc hong mat bien ban', render: () => <AssetCountScreen /> },
  { key: 'assets/movement', title: 'Tình hình tăng giảm tài sản', module: 'assets', group: 'Báo cáo', perm: 'report.view', keywords: 'so tscd tang giam nguyen gia hao mon con lai het khau hao', render: () => <AssetMovementScreen /> },
  { key: 'assets/register', title: 'Sổ tài sản cố định (S21-DN)', module: 'assets', group: 'Báo cáo', perm: 'report.view', keywords: 'so tscd s21 ghi tang ghi giam ty le khau hao the tscd s23', render: () => <AssetRegisterScreen /> },
  { key: 'assets/usage', title: 'Sổ theo dõi TSCĐ, CCDC tại nơi sử dụng (S22-DN)', module: 'assets', group: 'Báo cáo', perm: 'report.view', keywords: 's22 tai noi su dung bo phan dieu chuyen cong cu dung cu', render: () => <AssetUsageScreen /> },
  { key: 'assets/construction-ledger', title: 'Sổ chi phí đầu tư xây dựng (S45-DN)', module: 'assets', group: 'Báo cáo', perm: 'report.view', keywords: 's45 xay dung co ban do dang 241 cong trinh dau tu', render: () => <ProductionCostLedgerScreen book="s45" /> },
  { key: 'assets/by-department', title: 'Khấu hao theo bộ phận', module: 'assets', group: 'Báo cáo', perm: 'report.view', keywords: 'khau hao phan bo bo phan tk chi phi vu viec dieu chuyen', render: () => <DepreciationByDepartmentScreen /> },
  { key: 'assets/period-end', title: 'Tính khấu hao, phân bổ', module: 'assets', group: 'Cuối kỳ', perm: 'voucher.view', keywords: 'kh pb cuoi thang', render: () => <PeriodEndScreen /> },
  { key: 'assets/asset-analysis', title: 'TSCĐ phân tích', module: 'assets', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'tai san co dinh nguyen gia hao mon con lai khau hao trong ky loai bo phan tinh trang cong nhom', render: () => <ReportEngineScreen code="assets/asset-analysis" /> },

  { key: 'tax/filings', title: 'Khai thuế', module: 'tax', group: 'Nghiệp vụ', perm: 'report.view', keywords: 'khai thue to khai lan dau bo sung nop to khai ma giao dich 01/gtgt 05/kk tncn co quan thue dai ly thue', render: () => <TaxFilingScreen /> },
  { key: 'tax/risky-suppliers', title: 'Danh sách NCC có rủi ro', module: 'tax', group: 'Nghiệp vụ', perm: 'cat.view', keywords: 'nha cung cap rui ro thue bo dia chi kinh doanh ngung hoat dong hoa don mst canh bao', render: () => <CatalogScreen key="risky" spec={riskyTaxpayerCatalog} /> },
  { key: 'tax/risky-import', title: 'Nhập danh sách NCC có rủi ro từ Excel', module: 'tax', group: 'Nghiệp vụ', perm: 'cat.edit', keywords: 'nhap excel ncc rui ro thue', render: () => <ImportScreen key="risky" initial="risky-taxpayers" /> },
  { key: 'tax/risky-purchases', title: 'Hoá đơn mua vào của NCC có rủi ro', module: 'tax', group: 'Báo cáo', perm: 'report.view', keywords: 'hoa don mua ncc rui ro thue gtgt dau vao khau tru', render: () => <RiskyPurchasesScreen /> },
  { key: 'tax/vat-out', title: 'Bảng kê hoá đơn bán ra', module: 'tax', group: 'Thuế GTGT', perm: 'report.view', keywords: 'gtgt dau ra 3331', render: () => <VatListScreen key="out" side="out" /> },
  { key: 'tax/vat-in', title: 'Bảng kê hoá đơn mua vào', module: 'tax', group: 'Thuế GTGT', perm: 'report.view', keywords: 'gtgt dau vao 133', render: () => <VatListScreen key="in" side="in" /> },
  { key: 'tax/vat-return', title: 'Tờ khai thuế GTGT (01/GTGT)', module: 'tax', group: 'Thuế GTGT', perm: 'report.view', keywords: 'to khai khau tru', render: () => <VatReturnScreen /> },
  { key: 'tax/vat-reduction', title: 'Phụ lục giảm thuế GTGT', module: 'tax', group: 'Thuế GTGT', perm: 'report.view', keywords: 'giam thue gtgt 8% 10% phu luc', render: () => <VatReductionScreen /> },
  { key: 'tax/vat-reconcile', title: 'Đối chiếu thuế GTGT sổ cái – bảng kê', module: 'tax', group: 'Thuế GTGT', perm: 'report.view', keywords: 'doi chieu 133 3331 lech bang ke', render: () => <VatReconcileScreen /> },
  { key: 'tax/noncash', title: 'Hoá đơn mua phải thanh toán không dùng tiền mặt', module: 'tax', group: 'Thuế GTGT', perm: 'report.view', keywords: 'khau tru thue dau vao 5 trieu tien mat chuyen khoan', render: () => <NonCashPaymentScreen /> },
  { key: 'tax/no-invoice', title: 'Bảng kê mua vào không có hoá đơn (01/TNDN)', module: 'tax', group: 'Thuế TNDN', perm: 'report.view', keywords: 'bang ke 01 tndn thu mua khong hoa don ca nhan cccd chi phi duoc tru', render: () => <NoInvoicePurchaseScreen /> },
  { key: 'tax/cit', title: 'Thuế TNDN tạm tính quý', module: 'tax', group: 'Thuế TNDN', perm: 'report.view', keywords: 'tndn 8211 3334 tam nop quy', render: () => <CitScreen /> },
  { key: 'tax/cit-annual', title: 'Quyết toán thuế TNDN (03/TNDN)', module: 'tax', group: 'Thuế TNDN', perm: 'report.view', keywords: 'quyet toan tndn 03 to khai nam chuyen lo 03-2a', render: () => <CitAnnualScreen /> },
  { key: 'tax/related-party', title: 'Giao dịch liên kết (Phụ lục I NĐ 255/2026)', module: 'tax', group: 'Thuế TNDN', perm: 'report.view', keywords: 'giao dich lien ket ben lien ket phu luc i nd 255 132 khong che lai vay 30% ebitda chuyen ky gia giao dich doc lap transfer pricing', render: () => <RelatedPartyScreen /> },
  { key: 'tax/excise', title: 'Thuế tiêu thụ đặc biệt, thuế xuất khẩu', module: 'tax', group: 'Thuế khác', perm: 'report.view', keywords: 'ttdb 3332 01/ttdb ruou bia thuoc la o to xuat khau 3333', render: () => <ExciseScreen /> },
  { key: 'tax/resource', title: 'Thuế tài nguyên', module: 'tax', group: 'Thuế khác', perm: 'voucher.view', keywords: 'tai nguyen 3336 01/tain khai thac dat da cat nuoc khoang san', render: () => <ResourceTaxScreen /> },
  { key: 'tax/contractor', title: 'Thuế nhà thầu nước ngoài', module: 'tax', group: 'Thuế khác', perm: 'voucher.view', keywords: 'nha thau nuoc ngoai fct 01 ntnn khau tru nop thay gtgt tndn 3334', render: () => <ContractorTaxScreen /> },
  { key: 'tax/payments', title: 'Nộp thuế & tiền chậm nộp', module: 'tax', group: 'Báo cáo', perm: 'report.view', keywords: 'nop thue no thue cham nop qua han 3331 3334 3335 33312 3332 3333 3338 nhap khau giay bao no', render: () => <TaxPaymentScreen /> },
  { key: 'tax/calendar', title: 'Lịch nộp thuế', module: 'tax', group: 'Báo cáo', perm: 'report.view', keywords: 'han nop to khai thue mon bai quyet toan', render: () => <TaxCalendarScreen /> },
  { key: 'tax/period-end', title: 'Khấu trừ thuế GTGT cuối kỳ', module: 'tax', group: 'Cuối kỳ', perm: 'voucher.view', keywords: '33311 1331', render: () => <PeriodEndScreen /> },

  { key: 'payroll/batches', title: 'Hạch toán tiền lương', module: 'payroll', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'lg bang luong hrm 334 338 bhxh thue tncn excel', render: () => <PayrollBatchScreen /> },
  { key: 'payroll/mappings', title: 'Bộ phận → TK chi phí lương', module: 'payroll', group: 'Danh mục', perm: 'cat.view', keywords: 'phong ban 622 627 641 642', render: () => <CatalogScreen spec={payrollMappingCatalog} /> },
  { key: 'payroll/payments', title: 'Trả lương, nộp bảo hiểm, thuế TNCN', module: 'payroll', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'tra luong 3341 nop bhxh bhyt bhtn kpcd 3383 3384 3386 3382 3335 tncn', render: () => <PayrollPaymentScreen /> },
  { key: 'payroll/summary', title: 'Tổng hợp tiền lương theo bộ phận', module: 'payroll', group: 'Sổ sách', perm: 'report.view', keywords: 'chi phi luong bo phan thang binh quan', render: () => <PayrollSummaryScreen /> },
  { key: 'payroll/hr-costs', title: 'Chi phí nhân sự từ HRM', module: 'payroll', group: 'Nghiệp vụ', perm: 'voucher.view', keywords: 'ns nha an suat an thue ngoai xe dua don 331 hrm', render: () => <HrCostBatchScreen /> },
  { key: 'payroll/hr-cost-mappings', title: 'Chi phí nhân sự từ HRM → TK', module: 'payroll', group: 'Danh mục', perm: 'cat.view', keywords: 'nha an thue ngoai xe dua don 627 642', render: () => <CatalogScreen spec={hrCostMappingCatalog} /> },
  { key: 'payroll/pit', title: 'Khấu trừ thuế TNCN', module: 'payroll', group: 'Nghiệp vụ', perm: 'report.view', keywords: 'thue tncn khau tru to khai 05/kk quyet toan chung tu khau tru nhan vien', render: () => <PitWithholdingScreen /> },
  { key: 'payroll/payslips', title: 'Bảng thanh toán tiền lương', module: 'payroll', group: 'Sổ sách', perm: 'report.view', keywords: 'bang luong nhan vien thuc linh ky nhan 02-ldtl', render: () => <PayslipSheetScreen /> },
  { key: 'payroll/employee-summary', title: 'Tổng hợp lương nhân viên', module: 'payroll', group: 'Sổ sách', perm: 'report.view', keywords: 'luong nhan vien ca nam thu nhap thue tncn', render: () => <EmployeeSummaryScreen /> },
  { key: 'payroll/ledger-334', title: 'Sổ chi tiết phải trả người lao động', module: 'payroll', group: 'Sổ sách', perm: 'report.view', keywords: '334 3341', render: () => <LedgerScreen screenKey="payroll/ledger-334" defaultAccount="3341" lockAccountPrefix="334" /> },

  { key: 'project/progress', title: 'Tình hình thực hiện dự án', module: 'project', group: 'Báo cáo', perm: 'report.view', keywords: 'tien do du an cong trinh du toan xuat hoa don ket chuyen gia von 632 154 qua han', render: () => <ProjectProgressScreen /> },
  { key: 'project/summary', title: 'Tổng hợp lãi lỗ dự án', module: 'project', group: 'Báo cáo', perm: 'report.view', keywords: 'doanh thu chi phi vu viec hop dong', render: () => <ProjectSummaryScreen /> },
  { key: 'project/budget-compare', title: 'So sánh ngân sách – thực hiện', module: 'project', group: 'Báo cáo', perm: 'report.view', keywords: 'ke hoach chenh lech', render: () => <BudgetCompareScreen /> },
  { key: 'project/construction', title: 'Hợp đồng xây dựng (doanh thu theo phần hoàn thành)', module: 'project', group: 'Nghiệp vụ', perm: 'report.view', keywords: 'hop dong xay dung chuan muc 15 vas 15 337 thanh toan theo tien do ke hoach khoi luong thuc hien phan cong viec hoan thanh ty le chi phi doanh thu 511 gia von 632 154 du toan thuong boi thuong', render: () => <ConstructionScreen /> },
  { key: 'project/estimates', title: 'Dự toán chi phí dự án', module: 'project', group: 'Ngân sách', perm: 'report.view', keywords: 'du toan cong trinh chi phi 621 622 627 lai du kien', render: () => <ProjectEstimateScreen /> },
  { key: 'project/budgets', title: 'Lập ngân sách', module: 'project', group: 'Ngân sách', perm: 'report.view', keywords: 'ke hoach chi phi doanh thu nam thang', render: () => <BudgetScreen /> },
  { key: 'project/list', title: 'Dự án, vụ việc', module: 'project', group: 'Danh mục', perm: 'cat.view', keywords: 'hop dong', render: () => <CatalogScreen spec={jobCatalog} /> },
  { key: 'project/job-analysis', title: 'Doanh thu – chi phí theo vụ việc', module: 'project', group: 'Báo cáo phân tích', perm: 'report.view', keywords: 'vu viec du an doanh thu gia von chi phi lai lo cong nhom', render: () => <ReportEngineScreen code="project/job-analysis" /> },

  { key: 'crm/overview', title: 'Tổng quan bán hàng', module: 'crm', group: 'Báo cáo', perm: 'crm.view', keywords: 'pheu ty le thanh cong', render: () => <CrmOverviewScreen /> },
  { key: 'crm/leads', title: 'Khách tiềm năng', module: 'crm', group: 'Nghiệp vụ', perm: 'crm.view', keywords: 'lead tiem nang tiep nhan phan bo trung', render: () => <LeadsScreen /> },
  { key: 'crm/pipeline', title: 'Cơ hội bán hàng', module: 'crm', group: 'Nghiệp vụ', perm: 'crm.view', keywords: 'kanban khach hang tiem nang bao gia', render: () => <PipelineScreen /> },
  { key: 'crm/cases', title: 'Phiếu yêu cầu / khiếu nại', module: 'crm', group: 'Nghiệp vụ', perm: 'crm.view', keywords: 'ticket ho tro khieu nai sla han xu ly cham soc sau ban', render: () => <CasesScreen /> },
  { key: 'crm/customer360', title: 'Hồ sơ khách hàng 360°', module: 'crm', group: 'Nghiệp vụ', perm: 'crm.view', keywords: 'ho so khach hang toan dien lich su giao dich dong thoi gian 360', render: () => <Customer360Screen /> },
  { key: 'crm/targets', title: 'Chỉ tiêu & dự báo doanh số', module: 'crm', group: 'Báo cáo', perm: 'crm.view', keywords: 'chi tieu ke hoach du bao doanh so quota pipeline forecast', render: () => <TargetsScreen /> },
  { key: 'crm/campaigns', title: 'Chiến dịch email / SMS', module: 'crm', group: 'Nghiệp vụ', perm: 'crm.view', keywords: 'quang cao email sms marketing dong y nhan tin tu choi chien dich', render: () => <CampaignsScreen /> },
  { key: 'crm/care-rules', title: 'Quy tắc chăm sóc tự động', module: 'crm', group: 'Danh mục', perm: 'crm.view', keywords: 'nhac cham soc tu dong sinh nhat khong mua hop dong het han sau ban', render: () => <CareRulesScreen /> },
  { key: 'crm/activities', title: 'Lịch chăm sóc khách hàng', module: 'crm', group: 'Nghiệp vụ', perm: 'crm.view', keywords: 'hoat dong goi dien gap mat hen', render: () => <ActivityScreen /> },
  { key: 'crm/segments', title: 'Phân hạng khách hàng', module: 'crm', group: 'Báo cáo', perm: 'crm.view', keywords: 'rfm vip than thiet roi bo lau khong mua cham soc', render: () => <CustomerSegmentScreen /> },
  { key: 'crm/performance', title: 'Hiệu quả bán hàng', module: 'crm', group: 'Báo cáo', perm: 'crm.view', keywords: 'ty le thang nhan vien phu trach nguon khach ly do that bai', render: () => <SalesPerformanceScreen /> },
  { key: 'crm/contacts', title: 'Người liên hệ', module: 'crm', group: 'Danh mục', perm: 'crm.view', keywords: 'danh ba lien he chuc vu sinh nhat nguoi quyet dinh', render: () => <ContactsScreen /> },
  { key: 'crm/pipelines', title: 'Quy trình bán hàng', module: 'crm', group: 'Danh mục', perm: 'sys.admin', keywords: 'giai doan pheu xac suat dung yen cau hinh', render: () => <PipelinesScreen /> },
  { key: 'crm/teams', title: 'Nhóm bán hàng', module: 'crm', group: 'Danh mục', perm: 'crm.view', keywords: 'truong nhom thanh vien phan quyen chuyen giao khach nghi viec', render: () => <CrmTeamsScreen /> },
  { key: 'crm/customers', title: 'Khách hàng', module: 'crm', group: 'Danh mục', perm: 'cat.view', render: () => <CatalogScreen spec={partnerCatalog('customer')} /> },

  { key: 'ai/assistant', title: 'Hỏi đáp số liệu', module: 'ai', group: 'Trợ lý', perm: 'ai.use', keywords: 'ai claude chat hoi dap tro ly', render: () => <AssistantScreen /> },
  // ---- Phân tích tài chính
  { key: 'analysis/ratios', title: 'Các chỉ số phân tích', module: 'analysis', group: 'Phân tích', perm: 'report.view', keywords: 'chi so tai chinh he so no von tu co thanh toan lai vay vong quay phai thu phai tra von luu dong tieu chuan ky truoc', render: () => <RatioScreen /> },
  { key: 'analysis/revenue', title: 'Doanh thu', module: 'analysis', group: 'Phân tích', perm: 'report.view', keywords: 'phan tich doanh thu lai gop theo thang khach hang mat hang bieu do', render: () => <SalesDashboard /> },
  { key: 'analysis/report', title: 'Báo cáo phân tích (nhận xét tình hình tài chính)', module: 'analysis', group: 'Phân tích', perm: 'ai.insights', keywords: 'bao cao phan tich nhan xet tinh hinh tai chinh ai giam doc', render: () => <InsightScreen /> },
  { key: 'analysis/mgmt-reports', title: 'Báo cáo quản trị tự thiết kế', module: 'analysis', group: 'Phân tích', perm: 'report.view', keywords: 'quan tri mau bao cao tu tao chi tieu cong thuc kpi', render: () => <MgmtReportScreen /> },

  { key: 'ai/insights', title: 'Nhận xét tình hình tài chính', module: 'ai', group: 'Trợ lý', perm: 'ai.insights', keywords: 'ai claude phan tich bao cao tai chinh nhan xet giam doc', render: () => <InsightScreen /> },
  { key: 'ai/my-machine', title: 'AI trên máy của tôi', module: 'ai', group: 'Trợ lý', perm: 'ai.use', keywords: 'ai cli claude chatgpt codex tai khoan ca nhan ghep may ket noi', render: () => <AiMyMachineScreen /> },
  { key: 'ai/agents', title: 'Agent tự động', module: 'ai', group: 'Trợ lý', perm: 'ai.agent', keywords: 'agent tu dong lay hoa don hop thu email imap viec cho duyet lich chay', render: () => <AgentScreen /> },
  { key: 'ai/admin', title: 'Quản trị AI', module: 'ai', group: 'Quản trị', perm: 'ai.admin', keywords: 'quan tri ai nha cung cap khoa api han muc token nhat ky claude openai ollama', render: () => <AiAdminScreen /> },
  { key: 'ai/anomalies', title: 'Soát xét chứng từ bất thường', module: 'ai', group: 'Kiểm soát', perm: 'report.view', keywords: 'trung hoa don quy am ban duoi gia von thieu mst nhap lau chi tien mat lon', render: () => <AnomalyScreen /> },

  { key: 'sys/companies', title: 'Đơn vị', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'cong ty chi nhanh', render: () => <CatalogScreen spec={companyCatalog} /> },
  { key: 'sys/modules', title: 'Phân hệ sử dụng', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'bat tat phan he an hien chuc nang danh dau chuc nang thuoc phan he dms wms mes ke toan module menu goi ke toan kho thuong mai nha may menu', render: () => <ModulesScreen /> },
  { key: 'sys/legal-documents', title: 'Văn bản pháp luật', module: 'sys', group: 'Quy định', keywords: 'van ban phap luat luat nghi dinh thong tu quyet dinh hieu luc thay the can cu', render: () => <LegalDocumentsScreen /> },
  { key: 'sys/legal-params', title: 'Soát tham số theo quy định', module: 'sys', group: 'Quy định', perm: 'sys.admin', keywords: 'soat tham so quy dinh thue suat han soat van ban can cu het hieu luc', render: () => <LegalParamsScreen /> },
  { key: 'sys/users', title: 'Người dùng', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'tai khoan dang nhap', render: () => <CatalogScreen spec={userCatalog} /> },
  { key: 'sys/login-sessions', title: 'Phiên đăng nhập', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'phien dang nhap online thu hoi dang xuat lich su dang nhap sai khoa tai khoan mo khoa chinh sach mat khau het han doi mat khau bao mat gioi han ip dia chi ip van phong vpn ldap active directory ad tai khoan cong ty sso dang nhap mot lan openid microsoft 365 entra azure google workspace chong quet du lieu bot ai crawler gioi han toc do rate limit han muc xuat', render: () => <LoginSessionsScreen /> },
  { key: 'sys/roles', title: 'Vai trò và quyền', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'phan quyen', render: () => <CatalogScreen spec={roleCatalog} /> },
  { key: 'sys/access-control', title: 'Phạm vi dữ liệu, xung đột quyền', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'phan quyen du lieu pham vi kho bo phan du an gioi han nguoi dung xung dot quyen phan tach nhiem vu sod kiem soat noi bo chap nhan rui ro', render: () => <AccessControlScreen /> },
  { key: 'sys/import', title: 'Nhập dữ liệu từ Excel', module: 'sys', group: 'Dữ liệu', perm: 'cat.edit', keywords: 'nhap excel so du dau ky ton kho danh muc khach hang mat hang', render: () => <ImportScreen /> },
  { key: 'sys/approval-rules', title: 'Quy trình phê duyệt', module: 'sys', group: 'Quản trị', perm: 'voucher.view', keywords: 'phe duyet nhieu cap cap duyet nguong so tien workflow truong phong giam doc', render: () => <ApprovalRuleScreen /> },
  { key: 'sys/approval-reminders', title: 'Nhắc duyệt quá hạn', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'nhac duyet qua han cho duyet bao len leo thang escalation phe duyet', render: () => <ApprovalReminderScreen /> },
  { key: 'sys/mail', title: 'Cấu hình thư điện tử', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'email smtp gui thu nhac viec', render: () => <MailSettingsScreen /> },
  { key: 'sys/sms', title: 'Tin nhắn SMS / Zalo', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'sms zalo zns tin nhan nhac no brandname', render: () => <SmsSettingsScreen /> },
  { key: 'sys/api-keys', title: 'Khoá API tích hợp', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'hrm ket noi', render: () => <ApiKeyScreen /> },
  { key: 'sys/integrations', title: 'Webhook & nhật ký API', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'webhook tich hop ket noi api goi ra su kien nhat ky api integration', render: () => <IntegrationScreen /> },
  { key: 'sys/issues', title: 'Góp ý / báo lỗi', module: 'sys', group: 'Quản trị', keywords: 'gop y bao loi hoi dap ho tro phieu yeu cau issue ticket huong dan', render: () => <IssueScreen /> },
  { key: 'sys/personal-data', title: 'Bảo vệ dữ liệu cá nhân', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'bao ve du lieu ca nhan dlcn chu the du lieu yeu cau xoa an danh xuat du lieu nguoi phu trach pdp', render: () => <PersonalDataScreen /> },
  { key: 'sys/settings', title: 'Tuỳ chọn đơn vị', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'tham so ky ke khai gtgt quy thang thue suat tndn ngay le nguong tien mat ty gia ghi so ngoai te binh quan dich danh', render: () => <CompanySettingsScreen /> },
  { key: 'sys/support', title: 'Thông tin hỗ trợ (hotline, email, hướng dẫn)', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'hotline email ho tro huong dan su dung lien he footer', render: () => <SupportSettingsScreen /> },
  { key: 'sys/audit', title: 'Nhật ký hệ thống', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'lich su thao tac dang nhap ai sua xoa audit', render: () => <AuditLogScreen /> },
  { key: 'sys/change-log', title: 'Nhật ký thay đổi dữ liệu', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'lich su thay doi truong gia tri cu moi ai sua sua gi audit trail', render: () => <ChangeLogScreen /> },
  { key: 'sys/error-log', title: 'Nhật ký lỗi hệ thống', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'loi he thong exception stack trace bao loi ma loi su co error log', render: () => <ErrorLogScreen /> },
  { key: 'sys/ops', title: 'Vận hành hệ thống', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'van hanh sao luu backup khoi phuc thu restore tac vu nen job o dia canh bao giam sat monitor', render: () => <OpsScreen /> },
  { key: 'report/center', title: 'Trung tâm báo cáo', module: 'report', group: 'Báo cáo', keywords: 'trung tam bao cao danh muc tim bao cao yeu thich dung gan day bo loc da luu so sach mau bieu', render: () => <ReportCenterScreen /> },
  { key: 'report/custom', title: 'Báo cáo tự thiết kế', module: 'report', group: 'Báo cáo', perm: 'report.view', keywords: 'bao cao tu thiet ke thiet ke bao cao cot tu tinh cong thuc nhom loc nguon so lieu', render: () => <CustomReportsScreen /> },
  { key: 'report/bi', title: 'Dashboard BI', module: 'report', group: 'Báo cáo', perm: 'report.view', keywords: 'dashboard bi bieu do chi so kpi bang dieu khien phan tich', render: () => <BiDashboardScreen /> },
  { key: 'report/settings', title: 'Phân quyền báo cáo', module: 'report', group: 'Quản trị', perm: 'sys.admin', keywords: 'phan quyen bao cao bat tat chi xem duoc xuat doi ten vai tro bao mat luong nhat ky xem xuat', render: () => <ReportSettingsScreen /> },
  { key: 'sys/import-history', title: 'Lịch sử nhập dữ liệu', module: 'sys', group: 'Quản trị', perm: 'sys.admin', keywords: 'lich su nhap excel xml sao ke tep goc hoan tac import kiem tra thu loi nhap', render: () => <ImportHistoryScreen /> },
  { key: 'sys/attachments', title: 'Dung lượng tệp đính kèm', module: 'sys', group: 'Dữ liệu', perm: 'voucher.view', keywords: 'tep dinh kem file dung luong luu tru hoa don pdf anh lon nhat', render: () => <AttachmentUsageScreen /> },
  { key: 'sys/backup', title: 'Sao lưu dữ liệu đơn vị', module: 'sys', group: 'Dữ liệu', perm: 'sys.admin', keywords: 'xuat excel toan bo du lieu luu tru', render: () => <BackupScreen /> },
];

/** Mục "Nhóm báo cáo" trong menu phân hệ Báo cáo: report/group/<phân hệ>. */
export const REPORT_GROUP_PREFIX = 'report/group/';
export const REPORT_GROUP_TITLE = 'Nhóm báo cáo';

/**
 * Nhóm báo cáo nằm trong menu phân hệ Báo cáo (ngay sau Trung tâm báo cáo): mỗi phân hệ một mục, mở Trung tâm báo cáo lọc theo phân hệ đó.
 * Shell ẩn nhóm không có báo cáo người dùng được xem (visibleScreens).
 */
SCREENS.splice(SCREENS.findIndex((s) => s.key === 'report/center') + 1, 0, ...MODULES.filter((m) => m.key !== 'fav' && m.key !== 'report').map((m): ScreenDef => ({
  key: REPORT_GROUP_PREFIX + m.key, title: m.title, module: 'report', group: REPORT_GROUP_TITLE, icon: m.icon as ReactElement<{ size?: number }>,
  keywords: `nhom bao cao ${m.title}`, render: () => <ReportCenterScreen module={m.key} />,
})));

/**
 * Nhóm cấp 2 trong menu trái (nhóm lớn tách nhỏ): mã chức năng → tên nhóm con. Chức năng không có ở đây nằm thẳng dưới nhóm cấp 1.
 * Thứ tự nhóm con theo chức năng đầu tiên của nhóm trong SCREENS.
 */
export const SUBGROUP: Record<string, string> = {
  'gl/summary-partner': 'Tổng hợp phát sinh', 'gl/summary-job': 'Tổng hợp phát sinh', 'gl/summary-stat': 'Tổng hợp phát sinh', 'gl/summary-sub': 'Tổng hợp phát sinh',
  'gl/contra-summary': 'Tổng hợp phát sinh', 'gl/account-balances': 'Số dư, bảng kê', 'gl/register': 'Số dư, bảng kê',
  'gl/trial-balance': 'Số liệu tổng hợp', 'gl/t-account': 'Số liệu tổng hợp', 'gl/expense-report': 'Quản trị phí', 'gl/expense-items': 'Quản trị phí', 'gl/fs-combined': 'Số liệu tổng hợp', 'gl/consolidation-links': 'Số liệu tổng hợp',
  'gl/fs-b01': 'Bộ báo cáo tài chính', 'gl/fs-b02': 'Bộ báo cáo tài chính', 'gl/fs-b03': 'Bộ báo cáo tài chính',
  'gl/fs-b03i': 'Bộ báo cáo tài chính', 'gl/fs-b09': 'Bộ báo cáo tài chính',
  'gl/pl-by-job': 'Phân tích', 'gl/ratios': 'Phân tích',
  'cash/requests': 'Thu, chi', 'cash/advances': 'Thu, chi', 'cash/receipt-from-invoices': 'Thu, chi', 'cash/payment-from-invoices': 'Thu, chi',
  'cash/print-batch': 'Thu, chi', 'cash/voucher-import': 'Thu, chi',
  'cash/bank-reconcile': 'Quỹ, ngân hàng', 'cash/payment-orders': 'Quỹ, ngân hàng', 'cash/cash-count': 'Quỹ, ngân hàng', 'cash/bank-confirm': 'Quỹ, ngân hàng', 'cash/fx-out-rate': 'Quỹ, ngân hàng',
  'cash/balances': 'Tiền', 'cash/forecast': 'Tiền', 'cash/loans': 'Tiền vay', 'cash/loan-schedule': 'Tiền vay',
  'ar/balances': 'Công nợ', 'ar/ledger': 'Công nợ', 'ar/fx-ledger': 'Công nợ', 'ar/aging': 'Công nợ', 'ar/aging-other': 'Công nợ', 'ar/invoice-payments': 'Công nợ',
  'ar/credit': 'Kiểm soát, nhắc nợ', 'ar/confirmations': 'Kiểm soát, nhắc nợ', 'ar/reminders': 'Kiểm soát, nhắc nợ',
  'tax/vat-out': 'Bảng kê, tờ khai', 'tax/vat-in': 'Bảng kê, tờ khai', 'tax/vat-return': 'Bảng kê, tờ khai', 'tax/vat-reduction': 'Bảng kê, tờ khai',
  'tax/vat-reconcile': 'Đối chiếu, kiểm soát', 'tax/noncash': 'Đối chiếu, kiểm soát',
  'sys/companies': 'Đơn vị, cấu hình', 'sys/modules': 'Đơn vị, cấu hình', 'sys/settings': 'Đơn vị, cấu hình', 'sys/mail': 'Đơn vị, cấu hình', 'sys/approval-rules': 'Đơn vị, cấu hình', 'sys/approval-reminders': 'Đơn vị, cấu hình',
  'sys/users': 'Người dùng, bảo mật', 'sys/login-sessions': 'Người dùng, bảo mật', 'sys/roles': 'Người dùng, bảo mật', 'sys/access-control': 'Người dùng, bảo mật', 'sys/api-keys': 'Người dùng, bảo mật', 'sys/integrations': 'Người dùng, bảo mật', 'sys/issues': 'Người dùng, bảo mật', 'sys/personal-data': 'Người dùng, bảo mật', 'sys/audit': 'Người dùng, bảo mật', 'sys/change-log': 'Người dùng, bảo mật', 'sys/error-log': 'Người dùng, bảo mật', 'sys/ops': 'Người dùng, bảo mật', 'sys/import-history': 'Người dùng, bảo mật',
};

export function screenByKey(key: string) {
  return SCREENS.find((s) => s.key === key);
}

export function moduleOf(key: ModuleKey) {
  return MODULES.find((m) => m.key === key)!;
}
