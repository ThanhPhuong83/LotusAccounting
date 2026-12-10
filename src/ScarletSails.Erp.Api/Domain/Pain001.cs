using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Lệnh chi chuyển khoản theo ISO 20022 pain.001.001.03 (CustomerCreditTransferInitiation) — một nhóm thanh toán (PmtInf) từ một tài khoản, mỗi chứng từ
/// một giao dịch (CdtTrfTxInf) mang EndToEndId = số chứng từ để ngân hàng trả lại trên sao kê camt (Refs/EndToEndId) → tự khớp đối chiếu.
/// Tên, diễn giải bỏ dấu và chỉ giữ bộ ký tự SWIFT (nhiều ngân hàng từ chối chữ có dấu); số tiền theo số lẻ của loại tiền.
/// </summary>
public static class Pain001
{
    public static readonly XNamespace Ns = "urn:iso:std:iso:20022:tech:xsd:pain.001.001.03";

    public sealed record Debtor(string Name, string? TaxCode, string AccountNo, string? BankName, string? Bic, string Currency);

    public sealed record Credit(string EndToEndId, decimal Amount, string Name, string AccountNo, string? BankName, string? Bic, string? Remittance);

    /// <summary>Bỏ dấu tiếng Việt, giữ ký tự SWIFT (chữ, số, / - ? : ( ) . , ' + khoảng trắng), gộp khoảng trắng, cắt độ dài.</summary>
    public static string Latin(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = ch switch { 'đ' => 'd', 'Đ' => 'D', _ => ch };
            sb.Append(c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') || "/-?:().,'+ ".Contains(c) ? c : ' ');
        }
        var r = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return r.Length > max ? r[..max].TrimEnd() : r;
    }

    /// <summary>Số tài khoản: chỉ chữ và số (bỏ khoảng trắng, dấu chấm, gạch).</summary>
    public static string Account(string? s) => new((s ?? "").Where(char.IsAsciiLetterOrDigit).ToArray());

    public static string Amount(decimal v, int decimals)
        => decimal.Round(v, decimals, MidpointRounding.AwayFromZero).ToString(decimals == 0 ? "0" : "0." + new string('0', decimals), CultureInfo.InvariantCulture);

    /// <summary>Lỗi chặn xuất của một giao dịch (null = hợp lệ).</summary>
    public static string? Problem(Credit c, int decimals)
    {
        if (c.Amount <= 0) return "số tiền chi phải lớn hơn 0";
        if (decimal.Round(c.Amount, decimals) != c.Amount) return $"số tiền có quá {decimals} số lẻ";
        if (Latin(c.Name, 70).Length == 0) return "thiếu tên người nhận";
        if (Account(c.AccountNo).Length < 4) return "người nhận chưa có số tài khoản ngân hàng (danh mục đối tượng)";
        if (string.IsNullOrWhiteSpace(c.Bic) && Latin(c.BankName, 140).Length == 0) return "người nhận chưa có tên ngân hàng (danh mục đối tượng)";
        if (c.EndToEndId.Length is 0 or > 35) return "số tham chiếu (EndToEndId) phải 1–35 ký tự";
        return null;
    }

    private static XElement Agent(string? bic, string? name)
        => new(Ns + "FinInstnId", !string.IsNullOrWhiteSpace(bic) ? new XElement(Ns + "BIC", bic.Trim().ToUpperInvariant()) : new XElement(Ns + "Nm", Latin(name, 140)));

    public static string Build(string msgId, DateTime created, DateTime execution, Debtor d, IReadOnlyList<Credit> items, int decimals)
    {
        if (items.Count == 0) throw new ArgumentException("Không có giao dịch.");
        var total = items.Sum(i => i.Amount);
        var sum = Amount(total, decimals);
        var initg = new XElement(Ns + "InitgPty", new XElement(Ns + "Nm", Latin(d.Name, 140)));
        if (!string.IsNullOrWhiteSpace(d.TaxCode))
            initg.Add(new XElement(Ns + "Id", new XElement(Ns + "OrgId", new XElement(Ns + "Othr", new XElement(Ns + "Id", Latin(d.TaxCode, 35)),
                new XElement(Ns + "SchmeNm", new XElement(Ns + "Cd", "TXID"))))));
        var pmt = new XElement(Ns + "PmtInf",
            new XElement(Ns + "PmtInfId", msgId),
            new XElement(Ns + "PmtMtd", "TRF"),
            new XElement(Ns + "BtchBookg", "false"),
            new XElement(Ns + "NbOfTxs", items.Count),
            new XElement(Ns + "CtrlSum", sum),
            new XElement(Ns + "ReqdExctnDt", execution.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(Ns + "Dbtr", new XElement(Ns + "Nm", Latin(d.Name, 70))),
            new XElement(Ns + "DbtrAcct", new XElement(Ns + "Id", new XElement(Ns + "Othr", new XElement(Ns + "Id", Account(d.AccountNo)))),
                new XElement(Ns + "Ccy", d.Currency)),
            new XElement(Ns + "DbtrAgt", Agent(d.Bic, d.BankName)),
            new XElement(Ns + "ChrgBr", "DEBT"));
        foreach (var c in items)
        {
            var tx = new XElement(Ns + "CdtTrfTxInf",
                new XElement(Ns + "PmtId", new XElement(Ns + "InstrId", c.EndToEndId), new XElement(Ns + "EndToEndId", c.EndToEndId)),
                new XElement(Ns + "Amt", new XElement(Ns + "InstdAmt", new XAttribute("Ccy", d.Currency), Amount(c.Amount, decimals))),
                new XElement(Ns + "CdtrAgt", Agent(c.Bic, c.BankName)),
                new XElement(Ns + "Cdtr", new XElement(Ns + "Nm", Latin(c.Name, 70))),
                new XElement(Ns + "CdtrAcct", new XElement(Ns + "Id", new XElement(Ns + "Othr", new XElement(Ns + "Id", Account(c.AccountNo))))));
            var rmt = Latin(c.Remittance, 140);
            if (rmt.Length > 0) tx.Add(new XElement(Ns + "RmtInf", new XElement(Ns + "Ustrd", rmt)));
            pmt.Add(tx);
        }
        var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement(Ns + "Document",
                new XElement(Ns + "CstmrCdtTrfInitn",
                    new XElement(Ns + "GrpHdr",
                        new XElement(Ns + "MsgId", msgId),
                        new XElement(Ns + "CreDtTm", created.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)),
                        new XElement(Ns + "NbOfTxs", items.Count),
                        new XElement(Ns + "CtrlSum", sum),
                        initg),
                    pmt)));
        var sb = new StringBuilder();
        using (var w = new Utf8Writer(sb)) doc.Save(w);
        return sb.ToString();
    }

    private sealed class Utf8Writer(StringBuilder sb) : StringWriter(sb, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }
}
