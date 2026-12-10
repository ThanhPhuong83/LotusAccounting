using System.Globalization;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Loại trừ giao dịch nội bộ khi tổng hợp báo cáo nhiều đơn vị (bản giản lược):
/// B01 — công nợ phải thu của đơn vị X với Y đối ứng công nợ phải trả của Y với X, loại trừ phần khớp;
/// B02 — doanh thu X bán cho Y đối ứng chi phí Y mua của X (theo TK ghi Nợ ở hoá đơn mua: giá vốn / bán hàng / quản lý / tài chính / khác),
/// lợi nhuận không đổi; phần Y ghi vào tài sản cố định: bỏ doanh thu + giá vốn của X (lãi nội bộ trong tài sản).
/// Lãi nội bộ chưa thực hiện (<see cref="UnrealizedInventory"/>): hàng Y mua của X còn tồn × tỷ lệ lãi gộp X bán cho Y — B01 giảm hàng tồn kho / LNST,
/// B02 tăng giá vốn phần tăng trong kỳ. Đầu tư – vốn góp (<see cref="EliminateInvestments"/>): TK 221 của công ty mẹ với Y ↔ vốn góp (4111) của Y.
/// B03: dòng tiền giữa các đơn vị trong nhóm (tính như B03 trên các bút toán tiền có đối tượng là đơn vị trong nhóm) trừ ra.
/// Giản lược: chưa tính thuế TNDN hoãn lại, khấu hao trên phần lãi nội bộ của tài sản, lợi ích cổ đông không kiểm soát, lợi thế thương mại.
/// </summary>
public static partial class Consolidation
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Vnd(decimal v) => v.ToString("#,0", Vi);
    public static string Fmt(decimal v) => Vnd(v);

    /// <summary>Công thức chỉ tiêu tổng ([mã] ± [mã]) — loại trừ không ghi vào, tính lại từ chỉ tiêu con.</summary>
    public static bool IsSum(string? formula) => formula is not null && PureSum().IsMatch(formula);

    /// <summary>Số dư của đơn vị Company với đơn vị Counterpart trên TK (3 ký tự đầu): dư Nợ / dư Có.</summary>
    public sealed record Balance(string Company, string Counterpart, string Account, decimal Debit, decimal Credit);

    /// <summary>Mua bán trong kỳ: người bán, người mua, giá trị chưa thuế (theo sổ người bán / người mua).</summary>
    public sealed record Trade(string Seller, string Buyer, decimal Amount);

    /// <summary>Hàng / dịch vụ người mua đã mua của người bán, theo TK ghi Nợ (3 ký tự đầu).</summary>
    public sealed record PurchaseMix(string Buyer, string Seller, string Account, decimal Amount);

    public sealed record Elim(string Kind, string From, string To, string Line, decimal Amount);

    public sealed record Result(Dictionary<string, decimal> Deltas, List<Elim> Rows, List<string> Notes);

    /// <summary>Dòng B01 chứa số dư: Nợ → tài sản, Có → nợ phải trả.</summary>
    public static string? AssetLine(string acc) => acc switch { "131" => "131", "331" => "132", "136" or "138" or "336" or "338" => "136", _ => null };

    public static string? LiabilityLine(string acc) => acc switch { "331" => "311", "131" => "312", "136" or "138" or "336" or "338" => "319", _ => null };

    /// <summary>Dòng chi phí B02 theo TK người mua ghi Nợ; null = ghi vào tài sản dài hạn (không loại trừ).</summary>
    public static string? CostLine(string acc) => acc switch
    {
        "632" or "621" or "622" or "623" or "627" or "154" or "151" or "152" or "153" or "155" or "156" or "157" or "158" => "11",
        "641" => "25",
        "642" => "26",
        "635" => "22",
        "811" => "32",
        "242" => "26",
        _ => null,
    };

    public static Result EliminateBalances(IEnumerable<Balance> rows)
    {
        var list = rows.ToList();
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        var notes = new List<string>();
        void Add(string line, decimal amount) => deltas[line] = deltas.GetValueOrDefault(line) - amount;
        var pairs = list.Select(r => (r.Company, r.Counterpart)).Distinct().ToList();
        foreach (var (x, y) in pairs.OrderBy(p => p.Company).ThenBy(p => p.Counterpart))
        {
            // Tài sản của X với Y (dư Nợ) đối ứng nợ phải trả của Y với X (dư Có).
            var assets = list.Where(r => r.Company == x && r.Counterpart == y && r.Debit > 0 && AssetLine(r.Account) is not null).ToList();
            var liabs = list.Where(r => r.Company == y && r.Counterpart == x && r.Credit > 0 && LiabilityLine(r.Account) is not null).ToList();
            decimal a = assets.Sum(r => r.Debit), l = liabs.Sum(r => r.Credit);
            if (a == 0 && l == 0) continue;
            var matched = Math.Min(a, l);
            if (a != l)
                notes.Add($"{x} ghi phải thu {y} {Vnd(a)} nhưng {y} ghi phải trả {x} {Vnd(l)} — chênh {Vnd(Math.Abs(a - l))}, chỉ loại trừ {Vnd(matched)}; cần đối chiếu.");
            if (matched == 0) continue;
            var left = matched;
            foreach (var r in assets)
            {
                var take = Math.Min(left, r.Debit);
                if (take <= 0) break;
                Add(AssetLine(r.Account)!, take);
                elims.Add(new("balance", x, y, AssetLine(r.Account)!, take));
                left -= take;
            }
            left = matched;
            foreach (var r in liabs)
            {
                var take = Math.Min(left, r.Credit);
                if (take <= 0) break;
                Add(LiabilityLine(r.Account)!, take);
                elims.Add(new("balance", y, x, LiabilityLine(r.Account)!, take));
                left -= take;
            }
        }
        return new(deltas, elims, notes);
    }

    /// <summary>TK người mua ghi Nợ là tài sản cố định / XDCB (lãi nội bộ trong tài sản).</summary>
    public static bool FixedAssetAccount(string acc) => acc is "211" or "213" or "217" or "241";

    /// <param name="margin">Tỷ lệ lãi gộp (0–1) người bán bán cho người mua — có thì phần người mua ghi vào TSCĐ cũng loại trừ (doanh thu + giá vốn người bán).</param>
    public static Result EliminateTrades(IEnumerable<Trade> sales, IEnumerable<Trade> purchases, IEnumerable<PurchaseMix> mix,
        Func<string, string, decimal?>? margin = null)
    {
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        var notes = new List<string>();
        var s = sales.GroupBy(t => (t.Seller, t.Buyer)).ToDictionary(g => g.Key, g => g.Sum(t => t.Amount));
        var p = purchases.GroupBy(t => (t.Seller, t.Buyer)).ToDictionary(g => g.Key, g => g.Sum(t => t.Amount));
        var m = mix.ToList();
        foreach (var key in s.Keys.Union(p.Keys).OrderBy(k => k.Seller).ThenBy(k => k.Buyer))
        {
            decimal sold = s.GetValueOrDefault(key), bought = p.GetValueOrDefault(key);
            if (sold != bought)
                notes.Add($"{key.Seller} ghi bán cho {key.Buyer} {Vnd(sold)} nhưng {key.Buyer} ghi mua của {key.Seller} {Vnd(bought)} — chênh {Vnd(Math.Abs(sold - bought))}; cần đối chiếu.");
            var matched = Math.Min(sold, bought);
            if (matched <= 0) continue;
            var parts = m.Where(x => x.Buyer == key.Buyer && x.Seller == key.Seller).GroupBy(x => CostLine(x.Account)).Select(g => (Line: g.Key, Amount: g.Sum(x => x.Amount))).ToList();
            var total = parts.Sum(x => x.Amount);
            if (total <= 0) continue;
            decimal revenue = 0;
            foreach (var (line, amount) in parts.Where(x => x.Line is not null).OrderBy(x => x.Line))
            {
                var take = decimal.Round(matched * amount / total, 0, MidpointRounding.AwayFromZero);
                if (take <= 0) continue;
                deltas[line!] = deltas.GetValueOrDefault(line!) - take;
                elims.Add(new("trade-cost", key.Buyer, key.Seller, line!, take));
                revenue += take;
            }
            var capital = decimal.Round(matched * parts.Where(x => x.Line is null).Sum(x => x.Amount) / total, 0, MidpointRounding.AwayFromZero);
            var fixedPart = decimal.Round(matched * m.Where(x => x.Buyer == key.Buyer && x.Seller == key.Seller && FixedAssetAccount(x.Account)).Sum(x => x.Amount) / total,
                0, MidpointRounding.AwayFromZero);
            if (fixedPart > 0 && margin?.Invoke(key.Seller, key.Buyer) is decimal mg)
            {
                // Bán TSCĐ / hàng cho đơn vị trong nhóm ghi vào TSCĐ: bỏ doanh thu và giá vốn bên bán; lãi nội bộ (fixedPart × tỷ lệ lãi) giảm nguyên giá ở B01.
                var cost = fixedPart - decimal.Round(fixedPart * mg, 0, MidpointRounding.AwayFromZero);
                deltas["11"] = deltas.GetValueOrDefault("11") - cost;
                elims.Add(new("trade-asset-cost", key.Seller, key.Buyer, "11", cost));
                revenue += fixedPart;
                capital -= fixedPart;
            }
            if (capital > 0)
                notes.Add($"{key.Buyer} mua của {key.Seller} {Vnd(capital)} ghi vào tài sản (không phải chi phí) — phần này chưa loại trừ.");
            if (revenue > 0)
            {
                deltas["01"] = deltas.GetValueOrDefault("01") - revenue;
                elims.Add(new("trade-revenue", key.Seller, key.Buyer, "01", revenue));
            }
        }
        return new(deltas, elims, notes);
    }

    /// <summary>Hàng người mua (Buyer) đã mua của người bán (Seller) theo mặt hàng (khoá = mã hàng): số lượng / giá trị mua (trừ trả lại) đến ngày, tồn cuối ngày.</summary>
    public sealed record IntraStock(string Seller, string Buyer, string ItemKey, decimal BoughtQty, decimal BoughtValue, decimal OnHandQty);

    /// <summary>Doanh thu / giá vốn người bán bán cho người mua đến ngày; ItemKey null = cả cặp (dùng khi không ghép được mặt hàng).</summary>
    public sealed record IntraMargin(string Seller, string Buyer, string? ItemKey, decimal Revenue, decimal Cost);

    /// <summary>Tỷ lệ lãi gộp (0–1) theo doanh thu − giá vốn; null khi không có doanh thu.</summary>
    public static decimal? MarginOf(decimal revenue, decimal cost) => revenue > 0 ? (revenue - cost) / revenue : null;

    /// <summary>
    /// Lãi nội bộ chưa thực hiện trong hàng tồn kho theo từng cặp (người bán, người mua): mỗi mặt hàng, phần còn tồn coi như hàng mua của người bán
    /// trước (tối đa số đã mua), trị giá theo đơn giá mua bình quân, × tỷ lệ lãi gộp của người bán với mặt hàng đó (không có: cả cặp). Chỉ lãi (tỷ lệ &gt; 0).
    /// Trả (người bán, người mua, trị giá tồn từ nội bộ, lãi chưa thực hiện).
    /// </summary>
    public static List<(string Seller, string Buyer, decimal Stock, decimal Profit)> UnrealizedInventory(IEnumerable<IntraStock> stocks, IEnumerable<IntraMargin> margins)
    {
        var mg = margins.ToList();
        decimal? Rate(string s, string b, string? item)
        {
            var exact = mg.Where(x => x.Seller == s && x.Buyer == b && x.ItemKey == item && item is not null).ToList();
            var pick = exact.Count > 0 ? exact : mg.Where(x => x.Seller == s && x.Buyer == b).ToList();
            return MarginOf(pick.Sum(x => x.Revenue), pick.Sum(x => x.Cost));
        }
        return stocks.Where(x => x.BoughtQty > 0 && x.OnHandQty > 0 && x.BoughtValue > 0)
            .Select(x =>
            {
                var qty = Math.Min(x.OnHandQty, x.BoughtQty);
                var value = decimal.Round(x.BoughtValue * qty / x.BoughtQty, 0, MidpointRounding.AwayFromZero);
                var rate = Rate(x.Seller, x.Buyer, x.ItemKey) ?? 0;
                return (x.Seller, x.Buyer, Value: value, Profit: rate > 0 ? decimal.Round(value * rate, 0, MidpointRounding.AwayFromZero) : 0m);
            })
            .GroupBy(x => (x.Seller, x.Buyer)).OrderBy(g => g.Key.Seller).ThenBy(g => g.Key.Buyer)
            .Select(g => (g.Key.Seller, g.Key.Buyer, g.Sum(x => x.Value), g.Sum(x => x.Profit))).Where(x => x.Item3 > 0).ToList();
    }

    /// <summary>Hàng người mua ghi vào TSCĐ / XDCB khi mua của người bán trong nhóm (theo mã hàng; trả lại âm).</summary>
    public sealed record AssetBuy(string Seller, string Buyer, string ItemKey, decimal Amount);

    /// <summary>Lãi nội bộ trong tài sản theo cặp: giá trị × tỷ lệ lãi gộp người bán với mặt hàng (không có: cả cặp); chỉ lãi. Trả (bán, mua, giá trị, lãi).</summary>
    public static List<(string Seller, string Buyer, decimal Amount, decimal Profit)> UnrealizedAssets(IEnumerable<AssetBuy> buys, IEnumerable<IntraMargin> margins)
    {
        var mg = margins.ToList();
        decimal Rate(string s, string b, string item)
        {
            var exact = mg.Where(x => x.Seller == s && x.Buyer == b && x.ItemKey == item).ToList();
            var pick = exact.Count > 0 ? exact : mg.Where(x => x.Seller == s && x.Buyer == b).ToList();
            return Math.Max(0, MarginOf(pick.Sum(x => x.Revenue), pick.Sum(x => x.Cost)) ?? 0);
        }
        return buys.GroupBy(x => (x.Seller, x.Buyer)).OrderBy(g => g.Key.Seller).ThenBy(g => g.Key.Buyer)
            .Select(g => (g.Key.Seller, g.Key.Buyer, g.Sum(x => x.Amount),
                g.Sum(x => x.Amount > 0 ? decimal.Round(x.Amount * Rate(x.Seller, x.Buyer, x.ItemKey), 0, MidpointRounding.AwayFromZero) : 0)))
            .Where(x => x.Item3 > 0).ToList();
    }

    /// <summary>Khoản đầu tư (TK 221) của Investor vào Investee và vốn góp (4111) của Investee ghi theo Investor (null = không theo dõi theo đối tượng).</summary>
    public sealed record Investment(string Investor, string Investee, decimal Amount, decimal? CapitalFromInvestor, decimal CapitalTotal);

    /// <summary>
    /// Loại trừ khoản đầu tư vào đơn vị trong nhóm với vốn góp tương ứng: B01 251 (đầu tư vào công ty con) và 411 (vốn góp) cùng giảm phần khớp
    /// (vốn góp ghi theo nhà đầu tư; không theo dõi theo đối tượng thì tối đa tổng vốn góp). Chênh lệch (lợi thế thương mại / lợi ích cổ đông không kiểm soát) ghi chú.
    /// </summary>
    public static Result EliminateInvestments(IEnumerable<Investment> rows)
    {
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        var notes = new List<string>();
        foreach (var r in rows.Where(r => r.Amount > 0).OrderBy(r => r.Investor).ThenBy(r => r.Investee))
        {
            var capital = r.CapitalFromInvestor ?? r.CapitalTotal;
            var matched = Math.Min(r.Amount, Math.Max(0, capital));
            if (r.CapitalFromInvestor is null)
                notes.Add($"{r.Investee}: vốn góp (4111) chưa theo dõi theo đối tượng — coi khoản đầu tư của {r.Investor} tương ứng vốn góp (tối đa {Vnd(r.CapitalTotal)}).");
            if (r.Amount != matched)
                notes.Add($"{r.Investor} đầu tư vào {r.Investee} {Vnd(r.Amount)}, vốn góp tương ứng {Vnd(Math.Max(0, capital))} — chênh {Vnd(r.Amount - matched)} "
                          + "(lợi thế thương mại / chênh lệch đánh giá) chưa xử lý.");
            if (matched <= 0) continue;
            deltas["251"] = deltas.GetValueOrDefault("251") - matched;
            deltas["411"] = deltas.GetValueOrDefault("411") - matched;
            elims.Add(new("investment", r.Investor, r.Investee, "251", matched));
            elims.Add(new("investment-capital", r.Investee, r.Investor, "411", matched));
        }
        return new(deltas, elims, notes);
    }

    /// <summary>Gộp nhiều kết quả loại trừ (cộng delta theo chỉ tiêu).</summary>
    public static Result Merge(params Result[] parts)
    {
        var deltas = new Dictionary<string, decimal>();
        foreach (var p in parts)
            foreach (var (k, v) in p.Deltas)
                deltas[k] = deltas.GetValueOrDefault(k) + v;
        return new(deltas, parts.SelectMany(p => p.Rows).ToList(), parts.SelectMany(p => p.Notes).ToList());
    }

    [GeneratedRegex(@"^\s*\[[^\]]+\](\s*[+-]\s*\[[^\]]+\])*\s*$")]
    private static partial Regex PureSum();

    [GeneratedRegex(@"([+-]?)\s*\[([^\]]+)\]")]
    private static partial Regex Term();

    /// <summary>
    /// Áp phần loại trừ vào số tổng: chỉ tiêu chi tiết cộng thêm delta; chỉ tiêu tổng (công thức chỉ gồm [mã] ± [mã]) tính lại từ chỉ tiêu con.
    /// </summary>
    public static Dictionary<string, decimal> Apply(IReadOnlyList<FsLine> template, IReadOnlyDictionary<string, decimal> totals, IReadOnlyDictionary<string, decimal> deltas)
    {
        var byCode = template.Where(l => l.Code.Length > 0).GroupBy(l => l.Code).ToDictionary(g => g.Key, g => g.First());
        var memo = new Dictionary<string, decimal>();
        decimal Eval(string code, int depth)
        {
            if (memo.TryGetValue(code, out var v)) return v;
            if (depth > 50) throw new InvalidOperationException("Công thức chỉ tiêu lặp vòng.");
            decimal r;
            if (byCode.TryGetValue(code, out var line) && line.Formula is string f && PureSum().IsMatch(f))
                r = Term().Matches(f).Sum(m => (m.Groups[1].Value == "-" ? -1 : 1) * Eval(m.Groups[2].Value, depth + 1));
            else
                r = totals.GetValueOrDefault(code) + deltas.GetValueOrDefault(code);
            memo[code] = r;
            return r;
        }
        foreach (var code in byCode.Keys) Eval(code, 0);
        return memo;
    }
}
