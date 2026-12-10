using System.Globalization;
using System.Text;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Đối chiếu ngân hàng: khớp dòng sao kê với chứng từ trên sổ (TK tiền gửi của tài khoản ngân hàng đó), gợi ý TK cho dòng chưa có chứng từ,
/// bảng đối chiếu số dư (sổ + khoản ngân hàng đã ghi mà sổ chưa ghi − khoản sổ đã ghi mà sao kê chưa có = số dư sao kê).
/// </summary>
public static class BankRecon
{
    /// <param name="Amount">+ tiền vào tài khoản, − tiền ra.</param>
    /// <param name="ClientReference">Số tham chiếu của khách hàng (camt EndToEndId / MT940 :61: tham chiếu khách hàng / cột Số tham chiếu của Excel).</param>
    public sealed record StatementLine(long Id, DateTime Date, decimal Amount, string? Description, string? Reference, string? ClientReference = null);

    /// <param name="Amount">Phát sinh của chứng từ trên TK tiền gửi: + Nợ (tiền vào), − Có.</param>
    public sealed record BookEntry(long VoucherId, DateTime Date, decimal Amount, string VoucherNo, string? Description, string? PartnerName);

    public sealed record Match(long LineId, long VoucherId, int DayGap);

    public const int MaxDayGap = 5;

    /// <summary>Khớp theo EndToEndId của lệnh chi: ngân hàng có thể thực hiện muộn hơn ngày chứng từ — xét chứng từ trong khoảng này.</summary>
    public const int RefDayGap = 60;

    private static string RefKey(string? s) => new((s ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>Chữ thường, bỏ dấu, chỉ giữ chữ và số (để so diễn giải ngân hàng với số chứng từ / tên đối tượng).</summary>
    public static string Norm(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = ch is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(ch);
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Điểm giống: số chứng từ / số tham chiếu nằm trong diễn giải (3), tên đối tượng (2), có chung từ dài ≥ 4 ký tự (1 mỗi từ, tối đa 3).</summary>
    public static int TextScore(StatementLine l, BookEntry b)
    {
        var text = Norm($"{l.Description} {l.Reference}");
        if (text.Length == 0) return 0;
        var score = 0;
        var no = Norm(b.VoucherNo).Replace(" ", "");
        if (no.Length >= 4 && text.Replace(" ", "").Contains(no, StringComparison.Ordinal)) score += 3;
        var name = Norm(b.PartnerName);
        if (name.Length >= 4 && text.Contains(name, StringComparison.Ordinal)) score += 2;
        var words = text.Split(' ').Where(w => w.Length >= 4).ToHashSet();
        score += Math.Min(3, Norm(b.Description).Split(' ').Where(w => w.Length >= 4).Distinct().Count(words.Contains));
        return score;
    }

    /// <summary>
    /// Khớp tự động: cùng số tiền (cùng chiều); xét lần lượt độ lệch ngày 0, 1, … maxDays — dòng nào có ứng viên ở độ lệch nhỏ hơn được khớp trước;
    /// nhiều ứng viên thì ưu tiên diễn giải giống hơn, rồi ngày sớm hơn. Mỗi chứng từ chỉ khớp một dòng.
    /// </summary>
    /// <param name="refs">EndToEndId của chứng từ đã xuất lệnh chi (pain.001): khớp trước theo số tham chiếu + cùng số tiền (lệch ngày tối đa RefDayGap).</param>
    public static List<Match> AutoMatch(IEnumerable<StatementLine> lines, IEnumerable<BookEntry> book, int maxDays = MaxDayGap,
        IReadOnlyDictionary<long, string>? refs = null)
    {
        var pending = lines.OrderBy(l => l.Date).ThenBy(l => l.Id).ToList();
        var entries = book.ToList();
        var used = new HashSet<long>();
        var done = new HashSet<long>();
        var result = new List<Match>();
        if (refs is { Count: > 0 })
        {
            var byRef = entries.Where(b => refs.TryGetValue(b.VoucherId, out var r) && RefKey(r).Length > 0).ToLookup(b => RefKey(refs[b.VoucherId]));
            foreach (var l in pending)
            {
                var keys = new[] { RefKey(l.ClientReference), RefKey(l.Reference) }.Where(k => k.Length > 0).Distinct();
                var pick = keys.SelectMany(k => byRef[k])
                    .Where(b => !used.Contains(b.VoucherId) && b.Amount == l.Amount && Math.Abs((b.Date.Date - l.Date.Date).Days) <= RefDayGap)
                    .OrderBy(b => Math.Abs((b.Date.Date - l.Date.Date).Days)).FirstOrDefault();
                if (pick is null) continue;
                used.Add(pick.VoucherId);
                done.Add(l.Id);
                result.Add(new(l.Id, pick.VoucherId, Math.Abs((pick.Date.Date - l.Date.Date).Days)));
            }
        }
        for (var gap = 0; gap <= maxDays; gap++)
            foreach (var l in pending.Where(l => !done.Contains(l.Id)))
            {
                var pick = entries
                    .Where(b => !used.Contains(b.VoucherId) && b.Amount == l.Amount && Math.Abs((b.Date.Date - l.Date.Date).Days) == gap)
                    .OrderByDescending(b => TextScore(l, b)).ThenBy(b => b.Date).ThenBy(b => b.VoucherId)
                    .FirstOrDefault();
                if (pick is null) continue;
                used.Add(pick.VoucherId);
                done.Add(l.Id);
                result.Add(new(l.Id, pick.VoucherId, gap));
            }
        return result;
    }

    /// <summary>TK đối ứng gợi ý cho dòng sao kê chưa có chứng từ: phí ngân hàng, lãi tiền gửi / lãi vay, còn lại thu khách hàng / trả nhà cung cấp.</summary>
    public static string SuggestAccount(string? description, decimal amount)
    {
        var t = $" {Norm(description)} ";
        bool Has(params string[] ws) => ws.Any(w => t.Contains($" {w} ", StringComparison.Ordinal));
        if (Has("phi", "fee", "charge", "sms", "phi dich vu", "phi chuyen tien", "phi quan ly")) return amount > 0 ? "711" : "6427";
        if (Has("lai", "interest", "tra lai")) return amount > 0 ? "515" : "635";
        if (Has("thue", "nsnn", "ngan sach", "kbnn", "kho bac")) return amount > 0 ? "3339" : "3339";
        if (Has("luong", "salary", "payroll")) return amount > 0 ? "131" : "3341";
        return amount > 0 ? "131" : "331";
    }

    /// <summary>
    /// Tỷ giá (giá vàng) cho chứng từ lập từ sao kê ngoại tệ / vàng: tiền vào theo tỷ giá giao dịch — lấy tỷ giá danh mục ngày đó; tiền ra theo tỷ giá
    /// ghi sổ bình quân của tài khoản; thiếu thì dùng cái còn lại; cả hai không có → null (báo nhập).
    /// </summary>
    public static decimal? CreateRate(bool inflow, decimal? dayRate, decimal? bookRate) => inflow ? dayRate ?? bookRate : bookRate ?? dayRate;

    public sealed record Summary(decimal BookBalance, decimal StatementUnmatched, decimal BookUnmatched, decimal? StatementClosing, decimal? Difference);

    /// <summary>Số dư sổ + khoản trên sao kê chưa ghi sổ − khoản trên sổ chưa có trên sao kê, so với số dư cuối sao kê (nếu có).</summary>
    public static Summary Reconcile(decimal bookBalance, decimal statementUnmatched, decimal bookUnmatched, decimal? statementClosing)
    {
        var expected = bookBalance + statementUnmatched - bookUnmatched;
        return new(bookBalance, statementUnmatched, bookUnmatched, statementClosing, statementClosing is decimal c ? c - expected : null);
    }
}
