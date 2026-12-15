using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ResourceTaxInput(DateTime Period, string? Description, List<ResourceTaxRules.LineInput> Lines);

/// <summary>
/// Thuế tài nguyên theo tháng: tờ khai (bản nháp 01/TAIN) gồm các loại tài nguyên khai thác; lưu là lập phiếu kế toán Nợ TK chi phí / Có 3336 ghi sổ ngay
/// (phiếu chỉ sửa / xoá qua tờ khai). Nộp thuế ở màn Nộp thuế (loại "Thuế tài nguyên", hạn ngày 20 tháng sau).
/// </summary>
internal sealed record ResourceReturnListRow(int Id, DateTime PeriodStart, string? Description, long? VoucherId, string? VoucherNo, string? VoucherStatus,
    decimal TotalTax, int LineCount, string? Resources);

public static class ResourceTaxEndpoints
{
    private sealed record Head(int Id, DateTime PeriodStart, string? Description, long? VoucherId);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/resource-tax").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int? year) =>
        {
            var y = year ?? DateTime.Today.Year;
            await using var conn = await db.OpenAsync();
            // Hạn nộp: ngày 20 tháng sau, trùng ngày nghỉ (thứ bảy, chủ nhật, ngày nghỉ khai ở tuỳ chọn) thì lùi sang ngày làm việc kế tiếp.
            var off = (await SystemExtraEndpoints.SettingsAsync(conn, ctx.CompanyId())).Holidays.Select(d => d.Date).ToHashSet();
            var rows = await conn.QueryAsync<ResourceReturnListRow>("""
                select r.id as "Id", r.period_start::timestamp as "PeriodStart", r.description as "Description", r.voucher_id as "VoucherId", v.voucher_no as "VoucherNo",
                       v.status as "VoucherStatus",
                       (select coalesce(sum(l.tax), 0) from resource_tax_lines l where l.return_id = r.id) as "TotalTax",
                       (select count(*) from resource_tax_lines l where l.return_id = r.id)::int as "LineCount",
                       (select string_agg(l.resource, ', ' order by l.line_no) from resource_tax_lines l where l.return_id = r.id) as "Resources"
                from resource_tax_returns r left join vouchers v on v.id = r.voucher_id
                where r.company_id = @companyId and extract(year from r.period_start) = @y
                order by r.period_start
                """, new { companyId = ctx.CompanyId(), y });
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, period_start = r.PeriodStart, description = r.Description, voucher_id = r.VoucherId, voucher_no = r.VoucherNo, voucher_status = r.VoucherStatus,
                total_tax = r.TotalTax, line_count = r.LineCount, resources = r.Resources,
                due_date = TaxExtraEndpoints.NextWorkingDay(new DateTime(r.PeriodStart.Year, r.PeriodStart.Month, 20).AddMonths(1), off),
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var h = await conn.QuerySingleOrDefaultAsync("""
                select r.id, r.period_start, r.description, r.voucher_id, v.voucher_no, v.status as voucher_status
                from resource_tax_returns r left join vouchers v on v.id = r.voucher_id
                where r.id = @id and r.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy tờ khai.", 404);
            var lines = await conn.QueryAsync("""
                select l.line_no, l.resource, l.unit, l.quantity, l.price, l.rate, l.tax, l.account, l.job_id, j.code as job_code
                from resource_tax_lines l left join jobs j on j.id = l.job_id where l.return_id = @id order by l.line_no
                """, new { id });
            return Results.Ok(new { header = h, lines });
        }).RequirePerm(Perm.VoucherView);

        // Tệp XML tờ khai 01/TAIN của tờ khai đã lưu (CHƯA đối chiếu XSD chính thức — xem TaxDeclarationXml).
        g.MapGet("/{id:int}/xml", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var start = await conn.ExecuteScalarAsync<DateTime?>(
                "select period_start::timestamp from resource_tax_returns where id = @id and company_id = @companyId", new { id, companyId })
                ?? throw new ErpException("Không tìm thấy tờ khai.", 404);
            var rows = (await conn.QueryAsync<ResourceReturnRow>("""
                select resource as "Resource", unit as "Unit", quantity as "Quantity", price as "Price", rate as "Rate", tax as "Tax"
                from resource_tax_lines where return_id = @id order by line_no
                """, new { id })).ToList();
            var c = await conn.QuerySingleAsync<(string? Name, string? Address, string? TaxCode)>(
                "select name, address, tax_code from companies where id = @companyId", new { companyId });
            var end = start.AddMonths(1).AddDays(-1);
            var xml = TaxDeclarationXml.Resource(new VatTaxpayer(c.TaxCode ?? "", c.Name ?? "", c.Address), start, end, rows, DateTime.Now);
            return Results.File(System.Text.Encoding.UTF8.GetBytes(xml), "application/xml",
                $"01TAIN-{c.TaxCode?.Trim()}-T{start:MM}-{start:yyyy}.xml");
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, VoucherService vouchers, ResourceTaxInput i) =>
            Results.Ok(await SaveAsync(ctx, db, vouchers, null, i))).RequirePerm(Perm.VoucherPost);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, VoucherService vouchers, int id, ResourceTaxInput i) =>
            Results.Ok(await SaveAsync(ctx, db, vouchers, id, i))).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id);
            await DropVoucherAsync(conn, tx, companyId, h);
            await conn.ExecuteAsync("delete from resource_tax_returns where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "resource-tax", id, $"Thuế tài nguyên {h.PeriodStart:MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
    }

    private static async Task<object> SaveAsync(HttpContext ctx, Db db, VoucherService vouchers, int? id, ResourceTaxInput i)
    {
        var companyId = ctx.CompanyId();
        var userId = ctx.UserId();
        var period = new DateTime(i.Period.Year, i.Period.Month, 1);
        var periodEnd = period.AddMonths(1).AddDays(-1);
        var lines = ResourceTaxRules.Compute(i.Lines ?? []);
        var description = string.IsNullOrWhiteSpace(i.Description) ? null : i.Description.Trim();
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var jobIds = lines.Select(l => l.JobId).OfType<int>().Distinct().ToArray();
        if (jobIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from jobs where company_id = @companyId and id = any(@jobIds)",
                new { companyId, jobIds }, tx) != jobIds.Length)
            throw new ErpException("Có vụ việc không thuộc đơn vị đang làm việc.");
        if (await conn.ExecuteScalarAsync<int?>("select id from resource_tax_returns where company_id = @companyId and period_start = @period::date and id <> coalesce(@id, 0)",
                new { companyId, period, id }, tx) is not null)
            throw new ErpException($"Đã có tờ khai thuế tài nguyên tháng {period:MM'/'yyyy} — mở tờ khai đó để sửa.", 409);

        int rid;
        if (id is int existing)
        {
            var h = await LoadAsync(conn, tx, companyId, existing);
            await DropVoucherAsync(conn, tx, companyId, h);
            await conn.ExecuteAsync("delete from resource_tax_lines where return_id = @existing", new { existing }, tx);
            await conn.ExecuteAsync("update resource_tax_returns set period_start = @period::date, description = @description, updated_at = now() where id = @existing",
                new { period, description, existing }, tx);
            rid = existing;
        }
        else
            rid = await conn.ExecuteScalarAsync<int>("""
                insert into resource_tax_returns(company_id, period_start, description, created_by) values (@companyId, @period::date, @description, @userId) returning id
                """, new { companyId, period, description, userId }, tx);
        foreach (var l in lines)
            await conn.ExecuteAsync("""
                insert into resource_tax_lines(return_id, line_no, resource, unit, quantity, price, rate, tax, account, job_id)
                values (@rid, @LineNo, @Resource, @Unit, @Quantity, @Price, @Rate, @Tax, @Account, @JobId)
                """, new { rid, l.LineNo, l.Resource, l.Unit, l.Quantity, l.Price, l.Rate, l.Tax, l.Account, l.JobId }, tx);

        // Phiếu kế toán ngày cuối tháng: mỗi dòng có thuế là một dòng Nợ TK chi phí / Có 3336 (kiểm TK chi tiết, kỳ khoá sổ như phiếu lập tay).
        long? vid = null;
        var taxed = lines.Where(l => l.Tax > 0).ToList();
        if (taxed.Count > 0)
        {
            var desc = $"Thuế tài nguyên tháng {period:MM'/'yyyy}";
            try
            {
                vid = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, periodEnd, null, null, null, null, null,
                    description ?? desc, "VND", 1, null, null, 0, true,
                    taxed.Select(l => new VoucherLineInput(l.Account, ResourceTaxRules.TaxAccount, l.Tax, $"{desc} — {l.Resource}", null, l.JobId)).ToList()));
            }
            catch (ErpException e) { throw new ErpException($"Không lập được phiếu kế toán: {e.Message}"); }
            await conn.ExecuteAsync("update resource_tax_returns set voucher_id = @vid where id = @rid", new { vid, rid }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "resource-tax", rid, $"Thuế tài nguyên {period:MM'/'yyyy}");
        var no = vid is long v ? await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @v", new { v }, tx) : null;
        await tx.CommitAsync();
        return new { id = rid, voucher_id = vid, voucher_no = no, total_tax = lines.Sum(l => l.Tax) };
    }

    private static async Task<Head> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Head>("""
            select id as "Id", period_start::timestamp as "PeriodStart", description as "Description", voucher_id as "VoucherId"
            from resource_tax_returns where id = @id and company_id = @companyId for update
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy tờ khai.", 404);

    /// <summary>Gỡ phiếu kế toán của tờ khai (kỳ chưa khoá sổ) trước khi lập lại / xoá.</summary>
    private static async Task DropVoucherAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, Head h)
    {
        if (h.VoucherId is not long vid) return;
        var date = await conn.ExecuteScalarAsync<DateTime?>("select posting_date::timestamp from vouchers where id = @vid", new { vid }, tx);
        if (date is DateTime d) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, d);
        await conn.ExecuteAsync("update resource_tax_returns set voucher_id = null where id = @id", new { id = h.Id }, tx);
        await conn.ExecuteAsync("delete from vouchers where id = @vid", new { vid }, tx);
    }
}
