using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Nhiều nhà máy (270), phần dùng chung: đơn vị có bật không, kho thuộc nhà máy nào, mặt hàng lấy hàng ở từng nhà máy bằng cách nào, quy trình theo nhà máy.</summary>
public static class PlantStore
{
    public sealed record PlantRow(int Id, string Code, string Name, bool IsDefault, bool IsActive, int? JobId, int? MaterialWh, int? FinishedWh);
    public sealed record SourceRow(int ItemId, int PlantId, string Source, int? FromPlantId, int TransferDays, int? BomId);

    /// <summary>Số liệu nhà máy của đơn vị đang bật tính năng.</summary>
    public sealed class Context
    {
        public required List<PlantRow> Plants { get; init; }
        public required Dictionary<int, int> WarehousePlant { get; init; }
        public required Dictionary<(int ItemId, int PlantId), SourceRow> Sources { get; init; }
        public required bool Costing { get; init; }

        public PlantRow Default => Plants.First(p => p.IsDefault);
        public PlantRow Get(int id) => Plants.FirstOrDefault(p => p.Id == id) ?? throw new ErpException("Không tìm thấy nhà máy.", 404);
        public int[] Warehouses(int plantId) => [.. WarehousePlant.Where(w => w.Value == plantId).Select(w => w.Key)];
        public SourceRow? Source(int itemId, int plantId) => Sources.GetValueOrDefault((itemId, plantId));

        /// <summary>Nhà máy nhận nhu cầu, nguồn chưa ghi kho của mặt hàng: nơi duy nhất khai là tự sản xuất, không có thì nhà máy mặc định.</summary>
        public int Home(int itemId)
            => Plants.Where(p => p.IsActive && Source(itemId, p.Id)?.Source == "make").Select(p => p.Id).ToList() is [var only] ? only : Default.Id;

        public int Of(int? warehouseId, int itemId) => warehouseId is int w && WarehousePlant.TryGetValue(w, out var p) ? p : Home(itemId);
    }

    public static async Task<bool> OnAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => await conn.ExecuteScalarAsync<bool?>("select multi_plant from company_settings where company_id = @companyId", new { companyId }, tx) ?? false;

    /// <summary>null = đơn vị không bật nhiều nhà máy.</summary>
    public static async Task<Context?> ContextAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        if (!await OnAsync(conn, tx, companyId)) return null;
        return new Context
        {
            Plants = (await conn.QueryAsync<PlantRow>("""
                select id as "Id", code as "Code", name as "Name", is_default as "IsDefault", is_active as "IsActive", job_id as "JobId", material_warehouse_id as "MaterialWh", finished_warehouse_id as "FinishedWh"
                from plants where company_id = @companyId order by code
                """, new { companyId }, tx)).ToList(),
            WarehousePlant = (await conn.QueryAsync<(int Id, int Plant)>("select id, plant_id from warehouses where company_id = @companyId and plant_id is not null and not is_transit", new { companyId }, tx))
                .ToDictionary(x => x.Id, x => x.Plant),
            Sources = (await conn.QueryAsync<SourceRow>("""
                select item_id as "ItemId", plant_id as "PlantId", source as "Source", source_plant_id as "FromPlantId", transfer_days as "TransferDays", bom_id as "BomId"
                from item_plants where company_id = @companyId
                """, new { companyId }, tx)).ToDictionary(s => (s.ItemId, s.PlantId)),
            Costing = await conn.ExecuteScalarAsync<bool>("select plant_costing from company_settings where company_id = @companyId", new { companyId }, tx),
        };
    }

    /// <summary>
    /// Điều kiện chọn quy trình cho nhà máy (bí danh bảng routing_operations do mã nguồn viết; plant là tham số int, null = không theo nhà máy): có quy trình riêng thì lấy riêng,
    /// không thì lấy quy trình chung với điều kiện mọi trung tâm của nó thuộc nhà máy đó.
    /// </summary>
    public static string RoutingAt(string alias, string plant) => $"""
        (case when {plant}::int is null then {alias}.plant_id is null
              when exists(select 1 from routing_operations rx where rx.item_id = {alias}.item_id and rx.plant_id = {plant}::int) then {alias}.plant_id = {plant}::int
              else {alias}.plant_id is null and not exists(select 1 from routing_operations ry join work_centers wy on wy.id = ry.work_center_id
                       where ry.item_id = {alias}.item_id and ry.plant_id is null and wy.plant_id is distinct from {plant}::int) end)
        """;

    /// <summary>
    /// Lệnh sản xuất: xác định nhà máy (người dùng chọn, không thì theo kho), kiểm kho thuộc nhà máy, điền vụ việc tập hợp chi phí khi tính giá thành riêng từng nhà máy.
    /// </summary>
    public static async Task<ProductionOrderInput> FillOrderAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? orderId, ProductionOrderInput i)
    {
        if (await ContextAsync(conn, tx, companyId) is not { } x) return i with { PlantId = null };
        var kept = orderId is int id ? await conn.ExecuteScalarAsync<int?>("select plant_id from production_orders where id = @id and company_id = @companyId", new { id, companyId }, tx) : null;
        var byWh = new[] { i.WarehouseId, i.FinishedWarehouseId }.OfType<int>().Select(w => (int?)x.WarehousePlant.GetValueOrDefault(w)).FirstOrDefault(p => p is > 0);
        var plant = x.Get(i.PlantId ?? kept ?? byWh ?? x.Default.Id);
        if (!plant.IsActive && plant.Id != kept) throw new ErpException($"Nhà máy {plant.Code} đã ngừng dùng.");
        var wh = i.WarehouseId ?? plant.MaterialWh;
        var fin = i.FinishedWarehouseId ?? plant.FinishedWh;
        foreach (var w in new[] { wh, fin }.OfType<int>())
            if (x.WarehousePlant.TryGetValue(w, out var p) && p != plant.Id)
                throw new ErpException($"Kho {await conn.ExecuteScalarAsync<string>("select code from warehouses where id = @w", new { w }, tx)} thuộc nhà máy {x.Get(p).Code}, lệnh làm ở {plant.Code}. Chọn kho của {plant.Code} hoặc lập lệnh điều chuyển.");
        var job = i.JobId;
        if (x.Costing)
        {
            job ??= plant.JobId;
            // Vụ việc của nhà máy khác, hoặc vụ việc đang gom chi phí lệnh của nhà máy khác: chi phí hai nhà máy lẫn vào nhau, không tách được giá thành.
            if (job is int j && (x.Plants.FirstOrDefault(p => p.JobId == j && p.Id != plant.Id)?.Code ?? await conn.ExecuteScalarAsync<string?>("""
                    select p.code from production_orders o join plants p on p.id = o.plant_id where o.company_id = @companyId and o.job_id = @j and o.plant_id <> @plant and o.status <> 'cancelled' and o.id <> coalesce(@orderId, 0) limit 1
                    """, new { companyId, j, plant = plant.Id, orderId }, tx)) is { } other)
                throw new ErpException($"Vụ việc này đang tập hợp chi phí của nhà máy {other}. Giá thành tính riêng từng nhà máy nên mỗi nhà máy dùng vụ việc riêng.");
        }
        return i with { PlantId = plant.Id, WarehouseId = wh, FinishedWarehouseId = fin, JobId = job, Lines = [.. (i.Lines ?? []).Select(l => l.BomId is null && x.Source(l.ItemId, plant.Id)?.BomId is int b ? l with { BomId = b } : l)] };
    }

    /// <summary>Vụ việc chung của nhà máy → các vụ việc của lệnh thuộc nhà máy đó: chi phí chung của nhà máy chỉ phân bổ trong nhà máy. null = không tính riêng.</summary>
    public static async Task<Dictionary<int, HashSet<int>>?> CostScopeAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        if (await ContextAsync(conn, tx, companyId) is not { Costing: true } x) return null;
        var jobs = (await conn.QueryAsync<(int Plant, int Job)>("select distinct plant_id, job_id from production_orders where company_id = @companyId and plant_id is not null and job_id is not null", new { companyId }, tx)).ToLookup(r => r.Plant, r => r.Job);
        return x.Plants.Where(p => p.JobId is not null).ToDictionary(p => p.JobId!.Value, p => jobs[p.Id].Append(p.JobId!.Value).ToHashSet());
    }

    // ================================================================ hoạch định: khoá (mặt hàng, nhà máy)

    /// <summary>
    /// Mỗi cặp (mặt hàng, nhà máy) là một "mặt hàng" riêng khi hoạch định mọi nhà máy cùng lúc. Một nhà máy hoặc không bật nhiều nhà máy: khoá chính là mã mặt hàng.
    /// </summary>
    public sealed class Keys(bool split)
    {
        private readonly Dictionary<(int, int), int> _ids = [];
        private readonly List<(int Item, int Plant)> _back = [];

        public int Of(int itemId, int plantId)
        {
            if (!split) return itemId;
            if (_ids.TryGetValue((itemId, plantId), out var k)) return k;
            _back.Add((itemId, plantId));
            return _ids[(itemId, plantId)] = _back.Count;
        }

        public (int ItemId, int? PlantId) Back(int key) => split ? (_back[key - 1].Item, _back[key - 1].Plant) : (key, null);
    }
}
