using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Đánh giá lại tỷ giá TK vay 341 / 335 ngoại tệ tách theo từng khế ước.</summary>
public class LoanFxTests
{
    private static FxRow Open(string acc, int? partner, decimal fc, decimal vnd, string cur = "USD") => new(acc, partner, cur, null, true, fc, vnd);
    private static FxRow Led(string acc, int? partner, int? loan, decimal fc, decimal vnd, string cur = "USD") => new(acc, partner, cur, loan, false, fc, vnd);

    [Fact]
    public void Opening_balance_is_split_by_loan_opening_fc_and_ledger_goes_to_its_loan()
    {
        var rows = new[]
        {
            Open("3411", 5, -10_000, -240_000_000),
            Led("3411", 5, 1, -1_000, -25_000_000),   // khế ước 1 vay thêm
        };
        var res = PeriodEndRules.FxByLoan(rows, [new(1, "3411", 5, "USD", 6_000), new(2, "3411", 5, "USD", 4_000)]);
        Assert.Equal(2, res.Count);
        Assert.Equal(new FxBalance("3411", 5, "USD", -7_000, -169_000_000, 1), res[0]);
        Assert.Equal(new FxBalance("3411", 5, "USD", -4_000, -96_000_000, 2), res[1]);
    }

    [Fact]
    public void Lending_opening_debit_balance_is_split_by_contract()
    {
        // Khế ước cho vay (121): TK 1283 dư Nợ — số dư đầu kỳ dương chia theo dư nợ đầu kỳ khai trên khế ước.
        var rows = new[] { Open("1283", null, 10_000, 250_000_000), Led("1283", null, 3, -2_000, -50_000_000) };
        var res = PeriodEndRules.FxByLoan(rows, [new(3, "1283", 9, "USD", 7_000), new(4, "1283", 9, "USD", 3_000)]);
        Assert.Equal(new FxBalance("1283", null, "USD", 5_000, 125_000_000, 3), res[0]);
        Assert.Equal(new FxBalance("1283", null, "USD", 3_000, 75_000_000, 4), res[1]);
    }

    [Fact]
    public void Loan_openings_over_account_opening_are_not_split()
    {
        var rows = new[] { Open("3411", null, -10_000, -240_000_000) };
        var res = PeriodEndRules.FxByLoan(rows, [new(1, "3411", 5, "USD", 6_000), new(2, "3411", 7, "USD", 6_000)]);
        var b = Assert.Single(res);
        Assert.Null(b.LoanId);
        Assert.Equal(-10_000, b.Fc);
    }

    [Fact]
    public void Part_of_opening_not_declared_on_loans_stays_unassigned()
    {
        var rows = new[] { Open("3411", null, -10_000, -240_000_000) };
        var res = PeriodEndRules.FxByLoan(rows, [new(1, "3411", 5, "USD", 6_000)]);
        Assert.Equal(new FxBalance("3411", null, "USD", -6_000, -144_000_000, 1), res[0]);
        Assert.Equal(new FxBalance("3411", null, "USD", -4_000, -96_000_000), res[1]);
    }

    [Fact]
    public void Opening_split_rounding_residue_goes_to_last_loan()
    {
        var rows = new[] { Open("3411", null, -3, -100) };
        var res = PeriodEndRules.FxByLoan(rows, [new(1, "3411", null, "USD", 1), new(2, "3411", null, "USD", 1), new(3, "3411", null, "USD", 1)]);
        Assert.Equal(new[] { -33m, -33m, -34m }, res.Select(b => b.Vnd));
        Assert.All(res, b => Assert.NotNull(b.LoanId));
        Assert.Equal(-100, res.Sum(b => b.Vnd));
    }

    [Fact]
    public void Loans_of_another_lender_account_or_currency_do_not_take_the_opening()
    {
        var rows = new[] { Open("3411", 5, -10_000, -240_000_000) };
        var res = PeriodEndRules.FxByLoan(rows,
        [
            new(1, "3411", 7, "USD", 5_000),   // bên cho vay khác
            new(2, "3412", 5, "USD", 5_000),   // TK khác
            new(3, "3411", 5, "EUR", 5_000),   // loại tiền khác
        ]);
        Assert.Null(Assert.Single(res).LoanId);
    }

    [Fact]
    public void Vnd_only_leftover_from_older_unsplit_revaluation_is_spread_over_loans_by_fc()
    {
        var rows = new[]
        {
            Led("3411", null, 1, -7_000, -175_000_000),
            Led("3411", null, 2, -3_000, -75_000_000),
            Led("3411", null, null, 0, -2_000_000),   // đánh giá lại các kỳ trước khi chưa tách khế ước
        };
        var res = PeriodEndRules.FxByLoan(rows, []);
        Assert.Equal(2, res.Count);
        Assert.Equal(-176_400_000, res[0].Vnd);
        Assert.Equal(-75_600_000, res[1].Vnd);
        Assert.Equal(-252_000_000, res.Sum(b => b.Vnd));
    }

    [Fact]
    public void Accounts_without_loans_keep_one_balance()
    {
        var rows = new[] { Open("1122", null, 1_000, 25_000_000), Led("1122", null, null, 500, 12_600_000), Led("331", 9, null, -200, -5_000_000) };
        var res = PeriodEndRules.FxByLoan(rows, []);
        Assert.Equal(new[] { new FxBalance("1122", null, "USD", 1_500, 37_600_000), new FxBalance("331", 9, "USD", -200, -5_000_000) }, res);
    }

    [Fact]
    public void Revaluation_line_per_loan_carries_loan_and_code()
    {
        var balances = new[]
        {
            new FxBalance("3411", 5, "USD", -7_000, -169_000_000, 1),
            new FxBalance("3411", 5, "USD", -4_000, -102_000_000, 2),
            new FxBalance("3411", 5, "USD", 0, -300_000, 3),   // khế ước đã trả hết: chênh lệch đã thực hiện
            new FxBalance("335", 5, "USD", -50, -1_200_000, 1),
        };
        var lines = PeriodEndRules.FxRevaluation(balances, new Dictionary<string, decimal> { ["USD"] = 25_000 }, [],
            loanCodes: new Dictionary<int, string> { [1] = "VAY01", [2] = "VAY02", [3] = "VAY03" });
        Assert.Equal(4, lines.Count);
        // Theo TK (335 trước 3411), rồi khế ước.
        Assert.Equal(new GenLine("635", "335", 50_000, "Đánh giá lại số dư USD cuối kỳ — khế ước VAY01", null, 5, "USD", LoanId: 1), lines[0]);
        Assert.Equal(new GenLine("635", "3411", 6_000_000, "Đánh giá lại số dư USD cuối kỳ — khế ước VAY01", null, 5, "USD", LoanId: 1), lines[1]);
        Assert.Equal(new GenLine("3411", "515", 2_000_000, "Đánh giá lại số dư USD cuối kỳ — khế ước VAY02", null, 5, "USD", LoanId: 2), lines[2]);
        Assert.Equal(new GenLine("3411", "515", 300_000, "Chênh lệch tỷ giá đã thực hiện (USD) — khế ước VAY03", null, 5, "USD", LoanId: 3), lines[3]);
    }
}
