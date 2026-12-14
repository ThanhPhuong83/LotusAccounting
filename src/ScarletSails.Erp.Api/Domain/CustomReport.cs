using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cột tự tính: mã x1…x10 (máy chủ đặt theo thứ tự), tên, kiểu hiển thị, công thức trên chỉ tiêu của nguồn.</summary>
public sealed record CustomFormula(string? Code, string Label, string Type, string Expr);

/// <summary>
/// Thiết kế báo cáo tự định nghĩa (203) — dựng trên một nguồn số liệu có sẵn của động cơ báo cáo (ReportEngineSources), không SQL tự do:
/// cộng nhóm, chi tiết, tổng cộng, nháp, sắp xếp / N nhóm đầu, so sánh kỳ, bộ lọc cố định, cột hiện + thứ tự, cột tự tính.
/// </summary>
public sealed record CustomReportLayout(
    [property: JsonPropertyName("group1")] string? Group1,
    [property: JsonPropertyName("group2")] string? Group2,
    [property: JsonPropertyName("detail")] bool Detail,
    [property: JsonPropertyName("total")] bool Total,
    [property: JsonPropertyName("draft")] bool Draft,
    [property: JsonPropertyName("sort")] string? Sort,
    [property: JsonPropertyName("desc")] bool Desc,
    [property: JsonPropertyName("top")] int? Top,
    [property: JsonPropertyName("compare")] string? Compare,
    [property: JsonPropertyName("cmp_measure")] string? CompareMeasure,
    [property: JsonPropertyName("filters")] Dictionary<string, string?>? Filters,
    [property: JsonPropertyName("columns")] string[]? Columns,
    [property: JsonPropertyName("formulas")] CustomFormula[]? Formulas);

public static class CustomReportRules
{
    public const int MaxFormulas = 10;
    public const string Prefix = "custom/";
    private static readonly string[] Types = ["money", "qty", "price", "percent"];

    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    public static string Code(int id) => Prefix + id;

    public static int? IdOf(string? code)
        => code is not null && code.StartsWith(Prefix, StringComparison.Ordinal) && int.TryParse(code[Prefix.Length..], out var id) && id > 0 ? id : null;

    /// <summary>Chỉ tiêu dùng được trong công thức: chỉ tiêu cộng (có Sum) của nguồn.</summary>
    public static IReadOnlySet<string> FormulaCodes(EngineReport source) => source.Measures.Where(m => m.Sum is not null).Select(m => m.Code).ToHashSet();

    private static EngineType TypeOf(string t) => t switch
    {
        "qty" => EngineType.Qty, "price" => EngineType.Price, "percent" => EngineType.Percent, _ => EngineType.Money,
    };

    /// <summary>Báo cáo dựng từ nguồn + thiết kế: mã custom/&lt;id&gt;, tên riêng, nhóm mặc định, thêm cột tự tính vào chỉ tiêu.</summary>
    public static EngineReport Build(EngineReport source, int id, string name, string? description, CustomReportLayout layout)
    {
        var codes = FormulaCodes(source);
        var extra = (layout.Formulas ?? []).Select(f => new EngineMeasure(f.Code!, f.Label, TypeOf(f.Type), null, ReportFormula.Compile(f.Expr, codes))).ToArray();
        return source with
        {
            Code = Code(id), Title = name,
            Description = string.IsNullOrWhiteSpace(description) ? $"Báo cáo tự thiết kế trên nguồn \"{source.Title}\"." : description.Trim(),
            Measures = [.. source.Measures, .. extra],
            DefaultGroup1 = layout.Group1, DefaultGroup2 = layout.Group1 is null ? null : layout.Group2,
            Note = $"Nguồn số liệu: {source.Title}. " + source.Note
                + (extra.Length == 0 ? "" : " Cột tự tính: " + string.Join("; ", (layout.Formulas ?? []).Select(f => $"{f.Label} = {f.Expr}")) + "."),
        };
    }

    /// <summary>Tham số chạy của thiết kế (như /run, không gồm kỳ) — để kiểm hợp lệ và làm điều kiện mặc định khi mở báo cáo.</summary>
    public static Dictionary<string, string?> Args(CustomReportLayout l)
    {
        var d = new Dictionary<string, string?>
        {
            ["group1"] = l.Group1, ["group2"] = l.Group1 is null ? null : l.Group2, ["detail"] = l.Compare is null ? (l.Detail ? "true" : "false") : "false",
            ["total"] = l.Total ? "true" : "false", ["draft"] = l.Draft ? "true" : null, ["sort"] = l.Sort, ["desc"] = l.Sort is null ? null : (l.Desc ? "true" : "false"),
            ["top"] = l.Group1 is not null && l.Sort is not null && l.Top is { } t ? t.ToString() : null, ["compare"] = l.Compare,
            ["cmp_measure"] = l.Compare is null ? null : l.CompareMeasure,
        };
        foreach (var (k, v) in l.Filters ?? []) if (!string.IsNullOrWhiteSpace(v)) d["f_" + k] = v.Trim();
        return d;
    }

    /// <summary>Kiểm tên, cột tự tính (đặt mã x1…, kiểm công thức), so sánh (không dùng kỳ tự chọn), cột hiện. Trả thiết kế đã chuẩn hoá.</summary>
    public static CustomReportLayout Validate(EngineReport source, string? name, CustomReportLayout l)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) throw new ErpException("Nhập tên báo cáo.");
        if (n.Length > 150) throw new ErpException("Tên báo cáo tối đa 150 ký tự.");
        var formulas = (l.Formulas ?? []).ToList();
        if (formulas.Count > MaxFormulas) throw new ErpException($"Tối đa {MaxFormulas} cột tự tính.");
        var codes = FormulaCodes(source);
        var labels = new HashSet<string>(source.Measures.Select(m => m.Label), StringComparer.OrdinalIgnoreCase);
        var norm = new List<CustomFormula>();
        for (var i = 0; i < formulas.Count; i++)
        {
            var f = formulas[i];
            var label = (f.Label ?? "").Trim();
            if (label.Length == 0) throw new ErpException($"Cột tự tính {i + 1}: nhập tên cột.");
            if (label.Length > 100) throw new ErpException($"Cột tự tính {i + 1}: tên tối đa 100 ký tự.");
            if (!labels.Add(label)) throw new ErpException($"Tên cột \"{label}\" trùng với chỉ tiêu / cột khác.");
            if (!Types.Contains(f.Type)) throw new ErpException($"Cột \"{label}\": kiểu chỉ là tiền, số lượng, đơn giá hoặc tỷ lệ %.");
            try { ReportFormula.Compile(f.Expr, codes); }
            catch (ErpException e) { throw new ErpException($"Cột \"{label}\": {e.Message}"); }
            norm.Add(new($"x{i + 1}", label, f.Type, f.Expr.Trim()));
        }
        if (l.Compare == "custom") throw new ErpException("Báo cáo tự thiết kế không lưu so sánh với kỳ tự chọn (ngày cố định) — chọn kỳ trước / cùng kỳ năm trước.");
        if (l.Top is { } top && top is < 1 or > 1000) throw new ErpException("Số nhóm đầu từ 1 đến 1000.");
        var filters = (l.Filters ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => (string?)kv.Value!.Trim());
        var unknownFilter = filters.Keys.FirstOrDefault(k => source.Filters.All(f => f.Code != k));
        if (unknownFilter is not null) throw new ErpException($"Báo cáo nguồn không có điều kiện lọc \"{unknownFilter}\".");
        var allowed = new HashSet<string>(["label", .. source.Detail.Select(c => c.Code), .. source.Measures.Select(m => m.Code), .. norm.Select(f => f.Code!)]);
        var cols = (l.Columns ?? []).Distinct().ToArray();
        var bad = cols.FirstOrDefault(c => !allowed.Contains(c) && !Regex.IsMatch(c, @"^cmp(_diff|_pct)?(\.[a-z0-9_]+)?$"));
        if (bad is not null) throw new ErpException($"Cột \"{bad}\" không có trong báo cáo.");
        return l with { Formulas = [.. norm], Filters = filters, Columns = cols.Length == 0 ? null : cols };
    }
}
