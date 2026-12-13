using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="SecretEnv">TÊN biến môi trường trên máy chủ chứa mật khẩu (không gửi / lưu mật khẩu).</param>
/// <param name="SupplierTaxCode">MST đơn vị / chi nhánh khai với nhà cung cấp; trống = MST đơn vị.</param>
public sealed record EInvoiceConnectionInput(string Name, string Provider, string Environment, string? ApiUrl, string? Username, string? SecretEnv,
    string? SupplierTaxCode, int? TimeoutSeconds, bool IsDefault, bool IsActive = true, string? Note = null);

/// <summary>
/// Kết nối nhà cung cấp hoá đơn điện tử (170): một đơn vị có nhiều kết nối (nhiều nhà cung cấp, nhiều tài khoản / chi nhánh, thử / chính thức);
/// một kết nối mặc định; ký hiệu hoá đơn chọn kết nối riêng. Kết nối đã có hoá đơn / ký hiệu dùng: không xoá (ngừng dùng).
/// </summary>
public static class EInvoiceConnectionEndpoints
{
    internal sealed record Row(int Id, string Name, string Provider, string Environment, string? ApiUrl, string? Username, string? SecretEnv,
        string? SupplierTaxCode, int TimeoutSeconds, bool IsDefault, bool IsActive);

    internal const string Columns = """
        id as "Id", name as "Name", provider as "Provider", environment as "Environment", api_url as "ApiUrl", username as "Username",
        secret_env as "SecretEnv", supplier_tax_code as "SupplierTaxCode", timeout_seconds as "TimeoutSeconds", is_default as "IsDefault", is_active as "IsActive"
        """;

    internal static EInvoiceConnection ToConnection(Row r) => new(r.Environment, r.ApiUrl, r.Username,
        string.IsNullOrWhiteSpace(r.SecretEnv) ? null : Environment.GetEnvironmentVariable(r.SecretEnv), r.SupplierTaxCode, r.TimeoutSeconds, r.SecretEnv);

    internal static Task<Row?> ByIdAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id)
        => conn.QuerySingleOrDefaultAsync<Row?>($"select {Columns} from einvoice_connections where id = @id and company_id = @companyId", new { id, companyId }, tx);

    /// <summary>Kết nối dùng cho ký hiệu: kết nối riêng của ký hiệu, không có thì mặc định. null = đơn vị chưa có kết nối.</summary>
    internal static Task<Row?> ForSeriesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string template, string serial)
        => conn.QuerySingleOrDefaultAsync<Row?>($"""
            select {Columns} from einvoice_connections
            where company_id = @companyId and id = coalesce(
                (select connection_id from einvoice_series where company_id = @companyId and template_code = @template and serial = @serial),
                (select id from einvoice_connections where company_id = @companyId and is_default))
            """, new { companyId, template, serial }, tx);

    private sealed class ListRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Provider { get; set; } = "";
        public string Environment { get; set; } = "";
        public string? ApiUrl { get; set; }
        public string? Username { get; set; }
        public string? SecretEnv { get; set; }
        public string? SupplierTaxCode { get; set; }
        public int TimeoutSeconds { get; set; }
        public bool IsDefault { get; set; }
        public bool IsActive { get; set; }
        public string? Note { get; set; }
        public int Series { get; set; }
        public int Issued { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    private static readonly Regex EnvName = new("^[A-Za-z_][A-Za-z0-9_]{0,99}$");
    private static readonly Regex TaxCode = new(@"^\d{10}(-\d{3})?$");

    /// <summary>Kiểm tra dữ liệu kết nối (dùng chung cho danh mục kết nối và màn cấu hình — kết nối mặc định).</summary>
    internal static void Validate(EInvoiceConnectionInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Name)) throw new ErpException("Chưa nhập tên kết nối.");
        if (i.Name.Trim().Length > 100) throw new ErpException("Tên kết nối tối đa 100 ký tự.");
        var p = EInvoiceProviders.Get(i.Provider);
        if (i.Environment is not ("test" or "production")) throw new ErpException("Môi trường phải là test hoặc production.");
        if (p.TestOnly && i.Environment != "test") throw new ErpException("Nhà cung cấp giả lập chỉ dùng ở môi trường thử.");
        if (!string.IsNullOrWhiteSpace(i.SecretEnv) && !EnvName.IsMatch(i.SecretEnv.Trim()))
            throw new ErpException("Tên biến môi trường chứa mật khẩu chỉ gồm chữ, số, gạch dưới.");
        if (!string.IsNullOrWhiteSpace(i.ApiUrl)
            && (!Uri.TryCreate(i.ApiUrl.Trim(), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https")
                || (i.Environment == "production" && url.Scheme != Uri.UriSchemeHttps)))
            throw new ErpException("Địa chỉ API phải là URL đầy đủ (bắt buộc https ở môi trường chính thức).");
        if (!string.IsNullOrWhiteSpace(i.SupplierTaxCode) && !TaxCode.IsMatch(i.SupplierTaxCode.Trim()))
            throw new ErpException("Mã số thuế phát hành phải 10 số hoặc 10 số-3 số (chi nhánh).");
        if (i.TimeoutSeconds is int t && (t < 10 || t > 600)) throw new ErpException("Thời gian chờ từ 10 đến 600 giây.");
        if (p.Code is not ("none" or "sandbox"))
        {
            if (string.IsNullOrWhiteSpace(i.ApiUrl)) throw new ErpException($"Nhập địa chỉ API của {p.Name}" + (p.ApiUrlHint is { } h ? $" (tài liệu nhà cung cấp: {h})." : "."));
            if (string.IsNullOrWhiteSpace(i.Username)) throw new ErpException("Nhập tài khoản kết nối do nhà cung cấp cấp.");
            if (string.IsNullOrWhiteSpace(i.SecretEnv)) throw new ErpException("Nhập tên biến môi trường trên máy chủ chứa mật khẩu.");
        }
        if (i.IsDefault && !i.IsActive) throw new ErpException("Kết nối mặc định phải đang dùng.");
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Thêm / sửa kết nối; id null = thêm. Đặt mặc định thì bỏ mặc định kết nối khác. Trả id.</summary>
    internal static async Task<int> SaveAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, int? id, EInvoiceConnectionInput i)
    {
        Validate(i);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from einvoice_connections where company_id = @companyId and name = @name and id <> coalesce(@id, 0))",
                new { companyId, name = i.Name.Trim(), id }, tx))
            throw new ErpException($"Đã có kết nối tên \"{i.Name.Trim()}\".", 409);
        var isDefault = i.IsDefault || !await conn.ExecuteScalarAsync<bool>(
            "select exists(select 1 from einvoice_connections where company_id = @companyId and is_default and id <> coalesce(@id, 0))", new { companyId, id }, tx);
        if (id is int oid)
        {
            var old = await ByIdAsync(conn, tx, companyId, oid) ?? throw new ErpException("Không tìm thấy kết nối.", 404);
            if (old.IsDefault && !i.IsDefault) throw new ErpException("Đây là kết nối mặc định — chọn kết nối khác làm mặc định trước.");
            // Đã cấp số qua kết nối: không đổi nhà cung cấp (số hoá đơn / tra cứu / huỷ phải gửi đúng hệ thống đã phát hành).
            if (old.Provider != i.Provider && await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from einvoices where connection_id = @oid and invoice_no is not null)", new { oid }, tx))
                throw new ErpException("Kết nối đã có hoá đơn phát hành — không đổi nhà cung cấp (thêm kết nối mới).", 409);
            if (!i.IsActive && await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from einvoice_series where connection_id = @oid and is_active)", new { oid }, tx))
                throw new ErpException("Còn ký hiệu đang dùng gắn kết nối này — chuyển ký hiệu sang kết nối khác trước.", 409);
        }
        if (isDefault) await conn.ExecuteAsync("update einvoice_connections set is_default = false where company_id = @companyId and is_default and id <> coalesce(@id, 0)",
            new { companyId, id }, tx);
        var p = new
        {
            companyId, id, userId, name = i.Name.Trim(), i.Provider, i.Environment, api = Blank(i.ApiUrl), user = Blank(i.Username), env = Blank(i.SecretEnv),
            tax = Blank(i.SupplierTaxCode), timeout = i.TimeoutSeconds ?? 90, isDefault, active = i.IsActive, note = Blank(i.Note),
        };
        if (id is null)
            id = await conn.ExecuteScalarAsync<int>("""
                insert into einvoice_connections(company_id, name, provider, environment, api_url, username, secret_env, supplier_tax_code, timeout_seconds,
                    is_default, is_active, note, created_by, updated_by)
                values (@companyId, @name, @Provider, @Environment, @api, @user, @env, @tax, @timeout, @isDefault, @active, @note, @userId, @userId) returning id
                """, p, tx);
        else
            await conn.ExecuteAsync("""
                update einvoice_connections set name = @name, provider = @Provider, environment = @Environment, api_url = @api, username = @user, secret_env = @env,
                       supplier_tax_code = @tax, timeout_seconds = @timeout, is_default = @isDefault, is_active = @active, note = @note,
                       updated_by = @userId, updated_at = now()
                where id = @id and company_id = @companyId
                """, p, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "save", "einvoice_connections", id.Value, $"{p.name} {i.Provider} {i.Environment}");
        return id.Value;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoice/connections").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<ListRow>("""
                select c.id, c.name, c.provider, c.environment, c.api_url, c.username, c.secret_env, c.supplier_tax_code, c.timeout_seconds, c.is_default,
                       c.is_active, c.note,
                       (select count(*) from einvoice_series s where s.company_id = c.company_id
                           and (s.connection_id = c.id or (s.connection_id is null and c.is_default)))::int as series,
                       (select count(*) from einvoices e where e.connection_id = c.id and e.invoice_no is not null)::int as issued,
                       c.updated_at::timestamp as updated_at
                from einvoice_connections c where c.company_id = @companyId order by c.is_default desc, c.is_active desc, c.name
                """, new { companyId = ctx.CompanyId() })).ToList();
            return Results.Ok(rows.Select(r =>
            {
                var p = EInvoiceProviders.All.FirstOrDefault(x => x.Code == r.Provider);
                return new
                {
                    id = r.Id, name = r.Name, provider = r.Provider, provider_name = p?.Name ?? r.Provider, environment = r.Environment, api_url = r.ApiUrl,
                    username = r.Username, secret_env = r.SecretEnv, supplier_tax_code = r.SupplierTaxCode, timeout_seconds = r.TimeoutSeconds,
                    is_default = r.IsDefault, is_active = r.IsActive, note = r.Note, series = r.Series, issued = r.Issued, updated_at = r.UpdatedAt,
                    // Chỉ cho biết máy chủ đã đặt biến môi trường hay chưa — không trả mật khẩu.
                    secret_set = !string.IsNullOrWhiteSpace(r.SecretEnv) && !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(r.SecretEnv)),
                    needs_provider_template = p?.NeedsProviderTemplate ?? false, needs_agreement = p?.NeedsAgreement ?? false,
                };
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, EInvoiceConnectionInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var id = await SaveAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), null, i);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, EInvoiceConnectionInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await SaveAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), id, i);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await ByIdAsync(conn, null, companyId, id) ?? throw new ErpException("Không tìm thấy kết nối.", 404);
            if (r.IsDefault) throw new ErpException("Không xoá kết nối mặc định.", 409);
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from einvoices where connection_id = @id) or exists(select 1 from einvoice_series where connection_id = @id)
                    """, new { id }))
                throw new ErpException("Kết nối đã có hoá đơn hoặc ký hiệu dùng — không xoá được, bỏ chọn \"Đang dùng\" để ngừng dùng.", 409);
            await conn.ExecuteAsync("delete from einvoice_connections where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "einvoice_connections", id, r.Name);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Thử đăng nhập nhà cung cấp bằng tài khoản + mật khẩu (biến môi trường) của kết nối.
        g.MapPost("/{id:int}/test", async (HttpContext ctx, Db db, int id, CancellationToken ct) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync(ct);
            var r = await ByIdAsync(conn, null, companyId, id) ?? throw new ErpException("Không tìm thấy kết nối.", 404);
            var message = await EInvoiceProviders.Get(r.Provider).TestAsync(ToConnection(r), ct);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "test", "einvoice_connections", id, message);
            return Results.Ok(new { message });
        }).RequirePerm(Perm.SysAdmin);
    }
}
