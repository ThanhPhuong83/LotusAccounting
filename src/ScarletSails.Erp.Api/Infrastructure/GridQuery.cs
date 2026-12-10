using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>Một cột của bảng phân trang phía máy chủ — khớp cột của lưới web (DataGrid): khoá, kiểu (text / money / number / date / bool), giá trị, có cộng tổng.</summary>
public sealed record GridColumn<T>(string Key, string Type, Func<T, object?> Value, bool Total = false, int Decimals = -1);

/// <summary>Kết quả một trang: dòng của trang, số dòng sau lọc, tổng các cột có cộng (trên toàn bộ dòng sau lọc), số trang thực trả (focus có thể đổi trang).</summary>
public sealed record GridPage<T>(List<T> Rows, int Total, Dictionary<string, decimal> Totals, int Page = 0);

/// <summary>
/// Phân trang / lọc / sắp xếp phía máy chủ cho bảng rất lớn (lưới web chế độ "remote" — trình duyệt chỉ giữ một trang).
/// Tham số: page (từ 0), size, sort (khoá cột), dir (1 / -1), f (JSON {khoá cột: chuỗi lọc}). Không có page → không phân trang (trả đủ như cũ).
/// Lọc giống lưới web: số / tiền nhận &gt;, &lt;, &gt;=, &lt;=, =; còn lại tìm chuỗi không dấu trên chữ hiển thị (tiền 0 = trống, ngày dd/MM/yyyy, số kiểu vi-VN).
/// </summary>
public sealed record GridQuery(int Page, int Size, string? Sort, int Dir, Dictionary<string, string> Filters)
{
    public const int MaxSize = 500_000;

    private static readonly NumberFormatInfo Vn = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };

    /// <summary>null khi yêu cầu không có tham số page (gọi kiểu cũ, lấy đủ dòng).</summary>
    public static GridQuery? From(HttpRequest req)
    {
        if (!int.TryParse(req.Query["page"], out var page)) return null;
        var size = int.TryParse(req.Query["size"], out var s) ? s : 100;
        var dir = req.Query["dir"] == "-1" ? -1 : 1;
        var filters = new Dictionary<string, string>();
        if (req.Query["f"].ToString() is { Length: > 0 } f)
        {
            try
            {
                filters = JsonSerializer.Deserialize<Dictionary<string, string>>(f) ?? [];
            }
            catch (JsonException)
            {
                throw new ErpException("Điều kiện lọc không hợp lệ.");
            }
        }
        return new(Math.Max(0, page), Math.Clamp(size, 1, MaxSize), req.Query["sort"].ToString() is { Length: > 0 } so ? so : null, dir,
            filters.Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToDictionary(x => x.Key, x => x.Value));
    }

    /// <summary>Nhãn trạng thái chứng từ như web (VOUCHER_STATUS) — lọc theo chữ hiển thị.</summary>
    public static readonly IReadOnlyDictionary<string, string> VoucherStatus = new Dictionary<string, string> { ["draft"] = "Nháp", ["posted"] = "Đã ghi sổ" };

    /// <summary>
    /// Cột cho dòng động (Dapper — IDictionary): mọi khoá của dòng đầu; <paramref name="money"/> = tiền (có tổng), <paramref name="dates"/> = ngày, <paramref name="numbers"/>
    /// = số; <paramref name="labels"/> = khoá → bảng đổi giá trị sang chữ hiển thị (vd trạng thái). Còn lại là chữ.
    /// </summary>
    public static List<GridColumn<IDictionary<string, object?>>> DictColumns(IEnumerable<IDictionary<string, object?>> rows, string[] money, string[] dates,
        string[]? numbers = null, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? labels = null)
    {
        var first = rows.FirstOrDefault();
        if (first is null) return [];
        return first.Keys.Select(k =>
        {
            object? V(IDictionary<string, object?> r) => r.TryGetValue(k, out var v) ? v : null;
            if (labels?.GetValueOrDefault(k) is { } map) return new GridColumn<IDictionary<string, object?>>(k, "text", r => V(r) is string s ? map.GetValueOrDefault(s, s) : V(r));
            var type = money.Contains(k) ? "money" : dates.Contains(k) ? "date" : numbers?.Contains(k) == true ? "number" : "text";
            return new GridColumn<IDictionary<string, object?>>(k, type, V, type == "money");
        }).ToList();
    }

    /// <param name="focus">Dòng cần hiện (vd chứng từ vừa mở từ màn khác): có trong tập sau lọc thì trả trang chứa nó thay cho trang xin.</param>
    public GridPage<T> Apply<T>(IReadOnlyList<T> rows, IReadOnlyList<GridColumn<T>> columns, Func<T, bool>? focus = null)
    {
        IEnumerable<T> list = rows;
        foreach (var (key, f) in Filters)
            if (columns.FirstOrDefault(c => c.Key == key) is { } c)
                list = list.Where(r => Matches(c, r, f));
        var filtered = list.ToList();
        if (Sort is not null && columns.FirstOrDefault(c => c.Key == Sort) is { } sc)
        {
            var numeric = sc.Type is "money" or "number";
            var keyed = filtered.Select((r, i) => (r, i, v: sc.Value(r))).ToList();
            keyed.Sort((a, b) =>
            {
                var cmp = numeric ? Num(a.v).CompareTo(Num(b.v)) : Natural(Text(sc, a.r), Text(sc, b.r));
                return cmp != 0 ? cmp * Dir : a.i.CompareTo(b.i);   // giữ thứ tự gốc khi bằng nhau
            });
            filtered = keyed.Select(x => x.r).ToList();
        }
        var totals = columns.Where(c => c.Total).ToDictionary(c => c.Key, c => filtered.Sum(r => Num(c.Value(r))));
        var page = Page;
        if (focus is not null && filtered.FindIndex(r => focus(r)) is var at && at >= 0) page = at / Size;
        return new(filtered.Skip(page * Size).Take(Size).ToList(), filtered.Count, totals, page);
    }

    private static decimal Num(object? v) => v switch
    {
        null => 0,
        decimal d => d,
        int i => i,
        long l => l,
        double d => (decimal)d,
        _ => decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var x) ? x : 0,
    };

    /// <summary>Chữ hiển thị như lưới web (cellText).</summary>
    public static string Text<T>(GridColumn<T> c, T r)
    {
        var v = c.Value(r);
        return c.Type switch
        {
            "money" => v is null || Num(v) == 0 ? "" : Num(v).ToString("#,0." + new string('#', Math.Max(0, c.Decimals)), Vn).TrimEnd(','),
            "number" => v is null ? "" : Num(v).ToString("#,0." + new string('#', c.Decimals < 0 ? 2 : c.Decimals), Vn).TrimEnd(','),
            "date" => v switch { DateTime d => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture), null => "", _ => v.ToString() ?? "" },
            "bool" => v is true ? "✓" : "",
            _ => v?.ToString() ?? "",
        };
    }

    private static bool Matches<T>(GridColumn<T> c, T r, string filter)
    {
        var q = filter.Trim();
        if (q.Length == 0) return true;
        if (c.Type is "money" or "number")
        {
            var m = System.Text.RegularExpressions.Regex.Match(q, @"^(>=|<=|>|<|=)\s*(.+)$");
            if (m.Success && decimal.TryParse(m.Groups[2].Value.Replace(".", "").Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var target))
            {
                var v = Num(c.Value(r));
                return m.Groups[1].Value switch { ">" => v > target, "<" => v < target, ">=" => v >= target, "<=" => v <= target, _ => v == target };
            }
        }
        if (c.Type == "bool")
        {
            var p = Plain(q);
            if (p is "1" or "x" or "co" or "true" or "✓") return c.Value(r) is true;
            if (p is "0" or "khong" or "false") return c.Value(r) is not true;
        }
        return Plain(Text(c, r)).Contains(Plain(q), StringComparison.Ordinal);
    }

    /// <summary>Bỏ dấu, đ → d, chữ thường (như plain() của web).</summary>
    public static string Plain(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch { 'đ' => 'd', 'Đ' => 'D', _ => ch });
        }
        return sb.ToString().ToLowerInvariant();
    }

    /// <summary>So sánh chuỗi có số tự nhiên (HD2 &lt; HD10), không phân biệt hoa thường.</summary>
    private static int Natural(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                var si = i; while (i < a.Length && char.IsDigit(a[i])) i++;
                var sj = j; while (j < b.Length && char.IsDigit(b[j])) j++;
                var na = a[si..i].TrimStart('0'); var nb = b[sj..j].TrimStart('0');
                var c = na.Length != nb.Length ? na.Length.CompareTo(nb.Length) : string.CompareOrdinal(na, nb);
                if (c != 0) return c;
            }
            else
            {
                var c = string.Compare(Plain(a[i].ToString()), Plain(b[j].ToString()), StringComparison.Ordinal);
                if (c != 0) return c;
                i++; j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}
