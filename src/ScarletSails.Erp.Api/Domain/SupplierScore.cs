using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Trọng số các tiêu chí đánh giá nhà cung cấp (155) — tiêu chí không có số liệu bỏ ra, chia lại trọng số cho tiêu chí còn lại.</summary>
public sealed record SupplierWeights(int Price, int Time, int Quantity, int Quality)
{
    public static readonly SupplierWeights Default = new(30, 30, 20, 20);

    public void Validate()
    {
        if (Price < 0 || Time < 0 || Quantity < 0 || Quality < 0 || Price > 100 || Time > 100 || Quantity > 100 || Quality > 100)
            throw new ErpException("Trọng số mỗi tiêu chí từ 0 đến 100.");
        if (Price + Time + Quantity + Quality == 0) throw new ErpException("Cần ít nhất một tiêu chí có trọng số.");
    }
}

/// <summary>Điểm 4 tiêu chí (0–100, null = không có số liệu), tổng điểm theo trọng số, xếp hạng.</summary>
public sealed record SupplierScores(decimal? Price, decimal? Time, decimal? Quantity, decimal? Quality, decimal? Total, string? Grade);

/// <summary>
/// Đánh giá nhà cung cấp theo kỳ:
/// giá — chênh đơn giá mua so với giá bình quân các nhà cung cấp cùng mặt hàng trong kỳ (cao hơn 1% trừ 2 điểm, thấp hơn không cộng);
/// đúng hạn / đủ số lượng — tỷ lệ (theo giá trị dòng đơn mua) nhận được đến hạn giao (+ số ngày cho phép) / đến cuối kỳ;
/// chất lượng — hàng trả lại + giảm giá hàng mua so với giá trị mua (1% trừ 5 điểm).
/// Xếp hạng: A ≥ 85, B ≥ 70, C ≥ 50, D dưới 50.
/// </summary>
public static class SupplierScore
{
    private static decimal Clamp(decimal v) => Math.Round(Math.Min(100, Math.Max(0, v)), 1);

    /// <param name="diffPercent">Chênh giá bình quân gia quyền theo giá trị (%), dương = đắt hơn.</param>
    public static decimal? Price(decimal? diffPercent) => diffPercent is decimal d ? Clamp(100 - 2 * Math.Max(0, d)) : null;

    /// <summary>Tỷ lệ phần đạt / tổng (theo giá trị) ra điểm; tổng 0 = không có số liệu.</summary>
    public static decimal? Ratio(decimal achieved, decimal total) => total > 0 ? Clamp(100 * achieved / total) : null;

    /// <param name="purchase">Giá trị mua trong kỳ.</param>
    /// <param name="defects">Hàng trả lại + giảm giá hàng mua trong kỳ.</param>
    public static decimal? Quality(decimal purchase, decimal defects) => purchase > 0 ? Clamp(100 - 5 * (100 * defects / purchase)) : null;

    public static string Grade(decimal total) => total >= 85 ? "A" : total >= 70 ? "B" : total >= 50 ? "C" : "D";

    public static SupplierScores Combine(decimal? price, decimal? time, decimal? quantity, decimal? quality, SupplierWeights w)
    {
        var parts = new (decimal? Score, int Weight)[] { (price, w.Price), (time, w.Time), (quantity, w.Quantity), (quality, w.Quality) }
            .Where(p => p.Score is not null && p.Weight > 0).ToList();
        var weight = parts.Sum(p => p.Weight);
        decimal? total = weight > 0 ? Clamp(parts.Sum(p => p.Score!.Value * p.Weight) / weight) : null;
        return new(price, time, quantity, quality, total, total is decimal t ? Grade(t) : null);
    }
}
