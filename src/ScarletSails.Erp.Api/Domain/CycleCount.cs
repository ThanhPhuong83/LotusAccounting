using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Kiểm kê kho luân phiên (169): phân loại ABC theo nguyên tắc Pareto, lịch đếm theo số lần đếm / năm của từng nhóm, dung sai chênh lệch.
/// Mọi ngưỡng là tham số của đơn vị (mặc định thông lệ: A 80% luỹ kế / 12 lần năm / dung sai 0%, B 95% / 4 lần / 2%, C còn lại / 1 lần / 5%).
/// Kiểm kê luân phiên bổ sung, không thay thế kiểm kê cuối kỳ kế toán năm (Luật Kế toán 2015, Điều 40).
/// </summary>
public static class CycleCount
{
    public static readonly Dictionary<string, string> Bases = new()
    {
        ["value"] = "Giá trị xuất kho trong kỳ (giá vốn)",
        ["hits"] = "Số lần xuất kho trong kỳ (số chứng từ)",
    };

    public sealed record Policy(string Basis, int Months, decimal APct, decimal BPct, int CountsA, int CountsB, int CountsC, decimal TolA, decimal TolB,
        decimal TolC, decimal TolValue, DateTime? StartDate, bool Blind)
    {
        public static readonly Policy Default = new("value", 12, 80, 95, 12, 4, 1, 0, 2, 5, 0, null, true);

        public int Counts(string cls) => cls switch { "A" => CountsA, "B" => CountsB, _ => CountsC };
        public decimal Tolerance(string cls) => cls switch { "A" => TolA, "B" => TolB, _ => TolC };
        public int IntervalDays(string cls) => CycleCount.IntervalDays(Counts(cls));

        public void Validate()
        {
            if (!Bases.ContainsKey(Basis ?? "")) throw new ErpException("Tiêu chí phân loại không hợp lệ.");
            if (Months is < 1 or > 36) throw new ErpException("Số tháng xét phân loại từ 1 đến 36.");
            if (APct <= 0 || APct >= 100) throw new ErpException("Ngưỡng luỹ kế nhóm A phải lớn hơn 0 và nhỏ hơn 100%.");
            if (BPct <= APct || BPct > 100) throw new ErpException("Ngưỡng luỹ kế nhóm B phải lớn hơn nhóm A và không quá 100%.");
            foreach (var c in new[] { CountsA, CountsB, CountsC })
                if (c is < 1 or > 365) throw new ErpException("Số lần đếm / năm từ 1 đến 365.");
            if (CountsA < CountsB || CountsB < CountsC) throw new ErpException("Số lần đếm / năm phải giảm dần A ≥ B ≥ C.");
            if (TolA < 0 || TolB < 0 || TolC < 0 || TolValue < 0) throw new ErpException("Dung sai không được âm.");
        }
    }

    public sealed record Classified(int ItemId, decimal Metric, string Class, decimal Share, decimal CumShare, int Rank);

    /// <summary>
    /// Phân loại ABC: xếp giảm dần theo chỉ tiêu; mặt hàng thuộc A khi tỷ trọng luỹ kế các mặt hàng xếp trước nó &lt; ngưỡng A (mặt hàng lớn nhất luôn A),
    /// B khi &lt; ngưỡng B, còn lại C. Chỉ tiêu ≤ 0 (không xuất trong kỳ) → C. Tỷ trọng tính theo %.
    /// </summary>
    public static List<Classified> Classify(IEnumerable<(int ItemId, decimal Metric)> items, decimal aPct, decimal bPct)
    {
        var list = items.OrderByDescending(x => x.Metric).ThenBy(x => x.ItemId).ToList();
        var total = list.Where(x => x.Metric > 0).Sum(x => x.Metric);
        var result = new List<Classified>(list.Count);
        decimal cum = 0;
        var rank = 0;
        foreach (var (id, m) in list)
        {
            rank++;
            if (m <= 0 || total <= 0)
            {
                result.Add(new(id, m, "C", 0, total > 0 ? 100 : 0, rank));
                continue;
            }
            var before = cum;
            var share = m * 100 / total;
            cum += share;
            var cls = before < aPct ? "A" : before < bPct ? "B" : "C";
            result.Add(new(id, m, cls, decimal.Round(share, 4), decimal.Round(Math.Min(cum, 100), 4), rank));
        }
        return result;
    }

    /// <summary>Khoảng cách giữa hai lần đếm (ngày) = 365 / số lần đếm trong năm, làm tròn lên.</summary>
    public static int IntervalDays(int countsPerYear)
        => countsPerYear <= 0 ? throw new ErpException("Số lần đếm / năm phải lớn hơn 0.") : (int)Math.Ceiling(365m / countsPerYear);

    /// <summary>
    /// Ngày đến hạn đếm: đã đếm → lần đếm gần nhất + khoảng cách của nhóm; chưa đếm lần nào → rải đều trong khoảng cách đầu tiên kể từ ngày bắt đầu lịch theo thứ
    /// tự trong nhóm (giá trị tồn lớn trước) để khối lượng đếm mỗi ngày đều nhau.
    /// </summary>
    public static DateTime NextDue(DateTime? lastCount, int intervalDays, DateTime start, int indexInClass, int classSize)
    {
        if (lastCount is { } l) return l.Date.AddDays(intervalDays);
        if (classSize <= 0) return start.Date;
        return start.Date.AddDays((double)Math.Floor((decimal)indexInClass * intervalDays / classSize));
    }

    /// <summary>
    /// Chênh lệch vượt dung sai: |chênh lệch| / tồn sổ sách &gt; dung sai % (tồn sổ sách 0 mà có chênh lệch → vượt), hoặc giá trị chênh lệch &gt; mức tối đa (nếu đặt).
    /// </summary>
    public static bool OverTolerance(decimal systemQty, decimal actualQty, decimal unitCost, decimal tolPct, decimal tolValue)
    {
        var diff = actualQty - systemQty;
        if (diff == 0) return false;
        if (tolValue > 0 && Math.Abs(diff * unitCost) > tolValue) return true;
        if (systemQty == 0) return true;
        return Math.Abs(diff) * 100 / Math.Abs(systemQty) > tolPct;
    }
}
