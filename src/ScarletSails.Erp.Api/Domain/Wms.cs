using System.Globalization;
using System.IO.Compression;
using System.Text;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Vị trí đang xét khi gợi ý cất hàng: khu (loại), thứ tự đi, sức chứa (null = không giới hạn), tổng đang chứa, số đang chứa theo mặt hàng.</summary>
public sealed record WmsBin(int Id, string Code, string? ZoneKind, int? WalkSeq, decimal? Capacity, decimal Total, IReadOnlyDictionary<int, decimal> Items)
{
    public decimal? Free => Capacity is decimal c ? c - Total : null;
    public bool Fits(decimal qty) => Free is not decimal f || f >= qty;
}

/// <summary>Dòng đơn mua còn phải nhận (theo đơn vị cơ bản), theo thứ tự dòng.</summary>
public sealed record WmsOrderLine(long Id, int ItemId, decimal Ordered, decimal Received);

/// <summary>Quản lý kho theo việc (307): quy tắc gợi ý vị trí cất, chia số nhận vào dòng đơn, mức nhận vượt cho phép.</summary>
public static class WmsRules
{
    public static readonly string[] RuleCodes = ["fixed", "same", "empty"];
    public static readonly Dictionary<string, string> RuleNames = new() { ["fixed"] = "ô cố định của mặt hàng", ["same"] = "ô đang chứa cùng mặt hàng còn chỗ", ["empty"] = "ô trống" };
    public static readonly Dictionary<string, string> ZoneKinds = new()
    {
        ["receiving"] = "Nhận hàng", ["storage"] = "Cất trữ", ["picking"] = "Soạn lẻ", ["qc"] = "Chờ kiểm", ["shipping"] = "Giao hàng", ["damaged"] = "Hàng hỏng",
    };

    /// <summary>Khu được cất hàng vào: cất trữ, soạn lẻ, hoặc vị trí chưa gắn khu.</summary>
    public static bool PutawayZone(string? kind) => kind is null or "storage" or "picking";

    /// <summary>Chuẩn hoá chuỗi quy tắc "fixed,same,empty": ít nhất một, không trùng, chỉ mã đã biết.</summary>
    public static string NormalizeRules(string? rules)
    {
        var list = (rules ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(r => r.ToLowerInvariant()).ToList();
        if (list.Count == 0) throw new ErpException("Chọn ít nhất một quy tắc gợi ý vị trí cất.");
        if (list.Any(r => !RuleCodes.Contains(r))) throw new ErpException("Quy tắc gợi ý vị trí cất: fixed (ô cố định), same (ô cùng mặt hàng), empty (ô trống).");
        if (list.Distinct().Count() != list.Count) throw new ErpException("Quy tắc gợi ý vị trí cất bị trùng.");
        return string.Join(',', list);
    }

    /// <summary>
    /// Gợi ý vị trí cất <paramref name="qty"/> mặt hàng theo thứ tự quy tắc: ô cố định còn đủ chỗ → ô đang chứa cùng mặt hàng còn đủ chỗ (ô chứa nhiều hàng đó trước,
    /// rồi theo thứ tự đi) → ô trống đủ sức chứa (khu cất trữ trước khu soạn lẻ, rồi theo thứ tự đi). Chỉ xét ô ở khu được cất (<see cref="PutawayZone"/>),
    /// bỏ ô nhận hàng. Không ô nào chứa đủ → null (nhân viên tự chọn, có thể chia nhiều ô).
    /// </summary>
    public static WmsBin? Suggest(IEnumerable<string> rules, int itemId, decimal qty, int? fixedBinId, int? receivingBinId, IReadOnlyList<WmsBin> bins)
    {
        var cand = bins.Where(b => b.Id != receivingBinId && PutawayZone(b.ZoneKind)).ToList();
        static int Seq(WmsBin b) => b.WalkSeq ?? int.MaxValue;
        foreach (var rule in rules)
        {
            var hit = rule switch
            {
                "fixed" => cand.FirstOrDefault(b => b.Id == fixedBinId && b.Fits(qty)),
                "same" => cand.Where(b => b.Items.GetValueOrDefault(itemId) > 0 && b.Fits(qty))
                    .OrderByDescending(b => b.Items[itemId]).ThenBy(Seq).ThenBy(b => b.Code, StringComparer.Ordinal).FirstOrDefault(),
                "empty" => cand.Where(b => b.Total <= 0 && b.Fits(qty) && b.Id != fixedBinId)
                    .OrderBy(b => b.ZoneKind == "picking" ? 1 : 0).ThenBy(Seq).ThenBy(b => b.Code, StringComparer.Ordinal).FirstOrDefault(),
                _ => null,
            };
            if (hit is not null) return hit;
        }
        return null;
    }

    /// <summary>Ghi nhận số vừa gợi ý vào ô (gợi ý cho việc sau không dùng lại chỗ đã hứa).</summary>
    public static WmsBin Add(WmsBin b, int itemId, decimal qty)
    {
        var items = new Dictionary<int, decimal>(b.Items) { [itemId] = b.Items.GetValueOrDefault(itemId) + qty };
        return b with { Total = b.Total + qty, Items = items };
    }

    /// <summary>
    /// Chia số nhận từng mặt hàng (đơn vị cơ bản) vào các dòng đơn mua của mặt hàng đó theo thứ tự dòng: dòng nào còn phải nhận thì lấp trước;
    /// phần nhận vượt (trong mức cho phép) cộng vào dòng cuối của mặt hàng. Mặt hàng không có trên đơn → lỗi.
    /// </summary>
    public static List<(long LineId, decimal Qty)> Allocate(IReadOnlyList<WmsOrderLine> lines, int itemId, decimal qty)
    {
        var mine = lines.Where(l => l.ItemId == itemId).ToList();
        if (mine.Count == 0) throw new ErpException("Mặt hàng không có trên đơn mua.");
        var result = new List<(long, decimal)>();
        var left = qty;
        foreach (var l in mine)
        {
            if (left <= 0) break;
            var open = Math.Max(0, l.Ordered - l.Received);
            if (open <= 0) continue;
            var take = Math.Min(open, left);
            result.Add((l.Id, take));
            left -= take;
        }
        if (left > 0)
        {
            var last = mine[^1].Id;
            var i = result.FindIndex(x => x.Item1 == last);
            if (i >= 0) result[i] = (last, result[i].Item2 + left);
            else result.Add((last, left));
        }
        return result;
    }

    /// <summary>Số nhận tối đa của mặt hàng trên đơn: tổng đặt × (1 + mức cho phép %) − đã nhận.</summary>
    public static decimal MaxReceivable(IReadOnlyList<WmsOrderLine> lines, int itemId, decimal tolerancePercent)
    {
        var mine = lines.Where(l => l.ItemId == itemId).ToList();
        var ordered = mine.Sum(l => l.Ordered);
        return decimal.Round(ordered * (1 + tolerancePercent / 100m), 3) - mine.Sum(l => l.Received);
    }
}

/// <summary>Lô còn trong kho để gợi ý khi soạn: số còn (đã trừ phần đang giữ cho phiếu soạn khác), hạn dùng, ngày nhập đầu tiên.</summary>
public sealed record WmsLot(string LotNo, DateTime? Expiry, DateTime? FirstIn, decimal Available);

/// <summary>Soạn hàng (đợt 2): chọn vị trí lấy, gợi ý lô, thứ tự đi.</summary>
public static class WmsPicking
{
    /// <summary>Khu được lấy hàng để soạn: soạn lẻ, cất trữ, vị trí chưa gắn khu (không lấy ở nhận hàng, chờ kiểm, giao hàng, hàng hỏng).</summary>
    public static bool PickZone(string? kind) => kind is null or "storage" or "picking";

    /// <summary>
    /// Chọn vị trí lấy <paramref name="qty"/> mặt hàng: chỉ ô ở khu được lấy, còn hàng sau khi trừ phần đã giữ cho việc soạn khác (<paramref name="reserved"/>).
    /// Thứ tự: khu soạn lẻ trước khu cất trữ; ô một mình đủ số trước (ít ô phải đi); rồi theo thứ tự đi. Lấy lần lượt tới đủ; thiếu thì trả phần lấy được.
    /// </summary>
    public static List<(WmsBin Bin, decimal Qty)> Bins(int itemId, decimal qty, IReadOnlyList<WmsBin> bins, IReadOnlyDictionary<int, decimal> reserved, ISet<int>? exclude = null,
        Func<string?, bool>? zone = null)
    {
        decimal Avail(WmsBin b) => b.Items.GetValueOrDefault(itemId) - reserved.GetValueOrDefault(b.Id);
        var cand = bins.Where(b => (zone ?? PickZone)(b.ZoneKind) && (exclude is null || !exclude.Contains(b.Id)) && Avail(b) > 0)
            .OrderBy(b => b.ZoneKind == "picking" ? 0 : 1).ThenBy(b => Avail(b) >= qty ? 0 : 1).ThenBy(b => b.WalkSeq ?? int.MaxValue)
            .ThenBy(b => b.Code, StringComparer.Ordinal).ToList();
        var result = new List<(WmsBin, decimal)>();
        var left = qty;
        foreach (var b in cand)
        {
            if (left <= 0) break;
            var take = Math.Min(Avail(b), left);
            result.Add((b, take));
            left -= take;
        }
        return result;
    }

    /// <summary>
    /// Gợi ý lô: hạn dùng sớm trước (lô không có hạn dùng sau cùng), cùng hạn thì nhập trước xuất trước. <paramref name="blockExpired"/>: bỏ lô đã hết hạn
    /// tính đến <paramref name="asOf"/> (hàng bán). Trả lần lượt (lô, số) tới đủ <paramref name="qty"/>; thiếu thì trả phần có.
    /// </summary>
    public static List<(WmsLot Lot, decimal Qty)> Lots(IEnumerable<WmsLot> lots, decimal qty, DateTime asOf, bool blockExpired)
    {
        var result = new List<(WmsLot, decimal)>();
        var left = qty;
        foreach (var l in lots.Where(l => l.Available > 0 && !(blockExpired && l.Expiry is DateTime e && e.Date < asOf.Date))
                     .OrderBy(l => l.Expiry ?? DateTime.MaxValue).ThenBy(l => l.FirstIn ?? DateTime.MaxValue).ThenBy(l => l.LotNo, StringComparer.Ordinal))
        {
            if (left <= 0) break;
            var take = Math.Min(l.Available, left);
            result.Add((l, take));
            left -= take;
        }
        return result;
    }

    /// <summary>Thứ tự đi khi soạn một lượt: theo thứ tự đi của vị trí lấy, rồi mã vị trí; cùng vị trí thì theo phiếu soạn.</summary>
    public static IEnumerable<T> Route<T>(IEnumerable<T> tasks, Func<T, int?> walkSeq, Func<T, string?> binCode, Func<T, int> pickId)
        => tasks.OrderBy(t => walkSeq(t) ?? int.MaxValue).ThenBy(t => binCode(t) ?? "", StringComparer.Ordinal).ThenBy(pickId);
}

/// <summary>Bổ sung ô cố định (đợt 3): khi nào bổ sung, bổ sung bao nhiêu, lấy ở đâu.</summary>
public static class WmsReplenish
{
    /// <summary>Khu lấy hàng để bổ sung: cất trữ hoặc vị trí chưa gắn khu (không lấy ở ô soạn lẻ khác, nhận hàng, chờ kiểm, giao hàng, hàng hỏng).</summary>
    public static bool SourceZone(string? kind) => kind is null or "storage";

    /// <summary>
    /// Số cần bổ sung cho ô cố định: tồn dự kiến = tồn ô − phần đang chờ soạn ở ô − số vừa báo thiếu ở ô + việc bổ sung đang mở tới ô.
    /// Dưới mức tối thiểu (hoặc <paramref name="force"/> — vừa báo thiếu ở ô) thì bổ sung tới mức tối đa; không thì 0.
    /// </summary>
    public static decimal Need(decimal min, decimal max, decimal binQty, decimal pickReserved, decimal openRepl, decimal shorted, bool force)
    {
        var projected = binQty - pickReserved - shorted + openRepl;
        if (projected >= max || (projected >= min && !force)) return 0;
        return max - projected;
    }

    /// <summary>Chọn ô lấy hàng bổ sung: khu cất trữ, trừ ô cố định đích và ô loại trừ, còn hàng sau phần đã giữ; ô một mình đủ số trước, rồi thứ tự đi.</summary>
    public static List<(WmsBin Bin, decimal Qty)> Sources(int itemId, decimal qty, IReadOnlyList<WmsBin> bins, IReadOnlyDictionary<int, decimal> reserved, int toBinId, ISet<int>? exclude)
    {
        var ex = new HashSet<int>(exclude ?? new HashSet<int>()) { toBinId };
        return WmsPicking.Bins(itemId, qty, bins, reserved, ex, SourceZone);
    }
}

/// <summary>Kết quả đọc chuỗi GS1 (mã GS1-128, GS1 DataMatrix / QR): mã sản phẩm GTIN-14, số lô, hạn dùng, serial, số lượng, mã thùng SSCC.</summary>
public sealed record Gs1Data(string? Gtin, string? Lot, DateTime? Expiry, string? Serial, decimal? Count, string? Sscc);

/// <summary>Đọc chuỗi dữ liệu GS1 trên nhãn nhà cung cấp — dạng có ngoặc "(01)…(10)…" hoặc dạng máy quét gửi (tiền tố ]C1 / ]d2 / ]Q3, ký tự GS ngăn trường độ dài thay đổi).</summary>
public static class Gs1
{
    private const char GroupSeparator = '\u001d';

    /// <summary>Độ dài cố định theo AI (không có = độ dài thay đổi, tối đa theo bảng Variable).</summary>
    private static readonly Dictionary<string, int> Fixed = new() { ["00"] = 18, ["01"] = 14, ["02"] = 14, ["11"] = 6, ["12"] = 6, ["13"] = 6, ["15"] = 6, ["16"] = 6, ["17"] = 6 };
    private static readonly Dictionary<string, int> Variable = new() { ["10"] = 20, ["21"] = 20, ["30"] = 8, ["37"] = 8, ["240"] = 30, ["241"] = 30, ["90"] = 30 };

    public static bool LooksLike(string raw)
    {
        var s = raw.Trim();
        return s.StartsWith("]C1", StringComparison.Ordinal) || s.StartsWith("]d2", StringComparison.Ordinal) || s.StartsWith("]Q3", StringComparison.Ordinal)
            || s.Contains(GroupSeparator) || s.StartsWith("(0", StringComparison.Ordinal) || s.StartsWith("(1", StringComparison.Ordinal)
            || (s.Length >= 16 && (s.StartsWith("01", StringComparison.Ordinal) || s.StartsWith("02", StringComparison.Ordinal)) && s[2..16].All(char.IsAsciiDigit) && s.Length > 16);
    }

    /// <summary>Đọc các trường đã biết; gặp AI không biết thì dừng ở đó. Không đọc được trường nào → null.</summary>
    public static Gs1Data? Parse(string raw)
    {
        var s = raw.Trim();
        foreach (var p in new[] { "]C1", "]d2", "]Q3" }) if (s.StartsWith(p, StringComparison.Ordinal)) s = s[3..];
        var fields = s.StartsWith('(') ? Bracketed(s) : Plain(s);
        if (fields.Count == 0) return null;
        string? F(string ai) => fields.FirstOrDefault(f => f.Ai == ai).Value;
        var gtin = F("01") ?? F("02");
        if (gtin is not null && (gtin.Length != 14 || !gtin.All(char.IsAsciiDigit) || !Gtin.Valid(gtin))) gtin = null;
        var count = F("37") ?? F("30");
        return new Gs1Data(gtin, F("10"), Date(F("17") ?? F("15")), F("21"),
            count is not null && decimal.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var c) ? c : null, F("00"));
    }

    private static List<(string Ai, string Value)> Bracketed(string s)
    {
        var list = new List<(string, string)>();
        var i = 0;
        while (i < s.Length && s[i] == '(')
        {
            var close = s.IndexOf(')', i);
            if (close < 0) break;
            var ai = s[(i + 1)..close];
            var next = s.IndexOf('(', close);
            var val = next < 0 ? s[(close + 1)..] : s[(close + 1)..next];
            list.Add((ai, val));
            if (next < 0) break;
            i = next;
        }
        return list;
    }

    private static List<(string Ai, string Value)> Plain(string s)
    {
        var list = new List<(string, string)>();
        var i = 0;
        while (i < s.Length)
        {
            if (s[i] == GroupSeparator) { i++; continue; }
            string? ai = null;
            foreach (var len in new[] { 2, 3 })
                if (i + len <= s.Length && (Fixed.ContainsKey(s.Substring(i, len)) || Variable.ContainsKey(s.Substring(i, len)))) { ai = s.Substring(i, len); break; }
            if (ai is null) break;
            i += ai.Length;
            if (Fixed.TryGetValue(ai, out var n))
            {
                if (i + n > s.Length) break;
                list.Add((ai, s.Substring(i, n)));
                i += n;
            }
            else
            {
                var end = s.IndexOf(GroupSeparator, i);
                var max = Variable[ai];
                var stop = end < 0 ? s.Length : end;
                if (stop - i > max) stop = i + max;
                list.Add((ai, s[i..stop]));
                i = stop;
            }
        }
        return list;
    }

    /// <summary>YYMMDD; ngày 00 = ngày cuối tháng (quy ước GS1).</summary>
    private static DateTime? Date(string? v)
    {
        if (v is null || v.Length != 6 || !v.All(char.IsAsciiDigit)) return null;
        int y = 2000 + int.Parse(v[..2], CultureInfo.InvariantCulture), m = int.Parse(v[2..4], CultureInfo.InvariantCulture), d = int.Parse(v[4..], CultureInfo.InvariantCulture);
        if (m is < 1 or > 12) return null;
        if (d == 0) d = DateTime.DaysInMonth(y, m);
        return d <= DateTime.DaysInMonth(y, m) ? new DateTime(y, m, d) : null;
    }
}

/// <summary>Mã GTIN (8, 12, 13, 14 chữ số): kiểm số kiểm tra, đưa về 14 chữ số.</summary>
public static class Gtin
{
    public static bool Valid(string? code)
    {
        if (code is null || code.Length is not (8 or 12 or 13 or 14) || !code.All(char.IsAsciiDigit)) return false;
        var sum = 0;
        for (var i = 0; i < code.Length - 1; i++)
        {
            var d = code[code.Length - 2 - i] - '0';
            sum += i % 2 == 0 ? d * 3 : d;
        }
        return (10 - sum % 10) % 10 == code[^1] - '0';
    }

    public static string? To14(string? code) => Valid(code) ? code!.PadLeft(14, '0') : null;
}

/// <summary>Mã vạch Code 128 (gồm GS1-128: ký tự FNC1 đầu mã và sau trường độ dài thay đổi). Trả độ rộng các vạch / khoảng (mô-đun), bắt đầu bằng vạch.</summary>
public static class Code128
{
    /// <summary>Bảng 107 mẫu (giá trị 0–105 và Stop 106): độ rộng vạch, khoảng xen kẽ.</summary>
    internal static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];

    private const int StartB = 104, StartC = 105, CodeB = 100, CodeC = 99, Fnc1 = 102, Stop = 106;

    /// <summary>
    /// Mã hoá thành dãy giá trị ký tự (gồm Start, kiểm tra, Stop). <paramref name="parts"/>: các đoạn; GS1 = true thì thêm FNC1 đầu mã và FNC1 sau mỗi đoạn
    /// có cờ Separator (trường độ dài thay đổi không phải trường cuối). Dãy số chẵn ≥ 4 chữ số dùng bộ C, còn lại bộ B (ASCII 32–126).
    /// </summary>
    public static List<int> Values(IReadOnlyList<(string Text, bool Separator)> parts, bool gs1)
    {
        // Ký tự: -1 = FNC1, còn lại mã ASCII.
        var data = new List<int>();
        if (gs1) data.Add(-1);
        foreach (var (text, sep) in parts)
        {
            foreach (var ch in text)
            {
                if (ch < 32 || ch > 126) throw new ErpException("Mã vạch Code 128 chỉ gồm ký tự ASCII in được.");
                data.Add(ch);
            }
            if (gs1 && sep) data.Add(-1);
        }
        if (data.Count == 0 || data.All(c => c == -1)) throw new ErpException("Mã vạch trống.");
        int Run(int from) { var n = 0; while (from + n < data.Count && data[from + n] is >= '0' and <= '9') n++; return n; }
        var firstData = data.FindIndex(c => c != -1);
        var lead = Run(firstData);
        var set = lead % 2 == 0 && (lead >= 4 || gs1 && lead >= 2) ? 'C' : 'B';
        var values = new List<int> { set == 'C' ? StartC : StartB };
        var i = 0;
        while (i < data.Count)
        {
            if (data[i] == -1) { values.Add(Fnc1); i++; continue; }
            var run = Run(i);
            if (set == 'C')
            {
                if (run >= 2) { values.Add((data[i] - '0') * 10 + data[i + 1] - '0'); i += 2; continue; }
                values.Add(CodeB); set = 'B';
                continue;
            }
            // Bộ B: dãy số từ 4 chữ số chuyển sang C (dãy lẻ: chữ số đầu ghi ở B).
            if (run >= 4 && run % 2 == 0) { values.Add(CodeC); set = 'C'; continue; }
            values.Add(data[i] - 32);
            i++;
        }
        var check = values[0];
        for (var k = 1; k < values.Count; k++) check += values[k] * k;
        values.Add(check % 103);
        values.Add(Stop);
        return values;
    }

    /// <summary>Độ rộng mô-đun của cả mã (gồm khoảng lặng 10 mô-đun hai đầu không tính ở đây).</summary>
    public static List<int> Widths(IReadOnlyList<int> values) => [.. values.SelectMany(v => Patterns[v].Select(c => c - '0'))];

    /// <summary>
    /// Mã GS1-128 từ các cặp (AI, giá trị): AI có độ dài thay đổi (10, 21…) không phải cuối thì thêm FNC1 ngăn trường. Trả cả dòng chữ dưới mã dạng "(01)…(10)…".
    /// </summary>
    public static (List<int> Values, string Text) Gs1(IReadOnlyList<(string Ai, string Value)> fields)
    {
        var fixedAi = new HashSet<string> { "00", "01", "02", "11", "12", "13", "15", "16", "17" };
        var parts = fields.Select((f, i) => (f.Ai + f.Value, !fixedAi.Contains(f.Ai) && i < fields.Count - 1)).ToList();
        return (Values(parts, true), string.Concat(fields.Select(f => $"({f.Ai}){f.Value}")));
    }

    /// <summary>Ảnh PNG đen trắng của mã (khoảng lặng 10 mô-đun mỗi bên).</summary>
    public static byte[] Png(IReadOnlyList<int> widths, int module = 3, int height = 90)
    {
        var total = (widths.Sum() + 20) * module;
        var row = new bool[total];
        var x = 10 * module;
        for (var k = 0; k < widths.Count; k++)
        {
            var w = widths[k] * module;
            if (k % 2 == 0) for (var j = 0; j < w; j++) row[x + j] = true;
            x += w;
        }
        return PngWriter.Gray(total, height, (px, _) => row[px] ? (byte)0 : (byte)255);
    }
}

/// <summary>Ghi ảnh PNG xám 8 bit tối giản (không cần thư viện ảnh).</summary>
public static class PngWriter
{
    private static readonly uint[] Crc = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static byte[] Gray(int width, int height, Func<int, int, byte> pixel)
    {
        using var raw = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (var x = 0; x < width; x++) raw.WriteByte(pixel(x, y));
        }
        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(zs);
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var ihdr = new byte[13];
        Be(ihdr, 0, (uint)width); Be(ihdr, 4, (uint)height);
        ihdr[8] = 8; ihdr[9] = 0; // 8 bit, xám
        Chunk(png, "IHDR", ihdr);
        Chunk(png, "IDAT", z.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Be(byte[] b, int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        Be(len, 0, (uint)data.Length);
        s.Write(len);
        var t = Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        var c = 0xFFFFFFFFu;
        foreach (var b in t.Concat(data)) c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
        var crc = new byte[4];
        Be(crc, 0, c ^ 0xFFFFFFFFu);
        s.Write(crc);
    }
}

/// <summary>Mã quét nội bộ in trên nhãn: vị trí "LOC:mã", mặt hàng "ITEM:mã", lô "LOT:mã hàng|số lô|yyyy-MM-dd".</summary>
public static class WmsCodes
{
    public static string Bin(string code) => $"LOC:{code}";
    public static string Item(string code) => $"ITEM:{code}";
    public static string Lot(string itemCode, string lot, DateTime? expiry) => $"LOT:{itemCode}|{lot}|{expiry?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    public static (string Kind, string Code, string? Lot, DateTime? Expiry)? Parse(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("LOC:", StringComparison.OrdinalIgnoreCase)) return ("bin", s[4..].Trim(), null, null);
        if (s.StartsWith("ITEM:", StringComparison.OrdinalIgnoreCase)) return ("item", s[5..].Trim(), null, null);
        if (s.StartsWith("LOT:", StringComparison.OrdinalIgnoreCase))
        {
            var p = s[4..].Split('|');
            if (p.Length < 2 || p[0].Trim().Length == 0 || p[1].Trim().Length == 0) return null;
            DateTime? exp = p.Length > 2 && DateTime.TryParseExact(p[2].Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            return ("lot", p[0].Trim(), p[1].Trim(), exp);
        }
        return null;
    }
}
