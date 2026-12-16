using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record MailTemplateInput(int MinDays, string Subject, string Body);
public sealed record MailTemplatesInput(List<MailTemplateInput>? Templates);
/// <param name="Account">TK của thư xem thử: trống = 131 / 138 / 331 theo loại thư; phải cùng loại thư.</param>
public sealed record MailTemplatePreviewInput(int PartnerId, DateTime? Date, string Subject, string Body, string? Account = null);

/// <summary>
/// Mẫu thư nhắc của đơn vị theo loại (<see cref="MailTemplates.Kinds"/>: nhắc nợ khách hàng 131, phải thu nội bộ / khác 136 / 138, trả trước 331):
/// xem / lưu (thay cả bộ của loại đó; danh sách trống = dùng mẫu mặc định) / xem thử cho một đối tượng.
/// </summary>
public static class MailTemplateEndpoints
{
    private static MailTemplates.Kind KindOf(string kind) => MailTemplates.KindOf(kind) ?? throw new ErpException("Không có loại mẫu thư này.", 404);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/mail-templates").RequireAuthorization().CompanyScope();

        // Các loại thư + số mức đã soạn.
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var saved = (await conn.QueryAsync<(string Kind, int Levels)>(
                "select kind, count(*)::int from mail_templates where company_id = @companyId group by kind", new { companyId = ctx.CompanyId() }))
                .ToDictionary(x => x.Kind, x => x.Levels);
            return Results.Ok(MailTemplates.Kinds.Select(k => new { key = k.Key, title = k.Title, levels = saved.GetValueOrDefault(k.Key) }));
        }).RequireAnyPerm(Perm.ReportView, Perm.VoucherView);

        g.MapGet("/{kind}", async (HttpContext ctx, Db db, string kind) =>
        {
            var k = KindOf(kind);
            await using var conn = await db.OpenAsync();
            var saved = await DebtReminderService.TemplatesAsync(conn, ctx.CompanyId(), k.Key);
            return Results.Ok(new
            {
                kind = k.Key, title = k.Title,
                is_default = saved.Count == 0,
                templates = (saved.Count == 0 ? [k.Default] : saved).Select(t => new { min_days = t.MinDays, subject = t.Subject, body = t.Body }),
                @default = new { subject = k.Default.Subject, body = k.Default.Body },
                fields = k.Fields.Select(f => new { key = f.Key, label = f.Label, block = f.Html }),
            });
        }).RequireAnyPerm(Perm.ReportView, Perm.VoucherView);

        g.MapPut("/{kind}", async (HttpContext ctx, Db db, string kind, MailTemplatesInput i) =>
        {
            var k = KindOf(kind);
            var list = (i.Templates ?? []).Select(t => new MailTemplates.Template(t.MinDays, (t.Subject ?? "").Trim(), (t.Body ?? "").Trim())).ToList();
            if (MailTemplates.Validate(list, k.Fields) is string err) throw new ErpException(err);
            if (k.Key is MailTemplates.EInvoiceKind or MailTemplates.OrderKind or MailTemplates.QuoteRequestKind && list.Any(t => t.MinDays != 0)) throw new ErpException($"{k.Title}: chỉ có một mẫu (mức 0 ngày).");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("delete from mail_templates where company_id = @companyId and kind = @kind", new { companyId, kind = k.Key }, tx);
            foreach (var t in list)
                await conn.ExecuteAsync("""
                    insert into mail_templates(company_id, kind, min_days, subject, body, updated_by)
                    values (@companyId, @kind, @MinDays, @Subject, @Body, @userId)
                    """, new { companyId, kind = k.Key, t.MinDays, t.Subject, t.Body, userId = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "mail_templates", null,
                list.Count == 0 ? $"{k.Key}: dùng mẫu mặc định" : $"{k.Key}: {list.Count} mức ({string.Join(", ", list.Select(t => t.MinDays))} ngày)");
            await tx.CommitAsync();
            return Results.Ok(new { count = list.Count });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/{kind}/preview", async (HttpContext ctx, Db db, string kind, MailTemplatePreviewInput i) =>
        {
            var k = KindOf(kind);
            var t = new MailTemplates.Template(0, (i.Subject ?? "").Trim(), (i.Body ?? "").Trim());
            if (MailTemplates.Validate([t], k.Fields) is string err) throw new ErpException(err.Replace("Mẫu mặc định: ", ""));
            if (k.Key == MailTemplates.EInvoiceKind)
            {
                // Xem thử với hoá đơn gần nhất đã cấp số của khách hàng (hoặc của đơn vị nếu khách chưa có).
                await using var ce = await db.OpenAsync();
                var eid = await ce.ExecuteScalarAsync<long?>("""
                    select e.id from einvoices e join vouchers v on v.id = e.voucher_id
                    where e.company_id = @companyId and e.invoice_no is not null
                    order by (v.partner_id = @pid) desc, e.issue_date desc, e.id desc limit 1
                    """, new { companyId = ctx.CompanyId(), pid = i.PartnerId })
                    ?? throw new ErpException("Đơn vị chưa có hoá đơn điện tử đã cấp số để xem thử.");
                var (subject, html) = await EInvoiceService.RenderMailAsync(ce, ctx.CompanyId(), eid, t);
                return Results.Ok(new { subject, html, overdue = 0m, invoices = 1 });
            }
            if (k.Key is MailTemplates.OrderKind or MailTemplates.QuoteRequestKind)
            {
                await using var co = await db.OpenAsync();
                var (subject, html) = k.Key == MailTemplates.OrderKind ? await OrderDocEndpoints.PreviewAsync(co, ctx.CompanyId(), i.PartnerId, t)
                    : await QuoteRequestEndpoints.PreviewAsync(co, ctx, i.PartnerId, t);
                return Results.Ok(new { subject, html, overdue = 0m, invoices = 1 });
            }
            if (k.Key == MailTemplates.InvoiceKind)
            {
                await using var c0 = await db.OpenAsync();
                var r = await InvoiceReceiptEndpoints.BuildRequestAsync(c0, ctx.CompanyId(), i.PartnerId, (i.Date ?? DateTime.Today).Date, t);
                return Results.Ok(new { subject = r.Subject, html = r.Html, overdue = r.Overdue, invoices = r.Invoices });
            }
            var account = DebtReminderService.AccountOf(string.IsNullOrWhiteSpace(i.Account)
                ? k.Key switch { MailTemplates.OtherKind => "138", MailTemplates.PrepayKind => "331", _ => "131" } : i.Account);
            if (MailTemplates.KindOfAccount(account).Key != k.Key) throw new ErpException($"TK {account} không dùng loại thư này.");
            await using var conn = await db.OpenAsync();
            var date = (i.Date ?? DateTime.Today).Date;
            var m = k.Key == MailTemplates.PrepayKind
                ? await PrepaymentReminders.BuildAsync(conn, ctx.CompanyId(), i.PartnerId, date, account, t)
                : await DebtReminderService.BuildAsync(conn, ctx.CompanyId(), i.PartnerId, date, t, account);
            return Results.Ok(new { subject = m.Subject, html = m.Html, overdue = m.Overdue, invoices = m.Invoices });
        }).RequireAnyPerm(Perm.ReportView, Perm.VoucherView);
    }
}
