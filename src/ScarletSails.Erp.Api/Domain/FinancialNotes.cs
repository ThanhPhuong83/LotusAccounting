namespace ScarletSails.Erp.Api.Domain;

/// <summary>Phát sinh trong kỳ theo TK × TK đối ứng; Closing = bút toán kết chuyển cuối kỳ (KC).</summary>
public sealed record NoteMovement(string Account, string Contra, bool Closing, decimal Debit, decimal Credit);

public sealed record NoteRow(string Label, decimal?[] Values, bool Bold = false, int Level = 0);

public sealed record NoteSection(string No, string Title, string[] Columns, List<NoteRow> Rows, string? Note = null);

/// <param name="Start">Số dư cuối ngày trước Từ ngày (đầu kỳ); TK theo dõi đối tượng tách theo đối tượng.</param>
/// <param name="End">Số dư cuối ngày Đến ngày.</param>
/// <param name="PrevMovements">Phát sinh cùng kỳ năm trước (cột so sánh của phần kết quả kinh doanh).</param>
/// <param name="PrevStart">Số dư đầu cùng kỳ năm trước (bảng biến động vốn chủ sở hữu); null = không lập phần năm trước.</param>
/// <param name="PrevEnd">Số dư cuối cùng kỳ năm trước.</param>
/// <param name="LoansStart">Khế ước đi vay còn dư nợ đầu kỳ (phân kỳ hạn — mục 7.1, 7.2); null = không lập.</param>
/// <param name="LoansEnd">Khế ước đi vay còn dư nợ cuối kỳ.</param>
public sealed record NoteInput(
    IReadOnlyDictionary<string, string> AccountNames,
    IReadOnlyDictionary<int, string> PartnerNames,
    IReadOnlyList<FsBalance> Start,
    IReadOnlyList<FsBalance> End,
    IReadOnlyList<NoteMovement> Movements,
    IReadOnlyList<NoteMovement> PrevMovements,
    IReadOnlyList<FsBalance>? PrevStart = null,
    IReadOnlyList<FsBalance>? PrevEnd = null,
    IReadOnlyList<LoanTermRow>? LoansStart = null,
    IReadOnlyList<LoanTermRow>? LoansEnd = null);

/// <summary>
/// Thuyết minh báo cáo tài chính (B09) — các bảng số liệu chi tiết lập được từ sổ sách.
/// Phần thuyết minh bằng lời (chính sách kế toán, sự kiện sau ngày kết thúc kỳ…) kế toán tự soạn.
/// </summary>
public static class FinancialNotes
{
    public const string Disclaimer =
        "Các bảng số liệu thuyết minh lập từ sổ sách. Phần thuyết minh bằng lời (đặc điểm hoạt động, chính sách kế toán, sự kiện sau ngày kết thúc kỳ…) kế toán tự soạn theo mẫu B09.";

    private const int TopPartners = 10;

    private static bool Match(string account, IEnumerable<string> prefixes) => prefixes.Any(p => account.StartsWith(p, StringComparison.Ordinal));

    public static List<NoteSection> Build(NoteInput d)
    {
        string Name(string acc) => d.AccountNames.TryGetValue(acc, out var n) ? $"{acc} – {n}" : acc;
        decimal Bal(IReadOnlyList<FsBalance> list, params string[] p) => list.Where(b => Match(b.Account, p)).Sum(b => b.NetDebit);
        IEnumerable<string> Accounts(params string[] p) => d.Start.Select(b => b.Account).Concat(d.End.Select(b => b.Account))
            .Concat(d.Movements.Select(m => m.Account)).Where(a => Match(a, p)).Distinct().Order(StringComparer.Ordinal);
        decimal Dr(IReadOnlyList<NoteMovement> ms, params string[] p) => ms.Where(m => Match(m.Account, p)).Sum(m => m.Debit);
        decimal Cr(IReadOnlyList<NoteMovement> ms, params string[] p) => ms.Where(m => Match(m.Account, p)).Sum(m => m.Credit);
        // Phát sinh kết quả kinh doanh: bỏ bút toán kết chuyển.
        decimal PlCr(IReadOnlyList<NoteMovement> ms, params string[] p) => ms.Where(m => !m.Closing && Match(m.Account, p)).Sum(m => m.Credit - m.Debit);
        decimal PlDr(IReadOnlyList<NoteMovement> ms, params string[] p) => -PlCr(ms, p);

        var sections = new List<NoteSection>();
        string[] balCols = ["Cuối kỳ", "Đầu kỳ"];
        string[] pl = ["Kỳ này", "Cùng kỳ năm trước"];
        string[] roll = ["Đầu kỳ", "Tăng trong kỳ", "Giảm trong kỳ", "Cuối kỳ"];

        NoteRow Total(List<NoteRow> rows, string label = "Cộng")
        {
            var width = rows.Count == 0 ? 0 : rows.Max(r => r.Values.Length);
            return new NoteRow(label, Enumerable.Range(0, width).Select(i => (decimal?)rows.Where(r => r.Level == 0 && !r.Bold).Sum(r => r.Values[i] ?? 0)).ToArray(), true);
        }

        // 1. Tiền
        {
            var rows = Accounts("111", "112", "113").Select(a => new NoteRow(Name(a), [Bal(d.End, a), Bal(d.Start, a)])).ToList();
            rows.Add(Total(rows));
            sections.Add(new NoteSection("1", "Tiền và các khoản tương đương tiền", balCols, rows));
        }

        // 2, 5. Công nợ theo đối tượng (lớn nhất trước, phần còn lại gộp một dòng)
        NoteSection Partners(string no, string title, string account, bool debitSide)
        {
            Dictionary<int, decimal> Side(IReadOnlyList<FsBalance> list) => list.Where(b => b.PartnerId is not null && Match(b.Account, [account]))
                .GroupBy(b => b.PartnerId!.Value).Select(g => (g.Key, V: debitSide ? g.Sum(b => b.NetDebit) : -g.Sum(b => b.NetDebit)))
                .Where(x => x.V > 0).ToDictionary(x => x.Key, x => x.V);
            var end = Side(d.End);
            var start = Side(d.Start);
            var ids = end.Keys.Union(start.Keys).OrderByDescending(id => end.GetValueOrDefault(id)).ThenByDescending(id => start.GetValueOrDefault(id)).ToList();
            var rows = ids.Take(TopPartners)
                .Select(id => new NoteRow(d.PartnerNames.GetValueOrDefault(id) ?? $"#{id}", [end.GetValueOrDefault(id), start.GetValueOrDefault(id)])).ToList();
            var rest = ids.Skip(TopPartners).ToList();
            if (rest.Count > 0)
                rows.Add(new NoteRow($"Các đối tượng khác ({rest.Count})", [rest.Sum(end.GetValueOrDefault), rest.Sum(start.GetValueOrDefault)]));
            rows.Add(Total(rows));
            return new NoteSection(no, title, balCols, rows, debitSide ? $"Dư Nợ TK {account} theo từng đối tượng." : $"Dư Có TK {account} theo từng đối tượng.");
        }
        sections.Add(Partners("2", "Phải thu của khách hàng", "131", true));

        // 3. Hàng tồn kho
        {
            var rows = Accounts("151", "152", "153", "154", "155", "156", "157").Select(a => new NoteRow(Name(a), [Bal(d.End, a), Bal(d.Start, a)])).ToList();
            rows.Add(Total(rows));
            sections.Add(new NoteSection("3", "Hàng tồn kho", balCols, rows, "Giá gốc; chưa trừ dự phòng giảm giá."));
        }

        // 4. Tăng, giảm tài sản cố định
        {
            (string Asset, string Dep)[] groups = [("211", "2141"), ("212", "2142"), ("213", "2143")];
            decimal?[] Row(Func<string, string, decimal> f)
            {
                var v = groups.Select(g => f(g.Asset, g.Dep)).ToList();
                return [.. v.Select(x => (decimal?)x), v.Sum()];
            }
            decimal?[] Empty() => new decimal?[groups.Length + 1];
            var rows = new List<NoteRow>
            {
                new("Nguyên giá", Empty(), true),
                new("Số dư đầu kỳ", Row((a, _) => Bal(d.Start, a)), false, 1),
                new("Tăng trong kỳ", Row((a, _) => Dr(d.Movements, a)), false, 1),
                new("Giảm trong kỳ", Row((a, _) => Cr(d.Movements, a)), false, 1),
                new("Số dư cuối kỳ", Row((a, _) => Bal(d.End, a)), true, 1),
                new("Giá trị hao mòn luỹ kế", Empty(), true),
                new("Số dư đầu kỳ", Row((_, x) => -Bal(d.Start, x)), false, 1),
                new("Khấu hao trong kỳ", Row((_, x) => Cr(d.Movements, x)), false, 1),
                new("Giảm trong kỳ", Row((_, x) => Dr(d.Movements, x)), false, 1),
                new("Số dư cuối kỳ", Row((_, x) => -Bal(d.End, x)), true, 1),
                new("Giá trị còn lại", Empty(), true),
                new("Tại ngày đầu kỳ", Row((a, x) => Bal(d.Start, a) + Bal(d.Start, x)), false, 1),
                new("Tại ngày cuối kỳ", Row((a, x) => Bal(d.End, a) + Bal(d.End, x)), true, 1),
            };
            sections.Add(new NoteSection("4", "Tăng, giảm tài sản cố định", ["TSCĐ hữu hình", "TSCĐ thuê tài chính", "TSCĐ vô hình", "Cộng"], rows));
        }

        sections.Add(Partners("5", "Phải trả người bán", "331", false));

        // 6, 7, 8. Bảng đầu kỳ – tăng – giảm – cuối kỳ của TK dư Có
        NoteSection Roll(string no, string title, string[] prefixes, string[] cols, string? note = null)
        {
            var rows = Accounts(prefixes).Select(a => new NoteRow(Name(a),
                [-Bal(d.Start, a), Cr(d.Movements, a), Dr(d.Movements, a), -Bal(d.End, a)])).ToList();
            rows.Add(Total(rows));
            return new NoteSection(no, title, cols, rows, note);
        }
        sections.Add(Roll("6", "Thuế và các khoản phải nộp Nhà nước", ["333"], ["Đầu kỳ", "Số phải nộp trong kỳ", "Số đã nộp, khấu trừ", "Cuối kỳ"],
            "Số âm: nộp thừa / còn được khấu trừ."));
        sections.Add(Roll("7", "Vay và nợ thuê tài chính", ["341"], roll));
        if (d.LoansEnd is not null && d.LoansStart is not null && (Bal(d.Start, "341") != 0 || Bal(d.End, "341") != 0))
            sections.AddRange(LoanSections(d.Start, d.End, d.LoansStart, d.LoansEnd));
        sections.Add(EquityChanges(d));

        // 9. Doanh thu
        {
            var rows = new List<NoteRow>();
            foreach (var a in Accounts("511")) rows.Add(new NoteRow(Name(a), [PlCr(d.Movements, a), PlCr(d.PrevMovements, a)], false, 1));
            var gross = new NoteRow("Tổng doanh thu bán hàng và cung cấp dịch vụ", [PlCr(d.Movements, "511"), PlCr(d.PrevMovements, "511")], true);
            rows.Insert(0, gross);
            var deductions = Accounts("521").Select(a => new NoteRow(Name(a), [PlDr(d.Movements, a), PlDr(d.PrevMovements, a)], false, 1)).ToList();
            rows.Add(new NoteRow("Các khoản giảm trừ doanh thu", [PlDr(d.Movements, "521"), PlDr(d.PrevMovements, "521")], true));
            rows.AddRange(deductions);
            rows.Add(new NoteRow("Doanh thu thuần", [PlCr(d.Movements, "511") - PlDr(d.Movements, "521"), PlCr(d.PrevMovements, "511") - PlDr(d.PrevMovements, "521")], true));
            rows.Add(new NoteRow("Doanh thu hoạt động tài chính", [PlCr(d.Movements, "515"), PlCr(d.PrevMovements, "515")], true));
            rows.Add(new NoteRow("Thu nhập khác", [PlCr(d.Movements, "711"), PlCr(d.PrevMovements, "711")], true));
            sections.Add(new NoteSection("9", "Doanh thu", pl, rows));
        }

        // 10. Giá vốn và chi phí
        {
            var rows = new List<NoteRow>
            {
                new("Giá vốn hàng bán", [PlDr(d.Movements, "632"), PlDr(d.PrevMovements, "632")], true),
                new("Chi phí tài chính", [PlDr(d.Movements, "635"), PlDr(d.PrevMovements, "635")], true),
                new("Trong đó: chi phí lãi vay",
                    [d.Movements.Where(m => !m.Closing && Match(m.Account, ["635"]) && Match(m.Contra, ["335", "341"])).Sum(m => m.Debit - m.Credit),
                     d.PrevMovements.Where(m => !m.Closing && Match(m.Account, ["635"]) && Match(m.Contra, ["335", "341"])).Sum(m => m.Debit - m.Credit)], false, 1),
            };
            foreach (var (p, label) in new[] { ("641", "Chi phí bán hàng"), ("642", "Chi phí quản lý doanh nghiệp") })
            {
                rows.Add(new NoteRow(label, [PlDr(d.Movements, p), PlDr(d.PrevMovements, p)], true));
                rows.AddRange(Accounts(p).Select(a => new NoteRow(Name(a), [PlDr(d.Movements, a), PlDr(d.PrevMovements, a)], false, 1)));
            }
            rows.Add(new NoteRow("Chi phí khác", [PlDr(d.Movements, "811"), PlDr(d.PrevMovements, "811")], true));
            sections.Add(new NoteSection("10", "Giá vốn hàng bán và chi phí", pl, rows));
        }

        // 11. Chi phí sản xuất, kinh doanh theo yếu tố
        {
            (string Label, string[] Contras)[] factors =
            [
                ("Chi phí nguyên liệu, vật liệu, công cụ dụng cụ", ["152", "153", "242"]),
                ("Chi phí nhân công", ["334", "3382", "3383", "3384", "3386"]),
                ("Chi phí khấu hao tài sản cố định", ["214"]),
                ("Chi phí dịch vụ mua ngoài", ["331", "111", "112", "141"]),
            ];
            decimal Factor(IReadOnlyList<NoteMovement> ms, string[]? contras)
                => ms.Where(m => !m.Closing && Match(m.Account, ["621", "622", "623", "627", "641", "642"]) && !Match(m.Contra, ["154", "911", "632"])
                        && (contras is null
                            ? !factors.Any(f => Match(m.Contra, f.Contras))
                            : Match(m.Contra, contras)))
                    .Sum(m => m.Debit - m.Credit);
            var rows = factors.Select(f => new NoteRow(f.Label, [Factor(d.Movements, f.Contras), Factor(d.PrevMovements, f.Contras)])).ToList();
            rows.Add(new NoteRow("Chi phí khác bằng tiền và khác", [Factor(d.Movements, null), Factor(d.PrevMovements, null)]));
            rows.Add(Total(rows));
            sections.Add(new NoteSection("11", "Chi phí sản xuất, kinh doanh theo yếu tố", pl, rows,
                "Phát sinh Nợ TK 621, 622, 623, 627, 641, 642 phân loại theo TK đối ứng."));
        }

        return sections;
    }

    /// <summary>Các cột của bảng đối chiếu biến động vốn chủ sở hữu (TK 411 không chi tiết tính vào cột vốn góp).</summary>
    /// <summary>
    /// 7.1 vay theo kỳ hạn (cuối kỳ / đầu kỳ, khớp B01 [320] / [338]) và 7.2 chi tiết khế ước cuối kỳ (lãi suất, dư nợ, ngắn hạn, dài hạn; dư nợ không gắn
    /// khế ước một dòng riêng).
    /// </summary>
    public static List<NoteSection> LoanSections(IReadOnlyList<FsBalance> start, IReadOnlyList<FsBalance> end, IReadOnlyList<LoanTermRow> loansStart,
        IReadOnlyList<LoanTermRow> loansEnd)
    {
        var e = LoanTerms.Split(end, loansEnd);
        var b = LoanTerms.Split(start, loansStart);
        var byTerm = new NoteSection("7.1", "Vay và nợ thuê tài chính theo kỳ hạn", ["Cuối kỳ", "Đầu kỳ"],
        [
            new("a) Vay và nợ thuê tài chính ngắn hạn", [e.Short, b.Short], true),
            new("Vay ngắn hạn", [e.Short - e.CurrentPortion, b.Short - b.CurrentPortion], false, 1),
            new("Nợ vay dài hạn đến hạn trả (trong 12 tháng tới)", [e.CurrentPortion, b.CurrentPortion], false, 1),
            new("b) Vay và nợ thuê tài chính dài hạn", [e.Long, b.Long], true),
            new("Cộng", [e.Total, b.Total], true),
        ], "Theo khế ước vay: gốc đến hạn trả sau 12 tháng kể từ ngày lập báo cáo là dài hạn (khớp B01 mã 338), còn lại ngắn hạn (mã 320). "
           + "Dư nợ không gắn khế ước, khế ước chưa có lịch trả nợ / ngày đáo hạn xếp ngắn hạn.");
        string D(DateTime? d) => d is DateTime x ? x.ToString("dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture) : "chưa có";
        string Rate(decimal r) => r.ToString("0.####", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
        var rows = loansEnd.Select(l => new NoteRow(
            $"{l.Code}{(string.IsNullOrWhiteSpace(l.Lender) ? "" : " – " + l.Lender)} ({l.Currency}, lãi suất {Rate(l.InterestRate)}%/năm, đáo hạn {D(l.Maturity)})"
            + (l.LongTermVnd is null ? " *" : ""),
            [l.OutstandingVnd, l.ShortTermVnd, l.LongTermVnd ?? 0])).ToList();
        var unlinked = e.Total - loansEnd.Sum(l => l.OutstandingVnd);
        if (unlinked != 0) rows.Add(new NoteRow("Dư nợ không gắn khế ước vay", [unlinked, unlinked, 0]));
        rows.Add(new NoteRow("Cộng", [rows.Sum(r => r.Values[0] ?? 0), rows.Sum(r => r.Values[1] ?? 0), rows.Sum(r => r.Values[2] ?? 0)], true));
        var detail = new NoteSection("7.2", "Chi tiết khế ước vay cuối kỳ", ["Dư nợ cuối kỳ", "Trong đó: ngắn hạn", "Trong đó: dài hạn"], rows,
            loansEnd.Any(l => l.LongTermVnd is null) ? "* Chưa có lịch trả nợ / ngày đáo hạn — xếp ngắn hạn." : null);
        return [byTerm, detail];
    }

    public static readonly (string Prefix, string Title)[] EquityColumns =
    [
        ("4111", "Vốn góp của chủ sở hữu"),
        ("4112", "Thặng dư vốn cổ phần"),
        ("4113", "Quyền chọn chuyển đổi trái phiếu"),
        ("4118", "Vốn khác của chủ sở hữu"),
        ("412", "Chênh lệch đánh giá lại tài sản"),
        ("413", "Chênh lệch tỷ giá"),
        ("414", "Quỹ đầu tư phát triển"),
        ("418", "Quỹ khác thuộc vốn chủ sở hữu"),
        ("419", "Cổ phiếu quỹ"),
        ("421", "LNST chưa phân phối"),
        ("441", "Nguồn vốn đầu tư XDCB"),
    ];

    private static int EquityColumn(string account)
    {
        if (account == "411") return 0;
        for (var i = 0; i < EquityColumns.Length; i++)
            if (account.StartsWith(EquityColumns[i].Prefix, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>
    /// Bảng đối chiếu biến động vốn chủ sở hữu: mỗi cột một khoản mục vốn, các dòng đầu kỳ – tăng – lãi – giảm – lỗ – cuối kỳ.
    /// Lãi/lỗ là phát sinh đối ứng TK 911; bút toán chuyển trong cùng một cột (vd 4211 ↔ 4212) không tính tăng/giảm.
    /// Chỉ hiện cột có số liệu (luôn có vốn góp và LNST chưa phân phối) và cột Cộng.
    /// </summary>
    public static NoteSection EquityChanges(NoteInput d)
    {
        var n = EquityColumns.Length;
        decimal[] Bal(IReadOnlyList<FsBalance> list)
        {
            var v = new decimal[n];
            foreach (var b in list) { var c = EquityColumn(b.Account); if (c >= 0) v[c] -= b.NetDebit; }
            return v;
        }
        (decimal[] Start, decimal[] Inc, decimal[] Profit, decimal[] Dec, decimal[] Loss, decimal[] End) Block(
            IReadOnlyList<FsBalance> start, IReadOnlyList<FsBalance> end, IReadOnlyList<NoteMovement> moves)
        {
            decimal[] inc = new decimal[n], profit = new decimal[n], dec = new decimal[n], loss = new decimal[n];
            foreach (var m in moves)
            {
                var c = EquityColumn(m.Account);
                if (c < 0 || EquityColumn(m.Contra) == c) continue;
                if (Match(m.Contra, ["911"])) { profit[c] += m.Credit; loss[c] += m.Debit; }
                else { inc[c] += m.Credit; dec[c] += m.Debit; }
            }
            return (Bal(start), inc, profit, dec, loss, Bal(end));
        }
        var cur = Block(d.Start, d.End, d.Movements);
        var prev = d.PrevStart is not null && d.PrevEnd is not null ? Block(d.PrevStart, d.PrevEnd, d.PrevMovements) : default;
        var blocks = prev.Start is null ? [cur] : new[] { prev, cur };
        bool Used(int i) => blocks.Any(x => x.Start[i] != 0 || x.End[i] != 0 || x.Inc[i] != 0 || x.Dec[i] != 0 || x.Profit[i] != 0 || x.Loss[i] != 0);
        var keep = Enumerable.Range(0, n).Where(i => i == 0 || EquityColumns[i].Prefix == "421" || Used(i)).ToList();
        NoteRow Row(string label, decimal[] v, bool bold = false, int level = 0)
            => new(label, [.. keep.Select(i => (decimal?)v[i]), keep.Sum(i => v[i])], bold, level);
        List<NoteRow> Rows(string suffix, (decimal[] Start, decimal[] Inc, decimal[] Profit, decimal[] Dec, decimal[] Loss, decimal[] End) x, int level) =>
        [
            Row($"Số dư đầu {suffix}", x.Start, true, level),
            Row("Tăng vốn, tăng khác", x.Inc, false, level),
            Row("Lãi", x.Profit, false, level),
            Row("Giảm vốn, giảm khác", x.Dec, false, level),
            Row("Lỗ", x.Loss, false, level),
            Row($"Số dư cuối {suffix}", x.End, true, level),
        ];
        var rows = new List<NoteRow>();
        if (prev.Start is not null) rows.AddRange(Rows("cùng kỳ năm trước", prev, 0));
        rows.AddRange(Rows("kỳ này", cur, 0));
        return new NoteSection("8", "Vốn chủ sở hữu — bảng đối chiếu biến động", [.. keep.Select(i => EquityColumns[i].Title), "Cộng"], rows,
            "Lãi/lỗ: kết chuyển từ TK 911. Cổ phiếu quỹ (419) mang dấu âm.");
    }

    // ------------------------------------------------------------------ phần thuyết minh bằng lời

    /// <summary>Các phần thuyết minh bằng lời theo bố cục mẫu B09; After = đặt sau các bảng số liệu.</summary>
    public static readonly (string Key, string No, string Title, bool After)[] TextParts =
    [
        ("operation", "I", "Đặc điểm hoạt động của doanh nghiệp", false),
        ("period", "II", "Kỳ kế toán, đơn vị tiền tệ sử dụng trong kế toán", false),
        ("standards", "III", "Chuẩn mực và chế độ kế toán áp dụng", false),
        ("policies", "IV", "Các chính sách kế toán áp dụng", false),
        ("other", "VI", "Những thông tin khác", true),
    ];

    /// <summary>Số La Mã của phần bảng số liệu (nằm giữa IV và VI).</summary>
    public const string TablesPartNo = "V";
    public const string TablesPartTitle = "Thông tin bổ sung cho các khoản mục trình bày trong báo cáo tài chính";

    /// <summary>Nội dung gợi ý khi kế toán chưa soạn: phần [...] cần điền theo thực tế doanh nghiệp.</summary>
    public static string DefaultText(string key) => key switch
    {
        "operation" =>
            "1. Hình thức sở hữu vốn: [...]\n2. Lĩnh vực kinh doanh: [...]\n3. Ngành nghề kinh doanh: [...]\n" +
            "4. Chu kỳ sản xuất, kinh doanh thông thường: [12 tháng]\n5. Số lao động cuối kỳ: [...]",
        "period" =>
            "1. Kỳ kế toán năm bắt đầu từ ngày 01/01 và kết thúc vào ngày 31/12.\n" +
            "2. Đơn vị tiền tệ sử dụng trong kế toán: Đồng Việt Nam (VND).",
        "standards" =>
            "1. Chế độ kế toán áp dụng: Chế độ kế toán doanh nghiệp hiện hành do Bộ Tài chính ban hành [ghi số, ngày văn bản].\n" +
            "2. Tuyên bố về việc tuân thủ chuẩn mực kế toán và chế độ kế toán: [...]",
        "policies" =>
            "1. Nguyên tắc ghi nhận tiền và các khoản tương đương tiền: [...]\n" +
            "2. Nguyên tắc ghi nhận hàng tồn kho: theo giá gốc; giá xuất kho theo phương pháp đã chọn cho từng mặt hàng (bình quân / nhập trước xuất trước / đích danh theo lô); hạch toán theo phương pháp kê khai thường xuyên.\n" +
            "3. Nguyên tắc ghi nhận và khấu hao tài sản cố định: theo nguyên giá; khấu hao theo phương pháp đường thẳng.\n" +
            "4. Nguyên tắc ghi nhận doanh thu: [...]\n" +
            "5. Nguyên tắc chuyển đổi ngoại tệ: theo tỷ giá giao dịch thực tế; số dư gốc ngoại tệ đánh giá lại cuối kỳ.",
        "other" =>
            "1. Những sự kiện phát sinh sau ngày kết thúc kỳ kế toán: [...]\n" +
            "2. Thông tin về các bên liên quan: [...]\n3. Những thông tin khác: [...]",
        _ => "",
    };
}
