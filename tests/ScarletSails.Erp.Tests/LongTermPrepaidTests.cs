using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>B01: chi phí trả trước ngắn hạn [151] / dài hạn [261] theo lịch phân bổ.</summary>
public class LongTermPrepaidTests
{
    private static readonly IReadOnlyDictionary<(int, int), decimal> None = new Dictionary<(int, int), decimal>();

    [Fact]
    public void Prepaid_36_months_split_after_12_months_from_report_date()
    {
        // 360tr phân bổ 36 tháng từ 11/2026; đã phân bổ 11, 12/2026. Ngày 31/12/2026: còn 340tr; 12 tháng tới (01–12/2027) 120tr ngắn hạn, 220tr dài hạn.
        var actual = new Dictionary<(int, int), decimal> { [(2026, 11)] = 10_000_000, [(2026, 12)] = 10_000_000 };
        var (book, lt) = PrepaidTerms.Position(360_000_000, 36, 0, new DateTime(2026, 11, 1), null, false, [], actual, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.Equal(340_000_000m, book);
        Assert.Equal(220_000_000m, lt);
    }

    [Fact]
    public void Prepaid_within_12_months_is_short_term_and_unrun_months_use_plan()
    {
        var (book, lt) = PrepaidTerms.Position(120_000_000, 12, 0, new DateTime(2026, 11, 1), null, false, [], None, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.Equal(120_000_000m, book);   // chưa chạy phân bổ: số trên sổ còn nguyên
        Assert.Equal(0m, lt);
        // 24 tháng, chưa chạy tháng nào đến 12/2026: kế hoạch đến 12/2027 là 14 tháng → dài hạn 10 tháng.
        var (_, lt2) = PrepaidTerms.Position(240_000_000, 24, 0, new DateTime(2026, 11, 1), null, false, [], None, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.Equal(100_000_000m, lt2);
    }

    [Fact]
    public void Prepaid_disposed_within_12_months_has_no_long_term_and_opening_accumulated_counts()
    {
        var (_, lt) = PrepaidTerms.Position(360_000_000, 36, 0, new DateTime(2026, 11, 1), new DateTime(2027, 6, 30), false, [], None, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.Equal(0m, lt);
        // Bắt đầu dùng phần mềm 01/2026, khoản 48 tháng từ 01/2025 đã phân bổ 12 tháng trước đó (luỹ kế đầu kỳ 120tr).
        var (book, lt2) = PrepaidTerms.Position(480_000_000, 48, 120_000_000, new DateTime(2025, 1, 1), null, false, [], None, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.Equal(360_000_000m, book);   // không có dòng phân bổ thực tế năm 2026: số trên sổ chưa giảm
        Assert.Equal(120_000_000m, lt2);    // kế hoạch đến 12/2027: 36 tháng → còn 12 tháng (2028)
    }

    [Fact]
    public void Split_moves_debit_to_long_term_line_261_capped()
    {
        var balances = new List<FsBalance> { new("242", null, 340), new("2421", null, 50), new("4111", null, -390) };
        var (split, moved) = FinancialReports.SplitLongTermPrepaid(balances, new Dictionary<string, decimal> { ["242"] = 220, ["2421"] = 80 });
        Assert.Equal(120m, split.Where(b => b.Account == "242").Sum(b => b.NetDebit));
        Assert.Equal(50m, moved["2421"]);   // chặn ở số dư Nợ
        var v = FinancialReports.Evaluate(FinancialReports.Template("B01"), new FsData(split, []));
        Assert.Equal(120m, v["151"]);
        Assert.Equal(270m, v["261"]);
        Assert.Equal(270m, v["260"]);
        Assert.Equal(390m, v["270"]);
        Assert.Empty(FinancialReports.UnmappedAccounts(FinancialReports.Template("B01"), split));
    }
}
