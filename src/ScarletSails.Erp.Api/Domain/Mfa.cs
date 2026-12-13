using System.Security.Cryptography;
using System.Text;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chính sách xác thực 2 lớp (cột mfa_* của login_policy). TrustedDays = 0: không ghi nhớ thiết bị.</summary>
public sealed record MfaPolicy(string Mode, int[] RoleIds, bool Admins, bool AllowTotp, bool AllowEmail, int TrustedDays, int? MailCompanyId)
{
    public static readonly MfaPolicy Default = new(MfaRules.ModeOff, [], true, true, true, 30, null);
}

/// <summary>Quy tắc xác thực 2 lớp (182): khi nào bắt buộc, phương thức được dùng, mã TOTP (RFC 6238), mã khôi phục.</summary>
public static class MfaRules
{
    public const string ModeOff = "off", ModeOptional = "optional", ModeRoles = "roles", ModeAll = "all";
    public static readonly string[] Modes = [ModeOff, ModeOptional, ModeRoles, ModeAll];

    public static readonly IReadOnlyDictionary<string, string> ModeLabels = new Dictionary<string, string>
    {
        [ModeOff] = "Tắt",
        [ModeOptional] = "Người dùng tự bật",
        [ModeRoles] = "Bắt buộc theo vai trò",
        [ModeAll] = "Bắt buộc tất cả tài khoản",
    };

    public static readonly IReadOnlyDictionary<string, string> MethodLabels = new Dictionary<string, string>
    {
        ["password"] = "Mật khẩu",
        ["mfa-totp"] = "Mật khẩu + ứng dụng xác thực",
        ["mfa-email"] = "Mật khẩu + mã email",
        ["mfa-recovery"] = "Mật khẩu + mã khôi phục",
        ["mfa-enroll"] = "Mật khẩu + cài ứng dụng xác thực",
        ["trusted-device"] = "Mật khẩu + thiết bị tin cậy",
        ["ldap"] = "Tài khoản công ty (LDAP)",
        ["ldap-mfa-totp"] = "LDAP + ứng dụng xác thực",
        ["ldap-mfa-email"] = "LDAP + mã email",
        ["ldap-mfa-recovery"] = "LDAP + mã khôi phục",
        ["ldap-mfa-enroll"] = "LDAP + cài ứng dụng xác thực",
        ["ldap-trusted-device"] = "LDAP + thiết bị tin cậy",
        ["sso"] = "Đăng nhập một lần (SSO)",
    };

    public static readonly TimeSpan ChallengeLife = TimeSpan.FromMinutes(10);
    public const int MaxAttempts = 5;
    public static readonly TimeSpan EmailCodeLife = TimeSpan.FromMinutes(5);
    public const int EmailResendSeconds = 60;
    public const int MaxEmailSends = 5;
    public const int RecoveryCount = 10;
    public const int TotpDigits = 6, TotpPeriod = 30;

    /// <summary>
    /// Tài khoản có phải qua lớp 2 không. Đã cài ứng dụng xác thực (và chính sách cho dùng) thì luôn hỏi, trừ khi chính sách tắt;
    /// chưa cài: bắt buộc khi chế độ "tất cả", hoặc "theo vai trò" mà là quản trị (khi chọn) / thuộc vai trò được chọn.
    /// </summary>
    public static bool Required(MfaPolicy p, bool totpEnrolled, bool isAdmin, int? roleId)
    {
        if (p.Mode == ModeOff) return false;
        if (totpEnrolled && p.AllowTotp) return true;
        return Mandatory(p, isAdmin, roleId);
    }

    /// <summary>Chính sách bắt buộc tài khoản này (không tính việc tự bật) — khi đó người dùng không tự tắt được.</summary>
    public static bool Mandatory(MfaPolicy p, bool isAdmin, int? roleId) => p.Mode switch
    {
        ModeAll => true,
        ModeRoles => (p.Admins && isAdmin) || (roleId is int r && p.RoleIds.Contains(r)),
        _ => false,
    };

    /// <summary>Phương thức dùng được ở bước đăng nhập: totp (đã cài), email (cho phép + có email), recovery (đã cài + còn mã).</summary>
    public static List<string> Methods(MfaPolicy p, bool totpEnrolled, bool hasEmail, int recoveryLeft)
    {
        var m = new List<string>();
        if (totpEnrolled && p.AllowTotp) m.Add("totp");
        if (p.AllowEmail && hasEmail) m.Add("email");
        if (totpEnrolled && p.AllowTotp && recoveryLeft > 0) m.Add("recovery");
        return m;
    }

    public static List<string> ValidatePolicy(MfaPolicy p)
    {
        var errs = new List<string>();
        if (!Modes.Contains(p.Mode)) errs.Add("Chế độ xác thực 2 lớp không hợp lệ.");
        if (p.Mode != ModeOff && !p.AllowTotp && !p.AllowEmail) errs.Add("Bật xác thực 2 lớp phải cho dùng ít nhất một cách: ứng dụng xác thực hoặc mã email.");
        if (p.Mode == ModeRoles && !p.Admins && p.RoleIds.Length == 0) errs.Add("Chế độ theo vai trò: chọn ít nhất một vai trò hoặc tài khoản quản trị.");
        if (p.TrustedDays is < 0 or > 365) errs.Add("Số ngày ghi nhớ thiết bị từ 0 (không ghi nhớ) đến 365.");
        if (p.Mode != ModeOff && p.AllowEmail && p.MailCompanyId is null) errs.Add("Cho nhận mã qua email: chọn đơn vị có cấu hình thư dùng để gửi mã.");
        return errs;
    }

    // ---------------- TOTP (RFC 6238, HMAC-SHA1, 6 số, 30 giây) ----------------

    private const string B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>Bí mật mới: 20 byte ngẫu nhiên, mã Base32 (32 ký tự).</summary>
    public static string NewSecret() => Base32Encode(RandomNumberGenerator.GetBytes(20));

    public static string Base32Encode(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(B32[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(B32[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Base32Decode(string s)
    {
        var clean = s.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
        var output = new List<byte>(clean.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var ch in clean)
        {
            var v = B32.IndexOf(ch);
            if (v < 0) throw new FormatException("Base32 không hợp lệ.");
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }
        return [.. output];
    }

    public static long StepOf(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds() / TotpPeriod;

    /// <summary>Mã TOTP của một bước thời gian; <paramref name="digits"/> 6 (mặc định) hoặc 8 (vector thử của RFC).</summary>
    public static string Code(byte[] key, long step, int digits = TotpDigits)
    {
        var msg = new byte[8];
        for (var i = 7; i >= 0; i--) { msg[i] = (byte)(step & 0xFF); step >>= 8; }
        var hash = HMACSHA1.HashData(key, msg);
        var offset = hash[^1] & 0x0F;
        var bin = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        var mod = (int)Math.Pow(10, digits);
        return (bin % mod).ToString(new string('0', digits));
    }

    /// <summary>
    /// Bước thời gian khớp mã (chấp nhận lệch ±1 bước = ±30 giây), 0 khi không khớp hoặc bước ≤ <paramref name="lastStep"/> (mã đã dùng).
    /// </summary>
    public static long MatchStep(string base32Secret, string? code, long lastStep, DateTime utcNow)
    {
        var c = new string((code ?? "").Where(char.IsDigit).ToArray());
        if (c.Length != TotpDigits) return 0;
        var key = Base32Decode(base32Secret);
        var now = StepOf(utcNow);
        for (var d = -1; d <= 1; d++)
        {
            var step = now + d;
            if (step <= lastStep) continue;
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, step)), Encoding.ASCII.GetBytes(c))) return step;
        }
        return 0;
    }

    public static string OtpAuthUri(string issuer, string account, string secret)
        => $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={secret}&issuer={Uri.EscapeDataString(issuer)}"
           + $"&algorithm=SHA1&digits={TotpDigits}&period={TotpPeriod}";

    // ---------------- Mã khôi phục, mã email, băm ----------------

    private const string RecoveryAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    /// <summary>10 mã dạng xxxxx-xxxxx (bỏ ký tự dễ nhầm i, l, o, 0, 1).</summary>
    public static List<string> NewRecoveryCodes()
    {
        var list = new List<string>(RecoveryCount);
        for (var n = 0; n < RecoveryCount; n++)
        {
            var chars = new char[10];
            for (var i = 0; i < 10; i++) chars[i] = RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
            list.Add($"{new string(chars, 0, 5)}-{new string(chars, 5, 5)}");
        }
        return list;
    }

    /// <summary>Chuẩn hoá mã khôi phục trước khi băm: chữ thường, bỏ khoảng trắng và gạch.</summary>
    public static string NormalizeRecovery(string? code) => new((code ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    public static string NewEmailCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    /// <summary>Mã ngẫu nhiên gửi cho trình duyệt (thử thách / thiết bị tin cậy): 32 byte, Base64Url.</summary>
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static bool HashEquals(string? storedHex, string value)
        => storedHex is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(storedHex), Encoding.ASCII.GetBytes(Hash(value)));

    /// <summary>Che email: n***@d***.com.</summary>
    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0) return "***";
        var name = email[..at];
        var domain = email[(at + 1)..];
        var dot = domain.LastIndexOf('.');
        var host = dot > 0 ? domain[..dot] : domain;
        var tld = dot > 0 ? domain[dot..] : "";
        return $"{name[0]}***@{(host.Length > 0 ? host[0] : '*')}***{tld}";
    }

    public static bool IsEmail(string? s) => !string.IsNullOrWhiteSpace(s) && s.Contains('@') && s.IndexOf('@') < s.Length - 1;
}
