using System.Globalization;
using ClosedXML.Excel;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record RebateListHead(string CompanyName, string? CompanyTax, string? CompanyAddress, string PartnerName, string? PartnerTax,
    string? PartnerAddress, string AgreementCode, string AgreementName, DateTime PeriodFrom, DateTime PeriodTo, DateTime SettleDate, string? AdjustInvoices);

public sealed record RebateListRow(string? TemplateCode, string? Serial, int? InvoiceNo, DateTime? InvoiceDate, string VoucherNo, string ItemName,
    decimal Rebate, decimal? VatRate, decimal Vat);

/// <summary>
/// Bảng kê kèm hoá đơn điều chỉnh do chiết khấu thương mại theo số lượng / doanh số (điểm b khoản 5 Điều 10 Thông tư 91/2026/TT-BTC):
/// "bảng kê các số hoá đơn cần điều chỉnh, số tiền, tiền thuế điều chỉnh. Bảng kê được lưu tại đơn vị và xuất trình khi cơ quan thuế hoặc cơ quan nhà nước
/// có thẩm quyền yêu cầu". Thông tư không ban hành mẫu — bố cục dưới đây chỉ gồm đúng các nội dung đó, mỗi dòng một dòng hàng của hoá đơn được chiết khấu.
/// Chỉ cho quyết toán bên bán cách "hoá đơn điều chỉnh kèm bảng kê" (cách trừ trên hoá đơn kỳ sau thể hiện ngay trên hoá đơn đó).
/// </summary>
public static class RebateListExport
{
    public const string Title = "BẢNG KÊ CÁC HOÁ ĐƠN ĐIỀU CHỈNH DO CHIẾT KHẤU THƯƠNG MẠI";
    private static readonly string[] Cols = ["STT", "Ký hiệu mẫu số hoá đơn", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "Chứng từ", "Tên hàng hoá, dịch vụ",
        "Số tiền chiết khấu điều chỉnh giảm (chưa thuế)", "Thuế suất", "Tiền thuế GTGT điều chỉnh giảm", "Tổng tiền điều chỉnh giảm"];

    public static byte[] Xlsx(RebateListHead h, IReadOnlyList<RebateListRow> rows)
    {
        var n = Cols.Length;
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Bang ke CKTM");
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 11;
        void Line(int r, string text, bool bold = false, bool center = true, bool italic = false)
        {
            var rg = ws.Range(r, 1, r, n).Merge();
            rg.Value = text;
            rg.Style.Font.Bold = bold;
            rg.Style.Font.Italic = italic;
            rg.Style.Alignment.Horizontal = center ? XLAlignmentHorizontalValues.Center : XLAlignmentHorizontalValues.Left;
            rg.Style.Alignment.WrapText = true;
        }
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        Line(1, Title, bold: true);
        Line(2, h.AdjustInvoices is null ? "(Kèm theo hoá đơn điều chỉnh: chưa phát hành)" : $"(Kèm theo hoá đơn điều chỉnh {h.AdjustInvoices})", italic: true);
        Line(3, $"Thoả thuận chiết khấu {h.AgreementCode} — {h.AgreementName}; kỳ {h.PeriodFrom:dd'/'MM'/'yyyy} – {h.PeriodTo:dd'/'MM'/'yyyy}; ngày quyết toán {h.SettleDate:dd'/'MM'/'yyyy}", italic: true);
        Line(5, "Người bán: " + h.CompanyName, center: false);
        Line(6, "Mã số thuế: " + (h.CompanyTax ?? ""), center: false);
        Line(7, "Địa chỉ: " + (h.CompanyAddress ?? ""), center: false);
        Line(8, "Người mua: " + h.PartnerName, center: false);
        Line(9, "Mã số thuế: " + (h.PartnerTax ?? ""), center: false);
        Line(10, "Địa chỉ: " + (h.PartnerAddress ?? ""), center: false);
        const int hr = 12;
        for (var c = 0; c < n; c++)
        {
            ws.Cell(hr, c + 1).Value = Cols[c];
            ws.Cell(hr + 1, c + 1).Value = $"({c + 1})";
        }
        var head = ws.Range(hr, 1, hr + 1, n);
        head.Style.Font.Bold = true;
        head.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        head.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        head.Style.Alignment.WrapText = true;
        var r = hr + 2;
        var no = 0;
        foreach (var x in rows)
        {
            ws.Cell(r, 1).Value = ++no;
            ws.Cell(r, 2).Value = x.TemplateCode ?? "";
            ws.Cell(r, 3).Value = x.Serial ?? "";
            ws.Cell(r, 4).Value = x.InvoiceNo is int i ? i.ToString("00000000", CultureInfo.InvariantCulture) : "";
            ws.Cell(r, 5).Value = x.InvoiceDate?.ToString("dd'/'MM'/'yyyy") ?? "";
            ws.Cell(r, 6).Value = x.VoucherNo;
            ws.Cell(r, 7).Value = x.ItemName;
            ws.Cell(r, 8).Value = x.Rebate;
            ws.Cell(r, 9).Value = EInvoiceRules.RateLabel(x.VatRate);
            ws.Cell(r, 10).Value = x.Vat;
            ws.Cell(r, 11).Value = x.Rebate + x.Vat;
            r++;
        }
        ws.Range(r, 1, r, 7).Merge().Value = "Cộng";
        ws.Cell(r, 8).Value = rows.Sum(x => x.Rebate);
        ws.Cell(r, 10).Value = rows.Sum(x => x.Vat);
        ws.Cell(r, 11).Value = rows.Sum(x => x.Rebate + x.Vat);
        ws.Range(r, 1, r, n).Style.Font.Bold = true;
        var table = ws.Range(hr, 1, r, n);
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        ws.Range(hr + 2, 8, r, 11).Style.NumberFormat.Format = "#,##0";
        r += 2;
        Line(r, "Căn cứ điểm b khoản 5 Điều 10 Thông tư 91/2026/TT-BTC: bảng kê được lưu tại đơn vị và xuất trình khi cơ quan thuế hoặc cơ quan nhà nước có thẩm quyền yêu cầu.",
            italic: true, center: false);
        r += 2;
        ws.Range(r, 1, r, 6).Merge().Value = "NGƯỜI LẬP";
        ws.Range(r, 7, r, n).Merge().Value = $"Ngày {h.SettleDate.ToString("dd", vi)} tháng {h.SettleDate.ToString("MM", vi)} năm {h.SettleDate.ToString("yyyy", vi)}\nĐẠI DIỆN NGƯỜI BÁN";
        ws.Range(r, 1, r, n).Style.Font.Bold = true;
        ws.Range(r, 1, r, n).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Range(r, 1, r, n).Style.Alignment.WrapText = true;
        ws.Row(r).Height = 32;
        ws.Column(1).Width = 6;
        for (var c = 2; c <= 6; c++) ws.Column(c).Width = 12;
        ws.Column(7).Width = 32;
        for (var c = 8; c <= n; c++) ws.Column(c).Width = 16;
        ws.Row(hr).Height = 48;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private sealed record HeadRow(string Side, string Method, string CompanyName, string? CompanyTax, string? CompanyAddress, string PartnerName,
        string? PartnerTax, string? PartnerAddress, string Code, string Name, DateTime PeriodFrom, DateTime PeriodTo, DateTime SettleDate, string? AdjustInvoices);

    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/settlements/{sid:int}/list.xlsx", async (HttpContext ctx, Db db, int sid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var h = await conn.QuerySingleOrDefaultAsync<HeadRow>("""
                select a.side as "Side", s.method as "Method", c.name as "CompanyName", c.tax_code as "CompanyTax", c.address as "CompanyAddress",
                       p.name as "PartnerName", p.tax_code as "PartnerTax", p.address as "PartnerAddress", a.code as "Code", a.name as "Name",
                       s.period_from::timestamp as "PeriodFrom", s.period_to::timestamp as "PeriodTo", s.settle_date::timestamp as "SettleDate",
                       (select string_agg(e.template_code || e.serial || ' số ' || lpad(e.invoice_no::text, 8, '0') || ' ngày ' || to_char(e.issue_date, 'DD/MM/YYYY'),
                               '; ' order by e.issue_date, e.invoice_no)
                        from einvoices e join vouchers v on v.id = e.voucher_id
                        where v.rebate_settlement_id = s.id and e.status in ('sent', 'issued', 'accepted') and e.invoice_no is not null) as "AdjustInvoices"
                from rebate_settlements s join rebate_agreements a on a.id = s.agreement_id join partners p on p.id = a.partner_id
                join companies c on c.id = s.company_id
                where s.id = @sid and s.company_id = @companyId
                """, new { sid, companyId }) ?? throw new ErpException("Không tìm thấy lần quyết toán.", 404);
            if (h.Side != "sale" || h.Method != "adjust")
                throw new ErpException("Bảng kê hoá đơn điều chỉnh chỉ lập cho quyết toán bên bán theo cách \"hoá đơn điều chỉnh kèm bảng kê\" "
                                       + "(trừ trên hoá đơn kỳ sau: khoản chiết khấu thể hiện ngay trên hoá đơn đó).", 409);
            // Số hoá đơn của dòng: hoá đơn điện tử còn hiệu lực (gốc / thay thế) của chứng từ bán; chưa có thì số hoá đơn ghi trên chứng từ.
            var rows = (await conn.QueryAsync<RebateListRow>("""
                select e.template_code as "TemplateCode", coalesce(e.serial, v.invoice_series) as "Serial",
                       coalesce(e.invoice_no, case when v.invoice_no ~ '^[0-9]{1,9}$' then v.invoice_no::int end) as "InvoiceNo",
                       coalesce(e.issue_date, v.invoice_date)::timestamp as "InvoiceDate", v.voucher_no as "VoucherNo", i.name as "ItemName",
                       l.rebate_amount as "Rebate", l.vat_rate as "VatRate", l.vat_amount as "Vat"
                from rebate_settlement_lines l join vouchers v on v.id = l.voucher_id join items i on i.id = l.item_id
                left join lateral (select x.template_code, x.serial, x.invoice_no, x.issue_date from einvoices x
                                   where (x.voucher_id = v.id or x.id in (select einvoice_id from einvoice_vouchers where voucher_id = v.id))
                                     and x.status in ('sent', 'issued', 'accepted') and x.kind <> 'adjust' and x.invoice_no is not null
                                   order by x.id desc limit 1) e on true
                where l.settlement_id = @sid order by coalesce(e.issue_date, v.voucher_date), v.voucher_no, l.id
                """, new { sid })).ToList();
            if (rows.Count == 0) throw new ErpException("Lần quyết toán không có dòng chiết khấu.");
            var head = new RebateListHead(h.CompanyName, h.CompanyTax, h.CompanyAddress, h.PartnerName, h.PartnerTax, h.PartnerAddress, h.Code, h.Name,
                h.PeriodFrom, h.PeriodTo, h.SettleDate, h.AdjustInvoices);
            var safe = string.Concat(h.Code.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
            return Results.File(Xlsx(head, rows), Excel.ContentType, $"Bang_ke_CKTM_{safe}_{h.PeriodFrom:yyyyMMdd}.xlsx");
        }).RequirePerm(Perm.VoucherView).DataExport(ExportKind.Data);
    }
}
