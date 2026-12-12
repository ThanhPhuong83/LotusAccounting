using System.Globalization;
using System.Text;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Giao dịch nội bộ giữa các đơn vị (167). Quan hệ 'branch': cấp trên (A) – đơn vị trực thuộc hạch toán phụ thuộc (B), TK 136 / 336 theo Thông tư
/// 99/2025/TT-BTC (136 / 336 chỉ dùng trong nội bộ một doanh nghiệp). Quan hệ 'group': hai công ty cùng tập đoàn — 131 / 331, 1388 / 3388, 128 / 341.
/// Chứng từ ghi sổ của một bên có đối tượng đại diện bên kia trên TK nội bộ → phiếu kế toán đối ứng ở bên kia: TK nội bộ theo bảng ánh xạ TK, TK đối
/// ứng theo bảng ánh xạ TK đối ứng (không khớp: cùng số TK nếu bên kia có TK chi tiết đó). Bảng mặc định là gợi ý — kế toán bên nhận xem lại TK trên
/// phiếu nháp trước khi ghi sổ.
/// </summary>
public static class IntraGroup
{
    public static readonly Dictionary<string, string> Kinds = new()
    {
        ["branch"] = "Cấp trên – đơn vị trực thuộc hạch toán phụ thuộc (136 / 336)",
        ["group"] = "Công ty cùng tập đoàn (131 / 331, 1388 / 3388, 128 / 341)",
    };

    public static readonly Dictionary<string, string> States = new()
    {
        ["ok"] = "Đã khớp",
        ["pending"] = "Chưa lập đối ứng",
        ["error"] = "Chưa lập được",
        ["changed"] = "Chứng từ gốc đã đổi",
        ["source_deleted"] = "Chứng từ gốc đã huỷ",
        ["target_deleted"] = "Phiếu đối ứng đã bị xoá",
        ["ignored"] = "Bỏ qua",
    };

    /// <summary>Cặp TK bù trừ 136 / 336 theo nội dung (khoản phải thu và phải trả nội bộ cùng một đơn vị).</summary>
    public static readonly (string Receivable, string Payable)[] OffsetPairs = [("1368", "3368"), ("1362", "3362"), ("1363", "3363")];

    /// <summary>Dòng ánh xạ. Dir (chỉ bảng TK đối ứng): vế của TK nguồn trên chứng từ gốc 'd' Nợ / 'c' Có / '*' cả hai.</summary>
    public sealed record MapRow(string Side, string Prefix, string Target, string Dir = "*");

    public static readonly string[] Dirs = ["d", "c", "*"];

    /// <summary>Ánh xạ TK nội bộ mặc định. Branch: vốn cấp 1361 ↔ <paramref name="capitalAccount"/> (3361 hoặc 411x tuỳ cơ chế phân cấp).</summary>
    public static List<MapRow> DefaultAccountMap(string kind, string? capitalAccount)
    {
        var list = new List<MapRow>();
        void Both(string x, string y)
        {
            list.Add(new("a", x, y));
            list.Add(new("b", x, y));
        }
        if (kind == "branch")
        {
            var cap = string.IsNullOrWhiteSpace(capitalAccount) ? "3361" : capitalAccount.Trim();
            list.Add(new("a", "1361", cap));
            list.Add(new("b", cap, "1361"));
            Both("1368", "3368");
            Both("3368", "1368");
            Both("1362", "3362");
            Both("3362", "1362");
            Both("1363", "3363");
            Both("3363", "1363");
        }
        else
        {
            Both("131", "331");
            Both("331", "131");
            Both("1388", "3388");
            Both("3388", "1388");
            Both("1283", "3411");
            Both("3411", "1283");
        }
        return list;
    }

    /// <summary>
    /// Ánh xạ TK đối ứng mặc định (gợi ý, sửa được): bên bán ghi Có doanh thu / thuế đầu ra / thu nhập → bên mua ghi Nợ hàng / chi phí / thuế đầu vào / chi phí;
    /// bên mua ghi Nợ hàng / thuế đầu vào / chi phí → bên bán ghi Có doanh thu / thuế đầu ra / thu nhập. TK không có trong bảng: cùng số TK (chuyển tiền, chuyển hàng
    /// nội bộ: Có 156 bên giao → Nợ 156 bên nhận).
    /// </summary>
    public static List<MapRow> DefaultContraMap()
    {
        var list = new List<MapRow>();
        foreach (var (x, dir, y) in new[]
                 {
                     ("5111", "c", "1561"), ("5113", "c", "6428"), ("3331", "c", "1331"), ("515", "c", "635"), ("711", "c", "811"),
                     ("156", "d", "5111"), ("1331", "d", "33311"), ("1332", "d", "33311"), ("635", "d", "515"), ("811", "d", "711"),
                 })
        {
            list.Add(new("a", x, y, dir));
            list.Add(new("b", x, y, dir));
        }
        return list;
    }

    /// <summary>Đích của TK theo đầu TK dài nhất của bên <paramref name="side"/>; null = không khớp. <paramref name="dir"/>: vế của TK trên chứng từ gốc
    /// ('d' / 'c'; null = mọi dòng) — dòng cùng chiều được ưu tiên hơn dòng '*' cùng độ dài.</summary>
    public static string? Resolve(IEnumerable<MapRow> rows, string side, string account, string? dir = null)
        => rows.Where(r => r.Side == side && account.StartsWith(r.Prefix, StringComparison.Ordinal) && (dir is null || r.Dir == "*" || r.Dir == dir))
            .OrderByDescending(r => r.Prefix.Length).ThenBy(r => r.Dir == "*" ? 1 : 0).Select(r => r.Target).FirstOrDefault();

    public static string Other(string side) => side == "a" ? "b" : "a";

    /// <summary>Dòng chứng từ nguồn (đã ghi sổ). PartnerId = đối tượng dòng ‖ đối tượng đầu chứng từ.</summary>
    public sealed record SrcLine(int LineNo, string Debit, string Credit, decimal Amount, decimal AmountVnd, int? PartnerId, string? Description);

    public sealed record TgtLine(string Debit, string Credit, decimal Amount, decimal AmountVnd, string? Description, int SourceLine);

    /// <summary>Dòng nguồn có đối tượng nội bộ và ít nhất một vế là TK nội bộ.</summary>
    public static List<SrcLine> Qualifying(IEnumerable<SrcLine> lines, int partnerId, IReadOnlyList<MapRow> accountMap, string side)
        => lines.Where(l => l.PartnerId == partnerId && (Resolve(accountMap, side, l.Debit) is not null || Resolve(accountMap, side, l.Credit) is not null))
            .OrderBy(l => l.LineNo).ToList();

    /// <summary>
    /// Dòng phiếu đối ứng: vế nội bộ đổi sang TK bên kia và đảo chiều; vế kia theo ánh xạ TK đối ứng, không khớp thì cùng số TK nếu bên kia có TK chi
    /// tiết đó (<paramref name="targetDetail"/>). Hai vế đều nội bộ: Nợ đích(Có nguồn) / Có đích(Nợ nguồn). Lỗi trả về theo từng dòng.
    /// </summary>
    public static (List<TgtLine> Lines, List<string> Errors) Build(IEnumerable<SrcLine> qualifying, string side, IReadOnlyList<MapRow> accountMap,
        IReadOnlyList<MapRow> contraMap, Func<string, bool> targetDetail)
    {
        var lines = new List<TgtLine>();
        var errors = new List<string>();
        foreach (var l in qualifying)
        {
            var d = Resolve(accountMap, side, l.Debit);
            var c = Resolve(accountMap, side, l.Credit);
            string? contra(string account, string dir) => Resolve(contraMap, side, account, dir) ?? (targetDetail(account) ? account : null);
            string? debit, credit;
            if (d is not null && c is not null) { debit = c; credit = d; }
            else if (d is not null) { credit = d; debit = contra(l.Credit, "c"); }
            else { debit = c; credit = contra(l.Debit, "d"); }
            if (debit is null || credit is null)
            {
                var src = d is not null ? l.Credit : l.Debit;
                errors.Add($"Dòng {l.LineNo}: chưa xác định TK đối ứng bên kia cho TK {src} — thêm vào bảng ánh xạ TK đối ứng.");
                continue;
            }
            foreach (var a in new[] { debit, credit }.Where(a => !targetDetail(a)).Distinct())
                errors.Add($"Dòng {l.LineNo}: đơn vị bên kia không có TK chi tiết {a}.");
            lines.Add(new(debit, credit, l.Amount, l.AmountVnd, l.Description, l.LineNo));
        }
        return (lines, errors);
    }

    /// <summary>Chữ ký phần nội bộ của chứng từ nguồn: đổi ngày, loại tiền, tỷ giá, TK, số tiền, đối tượng → chữ ký đổi.</summary>
    public static string Signature(DateTime postingDate, string currency, decimal rate, IEnumerable<SrcLine> qualifying)
    {
        var sb = new StringBuilder();
        sb.Append(postingDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)).Append('|').Append(currency).Append('|')
          .Append(rate.ToString("0.####", CultureInfo.InvariantCulture));
        foreach (var l in qualifying.OrderBy(x => x.LineNo))
            sb.Append('|').Append(l.LineNo).Append(':').Append(l.Debit).Append('/').Append(l.Credit).Append(':')
              .Append(l.Amount.ToString("0.##", CultureInfo.InvariantCulture)).Append(':').Append(l.AmountVnd.ToString("0.##", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>Số bù trừ trong sổ một bên: từng cặp TK phải thu / phải trả nội bộ, số nhỏ hơn giữa dư Nợ phải thu và dư Có phải trả.</summary>
    public static List<(string Receivable, string Payable, decimal Amount)> Offsets(IReadOnlyDictionary<string, decimal> balances)
    {
        var list = new List<(string, string, decimal)>();
        foreach (var (r, p) in OffsetPairs)
        {
            var recv = balances.Where(b => b.Key.StartsWith(r, StringComparison.Ordinal)).Sum(b => b.Value);
            var pay = -balances.Where(b => b.Key.StartsWith(p, StringComparison.Ordinal)).Sum(b => b.Value);
            var amt = Math.Min(recv, pay);
            if (amt > 0) list.Add((r, p, amt));
        }
        return list;
    }

    /// <summary>TK nội bộ của một bên: TK nguồn của bên đó và TK đích bên kia đổi sang bên đó.</summary>
    public static string[] IntraAccounts(IReadOnlyList<MapRow> accountMap, string side)
        => accountMap.Where(m => m.Side == side).Select(m => m.Prefix)
            .Concat(accountMap.Where(m => m.Side == Other(side)).Select(m => m.Target)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();

    public static bool InAny(string account, IEnumerable<string> prefixes) => prefixes.Any(p => account.StartsWith(p, StringComparison.Ordinal));

    public static string? ValidatePrefix(string? p)
        => string.IsNullOrWhiteSpace(p) || p.Trim().Length > 20 || !p.Trim().All(char.IsAsciiDigit) ? "TK phải là số tài khoản (chỉ chữ số)." : null;
}
