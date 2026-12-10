using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.LotExpiryRules;

namespace ScarletSails.Erp.Tests;

public class LotExpiryTests
{
    [Fact]
    public void Fifo_remaining_takes_latest_receipts_first()
    {
        // Nhập A1 10 (01/11), B1 10 (05/11), C1 5 (10/11); còn tồn 12 → C1 5 + B1 7, A1 đã xuất hết.
        Layer[] r = [new(1, null, "A1", new DateTime(2026, 11, 1), new DateTime(2026, 12, 5), 10, 1_000), new(2, null, "B1", new DateTime(2026, 11, 5), null, 10, 1_100),
                     new(3, null, "C1", new DateTime(2026, 11, 10), new DateTime(2026, 12, 25), 5, 600)];
        var x = FifoRemaining(r, 12);
        Assert.Equal([("C1", 5m, 600m), ("B1", 7m, 770m)], x.Select(t => (t.Layer.Lot, t.Remaining, t.Value)));
        Assert.Empty(FifoRemaining(r, 0));
        Assert.Equal(25, FifoRemaining(r, 40).Sum(t => t.Remaining));   // tồn lớn hơn tổng nhập (tồn đầu kỳ không theo lô) → hết các lần nhập
    }
}
