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
/// </summary>
public sealed class OpcUaLink(int stationId, JsonObject cfg, string dataDir) : ILinkDriver
{
    private ISession? _session;
    private static readonly ITelemetryContext Telemetry = DefaultTelemetry.Create(_ => { });
    private decimal _pending;
    private decimal? _lastTotal;
    private bool? _run;

    public int StationId { get; } = stationId;
    public string? LastError { get; private set; }
    public MinuteAggregator Aggregator { get; } = new((int?)cfg["idle_seconds"] ?? 60);

    private static readonly SemaphoreSlim AppLock = new(1, 1);
    private static ApplicationConfiguration? _app;

    /// <summary>Cấu hình ứng dụng OPC UA dùng chung cho mọi máy của bộ thu (một chứng thư).</summary>
    private static string Pki(string dataDir) => Path.Combine(Path.GetFullPath(dataDir), "pki");

    public sealed record CertInfo(string Thumbprint, string Subject, DateTime NotAfter);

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
        var identity = (string?)cfg["username"] is string u
            ? new UserIdentity(u, System.Text.Encoding.UTF8.GetBytes((string?)cfg["password_env"] is string env ? Environment.GetEnvironmentVariable(env) ?? "" : ""))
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
                var cert = ex is ServiceResultException sr && (sr.StatusCode == StatusCodes.BadCertificateUntrusted || sr.StatusCode == StatusCodes.BadCertificateChainIncomplete || sr.StatusCode == StatusCodes.BadSecurityChecksFailed);
                LastError = $"OPC UA {cfg["endpoint_url"]}: {(cert ? "chứng thư chưa được tin cậy — bấm Tin cậy chứng thư máy chủ ở ERP (Kết nối máy), và nhờ người quản trị máy tin cậy chứng thư của bộ thu. " : "")}{ex.Message}";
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
