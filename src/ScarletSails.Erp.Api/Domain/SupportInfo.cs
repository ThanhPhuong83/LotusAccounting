using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Kiểm tra thông tin hỗ trợ (136): hotline chỉ gồm số và + ( ) . - khoảng trắng; link hướng dẫn là URL http(s) đầy đủ.</summary>
public static partial class SupportInfo
{
    [GeneratedRegex(@"^\+?[0-9][0-9 ().\-]{2,28}$")]
    private static partial Regex Phone();

    /// <summary>Số để gọi (tel:) — bỏ ký tự trình bày.</summary>
    public static string Dial(string hotline) => new(hotline.Where(c => char.IsDigit(c) || c == '+').ToArray());

    public static string? Error(string? hotline, string? guideUrl)
    {
        if (!string.IsNullOrWhiteSpace(hotline) && (!Phone().IsMatch(hotline.Trim()) || Dial(hotline).Count(char.IsDigit) < 3))
            return "Hotline chỉ gồm chữ số và các ký tự + ( ) . - khoảng trắng (3–30 ký tự).";
        if (!string.IsNullOrWhiteSpace(guideUrl)
            && (!Uri.TryCreate(guideUrl.Trim(), UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)))
            return "Link hướng dẫn phải là địa chỉ đầy đủ bắt đầu bằng https:// (hoặc http://).";
        return null;
    }
}
