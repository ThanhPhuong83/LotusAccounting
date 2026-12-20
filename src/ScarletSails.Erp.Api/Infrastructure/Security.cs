using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ScarletSails.Erp.Api.Infrastructure;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "scarletsails-erp";
    public string Audience { get; set; } = "scarletsails-erp-web";
    public string Key { get; set; } = "";
    /// <summary>Không dùng từ 181 — thời hạn phiên theo chính sách đăng nhập (login_policy.session_hours).</summary>
    public int Hours { get; set; } = 10;
}

/// <summary>Mã quyền. Vai trò gom các mã này; quản trị (is_admin) có tất cả.</summary>
public static class Perm
{
    public const string SysAdmin = "sys.admin";
    public const string CatView = "cat.view";
    public const string CatEdit = "cat.edit";
    public const string VoucherView = "voucher.view";
    public const string VoucherEdit = "voucher.edit";
    public const string VoucherPost = "voucher.post";
    public const string ReportView = "report.view";
    public const string ReportDesign = "report.design";
    public const string PeriodLock = "period.lock";
    public const string BudgetEdit = "budget.edit";
    public const string CrmView = "crm.view";
    public const string CrmEdit = "crm.edit";
    public const string CrmAll = "crm.all";
    public const string EInvoiceIssue = "einvoice.issue";
    public const string AiUse = "ai.use";
    public const string AiInsights = "ai.insights";
    public const string AiAdmin = "ai.admin";
    public const string AiAgent = "ai.agent";
    public const string CreditOverride = "credit.override";
    public const string CashApprove = "cash.approve";
    public const string PaymentRelease = "payment.release";
    public const string RebateEdit = "rebate.edit";
    public const string RebateApprove = "rebate.approve";
    public const string BomApprove = "bom.approve";
    public const string PlanApprove = "plan.approve";
    public const string QcEdit = "qc.edit";
    public const string QcApprove = "qc.approve";
    public const string RecallEdit = "recall.edit";
    public const string RecallApprove = "recall.approve";
    public const string MaintenanceEdit = "maintenance.edit";
    public const string MaintenanceApprove = "maintenance.approve";
    public const string SubcontractEdit = "subcontract.edit";
    public const string SubcontractApprove = "subcontract.approve";
    public const string CloseManage = "close.manage";
    public const string BudgetOverride = "budget.override";
    public const string PromoOverride = "promo.override";
    public const string DmsField = "dms.field";
    public const string DmsView = "dms.view";
    public const string DmsManage = "dms.manage";
    public const string DmsNpp = "dms.npp";
    public const string DmsDeliver = "dms.deliver";

    public static readonly string[] All =
        [SysAdmin, CatView, CatEdit, VoucherView, VoucherEdit, VoucherPost, ReportView, ReportDesign, PeriodLock, BudgetEdit, CrmView, CrmEdit, CrmAll, EInvoiceIssue, AiUse, AiInsights, AiAdmin, AiAgent, CreditOverride, CashApprove, PaymentRelease, RebateEdit, RebateApprove, BomApprove, PlanApprove, QcEdit, QcApprove, RecallEdit, RecallApprove, MaintenanceEdit, MaintenanceApprove, SubcontractEdit, SubcontractApprove, CloseManage, BudgetOverride, PromoOverride, DmsField, DmsView, DmsManage, DmsNpp, DmsDeliver];
}

/// <summary>PBKDF2-SHA256, dạng lưu: pbkdf2$vòng$salt$hash (base64).</summary>
public static class PasswordHasher
{
    private const int Iterations = 120_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    private static readonly string Decoy = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)));

    /// <summary>Tên đăng nhập không tồn tại: vẫn tính băm như thật để thời gian trả lời không cho biết tên nào có tài khoản.</summary>
    public static void VerifyDecoy(string password) => Verify(password, Decoy);

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2" || !int.TryParse(parts[1], out var iter)) return false;
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iter, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

public sealed class TokenService(JwtOptions options)
{
    /// <summary>Token của một phiên đăng nhập: sid = login_sessions.sid (kiểm ở mọi yêu cầu — SessionGuard), hết hạn theo chính sách phiên.</summary>
    public (string token, DateTime expires) Create(int userId, string username, string fullName, bool isAdmin, IEnumerable<string> perms, Guid sid, DateTime expires)
    {
        var claims = new List<Claim>
        {
            new("sub", userId.ToString()),
            new("sid", sid.ToString()),
            new("name", username),
            new("full_name", fullName),
            new("adm", isAdmin ? "1" : "0"),
        };
        claims.AddRange(perms.Distinct().Select(p => new Claim("perm", p)));

        var desc = new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            Expires = expires,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key)), SecurityAlgorithms.HmacSha256),
        };
        return (new JsonWebTokenHandler().CreateToken(desc), expires);
    }
}

public static class HttpContextExtensions
{
    public static int UserId(this HttpContext ctx)
        => int.Parse(ctx.User.FindFirst("sub")?.Value ?? throw new ErpException("Chưa đăng nhập.", 401));

    public static bool IsAdmin(this ClaimsPrincipal user) => user.FindFirst("adm")?.Value == "1";

    public static bool HasPerm(this ClaimsPrincipal user, string perm)
        => user.IsAdmin() || user.Claims.Any(c => c.Type == "perm" && c.Value == perm);

    /// <summary>Đơn vị đang làm việc — do CompanyScope gán từ header X-Company-Id.</summary>
    public static int CompanyId(this HttpContext ctx)
        => ctx.Items.TryGetValue("company_id", out var v) && v is int id
            ? id
            : throw new ErpException("Chưa chọn đơn vị làm việc.");

    /// <summary>Phân hệ đơn vị đang dùng (262); null = tất cả.</summary>
    public static string[]? Modules(this HttpContext ctx) => ctx.Items.TryGetValue("modules", out var v) ? v as string[] : null;

    /// <summary>Phạm vi dữ liệu của người dùng trong đơn vị đang làm việc (164); quản trị / ngoài CompanyScope = không giới hạn.</summary>
    public static Domain.DataScope DataScope(this HttpContext ctx)
        => ctx.Items.TryGetValue("data_scope", out var v) && v is Domain.DataScope s ? s : Domain.DataScope.None;

    /// <summary>Endpoint đã xử lý phạm vi dữ liệu (lọc danh sách / kiểm khi ghi) hoặc chỉ đọc danh mục — người bị giới hạn được dùng.</summary>
    public static TBuilder ScopeAware<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new ScopeAwareAttribute());

    /// <summary>
    /// Danh sách chọn ngoài phạm vi dữ liệu (hợp đồng, khế ước vay, lệnh bảo trì / sản xuất…): người bị giới hạn nhận danh sách rỗng thay vì lỗi
    /// (form chứng từ vẫn mở được, không lộ dữ liệu toàn đơn vị).
    /// </summary>
    public static TBuilder ScopeEmpty<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
        => builder.ScopeAware().AddEndpointFilter(async (ctx, next) =>
            ctx.HttpContext.DataScope().Restricted ? Results.Ok(Array.Empty<object>()) : await next(ctx));

    /// <summary>Endpoint yêu cầu mã quyền.</summary>
    /// <summary>Có ít nhất một trong các quyền.</summary>
    public static TBuilder RequireAnyPerm<TBuilder>(this TBuilder builder, params string[] perms) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new PermGuardAttribute()).AddEndpointFilter(async (ctx, next) =>
        {
            if (!perms.Any(p => ctx.HttpContext.User.HasPerm(p)))
                return Results.Json(new { message = "Bạn không có quyền thực hiện thao tác này." }, statusCode: 403);
            JsonDates.ThrowIfBad(ctx.HttpContext);
            return await next(ctx);
        });

    public static TBuilder RequirePerm<TBuilder>(this TBuilder builder, string perm) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new PermGuardAttribute()).AddEndpointFilter(async (ctx, next) =>
        {
            if (!ctx.HttpContext.User.HasPerm(perm))
                return Results.Json(new { message = "Bạn không có quyền thực hiện thao tác này." }, statusCode: 403);
            JsonDates.ThrowIfBad(ctx.HttpContext);
            return await next(ctx);
        });

    /// <summary>
    /// Nhóm endpoint theo đơn vị: đọc header X-Company-Id, kiểm người dùng được phép vào đơn vị đó.
    /// </summary>
    public static RouteGroupBuilder CompanyScope(this RouteGroupBuilder group)
    {
        group.WithMetadata(new CompanyScopedAttribute());
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (!int.TryParse(http.Request.Headers["X-Company-Id"], out var companyId))
                return Results.Json(new { message = "Chưa chọn đơn vị làm việc." }, statusCode: 400);

            var db = http.RequestServices.GetRequiredService<Db>();
            // Trả kết nối TRƯỚC khi chạy tiếp: giữ nó trong lúc endpoint mở kết nối riêng thì mỗi lượt gọi chiếm 2 kết nối,
            // số lượt cùng lúc chạm giới hạn vùng kết nối là mọi lượt chờ nhau tới hết giờ (đo 20/12/2026: 30 người / 18 kết nối → 5 lượt / giây).
            await using (var conn = await db.OpenAsync())
            {
                var (ok, modules) = await conn.QuerySingleOrDefaultAsync<(bool, string[]?)>("""
                    select true, c.modules from companies c
                    where c.id = @companyId and c.is_active
                      and (@admin or exists(select 1 from user_companies uc where uc.company_id = c.id and uc.user_id = @userId))
                    """, new { companyId, admin = http.User.IsAdmin(), userId = http.UserId() });
                if (!ok)
                    return Results.Json(new { message = "Bạn không được phép làm việc với đơn vị này." }, statusCode: 403);

                http.Items["company_id"] = companyId;
                // Phân hệ đơn vị đã tắt (262): không ghi được gì vào phân hệ đó.
                http.Items["modules"] = modules;
                if (Domain.AppModules.Blocks(modules, http.Request.Method, http.Request.Path) is { } off)
                    return Results.Json(new { message = Domain.AppModules.OffMessage(off), code = "module_off" }, statusCode: 403);
                // Phạm vi dữ liệu (164): người bị giới hạn chỉ dùng chức năng đã đánh dấu ScopeAware, còn lại chặn.
                if (!http.User.IsAdmin())
                {
                    var s = await conn.QuerySingleAsync<(int[]? W, int[]? S, int[]? J)>(
                        "select user_scope_ids(@companyId, @userId, 'warehouse'), user_scope_ids(@companyId, @userId, 'stat_code'), user_scope_ids(@companyId, @userId, 'job')",
                        new { companyId, userId = http.UserId() });
                    var scope = new Domain.DataScope(s.W, s.S, s.J);
                    http.Items["data_scope"] = scope;
                    if (scope.Restricted && http.GetEndpoint()?.Metadata.GetMetadata<ScopeAwareAttribute>() is null)
                        return Results.Json(new { message = Domain.DataScopeRules.Denied }, statusCode: 403);
                }
                // Trung tâm báo cáo (195): endpoint của báo cáo xét theo cấu hình từng báo cáo (bật / vai trò / được xuất) + ghi nhật ký xuất.
                if (http.RequestServices.GetService<Features.ReportGate>() is { } gate && await gate.CheckAsync(http, conn, companyId) is { } denied)
                    return denied;
            }
            if (http.GetEndpoint()?.Metadata.GetMetadata<PermGuardAttribute>() is null) JsonDates.ThrowIfBad(http);
            return await next(ctx);
        });
        return group;
    }
}

/// <summary>Endpoint có RequirePerm / RequireAnyPerm (bước đó báo lỗi ngày của nội dung gửi lên, xem JsonDates).</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class PermGuardAttribute : Attribute;

/// <summary>Endpoint thuộc nhóm CompanyScope.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class CompanyScopedAttribute : Attribute;

/// <summary>Đánh dấu endpoint dùng được khi người dùng bị giới hạn phạm vi dữ liệu.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class ScopeAwareAttribute : Attribute;

public static class Audit
{
    public static Task WriteAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx,
        int? companyId, int? userId, string action, string entity, object? entityId, string? detail = null)
        => conn.ExecuteAsync("""
            insert into audit_log(company_id, user_id, action, entity, entity_id, detail)
            values (@companyId, @userId, @action, @entity, @entityId, @detail)
            """, new { companyId, userId, action, entity, entityId = entityId?.ToString(), detail }, tx);
}
