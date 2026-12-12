using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Trọng số các tiêu chí đánh giá nhà cung cấp (155) — tiêu chí không có số liệu bỏ ra, chia lại trọng số cho tiêu chí còn lại.</summary>
/// <param name="Inspection">Tiêu chí kiểm tra chất lượng khi nhập (158) — mặc định 0 (đơn vị tự đặt trọng số khi dùng kiểm tra khi nhập).</param>
public sealed record SupplierWeights(int Price, int Time, int Quantity, int Quality, int Inspection = 0)
{
    public static readonly SupplierWeights Default = new(30, 30, 20, 20, 0);

    public void Validate()
    {
        int[] all = [Price, Time, Quantity, Quality, Inspection];
        if (all.Any(w => w is < 0 or > 100)) throw new ErpException("Trọng số mỗi tiêu chí từ 0 đến 100.");
        if (all.Sum() == 0) throw new ErpException("Cần ít nhất một tiêu chí có trọng số.");
    }
}

/// <summary>Điểm các tiêu chí (0–100, null = không có số liệu), tổng điểm theo trọng số, xếp hạng.</summary>
public sealed record SupplierScores(decimal? Price, decimal? Time, decimal? Quantity, decimal? Quality, decimal? Total, string? Grade, decimal? Inspection = null);

/// <summary>
/// Đánh giá nhà cung cấp theo kỳ:
/// giá — chênh đơn giá mua so với giá bình quân các nhà cung cấp cùng mặt hàng trong kỳ (cao hơn 1% trừ 2 điểm, thấp hơn không cộng);
/// đúng hạn / đủ số lượng — tỷ lệ (theo giá trị dòng đơn mua) nhận được đến hạn giao (+ số ngày cho phép) / đến cuối kỳ;
/// chất lượng — hàng trả lại + giảm giá hàng mua so với giá trị mua (1% trừ 5 điểm);
/// kiểm tra khi nhập — tỷ lệ đạt theo giá trị nhập của phiếu kiểm tra chất lượng hàng mua kết luận trong kỳ (158).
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

    public static SupplierScores Combine(decimal? price, decimal? time, decimal? quantity, decimal? quality, SupplierWeights w, decimal? inspection = null)
    {
        var parts = new (decimal? Score, int Weight)[] { (price, w.Price), (time, w.Time), (quantity, w.Quantity), (quality, w.Quality), (inspection, w.Inspection) }
            .Where(p => p.Score is not null && p.Weight > 0).ToList();
        var weight = parts.Sum(p => p.Weight);
        decimal? total = weight > 0 ? Clamp(parts.Sum(p => p.Score!.Value * p.Weight) / weight) : null;
        return new(price, time, quantity, quality, total, total is decimal t ? Grade(t) : null, inspection);
    }
}
