using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Biểu đồ mua hàng: giá trị mua (tiền hàng chưa thuế của hoá đơn mua đã ghi sổ trừ trả lại hàng mua) 12 tháng đến hết kỳ, nhà cung cấp / mặt hàng mua nhiều
/// nhất trong kỳ, công nợ phải trả 331 theo tuổi nợ tại cuối kỳ, hàng về chưa có hoá đơn.
/// </summary>
public static class PurchaseDashboardEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reports").RequireAuthorization().CompanyScope();
        g.MapGet("/purchase-dashboard", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            // Tiền hàng theo dòng: hoá đơn mua cộng, trả lại hàng mua trừ (chỉ chứng từ đã ghi sổ, theo ngày hạch toán).
            const string Lines = """
                select v.posting_date, v.partner_id, t.item_id, t.quantity * case when v.voucher_type = 'TM' then -1 else 1 end as qty,
                       t.net_vnd * case when v.voucher_type = 'TM' then -1 else 1 end as net, v.id as voucher_id, v.voucher_type
                from vouchers v join trade_lines t on t.voucher_id = v.id
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('MH', 'TM') and not v.price_only
                """;
            var monthFrom = new DateTime(to.Year, to.Month, 1).AddMonths(-11);
            var months = await conn.QueryAsync($"""
                select to_char(x.posting_date, 'YYYY-MM') as month, sum(x.net) as net
                from ({Lines}) x where x.posting_date between @monthFrom::date and @to::date group by 1 order by 1
                """, new { companyId, monthFrom, to = to.Date });
            var args = new { companyId, from = from.Date, to = to.Date };
            var kpi = await conn.QuerySingleAsync($"""
                select coalesce(sum(x.net), 0) as net, count(distinct x.voucher_id) filter (where x.voucher_type = 'MH') as invoices,
                       count(distinct x.partner_id) filter (where x.voucher_type = 'MH') as suppliers
                from ({Lines}) x where x.posting_date between @from::date and @to::date
                """, args);
            var suppliers = (await conn.QueryAsync<(int? PartnerId, string? Code, string? Name, decimal Net, int Invoices)>($"""
                select x.partner_id, p.code, p.name, sum(x.net), count(distinct x.voucher_id) filter (where x.voucher_type = 'MH')::int
                from ({Lines}) x left join partners p on p.id = x.partner_id
                where x.posting_date between @from::date and @to::date group by x.partner_id, p.code, p.name having sum(x.net) <> 0 order by 4 desc
                """, args)).ToList();
            var items = (await conn.QueryAsync<(int ItemId, string Code, string Name, string? Unit, decimal Qty, decimal Net)>($"""
                select x.item_id, i.code, i.name, i.unit, sum(x.qty), sum(x.net)
                from ({Lines}) x join items i on i.id = x.item_id
                where x.posting_date between @from::date and @to::date group by x.item_id, i.code, i.name, i.unit having sum(x.net) <> 0 order by 6 desc
                """, args)).ToList();
            var aging = await DebtEndpoints.AgingAsync(conn, companyId, "331", to.Date, null);
            var buckets = Enumerable.Range(0, 6).Select(b => aging.Partners.Sum(p => p.ByBucket[b])).ToArray();
            var pending = await conn.QuerySingleAsync<(int N, decimal Net)>("""
                select count(*)::int, coalesce(sum((select coalesce(sum(t.net_vnd), 0) from trade_lines t where t.voucher_id = v.id)
                    + (select coalesce(sum(c.amount), 0) from trade_costs c where c.voucher_id = v.id and (c.partner_id is null or c.partner_id = v.partner_id))), 0)
                from vouchers v where v.company_id = @companyId and v.voucher_type = 'MH' and v.invoice_later and v.invoice_receipt_id is null and v.status = 'posted'
                """, new { companyId });
            const int Top = 10;
            return Results.Ok(new
            {
                from = from.Date, to = to.Date, kpi,
                payable = aging.Partners.Sum(p => p.Balance), overdue = buckets.Skip(1).Sum(),
                pending_invoices = pending.N, pending_net = pending.Net,
                months,
                suppliers = suppliers.Take(Top).Select(s => new { partner_id = s.PartnerId, code = s.Code, name = s.Name ?? "(không đối tượng)", net = s.Net, invoices = s.Invoices }),
                suppliers_other = suppliers.Skip(Top).Sum(s => s.Net), suppliers_count = suppliers.Count,
                items = items.Take(Top).Select(i => new { item_id = i.ItemId, code = i.Code, name = i.Name, unit = i.Unit, qty = i.Qty, net = i.Net }),
                items_other = items.Skip(Top).Sum(i => i.Net), items_count = items.Count,
                aging = new[] { "Chưa đến hạn", "1–30 ngày", "31–60 ngày", "61–90 ngày", "91–180 ngày", "Trên 180 ngày" }
                    .Select((label, k) => new { label, amount = buckets[k] }),
            });
        }).RequirePerm(Perm.ReportView);
    }
}
