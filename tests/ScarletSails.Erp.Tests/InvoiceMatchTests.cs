using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Đối chiếu hoá đơn mua với đơn mua (154): dung sai đơn giá / số lượng → chặn thanh toán.</summary>
public class InvoiceMatchTests
{
    private static MatchLine L(decimal qty, decimal net, decimal oq = 10, decimal onet = 1_000_000, decimal before = 0, bool same = true, int no = 1)
        => new(no, "VT", "PO01", qty, net, oq, onet, before, same);

    [Fact]
    public void Exact_match_has_no_issue()
        => Assert.Empty(InvoiceMatch.Check([L(10, 1_000_000)], new(0, 0)));

    [Fact]
    public void Higher_price_beyond_tolerance_blocks()
    {
        // Đơn giá đơn mua 100.000; hoá đơn 106.000 (+6%) với dung sai 5% → chặn; dung sai 6% → khớp.
        var issues = InvoiceMatch.Check([L(5, 530_000)], new(5, 0));
        var m = Assert.Single(issues);
        Assert.Contains("đơn giá 106.000 cao hơn đơn mua 100.000", m);
        Assert.Contains("+6%", m);
        Assert.Empty(InvoiceMatch.Check([L(5, 530_000)], new(6, 0)));
    }

    [Fact]
    public void Lower_price_and_partial_quantity_do_not_block()
        => Assert.Empty(InvoiceMatch.Check([L(4, 360_000)], new(0, 0)));

    [Fact]
    public void Cumulative_quantity_over_order_blocks()
    {
        var m = Assert.Single(InvoiceMatch.Check([L(4, 400_000, before: 7)], new(0, 0)));
        Assert.Contains("số lượng đã lên hoá đơn 11 (hoá đơn trước 7) vượt số đặt 10", m);
        Assert.Empty(InvoiceMatch.Check([L(4, 400_000, before: 7)], new(0, 10)));
    }

    [Fact]
    public void Other_currency_skips_price_but_checks_quantity()
    {
        Assert.Empty(InvoiceMatch.Check([L(10, 50_000, same: false)], new(0, 0)));
        Assert.Single(InvoiceMatch.Check([L(11, 50_000, same: false)], new(0, 0)));
    }

    [Fact]
    public void Both_issues_listed_in_line_order()
    {
        var issues = InvoiceMatch.Check([L(12, 1_440_000, no: 2), L(1, 200_000, no: 1)], new(0, 0));
        Assert.Equal(3, issues.Count);
        Assert.StartsWith("Dòng 1", issues[0]);
        Assert.StartsWith("Dòng 2", issues[1]);
        Assert.Equal("Dòng 1 (VT, đơn PO01): đơn giá 200.000 cao hơn đơn mua 100.000 (+100%, dung sai 0%).\nDòng 2 (VT, đơn PO01): đơn giá 120.000 cao hơn đơn mua 100.000 (+20%, dung sai 0%).\nDòng 2 (VT, đơn PO01): số lượng đã lên hoá đơn 12 vượt số đặt 10 (dung sai 0%).",
            InvoiceMatch.Text(issues));
        Assert.Null(InvoiceMatch.Text([]));
    }

    [Fact]
    public void Tolerance_range()
    {
        InvoiceMatch.ValidateTolerance(0, 100);
        Assert.Throws<ErpException>(() => InvoiceMatch.ValidateTolerance(-1, 0));
        Assert.Throws<ErpException>(() => InvoiceMatch.ValidateTolerance(0, 101));
    }
}
