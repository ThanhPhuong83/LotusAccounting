using System.Diagnostics;
using System.Text;
using UglyToad.PdfPig;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Nhận dạng chữ (OCR) cho PDF ảnh quét không có lớp chữ — dùng Tesseract cài trên máy chủ (gói tesseract-ocr + tesseract-ocr-vie; Windows: bản
/// UB-Mannheim + vie.traineddata). Cấu hình: <c>Ocr__Tesseract</c> (đường dẫn, mặc định "tesseract" trên PATH), <c>Ocr__Tessdata</c> (thư mục
/// *.traineddata, tuỳ chọn), <c>Ocr__Languages</c> (mặc định "vie+eng"), <c>Ocr__Enabled=false</c> để tắt. Không có Tesseract / thiếu mọi ngôn ngữ → tắt,
/// không lỗi. Ảnh lấy thẳng từ PDF (ảnh quét nằm trong trang: JPEG / ảnh nén giải ra PNG) — không cần phần mềm dựng trang PDF thành ảnh.
/// Gọi tiến trình không qua shell (danh sách tham số), tệp tạm riêng mỗi lần, giới hạn thời gian từng trang.
/// </summary>
public sealed class OcrService
{
    public const int MaxPages = 2;
    public const int MaxImageBytes = 25 * 1024 * 1024;
    public static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(30);

    private readonly string exe;
    private readonly string? tessdata;
    private readonly ILogger<OcrService>? log;

    /// <summary>Ngôn ngữ dùng (đã lọc theo gói có trên máy); rỗng = OCR tắt.</summary>
    public string Languages { get; } = "";

    public bool Available => Languages.Length > 0;

    public OcrService(IConfiguration cfg, ILogger<OcrService> log) : this(cfg["Ocr:Tesseract"], cfg["Ocr:Tessdata"], cfg["Ocr:Languages"],
        !string.Equals(cfg["Ocr:Enabled"], "false", StringComparison.OrdinalIgnoreCase), log) { }

    public OcrService(string? exePath, string? tessdataDir, string? languages, bool enabled = true, ILogger<OcrService>? log = null)
    {
        this.log = log;
        exe = string.IsNullOrWhiteSpace(exePath) ? "tesseract" : exePath;
        tessdata = string.IsNullOrWhiteSpace(tessdataDir) ? null : tessdataDir;
        if (!enabled) return;
        var want = (string.IsNullOrWhiteSpace(languages) ? "vie+eng" : languages).Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var (ok, output) = Run(["--list-langs"], TimeSpan.FromSeconds(10));
        if (!ok)
        {
            log?.LogInformation("Không thấy Tesseract ({Exe}) — PDF ảnh quét không nhận dạng chữ.", exe);
            return;
        }
        var have = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var use = want.Where(have.Contains).ToArray();
        if (use.Length < want.Length)
            log?.LogWarning("Tesseract thiếu gói ngôn ngữ {Missing} (cài tesseract-ocr-vie / vie.traineddata).", string.Join(", ", want.Except(use)));
        Languages = string.Join('+', use);
    }

    /// <summary>Ảnh lớn nhất của từng trang đầu (tối đa <see cref="MaxPages"/>) — JPEG giữ nguyên, ảnh khác giải ra PNG; không lấy được → bỏ trang đó.</summary>
    public static List<byte[]> PageImages(byte[] pdf, int maxPages = MaxPages)
    {
        var list = new List<byte[]>();
        try
        {
            using var doc = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            for (var i = 1; i <= Math.Min(maxPages, doc.NumberOfPages); i++)
            {
                byte[]? best = null;
                var bestArea = 0L;
                foreach (var img in doc.GetPage(i).GetImages())
                {
                    var area = (long)img.WidthInSamples * img.HeightInSamples;
                    if (area <= bestArea) continue;
                    var raw = img.RawBytes.ToArray();
                    byte[]? bytes = raw.Length > 2 && raw[0] == 0xFF && raw[1] == 0xD8 ? raw : img.TryGetPng(out var png) ? png : null;
                    if (bytes is null || bytes.Length > MaxImageBytes) continue;
                    (best, bestArea) = (bytes, area);
                }
                if (best is not null) list.Add(best);
            }
        }
        catch (Exception)
        {
            // PDF hỏng / mã hoá: không có ảnh.
        }
        return list;
    }

    /// <summary>Chữ nhận dạng từ ảnh các trang đầu của PDF; OCR tắt / không có ảnh / lỗi → null.</summary>
    public string? ReadPdf(byte[] pdf, int maxPages = MaxPages)
    {
        if (!Available) return null;
        var images = PageImages(pdf, maxPages);
        if (images.Count == 0) return null;
        var sb = new StringBuilder();
        foreach (var img in images)
            if (ReadImage(img) is string t) sb.Append(t).Append('\n');
        var text = sb.ToString().Trim();
        return text.Length == 0 ? null : maxPages > MaxPages ? text : text[..Math.Min(text.Length, PdfText.MaxChars)];
    }

    /// <summary>Chữ nhận dạng của một ảnh (JPEG / PNG / TIFF).</summary>
    public string? ReadImage(byte[] image)
    {
        if (!Available) return null;
        var dir = Path.Combine(Path.GetTempPath(), "erp-ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, image.Length > 2 && image[0] == 0xFF && image[1] == 0xD8 ? "trang.jpg" : "trang.png");
            File.WriteAllBytes(file, image);
            var args = new List<string> { file, "stdout", "-l", Languages, "--psm", "3" };
            if (tessdata is not null) args.AddRange(["--tessdata-dir", tessdata]);
            var (ok, output) = Run(args, PageTimeout);
            return ok && output.Trim().Length > 0 ? output.Trim() : null;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private (bool Ok, string Output) Run(IEnumerable<string> args, TimeSpan timeout)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8 };
            foreach (var a in args) psi.ArgumentList.Add(a);
            if (tessdata is not null) psi.Environment["TESSDATA_PREFIX"] = tessdata;
            using var p = Process.Start(psi);
            if (p is null) return (false, "");
            var stdout = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout))
            {
                try { p.Kill(true); } catch (InvalidOperationException) { }
                log?.LogWarning("Tesseract quá {Seconds} giây — bỏ qua trang.", timeout.TotalSeconds);
                return (false, "");
            }
            return (p.ExitCode == 0, stdout.Result);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (false, "");   // không tìm thấy chương trình
        }
    }
}
