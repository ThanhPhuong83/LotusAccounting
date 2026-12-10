using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Ký yêu cầu AWS Signature Version 4 cho S3 (một khối nội dung, x-amz-content-sha256 = SHA-256 nội dung). Kiểm bằng ví dụ mẫu của tài liệu AWS
/// (S3Tests). Dùng được với AWS S3 và kho tương thích S3 (MinIO, Ceph, kho đối tượng của nhà cung cấp trong nước).
/// </summary>
public static class S3Signer
{
    public static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    public static string Sha256Hex(byte[] data) => Hex(SHA256.HashData(data));
    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    /// <summary>Mã hoá URI theo quy tắc SigV4 (giữ A–Z a–z 0–9 - _ . ~; giữ "/" khi là đường dẫn).</summary>
    public static string UriEncode(string s, bool path)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            var c = (char)b;
            if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_' or '.' or '~' || (path && c == '/')) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Chuỗi Authorization cho yêu cầu (headers: tên viết thường → giá trị, phải có host, x-amz-date, x-amz-content-sha256).</summary>
    public static string Authorization(string method, string canonicalPath, IReadOnlyDictionary<string, string> query, IReadOnlyDictionary<string, string> headers,
        string payloadHash, string accessKey, string secretKey, string region, DateTime utc, string service = "s3")
    {
        var date = utc.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var amzDate = utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var canonicalQuery = string.Join("&", query.OrderBy(q => q.Key, StringComparer.Ordinal).Select(q => $"{UriEncode(q.Key, false)}={UriEncode(q.Value, false)}"));
        var h = headers.ToDictionary(x => x.Key.ToLowerInvariant(), x => x.Value.Trim()).OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
        var canonicalHeaders = string.Concat(h.Select(x => $"{x.Key}:{x.Value}\n"));
        var signed = string.Join(";", h.Select(x => x.Key));
        var canonical = $"{method}\n{canonicalPath}\n{canonicalQuery}\n{canonicalHeaders}\n{signed}\n{payloadHash}";
        var scope = $"{date}/{region}/{service}/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Sha256Hex(Encoding.UTF8.GetBytes(canonical))}";
        var key = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date), region), service), "aws4_request");
        return $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope},SignedHeaders={signed},Signature={Hex(Hmac(key, toSign))}";
    }
}

/// <summary>Kho đối tượng S3 tối giản: ghi / đọc / xoá / liệt kê theo tiền tố. PathStyle = true: {endpoint}/{bucket}/{key} (MinIO, kho tương thích).</summary>
public sealed class S3Client(HttpClient http, Uri endpoint, string bucket, string region, string accessKey, string secretKey, bool pathStyle)
{
    public string Bucket => bucket;

    private (Uri Url, string Path, string Host) Target(string? key)
    {
        var basePath = endpoint.AbsolutePath.TrimEnd('/');
        var host = pathStyle ? endpoint.Authority : $"{bucket}.{endpoint.Authority}";
        var path = (pathStyle ? $"{basePath}/{bucket}" : basePath) + "/" + (key is null ? "" : S3Signer.UriEncode(key, true));
        return (new Uri($"{endpoint.Scheme}://{host}{path}"), path, host);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string? key, Dictionary<string, string>? query, byte[]? body, CancellationToken ct)
    {
        var (url, path, host) = Target(key);
        query ??= [];
        var qs = string.Join("&", query.OrderBy(q => q.Key, StringComparer.Ordinal).Select(q => $"{S3Signer.UriEncode(q.Key, false)}={S3Signer.UriEncode(q.Value, false)}"));
        var payload = S3Signer.Sha256Hex(body ?? []);
        var now = DateTime.UtcNow;
        var headers = new Dictionary<string, string> { ["host"] = host, ["x-amz-content-sha256"] = payload, ["x-amz-date"] = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) };
        var req = new HttpRequestMessage(method, qs.Length == 0 ? url : new Uri(url + "?" + qs));
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payload);
        req.Headers.TryAddWithoutValidation("x-amz-date", headers["x-amz-date"]);
        req.Headers.TryAddWithoutValidation("Authorization", S3Signer.Authorization(method.Method, path, query, headers, payload, accessKey, secretKey, region, now));
        if (body is not null)
        {
            req.Content = new ByteArrayContent(body);
            req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        }
        return await http.SendAsync(req, ct);
    }

    private static async Task Ensure(HttpResponseMessage r, string what)
    {
        if (r.IsSuccessStatusCode) return;
        var text = await r.Content.ReadAsStringAsync();
        throw new ErpException($"Kho S3 lỗi khi {what}: {(int)r.StatusCode} {text[..Math.Min(text.Length, 300)]}", 502);
    }

    public async Task PutAsync(string key, byte[] content, CancellationToken ct = default)
    {
        using var r = await SendAsync(HttpMethod.Put, key, null, content, ct);
        await Ensure(r, "ghi tệp");
    }

    /// <summary>Nội dung đối tượng; null nếu không có.</summary>
    public async Task<byte[]?> GetAsync(string key, CancellationToken ct = default)
    {
        using var r = await SendAsync(HttpMethod.Get, key, null, null, ct);
        if (r.StatusCode == HttpStatusCode.NotFound) return null;
        await Ensure(r, "đọc tệp");
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        using var r = await SendAsync(HttpMethod.Delete, key, null, null, ct);
        if (r.StatusCode != HttpStatusCode.NotFound) await Ensure(r, "xoá tệp");
    }

    /// <summary>Liệt kê đối tượng theo tiền tố (ListObjectsV2, lần lượt các trang).</summary>
    public async Task<List<(string Key, DateTime LastModified)>> ListAsync(string prefix, CancellationToken ct = default)
    {
        var result = new List<(string, DateTime)>();
        string? token = null;
        do
        {
            var q = new Dictionary<string, string> { ["list-type"] = "2", ["prefix"] = prefix };
            if (token is not null) q["continuation-token"] = token;
            using var r = await SendAsync(HttpMethod.Get, null, q, null, ct);
            await Ensure(r, "liệt kê tệp");
            var x = XDocument.Parse(await r.Content.ReadAsStringAsync(ct));
            var ns = x.Root!.Name.Namespace;
            foreach (var c in x.Root.Elements(ns + "Contents"))
                result.Add((c.Element(ns + "Key")!.Value, DateTime.Parse(c.Element(ns + "LastModified")!.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)));
            token = x.Root.Element(ns + "IsTruncated")?.Value == "true" ? x.Root.Element(ns + "NextContinuationToken")?.Value : null;
        } while (token is not null);
        return result;
    }
}
