using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="InvoiceVoucherId">Chứng từ ghi tăng nợ (hoá đơn bán…); hoặc <paramref name="OpeningInvoiceId"/> — hoá đơn công nợ đầu kỳ.</param>
public sealed record WriteOffItemInput(long? InvoiceVoucherId, int? OpeningInvoiceId, decimal Amount, decimal ProvisionUsed);
public sealed record WriteOffInput(DateTime Date, string? Account, int PartnerId, string? DecisionNo, DateTime? DecisionDate, string? Reason,
    string? ProvisionAccount, string? ExpenseAccount, string? Description, List<WriteOffItemInput>? Items);
public sealed record RecoveryInput(DateTime Date, decimal Amount, string? CashAccount, int? BankAccountId, string? IncomeAccount, string? Description);

/// <summary>
/// Xoá nợ phải thu không có khả năng thu hồi (TT 48/2019 Điều 8): chọn hoá đơn còn nợ → phiếu kế toán Nợ 2293 (bù bằng dự phòng) + Nợ 6426
/// (phần thiếu) / Có TK phải thu, đối trừ đích danh vào hoá đơn; sổ theo dõi khoản đã xoá (tối thiểu 10 năm); thu hồi nợ đã xoá Nợ 111/112 / Có 711.
/// </summary>
public static class BadDebtEndpoints
{
    public sealed record Candidate(int PartnerId, string PartnerCode, string PartnerName, string Kind, long? VoucherId, int? OpeningInvoiceId,
        string DocNo, DateTime DocDate, DateTime DueDate, int DaysOverdue, decimal Remaining, decimal Rate, decimal Provision);

    private static string Acc(string? a, string def) => string.IsNullOrWhiteSpace(a) ? def : a.Trim();

    private static async Task<string> ReceivableAccount(IDbConnection conn, IDbTransaction? tx, int companyId, string? account)
    {
        var acc = Acc(account, "131");
        if (!acc.StartsWith("131") && !acc.StartsWith("136") && !acc.StartsWith("138"))
            throw new ErpException("Chỉ xoá nợ phải thu: TK 131, 136, 138.");
        return await DebtSettlementEndpoints.CheckAccount(conn, tx, companyId, acc);
    }

    private static Task<decimal> CreditBalance(IDbConnection conn, IDbTransaction? tx, int companyId, string prefix, DateTime date)
        => conn.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(credit - debit) from opening_balances where company_id = @companyId and account like @p), 0)
                 + coalesce((select sum(credit - debit) from ledger_entries where company_id = @companyId and account like @p and posting_date <= @date::date), 0)
            """, new { companyId, p = prefix + "%", date = date.Date }, tx);

    /// <summary>Các khoản còn nợ tại ngày (theo tuổi nợ), kèm dự phòng theo thời gian quá hạn để gợi ý phần bù bằng dự phòng.</summary>
    private static async Task<List<Candidate>> CandidatesAsync(IDbConnection conn, int companyId, string account, DateTime date, int? partnerId)
    {
        var aging = await DebtEndpoints.AgingAsync(conn, companyId, account, date, partnerId);
        return aging.Partners.SelectMany(p => p.Docs
                .Where(d => d.Remaining > 0 && (d.Kind == "voucher" || d.Kind == "opening-invoice"))
                .Select(d => new Candidate(p.PartnerId, p.PartnerCode, p.PartnerName, d.Kind, d.VoucherId, d.OpeningId,
                    d.InvoiceNo is { Length: > 0 } inv && inv != d.DocNo ? $"{d.DocNo} (HĐ {inv})" : d.DocNo, d.DocDate, d.DueDate, d.DaysOverdue, d.Remaining,
                    Provision.Rate(d.DaysOverdue), Provision.Amount(d.Remaining, d.DaysOverdue))))
            .OrderBy(c => c.PartnerCode, StringComparer.Ordinal).ThenByDescending(c => c.DaysOverdue).ToList();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/ar/write-offs").RequireAuthorization().CompanyScope();

        g.MapGet("/candidates", async (HttpContext ctx, Db db, DateTime? date, string? account, int? partnerId, string? provisionAccount) =>
        {
            var companyId = ctx.CompanyId();
            var at = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var acc = await ReceivableAccount(conn, null, companyId, account);
            var prov = Acc(provisionAccount, "2293");
            var docs = await CandidatesAsync(conn, companyId, acc, at, partnerId);
            // Khoản quá hạn dưới 6 tháng có trong danh sách nhưng không có dự phòng theo tuổi nợ (vd khách phá sản sớm).
            return Results.Ok(new { date = at, account = acc, provision_account = prov, provision_balance = await CreditBalance(conn, null, companyId, prov, at), docs });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, VoucherService vouchers, WriteOffInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var reason = (i.Reason ?? "").Trim();
            if (reason.Length == 0) throw new ErpException("Nhập lý do xoá nợ (căn cứ TT 48/2019 Điều 8: doanh nghiệp phá sản, giải thể; cá nhân chết, mất tích…).");
            var prov = Acc(i.ProvisionAccount, "2293");
            var exp = Acc(i.ExpenseAccount, "6426");
            if (!prov.StartsWith("229")) throw new ErpException("TK dự phòng phải là 229x (2293).");
            if (!exp.StartsWith("642")) throw new ErpException("TK chi phí phần chưa lập dự phòng phải là 642x (6426).");
            var items = i.Items ?? [];
            if (items.Any(x => (x.InvoiceVoucherId is null) == (x.OpeningInvoiceId is null))) throw new ErpException("Mỗi khoản xoá chọn đúng một hoá đơn.");
            if (items.GroupBy(x => (x.InvoiceVoucherId, x.OpeningInvoiceId)).Any(x => x.Count() > 1)) throw new ErpException("Một hoá đơn chỉ chọn một lần.");
            var date = i.Date.Date;
            if (i.DecisionDate is DateTime dd && dd.Date > date) throw new ErpException("Ngày quyết định xử lý không được sau ngày xoá nợ.");

            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var acc = await ReceivableAccount(conn, tx, companyId, i.Account);
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('settle:' || @companyId || ':' || @p))", new { companyId, p = i.PartnerId }, tx);
            var partner = await conn.QuerySingleOrDefaultAsync<(string Code, string Name)?>(
                "select code, name from partners where id = @id and company_id = @companyId", new { id = i.PartnerId, companyId }, tx)
                ?? throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.", 404);
            var available = await CreditBalance(conn, tx, companyId, prov, date);
            var err = BadDebtRules.Validate(items.Select(x => new WriteOffPart(x.Amount, x.ProvisionUsed)).ToList(), available);
            if (err is not null) throw new ErpException(err);
            var docs = await CandidatesAsync(conn, companyId, acc, date, i.PartnerId);
            var picked = new List<(WriteOffItemInput Item, Candidate Doc)>();
            foreach (var x in items)
            {
                var d = docs.FirstOrDefault(c => x.InvoiceVoucherId is long v ? c.VoucherId == v : c.OpeningInvoiceId == x.OpeningInvoiceId)
                    ?? throw new ErpException($"Hoá đơn đã chọn không còn nợ của {partner.Code} trên TK {acc} tại ngày {date:dd'/'MM'/'yyyy}.");
                if (x.Amount > d.Remaining)
                    throw new ErpException($"{d.DocNo} chỉ còn nợ {FinancialReports.Fmt(d.Remaining)} — không xoá quá số còn nợ.");
                picked.Add((x, d));
            }

            var decision = string.IsNullOrWhiteSpace(i.DecisionNo) ? "" : $" theo quyết định {i.DecisionNo.Trim()}";
            var desc = string.IsNullOrWhiteSpace(i.Description)
                ? $"Xoá nợ phải thu không có khả năng thu hồi {partner.Code} — {partner.Name}{decision}"
                : i.Description.Trim();
            var lines = picked.SelectMany(p => BadDebtRules.Lines(new WriteOffPart(p.Item.Amount, p.Item.ProvisionUsed), acc, prov, exp)
                    .Select(l => new VoucherLineInput(l.Debit, l.Credit, l.Amount,
                        $"Xoá nợ {p.Doc.DocNo}{(l.Debit == prov ? " (bù bằng dự phòng)" : " (phần chưa lập dự phòng)")}", i.PartnerId, null)))
                .ToList();
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, null, i.PartnerId, null, null, null,
                desc, "VND", 1, null, null, 0, true, lines));
            // Phiếu xoá nợ là khoản ghi giảm đích danh của từng hoá đơn đã chọn.
            await DebtSettlementEndpoints.SaveItemsAsync(conn, tx, companyId, userId, acc, i.PartnerId,
                picked.Select(p => new SettlementItem(vid, p.Doc.VoucherId, p.Doc.OpeningInvoiceId, p.Item.Amount)).ToList());
            foreach (var (x, d) in picked)
            {
                await conn.ExecuteAsync("""
                    insert into bad_debt_writeoffs(company_id, voucher_id, account, partner_id, invoice_voucher_id, opening_invoice_id, doc_no, doc_date, due_date,
                        write_off_date, amount, provision_used, decision_no, decision_date, reason, track_until, created_by)
                    values (@companyId, @vid, @acc, @PartnerId, @VoucherId, @OpeningInvoiceId, @DocNo, @DocDate::date, @DueDate::date,
                        @date::date, @Amount, @ProvisionUsed, @decisionNo, @decisionDate::date, @reason, @trackUntil::date, @userId)
                    """, new { companyId, vid, acc, i.PartnerId, d.VoucherId, d.OpeningInvoiceId, d.DocNo, d.DocDate, d.DueDate, date, x.Amount, x.ProvisionUsed,
                        decisionNo = string.IsNullOrWhiteSpace(i.DecisionNo) ? null : i.DecisionNo.Trim(), decisionDate = i.DecisionDate?.Date, reason,
                        trackUntil = BadDebtRules.TrackUntil(date), userId }, tx);
            }
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "write-off", "bad_debt_writeoffs", vid,
                $"{no} {partner.Code}: {FinancialReports.Fmt(items.Sum(x => x.Amount))} (dự phòng {FinancialReports.Fmt(items.Sum(x => x.ProvisionUsed))})");
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, amount = items.Sum(x => x.Amount), provision_used = items.Sum(x => x.ProvisionUsed) });
        }).RequirePerm(Perm.VoucherPost);

        // Sổ theo dõi khoản nợ đã xoá (ngoài bảng): mọi khoản, kèm số đã thu hồi.
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<WriteOffRow>("""
                select w.id as "Id", w.voucher_id as "VoucherId", v.voucher_no as "VoucherNo", w.write_off_date::timestamp as "WriteOffDate", w.account as "Account",
                       w.partner_id as "PartnerId", p.code as "PartnerCode", p.name as "PartnerName", w.doc_no as "DocNo", w.doc_date::timestamp as "DocDate",
                       w.due_date::timestamp as "DueDate", w.amount as "Amount", w.provision_used as "ProvisionUsed", w.decision_no as "DecisionNo",
                       w.decision_date::timestamp as "DecisionDate", w.reason as "Reason", w.track_until::timestamp as "TrackUntil",
                       coalesce((select sum(r.amount) from bad_debt_recoveries r where r.writeoff_id = w.id), 0) as "Recovered"
                from bad_debt_writeoffs w join vouchers v on v.id = w.voucher_id join partners p on p.id = w.partner_id
                where w.company_id = @companyId order by w.write_off_date desc, w.id desc
                """, new { companyId })).ToList();
            var recs = (await conn.QueryAsync<(int Id, int WriteoffId, long VoucherId, string VoucherNo, string VoucherType, DateTime Date, decimal Amount)>("""
                select r.id, r.writeoff_id, r.voucher_id, v.voucher_no, v.voucher_type, r.recovery_date::timestamp, r.amount
                from bad_debt_recoveries r join vouchers v on v.id = r.voucher_id where r.company_id = @companyId order by r.recovery_date, r.id
                """, new { companyId })).ToLookup(r => r.WriteoffId);
            return Results.Ok(rows.Select(w => new
            {
                id = w.Id, voucher_id = w.VoucherId, voucher_no = w.VoucherNo, write_off_date = w.WriteOffDate, account = w.Account, partner_id = w.PartnerId,
                partner_code = w.PartnerCode, partner_name = w.PartnerName, doc_no = w.DocNo, doc_date = w.DocDate, due_date = w.DueDate, amount = w.Amount,
                provision_used = w.ProvisionUsed, expense = w.Amount - w.ProvisionUsed, decision_no = w.DecisionNo, decision_date = w.DecisionDate, reason = w.Reason,
                track_until = w.TrackUntil, recovered = w.Recovered, outstanding = w.Amount - w.Recovered,
                recoveries = recs[w.Id].Select(r => new { id = r.Id, voucher_id = r.VoucherId, voucher_no = r.VoucherNo, voucher_type = r.VoucherType, date = r.Date, amount = r.Amount }),
            }));
        }).RequirePerm(Perm.VoucherView);

        // Thu hồi nợ đã xoá: Nợ 111/112 / Có 711 (thu nhập khác).
        g.MapPost("/{id:int}/recover", async (HttpContext ctx, Db db, VoucherService vouchers, int id, RecoveryInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            if (i.Amount <= 0 || decimal.Round(i.Amount, 0) != i.Amount) throw new ErpException("Số thu hồi phải lớn hơn 0, không có số lẻ.");
            var cash = (i.CashAccount ?? "").Trim();
            if (!cash.StartsWith("111") && !cash.StartsWith("112")) throw new ErpException("TK tiền phải là 111x (tiền mặt) hoặc 112x (ngân hàng).");
            var bank = cash.StartsWith("112");
            if (bank && i.BankAccountId is null) throw new ErpException("Chọn tài khoản ngân hàng.");
            var income = Acc(i.IncomeAccount, "711");
            if (!income.StartsWith("711")) throw new ErpException("Thu hồi nợ đã xoá ghi vào thu nhập khác: TK 711.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var w = await conn.QuerySingleOrDefaultAsync<(int PartnerId, string DocNo, DateTime Date, decimal Amount, string Code, string Name)?>("""
                select w.partner_id, w.doc_no, w.write_off_date::timestamp, w.amount, p.code, p.name
                from bad_debt_writeoffs w join partners p on p.id = w.partner_id where w.id = @id and w.company_id = @companyId for update of w
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy khoản nợ đã xoá.", 404);
            if (i.Date.Date < w.Date) throw new ErpException($"Ngày thu hồi không được trước ngày xoá nợ ({w.Date:dd'/'MM'/'yyyy}).");
            var recovered = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(amount), 0) from bad_debt_recoveries where writeoff_id = @id", new { id }, tx);
            if (i.Amount > w.Amount - recovered)
                throw new ErpException($"Khoản {w.DocNo} chỉ còn {FinancialReports.Fmt(w.Amount - recovered)} chưa thu hồi.");
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Thu hồi nợ đã xoá {w.DocNo} — {w.Code} {w.Name}" : i.Description.Trim();
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(bank ? "BC" : "PT", null, i.Date.Date, null, w.PartnerId,
                null, null, null, desc, "VND", 1, bank ? i.BankAccountId : null, cash, 0, true, [new(cash, income, i.Amount, desc, w.PartnerId, null)]));
            await conn.ExecuteAsync("""
                insert into bad_debt_recoveries(company_id, writeoff_id, voucher_id, recovery_date, amount, created_by)
                values (@companyId, @id, @vid, @date::date, @Amount, @userId)
                """, new { companyId, id, vid, date = i.Date.Date, i.Amount, userId }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "recover", "bad_debt_writeoffs", id, $"{no}: {FinancialReports.Fmt(i.Amount)}");
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no });
        }).RequirePerm(Perm.VoucherPost);

        // Huỷ một lần thu hồi: xoá phiếu thu / báo có.
        g.MapDelete("/recoveries/{rid:int}", async (HttpContext ctx, Db db, int rid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var vid = await conn.ExecuteScalarAsync<long?>("delete from bad_debt_recoveries where id = @rid and company_id = @companyId returning voucher_id",
                new { rid, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần thu hồi.", 404);
            await VoucherService.DeleteInTxAsync(conn, tx, companyId, ctx.UserId(), vid);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.VoucherPost);

        // Huỷ xoá nợ: xoá phiếu xoá nợ (mọi khoản cùng phiếu) và đối trừ; nợ trở lại hoá đơn.
        g.MapDelete("/voucher/{vid:long}", async (HttpContext ctx, Db db, long vid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var ids = (await conn.QueryAsync<int>("select id from bad_debt_writeoffs where voucher_id = @vid and company_id = @companyId for update",
                new { vid, companyId }, tx)).ToArray();
            if (ids.Length == 0) throw new ErpException("Không tìm thấy phiếu xoá nợ.", 404);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from bad_debt_recoveries where writeoff_id = any(@ids))", new { ids }, tx))
                throw new ErpException("Khoản nợ của phiếu này đã có thu hồi — huỷ các lần thu hồi trước.");
            await conn.ExecuteAsync("delete from bad_debt_writeoffs where voucher_id = @vid", new { vid }, tx);
            await VoucherService.DeleteInTxAsync(conn, tx, companyId, ctx.UserId(), vid);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.VoucherPost);
    }

    private sealed record WriteOffRow(int Id, long VoucherId, string VoucherNo, DateTime WriteOffDate, string Account, int PartnerId, string PartnerCode,
        string PartnerName, string DocNo, DateTime? DocDate, DateTime? DueDate, decimal Amount, decimal ProvisionUsed, string? DecisionNo, DateTime? DecisionDate,
        string Reason, DateTime TrackUntil, decimal Recovered);
}
