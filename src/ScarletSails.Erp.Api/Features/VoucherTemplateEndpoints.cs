using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record VoucherTemplateLineInput(string? DebitAccount, string? CreditAccount, decimal Amount, string? Description, int? PartnerId, int? JobId);
/// <summary>Dòng hàng của mẫu hoá đơn bán / mua định kỳ.</summary>
public sealed record VoucherTemplateItemInput(int ItemId, int? WarehouseId, string? Description, decimal Quantity, decimal? UnitPrice, decimal? DiscountRate,
    decimal? VatRate, string? Account, int? JobId);
public sealed record VoucherTemplateInput(string Name, string VoucherType, int? PartnerId, string? ContactPerson, string? Description, string? HeaderAccount,
    int? BankAccountId, string Frequency, int DayOfMonth, DateTime StartDate, DateTime? EndDate, bool AutoPost, bool IsActive, List<VoucherTemplateLineInput> Lines,
    bool AutoGenerate = false, string? Currency = null, string? RateMode = null, decimal? FixedRate = null, List<VoucherTemplateItemInput>? Items = null);
public sealed record TemplateFromVoucherInput(string VoucherNo, string? Name);
public sealed record TemplatePeriod(int TemplateId, string Period);
public sealed record TemplateGenerateInput(List<TemplatePeriod> Items);

/// <summary>
/// Chứng từ định kỳ: mẫu (đầu phiếu + dòng hạch toán + lịch tháng / quý / năm), danh sách kỳ đến hạn, lập chứng từ cho các kỳ đã chọn, bỏ qua kỳ.
/// Mẫu được kiểm như chứng từ thật (lưu thử rồi huỷ) để lúc lập không vướng lỗi tài khoản, đối tượng.
/// Mẫu ngoại tệ: số tiền dòng là nguyên tệ, tỷ giá từng kỳ lấy theo cách của mẫu (danh mục ngày lập / ghi sổ bình quân / cố định).
/// Hoá đơn bán (HD) / mua (MH) định kỳ: dòng hàng thay cho dòng hạch toán, lập qua TradeService (giá vốn, kho, thuế, hạn mức nợ như lập tay).
/// </summary>
public static class VoucherTemplateEndpoints
{
    private static readonly string[] Types = ["PT", "PC", "BC", "BN", "PK", "HD", "MH"];
    private static bool IsTrade(string type) => type is "HD" or "MH";

    private sealed record TplRow(int Id, string Name, string VoucherType, int? PartnerId, string? ContactPerson, string? Description, string? HeaderAccount,
        int? BankAccountId, string Frequency, int DayOfMonth, DateTime StartDate, DateTime? EndDate, bool AutoPost, bool IsActive,
        bool AutoGenerate = false, DateTime? AutoAfter = null, string? AutoError = null, DateTime? AutoErrorAt = null, int? Owner = null,
        string Currency = "VND", string RateMode = "day", decimal? FixedRate = null);

    private sealed record LineRow(string? DebitAccount, string? CreditAccount, decimal Amount, string? Description, int? PartnerId, int? JobId);
    private sealed record ItemRow(int ItemId, int? WarehouseId, string? Description, decimal Quantity, decimal UnitPrice, decimal? DiscountRate, decimal? VatRate,
        string? Account, int? JobId);

    public sealed record GenResult(int TemplateId, string Period, bool Ok, string Message, string? VoucherNo, string? Label = null);

    public sealed record DueItem(int TemplateId, string Name, string VoucherType, string Period, string PeriodLabel, DateTime Date, decimal Amount, bool AutoPost,
        string Currency = "VND");

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/voucher-templates").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var tpls = await Templates(conn, null, companyId, null);
            var totals = await Totals(conn, null, companyId);
            var runs = (await conn.QueryAsync<(int TemplateId, string Period, DateTime RunDate)>("""
                select r.template_id, r.period, r.run_date::timestamp from voucher_template_runs r join voucher_templates t on t.id = r.template_id where t.company_id = @companyId
                """, new { companyId })).ToLookup(x => x.TemplateId);
            var partners = await PartnerNames(conn, companyId, tpls.Select(t => t.PartnerId));
            var today = DateTime.Today;
            return Results.Ok(tpls.Select(t =>
            {
                var rule = new RecurringVoucher.Rule(t.Frequency, t.DayOfMonth, t.StartDate, t.EndDate);
                var done = runs[t.Id].Select(r => r.Period).ToHashSet();
                var due = t.IsActive ? RecurringVoucher.Occurrences(rule, today).Count(o => !done.Contains(o.Period)) : 0;
                var last = runs[t.Id].OrderByDescending(r => r.RunDate).FirstOrDefault();
                var next = t.IsActive ? RecurringVoucher.Next(rule, last.RunDate == default ? t.StartDate.AddDays(-1) : last.RunDate) : null;
                return new
                {
                    id = t.Id, name = t.Name, voucher_type = t.VoucherType, partner = t.PartnerId is int p ? partners.GetValueOrDefault(p) : null, description = t.Description,
                    frequency = t.Frequency, day_of_month = t.DayOfMonth, start_date = t.StartDate, end_date = t.EndDate, auto_post = t.AutoPost, is_active = t.IsActive,
                    amount = totals.GetValueOrDefault(t.Id).Amount, currency = t.Currency, rate_mode = t.RateMode, lines = totals.GetValueOrDefault(t.Id).Lines, due,
                    last_period = last.Period, next_date = next?.Date,
                    auto_generate = t.AutoGenerate, auto_error = t.AutoGenerate && t.IsActive ? t.AutoError : null, auto_error_at = t.AutoErrorAt,
                };
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var t = (await Templates(conn, null, companyId, id)).SingleOrDefault() ?? throw new ErpException("Không tìm thấy mẫu chứng từ định kỳ.", 404);
            var lines = await Lines(conn, null, id);
            var runs = await conn.QueryAsync("""
                select r.period, r.run_date::timestamp as run_date, r.skipped, r.auto, r.voucher_id, v.voucher_no, v.status, v.total_amount,
                       v.total_amount_vnd, v.exchange_rate, trim(v.currency) as currency
                from voucher_template_runs r left join vouchers v on v.id = r.voucher_id where r.template_id = @id order by r.run_date desc
                """, new { id });
            return Results.Ok(new
            {
                id = t.Id, name = t.Name, voucher_type = t.VoucherType, partner_id = t.PartnerId, contact_person = t.ContactPerson, description = t.Description,
                header_account = t.HeaderAccount, bank_account_id = t.BankAccountId, frequency = t.Frequency, day_of_month = t.DayOfMonth, start_date = t.StartDate,
                end_date = t.EndDate, auto_post = t.AutoPost, is_active = t.IsActive, auto_generate = t.AutoGenerate, auto_after = t.AutoAfter,
                currency = t.Currency, rate_mode = t.RateMode, fixed_rate = t.FixedRate,
                auto_error = t.AutoGenerate && t.IsActive ? t.AutoError : null,
                lines = lines.Select(l => new { debit_account = l.DebitAccount, credit_account = l.CreditAccount, amount = l.Amount, description = l.Description,
                    partner_id = l.PartnerId, job_id = l.JobId }),
                items = (await Items(conn, null, id)).Select(l => new { item_id = l.ItemId, warehouse_id = l.WarehouseId, description = l.Description,
                    quantity = l.Quantity, unit_price = l.UnitPrice, discount_rate = l.DiscountRate, vat_rate = l.VatRate, account = l.Account, job_id = l.JobId }),
                runs,
            });
        }).RequirePerm(Perm.VoucherView);

        // Các kỳ đến hạn (ngày lập ≤ until, mặc định hôm nay) chưa lập / chưa bỏ qua của mọi mẫu đang dùng.
        g.MapGet("/due", async (HttpContext ctx, Db db, DateTime? until) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            return Results.Ok(await DueAsync(conn, companyId, (until ?? DateTime.Today).Date));
        }).RequirePerm(Perm.VoucherView);

        // Lưu mẫu có bật tự lập: lập luôn kỳ đến hạn hôm nay (không chờ lượt chạy nền), trả kết quả để báo người dùng.
        g.MapPost("", async (HttpContext ctx, Db db, VoucherService vouchers, TradeService trades, ILoggerFactory lf, VoucherTemplateInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await Validate(conn, tx, companyId, ctx.UserId(), vouchers, trades, i);
            var p = new DynamicParameters(Params(companyId, ctx.UserId(), i));
            p.Add("autoAfter", RecurringVoucher.AutoAfterOnSave(false, null, i.AutoGenerate, DateTime.Today));
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_templates(company_id, name, voucher_type, partner_id, contact_person, description, header_account, bank_account_id,
                    frequency, day_of_month, start_date, end_date, auto_post, is_active, auto_generate, auto_after, created_by, updated_by,
                    currency, rate_mode, fixed_rate)
                values (@companyId, @Name, @VoucherType, @PartnerId, @ContactPerson, @Description, @HeaderAccount, @BankAccountId,
                    @Frequency, @DayOfMonth, @StartDate::date, @EndDate::date, @AutoPost, @IsActive, @AutoGenerate, @autoAfter::date, @uid, @uid,
                    @Currency, @RateMode, @FixedRate) returning id
                """, p, tx);
            await SaveLines(conn, tx, id, i);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "voucher-template", id, i.Name);
            await tx.CommitAsync();
            var auto = i.AutoGenerate && i.IsActive ? await AutoRunAfterSaveAsync(conn, vouchers, trades, companyId, lf.CreateLogger("RecurringVoucher")) : [];
            return Results.Ok(new { id, auto = auto.Select(Json) });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, VoucherService vouchers, TradeService trades, ILoggerFactory lf, int id, VoucherTemplateInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var old = (await Templates(conn, tx, companyId, id)).SingleOrDefault() ?? throw new ErpException("Không tìm thấy mẫu chứng từ định kỳ.", 404);
            await Validate(conn, tx, companyId, ctx.UserId(), vouchers, trades, i);
            var p = new DynamicParameters(Params(companyId, ctx.UserId(), i));
            p.Add("id", id);
            p.Add("autoAfter", RecurringVoucher.AutoAfterOnSave(old.AutoGenerate && old.IsActive, old.AutoAfter, i.AutoGenerate && i.IsActive, DateTime.Today));
            // Lưu lại mẫu = người lưu chịu trách nhiệm các chứng từ tự lập sau này; xoá lỗi cũ (lượt sau còn lỗi thì ghi lại).
            await conn.ExecuteAsync("""
                update voucher_templates set name = @Name, voucher_type = @VoucherType, partner_id = @PartnerId, contact_person = @ContactPerson,
                    description = @Description, header_account = @HeaderAccount, bank_account_id = @BankAccountId, frequency = @Frequency,
                    day_of_month = @DayOfMonth, start_date = @StartDate::date, end_date = @EndDate::date, auto_post = @AutoPost, is_active = @IsActive,
                    auto_generate = @AutoGenerate, auto_after = @autoAfter::date, updated_by = @uid, auto_error = null, auto_error_at = null,
                    currency = @Currency, rate_mode = @RateMode, fixed_rate = @FixedRate
                where id = @id
                """, p, tx);
            await conn.ExecuteAsync("delete from voucher_template_lines where template_id = @id; delete from voucher_template_items where template_id = @id", new { id }, tx);
            await SaveLines(conn, tx, id, i);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "voucher-template", id, i.Name);
            await tx.CommitAsync();
            var auto = i.AutoGenerate && i.IsActive ? await AutoRunAfterSaveAsync(conn, vouchers, trades, companyId, lf.CreateLogger("RecurringVoucher")) : [];
            return Results.Ok(new { id, auto = auto.Select(Json) });
        }).RequirePerm(Perm.VoucherEdit);

        // Chạy tự lập ngay cho đơn vị đang làm việc (như lượt chạy nền).
        g.MapPost("/auto-run", async (HttpContext ctx, Db db, VoucherService vouchers, TradeService trades, ILoggerFactory lf) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            // Như lượt chạy nền: có gửi email báo lỗi mới.
            var r = await AutoRunAsync(conn, vouchers, trades, companyId, DateTime.Today, lf.CreateLogger("RecurringVoucher"), notify: true);
            return Results.Ok(new { created = r.Count(x => x.Ok), results = r.Select(Json) });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var name = await conn.ExecuteScalarAsync<string?>("delete from voucher_templates where id = @id and company_id = @companyId returning name", new { id, companyId })
                       ?? throw new ErpException("Không tìm thấy mẫu chứng từ định kỳ.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "voucher-template", id, name);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Tạo mẫu từ chứng từ có sẵn (phiếu thu / chi / báo có / báo nợ / phiếu kế toán): chép đầu phiếu + dòng, lịch hàng tháng từ tháng sau.
        g.MapPost("/from-voucher", async (HttpContext ctx, Db db, TemplateFromVoucherInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await conn.QuerySingleOrDefaultAsync<(long Id, string Type, DateTime Date, int? PartnerId, string? Contact, string? Desc, string? Header, int? Bank, string Currency)?>("""
                select id, voucher_type, voucher_date::timestamp, partner_id, contact_person, description, header_account, bank_account_id, trim(currency) from vouchers
                where company_id = @companyId and upper(voucher_no) = upper(@no) and voucher_type = any(@types) order by voucher_date desc limit 1
                """, new { companyId, no = i.VoucherNo?.Trim() ?? "", types = Types }, tx)
                ?? throw new ErpException($"Không có phiếu thu, phiếu chi, giấy báo có / nợ, phiếu kế toán, hoá đơn bán / mua số \"{i.VoucherNo}\".");
            var trade = IsTrade(v.Type);
            var items = trade ? (await conn.QueryAsync<ItemRow>("""
                select item_id as "ItemId", warehouse_id as "WarehouseId", description as "Description", quantity as "Quantity", unit_price as "UnitPrice",
                       nullif(discount_rate, 0) as "DiscountRate", vat_rate as "VatRate", account as "Account", job_id as "JobId"
                from trade_lines where voucher_id = @id order by line_no
                """, new { id = v.Id }, tx)).ToList() : [];
            var lines = trade ? [] : (await conn.QueryAsync<LineRow>("""
                select debit_account as "DebitAccount", credit_account as "CreditAccount", amount as "Amount", description as "Description",
                       partner_id as "PartnerId", job_id as "JobId"
                from voucher_lines where voucher_id = @id and not fx_adjust order by line_no
                """, new { id = v.Id }, tx)).ToList();
            if (lines.Count == 0 && items.Count == 0) throw new ErpException("Chứng từ không có dòng hạch toán / dòng hàng.");
            var start = new DateTime(v.Date.Year, v.Date.Month, 1).AddMonths(1);
            var day = v.Date.Day == DateTime.DaysInMonth(v.Date.Year, v.Date.Month) ? 0 : v.Date.Day;
            var name = string.IsNullOrWhiteSpace(i.Name) ? (v.Desc ?? $"Theo chứng từ {i.VoucherNo}") : i.Name.Trim();
            if (name.Length > 200) name = name[..200];
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_templates(company_id, name, voucher_type, partner_id, contact_person, description, header_account, bank_account_id,
                    frequency, day_of_month, start_date, auto_post, created_by, currency, rate_mode)
                values (@companyId, @name, @type, @partner, @contact, @desc, @header, @bank, 'monthly', @day, @start::date, true, @uid, @currency, @mode) returning id
                """, new { companyId, name, type = v.Type, partner = v.PartnerId, contact = v.Contact, desc = v.Desc, header = v.Header,
                bank = v.Bank, day, start, uid = ctx.UserId(), currency = v.Currency,
                // Chi ra từ quỹ / tài khoản ngoại tệ: tỷ giá ghi sổ bình quân; còn lại theo danh mục ngày lập.
                mode = v.Currency != "VND" && v.Type is "PC" or "BN" ? "book" : "day" }, tx);
            var cashDebit = v.Type is "PT" or "BC";
            var cashCredit = v.Type is "PC" or "BN";
            await SaveLines(conn, tx, id, lines.Select(l => new VoucherTemplateLineInput(cashDebit ? null : l.DebitAccount, cashCredit ? null : l.CreditAccount,
                l.Amount, l.Description, l.PartnerId, l.JobId)).ToList(), items.Select(l => new VoucherTemplateItemInput(l.ItemId, l.WarehouseId, l.Description, l.Quantity,
                l.UnitPrice, l.DiscountRate, l.VatRate, l.Account, l.JobId)).ToList());
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "voucher-template", id, $"{name} (từ {i.VoucherNo})");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        // Lập chứng từ cho các kỳ đã chọn: mỗi kỳ trong savepoint riêng (kỳ lỗi không chặn kỳ khác), trả kết quả từng kỳ.
        g.MapPost("/generate", async (HttpContext ctx, Db db, VoucherService vouchers, TradeService trades, TemplateGenerateInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var canPost = ctx.User.HasPerm(Perm.VoucherPost);
            if (i.Items is not { Count: > 0 }) throw new ErpException("Chưa chọn kỳ cần lập.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('voucher-templates:' || @companyId))", new { companyId }, tx);
            var due = (await DueAsync(conn, companyId, DateTime.Today.AddYears(1), tx)).ToDictionary(d => (d.TemplateId, d.Period));
            var results = new List<GenResult>();
            foreach (var item in i.Items.DistinctBy(x => (x.TemplateId, x.Period)))
            {
                if (!due.TryGetValue((item.TemplateId, item.Period), out var d))
                {
                    results.Add(new GenResult(item.TemplateId, item.Period, false, "Kỳ không còn chờ lập (đã lập, đã bỏ qua hoặc mẫu ngừng dùng).", null));
                    continue;
                }
                results.Add(await GenerateOneAsync(conn, tx, companyId, userId, vouchers, trades, d, canPost, false));
            }
            var created = results.Count(r => r.Ok);
            if (created > 0) await Audit.WriteAsync(conn, tx, companyId, userId, "generate", "voucher-template", null, $"{created} chứng từ định kỳ");
            await tx.CommitAsync();
            return Results.Ok(new { created, results = results.Select(Json) });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/skip", async (HttpContext ctx, Db db, TemplatePeriod i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var due = (await DueAsync(conn, companyId, DateTime.Today.AddYears(1))).FirstOrDefault(d => d.TemplateId == i.TemplateId && d.Period == i.Period)
                      ?? throw new ErpException("Kỳ không còn chờ lập.");
            await conn.ExecuteAsync("insert into voucher_template_runs(template_id, period, run_date, skipped) values (@tid, @p, @d::date, true)",
                new { tid = i.TemplateId, p = i.Period, d = due.Date });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "skip", "voucher-template", i.TemplateId, i.Period);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>Kỳ đến hạn chưa lập của mọi mẫu đang dùng (dùng cả ở màn Việc cần làm).</summary>
    internal static async Task<List<DueItem>> DueAsync(IDbConnection conn, int companyId, DateTime until, IDbTransaction? tx = null)
    {
        var tpls = (await Templates(conn, tx, companyId, null)).Where(t => t.IsActive).ToList();
        if (tpls.Count == 0) return [];
        var done = (await conn.QueryAsync<(int TemplateId, string Period)>("""
            select r.template_id, r.period from voucher_template_runs r join voucher_templates t on t.id = r.template_id where t.company_id = @companyId
            """, new { companyId }, tx)).ToHashSet();
        var amounts = (await Totals(conn, tx, companyId)).ToDictionary(x => x.Key, x => x.Value.Amount);
        return tpls.SelectMany(t => RecurringVoucher.Occurrences(new RecurringVoucher.Rule(t.Frequency, t.DayOfMonth, t.StartDate, t.EndDate), until)
                .Where(o => !done.Contains((t.Id, o.Period)))
                .Select(o => new DueItem(t.Id, t.Name, t.VoucherType, o.Period, RecurringVoucher.PeriodLabel(o.Date, t.Frequency), o.Date,
                    amounts.GetValueOrDefault(t.Id), t.AutoPost, t.Currency)))
            .OrderBy(d => d.Date).ThenBy(d => d.Name).ToList();
    }

    private static object Json(GenResult r) => new
    {
        template_id = r.TemplateId, period = r.Period, period_label = r.Label, ok = r.Ok, message = r.Message, voucher_no = r.VoucherNo,
    };

    /// <summary>Lập chứng từ cho một kỳ trong savepoint riêng: lỗi thì huỷ riêng kỳ đó, trả lý do.</summary>
    private static async Task<GenResult> GenerateOneAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, VoucherService vouchers,
        TradeService trades, DueItem d, bool canPost, bool auto)
    {
        var t = (await Templates(conn, tx, companyId, d.TemplateId)).Single();
        var post = t.AutoPost && canPost;
        await tx.SaveAsync("g");
        try
        {
            var rate = await RateAsync(conn, tx, companyId, t, d.Date);
            async Task<long> Save(bool p)
            {
                if (!IsTrade(t.VoucherType)) return await vouchers.SaveInTxAsync(conn, tx, companyId, userId, Input(t, await Lines(conn, tx, t.Id), d.Date, p, rate));
                var id = await trades.SaveInTxAsync(conn, tx, companyId, userId, await TradeInputAsync(conn, tx, companyId, t, await Items(conn, tx, t.Id), d.Date, p, rate));
                // Hoá đơn bán ghi sổ: kiểm hạn mức nợ như lập tay (vượt → lỗi kỳ; không ai được vượt thay khi lập theo mẫu).
                if (p && t.VoucherType == "HD") await CreditEndpoints.EnforceInvoiceAsync(conn, tx, companyId, userId, false, false, id);
                return id;
            }
            await tx.SaveAsync("v");
            var vid = await Save(post);
            // Phê duyệt (116): quy trình bật tự duyệt khoản định kỳ → chứng từ đúng số tiền mẫu được duyệt luôn;
            // cần duyệt mà mẫu tự ghi sổ → lập nháp (ghi sổ thì lúc commit bị chặn cả lượt), quy trình tự gửi duyệt thì gửi luôn.
            string? approval = null;
            if (await ApprovalEndpoints.AutoApproveRecurringAsync(conn, tx, companyId, userId, vid, t.Name) == "needs")
            {
                if (post)
                {
                    await tx.RollbackAsync("v");
                    post = false;
                    vid = await Save(false);
                }
                approval = await ApprovalEndpoints.SubmitRecurringAsync(conn, tx, companyId, userId, vid, t.Name) is not null
                    ? " Chứng từ cần duyệt — đã gửi duyệt." : " Chứng từ cần duyệt — gửi duyệt rồi mới ghi sổ được.";
            }
            await conn.ExecuteAsync("insert into voucher_template_runs(template_id, period, run_date, voucher_id, auto) values (@tid, @p, @d::date, @vid, @auto)",
                new { tid = t.Id, p = d.Period, d = d.Date, vid, auto }, tx);
            await tx.ReleaseAsync("g");
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            var msg = post ? "Đã lập và ghi sổ." : approval is not null ? "Đã lập (nháp)." + approval
                : t.AutoPost ? "Đã lập, chưa ghi sổ (người lập không có quyền ghi sổ)." : "Đã lập (chưa ghi sổ).";
            if (t.Currency != "VND") msg += $" Tỷ giá {t.Currency} {rate.ToString("#,##0.####", Pdf.Vn)}.";
            return new GenResult(t.Id, d.Period, true, msg, no, d.PeriodLabel);
        }
        catch (Exception e) when (e is ErpException or PostgresException)
        {
            await tx.RollbackAsync("g");
            return new GenResult(t.Id, d.Period, false, e is ErpException ee ? ee.Message : ((PostgresException)e).MessageText, null, d.PeriodLabel);
        }
    }

    /// <summary>Tự lập ngay sau khi lưu mẫu: mẫu đã lưu xong, lỗi bất ngờ ở bước này chỉ ghi log (lượt chạy nền sẽ thử lại).</summary>
    private static async Task<List<GenResult>> AutoRunAfterSaveAsync(NpgsqlConnection conn, VoucherService vouchers, TradeService trades, int companyId, ILogger log)
    {
        try
        {
            return await AutoRunAsync(conn, vouchers, trades, companyId, DateTime.Today, log);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Tự lập chứng từ định kỳ sau khi lưu mẫu lỗi (đơn vị {Company}).", companyId);
            return [];
        }
    }

    private sealed class OwnerRow
    {
        public bool IsActive { get; set; }
        public bool IsAdmin { get; set; }
        public string[] Perms { get; set; } = [];
        public bool CompanyOk { get; set; }
        public string FullName { get; set; } = "";
    }

    /// <summary>
    /// Tự lập cho một đơn vị: mỗi mẫu bật tự lập, lập lần lượt các kỳ có ngày sau mốc <c>auto_after</c> đến hôm nay, lập xong kỳ nào dời mốc tới kỳ đó.
    /// Chứng từ đứng tên người lưu mẫu gần nhất (phải còn hoạt động, còn quyền lập chứng từ và vào được đơn vị; ghi sổ khi người đó có quyền ghi sổ).
    /// Kỳ lỗi: ghi lỗi lên mẫu, dừng các kỳ sau của mẫu đó (giữ thứ tự), lượt sau thử lại. Khoá cùng khoá với bấm "Lập chứng từ" để không lập trùng.
    /// </summary>
    /// <param name="notify">Gửi email báo lỗi mới (lượt chạy nền / chạy ngay); lưu mẫu không gửi — người lưu đã thấy lỗi trên màn hình.</param>
    internal static async Task<List<GenResult>> AutoRunAsync(NpgsqlConnection conn, VoucherService vouchers, TradeService trades, int companyId, DateTime today, ILogger log,
        bool notify = false)
    {
        var failures = new List<RecurringMail.Failure>();
        await using var tx = await conn.BeginTransactionAsync();
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('voucher-templates:' || @companyId))", new { companyId }, tx);
        var tpls = (await Templates(conn, tx, companyId, null)).Where(t => t.AutoGenerate && t.IsActive).ToList();
        var results = new List<GenResult>();
        if (tpls.Count == 0) return results;
        var due = await DueAsync(conn, companyId, today, tx);
        var owners = new Dictionary<int, OwnerRow?>();
        foreach (var t in tpls)
        {
            var periods = RecurringVoucher.AutoPeriods(due.Where(d => d.TemplateId == t.Id), d => d.Date, t.AutoAfter, today);
            string? error = null;
            if (periods.Count > 0)
            {
                OwnerRow? owner = null;
                if (t.Owner is int uid && !owners.TryGetValue(uid, out owner))
                    owners[uid] = owner = await conn.QuerySingleOrDefaultAsync<OwnerRow>("""
                        select u.is_active as "IsActive", u.is_admin as "IsAdmin", coalesce(r.permissions, '{}') as "Perms",
                               (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)) as "CompanyOk",
                               u.full_name as "FullName"
                        from users u left join roles r on r.id = u.role_id where u.id = @uid
                        """, new { uid, companyId }, tx);
                bool Has(string perm) => owner is { IsAdmin: true } || (owner?.Perms.Contains(perm) ?? false);
                if (owner is null || t.Owner is null) error = "Không xác định được người lưu mẫu — mở mẫu và Lưu lại.";
                else if (!owner.IsActive) error = $"Tài khoản {owner.FullName} (người lưu mẫu) đã bị khoá — người khác mở mẫu và Lưu lại để tiếp tục tự lập.";
                else if (!owner.CompanyOk || !Has(Perm.VoucherEdit)) error = $"{owner.FullName} (người lưu mẫu) không còn quyền lập chứng từ ở đơn vị này — người có quyền mở mẫu và Lưu lại.";
                else
                    foreach (var d in periods)
                    {
                        var r = await GenerateOneAsync(conn, tx, companyId, t.Owner.Value, vouchers, trades, d, Has(Perm.VoucherPost), true);
                        results.Add(r);
                        if (!r.Ok)
                        {
                            error = $"Kỳ {d.PeriodLabel}: {r.Message}";
                            break;
                        }
                        await conn.ExecuteAsync("update voucher_templates set auto_after = @d::date where id = @id", new { id = t.Id, d = d.Date }, tx);
                        await Audit.WriteAsync(conn, tx, companyId, null, "auto-generate", "voucher-template", t.Id, $"Tự lập {r.VoucherNo} — {t.Name} {d.PeriodLabel}");
                    }
            }
            // Mốc đuổi kịp kỳ đã lập / bỏ qua gần nhất (kể cả kỳ bấm tay trước lượt chạy) → xoá chứng từ kỳ đó sau này cũng không bị tự lập lại.
            if (error is null)
                await conn.ExecuteAsync("""
                    update voucher_templates t set auto_after = m.last from (
                        select max(run_date) as last from voucher_template_runs where template_id = @id and run_date <= @today::date) m
                    where t.id = @id and m.last > t.auto_after
                    """, new { id = t.Id, today = today.Date }, tx);
            if (error != t.AutoError)
            {
                await conn.ExecuteAsync("update voucher_templates set auto_error = @error, auto_error_at = case when @error::text is null then null else now() end where id = @id",
                    new { id = t.Id, error }, tx);
                if (error is not null)
                {
                    log.LogWarning("Chứng từ định kỳ tự lập: đơn vị {Company} mẫu {Template} lỗi: {Error}", companyId, t.Id, error);
                    failures.Add(new(t.Id, t.Name, t.VoucherType, error, t.Owner));
                }
            }
        }
        await tx.CommitAsync();
        if (notify && failures.Count > 0) await NotifyAsync(conn, companyId, failures, log);
        return results;
    }

    private sealed class PersonRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? Email { get; set; }
        public bool IsActive { get; set; }
        public bool CompanyOk { get; set; }
        public bool IsAdmin { get; set; }
        public RecurringMail.Person ToPerson() => new(Id, Name, Email, IsActive, CompanyOk);
    }

    /// <summary>
    /// Email các lỗi tự lập mới: mỗi người nhận một thư gộp (người lưu mẫu; không nhận được thì quản trị đơn vị). Chạy sau khi lưu xong lượt tự lập;
    /// chưa cấu hình / tắt thư thì bỏ qua, gửi lỗi chỉ ghi log (đã có trong nhật ký gửi thư).
    /// </summary>
    private static async Task NotifyAsync(NpgsqlConnection conn, int companyId, List<RecurringMail.Failure> failures, ILogger log)
    {
        try
        {
            var s = await Mailer.LoadAsync(conn, companyId);
            if (s is null || !s.Enabled || !s.NotifyRecurring) return;
            try { Mailer.EnsureReady(s); }
            catch (ErpException ex)
            {
                log.LogWarning("Không gửi email lỗi chứng từ định kỳ (đơn vị {Company}): {Error}", companyId, ex.Message);
                return;
            }
            var company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @companyId", new { companyId }) ?? "";
            var people = (await conn.QueryAsync<PersonRow>("""
                select u.id as "Id", u.full_name as "Name", u.email as "Email", u.is_active as "IsActive",
                       (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)) as "CompanyOk",
                       (u.is_admin or coalesce('sys.admin' = any(r.permissions), false)) as "IsAdmin"
                from users u left join roles r on r.id = u.role_id
                """, new { companyId })).ToList();
            var admins = people.Where(p => p.IsAdmin).Select(p => p.ToPerson()).ToList();
            var mails = new Dictionary<string, (RecurringMail.Person To, List<RecurringMail.Failure> Items, bool Fallback)>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in failures)
            {
                var owner = people.FirstOrDefault(p => p.Id == f.OwnerId)?.ToPerson();
                var to = RecurringMail.Recipients(owner, admins);
                if (to.Count == 0) log.LogWarning("Lỗi chứng từ định kỳ mẫu {Template}: không có người nhận email (người lưu mẫu / quản trị chưa có email).", f.TemplateId);
                foreach (var p in to)
                {
                    var key = p.Email!.Trim();
                    var fallback = p.Id != f.OwnerId;
                    mails[key] = mails.TryGetValue(key, out var m) ? (m.To, [.. m.Items, f], m.Fallback || fallback) : (p, [f], fallback);
                }
            }
            foreach (var (email, m) in mails)
            {
                var (subject, html) = RecurringMail.Build(company, m.To.Name, m.Items, DateTime.Now, m.Fallback);
                try { await Mailer.SendAsync(conn, companyId, s, "recurring-error", email, subject, html); }
                catch (ErpException ex) { log.LogWarning("Gửi email lỗi chứng từ định kỳ tới {To} lỗi: {Error}", email, ex.Message); }
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Gửi email lỗi chứng từ định kỳ (đơn vị {Company}) lỗi.", companyId);
        }
    }

    /// <summary>
    /// Tỷ giá của kỳ (VND = 1): cố định / danh mục gần nhất đến ngày lập / ghi sổ bình quân của TK tiền đầu phiếu (phiếu chi: TK tiền mặt, giấy báo nợ: TK
    /// của tài khoản ngân hàng). Không có tỷ giá → lỗi kỳ (tự lập ghi lỗi lên mẫu).
    /// </summary>
    private static async Task<decimal> RateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, TplRow t, DateTime date)
    {
        if (t.Currency == "VND") return 1;
        var day = t.RateMode == "fixed" ? null : await CashCountEndpoints.DayRate(conn, tx, t.Currency, date);
        decimal? book = null;
        if (t.RateMode == "book")
        {
            var gl = t.VoucherType == "BN"
                ? await conn.ExecuteScalarAsync<string?>("select gl_account from bank_accounts where id = @id and company_id = @companyId", new { id = t.BankAccountId, companyId }, tx)
                : t.HeaderAccount ?? VoucherTypes.Get(t.VoucherType).DefaultAccount;
            if (gl is not null)
            {
                var (fc, vnd) = await CashCountEndpoints.BookForeign(conn, tx, companyId, gl, t.Currency, date);
                book = CashCount.BookRate(fc, vnd);
            }
        }
        return RecurringVoucher.PeriodRate(t.RateMode, t.FixedRate, day, book)
               ?? throw new ErpException($"Chưa có tỷ giá {t.Currency} đến ngày {date:dd'/'MM'/'yyyy} — thêm ở Tiền tệ và tỷ giá (hoặc đặt tỷ giá cố định cho mẫu).");
    }

    /// <summary>
    /// Hoá đơn bán / mua của kỳ: đối tượng, TK công nợ (trống = 131 / 331), diễn giải điền kỳ, hạn thanh toán = ngày lập + số ngày nợ của đối tượng.
    /// Hoá đơn bán lấy ngày hoá đơn = ngày lập; hoá đơn mua để trống số / ngày hoá đơn (nhập khi nhận hoá đơn của nhà cung cấp).
    /// </summary>
    private static async Task<TradeInput> TradeInputAsync(IDbConnection conn, IDbTransaction tx, int companyId, TplRow t, List<ItemRow> items, DateTime date, bool post,
        decimal rate)
    {
        var terms = t.PartnerId is int pid
            ? await conn.ExecuteScalarAsync<int?>("select payment_terms_days from partners where id = @pid and company_id = @companyId", new { pid, companyId }, tx)
            : null;
        return new TradeInput(t.VoucherType, null, date, date, t.PartnerId, null, null, t.ContactPerson, RecurringVoucher.Fill(t.Description, date, t.Frequency),
            t.HeaderAccount, null, null, t.VoucherType == "HD" ? date : null, terms is > 0 ? date.AddDays(terms.Value) : null, null, 0, post,
            items.Select(l => new TradeLineInput(l.ItemId, l.WarehouseId, null, RecurringVoucher.Fill(l.Description, date, t.Frequency), l.Quantity, l.UnitPrice,
                l.DiscountRate, null, l.VatRate, l.Account, l.JobId, null)).ToList(),
            t.Currency, rate);
    }

    private static VoucherInput Input(TplRow t, List<LineRow> lines, DateTime date, bool post, decimal rate)
        => new(t.VoucherType, null, date, date, t.PartnerId, null, null, t.ContactPerson, RecurringVoucher.Fill(t.Description, date, t.Frequency), t.Currency, rate,
            t.BankAccountId, t.HeaderAccount, 0, post,
            lines.Select(l => new VoucherLineInput(l.DebitAccount, l.CreditAccount, l.Amount, RecurringVoucher.Fill(l.Description, date, t.Frequency), l.PartnerId, l.JobId)).ToList());

    /// <summary>Kiểm mẫu: tên, loại, lịch, rồi lưu thử một chứng từ (ngày bắt đầu hoặc hôm nay nếu kỳ đó đã khoá) trong savepoint và huỷ.</summary>
    private static async Task Validate(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, VoucherService vouchers, TradeService trades,
        VoucherTemplateInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Name)) throw new ErpException("Chưa nhập tên mẫu.");
        if (i.Name.Trim().Length > 200) throw new ErpException("Tên mẫu tối đa 200 ký tự.");
        if (!Types.Contains(i.VoucherType)) throw new ErpException("Loại chứng từ: phiếu thu, phiếu chi, giấy báo có, giấy báo nợ, phiếu kế toán, hoá đơn bán hàng hoặc hoá đơn mua hàng.");
        var trade = IsTrade(i.VoucherType);
        if (i.Frequency is not ("monthly" or "quarterly" or "yearly")) throw new ErpException("Lặp lại: hàng tháng, hàng quý hoặc hàng năm.");
        if (i.DayOfMonth is < 0 or > 31) throw new ErpException("Ngày lập trong tháng từ 1 đến 31 (0 = ngày cuối tháng).");
        if (i.EndDate is DateTime e && e.Date < i.StartDate.Date) throw new ErpException("Ngày kết thúc trước ngày bắt đầu.");
        if (trade)
        {
            if (i.PartnerId is null) throw new ErpException(i.VoucherType == "HD" ? "Hoá đơn bán định kỳ cần chọn khách hàng." : "Hoá đơn mua định kỳ cần chọn nhà cung cấp.");
            if (i.Items is not { Count: > 0 }) throw new ErpException("Mẫu hoá đơn phải có ít nhất một dòng hàng.");
            if (i.Items.Count > 200) throw new ErpException("Mẫu tối đa 200 dòng hàng.");
        }
        else
        {
            if (i.Lines is not { Count: > 0 }) throw new ErpException("Mẫu phải có ít nhất một dòng hạch toán.");
            if (i.Lines.Count > 200) throw new ErpException("Mẫu tối đa 200 dòng.");
        }
        var (currency, mode, fixedRate) = RateParams(i);
        var kind = await conn.ExecuteScalarAsync<string?>("select kind from currencies where code = @currency", new { currency }, tx)
                   ?? throw new ErpException($"Loại tiền {currency} không có trong danh mục.");
        if (kind == "gold") throw new ErpException("Mẫu chứng từ định kỳ chưa dùng cho vàng tiền tệ — chọn VND hoặc một ngoại tệ.");
        if (RecurringVoucher.RateProblem(currency, mode, fixedRate, i.VoucherType) is { } rp) throw new ErpException(rp);
        // Giấy báo có / nợ của tài khoản ngoại tệ: mẫu ghi đúng loại tiền của tài khoản.
        if (i.VoucherType is "BC" or "BN" && i.BankAccountId is int bid
            && await conn.ExecuteScalarAsync<string?>("select trim(currency) from bank_accounts where id = @bid and company_id = @companyId", new { bid, companyId }, tx)
                is { } bankCur && bankCur != "VND" && bankCur != currency)
            throw new ErpException($"Tài khoản ngân hàng là tài khoản {bankCur} — mẫu phải ghi loại tiền {bankCur}.");
        var t = new TplRow(0, i.Name, i.VoucherType, i.PartnerId, i.ContactPerson, i.Description, i.HeaderAccount, i.BankAccountId, i.Frequency, i.DayOfMonth,
            i.StartDate, i.EndDate, false, true, Currency: currency, RateMode: mode, FixedRate: fixedRate);
        var first = RecurringVoucher.Next(new RecurringVoucher.Rule(i.Frequency, i.DayOfMonth, i.StartDate, i.EndDate), i.StartDate.AddDays(-1))?.Date ?? i.StartDate;
        var lines = (i.Lines ?? []).Select(l => new LineRow(Clean(l.DebitAccount), Clean(l.CreditAccount), l.Amount, Clean(l.Description), l.PartnerId, l.JobId)).ToList();
        var items = ItemRows(i);
        foreach (var date in new[] { first, DateTime.Today })
        {
            await tx.SaveAsync("tpl");
            try
            {
                // Lưu thử (nháp) chỉ để kiểm tài khoản / đối tượng / mặt hàng / số lẻ — tỷ giá thật lấy lúc lập từng kỳ.
                var testRate = currency == "VND" ? 1 : fixedRate ?? 1;
                if (trade) await trades.SaveInTxAsync(conn, tx, companyId, userId, await TradeInputAsync(conn, tx, companyId, t, items, date, false, testRate));
                else await vouchers.SaveInTxAsync(conn, tx, companyId, userId, Input(t, lines, date, false, testRate));
                await tx.RollbackAsync("tpl");
                return;
            }
            catch (ErpException ex) when (date == first && (ex.Message.Contains("khoá sổ") || ex.Message.Contains("trước ngày bắt đầu sử dụng")))
            {
                await tx.RollbackAsync("tpl");   // kỳ đầu đã khoá / trước ngày dùng phần mềm → thử lại với ngày hôm nay
            }
            catch
            {
                await tx.RollbackAsync("tpl");
                throw;
            }
        }
    }

    private static object Params(int companyId, int userId, VoucherTemplateInput i) => new
    {
        companyId, uid = userId, Name = i.Name.Trim(), i.VoucherType, i.PartnerId, ContactPerson = Clean(i.ContactPerson), Description = Clean(i.Description),
        // HD / MH: header_account = TK công nợ (trống = 131 / 331).
        HeaderAccount = i.VoucherType is "PK" or "BC" or "BN" ? null : Clean(i.HeaderAccount), BankAccountId = i.VoucherType is "BC" or "BN" ? i.BankAccountId : null,
        i.Frequency, i.DayOfMonth, StartDate = i.StartDate.Date, EndDate = i.EndDate?.Date, i.AutoPost, i.IsActive, i.AutoGenerate,
        Currency = RateParams(i).Currency, RateMode = RateParams(i).Mode, FixedRate = RateParams(i).FixedRate,
    };

    /// <summary>Loại tiền (trống = VND) + cách lấy tỷ giá; mẫu VND luôn "day", tỷ giá cố định chỉ giữ khi chọn "fixed".</summary>
    private static (string Currency, string Mode, decimal? FixedRate) RateParams(VoucherTemplateInput i)
    {
        var currency = string.IsNullOrWhiteSpace(i.Currency) ? "VND" : i.Currency.Trim().ToUpperInvariant();
        var mode = currency == "VND" || string.IsNullOrWhiteSpace(i.RateMode) ? "day" : i.RateMode.Trim();
        return (currency, mode, mode == "fixed" ? i.FixedRate : null);
    }

    private static Task SaveLines(NpgsqlConnection conn, NpgsqlTransaction tx, int templateId, VoucherTemplateInput i)
        => IsTrade(i.VoucherType)
            ? SaveLines(conn, tx, templateId, [], (i.Items ?? []).ToList())
            : SaveLines(conn, tx, templateId, i.Lines ?? [], []);

    private static List<ItemRow> ItemRows(VoucherTemplateInput i)
        => (i.Items ?? []).Select(l => new ItemRow(l.ItemId, l.WarehouseId, Clean(l.Description), l.Quantity, l.UnitPrice ?? 0, l.DiscountRate is > 0 ? l.DiscountRate : null,
            l.VatRate, Clean(l.Account), l.JobId)).ToList();

    private static async Task SaveLines(NpgsqlConnection conn, NpgsqlTransaction tx, int templateId, List<VoucherTemplateLineInput> lines, List<VoucherTemplateItemInput> items)
    {
        for (var k = 0; k < items.Count; k++)
            await conn.ExecuteAsync("""
                insert into voucher_template_items(template_id, line_no, item_id, warehouse_id, description, quantity, unit_price, discount_rate, vat_rate, account, job_id)
                values (@templateId, @no, @ItemId, @WarehouseId, @desc, @Quantity, @price, @disc, @VatRate, @acc, @JobId)
                """, new { templateId, no = k + 1, items[k].ItemId, items[k].WarehouseId, desc = Clean(items[k].Description), items[k].Quantity,
                price = items[k].UnitPrice ?? 0, disc = items[k].DiscountRate is > 0 ? items[k].DiscountRate : null, items[k].VatRate, acc = Clean(items[k].Account),
                items[k].JobId }, tx);
        for (var k = 0; k < lines.Count; k++)
            await conn.ExecuteAsync("""
                insert into voucher_template_lines(template_id, line_no, debit_account, credit_account, amount, description, partner_id, job_id)
                values (@templateId, @no, @d, @c, @a, @desc, @p, @j)
                """, new { templateId, no = k + 1, d = Clean(lines[k].DebitAccount), c = Clean(lines[k].CreditAccount), a = lines[k].Amount,
                desc = Clean(lines[k].Description), p = lines[k].PartnerId, j = lines[k].JobId }, tx);
    }

    private static async Task<List<TplRow>> Templates(IDbConnection conn, IDbTransaction? tx, int companyId, int? id)
        => (await conn.QueryAsync<TplRow>("""
            select id as "Id", name as "Name", voucher_type as "VoucherType", partner_id as "PartnerId", contact_person as "ContactPerson", description as "Description",
                   header_account as "HeaderAccount", bank_account_id as "BankAccountId", frequency as "Frequency", day_of_month as "DayOfMonth",
                   start_date::timestamp as "StartDate", end_date::timestamp as "EndDate", auto_post as "AutoPost", is_active as "IsActive",
                   auto_generate as "AutoGenerate", auto_after::timestamp as "AutoAfter", auto_error as "AutoError", auto_error_at as "AutoErrorAt",
                   coalesce(updated_by, created_by) as "Owner", trim(currency) as "Currency", rate_mode as "RateMode", fixed_rate as "FixedRate"
            from voucher_templates where company_id = @companyId and (@id::int is null or id = @id) order by name, id
            """, new { companyId, id }, tx)).ToList();

    private static async Task<List<ItemRow>> Items(IDbConnection conn, IDbTransaction? tx, int templateId)
        => (await conn.QueryAsync<ItemRow>("""
            select item_id as "ItemId", warehouse_id as "WarehouseId", description as "Description", quantity as "Quantity", unit_price as "UnitPrice",
                   discount_rate as "DiscountRate", vat_rate as "VatRate", account as "Account", job_id as "JobId"
            from voucher_template_items where template_id = @templateId order by line_no
            """, new { templateId }, tx)).ToList();

    /// <summary>Số tiền mỗi mẫu (dòng hạch toán; mẫu hoá đơn = tiền hàng sau chiết khấu + thuế GTGT, ước tính theo mẫu) và số dòng.</summary>
    private static async Task<Dictionary<int, (decimal Amount, int Lines)>> Totals(IDbConnection conn, IDbTransaction? tx, int companyId)
        => (await conn.QueryAsync<(int Id, decimal Amount, int Lines)>("""
            select t.id,
                   coalesce((select sum(l.amount) from voucher_template_lines l where l.template_id = t.id), 0)
                 + coalesce((select sum(round(i.quantity * i.unit_price * (1 - coalesce(i.discount_rate, 0) / 100) * (1 + coalesce(i.vat_rate, 0) / 100), 2))
                             from voucher_template_items i where i.template_id = t.id), 0),
                   ((select count(*) from voucher_template_lines l where l.template_id = t.id) + (select count(*) from voucher_template_items i where i.template_id = t.id))::int
            from voucher_templates t where t.company_id = @companyId
            """, new { companyId }, tx)).ToDictionary(x => x.Id, x => (x.Amount, x.Lines));

    private static async Task<List<LineRow>> Lines(IDbConnection conn, IDbTransaction? tx, int templateId)
        => (await conn.QueryAsync<LineRow>("""
            select debit_account as "DebitAccount", credit_account as "CreditAccount", amount as "Amount", description as "Description",
                   partner_id as "PartnerId", job_id as "JobId"
            from voucher_template_lines where template_id = @templateId order by line_no
            """, new { templateId }, tx)).ToList();

    private static async Task<Dictionary<int, string>> PartnerNames(IDbConnection conn, int companyId, IEnumerable<int?> ids)
        => (await conn.QueryAsync<(int Id, string Label)>("select id, code || ' — ' || name from partners where company_id = @companyId and id = any(@ids)",
            new { companyId, ids = ids.OfType<int>().Distinct().ToArray() })).ToDictionary(x => x.Id, x => x.Label);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
