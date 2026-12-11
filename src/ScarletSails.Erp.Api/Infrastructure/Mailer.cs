using System.Data;
using System.Net;
using System.Net.Mail;
using System.Text;
using Dapper;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>Cấu hình gửi thư của đơn vị. Mật khẩu đọc từ biến môi trường tên <see cref="PasswordEnv"/>, không lưu CSDL.</summary>
public sealed record MailAttachment(string Name, byte[] Data, string ContentType);

public sealed record MailSettings(bool Enabled, string? Host, int Port, bool UseTls, string? Username, string? PasswordEnv,
    string? FromAddress, string? FromName, bool RemindOverdue, bool RemindDebt = false, int RemindDebtDays = 7, bool NotifyRecurring = true,
    bool TodoDigest = true, int TodoDigestHour = 7, bool RemindAdvance = false, int RemindAdvanceDays = 7, bool RemindOther = false,
    bool RemindPrepay = false, int RemindPrepayDays = 7);

/// <summary>Gửi thư qua SMTP (STARTTLS khi bật UseTls). Ghi nhật ký mail_log mỗi lần gửi.</summary>
public static class Mailer
{
    public static Task<MailSettings?> LoadAsync(IDbConnection conn, int companyId)
        => conn.QuerySingleOrDefaultAsync<MailSettings>("""
            select enabled as "Enabled", host as "Host", port as "Port", use_tls as "UseTls", username as "Username",
                   password_env as "PasswordEnv", from_address as "FromAddress", from_name as "FromName", remind_overdue as "RemindOverdue",
                   remind_debt as "RemindDebt", remind_debt_days as "RemindDebtDays", notify_recurring as "NotifyRecurring",
                   todo_digest as "TodoDigest", todo_digest_hour as "TodoDigestHour", remind_advance as "RemindAdvance",
                   remind_advance_days as "RemindAdvanceDays", remind_other as "RemindOther", remind_prepay as "RemindPrepay",
                   remind_prepay_days as "RemindPrepayDays"
            from mail_settings where company_id = @companyId
            """, new { companyId });

    /// <summary>Kiểm cấu hình đủ để gửi; trả lời lỗi bằng tiếng Việt cho người dùng.</summary>
    public static void EnsureReady(MailSettings? s)
    {
        if (s is null || !s.Enabled) throw new ErpException("Chưa bật gửi thư — vào Hệ thống › Cấu hình thư điện tử.");
        if (string.IsNullOrWhiteSpace(s.Host) || string.IsNullOrWhiteSpace(s.FromAddress))
            throw new ErpException("Cấu hình thư thiếu máy chủ SMTP hoặc địa chỉ gửi.");
        if (!string.IsNullOrWhiteSpace(s.Username) && string.IsNullOrEmpty(Password(s)))
            throw new ErpException($"Biến môi trường {s.PasswordEnv} (mật khẩu thư) chưa có trên máy chủ.");
    }

    private static string? Password(MailSettings s)
        => string.IsNullOrWhiteSpace(s.PasswordEnv) ? null : Environment.GetEnvironmentVariable(s.PasswordEnv);

    public static async Task SendAsync(IDbConnection conn, int companyId, MailSettings s, string kind, string to, string subject, string html,
        CancellationToken ct = default, IReadOnlyList<MailAttachment>? attachments = null, IReadOnlyList<string>? cc = null)
    {
        EnsureReady(s);
        try
        {
            using var client = new SmtpClient(s.Host!.Trim(), s.Port)
            {
                EnableSsl = s.UseTls, DeliveryMethod = SmtpDeliveryMethod.Network, Timeout = 30_000,
            };
            if (!string.IsNullOrWhiteSpace(s.Username)) client.Credentials = new NetworkCredential(s.Username, Password(s));
            using var msg = new MailMessage(new MailAddress(s.FromAddress!.Trim(), s.FromName ?? "Scarlet Sails ERP", Encoding.UTF8), new MailAddress(to))
            {
                Subject = subject, Body = html, IsBodyHtml = true, BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8,
            };
            foreach (var c in cc ?? []) msg.CC.Add(new MailAddress(c));
            foreach (var a in attachments ?? [])
                msg.Attachments.Add(new Attachment(new MemoryStream(a.Data), a.Name, a.ContentType));
            await client.SendMailAsync(msg, ct);
            await Log(conn, companyId, kind, to, subject, "sent", null);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException or IOException)
        {
            await Log(conn, companyId, kind, to, subject, "failed", ex.Message);
            throw new ErpException($"Không gửi được thư tới {to}: {ex.Message}");
        }
    }

    private static Task Log(IDbConnection conn, int companyId, string kind, string to, string subject, string status, string? error)
        => conn.ExecuteAsync("""
            insert into mail_log(company_id, kind, to_address, subject, status, error) values (@companyId, @kind, @to, @subject, @status, @error)
            """, new { companyId, kind, to, subject = subject.Length > 300 ? subject[..300] : subject, status, error });

    public static string Esc(string? s) => WebUtility.HtmlEncode(s ?? "");
}
