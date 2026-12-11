using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Phát sinh của một nhóm TK (3 số đầu) theo một mã (null = chưa gắn mã) trong kỳ.</summary>
public sealed record SegmentAmount(int? Segment, string Group, decimal Debit, decimal Credit);

/// <summary>Một dòng báo cáo lãi lỗ theo mã: giá trị từng mã (khoá null = chưa gắn mã) và tổng.</summary>
public sealed record SegmentLine(string Key, string Name, bool IsTotal, Dictionary<int, decimal> Values, decimal Unassigned, decimal Total);

public sealed record SegmentReport(List<SegmentLine> Lines, decimal CommonPool, string Basis, List<string> Notes);

/// <summary>
/// Lãi lỗ theo bộ phận / kênh / khu vực (mã thống kê): doanh thu, giá vốn, chi phí theo mã gắn trên bút toán; chi phí chung (phần chưa gắn mã của các
/// nhóm TK chọn) phân bổ cho các mã theo doanh thu thuần / lãi gộp / giá vốn / chia đều. Cột tổng luôn bằng báo cáo kết quả kinh doanh.
/// </summary>
public static class SegmentProfitRules
{
    /// <summary>Các khoản mục: TK (3 số đầu), dương = bên Có (thu nhập) hay bên Nợ (chi phí).</summary>
    public static readonly (string Key, string Name, string Group, bool Income)[] Items =
    [
        ("revenue", "Doanh thu bán hàng và cung cấp dịch vụ", "511", true),
        ("deduction", "Các khoản giảm trừ doanh thu", "521", false),
        ("cogs", "Giá vốn hàng bán", "632", false),
        ("fin_income", "Doanh thu hoạt động tài chính", "515", true),
        ("fin_cost", "Chi phí tài chính", "635", false),
        ("selling", "Chi phí bán hàng", "641", false),
        ("admin", "Chi phí quản lý doanh nghiệp", "642", false),
        ("other_income", "Thu nhập khác", "711", true),
        ("other_cost", "Chi phí khác", "811", false),
    ];

    public static readonly string[] Bases = ["revenue", "gross", "cogs", "equal", "none"];

    /// <param name="segments">Các mã lên cột (đã gộp theo cấp cần xem).</param>
    /// <param name="commonGroups">Nhóm TK chi phí chung (vd 641, 642) — phần chưa gắn mã được phân bổ.</param>
    public static SegmentReport Build(IEnumerable<SegmentAmount> amounts, IReadOnlyList<int> segments, string basis, IReadOnlyCollection<string> commonGroups)
    {
        if (!Bases.Contains(basis)) throw new ErpException("Tiêu thức phân bổ không hợp lệ.");
        var list = amounts.ToList();
        var notes = new List<string>();
        // Giá trị khoản mục theo mã: thu nhập = Có − Nợ, chi phí = Nợ − Có.
        decimal Val(int? seg, string group, bool income) => list.Where(a => a.Segment == seg && a.Group == group)
            .Sum(a => income ? a.Credit - a.Debit : a.Debit - a.Credit);
        var item = Items.ToDictionary(i => i.Key, i => (Seg: segments.ToDictionary(s => s, s => Val(s, i.Group, i.Income)), Un: Val(null, i.Group, i.Income)));

        // Chi phí chung = phần chưa gắn mã của các nhóm chọn; tiêu thức theo từng mã.
        var commonKeys = Items.Where(i => !i.Income && commonGroups.Contains(i.Group)).Select(i => i.Key).ToList();
        var pool = commonKeys.Sum(k => item[k].Un);
        decimal Net(int s) => item["revenue"].Seg[s] - item["deduction"].Seg[s];
        var weights = segments.ToDictionary(s => s, s => basis switch
        {
            "revenue" => Math.Max(0, Net(s)),
            "gross" => Math.Max(0, Net(s) - item["cogs"].Seg[s]),
            "cogs" => Math.Max(0, item["cogs"].Seg[s]),
            "equal" => Items.Any(i => item[i.Key].Seg[s] != 0) ? 1m : 0m,
            _ => 0m,
        });
        var alloc = Allocate(pool, weights);
        if (basis != "none" && pool != 0 && alloc.Values.Sum() == 0)
            notes.Add("Không mã nào có số liệu theo tiêu thức đã chọn — chi phí chung chưa phân bổ.");
        var allocated = alloc.Values.Sum();

        var lines = new List<SegmentLine>();
        SegmentLine Line(string key, string name, bool total, Func<int, decimal> seg, decimal un)
        {
            var values = segments.ToDictionary(s => s, seg);
            return new SegmentLine(key, name, total, values, un, values.Values.Sum() + un);
        }
        SegmentLine Of(string key) { var (k, n, _, _) = Items.First(i => i.Key == key); return Line(k, n, false, s => item[k].Seg[s], item[k].Un); }
        decimal U(string k) => item[k].Un;
        decimal S(string k, int s) => item[k].Seg[s];
        lines.Add(Of("revenue"));
        lines.Add(Of("deduction"));
        lines.Add(Line("net_revenue", "Doanh thu thuần", true, s => S("revenue", s) - S("deduction", s), U("revenue") - U("deduction")));
        lines.Add(Of("cogs"));
        lines.Add(Line("gross", "Lợi nhuận gộp", true, s => S("revenue", s) - S("deduction", s) - S("cogs", s), U("revenue") - U("deduction") - U("cogs")));
        foreach (var k in new[] { "fin_income", "fin_cost", "selling", "admin", "other_income", "other_cost" }) lines.Add(Of(k));
        decimal Direct(int? s) => Items.Sum(i => (i.Income ? 1 : -1) * (s is int x ? item[i.Key].Seg[x] : item[i.Key].Un));
        lines.Add(Line("direct", "Lợi nhuận trực tiếp (trước phân bổ chi phí chung)", true, s => Direct(s), Direct(null)));
        // Phân bổ: mã nhận phần chi phí chung, cột chưa gắn mã trừ đi đúng phần đã phân bổ → tổng không đổi.
        lines.Add(Line("allocated", "Chi phí chung phân bổ", false, s => alloc.GetValueOrDefault(s), -allocated));
        lines.Add(Line("profit", "Lợi nhuận sau phân bổ (trước thuế)", true, s => Direct(s) - alloc.GetValueOrDefault(s), Direct(null) + allocated));
        return new SegmentReport(lines, pool, basis, notes);
    }

    /// <summary>Chia số tiền theo trọng số (làm tròn đồng); phần lệch làm tròn vào mã trọng số lớn nhất. Tổng trọng số 0 → không chia.</summary>
    public static Dictionary<int, decimal> Allocate(decimal amount, IReadOnlyDictionary<int, decimal> weights)
    {
        var total = weights.Values.Sum();
        if (amount == 0 || total <= 0) return [];
        var r = weights.Where(w => w.Value > 0).ToDictionary(w => w.Key, w => decimal.Round(amount * w.Value / total, 0, MidpointRounding.AwayFromZero));
        var diff = amount - r.Values.Sum();
        if (diff != 0) r[weights.Where(w => w.Value > 0).OrderByDescending(w => w.Value).ThenBy(w => w.Key).First().Key] += diff;
        return r;
    }
}
