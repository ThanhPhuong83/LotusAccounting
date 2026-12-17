using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Chất lượng trong sản xuất (272).</summary>
public class ProductionQualityTests
{
    private static OpState Op(int seq, decimal good, decimal scrap = 0, decimal pending = 0, bool qc = false, decimal released = 0) => new(seq, "CĐ", good, scrap, pending, qc, released);

    [Fact]
    public void Next_operation_waits_for_the_passed_quantity()
    {
        Assert.Null(ProductionQuality.ProgressProblem([Op(10, 100, qc: true, released: 60), Op(20, 50, 5, 5)]));
        Assert.Contains("mới kiểm đạt 60", ProductionQuality.ProgressProblem([Op(10, 100, qc: true, released: 60), Op(20, 50, 5, 6)]));
        Assert.Null(ProductionQuality.ProgressProblem([Op(10, 100), Op(20, 95, 5)]));
        Assert.Contains("vượt SL đạt", ProductionQuality.ProgressProblem([Op(10, 90), Op(20, 95)]));
    }

    [Fact]
    public void Rework_cannot_exceed_what_is_waiting()
        => Assert.Contains("chờ làm lại", ProductionQuality.ProgressProblem([Op(10, 100, pending: -1)]));

    [Fact]
    public void Last_operation_cannot_require_a_check()
    {
        ProductionQuality.EnsureQcNotLast([(10, true), (20, false)]);
        Assert.Throws<ErpException>(() => ProductionQuality.EnsureQcNotLast([(10, false), (20, true)]));
    }

    [Fact]
    public void Reasons_must_fit_the_quantity()
    {
        ProductionQuality.ValidateDefects("Hỏng", 5, [(1, 3), (2, 1)], false);
        Assert.Throws<ErpException>(() => ProductionQuality.ValidateDefects("Hỏng", 5, [(1, 3), (2, 1)], true));
        Assert.Throws<ErpException>(() => ProductionQuality.ValidateDefects("Hỏng", 5, [(1, 6)], false));
        Assert.Throws<ErpException>(() => ProductionQuality.ValidateDefects("Hỏng", 5, [(1, 1), (1, 1)], false));
    }

    [Fact]
    public void Decision_must_add_up()
    {
        var d = new DateTime(2026, 12, 17);
        ProductionQuality.ValidateDecision(true, 100, 90, 4, 6, 10, d, d, [true], true);
        Assert.Throws<ErpException>(() => ProductionQuality.ValidateDecision(true, 100, 90, 4, 5, 9, d, d, [], true));
        Assert.Throws<ErpException>(() => ProductionQuality.ValidateDecision(true, 100, 90, 4, 6, 10, d, d, [null], true));
        Assert.Throws<ErpException>(() => ProductionQuality.ValidateDecision(false, 100, 90, 0, 0, 10, d, d, [], false));
        Assert.Throws<ErpException>(() => ProductionQuality.ValidateDecision(false, 100, 100, 0, 0, 0, d, d.AddDays(-1), [], false));
    }

    [Fact]
    public void Report_moves_through_its_stages()
    {
        var t = new DateTime(2026, 12, 1);
        Assert.Equal("new", ProductionQuality.Stage("open", [], null, false));
        Assert.Equal("ready", ProductionQuality.Stage("open", [], null, true));
        Assert.Equal("acting", ProductionQuality.Stage("open", [new(null, t)], null, false));
        Assert.Equal("verifying", ProductionQuality.Stage("open", [new(t, t)], null, false));
        Assert.Equal("ready", ProductionQuality.Stage("open", [new(t, t)], new(true, t.AddDays(1)), false));
        // Kiểm lại chưa hiệu lực: phải có việc mới, xong việc mới thì kiểm lại lần nữa.
        Assert.Equal("acting", ProductionQuality.Stage("open", [new(t, t)], new(false, t.AddDays(1)), false));
        Assert.Equal("verifying", ProductionQuality.Stage("open", [new(t, t), new(t.AddDays(3), t.AddDays(2))], new(false, t.AddDays(1)), false));
        Assert.Null(ProductionQuality.CloseProblem("rework", "Sai dao cắt", "ready"));
        Assert.NotNull(ProductionQuality.CloseProblem("rework", null, "ready"));
        Assert.NotNull(ProductionQuality.CloseProblem("rework", "Sai dao cắt", "verifying"));
    }
}
