using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Email">Địa chỉ nhận; trống = đưa bản in hoặc gửi kênh khác, phần mềm chỉ ghi nhận để theo dõi.</param>
public sealed record QuoteRequestTo(int PartnerId, string? Email);
public sealed record QuoteRequestInput(DateTime? ReplyBy, string? PaymentTerms, string? Message, List<QuoteRequestTo>? Suppliers);
public sealed record QuoteDeclineInput(bool Declined, string? Note);

/// <summary>
/// Yêu cầu báo giá theo đề nghị mua hàng (260): gửi cho nhiều nhà cung cấp, mỗi nơi một thư riêng kèm PDF phần chưa đặt mua (không in giá dự kiến, lý do nội bộ, tên nơi khác),
/// theo dõi ai đã báo giá, chưa trả lời, từ chối. Đề nghị phải đang chờ đặt mua và duyệt xong (nếu có quy trình).
/// </summary>
public static class QuoteRequestEndpoints
{
    /// <summary>Đã báo giá: có báo giá NCC (không phải nháp) của nhà cung cấp theo đề nghị này. Dùng chung cho màn theo dõi, so sánh báo giá, Việc cần làm.</summary>
    internal const string QuotedSql = "exists (select 1 from orders q where q.request_id = r.request_id and q.kind = 'RQ' and q.partner_id = r.partner_id and q.status <> 'draft')";
    internal const string WaitingSql = $"(r.declined_at is null and not {QuotedSql})";

    private sealed record Head(int Id, string No, DateTime? DeliveryDate, string Status, bool Approved, string CompanyName, string? CompanyTax, string? CompanyAddress, string? CompanyPhone,
        string? CompanyEmail);
    private sealed record Line(string ItemCode, string ItemName, string? Description, string Unit, decimal Remaining, string? Uom, decimal? UomFactor, string? Warehouse);
    private sealed record Supplier(int Id, string Code, string Name, string? TaxCode, string? Address, string? Phone, string? Contact, string? Email);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/purchase-requests/{id:int}/quote-requests").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var h = await HeadAsync(conn, companyId, id);
            var rows = await conn.QueryAsync($"""
                select r.partner_id, p.code as partner_code, p.name as partner_name, r.emailed_to, r.reply_by, r.payment_terms, r.sent_at, u.full_name as sent_by_name, r.declined_at, r.decline_note,
                       case when {QuotedSql} then 'quoted' when r.declined_at is not null then 'declined' when r.reply_by < current_date then 'overdue' else 'waiting' end as state,
                       (select string_agg(q.order_no, ', ' order by q.id) from orders q where q.request_id = r.request_id and q.kind = 'RQ' and q.partner_id = r.partner_id) as quotes
                from quote_requests r join partners p on p.id = r.partner_id left join users u on u.id = r.sent_by
                where r.request_id = @id order by r.sent_at, r.id
                """, new { id });
            // Gợi ý: nhà cung cấp thường mua khai trên mặt hàng hoặc đã từng bán các mặt hàng này, chưa hỏi giá lần nào theo đề nghị.
            var suggested = await conn.QueryAsync("""
                select p.id as partner_id, p.code as partner_code, p.name as partner_name, p.email from partners p
                where p.company_id = @companyId and p.is_supplier and p.is_active and not exists (select 1 from quote_requests r where r.request_id = @id and r.partner_id = p.id)
                  and (p.id in (select i.supplier_id from order_lines l join items i on i.id = l.item_id where l.order_id = @id)
                       or p.id in (select v.partner_id from trade_lines t join vouchers v on v.id = t.voucher_id
                                   where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and t.item_id in (select item_id from order_lines where order_id = @id)))
                order by p.name limit 10
                """, new { companyId, id });
            return Results.Ok(new { problem = Problem(h), delivery_date = h.DeliveryDate, rows, suggested });
        }).RequirePerm(Perm.VoucherView);

        // Bản PDF của một nhà cung cấp: xem trước khi gửi, hoặc in để đưa tận tay / gửi kênh khác.
        g.MapGet("/{partnerId:int}/pdf", async (HttpContext ctx, Db db, int id, int partnerId, DateTime replyBy, string? paymentTerms) =>
        {
            await using var conn = await db.OpenAsync();
            var h = await HeadAsync(conn, ctx.CompanyId(), id);
            EnsureSendable(h);
            var s = await SupplierAsync(conn, ctx.CompanyId(), partnerId);
            return Results.File(await PdfAsync(conn, h, s, replyBy.Date, paymentTerms, await SenderAsync(conn, ctx)), Pdf.ContentType, FileName(h));
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/preview", async (HttpContext ctx, Db db, int id, QuoteRequestInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var h = await HeadAsync(conn, ctx.CompanyId(), id);
            EnsureSendable(h);
            var to = i.Suppliers?.FirstOrDefault() ?? throw new ErpException("Chọn nhà cung cấp.");
            var (subject, html) = await MailAsync(conn, ctx.CompanyId(), h, await SupplierAsync(conn, ctx.CompanyId(), to.PartnerId), Check(i), i.PaymentTerms, i.Message, await SenderAsync(conn, ctx), null);
            return Results.Ok(new { subject, html });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("", async (HttpContext ctx, Db db, int id, QuoteRequestInput i) =>
        {
            var companyId = ctx.CompanyId();
            var replyBy = Check(i);
            var to = i.Suppliers ?? [];
            if (to.Count is 0 or > 20) throw new ErpException("Chọn từ 1 đến 20 nhà cung cấp.");
            if (to.Select(x => x.PartnerId).Distinct().Count() != to.Count) throw new ErpException("Có nhà cung cấp chọn hai lần.");
            await using var conn = await db.OpenAsync();
            var h = await HeadAsync(conn, companyId, id);
            EnsureSendable(h);
            // Kiểm hết trước khi gửi thư đầu tiên: thư đã gửi thì không rút lại được.
            var list = new List<(Supplier S, string? Email)>();
            foreach (var x in to)
            {
                var s = await SupplierAsync(conn, companyId, x.PartnerId);
                var email = string.IsNullOrWhiteSpace(x.Email) ? null : x.Email.Trim();
                if (email is not null && (!MailEndpoints.IsEmail(email) || email.Length > 200)) throw new ErpException($"{s.Name}: email \"{email}\" không đúng.");
                list.Add((s, email));
            }
            var settings = await Mailer.LoadAsync(conn, companyId);
            if (list.Any(x => x.Email is not null)) Mailer.EnsureReady(settings);
            var sender = await SenderAsync(conn, ctx);
            var results = new List<object>();
            foreach (var (s, email) in list)
            {
                if (email is not null)
                {
                    try
                    {
                        var (subject, html) = await MailAsync(conn, companyId, h, s, replyBy, i.PaymentTerms, i.Message, sender, null);
                        await Mailer.SendAsync(conn, companyId, settings!, "quote-request", email, subject, html, default,
                            [new MailAttachment(FileName(h), await PdfAsync(conn, h, s, replyBy, i.PaymentTerms, sender), Pdf.ContentType)]);
                    }
                    catch (ErpException e)
                    {
                        // Một nơi lỗi không làm dừng các nơi còn lại; nơi lỗi không ghi nhận là đã hỏi giá.
                        results.Add(new { partner_id = s.Id, partner_name = s.Name, to = email, ok = false, error = e.Message });
                        continue;
                    }
                }
                await conn.ExecuteAsync("""
                    insert into quote_requests(company_id, request_id, partner_id, emailed_to, reply_by, payment_terms, message, sent_by)
                    values (@companyId, @id, @partnerId, @email, @replyBy::date, @terms, @message, @userId)
                    on conflict (request_id, partner_id) do update set emailed_to = excluded.emailed_to, reply_by = excluded.reply_by, payment_terms = excluded.payment_terms,
                        message = excluded.message, sent_at = now(), sent_by = excluded.sent_by, declined_at = null, decline_note = null
                    """, new { companyId, id, partnerId = s.Id, email, replyBy, terms = Clean(i.PaymentTerms), message = Clean(i.Message), userId = ctx.UserId() });
                await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "quote-request", "order", id, $"{h.No} → {s.Name} ({email ?? "bản in"}), trả lời trước {replyBy:dd'/'MM'/'yyyy}");
                results.Add(new { partner_id = s.Id, partner_name = s.Name, to = email, ok = true, error = (string?)null });
            }
            return Results.Ok(results);
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{partnerId:int}", async (HttpContext ctx, Db db, int id, int partnerId, QuoteDeclineInput i) =>
        {
            if (i.Note?.Length > 300) throw new ErpException("Lý do tối đa 300 ký tự.");
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("""
                update quote_requests set declined_at = case when @Declined then now() end, decline_note = case when @Declined then @note end
                where request_id = @id and partner_id = @partnerId and company_id = @companyId
                """, new { i.Declined, note = Clean(i.Note), id, partnerId, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Chưa gửi yêu cầu báo giá cho nhà cung cấp này.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string FileName(Head h) => $"Yeu_cau_bao_gia_{h.No}.pdf";

    private static DateTime Check(QuoteRequestInput i)
    {
        if (i.ReplyBy is not DateTime d) throw new ErpException("Nhập hạn trả lời báo giá.");
        if (d.Date < DateTime.Today) throw new ErpException("Hạn trả lời không trước hôm nay.");
        if (i.PaymentTerms?.Length > 500) throw new ErpException("Điều khoản thanh toán tối đa 500 ký tự.");
        if (i.Message?.Length > 2000) throw new ErpException("Lời nhắn tối đa 2.000 ký tự.");
        return d.Date;
    }

    /// <summary>Lý do chưa gửi được yêu cầu báo giá; null = gửi được.</summary>
    private static string? Problem(Head h)
        => h.Status != "open" ? $"Đề nghị {h.No} không ở trạng thái Chờ đặt mua." : !h.Approved ? $"Đề nghị {h.No} cần được duyệt xong mới gửi yêu cầu báo giá." : null;

    private static void EnsureSendable(Head h)
    {
        if (Problem(h) is string p) throw new ErpException(p, 409);
    }

    private static async Task<Head> HeadAsync(NpgsqlConnection conn, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Head>("""
            select o.id as "Id", o.order_no as "No", o.delivery_date::timestamp as "DeliveryDate", o.status as "Status", coalesce(approval_order_ok(o.id), true) as "Approved",
                   c.name as "CompanyName", c.tax_code as "CompanyTax", c.address as "CompanyAddress", c.phone as "CompanyPhone", c.email as "CompanyEmail"
            from orders o join companies c on c.id = o.company_id where o.id = @id and o.company_id = @companyId and o.kind = 'PR'
            """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy đề nghị mua hàng.", 404);

    private static async Task<Supplier> SupplierAsync(NpgsqlConnection conn, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Supplier>("""
            select id as "Id", code as "Code", name as "Name", tax_code as "TaxCode", address as "Address", phone as "Phone", contact_person as "Contact", email as "Email"
            from partners where id = @id and company_id = @companyId and is_supplier and is_active
            """, new { id, companyId }) ?? throw new ErpException("Có nhà cung cấp không hợp lệ hoặc đã ngừng dùng.");

    private static Task<string?> SenderAsync(NpgsqlConnection conn, HttpContext ctx)
        => conn.ExecuteScalarAsync<string?>("select full_name from users where id = @id", new { id = ctx.UserId() });

    private static async Task<byte[]> PdfAsync(NpgsqlConnection conn, Head h, Supplier s, DateTime replyBy, string? terms, string? sender)
    {
        var lines = (await conn.QueryAsync<Line>("""
            select * from (
                select i.code as "ItemCode", i.name as "ItemName", l.description as "Description", i.unit as "Unit",
                       l.quantity - coalesce((select sum(x.quantity) from order_lines x join orders xo on xo.id = x.order_id
                                              where x.request_line_id = l.id and xo.kind = 'PO' and xo.status <> 'cancelled'), 0) as "Remaining",
                       l.uom as "Uom", l.uom_factor as "UomFactor", w.name || case when coalesce(w.address, '') <> '' then ', ' || w.address else '' end as "Warehouse"
                from order_lines l join items i on i.id = l.item_id left join warehouses w on w.id = l.warehouse_id where l.order_id = @Id order by l.line_no
            ) x where "Remaining" > 0
            """, new { h.Id })).ToList();
        if (lines.Count == 0) throw new ErpException($"Đề nghị {h.No} đã đặt mua đủ số lượng.", 409);
        return VoucherPrint.QuoteRequest(new QuoteRequestDoc(new PrintCompany(h.CompanyName, h.CompanyAddress, h.CompanyTax, null, null, null), h.CompanyPhone, h.CompanyEmail, h.No, DateTime.Today,
            s.Name, s.TaxCode, s.Address, s.Contact, replyBy, h.DeliveryDate, Clean(terms), sender, lines.Select(l =>
            {
                // Đề nghị theo đơn vị quy đổi: giữ đơn vị đó nếu phần còn lại quy ra tối đa 3 số lẻ.
                var f = l.UomFactor ?? 0;
                var q = f > 0 ? decimal.Round(l.Remaining / f, 3) : 0;
                return l.Uom is not null && f > 0 && q * f == l.Remaining ? new QuoteRequestLine(l.ItemCode, l.ItemName, l.Description, l.Uom, q, l.Warehouse)
                    : new QuoteRequestLine(l.ItemCode, l.ItemName, l.Description, l.Unit, l.Remaining, l.Warehouse);
            }).ToList()));
    }

    /// <summary>Thư xem thử khi soạn mẫu: theo đề nghị mua gần nhất của đơn vị.</summary>
    internal static async Task<(string Subject, string Html)> PreviewAsync(NpgsqlConnection conn, HttpContext ctx, int partnerId, MailTemplates.Template t)
    {
        var companyId = ctx.CompanyId();
        var id = await conn.ExecuteScalarAsync<int?>("select id from orders where company_id = @companyId and kind = 'PR' order by order_date desc, id desc limit 1", new { companyId })
                 ?? throw new ErpException("Đơn vị chưa có đề nghị mua hàng để xem thử.");
        return await MailAsync(conn, companyId, await HeadAsync(conn, companyId, id), await SupplierAsync(conn, companyId, partnerId), DateTime.Today.AddDays(3), "Chuyển khoản sau 30 ngày", null,
            await SenderAsync(conn, ctx), t);
    }

    private static async Task<(string Subject, string Html)> MailAsync(NpgsqlConnection conn, int companyId, Head h, Supplier s, DateTime replyBy, string? terms, string? message, string? sender,
        MailTemplates.Template? custom)
    {
        var tpl = custom ?? MailTemplates.Pick(await DebtReminderService.TemplatesAsync(conn, companyId, MailTemplates.QuoteRequestKind), 0, MailTemplates.DefaultQuoteRequest);
        var values = new Dictionary<string, string>
        {
            ["ten_ncc"] = s.Name, ["ma_ncc"] = s.Code, ["nguoi_lien_he"] = s.Contact ?? "", ["so"] = h.No, ["han_tra_loi"] = DebtSettlementEndpoints.Day(replyBy),
            ["ngay_can"] = h.DeliveryDate is DateTime d ? DebtSettlementEndpoints.Day(d) : "theo thoả thuận", ["dieu_khoan_thanh_toan"] = Clean(terms) ?? "theo thoả thuận", ["nguoi_gui"] = sender ?? "",
            ["ten_don_vi"] = h.CompanyName, ["ma_so_thue"] = h.CompanyTax ?? "", ["dia_chi"] = h.CompanyAddress ?? "", ["dien_thoai"] = h.CompanyPhone ?? "", ["email_don_vi"] = h.CompanyEmail ?? "",
            ["chu_ky"] = DebtReminderService.Signature(h.CompanyName, h.CompanyTax, h.CompanyAddress, h.CompanyPhone, h.CompanyEmail),
        };
        var html = MailTemplates.RenderBody(tpl.Body, values, MailTemplates.QuoteRequestFields.Where(f => f.Html).Select(f => f.Key).ToHashSet());
        if (Clean(message) is string m) html = $"<p>{MailTemplates.Esc(m).Replace("\n", "<br/>")}</p>" + html;
        return (MailTemplates.RenderSubject(tpl.Subject, values), html);
    }
}
