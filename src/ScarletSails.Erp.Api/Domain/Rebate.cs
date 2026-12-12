using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Bậc chiết khấu: căn cứ đạt từ Threshold (doanh số VND hoặc số lượng) thì áp Value (% / tiền một đơn vị / tiền cố định — theo thoả thuận).</summary>
public sealed record RebateTier(decimal Threshold, decimal Value);

/// <param name="Basis">amount = doanh số; quantity = số lượng (chọn bậc theo căn cứ này).</param>
/// <param name="TierMethod">all = đạt bậc nào áp mức bậc đó cho toàn bộ căn cứ; step = luỹ tiến từng phần.</param>
/// <param name="ValueType">percent = % doanh số; per_unit = tiền / đơn vị; lump = tiền cố định khi đạt bậc.</param>
public sealed record RebateTerms(string Basis, string TierMethod, string ValueType, IReadOnlyList<RebateTier> Tiers);

/// <summary>Kết quả tính: căn cứ doanh số / số lượng, bậc đạt (ngưỡng; null = chưa đạt bậc nào), số chiết khấu chưa thuế (VND, làm tròn đồng).</summary>
public sealed record RebateResult(decimal BasisAmount, decimal BasisQty, decimal? TierThreshold, decimal Rebate, decimal? NextThreshold);

/// <summary>Dòng hoá đơn được chiết khấu (bảng kê): Weight = phần căn cứ để chia số chiết khấu (doanh số hoặc số lượng còn lại sau trả lại); Amount = giá trị
/// còn lại của dòng (trần chiết khấu).
/// JobId: vụ việc của dòng — chứng từ chiết khấu bên bán tách dòng theo mặt hàng × thuế suất × vụ việc (doanh thu theo vụ việc giảm đúng).</summary>
public sealed record RebateLine(long LineId, int ItemId, decimal? VatRate, decimal Amount, decimal Weight, int? JobId = null);

public sealed record RebateShare(long LineId, int ItemId, decimal? VatRate, decimal Rebate, decimal Vat, int? JobId = null);

/// <summary>
/// Chiết khấu thương mại theo doanh số (157). Bậc thang, cách áp bậc, loại mức do thoả thuận quy định — không có số mặc định nào trong phần tính.
/// Số chiết khấu chia cho các dòng hoá đơn của kỳ (bảng kê) theo tỷ lệ căn cứ (dư làm tròn dồn cho phần lẻ lớn nhất); thuế GTGT điều chỉnh của mỗi nhóm
/// mặt hàng × thuế suất = số chiết khấu của nhóm × thuế suất (như dòng chứng từ giảm giá), rồi chia lại cho các dòng của nhóm.
/// </summary>
public static class Rebate
{
    public static readonly string[] SettlePeriods = ["month", "quarter", "half", "year", "whole"];
    public static readonly string[] Bases = ["amount", "quantity"];
    public static readonly string[] TierMethods = ["all", "step"];
    public static readonly string[] ValueTypes = ["percent", "per_unit", "lump"];

    private static decimal Money(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);

    /// <summary>Kiểm điều khoản; trả bậc đã sắp xếp theo ngưỡng tăng dần.</summary>
    public static List<RebateTier> Validate(RebateTerms t)
    {
        if (!Bases.Contains(t.Basis)) throw new ErpException("Căn cứ tính phải là doanh số hoặc số lượng.");
        if (!TierMethods.Contains(t.TierMethod)) throw new ErpException("Cách áp bậc phải là toàn bộ căn cứ hoặc luỹ tiến từng phần.");
        if (!ValueTypes.Contains(t.ValueType)) throw new ErpException("Mức chiết khấu phải là %, tiền / đơn vị hoặc tiền cố định.");
        if (t.ValueType == "per_unit" && t.Basis != "quantity") throw new ErpException("Mức tiền / đơn vị chỉ dùng với căn cứ số lượng.");
        if (t.ValueType == "lump" && t.TierMethod != "all") throw new ErpException("Mức tiền cố định chỉ dùng với cách áp bậc cho toàn bộ căn cứ.");
        if (t.TierMethod == "step" && t.ValueType == "percent" && t.Basis != "amount")
            throw new ErpException("Luỹ tiến từng phần theo số lượng dùng mức tiền / đơn vị (phần doanh số của từng khoảng số lượng không xác định được).");
        if (t.Tiers.Count == 0) throw new ErpException("Thoả thuận phải có ít nhất một bậc.");
        if (t.Tiers.Count > 50) throw new ErpException("Tối đa 50 bậc.");
        var tiers = t.Tiers.OrderBy(x => x.Threshold).ToList();
        if (tiers.Select(x => x.Threshold).Distinct().Count() != tiers.Count) throw new ErpException("Ngưỡng các bậc không được trùng nhau.");
        foreach (var x in tiers)
        {
            if (x.Threshold < 0) throw new ErpException("Ngưỡng bậc không được âm.");
            if (x.Value < 0) throw new ErpException("Mức chiết khấu không được âm.");
            if (t.ValueType == "percent" && x.Value > 100) throw new ErpException("Tỷ lệ chiết khấu tối đa 100%.");
            if (t.Basis == "quantity" && decimal.Round(x.Threshold, 3) != x.Threshold) throw new ErpException("Ngưỡng số lượng tối đa 3 số lẻ.");
            if (t.Basis == "amount" && decimal.Round(x.Threshold, 0) != x.Threshold) throw new ErpException("Ngưỡng doanh số là số đồng (không số lẻ).");
        }
        return tiers;
    }

    /// <summary>Số chiết khấu theo căn cứ (doanh số VND và số lượng của kỳ, đã trừ trả lại nếu thoả thuận quy định).</summary>
    public static RebateResult Compute(RebateTerms terms, decimal basisAmount, decimal basisQty)
    {
        var tiers = Validate(terms);
        var b = terms.Basis == "amount" ? basisAmount : basisQty;
        var reached = tiers.LastOrDefault(x => x.Threshold <= b && b > 0);
        var next = tiers.FirstOrDefault(x => x.Threshold > b)?.Threshold;
        if (reached is null) return new RebateResult(basisAmount, basisQty, null, 0, next);
        decimal rebate;
        if (terms.TierMethod == "all")
            rebate = terms.ValueType switch
            {
                "percent" => basisAmount * reached.Value / 100,
                "per_unit" => basisQty * reached.Value,
                _ => reached.Value,
            };
        else
        {
            // Luỹ tiến: phần căn cứ trong [ngưỡng bậc i, ngưỡng bậc i+1) áp mức bậc i; phần dưới ngưỡng bậc đầu không có chiết khấu.
            rebate = 0;
            for (var i = 0; i < tiers.Count; i++)
            {
                var lo = tiers[i].Threshold;
                var hi = i + 1 < tiers.Count ? tiers[i + 1].Threshold : decimal.MaxValue;
                if (b <= lo) break;
                var part = Math.Min(b, hi) - lo;
                rebate += terms.ValueType == "percent" ? part * tiers[i].Value / 100 : part * tiers[i].Value;
            }
        }
        return new RebateResult(basisAmount, basisQty, reached.Threshold, Math.Max(0, Money(rebate)), next);
    }

    /// <summary>Chia tổng (số nguyên đồng) theo trọng số: phần lẻ dồn cho dòng có phần thập phân lớn nhất (tổng đúng bằng total).</summary>
    public static decimal[] Split(decimal total, IReadOnlyList<decimal> weights)
    {
        var res = new decimal[weights.Count];
        var sum = weights.Sum();
        if (weights.Count == 0 || sum <= 0 || total == 0) return res;
        var raw = weights.Select(w => total * w / sum).ToArray();
        for (var i = 0; i < raw.Length; i++) res[i] = Math.Truncate(raw[i]);
        var rest = total - res.Sum();
        var order = Enumerable.Range(0, raw.Length).OrderByDescending(i => Math.Abs(raw[i] - res[i])).ThenBy(i => i).ToList();
        var step = Math.Sign(rest);
        for (var k = 0; rest != 0 && k < order.Count; k++, rest -= step) res[order[k]] += step;
        return res;
    }

    /// <summary>
    /// Bảng kê: chia số chiết khấu cho các dòng theo Weight; thuế điều chỉnh mỗi nhóm (mặt hàng × thuế suất) = làm tròn(chiết khấu nhóm × thuế suất) chia
    /// lại theo chiết khấu từng dòng (bên bán nhóm thêm theo vụ việc — mỗi nhóm là một dòng chứng từ giảm giá). Dòng nào nhận chiết khấu lớn hơn giá trị của chính dòng đó → lỗi (không điều chỉnh vượt giá trị hoá đơn).
    /// <paramref name="byItem"/> = false (bên mua): nhóm theo thuế suất — khớp chứng từ giảm giá hàng mua lập mỗi thuế suất một khoản giảm.
    /// </summary>
    public static List<RebateShare> Distribute(decimal rebate, IReadOnlyList<RebateLine> lines, bool byItem = true)
    {
        var use = lines.Where(l => l.Weight > 0).ToList();
        if (rebate <= 0) return [];
        if (use.Count == 0) throw new ErpException("Không có dòng hoá đơn nào để chia số chiết khấu.");
        var parts = Split(rebate, use.Select(l => l.Weight).ToList());
        var shares = use.Select((l, i) => (Line: l, Rebate: parts[i])).ToList();
        var over = shares.FirstOrDefault(s => s.Rebate > s.Line.Amount);
        if (over.Line is not null)
            throw new ErpException("Số chiết khấu chia cho một dòng hoá đơn vượt giá trị của dòng đó — kiểm lại mức chiết khấu (không điều chỉnh vượt giá trị hoá đơn).");
        var res = new List<RebateShare>();
        foreach (var g in shares.GroupBy(s => (ItemId: byItem ? s.Line.ItemId : 0, s.Line.VatRate, JobId: byItem ? s.Line.JobId : null)))
        {
            var list = g.ToList();
            var groupRebate = list.Sum(s => s.Rebate);
            var groupVat = g.Key.VatRate is decimal r && r > 0 ? Money(groupRebate * r / 100) : 0;
            var vats = Split(groupVat, list.Select(s => s.Rebate).ToList());
            res.AddRange(list.Select((s, i) => new RebateShare(s.Line.LineId, s.Line.ItemId, s.Line.VatRate, s.Rebate, vats[i], s.Line.JobId)));
        }
        return res;
    }

    /// <summary>Các kỳ quyết toán trong thời hạn: theo lịch (tháng / quý / nửa năm / năm) cắt theo ngày hiệu lực, hoặc cả thời hạn.</summary>
    public static List<(DateTime From, DateTime To)> Periods(DateTime validFrom, DateTime validTo, string settle)
    {
        validFrom = validFrom.Date; validTo = validTo.Date;
        if (!SettlePeriods.Contains(settle)) throw new ErpException("Kỳ quyết toán phải là tháng, quý, nửa năm, năm hoặc cả thời hạn.");
        if (validTo < validFrom) throw new ErpException("Ngày hết hiệu lực phải sau ngày bắt đầu.");
        if (settle == "whole") return [(validFrom, validTo)];
        var months = settle switch { "month" => 1, "quarter" => 3, "half" => 6, _ => 12 };
        var res = new List<(DateTime, DateTime)>();
        var start = new DateTime(validFrom.Year, (validFrom.Month - 1) / months * months + 1, 1);
        for (var s = start; s <= validTo; s = s.AddMonths(months))
        {
            var e = s.AddMonths(months).AddDays(-1);
            res.Add((s < validFrom ? validFrom : s, e > validTo ? validTo : e));
            if (res.Count > 600) throw new ErpException("Thời hạn thoả thuận quá dài.");
        }
        return res;
    }
}
