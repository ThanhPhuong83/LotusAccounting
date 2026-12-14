using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record WebhookInput(string? Name, string? Url, string[]? Events, string? SecretEnv, bool IsActive);

/// <summary>Webhook + nhật ký tích hợp (208): khai webhook theo đơn vị (quản trị), gửi thử, lần gửi + gửi lại, nhật ký gọi API bằng khoá.</summary>
public static class WebhookEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/integrations").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        g.MapGet("/events", () => Results.Ok(WebhookRules.Events.Select(e => new { code = e.Code, label = e.Label, group = e.Group })));

        g.MapGet("/webhooks", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<WebhookRow>("""
                select w.id, w.name, w.url, w.events, w.secret_env, w.is_active, w.created_at,
                       (select count(*)::int from webhook_deliveries d where d.webhook_id = w.id and d.status = 'pending') as pending,
                       (select count(*)::int from webhook_deliveries d where d.webhook_id = w.id and d.status = 'failed') as failed,
                       (select max(d.sent_at) from webhook_deliveries d where d.webhook_id = w.id and d.status = 'sent') as last_sent_at
                from webhooks w where w.company_id = @companyId order by w.id
                """, new { companyId = ctx.CompanyId() })).ToList();
            return Results.Ok(rows.Select(r => new
            {
                r.Id, r.Name, r.Url, r.Events, r.SecretEnv, r.IsActive, r.CreatedAt, r.Pending, r.Failed, r.LastSentAt,
                secret_found = !string.IsNullOrWhiteSpace(r.SecretEnv) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(r.SecretEnv)),
            }));
        });

        g.MapPost("/webhooks", async (HttpContext ctx, Db db, WebhookInput i) =>
        {
            var (name, url, events, secret) = Clean(i);
            await using var conn = await db.OpenAsync();
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into webhooks(company_id, name, url, events, secret_env, is_active, created_by)
                values (@companyId, @name, @url, @events, @secret, @IsActive, @userId) returning id
                """, new { companyId = ctx.CompanyId(), name, url, events, secret, i.IsActive, userId = ctx.UserId() });
            return Results.Ok(new { id });
        });

        g.MapPut("/webhooks/{id:int}", async (HttpContext ctx, Db db, int id, WebhookInput i) =>
        {
            var (name, url, events, secret) = Clean(i);
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("""
                update webhooks set name = @name, url = @url, events = @events, secret_env = @secret, is_active = @IsActive, updated_at = now()
                where id = @id and company_id = @companyId
                """, new { id, companyId = ctx.CompanyId(), name, url, events, secret, i.IsActive });
            if (n == 0) throw new ErpException("Không tìm thấy webhook.", 404);
            // Tắt: bỏ các lần đang chờ (không gửi nữa).
            if (!i.IsActive)
                await conn.ExecuteAsync("update webhook_deliveries set status = 'failed', last_error = 'Webhook đã tắt.' where webhook_id = @id and status = 'pending'", new { id });
            return Results.Ok(new { ok = true });
        });

        g.MapDelete("/webhooks/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from webhooks where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy webhook.", 404);
            return Results.Ok(new { ok = true });
        });

        // Gửi thử sự kiện ping ngay (không theo hàng chờ), ghi vào lần gửi.
        g.MapPost("/webhooks/{id:int}/ping", async (HttpContext ctx, Db db, WebhookService svc, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var companyId = ctx.CompanyId();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from webhooks where id = @id and company_id = @companyId)", new { id, companyId }))
                throw new ErpException("Không tìm thấy webhook.", 404);
            var code = await conn.ExecuteScalarAsync<string>("select code from companies where id = @companyId", new { companyId });
            var payload = JsonSerializer.Serialize(new { @event = WebhookRules.Ping, occurred_at = DateTime.UtcNow, company_id = companyId, company_code = code, message = "Thử kết nối webhook." });
            var did = await conn.ExecuteScalarAsync<long>("""
                insert into webhook_deliveries(webhook_id, company_id, event, payload) values (@id, @companyId, 'ping', @payload::jsonb) returning id
                """, new { id, companyId, payload });
            return Results.Ok(await svc.SendOneAsync(conn, did, true, ctx.RequestAborted));
        });

        g.MapGet("/deliveries", async (HttpContext ctx, Db db, int? webhookId, string? status) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select d.id, d.webhook_id, w.name as webhook_name, d.event, d.change_id, d.payload::text as payload, d.status, d.attempts, d.next_attempt_at,
                       d.last_status_code, d.last_error, d.response, d.duration_ms, d.created_at, d.sent_at
                from webhook_deliveries d join webhooks w on w.id = d.webhook_id
                where d.company_id = @companyId and (@webhookId::int is null or d.webhook_id = @webhookId) and (@status::text is null or d.status = @status)
                order by d.id desc limit 500
                """, new { companyId = ctx.CompanyId(), webhookId, status = string.IsNullOrWhiteSpace(status) ? null : status }));
        });

        // Gửi lại ngay một lần gửi lỗi / đang chờ (đếm lại từ đầu số lần thử).
        g.MapPost("/deliveries/{id:long}/retry", async (HttpContext ctx, Db db, WebhookService svc, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var st = await conn.QuerySingleOrDefaultAsync<(string Status, bool Active)?>("""
                select d.status, w.is_active from webhook_deliveries d join webhooks w on w.id = d.webhook_id where d.id = @id and d.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy lần gửi.", 404);
            if (st.Status == "sent") throw new ErpException("Lần gửi này đã thành công.");
            if (!st.Active) throw new ErpException("Webhook đang tắt — bật lại rồi gửi lại.");
            await conn.ExecuteAsync("update webhook_deliveries set attempts = 0, status = 'pending', next_attempt_at = now() where id = @id", new { id });
            return Results.Ok(await svc.SendOneAsync(conn, id, true, ctx.RequestAborted));
        });

        g.MapGet("/api-log", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select l.id, l.api_key_id, coalesce(k.name, '(khoá không hợp lệ)') as key_name, l.key_prefix, l.method, l.path, l.status_code, l.duration_ms, l.ip, l.at
                from api_call_log l left join api_keys k on k.id = l.api_key_id
                where l.company_id = @companyId order by l.id desc limit 500
                """, new { companyId = ctx.CompanyId() }));
        });
    }

    private static (string Name, string Url, string[] Events, string? Secret) Clean(WebhookInput i)
    {
        var events = (i.Events ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToArray();
        var errors = WebhookRules.Validate(i.Name, i.Url, events, i.SecretEnv);
        if (errors.Count > 0) throw new ErpException(string.Join(" ", errors));
        var name = i.Name!.Trim();
        return (name.Length > 100 ? name[..100] : name, i.Url!.Trim(), events, string.IsNullOrWhiteSpace(i.SecretEnv) ? null : i.SecretEnv.Trim());
    }

    private sealed class WebhookRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Url { get; set; } = "";
        public string[] Events { get; set; } = [];
        public string? SecretEnv { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public int Pending { get; set; }
        public int Failed { get; set; }
        public DateTime? LastSentAt { get; set; }
    }
}

public sealed record WebhookSendResult(long Id, string Status, int? StatusCode, string? Error, int DurationMs);

/// <summary>Lập lần gửi từ nhật ký thay đổi và gửi webhook (tác vụ nền "webhooks").</summary>
public sealed class WebhookService(Db db, IConfiguration cfg, ILogger<WebhookService> log)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const int Batch = 5000;

    private sealed class Change
    {
        public long Id { get; set; }
        public long TxId { get; set; }
        public DateTime At { get; set; }
        public string TableName { get; set; } = "";
        public string RowId { get; set; } = "";
        public string Op { get; set; } = "";
        public string Changes { get; set; } = "{}";
        public string? Username { get; set; }
        public string? Inserted { get; set; }
        public int? Company { get; set; }
    }

    private sealed class Hook
    {
        public int Id { get; set; }
        public int CompanyId { get; set; }
        public string[] Events { get; set; } = [];
        public DateTime CreatedAt { get; set; }
    }

    public async Task<JobResult> RunAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('webhooks'))")) return new(0, null);
        try
        {
            var created = await DispatchAsync(conn, ct);
            var (sent, failed) = await SendDueAsync(conn, ct);
            var keep = int.TryParse(cfg["Webhooks:KeepDays"], out var k) && k >= 1 ? k : 90;
            var purged = await conn.ExecuteAsync("""
                delete from webhook_deliveries where status <> 'pending' and created_at < now() - make_interval(days => @keep);
                delete from api_call_log where at < now() - make_interval(days => @keep);
                """, new { keep });
            var n = created + sent + failed;
            return new(n, n > 0 ? $"Lập {created} lần gửi, gửi được {sent}, lỗi {failed}." : null);
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('webhooks'))");
        }
    }

    /// <summary>Đọc change_log của các giao dịch đã kết thúc từ con trỏ, lập lần gửi cho webhook đang bật khớp sự kiện + đơn vị (tạo sau khi webhook được khai).</summary>
    internal async Task<int> DispatchAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        var last = await conn.ExecuteScalarAsync<long>("select last_tx from webhook_state where id = 1");
        var xmin = await conn.ExecuteScalarAsync<long>("select pg_snapshot_xmin(pg_current_snapshot())::text::bigint");
        if (xmin <= last) return 0;
        var hooks = (await conn.QueryAsync<Hook>("select id, company_id, events, created_at from webhooks where is_active")).ToList();
        if (hooks.Count == 0)
        {
            await conn.ExecuteAsync("update webhook_state set last_tx = @xmin where id = 1", new { xmin });
            return 0;
        }
        var rows = (await conn.QueryAsync<Change>("""
            select cl.id, cl.tx_id, cl.at, cl.table_name, cl.row_id, cl.op, cl.changes::text as changes, u.username,
                   case when cl.op = 'I' then (select jsonb_object_agg(e.k, e.v->1) from jsonb_each(cl.changes) e(k, v))::text end as inserted,
                   coalesce((cl.changes->'company_id'->>1)::int, (cl.changes->'company_id'->>0)::int,
                            case cl.table_name when 'vouchers' then (select v.company_id from vouchers v where v.id = cl.row_id::bigint)
                                               when 'orders' then (select o.company_id from orders o where o.id = cl.row_id::bigint)
                                               when 'partners' then (select p.company_id from partners p where p.id = cl.row_id::int)
                                               when 'items' then (select i.company_id from items i where i.id = cl.row_id::int) end,
                            cl.company_id) as company
            from change_log cl left join users u on u.id = cl.user_id
            where cl.tx_id >= @last and cl.tx_id < @xmin and cl.table_name = any(@tables)
            order by cl.tx_id, cl.id
            limit @Batch
            """, new { last, xmin, tables = WebhookRules.Tables.Keys.ToArray(), Batch })).ToList();
        var codes = (await conn.QueryAsync<(int Id, string Code)>("select id, code from companies")).ToDictionary(x => x.Id, x => x.Code);
        var created = 0;
        foreach (var c in rows)
        {
            ct.ThrowIfCancellationRequested();
            if (c.Company is not int companyId) continue;
            using var doc = JsonDocument.Parse(c.Changes);
            var ev = WebhookRules.EventOf(c.TableName, c.Op[0], doc.RootElement);
            if (ev is null) continue;
            var at = DateTime.SpecifyKind(c.At, DateTimeKind.Utc);
            var targets = hooks.Where(h => h.CompanyId == companyId && h.Events.Contains(ev) && DateTime.SpecifyKind(h.CreatedAt, DateTimeKind.Utc) <= at).ToList();
            if (targets.Count == 0) continue;
            // data: thêm → giá trị lúc thêm (từ nhật ký thay đổi); sửa → bản ghi hiện tại lúc lập lần gửi (null nếu đã xoá); xoá → null. Tên bảng từ danh mục cố định.
            var data = c.Op switch
            {
                "I" => c.Inserted,
                "U" => await conn.ExecuteScalarAsync<string?>($"select to_jsonb(t)::text from {c.TableName} t where t.id = @id", new { id = long.Parse(c.RowId) }),
                _ => null,
            };
            var payload = $$"""{"event":{{JsonSerializer.Serialize(ev)}},"occurred_at":{{JsonSerializer.Serialize(at)}},"company_id":{{companyId}},"company_code":{{JsonSerializer.Serialize(codes.GetValueOrDefault(companyId))}},"object":{"type":{{JsonSerializer.Serialize(WebhookRules.Tables[c.TableName])}},"id":{{JsonSerializer.Serialize(c.RowId)}}},"user":{{JsonSerializer.Serialize(c.Username)}},"changes":{{c.Changes}},"data":{{data ?? "null"}}}""";
            foreach (var h in targets)
                created += await conn.ExecuteAsync("""
                    insert into webhook_deliveries(webhook_id, company_id, event, change_id, payload) values (@hid, @companyId, @ev, @cid, @payload::jsonb)
                    on conflict (webhook_id, change_id) where change_id is not null do nothing
                    """, new { hid = h.Id, companyId, ev, cid = c.Id, payload });
        }
        // Đủ lô → dừng ở giao dịch cuối (xử lý lại giao dịch đó lần sau, trùng thì bỏ qua); chưa đủ → tới xmin.
        var next = rows.Count >= Batch ? rows[^1].TxId : xmin;
        await conn.ExecuteAsync("update webhook_state set last_tx = @next where id = 1", new { next });
        return created;
    }

    internal async Task<(int Sent, int Failed)> SendDueAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        var due = (await conn.QueryAsync<long>("""
            select d.id from webhook_deliveries d join webhooks w on w.id = d.webhook_id
            where d.status = 'pending' and d.next_attempt_at <= now() and w.is_active order by d.id limit 200
            """)).ToList();
        int sent = 0, failed = 0;
        foreach (var id in due)
        {
            ct.ThrowIfCancellationRequested();
            var r = await SendOneAsync(conn, id, false, ct);
            if (r.Status == "sent") sent++; else failed++;
        }
        return (sent, failed);
    }

    /// <summary>Gửi một lần: POST JSON, tiêu đề X-Erp-Event / X-Erp-Delivery / X-Erp-Timestamp (+ X-Erp-Signature khi có khoá ký); 2xx = thành công.</summary>
    public async Task<WebhookSendResult> SendOneAsync(NpgsqlConnection conn, long id, bool manual, CancellationToken ct)
    {
        var d = await conn.QuerySingleAsync<(string Url, string? SecretEnv, string Event, string Payload, int Attempts)>("""
            select w.url, w.secret_env, d.event, d.payload::text, d.attempts from webhook_deliveries d join webhooks w on w.id = d.webhook_id where d.id = @id
            """, new { id });
        var sw = Stopwatch.StartNew();
        int? code = null;
        string? error = null, response = null;
        try
        {
            string? secret = null;
            if (!string.IsNullOrWhiteSpace(d.SecretEnv))
            {
                secret = Environment.GetEnvironmentVariable(d.SecretEnv);
                if (string.IsNullOrEmpty(secret)) throw new InvalidOperationException($"Chưa có biến môi trường {d.SecretEnv} (khoá ký) trên máy chủ.");
            }
            var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var req = new HttpRequestMessage(HttpMethod.Post, d.Url) { Content = new StringContent(d.Payload, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("User-Agent", "ScarletSails-ERP-Webhook");
            req.Headers.TryAddWithoutValidation("X-Erp-Event", d.Event);
            req.Headers.TryAddWithoutValidation("X-Erp-Delivery", id.ToString());
            req.Headers.TryAddWithoutValidation("X-Erp-Timestamp", ts.ToString());
            if (secret is not null) req.Headers.TryAddWithoutValidation("X-Erp-Signature", "sha256=" + WebhookRules.Sign(secret, ts, d.Payload));
            using var res = await Http.SendAsync(req, ct);
            code = (int)res.StatusCode;
            var text = await res.Content.ReadAsStringAsync(ct);
            response = text.Length > 500 ? text[..500] : text;
            if (!res.IsSuccessStatusCode) error = $"Bên nhận trả mã {code}.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            error = ex is TaskCanceledException && !ct.IsCancellationRequested ? "Quá thời gian chờ bên nhận (15 giây)." : ex.Message;
        }
        var ms = (int)sw.ElapsedMilliseconds;
        var attempts = d.Attempts + 1;
        string status;
        if (error is null) status = "sent";
        else
        {
            var wait = WebhookRules.RetryAfter(attempts);
            status = wait is null || manual ? "failed" : "pending";
            if (wait is not null && !manual)
                await conn.ExecuteAsync("update webhook_deliveries set next_attempt_at = now() + @wait where id = @id", new { id, wait });
            log.LogWarning("Webhook lần gửi {Id} lỗi (lần {Attempt}): {Error}", id, attempts, error);
        }
        await conn.ExecuteAsync("""
            update webhook_deliveries set status = @status, attempts = @attempts, last_status_code = @code, last_error = @error, response = @response,
                   duration_ms = @ms, sent_at = case when @status = 'sent' then now() else sent_at end
            where id = @id
            """, new { id, status, attempts, code, error, response, ms });
        return new(id, status, code, error, ms);
    }
}

/// <summary>Nhật ký gọi API bằng khoá (208): yêu cầu có X-Api-Key → ghi đường dẫn, mã trả về, thời gian, IP (không ghi thân / khoá).</summary>
public sealed class ApiCallLogMiddleware(RequestDelegate next, ILogger<ApiCallLogMiddleware> log)
{
    public async Task InvokeAsync(HttpContext ctx, Db db)
    {
        var key = ctx.Request.Headers["X-Api-Key"].ToString();
        if (string.IsNullOrEmpty(key) || !ctx.Request.Path.StartsWithSegments("/api"))
        {
            await next(ctx);
            return;
        }
        var sw = Stopwatch.StartNew();
        try { await next(ctx); }
        finally
        {
            try
            {
                await using var conn = await db.OpenAsync();
                var path = ctx.Request.Path.Value ?? "";
                await conn.ExecuteAsync("""
                    insert into api_call_log(company_id, api_key_id, key_prefix, method, path, status_code, duration_ms, ip)
                    select k.company_id, k.id, k.prefix, @method, @path, @status, @ms, @ip
                    from (select 1) x left join api_keys k on k.key_hash = @hash
                    """, new
                {
                    method = ctx.Request.Method, path = path.Length > 300 ? path[..300] : path,
                    status = ctx.Response.StatusCode, ms = (int)sw.ElapsedMilliseconds, ip = ctx.Connection.RemoteIpAddress?.ToString(), hash = PayrollEndpoints.Hash(key),
                });
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
            {
                log.LogWarning(ex, "Không ghi được nhật ký gọi API.");
            }
        }
    }
}
