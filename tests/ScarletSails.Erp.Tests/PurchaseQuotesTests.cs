using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>So sánh báo giá nhà cung cấp theo đề nghị mua hàng (142).</summary>
public class PurchaseQuotesTests
{
    private static readonly DateTime Day = new(2026, 3, 10);

    private static QuoteOffer O(int quote, decimal qty, decimal amount, decimal disc = 0, decimal rate = 1, DateTime? valid = null,
        DateTime? delivery = null, string status = "open", DateTime? date = null)
        => new(quote, quote * 10, 1, qty, amount, disc, rate, date ?? new DateTime(2026, 3, 1), valid, delivery, status);

    [Fact]
    public void Net_price_is_after_discount_in_vnd_per_base_unit()
    {
        Assert.Equal(18_000m, PurchaseQuotes.NetUnitPriceVnd(O(1, 50, 1_000_000, disc: 100_000)));
        Assert.Equal(9_000m, PurchaseQuotes.NetUnitPriceVnd(O(2, 100, 36, rate: 25_000)));
        Assert.Equal(0m, PurchaseQuotes.NetUnitPriceVnd(O(3, 0, 100)));
    }

    [Fact]
    public void Best_skips_expired_cancelled_and_converted_quotes()
    {
        var offers = new[]
        {
            O(1, 100, 950_000),
            O(2, 100, 800_000, valid: new DateTime(2026, 3, 1)),     // hết hạn
            O(3, 100, 700_000, status: "cancelled"),
            O(4, 100, 600_000, status: "done"),                       // đã lập đơn mua
            O(5, 100, 36, rate: 25_000, valid: Day),                  // còn hiệu lực đúng ngày xét
        };
        Assert.Equal(5, PurchaseQuotes.Best(offers, Day)!.QuoteId);
        Assert.Null(PurchaseQuotes.Best(offers.Take(4).Skip(1), Day));
    }

    [Fact]
    public void Tie_prefers_earlier_delivery_then_earlier_quote()
    {
        var a = O(1, 10, 100_000, delivery: new DateTime(2026, 3, 20));
        var b = O(2, 10, 100_000, delivery: new DateTime(2026, 3, 15));
        var c = O(3, 10, 100_000);
        Assert.Equal(2, PurchaseQuotes.Best([a, b, c], Day)!.QuoteId);
        Assert.Equal(1, PurchaseQuotes.Best([O(4, 10, 100_000, date: new DateTime(2026, 3, 5)), O(1, 10, 100_000)], Day)!.QuoteId);
    }

    [Fact]
    public void Discount_amount_prorated_by_quantity()
    {
        Assert.Equal(33_333m, PurchaseQuotes.ProrateDiscount(100_000, 3, 1, 0));
        Assert.Equal(100_000m, PurchaseQuotes.ProrateDiscount(100_000, 3, 3, 0));
        Assert.Equal(133_333m, PurchaseQuotes.ProrateDiscount(100_000, 3, 4, 0));
        Assert.Equal(0.33m, PurchaseQuotes.ProrateDiscount(1, 3, 1, 2));
        Assert.Equal(0m, PurchaseQuotes.ProrateDiscount(0, 3, 1, 0));
    }
}
