using System.Collections.Concurrent;
using System.Data;
using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Chống quét dữ liệu (236). Đếm lượt gọi API trong bộ nhớ (một máy chủ — triển khai nhiều máy chủ thì mỗi máy đếm riêng):
/// giới hạn mỗi phút theo tài khoản và theo IP (vượt → 429), phát hiện đọc khối lượng lớn / mở lần lượt nhiều bản ghi trong cửa sổ N phút
/// (→ ghi sự kiện, email quản trị, tuỳ chọn kết thúc phiên), chặn bot AI theo User-Agent (→ 403), hạn mức số dòng xuất mỗi ngày + dấu người xuất.
/// Cấu hình một dòng scrape_guard_settings, giữ 15 giây. Khẩn cấp: ScrapeGuard__Disabled=true tắt toàn bộ (như IpAccess__Disabled).
/// </summary>
public sealed class ScrapeGuard(Db db, IConfiguration cfg, ILogger<ScrapeGuard> log)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RateLogEvery = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan BotLogEvery = TimeSpan.FromHours(1);
    private (ScrapeSettings S, DateTime At)? _settings;
    private readonly ConcurrentDictionary<string, SlidingCounter> _rate = new();
    private readonly ConcurrentDictionary<string, SlidingCounter> _reads = new();
    private readonly ConcurrentDictionary<string, DateTime> _logged = new();
    private int _window;
    private DateTime _pruned = DateTime.UtcNow;

    public bool EmergencyDisabled => cfg.GetValue<bool>("ScrapeGuard:Disabled");

    /// <summary>Sau khi lưu cấu hình: đọc lại ngay; đổi cửa sổ thì bỏ bộ đếm đọc cũ (số ô khác).</summary>
    public void Invalidate() => _settings = null;

    /// <summary>Xoá mọi bộ đếm (quản trị bấm "Đặt lại bộ đếm", vd sau khi đã xử lý một tài khoản).</summary>
    public void ResetCounters() { _rate.Clear(); _reads.Clear(); _logged.Clear(); }

    public async Task<ScrapeSettings> SettingsAsync(IDbConnection? conn = null)
    {
        if (_settings is { } x && DateTime.UtcNow - x.At < CacheFor) return x.S;
        var own = conn is null;
        var c = conn ?? await db.OpenAsync();
        try
        {
            var s = await c.QuerySingleOrDefaultAsync<ScrapeSettings>($"select {ScrapeSettings.SelectColumns} from scrape_guard_settings where id = 1")
                    ?? new ScrapeSettings { Enabled = false };
            s.ExemptRanges = IpAccessGuard.Ranges(s.ExemptJson);
            if (s.WindowMinutes != _window) { _reads.Clear(); _window = s.WindowMinutes; }
            _settings = (s, DateTime.UtcNow);
            return s;
        }
        finally
        {
            if (own) c.Dispose();
        }
    }

    /// <summary>Lượt gọi của tài khoản / IP trong 60 giây (12 ô × 5 giây).</summary>
    public int RateHit(string key, DateTime now) => _rate.GetOrAdd(key, _ => new SlidingCounter(12, 5)).Hit(now);

    /// <summary>Lượt đọc trong cửa sổ phát hiện (ô 1 phút).</summary>
    public int ReadHit(string key, DateTime now, int windowMinutes) => _reads.GetOrAdd(key, _ => new SlidingCounter(windowMinutes, 60)).Hit(now);

    /// <summary>Có nên ghi sự kiện cho khoá này (không ghi lặp trong khoảng <paramref name="every"/>).</summary>
    public bool ShouldLog(string key, DateTime now, TimeSpan every)
    {
        if (_logged.TryGetValue(key, out var at) && now - at < every) return false;
        _logged[key] = now;
        return true;
    }

    /// <summary>Bỏ bộ đếm không còn lượt gọi trong 1 giờ (tối đa mỗi phút một lần) — tránh phình bộ nhớ khi bị gọi từ rất nhiều IP.</summary>
    public void Prune(DateTime now)
    {
        if (now - _pruned < TimeSpan.FromMinutes(1)) return;
        _pruned = now;
        foreach (var (k, v) in _rate) if (now - v.LastHit > TimeSpan.FromHours(1)) _rate.TryRemove(k, out _);
        foreach (var (k, v) in _reads) if (now - v.LastHit > TimeSpan.FromHours(1)) _reads.TryRemove(k, out _);
        foreach (var (k, v) in _logged) if (now - v > TimeSpan.FromHours(2)) _logged.TryRemove(k, out _);
    }

    public sealed record Event(string Kind, string Action, int? UserId, int? CompanyId, string? Ip, string? UserAgent, string? Path, int Count, int Limit, string? Detail);

    public async Task LogAsync(Event e, IDbConnection? conn = null)
    {
        static string? Cut(string? s, int n) => s is null ? null : s.Length > n ? s[..n] : s;
        try
        {
            var own = conn is null;
            var c = conn ?? await db.OpenAsync();
            try
            {
                await c.ExecuteAsync("""
                    insert into scrape_events (kind, action, user_id, company_id, ip, user_agent, path, count, limit_value, detail)
                    values (@Kind, @Action, (select id from users where id = @UserId), (select id from companies where id = @CompanyId), @ip, @ua, @path, @Count, @Limit, @detail)
                    """, new { e.Kind, e.Action, e.UserId, e.CompanyId, ip = Cut(e.Ip, 64), ua = Cut(e.UserAgent, 300), path = Cut(e.Path, 300), e.Count, e.Limit, detail = Cut(e.Detail, 500) });
            }
            finally
            {
                if (own) c.Dispose();
            }
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or InvalidOperationException)
        {
            log.LogWarning(ex, "Không ghi được sự kiện chống quét dữ liệu {Kind}.", e.Kind);
        }
    }

    // ---- Hạn mức xuất + dấu người xuất ----

    /// <summary>Dấu người xuất (null khi tắt trong cấu hình).</summary>
    public async Task<string?> StampAsync(IDbConnection conn, int userId)
    {
        var s = await SettingsAsync(conn);
        if (!s.ExportStamp) return null;
        var u = await conn.QuerySingleOrDefaultAsync<(string Username, string? FullName)>("select username, full_name from users where id = @userId", new { userId });
        return u.Username is null ? null : ScrapeRules.Stamp(u.Username, u.FullName, TodoDigest.VnNow(DateTime.UtcNow));
    }

    /// <summary>Trước khi đưa việc xuất nền vào hàng chờ: đã hết hạn mức (dòng hoặc số tệp) hôm nay thì từ chối ngay.</summary>
    public async Task PrecheckExportAsync(IDbConnection conn, int userId, int? companyId, string what)
    {
        var s = await SettingsAsync(conn);
        if (EmergencyDisabled || !s.Enabled || (s.ExportRowsPerDay <= 0 && s.ExportFilesPerDay <= 0)) return;
        var (used, files) = await UsageAsync(conn, userId, Today());
        if (s.ExportFilesPerDay > 0 && files >= s.ExportFilesPerDay) await RejectFilesAsync(conn, userId, companyId, what, files, s.ExportFilesPerDay);
        if (s.ExportRowsPerDay > 0 && used >= s.ExportRowsPerDay) await RejectAsync(conn, userId, companyId, what, used, 0, s.ExportRowsPerDay);
    }

    /// <summary>
    /// Tính số dòng sắp xuất (và một tệp) vào hạn mức của ngày (giờ Việt Nam). Vượt hạn mức dòng hoặc số tệp → ghi sự kiện, ErpException 429 (không trả tệp).
    /// Hạn mức 0 / tắt bảo vệ vẫn ghi số đã xuất để quản trị xem thống kê.
    /// </summary>
    public async Task ConsumeExportAsync(IDbConnection conn, int userId, int? companyId, long rows, string what)
    {
        var s = await SettingsAsync(conn);
        var off = EmergencyDisabled || !s.Enabled;
        var limit = off ? 0 : s.ExportRowsPerDay;
        var flimit = off ? 0 : s.ExportFilesPerDay;
        var day = Today();
        if (limit > 0 && rows > limit)
        {
            var (used0, _) = await UsageAsync(conn, userId, day);
            await RejectAsync(conn, userId, companyId, what, used0, rows, limit);
        }
        var after = await conn.ExecuteScalarAsync<long?>("""
            insert into export_usage (user_id, day, rows, files) values (@userId, @day, @rows, 1)
            on conflict (user_id, day) do update set rows = export_usage.rows + excluded.rows, files = export_usage.files + 1
                where (@limit = 0 or export_usage.rows + excluded.rows <= @limit) and (@flimit = 0 or export_usage.files + 1 <= @flimit)
            returning rows
            """, new { userId, day, rows, limit, flimit });
        if (after is null)
        {
            var (used, files) = await UsageAsync(conn, userId, day);
            if (flimit > 0 && files >= flimit) await RejectFilesAsync(conn, userId, companyId, what, files, flimit);
            await RejectAsync(conn, userId, companyId, what, used, rows, limit);
        }
    }

    private static async Task<(long Rows, int Files)> UsageAsync(IDbConnection conn, int userId, DateTime day)
        => await conn.QuerySingleOrDefaultAsync<(long, int)>("select rows, files from export_usage where user_id = @userId and day = @day", new { userId, day });

    private async Task RejectAsync(IDbConnection conn, int userId, int? companyId, string what, long used, long rows, int limit)
    {
        await LogAsync(new Event("export_quota", "reject", userId, companyId, null, null, what, (int)Math.Min(int.MaxValue, used + rows), limit,
            $"Đã xuất {used:N0} dòng hôm nay, tệp mới {rows:N0} dòng"), conn);
        throw new ErpException(ScrapeRules.ExportQuotaMessage(used, rows, limit), 429);
    }

    private async Task RejectFilesAsync(IDbConnection conn, int userId, int? companyId, string what, int files, int limit)
    {
        await LogAsync(new Event("export_quota", "reject", userId, companyId, null, null, what, files + 1, limit,
            $"Đã xuất {files:N0} tệp hôm nay (hạn mức {limit:N0} tệp / ngày)"), conn);
        throw new ErpException(ScrapeRules.ExportFilesMessage(files, limit), 429);
    }

    private static DateTime Today() => TodoDigest.VnNow(DateTime.UtcNow).Date;

    // ---- Email cảnh báo (tác vụ nền "scrape-alerts") ----

    /// <summary>Gửi một email tổng hợp các sự kiện chưa báo (trừ bot bị chặn) tới người nhận cảnh báo hệ thống (như Nhật ký lỗi hệ thống).</summary>
    public async Task<int> NotifyAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var s = await SettingsAsync(conn);
        var rows = (await conn.QueryAsync<(long Id, DateTime At, string Kind, string Action, string? Username, string? Ip, string? Path, int Count, int Limit, string? Detail)>("""
            select e.id, e.at, e.kind, e.action, u.username, e.ip, e.path, e.count, e.limit_value, e.detail
            from scrape_events e left join users u on u.id = e.user_id
            where e.notified_at is null and e.kind <> 'bot' order by e.id limit 200
            """)).ToList();
        // Bot chỉ ghi nhật ký; tắt email thì đánh dấu đã xử lý để không dồn lại khi bật.
        await conn.ExecuteAsync("update scrape_events set notified_at = now() where notified_at is null and (kind = 'bot' or not @notify)", new { notify = s.Notify });
        if (!s.Notify || rows.Count == 0) return 0;
        // Chưa có người nhận / chưa cấu hình thư: giữ sự kiện chờ báo (gửi khi cấu hình xong), tác vụ nền ghi lỗi.
        var el = await conn.QuerySingleOrDefaultAsync<(string? Emails, int? CompanyId)>("select notify_emails, notify_company_id from error_log_settings where id = 1");
        var to = await ErrorLogService.RecipientsAsync(conn, el.Emails ?? "");
        if (to.Count == 0) throw new ErpException("Chưa có email nhận cảnh báo: khai báo ở Nhật ký lỗi hệ thống hoặc nhập email cho người dùng quản trị.");
        var companyId = await ErrorLogService.MailCompanyAsync(conn, el.CompanyId)
            ?? throw new ErpException("Chưa có đơn vị nào bật gửi thư — vào Hệ thống › Cấu hình thư điện tử.");
        var mail = await Mailer.LoadAsync(conn, companyId);
        Mailer.EnsureReady(mail);
        var ids = rows.Select(r => r.Id).ToArray();
        // Đánh dấu trước khi gửi: máy chủ thư từ chối thì sự kiện vẫn xem được ở màn hình, tác vụ nền ghi lỗi — không gửi lặp mỗi phút.
        await conn.ExecuteAsync("update scrape_events set notified_at = now() where id = any(@ids)", new { ids });
        var sb = new StringBuilder();
        sb.Append("<p>Phần mềm ghi nhận các dấu hiệu quét / kéo dữ liệu sau (xem chi tiết ở Hệ thống › Phiên đăng nhập › Chống quét dữ liệu):</p>");
        sb.Append("<table cellpadding=\"6\" cellspacing=\"0\" border=\"1\" style=\"border-collapse:collapse;font-family:Arial,sans-serif;font-size:13px\">");
        sb.Append("<tr style=\"background:#f2f2f2\"><th>Lúc</th><th>Loại</th><th>Xử lý</th><th>Tài khoản</th><th>IP</th><th>Số lượt / ngưỡng</th><th>Chi tiết</th></tr>");
        foreach (var r in rows)
            sb.Append("<tr><td>").Append(TodoDigest.VnNow(r.At.ToUniversalTime()).ToString("dd/MM/yyyy HH:mm:ss"))
              .Append("</td><td>").Append(Mailer.Esc(ScrapeRules.KindLabels.GetValueOrDefault(r.Kind, r.Kind)))
              .Append("</td><td>").Append(Mailer.Esc(ScrapeRules.ActionLabels.GetValueOrDefault(r.Action, r.Action)))
              .Append("</td><td>").Append(Mailer.Esc(r.Username ?? "—"))
              .Append("</td><td>").Append(Mailer.Esc(r.Ip ?? "—"))
              .Append("</td><td>").Append($"{r.Count:N0} / {r.Limit:N0}")
              .Append("</td><td>").Append(Mailer.Esc(r.Detail ?? r.Path ?? "")).Append("</td></tr>");
        sb.Append("</table><p>Nếu không phải người trong công ty thao tác: khoá tài khoản, đổi mật khẩu và kiểm tra lịch sử đăng nhập.</p>");
        var subject = $"[ERP] Cảnh báo quét dữ liệu: {rows.Count} sự kiện";
        var failed = new List<string>();
        foreach (var addr in to)
        {
            try { await Mailer.SendAsync(conn, companyId, mail!, "scrape-alert", addr, subject, sb.ToString(), ct); }
            catch (ErpException e) { failed.Add(e.Message); }
        }
        if (failed.Count == to.Count) throw new ErpException("Gửi email cảnh báo quét dữ liệu chưa được — " + failed[0]);
        return rows.Count;
    }
}

/// <summary>Đặt sau UseAuthentication (biết tài khoản); trước mọi endpoint /api. Thêm X-Robots-Tag cho mọi phản hồi API.</summary>
public sealed class ScrapeGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, ScrapeGuard guard, SessionGuard sessions)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (!ctx.Request.Path.StartsWithSegments("/api") || ScrapeRules.Ignored(path))
        {
            await next(ctx);
            return;
        }
        ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow, noarchive";
        var s = await guard.SettingsAsync();
        if (guard.EmergencyDisabled || !s.Enabled)
        {
            await next(ctx);
            return;
        }
        var now = DateTime.UtcNow;
        guard.Prune(now);
        var ipAddr = ctx.Connection.RemoteIpAddress is { } a ? IpRule.Normalize(a) : null;
        var ip = ipAddr?.ToString() ?? "?";
        var ua = ctx.Request.Headers.UserAgent.ToString();
        int? userId = int.TryParse(ctx.User.FindFirst("sub")?.Value, out var u) ? u : null;
        int? companyId = int.TryParse(ctx.Request.Headers["X-Company-Id"].ToString(), out var c) ? c : null;

        if (s.BlockBots && ScrapeRules.BotMatch(ua, s.BotAgents) is { } bot)
        {
            if (guard.ShouldLog($"bot|{ip}|{bot}", now, TimeSpan.FromHours(1)))
                await guard.LogAsync(new ScrapeGuard.Event("bot", "block", userId, companyId, ip, ua, path, 1, 0, $"Khớp mẫu \"{bot}\""));
            await Deny(ctx, 403, "Phần mềm không cho bot / trình thu thập dữ liệu AI truy cập.", "bot_blocked");
            return;
        }
        if (ipAddr is not null && s.ExemptRanges.Count > 0 && IpAccessRules.Matches(s.ExemptRanges, ipAddr))
        {
            await next(ctx);
            return;
        }

        if (s.IpPerMinute > 0)
        {
            var n = guard.RateHit("ip|" + ip, now);
            if (n > s.IpPerMinute)
            {
                if (guard.ShouldLog("rate_ip|" + ip, now, TimeSpan.FromMinutes(10)))
                    await guard.LogAsync(new ScrapeGuard.Event("rate_ip", "throttle", userId, companyId, ip, ua, path, n, s.IpPerMinute, null));
                await Throttle(ctx, $"Địa chỉ IP này gọi quá {s.IpPerMinute:N0} lượt / phút — tạm dừng ít giây rồi thử lại.");
                return;
            }
        }
        if (userId is int uid)
        {
            if (s.UserPerMinute > 0)
            {
                var n = guard.RateHit("u|" + uid, now);
                if (n > s.UserPerMinute)
                {
                    if (guard.ShouldLog("rate_user|" + uid, now, TimeSpan.FromMinutes(10)))
                        await guard.LogAsync(new ScrapeGuard.Event("rate_user", "throttle", uid, companyId, ip, ua, path, n, s.UserPerMinute, null));
                    await Throttle(ctx, $"Tài khoản gọi quá {s.UserPerMinute:N0} lượt / phút — tạm dừng ít giây rồi thử lại.");
                    return;
                }
            }
            if (HttpMethods.IsGet(ctx.Request.Method) && (s.ReadLimit > 0 || s.DetailLimit > 0))
            {
                var reads = guard.ReadHit("r|" + uid, now, s.WindowMinutes);
                var details = ScrapeRules.IsDetailPath(path) ? guard.ReadHit("d|" + uid, now, s.WindowMinutes) : 0;
                string? kind = s.DetailLimit > 0 && details > s.DetailLimit ? "detail_scan" : s.ReadLimit > 0 && reads > s.ReadLimit ? "read_volume" : null;
                if (kind is not null && guard.ShouldLog("anom|" + uid, now, TimeSpan.FromMinutes(s.WindowMinutes)))
                {
                    var (count, limit) = kind == "detail_scan" ? (details, s.DetailLimit) : (reads, s.ReadLimit);
                    var detail = $"{count:N0} lượt {(kind == "detail_scan" ? "mở từng bản ghi" : "đọc dữ liệu")} trong {s.WindowMinutes} phút";
                    await guard.LogAsync(new ScrapeGuard.Event(kind, s.EndSession ? "end_session" : "alert", uid, companyId, ip, ua, path, count, limit, detail));
                    if (s.EndSession && ctx.Sid() is Guid sid)
                    {
                        await sessions.RevokeSidAsync(sid, "scrape");
                        await Deny(ctx, 401, LoginRules.EndMessage("scrape", 0), "session_ended");
                        return;
                    }
                }
            }
        }
        await next(ctx);
    }

    private static async Task Throttle(HttpContext ctx, string message)
    {
        ctx.Response.Headers.RetryAfter = "10";
        await Deny(ctx, 429, message, "rate_limited");
    }

    private static async Task Deny(HttpContext ctx, int status, string message, string code)
    {
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new { message, code });
    }
}

public sealed record ScrapeSettingsInput(bool Enabled, int UserPerMinute, int IpPerMinute, int WindowMinutes, int ReadLimit, int DetailLimit, bool EndSession,
    bool Notify, bool BlockBots, string[]? BotAgents, List<IpRangeEntry>? ExemptRanges, int ExportRowsPerDay, bool ExportStamp,
    int ExportFilesPerDay = 0, bool StampForms = false);

public static class ScrapeGuardEndpoints
{
    public static void Map(RouteGroupBuilder g)
    {
        // g: /admin/login-security (sys.admin)
        g.MapGet("/scrape-guard", async (HttpContext ctx, Db db, ScrapeGuard guard) =>
        {
            await using var conn = await db.OpenAsync();
            guard.Invalidate();
            var s = await guard.SettingsAsync(conn);
            var stats = (await conn.QueryAsync<(string Kind, int N)>(
                "select kind, count(*)::int from scrape_events where at > now() - interval '24 hours' group by kind")).ToDictionary(x => x.Kind, x => x.N);
            return Results.Ok(new
            {
                enabled = s.Enabled, user_per_minute = s.UserPerMinute, ip_per_minute = s.IpPerMinute, window_minutes = s.WindowMinutes, read_limit = s.ReadLimit,
                detail_limit = s.DetailLimit, end_session = s.EndSession, notify = s.Notify, block_bots = s.BlockBots, bot_agents = s.BotAgents,
                exempt_ranges = s.ExemptRanges, export_rows_per_day = s.ExportRowsPerDay, export_stamp = s.ExportStamp,
                export_files_per_day = s.ExportFilesPerDay, stamp_forms = s.StampForms,
                emergency_disabled = guard.EmergencyDisabled,
                current_ip = ctx.Connection.RemoteIpAddress is { } ip ? IpRule.Normalize(ip).ToString() : null,
                last24h = ScrapeRules.KindLabels.Keys.ToDictionary(k => k, k => stats.GetValueOrDefault(k)),
                kinds = ScrapeRules.KindLabels, actions = ScrapeRules.ActionLabels,
                limits = new { bots = ScrapeRules.MaxBotAgents, ranges = ScrapeRules.MaxRanges },
            });
        });

        g.MapPut("/scrape-guard", async (HttpContext ctx, Db db, ScrapeGuard guard, ScrapeSettingsInput i) =>
        {
            var s = new ScrapeSettings
            {
                Enabled = i.Enabled, UserPerMinute = i.UserPerMinute, IpPerMinute = i.IpPerMinute, WindowMinutes = i.WindowMinutes, ReadLimit = i.ReadLimit,
                DetailLimit = i.DetailLimit, EndSession = i.EndSession, Notify = i.Notify, BlockBots = i.BlockBots, BotAgents = i.BotAgents ?? [],
                ExportRowsPerDay = i.ExportRowsPerDay, ExportStamp = i.ExportStamp, ExportFilesPerDay = i.ExportFilesPerDay, StampForms = i.StampForms,
            };
            var errs = ScrapeRules.Validate(s, out var bots);
            var (ranges, re) = IpAccessRules.Clean(i.ExemptRanges, "Dải IP miễn");
            errs.AddRange(re);
            if (ranges.Count > ScrapeRules.MaxRanges) errs.Add($"Tối đa {ScrapeRules.MaxRanges} dải IP miễn.");
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("""
                update scrape_guard_settings set enabled = @Enabled, user_per_minute = @UserPerMinute, ip_per_minute = @IpPerMinute, window_minutes = @WindowMinutes,
                       read_limit = @ReadLimit, detail_limit = @DetailLimit, end_session = @EndSession, notify = @Notify, block_bots = @BlockBots, bot_agents = @bots,
                       exempt_ranges = @ranges::jsonb, export_rows_per_day = @ExportRowsPerDay, export_stamp = @ExportStamp,
                       export_files_per_day = @ExportFilesPerDay, stamp_forms = @StampForms, updated_at = now(), updated_by = @by
                where id = 1
                """, new
            {
                s.Enabled, s.UserPerMinute, s.IpPerMinute, s.WindowMinutes, s.ReadLimit, s.DetailLimit, s.EndSession, s.Notify, s.BlockBots, bots,
                ranges = JsonSerializer.Serialize(ranges, IpAccessGuard.Json), s.ExportRowsPerDay, s.ExportStamp, s.ExportFilesPerDay, s.StampForms, by = ctx.UserId(),
            }, tx);
            await Audit.WriteAsync(conn, tx, null, ctx.UserId(), "update", "scrape_guard", 1,
                $"{(s.Enabled ? "bật" : "tắt")}; {s.UserPerMinute}/phút/tài khoản; {s.IpPerMinute}/phút/IP; đọc {s.ReadLimit}, mở từng bản ghi {s.DetailLimit} / {s.WindowMinutes} phút; " +
                $"kết thúc phiên {s.EndSession}; email {s.Notify}; chặn bot {s.BlockBots} ({bots.Length} mẫu); miễn {string.Join(", ", ranges.Select(r => r.Range))}; " +
                $"xuất {s.ExportRowsPerDay} dòng/ngày, {s.ExportFilesPerDay} tệp/ngày; dấu người xuất {s.ExportStamp}, cả biểu mẫu {s.StampForms}");
            await tx.CommitAsync();
            guard.Invalidate();
            return Results.Ok();
        });

        g.MapPost("/scrape-guard/reset", async (HttpContext ctx, Db db, ScrapeGuard guard) =>
        {
            guard.ResetCounters();
            await using var conn = await db.OpenAsync();
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "reset", "scrape_guard", 1, "đặt lại bộ đếm");
            return Results.Ok();
        });

        g.MapGet("/scrape-guard/events", async (Db db, DateTime? from, DateTime? to, string? kind) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select e.id, e.at, e.kind, e.action, e.user_id, u.username, u.full_name, e.company_id, c.code as company_code, e.ip, e.user_agent, e.path,
                       e.count, e.limit_value, e.detail, e.notified_at
                from scrape_events e left join users u on u.id = e.user_id left join companies c on c.id = e.company_id
                where (@from::date is null or e.at >= @from::date) and (@to::date is null or e.at < @to::date + 1) and (@kind::text is null or e.kind = @kind)
                order by e.id desc limit 2000
                """, new { from, to, kind = string.IsNullOrWhiteSpace(kind) ? null : kind });
            return Results.Ok(rows.Select(r => new
            {
                id = (long)r.id, at = (DateTime)r.at, kind = (string)r.kind, kind_label = ScrapeRules.KindLabels.GetValueOrDefault((string)r.kind, (string)r.kind),
                action = (string)r.action, action_label = ScrapeRules.ActionLabels.GetValueOrDefault((string)r.action, (string)r.action),
                user_id = (int?)r.user_id, username = (string?)r.username, full_name = (string?)r.full_name, company_code = (string?)r.company_code,
                ip = (string?)r.ip, user_agent = (string?)r.user_agent, path = (string?)r.path, count = (int)r.count, limit = (int)r.limit_value,
                detail = (string?)r.detail, notified = r.notified_at is not null,
            }));
        });

        g.MapGet("/scrape-guard/exports", async (Db db, DateTime? day) =>
        {
            await using var conn = await db.OpenAsync();
            var d = (day ?? TodoDigest.VnNow(DateTime.UtcNow)).Date;
            var rows = await conn.QueryAsync("""
                select x.user_id, u.username, u.full_name, x.rows, x.files from export_usage x join users u on u.id = x.user_id
                where x.day = @d order by x.rows desc limit 500
                """, new { d });
            return Results.Ok(rows.Select(r => new { user_id = (int)r.user_id, username = (string)r.username, full_name = (string?)r.full_name, rows = (long)r.rows, files = (int)r.files }));
        });
    }
}
