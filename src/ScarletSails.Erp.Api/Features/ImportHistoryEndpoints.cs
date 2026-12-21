using System.Data;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Options;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Ghi lịch sử của một điểm nhập: gắn vào endpoint bằng <see cref="ImportCapture.RecordImport"/>.</summary>
public sealed record ImportCaptureSpec(string? Source, ImportShape Shape, string? DocKind, bool? FixedApply, bool AlwaysStorePreview);

/// <summary>
/// Lịch sử nhập dữ liệu (194). Bộ lọc endpoint đo thời gian, đọc kết quả trả về (hoặc lỗi), ghi import_runs + chứng từ tạo ra + tệp gốc.
/// Ghi lịch sử hỏng chỉ ghi cảnh báo, không làm hỏng lần nhập. Lần lỗi hệ thống ghi sau khi trả lời (lấy được mã lỗi).
/// </summary>
public static class ImportCapture
{
    private const string FilesKey = "import.files";
    internal const string ErrorRefKey = "error_ref";

    /// <summary>Tệp thật sự đã đọc khi không lấy được từ form (vd gói gửi từng phần ghép lại).</summary>
    public static void SetFiles(HttpContext ctx, IEnumerable<(string Name, byte[] Content)> files) => ctx.Items[FilesKey] = files.ToList();

    public static RouteHandlerBuilder RecordImport(this RouteHandlerBuilder b, string? source, ImportShape shape, string? docKind = null,
        bool? fixedApply = null, bool alwaysStorePreview = false)
    {
        var spec = new ImportCaptureSpec(source, shape, docKind, fixedApply, alwaysStorePreview);
        return b.AddEndpointFilter(async (fc, next) =>
        {
            var ctx = fc.HttpContext;
            var svc = ctx.RequestServices.GetRequiredService<ImportHistoryService>();
            var sw = Stopwatch.StartNew();
            var started = DateTime.UtcNow;
            object? result;
            try
            {
                result = await next(fc);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ctx.RequestAborted.IsCancellationRequested))
            {
                await svc.RecordFailureAsync(ctx, spec, ex, started, sw);
                throw;
            }
            await svc.RecordSuccessAsync(ctx, spec, result, started, sw);
            return result;
        });
    }

    internal static async Task<List<(string Name, byte[] Content)>> FilesAsync(HttpContext ctx)
    {
        if (ctx.Items.TryGetValue(FilesKey, out var v) && v is List<(string, byte[])> set) return set;
        var list = new List<(string, byte[])>();
        if (!ctx.Request.HasFormContentType) return list;
        var form = await ctx.Request.ReadFormAsync();
        foreach (var f in form.Files)
        {
            await using var s = f.OpenReadStream();
            using var ms = new MemoryStream((int)Math.Min(f.Length, int.MaxValue));
            await s.CopyToAsync(ms);
            list.Add((AttachmentRules.SafeName(f.FileName), ms.ToArray()));
        }
        return list;
    }
}

public sealed record ImportRunRow
{
    public long Id { get; init; }
    public int CompanyId { get; init; }
    public int? UserId { get; init; }
    public string Source { get; init; } = "";
    public string Mode { get; init; } = "";
    public string Status { get; init; } = "";
    public DateTime StartedAt { get; init; }
    public string? FileName { get; init; }
    public int FileCount { get; init; }
    public string? FileSha256 { get; init; }
    public string? FileStorage { get; init; }
    public DateTime? FileDeletedAt { get; init; }
    public DateTime? UndoneAt { get; init; }
}

public sealed class ImportHistoryService(Db db, AttachmentStore store, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
    ILogger<ImportHistoryService> logger)
{
    public static Task<ImportSettings> SettingsAsync(IDbConnection conn)
        => conn.QuerySingleAsync<ImportSettings>($"select {ImportSettings.SelectColumns} from import_settings where id = 1");

    private sealed record Pending(int CompanyId, int UserId, string Source, ImportShape Shape, ImportSummary Summary, int HttpStatus, string? ErrorRef,
        DateTime Started, int DurationMs, List<(string Name, byte[] Content)> Files, string Options, string? Ip, bool AlwaysStorePreview, long? ParentRun);

    // ---- ghi ----

    internal async Task RecordSuccessAsync(HttpContext ctx, ImportCaptureSpec spec, object? result, DateTime started, Stopwatch sw)
    {
        try
        {
            var (status, value) = result switch
            {
                IValueHttpResult v when result is IStatusCodeHttpResult sc => (sc.StatusCode ?? 200, v.Value),
                IValueHttpResult v => (200, v.Value),
                IStatusCodeHttpResult sc => (sc.StatusCode ?? 200, null),
                _ => (200, result),
            };
            var el = value is null ? default : JsonSerializer.SerializeToElement(value, value.GetType(), json.Value.SerializerOptions);
            var source = SourceOf(ctx, spec);
            var summary = ImportHistoryRules.Summarize(spec.Shape, el, ApplyRequested(ctx, spec), spec.DocKind ?? ImportHistoryRules.Source(source).DocKind);
            var p = new Pending(ctx.CompanyId(), ctx.UserId(), source, spec.Shape, summary, status, null, started, (int)sw.ElapsedMilliseconds,
                spec.Shape == ImportShape.XmlCreate ? [] : await ImportCapture.FilesAsync(ctx), OptionsOf(ctx), Ip(ctx), spec.AlwaysStorePreview,
                ParentRun(ctx));
            var id = await SaveAsync(p);
            if (id is long rid && !ctx.Response.HasStarted) ctx.Response.Headers[ImportHistoryRules.RunHeader] = rid.ToString();
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Không ghi được lịch sử nhập {Path}", ctx.Request.Path);
        }
    }

    internal async Task RecordFailureAsync(HttpContext ctx, ImportCaptureSpec spec, Exception ex, DateTime started, Stopwatch sw)
    {
        try
        {
            var (status, message) = Describe(ex);
            var source = SourceOf(ctx, spec);
            var files = spec.Shape == ImportShape.XmlCreate ? [] : await ImportCapture.FilesAsync(ctx);
            var basis = new Pending(ctx.CompanyId(), ctx.UserId(), source, spec.Shape, ImportHistoryRules.Failed(ApplyRequested(ctx, spec), message), status, null,
                started, (int)sw.ElapsedMilliseconds, files, OptionsOf(ctx), Ip(ctx), spec.AlwaysStorePreview, ParentRun(ctx));
            if (status < 500)
            {
                await SaveAsync(basis);
                return;
            }
            // Lỗi hệ thống: ErrorMiddleware gán mã lỗi sau khi bộ lọc ném lại — ghi khi đã trả lời xong.
            ctx.Response.OnCompleted(async () =>
            {
                try
                {
                    var r = ctx.Items.TryGetValue(ImportCapture.ErrorRefKey, out var v) ? v as string : null;
                    await SaveAsync(basis with { ErrorRef = r, Summary = basis.Summary with
                    {
                        Message = r is null ? basis.Summary.Message : $"Lỗi hệ thống (mã lỗi {r})."
                    } });
                }
                catch (Exception e) { logger.LogWarning(e, "Không ghi được lịch sử nhập lỗi {Path}", ctx.Request.Path); }
            });
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Không ghi được lịch sử nhập {Path}", ctx.Request.Path);
        }
    }

    private static (int Status, string Message) Describe(Exception ex) => ex switch
    {
        ErpException e => (e.Status, e.Message),
        PostgresException { SqlState: "ER001" } p => (400, p.MessageText),
        PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } => (409, "Mã hoặc số chứng từ đã tồn tại."),
        PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } => (409, "Dữ liệu đang được sử dụng ở nơi khác nên không thể xoá hoặc đổi."),
        BadHttpRequestException b => (b.StatusCode, "Dữ liệu gửi lên không hợp lệ: " + b.Message),
        _ => (500, "Lỗi hệ thống."),
    };

    private static string SourceOf(HttpContext ctx, ImportCaptureSpec spec)
        => spec.Source ?? ImportHistoryRules.CatalogPrefix + (ctx.Request.RouteValues.TryGetValue("kind", out var k) ? k?.ToString() : "?");

    private static bool ApplyRequested(HttpContext ctx, ImportCaptureSpec spec)
        => spec.FixedApply ?? string.Equals(ctx.Request.Query["apply"], "true", StringComparison.OrdinalIgnoreCase);

    private static string OptionsOf(HttpContext ctx)
        => JsonSerializer.Serialize(ctx.Request.Query.Where(q => q.Key.Length <= 40).Take(20).ToDictionary(q => q.Key, q => q.Value.ToString()));

    private static string? Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString();

    private static long? ParentRun(HttpContext ctx)
        => long.TryParse(ctx.Request.Headers[ImportHistoryRules.RunHeader].ToString(), out var id) && id > 0 ? id : null;

    private async Task<long?> SaveAsync(Pending p)
    {
        await using var conn = await db.OpenAsync();
        if (p.Shape == ImportShape.XmlCreate && p.ParentRun is long parent && await AttachAsync(conn, parent, p)) return parent;

        var settings = await SettingsAsync(conn);
        var files = p.Files;
        var size = files.Sum(f => (long)f.Content.Length);
        string? name = files.Count switch
        {
            0 => null,
            1 => files[0].Name,
            _ => Trim($"{files.Count} tệp: {string.Join(", ", files.Select(f => f.Name))}", 500),
        };
        var (keep, note) = ImportHistoryRules.ShouldStore(p.Summary.Mode, p.Summary.Status, size, settings, p.AlwaysStorePreview);
        byte[]? content = null;
        string? sha = null;
        if (files.Count > 0 && size <= (long)settings.MaxStoreMb * 1024 * 1024)
        {
            content = files.Count == 1 ? files[0].Content : Zip(files);
            sha = AttachmentRules.Sha256(content);
        }
        var storage = keep && content is not null ? store.Mode : null;
        if (storage is "disk" or "s3") await store.WriteFileAsync(p.CompanyId, sha!, content!);

        await using var tx = await conn.BeginTransactionAsync();
        var id = await conn.ExecuteScalarAsync<long>("""
            insert into import_runs(company_id, user_id, source, mode, status, http_status, message, error_ref, total_rows, created_count, updated_count,
                error_count, warning_count, errors, options, started_at, duration_ms, file_name, file_count, file_size, file_sha256, file_storage, file_note, ip)
            values (@CompanyId, @UserId, @Source, @Mode, @Status, @HttpStatus, @Message, @ErrorRef, @Total, @Created, @Updated, @Errors, @Warnings,
                cast(@Issues as jsonb), cast(@Options as jsonb), @Started, @DurationMs, @name, @count, @size, @sha, @storage, @note, @Ip)
            returning id
            """, new
        {
            p.CompanyId, p.UserId, p.Source, p.Summary.Mode, p.Summary.Status, p.HttpStatus, Message = Trim(p.Summary.Message, 2000), p.ErrorRef,
            p.Summary.Total, p.Summary.Created, p.Summary.Updated, p.Summary.Errors, p.Summary.Warnings, Issues = IssuesJson(p.Summary.Issues),
            p.Options, p.Started, p.DurationMs, name, count = files.Count, size, sha, storage, note = storage is null ? note : null, Ip = Trim(p.Ip, 64),
        }, tx);
        if (storage == "db")
            await conn.ExecuteAsync("insert into import_run_data(run_id, content) values (@id, @content)", new { id, content }, tx);
        await AddDocsAsync(conn, tx, id, p.CompanyId, p.Summary.Docs);
        await tx.CommitAsync();
        return id;
    }

    /// <summary>Lập chứng từ từ hoá đơn XML đã đọc: gắn vào lần đọc tệp (cùng người, cùng đơn vị, cùng nguồn, trong 2 ngày).</summary>
    private static async Task<bool> AttachAsync(NpgsqlConnection conn, long parent, Pending p)
    {
        await using var tx = await conn.BeginTransactionAsync();
        var ok = await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from import_runs where id = @parent and company_id = @CompanyId and user_id = @UserId and source = @Source
                          and started_at > now() - interval '2 days' and undone_at is null)
            """, new { parent, p.CompanyId, p.UserId, p.Source }, tx);
        if (!ok) return false;
        await conn.ExecuteAsync("select 1 from import_runs where id = @parent for update", new { parent }, tx);
        var failed = p.Summary.Status == "failed";
        var issues = failed ? [new ImportIssue(null, null, p.Summary.Message ?? "Lỗi")] : p.Summary.Issues;
        await conn.ExecuteAsync("""
            update import_runs set
                mode = case when @made > 0 then 'apply' else mode end,
                created_count = created_count + @made,
                error_count = error_count + @failedCount,
                warning_count = warning_count + @warns,
                errors = case when jsonb_array_length(errors) >= 500 then errors
                              else errors || coalesce((select jsonb_agg(e) from (select e from jsonb_array_elements(cast(@issues as jsonb)) e limit 500) x), '[]') end,
                status = case when @failedCount > 0 and status = 'ok' then 'partial' else status end,
                message = case when @made > 0 then 'Đã lập ' || (created_count + @made) || ' chứng từ.' else message end,
                duration_ms = duration_ms + @DurationMs
            where id = @parent
            """, new
        {
            parent, made = p.Summary.Docs.Count, failedCount = failed ? 1 : 0, warns = failed ? 0 : p.Summary.Warnings, issues = IssuesJson(issues), p.DurationMs,
        }, tx);
        await AddDocsAsync(conn, tx, parent, p.CompanyId, p.Summary.Docs);
        await tx.CommitAsync();
        return true;
    }

    private static async Task AddDocsAsync(IDbConnection conn, IDbTransaction tx, long runId, int companyId, IReadOnlyList<ImportDoc> docs)
    {
        foreach (var d in docs)
        {
            var fp = await FingerprintAsync(conn, tx, companyId, d.Kind, d.Id);
            var no = d.No ?? (d.Kind == ImportHistoryRules.KindStatement
                ? await conn.ExecuteScalarAsync<string?>("select coalesce(file_name, 'Sao kê ' || id) from bank_statements where id = @Id", new { d.Id }, tx)
                : null);
            await conn.ExecuteAsync("""
                insert into import_run_docs(run_id, doc_kind, doc_id, doc_no, fingerprint) values (@runId, @Kind, @Id, @no, @fp)
                on conflict (run_id, doc_kind, doc_id) do nothing
                """, new { runId, d.Kind, d.Id, no, fp }, tx);
        }
    }

    /// <summary>Dấu trạng thái chứng từ: đổi khi sửa, ghi / bỏ ghi sổ, đổi dòng, đối chiếu thêm (sao kê), bỏ qua / ghi chú (hoá đơn đầu vào). Trống = không còn.</summary>
    internal static Task<string?> FingerprintAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string kind, long id) => kind switch
    {
        ImportHistoryRules.KindVoucher or ImportHistoryRules.KindTrade => conn.ExecuteScalarAsync<string?>("""
            select md5(concat_ws('|', v.updated_at, v.updated_by, v.status, v.posted_at, v.total_amount_vnd,
                       (select count(*) from voucher_lines l where l.voucher_id = v.id),
                       (select coalesce(sum(l.amount), 0) from voucher_lines l where l.voucher_id = v.id)))
            from vouchers v where v.id = @id and v.company_id = @companyId
            """, new { id, companyId }, tx),
        ImportHistoryRules.KindStatement => conn.ExecuteScalarAsync<string?>("""
            select md5(concat_ws('|', s.opening_balance, s.closing_balance,
                       (select string_agg(l.line_no || ':' || coalesce(l.voucher_id::text, '') || ':' || coalesce(l.match_kind, ''), ',' order by l.line_no)
                        from bank_statement_lines l where l.statement_id = s.id)))
            from bank_statements s where s.id = @id and s.company_id = @companyId
            """, new { id, companyId }, tx),
        ImportHistoryRules.KindInputInvoice => conn.ExecuteScalarAsync<string?>(
            "select md5(concat_ws('|', ignored, note)) from input_invoices where id = @id and company_id = @companyId", new { id, companyId }, tx),
        _ => Task.FromResult<string?>(null),
    };

    private static string IssuesJson(IReadOnlyList<ImportIssue> issues)
        => JsonSerializer.Serialize(issues.Take(ImportHistoryRules.MaxIssues).Select(i => new { row = i.Row, key = i.Key, message = Trim(i.Message, 1000), level = i.Level }));

    private static byte[] Zip(List<(string Name, byte[] Content)> files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, content) in files)
            {
                var n = name;
                for (var k = 2; !used.Add(n); k++) n = $"{Path.GetFileNameWithoutExtension(name)} ({k}){Path.GetExtension(name)}";
                var e = zip.CreateEntry(n, CompressionLevel.Fastest);
                using var s = e.Open();
                s.Write(content);
            }
        }
        return ms.ToArray();
    }

    private static string? Trim(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    // ---- đọc tệp ----

    public async Task<(byte[] Content, string Name, string Type)> FileAsync(IDbConnection conn, ImportRunRow r)
    {
        if (r.FileStorage is null) throw new ErpException("Lần nhập này không lưu tệp gốc.", 404);
        if (r.FileDeletedAt is not null) throw new ErpException($"Tệp gốc đã tự xoá ngày {r.FileDeletedAt.Value.ToLocalTime():dd'/'MM'/'yyyy} (hết thời gian giữ).", 410);
        var bytes = r.FileStorage == "db"
            ? await conn.QuerySingleOrDefaultAsync<byte[]>("select content from import_run_data where run_id = @Id", new { r.Id })
              ?? throw new ErpException("Không còn nội dung tệp gốc.", 404)
            : await store.ReadAsync(conn, 0, r.CompanyId, r.FileStorage, r.FileSha256!);
        if (r.FileCount > 1) return (bytes, $"nhap-{r.Id}.zip", "application/zip");
        var name = string.IsNullOrWhiteSpace(r.FileName) ? $"nhap-{r.Id}" : r.FileName!;
        return (bytes, name, "application/octet-stream");
    }

    // ---- dọn ----

    /// <summary>Tệp gốc quá file_retention_days: đánh dấu đã xoá (CSDL: xoá nội dung; thư mục / S3: tác vụ Dọn tệp đính kèm xoá tệp không còn dùng). Lịch sử quá run_retention_days: xoá dòng.</summary>
    public async Task<JobResult> PurgeAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var s = await SettingsAsync(conn);
        var files = 0;
        while (!ct.IsCancellationRequested)
        {
            await using var tx = await conn.BeginTransactionAsync(ct);
            var ids = (await conn.QueryAsync<long>("""
                select id from import_runs where file_storage is not null and file_deleted_at is null
                  and started_at < now() - make_interval(days => @FileRetentionDays) order by id limit 500 for update skip locked
                """, new { s.FileRetentionDays }, tx)).ToArray();
            if (ids.Length == 0) break;
            await conn.ExecuteAsync("delete from import_run_data where run_id = any(@ids)", new { ids }, tx);
            await conn.ExecuteAsync("update import_runs set file_deleted_at = now() where id = any(@ids)", new { ids }, tx);
            await tx.CommitAsync(ct);
            files += ids.Length;
        }
        var runs = 0;
        if (s.RunRetentionDays is int days)
            runs = await conn.ExecuteAsync("delete from import_runs where started_at < now() - make_interval(days => @days)", new { days });
        var msg = new List<string>();
        if (files > 0) msg.Add($"xoá {files} tệp gốc hết hạn");
        if (runs > 0) msg.Add($"xoá {runs} dòng lịch sử quá hạn");
        return new(files + runs, msg.Count > 0 ? "Đã " + string.Join(", ", msg) + "." : null);
    }
}

/// <summary>Hoàn tác lần nhập: xoá chứng từ / sao kê / hoá đơn đầu vào đã tạo qua đúng luồng xoá thường; đã sửa / đang dùng thì bỏ qua, báo lại.</summary>
public static class ImportUndo
{
    public sealed record Outcome(int Deleted, int Skipped, int Gone, string Summary);

    public static async Task<Outcome> RunAsync(HttpContext ctx, Db db, long runId)
    {
        var companyId = ctx.CompanyId();
        var userId = ctx.UserId();
        await using var conn = await db.OpenAsync();
        var run = await ImportHistoryEndpoints.LoadAsync(ctx, conn, runId);
        var info = ImportHistoryRules.Source(run.Source);
        if (info.DocKind is null) throw new ErpException("Loại nhập này (danh mục / số dư đầu kỳ) không hoàn tác được — sửa / xoá trực tiếp ở danh mục.");
        var docs = (await conn.QueryAsync<(long Id, string Kind, long DocId, string? No, string? Fp)>("""
            select id, doc_kind, doc_id, doc_no, fingerprint from import_run_docs
            where run_id = @runId and (undo_status is null or undo_status = 'skipped') order by id desc
            """, new { runId })).ToList();
        if (docs.Count == 0)
            throw new ErpException(run.UndoneAt is null ? "Lần nhập này không tạo chứng từ nào để hoàn tác." : "Lần nhập này đã hoàn tác hết.");
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('import-undo'), @id)", new { id = (int)(runId % int.MaxValue) }))
            throw new ErpException("Đang hoàn tác lần nhập này ở phiên khác — đợi xong rồi xem lại.", 409);
        try
        {
            int deleted = 0, skipped = 0, gone = 0;
            foreach (var d in docs)
            {
                string status;
                string? note = null;
                var now = await ImportHistoryService.FingerprintAsync(conn, null, companyId, d.Kind, d.DocId);
                if (now is null) { status = "gone"; note = "Không còn (đã xoá trước đó)."; gone++; }
                else if (d.Fp is not null && now != d.Fp)
                {
                    status = "skipped";
                    note = d.Kind switch
                    {
                        ImportHistoryRules.KindStatement => "Sao kê đã đối chiếu / lập chứng từ thêm sau khi nhập — xoá tay nếu chắc chắn.",
                        ImportHistoryRules.KindInputInvoice => "Hoá đơn đã được đánh dấu bỏ qua / ghi chú sau khi nhập.",
                        _ => "Chứng từ đã sửa / ghi sổ lại sau khi nhập — xoá tay nếu chắc chắn.",
                    };
                    skipped++;
                }
                else
                {
                    try
                    {
                        await DeleteAsync(ctx, conn, companyId, userId, d.Kind, d.DocId);
                        status = "deleted";
                        deleted++;
                    }
                    catch (ErpException e) { status = "skipped"; note = e.Message; skipped++; }
                    catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                    { status = "skipped"; note = "Đang được dùng ở chứng từ / nghiệp vụ khác (thanh toán, đối trừ, phân bổ…)."; skipped++; }
                    catch (PostgresException e) when (e.SqlState is "ER001" or PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.RaiseException)
                    { status = "skipped"; note = e.MessageText; skipped++; }
                }
                await conn.ExecuteAsync("update import_run_docs set undo_status = @status, undo_note = @note where id = @Id", new { status, note, d.Id });
            }
            var parts = new List<string> { $"đã xoá {deleted}" };
            if (skipped > 0) parts.Add($"bỏ qua {skipped} (đã sửa / đang dùng / kỳ đã khoá — xem từng dòng)");
            if (gone > 0) parts.Add($"{gone} không còn");
            var summary = "Hoàn tác: " + string.Join(", ", parts) + ".";
            await conn.ExecuteAsync("update import_runs set undone_at = now(), undone_by = @userId, undo_summary = @summary where id = @runId",
                new { userId, summary, runId });
            await Audit.WriteAsync(conn, null, companyId, userId, "undo", "import_run", runId, $"{info.Label}: {summary}");
            return new(deleted, skipped, gone, summary);
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('import-undo'), @id)", new { id = (int)(runId % int.MaxValue) });
        }
    }

    private static async Task DeleteAsync(HttpContext ctx, NpgsqlConnection conn, int companyId, int userId,
        string kind, long id)
    {
        switch (kind)
        {
            // Xoá trên chính kết nối đang giữ khoá hoàn tác (cùng kiểm tra như bấm Xoá) — không mở kết nối thứ hai.
            case ImportHistoryRules.KindVoucher:
            {
                await DataScopeGuard.VoucherAsync(ctx, conn, id);
                await using var tx = await conn.BeginTransactionAsync();
                await VoucherService.DeleteInTxAsync(conn, tx, companyId, userId, id);
                await tx.CommitAsync();
                break;
            }
            case ImportHistoryRules.KindTrade:
            {
                await DataScopeGuard.VoucherAsync(ctx, conn, id);
                await using var tx = await conn.BeginTransactionAsync();
                await TradeService.DeleteManualInTxAsync(conn, tx, companyId, userId, id);
                await tx.CommitAsync();
                break;
            }
            case ImportHistoryRules.KindStatement:
            {
                await using var tx = await conn.BeginTransactionAsync();
                var n = await conn.ExecuteAsync("delete from bank_statements where id = @id and company_id = @companyId", new { id, companyId }, tx);
                if (n == 0) throw new ErpException("Không tìm thấy sao kê.", 404);
                await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "bank-statement", id, "Hoàn tác lần nhập sao kê (chứng từ đã lập giữ nguyên)");
                await tx.CommitAsync();
                break;
            }
            case ImportHistoryRules.KindInputInvoice:
            {
                await using var tx = await conn.BeginTransactionAsync();
                var n = await conn.ExecuteAsync("delete from input_invoices where id = @id and company_id = @companyId", new { id, companyId }, tx);
                if (n == 0) throw new ErpException("Không tìm thấy hoá đơn.", 404);
                await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "input_invoices", id, "Hoàn tác lần tải hoá đơn đầu vào");
                await tx.CommitAsync();
                break;
            }
            default:
                throw new ErpException("Không hoàn tác được loại chứng từ này.");
        }
    }
}

public static class ImportHistoryEndpoints
{
    private const string ListCols = """
        r.id, r.company_id, r.user_id, u.username, u.full_name as user_name, r.source, r.mode, r.status, r.http_status, r.message, r.error_ref,
        r.total_rows, r.created_count, r.updated_count, r.error_count, r.warning_count, r.started_at, r.duration_ms,
        r.file_name, r.file_count, r.file_size, r.file_sha256, r.file_storage is not null as file_stored, r.file_note, r.file_deleted_at,
        r.undone_at, r.undo_summary, (select count(*)::int from import_run_docs d where d.run_id = r.id) as docs
        """;

    private static bool IsAdmin(HttpContext ctx) => ctx.User.HasPerm(Perm.SysAdmin);

    /// <summary>Lần nhập của đơn vị đang làm việc; người không phải quản trị chỉ thấy lần nhập của mình (khác → 404).</summary>
    internal static async Task<ImportRunRow> LoadAsync(HttpContext ctx, IDbConnection conn, long id)
    {
        var r = await conn.QuerySingleOrDefaultAsync<ImportRunRow>("""
            select id as "Id", company_id as "CompanyId", user_id as "UserId", source as "Source", mode as "Mode", status as "Status", started_at as "StartedAt",
                   file_name as "FileName", file_count as "FileCount", file_sha256 as "FileSha256", file_storage as "FileStorage",
                   file_deleted_at as "FileDeletedAt", undone_at as "UndoneAt"
            from import_runs where id = @id and company_id = @companyId
            """, new { id, companyId = ctx.CompanyId() });
        if (r is null || (r.UserId != ctx.UserId() && !IsAdmin(ctx))) throw new ErpException("Không tìm thấy lần nhập.", 404);
        return r;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/import-history").RequireAuthorization().CompanyScope().ScopeAware();

        // all=true: tất cả người dùng (chỉ quản trị); mặc định: của chính mình. source: mã nguồn, nhiều mã cách dấu phẩy, "import:*" = mọi loại danh mục.
        g.MapGet("", async (HttpContext ctx, Db db, string? source, string? mode, string? status, int? user, DateTime? from, DateTime? to, string? q,
            bool? all, int? page, int? size) =>
        {
            var everyone = all == true;
            if (everyone && !IsAdmin(ctx)) throw new ErpException("Chỉ quản trị xem lịch sử nhập của mọi người.", 403);
            var sources = (source ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToArray();
            var exact = sources.Where(s => s != "import:*").ToArray();
            var anyCatalog = sources.Contains("import:*");
            var sz = Math.Clamp(size ?? 50, 1, 200);
            var pg = Math.Max(page ?? 1, 1);
            var where = new StringBuilder("r.company_id = @companyId");
            if (!everyone) where.Append(" and r.user_id = @me");
            else if (user is not null) where.Append(" and r.user_id = @user");
            if (sources.Length > 0) where.Append(" and (r.source = any(@exact)" + (anyCatalog ? " or r.source like 'import:%'" : "") + ")");
            if (mode is "preview" or "apply") where.Append(" and r.mode = @mode");
            if (status is "ok" or "partial" or "error" or "failed") where.Append(" and r.status = @status");
            if (status == "undone") where.Append(" and r.undone_at is not null");
            if (from is not null) where.Append(" and r.started_at >= @from");
            if (to is not null) where.Append(" and r.started_at < @toEnd");
            if (!string.IsNullOrWhiteSpace(q))
                where.Append(" and (r.file_name ilike @like or r.message ilike @like or u.username ilike @like or u.full_name ilike @like or r.error_ref ilike @like)");
            var args = new
            {
                companyId = ctx.CompanyId(), me = ctx.UserId(), user, exact, mode, status, from, toEnd = to?.Date.AddDays(1),
                like = $"%{q?.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%", sz, off = (pg - 1) * sz,
            };
            await using var conn = await db.OpenAsync();
            var total = await conn.ExecuteScalarAsync<int>($"select count(*)::int from import_runs r left join users u on u.id = r.user_id where {where}", args);
            var rows = (await conn.QueryAsync($"""
                select {ListCols} from import_runs r left join users u on u.id = r.user_id
                where {where} order by r.started_at desc, r.id desc limit @sz offset @off
                """, args)).Select(Shape).ToList();
            var settings = await ImportHistoryService.SettingsAsync(conn);
            return Results.Ok(new { total, page = pg, size = sz, rows, file_retention_days = settings.FileRetentionDays });
        });

        g.MapGet("/sources", (HttpContext ctx) => Results.Ok(SourceList()));

        g.MapGet("/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            await LoadAsync(ctx, conn, id);
            var r = Shape(await conn.QuerySingleAsync($"""
                select {ListCols}, r.errors::text as errors_json, r.options::text as options_json, r.ip, r.undone_by, ub.full_name as undone_by_name
                from import_runs r left join users u on u.id = r.user_id left join users ub on ub.id = r.undone_by where r.id = @id
                """, new { id }));
            var docs = await conn.QueryAsync("""
                select d.id, d.doc_kind, d.doc_id, d.doc_no, d.undo_status, d.undo_note,
                       case when d.doc_kind in ('voucher', 'trade') then (select v.voucher_type from vouchers v where v.id = d.doc_id) end as voucher_type,
                       case when d.doc_kind in ('voucher', 'trade') then exists(select 1 from vouchers v where v.id = d.doc_id)
                            when d.doc_kind = 'statement' then exists(select 1 from bank_statements s where s.id = d.doc_id)
                            else exists(select 1 from input_invoices i where i.id = d.doc_id) end as exists_now
                from import_run_docs d where d.run_id = @id order by d.id
                """, new { id });
            return Results.Ok(new { run = r, docs });
        });

        g.MapGet("/{id:long}/file", async (HttpContext ctx, Db db, ImportHistoryService svc, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(ctx, conn, id);
            var (content, name, type) = await svc.FileAsync(conn, r);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "download", "import_run", id, name);
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(content, type, name);
        });

        g.MapPost("/{id:long}/undo", async (HttpContext ctx, Db db, long id) =>
            Results.Ok(await ImportUndo.RunAsync(ctx, db, id))).RequirePerm(Perm.VoucherEdit);

        var a = api.MapGroup("/admin/import-history").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        a.MapGet("/settings", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await ImportHistoryService.SettingsAsync(conn));
        });

        a.MapPut("/settings", async (HttpContext ctx, Db db, ImportSettingsInput i) =>
        {
            if (ImportHistoryRules.Validate(i) is string err) throw new ErpException(err);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                update import_settings set file_retention_days = @FileRetentionDays, run_retention_days = @RunRetentionDays, max_store_mb = @MaxStoreMb,
                    store_preview = @sp, updated_at = now(), updated_by = @u where id = 1
                """, new { i.FileRetentionDays, i.RunRetentionDays, i.MaxStoreMb, sp = i.StorePreview ?? "errors", u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "import_settings", 1,
                $"giữ tệp {i.FileRetentionDays} ngày, giữ lịch sử {(i.RunRetentionDays is int d ? d + " ngày" : "mãi")}, tối đa {i.MaxStoreMb} MB, kiểm tra thử: {i.StorePreview ?? "errors"}");
            return Results.Ok(await ImportHistoryService.SettingsAsync(conn));
        });
    }

    private static object SourceList()
        => ImportHistoryRules.Sources.Values.Select(s => new { code = s.Code, label = s.Label, screen = s.Screen, undoable = s.DocKind is not null })
            .Concat(ImportEndpoints.KindTitles.Select(k => new { code = ImportHistoryRules.CatalogPrefix + k.Key, label = $"Nhập danh mục: {k.Value}", screen = "sys/import", undoable = false }))
            .ToList();

    private static object Shape(dynamic r)
    {
        var d = (IDictionary<string, object?>)r;
        var source = (string)d["source"]!;
        var info = ImportHistoryRules.Source(source, ImportEndpoints.KindTitles);
        var o = new Dictionary<string, object?>(d) { ["source_label"] = info.Label, ["screen"] = info.Screen, ["undoable"] = info.DocKind is not null };
        if (d.TryGetValue("errors_json", out var ej)) { o.Remove("errors_json"); o["issues"] = JsonDocument.Parse((string?)ej ?? "[]").RootElement; }
        if (d.TryGetValue("options_json", out var oj)) { o.Remove("options_json"); o["options"] = JsonDocument.Parse((string?)oj ?? "{}").RootElement; }
        return o;
    }
}
