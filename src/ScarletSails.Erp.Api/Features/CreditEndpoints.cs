using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CreditSettingsInput(string Mode, bool BlockOverdue, int GraceDays, bool? IncludeOrders = null);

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
            return Results.Ok(new { mode = p.Mode, block_overdue = p.BlockOverdue, grace_days = p.GraceDays, include_orders = p.IncludeOrders });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, CreditSettingsInput i) =>
        {
            if (i.Mode is not ("off" or "warn" or "block")) throw new ErpException("Chế độ kiểm hạn mức không hợp lệ.");
            if (i.GraceDays is < 0 or > 365) throw new ErpException("Số ngày cho phép quá hạn từ 0 đến 365.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into credit_settings(company_id, mode, block_overdue, grace_days, include_orders, updated_by)
                values (@companyId, @Mode, @BlockOverdue, @GraceDays, @includeOrders, @userId)
                on conflict (company_id) do update set mode = excluded.mode, block_overdue = excluded.block_overdue, grace_days = excluded.grace_days,
                    include_orders = excluded.include_orders, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId = ctx.CompanyId(), i.Mode, i.BlockOverdue, i.GraceDays, includeOrders = i.IncludeOrders ?? true, userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "credit_settings", ctx.CompanyId(),
                $"{i.Mode} {i.BlockOverdue} {i.GraceDays} {i.IncludeOrders ?? true}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Xem trước trên màn lập hoá đơn / đơn hàng: amount = số chứng từ (VND); voucherId / orderId = chứng từ đang sửa (trừ phần đã tính);
        // sourceOrderId = đơn bán mà hoá đơn mới lập từ đó (phần hoá đơn này không còn là "đơn chưa lập hoá đơn").
        g.MapGet("/check", async (HttpContext ctx, Db db, int partnerId, decimal? amount, long? voucherId, int? orderId, int? sourceOrderId) =>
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
            decimal offset = 0;
            if (p.IncludeOrders && voucherId is null && orderId is null && sourceOrderId is int so)
                offset = Math.Min(amount ?? 0, (await OpenOrdersAsync(conn, companyId, partnerId, null, so)).GetValueOrDefault(partnerId));
            var s = await StateAsync(conn, companyId, partnerId, amount ?? 0, voucherId, null, p.IncludeOrders, orderId, offset, orderId is null ? null : (amount ?? 0) - old);
            var r = CreditControl.Evaluate(p, s);
            return Results.Ok(new
            {
                mode = p.Mode, limit = s.Limit, limit_group = s.LimitGroup, balance = s.Balance, open_orders = s.OpenOrders, adding = s.Adding, after = s.After,
                available = s.Limit is > 0 ? s.Limit - s.Balance - s.OpenOrders : null, overdue = s.OverdueAmount, max_days_overdue = s.MaxDaysOverdue,
                over_limit = r.OverLimit, is_overdue = r.Overdue, blocked = r.Blocked, can_override = ctx.User.HasPerm(Perm.CreditOverride),
                messages = r.Messages,
            });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Tổng hợp hạn mức nợ: khách có hạn mức hoặc đang nợ.
        g.MapGet("/overview", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            var asOf = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var p = await PolicyAsync(conn, companyId);
            var aging = (await DebtEndpoints.AgingAsync(conn, companyId, Account, asOf, null)).Partners.ToDictionary(x => x.PartnerId);
            var customers = (await conn.QueryAsync<(int Id, string Code, string Name, decimal? Limit, string? LimitGroup, int? Terms, int? GroupId)>("""
                select p.id, p.code, p.name, coalesce(nullif(p.credit_limit, 0), g.credit_limit),
                       case when coalesce(p.credit_limit, 0) = 0 and g.credit_limit > 0 then g.name end, p.payment_terms_days, p.group_id
                from partners p left join partner_groups g on g.id = p.group_id
                where p.company_id = @companyId and p.is_customer and p.is_active
                """, new { companyId })).ToList();
            var groupDefs = (await conn.QueryAsync<(int Id, string Code, string Name, decimal Limit)>(
                "select id, code, name, group_limit from partner_groups where company_id = @companyId and group_limit > 0 order by code", new { companyId })).ToList();
            var orders = await OpenOrdersAsync(conn, companyId, null, null, null);
            var rows = customers.Select(c =>
            {
                aging.TryGetValue(c.Id, out var a);
                var balance = a?.Balance ?? 0;
                var overdue = a is null ? 0 : a.ByBucket.Skip(1).Sum();
                var days = a?.MaxDaysOverdue ?? 0;
                var openOrders = orders.GetValueOrDefault(c.Id);
                var counted = p.IncludeOrders ? openOrders : 0;
                var r = CreditControl.Evaluate(p with { Mode = p.Mode == "off" ? "warn" : p.Mode }, new(c.Limit, balance, 0, overdue, days, counted, c.LimitGroup));
                var used = c.Limit is > 0 ? Math.Round((balance + counted) / c.Limit.Value * 100, 1) : (decimal?)null;
                var status = r.OverLimit ? "over" : r.Overdue ? "overdue" : used is >= 90 ? "near" : "ok";
                return new
                {
                    partner_id = c.Id, partner_code = c.Code, partner_name = c.Name, credit_limit = c.Limit, limit_group = c.LimitGroup, payment_terms_days = c.Terms,
                    balance, open_orders = openOrders, exposure = balance + counted, available = c.Limit is > 0 ? c.Limit - balance - counted : null,
                    used_percent = used, overdue, max_days_overdue = days, status,
                };
            })
            .Where(x => x.credit_limit is > 0 || x.balance != 0 || x.open_orders > 0)
            .OrderBy(x => x.status switch { "over" => 0, "overdue" => 1, "near" => 2, _ => 3 }).ThenByDescending(x => x.overdue).ThenBy(x => x.partner_code, StringComparer.Ordinal)
            .ToList();
            // Nhóm có hạn mức chung: tổng nợ mọi thành viên (gồm cả thành viên ngừng dùng / không phải khách vẫn còn dư nợ).
            var memberOf = (await conn.QueryAsync<(int Id, int GroupId)>(
                "select id, group_id from partners where company_id = @companyId and group_id is not null", new { companyId })).ToList();
            var groups = groupDefs.Select(g =>
            {
                var ids = memberOf.Where(m => m.GroupId == g.Id).Select(m => m.Id).ToList();
                var exposure = ids.Sum(id => (aging.TryGetValue(id, out var a) ? a.Balance : 0) + (p.IncludeOrders ? orders.GetValueOrDefault(id) : 0));
                var used = Math.Round(exposure / g.Limit * 100, 1);
                return new
                {
                    group_id = g.Id, group_code = g.Code, group_name = g.Name, group_limit = g.Limit, members = ids.Count, exposure,
                    available = g.Limit - exposure, used_percent = used, status = exposure > g.Limit ? "over" : used >= 90 ? "near" : "ok",
                };
            }).ToList();
            return Results.Ok(new { mode = p.Mode, block_overdue = p.BlockOverdue, grace_days = p.GraceDays, include_orders = p.IncludeOrders, rows, groups });
        }).RequirePerm(Perm.ReportView);
    }

    public static async Task<CreditPolicy> PolicyAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<CreditPolicy>("""
               select mode as "Mode", block_overdue as "BlockOverdue", grace_days as "GraceDays", include_orders as "IncludeOrders"
               from credit_settings where company_id = @companyId
               """, new { companyId }, tx) ?? CreditPolicy.Default;

    /// <summary>
    /// Phần chưa lập hoá đơn của đơn bán đang mở theo khách (VND, gồm thuế): số lượng chưa lập hoá đơn / số lượng đặt × thành tiền dòng.
    /// partnerId null = mọi khách; excludeOrderId = đơn đang sửa; onlyOrderId = chỉ một đơn.
    /// Đã lập hoá đơn = hoá đơn đã ghi sổ (hoá đơn nháp chưa vào 131 nên phần đó vẫn là đơn chưa lập hoá đơn — người dùng 15/12);
    /// riêng chứng từ đang kiểm <paramref name="invoicingVoucherId"/> coi như đã lập (số của nó đã tính ở phần tăng nợ — không cộng hai lần).
    /// </summary>
    public static async Task<Dictionary<int, decimal>> OpenOrdersAsync(IDbConnection conn, int companyId, int? partnerId, int? excludeOrderId, int? onlyOrderId,
        IDbTransaction? tx = null, long? invoicingVoucherId = null)
        => (await conn.QueryAsync<(int PartnerId, decimal Amount)>("""
            select partner_id, sum(rest) from (
                select o.partner_id, round(sum((ol.amount - ol.discount_amount + ol.vat_amount)
                                               * greatest(ol.quantity - coalesce(inv.q, 0), 0) / nullif(ol.quantity, 0)) * o.exchange_rate, 0) as rest
                from orders o join order_lines ol on ol.order_id = o.id
                left join lateral (select sum(t.quantity) as q from trade_lines t join vouchers tv on tv.id = t.voucher_id
                                   where t.order_line_id = ol.id and not tv.is_delivery and (tv.status = 'posted' or tv.id = coalesce(@invoicingVoucherId, 0))) inv on true
                where o.company_id = @companyId and o.kind = 'SO' and o.status = 'open'
                  and (@partnerId::int is null or o.partner_id = @partnerId) and o.id <> coalesce(@excludeOrderId, 0)
                  and (@onlyOrderId::int is null or o.id = @onlyOrderId)
                group by o.id, o.partner_id, o.exchange_rate
            ) x group by partner_id
            """, new { companyId, partnerId, excludeOrderId, onlyOrderId, invoicingVoucherId }, tx)).ToDictionary(x => x.PartnerId, x => x.Amount);

    /// <summary>
    /// Dư nợ 131 của khách (không tính chứng từ <paramref name="excludeVoucherId"/>), hạn mức (riêng, hoặc theo nhóm khi chưa đặt), nợ quá hạn đến hôm nay;
    /// includeOrders: cộng đơn bán đang mở khác (trừ đơn đang sửa <paramref name="excludeOrderId"/>, trừ <paramref name="orderOffset"/> = phần đơn
    /// sắp chuyển thành hoá đơn). Sửa đơn: adding = số mới của đơn, increase = số mới − số cũ.
    /// </summary>
    public static async Task<CreditState> StateAsync(IDbConnection conn, int companyId, int partnerId, decimal adding, long? excludeVoucherId,
        IDbTransaction? tx = null, bool includeOrders = false, int? excludeOrderId = null, decimal orderOffset = 0, decimal? increase = null)
    {
        var (limit, group, groupId, groupName, groupLimit) = await conn.QuerySingleOrDefaultAsync<(decimal? Limit, string? Group, int? GroupId, string? GroupName, decimal? GroupLimit)>("""
            select coalesce(nullif(p.credit_limit, 0), g.credit_limit), case when coalesce(p.credit_limit, 0) = 0 and g.credit_limit > 0 then g.name end,
                   g.id, g.name, g.group_limit
            from partners p left join partner_groups g on g.id = p.group_id where p.id = @partnerId and p.company_id = @companyId
            """, new { partnerId, companyId }, tx);
        var open = includeOrders
            ? Math.Max(0, (await OpenOrdersAsync(conn, companyId, partnerId, excludeOrderId, null, tx, excludeVoucherId)).GetValueOrDefault(partnerId) - orderOffset)
            : 0;
        var balance = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(debit - credit) from opening_balances where company_id = @companyId and account like '131%' and partner_id = @partnerId), 0)
                 + coalesce((select sum(debit - credit) from ledger_entries where company_id = @companyId and account like '131%' and partner_id = @partnerId
                             and voucher_id <> coalesce(@ex, 0)), 0)
            """, new { companyId, partnerId, ex = excludeVoucherId }, tx);
        var a = (await DebtEndpoints.AgingAsync(conn, companyId, Account, DateTime.Today, partnerId, excludeVoucherId)).Partners.FirstOrDefault();
        decimal groupExposure = 0;
        if (groupLimit is > 0 && groupId is int gid)
        {
            // Tổng nợ cả nhóm: dư nợ 131 của mọi thành viên (không tính chứng từ đang lưu) + đơn bán đang mở của họ (trừ đơn đang sửa / phần sắp lập HĐ).
            groupExposure = await conn.ExecuteScalarAsync<decimal>("""
                select coalesce((select sum(debit - credit) from opening_balances o join partners m on m.id = o.partner_id
                                 where o.company_id = @companyId and o.account like '131%' and m.group_id = @gid), 0)
                     + coalesce((select sum(debit - credit) from ledger_entries e join partners m on m.id = e.partner_id
                                 where e.company_id = @companyId and e.account like '131%' and m.group_id = @gid and e.voucher_id <> coalesce(@ex, 0)), 0)
                """, new { companyId, gid, ex = excludeVoucherId }, tx);
            if (includeOrders)
            {
                var members = (await conn.QueryAsync<int>("select id from partners where company_id = @companyId and group_id = @gid", new { companyId, gid }, tx)).ToHashSet();
                var orders = await OpenOrdersAsync(conn, companyId, null, excludeOrderId, null, tx, excludeVoucherId);
                groupExposure += Math.Max(0, orders.Where(o => members.Contains(o.Key)).Sum(o => o.Value) - orderOffset);
            }
        }
        return new(limit, balance, adding, a is null ? 0 : a.ByBucket.Skip(1).Sum(), a?.MaxDaysOverdue ?? 0, open, group, increase,
            groupName, groupLimit, groupExposure);
    }

    /// <summary>
    /// Kiểm khi lưu; chặn (409) nếu chế độ block và chưa duyệt vượt. Duyệt vượt cần quyền credit.override — ghi nhật ký.
    /// adding = phần tăng nợ; đơn hàng: orderId = đơn đang lưu, exposure = số mới của cả đơn.
    /// Trả lời báo vượt khi đã duyệt vượt (màn nhập hàng loạt hiện lại), null khi không vượt / không chặn.
    /// </summary>
    public static async Task<string?> EnforceAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, bool canOverride, bool overrideRequested,
        int partnerId, decimal adding, long? excludeVoucherId, string label, int? orderId = null, decimal? exposure = null)
    {
        if (adding <= 0) return null;
        var p = await PolicyAsync(conn, companyId, tx);
        if (p.Mode != "block") return null;
        var r = CreditControl.Evaluate(p, await StateAsync(conn, companyId, partnerId, exposure ?? adding, excludeVoucherId, tx, p.IncludeOrders, orderId, 0,
            orderId is null ? null : adding));
        if (!r.Blocked) return null;
        if (overrideRequested && canOverride)
        {
            await Audit.WriteAsync(conn, tx, companyId, userId, "credit-override", "partners", partnerId, $"{label}: {string.Join(" ", r.Messages)}");
            return string.Join(" ", r.Messages);
        }
        throw new ErpException(string.Join(" ", r.Messages) + (canOverride
            ? " Chọn \"Duyệt vượt\" để vẫn lưu."
            : " Cần người có quyền duyệt vượt hạn mức nợ, hoặc thu nợ trước."), 409);
    }

    /// <summary>Hoá đơn bán (HD) đã ghi sổ: số tăng = phần ghi Nợ 131 của chính chứng từ cho khách đó.</summary>
    public static async Task<string?> EnforceInvoiceAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, bool canOverride, bool overrideRequested,
        long voucherId)
    {
        var v = await conn.QuerySingleOrDefaultAsync<(string Type, string Status, int? PartnerId, string No)>(
            "select voucher_type, status, partner_id, voucher_no from vouchers where id = @voucherId", new { voucherId }, tx);
        if (v.Type != "HD" || v.Status != "posted" || v.PartnerId is not int pid) return null;
        var adding = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(debit - credit), 0) from ledger_entries where voucher_id = @voucherId and account like '131%' and partner_id = @pid
            """, new { voucherId, pid }, tx);
        return await EnforceAsync(conn, tx, companyId, userId, canOverride, overrideRequested, pid, adding, voucherId, $"hoá đơn {v.No}");
    }
}
