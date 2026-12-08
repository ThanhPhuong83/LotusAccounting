namespace ScarletSails.Erp.Api.Domain;

/// <param name="Taxable">Thu nhập chịu thuế = lợi nhuận kế toán trước thuế + điều chỉnh tăng − điều chỉnh giảm.</param>
/// <param name="TaxableIncome">Thu nhập tính thuế = thu nhập chịu thuế − thu nhập miễn thuế − lỗ được chuyển (không âm).</param>
public sealed record CitResult(decimal Taxable, decimal Exempt, decimal LossUsed, decimal TaxableIncome, decimal Tax);

/// <summary>Một năm phát sinh lỗ trên phụ lục 03-2A, nhìn từ năm quyết toán.</summary>
/// <param name="UsedBefore">Đã chuyển vào các năm trước năm quyết toán.</param>
/// <param name="UsedThisYear">Chuyển vào năm quyết toán.</param>
/// <param name="Remaining">Còn được chuyển sang các năm sau (0 khi hết hạn 5 năm sau năm quyết toán).</param>
public sealed record LossLine(int LossYear, decimal Amount, decimal UsedBefore, decimal UsedThisYear, decimal Remaining, int LastYear);

public static class CitRules
{
    /// <summary>Số năm lỗ được chuyển liên tục, kể từ năm sau năm phát sinh lỗ.</summary>
    public const int LossCarryYears = 5;

    /// <summary>
    /// Phân bổ số lỗ đã chuyển của từng năm vào các năm lỗ: lỗ phát sinh trước chuyển trước, chỉ trong 5 năm kể từ năm sau năm lỗ.
    /// Trả số còn chưa phân bổ được (khai chuyển vượt lỗ còn được chuyển) theo năm sử dụng.
    /// </summary>
    public static (Dictionary<(int LossYear, int UseYear), decimal> Alloc, Dictionary<int, decimal> Overflow) AllocateLosses(
        IEnumerable<(int Year, decimal Amount)> losses, IEnumerable<(int Year, decimal Amount)> usages)
    {
        var left = losses.GroupBy(l => l.Year).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var alloc = new Dictionary<(int, int), decimal>();
        var overflow = new Dictionary<int, decimal>();
        foreach (var u in usages.GroupBy(u => u.Year).OrderBy(g => g.Key))
        {
            var need = u.Sum(x => x.Amount);
            foreach (var ly in left.Keys.Where(l => l < u.Key && l >= u.Key - LossCarryYears).OrderBy(l => l).ToList())
            {
                if (need <= 0) break;
                var take = Math.Min(need, left[ly]);
                if (take <= 0) continue;
                left[ly] -= take;
                need -= take;
                alloc[(ly, u.Key)] = alloc.GetValueOrDefault((ly, u.Key)) + take;
            }
            if (need > 0) overflow[u.Key] = need;
        }
        return (alloc, overflow);
    }

    /// <summary>Lỗ còn được chuyển vào năm (trước khi dùng năm đó): lỗ 5 năm liền trước trừ phần đã chuyển ở các năm trước.</summary>
    public static decimal LossAvailable(IReadOnlyList<(int Year, decimal Amount)> losses, IReadOnlyList<(int Year, decimal Amount)> usages, int year)
    {
        var (alloc, _) = AllocateLosses(losses, usages.Where(u => u.Year < year));
        return losses.Where(l => l.Year < year && l.Year >= year - LossCarryYears)
            .Sum(l => l.Amount - alloc.Where(a => a.Key.LossYear == l.Year).Sum(a => a.Value));
    }

    /// <summary>Phụ lục 03-2A cho năm quyết toán: các năm lỗ còn trong hạn chuyển vào năm đó.</summary>
    public static List<LossLine> LossSchedule(IReadOnlyList<(int Year, decimal Amount)> losses, IReadOnlyList<(int Year, decimal Amount)> usages, int year)
    {
        var (alloc, _) = AllocateLosses(losses, usages.Where(u => u.Year <= year));
        return losses.Where(l => l.Year < year && l.Year >= year - LossCarryYears).OrderBy(l => l.Year).Select(l =>
        {
            var before = alloc.Where(a => a.Key.LossYear == l.Year && a.Key.UseYear < year).Sum(a => a.Value);
            var now = alloc.Where(a => a.Key.LossYear == l.Year && a.Key.UseYear == year).Sum(a => a.Value);
            var last = l.Year + LossCarryYears;
            return new LossLine(l.Year, l.Amount, before, now, last > year ? l.Amount - before - now : 0, last);
        }).ToList();
    }

    /// <summary>
    /// Tính thuế TNDN theo bố cục tờ khai quyết toán: miễn thuế và lỗ chỉ trừ vào phần thu nhập còn dương; lỗ không vượt số khai và số còn được chuyển.
    /// </summary>
    public static CitResult Compute(decimal profit, decimal add, decimal less, decimal exempt, decimal loss, decimal lossAvailable, decimal rate)
    {
        var taxable = profit + add - less;
        var ex = Math.Min(Math.Max(exempt, 0), Math.Max(taxable, 0));
        var lossUsed = Math.Min(Math.Min(Math.Max(loss, 0), Math.Max(lossAvailable, 0)), Math.Max(taxable - ex, 0));
        var income = Math.Max(taxable - ex - lossUsed, 0);
        return new CitResult(taxable, ex, lossUsed, income, decimal.Round(income * rate / 100, 0, MidpointRounding.AwayFromZero));
    }
}
