using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class RiskyTaxpayersTests
{
    [Theory]
    [InlineData(" 0101 234.567 ", "0101234567")]
    [InlineData("0101234567-001", "0101234567-001")]
    [InlineData("001090012345", "001090012345")]
    public void Normalize_accepts_valid_codes(string raw, string expected) => Assert.Equal(expected, RiskyTaxpayers.Normalize(raw));

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("0101234567-01")]
    [InlineData("ABC1234567")]
    public void Normalize_rejects_bad_codes(string raw) => Assert.Throws<ErpException>(() => RiskyTaxpayers.Normalize(raw));

    [Theory]
    [InlineData(null, "high_risk")]
    [InlineData("Rủi ro cao về thuế", "high_risk")]
    [InlineData("Bỏ địa chỉ kinh doanh", "abandoned")]
    [InlineData("Ngừng hoạt động", "closed")]
    [InlineData("Ngừng sử dụng hoá đơn", "invoice_stopped")]
    [InlineData("invoice_stopped", "invoice_stopped")]
    [InlineData("Khác", "other")]
    public void Kind_parses_vietnamese(string? raw, string expected) => Assert.Equal(expected, RiskyTaxpayers.Kind(raw));

    [Fact]
    public void Matches_parent_code_covers_branches()
    {
        Assert.True(RiskyTaxpayers.Matches("0101234567", "0101234567"));
        Assert.True(RiskyTaxpayers.Matches("0101234567", " 0101234567-002 "));
        Assert.False(RiskyTaxpayers.Matches("0101234567-001", "0101234567"));
        Assert.True(RiskyTaxpayers.Matches("0101234567-001", "0101234567-001"));
        Assert.False(RiskyTaxpayers.Matches("0101234567", "0101234568"));
        Assert.False(RiskyTaxpayers.Matches("0101234567", null));
        Assert.Throws<ErpException>(() => RiskyTaxpayers.Kind("xyz"));
    }

    [Fact]
    public void After_notice_uses_effective_date()
    {
        var e = new RiskyEntry(1, "0101234567", null, "abandoned", new DateTime(2026, 5, 10), null);
        Assert.False(RiskyTaxpayers.AfterNotice(e, new DateTime(2026, 5, 9)));
        Assert.True(RiskyTaxpayers.AfterNotice(e, new DateTime(2026, 5, 10)));
        Assert.True(RiskyTaxpayers.AfterNotice(e with { EffectiveDate = null }, new DateTime(2000, 1, 1)));
        Assert.Equal("Bỏ địa chỉ kinh doanh", e.Label);
    }
}
