using System.Globalization;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Đọc sao kê ngân hàng định dạng SWIFT MT940 (tệp .sta / .mt940 / .940 / .txt các ngân hàng xuất cho phần mềm kế toán):
/// :25: số tài khoản; :60F: / :60M: số dư đầu (trang đầu); :61: giao dịch; :86: diễn giải của giao dịch liền trước; :62F: / :62M: số dư cuối (trang cuối).
/// Có thể bọc khối {1:…}{2:…}{4: … -} và nhiều trang (nhiều :20:) trong một tệp — gộp thành một sao kê.
/// Dấu: C / RD = tiền vào (+), D / RC = tiền ra (−). Ngày giao dịch = ngày ghi sổ (MMDD sau ngày hiệu lực) nếu có, không thì ngày hiệu lực.
/// </summary>
public static class Mt940
{
    public sealed record Line(DateTime Date, DateTime ValueDate, decimal Amount, string? Reference, string? BankReference, string? Description,
        string? Counterparty, string? TypeCode);

    public sealed record Statement(string? Account, string? Currency, decimal? Opening, DateTime? OpeningDate, decimal? Closing, DateTime? ClosingDate,
        List<Line> Lines, List<string> Warnings);

    private static readonly Regex TagRe = new(@"^:(\d{2}[A-Z]?):(.*)$", RegexOptions.Compiled);

    private static readonly Regex TxnRe = new(
        @"^(?<vd>\d{6})(?<ed>\d{4})?(?<mark>RC|RD|C|D)(?<funds>[A-Z])?(?<amt>\d[\d,\.]*)(?<type>[NSF][A-Z0-9]{3})(?<ref>[^\n]*?)(//(?<bref>[^\n]*))?(\n(?<sup>[\s\S]*))?$",
        RegexOptions.Compiled);

    private static readonly Regex BalRe = new(@"^(?<mark>C|D)(?<date>\d{6})(?<cur>[A-Z]{3})(?<amt>\d[\d,\.]*)", RegexOptions.Compiled);

    /// <summary>Nội dung có dạng MT940 (có giao dịch :61: hoặc số dư :60F: / :62F:).</summary>
    public static bool Looks(string text)
        => text.Contains(":61:") || (text.Contains(":60F:") || text.Contains(":60M:")) && (text.Contains(":62F:") || text.Contains(":62M:"));

    public static Statement Parse(string text)
    {
        var body = Body(text.Replace("\r\n", "\n").Replace('\r', '\n'));
        var fields = new List<(string Tag, string Value, int LineNo)>();
        var lineNo = 0;
        foreach (var raw in body.Split('\n'))
        {
            lineNo++;
            var line = raw.TrimEnd();
            if (line.Length == 0 || line == "-") continue;
            var m = TagRe.Match(line);
            if (m.Success) fields.Add((m.Groups[1].Value, m.Groups[2].Value, lineNo));
            else if (fields.Count > 0) fields[^1] = fields[^1] with { Value = fields[^1].Value + "\n" + line };
        }
        if (fields.Count == 0) throw new ErpException("Tệp không phải sao kê MT940 (không thấy trường :20:, :61:…).");

        string? account = null, currency = null;
        decimal? opening = null, closing = null;
        DateTime? openingDate = null, closingDate = null;
        var lines = new List<Line>();
        var warnings = new List<string>();
        var txnFields = new List<(Line Line, bool Has86)>();
        foreach (var (tag, value, no) in fields)
        {
            switch (tag)
            {
                case "25":
                    account ??= value.Trim();
                    break;
                case "60F" or "60M":
                    if (opening is null)
                    {
                        var (ob, od, oc) = Balance(value, no);
                        opening = ob; openingDate = od; currency ??= oc;
                    }
                    break;
                case "62F" or "62M":
                {
                    var (cb, cd, cc) = Balance(value, no);
                    closing = cb; closingDate = cd; currency ??= cc;
                    break;
                }
                case "61":
                    try { txnFields.Add((Transaction(value), false)); }
                    catch (ErpException e) { warnings.Add($"Dòng {no}: {e.Message} — bỏ qua giao dịch này."); }
                    break;
                case "86":
                    // Diễn giải :86: là nội dung chính của giao dịch liền trước (thay dòng chi tiết phụ của :61: nếu có).
                    if (txnFields.Count > 0 && !txnFields[^1].Has86)
                    {
                        var (desc, cp) = Details(value);
                        var l = txnFields[^1].Line;
                        txnFields[^1] = (l with { Description = desc ?? l.Description, Counterparty = cp ?? l.Counterparty }, true);
                    }
                    break;
            }
        }
        lines.AddRange(txnFields.Select(t => t.Line));
        if (lines.Count == 0 && opening is null) throw new ErpException("Tệp MT940 không có giao dịch (:61:) nào.");
        if (opening is decimal o && closing is decimal c && o + lines.Sum(l => l.Amount) != c)
            warnings.Add($"Số dư đầu {Fmt(o)} + phát sinh {Fmt(lines.Sum(l => l.Amount))} ≠ số dư cuối {Fmt(c)} trên sao kê — kiểm tra tệp có đủ các trang.");
        return new Statement(account, currency, opening, openingDate, closing, closingDate, lines, warnings);
    }

    /// <summary>Phần thân: nội dung các khối {4: … -} nếu tệp có khối SWIFT, không thì cả tệp.</summary>
    private static string Body(string text)
    {
        if (!text.Contains("{4:")) return text;
        var parts = new List<string>();
        var i = 0;
        while ((i = text.IndexOf("{4:", i, StringComparison.Ordinal)) >= 0)
        {
            var end = text.IndexOf("-}", i, StringComparison.Ordinal);
            parts.Add(end < 0 ? text[(i + 3)..] : text[(i + 3)..end]);
            i = end < 0 ? text.Length : end + 2;
        }
        return string.Join("\n", parts);
    }

    private static decimal Amount(string s)
    {
        // MT940: dấu phẩy thập phân, không dấu phân nhóm ("1234567,89"). Một số ngân hàng thêm dấu chấm phân nhóm ("1.234.567,89" / "1.234.567").
        var t = s.Trim();
        if (t.Contains(',') && t.Contains('.')) t = t.Replace(".", "");
        else if (t.Count(ch => ch == '.') > 1) t = t.Replace(".", "");
        t = t.TrimEnd(',', '.').Replace(',', '.');
        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
            throw new ErpException($"số tiền \"{s}\" không đọc được.");
        return v;
    }

    private static DateTime Date6(string yymmdd)
    {
        if (!DateTime.TryParseExact(yymmdd, "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            throw new ErpException($"ngày \"{yymmdd}\" không hợp lệ.");
        return d;
    }

    private static (decimal Amount, DateTime Date, string Currency) Balance(string value, int no)
    {
        var m = BalRe.Match(value.Trim());
        if (!m.Success) throw new ErpException($"Dòng {no}: số dư \"{value.Trim()}\" không đúng dạng MT940 (C/D + yyMMdd + loại tiền + số tiền).");
        var amount = Amount(m.Groups["amt"].Value);
        return (m.Groups["mark"].Value == "D" ? -amount : amount, Date6(m.Groups["date"].Value), m.Groups["cur"].Value);
    }

    private static Line Transaction(string value)
    {
        var m = TxnRe.Match(value.Trim());
        if (!m.Success) throw new ErpException($"giao dịch \":61:{value.Split('\n')[0]}\" không đúng dạng MT940");
        var valueDate = Date6(m.Groups["vd"].Value);
        var date = valueDate;
        if (m.Groups["ed"].Success)
        {
            var mm = int.Parse(m.Groups["ed"].Value[..2], CultureInfo.InvariantCulture);
            var dd = int.Parse(m.Groups["ed"].Value[2..], CultureInfo.InvariantCulture);
            var year = valueDate.Year + (mm == 12 && valueDate.Month == 1 ? -1 : mm == 1 && valueDate.Month == 12 ? 1 : 0);
            if (mm is >= 1 and <= 12 && dd >= 1 && dd <= DateTime.DaysInMonth(year, mm)) date = new DateTime(year, mm, dd);
        }
        var amount = Amount(m.Groups["amt"].Value);
        var inflow = m.Groups["mark"].Value is "C" or "RD";
        string? Clean(string s) => string.IsNullOrWhiteSpace(s) || s.Trim().Equals("NONREF", StringComparison.OrdinalIgnoreCase) ? null : s.Trim();
        return new Line(date, valueDate, inflow ? amount : -amount, Clean(m.Groups["ref"].Value), Clean(m.Groups["bref"].Value), Clean(m.Groups["sup"].Value),
            null, m.Groups["type"].Value);
    }

    private static readonly Regex SubfieldRe = new(@"\?(\d{2})", RegexOptions.Compiled);
    private static readonly Regex IsoRe = new(@"/(NAME|REMI|ORDP|BENM|EREF|PURP|CNTP)/", RegexOptions.Compiled);

    /// <summary>
    /// Diễn giải :86: — dạng có trường con (?20…?29 nội dung, ?32 / ?33 tên đối tác), dạng mã /NAME/ /REMI/, hoặc chữ tự do nhiều dòng (gộp một dòng).
    /// </summary>
    public static (string? Description, string? Counterparty) Details(string value)
    {
        var flat = value.Replace("\n", "");
        if (SubfieldRe.IsMatch(flat) && flat.Contains('?'))
        {
            var parts = SubfieldRe.Split(flat);
            // parts: [mã nghiệp vụ, "00", giá trị, "20", giá trị, …]
            var desc = new List<string>();
            var name = new List<string>();
            for (var i = 1; i + 1 < parts.Length; i += 2)
            {
                var key = int.Parse(parts[i], CultureInfo.InvariantCulture);
                var v = parts[i + 1].Trim();
                if (v.Length == 0) continue;
                if (key is >= 20 and <= 29 or >= 60 and <= 63) desc.Add(v);
                else if (key is 32 or 33) name.Add(v);
            }
            return (Join(desc) ?? Join([parts[0]]), Join(name));
        }
        if (IsoRe.IsMatch(flat))
        {
            var tokens = IsoRe.Split(flat);
            string? Get(string code) { for (var i = 1; i + 1 < tokens.Length; i += 2) if (tokens[i] == code) return tokens[i + 1].Trim().TrimEnd('/'); return null; }
            var cp = Get("NAME") ?? Get("CNTP") ?? Get("ORDP") ?? Get("BENM");
            return (Get("REMI") ?? Join([flat]), string.IsNullOrWhiteSpace(cp) ? null : cp);
        }
        return (Join(value.Split('\n').Select(s => s.Trim())), null);
    }

    private static string? Join(IEnumerable<string> parts)
    {
        var s = Regex.Replace(string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p))), @"\s+", " ").Trim();
        return s.Length == 0 ? null : s;
    }

    private static string Fmt(decimal v) => v.ToString("#,0.##", CultureInfo.GetCultureInfo("vi-VN"));
}
