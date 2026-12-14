using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class LegalParamsTests
{
    private static readonly DateTime Today = new(2026, 12, 14);

    [Fact]
    public void Catalog_reads_values_from_code()
    {
        Assert.Equal(LegalParams.All.Length, LegalParams.All.Select(p => p.Code).Distinct().Count());
        Assert.All(LegalParams.All, p => Assert.Contains(LegalParams.Areas, a => a.Code == p.Area));
        Assert.Equal(EInvoiceRules.FormatVersion, LegalParams.Find("einvoice.xml_version")!.Value);
        Assert.Equal("0,03%/ngày", LegalParams.Find("tax.late_rate")!.Value);
        Assert.Equal(VatReductionRules.PolicyEnd, LegalParams.Find("vat.reduction")!.ValidUntil);
        Assert.Contains("31/12/2026", LegalParams.Find("vat.reduction")!.Value);
        Assert.Null(LegalParams.Find("khong.co"));
    }

    [Fact]
    public void Issues()
    {
        Assert.Equal(["Chưa soát lần nào"], LegalParams.Issues(Today, null, null, null, null, null));
        Assert.Empty(LegalParams.Issues(Today, Today.AddMonths(6), Today, "active", null, null));
        Assert.Equal(["Quá hạn soát (hạn 13/12/2026)"], LegalParams.Issues(Today, Today.AddDays(-1), Today.AddYears(-1), "active", null, null));
        Assert.Equal(["Sắp đến hạn soát (12/01/2027)"], LegalParams.Issues(Today, Today.AddDays(29), Today, null, null, null));
        Assert.Equal(["Văn bản căn cứ đã bị thay thế"], LegalParams.Issues(Today, Today.AddYears(1), Today, "replaced", Today.AddYears(1), null));
        Assert.Equal(["Văn bản căn cứ đã hết hiệu lực"], LegalParams.Issues(Today, Today.AddYears(1), Today, "expired", null, null));
        Assert.Equal(["Văn bản căn cứ hết hiệu lực từ 14/12/2026"], LegalParams.Issues(Today, Today.AddYears(1), Today, "active", Today.AddDays(-1), null));
        Assert.Equal(["Văn bản căn cứ sắp hết hiệu lực (31/12/2026)"], LegalParams.Issues(Today, Today.AddYears(1), Today, "active", new DateTime(2026, 12, 31), null));
        Assert.Contains("cần cập nhật phiên bản", LegalParams.Issues(Today, Today.AddYears(1), Today, null, null, Today.AddDays(-1)).Single());
        Assert.Contains("theo dõi văn bản gia hạn", LegalParams.Issues(Today, Today.AddYears(1), Today, null, null, Today.AddDays(17)).Single());
        Assert.Equal(new DateTime(2027, 6, 14), LegalParams.NextReview(Today, 6));
    }

    [Theory]
    [InlineData("user.luong_toi_thieu", true)]
    [InlineData("user.a.b_1", true)]
    [InlineData("user.", false)]
    [InlineData("user.Bad", false)]
    [InlineData("user.co dau", false)]
    [InlineData("vat.rates", false)]
    public void User_codes(string code, bool ok)
    {
        if (ok) LegalParams.ValidateUserCode(code);
        else Assert.Throws<ErpException>(() => LegalParams.ValidateUserCode(code));
    }
}
