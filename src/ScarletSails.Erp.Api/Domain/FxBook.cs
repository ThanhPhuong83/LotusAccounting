namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Tỷ giá ghi sổ (tuỳ chọn đơn vị "book"): trên chứng từ ngoại tệ,
/// <list type="bullet">
/// <item>bên Có tiền ngoại tệ / vàng (1112, 1122, 1113, 1123) theo tỷ giá ghi sổ bình quân di động của tài khoản;</item>
/// <item>bên Có khoản phải thu (131, 136, 1388, 141, 244) và bên Nợ khoản phải trả (331, 336, 3388, 341, 344, 335) theo tỷ giá ghi sổ đích danh
/// (số dư VND / nguyên tệ của đối tượng);</item>
/// <item>bên còn lại theo tỷ giá giao dịch (tỷ giá chứng từ); chuyển giữa hai tài khoản tiền ngoại tệ: bên Nợ nhận đúng giá trị ghi sổ bên Có.</item>
/// </list>
/// Dòng chứng từ một số VND cho cả Nợ và Có: lấy giá trị bên Nợ, bên Có lệch thì thêm dòng Nợ 635 / Có TK đó (lỗ) hoặc Nợ TK đó / Có 515 (lãi).
/// </summary>
public static class FxBookRules
{
    public const string Gain = "515";
    public const string Loss = "635";
    private static readonly string[] FcMoney = ["1112", "1122", "1113", "1123"];
    private static readonly string[] Receivables = ["131", "136", "1388", "141", "244"];
    private static readonly string[] Payables = ["331", "336", "3388", "341", "344", "335"];

    public static bool IsFcMoney(string account) => FcMoney.Any(p => account.StartsWith(p, StringComparison.Ordinal));
    public static bool BookOnCredit(string account) => IsFcMoney(account) || Receivables.Any(p => account.StartsWith(p, StringComparison.Ordinal));
    public static bool BookOnDebit(string account) => Payables.Any(p => account.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Tài khoản số dư bên Có (phải trả): tỷ giá = dư Có VND / dư Có nguyên tệ.</summary>
    public static bool CreditNature(string account) => BookOnDebit(account);

    public sealed record Adjust(string Debit, string Credit, decimal Vnd);

    /// <summary>VND của dòng (= giá trị bên Nợ) và dòng chênh lệch để bên Có đúng giá trị của nó (null = không chênh).</summary>
    public static (decimal Main, Adjust? Extra) Split(string debit, string credit, decimal voucherVnd, decimal? debitBook, decimal? creditBook)
    {
        var main = debitBook ?? (IsFcMoney(debit) && IsFcMoney(credit) && creditBook is decimal cb ? cb : voucherVnd);
        var creditValue = creditBook ?? voucherVnd;
        var diff = creditValue - main;
        return diff switch
        {
            0 => (main, null),
            > 0 => (main, new Adjust(Loss, credit, diff)),
            _ => (main, new Adjust(credit, Gain, -diff)),
        };
    }

    /// <summary>Tỷ giá ghi sổ từ số dư (VND, nguyên tệ) cùng chiều; nguyên tệ ≤ 0 → không có (dùng tỷ giá giao dịch).</summary>
    public static decimal? Rate(decimal vnd, decimal fc) => fc > 0 && vnd > 0 ? vnd / fc : null;

    /// <summary>Dòng có vế quy đổi theo tỷ giá ghi sổ (Có tiền ngoại tệ / phải thu, Nợ phải trả).</summary>
    public static bool Touches(string debit, string credit) => BookOnDebit(debit) || BookOnCredit(credit);

    /// <summary>
    /// Tính lại: VND theo tỷ giá chứng từ của dòng — đã lưu (fx_base_vnd); dòng lưu trước khi có cột này: chứng từ chưa có dòng chênh lệch thì chính
    /// amount_vnd (chưa quy đổi), có thì nguyên tệ × tỷ giá chứng từ.
    /// </summary>
    public static decimal BaseVnd(decimal amountVnd, decimal? fxBase, bool hasAdjust, decimal amount, decimal rate)
        => fxBase ?? (hasAdjust ? decimal.Round(amount * rate, 0, MidpointRounding.AwayFromZero) : amountVnd);

    public sealed record AdjustLine(string Debit, string Credit, decimal Vnd, int? PartnerId);

    /// <summary>Hai bộ dòng chênh lệch như nhau (không kể thứ tự).</summary>
    public static bool SameAdjusts(IEnumerable<AdjustLine> a, IEnumerable<AdjustLine> b)
    {
        static IEnumerable<AdjustLine> Sort(IEnumerable<AdjustLine> x) => x.OrderBy(l => l.Debit, StringComparer.Ordinal).ThenBy(l => l.Credit, StringComparer.Ordinal)
            .ThenBy(l => l.Vnd).ThenBy(l => l.PartnerId);
        return Sort(a).SequenceEqual(Sort(b));
    }

    /// <summary>Lỗ (+) / lãi (−) ròng của các dòng chênh lệch.</summary>
    public static decimal Net(IEnumerable<AdjustLine> lines) => lines.Sum(l => l.Debit == Loss ? l.Vnd : l.Credit == Gain ? -l.Vnd : 0);

    /// <summary>
    /// "Cần tính lại từ ngày" sau khi đã tính lại các chứng từ ngoại tệ [from .. to] (to null = đến hết): ngày đánh dấu nằm trong khoảng thì xong
    /// (tính đến hết) hoặc chuyển sang ngày sau khoảng (các chứng từ sau khoảng vẫn tính trên số dư cũ); nằm trước / sau khoảng thì giữ nguyên.
    /// </summary>
    public static DateTime? DirtyAfterRecalc(DateTime? dirty, DateTime from, DateTime? to)
    {
        if (dirty is not { } d || d.Date < from.Date) return dirty;
        if (to is not { } t) return null;
        return d.Date > t.Date ? dirty : t.Date.AddDays(1);
    }
}
