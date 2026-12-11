using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Biểu đồ mua hàng / bán hàng. Mua: giá trị mua = tiền hàng chưa thuế hoá đơn mua đã ghi sổ trừ trả lại hàng mua; phải trả 331; hàng về chưa có hoá đơn.
/// Bán: doanh thu thuần = tiền hàng chưa thuế hoá đơn bán trừ hàng bán bị trả lại / giảm giá hàng bán; giá vốn, lãi gộp; phải thu 131.
/// 12 tháng đến hết kỳ, đối tượng / mặt hàng nhiều nhất trong kỳ, công nợ theo tuổi nợ tại cuối kỳ.
/// </summary>
public static class TradeDashboardEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reports").RequireAuthorization().CompanyScope();
        g.MapGet("/purchase-dashboard", (HttpContext ctx, Db db, DateTime from, DateTime to) => DashboardAsync(ctx, db, false, from, to)).RequirePerm(Perm.ReportView);
        g.MapGet("/sales-dashboard", (HttpContext ctx, Db db, DateTime from, DateTime to) => DashboardAsync(ctx, db, true, from, to)).RequirePerm(Perm.ReportView);
    }

    private static async Task<IResult> DashboardAsync(HttpContext ctx, Db db, bool sale, DateTime from, DateTime to)
    {
        if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        var (plus, minus) = sale ? ("HD", "TL") : ("MH", "TM");
        // Theo dòng, đã ghi sổ, theo ngày hạch toán: chứng từ chính cộng, trả lại trừ. Bán: giảm giá hàng bán (TL chỉ giảm giá) trừ doanh thu, không số lượng / giá vốn.
        var lines = $"""
            select v.posting_date, v.partner_id, t.item_id,
                   case when v.price_only then 0 else t.quantity end * case when v.voucher_type = '{minus}' then -1 else 1 end as qty,
                   t.net_vnd * case when v.voucher_type = '{minus}' then -1 else 1 end as net,
                   case when v.price_only then 0 else coalesce(t.cost_amount, 0) end * case when v.voucher_type = '{minus}' then -1 else 1 end as cost,
                   v.id as voucher_id, v.voucher_type
            from vouchers v join trade_lines t on t.voucher_id = v.id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('{plus}', '{minus}') {(sale ? "" : "and not v.price_only")}
            """;
        var monthFrom = new DateTime(to.Year, to.Month, 1).AddMonths(-11);
        var months = await conn.QueryAsync($"""
            select to_char(x.posting_date, 'YYYY-MM') as month, sum(x.net) as net, sum(x.cost) as cost
            from ({lines}) x where x.posting_date between @monthFrom::date and @to::date group by 1 order by 1
            """, new { companyId, monthFrom, to = to.Date });
        var args = new { companyId, from = from.Date, to = to.Date };
        var kpi = await conn.QuerySingleAsync($"""
            select coalesce(sum(x.net), 0) as net, coalesce(sum(x.cost), 0) as cost,
                   count(distinct x.voucher_id) filter (where x.voucher_type = '{plus}') as invoices,
                   count(distinct x.partner_id) filter (where x.voucher_type = '{plus}') as partners
            from ({lines}) x where x.posting_date between @from::date and @to::date
            """, args);
        var partners = (await conn.QueryAsync<(int? PartnerId, string? Code, string? Name, decimal Net, decimal Cost, int Invoices)>($"""
            select x.partner_id, p.code, p.name, sum(x.net), sum(x.cost), count(distinct x.voucher_id) filter (where x.voucher_type = '{plus}')::int
            from ({lines}) x left join partners p on p.id = x.partner_id
            where x.posting_date between @from::date and @to::date group by x.partner_id, p.code, p.name having sum(x.net) <> 0 order by 4 desc
            """, args)).ToList();
        var items = (await conn.QueryAsync<(int ItemId, string Code, string Name, string? Unit, decimal Qty, decimal Net, decimal Cost)>($"""
            select x.item_id, i.code, i.name, i.unit, sum(x.qty), sum(x.net), sum(x.cost)
            from ({lines}) x join items i on i.id = x.item_id
            where x.posting_date between @from::date and @to::date group by x.item_id, i.code, i.name, i.unit having sum(x.net) <> 0 order by 6 desc
            """, args)).ToList();
        var aging = await DebtEndpoints.AgingAsync(conn, companyId, sale ? "131" : "331", to.Date, null);
        var buckets = Enumerable.Range(0, 6).Select(b => aging.Partners.Sum(p => p.ByBucket[b])).ToArray();
        (int N, decimal Net) pending = (0, 0);
        if (!sale)
            pending = await conn.QuerySingleAsync<(int N, decimal Net)>("""
                select count(*)::int, coalesce(sum((select coalesce(sum(t.net_vnd), 0) from trade_lines t where t.voucher_id = v.id)
                    + (select coalesce(sum(c.amount), 0) from trade_costs c where c.voucher_id = v.id and (c.partner_id is null or c.partner_id = v.partner_id))), 0)
                from vouchers v where v.company_id = @companyId and v.voucher_type = 'MH' and v.invoice_later and v.invoice_receipt_id is null and v.status = 'posted'
                """, new { companyId });
        const int Top = 10;
        return Results.Ok(new
        {
            from = from.Date, to = to.Date, kpi,
            balance = aging.Partners.Sum(p => p.Balance), overdue = buckets.Skip(1).Sum(),
            pending_invoices = pending.N, pending_net = pending.Net,
            months,
            partners = partners.Take(Top).Select(s => new { partner_id = s.PartnerId, code = s.Code, name = s.Name ?? "(không đối tượng)", net = s.Net, cost = s.Cost, invoices = s.Invoices }),
            partners_other = partners.Skip(Top).Sum(s => s.Net), partners_count = partners.Count,
            items = items.Take(Top).Select(i => new { item_id = i.ItemId, code = i.Code, name = i.Name, unit = i.Unit, qty = i.Qty, net = i.Net, cost = i.Cost }),
            items_other = items.Skip(Top).Sum(i => i.Net), items_count = items.Count,
            aging = new[] { "Chưa đến hạn", "1–30 ngày", "31–60 ngày", "61–90 ngày", "91–180 ngày", "Trên 180 ngày" }
                .Select((label, k) => new { label, amount = buckets[k] }),
        });
    }
}
