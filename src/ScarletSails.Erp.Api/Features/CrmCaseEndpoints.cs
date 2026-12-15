using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// CRM — phiếu yêu cầu / khiếu nại có hạn xử lý (228). Xem: crm.view; thao tác: crm.edit; chính sách SLA: sys.admin. Phạm vi xem như cơ hội (227): người xử lý /
/// người tạo, trưởng nhóm, crm.all. Hạn phản hồi / giải quyết chốt lúc tiếp nhận theo chính sách của mức ưu tiên (giờ lịch, không tạm dừng khi chờ khách).
/// </summary>
public static class CrmCaseEndpoints
{
    /// <summary>Chính sách SLA của đơn vị; chưa có mức nào thì tạo theo mặc định khởi tạo (quản trị chỉnh sau).</summary>
    public static async Task<Dictionary<string, (int Response, int Resolve)>> SlaAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        foreach (var (k, v) in CaseRules.DefaultSla)
            await conn.ExecuteAsync("""
                insert into crm_sla_policies(company_id, priority, first_response_hours, resolve_hours) values (@companyId, @k, @r, @s) on conflict do nothing
                """, new { companyId, k, r = v.Response, s = v.Resolve }, tx);
        return (await conn.QueryAsync<(string P, int R, int S)>("select priority, first_response_hours, resolve_hours from crm_sla_policies where company_id = @companyId",
            new { companyId }, tx)).ToDictionary(x => x.P, x => (x.R, x.S));
    }

    private const string Select = """
        select c.id, c.code, c.partner_id, p.code as partner_code, coalesce(p.name, c.requester_name) as customer, c.contact_id, ct.full_name as contact_name,
               c.requester_name, c.requester_phone, c.requester_email, c.subject, c.description, c.category, c.priority, c.channel, c.status, c.owner_id,
               u.full_name as owner_name, c.received_at, c.first_response_due, c.resolve_due, c.first_responded_at, c.resolved_at, c.closed_at, c.resolution,
               c.satisfaction, c.satisfaction_note, c.order_id, c.voucher_id, c.created_at, c.updated_at,
               case when c.first_responded_at is not null then case when c.first_responded_at <= c.first_response_due then 'done' else 'late' end
                    when c.status in ('cancelled') then 'done' when now() > c.first_response_due then 'breached' else 'due' end as response_state,
               case when c.resolved_at is not null then case when c.resolved_at <= c.resolve_due then 'done' else 'late' end
                    when c.status in ('cancelled') then 'done' when now() > c.resolve_due then 'breached' else 'due' end as resolve_state
        from crm_cases c left join partners p on p.id = c.partner_id left join crm_contacts ct on ct.id = c.contact_id left join users u on u.id = c.owner_id
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm/cases").RequireAuthorization().CompanyScope();

        g.MapGet("/meta", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var sla = await SlaAsync(conn, null, ctx.CompanyId());
            return Results.Ok(new
            {
                priorities = CaseRules.Priorities.Select(x => new { code = x.Key, label = x.Value, first_response_hours = sla[x.Key].Response, resolve_hours = sla[x.Key].Resolve }),
                channels = CaseRules.Channels.Select(x => new { code = x.Key, label = x.Value }),
                statuses = CaseRules.Statuses.Select(x => new { code = x.Key, label = x.Value }),
                categories = CaseRules.Categories,
            });
        }).RequirePerm(Perm.CrmView);

        g.MapPut("/sla", async (HttpContext ctx, Db db, List<SlaInput> rows) =>
        {
            var list = rows.Select(CaseRules.ValidateSla).ToList();
            if (list.Select(x => x.Priority).Distinct().Count() != list.Count) throw new ErpException("Mỗi mức ưu tiên một dòng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await SlaAsync(conn, tx, ctx.CompanyId());
            foreach (var r in list)
                await conn.ExecuteAsync("""
                    update crm_sla_policies set first_response_hours = @FirstResponseHours, resolve_hours = @ResolveHours, updated_at = now(), updated_by = @by
                    where company_id = @companyId and priority = @Priority
                    """, new { r.FirstResponseHours, r.ResolveHours, r.Priority, companyId = ctx.CompanyId(), by = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "update", "crm_sla_policies", null,
                string.Join("; ", list.Select(r => $"{r.Priority} {r.FirstResponseHours}h/{r.ResolveHours}h")));
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapGet("", async (HttpContext ctx, Db db, string? status, string? priority, int? ownerId, int? partnerId, bool? breached, string? q) =>
        {
            await using var conn = await db.OpenAsync();
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            var rows = await conn.QueryAsync($"""
                select * from ({Select}
                    where c.company_id = @companyId and {CrmScope.Case}
                      and (@status::text is null or c.status = @status or (@status = 'open' and c.status in ('new', 'in_progress', 'waiting_customer')))
                      and (@priority::text is null or c.priority = @priority) and (@ownerId::int is null or c.owner_id = @ownerId)
                      and (@partnerId::int is null or c.partner_id = @partnerId)
                      and (@q::text is null or c.code ilike '%' || @q || '%' or c.subject ilike '%' || @q || '%' or coalesce(p.name, c.requester_name, '') ilike '%' || @q || '%')
                ) x where (not coalesce(@breached, false) or x.response_state = 'breached' or x.resolve_state = 'breached')
                order by case x.priority when 'urgent' then 0 when 'high' then 1 when 'normal' then 2 else 3 end, x.resolve_due limit 5000
                """, new { companyId = ctx.CompanyId(), vis, me = ctx.UserId(), status = string.IsNullOrWhiteSpace(status) ? null : status, priority, ownerId, partnerId,
                breached, q = string.IsNullOrWhiteSpace(q) ? null : q.Trim() });
            return Results.Ok(rows);
        }).RequirePerm(Perm.CrmView);

        g.MapGet("/summary", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            var r = await conn.QuerySingleAsync($"""
                select count(*) filter (where status in ('new', 'in_progress', 'waiting_customer'))::int as open,
                       count(*) filter (where status in ('new', 'in_progress', 'waiting_customer') and first_responded_at is null and now() > first_response_due)::int as response_breached,
                       count(*) filter (where status in ('new', 'in_progress', 'waiting_customer') and now() > resolve_due)::int as resolve_breached,
                       count(*) filter (where resolved_at >= now() - interval '30 days')::int as resolved_30d,
                       count(*) filter (where resolved_at >= now() - interval '30 days' and resolved_at <= resolve_due)::int as resolved_on_time_30d,
                       round(avg(satisfaction) filter (where satisfaction is not null and closed_at >= now() - interval '90 days'), 2) as satisfaction_90d
                from crm_cases c where c.company_id = @companyId and {CrmScope.Case}
                """, new { companyId = ctx.CompanyId(), vis, me = ctx.UserId() });
            return Results.Ok(r);
        }).RequirePerm(Perm.CrmView);

        g.MapGet("/next-code", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(new { code = await CrmEndpoints.NextCode(conn, null, ctx.CompanyId(), "YC", "crm_cases") });
        }).RequirePerm(Perm.CrmView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureCaseAsync(conn, ctx, id);
            var c = await conn.QuerySingleOrDefaultAsync($"{Select} where c.id = @id and c.company_id = @companyId", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy phiếu yêu cầu.", 404);
            var events = await conn.QueryAsync("""
                select e.id, e.kind, e.body, e.from_value, e.to_value, e.at, u.full_name as user_name from crm_case_events e left join users u on u.id = e.user_id
                where e.case_id = @id order by e.at, e.id
                """, new { id });
            return Results.Ok(new { @case = c, events });
        }).RequirePerm(Perm.CrmView);

        g.MapPost("", async (HttpContext ctx, Db db, CaseInput input) => Results.Ok(new { id = await SaveAsync(ctx, db, null, input) })).RequirePerm(Perm.CrmEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, CaseInput input) => Results.Ok(new { id = await SaveAsync(ctx, db, id, input) })).RequirePerm(Perm.CrmEdit);

        g.MapPost("/{id:int}/status", async (HttpContext ctx, Db db, int id, CaseStatusInput input) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await StatusInTxAsync(conn, tx, CrmActor.Of(ctx), id, input);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);

        g.MapPost("/{id:int}/comment", async (HttpContext ctx, Db db, int id, CaseCommentInput input) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await CommentInTxAsync(conn, tx, CrmActor.Of(ctx), id, input);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);

        g.MapPost("/{id:int}/satisfaction", async (HttpContext ctx, Db db, int id, CaseSatisfactionInput input) =>
        {
            if (input.Score is < 1 or > 5) throw new ErpException("Mức hài lòng từ 1 đến 5.");
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureCaseAsync(conn, ctx, id);
            var n = await conn.ExecuteAsync("""
                update crm_cases set satisfaction = @Score, satisfaction_note = @note, updated_at = now() where id = @id and status in ('resolved', 'closed')
                """, new { input.Score, note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), id });
            if (n == 0) throw new ErpException("Chỉ ghi mức hài lòng cho phiếu đã giải quyết / đã đóng.");
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);
    }

    private static async Task<int> SaveAsync(HttpContext ctx, Db db, int? id, CaseInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var r = await SaveInTxAsync(conn, tx, CrmActor.Of(ctx), id, input);
        await tx.CommitAsync();
        return r;
    }

    /// <summary>Lưu phiếu yêu cầu trong giao dịch của người gọi (màn CRM và trợ lý AI — chạy thử rồi huỷ, duyệt mới ghi).</summary>
    public static async Task<int> SaveInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CrmActor actor, int? id, CaseInput input)
    {
        var companyId = actor.CompanyId;
        var i = CaseRules.Validate(input);
        if (id is int eid) await CrmScope.EnsureCaseAsync(conn, actor, eid, tx);
        if (i.PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }, tx))
            throw new ErpException("Khách hàng không thuộc đơn vị đang làm việc.");
        await CrmContactEndpoints.EnsureContactAsync(conn, tx, companyId, i.ContactId, i.PartnerId);
        if (i.OwnerId is int uid && !await CrmEndpoints.UserInCompany(conn, tx, uid, companyId))
            throw new ErpException("Người xử lý phải là người dùng đang hoạt động, được vào đơn vị này.");
        await CrmScope.EnsureAssignableAsync(conn, actor, i.OwnerId, tx);
        if (i.OrderId is int oid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from orders where id = @oid and company_id = @companyId)", new { oid, companyId }, tx))
            throw new ErpException("Đơn hàng không thuộc đơn vị đang làm việc.");
        if (i.VoucherId is long vid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where id = @vid and company_id = @companyId)", new { vid, companyId }, tx))
            throw new ErpException("Chứng từ không thuộc đơn vị đang làm việc.");
        var owner = i.OwnerId ?? actor.UserId;
        var p = new
        {
            id, companyId, i.PartnerId, i.ContactId, i.RequesterName, i.RequesterPhone, i.RequesterEmail, i.Subject, i.Description, i.Category, i.Priority, i.Channel,
            owner, i.OrderId, i.VoucherId, by = actor.UserId,
        };
        if (id is null)
        {
            var sla = (await SlaAsync(conn, tx, companyId))[i.Priority!];
            var code = i.Code ?? await CrmEndpoints.NextCode(conn, tx, companyId, "YC", "crm_cases");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_cases where company_id = @companyId and code = @code)", new { companyId, code }, tx))
                throw new ErpException($"Mã {code} đã có.", 409);
            id = await conn.ExecuteScalarAsync<int>("""
                insert into crm_cases(company_id, code, partner_id, contact_id, requester_name, requester_phone, requester_email, subject, description, category, priority,
                    channel, owner_id, order_id, voucher_id, created_by, first_response_due, resolve_due)
                values (@companyId, @code, @PartnerId, @ContactId, @RequesterName, @RequesterPhone, @RequesterEmail, @Subject, @Description, @Category, @Priority,
                    @Channel, @owner, @OrderId, @VoucherId, @by, now() + make_interval(hours => @r), now() + make_interval(hours => @s))
                returning id
                """, new
            {
                p.companyId, code, p.PartnerId, p.ContactId, p.RequesterName, p.RequesterPhone, p.RequesterEmail, p.Subject, p.Description, p.Category, p.Priority,
                p.Channel, p.owner, p.OrderId, p.VoucherId, p.by, r = sla.Response, s = sla.Resolve,
            }, tx);
            await conn.ExecuteAsync("insert into crm_case_events(case_id, kind, to_value, user_id) values (@id, 'status', 'new', @by)", new { id, p.by }, tx);
        }
        else
        {
            var cur = await conn.QuerySingleAsync<(string Status, int? Owner)>("select status, owner_id from crm_cases where id = @id for update", new { id }, tx);
            if (cur.Status is "closed" or "cancelled") throw new ErpException("Phiếu đã đóng / huỷ — không sửa.");
            // Đổi mức ưu tiên không dời hạn đã cam kết lúc tiếp nhận (hạn chốt theo chính sách tại thời điểm nhận phiếu).
            await conn.ExecuteAsync("""
                update crm_cases set partner_id = @PartnerId, contact_id = @ContactId, requester_name = @RequesterName, requester_phone = @RequesterPhone,
                    requester_email = @RequesterEmail, subject = @Subject, description = @Description, category = @Category, priority = @Priority, channel = @Channel,
                    owner_id = @owner, order_id = @OrderId, voucher_id = @VoucherId, updated_at = now()
                where id = @id
                """, p, tx);
            if (cur.Owner != owner)
                await conn.ExecuteAsync("""
                    insert into crm_case_events(case_id, kind, from_value, to_value, user_id) values (@id, 'assign', @from, @to, @by)
                    """, new { id, from = cur.Owner?.ToString(), to = owner.ToString(), p.by }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, actor.UserId, "save", "crm_cases", id, i.Subject);
        return id.Value;
    }

    /// <summary>Đổi trạng thái phiếu (màn CRM và trợ lý AI) theo bảng chuyển trạng thái; ghi sự kiện.</summary>
    public static async Task StatusInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CrmActor actor, int id, CaseStatusInput input)
    {
        await CrmScope.EnsureCaseAsync(conn, actor, id, tx);
        var from = await conn.ExecuteScalarAsync<string>("select status from crm_cases where id = @id for update", new { id }, tx);
        if (CaseRules.CheckStatus(from, input.Status, input.Note) is { } err) throw new ErpException(err);
        var note = input.Note?.Trim();
        await conn.ExecuteAsync("""
            update crm_cases set status = @to, updated_at = now(),
                resolution = case when @to = 'resolved' then @note else resolution end,
                resolved_at = case when @to = 'resolved' then now() when @to = 'in_progress' and status = 'resolved' then null else resolved_at end,
                first_responded_at = case when @to = 'resolved' then coalesce(first_responded_at, now()) else first_responded_at end,
                closed_at = case when @to in ('closed', 'cancelled') then now() else closed_at end
            where id = @id
            """, new { to = input.Status, note, id }, tx);
        await conn.ExecuteAsync("insert into crm_case_events(case_id, kind, body, from_value, to_value, user_id) values (@id, 'status', @note, @from, @to, @uid)",
            new { id, note, from, to = input.Status, uid = actor.UserId }, tx);
    }

    /// <summary>Trao đổi với khách / ghi chú nội bộ (màn CRM và trợ lý AI). Trao đổi đầu tiên với khách = phản hồi lần đầu (SLA); phiếu mới chuyển sang đang xử lý.</summary>
    public static async Task CommentInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CrmActor actor, int id, CaseCommentInput input)
    {
        var body = (input.Body ?? "").Trim();
        if (body.Length is 0 or > 8000) throw new ErpException("Nội dung 1–8000 ký tự.");
        await CrmScope.EnsureCaseAsync(conn, actor, id, tx);
        var st = await conn.ExecuteScalarAsync<string>("select status from crm_cases where id = @id for update", new { id }, tx);
        if (st is "closed" or "cancelled") throw new ErpException("Phiếu đã đóng / huỷ.");
        await conn.ExecuteAsync("insert into crm_case_events(case_id, kind, body, user_id) values (@id, @kind, @body, @uid)",
            new { id, kind = input.Internal ? "note" : "reply", body, uid = actor.UserId }, tx);
        if (!input.Internal)
            await conn.ExecuteAsync("""
                update crm_cases set first_responded_at = coalesce(first_responded_at, now()), status = case when status = 'new' then 'in_progress' else status end,
                    updated_at = now() where id = @id
                """, new { id }, tx);
        if (!input.Internal && st == "new")
            await conn.ExecuteAsync("insert into crm_case_events(case_id, kind, from_value, to_value, user_id) values (@id, 'status', 'new', 'in_progress', @uid)",
                new { id, uid = actor.UserId }, tx);
    }
}
