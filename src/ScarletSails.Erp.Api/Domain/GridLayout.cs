using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cấu hình cột bảng lưới theo đơn vị (209).</summary>
public sealed class GridLayoutInput
{
    public string[]? Hidden { get; set; }
    public string[]? ColOrder { get; set; }
    public Dictionary<string, string>? Titles { get; set; }
    public Dictionary<string, int>? Widths { get; set; }
    public int? Frozen { get; set; }
    /// <summary>Mã cột của bảng (web gửi kèm để kiểm cột lạ / ẩn hết).</summary>
    public string[]? Columns { get; set; }
}

public static partial class GridLayoutRules
{
    [GeneratedRegex("^[A-Za-z0-9_./:-]{1,100}$")]
    private static partial Regex KeyRx();

    public static bool KeyOk(string? key) => key is not null && KeyRx().IsMatch(key);

    /// <summary>Chuẩn hoá + kiểm: bỏ cột lạ; tên cột 1–100 ký tự (trống = tên gốc); độ rộng 40–1000; không ẩn hết; khoá tối đa 10 cột.</summary>
    public static (GridLayoutInput Clean, List<string> Errors) Normalize(GridLayoutInput i)
    {
        var e = new List<string>();
        var cols = (i.Columns ?? []).Where(c => !string.IsNullOrWhiteSpace(c) && c.Length <= 100).Distinct().ToArray();
        if (cols.Length == 0) e.Add("Thiếu danh sách cột của bảng.");
        var set = cols.ToHashSet();
        var hidden = (i.Hidden ?? []).Where(set.Contains).Distinct().ToArray();
        if (cols.Length > 0 && hidden.Length >= cols.Length) e.Add("Phải hiện ít nhất một cột.");
        var order = (i.ColOrder ?? []).Where(set.Contains).Distinct().ToArray();
        var titles = new Dictionary<string, string>();
        foreach (var (k, v) in i.Titles ?? [])
        {
            if (!set.Contains(k) || string.IsNullOrWhiteSpace(v)) continue;
            if (v.Trim().Length > 100) { e.Add($"Tên cột \"{v.Trim()[..20]}…\" quá 100 ký tự."); continue; }
            titles[k] = v.Trim();
        }
        var widths = new Dictionary<string, int>();
        foreach (var (k, v) in i.Widths ?? [])
        {
            if (!set.Contains(k)) continue;
            if (v is < 40 or > 1000) { e.Add("Độ rộng cột từ 40 đến 1000 điểm ảnh."); break; }
            widths[k] = v;
        }
        if (i.Frozen is < 0 or > 10) e.Add("Khoá tối đa 10 cột đầu.");
        return (new GridLayoutInput { Hidden = hidden, ColOrder = order, Titles = titles, Widths = widths, Frozen = i.Frozen, Columns = cols }, e);
    }
}
