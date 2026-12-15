using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Loại điểm xuất riêng (237) — quyết định có đóng dấu người xuất hay không; mọi loại đều tính vào hạn mức xuất trong ngày.</summary>
public enum ExportKind
{
    /// <summary>Dữ liệu thô / danh sách (bảng kê trừ lương, sao lưu Excel...) — đóng dấu khi bật "dấu người xuất".</summary>
    Data,
    /// <summary>Biểu mẫu / báo cáo (BCTC, tờ khai, bảng kê hoá đơn, biên bản...) — chỉ đóng dấu khi bật thêm "đóng dấu cả biểu mẫu".</summary>
    Form,
    /// <summary>Chứng từ in hàng loạt (phiếu, thư xác nhận công nợ gửi đối tác) — chỉ tính hạn mức, không đóng dấu.</summary>
    Document,
}

public sealed record DataExportMeta(ExportKind Kind);

public static class ExportGuardExtensions
{
    /// <summary>
    /// Gắn điểm xuất tệp riêng vào bộ chống quét dữ liệu: tính hạn mức (số dòng, số tệp) và đóng dấu người xuất theo loại.
    /// Mọi điểm xuất Excel / PDF mới không đi qua /export/* hay báo cáo động phải gắn — xem PROJECT_MEMORY.
    /// </summary>
    public static TBuilder DataExport<TBuilder>(this TBuilder b, ExportKind kind) where TBuilder : IEndpointConventionBuilder
        => b.WithMetadata(new DataExportMeta(kind));
}

/// <summary>
/// Sau UseAuthorization: với endpoint gắn DataExport, giữ phản hồi trong bộ nhớ; nếu là tệp Excel / PDF trả thành công thì
/// trừ hạn mức xuất trong ngày (vượt → 429, không trả tệp) và đóng dấu người xuất theo cấu hình. Ghi dấu lỗi → giữ tệp gốc, ghi cảnh báo.
/// </summary>
public sealed class ExportGuardMiddleware(RequestDelegate next, ILogger<ExportGuardMiddleware> log)
{
    public async Task InvokeAsync(HttpContext ctx, ScrapeGuard guard, Db db)
    {
        var meta = ctx.GetEndpoint()?.Metadata.GetMetadata<DataExportMeta>();
        if (meta is null || ctx.User.FindFirst("sub") is null) { await next(ctx); return; }

        var original = ctx.Response.Body;
        await using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try
        {
            await next(ctx);
        }
        finally
        {
            ctx.Response.Body = original;
        }

        var bytes = buffer.ToArray();
        var type = ctx.Response.ContentType ?? "";
        var isXlsx = type.StartsWith(Excel.ContentType, StringComparison.OrdinalIgnoreCase);
        var isPdf = type.StartsWith(Pdf.ContentType, StringComparison.OrdinalIgnoreCase);
        if (ctx.Response.StatusCode == StatusCodes.Status200OK && (isXlsx || isPdf) && bytes.Length > 0)
        {
            var userId = ctx.UserId();
            int? companyId = ctx.Items.TryGetValue("company_id", out var v) && v is int id ? id : null;
            await using var conn = await db.OpenAsync();
            long rows = 0;
            if (isXlsx)
            {
                try { rows = ExportStamp.XlsxRows(bytes); }
                catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException) { log.LogWarning(ex, "Không đếm được số dòng tệp xuất {Path}.", ctx.Request.Path); }
            }
            try
            {
                await guard.ConsumeExportAsync(conn, userId, companyId, rows, Cut($"{(isXlsx ? "Excel" : "PDF")} · {ctx.Request.Path}"));
            }
            catch (ErpException ex)
            {
                ctx.Response.Headers.Remove("Content-Disposition");
                ctx.Response.ContentLength = null;
                ctx.Response.StatusCode = ex.Status;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                await ctx.Response.WriteAsJsonAsync(new { message = ex.Message, code = "export_quota" });
                return;
            }

            var s = await guard.SettingsAsync(conn);
            var stampIt = s.ExportStamp && (meta.Kind == ExportKind.Data || (meta.Kind == ExportKind.Form && s.StampForms));
            if (stampIt && await guard.StampAsync(conn, userId) is { } stamp)
            {
                try
                {
                    bytes = isXlsx ? ExportStamp.XlsxStamp(bytes, stamp) : ExportStamp.PdfStamp(bytes, stamp);
                }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "Không ghi được dấu người xuất lên tệp {Path} — trả tệp gốc.", ctx.Request.Path);
                }
            }
        }

        ctx.Response.ContentLength = bytes.Length;
        if (bytes.Length > 0) await original.WriteAsync(bytes, ctx.RequestAborted);
    }

    private static string Cut(string s) => s.Length <= 200 ? s : s[..200];
}
