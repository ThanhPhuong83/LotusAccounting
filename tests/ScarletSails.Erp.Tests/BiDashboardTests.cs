using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class BiDashboardTests
{
    [Theory]
    [InlineData("today", "2026-12-14", "2026-12-14", "2026-12-14")]
    [InlineData("this_month", "2026-12-14", "2026-12-01", "2026-12-14")]
    [InlineData("prev_month", "2026-03-10", "2026-02-01", "2026-02-28")]
    [InlineData("this_quarter", "2026-12-14", "2026-10-01", "2026-12-14")]
    [InlineData("prev_quarter", "2026-02-05", "2025-10-01", "2025-12-31")]
    [InlineData("this_year", "2026-12-14", "2026-01-01", "2026-12-14")]
    [InlineData("prev_year", "2026-01-01", "2025-01-01", "2025-12-31")]
    [InlineData("last_12_months", "2026-12-14", "2026-01-01", "2026-12-14")]
    public void Period_ranges(string period, string today, string from, string to)
        => Assert.Equal((DateTime.Parse(from), DateTime.Parse(to)), BiRules.Range(period, DateTime.Parse(today)));

    private static readonly EngineReport Sales = ReportEngineSources.Find("sales/sales-analysis")!;

    private static BiWidget W(string kind = "bar", string? measure = "revenue", string? group = "partner", string? period = "this_year", string? compare = null,
        int? top = null, Dictionary<string, string?>? filters = null, bool draft = false, int width = 0)
        => new(null, "sales/sales-analysis", kind, measure, group, period, compare, top, filters, draft, width);

    [Fact]
    public void Validate_normalizes()
    {
        var bar = BiRules.Validate(W(width: 9, filters: new() { ["item"] = " 3 ", ["partner"] = "" }), Sales, 0);
        Assert.Equal(10, bar.Top);
        Assert.Equal(3, bar.Width);
        Assert.Equal(new Dictionary<string, string?> { ["item"] = "3" }, bar.Filters);
        var kpi = BiRules.Validate(W("kpi", group: "partner", compare: "year", top: 5), Sales, 0);
        Assert.Null(kpi.Group);
        Assert.Null(kpi.Top);
        Assert.Equal(1, kpi.Width);
        var line = BiRules.Validate(W("line", group: "month", measure: "profit"), Sales, 0);
        Assert.Equal("month", line.Group);
        var a = BiRules.Args(bar, new DateTime(2026, 1, 1), new DateTime(2026, 12, 14));
        Assert.Equal("revenue", a["sort"]);
        Assert.Equal("10", a["top"]);
        Assert.Equal("3", a["f_item"]);
        Assert.Equal("2026-12-14", a["to"]);
        ReportEngineEndpoints.ValidateArgs(Sales, k => a.GetValueOrDefault(k));
        Assert.Null(BiRules.Args(line, DateTime.Today, DateTime.Today)["sort"]);
    }

    [Fact]
    public void Fill_months()
    {
        var pts = BiRules.FillMonths([new("Tháng 03/2026", 5, false), new("Tháng 01/2026", 2, false)], new DateTime(2025, 12, 1), new DateTime(2026, 3, 14));
        Assert.Equal(["Tháng 12/2025", "Tháng 01/2026", "Tháng 02/2026", "Tháng 03/2026"], pts.Select(p => p.Label));
        Assert.Equal([0m, 2m, 0m, 5m], pts.Select(p => p.Value ?? -1));
    }

    [Fact]
    public void Validate_rejects()
    {
        void Bad(string msg, BiWidget w) => Assert.Contains(msg, Assert.Throws<ErpException>(() => BiRules.Validate(w, Sales, 1)).Message);
        Bad("Ô 2: dạng hiển thị", W("pie"));
        Bad("không có chỉ tiêu", W(measure: "x1"));
        Bad("Ô 2: kỳ \"tomorrow\"", W(period: "tomorrow"));
        Bad("chọn chiều", W(group: null));
        Bad("thời gian", W("line", group: "partner"));
        Bad("chỉ ô chỉ số", W(compare: "prev"));
        Bad("so sánh chỉ là", W("kpi", compare: "custom"));
        Bad("số nhóm", W(top: 51));
        Bad("điều kiện lọc", W(filters: new() { ["account"] = "511" }));
        var gl = ReportEngineSources.Find("gl/revenue-analysis")!;
        Assert.False(gl.DraftOption);
        Assert.Contains("chỉ lấy chứng từ đã ghi sổ", Assert.Throws<ErpException>(() =>
            BiRules.Validate(W(draft: true) with { Report = gl.Code, Group = gl.Dims[0].Code, Measure = gl.Measures[0].Code }, gl, 1)).Message);
    }
}
