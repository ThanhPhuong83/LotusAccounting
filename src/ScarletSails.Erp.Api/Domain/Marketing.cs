using System.Net;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public sealed record MarketingSettingsInput(string Label, int SmsFromHour, int SmsToHour, int MaxSmsPerDay, int MaxEmailPerDay, string? SenderName, string? SenderPhone,
    string? SenderEmail, string? SenderAddress, string? SenderWebsite, string? SmsOptoutText, string? LegalBasis);

public sealed class MarketingSettings
{
    public int CompanyId { get; set; }
    public string Label { get; set; } = "[QC]";
    public int SmsFromHour { get; set; } = 7;
    public int SmsToHour { get; set; } = 22;
    public int MaxSmsPerDay { get; set; } = 3;
    public int MaxEmailPerDay { get; set; } = 3;
    public string? SenderName { get; set; }
    public string? SenderPhone { get; set; }
    public string? SenderEmail { get; set; }
    public string? SenderAddress { get; set; }
    public string? SenderWebsite { get; set; }
    public string? SmsOptoutText { get; set; }
    public string LegalBasis { get; set; } = MarketingRules.DefaultLegalBasis;
}

public sealed record ConsentInput(string Channel, string Address, string Status, string Method, string? Evidence, int? PartnerId = null, int? ContactId = null, int? LeadId = null);

public sealed record CampaignAudience(bool Contacts = true, bool Partners = false, bool Leads = false, int? PartnerGroupId = null, string? Segment = null);

public sealed record CampaignInput(string? Code, string Name, string Channel, string? Subject, string Body, CampaignAudience? Audience);

/// <summary>
/// Quảng cáo qua email / SMS (232). Mặc định theo Nghị định 91/2020/NĐ-CP: đồng ý trước (Điều 11 khoản 2 — 4 cách a–d), nhãn [QC] / [AD] đầu nội dung SMS
/// (Điều 15) / đầu chủ đề thư (Điều 18), SMS 07–22 giờ, tối đa 03 SMS / 03 thư mỗi 24 giờ cho một người nhận (Điều 13 khoản 5, 6 — trừ thoả thuận khác),
/// phần từ chối cuối tin / thư (Điều 16, 20), thông tin người quảng cáo liền trước phần từ chối thư (Điều 19). Ngưỡng là tham số đơn vị.
/// </summary>
public static class MarketingRules
{
    public const string DefaultLegalBasis = "Nghị định 91/2020/NĐ-CP (Điều 11, 13, 15, 16, 18, 19, 20)";
    public static readonly string[] Channels = ["email", "sms"];
    /// <summary>Cách đồng ý nhận quảng cáo — Điều 11 khoản 2 điểm a–d.</summary>
    public static readonly Dictionary<string, string> OptInMethods = new()
    {
        ["reply_sms"] = "Đồng ý sau tin nhắn đăng ký quảng cáo đầu tiên (Đ11.2.a)",
        ["form"] = "Khai báo, xác nhận trên mẫu đăng ký giấy / trang web / ứng dụng / mạng xã hội (Đ11.2.b)",
        ["hotline"] = "Gọi điện / nhắn tin tổng đài để đăng ký (Đ11.2.c)",
        ["software"] = "Phần mềm hỗ trợ đăng ký nhận quảng cáo (Đ11.2.d)",
    };
    /// <summary>Cách từ chối: SMS (Điều 16 khoản 2: tin nhắn, điện thoại); thư (Điều 20 khoản 2: trang web, thư điện tử, điện thoại).</summary>
    public static readonly Dictionary<string, string> OptOutMethods = new()
    {
        ["link"] = "Từ chối qua trang web (liên kết trong thư)", ["email"] = "Từ chối bằng thư điện tử", ["sms"] = "Từ chối bằng tin nhắn",
        ["phone"] = "Từ chối qua điện thoại", ["manual"] = "Khách yêu cầu trực tiếp",
    };

    private static string? T(string? s, int max, string label)
    {
        var v = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (v?.Length > max) throw new ErpException($"{label} tối đa {max} ký tự.");
        return v;
    }

    public static MarketingSettings ValidateSettings(int companyId, MarketingSettingsInput i)
    {
        if (i.Label is not ("[QC]" or "[AD]")) throw new ErpException("Nhãn quảng cáo là [QC] hoặc [AD].");
        if (i.SmsFromHour is < 0 or > 23 || i.SmsToHour is < 1 or > 24 || i.SmsFromHour >= i.SmsToHour) throw new ErpException("Khung giờ gửi SMS không hợp lệ.");
        if (i.MaxSmsPerDay is < 1 or > 100 || i.MaxEmailPerDay is < 1 or > 100) throw new ErpException("Số tin / thư tối đa trong 24 giờ từ 1 đến 100.");
        var email = T(i.SenderEmail, 200, "Email người quảng cáo");
        if (email is not null && !IsEmail(email)) throw new ErpException("Email người quảng cáo không hợp lệ.");
        return new MarketingSettings
        {
            CompanyId = companyId, Label = i.Label, SmsFromHour = i.SmsFromHour, SmsToHour = i.SmsToHour, MaxSmsPerDay = i.MaxSmsPerDay, MaxEmailPerDay = i.MaxEmailPerDay,
            SenderName = T(i.SenderName, 200, "Tên người quảng cáo"), SenderPhone = T(i.SenderPhone, 30, "Điện thoại"), SenderEmail = email,
            SenderAddress = T(i.SenderAddress, 300, "Địa chỉ"), SenderWebsite = T(i.SenderWebsite, 200, "Trang thông tin"),
            SmsOptoutText = T(i.SmsOptoutText, 160, "Hướng dẫn từ chối SMS"), LegalBasis = T(i.LegalBasis, 300, "Căn cứ") ?? DefaultLegalBasis,
        };
    }

    public static bool IsEmail(string s) => Regex.IsMatch(s, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");

    /// <summary>Chuẩn hoá địa chỉ: email chữ thường; SMS số di động 0xxxxxxxxx. Không hợp lệ → null.</summary>
    public static string? Normalize(string channel, string? raw)
        => channel == "email"
            ? (string.IsNullOrWhiteSpace(raw) || !IsEmail(raw.Trim()) ? null : raw.Trim().ToLowerInvariant())
            : SmsSender.NormalizePhone(raw);

    public static ConsentInput ValidateConsent(ConsentInput i)
    {
        if (!Channels.Contains(i.Channel)) throw new ErpException("Kênh là email hoặc sms.");
        var addr = Normalize(i.Channel, i.Address) ?? throw new ErpException(i.Channel == "email" ? "Email không hợp lệ." : "Số di động không hợp lệ.");
        if (i.Status is not ("opt_in" or "opt_out")) throw new ErpException("Trạng thái là đồng ý hoặc từ chối.");
        var methods = i.Status == "opt_in" ? OptInMethods : OptOutMethods;
        if (!methods.ContainsKey(i.Method)) throw new ErpException(i.Status == "opt_in" ? "Chọn cách khách đồng ý (Nghị định 91/2020 Điều 11 khoản 2)." : "Chọn cách khách từ chối.");
        var ev = T(i.Evidence, 500, "Căn cứ");
        // Điều 11 khoản 4: phải kiểm tra được việc đã đồng ý trước một cách rõ ràng → ghi căn cứ (số phiếu đăng ký, thời điểm tin trả lời, mã cuộc gọi…).
        if (i.Status == "opt_in" && ev is null) throw new ErpException("Ghi căn cứ đồng ý (số phiếu đăng ký, thời điểm / nội dung tin trả lời, mã cuộc gọi…) để kiểm tra được khi cần.");
        return i with { Address = addr, Evidence = ev };
    }

    public static CampaignInput ValidateCampaign(CampaignInput i)
    {
        var name = T(i.Name, 200, "Tên chiến dịch") ?? throw new ErpException("Nhập tên chiến dịch.");
        if (!Channels.Contains(i.Channel)) throw new ErpException("Kênh là email hoặc sms.");
        var body = (i.Body ?? "").Trim();
        if (body.Length == 0) throw new ErpException("Nhập nội dung.");
        string? subject = null;
        if (i.Channel == "email")
        {
            subject = T(i.Subject, 180, "Chủ đề") ?? throw new ErpException("Nhập chủ đề thư.");
            if (body.Length > 100_000) throw new ErpException("Nội dung thư quá dài.");
        }
        else if (body.Length > 320) throw new ErpException("Nội dung SMS tối đa 320 ký tự (chưa gồm nhãn và hướng dẫn từ chối).");
        var a = i.Audience ?? new CampaignAudience();
        if (!a.Contacts && !a.Partners && !a.Leads) throw new ErpException("Chọn ít nhất một nguồn người nhận.");
        if (a.Segment is not null and not ("vip" or "loyal" or "new" or "regular" or "at_risk" or "lost" or "none")) throw new ErpException("Hạng khách không hợp lệ.");
        return i with { Code = T(i.Code, 30, "Mã"), Name = name, Subject = subject, Body = body, Audience = a };
    }

    /// <summary>Thiếu gì để bắt đầu gửi theo kênh (Điều 13 khoản 8 tên định danh; Điều 16 hướng dẫn từ chối SMS; Điều 19, 20 thông tin người quảng cáo + từ chối thư).</summary>
    public static List<string> StartProblems(string channel, MarketingSettings s, string? smsSender, string? publicBaseUrl)
    {
        var p = new List<string>();
        if (channel == "sms")
        {
            if (string.IsNullOrWhiteSpace(smsSender)) p.Add("Chưa khai tên định danh (brandname) ở cấu hình SMS — chỉ được gửi tin quảng cáo bằng tên định danh (NĐ 91/2020 Đ13.8).");
            if (string.IsNullOrWhiteSpace(s.SmsOptoutText)) p.Add("Chưa khai hướng dẫn từ chối cuối tin SMS (NĐ 91/2020 Đ16).");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(s.SenderName) || string.IsNullOrWhiteSpace(s.SenderPhone) || string.IsNullOrWhiteSpace(s.SenderEmail) || string.IsNullOrWhiteSpace(s.SenderAddress))
                p.Add("Khai đủ tên, điện thoại, email, địa chỉ người quảng cáo (NĐ 91/2020 Đ19) ở Cấu hình quảng cáo.");
            if (string.IsNullOrWhiteSpace(publicBaseUrl)) p.Add("Máy chủ chưa đặt App:PublicBaseUrl — cần cho liên kết từ chối nhận thư (NĐ 91/2020 Đ20).");
        }
        return p;
    }

    /// <summary>Thay {ten} (tên người nhận), {khach} (tên khách hàng / công ty).</summary>
    public static string Personalize(string body, string? name, string? customer)
        => body.Replace("{ten}", name ?? "Quý khách").Replace("{khach}", customer ?? name ?? "");

    /// <summary>Nội dung SMS: nhãn đứng đầu (Đ15) + nội dung + hướng dẫn từ chối ở cuối (Đ16).</summary>
    public static string SmsText(MarketingSettings s, string body, string? name, string? customer)
        => $"{s.Label} {Personalize(body, name, customer).Trim()} {s.SmsOptoutText?.Trim()}".Trim();

    /// <summary>Chủ đề thư: nhãn đứng đầu (Đ18).</summary>
    public static string EmailSubject(MarketingSettings s, string subject) => $"{s.Label} {subject.Trim()}";

    /// <summary>Thân thư: nội dung + thông tin người quảng cáo liền trước phần từ chối (Đ19) + phần từ chối ở cuối, khẳng định quyền từ chối tất cả (Đ20).</summary>
    public static string EmailHtml(MarketingSettings s, string body, string? name, string? customer, string unsubscribeUrl)
    {
        static string E(string? v) => WebUtility.HtmlEncode(v ?? "");
        var content = Personalize(body, name, customer);
        if (!content.TrimStart().StartsWith('<')) content = "<p>" + E(content).Replace("\n", "<br>") + "</p>";
        var info = string.Join(" · ", new[] { s.SenderName, "ĐT " + s.SenderPhone, s.SenderEmail, s.SenderAddress, s.SenderWebsite }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(E));
        return $"""
            <div style="font-family:Arial,sans-serif;font-size:14px;color:#222">{content}
            <hr style="border:none;border-top:1px solid #ddd;margin:20px 0 8px">
            <div style="font-size:12px;color:#555"><b>Người quảng cáo:</b> {info}</div>
            <div style="font-size:12px;color:#555;margin-top:6px">Quý khách có quyền từ chối nhận tất cả thư quảng cáo từ {E(s.SenderName)}.
            Từ chối: <a href="{E(unsubscribeUrl)}">bấm vào đây</a>, hoặc trả lời thư này tới {E(s.SenderEmail)} với nội dung "TU CHOI", hoặc gọi {E(s.SenderPhone)}.</div></div>
            """;
    }

    /// <summary>SMS chỉ gửi trong khung giờ (giờ Việt Nam) — Đ13.6.</summary>
    public static bool InSmsWindow(MarketingSettings s, DateTime vnNow) => vnNow.Hour >= s.SmsFromHour && vnNow.Hour < s.SmsToHour;
}
