using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PromoLineInput(int ItemId, decimal Quantity, decimal UnitPrice);
/// <param name="Currency">Loại tiền chứng từ (trống = VND); ngoại tệ: đơn giá theo nguyên tệ × Rate để xét điều kiện / giảm tiền (VND), số giảm đổi lại nguyên tệ.</param>
/// <param name="OrderId">Đơn / báo giá đang sửa; <paramref name="VoucherId"/>: hoá đơn đang sửa — phần đã dùng ngân sách của chính chứng từ không tính (312).</param>
public sealed record PromoApplyInput(int? PartnerId, DateTime Date, List<PromoLineInput>? Lines, string? Currency = null, decimal? Rate = null, int? OrderId = null, long? VoucherId = null,
    long[]? OrderLineIds = null);

/// <summary>Chương trình khuyến mại (C6): danh mục, áp vào hoá đơn bán (gợi ý chiết khấu / hàng tặng), báo cáo doanh số theo chương trình.</summary>
public static class PromotionEndpoints
{
    internal static readonly CrudSpec Spec = new("/promotions", "promotions", "chương trình khuyến mại",
        [
            new("code", "Mã chương trình", Required: true, MaxLength: 30),
            new("name", "Tên chương trình", Required: true, MaxLength: 200),
            new("valid_from", "Từ ngày", FieldType.Date, Required: true),
            new("valid_to", "Đến ngày", FieldType.Date, Required: true),
            new("partner_group_id", "Nhóm khách", FieldType.Int),
            new("item_id", "Mặt hàng mua", FieldType.Int),
            new("item_group_id", "Nhóm hàng mua", FieldType.Int),
            new("min_qty", "Số lượng mua tối thiểu", FieldType.Decimal),
            new("min_amount", "Tiền hàng tối thiểu", FieldType.Decimal),
            new("kind", "Loại ưu đãi", Required: true, MaxLength: 10),
            new("discount_rate", "Chiết khấu (%)", FieldType.Decimal),
            new("discount_amount", "Số tiền giảm", FieldType.Decimal),
            new("gift_item_id", "Hàng tặng", FieldType.Int),
            new("gift_qty", "Số lượng tặng", FieldType.Decimal),
            new("per_qty", "Mua mỗi (số lượng)", FieldType.Decimal),
            new("channel_id", "Kênh (mã thống kê)", FieldType.Int),
            new("area_id", "Khu vực bán hàng", FieldType.Int),
            new("outlet_type_id", "Loại điểm bán", FieldType.Int),
            new("budget_amount", "Ngân sách tiền giảm", FieldType.Decimal),
            new("budget_gift_qty", "Ngân sách hàng tặng", FieldType.Decimal),
            new("notice_no", "Số thông báo / đăng ký khuyến mại", MaxLength: 50),
            new("notice_date", "Ngày thông báo / đăng ký", FieldType.Date),
            new("note", "Ghi chú", MaxLength: 1000),
            new("is_active", "Đang áp dụng", FieldType.Bool),
        ],
        $"""
        select p.id, p.code, p.name, p.valid_from, p.valid_to, p.partner_group_id, pg.name as partner_group_name, p.item_id, i.code as item_code,
               p.item_group_id, ig.name as item_group_name, p.min_qty, p.min_amount, p.kind, p.discount_rate, p.discount_amount, p.gift_item_id,
               gi.code as gift_item_code, gi.name as gift_item_name, p.gift_qty, p.per_qty, p.note, p.is_active,
               p.channel_id, sc.code as channel_code, sc.name as channel_name, p.area_id, da.code as area_code, da.name as area_name,
               p.outlet_type_id, ot.name as outlet_type_name, p.budget_amount, p.budget_gift_qty, p.notice_no, p.notice_date,
               case when p.budget_amount is null then null else {PromotionStore.UsedAmount(false).Replace("pr.", "p.")} end as budget_used,
               case when p.budget_gift_qty is null then null else {PromotionStore.UsedGift(false).Replace("pr.", "p.")} end as gift_used
        from promotions p left join partner_groups pg on pg.id = p.partner_group_id left join items i on i.id = p.item_id
        left join item_groups ig on ig.id = p.item_group_id left join items gi on gi.id = p.gift_item_id
        left join stat_codes sc on sc.id = p.channel_id left join dms_areas da on da.id = p.area_id left join dms_outlet_types ot on ot.id = p.outlet_type_id
        where p.company_id = @company_id order by p.valid_from desc, p.code
        """, Validate);

    private static async Task Validate(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        if (v["valid_to"] is DateTime to && v["valid_from"] is DateTime from && to < from) throw new ErpException("Đến ngày phải sau hoặc bằng từ ngày.");
        v["min_qty"] ??= 0m;
        v["min_amount"] ??= 0m;
        if ((decimal)v["min_qty"]! < 0 || (decimal)v["min_amount"]! < 0) throw new ErpException("Điều kiện tối thiểu không được âm.");
        var kind = ((string)v["kind"]!).Trim();
        v["kind"] = kind;
        if (PromotionRules.Problem(kind, v["discount_rate"] as decimal?, v["discount_amount"] as decimal?, v["gift_item_id"] as int?, v["gift_qty"] as decimal?,
                v["per_qty"] as decimal?, v["item_id"] as int?, v["item_group_id"] as int?) is string p)
            throw new ErpException(p);
        // Chỉ giữ thông số của loại ưu đãi đã chọn.
        if (kind != "percent") v["discount_rate"] = null;
        if (kind != "amount") v["discount_amount"] = null;
        if (kind != "gift") { v["gift_item_id"] = null; v["gift_qty"] = null; v["per_qty"] = null; }
        foreach (var (key, table) in new[] { ("partner_group_id", "partner_groups"), ("item_id", "items"), ("item_group_id", "item_groups"), ("gift_item_id", "items"),
                     ("channel_id", "stat_codes"), ("area_id", "dms_areas"), ("outlet_type_id", "dms_outlet_types") })
            if (v[key] is int id && !await conn.ExecuteScalarAsync<bool>($"select exists(select 1 from {table} where id = @id and company_id = @companyId)", new { id, companyId }))
                throw new ErpException("Nhóm khách / mặt hàng / nhóm hàng / kênh / khu vực / loại điểm bán không thuộc đơn vị đang làm việc.");
        // Mặt hàng không được khuyến mại (NĐ 81/2018 Điều 5, sửa bởi NĐ 239/2026): không khai chương trình cho hàng mua / hàng tặng đó.
        foreach (var (key, label) in new[] { ("item_id", "Mặt hàng mua"), ("gift_item_id", "Hàng tặng") })
            if (v[key] is int iid && await conn.ExecuteScalarAsync<string?>("select code from items where id = @iid and no_promotion", new { iid }) is { } nc)
                throw new ErpException($"{label} {nc} được đánh dấu không được khuyến mại (danh mục mặt hàng) — không khai chương trình cho mặt hàng này.");
        // Ngân sách: chiết khấu / giảm tiền theo số tiền giảm (đồng); tặng hàng theo số lượng hàng tặng.
        if (kind == "gift") v["budget_amount"] = null; else v["budget_gift_qty"] = null;
        if (v["budget_amount"] is decimal ba && (ba <= 0 || decimal.Round(ba, 0) != ba)) throw new ErpException("Ngân sách tiền giảm phải lớn hơn 0, không số lẻ (để trống = không giới hạn).");
        if (v["budget_gift_qty"] is decimal bg && (bg <= 0 || decimal.Round(bg, 3) != bg)) throw new ErpException("Ngân sách hàng tặng phải lớn hơn 0, tối đa 3 số lẻ (để trống = không giới hạn).");
        if (v["notice_date"] is DateTime nd && v["valid_from"] is DateTime vf && nd > vf) throw new ErpException("Ngày thông báo / đăng ký khuyến mại không được sau ngày bắt đầu chương trình.");
        if (v["gift_item_id"] is int gid && await conn.ExecuteScalarAsync<string>("select item_type from items where id = @gid", new { gid }) == "service")
            throw new ErpException("Hàng tặng phải là hàng có tồn kho (không phải dịch vụ).");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(g, Spec, Perm.CatView, Perm.CatEdit);

        // Áp khuyến mại cho các dòng hàng của hoá đơn bán (VND): chiết khấu theo dòng + hàng tặng — màn chứng từ điền vào dòng, người dùng vẫn sửa được.
        g.MapPost("/promotions/apply", async (HttpContext ctx, Db db, PromoApplyInput i) =>
        {
            var companyId = ctx.CompanyId();
            var input = (i.Lines ?? []).ToList();
            var currency = string.IsNullOrWhiteSpace(i.Currency) ? "VND" : i.Currency.Trim().ToUpperInvariant();
            var rate = currency == "VND" ? 1m : i.Rate is > 0 ? i.Rate.Value : throw new ErpException("Chưa nhập tỷ giá.");
            await using var conn = await db.OpenAsync();
            var decimals = currency == "VND" ? 0 : await conn.ExecuteScalarAsync<int?>("select decimals from currencies where code = @currency", new { currency })
                ?? throw new ErpException($"Không có loại tiền {currency}.");
            var promos = await PromotionStore.CandidatesAsync(conn, null, companyId, i.PartnerId, i.Date, exOrder: i.OrderId, exVoucher: i.VoucherId, exOrderLines: i.OrderLineIds);
            var ids = input.Select(l => l.ItemId).Distinct().ToArray();
            var groups = (await conn.QueryAsync<(int Id, int? Group, bool No)>("select id, group_id, no_promotion from items where company_id = @companyId and id = any(@ids)",
                new { companyId, ids })).ToDictionary(x => x.Id);
            var r = PromotionRules.Apply(promos,
                input.Select((l, k) => new PromotionRules.Line(k, l.ItemId, groups.GetValueOrDefault(l.ItemId).Group, l.Quantity, l.UnitPrice * rate,
                    groups.GetValueOrDefault(l.ItemId).No)).ToList());
            var giftIds = r.Gifts.Select(x => x.ItemId).Distinct().ToArray();
            var giftItems = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@giftIds)",
                new { giftIds })).ToDictionary(x => x.Id);
            return Results.Ok(new
            {
                discounts = r.Discounts.Select(d => new
                {
                    index = d.Index, promotion_id = d.PromotionId, discount_rate = d.Rate,
                    discount_amount = d.Amount is decimal a ? decimal.Round(a / rate, decimals, MidpointRounding.AwayFromZero) : (decimal?)null,
                }),
                gifts = r.Gifts.Select(x => new
                {
                    promotion_id = x.PromotionId, item_id = x.ItemId, item_code = giftItems.GetValueOrDefault(x.ItemId).Code,
                    item_name = giftItems.GetValueOrDefault(x.ItemId).Name, quantity = x.Quantity,
                }),
                applied = r.Applied.Select(PromotionStore.Json),
                // Chương trình đủ điều kiện nhưng vượt ngân sách còn lại — không áp.
                stopped = r.Stopped.Select(PromotionStore.Json),
                available = promos.Count,
            });
        }).RequirePerm(Perm.VoucherView);

        // Doanh số theo chương trình khuyến mại (hoá đơn bán đã ghi sổ trừ hàng bán trả lại theo dòng gốc không tính). Tiền hàng / chiết khấu
        // của dòng lưu theo nguyên tệ — quy đổi VND theo tỷ giá chứng từ (hoá đơn ngoại tệ).
        g.MapGet("/reports/promotion-sales", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select p.id, p.code, p.name, p.kind, p.valid_from, p.valid_to,
                       count(distinct v.id) as invoices,
                       coalesce(sum(round(t.amount * v.exchange_rate)) filter (where t.unit_price > 0), 0) as goods,
                       coalesce(sum(round(t.discount_amount * v.exchange_rate)) filter (where t.unit_price > 0), 0) as discount,
                       coalesce(sum(t.quantity) filter (where t.unit_price = 0), 0) as gift_qty,
                       coalesce(sum(t.cost_amount) filter (where t.unit_price = 0), 0) as gift_cost
                from promotions p
                -- Chỉ dòng hoá đơn ghi sổ trong kỳ; chương trình có hiệu lực trong kỳ vẫn hiện dù mọi dòng của nó nằm ngoài kỳ.
                left join (trade_lines t join vouchers v on v.id = t.voucher_id and v.voucher_type = 'HD' and v.status = 'posted'
                           and v.posting_date between @from::date and @to::date) on t.promotion_id = p.id
                where p.company_id = @companyId and (v.id is not null or (p.valid_from <= @to::date and p.valid_to >= @from::date))
                group by p.id order by p.valid_from desc, p.code
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date }));
        }).RequirePerm(Perm.ReportView);
    }
}
