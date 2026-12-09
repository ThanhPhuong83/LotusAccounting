using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Thuế tài nguyên (tờ khai tháng 01/TAIN, bản nháp): thuế = sản lượng tài nguyên khai thác chịu thuế × giá tính thuế đơn vị × thuế suất.
/// Số thuế ghi tay (theo tờ khai) thay số tự tính. Hạch toán Nợ TK chi phí (mặc định 6278) / Có 3336.
/// </summary>
public static class ResourceTaxRules
{
    public const string TaxAccount = "3336";
    public const string DefaultAccount = "6278";

    public sealed record LineInput(string? Resource, string? Unit, decimal Quantity, decimal Price, decimal Rate, decimal? Tax, string? Account, int? JobId);

    public sealed record Line(int LineNo, string Resource, string Unit, decimal Quantity, decimal Price, decimal Rate, decimal Tax, string Account, int? JobId);

    public static List<Line> Compute(IReadOnlyList<LineInput> input)
    {
        if (input.Count == 0) throw new ErpException("Chưa nhập loại tài nguyên nào.");
        if (input.Count > 200) throw new ErpException("Tối đa 200 dòng.");
        return input.Select((l, i) =>
        {
            var row = $"Dòng {i + 1}";
            var resource = l.Resource?.Trim() is { Length: > 0 } r ? r : throw new ErpException($"{row}: chưa ghi loại tài nguyên.");
            var unit = l.Unit?.Trim() is { Length: > 0 } u ? u : throw new ErpException($"{row}: chưa ghi đơn vị tính.");
            if (resource.Length > 200) throw new ErpException($"{row}: tên tài nguyên tối đa 200 ký tự.");
            if (unit.Length > 30) throw new ErpException($"{row}: đơn vị tính tối đa 30 ký tự.");
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"{row}: sản lượng phải lớn hơn 0, tối đa 3 số lẻ.");
            if (l.Price < 0 || decimal.Round(l.Price, 2) != l.Price) throw new ErpException($"{row}: giá tính thuế không âm, tối đa 2 số lẻ.");
            if (l.Rate is < 0 or > 100 || decimal.Round(l.Rate, 2) != l.Rate) throw new ErpException($"{row}: thuế suất phải từ 0 đến 100%, tối đa 2 số lẻ.");
            if (l.Tax is decimal t && (t < 0 || decimal.Round(t, 0) != t)) throw new ErpException($"{row}: số thuế là số tiền VND không âm, không có số lẻ.");
            var tax = l.Tax ?? decimal.Round(l.Quantity * l.Price * l.Rate / 100, 0, MidpointRounding.AwayFromZero);
            var account = l.Account?.Trim() is { Length: > 0 } a ? a : DefaultAccount;
            if (account.StartsWith("333", StringComparison.Ordinal) || account.StartsWith("11", StringComparison.Ordinal))
                throw new ErpException($"{row}: TK chi phí không được là TK thuế phải nộp / tiền.");
            return new Line(i + 1, resource, unit, l.Quantity, l.Price, l.Rate, tax, account, l.JobId);
        }).ToList();
    }

    /// <summary>Hạn nộp tờ khai / tiền thuế tài nguyên tháng: ngày 20 tháng sau (lùi sang ngày làm việc ở nơi gọi).</summary>
    public static DateTime Due(DateTime periodStart) => new DateTime(periodStart.Year, periodStart.Month, 1).AddMonths(1).AddDays(19);
}
