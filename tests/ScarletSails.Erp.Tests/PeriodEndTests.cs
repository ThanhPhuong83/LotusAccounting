using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class PeriodEndTests
{
    private static decimal Net(List<GenLine> lines, string account)
        => lines.Where(l => l.Debit == account).Sum(l => l.Amount) - lines.Where(l => l.Credit == account).Sum(l => l.Amount);

    [Fact]
    public void Closing_zeroes_income_and_expense_accounts_and_moves_profit_to_4212()
    {
        var bal = new List<AccountBalance>
        {
            new("5111", -100_000_000), new("5113", -20_000_000), new("5211", 5_000_000), new("515", -1_000_000),
            new("632", 60_000_000), new("6421", 15_000_000), new("811", 2_000_000), new("6211", 9_000_000),
        };
        var lines = PeriodEndRules.Closing(bal);
        // Mọi TK loại 5, 6 (trừ 621), 8, 911 về 0 sau kết chuyển.
        foreach (var b in bal.Where(b => b.Account != "6211"))
            Assert.Equal(0, b.NetDebit + Net(lines, b.Account));
        Assert.Equal(0, Net(lines, "911"));
        Assert.DoesNotContain(lines, l => l.Debit == "6211" || l.Credit == "6211");
        // Lãi = 120 - 5 + 1 - 60 - 15 - 2 = 39 triệu → Có 4212.
        Assert.Equal(-39_000_000, Net(lines, "4212"));
        // Giảm trừ chuyển vào TK doanh thu có số dư lớn nhất.
        Assert.Contains(lines, l => l.Debit == "5111" && l.Credit == "5211" && l.Amount == 5_000_000);
    }

    [Fact]
    public void Closing_loss_debits_4212()
    {
        var lines = PeriodEndRules.Closing([new("5111", -10_000_000), new("642", 12_000_000)]);
        Assert.Equal(2_000_000, Net(lines, "4212"));
    }

    [Fact]
    public void Closing_with_nothing_returns_no_lines()
        => Assert.Empty(PeriodEndRules.Closing([new("1111", 5_000_000)]));

    [Theory]
    [InlineData(36_000_000, 36, 0, 1_000_000)]
    [InlineData(10_000_000, 3, 0, 3_333_333)]
    [InlineData(10_000_000, 3, 6_666_666, 3_333_334)]   // tháng cuối nhận phần lẻ còn lại
    [InlineData(10_000_000, 3, 10_000_000, 0)]
    public void Monthly_depreciation_is_straight_line_capped_at_residual(decimal cost, int months, decimal acc, decimal expected)
        => Assert.Equal(expected, PeriodEndRules.MonthlyDepreciation(cost, months, acc));

    [Fact]
    public void Monthly_depreciation_rejects_zero_months()
        => Assert.Throws<ErpException>(() => PeriodEndRules.MonthlyDepreciation(1, 0, 0));

    [Fact]
    public void Allocate_by_equivalent_units_and_last_line_takes_remainder()
    {
        var r = PeriodEndRules.Allocate(1_000_000, [(10, 1), (10, 2)]);
        Assert.Equal([333_333m, 666_667m], r);
        Assert.Equal(1_000_000, r.Sum());
        Assert.Throws<ErpException>(() => PeriodEndRules.Allocate(1, [(0, 1)]));
        Assert.Throws<ErpException>(() => PeriodEndRules.Allocate(1, []));
    }

    [Fact]
    public void Vat_return_payable_and_carry_forward()
    {
        var outRates = new List<(decimal?, decimal, decimal)>
        {
            (10m, 60_000_000, 6_000_000), (10m, 40_000_000, 4_000_000), (5m, 20_000_000, 1_000_000), (null, 3_000_000, 0),
        };
        var v = PeriodEndRules.VatReturn(2_000_000, 50_000_000, 5_000_000, outRates);
        Assert.Equal(11_000_000, v["28"]);
        Assert.Equal(123_000_000, v["34"]);
        Assert.Equal(6_000_000, v["36"]);
        Assert.Equal(4_000_000, v["40a"]);
        Assert.Equal(0, v["43"]);

        var credit = PeriodEndRules.VatReturn(1_000_000, 150_000_000, 15_000_000, outRates);
        Assert.Equal(-4_000_000, credit["36"]);
        Assert.Equal(0, credit["40a"]);
        Assert.Equal(5_000_000, credit["41"]);
        Assert.Equal(credit["41"], credit["43"]);
    }

    [Fact]
    public void Balance_sheet_balances_for_a_balanced_trial()
    {
        // Dư Nợ = dư Có: 1111 300, 1121 200, 131 (KH1 +50, KH2 -10), 1561 100, 2111 240, 2141 -40,
        // 331 -150, 3331 -10, 4111 -600, 5111 -200, 632 120.
        var bal = new List<FsBalance>
        {
            new("1111", null, 300), new("1121", null, 200), new("131", 1, 50), new("131", 2, -10), new("1561", null, 100),
            new("2111", null, 240), new("2141", null, -40), new("331", 3, -150), new("33311", null, -10),
            new("4111", null, -600), new("5111", null, -200), new("632", null, 120),
        };
        Assert.Equal(0, bal.Sum(b => b.NetDebit));
        var v = FinancialReports.Evaluate(FinancialReports.BalanceSheet, new FsData(bal, []));
        Assert.Equal(850, v["270"]);
        Assert.Equal(v["270"], v["440"]);
        Assert.Empty(FinancialReports.UnmappedAccounts(FinancialReports.BalanceSheet, bal));
        Assert.Equal(["0041"], FinancialReports.UnmappedAccounts(FinancialReports.BalanceSheet, [new("0041", null, 5)]));
    }

    [Fact]
    public void Income_statement_uses_movements_and_cash_flow_reconciles()
    {
        var mov = new List<FsMovement>
        {
            new("5111", "131", 0, 200), new("131", "5111", 200, 0),
            new("632", "1561", 120, 0), new("1561", "632", 0, 120),
            new("6421", "1111", 30, 0), new("1111", "6421", 0, 30),
            new("1111", "131", 150, 0), new("131", "1111", 0, 150),
            new("1121", "4111", 500, 0), new("4111", "1121", 0, 500),
        };
        var v = FinancialReports.Evaluate(FinancialReports.IncomeStatement, new FsData([], mov));
        Assert.Equal(200, v["10"]);
        Assert.Equal(80, v["20"]);
        Assert.Equal(50, v["60"]);

        var cf = FinancialReports.Evaluate(FinancialReports.CashFlow, new FsData([], mov), 100);
        Assert.Equal(150, cf["01"]);
        Assert.Equal(-30, cf["20"] - 150);
        Assert.Equal(500, cf["31"]);
        Assert.Equal(100 + 150 - 30 + 500, cf["70"]);
    }
}
