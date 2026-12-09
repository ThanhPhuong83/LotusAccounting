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
        })));

        g.MapGet("", async (HttpContext ctx, Db db, string? type, DateTime? from, DateTime? to, string? status) =>
        {
            var types = string.IsNullOrWhiteSpace(type)
                ? VoucherTypes.All.Select(t => t.Code).ToArray()
                : type.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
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
                order by v.voucher_date desc, v.voucher_no desc
                limit 10000
                """, new { companyId = ctx.CompanyId(), types, fromDate, toDate, status });
            return RowLimit.Ok(ctx, rows, 10000);
        }).RequirePerm(Perm.VoucherView);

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
            var lines = await conn.QueryAsync("""
                select l.id, l.line_no, l.debit_account, da.name as debit_account_name, l.credit_account, ca.name as credit_account_name,
                       l.amount, l.amount_vnd, l.description, l.partner_id, p.code as partner_code, p.name as partner_name,
                       l.job_id, j.code as job_code, j.name as job_name, l.vat_rate, l.loan_id, lc.code as loan_code, l.fx_adjust,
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
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/next-number", async (HttpContext ctx, VoucherService svc, string type, DateTime? date)
            => Results.Ok(new { voucher_no = await svc.PeekNextNumberAsync(ctx.CompanyId(), type, (date ?? DateTime.Today).Date) }))
            .RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, VoucherService svc, VoucherInput input) =>
        {
            if (input.Post && !ctx.User.HasPerm(Perm.VoucherPost))
                throw new ErpException("Bạn không có quyền ghi sổ chứng từ. Hãy lưu nháp.", 403);
            if (VoucherTypes.Get(input.VoucherType).System)
                throw new ErpException("Chứng từ cuối kỳ do phần mềm tự lập, không lập tay được.");
            var id = await svc.CreateAsync(ctx.CompanyId(), ctx.UserId(), input);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:long}", async (HttpContext ctx, VoucherService svc, long id, VoucherInput input) =>
        {
            if (input.Post && !ctx.User.HasPerm(Perm.VoucherPost))
                throw new ErpException("Bạn không có quyền ghi sổ chứng từ. Hãy lưu nháp.", 403);
            if (VoucherTypes.Get(input.VoucherType).System)
                throw new ErpException("Chứng từ cuối kỳ do phần mềm tự lập, không lập tay được.");
            await svc.UpdateAsync(ctx.CompanyId(), ctx.UserId(), id, input);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:long}", async (HttpContext ctx, VoucherService svc, long id) =>
        {
            await svc.DeleteAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:long}/post", async (HttpContext ctx, VoucherService svc, long id) =>
        {
            await svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), id, true);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapPost("/{id:long}/unpost", async (HttpContext ctx, VoucherService svc, long id) =>
        {
            await svc.SetPostedAsync(ctx.CompanyId(), ctx.UserId(), id, false);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
    }
}
