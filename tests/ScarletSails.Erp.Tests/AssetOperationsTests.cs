using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Đánh giá lại, điều chuyển tài sản.</summary>
public class AssetOperationsTests
{
    private static readonly DateTime Start = new(2026, 1, 1);

    [Fact]
    public void Revaluation_restarts_straight_line_from_new_residual()
    {
        // Nguyên giá 120 triệu, 120 tháng → 1 triệu/tháng; hết tháng 06 đã trích 6 triệu.
        // Đánh giá lại từ 07/2026: nguyên giá 150 triệu, hao mòn 30 triệu, còn 100 tháng → 1,2 triệu/tháng.
        AssetRevaluation[] revs = [new(new DateTime(2026, 7, 1), 120_000_000, 120, 6_000_000, 6_000_000, 150_000_000, 30_000_000, 100)];
        Assert.Equal(1_000_000, PeriodEndRules.AssetDepreciation(150_000_000, 120, 5_000_000, Start, null, 2026, 6, false, revs));
        Assert.Equal(1_200_000, PeriodEndRules.AssetDepreciation(150_000_000, 120, 6_000_000, Start, null, 2026, 7, false, revs));
        Assert.Equal(1_200_000, PeriodEndRules.AssetDepreciation(150_000_000, 120, 7_200_000, Start, null, 2026, 8, false, revs));
        // Tháng cuối: không vượt giá trị còn lại mới (120 triệu).
        Assert.Equal(400_000, PeriodEndRules.AssetDepreciation(150_000_000, 120, 6_000_000 + 119_600_000, Start, null, 2034, 10, false, revs));
        Assert.Equal(24_000_000, PeriodEndRules.RevaluationAdjustment(revs));
        // Không có đánh giá lại: như cũ.
        Assert.Equal(1_000_000, PeriodEndRules.AssetDepreciation(120_000_000, 120, 0, Start, null, 2026, 1, false, []));
    }

    [Fact]
    public void Revaluation_postings_go_through_412()
    {
        var up = PeriodEndRules.RevaluationLines("2112", "2141", 120, 6, 150, 30);
        Assert.Contains(up, l => l is { Debit: "2112", Credit: "412", Amount: 30 });
        Assert.Contains(up, l => l is { Debit: "412", Credit: "2141", Amount: 24 });
        var down = PeriodEndRules.RevaluationLines("2112", "2141", 120, 6, 100, 4);
        Assert.Contains(down, l => l is { Debit: "412", Credit: "2112", Amount: 20 });
        Assert.Contains(down, l => l is { Debit: "2141", Credit: "412", Amount: 2 });
        Assert.Empty(PeriodEndRules.RevaluationLines("2112", "2141", 120, 6, 120, 6));
    }

    [Fact]
    public void Transfer_keeps_old_expense_account_before_its_month()
    {
        var cur = new AssetAssignment("Kho", "6414", 2);
        AssetTransfer[] moves =
        [
            new(new DateTime(2026, 4, 1), new("Xưởng", "6274", null), new("Văn phòng", "6424", 1)),
            new(new DateTime(2026, 9, 1), new("Văn phòng", "6424", 1), cur),
        ];
        Assert.Equal("6274", PeriodEndRules.AssignmentFor(cur, moves, 2026, 3).ExpenseAccount);
        Assert.Equal("6424", PeriodEndRules.AssignmentFor(cur, moves, 2026, 4).ExpenseAccount);
        Assert.Equal(1, PeriodEndRules.AssignmentFor(cur, moves, 2026, 8).JobId);
        Assert.Equal(cur, PeriodEndRules.AssignmentFor(cur, moves, 2026, 9));
    }
}
