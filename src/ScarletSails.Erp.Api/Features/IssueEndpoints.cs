using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record GuideInput(string? Body);
public sealed record TicketInput(string? Kind, string? Title, string? Body, string? ScreenKey, string? ScreenTitle, string? ErrorRef, string? ClientInfo);
public sealed record IssueUpdateInput(string? Status, string? Priority, int? AssignedTo);
public sealed record IssueCommentInput(string? Body);

/// <summary>Hướng dẫn theo màn hình + góp ý / báo lỗi (210).</summary>
public static class IssueEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        // ---------- Hướng dẫn theo màn hình (dùng chung mọi đơn vị) ----------
        var guides = api.MapGroup("/screen-guides").RequireAuthorization();
        guides.MapGet("", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync<string>("select screen_key from screen_guides order by screen_key"));
        });
        guides.MapGet("/{**key}", async (Db db, string key) =>
        {
            await using var conn = await db.OpenAsync();
            var g = await conn.QuerySingleOrDefaultAsync("""
                select g.screen_key, g.body, g.updated_at, u.full_name as updated_by from screen_guides g left join users u on u.id = g.updated_by where g.screen_key = @key
                """, new { key });
            return Results.Ok(g);
        });
        guides.MapPut("/{**key}", async (HttpContext ctx, Db db, string key, GuideInput i) =>
        {
            if (!ctx.User.IsAdmin()) throw new ErpException("Chỉ quản trị hệ thống soạn hướng dẫn (dùng chung mọi đơn vị).", 403);
            if (!GridLayoutRules.KeyOk(key)) throw new ErpException("Mã màn hình không hợp lệ.");
            var body = i.Body?.Trim();
            if (string.IsNullOrEmpty(body) || body.Length > 20000) throw new ErpException("Nội dung hướng dẫn 1–20.000 ký tự.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into screen_guides(screen_key, body, updated_by) values (@key, @body, @userId)
                on conflict (screen_key) do update set body = excluded.body, updated_by = excluded.updated_by, updated_at = now()
                """, new { key, body, userId = ctx.UserId() });
            return Results.Ok(new { ok = true });
        });
        guides.MapDelete("/{**key}", async (HttpContext ctx, Db db, string key) =>
        {
            if (!ctx.User.IsAdmin()) throw new ErpException("Chỉ quản trị hệ thống xoá hướng dẫn.", 403);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("delete from screen_guides where screen_key = @key", new { key });
            return Results.Ok(new { ok = true });
        });

        // ---------- Góp ý / báo lỗi (theo đơn vị) ----------
        var g = api.MapGroup("/issues").RequireAuthorization().CompanyScope();

        g.MapGet("/meta", (HttpContext ctx) => Results.Ok(new
        {
            kinds = IssueRules.Kinds, statuses = IssueRules.Statuses, priorities = IssueRules.Priorities, manage = ctx.User.HasPerm(Perm.SysAdmin),
        }));

        // scope: mine = tôi gửi; all = cả đơn vị (quản trị).
        g.MapGet("", async (HttpContext ctx, Db db, string? scope, string? status) =>
        {
            var admin = ctx.User.HasPerm(Perm.SysAdmin);
            var mine = scope != "all" || !admin;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select i.id, i.kind, i.title, i.screen_key, i.screen_title, i.status, i.priority, i.error_ref, i.created_at, i.updated_at, i.resolved_at,
                       cu.full_name as created_by_name, i.created_by = @userId as mine, au.full_name as assigned_to_name, i.assigned_to,
                       (select count(*)::int from issue_comments c where c.issue_id = i.id) as comments
                from issues i left join users cu on cu.id = i.created_by left join users au on au.id = i.assigned_to
                where i.company_id = @companyId and (not @mine or i.created_by = @userId) and (@status::text is null or i.status = @status)
                order by (i.status in ('open', 'in_progress')) desc, i.id desc limit 1000
                """, new { companyId = ctx.CompanyId(), userId = ctx.UserId(), mine, status = string.IsNullOrWhiteSpace(status) ? null : status }));
        });

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var i = await LoadAsync(conn, ctx, id);
            var issue = await conn.QuerySingleAsync("""
                select i.id, i.kind, i.title, i.body, i.screen_key, i.screen_title, i.error_ref, i.client_info, i.status, i.priority, i.assigned_to,
                       au.full_name as assigned_to_name, cu.full_name as created_by_name, i.created_by = @userId as mine, i.created_at, i.updated_at, i.resolved_at
                from issues i left join users cu on cu.id = i.created_by left join users au on au.id = i.assigned_to where i.id = @id
                """, new { id, userId = ctx.UserId() });
            var comments = await conn.QueryAsync("""
                select c.id, c.body, c.at, u.full_name as user_name, c.user_id = @userId as mine from issue_comments c left join users u on u.id = c.user_id
                where c.issue_id = @id order by c.id
                """, new { id, userId = ctx.UserId() });
            var assignees = i.Admin ? await conn.QueryAsync("""
                select u.id, u.full_name from users u
                where u.is_active and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)) order by u.full_name
                """, new { companyId = ctx.CompanyId() }) : [];
            return Results.Ok(new { issue, comments, can_manage = i.Admin, assignees });
        });

        g.MapPost("", async (HttpContext ctx, Db db, TicketInput i, ILoggerFactory logs) =>
        {
            var errors = IssueRules.ValidateNew(i.Kind, i.Title, i.Body);
            if (errors.Count > 0) throw new ErpException(string.Join(" ", errors));
            await using var conn = await db.OpenAsync();
            var companyId = ctx.CompanyId();
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into issues(company_id, kind, title, body, screen_key, screen_title, error_ref, client_info, created_by)
                values (@companyId, @Kind, @title, @body, @screenKey, @screenTitle, @errorRef, @clientInfo, @userId) returning id
                """, new
            {
                companyId, i.Kind, title = i.Title!.Trim(), body = i.Body!.Trim(), screenKey = Cut(i.ScreenKey, 100), screenTitle = Cut(i.ScreenTitle, 200),
                errorRef = Cut(i.ErrorRef, 40), clientInfo = Cut(i.ClientInfo, 300), userId = ctx.UserId(),
            });
            // Thư báo hộp thư hỗ trợ (Thông tin hỗ trợ) — không chặn nếu chưa cấu hình / gửi lỗi.
            var to = await conn.ExecuteScalarAsync<string?>("select support_email from support_settings where id = 1");
            if (!string.IsNullOrWhiteSpace(to))
            {
                var who = await conn.ExecuteScalarAsync<string?>("select full_name from users where id = @u", new { u = ctx.UserId() });
                await MailAsync(conn, companyId, to, $"[ERP] {IssueRules.Kinds[i.Kind!]} #{id}: {i.Title!.Trim()}",
                    $"<p>{Mailer.Esc(who)} gửi {IssueRules.Kinds[i.Kind!].ToLowerInvariant()} <b>#{id}</b> ở màn {Mailer.Esc(i.ScreenTitle ?? i.ScreenKey)}" +
                    $"{(string.IsNullOrWhiteSpace(i.ErrorRef) ? "" : $" (mã lỗi {Mailer.Esc(i.ErrorRef)})")}:</p><p>{Mailer.Esc(i.Body!.Trim()).Replace("\n", "<br>")}</p>" +
                    "<p>Mở ERP › Hệ thống › Góp ý / báo lỗi để xử lý.</p>", logs);
            }
            return Results.Ok(new { id });
        });

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, IssueUpdateInput u, ILoggerFactory logs) =>
        {
            await using var conn = await db.OpenAsync();
            var i = await LoadAsync(conn, ctx, id);
            var status = u.Status ?? i.Status;
            if (IssueRules.CanSetStatus(i.Status, status, i.Admin, i.Owner) is { } why) throw new ErpException(why, 403);
            if (!i.Admin && (u.Priority is not null && u.Priority != i.Priority || u.AssignedTo != i.AssignedTo && u.AssignedTo is not null))
                throw new ErpException("Chỉ quản trị đổi mức ưu tiên / người xử lý.", 403);
            var priority = u.Priority ?? i.Priority;
            if (!IssueRules.Priorities.ContainsKey(priority)) throw new ErpException("Mức ưu tiên không có.");
            var assigned = i.Admin ? u.AssignedTo : i.AssignedTo;
            if (assigned is int a && !await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from users u where u.id = @a and u.is_active
                      and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)))
                    """, new { a, companyId = ctx.CompanyId() }))
                throw new ErpException("Người xử lý phải là người dùng đang hoạt động của đơn vị.");
            await conn.ExecuteAsync("""
                update issues set status = @status, priority = @priority, assigned_to = @assigned, updated_at = now(),
                       resolved_at = case when @status in ('resolved', 'closed') then coalesce(resolved_at, now()) else null end
                where id = @id
                """, new { id, status, priority, assigned });
            if (status != i.Status && i.Admin && !i.Owner)
                await NotifyOwnerAsync(conn, ctx.CompanyId(), id, $"đổi trạng thái thành <b>{IssueRules.Statuses[status]}</b>.", logs);
            return Results.Ok(new { ok = true });
        });

        g.MapPost("/{id:int}/comments", async (HttpContext ctx, Db db, int id, IssueCommentInput c, ILoggerFactory logs) =>
        {
            await using var conn = await db.OpenAsync();
            var i = await LoadAsync(conn, ctx, id);
            var body = c.Body?.Trim();
            if (string.IsNullOrEmpty(body) || body.Length > 10000) throw new ErpException("Nội dung trao đổi 1–10.000 ký tự.");
            if (i.Status == "closed" && !i.Admin) throw new ErpException("Phiếu đã đóng — mở lại rồi trao đổi.");
            await conn.ExecuteAsync("insert into issue_comments(issue_id, user_id, body) values (@id, @userId, @body); update issues set updated_at = now() where id = @id",
                new { id, userId = ctx.UserId(), body });
            if (!i.Owner) await NotifyOwnerAsync(conn, ctx.CompanyId(), id, $"trả lời:</p><p>{Mailer.Esc(body).Replace("\n", "<br>")}", logs);
            return Results.Ok(new { ok = true });
        });
    }

    private sealed record Access(string Status, string Priority, int? AssignedTo, bool Admin, bool Owner);

    /// <summary>Phiếu của đơn vị đang chọn; người xem phải là người gửi hoặc quản trị — không thì 404 (không lộ phiếu của người khác).</summary>
    private static async Task<Access> LoadAsync(NpgsqlConnection conn, HttpContext ctx, int id)
    {
        var r = await conn.QuerySingleOrDefaultAsync<(string Status, string Priority, int? AssignedTo, int? CreatedBy)?>("""
            select status, priority, assigned_to, created_by from issues where id = @id and company_id = @companyId
            """, new { id, companyId = ctx.CompanyId() });
        var admin = ctx.User.HasPerm(Perm.SysAdmin);
        if (r is null || !admin && r.Value.CreatedBy != ctx.UserId()) throw new ErpException("Không tìm thấy phiếu.", 404);
        return new(r.Value.Status, r.Value.Priority, r.Value.AssignedTo, admin, r.Value.CreatedBy == ctx.UserId());
    }

    private static async Task NotifyOwnerAsync(NpgsqlConnection conn, int companyId, int id, string what, ILoggerFactory logs)
    {
        var o = await conn.QuerySingleOrDefaultAsync<(string? Email, string Title)?>("""
            select u.email, i.title from issues i join users u on u.id = i.created_by where i.id = @id and u.is_active
            """, new { id });
        if (o is not { Email: { Length: > 0 } email } x) return;
        await MailAsync(conn, companyId, email, $"[ERP] Phiếu #{id}: {x.Title}", $"<p>Phiếu góp ý / báo lỗi <b>#{id}</b> — quản trị {what}</p>" +
            "<p>Mở ERP › Hệ thống › Góp ý / báo lỗi để xem.</p>", logs);
    }

    private static async Task MailAsync(NpgsqlConnection conn, int companyId, string to, string subject, string body, ILoggerFactory logs)
    {
        try
        {
            var s = await Mailer.LoadAsync(conn, companyId);
            if (s is null || !s.Enabled) return;
            await Mailer.SendAsync(conn, companyId, s, "issue", to, subject, body);
        }
        catch (ErpException e)
        {
            logs.CreateLogger("ScarletSails.Erp.Api.Features.IssueEndpoints").LogWarning("Thư góp ý / báo lỗi tới {To} lỗi: {Msg}", to, e.Message);
        }
    }

    private static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= n ? s.Trim() : s.Trim()[..n];
}
