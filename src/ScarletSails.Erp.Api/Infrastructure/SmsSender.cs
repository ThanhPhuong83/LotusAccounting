using System.Data;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>Cấu hình kênh tin nhắn của đơn vị (206) — đọc từ sms_settings.</summary>
public sealed class SmsSettings
{
    public int CompanyId { get; set; }
    public bool Enabled { get; set; }
    public string Provider { get; set; } = "http";
    public string? Endpoint { get; set; }
    public string? TokenEnv { get; set; }
    public string AuthHeader { get; set; } = "Authorization";
    public string AuthScheme { get; set; } = "Bearer";
    public string? Sender { get; set; }
    public string PhoneFormat { get; set; } = "84";
    public string? BodyTemplate { get; set; }
    public string? ZnsDebtTemplate { get; set; }
    public int SendFromHour { get; set; } = 8;
    public int SendToHour { get; set; } = 20;
    public int DailyLimit { get; set; } = 200;
    public bool RemindDebt { get; set; }
    public int RemindDebtDays { get; set; } = 7;
    public string? DebtText { get; set; }
}

/// <summary>
/// Gửi tin nhắn SMS / Zalo ZNS (206). Không gắn cứng hãng SMS: nhà cung cấp "http" gọi POST tới địa chỉ khai báo với thân JSON theo mẫu ({{to}}, {{text}}, {{sender}}),
/// 2xx = đã gửi. Zalo ZNS: POST JSON {phone, template_id, template_data, tracking_id}, tiêu đề access_token; phản hồi error = 0 là thành công.
/// Mọi lần gửi (cả bị bỏ qua) ghi sms_log. Token đọc từ biến môi trường tên token_env.
/// </summary>
public static class SmsSender
{
    public const string DefaultZnsEndpoint = "https://business.openapi.zalo.me/message/template";
    public const string DefaultBody = """{"to":"{{to}}","from":"{{sender}}","text":"{{text}}"}""";
    public const string DefaultDebtText = "{{company}}: Quy khach {{partner}} co {{count}} hoa don qua han, tong {{amount}} dong. Vui long thanh toan. Xin cam on.";

    // Giữ nguyên chữ tiếng Việt trong thân JSON (chỉ thoát ký tự bắt buộc) — dễ đọc ở nhật ký nhà cung cấp.
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public sealed record Result(string Status, string? Ref, string? Error);

    public static async Task<SmsSettings?> SettingsAsync(IDbConnection conn, int companyId)
        => await conn.QuerySingleOrDefaultAsync<SmsSettings>("""
            select company_id as CompanyId, enabled as Enabled, provider as Provider, endpoint as Endpoint, token_env as TokenEnv, auth_header as AuthHeader,
                   auth_scheme as AuthScheme, sender as Sender, phone_format as PhoneFormat, body_template as BodyTemplate, zns_debt_template as ZnsDebtTemplate,
                   send_from_hour as SendFromHour, send_to_hour as SendToHour, daily_limit as DailyLimit, remind_debt as RemindDebt, remind_debt_days as RemindDebtDays,
                   debt_text as DebtText
            from sms_settings where company_id = @companyId
            """, new { companyId });

    /// <summary>Số di động Việt Nam về dạng 0xxxxxxxxx (bỏ khoảng trắng, dấu chấm / gạch, +84 / 84 đầu); không hợp lệ → null.</summary>
    public static string? NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = Regex.Replace(raw.Split([',', ';', '/'])[0], @"[\s.\-()]", "");
        if (s.StartsWith("+84")) s = "0" + s[3..];
        else if (s.StartsWith("84") && s.Length == 11) s = "0" + s[2..];
        return Regex.IsMatch(s, @"^0[35789]\d{8}$") ? s : null;
    }

    public static string Format(string phone0, string format) => format == "84" ? "84" + phone0[1..] : phone0;

    /// <summary>Thay {{khoá}} trong mẫu; json = true → giá trị được thoát như chuỗi JSON (mẫu thân yêu cầu).</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string> values, bool json)
        => Regex.Replace(template, @"\{\{\s*([a-z_]+)\s*\}\}", m => values.TryGetValue(m.Groups[1].Value, out var v)
            ? json ? JsonSerializer.Serialize(v, Relaxed)[1..^1] : v : m.Value);

    /// <summary>Trong khung giờ gửi (giờ Việt Nam) — chỉ áp cho tin tự động.</summary>
    public static bool InWindow(SmsSettings s, DateTime vnNow) => vnNow.Hour >= s.SendFromHour && vnNow.Hour < s.SendToHour;

    /// <summary>Kiểm cấu hình trước khi lưu / gửi.</summary>
    public static List<string> Problems(SmsSettings s)
    {
        var p = new List<string>();
        if (s.Provider == "http")
        {
            if (string.IsNullOrWhiteSpace(s.Endpoint)) p.Add("Nhập địa chỉ gọi gửi tin (endpoint) của nhà cung cấp SMS.");
            var body = s.BodyTemplate ?? DefaultBody;
            if (!body.Contains("{{to}}") || !body.Contains("{{text}}")) p.Add("Mẫu thân yêu cầu phải có {{to}} và {{text}}.");
            else
            {
                try { JsonDocument.Parse(Fill(body, new Dictionary<string, string> { ["to"] = "84900000000", ["text"] = "x\"y", ["sender"] = "S" }, true)); }
                catch (JsonException) { p.Add("Mẫu thân yêu cầu không phải JSON hợp lệ."); }
            }
        }
        if (!string.IsNullOrWhiteSpace(s.Endpoint) && !(Uri.TryCreate(s.Endpoint, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")))
            p.Add("Địa chỉ gọi gửi tin phải là http / https.");
        if (!string.IsNullOrWhiteSpace(s.TokenEnv) && !Regex.IsMatch(s.TokenEnv, "^[A-Za-z_][A-Za-z0-9_]{0,99}$"))
            p.Add("Tên biến môi trường chứa token chỉ gồm chữ, số, gạch dưới.");
        if (s.Provider == "zalo_zns" && string.IsNullOrWhiteSpace(s.TokenEnv)) p.Add("Zalo ZNS cần biến môi trường chứa access token của Official Account.");
        if (!Regex.IsMatch(s.AuthHeader ?? "", "^[A-Za-z][A-Za-z0-9-]{0,59}$")) p.Add("Tên tiêu đề xác thực không hợp lệ.");
        if (s.RemindDebt && s.Provider == "zalo_zns" && string.IsNullOrWhiteSpace(s.ZnsDebtTemplate)) p.Add("Nhắc nợ qua Zalo ZNS cần mã mẫu tin (template_id) đã được Zalo duyệt.");
        return p;
    }

    /// <summary>
    /// Gửi một tin. text = nội dung SMS; data = tham số mẫu ZNS. Bỏ qua (skipped) khi kênh tắt / số không hợp lệ / vượt giới hạn ngày. Không ném lỗi nhà cung cấp — trả trạng thái.
    /// </summary>
    public static async Task<Result> SendAsync(IDbConnection conn, SmsSettings s, string kind, string? rawPhone, string text, IReadOnlyDictionary<string, string>? data,
        string? znsTemplate, int? partnerId, int? userId, CancellationToken ct = default)
    {
        var phone = NormalizePhone(rawPhone);
        async Task<Result> Log(string status, string? reference, string? error)
        {
            await conn.ExecuteAsync("""
                insert into sms_log(company_id, kind, provider, to_phone, partner_id, body, status, provider_ref, error, created_by)
                values (@CompanyId, @kind, @Provider, @to, @partnerId, @text, @status, @reference, @error, @userId)
                """, new { s.CompanyId, kind, s.Provider, to = phone ?? (rawPhone ?? "").Trim()[..Math.Min(20, (rawPhone ?? "").Trim().Length)], partnerId, text, status, reference,
                error = error is { Length: > 1000 } ? error[..1000] : error, userId });
            return new(status, reference, error);
        }
        if (!s.Enabled) return await Log("skipped", null, "Chưa bật kênh tin nhắn.");
        if (phone is null) return await Log("skipped", null, $"Số điện thoại không hợp lệ: {rawPhone}");
        if (Problems(s) is { Count: > 0 } probs) return await Log("failed", null, string.Join(" ", probs));
        var today = await conn.ExecuteScalarAsync<int>("""
            select count(*)::int from sms_log where company_id = @CompanyId and status = 'sent' and at >= date_trunc('day', now() at time zone 'Asia/Ho_Chi_Minh') at time zone 'Asia/Ho_Chi_Minh'
            """, new { s.CompanyId });
        if (today >= s.DailyLimit) return await Log("skipped", null, $"Đã đạt giới hạn {s.DailyLimit} tin / ngày.");
        var token = string.IsNullOrWhiteSpace(s.TokenEnv) ? null : Environment.GetEnvironmentVariable(s.TokenEnv);
        if (!string.IsNullOrWhiteSpace(s.TokenEnv) && string.IsNullOrEmpty(token)) return await Log("failed", null, $"Chưa đặt biến môi trường {s.TokenEnv} trên máy chủ.");

        HttpRequestMessage req;
        if (s.Provider == "zalo_zns")
        {
            if (string.IsNullOrWhiteSpace(znsTemplate)) return await Log("skipped", null, "Chưa khai mã mẫu tin Zalo ZNS cho loại tin này.");
            var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["phone"] = Format(phone, "84"), ["template_id"] = znsTemplate, ["template_data"] = data ?? new Dictionary<string, string>(),
                ["tracking_id"] = $"erp{s.CompanyId}-{Guid.NewGuid():N}",
            }, Relaxed);
            req = new(HttpMethod.Post, string.IsNullOrWhiteSpace(s.Endpoint) ? DefaultZnsEndpoint : s.Endpoint) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("access_token", token);
        }
        else
        {
            var body = Fill(s.BodyTemplate ?? DefaultBody, new Dictionary<string, string> { ["to"] = Format(phone, s.PhoneFormat), ["text"] = text, ["sender"] = s.Sender ?? "" }, true);
            req = new(HttpMethod.Post, s.Endpoint) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (token is not null)
                req.Headers.TryAddWithoutValidation(s.AuthHeader, string.IsNullOrWhiteSpace(s.AuthScheme) ? token : $"{s.AuthScheme} {token}");
        }
        try
        {
            using var resp = await Http.SendAsync(req, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            string? reference = null;
            int? znsError = null;
            string? znsMessage = null;
            try
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Number) znsError = e.GetInt32();
                    if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) znsMessage = m.GetString();
                    var d = root.TryGetProperty("data", out var dd) && dd.ValueKind == JsonValueKind.Object ? dd : root;
                    foreach (var k in new[] { "msg_id", "message_id", "messageId", "id", "sms_id", "ref" })
                        if (d.TryGetProperty(k, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number) { reference = v.ToString(); break; }
                }
            }
            catch (JsonException) { /* phản hồi không phải JSON */ }
            reference = reference is { Length: > 100 } ? reference[..100] : reference;
            if (!resp.IsSuccessStatusCode)
                return await Log("failed", reference, $"Nhà cung cấp trả mã {(int)resp.StatusCode}: {(raw.Length > 300 ? raw[..300] : raw)}");
            if (s.Provider == "zalo_zns" && znsError is not 0)
                return await Log("failed", reference, $"Zalo ZNS lỗi {znsError}: {znsMessage}");
            return await Log("sent", reference, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return await Log("failed", null, $"Không gọi được nhà cung cấp: {e.Message}");
        }
    }
}
