using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CitAnnualInput(int Year);

/// <summary>
/// Tờ khai quyết toán thuế TNDN (mẫu 03/TNDN, bản nháp để đối chiếu) và phụ lục chuyển lỗ 03-2A.
/// Số liệu: lợi nhuận kế toán (B02), điều chỉnh thu nhập chịu thuế, lỗ được chuyển, thuế đã tạm nộp (Nợ 3334 / Có 11x trong năm).
/// Các chỉ tiêu chưa theo dõi (doanh thu điều chỉnh năm trước, chuyển nhượng BĐS, ưu đãi, miễn giảm, thuế đã nộp ở nước ngoài…) để 0.
/// </summary>
public static class TaxCitAnnualEndpoints
{
    /// <param name="Level">0 = nhóm (A, B, C…), 1 = chỉ tiêu, 2 = chỉ tiêu con.</param>
    public sealed record FormLine(string Code, string Name, decimal? Value, int Level, bool Bold = false, string? Formula = null, bool IsRate = false);

    internal sealed record Annual(int Year, decimal Rate, List<FormLine> Lines, List<LossLine> Losses, decimal LossThisYear, decimal Payable, decimal Prepaid,
        decimal Recorded, List<string> Warnings);

    internal static async Task<Annual> BuildAsync(HttpContext ctx, Db db, int year)
    {
        if (year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
        var companyId = ctx.CompanyId();
        var plan = await TaxExtraEndpoints.CitAsync(ctx, db, year, 4, null);
        await using var conn = await db.OpenAsync();
        var byKind = (await conn.QueryAsync<(string Kind, decimal Amount)>(
            "select kind, sum(amount) from cit_adjustments where company_id = @companyId and year = @year group by kind", new { companyId, year }))
            .ToDictionary(x => x.Kind, x => x.Amount);
        decimal K(string k) => byKind.GetValueOrDefault(k);
        // Thuế đã tạm nộp cho năm: nộp từ 31/01 năm đó đến hạn quý 4 (30/01 năm sau) — tiền nộp trước 31/01 thuộc quý 4 năm trước.
        var prepaid = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(l.amount_vnd), 0) from voucher_lines l join vouchers v on v.id = l.voucher_id
            where v.company_id = @companyId and v.status = 'posted' and l.debit_account like '3334%' and l.credit_account like '11%'
              and v.posting_date between @from and @to
            """, new { companyId, from = new DateTime(year, 1, 31), to = new DateTime(year + 1, 1, 30) });
        var (losses, usages) = await TaxCitEndpoints.LossDataAsync(conn, companyId);
        var schedule = CitRules.LossSchedule(losses, usages, year);

        var a1 = plan.YtdProfit;
        decimal b2 = K("add_revenue"), b3 = 0, b4 = K("nondeductible"), b5 = 0, b6 = 0, b7 = K("add_other");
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
        var e = e1;
        var g1 = d1 - e1;
        var g = g1;
        var h = decimal.Round(d * 20 / 100, 0, MidpointRounding.AwayFromZero);
        var i = g - h;

        var lines = new List<FormLine>
        {
            new("A", "Kết quả kinh doanh ghi nhận theo báo cáo tài chính", null, 0, true),
            new("A1", "Tổng lợi nhuận kế toán trước thuế thu nhập doanh nghiệp", a1, 1, true),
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
            new("G", "Tổng số thuế thu nhập doanh nghiệp còn phải nộp", g, 0, true, "G1+G2+G3"),
            new("G1", "Thuế thu nhập doanh nghiệp của hoạt động sản xuất, kinh doanh", g1, 1, false, "D1−E1"),
            new("H", "20% số thuế thu nhập doanh nghiệp phải nộp", h, 0, true, "D×20%"),
            new("I", "Chênh lệch giữa số thuế còn phải nộp với 20% số thuế phải nộp", i, 0, true, "G−H"),
        };

        var warnings = new List<string>();
        var lossThisYear = c4 < 0 ? -c4 : 0;
        if (lossThisYear > 0)
            warnings.Add($"Năm {year} lỗ {DebtSettlementEndpoints.Vnd(lossThisYear)} — ghi vào danh sách lỗ được chuyển cho các năm {year + 1}–{year + CitRules.LossCarryYears}.");
        if (i > 0)
            warnings.Add($"Số đã tạm nộp {DebtSettlementEndpoints.Vnd(e)} thấp hơn 80% số phải nộp: phần chênh lệch {DebtSettlementEndpoints.Vnd(i)} (chỉ tiêu I) bị tính tiền chậm nộp từ sau hạn tạm nộp quý 4.");
        if (plan.Recorded != d)
            warnings.Add($"Chi phí thuế TNDN đã hạch toán năm {year} (TK 8211) là {DebtSettlementEndpoints.Vnd(plan.Recorded)}, khác số quyết toán {DebtSettlementEndpoints.Vnd(d)} — lập bút toán điều chỉnh ở màn Thuế TNDN tạm tính, quý 4.");
        if (K("loss") > c3a)
            warnings.Add($"Đã khai chuyển lỗ {DebtSettlementEndpoints.Vnd(K("loss"))} nhưng chỉ trừ được {DebtSettlementEndpoints.Vnd(c3a)} (thu nhập không đủ) — giảm dòng chuyển lỗ cho bằng C3a để phần lỗ còn lại chuyển sang năm sau.");
        return new Annual(year, plan.Rate, lines, schedule, lossThisYear, d, e, plan.Recorded, warnings);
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
            return Results.Ok(new
            {
                a.Year, a.Rate, company = new { name = c.Name, tax_code = c.TaxCode, address = c.Address },
                lines = a.Lines, losses = a.Losses, loss_this_year = a.LossThisYear, payable = a.Payable, prepaid = a.Prepaid, recorded = a.Recorded, a.Warnings,
                note = "Bản nháp để đối chiếu, lập theo bố cục mẫu 03/TNDN; nộp chính thức qua phần mềm hỗ trợ kê khai của cơ quan thuế.",
            });
        }).RequirePerm(Perm.ReportView);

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
