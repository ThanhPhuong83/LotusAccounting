using System.Globalization;
using System.Text;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Đọc giá trị ô Excel khi nhập dữ liệu ban đầu: số kiểu Việt / quốc tế, có/không, loại hàng, cách tính giá.</summary>
public static class ImportRules
{
    public static string Plain(string s) => string.Concat(s.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark))
        .Replace('đ', 'd').Replace('Đ', 'd').Trim().ToLowerInvariant();

    /// <summary>Số từ một ô: ô kiểu số lấy thẳng giá trị; ô chữ đọc theo <see cref="Number(string?, string)"/>.</summary>
    public static decimal? Number(Excel.Cell? c, string label) => c?.Number ?? Number(c?.Text, label);

    /// <summary>
    /// Số gõ dạng chữ: "1.234.567", "1,234,567.5", "1.234,5", "(1.000)" / "-1000" = âm. Một dấu chấm hoặc phẩy kèm đúng 3 chữ số sau
    /// là dấu nhóm nghìn ("1.234" = 1234), còn lại là dấu thập phân ("12,5" = 12.5). Trống → null.
    /// </summary>
    public static decimal? Number(string? raw, string label)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim().Replace(" ", "").Replace("\u00a0", "");
        var neg = s.StartsWith('(') && s.EndsWith(')');
        if (neg) s = s[1..^1];
        if (s.StartsWith('-')) { neg = !neg; s = s[1..]; }
        int dots = s.Count(c => c == '.'), commas = s.Count(c => c == ',');
        static bool Thousands(string x, char sep, int count) => count > 1 || x.Length - x.IndexOf(sep) - 1 == 3;
        string norm;
        if (dots > 0 && commas > 0)
            norm = s.LastIndexOf(',') > s.LastIndexOf('.') ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (commas > 0) norm = Thousands(s, ',', commas) ? s.Replace(",", "") : s.Replace(',', '.');
        else if (dots > 0) norm = Thousands(s, '.', dots) ? s.Replace(".", "") : s;
        else norm = s;
        if (!decimal.TryParse(norm, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d))
            throw new ErpException($"{label}: \"{raw}\" không phải số.");
        return neg ? -d : d;
    }

    public static bool? Flag(Excel.Cell? c, string label) => Flag(c?.Text, label);

    public static DateTime? Date(Excel.Cell? c, string label) => c?.Date ?? Date(c?.Text, label);

    public static bool? Flag(string? raw, string label)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return Plain(raw) switch
        {
            "x" or "co" or "1" or "true" or "yes" or "y" or "c" or "dung" => true,
            "0" or "khong" or "false" or "no" or "n" or "k" => false,
            _ => throw new ErpException($"{label}: \"{raw}\" — ghi x / có hoặc để trống."),
        };
    }

    public static DateTime? Date(string? raw, string label)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        string[] formats = ["yyyy-MM-dd", "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "yyyy-MM-ddTHH:mm:ss"];
        if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && JsonDates.IsValid(d)) return d.Date;
        throw new ErpException($"{label}: \"{raw}\" không phải ngày (dd/MM/yyyy).");
    }

    /// <summary>Loại mặt hàng: mã (goods, material…) hoặc tên tiếng Việt.</summary>
    public static string? ItemType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var p = Plain(raw);
        return p switch
        {
            "goods" or "hang hoa" or "hang" or "hh" => "goods",
            "material" or "nguyen vat lieu" or "vat lieu" or "nvl" or "nguyen lieu" => "material",
            "finished" or "thanh pham" or "tp" => "finished",
            "tool" or "cong cu" or "cong cu dung cu" or "ccdc" => "tool",
            "service" or "dich vu" or "dv" => "service",
            _ => throw new ErpException($"Loại \"{raw}\" không hợp lệ — hàng hoá, nguyên vật liệu, thành phẩm, công cụ dụng cụ hoặc dịch vụ."),
        };
    }

    /// <summary>Loại tài sản: TSCĐ (fixed) hoặc CCDC / chi phí trả trước (tool).</summary>
    public static string? AssetKind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return Plain(raw) switch
        {
            "fixed" or "tscd" or "tai san co dinh" or "ts" => "fixed",
            "tool" or "ccdc" or "cong cu" or "cong cu dung cu" or "chi phi tra truoc" or "cptt" => "tool",
            _ => throw new ErpException($"Loại \"{raw}\" không hợp lệ — TSCĐ hoặc CCDC."),
        };
    }

    /// <summary>Cách tính giá xuất: mã hoặc tên tiếng Việt.</summary>
    public static string? CostMethod(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var p = Plain(raw);
        return p switch
        {
            "average" or "binh quan" or "binh quan gia quyen" or "bq" => "average",
            "fifo" or "nhap truoc xuat truoc" or "ntxt" => "fifo",
            "specific" or "dich danh" or "thuc te dich danh" => "specific",
            _ => throw new ErpException($"Tính giá xuất \"{raw}\" không hợp lệ — bình quân, nhập trước xuất trước hoặc đích danh."),
        };
    }
}
