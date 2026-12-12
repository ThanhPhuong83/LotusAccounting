using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ItemUnitsInput(List<ItemUnitInput>? Units);

/// <summary>Đơn vị tính quy đổi của mặt hàng (140): danh sách của đơn vị (cho ô chọn đơn vị trên chứng từ), xem / lưu theo mặt hàng (thay cả bộ).</summary>
public static class ItemUnitEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        g.MapGet("/item-units", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select id, item_id, unit, factor, is_sale_default, is_purchase_default, barcode from item_units
                where company_id = @companyId order by item_id, factor
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView).ScopeAware();

        g.MapGet("/items/{id:int}/units", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var it = await conn.QuerySingleOrDefaultAsync<(string Code, string Unit)>(
                "select code, unit from items where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() })
                ;
            if (it.Code is null) throw new ErpException("Không tìm thấy mặt hàng.", 404);
            var units = await conn.QueryAsync(
                "select unit, factor, is_sale_default, is_purchase_default, barcode from item_units where item_id = @id order by factor", new { id });
            return Results.Ok(new { item_code = it.Code, base_unit = it.Unit, units });
        }).RequirePerm(Perm.CatView);

        g.MapPut("/items/{id:int}/units", async (HttpContext ctx, Db db, int id, ItemUnitsInput i) =>
        {
            var companyId = ctx.CompanyId();
            var units = (i.Units ?? []).Select(u => u with { Unit = u.Unit?.Trim() ?? "", Barcode = string.IsNullOrWhiteSpace(u.Barcode) ? null : u.Barcode.Trim() }).ToList();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var baseUnit = await conn.ExecuteScalarAsync<string?>("select unit from items where id = @id and company_id = @companyId for update",
                new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy mặt hàng.", 404);
            if (ItemUnits.Validate(baseUnit, units) is string err) throw new ErpException(err);
            await conn.ExecuteAsync("delete from item_units where item_id = @id", new { id }, tx);
            foreach (var u in units)
                await conn.ExecuteAsync("""
                    insert into item_units(company_id, item_id, unit, factor, is_sale_default, is_purchase_default, barcode)
                    values (@companyId, @id, @Unit, @Factor, @IsSaleDefault, @IsPurchaseDefault, @Barcode)
                    """, new { companyId, id, u.Unit, u.Factor, u.IsSaleDefault, u.IsPurchaseDefault, u.Barcode }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "item_units", id, string.Join(", ", units.Select(u => $"{u.Unit}={u.Factor}")));
            await tx.CommitAsync();
            return Results.Ok(new { count = units.Count });
        }).RequirePerm(Perm.CatEdit);
    }
}
