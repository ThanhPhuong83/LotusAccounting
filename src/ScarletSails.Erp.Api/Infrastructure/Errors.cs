using System.Text.Encodings.Web;
using System.Text.Json;
using Npgsql;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>Lỗi nghiệp vụ: thông điệp hiển thị thẳng cho người dùng.</summary>
public sealed class ErpException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await next(ctx);
        }
        catch (ErpException ex)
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
        catch (Exception ex)
        {
            logger.LogError(ex, "Lỗi không xử lý {Path}", ctx.Request.Path);
            await Write(ctx, 500, "Có lỗi hệ thống. Vui lòng thử lại hoặc báo quản trị.");
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static async Task Write(HttpContext ctx, int status, string message)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { message }, JsonOpts));
    }
}
