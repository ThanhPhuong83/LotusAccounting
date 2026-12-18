using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

/// <summary>Thời gian chuẩn bị phụ thuộc thứ tự (301).</summary>
public class SetupMatrixTests
{
    private static readonly DateTime D = new(2027, 3, 1);                         // thứ hai
    private static DateTime H(double h, int day = 0) => D.AddDays(day).AddHours(h);
    private static ShiftWindow Day8(DateTime d) => new("C1", new Span(d.AddHours(8), d.AddHours(17)), 0, [new Span(d.AddHours(12), d.AddHours(13))]);
    private static Dictionary<DateTime, decimal> On(decimal h, int day = 0) => new() { [D.AddDays(day)] = h };
    private static List<ShiftPlanned> Run(IReadOnlyList<ShiftOp> ops, SetupMatrix? m, int units = 1, DateTime? now = null)
        => ShiftPlan.Run(ops, (_, d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? [] : [Day8(d)], _ => units, _ => 100, now ?? D, m);

    private const int Trang = 1, Den = 2, Do = 3;

    [Fact]
    public void Lookup_order_and_defaults()
    {
        var m = new SetupMatrix([new(7, Den, Trang, 3), new(null, Den, Trang, 2), new(null, null, Trang, 1.5m), new(7, null, Do, 0.25m), new(null, Trang, Trang, 0.1m)]);
        Assert.Equal(3, m.Hours(7, Den, Trang));                                   // trung tâm này, đúng cặp
        Assert.Equal(2, m.Hours(8, Den, Trang));                                   // mọi trung tâm, đúng cặp
        Assert.Equal(1.5m, m.Hours(8, Do, Trang));                                 // mọi trung tâm, từ bất kỳ
        Assert.Equal(0.25m, m.Hours(7, Trang, Do));                                // trung tâm này, từ bất kỳ (trước dòng mọi trung tâm)
        Assert.Equal(0.1m, m.Hours(8, Trang, Trang));                              // cùng nhóm có dòng riêng
        Assert.Equal(0, m.Hours(8, Den, Den));                                     // cùng nhóm, không có dòng: không đổi gì
        Assert.Equal(0, m.Hours(7, Do, Do));                                       // dòng "từ bất kỳ" không áp cho cùng nhóm
        Assert.Equal(0.1m, m.Hours(7, Trang, Trang));                              // cùng nhóm: dòng riêng mọi trung tâm
        Assert.Null(m.Hours(8, Trang, Den));                                       // khác nhóm, không có dòng: giờ của quy trình
        Assert.Equal(1.5m, m.Hours(8, null, Trang));                               // máy chưa biết nhóm: chỉ dòng "từ bất kỳ"
        Assert.Null(m.Hours(8, null, Den));
    }

    [Fact]
    public void Same_colour_in_a_row_skips_setup_and_change_uses_the_matrix()
    {
        // Mỗi lệnh: 1 giờ chuẩn bị (quy trình) + 2 giờ chạy = 3 giờ. Trắng → Trắng: 0; Trắng → Đen: 0,5 giờ.
        var m = new SetupMatrix([new(null, Trang, Den, 0.5m)]);
        ShiftOp Op(int id, int order, int g) => new(id, order, 10, null, 7, 1, On(3), Group: g, Setup: 1);
        var r = Run([Op(1, 0, Trang), Op(2, 1, Trang), Op(3, 2, Den)], m);
        Assert.Equal((H(8), H(11)), (r[0].Start, r[0].End));                      // máy chưa biết nhóm: giờ quy trình
        Assert.Equal((1m, (int?)null), (r[0].SetupHours, r[0].SetupFrom));
        Assert.Equal((H(11), H(14)), (r[1].Start, r[1].End));                     // cùng Trắng: chỉ 2 giờ chạy (11–12, 13–14)
        Assert.Equal((0m, (int?)Trang), (r[1].SetupHours, r[1].SetupFrom));
        Assert.Equal((H(14), H(16.5)), (r[2].Start, r[2].End));                   // Trắng → Đen: 0,5 + 2
        Assert.Equal((0.5m, (int?)Trang), (r[2].SetupHours, r[2].SetupFrom));
        var none = Run([Op(1, 0, Trang), Op(2, 1, Trang), Op(3, 2, Den)], null);
        Assert.Equal(H(9, 1), none[2].End);                                        // không có ma trận: 3 × 3 giờ = 9 giờ, ngày 8 giờ làm: sang 9:00 hôm sau
        Assert.Null(none[1].SetupHours);
    }

    [Fact]
    public void Longer_changeover_than_routing_and_ungrouped_ops()
    {
        var m = new SetupMatrix([new(7, Den, Trang, 2)]);
        var r = Run([new(1, 0, 10, null, 7, 1, On(2), Group: Den, Setup: 0.5m), new(2, 1, 10, null, 7, 1, On(2.5m), Group: Trang, Setup: 0.5m),
            new(3, 2, 10, null, 7, 1, On(1)), new(4, 3, 10, null, 7, 1, On(1), Group: Trang, Setup: 0.5m)], m);
        Assert.Equal((H(10), H(15)), (r[1].Start, r[1].End));                     // Đen → Trắng: 2 giờ thay 0,5 giờ: 2,5 + 1,5 = 4 giờ (qua nghỉ trưa)
        Assert.Equal(2m, r[1].SetupHours);
        Assert.Equal((H(15), H(16)), (r[2].Start, r[2].End));                     // không gắn nhóm: giữ nguyên
        Assert.Null(r[2].SetupHours);
        Assert.Equal((0.5m, (int?)null, H(17)), (r[3].SetupHours, r[3].SetupFrom, r[3].End));             // việc trước không có nhóm: giờ quy trình
    }

    [Fact]
    public void Running_job_sets_the_machine_group_and_two_lanes_take_the_longest_change()
    {
        // Đang chạy Đen từ 8:00 (còn 1 giờ). Lệnh Trắng sau: Đen → Trắng 1 giờ thay 0,25 giờ quy trình.
        var m = new SetupMatrix([new(null, Den, Trang, 1), new(null, Do, Trang, 3)]);
        var r = Run([new(1, 0, 10, null, 7, 1, On(1), RunStart: H(8), Group: Den), new(2, 1, 10, null, 7, 1, On(1.25m), Group: Trang, Setup: 0.25m)], m, now: H(8));
        Assert.Equal((H(9), H(11)), (r[1].Start, r[1].End));
        Assert.Equal((1m, (int?)Den), (r[1].SetupHours, r[1].SetupFrom));
        // Hai máy: máy 1 vừa chạy Đen, máy 2 vừa chạy Đỏ; lệnh Trắng dùng cả 2 máy: lấy máy đổi lâu nhất (Đỏ → Trắng 3 giờ).
        var two = Run([new(1, 0, 10, null, 7, 1, On(1), Group: Den), new(2, 1, 10, null, 7, 1, On(1), Group: Do),
            new(3, 2, 10, null, 7, 2, On(2), Group: Trang, Setup: 0)], m, units: 2);
        Assert.Equal((3m, (int?)Do), (two[2].SetupHours, two[2].SetupFrom));
        Assert.Equal((H(9), H(11.5)), (two[2].Start, two[2].End));                // (2 + 3) giờ máy / 2 máy = 2,5 giờ từ 9:00
    }

    [Fact]
    public void Shorter_setup_frees_time_on_later_days_and_pins_use_the_matrix()
    {
        // Lệnh 2 cùng nhóm, giờ quy trình 3 giờ chuẩn bị nằm cả ở ngày đầu: chuẩn bị 0 thì bớt 3 giờ, phần bớt vượt ngày đầu trừ vào ngày sau.
        var m = new SetupMatrix([]);
        var r = Run([new(1, 0, 10, null, 7, 1, On(1), Group: Trang), new(2, 1, 10, null, 7, 1, new Dictionary<DateTime, decimal> { [D] = 2, [D.AddDays(1)] = 4 }, Group: Trang, Setup: 3)], m);
        Assert.Equal(0m, r[1].SetupHours);
        Assert.Equal((H(8, 1), H(11, 1)), (r[1].Start, r[1].End));               // 2 giờ ngày đầu đều là chuẩn bị, bớt hết; ngày sau 4 − 1 = 3 giờ: 8–11
        // Ghim: cùng nhóm với việc trước trên máy thì cũng bỏ chuẩn bị.
        var p = Run([new(1, 0, 10, null, 7, 1, On(1), Group: Den), new(2, 1, 10, null, 7, 1, On(2), PinAt: H(14), PinnedAt: H(7), Group: Den, Setup: 1)], m);
        Assert.Equal((H(14), H(15)), (p[1].Start, p[1].End));
        Assert.Equal((0m, (int?)Den), (p[1].SetupHours, p[1].SetupFrom));
    }
}
