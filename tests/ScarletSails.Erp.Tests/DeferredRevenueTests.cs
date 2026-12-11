using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Doanh thu chưa thực hiện phân bổ nhiều kỳ (143).</summary>
public class DeferredRevenueTests
{
    private static readonly DateTime Jan = new(2026, 1, 1);

    [Fact]
    public void Schedule_spreads_evenly_and_last_month_takes_rest()
    {
        var s = DeferredRevenueRules.Schedule(10_000_000, 3, Jan);
        Assert.Equal([3_333_333m, 3_333_334m, 3_333_333m], s.Select(p => p.Amount));
        Assert.Equal(10_000_000m, s[^1].Cumulative);
        Assert.Equal((2026, 3), (s[^1].Year, s[^1].Month));
        Assert.Equal((2027, 1), (DeferredRevenueRules.Schedule(1_200_000, 13, Jan)[^1].Year, DeferredRevenueRules.Schedule(1_200_000, 13, Jan)[^1].Month));
    }

    [Fact]
    public void Due_catches_up_skipped_months_and_never_exceeds_rest()
    {
        Assert.Equal(0m, DeferredRevenueRules.Due(10_000_000, 3, Jan, 0, 0, 2025, 12));           // chưa tới tháng bắt đầu
        Assert.Equal(3_333_333m, DeferredRevenueRules.Due(10_000_000, 3, Jan, 0, 0, 2026, 1));
        Assert.Equal(6_666_667m, DeferredRevenueRules.Due(10_000_000, 3, Jan, 0, 3_333_333, 2026, 3)); // bỏ sót tháng 02 → bù
        Assert.Equal(0m, DeferredRevenueRules.Due(10_000_000, 3, Jan, 0, 10_000_000, 2026, 4));
        Assert.Equal(1_000_000m, DeferredRevenueRules.Due(10_000_000, 3, Jan, 0, 9_000_000, 2026, 9)); // quá lịch: nhận phần còn lại
    }

    [Fact]
    public void Allocated_before_software_counts_toward_first_months()
    {
        var nov = new DateTime(2025, 11, 1);
        Assert.Equal(100_000m, DeferredRevenueRules.Due(1_200_000, 12, nov, 200_000, 0, 2026, 1));
        Assert.Equal(0m, DeferredRevenueRules.Due(1_200_000, 12, nov, 400_000, 0, 2026, 1));         // đã phân bổ trước nhiều hơn lịch
        Assert.Equal(3, DeferredRevenueRules.Elapsed(nov, 2026, 1));
    }

    [Theory]
    [InlineData("3387", "5113", true)]
    [InlineData("33871", "515", true)]
    [InlineData("3387", "711", true)]
    [InlineData("5113", "3387", false)]
    [InlineData("3387", "131", false)]
    public void Accounts_are_checked(string deferred, string revenue, bool ok)
    {
        var ex = Record.Exception(() => DeferredRevenueRules.Validate("A", "B", 1_000, 3, 0, deferred, revenue));
        Assert.Equal(ok, ex is null);
        if (!ok) Assert.IsType<ErpException>(ex);
    }

    [Fact]
    public void Amount_months_and_allocated_before_are_checked()
    {
        Assert.Throws<ErpException>(() => DeferredRevenueRules.Validate("A", "B", 0, 3, 0, "3387", "5113"));
        Assert.Throws<ErpException>(() => DeferredRevenueRules.Validate("A", "B", 1_000.5m, 3, 0, "3387", "5113"));
        Assert.Throws<ErpException>(() => DeferredRevenueRules.Validate("A", "B", 1_000, 0, 0, "3387", "5113"));
        Assert.Throws<ErpException>(() => DeferredRevenueRules.Validate("A", "B", 1_000, 3, 1_001, "3387", "5113"));
        Assert.Throws<ErpException>(() => DeferredRevenueRules.Validate(" ", "B", 1_000, 3, 0, "3387", "5113"));
    }
}
