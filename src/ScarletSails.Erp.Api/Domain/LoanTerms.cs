namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một khế ước đi vay còn dư nợ tại ngày báo cáo, phân theo kỳ hạn (B01 [320] / [338], thuyết minh B09 mục 7).</summary>
/// <param name="Maturity">Kỳ trả cuối theo lịch trả nợ, không có lịch thì ngày đáo hạn.</param>
/// <param name="LongTermVnd">Phần gốc đến hạn sau 12 tháng (VND); null = không xác định kỳ hạn (xếp ngắn hạn).</param>
/// <param name="LongContract">Khế ước dài hạn (kỳ hạn gốc trên 12 tháng) — phần ngắn hạn của nó là "nợ vay dài hạn đến hạn trả".</param>
public sealed record LoanTermRow(string Code, string? Lender, string Account, string Currency, decimal InterestRate, DateTime? Maturity,
    decimal OutstandingVnd, decimal? LongTermVnd, bool LongContract)
{
    public decimal ShortTermVnd => OutstandingVnd - (LongTermVnd ?? 0);
}

public static class LoanTerms
{
    /// <summary>Phần dài hạn cộng theo TK vay.</summary>
    public static Dictionary<string, decimal> ByAccount(IEnumerable<LoanTermRow> rows)
        => rows.Where(r => (r.LongTermVnd ?? 0) > 0).GroupBy(r => r.Account).ToDictionary(g => g.Key, g => g.Sum(r => r.LongTermVnd!.Value));

    /// <summary>
    /// Số dư vay theo kỳ hạn tại một ngày, khớp B01: dài hạn = phần đã tách (chặn ở số dư Có từng TK); ngắn hạn = số dư TK 341 − dài hạn;
    /// trong ngắn hạn, "nợ vay dài hạn đến hạn trả" = phần ngắn hạn của khế ước dài hạn (không vượt ngắn hạn).
    /// </summary>
    public static (decimal Short, decimal CurrentPortion, decimal Long, decimal Total) Split(IReadOnlyList<FsBalance> balances, IReadOnlyList<LoanTermRow> rows)
    {
        var total = -balances.Where(b => b.Account.StartsWith("341", StringComparison.Ordinal)).Sum(b => b.NetDebit);
        var (_, moved) = FinancialReports.SplitLongTermLoans(balances, ByAccount(rows));
        var lng = moved.Values.Sum();
        var shortPart = total - lng;
        var current = Math.Max(0, Math.Min(shortPart, rows.Where(r => r.LongContract).Sum(r => r.ShortTermVnd)));
        return (shortPart, current, lng, total);
    }
}
