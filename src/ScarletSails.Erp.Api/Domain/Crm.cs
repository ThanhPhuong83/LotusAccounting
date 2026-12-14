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
