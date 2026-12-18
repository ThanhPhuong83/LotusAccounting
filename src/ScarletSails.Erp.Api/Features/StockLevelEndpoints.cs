using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record StockLevelInput(int WarehouseId, decimal MinStock, decimal MaxStock);
public sealed record StockLevelsInput(List<StockLevelInput>? Levels);

/// <summary>Tồn tối thiểu, tối đa của mặt hàng theo từng kho (257): xem, lưu theo mặt hàng; số liệu để biết kho nào thiếu, kho nào thừa.</summary>
public static class StockLevelEndpoints
{
    /// <param name="Incoming">Phiếu chuyển kho nháp: sắp đến trừ sắp đi.</param>
    /// <param name="OnOrder">Đơn mua (nháp, đang thực hiện) ghi nhận về kho này, phần chưa nhận.</param>
    /// <param name="Reserved">Khách đã đặt, xuất ở kho này, phần chưa giao.</param>
    /// <param name="Held">Đang khoá kiểm tra chất lượng: không chuyển đi được.</param>
    /// <param name="Source">Kho đang dùng, không phải kho tại bên gia công: lấy hàng chuyển đi được.</param>
    /// <param name="ByLot">Theo lô, giá đích danh: phiếu chuyển phải chọn lô.</param>
    internal sealed record Row(int ItemId, string ItemCode, string ItemName, string? Unit, bool ByLot, int WarehouseId, string WarehouseCode, string WarehouseName, bool Source, decimal OnHand, decimal Incoming, decimal OnOrder, decimal Reserved, decimal Held, decimal Min, decimal Max)
    {
        /// <summary>Lượng có và sắp có ở kho, đã trừ phần khách đặt.</summary>
        public decimal Have => OnHand + Incoming + OnOrder - Reserved;
        /// <summary>Dưới mức tối thiểu của kho, hoặc không đủ giao đơn bán xuất ở kho này.</summary>
        public bool Short => Have < Min && (Min > 0 || Reserved > 0);
        /// <summary>Lượng chuyển đi được mà kho còn đủ mức tối thiểu: chỉ hàng đang có thật, trừ phiếu chuyển nháp, phần khách đặt và hàng đang khoá.</summary>
        public decimal Free => Source ? Math.Max(0, OnHand + Math.Min(Incoming, 0) - Held - Reserved - Min) : 0;
    }

    /// <summary>Tồn từng kho của các mặt hàng có khai mức theo kho hoặc có đơn bán ghi kho xuất (cả kho không khai, để biết kho nào còn thừa).</summary>
    internal static async Task<List<Row>> LoadAsync(IDbConnection conn, int companyId, DateTime date) => (await conn.QueryAsync<Row>("""
        with so as (
            select * from (select ol.item_id, ol.warehouse_id, sum(greatest(ol.quantity - coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                                                                                     where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0), 0)) as q
            from order_lines ol join orders o on o.id = ol.order_id where o.company_id = @companyId and o.kind = 'SO' and o.status = 'open' and ol.warehouse_id is not null group by 1, 2) x where q > 0
        ), it as (select item_id from item_warehouse_levels where company_id = @companyId union select item_id from so),
        q as (
            select item_id, warehouse_id, sum(q) as q from (
                select o.item_id, o.warehouse_id, o.quantity as q from item_openings o join it using (item_id) where o.company_id = @companyId
                union all select s.item_id, s.warehouse_id, s.qty_in - s.qty_out from stock_entries s join it using (item_id) where s.company_id = @companyId and s.posting_date <= @date::date
            ) x group by 1, 2
        ), moves as (
            select item_id, wh, sum(q) as q from (
                select t.item_id, t.to_warehouse_id as wh, t.quantity as q from trade_lines t join it using (item_id) join vouchers v on v.id = t.voucher_id where v.company_id = @companyId and v.voucher_type = 'CK' and v.status = 'draft'
                union all select t.item_id, t.warehouse_id, -t.quantity from trade_lines t join it using (item_id) join vouchers v on v.id = t.voucher_id where v.company_id = @companyId and v.voucher_type = 'CK' and v.status = 'draft'
            ) x group by 1, 2
        ), po as (
            select ol.item_id, ol.warehouse_id, sum(greatest(ol.quantity - coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                                                                                     where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0), 0)) as q
            from order_lines ol join orders o on o.id = ol.order_id where o.company_id = @companyId and o.kind = 'PO' and o.status in ('draft', 'open') and ol.warehouse_id is not null group by 1, 2
        ), held as (
            select h.item_id, h.warehouse_id, sum(h.qty) as q from qc_hold_moves h join it using (item_id) where h.company_id = @companyId and h.d <= @date::date group by 1, 2
        )
        select i.id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", i.track_lot or i.cost_method = 'specific' as "ByLot", w.id as "WarehouseId", w.code as "WarehouseCode", w.name as "WarehouseName",
               w.is_active and not w.is_subcontract as "Source", coalesce(q.q, 0) as "OnHand", coalesce(m.q, 0) as "Incoming", coalesce(po.q, 0) as "OnOrder", coalesce(so.q, 0) as "Reserved", greatest(coalesce(h.q, 0), 0) as "Held",
               coalesce(l.min_stock, 0) as "Min", coalesce(l.max_stock, 0) as "Max"
        from it join items i on i.id = it.item_id and i.is_active join warehouses w on w.company_id = @companyId
        left join q on q.item_id = i.id and q.warehouse_id = w.id left join moves m on m.item_id = i.id and m.wh = w.id
        left join po on po.item_id = i.id and po.warehouse_id = w.id
        left join so on so.item_id = i.id and so.warehouse_id = w.id
        left join held h on h.item_id = i.id and h.warehouse_id = w.id left join item_warehouse_levels l on l.item_id = i.id and l.warehouse_id = w.id
        where l.item_id is not null or coalesce(q.q, 0) <> 0 or coalesce(po.q, 0) <> 0 or so.q is not null
        order by i.code, w.code
        """, new { companyId, date })).ToList();

    internal static void Validate(string warehouse, decimal min, decimal max)
    {
        if (min < 0 || max < 0 || decimal.Round(min, 3) != min || decimal.Round(max, 3) != max) throw new ErpException($"Kho {warehouse}: tồn tối thiểu, tối đa không âm, tối đa 3 số lẻ.");
        if (max > 0 && max < min) throw new ErpException($"Kho {warehouse}: tồn tối đa không được nhỏ hơn tồn tối thiểu.");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/items").RequireAuthorization().CompanyScope();

        g.MapGet("/{id:int}/stock-levels", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var it = await conn.QuerySingleOrDefaultAsync<(string Code, string? Unit, decimal Min, decimal Max)>("select code, unit, min_stock, max_stock from items where id = @id and company_id = @companyId", new { id, companyId });
            if (it.Code is null) throw new ErpException("Không tìm thấy mặt hàng.", 404);
            return Results.Ok(new
            {
                item_code = it.Code, unit = it.Unit, min_stock = it.Min, max_stock = it.Max,
                rows = await conn.QueryAsync("""
                    select w.id as warehouse_id, w.code as warehouse_code, w.name as warehouse_name, coalesce(l.min_stock, 0) as min_stock, coalesce(l.max_stock, 0) as max_stock,
                           coalesce((select sum(o.quantity) from item_openings o where o.item_id = @id and o.warehouse_id = w.id), 0)
                             + coalesce((select sum(s.qty_in - s.qty_out) from stock_entries s where s.item_id = @id and s.warehouse_id = w.id and s.posting_date <= current_date), 0) as on_hand
                    from warehouses w left join item_warehouse_levels l on l.warehouse_id = w.id and l.item_id = @id
                    where w.company_id = @companyId and ((w.is_active and not w.is_subcontract) or l.item_id is not null) order by w.code
                    """, new { id, companyId }),
            });
        }).RequirePerm(Perm.CatView);

        // Thay cả bộ mức của mặt hàng; kho để cả hai số bằng 0 là không khai.
        g.MapPut("/{id:int}/stock-levels", async (HttpContext ctx, Db db, int id, StockLevelsInput i) =>
        {
            var companyId = ctx.CompanyId();
            var levels = (i.Levels ?? []).Where(l => l.MinStock != 0 || l.MaxStock != 0).ToList();
            if (levels.Select(l => l.WarehouseId).Distinct().Count() != levels.Count) throw new ErpException("Mỗi kho chỉ một dòng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var type = await conn.ExecuteScalarAsync<string?>("select item_type from items where id = @id and company_id = @companyId for update", new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy mặt hàng.", 404);
            if (type == "service") throw new ErpException("Dịch vụ không có tồn kho.");
            var whs = (await conn.QueryAsync<(int Id, string Code)>("select id, code from warehouses where company_id = @companyId and not is_subcontract", new { companyId }, tx)).ToDictionary(w => w.Id, w => w.Code);
            await conn.ExecuteAsync("delete from item_warehouse_levels where item_id = @id", new { id }, tx);
            foreach (var l in levels)
            {
                Validate(whs.GetValueOrDefault(l.WarehouseId) ?? throw new ErpException("Kho không hợp lệ."), l.MinStock, l.MaxStock);
                await conn.ExecuteAsync("insert into item_warehouse_levels(company_id, item_id, warehouse_id, min_stock, max_stock) values (@companyId, @id, @WarehouseId, @MinStock, @MaxStock)",
                    new { companyId, id, l.WarehouseId, l.MinStock, l.MaxStock }, tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "item_warehouse_levels", id, string.Join(", ", levels.Select(l => $"{whs[l.WarehouseId]}: {l.MinStock:0.###}–{l.MaxStock:0.###}")));
            await tx.CommitAsync();
            return Results.Ok(new { count = levels.Count });
        }).RequirePerm(Perm.CatEdit);
    }
}
