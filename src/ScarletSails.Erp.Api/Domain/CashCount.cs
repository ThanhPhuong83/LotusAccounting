namespace ScarletSails.Erp.Api.Domain;

/// <summary>Kiểm kê quỹ tiền mặt VND (08a-TT), ngoại tệ và vàng tiền tệ (08b-TT): đếm theo mệnh giá, so với sổ quỹ, phiếu xử lý chênh lệch (thừa → phiếu thu Có 3381, thiếu → phiếu chi Nợ 1381).</summary>
public static class CashCount
{
    /// <summary>Mệnh giá tiền Việt Nam đang lưu hành (giấy và xu) — dòng sẵn trên bảng kiểm kê.</summary>
    public static readonly decimal[] Denominations = [500_000, 200_000, 100_000, 50_000, 20_000, 10_000, 5_000, 2_000, 1_000, 500, 200];

    public const string SurplusAccount = "3381";
    public const string ShortageAccount = "1381";

    public sealed record Denom(decimal Value, int Count);
    public sealed record Member(string? Name, string? Position, string? Represent);
    public sealed record Settlement(string VoucherType, string Debit, string Credit, decimal Amount, string Description);

    public static decimal Total(IEnumerable<Denom> d) => d.Sum(x => x.Value * x.Count);

    /// <param name="decimals">Số lẻ tối đa của mệnh giá: VND 0; ngoại tệ theo danh mục tiền tệ (xu, cent), tối đa 2.</param>
    public static string? Problem(IReadOnlyList<Denom> d, string currency = "VND", int decimals = 0, string? goldUnit = null)
    {
        var gold = goldUnit is not null;
        if (d.Any(x => x.Value <= 0)) return gold ? "Khối lượng mỗi cái phải lớn hơn 0." : "Mệnh giá phải lớn hơn 0.";
        if (currency == "VND" && d.Any(x => x.Value != decimal.Truncate(x.Value))) return "Mệnh giá là số nguyên đồng.";
        var places = Math.Clamp(decimals, 0, 2);
        if (d.Any(x => decimal.Round(x.Value, places) != x.Value))
            return gold ? $"Khối lượng mỗi cái có tối đa {places} số lẻ ({goldUnit})."
                : places == 0 ? $"Mệnh giá {currency} là số nguyên." : $"Mệnh giá {currency} có tối đa {places} số lẻ.";
        if (d.Any(x => x.Count < 0)) return gold ? "Số cái không được âm." : "Số tờ không được âm.";
        if (d.GroupBy(x => x.Value).Any(g => g.Count() > 1)) return gold ? "Mỗi loại khối lượng chỉ một dòng." : "Mỗi mệnh giá chỉ một dòng.";
        return null;
    }

    /// <summary>Chênh lệch theo mẫu 08a-TT: III = I (sổ quỹ) − II (kiểm kê); dương = thiếu, âm = thừa.</summary>
    public static decimal Difference(decimal book, decimal counted) => book - counted;

    /// <summary>Phiếu xử lý chênh lệch chờ giải quyết; không chênh lệch → null.</summary>
    /// <param name="book">Số dư sổ quỹ (VND; bảng ngoại tệ: nguyên tệ).</param>
    /// <param name="counted">Số kiểm kê thực tế, cùng đơn vị với <paramref name="book"/>.</param>
    /// <param name="gold">Quỹ vàng tiền tệ (TK 1113): số dư / số đếm là khối lượng theo đơn vị tính của loại vàng.</param>
    public static Settlement? Settle(decimal book, decimal counted, string cashAccount, string countNo, DateTime date, string currency = "VND", bool gold = false)
    {
        var diff = counted - book;
        var day = date.ToString("dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var what = gold ? $"Vàng tiền tệ {currency}" : currency == "VND" ? "Tiền mặt" : $"Ngoại tệ {currency}";
        if (diff > 0) return new("PT", cashAccount, SurplusAccount, diff, $"{what} thừa khi kiểm kê quỹ {countNo} ngày {day}, chờ xử lý");
        if (diff < 0) return new("PC", ShortageAccount, cashAccount, -diff, $"{what} thiếu khi kiểm kê quỹ {countNo} ngày {day}, chờ xử lý");
        return null;
    }

    /// <summary>Mệnh giá giấy bạc đang lưu hành của các ngoại tệ thường gặp — dòng sẵn trên bảng 08b-TT; tiền xu, loại khác người dùng tự thêm.</summary>
    public static readonly IReadOnlyDictionary<string, decimal[]> ForeignNotes = new Dictionary<string, decimal[]>
    {
        ["USD"] = [100, 50, 20, 10, 5, 2, 1],
        ["EUR"] = [500, 200, 100, 50, 20, 10, 5],
        ["JPY"] = [10_000, 5_000, 2_000, 1_000],
        ["CNY"] = [100, 50, 20, 10, 5, 1],
        ["KRW"] = [50_000, 10_000, 5_000, 1_000],
        ["GBP"] = [50, 20, 10, 5],
        ["AUD"] = [100, 50, 20, 10, 5],
        ["CAD"] = [100, 50, 20, 10, 5],
        ["SGD"] = [1_000, 100, 50, 10, 5, 2],
        ["HKD"] = [1_000, 500, 100, 50, 20, 10],
        ["THB"] = [1_000, 500, 100, 50, 20],
        ["TWD"] = [2_000, 1_000, 500, 200, 100],
        ["CHF"] = [1_000, 200, 100, 50, 20, 10],
    };

    /// <summary>
    /// Loại miếng / nhẫn vàng thường gặp theo đơn vị tính (khối lượng một cái): chỉ → miếng 1 lượng (10 chỉ), 5 chỉ, 2 chỉ, 1 chỉ, nửa chỉ;
    /// lượng → 1, 0,5, 0,2, 0,1 lượng; đơn vị khác (gram…) người dùng tự thêm.
    /// </summary>
    public static decimal[] GoldPieces(string? unit) => (unit ?? "").Trim().ToLowerInvariant() switch
    {
        "chỉ" or "chi" => [10, 5, 2, 1, 0.5m],
        "lượng" or "luong" or "cây" => [1, 0.5m, 0.2m, 0.1m],
        _ => [],
    };

    /// <summary>
    /// Mệnh giá chuẩn hiện sẵn trên bảng kiểm kê: VND, ngoại tệ theo mã (không có trong danh sách → trống, người dùng tự thêm);
    /// vàng tiền tệ (<paramref name="goldUnit"/> khác null) theo đơn vị tính.
    /// </summary>
    public static decimal[] Standard(string currency, string? goldUnit = null)
        => goldUnit is not null ? GoldPieces(goldUnit) : currency == "VND" ? Denominations : ForeignNotes.GetValueOrDefault(currency) ?? [];

    /// <summary>Tỷ giá ghi sổ bình quân của quỹ ngoại tệ = VNĐ trên sổ / nguyên tệ trên sổ; quỹ không còn ngoại tệ → null.</summary>
    public static decimal? BookRate(decimal bookFc, decimal bookVnd)
        => bookFc > 0 && bookVnd > 0 ? decimal.Round(bookVnd / bookFc, 4, MidpointRounding.AwayFromZero) : null;

    public sealed record Foreign(decimal BookFc, decimal BookVnd, decimal CountedFc, decimal Rate, decimal DiffFc, decimal DiffVnd, decimal CountedVnd);

    /// <summary>
    /// Bảng 08b-TT: chênh lệch nguyên tệ III = I − II (dương = thiếu); quy ra VNĐ theo tỷ giá quy đổi, làm tròn đúng như dòng chứng từ
    /// (|nguyên tệ| × tỷ giá, làm tròn đồng) để phiếu xử lý ghi đúng số này; VNĐ của số thực tế = VNĐ trên sổ − VNĐ chênh lệch
    /// (giá trị ghi sổ của số tiền còn lại sau khi ghi nhận chênh lệch, không lẫn chênh lệch tỷ giá cuối kỳ).
    /// </summary>
    public static Foreign ForeignResult(decimal bookFc, decimal bookVnd, decimal countedFc, decimal rate)
    {
        var diffFc = bookFc - countedFc;
        var diffVnd = Math.Sign(diffFc) * decimal.Round(Math.Abs(diffFc) * rate, 0, MidpointRounding.AwayFromZero);
        return new(bookFc, bookVnd, countedFc, rate, diffFc, diffVnd, bookVnd - diffVnd);
    }

    /// <summary>Bảng mệnh giá đầy đủ: các mệnh giá chuẩn (số tờ 0 nếu chưa đếm) + mệnh giá khác người dùng thêm, xếp giảm dần.</summary>
    public static List<Denom> Normalize(IEnumerable<Denom>? input, string currency = "VND", string? goldUnit = null)
    {
        var map = (input ?? []).GroupBy(x => x.Value).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        foreach (var v in Standard(currency, goldUnit)) map.TryAdd(v, 0);
        return map.OrderByDescending(x => x.Key).Select(x => new Denom(x.Key, x.Value)).ToList();
    }
}
