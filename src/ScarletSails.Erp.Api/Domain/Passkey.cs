using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cấu hình passkey (216).</summary>
public sealed class PasskeySettings
{
    public bool Enabled { get; set; }
    public string? RpId { get; set; }
    public string? RpName { get; set; }
    public string[] Origins { get; set; } = [];
    public bool CountsAsMfa { get; set; } = true;
    public int FreshMinutes { get; set; } = 15;
}

/// <summary>Dữ liệu xác thực (authenticatorData) của WebAuthn.</summary>
public sealed record AuthData(byte[] RpIdHash, byte Flags, uint SignCount, Guid? Aaguid, byte[]? CredentialId, byte[]? CoseKey)
{
    public bool UserPresent => (Flags & 0x01) != 0;
    public bool UserVerified => (Flags & 0x04) != 0;
    public bool BackupEligible => (Flags & 0x08) != 0;
    public bool BackedUp => (Flags & 0x10) != 0;
    public bool HasCredential => (Flags & 0x40) != 0;
}

/// <summary>Kết quả kiểm đăng ký passkey.</summary>
public sealed record PasskeyRegistration(byte[] CredentialId, byte[] CoseKey, int Alg, uint SignCount, Guid? Aaguid, bool BackupEligible, bool BackedUp);

/// <summary>
/// WebAuthn (passkey) phía máy chủ, theo W3C Web Authentication Level 2: kiểm clientDataJSON (loại, thử thách, origin), authenticatorData
/// (băm RP ID, cờ có mặt + xác minh người dùng, bộ đếm), khoá công khai COSE (ES256 / RS256) và chữ ký.
/// Không kiểm chứng thực thiết bị (attestation "none" — chuẩn của passkey đồng bộ; không giới hạn hãng thiết bị).
/// </summary>
public static partial class PasskeyRules
{
    public const int AlgEs256 = -7;
    public const int AlgRs256 = -257;
    public static readonly int[] SupportedAlgs = [AlgEs256, AlgRs256];
    public const int MaxPerUser = 10;
    public const int MaxOrigins = 10;
    public static readonly TimeSpan ChallengeLife = TimeSpan.FromMinutes(5);
    /// <summary>Thử thách đăng nhập tối đa mỗi IP mỗi phút (chặn làm đầy bảng).</summary>
    public const int MaxLoginOptionsPerMinute = 30;

    [GeneratedRegex(@"^(localhost|([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{0,61}[a-z0-9])$")]
    private static partial Regex RpIdRe();

    public static List<string> Validate(PasskeySettings s)
    {
        var e = new List<string>();
        var rp = s.RpId?.Trim().ToLowerInvariant();
        if (s.Enabled && string.IsNullOrEmpty(rp)) e.Add("Bật passkey cần RP ID (tên miền của trang ERP, vd erp.congty.vn).");
        if (!string.IsNullOrEmpty(rp) && (rp.Length > 253 || !RpIdRe().IsMatch(rp)))
            e.Add("RP ID chỉ ghi tên miền (vd erp.congty.vn), không ghi https://, cổng hay đường dẫn; không dùng địa chỉ IP.");
        if (s.Enabled && s.Origins.Length == 0) e.Add("Bật passkey cần ít nhất một địa chỉ trang web (origin).");
        if (s.Origins.Length > MaxOrigins) e.Add($"Tối đa {MaxOrigins} địa chỉ trang web.");
        foreach (var o in s.Origins)
            if (OriginError(o, rp) is { } err) e.Add(err);
        if ((s.RpName?.Length ?? 0) > 100) e.Add("Tên hiển thị tối đa 100 ký tự.");
        if (s.FreshMinutes is < 1 or > 1440) e.Add("Số phút từ lúc đăng nhập để thêm passkey từ 1 đến 1440.");
        return e;
    }

    /// <summary>Origin hợp lệ: https://tên-miền[:cổng] (http chỉ cho localhost), không đường dẫn; tên máy là RP ID hoặc tên miền con của RP ID.</summary>
    public static string? OriginError(string origin, string? rpId)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http") || u.PathAndQuery != "/" || origin.TrimEnd('/') != origin
            || !string.IsNullOrEmpty(u.UserInfo) || u.Fragment.Length > 0)
            return $"Địa chỉ trang web \"{origin}\" phải dạng https://ten-mien[:cong] (không có đường dẫn, không có dấu / cuối).";
        if (u.Scheme == "http" && u.Host != "localhost") return $"\"{origin}\": passkey chỉ chạy trên https (http chỉ dùng được với localhost khi thử).";
        if (!string.IsNullOrEmpty(rpId) && u.Host != rpId && !u.Host.EndsWith("." + rpId, StringComparison.Ordinal))
            return $"\"{origin}\" không thuộc tên miền RP ID {rpId}.";
        return null;
    }

    /// <summary>Origin như trình duyệt ghi trong clientDataJSON (scheme://host[:cổng], bỏ cổng mặc định).</summary>
    public static string NormalizeOrigin(string origin)
        => Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority).ToLowerInvariant() : origin.Trim();

    // ---------------- base64url ----------------
    public static string B64Url(ReadOnlySpan<byte> b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromB64Url(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 200_000) throw new FormatException("Dữ liệu passkey không hợp lệ.");
        var t = s.Replace('-', '+').Replace('_', '/');
        t = t.PadRight(t.Length + (4 - t.Length % 4) % 4, '=');
        return Convert.FromBase64String(t);
    }

    // ---------------- clientDataJSON ----------------
    /// <summary>Đọc clientDataJSON: trả (loại, thử thách, origin, crossOrigin). Sai cấu trúc → FormatException.</summary>
    public static (string Type, byte[] Challenge, string Origin, bool CrossOrigin) ReadClientData(byte[] json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            var type = r.GetProperty("type").GetString() ?? "";
            var ch = FromB64Url(r.GetProperty("challenge").GetString());
            var origin = r.GetProperty("origin").GetString() ?? "";
            var cross = r.TryGetProperty("crossOrigin", out var c) && c.ValueKind == JsonValueKind.True;
            return (type, ch, origin, cross);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new FormatException("Dữ liệu passkey không hợp lệ (clientDataJSON).");
        }
    }

    /// <summary>Kiểm clientDataJSON với thử thách đã cấp. Trả câu lỗi hoặc null.</summary>
    public static string? CheckClientData((string Type, byte[] Challenge, string Origin, bool CrossOrigin) cd, string expectedType, byte[] challenge, IEnumerable<string> origins)
    {
        if (cd.Type != expectedType) return "Loại thao tác passkey không đúng.";
        if (!CryptographicOperations.FixedTimeEquals(cd.Challenge, challenge)) return "Thử thách passkey không khớp.";
        if (cd.CrossOrigin) return "Không nhận passkey từ khung nhúng của trang khác.";
        if (!origins.Select(NormalizeOrigin).Contains(cd.Origin, StringComparer.Ordinal))
            return $"Trang \"{cd.Origin}\" chưa được khai báo trong cấu hình passkey.";
        return null;
    }

    // ---------------- authenticatorData ----------------
    public static AuthData ParseAuthData(byte[] a)
    {
        if (a.Length < 37) throw new FormatException("Dữ liệu xác thực passkey quá ngắn.");
        var flags = a[32];
        var count = BinaryPrimitives.ReadUInt32BigEndian(a.AsSpan(33, 4));
        if ((flags & 0x40) == 0) return new AuthData(a[..32], flags, count, null, null, null);
        if (a.Length < 37 + 18) throw new FormatException("Dữ liệu xác thực passkey thiếu khoá.");
        var aaguid = new Guid(a.AsSpan(37, 16), bigEndian: true);
        int len = BinaryPrimitives.ReadUInt16BigEndian(a.AsSpan(53, 2));
        if (len < 16 || len > 1023 || a.Length < 55 + len + 1) throw new FormatException("Mã passkey không hợp lệ.");
        var credId = a[55..(55 + len)];
        var (_, used) = Cbor.Read(a, 55 + len);
        var cose = a[(55 + len)..(55 + len + used)];
        return new AuthData(a[..32], flags, count, aaguid == Guid.Empty ? null : aaguid, credId, cose);
    }

    /// <summary>attestationObject (CBOR {fmt, attStmt, authData}) → authData.</summary>
    public static byte[] AuthDataFromAttestation(byte[] att)
    {
        var (o, _) = Cbor.Read(att, 0);
        if (o is not Dictionary<object, object?> m || !m.TryGetValue("authData", out var ad) || ad is not byte[] b)
            throw new FormatException("Dữ liệu đăng ký passkey không hợp lệ (attestationObject).");
        return b;
    }

    /// <summary>Kiểm đăng ký (navigator.credentials.create). Lỗi → ErpException-friendly message qua out.</summary>
    public static PasskeyRegistration? VerifyRegistration(byte[] clientDataJson, byte[] attestationObject, byte[] challenge, PasskeySettings s, out string? error)
    {
        error = null;
        try
        {
            var cd = ReadClientData(clientDataJson);
            if ((error = CheckClientData(cd, "webauthn.create", challenge, s.Origins)) is not null) return null;
            var ad = ParseAuthData(AuthDataFromAttestation(attestationObject));
            if ((error = CheckAuthFlags(ad, s.RpId!)) is not null) return null;
            if (!ad.HasCredential || ad.CredentialId is null || ad.CoseKey is null) { error = "Thiết bị không trả khoá passkey."; return null; }
            var alg = CoseAlg(ad.CoseKey, out error);
            if (alg is null) return null;
            return new PasskeyRegistration(ad.CredentialId, ad.CoseKey, alg.Value, ad.SignCount, ad.Aaguid, ad.BackupEligible, ad.BackedUp);
        }
        catch (FormatException e) { error = e.Message; return null; }
    }

    /// <summary>Kiểm đăng nhập (navigator.credentials.get) với khoá đã lưu. Trả authenticatorData đã đọc, lỗi qua out.</summary>
    public static AuthData? VerifyAssertion(byte[] clientDataJson, byte[] authenticatorData, byte[] signature, byte[] challenge, byte[] coseKey, PasskeySettings s, out string? error)
    {
        error = null;
        try
        {
            var cd = ReadClientData(clientDataJson);
            if ((error = CheckClientData(cd, "webauthn.get", challenge, s.Origins)) is not null) return null;
            var ad = ParseAuthData(authenticatorData);
            if ((error = CheckAuthFlags(ad, s.RpId!)) is not null) return null;
            var signed = new byte[authenticatorData.Length + 32];
            authenticatorData.CopyTo(signed, 0);
            SHA256.HashData(clientDataJson).CopyTo(signed, authenticatorData.Length);
            if (!VerifySignature(coseKey, signed, signature)) { error = "Chữ ký passkey không đúng."; return null; }
            return ad;
        }
        catch (FormatException e) { error = e.Message; return null; }
    }

    private static string? CheckAuthFlags(AuthData ad, string rpId)
    {
        if (!CryptographicOperations.FixedTimeEquals(ad.RpIdHash, SHA256.HashData(Encoding.UTF8.GetBytes(rpId))))
            return "Passkey không thuộc tên miền này (RP ID khác).";
        if (!ad.UserPresent) return "Thiết bị không xác nhận có người thao tác.";
        if (!ad.UserVerified) return "Thiết bị chưa xác minh người dùng (vân tay / khuôn mặt / PIN) — passkey yêu cầu bước này.";
        return null;
    }

    /// <summary>
    /// Bộ đếm chữ ký: cả hai bằng 0 (thiết bị không đếm, vd passkey đồng bộ) → được; số mới lớn hơn số đã lưu → được;
    /// còn lại → nghi thiết bị bị sao chép (W3C WebAuthn §6.1.1) → từ chối.
    /// </summary>
    public static bool SignCountOk(long stored, uint received) => (stored == 0 && received == 0) || received > stored;

    // ---------------- khoá COSE ----------------
    public static int? CoseAlg(byte[] cose, out string? error)
    {
        error = null;
        try
        {
            using var _ = LoadKey(cose, out var alg);
            return alg;
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            error = e is FormatException ? e.Message : "Khoá passkey không hợp lệ.";
            return null;
        }
    }

    public static bool VerifySignature(byte[] cose, byte[] data, byte[] sig)
    {
        try
        {
            using var key = LoadKey(cose, out var alg);
            return key switch
            {
                ECDsa ec => ec.VerifyData(data, sig, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence),
                RSA rsa => rsa.VerifyData(data, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
                _ => false,
            };
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return false; }
    }

    private static AsymmetricAlgorithm LoadKey(byte[] cose, out int alg)
    {
        var (o, _) = Cbor.Read(cose, 0);
        if (o is not Dictionary<object, object?> m) throw new FormatException("Khoá passkey không hợp lệ.");
        long Int(long k) => m.TryGetValue(k, out var v) && v is long l ? l : throw new FormatException("Khoá passkey thiếu thông tin.");
        byte[] Bytes(long k) => m.TryGetValue(k, out var v) && v is byte[] b ? b : throw new FormatException("Khoá passkey thiếu thông tin.");
        var kty = Int(1);
        alg = (int)Int(3);
        if (alg == AlgEs256 && kty == 2)
        {
            if (Int(-1) != 1) throw new FormatException("Passkey dùng đường cong không hỗ trợ (chỉ P-256).");
            var x = Bytes(-2); var y = Bytes(-3);
            if (x.Length != 32 || y.Length != 32) throw new FormatException("Khoá passkey không hợp lệ.");
            return ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y } });
        }
        if (alg == AlgRs256 && kty == 3)
        {
            var n = Bytes(-1); var e = Bytes(-2);
            if (n.Length < 256) throw new FormatException("Khoá RSA của passkey quá ngắn (tối thiểu 2048 bit).");
            var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters { Modulus = n, Exponent = e });
            return rsa;
        }
        throw new FormatException("Passkey dùng thuật toán không hỗ trợ (hỗ trợ ES256, RS256).");
    }

    public static string? ValidateName(string? name)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0) return "Đặt tên cho passkey (vd Laptop văn phòng, Điện thoại).";
        if (n.Length > 100) return "Tên passkey tối đa 100 ký tự.";
        return null;
    }
}

/// <summary>Đọc CBOR (RFC 8949) tối thiểu cho WebAuthn: số nguyên, chuỗi byte / chữ, mảng, map, true / false / null. Không nhận độ dài không xác định.</summary>
public static class Cbor
{
    private const int MaxDepth = 16;

    /// <summary>Đọc một giá trị tại <paramref name="pos"/>; trả (giá trị, số byte đã đọc).</summary>
    public static (object? Value, int Length) Read(byte[] b, int pos)
    {
        var p = pos;
        var v = ReadItem(b, ref p, 0);
        return (v, p - pos);
    }

    private static object? ReadItem(byte[] b, ref int p, int depth)
    {
        if (depth > MaxDepth) throw new FormatException("Dữ liệu CBOR lồng quá sâu.");
        if (p >= b.Length) throw new FormatException("Dữ liệu CBOR bị cắt.");
        var ib = b[p++];
        var major = ib >> 5;
        var info = ib & 0x1f;
        if (major == 7)
            return info switch
            {
                20 => false,
                21 => true,
                22 => null,
                _ => throw new FormatException("Dữ liệu CBOR có kiểu không hỗ trợ."),
            };
        var n = ReadLength(b, ref p, info);
        switch (major)
        {
            case 0:
                if (n > long.MaxValue) throw new FormatException("Số CBOR quá lớn.");
                return (long)n;
            case 1:
                if (n > long.MaxValue) throw new FormatException("Số CBOR quá lớn.");
                return -1 - (long)n;
            case 2:
            case 3:
            {
                if (n > (ulong)(b.Length - p)) throw new FormatException("Dữ liệu CBOR bị cắt.");
                var s = b.AsSpan(p, (int)n);
                p += (int)n;
                return major == 2 ? s.ToArray() : Encoding.UTF8.GetString(s);
            }
            case 4:
            {
                if (n > (ulong)(b.Length - p)) throw new FormatException("Dữ liệu CBOR bị cắt.");
                var list = new List<object?>((int)n);
                for (ulong i = 0; i < n; i++) list.Add(ReadItem(b, ref p, depth + 1));
                return list;
            }
            case 5:
            {
                if (n > (ulong)(b.Length - p)) throw new FormatException("Dữ liệu CBOR bị cắt.");
                var map = new Dictionary<object, object?>();
                for (ulong i = 0; i < n; i++)
                {
                    var k = ReadItem(b, ref p, depth + 1) ?? throw new FormatException("Khoá CBOR rỗng.");
                    if (k is not (long or string)) throw new FormatException("Khoá CBOR không hỗ trợ.");
                    if (!map.TryAdd(k, ReadItem(b, ref p, depth + 1))) throw new FormatException("Khoá CBOR trùng.");
                }
                return map;
            }
            default:
                throw new FormatException("Dữ liệu CBOR có kiểu không hỗ trợ (tag).");
        }
    }

    private static ulong ReadLength(byte[] b, ref int p, int info)
    {
        if (info < 24) return (ulong)info;
        var size = info switch { 24 => 1, 25 => 2, 26 => 4, 27 => 8, _ => throw new FormatException("Dữ liệu CBOR độ dài không xác định — không hỗ trợ.") };
        if (p + size > b.Length) throw new FormatException("Dữ liệu CBOR bị cắt.");
        ulong v = 0;
        for (var i = 0; i < size; i++) v = (v << 8) | b[p++];
        return v;
    }
}
