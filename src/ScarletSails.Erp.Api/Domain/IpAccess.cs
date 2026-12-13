using System.Net;
using System.Net.Sockets;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng trong danh sách IP được phép: dải + ghi chú (vd "Văn phòng Hà Nội", "VPN").</summary>
public sealed class IpRangeEntry
{
    public string Range { get; set; } = "";
    public string? Note { get; set; }
}

/// <summary>
/// Dải IP: một địa chỉ (IPv4 / IPv6), CIDR (203.0.113.0/24, 2001:db8::/32) hoặc khoảng IPv4 "đầu-cuối" (192.168.1.10-192.168.1.50).
/// Địa chỉ IPv4 dạng ánh xạ IPv6 (::ffff:1.2.3.4) được so như IPv4.
/// </summary>
public sealed class IpRule
{
    private readonly IPNetwork? _net;
    private readonly uint _from, _to;
    public string Text { get; }

    private IpRule(string text, IPNetwork? net, uint from = 0, uint to = 0) { Text = text; _net = net; _from = from; _to = to; }

    public static IPAddress Normalize(IPAddress ip) => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;

    public static bool TryParse(string? s, out IpRule rule, out string? error)
    {
        rule = null!;
        error = null;
        var t = (s ?? "").Trim();
        if (t.Length == 0) { error = "Dải IP trống."; return false; }
        var dash = t.IndexOf('-');
        if (dash > 0)
        {
            if (!IPAddress.TryParse(t[..dash].Trim(), out var a) || !IPAddress.TryParse(t[(dash + 1)..].Trim(), out var b)
                || a.AddressFamily != AddressFamily.InterNetwork || b.AddressFamily != AddressFamily.InterNetwork
                || t[..dash].Count(c => c == '.') != 3 || t[(dash + 1)..].Count(c => c == '.') != 3)
            { error = $"\"{t}\": khoảng đầu-cuối chỉ dùng cho IPv4 (vd 192.168.1.10-192.168.1.50)."; return false; }
            var (x, y) = (ToUint(a), ToUint(b));
            if (x > y) { error = $"\"{t}\": địa chỉ đầu lớn hơn địa chỉ cuối."; return false; }
            rule = new IpRule($"{a}-{b}", null, x, y);
            return true;
        }
        if (t.Contains('/'))
        {
            if (!IPNetwork.TryParse(t, out var net) || !IPAddress.TryParse(t[..t.IndexOf('/')], out var baseIp) || !net.BaseAddress.Equals(baseIp)
                || (baseIp.AddressFamily == AddressFamily.InterNetwork && t[..t.IndexOf('/')].Count(c => c == '.') != 3))
            { error = $"\"{t}\": CIDR không hợp lệ (phần địa chỉ phải là đầu dải, vd 203.0.113.0/24)."; return false; }
            rule = new IpRule(net.ToString(), net);
            return true;
        }
        if (!IPAddress.TryParse(t, out var ip) || (ip.AddressFamily == AddressFamily.InterNetwork && t.Count(c => c == '.') != 3))
        { error = $"\"{t}\": không phải địa chỉ IP."; return false; }
        ip = Normalize(ip);
        rule = new IpRule(ip.ToString(), new IPNetwork(ip, ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128));
        return true;
    }

    public bool Contains(IPAddress ip)
    {
        ip = Normalize(ip);
        if (_net is { } n) return n.Contains(ip);
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var v = ToUint(ip);
        return v >= _from && v <= _to;
    }

    private static uint ToUint(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }
}

public sealed record IpAccessPolicy(bool Enabled, IReadOnlyList<IpRangeEntry> Ranges, bool AdminsExempt)
{
    public static readonly IpAccessPolicy Default = new(false, [], false);
}

/// <summary>Theo vai trò: miễn giới hạn, hoặc thêm dải riêng (dùng được dải chung + dải của vai trò).</summary>
public sealed record IpRoleRule(int RoleId, bool Exempt, IReadOnlyList<IpRangeEntry> Ranges);

public static class IpAccessRules
{
    public const int MaxRanges = 200;
    public const int MaxNote = 100;

    /// <summary>Kiểm danh sách dải: hợp lệ, ghi chú ≤ 100 ký tự, ≤ 200 dòng; trả bản đã chuẩn hoá (bỏ trùng, viết lại dải theo dạng chuẩn).</summary>
    public static (List<IpRangeEntry> Ranges, List<string> Errors) Clean(IEnumerable<IpRangeEntry>? input, string where)
    {
        var errs = new List<string>();
        var outList = new List<IpRangeEntry>();
        foreach (var e in input ?? [])
        {
            if (string.IsNullOrWhiteSpace(e.Range) && string.IsNullOrWhiteSpace(e.Note)) continue;
            if (!IpRule.TryParse(e.Range, out var r, out var err)) { errs.Add($"{where}: {err}"); continue; }
            var note = string.IsNullOrWhiteSpace(e.Note) ? null : e.Note.Trim();
            if (note is { Length: > MaxNote }) errs.Add($"{where}: ghi chú của \"{r.Text}\" tối đa {MaxNote} ký tự.");
            if (outList.Any(x => x.Range == r.Text)) continue;
            outList.Add(new IpRangeEntry { Range = r.Text, Note = note });
        }
        if (outList.Count > MaxRanges) errs.Add($"{where}: tối đa {MaxRanges} dải IP.");
        return (outList, errs);
    }

    /// <summary>
    /// Được dùng phần mềm từ địa chỉ này không. Tắt → được. Quản trị khi chính sách miễn quản trị → được. Vai trò miễn → được.
    /// Không biết địa chỉ → không được. Còn lại: thuộc dải chung hoặc dải riêng của vai trò.
    /// </summary>
    public static bool Allowed(IpAccessPolicy p, IpRoleRule? role, bool isAdmin, IPAddress? ip)
    {
        if (!p.Enabled) return true;
        if (isAdmin && p.AdminsExempt) return true;
        if (role?.Exempt == true) return true;
        if (ip is null) return false;
        return Matches(p.Ranges, ip) || (role is not null && Matches(role.Ranges, ip));
    }

    public static bool Matches(IEnumerable<IpRangeEntry> ranges, IPAddress ip)
        => ranges.Any(e => IpRule.TryParse(e.Range, out var r, out _) && r.Contains(ip));

    public const string BlockedLogin = "Không được đăng nhập từ địa chỉ IP {0}: chỉ dùng được phần mềm từ mạng được phép (văn phòng / VPN). Liên hệ quản trị.";
    public const string EndedSession = "Phiên đăng nhập đã kết thúc: máy đang truy cập từ địa chỉ IP {0}, ngoài dải được phép dùng phần mềm. Liên hệ quản trị.";
}
