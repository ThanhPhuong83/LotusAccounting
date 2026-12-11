using System.Globalization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một chỉ tiêu tờ khai bổ sung: số đã kê khai (lần trước) — số điều chỉnh (lần này) — chênh lệch.</summary>
public sealed record TaxFilingDiff(string Key, decimal Declared, decimal Adjusted)
{
    public decimal Difference => Adjusted - Declared;
}

/// <summary>Kỳ khai thuế (tháng / quý), lần khai, chênh lệch giữa hai lần khai.</summary>
public static class TaxFilingRules
{
    public static readonly string[] Forms = ["01/GTGT", "05/KK-TNCN"];

    public static (DateTime From, DateTime To) Range(string kind, int year, int period)
    {
        if (year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
        return kind switch
        {
            "M" when period is >= 1 and <= 12 => (new DateTime(year, period, 1), new DateTime(year, period, 1).AddMonths(1).AddDays(-1)),
            "Q" when period is >= 1 and <= 4 => (new DateTime(year, period * 3 - 2, 1), new DateTime(year, period * 3 - 2, 1).AddMonths(3).AddDays(-1)),
            _ => throw new ErpException("Kỳ khai không hợp lệ: tháng 1–12 hoặc quý 1–4."),
        };
    }

    public static string Label(string kind, int year, int period) => kind == "M" ? $"Tháng {period:00}/{year}" : $"Quý {period} năm {year}";

    public static string VersionLabel(int version) => version == 0 ? "Lần đầu" : $"Bổ sung lần {version}";

    /// <summary>Kỳ ngay trước (cùng loại kỳ): tháng trước / quý trước.</summary>
    public static (int Year, int Period) Previous(string kind, int year, int period)
        => period > 1 ? (year, period - 1) : (year - 1, kind == "M" ? 12 : 4);

    /// <summary>Các chỉ tiêu khác nhau giữa lần khai trước và lần này (theo thứ tự khoá của lần này, rồi khoá chỉ có ở lần trước).</summary>
    public static List<TaxFilingDiff> Diff(IReadOnlyDictionary<string, decimal> declared, IReadOnlyDictionary<string, decimal> adjusted)
        => adjusted.Keys.Concat(declared.Keys.Where(k => !adjusted.ContainsKey(k)))
            .Select(k => new TaxFilingDiff(k, declared.GetValueOrDefault(k), adjusted.GetValueOrDefault(k)))
            .Where(d => d.Difference != 0).ToList();

    /// <summary>Kiểm tra mã giao dịch / ngày nộp khi đánh dấu đã nộp.</summary>
    public static void EnsureFiling(DateTime filedAt, DateTime periodEnd, string? transactionNo)
    {
        if (filedAt.Date <= periodEnd.Date) throw new ErpException($"Ngày nộp phải sau ngày cuối kỳ ({periodEnd.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}).");
        if (filedAt.Date > DateTime.Today) throw new ErpException("Ngày nộp không được sau hôm nay.");
        if (transactionNo is { Length: > 60 }) throw new ErpException("Mã giao dịch điện tử tối đa 60 ký tự.");
    }
}
