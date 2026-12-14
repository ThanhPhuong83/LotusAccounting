using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class MarketingTests
{
    private static MarketingSettingsInput S(string label = "[QC]", int from = 7, int to = 22, int sms = 3, int email = 3, string? senderEmail = "mk@congty.vn")
        => new(label, from, to, sms, email, "Cong ty A", "0281234567", senderEmail, "1 Duong B", null, "Tu choi: soan TC gui 8x77", null);

    [Fact]
    public void Settings_defaults_follow_decree_91_2020_and_validate()
    {
        var d = new MarketingSettings();
        Assert.Equal(("[QC]", 7, 22, 3, 3), (d.Label, d.SmsFromHour, d.SmsToHour, d.MaxSmsPerDay, d.MaxEmailPerDay));
        Assert.Contains("91/2020", d.LegalBasis);
        Assert.Equal("[AD]", MarketingRules.ValidateSettings(1, S(label: "[AD]")).Label);
        Assert.Throws<ErpException>(() => MarketingRules.ValidateSettings(1, S(label: "[ADV]")));
        Assert.Throws<ErpException>(() => MarketingRules.ValidateSettings(1, S(from: 22, to: 7)));
        Assert.Throws<ErpException>(() => MarketingRules.ValidateSettings(1, S(sms: 0)));
        Assert.Throws<ErpException>(() => MarketingRules.ValidateSettings(1, S(senderEmail: "x")));
    }

    [Fact]
    public void Consent_needs_decree_method_and_evidence_for_opt_in()
    {
        var c = MarketingRules.ValidateConsent(new ConsentInput("email", " An@Mail.VN ", "opt_in", "form", "Phieu DK so 12"));
        Assert.Equal("an@mail.vn", c.Address);
        Assert.Equal("0903222333", MarketingRules.ValidateConsent(new ConsentInput("sms", "+84 903 222 333", "opt_in", "hotline", "Cuoc goi 10:00")).Address);
        Assert.Throws<ErpException>(() => MarketingRules.ValidateConsent(new ConsentInput("email", "an@mail.vn", "opt_in", "form", " ")));       // Đ11.4
        Assert.Throws<ErpException>(() => MarketingRules.ValidateConsent(new ConsentInput("email", "an@mail.vn", "opt_in", "link", "x")));      // không phải cách Đ11.2
        Assert.Throws<ErpException>(() => MarketingRules.ValidateConsent(new ConsentInput("sms", "12345", "opt_in", "form", "x")));
        Assert.Throws<ErpException>(() => MarketingRules.ValidateConsent(new ConsentInput("zalo", "a@b.vn", "opt_in", "form", "x")));
        MarketingRules.ValidateConsent(new ConsentInput("email", "an@mail.vn", "opt_out", "phone", null));
    }

    [Fact]
    public void Content_labels_footer_and_window()
    {
        var s = MarketingRules.ValidateSettings(1, S());
        Assert.Equal("[QC] Chao Anh Ba, uu dai 10% Tu choi: soan TC gui 8x77", MarketingRules.SmsText(s, "Chao {ten}, uu dai 10%", "Anh Ba", null));
        Assert.Equal("[QC] Khuyen mai thang 12", MarketingRules.EmailSubject(s, " Khuyen mai thang 12 "));
        var html = MarketingRules.EmailHtml(s, "Kinh gui {ten} - {khach}", "Anh Ba", "Cong ty X", "https://erp.vn/api/public/unsubscribe/abc");
        Assert.Contains("Kinh gui Anh Ba - Cong ty X", html);
        // Đ19.2: thông tin người quảng cáo liền trước phần từ chối; Đ20: phần từ chối ở cuối, khẳng định quyền từ chối tất cả, 3 cách.
        Assert.True(html.IndexOf("Người quảng cáo:") < html.IndexOf("quyền từ chối nhận tất cả"));
        Assert.Contains("https://erp.vn/api/public/unsubscribe/abc", html);
        Assert.Contains("mk@congty.vn", html);
        Assert.Contains("0281234567", html);
        Assert.True(MarketingRules.InSmsWindow(s, new DateTime(2026, 1, 1, 7, 0, 0)));
        Assert.False(MarketingRules.InSmsWindow(s, new DateTime(2026, 1, 1, 22, 0, 0)));
        Assert.False(MarketingRules.InSmsWindow(s, new DateTime(2026, 1, 1, 6, 59, 0)));
    }

    [Fact]
    public void Start_problems_and_campaign_validation()
    {
        var empty = new MarketingSettings();
        Assert.Equal(2, MarketingRules.StartProblems("sms", empty, null, null).Count);          // tên định danh + hướng dẫn từ chối
        Assert.Equal(2, MarketingRules.StartProblems("email", empty, null, null).Count);        // thông tin người quảng cáo + PublicBaseUrl
        Assert.Empty(MarketingRules.StartProblems("email", MarketingRules.ValidateSettings(1, S()), null, "https://erp.vn"));
        Assert.Empty(MarketingRules.StartProblems("sms", MarketingRules.ValidateSettings(1, S()), "CONGTYA", null));
        Assert.Throws<ErpException>(() => MarketingRules.ValidateCampaign(new CampaignInput(null, "A", "email", null, "x", null)));
        Assert.Throws<ErpException>(() => MarketingRules.ValidateCampaign(new CampaignInput(null, "A", "sms", null, new string('x', 321), null)));
        Assert.Throws<ErpException>(() => MarketingRules.ValidateCampaign(new CampaignInput(null, "A", "sms", null, "x", new CampaignAudience(false, false, false))));
        Assert.Null(MarketingRules.ValidateCampaign(new CampaignInput(null, "A", "sms", "bo qua", "x", null)).Subject);
    }
}
