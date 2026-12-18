using System.Globalization;
using System.Text.Json.Nodes;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace ScarletSails.MachineGateway;

/// <summary>
/// Đọc máy qua OPC UA (277): bộ thu là OPC UA client, đăng ký theo dõi (subscription, monitored item) điểm bộ đếm và điểm trạng thái chạy; máy chủ OPC UA của máy
/// gửi giá trị khi đổi theo chu kỳ lấy mẫu. Chứng thư của bộ thu tự tạo trong DataDir/pki/own; chứng thư máy chủ chưa tin cậy bị đưa vào pki/rejected và báo về ERP,
/// người quản trị bấm Tin cậy ở ERP thì bộ thu chuyển sang pki/trusted (không tự chấp nhận chứng thư lạ).
/// Đăng nhập máy chủ (297): ẩn danh, tên + mật khẩu (mật khẩu trong biến môi trường), hoặc chứng thư người dùng X.509 — bộ thu tự tạo trong DataDir/pki/user
/// (báo dấu vân tay về ERP; tệp công khai pki/user/certs/user.der đưa người quản trị máy chủ gán quyền) hoặc tệp PFX đơn vị cấp đặt trên máy bộ thu.
/// </summary>
public sealed class OpcUaLink(int stationId, JsonObject cfg, string dataDir) : ILinkDriver
{
    private ISession? _session;
    private static readonly ITelemetryContext Telemetry = DefaultTelemetry.Create(_ => { });
    private decimal _pending;
    private string? _userThumb;

    private static string AuthName(string a) => a switch { "certificate" => "bằng chứng thư người dùng", "username" => "bằng tên, mật khẩu", "anonymous" => "ẩn danh", _ => a };
    private decimal? _lastTotal;
    private bool? _run;

    public int StationId { get; } = stationId;
    public string? LastError { get; private set; }
    public MinuteAggregator Aggregator { get; } = new((int?)cfg["idle_seconds"] ?? 60);

    private static readonly SemaphoreSlim AppLock = new(1, 1);
    private static ApplicationConfiguration? _app;

    /// <summary>Cấu hình ứng dụng OPC UA dùng chung cho mọi máy của bộ thu (một chứng thư).</summary>
    private static string Pki(string dataDir) => Path.Combine(Path.GetFullPath(dataDir), "pki");

    /// <summary>Thông tin chứng thư gửi ERP (tên trường theo ERP: thumbprint, subject, not_after).</summary>
    public sealed record CertInfo(
        [property: System.Text.Json.Serialization.JsonPropertyName("thumbprint")] string Thumbprint,
        [property: System.Text.Json.Serialization.JsonPropertyName("subject")] string Subject,
        [property: System.Text.Json.Serialization.JsonPropertyName("not_after")] DateTime NotAfter);

    private static IEnumerable<(string File, System.Security.Cryptography.X509Certificates.X509Certificate2 Cert)> Certs(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.GetFiles(dir, "*.der"))
        {
            System.Security.Cryptography.X509Certificates.X509Certificate2? c = null;
            try { c = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificateFromFile(f); } catch (System.Security.Cryptography.CryptographicException) { }
            if (c is not null) yield return (f, c);
        }
    }

    /// <summary>Chứng thư máy chủ OPC UA đã bị từ chối (chờ người quản trị tin cậy).</summary>
    public static List<CertInfo> Rejected(string dataDir) => [.. Certs(Path.Combine(Pki(dataDir), "rejected", "certs")).Select(x => new CertInfo(x.Cert.Thumbprint, x.Cert.Subject, x.Cert.NotAfter.ToUniversalTime()))];

    /// <summary>Chứng thư của chính bộ thu (đưa cho người quản trị máy để máy chủ tin cậy).</summary>
    public static CertInfo? Own(string dataDir) => Certs(Path.Combine(Pki(dataDir), "own", "certs")).Select(x => new CertInfo(x.Cert.Thumbprint, x.Cert.Subject, x.Cert.NotAfter.ToUniversalTime())).FirstOrDefault();

    private static string UserDir(string dataDir) => Path.Combine(Pki(dataDir), "user");

    /// <summary>Chứng thư người dùng bộ thu tự tạo (nếu đã có): báo về ERP để người quản trị máy chủ OPC UA gán quyền.</summary>
    public static CertInfo? UserCert(string dataDir) => Certs(Path.Combine(UserDir(dataDir), "certs")).Select(x => new CertInfo(x.Cert.Thumbprint, x.Cert.Subject, x.Cert.NotAfter.ToUniversalTime())).FirstOrDefault();

    /// <summary>
    /// Chứng thư người dùng bộ thu tự tạo: RSA 2048, SHA-256, dùng để ký (DigitalSignature, NonRepudiation) và xác thực máy khách, hạn 5 năm;
    /// khoá riêng ở pki/user/private/user.pfx (chỉ trên máy bộ thu), phần công khai ở pki/user/certs/user.der. Xoá hai tệp để tạo chứng thư mới.
    /// </summary>
    private static async Task<System.Security.Cryptography.X509Certificates.X509Certificate2> AutoUserCertAsync(string dataDir)
    {
        await AppLock.WaitAsync();
        try
        {
            var pfx = Path.Combine(UserDir(dataDir), "private", "user.pfx");
            if (!File.Exists(pfx))
            {
                using var rsa = System.Security.Cryptography.RSA.Create(2048);
                var host = System.Net.Dns.GetHostName();
                var req = new System.Security.Cryptography.X509Certificates.CertificateRequest($"CN=ScarletSails Gateway User {host}, O=ScarletSails", rsa,
                    System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
                req.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension(false, false, 0, true));
                req.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509KeyUsageExtension(
                    System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.DigitalSignature | System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.NonRepudiation
                    | System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.KeyEncipherment | System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.DataEncipherment, true));
                req.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension([new System.Security.Cryptography.Oid("1.3.6.1.5.5.7.3.2")], false));
                req.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509SubjectKeyIdentifierExtension(req.PublicKey, false));
                using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
                Directory.CreateDirectory(Path.GetDirectoryName(pfx)!);
                Directory.CreateDirectory(Path.Combine(UserDir(dataDir), "certs"));
                await File.WriteAllBytesAsync(pfx, cert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx));
                await File.WriteAllBytesAsync(Path.Combine(UserDir(dataDir), "certs", "user.der"), cert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
            }
            return LoadPfx(pfx, null);
        }
        finally { AppLock.Release(); }
    }

    private static System.Security.Cryptography.X509Certificates.X509Certificate2 LoadPfx(string path, string? password)
    {
        var c = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(path, password,
            OperatingSystem.IsMacOS() ? System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.DefaultKeySet : System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.EphemeralKeySet);
        if (!c.HasPrivateKey) throw new InvalidOperationException($"Tệp chứng thư người dùng {path} không có khoá riêng.");
        return c;
    }

    /// <summary>Chứng thư người dùng theo cấu hình: bộ thu tự tạo, hoặc tệp PFX (mật khẩu trong biến môi trường).</summary>
    private async Task<System.Security.Cryptography.X509Certificates.X509Certificate2> UserCertAsync()
    {
        if ((string?)cfg["user_cert_source"] != "file") return await AutoUserCertAsync(dataDir);
        var file = (string?)cfg["user_cert_file"] ?? throw new InvalidOperationException("Chưa khai tệp chứng thư người dùng.");
        if (!File.Exists(file)) throw new InvalidOperationException($"Không thấy tệp chứng thư người dùng {file} trên máy bộ thu.");
        var pw = (string?)cfg["user_cert_password_env"] is string env ? Environment.GetEnvironmentVariable(env) : null;
        try { return LoadPfx(file, pw); }
        catch (System.Security.Cryptography.CryptographicException e) { throw new InvalidOperationException($"Không mở được tệp chứng thư người dùng {file} (sai mật khẩu trong biến môi trường {(string?)cfg["user_cert_password_env"] ?? "(chưa khai)"}?): {e.Message}"); }
    }

    /// <summary>Chuyển các chứng thư người quản trị đã bấm Tin cậy ở ERP từ pki/rejected sang pki/trusted.</summary>
    public static int Trust(string dataDir, IEnumerable<string> thumbprints)
    {
        var want = thumbprints.Select(t => t.ToUpperInvariant()).ToHashSet();
        var dest = Path.Combine(Pki(dataDir), "trusted", "certs");
        var n = 0;
        foreach (var (file, cert) in Certs(Path.Combine(Pki(dataDir), "rejected", "certs")).ToList())
        {
            if (!want.Contains(cert.Thumbprint.ToUpperInvariant())) continue;
            Directory.CreateDirectory(dest);
            File.Move(file, Path.Combine(dest, Path.GetFileName(file)), true);
            n++;
        }
        return n;
    }

    private static async Task<ApplicationConfiguration> AppAsync(string dataDir)
    {
        await AppLock.WaitAsync();
        try
        {
            if (_app is not null) return _app;
            var pki = Pki(dataDir);
            var config = new ApplicationConfiguration
            {
                ApplicationName = "ScarletSails Machine Gateway",
                ApplicationUri = Utils.Format("urn:{0}:ScarletSails:MachineGateway", System.Net.Dns.GetHostName()),
                ApplicationType = ApplicationType.Client,
                SecurityConfiguration = new SecurityConfiguration
                {
                    ApplicationCertificate = new CertificateIdentifier { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(pki, "own"), SubjectName = "CN=ScarletSails Machine Gateway, O=ScarletSails" },
                    TrustedPeerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(pki, "trusted") },
                    TrustedIssuerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(pki, "issuer") },
                    RejectedCertificateStore = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(pki, "rejected") },
                    AutoAcceptUntrustedCertificates = false,
                    AddAppCertToTrustedStore = false,
                },
                TransportConfigurations = [],
                TransportQuotas = new TransportQuotas { OperationTimeout = 15000 },
                ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 },
            };
            await config.ValidateAsync(ApplicationType.Client);
            var app = new ApplicationInstance(config, Telemetry) { ApplicationName = config.ApplicationName, ApplicationType = ApplicationType.Client };
            await app.CheckApplicationInstanceCertificatesAsync(false);
            return _app = config;
        }
        finally { AppLock.Release(); }
    }

    private static decimal? Number(DataValue v)
    {
        if (!StatusCode.IsGood(v.StatusCode) || v.Value is null) return null;
        try { return Convert.ToDecimal(v.Value, CultureInfo.InvariantCulture); } catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { return null; }
    }

    private void OnCounter(DataValue v)
    {
        if (Number(v) is not decimal n || n < 0) return;
        lock (Aggregator)
        {
            if ((string?)cfg["counter_mode"] == "delta") _pending += n;
            else { if (_lastTotal is decimal p) _pending += Counter.Delta(p, n, (string?)cfg["counter_reset"] ?? "positive", (decimal?)cfg["counter_max"] ?? 0); _lastTotal = n; }
        }
    }

    private void OnRun(DataValue v)
    {
        if (!StatusCode.IsGood(v.StatusCode) || v.Value is null) return;
        var s = v.Value is bool b ? (b ? "true" : "false") : Convert.ToString(v.Value, CultureInfo.InvariantCulture) ?? "";
        lock (Aggregator) _run = (cfg["run_values"] as JsonArray)?.Any(x => string.Equals(x?.ToString(), s, StringComparison.OrdinalIgnoreCase)) ?? s is "true" or "1";
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        var app = await AppAsync(dataDir);
        var url = (string)cfg["endpoint_url"]!;
        var mode = (string?)cfg["security_mode"] ?? "None";
        var policy = (string?)cfg["security_policy"] ?? "None";
        // Chọn đúng điểm cuối theo chế độ bảo mật đã khai (không tự hạ xuống None).
        EndpointDescriptionCollection endpoints;
        using (var client = await DiscoveryClient.CreateAsync(new Uri(url), EndpointConfiguration.Create(app), Telemetry, DiagnosticsMasks.None, ct))
            endpoints = await client.GetEndpointsAsync(null, ct);
        var wantMode = mode switch { "Sign" => MessageSecurityMode.Sign, "SignAndEncrypt" => MessageSecurityMode.SignAndEncrypt, _ => MessageSecurityMode.None };
        var wantPolicy = policy == "None" ? SecurityPolicies.None : SecurityPolicies.GetUri(policy) ?? throw new InvalidOperationException($"Chính sách bảo mật {policy} không có.");
        var ep = endpoints.FirstOrDefault(e => e.SecurityMode == wantMode && e.SecurityPolicyUri == wantPolicy)
            ?? throw new InvalidOperationException($"Máy chủ OPC UA không có điểm cuối {mode}/{policy}. Có: {string.Join(", ", endpoints.Select(e => $"{e.SecurityMode}/{SecurityPolicies.GetDisplayName(e.SecurityPolicyUri)}"))}.");
        // Máy chủ trả địa chỉ nội bộ của nó: giữ máy, cổng đã khai.
        ep.EndpointUrl = url;
        // Cách đăng nhập: cấu hình cũ (trước 297) không có user_auth — có tên đăng nhập thì là username.
        var auth = (string?)cfg["user_auth"] ?? ((string?)cfg["username"] is null ? "anonymous" : "username");
        var wantToken = auth switch { "certificate" => UserTokenType.Certificate, "username" => UserTokenType.UserName, _ => UserTokenType.Anonymous };
        if (ep.UserIdentityTokens is { Count: > 0 } toks && !toks.Any(t => t.TokenType == wantToken))
            throw new InvalidOperationException($"Máy chủ OPC UA không nhận đăng nhập {AuthName(auth)} ở điểm cuối {mode}/{policy}. Máy chủ nhận: {string.Join(", ", toks.Select(t => AuthName(t.TokenType switch { UserTokenType.Certificate => "certificate", UserTokenType.UserName => "username", UserTokenType.Anonymous => "anonymous", _ => t.TokenType.ToString() })).Distinct())}.");
        UserIdentity identity;
        if (auth == "certificate")
        {
            var uc = await UserCertAsync();
            if (uc.NotAfter.ToUniversalTime() < DateTime.UtcNow) throw new InvalidOperationException($"Chứng thư người dùng {uc.Subject} đã hết hạn ngày {uc.NotAfter:dd/MM/yyyy}.");
            _userThumb = uc.Thumbprint;
            identity = new UserIdentity(uc);
        }
        else identity = auth == "username"
            ? new UserIdentity((string)cfg["username"]!, System.Text.Encoding.UTF8.GetBytes((string?)cfg["password_env"] is string env ? Environment.GetEnvironmentVariable(env) ?? "" : ""))
            : new UserIdentity(new AnonymousIdentityToken());
        var session = await new DefaultSessionFactory(Telemetry).CreateAsync(app, new ConfiguredEndpoint(null, ep, EndpointConfiguration.Create(app)), false, $"erp-gw-{StationId}", 60000, identity, null, ct);
        var sub = new Subscription(session.DefaultSubscription) { PublishingInterval = (int?)cfg["publishing_ms"] ?? 1000, KeepAliveCount = 5, LifetimeCount = 60 };
        MonitoredItem Item(string node, Action<DataValue> on)
        {
            var mi = new MonitoredItem(sub.DefaultItem) { StartNodeId = NodeId.Parse(node), AttributeId = Attributes.Value, SamplingInterval = (int?)cfg["sampling_ms"] ?? -1, QueueSize = 100, DiscardOldest = false };
            mi.Notification += (item, _) => { foreach (var v in item.DequeueValues()) on(v); };
            return mi;
        }
        sub.AddItem(Item((string)cfg["counter_node"]!, OnCounter));
        if ((string?)cfg["run_node"] is string rn) sub.AddItem(Item(rn, OnRun));
        session.AddSubscription(sub);
        await sub.CreateAsync(ct);
        var bad = sub.MonitoredItems.Where(m => ServiceResult.IsBad(m.Status.Error)).Select(m => $"{m.StartNodeId}: {m.Status.Error}").ToList();
        if (bad.Count > 0) { await session.CloseAsync(ct); session.Dispose(); throw new InvalidOperationException("Không theo dõi được điểm " + string.Join("; ", bad)); }
        _session = session;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_session is null || !_session.Connected)
                {
                    if (_session is not null) { try { await _session.CloseAsync(ct); } catch (Exception) { } _session.Dispose(); _session = null; }
                    await ConnectAsync(ct);
                }
                lock (Aggregator)
                {
                    var hasRun = (string?)cfg["run_node"] is not null;
                    Aggregator.Sample(DateTime.UtcNow, _pending, hasRun ? _run : null, hasRun && _run is null);
                    _pending = 0;
                }
                LastError = null;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var code = ex is ServiceResultException sr ? sr.StatusCode : StatusCodes.Good;
                var cert = code == StatusCodes.BadCertificateUntrusted || code == StatusCodes.BadCertificateChainIncomplete || code == StatusCodes.BadSecurityChecksFailed;
                var user = code == StatusCodes.BadIdentityTokenRejected || code == StatusCodes.BadIdentityTokenInvalid || code == StatusCodes.BadUserAccessDenied || code == StatusCodes.BadUserSignatureInvalid;
                var hint = cert ? "chứng thư chưa được tin cậy — bấm Tin cậy chứng thư máy chủ ở ERP (Kết nối máy), và nhờ người quản trị máy tin cậy chứng thư của bộ thu. "
                    : user && ((string?)cfg["user_auth"] == "certificate") ? $"máy chủ không nhận chứng thư người dùng{(_userThumb is null ? "" : $" (dấu vân tay {_userThumb})")} — nhờ người quản trị máy chủ OPC UA thêm chứng thư này vào danh sách người dùng được phép. "
                    : user ? "máy chủ không nhận tên đăng nhập / mật khẩu. " : "";
                LastError = $"OPC UA {cfg["endpoint_url"]}: {hint}{ex.Message}";
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ContinueWith(_ => { });
            }
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ContinueWith(_ => { });
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_session is null) return;
        try { await _session.CloseAsync(); } catch (Exception) { }
        _session.Dispose();
    }
}
