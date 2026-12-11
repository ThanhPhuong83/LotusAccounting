using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>B01: tách vay dài hạn [338] khỏi vay ngắn hạn [320] theo khế ước vay.</summary>
public class LongTermLoansTests
{
    private static readonly DateTime Asof = new(2026, 12, 31);

    [Fact]
    public void Portion_by_schedule_maturity_or_unknown()
    {
        var plan = LoanRules.Schedule(1_200_000_000, 9, new DateTime(2026, 6, 1), 36, null, "equal_principal");
        Assert.Equal(600_000_006m, LoanRules.LongTermPortion(1_200_000_000, plan, null, Asof));
        Assert.Equal(500_000_000m, LoanRules.LongTermPortion(500_000_000, plan, null, Asof));          // trả trước hạn: không vượt dư nợ
        Assert.Equal(500_000_000m, LoanRules.LongTermPortion(500_000_000, [], new DateTime(2028, 6, 30), Asof));
        Assert.Equal(0m, LoanRules.LongTermPortion(500_000_000, [], new DateTime(2027, 12, 31), Asof));  // đúng 12 tháng → ngắn hạn
        Assert.Null(LoanRules.LongTermPortion(500_000_000, [], null, Asof));
        Assert.Equal(0m, LoanRules.LongTermPortion(0, plan, null, Asof));
    }

    [Fact]
    public void Split_moves_credit_to_long_term_account_capped()
    {
        var balances = new List<FsBalance> { new("3411", null, -1_000), new("3412", 7, -200), new("1121", null, 1_200) };
        var (split, moved) = FinancialReports.SplitLongTermLoans(balances, new Dictionary<string, decimal> { ["3411"] = 600, ["3412"] = 500, ["3413"] = 50 });
        Assert.Equal(-400m, split.Where(b => b.Account == "3411").Sum(b => b.NetDebit));
        Assert.Equal(-600m, split.Where(b => b.Account == "L3411").Sum(b => b.NetDebit));
        Assert.Equal(-200m, split.Where(b => b.Account == "L3412").Sum(b => b.NetDebit));   // chặn ở số dư Có
        Assert.Equal(0m, split.Where(b => b.Account == "3412").Sum(b => b.NetDebit));
        Assert.False(moved.ContainsKey("3413"));
        var v = FinancialReports.Evaluate(FinancialReports.Template("B01"), new FsData(split, []));
        Assert.Equal(400m, v["320"]);
        Assert.Equal(800m, v["338"]);
        Assert.Equal(800m, v["330"]);
        Assert.Empty(FinancialReports.UnmappedAccounts(FinancialReports.Template("B01"), split));
    }
}
