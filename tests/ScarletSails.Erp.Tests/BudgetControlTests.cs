using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Kiểm soát ngân sách khi phát sinh (165): khớp dòng ngân sách, kỳ kiểm tra, cam kết, chặn khi làm tăng số đã dùng.</summary>
public class BudgetControlTests
{
    private static decimal[] Monthly(decimal v) => Enumerable.Repeat(v, 12).ToArray();

    // Ngân sách 6427 (TK chi phí mua ngoài) bộ phận 10, 1.000.000 / tháng; 642 cả năm (mọi chiều) 50.000.000 / tháng.
    private static readonly BudgetLineDef Dept = new(1, 2026, 1, "6427", null, null, 10, Monthly(1_000_000), StatCode: "BP10");
    private static readonly BudgetLineDef All642 = new(2, 2026, 2, "642", null, null, null, Monthly(50_000_000));
    private static readonly BudgetLineDef ItemLine = new(3, 2026, 3, "6427", null, 5, null, Monthly(2_000_000), ExpenseItemCode: "VPP");
    private static readonly BudgetLineDef JobLine = new(4, 2026, 4, "154", 100, null, null, Monthly(10_000_000), JobCode: "DA1");
    private static readonly CodeTree Items = new(new Dictionary<int, int?> { [5] = null, [6] = 5 });
    private static readonly CodeTree Stats = new(new Dictionary<int, int?> { [10] = null, [11] = 10, [12] = null });
    private static readonly BudgetDocRef Doc = new("PO", 7);

    private static BudgetControlSettings S(string mode = "block", string period = "ytd", decimal? warn = null) => new(mode, period, warn);

    [Fact]
    public void Window_follows_the_period_option()
    {
        Assert.Equal((5, 5), BudgetControl.Window("month", 5));
        Assert.Equal((1, 5), BudgetControl.Window("ytd", 5));
        Assert.Equal((1, 12), BudgetControl.Window("year", 5));
    }

    [Fact]
    public void Purchase_account_follows_invoice_defaults()
    {
        Assert.Equal("152", BudgetControl.PurchaseAccount("material", null, null));
        Assert.Equal("1561", BudgetControl.PurchaseAccount("goods", "", "6427"));
        Assert.Equal("1531", BudgetControl.PurchaseAccount("tool", "1531", null));
        Assert.Equal("6427", BudgetControl.PurchaseAccount("service", null, "6427"));
        // Dịch vụ chưa khai TK chi phí: không xác định được dòng ngân sách
        Assert.Null(BudgetControl.PurchaseAccount("service", null, null));
    }

    [Fact]
    public void Line_matching_uses_prefix_and_child_codes()
    {
        Assert.True(BudgetControl.Matches(Dept, new("6427", null, null, 11, 2026, 1, 1), Items, Stats));   // bộ phận con
        Assert.False(BudgetControl.Matches(Dept, new("6427", null, null, 12, 2026, 1, 1), Items, Stats));
        Assert.False(BudgetControl.Matches(Dept, new("6427", null, null, null, 2026, 1, 1), Items, Stats));
        Assert.True(BudgetControl.Matches(All642, new("64271", 9, 6, 12, 2026, 1, 1), Items, Stats));      // TK con, mọi chiều
        Assert.False(BudgetControl.Matches(All642, new("642", null, null, null, 2025, 1, 1), Items, Stats)); // năm khác
        Assert.True(BudgetControl.Matches(ItemLine, new("6427", null, 6, null, 2026, 1, 1), Items, Stats));  // khoản mục con
        Assert.False(BudgetControl.Matches(JobLine, new("154", 101, null, null, 2026, 1, 1), Items, Stats));
        Assert.False(BudgetControl.Matches(All642, new(null, null, null, null, 2026, 1, 1), Items, Stats));
    }

    [Fact]
    public void Over_budget_blocks_only_when_the_document_increases_usage()
    {
        // Luỹ kế đến tháng 3: ngân sách 3.000.000; thực hiện 2.000.000; cam kết khác 500.000; đơn này 800.000 → vượt 300.000.
        var actual = new List<BudgetSpend> { new("6427", null, null, 10, 2026, 2, 2_000_000) };
        var other = new BudgetSpend("6427", null, null, 10, 2026, 3, 500_000, new("PR", 1));
        var mine = new BudgetSpend("6427", null, null, 10, 2026, 3, 800_000, Doc);
        var rows = BudgetControl.Evaluate(S(), [Dept], actual, [other], [other, mine], Doc, 2026, 3, Items, Stats);
        var r = Assert.Single(rows);
        Assert.Equal((1, 3), (r.FromMonth, r.ToMonth));
        Assert.Equal(3_000_000, r.Budget);
        Assert.Equal(2_000_000, r.Actual);
        Assert.Equal(500_000, r.Committed);
        Assert.Equal(800_000, r.ThisDoc);
        Assert.Equal(300_000, r.Over);
        Assert.Equal("over", r.Status);
        Assert.True(r.Blocks);
        Assert.Contains(BudgetControl.Marker, BudgetControl.Message(r));
        Assert.Contains("vượt 300.000", BudgetControl.Message(r));

        // Sửa giảm đơn đang vượt (trước 900.000, sau 800.000): vẫn vượt nhưng không làm tăng → không chặn.
        var old = mine with { Amount = 900_000 };
        var reduced = BudgetControl.Evaluate(S(), [Dept], actual, [other, old], [other, mine], Doc, 2026, 3, Items, Stats).Single();
        Assert.Equal("over", reduced.Status);
        Assert.False(reduced.Blocks);

        // Chế độ cảnh báo: không chặn
        Assert.False(BudgetControl.Evaluate(S("warn"), [Dept], actual, [other], [other, mine], Doc, 2026, 3, Items, Stats).Single().Blocks);
    }

    [Fact]
    public void Monthly_period_ignores_other_months_and_year_period_uses_whole_year()
    {
        var actual = new List<BudgetSpend> { new("6427", null, null, 10, 2026, 2, 2_500_000) };
        var mine = new BudgetSpend("6427", null, null, 10, 2026, 3, 800_000, Doc);
        var month = BudgetControl.Evaluate(S(period: "month"), [Dept], actual, [], [mine], Doc, 2026, 3, Items, Stats).Single();
        Assert.Equal(1_000_000, month.Budget);
        Assert.Equal(0, month.Actual);
        Assert.Equal("ok", month.Status);
        var year = BudgetControl.Evaluate(S(period: "year"), [Dept], actual, [], [mine], Doc, 2026, 3, Items, Stats).Single();
        Assert.Equal(12_000_000, year.Budget);
        Assert.Equal("ok", year.Status);
    }

    [Fact]
    public void Early_warning_threshold_and_untouched_lines()
    {
        var mine = new BudgetSpend("6427", null, null, 10, 2026, 1, 950_000, Doc);
        var rows = BudgetControl.Evaluate(S("warn", "month", 90), [Dept, JobLine], [], [], [mine], Doc, 2026, 1, Items, Stats);
        var r = Assert.Single(rows);              // dòng 154 / DA1 không liên quan
        Assert.Equal("near", r.Status);
        Assert.False(r.Blocks);
        Assert.Contains("Sắp hết ngân sách", BudgetControl.Message(r));
    }

    [Fact]
    public void A_document_matches_every_budget_line_covering_it()
    {
        // Khoản 6427 bộ phận 11, khoản mục 6 khớp cả dòng bộ phận 10, dòng khoản mục 5 và dòng 642 tổng.
        var mine = new BudgetSpend("6427", null, 6, 11, 2026, 4, 1_500_000, Doc);
        var rows = BudgetControl.Evaluate(S(period: "month"), [Dept, All642, ItemLine], [], [], [mine], Doc, 2026, 4, Items, Stats);
        Assert.Equal([1, 2, 3], rows.Select(x => x.Line.Id).ToArray());
        Assert.True(rows.Single(x => x.Line.Id == 1).Blocks);
        Assert.False(rows.Single(x => x.Line.Id == 2).Blocks);
        Assert.False(rows.Single(x => x.Line.Id == 3).Blocks);
    }

    [Fact]
    public void Moving_commitment_from_request_to_order_is_not_an_increase()
    {
        // Đề nghị mua 1.200.000 (đã vượt) → lập đơn mua cùng số tiền: cam kết chuyển từ đề nghị sang đơn, không tăng → không chặn.
        var request = new BudgetSpend("6427", null, null, 10, 2026, 1, 1_200_000, new("PR", 1));
        var order = new BudgetSpend("6427", null, null, 10, 2026, 1, 1_200_000, Doc);
        var r = BudgetControl.Evaluate(S(period: "month"), [Dept], [], [request], [order], Doc, 2026, 1, Items, Stats).Single();
        Assert.Equal("over", r.Status);
        Assert.False(r.Blocks);
        // Đơn mua giá cao hơn đề nghị → tăng → chặn
        var dearer = order with { Amount = 1_300_000 };
        Assert.True(BudgetControl.Evaluate(S(period: "month"), [Dept], [], [request], [dearer], Doc, 2026, 1, Items, Stats).Single().Blocks);
    }

    [Fact]
    public void Override_reason_is_required()
    {
        Assert.NotNull(BudgetControl.ValidateReason(null));
        Assert.NotNull(BudgetControl.ValidateReason("ngắn"));
        Assert.NotNull(BudgetControl.ValidateReason(new string('x', 501)));
        Assert.Null(BudgetControl.ValidateReason("Dự án gấp, đã xin bổ sung ngân sách quý 3"));
    }
}
