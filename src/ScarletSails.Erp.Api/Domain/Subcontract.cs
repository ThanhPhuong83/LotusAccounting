namespace ScarletSails.Erp.Api.Domain;

/// <summary>NVL của lệnh gia công tại bên gia công: đã giao, đã nhận lại, đã tiêu hao (lần nhận thành phẩm), đã quyết toán.</summary>
public sealed record SubcontractBalance(int MaterialId, decimal Sent, decimal Returned, decimal Consumed, decimal Settled = 0)
{
    /// <summary>Còn ở bên gia công của lệnh.</summary>
    public decimal Remaining => Sent - Returned - Consumed - Settled;
}

/// <summary>Dòng thành phẩm của lệnh: SL đặt, SL đã nhận, định mức NVL / 1 thành phẩm.</summary>
public sealed record SubcontractLineQty(int LineId, decimal Ordered, decimal Received, IReadOnlyList<(int MaterialId, decimal PerUnit)> Norms);

/// <summary>Một phần xử lý NVL còn lại khi quyết toán lệnh.</summary>
public sealed record SubcontractSettleLine(int MaterialId, string Treatment, decimal Quantity);

/// <summary>Quy tắc gia công ngoài (161).</summary>
public static class SubcontractRules
{
    public static readonly string[] Treatments = ["return", "claim", "cost"];

    public static string TreatmentName(string t) => t switch
    {
        "return" => "nhận lại kho",
        "claim" => "bắt bồi thường",
        "cost" => "tính vào giá thành",
        _ => t,
    };

    public static string Number(DateTime date, int last) => $"GC{date:yyMM}-{last + 1:0000}";

    /// <summary>NVL tiêu hao theo định mức cho <paramref name="quantity"/> thành phẩm, làm tròn 3 số lẻ.</summary>
    public static decimal Consumption(decimal perUnit, decimal quantity) => decimal.Round(perUnit * quantity, 3, MidpointRounding.AwayFromZero);

    /// <summary>
    /// NVL còn phải giao cho bên gia công: định mức × SL thành phẩm chưa nhận − phần còn ở bên gia công của lệnh (không âm), theo từng NVL.
    /// </summary>
    public static Dictionary<int, decimal> ToSend(IEnumerable<SubcontractLineQty> lines, IReadOnlyDictionary<int, decimal> atSubcontractor)
    {
        var need = new Dictionary<int, decimal>();
        foreach (var l in lines)
        {
            var open = Math.Max(0, l.Ordered - l.Received);
            foreach (var (m, per) in l.Norms) need[m] = need.GetValueOrDefault(m) + per * open;
        }
        return need.ToDictionary(x => x.Key, x => Math.Max(0, decimal.Round(x.Value, 3, MidpointRounding.AwayFromZero) - atSubcontractor.GetValueOrDefault(x.Key)));
    }

    /// <summary>
    /// Giá trị từng dòng thành phẩm của lần nhận = NVL tiêu hao + phí gia công + phần chi phí khác (chia theo NVL + phí; đều 0 thì chia đều).
    /// </summary>
    public static decimal[] ProductValues(IReadOnlyList<(decimal Materials, decimal Fee)> lines, decimal extra)
    {
        var share = extra == 0 ? new decimal[lines.Count] : Assembly.Allocate(extra, lines.Select(l => l.Materials + l.Fee).ToList());
        return lines.Select((l, k) => l.Materials + l.Fee + share[k]).ToArray();
    }

    /// <summary>
    /// Kiểm phương án quyết toán: mỗi NVL còn ở bên gia công (> 0) phải được xử lý hết, đúng bằng số còn lại; không xử lý NVL không còn;
    /// cách xử lý hợp lệ, số lượng dương tối đa 3 số lẻ. Trả lỗi đầu tiên hoặc null.
    /// </summary>
    public static string? SettlementProblem(IReadOnlyCollection<SubcontractBalance> balances, IReadOnlyList<SubcontractSettleLine> lines,
        Func<int, string> code)
    {
        for (var k = 0; k < lines.Count; k++)
        {
            var l = lines[k];
            if (!Treatments.Contains(l.Treatment)) return $"Dòng {k + 1}: cách xử lý phải là nhận lại kho, bắt bồi thường hoặc tính vào giá thành.";
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity) return $"Dòng {k + 1}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.";
        }
        var remaining = balances.Where(b => b.Remaining != 0).ToDictionary(b => b.MaterialId, b => b.Remaining);
        if (remaining.FirstOrDefault(r => r.Value < 0) is { Key: > 0 } neg)
            return $"{code(neg.Key)}: tiêu hao / nhận lại nhiều hơn đã giao {-neg.Value:0.###} — kiểm tra lại các lần nhận thành phẩm, nhận lại NVL.";
        foreach (var g in lines.GroupBy(l => l.MaterialId))
        {
            if (!remaining.TryGetValue(g.Key, out var left))
                return $"{code(g.Key)}: không còn ở bên gia công của lệnh — bỏ dòng xử lý.";
            var sum = g.Sum(l => l.Quantity);
            if (sum != left) return $"{code(g.Key)}: còn ở bên gia công {left:0.###}, phương án xử lý {sum:0.###} — phải xử lý đúng bằng số còn lại.";
        }
        foreach (var miss in remaining.Keys.Where(m => lines.All(l => l.MaterialId != m)))
            return $"{code(miss)}: còn ở bên gia công {remaining[miss]:0.###} chưa có phương án xử lý.";
        return null;
    }
}
