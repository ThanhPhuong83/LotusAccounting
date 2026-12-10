using System.Globalization;
using System.Text;
using ScarletSails.Erp.Api.Infrastructure;
using SkiaSharp;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class OcrTests
{
    /// <summary>Ảnh JPEG xám 900×160 "Ký hiệu: C26TAB  Số: 0000777 / Mã số thuế: 0109876543" (Arial 40) — như trang quét.</summary>
    private static readonly byte[] Jpeg = Convert.FromBase64String(
        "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" +
        "6Amm/wDgJH/hR/wjmg/9ATTf/ASP/CtMAAYHAqncaRpl1N511p1nNL/fkgVm/MiraIsaBEUKqjAAGABS1WbTrFr4XzWVsbtek5iXzBxj72M9Ks1Vs9NsLAubGxtrYyY3mGJU3Y6ZwOepq1UdxbwXUD" +
        "QXUMc0L/ejkUMrfUGoBpenLZNYrp9qLRjkwCFfLJznO3GOoFV/+Ec0H/oCab/4CR/4VPa6Tplm4e006zgcfxRQKp/QVcoooqG5tba7j8u6t4p0/uyIGH5GoLbR9KtJRLa6ZZQSDo0cCqfzAq7TJYop" +
        "42jmjSSNuquoIP4Gq1rpOmWcvm2mnWkEn96KBVP5gVcqrbabYWc0k1pY20Esn33iiVWbnPJA55q1RVS60rTb2QSXmn2lw46NLCrn8yKsxRxwxrHEioijCqowB+FOqj/Y2lfaPtH9mWXnZz5nkLuz9c" +
        "Zq9TZY45o2jlRXRhgqwyD+FVrXStNspDJZ6faW7nq0UKoT+IFW6gurO0vYxHeW0Nwg6LLGHH5Gi0srSyjMdnaw26HkrFGEH5Cp6rW+n2NrcS3FtZ28M0xJkkjiVWfJyckDJ5qzTZYo5onimjWSN1Ku" +
        "jjIYHqCO4qO0tLWyh8mytobeLOdkSBFz64FTVBeWNnfxCK+tYLmNW3BJow4B9cHvyamRFjRURQqqMBQMAD0paKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKqjTbAXhvBY2wujyZvK" +
        "Xf/wB9YzVqiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiii" +
        "iiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiii" +
        "iiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiuZ8YeI7rR2srLSLeO61O8kxHE4JAUdSQCO/v6+lb1h9s+xRf2iYTdFcyeSpCA+gySasUUUUUUUUVzPjDxHdaO1lZaRbx3Wp" +
        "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" +
        "odE0a206AllhXBYjlmJyT+JJrkJtOvrv4vx3ctlcfYrZBsnMTeWcR5GGxj7zfpXf1g+MfDqeJNGNqHEdxG3mQOegb0Psf89K5mz8Q+MtHtF0+98NT30sQ2JcR7iCB0LFQQfzFXPCHh3VH12fxN4jCp" +
        "eygiKEf8swRjPtxwB9c0zxd4b1WLxBD4n8NhXu0A82E9XwMZHrleCOvpUFz4m8ZajbGysfC9xZ3Ljabh9wVfcbgAPzNb3gvwunh3SXhnZZru4Ie4Ycj2UeoHP5mt/7Nb/88Iv++BXC69pVzJ8T9HuY" +
        "NPlezSJBJKkJManc/UgYHUV1+taRb6votzpkmI45lwCo+6wOQcexArhtJvPF3hC3/sufQpNUtYyfJkgJOAT6gHj2IBpRo3iDxprNvd+IbT+z9Mtjlbc/eb1GOvOBknHHSvSOgwKKKKKKKKKKKKKKKK" +
        "KKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKK" +
        "KKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKK" +
        "KKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKK" +
        "KKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKKK//2Q==");

    /// <summary>PDF một trang chỉ có ảnh JPEG (DCTDecode), không có lớp chữ — như PDF máy quét.</summary>
    private static byte[] ScanPdf(byte[] jpeg)
    {
        var ms = new MemoryStream();
        var offsets = new List<long>();
        void W(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        void Obj(string body) { offsets.Add(ms.Position); W(body); }
        W("%PDF-1.4\n");
        Obj("1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n");
        Obj("2 0 obj<</Type/Pages/Count 1/Kids[3 0 R]>>endobj\n");
        Obj("3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 900 160]/Resources<</XObject<</Im0 4 0 R>>>>/Contents 5 0 R>>endobj\n");
        offsets.Add(ms.Position);
        W($"4 0 obj<</Type/XObject/Subtype/Image/Width 900/Height 160/ColorSpace/DeviceGray/BitsPerComponent 8/Filter/DCTDecode/Length {jpeg.Length}>>stream\n");
        ms.Write(jpeg);
        W("\nendstream endobj\n");
        const string content = "q 900 0 0 160 0 0 cm /Im0 Do Q";
        Obj($"5 0 obj<</Length {content.Length}>>stream\n{content}\nendstream endobj\n");
        var xref = ms.Position;
        W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer<</Size {offsets.Count + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    /// <summary>
    /// PDF một trang 900×220 chỉ có chữ vẽ bằng đường nét (đường viền glyph Arial chuyển thành lệnh path PDF — không có lớp chữ, không có ảnh), như hoá đơn
    /// in ra PDF đã "đổi chữ thành hình"; <paramref name="logo"/> thêm một ảnh nhỏ 40×40 ở góc (logo) — không được coi là ảnh quét.
    /// </summary>
    private static byte[] VectorPdf(bool logo = false)
    {
        const int w = 900, h = 220;
        var sb = new StringBuilder("0 g\n");
        using var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 40);
        string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        void Text(string s, float y)
        {
            using var path = font.GetTextPath(s, new SKPoint(20, y));
            using var it = path.CreateRawIterator();
            var pts = new SKPoint[4];
            SKPathVerb verb;
            string P(SKPoint q) => $"{F(q.X)} {F(h - q.Y)}";
            while ((verb = it.Next(pts)) != SKPathVerb.Done)
                sb.Append(verb switch
                {
                    SKPathVerb.Move => $"{P(pts[0])} m\n",
                    SKPathVerb.Line => $"{P(pts[1])} l\n",
                    // Bậc hai → bậc ba: điểm điều khiển = đầu + 2/3 (giữa − đầu), cuối + 2/3 (giữa − cuối).
                    SKPathVerb.Quad or SKPathVerb.Conic => $"{P(pts[0] + new SKPoint((pts[1].X - pts[0].X) * 2 / 3, (pts[1].Y - pts[0].Y) * 2 / 3))} " +
                        $"{P(pts[2] + new SKPoint((pts[1].X - pts[2].X) * 2 / 3, (pts[1].Y - pts[2].Y) * 2 / 3))} {P(pts[2])} c\n",
                    SKPathVerb.Cubic => $"{P(pts[1])} {P(pts[2])} {P(pts[3])} c\n",
                    SKPathVerb.Close => "h\n",
                    _ => "",
                });
            sb.Append("f\n");
        }
        Text("Ký hiệu: C26TAB   Số: 0000777", 80);
        Text("Mã số thuế: 0109876543", 160);
        if (logo) sb.Append($"q 40 0 0 40 {w - 60} {h - 60} cm /Im0 Do Q\n");
        var content = sb.ToString();

        var ms = new MemoryStream();
        var offsets = new List<long>();
        void W(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        void Obj(string body) { offsets.Add(ms.Position); W(body); }
        W("%PDF-1.4\n");
        Obj("1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n");
        Obj("2 0 obj<</Type/Pages/Count 1/Kids[3 0 R]>>endobj\n");
        Obj($"3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 {w} {h}]/Resources<<{(logo ? "/XObject<</Im0 5 0 R>>" : "")}>>/Contents 4 0 R>>endobj\n");
        Obj($"4 0 obj<</Length {content.Length}>>stream\n{content}\nendstream endobj\n");
        if (logo)
        {
            var px = new string('\x80', 40 * 40);   // ảnh xám 40×40 không nén
            Obj($"5 0 obj<</Type/XObject/Subtype/Image/Width 40/Height 40/ColorSpace/DeviceGray/BitsPerComponent 8/Length {px.Length}>>stream\n");
            ms.Write(Enumerable.Repeat((byte)0x80, px.Length).ToArray());
            W("\nendstream endobj\n");
        }
        var xref = ms.Position;
        W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer<</Size {offsets.Count + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static bool IsPng(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G';

    [Fact]
    public void Vector_pdf_without_images_is_rendered_to_a_page_image()
    {
        foreach (var logo in new[] { false, true })
        {
            var pdf = VectorPdf(logo);
            Assert.Null(PdfText.Read(pdf));
            var img = Assert.Single(OcrService.PageImages(pdf));
            Assert.True(IsPng(img), "trang dựng thành PNG");
            using var bmp = SKBitmap.Decode(img);
            Assert.InRange(bmp.Width, 900 * OcrService.RenderDpi / 72 - 2, 900 * OcrService.RenderDpi / 72 + 2);   // 300 dpi, không phải logo 40×40
            // Có nét chữ (điểm tối) trên nền trắng.
            var dark = 0;
            for (var y = 0; y < bmp.Height; y += 4)
                for (var x = 0; x < bmp.Width; x += 4)
                    if (bmp.GetPixel(x, y).Red < 100) dark++;
            Assert.InRange(dark, 200, bmp.Width * bmp.Height / 16 / 3);
        }
    }

    [Fact]
    public void Huge_page_is_rendered_at_lower_dpi()
    {
        var img = OcrService.RenderPage(VectorPdf(), 0, 900 * 10, 220 * 10);   // khổ giả lập 10 lần → hạ dpi
        Assert.NotNull(img);
        Assert.Null(OcrService.RenderPage("%PDF-1.4 hong"u8.ToArray(), 0, 600, 800));
    }

    [Fact]
    public void Scanned_pdf_has_no_text_layer_but_its_page_image_is_extracted()
    {
        var pdf = ScanPdf(Jpeg);
        Assert.Null(PdfText.Read(pdf));
        var img = Assert.Single(OcrService.PageImages(pdf));
        Assert.Equal(Jpeg, img);
        Assert.Empty(OcrService.PageImages("%PDF-1.4 hong"u8.ToArray()));
    }

    [Fact]
    public void Without_tesseract_ocr_is_off_and_returns_nothing()
    {
        var ocr = new OcrService("khong-co-tesseract-" + Guid.NewGuid().ToString("N"), null, null);
        Assert.False(ocr.Available);
        Assert.Null(ocr.ReadPdf(ScanPdf(Jpeg)));
        Assert.False(new OcrService(null, null, null, enabled: false).Available);
    }

    [Fact]
    public void With_tesseract_installed_reads_invoice_numbers_from_scan()
    {
        // Máy có Tesseract (Windows UB-Mannheim / Linux tesseract-ocr) mới thử; tessdata riêng qua biến ERP_TEST_TESSDATA (vd C:/temp/tessdata).
        var exe = File.Exists(@"C:\Program Files\Tesseract-OCR\tesseract.exe") ? @"C:\Program Files\Tesseract-OCR\tesseract.exe" : "tesseract";
        var ocr = new OcrService(exe, Environment.GetEnvironmentVariable("ERP_TEST_TESSDATA"), "vie+eng");
        if (!ocr.Available) return;
        var text = ocr.ReadPdf(ScanPdf(Jpeg));
        Assert.NotNull(text);
        Assert.Contains("C26TAB", text);
        Assert.Contains("0000777", text);
        Assert.Contains("0109876543", text);
        // PDF vector (chữ vẽ bằng đường nét): dựng trang rồi nhận dạng.
        var vtext = ocr.ReadPdf(VectorPdf(logo: true));
        Assert.NotNull(vtext);
        Assert.Contains("C26TAB", vtext);
        Assert.Contains("0000777", vtext);
        Assert.Contains("0109876543", vtext);
    }
}
