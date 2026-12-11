namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một đơn vị quy đổi của mặt hàng (140): Factor = số đơn vị cơ bản trong 1 đơn vị này.</summary>
public sealed record ItemUnitInput(string Unit, decimal Factor, bool IsSaleDefault = false, bool IsPurchaseDefault = false, string? Barcode = null);

public static class ItemUnits
{
    /// <summary>Kiểm bộ đơn vị quy đổi của một mặt hàng (thay cả bộ). Trả lỗi đầu tiên hoặc null.</summary>
    public static string? Validate(string baseUnit, IReadOnlyList<ItemUnitInput> units)
    {
        if (units.Count > 10) return "Tối đa 10 đơn vị quy đổi một mặt hàng.";
        foreach (var u in units)
        {
            var name = u.Unit?.Trim() ?? "";
            if (name.Length is 0 or > 30) return "Tên đơn vị tính không được trống, tối đa 30 ký tự.";
            if (string.Equals(name, baseUnit.Trim(), StringComparison.OrdinalIgnoreCase)) return $"\"{name}\" là đơn vị cơ bản của mặt hàng — không khai lại.";
            if (u.Factor <= 0 || decimal.Round(u.Factor, 6) != u.Factor) return $"{name}: hệ số quy đổi phải lớn hơn 0, tối đa 6 số lẻ.";
            if (u.Factor == 1) return $"{name}: hệ số 1 trùng đơn vị cơ bản — bỏ dòng này.";
            if (u.Barcode is { Length: > 60 }) return $"{name}: mã vạch tối đa 60 ký tự.";
        }
        if (units.GroupBy(u => u.Unit.Trim().ToLowerInvariant()).Any(g => g.Count() > 1)) return "Có đơn vị tính khai trùng.";
        if (units.Count(u => u.IsSaleDefault) > 1) return "Chỉ một đơn vị mặc định khi bán.";
        if (units.Count(u => u.IsPurchaseDefault) > 1) return "Chỉ một đơn vị mặc định khi mua.";
        return null;
    }
}
