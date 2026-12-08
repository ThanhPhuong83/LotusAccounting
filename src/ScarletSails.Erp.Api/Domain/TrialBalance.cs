namespace ScarletSails.Erp.Api.Domain;

public sealed record TbAccount(string Code, string Name, string? ParentCode, int Level, bool TrackPartner);

/// <summary>Số liệu gộp theo (tài khoản chi tiết, đối tượng): dư đầu ròng (Nợ − Có), phát sinh Nợ, phát sinh Có.</summary>
public sealed record TbAggregate(string Account, int PartnerId, decimal OpeningNet, decimal PeriodDebit, decimal PeriodCredit);

public sealed class TbRow
{
    public required string Code { get; init; }
    public required string Name { get; init; }
    public int Level { get; init; }
    public bool IsDetail { get; init; }
    public decimal OpeningDebit { get; set; }
    public decimal OpeningCredit { get; set; }
    public decimal PeriodDebit { get; set; }
    public decimal PeriodCredit { get; set; }
    public decimal ClosingDebit { get; set; }
    public decimal ClosingCredit { get; set; }

    public bool IsZero => OpeningDebit == 0 && OpeningCredit == 0 && PeriodDebit == 0
                          && PeriodCredit == 0 && ClosingDebit == 0 && ClosingCredit == 0;
}

/// <summary>
/// Bảng cân đối phát sinh các tài khoản.
/// Số dư được tách bên Nợ/Có theo từng đối tượng với TK theo dõi đối tượng (131, 331…),
/// còn lại theo từng TK chi tiết; sau đó cộng dồn lên các TK cấp trên. Như vậy TK lưỡng tính
/// hiện đủ cả dư Nợ (khách còn nợ) và dư Có (khách trả trước) thay vì bù trừ mất.
/// </summary>
public static class TrialBalanceCalculator
{
    public static (List<TbRow> rows, TbRow total) Compute(
        IReadOnlyList<TbAccount> accounts, IEnumerable<TbAggregate> data, bool includeZero = false, int maxLevel = 99)
    {
        var byCode = accounts.ToDictionary(a => a.Code);
        var hasChild = accounts.Where(a => a.ParentCode != null).Select(a => a.ParentCode!).ToHashSet();
        var rows = accounts.ToDictionary(a => a.Code, a => new TbRow
        {
            Code = a.Code, Name = a.Name, Level = a.Level, IsDetail = !hasChild.Contains(a.Code),
        });

        // Gộp theo khoá tách số dư: (TK, đối tượng) nếu TK theo dõi đối tượng, ngược lại (TK, 0).
        var groups = data
            .GroupBy(d => (d.Account, Partner: byCode.TryGetValue(d.Account, out var a) && a.TrackPartner ? d.PartnerId : 0))
            .Select(g => (g.Key.Account,
                Open: g.Sum(x => x.OpeningNet), Pd: g.Sum(x => x.PeriodDebit), Pc: g.Sum(x => x.PeriodCredit)));

        foreach (var (account, open, pd, pc) in groups)
        {
            if (!rows.ContainsKey(account))
            {
                // Có số liệu ở TK không còn trong danh mục: vẫn hiện để không lệch tổng.
                rows[account] = new TbRow { Code = account, Name = "(không có trong danh mục)", Level = 1, IsDetail = true };
            }
            var close = open + pd - pc;
            foreach (var row in Chain(account, byCode, rows))
            {
                if (open > 0) row.OpeningDebit += open; else row.OpeningCredit -= open;
                row.PeriodDebit += pd;
                row.PeriodCredit += pc;
                if (close > 0) row.ClosingDebit += close; else row.ClosingCredit -= close;
            }
        }

        var total = new TbRow { Code = "", Name = "Tổng cộng", Level = 0 };
        foreach (var r in rows.Values.Where(r => r.Level == 1 || !byCode.ContainsKey(r.Code)))
        {
            total.OpeningDebit += r.OpeningDebit; total.OpeningCredit += r.OpeningCredit;
            total.PeriodDebit += r.PeriodDebit; total.PeriodCredit += r.PeriodCredit;
            total.ClosingDebit += r.ClosingDebit; total.ClosingCredit += r.ClosingCredit;
        }

        var list = rows.Values
            .Where(r => r.Level <= maxLevel && (includeZero || !r.IsZero))
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .ToList();
        return (list, total);
    }

    /// <summary>TK và mọi TK cấp trên (theo parent_code), có chặn vòng lặp do dữ liệu sai.</summary>
    private static IEnumerable<TbRow> Chain(string code, Dictionary<string, TbAccount> byCode, Dictionary<string, TbRow> rows)
    {
        var seen = new HashSet<string>();
        string? current = code;
        while (current != null && seen.Add(current) && rows.TryGetValue(current, out var row))
        {
            yield return row;
            current = byCode.TryGetValue(current, out var acc) ? acc.ParentCode : null;
        }
    }
}
