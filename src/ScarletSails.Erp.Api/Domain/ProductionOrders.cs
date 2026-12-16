namespace ScarletSails.Erp.Api.Domain;

/// <summary>Định mức NVL của một dòng thành phẩm trong lệnh: SL NVL cho 1 thành phẩm (gồm hao hụt).</summary>
public sealed record OrderNorm(int LineId, int MaterialId, decimal PerUnit);

/// <summary>Thành phẩm của lệnh: SL kế hoạch, SL đã hoàn thành.</summary>
public sealed record OrderLineQty(int LineId, int ItemId, decimal Planned, decimal Completed);

/// <summary>NVL của lệnh: định mức theo kế hoạch / theo SL đã hoàn thành, đã xuất (xuất − nhập lại), còn phải xuất, chênh lệch so với định mức đã hoàn thành.</summary>
public sealed record OrderMaterial(int MaterialId, decimal NormPlanned, decimal NormCompleted, decimal Issued, decimal ToIssue, decimal OverNorm);

/// <summary>
/// Lệnh sản xuất: định mức chụp lại lúc lập lệnh (SL định mức × (1 + hao hụt %)); NVL còn phải xuất = định mức theo kế hoạch − đã xuất (không âm);
/// chênh lệch định mức = đã xuất − định mức của SL đã hoàn thành (dương = vượt định mức, chỉ có nghĩa khi đã báo hoàn thành).
/// </summary>
public static class ProductionOrders
{
    /// <summary>
    /// Giá tạm tính nhập kho thành phẩm khi báo hoàn thành (242): <paramref name="mode"/> "standard" — giá thành định mức trước, không có thì giá thành thực tế
    /// gần nhất; "last" — ngược lại. Không có cả hai → null (người báo phải ghi giá).
    /// </summary>
    public static (decimal? Cost, string? Source) ProvisionalCost(string mode, decimal? standard, decimal? last, string lastLabel)
    {
        static decimal? Round(decimal? v) => v is decimal x && decimal.Round(x, 2, MidpointRounding.AwayFromZero) is > 0 and var r ? r : null;
        (decimal? Cost, string? Source) std = Round(standard) is decimal s ? (s, "giá thành định mức") : (null, null);
        (decimal? Cost, string? Source) act = Round(last) is decimal l ? (l, lastLabel) : (null, null);
        return mode == "last" ? (act.Cost is null ? std : act) : (std.Cost is null ? act : std);
    }

    public static decimal PerUnit(decimal bomQuantity, decimal lossRate) => decimal.Round(bomQuantity * (1 + lossRate / 100), 10, MidpointRounding.AwayFromZero);

    public static List<OrderMaterial> Materials(IReadOnlyCollection<OrderLineQty> lines, IReadOnlyCollection<OrderNorm> norms,
        IReadOnlyDictionary<int, decimal> issued)
    {
        var byLine = lines.ToDictionary(l => l.LineId);
        decimal R(decimal v) => decimal.Round(v, 3, MidpointRounding.AwayFromZero);
        var ids = norms.Select(n => n.MaterialId).Concat(issued.Keys).Distinct();
        return ids.Select(id =>
        {
            var mine = norms.Where(n => n.MaterialId == id && byLine.ContainsKey(n.LineId)).ToList();
            var plan = R(mine.Sum(n => n.PerUnit * byLine[n.LineId].Planned));
            var done = R(mine.Sum(n => n.PerUnit * byLine[n.LineId].Completed));
            var got = issued.GetValueOrDefault(id);
            return new OrderMaterial(id, plan, done, got, Math.Max(0, plan - got), got - done);
        }).ToList();
    }

    /// <summary>% hoàn thành của lệnh = tổng SL hoàn thành / tổng SL kế hoạch (mỗi dòng tối đa 100%).</summary>
    public static decimal Percent(IEnumerable<OrderLineQty> lines)
    {
        var l = lines.ToList();
        var plan = l.Sum(x => x.Planned);
        return plan <= 0 ? 0 : decimal.Round(l.Sum(x => Math.Min(x.Completed, x.Planned)) * 100 / plan, 1);
    }

    /// <summary>Số lệnh tự cấp: LSX + năm tháng (yyMM) + "-" + số thứ tự 3 chữ số.</summary>
    public static string NextCode(DateTime date, IEnumerable<string> existing)
    {
        var prefix = $"LSX{date:yyMM}-";
        var max = existing.Where(c => c.StartsWith(prefix, StringComparison.Ordinal))
            .Select(c => int.TryParse(c[prefix.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return prefix + (max + 1).ToString("D3");
    }
}
