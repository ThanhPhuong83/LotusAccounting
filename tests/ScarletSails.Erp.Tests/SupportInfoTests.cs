using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class SupportInfoTests
{
    [Theory]
    [InlineData("1900 1234", null)]
    [InlineData("+84 (24) 3999-8888", null)]
    [InlineData("024.3999.8888", null)]
    [InlineData(null, null)]
    [InlineData("abc", "Hotline")]
    [InlineData("12", "Hotline")]
    public void Hotline(string? hotline, string? error)
    {
        var e = SupportInfo.Error(hotline, null);
        if (error is null) Assert.Null(e);
        else Assert.StartsWith(error, e);
    }

    [Theory]
    [InlineData("https://example.com/huong-dan", true)]
    [InlineData("http://intranet.local/hd", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("www.example.com", false)]
    [InlineData("ftp://example.com", false)]
    public void Guide_url(string url, bool ok) => Assert.Equal(ok, SupportInfo.Error(null, url) is null);

    [Fact]
    public void Dial_keeps_digits_and_plus() => Assert.Equal("+842439998888", SupportInfo.Dial("+84 (24) 3999-8888"));

    [Theory]
    [InlineData("hotro@scarletsails.vn", true)]
    [InlineData("ho.tro+erp@mail.example.com", true)]
    [InlineData("hotro@", false)]
    [InlineData("a b@x.vn", false)]
    [InlineData("hotro@x", false)]
    public void Support_email(string email, bool ok) => Assert.Equal(ok, SupportInfo.Error(null, null, email) is null);
}
