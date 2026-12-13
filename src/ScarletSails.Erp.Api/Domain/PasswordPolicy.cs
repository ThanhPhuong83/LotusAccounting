using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chính sách mật khẩu (184) — cột <c>login_policy.pw_*</c>. Lớp có setter để Dapper đọc thẳng.</summary>
public sealed class PasswordPolicy
{
    public int MinLength { get; set; } = 8;
    public bool RequireLetter { get; set; } = true;
    public bool RequireUpper { get; set; }
    public bool RequireLower { get; set; }
    public bool RequireDigit { get; set; } = true;
    public bool RequireSpecial { get; set; }
    /// <summary>0 = không hết hạn.</summary>
    public int ExpireDays { get; set; }
    public int RemindDays { get; set; } = 7;
    /// <summary>Không dùng lại N mật khẩu gần nhất (tính cả mật khẩu đang dùng); 0 = không cấm.</summary>
    public int History { get; set; }
    public bool BlockCommon { get; set; }
    /// <summary>Mật khẩu do quản trị đặt: mặc định bắt đổi ở lần đăng nhập đầu.</summary>
    public bool ForceChange { get; set; } = true;

    /// <summary>Đúng quy tắc trước 184: tối thiểu 8 ký tự, có chữ và số.</summary>
    public static PasswordPolicy Default => new();

    public const string SelectColumns = """
        pw_min_length as "MinLength", pw_require_letter as "RequireLetter", pw_require_upper as "RequireUpper", pw_require_lower as "RequireLower",
        pw_require_digit as "RequireDigit", pw_require_special as "RequireSpecial", pw_expire_days as "ExpireDays", pw_remind_days as "RemindDays",
        pw_history as "History", pw_block_common as "BlockCommon", pw_force_change as "ForceChange"
        """;
}

/// <summary>Tình trạng mật khẩu của một tài khoản để nhắc: ok / sắp hết hạn / đã hết hạn / không đạt chính sách hiện hành.</summary>
public sealed record PasswordStatus(string Status, DateTime? ExpiresAt, int? DaysLeft);

public static class PasswordRules
{
    /// <summary>Giới hạn trên để băm PBKDF2 không bị lạm dụng (chuỗi rất dài).</summary>
    public const int MaxLength = 128;
    public const int HistoryKeep = 24;

    public static readonly IReadOnlyDictionary<string, string> StatusLabels = new Dictionary<string, string>
    {
        ["ok"] = "Đạt",
        ["expiring"] = "Sắp hết hạn",
        ["expired"] = "Đã hết hạn",
        ["weak"] = "Không đạt chính sách hiện hành",
        ["must_change"] = "Phải đổi khi đăng nhập",
    };

    private static readonly Lazy<HashSet<string>> Common = new(LoadCommon);

    private static HashSet<string> LoadCommon()
    {
        using var s = typeof(PasswordRules).Assembly.GetManifestResourceStream("security.common-passwords.txt")
            ?? throw new InvalidOperationException("Thiếu tài nguyên security.common-passwords.txt");
        using var r = new StreamReader(s);
        var set = new HashSet<string>(StringComparer.Ordinal);
        while (r.ReadLine() is { } line)
        {
            var t = line.Trim();
            if (t.Length > 0 && t[0] != '#') set.Add(t.ToLowerInvariant());
        }
        return set;
    }

    public static int CommonCount => Common.Value.Count;

    /// <summary>
    /// Mật khẩu phổ biến: khớp nguyên văn (không phân biệt hoa thường) với danh sách, hoặc phần chữ ở giữa sau khi bỏ số / ký tự ở đầu và cuối
    /// (vd "Admin@123" → "admin", "Password1!" → "password") — phần chữ từ 4 ký tự trở lên mới xét để không chặn nhầm mật khẩu dài có từ ngắn.
    /// </summary>
    public static bool IsCommon(string password)
    {
        var lower = password.ToLowerInvariant();
        if (Common.Value.Contains(lower)) return true;
        var core = lower.Trim().DropStart(c => !char.IsLetter(c)).DropEnd(c => !char.IsLetter(c));
        return core.Length >= 4 && core.Length < lower.Length && Common.Value.Contains(core);
    }

    private static string DropStart(this string s, Func<char, bool> drop)
    {
        var i = 0;
        while (i < s.Length && drop(s[i])) i++;
        return s[i..];
    }

    private static string DropEnd(this string s, Func<char, bool> drop)
    {
        var i = s.Length;
        while (i > 0 && drop(s[i - 1])) i--;
        return s[..i];
    }

    public static bool IsSpecial(char c) => !char.IsLetterOrDigit(c);

    /// <summary>Lỗi của mật khẩu mới theo chính sách (chưa gồm kiểm dùng lại — cần CSDL). Rỗng = đạt.</summary>
    public static List<string> Check(string? password, PasswordPolicy p)
    {
        var errs = new List<string>();
        var pw = password ?? "";
        if (pw.Length < p.MinLength) errs.Add($"Mật khẩu tối thiểu {p.MinLength} ký tự.");
        if (pw.Length > MaxLength) errs.Add($"Mật khẩu tối đa {MaxLength} ký tự.");
        if (pw.Length > 0 && pw.Trim().Length != pw.Length) errs.Add("Mật khẩu không bắt đầu hoặc kết thúc bằng dấu cách.");
        var missing = new List<string>();
        if (p.RequireLetter && !pw.Any(char.IsLetter)) missing.Add("chữ cái");
        if (p.RequireUpper && !pw.Any(char.IsUpper)) missing.Add("chữ hoa");
        if (p.RequireLower && !pw.Any(char.IsLower)) missing.Add("chữ thường");
        if (p.RequireDigit && !pw.Any(char.IsDigit)) missing.Add("chữ số");
        if (p.RequireSpecial && !pw.Any(IsSpecial)) missing.Add("ký tự đặc biệt (vd ! @ # $ %)");
        if (missing.Count > 0) errs.Add("Mật khẩu phải có " + string.Join(", ", missing) + ".");
        if (p.BlockCommon && pw.Length > 0 && IsCommon(pw)) errs.Add("Mật khẩu quá phổ biến, dễ bị dò — chọn mật khẩu khác.");
        return errs;
    }

    /// <summary>Mô tả chính sách cho người dùng (hiện dưới ô nhập mật khẩu).</summary>
    public static string Describe(PasswordPolicy p)
    {
        var need = new List<string>();
        if (p.RequireUpper) need.Add("chữ hoa");
        if (p.RequireLower) need.Add("chữ thường");
        if (p.RequireLetter && !p.RequireUpper && !p.RequireLower) need.Add("chữ");
        if (p.RequireDigit) need.Add("số");
        if (p.RequireSpecial) need.Add("ký tự đặc biệt");
        var s = $"Tối thiểu {p.MinLength} ký tự" + (need.Count > 0 ? ", gồm " + JoinVi(need) : "") + ".";
        if (p.History > 0) s += $" Không trùng {p.History} mật khẩu gần nhất.";
        if (p.BlockCommon) s += " Không dùng mật khẩu phổ biến.";
        if (p.ExpireDays > 0) s += $" Đổi mật khẩu sau mỗi {p.ExpireDays} ngày.";
        return s;
    }

    private static string JoinVi(List<string> items) => items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " và " + items[^1];

    public static List<string> ValidatePolicy(PasswordPolicy p)
    {
        var errs = new List<string>();
        if (p.MinLength is < 8 or > 64) errs.Add("Độ dài tối thiểu từ 8 đến 64 ký tự.");
        if (p.ExpireDays is < 0 or > 365) errs.Add("Số ngày hết hạn từ 0 (không hết hạn) đến 365.");
        if (p.RemindDays is < 1 or > 60) errs.Add("Số ngày nhắc trước từ 1 đến 60.");
        if (p.ExpireDays > 0 && p.RemindDays >= p.ExpireDays) errs.Add("Số ngày nhắc trước phải nhỏ hơn số ngày hết hạn.");
        if (p.History is < 0 or > HistoryKeep) errs.Add($"Số mật khẩu gần nhất không được dùng lại từ 0 đến {HistoryKeep}.");
        return errs;
    }

    /// <summary>Hạn mật khẩu: null khi không hết hạn.</summary>
    public static DateTime? ExpiresAt(DateTime changedAt, PasswordPolicy p) => p.ExpireDays > 0 ? changedAt.AddDays(p.ExpireDays) : null;

    /// <summary>
    /// Tình trạng để nhắc (184: hết hạn / không đạt chỉ nhắc, vẫn cho vào). Thứ tự: phải đổi → đã hết hạn → không đạt chính sách → sắp hết hạn → đạt.
    /// <paramref name="policyOk"/> null = chưa kiểm (chưa đăng nhập lại từ khi có 184) → không nhắc.
    /// </summary>
    public static PasswordStatus Status(DateTime changedAt, bool mustChange, bool? policyOk, PasswordPolicy p, DateTime now)
    {
        var exp = ExpiresAt(changedAt, p);
        int? left = exp is { } e ? (int)Math.Ceiling((e - now).TotalDays) : null;
        if (mustChange) return new("must_change", exp, left);
        if (exp is { } x && now >= x) return new("expired", exp, left);
        if (policyOk == false) return new("weak", exp, left);
        if (left is { } l && l <= p.RemindDays) return new("expiring", exp, left);
        return new("ok", exp, left);
    }

    /// <summary>Câu nhắc cho người dùng; null khi đạt.</summary>
    public static string? Message(PasswordStatus s) => s.Status switch
    {
        "must_change" => "Bạn phải đổi mật khẩu.",
        "expired" => "Mật khẩu đã hết hạn" + (s.ExpiresAt is { } e ? $" từ {e.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}" : "") + ". Vui lòng đổi mật khẩu.",
        "weak" => "Mật khẩu hiện tại không đạt chính sách mật khẩu của hệ thống. Vui lòng đổi mật khẩu.",
        "expiring" => $"Mật khẩu sẽ hết hạn sau {Math.Max(s.DaysLeft ?? 0, 0)} ngày" + (s.ExpiresAt is { } e2 ? $" ({e2.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)})" : "") + ". Nên đổi mật khẩu.",
        _ => null,
    };
}
