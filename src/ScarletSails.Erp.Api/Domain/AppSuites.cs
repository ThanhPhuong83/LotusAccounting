using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Phân hệ lớn để gom menu (319): Kế toán, DMS, WMS, MES. Một chức năng thuộc nhiều phân hệ được. Chỉ đổi cách hiện menu, không thay quyền hay bật / tắt (<see cref="AppModules"/>).
/// Đánh dấu mặc định ở web/src/screens/suites.ts; đơn vị sửa thì lưu phần khác mặc định ở companies.screen_suites.
/// </summary>
public static partial class AppSuites
{
    public static readonly (string Code, string Name)[] All = [("acc", "Kế toán"), ("dms", "DMS"), ("wms", "WMS"), ("mes", "MES")];

    [GeneratedRegex("^[a-z]+/[a-z0-9-]+$")]
    private static partial Regex Key();

    /// <summary>Áp các thay đổi lên phần đã lưu: null = về mặc định. Trả bản mới, null khi không còn gì khác mặc định.</summary>
    public static Dictionary<string, string[]>? Merge(IReadOnlyDictionary<string, string[]>? saved, IReadOnlyDictionary<string, string[]?> changes)
    {
        var next = new SortedDictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (k, v) in saved ?? new Dictionary<string, string[]>()) next[k] = v;
        foreach (var (k, v) in changes)
        {
            if (k.Length > 80 || !Key().IsMatch(k)) throw new ErpException($"Mã chức năng \"{k}\" không đúng.");
            if (v is null) { next.Remove(k); continue; }
            if (v.FirstOrDefault(c => All.All(s => s.Code != c)) is { } bad) throw new ErpException($"Không có phân hệ \"{bad}\".");
            next[k] = [.. All.Select(s => s.Code).Where(v.Contains)];
        }
        return next.Count == 0 ? null : new(next);
    }

    /// <summary>Mô tả thay đổi cho nhật ký hệ thống; nhiều quá thì rút gọn.</summary>
    public static string Describe(IReadOnlyDictionary<string, string[]?> changes)
    {
        string One(KeyValuePair<string, string[]?> x) => $"{x.Key}: {(x.Value is null ? "mặc định" : x.Value.Length == 0 ? "không phân hệ nào" : string.Join(" + ", All.Where(s => x.Value.Contains(s.Code)).Select(s => s.Name)))}";
        return $"Đánh dấu phân hệ cho {changes.Count} chức năng: {string.Join("; ", changes.Take(20).Select(One))}{(changes.Count > 20 ? "; …" : "")}";
    }
}
