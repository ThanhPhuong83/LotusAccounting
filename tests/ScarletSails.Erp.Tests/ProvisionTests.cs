using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Mức trích lập dự phòng nợ phải thu khó đòi theo thời gian quá hạn (TT48/2019).</summary>
public class ProvisionTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(179, 0)]
    [InlineData(180, 30)]
    [InlineData(364, 30)]
    [InlineData(365, 50)]
    [InlineData(729, 50)]
    [InlineData(730, 70)]
    [InlineData(1094, 70)]
    [InlineData(1095, 100)]
    public void Rate_by_days_overdue(int days, double rate) => Assert.Equal((decimal)rate, Provision.Rate(days));

    [Fact]
    public void Amount_is_rounded_to_whole_dong()
    {
        Assert.Equal(3_000_000m, Provision.Amount(10_000_000m, 200));
        Assert.Equal(1m, Provision.Amount(3m, 200));   // 0,9 → 1
        Assert.Equal(0m, Provision.Amount(10_000_000m, 30));
        Assert.Equal("1 đến dưới 2 năm", Provision.Band(400));
    }
}
