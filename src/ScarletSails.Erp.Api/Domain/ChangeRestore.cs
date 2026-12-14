using System.Text.Json.Nodes;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một trường trong phương án khôi phục: giá trị trước lần sửa (Old), sau lần sửa (New), hiện tại (Current) và có khôi phục được không.</summary>
public sealed record RestoreField(string Field, JsonNode? Old, JsonNode? New, JsonNode? Current, string Status)
{
    public bool Restorable => Status == ChangeRestoreRules.Ok;
}

/// <summary>
/// Khôi phục giá trị cũ từ nhật ký thay đổi — chỉ danh mục theo đơn vị, chỉ lần "sửa" (U) của bản ghi còn tồn tại.
/// Chứng từ / đơn hàng / cấu hình / người dùng / vai trò / số dư đầu kỳ / tài sản / tài khoản không khôi phục ở đây: phải sửa qua màn nghiệp vụ
/// (khoá sổ, phê duyệt, phiên đăng nhập, sổ cái…). Trường chỉ khôi phục được khi giá trị hiện tại vẫn là giá trị sau lần sửa đó (chưa bị sửa tiếp).
/// </summary>
public static class ChangeRestoreRules
{
    public const string Ok = "ok", Changed = "changed", Same = "same", Truncated = "truncated", Blocked = "blocked", Gone = "gone";

    public static readonly IReadOnlyDictionary<string, string> StatusLabels = new Dictionary<string, string>
    {
        [Ok] = "Khôi phục được", [Changed] = "Đã bị sửa tiếp sau lần này", [Same] = "Hiện đã là giá trị cũ",
        [Truncated] = "Giá trị dài đã bị cắt trong nhật ký", [Blocked] = "Trường không khôi phục", [Gone] = "Cột không còn",
    };

    /// <summary>Danh mục theo đơn vị (có id, company_id) cho phép khôi phục.</summary>
    public static readonly HashSet<string> Tables =
    [
        "partners", "partner_groups", "bank_accounts", "jobs", "contracts", "items", "item_groups", "warehouses", "warehouse_bins",
        "expense_items", "stat_codes", "price_lists", "promotions", "work_centers",
    ];

    private static readonly HashSet<string> BlockedFields = ["id", "company_id", "created_at", "created_by", "updated_at", "updated_by"];

    public static bool TableAllowed(string table) => Tables.Contains(table);

    /// <summary>Trigger nhật ký cắt giá trị dài còn 1000 ký tự + "…" — không khôi phục được nguyên vẹn.</summary>
    public static bool IsTruncated(JsonNode? v)
        => v is JsonValue jv && jv.TryGetValue<string>(out var s) && s.Length == 1001 && s.EndsWith('…');

    /// <summary>Gộp các dòng nhật ký "sửa" của một bản ghi trong một lần lưu: cũ = lần đầu, mới = lần cuối.</summary>
    public static List<(string Field, JsonNode? Old, JsonNode? New)> Combine(IEnumerable<ChangeEntry> entries)
    {
        var map = new Dictionary<string, (JsonNode? Old, JsonNode? New)>();
        foreach (var e in entries.Where(e => e.Op == "U").OrderBy(e => e.Id))
            foreach (var (k, v) in ChangeLogRules.Parse(e.Changes))
                map[k] = map.TryGetValue(k, out var cur) ? (cur.Old, v[1]) : (v[0], v[1]);
        return map.Where(kv => !JsonNode.DeepEquals(kv.Value.Old, kv.Value.New)).Select(kv => (kv.Key, kv.Value.Old, kv.Value.New)).OrderBy(x => x.Key).ToList();
    }

    /// <summary>Phương án khôi phục so với dòng hiện tại (to_jsonb của bản ghi).</summary>
    public static List<RestoreField> Plan(IEnumerable<(string Field, JsonNode? Old, JsonNode? New)> changes, JsonObject current)
        => changes.Select(c =>
        {
            var has = current.TryGetPropertyValue(c.Field, out var cur);
            var status = BlockedFields.Contains(c.Field) || c.Field.EndsWith("_enc") || c.Field.EndsWith("_hash") || c.Field.Contains("secret") ? Blocked
                : !has ? Gone
                : IsTruncated(c.Old) || IsTruncated(c.New) ? Truncated
                : Eq(cur, c.Old) ? Same
                : !Eq(cur, c.New) ? Changed
                : Ok;
            return new RestoreField(c.Field, c.Old, c.New, has ? cur?.DeepClone() : null, status);
        }).ToList();

    /// <summary>So giá trị JSON: số so theo giá trị (12 = 12.00 — nhật ký và to_jsonb có thể khác số chữ số thập phân).</summary>
    public static bool Eq(JsonNode? a, JsonNode? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.GetValueKind() == System.Text.Json.JsonValueKind.Number && b.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && decimal.TryParse(a.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
            && decimal.TryParse(b.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y))
            return x == y;
        return JsonNode.DeepEquals(a, b);
    }

    /// <summary>Kiểm danh sách trường người dùng chọn; trả lỗi tiếng Việt (rỗng = được).</summary>
    public static string? CheckSelection(List<RestoreField> plan, IReadOnlyCollection<string> fields)
    {
        if (fields.Count == 0) return "Chọn ít nhất một trường để khôi phục.";
        foreach (var f in fields)
        {
            var p = plan.FirstOrDefault(x => x.Field == f);
            if (p is null) return $"Trường {ChangeLogRules.FieldLabel(f)} không có trong lần sửa này.";
            if (!p.Restorable) return $"Không khôi phục được {ChangeLogRules.FieldLabel(f)}: {StatusLabels[p.Status].ToLowerInvariant()}.";
        }
        return null;
    }
}
