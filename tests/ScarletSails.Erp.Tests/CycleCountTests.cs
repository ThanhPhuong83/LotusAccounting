using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.CycleCount;

namespace ScarletSails.Erp.Tests;

/// <summary>Kiểm kê luân phiên (169): phân loại ABC, khoảng cách / ngày đến hạn đếm, dung sai, kiểm tra chính sách.</summary>
public class CycleCountTests
{
    [Fact]
    public void Classify_uses_cumulative_share_before_item()
    {
        // 600 / 250 / 100 / 50 / 0: luỹ kế trước 0% (A), 60% (A), 85% (B), 95% (C), không xuất (C).
        var r = Classify([(1, 600), (2, 250), (3, 100), (4, 50), (5, 0)], 80, 95).ToDictionary(x => x.ItemId);
        Assert.Equal(["A", "A", "B", "C", "C"], new[] { 1, 2, 3, 4, 5 }.Select(i => r[i].Class));
        Assert.Equal(60m, r[1].Share);
        Assert.Equal(85m, r[2].CumShare);
        Assert.Equal(1, r[1].Rank);
        Assert.Equal(5, r[5].Rank);
    }

    [Fact]
    public void Classify_single_dominant_item_is_A_and_rest_by_threshold()
    {
        // Một mặt hàng chiếm 99%: vẫn A; mặt hàng thứ hai luỹ kế trước 99% ≥ 95% → C.
        var r = Classify([(1, 990), (2, 10)], 80, 95);
        Assert.Equal("A", r[0].Class);
        Assert.Equal("C", r[1].Class);
    }

    [Fact]
    public void Classify_all_zero_gives_C()
        => Assert.All(Classify([(1, 0), (2, 0)], 80, 95), x => Assert.Equal("C", x.Class));

    [Fact]
    public void Interval_days_round_up()
    {
        Assert.Equal(31, IntervalDays(12));
        Assert.Equal(92, IntervalDays(4));
        Assert.Equal(365, IntervalDays(1));
        Assert.Throws<ErpException>(() => IntervalDays(0));
    }

    [Fact]
    public void Next_due_after_last_count_or_spread_from_start()
    {
        var start = new DateTime(2026, 1, 1);
        Assert.Equal(new DateTime(2026, 4, 3), NextDue(new DateTime(2026, 3, 3), 31, start, 0, 1));
        // 4 mặt hàng chưa đếm, khoảng 92 ngày → ngày 0, 23, 46, 69.
        Assert.Equal([0, 23, 46, 69], Enumerable.Range(0, 4).Select(k => (NextDue(null, 92, start, k, 4) - start).Days));
    }

    [Fact]
    public void Tolerance_percent_and_value()
    {
        Assert.False(OverTolerance(100, 100, 10, 0, 0));
        Assert.True(OverTolerance(100, 99, 10, 0, 0));          // A dung sai 0%
        Assert.False(OverTolerance(100, 98, 10, 2, 0));         // đúng 2%
        Assert.True(OverTolerance(100, 97, 10, 2, 0));
        Assert.True(OverTolerance(100, 99, 1_000_000, 5, 500_000)); // 1% nhưng giá trị chênh 1 tr > 500 nghìn
        Assert.True(OverTolerance(0, 1, 10, 50, 0));            // sổ 0 mà có hàng
    }

    [Fact]
    public void Policy_validation()
    {
        Policy.Default.Validate();
        Assert.Throws<ErpException>(() => (Policy.Default with { BPct = 70 }).Validate());
        Assert.Throws<ErpException>(() => (Policy.Default with { CountsB = 24 }).Validate());
        Assert.Throws<ErpException>(() => (Policy.Default with { Basis = "x" }).Validate());
        Assert.Throws<ErpException>(() => (Policy.Default with { TolB = -1 }).Validate());
        Assert.Equal(2m, Policy.Default.Tolerance("B"));
        Assert.Equal(365, Policy.Default.IntervalDays("C"));
    }
}
