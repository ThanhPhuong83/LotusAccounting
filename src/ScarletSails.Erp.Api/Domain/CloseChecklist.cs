using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Lịch ngày làm việc của danh mục khoá sổ: ngày trong tuần (T2..CN, '1' = làm việc) trừ ngày nghỉ lễ của đơn vị.</summary>
public sealed class CloseCalendar(string workDays, IEnumerable<DateTime> holidays)
{
    private readonly HashSet<DateTime> holidays = holidays.Select(d => d.Date).ToHashSet();

    public bool IsWorkDay(DateTime d)
        => workDays[((int)d.DayOfWeek + 6) % 7] == '1' && !holidays.Contains(d.Date);

    /// <summary>Ngày làm việc gần nhất không sau <paramref name="d"/>.</summary>
    public DateTime OnOrBefore(DateTime d)
    {
        for (var i = 0; i < 400; i++, d = d.AddDays(-1)) if (IsWorkDay(d)) return d.Date;
        throw new ErpException("Lịch ngày làm việc không có ngày làm việc nào — kiểm tra ngày làm việc trong tuần và ngày nghỉ lễ.");
    }

    /// <summary>Ngày làm việc gần nhất không trước <paramref name="d"/>.</summary>
    public DateTime OnOrAfter(DateTime d)
    {
        for (var i = 0; i < 400; i++, d = d.AddDays(1)) if (IsWorkDay(d)) return d.Date;
        throw new ErpException("Lịch ngày làm việc không có ngày làm việc nào — kiểm tra ngày làm việc trong tuần và ngày nghỉ lễ.");
    }

    /// <summary>Đi <paramref name="n"/> ngày làm việc từ một ngày làm việc (âm = lùi).</summary>
    public DateTime AddWorkDays(DateTime d, int n)
    {
        var step = n < 0 ? -1 : 1;
        for (var k = 0; k < Math.Abs(n); k++)
        {
            d = d.AddDays(step);
            var guard = 0;
            while (!IsWorkDay(d))
            {
                d = d.AddDays(step);
                if (++guard > 400) throw new ErpException("Lịch ngày làm việc không có ngày làm việc nào — kiểm tra ngày làm việc trong tuần và ngày nghỉ lễ.");
            }
        }
        return d.Date;
    }
}

/// <summary>Cách tính hạn của một việc.</summary>
public sealed record CloseDueRule(string Mode, int Offset, int? Day, int Months);

/// <summary>Một việc trong danh mục kỳ (đủ để kiểm chuyển trạng thái).</summary>
public sealed record CloseTaskState(int Id, string Status, int? Owner, int? Approver, int? CompletedBy, string? LinkType, bool Auto, IReadOnlyList<int> Deps);

/// <summary>Người thao tác: id, có quyền quản lý danh mục (close.manage).</summary>
public sealed record CloseActor(int UserId, bool Manager);

public static class CloseChecklist
{
    public static readonly string[] Statuses = ["todo", "in_progress", "review", "done", "na"];
    public static readonly string[] Frequencies = ["monthly", "quarterly", "yearly"];
    public static readonly string[] Actions = ["start", "complete", "approve", "reject", "reopen", "na", "restore"];

    public static string StatusLabel(string s) => s switch
    {
        "todo" => "Chưa làm", "in_progress" => "Đang làm", "review" => "Chờ duyệt", "done" => "Hoàn thành", "na" => "Không áp dụng", _ => s,
    };

    /// <summary>Việc đã xong (không còn chặn việc sau / khoá sổ): hoàn thành hoặc không áp dụng.</summary>
    public static bool Finished(string status) => status is "done" or "na";

    /// <summary>
    /// Mục kiểm tra trước khoá sổ gắn được vào việc (mã mục của PeriodCloseCheck). Mục nghiệp vụ cuối kỳ gắn theo mã nghiệp vụ (link_type 'job').
    /// </summary>
    public static readonly (string Key, string Title)[] CheckLinks =
    [
        ("drafts", "Chứng từ trong tháng đã ghi sổ hết"),
        ("cost-recalc", "Đã tính lại giá xuất kho"),
        ("negative-stock", "Không có hàng tồn âm cuối tháng"),
        ("residual-value", "Không còn hàng hết số lượng mà còn giá trị"),
        ("stock-gl", "Tồn kho khớp sổ cái"),
        ("partner-gl", "Sổ chi tiết công nợ khớp sổ cái"),
        ("fx-book", "Tỷ giá ghi sổ đã khớp"),
        ("anomalies", "Không có dấu hiệu chứng từ bất thường"),
        ("intra", "Giao dịch nội bộ đã có đối ứng khớp"),
        ("construction", "Hợp đồng xây dựng đã ghi nhận theo phần hoàn thành"),
        ("previous-open", "Tháng trước đã khoá sổ"),
    ];

    /// <summary>Việc áp dụng cho tháng: hằng tháng; cuối quý = tháng 3, 6, 9, 12; cuối năm = tháng 12.</summary>
    public static bool Applies(string frequency, int month) => frequency switch
    {
        "monthly" => true,
        "quarterly" => month % 3 == 0,
        "yearly" => month == 12,
        _ => throw new ErpException("Tần suất không hợp lệ."),
    };

    /// <summary>
    /// Hạn của việc trong kỳ tháng <paramref name="month"/>/<paramref name="year"/>. workday: Offset ngày làm việc tính từ ngày làm việc cuối tháng
    /// (0 = ngày làm việc cuối tháng). calendar: ngày Day của tháng thứ Months sau kỳ (quá số ngày trong tháng → ngày cuối tháng), trùng ngày nghỉ thì
    /// lùi sang ngày làm việc kế tiếp.
    /// </summary>
    public static DateTime DueDate(CloseDueRule rule, int year, int month, CloseCalendar cal)
    {
        var monthEnd = new DateTime(year, month, 1).AddMonths(1).AddDays(-1);
        if (rule.Mode == "workday") return cal.AddWorkDays(cal.OnOrBefore(monthEnd), rule.Offset);
        if (rule.Mode != "calendar" || rule.Day is not int day) throw new ErpException("Cách tính hạn không hợp lệ.");
        var m = new DateTime(year, month, 1).AddMonths(rule.Months);
        var d = new DateTime(m.Year, m.Month, Math.Min(day, DateTime.DaysInMonth(m.Year, m.Month)));
        return cal.OnOrAfter(d);
    }

    public static void ValidateRule(CloseDueRule rule)
    {
        switch (rule.Mode)
        {
            case "workday":
                if (rule.Offset is < -31 or > 62) throw new ErpException("Số ngày làm việc so với cuối tháng phải trong khoảng -31 .. 62.");
                break;
            case "calendar":
                if (rule.Day is not (>= 1 and <= 31)) throw new ErpException("Ngày hạn phải từ 1 đến 31.");
                if (rule.Months is < 0 or > 12) throw new ErpException("Số tháng sau kỳ phải từ 0 đến 12.");
                break;
            default: throw new ErpException("Cách tính hạn không hợp lệ.");
        }
    }

    /// <summary>Mô tả cách tính hạn cho người dùng.</summary>
    public static string DueText(CloseDueRule rule) => rule.Mode == "calendar"
        ? $"Ngày {rule.Day} {(rule.Months == 0 ? "trong tháng" : rule.Months == 1 ? "tháng sau" : $"của tháng thứ {rule.Months} sau kỳ")}"
        : rule.Offset == 0 ? "Ngày làm việc cuối tháng"
        : rule.Offset > 0 ? $"{rule.Offset} ngày làm việc sau cuối tháng" : $"{-rule.Offset} ngày làm việc trước cuối tháng";

    /// <summary>Phụ thuộc không được tạo vòng; trả về thứ tự làm (việc trước đứng trước).</summary>
    public static List<int> Order(IReadOnlyDictionary<int, IReadOnlyList<int>> deps, Func<int, string> name)
    {
        var order = new List<int>();
        var state = new Dictionary<int, int>();
        void Visit(int id, Stack<int> path)
        {
            if (state.TryGetValue(id, out var s))
            {
                if (s == 2) return;
                var cycle = path.Reverse().SkipWhile(x => x != id).Append(id).Select(name);
                throw new ErpException("Việc phụ thuộc tạo vòng: " + string.Join(" → ", cycle) + ".");
            }
            state[id] = 1;
            path.Push(id);
            foreach (var d in deps.TryGetValue(id, out var ds) ? ds : [])
            {
                if (!deps.ContainsKey(d)) throw new ErpException("Việc phụ thuộc không thuộc cùng danh mục.");
                Visit(d, path);
            }
            path.Pop();
            state[id] = 2;
            order.Add(id);
        }
        foreach (var id in deps.Keys.OrderBy(x => x)) Visit(id, new Stack<int>());
        return order;
    }

    /// <summary>
    /// Mức của mục gắn kèm theo kết quả kiểm tra trước khoá: mức xấu nhất của các mục cùng mã (nghiệp vụ: "job-" + mã); không có mục = ok.
    /// </summary>
    public static string LinkSeverity(string linkType, string linkKey, IEnumerable<CloseCheckItem> items)
    {
        var key = linkType == "job" ? "job-" + linkKey : linkKey;
        var rank = new Dictionary<string, int> { ["high"] = 0, ["warn"] = 1, ["info"] = 2, ["ok"] = 3 };
        return items.Where(i => i.Key == key).Select(i => i.Severity).OrderBy(s => rank.GetValueOrDefault(s, 3)).FirstOrDefault() ?? "ok";
    }

    /// <summary>
    /// Trạng thái mới khi người dùng thao tác; lỗi nếu không được phép. <paramref name="finished"/>: việc phụ thuộc đã xong chưa;
    /// <paramref name="linkSeverity"/>: mức của mục gắn kèm (null = không gắn).
    /// </summary>
    public static string Transition(CloseTaskState t, string action, CloseActor who, string? note, Func<int, bool> finished, string? linkSeverity)
    {
        var isOwner = t.Owner == who.UserId;
        var isApprover = t.Approver == who.UserId;
        var doer = isOwner || who.Manager;
        bool HasNote() => !string.IsNullOrWhiteSpace(note);
        void NeedDeps()
        {
            if (t.Deps.Any(d => !finished(d))) throw new ErpException("Còn việc phụ thuộc chưa hoàn thành — làm các việc trước đó trước.");
        }
        switch (action)
        {
            case "start":
                if (!doer) throw new ErpException("Chỉ người phụ trách (hoặc người quản lý danh mục) bắt đầu được việc này.", 403);
                if (t.Status != "todo") throw new ErpException($"Việc đang ở trạng thái {StatusLabel(t.Status)} — không bắt đầu được.");
                NeedDeps();
                return "in_progress";
            case "complete":
                if (!doer) throw new ErpException("Chỉ người phụ trách (hoặc người quản lý danh mục) hoàn thành được việc này.", 403);
                if (t.Status is not ("todo" or "in_progress")) throw new ErpException($"Việc đang ở trạng thái {StatusLabel(t.Status)} — không hoàn thành được.");
                NeedDeps();
                if (linkSeverity is "high")
                    throw new ErpException("Mục gắn kèm chưa đạt (mức cao) — xử lý trên màn liên quan; việc tự hoàn thành khi đạt.");
                if (linkSeverity is "warn" or "info" && !HasNote())
                    throw new ErpException("Mục gắn kèm chưa đạt — ghi giải trình khi hoàn thành.");
                return t.Approver is null ? "done" : "review";
            case "approve":
                if (t.Status != "review") throw new ErpException("Việc không ở trạng thái chờ duyệt.");
                if (!isApprover) throw new ErpException("Chỉ người duyệt của việc này duyệt được.", 403);
                if (t.CompletedBy == who.UserId) throw new ErpException("Người hoàn thành việc không tự duyệt được.", 403);
                return "done";
            case "reject":
                if (t.Status != "review") throw new ErpException("Việc không ở trạng thái chờ duyệt.");
                if (!isApprover) throw new ErpException("Chỉ người duyệt của việc này trả lại được.", 403);
                if (!HasNote()) throw new ErpException("Ghi lý do trả lại.");
                return "in_progress";
            case "reopen":
                if (t.Status is not ("review" or "done")) throw new ErpException("Chỉ mở lại việc đã hoàn thành / chờ duyệt.");
                if (!(doer || isApprover)) throw new ErpException("Chỉ người phụ trách, người duyệt hoặc người quản lý danh mục mở lại được.", 403);
                if (!HasNote()) throw new ErpException("Ghi lý do mở lại.");
                return "in_progress";
            case "na":
                if (!who.Manager) throw new ErpException("Chỉ người quản lý danh mục đánh dấu không áp dụng.", 403);
                if (t.Status is not ("todo" or "in_progress")) throw new ErpException($"Việc đang ở trạng thái {StatusLabel(t.Status)} — mở lại trước.");
                if (!HasNote()) throw new ErpException("Ghi lý do không áp dụng.");
                return "na";
            case "restore":
                if (!who.Manager) throw new ErpException("Chỉ người quản lý danh mục bỏ đánh dấu không áp dụng.", 403);
                if (t.Status != "na") throw new ErpException("Việc không ở trạng thái không áp dụng.");
                return "todo";
            default:
                throw new ErpException("Thao tác không hợp lệ.");
        }
    }

    /// <summary>
    /// Hệ thống cập nhật việc gắn nghiệp vụ / mục kiểm tra: đạt (ok) và việc trước đã xong → hoàn thành (có người duyệt thì chờ duyệt);
    /// đã hoàn thành / chờ duyệt mà mục gắn kèm thành mức cao, hoặc do hệ thống hoàn thành mà nay chưa đạt → mở lại. null = giữ nguyên.
    /// </summary>
    public static string? AutoStatus(CloseTaskState t, string severity, bool depsFinished)
    {
        if (t.Status is "todo" or "in_progress")
            return severity == "ok" && depsFinished ? (t.Approver is null ? "done" : "review") : null;
        if (t.Status is "review" or "done")
            return severity == "high" || (t.Auto && severity != "ok") ? "in_progress" : null;
        return null;
    }

    /// <summary>Các việc (trực tiếp / gián tiếp) phụ thuộc vào <paramref name="id"/>.</summary>
    public static HashSet<int> Dependents(int id, IReadOnlyDictionary<int, IReadOnlyList<int>> deps)
    {
        var result = new HashSet<int>();
        var queue = new Queue<int>([id]);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var (task, ds) in deps)
                if (ds.Contains(cur) && result.Add(task)) queue.Enqueue(task);
        }
        return result;
    }
}
