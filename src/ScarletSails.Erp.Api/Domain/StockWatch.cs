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

    /// <param name="Have">Tồn thực tế, cộng phiếu chuyển nháp và đơn mua sắp về kho, trừ phần khách đặt ở kho đó.</param>
    /// <param name="Free">Lượng đang có thật chuyển đi được mà kho còn đủ mức tối thiểu; 0 với kho không lấy hàng được.</param>
    public sealed record Place(int WarehouseId, decimal Have, decimal Free, decimal Min, decimal Max);
    public sealed record Move(int From, int To, decimal Quantity);

    /// <summary>
    /// Chuyển hàng từ kho thừa sang kho dưới mức tối thiểu. Lấy phần vượt mức tối đa của kho nguồn trước (không khai tối đa thì phần vượt tối thiểu);
    /// không đủ mới lấy phần giữa tối thiểu và tối đa, và chỉ để đưa kho khác lên tối thiểu. Kho nguồn luôn còn đủ mức tối thiểu. Bù mọi kho thiếu lên tối thiểu xong, còn thừa mới bù lên tối đa.
    /// </summary>
    /// <returns>Short: kho còn thiếu so với mức tối thiểu sau khi chuyển (phải mua).</returns>
    public static (List<Move> Moves, Dictionary<int, decimal> Short) Transfers(IReadOnlyList<Place> places)
    {
        static decimal Full(Place p) => Math.Max(p.Max, p.Min);
        var above = places.ToDictionary(p => p.WarehouseId, p => Math.Max(0, Math.Min(p.Free, p.Have - Full(p))));
        var band = places.ToDictionary(p => p.WarehouseId, p => Math.Max(0, Math.Min(p.Free, p.Have - p.Min)) - above[p.WarehouseId]);
        var lacking = places.Where(p => p.Have < p.Min).OrderBy(p => p.Min > 0 ? p.Have / p.Min : -1).ThenBy(p => p.WarehouseId).ToList();
        var have = lacking.ToDictionary(p => p.WarehouseId, p => p.Have);
        var moves = new Dictionary<(int From, int To), decimal>();
        foreach (var (free, target) in new (Dictionary<int, decimal>, Func<Place, decimal>)[] { (above, p => p.Min), (band, p => p.Min), (above, Full) })
            foreach (var p in lacking)
                foreach (var src in free.Where(f => f.Value > 0).OrderByDescending(f => f.Value).ThenBy(f => f.Key).Select(f => f.Key).ToList())
                {
                    var q = Math.Min(free[src], target(p) - have[p.WarehouseId]);
                    if (q <= 0) break;
                    free[src] -= q;
                    have[p.WarehouseId] += q;
                    moves[(src, p.WarehouseId)] = moves.GetValueOrDefault((src, p.WarehouseId)) + q;
                }
        return (moves.Select(m => new Move(m.Key.From, m.Key.To, m.Value)).ToList(), lacking.Where(p => have[p.WarehouseId] < p.Min).ToDictionary(p => p.WarehouseId, p => p.Min - have[p.WarehouseId]));
    }

    /// <summary>Gấp: đã hết hàng, đã nhận đặt nhiều hơn số có, hoặc số có không đủ dùng tới khi hàng mua về.</summary>
    public static string Level(decimal onHand, decimal available, int? cover, int leadDays) => onHand <= 0 || available < 0 || (cover is int c && c < leadDays) ? "high" : "warn";
}
