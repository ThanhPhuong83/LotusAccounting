namespace ScarletSails.Erp.Api.Domain;

/// <summary>Thành phẩm của một lệnh tính tới ngày cuối kỳ: SL kế hoạch, SL thu được, định mức cho 1 sản phẩm (để chia vật tư, ước tính dở dang).</summary>
public sealed record CustomsOutput(int ProductId, decimal Planned, decimal Completed, IReadOnlyDictionary<int, decimal> PerUnit);

/// <summary>Vật tư của lệnh tính tới ngày cuối kỳ: đưa vào sản xuất, thu hồi nhập lại kho.</summary>
public sealed record CustomsIssue(int MaterialId, decimal Input, decimal Returned);

/// <param name="Open">Lệnh còn đang làm: vật tư chưa dùng hết còn nằm trên dây chuyền.</param>
public sealed record CustomsOrder(bool Open, List<CustomsOutput> Outputs, List<CustomsIssue> Issues);

/// <param name="Wip">Dở dang trên dây chuyền: số người dùng nhập, không nhập thì ước tính.</param>
public sealed record CustomsMaterial(int MaterialId, decimal Input, decimal Returned, decimal Wip, decimal WipEstimated)
{
    public decimal Used => Input - Returned - Wip;
}

public sealed record CustomsProduct(int ProductId, decimal Completed, List<CustomsMaterial> Materials);

/// <summary>
/// Định mức thực tế của sản phẩm xuất khẩu theo hướng dẫn mẫu 27 Phụ lục II, mẫu 16/ĐMTT/GSQL (Thông tư 121/2025/TT-BTC):
/// định mức = (vật tư đưa vào sản xuất − thu hồi − đang dở dang trên dây chuyền) / tổng sản phẩm thu được, tính tới thời điểm xác định định mức;
/// gồm cả phần tiêu hao, tạo thành phế liệu, phế phẩm.
/// </summary>
public static class CustomsNorms
{
    /// <summary>
    /// Khoá vật tư khách giao (nhận gia công, 271): số âm của mã mặt hàng, để tách khỏi cùng vật tư do đơn vị tự cung ứng trong một sản phẩm.
    /// Vật tư khách giao luôn là lá khi quy đổi (không phải bán thành phẩm tự làm).
    /// </summary>
    public static int SuppliedKey(int itemId) => -itemId;
    public static bool IsSupplied(int key) => key < 0;
    public static int ItemOf(int key) => Math.Abs(key);

    /// <summary>Hạn nộp báo cáo quyết toán: ngày thứ 90 kể từ ngày kết thúc năm tài chính (khoản 3 Điều 60).</summary>
    public static DateTime Deadline(DateTime periodEnd) => periodEnd.Date.AddDays(90);

    /// <summary>
    /// Gộp các lệnh theo sản phẩm. Lệnh nhiều thành phẩm: chia vật tư theo định mức × SL kế hoạch, vật tư ngoài định mức chia theo SL kế hoạch.
    /// Dở dang ước tính của lệnh còn làm dở = số đã đưa vào vượt định mức của SL đã thu được; wip: số người dùng nhập theo (sản phẩm, vật tư).
    /// </summary>
    public static Dictionary<int, CustomsProduct> Compute(IEnumerable<CustomsOrder> orders, IReadOnlyDictionary<(int ProductId, int MaterialId), decimal> wip)
    {
        var done = new Dictionary<int, decimal>();
        var acc = new Dictionary<(int, int), (decimal In, decimal Ret, decimal Wip)>();
        foreach (var o in orders)
        {
            foreach (var p in o.Outputs) done[p.ProductId] = done.GetValueOrDefault(p.ProductId) + p.Completed;
            foreach (var m in o.Issues)
            {
                var inNorm = o.Outputs.Any(p => p.PerUnit.GetValueOrDefault(m.MaterialId) > 0);
                decimal Weight(CustomsOutput p) => inNorm ? p.PerUnit.GetValueOrDefault(m.MaterialId) * p.Planned : p.Planned;
                var total = o.Outputs.Sum(Weight);
                if (total <= 0) continue;
                foreach (var p in o.Outputs)
                {
                    var share = Weight(p) / total;
                    if (share == 0) continue;
                    var (input, returned) = (m.Input * share, m.Returned * share);
                    decimal left = 0;
                    if (o.Open && p.Completed < p.Planned)
                        left = inNorm ? Math.Max(0, input - returned - p.PerUnit.GetValueOrDefault(m.MaterialId) * p.Completed) : (input - returned) * (1 - p.Completed / p.Planned);
                    var cur = acc.GetValueOrDefault((p.ProductId, m.MaterialId));
                    acc[(p.ProductId, m.MaterialId)] = (cur.In + input, cur.Ret + returned, cur.Wip + left);
                }
            }
        }
        static decimal R(decimal v) => decimal.Round(v, 6, MidpointRounding.AwayFromZero);
        return done.Where(d => d.Value > 0).ToDictionary(d => d.Key, d => new CustomsProduct(d.Key, d.Value, acc.Where(a => a.Key.Item1 == d.Key)
            .Select(a => new CustomsMaterial(a.Key.Item2, R(a.Value.In), R(a.Value.Ret), wip.TryGetValue(a.Key, out var w) ? w : R(a.Value.Wip), R(a.Value.Wip))).ToList()));
    }

    /// <summary>Vật tư cho 1 sản phẩm, bán thành phẩm tự làm quy đổi về vật tư cấu thành theo định mức thực tế của nó.</summary>
    public static Dictionary<int, decimal> Expand(int productId, IReadOnlyDictionary<int, CustomsProduct> products)
    {
        var result = new Dictionary<int, decimal>();
        void Add(int id, decimal times, HashSet<int> path)
        {
            var p = products[id];
            foreach (var m in p.Materials)
            {
                var per = times * m.Used / p.Completed;
                if (per == 0) continue;
                if (!path.Contains(m.MaterialId) && products.TryGetValue(m.MaterialId, out var sub) && sub.Materials.Count > 0) Add(m.MaterialId, per, [.. path, m.MaterialId]);
                else result[m.MaterialId] = result.GetValueOrDefault(m.MaterialId) + per;
            }
        }
        if (products.ContainsKey(productId)) Add(productId, 1, [productId]);
        return result;
    }

    /// <summary>Dòng theo nguồn: nhập khẩu để trống ghi chú, mua trong nước ghi X, cả hai nguồn thì tách hai dòng theo tỷ lệ nhập khẩu; không xây dựng được định mức ghi KXDĐM, không ghi lượng.</summary>
    public static List<(decimal? Quantity, string Note)> BySource(decimal quantity, string source, decimal importPercent, bool noNorm)
    {
        static decimal R(decimal v) => decimal.Round(v, 6, MidpointRounding.AwayFromZero);
        if (noNorm) return [(null, "KXDĐM")];
        if (source == "import") return [(R(quantity), "")];
        if (source != "mixed") return [(R(quantity), "X")];
        var import = R(quantity * importPercent / 100);
        return [(import, ""), (R(quantity) - import, "X")];
    }
}
