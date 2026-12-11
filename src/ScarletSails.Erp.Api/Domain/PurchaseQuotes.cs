namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng báo giá của nhà cung cấp cho một dòng đề nghị mua hàng (142). Amount / Discount theo loại tiền báo giá; Quantity theo đơn vị cơ bản.</summary>
public sealed record QuoteOffer(int QuoteId, long QuoteLineId, long RequestLineId, decimal Quantity, decimal Amount, decimal Discount, decimal ExchangeRate,
    DateTime QuoteDate, DateTime? ValidUntil, DateTime? DeliveryDate, string Status);

/// <summary>So sánh báo giá nhà cung cấp theo đề nghị mua hàng (142).</summary>
public static class PurchaseQuotes
{
    /// <summary>Đơn giá sau chiết khấu, quy VND, theo đơn vị cơ bản (chưa thuế GTGT — thuế được khấu trừ, không làm đắt / rẻ).</summary>
    public static decimal NetUnitPriceVnd(QuoteOffer o)
        => o.Quantity <= 0 ? 0 : decimal.Round((o.Amount - o.Discount) * o.ExchangeRate / o.Quantity, 2, MidpointRounding.AwayFromZero);

    /// <summary>Chọn được: báo giá đang mở (chưa lập đơn mua, chưa huỷ), còn hiệu lực tới ngày xét.</summary>
    public static bool Usable(QuoteOffer o, DateTime asOf) => o.Status == "open" && (o.ValidUntil is null || o.ValidUntil.Value.Date >= asOf.Date);

    /// <summary>Báo giá tốt nhất: rẻ nhất (VND / đơn vị cơ bản) trong các báo giá chọn được; bằng giá thì giao sớm hơn, rồi báo giá trước.</summary>
    public static QuoteOffer? Best(IEnumerable<QuoteOffer> offers, DateTime asOf)
        => offers.Where(o => Usable(o, asOf))
            .OrderBy(NetUnitPriceVnd).ThenBy(o => o.DeliveryDate ?? DateTime.MaxValue).ThenBy(o => o.QuoteDate).ThenBy(o => o.QuoteId)
            .FirstOrDefault();

    /// <summary>Chiết khấu bằng tiền của báo giá chia theo số lượng đặt (đặt đúng số báo giá thì nhận đủ, không lệch làm tròn).</summary>
    public static decimal ProrateDiscount(decimal discount, decimal quoteQty, decimal qty, int decimals)
        => discount == 0 || quoteQty <= 0 ? 0 : qty == quoteQty ? discount
            : decimal.Round(discount * qty / quoteQty, decimals, MidpointRounding.AwayFromZero);
}
