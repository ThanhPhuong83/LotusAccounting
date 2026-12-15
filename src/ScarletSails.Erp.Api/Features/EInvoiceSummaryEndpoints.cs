using System.Data;
using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record SummaryInput(string PeriodType, int PeriodYear, int PeriodNo, string? Currency, int? GoodsType, DateTime? SummaryDate, string? Place,
    string? Note, long? EinvoiceId);
public sealed record SummaryHeadInput(int? GoodsType, DateTime? SummaryDate, string? Place, string? Note);

/// <summary>
/// Bảng tổng hợp dữ liệu hoá đơn điện tử 01/TH-HĐĐT (177 — xem <see cref="SummaryRules"/>): hoá đơn đã cấp số của ký hiệu đánh dấu "chuyển dữ liệu theo bảng tổng hợp",
/// lập trong kỳ (tháng / quý theo kỳ khai GTGT), chưa có trên bảng nào (trừ bảng bị cơ quan thuế không tiếp nhận). Bảng đầu của kỳ là "lần đầu", sau đó là bảng bổ sung;
/// hoá đơn thay thế / điều chỉnh theo bảng kê 01/BK-ĐCTT đi bảng riêng (một hoá đơn). Dòng là bản chụp dữ liệu XML hoá đơn khi lập; nháp thì lập lại được.
/// </summary>
public static class EInvoiceSummaryEndpoints
{
    private sealed record Head(int Id, string PeriodType, int PeriodYear, int PeriodNo, bool FirstTime, int? SupplementNo, int SeqNo, string Currency, int GoodsType,
        DateTime SummaryDate, string? Place, int? ErrorListId, string Status, DateTime? SentDate, string? TransactionNo, DateTime? ResultDate, string? ResultNo,
        string? RejectReason, string? Note, string CompanyName, string? TaxCode, string? Address, string? ListNo, DateTime? ListDate);

    private sealed record RowRec(int SummaryId, int LineNo, long? EinvoiceId, int Status, string TemplateCode, string Serial, int InvoiceNo, DateTime IssueDate,
        string? BuyerName, string? BuyerTaxCode, string? BuyerAddress, string? CustomerCode, string? ItemCode, string ItemName, string? Unit, decimal? Quantity,
        decimal NetAmount, string? VatRate, decimal VatAmount, decimal TotalAmount, decimal? ExchangeRate, int? RelLegalType, string? RelTemplate, string? RelSerial,
        int? RelInvoiceNo, int? ReasonCode, string? Note);

    private sealed record Cand(long Id, string Kind, long? RelatedId, int? ErrorListId, string TemplateCode, string Serial, int InvoiceNo, DateTime IssueDate,
        string Xml, int? AdjustReason, string Status, string? CustomerCode, string VoucherNo, decimal Total, string? RelTemplate, string? RelSerial, int? RelNo,
        DateTime? RelDate, string? ListNo, DateTime? ListDate);

    private const string HeadSql = """
        select m.id as "Id", m.period_type as "PeriodType", m.period_year as "PeriodYear", m.period_no as "PeriodNo", m.first_time as "FirstTime",
               m.supplement_no as "SupplementNo", m.seq_no as "SeqNo", m.currency as "Currency", m.goods_type::int as "GoodsType",
               m.summary_date::timestamp as "SummaryDate", m.place as "Place", m.error_list_id as "ErrorListId", m.status as "Status",
               m.sent_date::timestamp as "SentDate", m.transaction_no as "TransactionNo", m.result_date::timestamp as "ResultDate", m.result_no as "ResultNo",
               m.reject_reason as "RejectReason", m.note as "Note", c.name as "CompanyName", c.tax_code as "TaxCode", c.address as "Address",
               l.list_no as "ListNo", l.list_date::timestamp as "ListDate"
        from einvoice_summaries m join companies c on c.id = m.company_id left join einvoice_error_lists l on l.id = m.error_list_id
        """;

    private static Task<IEnumerable<RowRec>> RowsAsync(IDbConnection conn, IDbTransaction? tx, int[] ids)
        => conn.QueryAsync<RowRec>("""
            select summary_id as "SummaryId", line_no as "LineNo", einvoice_id as "EinvoiceId", status::int as "Status", template_code as "TemplateCode",
                   serial as "Serial", invoice_no as "InvoiceNo", issue_date::timestamp as "IssueDate", buyer_name as "BuyerName", buyer_tax_code as "BuyerTaxCode",
                   buyer_address as "BuyerAddress", customer_code as "CustomerCode", item_code as "ItemCode", item_name as "ItemName", unit as "Unit",
                   quantity as "Quantity", net_amount as "NetAmount", vat_rate as "VatRate", vat_amount as "VatAmount", total_amount as "TotalAmount",
                   exchange_rate as "ExchangeRate", rel_legal_type::int as "RelLegalType", rel_template as "RelTemplate", rel_serial as "RelSerial",
                   rel_invoice_no as "RelInvoiceNo", reason_code::int as "ReasonCode", note as "Note"
            from einvoice_summary_rows where summary_id = any(@ids) order by summary_id, line_no
            """, new { ids }, tx);

    private static async Task<(Head Head, List<RowRec> Rows)> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
    {
        if (forUpdate) await conn.ExecuteAsync("select 1 from einvoice_summaries where id = @id for update", new { id }, tx);
        var h = await conn.QuerySingleOrDefaultAsync<Head>(HeadSql + " where m.id = @id and m.company_id = @companyId", new { id, companyId }, tx)
            ?? throw new ErpException("Không tìm thấy bảng tổng hợp.", 404);
        return (h, (await RowsAsync(conn, tx, [id])).ToList());
    }

    private static SummaryRow ToRow(RowRec r) => new(r.LineNo, r.Status, r.TemplateCode, r.Serial, r.InvoiceNo, r.IssueDate, r.BuyerName, r.BuyerTaxCode,
        r.BuyerAddress, r.CustomerCode, r.ItemCode, r.ItemName, r.Unit, r.Quantity, r.NetAmount, r.VatRate, r.VatAmount, r.TotalAmount, r.ExchangeRate,
        r.RelLegalType, r.RelTemplate, r.RelSerial, r.RelInvoiceNo, r.ReasonCode, r.Note);

    private static SummaryDoc Doc(Head h, IEnumerable<RowRec> rows) => new(h.PeriodType, h.PeriodYear, h.PeriodNo, h.FirstTime, h.SupplementNo, h.SeqNo, h.Currency,
        h.GoodsType, h.SummaryDate, h.Place, h.CompanyName, h.TaxCode, h.Address, h.ListNo, h.ListDate, rows.Select(ToRow).ToList());

    private static object View(Head h, List<RowRec> rows, CompanySettings s)
    {
        var due = SummaryRules.Due(h.PeriodType, h.PeriodYear, h.PeriodNo, s.Holidays);
        var doc = Doc(h, rows);
        return new
        {
            id = h.Id, period_type = h.PeriodType, period_year = h.PeriodYear, period_no = h.PeriodNo,
            period = SummaryRules.PeriodLabel(h.PeriodType, h.PeriodYear, h.PeriodNo), first_time = h.FirstTime, supplement_no = h.SupplementNo, seq_no = h.SeqNo,
            currency = h.Currency, goods_type = h.GoodsType, summary_date = h.SummaryDate, place = h.Place, error_list_id = h.ErrorListId, list_no = h.ListNo,
            list_date = h.ListDate, status = h.Status, sent_date = h.SentDate, transaction_no = h.TransactionNo, result_date = h.ResultDate, result_no = h.ResultNo,
            reject_reason = h.RejectReason, note = h.Note, due_date = due,
            overdue = h.Status == "draft" && DateTime.Today > due || h.Status != "draft" && h.SentDate > due,
            invoices = rows.Select(r => (r.TemplateCode, r.Serial, r.InvoiceNo)).Distinct().Count(), lines = rows.Count,
            net = rows.Sum(r => r.NetAmount), vat = rows.Sum(r => r.VatAmount), total = rows.Sum(r => r.TotalAmount),
            errors = h.Status == "draft" ? SummaryRules.Validate(doc) : [],
            rows = rows.Select(r => new
            {
                line_no = r.LineNo, einvoice_id = r.EinvoiceId, status = r.Status, status_label = SummaryRules.StatusLabels[r.Status], template_code = r.TemplateCode,
                serial = r.Serial, invoice_no = r.InvoiceNo, issue_date = r.IssueDate, buyer_name = r.BuyerName, buyer_tax_code = r.BuyerTaxCode,
                buyer_address = r.BuyerAddress, customer_code = r.CustomerCode, item_code = r.ItemCode, item_name = r.ItemName, unit = r.Unit, quantity = r.Quantity,
                net = r.NetAmount, vat_rate = r.VatRate, vat = r.VatAmount, total = r.TotalAmount, exchange_rate = r.ExchangeRate,
                related = SummaryRules.RelatedText(doc, ToRow(r)), note = r.Note,
            }),
        };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Hoá đơn của ký hiệu chuyển theo bảng tổng hợp, đã cấp số, lập trong kỳ, chưa có trên bảng nào còn hiệu lực (trừ bảng <paramref name="self"/>).</summary>
    private static async Task<List<Cand>> CandidatesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime from, DateTime to, int? self)
        => (await conn.QueryAsync<Cand>("""
            select e.id as "Id", e.kind as "Kind", e.related_id as "RelatedId", e.error_list_id as "ErrorListId", e.template_code as "TemplateCode",
                   e.serial as "Serial", e.invoice_no as "InvoiceNo", e.issue_date::timestamp as "IssueDate", e.xml as "Xml", e.adjust_reason::int as "AdjustReason",
                   e.status as "Status", p.code as "CustomerCode", v.voucher_no as "VoucherNo", e.total_payment as "Total",
                   r.template_code as "RelTemplate", r.serial as "RelSerial", r.invoice_no as "RelNo", r.issue_date::timestamp as "RelDate",
                   l.list_no as "ListNo", l.list_date::timestamp as "ListDate"
            from einvoices e
            join einvoice_series s on s.company_id = e.company_id and s.template_code = e.template_code and s.serial = e.serial and s.summary_transfer
            join vouchers v on v.id = e.voucher_id
            left join partners p on p.id = v.partner_id
            left join einvoices r on r.id = e.related_id
            left join einvoice_error_lists l on l.id = e.error_list_id
            where e.company_id = @companyId and e.invoice_no is not null and e.status in ('sent', 'issued', 'accepted', 'replaced')
              and e.issue_date between @from::date and @to::date and e.xml is not null
              and not exists (select 1 from einvoice_summary_rows x join einvoice_summaries m on m.id = x.summary_id
                              where x.einvoice_id = e.id and m.status <> 'rejected' and m.id <> coalesce(@self, 0))
            order by e.issue_date, e.template_code, e.serial, e.invoice_no
            """, new { companyId, from, to, self }, tx)).ToList();

    private static List<SummaryRow> BuildRows(IEnumerable<Cand> invoices)
    {
        var rows = new List<SummaryRow>();
        foreach (var c in invoices)
        {
            SummaryRelated? rel = c.RelSerial is null ? null
                : new(c.RelTemplate!, c.RelSerial, c.RelNo!.Value, c.RelDate!.Value, c.AdjustReason ?? EInvoiceAdjustReasons.Default(c.Kind, c.RelSerial));
            rows.AddRange(SummaryRules.FromInvoice(c.Xml, rows.Count + 1, SummaryRules.StatusOf(c.Kind), c.TemplateCode, c.Serial, c.InvoiceNo, c.IssueDate,
                c.CustomerCode, c.ErrorListId is null ? rel : null));
        }
        return rows;
    }

    private static async Task InsertRowsAsync(IDbConnection conn, IDbTransaction tx, int summaryId, List<(long EinvoiceId, SummaryRow Row)> rows)
    {
        await conn.ExecuteAsync("delete from einvoice_summary_rows where summary_id = @summaryId", new { summaryId }, tx);
        foreach (var (eid, r) in rows)
            await conn.ExecuteAsync("""
                insert into einvoice_summary_rows(summary_id, line_no, einvoice_id, status, template_code, serial, invoice_no, issue_date, buyer_name, buyer_tax_code,
                    buyer_address, customer_code, item_code, item_name, unit, quantity, net_amount, vat_rate, vat_amount, total_amount, exchange_rate, rel_legal_type,
                    rel_template, rel_serial, rel_invoice_no, reason_code, note)
                values (@summaryId, @No, @eid, @Status, @TemplateCode, @Serial, @InvoiceNo, @IssueDate, @BuyerName, @BuyerTaxCode, @BuyerAddress, @CustomerCode,
                    @ItemCode, left(@ItemName, 500), @Unit, @Quantity, @Net, @VatRate, @Vat, @Total, @ExchangeRate, @RelLegalType, @RelTemplate, @RelSerial,
                    @RelInvoiceNo, @ReasonCode, @Note)
                """, new
            {
                summaryId, eid, r.No, r.Status, r.TemplateCode, r.Serial, r.InvoiceNo, r.IssueDate, r.BuyerName, r.BuyerTaxCode, r.BuyerAddress, r.CustomerCode,
                r.ItemCode, r.ItemName, r.Unit, r.Quantity, r.Net, r.VatRate, r.Vat, r.Total, r.ExchangeRate, RelLegalType = (short?)r.RelLegalType, r.RelTemplate,
                r.RelSerial, r.RelInvoiceNo, ReasonCode = (short?)r.ReasonCode, r.Note,
            }, tx);
    }

    /// <summary>Chọn hoá đơn cho bảng: một hoá đơn theo bảng kê (<paramref name="einvoiceId"/>) hoặc mọi hoá đơn còn lại cùng loại tiền, không theo bảng kê.</summary>
    private static List<(long, SummaryRow)> Pick(List<Cand> cands, string currency, long? einvoiceId, out int? listId)
    {
        listId = null;
        List<Cand> chosen;
        if (einvoiceId is long eid)
        {
            var c = cands.FirstOrDefault(x => x.Id == eid)
                ?? throw new ErpException("Hoá đơn không thuộc kỳ, không thuộc ký hiệu chuyển theo bảng tổng hợp hoặc đã có trên bảng tổng hợp khác.");
            if (c.ErrorListId is null) throw new ErpException("Bảng riêng một hoá đơn chỉ dùng cho hoá đơn thay thế / điều chỉnh theo bảng kê 01/BK-ĐCTT.");
            if (SummaryRules.CurrencyOf(c.Xml) != currency) throw new ErpException($"Hoá đơn lập bằng {SummaryRules.CurrencyOf(c.Xml)} — chọn đúng loại tiền.");
            listId = c.ErrorListId;
            chosen = [c];
        }
        else chosen = cands.Where(c => c.ErrorListId is null && SummaryRules.CurrencyOf(c.Xml) == currency).ToList();
        if (chosen.Count == 0) throw new ErpException("Không có hoá đơn chưa tổng hợp trong kỳ (ký hiệu chuyển theo bảng tổng hợp, đã cấp số, đúng loại tiền).");
        var result = new List<(long, SummaryRow)>();
        foreach (var c in chosen)
            foreach (var r in BuildRows([c]))
                result.Add((c.Id, r with { No = result.Count + 1 }));
        return result;
    }

    private static void CheckPeriod(string type, int year, int no)
    {
        if (type is not ("T" or "Q")) throw new ErpException("Loại kỳ dữ liệu là tháng (T) hoặc quý (Q).");
        if (year < 2000 || year > 2999 || no < 1 || no > (type == "T" ? 12 : 4)) throw new ErpException("Kỳ dữ liệu không hợp lệ.");
    }

    public static async Task<int> CreateAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, SummaryInput i)
    {
        var type = (i.PeriodType ?? "").Trim().ToUpperInvariant();
        CheckPeriod(type, i.PeriodYear, i.PeriodNo);
        var (from, to) = SummaryRules.Range(type, i.PeriodYear, i.PeriodNo);
        var currency = (Clean(i.Currency) ?? "VND").ToUpperInvariant();
        var goods = i.GoodsType ?? 9;
        if (goods is not (2 or 9)) throw new ErpException("Loại hàng hoá, dịch vụ: 2 (vận tải hàng không) hoặc 9 (khác).");
        var date = (i.SummaryDate ?? DateTime.Today).Date;
        if (date < from || date > DateTime.Today) throw new ErpException("Ngày lập bảng phải từ đầu kỳ dữ liệu đến hôm nay.");
        if (Clean(i.Place) is { Length: > 50 }) throw new ErpException("Địa danh tối đa 50 ký tự.");
        // Khoá theo đơn vị để đánh số bảng / lần bổ sung không trùng.
        await conn.ExecuteAsync("select pg_advisory_xact_lock(177000, @companyId)", new { companyId }, tx);
        var rows = Pick(await CandidatesAsync(conn, tx, companyId, from, to, null), currency, i.EinvoiceId, out var listId);
        var prior = (await conn.QueryAsync<(bool First, int? Supp)>("""
            select first_time, supplement_no from einvoice_summaries
            where company_id = @companyId and period_type = @type and period_year = @y and period_no = @no and currency = @currency and status <> 'rejected'
            """, new { companyId, type, y = i.PeriodYear, no = i.PeriodNo, currency }, tx)).ToList();
        var first = prior.Count == 0;
        int? supp = first ? null : prior.Max(p => p.Supp ?? 0) + 1;
        var seq = await conn.ExecuteScalarAsync<int>("""
            select coalesce(max(seq_no), 0) + 1 from einvoice_summaries where company_id = @companyId and period_type = @type and period_year = @y and period_no = @no
            """, new { companyId, type, y = i.PeriodYear, no = i.PeriodNo }, tx);
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into einvoice_summaries(company_id, period_type, period_year, period_no, first_time, supplement_no, seq_no, currency, goods_type, summary_date,
                place, error_list_id, note, created_by)
            values (@companyId, @type, @y, @no, @first, @supp, @seq, @currency, @goods, @date, @place, @listId, @note, @userId) returning id
            """, new { companyId, type, y = i.PeriodYear, no = i.PeriodNo, first, supp, seq, currency, goods = (short)goods, date, place = Clean(i.Place), listId,
                note = Clean(i.Note), userId }, tx);
        await InsertRowsAsync(conn, tx, id, rows);
        return id;
    }

    /// <summary>Lập lại dòng của bảng nháp theo hoá đơn hiện có (cùng kỳ, loại tiền; bảng theo bảng kê giữ hoá đơn đó).</summary>
    private static async Task RebuildAsync(IDbConnection conn, IDbTransaction tx, int companyId, Head h, List<RowRec> old)
    {
        var (from, to) = SummaryRules.Range(h.PeriodType, h.PeriodYear, h.PeriodNo);
        await conn.ExecuteAsync("select pg_advisory_xact_lock(177000, @companyId)", new { companyId }, tx);
        var cands = await CandidatesAsync(conn, tx, companyId, from, to, h.Id);
        var listInvoice = h.ErrorListId is null ? null : old.FirstOrDefault()?.EinvoiceId;
        var rows = Pick(cands, h.Currency, listInvoice, out _);
        await InsertRowsAsync(conn, tx, h.Id, rows);
        await conn.ExecuteAsync("update einvoice_summaries set updated_at = now() where id = @id", new { id = h.Id }, tx);
    }

    internal static byte[] FormXlsx(SummaryDoc d)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("01-TH-HDDT");
        const int cols = 20;
        void Line(int row, string text, bool bold = false, bool center = true, bool italic = false)
        {
            var r = ws.Range(row, 1, row, cols).Merge();
            r.Value = text;
            r.Style.Font.Bold = bold;
            r.Style.Font.Italic = italic;
            r.Style.Alignment.WrapText = true;
            r.Style.Alignment.Horizontal = center ? XLAlignmentHorizontalValues.Center : XLAlignmentHorizontalValues.Left;
        }
        ws.Range(1, 15, 1, cols).Merge().Value = "Mẫu số: " + SummaryRules.FormCode;
        ws.Range(2, 15, 2, cols).Merge().Value = "(Kèm theo Thông tư số 91/2026/TT-BTC ngày 30 tháng 6 năm 2026 của Bộ trưởng Bộ Tài chính)";
        ws.Range(1, 15, 2, cols).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Range(2, 15, 2, cols).Style.Font.Italic = true;
        ws.Range(2, 15, 2, cols).Style.Alignment.WrapText = true;
        ws.Row(2).Height = 30;
        Line(4, SummaryRules.FormName.ToUpper(CultureInfo.GetCultureInfo("vi-VN")), bold: true);
        var period = d.PeriodType == "T" ? $"Tháng {d.PeriodNo:00} năm {d.Year}" : $"Quý {d.PeriodNo} năm {d.Year}";
        Line(5, "[01] Kỳ dữ liệu: " + period);
        Line(6, $"[02] Lần đầu [{(d.First ? "x" : " ")}]       [03] Sửa đổi, bổ sung lần thứ [{(d.First ? " " : d.SupplementNo?.ToString(CultureInfo.InvariantCulture))}]");
        Line(7, "[04] Tên người nộp thuế: " + d.CompanyName, center: false);
        Line(8, "[05] Mã số thuế: " + (d.TaxCode ?? ""), center: false);
        Line(9, $"Số: {d.SeqNo}        Đồng tiền: {d.Currency}" + (d.ListNo is null ? "" : $"        Bảng kê 01/BK-ĐCTT số {d.ListNo} ngày {d.ListDate:dd'/'MM'/'yyyy}"),
            center: false);
        string[] heads = ["STT", "Ký hiệu mẫu số hóa đơn, ký hiệu hóa đơn", "Số hóa đơn", "Ngày tháng năm lập hóa đơn", "Tên người mua",
            "Mã số thuế người mua/mã khách hàng", "Mặt hàng", "Số lượng", "Tổng giá trị hàng hoá, dịch vụ bán ra chưa có thuế GTGT", "Thuế suất thuế GTGT",
            "Tổng tiền phí, lệ phí (nếu có)", "Tổng tiền giảm trừ (nếu có)", "Tổng số thuế GTGT", "Tổng tiền thanh toán", "Tỷ giá", "Trạng thái",
            "Kỳ điều chỉnh dữ liệu", "Thông tin hóa đơn liên quan (nếu có)", "Địa chỉ người mua (nếu có)", "Ghi chú"];
        const int hr = 11;
        for (var c = 0; c < cols; c++)
        {
            ws.Cell(hr, c + 1).Value = heads[c];
            ws.Cell(hr + 1, c + 1).Value = $"({c + 1})";
        }
        var head = ws.Range(hr, 1, hr + 1, cols);
        head.Style.Font.Bold = true;
        head.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        head.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        head.Style.Alignment.WrapText = true;
        var money = d.Currency == "VND" ? "#,##0" : "#,##0.00";
        var r = hr + 2;
        foreach (var x in d.Rows)
        {
            ws.Cell(r, 1).Value = x.No;
            ws.Cell(r, 2).Value = x.TemplateCode + x.Serial;
            ws.Cell(r, 3).Value = x.InvoiceNo.ToString("00000000", CultureInfo.InvariantCulture);
            ws.Cell(r, 4).Value = x.IssueDate.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
            ws.Cell(r, 5).Value = x.BuyerName ?? "";
            ws.Cell(r, 6).Value = x.BuyerTaxCode ?? x.CustomerCode ?? "";
            ws.Cell(r, 7).Value = x.ItemName;
            if (x.Quantity is decimal q) ws.Cell(r, 8).Value = q;
            ws.Cell(r, 9).Value = x.Net;
            ws.Cell(r, 10).Value = x.VatRate ?? "";
            ws.Cell(r, 13).Value = x.Vat;
            ws.Cell(r, 14).Value = x.Total;
            if (x.ExchangeRate is decimal rate) ws.Cell(r, 15).Value = rate;
            ws.Cell(r, 16).Value = SummaryRules.StatusLabels[x.Status];
            ws.Cell(r, 18).Value = SummaryRules.RelatedText(d, x);
            ws.Cell(r, 19).Value = x.BuyerAddress ?? "";
            ws.Cell(r, 20).Value = x.Note ?? "";
            foreach (var c in new[] { 2, 3, 6 }) ws.Cell(r, c).Style.NumberFormat.Format = "@";
            foreach (var c in new[] { 9, 13, 14 }) ws.Cell(r, c).Style.NumberFormat.Format = money;
            r++;
        }
        var table = ws.Range(hr, 1, Math.Max(r - 1, hr + 1), cols);
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        ws.Range(hr + 2, 1, Math.Max(r - 1, hr + 2), cols).Style.Alignment.WrapText = true;
        r++;
        Line(r++, "Tôi cam đoan tài liệu khai trên là đúng và chịu trách nhiệm trước pháp luật về những tài liệu đã khai.", center: false);
        r++;
        ws.Range(r, 11, r, cols).Merge().Value = $"{d.Place ?? "……"}, ngày {d.Date:dd} tháng {d.Date:MM} năm {d.Date:yyyy}";
        ws.Range(r + 1, 11, r + 1, cols).Merge().Value = "NGƯỜI NỘP THUẾ hoặc ĐẠI DIỆN HỢP PHÁP CỦA NGƯỜI NỘP THUẾ";
        ws.Range(r + 2, 11, r + 2, cols).Merge().Value = "(Chữ ký số, chữ ký điện tử của người nộp thuế)";
        var sig = ws.Range(r, 11, r + 2, cols);
        sig.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Range(r + 1, 11, r + 1, cols).Style.Font.Bold = true;
        ws.Range(r + 2, 11, r + 2, cols).Style.Font.Italic = true;
        r += 4;
        Line(r++, "Ghi chú:", center: false, italic: true);
        Line(r++, "- Trường hợp hóa đơn không nhất thiết có đầy đủ các nội dung quy định tại khoản 3 Điều 10 và điểm 9 Phụ lục ban hành kèm theo Nghị định số 254/2026/NĐ-CP "
                  + "của Chính phủ thì bỏ trống các chỉ tiêu không có trên hóa đơn.", center: false, italic: true);
        Line(r++, "- Chỉ tiêu (6): mã số thuế người mua là tổ chức kinh doanh, cá nhân kinh doanh; cá nhân tiêu dùng cuối cùng không cung cấp thông tin thì để trống; "
                  + "mã khách hàng đối với trường hợp bán điện, nước cho khách hàng không có mã số thuế.", center: false, italic: true);
        double[] widths = [6, 12, 11, 12, 26, 16, 28, 9, 16, 9, 11, 11, 14, 16, 9, 12, 11, 26, 26, 16];
        for (var c = 0; c < cols; c++) ws.Column(c + 1).Width = widths[c];
        ws.Row(hr).Height = 58;
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.FitToPages(1, 0);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static string FileName(Head h, string ext)
        => $"01_TH_HDDT_{h.PeriodType}{h.PeriodNo:00}{h.PeriodYear}_{h.SeqNo}.{ext}";

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoice/summaries").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int? year) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var heads = (await conn.QueryAsync<Head>(HeadSql + """

                 where m.company_id = @companyId and (@year::int is null or m.period_year = @year)
                 order by m.period_year desc, m.period_no desc, m.period_type, m.seq_no desc
                 """, new { companyId, year })).ToList();
            var rows = (await RowsAsync(conn, null, heads.Select(h => h.Id).ToArray())).ToLookup(r => r.SummaryId);
            return Results.Ok(heads.Select(h => View(h, rows[h.Id].ToList(), s)));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, r) = await LoadAsync(conn, null, ctx.CompanyId(), id);
            return Results.Ok(View(h, r, await SystemExtraEndpoints.SettingsAsync(conn, ctx.CompanyId())));
        }).RequirePerm(Perm.VoucherView);

        // Điền sẵn hộp lập bảng: kỳ theo kỳ khai GTGT, kỳ gần nhất đã qua, ký hiệu chuyển theo bảng tổng hợp, phương thức trên tờ khai 01/ĐKTĐ đã được chấp nhận.
        g.MapGet("/defaults", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var type = s.VatPeriod == "Q" ? "Q" : "T";
            var prev = DateTime.Today.AddMonths(type == "T" ? -1 : -3);
            var series = (await conn.QueryAsync<string>("""
                select template_code || serial from einvoice_series where company_id = @companyId and summary_transfer order by serial desc
                """, new { companyId })).ToList();
            var reg = await conn.QueryFirstOrDefaultAsync<(string[]? Modes, string? Place)>("""
                select data_modes, place from einvoice_registrations where company_id = @companyId and status = 'accepted' and delegation_role is null order by id desc limit 1
                """, new { companyId });
            var place = await conn.ExecuteScalarAsync<string?>("""
                select place from einvoice_summaries where company_id = @companyId and place is not null order by id desc limit 1
                """, new { companyId }) ?? reg.Place;
            return Results.Ok(new
            {
                period_type = type, period_year = prev.Year, period_no = type == "T" ? prev.Month : (prev.Month - 1) / 3 + 1, place, series,
                registered = reg.Modes?.Contains("summary") == true, has_registration = reg.Modes is not null,
            });
        }).RequirePerm(Perm.VoucherView);

        // Hoá đơn chưa tổng hợp của kỳ (gồm hoá đơn theo bảng kê — lập bảng riêng từng hoá đơn).
        g.MapGet("/pending", async (HttpContext ctx, Db db, string periodType, int periodYear, int periodNo) =>
        {
            var type = periodType.Trim().ToUpperInvariant();
            CheckPeriod(type, periodYear, periodNo);
            var (from, to) = SummaryRules.Range(type, periodYear, periodNo);
            await using var conn = await db.OpenAsync();
            var cands = await CandidatesAsync(conn, null, ctx.CompanyId(), from, to, null);
            return Results.Ok(cands.Select(c => new
            {
                id = c.Id, template_code = c.TemplateCode, serial = c.Serial, invoice_no = c.InvoiceNo, issue_date = c.IssueDate, kind = c.Kind, status = c.Status,
                voucher_no = c.VoucherNo, total = c.Total, currency = SummaryRules.CurrencyOf(c.Xml), list_no = c.ListNo,
                related = c.RelSerial is null ? null : $"{c.RelTemplate}{c.RelSerial} số {c.RelNo:00000000}",
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/xml", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, r) = await LoadAsync(conn, null, ctx.CompanyId(), id);
            var xml = EInvoiceRules.ToText(SummaryRules.BuildXml(Doc(h, r)));
            return Results.File(Encoding.UTF8.GetBytes(xml), "application/xml", FileName(h, "xml"));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/xlsx", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, r) = await LoadAsync(conn, null, ctx.CompanyId(), id);
            return Results.File(FormXlsx(Doc(h, r)), Excel.ContentType, FileName(h, "xlsx"));
        }).RequirePerm(Perm.VoucherView).DataExport(ExportKind.Form);

        g.MapPost("", async (HttpContext ctx, Db db, SummaryInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var id = await CreateAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), i);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "create", "einvoice_summaries", id);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, SummaryHeadInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (h, _) = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Status != "draft") throw new ErpException("Bảng tổng hợp đã gửi — không sửa (mở lại về nháp nếu ghi nhận nhầm).", 409);
            var goods = i.GoodsType ?? h.GoodsType;
            if (goods is not (2 or 9)) throw new ErpException("Loại hàng hoá, dịch vụ: 2 (vận tải hàng không) hoặc 9 (khác).");
            var date = (i.SummaryDate ?? h.SummaryDate).Date;
            if (date < SummaryRules.Range(h.PeriodType, h.PeriodYear, h.PeriodNo).From || date > DateTime.Today)
                throw new ErpException("Ngày lập bảng phải từ đầu kỳ dữ liệu đến hôm nay.");
            if (Clean(i.Place) is { Length: > 50 }) throw new ErpException("Địa danh tối đa 50 ký tự.");
            await conn.ExecuteAsync("""
                update einvoice_summaries set goods_type = @goods, summary_date = @date, place = @place, note = @note, updated_at = now() where id = @id
                """, new { id, goods = (short)goods, date, place = Clean(i.Place), note = Clean(i.Note) }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "einvoice_summaries", id);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/rebuild", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (h, r) = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Status != "draft") throw new ErpException("Chỉ lập lại bảng tổng hợp nháp.", 409);
            await RebuildAsync(conn, tx, companyId, h, r);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "rebuild", "einvoice_summaries", id);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (h.Status != "draft") throw new ErpException("Chỉ xoá bảng tổng hợp nháp.", 409);
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from einvoice_summaries where company_id = @companyId and period_type = @PeriodType and period_year = @PeriodYear
                                  and period_no = @PeriodNo and currency = @Currency and status <> 'rejected' and id > @Id)
                    """, new { companyId, h.PeriodType, h.PeriodYear, h.PeriodNo, h.Currency, h.Id }))
                throw new ErpException("Kỳ này đã có bảng lập sau — xoá bảng lập sau trước (giữ đúng lần đầu / lần bổ sung).", 409);
            await conn.ExecuteAsync("delete from einvoice_summaries where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "einvoice_summaries", id);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/submit", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (h, r) = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Status != "draft") throw new ErpException("Bảng tổng hợp đã gửi.", 409);
            var errs = SummaryRules.Validate(Doc(h, r));
            if (errs.Count > 0) throw new ErpException("Bảng tổng hợp chưa đủ thông tin: " + string.Join(" ", errs));
            // Bảng bổ sung chỉ gửi sau khi bảng trước của kỳ đã gửi.
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from einvoice_summaries where company_id = @companyId and period_type = @PeriodType and period_year = @PeriodYear
                                  and period_no = @PeriodNo and currency = @Currency and status = 'draft' and id < @Id)
                    """, new { companyId, h.PeriodType, h.PeriodYear, h.PeriodNo, h.Currency, h.Id }, tx))
                throw new ErpException("Kỳ này còn bảng lập trước chưa gửi — gửi theo thứ tự.", 409);
            var date = (s.Date ?? DateTime.Today).Date;
            if (date < h.SummaryDate.Date || date > DateTime.Today) throw new ErpException("Ngày gửi phải từ ngày lập bảng đến hôm nay.");
            await conn.ExecuteAsync("update einvoice_summaries set status = 'sent', sent_date = @date, transaction_no = @no, updated_at = now() where id = @id",
                new { id, date, no = Clean(s.Reference) }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "submit", "einvoice_summaries", id, s.Reference);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/accept", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (h.Status != "sent") throw new ErpException("Chỉ ghi nhận kết quả cho bảng tổng hợp đã gửi.", 409);
            var date = (s.Date ?? DateTime.Today).Date;
            if (date < h.SentDate!.Value.Date || date > DateTime.Today) throw new ErpException("Ngày tiếp nhận phải từ ngày gửi đến hôm nay.");
            await conn.ExecuteAsync("update einvoice_summaries set status = 'accepted', result_date = @date, result_no = @no, updated_at = now() where id = @id",
                new { id, date, no = Clean(s.Reference) });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "accept", "einvoice_summaries", id, s.Reference);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/reject", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (h.Status != "sent") throw new ErpException("Chỉ ghi nhận kết quả cho bảng tổng hợp đã gửi.", 409);
            if (string.IsNullOrWhiteSpace(s.Reason) || s.Reason.Trim().Length < 5) throw new ErpException("Nhập lý do cơ quan thuế không tiếp nhận (tối thiểu 5 ký tự).");
            var date = (s.Date ?? DateTime.Today).Date;
            if (date < h.SentDate!.Value.Date || date > DateTime.Today) throw new ErpException("Ngày kết quả phải từ ngày gửi đến hôm nay.");
            await conn.ExecuteAsync("""
                update einvoice_summaries set status = 'rejected', result_date = @date, reject_reason = @reason, updated_at = now() where id = @id
                """, new { id, date, reason = s.Reason.Trim() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "reject", "einvoice_summaries", id, s.Reason);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (h, _) = await LoadAsync(conn, tx, companyId, id, true);
            // Bảng không được tiếp nhận: hoá đơn của bảng đã có thể nằm ở bảng lập sau — không cho hai bảng hiệu lực cùng một hoá đơn.
            if (h.Status == "rejected" && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from einvoice_summary_rows a join einvoice_summary_rows b on b.einvoice_id = a.einvoice_id and b.summary_id <> a.summary_id
                                  join einvoice_summaries m on m.id = b.summary_id
                                  where a.summary_id = @id and m.status <> 'rejected')
                    """, new { id }, tx))
                throw new ErpException("Hoá đơn của bảng này đã nằm trên bảng tổng hợp lập sau — không mở lại được.", 409);
            if (h.Status == "sent" && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from einvoice_summaries where company_id = @companyId and period_type = @PeriodType and period_year = @PeriodYear
                                  and period_no = @PeriodNo and currency = @Currency and status in ('sent', 'accepted') and id > @Id)
                    """, new { companyId, h.PeriodType, h.PeriodYear, h.PeriodNo, h.Currency, h.Id }, tx))
                throw new ErpException("Kỳ này đã gửi bảng lập sau — không đưa bảng này về nháp.", 409);
            var sql = h.Status switch
            {
                "sent" => "update einvoice_summaries set status = 'draft', sent_date = null, transaction_no = null, updated_at = now() where id = @id",
                "accepted" or "rejected" => "update einvoice_summaries set status = 'sent', result_date = null, result_no = null, reject_reason = null, updated_at = now() where id = @id",
                _ => throw new ErpException("Bảng tổng hợp đang là nháp.", 409),
            };
            await conn.ExecuteAsync(sql, new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "reopen", "einvoice_summaries", id, h.Status);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);
    }
}
