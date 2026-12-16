namespace ScarletSails.Erp.Api.Domain;

/// <summary>Agent Tồn kho: số ngày đủ dùng theo tốc độ xuất, số lượng đặt bù, mức gấp.</summary>
public static class StockWatchRules
{
    public sealed class Config
    {
        /// <summary>Hàng không xuất từ bao nhiêu ngày thì báo tồn lâu.</summary>
        public int SlowDays { get; set; } = 90;
        /// <summary>Mặt hàng chưa khai tồn tối thiểu: báo khi lượng khả dụng không đủ dùng số ngày này (hoặc thời gian mua hàng, lấy số lớn hơn).</summary>
        public int CoverDays { get; set; } = 14;
    }

    /// <summary>Số ngày gần đây để tính tốc độ xuất.</summary>
    public const int UseDays = 90;
    /// <summary>Mặt hàng mới nhập chưa đủ số ngày này thì chưa tính tốc độ xuất.</summary>
    public const int MinHistory = 30;

    /// <summary>Lượng xuất bình quân một ngày; null = chưa đủ số liệu hoặc không xuất.</summary>
    public static decimal? PerDay(decimal issued, int historyDays) => issued <= 0 || historyDays < MinHistory ? null : issued / Math.Min(historyDays, UseDays);

    /// <summary>Số ngày đủ dùng của lượng hiện có.</summary>
    public static int? Cover(decimal quantity, decimal? perDay) => perDay is decimal d ? (int)Math.Min(Math.Floor(Math.Max(quantity, 0) / d), 9999) : null;

    /// <summary>
    /// Số lượng cần đặt: bù lượng khả dụng (gồm cả đơn mua nháp, đề nghị mua đang chờ) lên tồn tối đa, hoặc tồn tối thiểu khi không khai tối đa; theo SL đặt tối thiểu, bội số đặt. Còn đủ mức tối thiểu thì 0.
    /// </summary>
    public static decimal OrderQty(decimal available, decimal pending, decimal min, decimal max, decimal minOrderQty, decimal multiple)
        => available + pending >= min ? 0 : Mrp.LotSize((max > min ? max : min) - available - pending, minOrderQty, multiple);

    /// <summary>Gấp: đã hết hàng, đã nhận đặt nhiều hơn số có, hoặc số có không đủ dùng tới khi hàng mua về.</summary>
    public static string Level(decimal onHand, decimal available, int? cover, int leadDays) => onHand <= 0 || available < 0 || (cover is int c && c < leadDays) ? "high" : "warn";
}
