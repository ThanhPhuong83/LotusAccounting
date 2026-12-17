using System.Buffers.Binary;
using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using MQTTnet;
using MQTTnet.Formatter;

namespace ScarletSails.MachineGateway;

/// <summary>Một máy đang đọc: mỗi lần đọc đưa số đếm tăng thêm và tín hiệu chạy (nếu có) vào bộ gộp phút.</summary>
public interface ILinkDriver : IAsyncDisposable
{
    int StationId { get; }
    string? LastError { get; }
    MinuteAggregator Aggregator { get; }
    Task RunAsync(CancellationToken ct);
}

/// <summary>Đọc Modbus TCP (mã hàm 01, 02, 03, 04) — đủ cho bộ đếm và tín hiệu chạy của PLC, bộ đếm điện tử.</summary>
public sealed class ModbusTcp(string host, int port, byte unit) : IDisposable
{
    private TcpClient? _client;
    private NetworkStream? _stream;
    private ushort _tid;

    private async Task<NetworkStream> StreamAsync(CancellationToken ct)
    {
        if (_client is { Connected: true } && _stream is not null) return _stream;
        Dispose();
        _client = new TcpClient { NoDelay = true, ReceiveTimeout = 3000, SendTimeout = 3000 };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        await _client.ConnectAsync(host, port, cts.Token);
        _stream = _client.GetStream();
        return _stream;
    }

    private async Task<byte[]> CallAsync(byte fn, ushort address, ushort count, CancellationToken ct)
    {
        var s = await StreamAsync(ct);
        var tid = ++_tid;
        var req = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(0), tid);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(4), 6);
        req[6] = unit; req[7] = fn;
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(8), address);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(10), count);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await s.WriteAsync(req, cts.Token);
            var head = new byte[7];
            await s.ReadExactlyAsync(head, cts.Token);
            var len = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(4));
            if (len is < 2 or > 260) throw new IOException("Phản hồi Modbus sai độ dài.");
            var body = new byte[len - 1];
            await s.ReadExactlyAsync(body, cts.Token);
            if (BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(0)) != tid) throw new IOException("Phản hồi Modbus không khớp yêu cầu.");
            if ((body[0] & 0x80) != 0) throw new IOException($"Thiết bị báo lỗi Modbus mã {body[1]} (địa chỉ {address}).");
            return body[2..];
        }
        catch { Dispose(); throw; }
    }

    public async Task<ushort[]> ReadRegistersAsync(bool input, ushort address, ushort count, CancellationToken ct)
    {
        var d = await CallAsync(input ? (byte)4 : (byte)3, address, count, ct);
        if (d.Length < count * 2) throw new IOException("Phản hồi Modbus thiếu dữ liệu.");
        return [.. Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(i * 2)))];
    }

    public async Task<bool> ReadBitAsync(bool discrete, ushort address, CancellationToken ct)
    {
        var d = await CallAsync(discrete ? (byte)2 : (byte)1, address, 1, ct);
        return d.Length > 0 && (d[0] & 1) == 1;
    }

    public void Dispose()
    {
        _stream?.Dispose(); _client?.Dispose();
        _stream = null; _client = null;
    }
}

public sealed class ModbusLink : ILinkDriver
{
    private readonly JsonObject _cfg;
    private readonly ModbusTcp _mb;
    private decimal? _last;

    public ModbusLink(int stationId, JsonObject cfg)
    {
        StationId = stationId;
        _cfg = cfg;
        _mb = new ModbusTcp((string)cfg["host"]!, (int)cfg["port"]!, (byte)(int)cfg["unit_id"]!);
        Aggregator = new MinuteAggregator((int?)cfg["idle_seconds"] ?? 60);
    }

    public int StationId { get; }
    public string? LastError { get; private set; }
    public MinuteAggregator Aggregator { get; }

    public async Task RunAsync(CancellationToken ct)
    {
        var poll = TimeSpan.FromMilliseconds((int?)_cfg["poll_ms"] ?? 1000);
        var c = _cfg["counter"]!.AsObject();
        var words = (int)c["words"]!;
        var max = words == 2 ? uint.MaxValue : ushort.MaxValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var regs = await _mb.ReadRegistersAsync((string)c["area"]! == "input", (ushort)(int)c["address"]!, (ushort)words, ct);
                decimal value = words == 1 ? regs[0] : (string)c["word_order"]! == "little" ? ((uint)regs[1] << 16) | regs[0] : ((uint)regs[0] << 16) | regs[1];
                bool? run = null;
                if (_cfg["run"] is JsonObject r)
                {
                    var area = (string)r["area"]!;
                    var addr = (ushort)(int)r["address"]!;
                    var on = area is "coil" or "discrete" ? await _mb.ReadBitAsync(area == "discrete", addr, ct)
                        : ((await _mb.ReadRegistersAsync(area == "input", addr, 1, ct))[0] >> ((int?)r["bit"] ?? 0) & 1) == 1;
                    run = on == (((int?)r["run_value"] ?? 1) == 1);
                }
                var delta = _last is decimal p ? Counter.Delta(p, value, (string?)c["reset"] ?? "rollover", (decimal?)c["max"] ?? max) : 0;
                _last = value;
                lock (Aggregator) Aggregator.Sample(DateTime.UtcNow, delta, run);
                LastError = null;
            }
            catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                LastError = $"Modbus {_cfg["host"]}:{_cfg["port"]}: {ex.Message}";
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ContinueWith(_ => { });
            }
            await Task.Delay(poll, ct).ContinueWith(_ => { });
        }
    }

    public ValueTask DisposeAsync() { _mb.Dispose(); return ValueTask.CompletedTask; }
}

/// <summary>Nhận số từ máy chủ MQTT: chủ đề bộ đếm (số cộng dồn hoặc số tăng thêm, có thể nằm trong một trường JSON) và chủ đề trạng thái chạy.</summary>
public sealed class MqttLink : ILinkDriver
{
    private readonly JsonObject _cfg;
    private readonly IMqttClient _client;
    private decimal _pending;
    private decimal? _lastTotal;
    private bool? _run;

    public MqttLink(int stationId, JsonObject cfg)
    {
        StationId = stationId;
        _cfg = cfg;
        _client = new MqttClientFactory().CreateMqttClient();
        Aggregator = new MinuteAggregator((int?)cfg["idle_seconds"] ?? 60);
        _client.ApplicationMessageReceivedAsync += e =>
        {
            OnMessage(e.ApplicationMessage.Topic, e.ApplicationMessage.ConvertPayloadToString());
            return Task.CompletedTask;
        };
    }

    public int StationId { get; }
    public string? LastError { get; private set; }
    public MinuteAggregator Aggregator { get; }

    private static string? Field(string payload, string? field)
    {
        if (field is null) return payload.Trim();
        try { return JsonNode.Parse(payload)?[field]?.ToString(); } catch (JsonException) { return null; }
    }

    private void OnMessage(string topic, string payload)
    {
        lock (Aggregator)
        {
            if (topic == (string?)_cfg["counter_topic"] && decimal.TryParse(Field(payload, (string?)_cfg["counter_field"]), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0)
            {
                if ((string?)_cfg["counter_mode"] == "delta") _pending += v;
                else { if (_lastTotal is decimal p) _pending += Counter.Delta(p, v, (string?)_cfg["counter_reset"] ?? "positive", (decimal?)_cfg["counter_max"] ?? 0); _lastTotal = v; }
            }
            if (topic == (string?)_cfg["run_topic"] && Field(payload, (string?)_cfg["run_field"]) is string s)
                _run = (_cfg["run_values"] as JsonArray)?.Any(x => string.Equals(x?.ToString(), s, StringComparison.OrdinalIgnoreCase)) ?? s == "1";
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_client.IsConnected)
                {
                    var b = new MqttClientOptionsBuilder().WithTcpServer((string)_cfg["host"]!, (int)_cfg["port"]!).WithProtocolVersion(MqttProtocolVersion.V311)
                        .WithClientId($"erp-gw-{Environment.MachineName}-{StationId}").WithCleanSession();
                    if ((string?)_cfg["username"] is string u) b = b.WithCredentials(u, (string?)_cfg["password_env"] is string env ? Environment.GetEnvironmentVariable(env) ?? "" : "");
                    if ((bool?)_cfg["tls"] == true) b = b.WithTlsOptions(o => o.UseTls());
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(10));
                    await _client.ConnectAsync(b.Build(), cts.Token);
                    var sub = new MqttClientFactory().CreateSubscribeOptionsBuilder().WithTopicFilter((string)_cfg["counter_topic"]!);
                    if ((string?)_cfg["run_topic"] is string rt) sub = sub.WithTopicFilter(rt);
                    await _client.SubscribeAsync(sub.Build(), ct);
                }
                lock (Aggregator)
                {
                    var hasRun = (string?)_cfg["run_topic"] is not null;
                    Aggregator.Sample(DateTime.UtcNow, _pending, hasRun ? _run : null, hasRun && _run is null);
                    _pending = 0;
                }
                LastError = null;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                LastError = $"MQTT {_cfg["host"]}:{_cfg["port"]}: {ex.Message}";
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ContinueWith(_ => { });
            }
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ContinueWith(_ => { });
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { if (_client.IsConnected) await _client.DisconnectAsync(); } catch (Exception) { }
        _client.Dispose();
    }
}
