using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một quan hệ định mức: 1 đơn vị sản phẩm cần PerUnit vật tư (gồm hao hụt).</summary>
public sealed record BomEdge(int ProductId, int MaterialId, decimal PerUnit);

/// <summary>Nút của cây cấu trúc: SL cho 1 đơn vị mặt hàng gốc; Amount = tiền vật tư (nút có định mức thì cộng các nút con).</summary>
public sealed record BomNode(int Level, int ItemId, decimal PerParent, decimal PerRoot, bool HasBom, decimal Amount);

/// <summary>Nơi dùng vật tư: sản phẩm ở cấp Level dùng PerUnit vật tư cho 1 sản phẩm (đã nhân qua các cấp).</summary>
public sealed record BomUse(int Level, int ProductId, int ViaId, decimal PerUnit);

/// <summary>Quy tắc định mức (263): ngày bắt đầu của bản mới, định mức lặp vòng, cây cấu trúc, nơi dùng.</summary>
public static class Boms
{
    public static readonly Dictionary<string, string> Kinds = new() { ["production"] = "Sản xuất", ["subcontract"] = "Gia công ngoài", ["trial"] = "Làm thử" };

    private const int MaxDepth = 30;

    /// <summary>
    /// Ngày bắt đầu của bản mới. Không ghi ngày = sửa bản đang dùng (cùng ngày bắt đầu). Có ngày thì không trước ngày bắt đầu của bản đang dùng: các kỳ trước
    /// đã tính theo bản cũ. Trùng ngày bắt đầu một bản đã có = sửa bản đó.
    /// </summary>
    public static DateTime? Start(DateTime? requested, bool hasCurrent, DateTime? currentFrom)
    {
        if (requested?.Date is not DateTime d) return hasCurrent ? currentFrom : null;
        if (hasCurrent && currentFrom is DateTime c && d < c.Date)
            throw new ErpException($"Áp dụng từ ngày phải sau {c:dd'/'MM'/'yyyy} (bản đang dùng bắt đầu ngày đó).");
        return d;
    }

    /// <summary>Đường vòng nếu sản phẩm dùng các vật tư này (vd A → B → A); null = không lặp. edges: định mức của các sản phẩm khác.</summary>
    public static List<int>? Cycle(int productId, IEnumerable<int> materials, IEnumerable<(int ProductId, int MaterialId)> edges)
    {
        var next = edges.Where(e => e.ProductId != productId).ToLookup(e => e.ProductId, e => e.MaterialId);
        var seen = new HashSet<int>();
        List<int>? Walk(int item, List<int> path)
        {
            if (item == productId) return [.. path, item];
            if (!seen.Add(item)) return null;
            foreach (var m in next[item])
                if (Walk(m, [.. path, item]) is { } found) return found;
            return null;
        }
        foreach (var m in materials)
            if (Walk(m, [productId]) is { } c) return c;
        return null;
    }

    /// <summary>Cây cấu trúc theo thứ tự cha trước con; root = định mức của mặt hàng gốc (bộ đang xem), các cấp dưới theo định mức mặc định.</summary>
    public static List<BomNode> Tree(int productId, IReadOnlyCollection<BomEdge> root, IEnumerable<BomEdge> edges, IReadOnlyDictionary<int, decimal> prices)
    {
        var next = edges.ToLookup(e => e.ProductId);
        var rows = new List<BomNode>();
        decimal Add(BomEdge e, int level, decimal perRoot, HashSet<int> above)
        {
            var children = level >= MaxDepth || above.Contains(e.MaterialId) ? [] : next[e.MaterialId].ToList();
            var at = rows.Count;
            rows.Add(new(level, e.MaterialId, e.PerUnit, perRoot, children.Count > 0, 0));
            var amount = children.Count == 0 ? perRoot * prices.GetValueOrDefault(e.MaterialId)
                : children.Sum(c => Add(c, level + 1, perRoot * c.PerUnit, [.. above, e.MaterialId]));
            rows[at] = rows[at] with { Amount = amount };
            return amount;
        }
        foreach (var e in root) Add(e, 1, e.PerUnit, [productId]);
        return rows;
    }

    /// <summary>Mọi sản phẩm dùng vật tư, trực tiếp hoặc qua bán thành phẩm.</summary>
    public static List<BomUse> WhereUsed(int itemId, IEnumerable<BomEdge> edges)
    {
        var by = edges.ToLookup(e => e.MaterialId);
        var rows = new List<BomUse>();
        void Add(int item, int level, decimal per, HashSet<int> path)
        {
            if (level > MaxDepth) return;
            foreach (var e in by[item])
            {
                if (path.Contains(e.ProductId)) continue;
                rows.Add(new(level, e.ProductId, item, per * e.PerUnit));
                Add(e.ProductId, level + 1, per * e.PerUnit, [.. path, e.ProductId]);
            }
        }
        Add(itemId, 1, 1, [itemId]);
        return rows;
    }
}
