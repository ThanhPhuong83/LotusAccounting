namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Giảm thuế GTGT: hàng hoá, dịch vụ thuế suất 10% được áp dụng 8% (giảm 20% mức thuế suất) trong thời gian chính sách áp dụng.
/// Người bán lập phụ lục giảm thuế GTGT gửi kèm tờ khai 01/GTGT: từng mặt hàng — giá trị chưa thuế, thuế suất theo quy định, thuế suất sau giảm,
/// số thuế được giảm (= giá trị × 2%). Hàng bán bị trả lại (TL) trừ vào giá trị của kỳ.
/// </summary>
public static class VatReductionRules
{
    public const decimal StandardRate = 10m;
    public const decimal ReducedRate = 8m;

    /// <summary>Ngày cuối của chính sách giảm thuế đang áp dụng — sửa khi có văn bản gia hạn.</summary>
    public static readonly DateTime PolicyEnd = new(2026, 12, 31);

    /// <summary>Một dòng bán ra đã gộp theo chứng từ × mặt hàng × thuế suất. Key: mặt hàng (i:id) hoặc nội dung dòng thuế ghi tay (m:…).</summary>
    public sealed record Sale(string Key, string? Code, string Name, string? Unit, decimal? Rate, decimal Net, decimal Vat, long VoucherId, DateTime Date);

    public sealed record Line(string Key, string? Code, string Name, string? Unit, decimal Net, decimal Vat, decimal Reduced, int Invoices);

    public sealed record MixedItem(string? Code, string Name, decimal NetReduced, decimal NetStandard);

    public static decimal Reduction(decimal net) => decimal.Round(net * (StandardRate - ReducedRate) / 100, 0, MidpointRounding.AwayFromZero);

    /// <summary>Phụ lục: các mặt hàng bán thuế suất 8% gộp theo mặt hàng (đã trừ trả lại); bỏ mặt hàng có giá trị và thuế cùng bằng 0.</summary>
    public static List<Line> Appendix(IEnumerable<Sale> sales) =>
        sales.Where(s => s.Rate == ReducedRate)
            .GroupBy(s => s.Key)
            .Select(g =>
            {
                var f = g.First();
                var net = g.Sum(x => x.Net);
                return new Line(g.Key, f.Code, f.Name, f.Unit, net, g.Sum(x => x.Vat), Reduction(net), g.Select(x => x.VoucherId).Distinct().Count());
            })
            .Where(l => l.Net != 0 || l.Vat != 0)
            .OrderBy(l => l.Code is null).ThenBy(l => l.Code).ThenBy(l => l.Name, StringComparer.Ordinal)
            .ToList();

    /// <summary>Mặt hàng trong kỳ vừa bán 8% vừa bán 10%: hoặc quên giảm, hoặc giảm nhầm hàng không thuộc diện giảm.</summary>
    public static List<MixedItem> MixedRates(IEnumerable<Sale> sales) =>
        sales.Where(s => s.Key.StartsWith("i:", StringComparison.Ordinal) && (s.Rate == ReducedRate || s.Rate == StandardRate))
            .GroupBy(s => s.Key)
            .Select(g => new MixedItem(g.First().Code, g.First().Name, g.Where(x => x.Rate == ReducedRate).Sum(x => x.Net), g.Where(x => x.Rate == StandardRate).Sum(x => x.Net)))
            .Where(m => m.NetReduced > 0 && m.NetStandard > 0)
            .OrderBy(m => m.Code).ToList();

    /// <summary>Thuế 8% đã ghi lệch giá trị × 8% quá sai số làm tròn (1 đồng mỗi hoá đơn). Dòng chưa có giá trị chưa thuế cảnh báo riêng.</summary>
    public static bool VatMismatch(Line l) => l.Net != 0 && Math.Abs(l.Vat - l.Net * ReducedRate / 100) > Math.Max(1, l.Invoices);
}
