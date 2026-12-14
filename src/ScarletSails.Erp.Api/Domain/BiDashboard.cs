using System.Text.Json.Serialization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Một ô của dashboard BI (204): báo cáo (mã báo cáo phân tích hoặc custom/&lt;id&gt;), dạng (kpi / bar / line / table), chỉ tiêu, chiều cộng nhóm (bar / line / table),
/// kỳ tương đối, so sánh kỳ (chỉ KPI), N nhóm lớn nhất (bar / table), lọc cố định, chứng từ nháp, độ rộng 1–3 cột lưới.
/// </summary>
public sealed record BiWidget(
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("report")] string? Report,
    [property: JsonPropertyName("kind")] string? Kind,
    [property: JsonPropertyName("measure")] string? Measure,
    [property: JsonPropertyName("group")] string? Group,
    [property: JsonPropertyName("period")] string? Period,
    [property: JsonPropertyName("compare")] string? Compare,
    [property: JsonPropertyName("top")] int? Top,
    [property: JsonPropertyName("filters")] Dictionary<string, string?>? Filters,
    [property: JsonPropertyName("draft")] bool Draft,
    [property: JsonPropertyName("width")] int Width);

public sealed record BiPoint(
    [property: JsonPropertyName("label")] string? Label, [property: JsonPropertyName("value")] decimal? Value, [property: JsonPropertyName("other")] bool Other);

public static class BiRules
{
    /// <summary>Nhãn tháng của chiều Tháng (ReportEngineSources.Month): "Tháng MM/yyyy".</summary>
    public static string MonthLabel(DateTime d) => $"Tháng {d.Month:00}/{d.Year}";

    /// <summary>Điểm của đường theo tháng: đủ các tháng từ <paramref name="from"/> đến <paramref name="to"/> (thiếu = 0); điểm ngoài kỳ / không ngày giữ ở cuối.</summary>
    public static List<BiPoint> FillMonths(IReadOnlyList<BiPoint> points, DateTime from, DateTime to)
    {
        var byLabel = points.Where(p => p.Label is not null).GroupBy(p => p.Label!).ToDictionary(g => g.Key, g => g.First());
        var list = new List<BiPoint>();
        for (var m = new DateTime(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
        {
            var label = MonthLabel(m);
            list.Add(byLabel.Remove(label, out var p) ? p : new BiPoint(label, 0, false));
        }
        list.AddRange(points.Where(p => p.Label is null || byLabel.ContainsKey(p.Label)));
        return list;
    }

    public const int MaxWidgets = 12;
    public const int MaxTop = 50;
    public static readonly string[] Kinds = ["kpi", "bar", "line", "table"];

    /// <summary>Kỳ tương đối — "này" tính đến hôm nay (số liệu đến thời điểm xem), "trước" là kỳ đủ.</summary>
    public static readonly (string Code, string Label)[] Periods =
    [
        ("today", "Hôm nay"), ("this_month", "Tháng này"), ("prev_month", "Tháng trước"), ("this_quarter", "Quý này"), ("prev_quarter", "Quý trước"),
        ("this_year", "Năm nay"), ("prev_year", "Năm trước"), ("last_12_months", "12 tháng gần nhất"),
    ];

    public static string PeriodLabel(string code) => Periods.FirstOrDefault(p => p.Code == code).Label ?? code;

    public static (DateTime From, DateTime To) Range(string period, DateTime today)
    {
        var d = today.Date;
        var month = new DateTime(d.Year, d.Month, 1);
        var quarter = new DateTime(d.Year, (d.Month - 1) / 3 * 3 + 1, 1);
        var year = new DateTime(d.Year, 1, 1);
        return period switch
        {
            "today" => (d, d),
            "this_month" => (month, d),
            "prev_month" => (month.AddMonths(-1), month.AddDays(-1)),
            "this_quarter" => (quarter, d),
            "prev_quarter" => (quarter.AddMonths(-3), quarter.AddDays(-1)),
            "this_year" => (year, d),
            "prev_year" => (year.AddYears(-1), year.AddDays(-1)),
            "last_12_months" => (month.AddMonths(-11), d),
            _ => throw new ErpException($"Kỳ \"{period}\" không hợp lệ."),
        };
    }

    /// <summary>Kiểm cấu trúc ô dựa trên báo cáo đã có (quyền xem kiểm ở endpoint). Trả ô đã chuẩn hoá.</summary>
    public static BiWidget Validate(BiWidget w, EngineReport r, int index)
    {
        var at = $"Ô {index + 1}";
        var kind = w.Kind ?? "";
        if (!Kinds.Contains(kind)) throw new ErpException($"{at}: dạng hiển thị chỉ là chỉ số, biểu đồ cột, biểu đồ đường hoặc bảng.");
        var title = (w.Title ?? "").Trim();
        if (title.Length > 100) throw new ErpException($"{at}: tiêu đề tối đa 100 ký tự.");
        if (r.Measures.All(m => m.Code != w.Measure)) throw new ErpException($"{at}: báo cáo \"{r.Title}\" không có chỉ tiêu \"{w.Measure}\".");
        if (Periods.All(p => p.Code != w.Period)) throw new ErpException($"{at}: kỳ \"{w.Period}\" không hợp lệ.");
        EngineDim? dim = null;
        if (kind == "kpi")
        {
            if (w.Compare is not (null or "prev" or "year")) throw new ErpException($"{at}: so sánh chỉ là kỳ trước hoặc cùng kỳ năm trước.");
        }
        else
        {
            if (w.Compare is not null) throw new ErpException($"{at}: chỉ ô chỉ số mới so sánh kỳ.");
            dim = r.Dims.FirstOrDefault(d => d.Code == w.Group) ?? throw new ErpException($"{at}: chọn chiều cộng nhóm của báo cáo \"{r.Title}\".");
            if (kind == "line" && !dim.Time) throw new ErpException($"{at}: biểu đồ đường cần cộng nhóm theo thời gian (tháng).");
        }
        if (w.Top is { } t && (t < 1 || t > MaxTop)) throw new ErpException($"{at}: số nhóm từ 1 đến {MaxTop}.");
        if (w.Draft && !r.DraftOption) throw new ErpException($"{at}: báo cáo \"{r.Title}\" chỉ lấy chứng từ đã ghi sổ.");
        var filters = (w.Filters ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => (string?)kv.Value!.Trim());
        if (filters.Keys.FirstOrDefault(k => r.Filters.All(f => f.Code != k)) is { } bad) throw new ErpException($"{at}: báo cáo không có điều kiện lọc \"{bad}\".");
        return w with
        {
            Title = title.Length == 0 ? null : title, Group = dim?.Code, Compare = kind == "kpi" ? w.Compare : null,
            Top = kind is "bar" or "table" ? w.Top ?? 10 : null, Filters = filters, Width = Math.Clamp(w.Width == 0 ? 1 : w.Width, 1, 3),
        };
    }

    /// <summary>Tham số chạy báo cáo cho một ô (như query string của /run).</summary>
    public static Dictionary<string, string?> Args(BiWidget w, DateTime from, DateTime to)
    {
        var d = new Dictionary<string, string?>
        {
            ["from"] = from.ToString("yyyy-MM-dd"), ["to"] = to.ToString("yyyy-MM-dd"), ["group1"] = w.Kind == "kpi" ? null : w.Group, ["detail"] = "false",
            ["total"] = "true", ["draft"] = w.Draft ? "true" : null,
            ["sort"] = w.Kind is "bar" or "table" ? w.Measure : null, ["desc"] = w.Kind is "bar" or "table" ? "true" : null,
            ["top"] = w.Kind is "bar" or "table" ? (w.Top ?? 10).ToString() : null,
        };
        foreach (var (k, v) in w.Filters ?? []) if (!string.IsNullOrWhiteSpace(v)) d["f_" + k] = v;
        return d;
    }
}
