using System.Net.Security;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>LDAP StartTLS + CA nội bộ + nhóm thư mục → vai trò (215).</summary>
public class LdapGroupTlsTests
{
    [Fact]
    public void NormalizeDn_ignores_case_and_spaces_but_keeps_escaped_commas()
    {
        Assert.Equal("cn=kế toán,ou=groups,dc=lotus,dc=test", LdapRules.NormalizeDn(" CN=Kế Toán, OU = Groups,DC=lotus, dc=test "));
        Assert.Equal(LdapRules.NormalizeDn(@"CN=Nguyen\, Van A,OU=Staff"), LdapRules.NormalizeDn(@"cn=nguyen\, van a, ou=staff"));
        Assert.NotEqual(LdapRules.NormalizeDn(@"CN=A\,B,OU=X"), LdapRules.NormalizeDn("CN=A,B,OU=X"));
    }

    [Fact]
    public void PickRole_by_priority_then_id()
    {
        var maps = new[]
        {
            new LdapGroupRole(1, "CN=Ke toan,OU=Groups,DC=x", 10, 10),
            new LdapGroupRole(2, "CN=Ban giam doc,OU=Groups,DC=x", 20, 1),
            new LdapGroupRole(3, "CN=Kho,OU=Groups,DC=x", 30, 1),
        };
        Assert.Equal(10, LdapRules.PickRole(["cn=ke toan, ou=groups, dc=x"], maps));
        Assert.Equal(20, LdapRules.PickRole(["CN=Ke toan,OU=Groups,DC=x", "CN=Ban giam doc,OU=Groups,DC=x"], maps));
        Assert.Equal(20, LdapRules.PickRole(["CN=Kho,OU=Groups,DC=x", "CN=Ban giam doc,OU=Groups,DC=x"], maps));   // cùng thứ tự → id nhỏ
        Assert.Null(LdapRules.PickRole(["CN=Khac,DC=x"], maps));
        Assert.Null(LdapRules.PickRole([], maps));
    }

    [Fact]
    public void Validate_tls_ca_and_group_inputs()
    {
        var s = new LdapSettings { Enabled = true, Host = "dc1", BaseDn = "dc=x", UseSsl = true, StartTls = true };
        Assert.Contains(LdapRules.Validate(s), e => e.Contains("StartTLS"));
        s.UseSsl = false;
        Assert.Empty(LdapRules.Validate(s));
        s.CaCertPem = "khong phai pem";
        Assert.Contains(LdapRules.Validate(s), e => e.Contains("PEM"));
        s.CaCertPem = null;
        s.GroupAttr = "bad attr";
        Assert.Contains(LdapRules.Validate(s), e => e.Contains("Thuộc tính nhóm"));
        Assert.NotNull(LdapRules.ValidateGroupRole("Ke toan", 0, null));
        Assert.NotNull(LdapRules.ValidateGroupRole("CN=A", 1001, null));
        Assert.Null(LdapRules.ValidateGroupRole("CN=A,DC=x", 5, "ghi chú"));
    }

    [Fact]
    public void Server_cert_policy()
    {
        Assert.True(LdapRules.ValidateServerCert(null, null, SslPolicyErrors.None));
        Assert.False(LdapRules.ValidateServerCert(null, null, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.False(LdapRules.ValidateServerCert("-----BEGIN CERTIFICATE-----", null, SslPolicyErrors.RemoteCertificateNameMismatch));
        Assert.False(LdapRules.ValidateServerCert(null, null, SslPolicyErrors.RemoteCertificateNotAvailable));
    }
}
