using System.Data;
using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PaymentOrderInput(int BankAccountId, DateTime ExecutionDate, long[]? VoucherIds);

/// <summary>
/// Lệnh chi gửi ngân hàng (ISO 20022 pain.001.001.03): chọn giấy báo nợ / chứng từ chi tiền gửi của một tài khoản ngân hàng (ghi Có TK tiền gửi, có người
/// nhận với số tài khoản trong danh mục đối tượng) → tệp XML nộp lên ngân hàng điện tử. EndToEndId = số chứng từ; sao kê camt trả lại số này thì
/// Đối chiếu ngân hàng tự khớp đúng chứng từ. Mỗi lần xuất lưu lại (tải lại được); chứng từ đã xuất vẫn chọn lại được (báo đã xuất).
/// </summary>
public static class PaymentOrderEndpoints
{
    private sealed record BankRow(int Id, string Code, string AccountNo, string BankName, string GlAccount, string Currency, int Decimals);

    private sealed record Candidate(long VoucherId, string VoucherType, string VoucherNo, DateTime VoucherDate, string Status, string? Description,
        int? PartnerId, string? PartnerCode, string? PartnerName, string? PartnerBankAccount, string? PartnerBankName, decimal Amount, string Currency,
        string? LastMsgId, DateTime? LastExported);

    private static async Task<BankRow> BankAsync(IDbConnection conn, int companyId, int id, IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<BankRow>("""
            select b.id as "Id", b.code as "Code", b.account_no as "AccountNo", b.bank_name as "BankName", b.gl_account as "GlAccount",
                   trim(c.code) as "Currency", c.decimals::int as "Decimals"
            from bank_accounts b join currencies c on c.code = b.currency
            where b.company_id = @companyId and b.id = @id and c.kind not in ('gold')
            """, new { companyId, id }, tx) ?? throw new ErpException("Không tìm thấy tài khoản ngân hàng (tiền gửi VNĐ / ngoại tệ).", 404);

    /// <summary>Chứng từ chi từ tài khoản ngân hàng (ghi tài khoản này, Có TK tiền gửi của nó, cùng loại tiền) trong khoảng ngày / theo danh sách id.</summary>
    private static async Task<List<Candidate>> CandidatesAsync(IDbConnection conn, int companyId, BankRow b, DateTime? from, DateTime? to, long[]? ids,
        IDbTransaction? tx = null)
        => (await conn.QueryAsync<Candidate>("""
            select v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   v.status as "Status", v.description as "Description", p.id as "PartnerId", p.code as "PartnerCode",
                   coalesce(nullif(trim(v.partner_name), ''), p.name) as "PartnerName", nullif(trim(p.bank_account_no), '') as "PartnerBankAccount",
                   nullif(trim(p.bank_name), '') as "PartnerBankName", x.amount as "Amount", trim(v.currency) as "Currency",
                   o.msg_id as "LastMsgId", o.created_at::timestamp as "LastExported"
            from vouchers v
            cross join lateral (select coalesce(sum(case when l.credit_account = @gl then l.amount else 0 end), 0)
                                     - coalesce(sum(case when l.debit_account = @gl then l.amount else 0 end), 0) as amount,
                                       min(l.partner_id) as line_partner
                                from voucher_lines l where l.voucher_id = v.id) x
            left join partners p on p.id = coalesce(v.partner_id, x.line_partner)
            left join lateral (select po.msg_id, po.created_at from payment_order_items i join payment_orders po on po.id = i.order_id
                               where i.voucher_id = v.id order by po.id desc limit 1) o on true
            where v.company_id = @companyId and v.bank_account_id = @bankId and trim(v.currency) = @currency and x.amount > 0
              and (@ids::bigint[] is null or v.id = any(@ids))
              and (@ids::bigint[] is not null or v.voucher_date between @from::date and @to::date)
            order by v.voucher_date, v.voucher_no
            """, new { companyId, bankId = b.Id, gl = b.GlAccount, currency = b.Currency, from, to, ids }, tx)).ToList();

    private static Pain001.Credit Credit(Candidate c)
        => new(c.VoucherNo, c.Amount, c.PartnerName ?? "", c.PartnerBankAccount ?? "", c.PartnerBankName, null, $"{c.VoucherNo} {c.Description}");

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/payment-orders").RequireAuthorization().CompanyScope();

        g.MapGet("/candidates", async (HttpContext ctx, Db db, int bankAccountId, DateTime from, DateTime to) =>
        {
            if (from > to) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var b = await BankAsync(conn, ctx.CompanyId(), bankAccountId);
            var rows = await CandidatesAsync(conn, ctx.CompanyId(), b, from.Date, to.Date, null);
            return Results.Ok(new
            {
                bank = new { id = b.Id, code = b.Code, account_no = b.AccountNo, bank_name = b.BankName, currency = b.Currency, decimals = b.Decimals },
                rows = rows.Select(r => new
                {
                    voucher_id = r.VoucherId, voucher_type = r.VoucherType, voucher_no = r.VoucherNo, voucher_date = r.VoucherDate, status = r.Status,
                    description = r.Description, partner_code = r.PartnerCode, partner_name = r.PartnerName, partner_bank_account = r.PartnerBankAccount,
                    partner_bank_name = r.PartnerBankName, amount = r.Amount, last_msg_id = r.LastMsgId, last_exported = r.LastExported,
                    problem = Pain001.Problem(Credit(r), b.Decimals),
                }),
            });
        }).RequirePerm(Perm.VoucherView);

        // Xuất tệp lệnh chi: lưu lần xuất (MsgId duy nhất theo đơn vị) + từng chứng từ, trả tệp XML.
        g.MapPost("/export", async (HttpContext ctx, Db db, PaymentOrderInput i) =>
        {
            var ids = (i.VoucherIds ?? []).Distinct().ToArray();
            if (ids.Length == 0) throw new ErpException("Chưa chọn chứng từ nào.");
            if (ids.Length > 2000) throw new ErpException("Tối đa 2.000 chứng từ một lệnh chi.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var b = await BankAsync(conn, companyId, i.BankAccountId, tx);
            if (string.IsNullOrWhiteSpace(Pain001.Account(b.AccountNo))) throw new ErpException($"Tài khoản ngân hàng {b.Code} chưa có số tài khoản.");
            var rows = await CandidatesAsync(conn, companyId, b, null, null, ids, tx);
            if (rows.Count != ids.Length)
                throw new ErpException("Có chứng từ không chi từ tài khoản ngân hàng này (phải ghi tài khoản ngân hàng, Có TK tiền gửi, cùng loại tiền).");
            var bad = rows.Select(r => (r, p: Pain001.Problem(Credit(r), b.Decimals))).Where(x => x.p is not null).ToList();
            if (bad.Count > 0)
                throw new ErpException("Chưa xuất được: " + string.Join("; ", bad.Take(5).Select(x => $"{x.r.VoucherNo} — {x.p}")) + (bad.Count > 5 ? $"; … ({bad.Count} chứng từ)" : "") + ".");
            var company = await conn.QuerySingleAsync<(string Name, string? TaxCode)>(
                "select name, nullif(trim(tax_code), '') from companies where id = @companyId", new { companyId }, tx);
            var now = DateTime.Now;
            var seq = await conn.ExecuteScalarAsync<int>("select count(*) + 1 from payment_orders where company_id = @companyId and created_at::date = current_date",
                new { companyId }, tx);
            var msgId = $"PO{companyId}-{now:yyyyMMddHHmmss}-{seq}";
            var credits = rows.Select(Credit).ToList();
            var xml = Pain001.Build(msgId, now, i.ExecutionDate.Date, new Pain001.Debtor(company.Name, company.TaxCode, b.AccountNo, b.BankName, null, b.Currency),
                credits, b.Decimals);
            var oid = await conn.ExecuteScalarAsync<int>("""
                insert into payment_orders(company_id, bank_account_id, msg_id, execution_date, tx_count, total, xml, created_by)
                values (@companyId, @bankId, @msgId, @exec::date, @n, @total, @xml, @u) returning id
                """, new { companyId, bankId = b.Id, msgId, exec = i.ExecutionDate.Date, n = rows.Count, total = rows.Sum(r => r.Amount), xml, u = ctx.UserId() }, tx);
            foreach (var r in rows)
                await conn.ExecuteAsync("insert into payment_order_items(order_id, voucher_id, end_to_end_id, amount) values (@oid, @VoucherId, @VoucherNo, @Amount)",
                    new { oid, r.VoucherId, r.VoucherNo, r.Amount }, tx);
            var again = rows.Count(r => r.LastMsgId is not null);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "export", "payment-order", oid,
                $"{b.Code} {msgId}: {rows.Count} chứng từ, {rows.Sum(r => r.Amount):0.##} {b.Currency}" + (again > 0 ? $" ({again} chứng từ đã xuất trước đó)" : ""));
            await tx.CommitAsync();
            ctx.Response.Headers["X-Msg-Id"] = msgId;
            return Results.File(new UTF8Encoding(false).GetBytes(xml), "application/xml", $"{msgId}.xml");
        }).RequirePerm(Perm.VoucherPost);

        g.MapGet("", async (HttpContext ctx, Db db, int? bankAccountId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select o.id, o.msg_id, o.execution_date::timestamp as execution_date, o.tx_count, o.total, o.created_at, u.username as created_by,
                       b.code as bank_code, trim(b.currency) as currency,
                       (select count(*) from payment_order_items i join bank_statement_lines l on l.voucher_id = i.voucher_id where i.order_id = o.id) as matched
                from payment_orders o join bank_accounts b on b.id = o.bank_account_id left join users u on u.id = o.created_by
                where o.company_id = @companyId and (@bankAccountId::int is null or o.bank_account_id = @bankAccountId)
                order by o.id desc limit 200
                """, new { companyId = ctx.CompanyId(), bankAccountId }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/xml", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var o = await conn.QuerySingleOrDefaultAsync<(string MsgId, string Xml)?>(
                "select msg_id, xml from payment_orders where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy lệnh chi.", 404);
            return Results.File(new UTF8Encoding(false).GetBytes(o.Xml), "application/xml", $"{o.MsgId}.xml");
        }).RequirePerm(Perm.VoucherView);
    }
}
