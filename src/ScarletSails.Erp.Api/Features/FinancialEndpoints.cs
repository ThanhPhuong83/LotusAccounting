using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Đợt 3: báo cáo tài chính B01/B02/B03 và thuế GTGT (bảng kê, tờ khai nháp).</summary>
public static class FinancialEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);
        r.MapGet("/financial", Financial);
        r.MapGet("/financial/pdf", (HttpContext ctx, Db db, string code, DateTime from, DateTime to) => FinancialFile(ctx, db, code, from, to, "pdf")).DataExport(ExportKind.Form);
        r.MapGet("/financial/xlsx", (HttpContext ctx, Db db, string code, DateTime from, DateTime to) => FinancialFile(ctx, db, code, from, to, "xlsx")).DataExport(ExportKind.Form);
        r.MapGet("/financial-notes", Notes);
        r.MapGet("/financial-notes/xlsx", async (HttpContext ctx, Db db, DateTime from, DateTime to)
            => Results.File(FinancialNotesExport.Excel(await NotesDoc(ctx, db, from, to)), Excel.ContentType, $"thuyet-minh-bctc-{to:yyyy-MM-dd}.xlsx")).DataExport(ExportKind.Form);
        r.MapGet("/financial-notes/pdf", async (HttpContext ctx, Db db, DateTime from, DateTime to)
            => Results.File(FinancialNotesExport.PdfFile(await NotesDoc(ctx, db, from, to)), Pdf.ContentType, $"thuyet-minh-bctc-{to:yyyy-MM-dd}.pdf")).DataExport(ExportKind.Form);
        r.MapPut("/financial-notes/texts", SaveNoteTexts).RequirePerm(Perm.VoucherPost);

        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);
        t.MapGet("/vat-list", async (HttpContext ctx, Db db, string side, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            if (side is not ("out" or "in")) throw new ErpException("Bảng kê không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var rows = await VatRows(conn, ctx.CompanyId(), side, from, to);
            var groups = rows.GroupBy(x => x.VatRate).OrderBy(g => g.Key is null ? -1 : g.Key)
                .Select(g => new { vat_rate = g.Key, net = g.Sum(x => x.Net), vat = g.Sum(x => x.Vat), count = g.Count() });
            var useOf = await VatAllocationEndpoints.UsesAsync(conn, ctx.CompanyId(), side, rows);
            return Results.Ok(new
            {
                rows = rows.Select(x => new
                {
                    voucher_id = x.VoucherId, voucher_type = x.VoucherType, voucher_no = x.VoucherNo, voucher_date = x.VoucherDate,
                    invoice_series = x.InvoiceSeries, invoice_no = x.InvoiceNo, invoice_date = x.InvoiceDate,
                    partner_name = x.PartnerName, tax_code = x.TaxCode, description = x.Description,
                    vat_rate = x.VatRate, net = x.Net, vat = x.Vat, manual = x.Manual, imported = x.Imported, use = useOf(x),
                }),
                groups,
                total_net = rows.Sum(x => x.Net),
                total_vat = rows.Sum(x => x.Vat),
            });
        });

        t.MapGet("/vat-return", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            await using var conn = await db.OpenAsync();
            var r = await VatReturnFullAsync(conn, ctx.CompanyId(), from, to);
            var a = r.Allocation;
            return Results.Ok(new
            {
                values = r.Values, warnings = r.Warnings, carry_source = r.CarrySource,
                allocation = new
                {
                    nontaxable = a.Nontaxable, shared = a.Shared, ineligible = a.Ineligible, numerator = a.Numerator, denominator = a.Denominator, ratio = a.Ratio,
                    manual = a.Manual, manual_basis = a.Manual is null ? null : r.ManualBasis, pending = a.Pending, shared_deductible = a.SharedDeductible, not_deductible = a.NotDeductible, booked = r.Booked, to_book = a.NotDeductible - r.Booked,
                },
                adjustments = r.Adjustments.Select(x => new { id = x.Id, code = x.Code, amount = x.Amount, reason = x.Reason, document_no = x.DocumentNo, source_filing_id = x.SourceFilingId }),
                suggestions = r.Suggestions.Select(x => new { filing_id = x.FilingId, label = x.Label, delta = x.Delta, adjacent = x.Adjacent }),
                note = "Tờ khai nháp để đối chiếu. Tệp XML cần thử nhập vào phần mềm hỗ trợ kê khai và đối chiếu trước khi nộp.",
            });
        });

        // Tệp XML để nhập vào phần mềm hỗ trợ kê khai (cần thử nhập trước khi dùng thật — xem VatReturnXml).
        t.MapGet("/vat-return/xml", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            var companyId = ctx.CompanyId();
            VatReturnXml.PeriodOf(from, to);
            await using var conn = await db.OpenAsync();
            var full = await VatReturnFullAsync(conn, companyId, from, to);
            if (full.Allocation.Pending) throw new ErpException(VatAllocationEndpoints.PendingMessage, 409);
            var values = full.Values;
            var c = await conn.QuerySingleAsync<(string? Name, string? Address, string? TaxCode)>(
                "select name, address, tax_code from companies where id = @companyId", new { companyId });
            var xml = VatReturnXml.Build(new VatTaxpayer(c.TaxCode ?? "", c.Name ?? "", c.Address), from, to, values, DateTime.Now);
            var (kind, period) = VatReturnXml.PeriodOf(from, to);
            var name = $"01GTGT-{c.TaxCode?.Trim()}-{(kind == "M" ? "T" : "Q")}{period.Replace('/', '-')}.xml";
            return Results.File(System.Text.Encoding.UTF8.GetBytes(xml), "application/xml", name);
        });
    }

    /// <summary>
    /// Số liệu tờ khai 01/GTGT của kỳ. [22] = [43] của tờ khai kỳ ngay trước đã nộp (lần khai sau cùng đã nộp, kỳ kết thúc ngày from − 1);
    /// chưa có thì = dư Nợ TK 133 trước kỳ. Nguồn [22] ghi ở CarrySource.
    /// </summary>
    internal static async Task<(Dictionary<string, decimal> Values, List<string> Warnings)> VatReturnData(IDbConnection conn, int companyId, DateTime from, DateTime to)
    {
        var (v, w, _) = await VatReturnDataEx(conn, companyId, from, to);
        return (v, w);
    }

    internal static async Task<(Dictionary<string, decimal> Values, List<string> Warnings, string CarrySource)> VatReturnDataEx(IDbConnection conn,
        int companyId, DateTime from, DateTime to)
    {
        var r = await VatReturnFullAsync(conn, companyId, from, to);
        return (r.Values, r.Warnings, r.CarrySource);
    }

    /// <param name="Booked">Thuế không được khấu trừ của kỳ đã chuyển khỏi TK 133.</param>
    internal sealed record VatReturnFull(Dictionary<string, decimal> Values, List<string> Warnings, string CarrySource, VatAllocation Allocation, decimal Booked,
        List<VatAllocationEndpoints.Adjustment> Adjustments, List<VatAllocationEndpoints.Suggestion> Suggestions, string? ManualBasis = null);

    internal static async Task<VatReturnFull> VatReturnFullAsync(IDbConnection conn, int companyId, DateTime from, DateTime to)
    {
        var outRows = await VatRows(conn, companyId, "out", from, to);
        var inRows = await VatRows(conn, companyId, "in", from, to);
        var allAdjustments = await VatAllocationEndpoints.AdjustmentsAsync(conn, companyId);
        var filed = await VatAllocationEndpoints.FiledAsync(conn, companyId);
        var prior = VatAllocationEndpoints.Prior(filed, from, allAdjustments);
        // Số thuế còn được khấu trừ kỳ trước chuyển sang = [43] tờ khai kỳ trước đã nộp; chưa có thì dư Nợ TK 133 trước kỳ.
        var carry = prior?.Carry ?? await conn.ExecuteScalarAsync<decimal>("""
            select greatest(0, coalesce(sum(d), 0)) from (
                select debit - credit as d from opening_balances where company_id = @companyId and account like '133%'
                union all
                select debit - credit from ledger_entries where company_id = @companyId and account like '133%' and posting_date < @from::date
            ) x
            """, new { companyId, from = from.Date });
        // Thuế đầu vào của kỳ = phát sinh trong kỳ; bỏ bút toán khấu trừ (KT) vì đó là bù trừ, không phải mua vào.
        // Dòng thuế ghi tay chưa nhập thuế suất: tạm tính vào nhóm 8%, 10%.
        // Bán ra không phải kê khai, tính nộp thuế (244) vào [32a], không vào [26].
        var outUse = await VatAllocationEndpoints.UsesAsync(conn, companyId, "out", outRows);
        bool Undeclared(VatRow x) => x.VatRate is null && !x.Manual && outUse(x) == "undeclared";
        var undeclared = outRows.Where(Undeclared).Sum(x => x.Net);
        var outByRate = outRows.Where(x => !Undeclared(x)).Select(x => (x.Manual && x.VatRate is null ? 10m : x.VatRate, x.Net, x.Vat)).ToList();
        // Thuế đầu vào theo mục đích sử dụng; phần dùng chung phân bổ theo doanh thu của kỳ.
        var inUse = await VatAllocationEndpoints.UsesAsync(conn, companyId, "in", inRows);
        var manual = await VatAllocationEndpoints.ManualRatioAsync(conn, companyId, from, to);
        decimal InVat(string use) => inRows.Where(x => inUse(x) == use).Sum(x => x.Vat);
        var alloc = VatAllocationRules.Allocate(InVat("nontaxable"), InVat("shared"), InVat("ineligible"),
            outByRate.Where(x => x.Item1 is not null).Sum(x => x.Net), outByRate.Where(x => x.Item1 is null).Sum(x => x.Net), undeclared, to, manual?.Percent / 100);
        var adjustments = allAdjustments.Where(a => a.From >= from.Date && a.To <= to.Date).ToList();
        var extras = new VatExtras(alloc.NotDeductible, undeclared, adjustments.GroupBy(a => a.Code).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount)));
        var values = PeriodEndRules.VatReturn(carry, inRows.Sum(x => x.Net), inRows.Sum(x => x.Vat), outByRate, extras);
        var carrySource = prior is { } pf ? $"[22] lấy từ [43] tờ khai {TaxFilingRules.Label(pf.Last.Kind, pf.Last.Year, pf.Last.Period)} ({TaxFilingRules.VersionLabel(pf.Last.Version)}) đã nộp"
                + (pf.Excluded ? ", không gồm phần đã khai điều chỉnh ở [37] / [38]" : "") : "[22] lấy theo dư Nợ TK 133 trước kỳ (chưa có tờ khai kỳ trước đã nộp)";
        // Trong đó hàng hoá nhập khẩu (tờ khai hải quan).
        values["23a"] = inRows.Where(x => x.Imported).Sum(x => x.Net);
        values["24a"] = inRows.Where(x => x.Imported).Sum(x => x.Vat);
        var warnings = new List<string>();
        var outNoRate = outRows.Where(x => x.Manual && x.VatRate is null).Select(x => x.VoucherNo).Distinct().ToList();
        var inNoBase = inRows.Where(x => x.Manual && x.Net == 0).Select(x => x.VoucherNo).Distinct().ToList();
        if (outNoRate.Count > 0)
            warnings.Add($"Thuế đầu ra ghi tay chưa nhập thuế suất ({Few(outNoRate)}): đã tạm cộng vào chỉ tiêu [33], doanh số chưa thuế bằng 0 — mở chứng từ nhập thuế suất và giá trị chưa thuế ở dòng thuế.");
        if (inNoBase.Count > 0)
            warnings.Add($"Thuế đầu vào ghi tay chưa nhập giá trị chưa thuế ({Few(inNoBase)}): chỉ tiêu [23] thiếu phần này.");
        var ledger = await conn.QuerySingleAsync<(decimal Out, decimal In)>("""
            select coalesce(sum(credit - debit) filter (where account like '33311%' and voucher_type <> 'NT'), 0),
                   coalesce(sum(debit - credit) filter (where account like '133%'), 0)
            from ledger_entries where company_id = @companyId and posting_date between @from::date and @to::date
              and voucher_type not in ('KT', 'KC')
            """, new { companyId, from = from.Date, to = to.Date });
        // Nộp thuế GTGT (Nợ 33311 / Có tiền) làm giảm TK 33311 nhưng không phải thuế đầu ra của kỳ.
        ledger.Out += (await VatPaidAsync(conn, companyId, from, to)).Values.Sum();
        if (ledger.Out != values["28"]) warnings.Add($"Thuế đầu ra trên sổ TK 3331 ({FinancialReports.Fmt(ledger.Out)}) khác tờ khai [28] ({FinancialReports.Fmt(values["28"])}).");
        var booked = await VatAllocationEndpoints.BookedAsync(conn, companyId, from, to);
        if (alloc.NotDeductible == 0 && booked == 0)
        {
            if (ledger.In != values["24"]) warnings.Add($"Thuế đầu vào trên sổ TK 133 ({FinancialReports.Fmt(ledger.In)}) khác tờ khai [25] ({FinancialReports.Fmt(values["24"])}).");
        }
        else
        {
            if (ledger.In + booked != values["24"])
                warnings.Add($"Thuế đầu vào trên sổ TK 133, chưa trừ phần không được khấu trừ ({FinancialReports.Fmt(ledger.In + booked)}), khác bảng kê mua vào [24] ({FinancialReports.Fmt(values["24"])}).");
            if (alloc.NotDeductible != booked)
                warnings.Add($"Thuế GTGT không được khấu trừ của kỳ {FinancialReports.Fmt(alloc.NotDeductible)}, đã chuyển khỏi TK 133 {FinancialReports.Fmt(booked)} — "
                    + (alloc.NotDeductible > booked ? "bấm Phân bổ, điều chỉnh để lập bút toán trước khi khấu trừ cuối kỳ." : "số phân bổ đã đổi, xoá phiếu kế toán cũ rồi lập lại."));
        }
        if (alloc.Pending) warnings.Add(VatAllocationEndpoints.PendingMessage);
        else if (alloc.Shared != 0 && alloc.Manual is decimal mr)
            warnings.Add($"Kỳ không có doanh thu: thuế đầu vào dùng chung tạm khấu trừ {mr * 100:0.##}% theo tỷ lệ kế toán ghi ({manual!.Basis}). Phần của tài sản cố định giai đoạn đầu tư phải điều chỉnh theo doanh thu thực tế trong 3 năm kể từ năm đầu có doanh thu.");
        foreach (var code in new[] { "40b", "42" })
            if (extras.Of(code) > values[code])
                warnings.Add($"Số khai [{code}] {FinancialReports.Fmt(extras.Of(code))} lớn hơn mức tối đa của kỳ {FinancialReports.Fmt(values[code])} ({(code == "40b" ? "[40a]" : "[41]")}) — chỉ tính mức tối đa.");
        var suggestions = VatAllocationEndpoints.Suggestions(filed, from, allAdjustments);
        foreach (var s in suggestions.Where(s => !s.Adjacent))
            warnings.Add($"Tờ khai {s.Label} làm số thuế còn được khấu trừ {(s.Delta < 0 ? "giảm" : "tăng")} {FinancialReports.Fmt(Math.Abs(s.Delta))} nhưng chưa khai vào kỳ nào — xem ở Phân bổ, điều chỉnh.");
        return new VatReturnFull(values, warnings, carrySource, alloc, booked, adjustments, suggestions, manual?.Basis);
    }

    private static string Few(List<string> nos) => string.Join(", ", nos.Take(5)) + (nos.Count > 5 ? $" và {nos.Count - 5} chứng từ khác" : "");

    private static void CheckRange(DateTime from, DateTime to)
    {
        if (to < from) throw new ErpException("Đến ngày phải sau Từ ngày.");
        if ((to - from).TotalDays > 3700) throw new ErpException("Khoảng thời gian tối đa 10 năm.");
    }

    // ---------------------------------------------------------------- báo cáo tài chính

    private static async Task<IResult> Financial(HttpContext ctx, Db db, string code, DateTime from, DateTime to)
    {
        var r = await BuildFinancial(ctx, db, code, from, to);
        return Results.Ok(new
        {
            code = r.Code, title = r.Title, current_label = r.CurrentLabel, previous_label = r.PreviousLabel,
            lines = r.Lines.Select(l => new
            {
                code = l.Code, name = l.Name, level = l.Level, bold = l.Bold, note = l.Note, formula = l.Formula,
                current = l.Code.Length > 0 ? r.Current.GetValueOrDefault(l.Code) : (decimal?)null,
                previous = l.Code.Length > 0 ? r.Previous.GetValueOrDefault(l.Code) : (decimal?)null,
            }),
            warnings = r.Warnings, check = r.Check, disclaimer = FinancialReports.Disclaimer,
        });
    }

    /// <summary>Bản in B01/B02/B03 theo bố cục mẫu: PDF hoặc Excel.</summary>
    private static async Task<IResult> FinancialFile(HttpContext ctx, Db db, string code, DateTime from, DateTime to, string kind)
    {
        var r = await BuildFinancial(ctx, db, code, from, to);
        await using var conn = await db.OpenAsync();
        var c = await conn.QuerySingleAsync<(string? Name, string? Address, string? TaxCode, string? Director, string? Chief)>(
            "select name, address, tax_code, director, chief_accountant from companies where id = @id", new { id = ctx.CompanyId() });
        var doc = new FsPrint(c.Name, c.Address, c.TaxCode, c.Director, c.Chief, r.Code, r.Title, from.Date, to.Date, r.CurrentLabel, r.PreviousLabel,
            r.Lines.Select(l => new FsPrintLine(l.Code, l.Name, l.Level, l.Bold, l.Note,
                l.Code.Length > 0 ? r.Current.GetValueOrDefault(l.Code) : null, l.Code.Length > 0 ? r.Previous.GetValueOrDefault(l.Code) : null)).ToList());
        var name = $"{r.Code}_{to:yyyy-MM-dd}";
        return kind == "pdf"
            ? Results.File(FinancialStatementPrint.Pdf(doc), Pdf.ContentType, name + ".pdf")
            : Results.File(FinancialStatementPrint.Excel(doc), Excel.ContentType, name + ".xlsx");
    }

    internal sealed record FsResult(string Code, string Title, string CurrentLabel, string PreviousLabel, List<FsLine> Lines,
        Dictionary<string, decimal> Current, Dictionary<string, decimal> Previous, List<string> Warnings, object? Check);

    internal static Task<FsResult> BuildFinancial(HttpContext ctx, Db db, string code, DateTime from, DateTime to)
        => BuildFinancial(db, ctx.CompanyId(), code, from, to);

    /// <summary>Báo cáo tài chính của một đơn vị (gọi trực tiếp khi tổng hợp nhiều đơn vị — người gọi tự kiểm quyền vào đơn vị).</summary>
    internal static async Task<FsResult> BuildFinancial(Db db, int companyId, string code, DateTime from, DateTime to)
    {
        CheckRange(from, to);
        await using var conn = await db.OpenAsync();
        return await BuildFinancial(conn, companyId, code, from, to);
    }

    /// <summary>Như trên, dùng kết nối người gọi đang giữ (không mở kết nối thứ hai — xem docs/RA_SOAT_20261220.md R1).</summary>
    internal static async Task<FsResult> BuildFinancial(IDbConnection conn, int companyId, string code, DateTime from, DateTime to)
    {
        CheckRange(from, to);
        var lines = FinancialReports.Template(code);
        var startDate = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });

        Dictionary<string, decimal> current, previous;
        string curLabel, prevLabel;
        var warnings = new List<string>();
        object? check = null;

        if (code == "B01")
        {
            var cur = await BalancesAt(conn, companyId, to);
            // Cột so sánh: số đầu năm (cuối ngày trước 01/01 của năm báo cáo).
            var yearStart = new DateTime(to.Year, 1, 1);
            var prev = await BalancesAt(conn, companyId, yearStart.AddDays(-1));
            // Vay dài hạn [338]: phần gốc đến hạn sau 12 tháng theo khế ước vay; phần còn lại ở vay ngắn hạn [320].
            cur = await SplitLoansAsync(conn, companyId, to, cur, warnings);
            prev = await SplitLoansAsync(conn, companyId, yearStart.AddDays(-1), prev, null);
            // Chi phí trả trước dài hạn [261]: phần TK 242 còn phân bổ sau 12 tháng theo lịch phân bổ; phần còn lại ở [151].
            cur = await SplitPrepaidAsync(conn, companyId, startDate, to, cur, warnings);
            prev = await SplitPrepaidAsync(conn, companyId, startDate, yearStart.AddDays(-1), prev, null);
            current = FinancialReports.Evaluate(lines, new FsData(cur, []));
            previous = FinancialReports.Evaluate(lines, new FsData(prev, []));
            curLabel = $"Số cuối kỳ ({to:dd'/'MM'/'yyyy})";
            prevLabel = yearStart <= startDate ? "Số đầu năm (số dư đầu kỳ)" : $"Số đầu năm (01/01/{to.Year})";
            var unmapped = FinancialReports.UnmappedAccounts(lines, cur);
            if (unmapped.Count > 0) warnings.Add($"TK có số dư chưa đưa vào chỉ tiêu nào: {string.Join(", ", unmapped)}.");
            static bool Production(string a) => a.StartsWith("621") || a.StartsWith("622") || a.StartsWith("623") || a.StartsWith("627");
            var production = cur.Where(b => Production(b.Account)).Sum(b => b.NetDebit);
            var notClosed = cur.Where(b => b.Account[0] is >= '5' and <= '9' && !Production(b.Account))
                .GroupBy(b => b.Account).Where(g => g.Sum(b => b.NetDebit) != 0).Select(g => g.Key).OrderBy(a => a).ToList();
            if (production != 0)
                warnings.Add($"TK 621/622/627 còn số dư {FinancialReports.Fmt(production)}: chưa tính giá thành, số này đang được trừ tạm vào lợi nhuận chưa phân phối.");
            if (notClosed.Count > 0)
                warnings.Add($"TK {string.Join(", ", notClosed)} còn số dư: chưa kết chuyển lãi lỗ cuối kỳ (đã cộng tạm vào lợi nhuận chưa phân phối).");
            check = new { assets = current.GetValueOrDefault("270"), sources = current.GetValueOrDefault("440"), balanced = current.GetValueOrDefault("270") == current.GetValueOrDefault("440") };
        }
        else
        {
            // Bỏ bút toán kết chuyển cuối kỳ: phát sinh doanh thu/chi phí là số trước kết chuyển.
            var exclude = new[] { "KC" };
            var cur = await Movements(conn, companyId, from, to, exclude);
            var pFrom = from.AddYears(-1);
            var pTo = to.AddYears(-1);
            var prev = await Movements(conn, companyId, pFrom, pTo, exclude);
            decimal curOpen = 0, prevOpen = 0;
            FsData curData = new([], cur), prevData = new([], prev);
            if (code is "B03" or "B03I")
            {
                var curStart = await BalancesAt(conn, companyId, from.AddDays(-1));
                var prevStart = await BalancesAt(conn, companyId, pFrom.AddDays(-1));
                curOpen = Cash(curStart);
                prevOpen = Cash(prevStart);
                if (code == "B03I")
                {
                    // Gián tiếp cần biến động số dư (BD) giữa đầu kỳ và cuối kỳ.
                    curData = new FsData(await BalancesAt(conn, companyId, to), cur, curStart);
                    prevData = new FsData(await BalancesAt(conn, companyId, pTo), prev, prevStart);
                }
            }
            current = FinancialReports.Evaluate(lines, curData, curOpen);
            previous = FinancialReports.Evaluate(lines, prevData, prevOpen);
            curLabel = $"Kỳ này ({from:dd'/'MM'/'yyyy} – {to:dd'/'MM'/'yyyy})";
            prevLabel = $"Cùng kỳ năm trước ({pFrom:dd'/'MM'/'yyyy} – {pTo:dd'/'MM'/'yyyy})";
            if (pTo < startDate) prevLabel += " — trước ngày bắt đầu dùng phần mềm";
            if (code is "B03" or "B03I")
            {
                var actual = Cash(await BalancesAt(conn, companyId, to));
                check = new { computed = current.GetValueOrDefault("70"), actual, balanced = current.GetValueOrDefault("70") == actual };
                if (current.GetValueOrDefault("70") != actual)
                    warnings.Add($"Tiền cuối kỳ theo báo cáo ({FinancialReports.Fmt(current.GetValueOrDefault("70"))}) khác số dư TK tiền ({FinancialReports.Fmt(actual)}).");
                // Cổ tức / lợi nhuận phải trả ghi Có 3388 (cách cũ theo TT200): tiền trả qua 3388 không tách được khỏi khoản phải trả khác nên ở dòng 07 / 16.
                var via3388 = await conn.ExecuteScalarAsync<decimal>("""
                    select coalesce(sum(le.credit), 0) from ledger_entries le
                    where le.company_id = @companyId and le.account like '3388%' and le.contra_account like '421%' and le.posting_date <= @to::date
                      and exists (select 1 from ledger_entries p where p.company_id = @companyId and p.account ~ '^11[123]' and p.contra_account like '3388%'
                                    and p.credit > 0 and p.posting_date between @from::date and @to::date)
                    """, new { companyId, from = from.Date, to = to.Date });
                if (via3388 > 0)
                    warnings.Add($"Có cổ tức, lợi nhuận phải trả ghi Có TK 3388 (Nợ 421 / Có 3388, tổng {FinancialReports.Fmt(via3388)}) và trong kỳ có chi tiền đối ứng 3388: " +
                        "số đã trả qua 3388 đang ở dòng tiền chi khác, chưa vào dòng 36. Theo Thông tư 99/2025/TT-BTC dùng TK 332 \"Phải trả cổ tức, lợi nhuận\" " +
                        "(Nợ 421 / Có 332, trả Nợ 332 / Có 111, 112) — kế toán điều chỉnh khi lập báo cáo chính thức.");
                if (code == "B03I" && current.GetValueOrDefault("16") != 0)
                    warnings.Add($"Dòng 16 có {FinancialReports.Fmt(current.GetValueOrDefault("16"))}: phần dòng tiền kinh doanh chưa giải thích được bằng biến động số dư " +
                        "(mua TSCĐ / vay chưa qua tiền, thu chi TK chưa phân loại…). Kế toán rà soát và điều chỉnh khi lập báo cáo chính thức.");
            }
            else
            {
                check = new { profit = current.GetValueOrDefault("60") };
            }
        }

        var title = code switch
        {
            "B01" => "Báo cáo tình hình tài chính",
            "B02" => "Báo cáo kết quả hoạt động kinh doanh",
            "B03I" => "Báo cáo lưu chuyển tiền tệ (phương pháp gián tiếp)",
            _ => "Báo cáo lưu chuyển tiền tệ (phương pháp trực tiếp)",
        };
        return new FsResult(code, title, curLabel, prevLabel, lines.ToList(), current, previous, warnings, check);
    }

    /// <summary>Thuyết minh BCTC (B09): phần lời đã soạn (hoặc gợi ý) và các bảng số liệu chi tiết.</summary>
    private static async Task<IResult> Notes(HttpContext ctx, Db db, DateTime from, DateTime to)
    {
        var d = await NotesDoc(ctx, db, from, to);
        return Results.Ok(new
        {
            title = "Thuyết minh báo cáo tài chính",
            year = to.Year,
            texts = d.Texts.Select(x => new { key = x.Key, no = x.No, title = x.Title, content = x.Content, is_default = x.IsDefault, after = x.After }),
            tables_part = new { no = FinancialNotes.TablesPartNo, title = FinancialNotes.TablesPartTitle },
            sections = d.Sections.Select(x => new
            {
                no = x.No, title = x.Title, columns = x.Columns, note = x.Note,
                rows = x.Rows.Select(r => new { label = r.Label, values = r.Values, bold = r.Bold, level = r.Level }),
            }),
            disclaimer = FinancialNotes.Disclaimer,
        });
    }

    private static async Task<NotesDocument> NotesDoc(HttpContext ctx, Db db, DateTime from, DateTime to)
    {
        var companyId = ctx.CompanyId();
        CheckRange(from, to);
        await using var conn = await db.OpenAsync();
        var accounts = (await conn.QueryAsync<(string Code, string Name)>(
            "select code, name from accounts where company_id = @companyId", new { companyId })).ToDictionary(a => a.Code, a => a.Name);
        var partners = (await conn.QueryAsync<(int Id, string Name)>(
            "select id, name from partners where company_id = @companyId", new { companyId })).ToDictionary(p => p.Id, p => p.Name);
        // Phần năm trước của bảng vốn CSH chỉ lập khi cả kỳ so sánh nằm sau ngày bắt đầu dùng phần mềm (trước đó chỉ có số dư đầu kỳ).
        var startDate = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });
        var hasPrev = from.AddYears(-1).Date >= startDate.Date;
        var input = new NoteInput(accounts, partners,
            await BalancesAt(conn, companyId, from.AddDays(-1)),
            await BalancesAt(conn, companyId, to),
            await NoteMovements(conn, companyId, from, to),
            await NoteMovements(conn, companyId, from.AddYears(-1), to.AddYears(-1)),
            hasPrev ? await BalancesAt(conn, companyId, from.AddYears(-1).AddDays(-1)) : null,
            hasPrev ? await BalancesAt(conn, companyId, to.AddYears(-1)) : null,
            (await LoanTermsAsync(conn, companyId, from.AddDays(-1))).Rows,
            (await LoanTermsAsync(conn, companyId, to)).Rows);
        var saved = (await conn.QueryAsync<(string Part, string Content)>(
            "select part, content from fs_note_texts where company_id = @companyId and year = @year", new { companyId, year = to.Year }))
            .ToDictionary(x => x.Part, x => x.Content);
        var company = await conn.QuerySingleAsync<(string? Name, string? Address, string? TaxCode)>(
            "select name, address, tax_code from companies where id = @companyId", new { companyId });
        var texts = FinancialNotes.TextParts.Select(p => saved.TryGetValue(p.Key, out var c)
            ? new NoteText(p.Key, p.No, p.Title, c, false, p.After)
            : new NoteText(p.Key, p.No, p.Title, FinancialNotes.DefaultText(p.Key), true, p.After)).ToList();
        return new NotesDocument(company.Name, company.Address, company.TaxCode, from.Date, to.Date, texts, FinancialNotes.Build(input));
    }

    public sealed record NoteTextItem(string Key, string? Content);
    public sealed record NoteTextsInput(int Year, List<NoteTextItem> Items);

    /// <summary>Lưu phần thuyết minh bằng lời của năm; nội dung trống = trở về nội dung gợi ý.</summary>
    private static async Task<IResult> SaveNoteTexts(HttpContext ctx, Db db, NoteTextsInput input)
    {
        var companyId = ctx.CompanyId();
        if (input.Year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
        var keys = FinancialNotes.TextParts.Select(p => p.Key).ToHashSet();
        foreach (var it in input.Items ?? [])
        {
            if (!keys.Contains(it.Key)) throw new ErpException($"Không có phần thuyết minh \"{it.Key}\".");
            if ((it.Content?.Length ?? 0) > 20_000) throw new ErpException("Mỗi phần thuyết minh tối đa 20.000 ký tự.");
        }
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        foreach (var it in input.Items ?? [])
        {
            var content = it.Content?.Trim();
            if (string.IsNullOrEmpty(content))
                await conn.ExecuteAsync("delete from fs_note_texts where company_id = @companyId and year = @year and part = @key",
                    new { companyId, year = input.Year, key = it.Key }, tx);
            else
                await conn.ExecuteAsync("""
                    insert into fs_note_texts (company_id, year, part, content, updated_by) values (@companyId, @year, @key, @content, @userId)
                    on conflict (company_id, year, part) do update set content = excluded.content, updated_by = excluded.updated_by, updated_at = now()
                    """, new { companyId, year = input.Year, key = it.Key, content, userId = ctx.UserId() }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "fs-notes", null, $"B09 {input.Year}");
        await tx.CommitAsync();
        return Results.Ok();
    }

    private static async Task<List<NoteMovement>> NoteMovements(IDbConnection conn, int companyId, DateTime from, DateTime to)
        => (await conn.QueryAsync<NoteMovement>("""
            select account as "Account", contra_account as "Contra", voucher_type = 'KC' as "Closing", sum(debit) as "Debit", sum(credit) as "Credit"
            from ledger_entries
            where company_id = @companyId and posting_date between @from::date and @to::date
            group by account, contra_account, voucher_type = 'KC'
            """, new { companyId, from = from.Date, to = to.Date })).ToList();

    private static decimal Cash(IEnumerable<FsBalance> b)
        => b.Where(x => x.Account.StartsWith("111") || x.Account.StartsWith("112") || x.Account.StartsWith("113")).Sum(x => x.NetDebit);

    /// <summary>
    /// Khế ước đi vay TK 341x còn dư nợ tại ngày: dư nợ quy VND (ngoại tệ theo tỷ giá danh mục tại ngày) và phần dài hạn (LoanRules.LongTermPortion;
    /// null = không xác định kỳ hạn). Unknown: khế ước không xác định kỳ hạn / thiếu tỷ giá.
    /// </summary>
    internal static async Task<(List<LoanTermRow> Rows, List<string> Unknown)> LoanTermsAsync(IDbConnection conn, int companyId, DateTime date)
    {
        var rows = new List<LoanTermRow>();
        var unknown = new List<string>();
        var ids = await conn.QueryAsync<int>(
            "select id from loan_contracts where company_id = @companyId and direction = 'borrow' and account like '341%' order by code", new { companyId });
        foreach (var id in ids)
        {
            var l = await LoanScheduleEndpoints.LoadAsync(conn, companyId, id);
            var pos = await LoanScheduleEndpoints.PositionAsync(conn, companyId, l, date);
            if (pos.Outstanding <= 0) continue;
            if (await LoanScheduleEndpoints.RateAsync(conn, l, date) is not decimal r)
            {
                unknown.Add($"{l.Code} (chưa có tỷ giá {l.Currency})");
                continue;
            }
            var plan = await LoanScheduleEndpoints.PlanAsync(conn, l);
            var lt = LoanRules.LongTermPortion(pos.Outstanding, plan, l.EndDate, date);
            if (lt is null) unknown.Add(l.Code);
            // Khế ước dài hạn: kỳ hạn gốc (từ ngày vay tới kỳ trả cuối / ngày đáo hạn) trên 12 tháng.
            var last = plan.Count > 0 ? plan[^1].DueDate : l.EndDate;
            var longContract = l.StartDate is DateTime sd && last is DateTime ld && ld.Date > sd.Date.AddMonths(12);
            rows.Add(new LoanTermRow(l.Code, l.LenderName, l.Account, l.Currency, l.InterestRate, last, decimal.Round(pos.Outstanding * r, 0),
                lt is decimal v ? decimal.Round(v * r, 0) : null, longContract));
        }
        return (rows, unknown);
    }

    /// <summary>
    /// Tách số dư TK 341 thành ngắn hạn / dài hạn theo khế ước đi vay (LoanTermsAsync). Khế ước không xác định kỳ hạn, dư nợ không gắn khế ước → ngắn hạn,
    /// kèm cảnh báo (warnings null = không ghi cảnh báo).
    /// </summary>
    private static async Task<List<FsBalance>> SplitLoansAsync(IDbConnection conn, int companyId, DateTime date, List<FsBalance> balances, List<string>? warnings)
    {
        var book = -balances.Where(b => b.Account.StartsWith("341", StringComparison.Ordinal)).Sum(b => b.NetDebit);
        if (book <= 0) return balances;
        var (rows, unknown) = await LoanTermsAsync(conn, companyId, date);
        var (split, _) = FinancialReports.SplitLongTermLoans(balances, LoanTerms.ByAccount(rows));
        if (warnings is not null)
        {
            if (unknown.Count > 0)
                warnings.Add($"Khế ước vay {string.Join(", ", unknown)} chưa có lịch trả nợ / ngày đáo hạn: dư nợ xếp vào vay ngắn hạn [320].");
            var linked = rows.Sum(x => x.OutstandingVnd);
            if (book - linked >= 1 && (book - linked) >= book * 0.005m)
                warnings.Add($"{FinancialReports.Fmt(book - linked)} dư nợ TK 341 không thuộc khế ước vay nào: xếp vào vay ngắn hạn [320] (khai khế ước để tách dài hạn).");
        }
        return split;
    }

    /// <summary>
    /// Tách số dư Nợ TK 242 thành ngắn hạn [151] / dài hạn [261] theo chi phí trả trước đang theo dõi phân bổ (danh mục công cụ dụng cụ,
    /// chi phí trả trước có TK 242): phần còn phân bổ sau 12 tháng kể từ ngày báo cáo là dài hạn. Số dư TK 242 không thuộc khoản nào → ngắn hạn,
    /// kèm cảnh báo (warnings null = không ghi cảnh báo).
    /// </summary>
    private static async Task<List<FsBalance>> SplitPrepaidAsync(IDbConnection conn, int companyId, DateTime companyStart, DateTime date,
        List<FsBalance> balances, List<string>? warnings)
    {
        var book = balances.Where(b => b.Account.StartsWith("242", StringComparison.Ordinal)).Sum(b => b.NetDebit);
        if (book <= 0) return balances;
        var assets = (await conn.QueryAsync<(int Id, string Account, decimal Cost, int Months, decimal AccumulatedOpening, DateTime StartDate,
                DateTime? DisposalDate, bool ByDay)>("""
            select id, asset_account, original_cost, months, accumulated_opening, start_date::timestamp, disposal_date::timestamp, prorate_by_day
            from fixed_assets where company_id = @companyId and kind = 'tool' and asset_account like '242%'
                and (disposal_date is null or disposal_date > @date::date)
            """, new { companyId, date = date.Date })).ToList();
        if (assets.Count == 0)
        {
            warnings?.Add($"{FinancialReports.Fmt(book)} dư Nợ TK 242 không thuộc chi phí trả trước nào đang theo dõi phân bổ: xếp vào chi phí trả trước ngắn hạn [151].");
            return balances;
        }
        var ids = assets.Select(a => a.Id).ToArray();
        var actual = (await conn.QueryAsync<(int AssetId, int Year, int Month, decimal Amount)>(
                "select asset_id, year, month, amount from depreciation_lines where asset_id = any(@ids)", new { ids }))
            .ToLookup(x => x.AssetId);
        var revs = await AssetService.Revaluations(conn, null, ids);
        var longTerm = new Dictionary<string, decimal>();
        decimal linked = 0;
        foreach (var a in assets)
        {
            var (bookAt, lt) = PrepaidTerms.Position(a.Cost, a.Months, a.AccumulatedOpening, a.StartDate, a.DisposalDate, a.ByDay, revs[a.Id].ToList(),
                actual[a.Id].ToDictionary(x => (x.Year, x.Month), x => x.Amount), companyStart, date);
            linked += bookAt;
            if (lt > 0) longTerm[a.Account] = longTerm.GetValueOrDefault(a.Account) + lt;
        }
        var (split, _) = FinancialReports.SplitLongTermPrepaid(balances, longTerm);
        if (warnings is not null && book - linked >= 1 && book - linked >= book * 0.005m)
            warnings.Add($"{FinancialReports.Fmt(book - linked)} dư Nợ TK 242 không thuộc chi phí trả trước nào đang theo dõi phân bổ: xếp vào chi phí trả trước ngắn hạn [151] (khai ở danh mục chi phí trả trước để tách dài hạn).");
        return split;
    }

    private static async Task<List<FsBalance>> BalancesAt(IDbConnection conn, int companyId, DateTime date)
        => (await conn.QueryAsync<FsBalance>("""
            -- Chỉ TK theo dõi đối tượng (131, 331…) mới tách dư Nợ/Có theo đối tượng; TK khác (3331, 511…) gộp một số dư
            -- dù dòng sổ có ghi đối tượng, nếu không bút toán khấu trừ/kết chuyển (không đối tượng) sẽ làm lệch hai bên.
            select x.account as "Account", nullif(case when a.track_partner then x.partner_id else 0 end, 0) as "PartnerId", sum(x.d) as "NetDebit" from (
                select account, coalesce(partner_id, 0) as partner_id, debit - credit as d from opening_balances where company_id = @companyId
                union all
                select account, coalesce(partner_id, 0), debit - credit from ledger_entries
                where company_id = @companyId and posting_date <= @date::date
            ) x left join accounts a on a.company_id = @companyId and a.code = x.account
            group by x.account, case when a.track_partner then x.partner_id else 0 end having sum(x.d) <> 0
            """, new { companyId, date = date.Date })).ToList();

    private static async Task<List<FsMovement>> Movements(IDbConnection conn, int companyId, DateTime from, DateTime to, string[] excludeTypes)
        => (await conn.QueryAsync<FsMovement>("""
            -- Bút toán đánh giá chênh lệch tỷ giá (TG) mang đối ứng giả "#FX": B03 tách vào dòng 61.
            -- Dòng chênh lệch tỷ giá ghi sổ (fx_contra): vế tiền / công nợ lấy đối ứng của dòng gốc (trả NCC, chi phí…), vế 515 / 635 mang "#FX"
            -- để không bị tính là lãi vay đã trả / lãi đầu tư (chênh lệch đã thực hiện thuộc hoạt động kinh doanh). Vế tiền luôn gắn với một khoản chi
            -- (dòng gốc Có TK tiền) nên ghi vào chiều chi: lỗ cộng thêm, lãi giảm trừ số chi — không thành "tiền thu khác".
            select le.account as "Account",
                   case when le.voucher_type = 'TG' then '#FX'
                        when vl.fx_contra is null then le.contra_account
                        when le.account like '515%' or le.account like '635%' then '#FX'
                        else vl.fx_contra end as "Contra",
                   sum(case when fx.cash then 0 else le.debit end) as "Debit",
                   sum(case when fx.cash then le.credit - le.debit else le.credit end) as "Credit"
            from ledger_entries le left join voucher_lines vl on vl.id = le.line_id
            cross join lateral (select vl.fx_contra is not null and le.account ~ '^11[123]' as cash) fx
            where le.company_id = @companyId and le.posting_date between @from::date and @to::date and not (le.voucher_type = any(@excludeTypes))
            group by 1, 2
            """, new { companyId, from = from.Date, to = to.Date, excludeTypes })).ToList();

    // ---------------------------------------------------------------- thuế GTGT

    /// <param name="Imported">Hàng nhập khẩu: số / ngày là của tờ khai hải quan, giá trị là giá tính thuế GTGT khâu nhập khẩu (chỉ tiêu [23a] / [24a]).</param>
    internal sealed record VatRow(long VoucherId, string VoucherType, string VoucherNo, DateTime VoucherDate, string? InvoiceSeries,
        string? InvoiceNo, DateTime? InvoiceDate, string? PartnerName, string? TaxCode, string? Description, decimal? VatRate,
        decimal Net, decimal Vat, bool Manual, bool Imported);

    /// <summary>
    /// Số thuế GTGT đã nộp trong kỳ theo chứng từ: dòng Nợ 33311 / Có 11x không có thuế suất, giá trị chưa thuế, hoá đơn
    /// (có các thông tin đó là ghi giảm thuế đầu ra — kê ở bảng kê bán ra). Bút toán huỷ chứng từ nộp thuế mang dấu âm.
    /// </summary>
    internal static async Task<Dictionary<long, decimal>> VatPaidAsync(IDbConnection conn, int companyId, DateTime from, DateTime to)
        => (await conn.QueryAsync<(long Id, decimal Amount)>("""
            select d.id, sum(l.amount_vnd) * case when d.reversal_of is null then 1 else -1 end
            from vouchers d
            join vouchers v on v.id = coalesce(d.reversal_of, d.id)
            join voucher_lines l on l.voucher_id = v.id
            where d.company_id = @companyId and d.status = 'posted' and d.posting_date between @from::date and @to::date
              and v.voucher_type not in ('HD', 'TL', 'MH', 'TM', 'KT', 'KC', 'NT')
              and l.debit_account like '33311%' and l.credit_account like '11%' and l.vat_rate is null and coalesce(l.vat_base, 0) = 0
              and num_nonnulls(l.invoice_series, l.invoice_no, l.invoice_date, l.invoice_partner_name, l.invoice_tax_code) = 0
            group by d.id
            """, new { companyId, from = from.Date, to = to.Date })).ToDictionary(x => x.Id, x => x.Amount);

    /// <summary>
    /// Bảng kê hoá đơn: chứng từ bán (HD, trả lại TL ghi âm) / mua (MH, trả lại TM ghi âm) đã ghi sổ, gộp theo hoá đơn × thuế suất;
    /// cộng các dòng hạch toán tay Có 33311 / Nợ 133 ở chứng từ khác (trừ bút toán khấu trừ, kết chuyển) — theo hoá đơn riêng của dòng nếu có;
    /// bút toán huỷ trừ lại các dòng thuế của chứng từ gốc. Thuế GTGT nộp thay nhà thầu nước ngoài (chứng từ NT) không phải thuế đầu ra — kê ở 01/NTNN;
    /// phần được khấu trừ (Nợ 133) vẫn lên bảng kê mua vào.
    /// Hoá đơn mua hàng nhập khẩu kê theo tờ khai hải quan: giá trị = trị giá tính thuế + thuế nhập khẩu + TTĐB + bảo vệ môi trường.
    /// </summary>
    internal static async Task<List<VatRow>> VatRows(IDbConnection conn, int companyId, string side, DateTime from, DateTime to)
    {
        var (plus, minus, acc, accSide) = side == "out" ? ("HD", "TL", "33311%", "credit_account") : ("MH", "TM", "133%", "debit_account");
        var otherSide = side == "out" ? "debit_account" : "credit_account";
        var trade = await conn.QueryAsync<VatRow>("""
            select v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   case when v.is_import then null else v.invoice_series end as "InvoiceSeries",
                   case when v.is_import then coalesce(v.customs_no, v.invoice_no) else v.invoice_no end as "InvoiceNo",
                   (case when v.is_import then coalesce(v.customs_date, v.invoice_date) else v.invoice_date end)::timestamp as "InvoiceDate",
                   coalesce(v.partner_name, p.name) as "PartnerName", p.tax_code as "TaxCode", v.description as "Description",
                   l.vat_rate as "VatRate",
                   sum(case when v.is_import then coalesce(l.customs_value, 0) + l.import_tax + l.excise_tax + l.env_tax else l.net_vnd end)
                       * case when v.voucher_type = @minus then -1 else 1 end as "Net",
                   sum(l.vat_vnd) * case when v.voucher_type = @minus then -1 else 1 end as "Vat",
                   false as "Manual", v.is_import as "Imported"
            from vouchers v join trade_lines l on l.voucher_id = v.id
            left join partners p on p.id = v.partner_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in (@plus, @minus)
              and v.posting_date between @from::date and @to::date
              and not v.invoice_later -- hàng về trước hoá đơn: kê theo chứng từ nhận hoá đơn (NH)
            group by v.id, p.name, p.tax_code, l.vat_rate
            order by v.posting_date, v.voucher_no
            """, new { companyId, plus, minus, from = from.Date, to = to.Date });
        // Dòng thuế có hoá đơn riêng (giấy thanh toán tạm ứng nhiều người bán…): kê theo hoá đơn, tên, MST của dòng.
        // Bút toán huỷ (vouchers.reversal_of) kê âm các dòng thuế của chứng từ gốc ở kỳ của bút toán huỷ.
        var manual = await conn.QueryAsync<VatRow>($"""
            select d.id as "VoucherId", d.voucher_type as "VoucherType", d.voucher_no as "VoucherNo", d.voucher_date::timestamp as "VoucherDate",
                   case when i.own then l.invoice_series else v.invoice_series end as "InvoiceSeries",
                   case when i.own then l.invoice_no else v.invoice_no end as "InvoiceNo",
                   (case when i.own then coalesce(l.invoice_date, v.invoice_date) else v.invoice_date end)::timestamp as "InvoiceDate",
                   case when i.own and l.invoice_partner_name is not null then l.invoice_partner_name else coalesce(v.partner_name, p.name) end as "PartnerName",
                   case when i.own and l.invoice_partner_name is not null then l.invoice_tax_code else p.tax_code end as "TaxCode",
                   coalesce(l.description, v.description) as "Description",
                   l.vat_rate as "VatRate", coalesce(sum(l.vat_base * case when l.{accSide} like @acc then 1 else -1 end), 0) * i.sign as "Net",
                   sum(l.amount_vnd * case when l.{accSide} like @acc then 1 else -1 end) * i.sign as "Vat", true as "Manual",
                   bool_or(l.credit_account like '33312%') as "Imported"
            from vouchers d
            join vouchers v on v.id = coalesce(d.reversal_of, d.id)
            join voucher_lines l on l.voucher_id = v.id
            cross join lateral (select num_nonnulls(l.invoice_series, l.invoice_no, l.invoice_date, l.invoice_partner_name, l.invoice_tax_code) > 0 as own,
                                       case when d.reversal_of is null then 1 else -1 end as sign) i
            left join partners p on p.id = coalesce(l.partner_id, v.partner_id)
            where d.company_id = @companyId and d.status = 'posted'
              and v.voucher_type not in ('HD', 'TL', 'MH', 'TM', 'KT', 'KC'{(side == "out" ? ", 'NT'" : "")})
              and ((l.{accSide} like @acc and l.{otherSide} not like @acc)
                   -- Ghi giảm thuế có thuế suất (giảm giá hàng mua: Có 1331) — kê âm.
                   or (l.vat_rate is not null and l.{otherSide} like @acc and l.{accSide} not like @acc))
              and d.posting_date between @from::date and @to::date
            group by d.id, v.id, p.name, p.tax_code, coalesce(l.description, v.description), l.vat_rate, i.own, i.sign,
                     l.invoice_series, l.invoice_no, l.invoice_date, l.invoice_partner_name, l.invoice_tax_code
            order by d.posting_date, d.voucher_no, 6
            """, new { companyId, acc, from = from.Date, to = to.Date });
        return trade.Concat(manual).ToList();
    }
}
