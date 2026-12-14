using System.Globalization;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Chuỗi ngày / giờ phía máy chủ không phụ thuộc culture của máy chủ (fi-FI: ngày "14.12.2026", giờ "16.39").</summary>
public class CultureFormatTests
{
    private static T Under<T>(string culture, Func<T> f)
    {
        var (c, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            return f();
        }
        finally
        {
            CultureInfo.CurrentCulture = c;
            CultureInfo.CurrentUICulture = ui;
        }
    }

    [Theory]
    [InlineData("fi-FI")]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void Lock_message_and_saml_timestamp_are_culture_independent(string culture)
    {
        var msg = Under(culture, () => LoginRules.LockedMessage(new DateTime(2026, 12, 14, 16, 39, 0)));
        Assert.Contains("thử lại sau 16:39 14/12/2026", msg);
        var xml = Under(culture, () => SamlRules.AuthnRequestXml("_x", new DateTime(2026, 12, 14, 9, 5, 7, DateTimeKind.Utc), "https://idp/sso", "https://sp/acs", "https://sp"));
        Assert.Contains("IssueInstant=\"2026-12-14T09:05:07Z\"", xml);
    }
}
