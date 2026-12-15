using ClosedXML.Excel;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ConstructionInput(int ContractId, int JobId, string BillingMethod, string ProgressMethod, string? RevenueAccount, string? BillingAccount,
    string? WipAccount, string? CostAccount, string? DirectAccounts, string? PhysicalUnit, decimal? PhysicalTotal, decimal PriorCost, decimal PriorRevenue,
    decimal PriorCostRecognized, decimal PriorBilled, string? Status, string? Note);

public sealed record ConstructionEstimateInput(DateTime EffectiveDate, decimal BaseRevenue, decimal TotalCost, string? Reason);

public sealed record ConstructionVariationInput(string Kind, string? Description, decimal Amount, decimal CostChange);

public sealed record ConstructionDecisionInput(string Status, DateTime? Date, string? Note);

public sealed record ConstructionPeriodInput(DateTime PeriodEnd, bool Reliable, decimal ExcludedCost, string? ExcludedNote, decimal? SurveyPercent,
    decimal? PhysicalDone, string? Evidence, decimal? RecoverableCost);

/// <summary>
/// Hợp đồng xây dựng theo Chuẩn mực kế toán số 15 (168): thiết lập trên hợp đồng bán + vụ việc, dự toán theo lần điều chỉnh, khoản thay đổi / thưởng / thanh
/// toán khác chờ chấp thuận, kỳ ghi nhận doanh thu – giá vốn theo phần hoàn thành (phiếu kế toán phần chênh lệch luỹ kế), báo cáo trình bày đoạn 37–41.
/// </summary>
public static class ConstructionEndpoints
{
    private const int MinReason = 10;

    internal sealed class Cc
    {
        public int Id { get; set; }
        public int CompanyId { get; set; }
        public int ContractId { get; set; }
        public string ContractCode { get; set; } = "";
        public string ContractName { get; set; } = "";
        public int PartnerId { get; set; }
        public string PartnerCode { get; set; } = "";
        public string PartnerName { get; set; } = "";
        public decimal ContractValue { get; set; }
        public DateTime SignDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int JobId { get; set; }
        public string JobCode { get; set; } = "";
        public string JobName { get; set; } = "";
        public string BillingMethod { get; set; } = "";
        public string ProgressMethod { get; set; } = "";
        public string RevenueAccount { get; set; } = "";
        public string BillingAccount { get; set; } = "";
        public string WipAccount { get; set; } = "";
        public string CostAccount { get; set; } = "";
        public string DirectAccounts { get; set; } = "";
        public string? PhysicalUnit { get; set; }
        public decimal? PhysicalTotal { get; set; }
        public decimal PriorCost { get; set; }
        public decimal PriorRevenue { get; set; }
        public decimal PriorCostRecognized { get; set; }
        public decimal PriorBilled { get; set; }
        public string Status { get; set; } = "";
        public string? Note { get; set; }
    }

    private const string CcSql = """
        select x.id, x.company_id, x.contract_id, k.code as contract_code, k.name as contract_name, k.partner_id, p.code as partner_code, p.name as partner_name,
               k.value as contract_value, k.sign_date::timestamp as sign_date, k.end_date::timestamp as end_date, x.job_id, j.code as job_code, j.name as job_name,
               x.billing_method, x.progress_method, x.revenue_account, x.billing_account, x.wip_account, x.cost_account, x.direct_accounts, x.physical_unit,
               x.physical_total, x.prior_cost, x.prior_revenue, x.prior_cost_recognized, x.prior_billed, x.status, x.note
        from construction_contracts x join contracts k on k.id = x.contract_id join partners p on p.id = k.partner_id join jobs j on j.id = x.job_id
        """;

    private static async Task<Cc> LoadAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Cc>(CcSql + "\nwhere x.id = @id and x.company_id = @companyId", new { id, companyId }, tx)
           ?? throw new ErpException("Không tìm thấy hợp đồng xây dựng.", 404);

    /// <summary>Số liệu sổ của hợp đồng tại ngày: chi phí đã phát sinh, TK chi phí trực tiếp chưa kết chuyển, hoá đơn theo tiến độ (337), doanh thu theo hoá đơn.</summary>
    internal sealed record Book(decimal CostIncurred, decimal Unallocated, decimal Billed, decimal InvoicedRevenue);

    internal static async Task<Book> BookAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, Cc c, DateTime at)
    {
        var direct = Construction.Prefixes(c.DirectAccounts).Select(p => p + "%").ToArray();
        var r = await conn.QuerySingleAsync<(decimal Wip, decimal Direct, decimal Billed, decimal Revenue)>("""
            with rec as (select voucher_id from construction_periods where construction_id = @id and voucher_id is not null)
            select coalesce(sum(le.debit) filter (where le.account like @wip and le.job_id = @job and le.voucher_id not in (select voucher_id from rec)), 0),
                   coalesce(sum(le.debit - le.credit) filter (where le.account like any(@direct) and le.job_id = @job), 0),
                   coalesce(sum(le.credit - le.debit) filter (where le.account like @bill and (v.contract_id = @contract or le.job_id = @job)
                                                               and le.voucher_id not in (select voucher_id from rec)), 0),
                   coalesce(sum(le.credit - le.debit) filter (where le.account like @rev and (v.contract_id = @contract or le.job_id = @job)
                                                               and le.voucher_id not in (select voucher_id from rec) and le.voucher_type <> 'KC'), 0)
            from ledger_entries le join vouchers v on v.id = le.voucher_id
            where le.company_id = @company and le.posting_date <= @at::date
              and (le.job_id = @job or v.contract_id = @contract)
            """, new { id = c.Id, job = c.JobId, contract = c.ContractId, company = c.CompanyId, at = at.Date, wip = c.WipAccount + "%", direct,
                   bill = c.BillingAccount + "%", rev = c.RevenueAccount + "%" }, tx);
        return new(c.PriorCost + r.Wip + r.Direct, r.Direct, c.PriorBilled + r.Billed, (c.BillingMethod == "volume" ? c.PriorRevenue : 0) + r.Revenue);
    }

    /// <summary>Tổng doanh thu / chi phí dự toán tại ngày: lần dự toán mới nhất có hiệu lực + khoản thay đổi đã chấp thuận đến ngày đó.</summary>
    internal static async Task<(decimal Revenue, decimal Cost, bool HasEstimate)> TotalsAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int id, DateTime at)
    {
        var e = await conn.QueryFirstOrDefaultAsync<(decimal Revenue, decimal Cost)?>("""
            select base_revenue, total_cost from construction_estimates where construction_id = @id and effective_date <= @at::date order by effective_date desc limit 1
            """, new { id, at = at.Date }, tx);
        var v = await conn.QuerySingleAsync<(decimal Revenue, decimal Cost)>("""
            select coalesce(sum(amount), 0), coalesce(sum(cost_change), 0) from construction_variations
            where construction_id = @id and status = 'approved' and decided_date <= @at::date
            """, new { id, at = at.Date }, tx);
        return e is { } x ? (x.Revenue + v.Revenue, x.Cost + v.Cost, true) : (v.Revenue, v.Cost, false);
    }

    private sealed class PeriodRow
    {
        public int Id { get; set; }
        public DateTime PeriodEnd { get; set; }
        public decimal CumRevenue { get; set; }
        public decimal CumCost { get; set; }
        public long? VoucherId { get; set; }
    }

    private static async Task<PeriodRow?> LastPeriodAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int id, DateTime? before = null)
        => await conn.QueryFirstOrDefaultAsync<PeriodRow>("""
            select id, period_end::timestamp as period_end, cum_revenue, cum_cost, voucher_id from construction_periods
            where construction_id = @id and (@before::date is null or period_end < @before::date) order by period_end desc limit 1
            """, new { id, before = before?.Date }, tx);

    internal sealed record Computed(Cc Contract, ConstructionPeriodInput Input, Book Book, decimal TotalRevenue, decimal TotalCost, bool HasEstimate,
        decimal PrevRevenue, decimal PrevCost, DateTime? PrevEnd, Construction.Result Result);

    private static async Task<Computed> ComputeAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, Cc c, ConstructionPeriodInput i)
    {
        var end = i.PeriodEnd.Date;
        var book = await BookAsync(conn, tx, c, end);
        var (rev, cost, has) = await TotalsAsync(conn, tx, c.Id, end);
        var prev = await LastPeriodAsync(conn, tx, c.Id, end);
        var input = new Construction.Inputs(c.BillingMethod, c.ProgressMethod, i.Reliable, rev, cost, book.CostIncurred, i.ExcludedCost, i.SurveyPercent,
            i.PhysicalDone, c.PhysicalTotal, i.RecoverableCost, book.InvoicedRevenue, prev?.CumRevenue ?? c.PriorRevenue, prev?.CumCost ?? c.PriorCostRecognized);
        if (i.Reliable && !has) throw new ErpException("Chưa có dự toán (doanh thu hợp đồng, tổng chi phí) có hiệu lực đến ngày cuối kỳ.");
        var res = Construction.Compute(input);
        if (book.Unallocated != 0)
            res.Warnings.Insert(0, $"Còn {book.Unallocated:#,0} chi phí trên TK {c.DirectAccounts} của vụ việc {c.JobCode} chưa kết chuyển vào TK {c.WipAccount} — "
                                   + "kết chuyển chi phí trước khi ghi nhận giá vốn.");
        return new(c, i, book, rev, cost, has, prev?.CumRevenue ?? c.PriorRevenue, prev?.CumCost ?? c.PriorCostRecognized, prev?.PeriodEnd, res);
    }

    private static object Shape(Computed d) => new
    {
        period_end = d.Input.PeriodEnd.Date, prev_end = d.PrevEnd, reliable = d.Input.Reliable, total_revenue = d.TotalRevenue, total_cost = d.TotalCost,
        has_estimate = d.HasEstimate, expected_profit = d.Result.ExpectedProfit, cost_incurred = d.Book.CostIncurred, unallocated = d.Book.Unallocated,
        excluded_cost = d.Input.ExcludedCost, percent = d.Result.Percent, billed = d.Book.Billed, invoiced_revenue = d.Book.InvoicedRevenue,
        prev_revenue = d.PrevRevenue, prev_cost = d.PrevCost, cum_revenue = d.Result.CumRevenue, cum_cost = d.Result.CumCost,
        revenue_this = d.Result.RevenueThis, cost_this = d.Result.CostThis,
        progress_receivable = Construction.Progress(d.Result.CumRevenue, d.Book.Billed).Receivable,
        progress_payable = Construction.Progress(d.Result.CumRevenue, d.Book.Billed).Payable,
        wip_after = d.Book.CostIncurred - d.Result.CumCost,
        entries = Construction.Entries(d.Contract.BillingMethod, d.Result.RevenueThis, d.Result.CostThis, d.Contract.BillingAccount, d.Contract.RevenueAccount,
            d.Contract.CostAccount, d.Contract.WipAccount).Select(e => new { debit = e.Debit, credit = e.Credit, amount = e.Amount, description = e.Description }),
        warnings = d.Result.Warnings,
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/construction").RequireAuthorization().CompanyScope();

        g.MapGet("/meta", () => Results.Ok(new
        {
            billing_methods = Construction.BillingMethods.Select(k => new { code = k.Key, name = k.Value }),
            progress_methods = Construction.ProgressMethods.Select(k => new { code = k.Key, name = k.Value }),
            variation_kinds = Construction.VariationKinds.Select(k => new { code = k.Key, name = k.Value }),
        })).RequirePerm(Perm.ReportView);

        // Danh sách + số liệu luỹ kế đến ngày (kỳ ghi nhận gần nhất ≤ ngày, sổ tại ngày).
        g.MapGet("", async (HttpContext ctx, Db db, DateTime? asOf) => Results.Ok(await ListAsync(db, ctx.CompanyId(), (asOf ?? DateTime.Today).Date)))
            .RequirePerm(Perm.ReportView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var c = await LoadAsync(conn, null, ctx.CompanyId(), id);
            var estimates = await conn.QueryAsync("""
                select e.id, e.effective_date::timestamp as effective_date, e.base_revenue, e.total_cost, e.reason, e.created_at, u.full_name as created_by_name
                from construction_estimates e left join users u on u.id = e.created_by where e.construction_id = @id order by e.effective_date
                """, new { id });
            var variations = await conn.QueryAsync("""
                select v.id, v.kind, v.description, v.amount, v.cost_change, v.status, v.decided_date::timestamp as decided_date, v.decision_note,
                       d.full_name as decided_by_name, v.created_at, u.full_name as created_by_name
                from construction_variations v left join users u on u.id = v.created_by left join users d on d.id = v.decided_by
                where v.construction_id = @id order by v.id
                """, new { id });
            var periods = await conn.QueryAsync("""
                select p.id, p.period_end::timestamp as period_end, p.method, p.reliable, p.total_revenue, p.total_cost, p.cost_incurred, p.excluded_cost,
                       p.excluded_note, p.survey_percent, p.physical_done, p.evidence, p.recoverable_cost, p.percent, p.billed, p.invoiced_revenue, p.cum_revenue,
                       p.cum_cost, p.revenue_this, p.cost_this, p.voucher_id, v.voucher_no, v.status as voucher_status, p.created_at, u.full_name as created_by_name
                from construction_periods p left join vouchers v on v.id = p.voucher_id left join users u on u.id = p.created_by
                where p.construction_id = @id order by p.period_end
                """, new { id });
            return Results.Ok(new { contract = c, estimates, variations, periods });
        }).RequirePerm(Perm.ReportView);

        // Hợp đồng bán chưa thiết lập + vụ việc chưa gắn hợp đồng xây dựng (chọn khi thiết lập).
        g.MapGet("/options", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var contracts = await conn.QueryAsync("""
                select k.id, k.code, k.name, k.value, k.job_id, p.code as partner_code, p.name as partner_name from contracts k join partners p on p.id = k.partner_id
                where k.company_id = @companyId and k.kind = 'sale' and k.status <> 'cancelled'
                  and not exists (select 1 from construction_contracts x where x.contract_id = k.id) order by k.code
                """, new { companyId });
            var jobs = await conn.QueryAsync("""
                select j.id, j.code, j.name from jobs j where j.company_id = @companyId and j.is_active
                  and not exists (select 1 from construction_contracts x where x.job_id = j.id) order by j.code
                """, new { companyId });
            return Results.Ok(new { contracts, jobs });
        }).RequirePerm(Perm.ReportView);

        g.MapPost("", (HttpContext ctx, Db db, ConstructionInput i) => SaveAsync(ctx, db, null, i)).RequirePerm(Perm.VoucherEdit);
        g.MapPut("/{id:int}", (HttpContext ctx, Db db, int id, ConstructionInput i) => SaveAsync(ctx, db, id, i)).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, ctx.CompanyId(), id);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from construction_periods where construction_id = @id)", new { id }, tx))
                throw new ErpException("Hợp đồng đã có kỳ ghi nhận — xoá các kỳ trước (hoặc chuyển sang đã hoàn thành).", 409);
            await conn.ExecuteAsync("delete from construction_contracts where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "delete", "construction", id, $"Hợp đồng xây dựng {c.ContractCode}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- dự toán
        g.MapPost("/{id:int}/estimates", async (HttpContext ctx, Db db, int id, ConstructionEstimateInput i) =>
        {
            var reason = i.Reason?.Trim() ?? "";
            if (reason.Length < MinReason) throw new ErpException($"Ghi căn cứ / lý do lập hoặc điều chỉnh dự toán (ít nhất {MinReason} ký tự).");
            if (i.BaseRevenue < 0 || i.TotalCost < 0) throw new ErpException("Doanh thu, chi phí dự toán không được âm.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, ctx.CompanyId(), id);
            var last = await LastPeriodAsync(conn, tx, id);
            if (last is not null && i.EffectiveDate.Date <= last.PeriodEnd)
                throw new ErpException($"Đã ghi nhận đến ngày {last.PeriodEnd:dd'/'MM'/'yyyy} — dự toán điều chỉnh có hiệu lực sau ngày đó (thay đổi ước tính áp dụng từ kỳ thay đổi, đoạn 36).", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from construction_estimates where construction_id = @id and effective_date = @d::date)",
                    new { id, d = i.EffectiveDate.Date }, tx))
                throw new ErpException("Đã có dự toán có hiệu lực cùng ngày.", 409);
            var eid = await conn.ExecuteScalarAsync<int>("""
                insert into construction_estimates(construction_id, effective_date, base_revenue, total_cost, reason, created_by)
                values (@id, @d::date, @r, @c, @reason, @u) returning id
                """, new { id, d = i.EffectiveDate.Date, r = i.BaseRevenue, c = i.TotalCost, reason, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "estimate", "construction", id,
                $"{c.ContractCode}: dự toán từ {i.EffectiveDate:dd'/'MM'/'yyyy} doanh thu {i.BaseRevenue:0}, chi phí {i.TotalCost:0} — {reason}");
            await tx.CommitAsync();
            return Results.Ok(new { id = eid });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}/estimates/{eid:int}", async (HttpContext ctx, Db db, int id, int eid) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, ctx.CompanyId(), id);
            var d = await conn.ExecuteScalarAsync<DateTime?>("select effective_date::timestamp from construction_estimates where id = @eid and construction_id = @id",
                new { eid, id }, tx) ?? throw new ErpException("Không tìm thấy dự toán.", 404);
            var last = await LastPeriodAsync(conn, tx, id);
            if (last is not null && d <= last.PeriodEnd) throw new ErpException("Dự toán đã dùng cho kỳ ghi nhận — xoá các kỳ đó trước.", 409);
            await conn.ExecuteAsync("delete from construction_estimates where id = @eid", new { eid }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "estimate-delete", "construction", id, $"{c.ContractCode}: xoá dự toán từ {d:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- khoản thay đổi / thưởng / thanh toán khác
        g.MapPost("/{id:int}/variations", async (HttpContext ctx, Db db, int id, ConstructionVariationInput i) =>
        {
            if (!Construction.VariationKinds.ContainsKey(i.Kind ?? "")) throw new ErpException("Loại khoản không hợp lệ.");
            var desc = i.Description?.Trim() ?? "";
            if (desc.Length < MinReason) throw new ErpException($"Ghi nội dung khoản (ít nhất {MinReason} ký tự).");
            if (i.Amount == 0 && i.CostChange == 0) throw new ErpException("Nhập số thay đổi doanh thu hoặc chi phí.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, ctx.CompanyId(), id);
            var vid = await conn.ExecuteScalarAsync<int>("""
                insert into construction_variations(construction_id, kind, description, amount, cost_change, created_by) values (@id, @kind, @desc, @a, @cc, @u) returning id
                """, new { id, kind = i.Kind, desc, a = i.Amount, cc = i.CostChange, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "variation", "construction", id, $"{c.ContractCode}: {desc} ({i.Amount:0})");
            await tx.CommitAsync();
            return Results.Ok(new { id = vid });
        }).RequirePerm(Perm.VoucherEdit);

        // Chấp thuận khi đủ điều kiện đoạn 13–15 (khách hàng chấp thuận / chắc chắn đạt chỉ tiêu thưởng / khách hàng đồng ý bồi thường); người lập không tự duyệt.
        g.MapPost("/variations/{vid:int}/decide", async (HttpContext ctx, Db db, int vid, ConstructionDecisionInput i) =>
        {
            if (i.Status is not ("approved" or "rejected" or "pending")) throw new ErpException("Trạng thái không hợp lệ.");
            var note = i.Note?.Trim() ?? "";
            if (note.Length < MinReason) throw new ErpException($"Ghi căn cứ (văn bản chấp thuận, biên bản…) ít nhất {MinReason} ký tự.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await conn.QuerySingleOrDefaultAsync<(int ConstructionId, string Status, int? CreatedBy, DateTime? Decided)?>(
                "select construction_id, status, created_by, decided_date::timestamp from construction_variations where id = @vid for update", new { vid }, tx)
                ?? throw new ErpException("Không tìm thấy khoản thay đổi.", 404);
            var c = await LoadAsync(conn, tx, ctx.CompanyId(), v.ConstructionId);
            if (i.Status != "pending" && v.CreatedBy == ctx.UserId() && !ctx.User.IsAdmin())
                throw new ErpException("Người lập không tự chấp thuận / từ chối khoản thay đổi.", 403);
            var last = await LastPeriodAsync(conn, tx, c.Id);
            var date = i.Status == "pending" ? (DateTime?)null : (i.Date ?? throw new ErpException("Chọn ngày chấp thuận / từ chối.")).Date;
            if (last is not null && ((date is { } d && d <= last.PeriodEnd) || (v.Status == "approved" && v.Decided <= last.PeriodEnd)))
                throw new ErpException($"Đã ghi nhận đến ngày {last.PeriodEnd:dd'/'MM'/'yyyy} — ngày chấp thuận / khoản đã tính phải sau kỳ ghi nhận cuối.", 409);
            await conn.ExecuteAsync("""
                update construction_variations set status = @s, decided_date = @date::date, decided_by = case when @s = 'pending' then null else @u end,
                       decision_note = @note where id = @vid
                """, new { vid, s = i.Status, date, u = ctx.UserId(), note }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "variation-" + i.Status, "construction", c.Id, $"{c.ContractCode}: khoản #{vid} — {note}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/variations/{vid:int}", async (HttpContext ctx, Db db, int vid) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await conn.QuerySingleOrDefaultAsync<(int ConstructionId, string Status)?>(
                "select construction_id, status from construction_variations where id = @vid", new { vid }, tx) ?? throw new ErpException("Không tìm thấy khoản thay đổi.", 404);
            var c = await LoadAsync(conn, tx, ctx.CompanyId(), v.ConstructionId);
            if (v.Status != "pending") throw new ErpException("Chỉ xoá được khoản chưa quyết định.", 409);
            await conn.ExecuteAsync("delete from construction_variations where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "variation-delete", "construction", c.Id, $"{c.ContractCode}: xoá khoản #{vid}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- kỳ ghi nhận
        g.MapPost("/{id:int}/preview", async (HttpContext ctx, Db db, int id, ConstructionPeriodInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var c = await LoadAsync(conn, null, ctx.CompanyId(), id);
            return Results.Ok(Shape(await ComputeAsync(conn, null, c, i)));
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/{id:int}/periods", async (HttpContext ctx, Db db, VoucherService vs, int id, ConstructionPeriodInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select 1 from construction_contracts where id = @id for update", new { id }, tx);
            var c = await LoadAsync(conn, tx, companyId, id);
            if (c.Status != "active") throw new ErpException("Hợp đồng đã hoàn thành — mở lại để ghi nhận thêm.", 409);
            var end = i.PeriodEnd.Date;
            var last = await LastPeriodAsync(conn, tx, id);
            if (last is not null && end <= last.PeriodEnd) throw new ErpException($"Kỳ ghi nhận phải sau kỳ cuối ({last.PeriodEnd:dd'/'MM'/'yyyy}).", 409);
            if (c.ProgressMethod == "survey" && i.Reliable && c.BillingMethod == "plan" && (i.Evidence?.Trim().Length ?? 0) < MinReason)
                throw new ErpException($"Phương pháp đánh giá phần công việc: ghi căn cứ đánh giá (biên bản, người đánh giá…) ít nhất {MinReason} ký tự.");
            if (!i.Reliable && (i.Evidence?.Trim().Length ?? 0) < MinReason)
                throw new ErpException($"Kết quả không ước tính được đáng tin cậy: ghi lý do (ít nhất {MinReason} ký tự).");
            if (i.ExcludedCost > 0 && (i.ExcludedNote?.Trim().Length ?? 0) < MinReason)
                throw new ErpException($"Ghi nội dung chi phí loại trừ (vật liệu chưa lắp đặt, tạm ứng nhà thầu phụ… — đoạn 31) ít nhất {MinReason} ký tự.");
            var d = await ComputeAsync(conn, tx, c, i);
            if (d.Book.Unallocated != 0 && d.Result.CostThis != 0)
                throw new ErpException($"Còn {d.Book.Unallocated:#,0} chi phí trên TK {c.DirectAccounts} của vụ việc {c.JobCode} chưa kết chuyển vào TK {c.WipAccount} — kết chuyển trước.", 409);
            var entries = Construction.Entries(c.BillingMethod, d.Result.RevenueThis, d.Result.CostThis, c.BillingAccount, c.RevenueAccount, c.CostAccount, c.WipAccount);
            long? vid = null;
            if (entries.Count > 0)
            {
                var input = new VoucherInput("PK", null, end, end, c.PartnerId, null, null, null,
                    $"Ghi nhận doanh thu, chi phí hợp đồng xây dựng {c.ContractCode} theo phần công việc hoàn thành đến {end:dd'/'MM'/'yyyy}", "VND", 1, null, null, 0, true,
                    entries.Select(e => new VoucherLineInput(e.Debit, e.Credit, e.Amount, $"{e.Description} — {c.ContractCode}", c.PartnerId, c.JobId)).ToList());
                vid = await vs.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), input);
            }
            var pid = await conn.ExecuteScalarAsync<int>("""
                insert into construction_periods(construction_id, period_end, method, reliable, total_revenue, total_cost, cost_incurred, excluded_cost, excluded_note,
                    survey_percent, physical_done, evidence, recoverable_cost, percent, billed, invoiced_revenue, cum_revenue, cum_cost, revenue_this, cost_this,
                    voucher_id, created_by)
                values (@id, @end::date, @method, @reliable, @tr, @tc, @ci, @ex, @exn, @sp, @pd, @ev, @rc, @pct, @billed, @inv, @cr, @cc, @rt, @ct, @vid, @u) returning id
                """, new
            {
                id, end, method = c.BillingMethod == "volume" ? "volume" : c.ProgressMethod, reliable = i.Reliable, tr = d.TotalRevenue, tc = d.TotalCost,
                ci = d.Book.CostIncurred, ex = i.ExcludedCost, exn = i.ExcludedNote?.Trim(), sp = i.SurveyPercent, pd = i.PhysicalDone, ev = i.Evidence?.Trim(),
                rc = i.Reliable ? (decimal?)null : i.RecoverableCost ?? d.Book.CostIncurred, pct = d.Result.Percent, billed = d.Book.Billed, inv = d.Book.InvoicedRevenue,
                cr = d.Result.CumRevenue, cc = d.Result.CumCost, rt = d.Result.RevenueThis, ct = d.Result.CostThis, vid, u = ctx.UserId(),
            }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "period", "construction", id,
                $"{c.ContractCode} đến {end:dd'/'MM'/'yyyy}: doanh thu {d.Result.RevenueThis:0}, giá vốn {d.Result.CostThis:0}" + (d.Result.Percent is { } p ? $", hoàn thành {p:0.##}%" : ""));
            await tx.CommitAsync();
            var no = vid is long v ? await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @v", new { v }) : null;
            return Results.Ok(new { id = pid, voucher_id = vid, voucher_no = no, revenue_this = d.Result.RevenueThis, cost_this = d.Result.CostThis, warnings = d.Result.Warnings });
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/{id:int}/periods/{pid:int}", async (HttpContext ctx, Db db, int id, int pid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, companyId, id);
            var last = await LastPeriodAsync(conn, tx, id);
            if (last is null || last.Id != pid) throw new ErpException("Chỉ xoá được kỳ ghi nhận cuối cùng.", 409);
            if (last.VoucherId is long v) await VoucherService.DeleteInTxAsync(conn, tx, companyId, ctx.UserId(), v);
            await conn.ExecuteAsync("delete from construction_periods where id = @pid", new { pid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "period-delete", "construction", id, $"{c.ContractCode}: xoá kỳ ghi nhận {last.PeriodEnd:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapGet("/export", async (HttpContext ctx, Db db, DateTime? asOf) =>
        {
            var at = (asOf ?? DateTime.Today).Date;
            var rows = await ListAsync(db, ctx.CompanyId(), at);
            return Results.File(Excel(rows, at), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Hop dong xay dung {at:yyyyMMdd}.xlsx");
        }).RequirePerm(Perm.ReportView).DataExport(ExportKind.Data);
    }

    private static async Task<IResult> SaveAsync(HttpContext ctx, Db db, int? id, ConstructionInput i)
    {
        var companyId = ctx.CompanyId();
        if (!Construction.BillingMethods.ContainsKey(i.BillingMethod ?? "")) throw new ErpException("Cách thanh toán không hợp lệ.");
        if (!Construction.ProgressMethods.ContainsKey(i.ProgressMethod ?? "")) throw new ErpException("Phương pháp xác định phần hoàn thành không hợp lệ.");
        if (i.ProgressMethod == "physical" && i.PhysicalTotal is not > 0) throw new ErpException("Phương pháp khối lượng: nhập tổng khối lượng phải hoàn thành.");
        if (i.PriorCost < 0 || i.PriorRevenue < 0 || i.PriorCostRecognized < 0 || i.PriorBilled < 0) throw new ErpException("Số liệu trước khi dùng phần mềm không được âm.");
        var status = i.Status ?? "active";
        if (status is not ("active" or "done")) throw new ErpException("Trạng thái không hợp lệ.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var k = await conn.QuerySingleOrDefaultAsync<(string Kind, string Code)?>("select kind, code from contracts where id = @id and company_id = @companyId",
            new { id = i.ContractId, companyId }, tx) ?? throw new ErpException("Không tìm thấy hợp đồng.", 404);
        if (k.Kind != "sale") throw new ErpException("Hợp đồng xây dựng phải là hợp đồng bán (nhà thầu là bên bán).");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @j and company_id = @companyId)", new { j = i.JobId, companyId }, tx))
            throw new ErpException("Chọn vụ việc tập hợp chi phí của hợp đồng.");
        var accounts = await VoucherService.LoadAccounts(conn, tx, companyId);
        string Acc(string? v, string def, string label, string prefix)
        {
            var a = string.IsNullOrWhiteSpace(v) ? def : v.Trim();
            if (!a.StartsWith(prefix, StringComparison.Ordinal)) throw new ErpException($"{label} phải là TK {prefix}.");
            if (!accounts.TryGetValue(a, out var info) || !info.IsDetail || !info.IsActive) throw new ErpException($"{label}: {a} không phải TK chi tiết đang dùng.");
            return a;
        }
        var revenue = Acc(i.RevenueAccount, "5112", "TK doanh thu", "511");
        var billing = Acc(i.BillingAccount, "337", "TK thanh toán theo tiến độ", "337");
        var wip = Acc(i.WipAccount, "154", "TK chi phí dở dang", "154");
        var cost = Acc(i.CostAccount, "632", "TK giá vốn", "632");
        var direct = string.Join(",", Construction.Prefixes(i.DirectAccounts ?? "621,622,623,627"));
        foreach (var p in Construction.Prefixes(direct))
            if (!p.All(char.IsAsciiDigit) || !p.StartsWith('6')) throw new ErpException($"TK chi phí trực tiếp '{p}' không hợp lệ (TK loại 6).");
        if (id is int cid)
        {
            var old = await LoadAsync(conn, tx, companyId, cid);
            var hasPeriods = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from construction_periods where construction_id = @cid)", new { cid }, tx);
            if (hasPeriods && (old.ContractId != i.ContractId || old.JobId != i.JobId || old.BillingMethod != i.BillingMethod || old.ProgressMethod != i.ProgressMethod
                               || old.RevenueAccount != revenue || old.BillingAccount != billing || old.WipAccount != wip || old.CostAccount != cost
                               || old.PriorCost != i.PriorCost || old.PriorRevenue != i.PriorRevenue || old.PriorCostRecognized != i.PriorCostRecognized
                               || old.PriorBilled != i.PriorBilled || old.PhysicalTotal != i.PhysicalTotal))
                throw new ErpException("Hợp đồng đã có kỳ ghi nhận — chỉ sửa được trạng thái, TK chi phí trực tiếp, đơn vị khối lượng, ghi chú (xoá các kỳ để sửa thiết lập).", 409);
            await conn.ExecuteAsync("""
                update construction_contracts set contract_id = @ContractId, job_id = @JobId, billing_method = @BillingMethod, progress_method = @ProgressMethod,
                       revenue_account = @revenue, billing_account = @billing, wip_account = @wip, cost_account = @cost, direct_accounts = @direct,
                       physical_unit = @PhysicalUnit, physical_total = @PhysicalTotal, prior_cost = @PriorCost, prior_revenue = @PriorRevenue,
                       prior_cost_recognized = @PriorCostRecognized, prior_billed = @PriorBilled, status = @status, note = @note, updated_by = @u, updated_at = now()
                where id = @cid
                """, new { cid, i.ContractId, i.JobId, i.BillingMethod, i.ProgressMethod, revenue, billing, wip, cost, direct, i.PhysicalUnit, i.PhysicalTotal,
                       i.PriorCost, i.PriorRevenue, i.PriorCostRecognized, i.PriorBilled, status, note = i.Note?.Trim(), u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "construction", cid, $"Hợp đồng xây dựng {k.Code}");
            await tx.CommitAsync();
            return Results.Ok(new { id = cid });
        }
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from construction_contracts where contract_id = @c or job_id = @j)",
                new { c = i.ContractId, j = i.JobId }, tx))
            throw new ErpException("Hợp đồng / vụ việc đã gắn một hợp đồng xây dựng khác.", 409);
        var nid = await conn.ExecuteScalarAsync<int>("""
            insert into construction_contracts(company_id, contract_id, job_id, billing_method, progress_method, revenue_account, billing_account, wip_account,
                cost_account, direct_accounts, physical_unit, physical_total, prior_cost, prior_revenue, prior_cost_recognized, prior_billed, status, note, created_by)
            values (@companyId, @ContractId, @JobId, @BillingMethod, @ProgressMethod, @revenue, @billing, @wip, @cost, @direct, @PhysicalUnit, @PhysicalTotal,
                @PriorCost, @PriorRevenue, @PriorCostRecognized, @PriorBilled, @status, @note, @u) returning id
            """, new { companyId, i.ContractId, i.JobId, i.BillingMethod, i.ProgressMethod, revenue, billing, wip, cost, direct, i.PhysicalUnit, i.PhysicalTotal,
                   i.PriorCost, i.PriorRevenue, i.PriorCostRecognized, i.PriorBilled, status, note = i.Note?.Trim(), u = ctx.UserId() }, tx);
        await conn.ExecuteAsync("update contracts set job_id = coalesce(job_id, @j) where id = @c", new { j = i.JobId, c = i.ContractId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "construction", nid, $"Hợp đồng xây dựng {k.Code}");
        await tx.CommitAsync();
        return Results.Ok(new { id = nid });
    }

    internal sealed record ListRow(int Id, string ContractCode, string ContractName, string PartnerCode, string PartnerName, string JobCode, string BillingMethod,
        string ProgressMethod, string Status, decimal TotalRevenue, decimal TotalCost, decimal ExpectedProfit, decimal CostIncurred, decimal? Percent,
        DateTime? LastPeriod, decimal CumRevenue, decimal CumCost, decimal Billed, decimal ProgressReceivable, decimal ProgressPayable, decimal Wip,
        bool Stale, bool VoucherMissing, int PendingVariations);

    internal static async Task<List<ListRow>> ListAsync(Db db, int companyId, DateTime at)
    {
        await using var conn = await db.OpenAsync();
        var list = (await conn.QueryAsync<Cc>(CcSql + "\nwhere x.company_id = @companyId order by k.code", new { companyId })).ToList();
        var rows = new List<ListRow>();
        foreach (var c in list)
        {
            var last = await conn.QueryFirstOrDefaultAsync<(DateTime End, decimal Pct, decimal CumRevenue, decimal CumCost, decimal CostIncurred, long? VoucherId, bool HadVoucher)?>("""
                select period_end::timestamp, coalesce(percent, -1), cum_revenue, cum_cost, cost_incurred, voucher_id, (revenue_this <> 0 or cost_this <> 0)
                from construction_periods where construction_id = @id and period_end <= @at::date order by period_end desc limit 1
                """, new { id = c.Id, at });
            var book = await BookAsync(conn, null, c, at);
            var (rev, cost, _) = await TotalsAsync(conn, null, c.Id, at);
            var cumRevenue = c.BillingMethod == "volume" ? book.InvoicedRevenue : last?.CumRevenue ?? c.PriorRevenue;
            var cumCost = last?.CumCost ?? c.PriorCostRecognized;
            var (recv, pay) = Construction.Progress(cumRevenue, book.Billed);
            var stale = false;
            if (last is { } l)
            {
                var atLast = await BookAsync(conn, null, c, l.End);
                stale = atLast.CostIncurred != l.CostIncurred;
            }
            var pending = await conn.ExecuteScalarAsync<int>("select count(*)::int from construction_variations where construction_id = @id and status = 'pending'", new { id = c.Id });
            rows.Add(new(c.Id, c.ContractCode, c.ContractName, c.PartnerCode, c.PartnerName, c.JobCode, c.BillingMethod, c.ProgressMethod, c.Status, rev, cost, rev - cost,
                book.CostIncurred, last is { Pct: >= 0 } lp ? lp.Pct : null, last?.End, cumRevenue, cumCost, book.Billed, recv, pay, book.CostIncurred - cumCost, stale,
                last is { VoucherId: null, HadVoucher: true }, pending));
        }
        return rows;
    }

    /// <summary>Việc cần làm / kiểm tra khoá sổ: hợp đồng đang thực hiện có chi phí đến ngày mà chưa ghi nhận đến ngày đó.</summary>
    internal static async Task<List<(string Code, DateTime? Last)>> DueAsync(System.Data.IDbConnection conn, int companyId, DateTime at)
        => (await conn.QueryAsync<(string, DateTime?)>("""
            select k.code, (select max(p.period_end) from construction_periods p where p.construction_id = x.id)::timestamp
            from construction_contracts x join contracts k on k.id = x.contract_id
            where x.company_id = @companyId and x.status = 'active'
              and coalesce((select max(p.period_end) from construction_periods p where p.construction_id = x.id), date '0001-01-01') < @at::date
              and exists (select 1 from ledger_entries le where le.company_id = @companyId and le.job_id = x.job_id and le.posting_date <= @at::date
                          and le.posting_date > coalesce((select max(p.period_end) from construction_periods p where p.construction_id = x.id), date '0001-01-01'))
            order by k.code
            """, new { companyId, at = at.Date })).ToList();

    private static byte[] Excel(List<ListRow> rows, DateTime at)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Hop dong xay dung");
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 11;
        ws.Cell(1, 1).SetValue($"HỢP ĐỒNG XÂY DỰNG — TÌNH HÌNH GHI NHẬN DOANH THU, CHI PHÍ ĐẾN NGÀY {at:dd'/'MM'/'yyyy} (Chuẩn mực kế toán số 15)").Style.Font.SetBold();
        string[] h = ["Hợp đồng", "Khách hàng", "Vụ việc", "Cách thanh toán", "Tổng doanh thu", "Tổng chi phí dự toán", "Lãi (lỗ) dự kiến", "Chi phí đã phát sinh",
            "Tỷ lệ hoàn thành (%)", "Ghi nhận đến", "Doanh thu luỹ kế", "Giá vốn luỹ kế", "Hoá đơn theo tiến độ luỹ kế", "Phải thu theo tiến độ kế hoạch",
            "Phải trả theo tiến độ kế hoạch", "Chi phí dở dang"];
        for (var c = 0; c < h.Length; c++) ws.Cell(3, c + 1).SetValue(h[c]).Style.Font.SetBold().Alignment.SetWrapText().Fill.SetBackgroundColor(XLColor.FromHtml("#F2F2F2"));
        var r = 4;
        foreach (var x in rows)
        {
            ws.Cell(r, 1).SetValue($"{x.ContractCode} — {x.ContractName}");
            ws.Cell(r, 2).SetValue(x.PartnerName);
            ws.Cell(r, 3).SetValue(x.JobCode);
            ws.Cell(r, 4).SetValue(x.BillingMethod == "plan" ? "Theo tiến độ kế hoạch" : "Theo khối lượng thực hiện");
            decimal?[] v = [x.TotalRevenue, x.TotalCost, x.ExpectedProfit, x.CostIncurred, x.Percent, null, x.CumRevenue, x.CumCost, x.Billed, x.ProgressReceivable,
                x.ProgressPayable, x.Wip];
            for (var c = 0; c < v.Length; c++) if (v[c] is { } d) ws.Cell(r, 5 + c).SetValue(d).Style.NumberFormat.Format = c == 4 ? "0.00" : "#,##0";
            if (x.LastPeriod is { } lp) ws.Cell(r, 10).SetValue(lp.ToString("dd'/'MM'/'yyyy"));
            r++;
        }
        ws.Cell(r, 1).SetValue("Cộng").Style.Font.SetBold();
        foreach (var c in new[] { 5, 6, 7, 8, 11, 12, 13, 14, 15, 16 })
            ws.Cell(r, c).SetFormulaA1($"SUM({ws.Cell(4, c).Address}:{ws.Cell(r - 1, c).Address})").Style.Font.SetBold().NumberFormat.Format = "#,##0";
        ws.Column(1).Width = 40;
        ws.Column(2).Width = 28;
        for (var c = 3; c <= 16; c++) ws.Column(c).Width = 16;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
