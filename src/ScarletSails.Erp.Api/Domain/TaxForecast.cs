namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Kỳ thuế GTGT đã ghi nhận: số phải nộp trên sổ (Có 33311 − Nợ không phải tiền), số còn nợ sau đối trừ, kỳ đã có bút toán khấu trừ (chứng từ KT) chưa,
/// số dư TK 133 tại cuối kỳ (kỳ đang mở: đến ngày xem).
/// </summary>
public sealed record VatPeriodIn(string Period, DateTime End, decimal Amount, decimal Unpaid, bool Offset, decimal InputBalance);

/// <summary>Kỳ GTGT sau khi trừ thuế đầu vào chưa khấu trừ: số được trừ, số phải nộp thuần, số còn nợ thuần.</summary>
public sealed record VatNet(string Period, decimal Deduction, decimal Net, decimal Unpaid);

/// <summary>
/// Một kỳ khai thuế đều đặn (tháng / quý) để ước tính: số đã ghi nhận trên sổ; Expected = số cả kỳ của kỳ đã kết thúc
/// (TNDN quý chưa ghi nhận: lợi nhuận quý × thuế suất; loại khác: bằng số ghi nhận).
/// Kỳ đang mở / kỳ sau: Projected (có) thay cho bình quân — vd TNDN quý đang mở theo lợi nhuận đến ngày xem; Credit = số dự kiến được trừ thêm
/// (GTGT hàng nhập khẩu nộp khi hàng về trong kỳ → thuế đầu vào được khấu trừ).
/// </summary>
public sealed record TaxPeriodIn(string Period, DateTime End, DateTime Due, decimal Recorded, decimal Expected, decimal Credit = 0,
    decimal? Projected = null, string? ProjectedBasis = null);

/// <summary>Phần thuế ước tính thêm của một kỳ: Amount = số cả kỳ ước tính − số dự kiến được trừ (CreditUsed) − số đã ghi nhận − số đã nộp trước (AdvanceUsed).</summary>
public sealed record TaxEstimate(string Period, DateTime End, DateTime Due, decimal Amount, decimal Recorded, decimal AdvanceUsed, string Basis,
    decimal CreditUsed = 0);

/// <summary>Dự báo thuế phải nộp cho dự báo dòng tiền: trừ thuế GTGT đầu vào chưa khấu trừ, ước tính các kỳ chưa phát sinh đủ.</summary>
public static class TaxForecast
{
    /// <summary>Số kỳ đã kết thúc gần nhất lấy bình quân.</summary>
    public const int Window = 3;

    /// <summary>
    /// Kỳ GTGT chưa lập bút toán khấu trừ (kỳ đang mở, hoặc kỳ đã qua quên khấu trừ): số trên sổ là thuế đầu ra → trừ thuế đầu vào còn trên TK 133
    /// tại cuối kỳ. Xét theo thứ tự kỳ; phần đầu vào đã dùng cho kỳ trước (chưa ghi sổ) không dùng lại cho kỳ sau. Kỳ đã khấu trừ giữ nguyên.
    /// </summary>
    public static List<VatNet> NetVat(IEnumerable<VatPeriodIn> periods)
    {
        decimal used = 0;
        var list = new List<VatNet>();
        foreach (var p in periods.OrderBy(p => p.End))
        {
            var d = 0m;
            if (!p.Offset && p.Amount > 0)
            {
                d = Math.Min(Math.Max(0, p.InputBalance - used), p.Amount);
                used += d;
            }
            list.Add(new(p.Period, d, p.Amount - d, Math.Max(0, p.Unpaid - d)));
        }
        return list;
    }

    /// <summary>
    /// Khoản thuế ước tính thêm cho các kỳ có hạn nộp trong [asOf, horizon]:
    /// kỳ đã kết thúc → Expected − số ghi nhận (chỉ TNDN quý chưa ghi nhận có chênh lệch);
    /// kỳ đang mở / kỳ sau → bình quân Expected của tối đa <see cref="Window"/> kỳ đã kết thúc gần nhất (<see cref="History"/>) − số đã ghi nhận của kỳ đó;
    /// có số cùng kỳ năm trước và đủ <see cref="Window"/> kỳ gần nhất cùng các kỳ tương ứng năm trước → theo mùa vụ: cùng kỳ năm trước × xu hướng
    /// (tổng các kỳ gần nhất / tổng các kỳ đó năm trước, giới hạn 50%–200%).
    /// Số đã nộp trước / nộp thừa của loại thuế (chưa gán vào kỳ nào) trừ dần vào các kỳ sớm nhất. Chưa có lịch sử → không ước tính kỳ mở.
    /// </summary>
    public static List<TaxEstimate> Estimate(IReadOnlyList<TaxPeriodIn> periods, DateTime asOf, DateTime horizon, decimal advance, string closedBasis)
    {
        var last = History(periods, asOf);
        decimal? avg = last.Count == 0 ? null : decimal.Round(last.Average(p => Math.Max(0, p.Expected)), 0, MidpointRounding.AwayFromZero);
        var avgBasis = last.Count switch
        {
            0 => "",
            1 => $"số {Lower(last[0].Period)}",
            _ => $"bình quân {Lower(last[0].Period)} – {Lower(last[^1].Period)}",
        };
        var trend = Trend(periods, last);
        var left = Math.Max(0, advance);
        var list = new List<TaxEstimate>();
        foreach (var p in periods.Where(p => p.Due.Date >= asOf.Date && p.Due.Date <= horizon.Date).OrderBy(p => p.Due).ThenBy(p => p.End))
        {
            decimal full;
            string basis;
            if (p.End.Date < asOf.Date) (full, basis) = (p.Expected, closedBasis);
            else if (p.Projected is decimal pj) (full, basis) = (Math.Max(0, pj), p.ProjectedBasis ?? "");
            else if (trend is decimal t && LastYear(periods, p.End) is { Expected: > 0 } ly)
                (full, basis) = (decimal.Round(ly.Expected * t, 0, MidpointRounding.AwayFromZero),
                    $"cùng kỳ năm trước ({Lower(ly.Period)}) × xu hướng {t * 100:0}% ({avgBasis.Replace("bình quân ", "")} so với cùng kỳ)");
            else if (avg is decimal a) (full, basis) = (a, avgBasis);
            else continue;
            var credit = p.End.Date < asOf.Date ? 0 : Math.Min(Math.Max(0, p.Credit), full);
            full -= credit;
            var extra = Math.Max(0, full - Math.Max(0, p.Recorded));
            var use = Math.Min(left, extra);
            left -= use;
            extra -= use;
            if (extra > 0) list.Add(new(p.Period, p.End, p.Due, extra, Math.Max(0, p.Recorded), use, basis, credit));
        }
        return list;
    }

    /// <summary>Kỳ cùng tháng / quý của năm trước (theo tháng của ngày cuối kỳ).</summary>
    public static TaxPeriodIn? LastYear(IReadOnlyList<TaxPeriodIn> periods, DateTime end)
        => periods.FirstOrDefault(x => x.End.Year == end.Year - 1 && x.End.Month == end.Month);

    /// <summary>Tỷ lệ xu hướng: tổng các kỳ gần nhất / tổng các kỳ đó năm trước (đủ <see cref="Window"/> kỳ, mọi kỳ năm trước có số), giới hạn 0,5–2.</summary>
    public static decimal? Trend(IReadOnlyList<TaxPeriodIn> periods, IReadOnlyList<TaxPeriodIn> recent)
    {
        if (recent.Count < Window) return null;
        var ly = recent.Select(h => LastYear(periods, h.End)).ToList();
        if (ly.Any(x => x is not { Expected: > 0 })) return null;
        var t = recent.Sum(h => Math.Max(0, h.Expected)) / ly.Sum(x => x!.Expected);
        return decimal.Round(Math.Clamp(t, 0.5m, 2m), 4);
    }

    /// <summary>
    /// Kỳ lấy bình quân: tối đa <see cref="Window"/> kỳ đã kết thúc gần nhất, tính từ kỳ đầu tiên có phát sinh loại thuế này
    /// (các kỳ đầu chưa phát sinh — mới thành lập, chưa kinh doanh — không kéo bình quân xuống 0).
    /// </summary>
    public static List<TaxPeriodIn> History(IReadOnlyList<TaxPeriodIn> periods, DateTime asOf)
    {
        var closed = periods.Where(p => p.End.Date < asOf.Date).OrderBy(p => p.End).SkipWhile(p => p.Expected <= 0).ToList();
        return closed.Skip(Math.Max(0, closed.Count - Window)).ToList();
    }

    /// <summary>
    /// Các kỳ khai liên tiếp từ kỳ chứa <paramref name="first"/>: mọi kỳ đã kết thúc trước <paramref name="asOf"/> (để lấy bình quân) và các kỳ sau
    /// có hạn nộp không quá <paramref name="horizon"/>.
    /// </summary>
    public static List<(string Label, DateTime End, DateTime Due)> Periods(Func<DateTime, (string Label, DateTime End, DateTime Due)> periodOf,
        DateTime first, DateTime asOf, DateTime horizon)
    {
        var list = new List<(string, DateTime, DateTime)>();
        var d = first.Date;
        for (var guard = 0; guard < 1200; guard++)
        {
            var p = periodOf(d);
            if (p.Due.Date > horizon.Date && p.End.Date >= asOf.Date) break;
            list.Add(p);
            d = p.End.Date.AddDays(1);
        }
        return list;
    }

    /// <summary>TNDN tạm tính của một quý: lợi nhuận kế toán dương × thuế suất (%), làm tròn đồng.</summary>
    /// <summary>Số ngày tối thiểu đã qua của quý đang mở để ước tính TNDN theo lợi nhuận đến ngày xem (ít hơn: dùng bình quân các quý trước).</summary>
    public const int CitProjectMinDays = 30;

    /// <summary>
    /// TNDN quý đang mở theo lợi nhuận từ đầu quý đến ngày xem quy ra cả quý (× số ngày quý / số ngày đã qua) × thuế suất; null khi quý mới qua dưới
    /// <see cref="CitProjectMinDays"/> ngày hoặc ngày xem ngoài quý.
    /// </summary>
    public static decimal? CitProjected(decimal profitToDate, DateTime quarterStart, DateTime quarterEnd, DateTime asOf, decimal ratePercent)
    {
        if (asOf.Date < quarterStart.Date || asOf.Date > quarterEnd.Date) return null;
        var elapsed = (asOf.Date - quarterStart.Date).Days + 1;
        if (elapsed < CitProjectMinDays) return null;
        var total = (quarterEnd.Date - quarterStart.Date).Days + 1;
        return CitOf(profitToDate * total / elapsed, ratePercent);
    }

    public static decimal CitOf(decimal profit, decimal ratePercent) =>
        decimal.Round(Math.Max(0, profit) * ratePercent / 100m, 0, MidpointRounding.AwayFromZero);

    private static string Lower(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
