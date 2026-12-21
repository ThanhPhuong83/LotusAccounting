using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.IdentityModel.Tokens;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Erp")
    ?? throw new InvalidOperationException("Thiếu ConnectionStrings:Erp.");
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key phải dài tối thiểu 32 ký tự (đặt qua biến môi trường Jwt__Key ở máy chủ).");

builder.Services.AddHttpContextAccessor();
// 192: nhật ký lỗi hệ thống — mọi log Error có ngoại lệ (tiến trình nền, lỗi đã bắt) vào hàng đợi; ErrorMiddleware ghi lỗi chưa xử lý kèm mã lỗi.
var errorSink = new ErrorLogSink { Enabled = !string.Equals(builder.Configuration["ErrorLog:Enabled"], "false", StringComparison.OrdinalIgnoreCase) };
builder.Services.AddSingleton(errorSink);
builder.Logging.AddProvider(new ErrorLogLoggerProvider(errorSink));
builder.Services.AddSingleton(sp => new Db(connectionString, sp.GetRequiredService<IHttpContextAccessor>()));
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<SessionGuard>();
builder.Services.AddSingleton<IpAccessGuard>();
builder.Services.AddSingleton<ScrapeGuard>();
builder.Services.AddSingleton<LdapService>();
builder.Services.AddSingleton<SsoService>();
// Data Protection: mã hoá bí mật lưu CSDL (bí mật xác thực 2 lớp). Máy chủ thật đặt DataProtection__KeysPath (thư mục riêng, sao lưu kèm) —
// mất / đổi khoá thì bí mật cũ không giải được (người dùng phải cài lại 2 lớp). Không đặt: khoá mặc định của ASP.NET theo người dùng chạy dịch vụ.
var dpb = builder.Services.AddDataProtection().SetApplicationName("ScarletSails.Erp");
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath) dpb.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
builder.Services.AddSingleton<MfaService>();
builder.Services.AddSingleton<VoucherService>();
builder.Services.AddSingleton<TradeService>();
builder.Services.AddSingleton<PeriodEndService>();
builder.Services.AddSingleton<AssetService>();
builder.Services.AddSingleton<PayrollService>();
builder.Services.AddSingleton<HrCostService>();
builder.Services.AddSingleton<EInvoiceService>();
builder.Services.AddSingleton(builder.Configuration.GetSection("Assistant").Get<AssistantOptions>() ?? new AssistantOptions());
builder.Services.AddSingleton<AiGateway>();
builder.Services.AddSingleton<HrmClient>();
builder.Services.AddSingleton<AssistantService>();
builder.Services.AddSingleton<AiScheduleService>();
builder.Services.AddSingleton<CrmReminderService>();
builder.Services.AddSingleton<CrmCareService>();
builder.Services.AddSingleton<CrmCampaignService>();
builder.Services.AddSingleton<DebtReminderService>();
builder.Services.AddSingleton<RecurringVoucherService>();
builder.Services.AddSingleton<TodoDigestService>();
builder.Services.AddSingleton<ApprovalReminderService>();
builder.Services.AddSingleton<WebhookService>();
builder.Services.AddSingleton<IntraService>();
builder.Services.AddSingleton<ChangeLogService>();
builder.Services.AddSingleton<ErrorLogService>();
builder.Services.AddHostedService<ErrorLogWriter>();
builder.Services.AddSingleton<AttachmentStore>();
builder.Services.AddSingleton<OcrService>();
builder.Services.AddSingleton<ReceiptScanReader>();
builder.Services.AddSingleton<AiCliRelay>();
builder.Services.AddSingleton<MailboxClient>();
builder.Services.AddSingleton<AgentAi>();
builder.Services.AddSingleton<IAgent, InvoiceFetchAgent>();
builder.Services.AddSingleton<IAgent, InvoicePostAgent>();
builder.Services.AddSingleton<IAgent, BankMatchAgent>();
builder.Services.AddSingleton<IAgent, DebtCollectAgent>();
builder.Services.AddSingleton<IAgent, CloseReviewAgent>();
builder.Services.AddSingleton<IAgent, TaxReviewAgent>();
builder.Services.AddSingleton<IAgent, CashWatchAgent>();
builder.Services.AddSingleton<IAgent, StockWatchAgent>();
builder.Services.AddSingleton<AgentService>();
// Tác vụ nền (193): một bộ lập lịch cho mọi tác vụ — ghi trạng thái / lịch sử, chạy tay, cảnh báo ở màn Vận hành hệ thống.
builder.Services.AddSingleton<JobRegistry>();
builder.Services.AddSingleton<JobRunner>();
builder.Services.AddSingleton<JobControl>();
builder.Services.AddSingleton<OpsService>();
builder.Services.AddSingleton<ImportHistoryService>();
builder.Services.AddSingleton<ReportGate>();
builder.Services.AddHostedService<JobScheduler>();
builder.Services.AddSingleton<ReportExportQueue>();
builder.Services.AddHostedService<ReportExportWorker>();
builder.Services.AddHostedService<PushSender>();
builder.Services.AddSingleton<ReportScheduleService>();

// API trả/nhận JSON snake_case — trùng tên cột CSDL, dòng Dapper động trả thẳng ra được.
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.DictionaryKeyPolicy = null;
    o.SerializerOptions.TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver { Modifiers = { JsonDates.Check } };
});

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name",
        };
        // Phiên đăng nhập (181): token phải thuộc một phiên còn hiệu lực — đã đăng xuất / bị thu hồi / hết hạn / không thao tác quá giới hạn thì 401 kèm lý do.
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = async c =>
            {
                if (!Guid.TryParse(c.Principal?.FindFirst("sid")?.Value, out var sid))
                {
                    c.HttpContext.Items["auth_fail"] = "Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.";
                    c.Fail("no sid");
                    return;
                }
                var guard = c.HttpContext.RequestServices.GetRequiredService<SessionGuard>();
                var check = await guard.CheckAsync(sid, c.Request.Headers.ContainsKey(SessionGuard.BackgroundHeader));
                if (check.Reason is string reason)
                {
                    var policy = await guard.PolicyAsync();
                    c.HttpContext.Items["auth_fail"] = ScarletSails.Erp.Api.Domain.LoginRules.EndMessage(reason, policy.IdleMinutes);
                    c.Fail(reason);
                    return;
                }
                // Quyền lấy theo vai trò hiện hành, không theo lúc cấp token: thu quyền là mất ngay (tối đa 15 giây).
                var claims = (System.Security.Claims.ClaimsIdentity)c.Principal!.Identity!;
                foreach (var old in claims.FindAll(x => x.Type is "perm" or "adm").ToList()) claims.RemoveClaim(old);
                claims.AddClaim(new("adm", check.Admin ? "1" : "0"));
                claims.AddClaims(check.Perms.Distinct().Select(x => new System.Security.Claims.Claim("perm", x)));
                // Giới hạn IP (188): ngoài dải được phép → kết thúc phiên (lý do 'ip', hiện trong lịch sử phiên).
                var ipGuard = c.HttpContext.RequestServices.GetRequiredService<IpAccessGuard>();
                var remote = c.HttpContext.Connection.RemoteIpAddress;
                if (int.TryParse(c.Principal?.FindFirst("sub")?.Value, out var uid) && !await ipGuard.AllowedForUserAsync(uid, remote))
                {
                    await guard.RevokeSidAsync(sid, "ip");
                    c.HttpContext.Items["auth_fail"] = string.Format(ScarletSails.Erp.Api.Domain.IpAccessRules.EndedSession,
                        remote is null ? "?" : ScarletSails.Erp.Api.Domain.IpRule.Normalize(remote).ToString());
                    c.Fail("ip");
                }
            },
            OnChallenge = async c =>
            {
                if (c.HttpContext.Items["auth_fail"] is not string msg) return;
                c.HandleResponse();
                c.Response.StatusCode = 401;
                await c.Response.WriteAsJsonAsync(new { message = msg, code = "session_ended" });
            },
        };
    });
builder.Services.AddAuthorization();

// Nén phản hồi JSON (sổ chi tiết TK tổng hợp cả năm ~66 MB → ~4 MB) và nhận thân yêu cầu nén gzip / br (kết xuất bảng lớn).
// Thân giải nén bị giới hạn theo giới hạn của endpoint (mặc định 30 MB, kết xuất 128 MB) — chặn bom nén.
// gzip đứng trước (trình duyệt nhận cả hai thì chọn gzip): JSON ghi ra từng đoạn có flush nên br kém hơn (đo: gzip 4,1 MB, br 4,45 MB;
// mức Fastest: gzip 6,4 MB, br 9,6 MB). Mức Optimal tốn ~0,25 s CPU cho 66 MB — phản hồi thường chỉ vài KB.
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<GzipCompressionProvider>();
    o.Providers.Add<BrotliCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Optimal);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Optimal);
builder.Services.AddRequestDecompression();

var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().WithExposedHeaders(RowLimit.Header, "Content-Disposition", ScarletSails.Erp.Api.Domain.ImportHistoryRules.RunHeader)));

var app = builder.Build();

var db = app.Services.GetRequiredService<Db>();
await Migrator.RunAsync(db, app.Logger);
await JobRunner.RecoverAsync(db);
await AgentService.RecoverAsync(db);
await Seeder.RunAsync(db, app.Configuration, app.Logger, app.Services.GetRequiredService<VoucherService>(),
    app.Services.GetRequiredService<TradeService>());

// Sau nginx cùng máy (deploy/nginx-erp.conf): lấy IP người dùng từ X-Forwarded-For — chỉ tin proxy loopback (mặc định của ForwardedHeaders).
app.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto });
app.UseSecurityHeaders();
// Nhật ký gọi API bằng khoá (208) — ngoài ErrorMiddleware để ghi đúng mã trả về khi lỗi.
app.UseMiddleware<ApiCallLogMiddleware>();
app.UseMiddleware<ErrorMiddleware>();
// Không nén phản hồi đăng nhập (có khoá phiên); phản hồi khác xác thực bằng header nên không bị tấn công dò độ dài nén kiểu BREACH.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api/auth"), b => b.UseResponseCompression());
app.UseRequestDecompression();
app.UseCors();
app.UseAuthentication();
// Chống quét dữ liệu (236): bot AI → 403, quá tốc độ → 429, đọc bất thường → cảnh báo / kết thúc phiên; X-Robots-Tag cho mọi phản hồi API.
app.UseMiddleware<ScrapeGuardMiddleware>();
app.UseAuthorization();
// Điểm xuất tệp riêng gắn DataExport (237): trừ hạn mức xuất trong ngày, đóng dấu người xuất theo loại (sau khi đã kiểm quyền).
app.UseMiddleware<ExportGuardMiddleware>();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

var api = app.MapGroup("/api");
JsonDates.Http = app.Services.GetRequiredService<IHttpContextAccessor>();
// Ngày sai trong nội dung gửi lên: điểm cuối không có CompanyScope / RequirePerm thì báo ở đây (còn lại báo sau bước kiểm quyền).
api.AddEndpointFilter(async (ctx, next) =>
{
    var m = ctx.HttpContext.GetEndpoint()?.Metadata;
    if (m?.GetMetadata<PermGuardAttribute>() is null && m?.GetMetadata<CompanyScopedAttribute>() is null) JsonDates.ThrowIfBad(ctx.HttpContext);
    return await next(ctx);
});
// Kiểm tra kết nối cho thanh trạng thái (footer) của web — không cần đăng nhập, không lộ thông tin đơn vị.
api.MapGet("/ping", () => Results.Ok(new { status = "ok", server_time = DateTime.Now }));
SupportEndpoints.Map(api);
SystemEndpoints.Map(api);
LoginSecurityEndpoints.Map(api);
MfaService.Map(api);
PasskeyEndpoints.Map(api);
PasswordPolicyEndpoints.Map(api);
CatalogEndpoints.Map(api);
VoucherEndpoints.Map(api);
ReportEndpoints.Map(api);
TradeEndpoints.Map(api);
InvoiceMatchStore.Map(api);
PriceListEndpoints.Map(api);
PeriodEndEndpoints.Map(api);
FinancialEndpoints.Map(api);
ProjectBudgetEndpoints.Map(api);
CrmEndpoints.Map(api);
PayrollEndpoints.Map(api);
PayrollEmployeeEndpoints.Map(api);
TaxFilingEndpoints.Map(api);
RiskyTaxpayerEndpoints.Map(api);
WipOpeningEndpoints.Map(api);
OrderCostingEndpoints.Map(api);
OrderJourneyEndpoints.Map(api);
EInvoiceSeriesEndpoints.Map(api);
EInvoiceConnectionEndpoints.Map(api);
EInvoiceRegistrationEndpoints.Map(api);
EInvoiceErrorNoticeEndpoints.Map(api);
EInvoiceErrorListEndpoints.Map(api);
EInvoiceStockEndpoints.Map(api);
EInvoiceSummaryEndpoints.Map(api);
EInvoiceTaxNoticeEndpoints.Map(api);
EInvoiceMonitorEndpoints.Map(api);
StandardCostEndpoints.Map(api);
ItemUnitEndpoints.Map(api);
StockLevelEndpoints.Map(api);
DeliveryEndpoints.Map(api);
PurchaseRequestEndpoints.Map(api);
DeferredRevenueEndpoints.Map(api);
SegmentProfitEndpoints.Map(api);
SerialEndpoints.Map(api);
CommissionEndpoints.Map(api);
ServiceContractEndpoints.Map(api);
ExportEndpoints.Map(api);
EInvoiceEndpoints.Map(api);
OrderDocEndpoints.Map(api);
ModuleEndpoints.Map(api);
MobileEndpoints.Map(api);
BomEndpoints.Map(api);
CustomsNormEndpoints.Map(api);
CustomsSettlementEndpoints.Map(api);
QuoteRequestEndpoints.Map(api);
AssistantEndpoints.Map(api);
AssistantAgent.Map(api);
AiScheduleEndpoints.Map(api);
AiAdminEndpoints.Map(api);
MailEndpoints.Map(api);
PrintEndpoints.Map(api);
ImportEndpoints.Map(api);
ImportHistoryEndpoints.Map(api);
ReportCenterEndpoints.Map(api);
ReportEngineEndpoints.Map(api);
ReportScheduleEndpoints.Map(api);
CustomReportEndpoints.Map(api);
BiDashboardEndpoints.Map(api);
LegalEndpoints.Map(api);
SmsEndpoints.Map(api);
ApprovalReminderEndpoints.Map(api);
WebhookEndpoints.Map(api);
GridLayoutEndpoints.Map(api);
IssueEndpoints.Map(api);
PersonalDataEndpoints.Map(api);
DebtEndpoints.Map(api);
HrCostEndpoints.Map(api);
DebtSettlementEndpoints.Map(api);
CreditEndpoints.Map(api);
CashForecastEndpoints.Map(api);
CashReportEndpoints.Map(api);
CashRequestLoanEndpoints.Map(api);
AdvanceEndpoints.Map(api);
FxBookEndpoints.Map(api);
GeneralExtraEndpoints.Map(api);
ReceivableEndpoints.Map(api);
BadDebtEndpoints.Map(api);
InventoryProvisionEndpoints.Map(api);
PayableEndpoints.Map(api);
SupplierEvaluationEndpoints.Map(api);
AvailabilityEndpoints.Map(api);
RebateEndpoints.Map(api);
QcEndpoints.Map(api);
QcCheckEndpoints.Map(api);
NcrEndpoints.Map(api);
DefectEndpoints.Map(api);
AbnormalCostStore.Map(api);
ShopfloorEndpoints.Map(api);
StationEndpoints.Map(api);
ShopfloorOutputEndpoints.Map(api);
ShopfloorToolEndpoints.Map(api);
MachineEndpoints.Map(api);
LotEndpoints.Map(api);
MaintenanceEndpoints.Map(api);
SubcontractEndpoints.Map(api);
RoutingEndpoints.Map(api);
CloseChecklistEndpoints.Map(api);
AccessControlEndpoints.Map(api);
BudgetControlEndpoints.Map(api);
RelatedPartyEndpoints.Map(api);
IntraEndpoints.Map(api);
ConstructionEndpoints.Map(api);
CycleCountEndpoints.Map(api);
SalesEndpoints.Map(api);
PurchaseEndpoints.Map(api);
StockEndpoints.Map(api);
CostingExtraEndpoints.Map(api);
AssetExtraEndpoints.Map(api);
TaxExtraEndpoints.Map(api);
VatAllocationEndpoints.Map(api);
AnomalyEndpoints.Map(api);
SystemExtraEndpoints.Map(api);
ChangeLogEndpoints.Map(api);
ErrorLogEndpoints.Map(api);
OpsEndpoints.Map(api);
TaxCitEndpoints.Map(api);
TaxCitAnnualEndpoints.Map(api);
TaxVatReductionEndpoints.Map(api);
TaxPaymentEndpoints.Map(api);
TaxOtherEndpoints.Map(api);
ResourceTaxEndpoints.Map(api);
MgmtReportEndpoints.Map(api);
LoanScheduleEndpoints.Map(api);
CashRecurringEndpoints.Map(api);
MailTemplateEndpoints.Map(api);
FinancialCombinedEndpoints.Map(api);
BankReconEndpoints.Map(api);
PaymentOrderEndpoints.Map(api);
PromotionEndpoints.Map(api);
ExpenseItemEndpoints.Map(api);
ApprovalEndpoints.Map(api);
StatCodeEndpoints.Map(api);
VoucherRenumberEndpoints.Map(api);
ContractorTaxEndpoints.Map(api);
InvoiceReceiptEndpoints.Map(api);
TradeDashboardEndpoints.Map(api);
InputInvoiceEndpoints.Map(api);
SalePricingEndpoints.Map(api);
SalesXmlEndpoints.Map(api);
ContractEndpoints.Map(api);
CostBookEndpoints.Map(api);
ProductionOrderEndpoints.Map(api);
MrpEndpoints.Map(api);
MrpAdviceEndpoints.Map(api);
ScheduleEndpoints.Map(api);
ShiftPlanStore.Map(api);
OvertimeEndpoints.Map(api);
SetupMatrixStore.Map(api);
PlantEndpoints.Map(api);
PlantTransferEndpoints.Map(api);
TollEndpoints.Map(api);
ProductionPlanEndpoints.Map(api);
BinEndpoints.Map(api);
WmsEndpoints.Map(api);
WmsPickEndpoints.Map(api);
WmsOpsEndpoints.Map(api);
WmsDeviceEndpoints.Map(api);
DmsEndpoints.Map(api);
DmsFieldEndpoints.Map(api);
DmsMonitorEndpoints.Map(api);
DmsParEndpoints.Map(api);
DmsPriceEndpoints.Map(api);
DmsSurveyEndpoints.Map(api);
DmsDisplayEndpoints.Map(api);
DmsVanEndpoints.Map(api);
DmsNppEndpoints.Map(api);
DmsDeliveryEndpoints.Map(api);
FxLedgerEndpoints.Map(api);
PurchaseXmlEndpoints.Map(api);
ReceiptScanEndpoints.Map(api);
AiCliEndpoints.Map(api);
AgentEndpoints.Map(api);
DebtPromiseEndpoints.Map(api);
VoucherImportEndpoints.Map(api);
AssemblyEndpoints.Map(api);
CashCountEndpoints.Map(api);
BankConfirmEndpoints.Map(api);
VoucherTemplateEndpoints.Map(api);
TodoEndpoints.Map(api);
NotificationEndpoints.Map(api);
TradeImportEndpoints.Map(api);
CostImportEndpoints.Map(api);
PayrollPaymentEndpoints.Map(api);
ProjectExtraEndpoints.Map(api);
CrmExtraEndpoints.Map(api);
CrmContactEndpoints.Map(api);
CrmLeadEndpoints.Map(api);
CrmPipelineEndpoints.Map(api);
CrmTeamEndpoints.Map(api);
CrmCaseEndpoints.Map(api);
Crm360Endpoints.Map(api);
CrmCareEndpoints.Map(api);
CrmTargetEndpoints.Map(api);
CrmCampaignEndpoints.Map(api, app.Configuration);
PeriodCloseCheckEndpoints.Map(api);
AttachmentEndpoints.Map(api);

app.Run();
