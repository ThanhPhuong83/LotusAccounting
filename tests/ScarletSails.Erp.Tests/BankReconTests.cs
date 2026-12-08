using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.BankRecon;

namespace ScarletSails.Erp.Tests;

public class BankReconTests
{
    private static DateTime D(int m, int d) => new(2026, m, d);

    [Fact]
    public void Exact_date_matches_win_before_near_dates()
    {
        // Hai chứng từ cùng số tiền: dòng ngày 10 lấy chứng từ ngày 10, dòng ngày 12 lấy chứng từ ngày 11.
        var m = AutoMatch(
            [new(1, D(3, 12), 5_000_000, "TT HD 99", null), new(2, D(3, 10), 5_000_000, "TT HD 98", null)],
            [new(100, D(3, 10), 5_000_000, "BC26030001", null, null), new(101, D(3, 11), 5_000_000, "BC26030002", null, null)]);
        Assert.Equal(new[] { (2L, 100L, 0), (1L, 101L, 1) }, m.Select(x => (x.LineId, x.VoucherId, x.DayGap)));
    }

    [Fact]
    public void Amount_and_direction_must_be_equal_and_gap_is_limited()
    {
        var m = AutoMatch([new(1, D(3, 10), -2_000_000, null, null), new(2, D(3, 10), 3_000_000, null, null)],
            [new(100, D(3, 10), 2_000_000, "BC1", null, null), new(101, D(3, 20), 3_000_000, "BC2", null, null)]);
        Assert.Empty(m);
    }

    [Fact]
    public void Description_mentioning_the_voucher_or_partner_breaks_ties()
    {
        var m = AutoMatch([new(1, D(3, 10), 7_000_000, "CONG TY ABC THANH TOAN HOA DON", null)],
            [new(100, D(3, 10), 7_000_000, "BC26030001", "Thu tien", "Cong ty XYZ"), new(101, D(3, 10), 7_000_000, "BC26030002", "Thu tien", "Công ty ABC")]);
        Assert.Equal(101, m.Single().VoucherId);
        Assert.Equal(3, TextScore(new(1, D(3, 10), 1, "Chuyen tien theo BN26030005", null), new(1, D(3, 10), 1, "BN26030005", null, null)));
    }

    [Fact]
    public void Suggested_accounts_for_fees_interest_and_others()
    {
        Assert.Equal("6427", SuggestAccount("Phí chuyển tiền SMS Banking", -11_000));
        Assert.Equal("515", SuggestAccount("Trả lãi tiền gửi tháng 03", 25_000));
        Assert.Equal("635", SuggestAccount("Thu lãi vay HĐ 123", -1_200_000));
        Assert.Equal("131", SuggestAccount("CTY A chuyển tiền hàng", 10_000_000));
        Assert.Equal("331", SuggestAccount("Thanh toán NCC B", -10_000_000));
    }

    [Fact]
    public void Reconciliation_explains_the_difference_between_book_and_statement()
    {
        // Sổ 100; ngân hàng có phí −1 chưa ghi sổ; sổ có séc 20 chưa qua ngân hàng → sao kê phải là 100 − 1 − 20 = 79.
        var s = Reconcile(100, -1, 20, 79);
        Assert.Equal(0m, s.Difference);
        Assert.Equal(-2m, Reconcile(100, -1, 20, 77).Difference);
        Assert.Null(Reconcile(100, 0, 0, null).Difference);
    }

    [Fact]
    public void Statement_amount_text_in_common_bank_formats()
    {
        Assert.Equal(1_234_567m, ScarletSails.Erp.Api.Features.BankReconEndpoints.ParseNumber("1.234.567"));
        Assert.Equal(1_234_567m, ScarletSails.Erp.Api.Features.BankReconEndpoints.ParseNumber("1,234,567 VND"));
        Assert.Equal(1_234_567.5m, ScarletSails.Erp.Api.Features.BankReconEndpoints.ParseNumber("1.234.567,50"));
        Assert.Equal(-11_000m, ScarletSails.Erp.Api.Features.BankReconEndpoints.ParseNumber("(11.000)"));
        Assert.Equal(11_000m, ScarletSails.Erp.Api.Features.BankReconEndpoints.ParseNumber("11,000"));
        Assert.Null(ScarletSails.Erp.Api.Features.BankReconEndpoints.ParseNumber("-"));
    }
}
