using System.Text.Json.Serialization.Metadata;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Chặn ngày vô nghĩa trong nội dung gửi lên, cho mọi điểm cuối: thiếu trường ngày bắt buộc (JSON bỏ qua thì thành 01/01/0001)
/// hoặc gõ dở năm (0026). Để lọt thì chứng từ / kỳ báo cáo lưu với ngày 0001, hiện sai ở Việc cần làm, sổ.
/// </summary>
public static class JsonDates
{
    private const int MinYear = 1900, MaxYear = 2200;
    private const string Key = "json_bad_date";

    /// <summary>Gán ở Program.cs: lỗi ngày ghi vào yêu cầu đang xử lý, báo sau khi đã kiểm đăng nhập, đơn vị, phân hệ, quyền.</summary>
    public static IHttpContextAccessor? Http { get; set; }

    /// <summary>Dùng làm modifier của <see cref="DefaultJsonTypeInfoResolver"/>.</summary>
    public static void Check(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object) return;
        var dates = type.Properties.Where(p => p.Get is not null && IsDate(p.PropertyType)).ToArray();
        if (dates.Length == 0) return;
        var before = type.OnDeserialized;
        type.OnDeserialized = o =>
        {
            before?.Invoke(o);
            foreach (var p in dates)
            {
                var value = p.Get!(o);
                // Tham số khai "= default": nơi nhận tự điền ngày (vd lệnh làm lại lập từ xử lý lô không đạt) — cho phép bỏ trống.
                if (value is DateTime v && v == default && p.AssociatedParameter is { HasDefaultValue: true }) continue;
                if (value is DateTime d && !IsValid(d) || value is DateOnly y && !IsValid(y.ToDateTime(default)))
                {
                    var msg = $"Thiếu ngày hoặc ngày không hợp lệ ({p.Name}) — nhập đủ ngày, tháng và năm bốn chữ số.";
                    if (Http?.HttpContext is not { } ctx) throw new ErpException(msg);
                    ctx.Items.TryAdd(Key, msg);
                    return;
                }
            }
        };
    }

    /// <summary>
    /// Báo lỗi ngày đã ghi lúc đọc nội dung (400). Gọi sau khi đã kiểm quyền: ở RequirePerm / RequireAnyPerm, ở CompanyScope khi điểm cuối
    /// không có kiểm quyền riêng, ở nhóm /api khi điểm cuối không có cả hai (đọc nội dung chạy trước mọi bộ lọc nên không thể ném ngay).
    /// </summary>
    public static void ThrowIfBad(HttpContext ctx)
    {
        if (ctx.Items.TryGetValue(Key, out var m) && m is string msg) throw new ErpException(msg);
    }

    /// <summary>Năm bốn chữ số có nghĩa (1900–2200).</summary>
    public static bool IsValid(DateTime d) => d.Year is >= MinYear and <= MaxYear;

    private static bool IsDate(Type t) => (Nullable.GetUnderlyingType(t) ?? t) is var u && (u == typeof(DateTime) || u == typeof(DateOnly));
}
