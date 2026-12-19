using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Chọn chương trình khuyến mại áp cho một khách hàng vào một ngày — dùng chung cho Áp khuyến mại ở chứng từ văn phòng và tính đơn trên điện thoại (312):
/// đang áp dụng, trong thời gian chương trình, đúng nhóm khách; kênh / khu vực (gồm khu vực con) / loại điểm bán (nếu khai) theo điểm bán của khách
/// (kênh = kênh của điểm bán, không có thì mã thống kê của khu vực); hàng tặng không phải mặt hàng không được khuyến mại; ngân sách còn lại.
/// </summary>
public static class PromotionStore
{
    /// <summary>
    /// Nhóm khách, loại điểm bán, khu vực, kênh của khách <c>@partnerId</c> (<c>ctx</c>, một dòng — khách chưa là điểm bán thì các ô trống)
    /// và khu vực tổ tiên của khu vực điểm bán (<c>anc</c>). Kênh = kênh của điểm bán, không có thì mã thống kê của khu vực.
    /// </summary>
    internal const string TargetCte = """
        with recursive ctx as (
            select p.group_id, o.outlet_type_id, o.area_id, coalesce(o.channel_id, a.stat_code_id) as channel_id
            from partners p left join dms_outlets o on o.partner_id = p.id left join dms_areas a on a.id = o.area_id
            where p.id = @partnerId and p.company_id = @companyId
        ), anc as (
            select a.id, a.parent_id from dms_areas a join ctx on a.id = ctx.area_id
            union select d.id, d.parent_id from dms_areas d join anc on d.id = anc.parent_id
        )
        """;

    /// <summary>Điều kiện kênh / loại điểm bán / khu vực (gồm khu vực con) của bản ghi <paramref name="a"/> khớp khách (cần <see cref="TargetCte"/> và <c>left join ctx on true</c>).</summary>
    internal static string TargetMatch(string a) => $"""
        ({a}.channel_id is null or {a}.channel_id = ctx.channel_id)
        and ({a}.outlet_type_id is null or {a}.outlet_type_id = ctx.outlet_type_id)
        and ({a}.area_id is null or {a}.area_id in (select id from anc))
        """;

    /// <summary>Số điều kiện đối tượng đã khai của bản ghi <paramref name="a"/> (độ cụ thể, bảng giá theo đối tượng).</summary>
    internal static string TargetSpec(string a) =>
        $"((case when {a}.channel_id is null then 0 else 1 end) + (case when {a}.outlet_type_id is null then 0 else 1 end) + (case when {a}.area_id is null then 0 else 1 end))";

    /// <summary>
    /// Tiền giảm (VND) và số hàng tặng đã dùng của chương trình <c>pr</c>: dòng đơn đặt hàng bán chưa huỷ + dòng hoá đơn bán không lập từ đơn
    /// + phần dòng hoá đơn lập từ đơn ưu đãi nhiều hơn dòng đơn (đơn không có khuyến mại, sửa tăng trên hoá đơn, đơn đã huỷ) + dòng đơn thứ cấp của
    /// nhà phân phối chưa huỷ (314). Dòng giá 0 là hàng tặng. <paramref name="exclude"/>: bỏ phần của chứng từ đang sửa (@exOrder, @exVoucher, @exOrderLines).
    /// </summary>
    internal static string UsedAmount(bool exclude) => $"""
        (coalesce((select sum(round(coalesce(ol.discount_amount, 0) * coalesce(o.exchange_rate, 1))) from order_lines ol join orders o on o.id = ol.order_id
                   where ol.promotion_id = pr.id and o.kind = 'SO' and o.status <> 'cancelled' and ol.unit_price > 0{(exclude ? ExOrder : "")}), 0)
         + coalesce((select sum(round(coalesce(t.discount_amount, 0) * v.exchange_rate)) from trade_lines t join vouchers v on v.id = t.voucher_id
                     where t.promotion_id = pr.id and v.voucher_type = 'HD' and t.order_line_id is null and t.unit_price > 0{(exclude ? ExVoucher : "")}), 0)
         + coalesce((select sum(round(x.excess * x.rate)) from (
                         select sum(coalesce(t.discount_amount, 0)) - max(case when o.status <> 'cancelled' and ol.promotion_id = pr.id and ol.unit_price > 0
                                                                              then coalesce(ol.discount_amount, 0) else 0 end) as excess,
                                max(coalesce(o.exchange_rate, 1)) as rate, count(*) * max(case when o.currency = 'VND' then 1 else 0.01 end) as rounding
                         from trade_lines t join vouchers v on v.id = t.voucher_id join order_lines ol on ol.id = t.order_line_id join orders o on o.id = ol.order_id
                         where t.promotion_id = pr.id and v.voucher_type = 'HD' and t.unit_price > 0{(exclude ? ExOrder + ExVoucher : "")}
                         group by ol.id) x
                     where x.excess > x.rounding), 0)
         + coalesce((select sum(nl.discount) from dms_npp_order_lines nl join dms_npp_orders n on n.id = nl.order_id
                     where nl.promotion_id = pr.id and n.status <> 'cancelled' and not nl.gift), 0))
        """;

    internal static string UsedGift(bool exclude) => $"""
        (coalesce((select sum(ol.quantity) from order_lines ol join orders o on o.id = ol.order_id
                   where ol.promotion_id = pr.id and o.kind = 'SO' and o.status <> 'cancelled' and ol.unit_price = 0{(exclude ? ExOrder : "")}), 0)
         + coalesce((select sum(t.quantity) from trade_lines t join vouchers v on v.id = t.voucher_id
                     where t.promotion_id = pr.id and v.voucher_type = 'HD' and t.order_line_id is null and t.unit_price = 0{(exclude ? ExVoucher : "")}), 0)
         + coalesce((select sum(greatest(x.excess, 0)) from (
                         select sum(t.quantity) - max(case when o.status <> 'cancelled' and ol.promotion_id = pr.id and ol.unit_price = 0 then ol.quantity else 0 end) as excess
                         from trade_lines t join vouchers v on v.id = t.voucher_id join order_lines ol on ol.id = t.order_line_id join orders o on o.id = ol.order_id
                         where t.promotion_id = pr.id and v.voucher_type = 'HD' and t.unit_price = 0{(exclude ? ExOrder + ExVoucher : "")}
                         group by ol.id) x), 0)
         + coalesce((select sum(nl.quantity) from dms_npp_order_lines nl join dms_npp_orders n on n.id = nl.order_id
                     where nl.promotion_id = pr.id and n.status <> 'cancelled' and nl.gift), 0))
        """;

    private const string ExOrder = " and o.id <> coalesce(@exOrder, 0) and not ol.id = any(@exOrderLines)";
    private const string ExVoucher = " and v.id <> coalesce(@exVoucher, 0)";

    /// <summary>
    /// Chương trình áp được; <paramref name="lockBudget"/>: khoá các chương trình có ngân sách (lập đơn trong giao dịch — hai đơn cùng lúc không vượt ngân sách).
    /// <paramref name="exOrder"/> / <paramref name="exVoucher"/> / <paramref name="exOrderLines"/>: đơn / hoá đơn đang sửa,
    /// dòng đơn mà hoá đơn đang lập lấy hàng — phần của chính nó không tính vào số đã dùng (áp lại tính từ đầu).
    /// </summary>
    public static async Task<List<PromotionRules.Promo>> CandidatesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int? partnerId, DateTime date, bool lockBudget = false,
        int? exOrder = null, long? exVoucher = null, long[]? exOrderLines = null)
    {
        if (lockBudget)
            await conn.ExecuteAsync("""
                select id from promotions where company_id = @companyId and is_active and @d::date between valid_from and valid_to
                  and (budget_amount is not null or budget_gift_qty is not null) order by id for update
                """, new { companyId, d = date.Date }, tx);
        return (await conn.QueryAsync<PromotionRules.Promo>($"""
            {TargetCte}
            select pr.id as "Id", pr.code as "Code", pr.name as "Name", pr.kind as "Kind", pr.item_id as "ItemId", pr.item_group_id as "ItemGroupId", pr.min_qty as "MinQty",
                   pr.min_amount as "MinAmount", pr.discount_rate as "DiscountRate", pr.discount_amount as "DiscountAmount", pr.gift_item_id as "GiftItemId",
                   pr.gift_qty as "GiftQty", pr.per_qty as "PerQty",
                   case when pr.budget_amount is null then null else pr.budget_amount - {UsedAmount(true)} end as "BudgetLeft",
                   case when pr.budget_gift_qty is null then null else pr.budget_gift_qty - {UsedGift(true)} end as "GiftLeft"
            from promotions pr left join ctx on true left join items gi on gi.id = pr.gift_item_id
            where pr.company_id = @companyId and pr.is_active and @d::date between pr.valid_from and pr.valid_to
              and (pr.partner_group_id is null or pr.partner_group_id = ctx.group_id)
              and {TargetMatch("pr")}
              and not coalesce(gi.no_promotion, false)
            """, new { companyId, partnerId, d = date.Date, exOrder, exVoucher, exOrderLines = exOrderLines ?? [] }, tx)).ToList();
    }

    /// <summary>Mặt hàng không được khuyến mại trong danh sách.</summary>
    public static async Task<HashSet<int>> NoPromotionItemsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, IEnumerable<int> itemIds)
        => (await conn.QueryAsync<int>("select id from items where company_id = @companyId and id = any(@ids) and no_promotion",
            new { companyId, ids = itemIds.Distinct().ToArray() }, tx)).ToHashSet();

    public static object Json(PromotionRules.Applied a) => new { promotion_id = a.PromotionId, code = a.Code, name = a.Name, kind = a.Kind, value = a.Value, gift_qty = a.GiftQty };
}
