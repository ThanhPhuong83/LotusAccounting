using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

/// <summary>Xếp giờ, ca (289).</summary>
public class ShiftPlanTests
{
    private static readonly DateTime D = new(2027, 3, 1);                         // thứ hai
    private static DateTime H(double h, int day = 0) => D.AddDays(day).AddHours(h);
    private static ShiftWindow Day8(DateTime d) => new("C1", new Span(d.AddHours(8), d.AddHours(17)), 0, [new Span(d.AddHours(12), d.AddHours(13))]);
    private static Dictionary<DateTime, decimal> On(decimal h, int day = 0) => new() { [D.AddDays(day)] = h };
    private static List<ShiftPlanned> Run(IReadOnlyList<ShiftOp> ops, int units = 1, decimal eff = 100, Func<int, DateTime, IReadOnlyList<ShiftWindow>>? w = null, DateTime? now = null)
        => ShiftPlan.Run(ops, w ?? ((_, d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? [] : [Day8(d)]), _ => units, _ => eff, now ?? D);

    [Fact]
    public void Two_orders_share_one_machine_around_the_break()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(4)), new(2, 1, 10, null, 7, 1, On(3))]);
        Assert.Equal((H(8), H(12)), (r[0].Start, r[0].End));
        Assert.Equal((H(13), H(16)), (r[1].Start, r[1].End));
        Assert.False(r[1].Spill);
    }

    [Fact]
    public void Next_operation_waits_for_the_previous()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(2)), new(2, 0, 20, 1, 8, 1, On(1))]);
        Assert.Equal(H(10), r[1].Start);
        Assert.Equal(H(11), r[1].End);
    }

    [Fact]
    public void Next_operation_never_runs_before_a_moved_previous()
    {
        // Công đoạn trước bị dời sang ngày +2, công đoạn sau vẫn có giờ ngày +0 (lịch ngày cho chồng khi dời tay): giờ, ca phải chờ.
        var r = Run([new(1, 0, 10, null, 7, 1, On(2, 2)), new(2, 0, 20, 1, 8, 1, On(1))]);
        Assert.Equal((H(8, 2), H(10, 2)), (r[0].Start, r[0].End));
        Assert.Equal(H(10, 2), r[1].Start);
        Assert.True(r[1].Spill);
    }

    [Fact]
    public void Lanes_and_efficiency()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(4)), new(2, 1, 10, null, 7, 1, On(4))], units: 2);
        Assert.Equal(H(8), r[1].Start);                                            // hai máy: chạy song song
        var two = Run([new(1, 0, 10, null, 7, 2, On(4))], units: 2);
        Assert.Equal(H(10), two[0].End);                                           // dùng 2 máy: 4 giờ máy = 2 giờ đồng hồ
        var slow = Run([new(1, 0, 10, null, 7, 1, On(2))], eff: 50);
        Assert.Equal(H(12), slow[0].End);                                          // hiệu suất 50 %: 2 giờ máy = 4 giờ
    }

    [Fact]
    public void Break_minutes_only_are_spread()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(7))], w: (_, d) => [new ShiftWindow("C1", new Span(d.AddHours(8), d.AddHours(16)), 60)]);
        Assert.Equal(H(16), r[0].End);                                             // ca 8 giờ, nghỉ 60 phút chia đều: làm được 7 giờ
    }

    [Fact]
    public void Overflow_moves_to_the_next_working_day()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(10, 4))]);                       // thứ sáu 10 giờ, ca chỉ 8 giờ
        Assert.True(r[0].Spill);
        Assert.Equal(H(10, 7), r[0].End);                                          // còn 2 giờ sang thứ hai tuần sau
        Assert.Equal(0m, r[0].Left);
        Assert.Equal(["C1", "C1", "C1"], r[0].Slots.Select(s => s.Shift));          // sáng, chiều thứ sáu, sáng thứ hai
    }

    [Fact]
    public void Night_shift_and_now()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(3))], w: (_, d) => [new ShiftWindow("C3", new Span(d.AddHours(22), d.AddHours(30)), 0)]);
        Assert.Equal((H(22), H(25)), (r[0].Start, r[0].End));                     // ca đêm sang ngày sau
        var late = Run([new(1, 0, 10, null, 7, 1, On(2))], now: H(9.5));
        Assert.Equal(H(9.5), late[0].Start);                                       // không xếp trước bây giờ
    }

    [Fact]
    public void No_shift_means_carry_and_left()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(2))], w: (_, _) => []);
        Assert.Null(r[0].Start);
        Assert.True(r[0].Spill);
        Assert.Equal(2m, r[0].Left);
    }
}
