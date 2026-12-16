namespace ScarletSails.Erp.Api.Domain;

/// <summary>Định mức NVL của một dòng thành phẩm trong lệnh: SL NVL cho 1 thành phẩm (gồm hao hụt) + hao cố định của lệnh (265).</summary>
public sealed record OrderNorm(int LineId, int MaterialId, decimal PerUnit, decimal Fixed = 0);

/// <summary>Vật tư được thay cho MaterialId trong lệnh (265): 1 MaterialId = Factor SubstituteId; Allowed = SL vật tư thay đã xuất trong thời gian cho phép.</summary>
public sealed record OrderSubstitute(int MaterialId, int SubstituteId, decimal Factor, int Priority, decimal Allowed);

/// <summary>Thành phẩm của lệnh: SL kế hoạch, SL đã hoàn thành.</summary>
public sealed record OrderLineQty(int LineId, int ItemId, decimal Planned, decimal Completed);

/// <summary>NVL của lệnh: định mức theo kế hoạch / theo SL đã hoàn thành, đã xuất (xuất − nhập lại), còn phải xuất, chênh lệch so với định mức đã hoàn thành.</summary>
/// <param name="Covered">SL vật tư này đã được vật tư khác thay, quy đổi về ĐVT của nó.</param>
/// <param name="Replacing">SL vật tư này đã xuất để thay vật tư khác (không tính vào định mức của chính nó).</param>
public sealed record OrderMaterial(int MaterialId, decimal NormPlanned, decimal NormCompleted, decimal Issued, decimal ToIssue, decimal OverNorm, decimal Covered = 0, decimal Replacing = 0);

/// <summary>
/// Lệnh sản xuất: định mức chụp lại lúc lập lệnh (SL định mức × (1 + hao hụt %)); NVL còn phải xuất = định mức theo kế hoạch − đã xuất (không âm);
/// chênh lệch định mức = đã xuất − định mức của SL đã hoàn thành (dương = vượt định mức, chỉ có nghĩa khi đã báo hoàn thành).
/// </summary>
public static class ProductionOrders
{
    /// <summary>
    /// Giá tạm tính nhập kho thành phẩm khi báo hoàn thành (242): <paramref name="mode"/> "standard" — giá thành định mức trước, không có thì giá thành thực tế
    /// gần nhất; "last" — ngược lại. Không có cả hai → null (người báo phải ghi giá).
    /// </summary>
    public static (decimal? Cost, string? Source) ProvisionalCost(string mode, decimal? standard, decimal? last, string lastLabel)
    {
        static decimal? Round(decimal? v) => v is decimal x && decimal.Round(x, 2, MidpointRounding.AwayFromZero) is > 0 and var r ? r : null;
        (decimal? Cost, string? Source) std = Round(standard) is decimal s ? (s, "giá thành định mức") : (null, null);
        (decimal? Cost, string? Source) act = Round(last) is decimal l ? (l, lastLabel) : (null, null);
        return mode == "last" ? (act.Cost is null ? std : act) : (std.Cost is null ? act : std);
    }

    public static decimal PerUnit(decimal bomQuantity, decimal lossRate) => decimal.Round(bomQuantity * (1 + lossRate / 100), 10, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Vật tư thay (265) đã xuất được quy về vật tư chính: phần vượt định mức riêng của vật tư thay bù cho vật tư chính còn thiếu theo thứ tự ưu tiên,
    /// còn dư thì tính hết vào vật tư chính đầu tiên (hiện là xuất vượt của vật tư chính).
    /// Trả (vật tư chính, vật tư thay) → SL vật tư thay đã dùng để thay.
    /// </summary>
    public static Dictionary<(int MaterialId, int SubstituteId), decimal> Replacements(IReadOnlyDictionary<int, decimal> planned, IReadOnlyDictionary<int, decimal> issued,
        IReadOnlyCollection<OrderSubstitute> substitutes)
    {
        var result = new Dictionary<(int, int), decimal>();
        var missing = planned.ToDictionary(p => p.Key, p => p.Value - issued.GetValueOrDefault(p.Key));
        foreach (var g in substitutes.OrderBy(s => s.Priority).ThenBy(s => s.MaterialId).GroupBy(s => s.SubstituteId))
        {
            var left = Math.Min(g.Max(s => s.Allowed), issued.GetValueOrDefault(g.Key) - planned.GetValueOrDefault(g.Key));
            if (left <= 0) continue;
            foreach (var s in g)
            {
                var use = Math.Min(left, Math.Max(0, missing.GetValueOrDefault(s.MaterialId)) * s.Factor);
                if (use <= 0) continue;
                result[(s.MaterialId, s.SubstituteId)] = use;
                missing[s.MaterialId] -= use / s.Factor;
                left -= use;
            }
            if (left > 0) { var first = (g.First().MaterialId, g.Key); result[first] = result.GetValueOrDefault(first) + left; }
        }
        return result;
    }

    /// <summary>Gợi ý xuất khi vật tư chính không đủ tồn: lấy hết tồn vật tư chính, phần thiếu thay theo thứ tự ưu tiên trong số còn tồn; vật tư thay làm tròn lên 3 số lẻ.</summary>
    public static (decimal Main, List<(int SubstituteId, decimal Quantity)> Substitutes) Suggest(decimal need, decimal onHand, IEnumerable<(int SubstituteId, decimal Factor, decimal OnHand)> substitutes)
    {
        var main = Math.Min(need, Math.Max(0, onHand));
        var rest = need - main;
        var subs = new List<(int, decimal)>();
        foreach (var s in substitutes)
        {
            if (rest <= 0) break;
            var q = Math.Min(Math.Ceiling(rest * s.Factor * 1000) / 1000, Math.Floor(Math.Max(0, s.OnHand) * 1000) / 1000);
            if (q <= 0) continue;
            subs.Add((s.SubstituteId, q));
            rest -= q / s.Factor;
        }
        return (main, subs);
    }

    public static List<OrderMaterial> Materials(IReadOnlyCollection<OrderLineQty> lines, IReadOnlyCollection<OrderNorm> norms,
        IReadOnlyDictionary<int, decimal> issued, IReadOnlyCollection<OrderSubstitute>? substitutes = null)
    {
        var byLine = lines.ToDictionary(l => l.LineId);
        decimal R(decimal v) => decimal.Round(v, 3, MidpointRounding.AwayFromZero);
        var ids = norms.Select(n => n.MaterialId).Concat(issued.Keys).Distinct().ToList();
        var planned = norms.Where(n => byLine.ContainsKey(n.LineId)).GroupBy(n => n.MaterialId).ToDictionary(g => g.Key, g => R(g.Sum(n => n.PerUnit * byLine[n.LineId].Planned + n.Fixed)));
        var swaps = substitutes is { Count: > 0 } ? Replacements(planned, issued, substitutes) : [];
        var factor = (substitutes ?? []).GroupBy(s => (s.MaterialId, s.SubstituteId)).ToDictionary(g => g.Key, g => g.First().Factor);
        return ids.Select(id =>
        {
            var mine = norms.Where(n => n.MaterialId == id && byLine.ContainsKey(n.LineId)).ToList();
            var plan = planned.GetValueOrDefault(id);
            // Hao cố định phát sinh lúc bắt đầu làm: có sản phẩm hoàn thành là tính đủ.
            var done = R(mine.Sum(n => n.PerUnit * byLine[n.LineId].Completed + (byLine[n.LineId].Completed > 0 ? n.Fixed : 0)));
            var got = issued.GetValueOrDefault(id);
            var covered = R(swaps.Where(s => s.Key.MaterialId == id).Sum(s => s.Value / factor[s.Key]));
            var replacing = R(swaps.Where(s => s.Key.SubstituteId == id).Sum(s => s.Value));
            var net = got + covered - replacing;
            return new OrderMaterial(id, plan, done, got, Math.Max(0, plan - net), net - done, covered, replacing);
        }).ToList();
    }

    /// <summary>% hoàn thành của lệnh = tổng SL hoàn thành / tổng SL kế hoạch (mỗi dòng tối đa 100%).</summary>
    public static decimal Percent(IEnumerable<OrderLineQty> lines)
    {
        var l = lines.ToList();
        var plan = l.Sum(x => x.Planned);
        return plan <= 0 ? 0 : decimal.Round(l.Sum(x => Math.Min(x.Completed, x.Planned)) * 100 / plan, 1);
    }

    /// <summary>Số lệnh tự cấp: LSX + năm tháng (yyMM) + "-" + số thứ tự 3 chữ số.</summary>
    public static string NextCode(DateTime date, IEnumerable<string> existing)
    {
        var prefix = $"LSX{date:yyMM}-";
        var max = existing.Where(c => c.StartsWith(prefix, StringComparison.Ordinal))
            .Select(c => int.TryParse(c[prefix.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return prefix + (max + 1).ToString("D3");
    }
}
