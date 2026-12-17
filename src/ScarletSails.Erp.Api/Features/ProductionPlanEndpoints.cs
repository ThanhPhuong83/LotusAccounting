using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PlanCellInput(int ItemId, DateTime Period, decimal Quantity);
public sealed record PlanCreateInput(string? Name, DateTime From, DateTime To, string? Bucket, int? WarehouseId, int[]? ItemIds, int? PlantId = null);
public sealed record PlanSaveInput(string? Name, int[]? ItemIds, List<PlanCellInput>? Cells);
/// <param name="Suggest">Mặt hàng cần phần mềm tính lại số đề xuất; mặt hàng khác giữ số trong Cells.</param>
public sealed record PlanPreviewInput(int[]? ItemIds, List<PlanCellInput>? Cells, int[]? Suggest);
public sealed record PlanNoteInput(string? Note);
public sealed record PlanSettingsInput(bool Approval);
public sealed record PlanOrdersInput(List<PlanCellInput>? Cells, DateTime? OrderDate, int? WarehouseId, int? FinishedWarehouseId);

/// <summary>
/// Kế hoạch sản xuất tổng thể (267): số sản xuất từng mặt hàng theo tuần / tháng, tồn dự kiến, tải trung tâm công việc; chốt (duyệt tuỳ chọn), sửa sau chốt là
/// bản mới; ra lệnh sản xuất từ ô kế hoạch; theo dõi kế hoạch — đã ra lệnh — đã hoàn thành. Hoạch định vật tư lấy số của bản đang dùng.
/// </summary>
public static class ProductionPlanEndpoints
{
    private const int MaxItems = 300;

    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private static async Task<bool> ApprovalAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId)
        => await conn.ExecuteScalarAsync<bool?>("select plan_approval from company_settings where company_id = @companyId", new { companyId }, tx) ?? false;

    private sealed record PlanRow(int Id, string Name, DateTime From, DateTime To, string Bucket, int? WarehouseId, DateTime? StoppedAt, string? StopReason, int? PlantId)
    {
        public List<PlanPeriod> Periods => ProductionPlans.Periods(From, To, Bucket);
    }

    private static async Task<PlanRow> PlanAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<PlanRow>("""
            select id as "Id", name as "Name", from_date::timestamp as "From", to_date::timestamp as "To", bucket as "Bucket", warehouse_id as "WarehouseId",
                   stopped_at::timestamp as "StoppedAt", stop_reason as "StopReason", plant_id as "PlantId"
            from production_plans where id = @id and company_id = @companyId
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy kế hoạch sản xuất.", 404);

    private sealed record VersionRow(int Id, int No, string Status, int? CreatedBy);

    private static async Task<VersionRow?> VersionAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int planId, params string[] status)
        => await conn.QuerySingleOrDefaultAsync<VersionRow>("""
            select id as "Id", version_no as "No", status as "Status", created_by as "CreatedBy" from production_plan_versions where plan_id = @planId and status = any(@status)
            """, new { planId, status }, tx);

    private static async Task<Dictionary<(int ItemId, DateTime Period), decimal>> CellsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int versionId)
        => (await conn.QueryAsync<(int ItemId, DateTime Period, decimal Quantity)>(
            "select item_id, period_start::timestamp, quantity from production_plan_lines where version_id = @versionId", new { versionId }, tx)).ToDictionary(x => (x.ItemId, x.Period), x => x.Quantity);

    private static async Task SaveCellsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int versionId, IReadOnlyCollection<int> items, IReadOnlyCollection<PlanPeriod> periods,
        IReadOnlyDictionary<(int, DateTime), decimal> cells)
    {
        await conn.ExecuteAsync("delete from production_plan_lines where version_id = @versionId", new { versionId }, tx);
        var rows = items.SelectMany(i => periods.Select(p => (Item: i, p.Start, Qty: cells.GetValueOrDefault((i, p.Start))))).ToList();
        await conn.ExecuteAsync("""
            insert into production_plan_lines(version_id, item_id, period_start, quantity)
            select @versionId, x.i, x.s::date, x.q from unnest(@items::int[], @starts::text[], @qty::numeric[]) as x(i, s, q)
            """, new { versionId, items = rows.Select(r => r.Item).ToArray(), starts = rows.Select(r => r.Start.ToString("yyyy-MM-dd")).ToArray(), qty = rows.Select(r => r.Qty).ToArray() }, tx);
    }

    /// <summary>Mặt hàng lập lệnh sản xuất được và đơn vị tự sản xuất — cùng điều kiện với hoạch định vật tư.</summary>
    private const string MakeSql = """
        i.item_type in ('finished', 'goods') and (i.supply_type = 'make' or (i.supply_type = 'auto' and exists(select 1 from bom_norms b where b.company_id = i.company_id
            and b.product_id = i.id and b.kind = 'production' and (b.valid_to is null or b.valid_to >= current_date))))
        """;

    private static async Task<int[]> ItemsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int[]? itemIds)
    {
        var items = (itemIds ?? []).Distinct().ToArray();
        if (items.Length == 0) throw new ErpException("Chọn ít nhất một mặt hàng đưa vào kế hoạch.");
        if (items.Length > MaxItems) throw new ErpException($"Một kế hoạch tối đa {MaxItems} mặt hàng.");
        var ok = (await conn.QueryAsync<int>($"select i.id from items i where i.company_id = @companyId and i.id = any(@items) and {MakeSql}", new { companyId, items }, tx)).ToHashSet();
        if (ok.Count == items.Length) return items;
        var bad = (await conn.QueryAsync<string>("select code from items where company_id = @companyId and id = any(@ids) order by code",
            new { companyId, ids = items.Where(x => !ok.Contains(x)).ToArray() }, tx)).ToList();
        throw new ErpException(bad.Count == 0 ? "Có mặt hàng không thuộc đơn vị."
            : $"Chỉ lập kế hoạch cho thành phẩm, hàng hoá tự sản xuất (có định mức hoặc Cách cung ứng là Sản xuất): {string.Join(", ", bad)}.");
    }

    /// <summary>Kiểm mặt hàng, kỳ, số lượng gửi lên.</summary>
    private static async Task<(int[] Items, Dictionary<(int ItemId, DateTime Period), decimal> Cells)> ReadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId,
        PlanRow plan, int[]? itemIds, List<PlanCellInput>? cells)
    {
        var items = await ItemsAsync(conn, tx, companyId, itemIds);
        var starts = plan.Periods.Select(p => p.Start).ToHashSet();
        var r = new Dictionary<(int, DateTime), decimal>();
        foreach (var c in cells ?? [])
        {
            if (!items.Contains(c.ItemId) || !starts.Contains(c.Period.Date)) throw new ErpException("Có ô không thuộc mặt hàng hoặc kỳ của kế hoạch.");
            if (c.Quantity < 0 || decimal.Round(c.Quantity, 3) != c.Quantity || c.Quantity > 999_999_999_999m) throw new ErpException("Số lượng kế hoạch không âm, tối đa 3 số lẻ.");
            if (!r.TryAdd((c.ItemId, c.Period.Date), c.Quantity)) throw new ErpException("Mỗi ô kế hoạch chỉ gửi một lần.");
        }
        return (items, r);
    }

    private static readonly MrpRunInput Options = new(null, null, null);

    // ================================================================ tính bảng kế hoạch

    private sealed record PlanOrderRow(int ItemId, DateTime Period, int OrderId, string Code, string Status, DateTime OrderDate, DateTime? DueDate, decimal Quantity, decimal Completed, decimal Ordered);

    private sealed record LoadPart(int Period, int WorkCenterId, string Kind, string ItemCode, string ItemName, decimal Quantity, string? Ref, decimal Hours);

    /// <summary>
    /// Bảng kế hoạch: diễn biến tồn từng mặt hàng theo kỳ (chạy hoạch định nhiều cấp với số kế hoạch đưa vào), số đề xuất của các mặt hàng trong
    /// <paramref name="suggest"/> (ghi vào <paramref name="cells"/>), giờ cần / giờ có của từng trung tâm theo kỳ. Kỳ đã qua chỉ có số kế hoạch, đã ra lệnh,
    /// đã hoàn thành.
    /// </summary>
    private static async Task<object> GridAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, PlanRow plan, int[] items,
        Dictionary<(int ItemId, DateTime Period), decimal> cells, HashSet<int> suggest, IReadOnlyDictionary<(int ItemId, DateTime Period), decimal>? before)
    {
        var today = DateTime.Today;
        var periods = plan.Periods;
        var orders = (await conn.QueryAsync<PlanOrderRow>("""
            select item_id as "ItemId", period_start::timestamp as "Period", order_id as "OrderId", code as "Code", status as "Status", order_date::timestamp as "OrderDate",
                   due_date::timestamp as "DueDate", quantity as "Quantity", completed as "Completed", ordered as "Ordered"
            from production_plan_orders where plan_id = @id order by order_date, code
            """, new { id = plan.Id }, tx)).ToList();
        var ordered = orders.GroupBy(o => (o.ItemId, o.Period)).ToDictionary(g => g.Key, g => (Ordered: g.Sum(x => x.Ordered), Completed: g.Sum(x => x.Completed)));
        var info = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit, decimal MinOrder, decimal Multiple)>(
            "select id, code, name, unit, min_order_qty, order_multiple from items where id = any(@items) order by code", new { items }, tx)).ToList();
        var warnings = new List<string>();
        var balances = new Dictionary<int, List<PlanBalance?>>();
        var lines = new Dictionary<int, List<MrpLine>>();
        var stock = new Dictionary<int, (decimal OnHand, decimal Safety)>();
        var centers = new List<object>();
        var open = plan.To >= today;
        if (open)
        {
            int[]? wh = plan.WarehouseId is int w ? [w] : null;
            var others = await ProductionPlanStore.ActiveAsync(conn, tx, companyId, today, plan.To, wh, plan.Id, plan.PlantId);
            var x = await MrpEndpoints.InputsAsync(conn, tx, companyId, today, plan.To, Options, wh, items.Concat(others.Closed.Keys).Select(k => (k, plan.PlantId)), plan.PlantId);
            warnings.AddRange(x.Warnings);
            var fixedCells = others.Cells.ToList();
            var closed = others.Closed.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
            void Close(int item, DateTime from, DateTime to)
            {
                if (!closed.TryGetValue(item, out var list)) closed[item] = list = [];
                list.Add((from, to));
            }
            foreach (var item in items)
            {
                // Số đề xuất chỉ đặt trong các kỳ của kế hoạch; phần thiếu trước kế hoạch dồn vào kỳ đầu.
                if (suggest.Contains(item))
                {
                    if (today < plan.From) Close(item, today, plan.From.AddDays(-1));
                    // Kỳ nằm trọn trong khoảng giữ nguyên (268): giữ số đang có trên bảng.
                    if (x.Fence.TryGetValue(item, out var fence))
                        foreach (var p in periods.Where(p => p.End >= today && p.End < today.AddDays(fence)))
                            if (ProductionPlans.ToOrder(cells.GetValueOrDefault((item, p.Start)), ordered.GetValueOrDefault((item, p.Start)).Ordered) is > 0 and var keep)
                                fixedCells.Add(new MrpPlanQty(plan.Id, item, p.Start, p.End, keep));
                    continue;
                }
                Close(item, today < plan.From ? today : plan.From, plan.To);
                foreach (var p in periods.Where(p => p.End >= today))
                    if (ProductionPlans.ToOrder(cells.GetValueOrDefault((item, p.Start)), ordered.GetValueOrDefault((item, p.Start)).Ordered) is > 0 and var left)
                        fixedCells.Add(new MrpPlanQty(plan.Id, item, p.Start, p.End, left));
            }
            var bucketOf = ProductionPlans.BucketOf(periods, today);
            var result = Mrp.Run(today, plan.To, "day", x.Items, x.Bom, x.Demands, x.Supplies, x.Release, x.Options(today, fixedCells, closed, bucketOf));
            warnings.AddRange(x.SlipWarnings(result));
            warnings.AddRange(x.FenceWarnings(result with { Held = [.. result.Held.Where(h => suggest.Contains(h.ItemId))] }));
            MrpEndpoints.NoBomWarning(warnings, result, x);
            foreach (var r in result.Items.Where(r => items.Contains(r.ItemId))) lines[r.ItemId] = r.Lines;
            foreach (var item in items)
            {
                stock[item] = (x.Items[item].OnHand, x.Items[item].SafetyStock);
                balances[item] = ProductionPlans.Balances(periods, today, x.Items[item].OnHand, lines.GetValueOrDefault(item) ?? []);
                if (!suggest.Contains(item)) continue;
                for (var k = 0; k < periods.Count; k++)
                    if (balances[item][k] is { } b) cells[(item, periods[k].Start)] = ordered.GetValueOrDefault((item, periods[k].Start)).Ordered + b.Planned;
            }

            // Tải trung tâm: số kế hoạch tính gọn vào kỳ của nó; lệnh đang có theo lịch công đoạn.
            var loads = new List<LoadPart>();
            var make = result.Orders.Where(o => o.Make && !x.TransferFrom.ContainsKey(o.ItemId)).ToList();
            var ids = make.Select(o => o.ItemId).Distinct().ToArray();
            var steps = (await conn.QueryAsync<(int ItemId, int Wc, decimal Setup, decimal Run)>(
                $"select r.item_id, r.work_center_id, r.setup_hours, r.run_hours from routing_operations r where r.company_id = @companyId and r.item_id = any(@ids) and {PlantStore.RoutingAt("r", "@plant")}", new { companyId, ids, plant = plan.PlantId }, tx))
                .ToLookup(s => s.ItemId, s => new PlanStep(s.Wc, s.Setup, s.Run));
            int PeriodOf(DateTime d) => periods.FindIndex(p => p.Start <= d && p.End >= d);
            foreach (var o in make)
            {
                var k = PeriodOf(bucketOf(o.NeedDate));
                if (k < 0) continue;
                var mine = items.Contains(o.ItemId) && (o.PlanId == plan.Id || o.PlanId is null);
                foreach (var (wc, hours) in ProductionPlans.Hours(steps[o.ItemId], o.Quantity))
                    loads.Add(new LoadPart(k, wc, mine ? "plan" : o.PlanId is null ? "mrp" : "other", x.Info[o.ItemId].Code, x.Info[o.ItemId].Name, o.Quantity,
                        o.PlanId is int pid && pid != plan.Id ? others.Items.First(i => i.Plan.Id == pid).Plan.Name : null, hours));
            }
            var from = plan.From > today ? plan.From : today;
            var (rows, cals) = await RoutingStore.LoadAsync(conn, tx, companyId, from, plan.To, null, false, today);
            foreach (var r in rows)
                foreach (var g in r.Days.GroupBy(kv => PeriodOf(kv.Key)).Where(g => g.Key >= 0))
                    loads.Add(new LoadPart(g.Key, r.WorkCenterId, "order", r.ItemCode, r.ItemName, r.Planned, r.OrderCode, g.Sum(kv => kv.Value)));
            var wcs = await conn.QueryAsync<(int Id, string Code, string Name)>(
                "select id, code, name from work_centers where company_id = @companyId and (is_active or id = any(@used)) and (@plant::int is null or plant_id = @plant) order by code",
                new { companyId, plant = plan.PlantId, used = loads.Select(l => l.WorkCenterId).Distinct().ToArray() }, tx);
            foreach (var c in wcs)
                centers.Add(new
                {
                    id = c.Id, code = c.Code, name = c.Name,
                    cells = periods.Select((p, k) =>
                    {
                        if (p.End < today) return null;
                        decimal cap = 0;
                        for (var d = p.Start < today ? today : p.Start; d <= p.End; d = d.AddDays(1)) cap += cals[c.Id].Capacity(d);
                        var parts = loads.Where(l => l.Period == k && l.WorkCenterId == c.Id).ToList();
                        var load = parts.Sum(l => l.Hours);
                        return new
                        {
                            capacity = decimal.Round(cap, 2), load = decimal.Round(load, 2), over = load > cap,
                            parts = parts.GroupBy(l => (l.Kind, l.ItemCode, l.ItemName, l.Ref)).Select(g => new
                            {
                                kind = g.Key.Kind, item_code = g.Key.ItemCode, item_name = g.Key.ItemName, @ref = g.Key.Ref,
                                quantity = g.Key.Kind == "order" ? g.First().Quantity : g.Sum(l => l.Quantity), hours = decimal.Round(g.Sum(l => l.Hours), 2),
                            }).OrderByDescending(l => l.hours).ToList(),
                        };
                    }).ToList(),
                });
            var noRouting = items.Where(i => !steps.Contains(i) && make.Any(o => o.ItemId == i)).Select(i => x.Info[i].Code).Order().ToList();
            if (noRouting.Count > 0 && centers.Count > 0) warnings.Add($"Chưa khai quy trình công nghệ nên không tính được giờ máy: {string.Join(", ", noRouting)}.");
        }
        return new
        {
            calc_date = today,
            periods = periods.Select(p => new { start = p.Start, end = p.End, past = p.End < today }),
            items = info.Select(i => new
            {
                item_id = i.Id, item_code = i.Code, item_name = i.Name, unit = i.Unit, min_order_qty = i.MinOrder, order_multiple = i.Multiple,
                on_hand = open ? stock[i.Id].OnHand : (decimal?)null, min_stock = open ? stock[i.Id].Safety : (decimal?)null,
                cells = periods.Select((p, k) =>
                {
                    var b = open ? balances[i.Id][k] : null;
                    var o = ordered.GetValueOrDefault((i.Id, p.Start));
                    var q = cells.GetValueOrDefault((i.Id, p.Start));
                    return new
                    {
                        quantity = q, ordered = o.Ordered, completed = o.Completed, to_order = ProductionPlans.ToOrder(q, o.Ordered),
                        before = before is not null && before.TryGetValue((i.Id, p.Start), out var old) ? old : (decimal?)null,
                        opening = b?.Opening, demand = b?.Demand, supply = b?.Supply, ending = b?.Ending,
                    };
                }),
                flows = (lines.GetValueOrDefault(i.Id) ?? []).Where(l => l.Kind is not ("OH" or "PLAN" or "MPS")).Select(l => new { date = l.Date, kind = l.Kind, source = l.Source, demand = l.Demand, supply = l.Supply }),
            }),
            centers, warnings,
            orders = orders.Select(o => new
            {
                item_id = o.ItemId, period = o.Period, id = o.OrderId, code = o.Code, status = o.Status, order_date = o.OrderDate, due_date = o.DueDate, quantity = o.Quantity, completed = o.Completed,
            }),
        };
    }

    // ================================================================ chốt

    /// <summary>Một mặt hàng không nằm trong hai kế hoạch đang dùng trùng thời gian, trùng kho.</summary>
    private static async Task EnsureNoOverlapAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, PlanRow plan, int versionId)
    {
        var bad = (await conn.QueryAsync<(string Code, string Plan)>("""
            select distinct i.code, p.name
            from production_plan_lines l join items i on i.id = l.item_id
            join production_plan_lines ol on ol.item_id = l.item_id join production_plan_versions ov on ov.id = ol.version_id and ov.status = 'active'
            join production_plans p on p.id = ov.plan_id
            where l.version_id = @versionId and p.company_id = @companyId and p.id <> @id and p.stopped_at is null and p.from_date <= @to::date and p.to_date >= @from::date
              and (p.warehouse_id is null or @wh::int is null or p.warehouse_id = @wh)
            order by 2, 1
            """, new { versionId, companyId, id = plan.Id, from = plan.From, to = plan.To, wh = plan.WarehouseId }, tx)).ToList();
        if (bad.Count > 0)
            throw new ErpException($"Mặt hàng đã có trong kế hoạch đang dùng trùng thời gian: {string.Join("; ", bad.GroupBy(x => x.Plan).Select(g => $"{string.Join(", ", g.Select(x => x.Code))} (\"{g.Key}\")"))}.", 409);
    }

    private static async Task ActivateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, PlanRow plan, int versionId, int approver)
    {
        if (plan.To < DateTime.Today) throw new ErpException("Kế hoạch đã hết hạn, không chốt được.");
        await EnsureNoOverlapAsync(conn, tx, companyId, plan, versionId);
        await conn.ExecuteAsync("update production_plan_versions set status = 'replaced' where plan_id = @id and status = 'active'", new { id = plan.Id }, tx);
        await conn.ExecuteAsync("update production_plan_versions set status = 'active', reject_note = null, approved_by = @approver, approved_at = now() where id = @versionId",
            new { versionId, approver }, tx);
        await conn.ExecuteAsync("update production_plans set stopped_at = null, stopped_by = null, stop_reason = null where id = @id and stopped_at is not null", new { id = plan.Id }, tx);
    }

    // ================================================================ API

    /// <summary>Khung chung cho thao tác ghi: khoá, mở giao dịch, nạp kế hoạch, ghi nhật ký.</summary>
    private static async Task<IResult> WriteAsync(HttpContext ctx, Db db, int id, string action, Func<NpgsqlConnection, NpgsqlTransaction, int, int, PlanRow, Task<string>> work)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ProductionPlanStore.LockAsync(conn, tx, companyId);
        var plan = await PlanAsync(conn, tx, companyId, id);
        var note = await work(conn, tx, companyId, userId, plan);
        await Audit.WriteAsync(conn, tx, companyId, userId, action, "production_plans", id, $"{plan.Name}: {note}");
        await tx.CommitAsync();
        return Results.Ok(new { id });
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/production-plans").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var plans = await conn.QueryAsync("""
                select p.id, p.name, p.from_date, p.to_date, p.bucket, p.warehouse_id, w.code as warehouse_code, p.plant_id, pl.code as plant_code, p.stopped_at, u.full_name as created_by_name,
                       a.version_no as active_no, d.version_no as draft_no, d.status as draft_status, d.reject_note,
                       (select count(distinct l.item_id)::int from production_plan_lines l where l.version_id = coalesce(a.id, d.id)) as items,
                       case when p.stopped_at is not null then 'stopped' when a.id is not null then 'active' else coalesce(d.status, 'draft') end as status
                from production_plans p left join plants pl on pl.id = p.plant_id left join warehouses w on w.id = p.warehouse_id left join users u on u.id = p.created_by
                left join production_plan_versions a on a.plan_id = p.id and a.status = 'active'
                left join production_plan_versions d on d.plan_id = p.id and d.status in ('draft', 'pending')
                where p.company_id = @companyId order by p.from_date desc, p.id desc
                """, new { companyId });
            return Results.Ok(new { approval = await ApprovalAsync(conn, null, companyId), plans });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, PlanSettingsInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("insert into company_settings(company_id, plan_approval) values (@companyId, @Approval) on conflict (company_id) do update set plan_approval = excluded.plan_approval",
                new { companyId, i.Approval });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "settings", companyId, i.Approval ? "Kế hoạch sản xuất phải duyệt" : "Kế hoạch sản xuất không phải duyệt");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Mặt hàng tự sản xuất để chọn vào kế hoạch, kèm nhu cầu đến hết khoảng (gồm nhu cầu của thành phẩm dùng nó) và số thiếu.
        g.MapGet("/candidates", async (HttpContext ctx, Db db, DateTime to, int? warehouseId, int? plantId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>(
                $"select i.id, i.code, i.name, i.unit from items i where i.company_id = @companyId and i.is_active and {MakeSql} order by i.code", new { companyId })).ToList();
            var today = DateTime.Today;
            var need = new Dictionary<int, (decimal Demand, decimal Short)>();
            if (to.Date >= today && to.Date <= today.AddYears(2) && rows.Count > 0)
            {
                int[]? wh = warehouseId is int w ? [w] : null;
                var plant = wh is null && await PlantStore.ContextAsync(conn, null, companyId) is { } ps ? plantId ?? ps.Default.Id : (int?)null;
                var x = await MrpEndpoints.InputsAsync(conn, null, companyId, today, to.Date, Options, wh, [], plant);
                foreach (var r in Mrp.Run(today, to.Date, "day", x.Items, x.Bom, x.Demands, x.Supplies, x.Release, x.Options(today, [], new Dictionary<int, List<(DateTime From, DateTime To)>>())).Items) need[r.ItemId] = (r.Demand, r.Planned);
            }
            return Results.Ok(rows.Select(r => new { id = r.Id, code = r.Code, name = r.Name, unit = r.Unit, demand = need.GetValueOrDefault(r.Id).Demand, short_qty = need.GetValueOrDefault(r.Id).Short }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id, int? version) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var plan = await PlanAsync(conn, null, companyId, id);
            var versions = (await conn.QueryAsync("""
                select v.id, v.version_no, v.status, v.reason, v.reject_note, v.created_by, c.full_name as created_by_name, v.created_at, a.full_name as approved_by_name, v.approved_at
                from production_plan_versions v left join users c on c.id = v.created_by left join users a on a.id = v.approved_by where v.plan_id = @id order by v.version_no desc
                """, new { id })).ToList();
            // Mặc định xem bản đang soạn / chờ duyệt, không có thì bản đang dùng.
            var shown = (version is int no ? versions.FirstOrDefault(v => (int)v.version_no == no)
                : versions.FirstOrDefault(v => (string)v.status is "draft" or "pending") ?? versions.FirstOrDefault(v => (string)v.status == "active"))
                ?? throw new ErpException("Không tìm thấy bản kế hoạch.", 404);
            var cells = await CellsAsync(conn, null, (int)shown.id);
            var prev = versions.FirstOrDefault(v => (int)v.version_no < (int)shown.version_no);
            Dictionary<(int, DateTime), decimal>? before = prev is null ? null : await CellsAsync(conn, null, (int)prev.id);
            return Results.Ok(new
            {
                id = plan.Id, name = plan.Name, from_date = plan.From, to_date = plan.To, bucket = plan.Bucket, warehouse_id = plan.WarehouseId, plant_id = plan.PlantId, stopped_at = plan.StoppedAt, stop_reason = plan.StopReason,
                approval = await ApprovalAsync(conn, null, companyId), version_no = (int)shown.version_no, status = (string)shown.status, versions,
                grid = await GridAsync(conn, null, companyId, plan, cells.Keys.Select(k => k.ItemId).Distinct().ToArray(), cells, [], before),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, PlanCreateInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var name = Clean(i.Name, 200, "Tên kế hoạch") ?? throw new ErpException("Nhập tên kế hoạch.");
            var bucket = (i.Bucket ?? "week").Trim().ToLowerInvariant();
            var plan = new PlanRow(0, name, i.From.Date, i.To.Date, bucket, i.WarehouseId, null, null, null);
            _ = plan.Periods;   // kiểm khoảng ngày, cách chia kỳ
            if (plan.To < DateTime.Today) throw new ErpException("Đến ngày đã qua, không lập kế hoạch được.");
            if (plan.To > DateTime.Today.AddYears(2)) throw new ErpException("Kế hoạch tối đa 2 năm tới.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await ProductionPlanStore.LockAsync(conn, tx, companyId);
            if (i.WarehouseId is int wh && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @wh and company_id = @companyId)", new { wh, companyId }, tx))
                throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
            if (await PlantStore.ContextAsync(conn, tx, companyId) is { } plants)
            {
                var at = plants.Get(i.PlantId ?? (i.WarehouseId is int pw ? plants.WarehousePlant.GetValueOrDefault(pw, plants.Default.Id) : plants.Default.Id));
                if (i.WarehouseId is int own && plants.WarehousePlant.GetValueOrDefault(own) != at.Id) throw new ErpException($"Kho đã chọn không thuộc nhà máy {at.Code}.");
                plan = plan with { PlantId = at.Id };
            }
            var items = await ItemsAsync(conn, tx, companyId, i.ItemIds);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into production_plans(company_id, name, from_date, to_date, bucket, warehouse_id, plant_id, created_by)
                values (@companyId, @name, @From::date, @To::date, @bucket, @WarehouseId, @PlantId, @userId) returning id
                """, new { companyId, name, plan.From, plan.To, bucket, plan.WarehouseId, plan.PlantId, userId }, tx);
            var version = await conn.ExecuteScalarAsync<int>("insert into production_plan_versions(company_id, plan_id, version_no, created_by) values (@companyId, @id, 1, @userId) returning id",
                new { companyId, id, userId }, tx);
            var cells = new Dictionary<(int ItemId, DateTime Period), decimal>();
            await GridAsync(conn, tx, companyId, plan with { Id = id }, items, cells, items.ToHashSet(), null);
            await SaveCellsAsync(conn, tx, version, items, plan.Periods, cells);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "production_plans", id, $"{name}: {plan.From:dd'/'MM'/'yyyy} – {plan.To:dd'/'MM'/'yyyy}, {items.Length} mặt hàng");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        // Tính lại bảng theo số đang sửa trên màn (không lưu).
        g.MapPost("/{id:int}/preview", async (HttpContext ctx, Db db, int id, PlanPreviewInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var plan = await PlanAsync(conn, null, companyId, id);
            var (items, cells) = await ReadAsync(conn, null, companyId, plan, i.ItemIds, i.Cells);
            var active = await VersionAsync(conn, null, id, "active");
            return Results.Ok(await GridAsync(conn, null, companyId, plan, items, cells, (i.Suggest ?? []).Where(items.Contains).ToHashSet(), active is null ? null : await CellsAsync(conn, null, active.Id)));
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", (HttpContext ctx, Db db, int id, PlanSaveInput i) => WriteAsync(ctx, db, id, "update", async (conn, tx, companyId, userId, plan) =>
        {
            var name = Clean(i.Name, 200, "Tên kế hoạch") ?? throw new ErpException("Nhập tên kế hoạch.");
            var draft = await VersionAsync(conn, tx, id, "draft", "pending") ?? throw new ErpException("Kế hoạch đã chốt: bấm Sửa kế hoạch để lập bản mới.");
            if (draft.Status == "pending") throw new ErpException("Bản này đang chờ duyệt: rút lại rồi mới sửa.");
            var (items, cells) = await ReadAsync(conn, tx, companyId, plan, i.ItemIds, i.Cells);
            // Kỳ đã qua: giữ số của bản đang dùng.
            if (await VersionAsync(conn, tx, id, "active") is { } active)
            {
                var old = await CellsAsync(conn, tx, active.Id);
                foreach (var p in plan.Periods.Where(p => p.End < DateTime.Today))
                    foreach (var item in items)
                        cells[(item, p.Start)] = old.GetValueOrDefault((item, p.Start));
            }
            await SaveCellsAsync(conn, tx, draft.Id, items, plan.Periods, cells);
            await conn.ExecuteAsync("update production_plans set name = @name where id = @id", new { id, name }, tx);
            return $"lưu bản {draft.No}, {items.Length} mặt hàng";
        })).RequirePerm(Perm.VoucherEdit);

        // Chốt: dùng ngay, hoặc gửi duyệt nếu đơn vị bắt buộc.
        g.MapPost("/{id:int}/finalize", (HttpContext ctx, Db db, int id) => WriteAsync(ctx, db, id, "finalize", async (conn, tx, companyId, userId, plan) =>
        {
            var draft = await VersionAsync(conn, tx, id, "draft") ?? throw new ErpException("Không có bản đang soạn để chốt.");
            if (await ApprovalAsync(conn, tx, companyId))
            {
                await EnsureNoOverlapAsync(conn, tx, companyId, plan, draft.Id);
                await conn.ExecuteAsync("update production_plan_versions set status = 'pending', reject_note = null, created_by = @userId where id = @Id", new { draft.Id, userId }, tx);
                return $"gửi duyệt bản {draft.No}";
            }
            await ActivateAsync(conn, tx, companyId, plan, draft.Id, userId);
            return $"chốt bản {draft.No}";
        })).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/recall", (HttpContext ctx, Db db, int id) => WriteAsync(ctx, db, id, "recall", async (conn, tx, companyId, userId, plan) =>
        {
            var v = await VersionAsync(conn, tx, id, "pending") ?? throw new ErpException("Không có bản chờ duyệt.");
            await conn.ExecuteAsync("update production_plan_versions set status = 'draft' where id = @Id", new { v.Id }, tx);
            return $"rút lại bản {v.No}";
        })).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/approve", (HttpContext ctx, Db db, int id) => WriteAsync(ctx, db, id, "approve", async (conn, tx, companyId, userId, plan) =>
        {
            var v = await VersionAsync(conn, tx, id, "pending") ?? throw new ErpException("Không có bản chờ duyệt.");
            if (v.CreatedBy == userId) throw new ErpException("Người lập không tự duyệt kế hoạch của mình.", 403);
            await ActivateAsync(conn, tx, companyId, plan, v.Id, userId);
            return $"duyệt bản {v.No}";
        })).RequirePerm(Perm.PlanApprove);

        g.MapPost("/{id:int}/reject", (HttpContext ctx, Db db, int id, PlanNoteInput i) => WriteAsync(ctx, db, id, "reject", async (conn, tx, companyId, userId, plan) =>
        {
            var note = Clean(i.Note, 500, "Lý do trả lại") ?? throw new ErpException("Nhập lý do trả lại.");
            var v = await VersionAsync(conn, tx, id, "pending") ?? throw new ErpException("Không có bản chờ duyệt.");
            await conn.ExecuteAsync("update production_plan_versions set status = 'draft', reject_note = @note where id = @Id", new { v.Id, note }, tx);
            return $"trả lại bản {v.No}: {note}";
        })).RequirePerm(Perm.PlanApprove);

        // Sửa kế hoạch đã chốt: lập bản mới chép từ bản đang dùng; bản đang dùng vẫn dùng đến khi bản mới chốt.
        g.MapPost("/{id:int}/revise", (HttpContext ctx, Db db, int id, PlanNoteInput i) => WriteAsync(ctx, db, id, "revise", async (conn, tx, companyId, userId, plan) =>
        {
            var reason = Clean(i.Note, 500, "Lý do sửa") ?? throw new ErpException("Nhập lý do sửa kế hoạch.");
            if (plan.To < DateTime.Today) throw new ErpException("Kế hoạch đã hết hạn, hãy lập kế hoạch mới.");
            if (await VersionAsync(conn, tx, id, "draft", "pending") is not null) throw new ErpException("Đang có bản soạn dở hoặc chờ duyệt.");
            var active = await VersionAsync(conn, tx, id, "active") ?? throw new ErpException("Kế hoạch chưa chốt lần nào.");
            var no = await conn.ExecuteScalarAsync<int>("select max(version_no) + 1 from production_plan_versions where plan_id = @id", new { id }, tx);
            await conn.ExecuteAsync("""
                with v as (insert into production_plan_versions(company_id, plan_id, version_no, reason, created_by) values (@companyId, @id, @no, @reason, @userId) returning id)
                insert into production_plan_lines(version_id, item_id, period_start, quantity)
                select v.id, l.item_id, l.period_start, l.quantity from v, production_plan_lines l where l.version_id = @source
                """, new { companyId, id, no, reason, userId, source = active.Id }, tx);
            return $"lập bản {no}: {reason}";
        })).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/stop", (HttpContext ctx, Db db, int id, PlanNoteInput i) => WriteAsync(ctx, db, id, "stop", async (conn, tx, companyId, userId, plan) =>
        {
            var reason = Clean(i.Note, 500, "Lý do ngừng") ?? throw new ErpException("Nhập lý do ngừng dùng kế hoạch.");
            if (await ApprovalAsync(conn, tx, companyId) && !ctx.User.HasPerm(Perm.PlanApprove))
                throw new ErpException("Đơn vị bật duyệt kế hoạch sản xuất: ngừng dùng cần quyền Duyệt kế hoạch sản xuất.", 403);
            if (plan.StoppedAt is not null) throw new ErpException("Kế hoạch đã ngừng dùng.");
            if (await VersionAsync(conn, tx, id, "active") is null) throw new ErpException("Kế hoạch chưa chốt: xoá nếu không dùng.");
            await conn.ExecuteAsync("update production_plans set stopped_at = now(), stopped_by = @userId, stop_reason = @reason where id = @id", new { id, userId, reason }, tx);
            return $"ngừng dùng: {reason}";
        })).RequirePerm(Perm.VoucherEdit);

        // Xoá bản đang soạn; kế hoạch chưa chốt lần nào thì xoá cả kế hoạch.
        g.MapDelete("/{id:int}", (HttpContext ctx, Db db, int id) => WriteAsync(ctx, db, id, "delete", async (conn, tx, companyId, userId, plan) =>
        {
            var draft = await VersionAsync(conn, tx, id, "draft", "pending") ?? throw new ErpException("Kế hoạch đã chốt không xoá được; không dùng nữa thì bấm Ngừng dùng.");
            if (draft.Status == "pending") throw new ErpException("Bản này đang chờ duyệt: rút lại rồi mới xoá.");
            if (await VersionAsync(conn, tx, id, "active") is null)
            {
                await conn.ExecuteAsync("delete from production_plans where id = @id", new { id }, tx);
                return "xoá kế hoạch";
            }
            await conn.ExecuteAsync("delete from production_plan_versions where id = @Id", new { draft.Id }, tx);
            return $"bỏ bản {draft.No}";
        })).RequirePerm(Perm.VoucherEdit);

        // Ra lệnh sản xuất: mỗi ô một lệnh, ngày phải xong = cuối kỳ.
        g.MapPost("/{id:int}/orders", async (HttpContext ctx, Db db, int id, PlanOrdersInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var picks = (i.Cells ?? []).Select(c => c with { Period = c.Period.Date }).ToList();
            if (picks.Count == 0) throw new ErpException("Chọn ô kế hoạch cần ra lệnh.");
            if (picks.Any(c => c.Quantity <= 0 || decimal.Round(c.Quantity, 3) != c.Quantity)) throw new ErpException("Số lượng ra lệnh phải lớn hơn 0, tối đa 3 số lẻ.");
            var min = (i.OrderDate ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var plan = await PlanAsync(conn, tx, companyId, id);
            await ProductionPlanStore.CheckAsync(conn, tx, companyId, picks.Select(c => (id, c.ItemId, c.Period, c.Quantity)).ToList());
            var periods = plan.Periods.ToDictionary(p => p.Start);
            var release = await RoutingStore.MrpReleaseAsync(conn, tx, companyId);
            var lead = (await conn.QueryAsync<(int Id, int Days)>("select id, lead_time_days from items where id = any(@ids)", new { ids = picks.Select(p => p.ItemId).ToArray() }, tx)).ToDictionary(x => x.Id, x => x.Days);
            var created = new List<object>();
            foreach (var c in picks.OrderBy(c => c.Period))
            {
                // Ngày lệnh = đầu kỳ, sớm hơn nếu thời gian làm dài hơn kỳ; không trước ngày lập.
                var due = periods[c.Period].End < min ? min : periods[c.Period].End;
                var begin = release(c.ItemId, plan.PlantId, c.Quantity, due) ?? due.AddDays(-lead[c.ItemId]);
                if (begin > c.Period) begin = c.Period;
                var (oid, code) = await ProductionOrderEndpoints.CreateInTxAsync(conn, tx, companyId, userId, new ProductionOrderInput(null, begin < min ? min : begin, due, null,
                    i.WarehouseId ?? plan.WarehouseId, i.FinishedWarehouseId ?? plan.WarehouseId, $"Theo kế hoạch sản xuất {plan.Name}", [new ProductionLineInput(c.ItemId, c.Quantity, null)], PlantId: plan.PlantId));
                await ProductionPlanStore.LinkAsync(conn, tx, oid, id, c.Period);
                created.Add(new { id = oid, code });
            }
            await Audit.WriteAsync(conn, tx, companyId, userId, "orders", "production_plans", id, $"{plan.Name}: lập {created.Count} lệnh sản xuất");
            await tx.CommitAsync();
            return Results.Ok(created);
        }).RequirePerm(Perm.VoucherEdit);
    }
}
