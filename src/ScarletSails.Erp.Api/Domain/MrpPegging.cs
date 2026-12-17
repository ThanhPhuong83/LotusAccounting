namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một nút của cây truy nhu cầu: chứng từ / lệnh dự kiến, phần SL liên quan, số ngày muộn so với nhu cầu nó phục vụ (đã cộng phần muộn của cấp dưới).</summary>
public sealed record PegNode(int ItemId, decimal Quantity, string Kind, int? Doc, string Source, DateTime Date, int LateDays, List<PegNode> Children);

/// <summary>Đơn bán chịu ảnh hưởng: SL đơn bán lấy từ nguồn đang xét (qua các cấp), muộn dự kiến lớn nhất.</summary>
public sealed record PegSale(int OrderId, int ItemId, string Source, DateTime Date, decimal Quantity, int LateDays);

/// <summary>
/// Truy nhu cầu (268) trên các cặp nguồn – nhu cầu của lần hoạch định. Đi lên: đơn mua / lệnh → lệnh dùng nó → … → đơn bán. Đi xuống: đơn bán / lệnh → nguồn → vật tư của nguồn.
/// Số ngày muộn cộng dồn: vật tư về muộn thì lệnh dùng nó muộn theo.
/// </summary>
public static class MrpPegging
{
    private const int MaxDepth = 15;

    private static bool Planned(string kind) => kind is "PLAN" or "MPS" or "BYP";

    /// <summary>Phụ phẩm đi theo lệnh sinh ra nó: lệnh muộn thì phụ phẩm muộn.</summary>
    private static string Root(string kind) => Planned(kind) ? "PLAN" : kind == "BY" ? "MO" : kind;

    /// <summary>Nguồn (kind, doc) đang phục vụ ai.</summary>
    public static (List<PegNode> Tree, List<PegSale> Sales) Serves(IReadOnlyCollection<MrpPeg> pegs, string kind, int doc)
    {
        var from = pegs.Where(p => p.FromDoc is not null && !(p.FromKind is "BY" or "BYP" && p.ToKind == "FREE")).ToLookup(p => (Root(p.FromKind), p.FromDoc!.Value));
        // Phụ phẩm có thể dùng lại cho chính lệnh sinh ra nó: không đi lại nút đang đứng trên đường đi.
        var path = new HashSet<(string, int)>();
        var sales = new List<PegSale>();
        List<PegNode> Walk(string k, int d, int delay, int depth)
        {
            if (!path.Add((k, d))) return [];
            List<PegNode> r = [.. from[(k, d)].OrderBy(p => p.ToDate).Select(p =>
        {
            var late = Math.Max(0, (p.FromDate.AddDays(delay) - p.ToDate).Days);
            if (p.ToKind == "SO" && p.ToDoc is int so) sales.Add(new PegSale(so, p.ItemId, p.ToSource, p.ToDate, p.Quantity, late));
            var up = p.ToKind switch { "DEP" => "PLAN", "MO" or "SC" => p.ToKind, _ => null };
            return new PegNode(p.ItemId, p.Quantity, p.ToKind, p.ToDoc, p.ToSource, p.ToDate, p.ToKind == "FREE" ? 0 : late,
                up is not null && p.ToDoc is int next && depth < MaxDepth ? Walk(up, next, late, depth + 1) : []);
        })];
            path.Remove((k, d));
            return r;
        }
        var tree = Walk(Root(kind), doc, 0, 0);
        return (tree, [.. sales.GroupBy(s => (s.OrderId, s.ItemId, s.Date)).Select(g => g.First() with { Quantity = g.Sum(x => x.Quantity), LateDays = g.Max(x => x.LateDays) })
            .OrderByDescending(s => s.LateDays).ThenBy(s => s.Date)]);
    }

    /// <summary>Nhu cầu của (kind, doc) đang được đáp ứng từ đâu.</summary>
    public static List<PegNode> Sources(IReadOnlyCollection<MrpPeg> pegs, string kind, int doc)
    {
        var to = pegs.Where(p => p.ToDoc is not null).ToLookup(p => (p.ToKind, p.ToDoc!.Value));
        var path = new HashSet<(string, int)>();
        List<PegNode> Walk(string k, int d, int depth)
        {
            if (!path.Add((k, d))) return [];
            List<PegNode> r = [.. to[(k, d)].OrderBy(p => p.ToDate).ThenBy(p => p.FromDate).Select(p =>
        {
            var down = Planned(p.FromKind) ? "DEP" : p.FromKind is "MO" or "BY" ? "MO" : p.FromKind == "SC" ? "SC" : null;
            List<PegNode> children = down is not null && p.FromDoc is int next && depth < MaxDepth ? Walk(down, next, depth + 1) : [];
            // Vật tư muộn thì lệnh muộn thêm bấy nhiêu ngày.
            var delay = children.Count == 0 ? 0 : children.Max(c => c.LateDays);
            var late = p.FromKind is "OH" or "NONE" ? 0 : Math.Max(0, (p.FromDate.AddDays(delay) - p.ToDate).Days);
            return new PegNode(p.ItemId, p.Quantity, p.FromKind, p.FromDoc, p.FromSource, p.FromDate, late, children);
        })];
            path.Remove((k, d));
            return r;
        }
        return Walk(Planned(kind) ? "DEP" : kind, doc, 0);
    }
}
