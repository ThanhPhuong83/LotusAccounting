namespace ScarletSails.Erp.Api.Domain;

/// <summary>Hộp hoá đơn đầu vào (119): nhóm thuế suất của hoá đơn XML, trạng thái đối chiếu với sổ, chọn hoá đơn mua chờ hoá đơn khớp tiền.</summary>
public static class InputInvoices
{
    /// <summary>Chênh lệch làm tròn chấp nhận khi so tiền hàng / thuế hoá đơn với chứng từ (đ).</summary>
    public const decimal Tolerance = 10m;

    /// <summary>Chứng từ đã ghi hoá đơn này: loại, số, tiền hàng, thuế (VND).</summary>
    public sealed record Booked(long VoucherId, string VoucherType, string VoucherNo, decimal Net, decimal Vat);

    /// <summary>
    /// Trạng thái: ignored (đã bỏ qua) · booked (một chứng từ, khớp tiền) · diff (một chứng từ, lệch tiền / thuế) · dup (hạch toán trùng — nhiều chứng từ) ·
    /// pending (chưa hạch toán, người bán còn hàng về chờ hoá đơn — nhận hoá đơn) · missing (chưa hạch toán).
    /// </summary>
    public static string Status(bool ignored, decimal net, decimal vat, IReadOnlyList<Booked> booked, bool supplierPending)
    {
        if (ignored) return "ignored";
        if (booked.Count > 1) return "dup";
        if (booked.Count == 1)
            return Math.Abs(booked[0].Net - net) > Tolerance || Math.Abs(booked[0].Vat - vat) > Tolerance ? "diff" : "booked";
        return supplierPending ? "pending" : "missing";
    }

    /// <summary>
    /// Nhóm thuế suất (VND) từ dòng hoá đơn: tiền hàng theo thuế suất; chênh với tổng tiền hàng (chiết khấu cả hoá đơn) và tổng thuế dồn vào nhóm lớn nhất.
    /// </summary>
    public static List<ReceiptGroup> Groups(IEnumerable<(decimal? Rate, decimal Net)> lines, decimal totalNet, decimal totalVat)
    {
        var g = lines.GroupBy(l => l.Rate).Select(x => (Rate: x.Key, Base: Math.Round(x.Sum(y => y.Net), 0))).Where(x => x.Base != 0)
            .OrderByDescending(x => x.Base).ToList();
        if (g.Count == 0) g.Add((totalVat > 0 ? 10m : null, 0));
        var baseFix = Math.Round(totalNet, 0) - g.Sum(x => x.Base);
        g[0] = (g[0].Rate, g[0].Base + baseFix);
        var res = g.Select(x => new ReceiptGroup(x.Rate, x.Base, InvoiceReceipts.Vat(x.Base, x.Rate))).ToList();
        var vatFix = Math.Round(totalVat, 0) - res.Sum(x => x.Vat);
        if (vatFix != 0)
        {
            var k = res.FindIndex(x => x.Rate is > 0);
            if (k >= 0) res[k] = res[k] with { Vat = res[k].Vat + vatFix };
        }
        return res;
    }

    /// <summary>
    /// Hoá đơn mua chờ hoá đơn của người bán có tổng tiền hàng bằng tiền hàng hoá đơn (±1 đ): một hoá đơn mua khớp → nó; không thì tìm tổ hợp (tối đa 12 hoá đơn
    /// mua cũ nhất), ưu tiên ít hoá đơn mua, cũ trước. Không có → rỗng.
    /// </summary>
    public static List<long> PickPurchases(decimal net, IReadOnlyList<(long Id, decimal Net)> pending)
    {
        var one = pending.FirstOrDefault(p => Math.Abs(p.Net - net) <= 1);
        if (one.Id != 0) return [one.Id];
        var c = pending.Take(12).ToList();
        List<long>? best = null;
        for (var mask = 1; mask < 1 << c.Count; mask++)
        {
            var pick = Enumerable.Range(0, c.Count).Where(i => (mask & (1 << i)) != 0).ToList();
            if (Math.Abs(pick.Sum(i => c[i].Net) - net) > 1) continue;
            if (best is null || pick.Count < best.Count) best = pick.Select(i => c[i].Id).ToList();
        }
        return best ?? [];
    }
}
