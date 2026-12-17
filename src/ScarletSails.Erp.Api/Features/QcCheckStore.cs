using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Kiểm tại công đoạn và trước khi giao (272), phần gắn vào báo cáo công đoạn, phiếu giao hàng: tự lập phiếu chờ kiểm, chặn công đoạn sau và chặn giao khi chưa kiểm đạt.
/// </summary>
public static class QcCheckStore
{
    internal static async Task<int> CreateAsync(IDbConnection conn, IDbTransaction tx, int companyId, string kind, DateTime date, int itemId, decimal quantity, int? planId,
        int? orderId = null, int? operationId = null, int? reportId = null, long? voucherId = null, int? tollOrderId = null, int? recheckOf = null)
    {
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('qc_check_no'), @companyId)", new { companyId }, tx);
        var prefix = ProductionQuality.CheckNo(date, 0)[..7];
        var last = await conn.ExecuteScalarAsync<int?>("select max(substring(check_no from 8)::int) from qc_checks where company_id = @companyId and check_no like @like and substring(check_no from 8) ~ '^[0-9]+$'",
            new { companyId, like = prefix + "%" }, tx) ?? 0;
        if (kind == "delivery")
            planId ??= await conn.ExecuteScalarAsync<int?>("""
                select p.id from qc_plans p where p.company_id = @companyId and p.is_active and p.usage = 'delivery' and (p.item_id = @itemId or p.group_id = (select group_id from items where id = @itemId))
                order by (p.item_id is null), p.id limit 1
                """, new { companyId, itemId }, tx);
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into qc_checks(company_id, check_no, kind, check_date, item_id, quantity, order_id, operation_id, report_id, voucher_id, toll_order_id, recheck_of_id, plan_id)
            values (@companyId, @no, @kind, @date::date, @itemId, @quantity, @orderId, @operationId, @reportId, @voucherId, @tollOrderId, @recheckOf, @planId) returning id
            """, new { companyId, no = ProductionQuality.CheckNo(date, last + 1), kind, date, itemId, quantity, orderId, operationId, reportId, voucherId, tollOrderId, recheckOf, planId }, tx);
        if (planId is not null)
            await conn.ExecuteAsync("""
                insert into qc_check_results(check_id, seq, name, kind, unit, min_value, max_value, method, subgroup_size)
                select @id, seq, name, kind, unit, min_value, max_value, method, subgroup_size from qc_plan_criteria where plan_id = @planId
                """, new { id, planId }, tx);
        await QcSampling.ApplyAsync(conn, tx, "qc_checks", id);
        return id;
    }

    // ---------------------------------------------------------------- công đoạn

    public static async Task<List<OpState>> StatesAsync(IDbConnection conn, IDbTransaction? tx, int lineId)
        => (await conn.QueryAsync<OpState>("""
            select p.seq as "Seq", p.name as "Name", coalesce(r.good, 0) as "Good", coalesce(r.scrap, 0) as "Scrap", coalesce(r.pending, 0) as "Pending", p.qc_required as "QcRequired",
                   coalesce((select sum(c.accepted_qty) from qc_checks c where c.operation_id = p.id and c.status = 'done'), 0) as "Released"
            from production_order_operations p left join (
                select operation_id, sum(good_qty) as good, sum(scrap_qty) as scrap, sum(rework_qty) - coalesce(sum(good_qty + scrap_qty) filter (where rework_for_id is not null), 0) as pending
                from production_operation_reports group by operation_id) r on r.operation_id = p.id
            where p.line_id = @lineId order by p.seq
            """, new { lineId }, tx)).ToList();

    public static async Task EnsureProgressAsync(IDbConnection conn, IDbTransaction tx, int lineId)
    {
        if (ProductionQuality.ProgressProblem(await StatesAsync(conn, tx, lineId)) is { } msg) throw new ErpException(msg);
    }

    /// <summary>Mỗi báo cáo có số đạt ở công đoạn phải kiểm có đúng một phiếu kiểm; công đoạn thôi phải kiểm thì bỏ phiếu còn chờ.</summary>
    public static async Task SyncOperationsAsync(IDbConnection conn, IDbTransaction tx, int companyId, int lineId)
    {
        await conn.ExecuteAsync("delete from qc_checks c using production_order_operations p where p.id = c.operation_id and p.line_id = @lineId and not p.qc_required and c.status = 'pending'", new { lineId }, tx);
        var rows = (await conn.QueryAsync<(int Id, int OrderId, int OpId, int? PlanId, int ItemId, decimal Good, DateTime Date)>("""
            select r.id, r.order_id, p.id, p.qc_plan_id, l.item_id, r.good_qty, r.report_date::timestamp
            from production_operation_reports r join production_order_operations p on p.id = r.operation_id join production_order_lines l on l.id = p.line_id
            where p.line_id = @lineId and p.qc_required and r.good_qty > 0 and r.qc_check_id is null and not exists(select 1 from qc_checks c where c.report_id = r.id) order by r.report_date, r.id
            """, new { lineId }, tx)).ToList();
        foreach (var r in rows) await CreateAsync(conn, tx, companyId, "op", r.Date, r.ItemId, r.Good, r.PlanId, r.OrderId, r.OpId, r.Id);
    }

    /// <summary>Ghi số theo lý do của một báo cáo công đoạn.</summary>
    internal static async Task SaveDefectsAsync(IDbConnection conn, IDbTransaction tx, int companyId, int reportId, decimal scrap, decimal rework, IReadOnlyCollection<(string Kind, int ReasonId, decimal Quantity)> defects)
    {
        if (defects.Any(d => d.Kind is not ("scrap" or "rework"))) throw new ErpException("Lý do phải thuộc phần hỏng hoặc phần cần làm lại.");
        var required = await conn.ExecuteScalarAsync<bool?>("select defect_reason_required from company_settings where company_id = @companyId", new { companyId }, tx) ?? false;
        foreach (var (kind, label, total) in new[] { ("scrap", "Hỏng", scrap), ("rework", "Cần làm lại", rework) })
            ProductionQuality.ValidateDefects(label, total, defects.Where(d => d.Kind == kind).Select(d => (d.ReasonId, d.Quantity)).ToList(), required);
        var known = (await conn.QueryAsync<(int Id, string Name, bool Repairable)>("select id, name, repairable from defect_reasons where company_id = @companyId and id = any(@ids)",
            new { companyId, ids = defects.Select(d => d.ReasonId).Distinct().ToArray() }, tx)).ToDictionary(x => x.Id);
        foreach (var d in defects)
        {
            if (!known.TryGetValue(d.ReasonId, out var r)) throw new ErpException("Lý do hỏng không thuộc đơn vị đang làm việc.");
            if (d.Kind == "rework" && !r.Repairable) throw new ErpException($"{r.Name}: lý do này khai là không sửa được, ghi vào phần hỏng.");
            await conn.ExecuteAsync("insert into production_report_defects(report_id, reason_id, kind, quantity) values (@reportId, @ReasonId, @Kind, @Quantity)", new { reportId, d.ReasonId, d.Kind, d.Quantity }, tx);
        }
    }

    // ---------------------------------------------------------------- trước khi giao

    private sealed record Need(int ItemId, string Code, decimal Quantity);
    private sealed record Have(int Id, int ItemId, string Status, decimal Quantity, decimal Accepted, bool Recheck);

    private static async Task<Dictionary<int, decimal>> SyncAsync(IDbConnection conn, IDbTransaction tx, int companyId, List<Need> needs, DateTime date, long? voucherId, int? tollOrderId)
    {
        var have = (await conn.QueryAsync<Have>("""
            select id as "Id", item_id as "ItemId", status as "Status", quantity as "Quantity", coalesce(accepted_qty, 0) as "Accepted", recheck_of_id is not null as "Recheck"
            from qc_checks where voucher_id = @voucherId or toll_order_id = @tollOrderId order by id
            """, new { voucherId, tollOrderId }, tx)).ToList();
        foreach (var item in needs.Select(n => n.ItemId).Union(have.Select(h => h.ItemId)))
        {
            // Phần chưa đưa kiểm lần nào; kiểm lại hàng không đạt là phiếu riêng, người dùng tự lập.
            var left = needs.Where(n => n.ItemId == item).Sum(n => n.Quantity) - have.Where(h => h.ItemId == item && h is { Status: "done", Recheck: false }).Sum(h => h.Quantity);
            var pending = have.FirstOrDefault(h => h.ItemId == item && h is { Status: "pending", Recheck: false });
            if (left <= 0)
            {
                if (pending is not null) await conn.ExecuteAsync("delete from qc_checks where id = @Id", new { pending.Id }, tx);
            }
            else if (pending is null) await CreateAsync(conn, tx, companyId, "delivery", date, item, left, null, voucherId: voucherId, tollOrderId: tollOrderId);
            else if (pending.Quantity != left) { await conn.ExecuteAsync("update qc_checks set quantity = @left where id = @Id", new { left, pending.Id }, tx); await QcSampling.ApplyAsync(conn, tx, "qc_checks", pending.Id); }
        }
        return have.Where(h => h.Status == "done").GroupBy(h => h.ItemId).ToDictionary(g => g.Key, g => g.Sum(h => h.Accepted));
    }

    private static string N(decimal v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Phiếu giao hàng, hoá đơn kiêm xuất kho có mặt hàng hoặc khách phải kiểm: bản nháp thì lập phiếu chờ kiểm, ghi sổ thì phải đủ số đã kiểm đạt.</summary>
    public static async Task SyncDeliveryAsync(IDbConnection conn, IDbTransaction tx, int companyId, long voucherId, bool post)
    {
        var h = await conn.QuerySingleOrDefaultAsync<(string? Type, bool Delivery, bool PriceOnly, DateTime Date)>("select voucher_type, is_delivery, price_only, posting_date::timestamp from vouchers where id = @voucherId", new { voucherId }, tx);
        if (h.Type is not "HD" && !(h.Type is "XK" && h.Delivery)) return;
        var needs = h.PriceOnly ? [] : (await conn.QueryAsync<Need>("""
            select t.item_id as "ItemId", i.code as "Code", sum(t.quantity) as "Quantity"
            from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id left join partners p on p.id = v.partner_id
            where t.voucher_id = @voucherId and i.item_type <> 'service' and t.delivery_line_id is null and t.quantity > 0 and t.warehouse_id is not null and (i.qc_delivery or coalesce(p.qc_delivery, false)) group by t.item_id, i.code order by i.code
            """, new { voucherId }, tx)).ToList();
        var passed = await SyncAsync(conn, tx, companyId, needs, h.Date, voucherId, null);
        if (post && needs.FirstOrDefault(n => passed.GetValueOrDefault(n.ItemId) < n.Quantity) is { } bad)
            throw new ErpException($"{bad.Code}: phải kiểm trước khi giao, mới kiểm đạt {N(passed.GetValueOrDefault(bad.ItemId))} trong {N(bad.Quantity)}. Lưu nháp, kiểm ở màn Kiểm công đoạn, giao hàng rồi ghi sổ.");
    }

    /// <summary>Đơn nhận gia công (271): sản phẩm làm xong của mặt hàng, khách phải kiểm được đưa vào phiếu chờ kiểm; giao không quá số đã kiểm đạt.</summary>
    public static async Task SyncTollAsync(IDbConnection conn, IDbTransaction tx, int tollOrderId)
    {
        var o = await conn.QuerySingleAsync<(int CompanyId, bool All)>("select t.company_id, p.qc_delivery from toll_orders t join partners p on p.id = t.partner_id where t.id = @tollOrderId", new { tollOrderId }, tx);
        var flagged = (await conn.QueryAsync<int>("select i.id from toll_order_lines l join items i on i.id = l.item_id where l.order_id = @tollOrderId and (i.qc_delivery or @All)", new { tollOrderId, o.All }, tx)).ToHashSet();
        var lines = (await TollStore.LinesAsync(conn, tx, [tollOrderId])).Where(l => flagged.Contains(l.ItemId)).ToList();
        var passed = await SyncAsync(conn, tx, o.CompanyId, [.. lines.Where(l => l.Completed > 0).Select(l => new Need(l.ItemId, l.Code, l.Completed))], DateTime.Today, null, tollOrderId);
        if (lines.FirstOrDefault(l => l.Delivered > passed.GetValueOrDefault(l.ItemId)) is { } bad)
            throw new ErpException($"{bad.Code}: phải kiểm trước khi giao, mới kiểm đạt {N(passed.GetValueOrDefault(bad.ItemId))}, đang giao {N(bad.Delivered)}. Kiểm ở màn Kiểm công đoạn, giao hàng trước.");
    }
}
