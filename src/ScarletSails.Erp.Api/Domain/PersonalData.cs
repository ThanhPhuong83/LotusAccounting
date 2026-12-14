namespace ScarletSails.Erp.Api.Domain;

/// <summary>Bảo vệ dữ liệu cá nhân (211): loại yêu cầu, trường ẩn danh được, hạn trả lời.</summary>
public static class PdpRules
{
    public static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>
    {
        ["access"] = "Xem / cung cấp dữ liệu", ["correct"] = "Sửa dữ liệu", ["delete"] = "Xoá dữ liệu", ["restrict"] = "Hạn chế xử lý",
        ["object"] = "Phản đối xử lý", ["withdraw_consent"] = "Rút lại đồng ý", ["other"] = "Khác",
    };

    public static readonly IReadOnlyDictionary<string, string> Statuses = new Dictionary<string, string>
    {
        ["new"] = "Mới nhận", ["in_progress"] = "Đang xử lý", ["done"] = "Đã xử lý", ["rejected"] = "Từ chối",
    };

    /// <summary>Trường liên hệ / định danh của đối tượng được ẩn danh (tên, mã số thuế giữ lại vì gắn với chứng từ kế toán).</summary>
    public static readonly IReadOnlyDictionary<string, string> Fields = new Dictionary<string, string>
    {
        ["phone"] = "Điện thoại", ["email"] = "Email", ["address"] = "Địa chỉ", ["contact_person"] = "Người liên hệ", ["id_card_no"] = "Số CCCD / hộ chiếu",
        ["bank_account_no"] = "Số tài khoản ngân hàng", ["bank_name"] = "Ngân hàng", ["note"] = "Ghi chú",
    };

    /// <summary>Hạn trả lời = ngày nhận + số ngày đơn vị đặt; chưa đặt → không có hạn.</summary>
    public static DateTime? DueOn(DateTime receivedOn, int? responseDays) => responseDays is int d and > 0 ? receivedOn.Date.AddDays(d) : null;

    public static List<string> ValidateRequest(string? subjectType, int? partnerId, string? subjectName, string? kind, DateTime? receivedOn, DateTime today)
    {
        var e = new List<string>();
        if (subjectType is not ("partner" or "other")) e.Add("Chọn chủ thể: đối tượng trong danh mục hoặc người khác.");
        if (subjectType == "partner" && partnerId is null) e.Add("Chọn đối tượng.");
        if (subjectType == "other" && string.IsNullOrWhiteSpace(subjectName)) e.Add("Nhập tên chủ thể dữ liệu.");
        if (kind is null || !Kinds.ContainsKey(kind)) e.Add("Chọn loại yêu cầu.");
        if (receivedOn is null) e.Add("Nhập ngày nhận yêu cầu.");
        else if (receivedOn.Value.Date > today.Date) e.Add("Ngày nhận không được sau hôm nay.");
        return e;
    }

    public static List<string> ValidateFields(IReadOnlyCollection<string> fields)
    {
        var e = new List<string>();
        if (fields.Count == 0) e.Add("Chọn ít nhất một trường để ẩn danh.");
        else if (fields.FirstOrDefault(f => !Fields.ContainsKey(f)) is { } bad) e.Add($"Trường không ẩn danh được: {bad}.");
        return e;
    }
}
