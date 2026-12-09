using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class MgmtReportTests
{
    private static decimal Calc(string f, Dictionary<string, decimal>? refs = null, Func<MgmtFormula.Call, decimal>? fn = null)
        => MgmtFormula.Eval(MgmtFormula.Parse(f), c => refs![c], fn ?? (_ => 0));

    [Fact]
    public void Arithmetic_with_precedence_parentheses_refs_and_safe_division()
    {
        var refs = new Dictionary<string, decimal> { ["A"] = 10, ["B"] = 5 };
        Assert.Equal(19.5m, Calc("[A] + [B] * 2 - (3 - 1) / 4", refs));
        Assert.Equal(-15m, Calc("-([A] + [B])", refs));
        Assert.Equal(0m, Calc("[A] / ([B] - 5)", refs));          // chia 0 = 0
        Assert.Equal(25m, Calc("[A] × 2,5", refs));               // dấu × và số thập phân phẩy
    }

    [Fact]
    public void Function_calls_carry_accounts_contras_and_filters()
    {
        MgmtFormula.Call? got = null;
        Calc("PSC(111, 112 @ 131; vv=CT01,CT02; dt=KH01)", fn: c => { got = c; return 0; });
        Assert.Equal("PSC", got!.Fn);
        Assert.Equal(["111", "112"], got.Accounts);
        Assert.Equal(["131"], got.Contras);
        Assert.Equal(["CT01", "CT02"], got.Filter("vv"));
        Assert.Equal(["KH01"], got.Filter("dt"));
        var trade = MgmtFormula.Calls(MgmtFormula.Parse("dsb(nhomhang=BIA) - GVB()")).ToList();
        Assert.Equal(["DSB", "GVB"], trade.Select(c => c.Fn));
        Assert.True(trade[0].IsTrade);
        Assert.Equal(["BIA"], trade[0].Filter("nhomhang"));
        Assert.Equal(300m, Calc("PS(642) * 3", fn: c => c.Fn == "PS" && c.Accounts[0] == "642" ? 100 : 0));
    }

    [Theory]
    [InlineData("PS()", "chưa có tài khoản")]
    [InlineData("XYZ(1)", "không có")]
    [InlineData("PS(642; abc=1)", "bộ lọc")]
    [InlineData("PS(642; hang=H01)", "bộ lọc")]
    [InlineData("DSB(511)", "không nhận tài khoản")]
    [InlineData("CK(131@111)", "không lọc TK đối ứng")]
    [InlineData("[A", "thiếu")]
    [InlineData("3 +", "chưa đủ")]
    [InlineData("PS(6a)", "không phải số hiệu")]
    [InlineData("doanhthu", "phải viết dạng hàm")]
    [InlineData("(1 + 2", "đóng ngoặc")]
    [InlineData("1 2", "thừa ký tự")]
    public void Bad_formulas_are_explained(string f, string message)
        => Assert.Contains(message, Assert.Throws<ErpException>(() => MgmtFormula.Parse(f)).Message);

    private static MgmtReportRules.Row R(string? code, string? formula, string format = "money") => new(code, "Chỉ tiêu", formula, 0, false, format);

    [Fact]
    public void Template_validation_catches_duplicates_unknown_refs_and_cycles()
    {
        Assert.Empty(MgmtReportRules.Validate([R("DT", "-PS(511)"), R("GV", "PS(632)"), R(null, null), R("LG", "[dt] - [GV]")]));
        Assert.Contains(MgmtReportRules.Validate([R("A", "1"), R("a", "2")]), e => e.Contains("trùng dòng 1"));
        Assert.Contains(MgmtReportRules.Validate([R("A", "[X] + 1")]), e => e.Contains("[X] không có"));
        Assert.Contains(MgmtReportRules.Validate([R("A", "[B]"), R("B", "[C]"), R("C", "[A]")]), e => e.Contains("tham chiếu vòng"));
        Assert.Contains(MgmtReportRules.Validate([R("A B", "1")]), e => e.Contains("chỉ gồm chữ"));
        Assert.Contains(MgmtReportRules.Validate([R("A", "1", "tien")]), e => e.Contains("kiểu số"));
        Assert.Contains(MgmtReportRules.Validate([R("A", "PS(")]), e => e.StartsWith("Dòng 1 (A):"));
        Assert.Contains(MgmtReportRules.Validate([]), e => e.Contains("1 đến 500"));
    }

    [Fact]
    public void Evaluate_rows_resolves_references_once()
    {
        var calls = 0;
        var v = MgmtReportRules.Evaluate([R("DT", "-PS(511)"), R(null, null), R("LG", "[DT] - PS(632)"), R("TS", "[LG] / [DT] * 100", "percent")],
            c => { calls++; return c.Accounts[0] == "511" ? -1000 : 600; });
        Assert.Equal([1000m, null, 400m, 40m], v);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Periods_for_compare_months_and_quarters()
    {
        var c = MgmtReportRules.Periods("compare", new(2026, 4, 1), new(2026, 6, 30));
        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 3, 31)), (c[1].From, c[1].To));       // quý trước
        Assert.Equal((new DateTime(2026, 2, 26), new DateTime(2026, 3, 4)), MgmtReportRules.Previous(new(2026, 3, 5), new(2026, 3, 11)));
        var m = MgmtReportRules.Periods("months", new(2026, 1, 15), new(2026, 3, 31));
        Assert.Equal(["T01/2026", "T02/2026", "T03/2026", "Cả kỳ"], m.Select(p => p.Label));
        Assert.Equal(new DateTime(2026, 1, 15), m[0].From);
        var q = MgmtReportRules.Periods("quarters", new(2026, 1, 1), new(2026, 12, 31));
        Assert.Equal(5, q.Count);
        Assert.Equal((new DateTime(2026, 4, 1), new DateTime(2026, 6, 30)), (q[1].From, q[1].To));
        Assert.Throws<ErpException>(() => MgmtReportRules.Periods("months", new(2024, 1, 1), new(2026, 12, 31)));
        Assert.Throws<ErpException>(() => MgmtReportRules.Periods("xyz", new(2026, 1, 1), new(2026, 1, 31)));
        Assert.Equal(25m, MgmtReportRules.ChangePct(125, 100));
        Assert.Equal(-200m, MgmtReportRules.ChangePct(-100, 100));
        Assert.Null(MgmtReportRules.ChangePct(5, 0));
    }

    [Fact]
    public void Built_in_samples_are_valid()
    {
        foreach (var s in MgmtReportRules.Samples)
            Assert.True(MgmtReportRules.Validate(s.Rows).Count == 0, $"{s.Key}: {string.Join("; ", MgmtReportRules.Validate(s.Rows))}");
    }
}
