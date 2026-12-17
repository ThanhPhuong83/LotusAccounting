namespace ScarletSails.Erp.Api.Domain;

/// <summary>Định mức vật tư khách giao cho một sản phẩm của đơn nhận gia công (271); LossRate: hao hụt cho phép, %.</summary>
public sealed record TollNorm(int LineId, int ItemId, decimal PerUnit, decimal LossRate);

/// <summary>Cộng dồn một vật tư của khách trong đơn: nhận (gồm chuyển từ đơn khác), dùng (đã trừ nhập lại), hỏng mất, trả, chuyển đi, được giữ.</summary>
public sealed record TollUse(int ItemId, decimal Received, decimal Used, decimal Lost, decimal Returned, decimal Carried, decimal Kept)
{
    public decimal Remaining => Received - Used - Lost - Returned - Carried - Kept;
}

/// <param name="Norm">Định mức của số sản phẩm đã hoàn thành, chưa gồm hao hụt.</param>
/// <param name="Allowed">Được dùng = định mức + hao hụt cho phép.</param>
/// <param name="Over">Dùng và hỏng mất quá mức cho phép: phải thống nhất với khách.</param>
/// <param name="Saved">Tiết kiệm so với mức cho phép.</param>
public sealed record TollBalance(int ItemId, TollUse Use, decimal Norm, decimal Allowed, decimal Over, decimal Saved);

/// <summary>Nhận gia công cho khách (271): quyết toán vật tư của khách, gợi ý dở dang theo số chưa giao.</summary>
public static class TollRules
{
    private static decimal R3(decimal v) => decimal.Round(v, 3, MidpointRounding.AwayFromZero);

    public static decimal PerUnit(decimal perUnit, decimal lossRate) => decimal.Round(perUnit * (1 + lossRate / 100), 10, MidpointRounding.AwayFromZero);

    /// <param name="completed">Dòng sản phẩm → số đã hoàn thành.</param>
    public static List<TollBalance> Settle(IReadOnlyCollection<TollNorm> norms, IReadOnlyDictionary<int, decimal> completed, IReadOnlyCollection<TollUse> uses)
    {
        var byItem = uses.ToDictionary(u => u.ItemId);
        return [.. norms.Select(n => n.ItemId).Concat(byItem.Keys).Distinct().Select(item =>
        {
            var mine = norms.Where(n => n.ItemId == item).ToList();
            var norm = R3(mine.Sum(n => n.PerUnit * completed.GetValueOrDefault(n.LineId)));
            var allowed = R3(mine.Sum(n => PerUnit(n.PerUnit, n.LossRate) * completed.GetValueOrDefault(n.LineId)));
            var use = byItem.GetValueOrDefault(item) ?? new TollUse(item, 0, 0, 0, 0, 0, 0);
            var spent = use.Used + use.Lost;
            return new TollBalance(item, use, norm, allowed, Math.Max(0, spent - allowed), Math.Max(0, allowed - spent));
        })];
    }

    /// <summary>Dở dang cuối kỳ gợi ý của đơn gia công: phần chi phí của sản phẩm đã làm xong mà chưa giao (giao rồi mới ghi giá vốn).</summary>
    public static decimal WipForUndelivered(decimal totalCost, decimal delivered, decimal waiting)
        => delivered + waiting <= 0 ? totalCost : decimal.Round(totalCost * waiting / (delivered + waiting), 0, MidpointRounding.AwayFromZero);
}
