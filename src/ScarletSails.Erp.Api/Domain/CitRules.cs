namespace ScarletSails.Erp.Api.Domain;

/// <param name="Taxable">Thu nhập chịu thuế = lợi nhuận kế toán trước thuế + điều chỉnh tăng − điều chỉnh giảm.</param>
/// <param name="TaxableIncome">Thu nhập tính thuế = thu nhập chịu thuế − thu nhập miễn thuế − lỗ được chuyển (không âm).</param>
public sealed record CitResult(decimal Taxable, decimal Exempt, decimal LossUsed, decimal TaxableIncome, decimal Tax);

public static class CitRules
{
    /// <summary>
    /// Tính thuế TNDN theo bố cục tờ khai quyết toán: miễn thuế và lỗ chỉ trừ vào phần thu nhập còn dương; lỗ không vượt số khai và số còn được chuyển.
    /// </summary>
    public static CitResult Compute(decimal profit, decimal add, decimal less, decimal exempt, decimal loss, decimal lossAvailable, decimal rate)
    {
        var taxable = profit + add - less;
        var ex = Math.Min(Math.Max(exempt, 0), Math.Max(taxable, 0));
        var lossUsed = Math.Min(Math.Min(Math.Max(loss, 0), Math.Max(lossAvailable, 0)), Math.Max(taxable - ex, 0));
        var income = Math.Max(taxable - ex - lossUsed, 0);
        return new CitResult(taxable, ex, lossUsed, income, decimal.Round(income * rate / 100, 0, MidpointRounding.AwayFromZero));
    }
}
