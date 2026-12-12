using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Hợp đồng dịch vụ / bảo trì (146): các kỳ bảo trì định kỳ.</summary>
public class ServiceContractTests
{
    [Fact]
    public void Visits_every_interval_until_end()
    {
        var v = ServiceContractRules.Visits(new DateTime(2026, 4, 1), new DateTime(2027, 3, 31), 3);
        Assert.Equal([new DateTime(2026, 7, 1), new DateTime(2026, 10, 1), new DateTime(2027, 1, 1)], v);
        Assert.Equal(4, ServiceContractRules.Visits(new DateTime(2026, 4, 1), new DateTime(2027, 4, 1), 3).Count);   // kỳ đúng ngày hết hạn vẫn tính
        Assert.Empty(ServiceContractRules.Visits(new DateTime(2026, 4, 1), new DateTime(2027, 3, 31), 0));
        Assert.Equal(new DateTime(2026, 2, 28), ServiceContractRules.Visits(new DateTime(2026, 1, 31), new DateTime(2026, 12, 31), 1)[0]);
    }

    [Theory]
    [InlineData("2026-01-01", "2026-12-31", 12)]
    [InlineData("2026-01-15", "2027-01-14", 12)]   // tròn năm không theo tháng dương lịch
    [InlineData("2026-01-01", "2026-06-15", 6)]    // lẻ ngày làm tròn lên
    [InlineData("2026-01-31", "2026-02-27", 1)]
    [InlineData("2026-03-10", "2026-03-10", 1)]
    [InlineData("2026-03-20", "2026-04-05", 1)]
    [InlineData("2026-03-20", "2026-04-25", 2)]
    public void Fee_months_cover_contract_term(string start, string end, int months)
        => Assert.Equal(months, ServiceContractRules.FeeMonths(DateTime.Parse(start), DateTime.Parse(end)));

    [Fact]
    public void Deferred_code_is_prefixed_and_fits()
    {
        Assert.Equal("DV-HD01", ServiceContractRules.DeferredCode(" HD01 "));
        Assert.Equal(30, ServiceContractRules.DeferredCode(new string('X', 30)).Length);
    }
}
