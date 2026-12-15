using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Base">avg = giá vốn bình quân tồn kho hiện tại; last = giá nhập của lần mua gần nhất (gồm chi phí mua phân bổ); catalog = giá mua khai trên mặt hàng.</param>
public sealed record SalePricingInput(string Base, string Method, decimal Value, decimal? RoundTo, int? GroupId, string? Search, int? PriceListId);
public sealed record SalePricingRow(int ItemId, decimal Price);
public sealed record SalePricingApplyInput(string Target, int? PriceListId, List<SalePricingRow>? Rows);

/// <summary>Tính giá bán hàng loạt từ giá vốn / giá mua + tỷ lệ lãi: xem trước (giá hiện tại, giá mới, chênh) rồi ghi vào giá bán của mặt hàng hoặc một bảng giá bán.</summary>
public static class SalePricingEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/sale-pricing").RequireAuthorization().CompanyScope();

        g.MapPost("/preview", async (HttpContext ctx, Db db, SalePricingInput i) =>
        {
            if (i.Base is not ("avg" or "last" or "catalog")) throw new ErpException("Chọn giá làm gốc: giá vốn bình quân, giá mua gần nhất hoặc giá mua khai báo.");
            if (!SalePricing.Methods.Contains(i.Method)) throw new ErpException("Chọn cách tính: % lãi trên giá vốn, % lãi trên giá bán hoặc cộng số tiền.");
            if (i.Value < 0 || i.Method == "margin" && i.Value >= 100) throw new ErpException("Tỷ lệ lãi không hợp lệ (lãi trên giá bán phải dưới 100%).");
            var roundTo = i.RoundTo ?? 0;
            if (roundTo < 0) throw new ErpException("Làm tròn không hợp lệ.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (i.PriceListId is int pl && !await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from price_lists where id = @pl and company_id = @companyId and side = 'sale')", new { pl, companyId }))
                throw new ErpException("Không tìm thấy bảng giá bán.", 404);
            var rows = await conn.QueryAsync<(int Id, string Code, string Name, string? Unit, string? GroupName, decimal? SalePrice, decimal? ListPrice, decimal? Cost)>("""
                with st as (
                    select item_id, sum(q) as q, sum(v) as v from (
                        select item_id, quantity as q, value as v from item_openings where company_id = @companyId
                        union all
                        select item_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @companyId) x
                    group by item_id),
                lastbuy as (
                    select distinct on (t.item_id) t.item_id, (t.net_vnd + coalesce(t.extra_cost, 0)) / nullif(t.quantity, 0) as cost
                    from trade_lines t join vouchers v on v.id = t.voucher_id
                    where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and t.quantity > 0
                    order by t.item_id, v.posting_date desc, v.id desc)
                select i.id, i.code, i.name, i.unit, g.name, i.sale_price,
                       (select pli.price from price_list_items pli where pli.price_list_id = @pl and pli.item_id = i.id and pli.min_qty = 0),
                       case @base when 'avg' then case when st.q > 0 then st.v / st.q end
                                  when 'last' then lb.cost
                                  else nullif(i.purchase_price, 0) end
                from items i left join item_groups g on g.id = i.group_id
                left join st on st.item_id = i.id left join lastbuy lb on lb.item_id = i.id
                -- Dịch vụ không có tồn kho / lần mua: chỉ tính theo giá mua khai báo.
                where i.company_id = @companyId and i.is_active and (i.item_type <> 'service' or @base = 'catalog')
                order by i.code
                """, new { companyId, pl = i.PriceListId, @base = i.Base });
            var q = (i.Search ?? "").Trim().ToLowerInvariant();
            var groupName = i.GroupId is int gid ? await conn.ExecuteScalarAsync<string?>("select name from item_groups where id = @gid", new { gid }) : null;
            return Results.Ok(rows
                .Where(r => (groupName is null || r.GroupName == groupName) && (q.Length == 0 || r.Code.ToLowerInvariant().Contains(q) || r.Name.ToLowerInvariant().Contains(q)))
                .Select(r =>
                {
                    var cost = r.Cost is decimal c && c > 0 ? Math.Round(c, 2) : (decimal?)null;
                    var current = i.PriceListId is null ? r.SalePrice : r.ListPrice;
                    var price = cost is decimal cc ? SalePricing.Price(cc, i.Method, i.Value, roundTo) : (decimal?)null;
                    return new
                    {
                        item_id = r.Id, code = r.Code, name = r.Name, unit = r.Unit, group_name = r.GroupName, cost, current_price = current, new_price = price,
                        change = price is decimal np && current is decimal cp && cp > 0 ? Math.Round((np - cp) / cp * 100, 1) : (decimal?)null,
                        margin = price is decimal p2 && p2 > 0 && cost is decimal c2 ? Math.Round((p2 - c2) / p2 * 100, 1) : (decimal?)null,
                    };
                }));
        }).RequirePerm(Perm.CatView);

        g.MapPost("/apply", async (HttpContext ctx, Db db, SalePricingApplyInput i) =>
        {
            var rows = (i.Rows ?? []).Where(r => r.Price >= 0).DistinctBy(r => r.ItemId).ToList();
            if (rows.Count == 0) throw new ErpException("Chưa chọn mặt hàng nào.");
            if (rows.Count > 20000) throw new ErpException("Quá nhiều mặt hàng một lần.");
            if (rows.Any(r => decimal.Round(r.Price, 2) != r.Price)) throw new ErpException("Giá bán tối đa 2 số lẻ.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var ids = rows.Select(r => r.ItemId).ToArray();
            if (await conn.ExecuteScalarAsync<int>("select count(*) from items where id = any(@ids) and company_id = @companyId", new { ids, companyId }, tx) != ids.Length)
                throw new ErpException("Có mặt hàng không thuộc đơn vị.");
            string where;
            if (i.Target == "items")
            {
                await conn.ExecuteAsync("update items set sale_price = r.price from unnest(@ids, @prices) as r(id, price) where items.id = r.id",
                    new { ids, prices = rows.Select(r => r.Price).ToArray() }, tx);
                where = "giá bán mặt hàng";
            }
            else if (i.Target == "price_list" && i.PriceListId is int pl)
            {
                var (name, cur) = await conn.QuerySingleOrDefaultAsync<(string Code, string Currency)?>(
                    "select code, currency from price_lists where id = @pl and company_id = @companyId and side = 'sale'", new { pl, companyId }, tx)
                    ?? throw new ErpException("Không tìm thấy bảng giá bán.", 404);
                // Giá tính ở màn này là VND (giá vốn / giá mua + tỷ lệ): không ghi vào bảng giá ngoại tệ.
                if (cur != "VND") throw new ErpException($"Bảng giá {name} theo {cur} — giá tính ở đây là VND, chỉ ghi vào bảng giá VND.");
                await conn.ExecuteAsync("""
                    insert into price_list_items(price_list_id, item_id, min_qty, price, discount_rate)
                    select @pl, r.id, 0, r.price, 0 from unnest(@ids, @prices) as r(id, price)
                    on conflict (price_list_id, item_id, min_qty) do update set price = excluded.price
                    """, new { pl, ids, prices = rows.Select(r => r.Price).ToArray() }, tx);
                where = $"bảng giá {name}";
            }
            else throw new ErpException("Chọn nơi ghi giá: giá bán của mặt hàng hoặc một bảng giá bán.");
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "sale-pricing", null, $"{rows.Count} mặt hàng → {where}");
            await tx.CommitAsync();
            return Results.Ok(new { updated = rows.Count, target = where });
        }).RequirePerm(Perm.CatEdit);
    }
}
