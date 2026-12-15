using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record OffsetInput(int PartnerId, decimal Amount, DateTime Date, string? Description, string? ArAccount, string? ApAccount);
public sealed record ProvisionInput(DateTime Date, string? ExpenseAccount, string? ProvisionAccount);
public sealed record ConfirmationSendInput(string Account, DateTime From, DateTime To, List<int> PartnerIds);

/// <summary>
/// Phải thu: bù trừ công nợ phải thu ↔ phải trả cùng đối tượng (tự đối trừ hoá đơn hai bên), trích lập / hoàn nhập dự phòng nợ phải thu khó đòi
/// theo tuổi nợ (TT48/2019), biên bản đối chiếu công nợ hàng loạt (in một tệp, gửi email từng khách).
/// </summary>
public static class ReceivableEndpoints
{
    private sealed record OffsetRow(int PartnerId, string Code, string Name, decimal Ar, decimal Ap)
    {
        /// <summary>Phần phải trả nằm ở hoá đơn mua đang bị chặn thanh toán (154) — không bù trừ được.</summary>
        public decimal ApBlocked { get; init; }
        public decimal Max => Math.Max(0, Math.Min(Ar, Ap - ApBlocked));
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/ar").RequireAuthorization().CompanyScope();

        // ---- Bù trừ công nợ ----
        g.MapGet("/offset/candidates", async (HttpContext ctx, Db db, string? arAccount, string? apAccount) =>
        {
            await using var conn = await db.OpenAsync();
            var ap = Acc(apAccount, "331");
            var rows = await OffsetRowsAsync(conn, null, ctx.CompanyId(), Acc(arAccount, "131"), ap, null);
            for (var k = 0; k < rows.Count; k++) rows[k] = await WithBlockedAsync(conn, null, ctx.CompanyId(), ap, rows[k]);
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/offset", async (HttpContext ctx, Db db, VoucherService vouchers, OffsetInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Amount <= 0 || decimal.Round(i.Amount, 0) != i.Amount) throw new ErpException("Số bù trừ phải lớn hơn 0, không có số lẻ.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var ar = await DebtSettlementEndpoints.CheckAccount(conn, tx, companyId, Acc(i.ArAccount, "131"));
            var ap = await DebtSettlementEndpoints.CheckAccount(conn, tx, companyId, Acc(i.ApAccount, "331"));
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('settle:' || @companyId || ':' || @p))", new { companyId, p = i.PartnerId }, tx);
            var row = (await OffsetRowsAsync(conn, tx, companyId, ar, ap, i.PartnerId)).FirstOrDefault()
                ?? throw new ErpException("Đối tượng không có đồng thời dư nợ phải thu và phải trả.");
            row = await WithBlockedAsync(conn, tx, companyId, ap, row);
            var max = row.Max;
            if (i.Amount > max) throw new ErpException($"Chỉ bù trừ được tối đa {DebtSettlementEndpoints.Vnd(max)} (phải thu {DebtSettlementEndpoints.Vnd(row.Ar)}, phải trả {DebtSettlementEndpoints.Vnd(row.Ap)}"
                + (row.ApBlocked > 0 ? $", trong đó {DebtSettlementEndpoints.Vnd(row.ApBlocked)} thuộc hoá đơn mua đang bị chặn thanh toán)." : ")."));
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Bù trừ công nợ {row.Code} — {row.Name}" : i.Description.Trim();
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, i.Date.Date, null, i.PartnerId, null, null, null,
                desc, "VND", 1, null, null, 0, true, [new(ap, ar, i.Amount, desc, i.PartnerId, null)]));
            // Phiếu bù trừ là khoản ghi giảm cả hai bên: đối trừ vào hoá đơn còn lại hạn sớm nhất của từng bên.
            var settled = 0m;
            foreach (var acc in new[] { ar, ap })
            {
                var w = await DebtSettlementEndpoints.WorkspaceAsync(conn, tx, companyId, acc, i.PartnerId);
                var pay = w.Payments.FirstOrDefault(p => p.VoucherId == vid);
                var invs = w.Invoices.Where(x => x.Remaining > 0 && !x.Blocked).ToList();
                if (pay is null || invs.Count == 0) continue;
                var items = DebtAging.Suggest([pay.Available], invs.Select(x => x.Remaining).ToList())
                    .Select(s => new SettlementItem(vid, invs[s.Invoice].VoucherId, invs[s.Invoice].OpeningInvoiceId, s.Amount)).ToList();
                if (items.Count > 0) await DebtSettlementEndpoints.SaveItemsAsync(conn, tx, companyId, ctx.UserId(), acc, i.PartnerId, items);
                settled += items.Sum(x => x.Amount);
            }
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, settled });
        }).RequirePerm(Perm.VoucherPost);

        // ---- Dự phòng nợ phải thu khó đòi ----
        g.MapGet("/provision", async (HttpContext ctx, Db db, DateTime? date, string? provisionAccount) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await ProvisionPlanAsync(conn, ctx.CompanyId(), (date ?? DateTime.Today).Date, Acc(provisionAccount, "2293")));
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/provision", async (HttpContext ctx, Db db, VoucherService vouchers, ProvisionInput i) =>
        {
            var companyId = ctx.CompanyId();
            var exp = Acc(i.ExpenseAccount, "6426");
            var prov = Acc(i.ProvisionAccount, "2293");
            if (!prov.StartsWith("229")) throw new ErpException("TK dự phòng phải là 229x (2293).");
            if (!exp.StartsWith("642")) throw new ErpException("TK chi phí dự phòng phải là 642x (6426).");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var plan = await ProvisionPlanAsync(conn, companyId, i.Date.Date, prov);
            if (plan.Difference == 0) throw new ErpException("Số dự phòng cần có bằng số dư TK dự phòng — không phải trích thêm hay hoàn nhập.");
            var up = plan.Difference > 0;
            var amt = Math.Abs(plan.Difference);
            var desc = up ? $"Trích lập dự phòng nợ phải thu khó đòi đến {i.Date:dd'/'MM'/'yyyy}" : $"Hoàn nhập dự phòng nợ phải thu khó đòi đến {i.Date:dd'/'MM'/'yyyy}";
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, i.Date.Date, null, null, null, null, null,
                desc, "VND", 1, null, null, 0, true, [new(up ? exp : prov, up ? prov : exp, amt, desc, null, null)]));
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, amount = amt, direction = up ? "up" : "down" });
        }).RequirePerm(Perm.VoucherPost);

        // ---- Biên bản đối chiếu hàng loạt ----
        api.MapGroup("/reports").RequireAuthorization().CompanyScope().MapGet("/debt-confirmation/pdf-batch",
            async (HttpContext ctx, Db db, string account, DateTime from, DateTime to, string partnerIds) =>
            {
                var ids = ParseIds(partnerIds);
                await using var conn = await db.OpenAsync();
                var files = new List<byte[]>();
                foreach (var id in ids)
                    files.Add(VoucherPrint.DebtConfirmation(await DebtSettlementEndpoints.ConfirmationAsync(conn, ctx.CompanyId(), account.Trim(), id, from.Date, to.Date)));
                return Results.File(Pdf.Merge(files), Pdf.ContentType, $"Doi_chieu_cong_no_{to:yyyyMMdd}.pdf");
            }).RequirePerm(Perm.ReportView).DataExport(ExportKind.Document);

        g.MapPost("/confirmations/send", async (HttpContext ctx, Db db, ConfirmationSendInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.PartnerIds is not { Count: > 0 }) throw new ErpException("Chưa chọn đối tượng.");
            DebtSettlementEndpoints.EnsureConfirmRange(i.Account, i.From, i.To);
            if (i.PartnerIds.Count > 200) throw new ErpException("Tối đa 200 đối tượng một lần gửi.");
            await using var conn = await db.OpenAsync();
            var s = await Mailer.LoadAsync(conn, companyId);
            Mailer.EnsureReady(s);
            var co = await conn.ExecuteScalarAsync<string>("select name from companies where id = @companyId", new { companyId });
            var result = new List<object>();
            foreach (var pid in i.PartnerIds.Distinct())
            {
                var p = await conn.QuerySingleOrDefaultAsync<(string Code, string Name, string? Email)?>(
                    "select code, name, nullif(trim(email), '') from partners where id = @pid and company_id = @companyId", new { pid, companyId });
                if (p is null) continue;
                if (!MailEndpoints.IsEmail(p.Value.Email)) { result.Add(new { partner_id = pid, code = p.Value.Code, status = "skipped", message = "Chưa có email" }); continue; }
                try
                {
                    var d = await DebtSettlementEndpoints.ConfirmationAsync(conn, companyId, i.Account.Trim(), pid, i.From.Date, i.To.Date);
                    var subject = $"{co}: biên bản đối chiếu công nợ đến ngày {DebtSettlementEndpoints.Day(i.To)}";
                    var html = $"<div style=\"font-family:Arial,Helvetica,sans-serif;font-size:14px\"><p>Kính gửi <b>{Mailer.Esc(p.Value.Name)}</b>,</p>" +
                               $"<p>{Mailer.Esc(co)} gửi Quý khách biên bản đối chiếu công nợ từ {DebtSettlementEndpoints.Day(i.From)} đến {DebtSettlementEndpoints.Day(i.To)} (tệp PDF kèm theo).</p>" +
                               "<p>Kính đề nghị Quý khách kiểm tra, ký xác nhận và gửi lại. Nếu có chênh lệch, xin ghi rõ số liệu để hai bên cùng đối chiếu.</p>" +
                               $"<p>Trân trọng,<br/>{Mailer.Esc(co)}</p></div>";
                    await Mailer.SendAsync(conn, companyId, s!, "debt-confirm", p.Value.Email!, subject, html, default,
                        [new(DebtSettlementEndpoints.ConfirmationFileName(d), VoucherPrint.DebtConfirmation(d), Pdf.ContentType)]);
                    result.Add(new { partner_id = pid, code = p.Value.Code, status = "sent", message = p.Value.Email });
                }
                catch (ErpException ex)
                {
                    result.Add(new { partner_id = pid, code = p.Value.Code, status = "failed", message = ex.Message });
                }
            }
            return Results.Ok(result);
        }).RequirePerm(Perm.VoucherPost);
    }

    private static string Acc(string? a, string def) => string.IsNullOrWhiteSpace(a) ? def : a.Trim();

    private static List<int> ParseIds(string csv)
    {
        var ids = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var n) ? n : throw new ErpException("Danh sách đối tượng không hợp lệ.")).Distinct().ToList();
        if (ids.Count == 0) throw new ErpException("Chưa chọn đối tượng.");
        if (ids.Count > 300) throw new ErpException("Tối đa 300 đối tượng một lần in.");
        return ids;
    }

    /// <summary>Đối tượng có cả dư nợ phải thu (131) và dư có phải trả (331).</summary>
    private static async Task<List<OffsetRow>> OffsetRowsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string ar, string ap, int? partnerId)
        => (await conn.QueryAsync<OffsetRow>("""
            with x as (
                select partner_id, case when account like @ar then debit - credit else 0 end as ar, case when account like @ap then credit - debit else 0 end as ap
                from opening_balances where company_id = @companyId and partner_id is not null and (account like @ar or account like @ap)
                union all
                select partner_id, case when account like @ar then debit - credit else 0 end, case when account like @ap then credit - debit else 0 end
                from ledger_entries where company_id = @companyId and partner_id is not null and (account like @ar or account like @ap)
            )
            select p.id as "PartnerId", p.code as "Code", p.name as "Name", sum(x.ar) as "Ar", sum(x.ap) as "Ap"
            from x join partners p on p.id = x.partner_id
            where @partnerId::int is null or p.id = @partnerId
            group by p.id, p.code, p.name having sum(x.ar) > 0 and sum(x.ap) > 0
            order by p.code
            """, new { companyId, ar = ar + "%", ap = ap + "%", partnerId }, tx)).ToList();

    private static async Task<OffsetRow> WithBlockedAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string ap, OffsetRow row)
    {
        var docs = (await DebtSettlementEndpoints.WorkspaceAsync(conn, tx, companyId, ap, row.PartnerId)).Invoices;
        return row with { ApBlocked = docs.Where(x => x.Blocked && x.Remaining > 0).Sum(x => x.Remaining) };
    }

    public sealed record ProvisionDoc(int PartnerId, string PartnerCode, string PartnerName, string DocNo, DateTime DueDate, decimal Remaining, int DaysOverdue,
        string Band, decimal Rate, decimal Provision);

    public sealed record ProvisionPlan(DateTime Date, string Account, decimal Required, decimal Existing, decimal Difference, List<ProvisionDoc> Docs);

    /// <summary>Dự phòng cần có theo tuổi nợ quá hạn của TK 131 đến ngày, so với số dư Có TK dự phòng.</summary>
    private static async Task<ProvisionPlan> ProvisionPlanAsync(IDbConnection conn, int companyId, DateTime date, string provAccount)
    {
        var aging = await DebtEndpoints.AgingAsync(conn, companyId, "131", date, null);
        var docs = aging.Partners.SelectMany(p => p.Docs.Where(d => Provision.Rate(d.DaysOverdue) > 0).Select(d => new ProvisionDoc(p.PartnerId, p.PartnerCode,
                p.PartnerName, d.InvoiceNo is { Length: > 0 } inv && inv != d.DocNo ? $"{d.DocNo} (HĐ {inv})" : d.DocNo, d.DueDate, d.Remaining, d.DaysOverdue,
                Provision.Band(d.DaysOverdue), Provision.Rate(d.DaysOverdue), Provision.Amount(d.Remaining, d.DaysOverdue))))
            .OrderByDescending(d => d.DaysOverdue).ToList();
        var existing = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(credit - debit) from opening_balances where company_id = @companyId and account like @prefix), 0)
                 + coalesce((select sum(credit - debit) from ledger_entries where company_id = @companyId and account like @prefix and posting_date <= @date::date), 0)
            """, new { companyId, prefix = provAccount + "%", date });
        var required = docs.Sum(d => d.Provision);
        return new(date, provAccount, required, existing, required - existing, docs);
    }
}
