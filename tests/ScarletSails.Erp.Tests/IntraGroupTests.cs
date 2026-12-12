using ScarletSails.Erp.Api.Domain;
using static ScarletSails.Erp.Api.Domain.IntraGroup;

namespace ScarletSails.Erp.Tests;

/// <summary>Giao dịch nội bộ giữa các đơn vị (167): ánh xạ TK, lập dòng phiếu đối ứng, chữ ký thay đổi, bù trừ 136 / 336.</summary>
public class IntraGroupTests
{
    private const int P = 7;
    private static readonly HashSet<string> Detail =
        ["1361", "1368", "3361", "3368", "1121", "1561", "33311", "1331", "5111", "131", "331", "6428", "635", "515", "811", "711", "1388", "3388"];

    private static bool Has(string a) => Detail.Contains(a);
    private static SrcLine L(int n, string d, string c, decimal amt, int? partner = P) => new(n, d, c, amt, amt, partner, "x");

    [Fact]
    public void Branch_default_map_uses_capital_account_and_both_sides()
    {
        var m = DefaultAccountMap("branch", "4111");
        Assert.Equal("4111", Resolve(m, "a", "1361"));
        Assert.Equal("1361", Resolve(m, "b", "4111"));
        Assert.Null(Resolve(m, "b", "1361"));
        Assert.Equal("3368", Resolve(m, "a", "1368"));
        Assert.Equal("1368", Resolve(m, "b", "3368"));
        Assert.Equal("3361", Resolve(DefaultAccountMap("branch", null), "a", "1361"));
    }

    [Fact]
    public void Group_default_map_has_no_136_336()
    {
        var m = DefaultAccountMap("group", null);
        Assert.Equal("331", Resolve(m, "a", "1311"));
        Assert.Equal("3388", Resolve(m, "b", "1388"));
        Assert.Null(Resolve(m, "a", "1368"));
        Assert.Null(Resolve(m, "a", "3368"));
    }

    [Fact]
    public void Resolve_takes_longest_prefix_then_matching_direction()
    {
        var m = new List<MapRow> { new("a", "51", "X"), new("a", "511", "Y"), new("a", "511", "Z", "c") };
        Assert.Equal("Z", Resolve(m, "a", "5111", "c"));
        Assert.Equal("Y", Resolve(m, "a", "5111", "d"));
        Assert.Equal("X", Resolve(m, "a", "515", "c"));
        Assert.Null(Resolve(m, "b", "5111"));
    }

    [Fact]
    public void Qualifying_needs_partner_and_intra_account()
    {
        var m = DefaultAccountMap("branch", null);
        var q = Qualifying([L(2, "1368", "1121", 5), L(1, "6428", "1121", 3), L(3, "1368", "5111", 4, partner: 9), L(4, "1121", "1368", 1)], P, m, "a");
        Assert.Equal([2, 4], q.Select(x => x.LineNo));
    }

    [Fact]
    public void Build_reverses_intra_side_and_keeps_same_account_for_cash_and_goods_transfer()
    {
        var m = DefaultAccountMap("branch", null);
        // Cấp trên chuyển tiền cho đơn vị trực thuộc: Nợ 1368 / Có 1121 → bên nhận Nợ 1121 / Có 3368.
        // Chuyển hàng nội bộ: Nợ 1368 / Có 1561 → bên nhận Nợ 1561 / Có 3368 (không theo dòng 156 Nợ → 5111 của bảng đối ứng).
        var (lines, errors) = Build([L(1, "1368", "1121", 100), L(2, "1368", "1561", 40)], "a", m, DefaultContraMap(), Has);
        Assert.Empty(errors);
        Assert.Equal(("1121", "3368"), (lines[0].Debit, lines[0].Credit));
        Assert.Equal(("1561", "3368"), (lines[1].Debit, lines[1].Credit));
        Assert.Equal(40, lines[1].AmountVnd);
        Assert.Equal(2, lines[1].SourceLine);
    }

    [Fact]
    public void Build_group_sale_and_purchase_use_directional_contra_map()
    {
        var m = DefaultAccountMap("group", null);
        var c = DefaultContraMap();
        // Bên bán: Nợ 131 / Có 5111, Nợ 131 / Có 33311 → bên mua Nợ 1561 / Có 331, Nợ 1331 / Có 331.
        var (sale, e1) = Build([L(1, "131", "5111", 100), L(2, "131", "33311", 10)], "a", m, c, Has);
        Assert.Empty(e1);
        Assert.Equal(("1561", "331"), (sale[0].Debit, sale[0].Credit));
        Assert.Equal(("1331", "331"), (sale[1].Debit, sale[1].Credit));
        // Bên mua: Nợ 1561 / Có 331, Nợ 1331 / Có 331 → bên bán Nợ 131 / Có 5111, Nợ 131 / Có 33311.
        var (buy, e2) = Build([L(1, "1561", "331", 100), L(2, "1331", "331", 10)], "b", m, c, Has);
        Assert.Empty(e2);
        Assert.Equal(("131", "5111"), (buy[0].Debit, buy[0].Credit));
        Assert.Equal(("131", "33311"), (buy[1].Debit, buy[1].Credit));
    }

    [Fact]
    public void Build_both_sides_intra_swaps_accounts()
    {
        // Bù trừ / chuyển nợ nội bộ: Nợ 3368 / Có 1368 → bên kia Nợ 3368 / Có 1368.
        var (lines, errors) = Build([L(1, "3368", "1368", 25)], "a", DefaultAccountMap("branch", null), DefaultContraMap(), Has);
        Assert.Empty(errors);
        Assert.Equal(("3368", "1368"), (lines[0].Debit, lines[0].Credit));
    }

    [Fact]
    public void Build_reports_missing_contra_and_missing_target_account()
    {
        var m = DefaultAccountMap("branch", null);
        var (lines, errors) = Build([L(1, "1368", "2141", 5), L(2, "1362", "1121", 5)], "a", m, DefaultContraMap(), Has);
        Assert.Empty(lines.Where(l => l.SourceLine == 1));
        Assert.Contains(errors, e => e.StartsWith("Dòng 1:") && e.Contains("2141"));
        Assert.Contains(errors, e => e.StartsWith("Dòng 2:") && e.Contains("3362"));
    }

    [Fact]
    public void Signature_changes_with_amount_date_rate_not_with_order()
    {
        var a = Signature(new DateTime(2026, 11, 5), "VND", 1, [L(1, "1368", "1121", 100), L(2, "1368", "1561", 40)]);
        Assert.Equal(a, Signature(new DateTime(2026, 11, 5), "VND", 1, [L(2, "1368", "1561", 40), L(1, "1368", "1121", 100)]));
        Assert.NotEqual(a, Signature(new DateTime(2026, 11, 6), "VND", 1, [L(1, "1368", "1121", 100), L(2, "1368", "1561", 40)]));
        Assert.NotEqual(a, Signature(new DateTime(2026, 11, 5), "VND", 1, [L(1, "1368", "1121", 101), L(2, "1368", "1561", 40)]));
        Assert.NotEqual(a, Signature(new DateTime(2026, 11, 5), "USD", 25000, [L(1, "1368", "1121", 100), L(2, "1368", "1561", 40)]));
    }

    [Fact]
    public void Offsets_take_smaller_of_receivable_and_payable_per_pair()
    {
        var o = Offsets(new Dictionary<string, decimal> { ["1368"] = 300, ["3368"] = -120, ["1362"] = 50, ["3363"] = -10 });
        Assert.Equal([("1368", "3368", 120m)], o);
        Assert.Empty(Offsets(new Dictionary<string, decimal> { ["1368"] = -5, ["3368"] = -50 }));
    }

    [Fact]
    public void Intra_accounts_include_own_sources_and_mapped_targets()
    {
        var m = DefaultAccountMap("branch", "3361");
        var a = IntraAccounts(m, "a");
        Assert.Contains("1361", a);
        Assert.Contains("1368", a);
        Assert.Contains("3368", a);
        Assert.DoesNotContain("3361", a);
        Assert.Contains("3361", IntraAccounts(m, "b"));
        Assert.True(InAny("13681", a));
        Assert.Null(ValidatePrefix("1368"));
        Assert.NotNull(ValidatePrefix("13a"));
    }
}
