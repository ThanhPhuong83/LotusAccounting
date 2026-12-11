using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Thiết lập email gửi hoá đơn điện tử (133): danh sách CC.</summary>
public static partial class EInvoiceMail
{
    [GeneratedRegex(@"^[^@\s;,]+@[^@\s;,]+\.[^@\s;,]+$")]
    private static partial Regex Email();

    private static IEnumerable<string> Split(string? text)
        => (text ?? "").Split([';', ',', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Địa chỉ CC hợp lệ (bỏ trùng, không phân biệt hoa thường).</summary>
    public static List<string> CcList(string? text) => Split(text).Where(e => Email().IsMatch(e)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Lỗi danh sách CC (địa chỉ sai dạng, quá 5 địa chỉ) hoặc null.</summary>
    public static string? CcError(string? text)
    {
        var all = Split(text).ToList();
        var bad = all.Where(e => !Email().IsMatch(e)).ToList();
        if (bad.Count > 0) return $"Địa chỉ CC không đúng dạng: {string.Join(", ", bad)}.";
        if (all.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 5) return "Tối đa 5 địa chỉ CC.";
        return null;
    }
}
