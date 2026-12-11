using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một NCC trong danh sách rủi ro về thuế.</summary>
public sealed record RiskyEntry(int Id, string TaxCode, string? Name, string RiskKind, DateTime? EffectiveDate, string? Source)
{
    public string Label => RiskyTaxpayers.KindLabel(RiskKind);
}

/// <summary>Danh sách nhà cung cấp có rủi ro về thuế: chuẩn hoá MST, loại rủi ro, so khớp MST hoá đơn.</summary>
public static partial class RiskyTaxpayers
{
    public static readonly string[] Kinds = ["high_risk", "abandoned", "closed", "invoice_stopped", "other"];

    public static string KindLabel(string k) => k switch
    {
        "abandoned" => "Bỏ địa chỉ kinh doanh",
        "closed" => "Ngừng hoạt động / chấm dứt MST",
        "invoice_stopped" => "Ngừng sử dụng hoá đơn",
        "other" => "Rủi ro khác",
        _ => "Rủi ro cao về thuế",
    };

    [GeneratedRegex(@"^(\d{10}(-\d{3})?|\d{12})$")]
    private static partial Regex Valid();

    /// <summary>MST: bỏ khoảng trắng, dấu chấm; 10 số, 10 số-3 số (đơn vị phụ thuộc) hoặc 12 số (cá nhân).</summary>
    public static string Normalize(string? raw)
    {
        var s = Regex.Replace(raw ?? "", @"[\s.]", "");
        if (s.Length == 0) throw new ErpException("Thiếu mã số thuế.");
        if (!Valid().IsMatch(s)) throw new ErpException($"Mã số thuế \"{raw}\" không đúng dạng (10 số, 10 số-3 số hoặc 12 số).");
        return s;
    }

    /// <summary>Loại rủi ro: mã hoặc tiếng Việt; trống = rủi ro cao về thuế.</summary>
    public static string Kind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "high_risk";
        var p = ImportRules.Plain(raw);
        if (Kinds.Contains(p.Replace(' ', '_'))) return p.Replace(' ', '_');
        if (p.Contains("bo dia chi")) return "abandoned";
        if (p.Contains("ngung hoat dong") || p.Contains("cham dut") || p.Contains("dong ma") || p.Contains("giai the") || p.Contains("pha san")) return "closed";
        if (p.Contains("hoa don")) return "invoice_stopped";
        if (p.Contains("rui ro")) return "high_risk";
        if (p.Contains("khac")) return "other";
        throw new ErpException($"Loại rủi ro \"{raw}\" không hợp lệ — rủi ro cao, bỏ địa chỉ kinh doanh, ngừng hoạt động, ngừng sử dụng hoá đơn hoặc khác.");
    }

    /// <summary>MST trên hoá đơn có thuộc mục danh sách không (danh sách 10 số khớp cả đơn vị phụ thuộc 10 số-3 số).</summary>
    public static bool Matches(string entry, string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;
        var c = Regex.Replace(code, @"[\s.]", "");
        return c == entry || (entry.Length == 10 && c.Split('-')[0] == entry);
    }

    public static RiskyEntry? Find(IEnumerable<RiskyEntry> list, string? code) => list.FirstOrDefault(e => Matches(e.TaxCode, code));

    /// <summary>Hoá đơn lập từ ngày thông báo trở đi (không rõ ngày thông báo: coi như sau).</summary>
    public static bool AfterNotice(RiskyEntry e, DateTime invoiceDate) => e.EffectiveDate is not DateTime d || invoiceDate.Date >= d.Date;
}
