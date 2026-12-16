using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="To">Địa chỉ nhận; trống = email của đối tượng.</param>
/// <param name="Message">Lời nhắn thêm ở đầu thư.</param>
public sealed record OrderMailInput(string? To, string? Message);

/// <summary>
/// In đơn đặt hàng, đơn mua hàng, báo giá, đề nghị mua hàng ra PDF; gửi đơn mua cho nhà cung cấp, báo giá / đơn đặt hàng cho khách qua thư theo mẫu của đơn vị (259).
/// Chỉ gửi đơn đang thực hiện hoặc đã hoàn thành; có quy trình duyệt áp cho đơn thì phải duyệt xong mới gửi.
/// </summary>
public static class OrderDocEndpoints
{
    private sealed record Head(int Id, string Kind, string No, DateTime Date, DateTime? DeliveryDate, DateTime? ValidUntil, string Status, string PartnerCode, string PartnerName,
        string? PartnerTax, string? PartnerAddress, string? PartnerPhone, string? PartnerEmail, string? PartnerContact, string? Description, string Currency, int Decimals,
        decimal TotalGoods, decimal TotalDiscount, decimal TotalVat, decimal Total, string? Salesperson, string? CreatedBy, bool Approved, DateTime? EmailedAt, string? EmailedTo,
        string CompanyName, string? CompanyTax, string? CompanyAddress, string? CompanyPhone, string? CompanyEmail, string? Director);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/orders/{id:int}").RequireAuthorization().CompanyScope();

        g.MapGet("/pdf", async (HttpContext ctx, Db db, int id) =>
        {
            await DataScopeGuard.OrderAsync(ctx, db, id);
            await using var conn = await db.OpenAsync();
            var h = await HeadAsync(conn, ctx.CompanyId(), id);
            return Results.File(await PdfAsync(conn, h), Pdf.ContentType, $"{h.No}.pdf");
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Thư sẽ gửi: địa chỉ, tiêu đề, nội dung (xem trước khi bấm gửi), lần gửi gần nhất.
        g.MapGet("/email", async (HttpContext ctx, Db db, int id) =>
        {
            await DataScopeGuard.OrderAsync(ctx, db, id);
            await using var conn = await db.OpenAsync();
            var h = await HeadAsync(conn, ctx.CompanyId(), id);
            EnsureSendable(h);
            var (subject, html) = await RenderAsync(conn, ctx.CompanyId(), h, null);
            return Results.Ok(new { to = h.PartnerEmail, subject, html, emailed_at = h.EmailedAt, emailed_to = h.EmailedTo, attachment = $"{h.No}.pdf" });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPost("/email", async (HttpContext ctx, Db db, int id, OrderMailInput i) =>
        {
            await DataScopeGuard.OrderAsync(ctx, db, id);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var h = await HeadAsync(conn, companyId, id);
            EnsureSendable(h);
            var to = (string.IsNullOrWhiteSpace(i.To) ? h.PartnerEmail : i.To)?.Trim();
            if (!MailEndpoints.IsEmail(to) || to!.Length > 200) throw new ErpException($"{h.PartnerName} chưa có email — nhập địa chỉ nhận.");
            if (i.Message?.Length > 2000) throw new ErpException("Lời nhắn tối đa 2.000 ký tự.");
            var settings = await Mailer.LoadAsync(conn, companyId);
            Mailer.EnsureReady(settings);
            var (subject, html) = await RenderAsync(conn, companyId, h, null);
            if (!string.IsNullOrWhiteSpace(i.Message)) html = $"<p>{MailTemplates.Esc(i.Message.Trim()).Replace("\n", "<br/>")}</p>" + html;
            await Mailer.SendAsync(conn, companyId, settings!, "order", to, subject, html, ctx.RequestAborted, [new MailAttachment($"{h.No}.pdf", await PdfAsync(conn, h), Pdf.ContentType)]);
            await conn.ExecuteAsync("update orders set emailed_at = now(), emailed_to = @to where id = @id", new { to, id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "email", "order", id, $"{h.No} → {to}");
            return Results.Ok(new { to });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();
    }

    private static void EnsureSendable(Head h)
    {
        if (h.Kind is not ("SO" or "PO" or "QT")) throw new ErpException("Chỉ gửi thư đơn mua hàng, đơn đặt hàng, báo giá.");
        if (h.Status is not ("open" or "done")) throw new ErpException($"{h.No} đang nháp hoặc đã huỷ — không gửi thư.", 409);
        if (!h.Approved) throw new ErpException($"{h.No} cần được duyệt xong mới gửi.", 409);
    }

    private static async Task<Head> HeadAsync(NpgsqlConnection conn, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Head>("""
            select o.id as "Id", o.kind::text as "Kind", o.order_no as "No", o.order_date::timestamp as "Date", o.delivery_date::timestamp as "DeliveryDate",
                   o.valid_until::timestamp as "ValidUntil", o.status as "Status", p.code as "PartnerCode", p.name as "PartnerName", p.tax_code as "PartnerTax",
                   p.address as "PartnerAddress", p.phone as "PartnerPhone", p.email as "PartnerEmail", p.contact_person as "PartnerContact", o.description as "Description",
                   o.currency as "Currency", coalesce((select cu.decimals::int from currencies cu where cu.code = o.currency), 0) as "Decimals",
                   o.total_goods as "TotalGoods", o.total_discount as "TotalDiscount", o.total_vat as "TotalVat", o.total_amount as "Total",
                   sp.name as "Salesperson", u.full_name as "CreatedBy", coalesce(approval_order_ok(o.id), true) as "Approved", o.emailed_at::timestamp as "EmailedAt", o.emailed_to as "EmailedTo",
                   c.name as "CompanyName", c.tax_code as "CompanyTax", c.address as "CompanyAddress", c.phone as "CompanyPhone", c.email as "CompanyEmail", c.director as "Director"
            from orders o join partners p on p.id = o.partner_id join companies c on c.id = o.company_id
            left join partners sp on sp.id = o.salesperson_id left join users u on u.id = o.created_by
            where o.id = @id and o.company_id = @companyId
            """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy đơn hàng.", 404);

    private static async Task<byte[]> PdfAsync(NpgsqlConnection conn, Head h)
    {
        var lines = (await conn.QueryAsync<OrderPrintLine>("""
            select i.code as "ItemCode", i.name as "ItemName", l.description as "Description", coalesce(l.uom, i.unit) as "Unit", coalesce(l.uom_qty, l.quantity) as "Quantity",
                   coalesce(l.uom_price, l.unit_price) as "Price", l.amount as "Amount", l.discount_amount as "Discount", l.vat_rate as "VatRate", l.vat_amount as "Vat", w.name as "Warehouse"
            from order_lines l join items i on i.id = l.item_id left join warehouses w on w.id = l.warehouse_id where l.order_id = @Id order by l.line_no
            """, new { h.Id })).ToList();
        var places = (await conn.QueryAsync<string>("""
            select w.name || case when coalesce(w.address, '') <> '' then ', ' || w.address else '' end from warehouses w
            where w.id in (select warehouse_id from order_lines where order_id = @Id) order by w.code
            """, new { h.Id })).ToList();
        return VoucherPrint.Order(new OrderPrintDoc(new PrintCompany(h.CompanyName, h.CompanyAddress, h.CompanyTax, h.Director, null, null), h.CompanyPhone, h.CompanyEmail, h.Kind, h.No, h.Date,
            h.DeliveryDate, h.ValidUntil, h.PartnerName, h.PartnerTax, h.PartnerAddress, h.PartnerPhone, h.PartnerContact, h.Description, h.Currency, h.Decimals,
            h.TotalGoods, h.TotalDiscount, h.TotalVat, h.Total, h.Salesperson, h.CreatedBy, places, lines));
    }

    /// <summary>Thư theo mẫu của đơn vị (hoặc mẫu truyền vào khi xem thử) cho đơn gần nhất của đối tượng.</summary>
    internal static async Task<(string Subject, string Html)> PreviewAsync(NpgsqlConnection conn, int companyId, int partnerId, MailTemplates.Template t)
    {
        var id = await conn.ExecuteScalarAsync<int?>("""
            select id from orders where company_id = @companyId and kind in ('SO', 'PO', 'QT') and status in ('open', 'done') order by (partner_id = @partnerId) desc, order_date desc, id desc limit 1
            """, new { companyId, partnerId }) ?? throw new ErpException("Đơn vị chưa có đơn hàng, báo giá để xem thử.");
        return await RenderAsync(conn, companyId, await HeadAsync(conn, companyId, id), t);
    }

    private static async Task<(string Subject, string Html)> RenderAsync(NpgsqlConnection conn, int companyId, Head h, MailTemplates.Template? custom)
    {
        var tpl = custom ?? MailTemplates.Pick(await DebtReminderService.TemplatesAsync(conn, companyId, MailTemplates.OrderKind), 0, MailTemplates.DefaultOrder);
        var name = h.Kind switch { "PO" => "đơn mua hàng", "QT" => "báo giá", _ => "đơn đặt hàng" };
        static string Day(DateTime? x) => x is DateTime d ? DebtSettlementEndpoints.Day(d) : "";
        var values = new Dictionary<string, string>
        {
            ["loai"] = name, ["so"] = h.No, ["ngay"] = Day(h.Date), ["ten_doi_tuong"] = h.PartnerName, ["ma_doi_tuong"] = h.PartnerCode, ["nguoi_lien_he"] = h.PartnerContact ?? "",
            ["tong_tien"] = Pdf.Money(h.Total, h.Decimals), ["loai_tien"] = h.Currency == "VND" ? "đồng" : h.Currency, ["ngay_giao"] = h.DeliveryDate is null ? "theo thoả thuận" : Day(h.DeliveryDate),
            ["hieu_luc_den"] = Day(h.ValidUntil), ["noi_dung"] = h.Description ?? "",
            ["yeu_cau"] = h.Kind switch
            {
                "PO" => "Đề nghị Quý công ty xác nhận đơn hàng và ngày giao.",
                "QT" => h.ValidUntil is null ? "Mong nhận được phản hồi của Quý khách." : $"Báo giá có hiệu lực đến ngày {Day(h.ValidUntil)}. Mong nhận được phản hồi của Quý khách.",
                _ => "Đề nghị Quý khách kiểm tra và báo lại nếu có nội dung chưa đúng.",
            },
            ["ten_don_vi"] = h.CompanyName, ["ma_so_thue"] = h.CompanyTax ?? "", ["dia_chi"] = h.CompanyAddress ?? "", ["dien_thoai"] = h.CompanyPhone ?? "", ["email_don_vi"] = h.CompanyEmail ?? "",
            ["chu_ky"] = DebtReminderService.Signature(h.CompanyName, h.CompanyTax, h.CompanyAddress, h.CompanyPhone, h.CompanyEmail),
        };
        return (MailTemplates.RenderSubject(tpl.Subject, values), MailTemplates.RenderBody(tpl.Body, values, MailTemplates.OrderFields.Where(f => f.Html).Select(f => f.Key).ToHashSet()));
    }
}
