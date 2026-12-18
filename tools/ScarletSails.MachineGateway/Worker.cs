using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace ScarletSails.MachineGateway;

public sealed class GatewayOptions
{
    /// <summary>Địa chỉ ERP, ví dụ https://erp.congty.vn.</summary>
    public string ErpUrl { get; set; } = "";
    /// <summary>Mã bộ thu do ERP cấp (Điều hành xưởng, thẻ Kết nối máy). Nên đặt bằng biến môi trường Gateway__Token, không ghi vào tệp.</summary>
    public string Token { get; set; } = "";
    /// <summary>Thư mục hàng đợi trên đĩa.</summary>
    public string DataDir { get; set; } = "data";
    /// <summary>Bao nhiêu giây gửi một lần (phút đang chạy dở cũng gửi để màn hình xưởng thấy gần ngay).</summary>
    public int FlushSeconds { get; set; } = 15;
    /// <summary>Bao nhiêu giây lấy lại cấu hình máy (và danh sách chứng thư đã tin cậy) từ ERP.</summary>
    public int ConfigRefreshSeconds { get; set; } = 300;
    /// <summary>Số dòng tối đa của hàng đợi trên đĩa; 0 = không giới hạn (đến khi đầy đĩa).</summary>
    public int MaxQueueItems { get; set; }
    /// <summary>Hàng đợi đầy: drop_oldest (bỏ dòng cũ nhất) hoặc drop_newest (bỏ dòng mới).</summary>
    public string QueueFullPolicy { get; set; } = "drop_oldest";
}

/// <summary>
/// Vòng chạy của bộ thu: lấy cấu hình các máy từ ERP, mở mỗi máy một trình đọc, định kỳ đưa phút đã hết vào hàng đợi trên đĩa rồi gửi ERP;
/// ERP không trả lời thì giữ hàng đợi, gửi bù khi có mạng (ERP thay số của phút đã có, không cộng hai lần).
/// </summary>
public sealed class Worker(IOptions<GatewayOptions> options, ILogger<Worker> log) : BackgroundService
{
    private readonly GatewayOptions _o = options.Value;
    private readonly Dictionary<int, (string Key, ILinkDriver Driver, CancellationTokenSource Cts, Task Task)> _links = [];
    private Dictionary<int, decimal> _odometers = [];
    private static readonly string Version = typeof(Worker).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_o.ErpUrl) || string.IsNullOrWhiteSpace(_o.Token))
        {
            log.LogError("Thiếu Gateway:ErpUrl hoặc Gateway:Token (đặt biến môi trường Gateway__ErpUrl, Gateway__Token).");
            return;
        }
        using var http = new HttpClient { BaseAddress = new Uri(_o.ErpUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.Add("X-Gateway-Token", _o.Token);
        http.DefaultRequestHeaders.Add("User-Agent", "ScarletSails-MachineGateway/" + Version);
        var queue = new DiskQueue(_o.DataDir) { MaxItems = Math.Max(0, _o.MaxQueueItems), DropOldest = _o.QueueFullPolicy != "drop_newest" };
        var odoPath = Path.Combine(_o.DataDir, "odometer.json");
        _odometers = File.Exists(odoPath) ? JsonSerializer.Deserialize<Dictionary<int, decimal>>(File.ReadAllText(odoPath)) ?? [] : [];
        var nextConfig = DateTime.MinValue;
        log.LogInformation("Bộ thu số liệu {Version} chạy, gửi về {Erp}, hàng đợi {Dir}.", Version, _o.ErpUrl, Path.GetFullPath(_o.DataDir));
        while (!ct.IsCancellationRequested)
        {
            if (DateTime.UtcNow >= nextConfig)
            {
                try { await ApplyConfigAsync(http, ct); nextConfig = DateTime.UtcNow.AddSeconds(Math.Max(5, _o.ConfigRefreshSeconds)); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogWarning("Chưa lấy được cấu hình từ ERP: {Msg}", ex.Message); nextConfig = DateTime.UtcNow.AddSeconds(30); }
            }
            var now = DateTime.UtcNow;
            var items = new List<DiskQueue.Item>();
            foreach (var (station, l) in _links)
            {
                (List<MinuteOut> Minutes, List<StateOut> States) closed;
                decimal odo;
                lock (l.Driver.Aggregator) { closed = l.Driver.Aggregator.TakeClosed(now); odo = l.Driver.Aggregator.Odometer; }
                items.AddRange(closed.States.Select(s => new DiskQueue.Item(station, null, s)));
                items.AddRange(closed.Minutes.Select(m => new DiskQueue.Item(station, m, null)));
                // Số cộng dồn kèm mốc thời gian mỗi lần gửi: ERP lấy số lúc kết thúc trừ số lúc bắt đầu lượt làm.
                items.Add(new DiskQueue.Item(station, null, null, new SampleOut(now, decimal.Round(odo, 3))));
                _odometers[station] = odo;
            }
            queue.Add(items);
            if (_links.Count > 0) File.WriteAllText(odoPath, JsonSerializer.Serialize(_odometers));
            try { await SendAsync(http, queue, now, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogWarning("Chưa gửi được ERP ({Count} dòng đang chờ): {Msg}", queue.Count, ex.Message); }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _o.FlushSeconds)), ct).ContinueWith(_ => { });
        }
        foreach (var l in _links.Values) { l.Cts.Cancel(); await l.Driver.DisposeAsync(); }
    }

    private async Task ApplyConfigAsync(HttpClient http, CancellationToken ct)
    {
        var cfg = await http.GetFromJsonAsync<JsonObject>("api/gateway/config", ct) ?? throw new InvalidOperationException("ERP trả cấu hình rỗng.");
        // Chứng thư máy chủ OPC UA người quản trị đã bấm Tin cậy ở ERP.
        if (cfg["trusted_certs"] is JsonArray tc && OpcUaLink.Trust(_o.DataDir, tc.Select(x => x?.ToString() ?? "")) is > 0 and var moved)
            log.LogInformation("Đã tin cậy {N} chứng thư máy chủ OPC UA.", moved);
        var want = new Dictionary<int, (string Key, string Protocol, JsonObject Config)>();
        foreach (var l in cfg["links"]?.AsArray() ?? [])
        {
            var o = l!.AsObject();
            var station = (int)o["station_id"]!;
            want[station] = (o.ToJsonString(), (string)o["protocol"]!, o["config"]!.AsObject());
        }
        foreach (var station in _links.Keys.Where(k => !want.TryGetValue(k, out var w) || w.Key != _links[k].Key).ToList())
        {
            var old = _links[station];
            old.Cts.Cancel();
            await old.Driver.DisposeAsync();
            _links.Remove(station);
            log.LogInformation("Thôi đọc máy của trạm {Station}.", station);
        }
        foreach (var (station, w) in want.Where(w => !_links.ContainsKey(w.Key)))
        {
            ILinkDriver d = w.Protocol switch
            {
                "modbus" => new ModbusLink(station, (JsonObject)w.Config.DeepClone()),
                "mqtt" => new MqttLink(station, (JsonObject)w.Config.DeepClone()),
                "opcua" => new OpcUaLink(station, (JsonObject)w.Config.DeepClone(), _o.DataDir),
                _ => throw new InvalidOperationException($"Giao thức {w.Protocol} chưa hỗ trợ."),
            };
            var cts = new CancellationTokenSource();
            if (_odometers.TryGetValue(station, out var odo)) d.Aggregator.Odometer = odo;
            _links[station] = (w.Key, d, cts, Task.Run(() => d.RunAsync(cts.Token)));
            log.LogInformation("Đọc máy của trạm {Station} qua {Protocol} {Host}.", station, w.Protocol, w.Config["host"]);
        }
    }

    private async Task SendAsync(HttpClient http, DiskQueue queue, DateTime now, CancellationToken ct)
    {
        var items = queue.Peek(5000);
        var stations = items.Select(i => i.StationId).Concat(_links.Keys).Where(s => s > 0).Distinct().ToList();
        var links = stations.Select(s =>
        {
            var mine = items.Where(i => i.StationId == s).ToList();
            var minutes = mine.Where(i => i.Minute is not null).Select(i => i.Minute!).ToList();
            if (_links.TryGetValue(s, out var l))
            {
                MinuteOut? cur;
                lock (l.Driver.Aggregator) cur = l.Driver.Aggregator.Current(now);
                if (cur is not null) minutes.Add(cur);
            }
            return new
            {
                station_id = s, minutes, states = mine.Where(i => i.State is not null).Select(i => i.State!).ToList(), samples = mine.Where(i => i.Sample is not null).Select(i => i.Sample!).ToList(),
                error = _links.TryGetValue(s, out var x) ? x.Driver.LastError : null,
            };
        }).ToList();
        if (links.Count == 0) return;
        using var res = await http.PostAsJsonAsync("api/gateway/data", new
        {
            version = Version, buffered = items.Count, dropped = queue.Dropped, quarantined = queue.QuarantineCount,
            own_cert = OpcUaLink.Own(_o.DataDir), rejected_certs = OpcUaLink.Rejected(_o.DataDir), user_cert = OpcUaLink.UserCert(_o.DataDir), links,
        }, ct);
        if (res.IsSuccessStatusCode) { queue.Remove(items.Count); return; }
        var body = await res.Content.ReadAsStringAsync(ct);
        // ERP từ chối vì dữ liệu sai: cách ly lô này để các lô sau còn gửi được (mất mạng, ERP lỗi 5xx, sai mã thì giữ lại gửi sau).
        if ((int)res.StatusCode is 400 or 413 or 422)
        {
            queue.Quarantine(items.Count, $"{(int)res.StatusCode}: {(body.Length > 300 ? body[..300] : body)}");
            log.LogError("ERP từ chối {N} dòng ({Code}): đã chuyển vào quarantine.jsonl. {Body}", items.Count, (int)res.StatusCode, body);
            return;
        }
        throw new HttpRequestException($"ERP trả {(int)res.StatusCode}: {(body.Length > 300 ? body[..300] : body)}");
    }
}
