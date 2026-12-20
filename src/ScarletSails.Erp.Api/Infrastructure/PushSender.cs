using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Dapper;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>Một thông báo đẩy: người nhận (trong đơn vị), tiêu đề, nội dung, dữ liệu để app mở đúng màn khi bấm.</summary>
public sealed record PushMessage(int CompanyId, IReadOnlyCollection<int> UserIds, string Title, string Body, IReadOnlyDictionary<string, string> Data);

/// <summary>
/// Hàng đợi thông báo đẩy của app điện thoại (320). Nghiệp vụ chỉ xếp hàng, không chờ gửi: <see cref="PushSender"/> gửi nền qua Firebase.
/// Máy chủ chưa có cấu hình Firebase thì <see cref="Enabled"/> = false, mọi lần xếp hàng bị bỏ qua.
/// </summary>
public static class Push
{
    private static readonly Channel<PushMessage> Queue = Channel.CreateBounded<PushMessage>(
        new BoundedChannelOptions(5000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public static bool Enabled { get; internal set; }

    public static void Enqueue(PushMessage m)
    {
        if (Enabled && m.UserIds.Count > 0) Queue.Writer.TryWrite(m);
    }

    internal static ChannelReader<PushMessage> Reader => Queue.Reader;
}

/// <summary>Phần tính toán của gửi đẩy (không gọi mạng) — tách riêng để kiểm thử.</summary>
public static class PushRules
{
    public const string Scope = "https://www.googleapis.com/auth/firebase.messaging";
    public const string AndroidChannel = "erp_default";
    public const int MaxDevicesPerUser = 10;

    public sealed record ServiceAccount(string ProjectId, string ClientEmail, string PrivateKey, string TokenUri);

    /// <summary>Đọc tệp khoá tài khoản dịch vụ Firebase (JSON tải từ Firebase Console › Project settings › Service accounts).</summary>
    public static ServiceAccount ParseServiceAccount(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("Tệp khoá Firebase không phải JSON.");
        string Need(string k) => o[k]?.GetValue<string>() is { Length: > 0 } v ? v : throw new FormatException($"Tệp khoá Firebase thiếu \"{k}\".");
        if (o["type"]?.GetValue<string>() != "service_account") throw new FormatException("Tệp khoá Firebase không phải loại service_account.");
        return new ServiceAccount(Need("project_id"), Need("client_email"), Need("private_key"),
            o["token_uri"]?.GetValue<string>() is { Length: > 0 } t ? t : "https://oauth2.googleapis.com/token");
    }

    private static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string B64Url(string s) => B64Url(Encoding.UTF8.GetBytes(s));

    /// <summary>JWT ký RS256 để đổi lấy access token (OAuth 2.0 cho tài khoản dịch vụ), hạn 1 giờ.</summary>
    public static string Assertion(ServiceAccount sa, DateTimeOffset now)
    {
        var header = B64Url("""{"alg":"RS256","typ":"JWT"}""");
        var claims = B64Url(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["iss"] = sa.ClientEmail, ["scope"] = Scope, ["aud"] = sa.TokenUri,
            ["iat"] = now.ToUnixTimeSeconds(), ["exp"] = now.AddHours(1).ToUnixTimeSeconds(),
        }));
        using var rsa = RSA.Create();
        rsa.ImportFromPem(sa.PrivateKey);
        var sig = rsa.SignData(Encoding.ASCII.GetBytes(header + "." + claims), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return header + "." + claims + "." + B64Url(sig);
    }

    /// <summary>Thân gửi một thông báo tới một máy (FCM HTTP v1). Dữ liệu kèm mã đơn vị để app chuyển đúng đơn vị trước khi mở.</summary>
    public static string MessageJson(string token, PushMessage m)
    {
        var data = new JsonObject { ["company_id"] = m.CompanyId.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        foreach (var (k, v) in m.Data) data[k] = v;
        var msg = new JsonObject
        {
            ["message"] = new JsonObject
            {
                ["token"] = token,
                ["notification"] = new JsonObject { ["title"] = Cut(m.Title, 120), ["body"] = Cut(m.Body, 400) },
                ["data"] = data,
                ["android"] = new JsonObject { ["priority"] = "high", ["notification"] = new JsonObject { ["channel_id"] = AndroidChannel } },
                ["apns"] = new JsonObject { ["payload"] = new JsonObject { ["aps"] = new JsonObject { ["sound"] = "default" } } },
            },
        };
        return msg.ToJsonString();
    }

    /// <summary>Firebase báo mã máy không còn dùng được (gỡ app, hết hạn, mã sai) → xoá khỏi danh sách.</summary>
    public static bool TokenGone(int status, string? body)
    {
        body ??= "";
        if (body.Contains("UNREGISTERED", StringComparison.Ordinal)) return true;
        if (status == 404) return true;
        return status == 400 && body.Contains("registration token", StringComparison.OrdinalIgnoreCase);
    }

    public static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}

/// <summary>
/// Gửi thông báo đẩy nền (320). Cấu hình: <c>Push:FcmServiceAccountFile</c> = đường dẫn tệp khoá tài khoản dịch vụ Firebase trên máy chủ
/// (không để trong repo). Không có tệp → tắt, không lỗi. <c>Push:FcmEndpoint</c> chỉ đổi khi kiểm thử.
/// </summary>
public sealed class PushSender(IConfiguration cfg, Db db, ILogger<PushSender> log) : BackgroundService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private PushRules.ServiceAccount? _sa;
    private string? _token;
    private DateTimeOffset _tokenUntil;

    public override Task StartAsync(CancellationToken ct)
    {
        var path = cfg["Push:FcmServiceAccountFile"];
        if (string.IsNullOrWhiteSpace(path)) log.LogInformation("Thông báo đẩy tắt: chưa cấu hình Push:FcmServiceAccountFile.");
        else if (!File.Exists(path)) log.LogWarning("Thông báo đẩy tắt: không thấy tệp khoá Firebase {Path}.", path);
        else
        {
            try
            {
                _sa = PushRules.ParseServiceAccount(File.ReadAllText(path));
                Push.Enabled = true;
                log.LogInformation("Thông báo đẩy bật (dự án Firebase {Project}).", _sa.ProjectId);
            }
            catch (Exception e) { log.LogWarning("Thông báo đẩy tắt: tệp khoá Firebase lỗi — {Msg}", e.Message); }
        }
        return base.StartAsync(ct);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_sa is null) return;
        try
        {
            await foreach (var m in Push.Reader.ReadAllAsync(ct))
            {
                try { await SendAsync(m, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception e) { log.LogWarning("Gửi thông báo đẩy lỗi: {Msg}", e.Message); }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task SendAsync(PushMessage m, CancellationToken ct)
    {
        List<string> tokens;
        await using (var conn = await db.OpenAsync(ct))
        {
            // Chỉ người còn hoạt động và còn được vào đơn vị của thông báo.
            tokens = (await conn.QueryAsync<string>("""
                select d.token from push_devices d join users u on u.id = d.user_id
                where d.user_id = any(@ids) and u.is_active
                  and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @CompanyId))
                """, new { ids = m.UserIds.Distinct().ToArray(), m.CompanyId })).ToList();
        }
        if (tokens.Count == 0) return;
        var access = await AccessTokenAsync(ct);
        var url = $"{(cfg["Push:FcmEndpoint"] ?? "https://fcm.googleapis.com").TrimEnd('/')}/v1/projects/{_sa!.ProjectId}/messages:send";
        var gone = new List<string>();
        foreach (var t in tokens)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(PushRules.MessageJson(t, m), Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) continue;
            var body = await res.Content.ReadAsStringAsync(ct);
            if (PushRules.TokenGone((int)res.StatusCode, body)) gone.Add(t);
            else log.LogWarning("Firebase từ chối thông báo đẩy: {Status} {Body}", (int)res.StatusCode, PushRules.Cut(body, 300));
            if ((int)res.StatusCode == 401) _token = null;
        }
        if (gone.Count > 0)
        {
            await using var conn = await db.OpenAsync(ct);
            await conn.ExecuteAsync("delete from push_devices where token = any(@gone)", new { gone = gone.ToArray() });
        }
    }

    private async Task<string> AccessTokenAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (_token is not null && now < _tokenUntil) return _token;
        using var res = await Http.PostAsync(_sa!.TokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = PushRules.Assertion(_sa, now),
        }), ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Không lấy được khoá truy cập Firebase ({(int)res.StatusCode}): {PushRules.Cut(body, 200)}");
        var o = JsonNode.Parse(body)!;
        _token = o["access_token"]!.GetValue<string>();
        var secs = o["expires_in"]?.GetValue<int>() ?? 3600;
        _tokenUntil = now.AddSeconds(Math.Max(60, secs - 300));
        return _token;
    }
}
