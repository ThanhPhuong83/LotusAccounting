namespace ScarletSails.Erp.Api.Domain;

/// <summary>Trạng thái một hoá đơn điện tử để xét hoá đơn không hợp lệ / cần xử lý.</summary>
/// <param name="IssueDate">Ngày lập hoá đơn — nhắc thông báo huỷ chỉ cho hoá đơn lập trước 01/6/2025 (mẫu 04/SS cũ còn tính chất "Huỷ").</param>
public sealed record EInvoiceState(string Status, string Serial, string? TaxAuthCode, DateTime UpdatedAt, DateTime CreatedAt, bool HasNotice, DateTime? IssueDate = null);

/// <summary>Một vấn đề cần xử lý. Action: fix (sửa chứng từ, phát hành lại), refresh (cập nhật trạng thái), notice (lập thông báo 04/SS), issue (phát hành).</summary>
public sealed record EInvoiceProblem(string Code, string Severity, string Label, string Action);

/// <summary>
/// Hoá đơn điện tử không hợp lệ / cần xử lý: lỗi phát hành hoặc cơ quan thuế không cấp mã; đã gửi lâu chưa có kết quả; hoá đơn có mã chưa nhận mã;
/// đã huỷ chưa lập thông báo 04/SS (dữ liệu cũ: hoá đơn lập trước 01/6/2025 — từ đó mẫu 04/SS không còn "Huỷ", từ 01/7/2026 không huỷ hoá đơn
/// đã phát hành, xem <see cref="ErrorNoticeRules"/>); bản nháp để lâu chưa phát hành.
/// </summary>
public static class EInvoiceProblems
{
    public const int PendingHours = 24;
    public const int DraftDays = 3;

    public static EInvoiceProblem? Classify(EInvoiceState s, DateTime now)
    {
        var withCode = s.Serial.StartsWith('C');
        return s.Status switch
        {
            "error" => new("error", "high", "Lỗi khi phát hành / cơ quan thuế không cấp mã — sửa theo nội dung lỗi rồi phát hành lại", "fix"),
            "sent" when (now - s.UpdatedAt).TotalHours >= PendingHours =>
                new("pending", "warn", $"Đã gửi quá {PendingHours} giờ chưa có kết quả — cập nhật trạng thái", "refresh"),
            "issued" or "accepted" when withCode && string.IsNullOrWhiteSpace(s.TaxAuthCode) =>
                new("no_code", "warn", "Hoá đơn có mã chưa nhận mã của cơ quan thuế — cập nhật trạng thái", "refresh"),
            "cancelled" when withCode && !s.HasNotice && s.IssueDate is DateTime d && d.Date < ErrorNoticeRules.NewFormFrom =>
                new("cancel_notice", "info", "Hoá đơn đã cấp mã bị huỷ, chưa có thông báo 04/SS-HĐĐT", "notice"),
            "draft" when (now - s.CreatedAt).TotalDays >= DraftDays =>
                new("stale_draft", "info", $"Bản nháp quá {DraftDays} ngày chưa phát hành", "issue"),
            _ => null,
        };
    }
}
