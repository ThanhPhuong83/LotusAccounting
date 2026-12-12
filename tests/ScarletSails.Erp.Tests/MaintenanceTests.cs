using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Bảo trì thiết bị (160): chu kỳ kế hoạch, đến hạn theo ngày / chỉ số, dừng máy, bút toán hoàn thành theo loại lệnh.</summary>
public class MaintenanceTests
{
    private static readonly DateTime Jan1 = new(2026, 1, 1);

    [Fact]
    public void Cycle_validation()
    {
        MaintenanceRules.ValidateCycle(new(null, 3, null, 0, 0), null, null);
        MaintenanceRules.ValidateCycle(new(null, null, 500, 0, 50), "giờ máy", 0);
        Assert.Throws<ErpException>(() => MaintenanceRules.ValidateCycle(new(30, 1, null, 0, 0), null, null));        // cả ngày và tháng
        Assert.Throws<ErpException>(() => MaintenanceRules.ValidateCycle(new(null, null, null, 0, 0), null, null));   // không có chu kỳ
        Assert.Throws<ErpException>(() => MaintenanceRules.ValidateCycle(new(null, null, 500, 0, 0), null, 0));       // thiếu đơn vị đo
        Assert.Throws<ErpException>(() => MaintenanceRules.ValidateCycle(new(30, null, null, 0, 0), "km", null));     // đơn vị mà không có chu kỳ chỉ số
        Assert.Throws<ErpException>(() => MaintenanceRules.ValidateCycle(new(null, null, 500, 0, 0), "km", null));    // thiếu chỉ số bắt đầu
        Assert.Throws<ErpException>(() => MaintenanceRules.ValidateCycle(new(null, null, 500, 0, 500), "km", 0));     // báo trước ≥ chu kỳ
        Assert.Throws<ErpException>(() => MaintenanceRules.ValidateCycle(new(0, null, null, 0, 0), null, null));
        Assert.Throws<ErpException>(() => MaintenanceRules.ValidateCycle(new(30, null, null, -1, 0), null, null));
    }

    [Fact]
    public void Next_date_by_days_or_months()
    {
        Assert.Equal(new DateTime(2026, 1, 31), MaintenanceRules.NextDate(Jan1, new(30, null, null, 0, 0)));
        Assert.Equal(new DateTime(2026, 4, 1), MaintenanceRules.NextDate(Jan1, new(null, 3, null, 0, 0)));
        Assert.Equal(new DateTime(2026, 2, 28), MaintenanceRules.NextDate(new DateTime(2026, 1, 31), new(null, 1, null, 0, 0)));  // cuối tháng
        Assert.Null(MaintenanceRules.NextDate(Jan1, new(null, null, 500, 0, 0)));
    }

    [Fact]
    public void Due_whichever_comes_first()
    {
        var c = new MaintenanceCycle(null, 3, 500, 15, 50);
        // Còn xa cả hai điều kiện.
        var d = MaintenanceRules.Due(c, Jan1, 0, 200, new DateTime(2026, 2, 1));
        Assert.Equal(("ok", new DateTime(2026, 4, 1), 500m, 59, 300m), (d.State, d.NextDate!.Value, d.NextMeter!.Value, d.DaysLeft!.Value, d.MeterLeft!.Value));
        // Chỉ số còn 40 ≤ báo trước 50 → sắp đến hạn dù ngày còn xa.
        Assert.Equal("due", MaintenanceRules.Due(c, Jan1, 0, 460, new DateTime(2026, 2, 1)).State);
        // Ngày còn 15 ngày ≤ báo trước 15 → sắp đến hạn.
        Assert.Equal("due", MaintenanceRules.Due(c, Jan1, 0, 100, new DateTime(2026, 3, 17)).State);
        // Đúng ngày đến hạn: sắp đến hạn; qua ngày: quá hạn.
        Assert.Equal("due", MaintenanceRules.Due(c, Jan1, 0, 100, new DateTime(2026, 4, 1)).State);
        Assert.Equal("overdue", MaintenanceRules.Due(c, Jan1, 0, 100, new DateTime(2026, 4, 2)).State);
        // Đạt mốc chỉ số → quá hạn dù chưa đến ngày.
        Assert.Equal("overdue", MaintenanceRules.Due(c, Jan1, 0, 500, new DateTime(2026, 2, 1)).State);
        // Mốc tính từ lần hoàn thành gần nhất.
        var after = MaintenanceRules.Due(c, new DateTime(2026, 3, 12), 530, 540, new DateTime(2026, 3, 12));
        Assert.Equal((new DateTime(2026, 6, 12), 1030m, "ok"), (after.NextDate!.Value, after.NextMeter!.Value, after.State));
    }

    [Fact]
    public void Due_meter_only_without_reading_is_unknown()
    {
        var c = new MaintenanceCycle(null, null, 500, 0, 50);
        Assert.Equal("unknown", MaintenanceRules.Due(c, Jan1, 0, null, new DateTime(2026, 2, 1)).State);
        Assert.Equal("due", MaintenanceRules.Due(c, Jan1, 0, 450, new DateTime(2026, 2, 1)).State);
        // Chu kỳ ngày + chỉ số, chưa có số đọc: xét theo ngày.
        Assert.Equal("ok", MaintenanceRules.Due(c with { IntervalDays = 90 }, Jan1, 0, null, new DateTime(2026, 2, 1)).State);
    }

    [Fact]
    public void Downtime_hours()
    {
        Assert.Equal(33m, MaintenanceRules.DowntimeHours(new DateTime(2026, 3, 11, 8, 0, 0), new DateTime(2026, 3, 12, 17, 0, 0)));
        Assert.Equal(1.5m, MaintenanceRules.DowntimeHours(new DateTime(2026, 3, 11, 8, 0, 0), new DateTime(2026, 3, 11, 9, 30, 0)));
        Assert.Null(MaintenanceRules.DowntimeHours(new DateTime(2026, 3, 11, 8, 0, 0), null));
    }

    [Fact]
    public void Target_account_by_kind()
    {
        Assert.Equal("6277", MaintenanceRules.Target("routine", "6277", "2413"));
        Assert.Equal("2413", MaintenanceRules.Target("major", "6277", "2413"));
        Assert.Equal("2413", MaintenanceRules.Target("upgrade", "6277", "2413"));
        Assert.Throws<ErpException>(() => MaintenanceRules.Target("major", "6277", null));
    }

    private static readonly MaintenanceCostLine[] Labour = [new("Nhân công", "3341", null, 400_000)];

    [Fact]
    public void Completion_routine_posts_only_other_costs()
    {
        var lines = MaintenanceRules.CompletionLines("routine", null, "6277", "6277", null, "2112", Labour, 500_000, "BT2603-0001 TS1", 7);
        var l = Assert.Single(lines);
        Assert.Equal(("6277", "3341", 400_000m, 7), (l.Debit, l.Credit, l.Amount, l.JobId!.Value));
        Assert.Empty(MaintenanceRules.CompletionLines("routine", null, "6277", "6277", null, null, [], 500_000, "x", null));
        Assert.Empty(MaintenanceRules.CompletionLines("routine", null, "6277", "6277", null, null, [], 0, "x", null));
    }

    [Fact]
    public void Completion_major_expense_or_prepaid()
    {
        var exp = MaintenanceRules.CompletionLines("major", "expense", "2413", "6277", "242", "2112", Labour, 5_200_000, "x", null);
        Assert.Equal([("2413", "3341", 400_000m), ("6277", "2413", 5_600_000m)], exp.Select(l => (l.Debit, l.Credit, l.Amount)));
        var pre = MaintenanceRules.CompletionLines("major", "prepaid", "2413", "6277", "242", "2112", [], 5_200_000, "x", null);
        Assert.Equal(("242", "2413", 5_200_000m), (pre[0].Debit, pre[0].Credit, pre[0].Amount));
        Assert.Throws<ErpException>(() => MaintenanceRules.CompletionLines("major", "expense", "2413", "6277", "242", "2112", [], 0, "x", null));
        Assert.Throws<ErpException>(() => MaintenanceRules.CompletionLines("major", "prepaid", "2413", "6277", null, "2112", [], 100, "x", null));
    }

    [Fact]
    public void Completion_upgrade_increases_cost_and_rejects_negative()
    {
        var up = MaintenanceRules.CompletionLines("upgrade", null, "2413", "6277", "242", "2112", [], 12_000_000, "x", null);
        Assert.Equal(("2112", "2413", 12_000_000m), (up[0].Debit, up[0].Credit, up[0].Amount));
        Assert.Throws<ErpException>(() => MaintenanceRules.CompletionLines("upgrade", null, "2413", "6277", "242", null, [], 100, "x", null));
        Assert.Throws<ErpException>(() => MaintenanceRules.CompletionLines("routine", null, "6277", "6277", null, null, [], -1, "x", null));
        Assert.Equal("BT2603-0007", MaintenanceRules.Number(new DateTime(2026, 3, 9), 7));
    }
}
