using ScarletSails.Erp.Api.Domain;
using SkiaSharp;
using UglyToad.PdfPig;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Chuẩn bị ảnh chụp / bản quét phiếu trước khi đọc: xoay theo thông tin máy ảnh; với nhận dạng tại máy chủ thì làm phẳng ánh sáng, nắn thẳng và xoá đường kẻ bảng
/// (kẻ ô dính vào chữ làm mất cột số lượng). Không xử lý được → null.
/// </summary>
public static class ScanImage
{
    public const long MaxPixels = 80_000_000;
    private const int OcrSide = 2600;
    private const int AiSide = 2200;

    private static SKBitmap? Load(byte[] image, int side, bool gray)
    {
        using var data = SKData.CreateCopy(image);
        using var codec = SKCodec.Create(data);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height is 0 or > MaxPixels) return null;
        using var src = SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (src is null) return null;
        var turned = codec.EncodedOrigin is SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftBottom or SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightBottom;
        var (w, h) = turned ? (src.Height, src.Width) : (src.Width, src.Height);
        // Ảnh nhỏ được phóng tối đa 2 lần cho nhận dạng chữ; AI chỉ thu nhỏ.
        var k = Math.Min(gray ? 2.0 : 1.0, (double)side / Math.Max(w, h));
        var dst = new SKBitmap(new SKImageInfo(Math.Max(1, (int)(w * k)), Math.Max(1, (int)(h * k)), SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        canvas.Scale((float)k);
        switch (codec.EncodedOrigin)
        {
            case SKEncodedOrigin.BottomRight: canvas.Translate(w, h); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(w, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, h); canvas.RotateDegrees(270); break;
        }
        using var img = SKImage.FromBitmap(src);
        canvas.DrawImage(img, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas.Flush();
        return dst;
    }

    /// <summary>Ảnh JPEG đã xoay đúng chiều, cạnh dài tối đa 2200 điểm ảnh, để gửi mô hình AI (bỏ thông tin máy ảnh, vị trí chụp).</summary>
    public static byte[]? ForAi(byte[] image)
    {
        try
        {
            using var bmp = Load(image, AiSide, false);
            if (bmp is null) return null;
            using var ms = new MemoryStream();
            return bmp.Encode(ms, SKEncodedImageFormat.Jpeg, 88) ? ms.ToArray() : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    /// <summary>Ảnh PNG xám đã nắn thẳng, xoá kẻ ô, cho nhận dạng chữ tại máy chủ.</summary>
    public static byte[]? ForOcr(byte[] image)
    {
        try
        {
            using var bmp = Load(image, OcrSide, true);
            if (bmp is null) return null;
            var (g, w, h) = Gray(bmp);
            Flatten(g, w, h);
            var angle = Skew(g, w, h);
            if (Math.Abs(angle) >= 0.1) (g, w, h) = Rotate(g, w, h, angle);
            EraseLines(g, w, h);
            using var outp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
            for (var y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(g, y * w, outp.GetPixels() + y * outp.RowBytes, w);
            using var ms = new MemoryStream();
            return outp.Encode(ms, SKEncodedImageFormat.Png, 100) ? ms.ToArray() : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    private static (byte[] G, int W, int H) Gray(SKBitmap b)
    {
        int w = b.Width, h = b.Height;
        var g = new byte[w * h];
        var px = b.GetPixelSpan();
        for (int i = 0, p = 0; i < g.Length; i++, p += 4) g[i] = (byte)((px[p] * 77 + px[p + 1] * 150 + px[p + 2] * 29) >> 8);
        return (g, w, h);
    }

    /// <summary>Chia cho màu nền giấy từng vùng (bóng tay, chụp thiếu sáng): nền thành trắng, chữ giữ tương phản.</summary>
    private static void Flatten(byte[] g, int w, int h)
    {
        const int s = 48;
        int gw = w / s + 1, gh = h / s + 1;
        var bg = new double[gw * gh];
        var hist = new int[256];
        for (var by = 0; by < gh; by++)
            for (var bx = 0; bx < gw; bx++)
            {
                Array.Clear(hist);
                var n = 0;
                for (var y = by * s; y < Math.Min(h, (by + 1) * s); y += 2)
                    for (var x = bx * s; x < Math.Min(w, (bx + 1) * s); x += 2) { hist[g[y * w + x]]++; n++; }
                int left = n / 5, v = 255;   // phân vị 80%: nền giấy, bỏ chữ
                for (; v > 0 && (left -= hist[v]) > 0; v--) { }
                bg[by * gw + bx] = n == 0 ? 255 : Math.Max(40, v);
            }
        for (var y = 0; y < h; y++)
        {
            var fy = Math.Clamp((y - s / 2.0) / s, 0, gh - 1);
            int y0 = (int)fy, y1 = Math.Min(gh - 1, y0 + 1);
            for (var x = 0; x < w; x++)
            {
                var fx = Math.Clamp((x - s / 2.0) / s, 0, gw - 1);
                int x0 = (int)fx, x1 = Math.Min(gw - 1, x0 + 1);
                double a = bg[y0 * gw + x0] + (bg[y0 * gw + x1] - bg[y0 * gw + x0]) * (fx - x0), c = bg[y1 * gw + x0] + (bg[y1 * gw + x1] - bg[y1 * gw + x0]) * (fx - x0);
                g[y * w + x] = (byte)Math.Min(255, g[y * w + x] * 250 / (a + (c - a) * (fy - y0)));
            }
        }
    }

    /// <summary>Góc nghiêng (độ, −5…5): góc làm các hàng chữ / kẻ ngang dồn rõ nhất khi chiếu ngang.</summary>
    private static double Skew(byte[] g, int w, int h)
    {
        var pts = new List<(int X, int Y)>();
        for (var y = 0; y < h; y += 4)
            for (var x = 0; x < w; x += 4) if (g[y * w + x] < 140) pts.Add((x / 4, y / 4));
        if (pts.Count < 200) return 0;
        var pad = (int)(w / 4 * 0.1) + 2;
        var bins = new int[h / 4 + 2 * pad + 4];
        double best = -1, angle = 0;
        for (var k = -50; k <= 50; k++)
        {
            Array.Clear(bins);
            var t = Math.Tan(k * 0.1 * Math.PI / 180);
            foreach (var (x, y) in pts) bins[Math.Clamp((int)(y - x * t) + pad, 0, bins.Length - 1)]++;
            double v = 0;
            for (var i = 1; i < bins.Length; i++) { double d = bins[i] - bins[i - 1]; v += d * d; }
            if (v > best) (best, angle) = (v, k * 0.1);
        }
        return angle;
    }

    private static (byte[], int, int) Rotate(byte[] g, int w, int h, double deg)
    {
        double a = deg * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        int nw = (int)(w * cos + h * Math.Abs(sin)) + 1, nh = (int)(h * cos + w * Math.Abs(sin)) + 1;
        var o = new byte[nw * nh];
        Array.Fill(o, (byte)255);
        for (var y = 0; y < nh; y++)
            for (var x = 0; x < nw; x++)
            {
                double dx = x - nw / 2.0, dy = y - nh / 2.0;
                double sx = dx * cos - dy * sin + w / 2.0, sy = dx * sin + dy * cos + h / 2.0;
                int x0 = (int)Math.Floor(sx), y0 = (int)Math.Floor(sy);
                if (x0 < 0 || y0 < 0 || x0 + 1 >= w || y0 + 1 >= h) continue;
                double fx = sx - x0, fy = sy - y0;
                var p = y0 * w + x0;
                o[y * nw + x] = (byte)((g[p] * (1 - fx) + g[p + 1] * fx) * (1 - fy) + (g[p + w] * (1 - fx) + g[p + w + 1] * fx) * fy);
            }
        return (o, nw, nh);
    }

    private static void EraseLines(byte[] g, int w, int h)
    {
        const byte dark = 185;
        var min = Math.Max(90, Math.Max(w, h) / 22);   // dài hơn mọi nét chữ
        var line = new bool[g.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w;)
            {
                var s = x;
                while (x < w && g[y * w + x] < dark) x++;
                if (x - s >= min) for (var k = s; k < x; k++) line[y * w + k] = true;
                x++;
            }
        for (var x = 0; x < w; x++)
            for (var y = 0; y < h;)
            {
                var s = y;
                while (y < h && g[y * w + x] < dark) y++;
                if (y - s >= min) for (var k = s; k < y; k++) line[k * w + x] = true;
                y++;
            }
        for (var i = 0; i < g.Length; i++)
        {
            if (!line[i]) continue;
            g[i] = 255;
            int x = i % w, y = i / w;
            if (x > 0) g[i - 1] = 255;
            if (x < w - 1 && !line[i + 1]) g[i + 1] = 255;
            if (y > 0) g[i - w] = 255;
            if (y < h - 1 && !line[i + w]) g[i + w] = 255;
        }
    }

    /// <summary>Chữ có vị trí của PDF có lớp chữ (phần mềm khác xuất ra); PDF ảnh quét → rỗng.</summary>
    public static List<ScanWord> PdfWords(byte[] pdf, int maxPages)
    {
        try
        {
            using var doc = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            var list = new List<ScanWord>();
            for (var i = 1; i <= Math.Min(maxPages, doc.NumberOfPages); i++)
            {
                var page = doc.GetPage(i);
                list.AddRange(page.GetWords().Select(w => new ScanWord(w.Text, w.BoundingBox.Left, page.Height - w.BoundingBox.Top, w.BoundingBox.Width, Math.Max(1, w.BoundingBox.Height), 100, i)));
            }
            return list;
        }
        catch (Exception) { return []; }
    }
}
