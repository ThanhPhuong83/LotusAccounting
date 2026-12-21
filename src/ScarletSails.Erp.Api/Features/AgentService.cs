using System.Collections.Concurrent;
using System.Data;
using System.Security.Claims;
using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed class AgentSetting
{
    public int CompanyId { get; set; }
    public string Agent { get; set; } = "";
    public bool Enabled { get; set; }
    public string Mode { get; set; } = AgentRules.Draft;
    public int? RunAs { get; set; }
    public int IntervalMinutes { get; set; }
    public string Config { get; set; } = "{}";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    public T ConfigAs<T>() where T : new() => JsonSerializer.Deserialize<T>(Config, Json) ?? new T();
}

/// <param name="RunAs">Người mà agent làm việc thay: chứng từ, nhật ký ghi tên người này.</param>
public sealed record AgentContext(int CompanyId, int RunAs, ClaimsPrincipal User, AgentSetting Setting, long RunId, CancellationToken Ct);

/// <param name="Found">Số việc agent xem. <paramref name="Done"/>: tự làm xong. <paramref name="Waiting"/>: để lại cho người.</param>
public sealed record AgentOutcome(int Found, int Done, int Waiting, int Errors, string? Message);

public interface IAgent
{
    string Code { get; }
    Task<AgentOutcome> RunAsync(AgentContext c);
    /// <summary>Kiểm cấu hình riêng của agent trước khi lưu; sai thì ném ErpException.</summary>
    void CheckConfig(AgentSetting s) { }
    /// <summary>Người dùng nhận đề xuất của agent. Trả lời kết quả để lưu cùng việc.</summary>
    Task<AgentDecision> ApproveAsync(AgentDecisionContext c) => throw new ErpException("Việc này không có thao tác duyệt — mở màn liên quan để xử lý.");
}

/// <param name="Input">Phần người dùng sửa trước khi duyệt (tuỳ loại việc).</param>
public sealed record AgentDecisionContext(int CompanyId, int UserId, ClaimsPrincipal User, long ItemId, string Kind, string Key, JsonElement Payload, JsonElement? Input, CancellationToken Ct);
public sealed record AgentDecision(string Result, long? VoucherId = null)
{
    /// <summary>Mới làm một phần: việc vẫn chờ, agent đã tự cập nhật nội dung.</summary>
    public bool KeepOpen { get; init; }
}

public sealed record AgentItem(string Kind, string Key, string Level, string Title, string? Detail = null, decimal? Amount = null, string? Route = null, object? Payload = null, long? VoucherId = null);

/// <summary>Chứng từ, hoá đơn kèm theo một việc của agent.</summary>
public sealed record AgentDoc(long? VoucherId, string? Type, string? No, DateTime? Date, string? Text, decimal? Amount);

/// <summary>Ghi nhận chứng từ agent vừa lập (261) — gọi sau khi lưu xong, trước khi người dùng kịp sửa.</summary>
public static class AgentVouchers
{
    public static Task RecordAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string agent, long voucherId, bool picked = false)
        => conn.ExecuteAsync("""
            insert into agent_vouchers(voucher_id, company_id, agent, voucher_type, voucher_no, picked, log_id)
            select id, @companyId, @agent, voucher_type, voucher_no, @picked, (select coalesce(max(id), 0) from change_log) from vouchers where id = @voucherId and company_id = @companyId
            on conflict (voucher_id) do nothing
            """, new { companyId, agent, voucherId, picked }, tx);
}

/// <summary>Việc agent để lại cho người: ghi / cập nhật theo khoá, không làm sống lại việc đã bỏ qua hoặc đã xong.</summary>
public static class AgentItems
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <returns>true = việc đang chờ người xử lý (mới hoặc cập nhật); false = người dùng đã bỏ qua / đã xong.</returns>
    public static async Task<bool> PutAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string agent, long? runId, AgentItem i)
        => await conn.ExecuteScalarAsync<long?>("""
            insert into agent_items(company_id, agent, run_id, kind, item_key, level, title, detail, amount, route, payload, voucher_id)
            values (@companyId, @agent, @runId, @Kind, @key, @Level, @title, @detail, @Amount, @Route, @payload::jsonb, @VoucherId)
            on conflict (company_id, agent, item_key) do update set run_id = excluded.run_id, kind = excluded.kind, level = excluded.level, title = excluded.title,
                detail = excluded.detail, amount = excluded.amount, route = excluded.route, payload = excluded.payload, voucher_id = excluded.voucher_id, updated_at = now()
            where agent_items.status = 'open'
            returning id
            """, new
        {
            companyId, agent, runId, i.Kind, key = i.Key, i.Level, i.VoucherId, title = AgentRules.Cut(i.Title, 500), detail = i.Detail is null ? null : AgentRules.Cut(i.Detail, 4000), i.Amount, i.Route,
            payload = JsonSerializer.Serialize(i.Payload ?? new { }, Json),
        }, tx) is not null;

    /// <summary>
    /// Agent soát toàn bộ mỗi lượt: ghi các việc đang có, đóng việc không còn (trong nhóm khoá bắt đầu bằng <paramref name="prefix"/>). Việc đã xong mà lại có thì mở lại;
    /// việc người dùng bỏ qua chỉ mở lại khi mức độ (Count) tăng.
    /// </summary>
    public static async Task SyncAsync(IDbConnection conn, int companyId, string agent, long runId, string prefix, IReadOnlyList<(AgentItem Item, decimal Count)> items, string doneText)
    {
        foreach (var (i, n) in items)
        {
            await conn.ExecuteAsync("""
                update agent_items set status = 'open', decided_at = null, decided_by = null, result = null where company_id = @companyId and agent = @agent and item_key = @Key
                  and (status = 'done' or (status = 'dismissed' and weight < @n))
                """, new { companyId, agent, i.Key, n });
            await PutAsync(conn, null, companyId, agent, runId, i);
            await conn.ExecuteAsync("update agent_items set weight = @n where company_id = @companyId and agent = @agent and item_key = @Key and status = 'open'", new { companyId, agent, i.Key, n });
        }
        var live = items.Select(x => x.Item.Key).ToHashSet();
        var gone = (await conn.QueryAsync<string>("select item_key from agent_items where company_id = @companyId and agent = @agent and status = 'open' and starts_with(item_key, @prefix)", new { companyId, agent, prefix }))
            .Where(k => !live.Contains(k)).ToArray();
        if (gone.Length > 0) await CloseAsync(conn, null, companyId, agent, gone, doneText);
    }

    /// <summary>Việc đã tự hết (người dùng xử lý ở màn khác): đóng lại.</summary>
    public static Task<int> CloseAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string agent, string[] keys, string result)
        => conn.ExecuteAsync("""
            update agent_items set status = 'done', result = @result, decided_at = now(), updated_at = now()
            where company_id = @companyId and agent = @agent and status = 'open' and item_key = any(@keys)
            """, new { companyId, agent, keys, result }, tx);
}

/// <summary>
/// Chạy agent (252): tác vụ nền "agents" mỗi phút nhận agent đến hạn của từng đơn vị; mỗi lượt chạy bằng quyền HIỆN TẠI của người chịu quyền. Người đó bị khoá, mất quyền,
/// không còn vào đơn vị hay bị giới hạn phạm vi dữ liệu thì agent tự tắt và ghi lý do. Nút dừng huỷ lượt đang chạy trên máy chủ này.
/// </summary>
public sealed class AgentService(Db db, IEnumerable<IAgent> agents, IHostApplicationLifetime life, ILogger<AgentService> log)
{
    private readonly Dictionary<string, IAgent> _agents = agents.ToDictionary(a => a.Code);
    private readonly ConcurrentDictionary<(int Company, string Agent), CancellationTokenSource> _running = new();

    internal const string SettingCols = """
        company_id as "CompanyId", agent as "Agent", enabled as "Enabled", mode as "Mode", run_as as "RunAs", interval_minutes as "IntervalMinutes", config::text as "Config"
        """;

    public IAgent Agent(string code) => _agents.GetValueOrDefault(code) ?? throw new ErpException("Không có agent này.", 404);
    public bool IsRunning(int companyId, string agent) => _running.ContainsKey((companyId, agent));

    public static async Task<AgentSetting> SettingAsync(IDbConnection conn, int companyId, string agent)
        => await conn.QuerySingleOrDefaultAsync<AgentSetting>($"select {SettingCols} from agent_settings where company_id = @companyId and agent = @agent", new { companyId, agent })
           ?? new AgentSetting { CompanyId = companyId, Agent = agent, IntervalMinutes = AgentRules.Get(agent).IntervalMinutes, Mode = AgentRules.DefaultMode(AgentRules.Get(agent)) };

    public async Task<JobResult> RunDueAsync(CancellationToken ct)
    {
        int done = 0, errors = 0;
        string? first = null;
        for (var i = 0; i < 50 && !ct.IsCancellationRequested; i++)
        {
            AgentSetting? s;
            await using (var conn = await db.OpenAsync(ct))
            {
                // Dời lần sau trước khi chạy: nhiều máy chủ không chạy lặp một agent.
                s = await conn.QuerySingleOrDefaultAsync<AgentSetting>($"""
                    update agent_settings set next_run_at = now() + interval_minutes * interval '1 minute'
                    where (company_id, agent) = (select a.company_id, a.agent from agent_settings a join companies c on c.id = a.company_id and c.is_active
                                                 where a.enabled and a.next_run_at <= now() order by a.next_run_at limit 1 for update of a skip locked)
                    returning {SettingCols}
                    """);
            }
            if (s is null) break;
            if (!_agents.ContainsKey(s.Agent)) continue;
            var r = await RunAsync(s, "schedule", null, ct);
            if (r.Errors > 0) { errors++; first ??= $"{AgentRules.Get(s.Agent).Name} (đơn vị {s.CompanyId}): {r.Message}"; }
            else done += r.Done;
        }
        return new(done, null, errors, first);
    }

    /// <summary>Chạy tay ở nền, không giữ yêu cầu HTTP.</summary>
    public void StartNow(int companyId, string agent, int userId)
    {
        if (IsRunning(companyId, agent)) throw new ErpException("Agent đang chạy — đợi xong rồi chạy lại.", 409);
        using (ExecutionContext.SuppressFlow())
            _ = Task.Run(async () =>
            {
                try { await RunNowAsync(companyId, agent, userId, life.ApplicationStopping); }
                catch (Exception e) when (e is ErpException or OperationCanceledException) { log.LogWarning("Chạy tay agent {Agent}: {Message}", agent, e.Message); }
                catch (Exception e) { log.LogError(e, "Chạy tay agent {Agent}: lỗi.", agent); }
            });
    }

    public async Task<AgentOutcome> RunNowAsync(int companyId, string agent, int userId, CancellationToken ct)
    {
        AgentSetting s;
        await using (var conn = await db.OpenAsync(ct)) s = await SettingAsync(conn, companyId, agent);
        if (s.RunAs is null) throw new ErpException("Chưa cấu hình agent: chọn người chịu quyền rồi lưu.");
        if (IsRunning(companyId, agent)) throw new ErpException("Agent đang chạy — đợi xong rồi chạy lại.", 409);
        return await RunAsync(s, "manual", userId, ct);
    }

    /// <summary>Huỷ lượt đang chạy trên máy chủ này.</summary>
    public void Stop(int companyId, string? agent)
    {
        foreach (var (k, v) in _running)
            if (k.Company == companyId && (agent is null || k.Agent == agent))
                try { v.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Quyền của người chịu quyền tại lúc chạy. Problem khác null = agent không được chạy.</summary>
    public static async Task<(string? Problem, ClaimsPrincipal? User)> OwnerAsync(IDbConnection conn, int companyId, int userId, string[] perms)
    {
        var u = await conn.QuerySingleOrDefaultAsync<(bool Active, bool Admin, string[]? Perms)?>(
            "select u.is_active, u.is_admin, r.permissions from users u left join roles r on r.id = u.role_id where u.id = @userId", new { userId });
        if (u is null) return ("Người chịu quyền không còn", null);
        if (!u.Value.Active) return ("Tài khoản người chịu quyền đã bị khoá", null);
        if (!await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from companies c where c.id = @companyId and c.is_active
                              and (@admin or exists(select 1 from user_companies uc where uc.company_id = c.id and uc.user_id = @userId)))
                """, new { companyId, userId, admin = u.Value.Admin })) return ("Người chịu quyền không được vào đơn vị", null);
        if (!u.Value.Admin)
        {
            var sc = await conn.QuerySingleAsync<(int[]? W, int[]? S, int[]? J)>(
                "select user_scope_ids(@companyId, @userId, 'warehouse'), user_scope_ids(@companyId, @userId, 'stat_code'), user_scope_ids(@companyId, @userId, 'job')", new { companyId, userId });
            if (new DataScope(sc.W, sc.S, sc.J).Restricted) return ("Người chịu quyền bị giới hạn phạm vi dữ liệu", null);
        }
        var p = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", userId.ToString()), new Claim("adm", u.Value.Admin ? "1" : "0") }
            .Concat((u.Value.Perms ?? []).Select(x => new Claim("perm", x))), "agent"));
        return perms.FirstOrDefault(x => !p.HasPerm(x)) is { } miss ? ($"Người chịu quyền thiếu quyền {AgentRules.PermName(miss)}", null) : (null, p);
    }

    private async Task<AgentOutcome> RunAsync(AgentSetting s, string trigger, int? userId, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (!_running.TryAdd((s.CompanyId, s.Agent), cts)) return new(0, 0, 0, 0, "Agent đang chạy.");
        try
        {
            var info = AgentRules.Get(s.Agent);
            string? problem;
            ClaimsPrincipal? user;
            long runId;
            // Trả kết nối trước khi agent chạy (agent tự mở kết nối, có thể chạy lâu) — không giữ hai kết nối cùng lúc.
            await using (var conn = await db.OpenAsync(ct))
            {
                (problem, user) = s.RunAs is int r ? await OwnerAsync(conn, s.CompanyId, r, AgentRules.PermsFor(info, s.Mode)) : ("Chưa chọn người chịu quyền", null);
                runId = await conn.ExecuteScalarAsync<long>(
                    "insert into agent_runs(company_id, agent, trigger, user_id, run_as) values (@CompanyId, @Agent, @trigger, @userId, @RunAs) returning id",
                    new { s.CompanyId, s.Agent, trigger, userId, s.RunAs });
                if (problem is not null)
                    await conn.ExecuteAsync("update agent_settings set enabled = false where company_id = @CompanyId and agent = @Agent", new { s.CompanyId, s.Agent });
            }
            AgentOutcome o;
            string status;
            if (problem is not null)
                (o, status) = (new(0, 0, 0, 1, problem + " — agent đã tự tắt."), "stopped");
            else
                try
                {
                    o = await _agents[s.Agent].RunAsync(new(s.CompanyId, s.RunAs!.Value, user!, s, runId, cts.Token));
                    status = o.Errors > 0 && o.Done + o.Waiting == 0 && o.Found == 0 ? "error" : "ok";
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested) { (o, status) = (new(0, 0, 0, 0, "Đã dừng giữa chừng."), "stopped"); }
                catch (ErpException e) { (o, status) = (new(0, 0, 0, 1, e.Message), "error"); }
                catch (Exception e)
                {
                    log.LogError(e, "Agent {Agent} của đơn vị {Company}: lỗi.", s.Agent, s.CompanyId);
                    (o, status) = (new(0, 0, 0, 1, "Lỗi không mong đợi — xem Nhật ký lỗi hệ thống."), "error");
                }
            await using var end = await db.OpenAsync(CancellationToken.None);
            var message = o.Message is null ? null : AgentRules.Cut(o.Message, 2000);
            await end.ExecuteAsync("""
                update agent_runs set finished_at = now(), status = @status, found = @Found, done = @Done, waiting = @Waiting, errors = @Errors, message = @message where id = @runId;
                update agent_settings set last_run_at = now(), last_status = @status, last_message = @message where company_id = @CompanyId and agent = @Agent;
                delete from agent_runs where company_id = @CompanyId and agent = @Agent and started_at < now() - interval '180 days';
                """, new { runId, status, o.Found, o.Done, o.Waiting, o.Errors, message, s.CompanyId, s.Agent });
            return o;
        }
        finally { _running.TryRemove((s.CompanyId, s.Agent), out _); }
    }

    public static async Task RecoverAsync(Db db)
    {
        await using var conn = await db.OpenAsync();
        await conn.ExecuteAsync("update agent_runs set status = 'stopped', finished_at = now(), message = 'Dừng giữa chừng do máy chủ khởi động lại.' where status = 'running'");
    }
}
