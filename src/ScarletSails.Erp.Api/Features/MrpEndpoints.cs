using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Date">Ngày tính (tồn kho đến hết ngày này); mặc định hôm nay.</param>
/// <param name="To">Hết kỳ hoạch định: nhu cầu / nguồn sau ngày này bỏ qua; mặc định ngày tính + 90 ngày.</param>
/// <param name="WarehouseIds">Kho hoạch định: tồn, đơn, lệnh ghi các kho này; trống = mọi kho (gồm cả đơn, lệnh chưa ghi kho).</param>
public sealed record MrpRunInput(DateTime? Date, DateTime? To, string? Bucket, bool UseSafetyStock = true, bool IncludeForecasts = true,
    bool ConsumeForecasts = true, bool IncludeRequests = true, int[]? WarehouseIds = null, string? Note = null, bool IncludeByproducts = true, int? PlantId = null);
public sealed record MrpConvertLine(int Id, decimal? Quantity, int? SupplierId, decimal? UnitPrice);
/// <param name="Kind">PO = đơn mua hàng (mỗi nhà cung cấp một đơn), PR = một đề nghị mua hàng, MO = lệnh sản xuất (mỗi lệnh dự kiến một lệnh), TR = lệnh điều chuyển (mỗi cặp nhà máy một lệnh).</param>
public sealed record MrpConvertInput(string Kind, List<MrpConvertLine> Lines, DateTime? OrderDate = null, int? RequesterId = null, string? Description = null,
    int? WarehouseId = null, int? FinishedWarehouseId = null);

/// <summary>
/// Hoạch định nhu cầu vật tư (147): nhu cầu = đơn bán còn phải giao, dự báo / kế hoạch, NVL còn phải xuất của lệnh sản xuất đang thực hiện; nguồn = tồn kho,
/// đơn mua còn phải nhận, đề nghị mua chưa đặt, thành phẩm còn phải làm của lệnh sản xuất, thành phẩm đã báo hoàn thành chưa nhập kho. Kết quả: lệnh dự kiến
/// (mua / sản xuất) theo ngày cần, ngày phải đặt; lệnh sản xuất dự kiến bung NVL theo định mức nhiều cấp. Lệnh dự kiến chuyển thành đơn mua / đề nghị mua /
/// lệnh sản xuất; lần chạy sau tự tính các chứng từ đó là nguồn đã có.
/// </summary>
public static class MrpEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    internal static readonly CrudSpec ForecastSpec = new("/mrp-forecasts", "mrp_forecasts", "nhu cầu dự kiến",
    [
        new("item_id", "Mặt hàng", FieldType.Int, Required: true),
        new("need_date", "Ngày cần", FieldType.Date, Required: true),
        new("quantity", "Số lượng", FieldType.Decimal, Required: true),
        new("note", "Ghi chú", MaxLength: 300),
    ],
    """
    select f.id, f.item_id, i.code as item_code, i.name as item_name, i.unit, f.need_date, f.quantity, f.note
    from mrp_forecasts f join items i on i.id = f.item_id
    where f.company_id = @company_id order by f.need_date desc, i.code
    """, ValidateForecast);

    private static async Task ValidateForecast(System.Data.IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        if (v["quantity"] is not decimal q || q <= 0 || decimal.Round(q, 3) != q) throw new ErpException("Số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @id and company_id = @companyId and item_type <> 'service')",
                new { id = v["item_id"], companyId }))
            throw new ErpException("Mặt hàng phải là hàng tồn kho của đơn vị (không phải dịch vụ).");
    }

    private sealed record ItemRow(int Id, string Code, string Name, string Unit, int LeadTimeDays, decimal MinOrderQty, decimal OrderMultiple, string SupplyType, int? FenceDays);
    private sealed record PoLine(int OrderId, string Code, DateTime OrderDate, DateTime Due, int LineId, int ItemId, decimal Quantity, decimal Completed, int? Wh, int? FinishedWh, bool Toll);
    private sealed record PlannedRow(int Id, int Seq, int ItemId, string ItemCode, bool Make, decimal Quantity, DateTime ReleaseDate, DateTime NeedDate,
        int? SupplierId, decimal? UnitPrice, int? OrderId, int? ProductionOrderId, decimal? VatRate, int? PlanId, DateTime? Period, int? PlantId, int? SourcePlantId, int? TransferId);

    public static void Map(RouteGroupBuilder api)
    {
        var cat = api.MapGroup("").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(cat, ForecastSpec, Perm.CatView, Perm.CatEdit);

        var g = api.MapGroup("/mrp").RequireAuthorization().CompanyScope();

        g.MapGet("/runs", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.run_date, r.end_date, r.bucket, r.note, r.created_at, u.full_name as created_by_name,
                       count(p.id)::int as planned, count(p.id) filter (where p.order_id is not null or p.production_order_id is not null or p.transfer_id is not null)::int as converted,
                       count(p.id) filter (where p.late)::int as late
                from mrp_runs r left join mrp_planned_orders p on p.run_id = r.id left join users u on u.id = r.created_by
                where r.company_id = @companyId
                group by r.id, u.full_name order by r.created_at desc limit 100
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/runs/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await DetailAsync(conn, ctx.CompanyId(), id));
        }).RequirePerm(Perm.VoucherView);

        g.MapDelete("/runs/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from mrp_runs where id = @id and company_id = @companyId", new { id, companyId });
            if (n == 0) throw new ErpException("Không tìm thấy lần chạy MRP.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "mrp_runs", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/runs", async (HttpContext ctx, Db db, MrpRunInput i) =>
        {
            var companyId = ctx.CompanyId();
            var start = (i.Date ?? DateTime.Today).Date;
            var end = (i.To ?? start.AddDays(90)).Date;
            if (end < start) throw new ErpException("Hết kỳ hoạch định không được trước ngày tính.");
            if (end > start.AddYears(2)) throw new ErpException("Kỳ hoạch định tối đa 2 năm.");
            var bucket = string.IsNullOrWhiteSpace(i.Bucket) ? "day" : i.Bucket.Trim().ToLowerInvariant();
            if (!Mrp.Buckets.Contains(bucket)) throw new ErpException("Cách gộp kỳ phải là ngày, tuần hoặc tháng.");
            var wh = i.WarehouseIds is { Length: > 0 } ? i.WarehouseIds.Distinct().ToArray() : null;
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (wh is not null && await conn.ExecuteScalarAsync<int>("select count(*) from warehouses where company_id = @companyId and id = any(@wh)",
                    new { companyId, wh }, tx) != wh.Length)
                throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
            var plants = await PlantStore.ContextAsync(conn, tx, companyId);
            if (i.PlantId is int only && (plants is null || wh is not null)) throw new ErpException(plants is null ? "Đơn vị chưa bật nhiều nhà máy." : "Chọn nhà máy hoặc chọn kho, không chọn cả hai.");
            else if (i.PlantId is int one) plants!.Get(one);

            var (result, items, warnings) = await ComputeAsync(conn, tx, companyId, start, end, bucket, i, wh);
            string? PlantCode(int? id) => id is int p ? plants!.Get(p).Code : null;
            var settings = await SettingsAsync(conn, tx, companyId);
            var supply = await SupplierDefaultsAsync(conn, tx, companyId, result.Orders.Where(o => !o.Make && o.SourcePlantId is null).Select(o => o.ItemId).Distinct().ToArray());
            var notes = await SubstituteNotesAsync(conn, tx, companyId, start, wh, result.Items.Where(r => r.PlannedCount > 0).Select(r => r.ItemId).ToArray());
            var payload = new
            {
                items = result.Items.Select(r => new
                {
                    item_id = r.ItemId, item_code = items[r.ItemId].Code, item_name = items[r.ItemId].Name, unit = items[r.ItemId].Unit,
                    plant_id = r.PlantId, plant_code = PlantCode(r.PlantId), source_plant_code = PlantCode(r.SourcePlantId), make = r.Make, level = r.Level, on_hand = r.OnHand, safety_stock = r.SafetyStock, demand = r.Demand, supply = r.Supply,
                    planned = r.Planned, ending = r.Ending, planned_count = r.PlannedCount, substitutes = notes.GetValueOrDefault(r.ItemId), lead_time_days = items[r.ItemId].LeadTimeDays,
                    lines = r.Lines.Select(l => new { date = l.Date, kind = l.Kind, source = l.Source, demand = l.Demand, supply = l.Supply, balance = l.Balance, seq = l.PlannedSeq }),
                }),
                warnings,
            };
            var runId = await conn.ExecuteScalarAsync<int>("""
                insert into mrp_runs(company_id, run_date, end_date, bucket, options, result, pegs, note, created_by)
                values (@companyId, @start::date, @end::date, @bucket, @options::jsonb, @result::jsonb, @pegs::jsonb, @note, @userId) returning id
                """, new
            {
                companyId, start, end, bucket, note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim()[..Math.Min(300, i.Note.Trim().Length)],
                options = JsonSerializer.Serialize(new { i.UseSafetyStock, i.IncludeForecasts, i.ConsumeForecasts, i.IncludeRequests, i.IncludeByproducts, warehouse_ids = wh, i.PlantId, by_plant = plants is not null && wh is null, advice = settings.Advice, fence_days = settings.FenceDays }, Json),
                result = JsonSerializer.Serialize(payload, Json), pegs = JsonSerializer.Serialize(result.Pegs, Json), userId = ctx.UserId(),
            }, tx);
            foreach (var o in result.Orders)
            {
                var s = o.SourcePlantId is null ? supply.GetValueOrDefault(o.ItemId) : default;
                await conn.ExecuteAsync("""
                    insert into mrp_planned_orders(run_id, seq, item_id, make, quantity, release_date, need_date, late, supplier_id, unit_price, plan_id, plan_period, plant_id, source_plant_id)
                    values (@runId, @Seq, @ItemId, @Make, @Quantity, @ReleaseDate::date, @NeedDate::date, @Late, @sup, @price, @PlanId, @Period::date, @PlantId, @SourcePlantId)
                    """, new { runId, o.Seq, o.ItemId, o.Make, o.Quantity, o.ReleaseDate, o.NeedDate, o.Late, sup = o.Make ? null : s.SupplierId,
                        price = o.Make ? null : s.Price, o.PlanId, o.Period, o.PlantId, o.SourcePlantId }, tx);
            }
            if (result.Advices.Count > 0)
                await conn.ExecuteAsync("""
                    insert into mrp_advices(run_id, item_id, action, doc_kind, doc_id, line_id, quantity, new_quantity, old_date, new_date, reason, plant_id)
                    values (@runId, @ItemId, @Action, @Kind, @Doc, @Line, @Quantity, @NewQuantity, @OldDate::date, @NewDate::date, left(@Reason, 500), @PlantId)
                    """, result.Advices.Select(a => new { runId, a.ItemId, a.Action, a.Kind, a.Doc, a.Line, a.Quantity, a.NewQuantity, a.OldDate, a.NewDate, a.Reason, a.PlantId }), tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "run", "mrp_runs", runId, $"{start:dd'/'MM'/'yyyy} – {end:dd'/'MM'/'yyyy}: {result.Orders.Count} lệnh dự kiến");
            await tx.CommitAsync();
            return Results.Ok(await DetailAsync(conn, companyId, runId));
        }).RequirePerm(Perm.VoucherEdit);

        // Chuyển lệnh dự kiến thành đơn mua hàng / đề nghị mua / lệnh sản xuất.
        g.MapPost("/runs/{id:int}/convert", async (HttpContext ctx, Db db, int id, MrpConvertInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var kind = (i.Kind ?? "").Trim().ToUpperInvariant();
            if (kind is not ("PO" or "PR" or "MO" or "TR")) throw new ErpException("Chỉ chuyển thành đơn mua hàng, đề nghị mua, lệnh sản xuất hoặc lệnh điều chuyển.");
            var picks = (i.Lines ?? []).ToList();
            if (picks.Count == 0) throw new ErpException("Chưa chọn lệnh dự kiến nào.");
            if (picks.Select(p => p.Id).Distinct().Count() != picks.Count) throw new ErpException("Mỗi lệnh dự kiến chỉ chọn một lần.");
            if (picks.Any(p => p.Quantity is <= 0)) throw new ErpException("Số lượng phải lớn hơn 0.");
            var orderDate = (i.OrderDate ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from mrp_runs where id = @id and company_id = @companyId)", new { id, companyId }, tx))
                throw new ErpException("Không tìm thấy lần chạy MRP.", 404);
            var rows = (await conn.QueryAsync<PlannedRow>("""
                select p.id as "Id", p.seq as "Seq", p.item_id as "ItemId", i.code as "ItemCode", p.make as "Make", p.quantity as "Quantity",
                       p.release_date::timestamp as "ReleaseDate", p.need_date::timestamp as "NeedDate", p.supplier_id as "SupplierId", p.unit_price as "UnitPrice",
                       p.order_id as "OrderId", p.production_order_id as "ProductionOrderId", i.vat_rate as "VatRate",
                       p.plan_id as "PlanId", p.plan_period::timestamp as "Period", p.plant_id as "PlantId", p.source_plant_id as "SourcePlantId", p.transfer_id as "TransferId"
                from mrp_planned_orders p join items i on i.id = p.item_id
                where p.run_id = @id and p.id = any(@ids) for update of p
                """, new { id, ids = picks.Select(p => p.Id).ToArray() }, tx)).ToDictionary(r => r.Id);
            if (rows.Count != picks.Count) throw new ErpException("Có lệnh dự kiến không thuộc lần chạy này.");
            var done = rows.Values.Where(r => r.OrderId is not null || r.ProductionOrderId is not null || r.TransferId is not null).Select(r => r.ItemCode).ToList();
            if (done.Count > 0) throw new ErpException($"Lệnh dự kiến đã chuyển thành chứng từ: {string.Join(", ", done)}.", 409);
            if (rows.Values.Any(r => r.SourcePlantId is not null != (kind == "TR"))) throw new ErpException(kind == "TR" ? "Chỉ dòng Điều chuyển mới lập được lệnh điều chuyển." : "Dòng Điều chuyển chỉ lập được lệnh điều chuyển.");
            if (kind == "MO" && rows.Values.Any(r => !r.Make)) throw new ErpException("Chỉ lệnh sản xuất dự kiến mới lập được lệnh sản xuất.");
            if (kind is "PO" or "PR" && rows.Values.Any(r => r.Make)) throw new ErpException("Lệnh sản xuất dự kiến không lập được đơn mua / đề nghị mua.");
            decimal Qty(MrpConvertLine p) => decimal.Round(p.Quantity ?? rows[p.Id].Quantity, 3);
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Theo hoạch định nhu cầu vật tư (MRP) lần chạy #{id}" : i.Description.Trim();
            // Hoạch định cho đúng một kho thì đơn mua, đề nghị mua nhận về kho đó.
            var only = await conn.ExecuteScalarAsync<int?>("select (options->'warehouse_ids'->>0)::int from mrp_runs where id = @id and jsonb_typeof(options->'warehouse_ids') = 'array' and jsonb_array_length(options->'warehouse_ids') = 1", new { id }, tx);
            var created = new List<object>();
            // Nhiều nhà máy (270): hàng mua về kho vật tư của nhà máy cần hàng.
            var plants = rows.Values.Any(r => r.PlantId is not null) ? await PlantStore.ContextAsync(conn, tx, companyId) : null;
            int? BuyWh(int? plantId) => plantId is int p && plants is not null ? plants.Get(p).MaterialWh ?? plants.Warehouses(p).Order().Cast<int?>().FirstOrDefault() : only;

            if (kind == "TR")
            {
                foreach (var g in picks.GroupBy(p => (From: rows[p.Id].SourcePlantId!.Value, To: rows[p.Id].PlantId!.Value)))
                {
                    var x = plants ?? throw new ErpException("Đơn vị không còn bật nhiều nhà máy. Chạy lại hoạch định.", 409);
                    int Wh(int plantId, int? chosen, int? preset) => chosen is int c && x.WarehousePlant.GetValueOrDefault(c) == plantId ? c : preset ?? x.Warehouses(plantId).Order().Cast<int?>().FirstOrDefault()
                        ?? throw new ErpException($"Nhà máy {x.Get(plantId).Code} chưa có kho. Gán kho cho nhà máy trước.");
                    var ls = g.ToList();
                    var ship = ls.Min(p => rows[p.Id].ReleaseDate) is var s && s < orderDate ? orderDate : s;
                    var due = ls.Min(p => rows[p.Id].NeedDate) is var d && d < ship ? ship : d;
                    var (tid, no) = await PlantTransferEndpoints.CreateInTxAsync(conn, tx, companyId, userId, new PlantTransferInput(null, orderDate, ship, due, Wh(g.Key.From, i.WarehouseId, x.Get(g.Key.From).FinishedWh),
                        Wh(g.Key.To, i.FinishedWarehouseId, x.Get(g.Key.To).MaterialWh), desc, [.. ls.GroupBy(p => rows[p.Id].ItemId).Select(l => new PlantTransferLineInput(l.Key, l.Sum(Qty)))]));
                    await conn.ExecuteAsync("update mrp_planned_orders set transfer_id = @tid, converted_by = @userId, converted_at = now() where id = any(@ids)", new { tid, userId, ids = ls.Select(p => p.Id).ToArray() }, tx);
                    created.Add(new { kind, id = tid, no, items = ls.Count });
                }
            }
            else if (kind == "MO")
            {
                // Dòng lấy từ kế hoạch sản xuất chốt: từ lúc chạy đến giờ có thể đã ra lệnh ở màn kế hoạch, hoặc kế hoạch đã đổi.
                await ProductionPlanStore.CheckAsync(conn, tx, companyId, picks.Where(p => rows[p.Id].PlanId is not null)
                    .Select(p => (rows[p.Id].PlanId!.Value, rows[p.Id].ItemId, rows[p.Id].Period!.Value, Qty(p))).ToList());
                // Kho chọn chung cho nhiều dòng: dòng của nhà máy khác dùng kho khai ở nhà máy đó.
                int? OwnWh(int? w, int? plantId) => w is int id2 && plantId is int p2 && plants is not null && plants.WarehousePlant.GetValueOrDefault(id2) != p2 ? null : w;
                foreach (var p in picks.OrderBy(p => rows[p.Id].ReleaseDate).ThenBy(p => rows[p.Id].Seq))
                {
                    var r = rows[p.Id];
                    var od = r.ReleaseDate < orderDate ? orderDate : r.ReleaseDate;
                    var (poId, code) = await ProductionOrderEndpoints.CreateInTxAsync(conn, tx, companyId, userId, new ProductionOrderInput(null, od,
                        r.NeedDate < od ? od : r.NeedDate, null, OwnWh(i.WarehouseId, r.PlantId), OwnWh(i.FinishedWarehouseId, r.PlantId), desc, [new ProductionLineInput(r.ItemId, Qty(p), null)], PlantId: r.PlantId));
                    await MarkAsync(conn, tx, userId, [r.Id], null, poId);
                    if (r.PlanId is int planId && r.Period is DateTime period) await ProductionPlanStore.LinkAsync(conn, tx, poId, planId, period);
                    created.Add(new { kind, id = poId, no = code, items = 1 });
                }
            }
            else
            {
                var od = orderDate;
                DateTime Delivery(IEnumerable<MrpConvertLine> ls)
                {
                    var d = ls.Min(p => rows[p.Id].NeedDate);
                    return d < od ? od : d;
                }
                if (kind == "PR")
                {
                    if (i.RequesterId is not int requester) throw new ErpException("Hãy chọn người đề nghị (đối tượng được đánh dấu nhân viên).");
                    var lines = picks.Select(p => new OrderLineInput(rows[p.Id].ItemId, null, Qty(p), p.UnitPrice ?? rows[p.Id].UnitPrice ?? 0, null, null,
                        rows[p.Id].VatRate, WarehouseId: BuyWh(rows[p.Id].PlantId))).ToList();
                    var oid = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, userId, null,
                        new OrderInput("PR", null, od, Delivery(picks), requester, desc, "open", lines));
                    await MarkAsync(conn, tx, userId, picks.Select(p => p.Id).ToArray(), oid, null);
                    created.Add(new { kind, id = oid, no = await conn.ExecuteScalarAsync<string>("select order_no from orders where id = @oid", new { oid }, tx), items = lines.Count });
                }
                else
                {
                    var missing = picks.Where(p => (p.SupplierId ?? rows[p.Id].SupplierId) is null).Select(p => rows[p.Id].ItemCode).ToList();
                    if (missing.Count > 0) throw new ErpException($"Chưa chọn nhà cung cấp cho: {string.Join(", ", missing)}.");
                    foreach (var grp in picks.GroupBy(p => (p.SupplierId ?? rows[p.Id].SupplierId)!.Value))
                    {
                        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @s and company_id = @companyId and is_supplier)",
                                new { s = grp.Key, companyId }, tx))
                            throw new ErpException("Có nhà cung cấp không hợp lệ.");
                        var ls = grp.ToList();
                        // Cùng mặt hàng nhiều ngày cần: gộp một dòng; ngày giao của đơn = ngày cần sớm nhất.
                        var lines = ls.GroupBy(p => (rows[p.Id].ItemId, rows[p.Id].PlantId)).Select(x => new OrderLineInput(x.Key.ItemId, null, x.Sum(Qty),
                            x.First().UnitPrice ?? rows[x.First().Id].UnitPrice ?? 0, null, null, rows[x.First().Id].VatRate, WarehouseId: BuyWh(x.Key.PlantId))).ToList();
                        var oid = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, userId, null,
                            new OrderInput("PO", null, od, Delivery(ls), grp.Key, desc, "open", lines));
                        await MarkAsync(conn, tx, userId, ls.Select(p => p.Id).ToArray(), oid, null);
                        created.Add(new { kind, id = oid, no = await conn.ExecuteScalarAsync<string>("select order_no from orders where id = @oid", new { oid }, tx), items = lines.Count });
                    }
                }
            }
            await Audit.WriteAsync(conn, tx, companyId, userId, "convert", "mrp_runs", id, $"{kind}: {picks.Count} lệnh dự kiến");
            await tx.CommitAsync();
            return Results.Ok(created);
        }).RequirePerm(Perm.VoucherEdit);
    }

    private static Task MarkAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int userId, int[] ids, int? orderId, int? productionOrderId)
        => conn.ExecuteAsync("""
            update mrp_planned_orders set order_id = @orderId, production_order_id = @productionOrderId, converted_by = @userId, converted_at = now()
            where id = any(@ids)
            """, new { ids, orderId, productionOrderId, userId }, tx);

    internal sealed record ItemInfo(string Code, string Name, string Unit, int LeadTimeDays);

    /// <summary>
    /// Luồng hàng của lệnh sản xuất đang thực hiện (dùng chung MRP / khả năng đáp ứng): nguồn = thành phẩm còn phải làm (ngày hoàn thành dự kiến) và thành phẩm
    /// đã báo hoàn thành chưa nhập kho (ngày tính), phụ phẩm còn phải thu (266, ngày xong lệnh); nhu cầu = NVL còn phải xuất (ngày lập lệnh).
    /// Lệnh đã xếp theo giờ máy (269): ngày xong và ngày bắt đầu lấy theo lịch.
    /// </summary>
    internal static async Task<(List<MrpFlow> Supplies, List<MrpFlow> Demands)> ProductionFlowsAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction? tx,
        int companyId, DateTime start)
    {
        var p = new { companyId, start };
        var supplies = new List<MrpFlow>();
        var demands = new List<MrpFlow>();
        // Lệnh sản xuất đang thực hiện: thành phẩm còn phải làm (ngày hoàn thành dự kiến), NVL còn phải xuất (ngày lập lệnh).
        var poLines = (await conn.QueryAsync<PoLine>("""
            select o.id as "OrderId", o.code as "Code", o.order_date::timestamp as "OrderDate", coalesce(o.due_date, o.order_date)::timestamp as "Due",
                   l.id as "LineId", l.item_id as "ItemId", l.quantity as "Quantity",
                   coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id), 0) as "Completed",
                   o.warehouse_id as "Wh", o.finished_warehouse_id as "FinishedWh", o.toll_order_id is not null as "Toll"
            from production_orders o join production_order_lines l on l.order_id = o.id
            where o.company_id = @companyId and o.status = 'open'
            """, p, tx)).ToList();
        var materials = await ProductionOrderEndpoints.LoadMaterialsAsync(conn, tx, poLines.GroupBy(l => l.OrderId).ToDictionary(g => g.Key, g => g.Select(l => new OrderLineQty(l.LineId, l.ItemId, l.Quantity, l.Completed)).ToList()));
        var placed = await RoutingStore.PlacedDatesAsync(conn, tx, companyId, start);
        foreach (var o in poLines.GroupBy(l => l.OrderId))
        {
            var h = o.First();
            // Sản phẩm nhận gia công (271) là hàng của khách: không phải nguồn.
            foreach (var l in o.Where(l => l.Quantity > l.Completed && !l.Toll))
            {
                var moved = placed.Finish.TryGetValue(l.LineId, out var f) && f != h.Due;
                supplies.Add(new MrpFlow(l.ItemId, moved ? f : h.Due, l.Quantity - l.Completed, "MO", $"Lệnh sản xuất {h.Code}{(moved ? $" (lịch xong {f:dd'/'MM})" : "")}")
                    { Warehouse = h.FinishedWh, Doc = h.OrderId, Line = l.LineId, Total = l.Quantity, Due = moved ? h.Due : null });
            }
            foreach (var m in materials[o.Key].Materials.Where(m => m.ToIssue > 0))
                demands.Add(new MrpFlow(m.MaterialId, placed.Start.TryGetValue(h.OrderId, out var begin) ? begin : h.OrderDate, m.ToIssue, "MO", $"NVL lệnh sản xuất {h.Code}") { Warehouse = h.Wh, Doc = h.OrderId });
        }

        // Phụ phẩm, phế liệu (266) còn phải thu = dự kiến của cả lệnh trừ phần đã nhập thu hồi; về kho ngày xong lệnh, phần của thành phẩm đã xong thì coi như có ngay.
        var orders = poLines.ToLookup(l => l.OrderId);
        foreach (var b in await conn.QueryAsync<(int OrderId, int ItemId, decimal Quantity, int[] Lines)>("""
            select b.order_id, b.item_id, sum(b.per_unit * l.quantity) - coalesce((select sum(t.quantity) from trade_lines t join vouchers v on v.id = t.voucher_id
                       where v.production_order_id = b.order_id and v.recovery and v.status = 'posted' and t.item_id = b.item_id), 0), array_agg(l.id)
            from production_order_byproducts b join production_order_lines l on l.id = b.line_id where b.order_id = any(@ids) group by b.order_id, b.item_id
            """, new { ids = orders.Select(o => o.Key).ToArray() }, tx))
        {
            var h = orders[b.OrderId].First();
            var q = decimal.Round(b.Quantity, 3, MidpointRounding.AwayFromZero);
            if (q <= 0) continue;
            var open = orders[b.OrderId].Where(l => b.Lines.Contains(l.LineId) && l.Quantity > l.Completed).ToList();
            var date = open.Count == 0 ? start : open.Max(l => placed.Finish.TryGetValue(l.LineId, out var f) ? f : h.Due);
            supplies.Add(new MrpFlow(b.ItemId, date, q, "BY", $"Phụ phẩm lệnh sản xuất {h.Code}") { Warehouse = h.Wh, Doc = h.OrderId });
        }

        // Thành phẩm đã báo hoàn thành nhưng chưa nhập kho (tháng sau tháng tính giá thành gần nhất; chưa tính giá thành lần nào: tháng ngày tính và tháng trước).
        supplies.AddRange((await conn.QueryAsync<(int ItemId, DateTime Date, decimal Qty, string Source, int? Wh)>("""
            with last as (select max(make_date(year, month, 1)) as m from period_jobs where company_id = @companyId and job = 'costing')
            select l.item_id, @start::timestamp, sum(c.quantity),
                   'Đã báo hoàn thành tháng ' || to_char(c.completion_date, 'MM/YYYY') || ', chưa nhập kho (chờ tính giá thành)', o.finished_warehouse_id
            from production_completions c join production_order_lines l on l.id = c.line_id join production_orders o on o.id = c.order_id
            where o.company_id = @companyId and o.toll_order_id is null and c.receipt_voucher_id is null -- đã nhập kho khi báo hoàn thành (242): nằm trong tồn kho
              and c.completion_date <= @start::date
              and date_trunc('month', c.completion_date) > coalesce((select m from last), (date_trunc('month', @start::date) - interval '2 month')::date)
            group by l.item_id, to_char(c.completion_date, 'MM/YYYY'), o.finished_warehouse_id
            """, p, tx)).Select(r => new MrpFlow(r.ItemId, r.Date, r.Qty, "WIP", r.Source) { Warehouse = r.Wh }));

        // Điều chuyển giữa nhà máy (270).
        var (ts, td) = await PlantTransferEndpoints.FlowsAsync(conn, tx, companyId);
        supplies.AddRange(ts);
        demands.AddRange(td);

        // Gia công ngoài (161): thành phẩm còn phải nhận của lệnh gia công đang mở (ngày phải trả), NVL theo định mức cho phần còn phải gia công (ngày lệnh).
        var (ss, sd) = await SubcontractEndpoints.FlowsAsync(conn, tx, companyId);
        supplies.AddRange(ss);
        demands.AddRange(sd);
        return (supplies, demands);
    }

    /// <summary>Số liệu đầu vào của hoạch định: nhu cầu, nguồn, định mức, thông số mặt hàng, hàm tính ngày bắt đầu sản xuất.</summary>
    internal sealed record Inputs(List<MrpFlow> Demands, List<MrpFlow> Supplies, List<MrpBom> Bom, Dictionary<int, MrpItem> Items, Dictionary<int, ItemInfo> Info,
        HashSet<int> HasBom, Func<int, decimal, DateTime, DateTime?> Release, List<string> Warnings)
    {
        public List<MrpByproduct> Byproducts { get; init; } = [];
        /// <summary>Khoá của lần hoạch định mọi nhà máy (270); mặt hàng lấy từ nhà máy khác → nhà máy cấp.</summary>
        public PlantStore.Keys Keys { get; init; } = new(false);
        public int? Plant { get; init; }
        public Dictionary<int, int> TransferFrom { get; init; } = [];
        /// <summary>Số ngày giữ nguyên của từng mặt hàng (268), chỉ ghi mặt hàng có giữ.</summary>
        public Dictionary<int, int> Fence { get; init; } = [];
        public MrpSettingsRow Settings { get; init; } = new(null, false, 0, null);

        /// <summary>Tuỳ chọn chạy: kế hoạch chốt, khoảng không tự đề xuất (kế hoạch chốt + số ngày giữ nguyên), nhắc điều chỉnh.</summary>
        public MrpOptions Options(DateTime start, IReadOnlyCollection<MrpPlanQty> plan, IReadOnlyDictionary<int, List<(DateTime From, DateTime To)>> closed, Func<DateTime, DateTime>? bucketOf = null)
        {
            var all = closed.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
            foreach (var (item, days) in Fence)
            {
                if (!all.TryGetValue(item, out var list)) all[item] = list = [];
                list.Add((start, start.AddDays(days - 1)));
            }
            return new MrpOptions { Byproducts = Byproducts, Plan = plan, Closed = all, BucketOf = bucketOf, Advice = Settings.Advice ? new MrpAdviceRule(Settings.Tolerance, Settings.Horizon) : null };
        }

        /// <summary>Lệnh sản xuất có lịch công đoạn xong sau ngày cần.</summary>
        public IEnumerable<string> SlipWarnings(MrpResult result)
        {
            var slips = result.Slips;
            if (slips.Count == 0) yield break;
            yield return $"{slips.Count} lệnh sản xuất có lịch công đoạn xong sau ngày cần, phần mềm không đề xuất làm thêm: "
                + string.Join("; ", slips.Take(10).Select(s => $"{s.Source}, {Items[s.ItemId].Code} cần ngày {s.Need:dd'/'MM}")) + (slips.Count > 10 ? "; …" : "")
                + ". Xếp lại lịch, nâng mức ưu tiên hoặc dời ngày giao.";
        }

        /// <summary>Thiếu trong khoảng giữ nguyên: nêu mặt hàng, ngày cần, ngày đề xuất được dời đến.</summary>
        public IEnumerable<string> FenceWarnings(MrpResult result)
        {
            var held = result.Held.Where(h => Fence.ContainsKey(h.ItemId)).GroupBy(h => h.ItemId).Select(g => g.First()).ToList();
            if (held.Count == 0) yield break;
            yield return $"{held.Count} mặt hàng thiếu trong khoảng giữ nguyên, phần mềm không tự thêm vào khoảng này: "
                + string.Join("; ", held.Take(10).Select(h => $"{Items[h.ItemId].Code} thiếu {h.Short:0.###} ngày {h.Need:dd'/'MM}, {(h.To is DateTime to ? $"đề xuất dời đến {to:dd'/'MM}" : "khoảng giữ nguyên dài hết kỳ hoạch định")}"))
                + (held.Count > 10 ? "; …" : "") + ". Cần gấp thì lập lệnh hoặc đơn mua bằng tay.";
        }
    }

    internal sealed record MrpSettingsRow(int? FenceDays, bool Advice, int Tolerance, int? Horizon);

    internal static async Task<MrpSettingsRow> SettingsAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction? tx, int companyId)
        => await conn.QuerySingleOrDefaultAsync<MrpSettingsRow>("""
            select mrp_fence_days as "FenceDays", mrp_advice as "Advice", mrp_advice_tolerance as "Tolerance", mrp_advice_horizon as "Horizon"
            from company_settings where company_id = @companyId
            """, new { companyId }, tx) ?? new(null, false, 0, null);

    /// <summary>Nạp số liệu rồi chạy <see cref="Mrp.Run"/>; mặt hàng có kế hoạch sản xuất chốt (267) lấy đúng số đã chốt.</summary>
    internal static async Task<(MrpResult Result, Dictionary<int, ItemInfo> Items, List<string> Warnings)> ComputeAsync(Npgsql.NpgsqlConnection conn,
        Npgsql.NpgsqlTransaction? tx, int companyId, DateTime start, DateTime end, string bucket, MrpRunInput i, int[]? wh)
    {
        var plans = await ProductionPlanStore.ActiveAsync(conn, tx, companyId, start, end, wh, plant: i.PlantId);
        var x = await InputsAsync(conn, tx, companyId, start, end, i, wh, plans.Items.Select(p => (p.ItemId, p.Plan.PlantId)), i.PlantId);
        plans = plans.ToKeys((item, plant) => x.Keys.Of(item, plant ?? 0));
        var warnings = x.Warnings;
        var result = Mrp.Run(start, end, bucket, x.Items, x.Bom, x.Demands, x.Supplies, x.Release, x.Options(start, plans.Cells, plans.Closed));
        warnings.AddRange(plans.Warnings);
        warnings.AddRange(x.FenceWarnings(result));
        warnings.AddRange(x.SlipWarnings(result));
        warnings.AddRange(plans.Shortages(result, x.Items, start, end));
        NoBomWarning(warnings, result, x);
        var late = result.Orders.Count(o => o.Late);
        if (late > 0) warnings.Add($"{late} lệnh dự kiến đã trễ (ngày cần − thời gian mua / sản xuất trước ngày tính) — cần đặt / sản xuất ngay hoặc dời ngày giao.");
        (int Item, int? Plant) At(int key) => x.Keys.Back(key) is var (item, plant) ? (item, plant ?? x.Plant) : default;
        int? From(int key) => x.TransferFrom.TryGetValue(key, out var f) ? f : null;
        return (result with
        {
            Items = [.. result.Items.Select(r => r with { ItemId = At(r.ItemId).Item, PlantId = At(r.ItemId).Plant, SourcePlantId = From(r.ItemId), Make = r.Make && From(r.ItemId) is null })],
            Orders = [.. result.Orders.Select(o => o with { ItemId = At(o.ItemId).Item, PlantId = At(o.ItemId).Plant, SourcePlantId = From(o.ItemId), Make = o.Make && From(o.ItemId) is null })],
            Advices = [.. result.Advices.Select(a => a with { ItemId = At(a.ItemId).Item, PlantId = At(a.ItemId).Plant })],
            Pegs = [.. result.Pegs.Select(p => p with { ItemId = At(p.ItemId).Item })],
        }, x.Info, warnings);
    }

    internal static void NoBomWarning(List<string> warnings, MrpResult result, Inputs x)
    {
        var noBom = result.Orders.Where(o => o.Make && !x.TransferFrom.ContainsKey(o.ItemId) && !x.HasBom.Contains(o.ItemId)).Select(o => x.Items[o.ItemId].Code).Distinct().ToList();
        if (noBom.Count > 0) warnings.Add($"Sản xuất nhưng chưa khai định mức NVL (không tính được NVL cần): {string.Join(", ", noBom)}.");
    }

    internal static async Task<Inputs> InputsAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction? tx, int companyId, DateTime start, DateTime end,
        MrpRunInput i, int[]? wh, IEnumerable<(int ItemId, int? PlantId)> extra, int? plant = null)
    {
        var p = new { companyId, start, end, wh };
        // Đơn bán còn phải giao / đơn mua còn phải nhận (chứng từ đã ghi sổ gắn dòng đơn; dòng hoá đơn lập từ phiếu giao không tính lại).
        var orderFlows = (await conn.QueryAsync<(int ItemId, DateTime Date, decimal Quantity, string Kind, string Source, int? Wh, int Doc, int Line, decimal Total)>("""
            select x."ItemId", x."Date", x."Quantity", x."Kind", x."Source", x.warehouse_id, x.order_id, x.line_id, x.total from (
                select ol.item_id as "ItemId", ol.warehouse_id, ol.order_id, ol.id as line_id, ol.quantity as total, coalesce(o.delivery_date, o.order_date)::timestamp as "Date",
                       ol.quantity - coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                                               where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0) as "Quantity",
                       o.kind::text as "Kind", (case o.kind when 'SO' then 'Đơn bán ' else 'Đơn mua ' end) || o.order_no || ' · ' || p.code as "Source"
                from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id join partners p on p.id = o.partner_id
                where o.company_id = @companyId and o.status = 'open' and o.kind in ('SO', 'PO') and i.item_type <> 'service'
            ) x where x."Quantity" > 0
            """, p, tx)).Select(x => new MrpFlow(x.ItemId, x.Date, x.Quantity, x.Kind, x.Source) { Warehouse = x.Wh, Doc = x.Doc, Line = x.Line, Total = x.Total }).ToList();
        var sales = orderFlows.Where(f => f.Kind == "SO").ToList();
        var supplies = orderFlows.Where(f => f.Kind == "PO").ToList();
        var demands = new List<MrpFlow>(sales);

        // Đề nghị mua đang mở: phần chưa đặt mua.
        if (i.IncludeRequests)
            supplies.AddRange((await conn.QueryAsync<(int ItemId, DateTime Date, decimal Quantity, string Source, int? Wh, int Doc, int Line, decimal Total)>("""
                select x."ItemId", x."Date", x."Quantity", x."Source", x.warehouse_id, x.order_id, x.line_id, x.total from (
                    select ol.item_id as "ItemId", ol.warehouse_id, ol.order_id, ol.id as line_id, ol.quantity as total, coalesce(o.delivery_date, o.order_date)::timestamp as "Date",
                           ol.quantity - coalesce((select sum(x.quantity) from order_lines x join orders xo on xo.id = x.order_id
                                                   where x.request_line_id = ol.id and xo.kind = 'PO' and xo.status <> 'cancelled'), 0) as "Quantity",
                           'Đề nghị mua ' || o.order_no as "Source"
                    from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id
                    where o.company_id = @companyId and o.status = 'open' and o.kind = 'PR' and i.item_type <> 'service'
                ) x where x."Quantity" > 0
                """, p, tx)).Select(x => new MrpFlow(x.ItemId, x.Date, x.Quantity, "PR", x.Source) { Warehouse = x.Wh, Doc = x.Doc, Line = x.Line, Total = x.Total }));

        var (prodSupplies, prodDemands) = await ProductionFlowsAsync(conn, tx, companyId, start);
        supplies.AddRange(prodSupplies.Where(f => f.Kind != "BY" || i.IncludeByproducts));
        demands.AddRange(prodDemands);

        // Dự báo / kế hoạch nhu cầu trong kỳ.
        if (i.IncludeForecasts)
        {
            var fc = (await conn.QueryAsync<MrpFlow>("""
                select f.item_id as "ItemId", f.need_date::timestamp as "Date", f.quantity as "Quantity", 'FC'::text as "Kind",
                       'Dự báo / kế hoạch' || coalesce(': ' || f.note, '') as "Source"
                from mrp_forecasts f where f.company_id = @companyId and f.need_date between @start::date and @end::date
                """, p, tx)).ToList();
            demands.AddRange(i.ConsumeForecasts ? Mrp.ConsumeForecast(fc, sales) : fc);
        }

        // Hoạch định riêng một số kho: chỉ tính đơn, lệnh ghi các kho đó. Khoản chưa ghi kho (dự báo không có ô kho) chỉ thuộc lần chạy mọi kho — nêu ra để không đặt thiếu.
        var warnings = new List<string>();
        if (wh is not null)
        {
            var none = new[] { (Flows: demands, Names: new[] { ("SO", "đơn bán"), ("FC", "mặt hàng có dự báo"), ("MO", "lệnh sản xuất chưa ghi kho vật tư") }),
                               (Flows: supplies, Names: new[] { ("PO", "đơn mua"), ("PR", "đề nghị mua"), ("MO", "lệnh sản xuất chưa ghi kho thành phẩm"), ("WIP", "mặt hàng đã báo hoàn thành chưa nhập kho") }) }
                .SelectMany(x => x.Names.Select(n => (Name: n.Item2, Count: x.Flows.Where(f => f.Kind == n.Item1 && f.Warehouse is null && f.Date <= end)
                    .Select(f => n.Item1 is "FC" or "WIP" ? f.ItemId.ToString() : f.Doc?.ToString() ?? f.Source).Distinct().Count()))).Where(x => x.Count > 0).ToList();
            if (none.Count > 0) warnings.Add($"Chưa ghi kho nên không tính vào kho đang chọn, chỉ tính khi chạy Mọi kho: {string.Join(", ", none.Select(x => $"{x.Count} {x.Name}"))}.");
            bool Out(MrpFlow f) => f.Warehouse is not int w || !wh.Contains(w);
            demands.RemoveAll(Out);
            supplies.RemoveAll(Out);
        }

        // Chứng từ kho ghi sổ với ngày sau ngày tính.
        foreach (var s in await conn.QueryAsync<(int ItemId, DateTime Date, decimal In, decimal Out, string No, int Wh)>("""
                select item_id, posting_date::timestamp, qty_in, qty_out, voucher_type || ' ' || voucher_no, warehouse_id from stock_entries
                where company_id = @companyId and posting_date > @start::date and posting_date <= @end::date and (@wh::int[] is null or warehouse_id = any(@wh))
                  and not exists(select 1 from warehouses tw where tw.id = warehouse_id and tw.is_transit)
                """, p, tx))
        {
            if (s.In > 0) supplies.Add(new MrpFlow(s.ItemId, s.Date, s.In, "IN", $"Nhập kho {s.No}") { Warehouse = s.Wh });
            if (s.Out > 0) demands.Add(new MrpFlow(s.ItemId, s.Date, s.Out, "OUT", $"Xuất kho {s.No}") { Warehouse = s.Wh });
        }

        // Nhiều nhà máy (270): không chọn kho thì mỗi cặp (mặt hàng, nhà máy) tính riêng; chọn một nhà máy thì chỉ giữ phần của nhà máy đó.
        var all = await PlantStore.ContextAsync(conn, tx, companyId);
        var plants = wh is null ? all : null;
        var keys = new PlantStore.Keys(plants is not null && plant is null);
        // Quy trình theo nhà máy: nhà máy đang chọn, hoặc nhà máy của kho đang chọn.
        var routePlant = plant ?? (all is not null && wh is [var firstWh, ..] && all.WarehousePlant.TryGetValue(firstWh, out var wp) ? wp : null);
        if (plants is not null)
        {
            var loose = demands.Concat(supplies).Where(f => f.Warehouse is null).Select(f => f.Doc is int d ? $"{f.Kind}{d}" : f.Source).Distinct().Count();
            if (loose > 0)
                warnings.Add($"{loose} chứng từ, dự báo chưa ghi kho: tính vào nhà máy khai là nơi sản xuất mặt hàng đó, không khai thì nhà máy mặc định {plants.Default.Code}.");
            List<MrpFlow> Assign(List<MrpFlow> list) => [.. list.Select(f => (Flow: f, Plant: plants.Of(f.Warehouse, f.ItemId))).Where(x => plant is null || x.Plant == plant).Select(x => x.Flow with { ItemId = keys.Of(x.Flow.ItemId, x.Plant) })];
            demands = Assign(demands);
            supplies = Assign(supplies);
        }
        (int Item, int Plant) At(int key) => keys.Back(key) is var (item, p2) ? (item, p2 ?? plant ?? 0) : default;

        // Mặt hàng cần xét: có nhu cầu / nguồn, có tồn an toàn, và NVL (nhiều cấp) của chúng.
        var norms = (await conn.QueryAsync<(int ProductId, int MaterialId, decimal Quantity, decimal LossRate, DateTime? From, DateTime? To, decimal Fixed)>("""
            select product_id, material_id, quantity, loss_rate, valid_from::timestamp, valid_to::timestamp, fixed_loss from bom_norms
            where company_id = @companyId and kind = 'production' and (valid_to is null or valid_to >= @start::date)
            """, p, tx)).Select(b => new MrpBom(b.ProductId, b.MaterialId, ProductionOrders.PerUnit(b.Quantity, b.LossRate), b.From, b.To, b.Fixed)).ToLookup(b => b.ProductId);
        // Bộ định mức riêng của nhà máy: các bản đang dùng theo ngày hiệu lực, như view bom_norms.
        var ownBoms = plants?.Sources.Values.Select(s => s.BomId).OfType<int>().Distinct().ToArray() ?? [];
        var own = (await conn.QueryAsync<(int BomId, int MaterialId, decimal Quantity, decimal LossRate, DateTime? From, DateTime? To, decimal Fixed)>("""
            with v as (select id, bom_id, base_quantity, valid_from, lead(valid_from) over (partition by bom_id order by valid_from nulls first) - 1 as valid_to from bom_versions where status = 'active' and bom_id = any(@ownBoms))
            select v.bom_id, l.material_id, round(l.quantity / v.base_quantity, 10), l.loss_rate, v.valid_from::timestamp, v.valid_to::timestamp, l.fixed_loss
            from v join bom_lines l on l.version_id = v.id where v.valid_to is null or v.valid_to >= @start::date
            """, new { ownBoms, start }, tx)).ToLookup(b => b.BomId, b => new MrpBom(0, b.MaterialId, ProductionOrders.PerUnit(b.Quantity, b.LossRate), b.From, b.To, b.Fixed));
        IEnumerable<MrpBom> NormsOf(int item, int at) => plants?.Source(item, at)?.BomId is int b ? own[b] : norms[item];

        var safety = new Dictionary<int, decimal>();
        if (i.UseSafetyStock)
        {
            if (plants is null)
                safety = (await conn.QueryAsync<(int Id, decimal Min)>("""
                    select id, item_min_stock(id, @wh::int[]) from items where company_id = @companyId and is_active and item_type <> 'service' and item_min_stock(id, @wh::int[]) > 0
                    """, p, tx)).ToDictionary(x => x.Id, x => x.Min);
            else
            {
                // Tồn tối thiểu khai theo kho thì cộng các kho của nhà máy; chỉ khai chung thì giữ ở nhà máy làm mặt hàng (không có thì nhà máy mặc định), không nhân lên từng nhà máy.
                var levels = (await conn.QueryAsync<(int Item, int Wh, decimal Min)>("""
                    select l.item_id, l.warehouse_id, l.min_stock from item_warehouse_levels l join items i on i.id = l.item_id where i.company_id = @companyId and i.is_active and i.item_type <> 'service'
                    """, p, tx)).ToList();
                var leveled = levels.Select(l => l.Item).ToHashSet();
                void Keep(int item, int at, decimal min)
                {
                    if (min > 0 && (plant is null || plant == at)) safety[keys.Of(item, at)] = safety.GetValueOrDefault(keys.Of(item, at)) + min;
                }
                foreach (var l in levels.Where(l => plants.WarehousePlant.ContainsKey(l.Wh))) Keep(l.Item, plants.WarehousePlant[l.Wh], l.Min);
                foreach (var (id, min) in await conn.QueryAsync<(int, decimal)>("select id, min_stock from items where company_id = @companyId and is_active and item_type <> 'service' and min_stock > 0", p, tx))
                    if (!leveled.Contains(id)) Keep(id, plants.Home(id), min);
            }
        }

        var bom = new List<MrpBom>();
        var transferFrom = new Dictionary<int, int>();
        var ids = demands.Select(d => d.ItemId).Concat(supplies.Where(s => s.Kind != "BY").Select(s => s.ItemId)).Concat(safety.Keys)
            .Concat(extra.Select(x => keys.Of(x.ItemId, x.PlantId ?? plant ?? plants?.Default.Id ?? 0))).ToHashSet();
        var stack = new Stack<int>(ids);
        while (stack.Count > 0)
        {
            var key = stack.Pop();
            var (item, at) = At(key);
            void Use(MrpBom b)
            {
                bom.Add(b);
                if (ids.Add(b.MaterialId)) stack.Push(b.MaterialId);
            }
            var source = plants?.Source(item, at);
            if (source is { Source: "transfer", FromPlantId: int from })
            {
                transferFrom[key] = from;
                // Tính mọi nhà máy: điều chuyển dự kiến là nhu cầu 1 : 1 ở nhà máy cấp. Tính một nhà máy: chỉ nêu số cần điều chuyển đến.
                if (plant is null) Use(new MrpBom(key, keys.Of(item, from), 1));
            }
            else if (source?.Source != "buy")
                foreach (var n in NormsOf(item, at)) Use(n with { ProductId = key, MaterialId = keys.Of(n.MaterialId, at) });
        }
        // Phụ phẩm không ai cần đến thì không đưa vào bảng kết quả.
        supplies.RemoveAll(s => s.Kind == "BY" && !ids.Contains(s.ItemId));
        var idArr = ids.Select(k => At(k).Item).Distinct().ToArray();
        var rows = (await conn.QueryAsync<ItemRow>("""
            select i.id as "Id", i.code as "Code", i.name as "Name", i.unit as "Unit", i.lead_time_days as "LeadTimeDays", i.min_order_qty as "MinOrderQty", i.order_multiple as "OrderMultiple",
                   i.supply_type as "SupplyType", i.fence_days as "FenceDays"
            from items i where i.company_id = @companyId and i.id = any(@idArr) and i.item_type <> 'service'
            """, new { companyId, idArr }, tx)).ToDictionary(r => r.Id);
        var stock = await conn.QueryAsync<(int ItemId, int Wh, decimal Qty)>("""
            select item_id, coalesce(warehouse_id, 0), sum(q) from (
                select item_id, warehouse_id, quantity as q from item_openings where company_id = @companyId and item_id = any(@idArr) and (@wh::int[] is null or warehouse_id = any(@wh))
                union all
                select item_id, warehouse_id, qty_in - qty_out from stock_entries where company_id = @companyId and item_id = any(@idArr) and posting_date <= @start::date
                  and (@wh::int[] is null or warehouse_id = any(@wh))
                union all
                -- Hàng khoá kiểm tra chất lượng (158): không đạt chưa xử lý luôn trừ; chờ kiểm trừ trừ khi đơn vị chọn tính vào tồn dùng được.
                select item_id, warehouse_id, -qty from qc_hold_moves where company_id = @companyId and item_id = any(@idArr) and d <= @start::date
                  and (@wh::int[] is null or warehouse_id = any(@wh)) and (not @pendingOk or stage = 'rejected')
                union all
                -- Lô đang thu hồi có chặn (159): không đưa vào sản xuất / bán được — trừ tồn của lô đến ngày tính.
                select m.item_id, m.warehouse_id, -m.quantity from lot_moves m left join vouchers v on v.id = m.move_voucher_id
                where m.company_id = @companyId and m.item_id = any(@idArr) and (@wh::int[] is null or m.warehouse_id = any(@wh))
                  and (v.id is null or v.posting_date <= @start::date)
                  and exists(select 1 from lot_recall_blocked b where b.company_id = m.company_id and (b.lot_line_id = m.lot_line_id or b.lot_opening_id = m.lot_opening_id))
            ) x where not exists(select 1 from warehouses tw where tw.id = x.warehouse_id and tw.is_transit) -- hàng đi đường là nguồn ngày phải đến (270)
            group by 1, 2
            """, new { companyId, idArr, start, wh, pendingOk = await AvailabilityEndpoints.QcPendingAvailableAsync(conn, tx, companyId) }, tx);
        var onHand = new Dictionary<int, decimal>();
        foreach (var s in stock)
        {
            var at = plants?.Of(s.Wh, s.ItemId) ?? 0;
            if (plants is not null && plant is not null && at != plant) continue;
            var key = keys.Of(s.ItemId, at);
            onHand[key] = onHand.GetValueOrDefault(key) + s.Qty;
        }

        var items = new Dictionary<int, MrpItem>();
        var hasBom = new HashSet<int>();
        var fenced = new Dictionary<int, int>();
        var settings = await SettingsAsync(conn, tx, companyId);
        foreach (var key in ids)
        {
            var (item, at) = At(key);
            if (!rows.TryGetValue(item, out var r)) continue;
            var from = transferFrom.TryGetValue(key, out var f) ? plants!.Get(f).Code : null;
            var made = NormsOf(item, at).Any();
            if (made && from is null) hasBom.Add(key);
            var source = plants?.Source(item, at)?.Source;
            var make = from is not null ? plant is null : source == "make" || source != "buy" && (r.SupplyType == "make" || r.SupplyType == "auto" && made);
            var code = plants is not null && plant is null ? $"{r.Code} ({plants.Get(at).Code})" : r.Code;
            items[key] = from is not null
                ? new MrpItem(key, code, onHand.GetValueOrDefault(key), safety.GetValueOrDefault(key), plants!.Source(item, at)!.TransferDays, 0, 0, make) { TransferFrom = from }
                : new MrpItem(key, code, onHand.GetValueOrDefault(key), safety.GetValueOrDefault(key), r.LeadTimeDays, r.MinOrderQty, r.OrderMultiple, make);
            if ((r.FenceDays ?? settings.FenceDays ?? 0) is > 0 and var fence) fenced[key] = fence;
        }

        var byproducts = new List<MrpByproduct>();
        if (i.IncludeByproducts)
        {
            var yields = (await conn.QueryAsync<(int ProductId, int? BomId, int ItemId, decimal PerUnit, DateTime? From, DateTime? To)>("""
                select n.product_id, null::int, b.item_id, round(b.quantity / v.base_quantity, 10), n.valid_from::timestamp, n.valid_to::timestamp
                from (select distinct product_id, version_id, valid_from, valid_to from bom_norms where company_id = @companyId and kind = 'production' and (valid_to is null or valid_to >= @start::date)) n
                join bom_versions v on v.id = n.version_id join bom_byproducts b on b.version_id = v.id where b.item_id = any(@idArr)
                union all
                select s.product_id, v.bom_id, b.item_id, round(b.quantity / v.base_quantity, 10), v.valid_from::timestamp, v.valid_to::timestamp
                from (select id, bom_id, base_quantity, valid_from, lead(valid_from) over (partition by bom_id order by valid_from nulls first) - 1 as valid_to from bom_versions where status = 'active' and bom_id = any(@ownBoms)) v
                join boms s on s.id = v.bom_id join bom_byproducts b on b.version_id = v.id where b.item_id = any(@idArr)
                """, new { companyId, start, idArr, ownBoms }, tx)).ToLookup(y => (y.ProductId, y.BomId));
            foreach (var key in items.Keys.Where(k => !transferFrom.ContainsKey(k)).ToList())
            {
                var (item, at) = At(key);
                byproducts.AddRange(yields[(item, plants?.Source(item, at)?.BomId)].Select(y => new MrpByproduct(key, keys.Of(y.ItemId, at), y.PerUnit, y.From, y.To)));
            }
        }

        // Sản xuất có quy trình công nghệ (162): ngày bắt đầu lập lịch lùi theo công đoạn / lịch năng lực thay cho số ngày sản xuất cố định.
        var release = await RoutingStore.MrpReleaseAsync(conn, tx, companyId);
        return new Inputs(demands, supplies, bom, items, rows.Values.ToDictionary(r => r.Id, r => new ItemInfo(r.Code, r.Name, r.Unit, r.LeadTimeDays)), hasBom,
            (key, qty, need) => transferFrom.ContainsKey(key) ? null : release(At(key).Item, plants is not null ? At(key).Plant : routePlant, qty, need), warnings)
        {
            Settings = settings, Byproducts = byproducts, Fence = fenced, Keys = keys, Plant = plant, TransferFrom = transferFrom,
        };
    }

    /// <summary>Vật tư cần đặt thêm mà có vật tư thay còn tồn (265): chỉ ghi chú để người mua cân nhắc, không trừ vào số cần đặt.</summary>
    private static async Task<Dictionary<int, string>> SubstituteNotesAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, DateTime date, int[]? wh, int[] ids)
    {
        if (ids.Length == 0) return [];
        var rows = (await conn.QueryAsync<(int MaterialId, int SubstituteId, string Code, string Unit, decimal Factor)>($"""
            select n.material_id, s.material_id, i.code, i.unit, min(s.factor) from bom_norms n join bom_substitutes s on s.line_id = n.line_id join items i on i.id = s.material_id
            where n.company_id = @companyId and n.kind = 'production' and n.material_id = any(@ids) and {BomStore.At("@date::date")}
              and (s.valid_from is null or s.valid_from <= @date::date) and (s.valid_to is null or s.valid_to >= @date::date)
            group by 1, 2, 3, 4 order by min(s.priority), i.code
            """, new { companyId, ids, date }, tx)).ToList();
        if (rows.Count == 0) return [];
        var stock = await BomStore.OnHandAsync(conn, tx, companyId, rows.Select(r => r.SubstituteId).Distinct().ToArray(), wh, date);
        var vi = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
        return rows.Where(r => stock.GetValueOrDefault(r.SubstituteId) > 0).GroupBy(r => r.MaterialId)
            .ToDictionary(g => g.Key, g => string.Join("; ", g.Select(r => $"{r.Code} còn {stock[r.SubstituteId].ToString("#,##0.###", vi)} {r.Unit}{(r.Factor == 1 ? "" : $" (1 = {r.Factor.ToString("0.######", vi)})")}")));
    }

    /// <summary>Nhà cung cấp, giá mặc định cho mua dự kiến: NCC thường mua của mặt hàng (không có thì NCC lần mua gần nhất); giá mua gần nhất, không có thì giá mua danh mục.</summary>
    private static async Task<Dictionary<int, (int? SupplierId, decimal? Price)>> SupplierDefaultsAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx,
        int companyId, int[] ids)
    {
        if (ids.Length == 0) return [];
        var rows = await conn.QueryAsync<(int ItemId, int? SupplierId, decimal? Price)>("""
            with last_buy as (
                select distinct on (t.item_id) t.item_id, v.partner_id, round(t.net_vnd / nullif(t.quantity, 0), 2) as price
                from trade_lines t join vouchers v on v.id = t.voucher_id
                where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and t.quantity > 0 and t.item_id = any(@ids)
                order by t.item_id, v.posting_date desc, v.id desc
            )
            select i.id, coalesce(i.supplier_id, lb.partner_id), coalesce(lb.price, nullif(i.purchase_price, 0))
            from items i left join last_buy lb on lb.item_id = i.id where i.id = any(@ids)
            """, new { companyId, ids }, tx);
        return rows.ToDictionary(r => r.ItemId, r => (r.SupplierId, r.Price));
    }

    private static async Task<object> DetailAsync(Npgsql.NpgsqlConnection conn, int companyId, int id)
    {
        var h = await conn.QuerySingleOrDefaultAsync<(int Id, DateTime RunDate, DateTime EndDate, string Bucket, string Options, string Result, string? Note,
            DateTime CreatedAt, string? CreatedBy)>("""
            select r.id, r.run_date::timestamp, r.end_date::timestamp, r.bucket, r.options::text, r.result::text, r.note, r.created_at::timestamp, u.full_name
            from mrp_runs r left join users u on u.id = r.created_by where r.id = @id and r.company_id = @companyId
            """, new { id, companyId });
        if (h.Id == 0) throw new ErpException("Không tìm thấy lần chạy MRP.", 404);
        var orders = await conn.QueryAsync("""
            select p.id, p.seq, p.item_id, i.code as item_code, i.name as item_name, i.unit, p.make, p.quantity, p.release_date, p.need_date, p.late,
                   p.supplier_id, s.code as supplier_code, s.name as supplier_name, p.unit_price, i.lead_time_days,
                   p.order_id, o.kind as order_kind, o.order_no, o.status as order_status,
                   p.production_order_id, po.code as production_order_code, po.status as production_order_status, p.converted_at, p.plan_id, p.plan_period, pp.name as plan_name,
                   p.plant_id, pl.code as plant_code, p.source_plant_id, sp.code as source_plant_code, p.transfer_id, pt.transfer_no, pt.status as transfer_status
            from mrp_planned_orders p join items i on i.id = p.item_id left join partners s on s.id = p.supplier_id
            left join plants pl on pl.id = p.plant_id left join plants sp on sp.id = p.source_plant_id left join plant_transfers pt on pt.id = p.transfer_id
            left join orders o on o.id = p.order_id left join production_orders po on po.id = p.production_order_id left join production_plans pp on pp.id = p.plan_id
            where p.run_id = @id order by p.make desc, p.release_date, i.code, p.seq
            """, new { id });
        using var options = JsonDocument.Parse(h.Options);
        using var result = JsonDocument.Parse(h.Result);
        return new
        {
            id = h.Id, run_date = h.RunDate, end_date = h.EndDate, bucket = h.Bucket, note = h.Note, created_at = h.CreatedAt, created_by_name = h.CreatedBy,
            options = options.RootElement.Clone(), items = result.RootElement.GetProperty("items").Clone(),
            warnings = result.RootElement.GetProperty("warnings").Clone(), orders, advices = await MrpAdviceEndpoints.ListAsync(conn, id),
        };
    }
}
