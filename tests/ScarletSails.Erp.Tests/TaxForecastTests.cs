using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Thuế trong dự báo dòng tiền: trừ GTGT đầu vào chưa khấu trừ, ước tính kỳ đang mở / kỳ sau, TNDN quý theo lợi nhuận.</summary>
public class TaxForecastTests
{
    private static DateTime D(int y, int m, int d) => new(y, m, d);

    /// <summary>Kỳ tháng, hạn ngày 20 tháng sau (không xét ngày nghỉ).</summary>
    private static (string Label, DateTime End, DateTime Due) Month(DateTime d)
    {
        var end = new DateTime(d.Year, d.Month, DateTime.DaysInMonth(d.Year, d.Month));
        var nx = end.AddDays(1);
        return ($"Tháng {d.Month:00}/{d.Year}", end, new DateTime(nx.Year, nx.Month, 20));
    }

    [Fact]
    public void Vat_without_offset_is_netted_against_input_balance_once()
    {
        VatPeriodIn[] p =
        [
            new("Tháng 10/2026", D(2026, 10, 31), 50, 0, true, 5),       // đã khấu trừ (KT) → giữ nguyên
            new("Tháng 11/2026", D(2026, 11, 30), 40, 40, false, 30),    // quên khấu trừ: đầu vào 30 → còn 10
            new("Tháng 12/2026", D(2026, 12, 31), 25, 25, false, 45),    // số dư 133 = 30 (T11 chưa dùng sổ) + 15 → còn 15 dùng được
        ];
        var n = TaxForecast.NetVat(p);
        Assert.Equal((0m, 50m, 0m), (n[0].Deduction, n[0].Net, n[0].Unpaid));
        Assert.Equal((30m, 10m, 10m), (n[1].Deduction, n[1].Net, n[1].Unpaid));
        Assert.Equal((15m, 10m, 10m), (n[2].Deduction, n[2].Net, n[2].Unpaid));
    }

    [Fact]
    public void Vat_input_above_output_nets_to_zero_and_partial_payment_keeps_rest()
    {
        var n = TaxForecast.NetVat([new("Tháng 11/2026", D(2026, 11, 30), 40, 40, false, 90), new("Tháng 12/2026", D(2026, 12, 31), 100, 70, false, 70)]);
        Assert.Equal((40m, 0m, 0m), (n[0].Deduction, n[0].Net, n[0].Unpaid));
        // Số dư 133 cuối tháng 12 là 70, đã dùng 40 cho tháng 11 → dùng được 30: thuần 70, đã nộp 30 → còn nợ 40.
        Assert.Equal((30m, 70m, 40m), (n[1].Deduction, n[1].Net, n[1].Unpaid));
    }

    [Fact]
    public void Periods_include_all_closed_ones_and_open_ones_due_within_horizon()
    {
        // Khoảng dự báo 1 tuần: tháng 11 hạn 20/12 nằm ngoài nhưng đã kết thúc → vẫn có để lấy bình quân; tháng 12 đang mở, hạn 20/01 → không.
        var p = TaxForecast.Periods(Month, D(2026, 9, 15), D(2026, 12, 9), D(2026, 12, 15));
        Assert.Equal(["Tháng 09/2026", "Tháng 10/2026", "Tháng 11/2026"], p.Select(x => x.Label));
        var q = TaxForecast.Periods(Month, D(2026, 9, 15), D(2026, 12, 9), D(2027, 3, 20));
        Assert.Equal("Tháng 02/2027", q[^1].Label);
    }

    [Fact]
    public void Open_and_future_periods_use_average_of_last_three_closed_minus_recorded()
    {
        var periods = TaxForecast.Periods(Month, D(2026, 8, 1), D(2026, 12, 9), D(2027, 3, 31))
            .Select(p => p.Label switch
            {
                "Tháng 08/2026" => new TaxPeriodIn(p.Label, p.End, p.Due, 999, 999),   // ngoài 3 kỳ gần nhất
                "Tháng 09/2026" => new TaxPeriodIn(p.Label, p.End, p.Due, 90, 90),
                "Tháng 10/2026" => new TaxPeriodIn(p.Label, p.End, p.Due, 120, 120),
                "Tháng 11/2026" => new TaxPeriodIn(p.Label, p.End, p.Due, 100, 100),
                "Tháng 12/2026" => new TaxPeriodIn(p.Label, p.End, p.Due, 40, 40),     // kỳ đang mở đã ghi nhận 40
                _ => new TaxPeriodIn(p.Label, p.End, p.Due, 0, 0),
            }).ToList();
        var e = TaxForecast.Estimate(periods, D(2026, 12, 9), D(2027, 3, 31), 0, "số ghi nhận");
        // Tháng 11 (hạn 20/12) đã kết thúc, số đủ → không ước tính thêm. Tháng 12: 103 − 40. Tháng 01, 02/2027: 103. Tháng 03 hạn 20/04 ngoài khoảng.
        Assert.Equal(["Tháng 12/2026", "Tháng 01/2027", "Tháng 02/2027"], e.Select(x => x.Period));
        Assert.Equal([63m, 103m, 103m], e.Select(x => x.Amount));
        Assert.Equal(40m, e[0].Recorded);
        Assert.Equal("bình quân tháng 09/2026 – tháng 11/2026", e[1].Basis);
        Assert.Equal(D(2027, 1, 20), e[0].Due);
    }

    [Fact]
    public void Advance_payment_reduces_earliest_estimates_and_no_history_means_no_estimate()
    {
        var periods = TaxForecast.Periods(Month, D(2026, 11, 1), D(2026, 12, 9), D(2027, 2, 28))
            .Select(p => new TaxPeriodIn(p.Label, p.End, p.Due, p.Label == "Tháng 11/2026" ? 50 : 0, p.Label == "Tháng 11/2026" ? 50 : 0)).ToList();
        var e = TaxForecast.Estimate(periods, D(2026, 12, 9), D(2027, 2, 28), 70, "số ghi nhận");
        Assert.Equal(["Tháng 01/2027"], e.Select(x => x.Period));     // tháng 12 trừ hết bằng số nộp trước (50), tháng 01 còn 50 − 20
        Assert.Equal((30m, 20m), (e[0].Amount, e[0].AdvanceUsed));
        Assert.Equal("số tháng 11/2026", e[0].Basis);

        var fresh = TaxForecast.Periods(Month, D(2026, 12, 1), D(2026, 12, 9), D(2027, 2, 28))
            .Select(p => new TaxPeriodIn(p.Label, p.End, p.Due, 10, 10)).ToList();
        Assert.Empty(TaxForecast.Estimate(fresh, D(2026, 12, 9), D(2027, 2, 28), 0, "số ghi nhận"));
    }

    [Fact]
    public void Leading_periods_without_tax_are_left_out_of_the_average()
    {
        // Đơn vị lập từ tháng 01 nhưng tháng 10 mới bán hàng: bình quân tháng 10–11 = 150, không phải (0 + 100 + 200) / 3.
        var periods = TaxForecast.Periods(Month, D(2026, 1, 1), D(2026, 12, 9), D(2027, 1, 31))
            .Select(p => new TaxPeriodIn(p.Label, p.End, p.Due, p.Label switch { "Tháng 10/2026" => 100, "Tháng 11/2026" => 200, _ => 0 },
                p.Label switch { "Tháng 10/2026" => 100, "Tháng 11/2026" => 200, _ => 0 })).ToList();
        Assert.Equal(["Tháng 10/2026", "Tháng 11/2026"], TaxForecast.History(periods, D(2026, 12, 9)).Select(p => p.Period));
        var e = TaxForecast.Estimate(periods, D(2026, 12, 9), D(2027, 1, 31), 0, "số ghi nhận");
        Assert.Equal([("Tháng 12/2026", 150m, "bình quân tháng 10/2026 – tháng 11/2026")], e.Select(x => (x.Period, x.Amount, x.Basis)));
        // Kỳ giữa không phát sinh (sau kỳ đầu có phát sinh) vẫn tính là 0.
        var gap = periods.Select(p => p.Period == "Tháng 11/2026" ? p with { Recorded = 0, Expected = 0 } : p).ToList();
        Assert.Equal(50m, TaxForecast.Estimate(gap, D(2026, 12, 9), D(2027, 1, 31), 0, "")[0].Amount);
    }

    [Fact]
    public void Closed_cit_quarter_without_booking_uses_profit_times_rate()
    {
        Assert.Equal(20_000_000m, TaxForecast.CitOf(100_000_000, 20));
        Assert.Equal(0m, TaxForecast.CitOf(-5_000_000, 20));
        Assert.Equal(1_667m, TaxForecast.CitOf(8_333, 20));
        // Quý 3 đã kết thúc (hạn 30/10), chưa ghi nhận → ước tính theo lợi nhuận; quý 4 đang mở → bình quân quý 1–3.
        TaxPeriodIn[] p =
        [
            new("Quý 1/2026", D(2026, 3, 31), D(2026, 4, 30), 10, 10),
            new("Quý 2/2026", D(2026, 6, 30), D(2026, 7, 30), 20, 20),
            new("Quý 3/2026", D(2026, 9, 30), D(2026, 10, 30), 0, 30),
            new("Quý 4/2026", D(2026, 12, 31), D(2027, 2, 1), 0, 0),
        ];
        var e = TaxForecast.Estimate(p, D(2026, 10, 10), D(2027, 3, 31), 0, "lợi nhuận quý × thuế suất 20%");
        Assert.Equal([("Quý 3/2026", 30m, "lợi nhuận quý × thuế suất 20%"), ("Quý 4/2026", 20m, "bình quân quý 1/2026 – quý 3/2026")],
            e.Select(x => (x.Period, x.Amount, x.Basis)));
    }

    [Fact]
    public void Estimated_tax_is_its_own_forecast_line()
    {
        var p = CashForecast.Periods(D(2026, 12, 8), "week", 1);
        var r = CashForecast.Build(p, 100, [new("tax", null, "33311", null, "GTGT", D(2026, 12, 10), 5), new("taxe", null, "3334", null, "TNDN", D(2026, 12, 11), 7)])[0];
        Assert.Equal((5m, 7m, -12m, 88m), (r.TaxOut, r.TaxEstOut, r.Net, r.Closing));
    }

    [Fact]
    public void Projected_open_period_and_import_vat_credit_replace_average()
    {
        TaxPeriodIn P((string Label, DateTime End, DateTime Due) p, decimal rec, decimal credit = 0, decimal? proj = null) =>
            new(p.Label, p.End, p.Due, rec, rec, credit, proj, proj is null ? null : "lợi nhuận đến ngày");
        var raw = TaxForecast.Periods(Month, D(2026, 9, 1), D(2026, 12, 9), D(2027, 2, 28)).ToList();
        var periods = raw.Select(p => p.Label switch
        {
            "Tháng 09/2026" or "Tháng 10/2026" or "Tháng 11/2026" => P(p, 100),
            "Tháng 12/2026" => P(p, 40, proj: 150),             // kỳ đang mở: theo số dự tính 150 thay bình quân 100
            "Tháng 01/2027" => P(p, 0, credit: 30),             // GTGT hàng NK dự kiến khấu trừ 30
            _ => P(p, 0, credit: 500),                          // được trừ nhiều hơn số ước tính → 0
        }).ToList();
        var e = TaxForecast.Estimate(periods, D(2026, 12, 9), D(2027, 3, 31), 0, "số ghi nhận");
        Assert.Equal(["Tháng 12/2026", "Tháng 01/2027"], e.Select(x => x.Period));
        Assert.Equal((110m, "lợi nhuận đến ngày", 0m), (e[0].Amount, e[0].Basis, e[0].CreditUsed));
        Assert.Equal((70m, 30m), (e[1].Amount, e[1].CreditUsed));
        // Kỳ đã kết thúc: không dùng số dự tính / số được trừ.
        var closed = TaxForecast.Estimate([new("Tháng 11/2026", D(2026, 11, 30), D(2026, 12, 20), 0, 80, 50, 999, "x")], D(2026, 12, 9), D(2027, 1, 31), 0, "ghi");
        Assert.Equal((80m, "ghi", 0m), (closed[0].Amount, closed[0].Basis, closed[0].CreditUsed));
    }

    [Fact]
    public void Open_quarter_cit_is_projected_from_profit_to_date_after_thirty_days()
    {
        // Quý 4/2026 (92 ngày), xem 15/11 (46 ngày đã qua): lợi nhuận 100 tr → cả quý 200 tr × 20% = 40 tr.
        Assert.Equal(40_000_000, TaxForecast.CitProjected(100_000_000, D(2026, 10, 1), D(2026, 12, 31), D(2026, 11, 15), 20));
        Assert.Null(TaxForecast.CitProjected(100_000_000, D(2026, 10, 1), D(2026, 12, 31), D(2026, 10, 29), 20));   // mới 29 ngày
        Assert.Null(TaxForecast.CitProjected(100_000_000, D(2027, 1, 1), D(2027, 3, 31), D(2026, 11, 15), 20));     // quý sau
        Assert.Equal(0, TaxForecast.CitProjected(-5_000_000, D(2026, 10, 1), D(2026, 12, 31), D(2026, 11, 15), 20));  // lỗ → 0
    }

    [Fact]
    public void Seasonal_estimate_uses_same_period_last_year_times_trend()
    {
        // Thuế GTGT tháng: năm 2025 tháng 9–12 = 100, 100, 100, 300 (mùa cao điểm tháng 12); năm 2026 tháng 9–11 = 120 → xu hướng 120%;
        // tháng 12/2026 (đang mở) ước 300 × 1,2 = 360 (bình quân chỉ 120).
        var ps = new List<TaxPeriodIn>();
        foreach (var (y, m, v) in new[] { (2025, 9, 100m), (2025, 10, 100m), (2025, 11, 100m), (2025, 12, 300m), (2026, 9, 120m), (2026, 10, 120m), (2026, 11, 120m), (2026, 12, 0m) })
        {
            var end = new DateTime(y, m, DateTime.DaysInMonth(y, m));
            ps.Add(new($"Tháng {m:00}/{y}", end, end.AddDays(20), v, v));
        }
        var e = Assert.Single(TaxForecast.Estimate(ps, new DateTime(2026, 12, 10), new DateTime(2027, 1, 31), 0, "x"));
        Assert.Equal(360, e.Amount);
        Assert.Contains("cùng kỳ năm trước", e.Basis);
        // Thiếu một kỳ năm trước → bình quân như cũ.
        Assert.Equal(120, TaxForecast.Estimate(ps.Where(p => p.Period != "Tháng 10/2025").ToList(), new DateTime(2026, 12, 10), new DateTime(2027, 1, 31), 0, "x").Single().Amount);
        // Xu hướng giới hạn 200%.
        Assert.Equal(2m, TaxForecast.Trend(ps.Select(p => p.End.Year == 2026 ? p with { Expected = p.Expected * 10 } : p).ToList(),
            TaxForecast.History(ps.Select(p => p.End.Year == 2026 ? p with { Expected = p.Expected * 10 } : p).ToList(), new DateTime(2026, 12, 10))));
    }
}
