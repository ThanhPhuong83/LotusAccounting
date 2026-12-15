using System.Globalization;
using System.Data;
using System.Text;
using ClosedXML.Excel;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ErrorNoticeLineInput(long EinvoiceId, string Nature, string? Reason);
public sealed record ErrorNoticeInput(int Kind, DateTime NoticeDate, string? Place, string? TaxNoticeNo, DateTime? TaxNoticeDate, string? Note,
    List<ErrorNoticeLineInput>? Lines);

/// <summary>
/// Thông báo hoá đơn điện tử đã lập sai 04/SS-HĐĐT (132, rà lại 172 — xem <see cref="ErrorNoticeRules"/>): chọn hoá đơn đã cấp số, cột "Thông báo/ Giải trình"
/// (mẫu trước 01/6/2025: huỷ / điều chỉnh / thay thế / giải trình), lý do; tải XML (2.1.1 — QĐ 1233/QĐ-CT) và mẫu Excel 9 cột; ghi nhận đã gửi và kết quả tiếp nhận
/// của cơ quan thuế. Hoá đơn trên thông báo hiện ở màn Hoá đơn điện tử.
/// </summary>
public static class EInvoiceErrorNoticeEndpoints
{
    private sealed record Head(int Id, int Kind, DateTime NoticeDate, string? Place, string? TaxNoticeNo, DateTime? TaxNoticeDate, string Status,
        DateTime? SentDate, string? TransactionNo, DateTime? ResultDate, string? ResultNo, string? RejectReason, string? Note,
        string CompanyName, string? TaxCode, string? TaxOfficeCode, string? TaxOfficeName);
    private sealed record LineRow(int NoticeId, int LineNo, long EinvoiceId, string Nature, string Reason, string TemplateCode, string Serial, int InvoiceNo,
        DateTime IssueDate, string? TaxAuthCode, string EinvoiceStatus, string VoucherNo, string? Customer, decimal Total);

    private const string HeadSql = """
        select n.id as "Id", n.kind::int as "Kind", n.notice_date::timestamp as "NoticeDate", n.place as "Place", n.tax_notice_no as "TaxNoticeNo",
               n.tax_notice_date::timestamp as "TaxNoticeDate", n.status as "Status", n.sent_date::timestamp as "SentDate", n.transaction_no as "TransactionNo",
               n.result_date::timestamp as "ResultDate", n.result_no as "ResultNo", n.reject_reason as "RejectReason", n.note as "Note",
               c.name as "CompanyName", c.tax_code as "TaxCode", c.tax_office_code as "TaxOfficeCode", c.tax_office_name as "TaxOfficeName"
        from einvoice_error_notices n join companies c on c.id = n.company_id
        """;

    private static Task<IEnumerable<LineRow>> LinesAsync(IDbConnection conn, IDbTransaction? tx, int[] ids)
        => conn.QueryAsync<LineRow>("""
            select l.notice_id as "NoticeId", l.line_no as "LineNo", l.einvoice_id as "EinvoiceId", l.nature as "Nature", l.reason as "Reason",
                   e.template_code as "TemplateCode", e.serial as "Serial", e.invoice_no as "InvoiceNo", e.issue_date::timestamp as "IssueDate",
                   e.tax_auth_code as "TaxAuthCode", e.status as "EinvoiceStatus", v.voucher_no as "VoucherNo", coalesce(v.partner_name, p.name) as "Customer",
                   e.total_payment as "Total"
            from einvoice_error_notice_lines l join einvoices e on e.id = l.einvoice_id join vouchers v on v.id = e.voucher_id
            left join partners p on p.id = v.partner_id
            where l.notice_id = any(@ids) order by l.notice_id, l.line_no
            """, new { ids }, tx);

    private static ErrorNoticeDoc Doc(Head h, IEnumerable<LineRow> lines) => new(h.Kind, h.NoticeDate, h.Place, h.TaxNoticeNo, h.TaxNoticeDate,
        h.TaxOfficeCode, h.TaxOfficeName, h.CompanyName, h.TaxCode,
        lines.Select(l => new ErrorNoticeLine(l.TemplateCode, l.Serial, l.InvoiceNo, l.IssueDate, l.TaxAuthCode, l.Nature, l.Reason, l.EinvoiceStatus)).ToList());

    private static object View(Head h, List<LineRow> lines) => new
    {
        id = h.Id, kind = h.Kind, notice_date = h.NoticeDate, place = h.Place, tax_notice_no = h.TaxNoticeNo, tax_notice_date = h.TaxNoticeDate,
        status = h.Status, sent_date = h.SentDate, transaction_no = h.TransactionNo, result_date = h.ResultDate, result_no = h.ResultNo,
        reject_reason = h.RejectReason, note = h.Note,
        legacy = ErrorNoticeRules.IsLegacy(h.NoticeDate), form_name = ErrorNoticeRules.IsLegacy(h.NoticeDate) ? ErrorNoticeRules.LegacyFormName : ErrorNoticeRules.FormName,
        legal_basis = ErrorNoticeRules.LegalBasis(h.NoticeDate),
        invoices = string.Join(", ", lines.Select(l => $"{l.Serial}/{l.InvoiceNo}")),
        lines = lines.Select(l => new
        {
            einvoice_id = l.EinvoiceId, nature = l.Nature, nature_label = ErrorNoticeRules.NatureLabel(l.Nature), reason = l.Reason, template_code = l.TemplateCode, serial = l.Serial, invoice_no = l.InvoiceNo,
            issue_date = l.IssueDate, tax_auth_code = l.TaxAuthCode, einvoice_status = l.EinvoiceStatus, voucher_no = l.VoucherNo, customer = l.Customer, total = l.Total,
        }),
        errors = h.Status == "draft" ? ErrorNoticeRules.Validate(Doc(h, lines)) : [],
    };

    private static async Task<(Head Head, List<LineRow> Lines)> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
    {
        var h = await conn.QuerySingleOrDefaultAsync<Head>(HeadSql + " where n.id = @id and n.company_id = @companyId" + (forUpdate ? " for update of n" : ""),
                    new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy thông báo hoá đơn có sai sót.", 404);
        return (h, (await LinesAsync(conn, tx, [id])).ToList());
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Lưu đầu thông báo + dòng (kiểm tra cơ bản: hoá đơn thuộc đơn vị, đã cấp số, không trùng, tính chất hợp lệ).</summary>
    private static async Task<int> SaveAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, int? id, ErrorNoticeInput i)
    {
        if (i.Kind is not (1 or 2)) throw new ErpException("Loại thông báo phải là 1 hoặc 2.");
        if (i.NoticeDate.Date > DateTime.Today) throw new ErpException("Ngày lập thông báo không được sau hôm nay.");
        var lines = i.Lines ?? [];
        if (lines.Count > 500) throw new ErpException("Tối đa 500 hoá đơn một thông báo.");
        if (lines.Select(l => l.EinvoiceId).Distinct().Count() != lines.Count) throw new ErpException("Có hoá đơn trùng trên thông báo.");
        if (ErrorNoticeRules.IsLegacy(i.NoticeDate))
        {
            if (lines.Any(l => !ErrorNoticeRules.Natures.ContainsKey(l.Nature ?? "")))
                throw new ErpException("Thông báo lập trước 01/6/2025: tính chất phải là huỷ, điều chỉnh, thay thế hoặc giải trình.");
        }
        else if (lines.Any(l => !ErrorNoticeRules.NewNatures.ContainsKey(l.Nature ?? "")))
            throw new ErpException("Cột \"Thông báo/ Giải trình\" phải là thông báo hoặc giải trình (" + ErrorNoticeRules.LegalBasis(i.NoticeDate)
                                   + "; không còn huỷ / điều chỉnh / thay thế trên thông báo).");
        var eids = lines.Select(l => l.EinvoiceId).ToArray();
        if (eids.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from einvoices where id = any(@eids) and company_id = @companyId and invoice_no is not null", new { eids, companyId }, tx) != eids.Length)
            throw new ErpException("Chỉ chọn hoá đơn điện tử đã cấp số của đơn vị đang làm việc.");
        // Điểm đ khoản 1 Điều 10 TT 91/2026/TT-BTC: hoá đơn lập sai đã gửi theo Bảng tổng hợp → điều chỉnh / thay thế trên Bảng tổng hợp kỳ sau, không gửi 04/SS.
        if (i.Kind == 1 && eids.Length > 0 && await conn.QueryFirstOrDefaultAsync<string?>("""
                select e.serial || '/' || e.invoice_no from einvoice_summary_rows r join einvoice_summaries m on m.id = r.summary_id join einvoices e on e.id = r.einvoice_id
                where r.einvoice_id = any(@eids) and m.status in ('sent', 'accepted') limit 1
                """, new { eids }, tx) is string sent)
            throw new ErpException($"Hoá đơn {sent} đã gửi cơ quan thuế theo Bảng tổng hợp (01/TH-HĐĐT) — sai thì điều chỉnh / thay thế và đưa lên Bảng tổng hợp kỳ sau, "
                                   + "không gửi thông báo 04/SS (điểm đ khoản 1 Điều 10 TT 91/2026/TT-BTC).");
        var p = new
        {
            companyId, userId, id, kind = i.Kind, date = i.NoticeDate.Date, place = Clean(i.Place), taxNo = i.Kind == 2 ? Clean(i.TaxNoticeNo) : null,
            taxDate = i.Kind == 2 ? i.TaxNoticeDate?.Date : null, note = Clean(i.Note),
        };
        if (id is null)
            id = await conn.ExecuteScalarAsync<int>("""
                insert into einvoice_error_notices(company_id, kind, notice_date, place, tax_notice_no, tax_notice_date, note, created_by)
                values (@companyId, @kind, @date, @place, @taxNo, @taxDate, @note, @userId) returning id
                """, p, tx);
        else
        {
            await conn.ExecuteAsync("""
                update einvoice_error_notices set kind = @kind, notice_date = @date, place = @place, tax_notice_no = @taxNo, tax_notice_date = @taxDate,
                    note = @note, updated_at = now() where id = @id
                """, p, tx);
            await conn.ExecuteAsync("delete from einvoice_error_notice_lines where notice_id = @id", new { id }, tx);
        }
        for (var k = 0; k < lines.Count; k++)
            await conn.ExecuteAsync("""
                insert into einvoice_error_notice_lines(notice_id, line_no, einvoice_id, nature, reason) values (@id, @n, @e, @nature, @reason)
                """, new { id, n = k + 1, e = lines[k].EinvoiceId, nature = lines[k].Nature, reason = lines[k].Reason?.Trim() ?? "" }, tx);
        return id.Value;
    }

    /// <summary>
    /// Mẫu 04/SS-HĐĐT dạng Excel đúng bố cục văn bản: quốc hiệu, tên mẫu, kính gửi, người nộp thuế, bảng 9 cột (1)…(9), ghi chú, chữ ký.
    /// Mẫu trước 01/6/2025: cột (7) "Loại áp dụng hóa đơn điện tử", (8) "Tính chất thông báo" như XML cũ.
    /// </summary>
    internal static byte[] FormXlsx(ErrorNoticeDoc d)
    {
        var legacy = ErrorNoticeRules.IsLegacy(d.NoticeDate);
        string[] heads = legacy
            ? ["STT", "Mã CQT cấp", "Ký hiệu mẫu hóa đơn", "Ký hiệu hóa đơn", "Số hóa đơn điện tử", "Ngày lập hóa đơn", "Loại áp dụng hóa đơn điện tử",
               "Tính chất thông báo", "Lý do"]
            : ["STT", "Mã CQT cấp", "Ký hiệu mẫu hóa đơn", "Ký hiệu hóa đơn", "Số hóa đơn điện tử", "Ngày lập hóa đơn", "Loại hóa đơn điện tử",
               "Thông báo/ Giải trình", "Lý do/Thông báo của CQT"];
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("04-SS-HDDT");
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 12;
        void Line(int r, string text, bool bold = false, bool center = true, bool italic = false)
        {
            var rg = ws.Range(r, 1, r, 9).Merge();
            rg.Value = text;
            rg.Style.Font.Bold = bold;
            rg.Style.Font.Italic = italic;
            rg.Style.Alignment.Horizontal = center ? XLAlignmentHorizontalValues.Center : XLAlignmentHorizontalValues.Left;
            rg.Style.Alignment.WrapText = true;
        }
        Line(1, "Mẫu số: " + ErrorNoticeRules.FormCode, center: false);
        Line(2, "(" + ErrorNoticeRules.LegalBasis(d.NoticeDate) + ")", center: false, italic: true);
        Line(4, "CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", bold: true);
        Line(5, "Độc lập - Tự do - Hạnh phúc", bold: true);
        Line(7, (legacy ? ErrorNoticeRules.LegacyFormName : ErrorNoticeRules.FormName).ToUpper(CultureInfo.GetCultureInfo("vi-VN")), bold: true);
        Line(8, "Kính gửi: " + (d.TaxOfficeName ?? ""));
        Line(9, "Tên người nộp thuế: " + d.CompanyName, center: false);
        Line(10, "Mã số thuế: " + (d.TaxCode ?? ""), center: false);
        var r0 = 11;
        if (d.Kind == 2)
        {
            Line(r0++, $"Thông báo của cơ quan thuế số {d.TaxNoticeNo} ngày {d.TaxNoticeDate:dd'/'MM'/'yyyy}", center: false);
        }
        Line(r0++, legacy ? "Người nộp thuế thông báo về việc hóa đơn điện tử có sai sót như sau:" : "Người nộp thuế thông báo về việc hóa đơn điện tử đã lập sai như sau:",
            center: false);
        var hr = r0;
        for (var c = 0; c < 9; c++)
        {
            ws.Cell(hr, c + 1).Value = heads[c];
            ws.Cell(hr + 1, c + 1).Value = $"({c + 1})";
        }
        var head = ws.Range(hr, 1, hr + 1, 9);
        head.Style.Font.Bold = true;
        head.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        head.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        head.Style.Alignment.WrapText = true;
        var r = hr + 2;
        for (var i = 0; i < d.Lines.Count; i++, r++)
        {
            var l = d.Lines[i];
            ws.Cell(r, 1).Value = i + 1;
            ws.Cell(r, 2).Value = l.TaxAuthCode ?? "";
            ws.Cell(r, 3).Value = l.TemplateCode;
            ws.Cell(r, 4).Value = l.Serial;
            ws.Cell(r, 5).Value = l.InvoiceNo;
            ws.Cell(r, 6).Value = l.IssueDate.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
            // Cột (7) / thẻ LADHDDT: Phụ lục VI QĐ 1233/QĐ-CT theo ngày lập hoá đơn.
            ws.Cell(r, 7).Value = legacy ? "1" : EInvoiceRules.LegalTypeLabel(EInvoiceRules.LegalType(l.IssueDate));
            ws.Cell(r, 8).Value = ErrorNoticeRules.NatureLabel(l.Nature);
            ws.Cell(r, 9).Value = legacy ? l.Reason.Trim() : ErrorNoticeRules.ReasonColumn(d, l);
            ws.Cell(r, 2).Style.NumberFormat.Format = "@";
            ws.Cell(r, 3).Style.NumberFormat.Format = "@";
        }
        var table = ws.Range(hr, 1, Math.Max(r - 1, hr + 1), 9);
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        ws.Range(hr + 2, 1, Math.Max(r - 1, hr + 2), 9).Style.Alignment.WrapText = true;
        r++;
        if (!legacy)
        {
            Line(r++, "Ghi chú:", center: false, italic: true);
            Line(r++, "(2): Mã CQT cấp đối với hóa đơn có mã của CQT, hóa đơn không có mã của CQT để trống.", center: false, italic: true);
            Line(r++, "(8): Trường hợp hóa đơn điện tử đã lập sai và người bán thực hiện Thông báo/Trường hợp CQT thông báo thì người nộp thuế giải trình.",
                center: false, italic: true);
            r++;
        }
        ws.Range(r, 1, r, 4).Merge().Value = "NGƯỜI MUA";
        ws.Range(r + 1, 1, r + 1, 4).Merge().Value = "(Chữ ký số của người mua nếu có)";
        ws.Range(r - 1, 5, r - 1, 9).Merge().Value = $"{d.Place ?? "……"}, ngày {d.NoticeDate:dd} tháng {d.NoticeDate:MM} năm {d.NoticeDate:yyyy}";
        ws.Range(r, 5, r, 9).Merge().Value = "NGƯỜI NỘP THUẾ hoặc ĐẠI DIỆN HỢP PHÁP CỦA NGƯỜI NỘP THUẾ";
        ws.Range(r + 1, 5, r + 1, 9).Merge().Value = "(Chữ ký số, chữ ký điện tử của người nộp thuế)";
        var sig = ws.Range(r - 1, 1, r + 1, 9);
        sig.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        sig.Style.Alignment.WrapText = true;
        ws.Range(r, 1, r, 9).Style.Font.Bold = true;
        ws.Range(r + 1, 1, r + 1, 9).Style.Font.Italic = true;
        double[] widths = [6, 16, 10, 12, 12, 13, 20, 14, 40];
        for (var c = 0; c < 9; c++) ws.Column(c + 1).Width = widths[c];
        ws.Row(hr).Height = 32;
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.FitToPages(1, 0);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoice/error-notices").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            var heads = (await conn.QueryAsync<Head>(HeadSql + """

                 where n.company_id = @companyId and (@from::date is null or n.notice_date >= @from::date) and (@to::date is null or n.notice_date <= @to::date)
                 order by n.notice_date desc, n.id desc
                 """, new { companyId = ctx.CompanyId(), from, to })).ToList();
            var lines = (await LinesAsync(conn, null, heads.Select(h => h.Id).ToArray())).ToLookup(l => l.NoticeId);
            return Results.Ok(heads.Select(h => View(h, lines[h.Id].ToList())));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, l) = await LoadAsync(conn, null, ctx.CompanyId(), id);
            return Results.Ok(View(h, l));
        }).RequirePerm(Perm.VoucherView);

        // Hoá đơn đã cấp số để chọn đưa vào thông báo.
        g.MapGet("/candidates", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select e.id, e.template_code, e.serial, e.invoice_no, e.issue_date::timestamp as issue_date, e.status, e.kind, e.tax_auth_code,
                       v.voucher_no, coalesce(v.partner_name, p.name) as customer, e.total_payment as total,
                       (select string_agg(n.id::text, ', ') from einvoice_error_notice_lines l join einvoice_error_notices n on n.id = l.notice_id
                        where l.einvoice_id = e.id and n.status <> 'rejected') as notices
                from einvoices e join vouchers v on v.id = e.voucher_id left join partners p on p.id = v.partner_id
                where e.company_id = @companyId and e.invoice_no is not null and e.issue_date between @from::date and @to::date
                order by e.issue_date, e.serial, e.invoice_no
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/xml", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, l) = await LoadAsync(conn, null, ctx.CompanyId(), id);
            var xml = EInvoiceRules.ToText(ErrorNoticeRules.BuildXml(Doc(h, l)));
            return Results.File(Encoding.UTF8.GetBytes(xml), "application/xml", $"04_SS_HDDT_{h.NoticeDate:yyyyMMdd}_{h.Id}.xml");
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/xlsx", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, l) = await LoadAsync(conn, null, ctx.CompanyId(), id);
            return Results.File(FormXlsx(Doc(h, l)), Excel.ContentType, $"04_SS_HDDT_{h.NoticeDate:yyyyMMdd}_{h.Id}.xlsx");
        }).RequirePerm(Perm.VoucherView).DataExport(ExportKind.Form);

        g.MapPost("", async (HttpContext ctx, Db db, ErrorNoticeInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var id = await SaveAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), null, i);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "create", "einvoice_error_notices", id);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, ErrorNoticeInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (h, _) = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Status != "draft") throw new ErpException("Thông báo đã gửi — không sửa (mở lại về nháp nếu ghi nhận nhầm).", 409);
            await SaveAsync(conn, tx, companyId, ctx.UserId(), id, i);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "einvoice_error_notices", id);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (h.Status != "draft") throw new ErpException("Chỉ xoá thông báo nháp.", 409);
            await conn.ExecuteAsync("delete from einvoice_error_notices where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "einvoice_error_notices", id);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/submit", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (h, l) = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Status != "draft") throw new ErpException("Thông báo đã gửi.", 409);
            var errs = ErrorNoticeRules.Validate(Doc(h, l));
            if (errs.Count > 0) throw new ErpException("Thông báo chưa đủ thông tin: " + string.Join(" ", errs));
            var date = (s.Date ?? DateTime.Today).Date;
            if (date < h.NoticeDate.Date || date > DateTime.Today) throw new ErpException("Ngày gửi phải từ ngày lập thông báo đến hôm nay.");
            await conn.ExecuteAsync("update einvoice_error_notices set status = 'sent', sent_date = @date, transaction_no = @no, updated_at = now() where id = @id",
                new { id, date, no = Clean(s.Reference) }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "submit", "einvoice_error_notices", id, s.Reference);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/accept", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (h.Status != "sent") throw new ErpException("Chỉ ghi nhận kết quả cho thông báo đã gửi.", 409);
            var date = (s.Date ?? DateTime.Today).Date;
            if (date < h.SentDate!.Value.Date || date > DateTime.Today) throw new ErpException("Ngày tiếp nhận phải từ ngày gửi đến hôm nay.");
            await conn.ExecuteAsync("update einvoice_error_notices set status = 'accepted', result_date = @date, result_no = @no, updated_at = now() where id = @id",
                new { id, date, no = Clean(s.Reference) });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "accept", "einvoice_error_notices", id, s.Reference);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/reject", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (h.Status != "sent") throw new ErpException("Chỉ ghi nhận kết quả cho thông báo đã gửi.", 409);
            if (string.IsNullOrWhiteSpace(s.Reason) || s.Reason.Trim().Length < 5) throw new ErpException("Nhập lý do cơ quan thuế không tiếp nhận (tối thiểu 5 ký tự).");
            await conn.ExecuteAsync("""
                update einvoice_error_notices set status = 'rejected', result_date = @date, reject_reason = @reason, updated_at = now() where id = @id
                """, new { id, date = (s.Date ?? DateTime.Today).Date, reason = s.Reason.Trim() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "reject", "einvoice_error_notices", id, s.Reason);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            var sql = h.Status switch
            {
                "sent" => "update einvoice_error_notices set status = 'draft', sent_date = null, transaction_no = null, updated_at = now() where id = @id",
                "accepted" or "rejected" => "update einvoice_error_notices set status = 'sent', result_date = null, result_no = null, reject_reason = null, updated_at = now() where id = @id",
                _ => throw new ErpException("Thông báo đang là nháp.", 409),
            };
            await conn.ExecuteAsync(sql, new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "reopen", "einvoice_error_notices", id, h.Status);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);
    }
}
