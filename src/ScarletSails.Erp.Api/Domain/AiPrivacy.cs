using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cài đặt bảo vệ dữ liệu khi dùng AI (185) — bảng ai_privacy. Lớp có setter (Dapper không dựng record có mảng).</summary>
public sealed class AiPrivacySettings
{
    public bool MaskEmail { get; set; } = true;
    public bool MaskPhone { get; set; } = true;
    public bool MaskIdNumber { get; set; } = true;
    public bool MaskBankAccount { get; set; } = true;
    public bool MaskTaxCode { get; set; } = true;
    public bool MaskPartnerName { get; set; } = true;
    public string[] BlockedKeywords { get; set; } = [];

    public const string SelectColumns = """
        mask_email as "MaskEmail", mask_phone as "MaskPhone", mask_id_number as "MaskIdNumber", mask_bank_account as "MaskBankAccount",
        mask_tax_code as "MaskTaxCode", mask_partner_name as "MaskPartnerName", blocked_keywords as "BlockedKeywords"
        """;
}

/// <summary>Đối tượng (khách hàng / nhà cung cấp) để thay tên bằng mã khi gửi AI.</summary>
public sealed record PartnerRef(string Code, string Name);

/// <summary>
/// Che dữ liệu nhạy cảm trước khi gửi nhà cung cấp AI (185). Chỉ che trong chuỗi chữ — số trong JSON (số tiền, số lượng) giữ nguyên.
/// Tên đối tượng → <c>[ĐT:mã]</c>; phần mềm đổi lại tên thật khi hiện câu trả lời (<see cref="Unmask"/>) và đổi về mã khi mô hình gọi công cụ (<see cref="ToolInput"/>).
/// Một Masker dùng cho một lượt hỏi (đếm số giá trị đã che).
/// </summary>
public sealed partial class AiMasker
{
    public const string PartnerTokenPrefix = "[ĐT:";
    /// <summary>Tên ngắn hơn mức này không thay (dễ trùng chữ thường, vd "An", "Hà").</summary>
    public const int MinPartnerName = 4;

    private readonly AiPrivacySettings _s;
    private readonly List<PartnerRef> _partners;          // tên dài trước để "Công ty ABC Hà Nội" không bị "Công ty ABC" ăn mất
    private readonly Dictionary<string, string> _byCode;
    public int Count { get; private set; }

    public AiMasker(AiPrivacySettings settings, IEnumerable<PartnerRef>? partners = null)
    {
        _s = settings;
        _partners = settings.MaskPartnerName
            ? (partners ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Code) && (p.Name ?? "").Trim().Length >= MinPartnerName)
                .Select(p => new PartnerRef(p.Code.Trim(), p.Name.Trim())).OrderByDescending(p => p.Name.Length).ToList()
            : [];
        _byCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _partners) _byCode.TryAdd(p.Code, p.Name);
    }

    public bool Active => _s.MaskEmail || _s.MaskPhone || _s.MaskIdNumber || _s.MaskBankAccount || _s.MaskTaxCode || _partners.Count > 0;

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailRe();
    // Số tài khoản trong chữ: chỉ khi có chữ dẫn (STK, số tài khoản, tài khoản số, TK số…) — tránh nhầm số chứng từ / số hoá đơn.
    [GeneratedRegex(@"(?<lead>\b(?:stk|s\.t\.k|số\s+tài\s+khoản|so\s+tai\s+khoan|tài\s+khoản\s+số|tai\s+khoan\s+so|tk\s+số|tk\s+so|account\s+no\.?)\s*[:.]?\s*)(?<num>\d[\d\s.\-]{4,22}\d)", RegexOptions.IgnoreCase)]
    private static partial Regex BankRe();
    // Điện thoại Việt Nam: 0 / +84 / 84 + di động (3, 5, 7, 8, 9 + 8 số) hoặc cố định (2 + 9 số); cho phép dấu cách / chấm / gạch.
    // MST bắt đầu 01, 04, 06… không bị nhận là điện thoại; MST đầu 03 (TP.HCM) trùng dạng di động: có chữ dẫn (MST, mã số thuế) thì che nhãn MST
    // (xét trước điện thoại), không có chữ dẫn thì vẫn được che (nhãn SĐT).
    [GeneratedRegex(@"(?<![\d\w])(?:\+?84|0)(?:[35789](?:[\s.\-]?\d){8}|2(?:[\s.\-]?\d){9})(?![\d\w])")]
    private static partial Regex PhoneRe();
    // CCCD 12 số (bắt đầu bằng 0 — mã tỉnh 001–096).
    [GeneratedRegex(@"(?<![\d\w])0\d{11}(?![\d\w])")]
    private static partial Regex IdRe();
    // CMND 9 số: chỉ khi có chữ dẫn — 9 số liền không dẫn thường là số tiền / số chứng từ.
    [GeneratedRegex(@"(?<lead>\b(?:cmnd|cmt|chứng\s+minh(?:\s+nhân\s+dân|\s+thư)?|chung\s+minh(?:\s+nhan\s+dan|\s+thu)?)\s*(?:số|so)?\s*[:.]?\s*)\d{9}(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex CmndRe();
    // Mã số thuế: 10 số, hoặc 10 số - 3 số (chi nhánh), hoặc 12 số liền (MST 13 số không gạch).
    [GeneratedRegex(@"(?<![\d\w])\d{10}(?:-\d{3}|\d{3})?(?![\d\w])")]
    private static partial Regex TaxRe();
    [GeneratedRegex(@"(?<lead>\b(?:mst|mã\s+số\s+thuế|ma\s+so\s+thue|tax\s+code)\s*[:.]?\s*)\d{10}(?:-\d{3}|\d{3})?(?![\d\w])", RegexOptions.IgnoreCase)]
    private static partial Regex TaxLeadRe();
    [GeneratedRegex(@"\[ĐT:([^\]\s]{1,40})\]")]
    private static partial Regex TokenRe();

    /// <summary>Tên trường JSON là dữ liệu nhạy cảm theo loại: che nguyên giá trị (không cần khớp mẫu).</summary>
    private string? FieldMask(string? field) => (field ?? "").ToLowerInvariant() switch
    {
        "email" or "contact_email" when _s.MaskEmail => "***@***",
        "phone" or "mobile" or "contact_phone" or "tel" when _s.MaskPhone => "***SĐT***",
        "id_number" or "cccd" or "citizen_id" or "buyer_id_number" when _s.MaskIdNumber => "***CCCD***",
        "bank_account" or "account_number" or "bank_account_no" when _s.MaskBankAccount => "***STK***",
        "tax_code" or "buyer_tax_code" or "seller_tax_code" when _s.MaskTaxCode => "***MST***",
        _ => null,
    };

    /// <summary>Che một đoạn chữ (câu hỏi, diễn giải, tài liệu).</summary>
    public string MaskText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var s = text;
        foreach (var p in _partners)
        {
            if (s.IndexOf(p.Name, StringComparison.OrdinalIgnoreCase) < 0) continue;
            s = ReplaceIgnoreCase(s, p.Name, PartnerTokenPrefix + p.Code + "]");
        }
        if (_s.MaskEmail) s = Sub(EmailRe(), s, _ => "***@***");
        if (_s.MaskBankAccount) s = Sub(BankRe(), s, m => m.Groups["lead"].Value + "***STK***");
        if (_s.MaskTaxCode) s = Sub(TaxLeadRe(), s, m => m.Groups["lead"].Value + "***MST***");
        if (_s.MaskPhone) s = Sub(PhoneRe(), s, _ => "***SĐT***");
        if (_s.MaskTaxCode) s = Sub(TaxRe(), s, _ => "***MST***");
        if (_s.MaskIdNumber)
        {
            s = Sub(IdRe(), s, _ => "***CCCD***");
            s = Sub(CmndRe(), s, m => m.Groups["lead"].Value + "***CCCD***");
        }
        return s;
    }

    private string Sub(Regex re, string s, Func<Match, string> to) => re.Replace(s, m => { Count++; return to(m); });

    private string ReplaceIgnoreCase(string s, string find, string with)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (true)
        {
            var j = s.IndexOf(find, i, StringComparison.OrdinalIgnoreCase);
            if (j < 0) break;
            sb.Append(s, i, j - i).Append(with);
            Count++;
            i = j + find.Length;
        }
        return sb.Append(s, i, s.Length - i).ToString();
    }

    /// <summary>Che chuỗi JSON (kết quả công cụ, số liệu nhận xét): chỉ đụng giá trị chuỗi; số / logic giữ nguyên.</summary>
    public string MaskJson(string json)
    {
        if (!Active || string.IsNullOrEmpty(json)) return json;
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { return MaskText(json); }   // không phải JSON (thông báo lỗi công cụ) → che như chữ
        root = Walk(root, null);
        return root?.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? json;
    }

    private JsonNode? Walk(JsonNode? n, string? field)
    {
        switch (n)
        {
            case JsonObject o:
                foreach (var key in o.Select(kv => kv.Key).ToList()) { var old = o[key]; var nw = Walk(old, key); if (!ReferenceEquals(old, nw)) o[key] = nw; }
                return o;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) { var old = a[i]; var nw = Walk(old, field); if (!ReferenceEquals(old, nw)) a[i] = nw; }
                return a;
            case JsonValue v when v.TryGetValue<string>(out var str):
                if (!string.IsNullOrEmpty(str) && FieldMask(field) is { } fm) { Count++; return JsonValue.Create(fm); }
                var masked = MaskText(str);
                return ReferenceEquals(masked, str) || masked == str ? v : JsonValue.Create(masked);
            default:
                return n;
        }
    }

    /// <summary>Câu trả lời của mô hình → hiện cho người dùng: [ĐT:mã] → tên thật (mã không biết thì giữ nguyên).</summary>
    public string Unmask(string? text) => string.IsNullOrEmpty(text) || _byCode.Count == 0 ? text ?? ""
        : TokenRe().Replace(text, m => _byCode.TryGetValue(m.Groups[1].Value, out var name) ? name : m.Value);

    /// <summary>Tham số công cụ do mô hình gửi: [ĐT:mã] → mã (công cụ tìm theo mã / tên).</summary>
    public static string ToolInput(string text) => TokenRe().Replace(text, m => m.Groups[1].Value);

    /// <summary>Chuẩn hoá để so từ khoá: chữ thường, bỏ dấu tiếng Việt, gộp khoảng trắng.</summary>
    public static string Normalize(string s)
    {
        var d = s.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.IsWhiteSpace(ch) ? ' ' : ch);
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>Từ khoá chặn có trong câu hỏi (so không dấu, không phân biệt hoa thường, theo ranh giới từ); null = không chặn.</summary>
    public static string? BlockedKeyword(string question, IEnumerable<string> keywords)
    {
        var q = " " + Normalize(question) + " ";
        foreach (var k in keywords)
        {
            var nk = Normalize(k ?? "");
            if (nk.Length == 0) continue;
            var i = q.IndexOf(nk, StringComparison.Ordinal);
            while (i >= 0)
            {
                var before = q[i - 1];
                var after = i + nk.Length < q.Length ? q[i + nk.Length] : ' ';
                var edgeOk = (!char.IsLetterOrDigit(nk[0]) || !char.IsLetterOrDigit(before)) && (!char.IsLetterOrDigit(nk[^1]) || !char.IsLetterOrDigit(after));
                if (edgeOk) return k!.Trim();
                i = q.IndexOf(nk, i + 1, StringComparison.Ordinal);
            }
        }
        return null;
    }

    public static List<string> ValidateKeywords(IEnumerable<string>? keywords, out string[] clean)
    {
        var errs = new List<string>();
        clean = (keywords ?? []).Select(k => (k ?? "").Trim()).Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (clean.Length > 200) errs.Add("Tối đa 200 từ khoá chặn.");
        if (clean.Any(k => k.Length > 100)) errs.Add("Mỗi từ khoá tối đa 100 ký tự.");
        if (clean.Any(k => Normalize(k).Length < 2)) errs.Add("Từ khoá tối thiểu 2 ký tự.");
        return errs;
    }
}
