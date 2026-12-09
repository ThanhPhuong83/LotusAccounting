using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Thuế khác: bảng kê + tờ khai thuế tiêu thụ đặc biệt (mẫu 01/TTĐB, bản nháp) từ hoá đơn bán / hàng bán bị trả lại đã ghi sổ; thuế xuất khẩu theo hoá đơn;
/// TTĐB khâu nhập khẩu trong kỳ để đối chiếu (số được khấu trừ của nguyên liệu nhập khẩu tự xác định theo chứng từ nộp thuế).
/// </summary>
public static class TaxOtherEndpoints
{
    private sealed record ExciseLine(long VoucherId, string VoucherType, string VoucherNo, DateTime PostingDate, string? InvoiceSeries, string? InvoiceNo,
        string? PartnerName, string ItemCode, string ItemName, string Unit, decimal? Rate, decimal? ExportRate, decimal Quantity, decimal Sales,
        decimal Excise, decimal Export);

    public static void Map(RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        t.MapGet("/excise", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            // Hàng bán bị trả lại ghi âm (giảm số phải nộp của kỳ).
            var lines = (await conn.QueryAsync<ExciseLine>("""
                select v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.posting_date::timestamp as "PostingDate",
                       v.invoice_series as "InvoiceSeries", v.invoice_no as "InvoiceNo", coalesce(v.partner_name, p.name) as "PartnerName",
                       i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", l.excise_rate as "Rate", l.export_rate as "ExportRate",
                       l.quantity * s.sign as "Quantity", l.net_vnd * s.sign as "Sales", l.excise_tax * s.sign as "Excise", l.export_tax * s.sign as "Export"
                from trade_lines l
                join vouchers v on v.id = l.voucher_id
                join items i on i.id = l.item_id
                left join partners p on p.id = v.partner_id
                cross join lateral (select case when v.voucher_type = 'TL' then -1 else 1 end as sign) s
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('HD', 'TL')
                  and v.posting_date between @from::date and @to::date
                  and (l.excise_tax <> 0 or l.export_tax <> 0 or coalesce(l.excise_rate, 0) > 0 or coalesce(l.export_rate, 0) > 0)
                order by v.posting_date, v.voucher_no, l.line_no
                """, new { companyId, from = from.Date, to = to.Date })).ToList();

            // Tờ khai: theo mặt hàng × thuế suất; giá tính thuế = doanh số chưa GTGT − TTĐB.
            var items = lines.Where(l => l.Excise != 0 || (l.Rate ?? 0) > 0)
                .GroupBy(l => (l.ItemCode, l.ItemName, l.Unit, l.Rate))
                .OrderBy(g => g.Key.ItemCode).ThenBy(g => g.Key.Rate)
                .Select(g => new
                {
                    item_code = g.Key.ItemCode, item_name = g.Key.ItemName, unit = g.Key.Unit, rate = g.Key.Rate,
                    quantity = g.Sum(x => x.Quantity), sales = g.Sum(x => x.Sales), taxable = g.Sum(x => x.Sales - x.Excise), excise = g.Sum(x => x.Excise),
                }).ToList();

            // Sổ cái: TTĐB đầu ra (Có 3332 ở HD / TL) phải khớp bảng kê; TTĐB khâu nhập khẩu (MH) để tham khảo.
            var gl = await conn.QuerySingleAsync<(decimal Sales, decimal Import, decimal Export)>("""
                select coalesce(sum(credit - debit) filter (where account like '3332%' and voucher_type in ('HD', 'TL')), 0),
                       coalesce(sum(credit - debit) filter (where account like '3332%' and voucher_type = 'MH'), 0),
                       coalesce(sum(credit - debit) filter (where account like '3333%' and voucher_type in ('HD', 'TL')), 0)
                from ledger_entries where company_id = @companyId and posting_date between @from::date and @to::date
                """, new { companyId, from = from.Date, to = to.Date });
            var totalExcise = lines.Sum(l => l.Excise);
            var totalExport = lines.Sum(l => l.Export);
            var warnings = new List<string>();
            if (gl.Sales != totalExcise)
                warnings.Add($"TTĐB trên sổ cái (Có 3332 ở hoá đơn bán / hàng trả lại) {FinancialReports.Fmt(gl.Sales)} khác bảng kê {FinancialReports.Fmt(totalExcise)}.");
            if (gl.Export != totalExport)
                warnings.Add($"Thuế xuất khẩu trên sổ cái {FinancialReports.Fmt(gl.Export)} khác bảng kê {FinancialReports.Fmt(totalExport)}.");
            return Results.Ok(new
            {
                items,
                invoices = lines.Select(l => new
                {
                    voucher_id = l.VoucherId, voucher_type = l.VoucherType, voucher_no = l.VoucherNo, posting_date = l.PostingDate, invoice_series = l.InvoiceSeries,
                    invoice_no = l.InvoiceNo, partner_name = l.PartnerName, item_code = l.ItemCode, item_name = l.ItemName, unit = l.Unit, rate = l.Rate,
                    quantity = l.Quantity, sales = l.Sales, taxable = l.Sales - l.Excise, excise = l.Excise, export_rate = l.ExportRate, export = l.Export,
                }),
                total_sales = items.Sum(i => i.sales), total_taxable = items.Sum(i => i.taxable), total_excise = totalExcise, total_export = totalExport,
                import_excise = gl.Import, warnings,
                note = "Bản nháp tờ khai 01/TTĐB để đối chiếu: giá tính thuế = giá bán chưa GTGT / (1 + thuế suất). Số TTĐB đã nộp của nguyên liệu mua vào / "
                       + "nhập khẩu được khấu trừ (nếu có) xác định theo chứng từ nộp thuế. Thuế xuất khẩu khai trên tờ khai hải quan.",
            });
        });
    }
}
