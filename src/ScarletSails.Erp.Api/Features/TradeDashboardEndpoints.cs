using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Biểu đồ mua hàng / bán hàng. Mua: giá trị mua = tiền hàng chưa thuế hoá đơn mua đã ghi sổ trừ trả lại hàng mua; phải trả 331; hàng về chưa có hoá đơn.
/// Bán: doanh thu thuần = tiền hàng chưa thuế hoá đơn bán trừ hàng bán bị trả lại / giảm giá hàng bán, trừ thuế TTĐB, thuế xuất khẩu; giá vốn, lãi gộp; phải thu 131.
/// 12 tháng đến hết kỳ, từng ngày trong kỳ, đối tượng / mặt hàng nhiều nhất trong kỳ, công nợ theo tuổi nợ tại cuối kỳ.
/// </summary>
public static class TradeDashboardEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reports").RequireAuthorization().CompanyScope();
        g.MapGet("/purchase-dashboard", (HttpContext ctx, Db db, DateTime from, DateTime to) => DashboardAsync(ctx, db, false, from, to)).RequirePerm(Perm.ReportView);
        g.MapGet("/sales-dashboard", (HttpContext ctx, Db db, DateTime from, DateTime to) => DashboardAsync(ctx, db, true, from, to)).RequirePerm(Perm.ReportView);
        g.MapGet("/inventory-dashboard", InventoryAsync).RequirePerm(Perm.ReportView);
    }

    /// <summary>
    /// Biểu đồ kho: giá trị tồn cuối kỳ (tồn đầu kỳ + nhập − xuất đến ngày cuối kỳ), nhập / xuất trong kỳ và 12 tháng (không tính chuyển kho), tồn theo kho, mặt hàng tồn
    /// lớn nhất, hàng chậm luân chuyển (≥ 90 ngày không xuất — như báo cáo Hàng chậm luân chuyển), số mặt hàng dưới tồn tối thiểu.
    /// </summary>
    private static async Task<IResult> InventoryAsync(HttpContext ctx, Db db, DateTime from, DateTime to)
    {
        if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        var d = to.Date;
        const string Stock = """
            select item_id, warehouse_id, sum(q) as q, sum(v) as v from (
                select item_id, warehouse_id, quantity as q, value as v from item_openings where company_id = @companyId
                union all
                select item_id, warehouse_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @companyId and posting_date <= @d::date
            ) x group by item_id, warehouse_id
            """;
        var args = new { companyId, d, from = from.Date };
        var kpi = await conn.QuerySingleAsync<(decimal Value, int Items)>($"""
            with s as ({Stock}), it as (select item_id, sum(q) as q, sum(v) as v from s group by item_id)
            select coalesce(sum(v), 0), (count(*) filter (where q > 0))::int from it
            """, args);
        var below = await conn.ExecuteScalarAsync<int>($"""
            with s as ({Stock})
            select count(*)::int from items i left join (select item_id, sum(q) as q from s group by item_id) t on t.item_id = i.id
            where i.company_id = @companyId and i.is_active and i.item_type <> 'service' and item_min_stock(i.id, null) > 0 and coalesce(t.q, 0) < item_min_stock(i.id, null)
            """, args);
        var flow = await conn.QuerySingleAsync<(decimal In, decimal Out)>("""
            select coalesce(sum(value_in), 0), coalesce(sum(value_out), 0) from stock_entries
            where company_id = @companyId and voucher_type <> 'CK' and posting_date between @from::date and @d::date
            """, args);
        var monthFrom = new DateTime(d.Year, d.Month, 1).AddMonths(-11);
        var months = await conn.QueryAsync("""
            select to_char(posting_date, 'YYYY-MM') as month, sum(value_in) as value_in, sum(value_out) as value_out from stock_entries
            where company_id = @companyId and voucher_type <> 'CK' and posting_date between @monthFrom::date and @d::date group by 1 order by 1
            """, new { companyId, monthFrom, d });
        var warehouses = await conn.QueryAsync($"""
            with s as ({Stock})
            select w.id as warehouse_id, w.code, w.name, sum(s.v) as value from s join warehouses w on w.id = s.warehouse_id
            group by w.id, w.code, w.name having sum(s.v) <> 0 order by 4 desc
            """, args);
        var items = (await conn.QueryAsync<(int ItemId, string Code, string Name, string? Unit, decimal Qty, decimal Value)>($"""
            with s as ({Stock})
            select i.id, i.code, i.name, i.unit, sum(s.q), sum(s.v) from s join items i on i.id = s.item_id
            group by i.id, i.code, i.name, i.unit having sum(s.q) > 0 order by 6 desc
            """, args)).ToList();
        var slow = (await conn.QueryAsync<(int ItemId, string Code, string Name, decimal Value, int Idle)>($"""
            with s as ({Stock}), st as (select item_id, sum(q) as q, sum(v) as v from s group by item_id having sum(q) > 0),
            m as (select item_id, max(posting_date) filter (where qty_out > 0) as last_out, max(posting_date) filter (where qty_in > 0) as last_in
                  from stock_entries where company_id = @companyId and posting_date <= @d::date and voucher_type <> 'CK' group by item_id)
            select i.id, i.code, i.name, st.v, (@d::date - coalesce(m.last_out, m.last_in, c.start_date))::int
            from st join items i on i.id = st.item_id join companies c on c.id = i.company_id left join m on m.item_id = st.item_id
            where (@d::date - coalesce(m.last_out, m.last_in, c.start_date)) >= 90 order by st.v desc
            """, args)).ToList();
        const int Top = 10;
        return Results.Ok(new
        {
            from = from.Date, to = d, stock_value = kpi.Value, items_in_stock = kpi.Items, below_min = below, value_in = flow.In, value_out = flow.Out,
            months, warehouses,
            items = items.Take(Top).Select(x => new { item_id = x.ItemId, code = x.Code, name = x.Name, unit = x.Unit, qty = x.Qty, value = x.Value }),
            items_other = items.Skip(Top).Sum(x => x.Value), items_count = items.Count,
            slow = slow.Take(Top).Select(x => new { item_id = x.ItemId, code = x.Code, name = x.Name, value = x.Value, idle_days = x.Idle }),
            slow_count = slow.Count, slow_value = slow.Sum(x => x.Value),
        });
    }

    // Giảm giá hàng mua (chứng từ chi phí mua chỉ giảm giá): phần giảm đã chia vào từng dòng nhập gốc (số âm) — trừ giá trị mua, không số lượng.
    private const string PurchaseAllowanceLines = """
        union all
        select v.posting_date, v.partner_id, t.item_id, 0, coalesce(t.extra_cost, 0), 0, v.id, v.voucher_type
        from vouchers v join trade_lines t on t.voucher_id = v.id
        where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'CP' and v.price_only
        """;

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
                   {(sale ? "(t.net_vnd - t.excise_tax - t.export_tax)" : "t.net_vnd")} * case when v.voucher_type = '{minus}' then -1 else 1 end as net,
                   case when v.price_only then 0 else coalesce(t.cost_amount, 0) end * case when v.voucher_type = '{minus}' then -1 else 1 end as cost,
                   v.id as voucher_id, v.voucher_type
            from vouchers v join trade_lines t on t.voucher_id = v.id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('{plus}', '{minus}') {(sale ? "" : "and not v.price_only")}
            {(sale ? "" : PurchaseAllowanceLines)}
            """;
        var monthFrom = new DateTime(to.Year, to.Month, 1).AddMonths(-11);
        var months = await conn.QueryAsync($"""
            select to_char(x.posting_date, 'YYYY-MM') as month, sum(x.net) as net, sum(x.cost) as cost
            from ({lines}) x where x.posting_date between @monthFrom::date and @to::date group by 1 order by 1
            """, new { companyId, monthFrom, to = to.Date });
        var args = new { companyId, from = from.Date, to = to.Date };
        // Từng ngày trong kỳ (tối đa 366 ngày cuối kỳ) — app điện thoại vẽ theo ngày / gộp theo tuần.
        var dayFrom = (to.Date - from.Date).TotalDays > 365 ? to.Date.AddDays(-365) : from.Date;
        var days = await conn.QueryAsync($"""
            select x.posting_date::timestamp as date, sum(x.net) as net, sum(x.cost) as cost
            from ({lines}) x where x.posting_date between @dayFrom::date and @to::date group by 1 order by 1
            """, new { companyId, dayFrom, to = to.Date });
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
                from vouchers v left join invoice_receipts r on r.id = v.invoice_receipt_id
                where v.company_id = @companyId and v.voucher_type = 'MH' and v.invoice_later and v.status = 'posted' and v.posting_date <= @to::date
                  and (r.id is null or r.receipt_date > @to::date)
                """, new { companyId, to = to.Date });
        const int Top = 10;
        return Results.Ok(new
        {
            from = from.Date, to = to.Date, kpi,
            balance = aging.Partners.Sum(p => p.Balance), overdue = buckets.Skip(1).Sum(),
            pending_invoices = pending.N, pending_net = pending.Net,
            months, days,
            partners = partners.Take(Top).Select(s => new { partner_id = s.PartnerId, code = s.Code, name = s.Name ?? "(không đối tượng)", net = s.Net, cost = s.Cost, invoices = s.Invoices }),
            partners_other = partners.Skip(Top).Sum(s => s.Net), partners_count = partners.Count,
            items = items.Take(Top).Select(i => new { item_id = i.ItemId, code = i.Code, name = i.Name, unit = i.Unit, qty = i.Qty, net = i.Net, cost = i.Cost }),
            items_other = items.Skip(Top).Sum(i => i.Net), items_count = items.Count,
            aging = new[] { "Chưa đến hạn", "1–30 ngày", "31–60 ngày", "61–90 ngày", "91–180 ngày", "Trên 180 ngày" }
                .Select((label, k) => new { label, amount = buckets[k] }),
        });
    }
}
