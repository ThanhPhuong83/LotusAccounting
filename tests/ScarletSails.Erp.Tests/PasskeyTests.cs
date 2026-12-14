using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Passkey / WebAuthn (216): CBOR, authenticatorData, khoá COSE, kiểm đăng ký / đăng nhập, cấu hình.</summary>
public class PasskeyTests
{
    private const string Rp = "erp.congty.vn";
    private const string Origin = "https://erp.congty.vn";
    private static readonly PasskeySettings S = new() { Enabled = true, RpId = Rp, Origins = [Origin] };

    // ---------- bộ ghi CBOR nhỏ (chỉ cho test) ----------
    private static void Head(List<byte> o, int major, ulong n)
    {
        if (n < 24) o.Add((byte)((major << 5) | (int)n));
        else if (n < 256) { o.Add((byte)((major << 5) | 24)); o.Add((byte)n); }
        else if (n < 65536) { o.Add((byte)((major << 5) | 25)); o.Add((byte)(n >> 8)); o.Add((byte)n); }
        else { o.Add((byte)((major << 5) | 26)); for (var i = 3; i >= 0; i--) o.Add((byte)(n >> (8 * i))); }
    }

    private static void W(List<byte> o, object? v)
    {
        switch (v)
        {
            case int i: W(o, (long)i); break;
            case long l when l >= 0: Head(o, 0, (ulong)l); break;
            case long l: Head(o, 1, (ulong)(-1 - l)); break;
            case byte[] b: Head(o, 2, (ulong)b.Length); o.AddRange(b); break;
            case string s: var u = Encoding.UTF8.GetBytes(s); Head(o, 3, (ulong)u.Length); o.AddRange(u); break;
            case IList<(object K, object? V)> m: Head(o, 5, (ulong)m.Count); foreach (var (k, x) in m) { W(o, k); W(o, x); } break;
            default: throw new NotSupportedException();
        }
    }

    private static byte[] Enc(object v) { var o = new List<byte>(); W(o, v); return o.ToArray(); }

    private static byte[] CoseEc(ECDsa k)
    {
        var p = k.ExportParameters(false);
        return Enc(new List<(object, object?)> { (1, 2), (3, -7), (-1, 1), (-2, p.Q.X!), (-3, p.Q.Y!) });
    }

    private static byte[] CoseRsa(RSA k)
    {
        var p = k.ExportParameters(false);
        return Enc(new List<(object, object?)> { (1, 3), (3, -257), (-1, p.Modulus!), (-2, p.Exponent!) });
    }

    private static byte[] AuthData(string rp, byte flags, uint count, byte[]? credId = null, byte[]? cose = null)
    {
        var o = new List<byte>(SHA256.HashData(Encoding.UTF8.GetBytes(rp)));
        o.Add(flags);
        var c = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(c, count); o.AddRange(c);
        if (credId is not null)
        {
            o.AddRange(new byte[16]);
            o.Add((byte)(credId.Length >> 8)); o.Add((byte)credId.Length);
            o.AddRange(credId);
            o.AddRange(cose!);
        }
        return o.ToArray();
    }

    private static byte[] ClientData(string type, byte[] ch, string origin = Origin, bool cross = false)
        => Encoding.UTF8.GetBytes($"{{\"type\":\"{type}\",\"challenge\":\"{PasskeyRules.B64Url(ch)}\",\"origin\":\"{origin}\"{(cross ? ",\"crossOrigin\":true" : "")}}}");

    private static byte[] Attestation(byte[] authData)
        => Enc(new List<(object, object?)> { ("fmt", "none"), ("attStmt", new List<(object, object?)>()), ("authData", authData) });

    private static byte[] Sign(ECDsa k, byte[] ad, byte[] cdj)
        => k.SignData([.. ad, .. SHA256.HashData(cdj)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    [Fact]
    public void Registration_and_assertion_es256_roundtrip()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var credId = RandomNumberGenerator.GetBytes(32);
        var ch = RandomNumberGenerator.GetBytes(32);
        var cose = CoseEc(key);
        var reg = PasskeyRules.VerifyRegistration(ClientData("webauthn.create", ch), Attestation(AuthData(Rp, 0x45 | 0x08, 0, credId, cose)), ch, S, out var err);
        Assert.Null(err);
        Assert.NotNull(reg);
        Assert.Equal(credId, reg!.CredentialId);
        Assert.Equal(-7, reg.Alg);
        Assert.True(reg.BackupEligible);

        var ch2 = RandomNumberGenerator.GetBytes(32);
        var cdj = ClientData("webauthn.get", ch2);
        var ad = AuthData(Rp, 0x05, 7);
        var res = PasskeyRules.VerifyAssertion(cdj, ad, Sign(key, ad, cdj), ch2, reg.CoseKey, S, out err);
        Assert.Null(err);
        Assert.Equal(7u, res!.SignCount);
    }

    [Fact]
    public void Assertion_rejects_tampering()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var cose = CoseEc(key);
        var ch = RandomNumberGenerator.GetBytes(32);
        var cdj = ClientData("webauthn.get", ch);
        var ad = AuthData(Rp, 0x05, 1);
        var sig = Sign(key, ad, cdj);

        string? Err(byte[] c, byte[] a, byte[] s, byte[] challenge, PasskeySettings? st = null)
        {
            PasskeyRules.VerifyAssertion(c, a, s, challenge, cose, st ?? S, out var e);
            return e;
        }
        Assert.Contains("Chữ ký", Err(cdj, ad, Sign(other, ad, cdj), ch));                          // khoá khác
        Assert.Contains("Thử thách", Err(cdj, ad, sig, RandomNumberGenerator.GetBytes(32)));          // thử thách khác
        var phish = ClientData("webauthn.get", ch, "https://erp-congty.vn");
        Assert.Contains("chưa được khai báo", Err(phish, ad, Sign(key, ad, phish), ch));               // trang giả mạo
        var create = ClientData("webauthn.create", ch);
        Assert.Contains("Loại", Err(create, ad, Sign(key, ad, create), ch));
        var cross = ClientData("webauthn.get", ch, Origin, cross: true);
        Assert.Contains("khung nhúng", Err(cross, ad, Sign(key, ad, cross), ch));
        var noUv = AuthData(Rp, 0x01, 1);
        Assert.Contains("xác minh người dùng", Err(cdj, noUv, Sign(key, noUv, cdj), ch));
        var otherRp = AuthData("congty.vn", 0x05, 1);
        Assert.Contains("RP ID", Err(cdj, otherRp, Sign(key, otherRp, cdj), ch));
        var flipped = (byte[])ad.Clone(); flipped[^1] ^= 1;                                         // sửa bộ đếm sau khi ký
        Assert.Contains("Chữ ký", Err(cdj, flipped, sig, ch));
        Assert.NotNull(Err(Encoding.UTF8.GetBytes("{}"), ad, sig, ch));
    }

    [Fact]
    public void Rsa_key_supported_and_short_rsa_rejected()
    {
        using var rsa = RSA.Create(2048);
        var cose = CoseRsa(rsa);
        Assert.Equal(-257, PasskeyRules.CoseAlg(cose, out _));
        var data = RandomNumberGenerator.GetBytes(50);
        Assert.True(PasskeyRules.VerifySignature(cose, data, rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));
        using var small = RSA.Create(1024);
        Assert.Null(PasskeyRules.CoseAlg(CoseRsa(small), out var err));
        Assert.Contains("2048", err);
        var ed = Enc(new List<(object, object?)> { (1, 1), (3, -8), (-1, 6), (-2, new byte[32]) });
        Assert.Null(PasskeyRules.CoseAlg(ed, out err));
        Assert.Contains("không hỗ trợ", err);
    }

    [Fact]
    public void Registration_requires_uv_and_credential()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ch = RandomNumberGenerator.GetBytes(32);
        var credId = RandomNumberGenerator.GetBytes(20);
        Assert.Null(PasskeyRules.VerifyRegistration(ClientData("webauthn.create", ch), Attestation(AuthData(Rp, 0x41, 0, credId, CoseEc(key))), ch, S, out var e1));
        Assert.Contains("xác minh người dùng", e1);
        Assert.Null(PasskeyRules.VerifyRegistration(ClientData("webauthn.create", ch), Attestation(AuthData(Rp, 0x05, 0)), ch, S, out var e2));
        Assert.Contains("không trả khoá", e2);
        Assert.Null(PasskeyRules.VerifyRegistration(ClientData("webauthn.create", ch), [0xa0], ch, S, out var e3));
        Assert.Contains("attestationObject", e3);
    }

    [Fact]
    public void Sign_count_rule()
    {
        Assert.True(PasskeyRules.SignCountOk(0, 0));
        Assert.True(PasskeyRules.SignCountOk(5, 6));
        Assert.True(PasskeyRules.SignCountOk(0, 1));
        Assert.False(PasskeyRules.SignCountOk(5, 5));
        Assert.False(PasskeyRules.SignCountOk(5, 3));
        Assert.False(PasskeyRules.SignCountOk(5, 0));
    }

    [Fact]
    public void Settings_validation()
    {
        Assert.Empty(PasskeyRules.Validate(S));
        Assert.Empty(PasskeyRules.Validate(new PasskeySettings { Enabled = true, RpId = "congty.vn", Origins = ["https://erp.congty.vn", "https://erp.congty.vn:8443"] }));
        Assert.Empty(PasskeyRules.Validate(new PasskeySettings { Enabled = true, RpId = "localhost", Origins = ["http://localhost:5180"] }));
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { Enabled = true, RpId = null, Origins = [Origin] }));
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { Enabled = true, RpId = Rp, Origins = [] }));
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { RpId = "https://erp.congty.vn" }));
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { RpId = "10.0.0.5" }));
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { RpId = Rp, Origins = ["http://erp.congty.vn"] }));      // http ngoài localhost
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { RpId = Rp, Origins = ["https://khac.vn"] }));            // khác tên miền
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { RpId = Rp, Origins = ["https://erp.congty.vn/app"] }));   // có đường dẫn
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { RpId = Rp, Origins = ["https://xerp.congty.vn"] }));      // không phải tên miền con
        Assert.NotEmpty(PasskeyRules.Validate(new PasskeySettings { RpId = Rp, Origins = [Origin], FreshMinutes = 0 }));
        Assert.Equal("https://erp.congty.vn", PasskeyRules.NormalizeOrigin("HTTPS://ERP.congty.vn:443"));
        Assert.Equal("http://localhost:5180", PasskeyRules.NormalizeOrigin("http://localhost:5180"));
    }

    [Fact]
    public void Cbor_reader_edges()
    {
        var (v, n) = Cbor.Read([0x19, 0x01, 0x00, 0xff], 0);
        Assert.Equal(256L, v);
        Assert.Equal(3, n);
        Assert.Equal(-1L, Cbor.Read([0x20], 0).Value);
        Assert.Equal(-257L, Cbor.Read([0x39, 0x01, 0x00], 0).Value);
        Assert.Throws<FormatException>(() => Cbor.Read([0x5f], 0));             // độ dài không xác định
        Assert.Throws<FormatException>(() => Cbor.Read([0x45, 1, 2], 0));       // bị cắt
        Assert.Throws<FormatException>(() => Cbor.Read([0xa2, 0x01, 0x01, 0x01, 0x02], 0));   // khoá trùng
        Assert.Throws<FormatException>(() => Cbor.Read([0xc2, 0x40], 0));       // tag
        Assert.Throws<FormatException>(() => Cbor.Read([0x9b, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff], 0));   // mảng khổng lồ
        var deep = Enumerable.Repeat((byte)0x81, 40).Append((byte)0x01).ToArray();
        Assert.Throws<FormatException>(() => Cbor.Read(deep, 0));
        Assert.Equal(new byte[] { 0xfb, 0xff }, PasskeyRules.FromB64Url("-_8"));
        Assert.Equal("-_8", PasskeyRules.B64Url(new byte[] { 0xfb, 0xff }));
    }
}
