using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Kiểu giá trị một cột của báo cáo động cơ chung (web định dạng theo kiểu).</summary>
public enum EngineType { Text, Date, Money, Qty, Percent, Price }

/// <summary>Chiều cộng nhóm: Key / Text là biểu thức trên cột của câu nguồn (SQL) hoặc tên khoá trong dòng (nguồn tính bằng C#).</summary>
public sealed record EngineDim(string Code, string Label, string Key, string Text, string Empty);

/// <summary>
/// Chỉ tiêu: Sum = biểu thức cộng trên cột nguồn (SQL) / tên khoá (C#); Calc = tính lại từ các chỉ tiêu đã cộng ở mọi dòng (tỷ lệ, giá bình quân, chênh lệch)
/// — không cộng tỷ lệ.
/// </summary>
public sealed record EngineMeasure(string Code, string Label, EngineType Type, string? Sum, Func<IReadOnlyDictionary<string, decimal>, decimal?>? Calc = null);

/// <summary>Cột chỉ có ở dòng chi tiết (ngày, số chứng từ, diễn giải…).</summary>
public sealed record EngineColumn(string Code, string Label, EngineType Type, string Expr);

/// <summary>Điều kiện lọc: partner / item / warehouse / job (id), account (đầu số tài khoản), select (giá trị trong Options).</summary>
public sealed record EngineFilter(string Code, string Label, string Kind, string Column, (string Value, string Label)[]? Options = null, string? Default = null,
    bool Required = false);

public sealed record EngineReport(
    string Code, string Title, string Description, string Sql, EngineDim[] Dims, EngineMeasure[] Measures, EngineColumn[] Detail,
    string DetailOrder, string? DefaultGroup1, string? DefaultGroup2, bool DraftOption, EngineFilter[] Filters, string Note,
    Func<EngineLoadContext, Task<List<Dictionary<string, object?>>>>? Loader = null);

/// <summary>Tham số chạy cho nguồn tính bằng C#.</summary>
public sealed record EngineLoadContext(System.Data.IDbConnection Conn, int CompanyId, DateTime From, DateTime To, bool Draft, IReadOnlyDictionary<string, object?> Filters);

public sealed record EngineRequest(DateTime From, DateTime To, string? Group1, string? Group2, bool Detail, bool Total, bool Draft, IReadOnlyDictionary<string, string?> Filters);

/// <summary>Dòng lá đưa vào bộ cộng nhóm: khoá / nhãn 2 cấp, giá trị chỉ tiêu (đã cộng ở mức lá hoặc của một dòng chi tiết), cột chi tiết.</summary>
public sealed record EngineLeaf(string? K1, string? L1, string? K2, string? L2, Dictionary<string, decimal> Values, Dictionary<string, object?>? Cells = null);

/// <summary>Dòng kết quả: kind = group (dòng nhóm, có cộng) / row (dòng tổng hợp mức cuối) / detail / total; level 1–2 cho dòng nhóm.</summary>
public sealed record EngineRow(string Kind, int Level, string? Label, Dictionary<string, object?> Cells);

public static class ReportEngineRules
{
    public const int MaxRows = 20000;
    public const string KeyNull = "\u0000";

    /// <summary>Kiểm tham số; trả về (cấp 1, cấp 2, chi tiết) đã chuẩn hoá. Không chọn cộng nhóm → luôn hiện chi tiết.</summary>
    public static (EngineDim? G1, EngineDim? G2, bool Detail) Validate(EngineReport r, EngineRequest q)
    {
        if (q.From > q.To) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        EngineDim? Find(string? code) => string.IsNullOrWhiteSpace(code) ? null
            : r.Dims.FirstOrDefault(d => d.Code == code) ?? throw new ErpException($"Báo cáo không có chiều cộng nhóm \"{code}\".");
        var g1 = Find(q.Group1);
        var g2 = Find(q.Group2);
        if (g2 is not null && g1 is null) throw new ErpException("Chọn cộng nhóm cấp 1 trước khi chọn cấp 2.");
        if (g1 is not null && g2 is not null && g1.Code == g2.Code) throw new ErpException("Cộng nhóm cấp 2 phải khác cấp 1.");
        if (q.Draft && !r.DraftOption) throw new ErpException("Báo cáo này chỉ lấy chứng từ đã ghi sổ.");
        foreach (var f in r.Filters)
        {
            var v = q.Filters.GetValueOrDefault(f.Code);
            if (string.IsNullOrWhiteSpace(v)) { if (f.Required && f.Default is null) throw new ErpException($"Chọn {f.Label.ToLowerInvariant()}."); continue; }
            switch (f.Kind)
            {
                case "partner" or "item" or "warehouse" or "job":
                    if (!int.TryParse(v, out _)) throw new ErpException($"{f.Label} không hợp lệ.");
                    break;
                case "account":
                    if (!System.Text.RegularExpressions.Regex.IsMatch(v.Trim(), "^[0-9]{1,10}$")) throw new ErpException("Tài khoản lọc chỉ gồm chữ số (đầu số tài khoản).");
                    break;
                case "select":
                    if (f.Options is null || !f.Options.Any(o => o.Value == v)) throw new ErpException($"{f.Label} không hợp lệ.");
                    break;
            }
        }
        return (g1, g2, g1 is null || q.Detail);
    }

    /// <summary>Giá trị lọc đã đổi kiểu (id → int, đầu số TK → chuỗi, mặc định của ô chọn).</summary>
    public static Dictionary<string, object?> FilterValues(EngineReport r, EngineRequest q)
        => r.Filters.ToDictionary(f => f.Code, f =>
        {
            var v = q.Filters.GetValueOrDefault(f.Code);
            if (string.IsNullOrWhiteSpace(v)) return f.Default;
            return f.Kind is "partner" or "item" or "warehouse" or "job" ? int.Parse(v) : (object?)v.Trim();
        });

    /// <summary>Tính các chỉ tiêu Calc; trả về ô của dòng (chỉ tiêu cộng + chỉ tiêu tính).</summary>
    public static Dictionary<string, object?> Cells(EngineReport r, IReadOnlyDictionary<string, decimal> sums)
    {
        var cells = new Dictionary<string, object?>();
        var full = r.Measures.Where(m => m.Sum is not null).ToDictionary(m => m.Code, m => sums.GetValueOrDefault(m.Code));
        sums = full;
        foreach (var m in r.Measures)
            cells[m.Code] = m.Calc is null ? sums.GetValueOrDefault(m.Code) : m.Calc(sums) is { } c ? decimal.Round(c, m.Type == EngineType.Percent ? 2 : 4) : null;
        return cells;
    }

    private static Dictionary<string, decimal> Add(Dictionary<string, decimal> acc, IReadOnlyDictionary<string, decimal> v)
    {
        foreach (var (k, x) in v) acc[k] = acc.GetValueOrDefault(k) + x;
        return acc;
    }

    /// <summary>
    /// Dựng bảng kết quả từ dòng lá đã sắp theo (K1, K2): dòng nhóm cấp 1 (cộng) → [nhóm cấp 2 (cộng) →] dòng chi tiết; không chi tiết thì mức cuối là dòng
    /// tổng hợp. Dòng nhóm đặt trước các dòng con (đọc như cây); TỔNG CỘNG cuối bảng.
    /// </summary>
    public static List<EngineRow> Build(EngineReport r, IReadOnlyList<EngineLeaf> leaves, bool hasG1, bool hasG2, bool detail, bool total)
    {
        var rows = new List<EngineRow>();
        var grand = new Dictionary<string, decimal>();
        foreach (var l in leaves) Add(grand, l.Values);

        EngineRow Leaf(EngineLeaf l, string? label)
        {
            var cells = Cells(r, l.Values);
            if (l.Cells is not null) foreach (var (k, v) in l.Cells) cells[k] = v;
            return new(detail ? "detail" : "row", 0, label, cells);
        }

        if (!hasG1)
            rows.AddRange(leaves.Select(l => Leaf(l, null)));
        else
            foreach (var g1 in leaves.GroupBy(l => l.K1 ?? KeyNull))
            {
                var list1 = g1.ToList();
                if (!hasG2)
                {
                    if (detail)
                    {
                        rows.Add(new("group", 1, list1[0].L1, Cells(r, list1.Aggregate(new Dictionary<string, decimal>(), (a, l) => Add(a, l.Values)))));
                        rows.AddRange(list1.Select(l => Leaf(l, null)));
                    }
                    else rows.AddRange(list1.Select(l => Leaf(l, l.L1)));
                    continue;
                }
                rows.Add(new("group", 1, list1[0].L1, Cells(r, list1.Aggregate(new Dictionary<string, decimal>(), (a, l) => Add(a, l.Values)))));
                foreach (var g2 in list1.GroupBy(l => l.K2 ?? KeyNull))
                {
                    var list2 = g2.ToList();
                    if (detail)
                    {
                        rows.Add(new("group", 2, list2[0].L2, Cells(r, list2.Aggregate(new Dictionary<string, decimal>(), (a, l) => Add(a, l.Values)))));
                        rows.AddRange(list2.Select(l => Leaf(l, null)));
                    }
                    else rows.AddRange(list2.Select(l => Leaf(l, l.L2)));
                }
            }
        if (total) rows.Add(new("total", 0, "TỔNG CỘNG", Cells(r, grand)));
        return rows;
    }

    /// <summary>Gom dòng chi tiết (nguồn tính bằng C#) thành dòng lá theo chiều đã chọn — như GROUP BY của nguồn SQL, sắp theo khoá.</summary>
    public static List<EngineLeaf> Aggregate(EngineReport r, List<Dictionary<string, object?>> rows, EngineDim? g1, EngineDim? g2, bool detail)
    {
        static string? S(Dictionary<string, object?> row, string key) => row.GetValueOrDefault(key)?.ToString() is { Length: > 0 } s ? s : null;
        var sumMeasures = r.Measures.Where(m => m.Sum is not null).ToList();
        Dictionary<string, decimal> Vals(Dictionary<string, object?> row)
            => sumMeasures.ToDictionary(m => m.Code, m => row.GetValueOrDefault(m.Sum!) is { } v ? Convert.ToDecimal(v) : 0m);
        EngineLeaf ToLeaf(Dictionary<string, object?> row) => new(
            g1 is null ? null : S(row, g1.Key), g1 is null ? null : S(row, g1.Text) ?? g1.Empty,
            g2 is null ? null : S(row, g2.Key), g2 is null ? null : S(row, g2.Text) ?? g2.Empty,
            Vals(row), detail ? r.Detail.ToDictionary(c => c.Code, c => row.GetValueOrDefault(c.Expr)) : null);
        var leaves = rows.Select(ToLeaf).OrderBy(l => l.K1 is null).ThenBy(l => l.K1, StringComparer.Ordinal)
            .ThenBy(l => l.K2 is null).ThenBy(l => l.K2, StringComparer.Ordinal).ToList();
        if (detail) return leaves;
        return leaves.GroupBy(l => (l.K1, l.K2))
            .Select(g => new EngineLeaf(g.Key.K1, g.First().L1, g.Key.K2, g.First().L2,
                g.Aggregate(new Dictionary<string, decimal>(), (a, l) => Add(a, l.Values)))).ToList();
    }

    /// <summary>Tỷ lệ % an toàn (mẫu 0 → trống).</summary>
    public static decimal? Ratio(decimal num, decimal den) => den == 0 ? null : num * 100m / den;

    public static decimal? Div(decimal num, decimal den) => den == 0 ? null : num / den;
}
