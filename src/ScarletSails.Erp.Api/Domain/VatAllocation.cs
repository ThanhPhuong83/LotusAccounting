namespace ScarletSails.Erp.Api.Domain;

/// <summary>Số bổ sung cho tờ khai 01/GTGT (244): thuế đầu vào không được khấu trừ, doanh thu không phải kê khai thuế, chỉ tiêu khai thêm theo mã.</summary>
public sealed record VatExtras(decimal NotDeductible, decimal Undeclared, IReadOnlyDictionary<string, decimal> Adjustments)
{
    public static readonly VatExtras None = new(0, 0, new Dictionary<string, decimal>());
    public decimal Of(string code) => Adjustments.GetValueOrDefault(code);
}

/// <param name="Ratio">Tỷ lệ phân bổ thuế dùng chung được khấu trừ (0–1); null = kỳ chưa có doanh thu.</param>
public sealed record VatAllocation(decimal Nontaxable, decimal Shared, decimal Ineligible, decimal Numerator, decimal Denominator, decimal? Ratio, decimal SharedDeductible)
{
    public decimal NotDeductible => Nontaxable + Ineligible + Shared - SharedDeductible;
}

/// <summary>Phân bổ thuế GTGT đầu vào dùng chung cho hoạt động chịu thuế và không chịu thuế theo tỷ lệ doanh thu của kỳ khai.</summary>
public static class VatAllocationRules
{
    /// <summary>Từ ngày này tử số gồm cả doanh thu không phải kê khai, tính nộp thuế GTGT (Nghị định 144/2026/NĐ-CP sửa Nghị định 181/2025/NĐ-CP).</summary>
    public static readonly DateTime UndeclaredCountsFrom = new(2026, 6, 20);

    /// <summary>Mẫu 01/GTGT theo Thông tư 89/2026/TT-BTC (thêm [32b], [34a]) áp dụng cho kỳ từ tháng 7/2026.</summary>
    public static readonly DateTime NewFormFrom = new(2026, 7, 1);

    /// <param name="taxable">Doanh thu chịu thuế (0%, 5%, 8%, 10%) của kỳ, đã trừ hàng trả lại.</param>
    /// <param name="exempt">Doanh thu không chịu thuế [26].</param>
    /// <param name="undeclared">Doanh thu không phải kê khai, tính nộp thuế [32a].</param>
    public static VatAllocation Allocate(decimal nontaxable, decimal shared, decimal ineligible, decimal taxable, decimal exempt, decimal undeclared, DateTime periodEnd)
    {
        var num = Math.Max(0, taxable + (periodEnd.Date >= UndeclaredCountsFrom ? undeclared : 0));
        var den = taxable + exempt + undeclared;
        decimal? ratio = den > 0 ? Math.Min(1, num / den) : null;
        // Kỳ chưa có doanh thu: chưa có căn cứ phân bổ — tạm khấu trừ toàn bộ, bên gọi cảnh báo.
        return new VatAllocation(nontaxable, shared, ineligible, num, den, ratio, ratio is decimal r ? decimal.Round(shared * r, 0, MidpointRounding.AwayFromZero) : shared);
    }
}
