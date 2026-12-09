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
}
