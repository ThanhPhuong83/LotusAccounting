namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một nhóm thuế suất của hoá đơn mua khi nhận hoá đơn: tiền hàng chưa thuế, thuế GTGT. Rate null = không chịu thuế / không kê thuế.</summary>
public sealed record ReceiptGroup(decimal? Rate, decimal Base, decimal Vat);

/// <summary>Hàng về trước, hoá đơn về sau (117): tính thuế mặc định khi nhận hoá đơn và kiểm số người dùng nhập.</summary>
public static class InvoiceReceipts
{
    public static readonly decimal[] Rates = [0m, 5m, 8m, 10m];

    public static decimal Vat(decimal net, decimal? rate)
        => rate is decimal r && r > 0 ? Math.Round(net * r / 100m, 0, MidpointRounding.AwayFromZero) : 0m;

    /// <summary>
    /// Nhóm mặc định của một hoá đơn mua: tiền hàng (sau chiết khấu) gộp theo thuế suất của mặt hàng; chi phí mua của chính người bán cộng vào nhóm
    /// có tiền hàng lớn nhất (cùng trên hoá đơn sẽ nhận).
    /// </summary>
    public static List<ReceiptGroup> DefaultGroups(IEnumerable<(decimal? Rate, decimal Net)> lines, decimal sellerCosts)
    {
        var groups = lines.GroupBy(l => l.Rate).Select(g => (Rate: g.Key, Base: g.Sum(x => x.Net))).Where(g => g.Base != 0)
            .OrderByDescending(g => g.Base).ToList();
        if (sellerCosts != 0)
        {
            if (groups.Count == 0) groups.Add((null, 0m));
            groups[0] = (groups[0].Rate, groups[0].Base + sellerCosts);
        }
        return groups.Select(g => new ReceiptGroup(g.Rate, g.Base, Vat(g.Base, g.Rate))).ToList();
    }

    /// <summary>Kiểm các nhóm người dùng nhập cho một hoá đơn mua: thuế suất hợp lệ, tiền hàng cộng lại đúng tiền hàng đã ghi, thuế không âm, không lệch quá 1% (tối thiểu 10 đ).</summary>
    public static string? Check(string purchaseNo, decimal purchaseNet, IReadOnlyList<ReceiptGroup> groups)
    {
        if (groups.Count == 0) return $"{purchaseNo}: chưa có dòng thuế.";
        foreach (var g in groups)
        {
            if (g.Rate is decimal r && !Rates.Contains(r)) return $"{purchaseNo}: thuế suất {r}% không hợp lệ (0, 5, 8, 10 hoặc không chịu thuế).";
            if (g.Vat < 0 || g.Base < 0) return $"{purchaseNo}: tiền hàng, tiền thuế không được âm.";
            if (decimal.Round(g.Vat, 0) != g.Vat || decimal.Round(g.Base, 0) != g.Base) return $"{purchaseNo}: tiền hàng, tiền thuế là số nguyên đồng.";
            if (g.Rate is null or 0 && g.Vat != 0) return $"{purchaseNo}: hàng không chịu thuế / thuế suất 0% không có tiền thuế.";
            var expect = Vat(g.Base, g.Rate);
            if (Math.Abs(g.Vat - expect) > Math.Max(10m, expect / 100m))
                return $"{purchaseNo}: tiền thuế {g.Vat:N0} lệch nhiều so với {g.Rate}% × {g.Base:N0} = {expect:N0} — kiểm tra lại hoá đơn.";
        }
        if (groups.Sum(g => g.Base) != purchaseNet)
            return $"{purchaseNo}: tiền hàng trên hoá đơn ({groups.Sum(g => g.Base):N0}) khác tiền hàng đã ghi ({purchaseNet:N0}) — giá trên hoá đơn khác thì sửa hoá đơn mua "
                   + "trước khi nhận, hoặc ghi giảm giá hàng mua sau.";
        return null;
    }
}
