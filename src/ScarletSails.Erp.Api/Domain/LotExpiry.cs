namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Hạn dùng theo lô cho mặt hàng KHÔNG tính giá đích danh (nhập trước xuất trước / bình quân): không theo dõi lô khi xuất nên lô còn tồn được suy theo
/// giả định hàng nhập trước xuất trước — tồn hiện có của mặt hàng (mọi kho) gán cho các lần nhập gần nhất trở về trước.
/// </summary>
public static class LotExpiryRules
{
    public sealed record Layer(long? LineId, int? OpeningId, string Lot, DateTime Received, DateTime? Expiry, decimal Quantity, decimal Value);

    /// <summary>Lô còn tồn: duyệt lần nhập từ mới đến cũ, mỗi lần lấy tối đa số lượng nhập cho đến khi đủ tồn hiện có; giá trị theo tỷ lệ số còn.</summary>
    public static List<(Layer Layer, decimal Remaining, decimal Value)> FifoRemaining(IEnumerable<Layer> receipts, decimal onHand)
    {
        var result = new List<(Layer, decimal, decimal)>();
        var left = onHand;
        foreach (var l in receipts.Where(r => r.Quantity > 0).OrderByDescending(r => r.Received).ThenByDescending(r => r.LineId ?? 0).ThenByDescending(r => r.OpeningId ?? 0))
        {
            if (left <= 0) break;
            var q = Math.Min(l.Quantity, left);
            left -= q;
            result.Add((l, q, decimal.Round(l.Value * q / l.Quantity, 0, MidpointRounding.AwayFromZero)));
        }
        return result;
    }
}
