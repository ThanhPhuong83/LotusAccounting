using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Lịch hỏi trợ lý AI (220). Giờ theo giờ Việt Nam; Weekday 1 = thứ Hai … 7 = Chủ nhật; MonthDay 1–28.</summary>
/// <param name="Notify">Gửi email kết quả cho người đặt (222): none / actions (chỉ khi có đề xuất — mặc định) / always.</param>
public sealed record AiScheduleInput(string? Name, string? Prompt, string? Frequency, int? Weekday, int? MonthDay, int Hour, bool Active = true, string? Notify = null);

public static class AiScheduleRules
{
    public const int MaxPerUser = 10;
    public const int MaxPrompt = 2000;
    public const int MaxName = 150;
    /// <summary>Người dùng đang hỏi trợ lý đúng lúc lịch chạy → thử lại sau chừng này phút.</summary>
    public const int BusyRetryMinutes = 2;

    public static readonly Dictionary<string, string> StatusLabels = new()
    {
        ["ok"] = "Đã chạy", ["error"] = "Lỗi", ["paused"] = "Tạm dừng do mất quyền", ["busy"] = "Đang bận — chạy lại sau",
    };

    public static readonly Dictionary<string, string> NotifyLabels = new()
    {
        ["none"] = "Không gửi email", ["actions"] = "Gửi email khi có đề xuất chờ duyệt", ["always"] = "Gửi email mỗi lần chạy",
    };

    public static bool ShouldNotify(string notify, int actions) => notify == "always" || (notify == "actions" && actions > 0);

    /// <summary>Thư kết quả lịch (222): tiêu đề + HTML (nội dung trả lời mã hoá HTML, giữ xuống dòng; dài thì cắt). Link màn trợ lý khi có địa chỉ công khai.</summary>
    public static (string Subject, string Html) Mail(string scheduleName, string companyName, DateTime runVn, string answer, int actions, string? appUrl)
    {
        const int max = 20_000;
        var text = answer.Length > max ? answer[..max] + "\n…(đã cắt bớt — xem đầy đủ trong phần mềm)" : answer;
        var subject = $"[Lịch hỏi trợ lý] {scheduleName}" + (actions > 0 ? $" — {actions} đề xuất chờ bạn duyệt" : "");
        static string H(string s) => Html.Encode(s);
        var sb = new System.Text.StringBuilder();
        sb.Append("<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;line-height:1.5\">")
          .Append($"<p>Lịch <b>{H(scheduleName)}</b> — {H(companyName)} — chạy lúc {runVn.ToString("HH':'mm dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture)}.</p>");
        if (actions > 0)
            sb.Append($"<p style=\"padding:8px;background:#fff4e0\"><b>{actions} đề xuất</b> của trợ lý đang chờ bạn duyệt — trợ lý không tự thực hiện; ")
              .Append("mở Trợ lý AI trong phần mềm để kiểm tra rồi Duyệt hoặc Từ chối.</p>");
        sb.Append("<div style=\"white-space:pre-wrap;border-left:3px solid #ccc;padding-left:10px\">").Append(H(text)).Append("</div>");
        if (appUrl is not null) sb.Append($"<p><a href=\"{H(appUrl)}/#/ai/assistant\">Mở Trợ lý AI</a></p>");
        sb.Append("<p style=\"color:#888;font-size:12px\">Thư tự động từ lịch hỏi trợ lý bạn đã đặt. Đổi cách gửi thư hoặc tạm dừng lịch ở Trợ lý AI › Lịch hỏi định kỳ.</p></div>");
        return (subject, sb.ToString());
    }

    /// <summary>Mã hoá HTML giữ nguyên chữ Việt (chỉ thoát ký tự đặc biệt HTML) — thư dễ đọc khi xem mã nguồn / bộ lọc thư.</summary>
    private static readonly System.Text.Encodings.Web.HtmlEncoder Html =
        System.Text.Encodings.Web.HtmlEncoder.Create(System.Text.Unicode.UnicodeRanges.All);

    private static readonly string[] Days = ["", "thứ Hai", "thứ Ba", "thứ Tư", "thứ Năm", "thứ Sáu", "thứ Bảy", "Chủ nhật"];

    /// <summary>Kiểm và chuẩn hoá (dùng chung quy tắc tần suất / giờ với lịch gửi báo cáo 202).</summary>
    public static AiScheduleInput Validate(AiScheduleInput i)
    {
        var name = (i.Name ?? "").Trim();
        if (name.Length == 0) throw new ErpException("Nhập tên lịch.");
        if (name.Length > MaxName) throw new ErpException($"Tên lịch tối đa {MaxName} ký tự.");
        var prompt = (i.Prompt ?? "").Trim();
        if (prompt.Length == 0) throw new ErpException("Nhập câu hỏi cho trợ lý.");
        if (prompt.Length > MaxPrompt) throw new ErpException($"Câu hỏi tối đa {MaxPrompt:N0} ký tự.".Replace(',', '.'));
        if (i.Frequency is not ("daily" or "weekly" or "monthly")) throw new ErpException("Tần suất chỉ là hằng ngày, hằng tuần hoặc hằng tháng.");
        if (i.Hour is < 0 or > 23) throw new ErpException("Giờ chạy từ 0 đến 23.");
        int? wd = null, md = null;
        if (i.Frequency == "weekly")
            wd = i.Weekday is >= 1 and <= 7 ? i.Weekday : throw new ErpException("Chọn ngày trong tuần (thứ Hai – Chủ nhật).");
        if (i.Frequency == "monthly")
            md = i.MonthDay is >= 1 and <= 28 ? i.MonthDay : throw new ErpException("Ngày trong tháng từ 1 đến 28 (tháng nào cũng có).");
        var notify = string.IsNullOrWhiteSpace(i.Notify) ? "actions" : i.Notify.Trim();
        if (!NotifyLabels.ContainsKey(notify)) throw new ErpException("Gửi email kết quả chỉ là: không gửi, khi có đề xuất, hoặc mỗi lần chạy.");
        return new AiScheduleInput(name, prompt, i.Frequency, wd, md, i.Hour, i.Active, notify);
    }

    private static ReportScheduleSpec Spec(AiScheduleInput i) => new(i.Frequency!, i.Weekday, i.MonthDay, i.Hour, "prev_day", "xlsx", i.Name ?? "", []);

    /// <summary>Lần chạy kế tiếp (giờ Việt Nam) sau <paramref name="afterVn"/>.</summary>
    public static DateTime NextRun(AiScheduleInput i, DateTime afterVn) => ReportScheduleRules.NextRun(Spec(i), afterVn);

    public static string Describe(string frequency, int? weekday, int? monthDay, int hour) => frequency switch
    {
        "weekly" => $"Hằng tuần {Days[weekday ?? 1]} lúc {hour}:00",
        "monthly" => $"Hằng tháng ngày {monthDay} lúc {hour}:00",
        _ => $"Hằng ngày lúc {hour}:00",
    };

    /// <summary>Lời dặn thêm cho lượt chạy theo lịch (không có người dùng ngồi trả lời).</summary>
    public const string ScheduledNote = """

        - Đây là lượt chạy THEO LỊCH người dùng đã đặt: người dùng không có mặt để trả lời câu hỏi lại. Không hỏi lại — nếu thiếu thông tin thì nói rõ thiếu gì và dừng.
          Đề xuất (nếu có) sẽ chờ người dùng duyệt sau; không nói là đã thực hiện. Trình bày kết quả ngắn gọn để người dùng đọc lại sau.
        """;
}
