using System.Text.Encodings.Web;
using System.Text.Json;
using Npgsql;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>Lỗi nghiệp vụ: thông điệp hiển thị thẳng cho người dùng.</summary>
public class ErpException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> logger, ErrorLogSink sink)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await next(ctx);
        }
        catch (ErpException ex) when (ex.Status < 500)
        {
            await Write(ctx, ex.Status, ex.Message);
        }
        catch (PostgresException ex) when (ex.SqlState == "ER001")
        {
            // 101: chứng từ khớp quy trình duyệt mà chưa duyệt xong — trigger chặn ghi sổ.
            await Write(ctx, 400, ex.MessageText);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await Write(ctx, 409, "Mã hoặc số chứng từ đã tồn tại.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            await Write(ctx, 409, "Dữ liệu đang được sử dụng ở nơi khác nên không thể xoá hoặc đổi.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            // RecalcLock.FailFastWhileRecalcAsync: chứng từ đang được phiên tính lại ghi lại.
            await Write(ctx, 409, "Chứng từ đang được tính lại (giá xuất kho / tỷ giá ghi sổ) — thử lại sau khi tính xong (xem Thực hiện cuối kỳ).");
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            await Write(ctx, 413, "Dữ liệu gửi lên quá lớn — hãy lọc bớt hoặc chia nhỏ rồi thử lại.");
        }
        catch (BadHttpRequestException ex)
        {
            await Write(ctx, 400, "Dữ liệu gửi lên không hợp lệ: " + ex.Message);
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Incorrect Content-Type", StringComparison.Ordinal))
        {
            // Endpoint nhận tệp (multipart) mà nơi gọi gửi JSON: lỗi của nơi gọi, không phải lỗi hệ thống.
            await Write(ctx, 415, "Yêu cầu này phải gửi kèm tệp (multipart/form-data).");
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            // Người dùng đóng trang / huỷ yêu cầu giữa chừng — không phải lỗi hệ thống.
        }
        catch (Exception ex)
        {
            // 192: ghi nhật ký lỗi kèm mã lỗi; người dùng báo mã này, quản trị tra đúng lần lỗi ở Hệ thống › Nhật ký lỗi hệ thống.
            var status = ex is ErpException e ? e.Status : 500;
            var rec = ErrorCapture.FromException(ErrorRules.KindApi, ex, ctx, statusCode: status);
            sink.Enqueue(rec);
            ctx.Items["error_ref"] = rec.Ref;   // 194: lịch sử nhập ghi kèm mã lỗi
            logger.LogError(ex, "Lỗi không xử lý {Path} (mã lỗi {Ref})", ctx.Request.Path, rec.Ref);
            await Write(ctx, status, ex is ErpException
                ? ex.Message
                : $"Có lỗi hệ thống (mã lỗi {rec.Ref}). Vui lòng thử lại hoặc báo quản trị kèm mã lỗi này.", rec.Ref);
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static async Task Write(HttpContext ctx, int status, string message, string? errorRef = null)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsync(errorRef is null
            ? JsonSerializer.Serialize(new { message }, JsonOpts)
            : JsonSerializer.Serialize(new { message, error_ref = errorRef }, JsonOpts));
    }
}
