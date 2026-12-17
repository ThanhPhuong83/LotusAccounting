using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PlantSettingsInput(bool Enabled, bool Costing = true);
public sealed record PlantInput(string? Code, string? Name, string? Address, bool IsDefault, bool IsActive, int? JobId, int? MaterialWarehouseId, int? FinishedWarehouseId, string? Note,
    int[]? WarehouseIds = null, int[]? WorkCenterIds = null);
public sealed record ItemPlantInput(int PlantId, string? Source, int? SourcePlantId, int TransferDays, int? BomId);
public sealed record ItemPlantsInput(List<ItemPlantInput>? Plants);

/// <summary>Nhiều nhà máy (270): bật / tắt, danh mục nhà máy và kho, trung tâm thuộc nhà máy, nơi làm và cách lấy hàng của mặt hàng ở từng nhà máy.</summary>
public static class PlantEndpoints
{
    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private static Task LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId)
        => conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('plants:' || @companyId))", new { companyId }, tx);

    /// <summary>Vụ việc tập hợp chi phí của nhà máy chưa có: dùng vụ việc cùng mã nếu có, không thì lập mới.</summary>
    private static async Task EnsureJobsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId)
    {
        foreach (var p in (await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from plants where company_id = @companyId and job_id is null", new { companyId }, tx)).ToList())
        {
            var job = await conn.ExecuteScalarAsync<int?>("select id from jobs j where company_id = @companyId and code = @Code and not exists(select 1 from plants where job_id = j.id)", new { companyId, p.Code }, tx);
            if (job is null)
            {
                var code = p.Code;
                for (var n = 2; await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where company_id = @companyId and code = @code)", new { companyId, code }, tx); n++) code = $"{p.Code}-{n}";
                job = await conn.ExecuteScalarAsync<int>("insert into jobs(company_id, code, name) values (@companyId, @code, @name) returning id", new { companyId, code, name = $"Chi phí sản xuất {p.Name}" }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "create", "jobs", job.Value, $"{code}: vụ việc tập hợp chi phí của nhà máy");
            }
            await conn.ExecuteAsync("update plants set job_id = @job where id = @Id", new { job, p.Id }, tx);
        }
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/plants").RequireAuthorization().CompanyScope();

        // Mọi người dùng: web ẩn / hiện ô nhà máy theo đây.
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (await PlantStore.ContextAsync(conn, null, companyId) is not { } x) return Results.Ok(new { enabled = false, costing = true, plants = Array.Empty<object>() });
            var wcs = (await conn.QueryAsync<(int Id, string Code, int Plant)>("select id, code, plant_id from work_centers where company_id = @companyId and plant_id is not null order by code", new { companyId })).ToLookup(w => w.Plant);
            var whs = (await conn.QueryAsync<(int Id, string Code, int Plant)>("select id, code, plant_id from warehouses where company_id = @companyId and plant_id is not null and not is_transit order by code", new { companyId })).ToLookup(w => w.Plant);
            var more = (await conn.QueryAsync<(int Id, string? Address, string? Note, string? Job)>("select p.id, p.address, p.note, j.code from plants p left join jobs j on j.id = p.job_id where p.company_id = @companyId", new { companyId })).ToDictionary(p => p.Id);
            return Results.Ok(new
            {
                enabled = true, costing = x.Costing,
                plants = x.Plants.Select(p => new
                {
                    id = p.Id, code = p.Code, name = p.Name, address = more[p.Id].Address, note = more[p.Id].Note, is_default = p.IsDefault, is_active = p.IsActive, job_id = p.JobId, job_code = more[p.Id].Job,
                    material_warehouse_id = p.MaterialWh, finished_warehouse_id = p.FinishedWh,
                    warehouses = whs[p.Id].Select(w => new { id = w.Id, code = w.Code }), work_centers = wcs[p.Id].Select(w => new { id = w.Id, code = w.Code }),
                }),
            });
        }).ScopeAware();

        g.MapPut("/settings", async (HttpContext ctx, Db db, PlantSettingsInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var was = await PlantStore.OnAsync(conn, tx, companyId);
            if (!i.Enabled && was)
            {
                var n = await conn.ExecuteScalarAsync<int>("select count(*)::int from plants where company_id = @companyId and is_active", new { companyId }, tx);
                if (n > 1) throw new ErpException($"Đang dùng {n} nhà máy nên chưa tắt được. Chuyển kho, trung tâm về một nhà máy và ngừng dùng các nhà máy còn lại trước.", 409);
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from plant_transfers where company_id = @companyId and status = 'open')", new { companyId }, tx))
                    throw new ErpException("Còn lệnh điều chuyển chưa xong. Kết thúc hoặc huỷ trước khi tắt.", 409);
            }
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, multi_plant, plant_costing, updated_by, updated_at) values (@companyId, @Enabled, @Costing, @userId, now())
                on conflict (company_id) do update set multi_plant = excluded.multi_plant, plant_costing = excluded.plant_costing, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, i.Enabled, i.Costing, userId }, tx);
            if (i.Enabled)
            {
                await conn.ExecuteAsync("""
                    insert into plants(company_id, code, name, is_default) select @companyId, 'NM1', 'Nhà máy chính', true where not exists(select 1 from plants where company_id = @companyId);
                    update warehouses w set plant_id = d.id from plants d where d.company_id = @companyId and d.is_default and w.company_id = @companyId and w.plant_id is null;
                    update work_centers w set plant_id = d.id from plants d where d.company_id = @companyId and d.is_default and w.company_id = @companyId and w.plant_id is null;
                    update production_orders o set plant_id = coalesce((select w.plant_id from warehouses w where w.id = coalesce(o.warehouse_id, o.finished_warehouse_id)), d.id)
                        from plants d where d.company_id = @companyId and d.is_default and o.company_id = @companyId and o.plant_id is null;
                    update production_plans p set plant_id = coalesce((select w.plant_id from warehouses w where w.id = p.warehouse_id), d.id)
                        from plants d where d.company_id = @companyId and d.is_default and p.company_id = @companyId and p.plant_id is null;
                    """, new { companyId }, tx);
                if (i.Costing) await EnsureJobsAsync(conn, tx, companyId, userId);
            }
            await Audit.WriteAsync(conn, tx, companyId, userId, "update", "company_settings", companyId, i.Enabled ? $"Nhiều nhà máy: bật, giá thành {(i.Costing ? "riêng từng nhà máy" : "tính chung")}" : "Nhiều nhà máy: tắt");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("", async (HttpContext ctx, Db db, PlantInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, null, i) })).RequirePerm(Perm.CatEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, PlantInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, id, i) })).RequirePerm(Perm.CatEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var p = await conn.QuerySingleOrDefaultAsync<(string? Code, bool Default)>("select code, is_default from plants where id = @id and company_id = @companyId", new { id, companyId }, tx);
            if (p.Code is null) throw new ErpException("Không tìm thấy nhà máy.", 404);
            if (p.Default) throw new ErpException("Không xoá nhà máy mặc định. Chọn nhà máy khác làm mặc định trước.", 409);
            var used = await conn.ExecuteScalarAsync<string?>("""
                select case when exists(select 1 from warehouses where plant_id = @id) then 'kho' when exists(select 1 from work_centers where plant_id = @id) then 'trung tâm công việc'
                            when exists(select 1 from production_orders where plant_id = @id) then 'lệnh sản xuất' when exists(select 1 from production_plans where plant_id = @id) then 'kế hoạch sản xuất'
                            when exists(select 1 from plant_transfers where from_plant_id = @id or to_plant_id = @id) then 'lệnh điều chuyển'
                            when exists(select 1 from item_plants where source_plant_id = @id) then 'mặt hàng lấy từ nhà máy này' end
                """, new { id }, tx);
            if (used is not null) throw new ErpException($"Nhà máy {p.Code} đang có {used} nên không xoá được. Bỏ chọn Đang dùng thay vì xoá.", 409);
            await conn.ExecuteAsync("delete from plants where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "plants", id, p.Code);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- mặt hàng ở từng nhà máy
        g.MapGet("/items", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select x.item_id, i.code as item_code, i.name as item_name, i.unit, x.plant_id, p.code as plant_code, x.source, x.source_plant_id, s.code as source_plant_code, x.transfer_days, x.bom_id, b.code as bom_code
                from item_plants x join items i on i.id = x.item_id join plants p on p.id = x.plant_id left join plants s on s.id = x.source_plant_id left join boms b on b.id = x.bom_id
                where x.company_id = @companyId order by i.code, p.code
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView);

        g.MapPut("/items/{itemId:int}", async (HttpContext ctx, Db db, int itemId, ItemPlantsInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var x = await PlantStore.ContextAsync(conn, tx, companyId) ?? throw new ErpException("Đơn vị chưa bật nhiều nhà máy.");
            var item = await conn.QuerySingleOrDefaultAsync<(string? Code, string Type)>("select code, item_type from items where id = @itemId and company_id = @companyId", new { itemId, companyId }, tx);
            if (item.Code is null || item.Type == "service") throw new ErpException("Mặt hàng phải là hàng có theo dõi kho của đơn vị.");
            var list = (i.Plants ?? []).Select(p => p with { Source = string.IsNullOrWhiteSpace(p.Source) ? "auto" : p.Source.Trim() }).ToList();
            if (list.GroupBy(p => p.PlantId).Any(p => p.Count() > 1)) throw new ErpException("Mỗi nhà máy chỉ khai một dòng.");
            foreach (var p in list)
            {
                var code = x.Get(p.PlantId).Code;
                if (p.Source is not ("auto" or "make" or "buy" or "transfer")) throw new ErpException($"{code}: cách lấy hàng không hợp lệ.");
                if (p.Source == "transfer" && (p.SourcePlantId is not int s || x.Get(s).Id == p.PlantId)) throw new ErpException($"{code}: chọn nhà máy cấp hàng, khác chính nó.");
                if (p.TransferDays is < 0 or > 365) throw new ErpException($"{code}: số ngày vận chuyển từ 0 đến 365.");
                if (p.BomId is int b && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from boms where id = @b and product_id = @itemId and kind = 'production' and is_active)", new { b, itemId }, tx))
                    throw new ErpException($"{code}: bộ định mức không thuộc mặt hàng này hoặc đã ngừng dùng.");
            }
            // A lấy của B, B lại lấy của A thì không nơi nào làm ra hàng.
            var next = list.Where(p => p.Source == "transfer").ToDictionary(p => p.PlantId, p => p.SourcePlantId!.Value);
            foreach (var start in next.Keys)
            {
                var at = start;
                for (var n = 0; n <= next.Count && next.TryGetValue(at, out var to); n++)
                    if ((at = to) == start || n == next.Count)
                        throw new ErpException($"{item.Code}: các nhà máy lấy hàng vòng quanh nhau, không nơi nào làm hoặc mua. Chọn ít nhất một nhà máy Sản xuất hoặc Mua.");
            }
            await conn.ExecuteAsync("delete from item_plants where item_id = @itemId", new { itemId }, tx);
            await conn.ExecuteAsync("""
                insert into item_plants(company_id, item_id, plant_id, source, source_plant_id, transfer_days, bom_id) values (@companyId, @itemId, @PlantId, @Source, @from, @days, @BomId)
                """, list.Where(p => p.Source != "auto" || p.BomId is not null).Select(p => new
            {
                companyId, itemId, p.PlantId, p.Source, from = p.Source == "transfer" ? p.SourcePlantId : null, days = p.Source == "transfer" ? p.TransferDays : 0, p.BomId,
            }).ToList(), tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "item_plants", itemId,
                $"{item.Code}: {string.Join(", ", list.Select(p => $"{x.Get(p.PlantId).Code} {p.Source}{(p.Source == "transfer" ? " từ " + x.Get(p.SourcePlantId!.Value).Code : "")}"))}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);
    }

    private static async Task<int> SaveAsync(HttpContext ctx, Db db, int? id, PlantInput i)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        var code = Clean(i.Code, 20, "Mã nhà máy") ?? throw new ErpException("Nhập mã nhà máy.");
        var name = Clean(i.Name, 200, "Tên nhà máy") ?? throw new ErpException("Nhập tên nhà máy.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await LockAsync(conn, tx, companyId);
        var x = await PlantStore.ContextAsync(conn, tx, companyId) ?? throw new ErpException("Đơn vị chưa bật nhiều nhà máy.");
        var old = id is int k ? x.Get(k) : null;
        if (x.Plants.Any(p => p.Id != id && string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase))) throw new ErpException($"Mã nhà máy {code} đã có.", 409);
        if (old is { IsDefault: true } && (!i.IsDefault || !i.IsActive)) throw new ErpException("Nhà máy mặc định phải đang dùng. Muốn đổi thì chọn nhà máy khác làm mặc định.");
        if (i.IsDefault && !i.IsActive) throw new ErpException("Nhà máy mặc định phải đang dùng.");
        if (old is not null && !i.IsActive && await conn.ExecuteScalarAsync<string?>("""
                select case when exists(select 1 from production_orders where plant_id = @id and status = 'open') then 'lệnh sản xuất đang thực hiện'
                            when exists(select 1 from plant_transfers where (from_plant_id = @id or to_plant_id = @id) and status = 'open') then 'lệnh điều chuyển chưa xong'
                            when exists(select 1 from item_plants where source_plant_id = @id) then 'mặt hàng nhà máy khác đang lấy từ đây' end
                """, new { id }, tx) is { } busy)
            throw new ErpException($"Nhà máy {old.Code} còn {busy} nên chưa ngừng dùng được.", 409);
        if (i.JobId is int job)
        {
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @job and company_id = @companyId)", new { job, companyId }, tx)) throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
            if (x.Plants.FirstOrDefault(p => p.Id != id && p.JobId == job) is { } dup) throw new ErpException($"Vụ việc này đang tập hợp chi phí của nhà máy {dup.Code}.");
        }
        if (i.IsDefault && old is not { IsDefault: true }) await conn.ExecuteAsync("update plants set is_default = false where company_id = @companyId", new { companyId }, tx);
        var row = new { id, companyId, code, name, address = Clean(i.Address, 500, "Địa chỉ"), i.IsDefault, i.IsActive, i.JobId, note = Clean(i.Note, 500, "Ghi chú") };
        var pid = id ?? await conn.ExecuteScalarAsync<int>("""
            insert into plants(company_id, code, name, address, is_default, is_active, job_id, note) values (@companyId, @code, @name, @address, @IsDefault, @IsActive, @JobId, @note) returning id
            """, row, tx);
        if (id is not null)
            await conn.ExecuteAsync("update plants set code = @code, name = @name, address = @address, is_default = @IsDefault, is_active = @IsActive, job_id = coalesce(@JobId, job_id), note = @note where id = @id", row, tx);

        // Kho, trung tâm chuyển sang nhà máy này. Bỏ khỏi đây nghĩa là trả về nhà máy mặc định.
        var home = i.IsDefault ? pid : x.Default.Id;
        foreach (var (table, ids, label) in new[] { ("warehouses", i.WarehouseIds, "kho"), ("work_centers", i.WorkCenterIds, "trung tâm công việc") })
        {
            if (ids is null) continue;
            var want = ids.Distinct().ToArray();
            if (await conn.ExecuteScalarAsync<int>($"select count(*)::int from {table} where company_id = @companyId and id = any(@want)", new { companyId, want }, tx) != want.Length)
                throw new ErpException($"Có {label} không thuộc đơn vị đang làm việc.");
            var transit = table == "warehouses" ? " and not is_transit" : "";
            if (pid == home && await conn.ExecuteScalarAsync<string?>($"select code from {table} where plant_id = @pid{transit} and not (id = any(@want)) order by code limit 1", new { pid, want }, tx) is { } stay)
                throw new ErpException($"{stay} đang thuộc nhà máy mặc định. Muốn chuyển đi thì mở nhà máy nhận và chọn ở đó.");
            var moving = (await conn.QueryAsync<(int Id, string Code)>($"""
                select id, code from {table} where company_id = @companyId{transit} and (id = any(@want) and plant_id is distinct from @pid or plant_id = @pid and not (id = any(@want))) order by code
                """, new { companyId, want, pid }, tx)).ToList();
            if (moving.Count == 0) continue;
            var mids = moving.Select(m => m.Id).ToArray();
            var open = await conn.ExecuteScalarAsync<string?>(table == "warehouses"
                ? """
                  select x.t from (select 'lệnh sản xuất ' || code as t from production_orders where status = 'open' and (warehouse_id = any(@mids) or finished_warehouse_id = any(@mids))
                  union all select 'lệnh điều chuyển ' || transfer_no from plant_transfers where status = 'open' and (from_warehouse_id = any(@mids) or to_warehouse_id = any(@mids))) x limit 1
                  """
                : "select 'lệnh sản xuất ' || o.code from production_order_operations q join production_orders o on o.id = q.order_id where o.status = 'open' and not q.closed and q.work_center_id = any(@mids) limit 1", new { mids }, tx);
            if (open is not null) throw new ErpException($"Không chuyển {label} {string.Join(", ", moving.Select(m => m.Code))} sang nhà máy khác khi còn {open} đang dùng.", 409);
            await conn.ExecuteAsync($"update {table} set plant_id = case when id = any(@want) then @pid else @home end where id = any(@mids)", new { want, pid, home, mids }, tx);
        }
        foreach (var w in new[] { i.MaterialWarehouseId, i.FinishedWarehouseId }.OfType<int>())
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @w and plant_id = @pid and not is_transit)", new { w, pid }, tx))
                throw new ErpException("Kho vật tư, kho thành phẩm mặc định phải là kho của nhà máy này.");
        await conn.ExecuteAsync("""
            update plants set material_warehouse_id = @m, finished_warehouse_id = @f where id = @pid;
            update plants p set material_warehouse_id = null from warehouses w where p.company_id = @companyId and w.id = p.material_warehouse_id and w.plant_id <> p.id;
            update plants p set finished_warehouse_id = null from warehouses w where p.company_id = @companyId and w.id = p.finished_warehouse_id and w.plant_id <> p.id;
            """, new { pid, companyId, m = i.MaterialWarehouseId, f = i.FinishedWarehouseId }, tx);
        if (x.Costing) await EnsureJobsAsync(conn, tx, companyId, userId);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "plants", pid, code);
        await tx.CommitAsync();
        return pid;
    }
}
