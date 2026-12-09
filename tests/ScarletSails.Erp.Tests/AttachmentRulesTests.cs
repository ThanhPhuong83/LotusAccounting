using System.Text;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class AttachmentRulesTests
{
    private static byte[] B(params byte[] head) => [.. head, .. new byte[32]];
    private static byte[] T(string s) => Encoding.UTF8.GetBytes(s);

    [Theory]
    [InlineData("hoa-don.pdf", "application/pdf", "pdf")]
    [InlineData("HOA DON.PDF", "application/pdf", "pdf")]
    [InlineData("anh.jpg", "image/jpeg", "image")]
    [InlineData("anh.JPEG", "image/jpeg", "image")]
    public void Accepts_known_types_by_signature(string name, string type, string preview)
    {
        var content = name.EndsWith("pdf", StringComparison.OrdinalIgnoreCase) ? T("%PDF-1.7\n...") : B(0xFF, 0xD8, 0xFF, 0xE0);
        var k = AttachmentRules.Detect(name, content);
        Assert.Equal(type, k.ContentType);
        Assert.Equal(preview, k.Preview);
    }

    [Fact]
    public void Checks_content_of_every_kind()
    {
        Assert.Equal("image", AttachmentRules.Detect("a.png", B(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)).Preview);
        Assert.Equal("image", AttachmentRules.Detect("a.gif", T("GIF89a......")).Preview);
        Assert.Equal("image", AttachmentRules.Detect("a.webp", T("RIFF\0\0\0\0WEBPVP8 ")).Preview);
        Assert.Null(AttachmentRules.Detect("IMG_0001.HEIC", T("\0\0\0\u0018ftypheic....")).Preview);    // ảnh điện thoại: chỉ tải về
        Assert.Null(AttachmentRules.Detect("scan.tif", B(0x49, 0x49, 0x2A, 0x00)).Preview);
        Assert.Equal("text", AttachmentRules.Detect("hd.xml", T("\uFEFF\r\n  <?xml version=\"1.0\"?><HDon/>")).Preview);
        Assert.Equal("text/csv", AttachmentRules.Detect("sao-ke.csv", T("Ngay,So tien\n01/12,100")).ContentType);
        Assert.Null(AttachmentRules.Detect("hop-dong.docx", B(0x50, 0x4B, 0x03, 0x04)).Preview);
        Assert.Equal("application/vnd.ms-excel", AttachmentRules.Detect("bang.xls", B(0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1)).ContentType);
        // PDF máy quét có vài byte rác trước phần đầu.
        Assert.Equal("pdf", AttachmentRules.Detect("scan.pdf", [.. new byte[20], .. T("%PDF-1.4")]).Preview);
    }

    [Theory]
    [InlineData("trang.html")]
    [InlineData("logo.svg")]
    [InlineData("chay.exe")]
    [InlineData("khong-duoi")]
    public void Rejects_types_not_in_the_list(string name)
    {
        var e = Assert.Throws<ErpException>(() => AttachmentRules.Detect(name, T("<html><script>alert(1)</script></html>")));
        Assert.Contains("chỉ đính kèm PDF", e.Message);
    }

    [Fact]
    public void Rejects_renamed_or_broken_files()
    {
        // HTML đổi đuôi thành .pdf / .jpg: không qua được kiểm tra nội dung.
        Assert.Contains("không đúng định dạng .pdf", Assert.Throws<ErpException>(() => AttachmentRules.Detect("hd.pdf", T("<html>"))).Message);
        Assert.Throws<ErpException>(() => AttachmentRules.Detect("anh.jpg", T("<html>")));
        Assert.Throws<ErpException>(() => AttachmentRules.Detect("a.xml", T("HDon")));                       // không bắt đầu bằng <
        Assert.Throws<ErpException>(() => AttachmentRules.Detect("a.txt", [0x41, 0x00, 0x42]));             // nhị phân
        Assert.Contains("rỗng", Assert.Throws<ErpException>(() => AttachmentRules.Detect("a.pdf", [])).Message);
        var big = new byte[AttachmentRules.MaxBytes + 1];
        "%PDF-"u8.CopyTo(big);
        Assert.Contains("lớn hơn 10 MB", Assert.Throws<ErpException>(() => AttachmentRules.Detect("a.pdf", big)).Message);
        Assert.Equal("pdf", AttachmentRules.Detect("a.pdf", big[..AttachmentRules.MaxBytes]).Preview);
    }

    [Fact]
    public void Cleans_file_names()
    {
        Assert.Equal("hoa don.pdf", AttachmentRules.SafeName(@"C:\Users\ke toan\Desktop\hoa don.pdf"));
        Assert.Equal("x.pdf", AttachmentRules.SafeName("../../etc/x.pdf"));
        Assert.Equal("a_b_.pdf", AttachmentRules.SafeName("a<b>.pdf"));
        Assert.Equal("tep", AttachmentRules.SafeName("  ...  "));
        Assert.Equal("tep", AttachmentRules.SafeName(null));
        // Tổ hợp dấu tiếng Việt (NFD từ máy Mac) → dựng sẵn (NFC).
        Assert.Equal("Hóa đơn.pdf", AttachmentRules.SafeName("Ho\u0301a đơn.pdf"));
        var longName = new string('a', 300) + ".pdf";
        var s = AttachmentRules.SafeName(longName);
        Assert.Equal(AttachmentRules.MaxNameLength, s.Length);
        Assert.EndsWith(".pdf", s);
    }

    [Fact]
    public void Preview_kind_from_stored_content_type()
    {
        Assert.Equal("pdf", AttachmentRules.PreviewOf("application/pdf"));
        Assert.Equal("image", AttachmentRules.PreviewOf("image/png"));
        Assert.Equal("text", AttachmentRules.PreviewOf("application/xml"));
        Assert.Null(AttachmentRules.PreviewOf("application/zip"));
        Assert.Null(AttachmentRules.PreviewOf("text/html"));
        Assert.Equal(64, AttachmentRules.Sha256(T("abc")).Length);
    }
}
