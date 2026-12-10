using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="To">null = đến chứng từ cuối cùng.</param>
/// <param name="Apply">false = xem trước (tính trong giao dịch rồi huỷ).</param>
/// <param name="Currency">null = mọi loại tiền; có = chỉ chứng từ loại tiền đó (các loại tiền độc lập — số dư theo tài khoản + loại tiền).</param>
public sealed record FxBookRecalcInput(DateTime From, DateTime? To, bool Apply, string? Currency = null);

/// <summary>
/// Tính lại tỷ giá ghi sổ (đơn vị dùng tuỳ chọn "book"): sửa / xoá / thêm chứng từ ngoại tệ cũ làm đổi số dư → tỷ giá ghi sổ của các chứng từ sau nó
/// không còn đúng. Chạy lần lượt các chứng từ ngoại tệ từ ngày chọn theo thứ tự ngày hạch toán, tính lại VND các vế theo tỷ giá ghi sổ và dòng chênh lệch
/// 515 / 635 (cùng cách lúc lưu), ghi lại sổ cái chứng từ đã ghi sổ. Chứng từ đã huỷ: tính lại như thường rồi bút toán huỷ sao lại đúng số mới (đảo Nợ / Có).
/// "Cần tính lại từ ngày" lưu riêng từng loại tiền (fx_book_dirty, 083; fx_book_state.dirty_from = ngày sớm nhất) — xoá khi đã tính lại phủ ngày đó.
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
            // Xem trước: phần tính chạy trong savepoint rồi huỷ (trong RecalcAsync); giao dịch vẫn commit để ghi trạng thái "cần tính lại".
            var r = await RecalcAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), i.From.Date, i.To?.Date, i.Apply,
                string.IsNullOrWhiteSpace(i.Currency) ? null : i.Currency.Trim().ToUpperInvariant());
            await tx.CommitAsync();
            return Results.Ok(r);
        }).RequirePerm(Perm.VoucherPost);

        g.MapGet("/state", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var mode = (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode;
            var s = await conn.QuerySingleOrDefaultAsync<(DateTime? Dirty, DateTime? At, string? By)>("""
                select f.dirty_from::timestamp, f.recalc_at, u.full_name
                from fx_book_state f left join users u on u.id = f.recalc_by where f.company_id = @companyId
                """, new { companyId });
            var cur = mode == "book" ? await DirtyAsync(conn, null, companyId) : [];
            return Results.Ok(new { mode, dirty_from = mode == "book" ? s.Dirty : null, recalc_at = s.At, recalc_by_name = s.By,
                currencies = cur.Select(c => new { currency = c.Currency, dirty_from = c.DirtyFrom }) });
        }).RequirePerm(Perm.VoucherView);
    }

    /// <summary>Dấu "cần tính lại" từng loại tiền (loại tiền có dấu, theo ngày rồi mã).</summary>
    public sealed record CurrencyDirty(string Currency, DateTime? DirtyFrom, long Seq);

    internal static async Task<List<CurrencyDirty>> DirtyAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int companyId, bool all = false)
        => (await conn.QueryAsync<CurrencyDirty>($"""
            select currency as "Currency", dirty_from::timestamp as "DirtyFrom", conc_seq as "Seq" from fx_book_dirty
            where company_id = @companyId {(all ? "" : "and dirty_from is not null")} order by dirty_from, currency
            """, new { companyId }, tx)).ToList();

    /// <summary>
    /// Đã tính lại [from .. to] loại tiền <paramref name="currency"/> (null = mọi loại; vẫn giữ khoá phiên tính): dấu "cần tính lại" lúc bắt đầu
    /// (<paramref name="seen"/>) của loại tiền đó nằm trong khoảng thì chuyển sang sau khoảng (hoặc xoá). Có chứng từ loại tiền đó đổi trong lúc tính
    /// (conc_seq khác lúc bắt đầu) → dấu không muộn hơn ngày đổi sớm nhất. Loại tiền khác giữ nguyên. Trả ngày đổi sớm nhất (null = không có).
    /// </summary>
    private static async Task<DateTime?> ClearDirtyAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, List<CurrencyDirty> seen,
        string? currency, DateTime from, DateTime? to)
    {
        await conn.ExecuteAsync("insert into fx_book_state(company_id) values (@companyId) on conflict do nothing", new { companyId }, tx);
        await conn.ExecuteAsync("select 1 from fx_book_state where company_id = @companyId for update", new { companyId }, tx);
        var now = (await conn.QueryAsync<CurrencyDirty>("""
            select currency as "Currency", dirty_from::timestamp as "DirtyFrom", conc_seq as "Seq" from fx_book_dirty
            where company_id = @companyId and (@currency::text is null or currency = @currency) for update
            """, new { companyId, currency }, tx)).ToList();
        DateTime? changedFrom = null;
        foreach (var c in now)
        {
            var before = seen.FirstOrDefault(x => x.Currency == c.Currency);
            var concFrom = await conn.ExecuteScalarAsync<DateTime?>(
                "select conc_from::timestamp from fx_book_dirty where company_id = @companyId and currency = @cur", new { companyId, cur = c.Currency }, tx);
            var changed = c.Seq != (before?.Seq ?? 0) ? concFrom : null;
            if (changed is DateTime cf && (changedFrom is null || cf < changedFrom)) changedFrom = cf;
            var next = CloseCheckRules.WithConcurrent(FxBookRules.DirtyAfterRecalc(before?.DirtyFrom, from, to), changed);
            await conn.ExecuteAsync("""
                update fx_book_dirty set dirty_from = @next::date, conc_from = null where company_id = @companyId and currency = @cur
                """, new { companyId, cur = c.Currency, next }, tx);
        }
        await conn.ExecuteAsync("delete from fx_book_dirty where company_id = @companyId and dirty_from is null", new { companyId }, tx);
        await conn.ExecuteAsync("""
            update fx_book_state set dirty_from = (select min(dirty_from) from fx_book_dirty d where d.company_id = @companyId),
                   recalc_at = now(), recalc_by = @userId, conc_from = null
            where company_id = @companyId
            """, new { companyId, userId }, tx);
        return changedFrom;
    }

    public sealed record Change(long VoucherId, string VoucherType, string VoucherNo, DateTime PostingDate, string Currency, string Status,
        decimal OldNet, decimal NewNet, decimal OldVnd, decimal NewVnd);

    public sealed record Skip(long VoucherId, string VoucherType, string VoucherNo, DateTime PostingDate, string Reason);

    /// <param name="DirtyFrom">"Cần tính lại từ ngày" trước lần tính này.</param>
    /// <param name="ChangedFrom">Có chứng từ ngoại tệ đổi trong lúc đang tính (từ ngày này) — kết quả có thể chưa gồm chúng, dấu "cần tính lại" giữ lại.</param>
    public sealed record Result(DateTime From, DateTime? To, bool Apply, int Checked, List<Change> Changed, List<Skip> Skipped, List<string> Revaluations,
        DateTime? DirtyFrom, DateTime? ChangedFrom = null, string? Currency = null);

    private sealed record Cand(long Id, string VoucherType, string VoucherNo, DateTime PostingDate, string Currency, decimal ExchangeRate, string Status,
        long? ReversalOf, long? ReversalId);

    private sealed record LineRow(long Id, int LineNo, string DebitAccount, string CreditAccount, decimal Amount, decimal AmountVnd, string? Description,
        int? PartnerId, int? JobId, decimal? VatRate, decimal? VatBase, bool CreditJobSplit, int? CreditJobId, int? LoanId, bool FxAdjust, string? FxContra,
        decimal? FxBaseVnd);

    internal static async Task<Result> RecalcAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, DateTime from, DateTime? to, bool apply,
        string? currency = null)
    {
        if ((await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode != "book")
            throw new ErpException("Đơn vị đang dùng tỷ giá giao dịch (Tuỳ chọn đơn vị › Ngoại tệ) — không có gì để tính lại.");
        if (to is DateTime t && t < from) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        // Một phiên tính mỗi đơn vị; chứng từ ngoại tệ lưu trong lúc tính được ghi nhận (077) để không bị xoá dấu "cần tính lại".
        await RecalcLock.AcquireAsync(conn, tx, RecalcLock.FxBook, companyId,
            "Đang có người tính lại tỷ giá ghi sổ của đơn vị này — chờ tính xong rồi thử lại.");
        // Dấu từng loại tiền lúc bắt đầu (cả dòng chỉ còn conc_seq) — so lúc xoá dấu để biết có thay đổi đồng thời.
        var seen = (await DirtyAsync(conn, tx, companyId, all: true)).Where(c => currency is null || c.Currency == currency).ToList();
        var dirtyFrom = seen.Where(c => c.DirtyFrom is not null).Min(c => c.DirtyFrom);
        // Xem trước: tính trong savepoint rồi huỷ — khoá phiên tính vẫn giữ đến lúc ghi trạng thái.
        if (!apply) await tx.SaveAsync("fx_preview");
        // Sổ cái ghi lại trong lần tính này không đánh dấu "cần tính lại" (trigger 072); huỷ savepoint thì thiết lập cũng huỷ theo.
        await conn.ExecuteAsync("select set_config('erp.fx_recalc', 'on', true)", transaction: tx);

        var system = VoucherTypes.All.Where(x => x.System).Select(x => x.Code).ToArray();
        var cands = (await conn.QueryAsync<Cand>("""
            select v.id as "Id", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.posting_date::timestamp as "PostingDate",
                   trim(v.currency) as "Currency", v.exchange_rate as "ExchangeRate", v.status as "Status", v.reversal_of as "ReversalOf",
                   (select r.id from vouchers r where r.reversal_of = v.id) as "ReversalId"
            from vouchers v
            where v.company_id = @companyId and trim(v.currency) <> 'VND' and v.posting_date >= @from::date
              and (@to::date is null or v.posting_date <= @to::date) and v.voucher_type <> all(@system)
              and (@currency::text is null or trim(v.currency) = @currency)
            order by v.posting_date, v.voucher_date, v.id
            """, new { companyId, from, to, system, currency }, tx)).ToList();
        var locked = (await conn.QueryAsync<(int Year, int Month)>(
            "select year, month from fiscal_periods where company_id = @companyId and is_locked", new { companyId }, tx)).ToHashSet();

        var changed = new List<Change>();
        var skipped = new List<Skip>();
        var checkedCount = 0;
        var mirrored = new HashSet<long>();

        async Task<List<LineRow>> LinesOf(long id) => (await conn.QueryAsync<LineRow>("""
            select id as "Id", line_no as "LineNo", debit_account as "DebitAccount", credit_account as "CreditAccount", amount as "Amount",
                   amount_vnd as "AmountVnd", description as "Description", partner_id as "PartnerId", job_id as "JobId", vat_rate as "VatRate",
                   vat_base as "VatBase", credit_job_split as "CreditJobSplit", credit_job_id as "CreditJobId", loan_id as "LoanId",
                   fx_adjust as "FxAdjust", fx_contra as "FxContra", fx_base_vnd as "FxBaseVnd"
            from voucher_lines where voucher_id = @id order by line_no
            """, new { id }, tx)).ToList();

        // Bút toán huỷ: sao lại đúng VND các dòng của chứng từ gốc (đảo Nợ / Có, kể cả dòng chênh lệch) — hai chứng từ luôn triệt tiêu nhau.
        async Task MirrorAsync(long reversalId, long originalId)
        {
            if (!mirrored.Add(reversalId)) return;
            checkedCount++;
            var r = await conn.QuerySingleAsync<(string Type, string No, DateTime PostingDate, string Currency, string Status)>(
                "select voucher_type, voucher_no, posting_date::timestamp, trim(currency), status from vouchers where id = @reversalId", new { reversalId }, tx);
            var orig = await LinesOf(originalId);
            var rev = await LinesOf(reversalId);
            var oMains = orig.Where(l => !l.FxAdjust).ToList();
            var rMains = rev.Where(l => !l.FxAdjust).ToList();
            if (oMains.Count != rMains.Count || oMains.Zip(rMains).Any(p => p.First.DebitAccount != p.Second.CreditAccount
                    || p.First.CreditAccount != p.Second.DebitAccount || p.First.Amount != p.Second.Amount))
            {
                skipped.Add(new(reversalId, r.Type, r.No, r.PostingDate, "Bút toán huỷ đã bị sửa, không còn khớp dòng với chứng từ gốc — kiểm tra tay"));
                return;
            }
            var oldAdj = rev.Where(l => l.FxAdjust).Select(l => new FxBookRules.AdjustLine(l.DebitAccount, l.CreditAccount, l.AmountVnd, l.PartnerId)).ToList();
            var want = orig.Where(l => l.FxAdjust).ToList();
            var wantAdj = want.Select(l => new FxBookRules.AdjustLine(l.CreditAccount, l.DebitAccount, l.AmountVnd, l.PartnerId)).ToList();
            if (oMains.Zip(rMains).All(p => p.First.AmountVnd == p.Second.AmountVnd) && FxBookRules.SameAdjusts(oldAdj, wantAdj)) return;
            if (locked.Contains((r.PostingDate.Year, r.PostingDate.Month)))
                throw new ErpException($"Bút toán huỷ {r.No} ngày {r.PostingDate:dd'/'MM'/'yyyy} phải sửa theo chứng từ gốc nhưng kỳ {r.PostingDate:MM'/'yyyy} đã khoá sổ — "
                    + "mở khoá kỳ hoặc tính lại từ ngày sau kỳ khoá sổ.");
            foreach (var (o, x) in oMains.Zip(rMains))
                if (o.AmountVnd != x.AmountVnd)
                    await conn.ExecuteAsync("update voucher_lines set amount_vnd = @AmountVnd where id = @Id", new { o.AmountVnd, x.Id }, tx);
            await conn.ExecuteAsync("delete from ledger_entries where voucher_id = @reversalId", new { reversalId }, tx);
            await conn.ExecuteAsync("delete from voucher_lines where voucher_id = @reversalId and fx_adjust", new { reversalId }, tx);
            var no = rMains.Count == 0 ? 0 : rMains.Max(l => l.LineNo);
            foreach (var a in want)
                await conn.ExecuteAsync("""
                    insert into voucher_lines(voucher_id, line_no, debit_account, credit_account, amount, amount_vnd, description, partner_id, job_id,
                                              loan_id, fx_adjust, fx_contra)
                    values (@reversalId, @no, @CreditAccount, @DebitAccount, 0, @AmountVnd, @Description, @PartnerId, @JobId, @LoanId, true, @FxContra)
                    """, new { reversalId, no = ++no, a.CreditAccount, a.DebitAccount, a.AmountVnd, a.Description, a.PartnerId, a.JobId, a.LoanId, a.FxContra }, tx);
            if (r.Status == "posted") await VoucherService.WriteLedger(conn, tx, reversalId);
            await conn.ExecuteAsync("""
                update vouchers set total_amount_vnd = (select coalesce(sum(amount_vnd), 0) from voucher_lines where voucher_id = @reversalId and not fx_adjust),
                    updated_by = @userId, updated_at = now()
                where id = @reversalId
                """, new { reversalId, userId }, tx);
            // Lãi / lỗ ròng của bút toán huỷ = ngược dấu chứng từ gốc.
            var oldNet = -FxBookRules.Net(oldAdj.Select(a => a with { Debit = a.Credit, Credit = a.Debit }));
            var newNet = -FxBookRules.Net(want.Select(l => new FxBookRules.AdjustLine(l.DebitAccount, l.CreditAccount, l.AmountVnd, l.PartnerId)));
            changed.Add(new(reversalId, r.Type, r.No, r.PostingDate, r.Currency, r.Status, oldNet, newNet, rMains.Sum(l => l.AmountVnd), oMains.Sum(l => l.AmountVnd)));
            await Audit.WriteAsync(conn, tx, companyId, userId, "fx-book-recalc", "voucher", reversalId,
                $"{r.Type} {r.No} (bút toán huỷ): sao lại theo chứng từ gốc, chênh lệch {oldNet:0} → {newNet:0}");
        }

        foreach (var v in cands)
        {
            if (v.ReversalOf is long origId)
            {
                await MirrorAsync(v.Id, origId);   // đã sao lại lúc tính chứng từ gốc thì bỏ qua
                continue;
            }
            var rows = await LinesOf(v.Id);
            var mains = rows.Where(r => !r.FxAdjust).ToList();
            var oldAdj = rows.Where(r => r.FxAdjust).Select(r => new FxBookRules.AdjustLine(r.DebitAccount, r.CreditAccount, r.AmountVnd, r.PartnerId)).ToList();
            if (oldAdj.Count == 0 && !mains.Any(r => r.Amount != 0 && FxBookRules.Touches(r.DebitAccount, r.CreditAccount))) continue;
            checkedCount++;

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
            if (same)
            {
                if (v.ReversalId is long sameRev) await MirrorAsync(sameRev, v.Id);
                continue;
            }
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
            if (v.ReversalId is long rev) await MirrorAsync(rev, v.Id);
        }

        // Đánh giá tỷ giá cuối kỳ đã lập trong khoảng tính lại: lập trên số dư cũ → nhắc chạy lại.
        var reval = (await conn.QueryAsync<DateTime>("""
            select distinct date_trunc('month', posting_date)::timestamp from vouchers
            where company_id = @companyId and voucher_type = 'TG' and posting_date >= @from::date and (@to::date is null or posting_date <= @to::date)
            order by 1
            """, new { companyId, from, to }, tx)).Select(d => d.ToString("MM'/'yyyy", CultureInfo.InvariantCulture)).ToList();
        if (apply && changed.Count > 0)
            await Audit.WriteAsync(conn, tx, companyId, userId, "fx-book-recalc", "company", companyId,
                $"Tính lại tỷ giá ghi sổ{(currency is null ? "" : $" {currency}")} từ {from:dd'/'MM'/'yyyy}: {changed.Count}/{checkedCount} chứng từ thay đổi");
        DateTime? changedFrom = null;
        if (apply) changedFrom = await ClearDirtyAsync(conn, tx, companyId, userId, seen, currency, from, to);
        else
        {
            await tx.RollbackAsync("fx_preview");
            // Xem trước không có gì thay đổi: các chứng từ đã đúng — bỏ dấu "cần tính lại" (không phải bấm Tính lại khi không có gì để tính).
            if (changed.Count == 0) changedFrom = await ClearDirtyAsync(conn, tx, companyId, userId, seen, currency, from, to);
        }
        return new Result(from, to, apply, checkedCount, changed, skipped, changed.Count > 0 ? reval : [], dirtyFrom, changedFrom, currency);
    }
}
