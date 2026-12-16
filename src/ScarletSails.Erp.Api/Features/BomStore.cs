using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>SL vật tư cho 1 sản phẩm, chưa gồm hao hụt.</summary>
/// <param name="FixedLoss">Hao cố định mỗi lệnh (265).</param>
public sealed record BomNorm(int ProductId, int MaterialId, decimal Quantity, decimal LossRate, int VersionId, int LineId, decimal FixedLoss)
{
    public decimal PerUnit => ProductionOrders.PerUnit(Quantity, LossRate);
}

/// <summary>Đọc định mức (263) cho lệnh sản xuất, gia công, lắp ráp, hoạch định: luôn theo ngày, bộ mặc định hoặc bộ người dùng chọn.</summary>
public static class BomStore
{
    /// <summary>Điều kiện view bom_norms (bí danh n) có hiệu lực tại ngày; biểu thức ngày là tham số hoặc cột do mã nguồn viết.</summary>
    public static string At(string date) => $"(n.valid_from is null or n.valid_from <= {date}) and (n.valid_to is null or n.valid_to >= {date})";

    /// <summary>Định mức mặc định có hiệu lực tại ngày. products null = mọi sản phẩm của đơn vị.</summary>
    public static async Task<List<BomNorm>> DefaultAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime date, int[]? products = null, string kind = "production")
        => (await conn.QueryAsync<BomNorm>($"""
            select n.product_id as "ProductId", n.material_id as "MaterialId", n.quantity as "Quantity", n.loss_rate as "LossRate", n.version_id as "VersionId", n.line_id as "LineId", n.fixed_loss as "FixedLoss"
            from bom_norms n where n.company_id = @companyId and n.kind = @kind and (@products::int[] is null or n.product_id = any(@products)) and {At("@d::date")}
            order by n.product_id, n.line_no
            """, new { companyId, kind, products, d = date.Date }, tx)).ToList();

    public static async Task<List<BomNorm>> VersionAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int versionId)
        => (await conn.QueryAsync<BomNorm>("""
            select b.product_id as "ProductId", l.material_id as "MaterialId", round(l.quantity / v.base_quantity, 10) as "Quantity", l.loss_rate as "LossRate", v.id as "VersionId", l.id as "LineId", l.fixed_loss as "FixedLoss"
            from bom_versions v join boms b on b.id = v.bom_id join bom_lines l on l.version_id = v.id
            where v.id = @versionId and v.company_id = @companyId order by l.line_no
            """, new { versionId, companyId }, tx)).ToList();

    /// <summary>Định mức cho một dòng lệnh sản xuất: bộ người dùng chọn (sản xuất / làm thử, đang dùng, có bản hiệu lực tại ngày lệnh), không chọn thì bộ mặc định.</summary>
    public static async Task<List<BomNorm>> ForOrderAsync(IDbConnection conn, IDbTransaction tx, int companyId, int productId, int? bomId, DateTime date)
    {
        if (bomId is not int id) return await DefaultAsync(conn, tx, companyId, date, [productId]);
        var b = await conn.QuerySingleOrDefaultAsync<(string? Code, bool Active)>(
            "select code, is_active from boms where id = @id and company_id = @companyId and product_id = @productId and kind in ('production', 'trial')", new { id, companyId, productId }, tx);
        if (b.Code is null) throw new ErpException("Bộ định mức không thuộc thành phẩm này.");
        if (!b.Active) throw new ErpException($"Bộ định mức {b.Code} đã ngừng dùng.");
        var version = await conn.ExecuteScalarAsync<int?>("""
            select id from bom_versions where bom_id = @id and status = 'active' and (valid_from is null or valid_from <= @d::date) order by valid_from desc nulls last limit 1
            """, new { id, d = date.Date }, tx)
            ?? throw new ErpException($"Bộ định mức {b.Code} chưa có bản nào hiệu lực ngày {date:dd'/'MM'/'yyyy}.");
        return await VersionAsync(conn, tx, companyId, version);
    }

    /// <summary>Tồn dùng được của vật tư tại ngày (trừ hàng khoá kiểm tra chất lượng). warehouses null = mọi kho.</summary>
    public static async Task<Dictionary<int, decimal>> OnHandAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int[] items, int[]? warehouses, DateTime date)
        => (await conn.QueryAsync<(int Id, decimal Q)>("""
            select item_id, sum(q) from (
                select item_id, quantity as q from item_openings where company_id = @companyId and item_id = any(@items) and (@warehouses::int[] is null or warehouse_id = any(@warehouses))
                union all
                select item_id, qty_in - qty_out from stock_entries where company_id = @companyId and item_id = any(@items) and posting_date <= @d::date and (@warehouses::int[] is null or warehouse_id = any(@warehouses))
                union all
                select item_id, -qty from qc_hold_moves where company_id = @companyId and item_id = any(@items) and d <= @d::date and (@warehouses::int[] is null or warehouse_id = any(@warehouses))
            ) x group by item_id
            """, new { companyId, items, warehouses, d = date.Date }, tx)).ToDictionary(x => x.Id, x => x.Q);

    /// <summary>Giá một đơn vị để ước tính tiền vật tư: bình quân tồn kho hiện tại, hết tồn thì giá mua ở danh mục.</summary>
    public static async Task<Dictionary<int, decimal>> PricesAsync(IDbConnection conn, int companyId, int[] items)
        => (await conn.QueryAsync<(int Id, decimal Price)>("""
            select i.id, coalesce(case when s.q > 0 and s.v > 0 then round(s.v / s.q, 4) end, i.purchase_price, 0)
            from items i left join (
                select item_id, sum(q) as q, sum(v) as v from (
                    select item_id, quantity as q, value as v from item_openings where company_id = @companyId and item_id = any(@items)
                    union all select item_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @companyId and item_id = any(@items)) x group by item_id) s on s.item_id = i.id
            where i.company_id = @companyId and i.id = any(@items)
            """, new { companyId, items })).ToDictionary(x => x.Id, x => x.Price);
}
