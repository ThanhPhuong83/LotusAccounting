using System.Data;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Danh mục khoản thu / chi định kỳ (lương, thuê nhà, điện nước…) — dùng trong Dự báo dòng tiền.</summary>
public static class CashRecurringEndpoints
{
    public static readonly CrudSpec Spec = new("/cash-recurring", "cash_recurring", "khoản thu chi định kỳ",
    [
        new("name", "Tên khoản", Required: true, MaxLength: 150),
        new("direction", "Thu / chi", Required: true, MaxLength: 3),
        new("amount", "Số tiền mỗi lần", FieldType.Decimal, Required: true),
        new("frequency", "Lặp lại", MaxLength: 10),
        new("day_of_month", "Ngày trong tháng", FieldType.Int),
        new("start_date", "Từ ngày", FieldType.Date, Required: true),
        new("end_date", "Đến ngày", FieldType.Date),
        new("account", "TK đối ứng dự kiến", MaxLength: 20),
        new("note", "Ghi chú", MaxLength: 500),
        new("is_active", "Đang dùng", FieldType.Bool),
    ],
    """
    select id, name, direction, amount, frequency, day_of_month, start_date, end_date, account, note, is_active
    from cash_recurring where company_id = @company_id order by direction desc, name
    """, Validate);

    public static void Map(RouteGroupBuilder api)
        => SimpleCrud.Map(api.MapGroup("").RequireAuthorization().CompanyScope(), Spec, Perm.CatView, Perm.CatEdit);

    private static Task Validate(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        v["direction"] = ((v.GetValueOrDefault("direction") as string) ?? "").Trim();
        if (v["direction"] is not ("in" or "out")) throw new ErpException("Chọn thu hoặc chi.");
        if (v.GetValueOrDefault("amount") is not decimal a || a <= 0) throw new ErpException("Số tiền mỗi lần phải lớn hơn 0.");
        var f = ((v.GetValueOrDefault("frequency") as string) ?? "").Trim();
        v["frequency"] = f.Length == 0 ? "monthly" : f;
        if (v["frequency"] is not ("monthly" or "quarterly" or "yearly")) throw new ErpException("Lặp lại theo tháng, quý hoặc năm.");
        v["day_of_month"] ??= 1;
        if (v["day_of_month"] is int d && d is < 1 or > 31) throw new ErpException("Ngày trong tháng từ 1 đến 31.");
        if (v.GetValueOrDefault("start_date") is DateTime s && v.GetValueOrDefault("end_date") is DateTime e && e < s)
            throw new ErpException("Đến ngày không được trước Từ ngày.");
        v["is_active"] ??= true;
        return Task.CompletedTask;
    }
}
