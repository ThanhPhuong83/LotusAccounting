using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Dung sai đối chiếu hoá đơn mua với đơn mua (154): % đơn giá cao hơn, % số lượng luỹ kế vượt số đặt.</summary>
public sealed record MatchTolerance(decimal PricePercent, decimal QtyPercent);

/// <summary>
/// Một dòng đơn mua được hoá đơn mua tham chiếu (gộp các dòng hoá đơn cùng dòng đơn — vd chia lô).
/// </summary>
/// <param name="Net">Tiền hàng sau chiết khấu của các dòng hoá đơn này (loại tiền hoá đơn).</param>
/// <param name="OrderNet">Tiền hàng sau chiết khấu của dòng đơn mua (loại tiền đơn).</param>
/// <param name="InvoicedBefore">Số lượng các hoá đơn mua khác đã ghi sổ theo dòng đơn này (trừ hàng đã trả lại).</param>
/// <param name="SameCurrency">Hoá đơn và đơn cùng loại tiền — khác loại tiền thì không so đơn giá.</param>
public sealed record MatchLine(int LineNo, string ItemCode, string OrderNo, decimal Quantity, decimal Net, decimal OrderQuantity, decimal OrderNet,
    decimal InvoicedBefore, bool SameCurrency);

/// <summary>
/// Kiểm hoá đơn mua theo đơn mua: đơn giá sau chiết khấu cao hơn đơn mua quá dung sai, hoặc số lượng luỹ kế đã lên hoá đơn vượt số đặt quá dung sai
/// → hoá đơn bị chặn thanh toán. Giá thấp hơn / lên hoá đơn thiếu không chặn (có lợi cho mình / còn chờ hoá đơn sau).
/// </summary>
public static class InvoiceMatch
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static string N(decimal v) => v.ToString("#,0.###", Vi);

    public static List<string> Check(IEnumerable<MatchLine> lines, MatchTolerance tol)
    {
        var issues = new List<string>();
        foreach (var l in lines.OrderBy(x => x.LineNo))
        {
            var label = $"Dòng {l.LineNo} ({l.ItemCode}, đơn {l.OrderNo})";
            if (l.SameCurrency && l.Quantity > 0 && l.OrderQuantity > 0 && l.OrderNet > 0)
            {
                var price = Math.Round(l.Net / l.Quantity, 2);
                var orderPrice = Math.Round(l.OrderNet / l.OrderQuantity, 2);
                var limit = Math.Round(orderPrice * (1 + tol.PricePercent / 100), 2);
                if (price > limit)
                    issues.Add($"{label}: đơn giá {N(price)} cao hơn đơn mua {N(orderPrice)} " +
                               $"(+{N(Math.Round((price - orderPrice) / orderPrice * 100, 2))}%, dung sai {N(tol.PricePercent)}%).");
            }
            var total = l.InvoicedBefore + l.Quantity;
            var qtyLimit = l.OrderQuantity * (1 + tol.QtyPercent / 100);
            if (l.Quantity > 0 && total > qtyLimit)
                issues.Add($"{label}: số lượng đã lên hoá đơn {N(total)}" + (l.InvoicedBefore > 0 ? $" (hoá đơn trước {N(l.InvoicedBefore)})" : "") +
                           $" vượt số đặt {N(l.OrderQuantity)} (dung sai {N(tol.QtyPercent)}%).");
        }
        return issues;
    }

    /// <summary>Nội dung lưu trên chứng từ (null = khớp). Đổi nội dung thì lần gỡ chặn trước hết hiệu lực.</summary>
    public static string? Text(IReadOnlyList<string> issues) => issues.Count == 0 ? null : string.Join("\n", issues);

    /// <summary>Kiểm tham số dung sai khi lưu tuỳ chọn đơn vị.</summary>
    public static void ValidateTolerance(decimal pricePercent, decimal qtyPercent)
    {
        if (pricePercent is < 0 or > 100) throw new Infrastructure.ErpException("Dung sai đơn giá hoá đơn mua so với đơn mua từ 0 đến 100%.");
        if (qtyPercent is < 0 or > 100) throw new Infrastructure.ErpException("Dung sai số lượng hoá đơn mua so với đơn mua từ 0 đến 100%.");
    }
}
