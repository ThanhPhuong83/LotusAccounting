using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Agent Đối chiếu ngân hàng (254): suy ra bút toán cho dòng sao kê chưa có chứng từ. Sure = đủ căn cứ để tự lập (mức tự ghi sổ) hoặc chọn sẵn; còn lại người xem rồi mới lập.
/// Không có căn cứ thì để trống tài khoản, không đoán.
/// </summary>
public static partial class BankAgentRules
{
    /// <param name="Remaining">Còn nợ sau khi tự trừ cả khoản trả trước chưa đối trừ. <paramref name="Unsettled"/>: số hoá đơn trừ phần đã đối trừ đích danh — khách có thể trả theo số này.</param>
    public sealed record OpenDoc(long? VoucherId, int? OpeningInvoiceId, string DocNo, string? InvoiceNo, decimal Remaining, decimal Unsettled);
    public sealed record Party(int Id, string Code, string Name, string? TaxCode, string? BankNo, List<OpenDoc> Docs);
    public sealed record Line(long Id, DateTime Date, decimal Amount, string? Description, string? Counterparty);
    /// <summary>Bút toán kế toán đã lập cho dòng sao kê cùng kiểu diễn giải trước đây.</summary>
    public sealed record Habit(string Account, int? PartnerId, int Count);

    /// <param name="Account">Trống = chưa xác định được.</param>
    /// <param name="Manual">Không lập từ đây: chuyển tiền nội bộ, nộp thuế, gần trùng chứng từ đã ghi.</param>
    /// <param name="Docs">Hoá đơn đối trừ ngay khi lập.</param>
    public sealed record Suggestion(string? Account, int? PartnerId, string Reason, bool Sure, bool Manual, List<OpenDoc> Docs);

    public const decimal MaxFee = 1_000_000;

    private static readonly HashSet<string> Common = ["cong", "ty", "tnhh", "co", "phan", "cp", "mtv", "mot", "thanh", "vien", "tm", "dv", "thuong", "mai", "dich", "vu", "san", "xuat", "doanh", "nghiep", "tu", "nhan", "xay", "dung", "dau"];

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>Kiểu diễn giải: bỏ số, ngày, mã giao dịch — "Phi SMS thang 3/2026" và "Phi SMS thang 4/2026" cùng kiểu.</summary>
    public static string Pattern(string? text)
        => string.Join(' ', BankRecon.Norm(text).Split(' ').Where(w => w.Length >= 2 && !w.Any(char.IsDigit) && w is not ("thang" or "nam" or "ngay" or "ky")).Take(8));

    /// <summary>Phần riêng của tên đối tượng (bỏ "công ty TNHH", "thương mại"…), trống khi quá chung.</summary>
    public static string CoreName(string? name)
    {
        var w = BankRecon.Norm(name).Split(' ').Where(x => !Common.Contains(x)).ToList();
        var s = string.Join(' ', w);
        return s.Length >= 5 ? s : "";
    }

    private static string OnlyDigits(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());

    /// <summary>Số hoá đơn / chứng từ có được nhắc trong diễn giải không: nguyên số chứng từ, hoặc số hoá đơn đứng riêng (ngắn hơn 4 chữ số thì phải đứng sau "HD", "hoa don").</summary>
    public static bool Mentions(string text, OpenDoc d)
    {
        var t = $" {BankRecon.Norm(text)} ";
        var doc = BankRecon.Norm(d.DocNo).Replace(" ", "");
        if (doc.Length >= 5 && doc.Any(char.IsLetter) && t.Replace(" ", "").Contains(doc, StringComparison.Ordinal)) return true;
        var no = OnlyDigits(d.InvoiceNo).TrimStart('0');
        if (no.Length == 0) return false;
        return no.Length >= 4 ? Digits().Matches(t).Any(m => m.Value.TrimStart('0') == no)
            : Regex.IsMatch(t, $@"\b(hd|hoa don|invoice|inv|so)\s*(so\s*)?0*{no}\b");
    }

    /// <param name="parties">Khách còn nợ (tiền vào) hoặc nhà cung cấp còn phải trả (tiền ra), kèm đối tượng đang dùng khác (Docs rỗng).</param>
    /// <param name="ownAccounts">Số tài khoản khác của chính đơn vị.</param>
    /// <param name="near">Chứng từ chưa khớp gần giống (lệch tiền ít, cùng nội dung) — dễ ghi trùng nếu lập mới.</param>
    public static Suggestion Suggest(Line l, IReadOnlyList<Party> parties, IReadOnlyCollection<string> ownAccounts, Habit? habit, string? near, string debtAccount)
    {
        var text = $"{l.Description} {l.Counterparty}";
        var norm = $" {BankRecon.Norm(text)} ";
        var digits = Digits().Matches(text.Replace(" ", "").Replace("-", "").Replace(".", "")).Select(m => m.Value).Where(x => x.Length >= 6).ToList();
        bool Has(params string[] ws) => ws.Any(w => norm.Contains($" {w} ", StringComparison.Ordinal));
        var amount = Math.Abs(l.Amount);

        if (ownAccounts.Select(OnlyDigits).FirstOrDefault(a => a.Length >= 6 && digits.Any(d => d.Contains(a, StringComparison.Ordinal))) is { } own)
            return new(null, null, $"Chuyển tiền với tài khoản {own} của đơn vị: lập một giấy báo nợ / có giữa hai tài khoản.", false, true, []);
        if (near is not null) return new(null, null, near, false, true, []);
        if (l.Amount < 0 && Has("nsnn", "ngan sach", "ngan sach nha nuoc", "kho bac", "kbnn", "nop thue"))
            return new(null, null, "Nộp ngân sách: lập ở màn Nộp thuế để ghi đúng loại thuế và kỳ.", false, true, []);

        // Nhận ra đối tượng: số tài khoản, mã số thuế, rồi tên.
        Party? who = null;
        var by = "";
        if (parties.Where(p => OnlyDigits(p.BankNo) is { Length: >= 6 } b && digits.Any(d => d.Contains(b, StringComparison.Ordinal))).ToList() is [var p1]) (who, by) = (p1, "số tài khoản");
        else if (parties.Where(p => OnlyDigits(p.TaxCode) is { Length: >= 10 } t && digits.Any(d => d.Contains(t, StringComparison.Ordinal))).ToList() is [var p2]) (who, by) = (p2, "mã số thuế");
        else if (parties.Where(p => CoreName(p.Name) is { Length: > 0 } n && norm.Contains($" {n} ", StringComparison.Ordinal)).ToList() is { Count: > 0 } named)
        {
            // Tên này chứa tên kia ("Minh Anh" trong "Minh Anh Phát"): lấy tên dài nhất, hai tên dài bằng nhau thì không chắc.
            var max = named.Max(p => CoreName(p.Name).Length);
            if (named.Where(p => CoreName(p.Name).Length == max).ToList() is [var p3]) (who, by) = (p3, "tên");
        }

        // Lịch sử chỉ dựa vào chữ trong diễn giải (bỏ số tài khoản, số hoá đơn), nên căn cứ trực tiếp của dòng này luôn xét trước. Lịch sử gắn với một đối tượng chỉ đủ chắc khi
        // chính dòng này cũng nhận ra đúng đối tượng đó; lịch sử không gắn đối tượng (cước, phí) đủ chắc khi dòng không chỉ ra đối tượng nào bằng số tài khoản, mã số thuế.
        var often = habit is { Count: >= 2 };
        var same = often ? $"Giống {habit!.Count} lần trước cùng nội dung." : "";
        var clash = often && who is not null && habit!.PartnerId is int hp && hp != who.Id ? " Các lần trước cùng nội dung lại ghi cho đối tượng khác: kiểm tra." : "";

        // Các hoá đơn cộng lại đúng số tiền (theo số còn nợ, hoặc theo số chưa đối trừ): trả về kèm số đối trừ từng hoá đơn.
        List<OpenDoc>? Fit(List<OpenDoc> docs) => docs.Count == 0 ? null : docs.Sum(d => d.Remaining) == amount ? docs.Select(d => d with { Unsettled = d.Remaining }).ToList()
            : docs.Sum(d => d.Unsettled) == amount ? docs : null;
        var pool = who is null ? parties : [who];
        var told = pool.SelectMany(p => p.Docs.Where(d => Mentions(text, d)).Select(d => (Party: p, Doc: d))).ToList();
        if (told.Count > 0 && told.Select(x => x.Party.Id).Distinct().Count() == 1 && Fit(told.Select(x => x.Doc).ToList()) is { } paid)
            return new(debtAccount, told[0].Party.Id, $"{told[0].Party.Name}: đúng số hoá đơn và đúng số tiền ({string.Join(", ", told.Select(x => x.Doc.InvoiceNo ?? x.Doc.DocNo))}).", clash == "" || by is "số tài khoản" or "mã số thuế", false, paid);
        if (often && habit!.PartnerId is null && (who is null || by == "tên" || (l.Amount < 0 && amount <= MaxFee && Has("phi", "fee", "charge", "sms")))) return new(habit.Account, null, same, true, false, []);
        if (who is not null)
        {
            var sure = clash == "" || by is "số tài khoản" or "mã số thuế";
            if (who.Docs.Select(d => Fit([d])).OfType<List<OpenDoc>>().ToList() is [[var one]])
                return new(debtAccount, who.Id, $"{who.Name} (nhận ra theo {by}): đúng số tiền hoá đơn {one.InvoiceNo ?? one.DocNo}.{clash}", sure, false, [one]);
            if (who.Docs.Count > 1 && Fit(who.Docs) is { } every)
                return new(debtAccount, who.Id, $"{who.Name} (nhận ra theo {by}): đúng tổng {who.Docs.Count} hoá đơn còn nợ.{clash}", sure, false, every);
            if (often && habit!.PartnerId == who.Id) return new(habit.Account, who.Id, $"{who.Name} (nhận ra theo {by}). {same}", true, false, []);
            var due = who.Docs.Sum(d => d.Remaining);
            return new(debtAccount, who.Id, $"{who.Name} (nhận ra theo {by}). " + (due == 0 ? "Không còn hoá đơn nợ: có thể là trả trước." : $"Số tiền khác các hoá đơn còn nợ (tổng {V(due)}).") + clash, false, false, []);
        }
        if (Has("phi", "fee", "charge", "sms") && l.Amount < 0) return new("6427", null, "Phí ngân hàng.", amount <= MaxFee, false, []);
        if (Has("lai", "interest")) return new(l.Amount > 0 ? "515" : "635", null, l.Amount > 0 ? "Lãi tiền gửi." : "Trả lãi: kiểm tra có thuộc khế ước vay không.", false, false, []);
        if (habit is not null && (told.Count == 0 || told.All(x => x.Party.Id == habit.PartnerId)))
            return new(habit.Account, habit.PartnerId, $"Giống {habit.Count} lần trước cùng nội dung" + (habit.PartnerId is null ? "." : ", nhưng dòng này không nêu tên, số tài khoản: kiểm tra đúng đối tượng không."), false, false, []);
        if (told.Count > 0) return new(debtAccount, told[0].Party.Id, $"Có nhắc hoá đơn {told[0].Doc.InvoiceNo ?? told[0].Doc.DocNo} của {told[0].Party.Name} nhưng số tiền khác.", false, false, []);
        if (amount >= 100_000 && parties.SelectMany(p => p.Docs.Select(d => Fit([d])).OfType<List<OpenDoc>>().Select(d => (Party: p, Doc: d[0]))).ToList() is [var only])
            return new(debtAccount, only.Party.Id, $"Chỉ có hoá đơn {only.Doc.InvoiceNo ?? only.Doc.DocNo} của {only.Party.Name} đúng số tiền này; diễn giải không nêu tên.", false, false, [only.Doc]);
        return new(null, null, "Chưa tìm được căn cứ.", false, false, []);
    }

    /// <summary>Chứng từ trên sổ chưa khớp mà gần giống dòng sao kê: cùng chiều, cách không quá 5 ngày, nội dung giống, lệch tiền không quá 1 % hoặc 100.000.</summary>
    public static string? Near(Line l, IEnumerable<BankRecon.BookEntry> book)
    {
        var sl = new BankRecon.StatementLine(l.Id, l.Date, l.Amount, $"{l.Description} {l.Counterparty}", null);
        var hit = book.Where(b => b.Amount != l.Amount && Math.Sign(b.Amount) == Math.Sign(l.Amount) && Math.Abs((b.Date.Date - l.Date.Date).Days) <= BankRecon.MaxDayGap
                && Math.Abs(b.Amount - l.Amount) is var gap && gap <= Math.Max(100_000, Math.Abs(l.Amount) / 100) && gap < Math.Abs(l.Amount) / 2)
            .Select(b => (Entry: b, Score: BankRecon.TextScore(sl, b))).Where(x => x.Score >= 2).OrderByDescending(x => x.Score).FirstOrDefault();
        return hit.Entry is null ? null : $"Gần trùng chứng từ {hit.Entry.VoucherNo} ({V(Math.Abs(hit.Entry.Amount))}), lệch {V(Math.Abs(hit.Entry.Amount - l.Amount))}: sửa chứng từ đó, không lập thêm.";
    }

    private static string V(decimal v) => v.ToString("#,0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
}
