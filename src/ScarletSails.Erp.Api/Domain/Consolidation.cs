using System.Globalization;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Loại trừ giao dịch nội bộ khi tổng hợp báo cáo nhiều đơn vị (bản giản lược):
/// B01 — công nợ phải thu của đơn vị X với Y đối ứng công nợ phải trả của Y với X, loại trừ phần khớp;
/// B02 — doanh thu X bán cho Y đối ứng chi phí Y mua của X (theo TK ghi Nợ ở hoá đơn mua: giá vốn / bán hàng / quản lý / tài chính / khác),
/// lợi nhuận không đổi. Chưa loại trừ lãi nội bộ trong hàng tồn kho, tài sản cuối kỳ; phần mua ghi vào tài sản không loại trừ.
/// </summary>
public static partial class Consolidation
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Vnd(decimal v) => v.ToString("#,0", Vi);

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

    public static Result EliminateTrades(IEnumerable<Trade> sales, IEnumerable<Trade> purchases, IEnumerable<PurchaseMix> mix)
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
            var capital = parts.Where(x => x.Line is null).Sum(x => x.Amount);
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
