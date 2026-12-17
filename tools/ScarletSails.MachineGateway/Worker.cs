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
    public int ConfigRefreshMinutes { get; set; } = 5;
}

/// <summary>
/// Vòng chạy của bộ thu: lấy cấu hình các máy từ ERP, mở mỗi máy một trình đọc, định kỳ đưa phút đã hết vào hàng đợi trên đĩa rồi gửi ERP;
/// ERP không trả lời thì giữ hàng đợi, gửi bù khi có mạng (ERP thay số của phút đã có, không cộng hai lần).
/// </summary>
public sealed class Worker(IOptions<GatewayOptions> options, ILogger<Worker> log) : BackgroundService
{
    private readonly GatewayOptions _o = options.Value;
    private readonly Dictionary<int, (string Key, ILinkDriver Driver, CancellationTokenSource Cts, Task Task)> _links = [];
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
        var queue = new DiskQueue(_o.DataDir);
        var nextConfig = DateTime.MinValue;
        log.LogInformation("Bộ thu số liệu {Version} chạy, gửi về {Erp}, hàng đợi {Dir}.", Version, _o.ErpUrl, Path.GetFullPath(_o.DataDir));
        while (!ct.IsCancellationRequested)
        {
            if (DateTime.UtcNow >= nextConfig)
            {
                try { await ApplyConfigAsync(http, ct); nextConfig = DateTime.UtcNow.AddMinutes(_o.ConfigRefreshMinutes); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogWarning("Chưa lấy được cấu hình từ ERP: {Msg}", ex.Message); nextConfig = DateTime.UtcNow.AddSeconds(30); }
            }
            var now = DateTime.UtcNow;
            var items = new List<DiskQueue.Item>();
            foreach (var (station, l) in _links)
            {
                (List<MinuteOut> Minutes, List<StateOut> States) closed;
                lock (l.Driver.Aggregator) closed = l.Driver.Aggregator.TakeClosed(now);
                items.AddRange(closed.States.Select(s => new DiskQueue.Item(station, null, s)));
                items.AddRange(closed.Minutes.Select(m => new DiskQueue.Item(station, m, null)));
            }
            queue.Add(items);
            try { await SendAsync(http, queue, now, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogWarning("Chưa gửi được ERP ({Count} dòng đang chờ): {Msg}", queue.Count, ex.Message); }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _o.FlushSeconds)), ct).ContinueWith(_ => { });
        }
        foreach (var l in _links.Values) { l.Cts.Cancel(); await l.Driver.DisposeAsync(); }
    }

    private async Task ApplyConfigAsync(HttpClient http, CancellationToken ct)
    {
        var cfg = await http.GetFromJsonAsync<JsonObject>("api/gateway/config", ct) ?? throw new InvalidOperationException("ERP trả cấu hình rỗng.");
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
                _ => throw new InvalidOperationException($"Giao thức {w.Protocol} chưa hỗ trợ."),
            };
            var cts = new CancellationTokenSource();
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
            return new { station_id = s, minutes, states = mine.Where(i => i.State is not null).Select(i => i.State!).ToList(), error = _links.TryGetValue(s, out var x) ? x.Driver.LastError : null };
        }).ToList();
        if (links.Count == 0) return;
        using var res = await http.PostAsJsonAsync("api/gateway/data", new { version = Version, buffered = items.Count, links }, ct);
        if (res.IsSuccessStatusCode) { queue.Remove(items.Count); return; }
        var body = await res.Content.ReadAsStringAsync(ct);
        throw new HttpRequestException($"ERP trả {(int)res.StatusCode}: {(body.Length > 300 ? body[..300] : body)}");
    }
}
