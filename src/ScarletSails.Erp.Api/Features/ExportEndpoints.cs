using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Kết xuất Excel (.xlsx) và PDF phía máy chủ cho mọi lưới/báo cáo: web gửi cột + dòng đang hiển thị (đã lọc, đúng quyền xem).</summary>
public static class ExportEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/export").RequireAuthorization().CompanyScope();
        g.MapPost("/xlsx", async (HttpContext ctx, Db db, XlsxRequest req) =>
        {
            var company = await CompanyName(ctx, db);
            return Results.File(Excel.Write(req, company), Excel.ContentType, FileName(req) + ".xlsx");
        });
        g.MapPost("/pdf", async (HttpContext ctx, Db db, XlsxRequest req) =>
        {
            var company = await CompanyName(ctx, db);
            return Results.File(Pdf.WriteTable(req, company, DateTime.Now), Pdf.ContentType, FileName(req) + ".pdf");
        });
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
