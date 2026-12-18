using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Hoàn thiện kế toán: khấu hao theo ngày, kết chuyển 4212 → 4211, B03 gián tiếp, B09, thuế suất dòng thuế ghi tay.</summary>
public class AccountingCompletionTests
{
    private static DateTime D(int y, int m, int d) => new(y, m, d);

    // ------------------------------------------------------------------ khấu hao

    [Fact]
    public void Whole_month_method_keeps_old_rules()
    {
        // Bắt đầu giữa tháng vẫn tính trọn tháng; tháng có ngày ghi giảm thôi tính.
        Assert.Equal(3_100_000, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 0, D(2026, 1, 20), null, 2026, 1, false));
        Assert.Equal(0, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 0, D(2026, 1, 20), null, 2025, 12, false));
        Assert.Equal(0, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 0, D(2026, 1, 1), D(2026, 3, 31), 2026, 3, false));
        Assert.Equal(3_100_000, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 0, D(2026, 1, 1), D(2026, 4, 1), 2026, 3, false));
    }

    [Fact]
    public void By_day_method_prorates_first_and_disposal_month()
    {
        // 3.100.000/tháng; tháng 01 dùng từ ngày 11 → 21/31 ngày.
        Assert.Equal(2_100_000, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 0, D(2026, 1, 11), null, 2026, 1, true));
        // Trọn tháng giữa kỳ.
        Assert.Equal(3_100_000, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 2_100_000, D(2026, 1, 11), null, 2026, 2, true));
        // Ghi giảm ngày 16/03: tính 15/31 ngày (thôi tính từ chính ngày ghi giảm).
        Assert.Equal(1_500_000, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 5_200_000, D(2026, 1, 11), D(2026, 3, 16), 2026, 3, true));
        // Ghi giảm ngày 01: không còn ngày nào trong tháng.
        Assert.Equal(0, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 5_200_000, D(2026, 1, 11), D(2026, 3, 1), 2026, 3, true));
        // Sau tháng ghi giảm.
        Assert.Equal(0, PeriodEndRules.DepreciationForMonth(31_000_000, 10, 5_200_000, D(2026, 1, 11), D(2026, 3, 16), 2026, 4, true));
    }

    [Fact]
    public void By_day_method_never_exceeds_residual_and_reaches_zero()
    {
        // Tháng lẻ đầu làm lịch kéo dài thêm một tháng; tháng cuối chỉ nhận phần còn lại.
        decimal cost = 31_000_000, acc = 0;
        var start = D(2026, 1, 11);
        var months = 0;
        for (var i = 0; i < 24 && acc < cost; i++)
        {
            var dt = start.AddMonths(i);
            acc += PeriodEndRules.DepreciationForMonth(cost, 10, acc, start, null, dt.Year, dt.Month, true);
            months++;
        }
        Assert.Equal(cost, acc);
        Assert.Equal(11, months);
    }

    // ------------------------------------------------------------------ 4212 → 4211

    [Fact]
    public void Retained_carry_moves_profit_and_loss()
    {
        var profit = PeriodEndRules.RetainedCarry(-39_000_000)!;
        Assert.Equal(("4212", "4211", 39_000_000m), (profit.Debit, profit.Credit, profit.Amount));
        var loss = PeriodEndRules.RetainedCarry(2_000_000)!;
        Assert.Equal(("4211", "4212", 2_000_000m), (loss.Debit, loss.Credit, loss.Amount));
        Assert.Null(PeriodEndRules.RetainedCarry(0));
    }

    // ------------------------------------------------------------------ B03 gián tiếp

    private sealed record Entry(string Debit, string Credit, decimal Amount);

    private static List<FsMovement> Movements(IEnumerable<Entry> entries)
        => entries.SelectMany(e => new[] { new FsMovement(e.Debit, e.Credit, e.Amount, 0), new FsMovement(e.Credit, e.Debit, 0, e.Amount) })
            .GroupBy(m => (m.Account, m.Contra)).Select(g => new FsMovement(g.Key.Account, g.Key.Contra, g.Sum(m => m.Debit), g.Sum(m => m.Credit)))
            .ToList();

    private static List<FsBalance> Apply(IEnumerable<FsBalance> opening, IEnumerable<Entry> entries)
        => opening.Select(b => (b.Account, b.NetDebit))
            .Concat(entries.SelectMany(e => new[] { (e.Debit, e.Amount), (e.Credit, -e.Amount) }))
            .GroupBy(x => x.Item1).Select(g => new FsBalance(g.Key, null, g.Sum(x => x.Item2))).Where(b => b.NetDebit != 0).ToList();

    private static readonly FsBalance[] Opening = [new("1111", null, 100), new("2112", null, 60), new("4111", null, -160)];

    private static readonly Entry[] Period =
    [
        new("131", "5111", 50), new("131", "33311", 5),   // bán chịu
        new("1121", "131", 40),                            // thu tiền
        new("1561", "1111", 30),                           // mua hàng trả tiền
        new("632", "1561", 20),                            // giá vốn
        new("6424", "2141", 3),                            // khấu hao
        new("6421", "334", 10), new("334", "1111", 8),     // lương
        new("2112", "1121", 15),                           // mua TSCĐ trả tiền
    ];

    [Fact]
    public void Dividends_paid_through_332_go_to_line_36_and_payable_to_319()
    {
        // TT99/2025: chia cổ tức Nợ 421 / Có 332; trả Nợ 332 / Có 112. Khoản trả qua 3388 (cách cũ) vẫn ở dòng chi khác 07.
        Entry[] entries = [new("4212", "332", 30), new("332", "1121", 20), new("3388", "1121", 5), new("4212", "3388", 5)];
        var direct = FinancialReports.Evaluate(FinancialReports.CashFlow, new FsData([], Movements(entries)), 100);
        Assert.Equal(-20, direct["36"]);
        Assert.Equal(-5, direct["07"]);
        Assert.Equal(75, direct["70"]);
        var end = Apply(Opening, entries);
        var indirect = FinancialReports.Evaluate(FinancialReports.CashFlowIndirect, new FsData(end, Movements(entries), Opening), 100);
        Assert.Equal(-20, indirect["36"]);
        Assert.Equal(75, indirect["70"]);
        var bs = FinancialReports.Evaluate(FinancialReports.BalanceSheet, new FsData(end, []));
        Assert.Equal(10, bs["319"]);      // 332 còn phải trả 10
        Assert.Empty(FinancialReports.UnmappedAccounts(FinancialReports.BalanceSheet, end));
    }

    [Fact]
    public void Indirect_cash_flow_reconciles_to_cash_balance()
    {
        var end = Apply(Opening, Period);
        var v = FinancialReports.Evaluate(FinancialReports.CashFlowIndirect, new FsData(end, Movements(Period), Opening), 100);
        Assert.Equal(17, v["01"]);        // 50 − 20 − 3 − 10
        Assert.Equal(3, v["02"]);
        Assert.Equal(20, v["08"]);
        Assert.Equal(-15, v["09"]);       // phải thu tăng 15
        Assert.Equal(-10, v["10"]);       // tồn kho tăng 10
        Assert.Equal(7, v["11"]);         // thuế + lương phải trả tăng 7
        Assert.Equal(0, v["16"]);         // không có phần chưa giải thích
        Assert.Equal(2, v["20"]);
        Assert.Equal(-15, v["21"]);
        Assert.Equal(-13, v["50"]);
        Assert.Equal(87, v["70"]);
        Assert.Equal(end.Where(b => b.Account.StartsWith("11")).Sum(b => b.NetDebit), v["70"]);

        // Lợi nhuận trước thuế khớp B02.
        var b02 = FinancialReports.Evaluate(FinancialReports.IncomeStatement, new FsData([], Movements(Period)));
        Assert.Equal(b02["50"], v["01"]);
        // Cùng tổng với phương pháp trực tiếp.
        var direct = FinancialReports.Evaluate(FinancialReports.CashFlow, new FsData([], Movements(Period)), 100);
        Assert.Equal(direct["20"], v["20"]);
        Assert.Equal(direct["70"], v["70"]);
    }

    [Fact]
    public void Indirect_cash_flow_excludes_asset_bought_on_credit()
    {
        // Mua TSCĐ chưa trả tiền (kèm thuế GTGT TSCĐ): không có tiền; phải trả tăng phần TSCĐ bị loại khỏi dòng 11,
        // phần thuế GTGT tăng cả phải thu (09) lẫn phải trả (11) nên tự bù → dòng 16 không phải gánh.
        Entry[] entries = [.. Period, new("2112", "331", 12), new("1332", "331", 1)];
        var end = Apply(Opening, entries);
        var v = FinancialReports.Evaluate(FinancialReports.CashFlowIndirect, new FsData(end, Movements(entries), Opening), 100);
        Assert.Equal(-16, v["09"]);
        Assert.Equal(8, v["11"]);
        Assert.Equal(0, v["16"]);
        Assert.Equal(87, v["70"]);
    }

    [Fact]
    public void Balance_sheet_splits_provisions_by_kind()
    {
        FsBalance[] b = [new("2291", null, -1), new("2292", null, -2), new("2293", null, -3), new("2294", null, -4), new("158", null, 9)];
        var v = FinancialReports.Evaluate(FinancialReports.BalanceSheet, new FsData(b, []));
        Assert.Equal(-1, v["122"]);
        Assert.Equal(-2, v["254"]);
        Assert.Equal(-3, v["137"]);
        Assert.Equal(-4, v["149"]);
        Assert.Equal(5, v["140"]);
        Assert.Empty(FinancialReports.UnmappedAccounts(FinancialReports.BalanceSheet, b));
    }

    // ------------------------------------------------------------------ B09

    private static NoteInput Notes(IEnumerable<FsBalance> start, IEnumerable<FsBalance> end, IEnumerable<NoteMovement> moves,
        Dictionary<int, string>? partners = null)
        => new(new Dictionary<string, string> { ["1111"] = "Tiền Việt Nam", ["2112"] = "Máy móc" }, partners ?? [],
            start.ToList(), end.ToList(), moves.ToList(), []);

    [Fact]
    public void Notes_fixed_asset_roll_forward()
    {
        FsBalance[] start = [new("2112", null, 60), new("2141", null, -10)];
        FsBalance[] end = [new("2112", null, 70), new("2141", null, -8)];
        NoteMovement[] moves =
        [
            new("2112", "1121", false, 15, 0), new("6424", "2141", false, 3, 0), new("2141", "6424", false, 0, 3),
            new("2141", "2112", false, 5, 0), new("2112", "2141", false, 0, 5),
        ];
        var s = FinancialNotes.Build(Notes(start, end, moves)).Single(x => x.No == "4");
        decimal? Tangible(int row) => s.Rows[row].Values[0];
        Assert.Equal([60m, 15m, 5m, 70m], new[] { Tangible(1), Tangible(2), Tangible(3), Tangible(4) });
        Assert.Equal([10m, 3m, 5m, 8m], new[] { Tangible(6), Tangible(7), Tangible(8), Tangible(9) });
        Assert.Equal(50, Tangible(11));
        Assert.Equal(62, Tangible(12));
        Assert.Equal(62, s.Rows[12].Values[3]);   // cột Cộng
    }

    [Fact]
    public void Notes_cash_and_receivables_by_partner()
    {
        var partners = Enumerable.Range(1, 12).ToDictionary(i => i, i => $"KH {i:00}");
        var end = partners.Keys.Select(i => new FsBalance("131", i, i * 1_000)).Append(new FsBalance("1111", null, 500)).Append(new FsBalance("131", 99, -700)).ToList();
        var sections = FinancialNotes.Build(Notes([new FsBalance("1111", null, 300)], end, [], partners));
        var cash = sections.Single(x => x.No == "1");
        Assert.Equal("1111 – Tiền Việt Nam", cash.Rows[0].Label);
        Assert.Equal([500m, 300m], cash.Rows[^1].Values);

        var ar = sections.Single(x => x.No == "2");
        Assert.Equal("KH 12", ar.Rows[0].Label);                   // lớn nhất trước
        Assert.Equal("Các đối tượng khác (2)", ar.Rows[10].Label);  // 12 khách dư Nợ: 10 dòng + gộp 2
        Assert.Equal(3_000m, ar.Rows[10].Values[0]);
        Assert.Equal(78_000m, ar.Rows[^1].Values[0]);               // khách dư Có (trả trước) không tính vào phải thu
    }

    [Fact]
    public void Notes_revenue_excludes_closing_entries_and_costs_by_factor()
    {
        NoteMovement[] moves =
        [
            new("5111", "131", false, 0, 50), new("5111", "911", true, 50, 0),
            new("5211", "131", false, 4, 0),
            new("6421", "334", false, 10, 0), new("6424", "2141", false, 3, 0), new("6427", "1121", false, 2, 0),
            new("6428", "3388", false, 1, 0), new("6421", "911", true, 0, 10),
        ];
        var sections = FinancialNotes.Build(Notes([], [], moves));
        var rev = sections.Single(x => x.No == "9");
        Assert.Equal(50, rev.Rows[0].Values[0]);
        Assert.Equal(46, rev.Rows.Single(r => r.Label == "Doanh thu thuần").Values[0]);
        var factors = sections.Single(x => x.No == "11");
        Assert.Equal([0m, 10m, 3m, 2m, 1m, 16m], factors.Rows.Select(r => r.Values[0]!.Value).ToArray());
    }

    // ------------------------------------------------------------------ dòng thuế ghi tay

    private static readonly Dictionary<string, AccountInfo> Accounts = new()
    {
        ["1111"] = new("1111", "Tiền VN", true, false, true),
        ["1331"] = new("1331", "Thuế GTGT được khấu trừ", true, false, true),
        ["33311"] = new("33311", "Thuế GTGT đầu ra", true, false, true),
        ["6427"] = new("6427", "Dịch vụ mua ngoài", true, false, true),
    };

    [Fact]
    public void Manual_vat_line_keeps_rate_and_base_in_vnd()
    {
        var lines = VoucherRules.NormalizeLines(VoucherTypes.Get("PK"), null, null, "USD", 25_000,
            [new("6427", "1111", 100, null, null, null), new("1331", "1111", 10, null, null, null, 10, 100)], Accounts);
        Assert.Null(lines[0].VatRate);
        Assert.Equal(10, lines[1].VatRate);
        Assert.Equal(2_500_000, lines[1].VatBaseVnd);
    }

    [Fact]
    public void Manual_vat_line_rejects_bad_rate_or_non_vat_line()
    {
        Assert.Throws<ErpException>(() => VoucherRules.NormalizeLines(VoucherTypes.Get("PK"), null, null, "VND", 1,
            [new("1331", "1111", 10, null, null, null, 7, 100)], Accounts));
        Assert.Throws<ErpException>(() => VoucherRules.NormalizeLines(VoucherTypes.Get("PK"), null, null, "VND", 1,
            [new("6427", "1111", 10, null, null, null, 10, 100)], Accounts));
        // Bút toán bù trừ 3331/133 không phải dòng thuế ghi tay.
        Assert.False(VoucherRules.IsVatLine("33311", "1331"));
        Assert.True(VoucherRules.IsVatLine("1111", "33311"));
    }
}
