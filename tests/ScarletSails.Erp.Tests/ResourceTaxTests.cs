using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class ResourceTaxTests
{
    private static ResourceTaxRules.LineInput L(decimal qty, decimal price, decimal rate, decimal? tax = null, string? account = null, string? resource = "Đá xây dựng")
        => new(resource, "m3", qty, price, rate, tax, account, null);

    [Fact]
    public void Tax_is_quantity_times_price_times_rate()
    {
        var lines = ResourceTaxRules.Compute([L(1_250.5m, 180_000, 7), L(300, 12_500, 1, account: "6427", resource: "Nước thiên nhiên"), L(10, 100_000, 5, tax: 49_999)]);
        Assert.Equal(15_756_300, lines[0].Tax);           // 1.250,5 × 180.000 × 7%
        Assert.Equal("6278", lines[0].Account);           // mặc định chi phí bằng tiền khác
        Assert.Equal(37_500, lines[1].Tax);
        Assert.Equal("6427", lines[1].Account);
        Assert.Equal(49_999, lines[2].Tax);               // ghi tay theo tờ khai
        Assert.Equal([1, 2, 3], lines.Select(l => l.LineNo));
    }

    [Fact]
    public void Invalid_lines_are_rejected()
    {
        Assert.Contains("Chưa nhập", Assert.Throws<ErpException>(() => ResourceTaxRules.Compute([])).Message);
        Assert.Contains("loại tài nguyên", Assert.Throws<ErpException>(() => ResourceTaxRules.Compute([L(1, 1, 1, resource: " ")])).Message);
        Assert.Contains("sản lượng", Assert.Throws<ErpException>(() => ResourceTaxRules.Compute([L(0, 1, 1)])).Message);
        Assert.Contains("thuế suất", Assert.Throws<ErpException>(() => ResourceTaxRules.Compute([L(1, 1, 101)])).Message);
        Assert.Contains("TK chi phí", Assert.Throws<ErpException>(() => ResourceTaxRules.Compute([L(1, 1, 1, account: "3336")])).Message);
        Assert.Equal(new DateTime(2026, 4, 20), ResourceTaxRules.Due(new DateTime(2026, 3, 1)));
    }

    [Fact]
    public void Calendar_drops_business_licence_fee_from_2026_and_adds_monthly_returns()
    {
        Assert.Contains(TaxExtraEndpoints.Calendar(2025, false), x => x.Kind == "fee");
        Assert.DoesNotContain(TaxExtraEndpoints.Calendar(2026, false), x => x.Kind == "fee");
        var cal = TaxExtraEndpoints.Calendar(2026, true, null, ["thuế tài nguyên"]);
        var res = cal.Where(x => x.Kind == "other").ToList();
        Assert.Equal(12, res.Count);
        Assert.Contains(res, x => x.Due == new DateTime(2026, 4, 20) && x.Title == "Tờ khai, nộp thuế tài nguyên tháng 03/2026");
        // Theo năm của ngày hạn: hạn 20/01/2026 của kỳ tháng 12/2025 thuộc lịch 2026; kỳ tháng 12/2026 hạn 20/01/2027 thuộc lịch 2027.
        Assert.Contains(res, x => x.Due == new DateTime(2026, 1, 20) && x.Title.EndsWith("tháng 12/2025"));
        Assert.DoesNotContain(res, x => x.Title.EndsWith("tháng 12/2026"));
        Assert.Contains(TaxExtraEndpoints.Calendar(2027, true, null, ["thuế tài nguyên"]), x => x.Due == new DateTime(2027, 1, 20) && x.Title.EndsWith("tháng 12/2026"));
        Assert.All(TaxExtraEndpoints.Calendar(2026, true), x => Assert.Equal(2026, x.Due.Year));
    }
}
