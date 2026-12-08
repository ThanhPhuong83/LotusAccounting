using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PayBatchItem(int PartnerId, long? InvoiceVoucherId, int? OpeningInvoiceId, decimal Amount);

/// <param name="CashAccount">111x lập phiếu chi, 112x lập giấy báo nợ (kèm TK ngân hàng trả tiền).</param>
public sealed record PayBatchInput(string? Account, string CashAccount, int? BankAccountId, DateTime Date, string? Description, List<PayBatchItem> Items);

/// <summary>
/// Phải trả: đề xuất thanh toán hoá đơn nhà cung cấp theo hạn (đến ngày chọn) và trả tiền hàng loạt —
/// mỗi nhà cung cấp một phiếu chi / giấy báo nợ đã ghi sổ, đối trừ đích danh từng hoá đơn, tất cả trong một giao dịch.
/// </summary>
public static class PayableEndpoints
{
    private sealed record PartnerInfo(int Id, string? BankAccountNo, string? BankName, int? GroupId, string? GroupName);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/ap").RequireAuthorization().CompanyScope();

        g.MapGet("/due-invoices", async (HttpContext ctx, Db db, DateTime? dueBy, string? account, int? groupId, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            var acc = string.IsNullOrWhiteSpace(account) ? "331" : account.Trim();
            if (!acc.StartsWith("331")) throw new ErpException("Đề xuất thanh toán dùng TK phải trả người bán 331x.");
            var until = (dueBy ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var report = await DebtEndpoints.AgingAsync(conn, companyId, acc, DateTime.Today, partnerId);
            var info = (await conn.QueryAsync<PartnerInfo>("""
                select p.id as "Id", p.bank_account_no as "BankAccountNo", p.bank_name as "BankName", p.group_id as "GroupId", g.name as "GroupName"
                from partners p left join partner_groups g on g.id = p.group_id where p.company_id = @companyId
                """, new { companyId })).ToDictionary(x => x.Id);
            var rows = report.Partners
                .Where(p => groupId is null || info.GetValueOrDefault(p.PartnerId)?.GroupId == groupId)
                .SelectMany(p => p.Docs
                    .Where(d => d.Kind != "opening-rest" && d.Remaining > 0 && d.DueDate.Date <= until)
                    .Select(d => new
                    {
                        partner_id = p.PartnerId, partner_code = p.PartnerCode, partner_name = p.PartnerName,
                        group_name = info.GetValueOrDefault(p.PartnerId)?.GroupName,
                        bank_account_no = info.GetValueOrDefault(p.PartnerId)?.BankAccountNo, bank_name = info.GetValueOrDefault(p.PartnerId)?.BankName,
                        advance = p.Advance,
                        kind = d.Kind, voucher_id = d.VoucherId, opening_id = d.OpeningId, d.VoucherType, doc_no = d.DocNo, invoice_no = d.InvoiceNo,
                        doc_date = d.DocDate, due_date = d.DueDate, amount = d.Amount, paid = d.Paid, remaining = d.Remaining,
                        days_overdue = (DateTime.Today - d.DueDate.Date).Days,
                    }))
                .OrderBy(r => r.due_date).ThenBy(r => r.partner_code).ThenBy(r => r.doc_no)
                .ToList();
            // Ứng trước nhà cung cấp (dư Nợ 331) chưa trừ vào hoá đơn: nên đối trừ trước khi chi thêm tiền.
            var advances = report.Partners.Where(p => p.Advance > 0 && rows.Any(r => r.partner_id == p.PartnerId))
                .Select(p => new { partner_id = p.PartnerId, partner_code = p.PartnerCode, partner_name = p.PartnerName, advance = p.Advance }).ToList();
            return Results.Ok(new { account = acc, due_by = until, rows, advances });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/pay-batch", async (HttpContext ctx, Db db, VoucherService vouchers, PayBatchInput i) =>
        {
            var companyId = ctx.CompanyId();
            var items = (i.Items ?? []).Where(x => x.Amount > 0).ToList();
            if (items.Count == 0) throw new ErpException("Chưa chọn hoá đơn nào.");
            var partners = items.Select(x => x.PartnerId).Distinct().ToList();
            if (partners.Count > 200) throw new ErpException("Tối đa 200 nhà cung cấp một lần trả.");
            var acc = string.IsNullOrWhiteSpace(i.Account) ? "331" : i.Account.Trim();
            if (!acc.StartsWith("331")) throw new ErpException("Trả tiền hàng loạt dùng TK phải trả người bán 331x.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var names = (await conn.QueryAsync<(int Id, string Code, string Name, string? BankAccountNo, string? BankName)>("""
                select id, code, name, bank_account_no, bank_name from partners where company_id = @companyId and id = any(@partners)
                """, new { companyId, partners = partners.ToArray() }, tx)).ToDictionary(x => x.Id);
            if (names.Count != partners.Count) throw new ErpException("Có nhà cung cấp không thuộc công ty đang làm việc.");
            var result = new List<object>();
            foreach (var pid in partners.OrderBy(p => names[p].Code))
            {
                var p = names[pid];
                var mine = items.Where(x => x.PartnerId == pid).ToList();
                var desc = string.IsNullOrWhiteSpace(i.Description)
                    ? $"Trả tiền {mine.Count} hoá đơn — {p.Name}" : i.Description.Trim();
                var r = await CashReportEndpoints.CreateFromInvoicesAsync(conn, tx, vouchers, companyId, ctx.UserId(),
                    new CashFromInvoicesInput("payment", pid, acc, i.CashAccount, i.BankAccountId, i.Date, desc,
                        mine.Select(x => new CashFromInvoiceItem(x.InvoiceVoucherId, x.OpeningInvoiceId, x.Amount)).ToList()));
                result.Add(new
                {
                    partner_id = pid, partner_code = p.Code, partner_name = p.Name, bank_account_no = p.BankAccountNo, bank_name = p.BankName,
                    voucher_id = r.Id, voucher_no = r.No, voucher_type = r.Type, invoices = mine.Count, total = r.Total, description = desc,
                });
            }
            await tx.CommitAsync();
            return Results.Ok(result);
        }).RequirePerm(Perm.VoucherPost);
    }
}
