using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ReworkMaterialInput(int ItemId, decimal PerUnit);
/// <param name="OfOrderId">Lệnh gốc đã làm ra hàng lỗi; trống khi không biết.</param>
/// <param name="Seqs">Công đoạn phải làm lại, lấy từ lệnh gốc hoặc quy trình hiện hành; trống = không qua công đoạn.</param>
/// <param name="Materials">Vật tư thêm cho một sản phẩm làm lại, ngoài chính hàng lỗi.</param>
/// <param name="NcrId">Phiếu không phù hợp dẫn tới lệnh này.</param>
public sealed record ReworkOrderInput(int? OfOrderId = null, int ItemId = 0, decimal Quantity = 0, DateTime OrderDate = default, DateTime? DueDate = null, int? JobId = null, int? WarehouseId = null, int? FinishedWarehouseId = null,
    List<int>? Seqs = null, List<ReworkMaterialInput>? Materials = null, string? Description = null, int? NcrId = null);
public sealed record ReworkPlan(int? OfOrderId, List<int> Seqs, List<ReworkMaterialInput> Materials);

/// <summary>
/// Lệnh làm lại (272): một lệnh sản xuất có vật tư là chính hàng lỗi (một đổi một) cộng vật tư thêm, chỉ qua các công đoạn phải làm lại. Hàng lỗi đi vào, hàng đạt đi ra cùng một mã nên hoạch định bù trừ nhau.
/// </summary>
public static class ReworkStore
{
    public static async Task<(int Id, string Code)> CreateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, ReworkOrderInput i)
    {
        if (i.Quantity <= 0 || decimal.Round(i.Quantity, 3) != i.Quantity) throw new ErpException("Số lượng làm lại phải lớn hơn 0, tối đa 3 số lẻ.");
        var item = await conn.QuerySingleOrDefaultAsync<(string? Code, string Type)>("select code, item_type from items where id = @ItemId and company_id = @companyId", new { i.ItemId, companyId }, tx);
        if (item.Code is null) throw new ErpException("Mặt hàng không thuộc đơn vị đang làm việc.");
        if (item.Type is not ("finished" or "goods")) throw new ErpException($"{item.Code}: lệnh làm lại chỉ lập cho thành phẩm, hàng hoá.");
        var of = default((int Id, string Code, int? JobId, int? Wh, int? Fin, int? PlantId, int? TollId));
        if (i.OfOrderId is int oid)
        {
            of = await conn.QuerySingleOrDefaultAsync<(int, string, int?, int?, int?, int?, int?)>("""
                select o.id, o.code, o.job_id, o.warehouse_id, o.finished_warehouse_id, o.plant_id, o.toll_order_id from production_orders o where o.id = @oid and o.company_id = @companyId and exists(select 1 from production_order_lines l where l.order_id = o.id and l.item_id = @ItemId)
                """, new { oid, companyId, i.ItemId }, tx);
            if (of.Id == 0) throw new ErpException($"Lệnh gốc không làm ra {item.Code}.");
            if (of.TollId is not null) throw new ErpException($"Lệnh {of.Code} làm cho đơn nhận gia công: hàng là của khách, không lập lệnh làm lại riêng. Xoá phần báo hoàn thành, ghi Cần làm lại ở công đoạn rồi báo cáo làm lại.");
        }
        var mats = i.Materials ?? [];
        if (mats.Any(m => m.PerUnit <= 0 || decimal.Round(m.PerUnit, 8) != m.PerUnit)) throw new ErpException("Vật tư thêm: số cho một sản phẩm phải lớn hơn 0.");
        if (mats.GroupBy(m => m.ItemId).Any(g => g.Count() > 1) || mats.Any(m => m.ItemId == i.ItemId)) throw new ErpException("Vật tư thêm không trùng nhau và không phải chính hàng làm lại.");
        var ids = mats.Select(m => m.ItemId).ToArray();
        if (ids.Length > await conn.ExecuteScalarAsync<int>("select count(*)::int from items where id = any(@ids) and company_id = @companyId and item_type <> 'service'", new { ids, companyId }, tx)) throw new ErpException("Vật tư thêm phải là hàng tồn kho của đơn vị.");
        var r = await ProductionOrderEndpoints.CreateInTxAsync(conn, tx, companyId, userId, new ProductionOrderInput(null, i.OrderDate.Date, i.DueDate?.Date, i.JobId ?? of.JobId, i.WarehouseId ?? of.Wh, i.FinishedWarehouseId ?? of.Fin,
            i.Description ?? $"Làm lại {item.Code}{(of.Id == 0 ? "" : $" của lệnh {of.Code}")}", [new ProductionLineInput(i.ItemId, i.Quantity, null)], PlantId: of.PlantId) { Rework = new(i.OfOrderId, i.Seqs ?? [], mats) });
        if (i.NcrId is int ncr && await conn.ExecuteAsync("update ncrs set rework_order_id = @id, treatment = coalesce(treatment, 'rework') where id = @ncr and company_id = @companyId and status = 'open'", new { id = r.Id, ncr, companyId }, tx) == 0)
            throw new ErpException("Phiếu không phù hợp không còn mở.");
        return r;
    }

    /// <summary>Vật tư, công đoạn của dòng lệnh làm lại. Công đoạn cuối được chọn thì không đặt kiểm (kiểm khi nhập kho thành phẩm).</summary>
    public static async Task SnapshotAsync(IDbConnection conn, IDbTransaction tx, int companyId, int orderId, int lineId, int itemId, int? plantId, ReworkPlan plan)
    {
        await conn.ExecuteAsync("insert into production_order_materials(order_id, line_id, material_id, per_unit, fixed_qty) values (@orderId, @lineId, @ItemId, @PerUnit, 0)",
            plan.Materials.Prepend(new ReworkMaterialInput(itemId, 1)).Select(m => new { orderId, lineId, m.ItemId, m.PerUnit }).ToList(), tx);
        if (plan.Seqs.Count == 0) return;
        var seqs = plan.Seqs.Distinct().ToArray();
        // Lệnh gốc có công đoạn thì lấy ở lệnh gốc (đúng cách đã làm), không thì quy trình hiện hành.
        var n = plan.OfOrderId is null ? 0 : await conn.ExecuteAsync("""
            insert into production_order_operations(order_id, line_id, seq, name, work_center_id, setup_hours, run_hours, crew, machines, move_days, note, qc_required, qc_plan_id, setup_group_id)
            select @orderId, @lineId, p.seq, p.name, p.work_center_id, p.setup_hours, p.run_hours, p.crew, p.machines, p.move_days, p.note, p.qc_required and p.seq < @last, p.qc_plan_id, p.setup_group_id
            from production_order_operations p where p.line_id = (select l.id from production_order_lines l where l.order_id = @OfOrderId and l.item_id = @itemId order by l.line_no limit 1) and p.seq = any(@seqs)
            """, new { orderId, lineId, plan.OfOrderId, itemId, seqs, last = seqs.Max() }, tx);
        if (n == 0)
            n = await conn.ExecuteAsync($"""
                insert into production_order_operations(order_id, line_id, seq, name, work_center_id, setup_hours, run_hours, crew, machines, move_days, note, qc_required, qc_plan_id, setup_group_id)
                select @orderId, @lineId, r.seq, r.name, r.work_center_id, r.setup_hours, r.run_hours, r.crew, r.machines, r.move_days, r.note, r.qc_required and r.seq < @last, r.qc_plan_id, r.setup_group_id
                from routing_operations r where r.company_id = @companyId and r.item_id = @itemId and r.seq = any(@seqs) and {PlantStore.RoutingAt("r", "@plantId")}
                """, new { orderId, lineId, companyId, itemId, plantId, seqs, last = seqs.Max() }, tx);
        if (n != seqs.Length) throw new ErpException("Có công đoạn không thuộc lệnh gốc hoặc quy trình của sản phẩm.");
    }

    /// <summary>Huỷ xử lý hàng không đạt: xoá lệnh làm lại đã lập theo, nếu lệnh chưa làm gì.</summary>
    public static async Task DeleteAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int orderId)
    {
        var o = await conn.QuerySingleOrDefaultAsync<(string? Code, bool Used)>("""
            select code, exists(select 1 from vouchers where production_order_id = o.id) or exists(select 1 from production_completions where order_id = o.id) or exists(select 1 from production_operation_reports where order_id = o.id)
            from production_orders o where id = @orderId for update
            """, new { orderId }, tx);
        if (o.Code is null) return;
        if (o.Used) throw new ErpException($"Lệnh làm lại {o.Code} đã có phiếu kho, báo cáo công đoạn hoặc báo hoàn thành. Xoá các phần đó trước.", 409);
        await conn.ExecuteAsync("delete from production_orders where id = @orderId", new { orderId }, tx);
    }
}
