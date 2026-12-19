namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Chương trình khuyến mại (C6) áp vào hoá đơn bán: chương trình hợp lệ (ngày, nhóm khách) → dòng hàng trong phạm vi (mặt hàng / nhóm hàng / mọi hàng,
/// không tính dòng giá 0) đủ số lượng / tiền hàng tối thiểu thì được ưu đãi. Chiết khấu % và giảm tiền không cộng dồn trên cùng dòng: chương trình
/// lợi hơn cho khách được áp trước (bằng nhau: phạm vi hẹp hơn trước — chương trình rộng còn áp cho dòng khác), dòng đã được giảm không xét chương trình giảm khác. Tặng hàng cộng dồn được (mua đủ PerQty tặng GiftQty; PerQty
/// trống = tặng một lần khi đủ điều kiện).
/// Ngân sách (312): chương trình có ngân sách tiền giảm / số hàng tặng còn lại (BudgetLeft / GiftLeft) — lần áp vượt phần còn lại thì không áp chương trình đó
/// (ghi vào Stopped), dòng hàng chuyển cho chương trình khác. Mặt hàng không được khuyến mại (NoPromotion) không xét, không tính vào điều kiện.
/// </summary>
public static class PromotionRules
{
    public sealed record Promo(int Id, string Code, string Name, string Kind, int? ItemId, int? ItemGroupId, decimal MinQty, decimal MinAmount,
        decimal? DiscountRate, decimal? DiscountAmount, int? GiftItemId, decimal? GiftQty, decimal? PerQty, decimal? BudgetLeft = null, decimal? GiftLeft = null);

    public sealed record Line(int Index, int ItemId, int? ItemGroupId, decimal Quantity, decimal UnitPrice, bool NoPromotion = false)
    {
        public decimal Amount => Money(Quantity * UnitPrice);
    }

    public sealed record LineDiscount(int Index, int PromotionId, decimal? Rate, decimal? Amount);
    public sealed record Gift(int PromotionId, int ItemId, decimal Quantity);
    public sealed record Applied(int PromotionId, string Code, string Name, string Kind, decimal Value, decimal GiftQty);
    public sealed record Result(List<LineDiscount> Discounts, List<Gift> Gifts, List<Applied> Applied, List<Applied> Stopped);

    private static decimal Money(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);

    public static bool InScope(Promo p, Line l) => p.ItemId is int i ? l.ItemId == i : p.ItemGroupId is not int g || l.ItemGroupId == g;

    /// <summary>Lỗi khai báo chương trình (null = hợp lệ).</summary>
    public static string? Problem(string kind, decimal? rate, decimal? amount, int? giftItem, decimal? giftQty, decimal? perQty, int? itemId, int? groupId)
    {
        if (itemId is not null && groupId is not null) return "Chọn một mặt hàng hoặc một nhóm hàng (không cả hai).";
        return kind switch
        {
            "percent" when rate is not (> 0 and <= 100) => "Chiết khấu % phải lớn hơn 0 và không quá 100.",
            "amount" when amount is not > 0 => "Số tiền giảm phải lớn hơn 0.",
            "amount" when decimal.Round(amount!.Value, 0) != amount => "Số tiền giảm (VND) không có số lẻ.",
            "gift" when giftItem is null => "Chọn hàng tặng.",
            "gift" when giftQty is not > 0 => "Số lượng tặng phải lớn hơn 0.",
            "gift" when perQty is < 0 => "Số lượng mua để được tặng không được âm.",
            "percent" or "amount" or "gift" => null,
            _ => "Loại ưu đãi phải là chiết khấu %, giảm tiền hoặc tặng hàng.",
        };
    }

    /// <summary>Chênh làm tròn cho phép khi so ngân sách tiền: mỗi dòng 1 đồng, ngoại tệ 0,01 đơn vị nguyên tệ quy đổi (không dưới 1 đồng).</summary>
    public static decimal BudgetTolerance(int lines, decimal rate) => lines * Math.Max(1m, Math.Round(rate * 0.01m, 0, MidpointRounding.AwayFromZero));

    /// <summary>Phần vượt ngân sách do lần lưu này: null khi không có ngân sách, không vượt, hoặc lần lưu không làm tăng số đã dùng.</summary>
    public static decimal? OverBudget(decimal? budget, decimal before, decimal after, decimal tolerance)
        => budget is decimal b && after > b + tolerance && after > before ? after - b : null;

    private static decimal Benefit(Promo p, List<Line> elig)
        => p.Kind == "percent" ? elig.Sum(l => Money(l.Amount * p.DiscountRate!.Value / 100)) : Math.Min(p.DiscountAmount ?? 0, elig.Sum(l => l.Amount));

    private static bool Meets(Promo p, List<Line> elig) => elig.Count > 0 && elig.Sum(l => l.Quantity) >= p.MinQty && elig.Sum(l => l.Amount) >= p.MinAmount;

    public static Result Apply(IEnumerable<Promo> promos, IReadOnlyList<Line> lines)
    {
        var buy = lines.Where(l => l.UnitPrice > 0 && l.Quantity > 0 && !l.NoPromotion).ToList();
        var all = promos.ToList();
        var discounts = new List<LineDiscount>();
        var gifts = new List<Gift>();
        var applied = new List<Applied>();
        var stopped = new List<Applied>();
        var taken = new HashSet<int>();
        // Chiết khấu / giảm tiền: chương trình lợi nhất trước, mỗi dòng một chương trình.
        foreach (var p in all.Where(p => p.Kind is "percent" or "amount")
                     .Select(p => (P: p, Elig: buy.Where(l => InScope(p, l)).ToList()))
                     .Where(x => Meets(x.P, x.Elig))
                     .OrderByDescending(x => Benefit(x.P, x.Elig)).ThenBy(x => x.Elig.Count).ThenBy(x => x.P.Code, StringComparer.Ordinal).Select(x => x.P).ToList())
        {
            var elig = buy.Where(l => InScope(p, l) && !taken.Contains(l.Index)).ToList();
            if (!Meets(p, elig)) continue;
            var value = Benefit(p, elig);
            if (value <= 0) continue;
            if (p.BudgetLeft is decimal left0 && value > left0) { stopped.Add(new(p.Id, p.Code, p.Name, p.Kind, value, 0)); continue; }
            if (p.Kind == "percent")
                foreach (var l in elig) discounts.Add(new(l.Index, p.Id, p.DiscountRate, null));
            else
            {
                // Giảm tiền chia cho các dòng theo tiền hàng (dòng cuối nhận phần làm tròn).
                var total = elig.Sum(l => l.Amount);
                decimal left = value;
                for (var k = 0; k < elig.Count; k++)
                {
                    var part = k == elig.Count - 1 ? left : Math.Min(left, Money(value * elig[k].Amount / total));
                    left -= part;
                    discounts.Add(new(elig[k].Index, p.Id, null, part));
                }
            }
            foreach (var l in elig) taken.Add(l.Index);
            applied.Add(new(p.Id, p.Code, p.Name, p.Kind, value, 0));
        }
        // Tặng hàng: cộng dồn với chiết khấu.
        foreach (var p in all.Where(p => p.Kind == "gift" && p.GiftItemId is not null && p.GiftQty > 0).OrderBy(p => p.Code, StringComparer.Ordinal))
        {
            var elig = buy.Where(l => InScope(p, l)).ToList();
            if (!Meets(p, elig)) continue;
            var times = p.PerQty is > 0 ? decimal.Floor(elig.Sum(l => l.Quantity) / p.PerQty.Value) : 1;
            if (times <= 0) continue;
            var qty = times * p.GiftQty!.Value;
            if (p.GiftLeft is decimal gl && qty > gl) { stopped.Add(new(p.Id, p.Code, p.Name, p.Kind, 0, qty)); continue; }
            gifts.Add(new(p.Id, p.GiftItemId!.Value, qty));
            applied.Add(new(p.Id, p.Code, p.Name, p.Kind, 0, qty));
        }
        return new(discounts, gifts, applied, stopped);
    }
}
