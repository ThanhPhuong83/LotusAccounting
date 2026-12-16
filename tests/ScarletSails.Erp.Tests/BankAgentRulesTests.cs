using ScarletSails.Erp.Api.Domain;
using static ScarletSails.Erp.Api.Domain.BankAgentRules;

namespace ScarletSails.Erp.Tests;

/// <summary>Agent Đối chiếu ngân hàng (254): suy ra bút toán cho dòng sao kê chưa có chứng từ.</summary>
public class BankAgentRulesTests
{
    private static OpenDoc Doc(string no, decimal remaining, decimal? unsettled = null) => new(1, null, "HD2603" + no.PadLeft(4, '0'), no, remaining, unsettled ?? remaining);
    private static readonly Party MinhAnh = new(1, "KHA", "Công ty TNHH Thương mại Minh Anh", "0102030405", "1903-1234-5678", [Doc("123", 1_000_000), Doc("4567", 2_000_000)]);
    private static readonly Party MinhAnhPhat = new(2, "KHB", "Công ty CP Minh Anh Phát", null, null, [Doc("9", 700_000, 1_200_000)]);
    private static readonly Party Generic = new(3, "KHC", "Công ty TNHH Dịch vụ", null, null, []);
    private static readonly Party[] All = [MinhAnh, MinhAnhPhat, Generic];

    private static Suggestion S(string text, decimal amount, Habit? habit = null, string? near = null) => Suggest(new(1, new(2026, 3, 5), amount, text, null), All, ["0011001234567"], habit, near, "131");

    [Theory]
    [InlineData("TT HD 123 Minh Anh", 1_000_000, 1, true)]
    [InlineData("CK 190312345678 noi dung", 3_000_000, 1, true)]          // đúng tổng mọi hoá đơn, nhận ra theo số tài khoản
    [InlineData("MST 0102030405", 2_000_000, 1, true)]
    [InlineData("Minh Anh Phat chuyen tien", 700_000, 2, true)]           // tên dài hơn thắng
    [InlineData("Minh Anh Phat chuyen tien", 1_200_000, 2, true)]         // trả theo số hoá đơn dù có khoản ứng trước chưa đối trừ
    [InlineData("Minh Anh tam ung", 555_000, 1, false)]
    [InlineData("nop tien mat", 2_000_000, 1, false)]                     // chỉ trùng số tiền
    public void Finds_party(string text, decimal amount, int partner, bool sure)
    {
        var s = S(text, amount);
        Assert.Equal((partner, sure, false), (s.PartnerId, s.Sure, s.Manual));
        Assert.Equal("131", s.Account);
    }

    [Fact]
    public void Settlement_amounts_add_up_to_the_line()
    {
        Assert.Equal(3_000_000, S("CK 190312345678", 3_000_000).Docs.Sum(d => d.Unsettled));
        Assert.Equal(700_000, S("Minh Anh Phat", 700_000).Docs.Sum(d => d.Unsettled));
        Assert.Equal(1_200_000, S("Minh Anh Phat", 1_200_000).Docs.Sum(d => d.Unsettled));
    }

    [Fact]
    public void Nothing_to_go_on_leaves_account_empty()
    {
        var s = S("Cong ty TNHH dich vu ABCXYZ", 123_456);       // tên quá chung không được coi là nhận ra
        Assert.Equal((null, null, false), (s.Account, s.PartnerId, s.Sure));
    }

    [Theory]
    [InlineData("Chuyen tien sang TK 0011001234567", -5_000_000)]
    [InlineData("Nop NSNN thue GTGT", -5_000_000)]
    public void Must_be_done_elsewhere(string text, decimal amount) => Assert.True(S(text, amount).Manual);

    [Fact]
    public void Fees_and_habits()
    {
        Assert.True(S("Phi SMS", -11_000).Sure);
        Assert.False(S("Phi bao lanh", -5_000_000).Sure);
        Assert.Equal(("6427", true), (S("Cuoc FPT", -300_000, new("6427", null, 2)).Account, S("Cuoc FPT", -300_000, new("6427", null, 2)).Sure));
        Assert.False(S("Cuoc FPT", -300_000, new("6427", null, 1)).Sure);
        Assert.True(S("Cuoc FPT", -300_000, new("6427", null, 5), "Gần trùng").Manual);      // gần trùng chứng từ đã ghi thắng thói quen
    }

    [Fact]
    public void Direct_evidence_beats_history()
    {
        Habit other = new("131", 2, 5);      // các lần trước cùng nội dung chung chung là của khách khác
        var s = S("TT HD 4567 CK 190312345678", 2_000_000, other);
        Assert.Equal((1, true, 1), (s.PartnerId, s.Sure, s.Docs.Count));                                                             // số tài khoản + số hoá đơn + số tiền
        Assert.Equal((1, false), S("Minh Anh TT HD 4567", 2_000_000, other) is var n ? (n.PartnerId, n.Sure) : default);             // chỉ nhận theo tên mà lịch sử nói khác: người xem
        Assert.Equal((1, false), S("CK 190312345678", 555_000, other) is var m ? (m.PartnerId, m.Sure) : default);                  // đúng tài khoản, không đúng hoá đơn
        Assert.Equal((2, false), S("thanh toan", 555_000, other) is var h ? (h.PartnerId, h.Sure) : default);                       // dòng không nêu ai: lịch sử chỉ là gợi ý
        Assert.True(S("Minh Anh tam ung", 555_000, new("131", 1, 3)).Sure);                                                            // lịch sử và dòng này cùng một khách
        Assert.Equal(("6427", true), S("Phi CK toi 190312345678", -11_000, new("6427", null, 4)) is var f ? (f.Account, f.Sure) : default);   // phí lặp lại dù có số tài khoản người nhận
        Assert.False(S("TT tien dien 190312345678", -5_000_000, new("6427", null, 4)).Sure);
    }

    [Theory]
    [InlineData("Phi SMS thang 3/2026", "Phi SMS thang 4/2026", true)]
    [InlineData("Tra cuoc FPT thang 04 ma 0199", "TRA CUOC FPT THANG 05 MA 0299", true)]
    [InlineData("Tra cuoc FPT", "Tra tien nha", false)]
    public void Pattern_ignores_numbers(string a, string b, bool same) => Assert.Equal(same, Pattern(a) == Pattern(b));

    [Theory]
    [InlineData("thanh toan hd 9", true)]
    [InlineData("hoa don so 0009", true)]
    [InlineData("chuyen 9 trieu", false)]         // số ngắn không đứng sau "HD"
    [InlineData("TT HD26030009", true)]
    public void Mentions_invoice(string text, bool expected) => Assert.Equal(expected, Mentions(text, Doc("9", 1)));

    [Fact]
    public void Near_duplicate_needs_same_side_small_gap_and_text()
    {
        Line l = new(1, new(2026, 3, 6), 4_989_000, "Hoang Gia ung truoc don hang", null);
        BankRecon.BookEntry E(decimal a, string d = "Hoang Gia ung truoc don hang", int day = 5) => new(9, new(2026, 3, day), a, "BC01", d, null);
        Assert.NotNull(Near(l, [E(5_000_000)]));
        Assert.Null(Near(l, [E(-5_000_000)]));
        Assert.Null(Near(l, [E(6_000_000)]));
        Assert.Null(Near(l, [E(5_000_000, "khac")]));
        Assert.Null(Near(l, [E(5_000_000, day: 20)]));
    }
}
