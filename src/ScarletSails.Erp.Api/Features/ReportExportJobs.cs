using System.Collections.Concurrent;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Cấu hình xuất nền (197). ReportExport:Workers — số việc chạy đồng thời trên mỗi máy chủ (0 = tắt xuất nền, web xuất ngay như cũ);
/// KeepHours — giữ tệp đã xuất bao lâu; TimeoutMinutes — việc chạy quá lâu thì báo lỗi; MaxActivePerUser — số việc chờ / đang chạy tối đa của một người;
/// CsvMaxRows — số dòng tối đa của CSV liệt kê từng dòng (198); CsvZipAboveMB — CSV lớn hơn thì nén zip (0 = không nén);
/// PdfRowsPerFile — số dòng mỗi tệp PDF (199, tối đa Pdf.MaxRows); PdfMaxFiles — số tệp PDF tối đa một lần xuất.
/// </summary>
public sealed record ReportExportOptions(int Workers, int KeepHours, int TimeoutMinutes, int MaxActivePerUser, int CsvMaxRows = 5_000_000, int CsvZipAboveMb = 20,
    int PdfRowsPerFile = Pdf.MaxRows, int PdfMaxFiles = 50)
{
    public static ReportExportOptions From(IConfiguration cfg)
    {
        static int Int(IConfiguration c, string k, int def, int min, int max) => int.TryParse(c[k], out var v) && v >= min && v <= max ? v : def;
        return new(Int(cfg, "ReportExport:Workers", 1, 0, 8), Int(cfg, "ReportExport:KeepHours", 24, 1, 720),
            Int(cfg, "ReportExport:TimeoutMinutes", 30, 1, 1440), Int(cfg, "ReportExport:MaxActivePerUser", 3, 1, 50),
            Int(cfg, "ReportExport:CsvMaxRows", 5_000_000, 1, 100_000_000), Int(cfg, "ReportExport:CsvZipAboveMB", 20, 0, 4096),
            Int(cfg, "ReportExport:PdfRowsPerFile", Pdf.MaxRows, 100, Pdf.MaxRows), Int(cfg, "ReportExport:PdfMaxFiles", 50, 1, 500));
    }
}

/// <summary>Hàng chờ xuất nền: ghi việc vào report_exports (nhiều máy chủ cùng nhận việc bằng FOR UPDATE SKIP LOCKED) + đánh thức tác vụ nền trên máy này.</summary>
public sealed class ReportExportQueue(IConfiguration cfg)
{
    public ReportExportOptions Options { get; } = ReportExportOptions.From(cfg);
    public bool Enabled => Options.Workers > 0;

    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);
    private readonly ConcurrentDictionary<long, CancellationTokenSource> _running = new();

    public void Signal() => _signal.Release();
    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
    public void Track(long id, CancellationTokenSource cts) => _running[id] = cts;
    public void Untrack(long id) => _running.TryRemove(id, out _);
    /// <summary>Huỷ việc đang chạy trên máy chủ này (máy khác: việc tự bỏ kết quả khi xong vì trạng thái đã là cancelled).</summary>
    public void Cancel(long id) { if (_running.TryGetValue(id, out var c)) c.Cancel(); }

    public async Task<long> EnqueueAsync(Db db, EngineReport r, int companyId, int userId, JsonElement body)
    {
        if (!Enabled) throw new ErpException("Máy chủ chưa bật xuất nền (ReportExport:Workers = 0).");
        ReportEngineEndpoints.ValidateArgs(r, ReportEngineEndpoints.BodyArgs(body));
        var raw = body.GetRawText();
        if (raw.Length > 100_000) throw new ErpException("Yêu cầu xuất quá lớn.");
        var name = ReportExportRules.FileName(body.TryGetProperty("file_name", out var fn) && fn.ValueKind == JsonValueKind.String ? fn.GetString() : null, r.Title);
        var ext = ReportExportRules.Format(body);
        if (ext == "csv") ReportEngineCsv.CsvStyle.Parse(body.TryGetProperty("csv_style", out var cs) && cs.ValueKind == JsonValueKind.String ? cs.GetString() : null);
        await using var conn = await db.OpenAsync();
        var active = await conn.ExecuteScalarAsync<int>(
            "select count(*)::int from report_exports where user_id = @userId and status in ('queued', 'running')", new { userId });
        if (active >= Options.MaxActivePerUser)
            throw new ErpException($"Đang có {active} việc xuất nền chờ / đang chạy (tối đa {Options.MaxActivePerUser}) — đợi xong rồi xuất tiếp.", 429);
        var id = await conn.ExecuteScalarAsync<long>("""
            insert into report_exports (company_id, user_id, report_code, file_name, file_ext, request)
            values (@companyId, @userId, @code, @name, @ext, @raw::jsonb) returning id
            """, new { companyId, userId, code = r.Code, name, ext, raw });
        Signal();
        return id;
    }
}

/// <summary>Quy tắc thuần của xuất nền (unit test).</summary>
public static class ReportExportRules
{
    /// <summary>Tên tệp (không đuôi): theo file_name web gửi, không có thì tên báo cáo; bỏ ký tự không hợp lệ, tối đa 150 ký tự.</summary>
    public static string FileName(string? fileName, string title)
    {
        var src = string.IsNullOrWhiteSpace(fileName) ? title : fileName.Trim();
        var name = new string(src.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)).ToArray()).Trim();
        if (name.Length > 150) name = name[..150];
        return name.Length == 0 ? "bao-cao" : name;
    }

    /// <summary>Định dạng xuất trong thân yêu cầu: xlsx (mặc định) | csv | pdf.</summary>
    public static string Format(JsonElement body)
    {
        if (!body.TryGetProperty("format", out var f) || f.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "xlsx";
        return f.ValueKind == JsonValueKind.String && f.GetString() is "xlsx" or "csv" or "pdf" ? f.GetString()! : throw new ErpException("Định dạng xuất chỉ là xlsx, csv hoặc pdf.");
    }

    /// <summary>Chia <paramref name="total"/> dòng thành các phần liên tiếp tối đa <paramref name="perFile"/> dòng (0 dòng → một phần rỗng).</summary>
    public static List<(int Start, int Count)> Parts(int total, int perFile)
    {
        if (perFile < 1) throw new ArgumentOutOfRangeException(nameof(perFile));
        if (total <= 0) return [(0, 0)];
        var list = new List<(int, int)>();
        for (var s = 0; s < total; s += perFile) list.Add((s, Math.Min(perFile, total - s)));
        return list;
    }

    /// <summary>Tên tệp của phần i (0-based) trong n phần: "Tên - phần 03 của 12" (số phần đệm 0 để sắp đúng thứ tự).</summary>
    public static string PartName(string name, int i, int n) => $"{name} - phần {(i + 1).ToString().PadLeft(n.ToString().Length, '0')} của {n}";

    /// <summary>Tiêu đề phụ của phần: tiêu đề phụ gốc + "Phần i / n — dòng a – b / tổng" (+ ghi chú TỔNG CỘNG ở phần cuối).</summary>
    public static string PartSubtitle(string? subtitle, int i, int n, int start, int count, int total)
    {
        var vn = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
        var part = $"Phần {i + 1} / {n} — dòng {(start + 1).ToString("N0", vn)} – {(start + count).ToString("N0", vn)} / {total.ToString("N0", vn)}"
            + (i < n - 1 ? " (TỔNG CỘNG ở phần cuối)" : "");
        return string.IsNullOrWhiteSpace(subtitle) ? part : subtitle.Trim() + " · " + part;
    }

    public const string StaleMessage = "Máy chủ dừng hoặc quá thời gian khi đang xuất — hãy xuất lại.";
}

/// <summary>Tác vụ nền nhận việc xuất trong hàng chờ: chạy lại báo cáo (ReportEngineEndpoints.ExportAsync — cùng số liệu với xuất ngay), ghi tệp vào CSDL.</summary>
public sealed class ReportExportWorker(ReportExportQueue queue, Db db, ScrapeGuard guard, ILogger<ReportExportWorker> log) : BackgroundService
{
    private sealed record Claimed(long Id, int CompanyId, int UserId, string ReportCode, string Request, string FileExt);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!queue.Enabled) return;
        await Task.WhenAll(Enumerable.Range(0, queue.Options.Workers).Select(_ => LoopAsync(ct)));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!await RunOneAsync(ct)) await queue.WaitAsync(TimeSpan.FromSeconds(10), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "Hàng chờ xuất nền lỗi");
                try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { break; }
            }
        }
    }

    /// <summary>Nhận và chạy một việc; false = hàng chờ trống.</summary>
    public async Task<bool> RunOneAsync(CancellationToken ct)
    {
        Claimed? job;
        await using (var conn = await db.OpenAsync(ct))
            job = await conn.QuerySingleOrDefaultAsync<Claimed>("""
                update report_exports set status = 'running', started_at = now()
                where id = (select id from report_exports where status = 'queued' order by id for update skip locked limit 1)
                returning id as "Id", company_id as "CompanyId", user_id as "UserId", report_code as "ReportCode", request::text as "Request", file_ext as "FileExt"
                """);
        if (job is null) return false;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(queue.Options.TimeoutMinutes));
        queue.Track(job.Id, cts);
        try
        {
            var r = ReportEngineSources.Find(job.ReportCode) ?? throw new ErpException("Báo cáo không còn trong hệ thống.");
            using var doc = JsonDocument.Parse(job.Request);
            string? stamp;
            await using (var c0 = await db.OpenAsync(cts.Token)) stamp = await guard.StampAsync(c0, job.UserId);
            // Câu lệnh CSDL có giới hạn thời gian riêng; WaitAsync trả việc về khi quá hạn / bị huỷ để không giữ chỗ trong hàng chờ.
            var file = await (ReportExportRules.Format(doc.RootElement) switch
            {
                "csv" => ReportEngineEndpoints.ExportCsvAsync(db, r, job.CompanyId, doc.RootElement, queue.Options, cts.Token),
                // Dựng PDF tốn CPU, đồng bộ — chạy trên luồng riêng để huỷ / quá hạn trả việc về được.
                "pdf" => Task.Run(() => ReportEngineEndpoints.ExportPdfAsync(db, r, job.CompanyId, doc.RootElement, queue.Options, cts.Token, stamp), cts.Token),
                _ => ReportEngineEndpoints.ExportAsync(db, r, job.CompanyId, doc.RootElement, stamp),
            }).WaitAsync(cts.Token);
            await using var conn = await db.OpenAsync(CancellationToken.None);
            // Hạn mức xuất trong ngày (236): vượt → việc lỗi kèm thông báo, không lưu tệp.
            await guard.ConsumeExportAsync(conn, job.UserId, job.CompanyId, file.Rows, $"/report-engine · {job.ReportCode} (xuất nền {file.Ext})");
            await conn.ExecuteAsync("""
                update report_exports set status = 'done', content = @bytes, size_bytes = @size, rows_count = @rows, file_ext = @ext, finished_at = now()
                where id = @id and status = 'running'
                """, new { id = job.Id, bytes = file.Bytes, size = (long)file.Bytes.Length, rows = file.Rows, ext = file.Ext });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Máy chủ dừng: trả việc về hàng chờ để chạy lại khi máy chủ lên.
            await SetAsync(job.Id, "update report_exports set status = 'queued', started_at = null where id = @id and status = 'running'", null);
            throw;
        }
        catch (OperationCanceledException)
        {
            // Người dùng huỷ (trạng thái đã là cancelled — câu lệnh không đổi gì) hoặc quá thời gian.
            await SetAsync(job.Id, "update report_exports set status = 'error', error = @msg, finished_at = now() where id = @id and status = 'running'",
                $"Quá {queue.Options.TimeoutMinutes} phút chưa xuất xong — thu hẹp điều kiện rồi xuất lại.");
        }
        catch (ErpException ex)
        {
            await SetAsync(job.Id, "update report_exports set status = 'error', error = @msg, finished_at = now() where id = @id and status = 'running'", ex.Message);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Xuất nền báo cáo {Code} (việc {Id}) lỗi", job.ReportCode, job.Id);
            await SetAsync(job.Id, "update report_exports set status = 'error', error = @msg, finished_at = now() where id = @id and status = 'running'",
                "Lỗi máy chủ khi xuất — đã ghi nhật ký lỗi hệ thống.");
        }
        finally
        {
            queue.Untrack(job.Id);
        }
        return true;
    }

    private async Task SetAsync(long id, string sql, string? msg)
    {
        await using var conn = await db.OpenAsync(CancellationToken.None);
        await conn.ExecuteAsync(sql, new { id, msg });
    }

    /// <summary>Tác vụ dọn (JobRegistry "report-export-purge"): việc đang chạy quá thời gian → lỗi; việc đã xong / lỗi / huỷ / chờ quá hạn giữ → xoá cả tệp.</summary>
    public static async Task<JobResult> PurgeAsync(Db db, ReportExportOptions o, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var stale = await conn.ExecuteAsync("""
            update report_exports set status = 'error', error = @msg, finished_at = now()
            where status = 'running' and started_at < now() - make_interval(mins => @timeout)
            """, new { msg = ReportExportRules.StaleMessage, timeout = o.TimeoutMinutes + 5 });
        var gone = await conn.ExecuteAsync("""
            delete from report_exports where status <> 'running' and coalesce(finished_at, created_at) < now() - make_interval(hours => @keep)
            """, new { keep = o.KeepHours });
        var msg = string.Join("; ", new[] { stale > 0 ? $"{stale} việc quá thời gian" : null, gone > 0 ? $"đã xoá {gone} tệp hết hạn" : null }.OfType<string>());
        return new(stale + gone, msg.Length > 0 ? msg : null);
    }
}

/// <summary>Danh sách / tải / huỷ tệp xuất nền của chính người dùng trong đơn vị đang chọn.</summary>
public static class ReportExportEndpoints
{
    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/exports", async (HttpContext ctx, Db db, ReportExportQueue queue) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<(long Id, string ReportCode, string FileName, string Status, int? Rows, long? Size, string? Error,
                DateTime CreatedAt, DateTime? StartedAt, DateTime? FinishedAt, string Ext, string Format)>("""
                select id, report_code, file_name, status, rows_count, size_bytes, error, created_at, started_at, finished_at, file_ext,
                       coalesce(request->>'format', 'xlsx') as format
                from report_exports where user_id = @userId and company_id = @companyId order by id desc limit 50
                """, new { userId = ctx.UserId(), companyId = ctx.CompanyId() });
            var keep = TimeSpan.FromHours(queue.Options.KeepHours);
            return Results.Ok(new
            {
                enabled = queue.Enabled, keep_hours = queue.Options.KeepHours,
                items = rows.Select(x => new
                {
                    id = x.Id, report_code = x.ReportCode, report_title = ReportEngineSources.Find(x.ReportCode)?.Title ?? x.ReportCode, file_name = x.FileName + "." + x.Ext, format = x.Format,
                    status = x.Status, rows = x.Rows, size = x.Size, error = x.Error, created_at = x.CreatedAt, started_at = x.StartedAt, finished_at = x.FinishedAt,
                    expires_at = (x.FinishedAt ?? x.CreatedAt) + keep,
                }),
            });
        });

        g.MapGet("/exports/{id:long}/file", async (long id, HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var row = await conn.QuerySingleOrDefaultAsync<(string ReportCode, string FileName, string Status, byte[]? Content, string Ext)>("""
                select report_code, file_name, status, content, file_ext from report_exports where id = @id and user_id = @userId and company_id = @companyId
                """, new { id, userId = ctx.UserId(), companyId = ctx.CompanyId() });
            if (row.ReportCode is null) throw new ErpException("Không có tệp xuất này (có thể đã hết hạn và bị xoá).", 404);
            if (row.Status != "done" || row.Content is null) throw new ErpException("Tệp chưa xuất xong.", 409);
            // Quyền xuất xét lại lúc tải: báo cáo bị tắt / bỏ quyền xuất sau khi đưa vào hàng chờ thì không tải được.
            var def = ReportCatalog.Find(row.ReportCode) ?? throw new ErpException("Báo cáo không còn trong hệ thống.", 404);
            var acc = (await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User, [def]))[def.Code];
            if (!acc.CanView || !acc.CanExport)
                return Results.Json(new { message = ReportAccessRules.DeniedMessage(acc, true), code = "report_denied" }, statusCode: 403);
            return Results.File(row.Content, ReportEngineCsv.ContentTypeOf(row.Ext), row.FileName + "." + row.Ext);
        });

        g.MapDelete("/exports/{id:long}", async (long id, HttpContext ctx, Db db, ReportExportQueue queue) =>
        {
            await using var conn = await db.OpenAsync();
            var p = new { id, userId = ctx.UserId(), companyId = ctx.CompanyId() };
            if (await conn.ExecuteAsync("""
                    update report_exports set status = 'cancelled', finished_at = now() where id = @id and user_id = @userId and company_id = @companyId
                      and status in ('queued', 'running')
                    """, p) > 0)
            {
                queue.Cancel(id);
                return Results.Ok(new { id, status = "cancelled" });
            }
            if (await conn.ExecuteAsync("delete from report_exports where id = @id and user_id = @userId and company_id = @companyId", p) == 0)
                throw new ErpException("Không có tệp xuất này.", 404);
            return Results.Ok(new { id, status = "deleted" });
        });
    }
}
