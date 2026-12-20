using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Thông báo đẩy app điện thoại (320): đọc khoá Firebase, ký JWT, thân tin gửi, nhận biết mã máy đã chết; tìm kiếm của tra cứu nhanh.</summary>
public class PushTests
{
    private static (string Json, RSA Rsa) Key()
    {
        var rsa = RSA.Create(2048);
        var pem = rsa.ExportPkcs8PrivateKeyPem();
        var json = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["type"] = "service_account", ["project_id"] = "erp-test", ["client_email"] = "push@erp-test.iam.gserviceaccount.com",
            ["private_key"] = pem, ["token_uri"] = "http://localhost:9/token",
        });
        return (json, rsa);
    }

    [Fact]
    public void Parse_service_account()
    {
        var (json, _) = Key();
        var sa = PushRules.ParseServiceAccount(json);
        Assert.Equal("erp-test", sa.ProjectId);
        Assert.Equal("http://localhost:9/token", sa.TokenUri);
        Assert.Throws<FormatException>(() => PushRules.ParseServiceAccount("""{"type":"authorized_user","project_id":"x"}"""));
        Assert.Throws<FormatException>(() => PushRules.ParseServiceAccount("""{"type":"service_account","project_id":"x"}"""));
    }

    [Fact]
    public void Assertion_is_signed_rs256_with_messaging_scope()
    {
        var (json, rsa) = Key();
        var sa = PushRules.ParseServiceAccount(json);
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var jwt = PushRules.Assertion(sa, now);
        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        static byte[] D(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
        Assert.True(rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), D(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var claims = JsonDocument.Parse(D(parts[1])).RootElement;
        Assert.Equal(PushRules.Scope, claims.GetProperty("scope").GetString());
        Assert.Equal(sa.TokenUri, claims.GetProperty("aud").GetString());
        Assert.Equal(1_800_003_600, claims.GetProperty("exp").GetInt64());
    }

    [Fact]
    public void Message_carries_company_and_route_data()
    {
        var m = new PushMessage(7, [1], "PC0001 chờ bạn duyệt", new string('x', 600), new Dictionary<string, string> { ["type"] = "approval", ["request_id"] = "42" });
        var o = JsonDocument.Parse(PushRules.MessageJson("tok", m)).RootElement.GetProperty("message");
        Assert.Equal("tok", o.GetProperty("token").GetString());
        Assert.Equal("7", o.GetProperty("data").GetProperty("company_id").GetString());
        Assert.Equal("42", o.GetProperty("data").GetProperty("request_id").GetString());
        Assert.Equal(400, o.GetProperty("notification").GetProperty("body").GetString()!.Length);
        Assert.Equal(PushRules.AndroidChannel, o.GetProperty("android").GetProperty("notification").GetProperty("channel_id").GetString());
    }

    [Theory]
    [InlineData(404, """{"error":{"status":"NOT_FOUND"}}""", true)]
    [InlineData(400, """{"error":{"details":[{"errorCode":"UNREGISTERED"}]}}""", true)]
    [InlineData(400, """{"error":{"message":"The registration token is not a valid FCM registration token","status":"INVALID_ARGUMENT"}}""", true)]
    [InlineData(400, """{"error":{"message":"Invalid JSON payload","status":"INVALID_ARGUMENT"}}""", false)]
    [InlineData(500, "", false)]
    [InlineData(429, """{"error":{"status":"RESOURCE_EXHAUSTED"}}""", false)]
    public void Token_gone(int status, string body, bool gone) => Assert.Equal(gone, PushRules.TokenGone(status, body));

    [Theory]
    [InlineData(null, null)]
    [InlineData(" a ", null)]
    [InlineData("ab", "%ab%")]
    [InlineData("10%_x\\", "%10\\%\\_x\\\\%")]
    public void Lookup_like(string? q, string? like) => Assert.Equal(like, MobileEndpoints.Like(q));
}
