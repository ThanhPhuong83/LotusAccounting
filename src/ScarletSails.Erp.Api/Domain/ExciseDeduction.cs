namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Thuế TTĐB được khấu trừ của nguyên liệu (mẫu 01/TTĐB): hàng chịu TTĐB sản xuất từ nguyên liệu chịu TTĐB (nhập khẩu, hoặc mua trực tiếp của cơ sở
/// sản xuất trong nước) được trừ số TTĐB đã nộp / đã trả của nguyên liệu tương ứng với số hàng bán ra trong kỳ.
/// Nguyên liệu dùng = số hàng bán × định mức (gồm hao hụt); lấy theo nhập trước xuất trước từ các lần nhập nguyên liệu (tồn đầu kỳ, hoá đơn mua — phần
/// đã trả lại người bán bị bớt), mỗi lần nhập mang số TTĐB đã nộp / đã trả của nó (0 nếu không có). Tính lần lượt từng tháng từ đầu: tháng trước kỳ dùng
/// hàng nhập đến cuối tháng đó (như lúc khai tháng đó), kỳ đang xem dùng hàng nhập đến cuối kỳ. Thiếu hàng nhập → phần thiếu không được khấu trừ.
/// Hàng bán không chịu TTĐB (xuất khẩu…) vẫn dùng nguyên liệu nhưng không được khấu trừ; hàng bán bị trả lại trừ vào số dùng (âm thì chuyển kỳ sau).
/// </summary>
public static class ExciseDeductionRules
{
    /// <summary>Một lần nhập nguyên liệu: số lượng, TTĐB đã nộp / đã trả (VND).</summary>
    public sealed record Receipt(int MaterialId, DateTime Date, decimal Quantity, decimal Excise);

    /// <summary>Nguyên liệu dùng cho một dòng hàng bán (số hàng × định mức; hàng trả lại âm). Taxed: dòng bán có thuế TTĐB.</summary>
    public sealed record Use(int MaterialId, int ProductId, DateTime Date, decimal Quantity, bool Taxed);

    /// <param name="Shortfall">Số dùng trong kỳ không có hàng nhập tương ứng (không được khấu trừ).</param>
    public sealed record MaterialResult(int MaterialId, decimal UsedQty, decimal TaxedQty, decimal CoveredQty, decimal Deductible,
        decimal PaidQty, decimal PaidExcise, decimal RemainingQty, decimal RemainingExcise, decimal Shortfall);

    public sealed record Result(List<MaterialResult> Materials, Dictionary<int, decimal> ByProduct)
    {
        public decimal Total => Materials.Sum(m => m.Deductible);
    }

    private static decimal Money(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);

    public static Result Compute(IEnumerable<Receipt> receipts, IEnumerable<Use> uses, DateTime from, DateTime to)
    {
        from = from.Date;
        to = to.Date;
        var byMat = receipts.Where(r => r.Date.Date <= to && r.Quantity > 0).GroupBy(r => r.MaterialId).ToDictionary(g => g.Key, g => g.ToList());
        var useByMat = uses.Where(u => u.Date.Date <= to && u.Quantity != 0).GroupBy(u => u.MaterialId).ToDictionary(g => g.Key, g => g.ToList());
        var materials = new List<MaterialResult>();
        var byProduct = new Dictionary<int, decimal>();
        foreach (var (mat, recs) in byMat.OrderBy(x => x.Key))
        {
            // Hàng đợi nhập trước xuất trước: [số còn, TTĐB còn] theo ngày nhập.
            var queue = recs.OrderBy(r => r.Date).Select(r => new[] { r.Quantity, r.Excise }).ToList();
            var dates = recs.OrderBy(r => r.Date).Select(r => r.Date.Date).ToList();
            var head = 0;
            decimal carry = 0;   // số dùng âm (hàng trả lại nhiều hơn bán) chuyển sang kỳ sau

            // Lấy qty đơn vị từ các lần nhập có ngày ≤ until; trả (số lấy được, TTĐB của phần lấy).
            (decimal Qty, decimal Excise) Take(decimal qty, DateTime until)
            {
                decimal got = 0, excise = 0;
                while (qty > got && head < queue.Count && dates[head] <= until)
                {
                    var q = queue[head];
                    var take = Math.Min(q[0], qty - got);
                    var e = take == q[0] ? q[1] : Money(q[1] * take / q[0]);
                    q[0] -= take;
                    q[1] -= e;
                    got += take;
                    excise += e;
                    if (q[0] <= 0) head++;
                }
                return (got, excise);
            }

            var all = useByMat.GetValueOrDefault(mat) ?? [];
            // Các tháng trước kỳ: như lúc khai tháng đó (hàng nhập đến cuối tháng, không quá ngày trước kỳ).
            foreach (var month in all.Where(u => u.Date.Date < from).GroupBy(u => new DateTime(u.Date.Year, u.Date.Month, 1)).OrderBy(g => g.Key))
            {
                var net = month.Sum(u => u.Quantity) + carry;
                carry = Math.Min(net, 0);
                if (net <= 0) continue;
                var until = month.Key.AddMonths(1).AddDays(-1);
                Take(net, until < from ? until : from.AddDays(-1));
            }

            var period = all.Where(u => u.Date.Date >= from).ToList();
            var used = period.Sum(u => u.Quantity);
            var taxedUses = period.Where(u => u.Taxed).ToList();
            var taxed = taxedUses.Sum(u => u.Quantity);
            var netUse = used + carry;
            decimal covered = 0, deductible = 0, shortfall = 0;
            if (netUse > 0)
            {
                var (got, excise) = Take(netUse, to);
                // Chỉ phần hàng chịu TTĐB được khấu trừ.
                var share = used > 0 ? Math.Clamp(taxed / used, 0, 1) : 0;
                covered = got;
                shortfall = netUse - got;
                deductible = Money(excise * share);
                if (deductible != 0 && taxed > 0)
                {
                    // Chia cho từng mặt hàng theo số nguyên liệu dùng (dòng chịu thuế); mặt hàng cuối nhận phần lẻ.
                    var products = taxedUses.GroupBy(u => u.ProductId).Select(g => (g.Key, Qty: g.Sum(u => u.Quantity))).Where(p => p.Qty > 0)
                        .OrderBy(p => p.Key).ToList();
                    var sum = products.Sum(p => p.Qty);
                    decimal given = 0;
                    for (var i = 0; i < products.Count; i++)
                    {
                        var part = i == products.Count - 1 ? deductible - given : Money(deductible * products[i].Qty / sum);
                        byProduct[products[i].Key] = byProduct.GetValueOrDefault(products[i].Key) + part;
                        given += part;
                    }
                }
            }
            var paid = recs.Where(r => r.Date.Date >= from && r.Excise > 0).ToList();
            var left = queue.Skip(head).Where(q => q[1] > 0).ToList();
            materials.Add(new MaterialResult(mat, used, taxed, covered, deductible, paid.Sum(r => r.Quantity), paid.Sum(r => r.Excise),
                left.Sum(q => q[0]), left.Sum(q => q[1]), shortfall));
        }
        return new Result(materials, byProduct);
    }
}
