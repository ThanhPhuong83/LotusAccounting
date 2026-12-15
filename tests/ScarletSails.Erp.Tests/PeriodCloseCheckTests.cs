using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class PeriodCloseCheckTests
{
    private static readonly PeriodJobState[] CleanJobs =
    [
        new("depreciation", "KH", "Khấu hao tài sản cố định", 5_000_000, false, true, "KH001", new DateTime(2026, 4, 30)),
        new("costing", "GT", "Tính giá thành sản phẩm", null, false, false, null, null),
        new("fx", "TG", "Đánh giá chênh lệch tỷ giá", 0, false, false, null, null),
        new("closing", "KC", "Kết chuyển lãi lỗ", 0, false, true, "KC001", new DateTime(2026, 4, 30)),
    ];

    private static CloseCheckFacts Clean(int month = 4) => new()
    {
        Year = 2026, Month = month, Jobs = CleanJobs,
        StockGaps = [new("1561", 120_000_000, 120_000_000)], StockAccounts = 1,
        AverageOut = 12, RecalcAt = new DateTime(2026, 5, 2),
    };

    private static CloseCheckItem Item(List<CloseCheckItem> items, string key) => Assert.Single(items, i => i.Key == key);

    [Fact]
    public void Recalc_clears_only_the_months_it_covered()
    {
        var first = new DateTime(2026, 3, 1);
        var lastEnd = new DateTime(2026, 4, 30);
        Assert.Null(CloseCheckRules.DirtyAfterRecalc(null, first, lastEnd));
        // Thay đổi trong khoảng đã tính: các tháng đó xong, tháng sau vẫn phải tính (tồn đầu tháng 5 đã đổi).
        Assert.Equal(new DateTime(2026, 5, 1), CloseCheckRules.DirtyAfterRecalc(new DateTime(2026, 3, 15), first, lastEnd));
        Assert.Equal(new DateTime(2026, 5, 1), CloseCheckRules.DirtyAfterRecalc(lastEnd, first, lastEnd));
        // Thay đổi trước khoảng tính: tháng 2 chưa tính lại nên mọi tháng sau vẫn sai.
        Assert.Equal(new DateTime(2026, 2, 10), CloseCheckRules.DirtyAfterRecalc(new DateTime(2026, 2, 10), first, lastEnd));
        // Thay đổi sau khoảng tính: giữ nguyên.
        Assert.Equal(new DateTime(2026, 6, 3), CloseCheckRules.DirtyAfterRecalc(new DateTime(2026, 6, 3), first, lastEnd));
    }

    [Fact]
    public void Changes_saved_while_recalculating_keep_the_dirty_mark()
    {
        var first = new DateTime(2026, 1, 1);
        var lastEnd = new DateTime(2026, 3, 31);
        // Không có thay đổi đồng thời: như cũ.
        Assert.Equal(new DateTime(2026, 4, 1), CloseCheckRules.WithConcurrent(CloseCheckRules.DirtyAfterRecalc(new DateTime(2026, 1, 6), first, lastEnd), null));
        Assert.Null(CloseCheckRules.WithConcurrent(null, null));
        // Phiếu mua lùi ngày 15/01 lưu trong lúc tính tháng 01–03: dấu giữ từ 15/01 (trước đây bị chuyển sang 01/04).
        Assert.Equal(new DateTime(2026, 1, 15),
            CloseCheckRules.WithConcurrent(CloseCheckRules.DirtyAfterRecalc(new DateTime(2026, 1, 6), first, lastEnd), new DateTime(2026, 1, 15, 13, 5, 0)));
        // Tính lại tỷ giá đến hết (dấu xoá hẳn) mà có chứng từ đổi trong lúc tính → dấu = ngày đó.
        Assert.Equal(new DateTime(2026, 3, 7), CloseCheckRules.WithConcurrent(null, new DateTime(2026, 3, 7)));
        // Thay đổi đồng thời muộn hơn dấu còn lại (trước khoảng tính): giữ dấu sớm hơn.
        Assert.Equal(new DateTime(2025, 12, 20), CloseCheckRules.WithConcurrent(new DateTime(2025, 12, 20), new DateTime(2026, 2, 1)));
    }

    [Fact]
    public void Clean_month_passes_every_check()
    {
        var items = CloseCheckRules.Evaluate(Clean());
        Assert.All(items, i => Assert.Equal("ok", i.Severity));
        Assert.Equal(["drafts", "cost-recalc", "negative-stock", "stock-gl", "partner-gl", "period-jobs", "anomalies"], items.Select(i => i.Key));
        Assert.Contains("KH001", Item(items, "period-jobs").Detail);
        Assert.Contains("02/05/2026", Item(items, "cost-recalc").Detail);
    }

    [Fact]
    public void Drafts_block_and_come_first()
    {
        var items = CloseCheckRules.Evaluate(Clean() with { Drafts = 3, DraftAmount = 15_500_000, PreviousOpen = true });
        Assert.Equal("drafts", items[0].Key);
        Assert.Equal("high", items[0].Severity);
        Assert.Equal("gl/post-batch", items[0].Route);
        Assert.Contains("15.500.000", items[0].Detail);
        Assert.Equal("info", Item(items, "previous-open").Severity);
        Assert.Contains("03/2026", Item(items, "previous-open").Title);
    }

    [Fact]
    public void Cost_recalc_depends_on_change_date_and_cost_method()
    {
        // Sửa kho ngày 20/04 sau lần tính giá, tháng có xuất hàng bình quân → bắt buộc tính lại.
        var avg = Item(CloseCheckRules.Evaluate(Clean() with { CostDirtyFrom = new DateTime(2026, 4, 20) }), "cost-recalc");
        Assert.Equal("high", avg.Severity);
        Assert.Contains("20/04/2026", avg.Detail);
        Assert.Equal("inventory/recalc-cost", avg.Route);
        // Sửa từ tháng trước: báo theo tháng.
        Assert.Contains("từ tháng 02/2026", Item(CloseCheckRules.Evaluate(Clean() with { CostDirtyFrom = new DateTime(2026, 2, 5) }), "cost-recalc").Detail);
        // Chỉ hàng nhập trước xuất trước: nên tính lại (cảnh báo).
        var fifo = Item(CloseCheckRules.Evaluate(Clean() with { CostDirtyFrom = new DateTime(2026, 4, 20), AverageOut = 0, OtherOut = 4 }), "cost-recalc");
        Assert.Equal("warn", fifo.Severity);
        // Thay đổi sau ngày cuối tháng không ảnh hưởng tháng này; tháng không xuất kho thì không cần tính.
        Assert.Equal("ok", Item(CloseCheckRules.Evaluate(Clean() with { CostDirtyFrom = new DateTime(2026, 5, 1) }), "cost-recalc").Severity);
        Assert.Equal("ok", Item(CloseCheckRules.Evaluate(Clean() with { CostDirtyFrom = new DateTime(2026, 4, 1), AverageOut = 0 }), "cost-recalc").Severity);
    }

    [Fact]
    public void Stock_and_partner_gaps_against_ledger()
    {
        var items = CloseCheckRules.Evaluate(Clean() with
        {
            StockGaps = [new("152", 10_000_000, 10_000_000), new("1561", 120_000_000, 118_000_000)],
            PartnerGaps = [new("131", 0, 3_000_000)], PartnerGapEntries = 2,
            NegativeStock = 1, NegativeSample = "VT01 ở kho K1 còn -2",
            ResidualValue = 2, ResidualAmount = 13,
        });
        var stock = Item(items, "stock-gl");
        Assert.Equal("high", stock.Severity);
        Assert.Equal(1, stock.Count);
        Assert.Contains("TK 1561", stock.Detail);
        Assert.DoesNotContain("TK 152:", stock.Detail);
        Assert.Equal(2_000_000, stock.Amount);
        var partner = Item(items, "partner-gl");
        Assert.Equal("high", partner.Severity);
        Assert.Contains("TK 131: 3.000.000", partner.Detail);
        Assert.Contains("2 dòng", partner.Detail);
        Assert.Contains("VT01", Item(items, "negative-stock").Detail);
        Assert.Equal("warn", Item(items, "residual-value").Severity);
    }

    [Fact]
    public void Period_end_jobs_not_run_or_stale()
    {
        var jobs = new[]
        {
            new PeriodJobState("depreciation", "KH", "Khấu hao tài sản cố định", 5_200_000, true, true, "KH001", new DateTime(2026, 4, 30)),
            new PeriodJobState("costing", "GT", "Tính giá thành sản phẩm", null, false, false, null, null),
            new PeriodJobState("fx", "TG", "Đánh giá chênh lệch tỷ giá", 800_000, false, false, null, null),
            new PeriodJobState("closing", "KC", "Kết chuyển lãi lỗ", 42_000_000, false, false, null, null),
        };
        var items = CloseCheckRules.Evaluate(Clean() with { Jobs = jobs, ProductionCost = 9_000_000 });
        Assert.Equal("high", Item(items, "job-depreciation").Severity);
        Assert.Contains("KH001", Item(items, "job-depreciation").Detail);
        Assert.Equal("warn", Item(items, "job-closing").Severity);
        Assert.Equal("costing/run", Item(items, "job-costing").Route);
        Assert.Equal("info", Item(items, "job-fx").Severity);                  // giữa năm: tuỳ chính sách
        Assert.DoesNotContain(items, i => i.Key == "period-jobs");
        Assert.Equal("warn", Item(CloseCheckRules.Evaluate(Clean(12) with { Jobs = jobs }), "job-fx").Severity);  // cuối năm: bắt buộc
    }

    [Fact]
    public void Costing_stale_after_run()
    {
        var run = new PeriodJobState("costing", "GT", "Tính giá thành sản phẩm", null, false, true, "GT001", new DateTime(2026, 4, 30));
        Assert.DoesNotContain(CloseCheckRules.Evaluate(Clean() with { Jobs = [run] }), i => i.Key == "job-costing");
        var item = Item(CloseCheckRules.Evaluate(Clean() with { Jobs = [run with { Stale = true }] }), "job-costing");
        Assert.Equal("high", item.Severity);
        Assert.Equal("costing/run", item.Route);

        CostEntry[] costs = [new("621", 5, 100m), new("6271", null, 30m)], wip = [new("154", 5, 20m)];
        var sig = CostEntryRules.Signature(costs, wip);
        Assert.False(CostEntryRules.Stale(sig, 0, 0, [costs[1], costs[0], new("622", null, 0m)], wip));
        Assert.True(CostEntryRules.Stale(sig, 130, 20, [new("621", 6, 100m), costs[1]], wip));       // đổi vụ việc, tổng không đổi
        Assert.False(CostEntryRules.Stale(null, 130, 20, costs, wip));
        Assert.True(CostEntryRules.Stale(null, 120, 20, costs, wip));
        Assert.False(CostEntryRules.Stale(null, null, null, costs, wip));
    }

    [Fact]
    public void Anomalies_skip_drafts_and_rank_by_severity()
    {
        var items = CloseCheckRules.Evaluate(Clean() with
        {
            Anomalies =
            [
                new("old_draft", "Chứng từ nháp tồn lâu", "low", 5),
                new("below_cost", "Bán dưới giá vốn", "medium", 2),
                new("dup_sales_invoice", "Trùng ký hiệu + số hoá đơn bán", "high", 1),
            ],
        });
        var a = Item(items, "anomalies");
        Assert.Equal("warn", a.Severity);
        Assert.Equal(3, a.Count);
        Assert.StartsWith("Trùng ký hiệu", a.Detail);
        Assert.Equal("ok", Item(CloseCheckRules.Evaluate(Clean() with { Anomalies = [new("old_draft", "Nháp", "low", 5)] }), "anomalies").Severity);
        Assert.Equal("info", Item(CloseCheckRules.Evaluate(Clean() with { Anomalies = [new("below_cost", "Bán dưới giá vốn", "medium", 1)] }), "anomalies").Severity);
    }

    [Fact]
    public void Fx_book_recalc_only_for_book_mode_and_vouchers_in_month()
    {
        Assert.DoesNotContain(CloseCheckRules.Evaluate(Clean()), i => i.Key == "fx-book");   // tỷ giá giao dịch: không có mục
        Assert.Equal("ok", Item(CloseCheckRules.Evaluate(Clean() with { FxBook = true }), "fx-book").Severity);
        var stale = Item(CloseCheckRules.Evaluate(Clean() with { FxBook = true, FxDirtyFrom = new DateTime(2026, 4, 12), FxStale = 3 }), "fx-book");
        Assert.Equal("high", stale.Severity);
        Assert.Equal(3, stale.Count);
        Assert.Contains("12/04/2026", stale.Detail);
        Assert.Equal("gl/period-end", stale.Route);
        Assert.Contains("từ tháng 02/2026", Item(CloseCheckRules.Evaluate(Clean() with { FxBook = true, FxDirtyFrom = new DateTime(2026, 2, 3), FxStale = 1 }), "fx-book").Detail);
        // Thay đổi sau tháng / không có chứng từ ngoại tệ nào trong tháng từ ngày đó: tháng này vẫn đúng.
        Assert.Equal("ok", Item(CloseCheckRules.Evaluate(Clean() with { FxBook = true, FxDirtyFrom = new DateTime(2026, 5, 3), FxStale = 0 }), "fx-book").Severity);
        Assert.Equal("ok", Item(CloseCheckRules.Evaluate(Clean() with { FxBook = true, FxDirtyFrom = new DateTime(2026, 4, 29), FxStale = 0 }), "fx-book").Severity);
    }
}
