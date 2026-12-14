using System.Text.Json;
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

    [Theory]
    [InlineData("year", "2026-01-01", "2026-03-31", "2025-01-01", "2025-03-31")]
    [InlineData("year", "2025-03-01", "2025-02-28", "2024-03-01", "2024-02-29")]   // chỉ để kiểm cuối tháng 2 (Validate chặn từ > đến)
    [InlineData("year", "2024-02-29", "2024-02-29", "2023-02-28", "2023-02-28")]
    [InlineData("prev", "2026-04-01", "2026-06-30", "2026-01-01", "2026-03-31")]   // trọn quý → quý trước
    [InlineData("prev", "2026-03-01", "2026-03-31", "2026-02-01", "2026-02-28")]   // trọn tháng → tháng trước (không theo số ngày)
    [InlineData("prev", "2026-01-01", "2026-12-31", "2025-01-01", "2025-12-31")]
    [InlineData("prev", "2026-03-10", "2026-03-19", "2026-02-28", "2026-03-09")]   // không trọn tháng → lùi đúng 10 ngày
    public void Compare_period(string mode, string f, string t, string ef, string et)
    {
        var (pf, pt) = EngineCompare.Period(mode, DateTime.Parse(f), DateTime.Parse(t));
        Assert.Equal(DateTime.Parse(ef), pf);
        Assert.Equal(DateTime.Parse(et), pt);
    }

    [Fact]
    public void Validate_compare()
    {
        var month = R with { Dims = [.. R.Dims, new("month", "Tháng", "b.m", "b.m", "", Time: true)] };
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { Compare = "xx", CompareMeasure = "rev" }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q() with { Compare = "year", CompareMeasure = "rev" }));            // cần cộng nhóm
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a", detail: true) with { Compare = "year", CompareMeasure = "rev" }));
        ReportEngineRules.Validate(month, Q("a", "month") with { Compare = "year", CompareMeasure = "rev" });                                 // tháng: cùng kỳ năm trước được
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(month, Q("a", "month") with                                           // kỳ bắt đầu khác ngày → không ghép tháng
            { Compare = "custom", CompareMeasure = "rev", CompareFrom = new DateTime(2025, 1, 15), CompareTo = new DateTime(2025, 12, 31) }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { Compare = "year" }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { Compare = "year", CompareMeasure = "zz" }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { CompareMeasure = "rev" }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { Sort = "cmp_diff" }));                                 // cột so sánh cần so sánh
        var q = Q("a") with { Compare = "prev", CompareMeasure = "rev", Sort = "cmp_diff" };
        ReportEngineRules.Validate(R, q);
        Assert.Equal("cmp_diff", ReportEngineRules.Order(R, q).Sort!.Code);
        Assert.Equal(["cmp", "cmp_diff", "cmp_pct"], ReportEngineRules.CompareColumns(R, q).Select(c => c.Code));
        Assert.Equal(["cmp", "cmp_diff"], ReportEngineRules.CompareColumns(R, q with { CompareMeasure = "pct" }).Select(c => c.Code)); // tỷ lệ: điểm %, không %
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { CompareMeasure = "pct", Sort = "cmp_pct" }));
    }

    [Fact]
    public void Compare_custom_period()
    {
        var q = Q("a") with { Compare = "custom", CompareMeasure = "rev", CompareFrom = new DateTime(2025, 7, 1), CompareTo = new DateTime(2025, 9, 30) };
        ReportEngineRules.Validate(R, q);
        var cmp = ReportEngineRules.Compare(R, q)!;
        Assert.Equal((new DateTime(2025, 7, 1), new DateTime(2025, 9, 30)), (cmp.From, cmp.To));                       // đúng kỳ nhập, khác độ dài kỳ này vẫn được
        Assert.Equal("Kỳ so sánh", cmp.PeriodLabel);
        Assert.EndsWith("kỳ so sánh", ReportEngineRules.CompareColumns(R, q)[0].Label);
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { CompareFrom = null }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { CompareTo = null }));
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { CompareFrom = new DateTime(2025, 10, 1) }));  // từ > đến
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { Compare = "year" }));                          // ngày chỉ cho kỳ tự chọn
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, Q("a") with { CompareFrom = new DateTime(2025, 7, 1) })); // chưa chọn kỳ so sánh
    }

    [Fact]
    public void Merge_and_build_compare_columns()
    {
        var cur = new[] { L("1", null, 120, 60), L("2", null, 50, 50) };
        var prev = new[] { L("1", null, 100, 40), L("3", null, 30, 10) };
        var leaves = ReportEngineRules.Merge(cur, prev);
        Assert.Equal(["1", "2", "3"], leaves.Select(l => l.K1));
        Assert.Equal(0m, leaves[2].Values["rev"]);                 // nhóm chỉ có ở kỳ so sánh
        Assert.Equal(30m, leaves[2].Values["~rev"]);
        var q = Q("a") with { Compare = "year", CompareMeasure = "rev" };
        var cmp = ReportEngineRules.Compare(R, q)!;
        var rows = ReportEngineRules.Build(R, leaves, true, false, false, true, null, cmp);
        Assert.Equal(100m, rows[0].Cells["cmp"]);
        Assert.Equal(20m, rows[0].Cells["cmp_diff"]);
        Assert.Equal(20m, rows[0].Cells["cmp_pct"]);
        Assert.Null(rows[1].Cells["cmp_pct"]);                     // kỳ so sánh 0 → không có %
        Assert.Equal(-100m, rows[2].Cells["cmp_pct"]);
        Assert.Equal(130m, rows[^1].Cells["cmp"]);
        Assert.Equal(30.77m, rows[^1].Cells["cmp_pct"]);           // 170 so 130
        // so sánh chỉ tiêu tỷ lệ: tính lại từ tổng kỳ so sánh, chênh lệch là điểm %
        var pc = ReportEngineRules.Build(R, leaves, true, false, false, true, null, ReportEngineRules.Compare(R, q with { CompareMeasure = "pct" }));
        Assert.Equal(60m, pc[0].Cells["cmp"]);                     // (100 − 40) / 100
        Assert.Equal(-10m, pc[0].Cells["cmp_diff"]);               // 50 % − 60 %
        Assert.Null(pc[0].Cells["cmp_pct"]);
        // sắp theo chênh lệch giảm dần
        var sorted = ReportEngineRules.Build(R, leaves, true, false, false, false, ReportEngineRules.Order(R, q with { Sort = "cmp_diff" }), cmp);
        Assert.Equal(["A2", "A1", "A3"], sorted.Select(r => r.Label));
    }

    [Fact]
    public void Compare_by_month_shifts_keys()
    {
        var q = Q("month") with { From = new DateTime(2026, 1, 1), To = new DateTime(2026, 3, 31) };
        Assert.Equal(12, ReportEngineRules.CompareMonthShift(q with { Compare = "year" }));
        Assert.Equal(3, ReportEngineRules.CompareMonthShift(q with { Compare = "prev" }));                                // quý trước: 10 ↔ 1
        Assert.Equal(14, ReportEngineRules.CompareMonthShift(q with { Compare = "custom", CompareFrom = new DateTime(2024, 11, 1), CompareTo = new DateTime(2025, 1, 31) }));
        Assert.Null(ReportEngineRules.CompareMonthShift(q with { Compare = "custom", CompareFrom = new DateTime(2025, 1, 2), CompareTo = new DateTime(2025, 3, 31) }));
        Assert.Null(ReportEngineRules.CompareMonthShift(q with { From = new DateTime(2026, 1, 10), To = new DateTime(2026, 1, 19), Compare = "prev" })); // 31/12 ≠ 10
        Assert.Equal(12, ReportEngineRules.CompareMonthShift(q with { From = new DateTime(2024, 2, 29), To = new DateTime(2024, 3, 31), Compare = "year" })); // 29/02
        var shifted = ReportEngineRules.ShiftMonths([new("2025-11", "Tháng 11/2025", "x", "X", new() { ["rev"] = 5 }), new(null, "(Không ngày)", "2025-12", "T", new())],
            true, true, 3);
        Assert.Equal(("2026-02", "Tháng 02/2026", "x"), (shifted[0].K1, shifted[0].L1, shifted[0].K2));               // cấp 2 không đúng dạng → giữ
        Assert.Equal((null, "2026-03", "Tháng 03/2026"), (shifted[1].K1, shifted[1].K2, shifted[1].L2));               // trống giữ trống
        // ghép: tháng chỉ có ở kỳ so sánh hiện với nhãn tháng của kỳ này
        var leaves = ReportEngineRules.Merge([new("2026-01", "Tháng 01/2026", null, null, new() { ["rev"] = 10, ["cost"] = 0 })],
            ReportEngineRules.ShiftMonths([new("2025-01", "Tháng 01/2025", null, null, new() { ["rev"] = 8, ["cost"] = 0 }),
                                           new("2025-02", "Tháng 02/2025", null, null, new() { ["rev"] = 4, ["cost"] = 0 })], true, false, 12));
        Assert.Equal([("2026-01", 10m, 8m), ("2026-02", 0m, 4m)], leaves.Select(l => (l.K1, l.Values["rev"], l.Values["~rev"])));
        Assert.Equal("Tháng 02/2026", leaves[1].L1);
    }

    [Fact]
    public void Check_filters_follow_report_filters()
    {
        var (v, st, p) = ReportEngineRules.CheckFilters(R, new Dictionary<string, object?> { ["partner"] = 5, ["account"] = "511", ["kind"] = "SO" });
        Assert.Contains("v.partner_id = @c_partner", v);
        Assert.Contains("l.debit_account like @c_account || '%'", v);
        Assert.DoesNotContain("kind", v);                                                   // lọc dạng chọn không có trên chứng từ
        Assert.Equal("", st);                                                              // không lọc mặt hàng / kho → dòng kho không lọc
        Assert.Equal(new Dictionary<string, object?> { ["c_partner"] = 5, ["c_account"] = "511" }, p);
        var none = ReportEngineRules.CheckFilters(R, new Dictionary<string, object?> { ["partner"] = null, ["kind"] = "SO" });
        Assert.Equal(("", "", 0), (none.Voucher, none.Stock, none.Params.Count));
        var f = new EngineCheckFacts(new(2026, 1, 1), new(2026, 12, 31), false, 2, 100m, null, 0, false, null, 0, [], 0, null, Filtered: true);
        Assert.EndsWith("(theo điều kiện lọc)", ReportEngineRules.Check(R with { Checks = EngineCheck.Drafts }, f).Single(i => i.Key == "drafts").Title);
    }

    [Fact]
    public void Csv_fields_and_columns()
    {
        Assert.Equal("7050000", ReportEngineCsv.Field(7050000.0000m, "money"));
        Assert.Equal("-12.5", ReportEngineCsv.Field(-12.50m, "number"));
        Assert.Equal("2026-03-05", ReportEngineCsv.Field(new DateTime(2026, 3, 5), "date"));
        Assert.Equal("", ReportEngineCsv.Field(null, null));
        using var doc = JsonDocument.Parse("""[1234.5000, "2026-03-05T00:00:00", "a,b", "=SUM(A1)", "-x", "say \"hi\"", null, " pad"]""");
        var e = doc.RootElement.EnumerateArray().ToList();
        Assert.Equal("1234.5", ReportEngineCsv.Field(e[0], "money"));
        Assert.Equal("2026-03-05", ReportEngineCsv.Field(e[1], "date"));
        Assert.Equal("\"a,b\"", ReportEngineCsv.Field(e[2], null));
        Assert.Equal("'=SUM(A1)", ReportEngineCsv.Field(e[3], null));                  // chặn công thức bảng tính
        Assert.Equal("'-x", ReportEngineCsv.Field(e[4], null));
        Assert.Equal("\"say \"\"hi\"\"\"", ReportEngineCsv.Field(e[5], null));
        Assert.Equal("", ReportEngineCsv.Field(e[6], "money"));
        Assert.Equal("\" pad\"", ReportEngineCsv.Field(e[7], null));
        var vn = ReportEngineCsv.CsvStyle.ExcelVn;                                        // Excel máy vùng Việt Nam: ; + dấu phẩy thập phân + dd/MM/yyyy
        Assert.Equal("1234,5", ReportEngineCsv.Field(1234.50m, "money", vn));
        Assert.Equal("-0,25", ReportEngineCsv.Field(e[0].GetDecimal() * 0 - 0.25m, "number", vn));
        Assert.Equal("05/03/2026", ReportEngineCsv.Field(e[1], "date", vn));
        Assert.Equal("a,b", ReportEngineCsv.Field(e[2], null, vn));                         // dấu phẩy không cần bọc nháy khi phân cách ;
        Assert.Equal("\"a;b\"", ReportEngineCsv.Text("a;b", vn));
        Assert.Same(vn, ReportEngineCsv.CsvStyle.Parse("excel-vn"));
        Assert.Same(ReportEngineCsv.CsvStyle.Standard, ReportEngineCsv.CsvStyle.Parse(null));
        Assert.Throws<ErpException>(() => ReportEngineCsv.CsvStyle.Parse("tab"));
        Assert.Equal("Nhóm cấp 2", ReportEngineCsv.KindLabel("group", 2));
        Assert.Equal("Tổng cộng", ReportEngineCsv.KindLabel("total", 0));

        var cols = ReportEngineCsv.FlatColumns(R, []);
        Assert.Equal(["no", "rev", "cost", "pct"], cols.Select(c => c.Code));
        Assert.Equal(("Số", "money", "number"), (cols[0].Title, cols[1].Type, cols[3].Type));
        Assert.Equal(["cost", "no"], ReportEngineCsv.FlatColumns(R, ["label", "cost", "cmp_diff.rev", "no"]).Select(c => c.Code));   // cột nhóm / so sánh bỏ qua
        Assert.Throws<ErpException>(() => ReportEngineCsv.FlatColumns(R, ["zz"]));
        Assert.Throws<ErpException>(() => ReportEngineCsv.FlatColumns(R, ["rev", "rev"]));
        Assert.Throws<ErpException>(() => ReportEngineCsv.FlatColumns(R, ["label"]));

        Assert.True(ReportEngineCsv.Streamable(R, null, null, EngineOrder.None));
        Assert.False(ReportEngineCsv.Streamable(R, R.Dims[0], null, EngineOrder.None));
        Assert.False(ReportEngineCsv.Streamable(R, null, null, new EngineOrder(R.Measures[0], true, null)));
    }

    [Fact]
    public void Csv_pack_zips_above_threshold()
    {
        var tmp = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tmp, new string('a', 2 * 1024 * 1024));
            var (raw, ext) = ReportEngineCsv.Pack(tmp, "x", 20);
            Assert.Equal(("csv", 2 * 1024 * 1024), (ext, raw.Length));
            var (zip, ext2) = ReportEngineCsv.Pack(tmp, "Doanh số", 1);
            Assert.Equal("zip", ext2);
            using var za = new System.IO.Compression.ZipArchive(new MemoryStream(zip));
            Assert.Equal("Doanh số.csv", Assert.Single(za.Entries).FullName);
            Assert.Equal("csv", ReportEngineCsv.Pack(tmp, "x", 0).Ext);                    // 0 = không nén
        }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void Column_prefs_keep_known_codes()
    {
        var (h, o) = ReportEngineRules.ColumnPrefs(R, ["cost", "zz", "cost", null, "no"], ["pct", "rev", "old", "pct"]);
        Assert.Equal(["cost", "no"], h);                 // bỏ mã lạ, trùng, null; cột chi tiết được
        Assert.Equal(["pct", "rev"], o);
        Assert.Equal((0, 0), (ReportEngineRules.ColumnPrefs(R, null, null).Hidden.Length, ReportEngineRules.ColumnPrefs(R, [], []).Order.Length));
        Assert.Throws<ErpException>(() => ReportEngineRules.ColumnPrefs(R, ["rev", "cost", "pct"], []));   // phải còn một chỉ tiêu
    }

    [Fact]
    public void Compare_several_measures()
    {
        var leaves = ReportEngineRules.Merge([L("1", null, 120, 60), L("2", null, 50, 50)], [L("1", null, 100, 40), L("3", null, 30, 10)]);
        var q = Q("a") with { Compare = "year", CompareMeasure = "rev, pct" };
        ReportEngineRules.Validate(R, q);
        var cmp = ReportEngineRules.Compare(R, q)!;
        Assert.Equal(["rev", "pct"], cmp.Measures.Select(m => m.Code));
        // chỉ tiêu đầu giữ mã cũ, chỉ tiêu sau có hậu tố; tên cột chênh lệch ghi kèm chỉ tiêu
        var groups = ReportEngineRules.CompareColumnGroups(R, q);
        Assert.Equal(["cmp", "cmp_diff", "cmp_pct"], groups[0].Columns.Select(c => c.Code));
        Assert.Equal(["cmp.pct", "cmp_diff.pct"], groups[1].Columns.Select(c => c.Code));   // tỷ lệ: không có cột %
        Assert.Equal(["Doanh thu cùng kỳ năm trước", "Chênh lệch doanh thu", "% tăng / giảm doanh thu"], groups[0].Columns.Select(c => c.Label));
        Assert.Equal("Chênh lệch % lãi (điểm %)", groups[1].Columns[1].Label);
        Assert.Equal(("SL nhập", "giá trị xuất", ""), (EngineCompare.InText("SL nhập"), EngineCompare.InText("Giá trị xuất"), EngineCompare.InText("")));
        var rows = ReportEngineRules.Build(R, leaves, true, false, false, true, null, cmp);
        Assert.Equal((100m, 20m, 60m, -10m), ((decimal)rows[0].Cells["cmp"]!, (decimal)rows[0].Cells["cmp_diff"]!, (decimal)rows[0].Cells["cmp.pct"]!,
            (decimal)rows[0].Cells["cmp_diff.pct"]!));
        // sắp theo cột so sánh của chỉ tiêu thứ hai
        var o = ReportEngineRules.Order(R, q with { Sort = "cmp_diff.pct" });
        Assert.Equal("cmp_diff.pct", o.Sort!.Code);
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { Sort = "cmp_pct.pct" }));        // tỷ lệ không có cột %
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { CompareMeasure = "rev,rev" }));   // trùng
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { CompareMeasure = "rev,zz" }));    // lạ
        Assert.Throws<ErpException>(() => ReportEngineRules.Validate(R, q with { CompareMeasure = " , " }));       // rỗng
    }

    [Fact]
    public void ParseRequest_reads_any_source()
    {
        var a = new Dictionary<string, string?> { ["from"] = "2026-01-01", ["to"] = "2026-03-31", ["group1"] = "a", ["detail"] = "true", ["top"] = "5",
            ["sort"] = " rev ", ["f_partner"] = "7" };
        var q = ReportEngineEndpoints.ParseRequest(R, k => a.GetValueOrDefault(k));
        Assert.Equal(new DateTime(2026, 3, 31), q.To);
        Assert.True(q.Detail); Assert.True(q.Total); Assert.True(q.Desc);
        Assert.Equal(5, q.Top); Assert.Equal("rev", q.Sort); Assert.Equal("7", q.Filters["partner"]);
        Assert.Throws<ErpException>(() => ReportEngineEndpoints.ParseRequest(R, k => k == "from" ? null : a.GetValueOrDefault(k)));
        Assert.Throws<ErpException>(() => ReportEngineEndpoints.ParseRequest(R, k => k == "top" ? "x" : a.GetValueOrDefault(k)));
        Assert.Throws<ErpException>(() => ReportEngineEndpoints.ParseRequest(R, k => k == "detail" ? "có" : a.GetValueOrDefault(k)));
    }

    private static ReportEngineEndpoints.EngineRun Run(EngineRequest q, bool detail, EngineCompare? cmp, List<EngineRow> rows)
        => new(q, q.Group1 is null ? null : R.Dims[0], null, detail, EngineOrder.None, cmp, rows, false);

    [Fact]
    public void Export_columns_follow_web_choice_and_defaults()
    {
        var leaves = new[] { L("1", null, 120, 60, "C1"), L(null, null, 10, 5, "C2") };
        var det = Run(Q("a", detail: true), true, null, ReportEngineRules.Build(R, leaves, true, false, true, true));
        using (var e = ReportEngineExport.Request(R, det, [], "DOANH SỐ", "Từ…", null, "ds 2026"))
        {
            Assert.Equal(["Chiều A", "Số", "Doanh thu", "Giá vốn", "% lãi"], e.Request.Columns.Select(c => c.Title));
            Assert.Equal(["money", "money", "number"], e.Request.Columns.Skip(2).Select(c => c.Type));
            Assert.Equal("A1", e.Request.Rows[0][0].GetString());
            Assert.Equal("      ", e.Request.Rows[1][0].GetString());                 // dòng chi tiết thụt lề
            Assert.Equal("C1", e.Request.Rows[1][1].GetString());
            Assert.Equal(JsonValueKind.Null, e.Request.Rows[0][1].ValueKind);             // dòng nhóm không có cột chi tiết
            Assert.Equal(130m, e.Request.Rows[^1][2].GetDecimal());
            Assert.Equal("ds 2026", e.FileName);
        }
        // web chọn thứ tự / ẩn cột; cột chi tiết khi không hiện chi tiết bị bỏ qua; mã lạ / trùng → lỗi
        var sum = Run(Q("a"), false, null, ReportEngineRules.Build(R, leaves, true, false, false, true));
        using (var e = ReportEngineExport.Request(R, sum, ["label", "cost", "no", "rev"], "T", null, "Nhóm", null))
            Assert.Equal(["Nhóm", "Giá vốn", "Doanh thu"], e.Request.Columns.Select(c => c.Title));
        Assert.Throws<ErpException>(() => ReportEngineExport.Request(R, sum, ["label", "zz"], "T", null, null, null));
        Assert.Throws<ErpException>(() => ReportEngineExport.Request(R, sum, ["rev", "rev"], "T", null, null, null));
        Assert.Throws<ErpException>(() => ReportEngineExport.Request(R, sum, ["no"], "T", null, null, null));
        // không cộng nhóm: TỔNG CỘNG ghi ở cột chi tiết đầu
        var flat = Run(Q(), true, null, ReportEngineRules.Build(R, leaves, false, false, true, true));
        using (var e = ReportEngineExport.Request(R, flat, [], "T", null, null, null))
        {
            Assert.Equal("Số", e.Request.Columns[0].Title);
            Assert.Equal("TỔNG CỘNG", e.Request.Rows[^1][0].GetString());
        }
        // so sánh kỳ: mặc định 3 cột so sánh ngay sau chỉ tiêu
        var q = Q("a") with { Compare = "year", CompareMeasure = "rev" };
        var cmp = ReportEngineRules.Compare(R, q)!;
        var cr = Run(q, false, cmp, ReportEngineRules.Build(R, ReportEngineRules.Merge(leaves, [L("1", null, 100, 0)]), true, false, false, true, null, cmp));
        using (var e = ReportEngineExport.Request(R, cr, [], "T", null, null, null))
            Assert.Equal(["Chiều A", "Doanh thu", "Doanh thu cùng kỳ năm trước", "Chênh lệch", "% tăng / giảm", "Giá vốn", "% lãi"], e.Request.Columns.Select(c => c.Title));
    }

    private static EngineCheckFacts Facts(bool draftIncluded = false, int drafts = 0, DateTime? cost = null, int outs = 0, bool fxBook = false,
        DateTime? fx = null, int fxStale = 0, int months = 0, int neg = 0)
        => new(new DateTime(2026, 1, 1), new DateTime(2026, 3, 31), draftIncluded, drafts, 1_650_000m, cost, outs, fxBook, fx, fxStale,
            Enumerable.Range(0, months).Select(i => new DateTime(2026, 1, 1).AddMonths(i)).ToList(), neg, neg > 0 ? "H1 (K1: -3)" : null);

    [Fact]
    public void Check_reports_only_declared_issues()
    {
        var all = R with { Checks = EngineCheck.Drafts | EngineCheck.Cost | EngineCheck.FxBook | EngineCheck.Periods | EngineCheck.NegativeStock, DraftOption = true };
        var ok = ReportEngineRules.Check(all, Facts());
        Assert.Equal("ok", Assert.Single(ok).Severity);
        var items = ReportEngineRules.Check(all, Facts(drafts: 2, cost: new DateTime(2026, 2, 10), outs: 5, fxBook: true, fx: new DateTime(2026, 1, 5), fxStale: 3,
            months: 8, neg: 1));
        Assert.Equal(["drafts", "cost-recalc", "fx-book", "negative-stock", "open-periods"], items.Select(i => i.Key));
        Assert.Equal(["warn", "warn", "warn", "warn", "info"], items.Select(i => i.Severity));
        Assert.Contains("1.650.000", items[0].Detail);
        Assert.Contains("Gồm chứng từ chưa ghi sổ", items[0].Detail);       // báo cáo có tuỳ chọn nháp → gợi ý
        Assert.Contains("10/02/2026", items[1].Detail);
        Assert.Contains("H1 (K1: -3)", items[3].Detail);
        Assert.Contains("và 2 tháng khác", items[4].Detail);
        Assert.Equal("gl/periods", items[4].Route);
        // gồm chứng từ nháp → chỉ lưu ý; giá xuất "bẩn" sau kỳ / không có xuất kho, tỷ giá không theo sổ → không báo
        items = ReportEngineRules.Check(all, Facts(draftIncluded: true, drafts: 2, cost: new DateTime(2026, 4, 1), outs: 5, fx: new DateTime(2026, 1, 1), fxStale: 3));
        Assert.Equal("info", Assert.Single(items).Severity);
        Assert.Empty(ReportEngineRules.Check(all, Facts(cost: new DateTime(2026, 1, 1), outs: 0)).Where(i => i.Key == "cost-recalc"));
        // báo cáo không khai kiểm tra → bỏ qua dù có số liệu
        items = ReportEngineRules.Check(R with { Checks = EngineCheck.Periods }, Facts(drafts: 2, cost: new DateTime(2026, 1, 1), outs: 3, months: 1));
        Assert.Equal(["open-periods"], items.Select(i => i.Key));
        Assert.DoesNotContain("Gồm chứng từ", ReportEngineRules.Check(R with { Checks = EngineCheck.Drafts }, Facts(drafts: 1))[0].Detail);
        Assert.Contains("không có kiểm tra", ReportEngineRules.Check(R with { Checks = EngineCheck.None }, Facts(drafts: 1))[0].Detail);
    }

    [Fact]
    public void Check_depreciation_and_allocation_not_run()
    {
        var months = Enumerable.Range(0, 8).Select(i => new DateTime(2025, 6, 1).AddMonths(i)).ToList();
        var asset = R with { Checks = EngineCheck.Depreciation | EngineCheck.FromStart };
        var it = Assert.Single(ReportEngineRules.Check(asset, Facts() with { DepMissing = months, AllocMissing = [new DateTime(2026, 1, 1)] }));
        Assert.Equal(("depreciation", "warn", "gl/period-end", 8), (it.Key, it.Severity, it.Route, it.Count));    // báo cáo TSCĐ không khai phân bổ CCDC
        Assert.Contains("06/2025, 07/2025", it.Detail);
        Assert.Contains("và 2 tháng khác", it.Detail);
        Assert.Contains("hao mòn luỹ kế", it.Detail);
        var exp = R with { Checks = EngineCheck.Depreciation | EngineCheck.Allocation };
        var items = ReportEngineRules.Check(exp, Facts() with { DepMissing = [new DateTime(2026, 2, 1)], AllocMissing = [new DateTime(2026, 1, 1)] });
        Assert.Equal(["depreciation", "allocation"], items.Select(i => i.Key));
        Assert.Contains("chi phí khấu hao chưa có", items[0].Detail);
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(exp, Facts() with { DepMissing = [], AllocMissing = null })).Severity);
        // báo cáo không khai → bỏ qua dù có tháng chưa chạy
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(R with { Checks = EngineCheck.Drafts }, Facts() with { DepMissing = months })).Severity);
        // đã chạy nhưng số liệu đổi sau đó → mục riêng, sau mục chưa chạy
        items = ReportEngineRules.Check(exp, Facts() with { DepMissing = [new DateTime(2026, 3, 1)], DepStale = [new DateTime(2026, 1, 1)],
            AllocStale = [new DateTime(2026, 2, 1)] });
        Assert.Equal(["depreciation", "depreciation-stale", "allocation-stale"], items.Select(i => i.Key));
        Assert.All(items, i => Assert.Equal(("warn", "gl/period-end"), (i.Severity, i.Route)));
        Assert.StartsWith("Tháng 01/2026 đã trích", items[1].Detail);
        Assert.Equal(["depreciation-stale"], ReportEngineRules.Check(asset, Facts() with { DepStale = [new DateTime(2026, 1, 1)], AllocStale = [new DateTime(2026, 1, 1)] })
            .Select(i => i.Key));
    }

    [Fact]
    public void Check_ledger_reconciliation()
    {
        var stock = R with { Checks = EngineCheck.StockGl };
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(stock, Facts() with { StockGaps = [new("1561", 500_000, 500_000)] })).Severity); // khớp
        var it = Assert.Single(ReportEngineRules.Check(stock, Facts() with { StockGaps = [new("1561", 500_000, 500_000), new("152", 1_000_000, 1_200_000)] }));
        Assert.Equal(("stock-gl", "warn", 1, 200_000m, "inventory/stock-by-account"), (it.Key, it.Severity, it.Count, it.Amount!.Value, it.Route));
        Assert.Contains("TK 152: kho 1.000.000, sổ cái 1.200.000 (lệch -200.000)", it.Detail);
        Assert.Contains("ngày 31/03/2026", it.Title);
        var debt = R with { Checks = EngineCheck.PartnerGl };
        it = Assert.Single(ReportEngineRules.Check(debt, Facts() with { PartnerGaps = [new("131", 2, 3_000_000), new("331", 1, 500_000)] }));
        Assert.Equal(("partner-gl", 3, 3_500_000m, "gl/summary-partner"), (it.Key, it.Count, it.Amount!.Value, it.Route));
        Assert.StartsWith("3 dòng", it.Title);
        Assert.Contains("TK 131: 2 dòng, 3.000.000 đ", it.Detail);
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(debt, Facts() with { PartnerGaps = [] })).Severity);
        // không khai → bỏ qua
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(R with { Checks = EngineCheck.Drafts },
            Facts() with { StockGaps = [new("152", 1, 2)], PartnerGaps = [new("131", 1, 1)] })).Severity);
    }

    [Fact]
    public void Check_asset_and_revenue_reconciliation()
    {
        var asset = R with { Checks = EngineCheck.AssetGl };
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(asset, Facts() with { AssetGaps = [new("2111", 900, 900), new("2141", 300, 300)] })).Severity);
        var it = Assert.Single(ReportEngineRules.Check(asset, Facts() with { AssetGaps = [new("2111", 900, 1_000), new("2141", 300, 250)] }));
        Assert.Equal(("asset-gl", "warn", 2, 150m, "assets/register"), (it.Key, it.Severity, it.Count, it.Amount!.Value, it.Route));
        Assert.Contains("TK 2111: sổ TSCĐ 900, sổ cái 1.000 (lệch -100); TK 2141: sổ TSCĐ 300, sổ cái 250 (lệch 50)", it.Detail);
        var sales = R with { Checks = EngineCheck.RevenueGl };
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(sales, Facts() with { Revenue = new(800, 1_000, 200) })).Severity); // 1.000 − 200 = 800
        it = Assert.Single(ReportEngineRules.Check(sales, Facts() with { Revenue = new(800, 1_100, 200) }));
        Assert.Equal(("revenue-gl", "info", -100m, "gl/account-ledger"), (it.Key, it.Severity, it.Amount!.Value, it.Route));
        Assert.Contains("511 1.100 − 521 200 = 900 đ (chênh -100 đ)", it.Detail);
        // không có số liệu (đang lọc) / không khai → bỏ qua
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(sales, Facts())).Severity);
        Assert.Equal("ok", Assert.Single(ReportEngineRules.Check(R with { Checks = EngineCheck.Drafts },
            Facts() with { AssetGaps = [new("2111", 1, 2)], Revenue = new(1, 2, 0) })).Severity);
    }

    [Fact]
    public void Check_covers_compare_period()
    {
        var all = R with { Checks = EngineCheck.Drafts | EngineCheck.Periods };
        var prev = Facts(drafts: 3) with { From = new DateTime(2025, 1, 1), To = new DateTime(2025, 3, 31) };
        // kỳ chính sạch, kỳ so sánh có nháp → chỉ mục kỳ so sánh (không còn "ok")
        var items = ReportEngineRules.Check(all, Facts(), prev);
        var it = Assert.Single(items);
        Assert.Equal(("cmp-drafts", "warn"), (it.Key, it.Severity));
        Assert.EndsWith("(kỳ so sánh 01/01/2025 – 31/03/2025)", it.Title);
        // cả hai kỳ có vấn đề → kỳ chính trước, kỳ so sánh sau
        Assert.Equal(["drafts", "open-periods", "cmp-drafts"], ReportEngineRules.Check(all, Facts(drafts: 1, months: 1), prev).Select(i => i.Key));
        // hai kỳ đều sạch → một mục ok ghi đã xét kỳ so sánh; không so sánh → như cũ
        it = Assert.Single(ReportEngineRules.Check(all, Facts(), prev with { Drafts = 0 }));
        Assert.Equal("ok", it.Severity);
        Assert.Contains("Đã xét cả kỳ so sánh 01/01/2025 – 31/03/2025", it.Detail);
        Assert.Equal(ReportEngineRules.Check(all, Facts(drafts: 1)).Select(i => i.Title), ReportEngineRules.Check(all, Facts(drafts: 1), null).Select(i => i.Title));
        // kỳ so sánh cho kiểm tra: không cần chỉ tiêu; sai tham số vẫn báo
        var q = Q() with { From = new DateTime(2026, 3, 1), To = new DateTime(2026, 3, 31), Compare = "prev" };
        Assert.Equal((new DateTime(2026, 2, 1), new DateTime(2026, 2, 28)), ReportEngineRules.ComparePeriod(q));
        Assert.Null(ReportEngineRules.ComparePeriod(Q()));
        Assert.Throws<ErpException>(() => ReportEngineRules.ComparePeriod(q with { Compare = "custom" }));
        Assert.Throws<ErpException>(() => ReportEngineRules.ComparePeriod(q with { Compare = "xx" }));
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
            Assert.Equal([$"/report-engine/{r.Code}/run", $"/report-engine/{r.Code}/xlsx", $"/report-engine/{r.Code}/check"], def.Routes);
            Assert.True(r.Loader is not null || r.Sql.Contains("@companyId"), r.Code);
            Assert.Equal(r.Dims.Length, r.Dims.Select(d => d.Code).Distinct().Count());
            Assert.Contains(r.DefaultGroup1, r.Dims.Select(d => d.Code));
            Assert.All(r.Measures, m => Assert.True(m.Sum is not null ^ m.Calc is not null, $"{r.Code}.{m.Code}"));
            Assert.Equal(r.DraftOption, r.Loader is null && r.Sql.Contains("@draft"));
        }
    }
}
