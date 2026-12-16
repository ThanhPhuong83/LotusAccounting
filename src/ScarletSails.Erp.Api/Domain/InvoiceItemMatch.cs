namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Dò mã hàng cho dòng hoá đơn mua đọc từ tệp. Thứ tự: bảng ghép mã theo người bán → mã hàng trên hoá đơn → tên hàng (bỏ dấu, hoa thường).
/// Nhiều mặt hàng trùng tên thì không tự chọn — dòng chờ người dùng ghép.
/// </summary>
public sealed class InvoiceItemMatch
{
    public sealed record Item(int Id, string Code, string Name, string ItemType);
    /// <param name="By">remembered | code | name | chosen; null = chưa có mã.</param>
    public sealed record Hit(Item? Item, string? By);
    private static readonly Hit None = new(null, null);

    private readonly Dictionary<int, Item> byId;
    private readonly Dictionary<string, Item> byCode;
    private readonly Dictionary<string, Item?> byName;

    /// <param name="items">Mặt hàng đang dùng của đơn vị.</param>
    public InvoiceItemMatch(IEnumerable<Item> items)
    {
        var list = items.ToList();
        byId = list.ToDictionary(x => x.Id);
        byCode = list.GroupBy(x => x.Code.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        byName = list.GroupBy(x => Key(x.Name)).Where(g => g.Key != "").ToDictionary(g => g.Key, g => g.Count() == 1 ? g.First() : null);
    }

    /// <summary>Khoá của tên hàng trong bảng ghép mã.</summary>
    public static string Key(string? name) => BankRecon.Norm(name) is var k && k.Length > 300 ? k[..300] : k;

    /// <param name="maps">Bảng ghép mã của người bán: khoá tên hàng → mặt hàng.</param>
    public Hit Auto(string? code, string? name, IReadOnlyDictionary<string, int> maps)
    {
        var key = Key(name);
        if (maps.TryGetValue(key, out var id) && byId.TryGetValue(id, out var m)) return new(m, "remembered");
        if (!string.IsNullOrWhiteSpace(code) && byCode.TryGetValue(code.Trim(), out var c)) return new(c, "code");
        return byName.TryGetValue(key, out var n) && n is not null ? new(n, "name") : None;
    }

    /// <summary>
    /// Mặt hàng gần giống khi chữ đọc từ ảnh sai vài ký tự (BANO1 ↔ BAN01, mất dấu, thiếu chữ): giống nhất trước. Chỉ để gợi ý — không tự ghép.
    /// </summary>
    public List<Item> Suggest(string? code, string? name, int take = 3)
    {
        string c = Loose(code), n = Key(name);
        return byId.Values.Select(x => (Item: x, Score: Math.Max(c.Length < 3 ? 0 : Like(c, Loose(x.Code)), n.Length < 4 ? 0 : Like(n, Key(x.Name)))))
            .Where(x => x.Score >= 0.72).OrderByDescending(x => x.Score).ThenBy(x => x.Item.Code, StringComparer.Ordinal).Take(take).Select(x => x.Item).ToList();
    }

    /// <summary>Mã hàng bỏ khác biệt hay nhầm khi nhận dạng: O↔0, I / L↔1, S↔5, B↔8.</summary>
    private static string Loose(string? code) => BankRecon.Norm(code).Replace(" ", "").Replace('o', '0').Replace('i', '1').Replace('l', '1').Replace('s', '5').Replace('b', '8');

    /// <summary>Độ giống 0–1 theo số ký tự phải sửa.</summary>
    public static double Like(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var max = Math.Max(a.Length, b.Length);
        if (Math.Abs(a.Length - b.Length) > max * 0.28) return 0;
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        var cur = new int[b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++) cur[j] = Math.Min(Math.Min(cur[j - 1], prev[j]) + 1, prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return 1 - (double)prev[b.Length] / max;
    }

    /// <param name="chosen">Mã người dùng chọn riêng cho dòng; 0 = người dùng bỏ mã tự ghép; null = theo danh mục.</param>
    public Hit Resolve(int? chosen, string? code, string? name, IReadOnlyDictionary<string, int> maps) => chosen switch
    {
        0 => None,
        int id when byId.TryGetValue(id, out var it) => new(it, "chosen"),
        _ => Auto(code, name, maps),
    };
}
