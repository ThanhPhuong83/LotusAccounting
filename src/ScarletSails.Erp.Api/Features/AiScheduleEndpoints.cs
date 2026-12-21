using System.Security.Claims;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Lịch hỏi trợ lý AI (220): tác vụ nền "ai-schedules" (mỗi phút) chạy các lịch đến hạn — mỗi lần một hội thoại mới, bằng quyền HIỆN TẠI của người lập lịch
/// (dựng lại từ vai trò như lúc đăng nhập). Trợ lý chỉ đọc số liệu và tạo đề xuất chờ chính người đó duyệt — lịch không bao giờ tự duyệt.
/// Người lập bị khoá / mất quyền / không còn vào đơn vị / bị giới hạn phạm vi dữ liệu, hoặc quản trị tắt lịch cho đơn vị → lịch tạm dừng.
/// </summary>
public sealed class AiScheduleService(Db db, AssistantService ai, IConfiguration cfg, ILogger<AiScheduleService> log)
{
    private sealed record Row(int Id, int CompanyId, int UserId, string Name, string Prompt, string Frequency, int? Weekday, int? MonthDay, int Hour, string Notify);

    private const string Cols = """
        id as "Id", company_id as "CompanyId", user_id as "UserId", name as "Name", prompt as "Prompt", frequency as "Frequency",
        weekday::int as "Weekday", month_day::int as "MonthDay", hour::int as "Hour", notify as "Notify"
        """;

    public static DateTime NextRunUtc(AiScheduleInput i, DateTime utcNow)
        => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(AiScheduleRules.NextRun(i, TodoDigest.VnNow(utcNow)), DateTimeKind.Unspecified), TodoDigest.Vn);

    private static AiScheduleInput Input(Row r) => new(r.Name, r.Prompt, r.Frequency, r.Weekday, r.MonthDay, r.Hour);

    public sealed record RunResult(string Status, long? ConversationId, int Actions, string? Error);

    /// <summary>Nhận các lịch đến hạn (khoá dòng, dời lần sau trước khi chạy — nhiều máy chủ không chạy lặp), chạy lần lượt.</summary>
    public async Task<JobResult> RunDueAsync(CancellationToken ct)
    {
        var done = 0;
        var notes = new List<string>();
        for (var i = 0; i < 20 && !ct.IsCancellationRequested; i++)
        {
            Row? row;
            await using (var conn = await db.OpenAsync(ct))
            await using (var tx = await conn.BeginTransactionAsync(ct))
            {
                row = await conn.QuerySingleOrDefaultAsync<Row>($"""
                    select {Cols} from ai_schedules where active and next_run_at <= now() order by next_run_at limit 1 for update skip locked
                    """, transaction: tx);
                if (row is null) break;
                await conn.ExecuteAsync("update ai_schedules set next_run_at = @next where id = @Id", new { next = NextRunUtc(Input(row), DateTime.UtcNow), row.Id }, tx);
                await tx.CommitAsync(ct);
            }
            var r = await RunAsync(row, ct);
            if (r.Status == "ok") done++;
            else notes.Add($"#{row.Id}: {r.Error}");
        }
        return new(done, notes.Count > 0 ? string.Join("; ", notes.Take(3)) : null);
    }

    /// <summary>Chạy ngay (nút Chạy thử của chính người lập) — không đổi lần chạy kế tiếp.</summary>
    public async Task<RunResult> RunNowAsync(int id, int companyId, int userId, CancellationToken ct)
    {
        Row row;
        await using (var conn = await db.OpenAsync(ct))   // trả kết nối trước khi chạy lịch (RunAsync tự mở kết nối)
            row = await conn.QuerySingleOrDefaultAsync<Row>($"select {Cols} from ai_schedules where id = @id and company_id = @companyId", new { id, companyId })
                ?? throw new ErpException("Không có lịch này.", 404);
        if (row.UserId != userId) throw new ErpException("Chỉ người lập lịch chạy thử được (lịch chạy bằng quyền của người lập).", 403);
        return await RunAsync(row, ct);
    }

    /// <summary>Quyền của người lập lịch tại lúc chạy (như khi chính người đó đăng nhập). Trả (vấn đề, người dùng) — vấn đề khác null = không chạy.</summary>
    public static async Task<(string? Problem, ClaimsPrincipal? User)> OwnerAsync(NpgsqlConnection conn, int companyId, int userId)
    {
        var u = await conn.QuerySingleOrDefaultAsync<(bool Active, bool Admin, string[]? Perms)?>("""
            select u.is_active, u.is_admin, r.permissions from users u left join roles r on r.id = u.role_id where u.id = @userId
            """, new { userId });
        if (u is null) return ("Người lập lịch không còn", null);
        if (!u.Value.Active) return ("Tài khoản người lập lịch đã bị khoá", null);
        var okCompany = await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from companies c where c.id = @companyId and c.is_active
                          and (@admin or exists(select 1 from user_companies uc where uc.company_id = c.id and uc.user_id = @userId)))
            """, new { companyId, userId, admin = u.Value.Admin });
        if (!okCompany) return ("Người lập lịch không còn được vào đơn vị", null);
        if (!u.Value.Admin)
        {
            var sc = await conn.QuerySingleAsync<(int[]? W, int[]? S, int[]? J)>(
                "select user_scope_ids(@companyId, @userId, 'warehouse'), user_scope_ids(@companyId, @userId, 'stat_code'), user_scope_ids(@companyId, @userId, 'job')",
                new { companyId, userId });
            // Trợ lý không dùng được với người bị giới hạn phạm vi dữ liệu (như khi hỏi trực tiếp).
            if (new DataScope(sc.W, sc.S, sc.J).Restricted) return ("Người lập lịch bị giới hạn phạm vi dữ liệu (trợ lý AI không dùng được)", null);
        }
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim("sub", userId.ToString()), new Claim("adm", u.Value.Admin ? "1" : "0") }.Concat((u.Value.Perms ?? []).Select(p => new Claim("perm", p))), "ai-schedule"));
        if (!principal.HasPerm(Perm.AiUse)) return ("Người lập lịch không còn quyền dùng trợ lý AI", null);
        if (!(await AssistantAgent.SettingsAsync(conn, companyId)).Schedules) return ("Quản trị đã tắt lịch hỏi trợ lý cho đơn vị", null);
        return (null, principal);
    }

    /// <summary>Gửi thư kết quả cho chính người đặt lịch (thư của đơn vị). Trả mô tả kết quả để hiện ở lịch; lỗi gửi không làm hỏng lần chạy.</summary>
    private async Task<string> NotifyAsync(NpgsqlConnection conn, Row s, string answer, int actions, CancellationToken ct)
    {
        var to = await conn.ExecuteScalarAsync<string?>("select nullif(trim(email), '') from users where id = @UserId", new { s.UserId });
        if (to is null) return "Không gửi thư: tài khoản chưa có email.";
        var mail = await Mailer.LoadAsync(conn, s.CompanyId);
        try { Mailer.EnsureReady(mail); }
        catch (ErpException e) { return "Không gửi thư: " + e.Message; }
        var company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @CompanyId", new { s.CompanyId }) ?? "";
        var (subject, html) = AiScheduleRules.Mail(s.Name, company, TodoDigest.VnNow(DateTime.UtcNow), answer, actions, cfg["App:PublicBaseUrl"]?.TrimEnd('/'));
        try
        {
            await Mailer.SendAsync(conn, s.CompanyId, mail!, "ai-schedule", to, subject, html, ct);
            return "Đã gửi thư tới " + to;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Gửi thư lịch hỏi trợ lý #{Id} lỗi", s.Id);
            return "Gửi thư lỗi: " + (e is ErpException ? e.Message : "không gửi được qua máy chủ thư của đơn vị.");
        }
    }

    private async Task<RunResult> RunAsync(Row s, CancellationToken ct)
    {
        // Không giữ kết nối trong lúc hỏi trợ lý (có thể mất vài phút, trợ lý tự mở kết nối): mỗi lần đọc / ghi lịch mở kết nối riêng, ngắn.
        async Task Exec(string sql, object args)
        {
            await using var c = await db.OpenAsync(CancellationToken.None);
            await c.ExecuteAsync(sql, args);
        }
        string? problem;
        ClaimsPrincipal? user;
        await using (var c0 = await db.OpenAsync(ct))
            (problem, user) = await OwnerAsync(c0, s.CompanyId, s.UserId);
        if (problem is not null)
        {
            await Exec("""
                update ai_schedules set active = false, last_run_at = now(), last_status = 'paused', last_error = @problem where id = @Id
                """, new { problem, s.Id });
            return new("paused", null, 0, problem);
        }
        try
        {
            // Quyền công cụ như ReportGate khi người đó hỏi (báo cáo có phân quyền riêng theo đơn vị).
            var ctx = new DefaultHttpContext { User = user! };
            ctx.Items["company_id"] = s.CompanyId;
            var can = await ReportGate.CanAsync(ctx, db, AssistantTools.ToolPerms.Values);
            var r = await ai.ChatAsync(s.CompanyId, s.UserId, can, new ChatInput(null, s.Prompt), ct, null,
                title: "[Lịch] " + (s.Name.Length > 70 ? s.Name[..70] + "…" : s.Name), scheduled: true);
            await using var conn = await db.OpenAsync(CancellationToken.None);
            var actions = await conn.ExecuteScalarAsync<int>("select count(*) from ai_actions where conversation_id = @cid", new { cid = r.ConversationId });
            var mail = AiScheduleRules.ShouldNotify(s.Notify, actions) ? await NotifyAsync(conn, s, r.Answer, actions, ct) : null;
            await conn.ExecuteAsync("""
                update ai_schedules set last_run_at = now(), last_status = 'ok', last_error = null, last_conversation_id = @cid, last_actions = @actions, last_mail = @mail
                where id = @Id
                """, new { cid = r.ConversationId, actions, mail, s.Id });
            return new("ok", r.ConversationId, actions, null);
        }
        catch (ErpException e) when (e.Status == 429 && e.Message.StartsWith("Trợ lý đang", StringComparison.Ordinal))
        {
            // Người dùng đang hỏi trợ lý (mỗi người một lượt một lúc) → chạy lại sau ít phút.
            await Exec($"""
                update ai_schedules set last_status = 'busy', last_error = @msg, next_run_at = least(next_run_at, now() + interval '{AiScheduleRules.BusyRetryMinutes} minutes')
                where id = @Id
                """, new { msg = e.Message, s.Id });
            return new("busy", null, 0, e.Message);
        }
        catch (Exception e) when (e is ErpException or AiCallException)
        {
            await Exec("update ai_schedules set last_run_at = now(), last_status = 'error', last_error = @msg where id = @Id", new { msg = e.Message, s.Id });
            return new("error", null, 0, e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Lịch hỏi trợ lý #{Id} lỗi", s.Id);
            await Exec("update ai_schedules set last_run_at = now(), last_status = 'error', last_error = 'Lỗi máy chủ khi chạy lịch.' where id = @Id", new { s.Id });
            return new("error", null, 0, "Lỗi máy chủ khi chạy lịch.");
        }
    }
}

public static class AiScheduleEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/assistant/schedules").RequireAuthorization().CompanyScope().RequirePerm(Perm.AiUse);

        // Lịch của tôi (quản trị: ?all=true — mọi lịch của đơn vị).
        g.MapGet("", async (HttpContext ctx, Db db, bool? all) =>
        {
            await using var conn = await db.OpenAsync();
            var everyone = all == true && ctx.User.IsAdmin();
            var rows = await conn.QueryAsync("""
                select s.id, s.user_id, coalesce(nullif(u.full_name, ''), u.username) as owner, s.name, s.prompt, s.frequency, s.weekday::int as weekday,
                       s.month_day::int as month_day, s.hour::int as hour, s.active, s.next_run_at, s.last_run_at, s.last_status, s.last_error,
                       s.last_conversation_id, s.last_actions, s.created_at, s.notify, s.last_mail
                from ai_schedules s join users u on u.id = s.user_id
                where s.company_id = @companyId and (@everyone or s.user_id = @userId) order by s.name, s.id
                """, new { companyId = ctx.CompanyId(), userId = ctx.UserId(), everyone });
            var allowed = (await AssistantAgent.SettingsAsync(conn, ctx.CompanyId())).Schedules;
            return Results.Ok(new
            {
                allowed, max_per_user = AiScheduleRules.MaxPerUser, max_prompt = AiScheduleRules.MaxPrompt,
                notify_options = AiScheduleRules.NotifyLabels.Select(x => new { code = x.Key, label = x.Value }),
                rows = rows.Select(r => new
                {
                    id = (int)r.id, user_id = (int)r.user_id, owner = (string)r.owner, name = (string)r.name, prompt = (string)r.prompt, frequency = (string)r.frequency,
                    weekday = (int?)r.weekday, month_day = (int?)r.month_day, hour = (int)r.hour, active = (bool)r.active,
                    schedule = AiScheduleRules.Describe((string)r.frequency, (int?)r.weekday, (int?)r.month_day, (int)r.hour),
                    next_run_at = (DateTime?)r.next_run_at, last_run_at = (DateTime?)r.last_run_at, last_status = (string?)r.last_status,
                    last_status_label = r.last_status is string ls ? AiScheduleRules.StatusLabels[ls] : null, last_error = (string?)r.last_error,
                    last_conversation_id = (long?)r.last_conversation_id, last_actions = (int?)r.last_actions, mine = (int)r.user_id == ctx.UserId(),
                    notify = (string)r.notify, notify_label = AiScheduleRules.NotifyLabels[(string)r.notify], last_mail = (string?)r.last_mail,
                }),
            });
        });

        g.MapPost("", async (HttpContext ctx, Db db, AiScheduleInput input) =>
        {
            var i = AiScheduleRules.Validate(input);
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            if (!(await AssistantAgent.SettingsAsync(conn, companyId)).Schedules)
                throw new ErpException("Quản trị chưa bật lịch hỏi trợ lý cho đơn vị (Quản trị AI › Trợ lý lập chứng từ).", 403);
            if (await conn.ExecuteScalarAsync<int>("select count(*) from ai_schedules where company_id = @companyId and user_id = @userId", new { companyId, userId })
                >= AiScheduleRules.MaxPerUser)
                throw new ErpException($"Mỗi người tối đa {AiScheduleRules.MaxPerUser} lịch ở một đơn vị — xoá bớt lịch không dùng.");
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into ai_schedules(company_id, user_id, name, prompt, frequency, weekday, month_day, hour, active, next_run_at, notify)
                values (@companyId, @userId, @Name, @Prompt, @Frequency, @Weekday, @MonthDay, @Hour, @Active, @next, @Notify) returning id
                """, new { companyId, userId, i.Name, i.Prompt, i.Frequency, i.Weekday, i.MonthDay, i.Hour, i.Active, next = AiScheduleService.NextRunUtc(i, DateTime.UtcNow), i.Notify });
            await Audit.WriteAsync(conn, null, companyId, userId, "create", "ai_schedule", id, $"{i.Name} — {AiScheduleRules.Describe(i.Frequency!, i.Weekday, i.MonthDay, i.Hour)}");
            return Results.Ok(new { id });
        });

        // Sửa: chính người lập (quản trị chỉ tạm dừng / xoá được lịch của người khác — không đổi câu hỏi chạy bằng quyền người khác).
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, AiScheduleInput input) =>
        {
            var i = AiScheduleRules.Validate(input);
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            var cur = await conn.QuerySingleOrDefaultAsync<(int UserId, string Name, string Prompt, string Frequency, int? Weekday, int? MonthDay, int Hour, string Notify)?>("""
                select user_id, name, prompt, frequency, weekday::int, month_day::int, hour::int, notify from ai_schedules where id = @id and company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không có lịch này.", 404);
            if (cur.UserId != userId)
            {
                if (!ctx.User.IsAdmin()) throw new ErpException("Chỉ người lập sửa được lịch.", 403);
                if (i.Name != cur.Name || i.Prompt != cur.Prompt || i.Frequency != cur.Frequency || i.Weekday != cur.Weekday || i.MonthDay != cur.MonthDay || i.Hour != cur.Hour
                    || i.Notify != cur.Notify)
                    throw new ErpException("Quản trị chỉ tạm dừng / bật lại hoặc xoá lịch của người khác — lịch chạy bằng quyền người lập.", 403);
            }
            if (i.Active && !(await AssistantAgent.SettingsAsync(conn, companyId)).Schedules)
                throw new ErpException("Quản trị chưa bật lịch hỏi trợ lý cho đơn vị.", 403);
            await conn.ExecuteAsync("""
                update ai_schedules set name = @Name, prompt = @Prompt, frequency = @Frequency, weekday = @Weekday, month_day = @MonthDay, hour = @Hour, active = @Active,
                    notify = @Notify,
                    next_run_at = @next, updated_at = now(), last_status = case when @Active and last_status = 'paused' then null else last_status end
                where id = @id
                """, new { id, i.Name, i.Prompt, i.Frequency, i.Weekday, i.MonthDay, i.Hour, i.Active, i.Notify, next = AiScheduleService.NextRunUtc(i, DateTime.UtcNow) });
            await Audit.WriteAsync(conn, null, companyId, userId, "update", "ai_schedule", id,
                $"{i.Name} — {AiScheduleRules.Describe(i.Frequency!, i.Weekday, i.MonthDay, i.Hour)}{(i.Active ? "" : " (tạm dừng)")}");
            return Results.Ok();
        });

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var cur = await conn.QuerySingleOrDefaultAsync<(int UserId, string Name)?>("select user_id, name from ai_schedules where id = @id and company_id = @companyId",
                new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không có lịch này.", 404);
            if (cur.UserId != ctx.UserId() && !ctx.User.IsAdmin()) throw new ErpException("Chỉ người lập xoá được lịch.", 403);
            await conn.ExecuteAsync("delete from ai_schedules where id = @id", new { id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "ai_schedule", id, cur.Name);
            return Results.Ok();
        });

        g.MapPost("/{id:int}/run", async (HttpContext ctx, AiScheduleService svc, int id) =>
        {
            var r = await svc.RunNowAsync(id, ctx.CompanyId(), ctx.UserId(), ctx.RequestAborted);
            return Results.Ok(new { status = r.Status, conversation_id = r.ConversationId, actions = r.Actions, error = r.Error });
        });
    }
}
