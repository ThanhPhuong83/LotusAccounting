using ScarletSails.Erp.Api.Domain;
using static ScarletSails.Erp.Api.Domain.CloseReviewRules;

namespace ScarletSails.Erp.Tests;

/// <summary>Agent Soát sổ, khoá kỳ: biến động so với ba tháng trước.</summary>
public class CloseReviewRulesTests
{
    private static List<Change> Run(decimal current, params decimal[] months) => Changes([new("6427", "Chi phí", months, current)], 10_000_000, 30);

    [Fact]
    public void Big_changes_only()
    {
        Assert.Equal(("up", 20_000_000m, 200), Run(60_000_000, 20_000_000, 20_000_000, 20_000_000) is [var c] ? (c.Kind, c.Average, c.Percent!.Value) : default);
        Assert.Equal("down", Assert.Single(Run(5_000_000, 20_000_000, 20_000_000, 20_000_000)).Kind);
        Assert.Empty(Run(29_000_000, 20_000_000, 20_000_000, 20_000_000));       // chưa đủ 10 triệu
        Assert.Empty(Run(112_000_000, 100_000_000, 100_000_000, 100_000_000));   // đủ tiền, chưa đủ tỷ lệ
    }

    [Fact]
    public void Regular_cost_that_stopped_is_reported_from_a_lower_amount()
    {
        Assert.Equal("missing", Assert.Single(Run(0, 5_000_000, 5_000_000, 5_000_000)).Kind);
        Assert.Empty(Run(0, 1_000_000, 1_000_000, 1_000_000));
        Assert.Empty(Run(0, 5_000_000, 0, 5_000_000));           // không phải tháng nào cũng có
    }

    [Fact]
    public void New_account_and_short_history()
    {
        var c = Assert.Single(Run(15_000_000, 0, 0, 0));
        Assert.Equal(("up", (int?)null), (c.Kind, c.Percent));
        Assert.Empty(Run(60_000_000, 1, 1));                      // chưa đủ ba tháng trước
    }

    [Fact]
    public void Missing_first_then_largest()
        => Assert.Equal(["c", "b", "a"], Changes([new("a", "", [1, 1, 1], 20_000_000), new("b", "", [1, 1, 1], 50_000_000), new("c", "", [9_000_000, 9_000_000, 9_000_000], 0)], 10_000_000, 30).Select(x => x.Account));
}
