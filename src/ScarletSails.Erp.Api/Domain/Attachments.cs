using System.Security.Cryptography;
using System.Text;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Loại tệp nhận đính kèm. Preview: image | pdf | text | null (chỉ tải về).</summary>
public sealed record AttachmentKind(string Extension, string ContentType, string? Preview);

/// <summary>
/// Quy tắc tệp đính kèm chứng từ: chỉ nhận loại trong danh sách, kiểm "chữ ký" đầu tệp khớp đuôi tệp (không tin loại do trình duyệt gửi),
/// không nhận HTML / SVG / tệp chạy được. Chỉ PDF và ảnh thông dụng được xem trực tiếp; XML / văn bản xem dạng chữ thường.
/// </summary>
public static class AttachmentRules
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public const int MaxPerVoucher = 30;
    public const int MaxNameLength = 200;

    private static readonly Dictionary<string, (string Type, string? Preview, Func<byte[], bool> Sig)> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pdf"] = ("application/pdf", "pdf", IsPdf),
        ["jpg"] = ("image/jpeg", "image", b => Starts(b, 0xFF, 0xD8, 0xFF)),
        ["jpeg"] = ("image/jpeg", "image", b => Starts(b, 0xFF, 0xD8, 0xFF)),
        ["png"] = ("image/png", "image", b => Starts(b, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)),
        ["gif"] = ("image/gif", "image", b => Ascii(b, 0, "GIF87a") || Ascii(b, 0, "GIF89a")),
        ["webp"] = ("image/webp", "image", b => Ascii(b, 0, "RIFF") && Ascii(b, 8, "WEBP")),
        ["heic"] = ("image/heic", null, b => Ascii(b, 4, "ftyp")),
        ["heif"] = ("image/heif", null, b => Ascii(b, 4, "ftyp")),
        ["tif"] = ("image/tiff", null, IsTiff),
        ["tiff"] = ("image/tiff", null, IsTiff),
        ["xml"] = ("application/xml", "text", IsXml),
        ["txt"] = ("text/plain", "text", IsText),
        ["csv"] = ("text/csv", "text", IsText),
        ["doc"] = ("application/msword", null, IsOle),
        ["xls"] = ("application/vnd.ms-excel", null, IsOle),
        ["docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", null, IsZip),
        ["xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", null, IsZip),
        ["zip"] = ("application/zip", null, IsZip),
    };

    /// <summary>Chuỗi cho thuộc tính accept của ô chọn tệp.</summary>
    public static IEnumerable<string> Extensions => Kinds.Keys;

    public static string? PreviewOf(string contentType)
        => Kinds.Values.FirstOrDefault(k => k.Type == contentType).Preview;

    /// <summary>Bỏ đường dẫn, ký tự điều khiển và ký tự cấm trong tên tệp; rút gọn nhưng giữ đuôi.</summary>
    public static string SafeName(string? name)
    {
        var n = (name ?? "").Replace('\\', '/');
        n = n[(n.LastIndexOf('/') + 1)..];
        var sb = new StringBuilder(n.Length);
        foreach (var c in n.Normalize(NormalizationForm.FormC))
            sb.Append(char.IsControl(c) || "<>:\"|?*".Contains(c) ? '_' : c);
        n = sb.ToString().Trim().Trim('.').Trim();
        if (n.Length == 0) n = "tep";
        if (n.Length > MaxNameLength)
        {
            var ext = Path.GetExtension(n);
            n = n[..(MaxNameLength - ext.Length)].TrimEnd() + ext;
        }
        return n;
    }

    /// <summary>Loại tệp theo đuôi, kiểm nội dung khớp đuôi. Sai thì báo lỗi tiếng Việt cho người dùng.</summary>
    public static AttachmentKind Detect(string fileName, byte[] content)
    {
        if (content.Length == 0) throw new ErpException($"Tệp \"{fileName}\" rỗng.");
        if (content.Length > MaxBytes) throw new ErpException($"Tệp \"{fileName}\" lớn hơn {MaxBytes / 1024 / 1024} MB — hãy nén / giảm độ phân giải rồi đính kèm lại.");
        var ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        if (!Kinds.TryGetValue(ext, out var k))
            throw new ErpException($"Không nhận tệp \"{fileName}\": chỉ đính kèm PDF, ảnh (JPG, PNG, GIF, WEBP, HEIC, TIFF), XML, TXT / CSV, Word, Excel, ZIP.");
        if (!k.Sig(content))
            throw new ErpException($"Nội dung tệp \"{fileName}\" không đúng định dạng .{ext} (tệp hỏng hoặc bị đổi đuôi).");
        return new AttachmentKind(ext, k.Type, k.Preview);
    }

    public static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    // ------------------------------------------------------------------ chữ ký tệp

    private static bool Starts(byte[] b, params byte[] sig) => b.Length >= sig.Length && b.AsSpan(0, sig.Length).SequenceEqual(sig);

    private static bool Ascii(byte[] b, int at, string s)
        => b.Length >= at + s.Length && b.AsSpan(at, s.Length).SequenceEqual(Encoding.ASCII.GetBytes(s));

    /// <summary>"%PDF-" trong 1 KB đầu (một số máy quét ghi rác trước phần đầu).</summary>
    private static bool IsPdf(byte[] b) => b.AsSpan(0, Math.Min(b.Length, 1024)).IndexOf("%PDF-"u8) >= 0;

    private static bool IsTiff(byte[] b) => Starts(b, 0x49, 0x49, 0x2A, 0x00) || Starts(b, 0x4D, 0x4D, 0x00, 0x2A);

    private static bool IsOle(byte[] b) => Starts(b, 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1);

    private static bool IsZip(byte[] b) => Starts(b, 0x50, 0x4B, 0x03, 0x04) || Starts(b, 0x50, 0x4B, 0x05, 0x06);

    /// <summary>Văn bản: không có byte 0 trong 8 KB đầu (UTF-16 không nhận — hoá đơn, sao kê đều UTF-8 / ANSI).</summary>
    private static bool IsText(byte[] b) => b.AsSpan(0, Math.Min(b.Length, 8192)).IndexOf((byte)0) < 0;

    /// <summary>XML: văn bản, ký tự đầu tiên (sau BOM, khoảng trắng) là "&lt;".</summary>
    private static bool IsXml(byte[] b)
    {
        if (!IsText(b)) return false;
        var i = Starts(b, 0xEF, 0xBB, 0xBF) ? 3 : 0;
        while (i < b.Length && b[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        return i < b.Length && b[i] == (byte)'<';
    }
}
