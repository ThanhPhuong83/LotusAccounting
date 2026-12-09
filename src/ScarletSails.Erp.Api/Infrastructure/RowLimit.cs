using System.Globalization;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Danh sách / báo cáo có giới hạn số dòng: chạm giới hạn thì gắn header <see cref="Header"/> (= giới hạn) để giao diện báo người dùng
/// kết quả bị cắt bớt, cần thu hẹp khoảng ngày / điều kiện lọc (kiểm thử tải: một năm ~750 nghìn dòng sổ cái).
/// </summary>
public static class RowLimit
{
    public const string Header = "X-Truncated";

    public static IResult Ok<T>(HttpContext ctx, IEnumerable<T> rows, int limit)
    {
        var list = rows as IReadOnlyCollection<T> ?? rows.ToList();
        if (list.Count >= limit) ctx.Response.Headers[Header] = limit.ToString(CultureInfo.InvariantCulture);
        return Results.Ok(list);
    }
}
