using Dapper;
using Microsoft.AspNetCore.Mvc;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Kết xuất Excel (.xlsx) và PDF phía máy chủ cho mọi lưới/báo cáo: web gửi cột + dòng đang hiển thị (đã lọc, đúng quyền xem).
/// Bảng lớn: web nén gzip thân yêu cầu; Excel ghi theo luồng (XlsxTableWriter).</summary>
public static class ExportEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/export").RequireAuthorization().CompanyScope();
        // Thân yêu cầu đọc tay (ExportBody) thay vì gắn kiểu tự động; bảng lớn web gửi nén gzip.
        g.MapPost("/xlsx", async (HttpContext ctx, Db db) =>
        {
            using var body = await ExportBody.ReadAsync(ctx.Request.Body, Excel.MaxRows,
                "Tối đa {0:N0} dòng mỗi lần kết xuất Excel — hãy lọc bớt.", ctx.RequestAborted);
            var company = await CompanyName(ctx, db);
            return Results.File(Excel.Write(body.Request, company), Excel.ContentType, FileName(body.Request) + ".xlsx");
        }).WithMetadata(new RequestSizeLimitAttribute(ExportBody.MaxBytes));
        g.MapPost("/pdf", async (HttpContext ctx, Db db) =>
        {
            using var body = await ExportBody.ReadAsync(ctx.Request.Body, Pdf.MaxRows,
                "PDF tối đa {0:N0} dòng mỗi lần — hãy lọc bớt hoặc dùng Excel.", ctx.RequestAborted);
            var company = await CompanyName(ctx, db);
            return Results.File(Pdf.WriteTable(body.Request, company, DateTime.Now), Pdf.ContentType, FileName(body.Request) + ".pdf");
        }).WithMetadata(new RequestSizeLimitAttribute(ExportBody.MaxBytes));
    }

    private static async Task<string?> CompanyName(HttpContext ctx, Db db)
    {
        await using var conn = await db.OpenAsync();
        return await conn.ExecuteScalarAsync<string?>("select name from companies where id = @id", new { id = ctx.CompanyId() });
    }

    private static string FileName(XlsxRequest req)
    {
        var name = string.IsNullOrWhiteSpace(req.FileName) ? "du-lieu" : req.FileName.Trim();
        name = new string(name.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)).ToArray());
        return name.Length == 0 ? "du-lieu" : name;
    }
}
