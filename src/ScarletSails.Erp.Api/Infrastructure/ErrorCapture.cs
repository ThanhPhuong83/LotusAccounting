using System.Threading.Channels;
using Npgsql;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Hàng đợi lỗi chờ ghi (192). Ghi không chặn yêu cầu; đầy (CSDL chậm / lỗi dồn dập) thì bỏ bớt lỗi mới — không làm chậm hay sập API.
/// ErrorLogWriter đọc và ghi xuống CSDL.
/// </summary>
public sealed class ErrorLogSink
{
    private readonly Channel<ErrorRecord> _ch = Channel.CreateBounded<ErrorRecord>(new BoundedChannelOptions(2000)
    {
        FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true,
    });
    private long _dropped;

    public bool Enabled { get; set; } = true;
    public ChannelReader<ErrorRecord> Reader => _ch.Reader;
    public long TakeDropped() => Interlocked.Exchange(ref _dropped, 0);

    public void Enqueue(ErrorRecord r)
    {
        if (!Enabled) return;
        if (!_ch.Writer.TryWrite(r)) Interlocked.Increment(ref _dropped);
    }
}

public static class ErrorCapture
{
    /// <summary>Lỗi nghiệp vụ / do người dùng ngắt kết nối — không phải lỗi hệ thống, không ghi.</summary>
    public static bool Ignorable(Exception ex, HttpContext? ctx)
        => ex is ErpException { Status: < 500 }
           || ex is OperationCanceledException && (ctx?.RequestAborted.IsCancellationRequested ?? false)
           || ex is BadHttpRequestException;

    /// <summary>Lỗi đầu tiên là lỗi PostgreSQL trong chuỗi lỗi bên trong.</summary>
    public static PostgresException? Postgres(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is PostgresException p) return p;
        return ex is AggregateException ag ? ag.InnerExceptions.Select(Postgres).FirstOrDefault(p => p is not null) : null;
    }

    public static ErrorRecord FromException(string kind, Exception ex, HttpContext? ctx, string? source = null, string? context = null, int? statusCode = null)
    {
        var pg = Postgres(ex);
        var type = ex.GetType().Name;
        var message = pg is not null && pg != ex ? $"{ex.Message} → {pg.MessageText}" : ex.Message;
        if (pg is not null)
        {
            var extra = string.Join(", ", new[] { pg.TableName is { } t ? "bảng " + t : null, pg.ColumnName is { } c ? "cột " + c : null,
                pg.ConstraintName is { } k ? "ràng buộc " + k : null }.Where(x => x is not null));
            if (extra.Length > 0 && !message.Contains(extra, StringComparison.Ordinal)) message += $" ({extra})";
        }
        var detail = ex.ToString();
        var (location, fileKey) = ErrorRules.AppFrame(detail);
        string? method = null, path = null, pathKey = null, ip = null, ua = null;
        int? userId = null, companyId = null;
        if (ctx is not null)
        {
            method = ctx.Request.Method;
            path = ErrorRules.Cut(ctx.Request.Path.Value + ErrorRules.SanitizeQuery(ctx.Request.QueryString.Value), 500);
            pathKey = ErrorRules.NormalizePath(ctx.Request.Path.Value);
            ip = ctx.Connection.RemoteIpAddress?.ToString();
            ua = ErrorRules.Cut(ctx.Request.Headers.UserAgent.ToString(), 400);
            if (int.TryParse(ctx.User.FindFirst("sub")?.Value, out var u)) userId = u;
            if (ctx.Items.TryGetValue("company_id", out var v) && v is int cid) companyId = cid;
        }
        else if (source is not null)
        {
            pathKey = ShortSource(source);
        }
        var normalized = ErrorRules.NormalizeMessage(pg?.MessageText ?? ex.Message);
        return new ErrorRecord
        {
            Kind = kind, Ref = ErrorRules.NewRef(), CompanyId = companyId, UserId = userId, Method = method, Path = path, PathKey = pathKey,
            StatusCode = statusCode, Source = source is null ? null : ErrorRules.Cut(source, 200), Context = context is null ? null : ErrorRules.Cut(context, ErrorRules.MaxContext),
            ExceptionType = ErrorRules.Cut(type, 200), Message = ErrorRules.Cut(message, ErrorRules.MaxMessage), Detail = ErrorRules.Cut(detail, ErrorRules.MaxDetail),
            SqlState = pg?.SqlState, Location = location, Ip = ip, UserAgent = ua,
            Fingerprint = ErrorRules.Fingerprint(kind, type, normalized, fileKey, pathKey, pg?.SqlState),
        };
    }

    /// <summary>Tên logger ngắn để hiển thị / gom: "ScarletSails.Erp.Api.Features.EInvoiceSyncWorker" → "EInvoiceSyncWorker".</summary>
    public static string ShortSource(string source)
    {
        var s = source.StartsWith("ScarletSails.Erp.Api.", StringComparison.Ordinal) ? source[(source.LastIndexOf('.') + 1)..] : source;
        return ErrorRules.Cut(s, 300);
    }
}

/// <summary>
/// Bắt mọi log mức Error trở lên có kèm ngoại lệ (tiến trình nền, lỗi đã bắt trong yêu cầu) để ghi nhật ký lỗi (192).
/// Không bắt log của chính bộ ghi (tránh vòng lặp) và của ErrorMiddleware (đã ghi trực tiếp kèm mã lỗi trả người dùng).
/// </summary>
public sealed class ErrorLogLoggerProvider(ErrorLogSink sink) : ILoggerProvider
{
    private static readonly IHttpContextAccessor Http = new HttpContextAccessor();

    public static readonly HashSet<string> Excluded =
    [
        typeof(ErrorMiddleware).FullName!, "ScarletSails.Erp.Api.Features.ErrorLogWriter", "ScarletSails.Erp.Api.Features.ErrorLogWorker",
        "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", "Microsoft.AspNetCore.Server.Kestrel",
    ];

    public ILogger CreateLogger(string categoryName) => new L(sink, categoryName, Excluded.Contains(categoryName));

    public void Dispose() { }

    private sealed class L(ErrorLogSink sink, string category, bool excluded) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => !excluded && logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel) || exception is null) return;
            try
            {
                var ctx = Http.HttpContext;
                if (ErrorCapture.Ignorable(exception, ctx)) return;
                var text = formatter(state, exception);
                sink.Enqueue(ErrorCapture.FromException(ctx is null ? ErrorRules.KindJob : ErrorRules.KindApi, exception, ctx, category, text));
            }
            catch
            {
                // Ghi nhật ký lỗi không bao giờ được làm hỏng luồng đang chạy.
            }
        }
    }
}
