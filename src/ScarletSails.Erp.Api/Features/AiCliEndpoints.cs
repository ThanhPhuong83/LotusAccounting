using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record AiCliUserInput(bool Enabled, string? Engine, string? Model);
public sealed record AiCliPairInput(string? Label);
public sealed record AiCliPolicyInput(bool Allowed);
public sealed record AiCliPollInput(string? Machine, string? Version, string? Engines);
public sealed record AiCliResultInput(int ExitCode, string? Stdout, string? Stderr);

/// <summary>
/// Chuyển một lượt gọi mô hình sang máy của người dùng (248): xếp việc vào hàng đợi của đúng người đó, đợi máy đã ghép chạy lệnh claude / codex và trả kết quả.
/// Việc bị xoá ngay khi đọc xong, kể cả khi lỗi hay người dùng dừng.
/// </summary>
public sealed class AiCliRelay(Db db)
{
    public static readonly TimeSpan JobTimeout = TimeSpan.FromSeconds(180);
    private static readonly TimeSpan PickupTimeout = TimeSpan.FromSeconds(25);

    private sealed class JobState
    {
        public string Status { get; set; } = "";
        public int? ExitCode { get; set; }
        public string? Stdout { get; set; }
        public string? Stderr { get; set; }
    }

    /// <summary>Người dùng đang bật AI trên máy mình, đơn vị cho phép và có máy đang chạy đúng loại → cấu hình dùng máy đó; không thì null.</summary>
    public static async Task<AiProviderConfig?> ResolveAsync(IDbConnection conn, int companyId, int userId)
    {
        var u = await conn.QuerySingleOrDefaultAsync<(string Engine, string Model)?>("""
            select u.engine, u.model from ai_cli_users u join ai_cli_policies p on p.company_id = @companyId and p.allowed where u.user_id = @userId and u.enabled
            """, new { companyId, userId });
        if (u is not { } s) return null;
        var online = await conn.QueryAsync<string?>("select engines from ai_cli_runners where user_id = @userId and revoked_at is null and last_seen > now() - @window",
            new { userId, window = AiCli.Online });
        return online.Any(e => AiCli.ParseEngines(e).Any(x => x.Engine == s.Engine))
            ? new AiProviderConfig(AiRules.KindCli, AiCli.Label(s.Engine, s.Model), null, null, AiCli.Effort(s.Engine), 16000, "user", UserId: userId, CompanyId: companyId, CliEngine: s.Engine, CliModel: s.Model)
            : null;
    }

    /// <summary>Câu báo khi không có nhà cung cấp nào dùng được mà người dùng đang bật AI trên máy (máy chưa chạy).</summary>
    public static async Task<string?> OfflineNoteAsync(IDbConnection conn, int companyId, int userId)
        => await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from ai_cli_users u join ai_cli_policies p on p.company_id = @companyId and p.allowed where u.user_id = @userId and u.enabled)
            """, new { companyId, userId })
            ? "AI trên máy của bạn chưa chạy — mở lại chương trình trên máy (Trợ lý AI › AI trên máy của tôi) rồi thử lại." : null;

    public async Task<AiTurn> CallAsync(AiProviderConfig c, string system, IReadOnlyList<AiMessage> messages, IReadOnlyList<AiToolSpec>? tools, CancellationToken ct, AiStreamObserver? stream)
    {
        var msgs = messages.Select(m => (m.Role, m.Content)).ToList();
        var specs = (tools ?? []).Select(t => (t.Name, t.Description, t.Properties, t.Required)).ToList();
        var sys = AiCli.System(system, specs);
        var images = AiCli.Images(msgs);
        long inTok = 0, outTok = 0;
        for (var attempt = 0; ; attempt++)
        {
            var o = await RunAsync(c, sys, AiCli.Prompt(msgs, specs.Count > 0, attempt > 0), images, ct);
            inTok += o.InputWeighted;
            outTok += o.Out;
            var answer = o.Text.Trim();
            if (specs.Count > 0)
            {
                var r = AiCli.ParseReply(o.Text);
                if (r.Tool is { } tool)
                {
                    // Gọi lại đúng công cụ + tham số đã có kết quả: hỏi lại một lần, buộc trả lời bằng thông tin đang có.
                    if (attempt == 0 && AiCli.AlreadyCalled(msgs, tool, r.Input)) continue;
                    if (attempt == 0)
                        return new AiTurn([JsonSerializer.SerializeToElement(new { type = "tool_use", id = "cli_" + Guid.NewGuid().ToString("N")[..16], name = tool, input = r.Input })], "tool_use", inTok, outTok);
                    answer = "Trợ lý chưa đưa ra được câu trả lời sau khi tra cứu — hãy hỏi lại cụ thể hơn.";
                }
                else answer = r.Answer ?? "";
            }
            if (stream is not null && answer != "") await stream.Text(answer);
            return new AiTurn([JsonSerializer.SerializeToElement(new { type = "text", text = answer })], "end_turn", inTok, outTok);
        }
    }

    private async Task<AiCli.Output> RunAsync(AiProviderConfig c, string system, string prompt, List<byte[]> images, CancellationToken ct)
    {
        var (engine, name) = (c.CliEngine!, AiCli.EngineName(c.CliEngine!));
        var id = Guid.NewGuid();
        await using (var conn = await db.OpenAsync(ct))
            await conn.ExecuteAsync("""
                delete from ai_cli_jobs where created_at < now() - interval '15 minutes';
                insert into ai_cli_jobs(id, user_id, company_id, engine, model, effort, system, prompt, images)
                values (@id, @UserId, @CompanyId, @engine, @model, @effort, @system, @prompt, @images);
                """, new { id, c.UserId, c.CompanyId, engine, model = c.CliModel ?? "", effort = c.Effort ?? "", system = system.Replace("\0", ""), prompt = prompt.Replace("\0", ""), images = images.ToArray() });
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                await Task.Delay(400, ct);
                await using var conn = await db.OpenAsync(ct);
                var j = await conn.QuerySingleOrDefaultAsync<JobState>(
                    "select status as \"Status\", exit_code as \"ExitCode\", stdout as \"Stdout\", stderr as \"Stderr\" from ai_cli_jobs where id = @id", new { id })
                    ?? throw new AiCallException("Máy của bạn đã bị thu hồi khi đang chạy — ghép máy lại.", 503);
                if (j.Status is "done" or "failed")
                {
                    var o = AiCli.Parse(engine, j.Stdout, j.Stderr, j.ExitCode ?? -1);
                    return o.Error is null ? o : throw new AiCallException(o.Error, 502);
                }
                if (j.Status == "queued" && sw.Elapsed > PickupTimeout)
                    throw new AiCallException($"Máy của bạn chưa nhận việc — mở lại chương trình trên máy (đã cài và đăng nhập {name}) rồi thử lại.", 503);
                if (sw.Elapsed > JobTimeout) throw new AiCallException($"{name} trên máy của bạn chạy quá {JobTimeout.TotalSeconds:0} giây — thử lại hoặc hỏi ngắn hơn.", 504);
            }
        }
        finally
        {
            await using var conn = await db.OpenAsync(CancellationToken.None);
            await conn.ExecuteAsync("delete from ai_cli_jobs where id = @id", new { id });
        }
    }
}

/// <summary>Cài đặt "AI trên máy của tôi" của từng người, chính sách theo đơn vị, và đầu gọi về của chương trình trên máy (xác thực bằng mã kết nối, không dùng phiên đăng nhập).</summary>
public static class AiCliEndpoints
{
    private const int MaxRunners = 5;
    private const string TokenHeader = "X-Runner-Token";
    /// <summary>Máy hỏi việc: giữ yêu cầu tới khi có việc hoặc hết khoảng này.</summary>
    private static readonly TimeSpan HoldPoll = TimeSpan.FromSeconds(20);

    private sealed class RunnerRow
    {
        public Guid Id { get; set; }
        public int UserId { get; set; }
        public string? Engines { get; set; }
    }

    private static async Task<RunnerRow> AuthAsync(HttpContext ctx, IDbConnection conn)
    {
        var token = ctx.Request.Headers[TokenHeader].FirstOrDefault();
        return (string.IsNullOrWhiteSpace(token) || token.Length > 200 ? null : await conn.QuerySingleOrDefaultAsync<RunnerRow>("""
                select r.id as "Id", r.user_id as "UserId", r.engines as "Engines" from ai_cli_runners r join users u on u.id = r.user_id and u.is_active
                where r.token_hash = @hash and r.revoked_at is null
                """, new { hash = AiCli.Hash(token.Trim()) }))
            ?? throw new ErpException("Mã kết nối không đúng hoặc đã bị thu hồi — tạo mã mới ở Trợ lý AI › AI trên máy của tôi.", 401);
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
    /// <summary>Chữ máy tự khai: bỏ ký tự điều khiển, \0.</summary>
    private static string? Clean(string? s, int max) => s is null ? null : Cut(new string(s.Where(ch => !char.IsControl(ch)).ToArray()).Trim(), max);

    public static void Map(RouteGroupBuilder api)
    {
        // ---- Người dùng
        var g = api.MapGroup("/ai-cli").RequireAuthorization().CompanyScope().RequireAnyPerm(Perm.AiUse, Perm.AiInsights);

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var p = new { companyId = ctx.CompanyId(), userId = ctx.UserId(), window = AiCli.Online };
            var u = await conn.QuerySingleOrDefaultAsync<(bool Enabled, string Engine, string Model)?>("select enabled, engine, model from ai_cli_users where user_id = @userId", p);
            var runners = (await conn.QueryAsync("""
                select id, label, machine, version, engines, created_at, last_seen, coalesce(last_seen > now() - @window, false) as online
                from ai_cli_runners where user_id = @userId and revoked_at is null order by created_at
                """, p)).Select(r => new
            {
                id = (Guid)r.id, label = (string)r.label, machine = (string?)r.machine, version = (string?)r.version, created_at = (DateTime)r.created_at, last_seen = (DateTime?)r.last_seen,
                online = (bool)r.online, outdated = r.version is string v && v != AiCli.RunnerVersion, engines = AiCli.ParseEngines((string?)r.engines).Select(e => new { engine = e.Engine, version = e.Version }),
            }).ToList();
            return Results.Ok(new
            {
                allowed = await conn.ExecuteScalarAsync<bool>("select coalesce((select allowed from ai_cli_policies where company_id = @companyId), false)", p),
                enabled = u?.Enabled ?? false, engine = u?.Engine ?? AiCli.Claude, model = u?.Model ?? AiCli.ClaudeModels[0], runners,
                engines = AiCli.Engines.Select(e => new { code = e, name = AiCli.EngineName(e), models = e == AiCli.Claude ? AiCli.ClaudeModels : [] }),
                active = await AiCliRelay.ResolveAsync(conn, p.companyId, p.userId) is not null,
            });
        });

        g.MapPut("", async (HttpContext ctx, Db db, AiCliUserInput i) =>
        {
            var engine = i.Engine ?? AiCli.Claude;
            if (!AiCli.Engines.Contains(engine)) throw new ErpException("Loại AI không hợp lệ.");
            var model = AiCli.Model(engine, i.Model);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into ai_cli_users(user_id, enabled, engine, model) values (@userId, @Enabled, @engine, @model)
                on conflict (user_id) do update set enabled = excluded.enabled, engine = excluded.engine, model = excluded.model, updated_at = now()
                """, new { userId = ctx.UserId(), i.Enabled, engine, model });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "ai_cli", null, $"{(i.Enabled ? "bật" : "tắt")} AI trên máy của tôi — {AiCli.Label(engine, model)}");
            return Results.Ok();
        });

        // Mã kết nối chỉ trả một lần; máy chủ giữ bản băm.
        g.MapPost("/pair", async (HttpContext ctx, Db db, AiCliPairInput i) =>
        {
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select coalesce((select allowed from ai_cli_policies where company_id = @companyId), false)", new { companyId = ctx.CompanyId() }))
                throw new ErpException("Đơn vị chưa cho phép dùng AI trên máy cá nhân (Trợ lý AI › Quản trị AI).", 403);
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from ai_cli_runners where user_id = @userId and revoked_at is null", new { userId }) >= MaxRunners)
                throw new ErpException($"Mỗi người ghép tối đa {MaxRunners} máy — thu hồi máy không dùng nữa.");
            var token = AiCli.NewToken();
            var id = Guid.NewGuid();
            await conn.ExecuteAsync("insert into ai_cli_runners(id, user_id, token_hash, label) values (@id, @userId, @hash, @label)",
                new { id, userId, hash = AiCli.Hash(token), label = Clean(i.Label, 100) ?? "" });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), userId, "create", "ai_cli_runner", null, $"ghép máy {Clean(i.Label, 100)}");
            return Results.Ok(new { id, token });
        });

        g.MapDelete("/runners/{id:guid}", async (HttpContext ctx, Db db, Guid id) =>
        {
            await using var conn = await db.OpenAsync();
            var label = await conn.ExecuteScalarAsync<string?>("""
                update ai_cli_runners set revoked_at = now() where id = @id and user_id = @userId and revoked_at is null returning coalesce(machine, label)
                """, new { id, userId = ctx.UserId() }) ?? throw new ErpException("Không tìm thấy máy.", 404);
            await conn.ExecuteAsync("delete from ai_cli_jobs where runner_id = @id", new { id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "ai_cli_runner", null, $"thu hồi máy {label}");
            return Results.Ok();
        });

        g.MapGet("/runner-script", () =>
        {
            using var s = typeof(AiCliEndpoints).Assembly.GetManifestResourceStream("ai.scarlet-ai-runner.ps1")!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return Results.File(ms.ToArray(), "application/octet-stream", "scarlet-ai-runner.ps1");
        });

        // Thử đường chạy: một câu rất ngắn qua đúng máy, đúng loại AI đang chọn.
        g.MapPost("/test", async (HttpContext ctx, Db db, AiCliRelay relay) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            AiProviderConfig c;
            // Trả kết nối trước khi chuyển việc sang máy người dùng (relay tự mở kết nối để gửi / chờ kết quả).
            await using (var conn = await db.OpenAsync())
            {
                await AiGateway.GuardAsync(conn, companyId, userId, "test");
                c = await AiCliRelay.ResolveAsync(conn, companyId, userId)
                    ?? throw new ErpException(await AiCliRelay.OfflineNoteAsync(conn, companyId, userId) ?? "Chưa bật AI trên máy của bạn.", 409);
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var r = await relay.CallAsync(c, "Bạn là công cụ kiểm tra kết nối.", [new AiMessage("user", JsonSerializer.SerializeToElement(new[] { new { type = "text", text = "Trả lời đúng một từ: OK" } }))],
                    null, ctx.RequestAborted, null);
                await AiGateway.LogAsync(db, companyId, userId, "test", c, "ok", r.InputTokens, r.OutputTokens, null, sw.ElapsedMilliseconds);
                return Results.Ok(new { ok = true, text = Cut(r.Blocks[0].GetProperty("text").GetString(), 200), model = c.Model, ms = sw.ElapsedMilliseconds });
            }
            catch (AiCallException e)
            {
                await AiGateway.LogAsync(db, companyId, userId, "test", c, "error", 0, 0, e.Message, sw.ElapsedMilliseconds);
                throw;
            }
        });

        // ---- Chính sách theo đơn vị
        var a = api.MapGroup("/admin/ai/cli-policies").RequireAuthorization().RequirePerm(Perm.AiAdmin);
        a.MapGet("", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.code, c.name, coalesce(p.allowed, false) as allowed, p.updated_at, u.username as updated_by_name
                from companies c left join ai_cli_policies p on p.company_id = c.id left join users u on u.id = p.updated_by where c.is_active order by c.code
                """));
        });
        a.MapPut("/{companyId:int}", async (HttpContext ctx, Db db, int companyId, AiCliPolicyInput i) =>
        {
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from companies where id = @companyId)", new { companyId })) throw new ErpException("Đơn vị không tồn tại.", 404);
            await conn.ExecuteAsync("""
                insert into ai_cli_policies(company_id, allowed, updated_by) values (@companyId, @Allowed, @by)
                on conflict (company_id) do update set allowed = excluded.allowed, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, i.Allowed, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "ai_cli_policy", companyId, i.Allowed ? "cho phép AI trên máy người dùng" : "không cho phép AI trên máy người dùng");
            return Results.Ok();
        });

        // ---- Chương trình trên máy: không có phiên đăng nhập, mọi lệnh kiểm mã kết nối; chỉ thấy việc của chính người đã ghép máy.
        var r = api.MapGroup("/ai-runner").AllowAnonymous();

        r.MapPost("/poll", async (HttpContext ctx, Db db, AiCliPollInput i) =>
        {
            Guid runner;
            int userId;
            string[] engines;
            await using (var conn = await db.OpenAsync())
            {
                var row = await AuthAsync(ctx, conn);
                (runner, userId) = (row.Id, row.UserId);
                var list = AiCli.ParseEngines(Clean(i.Engines, 200));
                engines = list.Select(x => x.Engine).ToArray();
                await conn.ExecuteAsync("update ai_cli_runners set last_seen = now(), machine = @machine, version = @version, engines = @engines where id = @runner",
                    new { runner, machine = Clean(i.Machine, 100), version = Clean(i.Version, 20), engines = string.Join(';', list.Select(x => $"{x.Engine} {Cut(x.Version, 40)}".Trim())) });
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!ctx.RequestAborted.IsCancellationRequested)
            {
                await using (var conn = await db.OpenAsync())
                {
                    var j = await conn.QuerySingleOrDefaultAsync("""
                        update ai_cli_jobs set status = 'running', runner_id = @runner, started_at = now()
                        where id = (select j.id from ai_cli_jobs j join ai_cli_runners x on x.id = @runner and x.revoked_at is null
                                    where j.user_id = @userId and j.status = 'queued' and j.engine = any(@engines) and j.created_at > now() - interval '1 minute'
                                    order by j.created_at limit 1 for update of j skip locked)
                        returning id, engine, model, effort, system, prompt, cardinality(images) as images
                        """, new { runner, userId, engines });
                    if (j is not null)
                        return Results.Ok(new
                        {
                            job = new { id = (Guid)j.id, engine = (string)j.engine, model = (string)j.model, effort = (string)j.effort, system = (string)j.system, prompt = (string)j.prompt,
                                images = (int)j.images, timeout_seconds = (int)AiCliRelay.JobTimeout.TotalSeconds - 10 },
                        });
                }
                if (sw.Elapsed > HoldPoll) break;
                try { await Task.Delay(600, ctx.RequestAborted); }
                catch (OperationCanceledException) { break; }
            }
            return Results.Ok(new { job = (object?)null });
        });

        // Máy hỏi trong lúc chạy: việc còn cần không. Người dùng bấm Dừng (việc đã bị xoá) thì máy dừng lệnh ngay, khỏi tốn hạn mức và nhận được việc tiếp theo.
        r.MapGet("/jobs/{id:guid}", async (HttpContext ctx, Db db, Guid id) =>
        {
            await using var conn = await db.OpenAsync();
            var row = await AuthAsync(ctx, conn);
            await conn.ExecuteAsync("update ai_cli_runners set last_seen = now() where id = @Id", new { row.Id });
            return Results.Ok(new { active = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from ai_cli_jobs where id = @id and runner_id = @runner and status = 'running')", new { id, runner = row.Id }) });
        });

        r.MapGet("/jobs/{id:guid}/images/{n:int}", async (HttpContext ctx, Db db, Guid id, int n) =>
        {
            await using var conn = await db.OpenAsync();
            var row = await AuthAsync(ctx, conn);
            var img = await conn.ExecuteScalarAsync<byte[]?>("select images[@n + 1] from ai_cli_jobs where id = @id and runner_id = @runner and status = 'running'", new { id, n, runner = row.Id })
                ?? throw new ErpException("Không có ảnh này.", 404);
            return Results.File(img, "image/jpeg");
        });

        r.MapPost("/jobs/{id:guid}/result", async (HttpContext ctx, Db db, Guid id, AiCliResultInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var row = await AuthAsync(ctx, conn);
            var n = await conn.ExecuteAsync("""
                update ai_cli_jobs set status = case when @ExitCode = 0 then 'done' else 'failed' end, exit_code = @ExitCode, stdout = @stdout, stderr = @stderr, finished_at = now()
                where id = @id and runner_id = @runner and status = 'running'
                """, new { id, runner = row.Id, i.ExitCode, stdout = Cut(i.Stdout, 1_000_000)?.Replace("\0", ""), stderr = Cut(i.Stderr, 4000)?.Replace("\0", "") });
            return n == 0 ? throw new ErpException("Việc đã hết hạn hoặc không phải của máy này.", 404) : Results.Ok();
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(4_000_000));
    }
}
