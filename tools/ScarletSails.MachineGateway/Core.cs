using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScarletSails.MachineGateway;

/// <summary>Số liệu một phút của một máy: số đếm tăng thêm, số giây máy chạy.</summary>
public sealed record MinuteOut(
    [property: JsonPropertyName("minute")] DateTime Minute,
    [property: JsonPropertyName("counts")] decimal Counts,
    [property: JsonPropertyName("run_seconds")] int RunSeconds);

/// <summary>Lúc máy chuyển chạy / dừng.</summary>
public sealed record StateOut(
    [property: JsonPropertyName("at")] DateTime At,
    [property: JsonPropertyName("state")] string State);

public static class Counter
{
    /// <summary>Số đếm tăng thêm giữa hai lần đọc bộ đếm cộng dồn. Số nhỏ đi: gần giá trị lớn nhất rồi về gần 0 là quay vòng; còn lại là bộ đếm bị đặt lại về 0.</summary>
    public static decimal Delta(decimal previous, decimal current, decimal max)
    {
        if (current >= previous) return current - previous;
        return previous > max * 0.9m && current < max * 0.1m ? current + (max - previous + 1) : current;
    }
}

/// <summary>
/// Gộp mẫu đọc của một máy theo phút (giờ UTC): cộng số đếm, cộng thời gian chạy theo từng đoạn giữa hai lần đọc (chia đúng qua ranh giới phút), ghi lúc chuyển chạy / dừng.
/// Máy không có tín hiệu chạy: coi là chạy khi bộ đếm còn tăng trong <c>idleSeconds</c> giây; dừng tính từ lần đếm cuối.
/// </summary>
public sealed class MinuteAggregator(int idleSeconds)
{
    private readonly SortedDictionary<DateTime, (decimal Counts, double Run)> _buckets = [];
    private readonly List<StateOut> _states = [];
    private DateTime? _lastAt;
    private bool? _running;
    private DateTime? _lastCountAt;

    private static DateTime Minute(DateTime t) => new(t.Ticks / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute, DateTimeKind.Utc);

    public bool? Running => _running;

    public void Sample(DateTime at, decimal delta, bool? runSignal)
    {
        at = DateTime.SpecifyKind(at, DateTimeKind.Utc);
        if (_lastAt is DateTime prev && at < prev) return;
        if (delta > 0) _lastCountAt = at;
        var running = runSignal ?? (_lastCountAt is DateTime c && (at - c).TotalSeconds <= idleSeconds);
        Advance(at);
        var m = Minute(at);
        var b = _buckets.GetValueOrDefault(m);
        _buckets[m] = (b.Counts + delta, b.Run);
        if (_running != running)
        {
            // Không có tín hiệu chạy: máy dừng từ lần đếm cuối, không phải lúc phát hiện.
            var when = !running && runSignal is null && _lastCountAt is DateTime lc && lc < at ? lc : at;
            _states.Add(new StateOut(when, running ? "run" : "stop"));
            _running = running;
        }
    }

    /// <summary>Cộng thời gian chạy từ lần đọc trước đến <paramref name="now"/>.</summary>
    public void Advance(DateTime now)
    {
        now = DateTime.SpecifyKind(now, DateTimeKind.Utc);
        if (_lastAt is DateTime prev && now > prev && _running == true)
        {
            var t = prev;
            while (t < now)
            {
                var m = Minute(t);
                var end = m.AddMinutes(1) < now ? m.AddMinutes(1) : now;
                var b = _buckets.GetValueOrDefault(m);
                _buckets[m] = (b.Counts, b.Run + (end - t).TotalSeconds);
                t = end;
            }
        }
        if (_lastAt is null || now > _lastAt) _lastAt = now;
    }

    /// <summary>Lấy các phút đã hết (trước phút của <paramref name="now"/>) và các lần chuyển trạng thái; xoá khỏi bộ gộp.</summary>
    public (List<MinuteOut> Minutes, List<StateOut> States) TakeClosed(DateTime now)
    {
        Advance(now);
        var cur = Minute(DateTime.SpecifyKind(now, DateTimeKind.Utc));
        var closed = _buckets.Where(b => b.Key < cur).Select(b => Out(b.Key, b.Value)).ToList();
        foreach (var m in closed) _buckets.Remove(m.Minute);
        var states = _states.ToList();
        _states.Clear();
        return (closed, states);
    }

    /// <summary>Phút đang chạy dở (gửi để màn hình xưởng thấy gần ngay; phút hết sẽ gửi số đủ thay vào).</summary>
    public MinuteOut? Current(DateTime now)
    {
        var cur = Minute(DateTime.SpecifyKind(now, DateTimeKind.Utc));
        return _buckets.TryGetValue(cur, out var b) ? Out(cur, b) : null;
    }

    private static MinuteOut Out(DateTime m, (decimal Counts, double Run) b) => new(m, decimal.Round(b.Counts, 3), (int)Math.Min(60, Math.Round(b.Run)));
}

/// <summary>Hàng đợi trên đĩa (mỗi dòng một JSON): phút đã hết và lần chuyển trạng thái chờ gửi; mất mạng, tắt máy không mất số.</summary>
public sealed class DiskQueue
{
    public sealed record Item(
        [property: JsonPropertyName("station_id")] int StationId,
        [property: JsonPropertyName("minute")] MinuteOut? Minute,
        [property: JsonPropertyName("state")] StateOut? State);

    private readonly string _path;
    private readonly Lock _lock = new();
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public DiskQueue(string dir)
    {
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "queue.jsonl");
    }

    public void Add(IEnumerable<Item> items)
    {
        var lines = items.Select(i => JsonSerializer.Serialize(i, Json)).ToList();
        if (lines.Count == 0) return;
        lock (_lock) File.AppendAllLines(_path, lines);
    }

    public int Count { get { lock (_lock) return File.Exists(_path) ? File.ReadLines(_path).Count(l => l.Length > 0) : 0; } }

    public List<Item> Peek(int max)
    {
        lock (_lock)
        {
            if (!File.Exists(_path)) return [];
            var r = new List<Item>();
            foreach (var l in File.ReadLines(_path).Where(l => l.Length > 0).Take(max))
                try { if (JsonSerializer.Deserialize<Item>(l) is { } i) r.Add(i); } catch (JsonException) { r.Add(new Item(0, null, null)); }
            return r;
        }
    }

    /// <summary>Bỏ <paramref name="n"/> dòng đầu (đã gửi xong).</summary>
    public void Remove(int n)
    {
        lock (_lock)
        {
            if (!File.Exists(_path)) return;
            var rest = File.ReadLines(_path).Where(l => l.Length > 0).Skip(n).ToList();
            var tmp = _path + ".tmp";
            File.WriteAllLines(tmp, rest);
            File.Move(tmp, _path, true);
        }
    }
}
