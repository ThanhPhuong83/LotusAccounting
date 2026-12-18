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
/// Có thêm: thuế TNDN hoãn lại trên lãi nội bộ, khấu hao trên phần lãi nội bộ của tài sản, công ty con theo quan hệ khai ở gl/consolidation-links
/// (lợi ích cổ đông không kiểm soát 429 / 62, lợi thế thương mại 269 và phân bổ, thay đổi tỷ lệ sở hữu, thoái vốn).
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

    /// <summary>Dòng hàng mua của đơn vị trong nhóm ghi TSCĐ / XDCB theo chứng từ (Account = 3 số đầu TK ghi Nợ; trả lại TM âm).</summary>
    public sealed record AssetPurchase(long VoucherId, string Seller, string Buyer, string ItemKey, string Account, decimal Amount);

    /// <summary>
    /// Tài sản liên kết chứng từ ghi tăng (increase_voucher_id): TK nguyên giá, nguyên giá, hao mòn luỹ kế tại ngày (cả hao mòn đầu kỳ), đã giảm đến ngày,
    /// TK chi phí khấu hao.
    /// </summary>
    public sealed record LinkedAsset(long VoucherId, string Code, string Account, decimal OriginalCost, decimal Accumulated, bool Disposed, string? ExpenseAccount);

    /// <summary>Lãi nội bộ trong một tài sản (Asset null = phần chưa liên kết tài sản nào — không có khấu hao), phần đã khấu hao, tài sản đã giảm.</summary>
    public sealed record AssetProfit(string Seller, string Buyer, long VoucherId, string? Asset, string Account, string? ExpenseAccount,
        decimal Profit, decimal Depreciated, bool Disposed);

    private static decimal? PairRate(List<IntraMargin> mg, string s, string b, string item)
    {
        var exact = mg.Where(x => x.Seller == s && x.Buyer == b && x.ItemKey == item).ToList();
        var pick = exact.Count > 0 ? exact : mg.Where(x => x.Seller == s && x.Buyer == b).ToList();
        return MarginOf(pick.Sum(x => x.Revenue), pick.Sum(x => x.Cost));
    }

    /// <summary>
    /// Lãi nội bộ trong tài sản theo từng tài sản: lãi mỗi dòng = giá trị × tỷ lệ lãi gộp người bán (mặt hàng, không có: cả cặp; trả lại âm); lãi của
    /// chứng từ chia cho tài sản liên kết chứng từ đó (cùng TK) theo nguyên giá / giá trị mua (tối đa hết lãi); phần đã khấu hao = lãi × hao mòn luỹ kế /
    /// nguyên giá (khấu hao đường thẳng trên nguyên giá có lãi nội bộ). Phần lãi chưa chia (chưa liên kết tài sản, XDCB) không có khấu hao.
    /// </summary>
    public static List<AssetProfit> AssetProfits(IEnumerable<AssetPurchase> lines, IEnumerable<LinkedAsset> assets, IEnumerable<IntraMargin> margins)
    {
        var mg = margins.ToList();
        var byVoucher = assets.ToLookup(a => a.VoucherId);
        var result = new List<AssetProfit>();
        foreach (var g in lines.GroupBy(l => (l.VoucherId, l.Seller, l.Buyer, l.Account)).OrderBy(g => g.Key.VoucherId).ThenBy(g => g.Key.Account))
        {
            var amount = g.Sum(l => l.Amount);
            var profit = g.Sum(l => decimal.Round(l.Amount * Math.Max(0, PairRate(mg, l.Seller, l.Buyer, l.ItemKey) ?? 0), 0, MidpointRounding.AwayFromZero));
            var left = profit;
            if (amount > 0 && profit > 0)
                foreach (var a in byVoucher[g.Key.VoucherId].Where(a => a.Account.StartsWith(g.Key.Account) && a.OriginalCost > 0).OrderBy(a => a.Code))
                {
                    var share = Math.Min(left, decimal.Round(profit * Math.Min(1, a.OriginalCost / amount), 0, MidpointRounding.AwayFromZero));
                    if (share <= 0) continue;
                    left -= share;
                    var dep = decimal.Round(share * Math.Min(1, Math.Max(0, a.Accumulated) / a.OriginalCost), 0, MidpointRounding.AwayFromZero);
                    result.Add(new(g.Key.Seller, g.Key.Buyer, g.Key.VoucherId, a.Code, g.Key.Account, a.ExpenseAccount, share, dep, a.Disposed));
                }
            if (left != 0) result.Add(new(g.Key.Seller, g.Key.Buyer, g.Key.VoucherId, null, g.Key.Account, null, left, 0, false));
        }
        return result;
    }

    /// <summary>Chỉ tiêu B01 nguyên giá / hao mòn theo TK tài sản (XDCB không có hao mòn).</summary>
    public static (string Cost, string? Dep)? AssetBalanceLines(string acc) => acc switch
    {
        "211" => ("222", "223"), "213" => ("228", "229"), "217" => ("231", "232"), "241" => ("242", null), _ => null,
    };

    /// <summary>Lãi nội bộ còn trong tài sản tại ngày theo (bán, mua, TK): bỏ tài sản đã giảm (lãi đã thực hiện); chỉ nhóm có lãi dương.</summary>
    public static List<(string Seller, string Buyer, string Account, decimal Profit, decimal Depreciated)> AssetGroups(IEnumerable<AssetProfit> rows)
        => rows.Where(r => !r.Disposed).GroupBy(r => (r.Seller, r.Buyer, r.Account)).OrderBy(g => g.Key.Seller).ThenBy(g => g.Key.Buyer).ThenBy(g => g.Key.Account)
            .Select(g => (g.Key.Seller, g.Key.Buyer, g.Key.Account, g.Sum(r => r.Profit), Math.Min(g.Sum(r => r.Profit), g.Sum(r => r.Depreciated))))
            .Where(x => x.Item4 > 0).ToList();

    /// <summary>
    /// B01 tại ngày: lãi nội bộ trong tài sản giảm nguyên giá; phần lãi đã khấu hao giảm hao mòn luỹ kế (chỉ tiêu hao mòn số âm → cộng); LNST giảm phần còn lại.
    /// </summary>
    public static Result EliminateAssetProfits(IEnumerable<AssetProfit> rows)
    {
        var list = rows.ToList();
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        var notes = new List<string>();
        foreach (var (seller, buyer, account, profit, dep) in AssetGroups(list))
        {
            if (AssetBalanceLines(account) is not var (costLine, depLine)) continue;
            deltas[costLine] = deltas.GetValueOrDefault(costLine) - profit;
            elims.Add(new("unrealized-asset", seller, buyer, costLine, profit));
            if (dep > 0 && depLine is not null)
            {
                deltas[depLine] = deltas.GetValueOrDefault(depLine) + dep;
                elims.Add(new("unrealized-asset-dep", buyer, seller, depLine, dep));
            }
            deltas["421b"] = deltas.GetValueOrDefault("421b") - (profit - dep);
            notes.Add($"{buyer} mua tài sản (TK {account}) của {seller}: lãi nội bộ {Vnd(profit)} trừ vào nguyên giá"
                      + (dep > 0 ? $", phần đã khấu hao {Vnd(dep)} trừ vào hao mòn luỹ kế" : "") + ".");
        }
        var unlinked = list.Where(r => r.Asset is null && r.Account != "241" && !r.Disposed).GroupBy(r => (r.Seller, r.Buyer)).Select(g => (g.Key, g.Sum(r => r.Profit)))
            .Where(x => x.Item2 > 0).ToList();
        foreach (var ((seller, buyer), p) in unlinked)
            notes.Add($"{buyer}: lãi nội bộ {Vnd(p)} trong tài sản mua của {seller} chưa liên kết thẻ tài sản (Tài sản › Liên kết chứng từ ghi tăng) — chưa điều chỉnh khấu hao phần này.");
        return new(deltas, elims, notes);
    }

    /// <summary>
    /// B02 trong kỳ: khấu hao trên phần lãi nội bộ (hao mòn phần lãi cuối kỳ − đầu kỳ) giảm chi phí theo TK chi phí khấu hao của tài sản (giá vốn / bán hàng /
    /// quản lý; không rõ: quản lý); tài sản giảm trong kỳ: phần lãi chưa khấu hao còn lại giảm chi phí khác (giá trị còn lại hợp nhất thấp hơn).
    /// </summary>
    public static Result AssetDepreciationInPeriod(IEnumerable<AssetProfit> start, IEnumerable<AssetProfit> end)
    {
        var before = start.Where(r => r.Asset is not null).GroupBy(r => (r.VoucherId, r.Asset)).ToDictionary(g => g.Key, g => g.First());
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        var notes = new List<string>();
        foreach (var r in end.Where(r => r.Asset is not null).OrderBy(r => r.Buyer).ThenBy(r => r.Asset))
        {
            var b = before.GetValueOrDefault((r.VoucherId, r.Asset));
            if (b is { Disposed: true }) continue;
            var dep = r.Depreciated - (b?.Depreciated ?? 0);
            if (dep > 0)
            {
                var cl = CostLine((r.ExpenseAccount ?? "").Length >= 3 ? r.ExpenseAccount![..3] : "");
                var line = cl is "11" or "25" or "26" ? cl : "26";
                deltas[line] = deltas.GetValueOrDefault(line) - dep;
                elims.Add(new("unrealized-asset-dep", r.Buyer, r.Seller, line, dep));
            }
            if (r.Disposed && r.Profit - r.Depreciated is var rest and > 0)
            {
                deltas["32"] = deltas.GetValueOrDefault("32") - rest;
                elims.Add(new("unrealized-asset-disposal", r.Buyer, r.Seller, "32", rest));
                notes.Add($"{r.Buyer} giảm tài sản {r.Asset} (mua của {r.Seller}): lãi nội bộ chưa khấu hao {Vnd(rest)} đã thực hiện — chi phí khác hợp nhất giảm.");
            }
        }
        var total = elims.Where(e => e.Kind == "unrealized-asset-dep").Sum(e => e.Amount);
        if (total > 0) notes.Add($"Khấu hao trên phần lãi nội bộ trong tài sản trong kỳ {Vnd(total)} — chi phí hợp nhất giảm.");
        return new(deltas, elims, notes);
    }

    /// <summary>Lãi nội bộ chưa thực hiện theo đơn vị đang giữ tài sản (người mua): hàng tồn kho + tài sản (trừ phần đã khấu hao).</summary>
    public static Dictionary<string, decimal> UnrealizedByHolder(IEnumerable<(string Seller, string Buyer, decimal Stock, decimal Profit)> inventory,
        IEnumerable<AssetProfit> assets)
    {
        var d = new Dictionary<string, decimal>();
        foreach (var x in inventory.Where(x => x.Profit > 0)) d[x.Buyer] = d.GetValueOrDefault(x.Buyer) + x.Profit;
        foreach (var x in AssetGroups(assets)) d[x.Buyer] = d.GetValueOrDefault(x.Buyer) + x.Profit - x.Depreciated;
        return d;
    }

    /// <summary>
    /// Tài sản thuế TNDN hoãn lại trên lãi nội bộ chưa thực hiện: phần lãi mỗi đơn vị đang giữ × thuế suất TNDN (%) của đơn vị đó (chênh lệch tạm thời
    /// được khấu trừ — giá trị ghi sổ hợp nhất thấp hơn cơ sở tính thuế của đơn vị).
    /// </summary>
    public static decimal DeferredTax(IReadOnlyDictionary<string, decimal> byHolder, Func<string, decimal> ratePercent)
        => byHolder.Where(x => x.Value > 0).Sum(x => decimal.Round(x.Value * ratePercent(x.Key) / 100m, 0, MidpointRounding.AwayFromZero));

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

    /// <summary>Công ty con hợp nhất đầy đủ: tỷ lệ sở hữu (%), ngày mua, giá phí khoản đầu tư, vốn chủ sở hữu tại ngày mua, số năm phân bổ lợi thế thương mại.</summary>
    public sealed record Subsidiary(string Parent, string Sub, decimal Percent, DateTime Acquired, decimal Cost, decimal EquityAtAcq, int GoodwillYears);

    /// <summary>Chỉ tiêu vốn chủ sở hữu B01 (loại hết của công ty con khi hợp nhất).</summary>
    public static readonly string[] EquityLines = ["411", "412", "414", "415", "416", "417", "418", "420", "421a", "421b", "422"];

    public static decimal Share(decimal v, decimal percent) => decimal.Round(v * percent / 100m, 0, MidpointRounding.AwayFromZero);

    /// <summary>Lợi thế thương mại = giá phí − phần sở hữu trong vốn chủ sở hữu công ty con tại ngày mua (âm: mua giá rẻ).</summary>
    public static decimal GoodwillOf(Subsidiary s) => s.Cost - Share(s.EquityAtAcq, s.Percent);

    /// <summary>Lợi thế thương mại đã phân bổ đến ngày: đường thẳng theo tháng, bắt đầu tháng sau tháng mua, tối đa hết giá trị.</summary>
    public static decimal Amortized(decimal goodwill, DateTime acquired, int years, DateTime date)
    {
        if (goodwill <= 0 || date.Date <= acquired.Date) return 0;
        var months = date.Year * 12 + date.Month - (acquired.Year * 12 + acquired.Month);
        return months <= 0 ? 0 : decimal.Round(goodwill * Math.Min(1m, months / (years * 12m)), 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// B01 hợp nhất đầy đủ một công ty con tại ngày <paramref name="to"/>: bỏ khoản đầu tư (251) và toàn bộ vốn chủ sở hữu công ty con; phần công ty mẹ
    /// hưởng trong thay đổi vốn chủ sở hữu sau ngày mua vào LNST (trước năm nay 421a, năm nay 421b); lợi ích cổ đông không kiểm soát (429) = phần còn
    /// lại của vốn chủ sở hữu công ty con; lợi thế thương mại (269) sau phân bổ (phân bổ các năm trước 421a, năm nay 421b); mua giá rẻ: lãi vào LNST năm mua.
    /// </summary>
    /// <param name="subNow">Chỉ tiêu B01 của công ty con tại ngày báo cáo (gồm 400).</param>
    /// <param name="equityPrevYearEnd">Vốn chủ sở hữu công ty con cuối năm trước.</param>
    /// <param name="attribution">Hợp nhất nhiều cấp: phần công ty mẹ cao nhất hưởng trong công ty mẹ trực tiếp (tích tỷ lệ sở hữu các cấp trên, 1 = công ty mẹ
    /// trực tiếp là công ty mẹ cao nhất) — phần LNST công ty mẹ trực tiếp hưởng (sau ngày mua, LTTM, lãi mua rẻ) chỉ phần này vào 421, còn lại vào 429.</param>
    public static Result EliminateSubsidiary(Subsidiary s, IReadOnlyDictionary<string, decimal> subNow, decimal equityPrevYearEnd, DateTime to,
        decimal attribution = 1m)
    {
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        var notes = new List<string>();
        void Add(string line, decimal v) { if (v != 0) deltas[line] = deltas.GetValueOrDefault(line) + v; }
        // Phần LNST công ty mẹ trực tiếp hưởng: chia cho công ty mẹ cao nhất (421) và cổ đông không kiểm soát của các cấp trên (429).
        void Parent(string line, decimal v)
        {
            var top = decimal.Round(v * attribution, 0, MidpointRounding.AwayFromZero);
            Add(line, top);
            Add("429", v - top);
        }
        var yearStart = new DateTime(to.Year, 1, 1);
        var before = s.Acquired.Date < yearStart;
        var eNow = subNow.GetValueOrDefault("400");
        var shareNow = Share(eNow, s.Percent);
        var shareAcq = Share(s.EquityAtAcq, s.Percent);
        var sharePrev = before ? Share(equityPrevYearEnd, s.Percent) : shareAcq;
        Add("251", -s.Cost);
        elims.Add(new("subsidiary-investment", s.Parent, s.Sub, "251", s.Cost));
        foreach (var line in EquityLines)
            if (subNow.GetValueOrDefault(line) is var v and not 0)
            {
                Add(line, -v);
                elims.Add(new("subsidiary-equity", s.Sub, s.Parent, line, v));
            }
        Parent("421a", sharePrev - shareAcq);
        Parent("421b", shareNow - sharePrev);
        var nci = eNow - shareNow;
        Add("429", nci);
        elims.Add(new("nci", s.Sub, s.Parent, "429", nci));
        var gw = s.Cost - shareAcq;
        notes.Add($"{s.Sub} là công ty con của {s.Parent} ({s.Percent:0.##}%, mua {s.Acquired:dd'/'MM'/'yyyy}): giá phí {Vnd(s.Cost)}, phần sở hữu vốn chủ sở hữu tại "
                  + $"ngày mua {Vnd(shareAcq)}; lợi ích cổ đông không kiểm soát {Vnd(nci)}"
                  + (attribution < 1 ? $"; hợp nhất nhiều cấp — công ty mẹ cao nhất hưởng {attribution * s.Percent:0.##}% (gián tiếp)." : "."));
        if (gw > 0)
        {
            var amortTo = Amortized(gw, s.Acquired, s.GoodwillYears, to);
            var amortPrev = before ? Amortized(gw, s.Acquired, s.GoodwillYears, yearStart.AddDays(-1)) : 0;
            Add("269", gw - amortTo);
            Parent("421a", -amortPrev);
            Parent("421b", -(amortTo - amortPrev));
            elims.Add(new("goodwill", s.Parent, s.Sub, "269", gw - amortTo));
            notes.Add($"Lợi thế thương mại {Vnd(gw)} phân bổ {s.GoodwillYears} năm — đã phân bổ {Vnd(amortTo)} (năm nay {Vnd(amortTo - amortPrev)}).");
        }
        else if (gw < 0)
        {
            Parent(before ? "421a" : "421b", -gw);
            elims.Add(new("bargain", s.Parent, s.Sub, before ? "421a" : "421b", -gw));
            notes.Add($"Giá phí thấp hơn phần sở hữu vốn chủ sở hữu tại ngày mua: lãi mua giá rẻ {Vnd(-gw)} ghi vào LNST năm mua.");
        }
        return new(deltas, elims, notes);
    }

    /// <summary>
    /// Thay đổi tỷ lệ sở hữu: ngày, tỷ lệ sau thay đổi (%), số tiền mua thêm (tăng tỷ lệ) / thu về (giảm tỷ lệ); <paramref name="LosesControl"/> — lần thoái
    /// vốn làm mất quyền kiểm soát (100, luôn là lần cuối).
    /// </summary>
    public sealed record OwnershipChange(DateTime Date, decimal Percent, decimal Consideration, bool LosesControl = false);

    public static decimal PercentAt(Subsidiary s, IEnumerable<OwnershipChange> changes, DateTime date)
        => changes.Where(c => c.Date.Date <= date.Date).OrderBy(c => c.Date).LastOrDefault()?.Percent ?? s.Percent;

    /// <summary>
    /// Giá phí khoản đầu tư trên sổ công ty mẹ tại ngày (khi không lấy được số dư TK 221): mua thêm cộng số tiền mua; bán bớt trừ giá phí phần bán
    /// (giá phí trước × tỷ lệ bán / tỷ lệ trước). Trả kèm lãi / lỗ công ty mẹ ghi trên sổ riêng của từng lần bán bớt (tiền thu − giá phí phần bán).
    /// </summary>
    public static (decimal Cost, List<(DateTime Date, decimal Gain)> Disposals) CostAt(Subsidiary s, IEnumerable<OwnershipChange> changes, DateTime date)
    {
        decimal cost = s.Cost, pct = s.Percent;
        var gains = new List<(DateTime, decimal)>();
        foreach (var c in changes.Where(c => c.Date.Date <= date.Date).OrderBy(c => c.Date))
        {
            if (c.Percent > pct) cost += c.Consideration;
            else if (c.Percent < pct)
            {
                var sold = decimal.Round(cost * (pct - c.Percent) / pct, 0, MidpointRounding.AwayFromZero);
                cost -= sold;
                gains.Add((c.Date, c.Consideration - sold));
            }
            pct = c.Percent;
        }
        return (cost, gains);
    }

    /// <summary>
    /// B01 khi tỷ lệ sở hữu đã thay đổi (mua thêm / bán bớt, vẫn kiểm soát): bỏ khoản đầu tư (giá phí hiện tại) và VCSH công ty con; CĐKKS theo tỷ lệ tại
    /// ngày báo cáo; lợi thế thương mại giữ từ lần mua nắm quyền kiểm soát (phân bổ như cũ); LNST nhận phần còn lại để bảng cân (gồm phần lãi sau ngày
    /// mua, chênh lệch mua thêm / bán bớt so với phần tài sản thuần, loại lãi / lỗ sổ riêng công ty mẹ) — đến cuối năm trước 421a, năm nay 421b.
    /// </summary>
    public static Result EliminateSubsidiaryStepped(Subsidiary s, IReadOnlyList<OwnershipChange> changes, IReadOnlyDictionary<string, decimal> subNow,
        decimal equityPrevYearEnd, DateTime to, decimal costNow, decimal costPrevYearEnd, decimal attribution = 1m)
    {
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        void Add(string line, decimal v) { if (v != 0) deltas[line] = deltas.GetValueOrDefault(line) + v; }
        void Parent(string line, decimal v)
        {
            var top = decimal.Round(v * attribution, 0, MidpointRounding.AwayFromZero);
            Add(line, top);
            Add("429", v - top);
        }
        var yearStart = new DateTime(to.Year, 1, 1);
        var prevEnd = yearStart.AddDays(-1);
        var before = s.Acquired.Date < yearStart;
        var eNow = subNow.GetValueOrDefault("400");
        var pNow = PercentAt(s, changes, to);
        var pPrev = PercentAt(s, changes, prevEnd);
        Add("251", -costNow);
        elims.Add(new("subsidiary-investment", s.Parent, s.Sub, "251", costNow));
        foreach (var line in EquityLines)
            if (subNow.GetValueOrDefault(line) is var v and not 0) { Add(line, -v); elims.Add(new("subsidiary-equity", s.Sub, s.Parent, line, v)); }
        var nci = eNow - Share(eNow, pNow);
        Add("429", nci);
        elims.Add(new("nci", s.Sub, s.Parent, "429", nci));
        var gw = GoodwillOf(s);
        var gwTo = gw > 0 ? gw - Amortized(gw, s.Acquired, s.GoodwillYears, to) : 0;
        var gwPrev = gw > 0 ? gw - Amortized(gw, s.Acquired, s.GoodwillYears, prevEnd) : 0;
        if (gwTo > 0) { Add("269", gwTo); elims.Add(new("goodwill", s.Parent, s.Sub, "269", gwTo)); }
        // Phần LNST để bảng cân: tài sản thay đổi = −giá phí + LTTM còn lại; VCSH = −VCSH con + CĐKKS + phần này.
        var plugNow = Share(eNow, pNow) - costNow + gwTo;
        var plugPrev = before ? Share(equityPrevYearEnd, pPrev) - costPrevYearEnd + gwPrev : 0;
        Parent("421a", plugPrev);
        Parent("421b", plugNow - plugPrev);
        var notes = new List<string> { $"{s.Sub}: tỷ lệ sở hữu thay đổi ({string.Join(", ", changes.OrderBy(c => c.Date).Select(c => $"{c.Date:dd'/'MM'/'yyyy} → {c.Percent:0.##}%"))}); "
            + $"tại ngày báo cáo {pNow:0.##}% — chênh lệch mua thêm / bán bớt so với phần tài sản thuần ghi vào LNST chưa phân phối; CĐKKS {Vnd(nci)}." };
        return new(deltas, elims, notes);
    }

    /// <summary>
    /// Mất quyền kiểm soát (thoái vốn): ngày, tỷ lệ ngay trước, tỷ lệ còn giữ, tiền thu, vốn chủ sở hữu công ty con tại ngày đó, lợi thế thương mại chưa phân
    /// bổ tại ngày đó (của toàn bộ phần sở hữu trước thoái vốn).
    /// </summary>
    public sealed record ControlLoss(DateTime Date, decimal PercentBefore, decimal Retained, decimal Consideration, decimal EquityAtLoss, decimal GoodwillLeft);

    /// <summary>Phần còn giữ từ 20% trở lên: công ty liên kết (phương pháp vốn chủ sở hữu); dưới 20%: khoản đầu tư góp vốn vào đơn vị khác.</summary>
    public static bool RetainedAsAssociate(decimal retained) => retained >= 20;

    private static decimal GoodwillPart(ControlLoss x, decimal percent)
        => x.PercentBefore <= 0 ? 0 : decimal.Round(x.GoodwillLeft * percent / x.PercentBefore, 0, MidpointRounding.AwayFromZero);

    /// <summary>Giá trị ghi sổ (hợp nhất) phần còn giữ tại ngày mất kiểm soát = phần tài sản thuần còn giữ + LTTM chưa phân bổ tương ứng.</summary>
    public static decimal RetainedCarrying(ControlLoss x) => Share(x.EquityAtLoss, x.Retained) + GoodwillPart(x, x.Retained);

    /// <summary>Lãi / lỗ thoái vốn trên báo cáo hợp nhất = tiền thu − (phần tài sản thuần bán + LTTM chưa phân bổ tương ứng phần bán).</summary>
    public static decimal ControlLossGain(ControlLoss x)
        => x.Consideration - (Share(x.EquityAtLoss, x.PercentBefore) - Share(x.EquityAtLoss, x.Retained)) - (x.GoodwillLeft - GoodwillPart(x, x.Retained));

    /// <summary>Giá trị ghi sổ phần còn giữ tại ngày (≥ ngày mất kiểm soát): liên kết cộng phần sở hữu trong thay đổi VCSH sau đó; đầu tư khác giữ nguyên.</summary>
    public static decimal RetainedAt(ControlLoss x, decimal equityAt)
        => RetainedCarrying(x) + (RetainedAsAssociate(x.Retained) ? Share(equityAt, x.Retained) - Share(x.EquityAtLoss, x.Retained) : 0);

    /// <summary>
    /// B01 sau khi mất quyền kiểm soát (báo cáo không còn cộng công ty con): khoản đầu tư công ty mẹ đang ghi sổ (<paramref name="book"/>: chỉ tiêu 251 / 252
    /// / 253 → số dư) thay bằng giá trị ghi sổ hợp nhất phần còn giữ (<paramref name="carryNow"/> — liên kết 252, khác 253); chênh lệch vào LNST: đến cuối
    /// năm trước <paramref name="plugPrev"/> (421a), phần còn lại 421b.
    /// </summary>
    public static Result ControlLossBalance(string parent, string sub, ControlLoss x, IReadOnlyDictionary<string, decimal> book, decimal carryNow, decimal plugPrev,
        decimal attribution = 1m)
    {
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        void Add(string line, decimal v) { if (v != 0) deltas[line] = deltas.GetValueOrDefault(line) + v; }
        void Parent(string line, decimal v)
        {
            var top = decimal.Round(v * attribution, 0, MidpointRounding.AwayFromZero);
            Add(line, top);
            Add("429", v - top);
        }
        var associate = RetainedAsAssociate(x.Retained);
        foreach (var (line, v) in book) Add(line, -v);
        var target = associate ? "252" : "253";
        Add(target, carryNow);
        var total = carryNow - book.Values.Sum();
        if (total != 0 || book.Values.Any(v => v != 0)) elims.Add(new("control-lost", parent, sub, target, carryNow));
        Parent("421a", plugPrev);
        Parent("421b", total - plugPrev);
        var notes = new List<string>
        {
            $"{sub} không còn là công ty con của {parent} từ {x.Date:dd'/'MM'/'yyyy} (thoái vốn từ {x.PercentBefore:0.##}% còn {x.Retained:0.##}%, tiền thu "
            + $"{Vnd(x.Consideration)}): không cộng báo cáo của {sub}; lãi / lỗ thoái vốn hợp nhất {Vnd(ControlLossGain(x))}. "
            + (x.Retained <= 0 ? "Không còn giữ phần sở hữu."
                : associate ? $"Phần còn giữ là công ty liên kết (phương pháp vốn chủ sở hữu): giá trị ghi sổ tại ngày thoái vốn {Vnd(RetainedCarrying(x))}, nay {Vnd(carryNow)} (252)."
                : $"Phần còn giữ là khoản đầu tư góp vốn vào đơn vị khác, ghi theo giá trị ghi sổ tài sản thuần tại ngày thoái vốn {Vnd(carryNow)} (253)."),
        };
        return new(deltas, elims, notes);
    }

    /// <summary>
    /// B02 kỳ có / sau ngày mất quyền kiểm soát: lãi / lỗ công ty mẹ ghi trên sổ riêng (<paramref name="separateGain"/>, chỉ khi thoái vốn trong kỳ) thay bằng
    /// lãi / lỗ thoái vốn hợp nhất (doanh thu tài chính 21 / chi phí tài chính 22); phần còn giữ là công ty liên kết: phần lãi / lỗ sau ngày thoái vốn
    /// (<paramref name="profitAfter"/> × tỷ lệ còn giữ) vào chỉ tiêu 24.
    /// </summary>
    public static Result ControlLossPeriod(string parent, string sub, ControlLoss x, bool lossInPeriod, decimal separateGain, decimal profitAfter)
    {
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        void Add(string line, decimal v) { if (v != 0) deltas[line] = deltas.GetValueOrDefault(line) + v; }
        if (lossInPeriod)
        {
            Add(separateGain >= 0 ? "21" : "22", -Math.Abs(separateGain));
            var g = ControlLossGain(x);
            Add(g >= 0 ? "21" : "22", Math.Abs(g));
            elims.Add(new("control-lost", parent, sub, g >= 0 ? "21" : "22", g));
        }
        if (RetainedAsAssociate(x.Retained) && Share(profitAfter, x.Retained) is var p and not 0)
        {
            Add("24", p);
            elims.Add(new("associate", parent, sub, "24", p));
        }
        return new(deltas, elims, []);
    }

    /// <summary>
    /// B02 khi tỷ lệ thay đổi trong kỳ: LNST CĐKKS theo từng đoạn (LNST con của đoạn × phần không sở hữu của đoạn); lãi / lỗ công ty mẹ ghi trên sổ riêng
    /// khi bán bớt trong kỳ (doanh thu tài chính 21 / chi phí tài chính 22) loại khỏi kết quả hợp nhất (đã ghi vào LNST chưa phân phối ở B01).
    /// </summary>
    public static Result SubsidiaryPeriodStepped(Subsidiary s, IReadOnlyList<OwnershipChange> changes, IReadOnlyList<(DateTime From, decimal Profit)> segments,
        DateTime from, DateTime to, decimal attribution = 1m)
    {
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        decimal nci = 0;
        foreach (var (start, profit) in segments)
            nci += profit - decimal.Round(Share(profit, PercentAt(s, changes, start)) * attribution, 0, MidpointRounding.AwayFromZero);
        if (nci != 0) { deltas["62"] = nci; elims.Add(new("nci", s.Sub, s.Parent, "62", nci)); }
        var gw = GoodwillOf(s);
        if (gw > 0 && Amortized(gw, s.Acquired, s.GoodwillYears, to) - Amortized(gw, s.Acquired, s.GoodwillYears, from.AddDays(-1)) is var a and > 0)
        {
            deltas["26"] = a;
            elims.Add(new("goodwill", s.Parent, s.Sub, "26", a));
        }
        foreach (var (date, gain) in CostAt(s, changes, to).Disposals.Where(d => d.Date.Date >= from.Date && d.Date.Date <= to.Date))
        {
            var line = gain >= 0 ? "21" : "22";
            deltas[line] = deltas.GetValueOrDefault(line) - Math.Abs(gain);
            elims.Add(new("ownership-change", s.Parent, s.Sub, line, Math.Abs(gain)));
        }
        return new(deltas, elims, []);
    }

    /// <summary>
    /// B02 hợp nhất trong kỳ: LNST của cổ đông không kiểm soát (62) = phần không sở hữu trong LNST công ty con; phân bổ lợi thế thương mại trong kỳ
    /// tăng chi phí quản lý (26); lãi mua giá rẻ trong kỳ (mua trong kỳ) vào thu nhập khác (31).
    /// </summary>
    /// <param name="attribution">Như <see cref="EliminateSubsidiary"/> — LNST cổ đông không kiểm soát theo tỷ lệ sở hữu hiệu quả của công ty mẹ cao nhất.</param>
    public static Result SubsidiaryPeriod(Subsidiary s, decimal subProfitAfterTax, DateTime from, DateTime to, decimal attribution = 1m)
    {
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Elim>();
        var parentShare = Share(subProfitAfterTax, s.Percent);
        var nci = subProfitAfterTax - decimal.Round(parentShare * attribution, 0, MidpointRounding.AwayFromZero);
        if (nci != 0) { deltas["62"] = nci; elims.Add(new("nci", s.Sub, s.Parent, "62", nci)); }
        var gw = GoodwillOf(s);
        if (gw > 0 && Amortized(gw, s.Acquired, s.GoodwillYears, to) - Amortized(gw, s.Acquired, s.GoodwillYears, from.AddDays(-1)) is var a and > 0)
        {
            deltas["26"] = a;
            elims.Add(new("goodwill", s.Parent, s.Sub, "26", a));
            // Cổ đông không kiểm soát cấp trên chịu phần phân bổ của họ.
            var nciPart = a - decimal.Round(a * attribution, 0, MidpointRounding.AwayFromZero);
            if (nciPart != 0) deltas["62"] = deltas.GetValueOrDefault("62") - nciPart;
        }
        if (gw < 0 && s.Acquired.Date >= from.Date && s.Acquired.Date <= to.Date)
        {
            deltas["31"] = -gw;
            elims.Add(new("bargain", s.Parent, s.Sub, "31", -gw));
            var nciPart = -gw - decimal.Round(-gw * attribution, 0, MidpointRounding.AwayFromZero);
            if (nciPart != 0) deltas["62"] = deltas.GetValueOrDefault("62") + nciPart;
        }
        return new(deltas, elims, []);
    }

    /// <summary>
    /// Công ty liên kết theo phương pháp vốn chủ sở hữu (B01): khoản đầu tư (252) cộng phần sở hữu trong thay đổi vốn chủ sở hữu của công ty liên kết sau
    /// ngày mua; LNST tương ứng (đến cuối năm trước 421a, năm nay 421b). Giá phí vẫn nằm trong 252 của công ty mẹ (TK 222), không loại trừ.
    /// </summary>
    public static Result EquityPickup(Subsidiary a, decimal equityNow, decimal equityPrevYearEnd, DateTime to)
    {
        var deltas = new Dictionary<string, decimal>();
        void Add(string line, decimal v) { if (v != 0) deltas[line] = deltas.GetValueOrDefault(line) + v; }
        var before = a.Acquired.Date < new DateTime(to.Year, 1, 1);
        var shareNow = Share(equityNow, a.Percent);
        var shareAcq = Share(a.EquityAtAcq, a.Percent);
        var sharePrev = before ? Share(equityPrevYearEnd, a.Percent) : shareAcq;
        Add("252", shareNow - shareAcq);
        Add("421a", sharePrev - shareAcq);
        Add("421b", shareNow - sharePrev);
        return new(deltas, shareNow == shareAcq ? [] : [new("associate", a.Parent, a.Sub, "252", shareNow - shareAcq)],
            [$"{a.Sub} là công ty liên kết của {a.Parent} ({a.Percent:0.##}%, phương pháp vốn chủ sở hữu): khoản đầu tư điều chỉnh "
             + $"{Vnd(shareNow - shareAcq)} theo phần sở hữu trong thay đổi vốn chủ sở hữu sau ngày mua (giá phí {Vnd(a.Cost)})."]);
    }

    /// <summary>
    /// Lãi chưa thực hiện với công ty liên kết của một cặp (hàng còn tồn / tài sản còn lại sau khấu hao): Upstream = công ty liên kết bán cho đơn vị trong
    /// nhóm; Rate = thuế suất TNDN (%) — chiều ngược: của công ty liên kết, chiều xuôi: của đơn vị bán trong nhóm.
    /// </summary>
    public sealed record AssociateProfit(bool Upstream, decimal Profit, decimal Rate);

    /// <summary>
    /// Phần nhà đầu tư trong lãi chưa thực hiện với công ty liên kết: chiều xuôi (nhóm bán) loại lãi trước thuế và ghi tài sản thuế hoãn lại = phần sở hữu ×
    /// thuế suất đơn vị bán; chiều ngược (công ty liên kết bán) loại lãi sau thuế (thuế đã nộp ở công ty liên kết), không có thuế hoãn lại.
    /// </summary>
    public static (decimal Elim, decimal Tax) AssociateShare(Subsidiary a, IEnumerable<AssociateProfit> rows)
    {
        decimal e = 0, t = 0;
        foreach (var r in rows.Where(r => r.Profit > 0))
        {
            var s = Share(r.Profit, a.Percent);
            var tax = decimal.Round(s * r.Rate / 100m, 0, MidpointRounding.AwayFromZero);
            if (r.Upstream) e += s - tax;
            else { e += s; t += tax; }
        }
        return (e, t);
    }

    /// <summary>
    /// Lãi chưa thực hiện trong giao dịch với công ty liên kết (B01): phần loại trừ (AssociateShare) trừ khỏi khoản đầu tư (252), tài sản thuế hoãn lại
    /// chiều xuôi cộng 262; LNST giảm phần thuần (đến cuối năm trước 421a, năm nay 421b).
    /// </summary>
    public static Result AssociateUnrealized(Subsidiary a, IReadOnlyList<AssociateProfit> now, IReadOnlyList<AssociateProfit> prevYearEnd)
    {
        var (eNow, tNow) = AssociateShare(a, now);
        var (ePrev, tPrev) = AssociateShare(a, prevYearEnd);
        var deltas = new Dictionary<string, decimal>();
        void Add(string line, decimal v) { if (v != 0) deltas[line] = deltas.GetValueOrDefault(line) + v; }
        Add("252", -eNow);
        Add("262", tNow);
        Add("421a", -(ePrev - tPrev));
        Add("421b", -((eNow - tNow) - (ePrev - tPrev)));
        var rows = new List<Elim>();
        if (eNow != 0) rows.Add(new("associate-unrealized", a.Parent, a.Sub, "252", eNow));
        if (tNow != 0) rows.Add(new("deferred-tax", a.Parent, a.Sub, "262", tNow));
        var notes = new List<string>();
        var down = now.Where(r => !r.Upstream && r.Profit > 0).Sum(r => r.Profit);
        var up = now.Where(r => r.Upstream && r.Profit > 0).Sum(r => r.Profit);
        if (eNow != 0)
            notes.Add($"Hàng / tài sản còn giữ mua bán với công ty liên kết {a.Sub}: lãi chưa thực hiện {Vnd(down + up)}"
                      + (down > 0 && up > 0 ? $" (nhóm bán {Vnd(down)}, {a.Sub} bán {Vnd(up)})" : up > 0 ? $" ({a.Sub} bán cho nhóm)" : "")
                      + $" — phần sở hữu {a.Percent:0.##}% ({Vnd(eNow)}{(up > 0 ? $", chiều {a.Sub} bán tính sau thuế TNDN của {a.Sub}" : "")}) trừ khỏi khoản đầu tư"
                      + (tNow != 0 ? $"; tài sản thuế TNDN hoãn lại {Vnd(tNow)} (phần nhóm bán × thuế suất đơn vị bán)." : " và LNST."));
        return new(deltas, rows, notes);
    }

    /// <summary>
    /// B02: phần loại trừ tăng trong kỳ (cuối − đầu) giảm phần lãi / lỗ trong công ty liên kết (24); tài sản thuế hoãn lại chiều xuôi tăng trong kỳ giảm chi
    /// phí thuế TNDN hoãn lại (52).
    /// </summary>
    public static Result AssociateUnrealizedPeriod(Subsidiary a, IReadOnlyList<AssociateProfit> end, IReadOnlyList<AssociateProfit> start)
    {
        var (eEnd, tEnd) = AssociateShare(a, end);
        var (eStart, tStart) = AssociateShare(a, start);
        var deltas = new Dictionary<string, decimal>();
        var rows = new List<Elim>();
        if (eEnd - eStart != 0) { deltas["24"] = -(eEnd - eStart); rows.Add(new("associate-unrealized", a.Parent, a.Sub, "24", eEnd - eStart)); }
        if (tEnd - tStart != 0) { deltas["52"] = -(tEnd - tStart); rows.Add(new("deferred-tax", a.Parent, a.Sub, "52", Math.Abs(tEnd - tStart))); }
        return new(deltas, rows, []);
    }

    /// <summary>B02: phần lãi / lỗ trong công ty liên kết trong kỳ (chỉ tiêu 24) = phần sở hữu × LNST của công ty liên kết.</summary>
    public static Result EquityPickupPeriod(Subsidiary a, decimal profitAfterTax)
    {
        var v = Share(profitAfterTax, a.Percent);
        return v == 0 ? new([], [], []) : new(new() { ["24"] = v }, [new("associate", a.Parent, a.Sub, "24", v)], []);
    }

    /// <summary>Mẫu báo cáo hợp nhất: B01 thêm lợi thế thương mại (269) vào 260, lợi ích cổ đông không kiểm soát (429) vào 410; B02 thêm 61 / 62.</summary>
    public static List<FsLine> ConsolidatedTemplate(IReadOnlyList<FsLine> lines)
    {
        var r = new List<FsLine>();
        foreach (var l in lines)
        {
            if (l.Code == "260" && l.Formula is string f260 && !f260.Contains("[269]")) r.Add(l with { Formula = f260 + "+[269]" });
            else if (l.Code == "410" && l.Formula is string f410 && !f410.Contains("[429]")) r.Add(l with { Formula = f410 + "+[429]" });
            else if (l.Code == "30" && l.Formula is string f30 && f30.Contains("[25]") && !f30.Contains("[24]")) r.Add(l with { Formula = f30 + "+[24]" });
            else r.Add(l);
            if (l.Code == "262") r.Add(new("269", "3. Lợi thế thương mại", null, 2));
            if (l.Code == "422") r.Add(new("429", "11. Lợi ích cổ đông không kiểm soát", null, 2));
            if (l.Code == "23" && lines.Any(x => x.Code == "30" && x.Formula?.Contains("[25]") == true))
                r.Add(new("24", "8a. Phần lãi hoặc lỗ trong công ty liên doanh, liên kết", null, 0));
            if (l.Code == "60")
            {
                r.Add(new("61", "17.1 Lợi nhuận sau thuế của công ty mẹ", "[60]-[62]", 1));
                r.Add(new("62", "17.2 Lợi nhuận sau thuế của cổ đông không kiểm soát", null, 1));
            }
        }
        return r;
    }

    /// <summary>Gộp nhiều kết quả loại trừ (cộng delta theo chỉ tiêu).</summary>
    public static Result Merge(params IEnumerable<Result> parts)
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
