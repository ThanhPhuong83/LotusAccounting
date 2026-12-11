namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một lần điều chuyển tài sản giữa các bộ phận.</summary>
public sealed record UsageTransfer(DateTime Date, string? From, string? To, string? Reason);

/// <summary>
/// Một dòng của sổ theo dõi tài sản tại nơi sử dụng: <paramref name="Kind"/> = start (đưa vào sử dụng), transfer_in (nhận điều chuyển),
/// transfer_out (điều chuyển đi), disposal (ghi giảm / thanh lý). <paramref name="Other"/>: bộ phận bên kia của lần điều chuyển.
/// </summary>
public sealed record UsageEvent(string? Department, bool Increase, DateTime Date, string Kind, string? Other, string? Reason);

/// <summary>
/// Sổ theo dõi TSCĐ và công cụ dụng cụ tại nơi sử dụng (mẫu S22-DN): bộ phận của tài sản tại một ngày suy ra từ lịch sử điều chuyển
/// (trước lần điều chuyển đầu tiên là bộ phận cũ của lần đó; sau mỗi lần là bộ phận mới); bộ phận trống = "(Chưa ghi bộ phận)" ở báo cáo.
/// </summary>
public static class AssetUsage
{
    public static string? Clean(string? department) => string.IsNullOrWhiteSpace(department) ? null : department.Trim();

    public static string? DepartmentAt(string? current, IReadOnlyCollection<UsageTransfer> transfers, DateTime date)
    {
        if (transfers.Count == 0) return Clean(current);
        var sorted = transfers.OrderBy(t => t.Date).ToList();
        var last = sorted.LastOrDefault(t => t.Date.Date <= date.Date);
        return Clean(last is null ? sorted[0].From : last.To);
    }

    /// <summary>Các lần ghi tăng / ghi giảm tại bộ phận trong khoảng ngày [from, to].</summary>
    public static List<UsageEvent> Events(DateTime start, DateTime? disposal, string? current, IReadOnlyCollection<UsageTransfer> transfers,
        DateTime from, DateTime to)
    {
        bool In(DateTime d) => d.Date >= from.Date && d.Date <= to.Date;
        var list = new List<UsageEvent>();
        var sorted = transfers.OrderBy(t => t.Date).ToList();
        if (In(start))
            list.Add(new(Clean(sorted.Count > 0 ? sorted[0].From : current), true, start.Date, "start", null, null));
        foreach (var t in sorted.Where(t => In(t.Date) && (disposal is null || t.Date.Date <= disposal.Value.Date)))
        {
            var (f, d) = (Clean(t.From), Clean(t.To));
            if (f == d) continue;
            list.Add(new(f, false, t.Date.Date, "transfer_out", d, t.Reason));
            list.Add(new(d, true, t.Date.Date, "transfer_in", f, t.Reason));
        }
        if (disposal is DateTime dd && In(dd))
            list.Add(new(DepartmentAt(current, sorted, dd), false, dd.Date, "disposal", null, null));
        return list;
    }
}
