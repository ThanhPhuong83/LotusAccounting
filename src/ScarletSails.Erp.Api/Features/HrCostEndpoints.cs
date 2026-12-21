using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một dòng chi phí theo nhà cung cấp (số VND, chưa gồm thuế GTGT — hoá đơn GTGT nhập ở chứng từ mua dịch vụ nếu cần khấu trừ).</summary>
/// <param name="Department">Mã trung tâm chi phí (bộ phận) bên HRM; trống = dùng TK mặc định của loại.</param>
public sealed record HrCostLine(string Supplier, string? TaxCode, decimal? Quantity, decimal Amount, string? Description, string? Department = null);

public sealed record HrCostBatchInput(int Year, int Month, string Category, List<HrCostLine> Lines);

/// <summary>Loại chi phí nhân sự khác HRM gửi sang.</summary>
public static class HrCostCategories
{
    public static readonly Dictionary<string, string> Names = new()
    {
        ["canteen"] = "Suất ăn ca", ["outsourcing"] = "Lao động thuê ngoài", ["transport"] = "Xe đưa đón",
    };

    public static string Check(string? code)
    {
        var c = (code ?? "").Trim().ToLowerInvariant();
        return Names.ContainsKey(c) ? c : throw new ErpException($"Loại chi phí \"{code}\" không hợp lệ (canteen, outsourcing, transport).");
    }

    /// <summary>Mã số thuế chỉ giữ chữ số và dấu "-" để so khớp (bỏ khoảng trắng, dấu chấm).</summary>
    public static string? TaxKey(string? tax)
    {
        var t = new string((tax ?? "").Where(ch => char.IsDigit(ch) || ch == '-').ToArray());
        return t.Length >= 10 ? t : null;
    }
}

/// <summary>
/// Chi phí nhân sự khác từ HRM (nhà ăn, thuê ngoài, xe đưa đón): mỗi tháng × loại một chứng từ hệ thống NS ngày cuối tháng,
/// Nợ TK chi phí khai cho loại / Có TK phải trả theo nhà cung cấp (khớp mã số thuế, rồi tên; không khớp thì đối tượng mặc định).
/// </summary>
public sealed class HrCostService(Db db, VoucherService vouchers)
{
    public async Task<object> SaveAsync(int companyId, int userId, string source, HrCostBatchInput input)
    {
        if (input.Year is < 2000 or > 2100 || input.Month is < 1 or > 12) throw new ErpException("Tháng không hợp lệ.");
        var category = HrCostCategories.Check(input.Category);
        var lines = Normalize(input.Lines ?? []);
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('hr-costs:' || @companyId))", new { companyId }, tx);
        var maps = (await conn.QueryAsync<MapRow>("""
            select expense_account as "ExpenseAccount", payable_account as "PayableAccount", job_id as "JobId", partner_id as "PartnerId",
                   nullif(trim(department), '') as "Department"
            from hr_cost_mappings where company_id = @companyId and category = @category
            """, new { companyId, category }, tx)).ToList();
        var byDept = maps.Where(m => m.Department is not null).ToDictionary(m => PayrollRules.Key(m.Department!));
        var fallback = maps.FirstOrDefault(m => m.Department is null);
        MapRow? MapOf(HrCostLine l) => l.Department is string d && byDept.TryGetValue(PayrollRules.Key(d), out var m) ? m : fallback;
        var unmapped = lines.Where(l => MapOf(l) is null).Select(l => l.Department ?? "(không bộ phận)").Distinct().ToList();
        if (unmapped.Count > 0)
            throw new ErpException($"Chưa khai báo TK cho \"{HrCostCategories.Names[category]}\"" +
                                   (maps.Count == 0 ? "" : $" của bộ phận: {string.Join(", ", unmapped)} (và chưa có dòng mặc định không ghi bộ phận)") +
                                   " — vào Tiền lương › Chi phí nhân sự từ HRM → TK.");
        var partners = (await conn.QueryAsync<(int Id, string Name, string? TaxCode)>(
            "select id, name, tax_code from partners where company_id = @companyId and is_active", new { companyId }, tx)).ToList();
        var byTax = partners.Where(p => HrCostCategories.TaxKey(p.TaxCode) is not null)
            .GroupBy(p => HrCostCategories.TaxKey(p.TaxCode)!).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Id);
        var byName = partners.GroupBy(p => p.Name.Trim().ToLowerInvariant()).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Id);
        var resolved = lines.Select(l => (Line: l, Map: MapOf(l)!, PartnerId:
                (HrCostCategories.TaxKey(l.TaxCode) is string tk && byTax.TryGetValue(tk, out var a) ? a
                 : byName.TryGetValue(l.Supplier.ToLowerInvariant(), out var b) ? b : MapOf(l)!.PartnerId))).ToList();
        var tracked = (await conn.QueryAsync<string>(
            "select code from accounts where company_id = @companyId and code = any(@accs) and track_partner",
            new { companyId, accs = maps.Select(m => m.PayableAccount).Distinct().ToArray() }, tx)).ToHashSet();
        var missing = resolved.Where(r => r.PartnerId is null && tracked.Contains(r.Map.PayableAccount)).Select(r => r.Line.Supplier).Distinct().ToList();
        if (missing.Count > 0)
            throw new ErpException($"Chưa có nhà cung cấp trong danh mục đối tượng: {string.Join(", ", missing)}. " +
                                   "Thêm đối tượng (trùng mã số thuế hoặc tên) hoặc chọn nhà cung cấp mặc định ở Khai báo TK.");

        await RemoveAsync(conn, tx, companyId, input.Year, input.Month, category);
        var end = new DateTime(input.Year, input.Month, 1).AddMonths(1).AddDays(-1);
        var name = HrCostCategories.Names[category];
        var vlines = resolved.Select(r => new VoucherLineInput(r.Map.ExpenseAccount, r.Map.PayableAccount, r.Line.Amount,
            Cut($"{name} T{input.Month:00}/{input.Year} — {r.Line.Supplier}{(r.Line.Department is { } dep ? " · " + dep : "")}" +
                $"{(r.Line.Description is { Length: > 0 } d ? " · " + d : "")}", 250),
            tracked.Contains(r.Map.PayableAccount) ? r.PartnerId : null, r.Map.JobId)).ToList();
        var voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(
            "NS", null, end, null, null, null, null, null, $"{name} tháng {input.Month:00}/{input.Year} (từ HRM)", "VND", 1, null, null, 0, true, vlines));
        var total = lines.Sum(l => l.Amount);
        var batchId = await conn.ExecuteScalarAsync<int>("""
            insert into hr_cost_batches(company_id, year, month, category, source, voucher_id, total, created_by)
            values (@companyId, @Year, @Month, @category, @source, @voucherId, @total, @userId) returning id
            """, new { companyId, input.Year, input.Month, category, source, voucherId, total, userId }, tx);
        foreach (var (l, _, pid) in resolved)
            await conn.ExecuteAsync("""
                insert into hr_cost_batch_lines(batch_id, supplier, tax_code, partner_id, quantity, amount, description, department)
                values (@batchId, @Supplier, @TaxCode, @pid, @Quantity, @Amount, @Description, @Department)
                """, new { batchId, l.Supplier, l.TaxCode, pid, l.Quantity, l.Amount, l.Description, l.Department }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "post", "hr_costs", batchId, $"{category} {input.Month:00}/{input.Year} {source} {total:0}");
        await tx.CommitAsync();
        return new { batch_id = batchId, voucher_id = voucherId, total, lines = lines.Count };
    }

    public async Task DeleteAsync(int companyId, int userId, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var b = await conn.QuerySingleOrDefaultAsync<(int Year, int Month, string Category)?>(
            "select year, month, category from hr_cost_batches where id = @id and company_id = @companyId", new { id, companyId }, tx)
            ?? throw new ErpException("Không tìm thấy bảng chi phí.", 404);
        await RemoveAsync(conn, tx, companyId, b.Year, b.Month, b.Category);
        await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "hr_costs", id, $"{b.Category} {b.Month:00}/{b.Year}");
        await tx.CommitAsync();
    }

    /// <summary>Kiểm dòng: có tên nhà cung cấp, số tiền dương không lẻ đồng; gộp dòng trùng nhà cung cấp + bộ phận + diễn giải.</summary>
    public static List<HrCostLine> Normalize(IReadOnlyList<HrCostLine> lines)
    {
        if (lines.Count == 0) throw new ErpException("Bảng chi phí không có dòng nào.");
        if (lines.Count > 500) throw new ErpException("Tối đa 500 dòng một lần gửi.");
        var result = new List<HrCostLine>();
        foreach (var l in lines)
        {
            var s = (l.Supplier ?? "").Trim();
            if (s.Length == 0) throw new ErpException("Có dòng chưa có tên nhà cung cấp.");
            if (s.Length > 250) throw new ErpException($"Tên nhà cung cấp \"{s[..40]}…\" quá dài.");
            if (l.Amount <= 0) throw new ErpException($"{s}: số tiền phải lớn hơn 0.");
            if (decimal.Round(l.Amount, 0) != l.Amount) throw new ErpException($"{s}: số tiền VND không có số lẻ.");
            if (l.Quantity is < 0) throw new ErpException($"{s}: số lượng không được âm.");
            var tax = string.IsNullOrWhiteSpace(l.TaxCode) ? null : l.TaxCode.Trim();
            if (tax is { Length: > 20 }) throw new ErpException($"{s}: mã số thuế quá dài.");
            var desc = string.IsNullOrWhiteSpace(l.Description) ? null : Cut(l.Description.Trim(), 250);
            var dep = string.IsNullOrWhiteSpace(l.Department) ? null : l.Department.Trim();
            if (dep is { Length: > 150 }) throw new ErpException($"{s}: mã bộ phận quá dài.");
            var same = result.FindIndex(x => string.Equals(x.Supplier, s, StringComparison.OrdinalIgnoreCase) && x.Description == desc
                                             && string.Equals(x.Department, dep, StringComparison.OrdinalIgnoreCase));
            if (same >= 0)
                result[same] = result[same] with { Amount = result[same].Amount + l.Amount, Quantity = (result[same].Quantity ?? 0) + (l.Quantity ?? 0) };
            else result.Add(new(s, tax, l.Quantity, l.Amount, desc, dep));
        }
        return result;
    }

    private static async Task RemoveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int year, int month, string category)
    {
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, new DateTime(year, month, 1).AddMonths(1).AddDays(-1));
        var row = await conn.QuerySingleOrDefaultAsync<(int Id, long? VoucherId)?>("""
            select id, voucher_id from hr_cost_batches where company_id = @companyId and year = @year and month = @month and category = @category for update
            """, new { companyId, year, month, category }, tx);
        if (row is not { } r) return;
        if (r.VoucherId is long v) await conn.ExecuteAsync("delete from vouchers where id = @v and company_id = @companyId", new { v, companyId }, tx);
        await conn.ExecuteAsync("delete from hr_cost_batches where id = @id", new { id = r.Id }, tx);
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];

    private sealed record MapRow(string ExpenseAccount, string PayableAccount, int? JobId, int? PartnerId, string? Department);
}

public static class HrCostEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/hr-costs").RequireAuthorization().CompanyScope();

        SimpleCrud.Map(g, new CrudSpec("/mappings", "hr_cost_mappings", "khai báo chi phí nhân sự",
        [
            new("category", "Loại chi phí", Required: true, MaxLength: 20),
            new("department", "Bộ phận", MaxLength: 150),
            new("expense_account", "TK chi phí", Required: true, MaxLength: 20),
            new("payable_account", "TK phải trả", Required: true, MaxLength: 20),
            new("job_id", "Vụ việc", FieldType.Int),
            new("partner_id", "Nhà cung cấp mặc định", FieldType.Int),
        ],
        """
        select m.id, m.category, m.department, m.expense_account, a.name as account_name, m.payable_account, m.job_id, j.code as job_code,
               m.partner_id, p.code as partner_code, p.name as partner_name
        from hr_cost_mappings m left join accounts a on a.company_id = m.company_id and a.code = m.expense_account
        left join jobs j on j.id = m.job_id left join partners p on p.id = m.partner_id
        where m.company_id = @company_id order by m.category, m.department nulls first
        """, ValidateMapping), Perm.CatView, Perm.CatEdit);

        g.MapGet("/batches", async (HttpContext ctx, Db db, int year) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select b.id, b.year, b.month, b.category, b.source, b.voucher_id, v.voucher_no, b.total,
                       (select count(*) from hr_cost_batch_lines l where l.batch_id = b.id) as lines, b.created_at
                from hr_cost_batches b left join vouchers v on v.id = b.voucher_id
                where b.company_id = @companyId and b.year = @year order by b.month, b.category
                """, new { companyId = ctx.CompanyId(), year }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/batches/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select l.id, l.supplier, l.tax_code, l.department, l.partner_id, p.code as partner_code, l.quantity, l.amount, l.description
                from hr_cost_batch_lines l join hr_cost_batches b on b.id = l.batch_id left join partners p on p.id = l.partner_id
                where b.id = @id and b.company_id = @companyId order by l.id
                """, new { companyId = ctx.CompanyId(), id }));
        }).RequirePerm(Perm.VoucherView);

        g.MapDelete("/batches/{id:int}", async (HttpContext ctx, HrCostService s, int id) =>
        {
            await s.DeleteAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // ---------------- HRM đẩy chi phí: header X-Api-Key (khoá phạm vi payroll — cùng khoá gửi bảng lương) ----------------
        api.MapPost("/integrations/hr-costs", async (HttpContext ctx, Db db, HrCostService s, HrCostBatchInput input) =>
        {
            var key = ctx.Request.Headers["X-Api-Key"].ToString();
            if (key.Length < 20) return Results.Json(new { message = "Thiếu khoá API." }, statusCode: 401);
            await using var conn = await db.OpenAsync();
            var k = await conn.QuerySingleOrDefaultAsync<(int CompanyId, int? CreatedBy)?>("""
                update api_keys set last_used = now() where key_hash = @hash and is_active and 'payroll' = any(scopes)
                returning company_id, created_by
                """, new { hash = PayrollEndpoints.Hash(key) });
            if (k is not { } kk) return Results.Json(new { message = "Khoá API không hợp lệ hoặc đã thu hồi." }, statusCode: 401);
            await ModuleEndpoints.EnsureOnAsync(conn, kk.CompanyId, AppModules.Payroll);
            await conn.DisposeAsync();   // SaveAsync tự mở kết nối — không giữ hai kết nối cùng lúc
            return Results.Ok(await s.SaveAsync(kk.CompanyId, kk.CreatedBy ?? 0, "api", input));
        }).AllowAnonymous();
    }

    private static async Task ValidateMapping(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        v["category"] = HrCostCategories.Check(v["category"] as string);
        v["department"] = v.GetValueOrDefault("department") is string dep && dep.Trim().Length > 0 ? dep.Trim() : null;
        foreach (var (field, label) in new[] { ("expense_account", "TK chi phí"), ("payable_account", "TK phải trả") })
        {
            var code = ((string)v[field]!).Trim();
            v[field] = code;
            var ok = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @code and a.is_active
                    and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, code });
            if (!ok) throw new ErpException($"{label} {code} không có hoặc không phải tài khoản chi tiết.");
        }
        if (!((string)v["payable_account"]!).StartsWith('3')) throw new ErpException("TK phải trả phải là TK nợ phải trả (331, 3388…).");
        if (v.GetValueOrDefault("partner_id") is int pid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }))
            throw new ErpException("Nhà cung cấp mặc định không thuộc đơn vị đang làm việc.");
        if (v.GetValueOrDefault("job_id") is int jobId && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from jobs where id = @jobId and company_id = @companyId)", new { jobId, companyId }))
            throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
        if (await conn.ExecuteScalarAsync<bool>(
                """
                select exists(select 1 from hr_cost_mappings where company_id = @companyId and category = @c and id <> coalesce(@id, 0)
                              and upper(trim(coalesce(department, ''))) = upper(trim(coalesce(@d, ''))))
                """, new { companyId, c = v["category"], d = v["department"], id = v.GetValueOrDefault("id") as int? }))
            throw new ErpException($"Loại \"{HrCostCategories.Names[(string)v["category"]!]}\"" +
                                   (v["department"] is string dd ? $" của bộ phận {dd}" : " (mặc định)") + " đã khai báo.", 409);
    }
}
