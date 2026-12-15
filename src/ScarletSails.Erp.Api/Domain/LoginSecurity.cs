namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chính sách đăng nhập (một dòng login_policy). LockMinutes = 0: khoá đến khi quản trị mở; IdleMinutes = 0: không tự kết thúc khi không thao tác.
/// NewDeviceAlert (212): báo email khi đăng nhập từ thiết bị mới, gửi bằng cấu hình thư của đơn vị DeviceAlertCompanyId.</summary>
public sealed record LoginPolicy(bool SingleSession, int SessionHours, int IdleMinutes, int MaxFailed, int LockMinutes, int HistoryDays,
    bool NewDeviceAlert = false, int? DeviceAlertCompanyId = null)
{
    public static readonly LoginPolicy Default = new(true, 10, 0, 5, 10, 180);
}

/// <summary>Trạng thái phiên đọc từ login_sessions (kèm tài khoản còn hoạt động không).</summary>
public sealed record LoginSessionState(DateTime LastSeenAt, DateTime ExpiresAt, DateTime? LogoutAt, DateTime? RevokedAt, string? RevokedReason, bool UserActive);

/// <summary>Quy tắc phiên đăng nhập / khoá tài khoản (181).</summary>
public static class LoginRules
{
    /// <summary>Phiên coi là đang online khi có thao tác trong khoảng này.</summary>
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromMinutes(3);

    /// <summary>Lý do kết thúc phiên → nhãn hiển thị.</summary>
    public static readonly IReadOnlyDictionary<string, string> ReasonLabels = new Dictionary<string, string>
    {
        ["admin"] = "Quản trị kết thúc phiên",
        ["new-login"] = "Đăng nhập ở nơi khác",
        ["disabled"] = "Tài khoản bị khoá",
        ["password-change"] = "Đổi mật khẩu",
        ["password-reset"] = "Quản trị đặt lại mật khẩu",
        ["idle"] = "Không thao tác quá thời gian cho phép",
        ["self"] = "Người dùng kết thúc phiên",
        ["logout"] = "Đăng xuất",
        ["expired"] = "Hết thời hạn phiên",
        ["ip"] = "Truy cập từ IP ngoài dải cho phép",
        ["scrape"] = "Đọc dữ liệu bất thường (chống quét dữ liệu)",
    };

    public static readonly IReadOnlyDictionary<string, string> FailureLabels = new Dictionary<string, string>
    {
        ["unknown"] = "Tên đăng nhập không tồn tại",
        ["password"] = "Sai mật khẩu",
        ["locked"] = "Tài khoản đang bị khoá do đăng nhập sai",
        ["disabled"] = "Tài khoản đã ngừng hoạt động",
        ["mfa"] = "Sai mã xác thực 2 lớp",
        ["ip"] = "Địa chỉ IP ngoài dải cho phép",
        ["ldap_unlinked"] = "Đúng tài khoản công ty (LDAP) nhưng chưa có tài khoản ERP",
        ["ldap_disabled"] = "Tài khoản bị vô hiệu trên thư mục công ty (LDAP)",
        ["ldap_down"] = "Máy chủ LDAP không phản hồi",
        ["sso_unlinked"] = "Đăng nhập SSO đúng nhưng không khớp tài khoản ERP",
        ["sso_error"] = "Đăng nhập SSO không thành công",
        ["sso_only"] = "Tài khoản bắt buộc đăng nhập SSO nhưng dùng mật khẩu",
        ["passkey"] = "Đăng nhập bằng passkey không thành công",
    };

    /// <summary>
    /// Phiên còn dùng được không. Thứ tự: đăng xuất, bị thu hồi (lý do đã ghi), tài khoản ngừng hoạt động, hết thời hạn, không thao tác quá <c>IdleMinutes</c>.
    /// Trả lý do khi không dùng được (khoá của <see cref="ReasonLabels"/>).
    /// </summary>
    public static string? EndReason(LoginSessionState s, LoginPolicy p, DateTime now)
    {
        if (s.LogoutAt is not null) return "logout";
        if (s.RevokedAt is not null) return s.RevokedReason ?? "admin";
        if (!s.UserActive) return "disabled";
        if (now >= s.ExpiresAt) return "expired";
        if (p.IdleMinutes > 0 && now - s.LastSeenAt > TimeSpan.FromMinutes(p.IdleMinutes)) return "idle";
        return null;
    }

    /// <summary>Thông báo cho người dùng khi phiên không còn dùng được (máy chủ trả 401 kèm thông báo này).</summary>
    public static string EndMessage(string reason, int idleMinutes) => reason switch
    {
        "admin" => "Phiên đăng nhập đã bị quản trị kết thúc. Vui lòng đăng nhập lại.",
        "new-login" => "Tài khoản vừa đăng nhập ở nơi khác nên phiên này đã kết thúc. Vui lòng đăng nhập lại.",
        "disabled" => "Tài khoản đã bị khoá.",
        "password-change" or "password-reset" => "Mật khẩu tài khoản đã được đổi. Vui lòng đăng nhập lại.",
        "idle" => $"Phiên đăng nhập đã kết thúc do không thao tác quá {idleMinutes} phút. Vui lòng đăng nhập lại.",
        "self" => "Phiên đăng nhập đã được kết thúc từ một phiên khác của bạn. Vui lòng đăng nhập lại.",
        "ip" => "Phiên đăng nhập đã kết thúc do truy cập từ địa chỉ IP ngoài dải được phép dùng phần mềm. Liên hệ quản trị.",
        "scrape" => "Phiên đăng nhập đã kết thúc do đọc dữ liệu với khối lượng / tốc độ bất thường (chống quét dữ liệu). Quản trị đã được báo; liên hệ quản trị nếu đây là công việc thật.",
        _ => "Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.",
    };

    /// <summary>Tài khoản đang bị khoá do đăng nhập sai: có thời điểm khoá và (khoá đến khi mở tay hoặc chưa tới hạn mở).</summary>
    public static bool IsLocked(DateTime? lockedAt, DateTime? lockedUntil, DateTime now)
        => lockedAt is not null && (lockedUntil is null || lockedUntil > now);

    /// <summary>Sau một lần sai mật khẩu: số lần sai liên tiếp mới, và thời điểm khoá / khoá đến (null cả hai khi chưa tới ngưỡng).</summary>
    public static (int Count, DateTime? LockedAt, DateTime? LockedUntil, bool Locked) AfterFailure(int previousCount, LoginPolicy p, DateTime now)
    {
        var count = previousCount + 1;
        if (count < p.MaxFailed) return (count, null, null, false);
        return (count, now, p.LockMinutes == 0 ? null : now.AddMinutes(p.LockMinutes), true);
    }

    /// <summary>Thông báo khi tài khoản đang khoá.</summary>
    public static string LockedMessage(DateTime? lockedUntil) => lockedUntil is DateTime u
        ? $"Tài khoản tạm khoá do đăng nhập sai nhiều lần — thử lại sau {u:HH':'mm dd'/'MM'/'yyyy} hoặc liên hệ quản trị để mở khoá."
        : "Tài khoản bị khoá do đăng nhập sai nhiều lần — liên hệ quản trị để mở khoá.";

    public static List<string> ValidatePolicy(LoginPolicy p)
    {
        var errs = new List<string>();
        if (p.SessionHours is < 1 or > 720) errs.Add("Thời hạn phiên từ 1 đến 720 giờ.");
        if (p.IdleMinutes is < 0 or > 1440) errs.Add("Thời gian không thao tác từ 0 (không giới hạn) đến 1440 phút.");
        if (p.IdleMinutes > 0 && p.IdleMinutes < 5) errs.Add("Thời gian không thao tác tối thiểu 5 phút (hoặc 0 = không giới hạn).");
        if (p.IdleMinutes > 0 && p.IdleMinutes > p.SessionHours * 60) errs.Add("Thời gian không thao tác không lớn hơn thời hạn phiên.");
        if (p.MaxFailed is < 3 or > 20) errs.Add("Số lần đăng nhập sai liên tiếp trước khi khoá từ 3 đến 20.");
        if (p.LockMinutes is < 0 or > 10080) errs.Add("Thời gian khoá từ 0 (đến khi quản trị mở khoá) đến 10080 phút (7 ngày).");
        if (p.HistoryDays is < 30 or > 3650) errs.Add("Thời gian giữ lịch sử từ 30 đến 3650 ngày.");
        if (p.NewDeviceAlert && p.DeviceAlertCompanyId is null) errs.Add("Báo đăng nhập từ thiết bị mới: chọn cấu hình thư của đơn vị dùng để gửi.");
        return errs;
    }
}

/// <summary>Nhận biết thiết bị đăng nhập (212). Trình duyệt gửi mã thiết bị ngẫu nhiên (X-Erp-Device, lưu ở trình duyệt);
/// máy chủ chỉ lưu bản băm. Không có mã (gọi API trực tiếp) → băm chuỗi trình duyệt.</summary>
public static class DeviceRules
{
    public const string Header = "X-Erp-Device";

    public static string Hash(string? deviceId, string? userAgent)
    {
        var id = deviceId?.Trim();
        var src = id is { Length: >= 16 and <= 128 } ? "d:" + id : "ua:" + (userAgent ?? "");
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(src))).ToLowerInvariant();
    }

    /// <summary>Báo khi thiết bị chưa biết và tài khoản đã có thiết bị khác (lần đầu dùng hệ thống không báo).</summary>
    public static bool ShouldAlert(bool enabled, bool known, int knownCount) => enabled && !known && knownCount > 0;

    /// <summary>Tên trình duyệt / hệ điều hành gọn từ User-Agent để ghi trong thư.</summary>
    public static string Describe(string? ua)
    {
        if (string.IsNullOrWhiteSpace(ua)) return "không rõ";
        string browser = ua.Contains("Edg/") ? "Edge" : ua.Contains("OPR/") ? "Opera" : ua.Contains("Firefox/") ? "Firefox"
            : ua.Contains("Chrome/") ? "Chrome" : ua.Contains("Safari/") ? "Safari" : "trình duyệt khác";
        string os = ua.Contains("Windows") ? "Windows" : ua.Contains("Android") ? "Android" : ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS"
            : ua.Contains("Mac OS") ? "macOS" : ua.Contains("Linux") ? "Linux" : "hệ điều hành khác";
        return $"{browser} trên {os}";
    }

    public static readonly IReadOnlyDictionary<string, string> MethodLabels = new Dictionary<string, string>
    {
        ["password"] = "mật khẩu", ["trusted-device"] = "mật khẩu (thiết bị tin cậy)", ["ldap"] = "thư mục công ty", ["sso"] = "đăng nhập một lần (SSO)", ["passkey"] = "passkey",
    };

    public static string MethodLabel(string method)
        => MethodLabels.TryGetValue(method, out var l) ? l
            : method.StartsWith("ldap") ? "thư mục công ty" + (method.Contains("-mfa-") ? " + xác thực 2 lớp" : " (thiết bị tin cậy)")
            : method.StartsWith("passkey") ? "passkey" + (method.Contains("-mfa-") ? " + xác thực 2 lớp" : " (thiết bị tin cậy)")
            : method.StartsWith("mfa") ? "mật khẩu + xác thực 2 lớp" : method;
}

/// <summary>SSO bắt buộc (214): tài khoản đã gắn với nhà cung cấp SSO đang bật thì không đăng nhập bằng mật khẩu ERP / LDAP.</summary>
public static class SsoOnlyRules
{
    /// <summary>Chặn khi bật chính sách, tài khoản có liên kết với nhà cung cấp đang bật; quản trị hệ thống chỉ bị chặn khi chọn áp cả cho quản trị.</summary>
    public static bool Blocks(bool ssoOnly, bool includeAdmins, bool isAdmin, bool hasEnabledLink)
        => ssoOnly && hasEnabledLink && (!isAdmin || includeAdmins);

    public static string Message(IEnumerable<string> providers)
        => $"Tài khoản này đăng nhập bằng SSO — bấm nút \"{string.Join("\" / \"", providers)}\" trên trang đăng nhập.";
}
