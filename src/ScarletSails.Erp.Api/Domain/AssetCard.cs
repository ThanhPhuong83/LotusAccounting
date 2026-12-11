using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Thẻ tài sản cố định (mẫu S23-DN): diễn biến nguyên giá (ghi tăng, đánh giá lại) và giá trị hao mòn từng năm (cộng dồn từ hao mòn trước khi theo dõi),
/// ghi giảm. Số liệu dựng từ thẻ tài sản, các kỳ khấu hao đã trích, các lần đánh giá lại.
/// </summary>
public static class AssetCard
{
    public sealed record CostLine(string? VoucherNo, DateTime Date, string Description, decimal Cost);
    /// <param name="Label">Năm ("2026") hoặc "Trước khi theo dõi" cho hao mòn luỹ kế lúc bắt đầu theo dõi.</param>
    public sealed record YearLine(string Label, decimal Amount, decimal Cumulative);
    /// <param name="AccAdjust">Hao mòn thay đổi khi đánh giá lại (hao mòn mới − hao mòn trên sổ lúc đó).</param>
    public sealed record Reval(DateTime Date, string? VoucherNo, string? Reason, decimal NewCost, decimal AccAdjust);

    /// <summary>Nguyên giá: dòng ghi tăng (chứng từ ghi tăng, không có thì ngày bắt đầu theo dõi) + mỗi lần đánh giá lại (nguyên giá mới).</summary>
    public static List<CostLine> Costs(string name, decimal originalCost, DateTime start, string? increaseNo, DateTime? increaseDate, IEnumerable<Reval> revals)
    {
        var list = new List<CostLine> { new(increaseNo, (increaseDate ?? start).Date, increaseNo is null ? $"Ghi tăng {name} (bắt đầu theo dõi)" : $"Ghi tăng {name}", originalCost) };
        list.AddRange(revals.OrderBy(r => r.Date).Select(r => new CostLine(r.VoucherNo, r.Date.Date,
            "Đánh giá lại" + (string.IsNullOrWhiteSpace(r.Reason) ? "" : $": {r.Reason!.Trim()}"), r.NewCost)));
        return list;
    }

    /// <summary>Hao mòn theo năm: khấu hao đã trích + điều chỉnh hao mòn khi đánh giá lại trong năm; cộng dồn từ hao mòn trước khi theo dõi.</summary>
    public static List<YearLine> Years(decimal accumulatedOpening, IEnumerable<(int Year, decimal Amount)> depreciation, IEnumerable<Reval> revals)
    {
        var byYear = new SortedDictionary<int, decimal>();
        foreach (var (y, a) in depreciation) byYear[y] = byYear.GetValueOrDefault(y) + a;
        foreach (var r in revals.Where(r => r.AccAdjust != 0)) byYear[r.Date.Year] = byYear.GetValueOrDefault(r.Date.Year) + r.AccAdjust;
        var list = new List<YearLine>();
        var cum = accumulatedOpening;
        if (accumulatedOpening != 0) list.Add(new("Trước khi theo dõi", accumulatedOpening, cum));
        foreach (var (y, a) in byYear)
        {
            if (a == 0) continue;
            cum += a;
            list.Add(new(y.ToString(), a, cum));
        }
        return list;
    }
}

public sealed record AssetCardDoc(PrintCompany Company, string Code, string Name, string? Category, string? Department, string AssetAccount,
    DateTime StartDate, int Months, IReadOnlyList<AssetCard.CostLine> Costs, IReadOnlyList<AssetCard.YearLine> Years,
    DateTime? DisposalDate, string? DisposalVoucherNo, string? DisposalReason, string? Note);

public static partial class VoucherPrint
{
    /// <summary>Thẻ tài sản cố định — mẫu S23-DN.</summary>
    public static byte[] AssetCardSheet(AssetCardDoc d)
    {
        var doc = Pdf.NewDocument($"Thẻ TSCĐ {d.Code}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, "S23 - DN");

        var title = sec.AddParagraph("THẺ TÀI SẢN CỐ ĐỊNH");
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 15;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(10);
        var sub = sec.AddParagraph($"Số: {d.Code}");
        sub.Format.Alignment = ParagraphAlignment.Center;
        var dt = sec.AddParagraph($"Ngày lập thẻ: {d.StartDate:dd'/'MM'/'yyyy}");
        dt.Format.Alignment = ParagraphAlignment.Center;
        dt.Format.Font.Italic = true;
        dt.Format.SpaceAfter = Unit.FromPoint(6);

        Field(sec, "Tên, ký mã hiệu, quy cách (cấp hạng) TSCĐ", d.Name, bold: true);
        Field(sec, "Số hiệu TSCĐ", d.Code);
        Field(sec, "Nhóm (loại) tài sản", d.Category ?? "");
        Field(sec, "Tài khoản nguyên giá", d.AssetAccount);
        Field(sec, "Bộ phận quản lý, sử dụng", d.Department ?? "");
        Field(sec, "Năm đưa vào sử dụng", $"{d.StartDate.Year} (từ {d.StartDate:dd'/'MM'/'yyyy}) — thời gian sử dụng {d.Months} tháng"
                                           + (d.Months > 0 ? $", tỷ lệ khấu hao {Pdf.Money(decimal.Round(1200m / d.Months, 2), 2)}%/năm" : ""));
        Field(sec, "Đình chỉ sử dụng TSCĐ ngày", d.DisposalDate is DateTime dd ? $"{dd:dd'/'MM'/'yyyy}" : "");
        if (d.DisposalDate is not null) Field(sec, "Lý do đình chỉ", d.DisposalReason ?? "");
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(4);

        var t = Grid(sec,
        [
            ("Số hiệu chứng từ", 26, ParagraphAlignment.Left), ("Ngày, tháng, năm", 22, ParagraphAlignment.Center),
            ("Diễn giải", 54, ParagraphAlignment.Left), ("Nguyên giá", 28, ParagraphAlignment.Right),
            ("Năm", 18, ParagraphAlignment.Center), ("Giá trị hao mòn", 21, ParagraphAlignment.Right), ("Cộng dồn", 21, ParagraphAlignment.Right),
        ]);
        var n = Math.Max(d.Costs.Count, d.Years.Count);
        for (var i = 0; i < n; i++)
        {
            var r = t.AddRow();
            if (i < d.Costs.Count)
            {
                var c = d.Costs[i];
                r.Cells[0].AddParagraph(c.VoucherNo ?? "");
                r.Cells[1].AddParagraph($"{c.Date:dd'/'MM'/'yyyy}");
                r.Cells[2].AddParagraph(c.Description);
                r.Cells[3].AddParagraph(Pdf.Money(c.Cost));
            }
            if (i < d.Years.Count)
            {
                var y = d.Years[i];
                r.Cells[4].AddParagraph(y.Label);
                r.Cells[5].AddParagraph(Pdf.Money(y.Amount));
                r.Cells[6].AddParagraph(Pdf.Money(y.Cumulative));
            }
        }
        if (d.Years.Count > 0)
        {
            var last = d.Costs.Count > 0 ? d.Costs[^1].Cost : 0;
            var p = sec.AddParagraph($"Nguyên giá hiện tại {Pdf.Money(last)} — hao mòn luỹ kế {Pdf.Money(d.Years[^1].Cumulative)} — giá trị còn lại "
                                     + Pdf.Money(last - d.Years[^1].Cumulative) + ".");
            p.Format.SpaceBefore = Unit.FromPoint(4);
            p.Format.Font.Italic = true;
        }

        var g = sec.AddParagraph("Ghi giảm TSCĐ");
        g.Format.Font.Bold = true;
        g.Format.SpaceBefore = Unit.FromPoint(8);
        sec.AddParagraph($"Chứng từ số: {d.DisposalVoucherNo ?? "......................"}   ngày {(d.DisposalDate is DateTime x ? $"{x:dd'/'MM'/'yyyy}" : "..../..../........")}");
        sec.AddParagraph($"Lý do giảm: {(d.DisposalDate is null ? "......................................................................" : d.DisposalReason ?? "")}");
        if (!string.IsNullOrWhiteSpace(d.Note)) sec.AddParagraph($"Ghi chú: {d.Note}");

        Signers(sec, width, DateTime.Today, [("NGƯỜI LẬP", null), ("KẾ TOÁN TRƯỞNG", d.Company.ChiefAccountant), ("GIÁM ĐỐC", d.Company.Director)]);
        return Pdf.Render(doc);
    }
}
