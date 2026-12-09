using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Erp")
    ?? throw new InvalidOperationException("Thiếu ConnectionStrings:Erp.");
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key phải dài tối thiểu 32 ký tự (đặt qua biến môi trường Jwt__Key ở máy chủ).");

builder.Services.AddSingleton(new Db(connectionString));
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<VoucherService>();
builder.Services.AddSingleton<TradeService>();
builder.Services.AddSingleton<PeriodEndService>();
builder.Services.AddSingleton<AssetService>();
builder.Services.AddSingleton<PayrollService>();
builder.Services.AddSingleton<HrCostService>();
builder.Services.AddSingleton<EInvoiceService>();
builder.Services.AddSingleton(builder.Configuration.GetSection("Assistant").Get<AssistantOptions>() ?? new AssistantOptions());
builder.Services.AddSingleton<AssistantService>();
builder.Services.AddSingleton<CrmReminderService>();
builder.Services.AddHostedService<CrmReminderWorker>();
builder.Services.AddSingleton<DebtReminderService>();
builder.Services.AddHostedService<DebtReminderWorker>();
builder.Services.AddSingleton<RecurringVoucherService>();
builder.Services.AddSingleton<TodoDigestService>();
builder.Services.AddHostedService<TodoDigestWorker>();
builder.Services.AddHostedService<RecurringVoucherWorker>();

// API trả/nhận JSON snake_case — trùng tên cột CSDL, dòng Dapper động trả thẳng ra được.
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.DictionaryKeyPolicy = null;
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
    });
builder.Services.AddAuthorization();

var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().WithExposedHeaders(RowLimit.Header, "Content-Disposition")));

var app = builder.Build();

var db = app.Services.GetRequiredService<Db>();
await Migrator.RunAsync(db, app.Logger);
await Seeder.RunAsync(db, app.Configuration, app.Logger, app.Services.GetRequiredService<VoucherService>(),
    app.Services.GetRequiredService<TradeService>());

app.UseMiddleware<ErrorMiddleware>();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

var api = app.MapGroup("/api");
SystemEndpoints.Map(api);
CatalogEndpoints.Map(api);
VoucherEndpoints.Map(api);
ReportEndpoints.Map(api);
TradeEndpoints.Map(api);
PriceListEndpoints.Map(api);
PeriodEndEndpoints.Map(api);
FinancialEndpoints.Map(api);
ProjectBudgetEndpoints.Map(api);
CrmEndpoints.Map(api);
PayrollEndpoints.Map(api);
ExportEndpoints.Map(api);
EInvoiceEndpoints.Map(api);
AssistantEndpoints.Map(api);
MailEndpoints.Map(api);
PrintEndpoints.Map(api);
ImportEndpoints.Map(api);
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
PayableEndpoints.Map(api);
SalesEndpoints.Map(api);
PurchaseEndpoints.Map(api);
StockEndpoints.Map(api);
CostingExtraEndpoints.Map(api);
AssetExtraEndpoints.Map(api);
TaxExtraEndpoints.Map(api);
AnomalyEndpoints.Map(api);
SystemExtraEndpoints.Map(api);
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
PurchaseXmlEndpoints.Map(api);
VoucherImportEndpoints.Map(api);
AssemblyEndpoints.Map(api);
CashCountEndpoints.Map(api);
BankConfirmEndpoints.Map(api);
VoucherTemplateEndpoints.Map(api);
TodoEndpoints.Map(api);
TradeImportEndpoints.Map(api);
PayrollPaymentEndpoints.Map(api);
ProjectExtraEndpoints.Map(api);
CrmExtraEndpoints.Map(api);
PeriodCloseCheckEndpoints.Map(api);
AttachmentEndpoints.Map(api);

app.Run();
