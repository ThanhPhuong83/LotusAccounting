using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class TrialBalanceTests
{
    private static readonly TbAccount[] Accounts =
    [
        new("111", "Tiền mặt", null, 1, false),
        new("1111", "Tiền VN", "111", 2, false),
        new("131", "Phải thu KH", null, 1, true),
        new("331", "Phải trả NB", null, 1, true),
        new("411", "Vốn", null, 1, false),
        new("511", "Doanh thu", null, 1, false),
    ];

    [Fact]
    public void Parent_accounts_roll_up_children_and_totals_balance()
    {
        var (rows, total) = TrialBalanceCalculator.Compute(Accounts,
        [
            new("1111", 0, 500, 200, 50),
            new("411", 0, -500, 0, 0),
            new("131", 1, 0, 0, 200),
            new("511", 0, 0, 50, 0),
        ]);
        var r111 = rows.Single(r => r.Code == "111");
        Assert.Equal((500m, 200m, 50m, 650m), (r111.OpeningDebit, r111.PeriodDebit, r111.PeriodCredit, r111.ClosingDebit));
        Assert.Equal(total.OpeningDebit, total.OpeningCredit);
        Assert.Equal(total.PeriodDebit, total.PeriodCredit);
        Assert.Equal(total.ClosingDebit, total.ClosingCredit);
    }

    [Fact]
    public void Partner_tracked_account_keeps_both_debit_and_credit_balances()
    {
        // Khách 1 còn nợ 300, khách 2 trả trước 100 → TK 131 dư Nợ 300 và dư Có 100, không bù trừ thành 200.
        var (rows, _) = TrialBalanceCalculator.Compute(Accounts,
        [
            new("131", 1, 300, 0, 0),
            new("131", 2, -100, 0, 0),
        ]);
        var r = rows.Single(x => x.Code == "131");
        Assert.Equal((300m, 100m, 300m, 100m), (r.OpeningDebit, r.OpeningCredit, r.ClosingDebit, r.ClosingCredit));
    }

    [Fact]
    public void Non_tracked_account_nets_across_partners()
    {
        var (rows, _) = TrialBalanceCalculator.Compute(Accounts,
        [
            new("1111", 1, 300, 0, 0),
            new("1111", 2, -100, 0, 0),
        ]);
        Assert.Equal(200m, rows.Single(x => x.Code == "1111").OpeningDebit);
        Assert.Equal(0m, rows.Single(x => x.Code == "1111").OpeningCredit);
    }

    [Fact]
    public void Zero_rows_hidden_unless_requested_and_level_filter_applies()
    {
        var (rows, _) = TrialBalanceCalculator.Compute(Accounts, [new("1111", 0, 10, 0, 0)]);
        Assert.Equal(["111", "1111"], rows.Select(r => r.Code));
        var (all, _) = TrialBalanceCalculator.Compute(Accounts, [new("1111", 0, 10, 0, 0)], includeZero: true, maxLevel: 1);
        Assert.Equal(5, all.Count);
    }

    [Fact]
    public void Unknown_account_still_counted_in_total()
    {
        var (rows, total) = TrialBalanceCalculator.Compute(Accounts, [new("999", 0, 10, 0, 0), new("411", 0, -10, 0, 0)]);
        Assert.Contains(rows, r => r.Code == "999");
        Assert.Equal(10m, total.OpeningDebit);
        Assert.Equal(10m, total.OpeningCredit);
    }
}
