using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Người liên hệ của khách hàng / nhà cung cấp (224).</summary>
public sealed record ContactInput(int PartnerId, string? FullName, string? Title, string? Department, string? Phone, string? Mobile, string? Email,
    DateTime? Birthday, string? DecisionRole, bool IsPrimary, bool IsActive = true, string? Note = null);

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
