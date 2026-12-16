using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Agent Dòng tiền: khoản thu tính thận trọng, ngày thiếu tiền, thứ tự trả nhà cung cấp.</summary>
public class CashWatchRulesTests
{
    private static readonly DateTime Today = new(2026, 12, 16);
    private static CashItem I(string kind, int day, decimal amount, int? partner = 1) => new(kind, partner, null, "A", "X", Today.AddDays(day), amount);
    private static (List<CashItem> Items, List<CashItem> Stuck) Expect(Dictionary<int, int>? late, Dictionary<int, (DateTime, decimal)>? promises, params CashItem[] items)
        => CashWatchRules.Expected(items, Today, late ?? [], promises ?? []);

    [Fact]
    public void Overdue_receipts_count_only_when_promised()
    {
        var none = Expect(null, null, I("ar", -10, 80), I("so", -5, 20), I("lend", -1, 5));
        Assert.Empty(none.Items);
        Assert.Equal(105, none.Stuck.Sum(i => i.Amount));
        // Hẹn trả 100: hết khoản 80 cũ nhất, 20 của khoản sau.
        var (items, stuck) = Expect(null, new() { [1] = (Today.AddDays(4), 100) }, I("ar", -3, 50), I("ar", -10, 80), I("ar", -3, 7, 2));
        Assert.Equal([80m, 20m], items.Select(i => i.Amount));
        Assert.All(items, i => Assert.Equal(Today.AddDays(4), i.Date));
        Assert.Equal(37, stuck.Sum(i => i.Amount));
    }

    [Fact]
    public void Receipts_move_by_usual_delay_and_overdue_payments_are_due_today()
    {
        var items = Expect(new() { [1] = 12, [2] = -5 }, null, I("ar", 3, 1), I("ar", 3, 2, 2), I("rin", 3, 3, null), I("ap", -20, 4), I("ap", 3, 5)).Items;
        Assert.Equal([(1m, 15), (2m, 3), (3m, 3), (4m, 0), (5m, 3)], items.Select(i => (i.Amount, (i.Date - Today).Days)).OrderBy(x => x.Amount));
    }

    [Fact]
    public void First_day_below_minimum_and_lowest_day()
    {
        CashItem[] items = [I("ap", 3, 50), I("ar", 5, 60), I("ap", 6, 100), I("rin", 8, 500), I("pay", 40, 9999)];
        Assert.Equal((Today.AddDays(6), Today.AddDays(6), 10m), CashWatchRules.Scan(100, items, Today, 30, 20));
        Assert.Equal((Today.AddDays(6), 10m), CashWatchRules.Scan(100, items, Today, 30, 0) is var r && r.Short is null ? (r.LowDate, r.Low) : default);
        Assert.Equal((Today, Today, 100m), CashWatchRules.Scan(100, [], Today, 30, 200));
    }

    [Fact]
    public void Pays_oldest_first_and_whole_invoices_only()
    {
        List<(decimal, bool)> Plan(decimal opening, CashItem[] others, params CashItem[] docs) => CashWatchRules.PayPlan(opening, others, docs, Today, 30, 20).Select(x => (x.Doc.Amount, x.Pay)).ToList();
        Assert.Equal([(50m, true), (70m, false), (30m, true)], Plan(105, [], I("ap", 6, 70), I("ap", -2, 50), I("ap", 7, 30)));
        Assert.Equal([(70m, true)], Plan(20, [I("ar", 5, 80)], I("ap", 6, 70)));                        // tiền về trước hạn trả
        Assert.Equal([(70m, false)], Plan(20, [I("ar", 7, 80)], I("ap", 6, 70)));                       // tiền về sau hạn trả
        Assert.Equal([(50m, false)], Plan(100, [I("pay", 20, 60)], I("ap", 1, 50)));                    // dành tiền trả lương ngày sau
    }
}
