using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Rate">Thuế suất (%); null = không chịu thuế.</param>
public sealed record InvoiceReceiptGroupInput(long PurchaseId, decimal? Rate, decimal Base, decimal Vat);
public sealed record InvoiceReceiptInput(int PartnerId, DateTime Date, string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate, string? Description,
    List<InvoiceReceiptGroupInput>? Items);

/// <summary>
/// Hàng về trước, hoá đơn về sau (117). Hoá đơn mua "chưa nhận hoá đơn" ghi kho / Có 331 tiền hàng, chưa thuế. Khi hoá đơn về: chọn các hoá đơn mua của
/// người bán, nhập ký hiệu / số / ngày hoá đơn và thuế từng thuế suất → chứng từ NH (Nợ 1331 / Có 331, dòng thuế kèm hoá đơn — lên bảng kê mua vào kỳ của
/// ngày nhận); số hoá đơn chép về hoá đơn mua. Hoá đơn mua đã nhận không sửa / xoá được cho tới khi xoá lần nhận.
/// </summary>
public static class InvoiceReceiptEndpoints
{
    private sealed record Pending(long Id, string VoucherNo, DateTime VoucherDate, DateTime PostingDate, int PartnerId, string? PartnerName,
        string? Description, string HeaderAccount, decimal Net, decimal SellerCosts, int Days);

    private const string PendingSql = """
        select v.id as "Id", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate", v.posting_date::timestamp as "PostingDate",
               v.partner_id as "PartnerId", coalesce(v.partner_name, p.name) as "PartnerName", v.description as "Description",
               coalesce(v.header_account, '331') as "HeaderAccount",
               (select coalesce(sum(t.net_vnd), 0) from trade_lines t where t.voucher_id = v.id) as "Net",
               (select coalesce(sum(c.amount), 0) from trade_costs c where c.voucher_id = v.id and (c.partner_id is null or c.partner_id = v.partner_id)) as "SellerCosts",
               (current_date - v.voucher_date) as "Days"
        from vouchers v left join partners p on p.id = v.partner_id
        where v.company_id = @companyId and v.voucher_type = 'MH' and v.invoice_later and v.invoice_receipt_id is null and v.status = 'posted'
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/invoice-receipts").RequireAuthorization().CompanyScope();

        // Hoá đơn mua đã ghi sổ chưa nhận hoá đơn (cả đơn vị hoặc một người bán) + nhóm thuế mặc định theo thuế suất mặt hàng.
        g.MapGet("/pending", async (HttpContext ctx, Db db, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<Pending>(PendingSql + " and (@partnerId::int is null or v.partner_id = @partnerId) order by v.voucher_date, v.voucher_no",
                new { companyId, partnerId })).ToList();
            var ids = rows.Select(r => r.Id).ToArray();
            var lines = (await conn.QueryAsync<(long VoucherId, decimal? Rate, decimal Net)>("""
                select t.voucher_id, i.vat_rate, t.net_vnd from trade_lines t left join items i on i.id = t.item_id where t.voucher_id = any(@ids)
                """, new { ids })).ToLookup(x => x.VoucherId);
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, voucher_no = r.VoucherNo, voucher_date = r.VoucherDate, partner_id = r.PartnerId, partner_name = r.PartnerName,
                description = r.Description, net = r.Net + r.SellerCosts, days = r.Days,
                groups = InvoiceReceipts.DefaultGroups(lines[r.Id].Select(x => (x.Rate, x.Net)), r.SellerCosts)
                    .Select(x => new { rate = x.Rate, @base = x.Base, vat = x.Vat }),
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.receipt_date, r.partner_id, p.code as partner_code, p.name as partner_name, r.invoice_series, r.invoice_no, r.invoice_date,
                       r.description, r.net_amount, r.vat_amount, r.voucher_id, v.voucher_no,
                       (select string_agg(m.voucher_no, ', ' order by m.voucher_no) from vouchers m where m.invoice_receipt_id = r.id) as purchases,
                       u.full_name as created_by_name
                from invoice_receipts r join partners p on p.id = r.partner_id left join vouchers v on v.id = r.voucher_id left join users u on u.id = r.created_by
                where r.company_id = @companyId and r.receipt_date between @from::date and @to::date
                order by r.receipt_date desc, r.id desc
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, VoucherService vouchers, InvoiceReceiptInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var no = Clean(i.InvoiceNo) ?? throw new ErpException("Nhập số hoá đơn.");
            var series = Clean(i.InvoiceSeries);
            if (no.Length > 30 || series?.Length > 20) throw new ErpException("Ký hiệu hoá đơn tối đa 20, số hoá đơn tối đa 30 ký tự.");
            var invDate = i.InvoiceDate?.Date ?? throw new ErpException("Nhập ngày hoá đơn.");
            var date = i.Date.Date;
            if (invDate > date) throw new ErpException("Ngày hoá đơn sau ngày nhận hoá đơn — kiểm tra lại.");
            var items = i.Items ?? [];
            if (items.Count == 0) throw new ErpException("Chọn ít nhất một hoá đơn mua chưa nhận hoá đơn.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var ids = items.Select(x => x.PurchaseId).Distinct().ToArray();
            var rows = (await conn.QueryAsync<Pending>(PendingSql + " and v.id = any(@ids) for update of v", new { companyId, ids }, tx)).ToDictionary(r => r.Id);
            var missing = ids.Where(x => !rows.ContainsKey(x)).ToList();
            if (missing.Count > 0)
                throw new ErpException("Có hoá đơn mua không còn chờ nhận hoá đơn (đã nhận, chưa ghi sổ, đã xoá hoặc không đánh dấu chưa nhận hoá đơn) — tải lại danh sách.");
            if (rows.Values.Any(r => r.PartnerId != i.PartnerId)) throw new ErpException("Các hoá đơn mua chọn phải cùng người bán của hoá đơn.");
            var late = rows.Values.FirstOrDefault(r => r.PostingDate > date);
            if (late is not null) throw new ErpException($"Ngày nhận hoá đơn trước ngày hạch toán của {late.VoucherNo} ({late.PostingDate:dd'/'MM'/'yyyy}).");
            foreach (var r in rows.Values.OrderBy(r => r.VoucherNo))
            {
                var groups = items.Where(x => x.PurchaseId == r.Id).Select(x => new ReceiptGroup(x.Rate, x.Base, x.Vat)).ToList();
                if (groups.GroupBy(x => x.Rate).Any(x => x.Count() > 1)) throw new ErpException($"{r.VoucherNo}: mỗi thuế suất một dòng.");
                if (InvoiceReceipts.Check(r.VoucherNo, r.Net + r.SellerCosts, groups) is string err) throw new ErpException(err);
            }
            var dup = await conn.ExecuteScalarAsync<string?>("""
                select voucher_no from vouchers
                where company_id = @companyId and partner_id = @PartnerId and voucher_type in ('MH', 'CP') and upper(trim(invoice_no)) = upper(@no)
                  and upper(coalesce(trim(invoice_series), '')) = upper(coalesce(@series, '')) and status <> 'cancelled'
                union all
                select 'lần nhận ' || to_char(receipt_date, 'DD/MM/YYYY') from invoice_receipts
                where company_id = @companyId and partner_id = @PartnerId and upper(invoice_no) = upper(@no) and upper(coalesce(invoice_series, '')) = upper(coalesce(@series, ''))
                limit 1
                """, new { companyId, i.PartnerId, no, series }, tx);
            if (dup is not null) throw new ErpException($"Hoá đơn {(series is null ? "" : series + "-")}{no} của người bán này đã ghi ở {dup}.");
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);

            var p = await conn.QuerySingleAsync<(string Name, string? TaxCode)>("select name, tax_code from partners where id = @PartnerId", new { i.PartnerId }, tx);
            var desc = Clean(i.Description) ?? $"Nhận hoá đơn {(series is null ? "" : series + "-")}{no} - {p.Name}";
            if (desc.Length > 500) desc = desc[..500];
            var vatLines = items.Where(x => x.Vat > 0).OrderBy(x => rows[x.PurchaseId].VoucherNo).ThenBy(x => x.Rate)
                .Select(x => new VoucherLineInput(TradeTypes.VatInput, rows[x.PurchaseId].HeaderAccount.StartsWith("331") ? rows[x.PurchaseId].HeaderAccount : "331",
                    x.Vat, $"Thuế GTGT {x.Rate:0.##}% hoá đơn {no} - {rows[x.PurchaseId].VoucherNo}", i.PartnerId, null,
                    VatRate: x.Rate, VatBase: x.Base, InvoiceSeries: series, InvoiceNo: no, InvoiceDate: invDate, InvoicePartnerName: p.Name, InvoiceTaxCode: p.TaxCode))
                .ToList();
            long? vid = vatLines.Count == 0 ? null : await vouchers.SaveInTxAsync(conn, tx, companyId, userId,
                new VoucherInput("NH", null, date, null, i.PartnerId, null, null, null, desc, "VND", 1, null, null, 0, true, vatLines));
            var rid = await conn.ExecuteScalarAsync<long>("""
                insert into invoice_receipts(company_id, partner_id, receipt_date, invoice_series, invoice_no, invoice_date, description, net_amount, vat_amount,
                    voucher_id, created_by)
                values (@companyId, @PartnerId, @date::date, @series, @no, @invDate::date, @desc, @net, @vat, @vid, @userId) returning id
                """, new { companyId, i.PartnerId, date, series, no, invDate, desc, net = items.Sum(x => x.Base), vat = items.Sum(x => x.Vat), vid, userId }, tx);
            await conn.ExecuteAsync("""
                update vouchers set invoice_receipt_id = @rid, invoice_series = @series, invoice_no = @no, invoice_date = @invDate::date where id = any(@ids)
                """, new { rid, series, no, invDate, ids }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "invoice_receipts", rid,
                $"{no} {invDate:dd'/'MM'/'yyyy}: {string.Join(", ", rows.Values.Select(r => r.VoucherNo).Order())}");
            await tx.CommitAsync();
            return Results.Ok(new { id = rid, voucher_id = vid });
        }).RequirePerm(Perm.VoucherPost);

        // Xoá lần nhận: xoá chứng từ NH (kỳ chưa khoá), hoá đơn mua trở lại chờ hoá đơn.
        g.MapDelete("/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(long Id, DateTime Date, long? VoucherId, string No)>(
                "select id, receipt_date::timestamp, voucher_id, invoice_no from invoice_receipts where id = @id and company_id = @companyId for update",
                new { id, companyId }, tx);
            if (r.Id == 0) throw new ErpException("Không tìm thấy lần nhận hoá đơn.", 404);
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, r.Date);
            await conn.ExecuteAsync("""
                update vouchers set invoice_receipt_id = null, invoice_series = null, invoice_no = null, invoice_date = null where invoice_receipt_id = @id
                """, new { id }, tx);
            if (r.VoucherId is long vid) await conn.ExecuteAsync("delete from vouchers where id = @vid and company_id = @companyId", new { vid, companyId }, tx);
            await conn.ExecuteAsync("delete from invoice_receipts where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "invoice_receipts", id, r.No);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
