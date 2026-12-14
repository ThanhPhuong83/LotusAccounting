using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Kiểu giá trị một cột của báo cáo động cơ chung (web định dạng theo kiểu).</summary>
public enum EngineType { Text, Date, Money, Qty, Percent, Price }

/// <summary>
/// Chiều cộng nhóm: Key / Text là biểu thức trên cột của câu nguồn (SQL) hoặc tên khoá trong dòng (nguồn tính bằng C#).
/// Time = chiều tháng, khoá dạng "YYYY-MM" — so sánh kỳ dời khoá của kỳ so sánh đi số tháng chênh giữa hai kỳ để ghép đúng tháng (vd 03/2025 ↔ 03/2026).
/// </summary>
public sealed record EngineDim(string Code, string Label, string Key, string Text, string Empty, bool Time = false);

/// <summary>
/// Chỉ tiêu: Sum = biểu thức cộng trên cột nguồn (SQL) / tên khoá (C#); Calc = tính lại từ các chỉ tiêu đã cộng ở mọi dòng (tỷ lệ, giá bình quân, chênh lệch)
/// — không cộng tỷ lệ.
/// </summary>
public sealed record EngineMeasure(string Code, string Label, EngineType Type, string? Sum, Func<IReadOnlyDictionary<string, decimal>, decimal?>? Calc = null);

/// <summary>Cột chỉ có ở dòng chi tiết (ngày, số chứng từ, diễn giải…).</summary>
public sealed record EngineColumn(string Code, string Label, EngineType Type, string Expr);

/// <summary>Điều kiện lọc: partner / item / warehouse / job (id), account (đầu số tài khoản), select (giá trị trong Options).</summary>
public sealed record EngineFilter(string Code, string Label, string Kind, string Column, (string Value, string Label)[]? Options = null, string? Default = null,
    bool Required = false);

/// <summary>Kiểm tra dữ liệu trước khi xuất áp cho báo cáo (khai theo nguồn số liệu của báo cáo).</summary>
[Flags]
public enum EngineCheck
{
    None = 0,
    /// <summary>Chứng từ chưa ghi sổ trong kỳ (loại chứng từ theo DraftTypes, null = mọi loại).</summary>
    Drafts = 1,
    /// <summary>Giá xuất kho cần tính lại (giá vốn / giá trị xuất).</summary>
    Cost = 2,
    /// <summary>Tỷ giá ghi sổ cần tính lại (đơn vị dùng tỷ giá ghi sổ).</summary>
    FxBook = 4,
    /// <summary>Tháng trong kỳ chưa khoá sổ.</summary>
    Periods = 8,
    /// <summary>Mặt hàng tồn âm cuối kỳ.</summary>
    NegativeStock = 16,
    /// <summary>Tháng đã kết thúc chưa chạy khấu hao TSCĐ (Thực hiện cuối kỳ) trong khi còn TSCĐ phải trích.</summary>
    Depreciation = 32,
    /// <summary>Tháng đã kết thúc chưa chạy phân bổ CCDC trong khi còn CCDC phải phân bổ.</summary>
    Allocation = 64,
    /// <summary>Khấu hao / phân bổ xét từ tháng bắt đầu dùng phần mềm (báo cáo có hao mòn luỹ kế) thay vì chỉ các tháng trong kỳ.</summary>
    FromStart = 128,
    /// <summary>Giá trị tồn kho tại đến ngày lệch số dư sổ cái TK 15x (như kiểm tra khoá sổ, S11-DN).</summary>
    StockGl = 256,
    /// <summary>Dòng hạch toán trong kỳ vào TK theo dõi đối tượng mà thiếu đối tượng (như kiểm tra khoá sổ).</summary>
    PartnerGl = 512,
    /// <summary>Nguyên giá / hao mòn luỹ kế TSCĐ tại đến ngày lệch số dư sổ cái TK 211 / 212 / 213 / 217 / 214x.</summary>
    AssetGl = 1024,
    /// <summary>Doanh thu thuần hoá đơn bán − trả lại (đã ghi sổ) trong kỳ khác sổ cái 511 − 521 (lưu ý, không chặn).</summary>
    RevenueGl = 2048,
}

/// <summary>Doanh thu thuần trong kỳ: theo hoá đơn bán − trả lại (đã ghi sổ) và theo sổ cái (Có − Nợ 511, Nợ − Có 521, không gồm kết chuyển).</summary>
public sealed record EngineRevenueGap(decimal Report, decimal Ledger511, decimal Ledger521)
{
    public decimal Ledger => Ledger511 - Ledger521;
    public decimal Diff => Report - Ledger;
}

/// <summary>Dòng hạch toán thiếu đối tượng theo tài khoản: số dòng, tổng phát sinh Nợ + Có.</summary>
public sealed record EnginePartnerGap(string Account, int Count, decimal Amount);

public sealed record EngineReport(
    string Code, string Title, string Description, string Sql, EngineDim[] Dims, EngineMeasure[] Measures, EngineColumn[] Detail,
    string DetailOrder, string? DefaultGroup1, string? DefaultGroup2, bool DraftOption, EngineFilter[] Filters, string Note,
    Func<EngineLoadContext, Task<List<Dictionary<string, object?>>>>? Loader = null,
    EngineCheck Checks = EngineCheck.Drafts | EngineCheck.Periods, string[]? DraftTypes = null);

/// <summary>Số liệu thô cho kiểm tra trước khi xuất (đọc ở ReportEngineEndpoints.CheckFactsAsync).</summary>
public sealed record EngineCheckFacts(
    DateTime From, DateTime To, bool DraftIncluded, int Drafts, decimal DraftAmount, DateTime? CostDirtyFrom, int CostOuts, bool FxBook, DateTime? FxDirtyFrom,
    int FxStale, IReadOnlyList<DateTime> OpenMonths, int NegativeStock, string? NegativeSample,
    IReadOnlyList<DateTime>? DepMissing = null, IReadOnlyList<DateTime>? AllocMissing = null,
    IReadOnlyList<DateTime>? DepStale = null, IReadOnlyList<DateTime>? AllocStale = null,
    IReadOnlyList<CloseCheckGap>? StockGaps = null, IReadOnlyList<EnginePartnerGap>? PartnerGaps = null, bool Filtered = false,
    IReadOnlyList<CloseCheckGap>? AssetGaps = null, EngineRevenueGap? Revenue = null);

/// <summary>Tham số chạy cho nguồn tính bằng C#.</summary>
public sealed record EngineLoadContext(System.Data.IDbConnection Conn, int CompanyId, DateTime From, DateTime To, bool Draft, IReadOnlyDictionary<string, object?> Filters);

/// <summary>Sort = mã chỉ tiêu sắp nhóm / dòng (null = theo mã nhóm), Desc = giảm dần, Top = chỉ giữ N nhóm cấp 1 đầu, phần còn lại gộp một dòng.</summary>
public sealed record EngineRequest(DateTime From, DateTime To, string? Group1, string? Group2, bool Detail, bool Total, bool Draft, IReadOnlyDictionary<string, string?> Filters,
    string? Sort = null, bool Desc = true, int? Top = null, string? Compare = null, string? CompareMeasure = null,
    DateTime? CompareFrom = null, DateTime? CompareTo = null);

/// <summary>
/// So sánh kỳ: các chỉ tiêu so sánh (theo thứ tự chọn) + kỳ so sánh (prev = kỳ liền trước cùng độ dài, year = cùng kỳ năm trước, custom = kỳ người dùng nhập).
/// </summary>
public sealed record EngineCompare(EngineMeasure[] Measures, string Mode, DateTime From, DateTime To, int? MonthShift = null)
{
    /// <summary>Tiền tố khoá giá trị kỳ so sánh trong EngineLeaf.Values.</summary>
    public const string Prefix = "~";
    public const string Value = "cmp", Diff = "cmp_diff", Pct = "cmp_pct";

    /// <summary>
    /// Mã cột so sánh của chỉ tiêu thứ i: chỉ tiêu đầu giữ mã gốc (cmp / cmp_diff / cmp_pct — tương thích mẫu, cột, sắp đã lưu), chỉ tiêu sau thêm ".mã chỉ tiêu".
    /// </summary>
    public static string Code(string baseCode, int index, string measure) => index == 0 ? baseCode : $"{baseCode}.{measure}";

    /// <summary>Tên chỉ tiêu đặt giữa câu: hạ chữ đầu, giữ chữ viết tắt (SL, TK…).</summary>
    public static string InText(string label)
        => label.Length > 1 && char.IsUpper(label[1]) ? label : label.Length == 0 ? label : char.ToLowerInvariant(label[0]) + label[1..];

    /// <summary>Danh sách mã chỉ tiêu so sánh từ tham số (cách nhau dấu phẩy).</summary>
    public static string[] MeasureCodes(string? s)
        => s is null ? [] : s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public string PeriodLabel => Label(Mode);

    public static string Label(string? mode) => mode switch { "year" => "Cùng kỳ năm trước", "custom" => "Kỳ so sánh", _ => "Kỳ trước" };

    /// <summary>
    /// Kỳ so sánh: cùng kỳ năm trước = lùi 12 tháng (29/02 → 28/02); kỳ trước = trọn tháng (từ ngày 1 đến cuối tháng) thì lùi đúng số tháng, không thì lùi đúng số ngày
    /// liền trước từ ngày.
    /// </summary>
    public static (DateTime From, DateTime To) Period(string mode, DateTime from, DateTime to)
    {
        if (mode == "year")
        {
            var f = from.AddYears(-1);
            var t = to.AddYears(-1);
            if (to.Month == 2 && to.Day == DateTime.DaysInMonth(to.Year, 2)) t = new DateTime(t.Year, 2, DateTime.DaysInMonth(t.Year, 2));
            return (f, t);
        }
        if (from.Day == 1 && to.AddDays(1).Day == 1)
        {
            var months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
            var f = from.AddMonths(-months);
            return (f, from.AddDays(-1));
        }
        var days = (to - from).Days + 1;
        return (from.AddDays(-days), from.AddDays(-1));
    }
}

/// <summary>Cách sắp: chỉ tiêu, chiều, số nhóm cấp 1 giữ lại.</summary>
public sealed record EngineOrder(EngineMeasure? Sort, bool Desc, int? Top)
{
    public static readonly EngineOrder None = new(null, true, null);
}

/// <summary>Dòng lá đưa vào bộ cộng nhóm: khoá / nhãn 2 cấp, giá trị chỉ tiêu (đã cộng ở mức lá hoặc của một dòng chi tiết), cột chi tiết.</summary>
public sealed record EngineLeaf(string? K1, string? L1, string? K2, string? L2, Dictionary<string, decimal> Values, Dictionary<string, object?>? Cells = null);

/// <summary>Dòng kết quả: kind = group (dòng nhóm, có cộng) / row (dòng tổng hợp mức cuối) / detail / other (các nhóm sau Top N gộp lại) / total; level 1–2 cho dòng nhóm.</summary>
public sealed record EngineRow(string Kind, int Level, string? Label, Dictionary<string, object?> Cells);

public static class ReportEngineRules
{
    public const int MaxRows = 20000;
    public const int MaxTop = 1000;
    public const string KeyNull = "\u0000";

    /// <summary>Kiểm tham số; trả về (cấp 1, cấp 2, chi tiết) đã chuẩn hoá. Không chọn cộng nhóm → luôn hiện chi tiết.</summary>
    public static (EngineDim? G1, EngineDim? G2, bool Detail) Validate(EngineReport r, EngineRequest q)
    {
        if (q.From > q.To) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        EngineDim? Find(string? code) => string.IsNullOrWhiteSpace(code) ? null
            : r.Dims.FirstOrDefault(d => d.Code == code) ?? throw new ErpException($"Báo cáo không có chiều cộng nhóm \"{code}\".");
        var g1 = Find(q.Group1);
        var g2 = Find(q.Group2);
        if (g2 is not null && g1 is null) throw new ErpException("Chọn cộng nhóm cấp 1 trước khi chọn cấp 2.");
        if (g1 is not null && g2 is not null && g1.Code == g2.Code) throw new ErpException("Cộng nhóm cấp 2 phải khác cấp 1.");
        if (q.Top is not null)
        {
            if (g1 is null) throw new ErpException("Chọn cộng nhóm cấp 1 trước khi giới hạn số nhóm.");
            if (q.Sort is null) throw new ErpException("Chọn chỉ tiêu sắp xếp trước khi giới hạn số nhóm.");
            if (q.Top is < 1 or > MaxTop) throw new ErpException($"Số nhóm hiện phải từ 1 đến {MaxTop}.");
        }
        if (q.Compare is not null)
        {
            ComparePeriod(q);
            if (g1 is null || q.Detail) throw new ErpException("So sánh kỳ chỉ dùng khi cộng nhóm và không hiện dòng chi tiết.");
            if ((g1.Time || g2?.Time == true) && CompareMonthShift(q) is null)
                throw new ErpException("Cộng nhóm theo tháng chỉ so sánh được khi kỳ so sánh bắt đầu cùng ngày trong tháng với kỳ này (vd cùng kỳ năm trước, quý trước) — "
                    + "chọn kỳ so sánh khác hoặc cộng nhóm theo chiều khác.");
            var codes = EngineCompare.MeasureCodes(q.CompareMeasure);
            if (codes.Length == 0) throw new ErpException("Chọn chỉ tiêu so sánh.");
            if (codes.FirstOrDefault(c => r.Measures.All(m => m.Code != c)) is { } bad) throw new ErpException($"Báo cáo không có chỉ tiêu so sánh \"{bad}\".");
            if (codes.Distinct().Count() != codes.Length) throw new ErpException("Chỉ tiêu so sánh bị trùng.");
        }
        else if (q.CompareMeasure is not null || q.CompareFrom is not null || q.CompareTo is not null) throw new ErpException("Chọn kỳ so sánh.");
        if (q.Sort is not null && r.Measures.All(m => m.Code != q.Sort) && (q.Compare is null || CompareColumns(r, q).All(m => m.Code != q.Sort)))
            throw new ErpException($"Báo cáo không có chỉ tiêu \"{q.Sort}\" để sắp xếp.");
        if (q.Draft && !r.DraftOption) throw new ErpException("Báo cáo này chỉ lấy chứng từ đã ghi sổ.");
        foreach (var f in r.Filters)
        {
            var v = q.Filters.GetValueOrDefault(f.Code);
            if (string.IsNullOrWhiteSpace(v)) { if (f.Required && f.Default is null) throw new ErpException($"Chọn {f.Label.ToLowerInvariant()}."); continue; }
            switch (f.Kind)
            {
                case "partner" or "item" or "warehouse" or "job":
                    if (!int.TryParse(v, out _)) throw new ErpException($"{f.Label} không hợp lệ.");
                    break;
                case "account":
                    if (!System.Text.RegularExpressions.Regex.IsMatch(v.Trim(), "^[0-9]{1,10}$")) throw new ErpException("Tài khoản lọc chỉ gồm chữ số (đầu số tài khoản).");
                    break;
                case "select":
                    if (f.Options is null || !f.Options.Any(o => o.Value == v)) throw new ErpException($"{f.Label} không hợp lệ.");
                    break;
            }
        }
        return (g1, g2, g1 is null || q.Detail);
    }

    /// <summary>Cách sắp đã kiểm (gọi sau Validate); sắp theo cột so sánh dùng chỉ tiêu giả cùng mã cột.</summary>
    public static EngineOrder Order(EngineReport r, EngineRequest q)
        => new(q.Sort is null ? null : r.Measures.FirstOrDefault(m => m.Code == q.Sort) ?? CompareColumns(r, q).First(m => m.Code == q.Sort), q.Desc, q.Top);

    /// <summary>
    /// Kỳ so sánh từ tham số (null = không so sánh): kiểm kiểu kỳ và ngày của kỳ tự chọn — dùng cho cả chạy báo cáo và kiểm tra trước khi xuất
    /// (kiểm tra không cần chỉ tiêu / cộng nhóm).
    /// </summary>
    public static (DateTime From, DateTime To)? ComparePeriod(EngineRequest q)
    {
        if (q.Compare is null)
            return q.CompareFrom is not null || q.CompareTo is not null ? throw new ErpException("Chọn kỳ so sánh.") : null;
        if (q.Compare is not ("prev" or "year" or "custom")) throw new ErpException("Kỳ so sánh không hợp lệ.");
        if (q.Compare != "custom")
            return q.CompareFrom is not null || q.CompareTo is not null ? throw new ErpException("Chỉ nhập ngày của kỳ so sánh khi chọn kỳ tự chọn.")
                : EngineCompare.Period(q.Compare, q.From, q.To);
        if (q.CompareFrom is null) throw new ErpException("Chọn từ ngày của kỳ so sánh.");
        if (q.CompareTo is null) throw new ErpException("Chọn đến ngày của kỳ so sánh.");
        if (q.CompareFrom > q.CompareTo) throw new ErpException("Kỳ so sánh: từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        return (q.CompareFrom.Value, q.CompareTo.Value);
    }

    /// <summary>So sánh kỳ đã kiểm (gọi sau Validate), null = không so sánh.</summary>
    public static EngineCompare? Compare(EngineReport r, EngineRequest q)
    {
        if (ComparePeriod(q) is not { } p) return null;
        return new(Measures(r, q), q.Compare!, p.From, p.To, CompareMonthShift(q));
    }

    /// <summary>
    /// Số tháng chênh giữa kỳ này và kỳ so sánh để ghép theo tháng: cùng kỳ năm trước = 12; kỳ khác = chênh tháng khi hai kỳ bắt đầu cùng ngày trong tháng
    /// (kỳ trước của quý / tháng trọn, kỳ tự chọn cùng ngày bắt đầu), không thì null.
    /// </summary>
    public static int? CompareMonthShift(EngineRequest q)
    {
        if (ComparePeriod(q) is not { } p) return null;
        if (q.Compare == "year") return 12;
        return p.From.Day == q.From.Day ? (q.From.Year - p.From.Year) * 12 + q.From.Month - p.From.Month : null;
    }

    /// <summary>
    /// Dời khoá tháng ("YYYY-MM") của dòng lá kỳ so sánh đi số tháng chênh (cấp nào là chiều tháng thì dời cấp đó), nhãn theo khoá mới "Tháng MM/YYYY" — để Merge ghép
    /// đúng tháng tương ứng của kỳ này. Khoá không đúng dạng giữ nguyên.
    /// </summary>
    public static List<EngineLeaf> ShiftMonths(IEnumerable<EngineLeaf> leaves, bool level1, bool level2, int months)
    {
        static (string? K, string? L) Shift(string? k, string? l, int n)
        {
            if (k is null || !DateTime.TryParseExact(k + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var d)) return (k, l);
            var x = d.AddMonths(n);
            return (x.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                "Tháng " + x.ToString("MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture));
        }
        return leaves.Select(l =>
        {
            var (k1, l1) = level1 ? Shift(l.K1, l.L1, months) : (l.K1, l.L1);
            var (k2, l2) = level2 ? Shift(l.K2, l.L2, months) : (l.K2, l.L2);
            return l with { K1 = k1, L1 = l1, K2 = k2, L2 = l2 };
        }).ToList();
    }

    private static EngineMeasure[] Measures(EngineReport r, EngineRequest q)
        => EngineCompare.MeasureCodes(q.CompareMeasure).Select(c => r.Measures.First(m => m.Code == c)).ToArray();

    /// <summary>
    /// Cột so sánh theo từng chỉ tiêu so sánh: kỳ so sánh, chênh lệch, tỷ lệ % chênh lệch — chỉ tiêu tỷ lệ thì chênh lệch là điểm %, không có cột tỷ lệ.
    /// So sánh nhiều chỉ tiêu thì tên cột chênh lệch / % ghi kèm tên chỉ tiêu.
    /// </summary>
    public static (EngineMeasure Measure, EngineMeasure[] Columns)[] CompareColumnGroups(EngineReport r, EngineRequest q)
    {
        var ms = Measures(r, q);
        var period = EngineCompare.Label(q.Compare).ToLowerInvariant();
        return ms.Select((m, i) =>
        {
            var of = ms.Length > 1 ? " " + EngineCompare.InText(m.Label) : "";
            var pct = m.Type == EngineType.Percent;
            var cols = new List<EngineMeasure>
            {
                new(EngineCompare.Code(EngineCompare.Value, i, m.Code), $"{m.Label} {period}", m.Type, null),
                new(EngineCompare.Code(EngineCompare.Diff, i, m.Code), $"Chênh lệch{of}" + (pct ? " (điểm %)" : ""), pct ? EngineType.Price : m.Type, null),
            };
            if (!pct) cols.Add(new(EngineCompare.Code(EngineCompare.Pct, i, m.Code), $"% tăng / giảm{of}", EngineType.Percent, null));
            return (m, cols.ToArray());
        }).ToArray();
    }

    /// <summary>Mọi cột so sánh, theo thứ tự chỉ tiêu so sánh.</summary>
    public static EngineMeasure[] CompareColumns(EngineReport r, EngineRequest q) => [.. CompareColumnGroups(r, q).SelectMany(g => g.Columns)];

    /// <summary>
    /// Ghép dòng lá kỳ so sánh vào dòng lá kỳ này theo (K1, K2): giá trị kỳ so sánh lưu khoá "~mã"; nhóm chỉ có ở kỳ so sánh thêm vào với giá trị kỳ này = 0.
    /// Sắp lại theo khoá (trống cuối) như nguồn tính bằng C#.
    /// </summary>
    public static List<EngineLeaf> Merge(IReadOnlyList<EngineLeaf> current, IReadOnlyList<EngineLeaf> previous)
    {
        var map = new Dictionary<(string, string), EngineLeaf>();
        var order = new List<(string, string)>();
        foreach (var l in current)
        {
            var k = (l.K1 ?? KeyNull, l.K2 ?? KeyNull);
            if (map.TryGetValue(k, out var e)) Add(e.Values, l.Values);
            else { map[k] = l with { Values = new(l.Values) }; order.Add(k); }
        }
        foreach (var l in previous)
        {
            var k = (l.K1 ?? KeyNull, l.K2 ?? KeyNull);
            if (!map.TryGetValue(k, out var e))
            {
                e = l with { Values = l.Values.ToDictionary(x => x.Key, _ => 0m), Cells = null };
                map[k] = e; order.Add(k);
            }
            foreach (var (code, v) in l.Values) e.Values[EngineCompare.Prefix + code] = e.Values.GetValueOrDefault(EngineCompare.Prefix + code) + v;
        }
        return order.Select(k => map[k]).OrderBy(l => l.K1 is null).ThenBy(l => l.K1, StringComparer.Ordinal)
            .ThenBy(l => l.K2 is null).ThenBy(l => l.K2, StringComparer.Ordinal).ToList();
    }

    /// <summary>Giá trị lọc đã đổi kiểu (id → int, đầu số TK → chuỗi, mặc định của ô chọn).</summary>
    public static Dictionary<string, object?> FilterValues(EngineReport r, EngineRequest q)
        => r.Filters.ToDictionary(f => f.Code, f =>
        {
            var v = q.Filters.GetValueOrDefault(f.Code);
            if (string.IsNullOrWhiteSpace(v)) return f.Default;
            return f.Kind is "partner" or "item" or "warehouse" or "job" ? int.Parse(v) : (object?)v.Trim();
        });

    /// <summary>
    /// Điều kiện lọc của báo cáo áp vào kiểm tra trước khi xuất (chứng từ nháp: v = vouchers; dòng kho / tồn: s = stock_entries hoặc dòng tồn có item_id, warehouse_id).
    /// Trả (điều kiện cho chứng từ, điều kiện cho dòng kho, tham số @c_&lt;mã&gt;); bộ lọc dạng chọn (select) không áp — không có trên chứng từ.
    /// </summary>
    public static (string Voucher, string Stock, Dictionary<string, object?> Params) CheckFilters(EngineReport r, IReadOnlyDictionary<string, object?> fv)
    {
        var v = new List<string>();
        var s = new List<string>();
        var p = new Dictionary<string, object?>();
        foreach (var f in r.Filters)
        {
            if (fv.GetValueOrDefault(f.Code) is not { } val) continue;
            var k = "@c_" + f.Code;
            switch (f.Kind)
            {
                case "partner":
                    v.Add($"(v.partner_id = {k} or exists (select 1 from voucher_lines l where l.voucher_id = v.id and l.partner_id = {k}))");
                    break;
                case "item":
                    v.Add($"exists (select 1 from trade_lines t where t.voucher_id = v.id and t.item_id = {k})");
                    s.Add($"s.item_id = {k}");
                    break;
                case "warehouse":
                    v.Add($"exists (select 1 from trade_lines t where t.voucher_id = v.id and (t.warehouse_id = {k} or t.to_warehouse_id = {k}))");
                    s.Add($"s.warehouse_id = {k}");
                    break;
                case "job":
                    v.Add($"(exists (select 1 from trade_lines t where t.voucher_id = v.id and t.job_id = {k}) or exists (select 1 from voucher_lines l where l.voucher_id = v.id and l.job_id = {k}))");
                    break;
                case "account":
                    v.Add($"(exists (select 1 from voucher_lines l where l.voucher_id = v.id and (l.debit_account like {k} || '%' or l.credit_account like {k} || '%')) "
                        + $"or exists (select 1 from trade_lines t where t.voucher_id = v.id and t.account like {k} || '%'))");
                    break;
                default:
                    continue;
            }
            p["c_" + f.Code] = val;
        }
        return (v.Count == 0 ? "" : " and " + string.Join(" and ", v), s.Count == 0 ? "" : " and " + string.Join(" and ", s), p);
    }

    /// <summary>Tính các chỉ tiêu Calc; trả về ô của dòng (chỉ tiêu cộng + chỉ tiêu tính).</summary>
    public static Dictionary<string, object?> Cells(EngineReport r, IReadOnlyDictionary<string, decimal> sums)
    {
        var cells = new Dictionary<string, object?>();
        var full = r.Measures.Where(m => m.Sum is not null).ToDictionary(m => m.Code, m => sums.GetValueOrDefault(m.Code));
        sums = full;
        foreach (var m in r.Measures)
            cells[m.Code] = m.Calc is null ? sums.GetValueOrDefault(m.Code) : m.Calc(sums) is { } c ? decimal.Round(c, m.Type == EngineType.Percent ? 2 : 4) : null;
        return cells;
    }

    private static Dictionary<string, decimal> Add(Dictionary<string, decimal> acc, IReadOnlyDictionary<string, decimal> v)
    {
        foreach (var (k, x) in v) acc[k] = acc.GetValueOrDefault(k) + x;
        return acc;
    }

    private static Dictionary<string, decimal> Sum(IEnumerable<EngineLeaf> leaves)
        => leaves.Aggregate(new Dictionary<string, decimal>(), (a, l) => Add(a, l.Values));

    /// <summary>Sắp theo giá trị chỉ tiêu (ô trống luôn cuối, bằng nhau giữ thứ tự mã nhóm); không chọn chỉ tiêu thì giữ nguyên.</summary>
    private static List<T> Sorted<T>(IEnumerable<T> xs, EngineOrder o, Func<T, Dictionary<string, object?>> cells)
    {
        if (o.Sort is null) return xs.ToList();
        decimal? V(T x) => cells(x).GetValueOrDefault(o.Sort.Code) is { } v ? Convert.ToDecimal(v) : null;
        var q = xs.OrderBy(x => V(x) is null);
        return (o.Desc ? q.ThenByDescending(x => V(x) ?? 0) : q.ThenBy(x => V(x) ?? 0)).ToList();
    }

    /// <summary>
    /// Dựng bảng kết quả từ dòng lá đã sắp theo (K1, K2): dòng nhóm cấp 1 (cộng) → [nhóm cấp 2 (cộng) →] dòng chi tiết; không chi tiết thì mức cuối là dòng
    /// tổng hợp. Dòng nhóm đặt trước các dòng con (đọc như cây); TỔNG CỘNG cuối bảng (luôn gồm cả phần bị gộp khi giới hạn số nhóm).
    /// Có chỉ tiêu sắp: nhóm cấp 1, cấp 2 và dòng khi không cộng nhóm sắp theo chỉ tiêu (dòng chi tiết trong nhóm giữ thứ tự ngày / số);
    /// Top N: giữ N nhóm cấp 1 đầu, các nhóm sau gộp thành một dòng "other" (không có dòng con).
    /// </summary>
    public static List<EngineRow> Build(EngineReport r, IReadOnlyList<EngineLeaf> leaves, bool hasG1, bool hasG2, bool detail, bool total, EngineOrder? order = null,
        EngineCompare? compare = null)
    {
        var o = order ?? EngineOrder.None;
        var rows = new List<EngineRow>();

        // Ô của dòng: chỉ tiêu kỳ này + (khi so sánh) chỉ tiêu so sánh tính lại từ tổng kỳ so sánh, chênh lệch, % tăng / giảm so với |kỳ so sánh|.
        Dictionary<string, object?> C(IReadOnlyDictionary<string, decimal> sums)
        {
            var cells = Cells(r, sums);
            if (compare is null) return cells;
            var prev = Cells(r, sums.Where(x => x.Key.StartsWith(EngineCompare.Prefix, StringComparison.Ordinal))
                .ToDictionary(x => x.Key[EngineCompare.Prefix.Length..], x => x.Value));
            for (var i = 0; i < compare.Measures.Length; i++)
            {
                var m = compare.Measures[i];
                var cur = cells[m.Code] is { } c ? Convert.ToDecimal(c) : (decimal?)null;
                var pv = prev[m.Code] is { } p ? Convert.ToDecimal(p) : (decimal?)null;
                cells[EngineCompare.Code(EngineCompare.Value, i, m.Code)] = pv;
                cells[EngineCompare.Code(EngineCompare.Diff, i, m.Code)] = cur is null || pv is null ? null : cur - pv;
                cells[EngineCompare.Code(EngineCompare.Pct, i, m.Code)] = m.Type == EngineType.Percent || cur is null || pv is null or 0 ? null
                    : decimal.Round((cur.Value - pv.Value) * 100m / Math.Abs(pv.Value), 2);
            }
            return cells;
        }

        EngineRow Leaf(EngineLeaf l, string? label)
        {
            var cells = C(l.Values);
            if (l.Cells is not null) foreach (var (k, v) in l.Cells) cells[k] = v;
            return new(detail ? "detail" : "row", 0, label, cells);
        }
        (List<EngineLeaf> Items, string? Label, Dictionary<string, object?> Cells) Group(IGrouping<string, EngineLeaf> g, Func<EngineLeaf, string?> label)
        {
            var list = g.ToList();
            return (list, label(list[0]), C(Sum(list)));
        }

        if (!hasG1)
            rows.AddRange(Sorted(leaves.Select(l => Leaf(l, null)), o, x => x.Cells));
        else
        {
            var groups = Sorted(leaves.GroupBy(l => l.K1 ?? KeyNull).Select(g => Group(g, l => l.L1)), o, x => x.Cells);
            var rest = o.Top is int n && groups.Count > n ? groups.Skip(n).ToList() : [];
            if (rest.Count > 0) groups = groups.Take(o.Top!.Value).ToList();
            foreach (var g1 in groups)
            {
                if (!hasG2)
                {
                    if (detail)
                    {
                        rows.Add(new("group", 1, g1.Label, g1.Cells));
                        rows.AddRange(g1.Items.Select(l => Leaf(l, null)));
                    }
                    else rows.AddRange(g1.Items.Select(l => Leaf(l, l.L1)));
                    continue;
                }
                rows.Add(new("group", 1, g1.Label, g1.Cells));
                foreach (var g2 in Sorted(g1.Items.GroupBy(l => l.K2 ?? KeyNull).Select(g => Group(g, l => l.L2)), o, x => x.Cells))
                {
                    if (detail)
                    {
                        rows.Add(new("group", 2, g2.Label, g2.Cells));
                        rows.AddRange(g2.Items.Select(l => Leaf(l, null)));
                    }
                    else rows.AddRange(g2.Items.Select(l => Leaf(l, l.L2)));
                }
            }
            if (rest.Count > 0)
                rows.Add(new("other", 1, $"Các nhóm còn lại ({rest.Count} nhóm)", C(Sum(rest.SelectMany(x => x.Items)))));
        }
        if (total) rows.Add(new("total", 0, "TỔNG CỘNG", C(Sum(leaves))));
        return rows;
    }

    /// <summary>Gom dòng chi tiết (nguồn tính bằng C#) thành dòng lá theo chiều đã chọn — như GROUP BY của nguồn SQL, sắp theo khoá.</summary>
    public static List<EngineLeaf> Aggregate(EngineReport r, List<Dictionary<string, object?>> rows, EngineDim? g1, EngineDim? g2, bool detail)
    {
        static string? S(Dictionary<string, object?> row, string key) => row.GetValueOrDefault(key)?.ToString() is { Length: > 0 } s ? s : null;
        var sumMeasures = r.Measures.Where(m => m.Sum is not null).ToList();
        Dictionary<string, decimal> Vals(Dictionary<string, object?> row)
            => sumMeasures.ToDictionary(m => m.Code, m => row.GetValueOrDefault(m.Sum!) is { } v ? Convert.ToDecimal(v) : 0m);
        EngineLeaf ToLeaf(Dictionary<string, object?> row) => new(
            g1 is null ? null : S(row, g1.Key), g1 is null ? null : S(row, g1.Text) ?? g1.Empty,
            g2 is null ? null : S(row, g2.Key), g2 is null ? null : S(row, g2.Text) ?? g2.Empty,
            Vals(row), detail ? r.Detail.ToDictionary(c => c.Code, c => row.GetValueOrDefault(c.Expr)) : null);
        var leaves = rows.Select(ToLeaf).OrderBy(l => l.K1 is null).ThenBy(l => l.K1, StringComparer.Ordinal)
            .ThenBy(l => l.K2 is null).ThenBy(l => l.K2, StringComparer.Ordinal).ToList();
        if (detail) return leaves;
        return leaves.GroupBy(l => (l.K1, l.K2))
            .Select(g => new EngineLeaf(g.Key.K1, g.First().L1, g.Key.K2, g.First().L2,
                g.Aggregate(new Dictionary<string, decimal>(), (a, l) => Add(a, l.Values)))).ToList();
    }

    private static string Day(DateTime d) => d.ToString("dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture);
    private static string Money(decimal v) => v.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', '.');

    /// <summary>
    /// Kiểm tra dữ liệu trước khi xuất (chỉ đọc): warn = số liệu có thể thiếu / chưa đúng (web hỏi lại trước khi xuất), info = lưu ý, ok = không có vấn đề.
    /// Route = màn xử lý (khoá registry web).
    /// </summary>
    public static List<CloseCheckItem> Check(EngineReport r, EngineCheckFacts f)
    {
        var items = new List<CloseCheckItem>();
        if (r.Checks.HasFlag(EngineCheck.Drafts) && f.Drafts > 0)
            items.Add(f.DraftIncluded
                ? new("drafts", "info", $"Báo cáo gồm {f.Drafts} chứng từ chưa ghi sổ" + (f.Filtered ? " (theo điều kiện lọc)" : ""),
                    $"Tổng {Money(f.DraftAmount)} đ chưa vào sổ — số liệu còn đổi khi chứng từ được sửa / ghi sổ / xoá.", f.Drafts, f.DraftAmount, "gl/post-batch")
                : new("drafts", "warn", $"{f.Drafts} chứng từ chưa ghi sổ trong kỳ không có trong báo cáo" + (f.Filtered ? " (theo điều kiện lọc)" : ""),
                    $"Tổng {Money(f.DraftAmount)} đ. Ghi sổ các chứng từ đúng"
                    + (r.DraftOption ? ", hoặc chọn \"Gồm chứng từ chưa ghi sổ\"" : "") + " trước khi xuất.", f.Drafts, f.DraftAmount, "gl/post-batch"));
        if (r.Checks.HasFlag(EngineCheck.Cost) && f.CostDirtyFrom is { } cd && cd.Date <= f.To && f.CostOuts > 0)
            items.Add(new("cost-recalc", "warn", "Giá xuất kho chưa tính lại",
                $"Nhập / xuất kho thay đổi từ ngày {Day(cd)} sau lần tính giá gần nhất — {f.CostOuts} dòng xuất kho trong kỳ có thể đang theo giá tạm, giá vốn / giá trị xuất chưa đúng. "
                + "Chạy Tính giá xuất kho rồi xem lại.", f.CostOuts, null, "inventory/recalc-cost"));
        if (r.Checks.HasFlag(EngineCheck.FxBook) && f.FxBook && f.FxDirtyFrom is { } fd && fd.Date <= f.To && f.FxStale > 0)
            items.Add(new("fx-book", "warn", "Tỷ giá ghi sổ chưa tính lại",
                $"Chứng từ ngoại tệ thay đổi từ ngày {Day(fd)} — {f.FxStale} chứng từ ngoại tệ trong kỳ có thể sai số tiền VND / chênh lệch tỷ giá. Tính lại tỷ giá ghi sổ (Thực hiện cuối kỳ).",
                f.FxStale, null, "gl/period-end"));
        if (r.Checks.HasFlag(EngineCheck.NegativeStock) && f.NegativeStock > 0)
            items.Add(new("negative-stock", "warn", $"{f.NegativeStock} mặt hàng tồn âm ngày {Day(f.To)}",
                (f.NegativeSample is null ? "" : $"Ví dụ: {f.NegativeSample}. ") + "Thiếu chứng từ nhập hoặc xuất nhầm kho — số lượng / giá trị xuất có thể chưa đúng.",
                f.NegativeStock, null, "inventory/by-warehouse"));
        var fromStart = r.Checks.HasFlag(EngineCheck.FromStart);
        if (r.Checks.HasFlag(EngineCheck.Depreciation) && f.DepMissing is { Count: > 0 } dm)
            items.Add(new("depreciation", "warn", $"{dm.Count} tháng chưa trích khấu hao TSCĐ",
                $"Tháng {Months(dm)} chưa chạy Khấu hao tài sản cố định (Thực hiện cuối kỳ) trong khi còn tài sản phải trích — "
                + (fromStart ? "hao mòn luỹ kế, giá trị còn lại và khấu hao trong kỳ chưa đủ." : "chi phí khấu hao chưa có trong báo cáo."), dm.Count, null, "gl/period-end"));
        if (r.Checks.HasFlag(EngineCheck.Allocation) && f.AllocMissing is { Count: > 0 } am)
            items.Add(new("allocation", "warn", $"{am.Count} tháng chưa phân bổ công cụ dụng cụ",
                $"Tháng {Months(am)} chưa chạy Phân bổ công cụ dụng cụ (Thực hiện cuối kỳ) trong khi còn CCDC phải phân bổ — chi phí phân bổ chưa có trong báo cáo.",
                am.Count, null, "gl/period-end"));
        if (r.Checks.HasFlag(EngineCheck.Depreciation) && f.DepStale is { Count: > 0 } ds)
            items.Add(new("depreciation-stale", "warn", $"Khấu hao TSCĐ {ds.Count} tháng chưa cập nhật",
                $"Tháng {Months(ds)} đã trích khấu hao nhưng tài sản thay đổi sau đó (thêm / sửa / ghi giảm / đánh giá lại…) — số đã trích khác số tính lại. "
                + "Chạy lại Khấu hao tài sản cố định các tháng này (Thực hiện cuối kỳ).", ds.Count, null, "gl/period-end"));
        if (r.Checks.HasFlag(EngineCheck.Allocation) && f.AllocStale is { Count: > 0 } aS)
            items.Add(new("allocation-stale", "warn", $"Phân bổ CCDC {aS.Count} tháng chưa cập nhật",
                $"Tháng {Months(aS)} đã phân bổ nhưng công cụ dụng cụ thay đổi sau đó — số đã phân bổ khác số tính lại. Chạy lại Phân bổ công cụ dụng cụ các tháng này.",
                aS.Count, null, "gl/period-end"));
        if (r.Checks.HasFlag(EngineCheck.StockGl) && f.StockGaps?.Where(g => g.Diff != 0).ToList() is { Count: > 0 } sg)
            items.Add(new("stock-gl", "warn", $"Giá trị tồn kho lệch sổ cái {sg.Count} tài khoản (ngày {Day(f.To)})",
                string.Join("; ", sg.Take(4).Select(g => $"TK {g.Account}: kho {Money(g.Detail)}, sổ cái {Money(g.Ledger)} (lệch {Money(g.Diff)})"))
                + (sg.Count > 4 ? $" và {sg.Count - 4} TK khác" : "")
                + ". Thường do hạch toán thẳng vào TK hàng tồn kho bằng phiếu kế toán, hoặc đổi TK kho của mặt hàng sau khi đã phát sinh — xem Tổng hợp chi tiết theo TK (S11-DN).",
                sg.Count, sg.Sum(g => Math.Abs(g.Diff)), "inventory/stock-by-account"));
        if (r.Checks.HasFlag(EngineCheck.PartnerGl) && f.PartnerGaps is { Count: > 0 } pg)
            items.Add(new("partner-gl", "warn", $"{pg.Sum(g => g.Count)} dòng hạch toán công nợ trong kỳ thiếu đối tượng",
                string.Join("; ", pg.Take(4).Select(g => $"TK {g.Account}: {g.Count} dòng, {Money(g.Amount)} đ")) + (pg.Count > 4 ? $" và {pg.Count - 4} TK khác" : "")
                + ". Cộng nhóm theo đối tượng sẽ có dòng không đối tượng; sổ chi tiết công nợ không khớp sổ cái — bổ sung đối tượng cho các dòng đó.",
                pg.Sum(g => g.Count), pg.Sum(g => g.Amount), "gl/summary-partner"));
        if (r.Checks.HasFlag(EngineCheck.AssetGl) && f.AssetGaps?.Where(g => g.Diff != 0).ToList() is { Count: > 0 } ag)
            items.Add(new("asset-gl", "warn", $"Sổ TSCĐ lệch sổ cái {ag.Count} tài khoản (ngày {Day(f.To)})",
                string.Join("; ", ag.Take(4).Select(g => $"TK {g.Account}: sổ TSCĐ {Money(g.Detail)}, sổ cái {Money(g.Ledger)} (lệch {Money(g.Diff)})"))
                + (ag.Count > 4 ? $" và {ag.Count - 4} TK khác" : "")
                + ". Thường do ghi tăng / ghi giảm / đánh giá lại tài sản mà chưa hạch toán (hoặc hạch toán thẳng bằng phiếu kế toán), số dư đầu kỳ 211 / 214 khác nguyên giá / "
                + "hao mòn đầu kỳ khai trên thẻ tài sản, hoặc khấu hao chưa chạy — xem Sổ tài sản cố định và Bảng cân đối phát sinh. Số liệu toàn đơn vị, không theo điều kiện lọc.",
                ag.Count, ag.Sum(g => Math.Abs(g.Diff)), "assets/register"));
        if (r.Checks.HasFlag(EngineCheck.RevenueGl) && f.Revenue is { Diff: not 0 } rg)
            items.Add(new("revenue-gl", "info", "Doanh thu thuần khác sổ cái 511",
                $"Hoá đơn bán − trả lại đã ghi sổ trong kỳ: {Money(rg.Report)} đ; sổ cái: 511 {Money(rg.Ledger511)} − 521 {Money(rg.Ledger521)} = {Money(rg.Ledger)} đ "
                + $"(chênh {Money(rg.Diff)} đ). Chênh lệch có thể đúng — doanh thu ghi bằng phiếu kế toán / phiếu thu, chiết khấu thương mại theo doanh số, doanh thu tài chính "
                + "hạch toán nhầm 511… Báo cáo này chỉ lấy dòng hàng trên hoá đơn bán và hàng bán bị trả lại.", 0, rg.Diff, "gl/account-ledger"));
        if (r.Checks.HasFlag(EngineCheck.Periods) && f.OpenMonths.Count > 0)
        {
            var list = Months(f.OpenMonths);
            items.Add(new("open-periods", "info", $"{f.OpenMonths.Count} tháng trong kỳ chưa khoá sổ",
                $"Tháng {list} chưa khoá — số liệu còn có thể thay đổi sau khi xuất.", f.OpenMonths.Count, null, "gl/periods"));
        }
        if (items.Count == 0)
            items.Add(new("ok", "ok", "Không thấy vấn đề dữ liệu", r.Checks == EngineCheck.None
                ? "Báo cáo lấy từ đơn hàng / danh mục — không có kiểm tra sổ sách."
                : "Không có chứng từ nháp, giá xuất / tỷ giá cần tính lại, khấu hao / phân bổ chưa chạy, lệch sổ cái hay kỳ mở ảnh hưởng tới báo cáo."));
        return items;
    }

    /// <summary>Danh sách tháng MM/yyyy, tối đa 6 tháng đầu + "và k tháng khác".</summary>
    private static string Months(IReadOnlyList<DateTime> months)
        => string.Join(", ", months.Take(6).Select(m => m.ToString("MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture)))
            + (months.Count > 6 ? $" và {months.Count - 6} tháng khác" : "");

    /// <summary>
    /// Kiểm tra khi báo cáo có so sánh kỳ: các mục của kỳ chính như cũ + các mục có vấn đề của kỳ so sánh (khoá "cmp-…", tên ghi kèm kỳ so sánh) — cột so sánh cũng
    /// lấy từ sổ nên chứng từ nháp / giá xuất chưa tính lại… ở kỳ so sánh làm sai chênh lệch. Hai kỳ đều không có vấn đề → một mục "ok" ghi đã xét cả kỳ so sánh.
    /// </summary>
    public static List<CloseCheckItem> Check(EngineReport r, EngineCheckFacts f, EngineCheckFacts? cmp)
    {
        var items = Check(r, f);
        if (cmp is null) return items;
        var period = $"kỳ so sánh {Day(cmp.From)} – {Day(cmp.To)}";
        var extra = Check(r, cmp).Where(i => i.Severity != "ok").Select(i => i with { Key = "cmp-" + i.Key, Title = $"{i.Title} ({period})" }).ToList();
        if (extra.Count > 0) return [.. items.Where(i => i.Severity != "ok"), .. extra];
        return [.. items.Select(i => i.Severity == "ok" ? i with { Detail = $"{i.Detail} Đã xét cả {period}." } : i)];
    }

    public const int MaxPrefColumns = 200;

    /// <summary>
    /// Lựa chọn cột lưu theo tài khoản (196): giữ mã cột có trong khai báo (chỉ tiêu + cột chi tiết), bỏ trùng / mã lạ (vd cột đã bỏ khỏi khai báo, dữ liệu cũ trên máy);
    /// phải còn ít nhất một chỉ tiêu hiện.
    /// </summary>
    public static (string[] Hidden, string[] Order) ColumnPrefs(EngineReport r, IEnumerable<string?>? hidden, IEnumerable<string?>? order)
    {
        var known = r.Measures.Select(m => m.Code).Concat(r.Detail.Select(c => c.Code)).ToHashSet();
        string[] Clean(IEnumerable<string?>? xs) => (xs ?? []).OfType<string>().Where(known.Contains).Distinct().Take(MaxPrefColumns).ToArray();
        var h = Clean(hidden);
        if (r.Measures.All(m => h.Contains(m.Code))) throw new ErpException("Phải còn ít nhất một chỉ tiêu hiện.");
        return (h, Clean(order));
    }

    /// <summary>Tỷ lệ % an toàn (mẫu 0 → trống).</summary>
    public static decimal? Ratio(decimal num, decimal den) => den == 0 ? null : num * 100m / den;

    public static decimal? Div(decimal num, decimal den) => den == 0 ? null : num / den;
}
