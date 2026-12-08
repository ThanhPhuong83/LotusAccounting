using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Kiểm soát hạn mức nợ: vượt hạn mức, nợ quá hạn, chế độ tắt / cảnh báo / chặn.</summary>
public class CreditControlTests
{
    private static readonly CreditPolicy Block = new("block", true, 0);

    [Fact]
    public void Over_limit_is_blocked_in_block_mode()
    {
        var r = CreditControl.Evaluate(Block, new(100_000_000, 80_000_000, 30_000_000, 0, 0));
        Assert.True(r.OverLimit);
        Assert.Equal(10_000_000, r.OverBy);
        Assert.True(r.Blocked);
        Assert.Contains("10.000.000", r.Messages[0]);
    }

    [Fact]
    public void Warn_mode_reports_but_never_blocks()
    {
        var r = CreditControl.Evaluate(Block with { Mode = "warn" }, new(100, 90, 50, 10, 5));
        Assert.True(r.OverLimit && r.Overdue);
        Assert.False(r.Blocked);
        Assert.Equal(2, r.Messages.Count);
    }

    [Fact]
    public void Off_mode_and_no_limit()
    {
        Assert.False(CreditControl.Evaluate(Block with { Mode = "off" }, new(100, 500, 50, 10, 30)).HasIssue);
        var noLimit = CreditControl.Evaluate(Block, new(null, 500_000_000, 50, 0, 0));
        Assert.False(noLimit.OverLimit);
        Assert.False(noLimit.Blocked);
        Assert.False(CreditControl.Evaluate(Block, new(0, 500, 50, 0, 0)).OverLimit);
    }

    [Fact]
    public void Overdue_respects_grace_days_and_switch()
    {
        Assert.False(CreditControl.Evaluate(Block with { GraceDays = 10 }, new(null, 50, 10, 50, 10)).Overdue);
        Assert.True(CreditControl.Evaluate(Block with { GraceDays = 10 }, new(null, 50, 10, 50, 11)).Blocked);
        var noBlockOverdue = CreditControl.Evaluate(Block with { BlockOverdue = false }, new(null, 50, 10, 50, 40));
        Assert.True(noBlockOverdue.Overdue);
        Assert.False(noBlockOverdue.Blocked);
    }

    [Fact]
    public void Nothing_added_is_never_blocked()
    {
        var r = CreditControl.Evaluate(Block, new(100, 150, 0, 20, 30));
        Assert.True(r.OverLimit);   // đã vượt sẵn: vẫn báo, nhưng chứng từ không tăng nợ thì không chặn
        Assert.False(r.Blocked);
        Assert.True(r.Overdue);
    }
    [Fact]
    public void Open_sales_orders_count_towards_the_limit()
    {
        var r = CreditControl.Evaluate(Block, new(100_000_000, 50_000_000, 30_000_000, 0, 0, OpenOrders: 30_000_000));
        Assert.True(r.OverLimit && r.Blocked);
        Assert.Equal(10_000_000, r.OverBy);
        Assert.Contains("đơn bán đang mở 30.000.000", r.Messages[0]);
        Assert.False(CreditControl.Evaluate(Block, new(100_000_000, 50_000_000, 30_000_000, 0, 0)).OverLimit);
    }

    [Fact]
    public void Group_limit_is_named_in_the_message()
    {
        var s = new CreditState(10_000_000, 9_000_000, 2_000_000, 0, 0, 0, "Đại lý cấp 2");
        Assert.Equal(11_000_000, s.After);
        Assert.EndsWith("hạn mức 10.000.000 (theo nhóm Đại lý cấp 2).", CreditControl.Evaluate(Block, s).Messages[0]);
    }
    [Fact]
    public void Editing_an_order_down_is_not_blocked_even_when_still_over()
    {
        // Đơn sửa từ 85 xuống 80: vẫn vượt (dư 30 + đơn này 80 > 100) nhưng không làm tăng nợ → không chặn.
        var down = CreditControl.Evaluate(Block, new(100, 30, 80, 0, 0, Increase: -5));
        Assert.True(down.OverLimit);
        Assert.False(down.Blocked);
        Assert.True(CreditControl.Evaluate(Block, new(100, 30, 90, 0, 0, Increase: 5)).Blocked);
    }
    [Fact]
    public void Group_limit_blocks_when_all_members_together_exceed_it()
    {
        // Khách còn trong hạn mức riêng (50 + 20 ≤ 100) nhưng cả nhóm 480 + 20 > 490 → chặn.
        var s = new CreditState(100, 50, 20, 0, 0, GroupName: "Chuỗi ABC", GroupLimit: 490, GroupExposure: 480);
        var r = CreditControl.Evaluate(Block, s);
        Assert.True(r.OverLimit && r.GroupOver && r.Blocked);
        Assert.Equal(10, r.OverBy);
        Assert.Single(r.Messages);
        Assert.StartsWith("Vượt hạn mức chung nhóm Chuỗi ABC 10", r.Messages[0]);
        Assert.False(CreditControl.Evaluate(Block, s with { GroupExposure = 470 }).OverLimit);
        Assert.False(CreditControl.Evaluate(Block, s with { GroupLimit = null }).GroupOver);
    }
}
