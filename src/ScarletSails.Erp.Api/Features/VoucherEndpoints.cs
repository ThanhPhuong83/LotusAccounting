using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public static class VoucherEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/vouchers").RequireAuthorization().CompanyScope();

        g.MapGet("/types", () => Results.Ok(VoucherTypes.All.Select(t => new
        {
            code = t.Code, name = t.Name, side = t.Side.ToString().ToLowerInvariant(),
            default_account = t.DefaultAccount, uses_bank = t.UsesBank, system = t.System,
        }))).ScopeAware();

        g.MapGet("", async (HttpContext ctx, Db db, string? type, DateTime? from, DateTime? to, string? status, long? focus) =>
        {
            var types = string.IsNullOrWhiteSpace(type)
                ? VoucherTypes.All.Select(t => t.Code).ToArray()
                : type.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            await using var conn = await db.OpenAsync();
            var q = GridQuery.From(ctx.Request);
            var limit = q is null ? 10000 : 300_000;
            var sql = """
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date, v.posting_date, v.partner_id,
                       p.code as partner_code, coalesce(v.partner_name, p.name) as partner_name, v.contact_person,
                       v.description, v.currency, v.exchange_rate, v.header_account, b.code as bank_code,
                       v.total_amount, v.total_amount_vnd, v.status, v.attachments_count,
                       cu.username as created_by_name, v.created_at,
                       (select count(*) from attachments a where a.voucher_id = v.id)::int as file_count
                from vouchers v
                left join partners p on p.id = v.partner_id
                left join bank_accounts b on b.id = v.bank_account_id
                left join users cu on cu.id = v.created_by
                where v.company_id = @companyId and v.voucher_type = any(@types)
                  and v.voucher_date between @fromDate::date and @toDate::date
                  and (@status::text is null or v.status = @status)
                """ + DataScopeGuard.VoucherFilter;
            var prm = new { companyId = ctx.CompanyId(), types, fromDate, toDate, status, limit, scoped = ctx.Scoped(), scopeUser = ctx.UserId() };
            // Lật trang không lọc / sắp xếp / focus (thường gặp nhất): CSDL đếm, cộng tổng và chỉ lấy đúng trang (không đọc cả năm lên API).
            if (q is { Sort: null, Filters.Count: 0 } && focus is null)
            {
                var agg = (IDictionary<string, object?>)await conn.QuerySingleAsync($"select count(*)::int as n, coalesce(sum(x.total_amount_vnd), 0) as total_amount_vnd, coalesce(sum(x.total_amount), 0) as total_amount from ({sql}) x", prm);
                var dp = new DynamicParameters(prm);
                dp.Add("off", (long)q.Page * q.Size);
                dp.Add("size", q.Size);
                var page = await conn.QueryAsync(sql + " order by v.voucher_date desc, v.voucher_no desc offset @off limit @size", dp);
                return Results.Ok(new { rows = page, total = (int)agg["n"]!, page = q.Page,
                    totals = new[] { "total_amount_vnd", "total_amount" }.ToDictionary(c => c, c => Convert.ToDecimal(agg[c] ?? 0m)) });
            }
            var rows = await conn.QueryAsync(sql + " order by v.voucher_date desc, v.voucher_no desc limit @limit", prm);
            if (q is null) return RowLimit.Ok(ctx, rows, limit);
            // Phân trang phía máy chủ (danh sách một loại chứng từ cả năm có thể vài chục nghìn dòng).
            var list = rows.Cast<IDictionary<string, object?>>().ToList();
            if (list.Count >= limit) ctx.Response.Headers[RowLimit.Header] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var pg = q.Apply(list, GridQuery.DictColumns(list, ["total_amount_vnd", "total_amount"], ["voucher_date", "posting_date", "created_at"],
                ["exchange_rate", "file_count", "attachments_count"], new Dictionary<string, IReadOnlyDictionary<string, string>> { ["status"] = GridQuery.VoucherStatus }),
                focus is long fid ? r => Convert.ToInt64(r["id"], System.Globalization.CultureInfo.InvariantCulture) == fid : null);
            return Results.Ok(new { rows = pg.Rows, total = pg.Total, totals = pg.Totals, page = pg.Page });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapGet("/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var header = await conn.QuerySingleOrDefaultAsync("""
                select v.*, p.code as partner_code, b.code as bank_code, b.account_no as bank_account_no, b.bank_name,
                       cu.full_name as created_by_name, pu.full_name as posted_by_name
                from vouchers v
                left join partners p on p.id = v.partner_id
                left join bank_accounts b on b.id = v.bank_account_id
                left join users cu on cu.id = v.created_by
                left join users pu on pu.id = v.posted_by
                where v.id = @id and v.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
            await DataScopeGuard.VoucherAsync(ctx, conn, id);
            var lines = await conn.QueryAsync("""
                select l.id, l.line_no, l.debit_account, da.name as debit_account_name, l.credit_account, ca.name as credit_account_name,
                       l.amount, l.amount_vnd, l.description, l.partner_id, p.code as partner_code, p.name as partner_name,
                       l.job_id, j.code as job_code, j.name as job_name, l.vat_rate, l.loan_id, lc.code as loan_code, l.fx_adjust,
                       l.expense_item_id, (select ei.code from expense_items ei where ei.id = l.expense_item_id) as expense_item_code,
                       l.stat_code_id, (select sc.code from stat_codes sc where sc.id = l.stat_code_id) as stat_code_code,
                       l.invoice_series, l.invoice_no, l.invoice_date::timestamp as invoice_date, l.invoice_partner_name, l.invoice_tax_code,
                       case when v.exchange_rate > 0 and v.currency <> 'VND' then round(l.vat_base / v.exchange_rate, 2) else l.vat_base end as vat_base
                from voucher_lines l
                join vouchers v on v.id = l.voucher_id
                left join accounts da on da.company_id = v.company_id and da.code = l.debit_account
                left join accounts ca on ca.company_id = v.company_id and ca.code = l.credit_account
                left join partners p on p.id = l.partner_id
                left join jobs j on j.id = l.job_id
                left join loan_contracts lc on lc.id = l.loan_id
                where l.voucher_id = @id order by l.line_no
                """, new { id });
            return Results.Ok(new { header, lines });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapGet("/next-number", async (HttpContext ctx, VoucherService svc, string type, DateTime? date)
            => Results.Ok(new { voucher_no = await svc.PeekNextNumberAsync(ctx.CompanyId(), type, (date ?? DateTime.Today).Date) }))
            .RequirePerm(Perm.VoucherView).ScopeAware();

        // Lưu có ghi sổ mà chứng từ cần duyệt: quy trình bật tự gửi duyệt (116) → lưu nháp + gửi duyệt, trả approval.
        g.MapPost("", async (HttpContext ctx, Db db, VoucherService svc, ILoggerFactory logs, VoucherInput input) =>
        {
            if (input.Post && !ctx.User.HasPerm(Perm.VoucherPost))
                throw new ErpException("Bạn không có quyền ghi sổ chứng từ. Hãy lưu nháp.", 403);
            if (VoucherTypes.Get(input.VoucherType).System)
                throw new ErpException("Chứng từ cuối kỳ do phần mềm tự lập, không lập tay được.");
            DataScopeGuard.Input(ctx, input);
            var r = await ApprovalEndpoints.SaveWithAutoSubmitAsync(db, ctx.CompanyId(), ctx.UserId(), input.Post,
                post => svc.CreateAsync(ctx.CompanyId(), ctx.UserId(), input with { Post = post }),
                id => svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), id, true), logs.CreateLogger("Approval"));
            return Results.Ok(new { id = r.Id, approval = r.RequestId is null ? null : new { request_id = r.RequestId, status = r.Status, posted = r.Posted, message = r.Message } });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPut("/{id:long}", async (HttpContext ctx, Db db, VoucherService svc, ILoggerFactory logs, long id, VoucherInput input) =>
        {
            if (input.Post && !ctx.User.HasPerm(Perm.VoucherPost))
                throw new ErpException("Bạn không có quyền ghi sổ chứng từ. Hãy lưu nháp.", 403);
            if (VoucherTypes.Get(input.VoucherType).System)
                throw new ErpException("Chứng từ cuối kỳ do phần mềm tự lập, không lập tay được.");
            DataScopeGuard.Input(ctx, input);
            await DataScopeGuard.VoucherAsync(ctx, db, id);
            var r = await ApprovalEndpoints.SaveWithAutoSubmitAsync(db, ctx.CompanyId(), ctx.UserId(), input.Post,
                async post => { await svc.UpdateAsync(ctx.CompanyId(), ctx.UserId(), id, input with { Post = post }); return id; },
                vid => svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), vid, true), logs.CreateLogger("Approval"));
            return Results.Ok(new { id, approval = r.RequestId is null ? null : new { request_id = r.RequestId, status = r.Status, posted = r.Posted, message = r.Message } });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapDelete("/{id:long}", async (HttpContext ctx, Db db, VoucherService svc, long id) =>
        {
            await DataScopeGuard.VoucherAsync(ctx, db, id);
            await svc.DeleteAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPost("/{id:long}/post", async (HttpContext ctx, Db db, VoucherService svc, long id) =>
        {
            await DataScopeGuard.VoucherAsync(ctx, db, id);
            await svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), id, true);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost).ScopeAware();

        g.MapPost("/{id:long}/unpost", async (HttpContext ctx, Db db, VoucherService svc, long id) =>
        {
            await DataScopeGuard.VoucherAsync(ctx, db, id);
            await svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), id, false);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost).ScopeAware();
    }
}
