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

    /// <summary>
    /// Các dòng chữ theo bố cục trang (sao kê dạng bảng): chữ cùng hàng (đáy chữ lệch không quá nửa chiều cao) ghép thành một dòng theo thứ tự trái → phải,
    /// các dòng từ trên xuống, lần lượt các trang. PDF không có lớp chữ / hỏng → rỗng.
    /// </summary>
    public static List<string> Lines(byte[] content, int maxPages = 50)
    {
        var lines = new List<string>();
        try
        {
            using var doc = PdfDocument.Open(content, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            for (var i = 1; i <= Math.Min(maxPages, doc.NumberOfPages); i++)
            {
                var rows = new List<(double Bottom, double Height, List<UglyToad.PdfPig.Content.Word> Words)>();
                foreach (var w in doc.GetPage(i).GetWords().OrderByDescending(w => w.BoundingBox.Bottom))
                {
                    var h = Math.Max(1, w.BoundingBox.Height);
                    var row = rows.FirstOrDefault(r => Math.Abs(r.Bottom - w.BoundingBox.Bottom) <= Math.Max(r.Height, h) / 2);
                    if (row.Words is null) rows.Add((w.BoundingBox.Bottom, h, [w]));
                    else row.Words.Add(w);
                }
                foreach (var r in rows.OrderByDescending(r => r.Bottom))
                    lines.Add(string.Join(' ', r.Words.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)));
            }
        }
        catch (Exception)
        {
            lines.Clear();
        }
        return lines;
    }
}
