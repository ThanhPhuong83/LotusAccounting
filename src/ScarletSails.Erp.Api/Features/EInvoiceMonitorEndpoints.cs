using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Theo dõi hoá đơn điện tử: hoá đơn không hợp lệ / cần xử lý (lỗi, chờ kết quả lâu, chưa có mã, huỷ chưa thông báo 04/SS, nháp để lâu), cập nhật trạng thái
/// hàng loạt, lịch sử truyền nhận (mọi lần lập / phát hành / cập nhật / huỷ / gửi email) của cả đơn vị.
/// </summary>
public static class EInvoiceMonitorEndpoints
{
    internal sealed record Candidate(long Id, long VoucherId, string VoucherNo, DateTime VoucherDate, string? Customer, string Status, string Kind,
        string TemplateCode, string Serial, int? InvoiceNo, DateTime? IssueDate, string? TaxAuthCode, string? Error, decimal Total,
        DateTime UpdatedAt, DateTime CreatedAt, bool HasNotice);

    /// <summary>Hoá đơn cần xử lý của đơn vị (đã phân loại, nặng trước).</summary>
    internal static async Task<List<(Candidate Row, EInvoiceProblem Problem)>> ProblemsAsync(System.Data.IDbConnection conn, int companyId, DateTime now)
    {
        var rows = await conn.QueryAsync<Candidate>("""
            select e.id as "Id", e.voucher_id as "VoucherId", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   coalesce(v.partner_name, p.name) as "Customer", e.status as "Status", e.kind as "Kind", e.template_code as "TemplateCode", e.serial as "Serial",
                   e.invoice_no as "InvoiceNo", e.issue_date::timestamp as "IssueDate", e.tax_auth_code as "TaxAuthCode", e.error as "Error",
                   e.total_payment as "Total", e.updated_at::timestamp as "UpdatedAt", e.created_at::timestamp as "CreatedAt",
                   exists(select 1 from einvoice_error_notice_lines l join einvoice_error_notices n on n.id = l.notice_id
                          where l.einvoice_id = e.id and n.status <> 'rejected') as "HasNotice"
            from einvoices e join vouchers v on v.id = e.voucher_id left join partners p on p.id = v.partner_id
            where e.company_id = @companyId
              and (e.status in ('error', 'sent', 'draft')
                   or (e.status in ('issued', 'accepted') and e.serial like 'C%' and e.tax_auth_code is null)
                   or (e.status = 'cancelled' and e.serial like 'C%'))
            """, new { companyId });
        var order = new Dictionary<string, int> { ["high"] = 0, ["warn"] = 1, ["info"] = 2 };
        return rows.Select(r => (r, EInvoiceProblems.Classify(new EInvoiceState(r.Status, r.Serial, r.TaxAuthCode, r.UpdatedAt, r.CreatedAt, r.HasNotice, r.IssueDate), now)))
            .Where(x => x.Item2 is not null).Select(x => (x.r, x.Item2!))
            .OrderBy(x => order[x.Item2.Severity]).ThenBy(x => x.r.VoucherDate).ThenBy(x => x.r.VoucherNo).ToList();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoices").RequireAuthorization().CompanyScope();

        g.MapGet("/problems", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var list = await ProblemsAsync(conn, ctx.CompanyId(), DateTime.Now);
            return Results.Ok(list.Select(x => new
            {
                id = x.Row.Id, voucher_id = x.Row.VoucherId, voucher_no = x.Row.VoucherNo, voucher_date = x.Row.VoucherDate, customer = x.Row.Customer,
                status = x.Row.Status, kind = x.Row.Kind, template_code = x.Row.TemplateCode, serial = x.Row.Serial, invoice_no = x.Row.InvoiceNo,
                issue_date = x.Row.IssueDate, error = x.Row.Error, total = x.Row.Total, updated_at = x.Row.UpdatedAt,
                code = x.Problem.Code, severity = x.Problem.Severity, problem = x.Problem.Label, action = x.Problem.Action,
            }));
        }).RequirePerm(Perm.VoucherView);

        // Cập nhật trạng thái mọi hoá đơn đang chờ kết quả / chưa có mã từ nhà cung cấp.
        g.MapPost("/refresh-pending", async (HttpContext ctx, Db db, EInvoiceService s) =>
        {
            List<long> ids;
            await using (var conn = await db.OpenAsync())
                // Mốc "bây giờ" lùi xa để lấy cả hoá đơn mới gửi (chưa quá 24 giờ) — chỉ lấy loại cần cập nhật trạng thái.
                ids = (await ProblemsAsync(conn, ctx.CompanyId(), DateTime.Now.AddYears(1))).Where(x => x.Problem.Action == "refresh").Select(x => x.Row.Id).ToList();
            int changed = 0, failed = 0;
            foreach (var id in ids)
            {
                try
                {
                    // Không giữ kết nối trong lúc chờ nhà cung cấp trả lời (RefreshAsync tự mở kết nối).
                    const string State = "select status || coalesce(tax_auth_code, '') from einvoices where id = @id";
                    string? before, after;
                    await using (var conn = await db.OpenAsync())
                        before = await conn.ExecuteScalarAsync<string>(State, new { id });
                    await s.RefreshAsync(ctx.CompanyId(), ctx.UserId(), id, ctx.RequestAborted);
                    await using (var conn = await db.OpenAsync())
                        after = await conn.ExecuteScalarAsync<string>(State, new { id });
                    if (before != after) changed++;
                }
                catch (ErpException)
                {
                    failed++;
                }
            }
            return Results.Ok(new { checked_count = ids.Count, changed, failed });
        }).RequirePerm(Perm.EInvoiceIssue);

        // Lịch sử truyền nhận của đơn vị.
        g.MapGet("/events", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? action) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select ev.id, ev.created_at, ev.action, ev.status, ev.message, u.full_name as user_name, e.id as einvoice_id, e.kind,
                       e.template_code, e.serial, e.invoice_no, e.provider, e.environment, v.voucher_no, coalesce(v.partner_name, p.name) as customer
                from einvoice_events ev join einvoices e on e.id = ev.einvoice_id join vouchers v on v.id = e.voucher_id
                left join partners p on p.id = v.partner_id left join users u on u.id = ev.user_id
                where e.company_id = @companyId and ev.created_at >= @from::date and ev.created_at < @to::date + 1
                  and (@action::text is null or ev.action = @action)
                order by ev.id desc limit 5000
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date, action = string.IsNullOrWhiteSpace(action) ? null : action }));
        }).RequirePerm(Perm.VoucherView);
    }
}
