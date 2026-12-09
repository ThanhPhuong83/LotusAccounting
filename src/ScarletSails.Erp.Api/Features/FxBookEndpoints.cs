using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="To">null = đến chứng từ cuối cùng.</param>
/// <param name="Apply">false = xem trước (tính trong giao dịch rồi huỷ).</param>
public sealed record FxBookRecalcInput(DateTime From, DateTime? To, bool Apply);

/// <summary>
/// Tính lại tỷ giá ghi sổ (đơn vị dùng tuỳ chọn "book"): sửa / xoá / thêm chứng từ ngoại tệ cũ làm đổi số dư → tỷ giá ghi sổ của các chứng từ sau nó
/// không còn đúng. Chạy lần lượt các chứng từ ngoại tệ từ ngày chọn theo thứ tự ngày hạch toán, tính lại VND các vế theo tỷ giá ghi sổ và dòng chênh lệch
/// 515 / 635 (cùng cách lúc lưu), ghi lại sổ cái chứng từ đã ghi sổ.
/// </summary>
public static class FxBookEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/fx-book").RequireAuthorization().CompanyScope();
        g.MapPost("/recalc", async (HttpContext ctx, Db db, FxBookRecalcInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await RecalcAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), i.From.Date, i.To?.Date, i.Apply);
            if (i.Apply) await tx.CommitAsync();
            else await tx.RollbackAsync();
            return Results.Ok(r);
        }).RequirePerm(Perm.VoucherPost);
    }

    public sealed record Change(long VoucherId, string VoucherType, string VoucherNo, DateTime PostingDate, string Currency, string Status,
        decimal OldNet, decimal NewNet, decimal OldVnd, decimal NewVnd);

    public sealed record Skip(long VoucherId, string VoucherType, string VoucherNo, DateTime PostingDate, string Reason);

    public sealed record Result(DateTime From, DateTime? To, bool Apply, int Checked, List<Change> Changed, List<Skip> Skipped, List<string> Revaluations);

    private sealed record Cand(long Id, string VoucherType, string VoucherNo, DateTime PostingDate, string Currency, decimal ExchangeRate, string Status, bool Reversal,
        bool Reversed);

    private sealed record LineRow(long Id, int LineNo, string DebitAccount, string CreditAccount, decimal Amount, decimal AmountVnd, string? Description,
        int? PartnerId, int? JobId, decimal? VatRate, decimal? VatBase, bool CreditJobSplit, int? CreditJobId, int? LoanId, bool FxAdjust, string? FxContra,
        decimal? FxBaseVnd);

    internal static async Task<Result> RecalcAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, DateTime from, DateTime? to, bool apply)
    {
        if ((await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode != "book")
            throw new ErpException("Đơn vị đang dùng tỷ giá giao dịch (Tuỳ chọn đơn vị › Ngoại tệ) — không có gì để tính lại.");
        if (to is DateTime t && t < from) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('fxbook:' || @companyId))", new { companyId }, tx);

        var system = VoucherTypes.All.Where(x => x.System).Select(x => x.Code).ToArray();
        var cands = (await conn.QueryAsync<Cand>("""
            select v.id as "Id", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.posting_date::timestamp as "PostingDate",
                   trim(v.currency) as "Currency", v.exchange_rate as "ExchangeRate", v.status as "Status", v.reversal_of is not null as "Reversal",
                   exists(select 1 from vouchers r where r.reversal_of = v.id) as "Reversed"
            from vouchers v
            where v.company_id = @companyId and trim(v.currency) <> 'VND' and v.posting_date >= @from::date
              and (@to::date is null or v.posting_date <= @to::date) and v.voucher_type <> all(@system)
            order by v.posting_date, v.voucher_date, v.id
            """, new { companyId, from, to, system }, tx)).ToList();
        var locked = (await conn.QueryAsync<(int Year, int Month)>(
            "select year, month from fiscal_periods where company_id = @companyId and is_locked", new { companyId }, tx)).ToHashSet();

        var changed = new List<Change>();
        var skipped = new List<Skip>();
        var checkedCount = 0;
        foreach (var v in cands)
        {
            var rows = (await conn.QueryAsync<LineRow>("""
                select id as "Id", line_no as "LineNo", debit_account as "DebitAccount", credit_account as "CreditAccount", amount as "Amount",
                       amount_vnd as "AmountVnd", description as "Description", partner_id as "PartnerId", job_id as "JobId", vat_rate as "VatRate",
                       vat_base as "VatBase", credit_job_split as "CreditJobSplit", credit_job_id as "CreditJobId", loan_id as "LoanId",
                       fx_adjust as "FxAdjust", fx_contra as "FxContra", fx_base_vnd as "FxBaseVnd"
                from voucher_lines where voucher_id = @Id order by line_no
                """, new { v.Id }, tx)).ToList();
            var mains = rows.Where(r => !r.FxAdjust).ToList();
            var oldAdj = rows.Where(r => r.FxAdjust).Select(r => new FxBookRules.AdjustLine(r.DebitAccount, r.CreditAccount, r.AmountVnd, r.PartnerId)).ToList();
            if (oldAdj.Count == 0 && !mains.Any(r => r.Amount != 0 && FxBookRules.Touches(r.DebitAccount, r.CreditAccount))) continue;
            checkedCount++;
            if (v.Reversal || v.Reversed)
            {
                skipped.Add(new(v.Id, v.VoucherType, v.VoucherNo, v.PostingDate, v.Reversal
                    ? "Bút toán huỷ — giữ đúng số của chứng từ gốc"
                    : "Đã lập bút toán huỷ — giữ nguyên để hai chứng từ khớp nhau"));
                continue;
            }

            var hasAdj = oldAdj.Count > 0;
            var input = mains.Select(r => new NormalizedLine(r.LineNo, r.DebitAccount, r.CreditAccount, r.Amount,
                r.Amount == 0 ? r.AmountVnd : FxBookRules.BaseVnd(r.AmountVnd, r.FxBaseVnd, hasAdj, r.Amount, v.ExchangeRate),
                r.Description, r.PartnerId, r.JobId, r.VatRate, r.VatBase, r.CreditJobSplit, r.CreditJobId, r.LoanId)).ToList();
            var result = await VoucherService.ApplyBookRatesAsync(conn, tx, companyId, v.Id, v.Currency, v.PostingDate, input);
            var newMains = result.Where(l => !l.FxAdjust).ToList();
            var newAdj = result.Where(l => l.FxAdjust).ToList();
            var newAdjKeys = newAdj.Select(l => new FxBookRules.AdjustLine(l.DebitAccount, l.CreditAccount, l.AmountVnd, l.PartnerId)).ToList();

            // VND gốc lưu lại cho lần tính sau (kể cả khi số không đổi).
            foreach (var (r, n) in mains.Zip(newMains))
                if (r.Amount != 0 && r.FxBaseVnd != n.FxBaseVnd)
                    await conn.ExecuteAsync("update voucher_lines set fx_base_vnd = @b where id = @Id", new { b = n.FxBaseVnd, r.Id }, tx);

            var same = mains.Zip(newMains).All(p => p.First.AmountVnd == p.Second.AmountVnd) && FxBookRules.SameAdjusts(oldAdj, newAdjKeys);
            if (same) continue;
            if (locked.Contains((v.PostingDate.Year, v.PostingDate.Month)))
                throw new ErpException($"Chứng từ {v.VoucherNo} ngày {v.PostingDate:dd'/'MM'/'yyyy} cần tính lại nhưng kỳ {v.PostingDate:MM'/'yyyy} đã khoá sổ — "
                    + "mở khoá kỳ hoặc tính lại từ ngày sau kỳ khoá sổ.");

            foreach (var (r, n) in mains.Zip(newMains))
                if (r.AmountVnd != n.AmountVnd)
                    await conn.ExecuteAsync("update voucher_lines set amount_vnd = @AmountVnd where id = @Id", new { n.AmountVnd, r.Id }, tx);
            await conn.ExecuteAsync("delete from ledger_entries where voucher_id = @Id", new { v.Id }, tx);
            await conn.ExecuteAsync("delete from voucher_lines where voucher_id = @Id and fx_adjust", new { v.Id }, tx);
            var lineNo = mains.Count == 0 ? 0 : mains.Max(r => r.LineNo);
            foreach (var a in newAdj)
                await conn.ExecuteAsync("""
                    insert into voucher_lines(voucher_id, line_no, debit_account, credit_account, amount, amount_vnd, description, partner_id, job_id,
                                              loan_id, fx_adjust, fx_contra)
                    values (@Id, @no, @DebitAccount, @CreditAccount, 0, @AmountVnd, @Description, @PartnerId, @JobId, @LoanId, true, @FxContra)
                    """, new { v.Id, no = ++lineNo, a.DebitAccount, a.CreditAccount, a.AmountVnd, a.Description, a.PartnerId, a.JobId, a.LoanId, a.FxContra }, tx);
            if (v.Status == "posted") await VoucherService.WriteLedger(conn, tx, v.Id);
            // Chứng từ tiền / tổng hợp: tổng VND theo các dòng chính (như lúc lưu); chứng từ mua, bán giữ tổng theo dòng hàng.
            if (!TradeTypes.IsTrade(v.VoucherType))
                await conn.ExecuteAsync("""
                    update vouchers set total_amount_vnd = (select coalesce(sum(amount_vnd), 0) from voucher_lines where voucher_id = @Id and not fx_adjust)
                    where id = @Id
                    """, new { v.Id }, tx);
            await conn.ExecuteAsync("update vouchers set updated_by = @userId, updated_at = now() where id = @Id", new { userId, v.Id }, tx);
            var oldNet = FxBookRules.Net(oldAdj);
            var newNet = FxBookRules.Net(newAdjKeys);
            changed.Add(new(v.Id, v.VoucherType, v.VoucherNo, v.PostingDate, v.Currency, v.Status, oldNet, newNet,
                mains.Sum(r => r.AmountVnd), newMains.Sum(l => l.AmountVnd)));
            await Audit.WriteAsync(conn, tx, companyId, userId, "fx-book-recalc", "voucher", v.Id,
                $"{v.VoucherType} {v.VoucherNo}: chênh lệch {oldNet:0} → {newNet:0}");
        }

        // Đánh giá tỷ giá cuối kỳ đã lập trong khoảng tính lại: lập trên số dư cũ → nhắc chạy lại.
        var reval = (await conn.QueryAsync<DateTime>("""
            select distinct date_trunc('month', posting_date)::timestamp from vouchers
            where company_id = @companyId and voucher_type = 'TG' and posting_date >= @from::date and (@to::date is null or posting_date <= @to::date)
            order by 1
            """, new { companyId, from, to }, tx)).Select(d => d.ToString("MM'/'yyyy", CultureInfo.InvariantCulture)).ToList();
        if (apply && changed.Count > 0)
            await Audit.WriteAsync(conn, tx, companyId, userId, "fx-book-recalc", "company", companyId,
                $"Tính lại tỷ giá ghi sổ từ {from:dd'/'MM'/'yyyy}: {changed.Count}/{checkedCount} chứng từ thay đổi");
        return new Result(from, to, apply, checkedCount, changed, skipped, changed.Count > 0 ? reval : []);
    }
}
