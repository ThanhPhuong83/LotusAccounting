namespace ScarletSails.Erp.Api.Domain;

/// <summary>Kiểm kê quỹ tiền mặt: đếm theo mệnh giá, so với sổ quỹ, phiếu xử lý chênh lệch (thừa → phiếu thu Có 3381, thiếu → phiếu chi Nợ 1381).</summary>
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

    public static string? Problem(IReadOnlyList<Denom> d)
    {
        if (d.Any(x => x.Value <= 0)) return "Mệnh giá phải lớn hơn 0.";
        if (d.Any(x => x.Value != decimal.Truncate(x.Value))) return "Mệnh giá là số nguyên đồng.";
        if (d.Any(x => x.Count < 0)) return "Số tờ không được âm.";
        if (d.GroupBy(x => x.Value).Any(g => g.Count() > 1)) return "Mỗi mệnh giá chỉ một dòng.";
        return null;
    }

    /// <summary>Chênh lệch theo mẫu 08a-TT: III = I (sổ quỹ) − II (kiểm kê); dương = thiếu, âm = thừa.</summary>
    public static decimal Difference(decimal book, decimal counted) => book - counted;

    /// <summary>Phiếu xử lý chênh lệch chờ giải quyết; không chênh lệch → null.</summary>
    public static Settlement? Settle(decimal book, decimal counted, string cashAccount, string countNo, DateTime date)
    {
        var diff = counted - book;
        var day = date.ToString("dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture);
        if (diff > 0) return new("PT", cashAccount, SurplusAccount, diff, $"Tiền mặt thừa khi kiểm kê quỹ {countNo} ngày {day}, chờ xử lý");
        if (diff < 0) return new("PC", ShortageAccount, cashAccount, -diff, $"Tiền mặt thiếu khi kiểm kê quỹ {countNo} ngày {day}, chờ xử lý");
        return null;
    }

    /// <summary>Bảng mệnh giá đầy đủ: các mệnh giá chuẩn (số tờ 0 nếu chưa đếm) + mệnh giá khác người dùng thêm, xếp giảm dần.</summary>
    public static List<Denom> Normalize(IEnumerable<Denom>? input)
    {
        var map = (input ?? []).GroupBy(x => x.Value).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        foreach (var v in Denominations) map.TryAdd(v, 0);
        return map.OrderByDescending(x => x.Key).Select(x => new Denom(x.Key, x.Value)).ToList();
    }
}
