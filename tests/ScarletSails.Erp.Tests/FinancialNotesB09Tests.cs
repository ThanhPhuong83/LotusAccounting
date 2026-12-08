using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>B09: bảng biến động vốn chủ sở hữu nhiều cột, phần lời và kết xuất theo mẫu.</summary>
public class FinancialNotesB09Tests
{
    private static NoteInput Input(FsBalance[] start, FsBalance[] end, NoteMovement[] moves)
        => new(new Dictionary<string, string>(), new Dictionary<int, string>(), start, end, moves, []);

    [Fact]
    public void Equity_changes_split_by_component_and_profit()
    {
        // Đầu kỳ: vốn góp 1.000, LNST 200. Trong kỳ: góp thêm 500 (tiền), lãi 300 (911), chia lợi nhuận 100 (338),
        // chuyển 4211 → 4212 (cùng cột, không tính).
        FsBalance[] start = [new("411", null, -1000), new("4212", null, -200)];
        FsBalance[] end = [new("411", null, -1500), new("4211", null, -200), new("4212", null, -200)];
        NoteMovement[] moves =
        [
            new("411", "1121", false, 0, 500),
            new("4212", "911", true, 0, 300),
            new("4212", "3388", false, 100, 0),
            new("4212", "4211", false, 200, 0), new("4211", "4212", false, 0, 200),
        ];
        var s = FinancialNotes.EquityChanges(Input(start, end, moves));
        Assert.Equal(["Vốn góp của chủ sở hữu", "LNST chưa phân phối", "Cộng"], s.Columns);
        decimal?[] Row(string label) => s.Rows.Single(r => r.Label == label).Values;
        Assert.Equal([1000m, 200m, 1200m], Row("Số dư đầu kỳ này"));
        Assert.Equal([500m, 0m, 500m], Row("Tăng vốn, tăng khác"));
        Assert.Equal([0m, 300m, 300m], Row("Lãi"));
        Assert.Equal([0m, 100m, 100m], Row("Giảm vốn, giảm khác"));
        Assert.Equal([1500m, 400m, 1900m], Row("Số dư cuối kỳ này"));
        // Đầu kỳ + tăng + lãi − giảm − lỗ = cuối kỳ cho từng cột.
        for (var c = 0; c < s.Columns.Length; c++)
            Assert.Equal(Row("Số dư cuối kỳ này")[c], Row("Số dư đầu kỳ này")[c] + Row("Tăng vốn, tăng khác")[c] + Row("Lãi")[c]
                - Row("Giảm vốn, giảm khác")[c] - Row("Lỗ")[c]);
    }

    [Fact]
    public void Equity_changes_add_prior_year_block_when_given()
    {
        FsBalance[] prevStart = [new("411", null, -800)];
        FsBalance[] prevEnd = [new("411", null, -1000), new("4212", null, -50)];
        NoteMovement[] prevMoves = [new("411", "1121", false, 0, 200), new("4212", "911", true, 0, 50)];
        var input = new NoteInput(new Dictionary<string, string>(), new Dictionary<int, string>(), prevEnd, prevEnd, [], prevMoves, prevStart, prevEnd);
        var s = FinancialNotes.EquityChanges(input);
        Assert.Equal(12, s.Rows.Count);
        Assert.Equal("Số dư đầu cùng kỳ năm trước", s.Rows[0].Label);
        Assert.Equal([800m, 0m, 800m], s.Rows[0].Values);
        Assert.Equal([200m, 0m, 200m], s.Rows[1].Values);
        Assert.Equal([0m, 50m, 50m], s.Rows[2].Values);
        Assert.Equal([1000m, 50m, 1050m], s.Rows[5].Values);
        Assert.Equal(s.Rows[5].Values, s.Rows[6].Values); // cuối năm trước = đầu kỳ này
    }

    [Fact]
    public void Export_renders_excel_and_pdf_with_text_parts()
    {
        var sections = FinancialNotes.Build(Input([new("1111", null, 50), new("411", null, -50)], [new("1111", null, 80), new("411", null, -80)],
            [new("1111", "411", false, 30, 0), new("411", "1111", false, 0, 30)]));
        var texts = FinancialNotes.TextParts.Select(p => new NoteText(p.Key, p.No, p.Title, FinancialNotes.DefaultText(p.Key), true, p.After)).ToList();
        var doc = new NotesDocument("Công ty Thử", "Hà Nội", "0100000000", new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), texts, sections);
        var xlsx = FinancialNotesExport.Excel(doc);
        Assert.True(xlsx.Length > 1000);
        Assert.Equal((byte)'P', xlsx[0]);
        var pdf = FinancialNotesExport.PdfFile(doc);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void Money_uses_parentheses_and_dash()
    {
        Assert.Equal("(1.234)", FinancialNotesExport.Money(-1234));
        Assert.Equal("-", FinancialNotesExport.Money(0));
        Assert.Equal("", FinancialNotesExport.Money(null));
    }
}
