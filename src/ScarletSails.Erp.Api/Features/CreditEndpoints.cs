using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CreditSettingsInput(string Mode, bool BlockOverdue, int GraceDays);

/// <summary>
/// Kiểm soát hạn mức nợ khách hàng (TK 131): kiểm khi ghi sổ hoá đơn bán và lưu đơn bán hàng đang mở; xem trước trên màn lập chứng từ;
/// tổng hợp khách vượt hạn mức / nợ quá hạn. Chặn ở chế độ "block" — người có quyền credit.override lưu vượt (ghi nhật ký).
/// </summary>
public static class CreditEndpoints
{
    public const string Account = "131";

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/credit").RequireAuthorization().CompanyScope();

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await PolicyAsync(conn, ctx.CompanyId());
            return Results.Ok(new { mode = p.Mode, block_overdue = p.BlockOverdue, grace_days = p.GraceDays });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, CreditSettingsInput i) =>
        {
            if (i.Mode is not ("off" or "warn" or "block")) throw new ErpException("Chế độ kiểm hạn mức không hợp lệ.");
            if (i.GraceDays is < 0 or > 365) throw new ErpException("Số ngày cho phép quá hạn từ 0 đến 365.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into credit_settings(company_id, mode, block_overdue, grace_days, updated_by) values (@companyId, @Mode, @BlockOverdue, @GraceDays, @userId)
                on conflict (company_id) do update set mode = excluded.mode, block_overdue = excluded.block_overdue, grace_days = excluded.grace_days,
                    updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId = ctx.CompanyId(), i.Mode, i.BlockOverdue, i.GraceDays, userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "credit_settings", ctx.CompanyId(), $"{i.Mode} {i.BlockOverdue} {i.GraceDays}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Xem trước trên màn lập hoá đơn / đơn hàng: amount = số chứng từ (VND); voucherId / orderId = chứng từ đang sửa (trừ phần đã tính).
        g.MapGet("/check", async (HttpContext ctx, Db db, int partnerId, decimal? amount, long? voucherId, int? orderId) =>
        {
            await using var conn = await db.OpenAsync();
            var companyId = ctx.CompanyId();
            var p = await PolicyAsync(conn, companyId);
            var old = orderId is int oid
                ? await conn.ExecuteScalarAsync<decimal>("""
                    select coalesce((select case when status = 'open' then total_amount * exchange_rate else 0 end from orders
                                     where id = @oid and company_id = @companyId), 0)
                    """, new { oid, companyId })
                : 0;
            var s = await StateAsync(conn, companyId, partnerId, (amount ?? 0) - old, voucherId);
            var r = CreditControl.Evaluate(p, s);
            return Results.Ok(new
            {
                mode = p.Mode, limit = s.Limit, balance = s.Balance, adding = s.Adding, after = s.Balance + Math.Max(s.Adding, 0),
                available = s.Limit is > 0 ? s.Limit - s.Balance : null, overdue = s.OverdueAmount, max_days_overdue = s.MaxDaysOverdue,
                over_limit = r.OverLimit, is_overdue = r.Overdue, blocked = r.Blocked, can_override = ctx.User.HasPerm(Perm.CreditOverride),
                messages = r.Messages,
            });
        }).RequirePerm(Perm.VoucherView);

        // Tổng hợp hạn mức nợ: khách có hạn mức hoặc đang nợ.
        g.MapGet("/overview", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            var asOf = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var p = await PolicyAsync(conn, companyId);
            var aging = (await DebtEndpoints.AgingAsync(conn, companyId, Account, asOf, null)).Partners.ToDictionary(x => x.PartnerId);
            var customers = await conn.QueryAsync<(int Id, string Code, string Name, decimal? Limit, int? Terms, decimal OpenOrders)>("""
                select p.id, p.code, p.name, p.credit_limit, p.payment_terms_days,
                       coalesce((select sum(o.total_amount * o.exchange_rate) from orders o
                                 where o.partner_id = p.id and o.kind = 'SO' and o.status = 'open'), 0)
                from partners p where p.company_id = @companyId and p.is_customer and p.is_active
                """, new { companyId });
            var rows = customers.Select(c =>
            {
                aging.TryGetValue(c.Id, out var a);
                var balance = a?.Balance ?? 0;
                var overdue = a is null ? 0 : a.ByBucket.Skip(1).Sum();
                var days = a?.MaxDaysOverdue ?? 0;
                var r = CreditControl.Evaluate(p with { Mode = p.Mode == "off" ? "warn" : p.Mode }, new(c.Limit, balance, 0, overdue, days));
                var used = c.Limit is > 0 ? Math.Round(balance / c.Limit.Value * 100, 1) : (decimal?)null;
                var status = balance > (c.Limit ?? decimal.MaxValue) && c.Limit is > 0 ? "over"
                    : r.Overdue ? "overdue" : used is >= 90 ? "near" : "ok";
                return new
                {
                    partner_id = c.Id, partner_code = c.Code, partner_name = c.Name, credit_limit = c.Limit, payment_terms_days = c.Terms,
                    balance, available = c.Limit is > 0 ? c.Limit - balance : null, used_percent = used, open_orders = c.OpenOrders,
                    overdue, max_days_overdue = days, status,
                };
            })
            .Where(x => x.credit_limit is > 0 || x.balance != 0 || x.open_orders > 0)
            .OrderBy(x => x.status switch { "over" => 0, "overdue" => 1, "near" => 2, _ => 3 }).ThenByDescending(x => x.overdue).ThenBy(x => x.partner_code, StringComparer.Ordinal)
            .ToList();
            return Results.Ok(new { mode = p.Mode, block_overdue = p.BlockOverdue, grace_days = p.GraceDays, rows });
        }).RequirePerm(Perm.ReportView);
    }

    public static async Task<CreditPolicy> PolicyAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<CreditPolicy>("""
               select mode as "Mode", block_overdue as "BlockOverdue", grace_days as "GraceDays" from credit_settings where company_id = @companyId
               """, new { companyId }, tx) ?? CreditPolicy.Default;

    /// <summary>Dư nợ 131 của khách (không tính chứng từ <paramref name="excludeVoucherId"/>), hạn mức, nợ quá hạn đến hôm nay.</summary>
    public static async Task<CreditState> StateAsync(IDbConnection conn, int companyId, int partnerId, decimal adding, long? excludeVoucherId,
        IDbTransaction? tx = null)
    {
        var limit = await conn.ExecuteScalarAsync<decimal?>("select credit_limit from partners where id = @partnerId and company_id = @companyId",
            new { partnerId, companyId }, tx);
        var balance = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(debit - credit) from opening_balances where company_id = @companyId and account like '131%' and partner_id = @partnerId), 0)
                 + coalesce((select sum(debit - credit) from ledger_entries where company_id = @companyId and account like '131%' and partner_id = @partnerId
                             and voucher_id <> coalesce(@ex, 0)), 0)
            """, new { companyId, partnerId, ex = excludeVoucherId }, tx);
        var a = (await DebtEndpoints.AgingAsync(conn, companyId, Account, DateTime.Today, partnerId)).Partners.FirstOrDefault();
        return new(limit, balance, adding, a is null ? 0 : a.ByBucket.Skip(1).Sum(), a?.MaxDaysOverdue ?? 0);
    }

    /// <summary>Kiểm khi lưu; chặn (409) nếu chế độ block và chưa duyệt vượt. Duyệt vượt cần quyền credit.override — ghi nhật ký.</summary>
    public static async Task EnforceAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, bool canOverride, bool overrideRequested,
        int partnerId, decimal adding, long? excludeVoucherId, string label)
    {
        if (adding <= 0) return;
        var p = await PolicyAsync(conn, companyId, tx);
        if (p.Mode != "block") return;
        var r = CreditControl.Evaluate(p, await StateAsync(conn, companyId, partnerId, adding, excludeVoucherId, tx));
        if (!r.Blocked) return;
        if (overrideRequested && canOverride)
        {
            await Audit.WriteAsync(conn, tx, companyId, userId, "credit-override", "partners", partnerId, $"{label}: {string.Join(" ", r.Messages)}");
            return;
        }
        throw new ErpException(string.Join(" ", r.Messages) + (canOverride
            ? " Chọn \"Duyệt vượt\" để vẫn lưu."
            : " Cần người có quyền duyệt vượt hạn mức nợ, hoặc thu nợ trước."), 409);
    }

    /// <summary>Hoá đơn bán (HD) đã ghi sổ: số tăng = phần ghi Nợ 131 của chính chứng từ cho khách đó.</summary>
    public static async Task EnforceInvoiceAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, bool canOverride, bool overrideRequested,
        long voucherId)
    {
        var v = await conn.QuerySingleOrDefaultAsync<(string Type, string Status, int? PartnerId, string No)>(
            "select voucher_type, status, partner_id, voucher_no from vouchers where id = @voucherId", new { voucherId }, tx);
        if (v.Type != "HD" || v.Status != "posted" || v.PartnerId is not int pid) return;
        var adding = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(debit - credit), 0) from ledger_entries where voucher_id = @voucherId and account like '131%' and partner_id = @pid
            """, new { voucherId, pid }, tx);
        await EnforceAsync(conn, tx, companyId, userId, canOverride, overrideRequested, pid, adding, voucherId, $"hoá đơn {v.No}");
    }
}
