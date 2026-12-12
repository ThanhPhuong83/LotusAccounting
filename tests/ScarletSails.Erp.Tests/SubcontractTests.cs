using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Gia công ngoài (161): số lệnh, tiêu hao theo định mức, NVL còn phải giao, giá trị thành phẩm lần nhận, kiểm phương án quyết toán.</summary>
public class SubcontractTests
{
    [Fact]
    public void Order_number_and_consumption()
    {
        Assert.Equal("GC2603-0001", SubcontractRules.Number(new DateTime(2026, 3, 5), 0));
        Assert.Equal("GC2612-0124", SubcontractRules.Number(new DateTime(2026, 12, 1), 123));
        Assert.Equal(44m, SubcontractRules.Consumption(2.2m, 20));
        Assert.Equal(0.667m, SubcontractRules.Consumption(0.333333m, 2));   // làm tròn 3 số lẻ
        Assert.Equal(12m, SubcontractRules.Consumption(1.2m, 10));
    }

    [Fact]
    public void Materials_still_to_send()
    {
        var lines = new[]
        {
            new SubcontractLineQty(1, 40, 0, [(10, 1.5m), (11, 2.2m)]),
            new SubcontractLineQty(2, 20, 5, [(10, 1.2m)]),
        };
        // Vải: 40 × 1,5 + 15 × 1,2 = 78; chỉ: 40 × 2,2 = 88.
        var need = SubcontractRules.ToSend(lines, new Dictionary<int, decimal>());
        Assert.Equal(78m, need[10]);
        Assert.Equal(88m, need[11]);
        // Đã có ở bên gia công: trừ ra, không âm.
        need = SubcontractRules.ToSend(lines, new Dictionary<int, decimal> { [10] = 80, [11] = 50 });
        Assert.Equal(0m, need[10]);
        Assert.Equal(38m, need[11]);
        // Nhận vượt dòng (đã nhận ≥ đặt) không tạo nhu cầu âm.
        need = SubcontractRules.ToSend([new SubcontractLineQty(3, 10, 12, [(10, 1m)])], new Dictionary<int, decimal>());
        Assert.Equal(0m, need[10]);
    }

    [Fact]
    public void Product_values_share_extra_cost_by_materials_and_fee()
    {
        var v = SubcontractRules.ProductValues([(1_588_000m, 600_000m), (625_000m, 260_000m)], 100_000);
        Assert.Equal([2_259_201m, 913_799m], v);   // 100.000 × 2.188.000 / 3.073.000 = 71.200,78
        Assert.Equal(3_173_000m, v.Sum());
        // Không có chi phí khác: NVL + phí.
        Assert.Equal([2_188_000m, 885_000m], SubcontractRules.ProductValues([(1_588_000m, 600_000m), (625_000m, 260_000m)], 0));
        // NVL + phí đều 0 (gia công trọn gói chưa có phí): chi phí khác chia đều, phần lẻ dồn dòng đầu.
        Assert.Equal([50_001m, 50_000m, 50_000m], SubcontractRules.ProductValues([(0m, 0m), (0m, 0m), (0m, 0m)], 150_001));
    }

    [Fact]
    public void Settlement_plan_must_clear_remaining()
    {
        var bal = new[] { new SubcontractBalance(10, 85, 0, 84.5m), new SubcontractBalance(11, 90, 1, 87), new SubcontractBalance(12, 5, 5, 0) };
        string Code(int m) => m switch { 10 => "VAI", 11 => "CHI", _ => "X" };
        Assert.Equal(0.5m, bal[0].Remaining);
        Assert.Equal(2m, bal[1].Remaining);
        Assert.Null(SubcontractRules.SettlementProblem(bal, [new(10, "cost", 0.3m), new(10, "return", 0.2m), new(11, "claim", 2)], Code));
        Assert.Contains("chưa có phương án", SubcontractRules.SettlementProblem(bal, [new(10, "cost", 0.5m)], Code));
        Assert.Contains("đúng bằng số còn lại", SubcontractRules.SettlementProblem(bal, [new(10, "cost", 0.5m), new(11, "claim", 1)], Code));
        Assert.Contains("không còn ở bên gia công", SubcontractRules.SettlementProblem(bal, [new(10, "cost", 0.5m), new(11, "claim", 2), new(12, "return", 1)], Code));
        Assert.Contains("cách xử lý", SubcontractRules.SettlementProblem(bal, [new(10, "lost", 0.5m), new(11, "claim", 2)], Code));
        Assert.Contains("3 số lẻ", SubcontractRules.SettlementProblem(bal, [new(10, "cost", 0.5001m), new(11, "claim", 2)], Code));
        Assert.Contains("số lượng", SubcontractRules.SettlementProblem(bal, [new(10, "cost", -0.5m), new(11, "claim", 2)], Code));
        // Đã hết NVL: quyết toán không cần dòng nào (chỉ đóng lệnh).
        Assert.Null(SubcontractRules.SettlementProblem([new SubcontractBalance(10, 5, 1, 4)], [], Code));
        // Tiêu hao / nhận lại vượt đã giao: báo lỗi dữ liệu.
        Assert.Contains("nhiều hơn đã giao", SubcontractRules.SettlementProblem([new SubcontractBalance(10, 5, 1, 5)], [], Code));
        Assert.Equal("tính vào giá thành", SubcontractRules.TreatmentName("cost"));
    }
}
