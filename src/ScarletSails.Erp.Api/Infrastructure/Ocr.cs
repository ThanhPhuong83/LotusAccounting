using System.Diagnostics;
using System.Text;
using PDFtoImage;
using SkiaSharp;
using UglyToad.PdfPig;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Nhận dạng chữ (OCR) cho PDF ảnh quét không có lớp chữ — dùng Tesseract cài trên máy chủ (gói tesseract-ocr + tesseract-ocr-vie; Windows: bản
/// UB-Mannheim + vie.traineddata). Cấu hình: <c>Ocr__Tesseract</c> (đường dẫn, mặc định "tesseract" trên PATH), <c>Ocr__Tessdata</c> (thư mục
/// *.traineddata, tuỳ chọn), <c>Ocr__Languages</c> (mặc định "vie+eng"), <c>Ocr__Enabled=false</c> để tắt. Không có Tesseract / thiếu mọi ngôn ngữ → tắt,
/// không lỗi. Trang quét: ảnh lấy thẳng từ PDF (JPEG / ảnh nén giải ra PNG). Trang không có ảnh quét (chữ vẽ bằng đường nét — PDF vector, chữ đã đổi
/// thành hình, chỉ có logo nhỏ): dựng trang thành ảnh bằng PDFium (gói PDFtoImage, thư viện gốc đi kèm bản publish linux-x64 / win-x64).
/// Gọi tiến trình không qua shell (danh sách tham số), tệp tạm riêng mỗi lần, giới hạn thời gian từng trang.
/// </summary>
public sealed class OcrService
{
    public const int MaxPages = 2;
    public const int MaxImageBytes = 25 * 1024 * 1024;
    public static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(30);
    /// <summary>Ảnh quét phủ ít nhất tỷ lệ này của trang mới lấy thẳng; nhỏ hơn (logo, chữ ký, mã QR) → dựng cả trang.</summary>
    public const double ScanCoverage = 0.5;
    public const int RenderDpi = 300;
    /// <summary>Trang khổ lớn: hạ dpi để ảnh dựng không quá số điểm ảnh này (A4 300 dpi ≈ 8,7 triệu).</summary>
    public const long MaxRenderPixels = 12_000_000;
    private static readonly Lock RenderLock = new();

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

    /// <summary>
    /// Ảnh từng trang đầu (tối đa <see cref="MaxPages"/>): ảnh quét lớn nhất của trang nếu phủ ≥ <see cref="ScanCoverage"/> trang (JPEG giữ nguyên, ảnh khác
    /// giải ra PNG), nếu không dựng cả trang thành PNG xám <see cref="RenderDpi"/> dpi. Không lấy được → bỏ trang đó. PDF hỏng / mã hoá → rỗng.
    /// </summary>
    public static List<byte[]> PageImages(byte[] pdf, int maxPages = MaxPages)
    {
        var list = new List<byte[]>();
        try
        {
            using var doc = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            for (var i = 1; i <= Math.Min(maxPages, doc.NumberOfPages); i++)
            {
                var page = doc.GetPage(i);
                byte[]? best = null;
                var bestArea = 0L;
                var bestCover = 0.0;
                foreach (var img in page.GetImages())
                {
                    var area = (long)img.WidthInSamples * img.HeightInSamples;
                    if (area <= bestArea) continue;
                    var raw = img.RawBytes.ToArray();
                    byte[]? bytes = raw.Length > 2 && raw[0] == 0xFF && raw[1] == 0xD8 ? raw : img.TryGetPng(out var png) ? png : null;
                    if (bytes is null || bytes.Length > MaxImageBytes) continue;
                    (best, bestArea) = (bytes, area);
                    var pageArea = page.Width * page.Height;
                    bestCover = pageArea > 0 ? Math.Abs(img.Bounds.Width * img.Bounds.Height) / pageArea : 1;
                }
                if (best is not null && bestCover >= ScanCoverage) list.Add(best);
                else if (RenderPage(pdf, i - 1, page.Width, page.Height) is byte[] r) list.Add(r);
                else if (best is not null) list.Add(best);
            }
        }
        catch (Exception)
        {
            // PDF hỏng / mã hoá: không có ảnh.
        }
        return list;
    }

    /// <summary>Dựng một trang (đếm từ 0) thành PNG xám nền trắng bằng PDFium; thư viện gốc không có / lỗi → null.</summary>
    public static byte[]? RenderPage(byte[] pdf, int pageIndex, double widthPt, double heightPt)
    {
        if (!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())) return null;
        var dpi = RenderDpi;
        var pixels = widthPt / 72 * dpi * (heightPt / 72 * dpi);
        if (pixels > MaxRenderPixels) dpi = Math.Max(72, (int)(dpi * Math.Sqrt(MaxRenderPixels / pixels)));
        try
        {
            using var ms = new MemoryStream();
            lock (RenderLock)   // PDFium không an toàn đa luồng
                Conversion.SavePng(ms, pdf, pageIndex, null, new RenderOptions { Dpi = dpi, WithAnnotations = true, BackgroundColor = SKColors.White, Grayscale = true });
            return ms.Length is > 0 and <= MaxImageBytes ? ms.ToArray() : null;
        }
        catch (Exception)
        {
            return null;   // thiếu thư viện gốc PDFium / Skia, PDF hỏng / có mật khẩu
        }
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

    /// <summary>Chữ kèm vị trí, độ tin cậy của một ảnh PNG (dạng bảng) — dùng để dựng lại phiếu (247). OCR tắt / lỗi → rỗng.</summary>
    public List<Domain.ScanWord> ReadWords(byte[] png, int page = 1)
    {
        if (!Available) return [];
        var dir = Path.Combine(Path.GetTempPath(), "erp-ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "trang.png");
            File.WriteAllBytes(file, png);
            var args = new List<string> { file, "stdout", "-l", Languages, "--psm", "4", "-c", "tessedit_create_tsv=1", "-c", "tessedit_create_txt=0" };
            if (tessdata is not null) args.AddRange(["--tessdata-dir", tessdata]);
            var (ok, output) = Run(args, PageTimeout + PageTimeout);
            if (!ok) return [];
            var list = new List<Domain.ScanWord>();
            static double D(string s) => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
            foreach (var line in output.Split('\n').Skip(1))
            {
                var c = line.TrimEnd('\r').Split('\t');
                if (c.Length < 12 || c[0] != "5" || string.IsNullOrWhiteSpace(c[11])) continue;
                list.Add(new(c[11].Trim(), D(c[6]), D(c[7]), D(c[8]), D(c[9]), D(c[10]), page));
            }
            return list;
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
