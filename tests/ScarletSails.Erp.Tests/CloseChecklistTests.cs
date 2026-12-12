using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Danh mục việc khoá sổ (163): hạn theo ngày làm việc / ngày lịch, tần suất, phụ thuộc không vòng, chuyển trạng thái, tự cập nhật theo mục gắn kèm.</summary>
public class CloseChecklistTests
{
    private static readonly CloseCalendar Cal = new("1111100", [new DateTime(2026, 4, 2), new DateTime(2026, 4, 30), new DateTime(2026, 5, 1)]);

    [Fact]
    public void Due_date_by_work_days_from_last_work_day_of_month()
    {
        CloseDueRule W(int n) => new("workday", n, null, 1);
        Assert.Equal(new DateTime(2026, 3, 31), CloseChecklist.DueDate(W(0), 2026, 3, Cal));   // thứ ba
        Assert.Equal(new DateTime(2026, 3, 27), CloseChecklist.DueDate(W(-2), 2026, 3, Cal));  // lùi qua thứ bảy, chủ nhật
        Assert.Equal(new DateTime(2026, 4, 6), CloseChecklist.DueDate(W(3), 2026, 3, Cal));    // 01/04, (02/04 nghỉ lễ), 03/04, 06/04
        Assert.Equal(new DateTime(2026, 5, 29), CloseChecklist.DueDate(W(0), 2026, 5, Cal));   // 31/05 chủ nhật → thứ sáu
        Assert.Equal(new DateTime(2026, 4, 29), CloseChecklist.DueDate(W(0), 2026, 4, Cal));   // 30/04 nghỉ lễ
        Assert.Equal(new DateTime(2026, 5, 5), CloseChecklist.DueDate(W(2), 2026, 4, Cal));    // 01/05 lễ, 02–03/05 cuối tuần → 04/05, 05/05
        var six = new CloseCalendar("1111110", []);
        Assert.Equal(new DateTime(2026, 5, 30), CloseChecklist.DueDate(W(0), 2026, 5, six));   // làm cả thứ bảy
    }

    [Fact]
    public void Due_date_by_calendar_day_moves_to_next_work_day()
    {
        Assert.Equal(new DateTime(2026, 4, 20), CloseChecklist.DueDate(new("calendar", 0, 20, 1), 2026, 3, Cal));
        Assert.Equal(new DateTime(2026, 6, 22), CloseChecklist.DueDate(new("calendar", 0, 20, 1), 2026, 5, Cal));  // 20/06 thứ bảy
        Assert.Equal(new DateTime(2026, 3, 2), CloseChecklist.DueDate(new("calendar", 0, 31, 1), 2026, 1, Cal));   // 28/02 thứ bảy
        Assert.Equal(new DateTime(2026, 4, 30).AddDays(4), CloseChecklist.DueDate(new("calendar", 0, 30, 1), 2026, 3, Cal)); // 30/04, 01/05 lễ → 04/05
        Assert.Equal(new DateTime(2026, 3, 16), CloseChecklist.DueDate(new("calendar", 0, 15, 0), 2026, 3, Cal));  // 15/03 chủ nhật, trong tháng
        Assert.Throws<ErpException>(() => CloseChecklist.ValidateRule(new("calendar", 0, null, 1)));
        Assert.Throws<ErpException>(() => CloseChecklist.ValidateRule(new("workday", 70, null, 1)));
        Assert.Throws<ErpException>(() => new CloseCalendar("0000000", []).OnOrBefore(new DateTime(2026, 3, 31)));
        Assert.Equal("Ngày 20 tháng sau", CloseChecklist.DueText(new("calendar", 0, 20, 1)));
        Assert.Equal("3 ngày làm việc sau cuối tháng", CloseChecklist.DueText(new("workday", 3, null, 1)));
    }

    [Fact]
    public void Frequency_applies_to_month()
    {
        Assert.True(CloseChecklist.Applies("monthly", 4));
        Assert.True(CloseChecklist.Applies("quarterly", 6));
        Assert.False(CloseChecklist.Applies("quarterly", 5));
        Assert.True(CloseChecklist.Applies("yearly", 12));
        Assert.False(CloseChecklist.Applies("yearly", 11));
        Assert.Throws<ErpException>(() => CloseChecklist.Applies("weekly", 1));
    }

    [Fact]
    public void Dependencies_order_and_cycle()
    {
        var deps = new Dictionary<int, IReadOnlyList<int>> { [1] = [], [2] = [1], [3] = [2, 1], [4] = [] };
        var order = CloseChecklist.Order(deps, x => "V" + x);
        Assert.True(order.IndexOf(1) < order.IndexOf(2) && order.IndexOf(2) < order.IndexOf(3));
        Assert.Equal(new HashSet<int> { 2, 3 }, CloseChecklist.Dependents(1, deps));
        deps[1] = [3];
        var ex = Assert.Throws<ErpException>(() => CloseChecklist.Order(deps, x => "V" + x));
        Assert.Contains("vòng", ex.Message);
        Assert.Contains("V1", ex.Message);
    }

    private static CloseTaskState T(string status, int? owner = 10, int? approver = null, int? completedBy = null, int[]? deps = null, bool auto = false,
        string? link = null) => new(1, status, owner, approver, completedBy, link, auto, deps ?? []);

    private static string Go(CloseTaskState t, string action, int user, bool manager = false, string? note = null, bool depsDone = true, string? sev = null)
        => CloseChecklist.Transition(t, action, new CloseActor(user, manager), note, _ => depsDone, sev);

    [Fact]
    public void Transitions_owner_approver_and_manager()
    {
        Assert.Equal("in_progress", Go(T("todo"), "start", 10));
        Assert.Equal(403, Assert.Throws<ErpException>(() => Go(T("todo"), "start", 11)).Status);
        Assert.Equal("in_progress", Go(T("todo"), "start", 11, manager: true));
        Assert.Contains("phụ thuộc", Assert.Throws<ErpException>(() => Go(T("todo", deps: [2]), "start", 10, depsDone: false)).Message);
        Assert.Equal("done", Go(T("in_progress"), "complete", 10));
        Assert.Equal("review", Go(T("in_progress", approver: 20), "complete", 10));
        Assert.Equal("done", Go(T("review", approver: 20, completedBy: 10), "approve", 20));
        Assert.Equal(403, Assert.Throws<ErpException>(() => Go(T("review", approver: 20, completedBy: 10), "approve", 10, manager: true)).Status);
        // Người duyệt đã tự hoàn thành (với quyền quản lý) thì không tự duyệt.
        Assert.Equal(403, Assert.Throws<ErpException>(() => Go(T("review", approver: 20, completedBy: 20), "approve", 20)).Status);
        Assert.Throws<ErpException>(() => Go(T("review", approver: 20, completedBy: 10), "reject", 20));
        Assert.Equal("in_progress", Go(T("review", approver: 20, completedBy: 10), "reject", 20, note: "Thiếu sao kê"));
        Assert.Throws<ErpException>(() => Go(T("done"), "reopen", 10));
        Assert.Equal("in_progress", Go(T("done", approver: 20), "reopen", 20, note: "Sai số liệu"));
        Assert.Equal(403, Assert.Throws<ErpException>(() => Go(T("done"), "reopen", 99, note: "x")).Status);
        Assert.Equal(403, Assert.Throws<ErpException>(() => Go(T("todo"), "na", 10, note: "Không có TSCĐ")).Status);
        Assert.Throws<ErpException>(() => Go(T("todo"), "na", 30, manager: true));
        Assert.Equal("na", Go(T("todo"), "na", 30, manager: true, note: "Không có TSCĐ"));
        Assert.Equal("todo", Go(T("na"), "restore", 30, manager: true));
        Assert.Throws<ErpException>(() => Go(T("done"), "complete", 10));
        Assert.Throws<ErpException>(() => Go(T("todo"), "dance", 10));
        // Chưa phân công: chỉ người quản lý thao tác.
        Assert.Equal(403, Assert.Throws<ErpException>(() => Go(T("todo", owner: null), "start", 10)).Status);
    }

    [Fact]
    public void Linked_task_completion_depends_on_check_severity()
    {
        Assert.Contains("mức cao", Assert.Throws<ErpException>(() => Go(T("in_progress", link: "check"), "complete", 10, sev: "high")).Message);
        Assert.Contains("giải trình", Assert.Throws<ErpException>(() => Go(T("in_progress", link: "check"), "complete", 10, sev: "warn")).Message);
        Assert.Equal("done", Go(T("in_progress", link: "check"), "complete", 10, note: "Đã soát, hợp lệ", sev: "info"));
        Assert.Equal("done", Go(T("todo", link: "job"), "complete", 10, sev: "ok"));

        var items = new List<CloseCheckItem>
        {
            new("drafts", "high", "x", "y"), new("job-fx", "info", "x", "y"), new("anomalies", "warn", "x", "y"), new("anomalies", "high", "x", "y"),
        };
        Assert.Equal("high", CloseChecklist.LinkSeverity("check", "drafts", items));
        Assert.Equal("info", CloseChecklist.LinkSeverity("job", "fx", items));
        Assert.Equal("high", CloseChecklist.LinkSeverity("check", "anomalies", items));
        Assert.Equal("ok", CloseChecklist.LinkSeverity("job", "depreciation", items));
    }

    [Fact]
    public void Auto_status_completes_and_reopens()
    {
        Assert.Equal("done", CloseChecklist.AutoStatus(T("todo", link: "job"), "ok", true));
        Assert.Equal("review", CloseChecklist.AutoStatus(T("in_progress", approver: 20, link: "job"), "ok", true));
        Assert.Null(CloseChecklist.AutoStatus(T("todo", link: "job"), "ok", false));        // việc trước chưa xong
        Assert.Null(CloseChecklist.AutoStatus(T("todo", link: "job"), "warn", true));
        Assert.Equal("in_progress", CloseChecklist.AutoStatus(T("done", link: "job", auto: true), "warn", true));
        Assert.Null(CloseChecklist.AutoStatus(T("done", link: "check", auto: false), "warn", true));  // hoàn thành tay có giải trình
        Assert.Equal("in_progress", CloseChecklist.AutoStatus(T("review", approver: 20, link: "check"), "high", true));
        Assert.Null(CloseChecklist.AutoStatus(T("na", link: "check"), "high", true));
        Assert.Null(CloseChecklist.AutoStatus(T("done", link: "job", auto: true), "ok", true));
    }
}
