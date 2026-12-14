using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Cấu hình cột bảng lưới theo đơn vị (209): mọi người dùng đăng nhập đọc; quản trị đặt / bỏ.</summary>
public static class GridLayoutEndpoints
{
    private static readonly JsonSerializerOptions Raw = new();

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/grid-layouts").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<Row>("""
                select l.grid_key, l.hidden, l.col_order, l.titles::text, l.widths::text, l.frozen, l.updated_at, u.full_name as updated_by
                from grid_layouts l left join users u on u.id = l.updated_by where l.company_id = @companyId
                """, new { companyId = ctx.CompanyId() });
            return Results.Ok(rows.Select(r => new
            {
                grid_key = r.GridKey, hidden = r.Hidden, col_order = r.ColOrder, titles = JsonSerializer.Deserialize<Dictionary<string, string>>(r.Titles, Raw),
                widths = JsonSerializer.Deserialize<Dictionary<string, int>>(r.Widths, Raw), frozen = r.Frozen, updated_at = r.UpdatedAt, updated_by = r.UpdatedBy,
            }));
        });

        g.MapPut("/{**key}", async (HttpContext ctx, Db db, string key, GridLayoutInput i) =>
        {
            if (!GridLayoutRules.KeyOk(key)) throw new ErpException("Mã bảng không hợp lệ.");
            var (c, errors) = GridLayoutRules.Normalize(i);
            if (errors.Count > 0) throw new ErpException(string.Join(" ", errors));
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into grid_layouts(company_id, grid_key, hidden, col_order, titles, widths, frozen, updated_by)
                values (@companyId, @key, @Hidden, @ColOrder, @titles::jsonb, @widths::jsonb, @Frozen, @userId)
                on conflict (company_id, grid_key) do update set hidden = excluded.hidden, col_order = excluded.col_order, titles = excluded.titles,
                    widths = excluded.widths, frozen = excluded.frozen, updated_by = excluded.updated_by, updated_at = now()
                """, new
            {
                companyId = ctx.CompanyId(), key, c.Hidden, c.ColOrder, titles = JsonSerializer.Serialize(c.Titles, Raw), widths = JsonSerializer.Serialize(c.Widths, Raw),
                c.Frozen, userId = ctx.UserId(),
            });
            return Results.Ok(new { ok = true });
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/{**key}", async (HttpContext ctx, Db db, string key) =>
        {
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("delete from grid_layouts where company_id = @companyId and grid_key = @key", new { companyId = ctx.CompanyId(), key });
            return Results.Ok(new { ok = true });
        }).RequirePerm(Perm.SysAdmin);
    }

    private sealed class Row
    {
        public string GridKey { get; set; } = "";
        public string[] Hidden { get; set; } = [];
        public string[] ColOrder { get; set; } = [];
        public string Titles { get; set; } = "{}";
        public string Widths { get; set; } = "{}";
        public int? Frozen { get; set; }
        public DateTime UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
    }
}
