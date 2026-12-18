namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chi phí trả trước (công cụ dụng cụ / chi phí trả trước TK 242) theo kỳ hạn tại ngày báo cáo — B01 [151] / [261].</summary>
public static class PrepaidTerms
{
    /// <summary>
    /// Giá trị còn lại trên sổ tại ngày báo cáo và phần còn phân bổ sau 12 tháng (dài hạn, B01 [261]) của một khoản chi phí trả trước.
    /// Phân bổ các tháng đã chạy lấy số thực tế (actual), tháng chưa chạy lấy theo kế hoạch đường thẳng (có tính đánh giá lại);
    /// tháng phân bổ thứ 12 sau tháng báo cáo vẫn là ngắn hạn. Ghi giảm trong vòng 12 tháng: không có phần dài hạn.
    /// </summary>
    /// <param name="cost">Nguyên giá hiện tại (sau các lần điều chỉnh).</param>
    /// <param name="trackFrom">Ngày bắt đầu dùng phần mềm: phân bổ trước ngày này nằm trong luỹ kế đầu kỳ.</param>
    public static (decimal Book, decimal LongTerm) Position(decimal cost, int months, decimal accumulatedOpening, DateTime start, DateTime? disposal,
        bool byDay, IReadOnlyList<AssetRevaluation> revaluations, IReadOnlyDictionary<(int Year, int Month), decimal> actual, DateTime trackFrom, DateTime date)
    {
        var revs = revaluations.OrderBy(r => r.Month).ToList();
        var reportMonth = new DateTime(date.Year, date.Month, 1);
        var end = reportMonth.AddMonths(12);
        var first = start.Date > trackFrom.Date ? start.Date : trackFrom.Date;
        var acc = accumulatedOpening;
        var booked = accumulatedOpening;
        for (var cursor = new DateTime(first.Year, first.Month, 1); cursor <= end; cursor = cursor.AddMonths(1))
        {
            if (actual.TryGetValue((cursor.Year, cursor.Month), out var real))
            {
                acc += real;
                if (cursor <= reportMonth) booked += real;
                continue;
            }
            acc += PeriodEndRules.AssetDepreciation(cost, months, acc, start, null, cursor.Year, cursor.Month, byDay, revs);
        }
        decimal CostAt(DateTime m) => revs.Where(r => r.Month <= m).Select(r => r.NewCost).LastOrDefault(revs.Count > 0 ? revs[0].OldCost : cost);
        if (disposal is DateTime d0 && d0.Date <= date.Date) return (0, 0);
        var book = Math.Max(0, CostAt(reportMonth) - booked - PeriodEndRules.RevaluationAdjustment(revs.Where(r => r.Month <= reportMonth)));
        if (disposal is DateTime d && d.Date < end.AddMonths(1)) return (book, 0);
        var longTerm = Math.Max(0, CostAt(end) - acc - PeriodEndRules.RevaluationAdjustment(revs.Where(r => r.Month <= end)));
        return (book, longTerm);
    }
}
