using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CloseSettingsInput(string WorkDays, int RemindDays, bool RequireChecklist);

public sealed record CloseTemplateInput(int SortOrder, string GroupName, string Title, string? Description, int? OwnerUserId, int? ApproverUserId,
    string Frequency, string DueMode, int DueOffset, int? DueDay, int DueMonths, bool Required, string? LinkType, string? LinkKey, string? Route,
    bool IsActive, int[]? DependsOn);

public sealed record CloseTaskInput(int SortOrder, string GroupName, string Title, string? Description, int? OwnerUserId, int? ApproverUserId,
    DateTime DueDate, bool Required, string? LinkType, string? LinkKey, string? Route, int[]? DependsOn, string? Note);

public sealed record CloseActionInput(string Action, string? Note);

/// <summary>
/// Danh mục việc khoá sổ cuối kỳ (163): mẫu việc của đơn vị, danh mục từng tháng sinh từ mẫu, phân công / hạn / phụ thuộc, làm → duyệt, việc gắn nghiệp vụ
/// cuối kỳ / mục kiểm tra trước khoá tự cập nhật trạng thái, chặn khoá sổ khi còn việc bắt buộc chưa xong (quản trị khoá vượt phải ghi lý do).
/// </summary>
public static class CloseChecklistEndpoints
{
    private static readonly Regex RouteRx = new("^[a-z0-9][a-z0-9/_-]{0,99}$", RegexOptions.Compiled);

    internal sealed record TaskRow(int Id, int SortOrder, string GroupName, string Title, string? Description, int? OwnerUserId, string? OwnerName,
        int? ApproverUserId, string? ApproverName, DateTime DueDate, bool Required, string? LinkType, string? LinkKey, string? Route, string Status, bool Auto,
        DateTime? StartedAt, DateTime? CompletedAt, int? CompletedBy, string? CompletedByName, DateTime? ApprovedAt, string? ApprovedByName,
        string? NaReason, string? Note, int? TemplateId, int Files)
    {
        public List<int> Deps { get; } = [];
        public CloseTaskState State => new(Id, Status, OwnerUserId, ApproverUserId, CompletedBy, LinkType, Auto, Deps);
    }

    private const string TaskCols = """
        t.id as "Id", t.sort_order as "SortOrder", t.group_name as "GroupName", t.title as "Title", t.description as "Description",
        t.owner_user_id as "OwnerUserId", uo.full_name as "OwnerName", t.approver_user_id as "ApproverUserId", ua.full_name as "ApproverName",
        t.due_date::timestamp as "DueDate", t.required as "Required", t.link_type as "LinkType", t.link_key as "LinkKey", t.route as "Route",
        t.status as "Status", t.auto as "Auto", t.started_at as "StartedAt", t.completed_at as "CompletedAt", t.completed_by as "CompletedBy",
        uc.full_name as "CompletedByName", t.approved_at as "ApprovedAt", up.full_name as "ApprovedByName", t.na_reason as "NaReason", t.note as "Note",
        t.template_id as "TemplateId", (select count(*)::int from attachments a where a.close_task_id = t.id) as "Files"
        """;

    private const string TaskJoins = """
        left join users uo on uo.id = t.owner_user_id left join users ua on ua.id = t.approver_user_id
        left join users uc on uc.id = t.completed_by left join users up on up.id = t.approved_by
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/close").RequireAuthorization().CompanyScope();

        // ---------------- tuỳ chọn, người dùng, mục gắn kèm ----------------
        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await SettingsAsync(conn, null, ctx.CompanyId());
            return Results.Ok(new { work_days = s.WorkDays, remind_days = s.RemindDays, require_checklist = s.Require });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, CloseSettingsInput input) =>
        {
            if (input.WorkDays is not { Length: 7 } wd || wd.Any(c => c is not ('0' or '1')) || !wd.Contains('1'))
                throw new ErpException("Ngày làm việc trong tuần gồm 7 ký tự 0 / 1 (T2..CN), có ít nhất một ngày làm việc.");
            if (input.RemindDays is < 0 or > 30) throw new ErpException("Số ngày báo trước phải từ 0 đến 30.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, close_work_days, close_remind_days, close_require_checklist, updated_by, updated_at)
                values (@companyId, @WorkDays, @RemindDays, @RequireChecklist, @userId, now())
                on conflict (company_id) do update set close_work_days = excluded.close_work_days, close_remind_days = excluded.close_remind_days,
                    close_require_checklist = excluded.close_require_checklist, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, input.WorkDays, input.RemindDays, input.RequireChecklist, userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "close-settings", "company_settings", companyId,
                $"Ngày làm việc {input.WorkDays}, báo trước {input.RemindDays} ngày, bắt buộc có danh mục khi khoá: {(input.RequireChecklist ? "có" : "không")}");
            return Results.Ok();
        }).RequirePerm(Perm.CloseManage);

        g.MapGet("/users", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select u.id, u.username, u.full_name from users u
                where u.is_active and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                order by u.full_name, u.username
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/links", () => Results.Ok(new
        {
            jobs = PeriodEndService.Jobs.Select(j => new { key = j.Job, title = j.Title }),
            checks = CloseChecklist.CheckLinks.Select(c => new { key = c.Key, title = c.Title }),
        })).RequirePerm(Perm.VoucherView);

        // ---------------- mẫu việc ----------------
        g.MapGet("/templates", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync("""
                select t.id, t.sort_order, t.group_name, t.title, t.description, t.owner_user_id, uo.full_name as owner_name, t.approver_user_id,
                       ua.full_name as approver_name, t.frequency, t.due_mode, t.due_offset, t.due_day, t.due_months, t.required, t.link_type, t.link_key,
                       t.route, t.is_active,
                       coalesce(array(select d.depends_on_id from close_task_template_deps d where d.template_id = t.id order by d.depends_on_id), '{}') as depends_on
                from close_task_templates t left join users uo on uo.id = t.owner_user_id left join users ua on ua.id = t.approver_user_id
                where t.company_id = @companyId order by t.sort_order, t.id
                """, new { companyId = ctx.CompanyId() })).ToList();
            return Results.Ok(rows.Select(r => new
            {
                r.id, r.sort_order, r.group_name, r.title, r.description, r.owner_user_id, r.owner_name, r.approver_user_id, r.approver_name, r.frequency,
                r.due_mode, r.due_offset, r.due_day, r.due_months, r.required, r.link_type, r.link_key, r.route, r.is_active, r.depends_on,
                due_text = CloseChecklist.DueText(new CloseDueRule((string)r.due_mode, (int)r.due_offset, (int?)r.due_day, (int)r.due_months)),
                link_title = LinkTitle((string?)r.link_type, (string?)r.link_key),
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/templates", async (HttpContext ctx, Db db, CloseTemplateInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await ValidateTemplateAsync(conn, tx, companyId, null, input);
            var id = await conn.ExecuteScalarAsync<int>($"""
                insert into close_task_templates(company_id, {TplCols}, created_by)
                values (@companyId, {TplVals}, @userId) returning id
                """, TplParams(companyId, input, ctx.UserId()), tx);
            await SaveTemplateDepsAsync(conn, tx, companyId, id, input.DependsOn);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "close-template", "close_task_templates", id, $"Thêm mẫu việc: {input.Title.Trim()}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CloseManage);

        g.MapPut("/templates/{id:int}", async (HttpContext ctx, Db db, int id, CloseTemplateInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await ValidateTemplateAsync(conn, tx, companyId, id, input);
            var n = await conn.ExecuteAsync("""
                update close_task_templates set sort_order = @SortOrder, group_name = @GroupName, title = @Title, description = @Description,
                    owner_user_id = @OwnerUserId, approver_user_id = @ApproverUserId, frequency = @Frequency, due_mode = @DueMode, due_offset = @DueOffset,
                    due_day = @DueDay, due_months = @DueMonths, required = @Required, link_type = @LinkType, link_key = @LinkKey, route = @Route,
                    is_active = @IsActive, updated_by = @userId, updated_at = now()
                where id = @id and company_id = @companyId
                """, new DynamicParameters(TplParams(companyId, input, ctx.UserId())).Also(p => p.Add("id", id)), tx);
            if (n == 0) throw new ErpException("Không tìm thấy mẫu việc.", 404);
            await SaveTemplateDepsAsync(conn, tx, companyId, id, input.DependsOn);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "close-template", "close_task_templates", id, $"Sửa mẫu việc: {input.Title.Trim()}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CloseManage);

        g.MapDelete("/templates/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var title = await conn.ExecuteScalarAsync<string?>("select title from close_task_templates where id = @id and company_id = @companyId",
                new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy mẫu việc.", 404);
            var users = await conn.QueryAsync<string>("""
                select t.title from close_task_template_deps d join close_task_templates t on t.id = d.template_id where d.depends_on_id = @id order by t.sort_order
                """, new { id }, tx);
            if (users.Any()) throw new ErpException($"Mẫu việc \"{title}\" là việc trước của: {string.Join(", ", users)} — bỏ phụ thuộc trước khi xoá.", 409);
            await conn.ExecuteAsync("delete from close_task_templates where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete-close-template", "close_task_templates", id, title);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CloseManage);

        // Nạp danh sách việc gợi ý (thêm việc chưa có theo tên; không gán người — đơn vị phân công sau).
        g.MapPost("/templates/suggested", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('close-tpl'), @companyId)", new { companyId }, tx);
            var existing = (await conn.QueryAsync<(int Id, string Title)>("select id, title from close_task_templates where company_id = @companyId",
                new { companyId }, tx)).ToDictionary(x => x.Title.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
            var ids = new Dictionary<int, int>();
            var added = 0;
            var baseOrder = await conn.ExecuteScalarAsync<int>("select coalesce(max(sort_order), 0) from close_task_templates where company_id = @companyId",
                new { companyId }, tx);
            var modules = await ModuleEndpoints.OfAsync(conn, companyId, tx);
            for (var i = 0; i < Suggested.Length; i++)
            {
                var s = Suggested[i];
                // Việc của phân hệ đã tắt (262) không gợi ý.
                if (s.Route is not null && AppModules.Hides(modules, s.Route) is not null) continue;
                if (existing.TryGetValue(s.Title, out var have)) { ids[i] = have; continue; }
                var input = new CloseTemplateInput(baseOrder + (i + 1) * 10, s.Group, s.Title, s.Description, null, null, s.Frequency, s.Mode, s.Offset, s.Day,
                    s.Months, s.Required, s.LinkType, s.LinkKey, s.Route, true, null);
                ids[i] = await conn.ExecuteScalarAsync<int>($"""
                    insert into close_task_templates(company_id, {TplCols}, created_by) values (@companyId, {TplVals}, @userId) returning id
                    """, TplParams(companyId, input, ctx.UserId()), tx);
                foreach (var d in s.Deps.Where(ids.ContainsKey))
                    await conn.ExecuteAsync("insert into close_task_template_deps(template_id, depends_on_id) values (@a, @b) on conflict do nothing",
                        new { a = ids[i], b = ids[d] }, tx);
                added++;
            }
            if (added > 0)
            {
                await CheckTemplateCyclesAsync(conn, tx, companyId);
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "close-template", "close_task_templates", null, $"Nạp {added} việc gợi ý");
            }
            await tx.CommitAsync();
            return Results.Ok(new { added });
        }).RequirePerm(Perm.CloseManage);

        // ---------------- danh mục của kỳ ----------------
        g.MapGet("/overview", async (HttpContext ctx, Db db, int year) =>
        {
            if (year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select m as month, c.id is not null as has_checklist, coalesce(f.is_locked, false) as locked,
                       count(t.id)::int as total, count(t.id) filter (where t.status in ('done', 'na'))::int as finished,
                       count(t.id) filter (where t.status not in ('done', 'na') and t.due_date < current_date)::int as overdue,
                       count(t.id) filter (where t.status = 'review')::int as review
                from generate_series(1, 12) m
                left join close_checklists c on c.company_id = @companyId and c.year = @year and c.month = m
                left join close_tasks t on t.checklist_id = c.id
                left join fiscal_periods f on f.company_id = @companyId and f.year = @year and f.month = m
                group by m, c.id, f.is_locked order by m
                """, new { companyId = ctx.CompanyId(), year }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{year:int}/{month:int}", async (HttpContext ctx, Db db, PeriodEndService pe, int year, int month) =>
        {
            CheckMonth(year, month);
            var companyId = ctx.CompanyId();
            var severities = await SyncAsync(db, pe, companyId, year, month);
            await using var conn = await db.OpenAsync();
            return Results.Ok(await PresentAsync(conn, ctx, companyId, year, month, severities));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/{year:int}/{month:int}/sync", async (HttpContext ctx, Db db, PeriodEndService pe, int year, int month) =>
        {
            CheckMonth(year, month);
            var companyId = ctx.CompanyId();
            var severities = await SyncAsync(db, pe, companyId, year, month);
            await using var conn = await db.OpenAsync();
            return Results.Ok(await PresentAsync(conn, ctx, companyId, year, month, severities));
        }).RequirePerm(Perm.VoucherView);

        // Sinh danh mục từ mẫu (chưa có → lập; đã có → thêm việc của mẫu mới chưa có trong danh mục, giữ nguyên việc đã có).
        g.MapPost("/{year:int}/{month:int}/generate", async (HttpContext ctx, Db db, int year, int month) =>
        {
            CheckMonth(year, month);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureOpenAsync(conn, tx, companyId, year, month);
            var (id, added) = await GenerateAsync(conn, tx, companyId, year, month, ctx.UserId());
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "close-generate", "close_checklists", id, $"{month:00}/{year}: thêm {added} việc từ mẫu");
            await tx.CommitAsync();
            return Results.Ok(new { id, added });
        }).RequirePerm(Perm.CloseManage);

        g.MapDelete("/{year:int}/{month:int}", async (HttpContext ctx, Db db, int year, int month) =>
        {
            CheckMonth(year, month);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureOpenAsync(conn, tx, companyId, year, month);
            var id = await conn.ExecuteScalarAsync<int?>("select id from close_checklists where company_id = @companyId and year = @year and month = @month for update",
                new { companyId, year, month }, tx) ?? throw new ErpException("Tháng này chưa có danh mục khoá sổ.", 404);
            var done = await conn.ExecuteScalarAsync<int>("select count(*)::int from close_tasks where checklist_id = @id and status in ('review', 'done')", new { id }, tx);
            await conn.ExecuteAsync("delete from close_checklists where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete-close-checklist", "close_checklists", id,
                $"{month:00}/{year}" + (done > 0 ? $" (có {done} việc đã hoàn thành / chờ duyệt)" : ""));
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CloseManage);

        // Thêm việc riêng cho kỳ.
        g.MapPost("/{year:int}/{month:int}/tasks", async (HttpContext ctx, Db db, int year, int month, CloseTaskInput input) =>
        {
            CheckMonth(year, month);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureOpenAsync(conn, tx, companyId, year, month);
            var checklist = await conn.ExecuteScalarAsync<int?>(
                "select id from close_checklists where company_id = @companyId and year = @year and month = @month for update", new { companyId, year, month }, tx)
                ?? throw new ErpException("Tháng này chưa có danh mục khoá sổ — sinh danh mục trước.");
            await ValidateTaskAsync(conn, tx, companyId, input);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into close_tasks(company_id, checklist_id, year, month, sort_order, group_name, title, description, owner_user_id, approver_user_id,
                    due_date, required, link_type, link_key, route, note)
                values (@companyId, @checklist, @year, @month, @SortOrder, @GroupName, @Title, @Description, @OwnerUserId, @ApproverUserId, @DueDate::date,
                    @Required, @LinkType, @LinkKey, @Route, @Note) returning id
                """, TaskParams(input, new { companyId, checklist, year, month }), tx);
            await SaveTaskDepsAsync(conn, tx, checklist, id, input.DependsOn);
            await Event(conn, tx, id, ctx.UserId(), "create", null, "todo", "Thêm việc riêng cho kỳ");
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "close-task", "close_tasks", id, $"{month:00}/{year} thêm việc: {input.Title.Trim()}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CloseManage);

        g.MapPut("/tasks/{id:int}", async (HttpContext ctx, Db db, int id, CloseTaskInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (checklist, year, month) = await TaskHeadAsync(conn, tx, companyId, id);
            await EnsureOpenAsync(conn, tx, companyId, year, month);
            await ValidateTaskAsync(conn, tx, companyId, input);
            var old = await conn.QuerySingleAsync<(string Status, int? Approver, string? LinkType, string? LinkKey)>(
                "select status, approver_user_id, link_type, link_key from close_tasks where id = @id", new { id }, tx);
            if (old.Status == "review" && input.ApproverUserId is null)
                throw new ErpException("Việc đang chờ duyệt — không bỏ người duyệt được (trả lại / duyệt trước).");
            if (old.Status is "review" or "done" && (old.LinkType != input.LinkType || old.LinkKey != input.LinkKey))
                throw new ErpException("Việc đã hoàn thành / chờ duyệt — mở lại trước khi đổi mục gắn kèm.");
            await conn.ExecuteAsync("""
                update close_tasks set sort_order = @SortOrder, group_name = @GroupName, title = @Title, description = @Description, owner_user_id = @OwnerUserId,
                    approver_user_id = @ApproverUserId, due_date = @DueDate::date, required = @Required, link_type = @LinkType, link_key = @LinkKey,
                    route = @Route, note = @Note, updated_at = now()
                where id = @id
                """, TaskParams(input, new { id }), tx);
            await SaveTaskDepsAsync(conn, tx, checklist, id, input.DependsOn);
            await Event(conn, tx, id, ctx.UserId(), "edit", null, null, "Sửa việc (người phụ trách / người duyệt / hạn / phụ thuộc…)");
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "close-task", "close_tasks", id, $"{month:00}/{year} sửa việc: {input.Title.Trim()}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CloseManage);

        g.MapDelete("/tasks/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (_, year, month) = await TaskHeadAsync(conn, tx, companyId, id);
            await EnsureOpenAsync(conn, tx, companyId, year, month);
            var users = await conn.QueryAsync<string>(
                "select t.title from close_task_deps d join close_tasks t on t.id = d.task_id where d.depends_on_id = @id order by t.sort_order", new { id }, tx);
            if (users.Any()) throw new ErpException($"Việc này là việc trước của: {string.Join(", ", users)} — bỏ phụ thuộc trước khi xoá.", 409);
            var title = await conn.ExecuteScalarAsync<string>("delete from close_tasks where id = @id returning title", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete-close-task", "close_tasks", id, $"{month:00}/{year}: {title}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CloseManage);

        // Bắt đầu / hoàn thành / duyệt / trả lại / mở lại / không áp dụng / bỏ không áp dụng.
        g.MapPost("/tasks/{id:int}/action", async (HttpContext ctx, Db db, PeriodEndService pe, int id, CloseActionInput input) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            string? severity = null;
            int year, month;
            (string? Type, string? Key) link;
            await using (var c0 = await db.OpenAsync())
            {
                (_, year, month) = await TaskHeadAsync(c0, null, companyId, id);
                link = await c0.QuerySingleAsync<(string? Type, string? Key)>("select link_type, link_key from close_tasks where id = @id", new { id });
            }
            // Kiểm tra trước khoá tự mở kết nối: chạy sau khi đã trả c0 (không giữ hai kết nối cùng lúc).
            if (input.Action == "complete" && link.Type is not null)
            {
                var items = (await PeriodCloseCheckEndpoints.RunAsync(db, pe, companyId, year, month)).Items;
                severity = CloseChecklist.LinkSeverity(link.Type, link.Key!, items);
            }
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (checklist, _, _) = await TaskHeadAsync(conn, tx, companyId, id, forUpdate: true);
            await EnsureOpenAsync(conn, tx, companyId, year, month);
            var tasks = await LoadTasksAsync(conn, tx, checklist);
            var t = tasks[id];
            var note = input.Note?.Trim();
            if (note is { Length: > 2000 }) throw new ErpException("Ghi chú tối đa 2000 ký tự.");
            var to = CloseChecklist.Transition(t.State, input.Action, new CloseActor(userId, ctx.User.HasPerm(Perm.CloseManage)), note,
                d => CloseChecklist.Finished(tasks[d].Status), severity);
            await ApplyAsync(conn, tx, tasks, id, to, userId, input.Action, string.IsNullOrEmpty(note) ? null : note);
            await Audit.WriteAsync(conn, tx, companyId, userId, "close-" + input.Action, "close_tasks", id,
                $"{month:00}/{year} {t.Title}: {CloseChecklist.StatusLabel(t.Status)} → {CloseChecklist.StatusLabel(to)}" + (string.IsNullOrEmpty(note) ? "" : $" — {note}"));
            await tx.CommitAsync();
            return Results.Ok(new { status = to });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/tasks/{id:int}/events", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await TaskHeadAsync(conn, null, companyId, id);
            var rows = await conn.QueryAsync<(long Id, DateTime At, string? UserName, string Action, string? From, string? To, string? Note)>("""
                select e.id, e.at, u.full_name, e.action, e.from_status, e.to_status, e.note
                from close_task_events e left join users u on u.id = e.user_id where e.task_id = @id order by e.id
                """, new { id });
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, at = r.At, user_name = r.UserName ?? "Hệ thống", action = r.Action,
                from_status = r.From is null ? null : CloseChecklist.StatusLabel(r.From), to_status = r.To is null ? null : CloseChecklist.StatusLabel(r.To), note = r.Note,
            }));
        }).RequirePerm(Perm.VoucherView);
    }

    // =====================================================================
    // Lưu trữ / quy tắc dùng chung
    // =====================================================================

    private static void CheckMonth(int year, int month)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12) throw new ErpException("Tháng không hợp lệ.");
    }

    internal sealed record CloseSettings(string WorkDays, int RemindDays, bool Require);

    internal static async Task<CloseSettings> SettingsAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => await conn.QuerySingleOrDefaultAsync<CloseSettings>("""
               select close_work_days as "WorkDays", close_remind_days as "RemindDays", close_require_checklist as "Require"
               from company_settings where company_id = @companyId
               """, new { companyId }, tx) ?? new CloseSettings("1111100", 2, false);

    internal static async Task<CloseCalendar> CalendarAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var s = await SettingsAsync(conn, tx, companyId);
        var holidays = await conn.QueryAsync<DateTime>(
            "select d::timestamp from company_settings, unnest(holidays) d where company_id = @companyId", new { companyId }, tx);
        return new CloseCalendar(s.WorkDays, holidays);
    }

    private static async Task EnsureOpenAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int year, int month)
    {
        if (await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from fiscal_periods where company_id = @companyId and year = @year and month = @month and is_locked)",
                new { companyId, year, month }, tx))
            throw new ErpException($"Tháng {month:00}/{year} đã khoá sổ — danh mục khoá sổ chỉ xem (mở khoá sổ nếu cần sửa).");
    }

    private static async Task<(int Checklist, int Year, int Month)> TaskHeadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
    {
        if (forUpdate)
        {
            var cl = await conn.ExecuteScalarAsync<int?>("select checklist_id from close_tasks where id = @id and company_id = @companyId", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy việc.", 404);
            await conn.ExecuteAsync("select 1 from close_checklists where id = @cl for update", new { cl }, tx);
        }
        var r = await conn.QuerySingleOrDefaultAsync<(int Checklist, int Year, int Month)>(
            "select checklist_id, year, month from close_tasks where id = @id and company_id = @companyId", new { id, companyId }, tx);
        return r.Checklist == 0 ? throw new ErpException("Không tìm thấy việc.", 404) : r;
    }

    private static string? LinkTitle(string? type, string? key) => type switch
    {
        "job" => PeriodEndService.Jobs.FirstOrDefault(j => j.Job == key).Title is { } t ? "Nghiệp vụ: " + t : key,
        "check" => CloseChecklist.CheckLinks.FirstOrDefault(c => c.Key == key).Title is { } c ? "Kiểm tra: " + c : key,
        _ => null,
    };

    private static void ValidateLink(string? type, string? key, string? route)
    {
        if (type is null != key is null) throw new ErpException("Chọn đủ loại và mục gắn kèm (hoặc bỏ trống cả hai).");
        if (type == "job" && PeriodEndService.Jobs.All(j => j.Job != key)) throw new ErpException("Nghiệp vụ cuối kỳ gắn kèm không hợp lệ.");
        if (type == "check" && CloseChecklist.CheckLinks.All(c => c.Key != key)) throw new ErpException("Mục kiểm tra gắn kèm không hợp lệ.");
        if (type is not (null or "job" or "check")) throw new ErpException("Loại mục gắn kèm không hợp lệ.");
        if (route is not null && !RouteRx.IsMatch(route)) throw new ErpException("Màn hình xử lý không hợp lệ.");
    }

    private static async Task ValidatePeopleAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? owner, int? approver)
    {
        if (owner is not null && owner == approver) throw new ErpException("Người duyệt phải khác người phụ trách.");
        foreach (var (u, label) in new[] { (owner, "Người phụ trách"), (approver, "Người duyệt") })
        {
            if (u is null) continue;
            var ok = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from users x where x.id = @u and x.is_active
                    and (x.is_admin or exists(select 1 from user_companies uc where uc.user_id = x.id and uc.company_id = @companyId)))
                """, new { u, companyId }, tx);
            if (!ok) throw new ErpException($"{label} không phải người dùng đang hoạt động của đơn vị.");
        }
    }

    private static void ValidateText(string group, string title, string? description)
    {
        if (string.IsNullOrWhiteSpace(group) || group.Trim().Length > 100) throw new ErpException("Nhóm việc bắt buộc, tối đa 100 ký tự.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) throw new ErpException("Tên việc bắt buộc, tối đa 200 ký tự.");
        if (description is { Length: > 4000 }) throw new ErpException("Hướng dẫn tối đa 4000 ký tự.");
    }

    // ---------------- mẫu ----------------
    private const string TplCols = "sort_order, group_name, title, description, owner_user_id, approver_user_id, frequency, due_mode, due_offset, due_day, "
        + "due_months, required, link_type, link_key, route, is_active";
    private const string TplVals = "@SortOrder, @GroupName, @Title, @Description, @OwnerUserId, @ApproverUserId, @Frequency, @DueMode, @DueOffset, @DueDay, "
        + "@DueMonths, @Required, @LinkType, @LinkKey, @Route, @IsActive";

    private static object TplParams(int companyId, CloseTemplateInput i, int userId) => new
    {
        companyId, userId, i.SortOrder, GroupName = i.GroupName.Trim(), Title = i.Title.Trim(), Description = Blank(i.Description), i.OwnerUserId,
        i.ApproverUserId, i.Frequency, i.DueMode, DueOffset = i.DueMode == "workday" ? i.DueOffset : 0, DueDay = i.DueMode == "calendar" ? i.DueDay : null,
        DueMonths = i.DueMode == "calendar" ? i.DueMonths : 1, i.Required, i.LinkType, i.LinkKey, Route = Blank(i.Route), i.IsActive,
    };

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static async Task ValidateTemplateAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? id, CloseTemplateInput i)
    {
        ValidateText(i.GroupName, i.Title, i.Description);
        if (!CloseChecklist.Frequencies.Contains(i.Frequency)) throw new ErpException("Tần suất không hợp lệ.");
        CloseChecklist.ValidateRule(new CloseDueRule(i.DueMode, i.DueOffset, i.DueDay, i.DueMonths));
        ValidateLink(i.LinkType, i.LinkKey, Blank(i.Route));
        await ValidatePeopleAsync(conn, tx, companyId, i.OwnerUserId, i.ApproverUserId);
        // So tên không phân biệt hoa thường ở phía ứng dụng (lower() của CSDL theo locale có thể không hạ chữ có dấu).
        var titles = await conn.QueryAsync<string>("select title from close_task_templates where company_id = @companyId and id <> coalesce(@id, 0)",
            new { companyId, id }, tx);
        if (titles.Any(t => string.Equals(t.Trim(), i.Title.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new ErpException($"Đã có mẫu việc \"{i.Title.Trim()}\".", 409);
        var deps = (i.DependsOn ?? []).Distinct().ToList();
        if (id is int self && deps.Contains(self)) throw new ErpException("Việc không phụ thuộc vào chính nó.");
        if (deps.Count > 0)
        {
            var found = await conn.ExecuteScalarAsync<int>("select count(*)::int from close_task_templates where company_id = @companyId and id = any(@deps)",
                new { companyId, deps = deps.ToArray() }, tx);
            if (found != deps.Count) throw new ErpException("Việc phụ thuộc không thuộc mẫu của đơn vị.");
        }
    }

    private static async Task SaveTemplateDepsAsync(IDbConnection conn, IDbTransaction tx, int companyId, int id, int[]? deps)
    {
        await conn.ExecuteAsync("delete from close_task_template_deps where template_id = @id", new { id }, tx);
        foreach (var d in (deps ?? []).Distinct())
            await conn.ExecuteAsync("insert into close_task_template_deps(template_id, depends_on_id) values (@id, @d)", new { id, d }, tx);
        await CheckTemplateCyclesAsync(conn, tx, companyId);
    }

    private static async Task CheckTemplateCyclesAsync(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        var rows = (await conn.QueryAsync<(int Id, string Title, int? Dep)>("""
            select t.id, t.title, d.depends_on_id from close_task_templates t left join close_task_template_deps d on d.template_id = t.id
            where t.company_id = @companyId
            """, new { companyId }, tx)).ToList();
        var names = rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Title);
        var map = rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => (IReadOnlyList<int>)g.Where(r => r.Dep is not null).Select(r => r.Dep!.Value).ToList());
        CloseChecklist.Order(map, x => names[x]);
    }

    // ---------------- sinh danh mục ----------------
    internal static async Task<(int Id, int Added)> GenerateAsync(IDbConnection conn, IDbTransaction tx, int companyId, int year, int month, int userId)
    {
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('close-gen'), @companyId)", new { companyId }, tx);
        var id = await conn.ExecuteScalarAsync<int?>("select id from close_checklists where company_id = @companyId and year = @year and month = @month",
            new { companyId, year, month }, tx)
            ?? await conn.ExecuteScalarAsync<int>("""
                insert into close_checklists(company_id, year, month, generated_by) values (@companyId, @year, @month, @userId) returning id
                """, new { companyId, year, month, userId }, tx);
        var modules = await ModuleEndpoints.OfAsync(conn, companyId, tx);
        var tpls = (await conn.QueryAsync<(int Id, int SortOrder, string GroupName, string Title, string? Description, int? Owner, int? Approver, string Frequency,
            string DueMode, int DueOffset, int? DueDay, int DueMonths, bool Required, string? LinkType, string? LinkKey, string? Route)>("""
            select id, sort_order, group_name, title, description, owner_user_id, approver_user_id, frequency, due_mode, due_offset, due_day, due_months,
                   required, link_type, link_key, route
            from close_task_templates t
            where company_id = @companyId and is_active
              and not exists(select 1 from close_tasks x where x.checklist_id = @id and x.template_id = t.id)
            order by sort_order, id
            """, new { companyId, id }, tx)).Where(t => CloseChecklist.Applies(t.Frequency, month) && (t.Route is null || AppModules.Hides(modules, t.Route) is null)).ToList();
        if (tpls.Count == 0)
        {
            var any = await conn.ExecuteScalarAsync<int>("select count(*)::int from close_tasks where checklist_id = @id", new { id }, tx);
            if (any == 0)
                throw new ErpException($"Không có mẫu việc đang dùng áp dụng cho tháng {month:00}/{year} — khai mẫu việc (hoặc nạp việc gợi ý) trước.");
            return (id, 0);
        }
        var cal = await CalendarAsync(conn, tx, companyId);
        var map = new Dictionary<int, int>();
        foreach (var t in tpls)
        {
            var due = CloseChecklist.DueDate(new CloseDueRule(t.DueMode, t.DueOffset, t.DueDay, t.DueMonths), year, month, cal);
            var tid = await conn.ExecuteScalarAsync<int>("""
                insert into close_tasks(company_id, checklist_id, year, month, template_id, sort_order, group_name, title, description, owner_user_id,
                    approver_user_id, due_date, required, link_type, link_key, route)
                values (@companyId, @id, @year, @month, @tpl, @SortOrder, @GroupName, @Title, @Description, @Owner, @Approver, @due::date, @Required,
                    @LinkType, @LinkKey, @Route) returning id
                """, new { companyId, id, year, month, tpl = t.Id, t.SortOrder, t.GroupName, t.Title, t.Description, t.Owner, t.Approver, due, t.Required,
                    t.LinkType, t.LinkKey, t.Route }, tx);
            map[t.Id] = tid;
            await Event(conn, tx, tid, userId, "create", null, "todo", "Sinh từ mẫu");
        }
        // Phụ thuộc theo mẫu: chỉ giữa các việc cùng có trong danh mục (việc mới với việc mới hoặc việc đã có từ mẫu).
        var inList = (await conn.QueryAsync<(int Tpl, int Task)>(
            "select template_id, id from close_tasks where checklist_id = @id and template_id is not null", new { id }, tx)).ToDictionary(x => x.Tpl, x => x.Task);
        var deps = await conn.QueryAsync<(int Tpl, int Dep)>("""
            select d.template_id, d.depends_on_id from close_task_template_deps d join close_task_templates t on t.id = d.template_id
            where t.company_id = @companyId
            """, new { companyId }, tx);
        foreach (var (tpl, dep) in deps)
            if (inList.TryGetValue(tpl, out var a) && inList.TryGetValue(dep, out var b) && (map.ContainsKey(tpl) || map.ContainsKey(dep)))
                await conn.ExecuteAsync("insert into close_task_deps(task_id, depends_on_id) values (@a, @b) on conflict do nothing", new { a, b }, tx);
        await CheckTaskCyclesAsync(conn, tx, id);
        return (id, tpls.Count);
    }

    // ---------------- việc của kỳ ----------------
    private static object TaskParams(CloseTaskInput i, object extra)
    {
        var p = new DynamicParameters(extra);
        p.AddDynamicParams(new
        {
            i.SortOrder, GroupName = i.GroupName.Trim(), Title = i.Title.Trim(), Description = Blank(i.Description), i.OwnerUserId, i.ApproverUserId,
            DueDate = i.DueDate.Date, i.Required, i.LinkType, i.LinkKey, Route = Blank(i.Route), Note = Blank(i.Note),
        });
        return p;
    }

    private static async Task ValidateTaskAsync(IDbConnection conn, IDbTransaction tx, int companyId, CloseTaskInput i)
    {
        ValidateText(i.GroupName, i.Title, i.Description);
        if (i.Note is { Length: > 2000 }) throw new ErpException("Ghi chú tối đa 2000 ký tự.");
        if (i.DueDate.Year is < 2000 or > 2100) throw new ErpException("Hạn không hợp lệ.");
        ValidateLink(i.LinkType, i.LinkKey, Blank(i.Route));
        await ValidatePeopleAsync(conn, tx, companyId, i.OwnerUserId, i.ApproverUserId);
    }

    private static async Task SaveTaskDepsAsync(IDbConnection conn, IDbTransaction tx, int checklist, int id, int[]? deps)
    {
        var list = (deps ?? []).Distinct().ToArray();
        if (list.Contains(id)) throw new ErpException("Việc không phụ thuộc vào chính nó.");
        if (list.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*)::int from close_tasks where checklist_id = @checklist and id = any(@list)",
                new { checklist, list }, tx) != list.Length)
            throw new ErpException("Việc phụ thuộc không thuộc cùng danh mục.");
        await conn.ExecuteAsync("delete from close_task_deps where task_id = @id", new { id }, tx);
        foreach (var d in list)
            await conn.ExecuteAsync("insert into close_task_deps(task_id, depends_on_id) values (@id, @d)", new { id, d }, tx);
        await CheckTaskCyclesAsync(conn, tx, checklist);
    }

    private static async Task CheckTaskCyclesAsync(IDbConnection conn, IDbTransaction tx, int checklist)
    {
        var tasks = await LoadTasksAsync(conn, tx, checklist);
        CloseChecklist.Order(tasks.ToDictionary(t => t.Key, t => (IReadOnlyList<int>)t.Value.Deps), x => tasks[x].Title);
    }

    internal static async Task<Dictionary<int, TaskRow>> LoadTasksAsync(IDbConnection conn, IDbTransaction? tx, int checklist)
    {
        var tasks = (await conn.QueryAsync<TaskRow>($"select {TaskCols} from close_tasks t {TaskJoins} where t.checklist_id = @checklist order by t.sort_order, t.id",
            new { checklist }, tx)).ToDictionary(t => t.Id);
        foreach (var (task, dep) in await conn.QueryAsync<(int, int)>("""
                     select d.task_id, d.depends_on_id from close_task_deps d join close_tasks t on t.id = d.task_id where t.checklist_id = @checklist
                     """, new { checklist }, tx))
            tasks[task].Deps.Add(dep);
        return tasks;
    }

    private static Task Event(IDbConnection conn, IDbTransaction tx, int taskId, int? userId, string action, string? from, string? to, string? note)
        => conn.ExecuteAsync("""
            insert into close_task_events(task_id, user_id, action, from_status, to_status, note) values (@taskId, @userId, @action, @from, @to, @note)
            """, new { taskId, userId, action, from, to, note }, tx);

    /// <summary>
    /// Ghi trạng thái mới (userId null = hệ thống) + nhật ký; việc đã xong (hoàn thành / không áp dụng) quay về chưa xong thì các việc sau đã hoàn thành /
    /// chờ duyệt mở lại theo.
    /// </summary>
    private static async Task ApplyAsync(IDbConnection conn, IDbTransaction tx, Dictionary<int, TaskRow> tasks, int id, string to, int? userId, string action,
        string? note)
    {
        var t = tasks[id];
        var from = t.Status;
        var auto = userId is null;
        switch (to)
        {
            case "in_progress":
                await conn.ExecuteAsync("""
                    update close_tasks set status = 'in_progress', started_at = coalesce(started_at, now()), completed_at = null, completed_by = null,
                        approved_at = null, approved_by = null, auto = false, updated_at = now() where id = @id
                    """, new { id }, tx);
                break;
            case "review":
                await conn.ExecuteAsync("""
                    update close_tasks set status = 'review', started_at = coalesce(started_at, now()), completed_at = now(), completed_by = @userId,
                        auto = @auto, updated_at = now() where id = @id
                    """, new { id, userId, auto }, tx);
                break;
            case "done" when from == "review":
                await conn.ExecuteAsync("update close_tasks set status = 'done', approved_at = now(), approved_by = @userId, updated_at = now() where id = @id",
                    new { id, userId }, tx);
                break;
            case "done":
                await conn.ExecuteAsync("""
                    update close_tasks set status = 'done', started_at = coalesce(started_at, now()), completed_at = now(), completed_by = @userId,
                        auto = @auto, updated_at = now() where id = @id
                    """, new { id, userId, auto }, tx);
                break;
            case "na":
                await conn.ExecuteAsync("update close_tasks set status = 'na', na_reason = @note, updated_at = now() where id = @id", new { id, note }, tx);
                break;
            case "todo":
                await conn.ExecuteAsync("""
                    update close_tasks set status = 'todo', na_reason = null, started_at = null, completed_at = null, completed_by = null, approved_at = null,
                        approved_by = null, auto = false, updated_at = now() where id = @id
                    """, new { id }, tx);
                break;
        }
        await Event(conn, tx, id, userId, action, from, to, note);
        // Bản ghi chép (with) giữ nguyên danh sách phụ thuộc.
        var approve = to == "done" && from == "review";
        tasks[id] = t with
        {
            Status = to,
            Auto = to is "review" || (to == "done" && !approve) ? auto : approve ? t.Auto : false,
            CompletedBy = to is "review" || (to == "done" && !approve) ? userId : approve || to == "na" ? t.CompletedBy : null,
        };

        if (CloseChecklist.Finished(from) && !CloseChecklist.Finished(to))
        {
            var deps = tasks.ToDictionary(x => x.Key, x => (IReadOnlyList<int>)x.Value.Deps);
            foreach (var d in CloseChecklist.Dependents(id, deps).OrderBy(x => tasks[x].SortOrder))
            {
                var dt = tasks[d];
                if (dt.Status is not ("review" or "done")) continue;
                await conn.ExecuteAsync("""
                    update close_tasks set status = 'in_progress', completed_at = null, completed_by = null, approved_at = null, approved_by = null, auto = false,
                        updated_at = now() where id = @d
                    """, new { d }, tx);
                await Event(conn, tx, d, null, "reopen", dt.Status, "in_progress", $"Mở lại do việc trước \"{t.Title}\" mở lại");
                tasks[d] = dt with { Status = "in_progress", Auto = false, CompletedBy = null };
            }
        }
    }

    /// <summary>
    /// Cập nhật việc gắn nghiệp vụ cuối kỳ / mục kiểm tra theo kết quả kiểm tra trước khoá (kỳ chưa khoá, đã có danh mục). Trả về mức từng mục gắn kèm
    /// (null nếu không chạy kiểm tra).
    /// </summary>
    internal static async Task<Dictionary<string, string>?> SyncAsync(Db db, PeriodEndService pe, int companyId, int year, int month)
    {
        await using (var c0 = await db.OpenAsync())
        {
            var has = await c0.ExecuteScalarAsync<bool>("""
                select exists(select 1 from close_checklists c join close_tasks t on t.checklist_id = c.id
                              where c.company_id = @companyId and c.year = @year and c.month = @month and t.link_type is not null)
                   and not exists(select 1 from fiscal_periods where company_id = @companyId and year = @year and month = @month and is_locked)
                """, new { companyId, year, month });
            if (!has) return null;
        }
        var items = (await PeriodCloseCheckEndpoints.RunAsync(db, pe, companyId, year, month)).Items;
        var severities = new Dictionary<string, string>();
        foreach (var (k, _, _) in PeriodEndService.Jobs) severities["job:" + k] = CloseChecklist.LinkSeverity("job", k, items);
        foreach (var (k, _) in CloseChecklist.CheckLinks) severities["check:" + k] = CloseChecklist.LinkSeverity("check", k, items);

        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var checklist = await conn.ExecuteScalarAsync<int?>(
            "select id from close_checklists where company_id = @companyId and year = @year and month = @month for update", new { companyId, year, month }, tx);
        if (checklist is null || await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from fiscal_periods where company_id = @companyId and year = @year and month = @month and is_locked)",
                new { companyId, year, month }, tx))
            return severities;
        var tasks = await LoadTasksAsync(conn, tx, checklist.Value);
        var order = CloseChecklist.Order(tasks.ToDictionary(t => t.Key, t => (IReadOnlyList<int>)t.Value.Deps), x => tasks[x].Title);
        for (var pass = 0; pass <= tasks.Count; pass++)
        {
            var changed = false;
            foreach (var id in order)
            {
                var t = tasks[id];
                if (t.LinkType is null) continue;
                var sev = severities[$"{t.LinkType}:{t.LinkKey}"];
                var to = CloseChecklist.AutoStatus(t.State, sev, t.Deps.All(d => CloseChecklist.Finished(tasks[d].Status)));
                if (to is null) continue;
                var note = to == "in_progress"
                    ? $"Hệ thống mở lại: {LinkTitle(t.LinkType, t.LinkKey)} chưa đạt"
                    : $"Hệ thống hoàn thành: {LinkTitle(t.LinkType, t.LinkKey)} đạt";
                await ApplyAsync(conn, tx, tasks, id, to, null, to == "in_progress" ? "auto-reopen" : "auto-complete", note);
                changed = true;
            }
            if (!changed) break;
        }
        await tx.CommitAsync();
        return severities;
    }

    private static async Task<object> PresentAsync(IDbConnection conn, HttpContext ctx, int companyId, int year, int month, Dictionary<string, string>? severities)
    {
        var userId = ctx.UserId();
        var today = DateTime.Today;
        var locked = await conn.ExecuteScalarAsync<bool>(
            "select exists(select 1 from fiscal_periods where company_id = @companyId and year = @year and month = @month and is_locked)", new { companyId, year, month });
        var head = await conn.QuerySingleOrDefaultAsync<(int Id, DateTime At, string? By)>("""
            select c.id, c.generated_at, u.full_name from close_checklists c left join users u on u.id = c.generated_by
            where c.company_id = @companyId and c.year = @year and c.month = @month
            """, new { companyId, year, month });
        var applicable = (await conn.QueryAsync<string>("select frequency from close_task_templates where company_id = @companyId and is_active",
            new { companyId })).Count(f => CloseChecklist.Applies(f, month));
        List<TaskRow> tasks = head.Id == 0 ? [] : (await LoadTasksAsync(conn, null, head.Id)).Values.OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToList();
        var byId = tasks.ToDictionary(t => t.Id);
        bool Overdue(TaskRow t) => !CloseChecklist.Finished(t.Status) && t.DueDate.Date < today;
        var manager = ctx.User.HasPerm(Perm.CloseManage);
        return new
        {
            year, month, locked, can_manage = manager && !locked, user_id = userId, applicable_templates = applicable,
            checklist = head.Id == 0 ? null : new { id = head.Id, generated_at = head.At, generated_by_name = head.By },
            summary = new
            {
                total = tasks.Count, finished = tasks.Count(t => CloseChecklist.Finished(t.Status)), overdue = tasks.Count(Overdue),
                review = tasks.Count(t => t.Status == "review"), required_open = tasks.Count(t => t.Required && !CloseChecklist.Finished(t.Status)),
                unassigned = tasks.Count(t => t.OwnerUserId is null && !CloseChecklist.Finished(t.Status)),
                mine = tasks.Count(t => !CloseChecklist.Finished(t.Status) && (t.OwnerUserId == userId || (t.Status == "review" && t.ApproverUserId == userId))),
            },
            tasks = tasks.Select(t =>
            {
                var blocked = t.Deps.Any(d => !CloseChecklist.Finished(byId[d].Status));
                string? sev = t.LinkType is null || severities is null ? null : severities.GetValueOrDefault($"{t.LinkType}:{t.LinkKey}");
                return new
                {
                    id = t.Id, sort_order = t.SortOrder, group_name = t.GroupName, title = t.Title, description = t.Description,
                    owner_user_id = t.OwnerUserId, owner_name = t.OwnerName, approver_user_id = t.ApproverUserId, approver_name = t.ApproverName,
                    due_date = t.DueDate, required = t.Required, link_type = t.LinkType, link_key = t.LinkKey, link_title = LinkTitle(t.LinkType, t.LinkKey),
                    link_severity = sev, route = t.Route, status = t.Status, status_label = CloseChecklist.StatusLabel(t.Status), auto = t.Auto,
                    started_at = t.StartedAt, completed_at = t.CompletedAt, completed_by_name = t.CompletedBy is null && t.CompletedAt is not null ? "Hệ thống" : t.CompletedByName,
                    approved_at = t.ApprovedAt, approved_by_name = t.ApprovedByName, na_reason = t.NaReason, note = t.Note, template_id = t.TemplateId,
                    files = t.Files, depends_on = t.Deps.OrderBy(d => byId[d].SortOrder).ToList(),
                    depends_on_titles = t.Deps.OrderBy(d => byId[d].SortOrder).Select(d => byId[d].Title).ToList(),
                    blocked, overdue = Overdue(t),
                    mine = t.OwnerUserId == userId, to_approve = t.Status == "review" && t.ApproverUserId == userId,
                };
            }),
            groups = tasks.GroupBy(t => t.GroupName).Select(g2 => new
            {
                group_name = g2.Key, total = g2.Count(), finished = g2.Count(t => CloseChecklist.Finished(t.Status)), overdue = g2.Count(Overdue),
                review = g2.Count(t => t.Status == "review"),
            }),
            people = tasks.GroupBy(t => (t.OwnerUserId, t.OwnerName)).Select(g2 => new
            {
                user_id = g2.Key.OwnerUserId, name = g2.Key.OwnerName ?? "(Chưa phân công)", total = g2.Count(),
                finished = g2.Count(t => CloseChecklist.Finished(t.Status)), overdue = g2.Count(Overdue),
                to_approve = tasks.Count(t => t.Status == "review" && g2.Key.OwnerUserId is not null && t.ApproverUserId == g2.Key.OwnerUserId),
            }).OrderBy(p => p.user_id is null ? 1 : 0).ThenBy(p => p.name),
        };
    }

    /// <summary>
    /// Việc chặn khoá sổ tháng: (đồng bộ việc gắn kèm trước) việc bắt buộc chưa hoàn thành / không áp dụng; đơn vị bắt buộc có danh mục mà tháng có mẫu
    /// áp dụng nhưng chưa sinh danh mục.
    /// </summary>
    internal static async Task<List<string>> BlockersAsync(Db db, PeriodEndService pe, int companyId, int year, int month)
    {
        await SyncAsync(db, pe, companyId, year, month);
        await using var conn = await db.OpenAsync();
        var list = new List<string>();
        var checklist = await conn.ExecuteScalarAsync<int?>("select id from close_checklists where company_id = @companyId and year = @year and month = @month",
            new { companyId, year, month });
        if (checklist is null)
        {
            var s = await SettingsAsync(conn, null, companyId);
            if (s.Require && (await conn.QueryAsync<string>("select frequency from close_task_templates where company_id = @companyId and is_active",
                    new { companyId })).Any(f => CloseChecklist.Applies(f, month)))
                list.Add($"Chưa sinh danh mục khoá sổ tháng {month:00}/{year} (đơn vị bắt buộc có danh mục trước khi khoá sổ)");
            return list;
        }
        var open = await conn.QueryAsync<(string Title, string Status, string? Owner)>("""
            select t.title, t.status, u.full_name from close_tasks t left join users u on u.id = t.owner_user_id
            where t.checklist_id = @checklist and t.required and t.status not in ('done', 'na') order by t.sort_order, t.id
            """, new { checklist });
        list.AddRange(open.Select(o => $"{o.Title} ({CloseChecklist.StatusLabel(o.Status)}{(o.Owner is null ? "" : " — " + o.Owner)})"));
        return list;
    }

    // ---------------- việc gợi ý ----------------
    private sealed record SuggestedTask(string Group, string Title, string Description, string Frequency, string Mode, int Offset, int? Day, int Months,
        bool Required, string? LinkType, string? LinkKey, string? Route, int[] Deps);

    /// <summary>
    /// Danh sách việc khoá sổ tháng thường gặp (gợi ý — đơn vị sửa tên, hạn, người phụ trách, bỏ việc không dùng). Hạn tính theo ngày làm việc sau cuối
    /// tháng; việc nộp tờ khai thuế để hạn theo ngày lịch, đơn vị đối chiếu lại hạn nộp hiện hành và kỳ khai (tháng / quý) của mình.
    /// </summary>
    private static readonly SuggestedTask[] Suggested =
    [
        new("Tiền", "Đối chiếu sổ quỹ tiền mặt với biên bản kiểm kê quỹ", "Kiểm kê quỹ cuối tháng, đối chiếu số dư 111 với biên bản kiểm kê; xử lý chênh lệch thừa / thiếu.",
            "monthly", "workday", 1, null, 1, true, null, null, "cash/cash-count", []),
        new("Tiền", "Đối chiếu tiền gửi ngân hàng với sao kê", "Đối chiếu số dư, phát sinh 112 từng tài khoản với sao kê ngân hàng; ghi các khoản ngân hàng đã ghi mà sổ chưa có.",
            "monthly", "workday", 2, null, 1, true, null, null, "cash/bank-reconcile", []),
        new("Mua bán, công nợ", "Ghi sổ đủ chứng từ trong tháng", "Nhận đủ hoá đơn mua, lập đủ hoá đơn bán, ghi sổ hết chứng từ nháp của tháng.",
            "monthly", "workday", 2, null, 1, true, "check", "drafts", "gl/post-batch", []),
        new("Mua bán, công nợ", "Sổ chi tiết công nợ khớp sổ cái", "Mọi số dư TK theo dõi đối tượng (131, 331, 141…) gắn đối tượng; đối chiếu công nợ với khách hàng / NCC lớn.",
            "monthly", "workday", 3, null, 1, true, "check", "partner-gl", "gl/summary-partner", [2]),
        new("Kho", "Tính giá xuất kho", "Tính lại giá xuất kho đến cuối tháng sau khi đã ghi đủ chứng từ nhập / xuất.",
            "monthly", "workday", 3, null, 1, true, "check", "cost-recalc", "inventory/recalc-cost", [2]),
        new("Kho", "Kiểm tra tồn kho âm", "Không còn mặt hàng tồn âm cuối tháng.", "monthly", "workday", 3, null, 1, true, "check", "negative-stock", "inventory/by-warehouse", [2]),
        new("Kho", "Tồn kho khớp sổ cái", "Giá trị tồn trên tổng hợp nhập xuất tồn khớp số dư TK hàng tồn kho.", "monthly", "workday", 4, null, 1, true, "check", "stock-gl",
            "inventory/stock-summary", [4]),
        new("Tài sản, phân bổ", "Trích khấu hao TSCĐ", "Trích khấu hao tháng ở Thực hiện cuối kỳ.", "monthly", "workday", 3, null, 1, true, "job", "depreciation", "gl/period-end", []),
        new("Tài sản, phân bổ", "Phân bổ công cụ dụng cụ, chi phí trả trước", "Phân bổ CCDC tháng ở Thực hiện cuối kỳ.", "monthly", "workday", 3, null, 1, true, "job",
            "allocation", "gl/period-end", []),
        new("Tài sản, phân bổ", "Phân bổ doanh thu chưa thực hiện", "Phân bổ 3387 vào doanh thu tháng.", "monthly", "workday", 3, null, 1, true, "job", "deferred-revenue",
            "gl/period-end", []),
        new("Tài sản, phân bổ", "Trích lãi vay", "Trích trước lãi vay phải trả của tháng.", "monthly", "workday", 3, null, 1, true, "job", "loan-interest", "gl/period-end", []),
        new("Giá thành", "Tính giá thành sản phẩm", "Tính giá thành sau khi đã tính giá xuất kho, khấu hao, phân bổ.", "monthly", "workday", 4, null, 1, true, "job", "costing",
            "costing/run", [4, 7, 8]),
        new("Ngoại tệ, thuế", "Tính lại tỷ giá ghi sổ", "Chứng từ ngoại tệ khớp tỷ giá ghi sổ trước khi đánh giá tỷ giá.", "monthly", "workday", 3, null, 1, true, "check",
            "fx-book", "gl/period-end", [2]),
        new("Ngoại tệ, thuế", "Đánh giá lại số dư ngoại tệ", "Đánh giá lại các khoản mục tiền tệ có gốc ngoại tệ cuối năm (giữa năm theo chính sách đơn vị — đổi tần suất nếu đánh giá hằng tháng / quý).",
            "yearly", "workday", 4, null, 1, true, "job", "fx", "gl/period-end", [12]),
        new("Ngoại tệ, thuế", "Khấu trừ thuế GTGT", "Kết chuyển thuế GTGT đầu vào được khấu trừ.", "monthly", "workday", 5, null, 1, true, "job", "vat-offset", "gl/period-end", [2]),
        new("Ngoại tệ, thuế", "Lập và nộp tờ khai thuế GTGT", "Hạn gợi ý ngày 20 tháng sau (khai theo tháng). Khai theo quý: đổi tần suất thành cuối quý và hạn theo quy định hiện hành.",
            "monthly", "calendar", 0, 20, 1, true, null, null, "tax/vat-return", [14]),
        new("Tổng hợp", "Kết chuyển lãi lỗ", "Kết chuyển doanh thu, chi phí sang 911 sau khi đã làm hết bút toán cuối kỳ.", "monthly", "workday", 5, null, 1, true, "job", "closing",
            "gl/period-end", [7, 8, 9, 10, 11, 13, 14]),
        new("Tổng hợp", "Soát xét chứng từ bất thường", "Xem các dấu hiệu chứng từ bất thường trước khi khoá sổ; giải trình nếu hợp lệ.", "monthly", "workday", 5, null, 1, true, "check",
            "anomalies", "ai/anomalies", [2]),
        new("Tổng hợp", "Lập báo cáo quản trị tháng", "Lập, soát xét báo cáo kết quả kinh doanh và bảng cân đối tháng trình lãnh đạo.", "monthly", "workday", 6, null, 1, true, null, null,
            "gl/mgmt-reports", [16, 17]),
    ];
}

internal static class DynamicParametersExtensions
{
    public static DynamicParameters Also(this DynamicParameters p, Action<DynamicParameters> act)
    {
        act(p);
        return p;
    }
}
