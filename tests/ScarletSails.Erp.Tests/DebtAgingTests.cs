using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Tuổi nợ: số thanh toán trừ vào hoá đơn hạn sớm nhất trước, phần dư thành trả trước.</summary>
public class DebtAgingTests
{
    private static DateTime D(int y, int m, int d) => new(y, m, d);

    private static DebtDoc Doc(string no, DateTime date, DateTime due, decimal amount) => new("voucher", null, null, no, null, date, due, amount);

    [Fact]
    public void Payment_goes_to_earliest_due_first()
    {
        var docs = new[]
        {
            Doc("HD3", D(2026, 3, 1), D(2026, 3, 31), 300),
            Doc("HD1", D(2026, 1, 5), D(2026, 2, 4), 100),
            Doc("HD2", D(2026, 2, 1), D(2026, 3, 3), 200),
        };
        var (open, advance) = DebtAging.Allocate(docs, 150, D(2026, 4, 15));
        Assert.Equal(0, advance);
        Assert.Equal(["HD2", "HD3"], open.Select(o => o.DocNo));
        Assert.Equal(50, open[0].Paid);
        Assert.Equal(150, open[0].Remaining);
        Assert.Equal(43, open[0].DaysOverdue);
        Assert.Equal(300, open[1].Remaining);
        Assert.Equal(15, open[1].DaysOverdue);
    }

    [Fact]
    public void Overpayment_becomes_advance()
    {
        var (open, advance) = DebtAging.Allocate([Doc("HD1", D(2026, 1, 1), D(2026, 1, 31), 100)], 130, D(2026, 2, 1));
        Assert.Empty(open);
        Assert.Equal(30, advance);
    }

    [Fact]
    public void Same_due_date_takes_earlier_document_first()
    {
        var docs = new[] { Doc("B", D(2026, 1, 10), D(2026, 2, 1), 100), Doc("A", D(2026, 1, 5), D(2026, 2, 1), 100) };
        var (open, _) = DebtAging.Allocate(docs, 100, D(2026, 1, 20));
        Assert.Equal("B", Assert.Single(open).DocNo);
        Assert.Equal(0, open[0].DaysOverdue);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(30, 1)]
    [InlineData(31, 2)]
    [InlineData(90, 3)]
    [InlineData(180, 4)]
    [InlineData(181, 5)]
    public void Buckets_by_days_overdue(int days, int bucket) => Assert.Equal(bucket, DebtAging.Bucket(days));

    [Fact]
    public void Due_date_falls_back_to_payment_terms()
    {
        Assert.Equal(D(2026, 1, 31), DebtAging.DueOf(D(2026, 1, 1), null, 30));
        Assert.Equal(D(2026, 1, 1), DebtAging.DueOf(D(2026, 1, 1), null, null));
        Assert.Equal(D(2026, 1, 15), DebtAging.DueOf(D(2026, 1, 1), D(2026, 1, 15), 30));
        Assert.True(DebtAging.IncreasesOnCredit("331"));
        Assert.False(DebtAging.IncreasesOnCredit("131"));
    }

    [Fact]
    public void Explicit_settlement_pays_its_invoice_and_rest_goes_by_due_date()
    {
        // HD1 hạn sớm nhất nhưng tiền 100 đã đối trừ đích danh cho HD2; 50 chưa đối trừ trừ theo hạn vào HD1.
        var docs = new[]
        {
            Doc("HD1", D(2026, 1, 1), D(2026, 1, 31), 100),
            new DebtDoc("voucher", 2, "HD", "HD2", null, D(2026, 2, 1), D(2026, 3, 3), 100, Settled: 100),
            Doc("HD3", D(2026, 3, 1), D(2026, 3, 31), 100),
        };
        var (all, advance) = DebtAging.AllocateAll(docs, 50, D(2026, 4, 1));
        Assert.Equal(0, advance);
        Assert.Equal([50m, 100m, 0m], all.Select(d => d.Paid));
        Assert.Equal([50m, 0m, 100m], all.Select(d => d.Remaining));
        Assert.Equal(100, all[1].Settled);
        Assert.Equal(0, all[1].DaysOverdue);
        Assert.Equal(50, all[0].AutoPaid);
    }

    [Fact]
    public void Settlement_above_amount_is_capped()
    {
        var (all, advance) = DebtAging.AllocateAll([new DebtDoc("voucher", 1, "HD", "HD1", null, D(2026, 1, 1), D(2026, 1, 1), 100, Settled: 150)], 0, D(2026, 2, 1));
        Assert.Equal(100, all[0].Paid);
        Assert.Equal(0, all[0].Remaining);
        Assert.Equal(0, advance);
    }

    [Fact]
    public void Suggest_pays_oldest_invoices_with_earliest_payments()
    {
        var s = DebtAging.Suggest([120, 50], [100, 30, 80]);
        Assert.Equal([(0, 0, 100m), (0, 1, 20m), (1, 1, 10m), (1, 2, 40m)], s);
        Assert.Empty(DebtAging.Suggest([0], [10]));
        Assert.Equal([(0, 1, 5m)], DebtAging.Suggest([5], [0, 10]));
    }

    [Fact]
    public void Prepaid_goes_to_latest_payments_first_then_opening()
    {
        // Ba lần trả: 10/1 (còn 50), 20/2 (còn 100, hạn ghi riêng 1/3), 5/3 (còn 30); dư trả trước 160 → 30 (5/3) + 100 (20/2) + 30 (10/1).
        var pays = new[]
        {
            new DebtPayment(1, "PC", "PC001", D(2026, 1, 10), null, 50),
            new DebtPayment(2, "BN", "BN002", D(2026, 2, 20), D(2026, 3, 1), 100),
            new DebtPayment(3, "PC", "PC003", D(2026, 3, 5), null, 30),
            new DebtPayment(4, "PC", "PC004", D(2026, 3, 6), null, 0),
        };
        var list = DebtAging.Prepaid(pays, 160, D(2026, 1, 1), 30, D(2026, 3, 20));
        Assert.Equal(["PC001", "BN002", "PC003"], list.Select(x => x.DocNo));    // xếp theo hạn
        Assert.Equal([30m, 100m, 30m], list.Select(x => x.Amount));
        Assert.Equal(D(2026, 2, 9), list[0].DueDate);
        Assert.Equal(39, list[0].DaysOverdue);
        Assert.True(list[1].DueSet);
        Assert.Equal(19, list[1].DaysOverdue);
        Assert.Equal(D(2026, 4, 4), list[2].DueDate);
        Assert.Equal(0, list[2].DaysOverdue);

        // Dư vượt tổng phần còn dư của chứng từ trả tiền → phần còn lại thuộc số dư đầu kỳ (hạn = ngày bắt đầu + số ngày).
        var more = DebtAging.Prepaid(pays, 200, D(2026, 1, 1), 30, D(2026, 3, 20));
        var rest = Assert.Single(more, x => x.Kind == "opening-rest");
        Assert.Equal(20, rest.Amount);
        Assert.Equal(D(2026, 1, 31), rest.DueDate);
        Assert.Equal(200, more.Sum(x => x.Amount));
        Assert.Empty(DebtAging.Prepaid(pays, 0, D(2026, 1, 1), 30, D(2026, 3, 20)));
    }
}
