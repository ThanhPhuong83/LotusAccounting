using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class SmsTests
{
    [Theory]
    [InlineData("0912345678", "0912345678")]
    [InlineData("0912 345 678", "0912345678")]
    [InlineData("+84 912.345.678", "0912345678")]
    [InlineData("84912345678", "0912345678")]
    [InlineData("(0912)-345-678", "0912345678")]
    [InlineData("0912345678, 0987654321", "0912345678")]
    [InlineData("0381234567", "0381234567")]
    [InlineData("02838123456", null)]   // máy bàn 11 số
    [InlineData("0212345678", null)]
    [InlineData("12345", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalize_phone(string? raw, string? expected) => Assert.Equal(expected, SmsSender.NormalizePhone(raw));

    [Fact]
    public void Fill_and_format()
    {
        Assert.Equal("84912345678", SmsSender.Format("0912345678", "84"));
        Assert.Equal("0912345678", SmsSender.Format("0912345678", "0"));
        var v = new Dictionary<string, string> { ["to"] = "849", ["text"] = "a \"b\"\nc" };
        Assert.Equal("""{"to":"849","text":"a \"b\"\nc","x":"{{x}}"}""", SmsSender.Fill("""{"to":"{{to}}","text":"{{ text }}","x":"{{x}}"}""", v, true));
        Assert.Equal("Cty: KH no 1.000", SmsSender.Fill("{{company}}: {{partner}} no {{amount}}", new Dictionary<string, string> { ["company"] = "Cty", ["partner"] = "KH", ["amount"] = "1.000" }, false));
    }

    [Fact]
    public void Problems_and_window()
    {
        var ok = new SmsSettings { Enabled = true, Provider = "http", Endpoint = "https://sms.example/send" };
        Assert.Empty(SmsSender.Problems(ok));
        Assert.Contains(SmsSender.Problems(new SmsSettings { Provider = "http" }), p => p.Contains("endpoint"));
        Assert.Contains(SmsSender.Problems(new SmsSettings { Provider = "http", Endpoint = "https://x", BodyTemplate = """{"to":"{{to}}"}""" }), p => p.Contains("{{text}}"));
        Assert.Contains(SmsSender.Problems(new SmsSettings { Provider = "http", Endpoint = "https://x", BodyTemplate = """{"to":{{to}},"t":"{{text}}" """ }), p => p.Contains("JSON"));
        Assert.Contains(SmsSender.Problems(new SmsSettings { Provider = "zalo_zns" }), p => p.Contains("access token"));
        Assert.Contains(SmsSender.Problems(new SmsSettings { Provider = "zalo_zns", TokenEnv = "ZTOKEN", RemindDebt = true }), p => p.Contains("template_id"));
        Assert.Empty(SmsSender.Problems(new SmsSettings { Provider = "zalo_zns", TokenEnv = "ZTOKEN", RemindDebt = true, ZnsDebtTemplate = "123" }));
        Assert.Contains(SmsSender.Problems(new SmsSettings { Provider = "http", Endpoint = "ftp://x" }), p => p.Contains("http / https"));
        var s = new SmsSettings { SendFromHour = 8, SendToHour = 20 };
        Assert.True(SmsSender.InWindow(s, new DateTime(2026, 12, 14, 8, 0, 0)));
        Assert.False(SmsSender.InWindow(s, new DateTime(2026, 12, 14, 20, 0, 0)));
        Assert.False(SmsSender.InWindow(s, new DateTime(2026, 12, 14, 7, 59, 0)));
    }
}
