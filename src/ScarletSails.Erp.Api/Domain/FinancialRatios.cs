namespace ScarletSails.Erp.Api.Domain;

/// <param name="Unit">"lần", "%", "ngày", "vòng".</param>
public sealed record RatioDef(string Group, string Code, string Name, string Unit, string Formula, string Hint);

public sealed record RatioValue(RatioDef Def, decimal? Value);

/// <summary>
/// Chỉ số phân tích báo cáo tài chính từ chỉ tiêu B01 (cuối kỳ, đầu kỳ) và B02 (trong kỳ). Bình quân = (đầu kỳ + cuối kỳ) / 2.
/// Mẫu số bằng 0 → không tính (null).
/// </summary>
public static class FinancialRatios
{
    public static readonly RatioDef[] All =
    [
        new("Khả năng thanh toán", "current", "Hệ số thanh toán hiện hành", "lần", "TS ngắn hạn [100] / Nợ ngắn hạn [310]", "≥ 1: tài sản ngắn hạn đủ trả nợ ngắn hạn"),
        new("Khả năng thanh toán", "quick", "Hệ số thanh toán nhanh", "lần", "([100] − Hàng tồn kho [140]) / [310]", "Không tính hàng tồn kho"),
        new("Khả năng thanh toán", "cash", "Hệ số thanh toán tức thời", "lần", "Tiền [110] / [310]", "Tiền sẵn có so với nợ ngắn hạn"),
        new("Cơ cấu vốn", "debt_assets", "Nợ phải trả / Tổng tài sản", "%", "[300] / [270]", "Phần tài sản tài trợ bằng nợ"),
        new("Cơ cấu vốn", "debt_equity", "Nợ phải trả / Vốn chủ sở hữu", "lần", "[300] / [400]", "Đòn bẩy tài chính"),
        new("Cơ cấu vốn", "equity_ratio", "Tỷ suất tự tài trợ", "%", "[400] / [440]", "Phần nguồn vốn là vốn chủ"),
        new("Khả năng sinh lời", "gross_margin", "Biên lợi nhuận gộp", "%", "LN gộp [20] / DT thuần [10]", ""),
        new("Khả năng sinh lời", "operating_margin", "Biên lợi nhuận thuần từ HĐKD", "%", "[30] / [10]", ""),
        new("Khả năng sinh lời", "net_margin", "Biên lợi nhuận sau thuế", "%", "LNST [60] / [10]", ""),
        new("Khả năng sinh lời", "roa", "Tỷ suất lợi nhuận trên tổng tài sản (ROA)", "%", "[60] / Tổng tài sản bình quân", "Trong kỳ báo cáo, chưa quy năm"),
        new("Khả năng sinh lời", "roe", "Tỷ suất lợi nhuận trên vốn chủ (ROE)", "%", "[60] / Vốn chủ sở hữu bình quân", "Trong kỳ báo cáo, chưa quy năm"),
        new("Hiệu quả hoạt động", "inventory_turnover", "Vòng quay hàng tồn kho", "vòng", "Giá vốn [11] / Hàng tồn kho bình quân", ""),
        new("Hiệu quả hoạt động", "inventory_days", "Số ngày tồn kho bình quân", "ngày", "Số ngày của kỳ / vòng quay hàng tồn kho", ""),
        new("Hiệu quả hoạt động", "receivable_turnover", "Vòng quay phải thu ngắn hạn", "vòng", "DT thuần [10] / Phải thu ngắn hạn bình quân [130]", ""),
        new("Hiệu quả hoạt động", "receivable_days", "Kỳ thu tiền bình quân", "ngày", "Số ngày của kỳ / vòng quay phải thu", ""),
        new("Hiệu quả hoạt động", "asset_turnover", "Vòng quay tổng tài sản", "vòng", "[10] / Tổng tài sản bình quân", ""),
    ];

    public static List<RatioValue> Compute(IReadOnlyDictionary<string, decimal> end, IReadOnlyDictionary<string, decimal> start,
        IReadOnlyDictionary<string, decimal> pl, int days)
    {
        decimal E(string c) => end.GetValueOrDefault(c);
        decimal A(string c) => (end.GetValueOrDefault(c) + start.GetValueOrDefault(c)) / 2m;
        decimal P(string c) => pl.GetValueOrDefault(c);
        static decimal? Div(decimal a, decimal b, decimal scale = 1) => b == 0 ? null : Math.Round(a / b * scale, 2);
        var invTurn = Div(P("11"), A("140"));
        var recTurn = Div(P("10"), A("130"));
        var map = new Dictionary<string, decimal?>
        {
            ["current"] = Div(E("100"), E("310")),
            ["quick"] = Div(E("100") - E("140"), E("310")),
            ["cash"] = Div(E("110"), E("310")),
            ["debt_assets"] = Div(E("300"), E("270"), 100),
            ["debt_equity"] = Div(E("300"), E("400")),
            ["equity_ratio"] = Div(E("400"), E("440"), 100),
            ["gross_margin"] = Div(P("20"), P("10"), 100),
            ["operating_margin"] = Div(P("30"), P("10"), 100),
            ["net_margin"] = Div(P("60"), P("10"), 100),
            ["roa"] = Div(P("60"), A("270"), 100),
            ["roe"] = Div(P("60"), A("400"), 100),
            ["inventory_turnover"] = invTurn,
            ["inventory_days"] = invTurn is decimal it && it != 0 ? Math.Round(days / it, 1) : null,
            ["receivable_turnover"] = recTurn,
            ["receivable_days"] = recTurn is decimal rt && rt != 0 ? Math.Round(days / rt, 1) : null,
            ["asset_turnover"] = Div(P("10"), A("270")),
        };
        return All.Select(d => new RatioValue(d, map[d.Code])).ToList();
    }
}
