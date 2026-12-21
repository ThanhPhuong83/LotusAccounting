using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="BomId">Bộ định mức (263); null = bộ mặc định tại ngày lệnh; khi sửa lệnh null = giữ định mức đã chụp.</param>
public sealed record ProductionLineInput(int ItemId, decimal Quantity, string? Note, int? BomId = null);
public sealed record ProductionOrderInput(string? Code, DateTime OrderDate, DateTime? DueDate, int? JobId, int? WarehouseId, int? FinishedWarehouseId,
    string? Description, List<ProductionLineInput> Lines, int? Priority = null, int? PlantId = null)
{
    /// <summary>Đơn nhận gia công (271), chỉ mã nguồn đặt: thành phẩm là hàng của khách, không nhập kho.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int? TollOrderId { get; init; }

    /// <summary>Lệnh làm lại (272), chỉ mã nguồn đặt: vật tư là chính hàng lỗi cộng vật tư thêm, công đoạn là phần được chọn.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ReworkPlan? Rework { get; init; }
}
public sealed record ProductionStatusInput(string Status);
/// <param name="LotNo">Số lô thành phẩm của lần hoàn thành (159) — thành phẩm theo dõi lô để trống thì tự sinh; <paramref name="ExpiryDate"/> bắt buộc với
/// thành phẩm theo dõi hạn dùng. <paramref name="UnitCost"/> (giá tạm tính, trống = gợi ý), <paramref name="Serials"/>, <paramref name="BinId"/>: chỉ dùng
/// khi đơn vị nhập kho ngay lúc báo hoàn thành (242). Tính giá thành nhập kho từng lần hoàn thành thành một dòng (một lô).</param>
public sealed record CompletionLineInput(int LineId, decimal Quantity, string? Note, string? LotNo = null, DateTime? ExpiryDate = null,
    decimal? UnitCost = null, List<string>? Serials = null, int? BinId = null);
public sealed record CompletionInput(DateTime Date, List<CompletionLineInput> Lines);

/// <summary>
/// Lệnh sản xuất (111): thành phẩm cần sản xuất, định mức NVL chụp lại lúc lập lệnh, phiếu xuất NVL gắn lệnh, báo cáo hoàn thành theo ngày; tiến độ thành
/// phẩm và NVL (định mức, đã xuất, còn phải xuất, vượt định mức). Cuối kỳ màn tính giá thành lấy SL hoàn thành trong tháng (xem <see cref="ProductionOrders"/>).
/// </summary>
public static class ProductionOrderEndpoints
{
    private sealed record Header(int Id, string Code, DateTime OrderDate, DateTime? DueDate, int? JobId, string? JobCode, string? JobName, int? WarehouseId,
        int? FinishedWarehouseId, string Status, string? Description, int Priority, int? PlantId, string? PlantCode, int? TollOrderId, string? TollOrderNo, bool IsRework, int? ReworkOfId, string? ReworkOfCode);
    private sealed record LineRow(int Id, int OrderId, int LineNo, int ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, string? Note,
        decimal Completed, int? BomId, string? Bom);

    private const string HeaderSql = """
        select o.id as "Id", o.code as "Code", o.order_date::timestamp as "OrderDate", o.due_date::timestamp as "DueDate", o.job_id as "JobId",
               j.code as "JobCode", j.name as "JobName", o.warehouse_id as "WarehouseId", o.finished_warehouse_id as "FinishedWarehouseId",
               o.status as "Status", o.description as "Description", o.priority::int as "Priority",
               o.plant_id as "PlantId", pl.code as "PlantCode", o.toll_order_id as "TollOrderId", (select t.order_no from toll_orders t where t.id = o.toll_order_id) as "TollOrderNo", o.is_rework as "IsRework",
               o.rework_of_id as "ReworkOfId", (select x.code from production_orders x where x.id = o.rework_of_id) as "ReworkOfCode"
        from production_orders o left join jobs j on j.id = o.job_id left join plants pl on pl.id = o.plant_id
        """;

    private const string LinesSql = """
        select l.id as "Id", l.order_id as "OrderId", l.line_no as "LineNo", l.item_id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit",
               l.quantity as "Quantity", l.note as "Note",
               coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id), 0) as "Completed",
               bv.bom_id as "BomId", b.code || ' · ' || b.name || ', bản ' || bv.version_no as "Bom"
        from production_order_lines l join items i on i.id = l.item_id left join bom_versions bv on bv.id = l.bom_version_id left join boms b on b.id = bv.bom_id
        where l.order_id = any(@ids) order by l.order_id, l.line_no
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/production-orders").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, string? status, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            var st = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
            await using var conn = await db.OpenAsync();
            var heads = (await conn.QueryAsync<Header>(HeaderSql + """
                 where o.company_id = @companyId and (@st::text is null or o.status = @st)
                   and (@from::date is null or o.order_date >= @from::date) and (@to::date is null or o.order_date <= @to::date)
                 order by o.order_date desc, o.code desc
                """, new { companyId, st, from = from?.Date, to = to?.Date })).ToList();
            var ids = heads.Select(h => h.Id).ToArray();
            var lines = (await conn.QueryAsync<LineRow>(LinesSql, new { ids })).ToLookup(l => l.OrderId);
            var vouchers = (await conn.QueryAsync<(int OrderId, int Count)>(
                "select production_order_id, count(*)::int from vouchers where production_order_id = any(@ids) group by 1", new { ids })).ToDictionary(x => x.OrderId, x => x.Count);
            var today = DateTime.Today;
            return Results.Ok(heads.Select(h =>
            {
                var ls = lines[h.Id].ToList();
                var qty = ls.Select(l => new OrderLineQty(l.Id, l.ItemId, l.Quantity, l.Completed)).ToList();
                return new
                {
                    id = h.Id, code = h.Code, order_date = h.OrderDate, due_date = h.DueDate, job_id = h.JobId, job_code = h.JobCode, job_name = h.JobName,
                    warehouse_id = h.WarehouseId, finished_warehouse_id = h.FinishedWarehouseId, status = h.Status, description = h.Description, priority = h.Priority, plant_id = h.PlantId, plant_code = h.PlantCode, toll_order_id = h.TollOrderId, toll_order_no = h.TollOrderNo, is_rework = h.IsRework, rework_of_id = h.ReworkOfId, rework_of_code = h.ReworkOfCode,
                    products = string.Join(", ", ls.Select(l => $"{l.ItemCode} × {l.Quantity:0.###}")),
                    planned = ls.Sum(l => l.Quantity), completed = ls.Sum(l => l.Completed), percent = ProductionOrders.Percent(qty),
                    overdue = h.Status == "open" && h.DueDate is DateTime d && d < today && ProductionOrders.Percent(qty) < 100,
                    voucher_count = vouchers.GetValueOrDefault(h.Id),
                };
            }));
        }).RequirePerm(Perm.VoucherView);

        // Lệnh đang thực hiện cho ô chọn trên phiếu xuất / nhập kho.
        g.MapGet("/options", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select o.id, o.code, o.status, o.job_id, o.description,
                       (select string_agg(i.code || ' × ' || trim(to_char(l.quantity, 'FM999999999990.###')), ', ' order by l.line_no)
                        from production_order_lines l join items i on i.id = l.item_id where l.order_id = o.id) as products
                from production_orders o where o.company_id = @companyId order by o.order_date desc, o.code desc
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView).ScopeEmpty();

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            return Results.Ok(await DetailAsync(conn, companyId, id));
        }).RequirePerm(Perm.VoucherView);

        // Vật tư còn phải xuất của lệnh so với tồn kho xuất, kèm vật tư được thay còn tồn và gợi ý khi thiếu (265). Người lập quyết định, phần mềm không tự thay.
        g.MapGet("/{id:int}/issue-plan", async (HttpContext ctx, Db db, int id, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            var d = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var h = await conn.QuerySingleOrDefaultAsync<Header>(HeaderSql + " where o.id = @id and o.company_id = @companyId", new { id, companyId }) ?? throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
            var qty = (await conn.QueryAsync<LineRow>(LinesSql, new { ids = new[] { id } })).Select(l => new OrderLineQty(l.Id, l.ItemId, l.Quantity, l.Completed)).ToList();
            var om = (await LoadMaterialsAsync(conn, null, new Dictionary<int, List<OrderLineQty>> { [id] = qty }))[id];
            var need = om.Materials.Where(m => m.ToIssue > 0).ToList();
            List<(int SubstituteId, decimal Factor, DateTime? From, DateTime? To)> Allowed(int m) => [.. om.Options[m].Where(s => (s.From is null || s.From <= d) && (s.To is null || s.To >= d))];
            var ids = need.SelectMany(m => Allowed(m.MaterialId).Select(s => s.SubstituteId).Append(m.MaterialId)).Distinct().ToArray();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)", new { ids })).ToDictionary(x => x.Id);
            var stock = await BomStore.OnHandAsync(conn, null, companyId, ids, h.WarehouseId is int w ? [w] : null, d);
            // Giữ phần vật tư chính của mọi dòng trước, phần còn lại mới đem đi thay.
            var left = ids.ToDictionary(x => x, x => stock.GetValueOrDefault(x) - Math.Min(Math.Max(0, stock.GetValueOrDefault(x)), need.Where(m => m.MaterialId == x).Sum(m => m.ToIssue)));
            return Results.Ok(need.OrderBy(m => items[m.MaterialId].Code, StringComparer.Ordinal).Select(m =>
            {
                var subs = Allowed(m.MaterialId);
                var s = ProductionOrders.Suggest(m.ToIssue, stock.GetValueOrDefault(m.MaterialId), subs.Select(x => (x.SubstituteId, x.Factor, left[x.SubstituteId])));
                foreach (var (sid, q) in s.Substitutes) left[sid] -= q;
                var it = items[m.MaterialId];
                return new
                {
                    item_id = m.MaterialId, item_code = it.Code, item_name = it.Name, unit = it.Unit, to_issue = m.ToIssue, on_hand = stock.GetValueOrDefault(m.MaterialId), suggest = s.Main,
                    substitutes = subs.Select(x => new
                    {
                        item_id = x.SubstituteId, item_code = items[x.SubstituteId].Code, item_name = items[x.SubstituteId].Name, unit = items[x.SubstituteId].Unit, factor = x.Factor,
                        on_hand = stock.GetValueOrDefault(x.SubstituteId), suggest = s.Substitutes.FirstOrDefault(y => y.SubstituteId == x.SubstituteId).Quantity,
                    }),
                };
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, ProductionOrderInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (id, code) = await CreateInTxAsync(conn, tx, companyId, ctx.UserId(), i);
            await tx.CommitAsync();
            return Results.Ok(new { id, code });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, ProductionOrderInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            i = await PlantStore.FillOrderAsync(conn, tx, companyId, id, await TollStore.FillOrderAsync(conn, tx, companyId, id, i));
            var code = await ValidateAsync(conn, tx, companyId, id, i);
            // Đổi nhà máy (270): định mức, quy trình của nhà máy cũ không còn đúng nên lập lại dòng; đã xuất vật tư, báo cáo thì không đổi.
            var movedPlant = i.PlantId is not null && await conn.ExecuteScalarAsync<int?>("select plant_id from production_orders where id = @id", new { id }, tx) is int was && was != i.PlantId;
            if (movedPlant && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where production_order_id = @id)", new { id }, tx))
                throw new ErpException("Lệnh đã có phiếu xuất, nhập kho nên không đổi nhà máy được. Kết thúc lệnh này rồi lập lệnh ở nhà máy kia.");
            // Lệnh đã xếp theo giờ máy (269): chỉ lập lại lịch khi đổi ngày, thành phẩm hoặc số lượng.
            const string scheduleKey = """
                select concat_ws('|', o.order_date, o.due_date, (select string_agg(l.id || ':' || l.item_id || ':' || l.quantity, ',' order by l.line_no) from production_order_lines l where l.order_id = o.id))
                from production_orders o where o.id = @id
                """;
            var placed = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_operation_days d join production_order_operations p on p.id = d.operation_id where p.order_id = @id)", new { id }, tx);
            var before = placed ? await conn.ExecuteScalarAsync<string>(scheduleKey, new { id }, tx) : null;
            await conn.ExecuteAsync("""
                update production_orders set code = @code, order_date = @d::date, due_date = @due::date, job_id = @JobId, warehouse_id = @WarehouseId,
                    finished_warehouse_id = @FinishedWarehouseId, description = @desc, priority = coalesce(@Priority::smallint, priority), plant_id = @PlantId, updated_by = @userId, updated_at = now()
                where id = @id
                """, new { id, code, d = i.OrderDate.Date, due = i.DueDate?.Date, i.JobId, i.WarehouseId, i.FinishedWarehouseId,
                    desc = Clean(i.Description), i.Priority, i.PlantId, userId = ctx.UserId() }, tx);
            // Cùng thành phẩm, cùng thứ tự: sửa SL / ghi chú tại chỗ (giữ định mức đã chụp, báo hoàn thành theo dòng); SL không nhỏ hơn SL đã hoàn thành.
            // Đổi / bỏ thành phẩm: chỉ khi chưa báo hoàn thành (lập lại dòng, chụp lại định mức).
            var oldLines = (await conn.QueryAsync<(int Id, int ItemId, string Code, decimal Completed, int? BomId)>("""
                select l.id, l.item_id, i.code, coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id), 0), bv.bom_id
                from production_order_lines l join items i on i.id = l.item_id left join bom_versions bv on bv.id = l.bom_version_id where l.order_id = @id order by l.line_no
                """, new { id }, tx)).ToList();
            var isRework = await conn.ExecuteScalarAsync<bool>("select is_rework from production_orders where id = @id", new { id }, tx);
            var sameItems = !movedPlant && oldLines.Count == i.Lines.Count && oldLines.Zip(i.Lines).All(x => x.First.ItemId == x.Second.ItemId);
            if (sameItems)
                foreach (var (old, l) in oldLines.Zip(i.Lines))
                {
                    if (l.Quantity < old.Completed)
                        throw new ErpException($"{old.Code}: số lượng không được nhỏ hơn số đã báo hoàn thành ({old.Completed:0.###}).");
                    await conn.ExecuteAsync("update production_order_lines set quantity = @q, note = @note where id = @lid",
                        new { q = decimal.Round(l.Quantity, 3), note = Clean(l.Note), lid = old.Id }, tx);
                    // Chọn bộ định mức khác: chỉ khi chưa xuất vật tư, chưa báo hoàn thành.
                    if (l.BomId is null || l.BomId == old.BomId || i.TollOrderId is not null || isRework) continue;
                    if (old.Completed > 0) throw new ErpException($"{old.Code}: đã báo hoàn thành, không đổi bộ định mức được.");
                    if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where production_order_id = @id and voucher_type = 'XK')", new { id }, tx))
                        throw new ErpException($"{old.Code}: lệnh đã có phiếu xuất vật tư, không đổi bộ định mức được.");
                    await SnapshotBomAsync(conn, tx, id, old.Id, await BomStore.ForOrderAsync(conn, tx, companyId, l.ItemId, l.BomId, i.OrderDate));
                }
            else
            {
                if (isRework) throw new ErpException("Lệnh làm lại không đổi thành phẩm, nhà máy. Xoá lệnh rồi lập lại.");
                if (oldLines.Any(x => x.Completed > 0))
                    throw new ErpException("Lệnh đã báo hoàn thành: không đổi / bỏ thành phẩm được (chỉ sửa số lượng; muốn đổi hãy xoá các lần báo hoàn thành trước).");
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_operation_reports where order_id = @id)", new { id }, tx))
                    throw new ErpException("Lệnh đã có báo cáo công đoạn: không đổi / bỏ thành phẩm được (chỉ sửa số lượng; muốn đổi hãy xoá các báo cáo công đoạn trước).");
                // Dòng lập từ kế hoạch sản xuất (267): lập lại dòng vẫn giữ gắn với ô kế hoạch.
                var plans = (await conn.QueryAsync<(int ItemId, int PlanId, DateTime Period)>(
                    "select item_id, plan_id, plan_period::timestamp from production_order_lines where order_id = @id and plan_id is not null", new { id }, tx)).ToList();
                await conn.ExecuteAsync("delete from production_order_lines where order_id = @id", new { id }, tx);
                await SaveLinesAsync(conn, tx, companyId, id, i.Lines, i.OrderDate);
                foreach (var x in plans) await ProductionPlanStore.LinkAsync(conn, tx, id, x.PlanId, x.Period, x.ItemId);
            }
            if (before is null || before != await conn.ExecuteScalarAsync<string>(scheduleKey, new { id }, tx)) await RoutingStore.ScheduleOrderAsync(conn, tx, companyId, id);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "production_orders", id, code);
            await tx.CommitAsync();
            return Results.Ok(new { id, code });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("select code from production_orders where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
            var used = await conn.ExecuteScalarAsync<int>("""
                select (select count(*) from vouchers where production_order_id = @id) + (select count(*) from production_completions where order_id = @id)
                     + (select count(*) from production_operation_reports where order_id = @id)
                """, new { id }, tx);
            if (used > 0) throw new ErpException($"Lệnh {code} đã có phiếu xuất NVL / báo hoàn thành / báo cáo công đoạn — không xoá được, hãy chuyển sang Huỷ hoặc Hoàn thành.", 409);
            await TollStore.EnsureStatusAsync(conn, tx, id, null);
            await conn.ExecuteAsync("delete from production_orders where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "production_orders", id, code);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/status", async (HttpContext ctx, Db db, int id, ProductionStatusInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Status is not ("open" or "done" or "cancelled")) throw new ErpException("Trạng thái lệnh không hợp lệ.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("select code from production_orders where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
            if (i.Status == "cancelled" && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_completions where order_id = @id)", new { id }, tx))
                throw new ErpException($"Lệnh {code} đã báo hoàn thành — không huỷ được; hãy chuyển sang Hoàn thành.");
            if (i.Status == "cancelled" && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_operation_reports where order_id = @id)", new { id }, tx))
                throw new ErpException($"Lệnh {code} đã có báo cáo công đoạn (giờ máy / giờ công vào giá thành) — không huỷ được; xoá báo cáo hoặc chuyển sang Hoàn thành.");
            await conn.ExecuteAsync("update production_orders set status = @s, updated_by = @userId, updated_at = now() where id = @id",
                new { s = i.Status, userId = ctx.UserId(), id }, tx);
            await TollStore.EnsureStatusAsync(conn, tx, id, i.Status);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "status", "production_orders", id, $"{code}: {i.Status}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Báo cáo hoàn thành: ngày + SL từng thành phẩm. Tháng đã tính giá thành / đã khoá sổ thì không thêm, không xoá được.
        // Lập lệnh làm lại (272) cho hàng đã hoàn thành, phát hiện lỗi sau.
        g.MapPost("/rework", async (HttpContext ctx, Db db, ReworkOrderInput i) =>
        {
            if (i.OrderDate == default) throw new ErpException("Nhập ngày lập lệnh làm lại.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (id, code) = await ReworkStore.CreateAsync(conn, tx, companyId, ctx.UserId(), i);
            await tx.CommitAsync();
            return Results.Ok(new { id, code });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/completions", async (HttpContext ctx, Db db, TradeService trade, ILoggerFactory logs, int id, CompletionInput i) =>
        {
            var companyId = ctx.CompanyId();
            var lines = (i.Lines ?? []).Where(l => l.Quantity != 0).ToList();
            if (lines.Count == 0) throw new ErpException("Nhập số lượng hoàn thành.");
            if (lines.Any(l => l.Quantity < 0)) throw new ErpException("Số lượng hoàn thành phải lớn hơn 0.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await conn.QuerySingleOrDefaultAsync<(string Code, string Status, DateTime OrderDate)>(
                "select code, status, order_date::timestamp from production_orders where id = @id and company_id = @companyId for update", new { id, companyId }, tx);
            if (o.Code is null) throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
            if (o.Status != "open") throw new ErpException($"Lệnh {o.Code} không còn đang thực hiện — mở lại lệnh trước khi báo hoàn thành.");
            if (i.Date.Date < o.OrderDate) throw new ErpException("Ngày hoàn thành không được trước ngày lập lệnh.");
            await EnsureMonthOpenAsync(conn, tx, companyId, i.Date.Date);
            var valid = (await conn.QueryAsync<(int Id, string Code, decimal Planned, decimal Completed, bool TrackLot, bool TrackExpiry)>("""
                select l.id, i.code, l.quantity, coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id), 0), i.track_lot, i.track_expiry
                from production_order_lines l join items i on i.id = l.item_id where l.order_id = @id
                """, new { id }, tx)).ToDictionary(x => x.Id);
            if (lines.Any(l => !valid.ContainsKey(l.LineId))) throw new ErpException("Dòng thành phẩm không thuộc lệnh.");
            // Thành phẩm có công đoạn (162): hoàn thành do báo cáo công đoạn cuối lập.
            var withOps = (await conn.QueryAsync<int>("select distinct line_id from production_order_operations where order_id = @id", new { id }, tx)).ToHashSet();
            if (lines.FirstOrDefault(l => withOps.Contains(l.LineId)) is { } opLine)
                throw new ErpException($"{valid[opLine.LineId].Code} có công đoạn sản xuất — báo hoàn thành bằng báo cáo công đoạn cuối (tab Công đoạn).");
            // Không vượt SL kế hoạch (tránh báo trùng); sản xuất thêm thì sửa lệnh tăng SL trước.
            foreach (var g in lines.GroupBy(l => l.LineId))
            {
                var v = valid[g.Key];
                if (v.Completed + g.Sum(l => l.Quantity) > v.Planned)
                    throw new ErpException($"{v.Code}: vượt số lượng kế hoạch (còn {Math.Max(0, v.Planned - v.Completed):0.###}) — sản xuất thêm thì sửa lệnh tăng số lượng trước.");
            }
            var receipts = new List<string>();
            var notes = new List<string>();
            var pending = new List<long>();
            foreach (var l in lines)
            {
                var v = valid[l.LineId];
                var cid = await InsertCompletionAsync(conn, tx, companyId, id, i.Date.Date, l, v.Code, v.TrackLot, v.TrackExpiry, ctx.UserId());
                if (await CompletionReceipts.CreateAsync(conn, tx, trade, companyId, ctx.UserId(), cid, l) is { } made)
                {
                    receipts.Add(made.VoucherNo);
                    if (made.Note is not null) notes.Add(made.Note);
                    if (made.PendingRequestId is long rq) pending.Add(rq);
                }
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "complete", "production_orders", id,
                $"{o.Code} {i.Date:dd'/'MM'/'yyyy}{(receipts.Count > 0 ? " — " + string.Join(", ", receipts) : "")}");
            await tx.CommitAsync();
            // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
            await tx.DisposeAsync();
            await conn.DisposeAsync();
            if (pending.Count > 0) await ApprovalEndpoints.NotifyBatchAsync(db, companyId, pending, logs.CreateLogger("Approval"));
            return Results.Ok(new { receipts, notes });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/completions/{cid:int}", async (HttpContext ctx, Db db, int cid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await conn.QuerySingleOrDefaultAsync<(int OrderId, DateTime Date)>("""
                select c.order_id, c.completion_date::timestamp from production_completions c join production_orders o on o.id = c.order_id
                where c.id = @cid and o.company_id = @companyId
                """, new { cid, companyId }, tx);
            if (c.OrderId == 0) throw new ErpException("Không tìm thấy lần báo hoàn thành.", 404);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_operation_reports where completion_id = @cid)", new { cid }, tx))
                throw new ErpException("Lần hoàn thành do báo cáo công đoạn cuối lập — xoá báo cáo công đoạn đó ở tab Công đoạn.", 409);
            await EnsureMonthOpenAsync(conn, tx, companyId, c.Date);
            await CompletionReceipts.DeleteCompletionAsync(conn, tx, companyId, cid);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "uncomplete", "production_orders", c.OrderId, $"{c.Date:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Giá tạm tính gợi ý cho các thành phẩm của lệnh (242); enabled = đơn vị nhập kho ngay khi báo hoàn thành.
        g.MapGet("/{id:int}/provisional-costs", async (HttpContext ctx, Db db, int id, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var lines = (await conn.QueryAsync<(int LineId, int ItemId, int? JobId)>("""
                select l.id, l.item_id, o.job_id from production_order_lines l join production_orders o on o.id = l.order_id
                where o.id = @id and o.company_id = @companyId order by l.line_no
                """, new { id, companyId })).ToList();
            var rows = new List<object>();
            if (s.CompletionReceipt)
                foreach (var l in lines)
                {
                    var (cost, source) = await CompletionReceipts.SuggestAsync(conn, null, companyId, l.ItemId, l.JobId, (date ?? DateTime.Today).Date, s.CompletionPrice);
                    rows.Add(new { line_id = l.LineId, unit_cost = cost, source });
                }
            return Results.Ok(new { enabled = s.CompletionReceipt, lines = rows });
        }).RequirePerm(Perm.VoucherView);

        // SL hoàn thành trong tháng theo vụ việc của lệnh × thành phẩm × kho thành phẩm — để điền vào màn tính giá thành.
        g.MapGet("/completions", async (HttpContext ctx, Db db, int year, int month) =>
        {
            if (month is < 1 or > 12) throw new ErpException("Tháng không hợp lệ.");
            var from = new DateTime(year, month, 1);
            await using var conn = await db.OpenAsync();
            // Đã nhập kho khi báo hoàn thành (242): mỗi lần hoàn thành một dòng, kèm phiếu nhập.
            // Thành phẩm theo dõi lô / hạn dùng (159): mỗi lần hoàn thành một dòng (lô riêng, gắn lần hoàn thành); mặt hàng khác cộng theo vụ việc × kho.
            return Results.Ok(await conn.QueryAsync("""
                select o.job_id, l.item_id, o.finished_warehouse_id as warehouse_id, c.quantity, o.code as orders, c.id as completion_id, c.lot_no, c.expiry_date,
                       v.voucher_no as receipt_no, c.provisional_cost
                from production_completions c join production_order_lines l on l.id = c.line_id join production_orders o on o.id = c.order_id
                join items i on i.id = l.item_id left join vouchers v on v.id = c.receipt_voucher_id
                where o.company_id = @companyId and o.toll_order_id is null and c.completion_date between @from::date and @to::date and (i.track_lot or i.track_expiry or c.receipt_voucher_id is not null)
                union all
                select o.job_id, l.item_id, o.finished_warehouse_id, sum(c.quantity), string_agg(distinct o.code, ', '), null, null, null, null, null
                from production_completions c join production_order_lines l on l.id = c.line_id join production_orders o on o.id = c.order_id
                join items i on i.id = l.item_id
                where o.company_id = @companyId and o.toll_order_id is null and c.completion_date between @from::date and @to::date and not (i.track_lot or i.track_expiry) and c.receipt_voucher_id is null
                group by o.job_id, l.item_id, o.finished_warehouse_id
                order by 1 nulls first, 2, 6
                """, new { companyId = ctx.CompanyId(), from, to = from.AddMonths(1).AddDays(-1) }));
        }).RequirePerm(Perm.VoucherView);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Lập lệnh sản xuất trong giao dịch của bên gọi (không commit) — dùng chung cho màn lệnh và MRP (147).</summary>
    internal static async Task<(int Id, string Code)> CreateInTxAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, int userId,
        ProductionOrderInput i)
    {
        i = await PlantStore.FillOrderAsync(conn, tx, companyId, null, await TollStore.FillOrderAsync(conn, tx, companyId, null, i));
        var code = await ValidateAsync(conn, tx, companyId, null, i);
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into production_orders(company_id, code, order_date, due_date, job_id, warehouse_id, finished_warehouse_id, description, priority, plant_id, toll_order_id, is_rework, rework_of_id, created_by)
            values (@companyId, @code, @d::date, @due::date, @JobId, @WarehouseId, @FinishedWarehouseId, @desc, coalesce(@Priority::smallint, 3), @PlantId, @TollOrderId, @rework, @OfOrderId, @userId)
            returning id
            """, new { companyId, code, d = i.OrderDate.Date, due = i.DueDate?.Date, i.JobId, i.WarehouseId, i.FinishedWarehouseId,
                desc = Clean(i.Description), i.Priority, i.PlantId, i.TollOrderId, rework = i.Rework is not null, i.Rework?.OfOrderId, userId }, tx);
        await SaveLinesAsync(conn, tx, companyId, id, i.Lines, i.OrderDate, i.Rework);
        await RoutingStore.ScheduleOrderAsync(conn, tx, companyId, id);
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", "production_orders", id, code);
        return (id, code);
    }

    /// <summary>Báo hoàn thành tháng đã tính giá thành sẽ không vào giá thành — phải huỷ kết quả tính giá thành tháng đó trước; tháng khoá sổ thì chặn.</summary>
    internal static async Task EnsureMonthOpenAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, DateTime date)
    {
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
        if (await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from period_jobs where company_id = @companyId and job = 'costing' and year = @y and month = @m)",
                new { companyId, y = date.Year, m = date.Month }, tx))
            throw new ErpException($"Tháng {date:MM'/'yyyy} đã tính giá thành — huỷ kết quả tính giá thành tháng đó trước khi thêm / xoá báo hoàn thành, phiếu giao hàng gia công.");
    }

    /// <summary>
    /// Ghi một lần báo hoàn thành (đã kiểm SL kế hoạch ở bên gọi). Lô thành phẩm (159): theo dõi lô — số lô ghi tay hoặc tự sinh theo mẫu; theo dõi hạn
    /// dùng — bắt buộc hạn dùng. Dùng chung cho báo hoàn thành và báo cáo công đoạn cuối (162).
    /// </summary>
    internal static async Task<int> InsertCompletionAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, int orderId, DateTime date,
        CompletionLineInput l, string itemCode, bool trackLot, bool trackExpiry, int userId)
    {
        var lotNo = LotNumbers.Clean(l.LotNo, itemCode);
        if (trackExpiry && l.ExpiryDate is null) throw new ErpException($"{itemCode} theo dõi hạn dùng — nhập hạn dùng của lô thành phẩm.");
        if (l.ExpiryDate is DateTime ex && ex.Date < date.Date) throw new ErpException($"{itemCode}: hạn dùng trước ngày hoàn thành.");
        if (trackLot && lotNo is null) lotNo = await LotStore.NextLotNoAsync(conn, tx, companyId, date.Date);
        var cid = await conn.ExecuteScalarAsync<int>("""
            insert into production_completions(order_id, line_id, completion_date, quantity, note, created_by, lot_no, expiry_date)
            values (@orderId, @LineId, @d::date, @q, @note, @userId, @lotNo, @expiry::date) returning id
            """, new { orderId, l.LineId, d = date.Date, q = decimal.Round(l.Quantity, 3), note = Clean(l.Note), userId, lotNo, expiry = l.ExpiryDate?.Date }, tx);
        // Đơn nhận gia công (271): sản phẩm phải kiểm trước khi giao thì vào phiếu chờ kiểm.
        if (await conn.ExecuteScalarAsync<int?>("select toll_order_id from production_orders where id = @orderId", new { orderId }, tx) is int toll) await QcCheckStore.SyncTollAsync(conn, tx, toll);
        return cid;
    }

    private static async Task<string> ValidateAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? id, ProductionOrderInput i)
    {
        if (i.Lines is null || i.Lines.Count == 0) throw new ErpException("Lệnh sản xuất phải có ít nhất một thành phẩm.");
        if (i.Lines.Any(l => l.Quantity <= 0)) throw new ErpException("Số lượng thành phẩm phải lớn hơn 0.");
        if (i.Lines.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Một thành phẩm chỉ nhập một dòng.");
        if (i.Priority is < 1 or > 4) throw new ErpException("Mức ưu tiên từ 1 (gấp) đến 4 (thấp).");
        if (i.DueDate is DateTime due && due.Date < i.OrderDate.Date) throw new ErpException("Ngày hoàn thành dự kiến không được trước ngày lập lệnh.");
        var ids = i.Lines.Select(l => l.ItemId).ToArray();
        if (await conn.ExecuteScalarAsync<int>("select count(*) from items where company_id = @companyId and id = any(@ids) and item_type in ('finished', 'goods')",
                new { companyId, ids }, tx) != ids.Length)
            throw new ErpException("Thành phẩm phải là mặt hàng loại thành phẩm / hàng hoá của đơn vị.");
        if (i.JobId is int jid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @jid and company_id = @companyId)", new { jid, companyId }, tx))
            throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
        foreach (var wh in new[] { i.WarehouseId, i.FinishedWarehouseId }.OfType<int>())
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @wh and company_id = @companyId)", new { wh, companyId }, tx))
                throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
        if (id is int oid)
        {
            var status = await conn.ExecuteScalarAsync<string?>("select status from production_orders where id = @oid and company_id = @companyId for update", new { oid, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
            if (status == "cancelled") throw new ErpException("Lệnh đã huỷ — mở lại lệnh trước khi sửa.");
        }
        var code = Clean(i.Code);
        // Sửa lệnh để trống số: giữ số cũ.
        if (code is null && id is int keep)
            code = await conn.ExecuteScalarAsync<string>("select code from production_orders where id = @keep", new { keep }, tx);
        if (code is null)
            code = ProductionOrders.NextCode(i.OrderDate, await conn.QueryAsync<string>("select code from production_orders where company_id = @companyId", new { companyId }, tx));
        if (code.Length > 30) throw new ErpException("Số lệnh tối đa 30 ký tự.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_orders where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code, id }, tx))
            throw new ErpException($"Số lệnh {code} đã có.", 409);
        return code;
    }

    /// <summary>Chụp định mức NVL vào dòng lệnh (SL × (1 + hao hụt)) và ghi bản định mức đã dùng; thay định mức đã chụp trước đó.</summary>
    internal static async Task SnapshotBomAsync(IDbConnection conn, IDbTransaction tx, int orderId, int lineId, List<BomNorm> norms)
    {
        await conn.ExecuteAsync("delete from production_order_materials where line_id = @lineId", new { lineId }, tx);
        foreach (var b in norms)
            await conn.ExecuteAsync("""
                with m as (insert into production_order_materials(order_id, line_id, material_id, per_unit, fixed_qty) values (@orderId, @lineId, @MaterialId, @PerUnit, @FixedLoss) returning id)
                insert into production_order_substitutes(material_row, substitute_id, factor, priority, valid_from, valid_to)
                select m.id, s.material_id, s.factor, s.priority, s.valid_from, s.valid_to from m, bom_substitutes s where s.line_id = @bomLine
                """, new { orderId, lineId, b.MaterialId, b.PerUnit, b.FixedLoss, bomLine = b.LineId }, tx);
        var v = norms.FirstOrDefault()?.VersionId;
        await conn.ExecuteAsync("update production_order_lines set bom_version_id = @v where id = @lineId", new { lineId, v }, tx);
        // Phụ phẩm, phế liệu dự kiến của bản định mức (266).
        await conn.ExecuteAsync("""
            delete from production_order_byproducts where line_id = @lineId;
            insert into production_order_byproducts(order_id, line_id, item_id, per_unit, price)
            select @orderId, @lineId, b.item_id, round(b.quantity / v.base_quantity, 10), b.price from bom_byproducts b join bom_versions v on v.id = b.version_id where v.id = @v order by b.line_no
            """, new { orderId, lineId, v }, tx);
    }

    /// <summary>Lưu thành phẩm, chụp định mức NVL hiệu lực tại ngày lệnh (263) và quy trình công nghệ hiện hành (162).</summary>
    private static async Task SaveLinesAsync(IDbConnection conn, IDbTransaction tx, int companyId, int orderId, List<ProductionLineInput> lines, DateTime orderDate, ReworkPlan? rework = null)
    {
        var n = 0;
        var plant = await conn.ExecuteScalarAsync<int?>("select plant_id from production_orders where id = @orderId", new { orderId }, tx);
        foreach (var l in lines)
        {
            var lineId = await conn.ExecuteScalarAsync<int>("""
                insert into production_order_lines(order_id, line_no, item_id, quantity, note) values (@orderId, @n, @ItemId, @q, @note) returning id
                """, new { orderId, n = ++n, l.ItemId, q = decimal.Round(l.Quantity, 3), note = Clean(l.Note) }, tx);
            if (rework is not null)
            {
                await ReworkStore.SnapshotAsync(conn, tx, companyId, orderId, lineId, l.ItemId, plant, rework);
                continue;
            }
            if (!await TollStore.SnapshotAsync(conn, tx, orderId, lineId, l.ItemId))
                await SnapshotBomAsync(conn, tx, orderId, lineId, await BomStore.ForOrderAsync(conn, tx, companyId, l.ItemId, l.BomId, orderDate));
            await RoutingStore.SnapshotAsync(conn, tx, companyId, orderId, lineId, l.ItemId, plant);
        }
    }

    /// <summary>Kiểm lệnh gắn vào phiếu xuất / nhập kho: cùng đơn vị, đang thực hiện (lệnh đã hoàn thành / huỷ chỉ giữ liên kết cũ).</summary>
    internal static async Task EnsureLinkAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? orderId, string voucherType, int? previous)
    {
        if (orderId is not int oid) return;
        if (voucherType is not ("XK" or "NK")) throw new ErpException("Chỉ phiếu xuất kho / nhập kho gắn được lệnh sản xuất.");
        var o = await conn.QuerySingleOrDefaultAsync<(string Code, string Status)>(
            "select code, status from production_orders where id = @oid and company_id = @companyId", new { oid, companyId }, tx);
        if (o.Code is null) throw new ErpException("Lệnh sản xuất không thuộc đơn vị đang làm việc.");
        if (o.Status != "open" && previous != oid)
            throw new ErpException($"Lệnh {o.Code} đã {(o.Status == "done" ? "hoàn thành" : "huỷ")} — không gắn thêm phiếu.");
    }

    private sealed record NormRow(int OrderId, int RowId, int LineId, int MaterialId, decimal PerUnit, decimal Fixed);
    private sealed record SubRow(int RowId, int SubstituteId, decimal Factor, int Priority, DateTime? From, DateTime? To);

    /// <summary>Định mức và vật tư của lệnh: Materials đã quy đổi vật tư thay (265); Substitutes theo vật tư chính, thứ tự ưu tiên.</summary>
    internal sealed record OrderMaterials(List<OrderNorm> Norms, List<OrderMaterial> Materials, List<OrderSubstitute> Substitutes, Dictionary<(int MaterialId, int SubstituteId), decimal> Replacements,
        ILookup<int, (int SubstituteId, decimal Factor, DateTime? From, DateTime? To)> Options);

    /// <summary>
    /// Vật tư của các lệnh (màn lệnh, hoạch định, báo cáo so định mức). Đã xuất = phiếu xuất kho đã ghi sổ − phiếu nhập lại NVL (nhập kho ghi Có 621) gắn lệnh.
    /// Vật tư thay chỉ được quy đổi khi xuất trong thời gian cho phép.
    /// </summary>
    /// <param name="to">Chỉ tính phiếu hạch toán đến hết ngày này; null = mọi phiếu.</param>
    internal static async Task<Dictionary<int, OrderMaterials>> LoadMaterialsAsync(IDbConnection conn, IDbTransaction? tx, IReadOnlyDictionary<int, List<OrderLineQty>> orders,
        DateTime? to = null)
    {
        var ids = orders.Keys.ToArray();
        var norms = (await conn.QueryAsync<NormRow>("""
            select order_id as "OrderId", id as "RowId", line_id as "LineId", material_id as "MaterialId", per_unit as "PerUnit", fixed_qty as "Fixed" from production_order_materials where order_id = any(@ids)
            """, new { ids }, tx)).ToLookup(n => n.OrderId);
        var subs = (await conn.QueryAsync<SubRow>("""
            select s.material_row as "RowId", s.substitute_id as "SubstituteId", s.factor as "Factor", s.priority as "Priority", s.valid_from::timestamp as "From", s.valid_to::timestamp as "To"
            from production_order_substitutes s join production_order_materials m on m.id = s.material_row where m.order_id = any(@ids) order by s.priority, s.id
            """, new { ids }, tx)).ToLookup(s => s.RowId);
        var moves = (await conn.QueryAsync<(int OrderId, int ItemId, DateTime Date, decimal Qty)>("""
            select v.production_order_id, t.item_id, v.posting_date::timestamp, sum(case when v.voucher_type = 'XK' then t.quantity else -t.quantity end)
            from trade_lines t join vouchers v on v.id = t.voucher_id
            where v.production_order_id = any(@ids) and v.status = 'posted' and (v.voucher_type = 'XK' or (v.voucher_type = 'NK' and v.header_account like '621%'))
              and (@to::date is null or v.posting_date <= @to::date)
            group by 1, 2, 3
            """, new { ids, to }, tx)).ToLookup(x => x.OrderId);
        return orders.ToDictionary(o => o.Key, o =>
        {
            var mine = moves[o.Key].ToList();
            var issued = mine.GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
            var on = norms[o.Key].SelectMany(n => subs[n.RowId].Select(s => (n.MaterialId, Sub: s))).GroupBy(x => (x.MaterialId, x.Sub.SubstituteId)).Select(g => g.First()).ToList();
            var list = on.Select(x => new OrderSubstitute(x.MaterialId, x.Sub.SubstituteId, x.Sub.Factor, x.Sub.Priority,
                mine.Where(m => m.ItemId == x.Sub.SubstituteId && (m.Qty < 0 || (x.Sub.From is null || m.Date >= x.Sub.From) && (x.Sub.To is null || m.Date <= x.Sub.To))).Sum(m => m.Qty))).ToList();
            var ns = norms[o.Key].Select(n => new OrderNorm(n.LineId, n.MaterialId, n.PerUnit, n.Fixed)).ToList();
            var mats = ProductionOrders.Materials(o.Value, ns, issued, list);
            return new OrderMaterials(ns, mats, list, ProductionOrders.Replacements(mats.ToDictionary(m => m.MaterialId, m => m.NormPlanned), issued, list),
                on.ToLookup(x => x.MaterialId, x => (x.Sub.SubstituteId, x.Sub.Factor, x.Sub.From, x.Sub.To)));
        });
    }

    /// <summary>Vật tư theo định mức của một lệnh: đã xuất, còn phải xuất (soạn hàng cấp vật tư của kho theo việc — 308).</summary>
    internal static async Task<List<OrderMaterial>> MaterialsAsync(IDbConnection conn, IDbTransaction? tx, int orderId)
    {
        var qty = (await conn.QueryAsync<LineRow>(LinesSql, new { ids = new[] { orderId } }, tx)).Select(l => new OrderLineQty(l.Id, l.ItemId, l.Quantity, l.Completed)).ToList();
        return (await LoadMaterialsAsync(conn, tx, new Dictionary<int, List<OrderLineQty>> { [orderId] = qty }))[orderId].Materials;
    }

    private static async Task<object> DetailAsync(IDbConnection conn, int companyId, int id)
    {
        var h = await conn.QuerySingleOrDefaultAsync<Header>(HeaderSql + " where o.id = @id and o.company_id = @companyId", new { id, companyId })
            ?? throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
        var lines = (await conn.QueryAsync<LineRow>(LinesSql, new { ids = new[] { id } })).ToList();
        var qty = lines.Select(l => new OrderLineQty(l.Id, l.ItemId, l.Quantity, l.Completed)).ToList();
        var om = (await LoadMaterialsAsync(conn, null, new Dictionary<int, List<OrderLineQty>> { [id] = qty }))[id];
        var (norms, mats) = (om.Norms, om.Materials);
        var itemIds = mats.Select(m => m.MaterialId).ToArray();
        var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@itemIds)", new { itemIds }))
            .ToDictionary(x => x.Id);
        var completions = await conn.QueryAsync("""
            select c.id, c.line_id, c.completion_date, c.quantity, c.note, i.code as item_code, i.name as item_name, i.unit, u.full_name as created_by_name,
                   c.lot_no, c.expiry_date, c.receipt_voucher_id, c.provisional_cost,
                   (select max(t.unit_price) from trade_lines t where t.voucher_id = c.receipt_voucher_id) as unit_cost,
                   exists(select 1 from period_jobs j where j.company_id = @companyId and j.job = 'costing'
                            and make_date(j.year, j.month, 1) = date_trunc('month', c.completion_date)::date) as costed,
                   (select string_agg(distinct v.voucher_no, ', ') from trade_lines t join vouchers v on v.id = t.voucher_id where t.completion_id = c.id) as receipt_no
            from production_completions c join production_order_lines l on l.id = c.line_id join items i on i.id = l.item_id left join users u on u.id = c.created_by
            where c.order_id = @id order by c.completion_date, c.id
            """, new { id, companyId });
        var vouchers = await conn.QueryAsync("""
            select v.id, v.voucher_type, v.voucher_no, v.voucher_date, v.description, v.status, v.header_account, v.recovery,
                   (select sum(t.cost_amount) from trade_lines t where t.voucher_id = v.id) as amount
            from vouchers v where v.production_order_id = @id order by v.voucher_date, v.voucher_no
            """, new { id });
        // Phụ phẩm, phế liệu (266): dự kiến theo định mức đã chụp, đã thu hồi = phiếu nhập thu hồi đã ghi sổ gắn lệnh (kể cả mặt hàng không có trong định mức).
        var byproducts = await conn.QueryAsync("""
            with norm as (
                select b.item_id, sum(b.per_unit * l.quantity) as planned,
                       sum(b.per_unit * coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id), 0)) as completed, max(b.price) as price
                from production_order_byproducts b join production_order_lines l on l.id = b.line_id where b.order_id = @id group by 1
            ), got as (
                select t.item_id, sum(t.quantity) filter (where v.status = 'posted') as quantity, sum(t.amount) filter (where v.status = 'posted') as amount,
                       sum(t.quantity) filter (where v.status <> 'posted') as pending
                from trade_lines t join vouchers v on v.id = t.voucher_id where v.production_order_id = @id and v.recovery group by 1
            )
            select i.id as item_id, i.code as item_code, i.name as item_name, i.unit, round(coalesce(n.planned, 0), 3) as planned, round(coalesce(n.completed, 0), 3) as expected, n.price,
                   coalesce(g.quantity, 0) as recovered, coalesce(g.amount, 0) as amount, coalesce(g.pending, 0) as pending, n.item_id is not null as in_norm
            from norm n full join got g on g.item_id = n.item_id join items i on i.id = coalesce(n.item_id, g.item_id) order by i.code
            """, new { id });
        var (operations, reports) = await RoutingEndpoints.OrderOperationsAsync(conn, id);
        return new
        {
            id = h.Id, code = h.Code, order_date = h.OrderDate, due_date = h.DueDate, job_id = h.JobId, job_code = h.JobCode, job_name = h.JobName,
            warehouse_id = h.WarehouseId, finished_warehouse_id = h.FinishedWarehouseId, status = h.Status, description = h.Description, priority = h.Priority, plant_id = h.PlantId, plant_code = h.PlantCode, toll_order_id = h.TollOrderId, toll_order_no = h.TollOrderNo, is_rework = h.IsRework, rework_of_id = h.ReworkOfId, rework_of_code = h.ReworkOfCode,
            percent = ProductionOrders.Percent(qty), operations, operation_reports = reports,
            lines = lines.Select(l => new
            {
                id = l.Id, line_no = l.LineNo, item_id = l.ItemId, item_code = l.ItemCode, item_name = l.ItemName, unit = l.Unit, quantity = l.Quantity, note = l.Note, bom_id = l.BomId, bom = l.Bom,
                completed = l.Completed, remaining = Math.Max(0, l.Quantity - l.Completed), has_norm = norms.Any(n => n.LineId == l.Id),
            }),
            materials = mats.Select(m => new
            {
                item_id = m.MaterialId, item_code = items[m.MaterialId].Code, item_name = items[m.MaterialId].Name, unit = items[m.MaterialId].Unit,
                norm_planned = m.NormPlanned, norm_completed = m.NormCompleted, issued = m.Issued, to_issue = m.ToIssue, over_norm = m.OverNorm,
                in_norm = norms.Any(n => n.MaterialId == m.MaterialId), covered = m.Covered, replacing = m.Replacing, fixed_loss = norms.Where(n => n.MaterialId == m.MaterialId).Sum(n => n.Fixed),
                replaces = om.Replacements.Where(x => x.Key.SubstituteId == m.MaterialId).Select(x => items[x.Key.MaterialId].Code), has_substitute = om.Options[m.MaterialId].Any(),
            }).OrderBy(m => m.item_code),
            completions, vouchers, byproducts,
        };
    }
}
