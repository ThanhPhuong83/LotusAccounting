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
    public void Running_job_keeps_the_machine_and_counts_elapsed_time()
    {
        // Lệnh 2 (ưu tiên sau) đang chạy ở trạm từ 8:00, đã chạy 90 phút; bây giờ 9:30. Lệnh 1 ưu tiên hơn vẫn phải chờ máy.
        var now = H(9.5);
        var r = Run([new(1, 0, 10, null, 7, 1, On(2)), new(2, 1, 10, null, 7, 1, On(4), RunStart: H(8), ElapsedMinutes: 90)], now: now);
        Assert.Equal((H(8), H(12)), (r[1].Start, r[1].End));                      // bắt đầu thực tế 8:00; còn 2,5 giờ: 9:30–12:00
        Assert.Equal((H(13), H(15)), (r[0].Start, r[0].End));                     // sau nghỉ trưa
        Assert.False(r[1].Overrun);
        // Công đoạn sau của chuỗi đang chạy dù công đoạn trước chưa xong: theo thực tế, không chờ.
        var chain = Run([new(1, 0, 10, null, 7, 1, On(3)), new(2, 0, 20, 1, 8, 1, On(1), RunStart: H(9), ElapsedMinutes: 30)], now: now);
        Assert.Equal(H(10), chain[1].End);
    }

    [Fact]
    public void Running_past_the_planned_hours_is_flagged()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(1), RunStart: H(8), ElapsedMinutes: 120), new(2, 0, 20, 1, 8, 1, On(1))], now: H(10));
        Assert.True(r[0].Overrun);
        Assert.Empty(r[0].Slots);
        Assert.Equal((H(8), H(10)), (r[0].Start, r[0].End));
        Assert.Equal(H(10), r[1].Start);                                           // công đoạn sau không bị treo
        Assert.Equal(new Dictionary<DateTime, decimal> { [D.AddDays(1)] = 1.5m }, ShiftPlan.Consume(new Dictionary<DateTime, decimal> { [D.AddDays(1)] = 2, [D] = 1 }, 1.5m));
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

    // ---------------------------------------------------------------- ghim trên bảng giờ, ca (293)

    [Fact]
    public void Pinned_operation_takes_its_time_and_others_move_after_it()
    {
        // Lệnh 2 (xếp sau) ghim 9:00; lệnh 1 cần 3 giờ không vừa 8:00–9:00 nên bắt đầu sau khung ghim (không chen giữa).
        var r = Run([new(1, 0, 10, null, 7, 1, On(3)), new(2, 1, 10, null, 7, 1, On(2), PinAt: H(9))]);
        Assert.Equal((H(9), H(11)), (r[1].Start, r[1].End));
        Assert.Equal((H(11), H(15)), (r[0].Start, r[0].End));                     // 11–12, nghỉ, 13–15
        Assert.Equal(2m, r[1].PinDays![D]);
        Assert.Null(r[0].PinDays);
    }

    [Fact]
    public void Short_job_still_fits_before_the_pinned_block()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(1)), new(2, 1, 10, null, 7, 1, On(2), PinAt: H(10))]);
        Assert.Equal((H(8), H(9)), (r[0].Start, r[0].End));
        Assert.Equal(H(10), r[1].Start);
    }

    [Fact]
    public void Pinned_operation_runs_continuously_across_days_and_ignores_the_day_plan()
    {
        // Lịch ngày rải 2 giờ ngày +0, 4 giờ ngày +1; ghim 15:00 ngày +0: 15–17 rồi 8–12 ngày +1 — giờ từng ngày theo giờ đã xếp.
        var r = Run([new(1, 0, 10, null, 7, 1, new Dictionary<DateTime, decimal> { [D] = 2, [D.AddDays(1)] = 4 }, PinAt: H(15))]);
        Assert.Equal((H(15), H(12, 1)), (r[0].Start, r[0].End));
        Assert.Equal(2m, r[0].PinDays![D]);
        Assert.Equal(4m, r[0].PinDays![D.AddDays(1)]);
        Assert.False(r[0].Spill);
    }

    [Fact]
    public void Second_pin_on_a_busy_machine_moves_to_the_next_free_time()
    {
        var r = Run([new(1, 0, 10, null, 7, 1, On(2), PinAt: H(9)), new(2, 1, 10, null, 7, 1, On(1), PinAt: H(10))]);
        Assert.Equal(H(9), r[0].Start);
        Assert.Equal((H(11), H(12)), (r[1].Start, r[1].End));
        // Hai máy: ghim thứ hai chạy máy kia đúng giờ.
        var two = Run([new(1, 0, 10, null, 7, 1, On(2), PinAt: H(9)), new(2, 1, 10, null, 7, 1, On(1), PinAt: H(10))], units: 2);
        Assert.Equal(H(10), two[1].Start);
    }

    [Fact]
    public void Earlier_pin_keeps_its_place_when_a_later_pin_is_dropped_before_it()
    {
        // Ghim 1 (ghim trước) 9:00–11:00; ghim 2 (ghim sau) thả lúc 8:00 cần 3 giờ: không đẩy ghim 1, lấy giờ trống kế tiếp 11:00.
        var r = Run([new(1, 0, 10, null, 7, 1, On(2), PinAt: H(9), PinnedAt: H(-20)), new(2, 1, 10, null, 7, 1, On(3), PinAt: H(8), PinnedAt: H(-10))]);
        Assert.Equal((H(9), H(11)), (r[0].Start, r[0].End));
        Assert.Equal((H(11), H(15)), (r[1].Start, r[1].End));
    }

    [Fact]
    public void Running_job_keeps_the_machine_and_pin_moves_after_it()
    {
        // Việc đang chạy từ 8:00 còn 3 giờ; ghim lúc 9:00 → bắt đầu khi máy xong (11:00).
        var r = Run([new(1, 0, 10, null, 7, 1, On(3), RunStart: H(8)), new(2, 1, 10, null, 7, 1, On(1), PinAt: H(9))], now: H(8));
        Assert.Equal((H(8), H(11)), (r[0].Start, r[0].End));
        Assert.Equal((H(11), H(12)), (r[1].Start, r[1].End));
        // Việc đang chạy có ghim cũ: theo thực tế, bỏ ghim.
        var run = Run([new(1, 0, 10, null, 7, 1, On(1), RunStart: H(8), PinAt: H(14))], now: H(8));
        Assert.Equal(H(8), run[0].Start);
    }

    [Fact]
    public void Pinned_previous_operation_holds_the_next_and_pin_in_the_past_starts_now()
    {
        // Công đoạn 1 ghim 14:00 (2 giờ): công đoạn 2 chờ xong 16:00.
        var r = Run([new(1, 0, 10, null, 7, 1, On(2), PinAt: H(14)), new(2, 0, 20, 1, 8, 1, On(1))]);
        Assert.Equal((H(16), H(17)), (r[1].Start, r[1].End));
        // Ghim trước giờ hiện tại: bắt đầu bây giờ.
        var past = Run([new(1, 0, 10, null, 7, 1, On(1), PinAt: H(8))], now: H(10));
        Assert.Equal(H(10), past[0].Start);
    }
}
