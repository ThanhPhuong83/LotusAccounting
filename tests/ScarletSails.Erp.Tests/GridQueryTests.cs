using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class GridQueryTests
{
    private sealed record R(string No, DateTime? Date, string? Name, decimal Debit, bool Flag);

    private static readonly GridColumn<R>[] Cols =
    [
        new("no", "text", r => r.No), new("date", "date", r => r.Date), new("name", "text", r => r.Name),
        new("debit", "money", r => r.Debit, true), new("flag", "bool", r => r.Flag),
    ];

    private static readonly List<R> Rows =
    [
        new("HD10", new DateTime(2026, 3, 5), "Công ty Đông Á", 1_500_000, true),
        new("HD2", new DateTime(2026, 3, 1), "Cty Hoa Mai", 0, false),
        new("PT1", new DateTime(2026, 4, 2), null, 250_000.5m, false),
        new("HD3", null, "đông lạnh", 10_000_000, true),
    ];

    private static GridQuery Q(int page = 0, int size = 100, string? sort = null, int dir = 1, params (string, string)[] f)
        => new(page, size, sort, dir, f.ToDictionary(x => x.Item1, x => x.Item2));

    [Fact]
    public void Filters_like_the_web_grid_unaccented_text_and_number_operators()
    {
        Assert.Equal(["HD10", "HD3"], Q(f: ("name", "dong")).Apply(Rows, Cols).Rows.Select(r => r.No));      // không dấu, đ → d
        Assert.Equal(["HD10", "HD3"], Q(f: ("debit", ">= 1.500.000")).Apply(Rows, Cols).Rows.Select(r => r.No));
        Assert.Equal(["HD2"], Q(f: ("debit", "=0")).Apply(Rows, Cols).Rows.Select(r => r.No));
        Assert.Equal(["HD10"], Q(f: ("debit", "1.500")).Apply(Rows, Cols).Rows.Select(r => r.No));            // chữ hiển thị "1.500.000"
        Assert.DoesNotContain(Q(f: ("debit", "0")).Apply(Rows, Cols).Rows, r => r.Debit == 0);                // tiền 0 hiển thị trống
        Assert.Equal(["HD10", "HD2"], Q(f: ("date", "/03/2026")).Apply(Rows, Cols).Rows.Select(r => r.No));
        Assert.Equal(["HD10", "HD3"], Q(f: ("flag", "x")).Apply(Rows, Cols).Rows.Select(r => r.No));
        Assert.Equal(["HD10", "HD3"], Q(f: [("name", "ĐÔNG"), ("no", "hd")]).Apply(Rows, Cols).Rows.Select(r => r.No));
    }

    [Fact]
    public void Sorts_naturally_pages_and_totals_cover_all_filtered_rows()
    {
        Assert.Equal(["HD2", "HD3", "HD10", "PT1"], Q(sort: "no").Apply(Rows, Cols).Rows.Select(r => r.No));
        Assert.Equal(["HD3", "HD10", "PT1", "HD2"], Q(sort: "debit", dir: -1).Apply(Rows, Cols).Rows.Select(r => r.No));
        var p = Q(page: 1, size: 2, sort: "no").Apply(Rows, Cols);
        Assert.Equal(["HD10", "PT1"], p.Rows.Select(r => r.No));
        Assert.Equal(4, p.Total);
        Assert.Equal(11_750_000.5m, p.Totals["debit"]);
        var f = Q(page: 0, size: 1, f: ("no", "HD")).Apply(Rows, Cols);
        Assert.Equal((1, 3, 11_500_000m), (f.Rows.Count, f.Total, f.Totals["debit"]));
        Assert.Equal("250.000,5", GridQuery.Text(new GridColumn<R>("d", "money", r => r.Debit, Decimals: 2), Rows[2]));
        Assert.Equal("dong a", GridQuery.Plain("Đông Á"));
    }
}
