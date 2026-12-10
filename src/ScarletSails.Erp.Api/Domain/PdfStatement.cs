using System.Globalization;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Đọc sao kê tài khoản ngân hàng dạng PDF (bản in / tải từ ngân hàng điện tử, hoặc ảnh quét đã nhận dạng chữ) — bộ đọc CHUNG, không theo mẫu từng
/// ngân hàng, làm việc trên các dòng chữ:
/// <list type="bullet">
/// <item>Giao dịch = dòng có ngày (dd/MM/yyyy, dd-MM-yyyy, có thể kèm giờ) ở đầu dòng (sau số thứ tự); số tiền cuối dòng = số dư sau giao dịch;
/// số tiền giao dịch + chiều (thu / chi) = chênh lệch với số dư trước (số dư đầu kỳ hoặc dòng trước) — đúng với mọi thứ tự cột Nợ / Có; kiểm số đó
/// có in trên dòng, không có thì cảnh báo.</item>
/// <item>Chưa có số dư trước (không in số dư đầu kỳ): dòng đầu theo thứ tự cột Nợ / Có ở dòng tiêu đề (mặc định Nợ trước).</item>
/// <item>Dòng không có ngày, không có số tiền, không phải tiêu đề / chân trang = diễn giải xuống dòng của giao dịch trước.</item>
/// <item>Số: 1.234.567 / 1,234,567.89 / 1.234.567,89 (phải có dấu nhóm nghìn hoặc phần thập phân — số tham chiếu dài không bị nhầm là tiền).</item>
/// <item>Số dư đầu / cuối kỳ: dòng "Số dư đầu kỳ / Opening balance", "Số dư cuối kỳ / Closing balance"; số tài khoản: "Số tài khoản / Account".</item>
/// </list>
/// </summary>
public static partial class PdfStatement
{
    [GeneratedRegex(@"^\s*(?:\d{1,5}[.)]?\s+)?(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{4}|\d{2})(?:\s+\d{1,2}:\d{2}(?::\d{2})?)?(?=\s|$)")]
    private static partial Regex DateStart();

    [GeneratedRegex(@"\b\d{1,2}[/\-.]\d{1,2}[/\-.](?:\d{4}|\d{2})(?:\s+\d{1,2}:\d{2}(?::\d{2})?)?")]
    private static partial Regex AnyDate();

    [GeneratedRegex(@"(?<![\w.,])-?(?:\d{1,3}(?:[.,]\d{3})+(?:[.,]\d{1,2})?|\d+[.,]\d{2}|0)(?![\w.,])")]
    private static partial Regex Amount();

    [GeneratedRegex(@"\b(ghi no|phat sinh no|so tien no|debit|withdrawal|rut)\b")]
    private static partial Regex DebitHead();

    [GeneratedRegex(@"\b(ghi co|phat sinh co|so tien co|credit|deposit|gui vao)\b")]
    private static partial Regex CreditHead();

    [GeneratedRegex(@"\b(?=[A-Z0-9]*\d)(?=[A-Z0-9]*[A-Z])[A-Z0-9]{8,}\b")]
    private static partial Regex RefToken();

    [GeneratedRegex(@"(?:so\s*tai\s*khoan|so\s*tk|account(?:\s*(?:no|number))?)\s*[:.]?\s*([0-9][0-9 .\-]{5,}[0-9])")]
    private static partial Regex AccountRx();

    /// <summary>Số kiểu Việt Nam hoặc quốc tế: dấu cuối có 1–2 chữ số sau là phần thập phân, còn lại là dấu nhóm nghìn.</summary>
    public static decimal ParseAmount(string s)
    {
        var t = s.Trim();
        var neg = t.StartsWith('-');
        t = t.TrimStart('-');
        var last = Math.Max(t.LastIndexOf('.'), t.LastIndexOf(','));
        string whole = t, frac = "";
        if (last >= 0 && t.Length - last - 1 is 1 or 2) (whole, frac) = (t[..last], t[(last + 1)..]);
        var digits = Regex.Replace(whole, "[.,]", "") + (frac.Length > 0 ? "." + frac : "");
        var v = decimal.Parse(digits, CultureInfo.InvariantCulture);
        return neg ? -v : v;
    }

    private static bool Has(string plain, params string[] keys) => keys.Any(k => plain.Contains(k, StringComparison.Ordinal));

    public static Mt940.Statement Parse(IReadOnlyList<string> lines)
    {
        var warnings = new List<string>();
        string? account = null, currency = null;
        decimal? opening = null, closing = null;
        bool? debitFirst = null;
        var txs = new List<(DateTime Date, string Desc, string? Ref, decimal Amount, decimal Balance, int Line)>();
        decimal? prev = null;
        var current = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            var plain = GridQuery.Plain(line);
            account ??= AccountRx().Match(plain) is { Success: true } am ? Regex.Replace(am.Groups[1].Value, @"[ .\-]", "") : null;
            currency ??= Regex.Match(line, @"\b(VND|USD|EUR|JPY|CNY|GBP|AUD|SGD)\b") is { Success: true } cm && Has(plain, "loai tien", "currency", "tien te", "ccy")
                ? cm.Value : null;
            var amounts = Amount().Matches(AnyDate().Replace(line, " ")).Select(m => m.Value).ToList();
            if (Has(plain, "so du dau", "opening balance", "du dau ky", "so du dau ky"))
            {
                if (amounts.Count > 0) opening ??= ParseAmount(amounts[^1]);
                current = -1;
                continue;
            }
            if (Has(plain, "so du cuoi", "closing balance", "du cuoi ky"))
            {
                if (amounts.Count > 0) closing = ParseAmount(amounts[^1]);
                current = -1;
                continue;
            }
            // Dòng tiêu đề bảng: thứ tự cột Nợ / Có (dòng đầu khi chưa có số dư trước).
            if (DateStart().Match(line) is not { Success: true } dm)
            {
                if (debitFirst is null && Has(plain, "so du", "balance"))
                {
                    var d = DebitHead().Match(plain);
                    var c = CreditHead().Match(plain);
                    if (d.Success && c.Success) debitFirst = d.Index < c.Index;
                    current = -1;
                    continue;
                }
                // Diễn giải xuống dòng: không có số tiền, không phải tiêu đề / tổng / chân trang.
                if (current >= 0 && amounts.Count == 0 && line.Length <= 160 && !Has(plain, "trang ", "page ", "tong cong", "total", "ngay giao dich", "dien giai"))
                    txs[current] = txs[current] with { Desc = (txs[current].Desc + " " + line).Trim() };
                else if (Has(plain, "tong cong", "total")) current = -1;
                continue;
            }
            if (!DateTime.TryParseExact($"{dm.Groups[1].Value.PadLeft(2, '0')}/{dm.Groups[2].Value.PadLeft(2, '0')}/{(dm.Groups[3].Value.Length == 2 ? "20" + dm.Groups[3].Value : dm.Groups[3].Value)}",
                    "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                continue;
            var rest = AnyDate().Replace(line[dm.Length..], " ");
            var nums = Amount().Matches(rest).ToList();
            if (nums.Count == 0) { current = -1; continue; }   // dòng chỉ có ngày (kỳ sao kê, ngày in…)
            if (nums.Count < 2)
            {
                warnings.Add($"Dòng {i + 1} \"{Cut(line)}\": không thấy đủ số tiền và số dư — bỏ qua.");
                current = -1;
                continue;
            }
            var values = nums.Select(m => ParseAmount(m.Value)).ToList();
            var balance = values[^1];
            var others = values.Take(values.Count - 1).Where(v => v != 0).ToList();
            decimal amount;
            if (prev is decimal p)
            {
                amount = balance - p;
                if (!others.Any(v => Math.Abs(v) == Math.Abs(amount)))
                    warnings.Add($"Dòng {i + 1} \"{Cut(line)}\": số dư {Fmt(balance)} − số dư trước {Fmt(p)} = {Fmt(amount)} không khớp số tiền in trên dòng — kiểm tra.");
            }
            else
            {
                // Chưa có số dư trước: [Nợ, Có, Số dư] theo tiêu đề (mặc định Nợ trước); chỉ một số tiền khác 0 → theo vị trí của nó.
                var cols = values.Take(values.Count - 1).ToList();
                var dFirst = debitFirst ?? true;
                if (cols.Count >= 2)
                {
                    var (debit, credit) = dFirst ? (cols[^2], cols[^1]) : (cols[^1], cols[^2]);
                    amount = credit - debit;
                }
                else amount = cols[0];
                opening ??= balance - amount;
            }
            var desc = Amount().Replace(rest, " ");
            var reference = RefToken().Match(desc) is { Success: true } rm ? rm.Value : null;
            desc = Regex.Replace(desc, @"\s+", " ").Trim();
            if (amount != 0) txs.Add((date, desc, reference, amount, balance, i + 1));
            current = amount != 0 ? txs.Count - 1 : -1;
            prev = balance;
        }
        if (txs.Count > 0 && closing is decimal cl && cl != txs[^1].Balance)
            warnings.Add($"Số dư cuối kỳ in trên sao kê {Fmt(cl)} khác số dư sau giao dịch cuối {Fmt(txs[^1].Balance)} — có thể thiếu dòng (trang bị bỏ / đọc sai).");
        closing ??= txs.Count > 0 ? txs[^1].Balance : null;
        if (opening is decimal o && closing is decimal c2 && o + txs.Sum(t => t.Amount) != c2)
            warnings.Add($"Số dư đầu kỳ {Fmt(o)} + phát sinh {Fmt(txs.Sum(t => t.Amount))} khác số dư cuối kỳ {Fmt(c2)}.");
        return new Mt940.Statement(account, currency, opening, txs.Count > 0 ? txs[0].Date : null, closing, txs.Count > 0 ? txs[^1].Date : null,
            txs.Select(t => new Mt940.Line(t.Date, t.Date, t.Amount, t.Ref, null, t.Desc.Length > 0 ? t.Desc : null, null, null)).ToList(), warnings);
    }

    private static string Cut(string s) => s.Length > 60 ? s[..60] + "…" : s;
    private static string Fmt(decimal v) => v.ToString("#,0.##", CultureInfo.GetCultureInfo("vi-VN"));
}
