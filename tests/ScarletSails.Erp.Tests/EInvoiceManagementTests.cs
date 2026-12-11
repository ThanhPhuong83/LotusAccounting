using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Quản lý hoá đơn điện tử: danh mục ký hiệu (130) và các phần nghiệp vụ đi kèm.</summary>
public class EInvoiceManagementTests
{
    [Theory]
    [InlineData("1", "C26TAA", null)]
    [InlineData("2", "K27MBB", null)]
    [InlineData("3", "C26TAA", "Mẫu số")]
    [InlineData("1", "C26XAA", "không đúng dạng")]
    [InlineData("1", "c26taa", "không đúng dạng")]
    [InlineData("1", "C26TA", "không đúng dạng")]
    public void SeriesError_checks_template_and_serial(string template, string serial, string? error)
    {
        var e = EInvoiceRules.SeriesError(template, serial);
        if (error is null) Assert.Null(e);
        else Assert.Contains(error, e);
    }

    [Fact]
    public void SeriesYear_reads_two_digit_year()
    {
        Assert.Equal(2026, EInvoiceRules.SeriesYear("C26TAA"));
        Assert.Equal(2031, EInvoiceRules.SeriesYear("K31TBB"));
    }
}
