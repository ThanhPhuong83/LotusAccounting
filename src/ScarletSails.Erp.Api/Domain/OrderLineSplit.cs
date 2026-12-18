using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Số lượng, tiền của một dòng đơn bán (theo loại tiền của đơn). Uom*: đơn vị quy đổi (140); null = dòng nhập theo đơn vị cơ bản.</summary>
public sealed record OrderLineMoney(decimal Quantity, decimal UnitPrice, decimal Amount, decimal DiscountRate, decimal DiscountAmount, decimal? VatRate, decimal VatAmount,
    decimal? UomFactor = null, decimal? UomQuantity = null, decimal? UomPrice = null)
{
    public bool HasUom => UomFactor is decimal f && f > 0 && UomQuantity is not null && UomPrice is not null;
}

/// <summary>
/// Đổi kho xuất / chia dòng đơn bán theo kho: phần chuyển sang kho khác thành dòng mới cùng đơn giá, tỷ lệ chiết khấu, thuế suất —
/// tính tiền như khi lập đơn (thành tiền = số lượng × đơn giá). Dòng gốc giữ phần còn lại: tiền chiết khấu nhập bằng số tiền (không theo tỷ lệ) chia theo số lượng,
/// phần còn lại về dòng gốc để tổng chiết khấu của đơn không đổi.
/// </summary>
public static class OrderLineSplit
{
    /// <summary>Phần <paramref name="qty"/> (đơn vị cơ bản) của dòng. Dòng nhập theo đơn vị quy đổi: số lượng quy đổi phải tròn 3 số lẻ.</summary>
    public static OrderLineMoney Part(OrderLineMoney line, decimal qty, int decimals)
    {
        if (qty <= 0) throw new ErpException("Số lượng chia phải lớn hơn 0.");
        if (decimal.Round(qty, 3) != qty) throw new ErpException("Số lượng chia tối đa 3 số lẻ.");
        if (qty > line.Quantity) throw new ErpException("Số lượng chia vượt số lượng của dòng.");
        decimal? uq = null;
        decimal amount;
        if (line.HasUom)
        {
            var u = qty / line.UomFactor!.Value;
            if (decimal.Round(u, 3) != u)
                throw new ErpException($"Dòng nhập theo đơn vị quy đổi (hệ số {line.UomFactor:0.######}): số lượng chia phải là bội để ra tối đa 3 số lẻ theo đơn vị đó.");
            uq = u;
            amount = TradeRules.Money(u * line.UomPrice!.Value, decimals);
        }
        else amount = TradeRules.Money(qty * line.UnitPrice, decimals);
        var disc = line.DiscountRate > 0
            ? TradeRules.Money(amount * line.DiscountRate / 100, decimals)
            : line.Quantity > 0 ? TradeRules.Money(line.DiscountAmount * qty / line.Quantity, decimals) : 0;
        if (disc > amount) disc = amount;
        var vat = line.VatRate is decimal r && r > 0 ? TradeRules.Money((amount - disc) * r / 100, decimals) : 0;
        return line with { Quantity = qty, Amount = amount, DiscountAmount = disc, VatAmount = vat, UomQuantity = uq };
    }

    /// <summary>
    /// Chia dòng: <paramref name="moved"/> là số lượng chuyển sang các dòng mới. Dòng gốc giữ phần còn lại (phải lớn hơn 0) — thành tiền, chiết khấu theo tỷ lệ, thuế
    /// tính lại như khi lập đơn; chiết khấu nhập bằng tiền lấy phần còn lại.
    /// </summary>
    public static (OrderLineMoney Remain, List<OrderLineMoney> Parts) Split(OrderLineMoney line, IReadOnlyList<decimal> moved, int decimals)
    {
        var parts = moved.Select(q => Part(line, q, decimals)).ToList();
        var restQty = line.Quantity - parts.Sum(p => p.Quantity);
        if (restQty <= 0) throw new ErpException("Dòng gốc phải còn số lượng sau khi chia.");
        var rest = Part(line, restQty, decimals);
        if (line.DiscountRate <= 0)
        {
            var disc = line.DiscountAmount - parts.Sum(p => p.DiscountAmount);
            if (disc < 0 || disc > rest.Amount) disc = Math.Clamp(disc, 0, rest.Amount);
            var vat = line.VatRate is decimal r && r > 0 ? TradeRules.Money((rest.Amount - disc) * r / 100, decimals) : 0;
            rest = rest with { DiscountAmount = disc, VatAmount = vat };
        }
        if (line.HasUom) rest = rest with { UomQuantity = line.UomQuantity!.Value - parts.Sum(p => p.UomQuantity ?? 0) };
        return (rest, parts);
    }
}
