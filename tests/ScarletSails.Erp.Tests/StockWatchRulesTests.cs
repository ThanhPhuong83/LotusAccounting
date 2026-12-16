using static ScarletSails.Erp.Api.Domain.StockWatchRules;

namespace ScarletSails.Erp.Tests;

/// <summary>Agent Tồn kho: tốc độ xuất, số ngày đủ dùng, số lượng đặt, mức gấp.</summary>
public class StockWatchRulesTests
{
    [Theory]
    [InlineData(90, 365, 1.0)]        // 90 đơn vị trong 90 ngày
    [InlineData(90, 45, 2.0)]         // mới có số liệu 45 ngày
    [InlineData(90, 20, null)]        // chưa đủ 30 ngày
    [InlineData(0, 365, null)]
    public void Daily_use(int issued, int history, double? expected) => Assert.Equal((decimal?)expected, PerDay(issued, history));

    [Fact]
    public void Days_of_cover()
    {
        Assert.Equal(3, Cover(7, 2));
        Assert.Equal(0, Cover(-5, 2));
        Assert.Null(Cover(7, null));
    }

    [Theory]
    [InlineData(6, 0, 20, 50, 0, 0, 44)]       // bù lên tối đa
    [InlineData(6, 0, 20, 0, 0, 0, 14)]        // không khai tối đa: bù lên tối thiểu
    [InlineData(6, 14, 20, 50, 0, 0, 0)]       // đơn nháp, đề nghị mua đã đủ mức tối thiểu
    [InlineData(6, 10, 20, 50, 0, 0, 34)]
    [InlineData(6, 0, 20, 50, 60, 0, 60)]      // số lượng đặt tối thiểu
    [InlineData(6, 0, 20, 50, 0, 12, 48)]      // bội số đặt
    [InlineData(20, 0, 20, 50, 0, 0, 0)]       // đúng mức tối thiểu: chưa đặt
    [InlineData(-5, 0, 20, 50, 0, 0, 55)]
    public void Order_quantity(int available, int pending, int min, int max, int moq, int multiple, int expected) => Assert.Equal(expected, OrderQty(available, pending, min, max, moq, multiple));

    [Fact]
    public void Urgent_when_out_of_stock_oversold_or_shorter_than_lead_time()
    {
        Assert.Equal("high", Level(0, 5, null, 0));
        Assert.Equal("high", Level(10, -1, null, 0));
        Assert.Equal("high", Level(10, 10, 4, 5));
        Assert.Equal("warn", Level(10, 10, 5, 5));
        Assert.Equal("warn", Level(10, 10, null, 5));
    }

    private static Place P(int id, decimal have, decimal min = 0, decimal max = 0, decimal? free = null) => new(id, have, free ?? have, min, max);

    [Fact]
    public void Transfer_keeps_the_source_minimum_and_tops_up_to_the_maximum()
    {
        var (moves, lack) = Transfers([P(1, 100, 30), P(2, 5, 20, 50)]);
        Assert.Equal([new Move(1, 2, 45)], moves);          // bù lên tối đa 50, kho 1 còn 55
        Assert.Empty(lack);
        (moves, lack) = Transfers([P(1, 40, 30), P(2, 5, 20, 50)]);
        Assert.Equal([new Move(1, 2, 10)], moves);          // kho 1 chỉ thừa 10
        Assert.Equal(5, lack[2]);
    }

    [Fact]
    public void Every_short_warehouse_reaches_its_minimum_before_anyone_is_topped_up()
    {
        var (moves, lack) = Transfers([P(1, 30), P(2, 0, 10, 100), P(3, 10, 20)]);
        Assert.Equal(20, moves.Where(m => m.To == 2).Sum(m => m.Quantity));      // 10 lên tối thiểu, 10 còn thừa bù tiếp
        Assert.Equal(10, moves.Where(m => m.To == 3).Sum(m => m.Quantity));
        Assert.Empty(lack);
    }

    [Fact]
    public void Stock_within_the_source_range_is_only_used_to_reach_a_minimum()
    {
        // Kho 2 vừa được bù lên tối đa 50: không bị lấy lại khi kho 1 còn thừa.
        Assert.Equal([new Move(1, 3, 10)], Transfers([P(1, 55, 30), P(2, 50, 20, 50), P(3, 0, 10)]).Moves);
        // Kho 1 hết thừa: lấy của kho 2 nhưng chỉ đủ lên tối thiểu, không lên tối đa 40.
        Assert.Equal([new Move(2, 3, 10)], Transfers([P(1, 30, 30), P(2, 50, 20, 50), P(3, 0, 10, 40)]).Moves);
    }

    [Fact]
    public void A_warehouse_that_cannot_deliver_its_orders_is_supplied_first()
    {
        // Kho 2 không khai mức nhưng khách đặt quá số có 5; kho 3 dưới tối thiểu 10; kho 1 chỉ thừa 8.
        var (moves, lack) = Transfers([P(1, 8), P(2, -5), P(3, 0, 10)]);
        Assert.Equal([new Move(1, 2, 5), new Move(1, 3, 3)], moves);
        Assert.Equal(7, lack[3]);
    }

    [Fact]
    public void Takes_the_largest_surplus_first_and_never_locked_goods()
    {
        var (moves, lack) = Transfers([P(1, 10), P(2, 60), P(3, 0, 65)]);
        Assert.Equal([new Move(2, 3, 60), new Move(1, 3, 5)], moves);
        Assert.Empty(lack);
        (moves, lack) = Transfers([P(1, 50, free: 0), P(2, 0, 10)]);             // hàng đang khoá, kho bên gia công
        Assert.Empty(moves);
        Assert.Equal(10, lack[2]);
        Assert.Empty(Transfers([P(1, 50), P(2, 10, 10)]).Moves);                  // đúng mức tối thiểu
    }
}
