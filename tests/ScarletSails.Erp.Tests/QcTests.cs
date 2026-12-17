using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Kiểm tra chất lượng khi nhập (158): kế hoạch kiểm, xét đạt chỉ tiêu, kết luận, chỗ giữ hàng không đạt, kiểm lần xử lý.</summary>
public class QcTests
{
    private static QcCriterion C(string name, string kind, decimal? min = null, decimal? max = null, string? unit = null)
        => new(name, kind, unit, min, max, null);

    [Fact]
    public void Plan_validation_normalises_and_rejects_bad_criteria()
    {
        var ok = QcRules.ValidatePlan(" KG1 ", "Nong san", null, 5, [C(" Ngoai quan ", "check", 1, 2, "x"), C("Do am", "measure", null, 12, " % ")]);
        Assert.Equal(2, ok.Count);
        Assert.Equal(("Ngoai quan", null, null, null), (ok[0].Name, ok[0].Unit, ok[0].Min, ok[0].Max));   // định tính bỏ giới hạn / đơn vị
        Assert.Equal(("%", 12m), (ok[1].Unit, ok[1].Max!.Value));
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", 1, 5, [C("a", "check")]));          // cả mặt hàng lẫn nhóm
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", null, null, [C("a", "check")]));    // không chọn
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", 1, null, []));
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", 1, null, [C("a", "measure")]));    // định lượng thiếu giới hạn
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", 1, null, [C("a", "measure", 5, 4)]));
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", 1, null, [C("a", "check"), C("A", "check")]));   // trùng tên
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan("K", "N", 1, null, [C("a", "visual")]));
        Assert.Throws<ErpException>(() => QcRules.ValidatePlan(" ", "N", 1, null, [C("a", "check")]));
    }

    [Fact]
    public void Measured_criterion_passes_inside_limits()
    {
        Assert.True(QcRules.Passed("measure", 9.5m, 10.5m, 9.5m, false));
        Assert.True(QcRules.Passed("measure", 9.5m, 10.5m, 10.5m, null));
        Assert.False(QcRules.Passed("measure", 9.5m, 10.5m, 10.51m, true));
        Assert.False(QcRules.Passed("measure", null, 12, 13, null));
        Assert.True(QcRules.Passed("measure", 1, null, 100, null));
        Assert.Null(QcRules.Passed("measure", 1, 2, null, true));
        Assert.False(QcRules.Passed("check", null, null, null, false));
        Assert.Null(QcRules.Passed("check", null, null, 5, null));
    }

    [Fact]
    public void Decision_requires_full_results_balanced_quantities_and_reason()
    {
        var d0 = new DateTime(2026, 3, 2);
        var d1 = new DateTime(2026, 3, 6);
        QcRules.ValidateDecision(90, 80, 10, d0, d1, "Do am", [true, false], false, 0);
        QcRules.ValidateDecision(90, 90, 0, d0, d0, null, [], false, 0);
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(90, 80, 5, d0, d1, "x", [true], false, 0));
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(90, 80, 10, d0, d1, " ", [true], false, 0));
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(90, 80, 10, d0, d0.AddDays(-1), "x", [true], false, 0));
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(90, 80, 10, d0, d1, "x", [true, null], false, 0));
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(90, 91, -1, d0, d1, "x", [], false, 0));
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(1, 0.9999m, 0.0001m, d0, d1, "x", [], false, 0));
        // serial: số không đạt nguyên, chọn đủ serial; không theo dõi serial thì không chọn
        QcRules.ValidateDecision(3, 2, 1, d0, d1, "x", [], true, 1);
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(3, 2, 1, d0, d1, "x", [], true, 0));
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(3, 2.5m, 0.5m, d0, d1, "x", [], true, 1));
        Assert.Throws<ErpException>(() => QcRules.ValidateDecision(3, 2, 1, d0, d1, "x", [], false, 1));
    }

    [Fact]
    public void Locations_follow_dispositions_and_transfers()
    {
        var moves = new List<QcMove>
        {
            new("return", 4, 1, null, null, null, []),
            new("transfer", 3, 1, null, 2, 7, []),
            new("scrap", 1, 2, 7, null, null, []),
        };
        var locs = QcRules.Locations(1, null, 10, moves);
        Assert.Equal([new QcLocation(1, null, 3), new QcLocation(2, 7, 2)], locs);
        Assert.Empty(QcRules.Locations(1, null, 0, []));
        // huỷ lần chuyển kho mà kho đến đã xử lý tiếp → chỗ đến âm
        Assert.Contains(QcRules.Locations(1, null, 10, [moves[0], moves[2]]), l => l.Quantity < 0);
    }

    [Fact]
    public void Serial_locations_track_transfers_and_drop_disposed()
    {
        var moves = new List<QcMove>
        {
            new("transfer", 2, 1, null, 2, null, [11, 12]),
            new("scrap", 1, 2, null, null, null, [11]),
        };
        var at = QcRules.SerialLocations(1, 5, [10, 11, 12], moves);
        Assert.Equal((1, (int?)5), at[10]);
        Assert.Equal((2, (int?)null), at[12]);
        Assert.False(at.ContainsKey(11));
    }

    [Fact]
    public void Disposition_kinds_depend_on_source()
    {
        Assert.True(QcRules.Allows("MH", "return"));
        Assert.True(QcRules.Allows("NK", "return"));
        Assert.False(QcRules.Allows("TL", "return"));
        Assert.False(QcRules.Allows("SX", "return"));
        foreach (var s in QcRules.Sources)
            foreach (var k in new[] { "concession", "scrap", "transfer", "downgrade" })
                Assert.True(QcRules.Allows(s, k));
        Assert.False(QcRules.Allows("MH", "sell"));
    }

    [Fact]
    public void Disposition_validation()
    {
        var dec = new DateTime(2026, 3, 6);
        var locs = new List<QcLocation> { new(1, null, 10), new(2, 7, 2) };
        var none = new Dictionary<long, (int, int?)>();
        void V(string source, QcMove m, DateTime? date = null, string? acc = null, decimal amount = 0, bool serial = false,
            IReadOnlyDictionary<long, (int, int?)>? at = null)
            => QcRules.ValidateMove(source, dec, date ?? dec, m, locs, at ?? none, serial, acc, amount);
        V("MH", new("return", 4, 1, null, null, null, []));
        V("MH", new("concession", 2, 1, null, null, null, []), amount: 5000);
        V("SX", new("concession", 2, 1, null, null, null, []));
        V("TL", new("scrap", 2, 2, 7, null, null, []), acc: "811");
        V("MH", new("transfer", 2, 1, null, 2, null, []));
        Assert.Throws<ErpException>(() => V("MH", new("return", 4, 1, null, null, null, []), dec.AddDays(-1)));
        Assert.Throws<ErpException>(() => V("MH", new("return", 11, 1, null, null, null, [])));
        Assert.Throws<ErpException>(() => V("MH", new("return", 1, 3, null, null, null, [])));            // chỗ không có hàng
        Assert.Throws<ErpException>(() => V("MH", new("return", 1, 2, null, null, null, [])));            // kho 2 nhưng không đúng vị trí
        Assert.Throws<ErpException>(() => V("TL", new("return", 1, 1, null, null, null, [])));
        Assert.Throws<ErpException>(() => V("MH", new("scrap", 1, 1, null, null, null, [])));             // thiếu TK
        Assert.Throws<ErpException>(() => V("MH", new("return", 1, 1, null, null, null, []), acc: "811"));
        Assert.Throws<ErpException>(() => V("MH", new("transfer", 1, 1, null, null, null, [])));
        Assert.Throws<ErpException>(() => V("MH", new("transfer", 1, 2, 7, 2, 7, [])));                   // trùng chỗ
        Assert.Throws<ErpException>(() => V("MH", new("scrap", 1, 1, null, 2, null, []), acc: "811"));    // kho đến chỉ cho chuyển kho
        Assert.Throws<ErpException>(() => V("SX", new("concession", 1, 1, null, null, null, []), amount: 1000));   // giảm giá chỉ hàng mua
        Assert.Throws<ErpException>(() => V("MH", new("scrap", 1, 1, null, null, null, []), acc: "811", amount: 1000));
        Assert.Throws<ErpException>(() => V("MH", new("return", 0, 1, null, null, null, [])));
        Assert.Throws<ErpException>(() => V("MH", new("return", 1, 1, null, null, null, [5])));            // không theo dõi serial
        var at = new Dictionary<long, (int, int?)> { [5] = (1, null), [6] = (2, 7) };
        V("MH", new("return", 1, 1, null, null, null, [5]), serial: true, at: at);
        Assert.Throws<ErpException>(() => V("MH", new("return", 1, 1, null, null, null, [6]), serial: true, at: at));   // serial ở chỗ khác
        Assert.Throws<ErpException>(() => V("MH", new("return", 2, 1, null, null, null, [5]), serial: true, at: at));
        Assert.Throws<ErpException>(() => V("MH", new("return", 1.5m, 1, null, null, null, [5]), serial: true, at: at));
        // Hạ cấp (282): không chọn TK, không chọn kho đến; mọi nguồn hàng.
        V("SX", new("downgrade", 3, 1, null, null, null, []));
        Assert.Equal("Hạ cấp sang mã khác", QcRules.KindName("downgrade"));
        Assert.Throws<ErpException>(() => V("MH", new("downgrade", 1, 1, null, null, null, []), acc: "632"));
        Assert.Throws<ErpException>(() => V("MH", new("downgrade", 1, 1, null, 2, null, [])));
        Assert.Throws<ErpException>(() => V("MH", new("downgrade", 11, 1, null, null, null, [])));
    }

    [Fact]
    public void Inspection_number_by_receipt_month()
    {
        Assert.Equal("KT2603-0001", QcRules.Number(new DateTime(2026, 3, 2), 1));
        Assert.Equal("KT2612-0123", QcRules.Number(new DateTime(2026, 12, 31), 123));
    }

    [Fact]
    public void Supplier_score_takes_inspection_criterion_when_weighted()
    {
        var w0 = SupplierWeights.Default;
        Assert.Equal(0, w0.Inspection);
        var s0 = SupplierScore.Combine(100, 100, 100, 100, w0, 50);
        Assert.Equal(100m, s0.Total);                  // trọng số 0: chỉ hiện điểm, không vào tổng
        Assert.Equal(50m, s0.Inspection);
        var s1 = SupplierScore.Combine(100, 100, 100, 100, w0 with { Inspection = 100 }, 50);
        Assert.Equal(75m, s1.Total);
        Assert.Equal(100m, SupplierScore.Combine(100, null, null, null, w0 with { Inspection = 50 }, null).Total);   // không có số liệu → bỏ
        Assert.Throws<ErpException>(() => new SupplierWeights(0, 0, 0, 0, 101).Validate());
        new SupplierWeights(0, 0, 0, 0, 10).Validate();
    }
}
