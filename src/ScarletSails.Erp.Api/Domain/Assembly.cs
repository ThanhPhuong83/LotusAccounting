namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Lắp ráp / tháo dỡ hàng hoá. Lắp ráp: xuất linh kiện (Nợ 154 / Có TK kho) rồi nhập hàng lắp ráp (Nợ TK kho / Có 154) đúng bằng giá trị đã xuất.
/// Tháo dỡ: xuất hàng (Nợ 154) rồi nhập linh kiện, giá trị chia theo tỷ trọng (giá mua × số lượng). Chi phí thêm (nhân công, gia công…) ghi
/// Nợ 154 rồi cộng vào giá trị nhập. TK 154 về 0 sau mỗi lệnh.
/// </summary>
public static class Assembly
{
    public const string WipAccount = "154";

    public sealed record BomLine(int MaterialId, decimal Quantity, decimal LossRate);

    /// <summary>Số lượng linh kiện cho <paramref name="quantity"/> sản phẩm theo định mức (kể cả hao hụt), làm tròn 3 số lẻ.</summary>
    public static List<(int ItemId, decimal Quantity)> Scale(IEnumerable<BomLine> bom, decimal quantity)
        => bom.Select(b => (b.MaterialId, decimal.Round(b.Quantity * quantity * (1 + b.LossRate / 100), 3, MidpointRounding.AwayFromZero)))
              .Where(x => x.Item2 > 0).ToList();

    /// <summary>Chia <paramref name="total"/> (VND) theo tỷ trọng; tỷ trọng đều 0 thì chia đều; phần lẻ dồn vào dòng tỷ trọng lớn nhất.</summary>
    public static decimal[] Allocate(decimal total, IReadOnlyList<decimal> weights)
    {
        if (weights.Count == 0) return [];
        var w = weights.Any(x => x > 0) ? weights.Select(x => Math.Max(0, x)).ToArray() : weights.Select(_ => 1m).ToArray();
        var sum = w.Sum();
        var parts = w.Select(x => decimal.Round(total * x / sum, 0, MidpointRounding.AwayFromZero)).ToArray();
        var biggest = Array.IndexOf(w, w.Max());
        parts[biggest] += total - parts.Sum();
        return parts;
    }

    /// <summary>
    /// Đơn giá 2 số lẻ sao cho số lượng × đơn giá làm tròn đồng đúng bằng <paramref name="amount"/> (dòng nhập kho tính tiền theo đơn giá).
    /// Không tìm được (số lượng lớn, lẻ) thì trả đơn giá gần nhất và Exact = false.
    /// </summary>
    public static (decimal Price, bool Exact) PriceFor(decimal amount, decimal quantity)
    {
        if (quantity <= 0) return (0, amount == 0);
        var basePrice = decimal.Round(amount / quantity, 2, MidpointRounding.AwayFromZero);
        for (var k = 0; k <= 200; k++)
            foreach (var p in k == 0 ? [basePrice] : new[] { basePrice + k * 0.01m, basePrice - k * 0.01m })
                if (p >= 0 && decimal.Round(quantity * p, 0, MidpointRounding.AwayFromZero) == amount) return (p, true);
        return (basePrice, false);
    }

    /// <summary>
    /// Chia số lượng cần xuất vào các lô còn hàng theo thứ tự (nhập trước xuất trước): lấy hết lô trước rồi sang lô sau.
    /// Trả các phần (lô, số lượng) và phần còn thiếu (0 = đủ).
    /// </summary>
    public static (List<(T Lot, decimal Quantity)> Parts, decimal Shortage) AllocateLots<T>(decimal need, IEnumerable<(T Lot, decimal Available)> lots)
    {
        var parts = new List<(T, decimal)>();
        var left = need;
        foreach (var (lot, available) in lots)
        {
            if (left <= 0) break;
            if (available <= 0) continue;
            var take = Math.Min(left, available);
            parts.Add((lot, take));
            left -= take;
        }
        return (parts, Math.Max(0, left));
    }

    /// <summary>
    /// Chi phí thêm của lệnh (nhân công, thuê gia công, dịch vụ…): TK đối ứng chi tiết, không phải TK 154 / TK hàng tồn kho 15x (vật tư có quản lý kho
    /// đưa vào dòng linh kiện), số tiền VND nguyên đồng &gt; 0, tối đa 20 dòng.
    /// </summary>
    public static string? CostProblem(IReadOnlyList<(string? Account, decimal Amount)> costs)
    {
        if (costs.Count > 20) return "Tối đa 20 dòng chi phí thêm.";
        for (var k = 0; k < costs.Count; k++)
        {
            var (acc, amount) = costs[k];
            var row = $"Chi phí dòng {k + 1}";
            if (string.IsNullOrWhiteSpace(acc)) return $"{row}: chưa chọn TK đối ứng (3341 nhân công, 331 thuê gia công, 1111 / 1121 chi tiền…).";
            if (acc.Trim().StartsWith("15", StringComparison.Ordinal))
                return $"{row}: TK {acc.Trim()} là hàng tồn kho / chi phí dở dang — vật tư phụ có quản lý kho hãy đưa vào dòng linh kiện.";
            if (amount <= 0) return $"{row}: số tiền phải lớn hơn 0.";
            if (decimal.Round(amount, 0) != amount) return $"{row}: số tiền VND không có số lẻ.";
        }
        return null;
    }

    /// <summary>Kiểm tra lệnh trước khi thực hiện; trả câu lỗi hoặc null.</summary>
    public static string? Problem(int productId, decimal quantity, IReadOnlyList<(int ItemId, decimal Quantity)> lines)
    {
        if (quantity <= 0) return "Số lượng hàng lắp ráp / tháo dỡ phải lớn hơn 0.";
        if (decimal.Round(quantity, 3) != quantity) return "Số lượng tối đa 3 số lẻ.";
        if (lines.Count == 0) return "Chưa có linh kiện — khai báo định mức cho mặt hàng hoặc nhập dòng linh kiện.";
        if (lines.Any(l => l.ItemId == productId)) return "Linh kiện không được trùng với hàng lắp ráp.";
        if (lines.Any(l => l.Quantity <= 0)) return "Số lượng linh kiện phải lớn hơn 0.";
        if (lines.Any(l => decimal.Round(l.Quantity, 3) != l.Quantity)) return "Số lượng linh kiện tối đa 3 số lẻ.";
        return null;
    }
}
