using ScarletSails.Erp.Api.Domain;
using static ScarletSails.Erp.Api.Domain.RelatedParty;

namespace ScarletSails.Erp.Tests;

/// <summary>Giao dịch liên kết theo NĐ 255/2026 (166): khống chế lãi vay 30%, chuyển kỳ 5 năm, miễn trừ Điều 20, ánh xạ TK, Mục IV.</summary>
public class RelatedPartyTests
{
    private static CapInput In(decimal interest, decimal income, decimal dep, decimal profit, decimal exempt = 0, bool applies = true,
        params (int, decimal)[] available) => new(2026, applies, interest, exempt, income, dep, profit, 30, available);

    [Fact]
    public void Cap_disallows_net_interest_above_30_percent_of_ebitda()
    {
        // (13) = 50 + 40 − 10 + 20 = 100; trần 30; lãi vay thuần 30 − không vượt. Lãi 60: (13) = 50 + 60 − 10 + 20 = 120 → trần 36, thuần 50 → 14.
        var ok = Cap(In(40, 10, 20, 50));
        Assert.Equal(100, ok.Ebitda);
        Assert.Equal(30, ok.Cap);
        Assert.Equal(0, ok.Disallowed);
        var over = Cap(In(60, 10, 20, 50));
        Assert.Equal(120, over.Ebitda);
        Assert.Equal(36, over.Cap);
        Assert.Equal(14, over.Disallowed);
        Assert.Equal(46, over.Deductible);
        Assert.Equal(41.67m, over.Ratio14);
    }

    [Fact]
    public void Point_c_loans_are_outside_the_cap_but_ebitda_adds_back_all_interest()
    {
        // Lãi 60 trong đó 30 vay ODA: thuần chịu khống chế = 60 − 30 − 10 = 20 ≤ trần 36.
        var r = Cap(In(60, 10, 20, 50, exempt: 30));
        Assert.Equal(120, r.Ebitda);
        Assert.Equal(20, r.NetSubject);
        Assert.Equal(0, r.Disallowed);
        Assert.Equal(16, r.Room);
    }

    [Fact]
    public void Non_positive_ebitda_gives_zero_cap()
    {
        var r = Cap(In(40, 0, 0, -100));
        Assert.Equal(-60, r.Ebitda);
        Assert.Equal(0, r.Cap);
        Assert.Equal(40, r.Disallowed);
        Assert.Null(Cap(In(0, 0, 0, 0)).Ratio14);
    }

    [Fact]
    public void Not_applicable_means_no_disallowance_and_no_carry_use()
    {
        var r = Cap(In(100, 0, 0, 0, applies: false, available: (2025, 50)));
        Assert.Equal(0, r.Disallowed);
        Assert.Empty(r.Used);
        Assert.Equal(50, r.CarryIn);
    }

    [Fact]
    public void Room_uses_carried_interest_oldest_first()
    {
        // Trần 30, thuần 10 → còn trống 20: năm 2022 (15) rồi 2024 (5 trong 8).
        var r = Cap(In(10, 0, 0, 90, available: [(2024, 8), (2022, 15)]));
        Assert.Equal(30, r.Cap);
        Assert.Equal(20, r.Room);
        Assert.Equal([(2022, 15m), (2024, 5m)], r.Used);
        Assert.Equal(20, r.UsedTotal);
        Assert.Equal(23, r.CarryIn);
        Assert.Equal(Math.Round((10m + 23) / 100 * 100, 2), r.Ratio16);
    }

    [Fact]
    public void Carry_window_is_five_years_after_origin_and_deducts_prior_usage()
    {
        (int, decimal)[] origins = [(2020, 100), (2021, 50), (2024, 30)];
        (int, int, decimal)[] usages = [(2025, 2021, 20), (2026, 2021, 10)];
        var at2026 = Carry(origins, usages, 2026, 5);
        // 2020 hết hạn (được trừ đến 2025); 2021 còn 50 − 20 (năm 2026 chưa tính chính năm đang xét).
        Assert.Equal([2021, 2024], at2026.Select(c => c.Origin));
        Assert.Equal(30, at2026[0].Remaining);
        Assert.Equal(2026, at2026[0].LastYear);
        var at2027 = Carry(origins, usages, 2027, 5);
        Assert.Equal([2024], at2027.Select(c => c.Origin));
    }

    private static ExemptInput Ex(IReadOnlyList<PartyFacts>? parties = null, decimal revenue = 40e9m, decimal rpt = 20e9m, bool intangible = false,
        string? sector = "distribution", decimal net = 100, decimal profit12 = 6, bool incentive = false) =>
        new(parties ?? [new PartyFacts("Mẹ", "Việt Nam", 20, false)], 20, incentive, revenue, rpt, net, profit12, intangible, sector, false,
            50e9m, 30e9m, 500e9m, 5, 10, 15);

    [Fact]
    public void Exemption_1_requires_domestic_same_rate_no_incentive()
    {
        Assert.True(Exemptions(Ex()).Single(e => e.Key == "ex1").Met);
        Assert.False(Exemptions(Ex([new PartyFacts("Mẹ SG", "Singapore", 17, false)])).Single(e => e.Key == "ex1").Met);
        Assert.False(Exemptions(Ex([new PartyFacts("Mẹ", "VN", 15, false)])).Single(e => e.Key == "ex1").Met);
        Assert.Contains("chưa khai thuế suất", Exemptions(Ex([new PartyFacts("Mẹ", "Việt Nam", null, false)])).Single(e => e.Key == "ex1").Reason);
        Assert.False(Exemptions(Ex(incentive: true)).Single(e => e.Key == "ex1").Met);
    }

    [Fact]
    public void Exemption_2a_thresholds_are_strictly_below()
    {
        Assert.True(Exemptions(Ex()).Single(e => e.Key == "ex2a").Met);
        Assert.False(Exemptions(Ex(revenue: 50e9m)).Single(e => e.Key == "ex2a").Met);
        Assert.False(Exemptions(Ex(rpt: 30e9m)).Single(e => e.Key == "ex2a").Met);
    }

    [Fact]
    public void Exemption_2c_checks_intangibles_revenue_and_sector_margin()
    {
        Assert.True(Exemptions(Ex(revenue: 400e9m)).Single(e => e.Key == "ex2c").Met);          // 6% ≥ 5% phân phối
        Assert.False(Exemptions(Ex(revenue: 400e9m, sector: "production")).Single(e => e.Key == "ex2c").Met); // < 10%
        Assert.False(Exemptions(Ex(intangible: true)).Single(e => e.Key == "ex2c").Met);
        Assert.False(Exemptions(Ex(revenue: 500e9m)).Single(e => e.Key == "ex2c").Met);
        Assert.False(Exemptions(Ex(sector: null)).Single(e => e.Key == "ex2c").Met);
        Assert.Equal(6, Margin(6, 100));
    }

    [Fact]
    public void Account_map_takes_longest_prefix_per_side()
    {
        var map = DefaultMap.Select(m => new MapRow(m.Side, m.Prefix, m.Category)).ToList();
        Assert.Equal("2.4.2", Resolve(map, "purchase", "6352")!.Category);
        Assert.Equal("2.5", Resolve(map, "purchase", "6427")!.Category);
        Assert.Equal("2.5", Resolve(map, "purchase", "1541")!.Category);
        Assert.Equal("1.2", Resolve(map, "purchase", "1561")!.Category);
        Assert.Equal("2.5", Resolve(map, "sale", "5113")!.Category);
        Assert.Null(Resolve(map, "sale", "6427"));
        Assert.Null(Resolve(map, "purchase", "331"));
        Assert.True(IsVietnam(" Viet Nam "));
        Assert.NotNull(ValidatePrefixes(["33a"], "x"));
    }

    [Fact]
    public void Profit_rows_follow_form_formulas()
    {
        var f = new ProfitFacts(Revenue: 1000, Export: 100, Deductions: 50, Cogs: 600, Selling: 100, Admin: 80, FinIncome: 30, InterestIncome: 10, FinExpense: 70,
            Interest: 60, Disallowed: 14, Depreciation: 40, CarryIn: [(2025, 5)], Year: 2026, Ratio14: 25, Ratio16: 27);
        var inputs = new Dictionary<string, decimal?[]> { ["1"] = [300, null, 700], ["2"] = [0, null, 50], ["4"] = [200, null, 400], ["6"] = [20, null, 80], ["7"] = [10, null, 70] };
        var rows = Profit(f, true, inputs, [new RateRow("NCP", 5, null, null)]).ToDictionary(r => r.Code);
        Assert.Equal(950, rows["3"].C6);
        Assert.Equal(350, rows["5"].C6);
        Assert.Equal(130, rows["11"].C6);   // 350 − 100 − 80 + 30 − 70
        Assert.Equal(170, rows["12"].C6);   // 130 − 30 + 70
        Assert.Equal(220, rows["13"].C6);   // 130 + 60 − 10 + 40
        Assert.Equal(46, rows["9.1.a"].C6);
        Assert.Equal(5, rows["15.1"].C6);
        Assert.Equal(5, rows["15"].C6);
        Assert.Equal(70, rows["12"].C3);    // 300 − 0 − 200 − 20 − 10
        Assert.Equal(100, rows["12"].C5);   // 700 − 50 − 400 − 80 − 70
        Assert.Null(rows["12"].C4);
        Assert.Equal(5, rows["17.1"].C3);
        var plain = Profit(f, false, inputs, []).ToDictionary(r => r.Code);
        Assert.Null(plain["1"].C3);
        Assert.False(plain.ContainsKey("17.1"));
    }
}
