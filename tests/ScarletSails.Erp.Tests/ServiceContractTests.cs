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
}
