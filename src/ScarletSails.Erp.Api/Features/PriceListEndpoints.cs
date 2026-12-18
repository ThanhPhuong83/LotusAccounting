using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PriceListItemInput(int ItemId, decimal? MinQty, decimal Price, decimal? DiscountRate);
/// <param name="ChannelId">Bảng giá bán theo kênh (mã thống kê) / <paramref name="AreaId"/> khu vực bán hàng (gồm khu vực con) / <paramref name="OutletTypeId"/> loại điểm bán (312) — trống = mọi khách.</param>
public sealed record PriceListInput(string Code, string Name, string Side, int? PartnerId, string? Currency, DateTime? ValidFrom,
    DateTime? ValidTo, string? Note, bool? IsActive, List<PriceListItemInput> Items, int? ChannelId = null, int? AreaId = null, int? OutletTypeId = null);
public sealed record PriceLookupLine(int ItemId, decimal? Quantity);
public sealed record PriceLookupInput(string Side, int? PartnerId, DateTime? Date, string? Currency, List<PriceLookupLine> Lines);

/// <summary>
/// Bảng giá bán / mua: theo khách hàng (nhà cung cấp), theo kênh / khu vực / loại điểm bán (bảng giá bán, 312) hoặc chung, theo số lượng tối thiểu, loại tiền, thời hạn.
/// Chứng từ, đơn hàng hỏi giá qua /prices/lookup khi chọn hàng, đổi số lượng, đổi đối tượng.
/// </summary>
public static class PriceListEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/price-lists").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, string? side) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select l.id, l.code, l.name, l.side, l.partner_id, p.code as partner_code, p.name as partner_name, l.currency,
                       l.valid_from, l.valid_to, l.note, l.is_active,
                       l.channel_id, sc.name as channel_name, l.area_id, a.name as area_name, l.outlet_type_id, t.name as outlet_type_name,
                       (select count(*) from price_list_items i where i.price_list_id = l.id) as item_count
                from price_lists l left join partners p on p.id = l.partner_id
                     left join stat_codes sc on sc.id = l.channel_id left join dms_areas a on a.id = l.area_id left join dms_outlet_types t on t.id = l.outlet_type_id
                where l.company_id = @companyId and (@side::text is null or l.side = @side)
                order by l.code
                """, new { companyId = ctx.CompanyId(), side }));
        }).RequirePerm(Perm.CatView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var header = await conn.QuerySingleOrDefaultAsync("""
                select l.*, p.code as partner_code, p.name as partner_name
                from price_lists l left join partners p on p.id = l.partner_id
                where l.id = @id and l.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy bảng giá.", 404);
            var items = await conn.QueryAsync("""
                select x.id, x.item_id, i.code as item_code, i.name as item_name, i.unit, x.min_qty, x.price, x.discount_rate
                from price_list_items x join items i on i.id = x.item_id
                where x.price_list_id = @id order by i.code, x.min_qty
                """, new { id });
            return Results.Ok(new { header, items });
        }).RequirePerm(Perm.CatView);

        g.MapPost("", async (HttpContext ctx, Db db, PriceListInput input) =>
            Results.Ok(new { id = await Save(db, ctx.CompanyId(), ctx.UserId(), null, input) })).RequirePerm(Perm.CatEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, PriceListInput input) =>
            Results.Ok(new { id = await Save(db, ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.CatEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from price_lists where id = @id and company_id = @c", new { id, c = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy bảng giá.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "price_list", id);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // Hỏi giá cho nhiều dòng một lần. Không có bảng giá phù hợp → null (form giữ giá danh mục / giá đang nhập).
        var prices = api.MapGroup("/prices").RequireAuthorization().CompanyScope();
        prices.MapPost("/lookup", async (HttpContext ctx, Db db, PriceLookupInput input) =>
        {
            var side = NormalizeSide(input.Side);
            var currency = string.IsNullOrWhiteSpace(input.Currency) ? "VND" : input.Currency.Trim().ToUpperInvariant();
            var date = (input.Date ?? DateTime.Today).Date;
            if (input.Lines is null || input.Lines.Count > 500) throw new ErpException("Tối đa 500 dòng mỗi lần hỏi giá.");
            var itemIds = input.Lines.Select(l => l.ItemId).Distinct().ToArray();
            await using var conn = await db.OpenAsync();
            // Bảng giá bán theo kênh / khu vực / loại điểm bán (312) xét theo điểm bán của khách; bảng giá mua không có các ô này.
            var rows = (await conn.QueryAsync<PriceRow>($"""
                {PromotionStore.TargetCte}
                select x.item_id as "ItemId", l.id as "ListId", l.code as "ListCode", l.partner_id as "PartnerId",
                       l.valid_from::timestamp as "ValidFrom", x.min_qty as "MinQty", x.price as "Price", x.discount_rate as "DiscountRate",
                       {PromotionStore.TargetSpec("l")} as "Spec"
                from price_list_items x join price_lists l on l.id = x.price_list_id left join ctx on true
                where l.company_id = @companyId and l.is_active and l.side = @side and l.currency = @currency
                  and (l.partner_id is null or l.partner_id = @partnerId) and {PromotionStore.TargetMatch("l")}
                  and (l.valid_from is null or l.valid_from <= @date::date) and (l.valid_to is null or l.valid_to >= @date::date)
                  and x.item_id = any(@itemIds)
                """, new { companyId = ctx.CompanyId(), side, currency, partnerId = input.PartnerId, date, itemIds }))
                .ToLookup(r => r.ItemId, r => new PriceCandidate(r.ListId, r.ListCode, r.PartnerId, r.ValidFrom, r.MinQty, r.Price, r.DiscountRate, r.Spec));
            return Results.Ok(input.Lines.Select(l =>
            {
                var best = TradeRules.PickPrice(rows[l.ItemId], input.PartnerId, l.Quantity ?? 0);
                return best is null ? null : new
                {
                    item_id = l.ItemId, quantity = l.Quantity, price = best.Price, discount_rate = best.DiscountRate,
                    price_list_code = best.ListCode, min_qty = best.MinQty,
                };
            }));
        }).RequirePerm(Perm.VoucherView).ScopeAware();
    }

    private sealed record PriceRow(int ItemId, int ListId, string ListCode, int? PartnerId, DateTime? ValidFrom, decimal MinQty,
        decimal Price, decimal DiscountRate, int Spec);

    private static string NormalizeSide(string? side)
        => side?.Trim().ToLowerInvariant() is "sale" or "purchase" ? side.Trim().ToLowerInvariant()
           : throw new ErpException("Bảng giá phải là bảng giá bán hoặc bảng giá mua.");

    private static async Task<int> Save(Db db, int companyId, int userId, int? id, PriceListInput input)
    {
        var side = NormalizeSide(input.Side);
        var code = input.Code?.Trim();
        var name = input.Name?.Trim();
        if (string.IsNullOrEmpty(code) || code.Length > 30) throw new ErpException("Mã bảng giá bắt buộc, tối đa 30 ký tự.");
        if (string.IsNullOrEmpty(name) || name.Length > 200) throw new ErpException("Tên bảng giá bắt buộc, tối đa 200 ký tự.");
        if (input.ValidFrom is DateTime f && input.ValidTo is DateTime t && t.Date < f.Date) throw new ErpException("Đến ngày phải sau Từ ngày.");
        var items = input.Items ?? [];
        if (items.Count == 0) throw new ErpException("Bảng giá chưa có mặt hàng.");
        if (items.Count > 5000) throw new ErpException("Một bảng giá tối đa 5.000 dòng.");
        for (var i = 0; i < items.Count; i++)
        {
            var x = items[i];
            var row = $"Dòng {i + 1}";
            if (x.Price < 0 || decimal.Round(x.Price, 2) != x.Price) throw new ErpException($"{row}: đơn giá không âm, tối đa 2 số lẻ.");
            if ((x.MinQty ?? 0) < 0 || decimal.Round(x.MinQty ?? 0, 3) != (x.MinQty ?? 0)) throw new ErpException($"{row}: số lượng tối thiểu không âm, tối đa 3 số lẻ.");
            if (x.DiscountRate is < 0 or > 100) throw new ErpException($"{row}: chiết khấu phải từ 0 đến 100%.");
        }
        var dup = items.GroupBy(x => (x.ItemId, x.MinQty ?? 0)).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new ErpException("Có mặt hàng lặp lại cùng mức số lượng tối thiểu.");

        var currency = string.IsNullOrWhiteSpace(input.Currency) ? "VND" : input.Currency.Trim().ToUpperInvariant();
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from currencies where code = @currency)", new { currency }, tx))
            throw new ErpException($"Loại tiền {currency} không có trong danh mục.");
        if (input.PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>(
                $"select exists(select 1 from partners where id = @pid and company_id = @companyId and {(side == "sale" ? "is_customer" : "is_supplier")})",
                new { pid, companyId }, tx))
            throw new ErpException(side == "sale" ? "Đối tượng của bảng giá phải là khách hàng." : "Đối tượng của bảng giá phải là nhà cung cấp.");
        await TradeService.LoadItems(conn, tx, companyId, items.Select(x => x.ItemId));
        var targeted = input.ChannelId is not null || input.AreaId is not null || input.OutletTypeId is not null;
        if (targeted && side != "sale") throw new ErpException("Kênh, khu vực, loại điểm bán chỉ dùng cho bảng giá bán.");
        if (targeted && input.PartnerId is not null) throw new ErpException("Bảng giá riêng của một khách hàng không chọn thêm kênh, khu vực, loại điểm bán.");
        foreach (var (key, table, label) in new[] { (input.ChannelId, "stat_codes", "Kênh"), (input.AreaId, "dms_areas", "Khu vực"), (input.OutletTypeId, "dms_outlet_types", "Loại điểm bán") })
            if (key is int kid && !await conn.ExecuteScalarAsync<bool>($"select exists(select 1 from {table} where id = @kid and company_id = @companyId)", new { kid, companyId }, tx))
                throw new ErpException($"{label} không thuộc đơn vị.");

        var args = new
        {
            companyId, code, name, side, partnerId = input.PartnerId, currency, from = input.ValidFrom?.Date, to = input.ValidTo?.Date,
            note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), active = input.IsActive ?? true, id,
            channelId = input.ChannelId, areaId = input.AreaId, typeId = input.OutletTypeId,
        };
        int listId;
        if (id is int existing)
        {
            var n = await conn.ExecuteAsync("""
                update price_lists set code = @code, name = @name, side = @side, partner_id = @partnerId, currency = @currency,
                    valid_from = @from::date, valid_to = @to::date, note = @note, is_active = @active,
                    channel_id = @channelId, area_id = @areaId, outlet_type_id = @typeId
                where id = @id and company_id = @companyId
                """, args, tx);
            if (n == 0) throw new ErpException("Không tìm thấy bảng giá.", 404);
            await conn.ExecuteAsync("delete from price_list_items where price_list_id = @existing", new { existing }, tx);
            listId = existing;
        }
        else
        {
            listId = await conn.ExecuteScalarAsync<int>("""
                insert into price_lists(company_id, code, name, side, partner_id, currency, valid_from, valid_to, note, is_active, channel_id, area_id, outlet_type_id)
                values (@companyId, @code, @name, @side, @partnerId, @currency, @from::date, @to::date, @note, @active, @channelId, @areaId, @typeId)
                returning id
                """, args, tx);
        }
        foreach (var x in items)
            await conn.ExecuteAsync("""
                insert into price_list_items(price_list_id, item_id, min_qty, price, discount_rate)
                values (@listId, @ItemId, @minQty, @Price, @disc)
                """, new { listId, x.ItemId, minQty = x.MinQty ?? 0, x.Price, disc = x.DiscountRate ?? 0 }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "price_list", listId, $"{code} ({items.Count} dòng)");
        await tx.CommitAsync();
        return listId;
    }
}
