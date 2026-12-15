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
            // Hoá đơn mua lệch đơn mua chưa gỡ chặn (154): hiện để biết nhưng không chọn trả được.
            var blocked = await InvoiceMatchStore.BlockedAsync(conn, null, companyId,
                report.Partners.SelectMany(p => p.Docs).Where(d => d.VoucherType == "MH" && d.VoucherId is not null).Select(d => d.VoucherId!.Value));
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
                        blocked_reason = d.VoucherId is long bv ? blocked.GetValueOrDefault(bv) : null,
                    }))
                .OrderBy(r => r.due_date).ThenBy(r => r.partner_code).ThenBy(r => r.doc_no)
                .ToList();
            // Khoản đã trả / ứng trước chưa đối trừ đích danh: tuổi nợ đã tự trừ vào cột Còn nợ theo hạn sớm nhất — báo để người trả tiền không trả lại phần đó.
            // (Không dùng p.Advance: chỉ lớn hơn 0 khi mọi hoá đơn đã được trừ hết, tức là không còn dòng nào ở màn này.)
            var shown = rows.Select(r => r.partner_id).ToHashSet();
            var advances = report.Partners.Where(p => shown.Contains(p.PartnerId))
                .Select(p => new { partner_id = p.PartnerId, partner_code = p.PartnerCode, partner_name = p.PartnerName, advance = p.AllDocs.Sum(d => d.AutoPaid) })
                .Where(p => p.advance > 0).ToList();
            return Results.Ok(new { account = acc, due_by = until, rows, advances });
        }).RequirePerm(Perm.VoucherView);

        // Hạn giao hàng / xuất hoá đơn cho khoản trả trước (chứng từ trả tiền ghi Nợ 331) hoặc khách trả trước (chứng từ thu ghi Có 131), không cần sửa
        // chứng từ đã ghi sổ. Trống = về hạn mặc định (ngày trả + số ngày trả trước / khách trả trước của đơn vị).
        g.MapPost("/prepayment-due", async (HttpContext ctx, Db db, AdvanceDueInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var v = await conn.QuerySingleOrDefaultAsync<(DateTime Date, string Type, string No)?>("""
                select v.voucher_date::timestamp, v.voucher_type, v.voucher_no from vouchers v
                where v.id = @VoucherId and v.company_id = @companyId
                  and exists(select 1 from voucher_lines l where l.voucher_id = v.id and (l.debit_account like '331%' or l.credit_account like '131%'))
                """, new { i.VoucherId, companyId })
                ?? throw new ErpException("Không tìm thấy chứng từ trả trước (có dòng Nợ TK 331 hoặc Có TK 131).", 404);
            if (TradeTypes.IsTrade(v.Type)) throw new ErpException("Chứng từ mua, bán, kho — đổi hạn ở màn chứng từ đó.");
            if (i.DueDate is DateTime d && d.Date < v.Date.Date) throw new ErpException("Hạn giao hàng / xuất hoá đơn không được trước ngày trả tiền.");
            await conn.ExecuteAsync("update vouchers set due_date = @due::date, updated_by = @userId, updated_at = now() where id = @VoucherId",
                new { due = i.DueDate?.Date, userId = ctx.UserId(), i.VoucherId });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "prepay-due", "voucher", i.VoucherId,
                $"{v.Type} {v.No} → {(i.DueDate is DateTime x ? x.ToString("dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture) : "mặc định")}");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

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
                // Không trả quá số còn nợ sau khi trừ khoản ứng trước chưa đối trừ đích danh (tránh trả trùng).
                var owed = (await DebtEndpoints.AgingAsync(conn, companyId, acc, new DateTime(2999, 12, 31), pid)).Partners.SelectMany(a => a.AllDocs).ToList();
                foreach (var x in mine.GroupBy(x => (x.InvoiceVoucherId, x.OpeningInvoiceId)))
                {
                    var doc = owed.FirstOrDefault(d => x.Key.InvoiceVoucherId is long iv ? d.VoucherId == iv : d.OpeningId is not null && d.OpeningId == x.Key.OpeningInvoiceId);
                    if (doc is not null && x.Sum(y => y.Amount) > doc.Remaining)
                        throw new ErpException($"{p.Code} — {doc.DocNo}: chỉ còn nợ {DebtSettlementEndpoints.Vnd(doc.Remaining)}"
                            + (doc.AutoPaid > 0 ? $" (đã trừ {DebtSettlementEndpoints.Vnd(doc.AutoPaid)} trả trước chưa đối trừ)." : "."));
                }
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
