namespace ScarletSails.Erp.Api.Domain;

/// <param name="Unit">"lần", "%", "ngày", "vòng".</param>
/// <param name="Min">Tiêu chuẩn mặc định: cận dưới (null = không có).</param>
/// <param name="Max">Tiêu chuẩn mặc định: cận trên (null = không có).</param>
/// <param name="HigherIsBetter">Tăng là tốt (true), giảm là tốt (false), không đánh giá (null) — dùng cho mũi tên so với kỳ trước.</param>
public sealed record RatioDef(string Group, string Code, string Name, string Unit, string Formula, string Hint,
    decimal? Min = null, decimal? Max = null, bool? HigherIsBetter = null);

public sealed record RatioValue(RatioDef Def, decimal? Value);

/// <summary>
/// Chỉ số phân tích báo cáo tài chính từ chỉ tiêu B01 (cuối kỳ, đầu kỳ) và B02 (trong kỳ). Bình quân = (đầu kỳ + cuối kỳ) / 2.
/// Mẫu số bằng 0 → không tính (null). Tiêu chuẩn mặc định theo mức thông dụng — đơn vị sửa được (135).
/// </summary>
public static class FinancialRatios
{
    public const string Structure = "Cơ cấu tài chính và cơ cấu tài sản";
    public const string Liquidity = "Hệ số thanh toán";
    public const string Efficiency = "Hiệu quả hoạt động";
    public const string Profitability = "Khả năng sinh lời";

    public static readonly RatioDef[] All =
    [
        new(Structure, "debt_assets", "Hệ số nợ (Nợ phải trả / Tổng tài sản)", "%", "[300] / [270]", "Phần tài sản tài trợ bằng nợ", 20, 60, false),
        new(Structure, "equity_ratio", "Hệ số vốn tự có (Vốn chủ sở hữu / Tổng nguồn vốn)", "%", "[400] / [440]", "Phần nguồn vốn là vốn chủ", 40, null, true),
        new(Structure, "debt_equity", "Hệ số nợ trên vốn chủ sở hữu", "%", "[300] / [400]", "Đòn bẩy tài chính", 100, 200, null),
        new(Structure, "long_debt_assets", "Hệ số nợ dài hạn trên tổng tài sản", "%", "Nợ dài hạn [330] / [270]", "", null, 50, false),
        new(Liquidity, "current", "Hệ số khả năng thanh toán hiện hành", "lần", "TS ngắn hạn [100] / Nợ ngắn hạn [310]", "≥ 1: tài sản ngắn hạn đủ trả nợ ngắn hạn", 1, null, true),
        new(Liquidity, "quick", "Hệ số khả năng thanh toán nhanh", "lần", "([100] − Hàng tồn kho [140]) / [310]", "Không tính hàng tồn kho", 1, null, true),
        new(Liquidity, "cash", "Hệ số khả năng thanh toán tức thời", "lần", "Tiền [110] / [310]", "Tiền sẵn có so với nợ ngắn hạn", 0.5m, 1, true),
        new(Liquidity, "interest_coverage", "Hệ số khả năng thanh toán lãi vay", "lần", "(LN trước thuế [50] + Chi phí lãi vay [23]) / [23]", "Lợi nhuận đủ trả lãi vay", 1, null, true),
        new(Efficiency, "inventory_turnover", "Vòng quay hàng tồn kho", "vòng", "Giá vốn [11] / Hàng tồn kho bình quân [140]", "", 4, null, true),
        new(Efficiency, "inventory_days", "Số ngày tồn kho bình quân", "ngày", "Số ngày của kỳ / vòng quay hàng tồn kho", "", null, 90, false),
        new(Efficiency, "receivable_turnover", "Vòng quay khoản phải thu", "vòng", "DT thuần [10] / Phải thu ngắn hạn bình quân [130]", "", 8, null, true),
        new(Efficiency, "receivable_days", "Kỳ thu tiền bình quân", "ngày", "Số ngày của kỳ / vòng quay phải thu", "", null, 45, false),
        new(Efficiency, "payable_turnover", "Vòng quay khoản phải trả", "vòng", "Giá vốn [11] / Phải trả người bán bình quân [311]", "", 8, null, null),
        new(Efficiency, "payable_days", "Kỳ trả nợ bình quân", "ngày", "Số ngày của kỳ / vòng quay phải trả", "", null, 45, null),
        new(Efficiency, "working_capital_turnover", "Vòng quay vốn lưu động", "vòng", "DT thuần [10] / Tài sản ngắn hạn bình quân [100]", "", 3, null, true),
        new(Efficiency, "working_capital_days", "Kỳ luân chuyển vốn lưu động", "ngày", "Số ngày của kỳ / vòng quay vốn lưu động", "", null, 120, false),
        new(Efficiency, "asset_turnover", "Vòng quay tổng tài sản", "vòng", "[10] / Tổng tài sản bình quân", "", null, null, true),
        new(Profitability, "gross_margin", "Biên lợi nhuận gộp", "%", "LN gộp [20] / DT thuần [10]", "", null, null, true),
        new(Profitability, "operating_margin", "Biên lợi nhuận thuần từ HĐKD", "%", "[30] / [10]", "", null, null, true),
        new(Profitability, "net_margin", "Biên lợi nhuận sau thuế", "%", "LNST [60] / [10]", "", null, null, true),
        new(Profitability, "roa", "Tỷ suất lợi nhuận trên tổng tài sản (ROA)", "%", "[60] / Tổng tài sản bình quân", "Trong kỳ báo cáo, chưa quy năm", null, null, true),
        new(Profitability, "roe", "Tỷ suất lợi nhuận trên vốn chủ (ROE)", "%", "[60] / Vốn chủ sở hữu bình quân", "Trong kỳ báo cáo, chưa quy năm", null, null, true),
    ];

    public static List<RatioValue> Compute(IReadOnlyDictionary<string, decimal> end, IReadOnlyDictionary<string, decimal> start,
        IReadOnlyDictionary<string, decimal> pl, int days)
    {
        decimal E(string c) => end.GetValueOrDefault(c);
        decimal A(string c) => (end.GetValueOrDefault(c) + start.GetValueOrDefault(c)) / 2m;
        decimal P(string c) => pl.GetValueOrDefault(c);
        static decimal? Div(decimal a, decimal b, decimal scale = 1) => b == 0 ? null : Math.Round(a / b * scale, 2);
        decimal? Days(decimal? turn) => turn is decimal t && t != 0 ? Math.Round(days / t, 1) : null;
        var invTurn = Div(P("11"), A("140"));
        var recTurn = Div(P("10"), A("130"));
        var payTurn = Div(P("11"), A("311"));
        var wcTurn = Div(P("10"), A("100"));
        var map = new Dictionary<string, decimal?>
        {
            ["debt_assets"] = Div(E("300"), E("270"), 100),
            ["equity_ratio"] = Div(E("400"), E("440"), 100),
            ["debt_equity"] = Div(E("300"), E("400"), 100),
            ["long_debt_assets"] = Div(E("330"), E("270"), 100),
            ["current"] = Div(E("100"), E("310")),
            ["quick"] = Div(E("100") - E("140"), E("310")),
            ["cash"] = Div(E("110"), E("310")),
            ["interest_coverage"] = Div(P("50") + P("23"), P("23")),
            ["inventory_turnover"] = invTurn,
            ["inventory_days"] = Days(invTurn),
            ["receivable_turnover"] = recTurn,
            ["receivable_days"] = Days(recTurn),
            ["payable_turnover"] = payTurn,
            ["payable_days"] = Days(payTurn),
            ["working_capital_turnover"] = wcTurn,
            ["working_capital_days"] = Days(wcTurn),
            ["asset_turnover"] = Div(P("10"), A("270")),
            ["gross_margin"] = Div(P("20"), P("10"), 100),
            ["operating_margin"] = Div(P("30"), P("10"), 100),
            ["net_margin"] = Div(P("60"), P("10"), 100),
            ["roa"] = Div(P("60"), A("270"), 100),
            ["roe"] = Div(P("60"), A("400"), 100),
        };
        return All.Select(d => new RatioValue(d, map[d.Code])).ToList();
    }

    /// <summary>
    /// So với tiêu chuẩn: "low" dưới cận dưới, "high" trên cận trên, "ok" trong khoảng, null khi không có giá trị / tiêu chuẩn.
    /// Chỉ số vòng quay tính trong kỳ được quy năm (× 365 / số ngày) trước khi so vì tiêu chuẩn tính theo năm.
    /// </summary>
    public static string? Assess(RatioDef d, decimal? value, decimal? min, decimal? max, int days)
    {
        if (value is not decimal v || (min is null && max is null)) return null;
        if (d.Unit == "vòng" && days > 0) v = v * 365m / days;
        if (min is decimal lo && v < lo) return "low";
        if (max is decimal hi && v > hi) return "high";
        return "ok";
    }

    /// <summary>Hướng so với kỳ trước: "up" / "down" / "same"; null khi thiếu một kỳ.</summary>
    public static string? Trend(decimal? current, decimal? previous)
        => current is not decimal c || previous is not decimal p ? null : c > p ? "up" : c < p ? "down" : "same";

    /// <summary>
    /// Kỳ so sánh liền trước: kỳ trọn tháng (từ ngày 1 đến cuối tháng) → lùi đúng số tháng; còn lại lùi đúng số ngày.
    /// </summary>
    public static (DateTime From, DateTime To) PreviousPeriod(DateTime from, DateTime to)
    {
        from = from.Date; to = to.Date;
        if (from.Day == 1 && to.AddDays(1).Day == 1)
        {
            var months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
            var pf = from.AddMonths(-months);
            return (pf, from.AddDays(-1));
        }
        var days = (to - from).Days + 1;
        return (from.AddDays(-days), from.AddDays(-1));
    }

    /// <summary>Hiển thị tiêu chuẩn: "H ≥ 1", "H ≤ 45", "20 ≤ H ≤ 60".</summary>
    public static string? StandardLabel(decimal? min, decimal? max)
    {
        static string F(decimal v) => v.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
        return (min, max) switch
        {
            (decimal lo, decimal hi) => $"{F(lo)} ≤ H ≤ {F(hi)}",
            (decimal lo, null) => $"H ≥ {F(lo)}",
            (null, decimal hi) => $"H ≤ {F(hi)}",
            _ => null,
        };
    }
}
