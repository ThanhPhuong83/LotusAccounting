namespace ScarletSails.Erp.Api.Domain;

/// <summary>Vật tư đã ghi Nợ 621 trong tháng (xuất − nhập lại) theo lệnh sản xuất, vụ việc.</summary>
public sealed record MaterialCost(int? OrderId, int MaterialId, string Account, int? JobId, decimal Quantity, decimal Amount);

/// <summary>Nguồn để quy phần vượt của một vật tư chính: chính nó (Factor 1) hoặc vật tư thay (1 vật tư chính = Factor vật tư thay), tối đa Max đơn vị của nguồn.</summary>
public sealed record ExcessSource(MaterialCost Cost, decimal Factor, decimal Max);

/// <summary>
/// Vật tư vượt mức bình thường khi tính giá thành (266): phần vượt định mức cộng tỷ lệ đơn vị chấp nhận không tính vào giá thành mà ghi Nợ 632 / Có 621.
/// Ở đây chỉ tính số gợi ý; kế toán quyết định số ghi sổ.
/// </summary>
public static class MaterialExcess
{
    /// <summary>
    /// SL vượt mức bình thường. Lệnh đã xong: so với định mức của số hoàn thành; còn làm dở: so với định mức cả lệnh (vật tư cho phần dở dang chưa phải vượt).
    /// Vật tư không có trong định mức: 0.
    /// </summary>
    public static decimal Over(OrderMaterial m, bool finished, decimal rate)
    {
        var norm = finished ? m.NormCompleted : m.NormPlanned;
        return norm <= 0 ? 0 : Math.Max(0, m.Issued + m.Covered - m.Replacing - norm * (1 + rate / 100));
    }

    /// <summary>
    /// Chia SL vượt vào vật tư đã xuất trong tháng theo giá xuất bình quân của tháng, lần lượt theo thứ tự nguồn. Left = phần không còn trong tháng
    /// (đã xuất và kết chuyển vào giá thành các tháng trước), theo đơn vị vật tư chính.
    /// </summary>
    public static (List<(MaterialCost Cost, decimal Quantity, decimal Amount)> Rows, decimal Left) Spread(decimal over, IEnumerable<ExcessSource> sources)
    {
        var rows = new List<(MaterialCost, decimal, decimal)>();
        foreach (var s in sources)
        {
            if (over <= 0) break;
            var q = decimal.Round(Math.Min(over * s.Factor, Math.Min(s.Max, s.Cost.Quantity)), 3, MidpointRounding.AwayFromZero);
            if (q <= 0 || s.Cost.Amount <= 0) continue;
            rows.Add((s.Cost, q, Math.Min(s.Cost.Amount, decimal.Round(s.Cost.Amount * q / s.Cost.Quantity, 0, MidpointRounding.AwayFromZero))));
            over -= q / s.Factor;
        }
        return (rows, over < 0.0005m ? 0 : decimal.Round(over, 3));
    }
}
