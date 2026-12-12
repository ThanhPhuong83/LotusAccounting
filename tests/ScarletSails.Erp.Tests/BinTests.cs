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
