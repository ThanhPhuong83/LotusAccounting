using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Bản in chứng từ dạng PDF dựng ở máy chủ: /vouchers/{id}/pdf (thu, chi, báo nợ / có, phiếu kế toán) và /trade-vouchers/{id}/pdf.</summary>
public static class PrintEndpoints
{
    private sealed record VHead(string VoucherType, string VoucherNo, DateTime VoucherDate, string? PartnerCode, string? PartnerName, string? PartnerAddress,
        string? ContactPerson, string? Description, string Currency, decimal ExchangeRate, decimal TotalAmount, decimal TotalAmountVnd,
        int? AttachmentsCount, string? Bank, string? CreatedBy, string? GoldUnit);
    private sealed record THead(string VoucherType, string VoucherNo, DateTime VoucherDate, string? PartnerName, string? PartnerTaxCode, string? PartnerAddress,
        string? ContactPerson, string? Description, string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate, decimal TotalGoods, decimal TotalDiscount,
        decimal TotalVat, decimal TotalAmountVnd, decimal TotalCost, string? CreatedBy);
    private sealed record TLine(string ItemCode, string ItemName, string? Unit, string? Description, decimal Quantity, decimal UnitPrice, decimal Amount,
        decimal UnitCost, decimal CostAmount, decimal DiscountAmount, decimal? VatRate, decimal VatAmount, string? FromWh, string? ToWh, string? Bin, string? ToBin);

    public static void Map(RouteGroupBuilder api)
    {
        var vg = api.MapGroup("/vouchers").RequireAuthorization().CompanyScope();
        // bilingual: mẫu song ngữ Việt – Anh; copies = 2: in 2 liên (mỗi liên một trang).
        vg.MapGet("/{id:long}/pdf", async (HttpContext ctx, Db db, long id, bool? bilingual, int? copies) =>
        {
            await using var conn = await db.OpenAsync();
            var doc = await VoucherDocAsync(conn, ctx.CompanyId(), id);
            return Results.File(VoucherPrint.Voucher(doc, bilingual == true, copies ?? 1), Pdf.ContentType, $"{doc.No}.pdf");
        }).RequirePerm(Perm.VoucherView);

        // In nhiều chứng từ thu / chi / báo nợ / báo có / phiếu kế toán: một tệp PDF, mỗi chứng từ một (hoặc vài) trang.
        vg.MapGet("/pdf-batch", async (HttpContext ctx, Db db, string type, DateTime from, DateTime to, string? status, string? ids, bool? bilingual, int? copies) =>
        {
            var companyId = ctx.CompanyId();
            // ids (tuỳ chọn, cách nhau dấu phẩy): chỉ in đúng các chứng từ vừa lập (VD trả tiền hàng loạt).
            var only = string.IsNullOrWhiteSpace(ids) ? null
                : ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).ToArray();
            var t = VoucherTypes.Get(type).Code;
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var found = (await conn.QueryAsync<long>("""
                select id from vouchers where company_id = @companyId and voucher_type = @t and voucher_date between @from::date and @to::date
                  and (@status::text is null or status = @status) and (@only::bigint[] is null or id = any(@only))
                order by voucher_date, voucher_no limit 501
                """, new { companyId, t, from = from.Date, to = to.Date, status, only })).ToList();
            if (found.Count == 0) throw new ErpException("Không có chứng từ nào trong khoảng đã chọn.", 404);
            if (found.Count > 500) throw new ErpException("Tối đa 500 chứng từ một lần in — thu hẹp khoảng ngày.");
            var files = new List<byte[]>();
            foreach (var id in found) files.Add(VoucherPrint.Voucher(await VoucherDocAsync(conn, companyId, id), bilingual == true, copies ?? 1));
            return Results.File(Pdf.Merge(files), Pdf.ContentType, $"{t}_{from:yyyyMMdd}_{to:yyyyMMdd}.pdf");
        }).RequirePerm(Perm.VoucherView).DataExport(ExportKind.Document);

        api.MapGroup("/trade-vouchers").RequireAuthorization().CompanyScope().MapGet("/{id:long}/pdf", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var h = await conn.QuerySingleOrDefaultAsync<THead>("""
                select v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                       coalesce(v.partner_name, p.name) as "PartnerName", p.tax_code as "PartnerTaxCode", coalesce(v.partner_address, p.address) as "PartnerAddress",
                       coalesce(v.contact_person, p.contact_person) as "ContactPerson", v.description as "Description", v.invoice_series as "InvoiceSeries",
                       v.invoice_no as "InvoiceNo", v.invoice_date::timestamp as "InvoiceDate", v.total_goods as "TotalGoods", v.total_discount as "TotalDiscount",
                       v.total_vat as "TotalVat", v.total_amount_vnd as "TotalAmountVnd", v.total_cost as "TotalCost", u.full_name as "CreatedBy"
                from vouchers v left join partners p on p.id = v.partner_id left join users u on u.id = v.created_by
                where v.id = @id and v.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
            var lines = (await conn.QueryAsync<TLine>("""
                -- Đơn vị quy đổi (140): in theo đơn vị đã nhập (số lượng, đơn giá, giá vốn đơn vị quy theo đơn vị đó).
                select i.code as "ItemCode", i.name as "ItemName", coalesce(t.uom, i.unit) as "Unit", t.description as "Description",
                       coalesce(t.uom_qty, t.quantity) as "Quantity", coalesce(t.uom_price, t.unit_price) as "UnitPrice", t.amount as "Amount",
                       case when t.uom_qty > 0 then round(t.cost_amount / t.uom_qty, 2) else t.unit_cost end as "UnitCost", t.cost_amount as "CostAmount",
                       t.discount_amount as "DiscountAmount", t.vat_rate as "VatRate", t.vat_amount as "VatAmount",
                       w.code as "FromWh", w2.code as "ToWh", b.code as "Bin", b2.code as "ToBin"
                from trade_lines t join items i on i.id = t.item_id left join warehouses w on w.id = t.warehouse_id left join warehouses w2 on w2.id = t.to_warehouse_id
                left join warehouse_bins b on b.id = t.bin_id left join warehouse_bins b2 on b2.id = t.to_bin_id
                where t.voucher_id = @id order by t.line_no
                """, new { id })).ToList();
            var acc = await conn.QuerySingleAsync<(string? D, string? C)>("""
                select string_agg(distinct debit_account, ', '), string_agg(distinct credit_account, ', ') from voucher_lines where voucher_id = @id
                """, new { id });
            var priced = VoucherPrint.TradeTitle(h.VoucherType).Priced;
            var doc = new TradePrintDoc(await Company(conn, companyId), h.VoucherType, h.VoucherNo, h.VoucherDate, h.PartnerName, h.PartnerTaxCode,
                h.PartnerAddress, h.ContactPerson, h.Description, h.InvoiceSeries, h.InvoiceNo, h.InvoiceDate, h.TotalGoods, h.TotalDiscount, h.TotalVat,
                h.TotalAmountVnd, h.TotalCost, acc.D, acc.C, h.CreatedBy,
                lines.Select(l => new TradePrintLine(l.ItemCode, l.ItemName, l.Unit, l.Description, l.Quantity, priced ? l.UnitPrice : l.UnitCost,
                    priced ? l.Amount : l.CostAmount, l.DiscountAmount, l.VatRate, l.VatAmount, l.FromWh, l.ToWh, l.Bin, l.ToBin)).ToList());
            return Results.File(VoucherPrint.Trade(doc), Pdf.ContentType, $"{h.VoucherNo}.pdf");
        }).RequirePerm(Perm.VoucherView);

        // Giấy bảo hành của hoá đơn bán / phiếu giao hàng: từng serial (hạn chụp lúc bán) + hàng không serial có thời hạn bảo hành.
        api.MapGroup("/trade-vouchers").RequireAuthorization().CompanyScope().MapGet("/{id:long}/warranty-pdf", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var h = await conn.QuerySingleOrDefaultAsync<(string Type, bool Delivery, string No, DateTime Date, int? PartnerId, string? Maker)>("""
                select v.voucher_type, v.is_delivery, v.voucher_no, v.posting_date::timestamp, v.partner_id, u.full_name
                from vouchers v left join users u on u.id = v.created_by where v.id = @id and v.company_id = @companyId
                """, new { id, companyId });
            if (h.No is null) throw new ErpException("Không tìm thấy chứng từ.", 404);
            if (!(h.Type == "HD" || (h.Type == "XK" && h.Delivery)))
                throw new ErpException("Giấy bảo hành in từ hoá đơn bán hàng hoặc phiếu giao hàng.");
            var lines = await WarrantyLinesAsync(conn, id);
            if (lines.Count == 0)
                throw new ErpException("Chứng từ không có hàng bảo hành (mặt hàng có thời hạn bảo hành, hàng theo dõi serial đã ghi serial).");
            var doc = await WarrantyDocAsync(conn, companyId, h.No, h.Type == "HD" ? "Hoá đơn bán hàng" : "Phiếu giao hàng", h.Date, h.PartnerId, h.Maker, lines);
            return Results.File(VoucherPrint.WarrantyCard(doc), Pdf.ContentType, $"Bao_hanh_{h.No}.pdf");
        }).RequirePerm(Perm.VoucherView);
    }

    /// <summary>
    /// Dòng giấy bảo hành của chứng từ bán: serial của dòng (hoá đơn lập từ phiếu giao: serial của dòng phiếu giao, ngày bán = ngày giao) có thời hạn chụp lúc bán;
    /// mặt hàng không theo dõi serial có thời hạn bảo hành — một dòng theo số lượng.
    /// </summary>
    internal static async Task<List<WarrantyCardLine>> WarrantyLinesAsync(System.Data.IDbConnection conn, long voucherId, long? serialId = null)
        => (await conn.QueryAsync<WarrantyCardLine>("""
            select x.item_code as "ItemCode", x.item_name as "ItemName", x.unit as "Unit", x.serial_no as "SerialNo", x.quantity as "Quantity",
                   x.months as "Months", x.sale_date as "SaleDate"
            from (
                select t.line_no, i.code as item_code, i.name as item_name, i.unit, s.serial_no, 1::numeric as quantity, m.warranty_months as months,
                       sv.posting_date::timestamp as sale_date
                from trade_lines t join items i on i.id = t.item_id
                join trade_line_serials m on m.trade_line_id = coalesce(t.delivery_line_id, t.id)
                join serials s on s.id = m.serial_id
                join trade_lines sl on sl.id = m.trade_line_id join vouchers sv on sv.id = sl.voucher_id
                where t.voucher_id = @voucherId and coalesce(m.warranty_months, 0) > 0 and (@serialId::bigint is null or s.id = @serialId)
                union all
                select t.line_no, i.code, i.name, i.unit, null, t.quantity, i.warranty_months, coalesce(dv.posting_date, v.posting_date)::timestamp
                from trade_lines t join items i on i.id = t.item_id join vouchers v on v.id = t.voucher_id
                left join trade_lines dl on dl.id = t.delivery_line_id left join vouchers dv on dv.id = dl.voucher_id
                where t.voucher_id = @voucherId and not i.track_serial and i.warranty_months > 0 and @serialId::bigint is null
            ) x
            order by x.line_no, x.serial_no
            """, new { voucherId, serialId })).ToList();

    internal static async Task<WarrantyCardDoc> WarrantyDocAsync(System.Data.IDbConnection conn, int companyId, string no, string label, DateTime date, int? partnerId,
        string? maker, List<WarrantyCardLine> lines)
    {
        var p = await conn.QuerySingleOrDefaultAsync<(string Name, string? Address, string? Phone)>(
            "select name, address, phone from partners where id = @partnerId", new { partnerId });
        return new WarrantyCardDoc(await Company(conn, companyId), no, label, date, p.Name, p.Address, p.Phone, lines, maker);
    }

    internal static async Task<VoucherPrintDoc> VoucherDocAsync(System.Data.IDbConnection conn, int companyId, long id)
    {
        var h = await conn.QuerySingleOrDefaultAsync<VHead>("""
            select v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate", p.code as "PartnerCode",
                   coalesce(v.partner_name, p.name) as "PartnerName", coalesce(v.partner_address, p.address) as "PartnerAddress",
                   v.contact_person as "ContactPerson", v.description as "Description", v.currency as "Currency", v.exchange_rate as "ExchangeRate",
                   v.total_amount as "TotalAmount", v.total_amount_vnd as "TotalAmountVnd", v.attachments_count as "AttachmentsCount",
                   case when b.id is not null then b.account_no || ' — ' || b.bank_name end as "Bank", u.full_name as "CreatedBy",
                   case when cur.kind = 'gold' then cur.unit end as "GoldUnit"
            from vouchers v left join partners p on p.id = v.partner_id left join bank_accounts b on b.id = v.bank_account_id
            left join users u on u.id = v.created_by left join currencies cur on cur.code = v.currency
            where v.id = @id and v.company_id = @companyId
            """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
        var lines = (await conn.QueryAsync<VoucherPrintLine>("""
            select l.description as "Description", l.debit_account as "Debit", l.credit_account as "Credit", l.amount as "Amount",
                   l.amount_vnd as "AmountVnd", p.code as "Partner"
            from voucher_lines l left join partners p on p.id = l.partner_id where l.voucher_id = @id order by l.line_no
            """, new { id })).ToList();
        var doc = new VoucherPrintDoc(await Company(conn, companyId), h.VoucherType, h.VoucherNo, h.VoucherDate, h.PartnerCode, h.PartnerName,
            h.PartnerAddress, h.ContactPerson, h.Description, h.Currency, h.ExchangeRate, h.TotalAmount, h.TotalAmountVnd, h.AttachmentsCount,
            h.Bank, h.CreatedBy, lines, h.GoldUnit);
        return doc;
    }

    private static Task<PrintCompany> Company(System.Data.IDbConnection conn, int companyId)
        => conn.QuerySingleAsync<PrintCompany>("""
            select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                   cashier as "Cashier" from companies where id = @companyId
            """, new { companyId });
}
