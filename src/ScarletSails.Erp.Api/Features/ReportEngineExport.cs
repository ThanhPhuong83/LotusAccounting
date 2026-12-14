using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Bảng Excel dựng từ một lần chạy báo cáo phân tích (xuất phía máy chủ). Doc giữ các ô JsonElement — huỷ sau khi ghi tệp.</summary>
public sealed record EngineExport(XlsxRequest Request, JsonDocument Doc, string FileName) : IDisposable
{
    public void Dispose() => Doc.Dispose();
}

/// <summary>
/// Dựng yêu cầu Excel cho báo cáo phân tích như màn web: cột "label" (nhóm / diễn giải, khi có cộng nhóm) + cột dòng chi tiết (khi hiện chi tiết) + chỉ tiêu
/// + cột so sánh kỳ; thứ tự và cột ẩn theo danh sách mã web gửi (rỗng = như khai báo). Nhãn dòng thụt lề như màn hình.
/// </summary>
public static class ReportEngineExport
{
    public const string LabelCode = "label";

    private static string? XlsxType(EngineType t) => t switch
    {
        EngineType.Money => "money", EngineType.Date => "date", EngineType.Text => null, _ => "number",
    };

    public static EngineExport Request(EngineReport r, ReportEngineEndpoints.EngineRun x, IReadOnlyList<string> codes, string title, string? subtitle,
        string? labelTitle, string? fileName)
    {
        var groups = x.Cmp is null ? [] : ReportEngineRules.CompareColumnGroups(r, x.Q);
        var compare = groups.SelectMany(g => g.Columns).ToArray();
        var measures = r.Measures.Concat(compare).ToDictionary(m => m.Code);
        var detail = x.Detail ? r.Detail.ToDictionary(c => c.Code) : [];
        var hasLabel = x.G1 is not null;

        // Mặc định: như khai báo — cột so sánh ngay sau chỉ tiêu được so sánh.
        var list = codes.Count > 0 ? codes.ToList()
            : [.. hasLabel ? [LabelCode] : Array.Empty<string>(), .. detail.Keys,
               .. r.Measures.SelectMany(m => new[] { m.Code }.Concat(groups.Where(g => g.Measure.Code == m.Code).SelectMany(g => g.Columns.Select(c => c.Code))))];
        if (list.Count > 200) throw new ErpException("Tối đa 200 cột.");
        if (list.Distinct().Count() != list.Count) throw new ErpException("Cột xuất bị trùng.");
        // Cột không có trong lần chạy này (vd cột chi tiết khi không hiện chi tiết, cột nhóm khi không cộng nhóm) bỏ qua; mã lạ → lỗi.
        var known = new HashSet<string>(r.Measures.Select(m => m.Code).Concat(r.Detail.Select(c => c.Code))
            .Concat([LabelCode, EngineCompare.Value, EngineCompare.Diff, EngineCompare.Pct]).Concat(compare.Select(c => c.Code)));
        if (list.FirstOrDefault(c => !known.Contains(c)) is { } bad) throw new ErpException($"Báo cáo không có cột \"{bad}\".");
        list = list.Where(c => (c == LabelCode && hasLabel) || detail.ContainsKey(c) || measures.ContainsKey(c)).ToList();
        if (list.Count == 0) throw new ErpException("Không có cột để kết xuất.");

        var label = labelTitle ?? string.Join(" / ", new[] { x.G1?.Label, x.G2?.Label }.Where(s => s is not null));
        var cols = list.Select(c => c == LabelCode ? new XlsxColumn(label, null, 300)
            : detail.TryGetValue(c, out var d) ? new XlsxColumn(d.Label, XlsxType(d.Type), d.Type == EngineType.Text ? 160 : 100)
            : new XlsxColumn(measures[c].Label, XlsxType(measures[c].Type), 130)).ToList();
        var firstDetail = list.FirstOrDefault(detail.ContainsKey);

        var cells = x.Rows.Select(row => list.Select(c =>
        {
            if (c == LabelCode)
                return (object?)((row.Kind == "group" && row.Level == 2 ? "   " : row.Kind == "detail" ? "      " : "") + (row.Label ?? ""));
            if (detail.ContainsKey(c))
                return row.Kind == "detail" ? row.Cells.GetValueOrDefault(c) : row.Kind == "total" && !hasLabel && c == firstDetail ? row.Label : null;
            return row.Cells.GetValueOrDefault(c);
        }).ToList()).ToList();
        var doc = JsonSerializer.SerializeToDocument(cells);
        var rows = doc.RootElement.EnumerateArray().Select(e => e.EnumerateArray().ToList()).ToList();
        var name = new string((fileName is { Length: > 0 } f ? f : r.Title).Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)).ToArray());
        return new(new XlsxRequest(title, subtitle, cols, rows, null, name), doc, name.Length == 0 ? "bao-cao" : name);
    }
}
