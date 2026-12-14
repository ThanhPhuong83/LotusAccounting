using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Quy tắc chăm sóc tự động (230): tác vụ nền "crm-care-rules" (mỗi giờ) tạo việc chăm sóc (crm_activities) khi đến ngày kích hoạt của sự kiện —
/// khách N ngày không mua, N ngày sau hoá đơn, N ngày trước sinh nhật người liên hệ, N ngày sau khi giải quyết phiếu yêu cầu, N ngày trước khi hợp đồng bán
/// hết hạn. Chỉ xét sự kiện có ngày kích hoạt từ ngày áp dụng của quy tắc; crm_care_log chặn tạo trùng. Quản lý: crm.edit + crm.all (việc giao cho mọi người).
/// </summary>
public static class CrmCareEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm/care-rules").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rules = await conn.QueryAsync("""
                select r.id, r.name, r.trigger, r.days, r.partner_group_id, pg.name as partner_group_name, r.activity_kind, r.subject, r.assign_mode, r.user_id,
                       u.full_name as user_name, r.due_days, r.due_hour, r.start_date, r.is_active, r.created_at,
                       (select count(*) from crm_care_log l where l.rule_id = r.id)::int as created_total,
                       (select max(l.created_at) from crm_care_log l where l.rule_id = r.id) as last_created_at
                from crm_care_rules r left join partner_groups pg on pg.id = r.partner_group_id left join users u on u.id = r.user_id
                where r.company_id = @companyId order by r.is_active desc, r.name
                """, new { companyId = ctx.CompanyId() });
            return Results.Ok(new
            {
                rules,
                triggers = CareRules.Triggers.Select(t => new { code = t.Code, label = t.Label, days_label = t.DaysLabel, min = t.Min, max = t.Max }),
                placeholders = CareRules.Placeholders,
            });
        }).RequirePerm(Perm.CrmView);

        g.MapPost("", (HttpContext ctx, Db db, CareRuleInput input) => SaveAsync(ctx, db, null, input)).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);
        g.MapPut("/{id:int}", (HttpContext ctx, Db db, int id, CareRuleInput input) => SaveAsync(ctx, db, id, input)).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var name = await conn.ExecuteScalarAsync<string?>("delete from crm_care_rules where id = @id and company_id = @companyId returning name", new { id, companyId = ctx.CompanyId() }, tx)
                ?? throw new ErpException("Không tìm thấy quy tắc.", 404);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "delete", "crm-care-rule", id.ToString(), name);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        // Xem trước: các việc sẽ tạo nếu chạy hôm nay (chưa tạo).
        g.MapGet("/{id:int}/preview", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await CrmCareService.RuleAsync(conn, null, ctx.CompanyId(), id) ?? throw new ErpException("Không tìm thấy quy tắc.", 404);
            var list = await CrmCareService.CandidatesAsync(conn, null, r, CrmCareService.Today(), CareRules.MaxPerRun);
            return Results.Ok(list.Select(c => new
            {
                c.PartnerId, c.PartnerCode, c.PartnerName, c.ContactName, c.Doc, event_date = c.EventDate, subject = CrmCareService.Subject(r, c),
                assignee_id = CrmCareService.Assignee(r, c),
            }));
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/run", async (HttpContext ctx, CrmCareService svc, int? ruleId) =>
        {
            var (created, notes) = await svc.RunCompanyAsync(ctx.CompanyId(), CrmCareService.Today(), ruleId, ctx.UserId());
            return Results.Ok(new { created, notes });
        }).RequirePerm(Perm.CrmEdit).RequirePerm(Perm.CrmAll);

        g.MapGet("/log", async (HttpContext ctx, Db db, int? ruleId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select l.id, l.rule_id, r.name as rule_name, l.ref_key, l.partner_id, p.code as partner_code, p.name as partner_name, l.activity_id,
                       a.subject, a.due_at, a.done, u.full_name as user_name, l.created_at
                from crm_care_log l join crm_care_rules r on r.id = l.rule_id left join partners p on p.id = l.partner_id
                left join crm_activities a on a.id = l.activity_id left join users u on u.id = a.user_id
                where r.company_id = @companyId and (@ruleId::int is null or l.rule_id = @ruleId)
                order by l.id desc limit 300
                """, new { companyId = ctx.CompanyId(), ruleId }));
        }).RequirePerm(Perm.CrmView);
    }

    private static async Task<IResult> SaveAsync(HttpContext ctx, Db db, int? id, CareRuleInput input)
    {
        var i = CareRules.Validate(input);
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (!await CrmEndpoints.UserInCompany(conn, tx, i.UserId, companyId)) throw new ErpException("Người nhận việc không thuộc đơn vị hoặc đã ngừng hoạt động.");
        if (i.PartnerGroupId is int gid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partner_groups where id = @gid and company_id = @companyId)", new { gid, companyId }, tx))
            throw new ErpException("Nhóm khách hàng không thuộc đơn vị.");
        var p = new
        {
            i.Name, i.Trigger, i.Days, i.PartnerGroupId, i.ActivityKind, i.Subject, i.AssignMode, i.UserId, i.DueDays, i.DueHour,
            start = (i.StartDate ?? CrmCareService.Today()).Date, i.IsActive, companyId, id, uid = ctx.UserId(),
        };
        var rid = id is null
            ? await conn.ExecuteScalarAsync<int>("""
                insert into crm_care_rules(company_id, name, trigger, days, partner_group_id, activity_kind, subject, assign_mode, user_id, due_days, due_hour, start_date, is_active, created_by)
                values (@companyId, @Name, @Trigger, @Days, @PartnerGroupId, @ActivityKind, @Subject, @AssignMode, @UserId, @DueDays, @DueHour, @start::date, @IsActive, @uid) returning id
                """, p, tx)
            : await conn.ExecuteScalarAsync<int?>("""
                update crm_care_rules set name = @Name, trigger = @Trigger, days = @Days, partner_group_id = @PartnerGroupId, activity_kind = @ActivityKind, subject = @Subject,
                    assign_mode = @AssignMode, user_id = @UserId, due_days = @DueDays, due_hour = @DueHour, start_date = @start::date, is_active = @IsActive, updated_at = now()
                where id = @id and company_id = @companyId returning id
                """, p, tx) ?? throw new ErpException("Không tìm thấy quy tắc.", 404);
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), id is null ? "create" : "update", "crm-care-rule", rid.ToString(), i.Name);
        await tx.CommitAsync();
        return Results.Ok(new { id = rid });
    }
}

public sealed class CrmCareService(Db db, ILogger<CrmCareService> log)
{
    public sealed class Rule
    {
        public int Id { get; set; }
        public int CompanyId { get; set; }
        public string Name { get; set; } = "";
        public string Trigger { get; set; } = "";
        public int Days { get; set; }
        public int? PartnerGroupId { get; set; }
        public string ActivityKind { get; set; } = "";
        public string Subject { get; set; } = "";
        public string AssignMode { get; set; } = "";
        public int UserId { get; set; }
        public int DueDays { get; set; }
        public int DueHour { get; set; }
        public DateTime StartDate { get; set; }
    }

    public sealed class Candidate
    {
        public string RefKey { get; set; } = "";
        public int PartnerId { get; set; }
        public string PartnerCode { get; set; } = "";
        public string PartnerName { get; set; } = "";
        public int? ContactId { get; set; }
        public string? ContactName { get; set; }
        public string? Doc { get; set; }
        public DateTime EventDate { get; set; }
        public int? OwnerId { get; set; }
    }

    private const string RuleCols = "id, company_id, name, trigger, days, partner_group_id, activity_kind, subject, assign_mode, user_id, due_days, due_hour, start_date::timestamp as start_date";

    /// <summary>Ngày hôm nay theo giờ Việt Nam.</summary>
    public static DateTime Today() => TodoDigest.VnNow(DateTime.UtcNow).Date;

    public static Task<Rule?> RuleAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id)
        => conn.QuerySingleOrDefaultAsync<Rule?>($"select {RuleCols} from crm_care_rules where id = @id and company_id = @companyId", new { id, companyId }, tx);

    public static string Subject(Rule r, Candidate c) => CareRules.Render(r.Subject, c.PartnerName, c.PartnerCode, c.ContactName, c.Doc, c.EventDate, r.Days);

    /// <summary>Giao theo người phụ trách (phiếu: người xử lý; khác: người phụ trách cơ hội gần nhất của khách) nếu có, không thì người nhận mặc định.</summary>
    public static int Assignee(Rule r, Candidate c) => r.AssignMode == "owner" && c.OwnerId is int o ? o : r.UserId;

    // Người phụ trách cơ hội gần nhất của khách (đang hoạt động).
    private const string Owner = """
        (select o.owner_id from crm_opportunities o join users ou on ou.id = o.owner_id
         where o.company_id = @companyId and o.partner_id = p.id and ou.is_active order by o.created_at desc, o.id desc limit 1)
        """;
    private const string PartnerFilter = "p.company_id = @companyId and p.is_active and (@group::int is null or p.group_id = @group)";

    /// <summary>Sự kiện đến ngày kích hoạt (≤ hôm nay, ≥ ngày áp dụng) chưa tạo việc.</summary>
    public static async Task<List<Candidate>> CandidatesAsync(IDbConnection conn, IDbTransaction? tx, Rule r, DateTime d, int limit)
    {
        var inner = r.Trigger switch
        {
            "no_purchase" => $"""
                select 'np:' || p.id || ':' || to_char(l.last_date, 'YYYYMMDD') as ref_key, p.id as partner_id, p.code as partner_code, p.name as partner_name,
                       null::int as contact_id, null::text as contact_name, null::text as doc, l.last_date::timestamp as event_date, {Owner} as owner_id,
                       l.last_date + @days as fire
                from (select v.partner_id, max(coalesce(v.invoice_date, v.voucher_date)) as last_date from vouchers v
                      where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'HD' and v.partner_id is not null group by 1) l
                join partners p on p.id = l.partner_id
                where {PartnerFilter} and p.is_customer
                """,
            "after_invoice" => $"""
                select 'inv:' || v.id, p.id, p.code, p.name, null::int, null::text, v.voucher_no, coalesce(v.invoice_date, v.voucher_date)::timestamp, {Owner},
                       coalesce(v.invoice_date, v.voucher_date) + @days
                from vouchers v join partners p on p.id = v.partner_id
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'HD' and {PartnerFilter}
                  and coalesce(v.invoice_date, v.voucher_date) + @days between @start::date and @d::date
                """,
            "birthday" => $"""
                select 'bd:' || c.id || ':' || extract(year from b.bday)::int, p.id, p.code, p.name, c.id, c.full_name, null::text, b.bday::timestamp, {Owner},
                       b.bday - @days
                from crm_contacts c join partners p on p.id = c.partner_id
                cross join lateral (select (c.birthday + make_interval(years => y - extract(year from c.birthday)::int))::date as bday
                                    from unnest(array[extract(year from @d::date)::int, extract(year from @d::date)::int + 1]) y) b
                where c.company_id = @companyId and c.is_active and c.birthday is not null and {PartnerFilter} and b.bday >= @d::date
                """,
            "case_resolved" => $"""
                select 'case:' || c.id, p.id, p.code, p.name, c.contact_id, ct.full_name, c.code, c.resolved_at::date::timestamp,
                       (select u.id from users u where u.id = c.owner_id and u.is_active), c.resolved_at::date + @days
                from crm_cases c join partners p on p.id = c.partner_id left join crm_contacts ct on ct.id = c.contact_id
                where c.company_id = @companyId and c.status in ('resolved', 'closed') and c.resolved_at is not null and {PartnerFilter}
                  and c.resolved_at::date + @days between @start::date and @d::date
                """,
            "contract_end" => $"""
                select 'ct:' || k.id, p.id, p.code, p.name, null::int, null::text, k.code, k.end_date::timestamp, {Owner}, k.end_date - @days
                from contracts k join partners p on p.id = k.partner_id
                where k.company_id = @companyId and k.kind = 'sale' and k.status = 'active' and k.end_date is not null and {PartnerFilter} and k.end_date >= @d::date
                """,
            _ => throw new ErpException("Sự kiện kích hoạt không hợp lệ."),
        };
        var sql = $"""
            select x.ref_key as "RefKey", x.partner_id as "PartnerId", x.partner_code as "PartnerCode", x.partner_name as "PartnerName", x.contact_id as "ContactId",
                   x.contact_name as "ContactName", x.doc as "Doc", x.event_date as "EventDate", x.owner_id as "OwnerId"
            from ({inner}) as x(ref_key, partner_id, partner_code, partner_name, contact_id, contact_name, doc, event_date, owner_id, fire)
            where x.fire between @start::date and @d::date
              and not exists (select 1 from crm_care_log g where g.rule_id = @ruleId and g.ref_key = x.ref_key)
            order by x.fire, x.partner_code
            limit @limit
            """;
        return (await conn.QueryAsync<Candidate>(sql, new { companyId = r.CompanyId, days = r.Days, group = r.PartnerGroupId, start = r.StartDate, d, ruleId = r.Id, limit }, tx)).ToList();
    }

    /// <summary>Chạy các quy tắc đang dùng của một đơn vị cho ngày d (hoặc một quy tắc). Trả số việc đã tạo và ghi chú (quy tắc bỏ qua).</summary>
    public async Task<(int Created, List<string> Notes)> RunCompanyAsync(int companyId, DateTime d, int? onlyRule, int? byUser, CancellationToken ct = default)
    {
        await using var conn = await db.OpenAsync();
        // Không chạy chồng (tác vụ nền + chạy tay) — khoá theo đơn vị.
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('crm-care'), @companyId)", new { companyId }))
            throw new ErpException("Quy tắc chăm sóc đang chạy, thử lại sau ít phút.", 409);
        try
        {
            var rules = (await conn.QueryAsync<Rule>($"""
                select {RuleCols} from crm_care_rules where company_id = @companyId and is_active and (@onlyRule::int is null or id = @onlyRule) order by id
                """, new { companyId, onlyRule })).ToList();
            if (onlyRule is not null && rules.Count == 0) throw new ErpException("Không tìm thấy quy tắc đang dùng.", 404);
            var created = 0;
            var notes = new List<string>();
            foreach (var r in rules)
            {
                ct.ThrowIfCancellationRequested();
                await using var tx = await conn.BeginTransactionAsync(ct);
                if (!await CrmEndpoints.UserInCompany(conn, tx, r.UserId, companyId))
                {
                    notes.Add($"{r.Name}: người nhận việc mặc định không còn hoạt động trong đơn vị — bỏ qua.");
                    await tx.RollbackAsync(ct);
                    continue;
                }
                var list = await CandidatesAsync(conn, tx, r, d, CareRules.MaxPerRun);
                var n = 0;
                foreach (var c in list)
                {
                    var logId = await conn.ExecuteScalarAsync<long?>("""
                        insert into crm_care_log(rule_id, ref_key, partner_id) values (@ruleId, @RefKey, @PartnerId) on conflict do nothing returning id
                        """, new { ruleId = r.Id, c.RefKey, c.PartnerId }, tx);
                    if (logId is null) continue;
                    var aid = await conn.ExecuteScalarAsync<int>("""
                        insert into crm_activities(company_id, partner_id, contact_id, kind, subject, due_at, done, note, user_id)
                        values (@companyId, @PartnerId, @ContactId, @kind, @subject, (@d::date + @dueDays) + make_interval(hours => @dueHour), false, @note, @uid) returning id
                        """, new
                    {
                        companyId, c.PartnerId, c.ContactId, kind = r.ActivityKind, subject = Subject(r, c), d, dueDays = r.DueDays, dueHour = r.DueHour,
                        note = $"Tạo tự động theo quy tắc chăm sóc \"{r.Name}\".", uid = Assignee(r, c),
                    }, tx);
                    await conn.ExecuteAsync("update crm_care_log set activity_id = @aid where id = @logId", new { aid, logId }, tx);
                    n++;
                }
                if (n > 0) await Audit.WriteAsync(conn, tx, companyId, byUser, "run", "crm-care-rule", r.Id.ToString(), $"{r.Name}: tạo {n} việc chăm sóc");
                await tx.CommitAsync(ct);
                created += n;
                if (list.Count >= CareRules.MaxPerRun) notes.Add($"{r.Name}: đạt giới hạn {CareRules.MaxPerRun} việc / lần — phần còn lại tạo ở lần chạy sau.");
            }
            return (created, notes);
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('crm-care'), @companyId)", new { companyId });
        }
    }

    /// <summary>Tác vụ nền: mọi đơn vị có quy tắc đang dùng.</summary>
    public async Task<JobResult> RunDueAsync(CancellationToken ct)
    {
        List<int> companies;
        await using (var conn = await db.OpenAsync())
            companies = (await conn.QueryAsync<int>("select distinct r.company_id from crm_care_rules r join companies c on c.id = r.company_id where r.is_active and c.is_active")).ToList();
        var created = 0;
        var errors = new List<string>();
        foreach (var companyId in companies)
        {
            try
            {
                var (n, notes) = await RunCompanyAsync(companyId, Today(), null, null, ct);
                created += n;
                errors.AddRange(notes.Select(x => $"Đơn vị {companyId}: {x}"));
            }
            catch (ErpException ex) when (ex.Status == 409)
            {
                // Đang chạy tay — lần sau.
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Quy tắc chăm sóc đơn vị {CompanyId} lỗi", companyId);
                errors.Add($"Đơn vị {companyId}: {ex.Message}");
            }
        }
        return new(created, created > 0 ? $"Đã tạo {created} việc chăm sóc." : null, errors.Count, errors.Count > 0 ? string.Join("\n", errors.Take(20)) : null);
    }
}
