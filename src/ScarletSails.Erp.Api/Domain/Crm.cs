using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Người liên hệ của khách hàng / nhà cung cấp (224).</summary>
public sealed record ContactInput(int PartnerId, string? FullName, string? Title, string? Department, string? Phone, string? Mobile, string? Email,
    DateTime? Birthday, string? DecisionRole, bool IsPrimary, bool IsActive = true, string? Note = null);

/// <summary>Khách tiềm năng (225). Cần tên người hoặc tên công ty.</summary>
public sealed record LeadInput(string? Code, string? FullName, string? Title, string? CompanyName, string? TaxCode, string? Phone, string? Email, string? Address,
    string? Source, string? Interest, decimal? ExpectedValue, int? OwnerId, string? Note);

/// <summary>Chuyển lead (225): khách có sẵn (PartnerId) hoặc tạo khách mới; tạo người liên hệ; tạo cơ hội (tuỳ chọn).</summary>
public sealed record LeadConvertInput(int? PartnerId, bool CreateContact = true, bool CreateOpportunity = false, string? OpportunityName = null,
    decimal? ExpectedValue = null, DateTime? ExpectedClose = null);

public sealed record LeadStatusInput(string Status, string? Reason);

/// <summary>Quy trình bán hàng (226).</summary>
public sealed record PipelineInput(string? Code, string? Name, bool IsDefault, bool IsActive = true);

/// <summary>Giai đoạn (226). Code chỉ dùng khi thêm (không đổi sau); won / lost là giai đoạn kết thúc cố định.</summary>
public sealed record CrmStageInput(string? Code, string? Name, int Probability, int Sort, string? Color, int? StaleDays, bool IsActive = true);

/// <summary>Một lần đổi giai đoạn trong lịch sử (226).</summary>
public sealed record StageChange(int OpportunityId, string? FromStage, string ToStage, DateTime ChangedAt);

/// <summary>Quy tắc thuần của CRM (224–227): người liên hệ, chuẩn hoá điện thoại / email để tìm trùng.</summary>
public static class CrmRules
{
    /// <summary>Danh xưng đứng trước tên khi người dùng gọi người liên hệ ("chị Lan", "anh Minh", "Mr Nam") — bỏ khi so tên (238).</summary>
    private static readonly HashSet<string> Honorifics = ["anh", "chi", "ong", "ba", "co", "chu", "bac", "di", "em", "mr", "mrs", "ms", "miss", "dr"];

    /// <summary>
    /// Tìm người liên hệ theo tên người dùng nói (238): so không dấu, không phân biệt hoa thường, bỏ danh xưng đầu câu.
    /// Trùng nguyên họ tên → chỉ lấy các người đó; không thì lấy người có đủ mọi chữ của tên tìm (nguyên chữ, vd "Lan" khớp "Nguyễn Thị Lan", không khớp "Lâm Lang").
    /// </summary>
    public static List<(int Id, string Name)> MatchContacts(string query, IEnumerable<(int Id, string Name)> contacts)
    {
        static string[] Words(string s) => AiMasker.Normalize(s).Split([' ', '\t', ',', '.', '-', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        var q = Words(query).ToList();
        while (q.Count > 1 && Honorifics.Contains(q[0])) q.RemoveAt(0);
        if (q.Count == 0) return [];
        var list = contacts.Select(c => (c.Id, c.Name, W: Words(c.Name))).ToList();
        var exact = list.Where(c => c.W.SequenceEqual(q)).Select(c => (c.Id, c.Name)).ToList();
        if (exact.Count > 0) return exact;
        return list.Where(c => q.All(w => c.W.Contains(w))).Select(c => (c.Id, c.Name)).ToList();
    }

    public static readonly Dictionary<string, string> DecisionRoles = new()
    {
        ["decision_maker"] = "Người quyết định", ["influencer"] = "Người ảnh hưởng", ["user"] = "Người sử dụng", ["gatekeeper"] = "Người kiểm soát / trợ lý",
        ["other"] = "Khác",
    };

    private static readonly Regex EmailRe = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    private static string? T(string? s, int max, string label)
    {
        var v = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (v is not null && v.Length > max) throw new ErpException($"{label} tối đa {max} ký tự.");
        return v;
    }

    public static string? Email(string? s, string label = "Email")
    {
        var v = T(s, 150, label);
        if (v is not null && !EmailRe.IsMatch(v)) throw new ErpException($"{label} không hợp lệ.");
        return v?.ToLowerInvariant();
    }

    /// <summary>Điện thoại chỉ gồm số, dấu cách, + - . ( ); 8–15 chữ số.</summary>
    public static string? Phone(string? s, string label = "Điện thoại")
    {
        var v = T(s, 50, label);
        if (v is null) return null;
        if (!Regex.IsMatch(v, @"^[0-9+\-.() ]+$")) throw new ErpException($"{label} chỉ gồm chữ số và + - . ( ).");
        var digits = v.Count(char.IsDigit);
        if (digits is < 8 or > 15) throw new ErpException($"{label} phải có 8–15 chữ số.");
        return v;
    }

    /// <summary>Khoá so trùng điện thoại: chỉ chữ số, +84 / 84 đầu số → 0. Null nếu không đủ số.</summary>
    public static string? PhoneKey(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var d = new string(s.Where(char.IsDigit).ToArray());
        if (s.TrimStart().StartsWith('+') && d.StartsWith("84")) d = "0" + d[2..];
        else if (d.StartsWith("84") && d.Length == 11) d = "0" + d[2..];
        return d.Length >= 8 ? d : null;
    }

    public static readonly Dictionary<string, string> LeadStatuses = new()
    {
        ["new"] = "Mới", ["contacted"] = "Đã liên hệ", ["qualified"] = "Đủ điều kiện", ["disqualified"] = "Loại", ["converted"] = "Đã chuyển thành khách",
    };

    /// <summary>MST: 10 số, 10 số-3 số (chi nhánh) hoặc 12 số (cá nhân — số định danh).</summary>
    public static string? TaxCode(string? s)
    {
        var v = T(s, 20, "Mã số thuế");
        if (v is not null && !Regex.IsMatch(v, @"^\d{10}(-\d{3})?$|^\d{12}$")) throw new ErpException("Mã số thuế gồm 10 số, 10 số-3 số hoặc 12 số.");
        return v;
    }

    public static LeadInput ValidateLead(LeadInput i)
    {
        var name = T(i.FullName, 150, "Họ tên");
        var company = T(i.CompanyName, 250, "Tên công ty");
        if (name is null && company is null) throw new ErpException("Nhập họ tên người liên hệ hoặc tên công ty.");
        if (i.ExpectedValue is < 0) throw new ErpException("Giá trị dự kiến không được âm.");
        return i with
        {
            Code = T(i.Code, 30, "Mã"), FullName = name, CompanyName = company, Title = T(i.Title, 100, "Chức vụ"), TaxCode = TaxCode(i.TaxCode),
            Phone = Phone(i.Phone), Email = Email(i.Email), Address = T(i.Address, 500, "Địa chỉ"), Source = T(i.Source, 50, "Nguồn"),
            Interest = T(i.Interest, 2000, "Nhu cầu"), Note = T(i.Note, 2000, "Ghi chú"),
        };
    }

    /// <summary>Đổi trạng thái lead bằng tay: không về / sang "đã chuyển" (chỉ qua Chuyển thành khách); loại cần lý do; lead đã chuyển không đổi nữa.</summary>
    public static string? CheckLeadStatus(string from, string to, string? reason)
    {
        if (!LeadStatuses.ContainsKey(to)) return "Trạng thái không hợp lệ.";
        if (from == "converted") return "Khách tiềm năng đã chuyển thành khách hàng — không đổi trạng thái nữa.";
        if (to == "converted") return "Dùng \"Chuyển thành khách hàng\" để chuyển.";
        if (to == "disqualified" && string.IsNullOrWhiteSpace(reason)) return "Nhập lý do loại.";
        return null;
    }

    /// <summary>Khoá so trùng điện thoại trong SQL: 9 chữ số cuối (gộp 0xxx / +84xxx / 84xxx).</summary>
    public static string? PhoneTail(string? s) => PhoneKey(s) is { } k ? k[^Math.Min(9, k.Length)..] : null;

    /// <summary>
    /// Thấy bản ghi CRM (227): visible = null (crm.all) → mọi bản ghi; ngược lại người phụ trách thuộc danh sách (mình + thành viên nhóm mình quản lý);
    /// chưa có người phụ trách → người tạo.
    /// </summary>
    public static bool CanSee(IReadOnlyCollection<int>? visible, int? ownerId, int? createdBy, int me)
        => visible is null || (ownerId is int o ? visible.Contains(o) : createdBy == me);

    public const string Won = "won";
    public const string Lost = "lost";
    private static readonly Regex CodeRe = new("^[a-z0-9_]{1,20}$", RegexOptions.Compiled);
    private static readonly Regex PipeCodeRe = new("^[A-Za-z0-9_-]{1,20}$", RegexOptions.Compiled);

    public static PipelineInput ValidatePipeline(PipelineInput i, bool creating)
    {
        var name = T(i.Name, 100, "Tên quy trình") ?? throw new ErpException("Nhập tên quy trình.");
        var code = creating ? (T(i.Code, 20, "Mã quy trình") ?? throw new ErpException("Nhập mã quy trình.")).ToUpperInvariant() : i.Code;
        if (creating && !PipeCodeRe.IsMatch(code!)) throw new ErpException("Mã quy trình chỉ gồm chữ, số, - và _ (không dấu, không khoảng trắng).");
        if (i.IsDefault && !i.IsActive) throw new ErpException("Quy trình mặc định phải đang dùng.");
        return i with { Code = code, Name = name };
    }

    /// <summary>Kiểm giai đoạn. kind: open / won / lost (won / lost: xác suất cố định 100 / 0, luôn dùng).</summary>
    public static CrmStageInput ValidateStage(CrmStageInput i, string kind, bool creating)
    {
        var name = T(i.Name, 100, "Tên giai đoạn") ?? throw new ErpException("Nhập tên giai đoạn.");
        string? code = i.Code;
        if (creating)
        {
            code = (T(i.Code, 20, "Mã giai đoạn") ?? throw new ErpException("Nhập mã giai đoạn.")).ToLowerInvariant();
            if (!CodeRe.IsMatch(code)) throw new ErpException("Mã giai đoạn chỉ gồm chữ thường không dấu, số và _ (VD khao_sat).");
            if (code is Won or Lost) throw new ErpException("Mã won / lost dành cho hai giai đoạn kết thúc có sẵn.");
        }
        if (i.Probability is < 0 or > 100) throw new ErpException("Xác suất từ 0 đến 100%.");
        if (i.Color is { Length: > 0 } c && !Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$")) throw new ErpException("Màu dạng #RRGGBB.");
        if (i.StaleDays is < 1 or > 3650) throw new ErpException("Số ngày đứng yên tối đa từ 1 đến 3650 (để trống = không cảnh báo).");
        if (i.Sort is < 0 or > 999) throw new ErpException("Thứ tự từ 0 đến 999.");
        return kind switch
        {
            "won" => i with { Name = name, Code = code, Probability = 100, IsActive = true, StaleDays = null },
            "lost" => i with { Name = name, Code = code, Probability = 0, IsActive = true, StaleDays = null },
            _ => i with { Name = name, Code = code, Color = string.IsNullOrWhiteSpace(i.Color) ? null : i.Color },
        };
    }

    /// <summary>Cơ hội "đứng yên" quá số ngày tối đa của giai đoạn đang mở.</summary>
    public static int? StaleDays(string kind, int? limit, DateTime? changedAt, DateTime now)
    {
        if (kind != "open" || limit is not int l || changedAt is not DateTime at) return null;
        var days = (int)Math.Floor((now - at).TotalDays);
        return days > l ? days : null;
    }

    /// <summary>
    /// Thời gian trung bình (ngày) cơ hội nằm ở mỗi giai đoạn: từ lúc vào đến lần đổi kế tiếp. Giai đoạn chưa rời (đang ở) tính đến hiện tại nếu
    /// <paramref name="includeOpen"/>. Trả mã giai đoạn → (số lượt, trung bình ngày).
    /// </summary>
    public static Dictionary<string, (int Count, decimal AvgDays)> StageDurations(IEnumerable<StageChange> changes, DateTime now, bool includeOpen = false)
    {
        var acc = new Dictionary<string, (int N, double Days)>();
        foreach (var g in changes.GroupBy(c => c.OpportunityId))
        {
            var list = g.OrderBy(c => c.ChangedAt).ToList();
            for (var k = 0; k < list.Count; k++)
            {
                var stage = list[k].ToStage;
                if (stage is Won or Lost) continue;
                DateTime? end = k + 1 < list.Count ? list[k + 1].ChangedAt : includeOpen ? now : null;
                if (end is not DateTime e) continue;
                var cur = acc.GetValueOrDefault(stage);
                acc[stage] = (cur.N + 1, cur.Days + (e - list[k].ChangedAt).TotalDays);
            }
        }
        return acc.ToDictionary(x => x.Key, x => (x.Value.N, Math.Round((decimal)(x.Value.Days / x.Value.N), 1)));
    }

    public static ContactInput ValidateContact(ContactInput i, DateTime today)
    {
        var name = T(i.FullName, 150, "Họ tên") ?? throw new ErpException("Nhập họ tên người liên hệ.");
        if (i.Birthday is DateTime b && (b.Date > today.Date || b.Year < 1900)) throw new ErpException("Ngày sinh không hợp lệ.");
        var role = string.IsNullOrWhiteSpace(i.DecisionRole) ? null : i.DecisionRole.Trim();
        if (role is not null && !DecisionRoles.ContainsKey(role)) throw new ErpException("Vai trò trong quyết định mua không hợp lệ.");
        return i with
        {
            FullName = name, Title = T(i.Title, 100, "Chức vụ"), Department = T(i.Department, 100, "Phòng ban"), Phone = Phone(i.Phone),
            Mobile = Phone(i.Mobile, "Di động"), Email = Email(i.Email), Birthday = i.Birthday?.Date, DecisionRole = role, Note = T(i.Note, 2000, "Ghi chú"),
        };
    }
}

/// <summary>Phiếu yêu cầu / khiếu nại (228). Cần khách (PartnerId) hoặc tên người yêu cầu.</summary>
public sealed record CaseInput(string? Code, int? PartnerId, int? ContactId, string? RequesterName, string? RequesterPhone, string? RequesterEmail, string? Subject,
    string? Description, string? Category, string? Priority, string? Channel, int? OwnerId, int? OrderId = null, long? VoucherId = null);
/// <param name="Note">resolved: cách giải quyết (bắt buộc); cancelled: lý do huỷ (bắt buộc); khác: ghi chú tuỳ chọn.</param>
public sealed record CaseStatusInput(string Status, string? Note);
/// <param name="Internal">true = ghi chú nội bộ; false = trao đổi với khách (lần đầu tính là phản hồi đầu tiên theo SLA).</param>
public sealed record CaseCommentInput(string? Body, bool Internal);
public sealed record CaseSatisfactionInput(int Score, string? Note);
public sealed record SlaInput(string Priority, int FirstResponseHours, int ResolveHours);

/// <summary>Quy tắc phiếu yêu cầu / khiếu nại (228): kiểm nhập, chuyển trạng thái, hạn xử lý theo SLA.</summary>
public static class CaseRules
{
    public static readonly Dictionary<string, string> Priorities = new() { ["low"] = "Thấp", ["normal"] = "Bình thường", ["high"] = "Cao", ["urgent"] = "Khẩn cấp" };
    public static readonly Dictionary<string, string> Channels = new()
    {
        ["phone"] = "Điện thoại", ["email"] = "Email", ["web"] = "Website", ["zalo"] = "Zalo", ["direct"] = "Trực tiếp", ["other"] = "Khác",
    };
    public static readonly Dictionary<string, string> Statuses = new()
    {
        ["new"] = "Mới", ["in_progress"] = "Đang xử lý", ["waiting_customer"] = "Chờ khách", ["resolved"] = "Đã giải quyết", ["closed"] = "Đã đóng", ["cancelled"] = "Đã huỷ",
    };
    public static readonly string[] Categories = ["Khiếu nại", "Yêu cầu hỗ trợ", "Bảo hành / sửa chữa", "Đổi trả hàng", "Hỏi thông tin", "Góp ý", "Khác"];

    /// <summary>Mặc định khởi tạo (giờ lịch) — chỉ để bắt đầu dùng; quản trị đặt theo cam kết dịch vụ của doanh nghiệp.</summary>
    public static readonly Dictionary<string, (int Response, int Resolve)> DefaultSla = new()
    {
        ["urgent"] = (1, 8), ["high"] = (4, 24), ["normal"] = (8, 72), ["low"] = (24, 168),
    };

    private static readonly Dictionary<string, string[]> Next = new()
    {
        ["new"] = ["in_progress", "waiting_customer", "resolved", "cancelled"],
        ["in_progress"] = ["waiting_customer", "resolved", "cancelled"],
        ["waiting_customer"] = ["in_progress", "resolved", "cancelled"],
        ["resolved"] = ["closed", "in_progress"],
        ["closed"] = [],
        ["cancelled"] = [],
    };

    public static bool IsOpen(string status) => status is "new" or "in_progress" or "waiting_customer";

    public static string? CheckStatus(string from, string? to, string? note)
    {
        if (to is null || !Statuses.ContainsKey(to)) return "Trạng thái không hợp lệ.";
        if (from == to) return "Phiếu đang ở trạng thái này.";
        if (!Next[from].Contains(to)) return $"Không chuyển được từ \"{Statuses[from]}\" sang \"{Statuses[to]}\".";
        if (to == "resolved" && string.IsNullOrWhiteSpace(note)) return "Nhập cách giải quyết.";
        if (to == "cancelled" && string.IsNullOrWhiteSpace(note)) return "Nhập lý do huỷ phiếu.";
        return null;
    }

    private static string? T(string? s, int max, string label)
    {
        var v = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (v is not null && v.Length > max) throw new ErpException($"{label} tối đa {max} ký tự.");
        return v;
    }

    public static CaseInput Validate(CaseInput i)
    {
        var subject = T(i.Subject, 250, "Tiêu đề") ?? throw new ErpException("Nhập tiêu đề phiếu.");
        var name = T(i.RequesterName, 150, "Người yêu cầu");
        if (i.PartnerId is null && name is null) throw new ErpException("Chọn khách hàng hoặc nhập tên người yêu cầu.");
        var pr = string.IsNullOrWhiteSpace(i.Priority) ? "normal" : i.Priority.Trim();
        if (!Priorities.ContainsKey(pr)) throw new ErpException("Mức ưu tiên không hợp lệ.");
        var ch = string.IsNullOrWhiteSpace(i.Channel) ? "phone" : i.Channel.Trim();
        if (!Channels.ContainsKey(ch)) throw new ErpException("Kênh tiếp nhận không hợp lệ.");
        return i with
        {
            Code = T(i.Code, 30, "Mã"), Subject = subject, RequesterName = name, RequesterPhone = CrmRules.Phone(i.RequesterPhone),
            RequesterEmail = CrmRules.Email(i.RequesterEmail), Description = T(i.Description, 8000, "Nội dung"), Category = T(i.Category, 50, "Phân loại"),
            Priority = pr, Channel = ch,
        };
    }

    public static SlaInput ValidateSla(SlaInput i)
    {
        if (!Priorities.ContainsKey(i.Priority)) throw new ErpException("Mức ưu tiên không hợp lệ.");
        if (i.FirstResponseHours is < 1 or > 8760 || i.ResolveHours is < 1 or > 8760) throw new ErpException("Số giờ từ 1 đến 8760.");
        if (i.ResolveHours < i.FirstResponseHours) throw new ErpException("Hạn giải quyết không được ngắn hơn hạn phản hồi.");
        return i;
    }

    /// <summary>Tình trạng một hạn SLA: done (xong trước hạn), late (xong sau hạn), breached (chưa xong, quá hạn), due (chưa xong, còn hạn).</summary>
    public static string SlaState(DateTime due, DateTime? doneAt, DateTime now)
        => doneAt is DateTime d ? (d <= due ? "done" : "late") : now > due ? "breached" : "due";
}

/// <summary>Hồ sơ khách hàng 360° (229): tên loại chứng từ / đơn hàng trên dòng thời gian, kỳ xem.</summary>
public static class Customer360Rules
{
    public const int MaxItems = 400;

    private static readonly Dictionary<string, string> CashNames = new()
    {
        ["PT"] = "Phiếu thu", ["PC"] = "Phiếu chi", ["BC"] = "Giấy báo có", ["BN"] = "Giấy báo nợ", ["PK"] = "Phiếu kế toán",
    };
    private static readonly Dictionary<string, string> OrderNames = new() { ["SO"] = "Đơn đặt hàng", ["PO"] = "Đơn mua hàng", ["QT"] = "Báo giá" };

    public static string VoucherName(string type, bool priceOnly = false)
    {
        var t = TradeTypes.All.FirstOrDefault(x => x.Code == type);
        if (t is not null) return TradeTypes.Effective(t, priceOnly).Name;
        return CashNames.TryGetValue(type, out var n) ? n : "Chứng từ " + type;
    }

    public static string OrderName(string kind) => OrderNames.TryGetValue(kind, out var n) ? n : "Đơn " + kind;

    /// <summary>Số tháng xem lại: mặc định 12, 1–60.</summary>
    public static int Months(int? months)
    {
        var m = months ?? 12;
        if (m is < 1 or > 60) throw new ErpException("Số tháng xem lại từ 1 đến 60.");
        return m;
    }
}

public sealed record CareRuleInput(string Name, string Trigger, int Days, int? PartnerGroupId, string ActivityKind, string Subject, string AssignMode, int UserId,
    int DueDays = 0, int DueHour = 9, DateTime? StartDate = null, bool IsActive = true);

/// <summary>Quy tắc chăm sóc tự động (230): sự kiện kích hoạt, giới hạn nhập, thay biến trong nội dung việc.</summary>
public static class CareRules
{
    public static readonly (string Code, string Label, string DaysLabel, int Min, int Max)[] Triggers =
    [
        ("no_purchase", "Khách không mua hàng", "Số ngày kể từ lần mua cuối", 1, 3650),
        ("after_invoice", "Sau hoá đơn bán hàng", "Số ngày sau ngày hoá đơn", 0, 3650),
        ("birthday", "Sinh nhật người liên hệ", "Số ngày trước sinh nhật", 0, 60),
        ("case_resolved", "Sau khi giải quyết phiếu yêu cầu", "Số ngày sau khi giải quyết", 0, 365),
        ("contract_end", "Hợp đồng bán sắp hết hạn", "Số ngày trước ngày hết hạn", 0, 365),
    ];
    public static readonly string[] AssignModes = ["fixed", "owner"];
    public static readonly string[] ActivityKinds = ["call", "meeting", "email", "task", "note"];
    public static readonly string[] Placeholders = ["{khach}", "{ma_khach}", "{lien_he}", "{chung_tu}", "{ngay}", "{so_ngay}"];
    /// <summary>Số việc tạo tối đa cho một quy tắc mỗi lần chạy (phần còn lại tạo ở lần sau).</summary>
    public const int MaxPerRun = 500;

    public static CareRuleInput Validate(CareRuleInput i)
    {
        var name = (i.Name ?? "").Trim();
        if (name.Length is 0 or > 150) throw new ErpException("Tên quy tắc 1–150 ký tự.");
        var t = Triggers.FirstOrDefault(x => x.Code == i.Trigger);
        if (t.Code is null) throw new ErpException("Sự kiện kích hoạt không hợp lệ.");
        if (i.Days < t.Min || i.Days > t.Max) throw new ErpException($"{t.DaysLabel}: từ {t.Min} đến {t.Max}.");
        if (!ActivityKinds.Contains(i.ActivityKind)) throw new ErpException("Loại việc chăm sóc không hợp lệ.");
        var subject = (i.Subject ?? "").Trim();
        if (subject.Length is 0 or > 250) throw new ErpException("Nội dung việc 1–250 ký tự.");
        if (!AssignModes.Contains(i.AssignMode)) throw new ErpException("Cách giao việc không hợp lệ.");
        if (i.UserId <= 0) throw new ErpException("Chọn người nhận việc.");
        if (i.DueDays is < 0 or > 90) throw new ErpException("Hạn làm việc: 0–90 ngày sau khi tạo.");
        if (i.DueHour is < 0 or > 23) throw new ErpException("Giờ hẹn 0–23.");
        return i with { Name = name, Subject = subject };
    }

    /// <summary>Thay biến: {khach} tên khách, {ma_khach}, {lien_he} người liên hệ, {chung_tu} số hoá đơn / mã phiếu / mã hợp đồng, {ngay} ngày sự kiện, {so_ngay}.</summary>
    public static string Render(string template, string? customer, string? customerCode, string? contact, string? doc, DateTime eventDate, int days)
    {
        var s = template.Replace("{khach}", customer ?? "").Replace("{ma_khach}", customerCode ?? "").Replace("{lien_he}", contact ?? "")
            .Replace("{chung_tu}", doc ?? "").Replace("{ngay}", eventDate.ToString("dd'/'MM'/'yyyy")).Replace("{so_ngay}", days.ToString());
        s = s.Trim();
        return s.Length > 250 ? s[..250] : s;
    }
}

public sealed record TargetInput(int Year, string PeriodKind, int PeriodNo, string Scope, int? SubjectId, string Metric, decimal Amount, string? Note = null);

/// <summary>Chỉ tiêu doanh số (231): kỳ, đối tượng, thước đo; tiến độ chia đều theo ngày; dự báo theo tốc độ hiện tại.</summary>
public static class TargetRules
{
    public static readonly string[] Kinds = ["month", "quarter", "year"];
    public static readonly string[] Scopes = ["company", "salesperson", "owner", "team"];
    public static readonly string[] Metrics = ["revenue", "won_value"];

    /// <summary>Doanh thu thuần chỉ đo được cho đơn vị / nhân viên bán hàng (chứng từ gắn nhân viên bán hàng); giá trị cơ hội thắng cho đơn vị / người phụ trách / nhóm.</summary>
    public static bool Measurable(string scope, string metric) => metric == "revenue" ? scope is "company" or "salesperson" : scope is "company" or "owner" or "team";

    public static TargetInput Validate(TargetInput i)
    {
        if (i.Year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
        if (!Kinds.Contains(i.PeriodKind)) throw new ErpException("Kỳ chỉ tiêu: tháng, quý hoặc năm.");
        var max = i.PeriodKind switch { "month" => 12, "quarter" => 4, _ => 1 };
        if (i.PeriodNo < 1 || i.PeriodNo > max) throw new ErpException(i.PeriodKind == "year" ? "Kỳ năm: số kỳ là 1." : $"Số kỳ từ 1 đến {max}.");
        if (!Scopes.Contains(i.Scope)) throw new ErpException("Đối tượng chỉ tiêu không hợp lệ.");
        if (!Metrics.Contains(i.Metric)) throw new ErpException("Thước đo không hợp lệ.");
        if (!Measurable(i.Scope, i.Metric))
            throw new ErpException(i.Metric == "revenue"
                ? "Doanh thu thuần chỉ giao cho cả đơn vị hoặc nhân viên bán hàng (chứng từ ghi theo nhân viên bán hàng). Người phụ trách / nhóm dùng thước đo giá trị cơ hội thắng."
                : "Giá trị cơ hội thắng giao cho cả đơn vị, người phụ trách hoặc nhóm bán hàng.");
        if (i.Scope == "company" ? i.SubjectId is not null : i.SubjectId is null or <= 0) throw new ErpException(i.Scope == "company" ? "Chỉ tiêu đơn vị không chọn đối tượng." : "Chọn đối tượng nhận chỉ tiêu.");
        if (i.Amount <= 0 || i.Amount > 999_999_999_999_999m) throw new ErpException("Chỉ tiêu phải lớn hơn 0.");
        var note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim();
        if (note?.Length > 250) throw new ErpException("Ghi chú tối đa 250 ký tự.");
        return i with { Amount = decimal.Round(i.Amount, 0), Note = note };
    }

    /// <summary>Khoảng ngày của kỳ [from, to] (to là ngày cuối kỳ).</summary>
    public static (DateTime From, DateTime To) Range(int year, string kind, int no)
    {
        var start = kind switch { "month" => new DateTime(year, no, 1), "quarter" => new DateTime(year, (no - 1) * 3 + 1, 1), _ => new DateTime(year, 1, 1) };
        var last = (kind switch { "month" => start.AddMonths(1), "quarter" => start.AddMonths(3), _ => start.AddYears(1) }).AddDays(-1);
        return (start, last);
    }

    /// <summary>Tỷ lệ thời gian đã qua của kỳ tính đến hết ngày asOf (0–1).</summary>
    public static decimal Elapsed(DateTime from, DateTime to, DateTime asOf)
    {
        if (asOf.Date < from) return 0;
        if (asOf.Date >= to) return 1;
        return decimal.Round((decimal)((asOf.Date - from).Days + 1) / ((to - from).Days + 1), 4);
    }

    /// <summary>Dự báo theo tốc độ: thực hiện / phần thời gian đã qua (kỳ đã hết → bằng thực hiện; chưa bắt đầu → 0).</summary>
    public static decimal RunRate(decimal actual, decimal elapsed) => elapsed <= 0 ? 0 : decimal.Round(actual / elapsed, 0);
}
