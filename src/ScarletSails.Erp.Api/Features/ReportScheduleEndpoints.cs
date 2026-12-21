using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Thân lập / sửa lịch: request = thân xuất như nút Excel (query không cần from / to — tính theo kỳ lúc gửi).</summary>
public sealed record ReportScheduleInput(string? ReportCode, string? Name, JsonElement Request, string? Period, string? Format, string? Frequency, int? Weekday,
    int? MonthDay, int? Hour, string[]? Recipients, bool Active = true);

/// <summary>
/// Báo cáo phân tích hẹn giờ gửi email (202): người dùng lập lịch cho báo cáo mình xem + xuất được; tác vụ nền "report-schedules" (mỗi phút) gửi các lịch
/// đến hạn bằng quyền của người lập (mất quyền / bị khoá / bị giới hạn phạm vi dữ liệu → tạm dừng lịch). Tệp đính kèm tạo như xuất Excel / PDF ở máy chủ.
/// </summary>
public sealed class ReportScheduleService(Db db, IConfiguration cfg, ILogger<ReportScheduleService> log)
{
    public int MaxAttachBytes { get; } = Math.Max(1, cfg.GetValue("ReportSchedule:MaxAttachMB", 10)) * 1024 * 1024;

    // Dapper không dựng record có tham số mảng — đọc qua lớp có thuộc tính.
    private sealed class Row
    {
        public int Id { get; set; }
        public int CompanyId { get; set; }
        public int UserId { get; set; }
        public string ReportCode { get; set; } = "";
        public string Name { get; set; } = "";
        public string Request { get; set; } = "{}";
        public string Period { get; set; } = "";
        public string Format { get; set; } = "xlsx";
        public string Frequency { get; set; } = "";
        public int? Weekday { get; set; }
        public int? MonthDay { get; set; }
        public int Hour { get; set; }
        public string[] Recipients { get; set; } = [];
        public bool Active { get; set; }
    }

    public sealed record RunResult(string Status, int Rows, int SentTo, string? Error, DateTime From, DateTime To);

    private const string Cols = """
        id as "Id", company_id as "CompanyId", user_id as "UserId", report_code as "ReportCode", name as "Name", request::text as "Request", period as "Period",
        format as "Format", frequency as "Frequency", weekday::int as "Weekday", month_day::int as "MonthDay", hour::int as "Hour", recipients as "Recipients",
        active as "Active"
        """;

    internal static ReportScheduleSpec Spec(string frequency, int? weekday, int? monthDay, int hour, string period, string format, string name, string[] to)
        => new(frequency, weekday, monthDay, hour, period, format, name, to);

    /// <summary>Lần gửi kế tiếp tính từ bây giờ, đổi về UTC.</summary>
    public static DateTime NextRunUtc(ReportScheduleSpec s, DateTime utcNow)
        => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(ReportScheduleRules.NextRun(s, TodoDigest.VnNow(utcNow)), DateTimeKind.Unspecified), TodoDigest.Vn);

    /// <summary>Tác vụ nền: nhận các lịch đến hạn (khoá dòng, dời lần sau trước khi chạy để không gửi lặp khi nhiều máy chủ), gửi lần lượt.</summary>
    public async Task<JobResult> RunDueAsync(CancellationToken ct)
    {
        var sent = 0;
        var notes = new List<string>();
        for (var i = 0; i < 20 && !ct.IsCancellationRequested; i++)
        {
            Row? row;
            await using (var conn = await db.OpenAsync(ct))
            await using (var tx = await conn.BeginTransactionAsync(ct))
            {
                row = await conn.QuerySingleOrDefaultAsync<Row>($"""
                    select {Cols} from report_schedules where active and next_run_at <= now() order by next_run_at limit 1 for update skip locked
                    """, transaction: tx);
                if (row is null) break;
                var next = NextRunUtc(Spec(row.Frequency, row.Weekday, row.MonthDay, row.Hour, row.Period, row.Format, row.Name, row.Recipients), DateTime.UtcNow);
                await conn.ExecuteAsync("update report_schedules set next_run_at = @next where id = @id", new { next, row.Id }, tx);
                await tx.CommitAsync(ct);
            }
            var r = await RunAsync(row, false, ct);
            if (r.Status == "sent") sent++;
            else notes.Add($"#{row.Id}: {r.Error}");
        }
        return new(sent, notes.Count > 0 ? string.Join("; ", notes.Take(3)) : null);
    }

    /// <summary>Gửi ngay một lịch (nút Gửi thử) — không đổi lần gửi kế tiếp.</summary>
    public async Task<RunResult> RunNowAsync(int id, CancellationToken ct)
    {
        Row row;
        await using (var conn = await db.OpenAsync(ct))   // trả kết nối trước khi chạy lịch (RunAsync tự mở kết nối)
            row = await conn.QuerySingleOrDefaultAsync<Row>($"select {Cols} from report_schedules where id = @id", new { id })
                ?? throw new ErpException("Không có lịch gửi này.", 404);
        return await RunAsync(row, true, ct);
    }

    private async Task<RunResult> RunAsync(Row s, bool manual, CancellationToken ct)
    {
        var (from, to) = ReportScheduleRules.Range(s.Period, TodoDigest.VnNow(DateTime.UtcNow).Date);
        string status;
        string? error = null;
        int rows = 0, sentTo = 0;
        try
        {
            var def = ReportEngineSources.Find(s.ReportCode) ?? throw new ErpException("Báo cáo không còn trong danh mục.");
            string? problem;
            await using (var conn = await db.OpenAsync(ct))
            {
                problem = await OwnerProblemAsync(conn, s.CompanyId, s.UserId, s.ReportCode);
                // Người lập không còn quyền: tạm dừng lịch, không gửi.
                if (problem is not null)
                    await conn.ExecuteAsync("update report_schedules set active = false, updated_at = now() where id = @Id", new { s.Id });
            }
            if (problem is not null) return await Finish(s, manual, "paused", 0, 0, problem + " — đã tạm dừng lịch.", from, to);
            var body = Body(s, def, from, to);
            ReportEngineEndpoints.ValidateArgs(def, ReportEngineEndpoints.BodyArgs(body));
            var file = s.Format == "pdf"
                ? await Task.Run(() => ReportEngineEndpoints.ExportPdfAsync(db, def, s.CompanyId, body, ReportExportOptions.From(cfg), ct), ct)
                : await ReportEngineEndpoints.ExportAsync(db, def, s.CompanyId, body);
            rows = file.Rows;
            if (file.Bytes.Length > MaxAttachBytes)
                throw new ErpException($"Tệp {file.Bytes.Length / 1024 / 1024} MB vượt giới hạn đính kèm {MaxAttachBytes / 1024 / 1024} MB (ReportSchedule:MaxAttachMB) — thu hẹp điều kiện hoặc cộng nhóm.");
            await using var mconn = await db.OpenAsync(ct);
            var mail = await Mailer.LoadAsync(mconn, s.CompanyId);
            Mailer.EnsureReady(mail);
            var company = await mconn.ExecuteScalarAsync<string?>("select name from companies where id = @id", new { id = s.CompanyId });
            var owner = await mconn.ExecuteScalarAsync<string?>("select coalesce(nullif(full_name, ''), username) from users where id = @id", new { id = s.UserId });
            var subject = $"{s.Name} — {Day(from)}" + (from == to ? "" : $" đến {Day(to)}");
            var html = $"""
                <p>Báo cáo <b>{Mailer.Esc(s.Name)}</b> ({Mailer.Esc(def.Title)}) của {Mailer.Esc(company)}, kỳ {ReportScheduleRules.PeriodLabel(s.Period).ToLowerInvariant()}:
                từ ngày {Day(from)} đến ngày {Day(to)} — {rows.ToString("N0", Vi)} dòng, tệp đính kèm.</p>
                <p style="color:#666">Gửi tự động theo lịch do {Mailer.Esc(owner)} lập trong phần mềm kế toán. Số liệu tại thời điểm gửi; muốn dừng nhận thư, liên hệ người lập.</p>
                """;
            var ext = file.Ext;
            var attach = new MailAttachment($"{file.FileName}.{ext}", file.Bytes, ext switch
            {
                "pdf" => "application/pdf", "zip" => "application/zip", _ => Excel.ContentType,
            });
            var errors = new List<string>();
            foreach (var to1 in s.Recipients)
            {
                try
                {
                    await Mailer.SendAsync(mconn, s.CompanyId, mail!, "report-schedule", to1, subject, html, ct, [attach]);
                    sentTo++;
                }
                catch (ErpException ex) { errors.Add(ex.Message); }
            }
            status = sentTo > 0 ? "sent" : "failed";
            if (errors.Count > 0) error = string.Join("; ", errors.Take(3)) + (errors.Count > 3 ? $" và {errors.Count - 3} lỗi khác" : "");
        }
        catch (ErpException ex) { status = "failed"; error = ex.Message; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Báo cáo hẹn giờ {Id} lỗi", s.Id);
            status = "failed"; error = "Lỗi máy chủ khi tạo / gửi báo cáo — xem Nhật ký lỗi hệ thống.";
        }
        return await Finish(s, manual, status, rows, sentTo, error, from, to);
    }

    private async Task<RunResult> Finish(Row s, bool manual, string status, int rows, int sentTo, string? error, DateTime from, DateTime to)
    {
        await using var conn = await db.OpenAsync();
        await conn.ExecuteAsync("""
            insert into report_schedule_runs (schedule_id, manual, status, period_from, period_to, rows, sent_to, error)
            values (@Id, @manual, @status, @from::date, @to::date, @rows, @sentTo, @error);
            update report_schedules set last_run_at = now(), last_status = @status, last_error = @error where id = @Id;
            delete from report_schedule_runs where schedule_id = @Id and id not in (select id from report_schedule_runs where schedule_id = @Id order by id desc limit 100);
            """, new { s.Id, manual, status, from, to, rows, sentTo, error });
        return new(status, rows, sentTo, error, from, to);
    }

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Day(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);

    /// <summary>Thân xuất của lần gửi: request đã lưu + từ ngày / đến ngày của kỳ, tiêu đề phụ, tên tệp.</summary>
    internal static JsonElement Body(string request, string name, string title, string format, DateTime from, DateTime to)
    {
        var node = JsonNode.Parse(request) as JsonObject ?? new JsonObject();
        var q = node["query"] as JsonObject ?? new JsonObject();
        q["from"] = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        q["to"] = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        node["query"] = q;
        node["format"] = format;
        node["title"] ??= title.ToUpperInvariant();
        var suffix = node["subtitle_suffix"]?.GetValue<string>() ?? "";
        node["subtitle"] = $"Từ ngày {Day(from)} đến ngày {Day(to)}{suffix}";
        node["file_name"] = $"{name} {from:yyyy-MM-dd}_{to:yyyy-MM-dd}";
        return JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();
    }

    private static JsonElement Body(Row s, EngineReport def, DateTime from, DateTime to) => Body(s.Request, s.Name, def.Title, s.Format, from, to);

    /// <summary>Người lập còn được xem + xuất báo cáo ở đơn vị không (null = được). Xét như khi chính người đó bấm xuất.</summary>
    public static async Task<string?> OwnerProblemAsync(IDbConnection conn, int companyId, int userId, string code)
    {
        var u = await conn.QuerySingleOrDefaultAsync<(bool Active, bool Admin, string[]? Perms)>("""
            select u.is_active, u.is_admin, r.permissions from users u left join roles r on r.id = u.role_id where u.id = @userId
            """, new { userId });
        if (u == default) return "Người lập lịch không còn";
        if (!u.Active) return "Tài khoản người lập lịch đã bị khoá";
        var okCompany = await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from companies c where c.id = @companyId and c.is_active
                          and (@admin or exists(select 1 from user_companies uc where uc.company_id = c.id and uc.user_id = @userId)))
            """, new { companyId, userId, admin = u.Admin });
        if (!okCompany) return "Người lập lịch không còn được vào đơn vị";
        if (!u.Admin)
        {
            var sc = await conn.QuerySingleAsync<(int[]? W, int[]? S, int[]? J)>(
                "select user_scope_ids(@companyId, @userId, 'warehouse'), user_scope_ids(@companyId, @userId, 'stat_code'), user_scope_ids(@companyId, @userId, 'job')",
                new { companyId, userId });
            if (new DataScope(sc.W, sc.S, sc.J).Restricted) return "Người lập lịch bị giới hạn phạm vi dữ liệu (báo cáo phân tích không dùng được)";
        }
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim("sub", userId.ToString()), new Claim("adm", u.Admin ? "1" : "0") }.Concat((u.Perms ?? []).Select(p => new Claim("perm", p))), "schedule"));
        if (!principal.HasPerm(Perm.ReportView)) return "Người lập lịch không còn quyền xem báo cáo";
        var def = ReportCatalog.Find(code);
        if (def is null) return null;
        var acc = (await ReportGate.AccessAsync(conn, companyId, userId, principal, [def]))[def.Code];
        if (!acc.CanView) return "Người lập lịch không còn được xem báo cáo này";
        if (!acc.CanExport) return "Báo cáo đã đặt chỉ xem (không được xuất) với người lập lịch";
        return null;
    }
}

public static class ReportScheduleEndpoints
{
    private sealed class ListRow
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string Owner { get; set; } = "";
        public string ReportCode { get; set; } = "";
        public string Name { get; set; } = "";
        public string Request { get; set; } = "{}";
        public string Period { get; set; } = "";
        public string Format { get; set; } = "xlsx";
        public string Frequency { get; set; } = "";
        public int? Weekday { get; set; }
        public int? MonthDay { get; set; }
        public int Hour { get; set; }
        public string[] Recipients { get; set; } = [];
        public bool Active { get; set; }
        public DateTime? NextRunAt { get; set; }
        public DateTime? LastRunAt { get; set; }
        public string? LastStatus { get; set; }
        public string? LastError { get; set; }
    }

    private sealed record RunRow(long Id, DateTime At, bool Manual, string Status, DateTime? PeriodFrom, DateTime? PeriodTo, int? Rows, int SentTo, string? Error);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/report-schedules").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        // Lịch của tôi (quản trị: ?all=true — mọi lịch của đơn vị). code = chỉ một báo cáo.
        g.MapGet("", async (HttpContext ctx, Db db, string? code, bool? all) =>
        {
            var everyone = all == true && ctx.User.IsAdmin();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<ListRow>("""
                select s.id as "Id", s.user_id as "UserId", coalesce(nullif(u.full_name, ''), u.username) as "Owner", s.report_code as "ReportCode", s.name as "Name",
                       s.request::text as "Request", s.period as "Period", s.format as "Format", s.frequency as "Frequency", s.weekday::int as "Weekday",
                       s.month_day::int as "MonthDay", s.hour::int as "Hour", s.recipients as "Recipients", s.active as "Active", s.next_run_at as "NextRunAt",
                       s.last_run_at as "LastRunAt", s.last_status as "LastStatus", s.last_error as "LastError"
                from report_schedules s join users u on u.id = s.user_id
                where s.company_id = @companyId and (@everyone or s.user_id = @userId) and (@code::text is null or s.report_code = @code)
                order by s.report_code, s.name, s.id
                """, new { companyId = ctx.CompanyId(), userId = ctx.UserId(), everyone, code = string.IsNullOrWhiteSpace(code) ? null : code });
            return Results.Ok(new
            {
                items = rows.Select(r => new
                {
                    id = r.Id, user_id = r.UserId, owner = r.Owner, report_code = r.ReportCode, report = ReportEngineSources.Find(r.ReportCode)?.Title ?? r.ReportCode,
                    name = r.Name, request = JsonDocument.Parse(r.Request).RootElement, period = r.Period, period_label = ReportScheduleRules.PeriodLabel(r.Period),
                    format = r.Format, frequency = r.Frequency, weekday = r.Weekday, month_day = r.MonthDay, hour = r.Hour, recipients = r.Recipients,
                    active = r.Active, next_run_at = r.NextRunAt, last_run_at = r.LastRunAt, last_status = r.LastStatus, last_error = r.LastError,
                    mine = r.UserId == ctx.UserId(),
                }),
                periods = ReportScheduleRules.Periods.Select(p => new { code = p.Code, label = p.Label }),
                frequencies = ReportScheduleRules.Frequencies.Select(f => new { code = f.Code, label = f.Label }),
            });
        });

        g.MapPost("", async (HttpContext ctx, Db db, ReportScheduleInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (def, spec, raw) = await CheckAsync(conn, ctx, input);
            var next = input.Active ? ReportScheduleService.NextRunUtc(spec, DateTime.UtcNow) : (DateTime?)null;
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into report_schedules (company_id, user_id, report_code, name, request, period, format, frequency, weekday, month_day, hour, recipients, active, next_run_at)
                values (@companyId, @userId, @code, @Name, @raw::jsonb, @Period, @Format, @Frequency, @Weekday, @MonthDay, @Hour, @Recipients, @active, @next)
                returning id
                """, new { companyId, userId = ctx.UserId(), code = def.Code, spec.Name, raw, spec.Period, spec.Format, spec.Frequency, spec.Weekday, spec.MonthDay,
                    spec.Hour, spec.Recipients, active = input.Active, next });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "create", "report_schedule", id, Describe(def, spec));
            return Results.Ok(new { id, next_run_at = next });
        });

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, ReportScheduleInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await OwnedAsync(conn, ctx, id);
            var (def, spec, raw) = await CheckAsync(conn, ctx, input);
            var next = input.Active ? ReportScheduleService.NextRunUtc(spec, DateTime.UtcNow) : (DateTime?)null;
            await conn.ExecuteAsync("""
                update report_schedules set report_code = @code, name = @Name, request = @raw::jsonb, period = @Period, format = @Format, frequency = @Frequency,
                    weekday = @Weekday, month_day = @MonthDay, hour = @Hour, recipients = @Recipients, active = @active, next_run_at = @next, updated_at = now()
                where id = @id
                """, new { id, code = def.Code, spec.Name, raw, spec.Period, spec.Format, spec.Frequency, spec.Weekday, spec.MonthDay, spec.Hour, spec.Recipients,
                    active = input.Active, next });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "report_schedule", id, Describe(def, spec) + (input.Active ? "" : " (tạm dừng)"));
            return Results.Ok(new { id, next_run_at = next });
        });

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var name = await OwnedAsync(conn, ctx, id);
            await conn.ExecuteAsync("delete from report_schedules where id = @id", new { id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "report_schedule", id, name);
            return Results.Ok(new { ok = true });
        });

        // Gửi ngay (thử lịch): dùng đúng quyền của người lập, không đổi lần gửi kế tiếp.
        g.MapPost("/{id:int}/run", async (HttpContext ctx, Db db, ReportScheduleService svc, int id) =>
        {
            await using (var conn = await db.OpenAsync()) await OwnedAsync(conn, ctx, id);
            var r = await svc.RunNowAsync(id, ctx.RequestAborted);
            return Results.Ok(new { status = r.Status, rows = r.Rows, sent_to = r.SentTo, error = r.Error, from = r.From, to = r.To });
        });

        g.MapGet("/{id:int}/runs", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await OwnedAsync(conn, ctx, id);
            var rows = await conn.QueryAsync<RunRow>("""
                select id as "Id", at as "At", manual as "Manual", status as "Status", period_from::timestamp as "PeriodFrom", period_to::timestamp as "PeriodTo",
                       rows as "Rows", sent_to as "SentTo", error as "Error"
                from report_schedule_runs where schedule_id = @id order by id desc limit 100
                """, new { id });
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, at = r.At, manual = r.Manual, status = r.Status, period_from = r.PeriodFrom, period_to = r.PeriodTo, rows = r.Rows, sent_to = r.SentTo, error = r.Error,
            }));
        });
    }

    private static string Describe(EngineReport def, ReportScheduleSpec s)
        => $"{def.Code}: {s.Name}, {s.Frequency}{(s.Weekday is { } w ? " thứ " + (w == 7 ? "CN" : (w + 1).ToString()) : "")}{(s.MonthDay is { } m ? " ngày " + m : "")} {s.Hour}h, "
           + $"kỳ {s.Period}, {s.Format}, gửi {string.Join(", ", s.Recipients)}";

    /// <summary>Lịch thuộc đơn vị đang làm việc và của người đang gọi (quản trị: mọi lịch). Trả tên lịch.</summary>
    private static async Task<string> OwnedAsync(IDbConnection conn, HttpContext ctx, int id)
    {
        var r = await conn.QuerySingleOrDefaultAsync<(int UserId, string Name)>(
            "select user_id, name from report_schedules where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
        if (r == default) throw new ErpException("Không có lịch gửi này.", 404);
        if (r.UserId != ctx.UserId() && !ctx.User.IsAdmin()) throw new ErpException("Chỉ người lập lịch (hoặc quản trị) được sửa / gửi / xoá lịch này.", 403);
        return r.Name;
    }

    /// <summary>Kiểm lịch: báo cáo có, người gọi xem + xuất được, tham số báo cáo hợp lệ (thử với kỳ của lần gửi kế tiếp), không so sánh với kỳ cố định.</summary>
    private static async Task<(EngineReport Def, ReportScheduleSpec Spec, string Raw)> CheckAsync(IDbConnection conn, HttpContext ctx, ReportScheduleInput i)
    {
        var def = ReportEngineSources.Find(i.ReportCode?.Trim() ?? "") ?? throw new ErpException("Không có báo cáo phân tích này.", 404);
        var spec = ReportScheduleRules.Validate(ReportScheduleService.Spec(i.Frequency ?? "", i.Weekday, i.MonthDay, i.Hour ?? -1, i.Period ?? "", i.Format ?? "xlsx",
            i.Name ?? "", i.Recipients ?? []));
        if (ReportCatalog.Find(def.Code) is { } cat)
        {
            var acc = (await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User, [cat]))[cat.Code];
            if (!acc.CanView || !acc.CanExport) throw new ErpException("Chỉ lập lịch gửi cho báo cáo bạn được xem và được xuất.", 403);
        }
        if (i.Request.ValueKind != JsonValueKind.Object) throw new ErpException("Thiếu điều kiện báo cáo.");
        var raw = i.Request.GetRawText();
        if (raw.Length > 50_000) throw new ErpException("Điều kiện báo cáo quá lớn.");
        if (i.Request.TryGetProperty("query", out var q) && q.TryGetProperty("compare", out var c) && c.ValueKind == JsonValueKind.String && c.GetString() == "custom")
            throw new ErpException("Lịch gửi không dùng được so sánh với kỳ tự chọn (ngày cố định) — chọn so sánh kỳ trước / cùng kỳ năm trước.");
        var (from, to) = ReportScheduleRules.Range(spec.Period, TodoDigest.VnNow(DateTime.UtcNow).Date);
        var body = ReportScheduleService.Body(raw, spec.Name, def.Title, spec.Format, from, to);
        ReportEngineEndpoints.ValidateArgs(def, ReportEngineEndpoints.BodyArgs(body));
        return (def, spec, raw);
    }
}
