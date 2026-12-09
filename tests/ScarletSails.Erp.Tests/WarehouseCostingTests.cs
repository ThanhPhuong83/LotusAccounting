using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Tính giá theo từng kho, trả lại hàng mua theo lớp của dòng nhập gốc.</summary>
public class WarehouseCostingTests
{
    [Fact]
    public void Monthly_average_by_warehouse_follows_transfers()
    {
        // Kho 1: 10 cái × 100. Kho 2: 10 cái × 200, nhận thêm 10 cái chuyển từ kho 1 → (2.000 + 1.000) / 20 = 150.
        var rows = new Dictionary<(int, int), (decimal, decimal)> { [(1, 1)] = (10, 1000), [(1, 2)] = (10, 2000) };
        var avg = TradeRules.MonthlyAverages(rows, [(1, 1, 2, 10m)], new Dictionary<int, decimal> { [1] = 0 });
        Assert.Equal(100m, avg[(1, 1)]);
        Assert.Equal(150m, avg[(1, 2)]);
    }

    [Fact]
    public void Monthly_average_converges_when_goods_move_both_ways()
    {
        // Kho 1: 10 × 100, kho 2: 10 × 300; chuyển 5 cái mỗi chiều → nghiệm a1 = (1000 + 5 a2)/15, a2 = (3000 + 5 a1)/15.
        var rows = new Dictionary<(int, int), (decimal, decimal)> { [(1, 1)] = (10, 1000), [(1, 2)] = (10, 3000) };
        var avg = TradeRules.MonthlyAverages(rows, [(1, 1, 2, 5m), (1, 2, 1, 5m)], new Dictionary<int, decimal>());
        Assert.Equal(150m, Math.Round(avg[(1, 1)], 2));
        Assert.Equal(250m, Math.Round(avg[(1, 2)], 2));
    }

    [Fact]
    public void Return_takes_tail_of_lot_and_queue_keeps_the_rest()
    {
        // Lô 10 cái 1.000 + chi phí về sau 120 khi đã bán 4 (rải cho 6 cái còn lại → 20/cái).
        var lot = TradeRules.LotLayers(10, 1000, [(4m, 120m, 0m)]);
        // Trả lại 2 cái cuối: 2 × (100 + 20) = 240.
        Assert.Equal(240m, TradeRules.TailCost(lot, 0, 2));
        // Trả tiếp 1 cái: 120.
        Assert.Equal(120m, TradeRules.TailCost(lot, 2, 1));
        // Hàng đợi còn 7 cái, giá trị 1.120 − 360 = 760 (4 × 100 + 3 × 120).
        var rest = TradeRules.DropTail(lot, 3);
        Assert.Equal(7m, rest.Sum(x => x.Quantity));
        Assert.Equal(760m, rest.Sum(x => x.Value));
    }

    [Fact]
    public void Late_cost_after_partial_return_spreads_only_over_units_still_in_stock()
    {
        // Lô 10 cái × 100: bán 3 (đầu lô), trả lại nhà cung cấp 2 theo dòng gốc (cuối lô), rồi chi phí về sau 700 → 5 / 10 vào giá vốn (350),
        // phần vào kho 350 rải cho 5 cái còn trong kho (vị trí 3 → 8): mỗi cái + 70.
        var tm = TradeRules.ExpensedPart([[700m]], [5m / 10]);
        Assert.Equal(350m, tm[0][0]);
        var lot = TradeRules.LotLayers(10, 1000, [(3m, 350m, 2m)]);
        Assert.Equal([new CostLayer(3, 300), new CostLayer(5, 850), new CostLayer(2, 200)], lot);
        // Hàng đợi bỏ 2 cái cuối đã trả: còn 8 cái = 300 + 850.
        Assert.Equal(1150m, TradeRules.DropTail(lot, 2).Sum(x => x.Value));
        // Bán tiếp 4 cái sau chi phí: 4 × 170; trả lại thêm 1 cái theo dòng gốc (đã trả 2): cái cuối còn lại 170.
        Assert.Equal(680m, TradeRules.FifoCost(TradeRules.DropTail(lot, 2), 3, 4, 0));
        Assert.Equal(170m, TradeRules.TailCost(lot, 2, 1));
        // Không có phần trả lại: như cũ (rải tới cuối lô).
        Assert.Equal(TradeRules.LotLayers(10, 1000, [(3m, 350m, 0m)]).Sum(x => x.Value), lot.Sum(x => x.Value));
        Assert.Equal(2, TradeRules.LotLayers(10, 1000, [(3m, 350m, 0m)]).Count);
        // Lô đã hết hàng lúc có chi phí (bán 6 + trả 4): chi phí còn sót vào lớp cuối, không mất giá trị.
        var gone = TradeRules.LotLayers(10, 1000, [(6m, 5m, 4m)]);
        Assert.Equal(1005m, gone.Sum(x => x.Value));
        Assert.Equal(10m, gone.Sum(x => x.Quantity));
    }

    [Fact]
    public void Drop_tail_and_tail_cost_add_up_to_lot_value_with_odd_rounding()
    {
        var lot = new List<CostLayer> { new(3, 1000) };
        var rest = TradeRules.DropTail(lot, 1);
        Assert.Equal(1000m, rest.Sum(x => x.Value) + TradeRules.TailCost(lot, 0, 1));
    }
}
