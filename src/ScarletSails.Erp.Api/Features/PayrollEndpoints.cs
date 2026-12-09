using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PayrollBatchInput(int Year, int Month, List<PayrollLine> Lines);
public sealed record ApiKeyInput(string Name);

/// <summary>
/// Hạch toán lương từ bảng tổng hợp theo bộ phận (nhập tay, Excel, hoặc HRM đẩy qua API có khoá).
/// Mỗi tháng một chứng từ hệ thống LG ngày cuối tháng; nhận lại bảng tháng đó = thay chứng từ cũ.
/// </summary>
public sealed class PayrollService(Db db, VoucherService vouchers)
{
    public async Task<object> SaveAsync(int companyId, int userId, string source, PayrollBatchInput input)
    {
        if (input.Year is < 2000 or > 2100 || input.Month is < 1 or > 12) throw new ErpException("Kỳ lương không hợp lệ.");
        var lines = PayrollRules.Normalize(input.Lines ?? []);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('payroll:' || @companyId))", new { companyId }, tx);
        var maps = (await conn.QueryAsync<PayrollMapping>("""
            select department as "Department", expense_account as "ExpenseAccount", job_id as "JobId",
                   deduct_account as "DeductAccount", deduct_partner_id as "DeductPartnerId"
            from payroll_mappings where company_id = @companyId
            """, new { companyId }, tx)).ToDictionary(m => PayrollRules.Key(m.Department));
        var gen = PayrollRules.Build(lines, maps);

        await RemoveAsync(conn, tx, companyId, input.Year, input.Month);
        var end = new DateTime(input.Year, input.Month, 1).AddMonths(1).AddDays(-1);
        var voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(
            "LG", null, end, null, null, null, null, null, $"Hạch toán tiền lương tháng {input.Month:00}/{input.Year}", "VND", 1, null, null, 0, true,
            gen.Select(g => new VoucherLineInput(g.Debit, g.Credit, g.Amount, g.Description, g.PartnerId, g.JobId)).ToList()));

        var batchId = await conn.ExecuteScalarAsync<int>("""
            insert into payroll_batches(company_id, year, month, source, voucher_id, total_gross, total_net, created_by)
            values (@companyId, @Year, @Month, @source, @voucherId, @gross, @net, @userId) returning id
            """, new { companyId, input.Year, input.Month, source, voucherId, gross = lines.Sum(l => l.Gross), net = lines.Sum(l => l.Net ?? 0), userId }, tx);
        foreach (var l in lines)
            await conn.ExecuteAsync("""
                insert into payroll_batch_lines(batch_id, department, headcount, gross, emp_si, emp_hi, emp_ui, pit, other_deduct,
                                                co_si, co_hi, co_ui, co_union, net, emp_union)
                values (@batchId, @Department, @Headcount, @Gross, @EmpSi, @EmpHi, @EmpUi, @Pit, @OtherDeduct, @CoSi, @CoHi, @CoUi, @CoUnion, @Net, @EmpUnion)
                """, new { batchId, l.Department, l.Headcount, l.Gross, l.EmpSi, l.EmpHi, l.EmpUi, l.Pit, l.OtherDeduct, l.CoSi, l.CoHi, l.CoUi, l.CoUnion, l.Net, l.EmpUnion }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "post", "payroll", batchId, $"{input.Month:00}/{input.Year} {source} {lines.Sum(l => l.Gross):0}");
        await tx.CommitAsync();
        return new { batch_id = batchId, voucher_id = voucherId, total_gross = lines.Sum(l => l.Gross), lines = gen.Count };
    }

    public async Task DeleteAsync(int companyId, int userId, int year, int month)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (!await RemoveAsync(conn, tx, companyId, year, month)) throw new ErpException("Tháng này chưa hạch toán lương.", 404);
        await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "payroll", null, $"{month:00}/{year}");
        await tx.CommitAsync();
    }

    private static async Task<bool> RemoveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int year, int month)
    {
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, new DateTime(year, month, 1).AddMonths(1).AddDays(-1));
        var row = await conn.QuerySingleOrDefaultAsync<BatchRef>(
            "select id as \"Id\", voucher_id as \"VoucherId\" from payroll_batches where company_id = @companyId and year = @year and month = @month for update",
            new { companyId, year, month }, tx);
        if (row is null) return false;
        if (row.VoucherId is long v) await conn.ExecuteAsync("delete from vouchers where id = @v and company_id = @companyId", new { v, companyId }, tx);
        await conn.ExecuteAsync("delete from payroll_batches where id = @id", new { id = row.Id }, tx);
        return true;
    }

    private sealed record BatchRef(int Id, long? VoucherId);
}

public static class PayrollEndpoints
{
    // Tiêu đề cột tệp Excel (chấp nhận vài cách gọi phổ biến của phần mềm nhân sự).
    private static readonly Dictionary<string, string[]> Headers = new()
    {
        ["department"] = ["Bộ phận", "Phòng ban", "Bộ phận / phòng ban"],
        ["headcount"] = ["Số người", "Số lao động", "Số NV"],
        ["gross"] = ["Tổng thu nhập", "Tổng lương", "Tổng thu nhập tính vào chi phí"],
        ["emp_si"] = ["BHXH NLĐ", "BHXH người lao động"],
        ["emp_hi"] = ["BHYT NLĐ", "BHYT người lao động"],
        ["emp_ui"] = ["BHTN NLĐ", "BHTN người lao động"],
        ["pit"] = ["Thuế TNCN", "Thuế thu nhập cá nhân"],
        ["other_deduct"] = ["Khấu trừ khác", "Các khoản khấu trừ khác"],
        ["co_si"] = ["BHXH DN", "BHXH doanh nghiệp"],
        ["co_hi"] = ["BHYT DN", "BHYT doanh nghiệp"],
        ["co_ui"] = ["BHTN DN", "BHTN doanh nghiệp"],
        ["co_union"] = ["KPCĐ", "Kinh phí công đoàn"],
        ["emp_union"] = ["Đoàn phí", "Đoàn phí công đoàn", "Đoàn phí NLĐ"],
        ["net"] = ["Thực lĩnh", "Thực nhận"],
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/payroll").RequireAuthorization().CompanyScope();

        SimpleCrud.Map(g, new CrudSpec("/mappings", "payroll_mappings", "bộ phận",
        [
            new("department", "Bộ phận", Required: true, MaxLength: 150),
            new("expense_account", "TK chi phí", Required: true, MaxLength: 20),
            new("job_id", "Vụ việc", FieldType.Int),
            new("deduct_account", "TK khấu trừ khác", MaxLength: 20),
            new("deduct_partner_id", "Đối tượng khấu trừ khác", FieldType.Int),
        ],
        """
        select m.id, m.department, m.expense_account, a.name as account_name, m.job_id, j.code as job_code,
               m.deduct_account, m.deduct_partner_id, dp.code as deduct_partner_code
        from payroll_mappings m left join accounts a on a.company_id = m.company_id and a.code = m.expense_account
        left join jobs j on j.id = m.job_id left join partners dp on dp.id = m.deduct_partner_id
        where m.company_id = @company_id order by m.department
        """, ValidateMapping), Perm.CatView, Perm.CatEdit);

        g.MapGet("/batches", async (HttpContext ctx, Db db, int year) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select b.id, b.year, b.month, b.source, b.voucher_id, v.voucher_no, b.total_gross, b.total_net,
                       (select count(*) from payroll_batch_lines l where l.batch_id = b.id) as departments,
                       (select sum(headcount) from payroll_batch_lines l where l.batch_id = b.id) as headcount,
                       b.created_at, u.full_name as created_by_name
                from payroll_batches b left join vouchers v on v.id = b.voucher_id left join users u on u.id = b.created_by
                where b.company_id = @companyId and b.year = @year order by b.month
                """, new { companyId = ctx.CompanyId(), year }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/batches/{year:int}/{month:int}", async (HttpContext ctx, Db db, int year, int month) =>
        {
            await using var conn = await db.OpenAsync();
            var lines = await conn.QueryAsync("""
                select l.* from payroll_batch_lines l join payroll_batches b on b.id = l.batch_id
                where b.company_id = @companyId and b.year = @year and b.month = @month order by l.id
                """, new { companyId = ctx.CompanyId(), year, month });
            return Results.Ok(lines);
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/batches", (HttpContext ctx, PayrollService s, PayrollBatchInput input)
            => s.SaveAsync(ctx.CompanyId(), ctx.UserId(), "manual", input)).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/batches/{year:int}/{month:int}", async (HttpContext ctx, PayrollService s, int year, int month) =>
        {
            await s.DeleteAsync(ctx.CompanyId(), ctx.UserId(), year, month);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // Đọc tệp Excel → trả về dòng để xem lại trên màn hình (chưa ghi). Bấm Hạch toán mới gửi /batches.
        g.MapPost("/parse", async (IFormFile file) =>
        {
            if (file.Length > 5 * 1024 * 1024) throw new ErpException("Tệp tối đa 5 MB.");
            await using var s = file.OpenReadStream();
            var rows = Excel.ReadTable(s, Headers);
            if (!rows.Any(r => r.ContainsKey("department") && r.ContainsKey("gross"))) throw new ErpException("Tệp thiếu cột Bộ phận hoặc Tổng thu nhập.");
            decimal N(Dictionary<string, string> r, string k)
            {
                if (!r.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v)) return 0;
                v = v.Replace(" ", "");
                if (decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) return decimal.Round(d, 0, MidpointRounding.AwayFromZero);
                if (decimal.TryParse(v.Replace(".", "").Replace(",", "."), NumberStyles.Number, CultureInfo.InvariantCulture, out d)) return decimal.Round(d, 0, MidpointRounding.AwayFromZero);
                throw new ErpException($"Giá trị \"{v}\" ở cột {Headers[k][0]} không phải số.");
            }
            var lines = rows.Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("department")))
                .Where(r => !PlainLower(r["department"]).StartsWith("tong cong"))
                .Select(r => new PayrollLine(r["department"], (int)N(r, "headcount"), N(r, "gross"), N(r, "emp_si"), N(r, "emp_hi"), N(r, "emp_ui"),
                    N(r, "pit"), N(r, "other_deduct"), N(r, "co_si"), N(r, "co_hi"), N(r, "co_ui"), N(r, "co_union"),
                    r.ContainsKey("net") ? N(r, "net") : null, N(r, "emp_union")))
                .ToList();
            return Results.Ok(lines);
        }).RequirePerm(Perm.VoucherPost).DisableAntiforgery();

        g.MapGet("/template", () => Results.File(Excel.Template("Bang luong",
            Headers.Values.Select(v => v[0]).ToArray(),
            [
                ["Xưởng sản xuất", 40, 320_000_000m, 25_600_000m, 4_800_000m, 3_200_000m, 1_500_000m, 0m, 56_000_000m, 9_600_000m, 3_200_000m, 6_400_000m, 284_900_000m],
                ["Phòng kinh doanh", 6, 90_000_000m, 7_200_000m, 1_350_000m, 900_000m, 2_100_000m, 500_000m, 15_750_000m, 2_700_000m, 900_000m, 1_800_000m, 77_950_000m],
                ["Phòng hành chính - kế toán", 5, 70_000_000m, 5_600_000m, 1_050_000m, 700_000m, 1_200_000m, 0m, 12_250_000m, 2_100_000m, 700_000m, 1_400_000m, 61_450_000m],
            ]), Excel.ContentType, "Mau_bang_tong_hop_luong.xlsx")).RequirePerm(Perm.VoucherView);

        // ---------------- Khoá API tích hợp (quản trị) ----------------
        var keys = api.MapGroup("/system/api-keys").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);
        keys.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select k.id, k.name, k.prefix, k.scopes, k.is_active, k.created_at, k.last_used, u.full_name as created_by_name
                from api_keys k left join users u on u.id = k.created_by where k.company_id = @companyId order by k.id
                """, new { companyId = ctx.CompanyId() }));
        });
        keys.MapPost("", async (HttpContext ctx, Db db, ApiKeyInput input) =>
        {
            if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 100) throw new ErpException("Tên khoá 1–100 ký tự.");
            var key = "ssk_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            await using var conn = await db.OpenAsync();
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into api_keys(company_id, name, key_hash, prefix, scopes, created_by)
                values (@companyId, @name, @hash, @prefix, '{payroll}', @userId) returning id
                """, new { companyId = ctx.CompanyId(), name = input.Name.Trim(), hash = Hash(key), prefix = key[..12], userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "create", "api_keys", id, input.Name.Trim());
            return Results.Ok(new { id, key });  // chỉ trả nguyên khoá một lần
        });
        keys.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update api_keys set is_active = false where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy khoá.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "revoke", "api_keys", id);
            return Results.Ok();
        });

        // ---------------- HRM đẩy bảng lương: header X-Api-Key, không dùng phiên đăng nhập ----------------
        api.MapPost("/integrations/payroll", async (HttpContext ctx, Db db, PayrollService s, PayrollBatchInput input) =>
        {
            var key = ctx.Request.Headers["X-Api-Key"].ToString();
            if (key.Length < 20) return Results.Json(new { message = "Thiếu khoá API." }, statusCode: 401);
            await using var conn = await db.OpenAsync();
            var k = await conn.QuerySingleOrDefaultAsync<KeyRow>("""
                update api_keys set last_used = now() where key_hash = @hash and is_active and 'payroll' = any(scopes)
                returning company_id as "CompanyId", created_by as "CreatedBy"
                """, new { hash = Hash(key) });
            if (k is null) return Results.Json(new { message = "Khoá API không hợp lệ hoặc đã thu hồi." }, statusCode: 401);
            return Results.Ok(await s.SaveAsync(k.CompanyId, k.CreatedBy ?? 0, "api", input));
        }).AllowAnonymous();
    }

    private sealed record KeyRow(int CompanyId, int? CreatedBy);

    /// <summary>Đơn vị của khoá API tích hợp (header X-Api-Key, phạm vi payroll); null = thiếu / sai / đã thu hồi. Ghi lần dùng cuối.</summary>
    internal static async Task<int?> ApiKeyCompanyAsync(HttpContext ctx, IDbConnection conn)
    {
        var key = ctx.Request.Headers["X-Api-Key"].ToString();
        if (key.Length < 20) return null;
        return await conn.QuerySingleOrDefaultAsync<int?>("""
            update api_keys set last_used = now() where key_hash = @hash and is_active and 'payroll' = any(scopes) returning company_id
            """, new { hash = Hash(key) });
    }

    internal static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    private static string PlainLower(string s) => string.Concat(s.Normalize(NormalizationForm.FormD)
        .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)).Replace('đ', 'd').ToLowerInvariant();

    private static async Task ValidateMapping(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        var code = (string)v["expense_account"]!;
        var ok = await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @code and a.is_active
                and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
            """, new { companyId, code });
        if (!ok) throw new ErpException($"TK chi phí {code} không có hoặc không phải tài khoản chi tiết.");
        if (v.GetValueOrDefault("deduct_account") is string dacc && dacc.Trim().Length > 0)
        {
            var acc = await conn.QuerySingleOrDefaultAsync<(bool Detail, bool TrackPartner)?>("""
                select not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code), a.track_partner
                from accounts a where a.company_id = @companyId and a.code = @dacc and a.is_active
                """, new { companyId, dacc = dacc.Trim() });
            if (acc is not { Detail: true }) throw new ErpException($"TK khấu trừ khác {dacc} không có hoặc không phải tài khoản chi tiết.");
            if (!dacc.Trim().StartsWith('1') && !dacc.Trim().StartsWith('3'))
                throw new ErpException("TK khấu trừ khác phải là TK phải thu (1xx) hoặc phải trả (3xx), vd 141, 1388, 3388.");
            if (acc.Value.TrackPartner && v.GetValueOrDefault("deduct_partner_id") is not int)
                throw new ErpException($"TK {dacc} theo dõi theo đối tượng — chọn đối tượng nhận khoản khấu trừ.");
            if (!acc.Value.TrackPartner) v["deduct_partner_id"] = null;
            v["deduct_account"] = dacc.Trim();
        }
        else { v["deduct_account"] = null; v["deduct_partner_id"] = null; }
        if (v.GetValueOrDefault("deduct_partner_id") is int dpid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @dpid and company_id = @companyId)", new { dpid, companyId }))
            throw new ErpException("Đối tượng khấu trừ không thuộc đơn vị đang làm việc.");
        if (v["job_id"] is int jobId && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from jobs where id = @jobId and company_id = @companyId)", new { jobId, companyId }))
            throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from payroll_mappings where company_id = @companyId and upper(trim(department)) = upper(trim(@dep)) and id <> coalesce(@id, 0))
                """, new { companyId, dep = v["department"], id = v.GetValueOrDefault("id") as int? }))
            throw new ErpException($"Bộ phận {v["department"]} đã khai báo.", 409);
    }
}
