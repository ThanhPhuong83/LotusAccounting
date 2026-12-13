using System.Net;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Giới hạn IP (188): đọc dải (IP, CIDR, khoảng IPv4), so địa chỉ, quy tắc chung / quản trị / vai trò.</summary>
public class IpAccessTests
{
    private static IpRule R(string s) => IpRule.TryParse(s, out var r, out var e) ? r : throw new Exception(e);
    private static IPAddress A(string s) => IPAddress.Parse(s);

    [Theory]
    [InlineData("203.0.113.0/24", "203.0.113.77", true)]
    [InlineData("203.0.113.0/24", "203.0.114.1", false)]
    [InlineData("10.0.0.5", "10.0.0.5", true)]
    [InlineData("10.0.0.5", "10.0.0.6", false)]
    [InlineData("192.168.1.10-192.168.1.50", "192.168.1.50", true)]
    [InlineData("192.168.1.10-192.168.1.50", "192.168.1.9", false)]
    [InlineData("2001:db8::/32", "2001:db8:1::5", true)]
    [InlineData("2001:db8::/32", "2001:db9::1", false)]
    [InlineData("203.0.113.0/24", "::ffff:203.0.113.9", true)]   // IPv4 ánh xạ IPv6 (Kestrel nghe dual-stack)
    [InlineData("192.168.1.10-192.168.1.50", "::1", false)]
    public void Matches(string range, string ip, bool expected) => Assert.Equal(expected, R(range).Contains(A(ip)));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("10.1")]               // dạng rút gọn IPv4 — dễ nhầm, không nhận
    [InlineData("300.1.1.1")]
    [InlineData("10.0.0.5/24")]        // CIDR phải là đầu dải
    [InlineData("10.0.0.0/33")]
    [InlineData("10.0.0.9-10.0.0.1")]  // đầu > cuối
    [InlineData("::1-::5")]            // khoảng chỉ cho IPv4
    public void Rejects(string s) => Assert.False(IpRule.TryParse(s, out _, out _));

    [Fact]
    public void Clean_normalizes_dedups_and_reports()
    {
        var (list, errs) = IpAccessRules.Clean(
        [
            new() { Range = " 203.0.113.0/24 ", Note = " Văn phòng HN " },
            new() { Range = "203.0.113.0/24" },
            new() { Range = "", Note = "" },
            new() { Range = "x", Note = "VPN" },
            new() { Range = "10.0.0.1", Note = new string('a', 101) },
        ], "Dải chung");
        Assert.Equal(["203.0.113.0/24", "10.0.0.1"], list.Select(x => x.Range));
        Assert.Equal("Văn phòng HN", list[0].Note);
        Assert.Equal(2, errs.Count);
        Assert.All(errs, e => Assert.StartsWith("Dải chung:", e));
    }

    [Fact]
    public void Too_many_ranges()
    {
        var many = Enumerable.Range(0, 201).Select(i => new IpRangeEntry { Range = $"10.0.{i / 256}.{i % 256}" });
        Assert.Contains(IpAccessRules.Clean(many, "Dải chung").Errors, e => e.Contains("tối đa 200"));
    }

    private static readonly IpAccessPolicy On = new(true, [new() { Range = "203.0.113.0/24" }], false);

    [Fact]
    public void Rules()
    {
        var office = A("203.0.113.5");
        var home = A("198.51.100.7");
        Assert.True(IpAccessRules.Allowed(On with { Enabled = false }, null, false, home));          // tắt
        Assert.True(IpAccessRules.Allowed(On, null, false, office));
        Assert.False(IpAccessRules.Allowed(On, null, false, home));
        Assert.False(IpAccessRules.Allowed(On, null, true, home));                                 // quản trị cũng bị giới hạn…
        Assert.True(IpAccessRules.Allowed(On with { AdminsExempt = true }, null, true, home));      // …trừ khi chính sách miễn quản trị
        Assert.False(IpAccessRules.Allowed(On with { AdminsExempt = true }, null, false, home));
        Assert.True(IpAccessRules.Allowed(On, new IpRoleRule(1, true, []), false, home));           // vai trò miễn
        var extra = new IpRoleRule(2, false, [new() { Range = "198.51.100.0/24" }]);
        Assert.True(IpAccessRules.Allowed(On, extra, false, home));                                 // dải riêng của vai trò
        Assert.True(IpAccessRules.Allowed(On, extra, false, office));                               // dải chung vẫn dùng được
        Assert.False(IpAccessRules.Allowed(On, extra, false, A("192.0.2.1")));
        Assert.False(IpAccessRules.Allowed(On, null, false, null));                                 // không biết địa chỉ
    }
}
