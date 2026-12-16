using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record AgentSettingInput(bool Enabled, string Mode, int? RunAs, int IntervalMinutes, JsonElement? Config);
public sealed record AgentDecideInput(JsonElement? Input);
public sealed record AgentDismissInput(List<long>? Ids, string? Note);

/// <summary>
/// Màn Agent tự động (252). Cấu hình: quyền quản trị AI; chọn người chịu quyền khác chính mình chỉ quản trị hệ thống (tránh mượn quyền người khác).
/// Xem việc chờ và duyệt: quyền dùng trợ lý lập chứng từ + đúng quyền nghiệp vụ của agent.
/// </summary>
public static class AgentEndpoints
{
    private static bool CanUse(HttpContext ctx, AgentInfo a) => ctx.User.HasPerm(Perm.AiAdmin) || (ctx.User.HasPerm(Perm.AiAgent) && a.Perms.All(ctx.User.HasPerm));

    private static void EnsureDecide(HttpContext ctx, AgentInfo a)
    {
        if (!ctx.User.HasPerm(Perm.AiAgent) || !a.Perms.All(ctx.User.HasPerm)) throw new ErpException($"Bạn không có quyền xử lý việc của agent {a.Name}.", 403);
    }

    private sealed class SettingView
    {
        public string Agent { get; set; } = "";
        public bool Enabled { get; set; }
        public string Mode { get; set; } = "";
        public int? RunAs { get; set; }
        public string? RunAsName { get; set; }
        public int Minutes { get; set; }
        public string Config { get; set; } = "{}";
        public DateTime? NextRun { get; set; }
        public DateTime? LastRun { get; set; }
        public string? Status { get; set; }
        public string? Message { get; set; }
    }

    private sealed class ItemView
    {
        public long Id { get; set; }
        public string Agent { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Level { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Detail { get; set; }
        public decimal? Amount { get; set; }
        public string? Route { get; set; }
        public string Payload { get; set; } = "{}";
        public string Status { get; set; } = "";
        public string? Result { get; set; }
        public long? VoucherId { get; set; }
        public string? VoucherNo { get; set; }
        public string? VoucherType { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public string? DecidedBy { get; set; }
        public DateTime? DecidedAt { get; set; }
    }

    private sealed class MadeRow
    {
        public string Agent { get; set; } = "";
        public long Id { get; set; }
        public string Type { get; set; } = "";
        public string No { get; set; } = "";
        public DateTime At { get; set; }
        public bool Picked { get; set; }
        public long LogId { get; set; }
        public bool Gone { get; set; }
        public bool Posted { get; set; }
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/agents").RequireAuthorization().CompanyScope();
        var admin = g.MapGroup("").RequirePerm(Perm.AiAdmin);
        AgentMailboxEndpoints.Map(g, admin);

        g.MapGet("", async (HttpContext ctx, Db db, AgentService svc) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<SettingView>("""
                select a.agent as "Agent", a.enabled as "Enabled", a.mode as "Mode", a.run_as as "RunAs", u.full_name as "RunAsName", a.interval_minutes as "Minutes",
                       a.config::text as "Config", a.next_run_at as "NextRun", a.last_run_at as "LastRun", a.last_status as "Status", a.last_message as "Message"
                from agent_settings a left join users u on u.id = a.run_as where a.company_id = @companyId
                """, new { companyId })).ToDictionary(r => r.Agent);
            var open = (await conn.QueryAsync<(string Agent, int N)>("select agent, count(*)::int from agent_items where company_id = @companyId and status = 'open' group by 1", new { companyId }))
                .ToDictionary(x => x.Agent, x => x.N);
            return Results.Ok(new
            {
                can_config = ctx.User.HasPerm(Perm.AiAdmin), can_pick_user = ctx.User.IsAdmin(), user_id = ctx.UserId(),
                agents = AgentRules.All.Where(a => CanUse(ctx, a)).Select(a =>
                {
                    var r = rows.GetValueOrDefault(a.Code);
                    return new
                    {
                        code = a.Code, name = a.Name, description = a.Description, modes = a.Modes.Select(m => new { code = m, name = AgentRules.ModeName(m) }),
                        configured = r is not null, enabled = r?.Enabled == true, mode = r?.Mode ?? AgentRules.DefaultMode(a), run_as = r?.RunAs, run_as_name = r?.RunAsName,
                        interval_minutes = r?.Minutes ?? a.IntervalMinutes, config = JsonSerializer.Deserialize<JsonElement>(r?.Config ?? "{}"),
                        next_run_at = r?.Enabled == true ? r.NextRun : null, last_run_at = r?.LastRun, last_status = r?.Status, last_message = r?.Message,
                        running = svc.IsRunning(companyId, a.Code), open = open.GetValueOrDefault(a.Code),
                        can_decide = ctx.User.HasPerm(Perm.AiAgent) && a.Perms.All(ctx.User.HasPerm),
                    };
                }),
            });
        }).RequireAnyPerm(Perm.AiAgent, Perm.AiAdmin);

        admin.MapGet("/users", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select u.id, u.username, u.full_name from users u where u.is_active and (@all or u.id = @me)
                  and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId)) order by u.full_name
                """, new { all = ctx.User.IsAdmin(), me = ctx.UserId(), companyId = ctx.CompanyId() }));
        });

        admin.MapPut("/settings/{agent}", async (HttpContext ctx, Db db, AgentService svc, string agent, AgentSettingInput i) =>
        {
            var a = AgentRules.Get(agent);
            AgentRules.Validate(a, i.Mode, i.IntervalMinutes);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var old = await AgentService.SettingAsync(conn, companyId, agent);
            if (i.Enabled && i.RunAs is null) throw new ErpException("Chọn người chịu quyền trước khi bật agent.");
            // Dùng quyền của người khác (mới chọn hoặc đang chọn): chỉ quản trị hệ thống. Người quản trị AI thường chỉ được tắt.
            if ((i.Enabled || i.RunAs != old.RunAs) && i.RunAs is int r && r != ctx.UserId() && !ctx.User.IsAdmin())
                throw new ErpException("Agent dùng quyền của người khác — chỉ quản trị hệ thống đặt được. Bạn có thể chọn chính mình.", 403);
            if (i.Enabled && (await AgentService.OwnerAsync(conn, companyId, i.RunAs!.Value, AgentRules.PermsFor(a, i.Mode))).Problem is { } p) throw new ErpException(p + ".");
            var config = i.Config is { ValueKind: JsonValueKind.Object } c ? c.GetRawText() : old.Config;
            if (config.Length > 8000) throw new ErpException("Cấu hình quá dài.");
            svc.Agent(agent).CheckConfig(new AgentSetting { CompanyId = companyId, Agent = agent, Mode = i.Mode, Config = config });
            await conn.ExecuteAsync("""
                insert into agent_settings(company_id, agent, enabled, mode, run_as, interval_minutes, config, next_run_at, updated_by)
                values (@companyId, @agent, @Enabled, @Mode, @RunAs, @IntervalMinutes, @config::jsonb, now() + interval '1 minute', @userId)
                on conflict (company_id, agent) do update set enabled = excluded.enabled, mode = excluded.mode, run_as = excluded.run_as, interval_minutes = excluded.interval_minutes,
                    config = excluded.config, next_run_at = excluded.next_run_at, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, agent, i.Enabled, i.Mode, i.RunAs, i.IntervalMinutes, config, userId = ctx.UserId() });
            if (!i.Enabled) svc.Stop(companyId, agent);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), i.Enabled ? "enable" : "disable", "agent", agent,
                $"{a.Name}: {(i.Enabled ? "bật" : "tắt")}, {AgentRules.ModeName(i.Mode)}, mỗi {i.IntervalMinutes} phút, quyền của người dùng {i.RunAs}");
            return Results.Ok();
        });

        admin.MapPost("/settings/{agent}/run", async (HttpContext ctx, Db db, AgentService svc, string agent) =>
        {
            var a = AgentRules.Get(agent);
            await using (var conn = await db.OpenAsync())
                if ((await AgentService.SettingAsync(conn, ctx.CompanyId(), agent)).RunAs is null) throw new ErpException("Chưa cấu hình agent: chọn người chịu quyền rồi lưu.");
            svc.StartNow(ctx.CompanyId(), a.Code, ctx.UserId());
            return Results.Ok();
        });

        // Dừng một agent hoặc tất cả: huỷ lượt đang chạy và tắt lịch.
        admin.MapPost("/stop", async (HttpContext ctx, Db db, AgentService svc, string? agent) =>
        {
            var companyId = ctx.CompanyId();
            var name = agent is null ? "mọi agent" : AgentRules.Get(agent).Name;
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("""
                update agent_settings set enabled = false, updated_by = @userId, updated_at = now() where company_id = @companyId and enabled and (@agent::text is null or agent = @agent)
                """, new { companyId, agent, userId = ctx.UserId() });
            svc.Stop(companyId, agent);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "disable", "agent", agent ?? "all", $"Dừng {name}");
            return Results.Ok(new { stopped = n });
        });

        // Chứng từ agent lập trong N ngày qua: bao nhiêu giữ nguyên, phải sửa, bị xoá — căn cứ chọn mức tự động.
        g.MapGet("/quality", async (HttpContext ctx, Db db, int? days) =>
        {
            var d = days ?? 90;
            if (d is < 1 or > 730) throw new ErpException("Số ngày từ 1 đến 730.");
            var p = new { companyId = ctx.CompanyId(), d, codes = AgentRules.All.Where(a => CanUse(ctx, a)).Select(a => a.Code).ToArray() };
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<MadeRow>("""
                select a.agent as "Agent", a.voucher_id as "Id", a.voucher_type as "Type", coalesce(v.voucher_no, a.voucher_no) as "No", a.created_at as "At", a.picked as "Picked", a.log_id as "LogId",
                       v.id is null or exists(select 1 from vouchers r where r.reversal_of = a.voucher_id) as "Gone", coalesce(v.status = 'posted', false) as "Posted"
                from agent_vouchers a left join vouchers v on v.id = a.voucher_id
                where a.company_id = @companyId and a.agent = any(@codes) and a.created_at >= now() - make_interval(days => @d) order by a.created_at desc limit 2000
                """, p)).ToList();
            var from = rows.ToDictionary(r => r.Id.ToString(), r => r.LogId);
            // Chỉ lần người dùng lưu sửa chứng từ; ghi sổ, tính lại giá vốn, đối trừ không phải là sửa.
            var changes = rows.Count == 0 ? null : (await conn.QueryAsync<ChangeEntry>("""
                select id as "Id", tx_id as "TxId", table_name as "TableName", row_id as "RowId", parent_table as "ParentTable", parent_id as "ParentId", op as "Op", changes::text as "Changes"
                from change_log where id > @first and source ~ '^PUT /api/(trade-)?vouchers/[0-9]+$'
                  and ((table_name = 'vouchers' and row_id = any(@ids)) or (parent_table = 'vouchers' and parent_id = any(@ids)))
                """, new { first = rows.Min(r => r.LogId), ids = from.Keys.ToArray() })).Where(e => e.Id > from[e.ParentId ?? e.RowId]).ToLookup(e => e.ParentId ?? e.RowId);
            var made = rows.Select(r =>
            {
                var edits = AgentQuality.Edits(changes![r.Id.ToString()], TradeTypes.All.Any(t => t.Code == r.Type));
                if (r.Picked) edits.Insert(0, AgentQuality.Picked);
                return (Row: r, Edits: edits, State: AgentQuality.State(r.Gone, edits.Count > 0, r.Posted));
            }).ToList();
            return Results.Ok(new
            {
                days = d,
                agents = made.GroupBy(m => m.Row.Agent).Select(g =>
                {
                    int N(string s) => g.Count(m => m.State == s);
                    return new
                    {
                        agent = g.Key, total = g.Count(), kept = N("kept"), edited = N("edited"), deleted = N("deleted"), pending = N("pending"), kept_pct = AgentQuality.KeptPct(N("kept"), N("edited"), N("deleted")),
                        fields = g.SelectMany(m => m.Edits).GroupBy(f => f).OrderByDescending(f => f.Count()).Select(f => new { name = f.Key, count = f.Count() }),
                        docs = g.Where(m => m.State is "edited" or "deleted").Take(100).Select(m => new { voucher_id = m.Row.Gone ? (long?)null : m.Row.Id, voucher_type = m.Row.Type, voucher_no = m.Row.No,
                            created_at = m.Row.At, state = m.State, fields = m.Edits }),
                    };
                }),
            });
        }).RequireAnyPerm(Perm.AiAgent, Perm.AiAdmin);

        g.MapGet("/runs", async (HttpContext ctx, Db db, string? agent) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.agent, r.trigger, u.full_name as user_name, o.full_name as run_as_name, r.started_at, r.finished_at, r.status, r.found, r.done, r.waiting, r.errors, r.message
                from agent_runs r left join users u on u.id = r.user_id left join users o on o.id = r.run_as
                where r.company_id = @companyId and r.agent = any(@codes) and (@agent::text is null or r.agent = @agent) order by r.id desc limit 200
                """, new { companyId = ctx.CompanyId(), agent, codes = AgentRules.All.Where(a => CanUse(ctx, a)).Select(a => a.Code).ToArray() }));
        }).RequireAnyPerm(Perm.AiAgent, Perm.AiAdmin);

        // ---------------- Việc chờ người xử lý ----------------
        g.MapGet("/items", async (HttpContext ctx, Db db, string? status, string? agent) =>
        {
            await using var conn = await db.OpenAsync();
            var codes = AgentRules.All.Where(a => a.Perms.All(ctx.User.HasPerm)).Select(a => a.Code).ToArray();
            var rows = await conn.QueryAsync<ItemView>("""
                select i.id as "Id", i.agent as "Agent", i.kind as "Kind", i.level as "Level", i.title as "Title", i.detail as "Detail", i.amount as "Amount", i.route as "Route",
                       i.payload::text as "Payload", i.status as "Status", i.result as "Result", v.id as "VoucherId", v.voucher_no as "VoucherNo", v.voucher_type as "VoucherType",
                       i.created_at as "CreatedAt", i.updated_at as "UpdatedAt", u.full_name as "DecidedBy", i.decided_at as "DecidedAt"
                from agent_items i left join vouchers v on v.id = i.voucher_id left join users u on u.id = i.decided_by
                where i.company_id = @companyId and i.status = @status and i.agent = any(@codes) and (@agent::text is null or i.agent = @agent)
                order by case i.level when 'high' then 0 when 'warn' then 1 else 2 end, i.id desc limit 500
                """, new { companyId = ctx.CompanyId(), status = status is "done" or "dismissed" ? status : "open", agent, codes });
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, agent = r.Agent, kind = r.Kind, level = r.Level, title = r.Title, detail = r.Detail, amount = r.Amount, route = r.Route,
                payload = JsonSerializer.Deserialize<JsonElement>(r.Payload), status = r.Status, result = r.Result, voucher_id = r.VoucherId, voucher_no = r.VoucherNo,
                voucher_type = r.VoucherType, created_at = r.CreatedAt, updated_at = r.UpdatedAt, decided_by = r.DecidedBy, decided_at = r.DecidedAt,
            }));
        }).RequirePerm(Perm.AiAgent);

        g.MapPost("/items/{id:long}/approve", async (HttpContext ctx, Db db, AgentService svc, long id, AgentDecideInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var gate = await db.OpenAsync();
            // Khoá theo việc: hai người bấm cùng lúc chỉ một người làm được.
            var key = (int)(id % int.MaxValue);
            if (!await gate.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('agent-item'), @key)", new { key })) throw new ErpException("Người khác đang xử lý việc này.", 409);
            try
            {
                var x = await gate.QuerySingleOrDefaultAsync<ItemView>("""
                    select agent as "Agent", kind as "Kind", item_key as "Title", payload::text as "Payload" from agent_items where id = @id and company_id = @companyId and status = 'open'
                    """, new { id, companyId }) ?? throw new ErpException("Việc này đã được xử lý hoặc không còn — tải lại danh sách.", 409);
                var a = AgentRules.Get(x.Agent);
                EnsureDecide(ctx, a);
                var r = await svc.Agent(x.Agent).ApproveAsync(new(companyId, ctx.UserId(), ctx.User, id, x.Kind, x.Title, JsonSerializer.Deserialize<JsonElement>(x.Payload), i.Input, ctx.RequestAborted));
                if (!r.KeepOpen) await gate.ExecuteAsync("""
                    update agent_items set status = 'done', result = @result, voucher_id = coalesce(@VoucherId, voucher_id), decided_by = @userId, decided_at = now(), updated_at = now() where id = @id
                    """, new { id, result = AgentRules.Cut(r.Result, 1000), r.VoucherId, userId = ctx.UserId() });
                await Audit.WriteAsync(gate, null, companyId, ctx.UserId(), "approve", "agent-item", id, $"{a.Name}: {r.Result}");
                return Results.Ok(new { result = r.Result, voucher_id = r.VoucherId });
            }
            finally { await gate.ExecuteAsync("select pg_advisory_unlock(hashtext('agent-item'), @key)", new { key }); }
        }).RequirePerm(Perm.AiAgent);

        g.MapPost("/items/dismiss", async (HttpContext ctx, Db db, AgentDismissInput i) =>
        {
            var ids = (i.Ids ?? []).Distinct().ToArray();
            if (ids.Length == 0) throw new ErpException("Chưa chọn việc nào.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            foreach (var a in (await conn.QueryAsync<string>("select distinct agent from agent_items where id = any(@ids) and company_id = @companyId", new { ids, companyId })).ToList())
                EnsureDecide(ctx, AgentRules.Get(a));
            var n = await conn.ExecuteAsync("""
                update agent_items set status = 'dismissed', result = @note, decided_by = @userId, decided_at = now(), updated_at = now()
                where id = any(@ids) and company_id = @companyId and status = 'open'
                """, new { ids, companyId, userId = ctx.UserId(), note = string.IsNullOrWhiteSpace(i.Note) ? null : AgentRules.Cut(i.Note, 1000) });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "dismiss", "agent-item", ids[0], $"Bỏ qua {n} việc của agent");
            return Results.Ok(new { dismissed = n });
        }).RequirePerm(Perm.AiAgent);
    }
}
