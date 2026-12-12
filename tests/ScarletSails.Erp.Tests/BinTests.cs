using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Vị trí trong kho (148): ô kho × vị trí theo kiểu chuyển động kho, vị trí bút toán kho, kiểm phiếu điều chuyển vị trí.</summary>
public class BinTests
{
    [Fact]
    public void Slots_follow_stock_move()
    {
        Assert.Equal([new BinSlot(1, 5)], BinRules.Slots(StockMove.In, 1, null, 5, null));
        Assert.Equal([new BinSlot(1, null)], BinRules.Slots(StockMove.Out, 1, null, null, null));
        Assert.Equal([new BinSlot(1, 5), new BinSlot(2, 7)], BinRules.Slots(StockMove.Transfer, 1, 2, 5, 7));
        Assert.Empty(BinRules.Slots(StockMove.None, 1, null, 5, null));
        Assert.Empty(BinRules.Slots(StockMove.Out, null, null, 5, null));   // dòng không kho
    }

    [Fact]
    public void Entry_bin_uses_destination_for_transfer_in()
    {
        Assert.Equal(5, BinRules.EntryBin(false, 5, 7));
        Assert.Equal(7, BinRules.EntryBin(true, 5, 7));
        Assert.Null(BinRules.EntryBin(true, 5, null));
    }

    [Fact]
    public void Move_lines_are_validated()
    {
        BinRules.ValidateMove([new BinMoveLine(1, null, 2, 3), new BinMoveLine(1, 2, null, 1.5m), new BinMoveLine(2, 2, 3, 0.001m)]);
        Assert.Throws<ErpException>(() => BinRules.ValidateMove([]));
        Assert.Throws<ErpException>(() => BinRules.ValidateMove([new BinMoveLine(1, 2, 3, 0)]));
        Assert.Throws<ErpException>(() => BinRules.ValidateMove([new BinMoveLine(1, 2, 3, -1)]));
        Assert.Throws<ErpException>(() => BinRules.ValidateMove([new BinMoveLine(1, 2, 3, 1.0001m)]));
        Assert.Throws<ErpException>(() => BinRules.ValidateMove([new BinMoveLine(1, null, null, 1)]));
        Assert.Throws<ErpException>(() => BinRules.ValidateMove([new BinMoveLine(1, 2, 2, 1)]));
        Assert.Throws<ErpException>(() => BinRules.ValidateMove(Enumerable.Range(0, 501).Select(_ => new BinMoveLine(1, null, 2, 1)).ToList()));
    }
}

/// <summary>Kiểm kê theo vị trí (149): để nhầm chỗ → điều chuyển, phần còn lại → thừa / thiếu thật.</summary>
public class BinCountTests
{
    [Fact]
    public void Misplaced_goods_become_moves()
    {
        var r = BinCount.Reconcile([new BinCountDiff(1, -3), new BinCountDiff(2, 3)]);
        Assert.Equal([(1, 2, 3m)], r.Moves.Select(m => (m.From, m.To, m.Quantity)).ToList());
        Assert.Empty(r.Surplus);
        Assert.Empty(r.Shortage);
    }

    [Fact]
    public void Net_difference_goes_to_receipt_or_issue()
    {
        // A1 thiếu 5, A2 thừa 2, chưa xếp thừa 1 → điều chuyển A1→A2 2, A1→(chưa xếp) 1, thiếu thật A1 2.
        var r = BinCount.Reconcile([new BinCountDiff(1, -5), new BinCountDiff(2, 2), new BinCountDiff(null, 1), new BinCountDiff(3, 0)]);
        Assert.Equal([(1, (int?)2, 2m), (1, null, 1m)], r.Moves.Select(m => ((int?)m.From!.Value, m.To, m.Quantity)).ToList());
        Assert.Empty(r.Surplus);
        Assert.Equal([((int?)1, 2m)], r.Shortage);
        r = BinCount.Reconcile([new BinCountDiff(null, -1.5m), new BinCountDiff(2, 4)]);
        Assert.Equal([((int?)null, (int?)2, 1.5m)], r.Moves);
        Assert.Equal([((int?)2, 2.5m)], r.Surplus);
        Assert.Empty(r.Shortage);
    }
}
