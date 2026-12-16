using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Agent Thuế (255): tờ khai đã nộp mà số liệu đổi thì khai bổ sung hay khai vào kỳ phát hiện; mức nhắc theo hạn; các kỳ đã kết thúc.</summary>
public class TaxReviewRulesTests
{
    private static readonly DateTime Due = new(2026, 9, 21), Today = new(2026, 12, 16);
    private static Dictionary<string, decimal> V(decimal prior, decimal input, decimal output)
    {
        var net = output - input - prior;
        return new() { ["22"] = prior, ["24"] = input, ["25"] = input, ["28"] = output, ["40"] = Math.Max(0, net), ["43"] = Math.Max(0, -net) };
    }

    private static TaxReviewRules.Advice Vat(Dictionary<string, decimal> a, Dictionary<string, decimal> b, DateTime? today = null) => TaxReviewRules.Vat(a, b, Due, today ?? Today);

    [Fact]
    public void Same_numbers_need_nothing() => Assert.Equal("none", Vat(V(0, 5, 10), V(0, 5, 10)).Kind);

    [Fact]
    public void More_to_pay_is_amended_in_the_period_of_the_error()
    {
        var sales = Vat(V(0, 5, 10), V(0, 5, 18));
        Assert.Equal(("amend", "high", 8m), (sales.Kind, sales.Level, sales.More));
        // Thuế đầu vào khai thừa làm thiếu số phải nộp: cũng khai bổ sung kỳ phát sinh.
        Assert.Equal(("amend", 3m), Vat(V(0, 5, 10), V(0, 2, 10)) is var a ? (a.Kind, a.More) : default);
    }

    [Fact]
    public void Input_tax_error_that_does_not_raise_the_payable_goes_to_the_current_period()
    {
        var less = Vat(V(0, 5, 10), V(0, 7, 10));
        Assert.Equal(("current", -2m), (less.Kind, less.More));
        var carryUp = Vat(V(0, 12, 10), V(0, 15, 10));
        Assert.Equal(("current", 0m, 3m), (carryUp.Kind, carryUp.More, carryUp.Carry));
        Assert.Equal("current", Vat(V(0, 15, 10), V(0, 12, 10)).Kind);
    }

    [Fact]
    public void Output_tax_change_that_lowers_the_payable_may_be_amended()
    {
        var a = Vat(V(0, 5, 10), V(0, 5, 8));
        Assert.Equal(("amend", "info", -2m), (a.Kind, a.Level, a.More));
        Assert.Equal(("amend", "warn"), Vat(V(0, 15, 10), V(0, 15, 12)) is var c ? (c.Kind, c.Level) : default);   // số chuyển kỳ sau giảm
    }

    [Fact]
    public void Only_the_amount_brought_forward_changed() => Assert.Equal("carry", Vat(V(0, 5, 10), V(2, 5, 10)).Kind);

    [Fact]
    public void Only_revenue_changed()
    {
        var (a, b) = (V(0, 5, 10), V(0, 5, 10));
        (a["26"], b["26"]) = (0, 100);
        Assert.Equal("minor", Vat(a, b).Kind);
    }

    [Fact]
    public void After_five_years_no_amendment()
    {
        Assert.Equal("amend", Vat(V(0, 5, 10), V(0, 5, 18), Due.AddYears(5)).Kind);
        Assert.Equal(("expired", "high"), Vat(V(0, 5, 10), V(0, 5, 18), Due.AddYears(5).AddDays(1)) is var a ? (a.Kind, a.Level) : default);
    }

    [Fact]
    public void Personal_income_tax()
    {
        Dictionary<string, decimal> P(decimal pit, decimal people = 3) => new() { ["employees"] = people, ["pit"] = pit };
        Assert.Equal(("amend", "high"), TaxReviewRules.Pit(P(10), P(12), Due, Today) is var a ? (a.Kind, a.Level) : default);
        Assert.Equal(("amend", "info"), TaxReviewRules.Pit(P(10), P(8), Due, Today) is var b ? (b.Kind, b.Level) : default);
        Assert.Equal("minor", TaxReviewRules.Pit(P(10), P(10, 4), Due, Today).Kind);
        Assert.Equal("none", TaxReviewRules.Pit(P(10), P(10), Due, Today).Kind);
    }

    [Theory]
    [InlineData(-1, "high", "quá hạn 1 ngày")]
    [InlineData(0, "high", "hạn hôm nay")]
    [InlineData(3, "high", "còn 3 ngày")]
    [InlineData(7, "warn", "còn 7 ngày")]
    [InlineData(8, "info", "còn 8 ngày")]
    public void Urgency_follows_the_deadline(int days, string level, string text)
    {
        Assert.Equal(level, TaxReviewRules.DueLevel(Today.AddDays(days), Today, 7));
        Assert.Contains(text, TaxReviewRules.DueText(Today.AddDays(days), Today));
    }

    [Fact]
    public void Ended_periods()
    {
        Assert.Equal([(2026, 11), (2026, 10), (2026, 9)], TaxReviewRules.Ended(false, Today, new DateTime(2026, 9, 5), 12));
        Assert.Equal([(2026, 1), (2025, 12)], TaxReviewRules.Ended(false, new DateTime(2026, 2, 1), new DateTime(2020, 1, 1), 2));
        Assert.Equal([(2026, 3), (2026, 2), (2026, 1), (2025, 4)], TaxReviewRules.Ended(true, Today, new DateTime(2020, 1, 1), 12));
        Assert.Empty(TaxReviewRules.Ended(false, Today, new DateTime(2026, 12, 1), 12));
    }
}
