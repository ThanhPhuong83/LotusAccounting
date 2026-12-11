using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class ContractTests
{
    private static readonly DateTime AsOf = new(2026, 12, 11);

    [Fact]
    public void Progress_counts_prior_returns_and_open_invoices()
    {
        // Trước khi dùng phần mềm: xuất 5,5tr, thu 2,2tr; HĐ1 9,9tr còn nợ 5,24tr; HĐ2 thu ngay 3,3tr; trả lại 0,66tr.
        var p = Contracts.Progress(33_000_000, 5_500_000, 2_200_000, "active", new DateTime(2026, 12, 31), AsOf, 16_500_000,
            [new(1, 9_900_000, 5_240_000), new(2, 3_300_000, 0), new(3, -660_000, 0)]);
        Assert.Equal(18_040_000, p.Invoiced);
        Assert.Equal(8_540_000, p.Outstanding);
        Assert.Equal(9_500_000, p.Paid);
        Assert.Equal(14_960_000, p.RemainingValue);
        Assert.Equal(54.7m, p.Percent);
        Assert.Equal(20, p.DaysLeft);
        Assert.Equal("expiring", p.Alert);
    }

    [Fact]
    public void Linked_payments_count_only_unapplied_part_as_advance()
    {
        // Cọc 6tr gắn hợp đồng, HĐ 5,5tr đã trừ hết vào cọc → còn ứng trước 0,5tr; đã thu = 5,5 − 0 + 0,5 = 6tr.
        var p = Contracts.Progress(20_000_000, 0, 0, "active", null, AsOf, 0, [new(1, 5_500_000, 0), new(2, 6_000_000, 500_000, IsPayment: true)]);
        Assert.Equal(5_500_000, p.Invoiced);
        Assert.Equal(0, p.Outstanding);
        Assert.Equal(500_000, p.Advance);
        Assert.Equal(6_000_000, p.Paid);
        // Chưa có hoá đơn: toàn bộ cọc là ứng trước, giá trị còn lại vẫn đủ.
        var q = Contracts.Progress(20_000_000, 0, 0, "active", null, AsOf, 0, [new(2, 6_000_000, 6_000_000, IsPayment: true)]);
        Assert.Equal((0m, 6_000_000m, 6_000_000m, 20_000_000m), (q.Invoiced, q.Advance, q.Paid, q.RemainingValue));
    }

    [Theory]
    [InlineData("active", 2026, 12, 10, 1_000_000, "expired")]
    [InlineData("active", 2027, 6, 30, 1_000_000, null)]
    [InlineData("active", 2027, 6, 30, 500_000, "over")]
    [InlineData("done", 2026, 1, 1, 500_000, null)]
    public void Alerts(string status, int y, int m, int d, decimal value, string? alert)
    {
        var p = Contracts.Progress(value, 0, 0, status, new DateTime(y, m, d), AsOf, 0, [new(1, 600_000, 0)]);
        Assert.Equal(alert, p.Alert);
    }

    [Fact]
    public void No_value_no_percent_no_end_date_no_alert()
    {
        var p = Contracts.Progress(0, 0, 0, "active", null, AsOf, 0, []);
        Assert.Null(p.Percent);
        Assert.Null(p.DaysLeft);
        Assert.Null(p.Alert);
    }

    [Fact]
    public void Next_code_per_kind_and_year()
    {
        Assert.Equal("HDB26-001", Contracts.NextCode("sale", new DateTime(2026, 2, 1), []));
        Assert.Equal("HDB26-004", Contracts.NextCode("sale", new DateTime(2026, 2, 1), ["HDB26-003", "HDB25-009", "HDM26-007", "HDB26-X"]));
        Assert.Equal("HDM27-001", Contracts.NextCode("purchase", new DateTime(2027, 1, 5), ["HDM26-007"]));
    }

    [Theory]
    [InlineData("HD", "sale")]
    [InlineData("TL", "sale")]
    [InlineData("MH", "purchase")]
    [InlineData("CP", "purchase")]
    [InlineData("NK", null)]
    public void Voucher_kinds(string type, string? kind) => Assert.Equal(kind, Contracts.KindOfVoucher(type));
}

public class ContractSettlementTests
{
    [Fact]
    public void Contract_payments_settle_same_contract_invoices_first()
    {
        // Thanh toán: P0 hợp đồng 7 (6tr), P1 hợp đồng 9 (1,1tr). Hoá đơn theo hạn: H0 không hợp đồng (1,1tr), H1 hợp đồng 7 (5,5tr), H2 hợp đồng 9 (1,1tr).
        var r = ScarletSails.Erp.Api.Domain.DebtAging.Suggest([6_000_000m, 1_100_000m], [1_100_000m, 5_500_000m, 1_100_000m], [7, 9], [null, 7, 9]);
        Assert.Equal([(0, 1, 5_500_000m), (1, 2, 1_100_000m), (0, 0, 500_000m)], r.ToArray());
    }

    [Fact]
    public void Without_contracts_same_as_due_order()
    {
        var a = ScarletSails.Erp.Api.Domain.DebtAging.Suggest([3m, 4m], [2m, 5m], [null, null], [null, null]);
        Assert.Equal(ScarletSails.Erp.Api.Domain.DebtAging.Suggest([3m, 4m], [2m, 5m]), a);
    }
}
