using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class ReportEngineTests
{
    private static readonly EngineReport R = new("x/test", "Thử", "", "select 1",
        [new("a", "Chiều A", "b.a", "b.a_name", "(Không A)"), new("b", "Chiều B", "b.b", "b.b_name", "(Không B)")],
        [
            new("rev", "Doanh thu", EngineType.Money, "b.rev"), new("cost", "Giá vốn", EngineType.Money, "b.cost"),
            new("pct", "% lãi", EngineType.Percent, null, v => ReportEngineRules.Ratio(v["rev"] - v["cost"], v["rev"])),
        ],
        [new("no", "Số", EngineType.Text, "b.no")], "b.no", "a", null, false,
        [new("partner", "Khách", "partner", "partner_id"), new("account", "TK", "account", "account"),
         new("kind", "Loại", "select", "kind", [("SO", "Bán"), ("PO", "Mua")], "SO", true)], "");

    private static EngineRequest Q(string? g1 = null, string? g2 = null, bool detail = false, bool draft = false, Dictionary<string, string?>? f = null)
        => new(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), g1, g2, detail, true, draft, f ?? []);

    private static EngineLeaf L(string? k1, string? k2, decimal rev, decimal cost, string? no = null)
        => new(k1, k1 is null ? "(Không A)" : "A" + k1, k2, k2 is null ? "(Không B)" : "B" + k2,
            new() { ["rev"] = rev, ["cost"] = cost }, no is null ? null : new() { ["no"] = no });

    [Fact]
    public void Validate_rejects_bad_requests()
    {
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q() with { From = new DateTime(2027, 1, 1) }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("zz")));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q(null, "a")));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a", "a")));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a", draft: true)));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q(f: new() { ["partner"] = "1 or 1=1" })));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q(f: new() { ["account"] = "511'--" })));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q(f: new() { ["kind"] = "XX" })));
        var (g1, g2, detail) = ReportEngineRules.Validate(R, Q());
        Assert.Null(g1); Assert.Null(g2); Assert.True(detail);   // không cộng nhóm → luôn hiện chi tiết
        (g1, g2, detail) = ReportEngineRules.Validate(R, Q("a", "b"));
        Assert.Equal("a", g1!.Code); Assert.Equal("b", g2!.Code); Assert.False(detail);
    }

    [Fact]
    public void FilterValues_typed_and_default()
    {
        var fv = ReportEngineRules.FilterValues(R, Q(f: new() { ["partner"] = "12", ["account"] = " 511 " }));
        Assert.Equal(12, fv["partner"]);
        Assert.Equal("511", fv["account"]);
        Assert.Equal("SO", fv["kind"]);
    }

    [Fact]
    public void Build_two_levels_summary_and_total()
    {
        var leaves = new[] { L("1", "x", 100, 60), L("1", "y", 50, 50), L("2", "x", 200, 100) };
        var rows = ReportEngineRules.Build(R, leaves, true, true, false, true);
        Assert.Equal(["group", "row", "row", "group", "row", "total"], rows.Select(r => r.Kind));
        Assert.Equal("A1", rows[0].Label);
        Assert.Equal(150m, rows[0].Cells["rev"]);
        Assert.Equal(26.67m, rows[0].Cells["pct"]);          // tỷ lệ tính lại từ tổng nhóm, không cộng tỷ lệ
        Assert.Equal("Bx", rows[1].Label);
        Assert.Equal(350m, rows[^1].Cells["rev"]);
        Assert.Equal(40m, rows[^1].Cells["pct"]);
    }

    [Fact]
    public void Build_detail_rows_under_groups()
    {
        var leaves = new[] { L("1", null, 10, 5, "C1"), L("1", null, 20, 5, "C2"), L(null, null, 0, 3, "C3") };
        var rows = ReportEngineRules.Build(R, leaves, true, false, true, false);
        Assert.Equal(["group", "detail", "detail", "group", "detail"], rows.Select(r => r.Kind));
        Assert.Equal(30m, rows[0].Cells["rev"]);
        Assert.Equal("C2", rows[2].Cells["no"]);
        Assert.Equal("(Không A)", rows[3].Label);
        Assert.Null(rows[4].Cells["pct"]);                     // doanh thu 0 → tỷ lệ trống
    }

    [Fact]
    public void Build_single_level_summary_labels_rows()
    {
        var rows = ReportEngineRules.Build(R, [L("1", null, 10, 5), L("2", null, 20, 5)], true, false, false, true);
        Assert.Equal(["row", "row", "total"], rows.Select(r => r.Kind));
        Assert.Equal("A2", rows[1].Label);
    }

    [Fact]
    public void Build_empty_gives_zero_total()
    {
        var rows = ReportEngineRules.Build(R, [], true, false, false, true);
        var t = Assert.Single(rows);
        Assert.Equal(0m, t.Cells["rev"]);
        Assert.Null(t.Cells["pct"]);
    }

    [Fact]
    public void Validate_sort_and_top()
    {
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { Sort = "zz" }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q() with { Sort = "rev", Top = 5 }));      // top cần cộng nhóm
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { Top = 5 }));                 // top cần chỉ tiêu sắp
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { Sort = "rev", Top = 0 }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { Sort = "rev", Top = ReportEngineRules.MaxTop + 1 }));
        ReportEngineRules.Validate(R, Q("a") with { Sort = "pct", Top = 3 });
        Assert.Equal("pct", ReportEngineRules.Order(R, Q("a") with { Sort = "pct" }).Sort!.Code);
        Assert.Null(ReportEngineRules.Order(R, Q("a")).Sort);
    }

    [Fact]
    public void Build_sorts_groups_and_subgroups_by_measure()
    {
        var leaves = new[] { L("1", "x", 100, 60), L("1", "y", 150, 50), L("2", "x", 300, 100), L(null, "x", 50, 0) };
        var rows = ReportEngineRules.Build(R, leaves, true, true, false, true, new(R.Measures[0], true, null));
        Assert.Equal(["A2", "Bx", "A1", "By", "Bx", "(Không A)", "Bx", "TỔNG CỘNG"], rows.Select(r => r.Label));
        // tăng dần theo tỷ lệ tính lại: A1 = 56 %, A2 = 66,67 %, (Không A) = 100 %
        rows = ReportEngineRules.Build(R, [L("1", null, 250, 110), L("2", null, 300, 100), L(null, null, 50, 0)], true, false, false, false,
            new(R.Measures[2], false, null));
        Assert.Equal(["A1", "A2", "(Không A)"], rows.Select(r => r.Label));
        // không cộng nhóm: sắp từng dòng; ô trống (doanh thu 0 → tỷ lệ trống) luôn cuối
        rows = ReportEngineRules.Build(R, [L(null, null, 0, 1, "C0"), L(null, null, 10, 1, "C1"), L(null, null, 10, 5, "C2")], false, false, true, false,
            new(R.Measures[2], true, null));
        Assert.Equal(["C1", "C2", "C0"], rows.Select(r => r.Cells["no"]));
    }

    [Fact]
    public void Build_top_n_merges_rest_and_keeps_total()
    {
        var leaves = new[] { L("1", null, 10, 0, "a"), L("2", null, 30, 0, "b"), L("3", null, 20, 0, "c"), L("3", null, 5, 0, "d"), L("4", null, 1, 0, "e") };
        var rows = ReportEngineRules.Build(R, leaves, true, false, true, true, new(R.Measures[0], true, 2));
        Assert.Equal(["group", "detail", "group", "detail", "detail", "other", "total"], rows.Select(r => r.Kind));
        Assert.Equal("A2", rows[0].Label);
        Assert.Equal(25m, rows[2].Cells["rev"]);
        Assert.Equal("Các nhóm còn lại (2 nhóm)", rows[5].Label);
        Assert.Equal(11m, rows[5].Cells["rev"]);
        Assert.Equal(66m, rows[^1].Cells["rev"]);
        // N không nhỏ hơn số nhóm → không có dòng gộp
        rows = ReportEngineRules.Build(R, leaves, true, false, false, false, new(R.Measures[0], true, 4));
        Assert.DoesNotContain(rows, r => r.Kind == "other");
    }

    [Fact]
    public void Aggregate_groups_loader_rows_nulls_last()
    {
        var dims = R.Dims;
        var data = new List<Dictionary<string, object?>>
        {
            new() { ["b.a"] = "2", ["b.a_name"] = "Hai", ["b.rev"] = 5m, ["b.cost"] = 1m },
            new() { ["b.a"] = null, ["b.a_name"] = null, ["b.rev"] = 7m, ["b.cost"] = 0m },
            new() { ["b.a"] = "1", ["b.a_name"] = "Một", ["b.rev"] = 3m, ["b.cost"] = 1m },
            new() { ["b.a"] = "2", ["b.a_name"] = "Hai", ["b.rev"] = 4m, ["b.cost"] = 2m },
        };
        var leaves = ReportEngineRules.Aggregate(R, data, dims[0], null, false);
        Assert.Equal(["1", "2", null], leaves.Select(l => l.K1));
        Assert.Equal(9m, leaves[1].Values["rev"]);
        Assert.Equal("(Không A)", leaves[2].L1);
        Assert.Equal(4, ReportEngineRules.Aggregate(R, data, dims[0], null, true).Count);
    }

    [Fact]
    public void BuildSql_groups_filters_and_limits()
    {
        var fv = new Dictionary<string, object?> { ["partner"] = 3, ["account"] = "511", ["kind"] = "SO" };
        var sql = ReportEngineEndpoints.BuildSql(R, fv, R.Dims[0], R.Dims[1], false);
        Assert.Contains("group by 1, 3", sql);
        Assert.Contains("b.partner_id = @f_partner", sql);
        Assert.Contains("b.account like @f_account || '%'", sql);
        Assert.Contains("coalesce(sum(b.rev), 0)", sql);
        Assert.Contains($"limit {ReportEngineRules.MaxRows + 1}", sql);
        var det = ReportEngineEndpoints.BuildSql(R, new Dictionary<string, object?>(), null, null, true);
        Assert.DoesNotContain("group by", det);
        Assert.DoesNotContain("where", det);
        Assert.Contains("b.no as c_no", det);
        Assert.Contains(", b.no\nlimit", det);
    }

    [Fact]
    public void Sources_are_in_catalog_and_wellformed()
    {
        Assert.Equal(10, ReportEngineSources.All.Length);
        foreach (var r in ReportEngineSources.All)
        {
            var def = ReportCatalog.Find(r.Code);
            Assert.NotNull(def);
            Assert.Equal(r.Title, def!.Name);
            Assert.Equal([$"/report-engine/{r.Code}/run"], def.Routes);
            Assert.True(r.Loader is not null || r.Sql.Contains("@companyId"), r.Code);
            Assert.Equal(r.Dims.Length, r.Dims.Select(d => d.Code).Distinct().Count());
            Assert.Contains(r.DefaultGroup1, r.Dims.Select(d => d.Code));
            Assert.All(r.Measures, m => Assert.True(m.Sum is not null ^ m.Calc is not null, $"{r.Code}.{m.Code}"));
            Assert.Equal(r.DraftOption, r.Loader is null && r.Sql.Contains("@draft"));
        }
    }
}
