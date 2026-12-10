using UglyToad.PdfPig;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Đọc chữ trong PDF người dùng tải lên (bản thể hiện hoá đơn điện tử). Chỉ đọc vài trang đầu, giới hạn số ký tự; PDF hỏng / mã hoá / ảnh quét (không có lớp chữ)
/// → null, không báo lỗi. Không chạy JavaScript, không mở liên kết — chỉ phân tích nội dung trang.
/// </summary>
public static class PdfText
{
    public const int MaxPages = 2;
    public const int MaxChars = 20_000;

    public static string? Read(byte[] content, int maxPages = MaxPages, int maxChars = MaxChars)
    {
        try
        {
            using var doc = PdfDocument.Open(content, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            var sb = new System.Text.StringBuilder();
            for (var i = 1; i <= Math.Min(maxPages, doc.NumberOfPages) && sb.Length < maxChars; i++)
            {
                var page = doc.GetPage(i);
                foreach (var w in page.GetWords())
                {
                    sb.Append(w.Text).Append(' ');
                    if (sb.Length >= maxChars) break;
                }
                sb.Append('\n');
            }
            var text = sb.ToString().Trim();
            return text.Length == 0 ? null : text[..Math.Min(text.Length, maxChars)];
        }
        catch (Exception)
        {
            return null;   // PDF hỏng / có mật khẩu / cấu trúc lạ: coi như không đọc được chữ.
        }
    }
}
