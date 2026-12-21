using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record OpportunityInput(
    string? Code, string Name, int? PartnerId, string? ContactName, string? CompanyName, string? Phone, string? Email,
    string? Source, string Stage, decimal ExpectedValue, int? Probability, DateTime? ExpectedClose, int? OwnerId, string? Note, int? ContactId = null,
    int? PipelineId = null);
public sealed record StageInput(string Stage, string? LostReason);
public sealed record LinkOrderInput(int OrderId);
/// <param name="UserId">Người thực hiện (nhận thư nhắc khi quá hạn); trống = người phụ trách cơ hội, không có thì người tạo.</param>
/// <param name="ContactId">Người liên hệ (224) — thuộc khách của hoạt động / cơ hội.</param>
public sealed record ActivityInput(int? OpportunityId, int? PartnerId, string Kind, string Subject, DateTime? DueAt, bool Done, string? Note,
    int? UserId = null, int? ContactId = null, int? LeadId = null);

/// <summary>CRM: cơ hội bán hàng theo giai đoạn, hoạt động chăm sóc khách, liên kết sang đơn đặt hàng.</summary>
public static class CrmEndpoints
{
    public static readonly string[] Kinds = ["call", "meeting", "email", "task", "note"];

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm").RequireAuthorization().CompanyScope();

        g.MapGet("/opportunities", async (HttpContext ctx, Db db, string? stage, int? ownerId, string? q, bool? open, int? pipelineId) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmPipelineEndpoints.EnsureDefaultAsync(conn, null, ctx.CompanyId());
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            return Results.Ok(await conn.QueryAsync("""
                select o.id, o.code, o.name, o.partner_id, p.code as partner_code, coalesce(p.name, o.company_name) as customer,
                       o.contact_name, o.phone, o.email, o.source, o.stage, o.expected_value, o.probability,
                       round(o.expected_value * o.probability / 100, 0) as weighted_value,
                       o.expected_close::timestamp as expected_close, o.owner_id, u.full_name as owner_name,
                       o.order_id, ord.order_no, o.lost_reason, o.created_at, o.closed_at,
                       (select min(a.due_at) from crm_activities a where a.opportunity_id = o.id and not a.done) as next_activity,
                       (select count(*) from crm_activities a where a.opportunity_id = o.id and not a.done and a.due_at < now()) as overdue,
                       o.pipeline_id, st.name as stage_name, st.color as stage_color, st.kind as stage_kind, o.stage_changed_at,
                       case when st.kind = 'open' and st.stale_days is not null and o.stage_changed_at < now() - make_interval(days => st.stale_days)
                            then floor(extract(epoch from now() - o.stage_changed_at) / 86400)::int end as stale_days
                from crm_opportunities o
                left join crm_stages st on st.pipeline_id = o.pipeline_id and st.code = o.stage
                left join partners p on p.id = o.partner_id
                left join users u on u.id = o.owner_id
                left join orders ord on ord.id = o.order_id
                where o.company_id = @companyId
                  and (@stage::text is null or o.stage = @stage) and (@pipelineId::int is null or o.pipeline_id = @pipelineId)
                  and (@vis::int[] is null or o.owner_id = any(@vis) or (o.owner_id is null and o.created_by = @me))
                  and (@ownerId::int is null or o.owner_id = @ownerId)
                  and (@open::boolean is null or (@open and o.stage not in ('won','lost')) or (not @open and o.stage in ('won','lost')))
                  and (@q::text is null or o.name ilike '%' || @q || '%' or o.code ilike '%' || @q || '%'
                       or coalesce(p.name, o.company_name, '') ilike '%' || @q || '%' or coalesce(o.contact_name, '') ilike '%' || @q || '%')
                order by o.id desc
                """, new { companyId = ctx.CompanyId(), stage, ownerId, q = string.IsNullOrWhiteSpace(q) ? null : q.Trim(), open, pipelineId, vis, me = ctx.UserId() }));
        }).RequirePerm(Perm.CrmView);

        g.MapGet("/opportunities/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureOppAsync(conn, ctx, id);
            var o = await conn.QuerySingleOrDefaultAsync("""
                select o.*, o.expected_close::timestamp as expected_close, p.name as partner_name, u.full_name as owner_name, ord.order_no, ord.kind as order_kind,
                       ct.full_name as contact_full_name, ct.title as contact_title, ct.phone as contact_phone, ct.mobile as contact_mobile, ct.email as contact_email
                from crm_opportunities o left join partners p on p.id = o.partner_id left join users u on u.id = o.owner_id
                left join crm_contacts ct on ct.id = o.contact_id
                left join orders ord on ord.id = o.order_id
                where o.id = @id and o.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy cơ hội.", 404);
            var acts = await conn.QueryAsync("""
                select a.id, a.kind, a.subject, a.due_at, a.done, a.note, a.created_at, u.full_name as user_name, a.contact_id, ct.full_name as contact_name
                from crm_activities a left join users u on u.id = a.user_id left join crm_contacts ct on ct.id = a.contact_id
                where a.opportunity_id = @id order by coalesce(a.due_at, a.created_at) desc
                """, new { id });
            var history = await conn.QueryAsync("""
                select h.from_stage, h.to_stage, h.changed_at, u.full_name as user_name, sf.name as from_name, stt.name as to_name
                from crm_stage_history h join crm_opportunities o on o.id = h.opportunity_id left join users u on u.id = h.user_id
                left join crm_stages sf on sf.pipeline_id = o.pipeline_id and sf.code = h.from_stage
                left join crm_stages stt on stt.pipeline_id = o.pipeline_id and stt.code = h.to_stage
                where h.opportunity_id = @id order by h.changed_at, h.id
                """, new { id });
            return Results.Ok(new { opportunity = o, activities = acts, history });
        }).RequirePerm(Perm.CrmView);

        // Người dùng được chọn làm người phụ trách / người thực hiện: đang hoạt động và vào được đơn vị.
        // Không có crm.all: chỉ bản thân và thành viên nhóm mình làm trưởng nhóm (người giao được).
        g.MapGet("/owners", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            return Results.Ok(await conn.QueryAsync("""
                select u.id, u.username, u.full_name, u.email from users u
                where u.is_active and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                  and (@vis::int[] is null or u.id = any(@vis))
                order by u.full_name
                """, new { companyId = ctx.CompanyId(), vis }));
        }).RequirePerm(Perm.CrmView);

        // Gửi ngay thư nhắc các việc quá hạn (bình thường máy chủ tự gửi định kỳ).
        g.MapPost("/reminders/run", async (HttpContext ctx, Db db, CrmReminderService svc) =>
        {
            await using (var conn = await db.OpenAsync())   // trả kết nối trước khi gửi (dịch vụ tự mở kết nối)
                Mailer.EnsureReady(await Mailer.LoadAsync(conn, ctx.CompanyId()));
            return Results.Ok(new { sent = await svc.RunAsync(ctx.CompanyId()) });
        }).RequirePerm(Perm.CrmEdit);

        g.MapGet("/opportunities/next-code", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(new { code = await NextCode(conn, null, ctx.CompanyId()) });
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/opportunities", (HttpContext ctx, Db db, OpportunityInput input) => SaveOpportunity(ctx, db, null, input)).RequirePerm(Perm.CrmEdit);
        g.MapPut("/opportunities/{id:int}", (HttpContext ctx, Db db, int id, OpportunityInput input) => SaveOpportunity(ctx, db, id, input)).RequirePerm(Perm.CrmEdit);

        g.MapPost("/opportunities/{id:int}/stage", async (HttpContext ctx, Db db, int id, StageInput input) =>
        {
            await using var conn = await db.OpenAsync();
            await SetStageAsync(conn, null, CrmActor.Of(ctx), id, input);
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);

        // Tạo khách hàng trong danh mục đối tượng từ thông tin khách tiềm năng.
        g.MapPost("/opportunities/{id:int}/convert-partner", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureOppAsync(conn, ctx, id);
            await using var tx = await conn.BeginTransactionAsync();
            var o = await conn.QuerySingleOrDefaultAsync<ConvertRow>("""
                select partner_id as "PartnerId", company_name as "CompanyName", contact_name as "ContactName", phone as "Phone", email as "Email"
                from crm_opportunities where id = @id and company_id = @companyId for update
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy cơ hội.", 404);
            if (o.PartnerId is not null) throw new ErpException("Cơ hội đã gắn khách hàng.");
            var name = o.CompanyName ?? o.ContactName ?? throw new ErpException("Chưa có tên công ty hoặc người liên hệ.");
            var code = await NextPartnerCode(conn, tx, companyId);
            var pid = await conn.ExecuteScalarAsync<int>("""
                insert into partners(company_id, code, name, phone, email, contact_person, is_customer, is_active)
                values (@companyId, @code, @name, @Phone, @Email, @ContactName, true, true) returning id
                """, new { companyId, code, name, o.Phone, o.Email, o.ContactName }, tx);
            // Người liên hệ của cơ hội thành người liên hệ chính của khách (224).
            int? contactId = o.ContactName is null ? null : await conn.ExecuteScalarAsync<int>("""
                insert into crm_contacts(company_id, partner_id, full_name, phone, email, is_primary, created_by)
                values (@companyId, @pid, @ContactName, @Phone, @Email, true, @by) returning id
                """, new { companyId, pid, o.ContactName, o.Phone, o.Email, by = ctx.UserId() }, tx);
            await conn.ExecuteAsync("update crm_opportunities set partner_id = @pid, contact_id = coalesce(@contactId, contact_id), updated_at = now() where id = @id",
                new { pid, id, contactId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "convert", "crm_opportunities", id, code);
            await tx.CommitAsync();
            return Results.Ok(new { partner_id = pid, code });
        }).RequirePerm(Perm.CrmEdit);

        g.MapPost("/opportunities/{id:int}/link-order", async (HttpContext ctx, Db db, int id, LinkOrderInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureOppAsync(conn, ctx, id);
            var kind = await conn.ExecuteScalarAsync<string?>("select kind from orders where id = @OrderId and company_id = @companyId", new { input.OrderId, companyId });
            if (kind is not ("SO" or "QT")) throw new ErpException("Đơn đặt hàng / báo giá không hợp lệ.");
            // Gắn báo giá: cơ hội sang "Gửi báo giá" (không lùi giai đoạn đã xa hơn); gắn đơn đặt hàng: thắng.
            var n = kind == "QT"
                // Báo giá: sang giai đoạn "proposal" của quy trình nếu có và cơ hội đang ở giai đoạn đứng trước nó.
                ? await conn.ExecuteAsync("""
                    update crm_opportunities o set order_id = @OrderId,
                        stage = case when cur.sort < pr.sort then pr.code else o.stage end,
                        probability = case when cur.sort < pr.sort then pr.probability else o.probability end, updated_at = now()
                    from crm_opportunities x
                    left join crm_stages cur on cur.pipeline_id = x.pipeline_id and cur.code = x.stage
                    left join crm_stages pr on pr.pipeline_id = x.pipeline_id and pr.code = 'proposal' and pr.is_active
                    where o.id = @id and x.id = o.id and o.company_id = @companyId and o.stage not in ('won', 'lost')
                    """, new { input.OrderId, id, companyId })
                : await conn.ExecuteAsync("""
                    update crm_opportunities set order_id = @OrderId, stage = 'won', probability = 100, closed_at = coalesce(closed_at, now()), updated_at = now()
                    where id = @id and company_id = @companyId
                    """, new { input.OrderId, id, companyId });
            if (n == 0) throw new ErpException("Không tìm thấy cơ hội.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);

        g.MapDelete("/opportunities/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureOppAsync(conn, ctx, id);
            var n = await conn.ExecuteAsync("delete from crm_opportunities where id = @id and company_id = @companyId and order_id is null", new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không xoá được: không tìm thấy hoặc cơ hội đã có đơn hàng.", 409);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "crm_opportunities", id);
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);

        // ---------------- hoạt động ----------------
        g.MapGet("/activities", async (HttpContext ctx, Db db, bool? done, bool? mine, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            return Results.Ok(await conn.QueryAsync("""
                select a.id, a.kind, a.subject, a.due_at, a.done, a.note, a.created_at, a.user_id, u.full_name as user_name,
                       a.opportunity_id, o.code as opportunity_code, o.name as opportunity_name, a.lead_id, ld.code as lead_code,
                       coalesce(p.name, op.name, o.company_name, ld.company_name, ld.full_name) as customer, (not a.done and a.due_at < now()) as overdue
                from crm_activities a
                left join users u on u.id = a.user_id
                left join crm_opportunities o on o.id = a.opportunity_id
                left join partners p on p.id = a.partner_id
                left join partners op on op.id = o.partner_id
                left join crm_leads ld on ld.id = a.lead_id
                where a.company_id = @companyId and $$ACT$$
                  and (@done::boolean is null or a.done = @done)
                  and (not coalesce(@mine, false) or a.user_id = @userId)
                  and (@from::date is null or coalesce(a.due_at, a.created_at)::date >= @from::date)
                  and (@to::date is null or coalesce(a.due_at, a.created_at)::date <= @to::date)
                order by a.done, coalesce(a.due_at, a.created_at)
                limit 2000
                """.Replace("$$ACT$$", CrmScope.Activity), new { companyId = ctx.CompanyId(), done, mine, userId = ctx.UserId(), from, to, vis, me = ctx.UserId() }));
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/activities", (HttpContext ctx, Db db, ActivityInput input) => SaveActivity(ctx, db, null, input)).RequirePerm(Perm.CrmEdit);
        g.MapPut("/activities/{id:int}", (HttpContext ctx, Db db, int id, ActivityInput input) => SaveActivity(ctx, db, id, input)).RequirePerm(Perm.CrmEdit);
        g.MapPost("/activities/{id:int}/done", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureActivityAsync(conn, ctx, id);
            var n = await conn.ExecuteAsync("update crm_activities set done = not done where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            return n == 0 ? throw new ErpException("Không tìm thấy hoạt động.", 404) : Results.Ok();
        }).RequirePerm(Perm.CrmEdit);
        g.MapDelete("/activities/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureActivityAsync(conn, ctx, id);
            var n = await conn.ExecuteAsync("delete from crm_activities where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            return n == 0 ? throw new ErpException("Không tìm thấy hoạt động.", 404) : Results.Ok();
        }).RequirePerm(Perm.CrmEdit);

        // ---------------- tổng quan ----------------
        g.MapGet("/summary", async (HttpContext ctx, Db db, int? pipelineId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var pid = pipelineId ?? await CrmPipelineEndpoints.EnsureDefaultAsync(conn, null, companyId);
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            var me = ctx.UserId();
            var stages = await conn.QueryAsync("""
                select stage, count(*) as count, coalesce(sum(expected_value), 0) as value,
                       coalesce(sum(round(expected_value * probability / 100, 0)), 0) as weighted
                from crm_opportunities o where company_id = @companyId and pipeline_id = @pid and (@vis::int[] is null or o.owner_id = any(@vis) or (o.owner_id is null and o.created_by = @me)) group by stage
                """, new { companyId, pid, vis, me });
            var closed = await conn.QuerySingleAsync<(long Won, long Lost, decimal WonValue)>("""
                select count(*) filter (where stage = 'won'), count(*) filter (where stage = 'lost'),
                       coalesce(sum(expected_value) filter (where stage = 'won'), 0)
                from crm_opportunities o where company_id = @companyId and closed_at >= now() - interval '12 months' and (@vis::int[] is null or o.owner_id = any(@vis) or (o.owner_id is null and o.created_by = @me))
                """, new { companyId, vis, me });
            var overdue = await conn.ExecuteScalarAsync<long>(
                $"select count(*) from crm_activities a where company_id = @companyId and not done and due_at < now() and {CrmScope.Activity}", new { companyId, vis, me });
            var today = await conn.ExecuteScalarAsync<long>(
                $"select count(*) from crm_activities a where company_id = @companyId and not done and due_at::date = current_date and {CrmScope.Activity}", new { companyId, vis, me });
            return Results.Ok(new
            {
                stages, won = closed.Won, lost = closed.Lost, won_value = closed.WonValue,
                win_rate = closed.Won + closed.Lost == 0 ? (decimal?)null : decimal.Round(closed.Won * 100m / (closed.Won + closed.Lost), 1),
                overdue_activities = overdue, today_activities = today,
            });
        }).RequirePerm(Perm.CrmView);
    }

    private sealed record ConvertRow(int? PartnerId, string? CompanyName, string? ContactName, string? Phone, string? Email);

    /// <summary>Mã khách hàng kế tiếp dạng KHnnn (khách tạo từ cơ hội / lead).</summary>
    internal static async Task<string> NextPartnerCode(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var n = await conn.ExecuteScalarAsync<int>("select count(*) from partners where company_id = @companyId and code like 'KH%'", new { companyId }, tx);
        string code;
        do code = $"KH{++n:000}";
        while (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where company_id = @companyId and code = @code)", new { companyId, code }, tx));
        return code;
    }

    internal static async Task<string> NextCode(IDbConnection conn, IDbTransaction? tx, int companyId, string prefix = "CH", string table = "crm_opportunities")
    {
        prefix += DateTime.Today.ToString("yyMM", CultureInfo.InvariantCulture);
        var max = await conn.ExecuteScalarAsync<string?>(
            $"select max(code) from {table} where company_id = @companyId and code like @p", new { companyId, p = prefix + "%" }, tx);
        var n = max is not null && int.TryParse(max[prefix.Length..], out var x) ? x + 1 : 1;
        return $"{prefix}{n:000}";
    }

    private static async Task<IResult> SaveOpportunity(HttpContext ctx, Db db, int? id, OpportunityInput input)
    {
        var companyId = ctx.CompanyId();
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 250) throw new ErpException("Tên cơ hội 1–250 ký tự.");
        if (input.ExpectedValue < 0) throw new ErpException("Giá trị dự kiến không được âm.");
        if (input.Probability is < 0 or > 100) throw new ErpException("Xác suất từ 0 đến 100%.");
        if (input.PartnerId is null && string.IsNullOrWhiteSpace(input.CompanyName) && string.IsNullOrWhiteSpace(input.ContactName))
            throw new ErpException("Chọn khách hàng hoặc nhập tên công ty / người liên hệ.");
        if (input.Email is { Length: > 0 } e && !e.Contains('@')) throw new ErpException("Email không hợp lệ.");
        foreach (var (v, max, label) in new[] { (input.ContactName, 150, "Người liên hệ"), (input.CompanyName, 250, "Tên công ty"), (input.Phone, 50, "Điện thoại"),
                     (input.Email, 150, "Email"), (input.Source, 50, "Nguồn"), (input.Code, 30, "Mã") })
            if (v is not null && v.Length > max) throw new ErpException($"{label} tối đa {max} ký tự.");

        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (input.PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }, tx))
            throw new ErpException("Khách hàng không thuộc đơn vị đang làm việc.");
        if (input.OwnerId is int uid && !await UserInCompany(conn, tx, uid, companyId))
            throw new ErpException("Người phụ trách phải là người dùng đang hoạt động, được vào đơn vị này.");
        if (id is int sid) await CrmScope.EnsureOppAsync(conn, ctx, sid, tx);
        await CrmScope.EnsureAssignableAsync(conn, ctx, input.OwnerId, tx);
        await CrmContactEndpoints.EnsureContactAsync(conn, tx, companyId, input.ContactId, input.PartnerId);
        // Quy trình: chọn / giữ nguyên / mặc định; giai đoạn phải thuộc quy trình (đang dùng, hoặc giữ nguyên giai đoạn hiện tại đã tắt).
        var cur = id is int eid ? await conn.QuerySingleOrDefaultAsync<(int? Pipeline, string Stage)?>("select pipeline_id, stage from crm_opportunities where id = @eid and company_id = @companyId",
            new { eid, companyId }, tx) : null;
        if (id is not null && cur is null) throw new ErpException("Không tìm thấy cơ hội.", 404);
        var pipelineId = input.PipelineId ?? cur?.Pipeline ?? await CrmPipelineEndpoints.EnsureDefaultAsync(conn, tx, companyId);
        var pipeActive = await conn.ExecuteScalarAsync<bool?>("select is_active from crm_pipelines where id = @pipelineId and company_id = @companyId", new { pipelineId, companyId }, tx)
            ?? throw new ErpException("Quy trình bán hàng không thuộc đơn vị đang làm việc.");
        if (!pipeActive && pipelineId != cur?.Pipeline) throw new ErpException("Quy trình bán hàng đang tắt.");
        var stage = await CrmPipelineEndpoints.StageAsync(conn, tx, pipelineId, input.Stage)
            ?? throw new ErpException("Giai đoạn không có trong quy trình bán hàng đã chọn.");
        if (!stage.IsActive && !(cur?.Pipeline == pipelineId && cur?.Stage == input.Stage)) throw new ErpException($"Giai đoạn {stage.Name} đang tắt.");
        var code = string.IsNullOrWhiteSpace(input.Code) ? null : input.Code.Trim();
        var p = new
        {
            companyId, id, input.Name, input.PartnerId, input.ContactName, input.CompanyName, input.Phone, input.Email, input.Source, input.Stage,
            input.ExpectedValue, prob = input.Probability ?? stage.Probability, close = input.ExpectedClose?.Date, owner = input.OwnerId ?? ctx.UserId(),
            input.Note, userId = ctx.UserId(), code, input.ContactId, pipelineId,
        };
        if (id is null)
        {
            code ??= await NextCode(conn, tx, companyId);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_opportunities where company_id = @companyId and code = @code)", new { companyId, code }, tx))
                throw new ErpException($"Mã {code} đã có.", 409);
            id = await conn.ExecuteScalarAsync<int>("""
                insert into crm_opportunities(company_id, code, name, partner_id, contact_name, company_name, phone, email, source, stage,
                    expected_value, probability, expected_close, owner_id, note, created_by, closed_at, contact_id, pipeline_id)
                values (@companyId, @code, @Name, @PartnerId, @ContactName, @CompanyName, @Phone, @Email, @Source, @Stage,
                    @ExpectedValue, @prob, @close, @owner, @Note, @userId, case when @Stage in ('won','lost') then now() end, @ContactId, @pipelineId)
                returning id
                """, new
            {
                p.companyId, code, p.Name, p.PartnerId, p.ContactName, p.CompanyName, p.Phone, p.Email, p.Source, p.Stage,
                p.ExpectedValue, p.prob, p.close, p.owner, p.Note, p.userId, p.ContactId, p.pipelineId,
            }, tx);
        }
        else
        {
            var n = await conn.ExecuteAsync("""
                update crm_opportunities set name = @Name, partner_id = @PartnerId, contact_name = @ContactName, company_name = @CompanyName,
                    phone = @Phone, email = @Email, source = @Source, stage = @Stage, expected_value = @ExpectedValue, probability = @prob,
                    expected_close = @close, owner_id = @owner, note = @Note, updated_at = now(), contact_id = @ContactId, pipeline_id = @pipelineId,
                    closed_at = case when @Stage in ('won','lost') then coalesce(closed_at, now()) else null end
                where id = @id and company_id = @companyId
                """, p, tx);
            if (n == 0) throw new ErpException("Không tìm thấy cơ hội.", 404);
        }
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "save", "crm_opportunities", id, input.Name);
        await tx.CommitAsync();
        return Results.Ok(new { id });
    }

    internal static Task<bool> UserInCompany(IDbConnection conn, IDbTransaction? tx, int userId, int companyId)
        => conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from users u where u.id = @userId and u.is_active
                and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)))
            """, new { userId, companyId }, tx);

    private static async Task<IResult> SaveActivity(HttpContext ctx, Db db, int? id, ActivityInput input)
    {
        await using var conn = await db.OpenAsync();
        return Results.Ok(new { id = await SaveActivityAsync(conn, null, CrmActor.Of(ctx), id, input) });
    }

    /// <summary>Lưu hoạt động chăm sóc (màn CRM và trợ lý AI — chạy thử trong giao dịch rồi huỷ, duyệt mới ghi). Kiểm đơn vị, phạm vi CRM, người được giao.</summary>
    public static async Task<int> SaveActivityAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, CrmActor actor, int? id, ActivityInput input)
    {
        var companyId = actor.CompanyId;
        if (!Kinds.Contains(input.Kind)) throw new ErpException("Loại hoạt động không hợp lệ.");
        if (string.IsNullOrWhiteSpace(input.Subject) || input.Subject.Length > 250) throw new ErpException("Nội dung 1–250 ký tự.");
        if (input.OpportunityId is int oid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_opportunities where id = @oid and company_id = @companyId)", new { oid, companyId }, tx))
            throw new ErpException("Cơ hội không thuộc đơn vị đang làm việc.");
        if (input.PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }, tx))
            throw new ErpException("Khách hàng không thuộc đơn vị đang làm việc.");
        if (input.UserId is int au && !await UserInCompany(conn, tx, au, companyId))
            throw new ErpException("Người thực hiện phải là người dùng đang hoạt động, được vào đơn vị này.");
        if (id is int aid) await CrmScope.EnsureActivityAsync(conn, actor, aid, tx);
        if (input.OpportunityId is int vo) await CrmScope.EnsureOppAsync(conn, actor, vo, tx);
        if (input.LeadId is int vl) await CrmScope.EnsureLeadAsync(conn, actor, vl, tx);
        await CrmScope.EnsureAssignableAsync(conn, actor, input.UserId, tx);
        if (input.LeadId is int lid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_leads where id = @lid and company_id = @companyId)", new { lid, companyId }, tx))
            throw new ErpException("Khách tiềm năng không thuộc đơn vị đang làm việc.");
        var actPartner = input.PartnerId ?? (input.OpportunityId is int o3
            ? await conn.ExecuteScalarAsync<int?>("select partner_id from crm_opportunities where id = @o3", new { o3 }, tx) : null);
        await CrmContactEndpoints.EnsureContactAsync(conn, tx, companyId, input.ContactId, actPartner);
        var assignee = input.UserId
            ?? (input.OpportunityId is int o2 ? await conn.ExecuteScalarAsync<int?>("select owner_id from crm_opportunities where id = @o2", new { o2 }, tx) : null)
            ?? (input.LeadId is int l2 ? await conn.ExecuteScalarAsync<int?>("select owner_id from crm_leads where id = @l2", new { l2 }, tx) : null)
            ?? actor.UserId;
        var p = new { companyId, id, input.OpportunityId, input.PartnerId, input.Kind, Subject = input.Subject.Trim(), input.DueAt, input.Done, input.Note, userId = assignee, explicitUser = input.UserId, input.ContactId, input.LeadId };
        if (id is null)
            id = await conn.ExecuteScalarAsync<int>("""
                insert into crm_activities(company_id, opportunity_id, partner_id, kind, subject, due_at, done, note, user_id, contact_id, lead_id)
                values (@companyId, @OpportunityId, @PartnerId, @Kind, @Subject, @DueAt, @Done, @Note, @userId, @ContactId, @LeadId) returning id
                """, p, tx);
        // Đổi hạn hoặc mở lại việc → được nhắc lại khi quá hạn.
        else if (await conn.ExecuteAsync("""
                update crm_activities set opportunity_id = @OpportunityId, partner_id = @PartnerId, kind = @Kind, subject = @Subject,
                    reminded_at = case when due_at is distinct from @DueAt or (done and not @Done) then null else reminded_at end,
                    due_at = @DueAt, done = @Done, note = @Note, user_id = coalesce(@explicitUser, user_id), contact_id = @ContactId where id = @id and company_id = @companyId
                """, p, tx) == 0)
            throw new ErpException("Không tìm thấy hoạt động.", 404);
        return id.Value;
    }

    /// <summary>Chuyển giai đoạn cơ hội (màn CRM và trợ lý AI): phạm vi CRM, giai đoạn đang dùng của quy trình của cơ hội, thua cần lý do. Trả giai đoạn mới.</summary>
    public static async Task<CrmPipelineEndpoints.Stage> SetStageAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, CrmActor actor, int id, StageInput input)
    {
        if (input.Stage == "lost" && string.IsNullOrWhiteSpace(input.LostReason)) throw new ErpException("Nhập lý do không thành công.");
        var companyId = actor.CompanyId;
        await CrmScope.EnsureOppAsync(conn, actor, id, tx);
        var pid = await conn.ExecuteScalarAsync<int?>("select pipeline_id from crm_opportunities where id = @id and company_id = @companyId", new { id, companyId }, tx)
            ?? await CrmPipelineEndpoints.EnsureDefaultAsync(conn, tx, companyId);
        var stg = await CrmPipelineEndpoints.StageAsync(conn, tx, pid, input.Stage);
        if (stg is null || !stg.IsActive) throw new ErpException("Giai đoạn không có trong quy trình của cơ hội.");
        var n = await conn.ExecuteAsync("""
            update crm_opportunities set stage = @Stage, probability = @prob, lost_reason = case when @Stage = 'lost' then @LostReason else null end,
                   closed_at = case when @Stage in ('won','lost') then coalesce(closed_at, now()) else null end, updated_at = now()
            where id = @id and company_id = @companyId
            """, new { input.Stage, prob = stg.Probability, input.LostReason, id, companyId }, tx);
        if (n == 0) throw new ErpException("Không tìm thấy cơ hội.", 404);
        await Audit.WriteAsync(conn, tx, companyId, actor.UserId, "stage", "crm_opportunities", id, input.Stage);
        return stg;
    }
}
