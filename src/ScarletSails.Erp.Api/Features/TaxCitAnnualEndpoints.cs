using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CitAnnualInput(int Year);

/// <summary>
/// Tờ khai quyết toán thuế TNDN (mẫu 03/TNDN, bản nháp để đối chiếu) và phụ lục chuyển lỗ 03-2A.
/// Số liệu: lợi nhuận kế toán (B02), điều chỉnh thu nhập chịu thuế, lỗ được chuyển, thuế đã tạm nộp (Nợ 3334 / Có 11x trong năm).
/// Các chỉ tiêu chưa theo dõi (doanh thu điều chỉnh năm trước, chuyển nhượng BĐS, ưu đãi, miễn giảm, thuế đã nộp ở nước ngoài…) để 0.
/// B6 (điều chỉnh tăng do xác định giá giao dịch liên kết) và phần lãi vay khống chế (B4 / B11) lấy từ kê khai giao dịch liên kết đã chốt (166).
/// </summary>
public static class TaxCitAnnualEndpoints
{
    /// <param name="Level">0 = nhóm (A, B, C…), 1 = chỉ tiêu, 2 = chỉ tiêu con.</param>
    public sealed record FormLine(string Code, string Name, decimal? Value, int Level, bool Bold = false, string? Formula = null, bool IsRate = false);

    internal sealed record Annual(int Year, decimal Rate, List<FormLine> Lines, List<FormLine> Appendix1A, List<LossLine> Losses, decimal LossThisYear,
        decimal Payable, decimal Prepaid, decimal Recorded, List<string> Warnings);

    /// <summary>
    /// Phụ lục 03-1A (kết quả hoạt động sản xuất, kinh doanh) từ báo cáo B02 cả năm. Giảm trừ doanh thu tách theo TK 5211 / 5213 / 5212;
    /// thuế TTĐB, xuất khẩu, GTGT trực tiếp ghi Nợ 511 / Có 333 được cộng lại vào doanh thu [01] và đưa vào [07] (B02 đã trừ thẳng).
    /// Doanh thu xuất khẩu [02] lấy theo hoá đơn bán thuế suất 0%.
    /// </summary>
    internal static async Task<List<FormLine>> Appendix1AAsync(HttpContext ctx, Db db, int year)
    {
        var companyId = ctx.CompanyId();
        DateTime from = new(year, 1, 1), to = new(year, 12, 31);
        var fs = await FinancialEndpoints.BuildFinancial(ctx, db, "B02", from, to);
        decimal F(string c) => fs.Current.GetValueOrDefault(c);
        await using var conn = await db.OpenAsync();
        var x = await conn.QuerySingleAsync<(decimal D521, decimal D5212, decimal D5213, decimal Tax511)>("""
            select coalesce(sum(debit - credit) filter (where account like '521%'), 0),
                   coalesce(sum(debit - credit) filter (where account like '5212%'), 0),
                   coalesce(sum(debit - credit) filter (where account like '5213%'), 0),
                   coalesce(sum(debit - credit) filter (where account like '511%' and contra_account like '333%'), 0)
            from ledger_entries where company_id = @companyId and posting_date between @from::date and @to::date and voucher_type <> 'KC'
            """, new { companyId, from, to });
        var export = (await FinancialEndpoints.VatRows(conn, companyId, "out", from, to)).Where(r => r.VatRate == 0).Sum(r => r.Net);
        var l01 = F("01") + x.Tax511;
        decimal l04 = x.D521 - x.D5212 - x.D5213, l05 = x.D5213, l06 = x.D5212, l07 = x.Tax511;
        var l03 = l04 + l05 + l06 + l07;
        var l08 = F("21");
        decimal l10 = F("11"), l11 = F("25"), l12 = F("26");
        var l09 = l10 + l11 + l12;
        decimal l13 = F("22"), l14 = F("23");
        var l15 = l01 - l03 + l08 - l09 - l13;
        decimal l16 = F("31"), l17 = F("32");
        var l18 = l16 - l17;
        var l19 = l15 + l18;
        return
        [
            new("01", "Doanh thu bán hàng và cung cấp dịch vụ", l01, 0, true),
            new("02", "Trong đó: doanh thu bán hàng hoá, dịch vụ xuất khẩu", export, 1, false, "HĐ bán thuế suất 0%"),
            new("03", "Các khoản giảm trừ doanh thu", l03, 0, true, "04+05+06+07"),
            new("04", "Chiết khấu thương mại", l04, 1, false, "TK 5211"),
            new("05", "Giảm giá hàng bán", l05, 1, false, "TK 5213"),
            new("06", "Giá trị hàng bán bị trả lại", l06, 1, false, "TK 5212"),
            new("07", "Thuế tiêu thụ đặc biệt, thuế xuất khẩu, thuế GTGT theo phương pháp trực tiếp phải nộp", l07, 1, false, "Nợ 511 / Có 333"),
            new("08", "Doanh thu hoạt động tài chính", l08, 0, true, "TK 515"),
            new("09", "Chi phí sản xuất, kinh doanh hàng hoá, dịch vụ", l09, 0, true, "10+11+12"),
            new("10", "Giá vốn hàng bán", l10, 1, false, "TK 632"),
            new("11", "Chi phí bán hàng", l11, 1, false, "TK 641"),
            new("12", "Chi phí quản lý doanh nghiệp", l12, 1, false, "TK 642"),
            new("13", "Chi phí tài chính", l13, 0, true, "TK 635"),
            new("14", "Trong đó: chi phí lãi tiền vay dùng cho sản xuất, kinh doanh", l14, 1, false, "635 đối ứng 335, 341"),
            new("15", "Lợi nhuận thuần từ hoạt động kinh doanh", l15, 0, true, "01−03+08−09−13"),
            new("16", "Thu nhập khác", l16, 0, true, "TK 711"),
            new("17", "Chi phí khác", l17, 0, true, "TK 811"),
            new("18", "Lợi nhuận khác", l18, 0, true, "16−17"),
            new("19", "Tổng lợi nhuận kế toán trước thuế thu nhập doanh nghiệp", l19, 0, true, "15+18"),
        ];
    }

    internal static async Task<Annual> BuildAsync(HttpContext ctx, Db db, int year)
    {
        if (year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
        var companyId = ctx.CompanyId();
        var plan = await TaxExtraEndpoints.CitAsync(ctx, db, year, 4, null);
        var appendix = await Appendix1AAsync(ctx, db, year);
        await using var conn = await db.OpenAsync();
        var byKind = (await conn.QueryAsync<(string Kind, decimal Amount)>(
            "select kind, sum(amount) from cit_adjustments where company_id = @companyId and year = @year group by kind", new { companyId, year }))
            .ToDictionary(x => x.Kind, x => x.Amount);
        decimal K(string k) => byKind.GetValueOrDefault(k);
        // Thuế đã tạm nộp cho năm: nộp sau hạn quý 4 năm trước đến hạn quý 4 năm này (30/01 năm sau; trùng thứ bảy, chủ nhật,
        // ngày nghỉ khai ở tuỳ chọn thì lùi sang ngày làm việc kế tiếp) — tiền nộp tới hạn quý 4 năm trước thuộc năm trước.
        var settings = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
        var off = settings.Holidays.Select(x => x.Date).ToHashSet();
        var prevQ4Due = TaxExtraEndpoints.NextWorkingDay(new DateTime(year, 1, 30), off);
        var q4Due = TaxExtraEndpoints.NextWorkingDay(new DateTime(year + 1, 1, 30), off);
        // Tiền nộp đã ghi loại thuế / kỳ (243): chỉ lấy tạm nộp các quý của năm, nộp đến hạn quý 4; bỏ thuế nhà thầu, nộp theo quyết toán, quý của năm khác.
        // Phần chưa ghi kỳ vẫn theo khoảng ngày nộp như trên.
        var tags = (await TaxAllocations.LoadAsync(conn, null, companyId, new DateTime(year + 1, 12, 31)))
            .Where(a => TaxPaymentEndpoints.KindOf(a.Kind).Prefix == "3334").ToList();
        bool InWindow(DateTime d) => d.Date > prevQ4Due && d.Date <= q4Due;
        var quarters = tags.Where(a => a.Kind == "cit" && a.PeriodType == "Q" && a.PeriodEnd!.Value.Year == year).ToList();
        var lateQuarters = quarters.Where(a => a.Date.Date > q4Due).Sum(a => a.Amount);
        var inWindow = await conn.ExecuteScalarAsync<decimal>($"""
            select coalesce(sum(l.amount_vnd), 0) from voucher_lines l join vouchers v on v.id = l.voucher_id
            where v.company_id = @companyId and v.status = 'posted' and l.debit_account like '3334%' and l.credit_account like '11%'
              and v.posting_date between @from and @to and {TaxAllocations.NotReversed}
            """, new { companyId, from = prevQ4Due.AddDays(1), to = q4Due });
        var undated = inWindow - tags.Where(a => InWindow(a.Date) && !(a.Kind == "cit" && a.PeriodType is null or "O")).Sum(a => a.Amount);
        var prepaid = undated + quarters.Sum(a => a.Amount) - lateQuarters;
        var (losses, usages) = await TaxCitEndpoints.LossDataAsync(conn, companyId);
        // Phụ lục 03-2A và chỉ tiêu C3a cùng một số: lỗ thực trừ của năm.
        var schedule = CitRules.LossSchedule(losses, usages.Where(u => u.Year != year).Append((year, plan.LossUsed)).ToList(), year);

        var a1 = plan.YtdProfit;
        decimal b2 = K("add_revenue"), b3 = 0, b4 = K("nondeductible"), b5 = 0, b6 = K("rpt_adjust"), b7 = K("add_other");
        var b1 = b2 + b3 + b4 + b5 + b6 + b7;
        decimal b9 = 0, b10 = 0, b11 = K("nontaxable") + K("less_other");
        var b8 = b9 + b10 + b11;
        var b12 = a1 + b1 - b8;
        decimal b14 = 0;
        var b13 = b12 - b14;
        var c1 = b13;
        var c2 = plan.Exempt;
        var c3a = plan.LossUsed;
        decimal c3b = 0;
        var c3 = c3a + c3b;
        var c4 = c1 - c2 - c3;
        decimal c5 = 0;
        var c6 = Math.Max(c4 - c5, 0);
        var standard = plan.Rate == 20;
        var c7 = standard ? c6 : 0;
        var c8 = standard ? 0 : c6;
        decimal c9 = 0;
        var c10 = plan.YtdTax;
        decimal c11 = 0, c12 = 0, c15 = 0;
        var c16 = c10 - c11 - c12 - c15;
        var d1 = c16;
        decimal d2 = 0, d3 = 0;
        var d = d1 + d2 + d3;
        var e1 = prepaid;
        decimal e2 = 0, e3 = 0;
        var e = e1 + e2 + e3;
        var g1 = d1 - e1;
        var g2 = d2 - e2;
        var g3 = d3 - e3;
        var g = g1 + g2 + g3;
        var minPct = settings.CitPrepayMinPercent;
        var h = decimal.Round(d * (100 - minPct) / 100, 0, MidpointRounding.AwayFromZero);
        var i = g - h;

        var lines = new List<FormLine>
        {
            new("A", "Kết quả kinh doanh ghi nhận theo báo cáo tài chính", null, 0, true),
            new("A1", "Tổng lợi nhuận kế toán trước thuế thu nhập doanh nghiệp", a1, 1, true, "[19] phụ lục 03-1A"),
            new("B", "Xác định thu nhập chịu thuế theo Luật thuế thu nhập doanh nghiệp", null, 0, true),
            new("B1", "Điều chỉnh tăng tổng lợi nhuận trước thuế thu nhập doanh nghiệp", b1, 1, true, "B2+B3+B4+B5+B6+B7"),
            new("B2", "Các khoản điều chỉnh tăng doanh thu", b2, 2),
            new("B3", "Chi phí của phần doanh thu điều chỉnh giảm", b3, 2),
            new("B4", "Chi phí không được trừ khi xác định thu nhập chịu thuế", b4, 2),
            new("B5", "Thuế thu nhập đã nộp cho phần thu nhập nhận được ở nước ngoài", b5, 2),
            new("B6", "Điều chỉnh tăng lợi nhuận do xác định giá thị trường đối với giao dịch liên kết", b6, 2),
            new("B7", "Các khoản điều chỉnh làm tăng lợi nhuận trước thuế khác", b7, 2),
            new("B8", "Điều chỉnh giảm tổng lợi nhuận trước thuế thu nhập doanh nghiệp", b8, 1, true, "B9+B10+B11"),
            new("B9", "Giảm trừ các khoản doanh thu đã tính thuế năm trước", b9, 2),
            new("B10", "Chi phí của phần doanh thu điều chỉnh tăng", b10, 2),
            new("B11", "Các khoản điều chỉnh làm giảm lợi nhuận trước thuế khác", b11, 2),
            new("B12", "Tổng thu nhập chịu thuế", b12, 1, true, "A1+B1−B8"),
            new("B13", "Thu nhập chịu thuế từ hoạt động sản xuất, kinh doanh", b13, 2, false, "B12−B14"),
            new("B14", "Thu nhập chịu thuế từ hoạt động chuyển nhượng bất động sản", b14, 2),
            new("C", "Xác định thuế thu nhập doanh nghiệp phải nộp từ hoạt động sản xuất, kinh doanh", null, 0, true),
            new("C1", "Thu nhập chịu thuế", c1, 1, false, "B13"),
            new("C2", "Thu nhập miễn thuế", c2, 1),
            new("C3", "Chuyển lỗ và bù trừ lãi, lỗ", c3, 1, false, "C3a+C3b"),
            new("C3a", "Lỗ từ hoạt động sản xuất, kinh doanh được chuyển trong kỳ", c3a, 2),
            new("C3b", "Lỗ từ chuyển nhượng bất động sản được bù trừ với lãi của hoạt động sản xuất, kinh doanh", c3b, 2),
            new("C4", "Thu nhập tính thuế", c4, 1, true, "C1−C2−C3"),
            new("C5", "Trích lập quỹ khoa học và công nghệ (nếu có)", c5, 1),
            new("C6", "Thu nhập tính thuế sau khi đã trích lập quỹ khoa học và công nghệ", c6, 1, true, "C4−C5 = C7+C8+C9"),
            new("C7", "Thu nhập tính thuế áp dụng thuế suất 20%", c7, 2),
            new("C8", "Thu nhập tính thuế áp dụng thuế suất không ưu đãi khác", c8, 2),
            new("C8a", "Thuế suất không ưu đãi khác (%)", standard ? null : plan.Rate, 2, false, null, true),
            new("C9", "Thu nhập tính thuế áp dụng thuế suất ưu đãi", c9, 2),
            new("C9a", "Thuế suất ưu đãi (%)", null, 2, false, null, true),
            new("C10", "Thuế thu nhập doanh nghiệp từ hoạt động sản xuất, kinh doanh tính theo thuế suất không ưu đãi", c10, 1, true, "C7×20% + C8×C8a + C9×20%"),
            new("C11", "Thuế thu nhập doanh nghiệp được ưu đãi", c11, 1),
            new("C12", "Thuế thu nhập doanh nghiệp được miễn, giảm", c12, 1),
            new("C15", "Số thuế thu nhập đã nộp ở nước ngoài được trừ trong kỳ tính thuế", c15, 1),
            new("C16", "Thuế thu nhập doanh nghiệp của hoạt động sản xuất, kinh doanh", c16, 1, true, "C10−C11−C12−C15"),
            new("D", "Tổng số thuế thu nhập doanh nghiệp phải nộp", d, 0, true, "D1+D2+D3"),
            new("D1", "Thuế thu nhập doanh nghiệp của hoạt động sản xuất, kinh doanh", d1, 1, false, "C16"),
            new("D2", "Thuế thu nhập doanh nghiệp từ hoạt động chuyển nhượng bất động sản", d2, 1),
            new("D3", "Thuế thu nhập doanh nghiệp phải nộp khác (nếu có)", d3, 1),
            new("E", "Số thuế thu nhập doanh nghiệp đã tạm nộp trong năm", e, 0, true, "E1+E2+E3"),
            new("E1", "Thuế thu nhập doanh nghiệp của hoạt động sản xuất, kinh doanh", e1, 1),
            new("E2", "Thuế thu nhập doanh nghiệp từ hoạt động chuyển nhượng bất động sản", e2, 1),
            new("E3", "Thuế thu nhập doanh nghiệp phải nộp khác (nếu có)", e3, 1),
            new("G", "Tổng số thuế thu nhập doanh nghiệp còn phải nộp", g, 0, true, "G1+G2+G3"),
            new("G1", "Thuế thu nhập doanh nghiệp của hoạt động sản xuất, kinh doanh", g1, 1, false, "D1−E1"),
            new("G2", "Thuế thu nhập doanh nghiệp từ hoạt động chuyển nhượng bất động sản", g2, 1, false, "D2−E2"),
            new("G3", "Thuế thu nhập doanh nghiệp phải nộp khác (nếu có)", g3, 1, false, "D3−E3"),
            new("H", $"{100 - minPct:0.##}% số thuế thu nhập doanh nghiệp phải nộp", h, 0, true, $"D×{100 - minPct:0.##}%"),
            new("I", $"Chênh lệch giữa số thuế còn phải nộp với {100 - minPct:0.##}% số thuế phải nộp", i, 0, true, "G−H"),
        };

        var warnings = new List<string>();
        if (undated > 0)
            warnings.Add($"Có {DebtSettlementEndpoints.Vnd(undated)} tiền nộp TK 3334 chưa ghi kỳ tính thuế — đang tính vào chỉ tiêu E theo ngày nộp. Nếu gồm thuế nhà thầu hoặc tiền nộp quyết toán năm trước thì ghi loại thuế, kỳ ở màn Nộp thuế.");
        if (lateQuarters > 0)
            warnings.Add($"Có {DebtSettlementEndpoints.Vnd(lateQuarters)} tạm nộp các quý năm {year} nộp sau hạn {q4Due:dd'/'MM'/'yyyy} — chưa tính vào chỉ tiêu E.");
        var l19 = appendix[^1].Value ?? 0;
        if (l19 != a1)
            warnings.Add($"Lợi nhuận trước thuế A1 ({DebtSettlementEndpoints.Vnd(a1)}) khác chỉ tiêu [19] phụ lục 03-1A ({DebtSettlementEndpoints.Vnd(l19)}) — kiểm tra bút toán kết chuyển, TK doanh thu / chi phí.");
        var lossThisYear = c4 < 0 ? -c4 : 0;
        if (lossThisYear > 0)
            warnings.Add($"Năm {year} lỗ {DebtSettlementEndpoints.Vnd(lossThisYear)} — ghi vào danh sách lỗ được chuyển cho các năm {year + 1}–{year + CitRules.LossCarryYears}.");
        if (i > 0)
            warnings.Add($"Số đã tạm nộp {DebtSettlementEndpoints.Vnd(e)} thấp hơn {minPct:0.##}% số phải nộp: phần chênh lệch {DebtSettlementEndpoints.Vnd(i)} (chỉ tiêu I) bị tính tiền chậm nộp từ sau hạn tạm nộp quý 4.");
        if (plan.Recorded != d)
            warnings.Add($"Chi phí thuế TNDN đã hạch toán năm {year} (TK 8211) là {DebtSettlementEndpoints.Vnd(plan.Recorded)}, khác số quyết toán {DebtSettlementEndpoints.Vnd(d)} — "
                         + $"bấm Lập bút toán chênh lệch quyết toán (ngày 31/12/{year}, hạn nộp phần chênh lệch {TaxDebtRules.CitSettlementDue(year):dd'/'MM'/'yyyy}).");
        if (K("loss") > c3a)
            warnings.Add($"Khai chuyển lỗ {DebtSettlementEndpoints.Vnd(K("loss"))} nhưng thu nhập chỉ đủ trừ {DebtSettlementEndpoints.Vnd(c3a)} (C3a, phụ lục 03-2A). Phần {DebtSettlementEndpoints.Vnd(K("loss") - c3a)} chưa trừ được chuyển sang năm sau nếu còn trong {CitRules.LossCarryYears} năm.");
        if (year >= RelatedParty.FirstYear)
        {
            var rpt = await conn.QuerySingleAsync<(bool HasTx, string? Status)>("""
                select exists(select 1 from ledger_entries e join rpt_party_partners pp on pp.company_id = e.company_id and pp.partner_id = e.partner_id
                              where e.company_id = @companyId and e.posting_date between @from and @to and e.voucher_type <> 'KC'),
                       (select status from rpt_declarations where company_id = @companyId and year = @year)
                """, new { companyId, year, from = new DateTime(year, 1, 1), to = new DateTime(year, 12, 31) });
            if (rpt.HasTx && rpt.Status != "confirmed")
                warnings.Add($"Năm {year} có giao dịch với bên liên kết nhưng chưa chốt kê khai Phụ lục I ({RelatedParty.Decree}) — chỉ tiêu B4 / B6 / B11 chưa gồm khống chế lãi vay, điều chỉnh giá giao dịch liên kết.");
        }
        return new Annual(year, plan.Rate, lines, appendix, schedule, lossThisYear, d, e, plan.Recorded, warnings);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope();

        t.MapGet("/cit-annual", async (HttpContext ctx, Db db, int year) =>
        {
            var a = await BuildAsync(ctx, db, year);
            await using var conn = await db.OpenAsync();
            var c = await conn.QuerySingleAsync<(string Name, string? TaxCode, string? Address)>(
                "select name, tax_code, address from companies where id = @id", new { id = ctx.CompanyId() });
            var settlement = await conn.QuerySingleOrDefaultAsync("""
                select s.voucher_id, v.voucher_no, s.amount, v.status from cit_settlements s join vouchers v on v.id = s.voucher_id
                where s.company_id = @companyId and s.year = @year
                """, new { companyId = ctx.CompanyId(), year });
            return Results.Ok(new
            {
                a.Year, a.Rate, company = new { name = c.Name, tax_code = c.TaxCode, address = c.Address }, settlement,
                settlement_due = TaxDebtRules.CitSettlementDue(year),
                lines = a.Lines, appendix_1a = a.Appendix1A, losses = a.Losses, loss_this_year = a.LossThisYear, payable = a.Payable, prepaid = a.Prepaid, recorded = a.Recorded, a.Warnings,
                note = "Bản nháp để đối chiếu, lập theo bố cục mẫu 03/TNDN; nộp chính thức qua phần mềm hỗ trợ kê khai của cơ quan thuế.",
            });
        }).RequirePerm(Perm.ReportView);

        // Bộ hồ sơ: tờ khai 03/TNDN + phụ lục 03-1A + phụ lục 03-2A trong một tệp (Excel 3 trang tính / PDF 3 trang).
        t.MapGet("/cit-annual/export", async (HttpContext ctx, Db db, int year, string? format) =>
        {
            var kind = (format ?? "xlsx").ToLowerInvariant();
            if (kind is not ("xlsx" or "pdf")) throw new ErpException("Định dạng phải là xlsx hoặc pdf.");
            var a = await BuildAsync(ctx, db, year);
            (string Name, string? TaxCode, string? Address, string? Director) c;
            bool hasRpt;
            // Trả kết nối trước khi lập phụ lục giao dịch liên kết (tự mở kết nối).
            await using (var conn = await db.OpenAsync())
            {
                c = await conn.QuerySingleAsync<(string Name, string? TaxCode, string? Address, string? Director)>(
                    "select name, tax_code, address, director from companies where id = @id", new { id = ctx.CompanyId() });
                hasRpt = year >= RelatedParty.FirstYear && await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from rpt_declarations where company_id = @companyId and year = @year)", new { companyId = ctx.CompanyId(), year });
            }
            // Phụ lục I giao dịch liên kết (NĐ 255/2026) kèm bộ hồ sơ khi năm đã lập kê khai.
            RelatedPartyPrint.Data? rpt = null;
            if (hasRpt)
                rpt = await RelatedPartyPrint.DataAsync(ctx, db, await RelatedPartyService.BuildAsync(ctx, db, year));
            var d = new CitAnnualPrint.Dossier(c.Name, c.Address, c.TaxCode, c.Director, a.Year, a.Lines, a.Appendix1A, a.Losses, rpt);
            var name = $"Quyet toan TNDN {a.Year}";
            return kind == "pdf"
                ? Results.File(CitAnnualPrint.Pdf(d), Pdf.ContentType, name + ".pdf")
                : Results.File(CitAnnualPrint.Excel(d), Excel.ContentType, name + ".xlsx");
        }).RequirePerm(Perm.ReportView).DataExport(ExportKind.Form);

        // Bút toán chênh lệch quyết toán: số phải nộp (D) − chi phí thuế đã ghi nhận trong năm (8211), ngày 31/12; đánh dấu để Nộp thuế tách hạn 31/03.
        t.MapPost("/cit-annual/settle", async (HttpContext ctx, Db db, VoucherService vouchers, CitAnnualInput i) =>
        {
            var a = await BuildAsync(ctx, db, i.Year);
            var diff = decimal.Round(a.Payable - a.Recorded, 0, MidpointRounding.AwayFromZero);
            if (diff == 0) throw new ErpException($"Chi phí thuế TNDN đã ghi nhận năm {i.Year} đã bằng số quyết toán — không cần bút toán chênh lệch.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<string?>("""
                    select v.voucher_no from cit_settlements s join vouchers v on v.id = s.voucher_id where s.company_id = @companyId and s.year = @Year
                    """, new { companyId, i.Year }, tx) is { } no)
                throw new ErpException($"Đã lập bút toán chênh lệch quyết toán năm {i.Year} ({no}) — xoá phiếu đó nếu cần lập lại theo số mới.", 409);
            var desc = $"Chênh lệch quyết toán thuế TNDN năm {i.Year}";
            var up = diff > 0;
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, new DateTime(i.Year, 12, 31), null, null, null, null, null,
                desc, "VND", 1, null, null, 0, true, [new(up ? "8211" : "3334", up ? "3334" : "8211", Math.Abs(diff), desc, null, null)]));
            await conn.ExecuteAsync("insert into cit_settlements(company_id, year, voucher_id, amount, created_by) values (@companyId, @Year, @vid, @diff, @userId)",
                new { companyId, i.Year, vid, diff, userId = ctx.UserId() }, tx);
            var vno = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = vno, amount = diff, due = TaxDebtRules.CitSettlementDue(i.Year) });
        }).RequirePerm(Perm.VoucherPost);

        // Ghi lỗ của năm quyết toán vào danh sách lỗ được chuyển (thay số cũ của năm đó nếu có).
        t.MapPost("/cit-annual/record-loss", async (HttpContext ctx, Db db, CitAnnualInput i) =>
        {
            var a = await BuildAsync(ctx, db, i.Year);
            if (a.LossThisYear <= 0) throw new ErpException($"Năm {i.Year} không lỗ (thu nhập tính thuế không âm).");
            var companyId = ctx.CompanyId();
            var amount = decimal.Round(a.LossThisYear, 0, MidpointRounding.AwayFromZero);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into cit_losses(company_id, loss_year, amount, note) values (@companyId, @Year, @amount, 'Theo quyết toán trên phần mềm')
                on conflict (company_id, loss_year) do update set amount = excluded.amount, note = excluded.note
                """, new { companyId, i.Year, amount });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "cit-loss", i.Year, $"Lỗ năm {i.Year}: {amount:0}");
            return Results.Ok(new { loss_year = i.Year, amount });
        }).RequirePerm(Perm.VoucherEdit);
    }
}
