namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một mẫu thông báo của cơ quan thuế. Action: phải xử lý / trả lời; Result: có kết quả tiếp nhận / chấp nhận; Effective: có ngày hiệu lực;
/// Lines: nêu danh sách hoá đơn.</summary>
public sealed record TaxNoticeForm(string Code, string Form, string Title, bool Action, bool Result, bool Effective, bool Lines, string? AcceptLabel = null,
    string? RejectLabel = null);

public sealed record TaxNoticeLineInput(string? TemplateCode, string? Serial, int? InvoiceNo, DateTime? InvoiceDate, string? ApplyType, string? Reason);

public sealed record TaxNoticeInput(string? Form, string? NoticeNo, DateTime? NoticeDate, DateTime? ReceivedDate, string? Authority, string? Content,
    string? Result, DateTime? DueDate, DateTime? EffectiveFrom, DateTime? EffectiveTo, string? Scope, string? Note, List<TaxNoticeLineInput>? Lines);

/// <summary>Thông báo ngừng / tiếp tục sử dụng hoá đơn đã ghi sổ (01/TB-NSD, 01/TB-SD) — xét chặn phát hành.</summary>
public sealed record StopNotice(string Form, string NoticeNo, DateTime NoticeDate, DateTime From, DateTime? To, string? Scope);

/// <summary>
/// Sổ thông báo của cơ quan thuế về hoá đơn điện tử — các mẫu Phụ lục IV Thông tư 91/2026/TT-BTC. Hạn xử lý chỉ lấy từ văn bản: 01/TB-RSĐT "trong thời gian
/// 02 ngày kể từ ngày nhận được thông báo" (mẫu 01/TB-RSĐT; khoản 3 Điều 10: người bán rà soát, điều chỉnh / thay thế, thông báo cơ quan thuế — 04/SS cột 8
/// "giải trình"); 01/TB-BSTT-NNT ghi "trước ngày …" trên thông báo (người dùng nhập). 01/TB-NSD: sử dụng hoá đơn từ thời điểm ngừng / tạm ngừng có hiệu lực là
/// sử dụng hoá đơn không hợp pháp → chặn phát hành; 01/TB-SD (tiếp tục sử dụng) có hiệu lực sau đó thì bỏ chặn.
/// </summary>
public static class TaxNoticeRules
{
    public const int RsdtDays = 2;

    public static readonly IReadOnlyList<TaxNoticeForm> Forms =
    [
        new("tndt", "01/TB-TNĐT", "Tiếp nhận / không tiếp nhận tờ khai đăng ký, thay đổi thông tin sử dụng hoá đơn điện tử", false, true, false, false, "Tiếp nhận", "Không tiếp nhận"),
        new("dkdt", "01/TB-ĐKĐT", "Chấp nhận / không chấp nhận đăng ký, thay đổi thông tin sử dụng hoá đơn điện tử", false, true, false, false, "Chấp nhận", "Không chấp nhận"),
        new("ssdt", "01/TB-SSĐT", "Tiếp nhận và kết quả xử lý hoá đơn điện tử đã lập sai", false, true, false, false, "Tiếp nhận", "Không tiếp nhận"),
        new("rsdt", "01/TB-RSĐT", "Hoá đơn điện tử cần rà soát", true, false, false, true),
        new("ktdl", "01/TB-KTDL", "Kết quả kiểm tra dữ liệu hoá đơn điện tử", false, true, false, true, "Hợp lệ", "Không hợp lệ / không cấp mã"),
        new("bstt", "01/TB-BSTT-NNT", "Giải trình, bổ sung thông tin, tài liệu", true, false, false, false),
        new("nsd", "01/TB-NSD", "Ngừng, tạm ngừng sử dụng hoá đơn", false, false, true, false),
        new("sd", "01/TB-SD", "Tiếp tục sử dụng hoá đơn điện tử", false, false, true, false),
        new("sdps", "01/TB-SDPS", "Sử dụng hoá đơn điện tử có mã của cơ quan thuế theo từng lần phát sinh", false, false, true, false),
        new("ktt", "01/TB-KTT", "Hết thời gian miễn phí / chuyển sang hoá đơn điện tử có mã của cơ quan thuế", true, false, true, false),
        new("other", "Thông báo khác", "Thông báo khác của cơ quan thuế về hoá đơn", false, false, false, true),
    ];

    public static TaxNoticeForm? Of(string? code) => Forms.FirstOrDefault(f => f.Code == code);

    /// <summary>Hạn xử lý mặc định theo văn bản (null = không có hạn trong văn bản / do thông báo ghi).</summary>
    public static DateTime? DefaultDue(string form, DateTime received) => form == "rsdt" ? received.Date.AddDays(RsdtDays) : null;

    /// <summary>Trạng thái khi ghi sổ: thông báo phải xử lý, hoặc kết quả không tiếp nhận / không chấp nhận / không hợp lệ → đang mở; còn lại chỉ ghi nhận.</summary>
    public static string InitialStatus(TaxNoticeForm f, string? result) => f.Action || result == "rejected" ? "open" : "done";

    public static List<string> Validate(TaxNoticeInput i, DateTime today)
    {
        var errs = new List<string>();
        var f = Of(i.Form);
        if (f is null) { errs.Add("Chọn mẫu thông báo của cơ quan thuế."); return errs; }
        if (string.IsNullOrWhiteSpace(i.NoticeNo)) errs.Add("Nhập số thông báo.");
        else if (i.NoticeNo.Trim().Length > 60) errs.Add("Số thông báo tối đa 60 ký tự.");
        if (i.NoticeDate is null) errs.Add("Nhập ngày thông báo.");
        if (i.ReceivedDate is null) errs.Add("Nhập ngày nhận thông báo.");
        if (i.NoticeDate?.Date > today) errs.Add("Ngày thông báo không được sau hôm nay.");
        if (i.ReceivedDate?.Date > today) errs.Add("Ngày nhận không được sau hôm nay.");
        if (i.ReceivedDate?.Date < i.NoticeDate?.Date) errs.Add("Ngày nhận không được trước ngày thông báo.");
        if (i.Authority?.Trim().Length > 200) errs.Add("Tên cơ quan thuế tối đa 200 ký tự.");
        if (i.Content?.Trim().Length > 2000) errs.Add("Nội dung tối đa 2000 ký tự.");
        if (i.Note?.Trim().Length > 1000) errs.Add("Ghi chú tối đa 1000 ký tự.");
        if (f.Result)
        {
            if (i.Result is not ("accepted" or "rejected")) errs.Add($"Chọn kết quả: {f.AcceptLabel} / {f.RejectLabel}.");
        }
        else if (i.Result is not null) errs.Add("Mẫu thông báo này không có kết quả tiếp nhận / chấp nhận.");
        if (f.Code == "bstt" && i.DueDate is null) errs.Add("Nhập hạn gửi văn bản giải trình, bổ sung thông tin ghi trên thông báo (\"trước ngày …\").");
        if (i.DueDate is not null && i.ReceivedDate is not null && i.DueDate.Value.Date < i.ReceivedDate.Value.Date) errs.Add("Hạn xử lý không được trước ngày nhận.");
        if (f.Effective)
        {
            if (i.EffectiveFrom is null) errs.Add("Nhập thời điểm có hiệu lực ghi trên thông báo.");
            if (i.EffectiveTo is not null && (f.Code != "nsd" && f.Code != "sdps")) errs.Add("Chỉ thông báo tạm ngừng / sử dụng theo từng lần phát sinh có thời điểm kết thúc.");
            if (i.EffectiveTo is not null && i.EffectiveFrom is not null && i.EffectiveTo <= i.EffectiveFrom) errs.Add("Thời điểm kết thúc phải sau thời điểm có hiệu lực.");
        }
        else if (i.EffectiveFrom is not null || i.EffectiveTo is not null) errs.Add("Mẫu thông báo này không có thời điểm hiệu lực.");
        if (f.Code == "nsd" && i.Scope is not ("all" or "cash_register")) errs.Add("Chọn phạm vi ngừng: hoá đơn điện tử hoặc hoá đơn điện tử khởi tạo từ máy tính tiền.");
        if (f.Code != "nsd" && i.Scope is not null) errs.Add("Chỉ thông báo ngừng sử dụng có phạm vi.");
        var lines = i.Lines ?? [];
        if (lines.Count > 0 && !f.Lines) errs.Add("Mẫu thông báo này không nêu danh sách hoá đơn.");
        if (f.Code == "rsdt" && lines.Count == 0) errs.Add("Nhập các hoá đơn cần rà soát nêu trên thông báo.");
        if (lines.Count > 500) errs.Add("Tối đa 500 hoá đơn một thông báo.");
        for (var k = 0; k < lines.Count; k++)
        {
            var l = lines[k];
            var n = $"Dòng {k + 1}";
            if (string.IsNullOrWhiteSpace(l.TemplateCode) || l.TemplateCode.Trim().Length != 1) errs.Add($"{n}: ký hiệu mẫu số hoá đơn (1 ký tự).");
            if (string.IsNullOrWhiteSpace(l.Serial) || l.Serial.Trim().Length is < 6 or > 8) errs.Add($"{n}: ký hiệu hoá đơn (6–8 ký tự).");
            if (l.InvoiceNo is not > 0) errs.Add($"{n}: số hoá đơn.");
            if (l.ApplyType?.Trim().Length > 100) errs.Add($"{n}: loại áp dụng tối đa 100 ký tự.");
            if (l.Reason?.Trim().Length > 1000) errs.Add($"{n}: lý do tối đa 1000 ký tự.");
        }
        if (lines.GroupBy(l => (l.TemplateCode?.Trim(), l.Serial?.Trim().ToUpperInvariant(), l.InvoiceNo)).Any(g => g.Count() > 1)) errs.Add("Có hoá đơn trùng trên thông báo.");
        return errs;
    }

    /// <summary>
    /// Chặn phát hành tại thời điểm <paramref name="at"/>: có 01/TB-NSD đang hiệu lực (phạm vi hoá đơn điện tử, hoặc hoá đơn máy tính tiền với ký hiệu M)
    /// mà chưa có 01/TB-SD có hiệu lực sau thời điểm ngừng. Trả lời báo lỗi (null = được phát hành).
    /// </summary>
    public static string? Stopped(IEnumerable<StopNotice> notices, DateTime at, bool cashRegister)
    {
        var list = notices.ToList();
        foreach (var n in list.Where(x => x.Form == "nsd" && x.From <= at && (x.To is null || x.To > at) && (x.Scope == "all" || (x.Scope == "cash_register" && cashRegister)))
                     .OrderByDescending(x => x.From))
        {
            if (list.Any(s => s.Form == "sd" && s.From >= n.From && s.From <= at)) continue;
            return $"Cơ quan thuế đã thông báo {(n.To is null ? "ngừng" : "tạm ngừng")} sử dụng hoá đơn{(n.Scope == "cash_register" ? " điện tử khởi tạo từ máy tính tiền" : " điện tử")} "
                   + $"(01/TB-NSD số {n.NoticeNo} ngày {n.NoticeDate:dd'/'MM'/'yyyy}, hiệu lực từ {n.From:HH':'mm dd'/'MM'/'yyyy}{(n.To is DateTime t ? $" đến {t:HH':'mm dd'/'MM'/'yyyy}" : "")}) — "
                   + "hoá đơn lập trong thời gian này là hoá đơn không hợp pháp. Ghi thông báo tiếp tục sử dụng (01/TB-SD) ở Sổ thông báo của cơ quan thuế khi được tiếp tục.";
        }
        return null;
    }
}
