namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Tính giá bán từ giá vốn: markup = cộng % lãi trên giá vốn (giá vốn × (1 + p%)); margin = % lãi trên giá bán (giá vốn ÷ (1 − p%)); add = cộng số tiền.
/// Làm tròn lên bội số (10, 100, 1.000, 10.000…) để giá bán không thấp hơn tính toán.
/// </summary>
public static class SalePricing
{
    public static readonly string[] Methods = ["markup", "margin", "add"];

    public static decimal Price(decimal cost, string method, decimal value, decimal roundTo)
    {
        if (cost <= 0) return 0;
        var p = method switch
        {
            "markup" => cost * (1 + value / 100m),
            "margin" => value >= 100 ? throw new ArgumentOutOfRangeException(nameof(value), "Tỷ lệ lãi trên giá bán phải nhỏ hơn 100%.") : cost / (1 - value / 100m),
            "add" => cost + value,
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };
        return roundTo > 0 ? Math.Ceiling(p / roundTo) * roundTo : Math.Round(p, 0, MidpointRounding.AwayFromZero);
    }
}
