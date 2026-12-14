using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Chỉ tiêu và dự báo doanh số (231). Doanh thu thuần tính như màn Phân hạng khách hàng (trade_lines.net_vnd của HD trừ TL đã ghi sổ, theo ngày ghi sổ);
/// giá trị cơ hội thắng theo ngày chốt. Pipeline có trọng số = Σ giá trị dự kiến × xác suất của cơ hội đang mở có ngày chốt dự kiến trong kỳ.
/// Xem: crm.view (không có crm.all → chỉ tiêu đơn vị, của mình / người mình quản lý, nhóm mình thuộc); giao chỉ tiêu: crm.edit + crm.all.
/// </summary>
public static class CrmTargetEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm").RequireAuthorization().CompanyScope();

        g.MapGet("/targets/subjects", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            return Results.Ok(new
            {
                salespeople = await conn.QueryAsync("select id, code, name from partners where company_id = @companyId and is_employee and is_active order by code", new { companyId }),
                owners = await conn.QueryAsync("""
                    select u.id, u.username as code, u.full_name as name from users u
                    where u.is_active and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)) order by u.full_name
                    """, new { companyId }),
                teams = await conn.QueryAsync("select id, name as code, name from crm_teams where company_id = @companyId and is_active order by name", new { companyId }),
            });
        }).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        g.MapGet("/targets", async (HttpContext ctx, Db db, int year, string? kind, int? no) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await ListAsync(conn, ctx.CompanyId(), await CrmScope.VisibleAsync(conn, ctx), ctx.UserId(), year, kind, no, CrmCareService.Today()));
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/targets", (HttpContext ctx, Db db, TargetInput input) => SaveAsync(ctx, db, null, input)).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);
        g.MapPut("/targets/{id:int}", (HttpContext ctx, Db db, int id, TargetInput input) => SaveAsync(ctx, db, id, input)).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);
        g.MapDelete("/targets/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var n = await conn.ExecuteAsync("delete from crm_targets where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() }, tx);
            if (n == 0) throw new ErpException("Không tìm thấy chỉ tiêu.", 404);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "delete", "crm-target", id.ToString());
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        // Dự báo: cơ hội đang mở theo tháng chốt dự kiến (giá trị, có trọng số), cơ hội thắng theo tháng; quá hạn chốt riêng. Theo phạm vi CRM.
        g.MapGet("/forecast", async (HttpContext ctx, Db db, int? months, int? ownerId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await ForecastAsync(conn, ctx.CompanyId(), await CrmScope.VisibleAsync(conn, ctx), ctx.UserId(), months ?? 6, ownerId, CrmCareService.Today()));
        }).RequirePerm(Perm.CrmView);
    }

    /// <summary>Chỉ tiêu trong năm (lọc kỳ) kèm thực hiện / tiến độ / dự báo, theo phạm vi xem (vis null = mọi chỉ tiêu). Dùng chung cho màn hình và trợ lý AI.</summary>
    public static async Task<List<object>> ListAsync(IDbConnection conn, int companyId, int[]? vis, int me, int year, string? kind, int? no, DateTime today)
    {
        var rows = (await conn.QueryAsync<Row>("""
            select t.id, t.year, t.period_kind, t.period_no, t.scope, t.subject_id, t.metric, t.amount, t.note,
                   case t.scope when 'company' then 'Cả đơn vị'
                                when 'salesperson' then (select p.code || ' — ' || p.name from partners p where p.id = t.subject_id)
                                when 'owner' then (select u.full_name from users u where u.id = t.subject_id)
                                else (select tm.name from crm_teams tm where tm.id = t.subject_id) end as subject_name
            from crm_targets t
            where t.company_id = @companyId and t.year = @year and (@kind::text is null or t.period_kind = @kind) and (@no::int is null or t.period_no = @no)
              and (@vis::int[] is null or t.scope = 'company' or (t.scope = 'owner' and t.subject_id = any(@vis))
                   or (t.scope = 'team' and exists(select 1 from crm_teams tm where tm.id = t.subject_id
                        and (tm.manager_id = @me or exists(select 1 from crm_team_members m where m.team_id = tm.id and m.user_id = @me)))))
            order by t.period_kind, t.period_no, t.metric, t.scope, subject_name
            """, new { companyId, year, kind = string.IsNullOrWhiteSpace(kind) ? null : kind, no, vis, me })).ToList();
        var result = new List<object>();
        foreach (var r in rows)
        {
            var (from, to) = TargetRules.Range(r.Year, r.PeriodKind, r.PeriodNo);
            var (actual, pipeline) = await MeasureAsync(conn, companyId, r.Scope, r.SubjectId, r.Metric, from, to);
            var elapsed = TargetRules.Elapsed(from, to, today);
            var runRate = TargetRules.RunRate(actual, elapsed);
            result.Add(new
            {
                r.Id, r.Year, r.PeriodKind, r.PeriodNo, r.Scope, r.SubjectId, r.SubjectName, r.Metric, r.Amount, r.Note, period_from = from, period_to = to,
                actual, percent = decimal.Round(actual * 100 / r.Amount, 1), elapsed = decimal.Round(elapsed * 100, 1),
                expected_to_date = decimal.Round(r.Amount * elapsed, 0), run_rate = runRate, pipeline_weighted = pipeline,
                with_pipeline = pipeline is null ? (decimal?)null : actual + pipeline.Value, gap = Math.Max(r.Amount - actual, 0),
            });
        }
        return result;
    }

    /// <summary>Dự báo từ cơ hội đang mở theo tháng chốt dự kiến, quá hạn, chưa có ngày, theo người phụ trách — theo phạm vi xem.</summary>
    public static async Task<object> ForecastAsync(IDbConnection conn, int companyId, int[]? vis, int me, int months, int? ownerId, DateTime today)
    {
        var m = months;
        if (m is < 1 or > 24) throw new ErpException("Số tháng dự báo từ 1 đến 24.");
        var start = new DateTime(today.Year, today.Month, 1);
        var end = start.AddMonths(m);
        var p = new { companyId, start, end, today, vis, me, ownerId };
        const string open = "o.company_id = @companyId and o.stage not in ('won', 'lost') and (@ownerId::int is null or o.owner_id = @ownerId) and " + CrmScope.Opp;
        var byMonth = await conn.QueryAsync($"""
            with mm as (select generate_series(@start::date, (@end::date - interval '1 month')::date, interval '1 month')::date as month)
            select to_char(mm.month, 'YYYY-MM') as month,
                   (select count(*) from crm_opportunities o where {open} and o.expected_close >= mm.month and o.expected_close < mm.month + interval '1 month')::int as open_count,
                   (select coalesce(sum(o.expected_value), 0) from crm_opportunities o where {open} and o.expected_close >= mm.month and o.expected_close < mm.month + interval '1 month') as open_value,
                   (select coalesce(sum(round(o.expected_value * o.probability / 100, 0)), 0) from crm_opportunities o where {open}
                      and o.expected_close >= mm.month and o.expected_close < mm.month + interval '1 month') as weighted,
                   (select coalesce(sum(o.expected_value), 0) from crm_opportunities o where o.company_id = @companyId and o.stage = 'won'
                      and (@ownerId::int is null or o.owner_id = @ownerId) and {CrmScope.Opp}
                      and o.closed_at >= mm.month and o.closed_at < mm.month + interval '1 month') as won_value
            from mm order by mm.month
            """, p);
        var overdue = await conn.QuerySingleAsync($"""
            select count(*)::int as count, coalesce(sum(o.expected_value), 0) as value, coalesce(sum(round(o.expected_value * o.probability / 100, 0)), 0) as weighted
            from crm_opportunities o where {open} and o.expected_close < @today::date
            """, p);
        var undated = await conn.QuerySingleAsync($"""
            select count(*)::int as count, coalesce(sum(o.expected_value), 0) as value from crm_opportunities o where {open} and o.expected_close is null
            """, p);
        var byOwner = await conn.QueryAsync($"""
            select coalesce(u.full_name, '(Chưa giao)') as owner_name, o.owner_id, count(*)::int as open_count, coalesce(sum(o.expected_value), 0) as open_value,
                   coalesce(sum(round(o.expected_value * o.probability / 100, 0)), 0) as weighted,
                   count(*) filter (where o.expected_close < @today::date)::int as overdue_count
            from crm_opportunities o left join users u on u.id = o.owner_id
            where {open} and (o.expected_close is null or o.expected_close < @end::date)
            group by u.full_name, o.owner_id order by weighted desc
            """, p);
        return new { months = byMonth, overdue, undated, by_owner = byOwner };
    }

    private sealed class Row
    {
        public int Id { get; set; }
        public int Year { get; set; }
        public string PeriodKind { get; set; } = "";
        public int PeriodNo { get; set; }
        public string Scope { get; set; } = "";
        public int? SubjectId { get; set; }
        public string Metric { get; set; } = "";
        public decimal Amount { get; set; }
        public string? Note { get; set; }
        public string? SubjectName { get; set; }
    }

    /// <summary>Thực hiện và pipeline có trọng số (null khi không gắn được cơ hội với đối tượng — nhân viên bán hàng).</summary>
    internal static async Task<(decimal Actual, decimal? Pipeline)> MeasureAsync(IDbConnection conn, int companyId, string scope, int? subjectId, string metric, DateTime from, DateTime to)
    {
        int[]? owners = scope switch
        {
            "owner" => [subjectId!.Value],
            "team" => (await conn.QueryAsync<int>("""
                select manager_id from crm_teams where id = @subjectId and manager_id is not null
                union select user_id from crm_team_members where team_id = @subjectId
                """, new { subjectId })).ToArray(),
            _ => null,
        };
        var p = new { companyId, from, to, sp = scope == "salesperson" ? subjectId : null, owners };
        var actual = metric == "revenue"
            ? await conn.ExecuteScalarAsync<decimal>("""
                select coalesce(sum(t.net_vnd * case when v.voucher_type = 'TL' then -1 else 1 end), 0)
                from vouchers v join trade_lines t on t.voucher_id = v.id
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('HD', 'TL') and v.posting_date between @from::date and @to::date
                  and (@sp::int is null or v.salesperson_id = @sp)
                """, p)
            : await conn.ExecuteScalarAsync<decimal>("""
                select coalesce(sum(o.expected_value), 0) from crm_opportunities o
                where o.company_id = @companyId and o.stage = 'won' and o.closed_at >= @from::date and o.closed_at < @to::date + 1
                  and (@owners::int[] is null or o.owner_id = any(@owners))
                """, p);
        decimal? pipeline = scope == "salesperson" ? null : await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(round(o.expected_value * o.probability / 100, 0)), 0) from crm_opportunities o
            where o.company_id = @companyId and o.stage not in ('won', 'lost') and o.expected_close between @from::date and @to::date
              and (@owners::int[] is null or o.owner_id = any(@owners))
            """, p);
        return (actual, pipeline);
    }

    private static async Task<IResult> SaveAsync(HttpContext ctx, Db db, int? id, TargetInput input)
    {
        var i = TargetRules.Validate(input);
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var ok = i.Scope switch
        {
            "salesperson" => await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @SubjectId and company_id = @companyId and is_employee)", new { i.SubjectId, companyId }, tx),
            "owner" => await CrmEndpoints.UserInCompany(conn, tx, i.SubjectId!.Value, companyId),
            "team" => await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_teams where id = @SubjectId and company_id = @companyId)", new { i.SubjectId, companyId }, tx),
            _ => true,
        };
        if (!ok) throw new ErpException(i.Scope switch
        {
            "salesperson" => "Nhân viên bán hàng không có trong danh mục (đối tượng là nhân viên) của đơn vị.",
            "owner" => "Người phụ trách không thuộc đơn vị hoặc đã ngừng hoạt động.",
            _ => "Nhóm bán hàng không thuộc đơn vị.",
        });
        var p = new { i.Year, i.PeriodKind, i.PeriodNo, i.Scope, i.SubjectId, i.Metric, i.Amount, i.Note, companyId, id, uid = ctx.UserId() };
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from crm_targets where company_id = @companyId and year = @Year and period_kind = @PeriodKind and period_no = @PeriodNo
                  and scope = @Scope and coalesce(subject_id, 0) = coalesce(@SubjectId, 0) and metric = @Metric and id <> coalesce(@id, 0))
                """, p, tx))
            throw new ErpException("Đã có chỉ tiêu cùng kỳ, đối tượng và thước đo — sửa chỉ tiêu đó.");
        var tid = id is null
            ? await conn.ExecuteScalarAsync<int>("""
                insert into crm_targets(company_id, year, period_kind, period_no, scope, subject_id, metric, amount, note, created_by)
                values (@companyId, @Year, @PeriodKind, @PeriodNo, @Scope, @SubjectId, @Metric, @Amount, @Note, @uid) returning id
                """, p, tx)
            : await conn.ExecuteScalarAsync<int?>("""
                update crm_targets set year = @Year, period_kind = @PeriodKind, period_no = @PeriodNo, scope = @Scope, subject_id = @SubjectId, metric = @Metric,
                    amount = @Amount, note = @Note, updated_at = now() where id = @id and company_id = @companyId returning id
                """, p, tx) ?? throw new ErpException("Không tìm thấy chỉ tiêu.", 404);
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), id is null ? "create" : "update", "crm-target", tid.ToString(),
            $"{i.Metric} {i.PeriodKind} {i.PeriodNo}/{i.Year} {i.Scope} {i.SubjectId}: {i.Amount:0}");
        await tx.CommitAsync();
        return Results.Ok(new { id = tid });
    }
}
