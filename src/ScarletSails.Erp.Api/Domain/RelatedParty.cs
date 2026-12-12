namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Giao dịch liên kết theo Nghị định 255/2026/NĐ-CP (áp dụng từ kỳ tính thuế TNDN 2026) — quy tắc thuần, không truy cập CSDL.
/// Phụ lục I: Mục I bên liên kết (hình thức A–M theo khoản 2 Điều 5), Mục II miễn kê khai / miễn lập hồ sơ (Điều 20),
/// Mục III giá trị giao dịch liên kết, Mục IV kết quả kinh doanh + khống chế chi phí lãi vay (khoản 3 Điều 16).
/// </summary>
public static class RelatedParty
{
    public const int FirstYear = 2026;
    public const string Decree = "Nghị định 255/2026/NĐ-CP";

    /// <summary>Hình thức quan hệ liên kết — điểm a … m khoản 2 Điều 5 (tóm tắt; cột (5) Mục I ghi chữ in hoa).</summary>
    public static readonly (string Letter, string Text)[] Forms =
    [
        ("a", "Một bên nắm giữ trực tiếp / gián tiếp từ 25% vốn góp của chủ sở hữu của bên kia"),
        ("b", "Cả hai bên cùng có từ 25% vốn góp của chủ sở hữu do một bên thứ ba nắm giữ trực tiếp / gián tiếp"),
        ("c", "Một bên là cổ đông lớn nhất về vốn góp, nắm giữ trực tiếp / gián tiếp từ 10% tổng số cổ phần của bên kia"),
        ("d", "Một bên bảo lãnh / cho bên kia vay: dư nợ từ 25% vốn góp của chủ sở hữu bên đi vay và trên 50% tổng giá trị nợ trung, dài hạn của bên đi vay"),
        ("đ", "Một bên chỉ định thành viên ban lãnh đạo điều hành / kiểm soát của bên kia (trên 50% hoặc thành viên quyết định chính sách tài chính, kinh doanh)"),
        ("e", "Hai bên cùng có trên 50% thành viên ban lãnh đạo / một thành viên có quyền quyết định do một bên thứ ba chỉ định"),
        ("g", "Hai bên được điều hành / chịu sự kiểm soát bởi các cá nhân có quan hệ gia đình"),
        ("h", "Trụ sở chính và cơ sở thường trú, hoặc các cơ sở thường trú của cùng một tổ chức / cá nhân nước ngoài"),
        ("i", "Cùng chịu sự kiểm soát của một cá nhân thông qua vốn góp hoặc trực tiếp tham gia điều hành"),
        ("k", "Trường hợp khác: một bên chịu sự kiểm soát, quyết định thực tế hoạt động sản xuất, kinh doanh của bên kia"),
        ("l", "Chuyển nhượng / nhận chuyển nhượng từ 25% vốn góp trong kỳ, hoặc vay / cho vay / mượn từ 10% vốn góp với cá nhân điều hành, kiểm soát hoặc thành viên gia đình"),
        ("m", "Tổ chức tín dụng với công ty con, công ty kiểm soát, công ty liên kết theo Luật Các tổ chức tín dụng"),
    ];

    public static readonly HashSet<string> FormLetters = Forms.Select(f => f.Letter).ToHashSet();

    /// <summary>Dòng Mục III (Hàng hoá / Dịch vụ) — lá có thể gán giao dịch.</summary>
    public static readonly (string Code, string Name)[] Categories =
    [
        ("1.1", "Hàng hóa hình thành tài sản cố định"),
        ("1.2", "Hàng hóa không hình thành tài sản cố định"),
        ("2.1", "Nghiên cứu, phát triển"),
        ("2.2", "Quảng cáo, tiếp thị"),
        ("2.3", "Quản lý kinh doanh và tư vấn, đào tạo"),
        ("2.4.1", "Phí bản quyền và các khoản tương tự"),
        ("2.4.2", "Lãi vay"),
        ("2.5", "Dịch vụ khác"),
    ];

    public static readonly HashSet<string> CategoryCodes = Categories.Select(c => c.Code).ToHashSet();
    public static string CategoryName(string code) => Categories.First(c => c.Code == code).Name;

    public static readonly string[] Methods = ["PP1", "PP2-1", "PP2-2", "PP2-3", "PP3"];

    public static readonly Dictionary<string, string> MethodNames = new()
    {
        ["PP1"] = "So sánh giá giao dịch độc lập",
        ["PP2-1"] = "Tỷ suất lợi gộp trên doanh thu (giá bán lại)",
        ["PP2-2"] = "Tỷ suất lợi gộp trên giá vốn (giá vốn cộng lãi)",
        ["PP2-3"] = "So sánh tỷ suất lợi nhuận thuần",
        ["PP3"] = "Phân bổ lợi nhuận giữa các bên liên kết",
    };

    public static readonly Dictionary<string, string> Sectors = new()
    {
        ["distribution"] = "Phân phối",
        ["production"] = "Sản xuất",
        ["processing"] = "Gia công",
    };

    public static readonly Dictionary<string, string> CapExempt = new()
    {
        ["oda"] = "Vay ODA / vay ưu đãi nước ngoài của Chính phủ cho doanh nghiệp vay lại",
        ["national_program"] = "Vay thực hiện chương trình mục tiêu quốc gia (nông thôn mới, giảm nghèo bền vững)",
        ["social_project"] = "Vay thực hiện dự án đầu tư an sinh xã hội của Nhà nước (tái định cư, nhà ở công nhân / sinh viên / xã hội, công cộng)",
    };

    /// <summary>Ánh xạ gợi ý ban đầu (đơn vị sửa được). null = không tính.</summary>
    public static readonly (string Side, string Prefix, string? Category)[] DefaultMap =
    [
        ("sale", "511", "1.2"),
        ("sale", "5113", "2.5"),
        ("sale", "5118", "2.5"),
        ("sale", "521", "1.2"),
        ("sale", "515", "2.4.2"),
        ("sale", "711", "1.1"),
        ("purchase", "15", "1.2"),
        ("purchase", "154", "2.5"),
        ("purchase", "211", "1.1"),
        ("purchase", "213", "1.1"),
        ("purchase", "217", "1.1"),
        ("purchase", "241", "1.1"),
        ("purchase", "242", "2.5"),
        ("purchase", "6", "2.5"),
        ("purchase", "635", "2.4.2"),
        ("purchase", "811", "2.5"),
    ];

    public sealed record MapRow(string Side, string Prefix, string? Category);

    /// <summary>Dòng ánh xạ khớp: tiền tố dài nhất của đúng chiều; không khớp → null (giao dịch không thuộc phạm vi gom).</summary>
    public static MapRow? Resolve(IEnumerable<MapRow> map, string side, string account) =>
        map.Where(m => m.Side == side && account.StartsWith(m.Prefix, StringComparison.Ordinal))
            .OrderByDescending(m => m.Prefix.Length).FirstOrDefault();

    public static bool AnyPrefix(IEnumerable<string> prefixes, string account) => prefixes.Any(p => account.StartsWith(p, StringComparison.Ordinal));

    public static bool IsVietnam(string? country)
    {
        var c = (country ?? "").Trim().ToLowerInvariant().Replace(" ", "");
        return c is "việtnam" or "vietnam" or "vn" or "vnm";
    }

    public static string? ValidatePrefixes(IEnumerable<string>? list, string label)
    {
        foreach (var p in list ?? [])
            if (string.IsNullOrWhiteSpace(p) || p.Length > 20 || !p.All(char.IsDigit)) return $"{label}: '{p}' phải là số tài khoản (chỉ chữ số).";
        return null;
    }

    // ================================================================ Khống chế chi phí lãi vay (khoản 3 Điều 16)

    /// <param name="Available">Lãi vay không được trừ các năm trước còn được chuyển vào năm (theo năm phát sinh).</param>
    public sealed record CapInput(int Year, bool Applies, decimal Interest, decimal InterestExempt, decimal InterestIncome, decimal Depreciation,
        decimal NetProfit, decimal CapPercent, IReadOnlyList<(int Origin, decimal Amount)> Available);

    /// <param name="Ebitda">Dòng (13) = (11) + (9.1) − (8.1) + (10).</param>
    /// <param name="NetSubject">Lãi vay thuần thuộc diện khống chế = (9.1) − lãi vay của khoản vay thuộc điểm c − (8.1).</param>
    /// <param name="Cap">Mức tối đa được trừ = tỷ lệ × (13), không âm.</param>
    /// <param name="Room">Phần còn trống dưới mức tối đa để trừ lãi vay năm trước chuyển sang.</param>
    public sealed record CapResult(decimal Ebitda, decimal NetSubject, decimal Cap, decimal Disallowed, decimal Deductible, decimal Room,
        decimal CarryIn, List<(int Origin, decimal Amount)> Used, decimal UsedTotal, decimal? Ratio14, decimal? Ratio16);

    public static CapResult Cap(CapInput i)
    {
        var ebitda = i.NetProfit + i.Interest - i.InterestIncome + i.Depreciation;
        var netSubject = i.Interest - i.InterestExempt - i.InterestIncome;
        var cap = Math.Max(0, decimal.Round(ebitda * i.CapPercent / 100, 0, MidpointRounding.AwayFromZero));
        var carryIn = i.Available.Sum(a => a.Amount);
        decimal disallowed = 0, room = 0;
        var used = new List<(int, decimal)>();
        if (i.Applies)
        {
            disallowed = Math.Max(0, netSubject - cap);
            room = Math.Max(0, cap - Math.Max(netSubject, 0));
            var left = room;
            foreach (var a in i.Available.OrderBy(a => a.Origin))
            {
                if (left <= 0) break;
                var take = Math.Min(left, a.Amount);
                if (take <= 0) continue;
                used.Add((a.Origin, take));
                left -= take;
            }
        }
        decimal? Pct(decimal n) => ebitda == 0 ? null : decimal.Round(n / ebitda * 100, 2, MidpointRounding.AwayFromZero);
        return new CapResult(ebitda, netSubject, cap, disallowed, i.Interest - disallowed, room, carryIn, used, used.Sum(u => u.Item2),
            Pct(i.Interest - i.InterestIncome), Pct(i.Interest - i.InterestIncome + carryIn));
    }

    public sealed record CarryLine(int Origin, decimal Amount, decimal UsedBefore, decimal Remaining, int LastYear);

    /// <summary>
    /// Lãi vay không được trừ còn được chuyển vào năm <paramref name="year"/>: phát sinh năm y được trừ trong các năm y+1 … y+carryYears;
    /// đã trừ ở các năm trước năm đang xét thì giảm đi. Năm phát sinh cũ đứng trước.
    /// </summary>
    public static List<CarryLine> Carry(IEnumerable<(int Origin, decimal Amount)> origins, IEnumerable<(int Year, int Origin, decimal Amount)> usages,
        int year, int carryYears)
    {
        var u = usages.ToList();
        return origins.Where(o => o.Amount > 0 && o.Origin < year && o.Origin >= year - carryYears)
            .GroupBy(o => o.Origin).Select(g => (Origin: g.Key, Amount: g.Sum(x => x.Amount)))
            .OrderBy(o => o.Origin)
            .Select(o =>
            {
                var before = u.Where(x => x.Origin == o.Origin && x.Year < year).Sum(x => x.Amount);
                return new CarryLine(o.Origin, o.Amount, before, Math.Max(0, o.Amount - before), o.Origin + carryYears);
            })
            .Where(c => c.Remaining > 0).ToList();
    }

    // ================================================================ Mục II — miễn kê khai, miễn lập hồ sơ (Điều 20)

    public sealed record PartyFacts(string Name, string? Country, decimal? CitRate, bool HasIncentive);

    public sealed record ExemptInput(IReadOnlyList<PartyFacts> Parties, decimal CompanyRate, bool CompanyIncentive, decimal Revenue, decimal RptTotal,
        decimal NetRevenue, decimal Profit12, bool HasIntangible, string? Sector, bool Apa,
        decimal Rev2a, decimal Rpt2a, decimal Rev2c, decimal MarginDistribution, decimal MarginProduction, decimal MarginProcessing);

    public sealed record ExemptCheck(string Key, bool Met, string Reason);

    /// <summary>Tỷ suất (12) / (3) — lợi nhuận thuần chưa trừ lãi vay, thuế TNDN, không gồm chênh lệch hoạt động tài chính, trên doanh thu thuần.</summary>
    public static decimal? Margin(decimal profit12, decimal netRevenue) =>
        netRevenue == 0 ? null : decimal.Round(profit12 / netRevenue * 100, 2, MidpointRounding.AwayFromZero);

    public static decimal? SectorFloor(ExemptInput i) => i.Sector switch
    {
        "distribution" => i.MarginDistribution,
        "production" => i.MarginProduction,
        "processing" => i.MarginProcessing,
        _ => null,
    };

    public static List<ExemptCheck> Exemptions(ExemptInput i)
    {
        var list = new List<ExemptCheck>();
        // Khoản 1: chỉ giao dịch với bên liên kết nộp TNDN tại Việt Nam, cùng thuế suất, không bên nào hưởng ưu đãi trong kỳ.
        string? why1 = null;
        if (i.Parties.Count == 0) why1 = "Không phát sinh giao dịch liên kết trong kỳ.";
        else if (i.CompanyIncentive) why1 = "Đơn vị được hưởng ưu đãi thuế TNDN trong kỳ.";
        else
            foreach (var p in i.Parties)
            {
                if (!IsVietnam(p.Country)) { why1 = $"{p.Name}: không phải đối tượng cư trú tại Việt Nam ({p.Country})."; break; }
                if (p.CitRate is null) { why1 = $"{p.Name}: chưa khai thuế suất TNDN — không xét được."; break; }
                if (p.CitRate != i.CompanyRate) { why1 = $"{p.Name}: thuế suất {p.CitRate:0.##}% khác đơn vị ({i.CompanyRate:0.##}%)."; break; }
                if (p.HasIncentive) { why1 = $"{p.Name}: được hưởng ưu đãi thuế TNDN."; break; }
            }
        list.Add(new("ex1", why1 is null, why1 ?? "Mọi bên liên kết có giao dịch đều nộp thuế TNDN tại Việt Nam, cùng thuế suất, không bên nào được ưu đãi."));

        // Điểm a khoản 2: tổng doanh thu < 50 tỷ và tổng giá trị giao dịch liên kết < 30 tỷ.
        var a = i.Revenue < i.Rev2a && i.RptTotal < i.Rpt2a;
        list.Add(new("ex2a", a, $"Tổng doanh thu {Vnd(i.Revenue)} {(i.Revenue < i.Rev2a ? "<" : "≥")} {Vnd(i.Rev2a)}; tổng giao dịch liên kết "
                                + $"{Vnd(i.RptTotal)} {(i.RptTotal < i.Rpt2a ? "<" : "≥")} {Vnd(i.Rpt2a)}."));

        // Điểm b: đã ký APA, nộp báo cáo thường niên — kế toán xác nhận.
        list.Add(new("ex2b", i.Apa, i.Apa ? "Đơn vị đã ký thoả thuận trước về phương pháp xác định giá (APA)." : "Chưa đánh dấu đã ký APA."));

        // Điểm c: không có doanh thu / chi phí từ tài sản vô hình, doanh thu < 500 tỷ, tỷ suất (12)/(3) ≥ ngưỡng lĩnh vực.
        var margin = Margin(i.Profit12, i.NetRevenue);
        var floor = SectorFloor(i);
        string why2c;
        bool c;
        if (i.HasIntangible) { c = false; why2c = "Có doanh thu / chi phí từ khai thác, sử dụng tài sản vô hình."; }
        else if (floor is null) { c = false; why2c = "Chưa chọn lĩnh vực (phân phối / sản xuất / gia công)."; }
        else if (i.Revenue >= i.Rev2c) { c = false; why2c = $"Tổng doanh thu {Vnd(i.Revenue)} ≥ {Vnd(i.Rev2c)}."; }
        else if (margin is null) { c = false; why2c = "Doanh thu thuần bằng 0 — không tính được tỷ suất."; }
        else
        {
            c = margin >= floor;
            why2c = $"Tỷ suất (12)/(3) = {margin:0.##}% {(c ? "≥" : "<")} {floor:0.##}% ({Sectors[i.Sector!]}); doanh thu {Vnd(i.Revenue)} < {Vnd(i.Rev2c)}.";
        }
        list.Add(new("ex2c", c, why2c));
        return list;
    }

    private static string Vnd(decimal v) => v.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));

    // ================================================================ Mục IV phần 1 (sản xuất, thương mại, dịch vụ)

    /// <summary>Chỉ tiêu Mục IV; cột (3), (4), (5) chỉ có ở dòng kế toán nhập / dòng suy ra từ đó; cột (6) tổng.</summary>
    public sealed record ProfitRow(string Code, string Name, decimal? C3, decimal? C4, decimal? C5, decimal? C6, bool Bold, bool IsRate = false);

    public sealed record ProfitFacts(decimal Revenue, decimal Export, decimal Deductions, decimal Cogs, decimal Selling, decimal Admin, decimal FinIncome,
        decimal InterestIncome, decimal FinExpense, decimal Interest, decimal Disallowed, decimal Depreciation, IReadOnlyList<(int Origin, decimal Amount)> CarryIn,
        int Year, decimal? Ratio14, decimal? Ratio16);

    /// <summary>Các dòng có cột (3)/(4)/(5) do kế toán nhập (khi không thuộc điểm a / c khoản 2 Điều 20).</summary>
    public static readonly string[] InputRows = ["1", "1x", "2", "4", "6", "7"];

    public sealed record RateRow(string Label, decimal? Hs, decimal? Apa, decimal? Actual);

    public static List<ProfitRow> Profit(ProfitFacts f, bool splitColumns, IReadOnlyDictionary<string, decimal?[]> inputs, IReadOnlyList<RateRow> rates)
    {
        decimal? In(string row, int col) => splitColumns && inputs.TryGetValue(row, out var v) && v.Length == 3 ? v[col] : null;
        decimal? Sub(decimal? x, decimal? y) => x is null && y is null ? null : (x ?? 0) - (y ?? 0);
        decimal?[] Cols(string row) => [In(row, 0), In(row, 1), In(row, 2)];
        var r1 = Cols("1"); var r2 = Cols("2"); var r4 = Cols("4"); var r6 = Cols("6"); var r7 = Cols("7");
        var r3 = new[] { Sub(r1[0], r2[0]), Sub(r1[1], r2[1]), Sub(r1[2], r2[2]) };
        var r5 = new[] { Sub(r3[0], r4[0]), Sub(r3[1], r4[1]), Sub(r3[2], r4[2]) };
        var r12 = new[] { Sub(Sub(r5[0], r6[0]), r7[0]), Sub(Sub(r5[1], r6[1]), r7[1]), Sub(Sub(r5[2], r6[2]), r7[2]) };
        var net = f.Revenue - f.Deductions;
        var gross = net - f.Cogs;
        var l11 = gross - f.Selling - f.Admin + f.FinIncome - f.FinExpense;
        var l12 = l11 - f.FinIncome + f.FinExpense;
        var l13 = l11 + f.Interest - f.InterestIncome + f.Depreciation;
        var carry = f.CarryIn.ToDictionary(c => c.Origin, c => c.Amount);
        var rows = new List<ProfitRow>
        {
            new("1", "Doanh thu bán hàng và cung cấp dịch vụ", r1[0], r1[1], r1[2], f.Revenue, true),
            new("1x", "Trong đó: Doanh thu bán hàng hóa, dịch vụ xuất khẩu", In("1x", 0), In("1x", 1), In("1x", 2), f.Export, false),
            new("2", "Các khoản giảm trừ doanh thu", r2[0], r2[1], r2[2], f.Deductions, true),
            new("3", "Doanh thu thuần về bán hàng và cung cấp dịch vụ (3)=(1)-(2)", r3[0], r3[1], r3[2], net, true),
            new("4", "Giá vốn hàng bán", r4[0], r4[1], r4[2], f.Cogs, true),
            new("5", "Lợi nhuận gộp về bán hàng và cung cấp dịch vụ (5)=(3)-(4)", r5[0], r5[1], r5[2], gross, true),
            new("6", "Chi phí bán hàng", r6[0], r6[1], r6[2], f.Selling, true),
            new("7", "Chi phí quản lý doanh nghiệp", r7[0], r7[1], r7[2], f.Admin, true),
            new("8", "Doanh thu hoạt động tài chính", null, null, null, f.FinIncome, true),
            new("8.1", "Trong đó: Lãi tiền gửi và lãi cho vay", null, null, null, f.InterestIncome, false),
            new("9", "Chi phí tài chính", null, null, null, f.FinExpense, true),
            new("9.1", "Trong đó: Chi phí lãi vay", null, null, null, f.Interest, false),
            new("9.1.a", "Chi phí lãi vay được trừ trong kỳ", null, null, null, f.Interest - f.Disallowed, false),
            new("9.1.b", "Phần chi phí lãi vay trong kỳ không được trừ chuyển sang kỳ sau theo quy định tại điểm b khoản 3 Điều 16", null, null, null, f.Disallowed, false),
            new("10", "Chi phí khấu hao phát sinh trong kỳ", null, null, null, f.Depreciation, true),
            new("11", "Lợi nhuận thuần từ hoạt động sản xuất kinh doanh trong kỳ (11)=(5)-(6)-(7)+(8)-(9)", null, null, null, l11, true),
            new("12", "Lợi nhuận thuần từ hoạt động sản xuất kinh doanh trong kỳ không bao gồm chênh lệch doanh thu và chi phí của hoạt động tài chính (12)=(11)-(8)+(9)",
                r12[0], r12[1], r12[2], l12, true),
            new("13", "Tổng lợi nhuận thuần từ hoạt động kinh doanh cộng chi phí lãi vay sau khi trừ lãi tiền gửi và lãi cho vay trong kỳ cộng chi phí khấu hao trong kỳ (13)=(11)+(9.1)-(8.1)+(10)",
                null, null, null, l13, true),
            new("14", "Tỷ lệ chi phí lãi vay sau khi trừ lãi tiền gửi và lãi cho vay phát sinh trong kỳ trên tổng lợi nhuận thuần từ hoạt động kinh doanh cộng chi phí lãi vay sau khi trừ lãi tiền gửi và lãi cho vay trong kỳ cộng chi phí khấu hao trong kỳ (14)=[(9.1)-(8.1)]/(13)",
                null, null, null, f.Ratio14, true, true),
            new("15", "Chi phí lãi vay của các kỳ trước chuyển sang, trong đó: (15)=(15.1)+(15.2)+(15.3)+(15.4)+(15.5)", null, null, null, carry.Values.Sum(), true),
        };
        for (var k = 1; k <= 5; k++)
            rows.Add(new($"15.{k}", $"Phần chi phí lãi vay không được trừ từ năm (n-{k}) chuyển sang kỳ tính thuế (n) — năm {f.Year - k}", null, null, null,
                carry.GetValueOrDefault(f.Year - k), false));
        rows.Add(new("16", "Tỷ lệ chi phí lãi vay sau khi trừ lãi tiền gửi và lãi cho vay phát sinh cộng chi phí lãi vay của các kỳ trước chuyển sang trên tổng lợi nhuận thuần từ hoạt động kinh doanh cộng chi phí lãi vay (sau khi trừ lãi tiền gửi và lãi cho vay) trong kỳ cộng chi phí khấu hao trong kỳ (16)=[(9.1)-(8.1)+(15)]/(13)",
            null, null, null, f.Ratio16, true, true));
        rows.Add(new("17", "Tỷ suất lợi nhuận sử dụng xác định giá giao dịch liên kết", null, null, null, null, true));
        for (var k = 0; k < rates.Count; k++)
            rows.Add(new($"17.{k + 1}", $"Tỷ suất {rates[k].Label}", rates[k].Hs, rates[k].Apa, null, rates[k].Actual, false, true));
        return rows;
    }
}
