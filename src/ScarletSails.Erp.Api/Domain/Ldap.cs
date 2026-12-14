using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cấu hình đăng nhập LDAP / Active Directory (189) — một dòng cho cả hệ thống.</summary>
public sealed class LdapSettings
{
    public bool Enabled { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; } = 389;
    public bool UseSsl { get; set; }
    public string? BindDn { get; set; }
    public string? BindPasswordEnc { get; set; }
    public string? BaseDn { get; set; }
    public string? UserFilter { get; set; }
    public string? UsernameAttr { get; set; }
    public string? EmailAttr { get; set; }
    public string MatchBy { get; set; } = "username";
    public bool AllowLocalFallback { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? LastSyncAt { get; set; }
    public bool StartTls { get; set; }
    public string? CaCertPem { get; set; }
    public string? GroupAttr { get; set; }
    public bool SyncRole { get; set; }

    public const string Columns = """
        enabled as "Enabled", host as "Host", port as "Port", use_ssl as "UseSsl", bind_dn as "BindDn", bind_password_enc as "BindPasswordEnc",
        base_dn as "BaseDn", user_filter as "UserFilter", username_attr as "UsernameAttr", email_attr as "EmailAttr", match_by as "MatchBy",
        allow_local_fallback as "AllowLocalFallback", updated_at as "UpdatedAt", last_sync_at as "LastSyncAt",
        start_tls as "StartTls", ca_cert_pem as "CaCertPem", group_attr as "GroupAttr", sync_role as "SyncRole"
        """;

    public string Filter => string.IsNullOrWhiteSpace(UserFilter) ? LdapRules.DefaultFilter : UserFilter!;
    public string UAttr => string.IsNullOrWhiteSpace(UsernameAttr) ? "sAMAccountName" : UsernameAttr!;
    public string EAttr => string.IsNullOrWhiteSpace(EmailAttr) ? "mail" : EmailAttr!;
    public string GAttr => string.IsNullOrWhiteSpace(GroupAttr) ? "memberOf" : GroupAttr!;
    public bool Ready => Enabled && !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(BaseDn);
}

/// <summary>Người trên thư mục. <c>Disabled</c>: Active Directory userAccountControl có bit ACCOUNTDISABLE (2).</summary>
public sealed record DirUser(string Dn, string? Username, string? Email, string? Name, bool Disabled)
{
    /// <summary>Nhóm trực tiếp (thuộc tính nhóm, mặc định memberOf) — 215.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];
}

/// <summary>Ánh xạ nhóm thư mục → vai trò ERP (215).</summary>
public sealed record LdapGroupRole(int Id, string GroupDn, int RoleId, int Priority);

public static partial class LdapRules
{
    public const string DefaultFilter = "(&(objectClass=user)(sAMAccountName={0}))";
    public static readonly string[] MatchModes = ["username", "email"];
    public static readonly IReadOnlyDictionary<string, string> MatchLabels = new Dictionary<string, string>
    {
        ["username"] = "Tên đăng nhập ERP = tên đăng nhập trên thư mục",
        ["email"] = "Email tài khoản ERP = email trên thư mục",
    };

    /// <summary>Thoát giá trị đưa vào bộ lọc LDAP (RFC 4515) — chống chèn bộ lọc qua tên đăng nhập.</summary>
    public static string EscapeFilter(string v)
    {
        var sb = new StringBuilder(v.Length);
        foreach (var ch in v)
            sb.Append(ch switch { '\\' => "\\5c", '*' => "\\2a", '(' => "\\28", ')' => "\\29", '\0' => "\\00", _ => ch.ToString() });
        return sb.ToString();
    }

    public static string UserFilter(LdapSettings s, string username) => s.Filter.Replace("{0}", EscapeFilter(username.Trim()));

    /// <summary>Tài khoản AD bị vô hiệu: userAccountControl có bit 2.</summary>
    public static bool IsDisabled(string? userAccountControl) => int.TryParse(userAccountControl, out var f) && (f & 2) != 0;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9-]{0,79}$")]
    private static partial Regex AttrRe();

    [GeneratedRegex(@"^[A-Za-z0-9.\-\[\]:]+$")]
    private static partial Regex HostRe();

    public static List<string> Validate(LdapSettings s)
    {
        var e = new List<string>();
        if (s.Enabled && (string.IsNullOrWhiteSpace(s.Host) || string.IsNullOrWhiteSpace(s.BaseDn))) e.Add("Bật LDAP cần máy chủ và Base DN.");
        if (!string.IsNullOrWhiteSpace(s.Host) && !HostRe().IsMatch(s.Host)) e.Add("Máy chủ chỉ ghi tên hoặc địa chỉ (không ghi ldap://, không ghi cổng).");
        if (s.Port is < 1 or > 65535) e.Add("Cổng phải từ 1 đến 65535.");
        if (!MatchModes.Contains(s.MatchBy)) e.Add("Cách khớp tài khoản không hợp lệ.");
        var f = s.UserFilter?.Trim();
        if (!string.IsNullOrEmpty(f) && (!f.Contains("{0}") || !f.StartsWith('(') || !f.EndsWith(')') || f.Count(c => c == '(') != f.Count(c => c == ')')))
            e.Add("Bộ lọc phải dạng (…), ngoặc cân và chứa {0} ở chỗ tên đăng nhập.");
        if (s.UseSsl && s.StartTls) e.Add("Chọn một trong LDAPS (SSL) hoặc StartTLS.");
        if (!string.IsNullOrWhiteSpace(s.CaCertPem) && ParseCa(s.CaCertPem, out var caErr) is null) e.Add(caErr!);
        foreach (var (name, v) in new[] { ("Thuộc tính tên đăng nhập", s.UsernameAttr), ("Thuộc tính email", s.EmailAttr), ("Thuộc tính nhóm", s.GroupAttr) })
            if (!string.IsNullOrWhiteSpace(v) && !AttrRe().IsMatch(v.Trim())) e.Add($"{name} không hợp lệ.");
        foreach (var (name, v, max) in new[] { ("Bind DN", s.BindDn, 500), ("Base DN", s.BaseDn, 500), ("Bộ lọc", s.UserFilter, 500), ("Máy chủ", s.Host, 255) })
            if ((v?.Length ?? 0) > max) e.Add($"{name} tối đa {max} ký tự.");
        return e;
    }

    public const int MaxCaPem = 20000;

    /// <summary>Đọc chứng chỉ CA dạng PEM (một hoặc nhiều). Lỗi → null + câu báo.</summary>
    public static X509Certificate2Collection? ParseCa(string pem, out string? error)
    {
        error = null;
        if (pem.Length > MaxCaPem) { error = $"Chứng chỉ CA tối đa {MaxCaPem} ký tự."; return null; }
        var c = new X509Certificate2Collection();
        try { c.ImportFromPem(pem); }
        catch (System.Security.Cryptography.CryptographicException) { c.Clear(); }
        if (c.Count == 0) { error = "Chứng chỉ CA phải dạng PEM (-----BEGIN CERTIFICATE----- …)."; return null; }
        return c;
    }

    /// <summary>
    /// Kiểm chứng chỉ máy chủ thư mục: hợp lệ theo kho hệ thống → được; lỗi chỉ ở chuỗi CA và có CA nội bộ → dựng chuỗi với CA đó làm gốc tin cậy.
    /// Sai tên máy chủ / không có chứng chỉ → luôn từ chối. Không kiểm thu hồi với CA nội bộ (CRL nội bộ thường không truy cập được từ máy chủ ứng dụng).
    /// </summary>
    public static bool ValidateServerCert(string? caPem, X509Certificate? cert, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (cert is null || string.IsNullOrWhiteSpace(caPem) || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != 0) return false;
        var cas = ParseCa(caPem, out _);
        if (cas is null) return false;
        using var leaf = new X509Certificate2(cert);
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(cas);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(leaf);
    }

    /// <summary>DN so không phân biệt hoa thường, bỏ khoảng trắng quanh dấu phẩy / dấu bằng ("CN=Kế toán, OU=Nhóm" = "cn=kế toán,ou=nhóm").</summary>
    public static string NormalizeDn(string dn)
        => string.Join(",", DnSplit().Split(dn.Trim()).Select(r => string.Join("=", r.Split('=', 2).Select(x => x.Trim())))).ToLowerInvariant();

    [GeneratedRegex(@"(?<!\\),")]
    private static partial Regex DnSplit();

    /// <summary>Vai trò theo nhóm: ánh xạ khớp có thứ tự nhỏ nhất (rồi id nhỏ nhất); không khớp → null (giữ vai trò hiện có).</summary>
    public static int? PickRole(IEnumerable<string> groups, IEnumerable<LdapGroupRole> maps)
    {
        var set = groups.Select(NormalizeDn).ToHashSet();
        return maps.Where(m => set.Contains(NormalizeDn(m.GroupDn))).OrderBy(m => m.Priority).ThenBy(m => m.Id).Select(m => (int?)m.RoleId).FirstOrDefault();
    }

    public static string? ValidateGroupRole(string? groupDn, int priority, string? note)
    {
        var dn = groupDn?.Trim() ?? "";
        if (dn.Length == 0 || !dn.Contains('=')) return "Nhập DN của nhóm (vd CN=Ke toan,OU=Groups,DC=congty,DC=local).";
        if (dn.Length > 500) return "DN nhóm tối đa 500 ký tự.";
        if (priority is < 0 or > 1000) return "Thứ tự từ 0 đến 1000.";
        if (note?.Length > 200) return "Ghi chú tối đa 200 ký tự.";
        return null;
    }
}
