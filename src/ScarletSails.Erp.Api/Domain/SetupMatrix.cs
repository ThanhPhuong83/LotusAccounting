namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng ma trận chuẩn bị (301): đổi từ nhóm <paramref name="From"/> (null = bất kỳ) sang <paramref name="To"/> ở trung tâm <paramref name="Center"/> (null = mọi trung tâm).</summary>
public sealed record SetupRule(int? Center, int? From, int To, decimal Hours);

/// <summary>
/// Thời gian chuẩn bị phụ thuộc thứ tự (301): giờ chuẩn bị khi máy đổi từ nhóm chuẩn bị này sang nhóm khác (khuôn, màu, cỡ).
/// Tìm dòng khớp theo thứ tự: trung tâm này, đúng cặp → trung tâm này, từ bất kỳ → mọi trung tâm, đúng cặp → mọi trung tâm, từ bất kỳ.
/// Cùng nhóm chỉ theo dòng riêng của nhóm đó (trung tâm này rồi mọi trung tâm), không có thì 0 giờ — dòng "từ bất kỳ" chỉ áp khi đổi nhóm hoặc chưa biết máy đang ở nhóm nào.
/// Không có dòng nào: khác nhóm hoặc chưa biết = null (dùng giờ chuẩn bị của quy trình).
/// </summary>
public sealed class SetupMatrix
{
    private readonly Dictionary<(int Center, int From, int To), decimal> rules = [];
    private readonly HashSet<int> sequenced;

    /// <param name="sequenced">Trung tâm tự gom việc cùng nhóm chuẩn bị trong ngày (302).</param>
    public SetupMatrix(IEnumerable<SetupRule> rows, IEnumerable<int>? sequenced = null)
    {
        foreach (var r in rows) rules[(r.Center ?? 0, r.From ?? 0, r.To)] = r.Hours;
        this.sequenced = [.. sequenced ?? []];
    }

    public int Count => rules.Count;

    /// <summary>Có trung tâm nào tự gom theo nhóm chuẩn bị.</summary>
    public bool AnySequenced => sequenced.Count > 0;

    /// <summary>Trung tâm tự gom việc cùng nhóm chuẩn bị (302).</summary>
    public bool Sequenced(int center) => sequenced.Contains(center);

    /// <param name="from">Nhóm của việc chạy liền trước trên máy; null = chưa biết (máy chưa có việc trong khoảng xếp, hoặc việc trước không gắn nhóm).</param>
    /// <returns>Giờ chuẩn bị; null = dùng giờ chuẩn bị của quy trình.</returns>
    public decimal? Hours(int center, int? from, int to)
    {
        if (from is int f)
        {
            if (rules.TryGetValue((center, f, to), out var a)) return a;
            // Cùng nhóm: chỉ dòng riêng của nhóm (vệ sinh nhẹ...), dòng "từ bất kỳ" là đổi nhóm nên không áp.
            if (f == to) return rules.TryGetValue((0, f, to), out var same) ? same : 0;
            if (rules.TryGetValue((center, 0, to), out var b)) return b;
            if (rules.TryGetValue((0, f, to), out var c)) return c;
            if (rules.TryGetValue((0, 0, to), out var d)) return d;
            return null;
        }
        if (rules.TryGetValue((center, 0, to), out var e)) return e;
        if (rules.TryGetValue((0, 0, to), out var g)) return g;
        return null;
    }
}
