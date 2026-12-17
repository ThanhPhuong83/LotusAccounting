namespace ScarletSails.Erp.Api.Domain;

/// <summary>Việc cần làm với lần dừng máy sau khi nhận tín hiệu chạy / dừng (277).</summary>
public abstract record MachineAction
{
    /// <summary>Máy chạy lại: đóng lần dừng đang mở do máy báo.</summary>
    public sealed record CloseOpen(DateTime At) : MachineAction;
    /// <summary>Dừng rồi chạy lại trong cùng một lần nhận (bộ thu gửi bù): ghi một lần dừng đã kết thúc.</summary>
    public sealed record AddClosed(DateTime Start, DateTime End) : MachineAction;
    /// <summary>Máy đang dừng đã quá ngưỡng: mở lần dừng từ lúc dừng.</summary>
    public sealed record Open(DateTime Start) : MachineAction;
}

/// <summary>
/// Tự ghi dừng máy từ tín hiệu (277): dừng ngắn hơn ngưỡng là dừng vặt (tính vào hiệu suất, không thành lần dừng); dừng quá ngưỡng thì ghi lần dừng từ lúc
/// máy dừng, công nhân chọn lý do; máy chạy lại thì đóng lần dừng do máy mở. Lần dừng trạm đã bấm thì để trạm tự kết thúc.
/// </summary>
public static class MachineRules
{
    public sealed record State(DateTime? StopSince, DateTime? LastStateAt, bool HasOpenMachineDown, bool HasOpenStationDown);

    public static (List<MachineAction> Actions, DateTime? StopSince, DateTime? LastStateAt, string? LastState) Apply(
        State s, IEnumerable<(DateTime At, string State)> events, int minStopSeconds, DateTime now)
    {
        var actions = new List<MachineAction>();
        var stopSince = s.StopSince;
        var lastAt = s.LastStateAt;
        string? last = null;
        var openMachine = s.HasOpenMachineDown;
        foreach (var e in events.Where(e => s.LastStateAt is null || e.At > s.LastStateAt).OrderBy(e => e.At))
        {
            lastAt = e.At; last = e.State;
            if (e.State == "stop") { stopSince ??= e.At; continue; }
            if (stopSince is DateTime since)
            {
                if (openMachine) { actions.Add(new MachineAction.CloseOpen(e.At)); openMachine = false; }
                else if (!s.HasOpenStationDown && (e.At - since).TotalSeconds >= minStopSeconds) actions.Add(new MachineAction.AddClosed(since, e.At));
            }
            stopSince = null;
        }
        if (stopSince is DateTime st && !openMachine && !s.HasOpenStationDown && (now - st).TotalSeconds >= minStopSeconds)
            actions.Add(new MachineAction.Open(st));
        return (actions, stopSince, lastAt, last);
    }
}
