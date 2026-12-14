using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class CustomReportTests
{
    private static readonly IReadOnlySet<string> Codes = new HashSet<string> { "qty", "revenue", "cost", "profit" };
    private static readonly Dictionary<string, decimal> V = new() { ["qty"] = 4, ["revenue"] = 1000, ["cost"] = 600, ["profit"] = 400 };

    [Theory]
    [InlineData("revenue - cost", 400)]
    [InlineData("profit / revenue * 100", 40)]
    [InlineData("(revenue + cost) / 2", 800)]
    [InlineData("-revenue + 2 * cost", 200)]
    [InlineData("REVENUE / qty", 250)]
    [InlineData("revenue * 1.5 - -cost", 2100)]
    [InlineData("revenue - cost - profit", 0)]
    [InlineData("10 - 2 - revenue / 500", 6)]   // trái → phải
    public void Formula_evaluates(string expr, decimal expected) => Assert.Equal(expected, ReportFormula.Compile(expr, Codes)(V));

    [Fact]
    public void Formula_divide_by_zero_is_blank()
    {
        Assert.Null(ReportFormula.Compile("revenue / (cost - 600)", Codes)(V));
        Assert.Null(ReportFormula.Compile("(revenue / 0) + 1", Codes)(V));
        Assert.Equal(["profit", "revenue"], ReportFormula.References("profit / revenue + profit", Codes));
    }

    [Theory]
    [InlineData("", "Nhập công thức")]
    [InlineData("1 + 2", "ít nhất một chỉ tiêu")]
    [InlineData("-(5)", "ít nhất một chỉ tiêu")]
    [InlineData("margin * 2", "không có trong nguồn")]
    [InlineData("revenue +", "chưa hết")]
    [InlineData("(revenue", "đóng ngoặc")]
    [InlineData("revenue)", "sai ở vị trí")]
    [InlineData("revenue; drop table x", "sai ở vị trí")]
    [InlineData("revenue * $x", "Ký tự không dùng được")]
    [InlineData("1,5 * revenue", "sai ở vị trí")]
    [InlineData("1.2.3 * revenue", "Số không hợp lệ")]
    [InlineData("revenue cost", "sai ở vị trí")]
    public void Formula_rejects(string expr, string message)
        => Assert.Contains(message, Assert.Throws<ErpException>(() => ReportFormula.Compile(expr, Codes)).Message);

    [Fact]
    public void Formula_limits()
    {
        Assert.Contains("tối đa", Assert.Throws<ErpException>(() => ReportFormula.Compile("revenue+" + string.Join("+", Enumerable.Repeat("1", 200)), Codes)).Message);
        Assert.Contains("quá sâu", Assert.Throws<ErpException>(() => ReportFormula.Compile(new string('(', 60) + "revenue" + new string(')', 60), Codes)).Message);
    }

    private static readonly EngineReport Sales = ReportEngineSources.Find("sales/sales-analysis")!;

    private static CustomReportLayout L(string? g1 = "partner", string? sort = null, string? compare = null, string[]? columns = null,
        Dictionary<string, string?>? filters = null, params CustomFormula[] f)
        => new(g1, null, false, true, false, sort, true, null, compare, null, filters, columns, f);

    [Fact]
    public void Validate_assigns_codes_and_builds_report()
    {
        var l = CustomReportRules.Validate(Sales, " Lãi theo khách ", L(f:
            [new(null, "Lãi / SL", "price", " profit / qty "), new("zz", "Tỷ suất giá vốn", "percent", "cost / revenue * 100")]));
        Assert.Equal(["x1", "x2"], l.Formulas!.Select(f => f.Code));
        Assert.Equal("profit / qty", l.Formulas![0].Expr);
        var r = CustomReportRules.Build(Sales, 7, "Lãi theo khách", null, l);
        Assert.Equal("custom/7", r.Code);
        Assert.Equal(7, CustomReportRules.IdOf(r.Code));
        Assert.Null(CustomReportRules.IdOf("sales/sales-analysis"));
        Assert.Null(CustomReportRules.IdOf("custom/0"));
        var x1 = r.Measures.Single(m => m.Code == "x1");
        Assert.Equal(EngineType.Price, x1.Type);
        Assert.Equal(100m, x1.Calc!(V));
        Assert.Equal(60m, r.Measures.Single(m => m.Code == "x2").Calc!(V));
        Assert.Equal(Sales.Measures.Length + 2, r.Measures.Length);
        Assert.Contains("Lãi / SL = profit / qty", r.Note);
        // Tham số chạy hợp lệ với báo cáo đã dựng (sắp xếp theo cột tự tính).
        var args = CustomReportRules.Args(l with { Sort = "x1", Top = 5 });
        args["from"] = "2026-01-01"; args["to"] = "2026-12-31";
        ReportEngineEndpoints.ValidateArgs(r, k => args.GetValueOrDefault(k));
        Assert.Equal("5", args["top"]);
    }

    [Fact]
    public void Validate_rejects()
    {
        void Bad(string msg, CustomReportLayout l, string name = "BC")
            => Assert.Contains(msg, Assert.Throws<ErpException>(() => CustomReportRules.Validate(Sales, name, l)).Message);
        Bad("Nhập tên", L(), " ");
        Bad("tối đa 150", L(), new string('a', 151));
        Bad("trùng", L(f: [new(null, "Lãi gộp", "money", "profit")]));
        Bad("trùng", L(f: [new(null, "A", "money", "profit"), new(null, "a", "money", "cost")]));
        Bad("kiểu chỉ là", L(f: [new(null, "A", "text", "profit")]));
        Bad("Cột \"A\": Chỉ tiêu \"margin\"", L(f: [new(null, "A", "money", "margin * 2")]));   // chỉ tiêu tính (Calc) không dùng trong công thức
        Bad("Tối đa 10", L(f: Enumerable.Range(1, 11).Select(i => new CustomFormula(null, $"C{i}", "money", "profit")).ToArray()));
        Bad("kỳ tự chọn", L(compare: "custom"));
        Bad("không có điều kiện lọc", L(filters: new() { ["account"] = "511" }));
        Bad("không có trong báo cáo", L(columns: ["revenue", "nope"]));
    }

    [Fact]
    public void Default_columns_from_design()
    {
        var l = CustomReportRules.Validate(Sales, "BC", L(columns: ["label", "x1", "revenue"], filters: new() { ["partner"] = " 5 ", ["item"] = " " },
            f: [new(null, "Lãi / SL", "price", "profit / qty")]));
        Assert.Equal(new Dictionary<string, string?> { ["partner"] = "5" }, l.Filters);
        var r = CustomReportRules.Build(Sales, 1, "BC", null, l);
        var (hidden, order) = CustomReportEndpoints.DefaultColumns(r, l);
        Assert.Equal(["label", "x1", "revenue"], order);
        Assert.Contains("cost", hidden);
        Assert.DoesNotContain("x1", hidden);
        Assert.Equal("5", CustomReportRules.Args(l)["f_partner"]);
        Assert.Equal(([], []), CustomReportEndpoints.DefaultColumns(r, l with { Columns = null }));
    }
}
