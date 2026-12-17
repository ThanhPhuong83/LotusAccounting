using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Kế hoạch sản xuất chốt (267) — phần dùng chung: số chưa ra lệnh cho hoạch định vật tư, gắn lệnh sản xuất với ô kế hoạch, kiểm phần còn được ra lệnh.</summary>
public static class ProductionPlanStore
{
    public sealed record PlanHead(int Id, string Name, DateTime From, DateTime To, string Bucket, int? WarehouseId, int? PlantId);

    /// <summary>Kế hoạch đang dùng còn hiệu lực từ ngày tính: số chưa ra lệnh từng ô, khoảng ngày không tự đề xuất từng mặt hàng.</summary>
    public sealed class ActivePlans
    {
        public List<MrpPlanQty> Cells { get; } = [];
        public Dictionary<int, List<(DateTime From, DateTime To)>> Closed { get; } = [];
        public List<string> Warnings { get; } = [];
        public List<(PlanHead Plan, int ItemId)> Items { get; } = [];

        /// <summary>Đổi mã mặt hàng sang khoá (mặt hàng, nhà máy) của lần hoạch định mọi nhà máy (270).</summary>
        public ActivePlans ToKeys(Func<int, int?, int> key)
        {
            var r = new ActivePlans();
            r.Warnings.AddRange(Warnings);
            var plants = Items.ToLookup(x => x.Plan.Id, x => x.Plan.PlantId);
            r.Cells.AddRange(Cells.Select(c => c with { ItemId = key(c.ItemId, plants[c.PlanId].First()) }));
            foreach (var (p, item) in Items)
            {
                var k = key(item, p.PlantId);
                r.Items.Add((p, k));
                if (!r.Closed.TryGetValue(k, out var list)) r.Closed[k] = list = [];
                list.Add((p.From, p.To));
            }
            return r;
        }

        /// <summary>Nhu cầu vượt kế hoạch chốt: tồn dự kiến cuối kỳ âm (nêu kỳ thiếu đầu tiên của mỗi mặt hàng trong mỗi kế hoạch).</summary>
        public IEnumerable<string> Shortages(MrpResult result, IReadOnlyDictionary<int, MrpItem> items, DateTime start, DateTime end)
        {
            var lines = result.Items.ToDictionary(r => r.ItemId, r => r.Lines);
            foreach (var g in Items.GroupBy(x => x.Plan))
            {
                var bad = new List<string>();
                var periods = ProductionPlans.Periods(g.Key.From, g.Key.To, g.Key.Bucket).Where(p => p.End >= start.Date && p.End <= end.Date).ToList();
                foreach (var (_, itemId) in g)
                {
                    if (!lines.TryGetValue(itemId, out var ls)) continue;
                    foreach (var p in periods)
                    {
                        var balance = ls.Last(l => l.Date <= p.End).Balance;
                        if (balance >= 0) continue;
                        bad.Add($"{items[itemId].Code} thiếu {-balance:0.###} đến {p.End:dd'/'MM}");
                        break;
                    }
                }
                if (bad.Count > 0) yield return $"Nhu cầu vượt kế hoạch sản xuất \"{g.Key.Name}\": {string.Join("; ", bad)}. Sửa kế hoạch hoặc dời ngày giao.";
            }
        }
    }

    /// <param name="wh">Hoạch định riêng kho: chỉ lấy kế hoạch lập cho kho đó; null = mọi kế hoạch.</param>
    public static async Task<ActivePlans> ActiveAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime start, DateTime end, int[]? wh, int? except = null, int? plant = null)
    {
        var r = new ActivePlans();
        var plans = (await conn.QueryAsync<PlanHead>("""
            select p.id as "Id", p.name as "Name", p.from_date::timestamp as "From", p.to_date::timestamp as "To", p.bucket as "Bucket", p.warehouse_id as "WarehouseId", p.plant_id as "PlantId"
            from production_plans p
            where p.company_id = @companyId and (@plant::int is null or p.plant_id = @plant) and p.stopped_at is null and p.to_date >= @start::date and p.from_date <= @end::date and p.id <> coalesce(@except::int, 0)
              and exists(select 1 from production_plan_versions v where v.plan_id = p.id and v.status = 'active')
            order by p.from_date, p.id
            """, new { companyId, start, end, except, plant }, tx)).ToList();
        if (wh is not null)
        {
            var all = plans.Where(p => p.WarehouseId is null).Select(p => $"\"{p.Name}\"").ToList();
            if (all.Count > 0) r.Warnings.Add($"Kế hoạch sản xuất lập cho mọi kho, không dùng khi hoạch định riêng kho: {string.Join(", ", all)}.");
            plans = plans.Where(p => p.WarehouseId is int w && wh.Contains(w)).ToList();
        }
        if (plans.Count == 0) return r;
        var ids = plans.Select(p => p.Id).ToArray();
        var cells = (await conn.QueryAsync<(int PlanId, int ItemId, DateTime Period, decimal Quantity, decimal Ordered)>("""
            select v.plan_id, l.item_id, l.period_start::timestamp, l.quantity,
                   coalesce((select sum(o.ordered) from production_plan_orders o where o.plan_id = v.plan_id and o.item_id = l.item_id and o.period_start = l.period_start), 0)
            from production_plan_versions v join production_plan_lines l on l.version_id = v.id
            where v.plan_id = any(@ids) and v.status = 'active' order by l.period_start
            """, new { ids }, tx)).ToLookup(x => x.PlanId);
        foreach (var p in plans)
        {
            var periods = ProductionPlans.Periods(p.From, p.To, p.Bucket).ToDictionary(x => x.Start);
            foreach (var itemId in cells[p.Id].Select(c => c.ItemId).Distinct())
            {
                r.Items.Add((p, itemId));
                if (!r.Closed.TryGetValue(itemId, out var list)) r.Closed[itemId] = list = [];
                list.Add((p.From, p.To));
            }
            foreach (var c in cells[p.Id])
                if (periods.TryGetValue(c.Period, out var period) && period.End >= start.Date && ProductionPlans.ToOrder(c.Quantity, c.Ordered) is > 0 and var left)
                    r.Cells.Add(new MrpPlanQty(p.Id, c.ItemId, period.Start, period.End, left));
        }
        return r;
    }

    public static Task LockAsync(IDbConnection conn, IDbTransaction tx, int companyId)
        => conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('prodplan:' || @companyId))", new { companyId }, tx);

    /// <summary>Gắn dòng lệnh sản xuất với ô kế hoạch.</summary>
    public static Task LinkAsync(IDbConnection conn, IDbTransaction tx, int orderId, int planId, DateTime period, int? itemId = null)
        => conn.ExecuteAsync("update production_order_lines set plan_id = @planId, plan_period = @period::date where order_id = @orderId and (@itemId::int is null or item_id = @itemId)",
            new { orderId, planId, period, itemId }, tx);

    /// <summary>Số định ra lệnh không vượt phần còn lại của ô trong bản kế hoạch đang dùng. Khoá để hai người không ra lệnh trùng.</summary>
    public static async Task CheckAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, List<(int PlanId, int ItemId, DateTime Period, decimal Quantity)> picks)
    {
        if (picks.Count == 0) return;
        await LockAsync(conn, tx, companyId);
        foreach (var g in picks.GroupBy(p => (p.PlanId, p.ItemId, p.Period)))
        {
            var c = await conn.QuerySingleOrDefaultAsync<(string? Code, string Plan, decimal Planned, decimal Ordered)>("""
                select i.code, p.name, l.quantity,
                       coalesce((select sum(o.ordered) from production_plan_orders o where o.plan_id = p.id and o.item_id = l.item_id and o.period_start = l.period_start), 0)
                from production_plans p join production_plan_versions v on v.plan_id = p.id and v.status = 'active' join production_plan_lines l on l.version_id = v.id
                join items i on i.id = l.item_id
                where p.id = @PlanId and p.company_id = @companyId and p.stopped_at is null and l.item_id = @ItemId and l.period_start = @Period::date
                """, new { g.Key.PlanId, g.Key.ItemId, g.Key.Period, companyId }, tx);
            if (c.Code is null) throw new ErpException("Kế hoạch sản xuất đã đổi hoặc ngừng dùng, ô đã chọn không còn. Tải lại rồi chọn lại.", 409);
            var left = ProductionPlans.ToOrder(c.Planned, c.Ordered);
            if (g.Sum(x => x.Quantity) > left)
                throw new ErpException(left == 0 ? $"{c.Code}: kỳ từ {g.Key.Period:dd'/'MM'/'yyyy} của kế hoạch \"{c.Plan}\" đã ra lệnh đủ."
                    : $"{c.Code}: kỳ từ {g.Key.Period:dd'/'MM'/'yyyy} của kế hoạch \"{c.Plan}\" chỉ còn {left:0.###} chưa ra lệnh. Muốn làm thêm thì sửa kế hoạch.", 409);
        }
    }
}
