using System.Globalization;
using System.Text.Json;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cấu hình trợ lý AI lập chứng từ (218) của một đơn vị. Không có dòng = tắt.</summary>
public sealed record AiAgentSettings(bool Enabled, string[] Actions, string[] VoucherTypes, decimal? MaxAmount, int PendingHours)
{
    public static readonly AiAgentSettings Off = new(false, [AiAgentRules.VoucherDraft], AiAgentRules.VoucherTypeCodes, null, AiAgentRules.DefaultPendingHours);
    public bool Allows(string kind) => Enabled && Actions.Contains(kind);
}

/// <param name="DebitAccount">Phiếu thu / báo có: bỏ qua (TK Nợ là TK tiền ở đầu phiếu).</param>
/// <param name="CreditAccount">Phiếu chi / báo nợ: bỏ qua (TK Có là TK tiền ở đầu phiếu).</param>
public sealed record ProposedLine(string? DebitAccount, string? CreditAccount, decimal Amount, string? Description, string? PartnerCode);

/// <summary>Chứng từ mô hình đề xuất (chưa đối chiếu danh mục). Luôn VND, luôn lưu nháp.</summary>
public sealed record VoucherProposal(string VoucherType, DateTime Date, string Description, string? PartnerCode, string? BankAccount, string? HeaderAccount,
    List<ProposedLine> Lines)
{
    public decimal Total => Lines.Sum(l => l.Amount);
}

/// <summary>
/// Quy tắc trợ lý AI lập chứng từ: mô hình chỉ ĐỀ XUẤT; thao tác ghi chỉ chạy khi người hỏi bấm Duyệt, bằng quyền của chính người đó tại lúc duyệt.
/// Chứng từ luôn lưu nháp — ghi sổ vẫn do người làm trên màn chứng từ.
/// </summary>
public static class AiAgentRules
{
    public const string VoucherDraft = "voucher_draft";
    public static readonly string[] Kinds = [VoucherDraft];
    public static readonly Dictionary<string, string> KindLabels = new() { [VoucherDraft] = "Lập chứng từ nháp (phiếu thu / chi, báo có / nợ, phiếu kế toán)" };
    /// <summary>Loại chứng từ trợ lý được đề xuất: chứng từ tiền và phiếu kế toán (không có hàng hoá, hoá đơn, chứng từ hệ thống).</summary>
    public static readonly string[] VoucherTypeCodes = ["PT", "PC", "BC", "BN", "PK"];
    public const int DefaultPendingHours = 24;
    public const int MaxPendingHours = 720;
    public const int MaxLines = 20;
    public const int MaxDescription = 500;
    /// <summary>Số đề xuất đang chờ duyệt tối đa của một người (chặn mô hình đề xuất dồn dập).</summary>
    public const int MaxPendingPerUser = 20;

    public static readonly Dictionary<string, string> StatusLabels = new()
    {
        ["pending"] = "Chờ duyệt", ["running"] = "Đang lập", ["done"] = "Đã lập", ["rejected"] = "Đã từ chối", ["failed"] = "Không lập được", ["expired"] = "Hết hạn",
    };

    public static List<string> ValidateSettings(string[]? actions, string[]? voucherTypes, decimal? maxAmount, int pendingHours,
        out string[] actionsOut, out string[] typesOut)
    {
        var errs = new List<string>();
        actionsOut = (actions ?? []).Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().ToArray();
        typesOut = (voucherTypes ?? []).Select(t => t.Trim().ToUpperInvariant()).Where(t => t.Length > 0).Distinct().ToArray();
        foreach (var a in actionsOut.Where(a => !Kinds.Contains(a))) errs.Add($"Thao tác \"{a}\" không hỗ trợ.");
        foreach (var t in typesOut.Where(t => !VoucherTypeCodes.Contains(t))) errs.Add($"Loại chứng từ \"{t}\" không cho trợ lý lập (chỉ {string.Join(", ", VoucherTypeCodes)}).");
        if (actionsOut.Contains(VoucherDraft) && typesOut.Length == 0) errs.Add("Chọn ít nhất một loại chứng từ trợ lý được lập.");
        if (maxAmount is decimal m && (m <= 0 || decimal.Round(m, 0) != m)) errs.Add("Số tiền tối đa mỗi đề xuất phải là số nguyên dương (VND) hoặc để trống.");
        if (pendingHours < 1 || pendingHours > MaxPendingHours) errs.Add($"Thời hạn chờ duyệt từ 1 đến {MaxPendingHours} giờ.");
        return errs;
    }

    private static string? Str(IReadOnlyDictionary<string, JsonElement> o, string k, int max)
    {
        if (!o.TryGetValue(k, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        var s = (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString())?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (s.Length > max) throw new ErpException($"\"{k}\" tối đa {max} ký tự.");
        return s;
    }

    private static decimal Amount(JsonElement v, int row)
    {
        decimal n;
        if (v.ValueKind == JsonValueKind.Number) n = v.GetDecimal();
        else if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var p)) n = p;
        else throw new ErpException($"Dòng {row}: \"amount\" phải là số tiền VND.");
        if (n <= 0) throw new ErpException($"Dòng {row}: số tiền phải lớn hơn 0.");
        if (decimal.Round(n, 0) != n) throw new ErpException($"Dòng {row}: số tiền VND không có số lẻ.");
        if (n >= 1e15m) throw new ErpException($"Dòng {row}: số tiền quá lớn.");
        return n;
    }

    /// <summary>Đọc tham số công cụ propose_voucher. Sai thì ném ErpException (trả lại cho mô hình tự sửa).</summary>
    public static VoucherProposal ParseVoucher(IReadOnlyDictionary<string, JsonElement> input, DateTime today)
    {
        var type = (Str(input, "voucher_type", 4) ?? throw new ErpException("Thiếu \"voucher_type\".")).ToUpperInvariant();
        if (!VoucherTypeCodes.Contains(type)) throw new ErpException($"\"voucher_type\" chỉ nhận {string.Join(", ", VoucherTypeCodes)}.");
        var ds = Str(input, "date", 20);
        var date = today.Date;
        if (ds is not null && (!DateTime.TryParseExact(ds, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) || date.Year < 2000 || date.Year > 2100))
            throw new ErpException($"\"date\" phải là ngày dạng yyyy-MM-dd, nhận được \"{ds}\".");
        var description = Str(input, "description", MaxDescription) ?? throw new ErpException("Thiếu \"description\" (diễn giải chứng từ).");
        if (!input.TryGetValue("lines", out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
            throw new ErpException("Thiếu \"lines\" (ít nhất một dòng hạch toán).");
        if (arr.GetArrayLength() > MaxLines) throw new ErpException($"Tối đa {MaxLines} dòng hạch toán mỗi chứng từ.");
        var lines = new List<ProposedLine>();
        var row = 0;
        foreach (var l in arr.EnumerateArray())
        {
            row++;
            if (l.ValueKind != JsonValueKind.Object) throw new ErpException($"Dòng {row} phải là đối tượng.");
            var d = l.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
            if (!d.TryGetValue("amount", out var a)) throw new ErpException($"Dòng {row}: thiếu \"amount\".");
            lines.Add(new ProposedLine(Str(d, "debit_account", 20), Str(d, "credit_account", 20), Amount(a, row), Str(d, "description", MaxDescription),
                Str(d, "partner_code", 50)));
        }
        return new VoucherProposal(type, date, description, Str(input, "partner_code", 50), Str(input, "bank_account", 40), Str(input, "cash_account", 20), lines);
    }

    /// <summary>Kiểm theo cấu hình đơn vị (lúc đề xuất và lại lúc duyệt): thao tác bật, loại chứng từ được phép, số tiền tối đa.</summary>
    public static string? CheckLimits(string voucherType, decimal total, AiAgentSettings s)
    {
        if (!s.Allows(VoucherDraft)) return "Trợ lý AI chưa được bật lập chứng từ cho đơn vị này.";
        if (!s.VoucherTypes.Contains(voucherType)) return $"Đơn vị không cho trợ lý lập loại chứng từ {voucherType} (được lập: {string.Join(", ", s.VoucherTypes)}).";
        if (s.MaxAmount is decimal m && total > m) return $"Tổng tiền {Money(total)} đ vượt mức tối đa mỗi đề xuất của trợ lý ({Money(m)} đ) — lập trực tiếp trên màn chứng từ.";
        return null;
    }

    public static string Money(decimal n) => n.ToString("#,##0", CultureInfo.InvariantCulture).Replace(',', '.');

    public static string Summary(string voucherType, string typeName, DateTime date, string description, string? partnerName, int lines, decimal total)
        => $"{typeName} ({voucherType}) ngày {date.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)}{(partnerName is null ? "" : " — " + partnerName)} — {description} — "
           + $"{lines} dòng, tổng {Money(total)} đ";
}
