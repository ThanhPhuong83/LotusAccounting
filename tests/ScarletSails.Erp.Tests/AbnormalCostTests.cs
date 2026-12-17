using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Nhân công, chi phí chung cố định trên mức bình thường (273).</summary>
public class AbnormalCostTests
{
    [Fact]
    public void Idle_capacity_follows_the_worked_example()
    {
        // 100 triệu khấu hao, thuê xưởng; công suất bình thường 1.000 giờ máy, chạy 800 giờ: giá vốn nhận 20 triệu.
        Assert.Equal(20_000_000m, AbnormalCost.Idle(100_000_000, 800, 1000));
        Assert.Equal(0m, AbnormalCost.Idle(100_000_000, 1200, 1000));
        Assert.Equal(100_000_000m, AbnormalCost.Idle(100_000_000, 0, 1000));
        Assert.Equal(0m, AbnormalCost.Idle(100_000_000, 800, 0));
    }

    [Fact]
    public void Labor_over_tolerance_only()
    {
        Assert.Equal(15m, AbnormalCost.LaborExcessHours(125, 100, 10));
        Assert.Equal(0m, AbnormalCost.LaborExcessHours(108, 100, 10));
        Assert.Equal(25m, AbnormalCost.LaborExcessHours(125, 100, 0));
        Assert.Equal(7_000_000m * 15 / 125, AbnormalCost.Share(7_000_000, 15, 125));
        Assert.Equal(0m, AbnormalCost.Share(7_000_000, 15, 0));
    }

    [Fact]
    public void Standard_hours_count_setup_once()
    {
        Assert.Equal(26m, AbnormalCost.StandardLabor(3, 0.1m, 2, 100, true));
        Assert.Equal(20m, AbnormalCost.StandardLabor(3, 0.1m, 2, 100, false));
        Assert.True(AbnormalCost.IsFixed("62741", ["6274"]));
        Assert.False(AbnormalCost.IsFixed("6278", ["6274"]));
    }

    [Fact]
    public void Capacity_by_month()
    {
        var months = new Dictionary<(int, int), decimal> { [(2027, 2)] = 300m };
        Assert.Equal(300m, AbnormalCost.HoursFor(500m, months, 2027, 2));
        Assert.Equal(500m, AbnormalCost.HoursFor(500m, months, 2027, 3));
        Assert.Equal(500m, AbnormalCost.HoursFor(500m, months, 2026, 2));
        Assert.Equal(500m, AbnormalCost.HoursFor(500m, null, 2027, 2));
        // Tháng 2 công suất thấp hơn (Tết): cùng 200 giờ thực tế thì phần không phân bổ nhỏ hơn.
        Assert.Equal(60_000m, AbnormalCost.Idle(100_000m, 200m, AbnormalCost.HoursFor(500m, months, 2027, 3)));
        Assert.Equal(33_333m, AbnormalCost.Idle(100_000m, 200m, AbnormalCost.HoursFor(500m, months, 2027, 2)));
    }

    [Fact]
    public void Planned_capacity_ignores_downtime()
    {
        var mon = new DateTime(2027, 3, 1);   // thứ hai
        var cal = new WorkCalendar(new WorkCenterSpec(1, "T1", 2, 8, 2, 90, "1111100", 0), [mon.AddDays(1)],
            new Dictionary<DateTime, decimal> { [mon.AddDays(2)] = 10m }, [new Downtime(mon.AddHours(8), mon.AddHours(12))]);
        Assert.Equal(28.8m, cal.PlannedCapacity(mon));             // 2 máy × 8 giờ × 2 ca × 90 %, không trừ 4 giờ bảo trì
        Assert.True(cal.Capacity(mon) < 28.8m);
        Assert.Equal(0m, cal.PlannedCapacity(mon.AddDays(1)));      // ngày lễ
        Assert.Equal(10m, cal.PlannedCapacity(mon.AddDays(2)));     // ngày ngoại lệ
        Assert.Equal(0m, cal.PlannedCapacity(mon.AddDays(5)));      // thứ bảy nghỉ
    }
}
