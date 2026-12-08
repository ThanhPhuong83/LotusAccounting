using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record MailTemplateInput(int MinDays, string Subject, string Body);
public sealed record MailTemplatesInput(List<MailTemplateInput>? Templates);
public sealed record MailTemplatePreviewInput(int PartnerId, DateTime? Date, string Subject, string Body);

/// <summary>Mẫu thư nhắc nợ của đơn vị: xem / lưu (thay cả bộ; danh sách trống = dùng mẫu mặc định) / xem thử cho một khách.</summary>
public static class MailTemplateEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/mail-templates/debt-reminder").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var saved = await DebtReminderService.TemplatesAsync(conn, ctx.CompanyId());
            return Results.Ok(new
            {
                is_default = saved.Count == 0,
                templates = (saved.Count == 0 ? [MailTemplates.DefaultDebt] : saved).Select(t => new { min_days = t.MinDays, subject = t.Subject, body = t.Body }),
                @default = new { subject = MailTemplates.DefaultDebtSubject, body = MailTemplates.DefaultDebtBody },
                fields = MailTemplates.DebtFields.Select(f => new { key = f.Key, label = f.Label, block = f.Html }),
            });
        }).RequirePerm(Perm.ReportView);

        g.MapPut("", async (HttpContext ctx, Db db, MailTemplatesInput i) =>
        {
            var list = (i.Templates ?? []).Select(t => new MailTemplates.Template(t.MinDays, (t.Subject ?? "").Trim(), (t.Body ?? "").Trim())).ToList();
            if (MailTemplates.Validate(list, MailTemplates.DebtFields) is string err) throw new ErpException(err);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("delete from mail_templates where company_id = @companyId and kind = 'debt-reminder'", new { companyId }, tx);
            foreach (var t in list)
                await conn.ExecuteAsync("""
                    insert into mail_templates(company_id, kind, min_days, subject, body, updated_by)
                    values (@companyId, 'debt-reminder', @MinDays, @Subject, @Body, @userId)
                    """, new { companyId, t.MinDays, t.Subject, t.Body, userId = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "mail_templates", null,
                list.Count == 0 ? "debt-reminder: dùng mẫu mặc định" : $"debt-reminder: {list.Count} mức ({string.Join(", ", list.Select(t => t.MinDays))} ngày)");
            await tx.CommitAsync();
            return Results.Ok(new { count = list.Count });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/preview", async (HttpContext ctx, Db db, MailTemplatePreviewInput i) =>
        {
            var t = new MailTemplates.Template(0, (i.Subject ?? "").Trim(), (i.Body ?? "").Trim());
            if (MailTemplates.Validate([t], MailTemplates.DebtFields) is string err) throw new ErpException(err.Replace("Mẫu mặc định: ", ""));
            await using var conn = await db.OpenAsync();
            var m = await DebtReminderService.BuildAsync(conn, ctx.CompanyId(), i.PartnerId, (i.Date ?? DateTime.Today).Date, t);
            return Results.Ok(new { subject = m.Subject, html = m.Html, overdue = m.Overdue, invoices = m.Invoices });
        }).RequirePerm(Perm.ReportView);
    }
}
