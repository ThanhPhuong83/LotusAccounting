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

    /// <param name="chosen">Mã người dùng chọn riêng cho dòng; 0 = người dùng bỏ mã tự ghép; null = theo danh mục.</param>
    public Hit Resolve(int? chosen, string? code, string? name, IReadOnlyDictionary<string, int> maps) => chosen switch
    {
        0 => None,
        int id when byId.TryGetValue(id, out var it) => new(it, "chosen"),
        _ => Auto(code, name, maps),
    };
}
